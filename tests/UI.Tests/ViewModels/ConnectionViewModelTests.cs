using DbClone.Application.Interfaces;
using DbClone.UI.ViewModels;

using FluentAssertions;

using NSubstitute;

using UI.Tests.Fakes;

namespace UI.Tests.ViewModels;

/// <summary>
/// The connection form's engine-derived prefill. With no engine installed the port box is empty: a
/// state the user can see, not an engine's default port written on no engine's behalf.
/// </summary>
public class ConnectionViewModelTests
{
    [Fact]
    public void WithNoEngine_StartsWithAnEmptyPort()
    {
        // Arrange
        var vm = CreateViewModel(TestPlatformResolver.CreateWithoutEngine());

        // Act / Assert
        vm.Port.Should().BeEmpty();
    }

    [Fact]
    public void WithAnEngine_StartsWithItsDefaultPort()
    {
        // Arrange
        var vm = CreateViewModel(TestPlatformResolver.Create());

        // Act / Assert
        vm.Port.Should().Be("5432");
    }

    private static ConnectionViewModel CreateViewModel(IPlatformService platformService) =>
        new(
            Substitute.For<IConnectionTextService>(),
            Substitute.For<IServerAdminService>(),
            platformService);
}
