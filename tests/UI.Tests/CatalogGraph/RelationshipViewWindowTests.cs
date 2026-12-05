using System.Reflection;

using DbClone.Application.Relationship;
using DbClone.UI.Services.GraphLayout;
using DbClone.UI.Services.Relationship;
using DbClone.UI.Views;

using FluentAssertions;

namespace UI.Tests.CatalogGraph;

/// <summary>
/// What the viewer does with the one thing its document tells it: which clusters the reader left switched
/// off. A chip is a display state, so every message the page sends is answered on the page — no selection asks
/// the host for a picture, and the cards the reader carried stay exactly where he put them (refactor 23, D1).
/// The window asks for a new picture at one moment only: the button he presses to arrange the screen again, whether
/// he left a hole for it to close or carried cards for it to weigh (refactor 24, D-24-8).
/// </summary>
public sealed class RelationshipViewWindowTests
{
    [Fact]
    public void A_chip_message_asks_the_host_for_no_picture_and_the_button_reads_no_screen_state()
    {
        // Arrange — the reader switched a chip off, switched it back on, or said nothing, on a page drawn for
        // the whole catalog and on a page drawn for a selection. After D1 both documents carry every table, so
        // the two cases are the same case: the message states a screen and the window records it.

        // Assert — the decision that turned a returning cluster into a document request is deleted rather than
        // made to answer false, so no call site can bring the return case back (P1).
        typeof(RelationshipViewWindow)
            .GetMethod("RebuildRequested", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
            .Should().BeNull("a chip names no table the document lacks, so nothing is left to ask a rebuild about");

        // Assert — and deleted the same way is the decision that kept the button dark until a chip was off
        // (refactor 24, D-24-8). The operator's rule of 2026-12-04: a picture he carried by hand is worth
        // arranging again whether or not he left a hole, and a command he can see but is refused for hiding
        // nothing is the worse offer. What the press does is decided at the drawing instead. Both shapes are
        // searched — the retired decision was a static one, and a static-only probe would pass on it coming
        // back as an instance member.
        const BindingFlags AnyMember = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        typeof(RelationshipViewWindow).GetMethod("CanReArrange", AnyMember)
            .Should().BeNull("the offer reads the document on screen, and no screen state at all");
    }

    [Fact]
    public void The_status_line_says_what_the_arrangement_admitted_about_the_picture()
    {
        // Arrange — the four verdicts a re-arrangement comes back with. The reader is owed the sentence the
        // log already carries, because a picture that came back different must not look like the plain one
        // (plan D6, W7).
        var proven = Built();
        var timedOut = Built(degraded: true);
        var plain = Built(rough: true);
        var both = Built(degraded: true, rough: true);

        // Act
        var clean = RelationshipViewWindow.Verdict(proven, RelationshipArrangementWords.ReArrangedLead);
        var degraded = RelationshipViewWindow.Verdict(timedOut, RelationshipArrangementWords.ReArrangedLead);
        var rough = RelationshipViewWindow.Verdict(plain, RelationshipArrangementWords.ReArrangedLead);
        var lastResort = RelationshipViewWindow.Verdict(both, RelationshipArrangementWords.ReArrangedLead);

        // Assert — nothing to admit writes nothing, so a plain re-arrangement leaves the line clear instead
        // of filling it with a success, and each flag that stands is named.
        clean.Should().BeNull("a picture the search proved has nothing to explain");
        degraded.Should().NotBeNull().And.Contain("best complete arrangement");
        rough.Should().NotBeNull().And.Contain("may cross one another");
        lastResort.Should().NotBeNull().And.Contain("best complete arrangement").And.Contain("may cross one another");

        // Each claim is the log's own phrase rather than a second copy of it, so the line beside the picture
        // and the record of the run cannot be edited apart (W21).
        degraded.Should().Contain(RelationshipArrangementWords.BestComplete);
        rough.Should().Contain(RelationshipArrangementWords.PlainArrangement)
            .And.Contain(RelationshipArrangementWords.MayCross);

        // The lead names the gesture the reader actually made, and the compiler owns that rule: the parameter
        // has no default, so a line cannot claim a gesture nobody made (D6).
        var lead = typeof(RelationshipViewWindow)
            .GetMethod(nameof(RelationshipViewWindow.Verdict), BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!
            .GetParameters()[1];
        lead.HasDefaultValue.Should().BeFalse("every call site has to name the gesture it is describing");
    }

    [Fact]
    public void The_status_line_says_whose_hand_the_cards_stay_in()
    {
        // Arrange — a page whose groups the reader's own draft won, a page where it won only some of them, and a
        // page nobody handed over. The arrangement's headline cannot tell these apart: several groups are named
        // "assembled" whoever won the parts it joins (refactor 24, D4, review E4).
        var whole = Built(facts: KeptFacts(kept: 1, total: 1));
        var part = Built(facts: KeptFacts(kept: 2, total: 3));
        var none = Built(facts: KeptFacts(kept: 0, total: 3));
        var plainButKept = Built(rough: true, facts: KeptFacts(kept: 1, total: 1));

        // Act & Assert — the claim is the words' own phrase, led by the gesture the reader made.
        RelationshipViewWindow.Verdict(whole, RelationshipArrangementWords.ReArrangedLead)
            .Should().Be($"Re-arranged: {RelationshipArrangementWords.CardsWherePlaced}.");
        RelationshipViewWindow.Verdict(part, RelationshipArrangementWords.ReArrangedLead)
            .Should().Contain(RelationshipArrangementWords.SomeCardsWherePlaced(2, 3));
        RelationshipViewWindow.Verdict(none, RelationshipArrangementWords.ReArrangedLead)
            .Should().BeNull("a picture no hand shaped says nothing about a hand");
        RelationshipViewWindow.Verdict(plainButKept, RelationshipArrangementWords.ReArrangedLead)
            .Should().Contain(RelationshipArrangementWords.CardsWherePlaced)
            .And.Contain(RelationshipArrangementWords.PlainArrangement, "both claims stand, so the line carries both");

        // And the line an untouched picture used to print is still printed: no facts, no claim about a hand.
        RelationshipViewWindow.Verdict(Built(), RelationshipArrangementWords.ReArrangedLead).Should().BeNull();
    }

    [Fact]
    public void The_address_a_picture_is_served_at_states_the_camera_and_no_card_place()
    {
        // Assert — the camera still arrives through the address, because the document is served under a new
        // one every time and its script reads the query before it places a picture (P8).
        var standing = RelationshipViewWindow.DocumentUri(7, new GraphCamera(1.5, -40, 25));
        standing.Should().EndWith("?v=7&s=1.5&x=-40&y=25");

        // And no card place rides in it: the reader's places go into the build the document is drawn from, so
        // the address that used to carry them is retired rather than left half-filled (refactor 23, D1, D2).
        standing.Should().NotContain("p=");
        RelationshipViewWindow.DocumentUri(1, null).Should().NotContain("&", "a picture nobody moved states no camera");

        // The replay route is deleted and not made to answer empty: nothing is left that could turn the
        // address back into places, and nothing is left that could state them for one. Both shapes are searched
        // — the retired members were instance ones, and a static-only probe would pass on a method that came
        // back in any shape.
        const BindingFlags AnyMember = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        typeof(GraphPlacement).GetMethod("TryAddress", AnyMember)
            .Should().BeNull("a place is an input to the build, not a patch on the loaded page");
        typeof(GraphPlacement).GetMethod("Statement", AnyMember)
            .Should().BeNull("the page hands back its places, it never states them into an address");
    }

    /// <summary>The result of drawing the held origin again for another selection.</summary>
    /// <param name="degraded">Whether the search ran out of time before it refined the picture.</param>
    /// <param name="rough">Whether the picture is the arrangement of last resort.</param>
    /// <param name="facts">What the arrangement decided; null when it measured nothing.</param>
    /// <returns>The built result.</returns>
    private static RelationshipDocumentResult Built(bool degraded = false, bool rough = false, GraphLayoutFacts? facts = null) =>
        RelationshipDocumentResult.Success(
            new RelationshipDocument(
                new GraphViewOrigin(
                    Kind: EGraphOriginKind.Catalog,
                    Label: "fixture",
                    Location: @"C:\catalogs\fixture",
                    Dialect: "postgresql",
                    FormatVersion: 3),
                "<!DOCTYPE html>"),
            degraded,
            rough,
            facts);

    /// <summary>An arrangement's account of a picture, with only the reader's share of it filled in.</summary>
    /// <param name="kept">How many groups stand where he placed them.</param>
    /// <param name="total">How many groups the page holds.</param>
    /// <returns>The facts.</returns>
    private static GraphLayoutFacts KeptFacts(int kept, int total) =>
        new("assembled", 8, 6, 0, 0, 900, 700, "test_schema.test_table0000", 2, string.Empty, 0, 0, kept, total);
}
