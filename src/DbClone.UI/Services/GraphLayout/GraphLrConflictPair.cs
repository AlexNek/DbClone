namespace DbClone.UI.Services.GraphLayout;

/// <summary>A pair of intervals of return edges that must lie on opposite sides, in the left-right test.</summary>
internal sealed class GraphLrConflictPair
{
    /// <summary>Gets or sets the left interval.</summary>
    public GraphLrInterval Left { get; set; } = new();

    /// <summary>Gets or sets the right interval.</summary>
    public GraphLrInterval Right { get; set; } = new();

    /// <summary>Exchanges the two intervals.</summary>
    public void Swap() => (Left, Right) = (Right, Left);

    /// <summary>Gets the lowest lowpoint of either interval.</summary>
    /// <param name="lowpoint">The lowpoint of every edge.</param>
    /// <returns>The lowest lowpoint.</returns>
    public int Lowest(int[] lowpoint)
    {
        if (Left.IsEmpty)
        {
            return lowpoint[Right.Low];
        }

        return Right.IsEmpty ? lowpoint[Left.Low] : Math.Min(lowpoint[Left.Low], lowpoint[Right.Low]);
    }
}
