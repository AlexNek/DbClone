using DbAdapter.Definitions;

using DbClone.Application.Adapters;
using DbClone.Application.Exceptions;

using FluentAssertions;

using NSubstitute;

namespace Application.Tests.Adapters;

/// <summary>
/// <c>TryResolve</c> answers "is there an engine to use" without throwing, for the questions a
/// window asks while it is being built. It answers false in exactly the three cases <c>Resolve</c>
/// reports, and it changes nothing about what <c>Resolve</c> says.
/// </summary>
public sealed class AdapterCatalogTryResolveTests
{
    [Fact]
    public void TryResolve_EmptyCatalog_AnswersFalseInsteadOfThrowing()
    {
        // Arrange
        var catalog = CatalogWith();

        // Act
        var resolved = catalog.TryResolve(null, out var adapter);

        // Assert
        resolved.Should().BeFalse();
        adapter.Should().BeNull();
    }

    [Fact]
    public void TryResolve_SeveralInstalledAndNoneNamed_AnswersFalse()
    {
        // Arrange
        var catalog = CatalogWith(Adapter(), Adapter());

        // Act
        var resolved = catalog.TryResolve(null, out var adapter);

        // Assert
        resolved.Should().BeFalse();
        adapter.Should().BeNull();
    }

    [Fact]
    public void TryResolve_NamedEngine_AnswersTheAdapterThatSpeaksIt()
    {
        // Arrange
        var installed = Adapter();
        var catalog = CatalogWith(installed);
        catalog.Find("org.test.engine").Returns(installed);

        // Act
        var resolved = catalog.TryResolve("org.test.engine", out var adapter);

        // Assert
        resolved.Should().BeTrue();
        adapter.Should().BeSameAs(installed);
    }

    [Fact]
    public void TryResolve_UnknownEngineName_AnswersFalse()
    {
        // Arrange
        var catalog = CatalogWith(Adapter());
        catalog.Find(Arg.Any<string>()).Returns((IDatabaseAdapter?)null);

        // Act
        var resolved = catalog.TryResolve("org.test.absent", out var adapter);

        // Assert
        resolved.Should().BeFalse();
        adapter.Should().BeNull();
    }

    [Fact]
    public void TryResolve_OneInstalledAndNoneNamed_AnswersThatAdapter()
    {
        // Arrange
        var installed = Adapter();
        var catalog = CatalogWith(installed);

        // Act
        var resolved = catalog.TryResolve(null, out var adapter);

        // Assert
        resolved.Should().BeTrue();
        adapter.Should().BeSameAs(installed);
    }

    [Fact]
    public void Resolve_EmptyCatalog_StillReportsTheSameReason()
    {
        // Arrange — TryResolve must not have softened the message the issue quotes
        var catalog = CatalogWith();

        // Act
        var act = () => catalog.Resolve(null);

        // Assert
        act.Should().Throw<EngineSelectionException>()
            .WithMessage("No database engine is installed. Install an engine before using this connection.");
    }

    private static IAdapterCatalog CatalogWith(params IDatabaseAdapter[] adapters)
    {
        var catalog = Substitute.For<IAdapterCatalog>();
        catalog.All.Returns(adapters);
        return catalog;
    }

    private static IDatabaseAdapter Adapter() => Substitute.For<IDatabaseAdapter>();
}
