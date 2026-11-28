namespace DbClone.UI.Services.GraphLayout;

/// <summary>One component's relations as an undirected simple graph, in the component's own node numbers.</summary>
/// <param name="Nodes">The whole graph's node index of each local node, ascending.</param>
/// <param name="Adjacency">Each local node's distinct neighbours, ascending, never the node itself.</param>
internal sealed record GraphPlanarGraph(IReadOnlyList<int> Nodes, int[][] Adjacency)
{
    /// <summary>Gets how many tables the graph holds.</summary>
    public int Count => Nodes.Count;

    /// <summary>Gets how many relations the simple graph holds.</summary>
    public int EdgeCount => Adjacency.Sum(list => list.Length) / 2;
}
