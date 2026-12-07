using DbClone.UI.Models.CatalogGraph;
using DbClone.UI.Services.GraphAnalysis;
using DbClone.UI.Services.GraphLayout;
using FluentAssertions;

namespace UI.Tests.CatalogGraph;

/// <summary>
/// Locks the reader's draft (refactor 24, D1/D2/D5) while the seed is still unregistered: what a page of places
/// becomes, what a page without them refuses to become, and which numbering the answer speaks. The seed enters no
/// contest in this state, so nothing here depends on the selector.
/// </summary>
public sealed class GraphReaderSeedTests
{
    /// <summary>Two settlements of four tables each, so a draft has to be sliced and the slice has to be honest.</summary>
    private static readonly (int Child, int Parent)[] TwoParts = [(1, 0), (2, 1), (3, 2), (5, 4), (6, 5), (7, 6)];

    [Fact]
    public void A_page_that_states_no_places_hands_the_contest_no_draft_at_all()
    {
        var (model, profile) = Shape();
        var places = new Dictionary<string, (double X, double Y)>();

        GraphReaderSeed.Place(model, profile, places).Should().BeNull();
    }

    [Fact]
    public void One_card_the_page_never_placed_refuses_the_whole_picture()
    {
        var (model, profile) = Shape();
        var places = Placed(model);
        places.Remove(model.Nodes[5].Id);

        GraphReaderSeed.Place(model, profile, places).Should().BeNull("a half-stated picture is not the reader's");
    }

    [Fact]
    public void A_cut_while_the_places_are_read_answers_with_no_draft()
    {
        var (model, profile) = Shape();

        // A page half read is a page with no places, so the run draws from its own starting points instead of
        // waiting for the reader to finish (refactor 27, D1).
        GraphReaderSeed.Place(model, profile, Placed(model), new CancellationToken(canceled: true))
            .Should().BeNull();
    }

    [Fact]
    public void The_picture_is_brought_inside_the_page_and_keeps_the_gaps_the_hand_left()
    {
        var (model, profile) = Shape();
        // A hand that dragged cards off-canvas states negative coordinates; the writers must never see them.
        var places = Shifted(Placed(model), -400, -250);

        var draft = GraphReaderSeed.Place(model, profile, places);

        draft.Should().NotBeNull();
        draft!.Name.Should().Be("reader");
        draft.Nodes.Select(card => card.NodeIndex).Should().Equal(Enumerable.Range(0, profile.NodeCount));
        draft.Nodes.Min(card => card.TopLeft.X).Should().Be(GraphPlacementConstants.Margin);
        draft.Nodes.Min(card => card.TopLeft.Y).Should().Be(GraphPlacementConstants.Margin);
        foreach (var card in draft.Nodes)
        {
            card.TopLeft.X.Should().BeGreaterThanOrEqualTo(GraphPlacementConstants.Margin);
            card.TopLeft.Y.Should().BeGreaterThanOrEqualTo(GraphPlacementConstants.Margin);
        }

        // Rule 4: nothing is pre-spread, so the gap the hand left between two cards is the gap that survives.
        var gap = draft.Nodes[1].TopLeft.X - draft.Nodes[0].TopLeft.X;
        var stated = places[model.Nodes[1].Id].X - places[model.Nodes[0].Id].X;
        gap.Should().BeApproximately(stated, 1e-9);
    }

    [Fact]
    public void A_card_is_as_wide_as_the_profile_says_and_not_as_wide_as_the_page_drew_it()
    {
        var (model, profile) = Shape(25, [.. Enumerable.Range(1, 24).Select(node => (node, 0))]);
        var words = GraphOriginWords.For(model.Origin.Kind);

        var draft = GraphReaderSeed.Place(model, profile, Placed(model));

        draft.Should().NotBeNull();
        // This hub is widened by the arrow ends it meets, and the page the reader dragged on can state a narrower
        // card — a chip thins a border, the profile never does.
        profile.Widths[0].Should().BeGreaterThan(GraphCard.WidthOf(model.Nodes[0], words));
        draft!.Nodes[0].Width.Should().Be(profile.Widths[0]);
        draft.Nodes.Select(card => card.Width).Should().Equal(profile.Widths);
        draft.Nodes.Select(card => card.Height).Should().OnlyContain(height => height == GraphCard.Height);
    }

