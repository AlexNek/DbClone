using DbClone.UI.Models.CatalogGraph;

namespace DbClone.UI.Services.GraphLayout;

/// <summary>
/// The reader's own picture as a candidate: the places a person left on the page become a draft, and from here
/// the existing contest does everything — probe, repair, crossing removal, validate, score, assemble — on the
/// same terms as the six drafts the engine makes itself (refactor 24, D1). Nothing downstream learns that this
/// one came from a person, and nothing here holds an opinion about layout.
/// </summary>
/// <remarks>
/// <para>
/// Four mechanical rules (plan D5). Sizes come from the profile and never from the page, because the card the
/// reader saw may have been measured while a chip had thinned its arrow ends. The picture is translated so its
/// least left and least top edge land on the margin, so a drag off-canvas cannot hand a negative coordinate to
/// the writers. Identity is the table reference, joined through the model and not through the profile, which
/// states no reference at all — and a place naming a table the graph does not hold is simply dropped. Nothing is
/// pre-spread: cards stay as close together as the hand that put them there left them, and the draft is judged by
/// what the repair makes of it, like any other.
/// </para>
/// <para>
/// A draft is made once over the <b>whole-graph</b> numbering and sliced per component by <see cref="Rebase"/>,
/// because <see cref="GraphPlacementState.From"/> reads a draft positionally: a draft built against the other
/// numbering is silently mis-assigned rather than refused (review E3).
/// </para>
/// </remarks>
internal static class GraphReaderSeed
{
    /// <summary>The name the draft carries into the contest, and the name the seed line reports it by.</summary>
    public const string SeedName = "reader";

    /// <summary>
    /// Builds the reader's draft, or refuses it: no stated places, or one card of this graph left without a
    /// place, and the run takes the six drafts it always took (plan D2).
    /// </summary>
    /// <param name="model">The analyzed catalog, which owns the table reference every place is keyed on.</param>
    /// <param name="profile">The graph facts, which own the card widths — over the same graph as <paramref name="model"/>.</param>
    /// <param name="places">Each table's top-left corner as the page states it, keyed by catalog reference.</param>
    /// <param name="cancellation">The request's one clock; a cut answers with no draft instead of throwing.</param>
    /// <returns>The draft, or <see langword="null"/> when the page states no picture of its own or the request's
    /// deadline cut it.</returns>
    public static GraphDraftLayout? Place(
        CatalogGraphModel model,
        GraphLayoutProfile profile,
        IReadOnlyDictionary<string, (double X, double Y)> places,
        CancellationToken cancellation = default)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(places);

        // A profile carries no table reference, so the join needs the model it was built from; a mismatch is a
        // caller handing over two different graphs, and guessing which node meant what is the failure this file
        // must not make silently.
        if (model.Nodes.Count != profile.NodeCount)
        {
            throw new ArgumentException("The places are joined through the model the profile was built from.", nameof(model));
        }

        return places.Count == 0 ? null : Placed(model, profile, places, cancellation);
    }

    /// <summary>
    /// Carries the whole-graph draft onto one component's own numbering, which is the numbering the repair reads
    /// positionally, and re-applies the margin rule inside that component.
    /// </summary>
    /// <param name="draft">The draft <see cref="Place"/> built over the whole graph; passed through when null.</param>
    /// <param name="subgraph">The component, whose <c>Nodes</c> state which whole-graph card each local row is.</param>
    /// <returns>The component's draft, in local node order.</returns>
    public static GraphDraftLayout? Rebase(GraphDraftLayout? draft, GraphSubgraph subgraph)
    {
        ArgumentNullException.ThrowIfNull(subgraph);

        if (draft is null)
        {
            return null;
        }

        var cards = new NodePlacement[subgraph.Nodes.Count];
        for (var local = 0; local < subgraph.Nodes.Count; local++)
        {
            cards[local] = draft.Nodes[subgraph.Nodes[local]] with { NodeIndex = local };
        }

        return Draft(ToMargin(cards));
    }

    /// <summary>Places every card of the graph where the reader put it, at the width the engine gave it.</summary>
    private static GraphDraftLayout? Placed(
        CatalogGraphModel model,
        GraphLayoutProfile profile,
        IReadOnlyDictionary<string, (double X, double Y)> places,
        CancellationToken cancellation)
    {
        var cards = new NodePlacement[profile.NodeCount];
        for (var node = 0; node < cards.Length; node++)
        {
            // The request's clock is read per card: a draft cut halfway is no draft at all, which is the state
            // the engine already reports, and the searched pictures are not lost with it (refactor 27, D1).
            if (cancellation.IsCancellationRequested)
            {
                return null;
            }

            // The reference is the identity, exactly as Compose joins the two numberings; a card the page never
            // stated means the page does not describe this graph, and the draft is refused rather than patched.
            if (!places.TryGetValue(model.Nodes[node].Id, out var stated))
            {
                return null;
            }

            cards[node] = new NodePlacement(node, new GraphPoint(stated.X, stated.Y), profile.Widths[node], GraphCard.Height);
        }

        return Draft(ToMargin(cards));
    }

    /// <summary>Shifts a set of cards so its least left and least top edge stand on the margin.</summary>
    private static NodePlacement[] ToMargin(NodePlacement[] cards)
    {
        var left = cards.Min(card => card.TopLeft.X);
        var top = cards.Min(card => card.TopLeft.Y);
        var (dx, dy) = (GraphPlacementConstants.Margin - left, GraphPlacementConstants.Margin - top);

        return [.. cards.Select(card => card with { TopLeft = new GraphPoint(card.TopLeft.X + dx, card.TopLeft.Y + dy) })];
    }

    /// <summary>The draft a set of placed cards states: the cards, and the canvas that holds them plus a margin.</summary>
    private static GraphDraftLayout Draft(NodePlacement[] cards) =>
        new(
            SeedName,
            cards,
            cards.Max(card => card.Right) + GraphPlacementConstants.Margin,
            cards.Max(card => card.Bottom) + GraphPlacementConstants.Margin);
}
