using System.Diagnostics;
using System.Globalization;

using DbClone.Application.Relationship;
using DbClone.UI.Models.CatalogGraph;
using DbClone.UI.Services.GraphAnalysis;
using DbClone.UI.Services.GraphLayout;

using FluentAssertions;
using Xunit.Abstractions;

namespace UI.Tests.CatalogGraph;

/// <summary>
/// Refactor 24's Phase 0 gate, measured before any contest work claims a number (plan §6.1): the <c>wide-fan</c>
/// shape arranged three ways on one build of the engine — (a) whole, (b) with the hub taken out of the
/// computation and its fan back as border-to-border chords, (c) arm (b)'s settled placement with that fan
/// re-routed and the returning card widened to what its border holds. Each arm prints the engine row and the
/// page measures the plan's P0 and P8 are scored on.
/// </summary>
/// <remarks>
/// <para>
/// Arms (b) and (c) compose the document the way <c>RelationshipDocumentBuilder.Draw</c> does — the reduced
/// graph arranged, then <c>GraphStandingLayout.Compose</c> over the whole model — because no production entry
/// point takes a table exclusion yet; that is this refactor's Phase 3b. The re-route is the engine's own router
/// called with the contracts Phase 3b plans to hand it (the composed routes as <c>previous</c>, the whole-catalog
/// indexes of the returning relations as <c>again</c>, ports dealt over the whole relation list), so the number
/// is the pass's, not an approximation of it.
/// </para>
/// <para>
/// Two extra arms state what the design options are worth, measured rather than argued: <c>b-prime</c> is arm
/// (b) with the returning card widened and the fan left chorded, <c>d</c> is the same placement routed in a
/// full pass instead of a re-route, which is the arm that shows whether the kept chords are what blocks the fan.
/// </para>
/// <para>
/// It reports and never judges: no bound, score or seed selector moves because of what it prints, and the
/// recorded values land in the checklist's Measured values table.
/// </para>
/// </remarks>
[Collection("Graph quality characterization")]
[Trait("Speed", "Slow")]
public sealed class WideFanP0ProbeTests(ITestOutputHelper output)
{
    private static readonly DateTimeOffset NoClock = new(2026, 12, 3, 0, 0, 0, TimeSpan.Zero);

    private static readonly IReadOnlyDictionary<string, (double X, double Y)> NoPlaces =
        new Dictionary<string, (double X, double Y)>();

    private static readonly IReadOnlySet<int> NoChips = new HashSet<int>();

    [Fact]
    public void The_three_arms_state_their_engine_row_and_their_page_measures()
    {
        var view = GraphQualityFixtures.WideFanView();
        var whole = new CatalogGraphAnalyzer().Analyze(view);
        var hub = GraphQualityFixtures.WideFanId(GraphQualityFixtures.WideFanHub);
        var atHub = whole.Nodes.Select(node => node.Id == hub).ToArray();
        var excluded = new HashSet<string>(StringComparer.Ordinal) { hub };

        var (wholeRun, wholeElapsed) = Compute(whole);
        var reduced = new CatalogGraphAnalyzer().Analyze(view.Without(excluded));
        var (reducedRun, reducedElapsed) = Compute(reduced);

        var composed = GraphStandingLayout.Compose(
            whole, reduced, reducedRun.Layout!, NoPlaces, EStandingPlaces.Arrangement);
        var widened = Widened(whole, composed, atHub);
        var (rerouted, fallbacks, passElapsed) = ReroutedFan(whole, composed, atHub, false);
        var (full, fullFallbacks, fullElapsed) = ReroutedFan(whole, composed, atHub, true);

        Row("a whole", whole, wholeRun, wholeElapsed, Page(view, whole, wholeRun.Layout!), null);
        Row("b hub out, chorded", reduced, reducedRun, reducedElapsed, Page(view, whole, composed), null);
        Row("b-prime hub out, chorded, fan card widened", reduced, reducedRun, reducedElapsed, Page(view, whole, widened), null);
        Row("c hub out, fan re-routed", reduced, reducedRun, reducedElapsed, Page(view, whole, rerouted), (fallbacks, passElapsed));
        Row("d hub out, whole picture re-routed", reduced, reducedRun, reducedElapsed, Page(view, whole, full), (fullFallbacks, fullElapsed));
    }

    private static (GraphLayoutResult Result, TimeSpan Elapsed) Compute(CatalogGraphModel model)
    {
        var watch = Stopwatch.StartNew();
        var result = new GraphLayoutEngine().Compute(model);
        watch.Stop();
        result.IsSuccess.Should().BeTrue("the engine answers with a picture and not a refusal");

        return (result, watch.Elapsed);
    }

    /// <summary>
    /// The D6 pass over the existing pieces: widen the returning card, deal ports over the whole relation list,
    /// re-route only the returning relations, and write back nothing outside that set.
    /// </summary>
    private (CatalogGraphLayout Layout, int Fallbacks, TimeSpan Elapsed) ReroutedFan(
        CatalogGraphModel whole,
        CatalogGraphLayout composed,
        bool[] atHub,
        bool fullPass)
    {
        var returning = FanRelations(whole, atHub);
        var placed = Placed(composed, atHub, FanEnds(whole, atHub));

        var watch = Stopwatch.StartNew();
        var profile = GraphLayoutProfile.From(whole, placed.Select(node => node.Width).ToArray());
        var ports = GraphPortAssigner.Assign(placed, profile.Edges);
        ports.IsComplete.Should().BeTrue("the deal admits every end of the whole catalog over the settled placement");
        var router = new GraphNonOrthogonalRouter();
        var routed = fullPass
            ? router.Route(placed, profile, ports)
            : router.Reroute(placed, profile, ports, composed.Edges, returning.ToArray());
        watch.Stop();

        ReportRouting(fullPass ? "d" : "c", routed, returning);
        var (edges, fallbacks) = WrittenBack(composed, returning, routed);

        return (new CatalogGraphLayout(placed, edges, Extent(placed, true), Extent(placed, false)), fallbacks, watch.Elapsed);
    }

