using DbClone.Application.Relationship;
using DbClone.UI.Services.GraphAnalysis;
using DbClone.UI.Services.GraphLayout;
using DbClone.UI.Services.Relationship;
using FluentAssertions;

namespace UI.Tests.CatalogGraph;

/// <summary>
/// What one emitted page states on the surfaces that carry no clock: the picture block and the data island as
/// fingerprints, and the counts of what the reader sees painted. This is the row refactor 24's identity gate is
/// diffed against (D2) — the recorded output of a document built with no stated places, which is the case the
/// seventh seed must leave alone.
/// </summary>
/// <param name="Fixture">Which catalog the page was drawn from.</param>
/// <param name="Picture">The fingerprint of the <c>&lt;svg id="pic"&gt;</c> block.</param>
/// <param name="PictureChars">How much text that block holds, so a drift shows its size as well as its fact.</param>
/// <param name="Island">The fingerprint of the data island.</param>
/// <param name="IslandChars">How much text the island holds.</param>
/// <param name="PaintedCards">The cards the page paints.</param>
/// <param name="PaintedRelations">The relations the page paints.</param>
internal sealed record GraphPageBaseline(
    string Fixture,
    string Picture,
    int PictureChars,
    string Island,
    int IslandChars,
    int PaintedCards,
    int PaintedRelations)
{
    /// <summary>Reads the baseline off a document the builder emitted for a fixture.</summary>
    /// <param name="fixture">Which catalog the page was drawn from.</param>
    /// <param name="html">The emitted document.</param>
    /// <returns>The row a run states.</returns>
    public static GraphPageBaseline Of(string fixture, string html)
    {
        var (picture, island) = GraphPageSurfaces.Fingerprint(html);
        var document = GraphRenderedDocument.Parse(html);

        return new GraphPageBaseline(
            fixture,
            picture,
            GraphPageSurfaces.Picture(html).Length,
            island,
            GraphPageSurfaces.Island(html).Length,
            document.PaintedCards,
            document.PaintedRelations);
    }

    /// <summary>The page a fixture states when the reader has carried no card and switched off nothing.</summary>
    /// <param name="view">The graph as the fixture hands it over.</param>
    /// <returns>The emitted document's markup.</returns>
    public static string PageOf(RelationshipGraphView view) => PageOfWithFacts(view).OrThrow().Html;

    /// <summary>
    /// The same page, with the facts it was built under: a caller that judges a recorded row has to know whether
    /// a clock ended the search, because a cut search draws what the machine reached — a page that differs from
    /// the recorded one by how fast the machine was rather than by anything the tree changed. The request's
    /// watchdog is <see cref="RelationshipDocumentResult.IsDegraded"/> and a refinement pass that ran out of its
    /// share of the clock is <see cref="RelationshipDocumentResult.WasTimeSliced"/>; both make the picture a
    /// fact about the machine.
    /// </summary>
    /// <param name="view">The graph as the fixture hands it over.</param>
    /// <returns>The build, with the flags stating whether a clock cut it.</returns>
    public static RelationshipDocumentResult PageOfWithFacts(RelationshipGraphView view) =>
        Result(view, builder => builder.Build(view));

    /// <summary>
    /// The page the <b>Re-arrange</b> command states over a picture no hand carried: the painted place of every
    /// card the page on screen holds, handed back on a placement that states no moved card. This is the case
    /// refactor 24's <c>moved &gt; 0</c> trigger exists for, and the recorded row is what it must answer with
    /// (plan D2, review E5).
    /// </summary>
    /// <param name="view">The graph as the fixture hands it over.</param>
    /// <param name="page">The page that stands on screen, as <see cref="PageOf"/> built it.</param>
    /// <returns>The markup the button answers with.</returns>
    public static string RearrangedPageOf(RelationshipGraphView view, string page)
    {
        var model = new CatalogGraphAnalyzer().Analyze(view);
        var drawn = GraphRenderedDocument.Parse(page);
        var places = new Dictionary<string, (double X, double Y)>(StringComparer.Ordinal);
        foreach (var node in model.Nodes)
        {
            var card = drawn.CardPlaces[node.Index];
            places[node.Id] = (card.TopLeft.X, card.TopLeft.Y);
        }

        return Built(
            view,
            builder => builder.Build(view, GraphPlacement.Empty with { Cards = places }, EStandingPlaces.Arrangement));
    }

    /// <summary>Builds one document with the real three stages and refuses a failure.</summary>
    /// <param name="view">The graph as the fixture hands it over.</param>
    /// <param name="build">The command the page is asked of.</param>
    /// <returns>The emitted document's markup.</returns>
    private static string Built(
        RelationshipGraphView view,
        Func<RelationshipDocumentBuilder, RelationshipDocumentResult> build) =>
        Result(view, build).OrThrow().Html;

    /// <summary>Builds one document with the real three stages and refuses a failure.</summary>
    /// <param name="view">The graph as the fixture hands it over.</param>
    /// <param name="build">The command the page is asked of.</param>
    /// <returns>The build itself, so a caller can read the facts it states.</returns>
    private static RelationshipDocumentResult Result(
        RelationshipGraphView view,
        Func<RelationshipDocumentBuilder, RelationshipDocumentResult> build)
    {
        var builder = new RelationshipDocumentBuilder(
            new CatalogGraphAnalyzer(),
            new GraphLayoutEngine(),
            new CatalogGraphHtmlRenderer());
        var result = build(builder);
        result.IsSuccess.Should().BeTrue($"the picture is drawn, not refused: {result.Failure?.Message}");

        return result;
    }
}
