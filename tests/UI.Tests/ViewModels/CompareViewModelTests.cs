using DbClone.Application.Catalog;
using DbClone.Application.Comparison;
using DbClone.Application.Interfaces;
using DbClone.UI.Services;
using DbClone.UI.Settings;
using DbClone.UI.ViewModels;

using FluentAssertions;

using Microsoft.Extensions.Logging.Abstractions;

using NSubstitute;

using UI.Tests.Fakes;

namespace UI.Tests.ViewModels;

/// <summary>
/// The compare gate itself: compare reads both sides through an engine, so with none installed the
/// command is unavailable — the state the window names in its banner instead of closing.
/// </summary>
public class CompareViewModelTests
{
    [Fact]
    public void CompareDatabases_WithNoEngine_CannotExecute()
    {
        // Arrange
        var vm = CreateViewModel(hasEngine: false);

        // Act / Assert
        vm.CanStartCompare().Should().BeFalse();
        vm.CompareDatabasesCommand.CanExecute(null).Should().BeFalse();
    }

    [Fact]
    public void CompareDatabases_WithAnEngine_CanExecute()
    {
        // Arrange
        var vm = CreateViewModel(hasEngine: true);

        // Act / Assert
        vm.CanStartCompare().Should().BeTrue();
        vm.CompareDatabasesCommand.CanExecute(null).Should().BeTrue();
    }

    private static CompareViewModel CreateViewModel(bool hasEngine)
    {
        var settings = new UserSettings();
        var settingsPersister = new SettingsPersistenceManager(Substitute.For<ISettingsService>(), settings);
        settingsPersister.Suspend(); // Prevent auto-save during tests

        return new CompareViewModel(
            NullLogger<CompareViewModel>.Instance,
            Substitute.For<IComparisonService>(),
            Substitute.For<ITableCatalogService>(),
            Substitute.For<IDialogService>(),
            Substitute.For<IReportExportService>(),
            settingsPersister,
            new ViewModelStateManager(),
            Substitute.For<ITableSelectionService>(),
            settings,
            TestOperationContext.Create(hasEngine));
    }
}
