using System.Diagnostics;

namespace DbClone.UI.Services.GraphLayout;

/// <summary>
/// Candidate selection. Each connected component is laid out on its own: every seed is repaired into a
/// complete valid layout, its crossings are reduced by route substitution and then by placement moves, and
/// the valid layouts compete on <see cref="GraphLayoutScore"/> alone. The best layout of every component is
/// then assembled into one picture. A seed that cannot be repaired is discarded and reported; a component
/// with no valid layout makes the whole request return the reasons, never a picture with a hard failure. A
/// cancelled request returns no layout at all, however many components had finished. The elapsed-time
/// watchdog ends the search rather than the picture: it stops the refining, lays the components it has not
/// reached on the cheapest path that still yields a complete valid layout, and answers with that layout and
/// <see cref="GraphSelectionOutcome.IsDegraded"/> — a worse picture with a warning, never a blank view and
/// never partial geometry.
/// </summary>
internal sealed class GraphLayoutSelector
{
    /// <summary>
    /// What one probe may spend before the search proper: the clustered seed's per-cluster floor is the
    /// same number, so the floor and the probe can never drift apart (Refactor 18, D2).
    /// </summary>
    internal const int ProbeBaseBudget = 200;

    /// <summary>
    /// What one probe may spend per relation: one candidate, the one the shape itself offers. A probe asks
    /// whether a shape suits the catalog at all, and its answer is the failure count the repair is then ordered
    /// by — not a routed picture. A probe that spends the repair's share of the clock proving that costs the
    /// shape that came nearest the repair it needs, and a probe of one candidate per relation already tells the
    /// shapes apart: on a catalog of settlements the seeds fail on twenty-seven to sixty-two relations of
    /// ninety-one, and the nearest one is the only seed that repairs.
    /// </summary>
    private const int ProbeBudgetPerEdge = 1;

    private const int SeedBaseBudget = 2000;
    private const int SeedBudgetPerEdge = 300;

    /// <summary>How many incomplete seeds of one component get the full repair search.</summary>
    private const int MaximumRepairedSeeds = 2;
    private const int RefineBaseBudget = 1000;
    private const int RefineBudgetPerEdge = 300;

    /// <summary>
    /// The most clock the beauty pass may take from one component's request. The refining lowers crossings and
    /// never makes a picture valid, so it is spent like a tip: a share of what the picture left over, capped so
    /// a catalog-sized component cannot turn a search that already has its answer into a full-length wait. A
    /// substitution pass over a large catalog takes far longer than any tip a component has left, so the share
    /// is a quarter and the cap two seconds: the pass that cannot finish is not worth the reader's wait, and the
    /// catalogs that do gain from it reach their better picture well inside the slice.
    /// </summary>
    private static readonly TimeSpan MaximumRefineTime = TimeSpan.FromSeconds(2);

    /// <summary>
    /// The most clock the post-selection beauty pass may take from one component's request. It runs once, after
    /// the contest has chosen the arrangement, so it is given a wider tip than a seed's refine — enough for a
    /// long crossing descent on a big catalog — yet still half of what the picture left over and capped, so it
    /// never stretches a request that already has its answer toward the watchdog.
    /// </summary>
    private static readonly TimeSpan MaximumBeautifyTime = TimeSpan.FromSeconds(6);

    /// <summary>
    /// The most clock the relocation pass may take from one component's request. Each trial is a whole route
    /// pass, and a table is tried at dozens of places, so the pass is the costliest refinement; it runs last,
    /// on the chosen picture, and like the beauty pass takes at most half of what is left.
    /// </summary>
    private static readonly TimeSpan MaximumRelocateTime = TimeSpan.FromSeconds(6);

    /// <summary>
    /// How many candidate routes the cheap path's repair of one seed may check, however many relations it holds.
    /// The watchdog has already spent the search's time when this path is reached, so the repair is capped by an
    /// operation count instead of by the clock that put it here.
    /// </summary>
    private const int MaximumCheapEvaluations = 12_000;

