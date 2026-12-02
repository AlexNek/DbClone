using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

using DbClone.Application.Relationship;
using DbClone.UI.Models.CatalogGraph;
using DbClone.UI.Services;
using DbClone.UI.Services.GraphLayout;
using DbClone.UI.Services.Relationship;

using FluentAssertions;

namespace UI.Tests.CatalogGraph;

/// <summary>
/// Refactor 23, D1, D2 and D3: every document states the whole catalog, so the picture a **Re-arrange** builds
/// carries the cards the reader switched off — each at the place it was painted at in the picture on screen —
/// while the engine still arranges only what is shown (refactor 22, T28). A **Re-read** hands the same cards
/// back and moves none of them: the page's own picture owns their places, and only a table that arrived is
/// stood by the arrangement. The join between the two numberings is the catalog's own reference for a table,
/// never the row a card occupies in one of the lists.
/// </summary>
/// <remarks>
/// The builder and every writer are the real ones: what is under test is where a card lands in the emitted
/// markup, and <c>E8</c>'s mix-up — a positional read answering with a neighbour's rectangle — is only
/// visible there. Each fact therefore names a card by its reference and not by a row number.
/// </remarks>
public sealed class GraphStandingLayoutTests
{
    [Fact]
    public void The_document_a_re_arrangement_builds_carries_every_table_of_the_catalog()
    {
        // Arrange — five tables over two schemas, and the reader has the archive cluster switched off.
        var view = Catalog().Build();
        var whole = Analyze(view);
        var archive = Chip(whole, "archive");

        // Act
        var (document, html) = Draw(view, Off(archive));

        // Assert — nothing is left out of the document for being off screen: the cards, the island's rows and
        // the register all state the catalog, and only the bar and the island's record filter (D1, E1).
        Count(html, "<g class=\"node ").Should().Be(whole.Nodes.Count, "one card row per table");
        Island(html).GetProperty("nodes").GetArrayLength().Should().Be(whole.Nodes.Count);
        Island(html).GetProperty("details").GetArrayLength().Should().Be(whole.Nodes.Count);
        Island(html).GetProperty("edges").GetArrayLength().Should().Be(whole.Edges.Count);
        Count(html, "<tr data-e=").Should().Be(whole.RelationCount, "a re-shown cluster returns with its arrows (P7)");
        Island(html).GetProperty("off").EnumerateArray().Select(entry => entry.GetInt32()).Should().Equal(archive);

        // Assert — the switched-off cards are drawn and then hidden by the page itself, so a document saved out
        // of the viewer reopens on the screen the reader was looking at rather than on the whole catalog (D7).
        document.PaintedCards.Should().Be(whole.Nodes.Count, "the hide is a screen state, not an omission");
        html.Should().Contain("aria-pressed=\"false\">archive</button>");
        foreach (var table in new[] { "batches", "imports" })
        {
            Claims(html, whole, "archive", table).Should().Contain(archive.ToString(CultureInfo.InvariantCulture),
                "the card states the switch that hides it");
        }
    }

    [Fact]
    public void A_re_arrangement_leaves_a_hidden_card_where_the_reader_left_it()
    {
        // Arrange — the picture on screen is the catalog opened whole; the reader switches a schema off and
        // presses the button, handing back the painted place of every card the page holds (D1).
        var view = Catalog().Build();
        var whole = Analyze(view);
        var onScreen = Parse(Builder().Build(view));
        var archive = Chip(whole, "archive");

        // Act
        var again = Parse(Builder().Build(view, Standing(onScreen, whole, archive), EStandingPlaces.Arrangement));
        var compacted = Parse(Builder().Build(view, Chips(archive)));

        // Assert — each card the arrangement left out stands exactly where the reader last saw it (P2).
        Place(again, whole, "archive", "batches").Should().Be(Place(onScreen, whole, "archive", "batches"));
        Place(again, whole, "archive", "imports").Should().Be(Place(onScreen, whole, "archive", "imports"));

        // And each card that stayed on screen is emitted at the place the arrangement gave *that* table.
        Place(again, whole, "public", "customers").Should().Be(Place(compacted, whole, "public", "customers"));
        Place(again, whole, "public", "lines").Should().Be(Place(compacted, whole, "public", "lines"));
        Place(again, whole, "public", "orders").Should().Be(Place(compacted, whole, "public", "orders"));
    }

