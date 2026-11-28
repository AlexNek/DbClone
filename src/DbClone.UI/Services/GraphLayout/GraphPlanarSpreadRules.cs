namespace DbClone.UI.Services.GraphLayout;

/// <summary>
/// The rules <see cref="GraphPlanarSpreader"/> keeps and the forces it spreads by. The hard rule is never broken:
/// no two lines cross and no table's centre comes within <see cref="Floor"/> of a line it does not join, so a
/// line can never reach a table. The soft rules — two cards apart by <see cref="GraphPlacementConstants.CardGap"/>,
/// a card's box clear of a line by the validator's clearance — are what the forces push toward, and what the
/// repair finishes when the spread leaves one standing.
/// </summary>
/// <param name="edges">The relations, each once.</param>
/// <param name="halfX">Half the width of every card.</param>
internal sealed class GraphPlanarSpreadRules(List<(int A, int B)> edges, double[] halfX)
{
    private const double HalfY = GraphCard.Height / 2;
    private const double Gap = GraphPlacementConstants.CardGap;
    private const double Margin = 6;

    /// <summary>How far a card's box should stay from a line it does not join.</summary>
    private const double Clearance = GraphGeometryContract.CardCenterlineClearance + Margin;

    /// <summary>
    /// Gets the least distance between a card's centre and a line it does not join; it keeps a line from touching
    /// a table. It is one unit, or half the nearest such distance of the start when the start is closer, so a
    /// crowded start drawing is never frozen by a rule it did not meet in the first place.
    /// </summary>
    public double Floor { get; private set; } = 1;

    /// <summary>
    /// Gets or sets a value indicating whether the soft rules are kept as hard ones: set for the contraction,
    /// which starts from a drawing that meets them all.
    /// </summary>
    public bool Strict { get; set; }

    /// <summary>How near the floor a card must come before the force toward the line is taken away.</summary>
    private const double Zone = Clearance;

    /// <summary>Lowers the floor to half the nearest centre-to-line distance of the start drawing, when that is under one unit.</summary>
    /// <param name="x">The start centres' x.</param>
    /// <param name="y">The start centres' y.</param>
    public void Settle(double[] x, double[] y)
    {
        var nearest = double.MaxValue;
        foreach (var (a, b) in edges)
        {
            for (var node = 0; node < x.Length; node++)
            {
                if (node != a && node != b)
                {
                    nearest = Math.Min(nearest, CentreDistance(x[node], y[node], x[a], y[a], x[b], y[b], out _, out _));
                }
            }
        }

        Floor = Math.Min(1, nearest / 2);
    }

    /// <summary>
    /// The uniform scale that gives the drawing's relations, at their median, the length a relation between two
    /// cards is drawn at. Scaling changes no crossing; the forces then open what is still crowded.
    /// </summary>
    /// <param name="p">The crossing-free card centres.</param>
    /// <returns>The scale.</returns>
    public double Scale(IReadOnlyList<GraphPoint> p)
    {
        ArgumentNullException.ThrowIfNull(p);

        if (edges.Count == 0)
        {
            return 1;
        }

        var ratios = edges
            .Select(edge =>
            {
                var length = Math.Sqrt(Math.Pow(p[edge.A].X - p[edge.B].X, 2) + Math.Pow(p[edge.A].Y - p[edge.B].Y, 2));
                var target = halfX[edge.A] + halfX[edge.B] + (2 * Gap);

                return length <= 0 ? 1e6 : target / length;
            })
            .OrderBy(ratio => ratio)
            .ToArray();

        return Math.Clamp(ratios[ratios.Length / 2], 1e-6, 1e6);
    }

    /// <summary>
    /// The least uniform scale about the drawing's centre after which every soft rule holds: two card boxes apart
    /// by the card gap, and every box clear of every line it does not join by the clearance. Scaling changes no
    /// crossing, so it finishes what the forces could not.
    /// </summary>
    /// <param name="x">The centres' x.</param>
    /// <param name="y">The centres' y.</param>
    /// <returns>The scale, at least 1.</returns>
    public double ClearingScale(double[] x, double[] y)
    {
        var low = 1.0;
        if (Crowding(x, y) == 0)
        {
            return low;
        }

        var high = 2.0;
        for (var attempt = 0; attempt < 20 && Crowding(Scaled(x, high), Scaled(y, high)) > 0; attempt++)
        {
            (low, high) = (high, high * 2);
        }

        // Crowding falls as the scale grows (centres move apart, boxes keep their size), so halving the
        // bracket finds the least clearing scale to a fixed precision.
        for (var step = 0; step < 30; step++)
        {
            var mid = (low + high) / 2;
            if (Crowding(Scaled(x, mid), Scaled(y, mid)) == 0)
            {
                high = mid;
            }
            else
            {
                low = mid;
            }
        }

        return high;
    }

