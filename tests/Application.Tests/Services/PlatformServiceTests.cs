using CanonicalModel.Platforms;

using DbAdapter.Definitions;

using DbClone.Application.Adapters;
using DbClone.Application.Services;

using FluentAssertions;

using NSubstitute;

namespace Application.Tests.Services;

/// <summary>
/// The platform answers a connection form asks while it is being built: with no engine installed
/// they are neutral, so the form opens with empty boxes instead of an engine's port and TLS name.
/// </summary>
public sealed class PlatformServiceTests
{
    [Fact]
    public void WithNoEngine_HasInstalledEngineIsFalse()
    {
        // Arrange
        var service = new PlatformService(CatalogWith());

        // Act / Assert
        service.HasInstalledEngine.Should().BeFalse();
    }

    [Fact]
    public void WithNoEngine_TheDefaultsAreNeutral()
    {
        // Arrange
        var service = new PlatformService(CatalogWith());

        // Act
        var defaults = service.GetConnectionDefaults(null);

        // Assert
        defaults.Should().Be(new PlatformDefaults(Port: 0, SslMode: string.Empty, Username: string.Empty));
    }

    [Fact]
    public void WithOneEngine_ItsDefaultsArePassedThroughUnchanged()
    {
        // Arrange
        var expected = new PlatformDefaults(Port: 5432, SslMode: "Prefer", Username: "postgres");
        var platform = Substitute.For<IPlatformResolver>();
        platform.GetConnectionDefaults(Arg.Any<string>(), Arg.Any<string?>()).Returns(expected);

        var adapter = Substitute.For<IDatabaseAdapter>();
        adapter.Info.Returns(new AdapterInfo("org.test.adapter", "testdialect", "*", "1.0.0"));
        adapter.Platform.Returns(platform);
        adapter.Platform.GetAllPlatforms(Arg.Any<string>()).Returns([]);

        var service = new PlatformService(CatalogWith(adapter));

        // Act
        var defaults = service.GetConnectionDefaults(null);

        // Assert
        service.HasInstalledEngine.Should().BeTrue();
        defaults.Should().Be(expected);
    }

    private static IAdapterCatalog CatalogWith(params IDatabaseAdapter[] adapters)
    {
        var catalog = Substitute.For<IAdapterCatalog>();
        catalog.All.Returns(adapters);
        return catalog;
    }
}
