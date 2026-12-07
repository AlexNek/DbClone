using System.Reflection;

using DbClone.UI.Services.GraphLayout;

using Xunit.Abstractions;

namespace UI.Tests.CatalogGraph;

/// <summary>
/// Refactor 26's opening measurements, taken before any design sentence claims a number. The clustered start
/// layout the engine already contains is the best start the wide-fan has been given — and the request still ends
/// rough. These facts say which guard answers for which component, what each seed answers when it is repaired
/// over the whole graph and over its own component, which relations a full repair still refuses and what those
/// refusals actually are.
/// </summary>
/// <remarks>
/// They report and never judge. Nothing here changes a bound, a guard or a seed selector: the private phases of
/// <see cref="GraphClusterDetector"/> and <see cref="GraphClusteredSeed"/> are read through reflection precisely
/// so that production code stays exactly as it is while the numbers are taken.
/// </remarks>
[Collection("Graph quality characterization")]
[Trait("Speed", "Slow")]
public sealed class WideFanClusterProbeTests(ITestOutputHelper output)
{
    private static readonly Type Detector = typeof(GraphLayoutProfile).Assembly.GetType(
        "DbClone.UI.Services.GraphLayout.GraphClusterDetector")!;

    private static readonly Type Seed = typeof(GraphLayoutProfile).Assembly.GetType(
        "DbClone.UI.Services.GraphLayout.GraphClusteredSeed")!;

    [Theory]
    [InlineData("wide-fan")]
    [InlineData("catalog")]
    [InlineData("hub")]
    [InlineData("components")]
    [InlineData("dense")]
    public void Every_component_states_its_guard_verdict_and_what_the_refused_split_would_draw(string fixture)
    {
        var profile = fixture == "wide-fan" ? GraphQualityFixtures.WideFanProfile() : GraphQualityFixtures.Profile(fixture);
        output.WriteLine($"{fixture}: {profile.NodeCount} tables, {profile.Edges.Count} relations, "
            + $"{profile.ComponentNodes.Count} components; guards {GraphSearchBudget.MinimumClusteredComponent} tables, "
            + $"modularity {GraphSearchBudget.MinimumClusterModularity:0.00}, cluster of "
            + $"{GraphSearchBudget.MinimumClusterSize}, at most {GraphSearchBudget.MaximumClusteredClusters} clusters");

        var locals = new List<GraphLocalLayout>();
        var guardLifted = false;

        for (var component = 0; component < profile.ComponentNodes.Count; component++)
        {
            var sub = profile.Subgraph(component);
            var localIndexes = Enumerable.Range(0, sub.Profile.NodeCount).ToArray();
            var localEdges = Enumerable.Range(0, sub.Edges.Count).ToArray();
            var clustering = GraphClusterDetector.Detect(sub.Profile, localIndexes, localEdges);
            var admitted = clustering is not null;
            var drawn = clustering is null ? null : Place(sub, clustering);
            var measure = Measure(sub);

            if (sub.Profile.NodeCount >= GraphSearchBudget.MinimumClusteredComponent)
            {
                output.WriteLine($"{fixture} component {component} ({sub.Profile.NodeCount} tables): "
                    + (admitted
                        ? $"admitted - {clustering!.Members.Count} clusters of {string.Join("/", clustering.Members.Select(m => m.Count))}"
                        : Verdict(sub))
                    + $", modularity {measure.Modularity:0.000} then {measure.FinalModularity:0.000}; "
                    + $"the clustered placement answers {(drawn is null ? "nothing" : $"a {drawn.Width:0} x {drawn.Height:0} box")}");
            }

            if (drawn is not null)
            {
                locals.Add(drawn);
                continue;
            }

            locals.Add(GraphClusteredSeed.RankedLocal(profile, component));

            if (clustering is null && ForcedClustering(sub) is { } forced && Place(sub, forced) is { } lifted)
            {
                guardLifted = true;
                locals[^1] = lifted;
                output.WriteLine($"{fixture} component {component}: with the guard lifted the placement does answer "
                    + $"({lifted.Width:0} x {lifted.Height:0}), so it is drawn and repaired below");
            }
        }

        if (!guardLifted)
        {
            output.WriteLine($"{fixture}: nothing to lift - no component is both refused by the guard and placeable without it");
            return;
        }

        Report(fixture, "clustered-with-the-guard-lifted", GraphComponentPacker.Pack("clustered", profile, locals), profile);
    }

    [Fact]
    public void The_wide_fan_contest_names_every_seed_every_component_was_handed()
    {
        var outcome = new GraphLayoutSelector().Select(
            GraphQualityFixtures.WideFanProfile(), timeLimit: TimeSpan.FromSeconds(20));

        foreach (var report in outcome.Reports)
        {
            output.WriteLine($"wide-fan component {report.Component} seed {report.Name}: valid {report.IsValid}, "
                + $"won {report.Won}, {report.Failures.Count} failures, "
                + $"budgets [{string.Join("/", report.ExhaustedBudgets)}], evaluations {report.GeometryEvaluations}");
        }

        output.WriteLine($"wide-fan contest: rough {outcome.IsRough}, degraded {outcome.IsDegraded}, "
            + $"arrangement {outcome.Best?.Name ?? "none"}");
    }

    /// <summary>
    /// The decisive arm: every seed the whole wide-fan is actually handed, each probed and then repaired over
    /// the whole graph with the selector's own budgets. Does the clustered start layout answer a hub-dominated
    /// catalog, or does it fail the same way the other five do.
    /// </summary>
    [Fact]
    public void Each_seed_the_whole_wide_fan_is_handed_is_probed_and_repaired_over_the_whole_graph()
    {
        var profile = GraphQualityFixtures.WideFanProfile();

        foreach (var draft in Drafts(profile))
        {
            Report("wide-fan", draft.Name, draft, profile);
        }
    }

