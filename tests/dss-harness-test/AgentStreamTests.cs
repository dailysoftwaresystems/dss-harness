using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using DssHarness.Core.Agents;
using DssHarness.Core.Agents.Runtime;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Platform;
using DssHarness.Core.Repository;

namespace DssHarness.Tests;

/// <summary>
/// The stored stream: a step's transcript and there is no other - every event but the deltas, masked, one line each,
/// appended and on the disk per line, ending at its last whole event whatever killed its writer, and every line read
/// back as the event it was.
/// </summary>
public sealed class AgentStreamTests
{
    /// <summary>
    /// The events of a run are stored in the order they happened, each as one line of its own form - its kind, when,
    /// where it falls, and what it carries - with every secret masked.
    /// </summary>
    [Fact]
    public async Task TheEventsOfARun_AreStoredInOrder_Masked_OneLineEach()
    {
        using var temp = new TempDirectory();
        var stream = StoredStream.Open(Disk(), Step(temp), new Masking("s3cret", "***"));

        await stream.EmitAsync(new SessionStarted("fake", "model-x", "hash", ["Read"], [new AgentSkill("skill-a", ".harness-config/skills", "SKILL.md", "digest", "folder digest", "skills/skill-a")], HandedConversation: false, SessionId: "s1"));
        await stream.EmitAsync(new MessageSent("the key is s3cret", AgentMessageKind.FirstPrompt));
        await stream.EmitAsync(new AssistantMessage("done, holding s3cret", [new AgentToolCall("c1", "Read")]));
        await stream.EmitAsync(new RunFinished(AgentRunStatus.Completed));

        stream.Dispose();

        var lines = File.ReadAllLines(StreamFile(temp));

        Assert.Equal(["sessionStarted", "messageSent", "assistantMessage", "runFinished"], lines.Select(Kind));
        Assert.DoesNotContain("s3cret", File.ReadAllText(StreamFile(temp)), StringComparison.Ordinal);
        Assert.Equal("the key is ***", (string)JsonNode.Parse(lines[1])!["text"]!);
        Assert.Equal("done, holding ***", (string)JsonNode.Parse(lines[2])!["text"]!);
    }

    /// <summary>
    /// No delta is stored, and nothing a delta held is missing from the message that follows it: the whole message is
    /// the record, and the file stays readable.
    /// </summary>
    [Fact]
    public async Task NoDeltaIsStored_AndNothingADeltaHeldIsMissingFromTheMessageThatFollows()
    {
        using var temp = new TempDirectory();
        var stream = StoredStream.Open(Disk(), Step(temp), new Masking("s3cret", "***"));

        await stream.EmitAsync(new TextDelta("the ans"));
        await stream.EmitAsync(new TextDelta("wer is 42"));
        await stream.EmitAsync(new ThinkingDelta("thinking aloud"));
        await stream.EmitAsync(new ToolCallInputDelta("c1", "{\"path\":"));
        await stream.EmitAsync(new ToolCallProgressed("c1", "view_file", [new WorkUnderWay("searching", Unit: "file", Done: 1)]));
        await stream.EmitAsync(new AssistantMessage("the answer is 42", [new AgentToolCall("c1", "Read")], "thinking aloud"));
        await stream.EmitAsync(new ToolCallFinished("c1", Ok: true, TimeSpan.FromSeconds(2), "{\"path\": \"a.txt\"}", "the file's text", ResultFile: null));
        await stream.EmitAsync(new RunFinished(AgentRunStatus.Completed));

        stream.Dispose();

        var lines = File.ReadAllLines(StreamFile(temp));

        Assert.Equal(["assistantMessage", "toolCallFinished", "runFinished"], lines.Select(Kind));
        Assert.Equal("the answer is 42", (string)JsonNode.Parse(lines[0])!["text"]!);
        Assert.Equal("thinking aloud", (string)JsonNode.Parse(lines[0])!["thinking"]!);
        Assert.Equal("the file's text", (string)JsonNode.Parse(lines[1])!["result"]!);
    }

    /// <summary>
    /// A secret is masked wherever an event holds it: a string held directly in a list (an output repair's problems, the
    /// tools a launch was given), an object inside an object (the credential a launch names), and an object inside a list
    /// (a question the agent asks) - each to its exact masked value, and nothing else changed.
    /// </summary>
    [Fact]
    public async Task ASecretIsMasked_WhereverAnEventHoldsIt()
    {
        using var temp = new TempDirectory();
        var stream = StoredStream.Open(Disk(), Step(temp), new Masking("s3cret", "***"));

        await stream.EmitAsync(new OutputRepair(2, ["'answer' is s3cret, not a number", "'notes' is missing"]));
        await stream.EmitAsync(new SessionStarted(
            "fake",
            "model-x",
            "hash",
            ["Read", "s3cret-tool"],
            [],
            HandedConversation: false,
            Credential: new AgentCredentialSource(AgentCredentialSource.EnvironmentFile, "KEY_s3cret")));
        await stream.EmitAsync(new PersonAsked([new AgentQuestion("is s3cret the answer?", "s3cret is open", "the s3cret file", "the build", ["yes", "s3cret"], "yes", "s3cret is old")]));

        stream.Dispose();

        var lines = File.ReadAllLines(StreamFile(temp)).Select(line => JsonNode.Parse(line)!).ToList();

        Assert.Equal(["'answer' is ***, not a number", "'notes' is missing"], lines[0]["problems"]!.AsArray().Select(item => (string)item!));
        Assert.Equal(["Read", "***-tool"], lines[1]["tools"]!.AsArray().Select(item => (string)item!));
        Assert.Equal("{\"kind\":\"EnvFile\",\"variable\":\"KEY_***\"}", lines[1]["credential"]!.ToJsonString());
        Assert.Equal(
            "[{\"question\":\"is *** the answer?\",\"problem\":\"*** is open\",\"tried\":\"the *** file\",\"means\":\"the build\",\"options\":[\"yes\",\"***\"],\"recommended\":\"yes\",\"why\":\"*** is old\"}]",
            lines[2]["questions"]!.ToJsonString());
    }

    /// <summary>
    /// The masking goes all the way down whatever holds what, a list directly inside a list included - a shape no event
    /// holds today and the next one may: every string is masked, a member's name included, in its place, and every other value
    /// is left as it was.
    /// </summary>
    [Fact]
    public void TheMasking_GoesAllTheWayDown_AListInsideAListIncluded()
    {
        var node = JsonNode.Parse("""{"a":[["s3cret one",["deeper s3cret",7]],{"b":{"c":"s3cret"}}],"d":true,"the s3cret":{"s3cret":1},"e":null}""");

        var masked = StoredStream.Masked(node, new Masking("s3cret", "***"));

        Assert.Equal("""{"a":[["*** one",["deeper ***",7]],{"b":{"c":"***"}}],"d":true,"the ***":{"***":1},"e":null}""", masked!.ToJsonString());
    }

