using System.Text.Json;

using FluentAssertions;
using Xunit.Abstractions;

namespace UI.Tests.CatalogGraph;

/// <summary>
/// The clock-free page baseline refactor 24's identity gate is diffed against (D2, P1, P9). None existed: the
/// repository committed one JSON under <c>tests/UI.Tests</c>, the quality bounds, which states thresholds and
/// never output, and the characterization dump is written only under an environment variable and serialises an
/// <em>engine</em> candidate's nodes and routes — not a page. So Phase 0 records, for every bounded fixture and
/// for <c>catalog</c>, the fingerprints of the picture block and the data island and the counts the reader sees,
/// and every later phase is held to those exact values: a picture the reader never carried a card on must come
/// back identical, with a seventh applicant in the contest or without one.
/// </summary>
/// <remarks>
/// Recording is explicit and out of the asserting path: set <c>DBCLONE_GRAPH_PAGE_BASELINE</c> to a folder and
/// the run writes one file per fixture instead of judging anything. The committed file is assembled from those,
/// so no value in it was typed by hand.
/// </remarks>
[Collection("Graph quality characterization")]
[Trait("Speed", "Slow")]
public sealed class GraphPageBaselineTests(ITestOutputHelper output)
{
    private const string BaselineFile = "GraphPageBaseline.json";
    private const string RecordVariable = "DBCLONE_GRAPH_PAGE_BASELINE";

    private static readonly JsonSerializerOptions Formatting = new() { WriteIndented = true };

    public static TheoryData<string> Fixtures => new([.. GraphQualityFixtures.Names, GraphQualityFixtures.Catalog]);

    /// <summary>
    /// The eight bounded fixtures, and <c>catalog</c> left out on purpose: its page is not run-stable at HEAD
    /// (deviation D-24-5), so a second clock-sensitive row would report a flake instead of a defect. The
    /// <c>catalog</c> arm of the identity claim is the measured A/B in refactor 24's checklist, which states
    /// exactly what it covers.
    /// </summary>
    public static TheoryData<string> BoundedFixtures => new([.. GraphQualityFixtures.Names]);

    [Theory]
    [MemberData(nameof(Fixtures))]
    public void The_page_of_a_picture_with_no_stated_places_is_the_recorded_one(string fixture)
    {
        var built = GraphPageBaseline.PageOfWithFacts(GraphQualityFixtures.View(fixture));
        var measured = GraphPageBaseline.Of(fixture, built.OrThrow().Html);
        var folder = Environment.GetEnvironmentVariable(RecordVariable);
        if (!string.IsNullOrWhiteSpace(folder))
        {
            Record(folder, measured);
            return;
        }

        AssertRecorded(measured, built.IsDegraded || built.WasTimeSliced);
    }

    /// <summary>
    /// Phase 3's identity guard (plan D2, P1): the <b>Re-arrange</b> command over a picture the reader never
    /// carried a card on answers with the recorded page — the same picture block, the same data island, the same
    /// cards and relations painted — because <c>moved &gt; 0</c> keeps his picture out of a contest he never
    /// entered. Asserted against the baseline Phase 0 committed, never against a value measured in this run.
    /// </summary>
    /// <remarks>
    /// This theory never records: it judges a command against the rows the command above established, so a run
    /// under <c>DBCLONE_GRAPH_PAGE_BASELINE</c> cannot move the reference it is held to.
    /// </remarks>
    [Theory]
    [MemberData(nameof(BoundedFixtures))]
    public void The_re_arranged_page_of_a_picture_no_hand_carried_is_the_recorded_one(string fixture)
    {
        var view = GraphQualityFixtures.View(fixture);
        var page = GraphPageBaseline.PageOf(view);
        var measured = GraphPageBaseline.Of(fixture, GraphPageBaseline.RearrangedPageOf(view, page));

        AssertRecorded(measured);
    }

    private void Record(string folder, GraphPageBaseline measured)
    {
        var json = JsonSerializer.Serialize(measured, Formatting);
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, measured.Fixture + ".json"), json);
        output.WriteLine(json);
    }

    /// <summary>
    /// Judges one measured row against the committed one. A build whose search a clock cut — the watchdog that
    /// ended the request, or a refinement pass that ran out of its share of it — drew what its machine reached,
    /// so its picture block is a fact about how fast the machine was rather than about the tree; that arm
    /// reports the cut and still holds the island and the painted counts to the recorded row. The engine states
    /// both cuts — <c>IsDegraded</c> for the request's watchdog and <c>WasTimeSliced</c> for a refinement pass
    /// that ran out of its share — and its own replay instruments refuse to compare a cut run's counts for the
    /// same reason.
    /// </summary>
    /// <param name="measured">The row this run states.</param>
    /// <param name="searchCut">Whether a clock ended the layout search that drew it.</param>
    private void AssertRecorded(GraphPageBaseline measured, bool searchCut = false)
    {
        var recorded = Read(measured.Fixture);

        if (searchCut)
        {
            output.WriteLine(
                $"{measured.Fixture}: a clock cut the search, so the picture block is what this machine reached "
                + "and is not compared; the island and the painted counts still are");
        }
        else
        {
            recorded.Picture.Should().Be(measured.Picture,
                $"{measured.Fixture}: the drawn picture states no clock, so it is the same page as the recorded one");
        }

        recorded.Island.Should().Be(measured.Island, $"{measured.Fixture}: the data island carries the same facts");
        recorded.PaintedCards.Should().Be(measured.PaintedCards, $"{measured.Fixture}: the same cards are painted");
        recorded.PaintedRelations.Should().Be(measured.PaintedRelations,
            $"{measured.Fixture}: the same relations are painted");
    }

    private static GraphPageBaseline Read(string fixture)
    {
        var path = Path.Combine(AppContext.BaseDirectory, BaselineFile);
        File.Exists(path).Should().BeTrue(
            $"the committed baseline is the reference, and it is written from a run rather than by hand"
            + $" — set {RecordVariable} to a folder and re-run to refresh it");
        using var document = JsonDocument.Parse(File.ReadAllText(path));

        return document.RootElement.GetProperty("fixtures").TryGetProperty(fixture, out var entry)
            ? entry.Deserialize<GraphPageBaseline>(Formatting)!
            : throw new InvalidOperationException($"{fixture} has no row in {BaselineFile}");
    }
}
