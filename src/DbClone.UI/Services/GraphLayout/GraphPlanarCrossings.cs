namespace DbClone.UI.Services.GraphLayout;

/// <summary>Counts the places where two straight relations of a drawing meet other than at a shared table.</summary>
internal static class GraphPlanarCrossings
{
    /// <summary>Counts the crossings among the straight lines of a drawing.</summary>
    /// <param name="adjacency">Each node's distinct neighbours.</param>
    /// <param name="points">Each node's position.</param>
    /// <returns>How many pairs of lines cross or touch away from a shared end.</returns>
    public static int Count(int[][] adjacency, IReadOnlyList<GraphPoint> points)
    {
        var edges = new List<(int A, int B)>();
        for (var node = 0; node < adjacency.Length; node++)
        {
            edges.AddRange(adjacency[node].Where(next => next > node).Select(next => (node, next)));
        }

        var crossings = 0;
        for (var first = 0; first < edges.Count; first++)
        {
            var (a, b) = edges[first];
            for (var second = first + 1; second < edges.Count; second++)
            {
                var (c, d) = edges[second];
                if (a == c || a == d || b == c || b == d)
                {
                    // Lines sharing an end meet again only when they run on top of one another.
                    if (SharedEndOverlaps(points, a, b, c, d))
                    {
                        crossings++;
                    }

                    continue;
                }

                if (Intersect(points[a], points[b], points[c], points[d]))
                {
                    crossings++;
                }
            }
        }

        return crossings;
    }

    private static bool SharedEndOverlaps(IReadOnlyList<GraphPoint> p, int a, int b, int c, int d)
    {
        var shared = a == c || a == d ? a : b;
        var one = a == shared ? b : a;
        var two = c == shared ? d : c;
        var (ux, uy) = (p[one].X - p[shared].X, p[one].Y - p[shared].Y);
        var (vx, vy) = (p[two].X - p[shared].X, p[two].Y - p[shared].Y);
        var cross = (ux * vy) - (uy * vx);
        var scale = Math.Sqrt(((ux * ux) + (uy * uy)) * ((vx * vx) + (vy * vy)));

        return scale > 0 && Math.Abs(cross) <= 1e-9 * scale && ((ux * vx) + (uy * vy)) > 0;
    }

    /// <summary>Tells whether two segments with no shared end meet or touch.</summary>
    /// <param name="p1">The first segment's start.</param>
    /// <param name="p2">The first segment's end.</param>
    /// <param name="p3">The second segment's start.</param>
    /// <param name="p4">The second segment's end.</param>
    /// <returns>True when they meet.</returns>
    public static bool Cross(GraphPoint p1, GraphPoint p2, GraphPoint p3, GraphPoint p4) => Intersect(p1, p2, p3, p4);

    private static bool Intersect(GraphPoint p1, GraphPoint p2, GraphPoint p3, GraphPoint p4)
    {
        if (Math.Max(p1.X, p2.X) < Math.Min(p3.X, p4.X) || Math.Max(p3.X, p4.X) < Math.Min(p1.X, p2.X)
            || Math.Max(p1.Y, p2.Y) < Math.Min(p3.Y, p4.Y) || Math.Max(p3.Y, p4.Y) < Math.Min(p1.Y, p2.Y))
        {
            return false;
        }

        var d1 = Turn(p3, p4, p1);
        var d2 = Turn(p3, p4, p2);
        var d3 = Turn(p1, p2, p3);
        var d4 = Turn(p1, p2, p4);

        return d1 * d2 <= 0 && d3 * d4 <= 0;
    }

    private static double Turn(GraphPoint a, GraphPoint b, GraphPoint c) =>
        ((b.X - a.X) * (c.Y - a.Y)) - ((b.Y - a.Y) * (c.X - a.X));
}
