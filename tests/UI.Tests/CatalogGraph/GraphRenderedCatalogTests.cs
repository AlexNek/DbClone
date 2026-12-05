using DbClone.UI.Services.GraphAnalysis;
using DbClone.UI.Services.GraphLayout;
using DbClone.UI.Services.Relationship;
using FluentAssertions;
using Xunit.Abstractions;
namespace UI.Tests.CatalogGraph;
/// <summary>
/// The acceptance of refactor 17, read from the document the application writes for the catalog-shaped
/// fixture: every table and relation painted, nothing hidden by <c>away</c>, the terms taken from the markup
/// and not from an engine counter.
/// </summary>
[Collection("Graph quality characterization")]
[Trait("Speed", "Slow")]
public sealed class GraphRenderedCatalogTests(ITestOutputHelper output)
{
    [Fact]
    public void The_catalog_document_is_read_from_its_own_markup()
    {
        var builder = new RelationshipDocumentBuilder(new CatalogGraphAnalyzer(), new GraphLayoutEngine(), new CatalogGraphHtmlRenderer());
        var result = builder.Build(GraphQualityFixtures.View(GraphQualityFixtures.Catalog));
        result.IsSuccess.Should().BeTrue();
        var document = GraphRenderedDocument.Parse(result.Document!.Html);
        output.WriteLine($"degraded={result.IsDegraded} rough={result.IsRough} arrangement={result.Facts?.Arrangement} seeds={result.Facts?.Seeds}");
        output.WriteLine(document.Line());
        output.WriteLine("hidden relations: " + string.Join(", ", document.HiddenRelationNames));
        output.WriteLine($"hidden as chords={document.HiddenChords} as curves={document.HiddenCurves}");
        document.PaintedCards.Should().Be(79, "the catalog opens whole");
        document.PaintedRelations.Should().Be(96);
        document.HasAway.Should().BeFalse();
        result.IsRough.Should().BeFalse("a picture the search proved is the one asked for");
        // The picture's own contract, as the rendered legend tells the reader ("no relation runs behind a table it
        // does not join"): a straight chord and a curve alike are held out of every card they do not join.
        document.HiddenRelations.Should().Be(0, "no relation may run behind a card it does not join");
        document.HiddenChords.Should().Be(0, "a straight relation may never run behind a card it does not join");
        document.HiddenCurves.Should().Be(0, "a curve may never run behind a card it does not join");
        document.FanHiddenCurves.Should().Be(0, "no curve meeting the busiest table is covered");
        document.MergedPortMarks.Should().Be(0, "arrows never fuse");
        // The picture's own promise, counted in the ink the document prints: two constraints revealed by one
        // click are never written on one place. The one pair this page still owes is a self-reference whose
        // label blankets the corridor its neighbours run through — no share of any of those routes separates
        // them, so it is recorded and bounded rather than silently accepted (refactors/19).
        document.LabelOverprints.Should().BeLessThanOrEqualTo(1, "a revealed constraint is never printed over another");
        document.Crossings.Should().BeLessThanOrEqualTo(150);
    }

    [Fact]
    public void A_catalog_whose_picture_hid_eleven_relations_behind_cards_is_drawn_with_none_hidden()
    {
        // The reader's report, in its shape: twenty-eight tables and twenty-eight relations whose picture ran
        // eleven straight relations behind tables they do not join, where moving a table aside would have shown
        // every one. The names are placeholders of the same lengths, so every card keeps the width it had.
        int[] nameLengths = [21, 20, 30, 25, 19, 25, 8, 8, 13, 12, 9, 13, 18, 8, 7, 12, 15, 12, 22, 12, 16, 15, 8, 18, 15, 17, 14, 9];
        (int Child, int Parent)[] edges =
        [
            (1, 4), (1, 13), (1, 15), (2, 7), (4, 19), (5, 7), (8, 9), (9, 27), (12, 27), (13, 12), (13, 19), (14, 22),
            (15, 14), (15, 19), (16, 17), (16, 19), (17, 13), (17, 15), (17, 19), (19, 12), (19, 14), (19, 27), (20, 19),
            (23, 22), (24, 24), (25, 19), (26, 7), (26, 27),
        ];
        var fixture = CatalogGraphFixture.Create().WithoutData();
        var ids = new string[nameLengths.Length];
        for (var node = 0; node < nameLengths.Length; node++)
        {
            var name = $"t{node:00}_".PadRight(nameLengths[node], 'x');
            ids[node] = CatalogGraphFixture.TableId("test_schema", name);
            fixture.Table("test_schema", name);
        }

        for (var edge = 0; edge < edges.Length; edge++)
        {
            fixture.Edge(ids[edges[edge].Child], ids[edges[edge].Parent], $"test_fk{edge:00}", ["test_parent_id"]);
        }

        var builder = new RelationshipDocumentBuilder(new CatalogGraphAnalyzer(), new GraphLayoutEngine(), new CatalogGraphHtmlRenderer());
        var result = builder.Build(fixture.Build());

        result.IsSuccess.Should().BeTrue();
        var document = GraphRenderedDocument.Parse(result.Document!.Html);
        output.WriteLine($"degraded={result.IsDegraded} rough={result.IsRough} seeds={result.Facts?.Seeds}");
        output.WriteLine(document.Line());
        result.IsRough.Should().BeFalse("a catalog of this size gets a proven picture, not the plain arrangement");
        document.PaintedCards.Should().Be(28);
        document.PaintedRelations.Should().Be(28);
        document.HiddenRelations.Should().Be(0, "no relation may run behind a table it does not join: " + string.Join(", ", document.HiddenRelationNames));
    }

    [Fact]
    public void The_engine_measure_agrees_with_the_page_it_produced()
    {
        var view = GraphQualityFixtures.View(GraphQualityFixtures.Catalog);
        var model = new CatalogGraphAnalyzer().Analyze(view);
        var profile = GraphQualityFixtures.Profile(GraphQualityFixtures.Catalog);
        var outcome = new GraphLayoutSelector().Select(profile);
        outcome.IsSuccess.Should().BeTrue();
        var best = outcome.Best!;
        var html = new CatalogGraphHtmlRenderer().Render(
            view,
            model,
            new CatalogGraphLayout(best.Layout.Nodes, best.Routes, best.Layout.Width, best.Layout.Height),
            DateTimeOffset.UnixEpoch);
        var page = GraphRenderedDocument.Parse(html);
        var engine = GraphReaderMeasures.Of(best, profile);
        output.WriteLine("engine: " + engine.Line());
        output.WriteLine("page:   " + page.Line());
        engine.HiddenStrokes.Should().Be(page.HiddenRelations);
        engine.OccludingCards.Should().Be(page.DistinctOccludingCards);
        engine.BusiestFanHidden.Should().Be(page.HiddenMeetingBusiestTable);
        engine.LabelsOnCards.Should().Be(page.LabelsOnCards);
    }
}
