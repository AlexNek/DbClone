using System.Text.Json;

namespace DbClone.UI.Services.Relationship;

/// <summary>
/// The reader's own work on a picture: where every card it holds is painted, how many of them a hand
/// carried, and which clusters the page states are off. A hand move lives in the live document alone, so it
/// is the viewer that keeps it across a document that is legitimately new — a re-read or a re-arrangement
/// (refactor 22, D3, D4). A chip is display state the page answers on its own, so the selection travels with
/// the cards and asks the viewer for no document (refactor 23, D1).
/// </summary>
/// <remarks>
/// A card is named by the catalog's own reference for its table and by the place it was <em>painted</em>
/// at — the rectangle the layout drew, plus the distance the hand moved it — never by a row number, a
/// name, or the raw offset, because a drawing is free to move the rectangle underneath it (D3, E2). That
/// reference is the identity the next document is built with: the arrangement is joined to it through the
/// model's own lookup, so the place the reader last saw a card at is emitted as the new picture's own
/// rectangle instead of being replayed over a page that has finished loading (refactor 23, D1, D2).
/// </remarks>
/// <param name="Cards">The placed cards, by table reference.</param>
/// <param name="ScreenChips">The clusters the page itself states are switched off.</param>
/// <param name="Moved">
/// How many of those places a hand carried, as the page states it. The count rides with the places because
/// the page answers with one entry per card whether he touched any of them or not, and only the cards he
/// carried are his own work rather than the arrangement's drawing handed back to it (refactor 24, D2).
/// </param>
internal sealed record GraphPlacement(
    IReadOnlyDictionary<string, (double X, double Y)> Cards,
    IReadOnlySet<int> ScreenChips,
    int Moved = 0)
{
    /// <summary>The selection that switches nothing off.</summary>
    private static readonly IReadOnlySet<int> NoChips = new HashSet<int>();

    /// <summary>How long the page's answer may be: one entry per card of a document, and none is read past it.</summary>
    private const int MaxStatementLength = 4 * 1024 * 1024;

    /// <summary>No card placed by a hand and nothing switched off, which is how every view starts.</summary>
    internal static GraphPlacement Empty { get; } =
        new(new Dictionary<string, (double X, double Y)>(), NoChips);

    /// <summary>
    /// Reads the page's own answer, which its script states as <c>{"cards":[["table:public.orders",120.5,64],…]}</c>.
    /// A statement of any other shape is refused whole rather than guessed at, and a page with nothing
    /// placed answers with an empty list, which is a placement and not a failure. The answer states places
    /// and no count: how many of them a hand carried is asked of the page beside this read, and only on the
    /// re-arrangement path (refactor 24, D2, review E7), so what comes back here has carried nothing.
    /// </summary>
    /// <param name="json">The value the document's script answered with.</param>
    /// <param name="placement">The cards the page states.</param>
    /// <returns>Whether the page stated a placement.</returns>
    internal static bool TryRead(string? json, out GraphPlacement placement)
    {
        placement = Empty;

        if (string.IsNullOrWhiteSpace(json) || json.Length > MaxStatementLength)
        {
            return false;
        }

        try
        {
            using var statement = JsonDocument.Parse(json);
            if (statement.RootElement.ValueKind != JsonValueKind.Object
                || !statement.RootElement.TryGetProperty("cards", out var cards)
                || cards.ValueKind != JsonValueKind.Array)
            {
                return false;
            }

            var read = new Dictionary<string, (double X, double Y)>();
            foreach (var entry in cards.EnumerateArray())
            {
                if (!TryReadEntry(entry, out var id, out var place))
                {
                    return false;
                }

                read[id] = place;
            }

            placement = new GraphPlacement(read, NoChips);
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    /// <summary>
    /// Reads the one entry the page states for a carried card: the catalog's own reference for the table and
    /// the place the card was painted at. An entry of any other shape refuses the whole statement rather than
    /// being skipped, which is what keeps a half-read placement from being applied (D3, E2).
    /// </summary>
    /// <param name="entry">One element of the page's <c>cards</c> list.</param>
    /// <param name="id">The table reference the entry names.</param>
    /// <param name="place">The painted place it states.</param>
    /// <returns>Whether the entry states a card.</returns>
    private static bool TryReadEntry(JsonElement entry, out string id, out (double X, double Y) place)
    {
        id = string.Empty;
        place = default;

        if (entry.ValueKind != JsonValueKind.Array || entry.GetArrayLength() != 3)
        {
            return false;
        }

        var stated = entry[0].GetString();
        if (string.IsNullOrEmpty(stated)
            || entry[1].ValueKind != JsonValueKind.Number
            || entry[2].ValueKind != JsonValueKind.Number)
        {
            return false;
        }

        var x = entry[1].GetDouble();
        var y = entry[2].GetDouble();
        if (!double.IsFinite(x) || !double.IsFinite(y))
        {
            return false;
        }

        id = stated;
        place = (x, y);

        return true;
    }

    /// <summary>
    /// The entries as they stand once a page has answered with its own. What the page states wins, because
    /// that is where the reader left the card; an entry the page holds no card for waits on, because a
    /// cluster the document was drawn without is not a table the catalog lost — it comes back with the
    /// cluster (D4, D5). The count is no part of that merge: what a hand carried is read off the page that
    /// answered, and the caller states it on the placement it keeps from then on (refactor 24, D2).
    /// </summary>
    /// <param name="stated">The cards a page just stated about itself.</param>
    /// <returns>The placement the viewer keeps from now on.</returns>
    internal GraphPlacement WithStated(GraphPlacement stated)
    {
        ArgumentNullException.ThrowIfNull(stated);

        if (stated.Cards.Count == 0)
        {
            return this;
        }

        var merged = new Dictionary<string, (double X, double Y)>(Cards);
        foreach (var (id, place) in stated.Cards)
        {
            merged[id] = place;
        }

        return this with { Cards = merged };
    }
}
