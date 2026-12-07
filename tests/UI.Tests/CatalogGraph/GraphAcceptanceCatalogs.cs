using DbClone.UI.Models.CatalogGraph;
using DbClone.UI.Services.GraphAnalysis;
using DbClone.UI.Services.GraphLayout;

namespace UI.Tests.CatalogGraph;

/// <summary>
/// Structure-only fixtures of the reader's catalogs (refactor 21, plan §6): relation pairs and name lengths with
/// placeholder names, so every card has the width of the stored catalog's card and no real name is written down.
/// </summary>
internal static class GraphAcceptanceCatalogs
{
    /// <summary>A1: the invoice matcher, 28 tables and 28 relations, one of them a self-reference.</summary>
    public static CatalogGraphModel InvoiceMatcher() => Build(
        [21, 20, 30, 25, 19, 25, 8, 8, 13, 12, 9, 13, 18, 8, 7, 12, 15, 12, 22, 12, 16, 15, 8, 18, 15, 17, 14, 9],
        [
            (1, 4), (1, 13), (1, 15), (2, 7), (4, 19), (5, 7), (8, 9), (9, 27), (12, 27), (13, 12), (13, 19), (14, 22),
            (15, 14), (15, 19), (16, 17), (16, 19), (17, 13), (17, 15), (17, 19), (19, 12), (19, 14), (19, 27), (20, 19),
            (23, 22), (24, 24), (25, 19), (26, 7), (26, 27),
        ]);

    /// <summary>Builds the model of a catalog from name lengths and relations.</summary>
    /// <param name="nameLengths">The length of every table name, in table order.</param>
    /// <param name="edges">The relations as child and parent table numbers.</param>
    /// <returns>The analyzed graph.</returns>
    public static CatalogGraphModel Build(int[] nameLengths, (int Child, int Parent)[] edges)
    {
        var fixture = CatalogGraphFixture.Create().WithoutData();
        var ids = new string[nameLengths.Length];
        for (var node = 0; node < nameLengths.Length; node++)
        {
            var name = $"t{node:00}_".PadRight(nameLengths[node], 'x');
            ids[node] = CatalogGraphFixture.TableId("test_schema", name);
            fixture.Table("test_schema", name);
        }

        for (var edge = 0; edge < edges.Length; edge++)
        {
            fixture.Edge(ids[edges[edge].Child], ids[edges[edge].Parent], $"test_fk{edge:00}", ["test_parent_id"]);
        }

        return new CatalogGraphAnalyzer().Analyze(fixture.Build());
    }

    /// <summary>The layout facts of a model, sized as the engine sizes them.</summary>
    /// <param name="model">The analyzed graph.</param>
    /// <returns>The profile.</returns>
    public static GraphLayoutProfile Profile(CatalogGraphModel model) => GraphQualityFixtures.Profile(model);
}
