using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using DssHarness.Core;
using DssHarness.Core.Agents;
using DssHarness.Core.Orchestration.Flow;

namespace DssHarness.Tests;

/// <summary>
/// What a run keeps of its instances as it makes them and as each changes (<see cref="FlowRunKept"/>): how many of its own
/// steps are paused, ended the run or were passed over, which run, ask or are left, and which changed since its records were
/// last told of them - told by every member a record says.
/// </summary>
public sealed class FlowRunKeptTests
{
    /// <summary>The instances of a run an earlier release began, whose ids are their spellings.</summary>
    private static readonly FlowInstanceTree Spelt = new(keyed: false);

    /// <summary>
    /// The updates a loop is read to owe its next iteration to begin at the first not past owing it, each passed once; and one
    /// passed that comes to owe the loop again - a round that opens again is owed anew what it took - is read again, with those
    /// after it in their order. Red where an update once past owing is never read again: the work the round gives back is
    /// carried by no iteration.
    /// </summary>
    [Fact]
    public void AnUpdatePastOwingALoop_ThatComesToOweItAgain_IsReadAgain()
    {
        var loop = new FlowInstance("rounds", DeclaredSteps.Alone("rounds"), Spelt);
        var past = new HashSet<string>(StringComparer.Ordinal) { "u1", "u2" };

        foreach (var update in new[] { "u1", "u2", "u3" })
        {
            loop.OweAnIteration(update);
        }

        Assert.Equal(["u3"], loop.OwingFrom(past.Contains));

        _ = past.Remove("u2");
        Assert.Equal(["u3"], loop.OwingFrom(past.Contains));

        loop.OweAnIteration("u2");
        Assert.Equal(["u2", "u3"], loop.OwingFrom(past.Contains));
        Assert.Equal(["u1", "u2", "u3"], loop.OwedIterationBy);
    }

    /// <summary>
    /// The waits the loop keeps beside the channel are read by when each ends, the first made first of one moment, and let go
    /// of by the step each is for - a step's retry apart from its drain - each at the cost of what it reads, however many steps
    /// wait. Red where the first to end, or a step's own, is found by going over every wait: many steps that wait for their
    /// retries at once then cost the square of how many they are.
    /// </summary>
    [Fact]
    public void TheLoopsWaits_AreReadByWhenEachEnds_AndLetGoOfByTheirStep_AtTheCostOfWhatEachReads()
    {
        var began = DateTimeOffset.UnixEpoch;
        FlowInstance Step(string name) => new(name, DeclaredSteps.Alone(name), Spelt);
        FlowWake Wait(FlowInstance step, int seconds, bool drain = false) => new(step, began.AddSeconds(seconds), TimeSpan.FromSeconds(seconds), Task.CompletedTask, TimeSpan.FromSeconds(seconds), drain);

        var (one, two) = (Step("one"), Step("two"));
        var (late, early, beside, drain) = (Wait(one, 9), Wait(two, 5), Wait(one, 5), Wait(two, 7, drain: true));
        var waits = new FlowWakes();
        Assert.True(waits.None);
        Assert.Null(waits.First);

        foreach (var wait in new[] { late, early, beside, drain })
        {
            waits.Keep(wait);
        }

        Assert.Equal([early, beside, drain, late], waits.All);
        Assert.Same(early, waits.First);
        Assert.True(waits.LetGoOfTheRetry(two));
        Assert.False(waits.LetGoOfTheRetry(two));
        Assert.Equal([beside, drain, late], waits.All);
        waits.Woken(beside);
        Assert.Equal([drain, late], waits.All);
        Assert.Equal([late], waits.LetGo(one));
        Assert.Equal([], waits.LetGo(one));
        Assert.Equal([drain], waits.LetGo(two));
        Assert.True(waits.None);

        // Many wait at once: each is found first and let go of, or let go of by its step, for as much as where few do.
        long CostOfEach(int many)
        {
            var steps = Enumerable.Range(0, many).Select(at => Step("s" + at.ToString(System.Globalization.CultureInfo.InvariantCulture))).ToList();
            var kept = new FlowWakes();

            foreach (var step in steps)
            {
                kept.Keep(Wait(step, 5));
            }

            var cost = DssHarness.Core.Work.Counted(() =>
            {
                kept.Woken(kept.First!);
                _ = kept.LetGo(steps[^1]);
                Assert.True(kept.LetGoOfTheRetry(steps[1]));
            });
            Assert.Equal(many - 3, kept.All.Count());
            return cost;
        }

        Assert.Equal([7L, 7L, 7L], new[] { 10, 100, 1000 }.Select(CostOfEach));
    }

    /// <summary>
    /// The first of the loop's waits to end is the first by the time the clock has counted, whatever the time of day was set to
    /// since: a retry due in ten seconds comes before one of five minutes begun after the time of day was set back an hour, and
    /// one of a second begun after it was set ahead comes before both; each says when it ends by the time of day it began in.
    /// Red where the waits are ordered by the time of day: the loop waits for the five minutes alone, and the ten seconds pass
    /// with nothing woken.
    /// </summary>
    [Fact]
    public void TheFirstWaitToEnd_IsTheFirstByTheTimeCounted_WhateverTheTimeOfDayIsSetTo()
    {
        var clock = new SteppedWallClock(DateTimeOffset.UnixEpoch.AddHours(12));
        FlowInstance Step(string name) => new(name, DeclaredSteps.Alone(name), Spelt);

        var soon = FlowWake.Begun(clock, Step("soon"), TimeSpan.FromSeconds(10));
        clock.StepWall(TimeSpan.FromHours(-1));
        var later = FlowWake.Begun(clock, Step("later"), TimeSpan.FromMinutes(5), drain: true);
        clock.StepWall(TimeSpan.FromHours(3));
        var sooner = FlowWake.Begun(clock, Step("sooner"), TimeSpan.FromSeconds(1));

        var waits = new FlowWakes();
        waits.Keep(later);
        waits.Keep(soon);
        Assert.Same(soon, waits.First);
        waits.Keep(sooner);
        Assert.Equal([sooner, soon, later], waits.All);
        Assert.Equal(
            [DateTimeOffset.UnixEpoch.AddHours(14).AddSeconds(1), DateTimeOffset.UnixEpoch.AddHours(12).AddSeconds(10), DateTimeOffset.UnixEpoch.AddHours(11).AddMinutes(5)],
            waits.All.Select(wait => wait.At));
        Assert.Equal([false, false, true], waits.All.Select(wait => wait.Drain));
        Assert.True(FlowWake.Begun(clock, Step("now"), TimeSpan.Zero).Delay.IsCompleted);
    }

