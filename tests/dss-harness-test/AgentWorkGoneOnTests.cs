using DssHarness.Core;
using DssHarness.Core.Agents;
using DssHarness.Core.Agents.Policy;
using DssHarness.Core.Agents.Runtime;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;

namespace DssHarness.Tests;

/// <summary>
/// What a step is given of the work it goes on with: each thing of it once, in one form for a step that goes on with
/// another's work and for the next attempt of one that was cut off, and everything it names there to be read.
/// </summary>
public sealed class AgentWorkGoneOnTests : IDisposable
{
    private const string Build = """{"call":3,"passed":true,"verdicts":[{"leg":"unit","verdict":"passed"},{"leg":"tools","verdict":"passed"}],"red":[]}""";

    private readonly TempDirectory _temp = new();
    private readonly HarnessFactory _harness = new();

    public void Dispose() => _temp.Dispose();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static string NL => Environment.NewLine;

    /// <summary>
    /// A step that goes on with an implement step is told what that one was asked by its id, its notes and its answer whole -
    /// the class its task holds named alone, the lists it left empty said to be so - what it ran that neither tells, a build
    /// the files still answer for though its answer cites it, and the files; the conversation is not among it, and is read by
    /// its id as each answer is by its number. What it was asked is its attempt's first prompt, never a person's answer it was
    /// sent after it. Red where any of them is said twice, left unsaid, or named and not kept.
    /// </summary>
    [Fact]
    public async Task AStepThatGoesOnWithAWork_IsToldEachThingOfItOnce_AndReadsBackWhatIsNamed()
    {
        var (implement, rework, log) = (Step("implement"), Step("rework"), Log("rework"));
        File.WriteAllText(Path.Combine(implement, OrchestratorLayout.StepNotesFileName), "Every row was red first (call 2).");
        File.WriteAllText(
            Path.Combine(implement, OrchestratorLayout.StepOutputFileName),
            """
            {
              "summary": "It's done",
              "closure": [{ "class": "C1", "holds": true }],
              "searches": [{ "call": 1, "tool": "search_files", "asked": "{}", "found": "2 lines" }],
              "builds": [{ "call": 3, "tool": "build_leg", "asked": "{}", "found": "passed: unit, tools" }],
              "arms": [],
              "tests": []
            }
            """);

        await StreamAsync(
            implement,
            "implement",
            At(0),
            ("s1", AgentTools.SearchFiles, """{"pattern":"clamp"}""", "a.c:1\na.c:2", true),
            ("w1", AgentTools.CreateFile, """{"path":"a.c","content":"x"}""", "written", true),
            ("m1", AgentMeasureSupport.ToolName, """{"cell":"row one"}""", """{"call":2,"result":"failed"}""", false),
            ("w2", AgentTools.CreateFile, """{"path":"b.c","content":"x"}""", "written", true),
            ("b1", AgentLegCalls.BuildToolName, """{"legs":["gate"]}""", Build, true),
            ("m2", AgentMeasureSupport.ToolName, """{"cell":"row two"}""", """{"call":4,"result":"passed"}""", true),
            ("v1", AgentTools.ViewFile, """{"path":"b.c"}""", "x", true));

        var work = new AgentContinuationWork("implement", [Read("implement", implement)], ["a.c", "b.c"], [], CutOff: false);
        var given = await Builder.RenderOnAsync(work, AgentWorkSince.None, "Act on it.\n\n[{\"class\":\"C1\",\"holds\":true}]\n\nReport.", log, OrchestratorLayout.HandedDirectory(rework), rework, Reads, Token);
        var asked = Assert.Single(KeptResults.IdsIn(given));

        Assert.Equal(
            string.Join(
                NL,
                "You are going on with work begun by step 'implement'. This is a new conversation; the files are as that work left them. What follows says each thing of that work once. Its own conversation, the newest iteration first, is 'continuation-record', which read_result gives page by page.",
                string.Empty,
                "- step 'implement' ended done.",
                $"  Asked: '{asked}', which read_result gives page by page.",
                "  Notes: Every row was red first (call 2).",
                """  Output: {"summary":"It's done","searches":[{"call":1,"tool":"search_files","asked":"{}","found":"2 lines"}],"builds":[{"call":3,"tool":"build_leg","asked":"{}","found":"passed: unit, tools"}]}""",
                "  Your task holds, word for word, what else its output says: closure.",
                "  Every list of its output not named here is empty.",
                string.Empty,
                "What it ran since the last write, and what each call came to - read_result gives an answer whole by the call's number, or its id:",
                """- call 3: build_leg {"legs":["gate"]} - passed: unit, tools""",
                """- call 4: measure {"cell":"row two"} - passed""",
                string.Empty,
                "The files changed so far, by name:",
                "a.c",
                "b.c"),
            given);

        var results = KeptResults.Of(Disk, rework);

        Assert.Equal("Build the item.", (await results.ReadAsync(asked, 1, Token))!.Text);
        Assert.Contains("""{"path":"b.c"}""", (await results.ReadAsync(KeptResults.ContinuationId, 1, Token))!.Text, StringComparison.Ordinal);
        Assert.Equal(Build, (await results.ReadAsync(log.IdOf("3"), 1, Token))!.Text);
        Assert.Equal("a.c:1\na.c:2", (await results.ReadAsync(log.IdOf("call 1"), 1, Token))!.Text);
        Assert.Contains("failed", (await results.ReadAsync(log.IdOf("2"), 1, Token))!.Text, StringComparison.Ordinal);

        // What it read and neither cites nor needs again is not kept twice: the conversation holds it.
        Assert.Null(await results.ReadAsync(log.IdOf("5"), 1, Token));

        // A step after it that goes on with the rework, whose answer cites the first's call, reads it still.
        var audit = Step("audit");
        File.WriteAllText(Path.Combine(rework, OrchestratorLayout.StepNotesFileName), "The build stands (call 3).");
        await StreamAsync(rework, "rework", At(1));
        _ = await Builder.RenderOnAsync(work with { Steps = [.. work.Steps, Read("rework", rework)] }, AgentWorkSince.None, "Audit it.", Log("audit"), OrchestratorLayout.HandedDirectory(audit), audit, Reads, Token);
        Assert.Equal(Build, (await KeptResults.Of(Disk, audit).ReadAsync(log.IdOf("3"), 1, Token))!.Text);
    }

