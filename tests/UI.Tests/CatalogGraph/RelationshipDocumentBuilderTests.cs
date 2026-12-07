using DbClone.Application.Relationship;
using DbClone.UI.Models.CatalogGraph;
using DbClone.UI.Services.GraphAnalysis;
using DbClone.UI.Services.GraphLayout;
using DbClone.UI.Services.Relationship;

using FluentAssertions;
using Xunit.Abstractions;

namespace UI.Tests.CatalogGraph;

/// <summary>
/// Refactor 24, D2 and D3: the builder enters the reader's own picture in the arrangement's contest only where
/// his gesture asked for it. Every fact is stated on the contest's own account of who ran — the seed line and the
/// arrangement's recorded name — and never on a layout value, because what is under test is whether his places
/// reached the arrangement's <c>Compute</c> at all.
/// </summary>
/// <remarks>
/// Three bounds hold the hand-over in, and each is a case here: the <b>Re-arrange</b> gesture and no other (a
/// <b>Re-read</b> answers <see cref="EStandingPlaces.Picture"/> and places nothing of its own, refactor 23 D3);
/// at least one card a hand carried, because the page states a painted place for every card it holds whether he
/// moved one or not; and no cluster switched off, because the compacted hole is arranged over the picture his
/// places were painted under. The builder, the analyzer and every writer are the real ones.
/// </remarks>
public sealed class RelationshipDocumentBuilderTests
{
    private readonly ITestOutputHelper _output;

    public RelationshipDocumentBuilderTests(ITestOutputHelper output) => _output = output;

    /// <summary>The schema whose cluster the reader can switch off, and whose two tables leave the picture.</summary>
    private const string Left = "test_left";

    /// <summary>The schema that stays on screen.</summary>
    private const string Right = "test_right";

    /// <summary>The one card the reader's hand carried aside, in the schema that stays on screen.</summary>
    private const string CarriedTable = "test_table0021";

    /// <summary>Where his hand left that card: off every grid the arrangement draws on.</summary>
    private static readonly (double X, double Y) CarriedPlace = (4_000, 4_000);

    [Fact]
    public void The_picture_a_hand_carried_enters_the_contest_on_the_re_arrangement()
    {
        // Arrange — the catalog opened whole, then the button pressed over a page with one card carried aside.
        var view = Catalog().Build();
        var whole = Analyze(view);
        var standing = new GraphPlacement(HeldPlaces(view, whole), new HashSet<int>(), 1);

        // Act
        var built = Builder().Build(view, standing, EStandingPlaces.Arrangement);
        var alone = Builder().Build(view);

        // Assert — his shape ran, and it ran first: the seed line states the applicants in the order they stood.
        Dump("re-arranged, nothing off", built);
        Dump("same view, no places stated", alone);
        built.IsSuccess.Should().BeTrue($"the picture is drawn, not refused: {built.Failure?.Message}");
        built.Facts!.Seeds.Should().StartWith($"{GraphReaderSeed.SeedName} ",
            "the picture he carried is one more candidate, entered at the head of the list");
        built.Facts.Arrangement.Should().Be("ranked",
            "his picture buys a place in the contest and never the win (plan D1): the search still keeps its own draft");
        built.Facts.ReaderComponents.Should().Be(0, "and the account of the contest says his draft won no component");

        // And the same catalog arranged without his picture is the picture this refactor found before (D2).
        alone.Facts!.Seeds.Should().NotContain(GraphReaderSeed.SeedName);
        alone.Facts.Arrangement.Should().Be("ranked");
    }

