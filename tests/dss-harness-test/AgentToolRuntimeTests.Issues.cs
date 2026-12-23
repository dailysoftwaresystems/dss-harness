using System.Globalization;
using System.Text.Json.Nodes;
using DssHarness.Core.Agents;
using DssHarness.Core.Agents.Runtime;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Results;
using NSubstitute;

namespace DssHarness.Tests;

/// <summary><c>search_issues</c> as an agent meets it: offered where the run gives it, answered by the run's look.</summary>
public sealed partial class AgentToolRuntimeTests
{
    /// <summary>
    /// search_issues is offered where the run gives the step a look at its issues, whatever the step's capabilities, and
    /// nowhere else; a call hands the look its text and answers with the lines the look gives, each masked, every one: a
    /// look that finds nothing says so - by its text where the call gave one - and an answer past a page is kept whole and
    /// given a page at a time by read_result. Red where the runtime runs no search_issues (AgentToolRuntime's dispatch).
    /// </summary>
    [Fact]
    public async Task SearchIssues_IsOfferedWhereTheRunGivesALook_AndAnswersItsLinesMaskedAndPaged()
    {
        var asked = new List<string?>();
        IReadOnlyList<string> held = [];
        Func<string?, CancellationToken, Task<IReadOnlyList<string>>> look = (text, _) =>
        {
            asked.Add(text);
            return Task.FromResult<IReadOnlyList<string>>(text is null ? held : [.. held.Where(line => line.Contains(text, StringComparison.OrdinalIgnoreCase))]);
        };
        var runtime = Open(mask: new Masking("s3cr3t-value", "***"), issues: look);

        Assert.Contains(AgentTools.SearchIssues, runtime.Tools.Select(tool => tool.Name));
        Assert.Contains(AgentTools.SearchIssues, Open(capabilities: [AgentCapability.Web], issues: look).Tools.Select(tool => tool.Name));
        Assert.DoesNotContain(AgentTools.SearchIssues, Open().Tools.Select(tool => tool.Name));

        // Nothing held: each empty answer says what was looked for, a secret in the text said as its mark.
        var none = await Call(runtime, AgentTools.SearchIssues, "none");
        var noneOf = await Call(runtime, AgentTools.SearchIssues, "none_of", ("text", "s3cr3t-value"));

        Assert.Equal((true, "the run holds no issue you may look up"), (none.Ok, none.Text));
        Assert.Equal((true, "no issue you may look up holds '***'"), (noneOf.Ok, noneOf.Text));
        Assert.Equal(new string?[] { null, "s3cr3t-value" }, asked);

        // A few lines: each given, masked, in the look's order.
        held = ["pe-1: listed - a hole near s3cr3t-value (src/Parser.cs)", "triage+2: being triaged - a slow build (src/Build.cs) [may join]"];
        var few = await Call(runtime, AgentTools.SearchIssues, "few");

        Assert.Equal((true, "pe-1: listed - a hole near *** (src/Parser.cs)\ntriage+2: being triaged - a slow build (src/Build.cs) [may join]"), (few.Ok, few.Text));
        Assert.Null(few.File);

        // More than a page: kept whole, masked, and given a page at a time by read_result.
        var filler = new string('w', 100);
        held = [.. Enumerable.Range(1, (KeptResults.Room / 120) + 5).Select(n => $"pe-{n.ToString(CultureInfo.InvariantCulture)}: listed - s3cr3t-value {filler} (src/Parser.cs)")];
        List<string> expected = [.. held.Select(line => line.Replace("s3cr3t-value", "***", StringComparison.Ordinal))];
        var many = await Call(runtime, AgentTools.SearchIssues, "many");

        Assert.True(many.Ok, many.Text);
        Assert.Equal(AgentCallRecords.ResultFile(_step, "many"), many.File);
        Assert.Equal(string.Join('\n', expected), File.ReadAllText(many.File!));

        var first = many.Text.Split('\n');
        var pages = int.Parse(first[0].Split(' ')[3], CultureInfo.InvariantCulture);
        List<string> given = [.. first.Skip(1)];

        Assert.Equal($"page 1 of {pages.ToString(CultureInfo.InvariantCulture)} · {expected.Count.ToString(CultureInfo.InvariantCulture)} results · ask read_result with id: 'many', page: 2 for the next · the whole is '{many.File}'", first[0]);
        Assert.InRange(pages, 2, int.MaxValue);

        for (var page = 2; page <= pages; page++)
        {
            given.AddRange((await Call(runtime, AgentTools.ReadResult, $"many_{page.ToString(CultureInfo.InvariantCulture)}", ("id", "many"), ("page", page))).Text.Split('\n').Skip(1));
        }

        Assert.Equal(expected, given);
    }

