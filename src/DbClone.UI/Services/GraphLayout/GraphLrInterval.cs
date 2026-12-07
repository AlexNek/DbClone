namespace DbClone.UI.Services.GraphLayout;

/// <summary>An interval of return edges in the left-right test, named by its lowest and highest edge; -1 is none.</summary>
internal sealed class GraphLrInterval
{
    /// <summary>Gets or sets the lowest edge, or -1.</summary>
    public int Low { get; set; } = -1;

    /// <summary>Gets or sets the highest edge, or -1.</summary>
    public int High { get; set; } = -1;

    /// <summary>Gets a value indicating whether the interval holds no edge.</summary>
    public bool IsEmpty => Low < 0 && High < 0;

    /// <summary>Copies the interval.</summary>
    /// <returns>A new interval with the same ends.</returns>
    public GraphLrInterval Copy() => new() { Low = Low, High = High };

    /// <summary>Tells whether the highest edge returns above the lowpoint of another edge.</summary>
    /// <param name="edge">The edge it is compared with.</param>
    /// <param name="lowpoint">The lowpoint of every edge.</param>
    /// <returns>True when the interval conflicts with the edge.</returns>
    public bool Conflicts(int edge, int[] lowpoint) => !IsEmpty && lowpoint[High] > lowpoint[edge];
}
