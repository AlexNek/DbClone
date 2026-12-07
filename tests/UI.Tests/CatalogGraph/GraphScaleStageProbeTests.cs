using System.Diagnostics;
using System.Globalization;
using DbClone.UI.Services.GraphLayout;
using FluentAssertions;
using Xunit.Abstractions;

namespace UI.Tests.CatalogGraph;

/// <summary>
/// Refactor 27's Phase 0 probe (D1): the 1,000-table / 3,000-relation shape and the 79-table catalog priced stage
/// by stage, the milliseconds-per-evaluation rows the phase asks beside them, and the band fixture's score
/// comparison (P6). It asserts nothing, changes no score, bound, seed order or deadline, and exists so that the
/// numbers the plan asks for are measured instead of estimated. Its facts are Slow so the fast suite never pays
/// for them. Every stage runs under one request clock, the watchdog plus the cheap path, because a stage timed
/// without that clock reports a number no request can spend.
/// </summary>
[Collection("Graph quality characterization")]
[Trait("Speed", "Slow")]
public sealed class GraphScaleStageProbeTests(ITestOutputHelper output)
{
    private const int Tables = 1_000;
    private const int Relations = 3_000;
    private const int Ring = 40;

    // The selector's own probe and cheap-path allowances, stated here because two of them are private to it:
    // `ProbeBaseBudget` is internal (200), the per-edge probe share is 1 and the cheap path's evaluation cap is
    // 12 000 (`GraphLayoutSelector.cs`). The probe reads the selector's constant where it can and mirrors the
    // other two, and says so rather than inventing a number.
    private const int ProbeBudgetPerEdge = 1;
    private const int CheapEvaluations = 12_000;

    /// <summary>Where the table is written as it is measured, so a probe that is stopped still shows its rows.</summary>
    private static readonly string Folder = Path.GetTempPath();

    /// <summary>The file this fact writes; one per fact, so a later fact's table never truncates an earlier one's.</summary>
    private string _stage = string.Empty;

    private void Emit(string line)
    {
        output.WriteLine(line);
        File.AppendAllText(_stage, line + Environment.NewLine);
    }

    [Fact]
    public void The_thousand_table_shape_is_priced_stage_by_stage()
    {
        _stage = Path.Combine(Folder, "r27-phase0-stages.log");
        File.WriteAllText(_stage, string.Empty);
        var scale = GraphQualityFixtures.Profile(Tables, ScaleEdges());
        var (cards, routes) = Stages("scale 3k", scale, Relations);
        cards.Should().Be(scale.NodeCount, "P3: the request that found no complete candidate still draws every table");
        routes.Should().Be(scale.Edges.Count, "and every relation");

        Stages("catalog", GraphQualityFixtures.Profile(GraphQualityFixtures.Catalog), 96);
        Measurement("catalog", GraphQualityFixtures.Profile(GraphQualityFixtures.Catalog));

        // Assembly and label placement are priced at the probe's own card count on a chain, the one shape here with
        // a single component: the probe shape has two, and the catalog twenty, and the assembler needs one candidate
        // per component (plan Phase 0: "against the one-second share D1 binds it by").
        Assembly("assembly 1k", GraphQualityFixtures.Profile(Tables, ChainEdges()));
    }

    /// <summary>
    /// P6: the band fixture's ordered draft, repaired, against the seed the selector takes. It records two
    /// tuples and decides nothing — the gate's fate stays with <c>refactors/26</c> (plan D4).
    /// </summary>
    [Fact]
    public void The_band_fixture_scores_its_repaired_ordered_draft_against_the_winning_seed()
    {
        _stage = Path.Combine(Folder, "r27-phase0-band.log");
        File.WriteAllText(_stage, string.Empty);
        var profile = GraphQualityFixtures.Profile(11, BandEdges());
        Emit(Tuple("winner", new GraphLayoutSelector().Select(profile).Best!, profile, invoices: 4, orders: 6));

        var ordered = GraphRankedSeed.Place(profile);
        var probe = new GraphLayoutRepair(0).Repair(
            ordered, profile, new GraphEvaluationBudget(ProbeBudget(profile)), default, hunt: false);
        Emit(probe.IsSuccess
            ? Tuple("ordered probed", probe.Candidate!, profile, invoices: 4, orders: 6)
            : $"{"ordered probed",-18} {probe.Failures.Count} failures left");

        var cheapBudget = new GraphEvaluationBudget(CheapEvaluations);
        var cheap = new GraphLayoutRepair(GraphSearchBudget.MaximumCheapRepairRounds)
            .Repair(ordered, profile, cheapBudget, default, hunt: false);
        Emit(cheap.IsSuccess
            ? Tuple("ordered cheap", cheap.Candidate!, profile, invoices: 4, orders: 6)
            : $"{"ordered cheap",-18} {cheap.Failures.Count} failures, budgets: {string.Join(", ", cheap.ExhaustedBudgets)}");

        var fullBudget = new GraphEvaluationBudget(GraphSearchBudget.MaximumGeometryEvaluations);
        var full = new GraphLayoutRepair(GraphSearchBudget.MaximumRepairRounds)
            .Repair(ordered, profile, fullBudget, default, hunt: true);
        Emit(full.IsSuccess
            ? Tuple("ordered full", full.Candidate!, profile, invoices: 4, orders: 6)
            : $"{"ordered full",-18} {full.Failures.Count} failures, budgets: {string.Join(", ", full.ExhaustedBudgets)}");
    }

