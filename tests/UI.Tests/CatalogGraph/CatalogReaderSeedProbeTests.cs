using System.Diagnostics;
using System.Globalization;

using DbClone.UI.Models.CatalogGraph;
using DbClone.UI.Services.GraphAnalysis;
using DbClone.UI.Services.GraphLayout;

using FluentAssertions;
using Xunit.Abstractions;

namespace UI.Tests.CatalogGraph;

/// <summary>
/// Refactor 24's Phase 2 gate read on the engine's own instrument (plan §5 P6, and P1's claim that a picture
/// nobody handed states what it always stated): the <c>catalog</c> shape arranged on one build with the reader
/// draft out of the contest — twice in a row — and then with that draft in it, the places handed back being the
/// picture the earlier arm drew, which is what a <c>Re-arrange</c> of an untouched page states (plan D2's no-op).
/// </summary>
/// <remarks>
/// <para>
/// The repeat is the point and not padding: <c>catalog</c> is the one fixture whose selection reaches the
/// elapsed-time watchdog, so a run the machine arrives at late takes the cheap path and draws another picture.
/// The flags each arm reports — degraded, rough, time-sliced — together with its elapsed say whether a
/// difference came from a seventh applicant or from the clock, which is what the page baseline cannot tell by
/// itself.
/// </para>
/// <para>
/// It reports and never judges. No bound, score or seed selector moves because of what it prints, and P6's
/// question — whether the clustered draft keeps its place in the contest when a reader's draft joins it — is
/// answered by the counted applicant line rather than argued.
/// </para>
/// </remarks>
[Collection("Graph quality characterization")]
[Trait("Speed", "Slow")]
public sealed class CatalogReaderSeedProbeTests(ITestOutputHelper output)
{
    private static readonly IReadOnlyDictionary<string, (double X, double Y)> NoPlaces =
        new Dictionary<string, (double X, double Y)>();

    [Fact]
    public void The_catalog_picture_is_measured_with_the_readers_draft_out_of_the_contest_and_in_it()
    {
        var model = new CatalogGraphAnalyzer().Analyze(GraphQualityFixtures.View(GraphQualityFixtures.Catalog));

        var (untouched, first) = Compute(model, NoPlaces);
        Row("off, nothing stated", untouched, first);
        var (repeat, second) = Compute(model, NoPlaces);
        Row("off, nothing stated again", repeat, second);

        // Every card where the engine itself put it — the state an untouched page carries, and the one the
        // hand-over is gated on refusing until a card has actually been carried (plan D2).
        var stated = untouched.Layout!.Nodes.ToDictionary(
            spot => model.Nodes[spot.NodeIndex].Id,
            spot => (spot.TopLeft.X, spot.TopLeft.Y));
        var (handed, third) = Compute(model, stated);
        Row("on, his own picture handed back", handed, third);
    }

    private static (GraphLayoutResult Result, TimeSpan Elapsed) Compute(
        CatalogGraphModel model,
        IReadOnlyDictionary<string, (double X, double Y)> places)
    {
        var watch = Stopwatch.StartNew();
        var result = new GraphLayoutEngine().Compute(model, places);
        watch.Stop();
        result.IsSuccess.Should().BeTrue("the engine answers with a picture and not a refusal");

        return (result, watch.Elapsed);
    }

    private void Row(string arm, GraphLayoutResult result, TimeSpan elapsed)
    {
        var facts = result.Facts!;
        output.WriteLine(string.Join(" | ",
            arm, facts.Tables, facts.Relations, facts.Arrangement, facts.Crossings, facts.RankViolations,
            result.IsRough, result.IsDegraded, result.WasTimeSliced,
            $"clustered {facts.ClusteredComponents}/{facts.Clusters}",
            $"reader {facts.ReaderComponents}/{facts.Components}",
            $"{Millis(elapsed)} ms"));
        output.WriteLine($"{arm} applicants: {Applicants(facts.Seeds)}");
        output.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"{arm} canvas: {facts.Width:F1} x {facts.Height:F1}"));
        output.WriteLine($"{arm} seeds: {facts.Seeds}");
    }

    /// <summary>
    /// How many component contests each named seed entered on this run. The clustered draft losing its slot to a
    /// reader's draft is refactor 21's A2 mechanism, and this count is what shows whether it happened.
    /// </summary>
    private static string Applicants(string seeds) =>
        string.Join(", ", seeds.Split(" · ", StringSplitOptions.RemoveEmptyEntries)
            .Select(seed => seed[..seed.IndexOf(' ', StringComparison.Ordinal)])
            .GroupBy(name => name)
            .OrderByDescending(group => group.Count())
            .Select(group => $"{group.Key}×{group.Count()}"));

    private static string Millis(TimeSpan elapsed) =>
        elapsed.TotalMilliseconds.ToString("F0", CultureInfo.InvariantCulture);
}
