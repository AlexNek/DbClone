using System.Globalization;
using DbClone.Application.Relationship;
using DbClone.UI.Models.CatalogGraph;
using DbClone.UI.Services.GraphAnalysis;
using DbClone.UI.Services.GraphLayout;

namespace UI.Tests.CatalogGraph;

/// <summary>Stable fake catalogs shared by current and reconstructed pre-refactor characterization.</summary>
internal static class GraphQualityFixtures
{
    public static readonly string[] Names =
        ["unobstructed", "lightly-obstructed", "dense", "chain", "hub", "components", "cycle", "scale"];

    /// <summary>
    /// The shape of a catalog a person actually keeps: 79 tables, 96 relations, one table with 27 ends,
    /// eight self-references and seventeen tables with no relation at all. It is kept out of <see cref="Names"/>
    /// because it is not one of the measured fixtures; it is the shape a report was made against.
    /// </summary>
    public const string Catalog = "catalog";

    /// <summary>
    /// Two settlements of five tables joined among themselves and two tables that reach into both: the smallest
    /// shape that has both the clusters a ring must keep apart and the cross-relations that make routing hard.
    /// It is the quick gate of <see cref="GraphLayoutIntegrationTests"/> and not a measured fixture.
    /// </summary>
    public const string Plaza = "plaza";

    /// <summary>
    /// Two catalog-scale settlements of thirty-nine tables each, joined to one another by three relations, with
    /// one table no relation reaches: neither settlement is a hub, so the arrangement this shape calls for is
    /// two groups held apart. The counts are pinned by <c>GraphQualityFixturesTests</c>.
    /// </summary>
    public const string Clusters = "clusters";

    /// <summary>
    /// A catalog-scale ring of seventy-eight tables joined around it, one chord across it, and one table no
    /// relation reaches: the arrangement this shape calls for is the ring. The counts are pinned by
    /// <c>GraphQualityFixturesTests</c>.
    /// </summary>
    public const string Ring = "ring";

    /// <summary>
    /// The shape of the catalog the reader arranges by hand: 55 tables across two schemas, 76 relations, one
    /// self-reference, one table carrying 30 relation ends and 8 tables no relation reaches. It is kept out of
    /// <see cref="Names"/> because it is not one of the measured fixtures; it is the shape refactor 24's
    /// predictions are scored on, and it is built by <see cref="WideFanView"/> rather than by the name-switched
    /// builders, which state one schema for every table.
    /// </summary>
    public const string WideFan = "wide-fan";

    /// <summary>The schema the wide-fan shape puts its one unreached table in.</summary>
    public const string WideFanSchemaA = "test_schema_a";

    /// <summary>The schema the wide-fan shape puts the other 54 tables in.</summary>
    public const string WideFanSchemaB = "test_schema_b";

    /// <summary>The node the wide-fan shape's hub is: 29 relations point at it from 29 distinct tables.</summary>
    public const int WideFanHub = 50;

    /// <summary>The wide-fan shape's graph, analyzed.</summary>
    /// <returns>The 55-table, 76-relation model the reader's picture was drawn from.</returns>
    public static CatalogGraphModel WideFanModel() => new CatalogGraphAnalyzer().Analyze(WideFanView());

    /// <summary>
    /// The wide-fan shape as the reader hands it over: two schemas, the hub at <see cref="WideFanHub"/>, the
    /// relations in the order the saved page states them.
    /// </summary>
    /// <returns>The view the document pipeline starts from.</returns>
    public static RelationshipGraphView WideFanView()
    {
        var fixture = CatalogGraphFixture.Create();
        for (var node = 0; node < WideFanCount; node++)
        {
            fixture.Table(WideFanSchema(node), TableName(node), 0);
        }

        var edges = WideFanRelations;
        for (var edge = 0; edge < edges.Length; edge++)
        {
            var (child, parent) = edges[edge];
            fixture.Edge(WideFanId(child), WideFanId(parent), "test_fk" + edge.ToString("D4", CultureInfo.InvariantCulture), ["test_parent_id"]);
        }

        return fixture.Build();
    }

    /// <summary>The wide-fan shape's layout facts, sized exactly as the engine sizes them.</summary>
    /// <returns>The graph facts the selector works on.</returns>
    public static GraphLayoutProfile WideFanProfile() => Sized(WideFanModel());

    /// <summary>The table reference of the wide-fan shape's node, in its own two-schema split.</summary>
    /// <param name="node">The node's index in the shape's own order.</param>
    /// <returns>The catalog reference the placement is keyed on.</returns>
    public static string WideFanId(int node) => CatalogGraphFixture.TableId(WideFanSchema(node), TableName(node));

    /// <summary>Which of the two schemas holds the wide-fan shape's node: one table in the first, the rest in the second.</summary>
    /// <param name="node">The node's index in the shape's own order.</param>
    /// <returns>The schema name the table is declared under.</returns>
    public static string WideFanSchema(int node) => node == 0 ? WideFanSchemaA : WideFanSchemaB;

