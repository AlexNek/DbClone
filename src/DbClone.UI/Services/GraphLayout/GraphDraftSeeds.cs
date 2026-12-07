namespace DbClone.UI.Services.GraphLayout;

/// <summary>Generates the bounded, ordered set of draft seeds one layout request tries.</summary>
internal static class GraphDraftSeeds
{
    /// <summary>Generates the seeds: ranked, radial, force-directed, wider force-directed, transposed force-directed, clustered.</summary>
    /// <param name="profile">The graph facts.</param>
    /// <param name="cancellation">Checked between seeds and force iterations.</param>
    /// <param name="maximum">How many seeds to make; the cheap path asks for the ranked one alone.</param>
    /// <param name="budget">The shared evaluation budget passed to the clustered seed; the request's standard
    /// cap when omitted, so a clustered maker never spends outside a budget it cannot report.</param>
    /// <param name="timeLeft">Reports the time remaining for the clustered seed; null when not needed.</param>
    /// <param name="clustering">When false, the clustered maker is not generated (nested per-cluster contests).</param>
    /// <param name="reader">The picture the reader left on the page, already built over <paramref name="profile"/>'s
    /// own numbering; it joins the contest ahead of every generated shape. Null when the page states no places, and
    /// then the list is exactly the six shapes it has always been (refactor 24, D4).</param>
    /// <returns><paramref name="reader"/> first when there is one, then at most <paramref name="maximum"/>
    /// generated drafts, in a fixed order.</returns>
    public static IReadOnlyList<GraphDraftLayout> Generate(
        GraphLayoutProfile profile,
        CancellationToken cancellation = default,
        int maximum = GraphSearchBudget.MaximumDraftSeeds,
        GraphEvaluationBudget? budget = null,
        Func<TimeSpan>? timeLeft = null,
        bool clustering = true,
        GraphDraftLayout? reader = null) =>
        [.. Each(profile, cancellation, maximum, budget, timeLeft, clustering, reader)];

    /// <summary>
    /// Generates the same shapes in the same order, one at a time: a caller that stops at the first shape it can
    /// use pays for that shape alone instead of making four it never asks for (refactor 27, D1 | D-27-6).
    /// </summary>
    /// <param name="profile">The graph facts.</param>
    /// <param name="cancellation">Checked before every maker.</param>
    /// <param name="maximum">How many generated seeds to offer, after the reader's.</param>
    /// <param name="budget">The shared evaluation budget passed to the clustered seed.</param>
    /// <param name="timeLeft">Reports the time remaining for the clustered seed; null when not needed.</param>
    /// <param name="clustering">When false, the clustered maker is not generated.</param>
    /// <param name="reader">The picture the reader left on the page, yielded first when there is one.</param>
    /// <returns>The reader's shape when there is one, then each generated draft that came out, in maker order.</returns>
    public static IEnumerable<GraphDraftLayout> Each(
        GraphLayoutProfile profile,
        CancellationToken cancellation = default,
        int maximum = GraphSearchBudget.MaximumDraftSeeds,
        GraphEvaluationBudget? budget = null,
        Func<TimeSpan>? timeLeft = null,
        bool clustering = true,
        GraphDraftLayout? reader = null)
    {
        ArgumentNullException.ThrowIfNull(profile);

        var makers = new List<Func<GraphDraftLayout?>>
        {
            () => GraphRankedSeed.Place(profile, cancellation),
            () => GraphRadialSeed.Place(profile, cancellation: cancellation),
            () => GraphForceSeed.Place(profile, GraphForceVariant.Standard, cancellation),
            () => GraphForceSeed.Place(profile, GraphForceVariant.Wide, cancellation),
            () => GraphForceSeed.Place(profile, GraphForceVariant.Transposed90, cancellation),
        };

        if (clustering)
        {
            makers.Add(() => GraphClusteredSeed.Place(
                profile,
                cancellation,
                budget ?? new GraphEvaluationBudget(GraphSearchBudget.MaximumGeometryEvaluations),
                timeLeft));
        }

        // The reader's shape enters the contest first, and ahead of the clamp below would be wrong: `maximum`
        // counts the six generated shapes, and the cheap path asks for `nearest + 1` of them by position
        // (review W2). Its place at the head of the list is the whole of what a person's intent buys — the
        // score's last key is the seed's ordinal, so the reader's picture is kept when nothing scores better
        // and is replaced the moment something does (plan D4).
        if (reader is not null)
        {
            yield return reader;
        }

        foreach (var make in makers.Take(Math.Clamp(maximum, 1, makers.Count)))
        {
            cancellation.ThrowIfCancellationRequested();
            if (make() is { } draft)
            {
                yield return draft;
            }
        }
    }
}