    /// <summary>
    /// A line is on the disk before the next event is taken: the file reads whole while its writer is still at work,
    /// which is what a kill leaves behind and what a stalled step's only evidence is.
    /// </summary>
    [Fact]
    public async Task ALineIsFlushedBeforeTheNextEventIsTaken_ReadsWholeWhileTheWriterWorks()
    {
        using var temp = new TempDirectory();
        var stream = StoredStream.Open(Disk(), Step(temp), new Masking("s3cret", "***"));

        await stream.EmitAsync(new MessageSent("one", AgentMessageKind.FirstPrompt));
        await stream.EmitAsync(new AssistantMessage("two", []));

        // A reader of a live stream stands beside its writer: it opens sharing what the writer holds.
        string[] whileOpen;

        using (var beside = new FileStream(StreamFile(temp), FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        using (var reading = new StreamReader(beside))
        {
            whileOpen = reading.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries);
        }

        stream.Dispose();

        Assert.Equal(["one", "two"], whileOpen.Select(line => (string)JsonNode.Parse(line)!["text"]!));
    }

    /// <summary>
    /// A writer killed mid-line leaves the file ending at its last whole event, and one opened again begins there: the
    /// torn line is taken back, whatever it held.
    /// </summary>
    [Fact]
    public async Task ATornLineIsTakenBackOnOpen_AndTheStreamGoesOnFromTheLastWholeEvent()
    {
        using var temp = new TempDirectory();
        var first = StoredStream.Open(Disk(), Step(temp), new Masking("s3cret", "***"));

        await first.EmitAsync(new MessageSent("one", AgentMessageKind.FirstPrompt));
        await first.EmitAsync(new AssistantMessage("two", []));

        first.Dispose();

        // What a kill leaves: a line begun and never ended.
        File.AppendAllText(StreamFile(temp), "{\"kind\": \"assistantMess");

        var again = StoredStream.Open(Disk(), Step(temp), new Masking("s3cret", "***"));

        await again.EmitAsync(new RunFinished(AgentRunStatus.Completed));

        again.Dispose();

        Assert.Equal(["messageSent", "assistantMessage", "runFinished"], File.ReadAllLines(StreamFile(temp)).Select(Kind));
    }

    /// <summary>
    /// Opening a long record reads it backwards from its end, a chunk at a time, only as far as its last whole line: a
    /// torn tail near the end costs one chunk, not the whole file, and a torn tail longer than a chunk is still taken
    /// back whole to the line before it.
    /// </summary>
    [Fact]
    public void OpeningALongRecord_ReadsBackwardsInChunks_OnlyAsFarAsItsLastWholeLine()
    {
        using var temp = new TempDirectory();
        var path = temp.Combine("long.jsonl");
        var line = new string('x', 999) + "\n";
        File.WriteAllText(path, string.Concat(Enumerable.Repeat(line, 1_000)) + "{\"torn\"");

        var counting = new CountingReads(Disk());

        new OpenedLog(counting, path).Dispose();

        Assert.Equal(1_000_000L, new FileInfo(path).Length);
        Assert.Equal(LogLines.ScanChunk, counting.BytesRead);

        // A torn tail three chunks long: read back past it chunk by chunk, to the end of the line before it.
        File.WriteAllText(path, line + new string('y', LogLines.ScanChunk * 3));
        var again = new CountingReads(Disk());

        new OpenedLog(again, path).Dispose();

        Assert.Equal(line, File.ReadAllText(path));
        Assert.Equal(line.Length + (LogLines.ScanChunk * 3), again.BytesRead);
    }

    /// <summary>
    /// A log's lines are read through a piece at a time, each whole and in its order however long: one longer than three
    /// pieces, and one whose characters a piece's end parts.
    /// </summary>
    [Fact]
    public void ALogsLines_AreReadThroughAPieceAtATime_EachWhole()
    {
        using var temp = new TempDirectory();
        string[] lines = ["first", new string('x', 200_001), new string('\u00e9', 100_000), "last"];

        using var log = AppendLog.Open(Disk(), temp.Combine("lines.jsonl"));

        foreach (var line in lines)
        {
            log.Append(line);
        }

        Assert.Equal(lines, log.Lines());
    }

    /// <summary>
    /// A line that holds a line break of its own is refused before anything is written: cut after the inner break by a
    /// kill, it would be taken back as half a record that looks whole. No writer here makes one, so the log's refusal is a
    /// guard against its writer's defect, raised as a value out of its range, which no tool tells its model as its fault.
    /// </summary>
    [Fact]
    public void ALineWithALineBreakOfItsOwn_IsRefused_AndNothingIsWritten()
    {
        using var temp = new TempDirectory();
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        var conversation = StoredConversation.Open(Disk(), layout.AgentSessionDirectory("a7", "conv1"), "the system prompt", "{\"tools\": []}");
        var file = Path.Combine(conversation.SessionDirectory, StoredConversation.ConversationFileName);

        conversation.Append(["{\"turn\": 1}"]);

        var broken = Assert.Throws<ArgumentOutOfRangeException>(() => conversation.Append(["{\"turn\":\n 2}"]));
        var returned = Assert.Throws<ArgumentOutOfRangeException>(() => conversation.Append(["{\"turn\":\r 3}"]));
        var unread = Assert.Throws<ArgumentException>(() => conversation.Append(["{\"turn\": 4}, {\"turn\": 5}"]));
        var empty = Assert.Throws<ArgumentException>(() => conversation.Append([]));

        conversation.Dispose();

        Assert.Equal($"A line of '{file}' holds a line break at character 9, and would be read back as two; nothing was written. (Parameter 'line')", broken.Message);
        Assert.Equal($"A line of '{file}' holds a line break at character 9, and would be read back as two; nothing was written. (Parameter 'line')", returned.Message);
        Assert.Equal("A message of the line is no JSON value of its own, and would be read back otherwise than it was given; nothing was written. (Parameter 'messages')", unread.Message);
        Assert.Equal("A line of a conversation holds one message at least. (Parameter 'messages')", empty.Message);
        Assert.Equal("[{\"turn\": 1}]\n", File.ReadAllText(file));
    }

    /// <summary>
    /// Every kind of event reads back as the event it was written as, with its members that may be absent left out and
    /// with them all set: a line is written without its null members and read back by options that refuse a member the
    /// type needs and the line leaves out, so a kind whose nullable member had no default would make its own lines
    /// unreadable. Every kind is built here from its own constructor, so a new kind is held to it without being named.
    /// </summary>
    [Fact]
    public async Task EveryKindOfEvent_ReadsBackAsItWasWritten_WithItsAbsentMembersAndWithThemSet()
    {
        var kinds = typeof(AgentEvent).GetCustomAttributes<JsonDerivedTypeAttribute>().ToList();

        // Every event there is is a kind the line's form names, and the kinds are the plan's table with the run's
        // beginning beside its end.
        Assert.Equal(
            kinds.Select(kind => kind.DerivedType).OrderBy(type => type.Name, StringComparer.Ordinal),
            typeof(AgentEvent).Assembly.GetTypes().Where(type => type.IsSubclassOf(typeof(AgentEvent)) && !type.IsAbstract).OrderBy(type => type.Name, StringComparer.Ordinal));
        Assert.Equal(
            ["sessionStarted", "messageSent", "messageTaken", "messagesDropped", "turnStarted", "turnFinished", "textDelta", "thinkingDelta", "assistantMessage",
                "toolCallStarted", "toolCallInputDelta", "toolCallProgressed", "toolCallFinished", "permissionDenied", "webRequested", "usageReported", "contextFill",
                "waitingToRetry", "turnRestarted", "fallbackStarted", "fallbackPassedOver", "launchLeft", "outputRepair", "outputCorrection", "compacted",
                "handoffAsked", "handoffAnswered", "personAsked", "personAnswered", "notice", "runStarted", "runFinished"],
            kinds.Select(kind => (string)kind.TypeDiscriminator!));

        using var temp = new TempDirectory();
        var stream = StoredStream.Open(Disk(), Step(temp), new Masking("s3cret", "***"));
        var stored = new List<(AgentEvent Event, Fill Fill)>();
        var shown = new List<(AgentEvent Event, Fill Fill, string Line)>();

        foreach (var fill in Enum.GetValues<Fill>())
        {
            foreach (var kind in kinds)
            {
                var @event = (AgentEvent)Sample(kind.DerivedType, fill)!;

                // A delta and a call's progress are never stored, and are read in the same form by whoever is shown it.
                if (@event is TextDelta or ThinkingDelta or ToolCallInputDelta or ToolCallProgressed)
                {
                    shown.Add((@event, fill, JsonSerializer.Serialize(@event, JsonStateFile.LineOptions)));
                }
                else
                {
                    await stream.EmitAsync(@event);
                    stored.Add((@event, fill));
                }
            }
        }

        stream.Dispose();

        var lines = File.ReadAllLines(StreamFile(temp));

        Assert.Equal(stored.Count, lines.Length);
        Assert.Equal(32 * 3, stored.Count + shown.Count);

        foreach (var (@event, fill, line) in stored.Zip(lines, (one, line) => (one.Event, one.Fill, line)).Concat(shown))
        {
            var read = JsonSerializer.Deserialize<AgentEvent>(line, JsonStateFile.LineOptions);

            Assert.IsType(@event.GetType(), read);
            Assert.Equal(line, JsonSerializer.Serialize(read, JsonStateFile.LineOptions));
            AssertWhole(line, fill);
        }
    }

    /// <summary>
    /// The result reads back as it was written to <c>result.json</c>, by the options it is written with: with its members
    /// that may be absent left out, with the objects that may be absent there and their own members left out, and with
    /// everything set - each model's part of the usage and the cost's two numbers among them.
    /// </summary>
    [Fact]
    public void TheResult_ReadsBackAsItWasWritten_WithItsAbsentMembersAndWithThemSet()
    {
        foreach (var fill in Enum.GetValues<Fill>())
        {
            var result = (AgentRunResult)Sample(typeof(AgentRunResult), fill)!;
            var text = JsonSerializer.Serialize(result, JsonStateFile.Options);

            var read = JsonSerializer.Deserialize<AgentRunResult>(text, JsonStateFile.Options);

            Assert.Equal(text, JsonSerializer.Serialize(read, JsonStateFile.Options));
            AssertWhole(text, fill);
        }
    }

    /// <summary>
    /// A null item is refused in every list an event or the result holds, read back by the options each was written
    /// with - through a line of the stored stream and through <c>result.json</c> - as it is in a list of the
    /// configuration: a record declares its lists read-only, and a refusal that reached only the concrete list would
    /// read a null back where every reader trusts there is none. Each list is found by its member's own type, a list
    /// within a list's item among them, so one added later is held to it without being named.
    /// </summary>
    [Fact]
    public void ANullItem_IsRefusedInEveryListALineOrTheResultHolds()
    {
        var refused = new List<string>();

        foreach (var kind in typeof(AgentEvent).GetCustomAttributes<JsonDerivedTypeAttribute>())
        {
            var line = JsonSerializer.SerializeToNode((AgentEvent)Sample(kind.DerivedType, Fill.Everything)!, JsonStateFile.LineOptions)!;

            foreach (var (path, broken) in WithANullItem(line, kind.DerivedType, (string)kind.TypeDiscriminator!))
            {
                var read = Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<AgentEvent>(broken, JsonStateFile.LineOptions));

                Assert.Equal("Item 1 of a list is null; a list in this file cannot contain null.", read.Message);
                refused.Add(path);
            }
        }

        var result = JsonSerializer.SerializeToNode((AgentRunResult)Sample(typeof(AgentRunResult), Fill.Everything)!, JsonStateFile.Options)!;

        foreach (var (path, broken) in WithANullItem(result, typeof(AgentRunResult), AgentRunner.ResultFileName))
        {
            var read = Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<AgentRunResult>(broken, JsonStateFile.Options));

            Assert.Equal("Item 1 of a list is null; a list in this file cannot contain null.", read.Message);
            refused.Add(path);
        }

