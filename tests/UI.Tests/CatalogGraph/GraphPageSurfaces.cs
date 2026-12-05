using System.Text.RegularExpressions;

namespace UI.Tests.CatalogGraph;

/// <summary>
/// The two surfaces of an emitted document that state no clock. A page is never byte-equal to the page of the
/// same graph drawn a minute later — <c>RelationshipDocumentBuilder.Draw</c> renders with
/// <c>DateTimeOffset.Now</c> (L148) and the header prints it — so identity is proven on the picture block and
/// on the data island alone, the surfaces <c>GraphStandingLayoutTests</c> already reads (L372-383). Refactor 24
/// D2 makes these the surfaces a re-arrangement a reader never touched has to answer for.
/// </summary>
internal static class GraphPageSurfaces
{
    /// <summary>The whole picture as written: cards, strokes, labels and the viewport that carries them.</summary>
    /// <param name="html">The emitted document.</param>
    /// <returns>The <c>&lt;svg id="pic"&gt;</c> block, or the empty string when the page drew no picture.</returns>
    public static string Picture(string html) =>
        Regex.Match(html, "<svg id=\"pic\".*?</svg>", RegexOptions.Singleline).Value;

    /// <summary>The island's raw JSON text, the page's own record of nodes, relations and switches.</summary>
    /// <param name="html">The emitted document.</param>
    /// <returns>The text between <c>id="data"&gt;</c> and the script's end.</returns>
    public static string Island(string html)
    {
        const string open = "id=\"data\">";
        var start = html.IndexOf(open, StringComparison.Ordinal) + open.Length;
        var end = html.IndexOf("</script>", start, StringComparison.Ordinal);

        return html[start..end];
    }

    /// <summary>
    /// The fingerprints of both clock-free surfaces. Any change to a card's place, a route's points, a label's
    /// anchor or an island row moves the matching value; a change to the printed time moves neither.
    /// </summary>
    /// <param name="html">The emitted document.</param>
    /// <returns>The picture fingerprint and the island fingerprint.</returns>
    public static (string Picture, string Island) Fingerprint(string html) =>
        (GraphQualitySignature.Of(Picture(html)), GraphQualitySignature.Of(Island(html)));
}
