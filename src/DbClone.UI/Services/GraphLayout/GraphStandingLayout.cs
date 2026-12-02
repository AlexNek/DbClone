using System.Text;
using DbClone.UI.Models.CatalogGraph;
using DbClone.UI.Services.GraphAnalysis;

namespace DbClone.UI.Services.GraphLayout;

/// <summary>
/// The picture a document is emitted with when the catalog it states is wider than the picture the
/// engine arranged: one placement per whole-catalog card in whole-catalog order, one route per
/// whole-catalog relation.
/// </summary>
/// <remarks>
/// <para>
/// The engine arranges only the tables that are drawn — a hidden cluster's cards take no room in the
/// lattice (refactor 22, T28) — so the layout it returns is numbered for a smaller graph than the one the
/// document states. <see cref="CatalogGraphLayout"/> is positional by its own contract, "one placement per
/// node, in node-index order", so reading a 63-card lattice at the 79th card's number answers with
/// <em>another table's</em> rectangle and only an index past the end throws (plan D2, E8). Covering the
/// whole catalog here, before anything is written, is what lets every writer keep reading its one list by
/// index: the lattice is translated into whole-catalog numbering once, by the table reference the placement
/// is keyed on, and no writer makes a layout decision.
/// </para>
/// <para>
/// Identity, never position: a card is matched to the arrangement by the catalog's own reference for its
/// table, and a relation by the two tables it joins, the constraint's name and the two column lists. The
/// analyzer orders a relation by the index of its child end within the model it was built from, so the two
/// numberings share no position that could be read as an identity.
/// </para>
/// <para>
/// Only a card's <em>place</em> is taken from the picture it stands in today. Its size stays the size the
/// whole catalog measures, because a placement states x and y and nothing else while the writer prints a
/// width and a height, and the arrows that meet a card are counted over the whole catalog's relations — the
/// same measure the engine applies. A card carried back from the old picture is therefore as wide as its own
/// two lines and its own arrow ends need, which can be wider than the box the reader last saw (plan D2).
/// </para>
/// <para>
/// A relation keeps the route the engine drew for it while neither of its cards moved. Once one of them
/// stands where the arrangement did not put it, that route means nothing — it was turned in a corridor of
/// cards that is no longer there — so the arrow is drawn again from border to border, one lane per
/// constraint of a pair, exactly as the page redraws a card the reader carries by hand.
/// </para>
/// </remarks>
internal static class GraphStandingLayout
{
    /// <summary>How far the arrows of a pair stand from one another, the gap the page keeps too.</summary>
    private const double LaneGap = 18;

    /// <summary>How far a synthesized self-reference stands off the card that carries it.</summary>
    private const double LoopReach = 22;

    /// <summary>
    /// Covers the arrangement with the cards it never placed, so one layout answers for the whole catalog.
    /// </summary>
    /// <param name="whole">The analyzed whole catalog — the model the document states and the one written from.</param>
    /// <param name="arranged">The analyzed graph the engine was given.</param>
    /// <param name="lattice">The picture the engine computed, numbered as <paramref name="arranged"/> is.</param>
    /// <param name="places">
    /// The painted place of every card the picture on screen holds, by table reference — never a row number.
    /// </param>
    /// <param name="holds">Which picture owns the place of a card that already stands in it.</param>
    /// <returns>One placement per whole-catalog card and one route per whole-catalog relation.</returns>
    internal static CatalogGraphLayout Compose(
        CatalogGraphModel whole,
        CatalogGraphModel arranged,
        CatalogGraphLayout lattice,
        IReadOnlyDictionary<string, (double X, double Y)> places,
        EStandingPlaces holds)
    {
        ArgumentNullException.ThrowIfNull(whole);
        ArgumentNullException.ThrowIfNull(arranged);
        ArgumentNullException.ThrowIfNull(lattice);
        ArgumentNullException.ThrowIfNull(places);

        // Nothing was hidden, so the arrangement already answers for every card the document states and every
        // place it gave was measured inside the whole catalog's own numbering.
        if (holds == EStandingPlaces.Arrangement && ReferenceEquals(whole, arranged))
        {
            return lattice;
        }

        var fromLattice = PlacedCards(whole, arranged, lattice);
        var moved = new bool[whole.Nodes.Count];
        var cards = StandingCards(whole, fromLattice, places, holds, lattice, moved);
        var routes = WholeRoutes(whole, cards, moved, ServedRoutes(arranged, lattice));

        var (width, height) = Extent(lattice, cards);
        return new CatalogGraphLayout(cards, routes, width, height);
    }

