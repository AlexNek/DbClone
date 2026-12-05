using System.ComponentModel;
using System.IO;
using System.Text;
using System.Text.Json;

using DbClone.Application.Relationship;
using DbClone.UI.Services.Relationship;

using Microsoft.Extensions.Logging;
using Microsoft.Web.WebView2.Core;

using Wpf.Ui.Controls;

namespace DbClone.UI.Views;

/// <summary>
/// The in-app viewer (D6): one reusable window that hosts the document served from memory, with the
/// three explicit actions a reader needs — re-read the origin, hand the document to the browser, keep a
/// copy. It never learns where the document came from beyond the origin it was handed.
/// </summary>
/// <remarks>
/// <para>
/// The document is answered through <see cref="CoreWebView2.WebResourceRequested"/> rather than
/// <c>NavigateToString</c>, which caps a document at 2 MB while the data island carries every column,
/// key, index and check expression (D5). Every other address is refused, so the document cannot reach
/// the network even if a future edit adds an external reference.
/// </para>
/// <para>
/// The document may speak once, and only about one thing: which clusters the reader switched off. That
/// statement is the screen the page is showing, and the window records it — a chip is a display state, so
/// hiding a cluster leaves the picture on screen standing and moves no card (D1 of the cluster-hiding
/// refactor). Switching a cluster back on is the same kind of statement: every document carries every table
/// of the catalog, so no message asks the window for a picture (refactor 23, D1).
/// </para>
/// <para>
/// The window reads two values out of the document and serves neither back over the page: where its picture
/// stands, so a document served again for another cluster selection opens where the reader left the one it
/// replaces (T28), and which cards it holds and where each one is painted, so the picture built next draws
/// them at that place instead of standing them back where an arrangement put them (refactor 22, D3, D4;
/// refactor 23, D1). The places go into the next document as its own rectangles and not into the one on
/// screen: nothing is replayed over a page that has finished loading.
/// </para>
/// </remarks>
internal sealed partial class RelationshipViewWindow : FluentWindow
{
    /// <summary>A reserved top-level domain: it can never resolve to a real host.</summary>
    private const string Host = "https://dbclone.invalid";

    /// <summary>The one address the viewer answers; the query carries a version, never a document.</summary>
    private const string DocumentAddress = Host + "/graph.html";

    /// <summary>UTF-8 without a byte-order mark, the encoding every writer in the product uses.</summary>
    private static readonly UTF8Encoding NoBomUtf8 = new(encoderShouldEmitUTF8Identifier: false);

    /// <summary>The selection that switches nothing off.</summary>
    private static readonly HashSet<int> EmptyChips = [];

    /// <summary>How many chips one document may state, which no catalog's bar exceeds.</summary>
    private const int MaxOffChips = 512;

    /// <summary>
    /// How long the one message may be: a selection of <see cref="MaxOffChips"/> indexes never needs more,
    /// so a larger payload is not a selection and is not read.
    /// </summary>
    private const int MaxMessageLength = 8 * 1024;

    /// <summary>
    /// The one expression the viewer evaluates in the document: where its picture stands. Reading it
    /// before the document is served again is what keeps a chip from moving the view (D6, T28).
    /// </summary>
    private const string CameraExpression = "window.dbcloneCamera ? window.dbcloneCamera() : null";

    /// <summary>
    /// The second expression the viewer evaluates in the document: which cards it holds and where each one
    /// is painted. A hand move lives in the live document and nowhere else, so it is read out before the
    /// document is replaced and built into the next one as that document's own rectangles (refactor 22,
    /// D3, D4; refactor 23, D1).
    /// </summary>
    private const string PlacementExpression = "window.dbclonePlacement ? window.dbclonePlacement() : null";

    /// <summary>
    /// The third expression the viewer evaluates in the document, and only on the re-arrangement path: how
    /// many cards a hand carried. The page states a place for every card it holds whether he moved one or
    /// not, so this count is the only thing that tells his own work from the arrangement's drawing handed
    /// back to it (refactor 24, D2). It is asked here rather than inside <see cref="ReadPlacementAsync"/>,
    /// because a re-read calls that same reader and a re-read places nothing of its own (review E7).
    /// </summary>
    private const string HandMovedExpression =
        "(function(){return document.querySelectorAll('#viewport .node[transform]').length;})()";

