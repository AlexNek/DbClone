using DbClone.UI.Models.CatalogGraph;
using DbClone.UI.Services.GraphAnalysis;

namespace DbClone.UI.Services.GraphLayout;

/// <summary>
/// Turns the analyzer's graph into a picture: every card placed, every relation routed, and the coordinates
/// absolute in the document's own space. The arrangement is chosen on the arrows it actually produced, so a
/// catalog whose relations already read top-down keeps that reading and a blocked relation is a curve around
/// the card in its way instead of a dog-leg.
/// </summary>
/// <remarks>
/// <para>
/// The engine is the orchestration boundary and nothing more: it sizes the cards, hands the facts to
/// <see cref="GraphLayoutSelector"/> and translates the chosen candidate into the coordinates the writers
/// consume. Placement, ports, routing, validation and scoring live in the components it calls, so a change to
/// any of them is invisible here.
/// </para>
/// <para>
/// What leaves this class is either a complete, valid picture or the explicit reason there is none. It is
/// never a partial one, and the elapsed-time watchdog never empties the answer: a search it cut short still
/// reports the cheapest complete arrangement it could reach, flagged as degraded.
/// </para>
/// </remarks>
internal sealed class GraphLayoutEngine
{
    /// <summary>
    /// The picture of a caller who states no places. <see cref="GraphReaderSeed.Place"/> answers
    /// <see langword="null"/> for it, so the delegating overload below runs the contest it always ran.
    /// </summary>
    private static readonly IReadOnlyDictionary<string, (double X, double Y)> NoPlaces =
        new Dictionary<string, (double X, double Y)>();

    /// <summary>Computes every card's position and every edge's route.</summary>
    /// <param name="model">The analyzed graph, and nothing else.</param>
    /// <param name="cancellation">The caller's own cancellation; it ends the request rather than degrading it.</param>
    /// <param name="timeLimit">
    /// The watchdog, <see cref="GraphSearchBudget.MaximumElapsedLayoutTime"/> when omitted. It bounds the search
    /// and not the picture: past it the answer is the cheapest complete arrangement, flagged degraded.
    /// </param>
    /// <returns>The picture, or the reason there is none.</returns>
    public GraphLayoutResult Compute(
        CatalogGraphModel model,
        CancellationToken cancellation = default,
        TimeSpan? timeLimit = null) =>
        Compute(model, NoPlaces, cancellation, timeLimit);

    /// <summary>
    /// Computes every card's position and every edge's route, with the reader's own picture entered as one more
    /// candidate: the places he left on the page become a draft the same probe, repair, validation and scoring
    /// judge as the six the engine makes (refactor 24, D1).
    /// </summary>
    /// <param name="model">The analyzed graph, which owns the table reference every place is keyed on.</param>
    /// <param name="places">
    /// Each table's top-left corner as the page states it, keyed by catalog reference. An empty dictionary — or
    /// one that leaves any card of this graph unstated — hands the contest nothing, and the run is the one this
    /// engine made before (plan D2).
    /// </param>
    /// <param name="cancellation">The caller's own cancellation; it ends the request rather than degrading it.</param>
    /// <param name="timeLimit">
    /// The watchdog, <see cref="GraphSearchBudget.MaximumElapsedLayoutTime"/> when omitted. It bounds the search
    /// and not the picture: past it the answer is the cheapest complete arrangement, flagged degraded.
    /// </param>
    /// <returns>The picture, or the reason there is none.</returns>
    public GraphLayoutResult Compute(
        CatalogGraphModel model,
        IReadOnlyDictionary<string, (double X, double Y)> places,
        CancellationToken cancellation = default,
        TimeSpan? timeLimit = null)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(places);

        // One clock for the whole request (refactor 27, D1): the search's watchdog, the reader's draft and the
        // label placement all answer to this token, so the stages beside the search stop with it instead of
        // running on after the deadline has already gone.
        var limit = timeLimit ?? GraphSearchBudget.MaximumElapsedLayoutTime;
        using var requestDeadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        if (limit >= TimeSpan.Zero)
        {
            requestDeadline.CancelAfter(limit);
        }

        if (model.Nodes.Count == 0)
        {
            return GraphLayoutResult.Success(
                new CatalogGraphLayout(
                    [],
                    [],
                    GraphPlacementConstants.Margin * 2,
                    GraphPlacementConstants.Margin * 2));
        }

        var words = GraphOriginWords.For(model.Origin.Kind);
        var ends = EndsPerNode(model);
        var widths = new double[model.Nodes.Count];
        for (var node = 0; node < widths.Length; node++)
        {
            // The text sets the width of a card; the arrows that meet it set a floor under that. A card
            // carrying more ends than its long sides hold would have to print two arrow heads on one
            // place, and the picture's first rule says it never does (see GraphPortAssigner.MinimumWidth).
            widths[node] = Math.Max(
                GraphCard.WidthOf(model.Nodes[node], words),
                GraphPortAssigner.MinimumWidth(ends[node], GraphCard.Height));
        }

        var profile = GraphLayoutProfile.From(model, widths);
        // The draft is built here and not further down because this is the only method on the path that holds a
        // model to join the references against: the selector and the seed list are each handed a profile, and a
        // profile states no table reference at all (plan D1, review E10).
        var outcome = new GraphLayoutSelector().Select(
            profile, cancellation: cancellation, timeLimit: timeLimit,
            reader: GraphReaderSeed.Place(model, profile, places, requestDeadline.Token),
            deadline: requestDeadline.Token);

        if (outcome.Best is not { } best)
        {
            // The caller's cancellation is not the machine running out of time, and the workflow says which
            // of the two happened beside the picture it could not replace.
            var kind = outcome.WasCancelled
                ? ELayoutFailureKind.Cancelled
                : outcome.WasTimedOut ? ELayoutFailureKind.LayoutTimeLimit : ELayoutFailureKind.NoValidLayout;

            return GraphLayoutResult.Failed(new GraphLayoutFailure(kind, outcome.Reports, outcome.GeometryEvaluations));
        }

        // The arrows are placed by the picture's own rules; the words a reader reveals come after them, because
        // a label answers to the ink around it and to nothing else. No port, route or crossing moves here. A
        // request the deadline has already outrun keeps the labels it placed and nothing throws: the cut is
        // carried into the picture's own note instead (refactor 27, D1).
        var routes = GraphLabelPlacement.Place(
            best.Layout.Nodes,
            best.Routes,
            profile.Edges,
            [.. model.Edges.Select(edge => edge.PictureLabel)],
            requestDeadline.Token);

        // The two stages outside the search answer to the same clock, so their cut is the request's own
        // degradation whether or not the search itself had to report one.
        var cut = requestDeadline.IsCancellationRequested && !cancellation.IsCancellationRequested;

        return GraphLayoutResult.Success(
            new CatalogGraphLayout(best.Layout.Nodes, routes, best.Layout.Width, best.Layout.Height),
            outcome.IsDegraded || cut,
            outcome.IsRough,
            GraphLayoutFacts.Of(best, profile, model, ends, outcome),
            outcome.WasTimeSliced);
    }

    /// <summary>How many arrow ends meet each card, counted as the border is dealt out to them.</summary>
    /// <param name="model">The analyzed graph.</param>
    /// <returns>One count per node, in node-index order.</returns>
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
}
