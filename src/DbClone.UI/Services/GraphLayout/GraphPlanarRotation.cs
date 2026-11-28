namespace DbClone.UI.Services.GraphLayout;

/// <summary>
/// A rotation system: for every node the cyclic order of its neighbours in one crossing-free drawing,
/// kept as a doubly linked ring per node so the embedding phase can insert beside any neighbour.
/// </summary>
internal sealed class GraphPlanarRotation
{
    private readonly Dictionary<int, (int Cw, int Ccw)>[] _ring;
    private readonly int[] _first;

    /// <summary>Creates an empty rotation system.</summary>
    /// <param name="count">How many nodes.</param>
    public GraphPlanarRotation(int count)
    {
        _ring = new Dictionary<int, (int, int)>[count];
        _first = new int[count];
        for (var node = 0; node < count; node++)
        {
            _ring[node] = [];
            _first[node] = -1;
        }
    }

    /// <summary>Puts a neighbour first in the order, counter-clockwise of the one that was first.</summary>
    /// <param name="start">The node.</param>
    /// <param name="end">The neighbour.</param>
    public void AddFirst(int start, int end) => AddCcw(start, end, _first[start]);

    /// <summary>Puts a neighbour clockwise beside a reference neighbour; no reference makes it the first.</summary>
    /// <param name="start">The node.</param>
    /// <param name="end">The neighbour.</param>
    /// <param name="reference">The neighbour it follows, or -1.</param>
    public void AddCw(int start, int end, int reference)
    {
        var ring = _ring[start];
        if (reference < 0)
        {
            ring[end] = (end, end);
            _first[start] = end;
            return;
        }

        var after = ring[reference].Cw;
        ring[reference] = (end, ring[reference].Ccw);
        ring[end] = (after, reference);
        ring[after] = (ring[after].Cw, end);
    }

    /// <summary>Puts a neighbour counter-clockwise beside a reference neighbour; no reference makes it the first.</summary>
    /// <param name="start">The node.</param>
    /// <param name="end">The neighbour.</param>
    /// <param name="reference">The neighbour it precedes, or -1.</param>
    public void AddCcw(int start, int end, int reference)
    {
        if (reference < 0)
        {
            AddCw(start, end, -1);
            return;
        }

        AddCw(start, end, _ring[start][reference].Ccw);
        if (reference == _first[start])
        {
            _first[start] = end;
        }
    }

    /// <summary>The neighbour counter-clockwise of another.</summary>
    /// <param name="start">The node.</param>
    /// <param name="neighbour">The neighbour.</param>
    /// <returns>The next neighbour in the counter-clockwise direction.</returns>
    public int Ccw(int start, int neighbour) => _ring[start][neighbour].Ccw;

    /// <summary>The neighbours of a node, clockwise from its first.</summary>
    /// <param name="node">The node.</param>
    /// <returns>The clockwise order.</returns>
    public int[] Order(int node)
    {
        var order = new List<int>(_ring[node].Count);
        if (_first[node] < 0)
        {
            return [];
        }

        var at = _first[node];
        do
        {
            order.Add(at);
            at = _ring[node][at].Cw;
        }
        while (at != _first[node]);

        return [.. order];
    }
}