    /// <summary>
    /// The same contest the shipped selector runs, opened up: the wide-fan's largest component on its own, the seed
    /// list it is actually handed, and what each answers repaired over that component alone. The selector solves
    /// one component at a time, so this is the arm that says whether the clustered start is reached inside the request.
    /// </summary>
    [Fact]
    public void The_wide_fans_largest_component_states_the_seeds_it_is_handed_and_their_answers()
    {
        var whole = GraphQualityFixtures.WideFanProfile();
        var component = Enumerable.Range(0, whole.ComponentNodes.Count).MaxBy(at => whole.ComponentNodes[at].Count);
        var sub = whole.Subgraph(component);

        foreach (var draft in Drafts(sub.Profile))
        {
            var budget = new GraphEvaluationBudget(GraphSearchBudget.MaximumGeometryEvaluations);
            var outcome = new GraphLayoutRepair(GraphSearchBudget.MaximumRepairRounds)
                .Repair(draft, sub.Profile, budget, default, hunt: false);

            var finished = outcome.Candidate;
            output.WriteLine($"wide-fan component {component} seed {draft.Name}: complete {outcome.IsSuccess}, "
                + $"{outcome.Failures.Count} refused, evaluations {budget.Used}, "
                + $"draft box {draft.Width:0} x {draft.Height:0}"
                + (finished is null ? string.Empty
                    : $", answered box {finished.Layout.Width:0} x {finished.Layout.Height:0}, "
                        + $"{finished.CrossingCount} crossings, {finished.Moves} moves, {finished.Expansions} expansions"));
        }
    }

    /// <summary>
    /// What the refused relations actually are. Every relation but a self-reference has exactly one candidate -
    /// its own straight chord - so a refusal is either a card standing on that chord or something about the ports
    /// at its ends. Each refused relation is therefore checked twice: against the cards alone, with no other stroke
    /// reserved, and against the picture as the router sees it. Which of the two refuses it names the rule to change.
    /// </summary>
    [Fact]
    public void The_clustered_start_states_why_a_refused_relations_chord_is_not_admissible()
    {
        var profile = GraphQualityFixtures.WideFanProfile();
        var clustered = Drafts(profile).Single(draft => draft.Name == "clustered");
        var nodes = GraphPlacementState.From(clustered, profile).Assemble("clustered").Nodes;
        var ports = GraphPortAssigner.Assign(nodes, profile.Edges);
        var model = GraphQualityFixtures.WideFanModel();
        var validator = new GraphLayoutValidator();
        var noStrokes = Array.Empty<GraphFlatRoute>();

        var ends = new int[profile.NodeCount];
        foreach (var (child, parent) in profile.Edges)
        {
            ends[child]++;
            ends[parent]++;
        }

        output.WriteLine($"wide-fan clustered draft {clustered.Width:0} x {clustered.Height:0}: "
            + $"ports complete {ports.IsComplete}, port failures {ports.Failures.Count}");

        var chords = 0;
        for (var edge = 0; edge < profile.Edges.Count; edge++)
        {
            var (child, parent) = profile.Edges[edge];
            if (child == parent || ports.Ends[edge] is not { } pair)
            {
                continue;
            }

            var route = new EdgeRoute(
                edge,
                GraphNonOrthogonalRouter.ShapeOf(profile, edge),
                EEdgeGeometry.Straight,
                [pair.Child.Point, pair.Parent.Point],
                pair.Child.Point);
            var alone = validator.Check(route, nodes, new GraphEdgeEndpoints(child, parent), noStrokes);
            if (alone.IsAdmissible)
            {
                continue;
            }

            chords++;
            output.WriteLine($"  {model.Edges[edge].Name}: chord over {model.Nodes[child].Id} ({ends[child]} ends) -> "
                + $"{model.Nodes[parent].Id} ({ends[parent]} ends) is inadmissible by cards alone - "
                + $"[{string.Join(", ", alone.Failures.Select(failure => $"{failure.Kind} x{failure.BlockingCards.Count} cards"))}]");
        }

        output.WriteLine($"wide-fan clustered draft: {chords} chords stand on a card before any stroke is considered");
    }

    /// <summary>
    /// Why the computed escape does not land, taken on the arm the repair actually dies on: the wide-fan's largest
    /// component on its own, its clustered draft, and every relation whose chord is refused. For each the debt is
    /// recomputed from the contract, the landing place of the escape is built, and two questions are asked of that
    /// place — how many cards already stand where the escape wants to put its card, and how many relations the whole
    /// picture refuses once the card is there. Many overlaps means the <em>room</em> is the blocker and a scale or a
    /// corridor is the lever; a move that clears its own relation and breaks others means the <em>strict
    /// improvement</em> rule is the blocker and a joint move is the lever. Those two need different fixes and only
    /// the count chooses between them.
    /// </summary>
    [Fact]
    public void The_computed_escape_of_the_largest_components_clustered_draft_states_why_it_does_not_land()
    {
        var whole = GraphQualityFixtures.WideFanProfile();
        var component = Enumerable.Range(0, whole.ComponentNodes.Count).MaxBy(at => whole.ComponentNodes[at].Count);
        var profile = whole.Subgraph(component).Profile;
        var draft = Drafts(profile).Single(seed => seed.Name == "clustered");
        var nodes = GraphPlacementState.From(draft, profile).Assemble("clustered").Nodes;
        var validator = new GraphLayoutValidator();
        var step = GraphCard.Height + GraphPlacementConstants.CardGap;
        var untouched = Refused(nodes, profile, validator);
        var before = untouched.Count;

        output.WriteLine($"component {component}: {profile.NodeCount} tables, {profile.Edges.Count} relations, "
            + $"draft {draft.Width:0} x {draft.Height:0}, refused chords {before} [{string.Join(", ", untouched)}]");

        var ports = GraphPortAssigner.Assign(nodes, profile.Edges);
        for (var edge = 0; edge < profile.Edges.Count; edge++)
        {
            var (child, parent) = profile.Edges[edge];
            if (child == parent || ports.Ends[edge] is not { } pair || Admissible(nodes, profile, pair, edge, validator))
            {
                continue;
            }

            var ends = Ends(profile);
            foreach (var (node, dx, dy, debt) in Escapes(pair, child, parent, ends, step))
            {
                var moved = nodes.ToArray();
                var card = moved[node];
                moved[node] = card with { TopLeft = new GraphPoint(card.TopLeft.X + dx, card.TopLeft.Y + dy) };
                var after = Refused(moved, profile, validator);

                output.WriteLine($"  relation {edge}: debt {debt:0.#} px, escape moves card {node} ({ends[node]} ends) by "
                    + $"({dx:0}, {dy:0}) -> blocked by {OverlapCount(moved, node)} cards, refused {after.Count} (was {before}): "
                    + $"cleared [{string.Join(", ", untouched.Except(after))}], newly refused [{string.Join(", ", after.Except(untouched))}]"
                    + $", this relation now [{Reasons(moved, profile, edge, validator)}]");
            }
        }
    }

