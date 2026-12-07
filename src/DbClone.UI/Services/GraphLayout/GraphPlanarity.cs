namespace DbClone.UI.Services.GraphLayout;

/// <summary>Tells whether a component can be drawn with no two relations meeting, and in which cyclic order.</summary>
internal static class GraphPlanarity
{
    /// <summary>Tests one component.</summary>
    /// <param name="graph">The component's simple undirected graph.</param>
    /// <returns>The clockwise neighbour order of every local node, or null when the graph is not planar.</returns>
    public static int[][]? Embed(GraphPlanarGraph graph)
    {
        ArgumentNullException.ThrowIfNull(graph);

        return GraphLeftRightTest.Run(graph.Adjacency);
    }

    /// <summary>Counts the faces of a rotation system by tracing every half-edge once.</summary>
    /// <param name="rotation">The clockwise neighbour order of every node.</param>
    /// <returns>Every face as the cyclic walk of its nodes.</returns>
    public static IReadOnlyList<int[]> Faces(int[][] rotation)
    {
        ArgumentNullException.ThrowIfNull(rotation);

        // Counter-clockwise of a neighbour is the one before it in the clockwise order.
        var at = new Dictionary<long, int>();
        for (var node = 0; node < rotation.Length; node++)
        {
            for (var index = 0; index < rotation[node].Length; index++)
            {
                at[((long)node << 32) | (uint)rotation[node][index]] = index;
            }
        }

        var seen = new HashSet<long>();
        var faces = new List<int[]>();
        for (var start = 0; start < rotation.Length; start++)
        {
            foreach (var first in rotation[start])
            {
                var key = ((long)start << 32) | (uint)first;
                if (seen.Contains(key))
                {
                    continue;
                }

                var walk = new List<int>();
                int v = start, w = first;
                while (seen.Add(((long)v << 32) | (uint)w))
                {
                    walk.Add(v);
                    var ring = rotation[w];
                    var back = at[((long)w << 32) | (uint)v];
                    var next = ring[(back - 1 + ring.Length) % ring.Length];
                    (v, w) = (w, next);
                }

                faces.Add([.. walk]);
            }
        }

        return faces;
    }
}
