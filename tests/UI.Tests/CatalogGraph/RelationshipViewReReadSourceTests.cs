using System.Text.RegularExpressions;

using FluentAssertions;

namespace UI.Tests.CatalogGraph;

/// <summary>
/// Refactor 23, D3: a re-read reads facts and is named for it. The window asks the handler once, draws the
/// answer where the reader's own picture stands, and never runs the arrangement over it a second time — a
/// promise about a WPF window no unit test can open, so it is pinned where it can be: on the source the
/// window is built from. The same pin holds the rename, because a button that says <c>Re-read</c> above a
/// line that says <c>Refresh failed</c> is the defect §5 rule 8 names.
/// </summary>
/// <remarks>
/// Modelled on <c>Application.Tests.ArchitectureTests</c>, which guards the layer rules the same way, and
/// reading its sources through <see cref="SourceText"/> so the two pin classes cannot drift apart.
/// </remarks>
public sealed class RelationshipViewReReadSourceTests
{
    private const string WindowCode = "src/DbClone.UI/Views/RelationshipViewWindow.xaml.cs";
    private const string WindowMarkup = "src/DbClone.UI/Views/RelationshipViewWindow.xaml";
    private const string HandlerCode = "src/DbClone.UI/StoreRestore/Handlers/RelationshipViewHandler.cs";

    private static readonly Regex OldWord = new("(?i)refresh", RegexOptions.Compiled);

    [Fact]
    public void AReReadRunsNoSecondArrangement()
    {
        // Arrange — the body the reader's button runs.
        var body = SourceText.MethodBody(WindowCode, "private async Task ReReadAsync()");

        // Assert — one document is asked for, and it is asked of the standing picture (D3).
        body.Should().Contain("_reRead(standing", "the re-read is handed the placement the page stands on");

        // Assert — the arrangement delegate is not reached: not called, and not asked for its verdict either,
        // because a card nobody moved has no arrangement to explain (D3, D6).
        body.Should().NotContain("_reshape(", "the redraw delegate is reached 0 times by a re-read (P3)");
        body.Should().NotContain("ReshapeAsync(", "a re-read never runs the re-arrangement's own path");
        body.Should().NotContain("Verdict(", "with no second arrangement there is no verdict to print beside it");
    }

    [Fact]
    public void TheTwoButtonsHandTheBuilderTwoDifferentOwnersOfAStandingCardsPlace()
    {
        // Assert — the re-read answers to the picture on screen, and Re-arrange to the arrangement it is
        // about to compute: the two delegates the presenter receives differ in exactly that one word (D3, D4).
        SourceText.MethodBody(HandlerCode, "private Func<GraphPlacement, CancellationToken, Task<RelationshipDocument>> ReRead(")
            .Should().Contain("EStandingPlaces.Picture");
        SourceText.MethodBody(HandlerCode, "private Func<GraphPlacement, RelationshipDocumentResult> Redraw()")
            .Should().Contain("EStandingPlaces.Arrangement");
    }

    [Fact]
    public void TheGestureIsNamedTheSameInTheMarkupTheReaderLooksAt()
    {
        // Assert — the button, its handler and the line the failure writes all say re-read (rule 8).
        var markup = SourceText.Read(WindowMarkup);
        markup.Should().Contain("x:Name=\"ReReadButton\"");
        markup.Should().Contain("Click=\"OnReReadClick\"");
        markup.Should().Contain("Content=\"Re-read\"");

        var code = SourceText.Read(WindowCode);
        code.Should().Contain("\"Re-read failed:", "the failure line names the button the reader pressed");
        code.Should().Contain("could not be re-read", "the log beside it names the same gesture");
    }

    [Fact]
    public void TheViewerSpellsTheRetiredWordNowhereAnymore()
    {
        // Arrange — every file the relationship view is made of.
        var offenders = RelationshipViewSources()
            .Where(file => OldWord.IsMatch(SourceText.Code(file)))
            .Select(file => Path.GetRelativePath(SourceText.RepoRoot, file).Replace('\\', '/'))
            .ToList();

        // Assert — the word is retired and not merely shadowed by a new one, and the dead word it fed
        // (<c>RefreshedLead</c>) went with the sentence it led (D3, D6).
        offenders.Should().BeEmpty("a viewer that renamed its button renames the members and words behind it too");
    }

    /// <summary>The sources the relationship view is written in.</summary>
    private static IEnumerable<string> RelationshipViewSources()
    {
        yield return Path.Combine(SourceText.RepoRoot, WindowCode);
        yield return Path.Combine(SourceText.RepoRoot, WindowMarkup);
        yield return Path.Combine(SourceText.RepoRoot, HandlerCode);

        foreach (var folder in new[] { "src/DbClone.UI/Services/Relationship", "src/DbClone.UI/Services/GraphHtml", "src/DbClone.UI/Services/GraphLayout" })
        {
            foreach (var file in Directory.EnumerateFiles(
                         Path.Combine(SourceText.RepoRoot, folder.Replace('/', Path.DirectorySeparatorChar)),
                         "*.cs",
                         SearchOption.AllDirectories))
            {
                yield return file;
            }
        }
    }
}
