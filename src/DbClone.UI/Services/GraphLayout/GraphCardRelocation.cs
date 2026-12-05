namespace DbClone.UI.Services.GraphLayout;

/// <summary>
/// The relocation pass: lifts one table off a crossing and sets it down somewhere else in its component — at the
/// centre of the tables it is joined to, on rings around that centre, or on rings around one of those tables —
/// the move a reader makes by dragging a card across the picture. The crossing passes before it only nudge a card
/// by a step, so a table standing on the wrong side of its hub keeps every crossing it causes; this pass is the
/// one that carries it over.
/// </summary>
/// <remarks>
/// Every trial is a whole placement evaluated by the production ports, router and validator, and only a complete,
/// valid layout with strictly fewer crossings is kept, so a relocation never costs a hard rule: no relation behind
/// a card, no card on another. Each pass keeps the first trial, in table and place order, that lowers the
/// crossings: a cheap pass reaches more tables inside its time slice than a pass that prices every place first.
/// The search ends when no trial helps, when the pass count or the evaluation budget runs out, or when the
/// caller's token fires.
/// </remarks>
internal sealed class GraphCardRelocation
{
    /// <summary>The ring angles tried around the centre of a table's neighbours.</summary>
    private const int CentreRingPoints = 8;

    /// <summary>The ring angles tried around each neighbour.</summary>
    private const int NeighbourRingPoints = 12;

    /// <summary>
    /// How much wider than tall a ring around a neighbour is: cards are wider than tall, so a round ring would
    /// stack them above and below far more tightly than beside.
    /// </summary>
    private const double RingAspect = 1.6;

    /// <summary>The most neighbours a table is relocated beside; a hub's ring would otherwise dwarf the pass.</summary>
    private const int MaximumNeighbourTargets = 8;

    /// <summary>What one trial may spend: a full route pass over the component, never a repair.</summary>
    private const int TrialBaseBudget = 200;

    private const int TrialBudgetPerEdge = 4;

    /// <summary>Relocates tables while that lowers the crossings.</summary>
    /// <param name="candidate">A complete valid layout of one component.</param>
    /// <param name="profile">The component's graph facts.</param>
    /// <param name="budget">The shared evaluation budget.</param>
    /// <param name="cancellation">Checked between trials.</param>
    /// <param name="improved">Receives each complete improvement before further trials can be interrupted.</param>
    /// <returns>The layout with the fewest crossings reached, or the input when no relocation helped.</returns>
    public GraphLayoutCandidate Relocate(
        GraphLayoutCandidate candidate,
        GraphLayoutProfile profile,
        GraphEvaluationBudget budget,
        CancellationToken cancellation = default,
        Action<GraphLayoutCandidate>? improved = null)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(budget);

        var best = candidate;
        var probe = new GraphLayoutRepair(0);
        var trialBudget = TrialBaseBudget + (TrialBudgetPerEdge * profile.Edges.Count);

        for (var pass = 0; pass < GraphSearchBudget.MaximumRelocationPasses && best.CrossingCount > 0; pass++)
        {
            GraphLayoutCandidate? found = null;
            var origin = GraphPlacementState.From(best.Layout, profile);

            foreach (var node in CrossedTables(best, profile))
            {
                foreach (var (x, y) in Targets(origin, profile, node))
                {
                    cancellation.ThrowIfCancellationRequested();
                    if (budget.IsExhausted)
                    {
                        return best;
                    }

                    var trial = origin.Clone();
                    trial.Move(node, x - trial.CentreX[node], y - trial.CentreY[node]);
                    trial.Settle(profile.Component[node]);

                    var spend = new GraphEvaluationBudget(Math.Min(trialBudget, budget.Limit - budget.Used), budget.Metrics);
                    var outcome = probe.Repair(trial.Assemble(best.Name), profile, spend, cancellation, hunt: false);
                    budget.Add(spend.Used);
                    if (outcome.WasCancelled)
                    {
                        throw new OperationCanceledException(cancellation);
                    }

                    if (outcome.Candidate is { } next && next.CrossingCount < best.CrossingCount)
                    {
                        found = next with { Moves = best.Moves + 1, Expansions = best.Expansions };
                        break;
                    }
                }

                if (found is not null)
                {
                    break;
                }
            }

            if (found is null)
            {
                break;
            }

            best = found;
            budget.Metrics.ObserveRepairMove();
            improved?.Invoke(best);
        }

        return best;
    }

    /// <summary>The tables at either end of a crossed relation, in table order.</summary>
    private static IEnumerable<int> CrossedTables(GraphLayoutCandidate candidate, GraphLayoutProfile profile) =>
        candidate.Crossings
            .Where(crossing => crossing.IsAdmissible)
            .SelectMany(crossing => new[]
            {
                profile.Edges[crossing.FirstEdge].Child, profile.Edges[crossing.FirstEdge].Parent,
                profile.Edges[crossing.SecondEdge].Child, profile.Edges[crossing.SecondEdge].Parent,
            })
            .Where(node => profile.Neighbours[node].Count > 0)
            .Distinct()
            .OrderBy(node => node)
            .ToArray();

    /// <summary>
    /// Where one table is tried: the centre of its neighbours and three rings around it, then two rings around
    /// each of its nearest neighbours, all in a fixed order so the same layout always tries the same places.
    /// </summary>
    private static IEnumerable<(double X, double Y)> Targets(GraphPlacementState state, GraphLayoutProfile profile, int node)
    {
        var step = GraphCard.Height + GraphPlacementConstants.CardGap;
        var neighbours = profile.Neighbours[node].Where(other => other != node).Distinct().ToArray();
        if (neighbours.Length == 0)
        {
            yield break;
        }

        var centreX = neighbours.Average(other => state.CentreX[other]);
        var centreY = neighbours.Average(other => state.CentreY[other]);
        yield return (centreX, centreY);

        foreach (var radius in new[] { step, 2 * step, 3 * step })
        {
            for (var point = 0; point < CentreRingPoints; point++)
            {
                var angle = point * 2 * Math.PI / CentreRingPoints;
                yield return (centreX + (radius * RingAspect * Math.Cos(angle)), centreY + (radius * Math.Sin(angle)));
            }
        }

        var nearest = neighbours
            .OrderBy(other => Math.Abs(state.CentreX[other] - state.CentreX[node]) + Math.Abs(state.CentreY[other] - state.CentreY[node]))
            .ThenBy(other => other)
            .Take(MaximumNeighbourTargets);
        foreach (var other in nearest)
        {
            foreach (var radius in new[] { 2 * step, 3 * step })
            {
                for (var point = 0; point < NeighbourRingPoints; point++)
                {
                    var angle = point * 2 * Math.PI / NeighbourRingPoints;
                    yield return (state.CentreX[other] + (radius * RingAspect * Math.Cos(angle)), state.CentreY[other] + (radius * Math.Sin(angle)));
                }
            }
        }
    }
}
