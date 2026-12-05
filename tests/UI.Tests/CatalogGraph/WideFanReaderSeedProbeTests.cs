using System.Diagnostics;
using System.Globalization;

using DbClone.UI.Models.CatalogGraph;
using DbClone.UI.Services.GraphAnalysis;
using DbClone.UI.Services.GraphLayout;

using FluentAssertions;
using Xunit.Abstractions;

namespace UI.Tests.CatalogGraph;

/// <summary>
/// Refactor 24's P2 read on the engine's own instrument (plan §5 P2): the <c>wide-fan</c> shape arranged once with
/// nothing stated and once with the reader's hand-placed picture handed in (<see cref="WideFanHandPlaces"/>), and
/// scored on the <strong>per-component seed line</strong> rather than on <c>Facts.Arrangement</c> — which names a
/// multi-component picture <c>assembled</c> whoever won its parts (plan D4, review E4).
/// </summary>
/// <remarks>
/// <para>
/// The shape is the one a person actually arranged (9 components: one reached graph and the tables no relation
/// touches), so it is the shape where "the reader's draft wins every component it enters" can fail on a real
/// group rather than on a single card. <c>Facts.ReaderComponents</c> is counted from the per-component winners
/// (<c>GraphLayoutFacts.Of</c>, L95) and its denominator is <c>Facts.Components</c>; the applicants line counts how
/// many contests each seed joined, which is what separates a draft that lost from one that never ran.
/// </para>
/// <para>
/// It reports and never judges: no bound, score or seed selector moves because of what it prints, and the two
/// arms differ only in the places argument — <c>Compute</c> builds the reader draft from them and the contest
/// itself is unchanged.
/// </para>
/// </remarks>
[Collection("Graph quality characterization")]
[Trait("Speed", "Slow")]
public sealed class WideFanReaderSeedProbeTests(ITestOutputHelper output)
{
    private static readonly IReadOnlyDictionary<string, (double X, double Y)> NoPlaces =
        new Dictionary<string, (double X, double Y)>();

    [Fact]
    public void The_wide_fan_picture_is_scored_on_the_per_component_seed_line_and_not_on_its_name()
    {
        var model = new CatalogGraphAnalyzer().Analyze(GraphQualityFixtures.WideFanView());

        var (untouched, first) = Compute(model, NoPlaces);
        Row("off, nothing stated", untouched, first);
        untouched.Facts!.ReaderComponents.Should().Be(0,
            "a page that states nothing hands the contest the shapes it always handed");

        var (handed, second) = Compute(model, WideFanHandPlaces.Places);
        Row("on, the hand-placed picture", handed, second);

        // The transcribed page states all 55 cards, so his draft enters every component the contest reaches. Which
        // components those were on this run — the whole shape is the one fixture that can stop short of reporting
        // its largest group — is what the printed reader/total pair records, and P2 is scored from it.
        handed.Facts!.ReaderComponents.Should().BeGreaterThan(0,
            "a draft placed on every card has to win the components it entered, or the wiring is not reaching this shape");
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
    /// How many component contests each named seed entered on this run, so a reader draft that is absent from a
    /// component is not mistaken for one that lost it.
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
