using DbClone.Application.Interfaces;
using DbClone.UI.ViewModels;

using FluentAssertions;

using NSubstitute;

using UI.Tests.Fakes;

namespace UI.Tests.ViewModels;

/// <summary>
/// The connection manager without an engine: the form still opens, a saved connection can still be
/// selected, edited, deleted, imported and tested, and only the entries that write a connection
/// string are unavailable — because nothing can write text no engine can read.
/// </summary>
public class UnifiedConnectionManagerEngineAbsenceTests
{
    [Fact]
    public void WithNoEngine_TheFormOpensWithAnEmptyPort()
    {
        // Arrange
        var vm = CreateViewModel(TestPlatformResolver.CreateWithoutEngine());

        // Act / Assert
        vm.FormPort.Should().BeEmpty();
    }

    [Fact]
    public void WithNoEngine_TheExportEntriesAreUnavailable()
    {
        // Arrange
        var vm = CreateViewModel(TestPlatformResolver.CreateWithoutEngine());

        // Act / Assert
        vm.CanExportConnection.Should().BeFalse();
        vm.OpenExportDialogCommand.CanExecute(null).Should().BeFalse();
        vm.ExportToClipboardCommand.CanExecute(null).Should().BeFalse();
    }

    [Fact]
    public void WithAnEngine_TheExportEntriesAreAvailable()
    {
        // Arrange
        var vm = CreateViewModel(TestPlatformResolver.Create());

        // Act / Assert
        vm.CanExportConnection.Should().BeTrue();
        vm.OpenExportDialogCommand.CanExecute(null).Should().BeTrue();
        vm.ExportToClipboardCommand.CanExecute(null).Should().BeTrue();
    }

    private static UnifiedConnectionManagerViewModel CreateViewModel(IPlatformService platformService) =>
        new(
            new InMemoryConnectionStore(),
            new InMemoryConnectionGroupStore(),
            Substitute.For<IConnectionTextService>(),
            Substitute.For<IServerAdminService>(),
            Substitute.For<IConnectionImportService>(),
            Substitute.For<IConnectionExportService>(),
            Substitute.For<IBackupEncryptionService>(),
            platformService);
}
