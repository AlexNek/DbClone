namespace DbClone.UI.Services.GraphLayout;

/// <summary>
/// The left-right planarity test in the form Brandes presents (The Left-Right Planarity Test, 2009): a depth-first
/// orientation with lowpoints and nesting depths, the conflict-pair stack of the testing phase, and the embedding
/// phase that turns the sides it settled into a clockwise neighbour order. Every loop follows ascending
/// node numbers, so one graph always yields one embedding. Edges are numbered; an oriented edge keeps its number.
/// </summary>
internal sealed class GraphLeftRightTest
{
    private readonly int[][] _adjacency;
    private readonly int _count;
    private readonly Dictionary<long, int> _edgeOf = [];
    private readonly int[] _from;
    private readonly int[] _to;
    private readonly int[] _height;
    private readonly int[] _lowpoint;
    private readonly int[] _lowpoint2;
    private readonly int[] _nesting;
    private readonly int[] _parentEdge;
    private readonly int[] _reference;
    private readonly int[] _side;
    private readonly int[] _lowpointEdge;
    private readonly GraphLrConflictPair?[] _stackBottom;
    private readonly List<int>[] _out;
    private readonly List<GraphLrConflictPair> _stack = [];
    private readonly int[] _leftReference;
    private readonly int[] _rightReference;
    private readonly int[][] _ordered;
    private GraphPlanarRotation? _rotation;

    private GraphLeftRightTest(int[][] adjacency)
    {
        _adjacency = adjacency;
        _count = adjacency.Length;
        var edges = 0;
        for (var node = 0; node < _count; node++)
        {
            foreach (var next in adjacency[node].Where(next => next > node))
            {
                _edgeOf[Key(node, next)] = edges++;
            }
        }

        _from = Fill(edges, -1);
        _to = Fill(edges, -1);
        _lowpoint = new int[edges];
        _lowpoint2 = new int[edges];
        _nesting = new int[edges];
        _reference = Fill(edges, -1);
        _side = Fill(edges, 1);
        _lowpointEdge = Fill(edges, -1);
        _stackBottom = new GraphLrConflictPair?[edges];
        _height = Fill(_count, -1);
        _parentEdge = Fill(_count, -1);
        _leftReference = Fill(_count, -1);
        _rightReference = Fill(_count, -1);
        _out = Enumerable.Range(0, _count).Select(_ => new List<int>()).ToArray();
        _ordered = new int[_count][];
    }

    /// <summary>Tests a graph and embeds it.</summary>
    /// <param name="adjacency">Each node's distinct neighbours, ascending.</param>
    /// <returns>The clockwise neighbour order of every node, or null when the graph is not planar.</returns>
    public static int[][]? Run(int[][] adjacency)
    {
        ArgumentNullException.ThrowIfNull(adjacency);

        return new GraphLeftRightTest(adjacency).Embed();
    }

    private static long Key(int a, int b) => a < b ? ((long)a << 32) | (uint)b : ((long)b << 32) | (uint)a;

    private static int[] Fill(int length, int value)
    {
        var array = new int[length];
        Array.Fill(array, value);

        return array;
    }

    private int[][]? Embed()
    {
        var edges = _from.Length;
        if (_count >= 3 && edges > (3 * _count) - 6)
        {
            return null;
        }

        var roots = new List<int>();
        foreach (var node in Enumerable.Range(0, _count).OrderByDescending(node => _adjacency[node].Length).ThenBy(node => node))
        {
            if (_height[node] < 0)
            {
                _height[node] = 0;
                roots.Add(node);
                Orient(node);
            }
        }

        for (var node = 0; node < _count; node++)
        {
            _ordered[node] = [.. _out[node].OrderBy(edge => _nesting[edge])];
        }

        foreach (var root in roots)
        {
            if (!Test(root))
            {
                return null;
            }
        }

        for (var edge = 0; edge < edges; edge++)
        {
            _nesting[edge] *= Sign(edge);
        }

        _rotation = new GraphPlanarRotation(_count);
        for (var node = 0; node < _count; node++)
        {
            _ordered[node] = [.. _out[node].OrderBy(edge => _nesting[edge])];
            var previous = -1;
            foreach (var edge in _ordered[node])
            {
                _rotation.AddCw(node, _to[edge], previous);
                previous = _to[edge];
            }
        }

        foreach (var root in roots)
        {
            Place(root);
        }

        return Enumerable.Range(0, _count).Select(_rotation.Order).ToArray();
    }

    private void Orient(int v)
    {
        var parent = _parentEdge[v];
        foreach (var w in _adjacency[v])
        {
            var edge = _edgeOf[Key(v, w)];
            if (_from[edge] >= 0)
            {
                continue;
            }

            _from[edge] = v;
            _to[edge] = w;
            _out[v].Add(edge);
            _lowpoint[edge] = _height[v];
            _lowpoint2[edge] = _height[v];

            if (_height[w] < 0)
            {
                _parentEdge[w] = edge;
                _height[w] = _height[v] + 1;
                Orient(w);
            }
            else
            {
                _lowpoint[edge] = _height[w];
            }

            _nesting[edge] = 2 * _lowpoint[edge];
            if (_lowpoint2[edge] < _height[v])
            {
                _nesting[edge]++;
            }

            if (parent < 0)
            {
                continue;
            }

            if (_lowpoint[edge] < _lowpoint[parent])
            {
                _lowpoint2[parent] = Math.Min(_lowpoint[parent], _lowpoint2[edge]);
                _lowpoint[parent] = _lowpoint[edge];
            }
            else if (_lowpoint[edge] > _lowpoint[parent])
            {
                _lowpoint2[parent] = Math.Min(_lowpoint2[parent], _lowpoint[edge]);
            }
            else
            {
                _lowpoint2[parent] = Math.Min(_lowpoint2[parent], _lowpoint2[edge]);
            }
        }
    }

