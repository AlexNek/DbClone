namespace DbClone.UI.Services.GraphLayout;

/// <summary>
/// The trees that hang off a planar component. They are peeled before the barycentric drawing — a table one
/// relation reaches changes no face, and drawn by Tutte's method a hanging tree only nests faces inside faces
/// until its tables crowd into one point — and set back afterwards, each beside its parent in the angle the
/// embedding gives it, closer to the parent than any line or table the parent does not join, so setting it
/// back can never make a crossing.
/// </summary>
internal static class GraphPlanarLeaves
{
    /// <summary>Peels the hanging trees.</summary>
    /// <param name="adjacency">Each node's distinct neighbours.</param>
    /// <returns>Whether each node stays in the core, and the peeled nodes with their parents in the order they were peeled.</returns>
    public static (bool[] Core, List<(int Node, int Parent)> Peeled) Peel(int[][] adjacency)
    {
        ArgumentNullException.ThrowIfNull(adjacency);

        var n = adjacency.Length;
        var core = Enumerable.Repeat(true, n).ToArray();
        var degree = adjacency.Select(list => list.Length).ToArray();
        var ready = new SortedSet<int>(Enumerable.Range(0, n).Where(node => degree[node] == 1));
        var peeled = new List<(int, int)>();
        var left = n;

        // A tree is peeled down to its last table, which then stands alone as the root of the drawing.
        while (ready.Count > 0 && left > 1)
        {
            var node = ready.Min;
            ready.Remove(node);
            var parent = adjacency[node].First(next => core[next]);
            core[node] = false;
            left--;
            peeled.Add((node, parent));
            if (--degree[parent] == 1)
            {
                ready.Add(parent);
            }
        }

        return (core, peeled);
    }

    /// <summary>Sets the peeled tables back, last peeled first.</summary>
    /// <param name="adjacency">Each node's distinct neighbours.</param>
    /// <param name="rotation">The clockwise neighbour order of every node.</param>
    /// <param name="peeled">The peeled tables with their parents, in peeling order.</param>
    /// <param name="points">The positions; the core's are set, the peeled ones are filled in.</param>
    /// <param name="placed">Whether each node has a position; updated.</param>
    /// <param name="length">The length a hanging relation is drawn at when nothing stands near its parent.</param>
    /// <param name="turn">The sense the rotation runs in the drawing: +1 or -1.</param>
    public static void Insert(
        int[][] adjacency,
        int[][] rotation,
        List<(int Node, int Parent)> peeled,
        GraphPoint[] points,
        bool[] placed,
        double length,
        int turn)
    {
        ArgumentNullException.ThrowIfNull(peeled);

        for (var at = peeled.Count - 1; at >= 0; at--)
        {
            var (node, parent) = peeled[at];
            var direction = Direction(rotation[parent], node, parent, points, placed, turn);
            var reach = Math.Min(length, 0.45 * Room(adjacency, parent, points, placed));
            points[node] = new GraphPoint(
                points[parent].X + (reach * Math.Cos(direction)),
                points[parent].Y + (reach * Math.Sin(direction)));
            placed[node] = true;
        }
    }

    /// <summary>The bisector of the angle between the placed neighbours either side of a node in its parent's rotation.</summary>
    private static double Direction(int[] ring, int node, int parent, GraphPoint[] points, bool[] placed, int turn)
    {
        var index = Array.IndexOf(ring, node);
        var before = -1;
        var after = -1;
        for (var step = 1; step < ring.Length; step++)
        {
            var candidate = ring[(index - step + ring.Length) % ring.Length];
            if (placed[candidate])
            {
                before = candidate;
                break;
            }
        }

        for (var step = 1; step < ring.Length; step++)
        {
            var candidate = ring[(index + step) % ring.Length];
            if (placed[candidate])
            {
                after = candidate;
                break;
            }
        }

        if (before < 0)
        {
            return 0;
        }

        var from = Angle(points[parent], points[before]);
        if (before == after)
        {
            return from + Math.PI;
        }

        var to = Angle(points[parent], points[after]);
        var span = turn * (to - from);
        span -= 2 * Math.PI * Math.Floor(span / (2 * Math.PI));

        return from + (turn * span / 2);
    }

    private static double Angle(GraphPoint from, GraphPoint to) => Math.Atan2(to.Y - from.Y, to.X - from.X);

    /// <summary>How far a node stands from the nearest placed table and line it does not join.</summary>
    private static double Room(int[][] adjacency, int parent, GraphPoint[] points, bool[] placed)
    {
        var room = double.MaxValue;
        var p = points[parent];
        for (var a = 0; a < adjacency.Length; a++)
        {
            if (!placed[a] || a == parent)
            {
                continue;
            }

            // A table the parent already joins stands at the end of a line in another angle, so only its other
            // lines bound the new one; counting its point as well would shorten every leaf of a fan in turn.
            if (!adjacency[parent].Contains(a))
            {
                room = Math.Min(room, Distance(p, points[a]));
            }
            foreach (var b in adjacency[a])
            {
                if (b > a && placed[b] && b != parent)
                {
                    room = Math.Min(room, Segment(p, points[a], points[b]));
                }
            }
        }

        return room;
    }

    private static double Distance(GraphPoint a, GraphPoint b) => Math.Sqrt(((a.X - b.X) * (a.X - b.X)) + ((a.Y - b.Y) * (a.Y - b.Y)));

    private static double Segment(GraphPoint p, GraphPoint a, GraphPoint b)
    {
        var dx = b.X - a.X;
        var dy = b.Y - a.Y;
        var squared = (dx * dx) + (dy * dy);
        var t = squared <= 0 ? 0 : Math.Clamp((((p.X - a.X) * dx) + ((p.Y - a.Y) * dy)) / squared, 0, 1);

        return Distance(p, new GraphPoint(a.X + (t * dx), a.Y + (t * dy)));
    }
}
