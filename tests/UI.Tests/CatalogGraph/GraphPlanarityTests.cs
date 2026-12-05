using DbClone.UI.Services.GraphLayout;
using FluentAssertions;

namespace UI.Tests.CatalogGraph;

/// <summary>Locks the left-right planarity test and its embedding (refactor 21, D2 and D3).</summary>
public sealed class GraphPlanarityTests
{
    public static TheoryData<string> PlanarShapes => new()
    {
        "tree", "cycle", "wheel", "grid", "triangulated-grid", "path-40", "grid-30", "k4", "k23", "hub-with-leaves", "two-triangles-on-a-cut-vertex",
    };

    [Fact]
    public void K5_is_not_planar() => Embed(Edges(5, Complete(5))).Should().BeNull();

    [Fact]
    public void K33_is_not_planar() =>
        Embed(Edges(6, [(0, 3), (0, 4), (0, 5), (1, 3), (1, 4), (1, 5), (2, 3), (2, 4), (2, 5)])).Should().BeNull();

    [Fact]
    public void A_subdivided_K5_is_not_planar()
    {
        var edges = Complete(5).Where(edge => edge != (0, 1)).Append((0, 5)).Append((5, 1)).ToArray();
        Embed(Edges(6, edges)).Should().BeNull();
    }

    [Theory]
    [MemberData(nameof(PlanarShapes))]
    public void A_planar_shape_has_an_embedding_that_satisfies_euler_formula(string shape)
    {
        var graph = Shape(shape);
        var rotation = Embed(graph);

        rotation.Should().NotBeNull(shape);
        var edges = graph.EdgeCount;
        var faces = GraphPlanarity.Faces(rotation!).Count;
        (graph.Count - edges + faces).Should().Be(2, shape);
        for (var node = 0; node < graph.Count; node++)
        {
            rotation![node].OrderBy(next => next).Should().Equal(graph.Adjacency[node], shape);
        }
    }

    [Theory]
    [MemberData(nameof(PlanarShapes))]
    public void The_same_input_gives_the_same_rotation_twice(string shape)
    {
        var graph = Shape(shape);

        Embed(graph).Should().BeEquivalentTo(Embed(graph), options => options.WithStrictOrdering());
    }

    [Fact]
    public void A_planar_graph_with_a_non_planar_neighbour_in_it_is_still_rejected_as_a_whole()
    {
        var edges = Complete(5).Concat([(4, 5), (5, 6), (6, 7)]).ToArray();
        Embed(Edges(8, edges)).Should().BeNull();
    }

    [Fact]
    public void The_input_drops_self_references_and_collapses_parallel_relations()
    {
        var profile = GraphQualityFixtures.Profile(5, [(1, 0), (0, 1), (2, 2), (2, 1), (3, 2), (4, 3)]);

        var graph = GraphPlanarInput.From(profile, 0);

        graph.Should().NotBeNull();
        graph!.EdgeCount.Should().Be(4);
    }

    [Fact]
    public void The_input_skips_components_under_four_tables_and_rejects_the_euler_bound()
    {
        GraphPlanarInput.From(GraphQualityFixtures.Profile(3, [(1, 0), (2, 1)]), 0).Should().BeNull();
        GraphPlanarInput.From(GraphQualityFixtures.Profile(5, Complete(5)), 0).Should().BeNull();
    }

    internal static int[][]? Embed(GraphPlanarGraph graph) => GraphPlanarity.Embed(graph);

    internal static GraphPlanarGraph Edges(int count, IEnumerable<(int A, int B)> edges)
    {
        var sets = Enumerable.Range(0, count).Select(_ => new SortedSet<int>()).ToArray();
        foreach (var (a, b) in edges)
        {
            sets[a].Add(b);
            sets[b].Add(a);
        }

        return new GraphPlanarGraph(Enumerable.Range(0, count).ToArray(), sets.Select(set => set.ToArray()).ToArray());
    }

    internal static (int A, int B)[] Complete(int count) =>
        [.. from a in Enumerable.Range(0, count) from b in Enumerable.Range(a + 1, count - a - 1) select (a, b)];

    internal static GraphPlanarGraph Shape(string name)
    {
        switch (name)
        {
            case "tree":
                return Edges(15, Enumerable.Range(1, 14).Select(node => ((node - 1) / 2, node)));
            case "cycle":
                return Edges(9, Enumerable.Range(0, 9).Select(node => (node, (node + 1) % 9)));
            case "wheel":
                return Edges(10, Enumerable.Range(0, 9).Select(node => (node + 1, ((node + 1) % 9) + 1)).Concat(Enumerable.Range(1, 9).Select(node => (0, node))));
            case "grid":
                return Grid(6, 5, false);
            case "triangulated-grid":
                return Grid(6, 5, true);
            case "path-40":
                return Edges(40, Enumerable.Range(1, 39).Select(node => (node - 1, node)));
            case "grid-30":
                return Grid(30, 30, true);
            case "k4":
                return Edges(4, Complete(4));
            case "k23":
                return Edges(5, [(0, 2), (0, 3), (0, 4), (1, 2), (1, 3), (1, 4)]);
            case "hub-with-leaves":
                return Edges(12, Enumerable.Range(1, 11).Select(node => (0, node)).Append((1, 2)).Append((3, 4)));
            case "two-triangles-on-a-cut-vertex":
                return Edges(5, [(0, 1), (1, 2), (2, 0), (2, 3), (3, 4), (4, 2)]);
            default:
                throw new ArgumentOutOfRangeException(nameof(name));
        }
    }

    internal static GraphPlanarGraph Grid(int columns, int rows, bool diagonals)
    {
        var edges = new List<(int, int)>();
        for (var y = 0; y < rows; y++)
        {
            for (var x = 0; x < columns; x++)
            {
                var at = (y * columns) + x;
                if (x + 1 < columns)
                {
                    edges.Add((at, at + 1));
                }

                if (y + 1 < rows)
                {
                    edges.Add((at, at + columns));
                }

                if (diagonals && x + 1 < columns && y + 1 < rows)
                {
                    edges.Add((at, at + columns + 1));
                }
            }
        }

        return Edges(columns * rows, edges);
    }
}

