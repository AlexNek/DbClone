using CanonicalModel.DTOs;
using CanonicalModel.Enums;

namespace DbClone.Application.Interfaces;

/// <summary>
/// The application's route to the engine's connection-text syntax: whether a piece of
/// text is a connection string and how to write one. Implemented over the adapter's
/// syntax role so no UI file names a definitions type. One engine speaks for a connection
/// only when the connection says which one, so the answers take the platform id the form
/// holds and ask the adapter that hosts it. With no engine installed the questions a window
/// asks while it is being built still answer — empty or false — so a missing engine is a
/// state the screen can state rather than a fault it cannot survive.
/// </summary>
public interface IConnectionTextService
{
    /// <summary>
    /// The dialect of the engine that hosts <paramref name="platformId"/>, reported by its adapter,
    /// so the UI can stamp a connection's provider identity without naming an engine. Falls back to
    /// the sole installed engine when the id is blank or unclaimed; empty when several are installed
    /// and none can be decided.
    /// </summary>
    string GetDialect(string? platformId);

    /// <summary>
    /// The TLS identifiers that engine offers the connection form. Empty when nothing can answer —
    /// the form shows no choices rather than choices no engine would accept.
    /// </summary>
    IReadOnlyList<string> GetSecurityOptions(string? platformId);

    /// <summary>
    /// The format id to use when the user picks none, taken from that engine. Empty when nothing
    /// can answer.
    /// </summary>
    string GetDefaultFormatId(string? platformId);

    /// <summary>
    /// Maps a TLS identifier onto the shared enum for boundary types that still take it.
    /// Requires an engine: this is part of writing a connection string.
    /// </summary>
    ESslMode ToSslMode(string identifier, string? platformId);

    /// <summary>Writes a connection string. Requires an engine, for the same reason.</summary>
    string BuildKeyValue(ConnectionStringFields fields, string? platformId);

    /// <summary>
    /// Parses a connection string in any supported format (key-value, URI, etc.).
    /// The provider determines which URI schemes and formats it recognises. Answers
    /// <see langword="false"/> when no engine is installed: nothing can claim text it cannot read.
    /// </summary>
    bool TryParse(string value, out ConnectionStringFields fields);

    /// <summary>Parses the key-value format. Answers <see langword="false"/> when no engine is installed.</summary>
    bool TryParseKeyValue(string value, out ConnectionStringFields fields);
}
