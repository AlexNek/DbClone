using CanonicalModel.DTOs;
using CanonicalModel.Enums;
using DbAdapter.Definitions;
using DbClone.Application.Adapters;
using DbClone.Application.Interfaces;

namespace DbClone.Application.Services;

/// <summary>
/// Forwards the connection-text questions to the syntax role of the installed adapter, so the UI
/// parses and writes connection strings without naming any engine or definitions type.
/// The adapter is resolved at call time, never at construction, and the questions a window asks
/// while it is being built answer with an empty or negative value when no engine is installed —
/// only writing a connection string, which has no meaning without one, still requires an engine.
/// </summary>
public sealed class ConnectionTextService : IConnectionTextService
{
    private readonly IAdapterCatalog _catalog;

    public ConnectionTextService(IAdapterCatalog catalog) =>
        _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));

    /// <inheritdoc />
    public string Dialect =>
        _catalog.TryResolve(null, out var adapter) ? adapter.Info.Dialect : string.Empty;

    /// <inheritdoc />
    public IReadOnlyList<string> SecurityOptions =>
        _catalog.TryResolve(null, out var adapter) ? adapter.Syntax.SecurityOptions : [];

    /// <inheritdoc />
    public string DefaultFormatId =>
        _catalog.TryResolve(null, out var adapter) ? adapter.Syntax.DefaultFormatId : string.Empty;

    /// <inheritdoc />
    public ESslMode ToSslMode(string identifier) => RequireSyntax().ToSslMode(identifier);

    /// <inheritdoc />
    public string BuildKeyValue(ConnectionStringFields fields) => RequireSyntax().BuildKeyValue(fields);

    /// <inheritdoc />
    public bool TryParse(string value, out ConnectionStringFields fields)
    {
        if (!_catalog.TryResolve(null, out var adapter))
        {
            fields = null!;
            return false;
        }

        return adapter.Syntax.TryParse(value, out fields);
    }

    /// <inheritdoc />
    public bool TryParseKeyValue(string value, out ConnectionStringFields fields)
    {
        if (!_catalog.TryResolve(null, out var adapter))
        {
            fields = null!;
            return false;
        }

        return adapter.Syntax.TryParseKeyValue(value, out fields);
    }

    /// <summary>
    /// The syntax role of the installed adapter, for the two answers that cannot exist without one:
    /// a connection string no engine can read is not a connection string.
    /// </summary>
    private IConnectionStringSyntax RequireSyntax() => _catalog.Resolve(null).Syntax;
}
