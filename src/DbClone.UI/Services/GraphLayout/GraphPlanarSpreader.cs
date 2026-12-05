namespace DbClone.UI.Services.GraphLayout;

/// <summary>
/// Brings a crossing-free drawing to card size without ever letting two lines cross (a PrEd-style pass,
/// Bertault 2000). Phase one scales the drawing so its median relation has a card-sized length and spreads it:
/// relations pull, cards push apart, a card is pushed off a line it nears, and the part of a force that drives a
/// card into a line is taken away. Phase two scales the result by the least factor that clears every card of
/// every other card by <see cref="GraphPlacementConstants.CardGap"/> and of every line it does not join by the
/// validator's clearance — scaling changes no crossing — and contracts it with those rules held as hard ones.
/// In both phases a step is kept only when it breaks no hard rule; a card whose step does is offered a quarter
/// of it a few times and then a quarter of its slack, which by itself can break none. Iteration counts and
/// cooling are fixed, and a phase stops early only when no card moved more than a tolerance.
/// </summary>
internal static class GraphPlanarSpreader
{
    /// <summary>How many iterations the spreading phase makes at most.</summary>
    public const int MaximumIterations = 400;

    /// <summary>How many iterations the contraction phase makes at most.</summary>
    public const int MaximumContractionIterations = 300;

    private const double Tolerance = 0.2;
    private const double LastStep = 2;
    private const double Margin = 6;

    /// <summary>How many times one iteration quarters the step of a card that breaks a rule before holding it still.</summary>
    private const int MaximumMoveAttempts = 5;

    /// <summary>The smallest share of its step a card is still offered.</summary>
    private const double MinimumFactor = 1.0 / 256;

    /// <summary>The most lines the free step is checked for; a larger component takes the guarded step alone.</summary>
    private const int MaximumCheckedEdges = 400;

    /// <summary>Spreads a drawing.</summary>
    /// <param name="graph">The component's graph.</param>
    /// <param name="start">The crossing-free positions, one per local node; they are not changed.</param>
    /// <param name="widths">The card width of every local node.</param>
    /// <param name="afterIteration">Called with the positions after every iteration; used by tests, never by the engine.</param>
    /// <returns>The spread card centres.</returns>
    public static GraphPoint[] Spread(
        GraphPlanarGraph graph,
        IReadOnlyList<GraphPoint> start,
        IReadOnlyList<double> widths,
        Action<GraphPoint[]>? afterIteration = null)
    {
        ArgumentNullException.ThrowIfNull(graph);
        ArgumentNullException.ThrowIfNull(start);
        ArgumentNullException.ThrowIfNull(widths);

        var n = graph.Count;
        var edges = new List<(int A, int B)>();
        for (var node = 0; node < n; node++)
        {
            edges.AddRange(graph.Adjacency[node].Where(next => next > node).Select(next => (node, next)));
        }

        var state = new GraphPlanarSpreadRules(edges, widths.Select(width => width / 2).ToArray());
        var scale = state.Scale(start);
        var x = start.Select(point => point.X * scale).ToArray();
        var y = start.Select(point => point.Y * scale).ToArray();
        state.Settle(x, y);
        var checkable = edges.Count <= MaximumCheckedEdges;

        // Phase one spreads under the hard rule alone: the forces open the crowded drawing toward card size.
        Run(state, x, y, MaximumIterations, checkable, afterIteration);

        // Phase two: the least uniform scale that clears every card of every other card and every line it does
        // not join, then a contraction that keeps those rules as hard ones, so the picture is drawn back
        // together without a card returning onto a line.
        var clearing = state.ClearingScale(x, y);
        x = GraphPlanarSpreadRules.Scaled(x, clearing);
        y = GraphPlanarSpreadRules.Scaled(y, clearing);
        afterIteration?.Invoke(Positions(x, y));
        state.Strict = state.Crowding(x, y) == 0;
        if (state.Strict)
        {
            Run(state, x, y, MaximumContractionIterations, checkable, afterIteration);
        }

        return Positions(x, y);
    }

