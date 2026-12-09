using DbAdapter.Definitions;

using DbClone.Application.Adapters;
using DbClone.Application.Exceptions;
using DbClone.Application.Services;

using FluentAssertions;

using NSubstitute;

namespace Application.Tests.Services;

/// <summary>
/// The connection-text answers a window asks while it is being built must not require an engine:
/// a missing engine is a state the screen states, not a fault the window dies of. Writing a
/// connection string still requires one — nothing can write text no engine can read.
/// </summary>
public sealed class ConnectionTextServiceTests
{
    [Fact]
    public void WithNoEngine_TheBuildTimeAnswersAreEmpty()
    {
        // Arrange
        var service = new ConnectionTextService(EmptyCatalog());

        // Act / Assert
        service.Dialect.Should().BeEmpty();
        service.SecurityOptions.Should().BeEmpty();
        service.DefaultFormatId.Should().BeEmpty();
    }

    [Fact]
    public void WithNoEngine_ParsingAnswersFalseInsteadOfThrowing()
    {
        // Arrange
        var service = new ConnectionTextService(EmptyCatalog());

        // Act
        var allFormats = service.TryParse("Host=test.example.com;Database=testdb", out _);
        var keyValue = service.TryParseKeyValue("Host=test.example.com", out _);

        // Assert
        allFormats.Should().BeFalse();
        keyValue.Should().BeFalse();
    }

    [Fact]
    public void WithNoEngine_WritingAConnectionStringStillRequiresOne()
    {
        // Arrange
        var service = new ConnectionTextService(EmptyCatalog());

        // Act
        var act = () => service.ToSslMode("test-mode");

        // Assert
        act.Should().Throw<EngineSelectionException>();
    }

    [Fact]
    public void WithOneEngine_TheAnswersComeFromItsSyntaxRole()
    {
        // Arrange
        var syntax = Substitute.For<IConnectionStringSyntax>();
        syntax.SecurityOptions.Returns(["test-mode-a", "test-mode-b"]);
        syntax.DefaultFormatId.Returns("test-format");

        var adapter = Substitute.For<IDatabaseAdapter>();
        adapter.Info.Returns(new AdapterInfo("org.test.adapter", "testdialect", "*", "1.0.0"));
        adapter.Syntax.Returns(syntax);

        var service = new ConnectionTextService(CatalogWith(adapter));

        // Act / Assert
        service.Dialect.Should().Be("testdialect");
        service.SecurityOptions.Should().Equal("test-mode-a", "test-mode-b");
        service.DefaultFormatId.Should().Be("test-format");
    }

    private static IAdapterCatalog EmptyCatalog() => CatalogWith();

    private static IAdapterCatalog CatalogWith(params IDatabaseAdapter[] adapters)
    {
        var catalog = Substitute.For<IAdapterCatalog>();
        catalog.All.Returns(adapters);
        return catalog;
    }
}