    /// <summary>How many tables the wide-fan shape states.</summary>
    public const int WideFanCount = 55;

    /// <summary>
    /// The wide-fan shape's relations as (child, parent) node indexes, transcribed in the order the saved page
    /// states them: 76 of them, one self-reference, and 29 pointing at <see cref="WideFanHub"/> from 29 distinct
    /// tables. Two of them join the same pair of tables, which is why the identity a route is kept by is a queue
    /// and not a dictionary.
    /// </summary>
    public static readonly (int Child, int Parent)[] WideFanRelations =
    [
        (3, 50), (4, 50), (5, 50), (5, 53), (6, 50), (7, 50), (8, 50), (13, 3), (13, 18), (14, 6),
        (14, 18), (15, 50), (16, 15), (16, 18), (17, 18), (17, 26), (18, 10), (18, 50), (19, 50), (20, 21),
        (20, 22), (21, 50), (23, 21), (23, 22), (24, 50), (25, 26), (25, 26), (26, 26), (26, 50), (27, 18),
        (28, 22), (29, 4), (29, 8), (29, 50), (30, 50), (31, 18), (31, 19), (31, 32), (31, 50), (32, 36),
        (32, 50), (33, 15), (33, 18), (33, 36), (33, 50), (34, 35), (34, 36), (35, 50), (36, 50), (37, 36),
        (37, 50), (38, 53), (39, 15), (39, 18), (39, 50), (39, 54), (41, 50), (41, 53), (43, 15), (43, 36),
        (43, 44), (43, 50), (45, 18), (45, 43), (45, 50), (46, 22), (46, 50), (47, 50), (48, 50), (49, 50),
        (49, 53), (50, 4), (52, 42), (52, 53), (54, 36), (54, 50),
    ];

    public static CatalogGraphModel Model(string name) => new CatalogGraphAnalyzer().Analyze(View(name));

    /// <summary>The graph a named fixture states, as the reader hands it over, before it is analyzed.</summary>
    /// <param name="name">The fixture's name.</param>
    /// <returns>The view the document pipeline starts from.</returns>
    public static RelationshipGraphView View(string name)
    {
        var fixture = CatalogGraphFixture.Create();
        for (var node = 0; node < Count(name); node++)
        {
            fixture.Table("test_schema", TableName(node), 0);
        }

        var edges = Edges(name);
        for (var edge = 0; edge < edges.Length; edge++)
        {
            var (child, parent) = edges[edge];
            fixture.Edge(Id(child), Id(parent), "test_fk" + edge.ToString("D4", CultureInfo.InvariantCulture), ["test_parent_id"]);
        }

        return fixture.Build();
    }

    /// <summary>
    /// The layout facts of a named fixture, sized exactly as the engine sizes them: the text sets a
    /// card's width and the arrow ends that meet it set a floor under that.
    /// </summary>
    /// <param name="name">The fixture's name.</param>
    /// <returns>The graph facts the selector works on.</returns>
    public static GraphLayoutProfile Profile(string name) => Sized(Model(name));

    /// <summary>
    /// The layout facts of an analyzed catalog, sized exactly as the engine sizes them. A test that wants one
    /// arrangement rather than the contest's answer asks for its facts with this.
    /// </summary>
    /// <param name="model">The analyzed graph.</param>
    /// <returns>The graph facts the seeds work on.</returns>
    public static GraphLayoutProfile Profile(CatalogGraphModel model) => Sized(model);

    /// <summary>
    /// The layout facts of an arbitrary shape, sized exactly as the engine sizes them, built from a bare list
    /// of relations instead of a named fixture. This is what lets a test ask about a catalog nobody wrote down.
    /// </summary>
    /// <param name="count">How many tables the shape has.</param>
    /// <param name="edges">The relations as (child, parent) pairs.</param>
    /// <returns>The graph facts the selector works on.</returns>
    public static GraphLayoutProfile Profile(int count, IReadOnlyList<(int Child, int Parent)> edges)
    {
        var fixture = CatalogGraphFixture.Create();
        for (var node = 0; node < count; node++)
        {
            fixture.Table("test_schema", TableName(node), 0);
        }

        for (var edge = 0; edge < edges.Count; edge++)
        {
            var (child, parent) = edges[edge];
            fixture.Edge(Id(child), Id(parent), "test_fk" + edge.ToString("D4", CultureInfo.InvariantCulture), ["test_parent_id"]);
        }

        return Sized(new CatalogGraphAnalyzer().Analyze(fixture.Build()));
    }

