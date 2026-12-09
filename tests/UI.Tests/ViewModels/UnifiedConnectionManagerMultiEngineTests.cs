using CanonicalModel.Platforms;
using DbClone.Application.Interfaces;
using DbClone.UI.Models;
using DbClone.UI.ViewModels;

using FluentAssertions;

using NSubstitute;

using UI.Tests.Fakes;

namespace UI.Tests.ViewModels;

/// <summary>
/// The connection manager when several engines are installed: no single engine speaks for the form,
/// so every engine-describing answer is asked through the platform the form shows. Selecting a saved
/// connection copies its platform verbatim (Requirements 2.3) and the TLS list follows that platform
/// rather than the one the window was built with, so an export asks the engine the connection belongs to.
/// </summary>
public class UnifiedConnectionManagerMultiEngineTests
{
    [Fact]
    public void SelectedConnection_TheFormKeepsItsPlatformVerbatim()
    {
        // Arrange
        var textService = Substitute.For<IConnectionTextService>();
        var vm = CreateViewModel(textService);
        var saved = SavedConnectionWith(connectionType: "test-platform-b");

        // Act
        vm.SelectedConnection = saved;

        // Assert
        vm.FormConnectionType.Should().Be("test-platform-b");
        vm.FormPort.Should().Be("5432");
        vm.FormSslMode.Should().Be("test-mode-a");
    }

    [Fact]
    public void SelectedConnection_TheTlsChoicesFollowItsPlatform()
    {
        // Arrange — the window was built for platform A; the selected connection belongs to platform B
        var textService = Substitute.For<IConnectionTextService>();
        textService.GetSecurityOptions("test-platform-a").Returns(["a-mode"]);
        textService.GetSecurityOptions("test-platform-b").Returns(["b-mode"]);
        var vm = CreateViewModel(textService);
        var saved = SavedConnectionWith(connectionType: "test-platform-b");

        // Act
        vm.SelectedConnection = saved;

        // Assert
        vm.SslModeValues.Should().Equal("b-mode");
    }

    private static UnifiedConnectionManagerViewModel CreateViewModel(IConnectionTextService textService) =>
        new(
            new InMemoryConnectionStore(),
            new InMemoryConnectionGroupStore(),
            textService,
            Substitute.For<IServerAdminService>(),
            Substitute.For<IConnectionImportService>(),
            Substitute.For<IConnectionExportService>(),
            Substitute.For<IBackupEncryptionService>(),
            TestPlatformResolver.Create(
                new PlatformEntry("test-platform-a", "Platform A"),
                new PlatformEntry("test-platform-b", "Platform B")));

    private static SavedConnection SavedConnectionWith(string? connectionType) =>
        new()
        {
            Id = "connection-1",
            Name = "test connection",
            Host = "test.example.com",
            Port = "5432",
            DatabaseName = "testdb",
            Username = "test_user",
            SslMode = "test-mode-a",
            ConnectionType = connectionType
        };
}