    [Fact]
    public void A_place_naming_a_table_this_graph_does_not_hold_is_dropped()
    {
        var (model, profile) = Shape();
        var places = Placed(model);
        places[CatalogGraphFixture.TableId("test_schema", "t99_unlisted")] = (10, 10);

        var draft = GraphReaderSeed.Place(model, profile, places);

        // The join reads the graph's own references, so a place nothing names cannot move a card or add one.
        draft.Should().NotBeNull();
        draft!.Nodes.Should().HaveCount(profile.NodeCount);
        draft.Nodes.Select(card => (card.NodeIndex, card.TopLeft.X, card.TopLeft.Y)).Should()
            .Equal(GraphReaderSeed.Place(model, profile, Placed(model))!
                .Nodes.Select(card => (card.NodeIndex, card.TopLeft.X, card.TopLeft.Y)));
    }

    [Fact]
    public void The_same_places_answer_with_the_same_draft_whatever_order_they_were_stated_in()
    {
        var (model, profile) = Shape();
        var forward = Placed(model);
        var backward = forward.Reverse().ToDictionary(pair => pair.Key, pair => pair.Value);

        var first = GraphReaderSeed.Place(model, profile, forward);
        var second = GraphReaderSeed.Place(model, profile, backward);

        first.Should().NotBeNull();
        second.Should().NotBeNull();
        first!.Nodes.Select(card => (card.NodeIndex, card.TopLeft.X, card.TopLeft.Y, card.Width))
            .Should().Equal(second!.Nodes.Select(card => (card.NodeIndex, card.TopLeft.X, card.TopLeft.Y, card.Width)));
        first.Width.Should().Be(second.Width);
        first.Height.Should().Be(second.Height);
    }

    [Fact]
    public void Places_stated_to_two_decimals_come_back_as_the_same_places_the_page_reads()
    {
        var (model, profile) = Shape();
        // The saved page states its corners to the hundredth, and the shift the draft applies is one the page
        // re-reads at its own resolution: a drift past that would report a card nobody moved.
        var places = model.Nodes
            .Select((node, at) => (node.Id, X: 137.25 + (at * 251.75), Y: 88.5 + ((at % 3) * 133.25)))
            .ToDictionary(pair => pair.Id, pair => (X: pair.X, Y: pair.Y));

        var draft = GraphReaderSeed.Place(model, profile, places);

        draft.Should().NotBeNull();
        var left = places.Values.Min(place => place.X);
        var top = places.Values.Min(place => place.Y);
        foreach (var card in draft!.Nodes)
        {
            var stated = places[model.Nodes[card.NodeIndex].Id];
            Painted(card.TopLeft.X).Should().Be(Painted(Carried(stated.X, left)),
                $"the {card.NodeIndex}th card's x must not read as a hand move");
            Painted(card.TopLeft.Y).Should().Be(Painted(Carried(stated.Y, top)),
                $"the {card.NodeIndex}th card's y must not read as a hand move");
        }
    }

