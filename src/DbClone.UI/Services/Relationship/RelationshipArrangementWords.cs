namespace DbClone.UI.Services.Relationship;

/// <summary>
/// Every word an arrangement says about a picture it could not fully prove, stated once. The log that records
/// the run and the line beside the picture read the same phrases, so the two cannot describe one picture two
/// ways, and an editor changes the claim in the one place it lives (refactor 22, D6).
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

    /// <summary>The line the log states for a picture the search ran out of time to refine.</summary>
    /// <param name="operation">The operation the log names the work by.</param>
    /// <returns>The warning sentence.</returns>
    internal static string DegradedLog(string operation) => $"{operation}: {RanOut}; {BestComplete}.";

    /// <summary>The line the log states for a picture drawn plain rather than proved.</summary>
    /// <param name="operation">The operation the log names the work by.</param>
    /// <returns>The warning sentence.</returns>
    internal static string PlainLog(string operation) => $"{operation}: {PlainArrangement}; {MayCross}.";
}