    /// <summary>
    /// Prices the stages the selector spends a request on, in the order it spends it, under one clock, and returns
    /// the cards and routes of the last-resort picture the walk ends on.
    /// </summary>
    private (int Cards, int Routes) Stages(string name, GraphLayoutProfile profile, int relations)
    {
        var bound = GraphSearchBudget.MaximumElapsedLayoutTime + GraphSearchBudget.MaximumCheapPathTime;
        using var clock = new CancellationTokenSource(bound);
        var budget = new GraphEvaluationBudget(GraphSearchBudget.MaximumGeometryEvaluations);
        Emit(string.Create(CultureInfo.InvariantCulture,
            $"{name}: {profile.NodeCount} tables, {profile.Edges.Count} relations, {profile.ComponentNodes.Count} components, one {bound.TotalSeconds:F0} s clock"));

        var shapes = new List<GraphDraftLayout>();
        var seeds = TimeSpan.Zero;
        using (var each = GraphDraftSeeds.Each(
            profile, clock.Token, GraphSearchBudget.MaximumDraftSeeds, budget,
            () => GraphSearchBudget.MaximumCheapPathTime, clustering: true).GetEnumerator())
        {
            while (true)
            {
                var watch = Stopwatch.StartNew();
                bool more;
                try
                {
                    more = each.MoveNext();
                }
                catch (OperationCanceledException)
                {
                    watch.Stop();
                    Emit(Row("seed", "cut", watch.Elapsed, 0, "the request clock fired between shapes"));
                    break;
                }

                watch.Stop();
                seeds += watch.Elapsed;
                if (!more)
                {
                    break;
                }

                shapes.Add(each.Current);
                Emit(Row("seed", each.Current.Name, watch.Elapsed, 0, $"{each.Current.Width:F0} x {each.Current.Height:F0}"));
            }
        }

        var probes = TimeSpan.Zero;
        var probeEvaluations = 0;
        foreach (var shape in shapes)
        {
            var probeBudget = new GraphEvaluationBudget(ProbeBudget(profile));
            var watch = Stopwatch.StartNew();
            var outcome = new GraphLayoutRepair(0).Repair(shape, profile, probeBudget, clock.Token, hunt: false);
            watch.Stop();
            probes += watch.Elapsed;
            probeEvaluations += probeBudget.Used;
            Emit(Row("probe", shape.Name, watch.Elapsed, probeBudget.Used, outcome.WasCancelled
                ? "cut by the request clock"
                : outcome.IsSuccess
                    ? $"{outcome.Candidate!.Routes.Count} routes, {outcome.Candidate.CrossingCount} crossings"
                    : $"{outcome.Failures.Count} failures left"));
            if (outcome.WasCancelled)
            {
                break;
            }
        }

        var cheap = TimeSpan.Zero;
        var cheapEvaluations = 0;
        GraphLayoutCandidate? complete = null;
        foreach (var shape in shapes)
        {
            var cheapBudget = new GraphEvaluationBudget(CheapEvaluations);
            var watch = Stopwatch.StartNew();
            var outcome = new GraphLayoutRepair(GraphSearchBudget.MaximumCheapRepairRounds)
                .Repair(shape, profile, cheapBudget, clock.Token, hunt: false);
            watch.Stop();
            cheap += watch.Elapsed;
            cheapEvaluations += cheapBudget.Used;
            complete ??= outcome.Candidate;
            Emit(Row("cheap repair", shape.Name, watch.Elapsed, cheapBudget.Used, outcome.WasCancelled
                ? "cut by the request clock"
                : outcome.IsSuccess
                    ? $"{outcome.Candidate!.Routes.Count} routes"
                    : $"{outcome.Failures.Count} failures, budgets: {string.Join(", ", outcome.ExhaustedBudgets)}"));
            if (outcome.WasCancelled)
            {
                break;
            }
        }

        var searched = seeds + probes + cheap;
        var searchedEvaluations = probeEvaluations + cheapEvaluations;
        var perEvaluation = searchedEvaluations == 0
            ? string.Empty
            : string.Create(CultureInfo.InvariantCulture, $" = {MillisecondsPerEvaluation(searched, searchedEvaluations):F3} ms per evaluation");
        Emit(string.Create(CultureInfo.InvariantCulture,
            $"{name} seeding + probing + cheap repair inside the clock: {searched.TotalSeconds:F2} s over {searchedEvaluations} evaluations{perEvaluation}"));

        if (complete is null)
        {
            Emit(Row("assembly", "skipped", TimeSpan.Zero, 0, "no complete candidate inside the clock"));
        }
        else if (profile.ComponentNodes.Count > 1)
        {
            Emit(Row("assembly", "skipped", TimeSpan.Zero, 0,
                $"{profile.ComponentNodes.Count} components; this walk holds one candidate, so the single-component 'band' row prices it"));
        }
        else
        {
            var parts = new List<(GraphSubgraph, GraphLayoutCandidate)> { (profile.Subgraph(0), complete) };
            var assemblyWatch = Stopwatch.StartNew();
            var layout = GraphLayoutAssembler.Assemble(profile, parts, complete.Name, budget.Used);
            assemblyWatch.Stop();
            Emit(Row("assembly", "one component", assemblyWatch.Elapsed, 0, $"{layout.Routes.Count} routes"));

            var labels = Enumerable.Repeat("fk_0000_00", relations).ToArray();
            var labelWatch = Stopwatch.StartNew();
            var routes = GraphLabelPlacement.Place(layout.Layout.Nodes, layout.Routes, profile.Edges, labels);
            labelWatch.Stop();
            Emit(Row("labels", "one component", labelWatch.Elapsed, 0, $"{routes.Count} labelled routes"));
        }

        var plainWatch = Stopwatch.StartNew();
        var plain = GraphRoughLayout.Of(profile);
        plainWatch.Stop();
        Emit(Row("rough fallback", "plain", plainWatch.Elapsed, 0, $"{plain.Layout.Nodes.Count} cards, {plain.Routes.Count} routes"));

        if (shapes.Count > 0)
        {
            // The shape the cheap path would rebuild: its own list never holds the clustered draft, so the first
            // generated shape stands in for it rather than the last one made (plan D1, NearestShape).
            var rebuilt = shapes[0];
            var shapeWatch = Stopwatch.StartNew();
            var shaped = GraphRoughLayout.Of(profile, rebuilt);
            shapeWatch.Stop();
            Emit(Row("rough fallback", rebuilt.Name, shapeWatch.Elapsed, 0, $"{shaped.Layout.Nodes.Count} cards, {shaped.Routes.Count} routes"));
        }

        return (plain.Layout.Nodes.Count, plain.Routes.Count);
    }

