using DbClone.UI.Services.GraphLayout;

namespace DbClone.UI.Services.Relationship;

/// <summary>
/// Every word an arrangement says about the picture it returned: what it could not fully prove, and whose hand
/// the cards stand in. The log that records the run and the line beside the picture read the same phrases, so
/// the two cannot describe one picture two ways, and an editor changes the claim in the one place it lives
/// (refactor 22, D6; refactor 24, D4).
/// </summary>
internal static class RelationshipArrangementWords
{
    /// <summary>The claim of a picture the watchdog stopped before the search could refine it.</summary>
    internal const string RanOut = "the arrangement ran out of time before it was refined";

    /// <summary>The claim of a picture that holds every table and relation at the cheapest cost it reached.</summary>
    internal const string BestComplete = "the picture is the best complete arrangement found";

    /// <summary>The claim of a picture drawn by the layout alone, never proved by the search.</summary>
    internal const string PlainArrangement = "the picture is the plain arrangement";

    /// <summary>The claim a stroke may lie across another stroke.</summary>
    internal const string MayCross = "some relations may cross one another";

    /// <summary>The claim that the reader's own picture was the arrangement's best candidate everywhere.</summary>
    internal const string CardsWherePlaced = "the cards stand where you placed them";

    /// <summary>
    /// The claim that the reader's own picture was kept for part of the page and another arrangement won the
    /// rest — which is what a multi-group page looks like while its headline still reads <c>assembled</c>.
    /// </summary>
    /// <param name="kept">How many groups of cards stand where he put them.</param>
    /// <param name="total">How many groups the picture has.</param>
    /// <returns>The claim.</returns>
    internal static string SomeCardsWherePlaced(int kept, int total) =>
        $"{kept} of the {total} groups of cards stand where you placed them";

    /// <summary>How the status line leads what it says after the reader asked for the cards to be moved.</summary>
    internal const string ReArrangedLead = "Re-arranged";

    /// <summary>
    /// What the search admits about the picture it returned, or <see langword="null"/> when it has nothing to
    /// admit and the reader is left the picture without a caveat.
    /// </summary>
    /// <param name="degraded">Whether the watchdog stopped the search before it refined the picture.</param>
    /// <param name="rough">Whether the picture is the plain arrangement rather than a proved one.</param>
    /// <returns>The sentence, led by nothing — the caller states which of its actions produced it.</returns>
    internal static string? Sentence(bool degraded, bool rough) => (degraded, rough) switch
    {
        (true, true) => $"{BestComplete}, and {MayCross}.",
        (true, false) => $"{BestComplete}.",
        (false, true) => $"{PlainArrangement}; {MayCross}.",
        _ => null,
    };

    /// <summary>
    /// What the reader's own hand accounts for in the picture in front of him, or <see langword="null"/> when it
    /// accounts for nothing. A re-arrangement that changed nothing because his placement was already the best
    /// candidate has to read differently from one that did nothing at all, and the arrangement's own name cannot
    /// say it: a page of several groups is named <c>assembled</c> whoever won the parts it joins (refactor 24, D4).
    /// </summary>
    /// <param name="facts">What the arrangement decided, when the search measured it.</param>
    /// <returns>The claim, or <see langword="null"/> when there is none.</returns>
    internal static string? Kept(GraphLayoutFacts? facts) => facts switch
    {
        { ReaderComponents: 0 } => null,
        { ReaderComponents: var kept, Components: var total } when kept == total => CardsWherePlaced,
        { ReaderComponents: var kept, Components: var total } => SomeCardsWherePlaced(kept, total),
        _ => null,
    };

    /// <summary>The line the log states for a picture the search ran out of time to refine.</summary>
    /// <param name="operation">The operation the log names the work by.</param>
    /// <returns>The warning sentence.</returns>
    internal static string DegradedLog(string operation) => $"{operation}: {RanOut}; {BestComplete}.";

    /// <summary>The line the log states for a picture drawn plain rather than proved.</summary>
    /// <param name="operation">The operation the log names the work by.</param>
    /// <returns>The warning sentence.</returns>
    internal static string PlainLog(string operation) => $"{operation}: {PlainArrangement}; {MayCross}.";
}
