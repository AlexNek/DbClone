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
        // Arrange — invented values, so the fact proves they pass through and names no engine's own
        // port, TLS identifier or username.
        var expected = new PlatformDefaults(Port: 1234, SslMode: "test-tls", Username: "test_user");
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

    [Fact]
    public void WithTwoEngines_APlatformIdIsAnsweredByTheAdapterThatHostsIt()
    {
        // Arrange
        var expected = new PlatformDefaults(Port: 1433, SslMode: "test-tls", Username: "test_user");

        var firstPlatform = Substitute.For<IPlatformResolver>();
        var first = Adapter("testdialect-a", firstPlatform);

        var secondPlatform = Substitute.For<IPlatformResolver>();
        secondPlatform.GetConnectionDefaults("testdialect-b", "test-platform-b").Returns(expected);
        var second = Adapter("testdialect-b", secondPlatform);

        var catalog = CatalogWith(first, second);
        catalog.FindPlatformOwner("test-platform-b").Returns(second);

        var service = new PlatformService(catalog);

        // Act
        var defaults = service.GetConnectionDefaults("test-platform-b");

        // Assert — the hosting engine answers, not the first installed one
        service.HasInstalledEngine.Should().BeTrue();
        defaults.Should().Be(expected);
        firstPlatform.DidNotReceive().GetConnectionDefaults(Arg.Any<string>(), Arg.Any<string?>());
    }

    [Fact]
    public void WithTwoEngines_AndNoPlatformNamed_TheDefaultsAreNeutral()
    {
        // Arrange — the form has nothing to name an engine by, so the boxes stay empty
        var service = new PlatformService(CatalogWith(
            Adapter("testdialect-a", Substitute.For<IPlatformResolver>()),
            Adapter("testdialect-b", Substitute.For<IPlatformResolver>())));

        // Act
        var defaults = service.GetConnectionDefaults(null);

        // Assert
        defaults.Should().Be(new PlatformDefaults(Port: 0, SslMode: string.Empty, Username: string.Empty));
    }

    private static IDatabaseAdapter Adapter(string dialect, IPlatformResolver platform)
    {
        var adapter = Substitute.For<IDatabaseAdapter>();
        adapter.Info.Returns(new AdapterInfo("org.test.adapter", dialect, "*", "1.0.0"));
        adapter.Platform.Returns(platform);
        return adapter;
    }

    private static IAdapterCatalog CatalogWith(params IDatabaseAdapter[] adapters)
    {
        var catalog = Substitute.For<IAdapterCatalog>();
        catalog.All.Returns(adapters);
        return catalog;
    }
}
