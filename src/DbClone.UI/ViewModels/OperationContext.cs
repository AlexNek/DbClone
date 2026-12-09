using CommunityToolkit.Mvvm.ComponentModel;

namespace DbClone.UI.ViewModels;

/// <summary>
/// Shared coordination state between child ViewModels.
/// Holds only cross-workflow concerns: connections, the global busy lock, and whether an engine is
/// installed. Per-workflow state (logs, banner, status, objects) lives in <see cref="WorkflowState"/>.
/// </summary>
public sealed partial class OperationContext : ObservableObject
{
    [ObservableProperty]
    private bool _isBusy;

    /// <summary>Destination connection.</summary>
    public ConnectionViewModel Destination { get; }

    /// <summary>
    /// Whether a database engine is installed. Commands that need one are unavailable without it;
    /// the ones that work on saved connections alone are not.
    /// </summary>
    public bool HasEngine { get; }

    /// <summary>Source connection.</summary>
    public ConnectionViewModel Source { get; }

    public OperationContext(ConnectionViewModel source, ConnectionViewModel destination, bool hasEngine = true)
    {
        Source = source;
        Destination = destination;
        HasEngine = hasEngine;
    }
}