    private readonly ILogger _logger;
    private readonly Func<RelationshipDocument, CancellationToken, Task> _openInBrowser;
    private readonly Func<RelationshipDocument, CancellationToken, Task> _saveAs;

    private RelationshipDocument? _document;

    /// <summary>The notice on screen before any document exists, which the document replaces.</summary>
    private string? _page;
    private Func<GraphPlacement, CancellationToken, Task<RelationshipDocument>>? _reRead;
    private Func<GraphPlacement, RelationshipDocumentResult>? _reshape;

    /// <summary>
    /// The reader's own work on the picture: the place every card it holds is painted at and the selection
    /// the page states. It belongs to the view that earned it, so a new view clears both (D1, E4).
    /// </summary>
    private GraphPlacement _placement = GraphPlacement.Empty;

    /// <summary>
    /// The sentence a long action writes before its work starts and keeps until the document that carries its
    /// result is on screen: the reader's proof that his click was heard while the picture he is looking at is
    /// still the one being replaced (refactor 23, D5). Installing a document keeps it instead of clearing it.
    /// </summary>
    private string? _waitingLine;

    /// <summary>
    /// The sentence the armed navigation owes the line when it finishes — the result of the action that started
    /// it, and nothing at all when that action has nothing to say. It belongs to the navigation it was armed on
    /// and every address the viewer starts retires it, so a superseded navigation cannot print it beside a
    /// picture nobody asked for (D5, D6).
    /// </summary>
    private string? _completionLine;

    /// <summary>
    /// The navigation the viewer is waiting to finish, unknown until that navigation starts and the reason a
    /// completion is judged by the navigation it finished rather than by a counter the viewer itself moved
    /// (D4).
    /// </summary>
    private ulong? _armedNavigation;
    private CoreWebView2? _core;
    private int _version;

    /// <summary>Creates the window over the two actions the reader can take on the document it holds.</summary>
    /// <param name="logger">The app's logger.</param>
    /// <param name="openInBrowser">Writes the document to the fallback path and hands it to the shell.</param>
    /// <param name="saveAs">Asks where to keep a copy and writes it there.</param>
    public RelationshipViewWindow(
        ILogger logger,
        Func<RelationshipDocument, CancellationToken, Task> openInBrowser,
        Func<RelationshipDocument, CancellationToken, Task> saveAs)
    {
        InitializeComponent();

        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _openInBrowser = openInBrowser ?? throw new ArgumentNullException(nameof(openInBrowser));
        _saveAs = saveAs ?? throw new ArgumentNullException(nameof(saveAs));
    }

    /// <summary>Shows one document, replacing whatever the window held, and reuses the window itself.</summary>
    /// <param name="document">The document to show.</param>
    /// <param name="reRead">
    /// How to read the origin again and draw it where the reader's cards stand, or <see langword="null"/>
    /// when it cannot be re-read.
    /// </param>
    /// <param name="reshape">
    /// How to draw the same origin again for the places and the selection the screen holds, or
    /// <see langword="null"/> when the document cannot be drawn again. It answers with the whole
    /// arrangement, so a picture that came back degraded or rough can be said beside it (D6).
    /// </param>
    /// <param name="ct">The caller's cancellation token.</param>
    internal async Task ShowDocumentAsync(
        RelationshipDocument document,
        Func<GraphPlacement, CancellationToken, Task<RelationshipDocument>>? reRead,
        Func<GraphPlacement, RelationshipDocumentResult>? reshape,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(document);

        if (!IsVisible) Show();
        Activate();

        // A new view of an origin starts at the whole catalog, whatever the previous one was showing, and
        // at the picture's own place, because the previous camera is no longer meaningful here. Nor is any
        // card the reader carried in another catalog: a table reference names a table of one (E4). Nor is a
        // sentence the line still owes: it belonged to the view that wrote it (D5).
        _placement = GraphPlacement.Empty;
        _waitingLine = null;

        await SetDocumentAsync(document, reRead, reshape, camera: null, _placement, ct).ConfigureAwait(true);
    }

