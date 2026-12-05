namespace UI.Tests.CatalogGraph;

/// <summary>
/// A placement a reader chose by hand for the <c>wide-fan</c> shape, transcribed from a saved page he carried and
/// re-keyed onto the fixture's own node order, index for index: the page keys its places on the real catalog
/// references its script emits (<c>cardOf.get(index).id</c>, <c>CatalogGraphScript.cs</c> L791-792), which mean
/// nothing to a fixture of fictional names, so the pairing is by position and the hub stays the node its 29
/// relations point at (<see cref="GraphQualityFixtures.WideFanHub"/>). Which page it was is recorded once, in
/// <c>refactors/overview.md</c> row 24, and not repeated here: no rule, bound or step of the engine reads this
/// table, and none of it is derived from any catalog the product has ever opened.
/// </summary>
/// <remarks>
/// <para>
/// This is an <strong>input to a unit test</strong> and not a measured layout value: no engine figure, bound or
/// prediction is read out of it. What it makes available is the one thing a generated page cannot state — a
/// placement a person chose — so the reader draft can be exercised on a shape whose quality is already known
/// (27 drawn crossing pairs against the engine's 268, refactor 24's §1.1).
/// </para>
/// <para>
/// 48 of the 55 cards carry a <c>transform</c> on the saved page — the hand-carried ones — and the other 7 stand
/// where the picture had painted them; the page states both kinds in one list, so all 55 are transcribed here.
/// A page generated for a reader who moved nothing carries no <c>transform</c> at all, which is why the host can
/// count hands from the markup (refactor 24 D2).
/// </para>
/// </remarks>
internal static class WideFanHandPlaces
{
    /// <summary>How many of the transcribed cards the reader carried by hand.</summary>
    public const int CarriedCount = 48;

    /// <summary>
    /// The places in the fixture's own node order, as (node index, x, y) top-left corners. Declared before
    /// <see cref="Places"/>, which is built from it: a static initializer runs in textual order, and reading a
    /// table that has not been assigned yet is a null, not a slow path.
    /// </summary>
    public static readonly (int Node, double X, double Y)[] StatedPlaces =
    [
        (0, 120, 120), (1, 421, 120), (2, 715, 120), (3, 1368.7, 2417.6), (4, 1533.2, 3061.6),
        (5, 260.5, 3022.4), (6, 475.9, 2300.7), (7, 1196.4, 3075.1), (8, 1294.7, 3203.5),
        (9, 1596.1, 3743.2), (10, 1234.7, 1662.2), (11, 1887, 3741.9), (12, 1880.6, 3648.9),
        (13, 1358.7, 2251.2), (14, 577.3, 2067.5), (15, 2087.6, 837.4), (16, 1774.9, 1343.2),
        (17, 1252.8, 2155), (18, 1436.4, 2037.7), (19, 2060.6, 2501.1), (20, 3183.6, 3457.4),
        (21, 2624.5, 3240.2), (22, 2973.2, 3727.1), (23, 2767.4, 3468), (24, 2108.7, 2948),
        (25, 731.7, 2216.8), (26, 1013.3, 2274.4), (27, 1111.3, 1930.3), (28, 2822.5, 4022.1),
        (29, 1806.9, 3255), (30, 2385.2, 2953.3), (31, 2036.6, 2197.2), (32, 2664.4, 1881.1),
        (33, 2303.9, 1074.9), (34, 3351.5, 2235.5), (35, 2914.7, 2784.4), (36, 3348, 1554.2),
        (37, 2452.9, 1442.9), (38, 303.5, 3400.5), (39, 1685.1, 563.9), (40, 3569.4, 3027.9),
        (41, 794.6, 3161.2), (42, 989.7, 3520.5), (43, 2225, 2690.5), (44, 2576.2, 2698.1),
        (45, 1762.3, 2467.8), (46, 2231.2, 3345.7), (47, 2681.4, 2946.7), (48, 2993.2, 2927.1),
        (49, 584.8, 3083.1), (50, 1499.7, 2760.8), (51, 3499, 2902.2), (52, 897.6, 3343.4),
        (53, 558.1, 3290.4), (54, 2402.9, 240),
    ];

    /// <summary>Every card's place as the page states it, keyed by the fixture's table reference.</summary>
    public static IReadOnlyDictionary<string, (double X, double Y)> Places { get; } = Stated();

    private static IReadOnlyDictionary<string, (double X, double Y)> Stated()
    {
        var places = new Dictionary<string, (double X, double Y)>(StringComparer.Ordinal);
        foreach (var (node, x, y) in StatedPlaces)
        {
            places[GraphQualityFixtures.WideFanId(node)] = (x, y);
        }

        return places;
    }
}
