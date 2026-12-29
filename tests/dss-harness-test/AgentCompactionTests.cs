using System.Text.Json;
using DssHarness.Core.Agents;
using DssHarness.Core.Agents.Loop;
using DssHarness.Core.Agents.Policy;
using DssHarness.Core.Agents.Runtime;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Web;

namespace DssHarness.Tests;

/// <summary>
/// The engine's compaction: the reduction the engine works out from the stored stream - the same input
/// always the same record, no model in it - the run context and the task whole, the last iterations word for word, the
/// earlier messages reduced with their calls one line and their results left out, one too long for the part given by
/// reference,
/// and the new conversation it begins, on every client.
/// </summary>
public sealed class AgentCompactionTests : IDisposable
{
    private readonly TempDirectory _temp = new();
    private readonly HarnessFactory _harness = new();

    public void Dispose() => _temp.Dispose();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>The ground of a step given every capability, read among them: it reads every result by its id.</summary>
    private AgentPolicyGround Reads => PolicyGrounds.Of(_temp.Path, [_temp.Path], [_temp.Path], [], [], []);

    /// <summary>The results of the step <c>step</c>, where a compaction keeps the messages it gives by reference.</summary>
    private KeptResults Kept => KeptResults.Of(new PhysicalFileSystem(FilePermissionsFactory.Create()), _temp.Combine("step"));

    /// <summary>The record says what it is, holds the run context and the task whole, the reduced part, the last iterations word for word, and the task again.</summary>
    [Fact]
    public void TheRecord_SaysWhatItIs_HoldsThePartsWhole_AndEndsWithTheTaskAgain()
    {
        var compacted = AgentCompaction.Reduce(Stream(), new AgentCompactionBounds(), Reads, Kept, last: 2);

        // The earlier iterations: the message text whole, the thinking left out, each call one line with its input cut,
        // how it ended and the path, the result itself left out; the engine's message since the first whole, in its
        // place; the last iterations word for word, by the continuation record's rule and bounds; the task again.
        Assert.Equal(
            Lines(
                "This conversation was compacted by the engine at iteration 4. Everything up to iteration 2 is reduced to what you wrote and what you called; the last 2 iterations are word for word.",
                string.Empty,
                "The run context and the task, as they were sent:",
                string.Empty,
                "do the work",
                string.Empty,
                "Reduced, everything up to the last iterations:",
                string.Empty,
                "iteration 1: the first message",
                """  call c-1 (view_file): {"path":"a.txt"} (ok) [path: a.txt]""",
                "iteration 2: the second message",
                """  call c-2 (create_file): {"path":"made.txt","content":"x"} (the error's first line) [path: made.txt]""",
                AgentContinuation.EngineSaid,
                "what the engine said",
                string.Empty,
                "The last iterations, word for word:",
                string.Empty,
                "iteration 3 of 4:",
                "the third message",
                string.Empty,
                "iteration 4 of 4:",
                "the fourth message",
                string.Empty,
                "The task again:",
                string.Empty,
                "do the work"),
            compacted.Record);
        Assert.Equal((2, 2), (compacted.KeptWordForWord, compacted.Reduced));
    }

    /// <summary>
    /// A step not given read is told a call's whole result among the last iterations by the call's id, which its read_result
    /// reads it back by, and no call line names the paths its input names - a path it cannot open; a step given read is told
    /// the file and the paths. Red where a compaction names the file or the paths whatever the step reads
    /// (KeptPlaces.OfCall, AgentCompaction.Reduced).
    /// </summary>
    [Fact]
    public async Task AStepNotGivenRead_IsToldACallsWholeResultByItsId_AndNoPathOfACallsInput()
    {
        var step = Directory.CreateDirectory(_temp.Combine("step")).FullName;
        var file = AgentCallRecords.ResultFile(step, "c-3");
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, "the whole of c-3");
        AgentEvent[] stream =
        [
            .. Stream()[..^2],
            new TurnStarted(4),
            new ToolCallStarted("c-3", AgentTools.ViewFile, AgentToolRunner.Harness),
            new AssistantMessage("the fourth message", [new AgentToolCall("c-3", AgentTools.ViewFile)]),
            new ToolCallFinished("c-3", Ok: true, TimeSpan.Zero, """{"path":"b.txt"}""", "the first page of c-3", file),
        ];
        var notRead = PolicyGrounds.Of(_temp.Path, [_temp.Path], [_temp.Path], [], [], [], capabilities: [AgentCapability.Write, AgentCapability.Run, AgentCapability.Web]);

        var record = AgentCompaction.Reduce(stream, new AgentCompactionBounds(), notRead, Kept, last: 2).Record;

        Assert.Contains("[the whole result is 'c-3', which read_result gives page by page]", record, StringComparison.Ordinal);
        Assert.Contains("""  call c-1 (view_file): {"path":"a.txt"} (ok)""" + Environment.NewLine, record, StringComparison.Ordinal);
        Assert.DoesNotContain("[path", record, StringComparison.Ordinal);
        Assert.DoesNotContain(_temp.Path, record, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("the whole of c-3", (await KeptResults.Of(new PhysicalFileSystem(FilePermissionsFactory.Create()), step).ReadAsync("c-3", 1, Token))!.Text);

        var read = AgentCompaction.Reduce(stream, new AgentCompactionBounds(), Reads, Kept, last: 2).Record;

        Assert.Contains($"[the whole result is '{file}']", read, StringComparison.Ordinal);
        Assert.Contains("""  call c-1 (view_file): {"path":"a.txt"} (ok) [path: a.txt]""", read, StringComparison.Ordinal);
    }

    /// <summary>
    /// The record says where the work stands before what led there: the last standing the agent kept, whichever client named
    /// the call and whichever run of the attempt it was kept in - never one that was refused, or one replaced - then the files
    /// its tree says it changed, or that it changed none; and neither where neither is given. Red where the first of them is
    /// taken, or a refused one is.
    /// </summary>
    [Fact]
    public void TheRecord_SaysWhereTheWorkStands_ByTheLastKept_ThenByItsTree()
    {
        AgentEvent[] kept =
        [
            .. Stream(),
            .. Keeping("k-1", 5, """{"done":"the old account","left":"x","next":"x"}"""),
            new RunStarted(1),
            .. Keeping("k-2", 1, """{"done":"the parser","left":"the printer\nand its row","next":"print one line","decided":" "}"""),
            .. Keeping("k-3", 2, """{"done":"","left":"y","next":"y"}""", ok: false),
            new TurnStarted(3),
            new AssistantMessage("the last message", []),
        ];

        var record = AgentCompaction.Reduce(kept, new AgentCompactionBounds(), Reads, Kept, last: 1, changed: ["src/a.cs", "src/b.cs"]).Record;

        Assert.Contains(
            Lines(
                "do the work",
                string.Empty,
                "Where your work stood, as you kept it at iteration 6:",
                "- Done: the parser",
                "- Left: the printer\nand its row",
                "- Next: print one line",
                string.Empty,
                "The files your work has changed so far, as its tree says; view one again here before you edit it:",
                "src/a.cs",
                "src/b.cs",
                string.Empty,
                "Reduced, everything up to the last iterations:"),
            record,
            StringComparison.Ordinal);

        var none = AgentCompaction.Reduce(Stream(), new AgentCompactionBounds(), Reads, Kept, last: 1, changed: []).Record;
        Assert.Contains(Lines("do the work", string.Empty, "Your work has changed no file so far, as its tree says.", string.Empty, "Reduced,"), none, StringComparison.Ordinal);
    }