    /// <summary>
    /// The place the arrangement gave each whole-catalog card, by whole-catalog index — <see langword="null"/>
    /// for a card it never placed.
    /// </summary>
    private static NodePlacement?[] PlacedCards(
        CatalogGraphModel whole,
        CatalogGraphModel arranged,
        CatalogGraphLayout lattice)
    {
        var placed = new NodePlacement?[whole.Nodes.Count];
        var byArrangedIndex = new Dictionary<int, NodePlacement>(lattice.Nodes.Count);
        foreach (var spot in lattice.Nodes)
        {
            byArrangedIndex[spot.NodeIndex] = spot;
        }

        for (var index = 0; index < placed.Length; index++)
        {
            // The reference the reader's placement is keyed on is the same identity the model keeps, so the
            // two numberings are joined by it and not by the row a card happens to occupy.
            if (!arranged.NodeIndexesById.TryGetValue(whole.Nodes[index].Id, out var shown)
                || !byArrangedIndex.TryGetValue(shown, out var spot))
            {
                continue;
            }

            placed[index] = spot;
        }

        return placed;
    }

    /// <summary>Every card of the whole catalog, standing where the agreed owner of its place put it.</summary>
    private static NodePlacement[] StandingCards(
        CatalogGraphModel whole,
        NodePlacement?[] fromLattice,
        IReadOnlyDictionary<string, (double X, double Y)> places,
        EStandingPlaces holds,
        CatalogGraphLayout lattice,
        bool[] moved)
    {
        var words = GraphOriginWords.For(whole.Origin.Kind);
        var ends = EndsPerNode(whole);
        var cards = new NodePlacement[whole.Nodes.Count];
        var parked = 0;

        for (var index = 0; index < cards.Length; index++)
        {
            var spot = fromLattice[index];
            var standing = places.TryGetValue(whole.Nodes[index].Id, out var seen);
            var kept = UseStanding(standing, spot, holds);
            (var x, var y) = kept ? seen
                : spot is not null ? (spot.TopLeft.X, spot.TopLeft.Y)
                : Parked(parked++, lattice);

            // A card is only back where the reader left it if it is back at the place the page could have
            // stated — comparing the coordinates the page actually answers with is what stops a card nobody
            // touched from being read as moved and losing the route the engine turned for it.
            moved[index] = spot is null || (kept && (x != Painted(spot.TopLeft.X) || y != Painted(spot.TopLeft.Y)));

            cards[index] = new NodePlacement(
                index,
                new GraphPoint(x, y),
                spot?.Width ?? WholeWidth(whole.Nodes[index], ends[index], words),
                spot?.Height ?? GraphCard.Height);
        }

        return cards;
    }

    /// <summary>
    /// Whether the place the card stands in today answers for it: always for a re-read, and for a
    /// re-arrangement only where the arrangement left the card out — a card the reader cannot see keeps the
    /// place he last saw rather than being pulled into a lattice it was never arranged inside.
    /// </summary>
    private static bool UseStanding(bool standing, NodePlacement? spot, EStandingPlaces holds) =>
        standing && (holds == EStandingPlaces.Picture || spot is null);

    /// <summary>
    /// The place a card is painted at, stated the way the page states it back: the coordinate the document
    /// printed, rounded to the one decimal its own script draws with. A card the layout stood at
    /// <c>120.4504</c> is reported by the page as <c>120.5</c>, and that is the same place and not a move.
    /// </summary>
    /// <param name="value">The coordinate the arrangement computed.</param>
    /// <returns>The coordinate as the page hands it back.</returns>
    private static double Painted(double value) =>
        Math.Floor((Math.Round(value, 3, MidpointRounding.AwayFromZero) * 10) + 0.5) / 10;