    /// <summary>The coordinates scaled about their mean.</summary>
    /// <param name="values">The coordinates.</param>
    /// <param name="scale">The scale.</param>
    /// <returns>The scaled coordinates.</returns>
    public static double[] Scaled(double[] values, double scale)
    {
        ArgumentNullException.ThrowIfNull(values);

        var mean = values.Average();

        return values.Select(value => mean + ((value - mean) * scale)).ToArray();
    }

    /// <summary>Every card's slack: how far it may move before it could reach a line it does not join.</summary>
    /// <param name="x">The centres' x.</param>
    /// <param name="y">The centres' y.</param>
    /// <param name="slack">Filled with each card's slack.</param>
    public void Slack(double[] x, double[] y, double[] slack)
    {
        Array.Fill(slack, double.MaxValue);
        foreach (var (a, b) in edges)
        {
            for (var node = 0; node < x.Length; node++)
            {
                if (node == a || node == b)
                {
                    continue;
                }

                var left = Strict
                    ? BoxDistance(x, y, node, a, b) - Clearance
                    : CentreDistance(x[node], y[node], x[a], y[a], x[b], y[b], out _, out _) - Floor;
                slack[node] = Math.Min(slack[node], left);
                slack[a] = Math.Min(slack[a], left);
                slack[b] = Math.Min(slack[b], left);
            }
        }

        if (!Strict)
        {
            return;
        }

        for (var i = 0; i < x.Length; i++)
        {
            for (var j = i + 1; j < x.Length; j++)
            {
                var left = Separation(x, y, i, j) - Gap;
                slack[i] = Math.Min(slack[i], left);
                slack[j] = Math.Min(slack[j], left);
            }
        }
    }

    /// <summary>The cards that break the hard rule: a crossing line, or a card centre nearer a line it does not join than the floor.</summary>
    /// <param name="x">The centres' x.</param>
    /// <param name="y">The centres' y.</param>
    /// <returns>The offending cards.</returns>
    public HashSet<int> Offenders(double[] x, double[] y)
    {
        var offenders = new HashSet<int>();
        if (Strict)
        {
            for (var i = 0; i < x.Length; i++)
            {
                for (var j = i + 1; j < x.Length; j++)
                {
                    if (Separation(x, y, i, j) < Gap)
                    {
                        offenders.Add(i);
                        offenders.Add(j);
                    }
                }
            }
        }

        foreach (var (a, b) in edges)
        {
            for (var node = 0; node < x.Length; node++)
            {
                if (node != a && node != b && (Strict
                    ? BoxDistance(x, y, node, a, b) < Clearance
                    : CentreDistance(x[node], y[node], x[a], y[a], x[b], y[b], out _, out _) < Floor))
                {
                    offenders.UnionWith([node, a, b]);
                }
            }
        }

        for (var first = 0; first < edges.Count; first++)
        {
            for (var second = first + 1; second < edges.Count; second++)
            {
                var (a, b) = edges[first];
                var (c, d) = edges[second];
                if (a != c && a != d && b != c && b != d
                    && GraphPlanarCrossings.Cross(new GraphPoint(x[a], y[a]), new GraphPoint(x[b], y[b]), new GraphPoint(x[c], y[c]), new GraphPoint(x[d], y[d])))
                {
                    offenders.UnionWith([a, b, c, d]);
                }
            }
        }

        return offenders;
    }

    /// <summary>Counts the pairs of cards nearer than the card gap and the cards nearer a line than the clearance.</summary>
    /// <param name="x">The centres' x.</param>
    /// <param name="y">The centres' y.</param>
    /// <returns>How many soft rules the spread still breaks.</returns>
    public int Crowding(double[] x, double[] y) => Crowded(x, y).Count();

    /// <summary>Every soft rule the spread still breaks, as a line naming the cards and the distance.</summary>
    /// <param name="x">The centres' x.</param>
    /// <param name="y">The centres' y.</param>
    /// <returns>One line per broken rule.</returns>
    public IEnumerable<string> Crowded(double[] x, double[] y)
    {
        for (var i = 0; i < x.Length; i++)
        {
            for (var j = i + 1; j < x.Length; j++)
            {
                var separation = Separation(x, y, i, j);
                if (separation < Gap)
                {
                    yield return FormattableString.Invariant($"cards {i},{j} apart {separation:0.0}");
                }
            }
        }

        foreach (var (a, b) in edges)
        {
            for (var node = 0; node < x.Length; node++)
            {
                if (node != a && node != b)
                {
                    var distance = BoxDistance(x, y, node, a, b);
                    if (distance < Clearance)
                    {
                        yield return FormattableString.Invariant($"card {node} line {a}-{b} clear {distance:0.0}");
                    }
                }
            }
        }
    }

