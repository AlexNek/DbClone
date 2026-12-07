using DbClone.Application.Relationship;
using DbClone.UI.Models.CatalogGraph;
using DbClone.UI.Services.GraphAnalysis;
using DbClone.UI.Services.GraphLayout;

namespace DbClone.UI.Services.Relationship;

/// <summary>
/// Builds the document from a graph: analyze, lay out, render — the three stages, ordered once here so
/// every caller produces the same document.
/// </summary>
/// <remarks>
/// The document is a string and nothing else: it names no path, so a live read and a stored catalog are
/// rendered by one pipeline and neither leaves a trace on disk.
/// </remarks>
internal sealed class RelationshipDocumentBuilder
{
    private readonly CatalogGraphAnalyzer _analyzer;
    private readonly GraphLayoutEngine _layout;
    private readonly CatalogGraphHtmlRenderer _renderer;

    /// <summary>Creates the builder over the three stages.</summary>
    /// <param name="analyzer">Turns the graph into the model the picture is drawn from.</param>
    /// <param name="layout">Places the cards and routes the arrows.</param>
    /// <param name="renderer">Emits the document.</param>
    public RelationshipDocumentBuilder(
        CatalogGraphAnalyzer analyzer,
        GraphLayoutEngine layout,
        CatalogGraphHtmlRenderer renderer)
    {
        _analyzer = analyzer ?? throw new ArgumentNullException(nameof(analyzer));
        _layout = layout ?? throw new ArgumentNullException(nameof(layout));
        _renderer = renderer ?? throw new ArgumentNullException(nameof(renderer));
    }

    /// <summary>Renders one graph into the document that describes it.</summary>
    /// <param name="view">The graph, read from a catalog or from a live database.</param>
    /// <returns>The document, or the layout failure that stopped it.</returns>
    internal RelationshipDocumentResult Build(RelationshipGraphView view) => Build(view, EmptyChips, default);

    /// <summary>Renders one graph, the caller's cancellation reaching the arrangement.</summary>
    /// <param name="view">The graph, read from a catalog or from a live database.</param>
    /// <param name="cancellation">The caller's own cancellation.</param>
    /// <returns>The document, or the layout failure that stopped it.</returns>
    internal RelationshipDocumentResult Build(RelationshipGraphView view, CancellationToken cancellation) =>
        Build(view, EmptyChips, cancellation);

    /// <summary>
    /// Renders one graph for the picture the reader is looking at: the clusters his page states are off are
    /// left out of the arrangement, and every card he can see is drawn again where it stood — the gesture
    /// behind the button that closes the hole a hide left (refactor 23, D1).
    /// </summary>
    /// <param name="view">The graph, read from a catalog or from a live database.</param>
    /// <param name="standing">The places the page handed back, how many of them a hand carried, and the selection it states.</param>
    /// <param name="holds">Which picture owns the place of a card that stands in it — see <see cref="EStandingPlaces"/>.</param>
    /// <param name="cancellation">The caller's own cancellation.</param>
    /// <param name="timeLimit">The arrangement's watchdog; see <see cref="Build(RelationshipGraphView, IReadOnlySet{int}, CancellationToken, TimeSpan?)"/>.</param>
    /// <returns>The document, or the layout failure that stopped it.</returns>
    internal RelationshipDocumentResult Build(
        RelationshipGraphView view,
        GraphPlacement standing,
        EStandingPlaces holds,
        CancellationToken cancellation = default,
        TimeSpan? timeLimit = null)
    {
        ArgumentNullException.ThrowIfNull(standing);

        return Draw(view, standing.ScreenChips, standing.Cards, standing.Moved, holds, cancellation, timeLimit);
    }

    /// <summary>
    /// Renders one graph with the clusters the reader switched off left out of the picture, so the
    /// cards that remain are arranged for the picture the reader is actually looking at instead of
    /// standing in a lattice sized for tables that are not drawn.
    /// </summary>
    /// <param name="view">The graph, read from a catalog or from a live database.</param>
    /// <param name="offChips">The chips the reader switched off, by chip index.</param>
    /// <returns>The document, or the layout failure that stopped it.</returns>
    internal RelationshipDocumentResult Build(RelationshipGraphView view, IReadOnlySet<int> offChips) =>
        Build(view, offChips, default);