    /// <summary>
    /// Where a card with neither an arrangement nor a standing place is parked: below the picture it was
    /// left out of, one under the next, so it is drawn somewhere a reader who switches it back on can reach
    /// rather than on top of a card that was arranged (deviation D-23-2).
    /// </summary>
    private static (double X, double Y) Parked(int slot, CatalogGraphLayout lattice) =>
        (
            GraphPlacementConstants.Margin,
            lattice.Height + GraphPlacementConstants.RowGap + (slot * (GraphCard.Height + GraphPlacementConstants.RowGap)));

    /// <summary>The width a card is drawn at: its two lines, and a floor under them from the arrows it meets.</summary>
    private static double WholeWidth(CatalogGraphNode node, int ends, GraphOriginWords words) =>
        Math.Max(
            GraphCard.WidthOf(node, words),
            GraphPortAssigner.MinimumWidth(ends, GraphCard.Height));

    /// <summary>How many arrow ends meet each card, counted over the whole catalog as the engine counts them.</summary>
    private static int[] EndsPerNode(CatalogGraphModel model)
    {
        var ends = new int[model.Nodes.Count];
        foreach (var edge in model.Edges)
        {
            ends[edge.ChildIndex]++;
            ends[edge.ParentIndex]++;
        }

        return ends;
    }

    /// <summary>
    /// The routes the engine drew, queued by the relation they belong to. A queue rather than one entry per
    /// relation, because two constraints can be stated identically and each of them is still its own arrow.
    /// </summary>
    private static Dictionary<EdgeKey, Queue<EdgeRoute>> ServedRoutes(CatalogGraphModel arranged, CatalogGraphLayout lattice)
    {
        var byArrangedIndex = new Dictionary<int, EdgeRoute>(lattice.Edges.Count);
        foreach (var route in lattice.Edges)
        {
            byArrangedIndex[route.EdgeIndex] = route;
        }

        var served = new Dictionary<EdgeKey, Queue<EdgeRoute>>();
        foreach (var edge in arranged.Edges)
        {
            if (!byArrangedIndex.TryGetValue(edge.Index, out var route))
            {
                continue;
            }

            var key = EdgeKey.Of(arranged, edge);
            if (!served.TryGetValue(key, out var queue))
            {
                queue = new Queue<EdgeRoute>();
                served[key] = queue;
            }

            queue.Enqueue(route);
        }

        return served;
    }

    /// <summary>One route per whole-catalog relation — the engine's own wherever it still describes the picture.</summary>
    private static EdgeRoute[] WholeRoutes(
        CatalogGraphModel whole,
        NodePlacement[] cards,
        bool[] moved,
        Dictionary<EdgeKey, Queue<EdgeRoute>> served)
    {
        var lanes = LanesOf(whole);
        var routes = new EdgeRoute[whole.Edges.Count];

        for (var index = 0; index < whole.Edges.Count; index++)
        {
            var edge = whole.Edges[index];
            routes[index] = KeptRoute(whole, edge, index, moved, served) ?? DrawnRoute(index, edge, cards, lanes);
        }

        return routes;
    }

    /// <summary>
    /// The engine's route for a relation whose two cards still stand where it put them, renumbered for the
    /// whole catalog. A relation the engine never routed — one that touches a switched-off table, which
    /// <c>RelationshipGraphView.Without</c> drops with its end — has nothing to keep.
    /// </summary>
    private static EdgeRoute? KeptRoute(
        CatalogGraphModel whole,
        CatalogGraphEdge edge,
        int index,
        bool[] moved,
        Dictionary<EdgeKey, Queue<EdgeRoute>> served)
    {
        if (!served.TryGetValue(EdgeKey.Of(whole, edge), out var queue) || queue.Count == 0)
        {
            return null;
        }

        var route = queue.Dequeue();

        return moved[edge.ChildIndex] || moved[edge.ParentIndex] ? null : route with { EdgeIndex = index };
    }