    /// <summary>
    /// The answer of an earlier step's call, cited by its number, is whole in the newest step's file alone: where that may not be looked
    /// at, nothing is kept under its id - never the few words the log of calls says it came to, which would be read as the whole of it.
    /// Red where those words are kept (AgentContinuation.KeepAnswers).
    /// </summary>
    [Fact]
    public async Task ACitedCallWhoseAnswerMayNotBeLookedAt_IsNotKeptAsTheWordsItCameTo()
    {
        var (implement, rework, audit, log) = (Step("implement"), Step("rework"), Step("audit"), Log("rework"));
        await StreamAsync(implement, "implement", At(0), ("b1", AgentLegCalls.BuildToolName, """{"legs":["gate"]}""", Build, true));
        var work = new AgentContinuationWork("implement", [Read("implement", implement)], [], [], CutOff: false);
        _ = await Builder.RenderOnAsync(work, AgentWorkSince.None, "Act on it.", log, OrchestratorLayout.HandedDirectory(rework), rework, Reads, Token);

        File.WriteAllText(Path.Combine(rework, OrchestratorLayout.StepNotesFileName), "The build stands (call 1).");
        await StreamAsync(rework, "rework", At(1));
        var id = log.IdOf("1");
        var closed = new Closed(Disk, AgentCallRecords.ResultFile(rework, id));
        Assert.True(File.Exists(closed.Path));
        _ = await new AgentContinuation(closed, _harness.Output, TimeProvider.System)
            .RenderOnAsync(work with { Steps = [.. work.Steps, Read("rework", rework)] }, AgentWorkSince.None, "Audit it.", Log("audit"), OrchestratorLayout.HandedDirectory(audit), audit, Reads, Token);

        Assert.True(closed.Looked);
        Assert.Null(await KeptResults.Of(Disk, audit).ReadAsync(id, 1, Token));
    }

    /// <summary>A file system on which one file may not be looked at.</summary>
    private sealed class Closed(IFileSystem inner, string path) : PassThroughFileSystem(inner)
    {
        public string Path { get; } = path;

        /// <summary>Whether it was looked at.</summary>
        public bool Looked { get; private set; }

        public override PathKind KindOf(string other) => other == Path ? Denied<PathKind>() : base.KindOf(other);

        public override FileStanding? StandingOf(string other) => other == Path ? Denied<FileStanding?>() : base.StandingOf(other);

        private T Denied<T>()
        {
            Looked = true;
            throw new UnauthorizedAccessException("it is closed to this user");
        }
    }

    /// <summary>
    /// Of a work of several steps the newest is said whole and each before it by where its notes and its answer are. Red where
    /// an older step's are said again, or cannot be read.
    /// </summary>
    [Fact]
    public async Task TheStepsBeforeTheNewest_AreSaidByWhereTheirNotesAre()
    {
        var (plan, implement, rework) = (Step("plan"), Step("implement"), Step("rework"));
        File.WriteAllText(Path.Combine(plan, OrchestratorLayout.StepNotesFileName), "the plan's notes");
        File.WriteAllText(Path.Combine(implement, OrchestratorLayout.StepNotesFileName), "the newest's notes");

        var given = await Builder.RenderOnAsync(
            new AgentContinuationWork("plan", [Read("plan", plan), Read("implement", implement)], [], [], CutOff: true),
            AgentWorkSince.None,
            "Go on.",
            numbers: null,
            OrchestratorLayout.HandedDirectory(rework),
            rework,
            Reads,
            Token);
        var notes = Assert.Single(KeptResults.IdsIn(given));

        Assert.EndsWith(
            string.Join(
                NL,
                "The steps so far, the oldest first:",
                string.Empty,
                "- step 'plan' ended done.",
                $"  Notes: '{notes}', which read_result gives page by page.",
                string.Empty,
                "- step 'implement' ended done.",
                "  Notes: the newest's notes",
                string.Empty,
                AgentContinuation.CutOffMessage,
                string.Empty,
                "The files: this agent has changed none."),
            given,
            StringComparison.Ordinal);
        Assert.Equal("the plan's notes", (await KeptResults.Of(Disk, rework).ReadAsync(notes, 1, Token))!.Text);
    }

    /// <summary>
    /// A question asked again is told once, by its newest answer; a write that failed may have done part of it, so it takes back
    /// what was asked before it and its path may have changed; what the web answered stands whatever was written; a later page is
    /// no question. Red where any of them is read otherwise.
    /// </summary>
    [Fact]
    public void AQuestionIsToldOnce_AndOnlyAWriteTakesItBack()
    {
        var calls = AgentWorkCalls.Of(
            [
                .. Call("p1", AgentTools.SearchFiles, """{"pattern":"x"}""", "a\nb"),
                .. Call("p2", AgentTools.SearchFiles, """{"pattern":"x","page":2}""", "c"),
                .. Call("f1", AgentTools.WebSearch, """{"query":"q"}""", "one line"),
                .. Call("m1", AgentMeasureSupport.ToolName, """{"cell":"c"}""", """{"result":"failed"}""", ok: false),
                .. Call("w1", AgentTools.CreateFile, """{"path":"a.c"}""", "written"),
                .. Call("m2", AgentMeasureSupport.ToolName, """{"cell":"c"}""", """{"result":"passed"}"""),
                .. Call("w2", AgentTools.CreateFile, """{"path":"b.c"}""", "stopped part way, 1 of its 2 files gone", ok: false),
            ],
            numbers: null);

        Assert.Equal(
            [("p1", false), ("f1", true), ("m2", false)],
            calls.Calls.Select(call => (call.Id, call.Holds)));
        Assert.Equal([$"a.c ({AgentTools.CreateFile})", $"b.c ({AgentTools.CreateFile} failed: it may have changed)"], calls.Written);
        Assert.Equal(
            string.Join(
                NL,
                "What it ran and read since the last write, and what each call came to:",
                """- f1: web_search {"query":"q"} - one line""",
                "What it ran and read before the last write: the files may have changed since, so ask anew what you need of it:",
                """- m2: measure {"cell":"c"} - passed""",
                "- 1 read(s) and search(es)"),
            AgentWorkCalls.Said(calls.Calls, kept: false, calls.Wrote));
        Assert.Equal(["m2"], calls.Untold("its answer", handoff: null).Select(call => call.Id));
        Assert.Empty(calls.Untold("m2 passed", handoff: null));
        Assert.Empty(calls.Untold(told: null, handoff: "I measured it (m2)."));
    }

    /// <summary>
    /// The graph's <c>edit</c> is a write though the graph only reads else: it takes back what was asked before it, its file is
    /// among those written, and its text is on no line. Red where the capability alone tells what writes.
    /// </summary>
    [Fact]
    public void AGraphsEdit_IsAWrite()
    {
        var calls = AgentWorkCalls.Of(
            [
                .. Call("l1", AgentLegCalls.ListTestsToolName, """{"leg":"a"}""", """{"units":[]}"""),
                .. Call("g1", AgentGraphSupport.ToolName, """{"op":"node","symbol":"Clamp"}""", "Clamp"),
                .. Call("g2", AgentGraphSupport.ToolName, """{"op":"edit","symbol":"Clamp","hash":"1","text":"the whole new text"}""", "edited 'Clamp' in 'src/calc.c'; no later declaration moved"),
            ],
            numbers: null);

        Assert.Equal([$"src/calc.c ({AgentGraphSupport.ToolName})"], calls.Written);
        Assert.Equal([("l1", false), ("g1", false)], calls.Calls.Select(call => (call.Id, call.Holds)));
        Assert.DoesNotContain("new text", AgentWorkCalls.Said(calls.Calls, kept: true, calls.Wrote), StringComparison.Ordinal);
        Assert.True(AgentTools.Writes(AgentGraphSupport.ToolName, """{"op":"edit"}"""));
        Assert.False(AgentTools.MayWrite(AgentGraphSupport.ToolName, """{"op":"node"}"""));
    }