    /// <summary>The three stages, for one picture drawn with a selection and a token.</summary>
    /// <param name="view">The graph, read from a catalog or from a live database.</param>
    /// <param name="offChips">The chips the reader switched off, by chip index.</param>
    /// <param name="cancellation">The caller's own cancellation.</param>
    /// <param name="timeLimit">
    /// The arrangement's watchdog, <see cref="GraphSearchBudget.MaximumElapsedLayoutTime"/> when omitted. A
    /// limit of zero answers with the plain complete arrangement, which is how the first picture reaches the
    /// reader while the refining is still to come.
    /// </param>
    /// <returns>The document, or the layout failure that stopped it.</returns>
    internal RelationshipDocumentResult Build(
        RelationshipGraphView view,
        IReadOnlySet<int> offChips,
        CancellationToken cancellation,
        TimeSpan? timeLimit = null) =>
        Draw(view, offChips, NoPlaces, NoMoves, EStandingPlaces.Arrangement, cancellation, timeLimit);

    /// <summary>No card stands anywhere yet, which is how a view starts and how a stored picture is drawn.</summary>
    private static readonly IReadOnlyDictionary<string, (double X, double Y)> NoPlaces =
        new Dictionary<string, (double X, double Y)>();

    /// <summary>No card was carried by a hand, which is how a picture the reader never moved arrives.</summary>
    private const int NoMoves = 0;

    /// <summary>
    /// The three stages, for one picture of a selection — and of the tables the selection hides, which the
    /// document carries anyway so a cluster the reader switches back on returns to the place he last saw.
    /// His own picture is handed to the arrangement as a candidate only where <see cref="HandsHisPicture"/>
    /// says the gesture asked for it (refactor 24, D2).
    /// </summary>
    /// <param name="view">The graph, read from a catalog or from a live database.</param>
    /// <param name="offChips">The chips the reader switched off, by chip index.</param>
    /// <param name="places">The painted place of every card he holds, by table reference.</param>
    /// <param name="moved">How many of those places his own hand carried.</param>
    /// <param name="holds">Which picture owns the place of a card that already stands in it.</param>
    /// <param name="cancellation">The caller's own cancellation.</param>
    /// <param name="timeLimit">The arrangement's watchdog, <see cref="GraphSearchBudget.MaximumElapsedLayoutTime"/> when omitted.</param>
    /// <returns>The document, or the layout failure that stopped it.</returns>
    private RelationshipDocumentResult Draw(
        RelationshipGraphView view,
        IReadOnlySet<int> offChips,
        IReadOnlyDictionary<string, (double X, double Y)> places,
        int moved,
        EStandingPlaces holds,
        CancellationToken cancellation,
        TimeSpan? timeLimit)
    {
        ArgumentNullException.ThrowIfNull(view);
        ArgumentNullException.ThrowIfNull(offChips);
        ArgumentNullException.ThrowIfNull(places);

        // The whole catalog is analyzed first: the document states it in full, and only the cards the reader
        // can see are handed to the arrangement, so the rest take no room in the picture (T28 kept).
        var whole = _analyzer.Analyze(view);
        var hidden = Hidden(whole, offChips);
        var shown = hidden.Count == 0 ? view : view.Without(hidden);

        // His stated picture joins the contest only where he asked for it; everywhere else the search is
        // the drafts it always ran, over the picture it always made (refactor 24, D2, D3).
        var arranged = hidden.Count == 0 ? whole : _analyzer.Analyze(shown);
        var result = Compute(arranged, places, HandsHisPicture(offChips, holds, moved), cancellation, timeLimit);
        if (result.Layout is not { } lattice)
        {
            return RelationshipDocumentResult.Failed(result.Failure!);
        }

        // The arrangement numbered its picture for the shown tables alone; the document answers for every
        // table the catalog holds, so the picture is widened to that numbering before a word is written.
        var layout = GraphStandingLayout.Compose(whole, arranged, lattice, places, holds);

        return RelationshipDocumentResult.Success(
            new RelationshipDocument(
                view.Origin,
                _renderer.Render(view, whole, layout, DateTimeOffset.Now, whole, offChips)),
            result.IsDegraded,
            result.IsRough,
            result.Facts,
            result.WasTimeSliced);
    }

