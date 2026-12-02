using System.Text;
using DbClone.Application.Relationship;
using DbClone.UI.Models.CatalogGraph;
using DbClone.UI.Services.GraphHtml;
using DbClone.UI.Services.GraphLayout;

namespace DbClone.UI.Services;

/// <summary>
/// The emit stage: writes the analyzed graph and its coordinates as one self-contained HTML document.
/// It formats, escapes and emits; every decision it makes has already been made by the analyzer or
/// the layout pass, and it never reads a file, a clock or a culture.
/// </summary>
/// <remarks>
/// <para>
/// This class is a coordinator only: it writes the document's shell and asks one writer per region
/// for that region's markup — the header and legend, the cluster bar, the workspace with its stage
/// and panel, the register, and the data island. Each region has its own writer, so a change to the
/// register cannot reach the picture and a change to the island cannot reach the markup (D12).
/// </para>
/// <para>
/// No catalog string reaches markup as markup: names, comments and constraint text go through
/// <see cref="GraphHtmlText.Escape(string)"/> in the body and through the JSON encoder inside the data
/// island, and the script addresses elements by number rather than by name.
/// </para>
/// <para>
/// The document is a pure function of its four arguments, so the same origin produces the same bytes
/// twice — which is what makes two views of one origin comparable and a diff of two views readable.
/// </para>
/// </remarks>
internal sealed class CatalogGraphHtmlRenderer
{
    /// <summary>Writes the whole document.</summary>
    /// <param name="view">The origin as read back, for the facts the graph itself does not carry.</param>
    /// <param name="model">
    /// The graph the document states: every table the catalog holds, whether the reader left a cluster
    /// switched off or not, so the header, the workspace, the register and the island all answer to one
    /// catalog (refactor 23, D1, §4).
    /// </param>
    /// <param name="layout">The computed picture, covering every card <paramref name="model"/> states.</param>
    /// <param name="generatedAt">When the file was written, passed in so the document stays a function of its arguments.</param>
    /// <param name="whole">
    /// The analyzed whole catalog: the numbering the cards claim in and the set of chips that are switches,
    /// which is what the bar prints from. It is the same graph <paramref name="model"/> is today, and it
    /// stays a separate argument because the bar and the picture are not allowed to disagree.
    /// </param>
    /// <param name="offChips">
    /// The chips the reader switched off, which the bar prints as off so the document opens on the screen
    /// he was looking at. <see langword="null"/> when nothing is switched off.
    /// </param>
    /// <returns>The document, as text.</returns>
    public string Render(
        RelationshipGraphView view,
        CatalogGraphModel model,
        CatalogGraphLayout layout,
        DateTimeOffset generatedAt,
        CatalogGraphModel? whole = null,
        IReadOnlySet<int>? offChips = null)
    {
        ArgumentNullException.ThrowIfNull(view);
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(layout);

        var bar = whole ?? model;
        var off = offChips ?? NoChips;

        var html = new StringBuilder(1 << 16);
        WriteHead(html, view);

        // The marks are defined once, for the whole document: the arrows in the viewport and the samples
        // in the key reference the same shapes, so the key cannot promise a mark the picture never draws.
        GraphMarkerDefs.WriteTo(html);

        new GraphPageHeaderWriter(view, model, generatedAt).WriteTo(html);
        new GraphClusterBarWriter(bar, off).WriteTo(html);
        new GraphWorkspaceWriter(model, new GraphPictureWriter(model, layout, bar)).WriteTo(html);
        new GraphRegisterWriter(model).WriteTo(html);
        new GraphIslandWriter(view, model, bar, off).WriteTo(html);
        WriteScript(html);

        html.Append("</body>\n</html>\n");
        return html.ToString();
    }

    /// <summary>The selection a whole-catalog picture is drawn for: no chip is switched off.</summary>
    private static readonly HashSet<int> NoChips = [];

    private static void WriteHead(StringBuilder html, RelationshipGraphView view)
    {
        html.Append("<!DOCTYPE html>\n<html lang=\"en\">\n<head>\n");
        html.Append("<meta charset=\"utf-8\">\n");
        html.Append("<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">\n");
        html.Append("<title>Relationships \u2014 ")
            .Append(GraphHtmlText.Escape(view.Origin.Label))
            .Append("</title>\n");
        html.Append("<style>\n").Append(CatalogGraphStyles.Css).Append("\n</style>\n");
        html.Append("</head>\n<body>\n");
    }

    private static void WriteScript(StringBuilder html) =>
        html.Append("<script>\n").Append(CatalogGraphScript.Javascript).Append("\n</script>\n");
}