    /// <summary>The relations a pick takes out of the computation, by their whole-catalog index.</summary>
    private static HashSet<int> FanRelations(CatalogGraphModel whole, bool[] atHub) =>
        whole.Edges
            .Where(edge => atHub[edge.ChildIndex] || atHub[edge.ParentIndex])
            .Select(edge => edge.Index)
            .ToHashSet();

    /// <summary>How many arrow ends meet the picked card — the count a border is widened for.</summary>
    private static int FanEnds(CatalogGraphModel whole, bool[] atHub) =>
        whole.Edges.Sum(edge => (atHub[edge.ChildIndex] ? 1 : 0) + (atHub[edge.ParentIndex] ? 1 : 0));

    /// <summary>Arm (b) with only the widening: the fan stays chorded, the card grows to hold its ends.</summary>
    private static CatalogGraphLayout Widened(CatalogGraphModel whole, CatalogGraphLayout composed, bool[] atHub)
    {
        var placed = Placed(composed, atHub, FanEnds(whole, atHub));

        return new CatalogGraphLayout(placed, composed.Edges, Extent(placed, true), Extent(placed, false));
    }

    /// <summary>
    /// Only what the pass was asked to route is written back: outside the returning set the document keeps the
    /// route <c>Compose</c> handed over and never the entry the re-route answers for that index (plan D6).
    /// </summary>
    private static (List<EdgeRoute> Edges, int Fallbacks) WrittenBack(
        CatalogGraphLayout composed,
        HashSet<int> returning,
        GraphRoutingResult routed)
    {
        var fallbacks = 0;
        var edges = new List<EdgeRoute>(composed.Edges.Count);
        for (var index = 0; index < composed.Edges.Count; index++)
        {
            if (returning.Contains(index) && routed.Routes[index] is { } found)
            {
                edges.Add(found);
                continue;
            }

            fallbacks += returning.Contains(index) ? 1 : 0;
            edges.Add(composed.Edges[index]);
        }

        return (edges, fallbacks);
    }

    private void ReportRouting(string arm, GraphRoutingResult routed, HashSet<int> returning)
    {
        foreach (var group in routed.Failures.GroupBy(failure => failure.Kind).OrderBy(group => group.Key.ToString()))
        {
            var inFan = group.Count(failure => returning.Contains(failure.EdgeIndex));
            output.WriteLine($"{arm} refused {group.Key} ×{group.Count()} ({inFan} of them a returning relation)");
        }

        output.WriteLine(
            $"{arm} re-route: complete {routed.IsComplete}, budget exhausted {routed.BudgetExhausted}, "
            + $"evaluations {routed.GeometryEvaluations}");
    }

    private static List<NodePlacement> Placed(CatalogGraphLayout composed, bool[] atHub, int ends)
    {
        var wide = GraphPortAssigner.BorderWidth(ends);
        var placed = new List<NodePlacement>(composed.Nodes.Count);
        for (var index = 0; index < composed.Nodes.Count; index++)
        {
            var spot = composed.Nodes[index];
            placed.Add(atHub[index] ? spot with { Width = Math.Max(spot.Width, wide) } : spot);
        }

        return placed;
    }

    private static double Extent(IReadOnlyList<NodePlacement> placed, bool horizontal)
    {
        var margin = GraphPlacementConstants.Margin;

        return placed.Max(spot => horizontal ? spot.TopLeft.X + spot.Width : spot.Bottom) + margin;
    }

    private static string Page(RelationshipGraphView view, CatalogGraphModel whole, CatalogGraphLayout layout) =>
        new CatalogGraphHtmlRenderer().Render(view, whole, layout, NoClock, whole, NoChips);

    private void Row(
        string arm,
        CatalogGraphModel engine,
        GraphLayoutResult result,
        TimeSpan elapsed,
        string html,
        (int Fallbacks, TimeSpan Elapsed)? pass)
    {
        var facts = result.Facts!;
        var page = GraphRenderedDocument.Parse(html);
        output.WriteLine(string.Join(" | ",
            arm, engine.Nodes.Count, engine.Edges.Count, facts.Arrangement, facts.Crossings, facts.RankViolations,
            result.IsRough, result.IsDegraded, $"{facts.ClusteredComponents}/{facts.Clusters}",
            $"{elapsed.TotalMilliseconds.ToString("F0", CultureInfo.InvariantCulture)} ms"));
        output.WriteLine(string.Join(" | ",
            "page", page.PaintedCards, page.PaintedRelations, page.Crossings, page.AllCrossings,
            page.HiddenRelations, page.MergedPortMarks, page.LabelsOnCards, page.Occlusions,
            pass is { } taken
                ? $"{taken.Fallbacks} fell back in {taken.Elapsed.TotalMilliseconds.ToString("F0", CultureInfo.InvariantCulture)} ms"
                : "no extra pass"));
        output.WriteLine($"{arm} seeds: {facts.Seeds}");
        output.WriteLine($"{arm} canvas: {facts.Width.ToString("F1", CultureInfo.InvariantCulture)} x {facts.Height.ToString("F1", CultureInfo.InvariantCulture)}");
    }
}