    /// <summary>The pair of tables an arrow joins, in the numbering the lanes are keyed by.</summary>
    private static Dictionary<string, List<int>> LanesOf(CatalogGraphModel whole)
    {
        var lanes = new Dictionary<string, List<int>>(StringComparer.Ordinal);
        for (var index = 0; index < whole.Edges.Count; index++)
        {
            var edge = whole.Edges[index];
            if (edge.ChildIndex == edge.ParentIndex)
            {
                continue;
            }

            var key = $"{Math.Min(edge.ChildIndex, edge.ParentIndex)}|{Math.Max(edge.ChildIndex, edge.ParentIndex)}";
            if (!lanes.TryGetValue(key, out var pair))
            {
                pair = [];
                lanes[key] = pair;
            }

            pair.Add(index);
        }

        return lanes;
    }

    /// <summary>How far this arrow stands from the straight line between its two cards, its lane within the pair.</summary>
    private static double LaneOffset(Dictionary<string, List<int>> lanes, CatalogGraphEdge edge, int index)
    {
        if (edge.ChildIndex == edge.ParentIndex)
        {
            return 0;
        }

        var key = $"{Math.Min(edge.ChildIndex, edge.ParentIndex)}|{Math.Max(edge.ChildIndex, edge.ParentIndex)}";

        return !lanes.TryGetValue(key, out var pair) || pair.Count < 2
            ? 0
            : (pair.IndexOf(index) - ((pair.Count - 1) / 2.0)) * LaneGap;
    }

    /// <summary>The arrow drawn again between two cards that no longer stand where they were routed.</summary>
    private static EdgeRoute DrawnRoute(
        int index,
        CatalogGraphEdge edge,
        NodePlacement[] cards,
        Dictionary<string, List<int>> lanes)
    {
        var child = cards[edge.ChildIndex];
        var parent = cards[edge.ParentIndex];
        if (edge.IsSelfReference)
        {
            return SelfRoute(index, child);
        }

        var lane = LaneOffset(lanes, edge, index);
        var start = BorderPoint(child, parent);
        var end = BorderPoint(parent, child);
        if (lane != 0)
        {
            (start, end) = LandedEnds(edge, child, parent, lane);
        }

        return new EdgeRoute(
            index,
            EEdgeShape.Line,
            EEdgeGeometry.Straight,
            [start, end],
            new GraphPoint((start.X + end.X) / 2, (start.Y + end.Y) / 2));
    }

    /// <summary>The two ends of an arrow that keeps its lane: off the border the straight line would have met.</summary>
    private static (GraphPoint Start, GraphPoint End) LandedEnds(
        CatalogGraphEdge edge,
        NodePlacement child,
        NodePlacement parent,
        double lane)
    {
        var across = parent.Centre.X - child.Centre.X;
        var down = parent.Centre.Y - child.Centre.Y;
        var length = Math.Sqrt((across * across) + (down * down));
        if (length == 0)
        {
            return (BorderPoint(child, parent), BorderPoint(parent, child));
        }

        // The lane is symmetric around the line, and it is measured the same way for both arrows of a pair
        // whoever's turn it is, so the pair never collapses into one line and never crosses itself.
        var low = edge.ChildIndex < edge.ParentIndex ? child : parent;
        var high = edge.ChildIndex < edge.ParentIndex ? parent : child;
        var normal = new GraphPoint(
            -(high.Centre.Y - low.Centre.Y) / length,
            (high.Centre.X - low.Centre.X) / length);
        var along = new GraphPoint(across / length, down / length);

        return (
            LaneBorderPoint(child, normal, lane, along),
            LaneBorderPoint(parent, normal, lane, new GraphPoint(-along.X, -along.Y)));
    }

    /// <summary>The point where a line running beside the straight way between two cards leaves a card.</summary>
    private static GraphPoint LaneBorderPoint(
        NodePlacement card,
        GraphPoint normal,
        double distance,
        GraphPoint along)
    {
        var startX = normal.X * distance;
        var startY = normal.Y * distance;
        var halfWidth = (card.Right - card.TopLeft.X) / 2;
        var halfHeight = (card.Bottom - card.TopLeft.Y) / 2;
        var reach = double.PositiveInfinity;
        if (along.X != 0)
        {
            reach = Math.Min(reach, (((along.X > 0 ? 1 : -1) * halfWidth) - startX) / along.X);
        }

        if (along.Y != 0)
        {
            reach = Math.Min(reach, (((along.Y > 0 ? 1 : -1) * halfHeight) - startY) / along.Y);
        }

        reach = Math.Max(0, reach);

        return new GraphPoint(card.Centre.X + startX + (along.X * reach), card.Centre.Y + startY + (along.Y * reach));
    }