    [Fact]
    public void A_hidden_cluster_renumbers_the_picture_a_positional_read_would_land_on()
    {
        // Arrange — the hazard E8 hides, stated on the fixture so the fact above cannot pass on code that
        // reads the lattice by position: an index below the arranged count is another card's row.
        var view = Catalog().Build();
        var whole = Analyze(view);
        var archive = Chip(whole, "archive");
        var hidden = whole.Nodes
            .Where(node => node.IsCaptured && whole.ChipIndexesByNode[node.Index].Contains(archive))
            .Select(node => node.Id)
            .ToHashSet(StringComparer.Ordinal);
        var arranged = Analyze(view.Without(hidden));

        // Assert
        hidden.Should().HaveCount(2);
        whole.NodeIndexesById[Id("public", "customers")].Should().BeGreaterThan(0);
        arranged.NodeIndexesById[Id("public", "customers")].Should().Be(0, "the compacted picture renumbers from zero");
        arranged.Nodes.Should().HaveCountLessThan(whole.Nodes.Count, "the switched-off tables take no room (T28)");
    }

    [Fact]
    public void A_card_the_arrangement_never_placed_keeps_the_size_the_catalog_measures()
    {
        // Arrange — a placement states x and y and nothing else, so the box of a card the compacted picture
        // left out has to come from the whole catalog's own measure (D2).
        var view = Catalog().Build();
        var whole = Analyze(view);
        var archive = Chip(whole, "archive");
        var onScreen = Parse(Builder().Build(view));

        // Act
        var again = Parse(Builder().Build(view, Standing(onScreen, whole, archive), EStandingPlaces.Arrangement));

        // Assert — the same box the reader last saw, taken from the analysis that states every relation, and
        // the card's own fixed height. A placement states a place and no size, so both dimensions of the box
        // are the catalog's measure and not the compacted picture's (D2).
        foreach (var table in new[] { "batches", "imports" })
        {
            var node = whole.NodeIndexesById[Id("archive", table)];
            var returned = Place(again, whole, "archive", table);
            var last = Place(onScreen, whole, "archive", table);
            returned.Should().Be(last, "a returned card's box is measured by the catalog, not by the picture that left it out");
            again.CardPlaces[node].Width.Should().Be(onScreen.CardPlaces[node].Width, "and the card is as wide as the whole catalog drew it");
            again.CardPlaces[node].Height.Should().Be(GraphCard.Height);
        }
    }

    [Fact]
    public void A_re_read_leaves_every_card_the_page_holds_exactly_where_the_page_holds_it()
    {
        // Arrange — the reader carried one card aside and switched a schema off, then pressed Re-read: what
        // the page hands back is its own picture, place for place, and the re-read answers to that picture
        // rather than to a fresh arrangement (D3).
        var view = Catalog().Build();
        var whole = Analyze(view);
        var onScreen = Parse(Builder().Build(view));
        var archive = Chip(whole, "archive");
        var held = new Dictionary<string, (double X, double Y)>(Places(onScreen, whole), StringComparer.Ordinal);
        var carried = (X: 4_000d, Y: 4_000d);
        held[Id("public", "orders")] = carried;

        // Act
        var reRead = Parse(Builder().Build(view, new GraphPlacement(held, Chips(archive)), EStandingPlaces.Picture));
        var reArranged = Parse(Builder().Build(view, new GraphPlacement(held, Chips(archive)), EStandingPlaces.Arrangement));

        // Assert — nothing moves except what arrived, so the reader's picture is what gets re-read: the carried
        // card included, which is the one thing the arrangement would take back (P3).
        foreach (var (schema, table) in new[]
                 {
                     ("archive", "batches"), ("archive", "imports"),
                     ("public", "customers"), ("public", "lines"), ("public", "orders"),
                 })
        {
            Place(reRead, whole, schema, table).Should().Be(held[Id(schema, table)], $"{schema}.{table} keeps the place the page holds");
        }

        // And the two buttons really are two answers: Re-arrange returns the carried card to the compacted
        // arrangement, which is exactly what a re-read refuses to do (D3, D4).
        Place(reArranged, whole, "public", "orders").Should().NotBe(carried,
            "a card the arrangement does place is stood by the arrangement when the reader asked it to compact");
    }