    /// <summary>
    /// How many of the run's own steps are paused, ended the run or were passed over is counted as each is taken and as
    /// each moves - never of an always step - and taken back as each moves out of it and as the run lets it go: the run is
    /// paused where one of its steps is, with no question open for it - a check paused on a plan update it raised - and
    /// failed where a failure that ended it stands.
    /// </summary>
    [Fact]
    public void TheRunsOwnStepsPausedOrFailed_AreCountedAsEachMoves_AndTakenBackAsEachMovesOut()
    {
        var kept = new FlowRunKept(Spelt);
        var check = new FlowInstance("item-check", DeclaredSteps.Alone("item-check", "validate-plan"), Spelt);
        var report = new FlowInstance("report", DeclaredSteps.Alone("report"), Spelt) { IsAlways = true };
        var resumed = new FlowInstance("gate", DeclaredSteps.Alone("gate"), Spelt) { State = FlowInstanceState.Failed, Failure = FlowFailure.EndedRun };

        kept.Take(check);
        kept.Take(report);
        kept.Take(resumed);
        Assert.Equal((0, 1, 0), (kept.Paused, kept.EndedRun, kept.PassedOver));

        check.State = FlowInstanceState.Paused;
        report.State = FlowInstanceState.Paused;
        Assert.Equal((1, 1, 0), (kept.Paused, kept.EndedRun, kept.PassedOver));

        // The resume's new attempt lets its failure go; the check runs again and fails, passed over; the always step fails.
        resumed.Failure = null;
        check.State = FlowInstanceState.Running;
        check.State = FlowInstanceState.Failed;
        check.Failure = FlowFailure.PassedOver;
        report.State = FlowInstanceState.Failed;
        report.Failure = FlowFailure.EndedRun;
        Assert.Equal((0, 0, 1), (kept.Paused, kept.EndedRun, kept.PassedOver));

        check.Failure = FlowFailure.EndedRun;
        Assert.Equal((0, 1, 0), (kept.Paused, kept.EndedRun, kept.PassedOver));

        // What the run takes back, it counts no more.
        resumed.Failure = FlowFailure.EndedRun;
        resumed.State = FlowInstanceState.Paused;
        Assert.Equal((1, 2, 0), (kept.Paused, kept.EndedRun, kept.PassedOver));

        HashSet<FlowInstance> gone = [check, report, resumed];
        kept.Forget(gone, _ => null);
        Assert.Equal((0, 0, 0), (kept.Paused, kept.EndedRun, kept.PassedOver));
    }

    /// <summary>
    /// What is kept of the run's instances as each changes is what they say read one by one, at every one of 2,000 changes:
    /// the steps that run and the instances that ask, in the order the run made them, whether a failure ended the run, which a
    /// person's <c>fail</c> ended it for good over and whether anything is unended, the endings that owe a raise - a handler their record holds owed or raised with no visit of
    /// it raised for the ending of the attempt each stands in, a visit that ended before the ending's own latest ending none -
    /// the steps that assumed, the first maker of each agent,
    /// the steps begun that name an agent they were given none of, and every set a question of the run is answered from
    /// (<see cref="KeptLooks"/>) - the visits each handler's bound counts among them, made in the scope their place is declared
    /// in, bound there or in the one around it, raised by an instance or by the id a record names, and the take-ins of each
    /// step sent back that have not ended, a failure settled or not among them, and what each instance raised for each attempt
    /// of it - as instances are made,
    /// change in any of it and are taken back.
    /// </summary>
    [Fact]
    public void WhatIsKeptAsEachChanges_IsWhatTheInstancesSay_AtEveryChange()
    {
        var random = new Random(20261212);
        var states = Enum.GetValues<FlowInstanceState>();
        var failures = Enum.GetValues<FlowFailure>();
        var kept = new FlowRunKept(Spelt);
        var made = new List<FlowInstance>();
        var top = new Scope(string.Empty, null, null, FlowValue.Missing, null, null, null);
        Scope[] scopes = [top, new Scope("items[0]", null, top, FlowValue.Missing, null, null, null)];
        var began = new DateTimeOffset(2026, 12, 12, 10, 0, 0, TimeSpan.Zero);

        for (var change = 0; change < 2_000; change++)
        {
            if (made.Count < 4 || made.Count < 12 && random.Next(10) == 0)
            {
                var name = $"s{change.ToString(System.Globalization.CultureInfo.InvariantCulture)}";
                var step = random.Next(6) switch
                {
                    3 => new WorkflowStep { Name = name, Type = "push" },
                    4 => new WorkflowStep { Name = name, Type = "reason", Raised = WorkflowStep.RaisedByPreExisting },
                    0 => new WorkflowStep { Name = name, Steps = [new WorkflowStep { Name = "in", Type = "orient" }] },
                    1 => new WorkflowStep { Name = name, Type = "build", In = "make" },
                    // Every other one a take-in of the recovery's source, so the take-ins kept for each step sent back change too.
                    _ => change % 2 == 0 ? new WorkflowStep { Name = name, Type = "orient" } : new WorkflowStep { Name = name, Type = "refresh", Of = WorkflowStep.OfSource },
                };

                // One in three is another visit of a step made before, held in the same scope or in another - a handler's
                // in the scope every visit of its place is declared in, and bound where they are, as the engine makes them:
                // in the scope it is declared in, or in the one around it that its then goes back to.
                var before = made.Count > 0 && random.Next(3) == 0 ? made[random.Next(made.Count)] : null;
                var declared = before is { BoundIn: not null } ? before.DeclaredScope : random.Next(4) == 0 ? null : scopes[random.Next(scopes.Length)];

                // One in four stands at a recovery's place, so the visits at work, and those each source's fix has, change too.
                made.Add(new FlowInstance(name, before?.Place ?? (random.Next(4) == 0 ? DeclaredSteps.Recovery(step) : DeclaredSteps.Alone(step)), Spelt)
                {
                    IsAlways = random.Next(4) == 0,
                    State = states[random.Next(states.Length)],
                    DeclaredScope = declared,
                    BoundIn = before is not null ? before.BoundIn : declared is null ? null : random.Next(3) switch { 0 => declared, 1 => declared.World ?? declared, _ => null },
                });
                kept.Take(made[^1]);
            }
            else if (random.Next(40) == 0)
            {
                var gone = made.Where(_ => random.Next(3) == 0).ToHashSet();
                kept.Forget(gone, _ => null);
                _ = made.RemoveAll(gone.Contains);
            }

            if (made.Count == 0)
            {
                continue;
            }

            var changed = made[random.Next(made.Count)];

            switch (random.Next(23))
            {
                case 8: changed.RaisedBy = random.Next(3) == 0 ? null : made[random.Next(made.Count)]; break;
                case 18: changed.RaisedByUpdate = random.Next(2) == 0 ? null : "u1"; break;
                case 9: changed.LeftBy = random.Next(3) == 0 ? null : made[random.Next(made.Count)].Id; break;
                case 10: changed.Issue = random.Next(3) == 0 ? null : IssueOf($"i{random.Next(2)}"); break;
                case 11: changed.Lingering = random.Next(2) == 0 ? [] : [(1, [])]; break;
                case 12: changed.OweAnIteration("u1"); break;
                case 13: changed.HandledBy = random.Next(2) == 0 ? null : "mend"; break;
                case 14: changed.StartedAt = random.Next(4) == 0 ? null : began.AddSeconds(random.Next(5)); break;
                case 15: changed.FinishedAt = random.Next(4) == 0 ? null : began.AddSeconds(random.Next(5)); break;
                case 16: (changed.EndedIn, changed.DrawnIn) = (random.Next(4), random.Next(2)); break;
                case 17: changed.Output = new JsonObject { [random.Next(2) == 0 ? "sha" : "course"] = random.Next(3) switch { 0 => "join", 1 => "duplicate", _ => "fix" } }; break;
                // A handler named as a step the run made, so the visits each ending raised answer it or not as they change.
                case 6: changed.Handlers = [.. Enumerable.Range(0, random.Next(3)).Select(_ => new FlowHandlerState(random.Next(3) == 0 ? "mend" : made[random.Next(made.Count)].Step.Name, FlowHandlerState.States[random.Next(FlowHandlerState.States.Count)]))]; break;
                case 0: (changed.Failure, changed.FailureSettled) = (random.Next(2) == 0 ? null : failures[random.Next(failures.Length)], change % 3 != 0); break;
                case 1: changed.WaitingQuestion = random.Next(2) == 0 ? null : "q1"; break;
                case 2: changed.EndedFor = random.Next(2) == 0 ? null : "u1"; break;
                case 3: changed.Made = random.Next(3) == 0 ? null : $"a{random.Next(3)}"; break;
                case 4: changed.Assumptions = random.Next(2) == 0 ? [] : [new AgentAssumption("it", "so", "why")]; break;
                case 5: changed.WorksIn = random.Next(2) == 0 ? null : "a1"; break;
                case 7: changed.EndedByQuestion = random.Next(2) == 0 ? null : "visitBound"; break;
                case 19: changed.State = states[random.Next(states.Length)]; break;
                case 20: changed.RaisedByRecord = random.Next(2) == 0 ? null : made[random.Next(made.Count)].Id; break;
                case 21: changed.RaisedByAttempt = random.Next(3); break;
                case 22: changed.Attempt = 1 + random.Next(2); break;
            }

            Assert.Equal(made.Where(one => one.State is FlowInstanceState.Running && !one.Step.IsGroup), kept.Running);
            Assert.Equal(made.Where(one => one.State is FlowInstanceState.Paused && one.WaitingQuestion is not null), kept.Asking);
            Assert.Equal(
                made.Where(one => one is { State: FlowInstanceState.Done or FlowInstanceState.Failed, DeclaredScope: { } scope }
                    && one.Handlers.Any(handler => handler.State is "owed" or "raised"
                        && !made.Any(visit => ReferenceEquals(visit.RaisedBy, one) && visit.Step.Name == handler.Handler && FlowCoordinator.RaisedForTheEnding(visit, scope, one.Attempt, one)))),
                kept.Owing);
            Assert.Equal(made.Where(one => one.Assumptions.Count > 0), kept.Assuming);
            Assert.Equal(
                made.Where(one => one is { WorksIn: null, Step.In: not null, State: FlowInstanceState.Running or FlowInstanceState.Paused or FlowInstanceState.Stopped }),
                kept.Unnamed);
            Assert.Equal(made.Any(one => one.Failure == FlowFailure.EndedRun), kept.EndedByAFailure);
            Assert.Equal(made.Where(one => one is { Failure: FlowFailure.EndedRun, EndedByQuestion: not null }), kept.EndedForGood);
            Assert.Equal(made.Any(one => FlowInstance.IsUnended(one.State, one.EndedFor, one.Failure)), kept.AnyUnended);
            Assert.Equal(
                (made.Count(one => !one.IsAlways && one.State is FlowInstanceState.Paused), made.Count(one => !one.IsAlways && one.Failure == FlowFailure.EndedRun), made.Count(one => !one.IsAlways && one.PassedOver)),
                (kept.Paused, kept.EndedRun, kept.PassedOver));
            Assert.All(["a0", "a1", "a2"], agent => Assert.Same(made.FirstOrDefault(one => one.Made == agent), kept.MakerOf(agent)));
            Assert.Equal(made, made.OrderBy(kept.MadeAt));
            KeptLooks.Hold(kept, made);
        }
    }

