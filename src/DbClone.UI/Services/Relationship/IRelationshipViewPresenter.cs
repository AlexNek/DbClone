namespace DbClone.UI.Services.Relationship;

/// <summary>
/// How a built document becomes something a person can look at. One implementation hosts it in the app,
/// another hands it to the system's browser; the handler never learns which one it has.
/// </summary>
internal interface IRelationshipViewPresenter
{
    /// <summary>
    /// States what the request is doing before its graph exists, or why it could not be had, so a
    /// relationship view is visible from the moment it is asked for instead of after the read.
    /// </summary>
    /// <param name="notice">The origin, the sentence and the reason or the promise beside it.</param>
    /// <param name="ct">The caller's cancellation token.</param>
    /// <returns>
    /// Whether the notice reached the reader inside the app. A presenter with no window of its own
    /// answers <see langword="false"/>, and the workflow says the request was heard with the waiting
    /// pointer until the document can be handed over.
    /// </returns>
    Task<bool> ShowNoticeAsync(RelationshipNotice notice, CancellationToken ct);

    /// <summary>Shows one document, with a way to build it again on request.</summary>
    /// <param name="document">The document to show.</param>
    /// <param name="reRead">
    /// Re-reads the origin and rebuilds the document where the reader's cards stand, or
    /// <see langword="null"/> when the presenter has no re-read affordance or none is available.
    /// </param>
    /// <param name="redraw">
    /// Draws the document again around the clusters the screen states are off, with the place every card it
    /// holds is painted at, or <see langword="null"/> when the presenter cannot ask for one. A presenter that
    /// offers no control over the document ignores it. It answers with the whole result, because a picture
    /// that came back degraded or rough has to be said beside the document it replaced (refactor 22, D6;
    /// refactor 23, D1).
    /// </param>
    /// <param name="ct">The caller's cancellation token.</param>
    Task PresentAsync(
        RelationshipDocument document,
        Func<GraphPlacement, CancellationToken, Task<RelationshipDocument>>? reRead,
        Func<GraphPlacement, RelationshipDocumentResult>? redraw,
        CancellationToken ct);
}