    /// <summary>
    /// A write or a runner begun and never answered - its launch left, or its engine dead - is a write from where it began, and
    /// is named to be checked; a read cut off is neither. Red where only what was answered is read.
    /// </summary>
    [Fact]
    public void AWriteOrARunnerCutOff_TakesBackWhatWasAskedBefore_AndIsNamed()
    {
        var calls = AgentWorkCalls.Of(
            [
                .. Call("l1", AgentLegCalls.ListTestsToolName, """{"leg":"a"}""", """{"units":[]}"""),
                new ToolCallStarted("r1", AgentLegCalls.RunRunnerToolName, AgentToolRunner.Harness),
                new RunStarted(1),
                .. Call("v1", AgentTools.ViewFile, """{"path":"a.c"}""", "x"),
                new ToolCallStarted("v2", AgentTools.ViewFile, AgentToolRunner.Harness),
            ],
            numbers: null);

        Assert.Equal([("l1", false), ("v1", true)], calls.Calls.Select(call => (call.Id, call.Holds)));
        Assert.Equal(string.Join(NL, "What was cut off before it answered:", "- run_runner (r1): begun, no answer: check it"), calls.BegunSaid(handoff: null));
    }

    /// <summary>
    /// A turn thrown away as its answer came ran none of its calls: a write it began wrote nothing, so what was built before it
    /// stands, and there is nothing to check. Red where it is read as a write cut off.
    /// </summary>
    [Fact]
    public void AWriteOfATurnThrownAway_NeverRan()
    {
        var calls = AgentWorkCalls.Of(
            [
                new RunStarted(1),
                .. Call("b1", AgentLegCalls.BuildToolName, """{"legs":["unit"]}""", Build),
                new ToolCallStarted("w1", AgentTools.CreateFile, AgentToolRunner.Harness),
                new TurnRestarted("the answer failed part way"),
                new AssistantMessage("done", []),
                new RunFinished(AgentRunStatus.Completed),
            ],
            numbers: null);

        Assert.True(Assert.Single(calls.Calls).Holds);
        Assert.False(calls.Wrote);
        Assert.Null(calls.BegunSaid(handoff: null));
    }

    /// <summary>A number is a citation right after the word <c>call</c> alone, as an answer says it or a member holds it. Red where a sentence's end lies between them.</summary>
    [Theory]
    [InlineData("the build stands (call 3).", true)]
    [InlineData("""{"call":3}""", true)]
    [InlineData("""{"call": 3}""", true)]
    [InlineData("No leg refused the call. 3 tests are new.", false)]
    [InlineData("I made the call, 3 times.", false)]
    public void ANumberIsACitation_RightAfterTheWordAlone(string text, bool cites)
        => Assert.Equal(cites ? [3] : [], AgentCited.In(text).Numbers);

    /// <summary>
    /// After a second death the next attempt is told of both: what each wrote and ran, and each one's conversation, under a name
    /// of its own; and where one's agent wrote a handoff, of that word for word in place of what it names. Red where the
    /// newest attempt is told alone, or one that completed and kept nothing is passed over.
    /// </summary>
    [Fact]
    public void EveryAttemptSinceTheWorkWasTold_IsTold()
    {
        AgentEvent[] first = [new RunStarted(1), .. Call("w1", AgentTools.CreateFile, """{"path":"a.c"}""", "written"), new AssistantMessage("I wrote a.c.", [])];
        AgentEvent[] second = [new RunStarted(2), .. Call("v1", AgentTools.ViewFile, """{"path":"a.c"}""", "x")];
        var died = AgentAttempt.SinceTold([.. first, new RunFinished(AgentRunStatus.Failed), .. second]);

        Assert.Equal([1, 2], died.Attempts.Select(attempt => attempt.Attempt));
        Assert.Equal(
            string.Join(
                NL,
                "The files the last 2 attempts wrote:",
                $"- a.c ({AgentTools.CreateFile})",
                "What it ran and read since the last write, and what each call came to - read_result gives an answer whole by the call's number, or its id:",
                """- v1: view_file {"path":"a.c"} - x""",
                "The agent's last messages, word for word:",
                "I wrote a.c.",
                "Its conversations, an attempt each, the oldest first: 'one', 'two', which read_result gives page by page."),
            AgentStreamAccount.Of(died, AgentWorkCalls.Of(died.Events, numbers: null), [], keepMessages: 3, ["one", "two"]));

        // An attempt whose launch completed and whose step went on to another kept none of its answer: it is told.
        Assert.Equal([1, 2], AgentAttempt.SinceTold([.. first, new RunFinished(AgentRunStatus.Completed), .. second]).Attempts.Select(attempt => attempt.Attempt));

        var handed = AgentAttempt.SinceTold([.. first, new MessageSent("Hand off.", AgentMessageKind.HandoffQuestion), new HandoffAnswered(true, Answer: "a.c is done, b.c is left."), new RunFinished(AgentRunStatus.HandedOff), .. second]);
        Assert.Equal([1, 2], handed.Attempts.Select(attempt => attempt.Attempt));
        Assert.Equal(1, handed.Covered);
        Assert.Equal("a.c is done, b.c is left.", handed.Handoff);
        Assert.StartsWith($"The handoff the agent wrote as attempt 1 ended:{NL}a.c is done, b.c is left.{NL}", AgentStreamAccount.Of(handed, AgentWorkCalls.Of(handed.Events, numbers: null), [], keepMessages: 3, conversations: null), StringComparison.Ordinal);
    }