    /// <summary>
    /// A visit that ended done is kept within the scope it stands in and within each scope around it that a look down the
    /// groups declared between the two comes to it from, and within no other: a group declared at the top whose visit
    /// stands in an item of a loop - as a recovery's stands in the scope its source failed in - is kept within that item
    /// with what its block holds, and never within the scope around the item, from which a look down the declared groups
    /// comes to the loop alone; and a visit of that group taken inside its own block is kept within that block, never with
    /// what its own block holds, for a look from there stops at the group's members. A step's latest is read of these (<c>FlowCoordinator.EndedDoneLastOf</c>): one kept where no
    /// look finds it, or left out where one does, is another answer than the visits the run made give.
    /// </summary>
    [Fact]
    public void AVisitThatEndedDone_IsKeptWithinEachScopeALookDownTheDeclaredGroupsFindsItFrom_AndNoOther()
    {
        var definition = new WorkflowDefinition(
            "flow",
            new Dictionary<string, FlowAnswer>(),
            [],
            [],
            [],
            [
                new WorkflowStep { Name = "items", Steps = [new WorkflowStep { Name = "build", Type = "orient" }] },
                new WorkflowStep { Name = "fix", Steps = [new WorkflowStep { Name = "mend", Type = "orient" }] },
                new WorkflowStep { Name = "stage", Steps = [new WorkflowStep { Name = "work", Type = "orient" }] },
            ],
            "flow.yml");
        var kept = new FlowRunKept(Spelt);
        var ended = new DateTimeOffset(2026, 12, 19, 10, 0, 0, TimeSpan.Zero);
        var top = new Scope(string.Empty, null, null, FlowValue.Missing, null, null, null);
        var loop = Made("items", top);
        var item = new Scope("items[0]", loop.Place, top, FlowValue.Missing, 0, null, loop);
        loop.Children.Add(item);
        var build = Made("items.build", item);
        var fix = Made("fix", item);
        fix.OwnScope = new Scope("fix", fix.Place, item, FlowValue.Missing, null, null, null);
        var mend = Made("fix.mend", fix.OwnScope);
        var again = Made("fix", fix.OwnScope, "fix+2");
        again.OwnScope = new Scope("fix+2", again.Place, fix.OwnScope, FlowValue.Missing, null, null, null);
        var mendAgain = Made("fix.mend", again.OwnScope, "fix+2.mend");
        var stage = Made("stage", top);
        stage.OwnScope = new Scope("stage", stage.Place, top, FlowValue.Missing, null, null, null);
        var work = Made("stage.work", stage.OwnScope);
        FlowInstance[] made = [loop, build, fix, mend, again, mendAgain, stage, work];

        foreach (var one in made)
        {
            one.State = FlowInstanceState.Done;
            one.FinishedAt = ended;
        }

        Assert.Equal([fix], kept.DoneWithin(item, fix.Place));
        Assert.Empty(kept.DoneWithin(top, fix.Place));
        Assert.Equal([mend], kept.DoneWithin(fix.OwnScope, mend.Place));
        Assert.Equal([again], kept.DoneWithin(fix.OwnScope, fix.Place));
        Assert.Equal([mendAgain], kept.DoneWithin(again.OwnScope, mend.Place));
        Assert.Equal([mend], kept.DoneWithin(item, mend.Place));
        Assert.Empty(kept.DoneWithin(top, mend.Place));
        Assert.Equal([build], kept.DoneWithin(item, build.Place));
        Assert.Equal([build], kept.DoneWithin(top, build.Place));
        Assert.Equal([work], kept.DoneWithin(stage.OwnScope, work.Place));
        Assert.Equal([work], kept.DoneWithin(top, work.Place));
        KeptLooks.Hold(kept, made);

        FlowInstance Made(string path, Scope scope, string? id = null)
        {
            var one = new FlowInstance(id ?? path, definition.PlaceOf(path), Spelt) { DeclaredScope = scope };
            kept.Take(one);
            return one;
        }
    }