    /// <summary>The forces: pull along relations, push between cards too near, push off lines too near.</summary>
    /// <param name="x">The centres' x.</param>
    /// <param name="y">The centres' y.</param>
    /// <param name="fx">Accumulates the force's x.</param>
    /// <param name="fy">Accumulates the force's y.</param>
    public void Forces(double[] x, double[] y, double[] fx, double[] fy)
    {
        foreach (var (a, b) in edges)
        {
            var dx = x[b] - x[a];
            var dy = y[b] - y[a];
            var distance = Math.Max(1e-9, Math.Sqrt((dx * dx) + (dy * dy)));
            var ux = dx / distance;
            var uy = dy / distance;
            var target = (Math.Abs(ux) * (halfX[a] + halfX[b])) + (Math.Abs(uy) * 2 * HalfY) + (2 * Gap);
            if (distance > target)
            {
                var pull = 0.1 * (distance - target);
                fx[a] += ux * pull;
                fy[a] += uy * pull;
                fx[b] -= ux * pull;
                fy[b] -= uy * pull;
            }
        }

        for (var i = 0; i < x.Length; i++)
        {
            for (var j = i + 1; j < x.Length; j++)
            {
                var dx = x[i] - x[j];
                var dy = y[i] - y[j];
                var gapX = Math.Abs(dx) - (halfX[i] + halfX[j]);
                var gapY = Math.Abs(dy) - (2 * HalfY);
                var separation = Math.Max(gapX, gapY);

                // A long-range push, fading past two card spacings, opens the crowded middle of a drawing
                // where the box push alone would leave a ring of cards balanced against their relations.
                var distance = Math.Sqrt((dx * dx) + (dy * dy));
                var spacing = halfX[i] + halfX[j] + Gap;
                if (distance < 2 * spacing)
                {
                    var ux = distance > 1e-9 ? dx / distance : 1;
                    var uy = distance > 1e-9 ? dy / distance : 0;
                    var far = 0.35 * spacing * spacing / Math.Max(distance, spacing / 2);
                    fx[i] += ux * far;
                    fy[i] += uy * far;
                    fx[j] -= ux * far;
                    fy[j] -= uy * far;
                }

                if (separation >= 2 * Gap)
                {
                    continue;
                }

                // Two cards that overlap push twice as hard as two that only stand too close.
                var push = ((2 * Gap) - separation) * (separation < 0 ? 1.0 : 0.5);
                if (gapX >= gapY)
                {
                    var sign = dx >= 0 ? 1 : -1;
                    fx[i] += sign * push;
                    fx[j] -= sign * push;
                }
                else
                {
                    var sign = dy >= 0 ? 1 : -1;
                    fy[i] += sign * push;
                    fy[j] -= sign * push;
                }
            }
        }

        foreach (var (a, b) in edges)
        {
            for (var node = 0; node < x.Length; node++)
            {
                if (node == a || node == b)
                {
                    continue;
                }

                var room = BoxDistance(x, y, node, a, b);
                var want = 2 * Clearance;
                if (room >= want)
                {
                    continue;
                }

                // A line through a card is the rule the reader sees broken, so the push is the whole depth the
                // card's box reaches past the clearance, measured from its centre, and twice as strong as a pull.
                var centre = CentreDistance(x[node], y[node], x[a], y[a], x[b], y[b], out var ux, out var uy);
                var depth = (halfX[node] * Math.Abs(ux)) + (HalfY * Math.Abs(uy)) + want - centre;
                var push = Math.Max(want - room, depth) * 2;
                fx[node] += ux * push;
                fy[node] += uy * push;
                fx[a] -= ux * push * 0.25;
                fy[a] -= uy * push * 0.25;
                fx[b] -= ux * push * 0.25;
                fy[b] -= uy * push * 0.25;
            }
        }

        Project(x, y, fx, fy);
    }