    /// <summary>
    /// What the agent left as its conversation came near its context stands first after the task, once: neither the question,
    /// which told it to stop, nor the message that answered it is among the iterations. Where the agent wrote on after it, it
    /// stands still, said to be older than what follows, and what it covers is named by an id alone. Red where the question
    /// stands in the record, or a message the handoff covers does.
    /// </summary>
    [Fact]
    public void TheRecord_GivesTheHandoffFirst_AndNeverItsQuestion()
    {
        AgentEvent[] handed =
        [
            .. Stream(),
            new HandoffAsked("nearly full"),
            new MessageSent(AgentHandoffSignal.FullPrompt, AgentMessageKind.HandoffQuestion),
            new TurnStarted(5),
            new AssistantMessage("Done: the parser.", []),
            new HandoffAnswered(true, null, "Done: the parser."),
            new RunFinished(AgentRunStatus.ContextHandedOff),
        ];

        var record = AgentCompaction.Reduce(handed, new AgentCompactionBounds(), Reads, Kept, last: 1).Record;

        Assert.Contains(Lines("do the work", string.Empty, "What you left for yourself as the conversation before this one ended:", "Done: the parser.", string.Empty, "All of the work so far is kept word for word,"), record, StringComparison.Ordinal);
        Assert.Equal(2, record.Split("Done: the parser.").Length);
        Assert.Contains("the fourth message", record, StringComparison.Ordinal);
        Assert.DoesNotContain("start nothing new", record, StringComparison.Ordinal);

        // It was written with the last iterations in view: none stands word for word.
        Assert.DoesNotContain("word for word:", record, StringComparison.Ordinal);

        AgentEvent[] later = [.. handed, new RunStarted(1), new TurnStarted(1), new AssistantMessage("the sixth message", [])];
        record = AgentCompaction.Reduce(later, new AgentCompactionBounds(), Reads, Kept, last: 1).Record;
        Assert.Contains(Lines("do the work", string.Empty, "What you left for yourself at iteration 5, before what follows below:", "Done: the parser.", string.Empty, "The work before that is left out here, up to iteration 5:"), record, StringComparison.Ordinal);
        Assert.DoesNotContain("the fourth message", record, StringComparison.Ordinal);
        Assert.Contains("the sixth message", record, StringComparison.Ordinal);
    }

    /// <summary>
    /// Fourteen conversations of one attempt, each like the one before and each handed off: the message the next begins with
    /// holds the handoff and a line for each call of the one before it alone, so it is as long after the thirteenth as after the second. What the ones
    /// before wrote and called, and what each left, is read back from the one id it names, each naming the one before it.
    /// What the engine said that binds the work is told in every one; what it said of an answer of its time is not. Red
    /// where a record tells the calls or the handoffs of the conversations before, or keeps none of them.
    /// </summary>
    [Fact]
    public async Task ManyConversationsHandedOff_BeginTheNextWithTheLastOnesWorkAlone_AndNothingIsLost()
    {
        const int Conversations = 14;
        Directory.CreateDirectory(_temp.Combine("step"));
        List<AgentEvent> attempt = [];
        List<AgentCompacted> begun = [];

        for (var at = 1; at < Conversations; at++)
        {
            attempt.AddRange(
            [
                new RunStarted(1),
                new MessageSent(begun.Count == 0 ? "do the work" : begun[^1].Record, AgentMessageKind.FirstPrompt),
                .. Enumerable.Range(1, 5).SelectMany(turn => new AgentEvent[]
                {
                    new TurnStarted(turn),
                    new AssistantMessage($"part {at:D2}-{turn} is read", [new AgentToolCall($"c-{at:D2}-{turn}", "view_file")]),
                    new ToolCallFinished($"c-{at:D2}-{turn}", true, TimeSpan.Zero, $$"""{"path":"part-{{at:D2}}-{{turn}}.txt"}""", new string('r', 500)),
                }),
                .. at == 2 ? [new MessageSent("the person's own word", AgentMessageKind.Note), new MessageSent("mend that answer", AgentMessageKind.Repair)] : Array.Empty<AgentEvent>(),
                new MessageSent(AgentHandoffSignal.FullPrompt, AgentMessageKind.HandoffQuestion),
                new TurnStarted(6),
                new AssistantMessage($"left by {at:D2}", []),
                new HandoffAnswered(true, null, $"left by {at:D2}"),
                new RunFinished(AgentRunStatus.ContextHandedOff),
            ]);
            begun.Add(AgentCompaction.Reduce(attempt, new AgentCompactionBounds(), Reads, Kept));
        }

        // From the third on, for the second is told nothing of a conversation before the one it goes on from.
        var sizes = begun.Skip(2).Select(one => one.Record.Length).ToList();
        Assert.True(sizes.Max() - sizes.Min() <= 20, string.Join(", ", begun.Select(one => one.Record.Length)));

        var last = begun[^1].Record;
        Assert.Contains("left by 13", last, StringComparison.Ordinal);
        Assert.DoesNotContain("left by 12", last, StringComparison.Ordinal);
        Assert.Contains("part-13-1.txt", last, StringComparison.Ordinal);
        Assert.DoesNotContain("part-12-", last, StringComparison.Ordinal);
        Assert.Equal(2, last.Split("the person's own word").Length);
        Assert.DoesNotContain("mend that answer", last, StringComparison.Ordinal);
        Assert.Equal((0, 13 * 5), (begun[^1].KeptWordForWord, begun[^1].Reduced));
        Assert.DoesNotContain(new string('r', 50), last, StringComparison.Ordinal);

        // Back through every one, by the ids alone, the last with what its calls answered.
        var from = last;

        for (var at = Conversations - 1; at >= 1; at--)
        {
            var named = System.Text.RegularExpressions.Regex.Match(from, $"with id '({StoredStream.MessagePrefix}[0-9a-f]+)'").Groups[1].Value;
            from = (await Kept.ReadAsync(named, 1, Token))!.Text;
            Assert.Contains($"left by {at:D2}", from, StringComparison.Ordinal);
            Assert.All(Enumerable.Range(1, 5), turn => Assert.Contains($"part-{at:D2}-{turn}.txt", from, StringComparison.Ordinal));
            Assert.Contains(new string('r', 500), from, StringComparison.Ordinal);
        }

        Assert.Contains("This is where the work began.", from, StringComparison.Ordinal);
    }