    /// <summary>
    /// The name the clustered draft carries into the contest. It is the one shape the last-resort picture cannot
    /// rebuild cheaply, so the fallback recognises it by name: once a reader's draft can join the list, no fixed
    /// ordinal marks it (plan D4, review W2).
    /// </summary>
    private const string ClusteredSeedName = "clustered";

    private readonly GraphLayoutRepair _repair = new();
    private readonly GraphLayoutRepair _probe = new(0);

    /// <summary>
    /// The pass that answers once the watchdog has fired. Unlike the probe it may move a table out of the way,
    /// because its picture is the one the reader gets: a seed that did not route first time must still be
    /// repaired into a complete arrangement rather than reported as a failure.
    /// </summary>
    private readonly GraphLayoutRepair _cheap = new(GraphSearchBudget.MaximumCheapRepairRounds);
    private readonly GraphCrossingRemoval _removal = new();
    private readonly GraphCardRelocation _relocation = new();

    /// <summary>Chooses the best valid layout.</summary>
    /// <param name="profile">The graph facts.</param>
    /// <param name="budget">The shared evaluation budget; a fresh one when omitted.</param>
    /// <param name="cancellation">Checked between seeds and inside every search.</param>
    /// <param name="timeLimit">
    /// The watchdog; <see cref="GraphSearchBudget.MaximumElapsedLayoutTime"/> when omitted. It bounds the
    /// search, not the answer: past it no seed is refined and every component still gets its cheapest complete
    /// layout, so a limit of zero returns the plain seed arrangement instead of nothing.
    /// </param>
    /// <param name="clustering">
    /// Whether the clustered seed is generated. The nested per-cluster contest passes <c>false</c> to avoid
    /// infinite recursion; the top-level call leaves it at the default <c>true</c>.
    /// </param>
    /// <param name="reader">
    /// The whole-graph draft of the picture the reader left on the page, which joins each component's contest
    /// ahead of the generated shapes (refactor 24, D1). Null when the page states no places, and the run is
    /// exactly the one this method made before.
    /// </param>
    /// <param name="deadline">
    /// The one clock the whole request counts from, when the caller keeps one (refactor 27, D1). It is used as
    /// the watchdog's token exactly as it stands, so the reader's draft and the label placement, bound by the
    /// same clock outside this method, are cut together with the search. Left default, the watchdog is this
    /// method's own and the run is the one it always made.
    /// </param>
    /// <returns>The chosen layout and one report per seed of every component.</returns>
    public GraphSelectionOutcome Select(
        GraphLayoutProfile profile,
        GraphEvaluationBudget? budget = null,
        CancellationToken cancellation = default,
        TimeSpan? timeLimit = null,
        bool clustering = true,
        GraphDraftLayout? reader = null,
        CancellationToken deadline = default)
    {
        ArgumentNullException.ThrowIfNull(profile);

        var limit = timeLimit ?? GraphSearchBudget.MaximumElapsedLayoutTime;
        if (limit < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(timeLimit), "The time limit must not be negative.");
        }

        budget ??= new GraphEvaluationBudget(GraphSearchBudget.MaximumGeometryEvaluations);
        var reports = new List<GraphSeedReport>();
        var parts = new List<(GraphSubgraph, GraphLayoutCandidate)>();
        var watch = Stopwatch.StartNew();
        var degraded = false;
        var sliced = false;
        var failed = false;
        var nearest = -1;
        var nearestName = (string?)null;
        var nearestFailures = int.MaxValue;

        // The watchdog rides the caller's token, so every phase boundary and every inner search that already
        // honours cancellation honours the time limit as well. Once it fires the caller's token alone is
        // handed down: the remaining work is the cheap path, not a cancellation. When the request already
        // holds its one clock, that clock is the watchdog, so the stages outside this method are cut by the
        // same deadline the contest is (refactor 27, D1).
        using var watchdog = deadline.CanBeCanceled
            ? null
            : CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        watchdog?.CancelAfter(limit);
        var limitToken = watchdog?.Token ?? deadline;

