namespace DbClone.UI.Services.GraphLayout;

/// <summary>
/// Completes a planar embedding so a barycentric drawing of it cannot degenerate. Every face is first made a
/// simple cycle: where its walk passes a table twice (a cut vertex, or a tree's leaf side), a chord between the
/// two tables beside that corner cuts the repeat off, which also makes the graph biconnected. The outer face,
/// once simple, is the rim and keeps every table that was on it. Every inner face longer than a triangle then
/// receives a temporary centre joined to each of its tables, which triangulates it without the deep fans that
/// ear-cutting builds and that squeeze a barycentric drawing to a point. A chord is never added between tables
/// already joined, so the graph stays simple. Faces are visited in the order they were traced.
/// </summary>
internal static class GraphPlanarTriangulation
{
    /// <summary>Completes an embedding.</summary>
    /// <param name="graph">The component's graph.</param>
    /// <param name="rotation">The clockwise neighbour order of every local node.</param>
    /// <returns>The completed graph and its rim, or null when a face could not be made simple without a repeated edge.</returns>
    public static GraphPlanarTriangulated? Triangulate(GraphPlanarGraph graph, int[][] rotation)
    {
        ArgumentNullException.ThrowIfNull(graph);
        ArgumentNullException.ThrowIfNull(rotation);

        var faces = GraphPlanarity.Faces(rotation);
        var joined = new HashSet<long>();
        for (var node = 0; node < graph.Count; node++)
        {
            foreach (var next in graph.Adjacency[node])
            {
                joined.Add(Key(node, next));
            }
        }

        // The rim is the face with the most tables on it, the lowest table breaking a tie, so the tables at the
        // edge of the picture are the ones on one face and the hubs fall inside it.
        var busiest = graph.Adjacency.Max(list => list.Length);
        var rimFace = Enumerable.Range(0, faces.Count)
            .OrderBy(face => faces[face].Any(node => graph.Adjacency[node].Length == busiest) && faces.Count > 1 ? 1 : 0)
            .ThenByDescending(face => faces[face].Distinct().Count())
            .ThenBy(face => faces[face].Min())
            .ThenBy(face => face)
            .First();

        var chords = new List<(int A, int B)>();
        var rings = new List<int>[faces.Count];
        for (var face = 0; face < faces.Count; face++)
        {
            rings[face] = Simple(faces[face], joined, chords);
            if (rings[face].Count < 3 || rings[face].Distinct().Count() != rings[face].Count)
            {
                return null;
            }
        }

        var total = graph.Count;
        var centres = new List<(int Centre, List<int> Ring)>();
        for (var face = 0; face < faces.Count; face++)
        {
            if (face != rimFace && rings[face].Count > 3)
            {
                centres.Add((total++, rings[face]));
            }
        }

        var sets = Enumerable.Range(0, total).Select(_ => new SortedSet<int>()).ToArray();
        for (var node = 0; node < graph.Count; node++)
        {
            sets[node].UnionWith(graph.Adjacency[node]);
        }

        foreach (var (a, b) in chords)
        {
            sets[a].Add(b);
            sets[b].Add(a);
        }

        foreach (var (centre, ring) in centres)
        {
            foreach (var node in ring)
            {
                sets[centre].Add(node);
                sets[node].Add(centre);
                chords.Add((node, centre));
            }
        }

        return new GraphPlanarTriangulated([.. rings[rimFace]], sets.Select(set => set.ToArray()).ToArray(), chords);
    }

    private static long Key(int a, int b) => a < b ? ((long)a << 32) | (uint)b : ((long)b << 32) | (uint)a;

    /// <summary>Cuts off every repeated corner of a face walk with a chord, sweeping the walk until no corner repeats.</summary>
    private static List<int> Simple(int[] walk, HashSet<long> joined, List<(int A, int B)> chords)
    {
        var ring = new List<int>(walk);
        var count = new Dictionary<int, int>();
        foreach (var node in ring)
        {
            count[node] = count.GetValueOrDefault(node) + 1;
        }

        var repeats = count.Values.Count(value => value > 1);
        var at = 0;
        var idle = 0;
        while (repeats > 0 && ring.Count > 3 && idle <= ring.Count)
        {
            at %= ring.Count;
            var v = ring[at];
            var a = ring[(at + ring.Count - 1) % ring.Count];
            var b = ring[(at + 1) % ring.Count];
            if (count[v] < 2 || a == b || joined.Contains(Key(a, b)))
            {
                at++;
                idle++;
                continue;
            }

            joined.Add(Key(a, b));
            chords.Add((Math.Min(a, b), Math.Max(a, b)));
            ring.RemoveAt(at);
            if (--count[v] == 1)
            {
                repeats--;
            }

            // The corner before the removed one now has a new neighbour, so it is looked at again.
            at = at == 0 ? ring.Count - 1 : at - 1;
            idle = 0;
        }

        return ring;
    }
}