    /// <summary>
    /// Nothing an agent wrote is lost to a cut: the input of a call past the bound stands by its head in the reduced part with
    /// the id that gives it whole, and the conversation a later handoff covers is kept with its thinking and each call's input
    /// and result, word for word. Red where either is cut with nothing said, or kept as the reduced part tells it.
    /// </summary>
    [Fact]
    public async Task ALongInput_IsReadBackWhole_FromTheRecordAndFromTheConversationAHandoffCovers()
    {
        Directory.CreateDirectory(_temp.Combine("step"));
        var input = $$"""{"path":"a.txt","content":"{{new string('w', 3000)}} the end of it"}""";
        AgentEvent[] first =
        [
            new RunStarted(1),
            new MessageSent("do the work", AgentMessageKind.FirstPrompt),
            new TurnStarted(1),
            new AssistantMessage("it is written", [new AgentToolCall("c-1", "create_file")]) { Thinking = "why it is written so" },
            new ToolCallFinished("c-1", true, TimeSpan.Zero, input, "what it answered"),
            new TurnStarted(2),
            new AssistantMessage("and read", []),
            new MessageSent(AgentHandoffSignal.FullPrompt, AgentMessageKind.HandoffQuestion),
            new TurnStarted(3),
            new AssistantMessage("left", []),
            new HandoffAnswered(true, null, "left"),
        ];

        var record = AgentCompaction.Reduce(first, new AgentCompactionBounds(), Reads, Kept, last: 1).Record;
        Assert.DoesNotContain("the end of it", record, StringComparison.Ordinal);
        Assert.Contains($"[the input of {input.Length.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)} characters, given whole by read_result with id '{StoredStream.MessageId(input)}'] (ok)", record, StringComparison.Ordinal);
        Assert.Contains(input, (await Kept.ReadAsync(StoredStream.MessageId(input), 1, Token))!.Text, StringComparison.Ordinal);

        AgentEvent[] later = [.. first, new RunStarted(1), new TurnStarted(1), new AssistantMessage("on", [])];
        record = AgentCompaction.Reduce(later, new AgentCompactionBounds(), Reads, Kept, last: 1).Record;
        var id = System.Text.RegularExpressions.Regex.Match(record, $"with id '({StoredStream.MessagePrefix}[0-9a-f]+)'").Groups[1].Value;
        var covered = (await Kept.ReadAsync(id, 1, Token))!.Text;
        Assert.All(new[] { "why it is written so", "it is written", input, "what it answered", "and read" }, said => Assert.Contains(said, covered, StringComparison.Ordinal));
    }

    /// <summary>A list of changed files past the reduced part's bound is given by reference, whole by its id.</summary>
    [Fact]
    public async Task AListOfChangedFilesPastTheBound_IsGivenByReference_WholeByItsId()
    {
        Directory.CreateDirectory(_temp.Combine("step"));
        var changed = Enumerable.Range(0, 20).Select(at => $"src/file-{at}.cs").ToList();
        var whole = string.Join(Environment.NewLine, changed);

        var record = AgentCompaction.Reduce(Stream(), new AgentCompactionBounds(ReducedChars: 100), Reads, Kept, last: 1, changed).Record;

        Assert.DoesNotContain("src/file-3.cs", record, StringComparison.Ordinal);
        Assert.Contains($"with id '{StoredStream.MessageId(whole)}'", record, StringComparison.Ordinal);
        Assert.Contains("src/file-19.cs", (await Kept.ReadAsync(StoredStream.MessageId(whole), 1, Token))!.Text, StringComparison.Ordinal);
    }

    /// <summary>A turn that kept where the work stands, as Claude Code names the call, and what it was answered.</summary>
    private static AgentEvent[] Keeping(string id, int turn, string input, bool ok = true) =>
    [
        new TurnStarted(turn),
        new AssistantMessage(string.Empty, [new AgentToolCall(id, "mcp__dssharness__keep_standing")]),
        new ToolCallFinished(id, ok, TimeSpan.Zero, input, ok ? "kept" : "'done' is blank"),
    ];

    /// <summary>Lines joined as the records join theirs.</summary>
    private static string Lines(params string[] lines) => string.Join(Environment.NewLine, lines);

    /// <summary>The same stream always gives the same record: a rule of the reduction, pinned.</summary>
    [Fact]
    public void TheSameStream_AlwaysGivesTheSameRecord()
    {
        var stream = Stream();
        var bounds = new AgentCompactionBounds();

        Assert.Equal(AgentCompaction.Reduce(stream, bounds, Reads, Kept).Record, AgentCompaction.Reduce(stream, bounds, Reads, Kept).Record);
    }

    /// <summary>An attempt that wrote nothing says so: compacted at iteration naught, none kept word for word.</summary>
    [Fact]
    public void AnAttemptThatWroteNothing_SaysSo()
    {
        var empty = AgentCompaction.Reduce([new RunStarted(1)], new AgentCompactionBounds(), Reads, Kept);
        var record = Lines(
            "This conversation was compacted by the engine at iteration 0. Everything up to iteration 0 is reduced to what you wrote and what you called; the last 0 iterations are word for word.",
            string.Empty,
            "The run context and the task, as they were sent:",
            string.Empty,
            string.Empty,
            string.Empty,
            "The last iterations, word for word:",
            string.Empty,
            "The last iterations: the attempt wrote none.",
            string.Empty,
            "The task again:",
            string.Empty,
            string.Empty);

        Assert.Equal(new AgentCompacted(record, KeptWordForWord: 0, Reduced: 0, SizeBefore: 0, SizeAfter: record.Length), empty);
    }

    /// <summary>
    /// An attempt compacted a second time is reduced whole again - its first prompt the task as it was first sent, the
    /// earlier record never copied in, for the events it stood for are the attempt's own - and its iterations numbered
    /// across its runs: each record is the task and the work once, never a record of a record.
    /// </summary>
    [Fact]
    public void AnAttemptCompactedAgain_IsReducedWhole_NeverCopyingTheRecordBefore()
    {
        var first = AgentCompaction.Reduce(Stream(), new AgentCompactionBounds(), Reads, Kept, last: 1);
        AgentEvent[] again =
        [
            .. Stream(),
            new RunStarted(1),
            new MessageSent(first.Record, AgentMessageKind.FirstPrompt),
            new TurnStarted(1),
            new AssistantMessage("the fifth message", []),
            new TurnStarted(2),
            new AssistantMessage("the sixth message", []),
        ];

        var second = AgentCompaction.Reduce(AgentAttempt.Of(again, 1), new AgentCompactionBounds(), Reads, Kept, last: 1);

        // The head once, the task twice - where it was sent and again at the end - and the earlier record nowhere: the
        // iterations of both runs reduced in order, the engine's message in its place, the last word for word.
        Assert.Equal(
            Lines(
                "This conversation was compacted by the engine at iteration 6. Everything up to iteration 5 is reduced to what you wrote and what you called; the last 1 iterations are word for word.",
                string.Empty,
                "The run context and the task, as they were sent:",
                string.Empty,
                "do the work",
                string.Empty,
                "Reduced, everything up to the last iterations:",
                string.Empty,
                "iteration 1: the first message",
                """  call c-1 (view_file): {"path":"a.txt"} (ok) [path: a.txt]""",
                "iteration 2: the second message",
                """  call c-2 (create_file): {"path":"made.txt","content":"x"} (the error's first line) [path: made.txt]""",
                AgentContinuation.EngineSaid,
                "what the engine said",
                "iteration 3: the third message",
                "iteration 4: the fourth message",
                "iteration 5: the fifth message",
                string.Empty,
                "The last iterations, word for word:",
                string.Empty,
                "iteration 6 of 6:",
                "the sixth message",
                string.Empty,
                "The task again:",
                string.Empty,
                "do the work"),
            second.Record);
        Assert.Equal((1, 5, (long)second.Record.Length), (second.KeptWordForWord, second.Reduced, second.SizeAfter));
    }

