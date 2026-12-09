using System.Diagnostics.CodeAnalysis;

using DbAdapter.Definitions;

using DbClone.Application.Exceptions;

namespace DbClone.Application.Adapters;

/// <summary>
/// The single selection rule that maps a connection's engine value to an installed adapter.
/// A blank value means "whatever is installed": the sole adapter serves it,
/// which is today's behaviour with files saved before the engine was recorded; zero or several
/// make the choice undecidable and are reported, never guessed. A named value resolves through
/// <see cref="IAdapterCatalog.Find"/>, and an unknown name is a reported error rather than a
/// silent fallback to some default engine.
/// </summary>
public static class AdapterCatalogSelection
{
    /// <summary>
    /// Resolves the adapter that serves a connection whose <c>Engine</c> is <paramref name="engine"/>,
    /// throwing <see cref="EngineSelectionException"/> when no single installed adapter matches.
    /// </summary>
    public static IDatabaseAdapter Resolve(this IAdapterCatalog catalog, string? engine)
    {
        ArgumentNullException.ThrowIfNull(catalog);

        if (!string.IsNullOrWhiteSpace(engine))
        {
            return catalog.Find(engine)
                   ?? throw new EngineSelectionException(
                       $@"No installed database engine matches '{engine}'. Installed: {Describe(catalog)}.");
        }

        return catalog.All.Count switch
        {
            0 => throw new EngineSelectionException(
                "No database engine is installed. Install an engine before using this connection."),
            1 => catalog.All[0],
            _ => throw new EngineSelectionException(
                $@"This connection does not name an engine and more than one is installed ({Describe(catalog)}); choose one.")
        };
    }

    /// <summary>
    /// Resolves the adapter that serves a connection whose <c>Engine</c> is <paramref name="engine"/>
    /// without throwing: <see langword="false"/> in exactly the three cases <see cref="Resolve"/>
    /// reports — an unmatched name, an empty catalog, and several installed with none named — so a
    /// caller that must answer anyway (a form's TLS list, its prefilled defaults) can say "nothing
    /// available" instead of turning a known state into a fault. The caller keeps its own reason text.
    /// </summary>
    public static bool TryResolve(
        this IAdapterCatalog catalog,
        string? engine,
        [NotNullWhen(true)] out IDatabaseAdapter? adapter)
    {
        ArgumentNullException.ThrowIfNull(catalog);

        if (!string.IsNullOrWhiteSpace(engine))
        {
            adapter = catalog.Find(engine);
            return adapter is not null;
        }

        if (catalog.All.Count != 1)
        {
            adapter = null;
            return false;
        }

        adapter = catalog.All[0];
        return true;
    }

    private static string Describe(IAdapterCatalog catalog) =>
        catalog.All.Count == 0
            ? "none"
            : string.Join(", ", catalog.All.Select(adapter => adapter.Info.Dialect));
}