    /// <summary>
    /// Each question the run asks of its instances looks at those that answer it and at no other: asked of one of them, it
    /// takes as many steps where the run made a hundred thousand as where it made ten, each of those in every state, done,
    /// failed, raised by another and holding an issue of its own - and as many triages of the asked issue that failed, which hold
    /// nothing (FlowRunKept.HoldingIssue).
    /// </summary>
    [Fact]
    public void AQuestionOfTheRunsInstances_LooksAtThoseThatAnswerItAlone_HoweverManyTheRunMade()
    {
        var states = Enum.GetValues<FlowInstanceState>();
        var began = new DateTimeOffset(2026, 12, 12, 10, 0, 0, TimeSpan.Zero);

        long LooksAmong(int others)
        {
            var kept = new FlowRunKept(Spelt);
            var scope = new Scope(string.Empty, null, null, FlowValue.Missing, null, null, null);
            var other = new Scope("items[0]", null, null, FlowValue.Missing, null, null, null);
            var fixOf = new WorkflowStep { Name = "triage", Type = "reason", Raised = WorkflowStep.RaisedByPreExisting };
            var reporter = new FlowInstance("build", DeclaredSteps.Alone("build"), Spelt) { DeclaredScope = scope, StartedAt = began };
            var visit = new FlowInstance("build+2", reporter.Place, Spelt) { DeclaredScope = scope, State = FlowInstanceState.Done, StartedAt = began.AddSeconds(1), FinishedAt = began, LeftBy = "mend", AnsweredFor = other.Id };
            var triage = new FlowInstance("triage", DeclaredSteps.Alone(fixOf), Spelt) { DeclaredScope = scope, RaisedBy = reporter, Issue = IssueOf("the hole") };

            kept.Take(reporter);
            kept.Take(visit);
            kept.Take(triage);

            for (var at = 0; at < others; at++)
            {
                var name = $"s{at.ToString(System.Globalization.CultureInfo.InvariantCulture)}";
                var raiser = new FlowInstance(name, DeclaredSteps.Alone(name), Spelt) { DeclaredScope = other, State = FlowInstanceState.Done, FinishedAt = began, AnsweredFor = other.Id };
                kept.Take(raiser);
                kept.Take(new FlowInstance($"{name}.t", DeclaredSteps.Alone(fixOf with { Name = name }), Spelt)
                {
                    DeclaredScope = other,
                    RaisedBy = raiser,
                    LeftBy = name,
                    State = states[at % states.Length],
                    Issue = IssueOf(name),
                });

                // A triage of the same issue that failed holds nothing: a look for what holds it never meets it.
                kept.Take(new FlowInstance($"{name}.f", DeclaredSteps.Alone(fixOf with { Name = $"{name}f" }), Spelt)
                {
                    DeclaredScope = other,
                    RaisedBy = raiser,
                    State = FlowInstanceState.Failed,
                    Issue = IssueOf("the hole"),
                });
            }

            return Work.Counted(() =>
            {
                Assert.Equal([reporter, visit], kept.VisitsOf(reporter.Place));
                Assert.Equal([visit, reporter], kept.VisitsIn(scope, "build").Newest);
                Assert.Equal([triage], kept.RaisedBy(reporter));
                Assert.Equal([visit], kept.LeftBy("mend"));
                Assert.Equal([visit], kept.AnsweredFor(scope, "build", other.Id));
                Assert.Equal([], kept.AnsweredFor(scope, "build", "items[1]"));
                Assert.Equal([triage], kept.HoldingIssue(IssueOf("the hole")));
                Assert.Equal([triage], kept.HoldingIssue(IssueOf("the hole"), reporter));
                Assert.Equal([visit], kept.DoneMade(reporter.Step));
                Assert.Equal([], kept.Triages.MadeBefore(triage));
                Assert.Equal([visit], kept.Started.Since(began.AddSeconds(1)));
                Assert.Equal([visit, reporter], kept.Started.Since(began));
                Assert.Equal(began, kept.Started.First);
                Assert.Equal([visit], kept.VisitsOf(reporter.Place).MadeAfter(reporter));
            });
        }

        var alone = LooksAmong(10);
        Assert.True(alone > 0, "a look at an instance counts as no step");
        LinearWork.AtAnySize(size => Assert.Equal(alone, LooksAmong(size)));
    }

    /// <summary>An issue of its own title, at the one place.</summary>
    /// <summary>
    /// An issue is its title at its place, as each report wrote them: a report of the same title at the same place is of the
    /// issue whatever else it says - its description, its evidence, whether it blocks - and the instance that holds it is
    /// found by it; one of the same title at another place, or of another title at the place, is another issue, and finds
    /// none. Red where the issue's key reads more of a report, or less, than its title at its place.
    /// </summary>
    [Fact]
    public void AnIssue_IsItsTitleAtItsPlace_WhateverElseItsReportSays()
    {
        var kept = new FlowRunKept(Spelt);
        var scope = new Scope(string.Empty, null, null, FlowValue.Missing, null, null, null);
        var fixOf = new WorkflowStep { Name = "triage", Type = "reason", Raised = WorkflowStep.RaisedByPreExisting };
        var issue = IssueOf("the hole");
        var triage = new FlowInstance("triage", DeclaredSteps.Alone(fixOf), Spelt) { DeclaredScope = scope, Issue = issue };
        var reworded = issue with { Description = "the parser drops a token", Evidence = "a test of it", Blocks = true };

        kept.Take(triage);

        Assert.Equal(issue.Key(), reworded.Key());
        Assert.Equal([triage], kept.OfIssue(reworded));
        Assert.NotEqual(issue.Key(), (issue with { Where = "src/Lexer.cs" }).Key());
        Assert.Empty(kept.OfIssue(issue with { Where = "src/Lexer.cs" }));
        Assert.NotEqual(issue.Key(), IssueOf("the gap").Key());
        Assert.Empty(kept.OfIssue(IssueOf("the gap")));
    }

