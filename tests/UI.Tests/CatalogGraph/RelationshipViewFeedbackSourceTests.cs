using System.Text.RegularExpressions;

using FluentAssertions;

namespace UI.Tests.CatalogGraph;

/// <summary>
/// Refactor 23, D5: no slow action is silent, and the line beside the picture is the only channel that
/// reaches the reader over a browser surface. The waiting sentence is written before the wait starts, it
/// survives the install of the document it was written for, and it is replaced by the action's own answer
/// when the navigation that carries it finishes — never when the navigation is merely started. A promise
/// about a WPF window no unit test opens, so it is pinned where it can be: on the source the window is
/// built from, the way <see cref="RelationshipViewReReadSourceTests"/> pins the re-read and the way
/// <c>Application.Tests.ArchitectureTests</c> pins the layer rules.
/// </summary>
public sealed class RelationshipViewFeedbackSourceTests
{
    private const string WindowCode = "src/DbClone.UI/Views/RelationshipViewWindow.xaml.cs";

    private static readonly Regex LeadUse = new(@"RelationshipArrangementWords\.ReArrangedLead", RegexOptions.Compiled);

    private static readonly Regex VerdictCall = new(@"(?<![.\w])Verdict\(", RegexOptions.Compiled);

    [Fact]
    public void TheWordReArrangedIsPrintedByTheButtonAndByNothingElse()
    {
        // Arrange — every shipped UI source with its prose removed, and the word the line leads with.
        var speakers = UiSources()
            .Where(file => LeadUse.IsMatch(SourceText.Code(file)))
            .ToList();

        // Assert — one file prints it (P4), and that file is the window the button lives in: a chip says
        // nothing, and a re-read arranged nothing, so only the re-arrangement may claim the word.
        speakers.Should().HaveCount(1, "the word is printed by exactly one call site");
        Relative(speakers[0]).Should().Be(WindowCode);

        // Assert — and the sentence is assembled from one call site, inside the re-arrangement's own body.
        var calls = SourceText.Code(WindowCode)
            .Split('\n')
            .Count(line => !line.Contains("static string? Verdict(", StringComparison.Ordinal) && VerdictCall.IsMatch(line));

        calls.Should().Be(1, "the lead has no default, so a line cannot claim a gesture nobody made (D6)");
        SourceText.MethodBody(WindowCode, "private async Task ReshapeAsync()")
            .Should().Contain("Verdict(built, RelationshipArrangementWords.ReArrangedLead)");
    }

    [Fact]
    public void BothLongActionsSayWhatTheyAreDoingBeforeTheWaitStarts()
    {
        // Arrange — the two gestures that can hold a reader waiting.
        var actions = new[]
        {
            SourceText.MethodBody(WindowCode, "private async Task ReshapeAsync()"),
            SourceText.MethodBody(WindowCode, "private async Task ReReadAsync()"),
        };

        foreach (var body in actions)
        {
            // Assert — the sentence is armed and printed before the first thing the action waits for (D5).
            var armed = body.IndexOf("_waitingLine =", StringComparison.Ordinal);
            armed.Should().BeGreaterThan(-1, "a slow action states itself");
            body.IndexOf("await ", StringComparison.Ordinal).Should().BeGreaterThan(-1, "and it is a slow action");
            armed.Should().BeLessThan(
                body.IndexOf("await ", StringComparison.Ordinal),
                "the waiting sentence is written before the work starts, not after it");
            body.Should().Contain("Status.Text = _waitingLine", "and what the reader sees is that sentence");
        }
    }

    [Fact]
    public void TheLineIsAnsweredWhenThePictureIsOnScreenAndNotWhenTheNavigationStarts()
    {
        // Assert — installing a document keeps the sentence of the action that asked for it (rule 3).
        var install = SourceText.MethodBody(WindowCode, "private async Task SetDocumentAsync(");
        install.Should().Contain("Status.Text = _waitingLine ?? string.Empty");
        install.Should().NotContain("Status.Text = string.Empty", "an install no longer erases its own waiting line");

        // Assert — the answer is owed to the navigation that carries it: armed on start, written on completion,
        // retired the moment a new address is started, and silent for a navigation someone else superseded.
        var armed = SourceText.MethodBody(WindowCode, "private void OnNavigationStarting(");
        armed.Should().Contain("CarriesCurrentVersion(e.Uri)", "the version guard still decides which wait to arm");
        armed.Should().Contain("_armedNavigation = e.NavigationId");

        var completion = SourceText.MethodBody(WindowCode, "private void OnNavigationCompleted(");
        completion.Should().Contain("if (e.NavigationId != _armedNavigation) return", "a superseded navigation writes nothing");
        completion.Should().Contain("verdict ?? string.Empty", "the armed one says the action's own result");

        var navigate = SourceText.MethodBody(WindowCode, "private void Navigate(GraphCamera? camera)");
        navigate.Should().Contain("_completionLine = null", "a sentence belongs to the navigation it was armed on");

        var reshape = SourceText.MethodBody(WindowCode, "private async Task ReshapeAsync()");
        reshape.Should().NotContain("Status.Text = Verdict(", "the verdict no longer prints when the navigation is started");
        reshape.IndexOf("Navigate(camera)", StringComparison.Ordinal)
            .Should().BeLessThan(
                reshape.IndexOf("_completionLine = Verdict(", StringComparison.Ordinal),
                "it is armed on the navigation the action itself started");
    }