        // The cheap path's own deadline starts the moment the watchdog's work ends and ends the cheap path's
        // repairs. Their operation caps bound one seed, not the request, so without a clock of their own a
        // catalog whose every seed has relations to clear would spend the caps on every seed in turn. When it
        // fires, the component keeps what it already had, and a component left without a layout ends the
        // request on the plain arrangement.
        using var cheapDeadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        var cheapStarted = false;

        try
        {
            for (var component = 0; component < profile.ComponentNodes.Count; component++)
            {
                cancellation.ThrowIfCancellationRequested();
                if (watch.Elapsed >= limit || limitToken.IsCancellationRequested)
                {
                    degraded = true;
                }

                var sub = profile.Subgraph(component);
                var progress = new GraphComponentProgress();
                GraphLayoutCandidate? best;
                if (degraded)
                {
                    best = SolveCheaply(sub, component, progress);
                }
                else
                {
                    try
                    {
                        best = SolveComponent(
                            sub, component, budget, reports, progress, limitToken,
                            true, Left(watch, limit), clustering, reader);
                    }
                    catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
                    {
                        // The limit fired inside this component's search: it resumes on the cheap path with the seeds
                        // it generated, the probes it paid for and the best layout it already had, so the picture
                        // keeps every table instead of losing the component it was working on.
                        degraded = true;
                        reports.RemoveAll(report => report.Component == component);
                        best = SolveCheaply(sub, component, progress);
                    }
                }

                sliced |= progress.WasSliceCut;

                if (progress.NearestFailures < nearestFailures)
                {
                    (nearest, nearestFailures) = (progress.NearestOrdinal, progress.NearestFailures);
                    // The name and not just the place: a component seeds from its own re-based reader draft, so
                    // its ordinals are not the whole graph's (review W2).
                    nearestName = progress.NearestOrdinal >= 0 && progress.NearestOrdinal < progress.Seeds.Count
                        ? progress.Seeds[progress.NearestOrdinal].Name
                        : null;
                }

                if (best is null)
                {
                    failed = true;
                    continue;
                }

                parts.Add((sub, best));
            }
        }
        catch (OperationCanceledException)
        {
            return new GraphSelectionOutcome(null, reports, budget.Used, true, false);
        }

        if (failed)
        {
            // The caller's cancellation is answered the same way here as everywhere else: no picture at all.
            if (cancellation.IsCancellationRequested)
            {
                return new GraphSelectionOutcome(null, reports, budget.Used, true, false);
            }

            // A component no seed could finish would otherwise cost the reader the whole picture, which is the
            // outcome the owner rejected. The whole graph is drawn with one straight stretch per relation and
            // reported as rough, in the arrangement that came nearest — a ring stays a ring around the table
            // many tables name — so the warning is beside the picture the search believed in most.
            // A component's seeds are its own; the last-resort picture covers the whole graph, so the shape is
            // asked for from the whole graph. It is asked for by the name the seed carries and not by the place
            // it held in the failing component's list: once a reader draft can join that list, and once each
            // component holds its own re-based copy of it, the two orders are no longer the same order.
            // The clustered draft cannot be reconstructed cheaply, so the rough fallback uses
            // the plain graph-wide placement when it is nearest; otherwise the seed shape is rebuilt without clustering.
            var plain = NearestShape(profile, nearest, nearestName, reader, limitToken) is { } shape
                ? GraphRoughLayout.Of(profile, shape)
                : GraphRoughLayout.Of(profile);

            return new GraphSelectionOutcome(plain, reports, budget.Used, false, degraded, IsRough: true, WasTimeSliced: sliced);
        }

        var assembled = GraphLayoutAssembler.Assemble(profile, parts, parts.Count == 1 ? parts[0].Item2.Name : "assembled", budget.Used);