    /// <summary>One search over one graph, with the picture his hand carried only where he asked for it.</summary>
    /// <param name="model">The graph to arrange.</param>
    /// <param name="places">The painted place of every card he holds, by table reference.</param>
    /// <param name="hands">Whether his own picture is in the contest.</param>
    /// <param name="cancellation">The caller's own cancellation.</param>
    /// <param name="timeLimit">The arrangement's watchdog.</param>
    /// <returns>The arrangement, or the reason there is none.</returns>
    private GraphLayoutResult Compute(
        CatalogGraphModel model,
        IReadOnlyDictionary<string, (double X, double Y)> places,
        bool hands,
        CancellationToken cancellation,
        TimeSpan? timeLimit) =>
        hands
            ? _layout.Compute(model, places, cancellation, timeLimit)
            : _layout.Compute(model, cancellation, timeLimit);

    /// <summary>
    /// Whether this drawing is the reader's own picture being arranged again on his command: the **Re-arrange**
    /// gesture and no other (a re-read places nothing of its own), a selection with nothing switched off (the
    /// compacted hole is arranged over the cards his places were painted under), and at least one card his
    /// hand carried (the page states a place for every card whether he moved it or not). Every other case
    /// states no places at all, so an untouched picture keeps the drafts it always ran (refactor 24, D2, D3;
    /// review E7).
    /// </summary>
    /// <param name="offChips">The chips the reader switched off, by chip index.</param>
    /// <param name="holds">Which picture owns the place of a card that already stands in it.</param>
    /// <param name="moved">How many of the stated places his own hand carried.</param>
    /// <returns>Whether the arrangement is handed his picture as a candidate.</returns>
    private static bool HandsHisPicture(IReadOnlySet<int> offChips, EStandingPlaces holds, int moved) =>
        offChips.Count == 0 && holds == EStandingPlaces.Arrangement && moved > 0;

    /// <summary>The selection that switches nothing off, which is how every document starts.</summary>
    private static readonly HashSet<int> EmptyChips = [];

    /// <summary>
    /// The tables a chip selection hides: a table goes when every chip of one of its axes is off,
    /// which is the rule the document's own script applies to a saved copy — resolved here instead,
    /// so the picture can be laid out without the tables that are not drawn.
    /// </summary>
    /// <param name="model">The analyzed whole catalog, with its chips and their claim sets.</param>
    /// <param name="offChips">The chips the reader switched off, by chip index.</param>
    /// <returns>The ids of the captured tables the selection hides.</returns>
    private static HashSet<string> Hidden(CatalogGraphModel model, IReadOnlySet<int> offChips)
    {
        var hidden = new HashSet<string>(StringComparer.Ordinal);
        if (offChips.Count == 0)
        {
            return hidden;
        }

        var kinds = new Dictionary<int, EClusterChipKind>(model.Chips.Count);
        foreach (var chip in model.Chips)
        {
            kinds[chip.Index] = chip.Kind;
        }

        foreach (var node in model.Nodes)
        {
            if (!node.IsCaptured
                || !model.ChipIndexesByNode.TryGetValue(node.Index, out var claims)
                || claims.Count == 0)
            {
                continue;
            }

            // Each axis filters on its own: a schema the reader switched off hides its tables even
            // when a cyclic-group chip also claims them (T27).
            var axes = new Dictionary<EClusterChipKind, (int All, int Off)>();
            foreach (var claim in claims)
            {
                if (!kinds.TryGetValue(claim, out var kind))
                {
                    continue;
                }

                axes.TryGetValue(kind, out var counts);
                axes[kind] = (counts.All + 1, counts.Off + (offChips.Contains(claim) ? 1 : 0));
            }

            foreach (var axis in axes.Values)
            {
                if (axis.Off == axis.All)
                {
                    hidden.Add(node.Id);
                    break;
                }
            }
        }

        return hidden;
    }
}