    /// <summary>
    /// A step that goes on with a work is told of every step of it the run made, those the engine does not name among them: the
    /// ended ones named by the one file that holds them, the one that answered last whole, what an earlier one built still
    /// current only while nothing wrote after it, and what a person decided between them, by the answer that stands. Red where
    /// the step its resume names is read alone.
    /// </summary>
    [Fact]
    public async Task TheWholeWorkOfTheAgent_IsTold_AndACallIsCurrentOnlyWhereNothingWroteAfterIt()
    {
        await LeavesAsync("implement", 1, ("b1", AgentLegCalls.BuildToolName, """{"legs":["unit"]}""", Build, true));
        await LeavesAsync("mend", 2);

        var held = new FlowRunHeld(SpeltRun.ItemsOf(null, OrchestrationKit.Spelt));
        var pause = new FlowQuestion("q1", "pause", "blocked", "May the old format go?", ["continue"]);
        pause.Give(new FlowAnswerEntry("continue", "keep the old format", "person", Where: null, Through: null, At: null, Did: null));
        pause.State = "answered";
        held.Say([], [Worked("implement", 1, 2), Worked("mend", 2, 3)]);
        held.Decides([pause]);

        // Nothing wrote since the first step built: the build stands, though the step that answered last never named it.
        var told = Whole(held);
        Assert.Equal(["implement", "mend"], told.Ended.Steps.Select(step => step.Spelling));
        Assert.Empty(told.Open);
        Assert.Equal("mend", told.Answered.Spelling);
        Assert.Empty(told.Since.Changed);
        Assert.Equal(["b1"], told.Since.Standing.Select(call => call.Id));
        Assert.Equal(["- 'blocked' asked: May the old format go? - answered continue: keep the old format"], told.Since.Decided);

        // The next one wrote: what was built before it is told no more.
        await LeavesAsync("close", 3, ("w1", AgentTools.CreateFile, """{"path":"a.c"}""", "written", true));
        held.Say([], [Worked("close", 3, 4)]);
        told = Whole(held);
        Assert.Equal("close", told.Answered.Spelling);
        Assert.Empty(told.Since.Changed);
        Assert.Empty(told.Since.Standing);

        // A runner of the tree after the last answer, and this step's own first attempt: either may have changed the files.
        held.Say([], [Worked("generate", 5, 6), Worked("settle", 7, ended: null)]);
        await StreamAsync(Directory.CreateDirectory(Layout.InstanceDirectory(Disk, "settle", "a1")).FullName, "settle", At(7), ("w2", AgentTools.CreateFile, """{"path":"b.c"}""", "written", true));
        told = Whole(held);
        Assert.Equal(["step 'generate' wrote in this tree", "an earlier attempt of this step wrote"], told.Since.Changed);

        var given = await RenderedAsync(told);
        Assert.Contains("the files may have changed since that work's last answer: step 'generate' wrote in this tree and an earlier attempt of this step wrote.", given, StringComparison.Ordinal);
        Assert.Contains("- steps 'implement' to 'close', this work's 3 earlier steps, each as it ended", given, StringComparison.Ordinal);
        Assert.Contains($"{FlowDecided.Heading}{NL}- 'blocked' asked: May the old format go? - answered continue: keep the old format", given, StringComparison.Ordinal);

        // An answer changed since stands in the place of the one before it, and one the configuration gave is no person's.
        pause.Change(pause.Given[0], "continue", "drop it", through: null, DateTimeOffset.UnixEpoch, "u1", inbox: null, order: 2);
        var configured = new FlowQuestion("q2", "pause", "blocked", "And now?", ["continue"]);
        configured.Give(new FlowAnswerEntry("continue", null, "configuration", Where: null, Through: null, At: null, Did: null));
        configured.State = "answered";
        held.Decides([pause, configured]);
        Assert.Equal(["drop it"], Decided());

        // A question open again - an abort keeps the answer it was given - settles nothing.
        pause.State = "open";
        held.Decides([pause]);
        Assert.Empty(Decided());

        IEnumerable<string?> Decided() => held.Now().DecidedIn(new HashSet<string>([string.Empty])).Select(decided => decided.Text);
    }

    /// <summary>
    /// A step that waits on a person is a step of the work: what it wrote takes back what was asked before it, and what it ran
    /// after that stands. And once it ends, last, what it asked before another step wrote is not current for its ending last. Red
    /// where only steps that ended are read, or calls are put in the order in which their steps ended.
    /// </summary>
    [Fact]
    public async Task AStepThatWaits_IsOfTheWork_AndACallCountsFromWhenItWasAsked()
    {
        var held = new FlowRunHeld(SpeltRun.ItemsOf(null, OrchestrationKit.Spelt));
        await LeavesAsync("implement", 1, ("b1", AgentLegCalls.BuildToolName, """{"legs":["unit"]}""", Build, true));
        await StreamAsync(
            Directory.CreateDirectory(Layout.InstanceDirectory(Disk, "mend", "a1")).FullName,
            "mend",
            At(3),
            ("w1", AgentTools.CreateFile, """{"path":"a.c"}""", "written", true),
            ("b2", AgentLegCalls.BuildToolName, """{"legs":["tools"]}""", Build, true));
        held.Say([], [Worked("implement", 1, 2), Worked("mend", 3, ended: null)]);

        var told = Whole(held);
        Assert.Equal("implement", told.Answered.Spelling);
        Assert.Equal(["mend"], told.Open.Select(step => step.Spelling));
        Assert.Equal(["step 'mend' wrote in this tree"], told.Since.Changed);
        Assert.Equal(["b2"], told.Since.Standing.Select(call => call.Id));
        Assert.Contains($"before the last write: the files may have changed since, so ask anew what you need of it:{NL}- b1: build_leg", await RenderedAsync(told), StringComparison.Ordinal);

        // Another step wrote while it waited, and it was answered and ended after that one.
        await LeavesAsync("close", 5, ("w2", AgentTools.CreateFile, """{"path":"b.c"}""", "written", true));
        held.Say([], [Worked("close", 5, 6)]);
        await AttemptAsync("mend", 8, 1);
        held.Say([], [Worked("mend", 3, 9)]);

        told = Whole(held);
        Assert.Equal("mend", told.Answered.Spelling);
        Assert.Equal(["implement", "close", "mend"], told.Ended.Steps.Select(step => step.Spelling));
        Assert.Empty(told.Since.Changed);
        Assert.Contains($"before the last write: the files may have changed since, so ask anew what you need of it:{NL}- b2: build_leg", await RenderedAsync(told), StringComparison.Ordinal);
    }

    /// <summary>
    /// A question another step asked again is told by the newest answer alone, whichever step answered last, and a write cut off
    /// before it was answered counts from where it began. Red where each step's asking stands beside the other's.
    /// </summary>
    [Fact]
    public async Task AQuestionAnotherStepAskedAgain_IsToldByItsNewestAnswer()
    {
        var held = new FlowRunHeld(SpeltRun.ItemsOf(null, OrchestrationKit.Spelt));
        await LeavesAsync("implement", 1, ("m1", AgentMeasureSupport.ToolName, """{"cell":"row"}""", """{"result":"failed"}""", false), ("l1", AgentLegCalls.ListTestsToolName, """{"leg":"unit"}""", """{"units":[]}""", true));
        await LeavesAsync("mend", 3, ("m2", AgentMeasureSupport.ToolName, """{"cell":"row"}""", """{"result":"passed"}""", true));
        await LeavesAsync("close", 5);
        held.Say([], [Worked("implement", 1, 2), Worked("mend", 3, 4), Worked("close", 5, 6)]);
        Assert.Equal(["l1", "m2"], Whole(held).Since.Standing.Select(call => call.Id));

        // A runner a dead step began and no answer came for may have written until it died.
        var dead = Directory.CreateDirectory(Layout.InstanceDirectory(Disk, "settle", "a1")).FullName;

        using (var stream = StoredStream.Open(Disk, dead, new Masking()))
        {
            await stream.EmitAsync(new RunStarted(1) { At = At(7) });
            await stream.EmitAsync(new ToolCallStarted("r1", AgentLegCalls.RunRunnerToolName, AgentToolRunner.Harness) { At = At(7) });
        }

        held.Say([], [Worked("settle", 7, ended: null)]);
        var told = Whole(held);
        Assert.Empty(told.Since.Standing);
        Assert.Equal(["an earlier attempt of this step wrote"], told.Since.Changed);
    }