    /// <summary>
    /// The question a border choice has to answer before any card is moved: for every spoke of the busiest table
    /// whose chord is refused, which of that table's four borders would the dealer's own angle test have accepted,
    /// and how many slots were still free on it at the moment the ports were dealt. A refused spoke with a free,
    /// angle-feasible border is a side-choice defect in the dealer. A refused spoke whose only feasible borders are
    /// full is a capacity defect, and no ordering of the choice can serve it.
    /// </summary>
    [Fact]
    public void Every_refused_spoke_of_the_busiest_table_states_which_of_its_borders_could_have_served_it()
    {
        var whole = GraphQualityFixtures.WideFanProfile();
        var component = Enumerable.Range(0, whole.ComponentNodes.Count).MaxBy(at => whole.ComponentNodes[at].Count);
        var profile = whole.Subgraph(component).Profile;
        var draft = Drafts(profile).Single(seed => seed.Name == "clustered");
        var nodes = GraphPlacementState.From(draft, profile).Assemble("clustered").Nodes;
        var ports = GraphPortAssigner.Assign(nodes, profile.Edges);
        var validator = new GraphLayoutValidator();
        var ends = Ends(profile);
        var hub = Enumerable.Range(0, profile.NodeCount).MaxBy(at => ends[at]);
        var used = Used(ports, profile, hub);
        var card = nodes[hub];

        output.WriteLine($"component {component}: busiest table is card {hub} with {ends[hub]} ends on a "
            + $"{card.Width:0} x {card.Height:0} card; slots free after dealing "
            + $"[T {used[0]} R {used[1]} B {used[2]} L {used[3]}] of "
            + $"[{CapacityOf(card, EEdgeSide.Top)} {CapacityOf(card, EEdgeSide.Right)} "
            + $"{CapacityOf(card, EEdgeSide.Bottom)} {CapacityOf(card, EEdgeSide.Left)}]");

        var fixable = 0;
        var starved = 0;
        var clear = 0;
        for (var edge = 0; edge < profile.Edges.Count; edge++)
        {
            var (child, parent) = profile.Edges[edge];
            if (child != hub && parent != hub || child == parent || ports.Ends[edge] is not { } pair)
            {
                continue;
            }

            if (Admissible(nodes, profile, pair, edge, validator))
            {
                clear++;
                continue;
            }

            var other = child == hub ? parent : child;
            var at = child == hub ? pair.Child : pair.Parent;
            var peer = child == hub ? pair.Parent : pair.Child;
            var dx = nodes[other].Centre.X - card.Centre.X;
            var dy = nodes[other].Centre.Y - card.Centre.Y;
            var serving = new List<string>();
            var withRoom = new List<string>();
            foreach (var side in Sides)
            {
                if (Predicted(card, nodes[other], side) < GraphGeometryContract.MinimumApproachSine)
                {
                    continue;
                }

                serving.Add(Abbrev(side));
                if (used[(int)side] < CapacityOf(card, side) || side == at.Side)
                {
                    withRoom.Add(Abbrev(side));
                }
            }

            if (withRoom.Count > 0)
            {
                fixable++;
            }
            else
            {
                starved++;
            }

            output.WriteLine($"  relation {edge} card {other} ({ends[other]} ends) at ({dx:0}, {dy:0}) from the hub: "
                + $"dealt {Abbrev(at.Side)} sine {Sine(at.Point, at.Side, peer.Point):0.000}, owed {DebtOf(at, peer.Point):0} px; "
                + $"borders that would serve [{string.Join(", ", serving)}], of them with a free slot "
                + $"[{string.Join(", ", withRoom)}]");
        }

        output.WriteLine($"component {component} hub: {clear} spokes admissible, {fixable} refused with a free "
            + $"feasible border, {starved} refused with every feasible border full");
    }

