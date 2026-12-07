using FluentAssertions;

namespace UI.Tests.CatalogGraph;

/// <summary>
/// Pins the two catalog-scale shapes the layout is measured on but never judges: what a reader cannot check by
/// eye at seventy-nine tables is the shape itself, so the counts a fixture summary states are asserted here. A
/// fixture whose edges drift from its own description fails here before it can be read as evidence.
/// </summary>
[Trait("Speed", "Fast")]
public sealed class GraphQualityFixturesTests
{
    private const int CatalogTables = 79;

    [Fact]
    public void The_clusters_shape_is_two_settlements_of_thirty_nine_tables_joined_by_three_relations()
    {
        var profile = GraphQualityFixtures.Profile(GraphQualityFixtures.Clusters);
        var firstSettlement = Enumerable.Range(0, 39).ToHashSet();

        profile.NodeCount.Should().Be(CatalogTables);
        profile.Edges.Should().HaveCount(79);
        profile.ComponentNodes.Select(component => component.Count).Should().BeEquivalentTo(new[] { 78, 1 },
            "the two settlements are joined to one another, so the profile sees one component and the untouched table");

        profile.Edges
            .Count(edge => firstSettlement.Contains(edge.Child) != firstSettlement.Contains(edge.Parent))
            .Should().Be(3, "the settlements are joined by three relations and no more");
        profile.Edges
            .Count(edge => edge.Child == 78 || edge.Parent == 78)
            .Should().Be(0, "the last table is the one no relation reaches");
    }

    [Fact]
    public void The_catalog_shape_is_the_reported_catalogs_graph()
    {
        var profile = GraphQualityFixtures.Profile(GraphQualityFixtures.Catalog);
        var ends = new int[profile.NodeCount];
        foreach (var (child, parent) in profile.Edges)
        {
            ends[child]++;
            ends[parent]++;
        }
        profile.NodeCount.Should().Be(CatalogTables);
        profile.Edges.Should().HaveCount(96);
        profile.Edges.Count(edge => edge.Child == edge.Parent).Should().Be(8, "eight tables reference themselves");
        ends.Max().Should().Be(27, "one table is the one the catalog is built around");
        ends.Count(value => value == 0).Should().Be(17, "seventeen tables no relation reaches");
    }

    [Fact]
    public void The_ring_shape_is_a_ring_of_seventy_eight_tables_with_one_chord()
    {
        var profile = GraphQualityFixtures.Profile(GraphQualityFixtures.Ring);
        var degree = new int[profile.NodeCount];
        foreach (var (child, parent) in profile.Edges)
        {
            degree[child]++;
            degree[parent]++;
        }

        profile.NodeCount.Should().Be(CatalogTables);
        profile.Edges.Should().HaveCount(79);
        profile.ComponentNodes.Select(component => component.Count).Should().BeEquivalentTo(new[] { 78, 1 });

        degree.Count(value => value == 3).Should().Be(2, "one chord leaves the ring's own two tables with a third relation");
        degree.Count(value => value == 2).Should().Be(76, "the rest of the ring is joined to its two neighbours and nothing else");
        degree[78].Should().Be(0, "the last table is the one no relation reaches");
    }

    [Fact]
    public void The_wide_fan_shape_is_the_readers_two_schema_catalog_with_one_hub()
    {
        var model = GraphQualityFixtures.WideFanModel();
        var profile = GraphQualityFixtures.WideFanProfile();
        var ends = new int[profile.NodeCount];
        foreach (var (child, parent) in profile.Edges)
        {
            ends[child]++;
            ends[parent]++;
        }

        profile.NodeCount.Should().Be(55, "the reader's picture has fifty-five tables");
        profile.Edges.Should().HaveCount(76, "the catalog states seventy-six constraints");
        profile.Edges.Count(edge => edge.Child == edge.Parent).Should().Be(1, "one table references itself");
        ends.Max().Should().Be(30, "one table carries the thirty relation ends the fan is widened for");
        ends.Count(value => value == 0).Should().Be(8, "eight tables no relation reaches");

        ends[GraphQualityFixtures.WideFanHub].Should().Be(30, "the hub is the table with the thirty ends");
        profile.Edges.Count(edge => edge.Parent == GraphQualityFixtures.WideFanHub && edge.Child != edge.Parent)
            .Should().Be(29, "twenty-nine relations point at the hub");
        profile.Edges
            .Where(edge => edge.Parent == GraphQualityFixtures.WideFanHub && edge.Child != edge.Parent)
            .Select(edge => edge.Child).Distinct().Should().HaveCount(29,
                "they come from twenty-nine distinct tables, so the fan is a spread of partners and not one table repeated");

        model.TableCount.Should().Be(55, "the shape's own count is what the analyzer reports");
        model.RelationCount.Should().Be(76, "the register's total is the shape's relation count");
    }

    [Fact]
    public void The_wide_fan_shape_splits_its_tables_across_two_schemas()
    {
        var model = GraphQualityFixtures.WideFanModel();
        var schemas = model.Nodes.Select(node => node.Schema).ToArray();

        schemas.Should().OnlyContain(schema => schema == GraphQualityFixtures.WideFanSchemaA
                                               || schema == GraphQualityFixtures.WideFanSchemaB,
            "the shape states two schemas and no third");
        schemas.Count(schema => schema == GraphQualityFixtures.WideFanSchemaA).Should().Be(1,
            "one table is the schema the rest are joined across");
        schemas.Count(schema => schema == GraphQualityFixtures.WideFanSchemaB).Should().Be(54,
            "the other fifty-four tables share the second schema");

        model.Nodes.Select(node => node.Id).Distinct().Should().HaveCount(55,
            "the two-schema split makes every reference unique");
    }

    /// <summary>
    /// The hand-place table is an input the seed refuses whole if one card is missing, so its coverage is pinned
    /// here rather than discovered by a Slow probe that arrives at the dictionary after its own initializer.
    /// </summary>
    [Fact]
    public void The_wide_fan_hand_places_state_a_place_for_every_card_of_the_shape()
    {
        var model = GraphQualityFixtures.WideFanModel();
        var stated = WideFanHandPlaces.Places;

        WideFanHandPlaces.StatedPlaces.Should().HaveCount(GraphQualityFixtures.WideFanCount,
            "the page states a place for all fifty-five cards, the seven it never moved included");
        WideFanHandPlaces.StatedPlaces.Select(place => place.Node).Should().BeEquivalentTo(
            Enumerable.Range(0, GraphQualityFixtures.WideFanCount),
            "the transcription is re-keyed index for index, so every node appears exactly once");
        WideFanHandPlaces.StatedPlaces.Should().OnlyContain(place =>
            double.IsFinite(place.X) && double.IsFinite(place.Y) && place.X >= 0 && place.Y >= 0,
            "a painted top-left corner is a finite non-negative coordinate");

        stated.Should().HaveCount(GraphQualityFixtures.WideFanCount,
            "one unplaced card makes the seed refuse the whole picture, so the table has to be complete");
        stated.Keys.Should().BeEquivalentTo(model.Nodes.Select(node => node.Id),
            "the keys are the shape's own references and nothing else");
    }
}