    /// <summary>
    /// A reader's tree is brought to a commit for each attempt, so nothing asked before it holds, and the step is told its tree
    /// moved. Red where a move is no event of the work.
    /// </summary>
    [Fact]
    public async Task AReadersTreeMoved_TakesBackWhatWasAskedBeforeIt()
    {
        _harness.OrchestrationStore.WriteAgent(Layout, new AgentRecord { Kind = AgentRecord.KindName, Name = "a1", Orchestrator = "o1", Model = "m", CreatedAt = DateTimeOffset.UnixEpoch, Access = AgentRecord.AccessRead, State = AgentStates.Live });
        var held = new FlowRunHeld(SpeltRun.ItemsOf(null, OrchestrationKit.Spelt));
        await LeavesAsync("implement", 1, ("b1", AgentLegCalls.BuildToolName, """{"legs":["unit"]}""", Build, true));
        await LeavesAsync("mend", 3, ("b2", AgentLegCalls.BuildToolName, """{"legs":["tools"]}""", Build, true));
        held.Say([], [Worked("implement", 1, 2), Worked("mend", 3, 4)]);

        // The second one's tree was brought to its commit after the first one built, and stands so yet.
        var told = Whole(held);
        Assert.Empty(told.Since.Changed);
        Assert.Empty(told.Since.Standing);
        Assert.Contains($"since the last write, and what each call came to - read_result gives an answer whole by the call's number, or its id:{NL}- b2: build_leg", await RenderedAsync(told), StringComparison.Ordinal);

        // The step that answered last was itself brought to another between its attempts: what it built before is told as stale.
        await AttemptAsync("mend", 6, 2);
        held.Say([], [Worked("mend", 3, 7)]);
        told = Whole(held);
        Assert.Empty(told.Since.Changed);
        Assert.Contains($"before the last write: the files may have changed since, so ask anew what you need of it:{NL}- b2: build_leg", await RenderedAsync(told), StringComparison.Ordinal);

        // This step's own was brought to another: what the last one built is of the tree as it was.
        told = Whole(held, movedTo: "abc123");
        Assert.Equal(["your tree was brought to the commit it stands at"], told.Since.Changed);
        Assert.Contains($"before the last write: the files may have changed since, so ask anew what you need of it:{NL}- b2: build_leg", await RenderedAsync(told), StringComparison.Ordinal);
    }

    /// <summary>
    /// The engine's own writes in an agent's tree are writes: a refresh, and a fold that merged there; one that only took from
    /// it is none. Red where the calls alone are read.
    /// </summary>
    [Theory]
    [InlineData("refresh", null, true)]
    [InlineData("fold", "merged", true)]
    [InlineData("fold", "written", false)]
    public async Task ARefreshOrAMerge_IsAWriteOfTheAgentsTree(string type, string? path, bool wrote)
    {
        var held = new FlowRunHeld(SpeltRun.ItemsOf(null, OrchestrationKit.Spelt));
        await LeavesAsync("implement", 1, ("b1", AgentLegCalls.BuildToolName, """{"legs":["unit"]}""", Build, true));
        held.Say([], [Worked("implement", 1, 2), Worked("generate", 3, 4) with { Type = type }]);

        if (path is not null)
        {
            _harness.OrchestrationStore.UpdateFolds(Layout, _ => new FlowFoldChange(Folds:
                [new FlowFoldEntry("f1", "generate", 1, "fold", "a1", "applied", At(4), [new FlowFoldPath("a.c", path, null, new string('a', 64), Changed: true)], [], At(4))]));
        }

        var told = Whole(held);
        Assert.Equal(wrote ? ["step 'generate' wrote in this tree"] : [], told.Since.Changed);
        Assert.Contains(wrote ? "What it ran before the last write" : "What it ran, and what each call came to", await RenderedAsync(told), StringComparison.Ordinal);
    }

    /// <summary>
    /// A work of many rounds is kept in one file, each step appended once, and named there: what a step is given does not grow
    /// with the rounds before it, and the work is read on, never again. Red where a round writes or says an earlier one again.
    /// </summary>
    [Fact]
    public async Task AWorkOfManyRounds_IsNamedByOneFile_AndNoRoundIsSaidAgain()
    {
        var held = new FlowRunHeld(SpeltRun.ItemsOf(null, OrchestrationKit.Spelt));
        var lengths = new List<int>();
        FlowAgentWorkTold? told = null;

        for (var round = 2; round < 10; round++)
        {
            var instance = $"close+{round}";
            await LeavesAsync(instance, round * 10, ("w" + round, AgentTools.CreateFile, """{"path":"a.c"}""", "written", true));
            File.WriteAllText(Path.Combine(Layout.InstanceDirectory(Disk, instance, "a1"), OrchestratorLayout.StepNotesFileName), $"round {round}");
            held.Say([], [Worked("close", round * 10, (round * 10) + 5) with { Instance = instance }]);
            told = Whole(held);
            lengths.Add((await RenderedAsync(told)).Length);
        }

        // One round is said alone; from the second on, only the newest is, and the file.
        Assert.Single(lengths.Skip(1).Distinct());
        var kept = File.ReadAllText(told!.Ended.File);
        Assert.All(Enumerable.Range(2, 8), round => Assert.Equal(1, kept.Split($"Notes: round {round}").Length - 1));

        // Each step's record is read once.
        Assert.Equal((8, 1), (told.Ended.Steps.Count, _left["close+2"]));
    }

    /// <summary>
    /// A turn's calls are asked at once and run after its writes: a build asked with an edit and answered after it is of the files
    /// as they stand, to whoever goes on, whichever step answered last; one answered before it is not. Red where a call is put
    /// by when it was asked, or the two that read a stream put it otherwise.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ABuildAskedInOneTurnWithAnEdit_StandsWhereItRanAfterIt(bool after)
    {
        AgentToolCall edit = new("w1", AgentTools.CreateFile), build = new("b1", AgentLegCalls.BuildToolName);
        AgentEvent[] answers =
        [
            new ToolCallFinished("w1", Ok: true, TimeSpan.Zero, """{"path":"a.c"}""", "written", Ran: true),
            new ToolCallFinished("b1", Ok: true, TimeSpan.Zero, """{"legs":["unit"]}""", Build, Ran: true),
        ];

        // As Claude Code gives a turn: each call begun as its answer streams, the message, then each result as it ran.
        AgentEvent[] turn =
        [
            new RunStarted(1),
            new ToolCallStarted("w1", AgentTools.CreateFile, AgentToolRunner.Harness),
            new ToolCallStarted("b1", AgentLegCalls.BuildToolName, AgentToolRunner.Harness),
            new AssistantMessage(string.Empty, [edit, build]),
            .. after ? answers : answers.Reverse(),
        ];
        var directory = Directory.CreateDirectory(Layout.InstanceDirectory(Disk, "implement", "a1")).FullName;

        using (var stream = StoredStream.Open(Disk, directory, new Masking()))
        {
            foreach (var (at, @event) in turn.Index())
            {
                await stream.EmitAsync(@event with { At = At(1).AddSeconds(at) });
            }
        }

        await LeavesAsync("mend", 3);
        var held = new FlowRunHeld(SpeltRun.ItemsOf(null, OrchestrationKit.Spelt));
        held.Say([], [Worked("implement", 1, 2), Worked("mend", 3, 4)]);

        Assert.Equal(after ? ["b1"] : [], Whole(held).Since.Standing.Select(call => call.Id));
        Assert.Equal(after, Assert.Single(AgentWorkCalls.Of(turn, numbers: null).Calls).Holds);
    }

