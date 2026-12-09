using DbClone.Application.Copy;
using DbClone.Application.Interfaces;
using DbClone.UI.Settings;
using DbClone.UI.ViewModels;

using FluentAssertions;

using Microsoft.Extensions.Logging.Abstractions;

using NSubstitute;

using UI.Tests.Fakes;

namespace UI.Tests.ViewModels;

/// <summary>
/// The copy gate itself: copy needs a destination engine, so with none installed the command is
/// unavailable — the state the window names in its banner instead of closing.
/// </summary>
public class CopyOperationViewModelTests
{
    [Fact]
    public void CanStartCopy_WithNoEngine_IsFalse()
    {
        // Arrange
        var vm = CreateViewModel(hasEngine: false);

        // Act / Assert
        vm.CanStartCopy.Should().BeFalse();
        vm.StartCopyCommand.CanExecute(null).Should().BeFalse();
    }

    [Fact]
    public void CanStartCopy_WithAnEngine_IsTrue()
    {
        // Arrange
        var vm = CreateViewModel(hasEngine: true);

        // Act / Assert
        vm.CanStartCopy.Should().BeTrue();
        vm.StartCopyCommand.CanExecute(null).Should().BeTrue();
    }

    private static CopyOperationViewModel CreateViewModel(bool hasEngine)
    {
        var settings = new UserSettings();
        var settingsPersister = new SettingsPersistenceManager(Substitute.For<ISettingsService>(), settings);
        settingsPersister.Suspend(); // Prevent auto-save during tests

        return new CopyOperationViewModel(
            NullLogger<CopyOperationViewModel>.Instance,
            Substitute.For<ICopyWorkflow>(),
            settingsPersister,
            new ViewModelStateManager(),
            Substitute.For<ITableSelectionService>(),
            settings,
            TestOperationContext.Create(hasEngine));
    }
}
