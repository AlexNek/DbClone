using System.Globalization;

using DbClone.UI.Services.GraphAnalysis;
using DbClone.UI.Services.GraphLayout;
using DbClone.UI.Services.Relationship;

using FluentAssertions;
using Xunit.Abstractions;

namespace UI.Tests.CatalogGraph;

/// <summary>
/// Refactor 26: the automatic picture of a catalog dominated by one many-relation table arrives searched and not
/// as the last-resort chords, with every card and every relation it holds painted. Everything here runs the
/// production pipeline — the real analyzer, the real engine, the real renderer — over the shape
/// <see cref="GraphQualityFixtures.WideFanView"/> states, with nothing switched off and no card a hand carried,
/// which is the case the reader gets when he opens the catalog and presses nothing.
/// </summary>
/// <remarks>
/// <para>
/// The numbers the assertions are held to are the ones refactor 24's checklist measured for the same shape on
/// the same tree before anything was changed to repair it (<c>artifacts/scratch/r25-wide-fan-arms.log</c>, arm
/// <c>a whole</c>): engine 313 crossings and <c>IsRough: true</c>, page 312 crossings and 60 relations drawn
/// behind a card they do not join, in 50.2 s. They are quoted as the recorded reference and never re-measured in
/// this run, because what is under test is exactly whether the shipped page still looks like that.
/// </para>
/// <para>
/// Nothing is taken out of the picture to obtain the arrangement: the counts the reader sees are the whole
/// catalog's — 55 cards and 76 relations painted, the same as on the rough page. A searched picture that lost a
/// table or a relation on its way is the failure this test exists to catch.
/// </para>
/// </remarks>
[Collection("Graph quality characterization")]
[Trait("Speed", "Slow")]
public sealed class RelationshipAutoArrangementTests(ITestOutputHelper output)
{
    /// <summary>Every table the wide-fan shape holds, and every relation it holds, however rough the picture.</summary>
    private const int Cards = 55;
    private const int Relations = 76;

    /// <summary>The page crossings the recorded rough wide-fan picture drew (arm <c>a whole</c>).</summary>
    private const int RecordedRoughCrossings = 312;

    /// <summary>Nothing switched off, which is the picture the reader is sent when he opens a catalog.</summary>
    private static readonly IReadOnlySet<int> NoChips = new HashSet<int>();

    /// <summary>
    /// Setting this to a folder writes the automatic wide-fan document there instead of judging anything, the way
    /// <see cref="GraphPageBaselineTests"/> records its rows: the picture a reader is to be asked to accept is
    /// looked at before it is agreed to.
    /// </summary>
    private const string PageVariable = "DBCLONE_WIDE_FAN_PAGE";

    [Fact]
    public void The_wide_fan_picture_arrives_searched_and_still_holds_every_card_and_relation()
    {
        var built = Builder().Build(GraphQualityFixtures.WideFanView());
        var page = Parse(built);

        Dump("wide-fan", built, page);
        Record(built);

        built.IsRough.Should().BeFalse(
            "a picture the search never finished is drawn as straight chords across every card, and that is the"
            + " picture the reader was sent: 312 page crossings, 60 relations behind a card, 50.2 s");
        page.PaintedCards.Should().Be(Cards, "the searched picture holds every table the catalog has");
        page.PaintedRelations.Should().Be(Relations, "and every relation the catalog has is drawn on it");
        page.Crossings.Should().BeLessThan(RecordedRoughCrossings,
            $"the searched picture is the one that replaced a page measured at {RecordedRoughCrossings} crossings");
    }

    [Fact]
    public void The_wide_fan_picture_is_the_same_one_the_search_answers_for_the_graph_it_was_handed()
    {
        // What the reader is sent is the arrangement the engine proves for the graph that was handed it, so the
        // document's own facts and the page it paints must agree.
        var built = Builder().Build(GraphQualityFixtures.WideFanView());

        built.Facts!.Arrangement.Should().NotBe("rough-ranked",
            "the arrangement the document reports is a searched one, not the fallback that replaces a whole page");
        built.Facts.Crossings.Should().BeLessThan(RecordedRoughCrossings,
            "and the crossings it counted are counted on that searched picture");
    }

    /// <summary>
    /// What a starved watchdog still answers with (measured, not assumed): one millisecond is not enough to
    /// search the picture, and the reader is still not left the last-resort chords — the picture is the cheap
    /// one and every card and relation still arrives. Timing is not an excuse for a page of chords.
    /// </summary>
    [Fact]
    public void A_watchdog_too_short_to_search_anything_still_holds_every_card_and_relation()
    {
        var built = Builder().Build(
            GraphQualityFixtures.WideFanView(), NoChips, default, TimeSpan.FromMilliseconds(1));
        var page = Parse(built);
        Dump("one millisecond", built, page);

        built.IsRough.Should().BeFalse(
            "a search that ran out of time still places the cards cheaply, which is a picture rather than the"
            + " last-resort chords drawn straight across every card");
        page.PaintedCards.Should().Be(Cards, "and the picture still answers for every table the catalog holds");
        page.PaintedRelations.Should().Be(Relations, "with every relation between those tables drawn");
    }

    /// <summary>
    /// The caller that asks for the plain arrangement by name is not argued with: a watchdog of zero is that
    /// request, and the graph the reader is handed is the whole one, every table inside the lattice it was
    /// laid out in.
    /// </summary>
    [Fact]
    public void The_picture_asked_for_plain_keeps_every_table_in_its_own_lattice()
    {
        var built = Builder().Build(GraphQualityFixtures.WideFanView(), NoChips, default, TimeSpan.Zero);
        Dump("plain", built, Parse(built));

        built.Facts!.Tables.Should().Be(Cards,
            "a picture asked for by name is drawn over the whole graph it was asked for");
        built.Facts.Relations.Should().Be(Relations, "and every relation is in the graph the layout was handed");
    }

    private void Dump(string arm, RelationshipDocumentResult built, GraphRenderedDocument page)
    {
        var facts = built.Facts!;
        output.WriteLine(string.Join(" | ",
            arm, built.IsRough, built.IsDegraded, facts.Arrangement, facts.Crossings, facts.RankViolations,
            $"{facts.Tables} tables | {facts.Relations} relations",
            $"{facts.ClusteredComponents}/{facts.Clusters}", $"{facts.Width.ToString("F1", CultureInfo.InvariantCulture)} x"
            + $" {facts.Height.ToString("F1", CultureInfo.InvariantCulture)}"));
        output.WriteLine(string.Join(" | ",
            "page", page.PaintedCards, page.PaintedRelations, page.Crossings, page.AllCrossings,
            page.HiddenRelations, page.MergedPortMarks, page.LabelsOnCards, page.Occlusions));
    }

    private static RelationshipDocumentBuilder Builder() =>
        new(new CatalogGraphAnalyzer(), new GraphLayoutEngine(), new CatalogGraphHtmlRenderer());

    /// <summary>Writes the automatic document under <see cref="PageVariable"/>, when a folder is named for it.</summary>
    /// <param name="built">The document the pipeline answered with.</param>
    private static void Record(RelationshipDocumentResult built)
    {
        var folder = Environment.GetEnvironmentVariable(PageVariable);
        if (string.IsNullOrWhiteSpace(folder))
        {
            return;
        }

        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "wide-fan-auto.html"), built.Document!.Html);
    }

    private static GraphRenderedDocument Parse(RelationshipDocumentResult result)
    {
        result.IsSuccess.Should().BeTrue($"the picture is drawn, not refused: {result.Failure?.Message}");

        return GraphRenderedDocument.Parse(result.Document!.Html);
    }
}