    private static GraphLayoutProfile Sized(CatalogGraphModel model)
    {
        var ends = new int[model.Nodes.Count];
        foreach (var edge in model.Edges)
        {
            ends[edge.ChildIndex]++;
            ends[edge.ParentIndex]++;
        }

        var words = GraphOriginWords.For(model.Origin.Kind);
        var widths = model.Nodes
            .Select((node, index) => Math.Max(GraphCard.WidthOf(node, words), GraphPortAssigner.MinimumWidth(ends[index], GraphCard.Height)))
            .ToArray();

        return GraphLayoutProfile.From(model, widths);
    }

    private static string TableName(int node) => "test_table" + node.ToString("D4", CultureInfo.InvariantCulture);

    private static string Id(int node) => CatalogGraphFixture.TableId("test_schema", TableName(node));

    private static int Count(string name) => name switch
    {
        "unobstructed" => 2,
        "lightly-obstructed" => 7,
        "dense" => 6,
        "chain" => 12,
        "hub" => 15,
        "components" => 9,
        "cycle" => 8,
        "catalog" => 79,
        "plaza" => 12,
        "clusters" => 79,
        "ring" => 79,
        "scale" => 1000,
        _ => throw new ArgumentOutOfRangeException(nameof(name)),
    };

    private static (int Child, int Parent)[] Edges(string name) => name switch
    {
        "unobstructed" => [(1, 0)],
        "lightly-obstructed" => [.. Enumerable.Range(1, 6).Select(node => (node, 0)), (6, 1)],
        "dense" => [.. Enumerable.Range(0, 6).Select(node => (node, (node + 1) % 6)), (0, 3), (1, 4), (2, 5)],
        "chain" => Enumerable.Range(1, 11).Select(node => (node, node - 1)).ToArray(),
        "hub" => Enumerable.Range(1, 14).Select(node => (node, 0)).ToArray(),
        "components" => [(1, 0), (2, 0), (4, 3), (5, 3), (7, 6), (8, 6), (8, 7)],
        "cycle" => [(0, 1), (1, 2), (2, 3), (3, 0), (4, 0), (5, 4), (6, 5), (7, 7), (7, 6), (2, 6)],
        "catalog" =>
        [
            (3, 24), (5, 21), (6, 7), (7, 24), (8, 7), (8, 24), (9, 8), (10, 12), (10, 24), (13, 12),
            (13, 24), (14, 24), (15, 21), (16, 23), (17, 2), (17, 23), (19, 23), (20, 23), (20, 24), (21, 12),
            (21, 24), (22, 23), (25, 24), (26, 24), (27, 24), (27, 27), (27, 51), (28, 24), (28, 24), (28, 45),
            (29, 24), (29, 45), (30, 28), (30, 58), (30, 51), (31, 28), (31, 32), (31, 32), (32, 32), (32, 28),
            (33, 28), (34, 34), (34, 28), (35, 29), (38, 24), (38, 45), (38, 24), (39, 40), (39, 45), (40, 40),
            (40, 45), (41, 45), (42, 42), (42, 45), (43, 44), (43, 45), (43, 29), (44, 44), (44, 45), (45, 24),
            (46, 51), (46, 24), (47, 24), (47, 37), (47, 51), (47, 51), (50, 24), (50, 51), (51, 24), (51, 36),
            (51, 24), (51, 51), (51, 45), (51, 48), (51, 49), (53, 29), (53, 53), (53, 29), (53, 29), (54, 29),
            (54, 29), (55, 29), (56, 24), (56, 29), (57, 51), (57, 24), (58, 51), (59, 24), (59, 52), (59, 24),
            (60, 24), (75, 71), (76, 71), (77, 71), (77, 76), (78, 73),
        ],
        "scale" => Enumerable.Range(1, 999).Select(node => (node, node - 1)).ToArray(),
        "plaza" =>
        [
            .. Enumerable.Range(0, 2).SelectMany(cluster => Enumerable.Range(0, 4).Select(node => ((cluster * 5) + node + 1, (cluster * 5) + node))),
            .. Enumerable.Range(0, 2).Select(cluster => ((cluster * 5) + 4, cluster * 5)),
            .. Enumerable.Range(0, 2).SelectMany(hub => Enumerable.Range(0, 2).Select(target => (10 + hub, (target * 5) + hub))),
            .. Enumerable.Range(0, 2).Select(hub => (10 + hub, 10 + ((hub + 1) % 2))),
        ],
        "clusters" =>
        [
            .. Enumerable.Range(1, 29).Select(node => (node, 0)),
            .. Enumerable.Range(31, 8).Select(node => (node, node - 1)),
            (30, 0),
            .. Enumerable.Range(40, 29).Select(node => (node, 39)),
            .. Enumerable.Range(70, 8).Select(node => (node, node - 1)),
            (69, 39),
            (39, 0),
            (10, 39),
            (20, 40),
        ],
        "ring" =>
        [
            .. Enumerable.Range(1, 77).Select(node => (node, node - 1)),
            (0, 77),
            (0, 39),
        ],
        _ => throw new ArgumentOutOfRangeException(nameof(name)),
    };
}