    /// <summary>
    /// Opens the window before its document exists and states what the request is doing, so the reader
    /// is looking at the viewer from the moment it was asked for rather than at a desktop that says
    /// nothing while the origin is read.
    /// </summary>
    /// <param name="notice">The origin, the sentence and the reason or the promise beside it.</param>
    /// <param name="ct">The caller's cancellation token.</param>
    internal async Task ShowNoticeAsync(RelationshipNotice notice, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(notice);

        if (!IsVisible) Show();
        Activate();

        // Nothing of a previous document may be acted on here: the toolbar offers no re-read, no copy
        // and nothing to hand to the browser until the picture that carries them is on screen.
        _document = null;
        _reRead = null;
        _reshape = null;
        _placement = GraphPlacement.Empty;
        _waitingLine = null;
        _page = RelationshipNoticePage.Of(notice);

        ReReadButton.IsEnabled = false;
        ReArrangeButton.IsEnabled = false;
        Status.Text = string.Empty;

        var title = $"Relationship view \u2014 {notice.Origin}";
        Title = title;
        Bar.Title = title;

        await EnsureRuntimeAsync(ct).ConfigureAwait(true);

        Navigate(camera: null);
    }

    /// <summary>
    /// The window is kept for the next view: a close request hides it, and the process still ends when
    /// the main window closes, because the app shuts down on that event (D6).
    /// </summary>
    /// <param name="e">The closing arguments; the close is cancelled.</param>
    protected override void OnClosing(CancelEventArgs e)
    {
        e.Cancel = true;
        Hide();

        base.OnClosing(e);
    }

    private async Task SetDocumentAsync(
        RelationshipDocument document,
        Func<GraphPlacement, CancellationToken, Task<RelationshipDocument>>? reRead,
        Func<GraphPlacement, RelationshipDocumentResult>? reshape,
        GraphCamera? camera,
        GraphPlacement placement,
        CancellationToken ct)
    {
        _document = document;
        _reRead = reRead;
        _reshape = reshape;
        _placement = placement;

        // The notice has been replaced: the page served from now on is the document's own.
        _page = null;

        // What the bar offers comes from what the window now holds, and from whether a long action is already
        // waiting on the line (D2, E9).
        UpdateToolbar();

        // The line keeps saying what the action that asked for this document was doing until the picture is
        // actually on screen: clearing it on the install would leave the reader silent through the very wait
        // he was told about, and the navigation he is owed answers it (D5, rule 3).
        Status.Text = _waitingLine ?? string.Empty;

        var title = $"Relationship view \u2014 {Describe(document.Origin)}";
        Title = title;
        Bar.Title = title;

        await EnsureRuntimeAsync(ct).ConfigureAwait(true);

        Navigate(camera);
    }

    /// <summary>
    /// Takes the viewer to the document it now holds: a new address every time, so nothing cached can
    /// answer with the previous picture, and the reader's camera in the query when the same origin is served
    /// again, so the picture opens where he left it. The cards need no address at all — the document is
    /// built with the places its cards are painted at (refactor 23, D1).
    /// </summary>
    /// <param name="camera">Where the picture stands, or <see langword="null"/> for its own place.</param>
    private void Navigate(GraphCamera? camera)
    {
        _version++;
        _armedNavigation = null;

        // Whatever the last navigation was owed dies with it: this address starts the one that answers for the
        // picture the viewer serves next (D5).
        _completionLine = null;

        _core!.Navigate(DocumentUri(_version, camera));
    }

    /// <summary>
    /// The address one document is served at: the version it was made for, and the camera when the reader had
    /// taken one. Nothing else travels in an address — no card place, no selection, no document.
    /// </summary>
    /// <param name="version">The viewer's own count of the documents it has served.</param>
    /// <param name="camera">Where the picture stands, or <see langword="null"/> for its own place.</param>
    /// <returns>The address, as the viewer writes it.</returns>
    internal static string DocumentUri(int version, GraphCamera? camera) =>
        $"{DocumentAddress}?v={version}{camera?.Query() ?? string.Empty}";

    /// <summary>Starts the engine once, in one profile folder per install, and blocks everything it may fetch.</summary>
    private async Task EnsureRuntimeAsync(CancellationToken ct)
    {
        if (_core is not null) return;

        ct.ThrowIfCancellationRequested();

        var profile = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            AppFolder.Name,
            "WebView2");
        Directory.CreateDirectory(profile);

