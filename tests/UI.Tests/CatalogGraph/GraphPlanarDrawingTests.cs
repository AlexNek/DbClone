using System.Globalization;
using DbClone.UI.Services.GraphLayout;
using FluentAssertions;

namespace UI.Tests.CatalogGraph;

/// <summary>Locks the barycentric drawing of a planar component (refactor 21, D4).</summary>
public sealed class GraphPlanarDrawingTests
{
    public static TheoryData<string> Shapes => new()
    {
        "tree", "cycle", "wheel", "grid", "triangulated-grid", "path-40", "grid-30", "k4", "k23", "hub-with-leaves", "two-triangles-on-a-cut-vertex",
    };

    [Theory]
    [MemberData(nameof(Shapes))]
    public void A_planar_shape_is_drawn_with_no_two_lines_meeting(string shape)
    {
        var graph = GraphPlanarityTests.Shape(shape);

        var points = GraphPlanarDrawing.Draw(graph, Widths(graph));

        points.Should().NotBeNull(shape);
        GraphPlanarCrossings.Count(graph.Adjacency, points!).Should().Be(0, shape);
        points!.Should().OnlyContain(point => double.IsFinite(point.X) && double.IsFinite(point.Y));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void A_random_planar_subgraph_of_a_triangulated_grid_is_drawn_with_no_two_lines_meeting(int seed)
    {
        var random = new Random(seed);
        var full = GraphPlanarityTests.Grid(9, 7, true);
        var edges = new List<(int A, int B)>();
        for (var node = 0; node < full.Count; node++)
        {
            edges.AddRange(full.Adjacency[node].Where(next => next > node && random.NextDouble() < 0.6).Select(next => (node, next)));
        }

        var graph = GraphPlanarityTests.Edges(full.Count, edges);
        var parts = Components(graph);
        foreach (var part in parts.Where(part => part.Count >= GraphPlanarInput.MinimumTables))
        {
            var sub = Sub(graph, part);
            var points = GraphPlanarDrawing.Draw(sub, Widths(sub));

            points.Should().NotBeNull($"seed {seed}, component of {part.Count}");
            GraphPlanarCrossings.Count(sub.Adjacency, points!).Should().Be(0);
        }
    }

    [Theory]
    [MemberData(nameof(Shapes))]
    public void The_same_graph_gives_the_same_coordinates_twice_and_under_another_culture(string shape)
    {
        var graph = GraphPlanarityTests.Shape(shape);
        var first = GraphPlanarDrawing.Draw(graph, Widths(graph));
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("tr-TR");
            GraphPlanarDrawing.Draw(graph, Widths(graph)).Should().Equal(first);
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    private static double[] Widths(GraphPlanarGraph graph) => Enumerable.Repeat(150.0, graph.Count).ToArray();

    private static List<List<int>> Components(GraphPlanarGraph graph)
    {
        var seen = new bool[graph.Count];
        var parts = new List<List<int>>();
        for (var root = 0; root < graph.Count; root++)
        {
            if (seen[root])
            {
                continue;
            }

            var part = new List<int>();
            var pending = new Stack<int>([root]);
            seen[root] = true;
            while (pending.Count > 0)
            {
                var node = pending.Pop();
                part.Add(node);
                foreach (var next in graph.Adjacency[node].Where(next => !seen[next]))
                {
                    seen[next] = true;
                    pending.Push(next);
                }
            }

            part.Sort();
            parts.Add(part);
        }

        return parts;
    }

    private static GraphPlanarGraph Sub(GraphPlanarGraph graph, List<int> part)
    {
        var local = part.Select((node, at) => (node, at)).ToDictionary(pair => pair.node, pair => pair.at);

        return new GraphPlanarGraph(part, part.Select(node => graph.Adjacency[node].Select(next => local[next]).OrderBy(next => next).ToArray()).ToArray());
    }
}
