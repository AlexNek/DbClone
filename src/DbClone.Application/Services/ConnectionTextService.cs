using CanonicalModel.DTOs;
using CanonicalModel.Enums;
using DbAdapter.Definitions;
using DbClone.Application.Adapters;
using DbClone.Application.Interfaces;

namespace DbClone.Application.Services;

/// <summary>
/// Forwards the connection-text questions to the syntax role of the adapter that hosts the
/// connection's platform, so the UI parses and writes connection strings without naming any
/// engine or definitions type. The adapter is resolved at call time, never at construction,
/// and the questions a window asks while it is being built answer with an empty or negative
/// value when no single engine can answer — only writing a connection string, which has no
/// meaning without an engine, still requires one.
/// </summary>
public sealed class ConnectionTextService : IConnectionTextService
{
    private readonly IAdapterCatalog _catalog;

    public ConnectionTextService(IAdapterCatalog catalog) =>
        _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));

    /// <inheritdoc />
    public string GetDialect(string? platformId) =>
        TryFind(platformId)?.Info.Dialect ?? string.Empty;

    /// <inheritdoc />
    public IReadOnlyList<string> GetSecurityOptions(string? platformId) =>
        TryFind(platformId)?.Syntax.SecurityOptions ?? [];

    /// <inheritdoc />
    public string GetDefaultFormatId(string? platformId) =>
        TryFind(platformId)?.Syntax.DefaultFormatId ?? string.Empty;

    /// <inheritdoc />
    public ESslMode ToSslMode(string identifier, string? platformId) =>
        RequireSyntax(platformId).ToSslMode(identifier);

    /// <inheritdoc />
    public string BuildKeyValue(ConnectionStringFields fields, string? platformId) =>
        RequireSyntax(platformId).BuildKeyValue(fields);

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
    /// The adapter that speaks for a connection on <paramref name="platformId"/>: the one that hosts
    /// the platform, whatever else is installed. A blank or unclaimed id falls back to the unnamed
    /// rule — the sole installed engine answers, several or none answer nothing.
    /// </summary>
    private IDatabaseAdapter? TryFind(string? platformId)
    {
        if (!string.IsNullOrWhiteSpace(platformId) && _catalog.FindPlatformOwner(platformId) is { } owner)
            return owner;

        return _catalog.TryResolve(null, out var adapter) ? adapter : null;
    }

    /// <summary>
    /// The syntax role of the adapter that speaks for the connection, for the two answers that
    /// cannot exist without one: a connection string no engine can read is not a connection string.
    /// When nothing can be decided the selection rule reports it, message for message.
    /// </summary>
    private IConnectionStringSyntax RequireSyntax(string? platformId) =>
        (TryFind(platformId) ?? _catalog.Resolve(null)).Syntax;
}