    /// <summary>
    /// An attempt whose agent asked, was answered and then filled its context is compacted from its task: the attempt is
    /// both launches, each first message as Claude Code is sent it - the run context, and on the later launch the
    /// continuation record before the person's answer as its task - the answer one of the engine's messages in its
    /// place, never the first message the record holds and never the continuation record the later launch carried.
    /// </summary>
    [Fact]
    public void AnAttemptAnsweredThenFull_IsCompactedFromItsTask_TheAnswerInItsPlace()
    {
        var launch = AgentRuns.Of(_temp.Combine("step"), _temp.Combine("work")) with { RunContext = "run facts", UserPrompt = "do the work" };
        var first = AgentPromptParts.FirstMessage(launch, newConversation: true);
        var stream = new AgentEvent[]
        {
            new RunStarted(1),
            new MessageSent("the earlier attempt's task", AgentMessageKind.FirstPrompt),
            new RunStarted(2),
            new MessageSent(first, AgentMessageKind.FirstPrompt),
            new TurnStarted(1),
            new AssistantMessage("which file?", []),
            new RunFinished(AgentRunStatus.Asked),
            new RunStarted(2),
            new MessageSent(AgentPromptParts.FirstMessage(launch with { Continuation = AgentContinuationText.Of("the record of the launch before"), UserPrompt = "the parser" }, newConversation: true), AgentMessageKind.FirstPrompt),
            new TurnStarted(1),
            new AssistantMessage("working on the parser", []),
            new TurnStarted(2),
            new AssistantMessage("still working", []),
        };

        var compacted = AgentCompaction.Reduce(AgentAttempt.Of(stream, 2), new AgentCompactionBounds(), Reads, Kept, last: 1);

        Assert.Equal(
            Lines(
                "This conversation was compacted by the engine at iteration 3. Everything up to iteration 2 is reduced to what you wrote and what you called; the last 1 iterations are word for word.",
                string.Empty,
                "The run context and the task, as they were sent:",
                string.Empty,
                first,
                string.Empty,
                "Reduced, everything up to the last iterations:",
                string.Empty,
                "iteration 1: which file?",
                AgentContinuation.EngineSaid,
                "the parser",
                "iteration 2: working on the parser",
                string.Empty,
                "The last iterations, word for word:",
                string.Empty,
                "iteration 3 of 3:",
                "still working",
                string.Empty,
                "The task again:",
                string.Empty,
                first),
            compacted.Record);
    }

    /// <summary>
    /// A launch begun again inside one run - a retry, a move to another client - counts its turns from one again: the
    /// attempt's iterations are numbered on across it, never back, and the task it was sent again is no message of the
    /// engine's.
    /// </summary>
    [Fact]
    public void ALaunchBegunAgainInsideItsRun_NumbersItsIterationsOn()
    {
        var stream = new AgentEvent[]
        {
            new RunStarted(1),
            new MessageSent("do the work", AgentMessageKind.FirstPrompt),
            new TurnStarted(1),
            new AssistantMessage("one", []),
            new TurnStarted(2),
            new AssistantMessage("two", []),
            new MessageSent("do the work", AgentMessageKind.FirstPrompt),
            new TurnStarted(1),
            new AssistantMessage("three", []),
            new TurnStarted(2),
            new AssistantMessage("four", []),
        };

        var compacted = AgentCompaction.Reduce(stream, new AgentCompactionBounds(), Reads, Kept, last: 1);

        Assert.Equal(
            Lines(
                "This conversation was compacted by the engine at iteration 4. Everything up to iteration 3 is reduced to what you wrote and what you called; the last 1 iterations are word for word.",
                string.Empty,
                "The run context and the task, as they were sent:",
                string.Empty,
                "do the work",
                string.Empty,
                "Reduced, everything up to the last iterations:",
                string.Empty,
                "iteration 1: one",
                "iteration 2: two",
                "iteration 3: three",
                string.Empty,
                "The last iterations, word for word:",
                string.Empty,
                "iteration 4 of 4:",
                "four",
                string.Empty,
                "The task again:",
                string.Empty,
                "do the work"),
            compacted.Record);
    }

    /// <summary>
    /// What the engine sent among the last iterations is kept word for word in its place, as the continuation record's
    /// rule keeps it: a plan update told after the first kept message is never lost.
    /// </summary>
    [Fact]
    public void TheEnginesMessagesAmongTheLastIterations_AreKeptWordForWord()
    {
        AgentEvent[] stream =
        [
            .. Stream(),
            new MessageSent("the plan changed again", AgentMessageKind.PlanUpdate),
            new TurnStarted(5),
            new AssistantMessage("the fifth message", []),
        ];

        var compacted = AgentCompaction.Reduce(stream, new AgentCompactionBounds(), Reads, Kept, last: 2);

        Assert.Equal(
            Lines(
                "This conversation was compacted by the engine at iteration 5. Everything up to iteration 3 is reduced to what you wrote and what you called; the last 2 iterations are word for word.",
                string.Empty,
                "The run context and the task, as they were sent:",
                string.Empty,
                "do the work",
                string.Empty,
                "Reduced, everything up to the last iterations:",
                string.Empty,
                "iteration 1: the first message",
                """  call c-1 (view_file): {"path":"a.txt"} (ok) [path: a.txt]""",
                "iteration 2: the second message",
                """  call c-2 (create_file): {"path":"made.txt","content":"x"} (the error's first line) [path: made.txt]""",
                AgentContinuation.EngineSaid,
                "what the engine said",
                "iteration 3: the third message",
                string.Empty,
                "The last iterations, word for word:",
                string.Empty,
                "iteration 4 of 5:",
                "the fourth message",
                string.Empty,
                AgentContinuation.EngineSaid,
                "the plan changed again",
                string.Empty,
                "iteration 5 of 5:",
                "the fifth message",
                string.Empty,
                "The task again:",
                string.Empty,
                "do the work"),
            compacted.Record);
    }

    /// <summary>
    /// A call whose input names a path that is no string is reduced without one, never ending the compaction: the input
    /// is the model's, and read as the engine's account reads it; a move names both its ends.
    /// </summary>
    [Fact]
    public void ACallsPaths_AreReadAsTheAccountReadsThem()
    {
        var stream = new AgentEvent[]
        {
            new RunStarted(1),
            new MessageSent("do the work", AgentMessageKind.FirstPrompt),
            new TurnStarted(1),
            new AssistantMessage("one", [new AgentToolCall("c-1", AgentTools.ViewFile), new AgentToolCall("c-2", AgentTools.MovePath)]),
            new ToolCallFinished("c-1", Ok: true, TimeSpan.Zero, """{"path":1}""", "ok"),
            new ToolCallFinished("c-2", Ok: true, TimeSpan.Zero, """{"from":"a.txt","to":"b.txt"}""", "ok"),
            new TurnStarted(2),
            new AssistantMessage("two", []),
        };

        var compacted = AgentCompaction.Reduce(stream, new AgentCompactionBounds(), Reads, Kept, last: 1);

        Assert.Equal(
            Lines(
                "This conversation was compacted by the engine at iteration 2. Everything up to iteration 1 is reduced to what you wrote and what you called; the last 1 iterations are word for word.",
                string.Empty,
                "The run context and the task, as they were sent:",
                string.Empty,
                "do the work",
                string.Empty,
                "Reduced, everything up to the last iterations:",
                string.Empty,
                "iteration 1: one",
                """  call c-1 (view_file): {"path":1} (ok)""",
                """  call c-2 (move_path): {"from":"a.txt","to":"b.txt"} (ok) [paths: a.txt, b.txt]""",
                string.Empty,
                "The last iterations, word for word:",
                string.Empty,
                "iteration 2 of 2:",
                "two",
                string.Empty,
                "The task again:",
                string.Empty,
                "do the work"),
            compacted.Record);
    }

    /// <summary>A call's input is cut at its bound of characters in a reduced line.</summary>
    [Fact]
    public void ACallSInput_IsCutAtItsBound()
    {
        var longInput = new string('x', 500);
        var stream = new AgentEvent[]
        {
            new RunStarted(1),
            new MessageSent("do the work", AgentMessageKind.FirstPrompt),
            new TurnStarted(1),
            new AssistantMessage("one", [new AgentToolCall("c-1", AgentTools.SearchFiles)]),
            new ToolCallFinished("c-1", Ok: true, TimeSpan.Zero, longInput, "ok"),
            new TurnStarted(2),
            new AssistantMessage("two", []),
        };

        var compacted = AgentCompaction.Reduce(stream, new AgentCompactionBounds(), Reads, Kept, last: 1);

        Assert.Contains(new string('x', 400), compacted.Record, StringComparison.Ordinal);
        Assert.DoesNotContain(new string('x', 401), compacted.Record, StringComparison.Ordinal);
    }