    [Fact]
    public void A_re_read_stands_an_arrived_table_from_a_lattice_the_standing_cards_never_entered()
    {
        // Arrange — the origin gained a table after the picture on screen was drawn, so four cards stand and
        // the fifth arrives with the re-read (D3).
        var view = Catalog().Build();
        var whole = Analyze(view);
        var partial = WithoutLines();
        var shown = Analyze(partial);
        var places = Places(Parse(Builder().Build(partial)), shown);

        // Act
        var reRead = Parse(Builder().Build(view, new GraphPlacement(places, new HashSet<int>()), EStandingPlaces.Picture));
        var fresh = Parse(Builder().Build(view));

        // Assert — each card the page holds keeps its own place…
        foreach (var (schema, table) in new[] { ("archive", "batches"), ("archive", "imports"), ("public", "customers"), ("public", "orders") })
        {
            Place(reRead, whole, schema, table).Should().Be(places[Id(schema, table)], $"{schema}.{table} stood before the read and stands after it");
        }

        // …and the arrived table takes the place an arrangement computed without ever holding the standing
        // cards inside it, which is why it can land on ground one of them occupies and run an arrow behind it
        // until the reader presses Re-arrange (D3, live check 3).
        Place(reRead, whole, "public", "lines").Should().Be(Place(fresh, whole, "public", "lines"));
    }

    [Fact]
    public void Handing_the_picture_s_own_places_back_redraws_nothing()
    {
        // Arrange — the reader pressed the button over a picture nobody had carried: every place the page
        // hands back is the place the compacted arrangement already gave that card (P8).
        var view = Catalog().Build();
        var whole = Analyze(view);
        var archive = Chip(whole, "archive");
        var compacted = Draw(view, Off(archive));

        // Act
        var handed = Draw(view, Standing(compacted.Document, whole, archive));

        // Assert — the strokes stand where the document routed them, card for card and path for path, because
        // a place that is already the card's own is not a move.
        Picture(handed.Html).Should().Be(Picture(compacted.Html));

        // And nothing is painted over the finished page: the emitted markup carries no transform of its own,
        // because the reader's places went into the build instead of into a replay (D1, D2).
        handed.Html.Should().NotContain("transform=\"translate");
    }

