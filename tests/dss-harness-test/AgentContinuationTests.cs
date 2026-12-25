using System.Text.Json;
using DssHarness.Core.Agents;
using DssHarness.Core.Agents.Loop;
using DssHarness.Core.Agents.Policy;
using DssHarness.Core.Agents.Runtime;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;
using DssHarness.Core.Web;

namespace DssHarness.Tests;

/// <summary>
/// Going on with earlier work: the continuation record the engine puts together from the step directories of
/// the agent - its parts in their order, the last iterations first, word for word from the stored stream of the newest
/// attempt, nothing of it cut, its pages by read_result - and the first user message's parts, the run
/// context, the plan updates and the continuation record, as each client is sent them.
/// </summary>
public sealed class AgentContinuationTests : IDisposable
{
    private readonly TempDirectory _temp = new();
    private readonly HarnessFactory _harness = new();

    public void Dispose() => _temp.Dispose();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>
    /// The whole record: what it is, then its last iterations word for word, the newest first, then the handoff, the
    /// cut-off message, the last red build or test, the steps so far, the oldest first, and the files changed.
    /// </summary>
    [Fact]
    public async Task TheRecord_HoldsItsPartsInTheirOrder()
    {
        var (work, workDirectory) = Work();

        // The call's whole result the work kept, copied for the record and named as the copy.
        var results = Directory.CreateDirectory(Path.Combine(work.StepDirectory, AgentCallRecords.ToolResultsDirectoryName)).FullName;
        File.WriteAllText(Path.Combine(results, "c-9.txt"), "alpha");

        var record = await RenderAsync(work, workDirectory);
        var nl = Environment.NewLine;

        Assert.StartsWith(
            "You are going on with work begun by step 'items[2].implement'. This is a new conversation. What follows is the engine's record of that work, its last iterations first, word for word; the files are as that work left them.",
            record,
            StringComparison.Ordinal);

        var copies = Path.Combine(workDirectory, AgentContinuation.CopiesFolder);
        var newest = $"iteration 2 of 2:{nl}the work stands{nl}{nl}call c-9 (view_file):{nl}  input: {{\"path\":\"a.txt\"}}{nl}  result: alpha{nl}  [the whole result is '{Path.Combine(copies, AgentCallRecords.ToolResultsDirectoryName, "c-9.txt")}']";
        var parts = new[]
        {
            "The last iterations, the newest first:",
            newest,
            "iteration 1 of 2:",
            $"{AgentContinuation.HandoffHeading}:{nl}{nl}Done: the form.",
            AgentContinuation.CutOffMessage,
            "- leg 'windows', phase 'build': the ledger's line" + nl + "  {\"first\":{\"said\":\"msbuild CS0103 src/Program.cs(12,35): The name 'x' does not exist in the current context\"}}",
            "The steps so far, the oldest first:",
            "- step 'items[1].plan' ended done.",
            "- step 'items[2].implement' ended stopped by a pause.",
            "  Notes: what was done and why",
            "  Output: {\"items\":[1]}",
            $"The files changed so far, by name:{nl}src/one.cs{nl}src/two.cs",
        };

        var at = 0;

        foreach (var part in parts)
        {
            var found = record.IndexOf(part, at, StringComparison.Ordinal);
            Assert.True(found >= 0, $"'{part}' is not after what came before it in:{nl}{record}");
            at = found + part.Length;
        }

        // Kept whole among the results of the conversation it begins, as read_result reads it.
        Assert.Equal(record, File.ReadAllText(AgentCallRecords.ResultFile(_temp.Combine("new-step"), KeptResults.ContinuationId)));
    }

    /// <summary>An agent that changed none says so; a chain that kept no step says the attempt wrote none.</summary>
    [Fact]
    public async Task WhereNothingWasChangedOrWritten_TheRecordSaysSo()
    {
        var work = new AgentContinuationWork("s-1", [], [], [], CutOff: false);
        var record = await RenderAsync(work, _temp.Combine("work"));

        Assert.Contains("The files: this agent has changed none.", record, StringComparison.Ordinal);
        Assert.Contains("The last iterations: the attempt wrote none.", record, StringComparison.Ordinal);
        Assert.Contains("The steps so far: none.", record, StringComparison.Ordinal);
    }

    /// <summary>
    /// A part of the record of a step's own work says a handoff and red legs that went away since the part before said them -
    /// none now - and nothing of them while they stay gone: what a part does not say again stands as the parts before say
    /// it, so a gone one left unsaid would be read as standing. Red where a part says nothing of a gone handoff or of gone
    /// red legs.
    /// </summary>
    [Fact]
    public async Task APartOfTheRecordOfAStepsOwnWork_SaysAHandoffAndRedLegsThatWentAway_AsNoneNow()
    {
        var step = Directory.CreateDirectory(_temp.Combine("chain", "think")).FullName;
        var handoff = Path.Combine(step, OrchestratorLayout.HandoffFileName);
        File.WriteAllText(handoff, "where the work stood");
        var builder = new AgentContinuation(Disk, _harness.Output, TimeProvider.System);
        var kept = AgentOwnRecord.None;
        var nl = Environment.NewLine;
        AgentContinuationWork WorkOf(IReadOnlyList<AgentRedLeg> redLegs) => new("think", [AgentContinuedStep.Read(Disk, "think", "think", "done", step)], [], redLegs, CutOff: false);
        Task<string> AnswerAsync(AgentContinuationWork work) => builder.RenderOwnAsync(work, next => kept = next(kept), _temp.Combine("handed"), step, Reads, Token);

        var first = await AnswerAsync(WorkOf([new AgentRedLeg("windows", "build", "the ledger's line", Digest: null) { Step = "verify" }]));
        Assert.Contains($"{AgentContinuation.HandoffHeading}:{nl}{nl}where the work stood", first, StringComparison.Ordinal);
        Assert.Contains("- leg 'windows', phase 'build': the ledger's line", first, StringComparison.Ordinal);

        // The handoff spent and the build taken back: the next part says both gone.
        File.Delete(handoff);
        var gone = await AnswerAsync(WorkOf([]));
        Assert.Contains($"{nl}{nl}{AgentContinuation.HandoffGone}{nl}{nl}{AgentContinuation.RedLegsGone}{nl}{nl}", gone, StringComparison.Ordinal);

        // Still gone: the part after it says nothing of either.
        var after = await AnswerAsync(WorkOf([]));
        Assert.DoesNotContain(AgentContinuation.HandoffGone, after, StringComparison.Ordinal);
        Assert.DoesNotContain(AgentContinuation.RedLegsGone, after, StringComparison.Ordinal);
        Assert.DoesNotContain(AgentContinuation.HandoffHeading, after, StringComparison.Ordinal);
        Assert.DoesNotContain("The last build or test in this worktree was red", after, StringComparison.Ordinal);

        var record = File.ReadAllText(AgentCallRecords.ResultFile(step, KeptResults.ContinuationId));
        Assert.Equal(1, record.Split(AgentContinuation.HandoffGone).Length - 1);
        Assert.Equal(1, record.Split(AgentContinuation.RedLegsGone).Length - 1);
    }

    /// <summary>
    /// A record in the step's results that is another work's - begun by another step, its parts ended where the file beside
    /// it says - is never gone on with: the answer writes the record of this work whole in its place, its first message
    /// holding it whole, and nothing of the other's is left in it. Red where the record is read as this work's for the end
    /// beside it alone, and this answer's part appended to the other's.
    /// </summary>
    [Fact]
    public async Task ARecordOfAnotherWorkInTheStepsResults_IsWrittenWholeAgain_NeverGoneOnWith()
    {
        var step = Directory.CreateDirectory(_temp.Combine("chain", "think")).FullName;
        var file = AgentCallRecords.ResultFile(step, KeptResults.ContinuationId);
        var other = "You are going on with work begun by step 'fix#1.rework'. This is a new conversation.";
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, other);
        File.WriteAllText(AgentContinuation.EndFileOf(file), other.Length.ToString(System.Globalization.CultureInfo.InvariantCulture));
        var builder = new AgentContinuation(Disk, _harness.Output, TimeProvider.System);
        var kept = AgentOwnRecord.None;
        var work = new AgentContinuationWork("think", [AgentContinuedStep.Read(Disk, "think", "think", "done", step)], [], [], CutOff: false);

        var given = await builder.RenderOwnAsync(work, next => kept = next(kept), _temp.Combine("handed"), step, Reads, Token);
        var record = File.ReadAllText(file);