    /// <summary>
    /// The count that decides an arrangement before a single route is drawn. A spoke that stands beside a card,
    /// level with its long borders, cannot leave through a long border at the required angle - only a lateral
    /// border serves it, and a card holds <c>2 x Capacity(height)</c> lateral slots in total. Every card is
    /// therefore stated with the number of its spokes that demand a lateral border, the slots it owns, and the
    /// excess that no port assignment can fit. Summed, that excess is a lower bound on the relations the repair
    /// can never answer, and it is read from the placement alone - no routing, no repair, no constant.
    /// </summary>
    [Theory]
    [InlineData("wide-fan")]
    [InlineData("hub")]
    [InlineData("catalog")]
    [InlineData("components")]
    [InlineData("dense")]
    public void The_lateral_demand_of_every_card_predicts_the_relations_the_angle_refuses(string fixture)
    {
        var profile = fixture == "wide-fan" ? GraphQualityFixtures.WideFanProfile() : GraphQualityFixtures.Profile(fixture);
        var clustered = Drafts(profile).FirstOrDefault(draft => draft.Name == "clustered");
        if (clustered is null)
        {
            output.WriteLine($"{fixture}: handed no clustered draft, so there is no placement to read");

            return;
        }

        var nodes = GraphPlacementState.From(clustered, profile).Assemble("clustered").Nodes;
        var sine = GraphGeometryContract.MinimumApproachSine;
        var demand = 0;
        var excess = 0;
        var tight = new List<string>();

        for (var card = 0; card < profile.NodeCount; card++)
        {
            var needed = 0;
            for (var edge = 0; edge < profile.Edges.Count; edge++)
            {
                var (child, parent) = profile.Edges[edge];
                if (child == parent)
                {
                    continue;
                }

                var isChild = child == card;
                if (!isChild && parent != card)
                {
                    continue;
                }

                var peer = nodes[isChild ? parent : child];
                if (Predicted(nodes[card], peer, EEdgeSide.Top) < sine && Predicted(nodes[card], peer, EEdgeSide.Bottom) < sine)
                {
                    needed++;
                }
            }

            var slots = 2 * GraphPortAssigner.Capacity(nodes[card].Height);
            if (needed <= slots)
            {
                continue;
            }

            demand += needed;
            excess += needed - slots;
            tight.Add($"{card} needs {needed} has {slots}");
        }

        var ports = GraphPortAssigner.Assign(nodes, profile.Edges);
        var angle = 0;
        var collisions = 0;
        var undealt = 0;
        for (var edge = 0; edge < profile.Edges.Count; edge++)
        {
            if (profile.Edges[edge].Child == profile.Edges[edge].Parent)
            {
                continue;
            }

            if (ports.Ends[edge] is null)
            {
                undealt++;
                continue;
            }

            var reasons = Reasons(nodes, profile, edge, new GraphLayoutValidator());
            if (reasons.Contains("InvalidPortApproach", StringComparison.Ordinal))
            {
                angle++;
            }

            if (reasons.Contains("CardCollision", StringComparison.Ordinal))
            {
                collisions++;
            }
        }

        output.WriteLine($"{fixture} clustered draft {clustered.Width:0} x {clustered.Height:0}: "
            + $"{tight.Count} cards over their lateral capacity ({string.Join("; ", tight)})");
        output.WriteLine($"{fixture}: lateral demand {demand}, excess beyond every card's slots {excess}; "
            + $"the dealt picture refuses {angle} chords by the angle, {collisions} by a card standing on them, "
            + $"{undealt} get no ports at all");
    }

    /// <summary>How many ports the assignment actually put on each border of one card, in side order.</summary>
    private static int[] Used(GraphPortAssignment ports, GraphLayoutProfile profile, int node)
    {
        var used = new int[4];
        for (var edge = 0; edge < profile.Edges.Count; edge++)
        {
            if (ports.Ends[edge] is not { } pair)
            {
                continue;
            }

            if (profile.Edges[edge].Child == node)
            {
                used[(int)pair.Child.Side]++;
            }

            if (profile.Edges[edge].Parent == node)
            {
                used[(int)pair.Parent.Side]++;
            }
        }

        return used;
    }

    private static int CapacityOf(NodePlacement card, EEdgeSide side) =>
        GraphPortAssigner.Capacity(side is EEdgeSide.Top or EEdgeSide.Bottom ? card.Width : card.Height);

    /// <summary>The relations whose straight chord the validator refuses, ports dealt fresh for the placement.</summary>
    private static SortedSet<int> Refused(IReadOnlyList<NodePlacement> nodes, GraphLayoutProfile profile, GraphLayoutValidator validator)
    {
        var ports = GraphPortAssigner.Assign(nodes, profile.Edges);
        var refused = new SortedSet<int>();
        for (var edge = 0; edge < profile.Edges.Count; edge++)
        {
            if (profile.Edges[edge].Child == profile.Edges[edge].Parent || ports.Ends[edge] is not { } pair
                || Admissible(nodes, profile, pair, edge, validator))
            {
                continue;
            }

            refused.Add(edge);
        }

        return refused;
    }

    /// <summary>Which validator rule refuses a relation's own chord on this placement.</summary>
    private static string Reasons(IReadOnlyList<NodePlacement> nodes, GraphLayoutProfile profile, int edge, GraphLayoutValidator validator)
    {
        var pair = GraphPortAssigner.Assign(nodes, profile.Edges).Ends[edge];
        if (pair is null)
        {
            return "no ports dealt";
        }

        var (child, parent) = profile.Edges[edge];
        var route = new EdgeRoute(
            edge,
            GraphNonOrthogonalRouter.ShapeOf(profile, edge),
            EEdgeGeometry.Straight,
            [pair.Child.Point, pair.Parent.Point],
            pair.Child.Point);
        var check = validator.Check(route, nodes, new GraphEdgeEndpoints(child, parent), Array.Empty<GraphFlatRoute>());

        return check.IsAdmissible ? "admissible" : string.Join(", ", check.Failures.Select(failure => $"{failure.Kind} x{failure.BlockingCards.Count}"));
    }

    /// <summary>Whether a relation's own chord passes the validator on this placement, with no other stroke counted.</summary>
    private static bool Admissible(
        IReadOnlyList<NodePlacement> nodes,
        GraphLayoutProfile profile,
        GraphEdgeEnds pair,
        int edge,
        GraphLayoutValidator validator)
    {
        var (child, parent) = profile.Edges[edge];
        var route = new EdgeRoute(
            edge,
            GraphNonOrthogonalRouter.ShapeOf(profile, edge),
            EEdgeGeometry.Straight,
            [pair.Child.Point, pair.Parent.Point],
            pair.Child.Point);

        return validator.Check(route, nodes, new GraphEdgeEndpoints(child, parent), Array.Empty<GraphFlatRoute>()).IsAdmissible;
    }