    /// <summary>
    /// Two works that become one, as a step goes on with both, keep what the last runner came to, which was the last write
    /// itself. Red where joining them takes a write's own answer back.
    /// </summary>
    [Fact]
    public async Task TwoWorksJoined_KeepTheRunnersAnswerThatWasTheLastWrite()
    {
        await LeavesAsync("redo", 1, ("r1", AgentLegCalls.RunRunnerToolName, """{"runner":"generate"}""", """{"passed":true,"verdicts":[]}""", true));
        await LeavesAsync("implement", 3);
        var held = new FlowRunHeld(SpeltRun.ItemsOf(null, OrchestrationKit.Spelt));
        held.Say([], [Worked("redo", 1, 2), Worked("implement", 3, 4)]);

        Assert.Empty(Whole(held).Since.Standing);
        var told = Whole(held, also: "redo");
        Assert.Equal(["redo", "implement"], told.Ended.Steps.Select(step => step.Spelling));
        Assert.Equal(["r1"], told.Since.Standing.Select(call => call.Id));
    }

    /// <summary>
    /// The stream of a step that waits is read on from where the ask before left it, however many ask: each event is read once.
    /// Red where an ask reads it from its start.
    /// </summary>
    [Fact]
    public async Task AWaitingStepsStream_IsReadOnce_HoweverManyAsk()
    {
        await LeavesAsync("implement", 1);
        var directory = Directory.CreateDirectory(Layout.InstanceDirectory(Disk, "mend", "a1")).FullName;
        await StreamAsync(directory, "mend", At(3), [.. Enumerable.Range(0, 300).Select(at => ($"v{at}", AgentTools.ViewFile, "{\"path\":\"a.c\"}", "x", true))]);
        var held = new FlowRunHeld(SpeltRun.ItemsOf(null, OrchestrationKit.Spelt));
        held.Say([], [Worked("implement", 1, 2), Worked("mend", 3, ended: null)]);

        var first = Work.Counted(() => Whole(held));
        var next = Work.Counted(() => Whole(held));
        Assert.True(first > 900, $"{first} steps");
        Assert.True(next < 300, $"{next} steps, the first ask {first}");
    }

    /// <summary>An issue tool writes the agent's own records, a note to another work item's agent the run's, and neither a file of the tree. Red where its capability alone tells what writes.</summary>
    [Fact]
    public void AToolThatWritesRecords_WritesNoTree()
    {
        var records = AgentTools.Registry.Where(tool => tool.OfTheRun && tool.Needs == AgentCapability.Write).Select(tool => tool.Name).ToList();

        Assert.Equal([AgentTools.NoteSlice, AgentTools.FileIssue, AgentTools.AmendIssue, AgentTools.CloseIssue], records);
        Assert.All(records, tool => Assert.False(AgentTools.Writes(tool, "{}") || AgentTools.MayWrite(tool, input: null), tool));
        Assert.True(AgentTools.Writes(AgentTools.CreateFile, "{}"));
    }

    /// <summary>
    /// What the engine added to an agent's handoff goes on with it: a call of the attempts it covers that it does not name is
    /// told beside it, and one it names is not - after a second handoff too, whichever attempt ran it, and what was cut off among
    /// them. The handoff is what its event holds: held to a schema, Claude Code gives it as no message, and what the agent said
    /// last is an older sentence; one it did not answer is none, whatever it said after it was asked. Red where the handoff stands
    /// alone for its attempts, is read of the messages, or takes what ran before the one before it away.
    /// </summary>
    [Fact]
    public void AnAnsweredHandoff_IsTold_WithTheCallsItDoesNotName()
    {
        AgentEvent[] first =
        [
            new RunStarted(1),
            .. Call("m1", AgentMeasureSupport.ToolName, """{"cell":"one"}""", """{"result":"passed"}"""),
            .. Call("m2", AgentMeasureSupport.ToolName, """{"cell":"two"}""", """{"result":"failed"}"""),
            new AssistantMessage("I will measure cell three now.", []),
            new ToolCallStarted("r1", AgentLegCalls.RunRunnerToolName, AgentToolRunner.Harness),
            new MessageSent("Hand off.", AgentMessageKind.HandoffQuestion),
        ];
        AgentEvent[] second = [new RunFinished(AgentRunStatus.HandedOff), new RunStarted(2), .. Call("v1", AgentTools.ViewFile, """{"path":"a.c"}""", "x")];

        var handed = AgentAttempt.SinceTold([.. first, new HandoffAnswered(true, Answer: "Cell one passes (m1)."), .. second]);
        var said = AgentStreamAccount.Of(handed, AgentWorkCalls.Of(handed.Events, numbers: null), [], keepMessages: 3, conversations: null)!;
        Assert.Contains("Cell one passes (m1).", said, StringComparison.Ordinal);
        Assert.Contains("- m2: measure", said, StringComparison.Ordinal);
        Assert.DoesNotContain("- m1: measure", said, StringComparison.Ordinal);
        Assert.Contains("- v1: view_file", said, StringComparison.Ordinal);
        Assert.Contains("- run_runner (r1): begun, no answer: check it", said, StringComparison.Ordinal);
        Assert.DoesNotContain("cell three", said, StringComparison.Ordinal);

        // The second handed off too, naming none of the first's, and the third died: nothing of the first is lost.
        var again = AgentAttempt.SinceTold(
        [
            .. first, new HandoffAnswered(true, Answer: "Cell one passes (m1)."), .. second,
            new HandoffAnswered(true, Answer: "Cell one passes (m1); I read a.c."), new RunFinished(AgentRunStatus.HandedOff),
            new RunStarted(3), .. Call("v2", AgentTools.ViewFile, """{"path":"b.c"}""", "x"),
        ]);
        said = AgentStreamAccount.Of(again, AgentWorkCalls.Of(again.Events, numbers: null), [], keepMessages: 3, conversations: null)!;
        Assert.StartsWith($"The handoff the agent wrote as attempt 2 ended:{NL}Cell one passes (m1); I read a.c.{NL}", said, StringComparison.Ordinal);
        Assert.Contains("- m2: measure", said, StringComparison.Ordinal);
        Assert.Contains("- run_runner (r1): begun, no answer: check it", said, StringComparison.Ordinal);
        Assert.DoesNotContain("- m1: measure", said, StringComparison.Ordinal);

        // The newest answered, and the run was killed before anybody kept it: the engine's account tells it whole, with its conversation.
        var killed = AgentAttempt.SinceTold([.. first, new HandoffAnswered(true, Answer: "Cell one passes (m1).")]);
        Assert.Equal([1], killed.Conversed.Select(attempt => attempt.Attempt));
        said = AgentStreamAccount.Of(killed, AgentWorkCalls.Of(killed.Events, numbers: null), [], keepMessages: 3, ["one"])!;
        Assert.StartsWith($"The handoff the agent wrote as attempt 1 ended:{NL}Cell one passes (m1).{NL}", said, StringComparison.Ordinal);
        Assert.Contains("- m2: measure", said, StringComparison.Ordinal);
        Assert.DoesNotContain("last messages", said, StringComparison.Ordinal);
        Assert.EndsWith("Its conversation, the newest iteration first, is 'one', which read_result gives page by page.", said, StringComparison.Ordinal);

        Assert.Null(AgentAttempt.SinceTold([.. first, new HandoffAnswered(false, "it took too long"), .. second]).Handoff);
    }

