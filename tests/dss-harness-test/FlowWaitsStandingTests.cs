using DssHarness.Core.Orchestration.Flow;

namespace DssHarness.Tests;

/// <summary>
/// What holds whole classes of a run's steps (<see cref="FlowWaitsStanding"/>): the one table of each class's word, the turns a
/// line of the run's step log says once for every step they hold and a reader folds back to what the engine holds, and a
/// step's wait split at each turn that applied to it, as the engine and a reader of the records alike tell it. That the run
/// is read back as its engine holds it after every write of every engine's row is <see cref="StepsLogHeld"/>'s; that a turn
/// costs one entry however many steps it holds is <see cref="FlowStepsLogTests"/>'.
/// </summary>
public sealed class FlowWaitsStandingTests
{
    private static readonly DateTimeOffset Opened = new(2026, 12, 12, 12, 0, 0, TimeSpan.Zero);

    /// <summary>
    /// The word each class of step is held on, by what holds the run: a hard stop holds every class on the resume, and so does
    /// a pause under way, but for the always steps that do not reason once its always phase has begun; an always step waits
    /// for the always phase, then for an issue's work beside it; an ordinary step waits on the stop while a failure ends the
    /// run; nothing holds a class the run lets go.
    /// </summary>
    [Theory]
    [InlineData(true, false, false, false, false, "the resume", "the resume", "the resume")]
    [InlineData(false, true, false, false, false, "the resume", "the resume", "the resume")]
    [InlineData(false, true, true, false, false, "the resume", null, "the resume")]
    [InlineData(false, false, false, false, false, null, "the always phase", "the always phase")]
    [InlineData(false, false, true, false, true, null, "an issue's triage or fix to end", "an issue's triage or fix to end")]
    [InlineData(false, false, true, true, false, FlowWaits.Stop, null, null)]
    [InlineData(false, false, false, true, false, FlowWaits.Stop, "the always phase", "the always phase")]
    [InlineData(false, false, true, false, false, null, null, null)]
    public void EachClassesWord_IsTheOneTableOfWhatHoldsTheRun(bool hardStop, bool pausing, bool alwaysPhase, bool stopping, bool issueWork, string? ordinary, string? always, string? alwaysReason)
    {
        var holds = new FlowClassHolds(hardStop, pausing, alwaysPhase, stopping, issueWork);

        Assert.Equal(
            (ordinary, always, alwaysReason),
            (holds.WordOf(FlowWaitClass.Ordinary), holds.WordOf(FlowWaitClass.Always), holds.WordOf(FlowWaitClass.AlwaysReason)));
        Assert.Equal(
            (FlowWaitClass.Ordinary, FlowWaitClass.Ordinary, FlowWaitClass.Always, FlowWaitClass.AlwaysReason),
            (FlowWaitClasses.Of(false, "reason"), FlowWaitClasses.Of(false, "build"), FlowWaitClasses.Of(true, "build"), FlowWaitClasses.Of(true, "reason")));
    }

    /// <summary>
    /// The turns of what holds whole classes, said once each in a line's <c>waits</c> - each at its own moment where that is
    /// not the line's - fold back to what the engine holds: the same word for each class, the same hold, and a step's wait split
    /// at the same moments; and what a session says over a log it did not grow is only what differs.
    /// </summary>
    [Fact]
    public void TheWaitsALineSays_FoldBackToWhatTheEngineHolds()
    {
        var hold = new FlowWaitHold("s1", "s0", FlowWaits.Hold("plan"));
        var engine = FlowWaitsStanding.None
            .At(Opened.AddSeconds(10), new FlowClassHolds(false, true, false, false, false), null)
            .At(Opened.AddSeconds(20), new FlowClassHolds(false, false, false, false, false), hold)
            .At(Opened.AddSeconds(30), new FlowClassHolds(false, false, true, false, false), null);
        var line = Opened.AddSeconds(30);
        var said = engine.Since(null, line);

        Assert.Equal(
            [
                """{"class":"ordinary","on":["the resume"],"at":"2026-12-12 12:00:10.000"}""",
                """{"class":"always","on":["the resume"],"at":"2026-12-12 12:00:10.000"}""",
                """{"class":"alwaysReason","on":["the resume"],"at":"2026-12-12 12:00:10.000"}""",
                """{"class":"ordinary","at":"2026-12-12 12:00:20.000"}""",
                """{"class":"always","on":["the always phase"],"at":"2026-12-12 12:00:20.000"}""",
                """{"class":"alwaysReason","on":["the always phase"],"at":"2026-12-12 12:00:20.000"}""",
                """{"hold":"s1","loop":"s0","on":["hold plan"],"at":"2026-12-12 12:00:20.000"}""",
                """{"class":"always"}""",
                """{"class":"alwaysReason"}""",
                """{"hold":"s1","loop":"s0"}""",
            ],
            said.Select(entry => System.Text.Json.JsonSerializer.Serialize(entry, Core.FileSystem.JsonStateFile.LineOptions)));
        Assert.All(said, entry => Assert.Null(entry.Problem()));

        var read = FlowWaitsStanding.None.After(said, line);
        var measure = new FlowStepMeasure(ReadyAt: Opened).Waiting(["s0"], Opened);

        Assert.Equal(
            (engine.WordOf(FlowWaitClass.Ordinary), engine.WordOf(FlowWaitClass.Always), engine.WordOf(FlowWaitClass.AlwaysReason), engine.Hold),
            (read.WordOf(FlowWaitClass.Ordinary), read.WordOf(FlowWaitClass.Always), read.WordOf(FlowWaitClass.AlwaysReason), read.Hold));
        Assert.Equal(Text(engine.Whole(FlowWaitClass.Ordinary, _ => false, ["s0"], measure, line)), Text(read.Whole(FlowWaitClass.Ordinary, _ => false, ["s0"], measure, line)));

        // A session that did not grow the log says only what differs between the two as they stand.
        var resumed = FlowWaitsStanding.None.At(line, new FlowClassHolds(false, true, true, false, false), hold);
        Assert.Equal(
            ["""{"class":"ordinary","on":["the resume"]}""", """{"class":"alwaysReason","on":["the resume"]}""", """{"hold":"s1","loop":"s0","on":["hold plan"]}""", """{"weighed":true}"""],
            resumed.Since(read, line).Select(entry => System.Text.Json.JsonSerializer.Serialize(entry, Core.FileSystem.JsonStateFile.LineOptions)));
    }

