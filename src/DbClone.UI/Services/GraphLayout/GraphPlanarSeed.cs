namespace DbClone.UI.Services.GraphLayout;

/// <summary>
/// The seventh draft seed: a component whose relations form a planar graph is drawn by construction with no two
/// lines crossing — the embedding of the left-right test, Tutte's barycentric drawing of its triangulation, and
/// a spread to card size that never lets a card reach a line. A component the test rejects, or one under the
/// four-table floor, takes the ranked seed's placement, so the draft still places every card. The seed returns
/// null when no component was drawn from an embedding.
/// </summary>
internal static class GraphPlanarSeed
{
    /// <summary>The name the draft and its report carry.</summary>
    public const string Name = "planar";

    /// <summary>Places one graph as a planar draft.</summary>
    /// <param name="profile">The facts of the graph.</param>
    /// <param name="cancellation">Checked between components.</param>
    /// <returns>The draft, or null when no component was drawn from an embedding.</returns>
    public static GraphDraftLayout? Place(GraphLayoutProfile profile, CancellationToken cancellation = default)
    {
        ArgumentNullException.ThrowIfNull(profile);

        var widths = profile.Widths.ToArray();
        var locals = new List<GraphLocalLayout>(profile.ComponentNodes.Count);
        var any = false;

        for (var component = 0; component < profile.ComponentNodes.Count; component++)
        {
            cancellation.ThrowIfCancellationRequested();
            var local = Drawn(profile, component, widths);
            any |= local is not null;
            locals.Add(local ?? GraphClusteredSeed.RankedLocal(profile, component));
        }

        return any ? GraphComponentPacker.Pack(Name, widths, locals) : null;
    }

    /// <summary>Tells whether a component is drawn from an embedding: planar, in the size range, and drawn without a crossing.</summary>
    /// <param name="profile">The graph facts.</param>
    /// <param name="component">The component number.</param>
    /// <returns>True when the planar seed would draw the component by construction.</returns>
    public static bool IsPlanar(GraphLayoutProfile profile, int component)
    {
        ArgumentNullException.ThrowIfNull(profile);

        return GraphPlanarInput.From(profile, component) is { } graph && GraphPlanarity.Embed(graph) is not null;
    }

    /// <summary>Counts the components of four or more tables the planarity test rejects.</summary>
    /// <param name="profile">The graph facts.</param>
    /// <returns>How many components have no planar draft because their relations are not planar.</returns>
    public static int CountNonPlanar(GraphLayoutProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);

        return Enumerable.Range(0, profile.ComponentNodes.Count)
            .Where(component => profile.ComponentNodes[component].Count is >= GraphPlanarInput.MinimumTables and <= GraphPlanarInput.MaximumTables)
            .Count(component => !IsPlanar(profile, component));
    }

    private static GraphLocalLayout? Drawn(GraphLayoutProfile profile, int component, double[] widths)
    {
        var graph = GraphPlanarInput.From(profile, component);
        if (graph is null)
        {
            return null;
        }

        // A card a fan of relations meets is drawn wide enough to give each end a port, as the ranked seed does.
        var own = graph.Nodes.Select((node, at) =>
            graph.Adjacency[at].Length > 1 ? Math.Max(profile.Widths[node], GraphPortAssigner.BorderWidth(graph.Adjacency[at].Length)) : profile.Widths[node]).ToArray();

        var points = GraphPlanarDrawing.Draw(graph, own);
        if (points is null)
        {
            return null;
        }

        var spread = GraphPlanarSpreader.Spread(graph, points, own);
        if (GraphPlanarCrossings.Count(graph.Adjacency, spread) != 0)
        {
            return null;
        }

        for (var at = 0; at < graph.Count; at++)
        {
            widths[graph.Nodes[at]] = own[at];
        }

        return GraphLocalLayout.FromCentres(
            graph.Nodes,
            spread.Select(point => point.X).ToArray(),
            spread.Select(point => point.Y).ToArray(),
            widths);
    }
}