    /// <summary>
    /// Prices the assembly and the label placement at the probe's card count, on a single-component shape: the
    /// last-resort picture is a complete candidate for every table, so the assembler takes it as the one part.
    /// </summary>
    private void Assembly(string name, GraphLayoutProfile profile)
    {
        var plain = GraphRoughLayout.Of(profile);
        plain.Layout.Nodes.Should().HaveCount(profile.NodeCount, "the priced candidate covers every table");
        plain.Routes.Should().HaveCount(profile.Edges.Count, "and every relation");
        Emit(string.Create(CultureInfo.InvariantCulture,
            $"{name}: {profile.NodeCount} tables, {profile.Edges.Count} relations, {profile.ComponentNodes.Count} component, one candidate"));

        var parts = new List<(GraphSubgraph, GraphLayoutCandidate)> { (profile.Subgraph(0), plain) };
        var assemblyWatch = Stopwatch.StartNew();
        var layout = GraphLayoutAssembler.Assemble(profile, parts, plain.Name, 0);
        assemblyWatch.Stop();
        Emit(Row("assembly", plain.Name, assemblyWatch.Elapsed, 0, $"{layout.Routes.Count} routes"));

        var labels = Enumerable.Repeat("fk_0000_00", profile.Edges.Count).ToArray();
        var labelWatch = Stopwatch.StartNew();
        var routes = GraphLabelPlacement.Place(layout.Layout.Nodes, layout.Routes, profile.Edges, labels);
        labelWatch.Stop();
        Emit(Row("labels", plain.Name, labelWatch.Elapsed, 0, $"{routes.Count} labelled routes"));
    }