    /// <summary>
    /// file_issue, amend_issue and close_issue are offered a step that writes where the run gives it the issues the repository
    /// keeps, and nowhere else; each hands its typed fields over as they are, answers what came of it, masked, a refusal a
    /// failed call; and a call that holds a secret of the run is refused before it is made. Red where the runtime drops a
    /// field, or writes a secret into what the repository keeps.
    /// </summary>
    [Fact]
    public async Task TheIssueTools_HandTheirFieldsOver_AndRefuseASecret()
    {
        var kept = Substitute.For<IAgentIssues>();
        AgentIssueFields? filed = null;
        AgentIssueFields? changed = null;
        kept.FileAsync(Arg.Do<AgentIssueFields>(fields => filed = fields), Arg.Any<CancellationToken>()).Returns(new AgentIssueAnswer(true, "filed D-A-B-C near s3cr3t-value"));
        kept.AmendAsync("D-A-B-C", Arg.Do<AgentIssueFields>(fields => changed = fields), Arg.Any<CancellationToken>()).Returns(new AgentIssueAnswer(false, "D-A-B-C is not changed"));
        kept.CloseAsync("D-A-B-C", "fixed", "a test", Arg.Any<CancellationToken>()).Returns(new AgentIssueAnswer(true, "closed D-A-B-C"));
        var runtime = Open(mask: new Masking("s3cr3t-value", "***"), keptIssues: kept);
        string[] tools = [AgentTools.FileIssue, AgentTools.AmendIssue, AgentTools.CloseIssue];

        Assert.Equal(tools, runtime.Tools.Select(tool => tool.Name).Where(name => tools.Contains(name)));
        Assert.DoesNotContain(Open().Tools, tool => tools.Contains(tool.Name));
        Assert.DoesNotContain(Open(capabilities: [AgentCapability.Read], keptIssues: kept).Tools, tool => tools.Contains(tool.Name));

        var file = await Call(
            runtime,
            AgentTools.FileIssue,
            "file",
            ("title", "A thing is wrong"),
            ("problem", "why"),
            ("remaining", "what"),
            ("priority", "P1"),
            ("in_the_way", "it"),
            ("lifted_by", "that"),
            ("was_there_before", true),
            ("places", new JsonArray("src/a.cs")),
            ("relates_to", new JsonArray("D-X-Y-Z")));
        var amend = await Call(runtime, AgentTools.AmendIssue, "amend", ("id", "D-A-B-C"), ("problem", "more"), ("open_again", "it came back"));
        var close = await Call(runtime, AgentTools.CloseIssue, "close", ("id", "D-A-B-C"), ("done", "fixed"), ("shown_by", "a test"));
        var secret = await Call(runtime, AgentTools.CloseIssue, "secret", ("id", "D-A-B-C"), ("done", "the key s3cr3t-value works"), ("shown_by", "a test"));

        Assert.Equal((true, "filed D-A-B-C near ***"), (file.Ok, file.Text));
        Assert.Equal(("A thing is wrong", "why", "what", "P1", "it", "that", true), (filed!.Title, filed.Problem, filed.Remaining, filed.Priority, filed.InTheWay, filed.LiftedBy, filed.WasThereBefore));
        Assert.Equal(["src/a.cs"], filed.Places);
        Assert.Equal(["D-X-Y-Z"], filed.RelatesTo);
        Assert.Equal((false, "D-A-B-C is not changed"), (amend.Ok, amend.Text));
        Assert.Equal((null, "more", null, "it came back"), (changed!.Title, changed.Problem, changed.WasThereBefore, changed.OpenAgain));
        Assert.Equal((true, "closed D-A-B-C"), (close.Ok, close.Text));
        Assert.False(secret.Ok);
        Assert.Contains("the call holds a secret of this run's", secret.Text, StringComparison.Ordinal);
        await kept.Received(1).CloseAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    /// <summary>
    /// A step not given read that is given search_issues reads with read_result, as every step does, its own conversation's
    /// records alone: every page of its own call's answer - the first page's header naming the id it reads the rest by and
    /// no file, the runtime's places those of a step that reads none - and a message of its own conversation a compaction
    /// kept by the id the compaction names it by - built as the compaction builds it (StoredStream.MessageId) - while the
    /// records another conversation keeps in its own step directory beside this one - a call's whole result, a message its
    /// compaction kept, its continuation record and a file handed it - are each refused by its real id as nothing kept in
    /// this conversation. Red where read_result is offered by read alone (AgentTools.Offered), so the call of it is refused
    /// as a tool not given, where a step not given read is refused a message of its own conversation
    /// (KeptResults.ReadAsync), where a page names a file to a step that reads none (AgentToolRuntime's places), or where
    /// an id is looked for in a directory beside the conversation's own (KeptResults.FileOf).
    /// </summary>
    [Fact]
    public async Task AStepNotGivenRead_ReadsItsOwnConversationsRecords_AndRefusesAnothers()
    {
        var filler = new string('w', 100);
        IReadOnlyList<string> held = [.. Enumerable.Range(1, (KeptResults.Room / 120) + 5).Select(n => $"pe-{n.ToString(CultureInfo.InvariantCulture)}: listed - {filler} (src/Parser.cs)")];
        var runtime = Open(capabilities: [AgentCapability.Web], issues: (_, _) => Task.FromResult(held));

        Assert.Contains(AgentTools.ReadResult, runtime.Tools.Select(tool => tool.Name));

        var many = await Call(runtime, AgentTools.SearchIssues, "many");
        var pages = int.Parse(many.Text.Split('\n')[0].Split(' ')[3], CultureInfo.InvariantCulture);
        List<string> given = [.. many.Text.Split('\n').Skip(1)];

        Assert.Equal($"page 1 of {pages.ToString(CultureInfo.InvariantCulture)} · {held.Count.ToString(CultureInfo.InvariantCulture)} results · ask read_result with id: 'many', page: 2 for the next", many.Text.Split('\n')[0]);

        for (var page = 2; page <= pages; page++)
        {
            given.AddRange((await Call(runtime, AgentTools.ReadResult, $"many_{page.ToString(CultureInfo.InvariantCulture)}", ("id", "many"), ("page", page))).Text.Split('\n').Skip(1));
        }

        Assert.Equal(held, given);

        // A message of its own conversation, kept among its results as a compaction that names it keeps it, read by the id
        // the compaction names it by.
        _ = KeptResults.Of(new PhysicalFileSystem(DssHarness.Core.Platform.FilePermissionsFactory.Create()), _step).KeepMessage("a message of my own conversation");

        var own = await Call(runtime, AgentTools.ReadResult, "read_own", ("id", StoredStream.MessageId("a message of my own conversation")));

        Assert.Equal((true, "a message of my own conversation"), (own.Ok, own.Text));

        // Another conversation's records, each really kept in its own step directory beside this one - its call's whole
        // result, a message its compaction kept, its continuation record and a file handed it - and a call of none of the
        // conversations: nothing kept in this one.
        var disk = new PhysicalFileSystem(DssHarness.Core.Platform.FilePermissionsFactory.Create());
        var other = Path.Combine(Path.GetDirectoryName(_step)!, "other-step");
        var otherResults = KeptResults.Of(disk, other);
        var otherCall = AgentCallRecords.ResultFile(other, "toolu_of_another_conversation");
        var otherHanded = Path.Combine(other, "handed", "kept.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(otherCall)!);
        Directory.CreateDirectory(Path.GetDirectoryName(otherHanded)!);
        File.WriteAllText(otherCall, "another conversation's call result");
        File.WriteAllText(AgentCallRecords.ResultFile(other, KeptResults.ContinuationId), "another conversation's continuation record");
        File.WriteAllText(otherHanded, "a file handed another conversation");
        var otherMessage = otherResults.KeepMessage("a message of another conversation");
        var handedThere = KeptResults.Hand(disk, other, otherHanded);

        foreach (var id in new[] { otherMessage, "toolu_of_another_conversation", KeptResults.ContinuationId, handedThere })
        {
            Assert.NotNull(await otherResults.ReadAsync(id, 1, TestContext.Current.CancellationToken));
        }

        foreach (var id in new[] { otherMessage, "toolu_of_another_conversation", KeptResults.ContinuationId, handedThere, "toolu_of_no_conversation" })
        {
            var refused = await Call(runtime, AgentTools.ReadResult, $"read_{id}", ("id", id));

            Assert.Equal((false, KeptResults.NoneKept(id)), (refused.Ok, refused.Text));
        }
    }

    /// <summary>
    /// A conversation an earlier release's compaction began - its references kept nowhere - whose stored stream holds a
    /// whole line in its middle that is no event is read once: the first ask of a message not kept keeps every message
    /// before that line and keeps where the read stopped and why, so the message before it is read, and each ask of the one
    /// after it - asked twice - is told the stream's line and why from what was kept, the stream never opened again; and a
    /// step that reads no files is told the stream as its conversation's stored stream, never by the path of its step's
    /// directory, which it cannot open, nor by an id nothing gave it. Red where a read that stopped keeps nothing of it (KeptResults.Swept), so each ask
    /// reads the stream again; where what was kept is not read back (KeptResults.StoppedAt); or where the refusal names the
    /// file by its path (HandedPlaces.Unread).
    /// </summary>
    [Fact]
    public async Task AStreamWithADamagedLine_IsReadOnceForTheMessagesNotKept_AndEachAskIsToldItsLine_ByNoPathTheStepCannotOpen()
    {
        static string Line(AgentEvent one) => System.Text.Json.JsonSerializer.SerializeToNode(one, typeof(AgentEvent), JsonStateFile.LineOptions)!.ToJsonString(JsonStateFile.LineOptions);

        Directory.CreateDirectory(_step);
        var stream = Path.Combine(_step, StoredStream.FileName);
        File.WriteAllText(
            stream,
            string.Join(
                '\n',
                Line(new RunStarted(1)),
                Line(new TurnStarted(1)),
                Line(new AssistantMessage("a message before the damaged line", [])),
                "this line is no event",
                Line(new TurnStarted(2)),
                Line(new AssistantMessage("a message after the damaged line", []))) + "\n");

        // What the stream's reader says of the damaged line, as every reader of the stream says it.
        var unread = DssHarness.Core.Pages.TextUnread.Of(Assert.Throws<InvalidDataException>(() => StoredStream.Read(_harness.FileSystem, _step)))!;

        Assert.Equal((stream, (long?)4), (unread.File, unread.Line));

        var disk = new StreamReads(_harness.FileSystem, stream);
        var runtime = Open(capabilities: [AgentCapability.Web], fileSystem: disk);
        var before = await Call(runtime, AgentTools.ReadResult, "read_before", ("id", StoredStream.MessageId("a message before the damaged line")));

        Assert.Equal((true, "a message before the damaged line"), (before.Ok, before.Text));
        Assert.Equal(1, disk.Opens);

        var after = StoredStream.MessageId("a message after the damaged line");
        var told = $"the result of '{after}' does not read: {HandedPlaces.UnreadStream} line 4 {unread.Why.TrimEnd('.')}";

        foreach (var ask in new[] { "read_after", "read_after_again" })
        {
            var refused = await Call(runtime, AgentTools.ReadResult, ask, ("id", after));

            Assert.Equal((false, told), (refused.Ok, refused.Text));
            Assert.DoesNotContain(_step, refused.Text, StringComparison.Ordinal);
        }

        Assert.Equal(1, disk.Opens);
        Assert.Equal($"4\n{unread.Why}", File.ReadAllText(Path.Combine(_step, AgentCallRecords.ToolResultsDirectoryName, KeptResults.StreamKeptFileName)));
    }

    /// <summary>
    /// A result longer than a page whose pages cannot be kept - the step's graph-pages/ a place the system denies its
    /// writes - is given all the same, its header saying they could not be kept and why by what failed it, never in the
    /// system's words, which name the kept file's path: no step is told a path of its conversation's records through a
    /// store's failure, in read_result's header or in a continuation record a page is replayed into. Red where the store
    /// says why in the system's words (KeptAnswers.FailureSaid).
    /// </summary>
    [Fact]
    public async Task AResultWhosePagesCannotBeKept_SaysWhyByWhatFailedIt_NeverByTheKeptFilesPath()
    {
        var result = AgentCallRecords.ResultFile(_step, "call_long");
        var pages = Path.Combine(_step, DssHarness.Core.Orchestration.OrchestratorLayout.StepPagesDirectoryName);
        Directory.CreateDirectory(Path.GetDirectoryName(result)!);
        File.WriteAllText(result, string.Concat(Enumerable.Range(1, 20_000).Select(line => $"line {line} of a long answer\n")));
        var runtime = Open(capabilities: [AgentCapability.Web], fileSystem: new DeniedUnder(_harness.FileSystem, pages));

        var first = await Call(runtime, AgentTools.ReadResult, "read_long", ("id", "call_long"));

        Assert.True(first.Ok, first.Text);
        Assert.Contains(DssHarness.Core.Pages.TextPages.Unkept("the system denied writing the file they are kept in"), first.Text, StringComparison.Ordinal);
        Assert.DoesNotContain(_step, first.Text, StringComparison.Ordinal);
    }

    /// <summary>
    /// A kept result its reader refuses in words of its own - which name the result file's path, one of the conversation's
    /// records - is refused by read_result in the one shape of a file that does not read, naming its file as the step is
    /// told where a file is - here, a step that reads no file there, by the id it is read by - and why: refused by its
    /// reader, never in the reader's words, so no step is told a path of its records through a reader's refusal. Red where
    /// read_result says such a refusal naming no file (KeptResults.ReadAsync, TextUnread.Of(Exception, string)), or in its
    /// reader's words.
    /// </summary>
    [Fact]
    public async Task AResultItsReaderRefusesInItsOwnWords_IsRefusedNamingItsFile_NeverInItsWords()
    {
        var result = AgentCallRecords.ResultFile(_step, "call_damaged");
        Directory.CreateDirectory(Path.GetDirectoryName(result)!);
        File.WriteAllText(result, "a line of a kept answer\n");
        var runtime = Open(capabilities: [AgentCapability.Web], fileSystem: new ReaderRefuses(_harness.FileSystem, result));

        var refused = await Call(runtime, AgentTools.ReadResult, "read_damaged", ("id", "call_damaged"));

        Assert.Equal(
            (false, $"the result of 'call_damaged' does not read: 'call_damaged' does not read: {DssHarness.Core.Pages.TextUnread.ReaderRefused}"),
            (refused.Ok, refused.Text));
        Assert.DoesNotContain(_step, refused.Text, StringComparison.Ordinal);
    }

    /// <summary>
    /// A message an earlier release's compaction named and kept none of, asked of a stored stream its reader refuses in words
    /// of its own as the one read of the stream sweeps it, is refused by read_result in the one shape of a file that does
    /// not read, naming the stream as the step is told where a file is and why - refused by its reader, never in the
    /// reader's words, which name the stream's path. Red where the sweep lets a reader's refusal of no shape through
    /// (KeptResults.Swept), which read_result then cannot say.
    /// </summary>
    [Fact]
    public async Task AStreamItsReaderRefusesInItsOwnWords_AsAMessageIsSweptFromIt_IsRefusedNamingIt_NeverInItsWords()
    {
        var stream = Path.Combine(_step, StoredStream.FileName);
        Directory.CreateDirectory(_step);
        File.WriteAllText(stream, "a line its reader refuses\n");
        var runtime = Open(capabilities: [AgentCapability.Web], fileSystem: new ReaderRefuses(_harness.FileSystem, stream));
        var id = StoredStream.MessageId("a message the stream holds");

        var refused = await Call(runtime, AgentTools.ReadResult, "read_swept", ("id", id));

        Assert.Equal(
            (false, $"the result of '{id}' does not read: {HandedPlaces.UnreadStream} does not read: {DssHarness.Core.Pages.TextUnread.ReaderRefused}"),
            (refused.Ok, refused.Text));
        Assert.DoesNotContain(_step, refused.Text, StringComparison.Ordinal);
    }

    /// <summary>
    /// A stored stream its reader refuses is read once in the conversation's life, as every outcome of its one read is: the
    /// refusal is kept with what the read came to, so a later ask of a message - the same, or another the stream would hold
    /// - is told the same refusal from what was kept, and the stream is never opened again. Red where the read's outcome is
    /// kept only where it read the stream or stopped at a line (KeptResults.Swept), so every ask reads the whole stream
    /// again.
    /// </summary>
    [Fact]
    public async Task AStreamItsReaderRefuses_IsReadOnce_AndEveryLaterAskIsToldItsRefusalFromWhatWasKept()
    {
        var stream = Path.Combine(_step, StoredStream.FileName);
        Directory.CreateDirectory(_step);
        File.WriteAllText(stream, "a line its reader refuses\n");
        var disk = new StreamReads(new ReaderRefuses(_harness.FileSystem, stream), stream);
        var runtime = Open(capabilities: [AgentCapability.Web], fileSystem: disk);
        var first = StoredStream.MessageId("a message the stream holds");
        var other = StoredStream.MessageId("another message");

        var refused = await Call(runtime, AgentTools.ReadResult, "read_swept", ("id", first));
        var again = await Call(runtime, AgentTools.ReadResult, "read_again", ("id", first));
        var another = await Call(runtime, AgentTools.ReadResult, "read_other", ("id", other));

        var said = $"{HandedPlaces.UnreadStream} does not read: {DssHarness.Core.Pages.TextUnread.ReaderRefused}";
        Assert.Equal((false, $"the result of '{first}' does not read: {said}"), (refused.Ok, refused.Text));
        Assert.Equal((false, $"the result of '{first}' does not read: {said}"), (again.Ok, again.Text));
        Assert.Equal((false, $"the result of '{other}' does not read: {said}"), (another.Ok, another.Text));
        Assert.Equal(1, disk.Opens);
    }

    /// <summary>
    /// A message an earlier release's compaction named and kept none of, asked where the system denies the conversation's
    /// results its writes, is told as what it is: the call ran and was cut before its end, for keeping the stream's messages
    /// failed - a message of it, and what the read of it came to. Red where either write of the sweep is said as a failed read of
    /// what is kept (KeptResults.Swept, AgentToolRuntime's ReadResultAsync), or in the system's words.
    /// </summary>
    [Fact]
    public async Task AMessageSweptFromTheStream_ThatCannotBeKept_IsToldAsAFailedWrite()
    {
        Directory.CreateDirectory(_step);
        var runtime = Open(capabilities: [AgentCapability.Web], fileSystem: new DeniedUnder(_harness.FileSystem, Path.Combine(_step, AgentCallRecords.ToolResultsDirectoryName)));
        var id = StoredStream.MessageId("a message the stream holds");

        // A message swept that cannot be kept, and - the stream holding none - what its one read came to.
        foreach (var (ask, stream) in new[]
        {
            ("read_swept", System.Text.Json.JsonSerializer.SerializeToNode(new AssistantMessage("a message the stream holds", []), typeof(AgentEvent), JsonStateFile.LineOptions)!.ToJsonString(JsonStateFile.LineOptions) + "\n"),
            ("read_none", string.Empty),
        })
        {
            File.WriteAllText(Path.Combine(_step, StoredStream.FileName), stream);

            var refused = await Call(runtime, AgentTools.ReadResult, ask, ("id", id));

            Assert.Equal((false, $"{AgentTools.ReadResult} ran and was cut before its end, and its answer is lost: the system denied keeping the messages of the stored stream"), (refused.Ok, refused.Text));
        }
    }

    /// <summary>
    /// What a failed write of the conversation's records leaves behind - its temporary held, so it cannot be removed - is said
    /// for a person by its path, for the call is told none: of a long answer held whole, and of a message swept from the
    /// stored stream. Red where either caller drops it (AgentToolRuntime's LeftAsync, in KeptAsync and in KeptCallAsync).
    /// </summary>
    [Fact]
    public async Task WhatAFailedWriteOfTheRecordsLeft_IsSaidForAPerson_AndTheCallToldNoPath()
    {
        var message = StoredStream.MessageId("a message the stream holds");
        Directory.CreateDirectory(_step);
        File.WriteAllText(
            Path.Combine(_step, StoredStream.FileName),
            System.Text.Json.JsonSerializer.SerializeToNode(new AssistantMessage("a message the stream holds", []), typeof(AgentEvent), JsonStateFile.LineOptions)!.ToJsonString(JsonStateFile.LineOptions) + "\n");
        var held = new HeldUnder(_harness.FileSystem, Path.Combine(_step, AgentCallRecords.ToolResultsDirectoryName));
        var runtime = Open(capabilities: [AgentCapability.Web], fileSystem: held);
        var code = $"(code 0x{new IOException().HResult:X8})";

        var whole = await Call(runtime, AgentTools.ReadResult, "whole", ("id", new string('n', KeptResults.Room + 1)));
        var left = held.Begun!;
        var swept = await Call(runtime, AgentTools.ReadResult, "swept", ("id", message));

        Assert.Equal((false, $"{AgentTools.ReadResult} ran and did not do what it was asked, and its answer is lost: the file system failed keeping its answer {code}"), (whole.Ok, whole.Text));
        Assert.Equal((false, $"{AgentTools.ReadResult} ran and was cut before its end, and its answer is lost: the file system failed keeping the messages of the stored stream {code}"), (swept.Ok, swept.Text));
        Assert.Equal(
            [Said(left, AgentCallRecords.ResultFile(_step, "whole")), Said(held.Begun!, AgentCallRecords.ResultFile(_step, message))],
            _events.All.OfType<Notice>());

        static Notice Said(string begun, string file)
            => new($"what this conversation keeps was not all written, and '{begun}', the temporary copy made for '{file}', could not be removed: it is held") { SaysLeft = true };
    }

    /// <summary>
    /// A call whose own answer, longer than a page, cannot be kept is a failed call told what failed keeping it, naming no
    /// path: an answer held whole as it is made - a refusal naming a long id - and one written a line at a time, a file
    /// viewed whole among them. Red where the first ends the run or is said in the system's words
    /// (AgentToolRuntime.KeptAsync), or the second says them (ResultLines.UnkeptAsync).
    /// </summary>
    [Fact]
    public async Task ACallWhoseLongAnswerCannotBeKept_IsToldWhatFailedIt_NeverByItsFilesPath()
    {
        var results = Path.Combine(_step, AgentCallRecords.ToolResultsDirectoryName);
        File.WriteAllText(Path.Combine(_extra, "kept.log"), "one\n");
        var stack = Enumerable.Range(1, 2_000).Select(at => new StackFrame($"at Suite.Step{at.ToString(CultureInfo.InvariantCulture)}()", "src/Suite.cs", at, InTree: true)).ToList();
        var id = KeptResults.HandDigest(_harness.FileSystem, _step, Path.Combine(_extra, "kept.log"), ResultDigest.Of([], [new TestFailure("trx", "Suite.Fails", Message: "expected 1, got 2", Stack: stack)], []));
        var runtime = Open(capabilities: [AgentCapability.Web], fileSystem: new DeniedUnder(_harness.FileSystem, results));
        var none = new string('n', KeptResults.Room + 1);

        var held = await Call(runtime, AgentTools.ReadResult, "held", ("id", none));
        var written = await Call(runtime, AgentTools.ReadResult, "written", ("id", id), ("item", "f1"));

        Assert.Equal((false, $"{AgentTools.ReadResult} ran and did not do what it was asked, and its answer is lost: the system denied keeping its answer"), (held.Ok, held.Text));
        Assert.Equal((false, $"{AgentTools.ReadResult} ran and was cut before its end, and its answer is lost: the system denied keeping its answer"), (written.Ok, written.Text));
    }

    /// <summary>
    /// A call that ran and whose long answer cannot be kept is told that it ran and whether it did what it was asked, then
    /// why its answer is lost, so a runner that passed is never run again for its words. Red where it is told as a call that
    /// failed alone (AgentToolRuntime.KeptAsync).
    /// </summary>
    [Theory]
    [InlineData(true, "did what it was asked")]
    [InlineData(false, "did not do what it was asked")]
    public async Task ARunnersCallWhoseLongAnswerCannotBeKept_IsToldItRan_AndHowItEnded(bool passed, string how)
    {
        var ran = 0;
        var legs = new AgentLegs
        {
            RunRunner = (_, _) =>
            {
                ran++;
                return Task.FromResult(new AgentLegRun(new JsonObject { ["passed"] = passed, ["summary"] = new string('s', KeptResults.Room + 1) }, Refusal: null));
            },
            Runners = ["bench"],
        };
        var runtime = Open(legs: legs, fileSystem: new DeniedUnder(_harness.FileSystem, Path.Combine(_step, AgentCallRecords.ToolResultsDirectoryName)));

        var told = await Call(runtime, AgentLegCalls.RunRunnerToolName, "bench", ("runner", "bench"));

        Assert.Equal(1, ran);
        Assert.Equal(
            (false, true, $"{AgentLegCalls.RunRunnerToolName} ran and {how}, and its answer is lost: the system denied keeping its answer"),
            (told.Ok, told.Ran, told.Text));
    }

    /// <summary>
    /// A leg tool's call whose own record cannot be kept is told that it ran and whether it did what it was asked, then that
    /// its answer is lost and why, naming no path: of a runner's, a build's, a list of tests' and a measurement's alike. Red
    /// where the write's failure goes to the one answer of every tool's fault, in the system's words, which name the record's
    /// path (AgentToolRuntime's UnrecordedAsync).
    /// </summary>
    [Fact]
    public async Task ALegToolsCallWhoseRecordCannotBeKept_IsToldItRan_AndWhy_NeverByTheRecordsPath()
    {
        static Task<AgentLegRun> Ran(bool passed) => Task.FromResult(new AgentLegRun(new JsonObject { ["passed"] = passed }, Refusal: null));

        var legs = new AgentLegs
        {
            RunRunner = (_, _) => Ran(passed: true),
            Build = (_, _) => Ran(passed: false),
            Measure = (_, _) => Task.FromResult(new AgentMeasureAnswer(Measured: true, Passed: true, "passed", Detail: null, Reason: null)),
            ListTests = (call, _) => Task.FromResult(call.Leg == "native" ? new AgentTestListing([], Reason: null) : AgentTestListing.Refused("it lists none")),
            Runners = ["bench"],
        };
        var runtime = Open(legs: legs, fileSystem: new DeniedUnder(_harness.FileSystem, _step));
        const string Why = "and its answer is lost: the system denied keeping the call's record";

        var ran = await Call(runtime, AgentLegCalls.RunRunnerToolName, "bench", ("runner", "bench"));
        var built = await Call(runtime, AgentLegCalls.BuildToolName, "built", ("legs", new[] { "native" }));
        var measured = await Call(runtime, AgentMeasureSupport.ToolName, "measured", ("leg", "native"), ("cell", "the cell"));
        var listed = await Call(runtime, AgentLegCalls.ListTestsToolName, "listed", ("leg", "native"));
        var unlisted = await Call(runtime, AgentLegCalls.ListTestsToolName, "unlisted", ("leg", "other"));

        Assert.Equal((false, true, $"{AgentLegCalls.RunRunnerToolName} ran and did what it was asked, {Why}"), (ran.Ok, ran.Ran, ran.Text));
        Assert.Equal((false, true, $"{AgentLegCalls.BuildToolName} ran and did not do what it was asked, {Why}"), (built.Ok, built.Ran, built.Text));
        Assert.Equal((false, true, $"{AgentMeasureSupport.ToolName} ran and did what it was asked, {Why}"), (measured.Ok, measured.Ran, measured.Text));
        Assert.Equal((false, true, $"{AgentLegCalls.ListTestsToolName} ran and did what it was asked, {Why}"), (listed.Ok, listed.Ran, listed.Text));
        Assert.Equal((false, true, $"{AgentLegCalls.ListTestsToolName} ran and did not do what it was asked, {Why}"), (unlisted.Ok, unlisted.Ran, unlisted.Text));
    }

    /// <summary>
    /// A call whose long answer was kept whole, a line at a time, and whose file the system denies as its first page is read
    /// back is told that it ran, that its answer stands and why it is not given - the file named by the call's id, never in
    /// the system's words, which name its path - and the id gives it once the file reads. Red where the page's failure is
    /// raised in the system's words (KeptResults.PageAsync), or goes to the one answer of every tool's fault
    /// (AgentToolRuntime's FirstPageAsync).
    /// </summary>
    [Fact]
    public async Task ACallWhoseKeptAnswerCannotBeReadBack_IsToldItStands_AndWhy_NeverByItsFilesPath()
    {
        var stack = Enumerable.Range(1, 2_000).Select(at => new StackFrame($"at Suite.Step{at.ToString(CultureInfo.InvariantCulture)}()", "src/Suite.cs", at, InTree: true)).ToList();
        var id = KeptResults.HandDigest(_harness.FileSystem, _step, log: null, ResultDigest.Of([], [new TestFailure("trx", "Suite.Fails", Message: "expected 1, got 2", Stack: stack)], []));
        var denied = Open(capabilities: [AgentCapability.Web], fileSystem: new DeniedRead(_harness.FileSystem, AgentCallRecords.ResultFile(_step, "long")));

        var told = await Call(denied, AgentTools.ReadResult, "long", ("id", id), ("item", "f1"));

        Assert.Equal(
            (false, true, $"{AgentTools.ReadResult} ran and did what it was asked, and its answer, kept whole, is not given: 'long' does not read: the system denied reading it; {AgentTools.ReadResult} with id 'long' gives it once it reads"),
            (told.Ok, told.Ran, told.Text));

        var read = await Call(Open(capabilities: [AgentCapability.Web]), AgentTools.ReadResult, "again", ("id", "long"));

        Assert.True(read.Ok, read.Text);
        Assert.Contains("Suite.Fails", read.Text, StringComparison.Ordinal);
    }

    /// <summary>
    /// A tool that writes its answer a line at a time and whose answer cannot be kept is told that it ran and was cut before its
    /// end, and why, naming no path: a page fetched from the web, and a verb of the harness's own read. Red where the
    /// failure is told as the tool's own (AgentToolRuntime's KeptCallAsync).
    /// </summary>
    [Fact]
    public async Task ATrickledAnswerThatCannotBeKept_IsToldItsToolRan_AndWasCut()
    {
        var page = string.Concat(Enumerable.Repeat("a line of a long answer\n", (KeptResults.Room / 8) + 2));
        var file = Path.Combine(_extra, "long.txt");
        File.WriteAllText(file, page);

        // A child that writes the file, the verb's words no part of what it does.
        IReadOnlyList<string> prefix = OperatingSystem.IsWindows() ? ["/c", "type", file, "&rem"] : ["-c", "cat \"$0\"", file];
        var runtime = Open(
            endpoint: new WebEndpoint(_ => WebEndpoint.Page(page, "text/plain")),
            self: () => (OperatingSystem.IsWindows() ? "cmd" : "sh", prefix),
            fileSystem: new DeniedUnder(_harness.FileSystem, Path.Combine(_step, AgentCallRecords.ToolResultsDirectoryName)));

        var fetched = await Call(runtime, AgentTools.WebFetch, "fetched", ("url", "https://example.com/"));
        var read = await Call(runtime, AgentTools.HarnessRead, "read", ("verb", "help"));

        foreach (var (tool, told) in new[] { (AgentTools.WebFetch, fetched), (AgentTools.HarnessRead, read) })
        {
            Assert.Equal((false, true, $"{tool} ran and was cut before its end, and its answer is lost: the system denied keeping its answer"), (told.Ok, told.Ran, told.Text));
        }
    }

    /// <summary>
    /// A search whose answer cannot be kept - its file begun held, so it cannot be removed - ends at the hit that met the
    /// failure and says the file it left once, however many files have hits after it, its call told that it ran and was cut. Red where a search takes the failure of
    /// whoever is handed a hit for the searched file's own and goes on (AgentSearchCount.Handing), or where each raise of one
    /// answer's failure says what it left again (ResultLines.UnkeptAsync).
    /// </summary>
    [Fact]
    public async Task ASearchWhoseAnswerCannotBeKept_EndsThere_AndSaysWhatItLeftOnce()
    {
        var hits = string.Concat(Enumerable.Range(0, (KeptResults.Room / 8) + 2 + 512).Select(at => $"hit {at.ToString("D8", CultureInfo.InvariantCulture)}\n"));
        var searched = Directory.CreateDirectory(Path.Combine(_worktree, "searched")).FullName;

        foreach (var name in new[] { "a.txt", "b.txt", "c.txt" })
        {
            File.WriteAllText(Path.Combine(searched, name), hits);
        }

        var held = new HeldUnder(_harness.FileSystem, Path.Combine(_step, AgentCallRecords.ToolResultsDirectoryName));
        var told = await Call(Open(fileSystem: held), AgentTools.SearchFiles, "hits", ("pattern", "hit"), ("path", "searched"));
        var file = AgentCallRecords.ResultFile(_step, "hits");

        Assert.Equal((false, $"{AgentTools.SearchFiles} ran and was cut before its end, and its answer is lost: the file system failed keeping its answer (code 0x{new IOException().HResult:X8})"), (told.Ok, told.Text));
        Assert.Equal(
            [new Notice($"the answer written into '{file}' could not be kept, and '{held.Begun}', the temporary copy made for '{file}', could not be removed: it is held") { SaysLeft = true }],
            _events.All.OfType<Notice>());

        // What is raised by whoever is handed a hit ends the search as it came, at the first.
        var failed = new IOException("the taker's own");
        var taken = 0;
        var raised = await Assert.ThrowsAsync<IOException>(() => new AgentFiles(_harness.GitClient, _harness.FileSystem).SearchAsync(
            searched,
            _ => true,
            take: null,
            context: 0,
            _ => true,
            _ => true,
            (_, _) =>
            {
                taken++;
                throw failed;
            },
            read: null,
            TestContext.Current.CancellationToken));

        Assert.Same(failed, raised);
        Assert.Equal(1, taken);
    }

    /// <summary>
    /// A page of a handed log gone since is refused as there no more, as an item's lines of it are - never as an id nothing
    /// is kept for, which the id of an entry the conversation was handed is not; and both refusals name it by the id it was
    /// asked by, the entry's own, no other id made for them. Red where it answers none kept (KeptResults.ReadAsync), or where a
    /// refusal names the log by an id made of its path (HandedPlaces.Unread).
    /// </summary>
    [Fact]
    public async Task APageOfAHandedLogGoneSince_IsRefusedAsThereNoMore()
    {
        var log = Path.Combine(_extra, "gone.build.log");
        File.WriteAllText(log, "one\n");
        var digest = ResultDigest.Of([new Diagnostic("gcc", "error", null, "no x", "a.c", 3, Log: (1, 1))], [], []);
        var id = KeptResults.EntryId("build", "gone");
        KeptResults.HandEntry(_harness.FileSystem, _step, id, log, digest);
        File.Delete(log);
        var runtime = Open(capabilities: [AgentCapability.Web]);
        var results = Path.Combine(_step, AgentCallRecords.ToolResultsDirectoryName);
        string[] Kept() => [.. Directory.GetFiles(results).Select(file => Path.GetFileName(file)!).Order(StringComparer.Ordinal)];
        var before = Kept();

        var page = await Call(runtime, AgentTools.ReadResult, "gone", ("id", id));
        var item = await Call(runtime, AgentTools.ReadResult, "gone-item", ("id", id), ("item", "d1"));

        Assert.Equal((false, $"the result of '{id}' does not read: '{id}' is there no more"), (page.Ok, page.Text));
        Assert.Equal(
            (true, $"{digest.Item("d1")!.ToJsonString(AgentEnvelope.Written)}\nnot every line it was read from is given: '{id}' is there no more"),
            (item.Ok, item.Text));
        Assert.Equal(before, Kept());
    }

    /// <summary>A file system that denies every whole write of a file under one directory, the system's words naming its path, as a place the system denies does.</summary>
    private sealed class DeniedUnder(IFileSystem inner, string directory) : PassThroughFileSystem(inner)
    {
        public override void WriteAtomic(string path, Action<Stream> write, CancellationToken cancellationToken)
        {
            if (path.StartsWith(directory, StringComparison.Ordinal))
            {
                throw new UnauthorizedAccessException($"Access to the path '{path}' is denied.");
            }

            base.WriteAtomic(path, write, cancellationToken);
        }
    }

    /// <summary>A file system every whole write of which under one directory fails as on a full disk, its temporary held, so it cannot be removed: the last begun named.</summary>
    private sealed class HeldUnder(IFileSystem inner, string directory) : PassThroughFileSystem(inner)
    {
        /// <summary>The temporary begun last.</summary>
        public string? Begun { get; private set; }

        public override void WriteAtomic(string path, Action<Stream> write, CancellationToken cancellationToken)
        {
            if (!path.StartsWith(directory, StringComparison.Ordinal))
            {
                base.WriteAtomic(path, write, cancellationToken);
                return;
            }

            var full = new IOException("There is not enough space on the disk.");

            Begun = TemporaryBeside.For(path);
            TemporaryBeside.TakeBack(full, Begun, path, () => throw new IOException("it is held"));

            // Never reached: the temporary is held, so its take-back raises.
            throw full;
        }
    }

    /// <summary>A file system that counts the opens of one file to read: the step's stored stream.</summary>
    private sealed class StreamReads(IFileSystem inner, string stream) : PassThroughFileSystem(inner)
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
