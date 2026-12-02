using DbClone.UI.Services.Relationship;

using FluentAssertions;

namespace UI.Tests.CatalogGraph;

/// <summary>
/// The reader's own work on a picture, kept by the viewer instead of living in the document that holds it:
/// a card he carried by hand stands where he left it after a re-read, a re-arrangement or the click that
/// brings a cluster back, because every place the page holds is read out of the page on screen and handed
/// back to the builder that draws the next one (plan D3, D4; refactor 23, D1, D2). The type holds the entries
/// and the selection, so the window stays wiring and every rule here is answerable without a browser.
/// </summary>
/// <remarks>
/// The route that carried these places in an address — <c>p=</c>, the statement a page replayed once it had
/// loaded — is retired with refactor 23: a place is now an input to the build, so there is nothing left for a
/// page to apply and no address length to fit. What stays is the reading of the page's answer.
/// </remarks>
public sealed class GraphPlacementTests
{
    [Fact]
    public void The_document_s_answer_becomes_the_cards_the_reader_carried()
    {
        // Arrange — what the document's own script returns for two cards a hand moved.
        const string statement = "{\"cards\":[[\"table:public.orders\",120.5,64],[\"table:public.customers\",-8.25,300]]}";

        // Act
        var read = GraphPlacement.TryRead(statement, out var placement);

        // Assert — each entry is the table's own reference and the place it is painted at (plan D3, E2).
        read.Should().BeTrue();
        placement.Cards.Should().HaveCount(2);
        placement.Cards["table:public.orders"].Should().Be((120.5, 64));
        placement.Cards["table:public.customers"].Should().Be((-8.25, 300));
    }

    [Fact]
    public void A_page_with_nothing_carried_states_a_placement_and_not_a_failure()
    {
        // Arrange — the ordinary answer of a document nobody has touched.
        const string statement = "{\"cards\":[]}";

        // Act
        var read = GraphPlacement.TryRead(statement, out var placement);

        // Assert — nothing placed is a placement; refusing it would make every plain view look like a
        // read failure.
        read.Should().BeTrue();
        placement.Cards.Should().BeEmpty();
    }

    [Fact]
    public void A_statement_that_is_not_a_list_of_card_entries_is_no_placement()
    {
        // Arrange — a page with no script answers null, a page saved before this change states no ids, and
        // a payload of any other shape is refused whole rather than guessed at (plan D4).
        string?[] statements =
        [
            null,
            string.Empty,
            "null",
            "undefined",
            "\"{\\\"cards\\\":[]}\"",
            "{\"cards\":[]",
            "[]",
            "{\"cards\":{}}",
            "{\"placed\":[[\"table:public.orders\",1,2]]}",
            "{\"cards\":[[\"table:public.orders\",1]]}",
            "{\"cards\":[[\"table:public.orders\",1,2,3]]}",
            "{\"cards\":[[120.5,64,\"table:public.orders\"]]}",
            "{\"cards\":[[\"\",1,2]]}",
            "{\"cards\":[[\"table:public.orders\",\"120\",2]]}",
            "{\"cards\":[[\"table:public.orders\",null,2]]}",
            "{\"cards\":[[\"table:public.orders\",1,2],null]}",
        ];

        // Act + Assert
        foreach (var statement in statements)
        {
            GraphPlacement.TryRead(statement, out _).Should().BeFalse($"'{statement}' states no placement");
        }
    }

    [Fact]
    public void A_card_the_page_states_nothing_about_waits_for_its_cluster_to_come_back()
    {
        // Arrange — the window holds a place for a table the document on screen does not draw, because a
        // **Re-arrange** drew the cluster out. The pruned page cannot state a card it never carried (plan D4).
        var kept = Placement(("table:archive.imports", 400, 50));

        // Act — the page answers with the one card it holds, and with nothing at all.
        var merged = kept.WithStated(Placement(("table:public.orders", 120.5, 64)));
        var statesNothing = kept.WithStated(Placement());

        // Assert — what the page states wins, because that is where the reader left the card; what it holds
        // no card for waits, because a hidden cluster is not a table the catalog lost.
        merged.Cards.Should().HaveCount(2);
        merged.Cards["table:public.orders"].Should().Be((120.5, 64));
        merged.Cards["table:archive.imports"].Should().Be((400, 50));
        statesNothing.Should().BeSameAs(kept);
    }

    [Fact]
    public void The_selection_the_viewer_keeps_is_the_one_the_page_states()
    {
        // Arrange — the cards belong to the view that earned them, and the selection the reader is looking at
        // travels with them (plan D1, W14). A chip is display state the page answers on its own, so the
        // selection rides into the build with the places rather than naming a document of its own.
        var placed = Placement(("table:public.orders", 120.5, 64));

        // Act — the window records a selection exactly as its page message does, on the value the cards are
        // already on: the selection rides into the build with the places and moves none of them.
        var serving = placed with { ScreenChips = new HashSet<int> { 0, 2 } };

        // Assert — the entries are untouched, and a placement states nothing of its own about the cards.
        serving.Cards.Should().HaveCount(1).And.ContainKey("table:public.orders");
        serving.ScreenChips.Should().BeEquivalentTo(new[] { 0, 2 });
        placed.ScreenChips.Should().BeEmpty();
    }

    private static IReadOnlySet<int> NoChips { get; } = new HashSet<int>();

    /// <summary>A placement over the cards stated.</summary>
    /// <param name="cards">Each carried card as its reference and its painted place.</param>
    /// <returns>The placement.</returns>
    private static GraphPlacement Placement(params (string Id, double X, double Y)[] cards) =>
        new(cards.ToDictionary(card => card.Id, card => (card.X, card.Y)), NoChips);
}