    private void Measurement(string name, GraphLayoutProfile profile)
    {
        var budget = new GraphEvaluationBudget(GraphSearchBudget.MaximumGeometryEvaluations);
        var watch = Stopwatch.StartNew();
        // The product's own request: no limit is passed, so the watchdog and the cheap path are the ones the app
        // gives a catalog (plan D1).
        var outcome = new GraphLayoutSelector().Select(profile, budget);
        watch.Stop();
        Emit(string.Create(CultureInfo.InvariantCulture,
            $"request {name,-10} {watch.Elapsed.TotalSeconds,7:F2} s, {budget.Used,7} evaluations = "
            + $"{MillisecondsPerEvaluation(watch.Elapsed, budget.Used):F3} ms per evaluation, "
            + $"degraded {outcome.IsDegraded}, rough {outcome.IsRough}, sliced {outcome.WasTimeSliced}"));
    }

    private string Tuple(string name, GraphLayoutCandidate candidate, GraphLayoutProfile profile, int invoices, int orders)
    {
        var score = GraphLayoutScore.Of(candidate, profile, 0);
        var under = candidate.Layout.Nodes[invoices].TopLeft.Y > candidate.Layout.Nodes[orders].TopLeft.Y;
        return string.Create(CultureInfo.InvariantCulture,
            $"{name,-18} {candidate.Name,-9} crossings {score.Crossings}, rank {score.RankViolations}, blocked {score.BlockedRelations}, "
            + $"cluster {score.ClusterOverlap:F0}, length {score.TotalLength:F0}, deviation {score.TotalDeviation:F0}, "
            + $"component {score.ComponentArea:F0}, canvas {score.CanvasArea:F0}, invoices under orders {under}");
    }

    private static int ProbeBudget(GraphLayoutProfile profile) =>
        GraphLayoutSelector.ProbeBaseBudget + (ProbeBudgetPerEdge * profile.Edges.Count);

    private static double MillisecondsPerEvaluation(TimeSpan elapsed, int evaluations) =>
        evaluations == 0 ? 0 : elapsed.TotalMilliseconds / evaluations;

    private static string Row(string stage, string name, TimeSpan elapsed, int evaluations, string note) =>
        string.Create(CultureInfo.InvariantCulture, $"{stage,-14} {name,-17} {elapsed.TotalSeconds,7:F3} s {evaluations,7} {note}");

    /// <summary>The edge list the plan's probe is built from: a ring, one hub everything points at, then gap joins.</summary>
    private static (int Child, int Parent)[] ScaleEdges()
    {
        var edges = new List<(int Child, int Parent)>(Relations);
        for (var table = 0; table < Ring && edges.Count < Relations; table++)
        {
            edges.Add((table, (table + 1) % Ring));
        }

        var hub = Ring;
        var fanIn = Math.Min(Tables - hub - 2, (Relations - edges.Count) / 2);
        for (var step = 0; step < fanIn && edges.Count < Relations; step++)
        {
            edges.Add((hub + 1 + step, hub));
        }

        for (var gap = 1; edges.Count < Relations; gap++)
        {
            for (var child = hub + 1; child + gap < Tables && edges.Count < Relations; child++)
            {
                edges.Add((child, child + gap));
            }
        }

        return [.. edges];
    }

    /// <summary>The band fixture of <c>GraphLayoutEngineTests</c>, as node indexes in its own declared order.</summary>
    private static (int Child, int Parent)[] BandEdges() =>
    [
        (0, 1), (4, 6), (5, 6), (5, 8), (5, 8), (6, 2), (6, 3), (7, 4), (9, 6), (9, 10),
    ];

    /// <summary>One chain of <see cref="Tables"/> tables, the single-component shape assembly is priced on.</summary>
    private static (int Child, int Parent)[] ChainEdges() =>
        [.. Enumerable.Range(0, Tables - 1).Select(table => (Child: table + 1, Parent: table))];
}
