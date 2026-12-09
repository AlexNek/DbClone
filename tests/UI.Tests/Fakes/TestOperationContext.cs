using DbClone.Application.Interfaces;
using DbClone.UI.ViewModels;

using NSubstitute;

namespace UI.Tests.Fakes;

/// <summary>
/// Builds the shared <see cref="OperationContext"/> the way the application builds it: two
/// connections over the platform fake, and the engine state read once from the catalog.
/// With no engine the platform fake answers neutrally, so the connections behave on screen
/// exactly as they do in a build that found no plugin.
/// </summary>
public static class TestOperationContext
{
    public static OperationContext Create(bool hasEngine) =>
        new(Connection("Source", hasEngine), Connection("Destination", hasEngine), hasEngine);

    private static ConnectionViewModel Connection(string label, bool hasEngine) =>
        new(
            Substitute.For<IConnectionTextService>(),
            Substitute.For<IServerAdminService>(),
            hasEngine ? TestPlatformResolver.Create() : TestPlatformResolver.CreateWithoutEngine())
        {
            Label = label
        };
}