    [Fact]
    public void ANavigationThatMadeNoPictureStatesItsReasonAndNotTheVerdict()
    {
        // Assert — the sentence an action owes describes a picture that arrived, so the completion asks the
        // navigation whether it made one: a load that failed states why instead of claiming a result the reader
        // cannot see on screen (D5).
        var completion = SourceText.MethodBody(WindowCode, "private void OnNavigationCompleted(");
        completion.Should().Contain("e.IsSuccess", "the verdict is only owed to a navigation that arrived");
        completion.Should().Contain("e.WebErrorStatus", "and a failure is stated with the reason the engine gave");
        completion.Should().NotContain("Status.Text = _completionLine", "the armed sentence is never printed regardless");
    }

    [Fact]
    public void OneLongActionRunsAtATimeAndTheBarStaysStillUntilItsPictureLands()
    {
        // Arrange — the two gestures that start a navigation, plus the message that reports the screen.
        var actions = new[]
        {
            SourceText.MethodBody(WindowCode, "private async Task ReshapeAsync()"),
            SourceText.MethodBody(WindowCode, "private async Task ReReadAsync()"),
        };

        foreach (var body in actions)
        {
            // Assert — a gesture turns the other one away while the line is armed, because a second
            // navigation would retire the first action's sentence and print it over a picture nobody asked
            // for (D5, E9).
            body.Should().Contain("AwaitingResult", "one long action is in flight at a time");
        }

        // Assert — the bar is stated in one place and the wait gates both offers, so neither an install nor a
        // page message can hand a button back in the middle of a running action (E9).
        var toolbar = SourceText.MethodBody(WindowCode, "private void UpdateToolbar()");
        toolbar.Should().Contain("idle && _reRead is not null");
        toolbar.Should().Contain("idle && _reshape is not null", "the wait darkens the button the other action runs");

        // Assert — and the two offers read the same thing, the document on screen. Which clusters are switched off
        // decides what a re-arrangement draws, never whether the reader may ask for one (refactor 24, D-24-8): the
        // rule that darkened the button over a whole screen is deleted rather than made to answer true, so no
        // second call site can bring the hole condition back.
        toolbar.Should().Contain("ReArrangeButton.IsEnabled = idle && _reshape is not null;", "the offer is the document alone");
        toolbar.Should().NotContain("ScreenChips", "the button no longer reads the page's selection");

        SourceText.MethodBody(WindowCode, "private void OnWebMessage(")
            .Should().NotContain("ReArrangeButton.IsEnabled =", "a chip message cannot offer the button back mid-flight");
        SourceText.MethodBody(WindowCode, "private async Task ReReadAsync()")
            .Should().NotContain("ReReadButton.IsEnabled = true", "the read ends when its picture lands, not when it returns");
    }

    [Fact]
    public void TheArrangementNoLongerSpeaksThroughThePointer()
    {
        // Assert — the cursor is gone as a feedback mechanism: over the browser surface the reader never
        // sees it, and a control that never works is worse than none (D5).
        var window = SourceText.Code(WindowCode);
        window.Should().NotContain("Cursors.Wait");
        window.Should().NotContain("Cursor =");
    }

    /// <summary>Every shipped source of the UI, build output left out.</summary>
    private static IEnumerable<string> UiSources() =>
        Directory.EnumerateFiles(
                Path.Combine(SourceText.RepoRoot, "src", "DbClone.UI"),
                "*.cs",
                SearchOption.AllDirectories)
            .Where(file => !file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}")
                           && !file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"));

    private static string Relative(string path) =>
        Path.GetRelativePath(SourceText.RepoRoot, path).Replace('\\', '/');
}