        var environment = await CoreWebView2Environment.CreateAsync(
                browserExecutableFolder: null,
                userDataFolder: profile,
                options: new CoreWebView2EnvironmentOptions(
                    additionalBrowserArguments: "--disk-cache-size=4194304 --inprivate"))
            .ConfigureAwait(true);

        await View.EnsureCoreWebView2Async(environment).ConfigureAwait(true);

        _core = View.CoreWebView2;
        _core.Settings.AreDevToolsEnabled = false;
        _core.Settings.AreDefaultContextMenusEnabled = false;
        _core.Settings.IsStatusBarEnabled = false;
        _core.Settings.IsWebMessageEnabled = true;
        _core.Settings.AreDefaultScriptDialogsEnabled = false;

        _core.AddWebResourceRequestedFilter(DocumentAddress + "*", CoreWebView2WebResourceContext.All);
        _core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
        _core.WebResourceRequested += OnWebResourceRequested;
        _core.WebMessageReceived += OnWebMessage;

        // The one signal that a document the viewer served has finished loading: needed for exactly the
        // placements an address could not carry, and idle for every other navigation (D4, W12). Starting is
        // watched only to learn which navigation a waiting placement belongs to.
        _core.NavigationStarting += OnNavigationStarting;
        _core.NavigationCompleted += OnNavigationCompleted;
    }

    /// <summary>Answers the document's own address from memory and refuses every other address.</summary>
    private void OnWebResourceRequested(object? sender, CoreWebView2WebResourceRequestedEventArgs e)
    {
        if (_core is null) return;

        if (e.Request.Uri.StartsWith(DocumentAddress, StringComparison.OrdinalIgnoreCase))
        {
            // Before a document exists the window holds the notice that says the request was heard;
            // both are served from memory and neither names a file.
            var body = new MemoryStream(NoBomUtf8.GetBytes(_document?.Html ?? _page ?? string.Empty));
            e.Response = _core.Environment.CreateWebResourceResponse(
                body,
                200,
                "OK",
                "Content-Type: text/html; charset=utf-8\r\nCache-Control: no-store");

            return;
        }

        e.Response = _core.Environment.CreateWebResourceResponse(
            null,
            403,
            "Forbidden",
            "Content-Length: 0\r\n");
    }

    /// <summary>
    /// Whether one of the viewer's slow actions is waiting on the sentence it armed. The line is written before
    /// the work starts and retired when its navigation lands or fails, so it is also the record that the window
    /// has an action in flight (D5).
    /// </summary>
    private bool AwaitingResult => _waitingLine is not null;

    /// <summary>
    /// The toolbar as the window now stands: an action is offered when the document on screen can answer it,
    /// and neither is offered while a long action is waiting for its picture — a second gesture would start a
    /// navigation that retires the first action's sentence and leave the reader reading a verdict about a page
    /// he never asked for (D2, D5, E9).
    /// </summary>
    /// <remarks>
    /// The arrangement is offered on the document alone, exactly as the re-read is: which clusters are switched
    /// off decides what the press <em>does</em>, never whether it may be pressed. A command the reader can see
    /// but is refused because he hid nothing is the worse rule, and the picture he carried by hand is worth
    /// arranging again whether or not he left a hole (refactor 24, D-24-8). What the press hands to the search
    /// is decided where the drawing is made — <c>RelationshipDocumentBuilder.HandsHisPicture</c>.
    /// </remarks>
    private void UpdateToolbar()
    {
        var idle = !AwaitingResult;
        ReReadButton.IsEnabled = idle && _reRead is not null;
        ReArrangeButton.IsEnabled = idle && _reshape is not null;
    }

    /// <summary>
    /// What the arrangement said about the picture it returned, in the words the reader already meets in the
    /// log — the phrases are the log's own, stated once for both, so the line beside the picture and the record
    /// of the run cannot drift apart, and the lead names the gesture the reader actually took (D6). Nothing to
    /// say writes nothing, so a plain re-arrangement leaves the line clear rather than filling it with a success.
    /// A reader whose own placement won is the one exception: he is owed the reason the picture looks unchanged,
    /// which is the seed he supplied and not the command doing nothing (refactor 24, D4).
    /// </summary>
    /// <param name="built">The document just arranged, with the search's own verdict on it.</param>
    /// <param name="lead">The action that produced the picture being described, named by its caller.</param>
    /// <returns>The sentence, or <see langword="null"/> when the arrangement has nothing to admit.</returns>
    internal static string? Verdict(RelationshipDocumentResult built, string lead)
    {
        var kept = RelationshipArrangementWords.Kept(built.Facts);
        var sentence = RelationshipArrangementWords.Sentence(built.IsDegraded, built.IsRough);

        return (kept, sentence) switch
        {
            (null, null) => null,
            (not null, null) => $"{lead}: {kept}.",
            (null, not null) => $"{lead}: {sentence}",
            (not null, not null) => $"{lead}: {kept}; {sentence}",
        };
    }

    /// <summary>
    /// The one message a document may post: the clusters the reader switched off. A payload of any other
    /// shape is ignored rather than guessed at, and a document that posts nothing changes nothing. The
    /// message is recorded and answered on the page — a chip switches cards and arrows off and back on by
    /// classes, so it asks the host for no document and moves no card (D1).
    /// </summary>
    private void OnWebMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        if (_core is null || _reshape is null) return;
        if (!TryReadOffChips(e.WebMessageAsJson, out var offChips)) return;

        // The selection is recorded whatever it does next, so the window's values cannot lag behind the
        // screen with nothing left to correct them (W5).
        _placement = _placement with { ScreenChips = offChips };

        // The screen the window records is the screen the next drawing is made for — including a hide the page
        // answers on its own, with no new document at all (D2). The bar is restated from that record rather than
        // handed back by it: a chip decides what a press does, not whether the press is offered, and the bar is
        // never offered while an action is waiting on the line, whatever the page reports (E9, D-24-8).
        UpdateToolbar();
    }

    /// <summary>
    /// Draws the held origin again around the clusters that are off, so the cards that remain are compacted
    /// into the room the hide left and the hidden ones are emitted at the place the reader last saw. Nothing
    /// is read from the origin: it is the one the document already describes, and only the arrangement
    /// changes. The picture on screen is read first — where it stands, where every card it holds is painted
    /// and how many of them his hand carried — so the arrangement is built from what the reader is looking
    /// at rather than from what the window remembered before his click landed. The reader asks for it with
    /// the **Re-arrange** button, and it is the only gesture that reaches this method — a chip is answered
    /// on the page (D1, D2).
    /// </summary>
    private async Task ReshapeAsync()
    {
        var reshape = _reshape;
        if (reshape is null || _core is null || AwaitingResult) return;

        // Choosing a cluster arranges the picture again, which is the slowest thing a click here can ask
        // for. The arrangement holds nothing of the window's, so it is worked out on another thread while the
        // line beside the picture says that the click was heard and that the picture on screen is still the
        // one being replaced (D5). The pointer was never that channel: over the browser surface the reader
        // does not see it change, so it is gone and the line carries the wait alone.
        var previous = _document;
        _waitingLine = "Re-arranging the picture\u2026";
        Status.Text = _waitingLine;
        UpdateToolbar();

        try
        {
            var camera = await ReadCameraAsync().ConfigureAwait(true);
            var stated = await ReadPlacementAsync().ConfigureAwait(true);
            var moved = await ReadHandMovedAsync().ConfigureAwait(true);

            // The page's own places join the ones the window keeps, and the selection it states is the one
            // the new document is drawn for: the cards the reader cannot see keep the place he saw them at.
            // The count of what his hand carried travels with them, because the arrangement takes his shape
            // as a candidate only where a hand actually carried one of these cards (refactor 24, D2).
            var standing = _placement.WithStated(stated ?? GraphPlacement.Empty) with { Moved = moved };
            var built = await Task.Run(() => reshape(standing)).ConfigureAwait(true);

            // Another document took the screen while this one was being arranged: the address belongs to the
            // picture it was built for, and the reader is no longer looking at either of them. The wait this
            // action promised is over with it, and nothing of it may be re-shown by a later install (D5).
            if (!ReferenceEquals(_document, previous))
            {
                _waitingLine = null;
                return;
            }

            var document = built.OrThrow();
            _document = document;
            _placement = standing;

            Navigate(camera);

            // The picture the reader asked for is on its way to the screen, and what the search had to say
            // about how it was made is owed to the line the moment it stands there — said beside the picture
            // and never left in the log alone (D6). The lead is the button he pressed, which is the only
            // thing that reaches this method now (D1, D6).
            _completionLine = Verdict(built, RelationshipArrangementWords.ReArrangedLead);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "The relationship view could not be drawn again for another selection");
            _waitingLine = null;
            Status.Text = ex.Message;
            UpdateToolbar();
        }
    }

    /// <summary>
    /// The expression that answers with the page as it stands, with how many cards a hand carried and with
    /// whether the reader left a different selection switched off: the two counts together keep an
    /// unchanged picture from being copied across the process boundary by the megabyte, and they are what
    /// says whether a copy has anything to keep.
    /// </summary>
    private const string ShownPageExpression =
        "(function(){var moved=document.querySelectorAll('#viewport .node[transform]').length;"
        + "var changed=window.dbcloneSelectionChanged?window.dbcloneSelectionChanged():false;"
        + "return JSON.stringify({moved:moved,changed:changed,page:document.documentElement.outerHTML});})()";

    /// <summary>The declaration the page is served with; a captured page is written back under it.</summary>
    private const string PageDoctype = "<!DOCTYPE html>\n";

    /// <summary>
    /// Where the picture on screen stands, as the document itself answers. A camera that cannot be
    /// read is no camera: the document opens at its own size rather than at a guess.
    /// </summary>
    private async Task<GraphCamera?> ReadCameraAsync()
    {
        if (_core is null) return null;

        try
        {
            var statement = await _core.ExecuteScriptAsync(CameraExpression).ConfigureAwait(true);

            return GraphCamera.TryRead(statement, out var camera) ? camera : null;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "The relationship view could not read where its picture stood");
            return null;
        }
    }

    /// <summary>
    /// The cards the reader carried and where he left them, as the document itself answers. A placement
    /// that cannot be read is no placement: the entries the window already holds stand, and a page that
    /// states none has nothing of its reader's to add.
    /// </summary>
    private async Task<GraphPlacement?> ReadPlacementAsync()
    {
        if (_core is null) return null;

        try
        {
            var statement = await _core.ExecuteScriptAsync(PlacementExpression).ConfigureAwait(true);

            return GraphPlacement.TryRead(statement, out var placement) ? placement : null;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "The relationship view could not read where its cards stood");
            return null;
        }
    }

    /// <summary>
    /// How many cards a hand carried, as the page stands them: a generated picture was carried by nobody and
    /// answers with nought. A count that cannot be read is nought too, which is the arm that hands the
    /// arrangement nothing — the picture the reader never moved keeps the drafts it always ran (D2).
    /// </summary>
    private async Task<int> ReadHandMovedAsync()
    {
        if (_core is null) return 0;

        try
        {
            var answer = await _core.ExecuteScriptAsync(HandMovedExpression).ConfigureAwait(true);

            return JsonSerializer.Deserialize<int>(answer);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "The relationship view could not read how many cards a hand carried");
            return 0;
        }
    }

    /// <summary>
    /// Notes which navigation the viewer is waiting on. Every address the viewer writes carries the version
    /// it was made for, so a navigation that was superseded before it started cannot claim the wait, and the
    /// wait is kept for the navigation that is really being shown (D4). Nothing is handed to the page when
    /// it finishes — the document is built with the places its cards stand at — so what a completion is armed
    /// for now is the word the reader is owed beside it.
    /// </summary>
    private void OnNavigationStarting(object? sender, CoreWebView2NavigationStartingEventArgs e)
    {
        if (CarriesCurrentVersion(e.Uri))
        {
            _armedNavigation = e.NavigationId;
        }
    }

    /// <summary>Whether an address is the document at the version the viewer is on now.</summary>
    private bool CarriesCurrentVersion(string address)
    {
        var led = $"{DocumentAddress}?v={_version}";

        return address.StartsWith(led, StringComparison.Ordinal)
            && (address.Length == led.Length || address[led.Length] == '&');
    }

    /// <summary>
    /// The one navigation the viewer armed, released whatever it made of itself (W12). Nothing is handed to
    /// the page here: every card is emitted at the place the picture was built with, so a document that has
    /// finished loading has no work left to be applied over it (refactor 23, D1). What the load does answer
    /// for is the line — this is the moment the picture is on screen, and so the moment the sentence the
    /// waiting reader was promised is replaced by the one its own action owes, empty when it owes nothing, and
    /// by the reason instead when the navigation made no picture at all (D5). A navigation the viewer has since
    /// superseded claims nothing, because its id is no longer the one that was armed.
    /// </summary>
    private void OnNavigationCompleted(object? sender, CoreWebView2NavigationCompletedEventArgs e)
    {
        if (e.NavigationId != _armedNavigation) return;

        _armedNavigation = null;
        _waitingLine = null;
        var verdict = _completionLine;
        _completionLine = null;

        // The sentence the action owed describes a picture that arrived; printing it over a page that never
        // loaded would claim a result the reader cannot see, so a failed navigation states its reason and the
        // bar comes back either way, because that wait is over (D5, E9).
        Status.Text = e.IsSuccess
            ? verdict ?? string.Empty
            : $"The picture could not be displayed: {e.WebErrorStatus}.";
        UpdateToolbar();
    }

    /// <summary>
    /// The page exactly as the reader left it: a card they carried stays where they put it, the relations
    /// it joins stay drawn to it, and a cluster they switched off stays hidden. A copy taken from the
    /// document as it was built would stand every card back where the arrangement left it and show again
    /// what the reader asked not to see.
    /// </summary>
    /// <returns>
    /// The page as HTML, or <see langword="null"/> when the screen states nothing the built document does
    /// not — the document as it was built is then the page on screen, and copying it keeps the file small.
    /// </returns>
    /// <exception cref="InvalidOperationException">The page answered with nothing that could be read.</exception>
    internal async Task<string?> ReadShownHtmlAsync()
    {
        if (_core is null) return null;

        string answer;
        try
        {
            answer = await _core.ExecuteScriptAsync(ShownPageExpression).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "The relationship view could not read the page as it stands");

            // A copy that cannot be read is refused rather than replaced by the arrangement the document
            // was built with: a save the reader asked for must never quietly undo what they arranged.
            throw new InvalidOperationException("The page could not be read, so nothing was saved.", ex);
        }

        var payload = JsonSerializer.Deserialize<string>(answer);
        if (string.IsNullOrEmpty(payload))
        {
            throw new InvalidOperationException("The page answered with nothing, so nothing was saved.");
        }

        using var read = JsonDocument.Parse(payload);
        if (!read.RootElement.TryGetProperty("moved", out var moved)
            || !read.RootElement.TryGetProperty("changed", out var changed)
            || !read.RootElement.TryGetProperty("page", out var page))
        {
            throw new InvalidOperationException("The page answered with a shape this copy cannot read, so nothing was saved.");
        }

        // A moved card or a cluster the reader switched off since the document was written: either one is
        // work the built document does not state, so the page on screen is the copy (D7).
        if (moved.GetInt32() == 0 && changed.ValueKind != JsonValueKind.True) return null;

        var html = page.GetString();
        return string.IsNullOrEmpty(html)
            ? throw new InvalidOperationException("The page could not be written out, so nothing was saved.")
            : PageDoctype + html;
    }

    /// <summary>
    /// Reads the one message a document may post: the clusters the reader switched off, which the script
    /// sends as a JSON string holding <c>{"off":[index,…]}</c>. A payload that is not exactly that
    /// is refused whole, so a document can state a selection but never choose what is read (D5).
    /// </summary>
    /// <param name="json">The message as the runtime states it.</param>
    /// <param name="offChips">The chips the reader switched off, by chip index.</param>
    /// <returns>Whether the message was a cluster selection.</returns>
    internal static bool TryReadOffChips(string? json, out IReadOnlySet<int> offChips)
    {
        offChips = EmptyChips;

        if (string.IsNullOrWhiteSpace(json) || json.Length > MaxMessageLength) return false;

        try
        {
            using var message = JsonDocument.Parse(json);
            var payload = message.RootElement;

            // The script posts a string, and the runtime states that string as a JSON string.
            if (payload.ValueKind != JsonValueKind.String)
            {
                return TryReadSelection(payload, out offChips);
            }

            using var selection = JsonDocument.Parse(payload.GetString() ?? string.Empty);
            return TryReadSelection(selection.RootElement, out offChips);
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static bool TryReadSelection(JsonElement payload, out IReadOnlySet<int> offChips)
    {
        offChips = EmptyChips;

        if (payload.ValueKind != JsonValueKind.Object
            || !payload.TryGetProperty("off", out var off)
            || off.ValueKind != JsonValueKind.Array
            || off.GetArrayLength() > MaxOffChips)
        {
            return false;
        }

        var chips = new HashSet<int>();
        foreach (var entry in off.EnumerateArray())
        {
            if (entry.ValueKind != JsonValueKind.Number || !entry.TryGetInt32(out var index) || index < 0)
            {
                return false;
            }

            chips.Add(index);
        }

        offChips = chips;
        return true;
    }

    private void OnReReadClick(object sender, System.Windows.RoutedEventArgs e) => _ = ReReadAsync();

    /// <summary>
    /// Arranges the held origin again for the clusters the screen states are off, so the blank room a hide
    /// leaves is closed by the reader and never by a click he did not make (D2). It is the reshape the
    /// return click already runs, asked for on purpose this time.
    /// </summary>
    private void OnReArrangeClick(object sender, System.Windows.RoutedEventArgs e) => _ = ReshapeAsync();

    /// <summary>
    /// Reads the origin again and draws the result where the picture on screen stands: the same read, the
    /// same words, one new document, and no card moved but a table that arrived (refactor 23, D3).
    /// </summary>
    private async Task ReReadAsync()
    {
        if (_reRead is null || AwaitingResult) return;

        // The read reaches the origin again — a live server or a folder on disk — which is a wait the reader
        // cannot see the end of, so the line says what is running before it starts and keeps saying it until
        // the document that carries the answer is on screen (D5). Arming it is also what takes the bar's
        // offers back for the length of the wait (E9).
        _waitingLine = "Reading the origin again\u2026";
        Status.Text = _waitingLine;
        UpdateToolbar();

        try
        {
            var camera = await ReadCameraAsync().ConfigureAwait(true);
            var stated = await ReadPlacementAsync().ConfigureAwait(true);

            // The cards the page stated join the ones the window keeps, and the selection the reader is
            // looking at travels with them: a re-read re-reads the origin and not the reader, so the
            // clusters he switched off stay off and the picture keeps the place it stood (D1, D3).
            var standing = _placement.WithStated(stated ?? GraphPlacement.Empty);

            // One document, asked for once. The re-read leaves every card where his picture holds it, so
            // there is no second arrangement to run and no arrangement's word to print beside it (D3, D6).
            var document = await _reRead(standing, CancellationToken.None).ConfigureAwait(true);

            await SetDocumentAsync(document, _reRead, _reshape, camera, standing, CancellationToken.None).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "The relationship view could not be re-read");

            // The previous document stays on screen, and the toolbar says why it did not change — the wait is
            // over, so its sentence retires with it (D5).
            _waitingLine = null;
            Status.Text = $"Re-read failed: {ex.Message}";
        }
        finally
        {
            // A finished wait returns the bar to what the document on screen answers: still dark while the new
            // picture is on its way, both offers back when the read itself failed (E9).
            UpdateToolbar();
        }
    }

    private void OnOpenInBrowserClick(object sender, System.Windows.RoutedEventArgs e) =>
        _ = RunAsync(document => _openInBrowser(document, CancellationToken.None));

    private void OnSaveClick(object sender, System.Windows.RoutedEventArgs e) =>
        _ = RunAsync(document => _saveAs(document, CancellationToken.None));

    /// <summary>Runs one toolbar action against the document on screen, and says so when it fails.</summary>
    private async Task RunAsync(Func<RelationshipDocument, Task> action)
    {
        if (_document is null) return;

        try
        {
            await action(_document).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "A relationship view action failed");
            Status.Text = ex.Message;
        }
    }

    /// <summary>The origin as the title states it: a live database by its address, a catalog by its folder.</summary>
    private static string Describe(GraphViewOrigin origin) =>
        origin.Kind == EGraphOriginKind.LiveDatabase
            ? $"live \u00b7 {origin.Location}"
            : $"catalog \u00b7 {origin.Label}";
}