    /// <summary>
    /// What a question of the run's instances answers where nothing is kept for it is no store: the same empty order for
    /// every such question, which no reader can put into - the order a reader is handed has no way to put or take out - and
    /// which stays empty however the run grows, each instance kept where it is asked of alone. Red where the empty answer is
    /// one that can be stored into: a put through it would be found by every question that finds nothing.
    /// </summary>
    [Fact]
    public void WhatIsAnsweredWhereNothingIsKept_IsNoStore_AndStaysEmpty()
    {
        var kept = new FlowRunKept(Spelt);
        var scope = new Scope(string.Empty, null, null, FlowValue.Missing, null, null, null);
        var build = new FlowInstance("build", DeclaredSteps.Alone("build"), Spelt) { DeclaredScope = scope };
        var test = DeclaredSteps.Alone("test");
        var none = kept.VisitsOf(test);

        Assert.Same(FlowMadeOrder.None, none);
        Assert.IsNotType<FlowMadeOrder.Stored>(FlowMadeOrder.None);
        Assert.Null(typeof(FlowMadeOrder).GetMethod(nameof(FlowMadeOrder.Stored.Put)));
        Assert.Null(typeof(FlowMadeOrder).GetMethod(nameof(FlowMadeOrder.Stored.TakeOut)));

        kept.Take(build);

        Assert.Equal([build], kept.VisitsOf(build.Place));
        Assert.Empty(kept.VisitsOf(test));
        Assert.Empty(FlowMadeOrder.None);
        Assert.Same(FlowMadeOrder.None, kept.RaisedBy(build));
    }

    private static FlowPreExistingReport IssueOf(string title) => new(title, "it is wrong", "src/Parser.cs", "a run of it", Blocks: false);

    /// <summary>
    /// Instances held and let go out of the order the run made them - a visit's checks ending in the reverse of it, then let
    /// go from the first made, as a visit of the recovery keeps the checks of it that stand done - are each one look, 10 or
    /// 1,000 alike, and read back in the order the run made them; one held already, or let go already, changes nothing. Red
    /// where holding or letting one go goes over what stands beside it.
    /// </summary>
    /// <param name="checks">How many checks end.</param>
    [Theory]
    [InlineData(10)]
    [InlineData(1_000)]
    public void ChecksEndingOutOfTheOrderTheRunMadeThem_AreEachOneLook_AndReadBackInThatOrder(int checks)
    {
        var made = Enumerable.Range(1, checks)
            .Select(at => new FlowInstance($"check{at.ToString(System.Globalization.CultureInfo.InvariantCulture)}", DeclaredSteps.Alone("check", "validate-plan"), Spelt) { MadeAt = at })
            .ToList();
        var kept = new FlowMadeOrder.Stored();

        Assert.Equal(checks, Work.Counted(() =>
        {
            foreach (var check in Enumerable.Reverse(made))
            {
                Assert.True(kept.Hold(check, held: true));
            }
        }));
        Assert.Equal(made, kept);
        Assert.False(kept.Hold(made[0], held: true));

        Assert.Equal(checks, Work.Counted(() =>
        {
            foreach (var check in made)
            {
                Assert.True(kept.Hold(check, held: false));
            }
        }));
        Assert.False(kept.Hold(made[0], held: false));
        Assert.Empty(kept);
    }

    /// <summary>
    /// Every member of an instance, and of the scope its record speaks for, that can change - each with a setter, and each
    /// collection changed in place - either tells what the run keeps as it changes, so the next change of the run says the
    /// instance again, or stands in the list below of those no record says: a member made anew chooses one, or this row is
    /// red. One set to what it was tells nothing, and one the list names changes nothing of the instance's record, so a
    /// member a record comes to say leaves the list. What a type keeps to itself, in a field of its own, is named too: its
    /// own method tells.
    /// </summary>
    [Fact]
    public void EveryMemberARecordSays_TellsAsItChanges_AndEveryOtherIsListedAsOneNoRecordSays()
    {
        // What a session holds in memory of an instance: its runner and how it is stopped, its claims, what it was told of its
        // legs while it ran, the scopes it holds and stands in, the
        // group that took its failure, what its own record said last of its agent's pause, which attempt was shown the open problems (a session that takes the run up shows them again),
        // and what a resume reads once. Whether a launch of the run under way began is one of
        // them: what a record says of it is its measure's, which tells - the answer that lets the attempt go on sets it there
        // (FlowStepAttempt.GoesOn) and the ending of the run takes it from there, each in the change that is written - and a
        // crash between the two loses nothing, for the resume reads the launch of the step's own stream, never of this.
        // The visit that made a question's plan before another is worked out alike as each is made and as a resume reads them back:
        // the last before it whose record names that question (FlowInstance.PlansFor).
        string[] unsaid =
        [
            nameof(FlowInstance.MadeAt),
            nameof(FlowInstance.Recorded),
            nameof(FlowInstance.Kept),
            nameof(FlowInstance.Processes),
            nameof(FlowInstance.FromResume),
            nameof(FlowInstance.Stoppable),
            nameof(FlowInstance.Runner),
            nameof(FlowInstance.RunnersAnswer),
            nameof(FlowInstance.AnswerKeeps),
            nameof(FlowInstance.ToMend),
            nameof(FlowInstance.Draining),
            nameof(FlowInstance.HandedOff),
            nameof(FlowInstance.HandoffTakenIn),
            nameof(FlowInstance.Launch),
            nameof(FlowInstance.TimeLimit),
            nameof(FlowInstance.PastTimeLimit),
            nameof(FlowInstance.HasASeat),
            nameof(FlowInstance.GoesOnFrom),
            nameof(FlowInstance.PlannedBefore),
            nameof(FlowInstance.PausedAt),
            nameof(FlowInstance.PausedSaid),
            nameof(FlowInstance.DeclaredScope),
            nameof(FlowInstance.GroupOf),
            nameof(FlowInstance.Children),
            nameof(FlowInstance.ExtraIterations),
            nameof(FlowInstance.Telling),
            nameof(FlowInstance.HeldClaims),
            nameof(FlowInstance.Lingering),
            nameof(FlowInstance.LegsInCopies),
            nameof(FlowInstance.LegsInTree),
            nameof(FlowInstance.CopiesMade),
            nameof(FlowInstance.LegsEnded),
            nameof(FlowInstance.EveryLegPlaced),
            nameof(FlowInstance.BoundIn),
            nameof(FlowInstance.FailureSettled),
            nameof(FlowInstance.FailureTakenBy),
            nameof(FlowInstance.ShownOpenIn),
        ];

        // An engine whose run never begins, which makes the record of an instance as it stands.
        var engine = TestAdvice.Coordinator(WorkflowFileParser.Parse("workflows/flow/flow.yml", "name: flow\nsteps:\n  - name: build\n    type: build\n"), new NoRunner(), new NoRunner());

        Held(unsaid, ["_answers", "_tookFailuresOf", "_owedIterationBy", "_owingAnIteration", "_owedFrom", nameof(FlowInstance.Hold)], () =>
        {
            var (kept, instance) = Taken();
            return (instance, () => IsTold(kept, instance), () => SaidOf(instance));
        });

        // The item is the instance's own too, which its record says; the update a piece of which ends the scope is said by the
        // instance's EndedFor; and the instance itself is set as the scope's is made.
        string[] unsaidOfAScope =
        [
            nameof(Scope.ItemAround),
            nameof(Scope.Item),
            nameof(Scope.WorkItemKind),
            nameof(Scope.Piece),
            nameof(Scope.EndingFor),
            nameof(Scope.AgainIn),
            nameof(Scope.Began),
            nameof(Scope.OpenedAgain),
            nameof(Scope.GroupInstance),
            nameof(Scope.OwnGroupInstance),
            nameof(Scope.Number),
            nameof(Scope.Visits),
            nameof(Scope.ExtraVisits),
            nameof(Scope.OwnKeyRead),
            nameof(Scope.UseParams),
        ];

        foreach (var own in new[] { false, true })
        {
            // What it holds and drew is changed by its own methods, which tell the run's schedule; no record says either.
            // The recovery around the scope's parent (_recoveryOutside) and the outermost item around it (_itemOutside), each read
            // once as the scope is made and never changed, have nothing to tell.
            Held(unsaidOfAScope, ["_recoveryOutside", "_itemOutside", "_watch", "_members", "_instantiated"], () =>
            {
                var (kept, instance) = Taken();
                var scope = new Scope("items[0]", DeclaredSteps.Alone("items"), null, FlowValue.Missing, 0, null, null);

                if (own)
                {
                    instance.OwnScope = scope;
                }
                else
                {
                    instance.ScopeOf = scope;
                }

                // One assignment links the two.
                Assert.Same(instance, own ? scope.OwnGroupInstance : scope.GroupInstance);
                Assert.True(IsTold(kept, instance), "an instance given its scope tells nothing");
                return (scope, () => IsTold(kept, instance), () => SaidOf(instance));
            });
        }

        // The answers are given by a method of their own, which hands out a new list each time.
        var (answersKept, answered) = Taken();
        answered.Answered(new FlowAnswerGiven("q1", "retry"));
        Assert.True(IsTold(answersKept, answered), "an answer given tells nothing");

        // A hold is taken by a method of its own, which keeps it as all that changed (FlowInstance.TakeHold).
        var (holdKept, held) = Taken();
        var (hold, measured) = FlowStepHold.Of(held.Id, held.Measure, held.Attempt, ["the graph of 'main'"], [], DateTimeOffset.UnixEpoch);
        held.TakeHold(hold, measured);
        Assert.Same(hold, held.Hold);
        Assert.True(IsTold(holdKept, held), "a hold taken tells nothing");

        string SaidOf(FlowInstance instance) => NothingUnsaid.TextOf(engine.SnapshotStepOf(instance, [], instance.Measure));

        static (FlowRunKept Kept, FlowInstance Instance) Taken()
        {
            var kept = new FlowRunKept(Spelt);
            var instance = new FlowInstance("build", DeclaredSteps.Alone("build", "build"), Spelt);
            kept.Take(instance);
            Assert.True(IsTold(kept, instance), "an instance made is said at the next change");
            Assert.False(IsTold(kept, instance), "an instance nothing changed is said again");
            return (kept, instance);
        }

        // Whether the next change says the instance: asked, it is said.
        static bool IsTold(FlowRunKept kept, FlowInstance instance)
        {
            var told = false;

            _ = kept.Say(changed =>
            {
                told |= ReferenceEquals(changed, instance);
                return new FlowSnapshotStep(changed.Id, changed.Place, null, false, changed.State, 1, 1, null, null, null, null, null, null, null, null, null, null, null, null, null, FlowValue.Missing, null, null, [], []);
            });

            return told;
        }
    }