    /// <summary>
    /// The escapes the repair computes for a refused relation, in the order it tries them: for each end whose debt
    /// is still positive, both payers — the peer carried out in front of the border, or the refused card carried back
    /// over its own — the card holding fewer ends asked first, each by the debt rounded up to one placement step.
    /// </summary>
    private static IEnumerable<(int Node, double Dx, double Dy, double Debt)> Escapes(
        GraphEdgeEnds pair,
        int child,
        int parent,
        int[] ends,
        double step)
    {
        var candidates = new List<(int Node, double Dx, double Dy, double Debt)>();
        var owed = new (double Debt, GraphEdgePort Port, GraphEdgePort Other, int Own, int Peer)[]
        {
            (DebtOf(pair.Child, pair.Parent.Point), pair.Child, pair.Parent, child, parent),
            (DebtOf(pair.Parent, pair.Child.Point), pair.Parent, pair.Child, parent, child),
        };

        foreach (var (debt, port, _, own, peer) in owed.Where(end => end.Debt > 0))
        {
            var travel = Math.Ceiling(debt / step) * step;

            // The two payers the contract offers, the quieter card first: the peer carried out in front of the
            // border, then the refused card's own retreat back over its border.
            candidates.Add((peer, port.OutwardX * travel, port.OutwardY * travel, debt));
            candidates.Add((own, -(port.OutwardX * travel), -(port.OutwardY * travel), debt));
        }

        foreach (var candidate in candidates
            .OrderBy(c => ends[c.Node]).ThenBy(c => c.Debt).ThenBy(c => c.Node)
            .DistinctBy(c => (c.Node, c.Dx, c.Dy)))
        {
            yield return candidate;
        }
    }

    /// <summary>The travel a border still owes for a peer standing at the given point, in the contract's own arithmetic.</summary>
    private static double DebtOf(GraphEdgePort port, GraphPoint target)
    {
        var (dx, dy) = (target.X - port.Point.X, target.Y - port.Point.Y);
        var clear = (port.OutwardX * dx) + (port.OutwardY * dy);
        var along = Math.Max(0d, (dx * dx) + (dy * dy) - (clear * clear));
        var sine = GraphGeometryContract.MinimumApproachSine;

        return ((sine * Math.Sqrt(along)) / Math.Sqrt(1d - (sine * sine))) - clear;
    }

    /// <summary>How many cards stand where the moved card would come to rest, by the same envelope the repair settles on.</summary>
    private static int OverlapCount(IReadOnlyList<NodePlacement> nodes, int moved)
    {
        var card = nodes[moved];
        var overlaps = 0;
        for (var at = 0; at < nodes.Count; at++)
        {
            if (at == moved)
            {
                continue;
            }

            var other = nodes[at];
            var penetrationX = ((card.Width + other.Width) / 2) + GraphPlacementConstants.CardGap - Math.Abs(card.Centre.X - other.Centre.X);
            var penetrationY = (GraphCard.Height + GraphPlacementConstants.CardGap) - Math.Abs(card.Centre.Y - other.Centre.Y);
            if (penetrationX > 0.5 && penetrationY > 0.5)
            {
                overlaps++;
            }
        }

        return overlaps;
    }

    private static int[] Ends(GraphLayoutProfile profile)
    {
        var ends = new int[profile.NodeCount];
        foreach (var (child, parent) in profile.Edges)
        {
            ends[child]++;
            ends[parent]++;
        }

        return ends;
    }

    /// <summary>
    /// Which end of a refused chord is the one that leaves badly, at the place it was actually dealt, and what
    /// every side of the same card answers at the place the dealer tests. The dealer judges the angle at
    /// <c>Facing(peer centre)</c> and then deals a spread band; if a refused end is admissible at the place it
    /// tested and inadmissible at the place it was given, the spread is the defect. If a different side is the
    /// one that would have stood well at its tested place, the side choice is the defect.
    /// </summary>
    [Fact]
    public void Each_refused_end_states_the_angle_where_it_was_dealt_and_where_the_other_sides_would_stand()
    {
        var profile = GraphQualityFixtures.WideFanProfile();
        var clustered = Drafts(profile).Single(draft => draft.Name == "clustered");
        var nodes = GraphPlacementState.From(clustered, profile).Assemble("clustered").Nodes;
        var ports = GraphPortAssigner.Assign(nodes, profile.Edges);
        var model = GraphQualityFixtures.WideFanModel();
        var validator = new GraphLayoutValidator();
        var noStrokes = Array.Empty<GraphFlatRoute>();

        output.WriteLine($"required sine {GraphGeometryContract.MinimumApproachSine:0.000}, port step "
            + $"{GraphGeometryContract.MinimumPortStep:0.#}");

        for (var edge = 0; edge < profile.Edges.Count; edge++)
        {
            var (child, parent) = profile.Edges[edge];
            if (child == parent || ports.Ends[edge] is not { } pair)
            {
                continue;
            }

            var route = new EdgeRoute(
                edge,
                GraphNonOrthogonalRouter.ShapeOf(profile, edge),
                EEdgeGeometry.Straight,
                [pair.Child.Point, pair.Parent.Point],
                pair.Child.Point);
            if (validator.Check(route, nodes, new GraphEdgeEndpoints(child, parent), noStrokes).IsAdmissible)
            {
                continue;
            }

            output.WriteLine($"{model.Edges[edge].Name}:");
            End("  child ", nodes[child], model.Nodes[child].Id, pair.Child, nodes[parent], pair.Parent.Point);
            End("  parent", nodes[parent], model.Nodes[parent].Id, pair.Parent, nodes[child], pair.Child.Point);
        }
    }