    [Fact]
    public void A_re_read_of_the_same_picture_hands_the_arrangement_nothing()
    {
        // Arrange — the page carries a card aside, and the reader presses Re-read instead of Re-arrange.
        var view = Catalog().Build();
        var whole = Analyze(view);
        var places = HeldPlaces(view, whole);

        // Act — one statement, the two commands that answer to it.
        var reRead = Builder().Build(view, new GraphPlacement(places, new HashSet<int>(), 1), EStandingPlaces.Picture);
        var reArranged = Builder().Build(view, new GraphPlacement(places, new HashSet<int>(), 1), EStandingPlaces.Arrangement);

        // Assert — the re-read never asks him to contest anything: the contest is the drafts it always ran…
        Dump("re-read of a carried picture", reRead);
        Dump("re-arranged, nothing off", reArranged);
        reRead.IsSuccess.Should().BeTrue();
        reRead.Facts!.Seeds.Should().NotContain(GraphReaderSeed.SeedName,
            "a re-read reads facts and re-places nothing, so his picture is not entered on this command (D2)");
        reRead.Facts.ReaderComponents.Should().Be(0);

        // …and it places what the page holds, the carried card included — refactor 23's contract, untouched.
        var page = Parse(reRead);
        Place(page, whole, Right, CarriedTable).Should().Be(CarriedPlace, "the place the page states owns the card");
        Place(page, whole, Left, "test_table0010").Should()
            .Be(places[Id(Left, "test_table0010")], "and every other card the page holds stays where it stands");

        // The gesture half of the gate is what separates the two answers on one statement.
        reArranged.Facts!.Seeds.Should().StartWith($"{GraphReaderSeed.SeedName} ");
    }

    [Fact]
    public void A_picture_no_hand_carried_states_no_places_at_all()
    {
        // Arrange — the same page, the same places, and the count the page answers with when nobody moved a card.
        var view = Catalog().Build();
        var whole = Analyze(view);
        var places = HeldPlaces(view, whole);
        var standing = new GraphPlacement(places, new HashSet<int>());

        // Act
        var built = Builder().Build(view, standing, EStandingPlaces.Arrangement);
        var alone = Builder().Build(view);

        // Assert — the untouched picture keeps the drafts it always ran, and the arrangement it always chose.
        Dump("carried places, moved == 0", built);
        Dump("same view, no places stated", alone);
        standing.Moved.Should().Be(0, "a generated page has carried no card by hand");
        built.IsSuccess.Should().BeTrue();
        built.Facts!.Seeds.Should().NotContain(GraphReaderSeed.SeedName,
            "the page states a place for every card whether he moved one or not, so the count and nothing else decides");
        built.Facts.Arrangement.Should().Be(alone.Facts!.Arrangement,
            "and the picture is the one built with no places handed over at all");
        built.Facts.Crossings.Should().Be(alone.Facts.Crossings);
    }

    [Fact]
    public void A_switched_off_cluster_keeps_refactor_23_picture()
    {
        // Arrange — he carried a card aside AND switched a cluster off, then pressed Re-arrange (D3).
        var view = Catalog().Build();
        var whole = Analyze(view);
        var left = Chip(whole, Left);
        var places = HeldPlaces(view, whole);
        var standing = new GraphPlacement(places, new HashSet<int> { left }, 1);

        // Act — his statement, and the same button over the same selection with nothing carried.
        var built = Builder().Build(view, standing, EStandingPlaces.Arrangement);
        var compacted = Builder().Build(view, new HashSet<int> { left });

        // Assert — the hand-over is bounded to a chip and not widened by a carried card: the shown cards keep the
        // compact places the arrangement gave them, and the hidden ones the place he last saw (refactor 23, D1).
        Dump("chip off, a card carried", built);
        Dump("chip off, nothing carried", compacted);
        built.IsSuccess.Should().BeTrue();
        built.Facts!.Arrangement.Should().Be("ranked",
            "the recorded name of this arm, which is the name the same button answers with nothing carried");
        built.Facts.Seeds.Should().NotContain(GraphReaderSeed.SeedName,
            "a picture arranged around a hole was not measured over the cards his places stand on");
        var page = Parse(built);
        var reference = Parse(compacted);
        foreach (var table in new[] { "test_table0020", "test_table0021", "test_table0022" })
        {
            Place(page, whole, Right, table).Should().Be(Place(reference, whole, Right, table),
                $"{table} is compacted into the room the hide left, exactly as the recorded gesture drew it");
        }

        foreach (var table in new[] { "test_table0010", "test_table0011" })
        {
            Place(page, whole, Left, table).Should().Be(places[Id(Left, table)],
                $"{table} returns to the place the reader last saw it at");
        }
    }

