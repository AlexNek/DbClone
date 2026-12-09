using DbClone.Application.Interfaces;
using DbClone.UI.ViewModels;

using FluentAssertions;

using NSubstitute;

using UI.Tests.Fakes;

namespace UI.Tests.ViewModels;

/// <summary>
/// The connection manager without an engine: the form still opens, a saved connection can still be
/// selected, edited, deleted and tested, and only the entries that read or write connection text are
/// unavailable — because no syntax can read text no engine can use.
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
    public void WithNoEngine_TheConnectionTextEntriesAreUnavailable()
    {
        // Arrange
        var vm = CreateViewModel(TestPlatformResolver.CreateWithoutEngine());

        // Act / Assert
        vm.CanUseConnectionText.Should().BeFalse();
        vm.OpenExportDialogCommand.CanExecute(null).Should().BeFalse();
        vm.ExportToClipboardCommand.CanExecute(null).Should().BeFalse();
        vm.OpenImportDialogCommand.CanExecute(null).Should().BeFalse();
        vm.ImportFromClipboardCommand.CanExecute(null).Should().BeFalse();
    }

    [Fact]
    public void WithAnEngine_TheConnectionTextEntriesAreAvailable()
    {
        // Arrange
        var vm = CreateViewModel(TestPlatformResolver.Create());

        // Act / Assert
        vm.CanUseConnectionText.Should().BeTrue();
        vm.OpenExportDialogCommand.CanExecute(null).Should().BeTrue();
        vm.ExportToClipboardCommand.CanExecute(null).Should().BeTrue();
        vm.OpenImportDialogCommand.CanExecute(null).Should().BeTrue();
        vm.ImportFromClipboardCommand.CanExecute(null).Should().BeTrue();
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