    /// <summary>
    /// What a person answered reaches the agent that goes on with the work through the engine itself, in the session that took
    /// the run up and answered: the step after the question is handed the whole work and the decision. Red where the engine hands
    /// no answer over, or a run taken up holds none of its work.
    /// </summary>
    [Fact]
    public async Task APersonsAnswer_ReachesTheNextAgent_InARunTakenUpAgain()
    {
        var layout = OrchestratorLayout.Of(new HarnessLayout(_temp.Path, _temp.Path), "r1");
        var clock = new JumpingClock();
        FlowAgentWorkTold? told = null;
        var runner = new Runner(run =>
        {
            if (run.Step.Name == "mend")
            {
                var reader = new FlowAgentWorkReader(_harness.OrchestrationStore, Disk, layout, Definition, step => Read(run.Ids.Spelt(step.Instance), layout.InstanceDirectory(Disk, step.Instance, step.Agent)), clock);
                told = run.Held.WorkOf(run.WorksIn!)!.Told(run, reader, numbers: null, movedTo: null, Token);
            }

            if (run.Step.Name == "implement")
            {
                var directory = Directory.CreateDirectory(layout.InstanceDirectory(Disk, run.Instance, run.WorksIn!)).FullName;
                File.WriteAllText(Path.Combine(directory, OrchestratorLayout.StepOutputFileName), "{}");
                using var stream = StoredStream.Open(Disk, directory, new Masking());

                foreach (var @event in Call("b1", AgentLegCalls.BuildToolName, """{"legs":["unit"]}""", Build).Prepend(new RunStarted(1)))
                {
                    stream.EmitAsync(@event with { At = clock.GetUtcNow() }).AsTask().GetAwaiter().GetResult();
                }
            }

            return run.Step.Type == "pause"
                ? run.Answers.Count > 0
                    ? FlowStepResult.Ended(passed: true, HarnessExit.Success)
                    : FlowStepResult.Asking(new FlowQuestion("q0", "pause", "blocked", "May the old format go?", ["continue", "abort"]))
                : FlowStepResult.Ended(passed: true, HarnessExit.Success);
        });

        using (var records = new FlowRunRecords(_harness.FileSystem, _harness.OrchestrationStore, layout, FlowRunContext.Of("r1", Definition)))
        {
            var end = await TestAdvice.Coordinator(Definition, runner, new RunnerFacts(), clock, records: records).RunAsync(Token);
            Assert.True(FlowRunStatus.Paused == end.Status, end.Summary);
        }

        using (var records = new FlowRunRecords(_harness.FileSystem, _harness.OrchestrationStore, layout, FlowRunContext.Of("r1", Definition)))
        {
            var resume = new FlowResume(_harness.OrchestrationStore, layout, _harness.FileSystem).Load(Definition, _harness.OrchestrationStore.ReadDefinition(layout)!);
            var coordinator = TestAdvice.Coordinator(Definition, runner, new RunnerFacts(), clock, records: records, resume: resume);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "continue", text: null, out var problem), problem);
            var end = await coordinator.RunAsync(Token);
            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
        }

        Assert.Equal("implement", told!.Answered.Spelling);
        Assert.Equal(["- 'blocked' asked: May the old format go? - answered continue"], told.Since.Decided);
    }

    /// <summary>What a leg tool's answer came to is told by its legs, a listing's by its count, a refusal's by its words. Red where it is told as done or failed alone.</summary>
    [Theory]
    [InlineData("build_leg", """{"verdicts":[{"leg":"a","verdict":"passed"},{"leg":"b","verdict":"failed"},{"leg":"c","verdict":"passed"}]}""", false, "passed: a, c; failed: b")]
    [InlineData("run_runner", """{"passed":false,"refused":"the runner is not declared"}""", false, "refused: the runner is not declared")]
    [InlineData("list_tests", """{"listed":true,"units":[{"unit":"u","tests":["a","b"]},{"unit":"v","tests":["c"]}]}""", true, "units: 2, tests: 3")]
    [InlineData("list_tests", """{"listed":false,"reason":"its build failed"}""", false, "not listed: its build failed")]
    [InlineData("build_leg", "the leg is not declared", false, "failed")]
    [InlineData("measure", """{"result":"passed"}""", true, "passed")]
    public void WhatALegToolCameTo_IsSaidByItsLegs(string tool, string answer, bool ok, string found)
        => Assert.Equal(found, AgentCallLog.FoundIn(tool, answer, ok));

    /// <summary>The calls of an attempt are read, and those its answer cites told apart, in work linear in the attempt.</summary>
    [Fact]
    public void TheCallsOfAnAttempt_AreToldInWorkLinearInIt()
        => LinearWork.HoldsAtAnySize(size =>
        {
            AgentEvent[] attempt = [.. Enumerable.Range(0, size).SelectMany(at => Call($"c-{at}", AgentMeasureSupport.ToolName, $$"""{"cell":"{{at}}"}""", """{"result":"passed"}"""))];
            return () => Assert.Equal(size - 1, AgentWorkCalls.Of(attempt, numbers: null).Untold("c-0", handoff: null).Count);
        });

    /// <summary>One agent whose work four steps go on with one another in, a runner of the repository's between them.</summary>
    private static readonly WorkflowDefinition Definition = WorkflowFileParser.Parse("workflows/flow/flow.yml", """
        name: flow
        steps:
          - name: make
            type: create-agent
            agent: builder
          - name: implement
            type: reason
            prompt: p.md
            outputs: s.json
            in: make
            access: write
            dependsOn: [make]
          - name: redo
            type: reason
            prompt: p.md
            outputs: s.json
            in: make
            access: write
            dependsOn: [implement]
          - name: blocked
            type: pause
            question: May the old format go?
            options: [continue]
            dependsOn: [implement]
          - name: mend
            type: reason
            prompt: p.md
            outputs: s.json
            resume: implement
            dependsOn: [blocked]
          - name: close
            type: reason
            prompt: p.md
            outputs: s.json
            resume: implement
            dependsOn: [mend]
          - name: generate
            type: run
            runner: generate
            in: make
            dependsOn: [close]
          - name: settle
            type: reason
            prompt: p.md
            outputs: s.json
            resume: implement
            dependsOn: [generate]
        """);

    private OrchestratorLayout Layout => OrchestratorLayout.Of(new HarnessLayout(_temp.Path, _temp.Path), "o1");

    /// <summary>What the step that settles is told of the whole work, the engine naming the one its resume names alone, or <paramref name="also"/> another.</summary>
    private FlowAgentWorkTold Whole(FlowRunHeld held, string? movedTo = null, string? also = null)
    {
        var goesOnWith = held.Now().WorkOf("a1")!;
        var named = Directory.Exists(Layout.InstanceDirectory(Disk, "implement", "a1")) ? "implement" : "close+2";

        return goesOnWith.Told(
            new FlowStepRun(
                Definition.PlaceOf("settle").Step,
                "settle",
                2,
                FlowValue.Missing,
                null,
                null,
                [],
                FlowRunEvents.None,
                Place: new FlowRunPlace(_temp.Path, "o1", StartCommit: null, Definition),
                WorksIn: "a1",
                Declared: Definition.PlaceOf("settle"))
            {
                Held = held.Now(),
                GoesOnWith = [new FlowWorkedFrom(named, "a1"), .. also is null ? Array.Empty<FlowWorkedFrom>() : [new FlowWorkedFrom(also, "a1")]],
            },
            new FlowAgentWorkReader(_harness.OrchestrationStore, Disk, Layout, Definition, step => ReadIn(step.Instance), TimeProvider.System),
            numbers: null,
            movedTo,
            Token)!;
    }

    /// <summary>What a step that settles is given of <paramref name="told"/>.</summary>
    private async Task<string> RenderedAsync(FlowAgentWorkTold told)
    {
        var directory = Directory.CreateDirectory(Layout.InstanceDirectory(Disk, "settle", "a1")).FullName;

        return await Builder.RenderOnAsync(
            new AgentContinuationWork("implement", told.Open, [], [], CutOff: false, told.Ended) { Answered = told.Answered },
            told.Since,
            "Settle it.",
            numbers: null,
            OrchestratorLayout.HandedDirectory(directory),
            directory,
            Reads,
            Token);
    }

    /// <summary>How often each step's record was read.</summary>
    private readonly Dictionary<string, int> _left = new(StringComparer.Ordinal);

    private AgentContinuedStep ReadIn(string instance)
    {
        _left[instance] = _left.GetValueOrDefault(instance) + 1;
        return Read(instance, Layout.InstanceDirectory(Disk, instance, "a1"));
    }

    private static DateTimeOffset At(int minutes) => DateTimeOffset.UnixEpoch.AddMinutes(minutes);

    /// <summary>A step of the agent's as the engine says it, begun and ended so many minutes on; one that waits where it has not ended.</summary>
    private static FlowSnapshotStep Worked(string id, int began, int? ended)
    {
        var place = Definition.PlaceOf(id);
        return new(id, place, place.Step.Type, false, ended is null ? FlowInstanceState.Paused : FlowInstanceState.Done, 1, 1, At(began), ended is { } minutes ? At(minutes) : null, null, null, null, null, null, null, "a1", null, null, null, null, FlowValue.Missing, null, null, [], []);
    }

    /// <summary>Writes what a step of the agent's left: its stream, from <paramref name="minutes"/> on, and an answer.</summary>
    private async Task LeavesAsync(string instance, int minutes, params (string Id, string Tool, string Input, string Result, bool Ok)[] calls)
    {
        var directory = Directory.CreateDirectory(Layout.InstanceDirectory(Disk, instance, "a1")).FullName;
        File.WriteAllText(Path.Combine(directory, OrchestratorLayout.StepOutputFileName), "{}");
        await StreamAsync(directory, instance, At(minutes), calls);
    }

    /// <summary>A step of the agent's goes on in its stream, in the attempt <paramref name="attempt"/>, and answers.</summary>
    private async Task AttemptAsync(string instance, int minutes, int attempt)
    {
        var directory = Layout.InstanceDirectory(Disk, instance, "a1");
        File.WriteAllText(Path.Combine(directory, OrchestratorLayout.StepOutputFileName), "{}");

        using var stream = StoredStream.Open(Disk, directory, new Masking());
        await stream.EmitAsync(new RunStarted(attempt) { At = At(minutes) });
        await stream.EmitAsync(new AssistantMessage("done", []) { At = At(minutes) });
    }

    /// <summary>Ends each step as <paramref name="ends"/> answers it, on the thread it is asked on.</summary>
    private sealed class Runner(Func<FlowStepRun, FlowStepResult> ends) : IFlowStepRunner
    {
        public Task<FlowStepResult> RunAsync(FlowStepRun run, CancellationToken cancellationToken) => Task.FromResult(ends(run));

        public Task<string?> HandoffAsync(FlowStepRun run, CancellationToken cancellationToken) => Task.FromResult<string?>(null);
    }

    private sealed class RunnerFacts : IFlowRunnerFacts
    {
        public bool WritesTree(string runner) => false;
    }

    private static IFileSystem Disk { get; } = new PhysicalFileSystem(Core.Platform.FilePermissionsFactory.Create());

    private AgentContinuation Builder => new(Disk, _harness.Output, TimeProvider.System);

    private AgentPolicyGround Reads => PolicyGrounds.Of(_temp.Path, [_temp.Path], [_temp.Path], [], [], []);

    private static AgentContinuedStep Read(string name, string directory) => AgentContinuedStep.Read(Disk, name, name, "done", directory);

    private string Step(string name) => Directory.CreateDirectory(_temp.Combine("agent", "steps", name)).FullName;

    private AgentCallLog Log(string step) => new(Disk, _temp.Combine("agent"), step, TimeProvider.System);

    private static AgentEvent[] Call(string id, string tool, string input, string result, bool ok = true)
        => [new ToolCallStarted(id, tool, AgentToolRunner.Harness), new ToolCallFinished(id, ok, TimeSpan.Zero, input, result, Ran: true)];

    /// <summary>Writes a step's stream, a second between one event and the next, each call that is numbered given its number as the runtime gives it.</summary>
    private async Task StreamAsync(string directory, string step, DateTimeOffset from, params (string Id, string Tool, string Input, string Result, bool Ok)[] calls)
    {
        var log = Log(step);
        var at = from;

        using var stream = StoredStream.Open(Disk, directory, new Masking());
        await SayAsync(new RunStarted(1));
        await SayAsync(new MessageSent("Build the item.", AgentMessageKind.FirstPrompt));
        await SayAsync(new MessageSent("The person answered: yes.", AgentMessageKind.FirstPrompt));

        foreach (var (id, tool, input, result, ok) in calls)
        {
            if (AgentCallLog.Tools.Contains(tool))
            {
                _ = log.Take(id, tool, input, result, ok, Token);
            }

            await SayAsync(new ToolCallStarted(id, tool, AgentToolRunner.Harness));
            await SayAsync(new ToolCallFinished(id, ok, TimeSpan.Zero, input, result, Ran: true));
            await SayAsync(new AssistantMessage($"after {id}", [new AgentToolCall(id, tool)]));
        }

        async Task SayAsync(AgentEvent @event)
        {
            at = at.AddSeconds(1);
            await stream.EmitAsync(@event with { At = at });
        }
    }
}