    /// <summary>
    /// A message older than the last iterations and longer than the whole reduced part - an agent's 250,000-character
    /// analysis, past the 200,000 the part holds - is given by reference, never cut: the record names it by the id
    /// read_result reads it by, and read_result gives it whole from what the compaction kept of it, a page at a time; a
    /// message after it that fits stays whole in its place.
    /// </summary>
    [Fact]
    public async Task AnOldMessageLongerThanTheReducedPart_IsGivenByReference()
    {
        var analysis = string.Concat(Enumerable.Range(0, 250_000 / 10).Select(at => at.ToString("D9", System.Globalization.CultureInfo.InvariantCulture) + " "));
        var stream = new AgentEvent[]
        {
            new RunStarted(1),
            new MessageSent("do the work", AgentMessageKind.FirstPrompt),
            new TurnStarted(1),
            new AssistantMessage(analysis, []),
            new TurnStarted(2),
            new AssistantMessage("the second, whole", []),
            new TurnStarted(3),
            new AssistantMessage("last", []),
        };

        var compacted = AgentCompaction.Reduce(stream, new AgentCompactionBounds(), Reads, Kept, last: 1);
        var id = StoredStream.MessageId(analysis);

        Assert.DoesNotContain(analysis[..2_000], compacted.Record, StringComparison.Ordinal);
        Assert.Contains($"iteration 1: [a message of 250,000 characters, given whole by read_result with id '{id}']", compacted.Record, StringComparison.Ordinal);
        Assert.Contains("iteration 2: the second, whole", compacted.Record, StringComparison.Ordinal);
        Assert.Contains("1 of the oldest messages are given by reference, each whole: read_result with the id it names gives it a page at a time.", compacted.Record, StringComparison.Ordinal);

        // read_result gives it whole, from what the compaction kept of it among the step's results, the pieces of its one line
        // read one after another.
        var results = Kept;
        var first = await results.ReadAsync(id, 1, Token);
        var pages = first!.Pages;
        var given = new System.Text.StringBuilder();

        for (var page = 1; page <= pages; page++)
        {
            var body = (await results.ReadAsync(id, page, Token))!.Text.Split('\n')[1];
            given.Append(body.StartsWith('…') ? body[1..] : body);

            if (given[^1] == '…')
            {
                given.Length--;
            }
        }

        Assert.True(pages > 1);
        Assert.Equal(analysis, given.ToString());
        Assert.Null(await results.ReadAsync(StoredStream.MessageId("never written"), 1, Token));
    }

    /// <summary>
    /// What a compaction keeps among its conversation's results is what its reduced part gives by reference, no more and no
    /// less, decided by the one walk that writes the part: the engine's messages and the calls among the oldest messages, and
    /// messages the part still holds whole after them, kept nothing of; each message given by reference kept, its file
    /// holding it whole. Red where the messages kept are chosen apart from those the part references (AgentCompaction.Reduced).
    /// </summary>
    [Fact]
    public async Task WhatACompactionKeeps_IsExactlyWhatItsReducedPartGivesByReference_ByOneWalk()
    {
        var step = _temp.Combine("one-walk");
        var stream = new List<AgentEvent> { new RunStarted(1), new MessageSent("do the work", AgentMessageKind.FirstPrompt) };

        for (var turn = 1; turn <= 8; turn++)
        {
            stream.Add(new TurnStarted(turn));
            stream.Add(new AssistantMessage($"message {turn} " + new string('m', 400), [new AgentToolCall($"c-{turn}", AgentTools.ViewFile)]));
            stream.Add(new ToolCallFinished($"c-{turn}", Ok: true, TimeSpan.Zero, """{"path":"a.txt"}""", "the file", null));
            stream.Add(new MessageSent($"the plan changed at {turn}", AgentMessageKind.PlanUpdate));
        }

        stream.Add(new TurnStarted(9));
        stream.Add(new AssistantMessage("last", []));

        // A bound the oldest three messages' references bring the part under, and no fewer: each reference saves what its
        // message's text takes past the reference's own line.
        var line = Environment.NewLine;
        var whole = AgentCompaction.Reduce(stream, new AgentCompactionBounds(), Reads, KeptResults.Of(new PhysicalFileSystem(FilePermissionsFactory.Create()), _temp.Combine("unbounded")), last: 1);
        var part = whole.Record.Split($"Reduced, everything up to the last iterations:{line}{line}")[1].Split($"{line}{line}The last iterations, word for word:")[0].Length + line.Length;
        var text = "message 1 " + new string('m', 400);
        var saved = text.Length - string.Create(System.Globalization.CultureInfo.InvariantCulture, $"[a message of {text.Length:N0} characters, given whole by read_result with id '{StoredStream.MessageId(text)}']").Length;
        var compacted = AgentCompaction.Reduce(stream, new AgentCompactionBounds(ReducedChars: part - (2 * saved) - 1), Reads, KeptResults.Of(new PhysicalFileSystem(FilePermissionsFactory.Create()), step), last: 1);
        var ids = compacted.Record.Split("given whole by read_result with id '").Skip(1).Select(after => after[..after.IndexOf('\'', StringComparison.Ordinal)]).ToList();
        var results = Path.Combine(step, AgentCallRecords.ToolResultsDirectoryName);

        Assert.Equal([1, 2, 3], ids.Select(id => Enumerable.Range(1, 8).Single(turn => StoredStream.MessageId($"message {turn} " + new string('m', 400)) == id)));
        Assert.Contains("iteration 4: message 4 ", compacted.Record, StringComparison.Ordinal);
        Assert.Equal(
            ids.Select(id => Path.GetFileName(AgentCallRecords.ResultFile(step, id))).Order(StringComparer.Ordinal),
            Directory.GetFiles(results).Select(file => Path.GetFileName(file)).Order(StringComparer.Ordinal));
        Assert.Equal("message 2 " + new string('m', 400), (await KeptResults.Of(new PhysicalFileSystem(FilePermissionsFactory.Create()), step).ReadAsync(ids[1], 1, Token))!.Text);
    }

    /// <summary>
    /// An attempt of many messages over the reduced part's bound gives its oldest by reference until the part fits, in work
    /// linear in its messages: how many it takes is found in one pass from what each reference changes, and the part written
    /// once more at most - never written again whole for each message it gives by reference. Red where the part is written
    /// again for each (AgentCompaction.Reduce).
    /// </summary>
    [Fact]
    public void AnAttemptOfManyMessagesOverItsBound_GivesItsOldestByReference_LinearInItsMessages()
    {
        AgentCompacted? compacted = null;

        LinearWork.Holds(
            messages =>
            {
                var stream = new List<AgentEvent> { new RunStarted(1), new MessageSent("do the work", AgentMessageKind.FirstPrompt) };

                for (var turn = 1; turn <= messages; turn++)
                {
                    stream.Add(new TurnStarted(turn));
                    stream.Add(new AssistantMessage(new string('m', 200), []));
                }

                return () => compacted = AgentCompaction.Reduce(stream, new AgentCompactionBounds(ReducedChars: 1), Reads, Kept, last: 1);
            },
            size: 20,
            what: "an attempt's compaction over its bound");

        // A bound of one character holds no line: every message but the last, kept word for word, is given by reference.
        Assert.Equal((1, 59), (compacted!.KeptWordForWord, compacted.Reduced));
        Assert.Contains("59 of the oldest messages are given by reference, each whole: read_result with the id it names gives it a page at a time.", compacted.Record, StringComparison.Ordinal);
        Assert.Contains($"iteration 59: [a message of 200 characters, given whole by read_result with id '{StoredStream.MessageId(new string('m', 200))}']", compacted.Record, StringComparison.Ordinal);
    }

