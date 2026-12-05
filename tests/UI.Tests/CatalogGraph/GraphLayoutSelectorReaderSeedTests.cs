using DbClone.UI.Models.CatalogGraph;
using DbClone.UI.Services.GraphLayout;
using FluentAssertions;

namespace UI.Tests.CatalogGraph;

/// <summary>
/// Locks what registering the reader's draft changed in the contest (refactor 24, D4): the shape he left joins
/// the list first, it keeps its place when nothing scores better and loses the moment something does, and a run
/// with no stated places is the run this selector made before. The last-resort picture is covered too, because
/// that path reads the seed list by position and was the reason the draft is prepended after the clamp.
/// </summary>
public sealed class GraphLayoutSelectorReaderSeedTests
{
    private const double Height = 40;

    [Fact]
    public void A_stated_picture_joins_the_contest_and_is_reported_first()
    {
        var profile = Hub(5);

        var outcome = new GraphLayoutSelector().Select(profile, reader: AsReader(GraphRankedSeed.Place(profile)));

        outcome.IsSuccess.Should().BeTrue();
        outcome.Reports.First().Name.Should().Be(GraphReaderSeed.SeedName, "his shape stands at the head of the list, so its report stands first");
        outcome.Reports.Skip(1).First().Name.Should().Be("ranked", "the generated shapes keep their order behind his");
        outcome.Reports.Should().ContainSingle(report => report.Name == GraphReaderSeed.SeedName);
    }

    [Fact]
    public void A_generated_shape_that_scores_better_still_beats_the_readers_picture()
    {
        var profile = Chain(6);
        // The ranked arrangement turned upside down: the same cards, every relation drawn up the page. It is
        // judged like any other applicant, so merit rather than authorship decides the picture.
        var ranked = GraphRankedSeed.Place(profile);
        var upside = ranked.Nodes
            .Select(card => card with { TopLeft = new GraphPoint(card.TopLeft.X, ranked.Height - card.Bottom) })
            .ToArray();
        var reader = new GraphDraftLayout(GraphReaderSeed.SeedName, upside, ranked.Width, ranked.Height);

        var outcome = new GraphLayoutSelector().Select(profile, reader: reader);

        outcome.IsSuccess.Should().BeTrue();
        var his = outcome.Reports.Single(report => report.Name == GraphReaderSeed.SeedName);
        var winner = outcome.Reports.Single(report => report.Won);
        winner.Name.Should().Be("ranked", "the reader's picture buys a place in the contest, never the win");
        his.IsValid.Should().BeTrue("his drawing is judged on its routes and not thrown out unread");
        his.Score!.Value.CompareTo(winner.Score!.Value).Should().BeGreaterThan(0);
    }

    [Fact]
    public void An_equal_score_is_settled_for_the_reader()
    {
        var profile = Chain(6);
        // Precondition the claim rests on: this shape wins today's contest on merit, from the head of the list.
        new GraphLayoutSelector().Select(profile).Reports.Single(report => report.Won).Name.Should().Be("ranked");

        // The identical geometry, named as the reader's: every measured key comes out the same, so only the
        // seed's position can separate the two candidates (plan D4).
        var outcome = new GraphLayoutSelector().Select(profile, reader: AsReader(GraphRankedSeed.Place(profile)));

        var winner = outcome.Reports.Single(report => report.Won);
        winner.Name.Should().Be(GraphReaderSeed.SeedName);
        var his = outcome.Reports.Single(report => report.Name == "ranked");
        var wonScore = winner.Score!.Value;
        var hisScore = his.Score!.Value;
        wonScore.SeedOrdinal.Should().Be(0);
        hisScore.SeedOrdinal.Should().BeGreaterThan(wonScore.SeedOrdinal);
        var rebased = hisScore with { SeedOrdinal = wonScore.SeedOrdinal };
        rebased.Should().Be(wonScore, "the two candidates differ in their position and in nothing else");
    }

    [Fact]
    public void A_page_that_states_nothing_hands_the_contest_the_shapes_it_always_handed()
    {
        var profile = Hub(5);

        var outcome = new GraphLayoutSelector().Select(profile);

        outcome.Reports.Select(report => report.Name).Should()
            .Equal(GraphDraftSeeds.Generate(profile).Select(draft => draft.Name),
                "the seed list stays the generated shapes, in the order they are made in");
        outcome.Reports.Should().NotContain(report => report.Name == GraphReaderSeed.SeedName);
    }