    /// <summary>
    /// A step that waits on its own dependency, told while its class's word holds it and after: it waits on the class's word
    /// while that holds, on the hold's where the hold does not cover its scope and no class's word holds it, and on its own
    /// else; its own wait is split at each turn - the resume's seconds its pause, the hold's and its dependency's each its own -
    /// and the part it waits now is left open, from the whole second it opened at.
    /// </summary>
    [Fact]
    public void AStepsOwnWait_IsSplitAtEachTurnThatHeldIt_AndToldByWhatHoldsItNow()
    {
        var hold = new FlowWaitHold("s1", null, FlowWaits.Hold("plan"));
        var paused = FlowWaitsStanding.None.At(Opened.AddSeconds(10), new FlowClassHolds(false, true, false, false, false), null);
        var held = paused.At(Opened.AddSeconds(25), new FlowClassHolds(false, false, true, false, false), hold);
        var waits = held.At(Opened.AddSeconds(40), new FlowClassHolds(false, false, true, false, false), null);
        var measure = new FlowStepMeasure(ReadyAt: Opened).Waiting(["s0"], Opened.AddMilliseconds(400));

        Assert.Equal(
            ["the resume", "hold plan", "s0", FlowWaits.Advice, "s0"],
            [
                .. paused.WordsOf(FlowWaitClass.Ordinary, _ => false, ["s0"]),
                .. held.WordsOf(FlowWaitClass.Ordinary, _ => false, ["s0"]),
                .. held.WordsOf(FlowWaitClass.Ordinary, _ => true, ["s0"]),
                .. held.WordsOf(FlowWaitClass.Ordinary, _ => false, [FlowWaits.Advice]),
                .. waits.WordsOf(FlowWaitClass.Ordinary, _ => false, ["s0"]),
            ]);

        var (words, told) = waits.Whole(FlowWaitClass.Ordinary, _ => false, ["s0"], measure, Opened.AddSeconds(50));

        Assert.Equal(["s0"], words);
        Assert.NotNull(told);
        Assert.Equal(
            ("s0 10, hold plan 15", 15d, "s0", Opened.AddSeconds(40)),
            (Waited(told), told.Paused, string.Join(", ", told.WaitingOn!), told.WaitingSince));

        // What a step's own words did not turn leaves its measure as it is: no turn of a class is told of the step.
        Assert.Same(measure, waits.Settled(measure, FlowWaitClass.Ordinary, _ => false, ["s0"], Opened.AddSeconds(50)));

        // Where they turned, its own wait is closed in the parts the turns made, exact, and its new words' opened.
        var settled = waits.Settled(measure, FlowWaitClass.Ordinary, _ => false, [], Opened.AddSeconds(50));
        Assert.Equal(("s0 19.6, hold plan 15", 15d, true), (Waited(settled), settled.Paused, settled.WaitingOn is null));
    }