    [Fact]
    public void A_collapsed_group_switched_off_stands_over_its_members_and_names_their_chips()
    {
        // Arrange — a ring the analyzer folds behind one supernode, in the schema the reader switched off.
        var fixture = CatalogGraphFixture.Create()
            .Table("public", "orders", 1200, Column("id"))
            .Table("public", "customers", 40, Column("id"));
        const int Members = 9;
        for (var index = 0; index < Members; index++)
        {
            fixture.Table("archive", $"r{index:D2}", 5 + index, Column("id"));
        }

        fixture.Edge(Id("public", "orders"), Id("public", "customers"), "fk_orders_customers", ["customer_id"], ["id"]);
        for (var index = 0; index < Members; index++)
        {
            fixture.Edge(
                Id("archive", $"r{index:D2}"),
                Id("archive", $"r{(index + 1) % Members:D2}"),
                $"fk_r{index:D2}",
                ["id"],
                ["id"]);
        }

        var view = fixture.Build();
        var whole = Analyze(view);
        var group = whole.CyclicGroups.Should().ContainSingle("the ring is folded wherever the document carries it").Subject;
        group.IsCollapsed.Should().BeTrue();
        var archive = Chip(whole, "archive");

        // Act — nothing is standing yet: the card the button draws for the first time from a whole picture.
        var html = Draw(view, Off(archive)).Html;

        // Assert — the box is emitted over the members the document carries, and each member still states the
        // chip that claims it, which is what lets the page switch the box off with them (T27).
        Count(html, "<g class=\"super\"").Should().Be(1);
        Count(html, $"data-m=\"{group.Number}\"").Should().Be(Members);
        var box = Regex.Match(
            html,
            "<g class=\"super\"[^>]*>.*?<rect x=\"(?<x>[-\\d.]+)\" y=\"(?<y>[-\\d.]+)\" width=\"(?<w>[-\\d.]+)\" height=\"(?<h>[-\\d.]+)\"",
            RegexOptions.Singleline);
        box.Success.Should().BeTrue("the collapsed group is drawn as one box");
        var drawn = GraphRenderedDocument.Parse(html);
        var left = Num(box, "x");
        var top = Num(box, "y");
        foreach (var member in group.MemberNodeIndexes)
        {
            var card = drawn.CardPlaces[member];
            card.TopLeft.X.Should().BeGreaterThan(left).And.BeLessThan(left + Num(box, "w"));
            card.TopLeft.Y.Should().BeGreaterThan(top).And.BeLessThan(top + Num(box, "h"));
            Claims(html, whole, member).Should().Contain(archive.ToString(CultureInfo.InvariantCulture),
                "the claims a card prints are the bar's own numbering, so the hide finds it");
        }
    }

    /// <summary>Five tables over two schemas, each schema holding tables the other points at.</summary>
    private static CatalogGraphFixture Catalog() =>
        CatalogGraphFixture.Create()
            .Table("archive", "batches", 2, Column("id"), Column("import_id"))
            .Table("archive", "imports", 5, Column("id"))
            .Table("public", "customers", 40, Column("id"))
            .Table("public", "lines", 3000, Column("id"), Column("order_id"))
            .Table("public", "orders", 1200, Column("id"), Column("batch_id"))
            .Edge(Id("public", "orders"), Id("public", "customers"), "fk_orders_customers", ["customer_id"], ["id"])
            .Edge(Id("public", "lines"), Id("public", "orders"), "fk_lines_orders", ["order_id"], ["id"])
            .Edge(Id("archive", "batches"), Id("archive", "imports"), "fk_batches_imports", ["import_id"], ["id"])
            .Edge(Id("public", "orders"), Id("archive", "batches"), "fk_orders_batches", ["batch_id"], ["id"]);

    private static RelationshipColumnView Column(string name) =>
        new(name, "integer", false, true, false, false, null);

    private static string Id(string schema, string table) => CatalogGraphFixture.TableId(schema, table);

    private static CatalogGraphModel Analyze(RelationshipGraphView view) => new CatalogGraphAnalyzer().Analyze(view);

    /// <summary>The same catalog as the picture on screen before <c>public.lines</c> arrived in the origin.</summary>
    private static RelationshipGraphView WithoutLines() =>
        CatalogGraphFixture.Create()
            .Table("archive", "batches", 2, Column("id"), Column("import_id"))
            .Table("archive", "imports", 5, Column("id"))
            .Table("public", "customers", 40, Column("id"))
            .Table("public", "orders", 1200, Column("id"), Column("batch_id"))
            .Edge(Id("public", "orders"), Id("public", "customers"), "fk_orders_customers", ["customer_id"], ["id"])
            .Edge(Id("archive", "batches"), Id("archive", "imports"), "fk_batches_imports", ["import_id"], ["id"])
            .Edge(Id("public", "orders"), Id("archive", "batches"), "fk_orders_batches", ["batch_id"], ["id"])
            .Build();