    /// <summary>
    /// The arm refactor 26's plan turns on: the seeds that come nearest to a complete wide-fan, each repaired over
    /// the whole graph, and every relation the repair still refuses read back on the draft it started from. A repair
    /// that fails hands no placement back, so the ends are stated where the debt was taken on - the seed's own
    /// arrangement. A refused relation whose chord is covered by a card is a collision the search already answers;
    /// a refused relation the angle alone kills is a placement debt, and the debt is one number - carry the peer
    /// s*|t| - a further along the refused border's normal and its port becomes admissible.
    /// </summary>
    [Theory]
    [InlineData("radial")]
    [InlineData("clustered")]
    public void Each_nearest_seed_states_the_travel_every_refused_end_owes(string seed)
    {
        var profile = GraphQualityFixtures.WideFanProfile();
        var model = GraphQualityFixtures.WideFanModel();
        var draft = Drafts(profile).Single(entry => entry.Name == seed);
        var budget = new GraphEvaluationBudget(GraphSearchBudget.MaximumGeometryEvaluations);
        var outcome = new GraphLayoutRepair(GraphSearchBudget.MaximumRepairRounds)
            .Repair(draft, profile, budget, default, hunt: false);
        var nodes = GraphPlacementState.From(draft, profile).Assemble(seed).Nodes;
        var ports = GraphPortAssigner.Assign(nodes, profile.Edges);
        var validator = new GraphLayoutValidator();
        var noStrokes = Array.Empty<GraphFlatRoute>();

        output.WriteLine($"wide-fan {seed}: complete {outcome.IsSuccess}, {outcome.Failures.Count} refused, "
            + $"evaluations {budget.Used}, draft box {draft.Width:0} x {draft.Height:0}");
        foreach (var failure in outcome.Failures.OrderBy(failure => failure.EdgeIndex))
        {
            var (child, parent) = profile.Edges[failure.EdgeIndex];
            output.WriteLine($"wide-fan {seed} {model.Edges[failure.EdgeIndex].Name}: repair says {failure.Kind}, "
                + $"{failure.BlockingCards.Count} cards, {failure.BlockingRoutes.Count} strokes, "
                + $"shape {GraphNonOrthogonalRouter.ShapeOf(profile, failure.EdgeIndex)}, "
                + $"group {(profile.Group[child] == profile.Group[parent] ? "shared" : "apart")}, "
                + $"{failure.Explored.Count} explored");
            if (ports.Ends[failure.EdgeIndex] is not { } pair)
            {
                continue;
            }

            var chord = new EdgeRoute(
                failure.EdgeIndex,
                GraphNonOrthogonalRouter.ShapeOf(profile, failure.EdgeIndex),
                EEdgeGeometry.Straight,
                [pair.Child.Point, pair.Parent.Point],
                pair.Child.Point);
            var alone = validator.Check(chord, nodes, new GraphEdgeEndpoints(child, parent), noStrokes);
            var kinds = string.Join(", ", alone.Failures.Select(refusal =>
                $"{refusal.Kind} x{refusal.BlockingCards.Count} cards"));
            output.WriteLine($"wide-fan {seed}   the chord alone is admissible {alone.IsAdmissible} [{kinds}]");
            End("   child ", nodes[child], model.Nodes[child].Id, pair.Child, nodes[parent], pair.Parent.Point);
            End("  parent", nodes[parent], model.Nodes[parent].Id, pair.Parent, nodes[child], pair.Child.Point);
        }
    }

    /// <summary>One refused end: the port it was dealt, the angle it left at, and the travel that angle owes.</summary>
    private void End(
        string label,
        NodePlacement card,
        string reference,
        GraphEdgePort port,
        NodePlacement peer,
        GraphPoint target)
    {
        var predicted = string.Join(" ", Sides.Select(side =>
            $"{Abbrev(side)} {Predicted(card, peer, side):0.00}"));
        var border = port.Side is EEdgeSide.Top or EEdgeSide.Bottom ? card.Width : card.Height;

        output.WriteLine($"{label} {reference}: dealt {Abbrev(port.Side)} at ({port.Point.X:0},{port.Point.Y:0})"
            + $" on a {border:0} border, true sine {Sine(port.Point, port.Side, target):0.000}"
            + $", travels {Travel(port.Point, port.Side, target):0} px");
        output.WriteLine($"{label} the dealer judges its sides [{predicted}]");
    }

    /// <summary>
    /// The arithmetic of a hub. A chord from a card's long border to a peer that stands beside it, rather than
    /// beyond it, leaves along the border and the approach rule refuses it: the peer has to stand at least
    /// lateral-offset x sine/tan below the border. Each fixture's busiest table is therefore stated with the
    /// number of its spokes that no long border can serve and the number of lateral slots the card was given -
    /// the gap between those two counts is what the arrangement owes, and it is a count, not a constant.
    /// </summary>
    [Theory]
    [InlineData("wide-fan")]
    [InlineData("catalog")]
    [InlineData("hub")]
    public void The_busiest_table_states_the_spokes_its_borders_cannot_serve(string fixture)
    {
        var profile = fixture == "wide-fan" ? GraphQualityFixtures.WideFanProfile() : GraphQualityFixtures.Profile(fixture);
        var model = fixture == "wide-fan" ? GraphQualityFixtures.WideFanModel() : GraphQualityFixtures.Model(fixture);
        var ends = new int[profile.NodeCount];
        foreach (var (child, parent) in profile.Edges)
        {
            ends[child]++;
            ends[parent]++;
        }

        var hub = Enumerable.Range(0, profile.NodeCount).MaxBy(at => ends[at]);
        var clustered = Drafts(profile).FirstOrDefault(draft => draft.Name == "clustered");
        if (clustered is null)
        {
            output.WriteLine($"{fixture}: handed no clustered draft ({ends.Max()} ends on its busiest table), "
                + "so there is no ring placement here to state");

            return;
        }

        var nodes = GraphPlacementState.From(clustered, profile).Assemble("clustered").Nodes;
        var card = nodes[hub];
        var slope = GraphGeometryContract.MinimumApproachSine
            / Math.Sqrt(1 - (GraphGeometryContract.MinimumApproachSine * GraphGeometryContract.MinimumApproachSine));
        var lateral = 2 * GraphPortAssigner.Capacity(card.Height);
        var served = 0;
        var unserved = 0;
        var reached = 0d;

        for (var edge = 0; edge < profile.Edges.Count; edge++)
        {
            var (child, parent) = profile.Edges[edge];
            if (child != hub && parent != hub || child == parent)
            {
                continue;
            }

            var other = nodes[child == hub ? parent : child];
            var (dx, dy) = (Math.Abs(other.Centre.X - card.Centre.X), Math.Abs(other.Centre.Y - card.Centre.Y));
            reached = Math.Max(reached, dx);
            if (dy >= dx * slope)
            {
                served++;
            }
            else
            {
                unserved++;
            }
        }

        output.WriteLine($"{fixture}: busiest table {model.Nodes[hub].Id} carries {ends[hub]} ends"
            + $" in {served + unserved} spokes on a {card.Width:0} x {card.Height:0} card; its lateral borders hold"
            + $" {lateral} ports, {GraphPortAssigner.Capacity(card.Width)} stand on each long border");
        output.WriteLine($"{fixture}: {served} spokes stand beyond a long border, {unserved} stand in the band"
            + $" only a lateral border serves (farthest spoke {reached:0} across, slope {slope:0.000})");
    }