    /// <summary>What a measure waited, by cause, to the microsecond.</summary>
    private static string Waited(FlowStepMeasure measure)
        => string.Join(", ", measure.Waited!.Select(wait => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{wait.Cause} {Math.Round(wait.Seconds, 6)}")));

    private static string Text(FlowStepMeasure? measure) => System.Text.Json.JsonSerializer.Serialize(measure, Core.FileSystem.JsonStateFile.LineOptions);

    private static string Text((IReadOnlyList<string> WaitsOn, FlowStepMeasure? Measure) told)
        => string.Join(", ", told.WaitsOn) + " " + Text(told.Measure);

    /// <summary>
    /// An entry of a line's <c>waits</c> names a class, a hold, a queue, the quiet, a tree's place, a step taken back or a walk
    /// that weighed what was let out, one of them alone, and says one word it waits on or none: a queue's always its word, the quiet's, a take-back's and a weighing's none, a
    /// tree's a claim or none - and the tree, by a name, with the claim its steps make of it, write, run or read, which no
    /// other entry names; only a queue's, a tree's or the quiet's while it holds names the step it holds from, an instance id;
    /// only a take-back's says where a step stood - the
    /// place of its declared step and of its record always, the pass that drew it where one did; a hold's names the run's
    /// top (the empty string) or the instance id of the scope it is planned in, and a loop - an instance id - only beside a
    /// scope, for the top is no loop's.
    /// </summary>
    [Fact]
    public void AWaitEntry_NamesAClassAHoldAQueueTheQuietOrAStepTakenBack_AndOneWordOrNone()
        => Assert.Equal(
            [
                null,
                null,
                null,
                null,
                null,
                null,
                "a wait entry names a class, a hold, a queue, the quiet, a tree's place, a step taken back or a weighing, and one of them alone",
                "a wait entry names a class, a hold, a queue, the quiet, a tree's place, a step taken back or a weighing, and one of them alone",
                "a wait entry names class 'other', which is none",
                "a wait entry names a class, a hold, a queue, the quiet, a tree's place, a step taken back or a weighing, and one of them alone",
                "a wait entry names a loop, which only a hold's does",
                "a wait entry says one word it waits on, or none",
                "a wait entry names a class, a hold, a queue, the quiet, a tree's place, a step taken back or a weighing, and one of them alone",
                "a wait entry names queue 0, and the queues it names count from 1",
                "a queue's wait entry says the one word its steps wait on",
                "the quiet's wait entry says no word: its word is the quiet",
                "a wait entry names the step it holds from, and only a queue's, a tree's or the quiet's while it holds does",
                "a wait entry names the step it holds from, and only a queue's, a tree's or the quiet's while it holds does",
                "a wait entry holds from 'not an id', which is not an instance id",
                "a wait entry says one word it waits on, or none",
                null,
                null,
                "a wait entry names a class, a hold, a queue, the quiet, a tree's place, a step taken back or a weighing, and one of them alone",
                "a wait entry says where a step stood, which only a take-back's does",
                "a wait entry says where a step stood, which only a take-back's does",
                "a wait entry takes back 'not an id', which is not an instance id",
                "a take-back's wait entry says where the step stood: the place of its declared step and of its record, from 0, and the pass that drew it, from 1, where one did",
                "a take-back's wait entry says where the step stood: the place of its declared step and of its record, from 0, and the pass that drew it, from 1, where one did",
                "a take-back's wait entry says where the step stood: the place of its declared step and of its record, from 0, and the pass that drew it, from 1, where one did",
                "a take-back's wait entry says no word",
                "a wait entry names the step it holds from, and only a queue's, a tree's or the quiet's while it holds does",
                null,
                null,
                "a wait entry names a claim, which only a tree's does",
                "a tree's wait entry names the claim its steps make of it: write, run or read",
                "a tree's wait entry names the claim its steps make of it: write, run or read",
                "a wait entry names the step it holds from, and only a queue's, a tree's or the quiet's while it holds does",
                "a tree's wait entry says a claim, or no word where its place holds no step any more",
                "a tree's wait entry names no tree",
                "a wait entry names a class, a hold, a queue, the quiet, a tree's place, a step taken back or a weighing, and one of them alone",
                "a wait entry holds from 'not an id', which is not an instance id",
                null,
                "a wait entry holds the steps outside 'no such scope!', which is neither the run's top nor an instance id",
                "a wait entry names loop 'not an id', which is not an instance id",
                "a wait entry names a loop beside the run's top, which is no loop's",
                null,
                "a wait entry says a walk weighed what was let out, or says nothing of it",
                "a weighing's wait entry says no word",
                "a wait entry names a class, a hold, a queue, the quiet, a tree's place, a step taken back or a weighing, and one of them alone",
            ],
            new FlowWaitEntry?[]
            {
                new(Class: "ordinary", On: ["the resume"]),
                new(Hold: "s1", Loop: "s0"),
                new(Queue: 3, On: [FlowWaits.Claim]),
                new(Queue: 3, On: ["open agents"], From: "s2"),
                new(Quiet: true, From: "s2"),
                new(Quiet: false),
                new(),
                new(Class: "always", Hold: "s1"),
                new(Class: "other"),
                new(Loop: "s0"),
                new(Class: "always", Loop: "s0"),
                new(Class: "always", On: ["a", "b"]),
                new(Queue: 1, Quiet: true),
                new(Queue: 0, On: [FlowWaits.Claim]),
                new(Queue: 1),
                new(Quiet: true, On: [FlowWaits.Quiet]),
                new(Quiet: false, From: "s2"),
                new(Class: "always", From: "s2"),
                new(Queue: 1, On: [FlowWaits.Claim], From: "not an id"),
                new(Queue: 1, On: [" "]),
                new(TookBack: "s2", Place: 0, Made: 1),
                new(TookBack: "s2", Raised: true, DrawnIn: 4, Place: 3, Made: 0),
                new(TookBack: "s2", Queue: 1, On: [FlowWaits.Claim], Place: 0, Made: 1),
                new(Queue: 1, On: [FlowWaits.Claim], Made: 1),
                new(Class: "always", Raised: true),
                new(TookBack: "not an id", Place: 0, Made: 1),
                new(TookBack: "s2", Made: 1),
                new(TookBack: "s2", Place: 0, Made: -1),
                new(TookBack: "s2", DrawnIn: 0, Place: 0, Made: 1),
                new(TookBack: "s2", On: [FlowWaits.Claim], Place: 0, Made: 1),
                new(TookBack: "s2", From: "s1", Place: 0, Made: 1),
                new(Tree: "y", Claim: "write", On: [FlowWaits.Claim], From: "s4"),
                new(Tree: "y", Claim: "read"),
                new(Quiet: true, Claim: "write"),
                new(Tree: "y", Claim: "steal", On: [FlowWaits.Claim]),
                new(Tree: "y", On: [FlowWaits.Claim]),
                new(Tree: "y", Claim: "run", From: "s2"),
                new(Tree: "y", Claim: "write", On: [FlowWaits.Quiet]),
                new(Tree: " ", Claim: "write"),
                new(Tree: "y", Claim: "write", Queue: 2, On: [FlowWaits.Claim]),
                new(Tree: "y", Claim: "write", On: [FlowWaits.Claim], From: "not an id"),
                new(Hold: string.Empty, On: ["hold rounds#1.plan"]),
                new(Hold: "no such scope!", On: ["hold rounds#1.plan"]),
                new(Hold: "s1", Loop: "not an id"),
                new(Hold: string.Empty, Loop: "s0"),
                new(Weighed: true),
                new(Weighed: false),
                new(Weighed: true, On: [FlowWaits.Claim]),
                new(Weighed: true, Quiet: false),
            }.Select(entry => entry!.Problem()));

    /// <summary>
    /// The steps of a queue that a class's word or the hold held stood parked, and no walk looked at them: from its lift to the next
    /// walk each says that none has weighed it yet, told of the lift and of that walk, said once each - never a step the hold
    /// covered, nor one of a class still held, nor one whose class or hold was lifted before the walk -, and its wait is split
    /// so. A reader that folds the lines holds the same, whether the log grew from what it held or says what differs. Red
    /// where a lift lets a step say its queue's word at once, or where no walk is said to have weighed it.
    /// </summary>
    [Fact]
    public void AStepLetOut_IsNotYetWeighed_FromTheLiftToTheNextWalk_SaidOnceForAll()
    {
        var hold = new FlowWaitHold("s1", null, FlowWaits.Hold("plan"));
        var free = new FlowClassHolds(false, false, false, false, false);
        FlowLooseStep step = new(1, _ => null, default, null, "s9");
        string[] Said(FlowWaitsStanding standing)
            => [
                standing.LooseWordOf(step, FlowWaitClass.Ordinary, _ => false),
                standing.LooseWordOf(step, FlowWaitClass.Ordinary, _ => true),
                standing.LooseWordOf(step, FlowWaitClass.Always, _ => true),
                standing.LooseWordOf(step),
            ];

        var walked = FlowWaitsStanding.None
            .At(Opened, free, null)
            .Walked(Opened, [(1, FlowWaits.ParallelProcesses, null)], allQuiet: false, quietFrom: null);
        var held = walked.At(Opened.AddSeconds(10), free, hold)
            .Walked(Opened.AddSeconds(10), [(1, FlowWaits.ParallelProcesses, null)], allQuiet: false, quietFrom: null);
        var lifted = held.At(Opened.AddSeconds(20), free with { AlwaysPhase = true }, null);
        var weighed = lifted.Walked(Opened.AddSeconds(25), [(1, FlowWaits.Claim, null)], allQuiet: false, quietFrom: null);
        var again = weighed.Walked(Opened.AddSeconds(26), [(1, FlowWaits.Claim, null)], allQuiet: false, quietFrom: null);

        Assert.Equal([FlowWaits.ParallelProcesses, FlowWaits.ParallelProcesses, FlowWaits.ParallelProcesses, FlowWaits.ParallelProcesses], Said(held));
        Assert.Equal([FlowWaits.NotWeighed, FlowWaits.ParallelProcesses, FlowWaits.NotWeighed, FlowWaits.ParallelProcesses], Said(lifted));
        Assert.Equal([FlowWaits.Claim, FlowWaits.Claim, FlowWaits.Claim, FlowWaits.Claim], Said(weighed));
        Assert.Same(weighed, again);

        // Its wait, in the parts the lift and the walk made of it.
        var measure = new FlowStepMeasure(ReadyAt: Opened).Waiting([FlowWaits.ParallelProcesses], Opened);
        var (words, told) = weighed.Whole(FlowWaitClass.Ordinary, _ => false, [], measure, Opened.AddSeconds(40), step);
        Assert.Equal([FlowWaits.Claim], words);
        Assert.Equal(
            ($"{FlowWaits.ParallelProcesses} 10, hold plan 10, {FlowWaits.NotWeighed} 5", FlowWaits.Claim, Opened.AddSeconds(25)),
            (Waited(told!), told!.WaitingOn!.Single(), told.WaitingSince));

        // The lines that grow the log, and what a session that did not grow it says over each of them.
        var line = Opened.AddSeconds(26);
        Assert.Equal(
            ["""{"queue":1,"on":["a claim"],"at":"2026-12-12 12:00:25.000"}""", """{"weighed":true,"at":"2026-12-12 12:00:25.000"}"""],
            weighed.Since(lifted, line).Select(entry => System.Text.Json.JsonSerializer.Serialize(entry, Core.FileSystem.JsonStateFile.LineOptions)));

        FlowWaitsStanding[] standings = [walked, held, lifted, weighed];
        Assert.All(standings, now => Assert.All(standings.Prepend(FlowWaitsStanding.None), before =>
        {
            var grown = before.After(now.Since(before, line), line);
            var apart = FlowWaitsStanding.None.After(before.Since(null, line), line);
            Assert.Equal(Said(now), Said(apart.After(now.Since(apart, line), line)));

            if (Array.IndexOf(standings, before) <= Array.IndexOf(standings, now))
            {
                Assert.Equal(Said(now), Said(grown));
            }
        }));
    }

    /// <summary>
    /// What the steps the admission walk did not decide wait on is said once for all of them, whatever their count: a turn
    /// of a queue's word - all its steps, or those up to the step that opened it again, the rest on a claim - and of the
    /// quiet - all, or from a step on, itself among them - each one entry by the queue's number, and only where it differs
    /// from what stands; a reader folds them back to the engine's words for every step by its place, and a step's wait in
    /// its queue is split at each turn of them while it waited there, then closed as it leaves it.
    /// </summary>
    [Fact]
    public void AQueuesWordAndTheQuiet_AreSaidOnceForAllTheirSteps_AndToldOfEachByItsPlace()
    {
        var engine = FlowWaitsStanding.None
            .Walked(Opened.AddSeconds(10), [(1, "open agents", null), (2, FlowWaits.Claim, null)], false, null)
            .Walked(Opened.AddSeconds(10), [(1, "open agents", null), (2, FlowWaits.Claim, null)], false, null)
            .Walked(Opened.AddSeconds(20), [(1, "open agents", "s2")], false, "s3")
            .Walked(Opened.AddSeconds(30), [(1, "open agents", "s2")], true, null);
        var line = Opened.AddSeconds(30);
        var said = engine.Since(null, line);

        Assert.Equal(
            [
                """{"queue":1,"on":["open agents"],"at":"2026-12-12 12:00:10.000"}""",
                """{"queue":1,"on":["open agents"],"from":"s2","at":"2026-12-12 12:00:20.000"}""",
                """{"quiet":true,"from":"s3","at":"2026-12-12 12:00:20.000"}""",
                """{"quiet":true}""",
            ],
            said.Select(entry => System.Text.Json.JsonSerializer.Serialize(entry, Core.FileSystem.JsonStateFile.LineOptions)));
        Assert.All(said, entry => Assert.Null(entry.Problem()));
        Assert.Equal(1, engine.LastQueue);

        // Each step by its place in admission's order, s1 first: the same words from the engine and from a reader of the line.
        var read = FlowWaitsStanding.None.After(said, line);
        var before = FlowWaitsStanding.None.After(said.Take(3).ToList(), line);
        Assert.All([engine, read], standing => Assert.Equal(
            [FlowWaits.Quiet, FlowWaits.Quiet, FlowWaits.Quiet, FlowWaits.Quiet],
            [.. new[] { "s1", "s2", "s3" }.Select(step => standing.LooseWordOf(Loose(1, step))), standing.LooseWordOf(Loose(2, "s1"))]));
        Assert.Equal(
            ["open agents", "open agents", FlowWaits.Quiet, FlowWaits.Quiet, FlowWaits.Claim],
            [.. new[] { "s1", "s2", "s3", "s4" }.Select(step => before.LooseWordOf(Loose(1, step))), before.LooseWordOf(Loose(2, "s1"))]);

        // A step a from names that the records no longer hold, and no take-back says, reads as one every step stands after:
        // the queue's word holds none of its steps, and the quiet all.
        Assert.Equal(
            (FlowWaits.Claim, FlowWaits.Quiet),
            (FlowWaitsStanding.None.After([new(Queue: 1, On: ["open agents"], From: "s9")], line).LooseWordOf(new FlowLooseStep(1, _ => null, default, null, "s1")),
                FlowWaitsStanding.None.After([new(Quiet: true, From: "s9")], line).LooseWordOf(new FlowLooseStep(1, _ => null, default, null, "s1"))));

        // A step put in queue 1 as it opened waits on a claim, then on its word from the moment it turned, then for quiet;
        // settled as it stays there its measure is left as it is, and as it leaves the queue each part is closed by its word.
        var measure = new FlowStepMeasure(ReadyAt: Opened).Waiting([FlowWaits.Claim], Opened);
        Assert.Same(measure, engine.Settled(measure, FlowWaitClass.Ordinary, _ => false, [], line, Loose(1, "s1"), Loose(1, "s1")));

        var left = engine.Settled(measure, FlowWaitClass.Ordinary, _ => false, [], Opened.AddSeconds(40), Loose(1, "s1"));
        Assert.Equal(("a claim 10, open agents 20, the run to be quiet 10", true), (Waited(left), left.WaitingOn is null));

        // One moved to another queue waits there on that queue's word: the quiet, which held it already, stays open.
        var moved = engine.Settled(measure, FlowWaitClass.Ordinary, _ => false, [], Opened.AddSeconds(40), Loose(1, "s1"), Loose(2, "s1"));
        Assert.Equal(("a claim 10, open agents 20", FlowWaits.Quiet, Opened.AddSeconds(30)), (Waited(moved), string.Join(", ", moved.WaitingOn!), moved.WaitingSince));
    }

    /// <summary>
    /// A turn of a queue's word or of the quiet that names a step the run took back since is read by where that step stood -
    /// one beside it in admission's order by the places their records took - never by the step the run drew under its id
    /// after; and a walk after the take-back that names that id again says a turn of its own, for it names another step. The
    /// take-back is one entry, where the step stood. A walk that names the same step as the turn before it says nothing.
    /// </summary>
    [Fact]
    public void AStepTakenBack_ReadsEachTurnBeforeItThatNamedIt_AndAWalkNamingItsIdAgainSaysItsOwn()
    {
        var before = FlowWaitsStanding.None.Walked(Opened.AddSeconds(10), [(1, "open agents", "s2")], false, "s2");
        var taken = before.TookBack(Opened.AddSeconds(20), "s2", new FlowAdmissionOrder(false, 2, 0), 1);
        var again = taken.Walked(Opened.AddSeconds(30), [(1, "open agents", "s2")], false, "s2");

        Assert.Same(before, before.Walked(Opened.AddSeconds(15), [(1, "open agents", "s2")], false, "s2"));
        Assert.Equal(
            [
                """{"tookBack":"s2","drawnIn":2,"place":0,"made":1,"at":"2026-12-12 12:00:20.000"}""",
                """{"queue":1,"on":["open agents"],"from":"s2"}""",
                """{"quiet":true,"from":"s2"}""",
            ],
            again.Since(before, Opened.AddSeconds(30)).Select(entry => System.Text.Json.JsonSerializer.Serialize(entry, Core.FileSystem.JsonStateFile.LineOptions)));

        // s1 stood before the step taken back - drawn in the same pass, of the same place, its record first - and stands
        // after the one drawn under s2 since, which a plan update raised: the turns before the take-back hold it on the
        // queue's word, those after it for the quiet; a reader of the records reads it as the engine does.
        var s1 = new FlowLooseStep(1, other => string.Equals(other, "s2", StringComparison.Ordinal) ? 1 : null, new FlowAdmissionOrder(false, 2, 0), 0, "s1");
        Assert.Equal(
            (FlowWaits.Quiet, "open agents", FlowWaits.Quiet, "open agents"),
            (before.LooseWordOf(s1), taken.LooseWordOf(s1), again.LooseWordOf(s1), FlowWaitsStanding.None.After(taken.Since(null, Opened.AddSeconds(20)), Opened.AddSeconds(20)).LooseWordOf(s1)));

        // A session's first write is told against the log as a reader folds it again, which shares no turn with what the
        // engine took up: the turns naming the step drawn under s2 again are said all the same, after the take-back, so a
        // reader of the records reads s1 as the engine does - never by the turns before the take-back, which named the step
        // taken back.
        var read = FlowWaitsStanding.None.After(before.Since(null, Opened.AddSeconds(10)), Opened.AddSeconds(10));
        var first = again.Since(read, Opened.AddSeconds(30));
        Assert.Equal(
            [
                """{"tookBack":"s2","drawnIn":2,"place":0,"made":1,"at":"2026-12-12 12:00:20.000"}""",
                """{"queue":1,"on":["open agents"],"from":"s2"}""",
                """{"quiet":true,"from":"s2"}""",
            ],
            first.Select(entry => System.Text.Json.JsonSerializer.Serialize(entry, Core.FileSystem.JsonStateFile.LineOptions)));
        Assert.Equal(FlowWaits.Quiet, read.After(first, Opened.AddSeconds(30)).LooseWordOf(s1));
    }

    /// <summary>
    /// The place of a tree past which the steps of a queue told per step that claim it alike wait on a claim - a queue closed
    /// on its limit, their tree met at their turn - is said once as it turns, by the tree and the claim, however many steps
    /// stand past it, and lifted once as it holds no step any more; a walk that says it again as it stands says nothing. A
    /// reader folds the line back to the engine's words: the quiet over a step first, then a claim where the step stands past
    /// the place of the tree it claims so - never of another tree, nor of another claim of the same tree - then its queue's.
    /// A step's wait in its queue is split where the place turned over it. Red where a step's word is said of it alone, or a
    /// step is told by the place of a tree it does not claim.
    /// </summary>
    [Fact]
    public void ATreesPlace_IsSaidOnceForEveryStepPastIt_AndToldOfEachByWhereItStands()
    {
        var y = FlowStepOwnTree.Of("y", FlowClaimKind.Write);
        var once = FlowWaitsStanding.None
            .Walked(Opened.AddSeconds(10), [(1, "open agents", null), (2, "open agents", null)], false, null, [(y, true, "s1")]);
        var engine = once
            .Walked(Opened.AddSeconds(20), [(1, "open agents", null), (2, "open agents", null)], false, "s3", [(y, true, "s1")])
            .Walked(Opened.AddSeconds(30), [(1, "open agents", null), (2, "open agents", null)], false, null, [(y, false, null)]);
        var line = Opened.AddSeconds(30);
        var said = engine.Since(null, line);

        Assert.Same(once, once.Walked(Opened.AddSeconds(15), [(1, "open agents", null), (2, "open agents", null)], false, null, [(y, true, "s1")]));
        Assert.Equal(
            [
                """{"tree":"y","claim":"write","on":["a claim"],"from":"s1","at":"2026-12-12 12:00:10.000"}""",
                """{"queue":1,"on":["open agents"],"at":"2026-12-12 12:00:10.000"}""",
                """{"queue":2,"on":["open agents"],"at":"2026-12-12 12:00:10.000"}""",
                """{"quiet":true,"from":"s3","at":"2026-12-12 12:00:20.000"}""",
                """{"tree":"y","claim":"write"}""",
                """{"quiet":false}""",
            ],
            said.Select(entry => System.Text.Json.JsonSerializer.Serialize(entry, Core.FileSystem.JsonStateFile.LineOptions)));
        Assert.All(said, entry => Assert.Null(entry.Problem()));

        // Before the place was lifted: s1 stands at it, not past it; s2 past it, on a claim, in queue 1 or 2 alike; s3 past it
        // too, the quiet from s3 over it. A step of another tree, or of another claim of y, is told by its queue's word. A
        // reader of the lines says what the engine says.
        var read = FlowWaitsStanding.None.After(said, line);
        var before = FlowWaitsStanding.None.After([.. said.Take(4)], line);
        var z = FlowStepOwnTree.Of("z", FlowClaimKind.Write);
        var yRead = FlowStepOwnTree.Of("y", FlowClaimKind.Read);
        Assert.Equal(
            ["open agents", FlowWaits.Claim, FlowWaits.Claim, FlowWaits.Quiet, "open agents", "open agents", "open agents"],
            [
                before.LooseWordOf(Loose(1, "s1", y)), before.LooseWordOf(Loose(1, "s2", y)), before.LooseWordOf(Loose(2, "s2", y)), before.LooseWordOf(Loose(1, "s3", y)),
                before.LooseWordOf(Loose(1, "s2", z)), before.LooseWordOf(Loose(1, "s2", yRead)), before.LooseWordOf(Loose(1, "s2")),
            ]);
        Assert.All([engine, read], standing => Assert.Equal(
            ["open agents", "open agents", "open agents"],
            [standing.LooseWordOf(Loose(1, "s1", y)), standing.LooseWordOf(Loose(1, "s2", y)), standing.LooseWordOf(Loose(1, "s3", y))]));

        // How the place stands is what the turns say, read back as the engine holds it - what a walk tells a tree's place
        // against, whatever session took the run up.
        Assert.All([engine, read], standing => Assert.Equal((true, false), (standing.TreeStands(y, false, null), standing.TreeStands(y, true, "s1"))));
        Assert.Equal((true, false, false), (before.TreeStands(y, true, "s1"), before.TreeStands(y, true, null), before.TreeStands(yRead, true, "s1")));

        // s2 waited on a claim before its queue was said, on the claim past y's place from 10 to 30, then on its queue's word.
        var measure = new FlowStepMeasure(ReadyAt: Opened).Waiting([FlowWaits.Claim], Opened);
        var left = engine.Settled(measure, FlowWaitClass.Ordinary, _ => false, [], Opened.AddSeconds(40), Loose(1, "s2", y));
        Assert.Equal(("a claim 30, open agents 10", true), (Waited(left), left.WaitingOn is null));
    }

    /// <summary>
    /// The place of a tree is said once however many steps stand past it: walks that hold it past every step, then past one,
    /// then not at all, over 10 steps of the tree or over 1,000, say as many entries - the steps are told by where they stand,
    /// never one by one. Red where a step past the place is said in the run's waits by its id.
    /// </summary>
    [Fact]
    public void ATreesPlace_IsSaidInAsManyEntries_HoweverManyStepsStandPastIt()
    {
        var y = FlowStepOwnTree.Of("y", FlowClaimKind.Run);

        Assert.Equal([3, 3], new[] { 10, 1_000 }.Select(size =>
        {
            var standing = FlowWaitsStanding.None;
            var told = new List<string>();

            foreach (var (holds, from) in new[] { (true, (string?)null), (true, "s1"), (false, (string?)null) })
            {
                standing = standing.Walked(Opened.AddSeconds(10), [(1, "open agents", null)], false, null, [(y, holds, from)]);
                told.Add(string.Concat(Enumerable.Range(1, size).Select(step => standing.LooseWordOf(Loose(1, $"s{step}", y)) == FlowWaits.Claim ? "c" : "-")));
            }

            // Every step of the tree is told by the place as it stands: all past it, then all past s1, then none.
            Assert.Equal([new string('c', size), "-" + new string('c', size - 1), new string('-', size)], told);
            return standing.Since(null, Opened.AddSeconds(10)).Count(entry => entry.Tree is not null);
        }));
    }

    /// <summary>A step of queue <paramref name="queue"/> named <paramref name="step"/>, its id, whose place among steps named s1, s2 and on is its number, made after every step taken back - and that claims <paramref name="own"/> as its tree of its own, none where that is null.</summary>
    private static FlowLooseStep Loose(int queue, string step, FlowStepOwnTree? own = null)
        => new(queue, other => int.Parse(step[1..], System.Globalization.CultureInfo.InvariantCulture).CompareTo(int.Parse(other[1..], System.Globalization.CultureInfo.InvariantCulture)), default, null, step, own);

    /// <summary>
    /// The hold of an update planned in one iteration or item of a loop covers that one, every other iteration or item of
    /// the same visit of the loop - which plans the update as a whole - and every scope nested in any of them at any depth,
    /// a loop's iterations among them; never the scopes around the loop, a block beside it, the iterations of the loop's
    /// next visit, or the iterations of another loop. What it costs is the scopes around the one asked, never the iterations
    /// the loop has: the same where it has 10 and where it has 1,000. A hold that covered too little would hold the very
    /// iterations the update plans; one that covered too much would let a step outside the planning start.
    /// </summary>
    /// <param name="keyed">Whether the run names its instances by keys rather than spelt.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AHoldPlannedInALoop_CoversEachOfItsIterationsAndWhatTheyHold_AndNothingAroundOrBesideIt(bool keyed)
    {
        var costs = new List<long>();

        foreach (var iterations in new[] { 10, 1_000 })
        {
            var ids = new FlowInstanceTree(keyed);
            var phase = ids.Member(null, "phase", 1);
            var rounds = ids.Member(phase, "rounds", 1);
            var each = Enumerable.Range(1, iterations).Select(iteration => ids.IterationAt(rounds, iteration)).ToList();
            // What is asked stands in the tenth iteration either way, so its ids are as long in both runs.
            var work = ids.Member(each[9], "work", 1);
            var inner = ids.IterationAt(ids.Member(work, "inner", 1), 1);
            var beside = ids.Member(phase, "other", 1);
            var next = ids.IterationAt(ids.Member(phase, "rounds", 2), 1);
            var items = ids.Member(phase, "items", 1);
            var hold = new FlowWaitHold(each[0], rounds, FlowWaits.Hold("plan"));
            var itemHold = new FlowWaitHold(ids.ItemAt(items, 0), items, FlowWaits.Hold("plan"));

            Assert.Equal(
                (true, true, true, true, false, false, false, false, false),
                (hold.Covers(each[0], ids), hold.Covers(each[^1], ids), hold.Covers(work, ids), hold.Covers(inner, ids),
                    hold.Covers(phase, ids), hold.Covers(string.Empty, ids), hold.Covers(beside, ids), hold.Covers(next, ids), hold.Covers(ids.ItemAt(items, 1), ids)));
            Assert.Equal(
                (true, false, false),
                (itemHold.Covers(ids.ItemAt(items, 3), ids), itemHold.Covers(each[0], ids), itemHold.Covers(phase, ids)));

            costs.Add(Core.Work.Counted(() => Assert.True(hold.Covers(inner, ids))));
        }

        Assert.Single(costs.Distinct());
    }
}
