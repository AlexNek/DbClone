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
/// connection string still requires one — nothing can write text no engine can read. When several
/// engines are installed, the platform id the form holds selects the one that answers, so an export
/// is written by the engine the connection actually belongs to.
/// </summary>
public sealed class ConnectionTextServiceTests
{
    [Fact]
    public void WithNoEngine_TheBuildTimeAnswersAreEmpty()
    {
        // Arrange
        var service = new ConnectionTextService(EmptyCatalog());

        // Act / Assert
        service.GetDialect(null).Should().BeEmpty();
        service.GetSecurityOptions(null).Should().BeEmpty();
        service.GetDefaultFormatId(null).Should().BeEmpty();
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
        var act = () => service.ToSslMode("test-mode", null);

        // Assert
        act.Should().Throw<EngineSelectionException>();
    }

    [Fact]
    public void WithOneEngine_TheAnswersComeFromItsSyntaxRole()
    {
        // Arrange
        var adapter = Adapter("testdialect", ["test-mode-a", "test-mode-b"], "test-format");

        var service = new ConnectionTextService(CatalogWith(adapter));

        // Act / Assert
        service.GetDialect(null).Should().Be("testdialect");
        service.GetSecurityOptions(null).Should().Equal("test-mode-a", "test-mode-b");
        service.GetDefaultFormatId(null).Should().Be("test-format");
    }

    [Fact]
    public void WithTwoEngines_ThePlatformIdSelectsTheEngineThatAnswers()
    {
        // Arrange
        var first = Adapter("testdialect-a", ["a-mode"], "a-format");
        var second = Adapter("testdialect-b", ["b-mode"], "b-format");
        var catalog = CatalogWith(first, second);
        catalog.FindPlatformOwner("test-platform-a").Returns(first);

        var service = new ConnectionTextService(catalog);

        // Act / Assert — the platform's own engine answers every question, not the first installed
        service.GetDialect("test-platform-a").Should().Be("testdialect-a");
        service.GetSecurityOptions("test-platform-a").Should().Equal("a-mode");
        service.GetDefaultFormatId("test-platform-a").Should().Be("a-format");

        // Act
        service.ToSslMode("a-mode", "test-platform-a");

        // Assert — it is the hosting adapter's syntax that mapped the identifier
        first.Syntax.Received(1).ToSslMode("a-mode");
        second.Syntax.DidNotReceive().ToSslMode(Arg.Any<string>());
    }

    [Fact]
    public void WithTwoEngines_AnUnnamedQuestionIsStillReported()
    {
        // Arrange — nothing names an engine, so no single one can speak
        var catalog = CatalogWith(
            Adapter("testdialect-a", ["a-mode"], "a-format"),
            Adapter("testdialect-b", ["b-mode"], "b-format"));
        catalog.FindPlatformOwner(Arg.Any<string>()).Returns((IDatabaseAdapter?)null);

        var service = new ConnectionTextService(catalog);

        // Act
        var act = () => service.ToSslMode("test-mode", null);

        // Assert
        act.Should().Throw<EngineSelectionException>();
        service.GetDialect(null).Should().BeEmpty();
        service.GetDialect("test-platform-unclaimed").Should().BeEmpty();
    }

    private static IAdapterCatalog EmptyCatalog() => CatalogWith();

    private static IAdapterCatalog CatalogWith(params IDatabaseAdapter[] adapters)
    {
        var catalog = Substitute.For<IAdapterCatalog>();
        catalog.All.Returns(adapters);
        return catalog;
    }

    private static IDatabaseAdapter Adapter(
        string dialect,
        IReadOnlyList<string> securityOptions,
        string defaultFormatId)
    {
        var syntax = Substitute.For<IConnectionStringSyntax>();
        syntax.SecurityOptions.Returns(securityOptions);
        syntax.DefaultFormatId.Returns(defaultFormatId);

        var adapter = Substitute.For<IDatabaseAdapter>();
        adapter.Info.Returns(new AdapterInfo("org.test.adapter", dialect, "*", "1.0.0"));
        adapter.Syntax.Returns(syntax);
        return adapter;
    }
}
