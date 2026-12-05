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
        GraphDraftLayout? reader = null)
    {
        ArgumentNullException.ThrowIfNull(profile);

        var makers = new List<Func<GraphDraftLayout?>>
        {
            () => GraphRankedSeed.Place(profile),
            () => GraphRadialSeed.Place(profile),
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

        var drafts = new List<GraphDraftLayout>();
        foreach (var make in makers.Take(Math.Clamp(maximum, 1, makers.Count)))
        {
            cancellation.ThrowIfCancellationRequested();
            var draft = make();
            if (draft is not null)
            {
                drafts.Add(draft);
            }
        }

        // The reader's shape enters the contest first, and ahead of the clamp above would be wrong: `maximum`
        // counts the six generated shapes, and the cheap path asks for `nearest + 1` of them by position
        // (review W2). Its place at the head of the list is the whole of what a person's intent buys — the
        // score's last key is the seed's ordinal, so the reader's picture is kept when nothing scores better
        // and is replaced the moment something does (plan D4).
        if (reader is not null)
        {
            drafts.Insert(0, reader);
        }

        return drafts;
    }
}
