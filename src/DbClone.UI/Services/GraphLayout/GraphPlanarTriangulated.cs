namespace DbClone.UI.Services.GraphLayout;

/// <summary>An embedding completed by temporary edges and face centres, with the cycle that becomes the rim of the drawing.</summary>
/// <param name="Rim">The nodes of the outer face in cyclic order, a simple cycle holding every table of that face.</param>
/// <param name="Neighbours">Every node's neighbours in the completed graph; nodes past the component's own are face centres.</param>
/// <param name="TemporaryEdges">The edges added, each as a pair of nodes.</param>
internal sealed record GraphPlanarTriangulated(int[] Rim, int[][] Neighbours, IReadOnlyList<(int A, int B)> TemporaryEdges);