    private static readonly EEdgeSide[] Sides = [EEdgeSide.Top, EEdgeSide.Right, EEdgeSide.Bottom, EEdgeSide.Left];

    /// <summary>The sine the dealer itself judges a side by: this card's wished point toward the peer's mirrored point.</summary>
    private static double Predicted(NodePlacement card, NodePlacement peer, EEdgeSide side)
    {
        var along = side is EEdgeSide.Top or EEdgeSide.Bottom ? peer.Centre.X : peer.Centre.Y;
        var port = Facing(card, side, along);
        var target = Facing(peer, Opposite(side), side is EEdgeSide.Top or EEdgeSide.Bottom ? port.X : port.Y);

        return Sine(port, side, target);
    }

    /// <summary>The sine of the angle at which the straight way from a point to a target leaves that point's side.</summary>
    private static double Sine(GraphPoint from, EEdgeSide side, GraphPoint to)
    {
        var (nx, ny) = Normal(side);
        var (dx, dy) = (to.X - from.X, to.Y - from.Y);
        var length = Math.Sqrt((dx * dx) + (dy * dy));

        return length == 0 ? 0d : ((nx * dx) + (ny * dy)) / length;
    }

    /// <summary>
    /// The travel a refused end owes, along its border's normal: the cone the validator allows is
    /// n=(T-P)/|T-P| >= s, so the clear distance is s times how far along the border the peer stands, less how far
    /// beyond it it stands already. Zero states an end that is already admissible.
    /// </summary>
    private static double Travel(GraphPoint from, EEdgeSide side, GraphPoint to)
    {
        var (nx, ny) = Normal(side);
        var (dx, dy) = (to.X - from.X, to.Y - from.Y);
        var beyond = (nx * dx) + (ny * dy);
        var along2 = (dx * dx) + (dy * dy) - (beyond * beyond);
        var sine = GraphGeometryContract.MinimumApproachSine;

        return along2 <= 0 ? 0d : Math.Max(0d, (sine * Math.Sqrt(along2)) - beyond);
    }

    private static (double X, double Y) Normal(EEdgeSide side) => side switch
    {
        EEdgeSide.Top => (0d, -1d),
        EEdgeSide.Right => (1d, 0d),
        EEdgeSide.Bottom => (0d, 1d),
        _ => (-1d, 0d),
    };

    /// <summary>The point a border deals to a position along it, kept inside the corner insets - the dealer's own clamp.</summary>
    private static GraphPoint Facing(NodePlacement card, EEdgeSide side, double along)
    {
        var first = GraphGeometryContract.CardCornerClearance + (GraphGeometryContract.StrokeWidth / 2);
        var length = side is EEdgeSide.Top or EEdgeSide.Bottom ? card.Width : card.Height;
        var origin = side is EEdgeSide.Top or EEdgeSide.Bottom ? card.TopLeft.X : card.TopLeft.Y;
        var position = Math.Clamp(along, origin + first, origin + Math.Max(first, length - first)) - origin;

        return side switch
        {
            EEdgeSide.Top => new GraphPoint(card.TopLeft.X + position, card.TopLeft.Y),
            EEdgeSide.Bottom => new GraphPoint(card.TopLeft.X + position, card.Bottom),
            EEdgeSide.Left => new GraphPoint(card.TopLeft.X, card.TopLeft.Y + position),
            _ => new GraphPoint(card.Right, card.TopLeft.Y + position),
        };
    }

    private static EEdgeSide Opposite(EEdgeSide side) => side switch
    {
        EEdgeSide.Top => EEdgeSide.Bottom,
        EEdgeSide.Bottom => EEdgeSide.Top,
        EEdgeSide.Left => EEdgeSide.Right,
        _ => EEdgeSide.Left,
    };

    private static string Abbrev(EEdgeSide side) => side switch
    {
        EEdgeSide.Top => "T",
        EEdgeSide.Right => "R",
        EEdgeSide.Bottom => "B",
        _ => "L",
    };

    /// <summary>The six seeds the request would be handed, generated the way the selector generates them.</summary>
    private static IReadOnlyList<GraphDraftLayout> Drafts(GraphLayoutProfile profile) =>
        GraphDraftSeeds.Generate(
            profile, default, GraphSearchBudget.MaximumDraftSeeds,
            new GraphEvaluationBudget(GraphSearchBudget.MaximumGeometryEvaluations),
            () => TimeSpan.FromSeconds(20), clustering: true);