        Assert.StartsWith("You are going on with work begun by step 'think'. This is a new conversation. What follows is the engine's record of that work", given, StringComparison.Ordinal);
        Assert.Equal(given, record);
        Assert.DoesNotContain("work begun by step 'fix#1.rework'", record, StringComparison.Ordinal);
    }

    /// <summary>
    /// The file that says where a record's last whole part ends is removed before the record is written whole: an end of the
    /// process between the whole write and the new end's - here the end's write failing - leaves no end beside the record,
    /// so the next session's first answer writes it whole again, never cutting it where another work's end said. Red where
    /// the end beside an earlier record stands through a whole write (AgentContinuation.WriteWhole).
    /// </summary>
    [Fact]
    public async Task AnEndOfTheProcessBetweenAWholeWriteAndItsEnd_LeavesTheRecordToBeWrittenWholeAgain()
    {
        var step = Directory.CreateDirectory(_temp.Combine("chain", "think")).FullName;
        var file = AgentCallRecords.ResultFile(step, KeptResults.ContinuationId);
        var other = "You are going on with work begun by step 'fix#1.rework'. This is a new conversation.";
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, other);
        File.WriteAllText(AgentContinuation.EndFileOf(file), other.Length.ToString(System.Globalization.CultureInfo.InvariantCulture));
        var ending = new UnendedRecord(Disk, AgentContinuation.EndFileOf(file));
        var work = new AgentContinuationWork("think", [AgentContinuedStep.Read(Disk, "think", "think", "done", step)], [], [], CutOff: false);
        var kept = AgentOwnRecord.None;

        await Assert.ThrowsAsync<IOException>(() => new AgentContinuation(ending, _harness.Output, TimeProvider.System).RenderOwnAsync(work, next => kept = next(kept), _temp.Combine("handed"), step, Reads, Token));

        kept = AgentOwnRecord.None;
        var given = await new AgentContinuation(Disk, _harness.Output, TimeProvider.System).RenderOwnAsync(work, next => kept = next(kept), _temp.Combine("handed"), step, Reads, Token);

        Assert.StartsWith("You are going on with work begun by step 'think'. This is a new conversation. What follows is the engine's record of that work", given, StringComparison.Ordinal);
        Assert.Equal(given, File.ReadAllText(file));
    }

    /// <summary>
    /// The index an answer's part is given with names the pages of the record each of its parts lies on - the part's lines
    /// counted from where it begins in the record, never from the record's first line: a part that begins on a later page of
    /// a record of many pages names that page. Red where the part's lines are counted from the record's start
    /// (AgentContinuation.PartGivenAsync's offset).
    /// </summary>
    [Fact]
    public async Task APartsIndex_NamesThePagesOfTheRecordItsPartsLieOn()
    {
        var (work, _) = AHundredSteps();
        var step = Directory.CreateDirectory(_temp.Combine("chain", "think")).FullName;
        var builder = new AgentContinuation(Disk, _harness.Output, TimeProvider.System);
        var kept = AgentOwnRecord.None;
        Task<string> AnswerAsync() => builder.RenderOwnAsync(work, next => kept = next(kept), _temp.Combine("handed"), step, Reads, Token);

        _ = await AnswerAsync();
        var part = await AnswerAsync();

        var said = "The record is ";
        var pages = int.Parse(part[(part.IndexOf(said, StringComparison.Ordinal) + said.Length)..].Split(' ')[0], System.Globalization.CultureInfo.InvariantCulture);
        var results = KeptResults.Of(new PhysicalFileSystem(FilePermissionsFactory.Create()), step);
        var holding = new List<int>();

        for (var page = 1; page <= pages; page++)
        {
            if ((await results.ReadAsync(KeptResults.ContinuationId, page, Token))!.Text.Contains("The iterations since the part before: the attempt wrote none.", StringComparison.Ordinal))
            {
                holding.Add(page);
            }
        }

        var on = Assert.Single(holding);
        Assert.True(on > 1, $"the part lies on page {on} of {pages}");
        Assert.Contains($"{Environment.NewLine}- the iterations since the part before: page {on.ToString(System.Globalization.CultureInfo.InvariantCulture)}{Environment.NewLine}", part, StringComparison.Ordinal);
    }

    /// <summary>A file system whose write of <paramref name="end"/> fails, as an end of the process before it would leave it unwritten.</summary>
    private sealed class UnendedRecord(IFileSystem inner, string end) : PassThroughFileSystem(inner)
    {
        public override void WriteAtomic(string path, Action<Stream> write, CancellationToken cancellationToken)
        {
            if (string.Equals(Path.GetFullPath(path), Path.GetFullPath(end), StringComparison.Ordinal))
            {
                throw new IOException("the process ended");
            }

            base.WriteAtomic(path, write, cancellationToken);
        }
    }

    /// <summary>
    /// A part of the record of a step's own work says the red legs of the newest red build or test only where they changed
    /// since the part before said them: red legs as they stood are said by the part that found them alone, and the next
    /// red ones by the part after them - so each answer writes what came since, never every red leg again. Red where a part
    /// says unchanged red legs again.
    /// </summary>
    [Fact]
    public async Task APartOfTheRecordOfAStepsOwnWork_SaysRedLegsOnlyWhereTheyChanged()
    {
        var step = Directory.CreateDirectory(_temp.Combine("chain", "think")).FullName;
        var builder = new AgentContinuation(Disk, _harness.Output, TimeProvider.System);
        var kept = AgentOwnRecord.None;
        var windows = new AgentRedLeg("windows", "build", "the ledger's line", Digest: null) { Step = "verify" };
        var linux = new AgentRedLeg("linux", "test", "2 tests failed", Digest: null) { Step = "verify" };
        AgentContinuationWork WorkOf(IReadOnlyList<AgentRedLeg> redLegs) => new("think", [AgentContinuedStep.Read(Disk, "think", "think", "done", step)], [], redLegs, CutOff: false);
        Task<string> AnswerAsync(AgentContinuationWork work) => builder.RenderOwnAsync(work, next => kept = next(kept), _temp.Combine("handed"), step, Reads, Token);

        Assert.Contains("- leg 'windows', phase 'build': the ledger's line", await AnswerAsync(WorkOf([windows])), StringComparison.Ordinal);

        // The same red legs: the part says nothing of them.
        var same = await AnswerAsync(WorkOf([windows]));
        Assert.DoesNotContain("The last build or test in this worktree was red", same, StringComparison.Ordinal);
        Assert.DoesNotContain(AgentContinuation.RedLegsGone, same, StringComparison.Ordinal);

        // The next red build: the part says its red legs alone.
        var next = await AnswerAsync(WorkOf([linux]));
        Assert.Contains("- leg 'linux', phase 'test': 2 tests failed", next, StringComparison.Ordinal);
        Assert.DoesNotContain("leg 'windows'", next, StringComparison.Ordinal);

        var record = File.ReadAllText(AgentCallRecords.ResultFile(step, KeptResults.ContinuationId));
        Assert.Equal(2, record.Split("The last build or test in this worktree was red").Length - 1);
    }

    /// <summary>
    /// A record of a hundred steps - each with its notes of 2,000 characters and its output, past the 60,000 the record's
    /// own parts were once cut to - lists every step whole, the oldest first, every changed path and every iteration: the
    /// step's first message holds what it is, how many pages it is, what each page holds and its first page, and
    /// read_result with the record's id gives every page of it, page 1 first, so every step's notes are read whole.
    /// </summary>
    [Fact]
    public async Task AContinuationRecordOfAHundredSteps_ListsEveryStep_PageOneInThePrompt()
    {
        var (work, paths) = AHundredSteps();
        var stepDirectory = _temp.Combine("new-step");

        var prompt = await RenderAsync(work, _temp.Combine("work"));
        var nl = Environment.NewLine;
        var file = AgentCallRecords.ResultFile(stepDirectory, KeptResults.ContinuationId);
        var whole = File.ReadAllText(file);

        // Three times the 60,000 characters the retired recordChars cut the record's own parts to.
        Assert.True(whole.Length > 180_000, $"the record is {whole.Length} characters");
        Assert.StartsWith("You are going on with work begun by step 'items[1].implement'.", prompt, StringComparison.Ordinal);
        Assert.True(prompt.Length < whole.Length / 2, "the prompt holds the record's first page, not the record");

        var said = $"The record is ";
        var pages = int.Parse(prompt[(prompt.IndexOf(said, StringComparison.Ordinal) + said.Length)..].Split(' ')[0], System.Globalization.CultureInfo.InvariantCulture);
        Assert.Contains($"read_result with id '{KeptResults.ContinuationId}' and page gives each of the rest. What each page holds:", prompt, StringComparison.Ordinal);
        Assert.Contains($"- the last iterations: page 1", prompt, StringComparison.Ordinal);
        Assert.Contains($"- the steps so far, the oldest first (100 of them): pages ", prompt, StringComparison.Ordinal);
        Assert.Contains($"- the files changed (500 of them): page", prompt, StringComparison.Ordinal);
        Assert.Contains($"page 1 of {pages} · ", prompt, StringComparison.Ordinal);
        Assert.Contains($"ask read_result with id: '{KeptResults.ContinuationId}', page: 2 for the next · the whole is '{file}'", prompt, StringComparison.Ordinal);

        // Every page, read as the new conversation reads it, is the record whole, line by line.
        var results = KeptResults.Of(new PhysicalFileSystem(FilePermissionsFactory.Create()), stepDirectory);
        var lines = new List<string>();

        for (var page = 1; page <= pages; page++)
        {
            var answer = await results.ReadAsync(KeptResults.ContinuationId, page, Token);
            lines.AddRange(answer!.Text.Split('\n').Skip(1));
        }

        Assert.Equal(whole.Split(nl), lines);

        // Every step whole, the oldest first; every path.
        var newestAt = whole.IndexOf("- step 'items[100].implement' ended done.", StringComparison.Ordinal);
        var oldestAt = whole.IndexOf("- step 'items[1].implement' ended done.", StringComparison.Ordinal);
        Assert.True(oldestAt >= 0 && newestAt > oldestAt);

        foreach (var each in Enumerable.Range(1, 100))
        {
            Assert.Contains($"  Notes: notes of step {each}: " + new string((char)('a' + (each % 26)), 2_000), whole, StringComparison.Ordinal);
        }

        Assert.Contains(string.Join(nl, paths), whole, StringComparison.Ordinal);
    }

    /// <summary>
    /// A step not given read is given the continuation record as a step given read is - its first page, the index of its
    /// pages and how read_result gives the rest, never the record whole, which may pass its model's window - and reads every
    /// page back by the record's id from its own conversation's results; and where an answer appends a part to the record
    /// of its own work, it is given the part, never every part again, which grows with every answer. Red where a step not
    /// given read is given the record whole (AgentContinuation.GivenAsync, PartGivenAsync).
    /// </summary>
    [Fact]
    public async Task AStepNotGivenRead_IsGivenTheContinuationRecordsFirstPage_AndReadsEveryPageBackByItsId()
    {
        var notRead = PolicyGrounds.Of(_temp.Path, [_temp.Path], [_temp.Path], [], [], [], capabilities: [AgentCapability.Write, AgentCapability.Run, AgentCapability.Web]);
        var told = $"read_result with id '{KeptResults.ContinuationId}'";
        var nl = Environment.NewLine;

        // A record of many pages: its first page and how the rest is read, each page read back by the record's id.
        var (work, _) = AHundredSteps();
        var builder = new AgentContinuation(Disk, _harness.Output, TimeProvider.System);
        var stepDirectory = _temp.Combine("new-step");
        var given = await builder.RenderAsync(work, _temp.Combine("work"), stepDirectory, notRead, Token);
        var whole = File.ReadAllText(AgentCallRecords.ResultFile(stepDirectory, KeptResults.ContinuationId));

        Assert.Contains($"{told} and page gives each of the rest. What each page holds:", given, StringComparison.Ordinal);
        Assert.True(given.Length < whole.Length / 2, "the first message holds the record's first page, not the record");
        Assert.Contains($"ask read_result with id: '{KeptResults.ContinuationId}', page: 2 for the next\n", given, StringComparison.Ordinal);
        Assert.DoesNotContain(stepDirectory, given, StringComparison.OrdinalIgnoreCase);

        var said = "The record is ";
        var pages = int.Parse(given[(given.IndexOf(said, StringComparison.Ordinal) + said.Length)..].Split(' ')[0], System.Globalization.CultureInfo.InvariantCulture);
        var results = KeptResults.Of(Disk, stepDirectory);
        var lines = new List<string>();

        for (var page = 1; page <= pages; page++)
        {
            lines.AddRange((await results.ReadAsync(KeptResults.ContinuationId, page, Token))!.Text.Split('\n').Skip(1));
        }

        Assert.Equal(whole.Split(nl), lines);

        // The record of a step's own work: the second answer's message is its part, and the id the rest is read by.
        var step = Directory.CreateDirectory(_temp.Combine("chain", "think")).FullName;
        var kept = AgentOwnRecord.None;
        var own = new AgentContinuationWork("think", [AgentContinuedStep.Read(Disk, "think", "think", "done", step)], [], [], CutOff: false);
        Task<string> AnswerAsync() => builder.RenderOwnAsync(own, next => kept = next(kept), _temp.Combine("handed"), step, notRead, Token);

        var first = await AnswerAsync();
        var second = await AnswerAsync();

        Assert.Contains($"{told} gives every page of it", second, StringComparison.Ordinal);
        Assert.Contains("What this answer's going on added to the record, after the part before", second, StringComparison.Ordinal);
        Assert.DoesNotContain(first, second, StringComparison.Ordinal);
    }

    /// <summary>
    /// The newest attempt's iterations are every run of it, numbered as one: an attempt that went on with an answer is
    /// two runs, each counting its turns from one, and the record reads them as the one conversation they are - never
    /// the attempt before it.
    /// </summary>
    [Fact]
    public void TheIterationsOfAnAttemptOfTwoRuns_AreNumberedAcrossThem()
    {
        var stream = new AgentEvent[]
        {
            new RunStarted(1),
            new TurnStarted(1),
            new AssistantMessage("the first attempt", []),
            new RunStarted(2),
            new MessageSent("do the work", AgentMessageKind.FirstPrompt),
            new TurnStarted(1),
            new AssistantMessage("asked", []),
            new RunStarted(2),
            new MessageSent("the person's answer", AgentMessageKind.FirstPrompt),
            new TurnStarted(1),
            new AssistantMessage("answered", []),
        };

        var told = AgentContinuation.WordForWord(AgentAttempt.Items(AgentAttempt.Newest(stream)), int.MaxValue, KeptPlaces.OfCalls(Reads));

        Assert.Equal(
            string.Join(
                Environment.NewLine,
                "iteration 1 of 2:",
                "asked",
                string.Empty,
                AgentContinuation.EngineSaid,
                "the person's answer",
                string.Empty,
                "iteration 2 of 2:",
                "answered"),
            told);
    }

    /// <summary>
    /// A later launch of the attempt is sent its first message as every launch is - the run context and, on a new
    /// conversation, the continuation record before the answer as its task - and the record reads the answer alone in
    /// its place: the record the launch carried is never copied into the next, so records never nest.
    /// </summary>
    [Fact]
    public void ALaterLaunchsFirstMessage_IsReadAsItsTask_NeverTheRecordItCarried()
    {
        var launch = AgentRuns.Of(_temp.Combine("step"), _temp.Combine("work")) with { RunContext = "run facts", UserPrompt = "do the work" };
        var stream = new AgentEvent[]
        {
            new RunStarted(1),
            new MessageSent(AgentPromptParts.FirstMessage(launch, newConversation: true), AgentMessageKind.FirstPrompt),
            new TurnStarted(1),
            new AssistantMessage("asked", []),
            new RunStarted(1),
            new MessageSent(AgentPromptParts.FirstMessage(launch with { Continuation = AgentContinuationText.Of("the record of the launch before"), UserPrompt = "the person's answer" }, newConversation: true), AgentMessageKind.FirstPrompt),
            new TurnStarted(1),
            new AssistantMessage("answered", []),
        };

        var told = AgentContinuation.WordForWord(AgentAttempt.Items(AgentAttempt.Newest(stream)), int.MaxValue, KeptPlaces.OfCalls(Reads));

        Assert.Equal(
            string.Join(
                Environment.NewLine,
                "iteration 1 of 2:",
                "asked",
                string.Empty,
                AgentContinuation.EngineSaid,
                "the person's answer",
                string.Empty,
                "iteration 2 of 2:",
                "answered"),
            told);
    }

    /// <summary>
    /// A step that was given its codebase section holds it at the head of its first user message, before the run
    /// context and every other part - the sentence for a graph the run never built held the same way - and the task is
    /// still read out of it alone, whatever the parts before it.
    /// </summary>
    [Fact]
    public void AStepsCodebaseSection_IsTheHeadOfItsFirstMessage_BeforeEveryOtherPart()
    {
        var run = AgentRuns.Of(_temp.Combine("step"), _temp.Combine("work")) with { RunContext = "run facts", Continuation = AgentContinuationText.Of("the work before"), UserPrompt = "do the work" };
        var withCodebase = run with { Codebase = "the pack of the step's work" };

        var message = AgentPromptParts.FirstMessage(withCodebase, newConversation: true);
        var nl = Environment.NewLine;

        Assert.StartsWith($"<codebase>{nl}the pack of the step's work{nl}</codebase>{nl}{nl}<{AgentPromptParts.RunContextTag}>", message, StringComparison.Ordinal);
        Assert.EndsWith($"</{AgentPromptParts.ContinuationTag}>{nl}{nl}<{AgentPromptParts.TaskTag}>{nl}do the work{nl}</{AgentPromptParts.TaskTag}>", message, StringComparison.Ordinal);
        Assert.Equal("do the work", AgentPromptParts.TaskOf(message));

        // A graph the run never built says so in the place of the pack, held the same way.
        Assert.StartsWith($"<codebase>{nl}(step 'codebase' left no output: it has not run){nl}</codebase>", AgentPromptParts.FirstMessage(run with { Codebase = "(step 'codebase' left no output: it has not run)" }, newConversation: true), StringComparison.Ordinal);

        // A run given no part is sent its prompt alone, shaped by nothing.
        Assert.Equal("do the work", AgentPromptParts.FirstMessage(run with { RunContext = null, Continuation = null }, newConversation: true));
    }

    /// <summary>
    /// A step that was given the run's repository map holds it first of all, ahead of its codebase section - the same
    /// bytes for every step of the run - and the task is still read out of the message alone, the map a part before it
    /// as the pack is.
    /// </summary>
    [Fact]
    public void AStepsRepositoryMap_IsAheadOfItsCodebaseSection_InItsFirstMessage()
    {
        var run = AgentRuns.Of(_temp.Combine("step"), _temp.Combine("work")) with { RunContext = "run facts", UserPrompt = "do the work" };
        var withMap = run with { Map = "the run's repository map", Codebase = "the pack of the step's work" };

        var message = AgentPromptParts.FirstMessage(withMap, newConversation: true);
        var nl = Environment.NewLine;

        Assert.StartsWith($"<repository-map>{nl}the run's repository map{nl}</repository-map>{nl}{nl}<codebase>{nl}the pack of the step's work{nl}</codebase>{nl}{nl}<{AgentPromptParts.RunContextTag}>", message, StringComparison.Ordinal);
        Assert.Equal("do the work", AgentPromptParts.TaskOf(message));

        // A conversation gone on with is sent no map and no pack again: what changed is told in their place, never either whole.
        Assert.StartsWith($"<{AgentPromptParts.RunContextTag}>{nl}", AgentPromptParts.FirstMessage(withMap, newConversation: false), StringComparison.Ordinal);
        Assert.StartsWith(
            $"<codebase-changes>{nl}what changed{nl}</codebase-changes>{nl}{nl}<{AgentPromptParts.RunContextTag}>",
            AgentPromptParts.FirstMessage(withMap with { CodebaseChanges = "what changed" }, newConversation: false),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// Whether a launch's conversation is handed is decided entry by entry, so a step carries its map, its pack and the
    /// changes of the codebase together, and the one owner of the parts chooses: a new conversation - a fallback's on
    /// another client or provider among them - is given the map and the pack and never a delta against a conversation it
    /// never had; one gone on with is told the changes alone. What it chose is said the same way to the step's records.
    /// </summary>
    [Fact]
    public void ANewConversation_IsGivenTheMapAndThePack_AndOneGoneOnWithTheChangesAlone()
    {
        var run = AgentRuns.Of(_temp.Combine("step"), _temp.Combine("work")) with { UserPrompt = "do the work", Map = "the map", Codebase = "the pack", CodebaseChanges = "what changed" };
        var nl = Environment.NewLine;

        Assert.Equal(
            $"<repository-map>{nl}the map{nl}</repository-map>{nl}{nl}<codebase>{nl}the pack{nl}</codebase>{nl}{nl}<task>{nl}do the work{nl}</task>",
            AgentPromptParts.FirstMessage(run, newConversation: true));
        Assert.Equal(
            $"<codebase-changes>{nl}what changed{nl}</codebase-changes>{nl}{nl}<task>{nl}do the work{nl}</task>",
            AgentPromptParts.FirstMessage(run, newConversation: false));
        Assert.Equal(new AgentCodebaseGiven(Map: true, Codebase: true, Changes: false), AgentPromptParts.CodebaseOf(run, newConversation: true));
        Assert.Equal(new AgentCodebaseGiven(Map: false, Codebase: false, Changes: true), AgentPromptParts.CodebaseOf(run, newConversation: false));

        // A compaction's record is a launch's first message whole: it holds none of them.
        Assert.Equal(AgentCodebaseGiven.None, AgentPromptParts.CodebaseOf(run with { Compaction = "the compaction" }, newConversation: true));
    }

    /// <summary>
    /// Whether a run begins a new conversation has one rule, which the runner and every client ask: a launch on a client that
    /// renders its conversations always does, and a run on one that is handed them does only where it is handed none - and
    /// the continuation a run carries, handed unread, is read by its first message only where the conversation is new, so a
    /// run that goes on in a stored one never makes it, and made once however many first messages read it. Red where the
    /// rule leaves out a client that renders its conversations, the first message reads the continuation whatever the
    /// conversation, or makes it again at each reading (AgentPromptParts.NewConversation, AgentPromptParts.FirstMessageAsync).
    /// </summary>
    [Fact]
    public async Task ANewConversation_IsOneRule_AndOnlyItReadsTheContinuation_MakingItOnce()
    {
        var read = 0;
        var run = AgentRuns.Of(_temp.Combine("step"), _temp.Combine("work")) with
        {
            UserPrompt = "do the work",
            Continuation = AgentContinuationText.WhenRead(async _ =>
            {
                await Task.Yield();
                read++;
                return "the work before";
            }),
        };
        var handed = run with { Conversation = new AgentSessionRef("claude-api", "anthropic", Guid.NewGuid().ToString("D")) };

        Assert.Equal<bool>(
            [true, true, true, false],
            [
                AgentPromptParts.NewConversation(AgentConversationHandling.Rendered, run),
                AgentPromptParts.NewConversation(AgentConversationHandling.Rendered, handed),
                AgentPromptParts.NewConversation(AgentConversationHandling.Handed, run),
                AgentPromptParts.NewConversation(AgentConversationHandling.Handed, handed),
            ]);
        Assert.Equal("do the work", await AgentPromptParts.FirstMessageAsync(handed, AgentPromptParts.NewConversation(AgentConversationHandling.Handed, handed), Token));
        Assert.Equal(0, read);
        Assert.Throws<InvalidOperationException>(() => run.Continuation!.Text);

        var nl = Environment.NewLine;
        var sent = $"<{AgentPromptParts.ContinuationTag}>{nl}the work before{nl}</{AgentPromptParts.ContinuationTag}>{nl}{nl}<task>{nl}do the work{nl}</task>";
        Assert.Equal(sent, await AgentPromptParts.FirstMessageAsync(handed, AgentPromptParts.NewConversation(AgentConversationHandling.Rendered, handed), Token));
        Assert.Equal(sent, await AgentPromptParts.FirstMessageAsync(run, newConversation: true, Token));
        Assert.Equal(sent, AgentPromptParts.FirstMessage(run, newConversation: true));
        Assert.Equal(1, read);
    }

    /// <summary>
    /// A continuation whose making raised - a record of the work that does not read - raises it out of every first message
    /// that sends it, as it was raised, made once; a first message that sends none raises nothing. Red where a first message
    /// that sends the continuation gives it as none, or one that sends none reads it.
    /// </summary>
    [Fact]
    public async Task AContinuationWhoseMakingRaised_RaisesItOutOfEveryFirstMessageThatSendsIt_Once()
    {
        var made = 0;
        var run = AgentRuns.Of(_temp.Combine("step"), _temp.Combine("work")) with
        {
            UserPrompt = "do the work",
            Continuation = AgentContinuationText.WhenRead(_ =>
            {
                made++;
                throw new HarnessException(HarnessExit.Refused, "'record' does not read.");
            }),
        };

        Assert.Equal("do the work", await AgentPromptParts.FirstMessageAsync(run, newConversation: false, Token));
        Assert.Equal(0, made);

        var first = await Assert.ThrowsAsync<HarnessException>(() => AgentPromptParts.FirstMessageAsync(run, newConversation: true, Token));
        var again = await Assert.ThrowsAsync<HarnessException>(() => AgentPromptParts.FirstMessageAsync(run, newConversation: true, Token));

        Assert.Equal(("'record' does not read.", 1), (first.Message, made));
        Assert.Same(first, again);
    }

    /// <summary>
    /// Each part of a first message is read back by the one inverse of what writes it, wherever among the parts before the
    /// task it stands - the pack after a repository map as much as a part at the head - and a part whose own text holds
    /// another part's tags is read whole; a part the message does not hold is none.
    /// </summary>
    [Fact]
    public void EachPartOfAFirstMessage_IsReadBack_WhereverItStands()
    {
        var run = AgentRuns.Of(_temp.Combine("step"), _temp.Combine("work")) with { UserPrompt = "do the work", Map = "the map", Codebase = "the pack", RunContext = $"facts{Environment.NewLine}</codebase>{Environment.NewLine}{Environment.NewLine}<run-context>{Environment.NewLine}more", Continuation = AgentContinuationText.Of("the work before") };
        var message = AgentPromptParts.FirstMessage(run, newConversation: true);

        Assert.Equal("the map", AgentPromptParts.PartOf(message, AgentPromptParts.MapTag));
        Assert.Equal("the pack", AgentPromptParts.PartOf(message, AgentPromptParts.CodebaseTag));
        Assert.Equal(run.RunContext, AgentPromptParts.PartOf(message, AgentPromptParts.RunContextTag));
        Assert.Equal("the work before", AgentPromptParts.PartOf(message, AgentPromptParts.ContinuationTag));
        Assert.Null(AgentPromptParts.PartOf(message, AgentPromptParts.CodebaseChangesTag));
        Assert.Equal("do the work", AgentPromptParts.TaskOf(message));

        // A message given no part holds none, however its own text reads.
        Assert.Null(AgentPromptParts.PartOf("<codebase>\nnot a part\n</codebase>", AgentPromptParts.CodebaseTag));
    }

    /// <summary>
    /// On a provider told the envelope in words - Z.AI - each launch is sent its first message as the parts and then the
    /// envelope in a message of its own: the later launch's first message is read as its answer alone and the envelope
    /// said again is no new message of the engine's, so the record holds neither the record the launch carried nor the
    /// schema twice.
    /// </summary>
    [Fact]
    public void ALaterLaunchOfAProviderToldTheEnvelopeInWords_IsReadAsItsAnswerAlone()
    {
        var launch = AgentRuns.Of(_temp.Combine("step"), _temp.Combine("work")) with { RunContext = "run facts", UserPrompt = "do the work" };
        const string InWords = "Answer with a JSON object of this schema: {}";
        var stream = new AgentEvent[]
        {
            new RunStarted(1),
            new MessageSent(AgentPromptParts.FirstMessage(launch, newConversation: true), AgentMessageKind.FirstPrompt),
            new MessageSent(InWords, AgentMessageKind.EnvelopeInWords),
            new TurnStarted(1),
            new AssistantMessage("asked", []),
            new RunStarted(1),
            new MessageSent(AgentPromptParts.FirstMessage(launch with { Continuation = AgentContinuationText.Of("the record of the launch before"), UserPrompt = "the person's answer" }, newConversation: true), AgentMessageKind.FirstPrompt),
            new MessageSent(InWords, AgentMessageKind.EnvelopeInWords),
            new TurnStarted(1),
            new AssistantMessage("answered", []),
        };

        var told = AgentContinuation.WordForWord(AgentAttempt.Items(AgentAttempt.Newest(stream)), int.MaxValue, KeptPlaces.OfCalls(Reads));

        Assert.Equal(
            string.Join(
                Environment.NewLine,
                "iteration 1 of 2:",
                "asked",
                string.Empty,
                AgentContinuation.EngineSaid,
                "the person's answer",
                string.Empty,
                "iteration 2 of 2:",
                "answered"),
            told);
    }

    /// <summary>
    /// The task of a first message is what the engine put in its task part, whichever parts came before it; a message
    /// sent without parts is its own task, and so is one that only looks like parts.
    /// </summary>
    [Fact]
    public void TheTaskOfAFirstMessage_IsItsTaskPart_ElseTheMessageWhole()
    {
        var bare = AgentRuns.Of(_temp.Combine("step"), _temp.Combine("work")) with { UserPrompt = "do <task>it</task>" };

        Assert.Equal("do <task>it</task>", AgentPromptParts.TaskOf(AgentPromptParts.FirstMessage(bare, newConversation: true)));
        Assert.Equal("do <task>it</task>", AgentPromptParts.TaskOf(AgentPromptParts.FirstMessage(bare with { RunContext = "run facts" }, newConversation: true)));
        Assert.Equal("do <task>it</task>", AgentPromptParts.TaskOf(AgentPromptParts.FirstMessage(bare with { PlanUpdates = "what changed" }, newConversation: true)));

        // The notes its work was given before begin a conversation of its own, and are sent to none that goes on: it holds them.
        var noted = bare with { NotesBefore = "a note" };
        Assert.Equal("do <task>it</task>", AgentPromptParts.TaskOf(AgentPromptParts.FirstMessage(noted, newConversation: true)));
        Assert.Equal("a note", AgentPromptParts.PartOf(AgentPromptParts.FirstMessage(noted, newConversation: true), AgentPromptParts.NotesTag));
        Assert.Equal(AgentPromptParts.FirstMessage(bare, newConversation: false), AgentPromptParts.FirstMessage(noted, newConversation: false));
        Assert.Equal("do <task>it</task>", AgentPromptParts.TaskOf(AgentPromptParts.FirstMessage(bare with { RunContext = "run facts", PlanUpdates = "what changed", Continuation = AgentContinuationText.Of("the record") }, newConversation: true)));
        Assert.Equal("<run-context>a note</run-context> with no task", AgentPromptParts.TaskOf("<run-context>a note</run-context> with no task"));
    }

    /// <summary>
    /// What the engine sent the agent while it worked - a plan update told, a repair - stands in its place, after the
    /// message it followed and before the next: the agent read it there, and the record is word for word.
    /// </summary>
    [Fact]
    public void TheEnginesMessages_StandInTheirPlace()
    {
        var stream = new AgentEvent[]
        {
            new RunStarted(1),
            new MessageSent("do the work", AgentMessageKind.FirstPrompt),
            new MessageSent("before anything", AgentMessageKind.EnvelopeInWords),
            new TurnStarted(1),
            new AssistantMessage("working", []),
            new MessageSent("the plan changed", AgentMessageKind.PlanUpdate),
            new TurnStarted(2),
            new AssistantMessage("done", []),
            new MessageSent("fix the output", AgentMessageKind.Repair),
        };

        var told = AgentContinuation.WordForWord(AgentAttempt.Items(stream), int.MaxValue, KeptPlaces.OfCalls(Reads));

        // The first prompt is the task, and what the engine said before the agent wrote anything is no iteration's.
        Assert.Equal(
            string.Join(
                Environment.NewLine,
                "iteration 1 of 2:",
                "working",
                string.Empty,
                AgentContinuation.EngineSaid,
                "the plan changed",
                string.Empty,
                "iteration 2 of 2:",
                "done",
                string.Empty,
                AgentContinuation.EngineSaid,
                "fix the output"),
            told);
    }

    /// <summary>
    /// The last iterations word for word are written alone - from the first of them on - never every iteration of the
    /// attempt whole, results among them, to keep the last of them: the work is what it gives, the same however many
    /// iterations came before, and what it gives is the same. Red where every iteration is written to keep the last
    /// (AgentContinuation.WordForWord).
    /// </summary>
    [Fact]
    public void TheLastIterationsWordForWord_AreWrittenAlone_TheWorkTheSameHoweverManyCameBefore()
    {
        static AgentAttemptItems Read(int iterations)
        {
            var stream = new List<AgentEvent> { new RunStarted(1), new MessageSent("do the work", AgentMessageKind.FirstPrompt) };

            for (var turn = 1; turn <= iterations; turn++)
            {
                stream.Add(new TurnStarted(turn));
                stream.Add(new AssistantMessage($"working {turn}", []));
                stream.Add(new MessageSent($"after {turn}", AgentMessageKind.PlanUpdate));
            }

            return AgentAttempt.Items(stream);
        }

        var (few, many) = (Read(10), Read(1_000));
        string? told = null;

        var steps = new[] { few, many }.Select(read => DssHarness.Core.Work.Counted(() => told = AgentContinuation.WordForWord(read, 1, KeptPlaces.OfCalls(Reads)))).ToList();

        Assert.Equal(steps[0], steps[1]);
        Assert.Equal(
            string.Join(Environment.NewLine, "iteration 1000 of 1000:", "working 1000", string.Empty, AgentContinuation.EngineSaid, "after 1000"),
            told);
    }

    /// <summary>An iteration is the agent's message as it wrote it, its thinking as far as the provider showed it, and each call it made with the tool, its input and its result as the stream holds them.</summary>
    [Fact]
    public void AnIteration_HoldsTheMessageTheThinkingAndEachCall()
    {
        var stream = new AgentEvent[]
        {
            new RunStarted(1),
            new TurnStarted(7),
            new ToolCallStarted("c-1", AgentTools.ViewFile, AgentToolRunner.Harness),
            new AssistantMessage("look", [new AgentToolCall("c-1", AgentTools.ViewFile)], Thinking: "where it is"),
            new ToolCallFinished("c-1", Ok: true, TimeSpan.Zero, """{"path":"a.txt"}""", "alpha", @"C:\run\tool-results\c-1.txt"),
            new AssistantMessage("alone", []),
        };

        var told = AgentContinuation.WordForWord(AgentAttempt.Items(stream), int.MaxValue, KeptPlaces.OfCalls(Reads));

        Assert.Contains(
            $"iteration 7 of 7:{Environment.NewLine}[thinking]{Environment.NewLine}where it is{Environment.NewLine}[/thinking]{Environment.NewLine}look{Environment.NewLine}{Environment.NewLine}call c-1 (view_file):{Environment.NewLine}  input: {{\"path\":\"a.txt\"}}{Environment.NewLine}  result: alpha{Environment.NewLine}  [the whole result is 'C:\\run\\tool-results\\c-1.txt']",
            told,
            StringComparison.Ordinal);
    }

    /// <summary>The copies the record names are put in the agent's work directory: each step's notes and output, under the name its own directory has - of a step spelt, as an earlier release's run names it, the digest of its id - the stream of the newest attempt, and the results the stream names.</summary>
    [Fact]
    public async Task TheCopies_ArePutInTheAgentsWorkDirectory()
    {
        var (work, workDirectory) = Work();
        var results = Path.Combine(work.StepDirectory, AgentCallRecords.ToolResultsDirectoryName);
        Directory.CreateDirectory(results);
        File.WriteAllText(Path.Combine(results, "c-9.txt"), "alpha");

        await RenderAsync(work, workDirectory);

        var copies = Path.Combine(workDirectory, AgentContinuation.CopiesFolder);

        Assert.Equal("what was done and why", File.ReadAllText(Path.Combine(copies, "_e2906156bc61e6bcd4b68cb59448c30d-notes.md")));
        Assert.True(File.Exists(Path.Combine(copies, "_e2906156bc61e6bcd4b68cb59448c30d-output.json")));
        Assert.True(File.Exists(Path.Combine(copies, StoredStream.FileName)));
        Assert.Equal("alpha", File.ReadAllText(Path.Combine(copies, AgentCallRecords.ToolResultsDirectoryName, "c-9.txt")));
    }

    /// <summary>A run given no part sends its prompt as it always did; a run given parts sends them in their order, the continuation record only where the conversation is a new one, the prompt as the task.</summary>
    [Fact]
    public void TheFirstUserMessage_HoldsThePartsInTheirOrder_TheContinuationOnlyOfANewConversation()
    {
        var bare = AgentRuns.Of(_temp.Combine("step"), _temp.Combine("work"));

        Assert.Equal(bare.UserPrompt, AgentPromptParts.FirstMessage(bare, newConversation: true));

        var going = bare with
        {
            UserPrompt = "do the work",
            RunContext = "run facts",
            PlanUpdates = "what changed",
            Continuation = AgentContinuationText.Of("the record of the work"),
        };

        Assert.Equal(
            $"<run-context>{Environment.NewLine}run facts{Environment.NewLine}</run-context>{Environment.NewLine}{Environment.NewLine}<plan-updates>{Environment.NewLine}what changed{Environment.NewLine}</plan-updates>{Environment.NewLine}{Environment.NewLine}<continuation>{Environment.NewLine}the record of the work{Environment.NewLine}</continuation>{Environment.NewLine}{Environment.NewLine}<task>{Environment.NewLine}do the work{Environment.NewLine}</task>",
            AgentPromptParts.FirstMessage(going, newConversation: true));
        Assert.Equal(
            $"<run-context>{Environment.NewLine}run facts{Environment.NewLine}</run-context>{Environment.NewLine}{Environment.NewLine}<plan-updates>{Environment.NewLine}what changed{Environment.NewLine}</plan-updates>{Environment.NewLine}{Environment.NewLine}<task>{Environment.NewLine}do the work{Environment.NewLine}</task>",
            AgentPromptParts.FirstMessage(going, newConversation: false));
    }

    /// <summary>The loop sends the parts as its client is sent them: a new conversation the record, a handed conversation none - and the runner writes the first user message to the step's user.md, masked, before the client is taken.</summary>
    [Fact]
    public async Task TheLoopSendsTheParts_AndTheRunnerWritesUserMd_Masked()
    {
        var events = new RecordedEvents();
        var chat = new FakeChat().Answer(FakeChat.Said("done"));
        var step = Path.Combine(_temp.Path, "step");
        var run = AgentRuns.Of(step, _temp.Combine("work"), new Masking("s3cret", "***")) with
        {
            Model = FakeChat.Model,
            Handoff = new AgentHandoffSignal(TimeSpan.FromSeconds(30)),
            SessionsDirectory = Path.Combine(_temp.Path, "sessions"),
            Credential = new AgentCredential(AgentAuth.ApiKey, [new AgentKey("WORK_KEY", "sk-1")]),
            Entries = new AgentEntries(
                new AgentProviderConfig { Name = "anthropic", Type = "anthropic", Api = "https://api.anthropic.com", Currency = "USD" },
                new AgentModelConfig { Code = FakeChat.Model, MaxOutputTokens = 64000 },
                null),
            UserPrompt = "do the s3cret work",
            RunContext = "run facts",
            PlanUpdates = "what changed",
            Continuation = AgentContinuationText.Of("the record of the work"),
        };

        var fetch = new HarnessFetch(new RunningToolDouble("1.2.3"), WebNamesDouble.AllPublic, new WebEndpoint(_ => WebEndpoint.Page("page", "text/plain")));
        var loop = new ToolLoop(
            _harness.FileSystem,
            new AgentToolHost(_harness.FileSystem, _harness.Platform, _harness.GitClient, new PhaseRunner(_harness.ProcessRunner, _harness.FileSystem, _harness.Output), _harness.ChildSessions, fetch, new RunningToolDouble("1.2.3"), TimeProvider.System),
            AgentConversationHandling.Handed,
            TimeProvider.System,
            (_, _) => Task.CompletedTask,
            () => 0);

        run = run with { Ground = PolicyGrounds.Of(_temp.Combine("work"), [], [], [], [], []) };
        var result = await loop.RunAsync(run, events, chat, new ToolLoopTerms("claude-api", run.Entries!.Provider, run.Entries!.Model), Token);

        Assert.Equal(AgentRunStatus.Completed, result.Status);
        Assert.StartsWith($"<run-context>{Environment.NewLine}run facts", FakeChat.ContentOf(chat.Requests[0].Messages[0]), StringComparison.Ordinal);
        Assert.Contains("<continuation>", FakeChat.ContentOf(chat.Requests[0].Messages[0]), StringComparison.Ordinal);
        Assert.EndsWith($"<task>{Environment.NewLine}do the *** work{Environment.NewLine}</task>", FakeChat.ContentOf(chat.Requests[0].Messages[0]).TrimEnd(), StringComparison.Ordinal);

        // A handed conversation goes on with one more user message of run context and task alone: no record repeated.
        var handed = run with { Conversation = new AgentSessionRef("claude-api", "anthropic", Guid.NewGuid().ToString("D")) };
        var second = new FakeChat().Answer(FakeChat.Said("done"));

        await loop.RunAsync(handed, events, second, new ToolLoopTerms("claude-api", run.Entries!.Provider, run.Entries!.Model), Token);

        Assert.DoesNotContain("<continuation>", FakeChat.ContentOf(second.Requests[0].Messages[0]), StringComparison.Ordinal);
        Assert.StartsWith($"<run-context>{Environment.NewLine}run facts", FakeChat.ContentOf(second.Requests[0].Messages[0]), StringComparison.Ordinal);

        // The runner writes the first user message as it is sent, masked, before the client is taken.
        var client = new Scripted();
        await new AgentRunner([client], _harness.FileSystem, Elevation.User, TimeProvider.System).RunAsync(
            new AgentStepRequest(
                "r1", "a7", "s1", 1, null, null, null, null, null, null, null, "be terse", "do the s3cret thing", null,
                new AgentWorkspace(null, _temp.Combine("work"), _temp.Path, [], _temp.Combine("work"), _temp.Path),
                null, null, new AgentLimits(10, null, null, null), new Masking("s3cret", "***"))
            {
                RunContext = "run facts",
            },
            events: null,
            Token);

        var userMd = Path.Combine(DssHarness.Core.Orchestration.OrchestratorLayout.Of(new DssHarness.Core.Repository.HarnessLayout(_temp.Path, _temp.Path), "r1").AgentStepDirectory("a7", "s1"), "user.md");

        Assert.True(File.Exists(userMd));
        Assert.Equal($"<run-context>{Environment.NewLine}run facts{Environment.NewLine}</run-context>{Environment.NewLine}{Environment.NewLine}<task>{Environment.NewLine}do the *** thing{Environment.NewLine}</task>", File.ReadAllText(userMd));
    }

    /// <summary>
    /// The loop reads whether a conversation is a new one by how its client goes on with a stored one, handed by the client:
    /// a loop whose client renders its conversations sends the record of the work to a run handed a conversation too, as
    /// every launch of such a client begins a new one. Red where the loop reads a new conversation as a client that is
    /// handed its conversations does, whatever its client (ToolLoop, AgentPromptParts.NewConversation).
    /// </summary>
    [Fact]
    public async Task ALoopWhoseClientRendersItsConversations_SendsTheRecordToAHandedOneToo()
    {
        var events = new RecordedEvents();
        var chat = new FakeChat().Answer(FakeChat.Said("done"));
        var run = AgentRuns.Of(Path.Combine(_temp.Path, "step"), _temp.Combine("work"), new Masking("s3cret", "***")) with
        {
            Model = FakeChat.Model,
            Handoff = new AgentHandoffSignal(TimeSpan.FromSeconds(30)),
            SessionsDirectory = Path.Combine(_temp.Path, "sessions"),
            Credential = new AgentCredential(AgentAuth.ApiKey, [new AgentKey("WORK_KEY", "sk-1")]),
            Entries = new AgentEntries(
                new AgentProviderConfig { Name = "anthropic", Type = "anthropic", Api = "https://api.anthropic.com", Currency = "USD" },
                new AgentModelConfig { Code = FakeChat.Model, MaxOutputTokens = 64000 },
                null),
            UserPrompt = "do the work",
            Continuation = AgentContinuationText.Of("the record of the work"),
            Conversation = new AgentSessionRef("claude-api", "anthropic", Guid.NewGuid().ToString("D")),
            Ground = PolicyGrounds.Of(_temp.Combine("work"), [], [], [], [], []),
        };

        var fetch = new HarnessFetch(new RunningToolDouble("1.2.3"), WebNamesDouble.AllPublic, new WebEndpoint(_ => WebEndpoint.Page("page", "text/plain")));
        var loop = new ToolLoop(
            _harness.FileSystem,
            new AgentToolHost(_harness.FileSystem, _harness.Platform, _harness.GitClient, new PhaseRunner(_harness.ProcessRunner, _harness.FileSystem, _harness.Output), _harness.ChildSessions, fetch, new RunningToolDouble("1.2.3"), TimeProvider.System),
            AgentConversationHandling.Rendered,
            TimeProvider.System,
            (_, _) => Task.CompletedTask,
            () => 0);

        await loop.RunAsync(run, events, chat, new ToolLoopTerms("claude-api", run.Entries!.Provider, run.Entries!.Model), Token);

        Assert.Equal(
            AgentPromptParts.FirstMessage(run, newConversation: true),
            FakeChat.ContentOf(chat.Requests[0].Messages[0]));
    }

    /// <summary>The work the record holds, with its steps' records on the disk and the newest attempt's stream written.</summary>
    private (AgentContinuationWork Work, string WorkDirectory) Work()
    {
        var workDirectory = _temp.Combine("work");
        var plan = Directory.CreateDirectory(_temp.Combine("steps", "items[1].plan")).FullName;
        var implement = Directory.CreateDirectory(_temp.Combine("steps", "items[2].implement")).FullName;

        File.WriteAllText(Path.Combine(implement, OrchestratorLayout.StepNotesFileName), "what was done and why");
        File.WriteAllText(Path.Combine(implement, "output.json"), """{"items":[1]}""");
        File.WriteAllText(Path.Combine(implement, OrchestratorLayout.HandoffFileName), "Done: the form.");

        var stream = new AgentEvent[]
        {
            new RunStarted(1),
            new TurnStarted(1),
            new ToolCallStarted("c-9", AgentTools.ViewFile, AgentToolRunner.Harness),
            new AssistantMessage("reading", [new AgentToolCall("c-9", AgentTools.ViewFile)]),
            new ToolCallFinished("c-9", Ok: true, TimeSpan.Zero, """{"path":"a.txt"}""", "alpha", Path.Combine(implement, AgentCallRecords.ToolResultsDirectoryName, "c-9.txt")),
            new TurnStarted(2),
            new AssistantMessage("the work stands", [new AgentToolCall("c-9", AgentTools.ViewFile)]),
        };

        using (var writer = File.CreateText(Path.Combine(implement, StoredStream.FileName)))
        {
            foreach (var @event in stream)
            {
                writer.WriteLine(JsonSerializer.SerializeToNode(@event, typeof(AgentEvent), JsonStateFile.LineOptions)!.ToJsonString(JsonStateFile.LineOptions));
            }
        }

        return (
            new AgentContinuationWork(
                "items[2].implement",
                [AgentContinuedStep.Read(Disk, "items[1].plan", "items[1].plan", "done", plan), AgentContinuedStep.Read(Disk, "items[2].implement", "items[2].implement", "stopped by a pause", implement)],
                ["src/one.cs", "src/two.cs"],
                [new AgentRedLeg("windows", "build", "the ledger's line", Digest: "{\"first\":{\"said\":\"msbuild CS0103 src/Program.cs(12,35): The name 'x' does not exist in the current context\"}}") { Step = "verify" }],
                CutOff: true),
            workDirectory);
    }

    /// <summary>
    /// A step not given read is told where every thing its continuation record names is by the id its read_result reads it
    /// by - a call's whole result copied for the record, a red leg's log, the file of the work's earlier visits and the log
    /// of the paths it changed - never by a path it cannot open: the record names no path of the run's, and each id reads
    /// the thing back from the step's own conversation. A step given read is told each by its path, the copies beside the
    /// visits' file said. A red leg with no log here has its digest's items read by an id of the digest's own. Red where any
    /// is named by its path whatever the step reads (KeptPlaces; AgentContinuation's IterationsOf, RedLegsOf;
    /// AgentContinuedVisits.Said; AgentChangedPaths.Said), or a digest is read only beside a log (AgentContinuation's RedLegOf).
    /// </summary>
    [Fact]
    public async Task AStepNotGivenRead_IsToldWhereEveryThingItsRecordNamesIs_ByAnIdItReads_NeverAPath()
    {
        var (work, _) = Work();
        var implement = work.Steps[^1].Directory;
        var result = Path.Combine(implement, AgentCallRecords.ToolResultsDirectoryName, "c-9.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(result)!);
        File.WriteAllText(result, "alpha whole");
        var log = Path.Combine(Directory.CreateDirectory(_temp.Combine("legs")).FullName, "windows.build.log");
        File.WriteAllText(log, "the build's log");
        var folder = AgentContinuedVisits.FolderOf(implement);
        var visits = AgentContinuedVisits.None.With(Disk, folder, [AgentContinuedStep.Read(Disk, "items[2].implement", "items[2].implement", "done", implement)], TimeProvider.System, Token);
        var changes = AgentChangedPaths.None.With(Disk, folder, ["src/one.cs"], TimeProvider.System, Token);
        var digest = ResultDigest.Of([new Diagnostic("msbuild", "error", "CS0103", "The name 'x' does not exist in the current context", "src/Program.cs", 12, 35, Log: (1, 1))], [], []);
        var logless = ResultDigest.Of([], [new TestFailure("trx", "Suite.Fails", Message: "expected 1, got 2")], []);
        work = work with
        {
            RedLegs =
            [
                work.RedLegs[0] with { Log = log, Found = DigestFound.Of(digest) },
                new AgentRedLeg("host", "test", "the host's line", Digest: "{\"failures\":1}") { Step = "verify", Found = DigestFound.Of(logless) },
            ],
            Visits = visits,
            Changes = changes,
        };
        var builder = new AgentContinuation(Disk, _harness.Output, TimeProvider.System);
        var notRead = PolicyGrounds.Of(_temp.Path, [_temp.Path], [_temp.Path], [], [], [], capabilities: [AgentCapability.Write, AgentCapability.Run, AgentCapability.Web]);
        var step = _temp.Combine("new-step");

        var given = await builder.RenderAsync(work, _temp.Combine("work"), step, notRead, Token);
        var record = File.ReadAllText(AgentCallRecords.ResultFile(step, KeptResults.ContinuationId));
        var ids = record.Split($"'{KeptResults.HandedPrefix}").Skip(1).Select(after => KeptResults.HandedPrefix + after[..after.IndexOf('\'', StringComparison.Ordinal)]).Distinct().ToList();

        Assert.Equal(record, given);
        Assert.DoesNotContain(_temp.Path, record, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(5, ids.Count);
        Assert.Contains($"[the whole result is '{ids[0]}', which read_result gives page by page]", record, StringComparison.Ordinal);
        Assert.Contains($"Its log, whose lines the digest's ranges number: '{ids[1]}', which read_result gives page by page{Environment.NewLine}  Each item of its digest, whole, by the item's id: read_result with that id and the item{Environment.NewLine}", record, StringComparison.Ordinal);
        Assert.Contains($"- leg 'host', phase 'test': the host's line{Environment.NewLine}  {{\"failures\":1}}{Environment.NewLine}  Each item of its digest, whole, by the item's id: read_result with id '{ids[2]}' and the item{Environment.NewLine}", record, StringComparison.Ordinal);
        Assert.Contains($"the first entry of '{ids[3]}', which read_result gives page by page.", record, StringComparison.Ordinal);
        Assert.Contains($"The files changed so far: the first 1 lines of '{ids[4]}', which read_result gives page by page - ", record, StringComparison.Ordinal);

        // The red legs' ids are the entries' own, as a prompt that hands them names them.
        Assert.Equal((KeptResults.EntryId("verify", "windows"), KeptResults.EntryId("verify", "host")), (ids[1], ids[2]));

        // Each read back by its id from the step's own conversation, as the engine handed it.
        var results = KeptResults.Of(Disk, step);
        var read = new List<string>();

        foreach (var id in ids)
        {
            read.Add((await results.ReadAsync(id, 1, Token))!.Text);
        }

        Assert.Equal(new[] { "alpha whole", "the build's log" }, read.Take(2));
        Assert.Contains("Notes: what was done and why", read[3], StringComparison.Ordinal);
        Assert.Contains("\"src/one.cs\"", read[4], StringComparison.Ordinal);
        Assert.Null(await results.ReadAsync(KeptResults.HandedPrefix + new string('0', 64), 1, Token));
        Assert.Equal(digest.Item("d1")!.ToJsonString(), results.DigestOf(ids[1])!.Value.Digest.Item("d1")!.ToJsonString());
        Assert.Equal((null, logless.Item("f1")!.ToJsonString()), (results.DigestOf(ids[2])!.Value.Log, results.DigestOf(ids[2])!.Value.Digest.Item("f1")!.ToJsonString()));

        // A step given read: each by its path.
        var copies = Path.Combine(_temp.Combine("read"), AgentContinuation.CopiesFolder);
        var paths = await builder.RenderAsync(work, _temp.Combine("read"), _temp.Combine("reading-step"), Reads, Token);
        var copiedLog = PhaseLogs.OfLeg(Path.Combine(copies, OrchestratorLayout.StepLogsDirectoryName), "windows", "build");
        var itemsBy = KeptResults.EntryId("verify", "windows");

        // The one id each red leg is given is the one its digest's items are read by.
        Assert.Equal(2, paths.Split(KeptResults.HandedPrefix).Length - 1);
        Assert.Contains($"[the whole result is '{Path.Combine(copies, AgentCallRecords.ToolResultsDirectoryName, "c-9.txt")}']", paths, StringComparison.Ordinal);
        Assert.Contains($"Its log, whose lines the digest's ranges number: '{copiedLog}'{Environment.NewLine}  Each item of its digest, whole, by the item's id: read_result with id '{itemsBy}' and the item", paths, StringComparison.Ordinal);
        Assert.Contains($"the first entry of '{visits.File}', which view_file gives page by page; its notes and its output are copied beside it.", paths, StringComparison.Ordinal);
        Assert.Contains($"The files changed so far: the first 1 lines of '{changes.File}', which view_file gives page by page - ", paths, StringComparison.Ordinal);
    }

    /// <summary>
    /// A call's answer longer than a page, replayed into another conversation's record - an advisor's
    /// <c>{question.record}</c>, a later step's continuation - is given as the receiving conversation's first page of its
    /// copy: its header names the id that conversation's read_result reads the copy by, and the copy's path to a step that
    /// reads files alone - never the asking conversation's file or call id, which the page the asking step was given names
    /// - and page 2 by that id goes on where the first page ended. Red where the record replays the stored page
    /// (AgentContinuation.IterationsOf, HandedPlaces.Replayed).
    /// </summary>
    [Fact]
    public async Task AnAnswerLongerThanAPage_ReplayedIntoAnotherConversation_IsItsFirstPageOfTheCopy_NeverTheAskersPage()
    {
        var implement = Directory.CreateDirectory(_temp.Combine("steps", "items[1].implement")).FullName;
        var result = AgentCallRecords.ResultFile(implement, "c-long");
        var whole = string.Join('\n', Enumerable.Range(1, 4_000).Select(line => $"line {line} of the answer"));
        Directory.CreateDirectory(Path.GetDirectoryName(result)!);
        File.WriteAllText(result, whole);
        var asked = KeptResults.FirstPageOf(System.Text.Encoding.UTF8.GetBytes(whole), "c-long", result, KeptPlaces.OfCalls(Reads))!;
        var stream = new AgentEvent[]
        {
            new RunStarted(1),
            new TurnStarted(1),
            new ToolCallStarted("c-long", AgentTools.ViewFile, AgentToolRunner.Harness),
            new AssistantMessage("reading", [new AgentToolCall("c-long", AgentTools.ViewFile)]),
            new ToolCallFinished("c-long", Ok: true, TimeSpan.Zero, """{"path":"long.txt"}""", asked, result),
            new TurnStarted(2),
            new AssistantMessage("the work stands", []),
        };

        using (var writer = File.CreateText(Path.Combine(implement, StoredStream.FileName)))
        {
            foreach (var @event in stream)
            {
                writer.WriteLine(JsonSerializer.SerializeToNode(@event, typeof(AgentEvent), JsonStateFile.LineOptions)!.ToJsonString(JsonStateFile.LineOptions));
            }
        }

        var work = new AgentContinuationWork("items[1].implement", [AgentContinuedStep.Read(Disk, "items[1].implement", "items[1].implement", "done", implement)], [], [], CutOff: false);
        var builder = new AgentContinuation(Disk, _harness.Output, TimeProvider.System);
        var notRead = PolicyGrounds.Of(_temp.Path, [_temp.Path], [_temp.Path], [], [], [], capabilities: [AgentCapability.Write, AgentCapability.Run, AgentCapability.Web]);

        // The asking step's page names its own file and its own call's id.
        Assert.Contains($"the whole is '{result}'", asked, StringComparison.Ordinal);
        Assert.Contains(KeptResults.AskOf("c-long"), asked, StringComparison.Ordinal);

        var reads = Reads;

        foreach (var (ground, name) in new[] { (notRead, "not-read"), (reads, "reads") })
        {
            var advice = _temp.Combine("advice", name);
            _ = await builder.RenderAsync(work, Path.Combine(advice, OrchestratorLayout.WorkDirectoryName), advice, ground, Token);
            var record = File.ReadAllText(AgentCallRecords.ResultFile(advice, KeptResults.ContinuationId));
            var copy = Path.Combine(advice, OrchestratorLayout.WorkDirectoryName, AgentContinuation.CopiesFolder, AgentCallRecords.ToolResultsDirectoryName, Path.GetFileName(result));
            var id = KeptResults.HandedId(advice, copy);
            var first = KeptResults.FirstPageOf(System.Text.Encoding.UTF8.GetBytes(whole), id, copy, KeptPlaces.OfCalls(ground))!;

            Assert.Contains($"  result: {first}", record, StringComparison.Ordinal);
            Assert.DoesNotContain(KeptResults.AskOf("c-long"), record, StringComparison.Ordinal);
            Assert.DoesNotContain(result, record, StringComparison.OrdinalIgnoreCase);
            Assert.Equal(ground == reads, record.Contains($"the whole is '{copy}'", StringComparison.Ordinal));

            if (ground == notRead)
            {
                Assert.DoesNotContain(_temp.Path, record, StringComparison.OrdinalIgnoreCase);
            }

            // The id reads the copy back, page 2 going on where the first page ended.
            var second = (await KeptResults.Of(Disk, advice).ReadAsync(id, 2, Token))!.Text.Split('\n');
            var ended = int.Parse(first.Split('\n')[^1].Split(' ')[1], System.Globalization.CultureInfo.InvariantCulture);

            Assert.Equal($"line {ended + 1} of the answer", second[1]);
        }
    }

    /// <summary>
    /// A call's answer longer than a page whose file the asking conversation no longer holds - gone before its copy was made
    /// - is replayed into another conversation's record as the stored page that conversation was given: nothing is copied,
    /// and the record gives that page as it was stored, on a step that reads files and on one that does not. Red where the
    /// record lays a first page of a copy that was never made (AgentContinuation.IterationsOf, HandedPlaces.Replayed).
    /// </summary>
    [Fact]
    public async Task AnAnswerWhoseFileWasGoneBeforeItsCopyWasMade_IsReplayedAsTheStoredPage_NothingCopied()
    {
        var implement = Directory.CreateDirectory(_temp.Combine("steps", "items[1].implement")).FullName;
        var result = AgentCallRecords.ResultFile(implement, "c-gone");
        var whole = string.Join('\n', Enumerable.Range(1, 4_000).Select(line => $"line {line} of the answer"));
        var asked = KeptResults.FirstPageOf(System.Text.Encoding.UTF8.GetBytes(whole), "c-gone", result, KeptPlaces.OfCalls(Reads))!;
        var stream = new AgentEvent[]
        {
            new RunStarted(1),
            new TurnStarted(1),
            new ToolCallStarted("c-gone", AgentTools.ViewFile, AgentToolRunner.Harness),
            new AssistantMessage("reading", [new AgentToolCall("c-gone", AgentTools.ViewFile)]),
            new ToolCallFinished("c-gone", Ok: true, TimeSpan.Zero, """{"path":"long.txt"}""", asked, result),
            new TurnStarted(2),
            new AssistantMessage("the work stands", []),
        };

        using (var writer = File.CreateText(Path.Combine(implement, StoredStream.FileName)))
        {
            foreach (var @event in stream)
            {
                writer.WriteLine(JsonSerializer.SerializeToNode(@event, typeof(AgentEvent), JsonStateFile.LineOptions)!.ToJsonString(JsonStateFile.LineOptions));
            }
        }

        var work = new AgentContinuationWork("items[1].implement", [AgentContinuedStep.Read(Disk, "items[1].implement", "items[1].implement", "done", implement)], [], [], CutOff: false);
        var builder = new AgentContinuation(Disk, _harness.Output, TimeProvider.System);
        var notRead = PolicyGrounds.Of(_temp.Path, [_temp.Path], [_temp.Path], [], [], [], capabilities: [AgentCapability.Write, AgentCapability.Run, AgentCapability.Web]);

        Assert.False(File.Exists(result));

        foreach (var (ground, name) in new[] { (notRead, "not-read"), (Reads, "reads") })
        {
            var advice = _temp.Combine("advice", name);
            _ = await builder.RenderAsync(work, Path.Combine(advice, OrchestratorLayout.WorkDirectoryName), advice, ground, Token);
            var record = File.ReadAllText(AgentCallRecords.ResultFile(advice, KeptResults.ContinuationId));
            var copy = Path.Combine(advice, OrchestratorLayout.WorkDirectoryName, AgentContinuation.CopiesFolder, AgentCallRecords.ToolResultsDirectoryName, Path.GetFileName(result));

            Assert.Contains($"  result: {asked}", record, StringComparison.Ordinal);
            Assert.False(File.Exists(copy), $"a copy was made at '{copy}' of a file that was gone");
            Assert.DoesNotContain("[the whole result is", record, StringComparison.Ordinal);
            Assert.DoesNotContain(KeptResults.HandedPrefix, record, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// A replayed answer whose record names no file - a result file whose name is empty, as no record this build writes
    /// holds - is given into another conversation's record as it was stored, and no whole result is named: with copies
    /// given, a whole result is named only by its copy, and such a result has none - never by the asking conversation's own
    /// file, which a step that reads files would be told by its path. Red where the record names the asker's file where no
    /// copy is (AgentContinuation.IterationsOf).
    /// </summary>
    [Fact]
    public async Task AnAnswerWhoseRecordNamesNoFile_NamesNoWholeResult_WhereCopiesAreGiven()
    {
        var implement = Directory.CreateDirectory(_temp.Combine("steps", "items[1].implement")).FullName;
        var named = Path.Combine(implement, AgentCallRecords.ToolResultsDirectoryName) + Path.DirectorySeparatorChar;
        var stream = new AgentEvent[]
        {
            new RunStarted(1),
            new TurnStarted(1),
            new ToolCallStarted("c-none", AgentTools.ViewFile, AgentToolRunner.Harness),
            new AssistantMessage("reading", [new AgentToolCall("c-none", AgentTools.ViewFile)]),
            new ToolCallFinished("c-none", Ok: true, TimeSpan.Zero, """{"path":"short.txt"}""", "a short answer", named),
            new TurnStarted(2),
            new AssistantMessage("the work stands", []),
        };

        using (var writer = File.CreateText(Path.Combine(implement, StoredStream.FileName)))
        {
            foreach (var @event in stream)
            {
                writer.WriteLine(JsonSerializer.SerializeToNode(@event, typeof(AgentEvent), JsonStateFile.LineOptions)!.ToJsonString(JsonStateFile.LineOptions));
            }
        }

        var work = new AgentContinuationWork("items[1].implement", [AgentContinuedStep.Read(Disk, "items[1].implement", "items[1].implement", "done", implement)], [], [], CutOff: false);
        var advice = _temp.Combine("advice", "reads");
        _ = await new AgentContinuation(Disk, _harness.Output, TimeProvider.System).RenderAsync(work, Path.Combine(advice, OrchestratorLayout.WorkDirectoryName), advice, Reads, Token);
        var record = File.ReadAllText(AgentCallRecords.ResultFile(advice, KeptResults.ContinuationId));

        Assert.Contains("  result: a short answer", record, StringComparison.Ordinal);
        Assert.DoesNotContain("[the whole result is", record, StringComparison.Ordinal);
    }

    /// <summary>
    /// A call's answer longer than a page whose lines head blocks - a search's hits beneath their declaration - replayed into
    /// another conversation's record is laid from its copy by the one place a result's pages are laid, the blocks copied
    /// beside the copy: the record holds the receiving conversation's first page as its read_result gives it, and page 2 by
    /// the copy's id begins with the block's head again and holds the lines the asking conversation's page 2 holds. Red
    /// where the copy is made without its blocks (AgentContinuation.CopiedResult), or where its first page is laid apart from
    /// the pages read_result gives (HandedPlaces.Replayed, KeptResults.FirstPageInPlace).
    /// </summary>
    [Fact]
    public async Task ABlockedAnswer_ReplayedIntoAnotherConversation_IsLaidFromItsCopyWithItsBlocks_AsTheAskersPagesAre()
    {
        var implement = Directory.CreateDirectory(_temp.Combine("steps", "items[1].implement")).FullName;
        var result = AgentCallRecords.ResultFile(implement, "c-b");
        var head = "decl one " + new string('h', 31);
        (string Text, char Role)[] lines = [(head, 'h'), .. Enumerable.Range(1, 2_000).Select(at => ($"  hit {at.ToString("D6", System.Globalization.CultureInfo.InvariantCulture)} " + new string('b', 40), 'b'))];
        Directory.CreateDirectory(Path.GetDirectoryName(result)!);
        TextPagesTests.WriteBlocked(result, lines);
        var asker = KeptResults.Of(Disk, implement);
        var asked = await asker.FirstPageAsync("c-b", KeptPlaces.OfCalls(Reads), Token);
        var stream = new AgentEvent[]
        {
            new RunStarted(1),
            new TurnStarted(1),
            new ToolCallStarted("c-b", AgentTools.SearchFiles, AgentToolRunner.Harness),
            new AssistantMessage("searching", [new AgentToolCall("c-b", AgentTools.SearchFiles)]),
            new ToolCallFinished("c-b", Ok: true, TimeSpan.Zero, """{"pattern":"hit"}""", asked, result),
            new TurnStarted(2),
            new AssistantMessage("the work stands", []),
        };

        using (var writer = File.CreateText(Path.Combine(implement, StoredStream.FileName)))
        {
            foreach (var @event in stream)
            {
                writer.WriteLine(JsonSerializer.SerializeToNode(@event, typeof(AgentEvent), JsonStateFile.LineOptions)!.ToJsonString(JsonStateFile.LineOptions));
            }
        }

        var work = new AgentContinuationWork("items[1].implement", [AgentContinuedStep.Read(Disk, "items[1].implement", "items[1].implement", "done", implement)], [], [], CutOff: false);
        var notRead = PolicyGrounds.Of(_temp.Path, [_temp.Path], [_temp.Path], [], [], [], capabilities: [AgentCapability.Write, AgentCapability.Run, AgentCapability.Web]);
        var advice = _temp.Combine("advice");
        _ = await new AgentContinuation(Disk, _harness.Output, TimeProvider.System).RenderAsync(work, Path.Combine(advice, OrchestratorLayout.WorkDirectoryName), advice, notRead, Token);
        var record = File.ReadAllText(AgentCallRecords.ResultFile(advice, KeptResults.ContinuationId));
        var copy = Path.Combine(advice, OrchestratorLayout.WorkDirectoryName, AgentContinuation.CopiesFolder, AgentCallRecords.ToolResultsDirectoryName, Path.GetFileName(result));
        var id = KeptResults.HandedId(advice, copy);
        var receiver = KeptResults.Of(Disk, advice);

        Assert.Equal(File.ReadAllBytes(DssHarness.Core.Pages.TextBlocks.FileOf(result)), File.ReadAllBytes(DssHarness.Core.Pages.TextBlocks.FileOf(copy)));
        Assert.Contains($"  result: {await receiver.FirstPageAsync(id, KeptPlaces.OfCalls(notRead), Token)}", record, StringComparison.Ordinal);

        var askers = (await asker.ReadAsync("c-b", 2, Token))!.Text.Split('\n').Skip(1).ToList();
        var given = (await receiver.ReadAsync(id, 2, Token))!.Text.Split('\n').Skip(1).ToList();

        Assert.Equal(head + " … goes on", given[0]);
        Assert.Equal(askers, given);
    }

    /// <summary>
    /// The file of a work's earlier visits, read by a store that kept nothing of it, is compared with the visits part by
    /// part - each read no larger than the longest part, the parts read once in all - never held whole. Red where the file
    /// is read whole to be compared (AgentContinuedVisits.Agreeing).
    /// </summary>
    [Fact]
    public void TheVisitsFile_IsComparedPartByPart_NeverHeldWhole()
    {
        var folder = AgentContinuedVisits.FolderOf(Directory.CreateDirectory(_temp.Combine("first")).FullName);
        var steps = new[] { 200, 9000, 3000, 40 }.Select((size, at) =>
        {
            var directory = Directory.CreateDirectory(_temp.Combine($"visit-{at}")).FullName;
            File.WriteAllText(Path.Combine(directory, OrchestratorLayout.StepNotesFileName), new string('n', size));
            return AgentContinuedStep.Read(Disk, $"items[{at}].implement", $"items[{at}].implement", "done", directory);
        }).ToList();
        _ = AgentContinuedVisits.None.With(Disk, folder, steps, TimeProvider.System, Token);
        var file = Path.Combine(folder, AgentContinuedVisits.FileName);
        var written = File.ReadAllBytes(file);

        var reads = new ReadsCounted(Disk);
        var kept = AgentContinuedVisits.None.With(reads, folder, steps, TimeProvider.System, Token);

        Assert.Equal(written, File.ReadAllBytes(file));
        Assert.Equal(steps.Count, kept.Steps.Count);
        Assert.Equal(steps.Select(step => step.Kept.Length), reads.Reads);
        Assert.True(reads.Reads.Max() < written.Length, "the file is no longer than its longest part");
    }

    /// <summary>
    /// A step's stream removed, or cut shorter, after a new session's answer looked at its length and before the copy of it
    /// is compared with it, is read once more - as one made again is - never raised: the copy is kept as far as it agrees
    /// with the stream as it stands then. The stream is looked at once for each reading of it, the first's length and, of one
    /// that is there, the second's: what the comparison met is what its one open gave. Red where the comparison meets the stream gone or short
    /// as a raw end of the file or a file not found, or looks at its path again (AgentContinuation.AgreeingThrough), or
    /// where a cut met there is not read again (Own).
    /// </summary>
    /// <param name="removed">Whether the stream is removed; else it is cut to its first three lines.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AStreamRemovedOrCutAsItsCopyIsComparedWithIt_IsReadAgain_NeverRaised(bool removed)
    {
        var step = Directory.CreateDirectory(_temp.Combine("chain", "think")).FullName;
        var stream = Path.Combine(step, StoredStream.FileName);
        var lines = new AgentEvent[] { new RunStarted(1), new TurnStarted(1), new AssistantMessage("one", []), new AssistantMessage("two", []), new AssistantMessage("three", []) }
            .Select(@event => JsonSerializer.SerializeToNode(@event, typeof(AgentEvent), JsonStateFile.LineOptions)!.ToJsonString(JsonStateFile.LineOptions) + "\n")
            .ToList();
        File.WriteAllText(stream, string.Concat(lines));
        var work = new AgentContinuationWork("think", [AgentContinuedStep.Read(Disk, "think", "think", "done", step)], [], [], CutOff: false);
        var handed = _temp.Combine("handed");
        var copy = Path.Combine(handed, AgentContinuation.CopiesFolder, StoredStream.FileName);
        var kept = AgentOwnRecord.None;
        _ = await new AgentContinuation(Disk, _harness.Output, TimeProvider.System).RenderOwnAsync(work, next => kept = next(kept), handed, step, Reads, Token);
        Assert.Equal(File.ReadAllBytes(stream), File.ReadAllBytes(copy));

        var cutting = new ChangedAsItsLengthIsLookedAt(Disk, stream, () =>
        {
            if (removed)
            {
                File.Delete(stream);
            }
            else
            {
                File.WriteAllText(stream, string.Concat(lines.Take(3)));
            }
        });
        kept = AgentOwnRecord.None;
        _ = await new AgentContinuation(cutting, _harness.Output, TimeProvider.System).RenderOwnAsync(work, next => kept = next(kept), handed, step, Reads, Token);

        Assert.Equal((true, removed ? 1 : 2), (cutting.Acted, cutting.Looks));
        Assert.Equal(removed ? [] : File.ReadAllBytes(stream), File.ReadAllBytes(copy));
    }

    /// <summary>
    /// On Windows a step's stream being deleted while another program still has it open is no stream, though its name keeps its length:
    /// it is met gone once, and the copy holds nothing of it. Red where its length is asked of the name again, which finds it gone at
    /// every turn with no rest (AgentContinuation.Own): the program here lets go of it as it is opened a fifth time, so a red row ends.
    /// </summary>
    [Fact]
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    public async Task AStreamBeingDeleted_IsMetGoneOnce_NeverReadAgainWithoutARest()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows keeps the name of a file being deleted.");

        var (work, handed, copy) = await AnsweredOnceAsync();
        var stream = Path.Combine(work.StepDirectory, StoredStream.FileName);
        var kept = AgentOwnRecord.None;

        using var going = PhysicalFileSystemTests.DeletedOnceClosed(stream);
        var files = new OpensCounted(Disk, stream, opens =>
        {
            if (opens == 5)
            {
                going.Dispose();
            }
        });

        _ = await new AgentContinuation(files, _harness.Output, TimeProvider.System).RenderOwnAsync(work, next => kept = next(kept), handed, work.StepDirectory, Reads, Token);

        Assert.Equal(2, files.Opens);
        Assert.Empty(File.ReadAllBytes(copy));
    }

    /// <summary>A file system that says each time <paramref name="path"/> is opened to be read, and how many times it was by then.</summary>
    private sealed class OpensCounted(IFileSystem inner, string path, Action<int> opened) : PassThroughFileSystem(inner)
    {
        /// <summary>How many times the file was opened, or its open tried.</summary>
        public int Opens { get; private set; }

        public override Stream OpenRead(string other)
        {
            if (other == path)
            {
                opened(++Opens);
            }

            return base.OpenRead(other);
        }
    }

    /// <summary>
    /// The copy of a step's stream is read through the open the answer holds of it, never by a second open of its path: one
    /// taken away as it is read - which Linux and macOS allow of an open file - is read all the same, and the answer goes
    /// on. Red where the copy's lines are read by its path (AgentContinuation.Found), which a copy gone never ends to read
    /// again: the file system here ends the second such open otherwise, so a red row ends.
    /// </summary>
    [Fact]
    public async Task ACopyTakenAwayAsItIsRead_IsReadThroughTheOpenHeldOfIt_NeverOpenedAgain()
    {
        var (work, handed, copy) = await AnsweredOnceAsync();
        var gone = new CopyChangedAsRead(Disk, copy, gone: true);
        var kept = AgentOwnRecord.None;

        _ = await new AgentContinuation(gone, _harness.Output, TimeProvider.System).RenderOwnAsync(work, next => kept = next(kept), handed, work.StepDirectory, Reads, Token);

        Assert.Equal(0, gone.Opens);
        Assert.Equal(File.ReadAllBytes(Path.Combine(work.StepDirectory, StoredStream.FileName)), File.ReadAllBytes(copy));
        Assert.Equal(new FileInfo(copy).Length, kept.Copied);
    }

    /// <summary>
    /// Only a stream made again or cut is read again: a copy whose lines end elsewhere than they did a moment before, as it
    /// was compared with the stream, is raised, naming the copy, for no reading of the stream mends it. Red where every log
    /// cut is read again (AgentContinuation.Own); the file system here ends the reading again otherwise, so a red row ends.
    /// </summary>
    [Fact]
    public async Task ACopyThatReadsOtherwiseOnceItWasCompared_IsRaisedNamingIt_NeverReadAgain()
    {
        var (work, handed, copy) = await AnsweredOnceAsync();
        var length = new FileInfo(copy).Length;
        var other = new CopyChangedAsRead(Disk, copy, gone: false);
        var kept = AgentOwnRecord.None;

        var cut = await Assert.ThrowsAsync<LogCutException>(() => new AgentContinuation(other, _harness.Output, TimeProvider.System).RenderOwnAsync(work, next => kept = next(kept), handed, work.StepDirectory, Reads, Token));

        Assert.Equal((copy, length, length, false), (cut.Path, cut.Holds, cut.Asked, cut.Missing));
        Assert.Equal(2, other.Reads);
    }

    /// <summary>A step's own work, its stream of five lines copied by a session's first answer before: the work, where the step is handed what it reads, and the copy.</summary>
    private async Task<(AgentContinuationWork Work, string Handed, string Copy)> AnsweredOnceAsync()
    {
        var step = Directory.CreateDirectory(_temp.Combine("chain", "think")).FullName;
        File.WriteAllText(Path.Combine(step, StoredStream.FileName), string.Concat(new AgentEvent[] { new RunStarted(1), new TurnStarted(1), new AssistantMessage("one", []), new AssistantMessage("two", []), new AssistantMessage("three", []) }
            .Select(@event => JsonSerializer.SerializeToNode(@event, typeof(AgentEvent), JsonStateFile.LineOptions)!.ToJsonString(JsonStateFile.LineOptions) + "\n")));
        var work = new AgentContinuationWork("think", [AgentContinuedStep.Read(Disk, "think", "think", "done", step)], [], [], CutOff: false);
        var handed = _temp.Combine("handed");
        var kept = AgentOwnRecord.None;
        _ = await new AgentContinuation(Disk, _harness.Output, TimeProvider.System).RenderOwnAsync(work, next => kept = next(kept), handed, step, Reads, Token);

        return (work, handed, Path.Combine(handed, AgentContinuation.CopiesFolder, StoredStream.FileName));
    }

    /// <summary>
    /// A file system on which the copy at <paramref name="path"/>, open to append to, is another by its path: gone from it
    /// (<paramref name="gone"/>), or with no line feed at its end once it was read through once. What would read it again for
    /// ever is ended by a failure of its own.
    /// </summary>
    private sealed class CopyChangedAsRead(IFileSystem inner, string path, bool gone) : PassThroughFileSystem(inner)
    {
        /// <summary>How many times the copy was opened by its path to read.</summary>
        public int Opens { get; private set; }

        /// <summary>How many reads of the open copy began at its start.</summary>
        public int Reads { get; private set; }

        public override Stream OpenRead(string other)
        {
            if (other != path)
            {
                return base.OpenRead(other);
            }

            Opens++;
            throw Opens == 1 ? new FileNotFoundException($"'{path}' is not there.", path) : new InvalidOperationException("the copy is opened by its path again and again");
        }

        public override IAppendFile OpenForAppend(string other)
            => other == path && !gone ? new Changing(base.OpenForAppend(other), this) : base.OpenForAppend(other);

        private sealed class Changing(IAppendFile file, CopyChangedAsRead of) : IAppendFile
        {
            public long Length => file.Length;

            public void ReadExactlyAt(long position, Span<byte> buffer)
            {
                of.Reads += position == 0 ? 1 : 0;

                if (of.Reads > 3)
                {
                    throw new InvalidOperationException("the copy is read again and again");
                }

                file.ReadExactlyAt(position, buffer);

                if (of.Reads > 1 && position + buffer.Length == file.Length)
                {
                    buffer[^1] = (byte)' ';
                }
            }

            public void TruncateTo(long length) => file.TruncateTo(length);

            public void AppendFlushed(ReadOnlySpan<byte> bytes) => file.AppendFlushed(bytes);

            public void Dispose() => file.Dispose();
        }
    }

    /// <summary>A file system that changes a file by <paramref name="act"/> once its length was first looked at, as another hand would.</summary>
    private sealed class ChangedAsItsLengthIsLookedAt(IFileSystem inner, string path, Action act) : PassThroughFileSystem(inner)
    {
        /// <summary>Whether the file was changed.</summary>
        public bool Acted { get; private set; }

        /// <summary>How many times the file was looked at.</summary>
        public int Looks { get; private set; }

        public override FileStanding? StandingOf(string other)
        {
            var standing = base.StandingOf(other);
            Looks += other == path ? 1 : 0;

            if (other == path && !Acted)
            {
                Acted = true;
                act();
            }

            return standing;
        }
    }

    /// <summary>A file system that says the length of each read of a file opened to append to.</summary>
    private sealed class ReadsCounted(IFileSystem inner) : PassThroughFileSystem(inner)
    {
        /// <summary>Each read's length, in order.</summary>
        public List<int> Reads { get; } = [];

        public override IAppendFile OpenForAppend(string path) => new Appending(base.OpenForAppend(path), Reads);

        private sealed class Appending(IAppendFile file, List<int> reads) : IAppendFile
        {
            public long Length => file.Length;

            public void ReadExactlyAt(long position, Span<byte> buffer)
            {
                reads.Add(buffer.Length);
                file.ReadExactlyAt(position, buffer);
            }

            public void TruncateTo(long length) => file.TruncateTo(length);

            public void AppendFlushed(ReadOnlySpan<byte> bytes) => file.AppendFlushed(bytes);

            public void Dispose() => file.Dispose();
        }
    }

    /// <summary>The real file system each step of a record is read through, as the builder's own is.</summary>
    private static PhysicalFileSystem Disk { get; } = new(FilePermissionsFactory.Create());

    /// <summary>The ground of a step given every capability, read among them: it reads the continuation record by its id.</summary>
    private AgentPolicyGround Reads => PolicyGrounds.Of(_temp.Path, [_temp.Path], [_temp.Path], [], [], []);

    /// <summary>
    /// A work of a hundred steps - each with its notes of 2,000 characters and its output - and five hundred paths changed:
    /// a record of many pages.
    /// </summary>
    private (AgentContinuationWork Work, List<string> Paths) AHundredSteps()
    {
        var steps = new List<AgentContinuedStep>();

        foreach (var each in Enumerable.Range(1, 100))
        {
            var directory = Directory.CreateDirectory(_temp.Combine("chain", $"items[{each}].implement")).FullName;
            File.WriteAllText(Path.Combine(directory, OrchestratorLayout.StepNotesFileName), $"notes of step {each}: " + new string((char)('a' + (each % 26)), 2_000));
            File.WriteAllText(Path.Combine(directory, "output.json"), $$"""{"step":{{each}}}""");
            steps.Add(AgentContinuedStep.Read(Disk, $"items[{each}].implement", $"items[{each}].implement", "done", directory));
        }

        var paths = Enumerable.Range(1, 500).Select(each => $"src/file{each}.cs").ToList();

        return (new AgentContinuationWork("items[1].implement", steps, paths, [], CutOff: false), paths);
    }

    /// <summary>Renders <paramref name="work"/> through the builder on the real file system, its record kept among the results of the step <c>new-step</c>.</summary>
    private Task<string> RenderAsync(AgentContinuationWork work, string workDirectory)
    {
        var builder = new AgentContinuation(Disk, _harness.Output, TimeProvider.System);

        return builder.RenderAsync(work, workDirectory, _temp.Combine("new-step"), Reads, Token);
    }

    /// <summary>A client that answers at once, remembering the run it was given.</summary>
    private sealed class Scripted : IAgentClient
    {
        public string Name => "scripted";

        public AgentClientCapabilities Capabilities { get; } = new(
            Streaming: true, Thinking: false, WritableWhileWorking: false, AgentConversationHandling.Handed, SchemaEnforcedOutput: false,
            AgentToolsOwner.Harness, AgentToolsOwner.Harness, ReportsCost: false, ["low"], ProviderType: "none", ToldModelBy: "the test");

        public AgentRun? Given { get; private set; }

        public Task<AgentRunResult> RunAsync(AgentRun run, IAgentEventSink events, CancellationToken cancellationToken)
        {
            Given = run;
            return Task.FromResult(new AgentRunResult(AgentRunStatus.Completed, FinalText: "done", Model: run.Model));
        }
    }
}
