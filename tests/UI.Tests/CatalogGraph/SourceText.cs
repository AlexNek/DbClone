using System.Text.RegularExpressions;

using FluentAssertions;

namespace UI.Tests.CatalogGraph;

/// <summary>
/// Reads a shipped source the way <c>Application.Tests.ArchitectureTests</c> reads the layer rules: walk up to
/// the solution file, read the text, strip the prose, then match a member by brace depth. A promise about a
/// WPF window no unit test opens can only be pinned there, and every class that pins one needs the same
/// reading — two copies of a brace matcher are two pins that can drift apart (refactor 23, D3, D5).
/// </summary>
internal static class SourceText
{
    /// <summary>The repository root, found by the solution file every build starts from.</summary>
    internal static string RepoRoot { get; } = LocateRepoRoot();

    /// <summary>The text of one shipped file, named by its path from the repository root.</summary>
    /// <param name="relativePath">The file, with forward slashes.</param>
    /// <returns>The file's text.</returns>
    internal static string Read(string relativePath) =>
        File.ReadAllText(Path.Combine(RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar)));

    /// <summary>One shipped file with its comments removed, so prose cannot answer for a call.</summary>
    /// <param name="relativePath">The file, with forward slashes.</param>
    /// <returns>The code.</returns>
    internal static string Code(string relativePath) => StripComments(Read(relativePath));

    /// <summary>
    /// One member's body, braces matched and comments stripped — the smallest span a source pin can quote, so
    /// a sentence written in another member cannot satisfy it.
    /// </summary>
    /// <param name="relativePath">The file, with forward slashes.</param>
    /// <param name="signature">The member's declaration as the file writes it.</param>
    /// <returns>The body, braces included.</returns>
    internal static string MethodBody(string relativePath, string signature)
    {
        var source = Code(relativePath);
        var at = source.IndexOf(signature, StringComparison.Ordinal);
        at.Should().BeGreaterThan(-1, $"the viewer still has a member reading '{signature}'");

        var open = source.IndexOf('{', at);
        var depth = 0;
        for (var index = open; index < source.Length; index++)
        {
            if (source[index] == '{')
            {
                depth++;
            }
            else if (source[index] == '}' && --depth == 0)
            {
                return source[open..(index + 1)];
            }
        }

        throw new InvalidOperationException($"The body of '{signature}' never closes.");
    }

    /// <summary>The code with its comments removed, so prose cannot answer for a call.</summary>
    private static string StripComments(string source) =>
        Regex.Replace(source, @"/\*.*?\*/|//[^\r\n]*|<!--.*?-->", string.Empty, RegexOptions.Singleline);

    private static string LocateRepoRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);

        while (directory is not null
               && !File.Exists(Path.Combine(directory.FullName, "DbClone.slnx")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName
               ?? throw new InvalidOperationException("DbClone.slnx not found above the test assembly.");
    }
}