    /// <summary>
    /// A set the run keeps that holds an instance a change said otherwise than a look at that instance says - here a step not
    /// stopped put among the stopped as the pass that said it gives its place to what it frees, and taken out again after - is
    /// seen at that very turn, at the cost of the instances the changes since the pass before said (<see cref="KeptLooks.Freed"/>):
    /// it fails over what a look at the run whole fails over then. Red where the look leaves what a change said to the read the
    /// engine is given once it is done with, which finds every set as the run left it: whole again.
    /// </summary>
    [Fact]
    public async Task AKeptSetThatHoldsAnInstanceOtherwiseThanItWasSaid_IsSeenAsThePassThatSaidItFreesWhatItFrees()
    {
        var kept = new KeptLooks();
        var unsaid = new NothingUnsaid(kept.Said);
        var turns = new NothingOutOfTurn(kept);
        string? said = null;
        var (doctored, seen, alone) = (false, (Exception?)null, (Exception?)null);
        var coordinator = new FlowCoordinator(
            TestAdvice.Named(WorkflowFileParser.Parse("workflows/flow/flow.yml", "name: flow\nsteps:\n  - name: one\n    type: orient\n  - name: two\n    type: orient\n    dependsOn: [one]\n")),
            new Passing(),
            new Passing(),
            new JumpingClock(),
            advisor: TestAdvice.None)
        {
            Looks = new FlowLooks(
                Taken: (taken, read) =>
                {
                    unsaid.Look(taken, read);
                    said = taken.About?.Instance ?? said;
                },
                Scheduled: (turn, run) =>
            {
                if (seen is not null)
                {
                    return;
                }

                // The first pass that frees what it frees, after a change said a step that is not stopped.
                if (!doctored && turn.Kind is FlowTurnKind.Freed && said is { } id && run.InstanceOf(id) is { State: not FlowInstanceState.Stopped } one)
                {
                    var stopped = (FlowMadeOrder.Stored)run.Kept.Stopped;
                    doctored = true;
                    stopped.Put(one);
                    alone = Record.Exception(() => KeptLooks.Hold(run));
                    seen = Record.Exception(() => turns.Look(turn, run)) ?? new InvalidOperationException("the pass was looked at and nothing was seen");
                    stopped.TakeOut(one);
                    return;
                }

                turns.Look(turn, run);
                said = turn.Kind is FlowTurnKind.Freed ? null : said;
            }),
        };

        Assert.Equal(FlowRunStatus.Done, (await coordinator.RunAsync(TestContext.Current.CancellationToken)).Status);
        Assert.True(doctored);
        Assert.StartsWith("what the run keeps as Stopped is ", alone?.Message, StringComparison.Ordinal);
        Assert.Equal(alone!.Message, seen!.Message);

        // As the run left it, every set holds what a look over every instance finds.
        kept.End();
    }

    /// <summary>A runner that ends each step done at once, and the facts of runners that write no tree.</summary>
    private sealed class Passing : IFlowStepRunner, IFlowRunnerFacts
    {
        public Task<FlowStepResult> RunAsync(FlowStepRun run, CancellationToken cancellationToken)
            => Task.FromResult(FlowStepResult.Ended(passed: true, DssHarness.Core.Results.HarnessExit.Success, output: null));

        public Task<string?> HandoffAsync(FlowStepRun run, CancellationToken cancellationToken) => Task.FromResult<string?>(null);

        public bool WritesTree(string runner) => false;
    }