    /// <summary>
    /// Every step is given a compaction's oldest messages by reference past the reduced part's bound - a step not given read
    /// as one given it - never every message whole, which grows past its model's window with the attempt and which no answer
    /// compact could bring under; every step is offered read_result, and reads each message back by its id, a page at a
    /// time, from what the compaction kept among its own conversation's results, an id of another conversation's finding
    /// nothing kept. Red where a
    /// step not given read is given every message whole (AgentCompaction.Reduce).
    /// </summary>
    [Fact]
    public async Task EveryStep_IsGivenTheOldestMessagesOfACompactionByReference_AndReadsEachBackByItsId()
    {
        var stream = new AgentEvent[]
        {
            new RunStarted(1),
            new MessageSent("do the work", AgentMessageKind.FirstPrompt),
            new TurnStarted(1),
            new AssistantMessage("the first message", []),
            new TurnStarted(2),
            new AssistantMessage("the second message", []),
            new TurnStarted(3),
            new AssistantMessage("last", []),
        };
        var bounds = new AgentCompactionBounds(ReducedChars: 1);
        var reference = "given whole by read_result with id '";
        IReadOnlyList<AgentCapability>[] grounds = [[], [AgentCapability.Write], [AgentCapability.Run], [AgentCapability.Web], [AgentCapability.Write, AgentCapability.Run, AgentCapability.Web], AgentPolicyGround.EveryCapability];

        foreach (var given in grounds)
        {
            var ground = PolicyGrounds.Of(_temp.Path, [_temp.Path], [_temp.Path], [], [], [], capabilities: given);
            var record = AgentCompaction.Reduce(stream, bounds, ground, Kept, last: 1).Record;
            var ids = record.Split(reference).Skip(1).Select(after => after[..after.IndexOf('\'', StringComparison.Ordinal)]).ToList();

            Assert.Equal([StoredStream.MessageId("the first message"), StoredStream.MessageId("the second message")], ids);
            Assert.Contains("2 of the oldest messages are given by reference, each whole: read_result with the id it names gives it a page at a time.", record, StringComparison.Ordinal);
            Assert.Contains(AgentTools.ReadResult, AgentTools.Offered(ground, new AgentToolOffer()).Select(tool => tool.Name));
        }

        // Each read back by its id from what the compaction kept among the step's own results; a message of another
        // conversation's is kept nowhere here.
        var results = Kept;

        Assert.Equal("the first message", (await results.ReadAsync(StoredStream.MessageId("the first message"), 1, Token))!.Text);
        Assert.Equal("the second message", (await results.ReadAsync(StoredStream.MessageId("the second message"), 1, Token))!.Text);
        Assert.Null(await results.ReadAsync(StoredStream.MessageId("a message of another conversation"), 1, Token));
    }

    /// <summary>
    /// A compaction keeps each message it gives by reference whole among the results of the conversation it begins, once,
    /// so read_result reads every one back by its id from its own file - k references read back with no read of the stored
    /// stream at all, the stream read once by whoever made the compaction of it - and an id no compaction kept, well formed
    /// as a message's, is none kept, found so with the stream read once in the conversation's life, for the messages an
    /// earlier release's compaction may have named and kept none of, and nothing read at any ask after it: never a pass over
    /// the stream for each id asked, which grows with the stream for every reference and every miss. Red where read_result
    /// reads a message out of the stream (KeptResults.KeepMessage, AgentCompaction.Reduce, KeptResults.ReadAsync).
    /// </summary>
    [Fact]
    public async Task ACompactionsReferences_AreReadBackFromWhatItKept_NeverByReadingTheStreamAgain()
    {
        var step = Directory.CreateDirectory(_temp.Combine("counted")).FullName;
        var stream = new List<AgentEvent> { new RunStarted(1), new MessageSent("do the work", AgentMessageKind.FirstPrompt) };

        for (var turn = 1; turn <= 20; turn++)
        {
            stream.Add(new TurnStarted(turn));
            stream.Add(new AssistantMessage($"message {turn} " + new string('m', 200), []));
        }

        using (var writer = File.CreateText(Path.Combine(step, StoredStream.FileName)))
        {
            foreach (var @event in stream)
            {
                writer.WriteLine(JsonSerializer.SerializeToNode(@event, typeof(AgentEvent), JsonStateFile.LineOptions)!.ToJsonString(JsonStateFile.LineOptions));
            }
        }

        var disk = new StreamOpens(new PhysicalFileSystem(FilePermissionsFactory.Create()), Path.Combine(step, StoredStream.FileName));

        // The stream read once, as the runner reads it before it compacts.
        var compacted = AgentCompaction.Reduce(StoredStream.Read(disk, step), new AgentCompactionBounds(ReducedChars: 1), Reads, KeptResults.Of(disk, step), last: 1);
        var ids = compacted.Record.Split("given whole by read_result with id '").Skip(1).Select(after => after[..after.IndexOf('\'', StringComparison.Ordinal)]).ToList();

        Assert.Equal(1, disk.Opens);
        Assert.Equal(19, ids.Count);

        var results = KeptResults.Of(disk, step);

        for (var at = 0; at < ids.Count; at++)
        {
            Assert.Equal($"message {at + 1} " + new string('m', 200), (await results.ReadAsync(ids[at], 1, Token))!.Text);
        }

        Assert.Equal(1, disk.Opens);

        // A miss reads the stream once, for what an earlier release's compaction may have named and kept none of; never again.
        Assert.Null(await results.ReadAsync(StoredStream.MessageId("a message no compaction kept"), 1, Token));
        Assert.Equal(2, disk.Opens);
        Assert.Null(await results.ReadAsync(StoredStream.MessageId("another message no compaction kept"), 1, Token));
        Assert.Equal(2, disk.Opens);
    }