        // Every list there is was found: a walk that found none would pass having held nothing.
        Assert.Equal(
            [
                "sessionStarted.tools", "sessionStarted.skills", "assistantMessage.calls", "toolCallProgressed.work", "outputRepair.problems", "outputCorrection.problems",
                "personAsked.questions", "personAsked.questions[0].options", "result.json.usage.perModel", "result.json.assumptions",
                "result.json.questions", "result.json.questions[0].options", "result.json.served", "result.json.files",
                "result.json.written", "result.json.keysRefused", "result.json.sessionFilesRemoved", "result.json.uncontained",
                "result.json.isolation.readable",
            ],
            refused);
    }

    /// <summary>
    /// Each model's part of a run's usage is written by its names and read back as it was: a pair the serializer cannot
    /// name is written as nothing at all, and the usage of every model that served would be lost.
    /// </summary>
    [Fact]
    public void EachModelsPartOfTheUsage_IsWrittenByName_AndReadsBack()
    {
        var usage = new AgentUsageReport(
            new AgentUsage(30, 12, 5, 2, 3, 1),
            [new AgentModelUsage("model-x", new AgentUsage(10, 4, 5, 2, 3, 1)), new AgentModelUsage("model-y", new AgentUsage(20, 8, 0, 0, 0, 0))]);

        var line = JsonSerializer.Serialize(usage, JsonStateFile.LineOptions);
        var read = JsonSerializer.Deserialize<AgentUsageReport>(line, JsonStateFile.LineOptions)!;

        Assert.Equal(
            """{"total":{"inputTokens":30,"outputTokens":12,"cacheReadTokens":5,"cacheWriteTokens":2,"cacheWrite1hTokens":3,"searches":1},"perModel":[{"model":"model-x","usage":{"inputTokens":10,"outputTokens":4,"cacheReadTokens":5,"cacheWriteTokens":2,"cacheWrite1hTokens":3,"searches":1}},{"model":"model-y","usage":{"inputTokens":20,"outputTokens":8,"cacheReadTokens":0,"cacheWriteTokens":0,"cacheWrite1hTokens":0,"searches":0}}]}""",
            line);
        Assert.Equal([new AgentModelUsage("model-x", new AgentUsage(10, 4, 5, 2, 3, 1)), new AgentModelUsage("model-y", new AgentUsage(20, 8, 0, 0, 0, 0))], read.PerModel);
    }

    /// <summary>
    /// The cost is written as the plan's <c>result.json</c> keeps it: the client's reported number and the counted one
    /// side by side, and a cost no price was there for written as the price that was missing - never as a zero. The
    /// run's cost is the reported one where there is one.
    /// </summary>
    [Fact]
    public void TheCost_IsWrittenReportedAndCountedSideBySide_AndAnUnknownOneNamesThePriceMissing()
    {
        var both = new AgentCost(Reported: 0.0183m, Counted: 0.0179m);
        var unknown = new AgentCost(Reported: 0.0183m, MissingPrice: "no price for 'glm-5.3' (agentProviders.zai.prices.perMillionTokens)");
        var counted = new AgentCost(Counted: 0.42m);

        Assert.Equal("""{"reported":0.0183,"counted":0.0179}""", JsonSerializer.Serialize(both, JsonStateFile.LineOptions));
        Assert.Equal(
            """{"reported":0.0183,"missingPrice":"no price for 'glm-5.3' (agentProviders.zai.prices.perMillionTokens)"}""",
            JsonSerializer.Serialize(unknown, JsonStateFile.LineOptions));
        Assert.Equal("""{"counted":0.42}""", JsonSerializer.Serialize(counted, JsonStateFile.LineOptions));

        Assert.Equal(0.0183m, both.Usd);
        Assert.Equal(0.42m, counted.Usd);
        Assert.Null(new AgentCost(MissingPrice: "no price for 'glm-5.3' (agentProviders.zai.prices.perMillionTokens)").Usd);
        Assert.Equal(both, JsonSerializer.Deserialize<AgentCost>("""{"reported":0.0183,"counted":0.0179}""", JsonStateFile.LineOptions));
    }

    /// <summary>
    /// A stored conversation hangs off the same seam: what it began with is written once, and whole - each file put in
    /// place in one step through the file system it was given - and its turns are appended whole, on the disk per line,
    /// and recovered to the last whole line after a kill.
    /// </summary>
    [Fact]
    public void AStoredConversation_HangsOffTheSameSeam()
    {
        using var temp = new TempDirectory();
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        var recording = new RecordingWrites(Disk());

        var begun = StoredConversation.Open(recording, layout.AgentSessionDirectory("a7", "conv1"), "the system prompt", "{\"tools\": []}");

        begun.Append(["{\"role\": \"user\", \"text\": \"one\"}", "{\"role\": \"assistant\", \"text\": \"two\"}"]);

        begun.Dispose();

        var directory = layout.AgentSessionDirectory("a7", "conv1");

        // Each written once, in one step: a file that is there is one written to its end.
        Assert.Equal([Path.Combine(directory, StoredConversation.SystemFileName), Path.Combine(directory, StoredConversation.ToolsFileName)], recording.Written);

        File.AppendAllText(Path.Combine(directory, StoredConversation.ConversationFileName), "[{\"role\": \"assista");

        var again = StoredConversation.Open(recording, layout.AgentSessionDirectory("a7", "conv1"), "a different prompt, not written", "{\"tools\": [\"not written\"]}");

        // What it holds is read back as it was written, each message byte for byte, and what it began with as it began.
        Assert.Equal(["{\"role\": \"user\", \"text\": \"one\"}", "{\"role\": \"assistant\", \"text\": \"two\"}"], again.Messages());
        Assert.Equal(("the system prompt", "{\"tools\": []}"), (again.SystemPrompt, again.Tools));

        again.Append(["{\"role\": \"user\", \"text\": \"three\"}"]);

        Assert.Equal(3, again.Messages().Count);

        again.Dispose();

        Assert.Equal(2, recording.Written.Count);
        Assert.Equal(
            ["[{\"role\": \"user\", \"text\": \"one\"},{\"role\": \"assistant\", \"text\": \"two\"}]", "[{\"role\": \"user\", \"text\": \"three\"}]"],
            File.ReadAllLines(Path.Combine(directory, StoredConversation.ConversationFileName)));
        Assert.Equal("the system prompt", File.ReadAllText(Path.Combine(directory, StoredConversation.SystemFileName)));
        Assert.Equal("{\"tools\": []}", File.ReadAllText(Path.Combine(directory, StoredConversation.ToolsFileName)));
    }

    /// <summary>
    /// A line of a conversation holds one message at least, each one JSON value of its own on one line: anything else is
    /// refused before a byte is written, and the conversation holds what it held.
    /// </summary>
    [Theory]
    [InlineData("none")]
    [InlineData("{\"role\": \"user\"")]
    [InlineData("{\"a\": 1}, {\"b\": 2}")]
    [InlineData(" {\"a\": 1}")]
    [InlineData("{\"a\":\n1}")]
    [InlineData("")]
    public void AMessageThatIsNoJsonValueOfItsOwnOnOneLine_IsRefused_AndNothingIsWritten(string message)
    {
        using var temp = new TempDirectory();
        var directory = Path.Combine(temp.Path, "conv1");
        var conversation = StoredConversation.Open(Disk(), directory, "the system prompt", "[]");
        conversation.Append(["{\"role\": \"user\"}"]);

        Assert.ThrowsAny<ArgumentException>(() => conversation.Append(message == "none" ? [] : ["{\"ok\": true}", message]));

        Assert.Equal(["{\"role\": \"user\"}"], conversation.Messages());
        conversation.Dispose();
        Assert.Equal(["[{\"role\": \"user\"}]"], File.ReadAllLines(Path.Combine(directory, StoredConversation.ConversationFileName)));
    }

    /// <summary>
    /// A stored line that is no array of messages was written by no writer of this tool's: opening the conversation is
    /// refused, and the conversation's file is let go of.
    /// </summary>
    [Theory]
    [InlineData("{\"role\": \"user\"}")]
    [InlineData("not json")]
    public void AStoredLineThatIsNoArrayOfMessages_RefusesTheOpen_AndLetsGoOfTheFile(string line)
    {
        using var temp = new TempDirectory();
        var directory = Path.Combine(temp.Path, "conv1");
        Directory.CreateDirectory(directory);
        var file = Path.Combine(directory, StoredConversation.ConversationFileName);
        File.WriteAllText(file, line + "\n");

        Assert.Throws<InvalidDataException>(() => StoredConversation.Open(Disk(), directory, "the system prompt", "[]"));

        Assert.Throws<InvalidDataException>(() => StoredConversation.Open(Disk(), directory, "the system prompt", "[]"));

        File.Delete(file);
    }

    /// <summary>How much of a sample is filled.</summary>
    private enum Fill
    {
        /// <summary>Every member set, those that may be absent among them.</summary>
        Everything,

        /// <summary>Every member that may be absent left out, save an object, which is there with its own left out.</summary>
        AbsentLeaves,

        /// <summary>Every member that may be absent left out, an object as much as a value.</summary>
        AbsentAll,
    }

    /// <summary>
    /// Where everything was set, the text holds no empty object and no empty list: a member written as nothing is one
    /// whose shape the serializer could not name, and lost what it held.
    /// </summary>
    private static void AssertWhole(string text, Fill fill)
    {
        if (fill == Fill.Everything)
        {
            Assert.DoesNotContain("{}", text, StringComparison.Ordinal);
            Assert.DoesNotContain("[]", text, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// A value of <paramref name="type"/>, built from its widest constructor and its settable members, every member that
    /// may be absent filled or left null as <paramref name="fill"/> says - but a member never written, which holds what
    /// is handed across a call alone and so is no part of what reads back.
    /// </summary>
    private static object? Sample(Type type, Fill fill)
    {
        if (type == typeof(string))
        {
            return "text";
        }

        if (Nullable.GetUnderlyingType(type) is { } underlying)
        {
            return fill == Fill.Everything ? Sample(underlying, fill) : null;
        }

        if (type.IsEnum)
        {
            return Enum.GetValues(type).Cast<object>().Last();
        }

        if (type == typeof(int))
        {
            return 3;
        }

        if (type == typeof(long))
        {
            return 4L;
        }

        if (type == typeof(bool))
        {
            return true;
        }

        if (type == typeof(decimal))
        {
            return 0.0183m;
        }

        if (type == typeof(TimeSpan))
        {
            return TimeSpan.FromSeconds(2.5);
        }

        if (type == typeof(DateTimeOffset))
        {
            return new DateTimeOffset(2026, 10, 18, 14, 40, 45, TimeSpan.Zero);
        }

        if (type == typeof(JsonObject))
        {
            return new JsonObject { ["member"] = "text" };
        }

        if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(IReadOnlyList<>))
        {
            var item = type.GetGenericArguments()[0];
            var list = Array.CreateInstance(item, 1);
            list.SetValue(Sample(item, fill), 0);
            return list;
        }

        if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(IReadOnlyDictionary<,>))
        {
            throw new InvalidOperationException($"No sample is made for '{type}': give the builder one.");
        }

        var nullability = new NullabilityInfoContext();
        var constructor = type.GetConstructors().OrderByDescending(one => one.GetParameters().Length).First();
        var arguments = constructor.GetParameters()
            .Select(parameter => Absent(nullability.Create(parameter).WriteState, parameter.ParameterType, fill) ? null : Sample(parameter.ParameterType, fill))
            .ToArray();
        var made = constructor.Invoke(arguments);

        foreach (var property in type.GetProperties().Where(property => property.SetMethod is { IsPublic: true }
            && property.GetCustomAttribute<JsonIgnoreAttribute>() is not { Condition: JsonIgnoreCondition.Always }
            && !constructor.GetParameters().Any(parameter => string.Equals(parameter.Name, property.Name, StringComparison.Ordinal))))
        {
            property.SetValue(made, Absent(nullability.Create(property).WriteState, property.PropertyType, fill) ? null : Sample(property.PropertyType, fill));
        }

        return made;
    }

    /// <summary>
    /// The document <paramref name="node"/> belongs to, written as a <paramref name="type"/> at <paramref name="path"/>,
    /// once for each list of items that are no value of their own that the type's members hold there: where the list
    /// is, and the whole document with a null item put at the list's end. A list's items, and an object a member holds,
    /// are walked by their own types.
    /// </summary>
    private static IEnumerable<(string Path, string Broken)> WithANullItem(JsonNode node, Type type, string path)
    {
        foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            var name = JsonNamingPolicy.CamelCase.ConvertName(property.Name);
            var at = $"{path}.{name}";

            if (node[name] is JsonArray list && ItemOf(property.PropertyType) is { IsValueType: false } item)
            {
                list.Add(null);
                yield return (at, node.Root.ToJsonString());
                list.RemoveAt(list.Count - 1);

                foreach (var (index, one) in list.Index())
                {
                    foreach (var within in one is JsonObject ? WithANullItem(one, item, $"{at}[{index}]") : [])
                    {
                        yield return within;
                    }
                }
            }
            else if (node[name] is JsonObject inner)
            {
                foreach (var within in WithANullItem(inner, Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType, at))
                {
                    yield return within;
                }
            }
        }
    }

    /// <summary>The item type of a sequence other than text, or <see langword="null"/> where the type is none.</summary>
    private static Type? ItemOf(Type type)
        => type == typeof(string)
            ? null
            : type.GetInterfaces().Append(type)
                .FirstOrDefault(one => one.IsGenericType && one.GetGenericTypeDefinition() == typeof(IEnumerable<>))?
                .GetGenericArguments()[0];

    /// <summary>Whether a member that may be absent is left null, as <paramref name="fill"/> says of its kind.</summary>
    private static bool Absent(NullabilityState state, Type type, Fill fill)
        => fill switch
        {
            Fill.Everything => false,
            Fill.AbsentAll => state == NullabilityState.Nullable,
            _ => state == NullabilityState.Nullable && (type == typeof(string) || type.IsValueType),
        };

    /// <summary>
    /// A step's stream the harness makes again between a reading's look at its id and its reading of the lines is never
    /// taken under the old id: read on from a kept place, the reading is refused as another log (the caller reads it from
    /// its start); read from its start, it is read again and its mark names the new id. Red where the id is asked after the
    /// lines alone, or before them alone (OrchestrationStore.ReadStepStreamFrom through LogId.Steady).
    /// </summary>
    [Fact]
    public async Task AStreamMadeAgainBetweenTheLookAtItsIdAndItsLines_IsNeverTakenUnderTheOldId()
    {
        using var temp = new TempDirectory();
        var files = new MadeAgainAtTheOpen(Disk(), StreamFile(temp));
        var store = new OrchestrationStore(files, new HarnessFactory().Output);

        await WrittenAsync(temp, "one", "two");
        var first = store.ReadStepStreamFrom(Step(temp), default);
        Assert.Equal(new LogId(File.ReadAllText(IdFile(temp))), first.Last!.Value.Log);
        await WrittenAsync(temp, "three");

        // Read on from the kept place: the id asked, the line at the place checked (the first open), and the stream made
        // again as its lines are opened (the second) - a line ending where the old one was read to, and more after it.
        files.Arm(2, () => MadeAgain(temp, "uno", "two", "four"));
        var on = Assert.Throws<LogCutException>(() => store.ReadStepStreamFrom(Step(temp), first.Whole, first.Last));
        Assert.Equal($"'{StreamFile(temp)}' is another log than the one read to byte {first.Whole.Bytes}: it was made again since.", on.Message);

        // Read from its start: the stream made again as its lines are opened, after the id was asked.
        files.Arm(1, () => MadeAgain(temp, "five"));
        var kept = new LogBytesKept();
        var anew = store.ReadStepStreamFrom(Step(temp), default, kept: kept);

        Assert.Equal(["five"], anew.Events.OfType<Notice>().Select(notice => notice.Text));
        Assert.Equal(new LogId(File.ReadAllText(IdFile(temp))), anew.Last!.Value.Log);
        Assert.Equal(File.ReadAllBytes(StreamFile(temp)), Held(kept));
    }

    /// <summary>
    /// A mark names the id its stream said as it was read - none counted as a value of its own - and is compared with the
    /// stream's exactly: a mark naming an id is refused against a stream that names none now (its id file gone, as an
    /// earlier release's rewrite leaves it), and a mark read where the stream named none against one that names an id now
    /// (made again by this build). Red where a mark that names none, or a stream that names none, is let through
    /// (LogLineMark.Same).
    /// </summary>
    [Fact]
    public async Task AMarkIsHeldToItsStreamsIdExactly_NoneAgainstAnIdRefusedEitherWay()
    {
        using var temp = new TempDirectory();
        var store = new OrchestrationStore(Disk(), new HarnessFactory().Output);

        await WrittenAsync(temp, "one");
        var named = store.ReadStepStreamFrom(Step(temp), default);
        File.Delete(IdFile(temp));

        var gone = Assert.Throws<LogCutException>(() => store.ReadStepStreamFrom(Step(temp), named.Whole, named.Last));
        Assert.Equal($"'{StreamFile(temp)}' is another log than the one read to byte {named.Whole.Bytes}: it was made again since.", gone.Message);

        var none = store.ReadStepStreamFrom(Step(temp), default);
        Assert.Equal(LogId.None, none.Last!.Value.Log);
        File.WriteAllText(IdFile(temp), EntryLogHead.NewLog());

        var shown = Assert.Throws<LogCutException>(() => store.ReadStepStreamFrom(Step(temp), none.Whole, none.Last));
        Assert.Equal($"'{StreamFile(temp)}' is another log than the one read to byte {none.Whole.Bytes}: it was made again since.", shown.Message);
    }

    /// <summary>
    /// What tells a stream that holds less than the place read to, and a reading past the start that names no mark, is the
    /// store's one reading of a stream from a place, which its readers lean on alone: the first is refused as cut by the
    /// mark's own check (LogLineMark.Check), the second as another log, for nothing tells it is the one read - each a
    /// LogCutException, on which a reader reads the stream from its start. Red where the check reads past the stream's end,
    /// or a reading with no mark is refused as a bad argument.
    /// </summary>
    [Fact]
    public async Task AStreamShorterThanThePlace_OrAPlaceWithNoMark_IsRefusedAsAnotherLogByTheOneReading()
    {
        using var temp = new TempDirectory();
        var store = new OrchestrationStore(Disk(), new HarnessFactory().Output);

        await WrittenAsync(temp, "one", "two");
        var read = store.ReadStepStreamFrom(Step(temp), default);

        var unmarked = Assert.Throws<LogCutException>(() => store.ReadStepStreamFrom(Step(temp), read.Whole));
        Assert.Equal($"The line of '{StreamFile(temp)}' that ends at byte {read.Whole.Bytes} is not the one read there: something other than its writer made it again.", unmarked.Message);

        var lines = File.ReadAllText(StreamFile(temp));
        File.WriteAllText(StreamFile(temp), lines[..(lines.IndexOf('\n', StringComparison.Ordinal) + 1)]);
        var holds = new FileInfo(StreamFile(temp)).Length;

        var cut = Assert.Throws<LogCutException>(() => store.ReadStepStreamFrom(Step(temp), read.Whole, read.Last));
        Assert.Equal($"'{StreamFile(temp)}' holds {holds} bytes, and its lines are said to go to byte {read.Whole.Bytes}: something cut it.", cut.Message);
    }

    /// <summary>
    /// A stream cut after it said how much it holds and before the line of the place read to is read is refused as cut, as
    /// one cut before it was opened is - a LogCutException, on which a reader reads the stream from its start - naming what
    /// the read was given. Red where the short read is raised as the raw end of the file, a failure to read the stream at
    /// all (LogLineMark.Check).
    /// </summary>
    [Fact]
    public async Task AStreamCutBetweenItsLengthAndItsLine_IsRefusedAsCut()
    {
        using var temp = new TempDirectory();

        await WrittenAsync(temp, "one", "two");
        var read = new OrchestrationStore(Disk(), new HarnessFactory().Output).ReadStepStreamFrom(Step(temp), default);
        var bytes = File.ReadAllBytes(StreamFile(temp));
        var left = read.Last!.Value.Start + 2;
        var store = new OrchestrationStore(new CutOnceLookedAt(Disk(), StreamFile(temp), bytes[..(int)left], bytes.Length), new HarnessFactory().Output);

        var cut = Assert.Throws<LogCutException>(() => store.ReadStepStreamFrom(Step(temp), read.Whole, read.Last));
        Assert.Equal($"'{StreamFile(temp)}' holds {left} bytes, and its lines are said to go to byte {read.Whole.Bytes}: something cut it.", cut.Message);
    }

    /// <summary>
    /// A stream that is not there, read from a place past its start, is cut - it holds no line that ends there - and its
    /// reader reads it from its start; read from its start it is none. It is said gone whether or not its id went with it, as
    /// its step's whole directory does. Red where a stream not there is answered as one with nothing new past the place
    /// (LogLineMark.Check), its reader keeping what it read of a stream gone, or where the id is held first, so one gone with
    /// its id is said made again (OrchestrationStore.ReadStepStreamFrom).
    /// </summary>
    /// <param name="withItsId">Whether the stream's id was removed with it.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AStreamNotThere_ReadFromAPlacePastItsStart_IsCut(bool withItsId)
    {
        using var temp = new TempDirectory();
        var store = new OrchestrationStore(Disk(), new HarnessFactory().Output);

        await WrittenAsync(temp, "one", "two");
        var read = store.ReadStepStreamFrom(Step(temp), default);
        File.Delete(StreamFile(temp));

        if (withItsId)
        {
            File.Delete(IdFile(temp));
        }

        var cut = Assert.Throws<LogCutException>(() => store.ReadStepStreamFrom(Step(temp), read.Whole, read.Last));
        Assert.Equal($"'{StreamFile(temp)}' holds 0 bytes, and its lines are said to go to byte {read.Whole.Bytes}: something cut it.", cut.Message);
        Assert.True(cut.Missing);

        var none = store.ReadStepStreamFrom(Step(temp), default);
        Assert.Equal((0, default(LogPlace), (LogLineMark?)null), (none.Events.Count, none.Whole, none.Last));
    }

    /// <summary>
    /// A stream the harness makes has its id written beside it before the stream is made - one ordered list of what the
    /// opening does - so no line of it is ever read under the id of a stream that stood there before. Red where the stream
    /// is opened first (StoredStream.Open).
    /// </summary>
    [Fact]
    public void AStreamTheHarnessMakes_HasItsIdWrittenBeforeTheStreamIsOpened()
    {
        using var temp = new TempDirectory();
        var files = new ActsOrdered(Disk());

        StoredStream.Open(files, Step(temp), new Masking("s3cret", "***")).Dispose();

        Assert.Equal([("written", StoredStream.LogIdFileName), ("opened to append", StoredStream.FileName)], files.Acts);
    }

    /// <summary>
    /// A stream made again as its id is asked the second time - after its lines were read under the first - is read again
    /// under the id it says now, its lines the new stream's: the look after the lines is what tells it. Red where the
    /// stream's reading asks its id once (OrchestrationStore.ReadStepStreamFrom through LogId.Steady).
    /// </summary>
    [Fact]
    public async Task AStreamMadeAgainAsItsIdIsAskedAfterItsLines_IsReadAgainUnderTheNewId()
    {
        using var temp = new TempDirectory();
        await WrittenAsync(temp, "one", "two");
        var files = new MadeAgainAtTheOpen(Disk(), IdFile(temp));
        var store = new OrchestrationStore(files, new HarnessFactory().Output);

        // The id's first open is the look before the lines, its second the look after them.
        files.Arm(2, () => MadeAgain(temp, "five"));
        var read = store.ReadStepStreamFrom(Step(temp), default);

        Assert.Equal(["five"], read.Events.OfType<Notice>().Select(notice => notice.Text));
        Assert.Equal(new LogId(File.ReadAllText(IdFile(temp))), read.Last!.Value.Log);
    }

    /// <summary>
    /// A reading of a step's stream holds no more of it than its last line and what it read past it, however long the
    /// stream, of one megabyte and of two - the mark's digest taken of that line alone - and only a reader that copies the stream keeps the bytes the
    /// lines were read from, every one of them and no byte of a torn line after them, in pieces. The stream ends with a line
    /// longer than two pieces of the reading (64 KiB each), so a whole piece is read after its start, and what is held is
    /// moved while that line is read, its start among it.
    /// Red where a reading holds its bytes whole (OrchestrationStore.ReadStepStreamFrom through LogLastLine), or marks its
    /// last line by bytes other than that line's where the line was read across pieces (LogLastLine.Give).
    /// </summary>
    [Fact]
    public async Task AReadingOfAStepsStream_HoldsItsLastLineAlone_HoweverLongTheStream()
    {
        // A line of a thousand characters, for each is on the disk before the next is written: what tells is how long the
        // stream is, never how many writes made it.
        foreach (var lines in new[] { 1000, 2000 })
        {
            using var temp = new TempDirectory();
            await WrittenAsync(temp, [.. Enumerable.Range(0, lines - 1).Select(line => $"line {line:D6} of the step's work".PadRight(1000, '.')), new string('w', (2 * (1 << 16)) + 4096)]);
            var store = new OrchestrationStore(Disk(), new HarnessFactory().Output);

            var read = store.ReadStepStreamFrom(Step(temp), default);
            var whole = File.ReadAllBytes(StreamFile(temp));

            // A torn line a killed writer left after them: read past, never kept.
            File.AppendAllText(StreamFile(temp), "{\"$type\":\"notice\",\"te");
            var kept = new LogBytesKept();
            var copied = store.ReadStepStreamFrom(Step(temp), default, kept: kept);

            Assert.Equal((lines, lines), (read.Events.Count, copied.Events.Count));
            Assert.Equal(read.Last, copied.Last);
            Assert.Equal(whole, Held(kept));

            // The mark is the last line's own, its bytes taken across the pieces the reading read - longer than one of them,
            // its start moved with what was held: never another reading's of the same code alone.
            var lastStart = whole.AsSpan(0, whole.Length - 1).LastIndexOf((byte)'\n') + 1;
            Assert.True(whole.Length - lastStart > 2 * (1 << 16), "the last line is no longer than two pieces");
            Assert.Equal(LogLineMark.Of(whole.AsSpan(lastStart), lastStart, new LogId(File.ReadAllText(IdFile(temp)))), read.Last);

            // What the reading holds as a piece of the log's reading (64 KiB) is given: the last line it read, the part of a
            // line the piece before cut, and that piece - two lines and a piece at the most, never the stream.
            var longest = File.ReadLines(StreamFile(temp)).Max(line => Encoding.UTF8.GetByteCount(line) + 1);
            Assert.InRange(read.HeldAtMost, longest, (1 << 16) + 2 * longest);
            Assert.True(new FileInfo(StreamFile(temp)).Length > 2 * ((1 << 16) + 2 * longest), "the stream is not long enough to tell");
        }
    }

    /// <summary>Every byte <paramref name="kept"/> holds, in order.</summary>
    private static byte[] Held(LogBytesKept kept)
    {
        var bytes = new List<byte>();
        kept.WriteTo(piece => bytes.AddRange(piece.ToArray()));
        return [.. bytes];
    }

    /// <summary>Writes a stream of the step's, one <see cref="Notice"/> for each of <paramref name="texts"/>, through the harness's own opening.</summary>
    private static async Task WrittenAsync(TempDirectory temp, params string[] texts)
    {
        using var stream = StoredStream.Open(Disk(), Step(temp), new Masking("s3cret", "***"));
        var seq = 0;

        foreach (var text in texts)
        {
            await stream.EmitAsync(new Notice(text) { Seq = ++seq, At = new DateTimeOffset(2026, 12, 19, 8, 0, 0, TimeSpan.Zero) });
        }
    }

    /// <summary>The step's stream made again by the harness's own opening - removed, made anew under a new id - holding <paramref name="texts"/>.</summary>
    private static void MadeAgain(TempDirectory temp, params string[] texts)
    {
        File.Delete(StreamFile(temp));
        WrittenAsync(temp, texts).GetAwaiter().GetResult();
    }

    /// <summary>The file beside the step's stream that names it.</summary>
    private static string IdFile(TempDirectory temp) => Path.Combine(Step(temp), StoredStream.LogIdFileName);

    /// <summary>A file system on which <paramref name="path"/> is made again once, as it is opened to read for the given time after it is armed.</summary>
    private sealed class MadeAgainAtTheOpen(IFileSystem inner, string path) : PassThroughFileSystem(inner)
    {
        private int _opens;
        private Action? _act;

        /// <summary>Makes the file again by <paramref name="act"/> as it is opened for the <paramref name="open"/>-th time from now.</summary>
        public void Arm(int open, Action act) => (_opens, _act) = (open, act);

        public override Stream OpenRead(string other)
        {
            if (other == path && _act is { } act && --_opens == 0)
            {
                _act = null;
                act();
            }

            return base.OpenRead(other);
        }
    }

    /// <summary>A file system on which <paramref name="path"/>, opened to read, says the length it had and gives only <paramref name="left"/>, as a file cut once its length was looked at does.</summary>
    private sealed class CutOnceLookedAt(IFileSystem inner, string path, byte[] left, long length) : PassThroughFileSystem(inner)
    {
        public override Stream OpenRead(string other) => other == path ? new Cut(left, length) : base.OpenRead(other);

        private sealed class Cut(byte[] left, long length) : MemoryStream(left)
        {
            public override long Length => length;
        }
    }

    /// <summary>A file system that keeps, in one list, each whole write and each open to append, in the order they came, by the file's name.</summary>
    private sealed class ActsOrdered(IFileSystem inner) : PassThroughFileSystem(inner)
    {
        /// <summary>What was done, by the file's name.</summary>
        public List<(string Act, string File)> Acts { get; } = [];

        public override void WriteAtomic(string path, Action<Stream> write, CancellationToken cancellationToken)
        {
            Acts.Add(("written", Path.GetFileName(path)));
            base.WriteAtomic(path, write, cancellationToken);
        }

        public override IAppendFile OpenForAppend(string path)
        {
            Acts.Add(("opened to append", Path.GetFileName(path)));
            return base.OpenForAppend(path);
        }
    }

    /// <summary>The real file system.</summary>
    private static PhysicalFileSystem Disk() => new(FilePermissionsFactory.Create());

    /// <summary>The step's own directory, as the one owner of the paths spells it.</summary>
    private static string Step(TempDirectory temp)
        => Path.Combine(temp.Path, ".orchestrators", "r1", "agents", "a7", "steps", "s1");

    /// <summary>The step's stored stream.</summary>
    private static string StreamFile(TempDirectory temp) => Path.Combine(Step(temp), StoredStream.FileName);

    /// <summary>One line's event kind, as its own form names it.</summary>
    private static string Kind(string line) => (string)JsonNode.Parse(line)!["kind"]!;

    /// <summary>One append log opened at a path, as a record's writer opens it at its start.</summary>
    private sealed class OpenedLog(IFileSystem fileSystem, string path) : IDisposable
    {
        private readonly AppendLog _log = AppendLog.Open(fileSystem, path);

        public void Dispose() => _log.Dispose();
    }

    /// <summary>A mask that masks one secret, as a run that carries one is given.</summary>
    private sealed class Masking(string secret, string masked) : ILineMask
    {
        public string Redact(string? text) => (text ?? string.Empty).Replace(secret, masked, StringComparison.Ordinal);

        public int Cut(string text) => text.Length;
    }

    /// <summary>The real file system, counting the bytes read from a file opened for appending.</summary>
    private sealed class CountingReads(IFileSystem inner) : PassThroughFileSystem(inner)
    {
        public long BytesRead { get; private set; }

        public override IAppendFile OpenForAppend(string path) => new Counted(base.OpenForAppend(path), this);

        private sealed class Counted(IAppendFile file, CountingReads reads) : IAppendFile
        {
            public long Length => file.Length;

            public void ReadExactlyAt(long position, Span<byte> buffer)
            {
                file.ReadExactlyAt(position, buffer);
                reads.BytesRead += buffer.Length;
            }

            public void TruncateTo(long length) => file.TruncateTo(length);

            public void AppendFlushed(ReadOnlySpan<byte> bytes) => file.AppendFlushed(bytes);

            public void Dispose() => file.Dispose();
        }
    }

    /// <summary>The real file system, recording each file written in one step.</summary>
    private sealed class RecordingWrites(IFileSystem inner) : PassThroughFileSystem(inner)
    {
        public List<string> Written { get; } = [];

        public override void WriteAtomic(string path, Action<Stream> write, CancellationToken cancellationToken)
        {
            Written.Add(path);
            base.WriteAtomic(path, write, cancellationToken);
        }
    }
}