    /// <summary>The bar's own number for a schema chip.</summary>
    private static int Chip(CatalogGraphModel whole, string schema) =>
        whole.Chips.Single(chip => chip.Kind == EClusterChipKind.Schema && chip.Label == schema).Index;

    private static IReadOnlySet<int> Chips(int offChip) => new HashSet<int> { offChip };

    /// <summary>
    /// The statement a page hands back for the picture it is showing: the painted place of every card it
    /// holds, by the catalog's own reference, beside the selection it states (D1).
    /// </summary>
    private static GraphPlacement Standing(
        GraphRenderedDocument document,
        CatalogGraphModel whole,
        int offChip) => new(Places(document, whole), Chips(offChip));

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

    private static IReadOnlyDictionary<string, (double X, double Y)> NoPlaces { get; } =
        new Dictionary<string, (double X, double Y)>();

    private static GraphRenderedDocument Parse(RelationshipDocumentResult result)
    {
        result.IsSuccess.Should().BeTrue("the picture is drawn, not refused");

        return GraphRenderedDocument.Parse(result.Document!.Html);
    }

    /// <summary>The place a document draws for one table, named by its catalog reference.</summary>
    private static (double X, double Y) Place(
        GraphRenderedDocument document,
        CatalogGraphModel whole,
        string schema,
        string table)
    {
        var card = document.CardPlaces[whole.NodeIndexesById[Id(schema, table)]];

        return (card.TopLeft.X, card.TopLeft.Y);
    }

    /// <summary>The chip numbers one printed card states.</summary>
    private static string[] Claims(
        string html,
        CatalogGraphModel whole,
        string schema,
        string table) =>
        Claims(html, whole, whole.NodeIndexesById[Id(schema, table)]);

    private static string[] Claims(string html, CatalogGraphModel whole, int node)
    {
        var card = Regex.Match(html, $"<g class=\"node[^\"]*\" data-n=\"{node}\" data-c=\"(?<c>[^\"]*)\"");
        card.Success.Should().BeTrue($"the card for node {node} is drawn");

        return card.Groups["c"].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries);
    }

    /// <summary>The island the document carries its facts in.</summary>
    private static JsonElement Island(string html)
    {
        var start = html.IndexOf("id=\"data\">", StringComparison.Ordinal) + "id=\"data\">".Length;
        var end = html.IndexOf("</script>", start, StringComparison.Ordinal);

        return JsonDocument.Parse(html[start..end]).RootElement;
    }

    /// <summary>The picture as written, without the surfaces that state a clock.</summary>
    private static string Picture(string html) =>
        Regex.Match(html, "<svg id=\"pic\".*?</svg>", RegexOptions.Singleline).Value;

    /// <summary>The statement of a page that shows a picture but has carried no card of its own.</summary>
    /// <param name="offChip">The cluster the reader switched off.</param>
    /// <returns>The placement the button hands back over such a page.</returns>
    private static GraphPlacement Off(int offChip) => new(NoPlaces, Chips(offChip));

    private static (GraphRenderedDocument Document, string Html) Draw(RelationshipGraphView view, GraphPlacement placement)
    {
        var result = Builder().Build(view, placement, EStandingPlaces.Arrangement);
        result.IsSuccess.Should().BeTrue($"the picture is drawn, not refused: {result.Failure?.Message}");
        var html = result.Document!.Html;

        return (GraphRenderedDocument.Parse(html), html);
    }

    private static RelationshipDocumentBuilder Builder() =>
        new(new CatalogGraphAnalyzer(), new GraphLayoutEngine(), new CatalogGraphHtmlRenderer());

    private static int Count(string haystack, string needle)
    {
        var hits = 0;
        for (var at = haystack.IndexOf(needle, StringComparison.Ordinal);
             at >= 0;
             at = haystack.IndexOf(needle, at + 1, StringComparison.Ordinal))
        {
            hits++;
        }

        return hits;
    }

    private static double Num(Match match, string group) => double.Parse(match.Groups[group].Value, CultureInfo.InvariantCulture);
}