    [Fact]
    public void The_last_resort_picture_keeps_the_readers_shape_when_it_came_nearest()
    {
        var profile = Hub(6);

        // A budget of three evaluations routes nothing, so every applicant is refused and the fallback names the
        // shape it drew the straight strokes in.
        var withReader = new GraphLayoutSelector().Select(profile, new GraphEvaluationBudget(3), reader: AsReader(GraphRankedSeed.Place(profile)));
        var without = new GraphLayoutSelector().Select(profile, new GraphEvaluationBudget(3));

        withReader.IsRough.Should().BeTrue();
        withReader.Best!.Name.Should().Be($"rough-{GraphReaderSeed.SeedName}",
            "the carried draft is the only copy of the reader's shape: a profile cannot rebuild it");
        without.Best!.Name.Should().Be("rough-ranked", "a generated shape is still rebuilt by its position in the list");
    }

    [Fact]
    public void A_component_of_one_card_is_drawn_from_the_readers_draft()
    {
        // Two tables no relation reaches: each component holds a single card, and the contest is cut to the head
        // of its seed list (selector L343). With the reader's draft first, that head is his.
        var (model, profile) = Isolated(2);
        var places = new Dictionary<string, (double X, double Y)>
        {
            [model.Nodes[0].Id] = (500, 300),
            [model.Nodes[1].Id] = (900, 750),
        };
        var reader = GraphReaderSeed.Place(model, profile, places);

        var outcome = new GraphLayoutSelector().Select(profile, reader: reader);
        var alone = new GraphLayoutSelector().Select(profile);

        reader.Should().NotBeNull();
        outcome.IsSuccess.Should().BeTrue();
        outcome.Reports.Select(report => report.Name).Should().Equal(GraphReaderSeed.SeedName, GraphReaderSeed.SeedName);
        outcome.Reports.Select(report => report.Component).Should().Equal(0, 1);
        alone.Reports.Select(report => report.Name).Should().Equal("ranked", "ranked");
    }

    [Fact]
    public void A_whole_picture_of_one_stated_card_becomes_the_readers_arrangement()
    {
        var (model, profile) = Isolated(1);
        var places = new Dictionary<string, (double X, double Y)> { [model.Nodes[0].Id] = (500, 300) };

        var outcome = new GraphLayoutSelector().Select(profile, reader: GraphReaderSeed.Place(model, profile, places));
        var alone = new GraphLayoutSelector().Select(profile);

        // One component is named by the seed that won it, so the arrangement says the picture came from him.
        outcome.Best!.Name.Should().Be(GraphReaderSeed.SeedName);
        alone.Best!.Name.Should().Be("ranked");
        // His corner is brought inside the page instead of being painted off it: the margin rule, not the raw pixel.
        outcome.Best.Layout.Nodes[0].TopLeft.Should().Be(new GraphPoint(GraphPlacementConstants.Margin, GraphPlacementConstants.Margin));
    }

    /// <summary>The reader's name for a shape the engine also knows how to make.</summary>
    /// <param name="draft">The generated draft whose geometry is claimed.</param>
    /// <returns>The same cards, named as the reader's.</returns>
    private static GraphDraftLayout AsReader(GraphDraftLayout draft) => draft with { Name = GraphReaderSeed.SeedName };

    private static (CatalogGraphModel Model, GraphLayoutProfile Profile) Isolated(int tables)
    {
        var model = GraphAcceptanceCatalogs.Build([.. Enumerable.Repeat(10, tables)], []);

        return (model, GraphAcceptanceCatalogs.Profile(model));
    }

    private static GraphLayoutProfile Hub(int satellites)
    {
        var edges = Enumerable.Range(1, satellites).Select(node => (node, 0)).ToArray();
        var widths = Enumerable.Range(0, satellites + 1)
            .Select(node => Math.Max(72.0 + ((node * 13) % 90), GraphPortAssigner.MinimumWidth(node == 0 ? satellites : 1, Height)))
            .ToArray();

        return GraphLayoutProfile.Create(widths, edges);
    }

    private static GraphLayoutProfile Chain(int count)
    {
        var edges = Enumerable.Range(1, count - 1).Select(node => (node, node - 1)).ToArray();
        var widths = Enumerable.Range(0, count)
            .Select(node => Math.Max(72.0 + ((node * 13) % 90), GraphPortAssigner.MinimumWidth(2, Height)))
            .ToArray();

        return GraphLayoutProfile.Create(widths, edges);
    }
}