    /// <summary>The places a page states after one of its cards was carried aside.</summary>
    /// <param name="view">The graph as the reader hands it over.</param>
    /// <param name="whole">The analyzed catalog the page was drawn from.</param>
    /// <returns>One painted place per card, the carried one moved.</returns>
    private static IReadOnlyDictionary<string, (double X, double Y)> HeldPlaces(
        RelationshipGraphView view,
        CatalogGraphModel whole)
    {
        var held = new Dictionary<string, (double X, double Y)>(Places(Parse(Builder().Build(view)), whole), StringComparer.Ordinal);
        held[Id(Right, CarriedTable)] = CarriedPlace;

        return held;
    }

    /// <summary>The painted place of every card a document draws, keyed by the catalog's own reference.</summary>
    private static IReadOnlyDictionary<string, (double X, double Y)> Places(
        GraphRenderedDocument document,
        CatalogGraphModel whole)
    {
        var places = new Dictionary<string, (double X, double Y)>(StringComparer.Ordinal);
        foreach (var node in whole.Nodes)
        {
            var card = document.CardPlaces[node.Index];
            places[node.Id] = (card.TopLeft.X, card.TopLeft.Y);
        }

        return places;
    }

    /// <summary>The place one document draws a table at, named by its catalog reference.</summary>
    private static (double X, double Y) Place(
        GraphRenderedDocument document,
        CatalogGraphModel whole,
        string schema,
        string table)
    {
        var card = document.CardPlaces[whole.NodeIndexesById[Id(schema, table)]];

        return (card.TopLeft.X, card.TopLeft.Y);
    }

    private static GraphRenderedDocument Parse(RelationshipDocumentResult result)
    {
        result.IsSuccess.Should().BeTrue($"the picture is drawn, not refused: {result.Failure?.Message}");

        return GraphRenderedDocument.Parse(result.Document!.Html);
    }

    /// <summary>Writes the arm's own account of the contest it ran.</summary>
    private void Dump(string arm, RelationshipDocumentResult result) => _output.WriteLine(
        $"{arm}: {result.Facts!.Arrangement} | reader {result.Facts.ReaderComponents}/{result.Facts.Components} | {result.Facts.Seeds}");

    /// <summary>The bar's own number for a schema chip.</summary>
    private static int Chip(CatalogGraphModel whole, string schema) =>
        whole.Chips.Single(chip => chip.Kind == EClusterChipKind.Schema && chip.Label == schema).Index;

    private static CatalogGraphModel Analyze(RelationshipGraphView view) => new CatalogGraphAnalyzer().Analyze(view);

    private static RelationshipDocumentBuilder Builder() =>
        new(new CatalogGraphAnalyzer(), new GraphLayoutEngine(), new CatalogGraphHtmlRenderer());

    private static string Id(string schema, string table) => CatalogGraphFixture.TableId(schema, table);

    private static RelationshipColumnView Column(string name) =>
        new(name, "integer", false, true, false, false, null);

    /// <summary>Five tables over two schemas, each holding a table the other points at.</summary>
    private static CatalogGraphFixture Catalog() =>
        CatalogGraphFixture.Create()
            .Table(Left, "test_table0010", 40, Column("id"), Column("hub_id"))
            .Table(Left, "test_table0011", 2, Column("id"))
            .Table(Right, "test_table0020", 5, Column("id"))
            .Table(Right, CarriedTable, 3_000, Column("id"), Column("parent_id"))
            .Table(Right, "test_table0022", 7, Column("id"), Column("parent_id"))
            .Edge(Id(Left, "test_table0011"), Id(Left, "test_table0010"), "test_fk0000", ["test_parent_id"], ["id"])
            .Edge(Id(Left, "test_table0010"), Id(Right, "test_table0020"), "test_fk0001", ["test_parent_id"], ["id"])
            .Edge(Id(Right, CarriedTable), Id(Right, "test_table0020"), "test_fk0002", ["test_parent_id"], ["id"])
            .Edge(Id(Right, "test_table0022"), Id(Right, "test_table0020"), "test_fk0003", ["test_parent_id"], ["id"]);
}