    [Fact]
    public void A_component_of_the_draft_answers_to_that_component_s_own_local_indexes()
    {
        // The picture is deliberately uneven: the two settlements sit far apart on different rows, and the only
        // wide card (22 characters) belongs to whole-graph node 4. A slice that took the picture's first four
        // cards instead of the component's own could reproduce neither the coordinates nor the widths below.
        var (model, profile) = Shape([10, 10, 10, 10, 22, 10, 10, 10], TwoParts);
        var places = new Dictionary<string, (double X, double Y)>
        {
            [model.Nodes[0].Id] = (100, 100),
            [model.Nodes[1].Id] = (200, 100),
            [model.Nodes[2].Id] = (300, 100),
            [model.Nodes[3].Id] = (400, 100),
            [model.Nodes[4].Id] = (900, 600),
            [model.Nodes[5].Id] = (1100, 640),
            [model.Nodes[6].Id] = (1300, 680),
            [model.Nodes[7].Id] = (1500, 720),
        };

        var draft = GraphReaderSeed.Place(model, profile, places);
        draft.Should().NotBeNull();

        // The second settlement is whole-graph nodes 4..7, and a draft is read positionally by the repair: local
        // row 0 has to be whole-graph node 4's card, not the fourth card of the picture.
        var sub = profile.Subgraph(1);
        sub.Nodes.Should().Equal(4, 5, 6, 7);
        profile.Widths[4].Should().BeGreaterThan(profile.Widths[0], "node 4 carries the only wide name");

        var part = GraphReaderSeed.Rebase(draft, sub);

        part.Should().NotBeNull();
        part!.Name.Should().Be("reader");
        part.Nodes.Select(card => card.NodeIndex).Should().Equal(0, 1, 2, 3);
        // Node 4 stood at (920, 620) once the whole picture was brought inside the margin; re-basing the
        // settlement to the margin is exactly (-800, -500), and the gaps the hand left inside it survive untouched.
        part.Nodes.Select(card => card.TopLeft).Should().Equal(
            new GraphPoint(120, 120), new GraphPoint(320, 160), new GraphPoint(520, 200), new GraphPoint(720, 240));
        part.Nodes.Select(card => card.Width).Should().Equal(sub.Profile.Widths);
        part.Nodes[0].Width.Should().Be(profile.Widths[4]);
        part.Nodes.Select(card => card.Height).Should().OnlyContain(height => height == GraphCard.Height);
    }

    [Fact]
    public void A_refused_picture_rebases_to_nothing_rather_than_to_an_empty_component()
    {
        var (model, profile) = Shape();

        GraphReaderSeed.Rebase(null, profile.Subgraph(0)).Should().BeNull();
    }

    [Fact]
    public void A_model_that_is_not_the_graph_the_profile_describes_is_refused()
    {
        var (model, _) = Shape();
        var (wider, bigger) = Shape(9, TwoParts);

        var act = () => GraphReaderSeed.Place(model, bigger, Placed(wider));

        act.Should().Throw<ArgumentException>("the join is only meaningful for the model the profile was built from");
    }

    private static (CatalogGraphModel Model, GraphLayoutProfile Profile) Shape() => Shape(8, TwoParts);

    private static (CatalogGraphModel Model, GraphLayoutProfile Profile) Shape(int count, (int Child, int Parent)[] edges) =>
        Shape([.. Enumerable.Repeat(10, count)], edges);

    private static (CatalogGraphModel Model, GraphLayoutProfile Profile) Shape(int[] nameLengths, (int Child, int Parent)[] edges)
    {
        var model = GraphAcceptanceCatalogs.Build(nameLengths, edges);

        return (model, GraphAcceptanceCatalogs.Profile(model));
    }

    /// <summary>The places a page would state for a model: cards on a 250 by 130 grid, two decimals and all.</summary>
    private static Dictionary<string, (double X, double Y)> Placed(CatalogGraphModel model) =>
        model.Nodes
            .Select((node, at) => (node.Id, X: 120.25 + ((at % 4) * 250.5), Y: 120.5 + ((at / 4) * 130.75)))
            .ToDictionary(pair => pair.Id, pair => (X: pair.X, Y: pair.Y));

    /// <summary>The same picture as the reader left it after dragging it off the canvas.</summary>
    private static Dictionary<string, (double X, double Y)> Shifted(
        IReadOnlyDictionary<string, (double X, double Y)> places, double dx, double dy) =>
        places.ToDictionary(pair => pair.Key, pair => (X: pair.Value.X + dx, Y: pair.Value.Y + dy));

    /// <summary>Where a card of the stated picture stands once its least edge is brought to the margin.</summary>
    private static double Carried(double stated, double least) =>
        (double)(((decimal)stated - (decimal)least) + (decimal)GraphPlacementConstants.Margin);

    /// <summary>
    /// The coordinate the way the page hands it back — <see cref="GraphStandingLayout"/>'s private
    /// <c>Painted</c> (L175-176) restated, because a test cannot call it: printed at one decimal.
    /// </summary>
    private static double Painted(double value) =>
        Math.Floor((Math.Round(value, 3, MidpointRounding.AwayFromZero) * 10) + 0.5) / 10;
}