    /// <summary>A runner of no step, and the facts of none.</summary>
    private sealed class NoRunner : IFlowStepRunner, IFlowRunnerFacts
    {
        public Task<FlowStepResult> RunAsync(FlowStepRun run, CancellationToken cancellationToken) => throw new InvalidOperationException("no step runs here");

        public Task<string?> HandoffAsync(FlowStepRun run, CancellationToken cancellationToken) => throw new InvalidOperationException("no step runs here");

        public bool WritesTree(string runner) => false;
    }

    /// <summary>
    /// A telling added to a step told by as many plan updates as a run takes is one step, whatever the step holds: counted
    /// by what it allocates, none past the step's own tellings, where a copy of them would allocate their whole list -
    /// and what was read before stands as it was. Red where a telling copies the whole list to add itself
    /// (FlowStepTellings.Take).
    /// </summary>
    [Fact]
    public void ATellingAddedToAStepToldByManyUpdates_CopiesNoneBeforeIt_AndWhatWasReadStands()
    {
        var step = new FlowInstance("build", DeclaredSteps.Alone("build"), Spelt);
        var at = DateTimeOffset.UnixEpoch;

        // Ten thousand tellings leave room for more: the next is added where the list has room.
        for (var each = 0; each < 10_000; each++)
        {
            step.ToldAlso(new FlowStepTold(FlowUpdateIds.Of(each + 1), at, FlowStepTold.ByMessage));
        }

        var read = step.ToldEntries;
        var next = new FlowStepTold(FlowUpdateIds.Of(10_001), at, FlowStepTold.InAPrompt);
        var before = GC.GetAllocatedBytesForCurrentThread();
        step.ToldAlso(next);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.True(allocated < 1_000, $"adding one telling allocated {allocated} bytes");
        Assert.Equal((10_000, 10_001), (read.Count, step.ToldEntries.Count));
        Assert.Equal(next, step.ToldEntries[^1]);
        Assert.Same(step.ToldEntries, step.ToldEntries);
    }

    /// <summary>
    /// Tellings of one update that reached a step the same way are taken out the first first, each once, those of another
    /// way passed by, and one more than stand is refused: what stands is read in the order it was made. Red where a telling
    /// taken out stands on to be taken out again (FlowStepTellings.Take).
    /// </summary>
    [Fact]
    public void TellingsOfOneUpdateTheSameWay_AreTakenOutTheFirstFirst_EachOnce()
    {
        var first = DateTimeOffset.UnixEpoch;
        var tellings = new FlowStepTellings();
        FlowStepToldLine Told(int minute, string how) => new("u1", first.AddMinutes(minute), how);
        var takenOut = new FlowStepToldLine("u1", first.AddMinutes(9), null, FlowStepTold.ByMessage);

        foreach (var line in new[] { Told(1, FlowStepTold.ByMessage), Told(2, FlowStepTold.InAPrompt), Told(3, FlowStepTold.ByMessage), takenOut })
        {
            Assert.Null(tellings.Take(line));
        }

        Assert.Equal([(2, FlowStepTold.InAPrompt), (3, FlowStepTold.ByMessage)], tellings.Entries.Select(one => ((one.At - first).Minutes, one.How)));
        Assert.Null(tellings.Take(takenOut));
        Assert.False(tellings.Stands("u1", FlowStepTold.ByMessage));
        Assert.Equal([(2, FlowStepTold.InAPrompt)], tellings.Entries.Select(one => ((one.At - first).Minutes, one.How)));
        Assert.Equal("it takes out a telling of 'u1' that reached the step by a message, and none stands", tellings.Take(takenOut));
        Assert.Equal(5, tellings.Lines.Count);
    }

    /// <summary>
    /// A visit drawn again under the id of one a stop took back takes every member its attempts carry
    /// (<see cref="FlowInstance.Carried"/>) - the attempt's number, its first start, its measure, its handoff, its answers,
    /// skills and assumptions, its targets, the agent it names, the issues it owes and the rest a new attempt keeps - and
    /// nothing else: no member of the ending it was taken back with, of its place or of a running attempt. Every member
    /// that can be set is set on the visit taken back, so a member the list leaves out, or one it names that is not carried,
    /// is seen.
    /// </summary>
    [Fact]
    public void AVisitDrawnAgainInThePlaceOfOneTakenBack_TakesWhatItsAttemptsCarry_AndNothingElse()
    {
        const BindingFlags Any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        var type = typeof(FlowInstance);
        var members = type.GetProperties(Any)
            .Where(property => property.SetMethod is { } set && !set.ReturnParameter.GetRequiredCustomModifiers().Contains(typeof(IsExternalInit)) && property.Name != nameof(FlowInstance.Kept))
            .Select(property => (property.Name, Type: property.PropertyType, Set: (Action<object, object?>)property.SetValue, Get: (Func<object, object?>)property.GetValue))
            .Concat(type.GetFields(Any)
                .Where(field => !field.IsPrivate && !field.IsInitOnly)
                .Select(field => (field.Name, Type: field.FieldType, Set: (Action<object, object?>)field.SetValue, Get: (Func<object, object?>)field.GetValue)))
            .ToList();
        var earlier = new FlowInstance("build", DeclaredSteps.Alone("build"), Spelt);
        var fresh = new FlowInstance("build", DeclaredSteps.Alone("build"), Spelt);
        var next = new FlowInstance("build", DeclaredSteps.Alone("build"), Spelt);

        foreach (var (_, of, set, get) in members)
        {
            set(earlier, Other(of, get(earlier)));
        }

        earlier.Answered(new FlowAnswerGiven("q1", "retry"));
        next.TakeTheAttemptsOf(earlier);

        // Every member the list names is one there is, and Answers, which only an answer sets, is among them.
        Assert.Empty(FlowInstance.Carried.Except([.. members.Select(member => member.Name), nameof(FlowInstance.Answers)], StringComparer.Ordinal));
        Assert.Equal(earlier.Answers, next.Answers);

        foreach (var (name, _, _, get) in members)
        {
            var carried = FlowInstance.Carried.Contains(name, StringComparer.Ordinal);
            Assert.True(Equals(get(carried ? earlier : fresh), get(next)), $"{type.Name}.{name} is {(carried ? "carried to" : "no member the attempts carry, yet reaches")} the visit drawn in its place as {(carried ? "it is not" : "it was set")}");
        }
    }

    /// <summary>
    /// A visit's attempts carry what the next takes where one of them began, or where it is a retry: one made after a
    /// refusal that ended its attempt before it began holds the answers that made it and its number, which a redraw keeps.
    /// A first attempt that never began carries nothing - not even issues set owed on it, for only an attempt's ending owes
    /// any, and so no run has a first attempt that never began owe them.
    /// </summary>
    [Fact]
    public void AVisitCarriesItsAttempts_WhereOneBeganOrItIsARetry_NeverAFirstAttemptThatNeverBegan()
    {
        var fresh = new FlowInstance("build", DeclaredSteps.Alone("build"), Spelt);
        var owing = new FlowInstance("build", DeclaredSteps.Alone("build"), Spelt)
        {
            IssuesOwed = [new FlowPreExistingReport("a hole", "what it is", "src/Parser.cs", "read the file and saw it", Blocks: false)],
        };
        var began = new FlowInstance("build", DeclaredSteps.Alone("build"), Spelt) { StartedAt = DateTimeOffset.UnixEpoch };
        var retried = new FlowInstance("build", DeclaredSteps.Alone("build"), Spelt) { Attempt = 2 };

        Assert.Equal([false, false, true, true], new[] { fresh, owing, began, retried }.Select(instance => instance.CarriesAttempts));
    }