    /// <summary>Which of the detector's checks answered for a component it refuses.</summary>
    private static string Verdict(GraphSubgraph sub)
    {
        if (sub.Profile.NodeCount < GraphSearchBudget.MinimumClusteredComponent)
        {
            return $"too few tables for clustering ({GraphSearchBudget.MinimumClusteredComponent})";
        }

        var measure = Measure(sub);
        if (measure.TotalWeight <= 0)
        {
            return "no weight to split";
        }

        if (measure.Distinct <= 1)
        {
            return "no split at all";
        }

        if (measure.Modularity < GraphSearchBudget.MinimumClusterModularity)
        {
            return $"modularity {measure.Modularity:0.000} below {GraphSearchBudget.MinimumClusterModularity:0.00} "
                + $"({measure.Distinct} communities)";
        }

        if (measure.Merged <= 1)
        {
            return "one community once the small ones were absorbed";
        }

        if (measure.FinalModularity < GraphSearchBudget.MinimumClusterModularity)
        {
            return $"modularity {measure.FinalModularity:0.000} below the guard once the small clusters merged";
        }

        return $"{measure.Merged} clusters above {GraphSearchBudget.MaximumClusteredClusters}";
    }

    /// <summary>
    /// The partition the detector reached before its modularity guard answered, with the small clusters merged
    /// exactly as the detector merges them. Null when there is no split to report at all.
    /// </summary>
    private static GraphClusterSet? ForcedClustering(GraphSubgraph sub)
    {
        var measure = Measure(sub);
        if (measure.TotalWeight <= 0 || measure.Merged <= 1 || measure.Merged > GraphSearchBudget.MaximumClusteredClusters)
        {
            return null;
        }

        return new GraphClusterSet(measure.Community, Members(measure.Community, measure.Merged), measure.FinalModularity);
    }

    /// <summary>Runs the seed's own clustered placement over one component.</summary>
    private static GraphLocalLayout? Place(GraphSubgraph sub, GraphClusterSet clustering) =>
        (GraphLocalLayout?)Seed.GetMethod("TryClusteredLocal", BindingFlags.NonPublic | BindingFlags.Static)!
            .Invoke(null, [sub, clustering, default(CancellationToken), null]);

    /// <summary>Reads the detector's private phases for one component: partition, counts and both modularities.</summary>
    private static (int[] Community, int Distinct, int Merged, double Modularity, double FinalModularity, double TotalWeight) Measure(GraphSubgraph sub)
    {
        var count = sub.Profile.NodeCount;
        var nodes = Enumerable.Range(0, count).ToArray();
        var edges = Enumerable.Range(0, sub.Edges.Count).ToArray();

        var adjacency = Invoke<(int, double)[][]>("BuildAdjacency", [count, sub.Profile, nodes, edges]);
        var totalWeight = adjacency.Sum(list => list.Sum(pair => (double)pair.Item2));
        if (totalWeight <= 0)
        {
            return (nodes, count, count, 0d, 0d, totalWeight);
        }

        var community = Invoke<int[]>("DetectCommunities", [adjacency, totalWeight, count, default(CancellationToken)]);
        var distinct = Invoke<int>("RelabelClusters", [community, count]);
        var modularity = Invoke<double>("ComputeModularity", [community, adjacency, totalWeight]);

        Invoke("MergeSmallClusters", [community, adjacency, count, default(CancellationToken)]);
        var merged = Invoke<int>("RelabelClusters", [community, count]);
        var final = Invoke<double>("ComputeModularity", [community, adjacency, totalWeight]);

        return (community, distinct, merged, modularity, final, totalWeight);
    }

    private static IReadOnlyList<IReadOnlyList<int>> Members(int[] community, int distinct) =>
        Enumerable.Range(0, distinct)
            .Select(at => (IReadOnlyList<int>)community
                .Select((label, node) => (label, node))
                .Where(pair => pair.label == at)
                .Select(pair => pair.node)
                .ToArray())
            .ToArray();

    private static TResult Invoke<TResult>(string phase, object?[] arguments) =>
        (TResult)Method(phase).Invoke(null, arguments)!;

    private static void Invoke(string phase, object?[] arguments) => Method(phase).Invoke(null, arguments);

    private static MethodInfo Method(string phase) =>
        Detector.GetMethod(phase, BindingFlags.NonPublic | BindingFlags.Static)!;

    /// <summary>Probes and then fully repairs one draft over the whole graph, printing what each stage answered.</summary>
    private void Report(string fixture, string arm, GraphDraftLayout draft, GraphLayoutProfile profile)
    {
        foreach (var (stage, rounds) in new[] { ("probe", 0), ("repair", GraphSearchBudget.MaximumRepairRounds) })
        {
            var budget = new GraphEvaluationBudget(GraphSearchBudget.MaximumGeometryEvaluations);
            var outcome = new GraphLayoutRepair(rounds).Repair(draft, profile, budget, default, hunt: false);
            var kinds = string.Join(", ", outcome.Failures
                .GroupBy(failure => failure.Kind)
                .OrderBy(group => group.Key.ToString())
                .Select(group => $"{group.Key} x{group.Count()}"));

            output.WriteLine($"{fixture} {arm} {stage}: complete {outcome.IsSuccess}, "
                + $"{outcome.Failures.Count} relations refused [{kinds}], evaluations {budget.Used}");

            if (outcome.IsSuccess && outcome.Candidate is { } candidate)
            {
                var score = GraphLayoutScore.Of(candidate, profile, 0);
                var hidden = GraphLayoutScore.MeasureHiddenRelations(profile, candidate.Layout.Nodes, candidate.Routes);
                output.WriteLine($"{fixture} {arm} {stage}: crossings {score.Crossings}, rank {score.RankViolations}, "
                    + $"blocked {score.BlockedRelations}, hidden {hidden}, "
                    + $"{candidate.Layout.Nodes.Count} cards at {candidate.Layout.Width:0.#} x {candidate.Layout.Height:0.#}");
            }
        }
    }
}
