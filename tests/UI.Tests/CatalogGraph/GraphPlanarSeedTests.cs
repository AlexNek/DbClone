using DbClone.UI.Services.GraphLayout;
using FluentAssertions;
using Xunit.Abstractions;

namespace UI.Tests.CatalogGraph;

/// <summary>Locks the planar spreading and the planar draft (refactor 21, D5 and D1; the seed is not registered, see the checklist).</summary>
public sealed class GraphPlanarSeedTests(ITestOutputHelper output)
{
    [Fact]
    public void Spreading_the_invoice_matcher_never_creates_a_crossing_and_ends_without_stacked_cards()
    {
        var profile = GraphAcceptanceCatalogs.Profile(GraphAcceptanceCatalogs.InvoiceMatcher());
        var component = Enumerable.Range(0, profile.ComponentNodes.Count).OrderByDescending(at => profile.ComponentNodes[at].Count).First();
        var graph = GraphPlanarInput.From(profile, component)!;
        var widths = graph.Nodes.Select(node => profile.Widths[node]).ToArray();
        var start = GraphPlanarDrawing.Draw(graph, widths)!;
        GraphPlanarCrossings.Count(graph.Adjacency, start).Should().Be(0);

        var iterations = 0;
        var worst = 0;
        var spread = GraphPlanarSpreader.Spread(graph, start, widths, positions =>
        {
            iterations++;
            worst = Math.Max(worst, GraphPlanarCrossings.Count(graph.Adjacency, positions));
        });

        var rules = new GraphPlanarSpreadRules(Edges(graph), widths.Select(width => width / 2).ToArray());
        var crowded = rules.Crowded(spread.Select(point => point.X).ToArray(), spread.Select(point => point.Y).ToArray()).ToArray();
        output.WriteLine($"component of {graph.Count} tables, {graph.EdgeCount} relations, {iterations} iterations");
        output.WriteLine($"extent {spread.Max(point => point.X) - spread.Min(point => point.X):0} x {spread.Max(point => point.Y) - spread.Min(point => point.Y):0}");
        output.WriteLine($"cards nearer a card or a line than the rules allow: {crowded.Length}");
        worst.Should().Be(0, "no step of the pass may create a crossing");
        Overlaps(spread, widths).Should().Be(0, "no card may stand on another");
        crowded.Should().BeEmpty("no line may run behind a card it does not join");
    }

    [Fact]
    public void The_invoice_matcher_receives_a_planar_draft_with_every_card_placed()
    {
        var profile = GraphAcceptanceCatalogs.Profile(GraphAcceptanceCatalogs.InvoiceMatcher());

        var draft = GraphPlanarSeed.Place(profile);

        draft.Should().NotBeNull();
        draft!.Name.Should().Be("planar");
        draft.Nodes.Should().HaveCount(profile.NodeCount);
    }

    [Fact]
    public void A_component_with_no_planar_drawing_takes_no_planar_draft()
    {
        // K3,3 cannot be drawn without a crossing, so no component is drawn from an embedding.
        var edges = new List<(int Child, int Parent)>();
        for (var child = 0; child < 3; child++)
        {
            for (var parent = 3; parent < 6; parent++)
            {
                edges.Add((child, parent));
            }
        }

        var profile = GraphQualityFixtures.Profile(6, edges);

        GraphPlanarSeed.Place(profile).Should().BeNull();
        GraphPlanarSeed.CountNonPlanar(profile).Should().Be(1);
    }

    private static List<(int A, int B)> Edges(GraphPlanarGraph graph)
    {
        var edges = new List<(int A, int B)>();
        for (var a = 0; a < graph.Count; a++)
        {
            edges.AddRange(graph.Adjacency[a].Where(b => b > a).Select(b => (a, b)));
        }

        return edges;
    }

    private static int Overlaps(GraphPoint[] centres, double[] widths)
    {
        var count = 0;
        for (var i = 0; i < centres.Length; i++)
        {
            for (var j = i + 1; j < centres.Length; j++)
            {
                if (Math.Abs(centres[i].X - centres[j].X) < (widths[i] + widths[j]) / 2
                    && Math.Abs(centres[i].Y - centres[j].Y) < GraphCard.Height)
                {
                    count++;
                }
            }
        }

        return count;
    }
}