    private GraphLrConflictPair? Top() => _stack.Count == 0 ? null : _stack[^1];

    private GraphLrConflictPair Pop()
    {
        var top = _stack[^1];
        _stack.RemoveAt(_stack.Count - 1);

        return top;
    }

    private bool Test(int v)
    {
        var parent = _parentEdge[v];
        var ordered = _ordered[v];
        foreach (var edge in ordered)
        {
            var w = _to[edge];
            _stackBottom[edge] = Top();

            if (edge == _parentEdge[w])
            {
                if (!Test(w))
                {
                    return false;
                }
            }
            else
            {
                _lowpointEdge[edge] = edge;
                _stack.Add(new GraphLrConflictPair { Right = new GraphLrInterval { Low = edge, High = edge } });
            }

            if (_lowpoint[edge] >= _height[v])
            {
                continue;
            }

            if (edge == ordered[0])
            {
                _lowpointEdge[parent] = _lowpointEdge[edge];
            }
            else if (!AddConstraints(edge, parent))
            {
                return false;
            }
        }

        if (parent < 0)
        {
            return true;
        }

        var u = _from[parent];
        Trim(u);

        if (_lowpoint[parent] < _height[u])
        {
            var top = Top()!;
            var hl = top.Left.High;
            var hr = top.Right.High;
            _reference[parent] = hl >= 0 && (hr < 0 || _lowpoint[hl] > _lowpoint[hr]) ? hl : hr;
        }

        return true;
    }

    private bool AddConstraints(int edge, int parent)
    {
        var p = new GraphLrConflictPair();
        do
        {
            var q = Pop();
            if (!q.Left.IsEmpty)
            {
                q.Swap();
            }

            if (!q.Left.IsEmpty)
            {
                return false;
            }

            if (_lowpoint[q.Right.Low] > _lowpoint[parent])
            {
                if (p.Right.IsEmpty)
                {
                    p.Right = q.Right.Copy();
                }
                else
                {
                    _reference[p.Right.Low] = q.Right.High;
                }

                p.Right.Low = q.Right.Low;
            }
            else
            {
                _reference[q.Right.Low] = _lowpointEdge[parent];
            }
        }
        while (!ReferenceEquals(Top(), _stackBottom[edge]));

        while (Top() is { } top && (top.Left.Conflicts(edge, _lowpoint) || top.Right.Conflicts(edge, _lowpoint)))
        {
            var q = Pop();
            if (q.Right.Conflicts(edge, _lowpoint))
            {
                q.Swap();
            }

            if (q.Right.Conflicts(edge, _lowpoint))
            {
                return false;
            }

            if (p.Right.Low >= 0)
            {
                _reference[p.Right.Low] = q.Right.High;
            }

            if (q.Right.Low >= 0)
            {
                p.Right.Low = q.Right.Low;
            }

            if (p.Left.IsEmpty)
            {
                p.Left = q.Left.Copy();
            }
            else if (p.Left.Low >= 0)
            {
                _reference[p.Left.Low] = q.Left.High;
            }

            p.Left.Low = q.Left.Low;
        }

        if (!(p.Left.IsEmpty && p.Right.IsEmpty))
        {
            _stack.Add(p);
        }

        return true;
    }

    private void Trim(int u)
    {
        while (_stack.Count > 0 && _stack[^1].Lowest(_lowpoint) == _height[u])
        {
            var pair = Pop();
            if (pair.Left.Low >= 0)
            {
                _side[pair.Left.Low] = -1;
            }
        }

        if (_stack.Count == 0)
        {
            return;
        }

        var p = Pop();
        while (p.Left.High >= 0 && _to[p.Left.High] == u)
        {
            p.Left.High = _reference[p.Left.High];
        }

        if (p.Left.High < 0 && p.Left.Low >= 0)
        {
            _reference[p.Left.Low] = p.Right.Low;
            _side[p.Left.Low] = -1;
            p.Left.Low = -1;
        }

        while (p.Right.High >= 0 && _to[p.Right.High] == u)
        {
            p.Right.High = _reference[p.Right.High];
        }

        if (p.Right.High < 0 && p.Right.Low >= 0)
        {
            _reference[p.Right.Low] = p.Left.Low;
            _side[p.Right.Low] = -1;
            p.Right.Low = -1;
        }

        _stack.Add(p);
    }

    /// <summary>The side of an edge, settled through the chain of edges it was aligned with.</summary>
    private int Sign(int edge)
    {
        var chain = new List<int>();
        for (var at = edge; at >= 0 && _reference[at] >= 0; at = _reference[at])
        {
            chain.Add(at);
        }

        for (var at = chain.Count - 1; at >= 0; at--)
        {
            var e = chain[at];
            _side[e] *= _side[_reference[e]];
            _reference[e] = -1;
        }

        return _side[edge];
    }

    private void Place(int v)
    {
        foreach (var edge in _ordered[v])
        {
            var w = _to[edge];
            if (edge == _parentEdge[w])
            {
                _rotation!.AddFirst(w, v);
                _leftReference[v] = w;
                _rightReference[v] = w;
                Place(w);
            }
            else if (_side[edge] == 1)
            {
                _rotation!.AddCw(w, v, _rightReference[w]);
            }
            else
            {
                _rotation!.AddCcw(w, v, _leftReference[w]);
                _leftReference[w] = v;
            }
        }
    }
}
