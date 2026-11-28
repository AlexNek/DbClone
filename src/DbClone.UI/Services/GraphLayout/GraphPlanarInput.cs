namespace DbClone.UI.Services.GraphLayout;

/// <summary>
/// Reads one component's relations as the graph the planarity test needs: undirected, a self-reference
/// dropped, parallel relations collapsed to one edge. The profile's neighbour lists are exactly that graph.
/// </summary>
internal static class GraphPlanarInput
{
    /// <summary>The smallest component the planar draft is built for; smaller ones are drawn without crossings already.</summary>
    public const int MinimumTables = 4;

    /// <summary>The largest component the planar draft is built for, so its quadratic spreading stays bounded.</summary>
    public const int MaximumTables = 1500;

    /// <summary>Reads one component.</summary>
    /// <param name="profile">The graph facts.</param>
    /// <param name="component">The component number.</param>
    /// <returns>The graph, or null when the component is under the table floor, over the cap, or over Euler's bound.</returns>
    public static GraphPlanarGraph? From(GraphLayoutProfile profile, int component)
    {
        ArgumentNullException.ThrowIfNull(profile);

        var nodes = profile.ComponentNodes[component];
        if (nodes.Count < MinimumTables || nodes.Count > MaximumTables)
        {
            return null;
        }

        var local = new Dictionary<int, int>(nodes.Count);
        for (var at = 0; at < nodes.Count; at++)
        {
            local[nodes[at]] = at;
        }

        var adjacency = nodes.Select(node => profile.Neighbours[node].Select(next => local[next]).ToArray()).ToArray();
        var edges = adjacency.Sum(list => list.Length) / 2;

        return edges > (3 * nodes.Count) - 6 ? null : new GraphPlanarGraph(nodes, adjacency);
    }
}
