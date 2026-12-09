using CanonicalModel.Platforms;
using DbClone.Application.Interfaces;

namespace UI.Tests.Fakes;

/// <summary>
/// Provides a fake <see cref="IPlatformService"/> for tests: an empty platform list,
/// the plain-engine defaults, and <c>null</c> host detection (generic PostgreSQL).
/// <see cref="CreateWithoutEngine"/> answers the way the real service does when the plugin
/// folder holds no engine: no engine installed, and neutral defaults (port 0, empty TLS
/// and username) so the forms open with empty boxes.
/// </summary>
public static class TestPlatformResolver
{
    public static IPlatformService Create() => new FakePlatformService(hasInstalledEngine: true);

    public static IPlatformService CreateWithoutEngine() => new FakePlatformService(hasInstalledEngine: false);

    private sealed class FakePlatformService : IPlatformService
    {
        public FakePlatformService(bool hasInstalledEngine) => HasInstalledEngine = hasInstalledEngine;

        public bool HasInstalledEngine { get; }

        public IReadOnlyList<PlatformEntry> GetAllPlatforms() => [];

        public string? DetectPlatformId(string host) => null;

        public PlatformDefaults GetConnectionDefaults(string? platformId) => HasInstalledEngine
            ? new(Port: 5432, SslMode: "Prefer", Username: "postgres")
            : new(Port: 0, SslMode: string.Empty, Username: string.Empty);
    }
}
