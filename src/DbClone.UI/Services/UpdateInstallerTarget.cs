using System.IO;

namespace DbClone.UI.Services;

internal sealed record UpdateInstallerTarget(string Folder, string FilePath)
{
    internal static UpdateInstallerTarget Create(string tempFolder, string? version)
    {
        var safeVersion = string.IsNullOrWhiteSpace(version)
            ? "unknown"
            : new string(version.Select(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_' ? c : '_').ToArray());
        var folder = Path.Combine(tempFolder, "DbClone", "updates");
        var fileName = $"DbClone-Setup-{safeVersion}-{Guid.NewGuid():N}.exe";
        return new UpdateInstallerTarget(folder, Path.Combine(folder, fileName));
    }
}
