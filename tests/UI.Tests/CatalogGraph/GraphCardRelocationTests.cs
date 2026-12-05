using DbClone.UI.Services.GraphLayout;
using FluentAssertions;

namespace UI.Tests.CatalogGraph;

/// <summary>
/// The relocation pass: a table on a crossing is carried across the picture to a place where its relations cross
/// fewer others, and only a complete valid layout is ever kept.
/// </summary>
[Trait("Speed", "Slow")]
public sealed class GraphCardRelocationTests
{
    private static readonly GraphLayoutValidator Validator = new();

    /// <summary>
    /// The main component of a reported catalog whose nudged picture still crossed ten times where a reader,
    /// dragging thirteen cards, drew it with none.
    /// </summary>
    private static readonly (int Child, int Parent)[] Reported =
    [
        (1, 4), (1, 13), (1, 15), (2, 7), (4, 19), (5, 7), (8, 9), (9, 27), (12, 27), (13, 12), (13, 19), (14, 22),
        (15, 14), (15, 19), (16, 17), (16, 19), (17, 13), (17, 15), (17, 19), (19, 12), (19, 14), (19, 27), (20, 19),
        (23, 22), (24, 24), (25, 19), (26, 7), (26, 27),
    ];

    [Fact]
    public void Tables_on_crossings_are_carried_to_places_that_cross_less_and_the_picture_stays_valid()
    {
        // Arrange: the clustered arrangement of the reported catalog, repaired, then nudged by the crossing passes.
        var profile = MainComponent();
        var budget = new GraphEvaluationBudget(GraphSearchBudget.MaximumGeometryEvaluations);
        var draft = GraphClusteredSeed.Place(profile, default, budget, null)!;
        var repair = new GraphLayoutRepair();
        var repaired = repair.Repair(draft, profile, budget, hunt: false);
        repaired.IsSuccess.Should().BeTrue();
        var nudged = repair.BeautifyCrossings(repair.ReduceCrossingsByMoving(repaired.Candidate!, profile, budget), profile, budget);
        nudged.CrossingCount.Should().BeGreaterThan(0, "the nudges alone leave the crossings a reader removes by moving cards");

        // Act
        var relocated = new GraphCardRelocation().Relocate(nudged, profile, budget);

        // Assert
        relocated.CrossingCount.Should().BeLessThan(
            nudged.CrossingCount,
            "carrying a table across the picture removes crossings the step-sized nudges cannot");
        relocated.Routes.Should().HaveCount(profile.Edges.Count);
        GraphLayoutScore.MeasureHiddenRelations(profile, relocated.Layout.Nodes, relocated.Routes).Should().Be(0);
        AssertValid(relocated, profile);
        AssertNoCardsOverlap(relocated.Layout.Nodes);
    }

    [Fact]
    public void A_layout_without_crossings_is_returned_as_it_was()
    {
        var profile = GraphLayoutProfile.Create([100, 100, 100], [(1, 0), (2, 0)]);
        var nodes = new NodePlacement[]
        {
            new(0, new GraphPoint(200, 0), 100, GraphCard.Height),
            new(1, new GraphPoint(0, 200), 100, GraphCard.Height),
            new(2, new GraphPoint(400, 200), 100, GraphCard.Height),
        };
        var candidate = new GraphLayoutRepair(0).Repair(new GraphDraftLayout("fork", nodes, 500, 240), profile, new GraphEvaluationBudget(2000), hunt: false).Candidate!;
        candidate.CrossingCount.Should().Be(0);

        new GraphCardRelocation().Relocate(candidate, profile, new GraphEvaluationBudget(2000)).Should().BeSameAs(candidate);
    }

    [Fact]
    public void A_complete_improvement_is_reported_before_cancellation_interrupts_the_next_trial()
    {
        // Arrange: the wide force arrangement of a hub crosses several of its spokes.
        var profile = GraphQualityFixtures.Profile("hub");
        var wide = GraphDraftSeeds.Generate(profile, default, 5, clustering: false).Single(seed => seed.Name == "force-wide");
        var candidate = new GraphLayoutRepair().Repair(wide, profile, new GraphEvaluationBudget(20_000), hunt: false).Candidate!;
        candidate.CrossingCount.Should().BeGreaterThan(0);
        using var stop = new CancellationTokenSource();
        GraphLayoutCandidate? retained = null;

        // Act: cancellation is deterministic, triggered by the first validated improvement, not a timer.
        Action action = () => new GraphCardRelocation().Relocate(candidate, profile, new GraphEvaluationBudget(50_000),
            stop.Token, improved => { retained = improved; stop.Cancel(); });

        // Assert
        action.Should().Throw<OperationCanceledException>();
        retained.Should().NotBeNull();
        retained!.CrossingCount.Should().BeLessThan(candidate.CrossingCount);
        AssertValid(retained, profile);
    }

    private static GraphLayoutProfile MainComponent()
    {
        var full = GraphQualityFixtures.Profile(28, Reported);
        var main = Enumerable.Range(0, full.ComponentNodes.Count).MaxBy(component => full.ComponentNodes[component].Count);
        return full.Subgraph(main).Profile;
    }

    private static void AssertValid(GraphLayoutCandidate candidate, GraphLayoutProfile profile)
    {
        var validity = Validator.Validate(
            candidate.Layout.Nodes,
            candidate.Routes,
            profile.Edges.Select(edge => new GraphEdgeEndpoints(edge.Child, edge.Parent)).ToArray());
        validity.IsValid.Should().BeTrue(string.Join(", ", validity.Failures.Select(failure => $"{failure.EdgeIndex}:{failure.Kind}")));
    }

    private static void AssertNoCardsOverlap(IReadOnlyList<NodePlacement> nodes)
    {
        for (var a = 0; a < nodes.Count; a++)
        {
            for (var b = a + 1; b < nodes.Count; b++)
            {
                var (p, q) = (nodes[a], nodes[b]);
                (p.TopLeft.X < q.Right && q.TopLeft.X < p.Right && p.TopLeft.Y < q.Bottom && q.TopLeft.Y < p.Bottom)
                    .Should().BeFalse($"cards {p.NodeIndex} and {q.NodeIndex} must not overlap");
            }
        }
    }
}
