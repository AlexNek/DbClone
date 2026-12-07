namespace DbClone.UI.Services.GraphLayout;

/// <summary>
/// A straight-line, crossing-free drawing of a planar component by Tutte's barycentric method: the rim of the
/// completed embedding is fixed on a regular polygon and every other table and face centre stands at the mean
/// of its neighbours, which a conjugate-gradient solve finds; the face centres are dropped afterwards. The solve runs a fixed number of steps at most and stops
/// on a fixed tolerance, so the coordinates are the same on every machine and under every culture.
/// </summary>
internal static class GraphPlanarDrawing
{
    private const int MaximumSteps = 20_000;

    /// <summary>
    /// The squared residual the solve stops at, relative to the squared right-hand side. Inner tables of a
    /// nested component stand very close together, so the solve runs to the limit of double precision
    /// rather than to a drawing tolerance: an error the size of their spacing turns a triangle over.
    /// </summary>
    private const double Tolerance = 1e-30;

    /// <summary>Draws a component.</summary>
    /// <param name="graph">The component's graph.</param>
    /// <param name="widths">The card width of every local node.</param>
    /// <returns>The position of every local node, or null when the component is not planar or no drawing was found.</returns>
    public static GraphPoint[]? Draw(GraphPlanarGraph graph, IReadOnlyList<double> widths)
    {
        ArgumentNullException.ThrowIfNull(graph);
        ArgumentNullException.ThrowIfNull(widths);

        var points = Unchecked(graph, widths);

        return points is not null && GraphPlanarCrossings.Count(graph.Adjacency, points) == 0 ? points : null;
    }

    /// <summary>The barycentric positions before the crossing check; the check is the caller's.</summary>
    /// <param name="graph">The component's graph.</param>
    /// <param name="widths">The card width of every local node.</param>
    /// <returns>The position of every local node, or null when the component is not planar.</returns>
    internal static GraphPoint[]? Unchecked(GraphPlanarGraph graph, IReadOnlyList<double> widths)
    {
        var rotation = GraphPlanarity.Embed(graph);
        if (rotation is null)
        {
            return null;
        }

        var n = graph.Count;
        var (core, peeled) = GraphPlanarLeaves.Peel(graph.Adjacency);
        var radius = Math.Max(300, widths.Sum() / (2 * Math.PI));
        var length = widths.Average() + GraphPlacementConstants.CardGap;
        var points = new GraphPoint[n];
        var placed = (bool[])core.Clone();

        var coreNodes = Enumerable.Range(0, n).Where(node => core[node]).ToArray();
        if (coreNodes.Length >= 3)
        {
            var local = new int[n];
            for (var at = 0; at < coreNodes.Length; at++)
            {
                local[coreNodes[at]] = at;
            }

            var coreGraph = new GraphPlanarGraph(
                coreNodes,
                coreNodes.Select(node => graph.Adjacency[node].Where(next => core[next]).Select(next => local[next]).ToArray()).ToArray());
            var coreRotation = coreNodes.Select(node => rotation[node].Where(next => core[next]).Select(next => local[next]).ToArray()).ToArray();
            var triangulated = GraphPlanarTriangulation.Triangulate(coreGraph, coreRotation);
            if (triangulated is null)
            {
                return null;
            }

            var solved = Solve(triangulated, triangulated.Neighbours.Length, radius);
            for (var at = 0; at < coreNodes.Length; at++)
            {
                points[coreNodes[at]] = solved[at];
            }
        }

        // The sense the embedding runs in the drawing is the one that sets the hanging trees back without a
        // crossing; the first sense is tried first, so the same graph always gets the same drawing.
        GraphPoint[]? first = null;
        foreach (var turn in new[] { 1, -1 })
        {
            var attempt = (GraphPoint[])points.Clone();
            GraphPlanarLeaves.Insert(graph.Adjacency, rotation, peeled, attempt, (bool[])placed.Clone(), length, turn);
            if (GraphPlanarCrossings.Count(graph.Adjacency, attempt) == 0)
            {
                return attempt;
            }

            first ??= attempt;
        }

        return first;
    }

    private static GraphPoint[] Solve(GraphPlanarTriangulated graph, int count, double radius)
    {
        var points = new GraphPoint[count];
        var pinned = new bool[count];
        for (var at = 0; at < graph.Rim.Length; at++)
        {
            var angle = (-Math.PI / 2) + (2 * Math.PI * at / graph.Rim.Length);
            points[graph.Rim[at]] = new GraphPoint(radius * Math.Cos(angle), radius * Math.Sin(angle));
            pinned[graph.Rim[at]] = true;
        }

        var free = Enumerable.Range(0, count).Where(node => !pinned[node]).ToArray();
        if (free.Length == 0)
        {
            return points;
        }

        var slot = new int[count];
        Array.Fill(slot, -1);
        for (var at = 0; at < free.Length; at++)
        {
            slot[free[at]] = at;
        }

        var bx = new double[free.Length];
        var by = new double[free.Length];
        for (var at = 0; at < free.Length; at++)
        {
            foreach (var next in graph.Neighbours[free[at]].Where(next => pinned[next]))
            {
                bx[at] += points[next].X;
                by[at] += points[next].Y;
            }
        }

        var x = ConjugateGradient(graph, free, slot, bx);
        var y = ConjugateGradient(graph, free, slot, by);
        for (var at = 0; at < free.Length; at++)
        {
            points[free[at]] = new GraphPoint(x[at], y[at]);
        }

        return points;
    }

    /// <summary>Solves the Dirichlet Laplacian system of the free tables.</summary>
    private static double[] ConjugateGradient(GraphPlanarTriangulated graph, int[] free, int[] slot, double[] b)
    {
        var n = free.Length;
        var x = new double[n];
        var r = (double[])b.Clone();
        var p = (double[])r.Clone();
        var rr = Dot(r, r);
        var stop = Tolerance * Math.Max(1, Dot(b, b));
        var product = new double[n];

        for (var step = 0; step < MaximumSteps && rr > stop; step++)
        {
            for (var at = 0; at < n; at++)
            {
                var sum = graph.Neighbours[free[at]].Length * p[at];
                foreach (var next in graph.Neighbours[free[at]])
                {
                    if (slot[next] >= 0)
                    {
                        sum -= p[slot[next]];
                    }
                }

                product[at] = sum;
            }

            var alpha = rr / Dot(p, product);
            for (var at = 0; at < n; at++)
            {
                x[at] += alpha * p[at];
                r[at] -= alpha * product[at];
            }

            var next2 = Dot(r, r);
            var beta = next2 / rr;
            rr = next2;
            for (var at = 0; at < n; at++)
            {
                p[at] = r[at] + (beta * p[at]);
            }
        }

        return x;
    }

    private static double Dot(double[] a, double[] b)
    {
        var sum = 0.0;
        for (var at = 0; at < a.Length; at++)
        {
            sum += a[at] * b[at];
        }

        return sum;
    }
}
