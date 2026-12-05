namespace DbClone.UI.Services.GraphLayout;

/// <summary>
/// Which picture owns the place of a card that was already standing when a new document is built
/// (refactor 23, D1). A card that is not standing anywhere takes its place from the arrangement.
/// </summary>
internal enum EStandingPlaces
{
    /// <summary>
    /// The arrangement owns every place it filled: the shown cards are compacted into the hole a hidden
    /// cluster left, and a standing place is used only for a card the arrangement never placed — the one
    /// the reader cannot see. This is what <b>Re-arrange</b> answers with.
    /// </summary>
    Arrangement,

    /// <summary>
    /// The picture on screen owns the place of every card it holds: nothing moves but a table that
    /// arrived, and an arrived table is the only one given a place by the arrangement. This is what a
    /// re-read answers with.
    /// </summary>
    Picture,
}