    /// <summary>
    /// Holds every member of what <paramref name="made"/> makes that can change to telling, or to standing in
    /// <paramref name="unsaid"/> - which names none that does not, and none there is not - and changing nothing of the
    /// instance's record; and every field the type keeps to itself to standing in <paramref name="ownTold"/>, with
    /// each property a method of its own sets otherwise than through Set.
    /// </summary>
    /// <param name="unsaid">The members no record says.</param>
    /// <param name="ownTold">The fields the type keeps to itself, and the properties it alone sets, whose own methods tell as they change.</param>
    /// <param name="made">One to change a member of, whether it told since it was asked last, and what the record of its instance says as it stands.</param>
    private static void Held(IReadOnlyList<string> unsaid, IReadOnlyList<string> ownTold, Func<(object Of, Func<bool> Told, Func<string> Said)> made)
    {
        const BindingFlags Any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        var type = made().Of.GetType();
        var settable = type.GetProperties(Any)
            .Where(property => property.SetMethod is { } set && !set.ReturnParameter.GetRequiredCustomModifiers().Contains(typeof(IsExternalInit)))
            .Select(property => (property.Name, Type: property.PropertyType, Set: (Action<object, object?>)property.SetValue, Get: (Func<object, object?>)property.GetValue))
            .Concat(type.GetFields(Any)
                .Where(field => !field.IsPrivate && !field.IsInitOnly)
                .Select(field => (field.Name, Type: field.FieldType, Set: (Action<object, object?>)field.SetValue, Get: (Func<object, object?>)field.GetValue)))
            .ToList();
        var inPlace = type.GetProperties(Any).Where(property => property.SetMethod is null && ChangesInPlace(property.PropertyType)).Select(property => property.Name)
            .Concat(type.GetFields(Any).Where(field => !field.IsPrivate && field.IsInitOnly && ChangesInPlace(field.FieldType)).Select(field => field.Name))
            .ToList();

        Assert.NotEmpty(settable);
        Assert.Empty(inPlace.Except(unsaid, StringComparer.Ordinal));
        Assert.Empty(unsaid.Except(settable.Select(member => member.Name).Concat(inPlace), StringComparer.Ordinal));

        // What the compiler makes for a property or a constructor's parameter is named with a '<'.
        var ownSet = type.GetProperties(Any).Where(property => property.SetMethod is { IsPrivate: true }).Select(property => property.Name).ToHashSet(StringComparer.Ordinal);
        Assert.Equal(ownTold.Where(name => !ownSet.Contains(name)), type.GetFields(Any).Where(field => field.IsPrivate && !field.Name.StartsWith('<')).Select(field => field.Name));

        foreach (var name in inPlace)
        {
            var (one, told, said) = made();
            SaysNothing(name, told, said, () => AddOne(type.GetProperty(name, Any)?.GetValue(one) ?? type.GetField(name, Any)!.GetValue(one)!));
        }

        foreach (var (name, of, set, get) in settable)
        {
            var (one, told, said) = made();

            if (ownTold.Contains(name, StringComparer.Ordinal))
            {
                continue;
            }

            if (unsaid.Contains(name, StringComparer.Ordinal))
            {
                if (name != nameof(FlowInstance.Kept))
                {
                    SaysNothing(name, told, said, () => set(one, Other(of, get(one))));
                }

                continue;
            }

            set(one, get(one));
            Assert.False(told(), $"{type.Name}.{name}, set to what it was, tells");
            set(one, Other(of, get(one)));
            Assert.True(told(), $"{type.Name}.{name} changes and tells nothing: it sets through Set, or stands among the members no record says");
        }

        // A member the list names, changed: nothing is told, and the instance's record reads as it did.
        void SaysNothing(string name, Func<bool> told, Func<string> said, Action change)
        {
            var stood = said();
            change();
            Assert.False(told(), $"{type.Name}.{name} stands among the members no record says, and tells");
            Assert.True(stood == said(), $"{type.Name}.{name} stands among the members no record says, and the record says it:\n{stood}\n{said()}");
        }

        // One more entry in a collection changed where it stands.
        static void AddOne(object collection)
        {
            var add = collection.GetType().GetMethods().Single(method => method.Name == "Add");
            _ = add.Invoke(collection, [.. add.GetParameters().Select(parameter => Other(parameter.ParameterType, null))]);
        }

        // A collection handed out to be changed where it stands, which no setter sees.
        static bool ChangesInPlace(Type of)
            => typeof(IEnumerable).IsAssignableFrom(of) && of != typeof(string) && !of.Name.StartsWith("IReadOnly", StringComparison.Ordinal) && !of.Name.StartsWith("IEnumerable", StringComparison.Ordinal);
    }

    /// <summary>A value of <paramref name="type"/> other than <paramref name="was"/>: what a member is set to.</summary>
    private static object? Other(Type type, object? was)
    {
        var held = Nullable.GetUnderlyingType(type) ?? type;

        return held switch
        {
            _ when held == typeof(string) => "other",
            _ when held == typeof(bool) => was is not true,
            _ when held == typeof(int) => (was as int? ?? 0) + 1,
            _ when held == typeof(long) => (was as long? ?? 0) + 1,
            _ when held == typeof(DateTimeOffset) => new DateTimeOffset(2026, 12, 12, 10, 0, 0, TimeSpan.Zero),
            _ when held == typeof(FlowValue) => FlowValue.Of("other"),
            _ when held == typeof(JsonNode) || held == typeof(JsonObject) => new JsonObject(),
            _ when held == typeof(FlowInstance) => new FlowInstance("other", DeclaredSteps.Alone("other"), Spelt),
            _ when held == typeof(Scope) => new Scope("other", DeclaredSteps.Alone("other"), null, FlowValue.Missing, null, null, null),
            _ when held == typeof(CancellationTokenSource) => new CancellationTokenSource(),
            _ when held == typeof(Task) => Task.FromResult(0),
            _ when held.IsEnum => Enum.GetValues(held).Cast<object>().First(value => !value.Equals(was)),
            _ when held == typeof(FlowOrigin) => new FlowOrigin(FlowOriginKind.Value, "other", 1),
            _ when held == typeof(IReadOnlyDictionary<string, FlowOrigin>) => new Dictionary<string, FlowOrigin>(StringComparer.Ordinal) { ["other"] = new(FlowOriginKind.Value, "other", 1) },
            _ when held.IsInterface => Array.CreateInstance(held.GetGenericArguments()[0], 1),
            _ when held.IsValueType => Activator.CreateInstance(held),
            _ => RuntimeHelpers.GetUninitializedObject(held),
        };
    }
}