    /// <summary>
    /// Takes out of every force the part that drives a card toward a line it nears, or a line toward a card it
    /// nears, so near a line a card slides along it instead of creeping into it — PrEd's zones in their simplest
    /// form. Only pairs within <see cref="Zone"/> of the floor are looked at.
    /// </summary>
    private void Project(double[] x, double[] y, double[] fx, double[] fy)
    {
        foreach (var (a, b) in edges)
        {
            for (var node = 0; node < x.Length; node++)
            {
                if (node == a || node == b)
                {
                    continue;
                }

                var distance = CentreDistance(x[node], y[node], x[a], y[a], x[b], y[b], out var ux, out var uy);
                var near = Strict ? BoxDistance(x, y, node, a, b) < Clearance + Zone : distance < Floor + Zone;
                if (!near)
                {
                    continue;
                }

                Remove(fx, fy, node, ux, uy);
                Remove(fx, fy, a, -ux, -uy);
                Remove(fx, fy, b, -ux, -uy);
            }
        }

        if (!Strict)
        {
            return;
        }

        // Two cards near the gap slide past one another instead of being driven together.
        for (var i = 0; i < x.Length; i++)
        {
            for (var j = i + 1; j < x.Length; j++)
            {
                var gapX = Math.Abs(x[i] - x[j]) - (halfX[i] + halfX[j]);
                var gapY = Math.Abs(y[i] - y[j]) - (2 * HalfY);
                if (Math.Max(gapX, gapY) >= Gap + Zone)
                {
                    continue;
                }

                var (ux, uy) = gapX >= gapY ? (x[i] >= x[j] ? 1.0 : -1.0, 0.0) : (0.0, y[i] >= y[j] ? 1.0 : -1.0);
                Remove(fx, fy, i, ux, uy);
                Remove(fx, fy, j, -ux, -uy);
            }
        }
    }

    /// <summary>Removes the part of a force that points against a direction.</summary>
    private static void Remove(double[] fx, double[] fy, int node, double ux, double uy)
    {
        var along = (fx[node] * ux) + (fy[node] * uy);
        if (along < 0)
        {
            fx[node] -= along * ux;
            fy[node] -= along * uy;
        }
    }


    /// <summary>The empty space between two card boxes, along the axis where it is widest.</summary>
    private double Separation(double[] x, double[] y, int i, int j) =>
        Math.Max(Math.Abs(x[i] - x[j]) - (halfX[i] + halfX[j]), Math.Abs(y[i] - y[j]) - (2 * HalfY));

    /// <summary>The distance between a card's box and a line, zero when the line enters the box.</summary>
    private double BoxDistance(double[] x, double[] y, int node, int a, int b)
    {
        var left = x[node] - halfX[node];
        var right = x[node] + halfX[node];
        var top = y[node] - HalfY;
        var bottom = y[node] + HalfY;
        var (ax, ay, bx, by) = (x[a], y[a], x[b], y[b]);

        if (SegmentMeetsBox(ax, ay, bx, by, left, top, right, bottom))
        {
            return 0;
        }

        var best = Math.Min(PointToBox(ax, ay, left, top, right, bottom), PointToBox(bx, by, left, top, right, bottom));
        foreach (var (cx, cy) in new[] { (left, top), (right, top), (right, bottom), (left, bottom) })
        {
            best = Math.Min(best, CentreDistance(cx, cy, ax, ay, bx, by, out _, out _));
        }

        return best;
    }

    private static double PointToBox(double px, double py, double left, double top, double right, double bottom)
    {
        var dx = Math.Max(Math.Max(left - px, 0), px - right);
        var dy = Math.Max(Math.Max(top - py, 0), py - bottom);

        return Math.Sqrt((dx * dx) + (dy * dy));
    }

    private static bool SegmentMeetsBox(double ax, double ay, double bx, double by, double left, double top, double right, double bottom)
    {
        // Liang-Barsky clipping: the segment meets the box when a part of it survives the four half-planes.
        var t0 = 0.0;
        var t1 = 1.0;
        var dx = bx - ax;
        var dy = by - ay;
        foreach (var (p, q) in new[] { (-dx, ax - left), (dx, right - ax), (-dy, ay - top), (dy, bottom - ay) })
        {
            if (p == 0)
            {
                if (q < 0)
                {
                    return false;
                }

                continue;
            }

            var r = q / p;
            if (p < 0)
            {
                t0 = Math.Max(t0, r);
            }
            else
            {
                t1 = Math.Min(t1, r);
            }

            if (t0 > t1)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>The distance from a point to a segment, and the unit direction from the segment to the point.</summary>
    private static double CentreDistance(double px, double py, double ax, double ay, double bx, double by, out double ux, out double uy)
    {
        var dx = bx - ax;
        var dy = by - ay;
        var squared = (dx * dx) + (dy * dy);
        var t = squared <= 0 ? 0 : Math.Clamp((((px - ax) * dx) + ((py - ay) * dy)) / squared, 0, 1);
        var qx = px - (ax + (t * dx));
        var qy = py - (ay + (t * dy));
        var length = Math.Sqrt((qx * qx) + (qy * qy));
        if (length < 1e-12)
        {
            // On the line: the side the line's own direction names, the same way every run.
            var norm = Math.Max(1e-12, Math.Sqrt(squared));
            (ux, uy) = (-dy / norm, dx / norm);
        }
        else
        {
            (ux, uy) = (qx / length, qy / length);
        }

        return length;
    }
}