    /// <summary>
    /// A conversation an earlier release's compaction began - its record naming the oldest messages by reference and
    /// keeping none of them, as 0.7.2 read each out of the stored stream at its first ask - and still going on under this
    /// build reads every one back by its id: the stream read once, at the first ask of a message not kept, every message of
    /// the agent's it holds kept then, so each reference asked again, an id no message has, and a later process's ask read
    /// their files alone or nothing - never a pass over the stream for each reference, which grows with the stream for every
    /// one, nor a reference that release made lost - and an id not spelt as a message's never reads it. Red where a message
    /// not kept is never read from the stream (KeptResults.ReadAsync), where the stream is read again for each ask of one,
    /// where it keeps the message asked alone, or where any id not kept reads it (KeptResults.KeptFromTheStream).
    /// </summary>
    [Fact]
    public async Task AnEarlierReleasesCompaction_ThatKeptNone_IsReadFromTheStreamOnce_AndKeptThen()
    {
        var step = Directory.CreateDirectory(_temp.Combine("earlier")).FullName;
        var stream = new List<AgentEvent> { new RunStarted(1), new MessageSent("do the work", AgentMessageKind.FirstPrompt) };

        for (var turn = 1; turn <= 20; turn++)
        {
            stream.Add(new TurnStarted(turn));
            stream.Add(new AssistantMessage($"message {turn} " + new string('m', 200), []));
        }

        using (var writer = File.CreateText(Path.Combine(step, StoredStream.FileName)))
        {
            foreach (var @event in stream)
            {
                writer.WriteLine(JsonSerializer.SerializeToNode(@event, typeof(AgentEvent), JsonStateFile.LineOptions)!.ToJsonString(JsonStateFile.LineOptions));
            }
        }

        // The references 0.7.2's compaction named - the oldest messages, by the digest of each text as that release spelt
        // it - with nothing kept for any of them.
        var ids = Enumerable.Range(1, 19)
            .Select(turn => "message-" + Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes($"message {turn} " + new string('m', 200)))))
            .ToList();

        Assert.False(Directory.Exists(Path.Combine(step, AgentCallRecords.ToolResultsDirectoryName)));

        var disk = new StreamOpens(new PhysicalFileSystem(FilePermissionsFactory.Create()), Path.Combine(step, StoredStream.FileName));
        var results = KeptResults.Of(disk, step);

        // An id not spelt as a message's - a call's no result is kept for - never reads the stream.
        Assert.Null(await results.ReadAsync("toolu_kept_nowhere", 1, Token));
        Assert.Equal(0, disk.Opens);

        // Each read twice: the stream read at the first ask alone.
        for (var round = 1; round <= 2; round++)
        {
            for (var at = 0; at < ids.Count; at++)
            {
                Assert.Equal($"message {at + 1} " + new string('m', 200), (await results.ReadAsync(ids[at], 1, Token))!.Text);
            }
        }

        Assert.Equal(1, disk.Opens);

        // A later process's results of the same conversation: what was kept stands, and a miss reads nothing.
        var later = KeptResults.Of(disk, step);

        Assert.Equal("message 1 " + new string('m', 200), (await later.ReadAsync(ids[0], 1, Token))!.Text);
        Assert.Null(await later.ReadAsync(StoredStream.MessageId("a message no release kept"), 1, Token));
        Assert.Equal(1, disk.Opens);
        Assert.True(File.Exists(Path.Combine(step, AgentCallRecords.ToolResultsDirectoryName, KeptResults.StreamKeptFileName)));
    }

    /// <summary>The bounds read from the configuration, each at its default where it says none, and one that is not a positive number refuses the file.</summary>
    [Fact]
    public void TheBounds_ReadFromTheConfiguration_EachAtItsDefault()
    {
        Assert.Equal(new AgentCompactionBounds(), AgentCompactionBounds.Of(null));
        Assert.Equal(new AgentCompactionBounds(9, 100), AgentCompactionBounds.Of(new AgentCompactionConfig { ReducedChars = 9, CallInputChars = 100 }));
        Assert.Equal(new AgentCompactionBounds(200_000, 77), AgentCompactionBounds.Of(new AgentCompactionConfig { CallInputChars = 77 }));
        Assert.Equal(
            "'agentContext.compaction.reducedChars' is 0, and a bound of the compaction is a positive number",
            Assert.Single(new AgentCompactionConfig { ReducedChars = 0 }.Problems()));
    }

    /// <summary>A run given a compaction record begins a new conversation whose first message is the record, whole, on every client - and the runner keeps it as the step's user.md.</summary>
    [Fact]
    public async Task ACompactedRun_BeginsANewConversation_WithTheRecordAsItsFirstMessage()
    {
        var events = new RecordedEvents();
        var chat = new FakeChat().Answer(FakeChat.Said("done"));
        var step = Path.Combine(_temp.Path, "step");
        var run = AgentRuns.Of(step, _temp.Combine("work")) with
        {
            Model = FakeChat.Model,
            Handoff = new AgentHandoffSignal(TimeSpan.FromSeconds(30)),
            SessionsDirectory = Path.Combine(_temp.Path, "sessions"),
            Credential = new AgentCredential(AgentAuth.ApiKey, [new AgentKey("WORK_KEY", "sk-1")]),
            Entries = new AgentEntries(
                new AgentProviderConfig { Name = "anthropic", Type = "anthropic", Api = "https://api.anthropic.com", Currency = "USD" },
                new AgentModelConfig { Code = FakeChat.Model, MaxOutputTokens = 64000 },
                null),
            Ground = PolicyGrounds.Of(_temp.Combine("work"), [], [], [], [], []),
            UserPrompt = "do the work",
            RunContext = "run facts",
            Compaction = "the compaction record",
        };
        var compaction = new AgentCompacted("the compaction record", KeptWordForWord: 2, Reduced: 3, SizeBefore: 400, SizeAfter: 21) { Left = "the-old-session" };

        var fetch = new HarnessFetch(new RunningToolDouble("1.2.3"), WebNamesDouble.AllPublic, new WebEndpoint(_ => WebEndpoint.Page("page", "text/plain")));
        var loop = new ToolLoop(
            _harness.FileSystem,
            new AgentToolHost(_harness.FileSystem, _harness.Platform, _harness.GitClient, new PhaseRunner(_harness.ProcessRunner, _harness.FileSystem, _harness.Output), _harness.ChildSessions, fetch, new RunningToolDouble("1.2.3"), TimeProvider.System),
            AgentConversationHandling.Handed,
            TimeProvider.System,
            (_, _) => Task.CompletedTask,
            () => 0);

        var result = await loop.RunAsync(run, events, chat, new ToolLoopTerms("claude-api", run.Entries!.Provider, run.Entries!.Model), Token);

        Assert.Equal(AgentRunStatus.Completed, result.Status);
        Assert.Equal("the compaction record", FakeChat.ContentOf(chat.Requests[0].Messages[0]));
        Assert.Single(chat.Requests);

        // The runner keeps the message as sent, masked, as the step's user.md, says the compaction the run begins from -
        // the conversation it leaves, the one it begins, what the record kept and reduced - and counts it.
        var client = new Scripted();
        var seen = new RecordedEvents();
        var ran = await new AgentRunner([client], _harness.FileSystem, Elevation.User, TimeProvider.System).RunAsync(
            new AgentStepRequest(
                "r1", "a7", "s1", 1, null, null, null, null, null, null, null, "be terse", "do the work", null,
                new AgentWorkspace(null, _temp.Combine("work"), _temp.Path, [], _temp.Combine("work"), _temp.Path),
                null, null, new AgentLimits(10, null, null, null), null)
            {
                Compaction = compaction,
                SessionId = "the-new-session",
            },
            seen,
            Token);

        var userMd = Path.Combine(DssHarness.Core.Orchestration.OrchestratorLayout.Of(new DssHarness.Core.Repository.HarnessLayout(_temp.Path, _temp.Path), "r1").AgentStepDirectory("a7", "s1"), "user.md");

        Assert.True(File.Exists(userMd));
        Assert.Equal("the compaction record", File.ReadAllText(userMd));
        Assert.Equal(1, ran.Compactions);

        var said = Assert.Single(seen.All.OfType<Compacted>());

        Assert.Equal(
            (AgentCompaction.AnsweredCompact, "the-old-session", "the-new-session", 2, 3, 400L, 21L),
            (said.Why, said.Left, said.Began, said.KeptWordForWord, said.Reduced, said.SizeBefore, said.SizeAfter));
    }

    /// <summary>
    /// A compacted run that is never started - its client not registered, its model without the price its budget needs,
    /// its client refusing it, or its provider not serving the model before any answer, once the launch's session began -
    /// began no conversation: it says no compaction and counts none, so the attempt after it counts its own once.
    /// </summary>
    [Theory]
    [InlineData("no client")]
    [InlineData("no price")]
    [InlineData("the client refuses it")]
    [InlineData("the provider does not serve it")]
    public async Task ACompactedRunNeverStarted_SaysAndCountsNoCompaction(string why)
    {
        var seen = new RecordedEvents();
        var client = new Launching(async (run, events) =>
        {
            if (why == "the provider does not serve it")
            {
                await events.EmitAsync(Session("the-new-session"));
            }

            return AgentEndings.NotStarted("launching", AgentNotStartedBecause.ConfigurationWrong, "the plan does not serve the model", run.Model, run.Mask);
        });

        var ran = await new AgentRunner([client], _harness.FileSystem, Elevation.User, TimeProvider.System).RunAsync(
            CompactedStep(client: why == "no client" ? "nobody" : null, budget: why == "no price" ? 1m : null),
            seen,
            Token);

        Assert.Equal((AgentRunStatus.NotStarted, 0), (ran.Status, ran.Compactions));
        Assert.Empty(seen.All.OfType<Compacted>());
        Assert.Equal(why is "no client" or "no price" ? 0 : 1, client.Launches);
    }

    /// <summary>
    /// A compacted run says the compaction as its client tells the conversation began - in order with its events, naming
    /// the session the launch began - or, where it told none, as it ends any way but never started; once, and counted
    /// once, the event and the count one fact.
    /// </summary>
    [Theory]
    [InlineData("told")]
    [InlineData("ended")]
    public async Task ACompactedRun_SaysItsCompaction_AsItsLaunchBeginsTheConversation(string how)
    {
        var seen = new RecordedEvents();
        var client = new Launching(async (run, events) =>
        {
            await events.EmitAsync(Session("the-new-session"));
            await events.EmitAsync(new Notice("before"));

            if (how == "told")
            {
                await events.ConversationBegunAsync();
                await events.ConversationBegunAsync();
            }

            await events.EmitAsync(new Notice("after"));

            return new AgentRunResult(AgentRunStatus.Failed, Model: run.Model, Error: "it broke");
        });

        var ran = await new AgentRunner([client], _harness.FileSystem, Elevation.User, TimeProvider.System).RunAsync(CompactedStep(), seen, Token);
        var said = new Compacted(AgentCompaction.AnsweredCompact, "the-old-session", "the-new-session", 2, 3, 400, 21);

        Assert.Equal((AgentRunStatus.Failed, 1), (ran.Status, ran.Compactions));
        Assert.Equal(
            how == "told" ? new[] { "session", "before", said.ToString(), "after" } : new[] { "session", "before", "after", said.ToString() },
            seen.All
                .Where(one => one is SessionStarted or Notice or Compacted)
                .Select(one => one switch
                {
                    SessionStarted => "session",
                    Notice notice => notice.Text,
                    _ => (one with { Seq = 0, At = default }).ToString(),
                }));
    }

    /// <summary>A compacted step's request, on the one client registered or the one named.</summary>
    private AgentStepRequest CompactedStep(string? client = null, decimal? budget = null)
        => new(
            "r1", "a7", "s1", 1, null, null, client, null, "a-model", null, null, "be terse", "do the work", null,
            new AgentWorkspace(null, _temp.Combine("work"), _temp.Path, [], _temp.Combine("work"), _temp.Path),
            null, null, new AgentLimits(10, budget, null, null), null)
        {
            Compaction = new AgentCompacted("the compaction record", KeptWordForWord: 2, Reduced: 3, SizeBefore: 400, SizeAfter: 21) { Left = "the-old-session" },
            Entries = new AgentEntries(
                new AgentProviderConfig { Name = "anthropic", Type = "anthropic", Currency = "USD" },
                new AgentModelConfig { Code = "a-model", MaxOutputTokens = 64000 },
                null),
        };

    /// <summary>A session begun by a launch, named <paramref name="id"/>.</summary>
    private static SessionStarted Session(string id)
        => new("launching", "a-model", "digest", [], [], HandedConversation: false, SessionId: id);

    /// <summary>The stream a compacted conversation is reduced from: one attempt, a first message, two reduced iterations with calls, an engine message, and the last two.</summary>
    private static AgentEvent[] Stream()
        =>
        [
            new RunStarted(1),
            new MessageSent("do the work", AgentMessageKind.FirstPrompt),
            new TurnStarted(1),
            new ToolCallStarted("c-1", AgentTools.ViewFile, AgentToolRunner.Harness),
            new AssistantMessage("the first message", [new AgentToolCall("c-1", AgentTools.ViewFile)], Thinking: "the thinking of the first"),
            new ToolCallFinished("c-1", Ok: true, TimeSpan.Zero, """{"path":"a.txt"}""", "the whole result of the call"),
            new TurnStarted(2),
            new ToolCallStarted("c-2", AgentTools.CreateFile, AgentToolRunner.Harness),
            new AssistantMessage("the second message", [new AgentToolCall("c-2", AgentTools.CreateFile)]),
            new ToolCallFinished("c-2", Ok: false, TimeSpan.Zero, """{"path":"made.txt","content":"x"}""", "the error's first line\nthe rest of the error"),
            new MessageSent("what the engine said", AgentMessageKind.PlanUpdate),
            new TurnStarted(3),
            new AssistantMessage("the third message", []),
            new TurnStarted(4),
            new AssistantMessage("the fourth message", []),
        ];

    /// <summary>A client that answers at once, remembering the run it was given.</summary>
    private sealed class Scripted : IAgentClient
    {
        public string Name => "scripted";

        public AgentClientCapabilities Capabilities { get; } = new(
            Streaming: true, Thinking: false, WritableWhileWorking: false, AgentConversationHandling.Handed, SchemaEnforcedOutput: false,
            AgentToolsOwner.Harness, AgentToolsOwner.Harness, ReportsCost: false, ["low"], ProviderType: "none", ToldModelBy: "the test");

        public Task<AgentRunResult> RunAsync(AgentRun run, IAgentEventSink events, CancellationToken cancellationToken)
            => Task.FromResult(new AgentRunResult(AgentRunStatus.Completed, FinalText: "done", Model: run.Model));
    }

    /// <summary>A client whose launch does what its script says with the sink it is handed, each launch counted.</summary>
    private sealed class Launching(Func<AgentRun, IAgentEventSink, Task<AgentRunResult>> script) : IAgentClient
    {
        public string Name => "launching";

        public int Launches { get; private set; }

        public AgentClientCapabilities Capabilities { get; } = new(
            Streaming: true, Thinking: false, WritableWhileWorking: false, AgentConversationHandling.Handed, SchemaEnforcedOutput: false,
            AgentToolsOwner.Harness, AgentToolsOwner.Harness, ReportsCost: false, ["low"], ProviderType: "none", ToldModelBy: "the test");

        public Task<AgentRunResult> RunAsync(AgentRun run, IAgentEventSink events, CancellationToken cancellationToken)
        {
            Launches++;
            return script(run, events);
        }
    }

    /// <summary>A file system that counts the opens of one file to read: the step's stored stream.</summary>
    private sealed class StreamOpens(IFileSystem inner, string stream) : PassThroughFileSystem(inner)
    {
        /// <summary>How many times the stream was opened to read.</summary>
        public int Opens { get; private set; }

        public override Stream OpenRead(string path)
        {
            if (string.Equals(path, stream, StringComparison.Ordinal))
            {
                Opens++;
            }

            return base.OpenRead(path);
        }
    }
}