    /// <summary>The point where the straight way from one card to another leaves the first card's border.</summary>
    private static GraphPoint BorderPoint(NodePlacement card, NodePlacement other)
    {
        var across = other.Centre.X - card.Centre.X;
        var down = other.Centre.Y - card.Centre.Y;
        var width = across == 0 ? double.PositiveInfinity : (card.Width / 2) / Math.Abs(across);
        var height = down == 0 ? double.PositiveInfinity : (card.Height / 2) / Math.Abs(down);
        var reach = Math.Min(width, height);

        return double.IsFinite(reach)
            ? new GraphPoint(card.Centre.X + (across * reach), card.Centre.Y + (down * reach))
            : card.Centre;
    }

    /// <summary>
    /// A table's own relation to itself, which the engine never routed because the card it joins was never
    /// arranged: one closed cubic carried off the card's right border, so the arrow comes back with the card
    /// rather than the card coming back with no arrow at all (rule 5).
    /// </summary>
    private static EdgeRoute SelfRoute(int index, NodePlacement card)
    {
        var on = new GraphPoint(card.Right, card.TopLeft.Y + (card.Height / 4));
        var away = new GraphPoint(card.Right + LoopReach, card.TopLeft.Y + (card.Height * 0.1));
        var back = new GraphPoint(card.Right + LoopReach, card.TopLeft.Y + (card.Height * 0.9));

        return new EdgeRoute(
            index,
            EEdgeShape.Loop,
            EEdgeGeometry.Loop,
            [on, away, back, on],
            new GraphPoint(card.Right + (LoopReach / 2), card.Centre.Y));
    }

    /// <summary>The drawing's own extent: the arranged picture, widened and lengthened by the cards outside it.</summary>
    private static (double Width, double Height) Extent(CatalogGraphLayout lattice, IReadOnlyList<NodePlacement> cards)
    {
        var right = 0d;
        var bottom = 0d;
        foreach (var card in cards)
        {
            right = Math.Max(right, card.Right);
            bottom = Math.Max(bottom, card.Bottom);
        }

        return (
            Math.Max(lattice.Width, right + GraphPlacementConstants.Margin),
            Math.Max(lattice.Height, bottom + GraphPlacementConstants.Margin));
    }

    /// <summary>
    /// What identifies one constraint across two numberings: the two tables it joins by their own references,
    /// its captured name, and the two column lists. The row a relation occupies is not identity, and the
    /// position an edge holds among the constraints of its pair is not either — the analyzer settles both
    /// against the model it was built from.
    /// </summary>
    /// <param name="Child">The catalog reference of the table that stores the value.</param>
    /// <param name="Parent">The catalog reference of the table the value comes from.</param>
    /// <param name="Name">The constraint's captured name.</param>
    /// <param name="Columns">The referencing columns, length-prefixed so two names cannot read as one.</param>
    /// <param name="ReferencedColumns">The referenced columns, stated the same way.</param>
    private sealed record EdgeKey(
        string Child,
        string Parent,
        string Name,
        string Columns,
        string ReferencedColumns)
    {
        /// <summary>States one edge of one model as the identity that survives renumbering.</summary>
        /// <param name="model">The model the edge was read from.</param>
        /// <param name="edge">The constraint.</param>
        /// <returns>Its identity.</returns>
        internal static EdgeKey Of(CatalogGraphModel model, CatalogGraphEdge edge) =>
            new(
                model.Nodes[edge.ChildIndex].Id,
                model.Nodes[edge.ParentIndex].Id,
                edge.Name,
                Listed(edge.Columns),
                Listed(edge.ReferencedColumns));

        private static string Listed(IReadOnlyList<string> values)
        {
            var text = new StringBuilder();
            foreach (var value in values)
            {
                text.Append(value.Length).Append(':').Append(value);
            }

            return text.ToString();
        }
    }
}