        // Assembly does not observe the token, so the caller is asked once more: a cancellation that landed
        // during it still means no picture, exactly as it would anywhere else in the request.
        if (cancellation.IsCancellationRequested)
        {
            return new GraphSelectionOutcome(null, reports, budget.Used, true, false);
        }

        return new GraphSelectionOutcome(assembled, reports, budget.Used, false, degraded, WasTimeSliced: sliced);

        // The cheap path under its own deadline. The caller's cancellation still ends the request; the deadline
        // only ends the cheap repairs, and the component keeps the complete layout it already had, if any. The
        // cheap clock is handed down as the token itself, not only as the repair's deadline, so seeding and
        // probing answer to it as well (refactor 27, D1).
        GraphLayoutCandidate? SolveCheaply(GraphSubgraph sub, int component, GraphComponentProgress progress)
        {
            if (!cheapStarted)
            {
                cheapStarted = true;
                cheapDeadline.CancelAfter(GraphSearchBudget.MaximumCheapPathTime);
            }

            using var cheap = CancellationTokenSource.CreateLinkedTokenSource(cancellation, cheapDeadline.Token);

            try
            {
                return SolveComponent(sub, component, budget, reports, progress, cheap.Token, refine: false, TimeSpan.Zero, clustering, reader, cheap.Token);
            }
            catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
            {
                return progress.Best;
            }
        }
    }

    /// <summary>
    /// The whole-graph shape the last-resort picture rebuilds for the seed that came nearest, or
    /// <see langword="null"/> when there is no shape to rebuild and the plain graph-wide placement stands.
    /// </summary>
    /// <param name="profile">The whole graph's facts, which the rough picture is drawn over.</param>
    /// <param name="nearestOrdinal">Where the nearest seed stood in its own component's list.</param>
    /// <param name="nearestName">What that seed was named, the only thing the two lists agree on.</param>
    /// <param name="reader">The whole-graph reader draft <see cref="Select"/> was handed.</param>
    /// <param name="deadline">The request's one clock; once it has fired the plain placement stands instead.</param>
    /// <returns>The shape to draw the rough picture in.</returns>
    private static GraphDraftLayout? NearestShape(
        GraphLayoutProfile profile,
        int nearestOrdinal,
        string? nearestName,
        GraphDraftLayout? reader,
        CancellationToken deadline)
    {
        // No seed came nearer than nothing, and the clustered draft is the one shape the cheap path cannot
        // rebuild — its placement cost is what fired the watchdog — so both answer with the plain placement.
        if (nearestOrdinal < 0 || nearestName is null || nearestName == ClusteredSeedName)
        {
            return null;
        }

        // The reader's shape is not reconstructible from a profile: it exists only as the draft the page's
        // places built, so the carried copy is the whole answer (plan D1).
        if (nearestName == GraphReaderSeed.SeedName)
        {
            return reader;
        }

        // A generated shape is still rebuilt by position within the generated list; the reader's draft, when the
        // contest holds one, stands ahead of it and shifts that position by exactly one. The branch above means
        // a reader-named ordinal never reaches here, so the shifted position is never negative.
        var ordinal = reader is null ? nearestOrdinal : nearestOrdinal - 1;

        // The rebuild costs what the seeds cost, and it runs after the request has already spent its clock, so
        // it answers to the same deadline: a cut leaves the plain placement, which is still a whole picture
        // (refactor 27, D1).
        try
        {
            return GraphDraftSeeds.Generate(profile, deadline, ordinal + 1, clustering: false)[ordinal];
        }
        catch (OperationCanceledException)
        {
            return null;
        }
    }

    private GraphLayoutCandidate? SolveComponent(
        GraphSubgraph sub,
        int component,
        GraphEvaluationBudget budget,
        List<GraphSeedReport> reports,
        GraphComponentProgress progress,
        CancellationToken cancellation,
        bool refine,
        TimeSpan left,
        bool clustering,
        GraphDraftLayout? reader,
        CancellationToken repairDeadline = default)
    {
        var profile = sub.Profile;
        var clock = Stopwatch.StartNew();

        if (progress.Seeds.Count == 0 && !refine)
        {
            // The cheap path pays for one shape at a time: it probes each as it is made and stops at the first
            // that routes, so a catalog of a thousand tables spends its thirty seconds on the picture it uses
            // instead of on four shapes it would never probe (refactor 27, D1 | D-27-6). The shapes, their order
            // and the one that wins are the eager list's, shape for shape; only the work before the answer is
            // smaller.
            foreach (var shape in GraphDraftSeeds.Each(
                profile, cancellation, GraphSearchBudget.MaximumDraftSeeds,
                budget, () => left, clustering: false, GraphReaderSeed.Rebase(reader, sub)))
            {
                progress.Seeds.Add(shape);
                var probeBudget = Child(budget, ProbeBaseBudget + (ProbeBudgetPerEdge * profile.Edges.Count));
                var probeResult = _probe.Repair(shape, profile, probeBudget, cancellation, hunt: false);
                budget.Add(probeBudget.Used);
                if (probeResult.WasCancelled)
                {
                    throw new OperationCanceledException(cancellation);
                }

                progress.Probes.Add((progress.Seeds.Count - 1, probeResult, probeBudget.Used));
                if (probeResult.IsSuccess || profile.NodeCount == 1)
                {
                    break;
                }
            }
        }
        else if (progress.Seeds.Count == 0)
        {
            // The refining search compares the whole seed set including the clustered draft. The clustered seed
            // is excluded from the cheap path above because its placement cost triggered the watchdog in the
            // first place; including it again would repeat the timeout without adding a viable fallback.
            // The reader's draft is carried down from the whole graph and re-based here, because the repair
            // reads a draft positionally against this component's own numbering (plan D1, review E3).
            var generated = GraphDraftSeeds.Generate(
                profile, cancellation, GraphSearchBudget.MaximumDraftSeeds,
                budget, () => left, refine && clustering, GraphReaderSeed.Rebase(reader, sub));

            // One card has one arrangement: the other seeds would draw the same thing four more times. When the
            // reader left a place for it, that place is the one it is drawn at — a single card has one
            // arrangement whichever seed is told, so taking the head of the list is the intent and not a
            // side effect of the prepend (plan D4, review W2).
            progress.Seeds.AddRange(profile.NodeCount == 1 ? generated.Take(1) : generated);
        }

        var seeds = progress.Seeds;

        // Phase one routes every seed once, with one candidate per relation and no placement repair: the probe
        // asks whether a shape suits the catalog, not whether rip-up can rescue it, so it costs a fraction of a
        // second and leaves the clock to the repair. A pass resumed after a watchdog keeps the probes it already
        // paid for.
        if (progress.Probes.Count == 0)
        {
            for (var ordinal = 0; ordinal < seeds.Count; ordinal++)
            {
                cancellation.ThrowIfCancellationRequested();
                var probeBudget = Child(budget, ProbeBaseBudget + (ProbeBudgetPerEdge * profile.Edges.Count));
                var outcome = _probe.Repair(seeds[ordinal], profile, probeBudget, cancellation, hunt: false);
                budget.Add(probeBudget.Used);
                if (outcome.WasCancelled)
                {
                    throw new OperationCanceledException(cancellation);
                }

                progress.Probes.Add((ordinal, outcome, probeBudget.Used));

                // The cheap path stops at the first seed that routes: its picture is one arrangement, not a
                // contest among five, and the relations it could not place are reported only when none routes.
                if (!refine && outcome.IsSuccess)
                {
                    break;
                }
            }
        }

        var probed = progress.Probes;

        // Phase two repairs the seeds that came nearest first: the probes are the order, because the shape that
        // kept most of its relations is the one worth the repair. The refining search spends the full repair, and
        // only on the two nearest, and it repairs the nearest failing seed even when another seed probed complete:
        // a complete probe is not the promise, the ordered picture is, so the repaired seed enters the contest
        // the complete ones are in and the selector's own comparison decides between them (refactor 28 D2).
        // The cheap path has only its own short deadline (GraphSearchBudget.MaximumCheapPathTime) and a short
        // repair, but it asks the same question in the same order and answers as soon as one seed yields a
        // picture: a pass that gave up on the first seed in draft order lost the picture that the seed beside it
        // could have drawn. Both stop at the first seed they complete — the reader gets one arrangement, and the
        // clock it takes to prove a second one is the clock that was missing when the last repair failed.
        var nearestFirst = probed
            .Where(item => !item.Outcome.IsSuccess)
            .OrderBy(item => item.Outcome.Failures.Count).ThenBy(item => item.Ordinal)
            .ToList();
        var repairs = (refine ? nearestFirst.Take(MaximumRepairedSeeds) : nearestFirst)
            .Select((item, rank) => (item.Ordinal, Rank: rank))
            .ToDictionary(item => item.Ordinal, item => item.Rank);

        var best = progress.Best;
        var bestScore = progress.BestScore;
        var bestOrdinal = progress.BestScore?.SeedOrdinal ?? -1;
        var found = new List<(int Ordinal, GraphSeedReport Report)>();

        foreach (var (ordinal, first, probeSpent) in probed.OrderBy(item => Rank(item.Ordinal)))
        {
            var outcome = first;
            var spent = probeSpent;
            var attempted = !first.IsSuccess && repairs.ContainsKey(ordinal) && progress.Best is null;
            if (attempted)
            {
                var repairBudget = Child(
                    budget,
                    refine ? SeedBaseBudget + (SeedBudgetPerEdge * profile.Edges.Count) : MaximumCheapEvaluations);
                // The repair is the one stage whose cost grows with every relation a seed has to clear, so it is
                // the stage the cheap path's own deadline ends; seeding and probing keep their operation caps.
                using var repairToken = CancellationTokenSource.CreateLinkedTokenSource(cancellation, repairDeadline);
                outcome = (refine ? _repair : _cheap).Repair(seeds[ordinal], profile, repairBudget, repairToken.Token, hunt: false);
                budget.Add(repairBudget.Used);
                spent += repairBudget.Used;
                if (outcome.WasCancelled)
                {
                    throw new OperationCanceledException(repairToken.Token);
                }
            }

            if (!outcome.IsSuccess)
            {
                // The last-resort picture is drawn in the arrangement that came nearest, so the shape the
                // search believed in most survives the report that no arrangement was proven.
                if (outcome.Failures.Count < progress.NearestFailures)
                {
                    (progress.NearestOrdinal, progress.NearestFailures) = (ordinal, outcome.Failures.Count);
                }

                var exhausted = attempted ? outcome.ExhaustedBudgets : outcome.ExhaustedBudgets.Append(nameof(MaximumRepairedSeeds)).ToArray();
                found.Add((ordinal, new GraphSeedReport(seeds[ordinal].Name, null, outcome.Failures.Select(failure => Global(failure, sub)).ToArray(), exhausted, spent, component)));
                continue;
            }

            // The seed's own layout is scored before refining can interrupt it, so a watchdog never costs the
            // component the complete candidate it already had.
            var chosen = outcome.Candidate!;
            var score = Consider(chosen, ordinal);

            if (refine)
            {
                var refineBudget = Child(budget, RefineBaseBudget + (RefineBudgetPerEdge * profile.Edges.Count));
                using var slice = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
                slice.CancelAfter(RefineSlice(left));
                try
                {
                    chosen = Refine(chosen, profile, refineBudget, slice.Token, improvement =>
                    {
                        chosen = improvement;
                        Consider(improvement, ordinal);
                    });
                }
                catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
                {
                    // Keep every complete improvement already reported, even when a later trial was interrupted.
                    // The slice, not the request, expired: what the search did not reach depends on this machine.
                    progress.WasSliceCut = true;
                }
                finally
                {
                    budget.Add(refineBudget.Used);
                }

                spent += refineBudget.Used;
                score = Consider(chosen, ordinal);
            }

            found.Add((ordinal, new GraphSeedReport(seeds[ordinal].Name, score, [], [], spent, component)));
        }

        // The report is one entry per seed in seed order, whatever order the repairs were tried in. The one
        // the component's contest actually took carries the flag the facts count clustered wins by (D5).
        if (bestOrdinal >= 0)
        {
            var winner = found.FirstOrDefault(item => item.Ordinal == bestOrdinal);
            if (winner.Report is { } winnerReport)
            {
                found.RemoveAll(item => item.Ordinal == bestOrdinal);
                found.Add((bestOrdinal, winnerReport with { Won = true }));
            }
        }

        reports.AddRange(found.OrderBy(item => item.Ordinal).Select(item => item.Report));

        // The winner is eased at sub-card steps only now that the contest is over. A table can then be nudged
        // along an overlap the way a reader drags it, guarded to stay inside the ring of its own neighbours, and
        // because selection has finished this pass can sharpen the chosen picture without ever swapping it for a
        // flatter arrangement that merely happens to cross fewer routes.
        if (refine && best is not null && (best.CrossingCount > 0
            || (best.Name == "clustered" && GraphLayoutScore.MeasureHiddenRelations(profile, best.Layout.Nodes, best.Routes) > 0)))
        {
            var beautifyBudget = Child(budget, 4 * (RefineBaseBudget + (RefineBudgetPerEdge * profile.Edges.Count)));
            using var slice = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            slice.CancelAfter(BeautifySlice(left));
            try
            {
                RememberBeauty(_repair.BeautifyCrossings(best, profile, beautifyBudget, slice.Token, RememberBeauty));
            }
            catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
            {
                // A later interrupted trial cannot discard a complete, guarded improvement.
                progress.WasSliceCut = true;
            }
            finally
            {
                budget.Add(beautifyBudget.Used);
            }
        }

        // The nudges above move a table by a step at most, so a table standing on the wrong side of its hub keeps
        // every crossing it causes. The relocation pass carries single tables across the picture, the way a
        // reader drags a card, and keeps only a complete valid layout with fewer crossings.
        if (refine && best is not null && best.CrossingCount > 0)
        {
            var relocateBudget = Child(budget, 4 * (RefineBaseBudget + (RefineBudgetPerEdge * profile.Edges.Count)));
            using var slice = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            slice.CancelAfter(RelocateSlice(Left()));
            try
            {
                RememberBeauty(_relocation.Relocate(best, profile, relocateBudget, slice.Token, RememberBeauty));
            }
            catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
            {
                // A later interrupted trial cannot discard a complete improvement already reported.
                progress.WasSliceCut = true;
            }
            finally
            {
                budget.Add(relocateBudget.Used);
            }
        }

        if (bestOrdinal >= 0 && progress.BestScore is { } finalScore)
            for (var index = 0; index < reports.Count; index++)
                if (reports[index].Component == component && reports[index].Won)
                    reports[index] = reports[index] with { Score = finalScore };
        return best;

        // What the watchdog still allows this component now, not when its search began.
        TimeSpan Left() => clock.Elapsed >= left ? TimeSpan.Zero : left - clock.Elapsed;

        void RememberBeauty(GraphLayoutCandidate candidate)
        {
            best = candidate;
            bestScore = GraphLayoutScore.Of(candidate, profile, bestOrdinal);
            (progress.Best, progress.BestScore) = (best, bestScore);
        }

        // Where a seed stands in the repair order; the seeds that are not repaired are visited last, after the
        // ones the order names, so a complete seed is scored as soon as the clock would allow it.
        int Rank(int ordinal) => repairs.TryGetValue(ordinal, out var rank) ? rank : repairs.Count;

        // Scores a candidate and takes it when it beats what the search has, keeping the progress in step with
        // the local best so an interrupted pass resumes where it stopped. The comparison is the selector's own
        // (strictly better only), so the ordinal of the winner is the one whose report carries the flag.
        GraphLayoutScore Consider(GraphLayoutCandidate candidate, int ordinal)
        {
            var score = GraphLayoutScore.Of(candidate, profile, ordinal);
            if (bestScore is null || score.CompareTo(bestScore.Value) < 0)
            {
                (best, bestScore) = (candidate, score);
                (progress.Best, progress.BestScore) = (candidate, score);
                bestOrdinal = ordinal;
            }

            return score;
        }
    }

    /// <summary>A budget of its own for one search, never larger than what the request has left.</summary>
    private static GraphEvaluationBudget Child(GraphEvaluationBudget budget, int wanted) =>
        new(Math.Max(0, Math.Min(budget.Limit - budget.Used, wanted)), budget.Metrics);

    /// <summary>What the request's watchdog has left for the component being worked on.</summary>
    /// <param name="watch">The request's own clock.</param>
    /// <param name="limit">The watchdog's limit.</param>
    /// <returns>The time left, which is nothing once the limit has been reached.</returns>
    private static TimeSpan Left(Stopwatch watch, TimeSpan limit) =>
        watch.Elapsed >= limit ? TimeSpan.Zero : limit - watch.Elapsed;

    /// <summary>The beauty pass's share of the time the component's picture left over.</summary>
    /// <param name="left">What the watchdog still allows.</param>
    /// <returns>The slice: a quarter of the time left, never larger than <see cref="MaximumRefineTime"/>.</returns>
    private static TimeSpan RefineSlice(TimeSpan left) =>
        left <= TimeSpan.Zero ? TimeSpan.Zero
            : left / 4 <= MaximumRefineTime ? left / 4
            : MaximumRefineTime;

    /// <summary>The beauty pass's share of the time left: half of it, never larger than <see cref="MaximumBeautifyTime"/>.</summary>
    private static TimeSpan BeautifySlice(TimeSpan left) =>
        left <= TimeSpan.Zero ? TimeSpan.Zero
            : left / 2 <= MaximumBeautifyTime ? left / 2
            : MaximumBeautifyTime;

    /// <summary>The relocation pass's share of the time left: half of it, never larger than <see cref="MaximumRelocateTime"/>.</summary>
    private static TimeSpan RelocateSlice(TimeSpan left) =>
        left <= TimeSpan.Zero ? TimeSpan.Zero
            : left / 2 <= MaximumRelocateTime ? left / 2
            : MaximumRelocateTime;

    /// <summary>A failure expressed in the whole graph's node and edge indexes.</summary>
    private static RouteFailure Global(RouteFailure failure, GraphSubgraph sub) =>
        new(
            failure.EdgeIndex >= 0 && failure.EdgeIndex < sub.Edges.Count ? sub.Edges[failure.EdgeIndex] : failure.EdgeIndex,
            failure.Kind,
            failure.BlockingCards.Select(card => sub.Nodes[card]).ToArray(),
            failure.BlockingRoutes.Select(edge => sub.Edges[edge]).ToArray(),
            failure.ExploredCandidates);

    /// <summary>Reduces the crossings of a valid layout: by substitution, then by moving a table.</summary>
    private GraphLayoutCandidate Refine(GraphLayoutCandidate candidate, GraphLayoutProfile profile, GraphEvaluationBudget budget,
        CancellationToken cancellation, Action<GraphLayoutCandidate> improved)
    {
        var current = _removal.Substitute(candidate, profile, budget, cancellation);
        if (current != candidate) improved(current);

        return current.CrossingCount == 0 ? current : _repair.ReduceCrossingsByMoving(current, profile, budget, cancellation, improved);
    }
}
