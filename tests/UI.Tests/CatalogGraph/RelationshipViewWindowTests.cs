using System.Reflection;

using DbClone.Application.Relationship;
using DbClone.UI.Services.Relationship;
using DbClone.UI.Views;

using FluentAssertions;

namespace UI.Tests.CatalogGraph;

/// <summary>
/// What the viewer does with the one thing its document tells it: which clusters the reader left switched
/// off. A chip is a display state, so every message the page sends is answered on the page — no selection asks
/// the host for a picture, and the cards the reader carried stay exactly where he put them (refactor 23, D1).
/// The window asks for a new picture at one moment only: the button he presses to close the hole a hide left.
/// </summary>
public sealed class RelationshipViewWindowTests
{
    [Fact]
    public void A_chip_message_asks_the_host_for_no_picture_and_the_button_reads_the_screen_alone()
    {
        // Arrange — the reader switched a chip off, switched it back on, or said nothing, on a page drawn for
        // the whole catalog and on a page drawn for a selection. After D1 both documents carry every table, so
        // the two cases are the same case: the message states a screen and the window records it.

        // Assert — the decision that turned a returning cluster into a document request is deleted rather than
        // made to answer false, so no call site can bring the return case back (P1).
        typeof(RelationshipViewWindow)
            .GetMethod("RebuildRequested", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
            .Should().BeNull("a chip names no table the document lacks, so nothing is left to ask a rebuild about");

        // Assert — the surviving decision is posed on the screen state and on nothing else: one argument, and
        // the served selection that used to be its second one no longer exists on the placement either.
        var decision = typeof(RelationshipViewWindow).GetMethod(
            nameof(RelationshipViewWindow.CanReArrange),
            BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!;
        decision.GetParameters().Should().HaveCount(1, "the page's own selection is all the button decision reads");

        // Assert — it answers for every selection the page can state.
        RelationshipViewWindow.CanReArrange(Chips()).Should().BeFalse("there is no hole to close");
        RelationshipViewWindow.CanReArrange(Chips(2)).Should().BeTrue();
        RelationshipViewWindow.CanReArrange(Chips(0, 2, 5)).Should().BeTrue();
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
    /// <returns>The built result.</returns>
    private static RelationshipDocumentResult Built(bool degraded = false, bool rough = false) =>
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
            rough);

    /// <summary>A cluster selection, stated the way the window states one.</summary>
    /// <param name="indexes">The chips switched off.</param>
    /// <returns>The selection.</returns>
    private static IReadOnlySet<int> Chips(params int[] indexes) => indexes.ToHashSet();
}