    private static void Run(GraphPlanarSpreadRules state, double[] x, double[] y, int iterations, bool checkable, Action<GraphPoint[]>? afterIteration)
    {
        var n = x.Length;
        var fx = new double[n];
        var fy = new double[n];
        var slack = new double[n];

        for (var iteration = 0; iteration < iterations; iteration++)
        {
            Array.Clear(fx);
            Array.Clear(fy);
            state.Slack(x, y, slack);
            state.Forces(x, y, fx, fy);

            var diameter = Math.Max(x.Max() - x.Min(), y.Max() - y.Min());
            var cooling = 1 - ((double)iteration / iterations);
            var step = Math.Max(LastStep, 0.05 * diameter * cooling);
            var moved = Move(state, x, y, fx, fy, slack, step, checkable);

            afterIteration?.Invoke(Positions(x, y));
            if (moved < Tolerance)
            {
                break;
            }
        }
    }

    private static GraphPoint[] Positions(double[] x, double[] y) =>
        x.Select((value, node) => new GraphPoint(value, y[node])).ToArray();

    /// <summary>
    /// Moves every card one step: the cooled step length, checked against every rule, with the step of a card
    /// that breaks one cut down until it does not or the card stands still. A component with more lines than
    /// can be checked takes the guarded step instead, a quarter of each card's slack.
    /// </summary>
    /// <returns>The longest move made.</returns>
    private static double Move(GraphPlanarSpreadRules rules, double[] x, double[] y, double[] fx, double[] fy, double[] slack, double step, bool tryFree)
    {
        var n = x.Length;
        var dx = new double[n];
        var dy = new double[n];
        for (var node = 0; node < n; node++)
        {
            var length = Math.Sqrt((fx[node] * fx[node]) + (fy[node] * fy[node]));
            var limit = tryFree ? step : Math.Max(0, Math.Min(step, slack[node] / 4));
            var scale = length > limit && length > 0 ? limit / length : 1;
            dx[node] = fx[node] * scale;
            dy[node] = fy[node] * scale;
        }

        // A component too large to check takes the guarded step alone, which keeps every rule by itself.
        if (!tryFree)
        {
            return Apply(x, y, dx, dy, Enumerable.Repeat(1.0, n).ToArray());
        }

        // Every card that breaks the hard rule with its step is given a quarter of it and the step is checked
        // again; a card whose step has been quartered a few times takes the guarded step, a quarter of its slack.
        // Cards on the guarded step keep the hard rule among themselves, so once every offender is on it the
        // check passes, and it does within as many rounds as there are cards.
        var factor = Enumerable.Repeat(1.0, n).ToArray();
        var guarded = new bool[n];
        var nx = new double[n];
        var ny = new double[n];
        for (var round = 0; round <= MaximumMoveAttempts + n; round++)
        {
            for (var node = 0; node < n; node++)
            {
                nx[node] = x[node] + (dx[node] * factor[node]);
                ny[node] = y[node] + (dy[node] * factor[node]);
            }

            var offenders = rules.Offenders(nx, ny).Where(node => !guarded[node]).ToArray();
            if (offenders.Length == 0)
            {
                break;
            }

            foreach (var node in offenders)
            {
                if (round < MaximumMoveAttempts && factor[node] > MinimumFactor)
                {
                    factor[node] /= 4;
                    continue;
                }

                guarded[node] = true;
                var length = Math.Sqrt((dx[node] * dx[node]) + (dy[node] * dy[node]));
                var limit = Math.Max(0, slack[node] / 4);
                factor[node] = length > limit && length > 0 ? limit / length : 1;
            }
        }

        return Apply(x, y, dx, dy, factor);
    }

    private static double Apply(double[] x, double[] y, double[] dx, double[] dy, double[] factor)
    {
        var moved = 0.0;
        for (var node = 0; node < x.Length; node++)
        {
            x[node] += dx[node] * factor[node];
            y[node] += dy[node] * factor[node];
            moved = Math.Max(moved, Math.Sqrt((dx[node] * dx[node]) + (dy[node] * dy[node])) * factor[node]);
        }

        return moved;
    }
}
