using System.Text.Json.Nodes;
using DssHarness.Core.Agents;
using DssHarness.Core.Agents.Runtime;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Runners;
using DssHarness.Core.Testing.Affected;

namespace DssHarness.Tests;

public sealed partial class AgentToolRuntimeTests
{
    /// <summary>
    /// build_leg and run_runner are offered where the run gives them - build_leg with its builds, run_runner with runners to
    /// run, its schema naming each, and each schema's legs the run's legs and leg sets - to a ground that runs alone, each standing alone in its turn and holding a side-task's
    /// lock as measure does. A call is handed its id, what it asks, where its records go - its tool's own folder of the
    /// step's directory, by that id - and what the agent may read; it is answered with what it asked, then the leg step's
    /// own output, kept masked in the call's records: done where every leg passed, failed otherwise, and failed with why
    /// where nothing ran.
    /// </summary>
    [Fact]
    public async Task TheLegTools_AreOfferedWhereTheRunGivesThem_AndEachCallIsAnsweredAsALegStepAnswers()
    {
        AgentBuildCall? built = null;
        AgentRunnerCall? ran = null;
        var legs = new AgentLegs
        {
            Build = (call, _) =>
            {
                built = call;
                return Task.FromResult(new AgentLegRun(new JsonObject { ["passed"] = call.KeepGoing, ["summary"] = "built with s3cr3t-value" }, Refusal: null));
            },
            RunRunner = (call, _) =>
            {
                ran = call;
                return Task.FromResult(call.Runner == "bench" ? new AgentLegRun(new JsonObject { ["passed"] = true }, Refusal: null) : AgentLegRun.Refused("the runner 'lint' writes the tree"));
            },
            Runners = ["bench", "lint"],
            Legs = ["windows", "linux"],
            LegSets = ["desktop"],
            RunnerInputs = new Dictionary<string, IReadOnlyList<ActionInput>> { ["bench"] = [Kinded("size", InputKind.Integer), Kinded("rounds", InputKind.Integer)] },
        };
        var runtime = Open(mask: new Masking("s3cr3t-value", "***"), legs: legs);
        var schema = JsonNode.Parse(runtime.Tools.Single(tool => tool.Name == AgentLegCalls.RunRunnerToolName).Schema)!;
        var builds = JsonNode.Parse(runtime.Tools.Single(tool => tool.Name == AgentLegCalls.BuildToolName).Schema)!;

        Assert.Contains(AgentLegCalls.BuildToolName, runtime.Tools.Select(tool => tool.Name));
        Assert.Equal(["bench", "lint"], schema["properties"]!["runner"]!["enum"]!.AsArray().Select(name => name!.GetValue<string>()));
        Assert.Equal(
            [LegsItems, LegsItems],
            [schema["properties"]!["legs"]!["items"]!.ToJsonString(), builds["properties"]!["legs"]!["items"]!.ToJsonString()]);
        Assert.Equal(["rounds", "size"], schema["properties"]!["inputs"]!["properties"]!.AsObject().Select(input => input.Key));
        Assert.DoesNotContain(runtime.Tools, tool => tool.Name is AgentLegCalls.BuildToolName or AgentLegCalls.RunRunnerToolName && !tool.Barrier);
        Assert.DoesNotContain(Open(capabilities: [AgentCapability.Read, AgentCapability.Write], legs: legs).Tools, tool => tool.Name is AgentLegCalls.BuildToolName or AgentLegCalls.RunRunnerToolName);
        Assert.DoesNotContain(AgentLegCalls.RunRunnerToolName, Open(legs: legs with { Runners = [] }).Tools.Select(tool => tool.Name));
        Assert.DoesNotContain(AgentLegCalls.BuildToolName, Open(legs: legs with { Build = null }).Tools.Select(tool => tool.Name));
        Assert.True(runtime.Alone(new AgentToolCallRequest("call_9", AgentLegCalls.BuildToolName, """{"legs":["windows"]}""")));
        Assert.True(runtime.Alone(new AgentToolCallRequest("call_9", AgentLegCalls.RunRunnerToolName, """{"runner":"bench"}""")));

        // Its legs hold the main tree themselves, once admitted: the call holds none of it as it is served.
        Assert.False(runtime.Locks(new AgentToolCallRequest("call_9", AgentLegCalls.RunRunnerToolName, """{"runner":"bench"}""")));

        var green = await Call(runtime, AgentLegCalls.BuildToolName, "toolu_01:B", ("legs", new[] { "windows" }), ("keep_going", true));
        var records = AgentLegCalls.RecordsOf(_step, AgentLegCalls.BuildToolName, "toolu_01:B");

        Assert.True(green.Ok, green.Text);
        Assert.Equal(("toolu_01:B", "windows", true, records), (built!.Id, Assert.Single(built.Legs), built.KeepGoing, built.Records));
        Assert.Equal(Path.Combine(_step, "builds", AgentCallRecords.NameOf("toolu_01:B")), records);
        Assert.Equal(Path.Combine(_worktree, "build", "native.build.log"), built.LogNamed(Path.Combine(_worktree, "build", "native.build.log")));
        Assert.Equal(
            KeptResults.HandedId(_step, Path.Combine(_worktree, "build", "native.build.log")),
            built.DigestRead(Path.Combine(_worktree, "build", "native.build.log"), DssHarness.Core.Results.ResultDigest.Of([], [], ["a line"])));
        Assert.Equal(
            new JsonObject { ["legs"] = new JsonArray("windows"), ["keepGoing"] = true, ["passed"] = true, ["summary"] = "built with ***", ["records"] = records }.ToJsonString(),
            JsonNode.Parse(green.Text)!.ToJsonString());
        Assert.Equal(JsonNode.Parse(green.Text)!.ToJsonString(), JsonNode.Parse(File.ReadAllText(Path.Combine(records, AgentLegCalls.CallFileName)))!.ToJsonString());

        Assert.False((await Call(runtime, AgentLegCalls.BuildToolName, "call_2", ("legs", new[] { "windows" }))).Ok);

        var bench = await Call(runtime, AgentLegCalls.RunRunnerToolName, "call_3", ("runner", "bench"), ("inputs", new { size = 3, rounds = 2 }));

        Assert.True(bench.Ok, bench.Text);
        Assert.Equal(("bench", 0, AgentLegCalls.RecordsOf(_step, AgentLegCalls.RunRunnerToolName, "call_3")), (ran!.Runner, ran.Legs.Count, ran.Records));
        Assert.Equal(Path.Combine(_step, "runner-runs", AgentCallRecords.NameOf("call_3")), ran.Records);

        // The id its red entries' items are read by, as a build's: red where the call is handed no DigestRead.
        Assert.Equal(KeptResults.HandedId(_step, Path.Combine(_extra, "bench.log")), ran.DigestRead(Path.Combine(_extra, "bench.log"), DssHarness.Core.Results.ResultDigest.Of([], [], ["a line"])));
        Assert.Equal([("rounds", "2"), ("size", "3")], ran.Inputs.Values.OrderBy(input => input.Key, StringComparer.Ordinal).Select(input => (input.Key, input.Value)));
        Assert.Equal("""{"size":3,"rounds":2}""", JsonNode.Parse(bench.Text)!["inputs"]!.ToJsonString());

        // A path an input's value names is decided as the agent's own reads are: one in its tree taken, one outside it not.
        Assert.Equal(
            (InputsGivenBy.Agent, true, false),
            (ran.Inputs.By, ran.Inputs.PlaceRefusal("src/a.c", PathAccess.Read) is null, ran.Inputs.PlaceRefusal("../elsewhere.txt", PathAccess.Read) is null));

        var refused = await Call(runtime, AgentLegCalls.RunRunnerToolName, "call_4", ("runner", "lint"), ("legs", new[] { "windows" }));
        var said = JsonNode.Parse(refused.Text)!;

        Assert.False(refused.Ok);
        Assert.Equal(("windows", false, "the runner 'lint' writes the tree"), (Assert.Single(ran.Legs), said["passed"]!.GetValue<bool>(), said["refused"]!.GetValue<string>()));
    }

    /// <summary>
    /// How far a call is stands beside the step's stream while it runs, its secrets masked, and is gone once it is answered: no
    /// part of its answer, which is what a model reads, nor of its stream. Red where the runtime keeps none, or leaves it.
    /// </summary>
    [Fact]
    public async Task ACallUnderWay_KeepsHowFarItIsBesideTheStream_AndNothingOfItInItsAnswer()
    {
        ToolCallProgressed? seen = null;
        var legs = new AgentLegs
        {
            Legs = ["windows"],
            Build = async (_, token) =>
            {
                using var part = CallProgress.Current!.Begin(new WorkUnderWay("build", "win-s3cr3t-value", "step", 12, 400));

                seen = await TestWaits.FoundAsync(() => CallProgressFile.Read(_harness.FileSystem, _step, "call_1"), token);

                return new AgentLegRun(new JsonObject { ["passed"] = true }, Refusal: null);
            },
        };
        var runtime = Open(mask: new Masking("s3cr3t-value", "***"), legs: legs);

        var answer = await Call(runtime, AgentLegCalls.BuildToolName, ("legs", new[] { "windows" }));

        Assert.True(answer.Ok, answer.Text);
        Assert.Equal(("call_1", AgentLegCalls.BuildToolName, "win-*** build: 12 of 400 steps"), (seen!.Id, seen.Tool, seen.Said()));

        // The whole answer, never a number sought in it: its records' path holds digits of its own.
        Assert.Equal(
            new JsonObject { ["legs"] = new JsonArray("windows"), ["keepGoing"] = false, ["passed"] = true, ["records"] = AgentLegCalls.RecordsOf(_step, AgentLegCalls.BuildToolName, "call_1") }.ToJsonString(),
            JsonNode.Parse(answer.Text)!.ToJsonString());
        Assert.Empty(Directory.EnumerateFiles(_step, CallProgressFile.Prefix + "*"));
        Assert.Empty(_events.All.OfType<ToolCallProgressed>());
        Assert.Null(CallProgress.Current);
    }

    /// <summary>A search says how many of the files listed it has looked at, of how many.</summary>
    [Fact]
    public async Task ASearch_SaysHowManyFilesItHasLookedAt()
    {
        Write("many/a.txt", "a\n");
        Write("many/b.txt", "b\n");
        Write("many/c.txt", "a\n");
        var shown = new List<string>();
        var second = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var progress = new CallProgress("c", AgentTools.SearchFiles, mask: null, TimeProvider.System, (state, _) =>
        {
            shown.Add(state.Said());

            if (shown[^1] == "searching: 3 of 3 files")
            {
                second.TrySetResult();
            }

            return Task.CompletedTask;
        });

        using (progress.Enter())
        {
            await new AgentFiles(_harness.GitClient, _harness.FileSystem).SearchAsync(
                Path.Combine(_worktree, "many"),
                line => line == "a",
                take: null,
                0,
                _ => true,
                _ => true,
                async (hit, token) =>
                {
                    if (hit.Path == "c.txt")
                    {
                        await second.Task.WaitAsync(token);
                    }
                },
                read: null,
                Token);
        }

        await progress.EndAsync();
        Assert.Contains("searching: 3 of 3 files", shown);
    }

    /// <summary>
    /// A step that reads no file - given run alone - is told where a red leg's log is by the id its read_result reads it by,
    /// never by its path, which it cannot open: a leg tool's call names the log as the step is told where a file is, and
    /// the id reads the log back from the step's own conversation. A step that reads files is told its path; a log its
    /// roots do not hold - a record of the harness's beside them, as a worktree's leg log copied under the call's builds/
    /// is - and its policy does not deny is named to either by that id; and a log its policy's own rule keeps it from is
    /// named by nothing, its last lines given beside its digest. Red where the log is named by its path whatever the step
    /// reads, or a log outside the roots is named by nothing (HandedPlaces.Named, AgentToolRuntime's LogNamed and ReachOf).
    /// </summary>
    [Fact]
    public async Task ARunOnlyStepsBuildLeg_NamesARedLegsLog_ByAnIdItReadsBack_NeverItsPath_AndALogOutsideTheRootsByItsIdToo()
    {
        AgentBuildCall? built = null;
        var legs = new AgentLegs
        {
            Build = (call, _) =>
            {
                built = call;
                return Task.FromResult(new AgentLegRun(new JsonObject { ["passed"] = false }, Refusal: null));
            },
            Legs = ["windows"],
        };
        var log = Path.Combine(_worktree, "build", "native.build.log");
        var kept = Path.Combine(Path.GetDirectoryName(_main)!, "elsewhere", "native.build.log");
        Directory.CreateDirectory(Path.GetDirectoryName(log)!);
        File.WriteAllText(log, "the build's log");

        Assert.False((await Call(Open(capabilities: [AgentCapability.Run], legs: legs), AgentLegCalls.BuildToolName, "call_1", ("legs", new[] { "windows" }))).Ok);

        var named = built!.LogNamed(log);

        Assert.Equal(KeptResults.HandedId(_step, log), named);
        Assert.Equal("the build's log", (await KeptResults.Of(_harness.FileSystem, _step).ReadAsync(named!, 1, TestContext.Current.CancellationToken))!.Text);
        Assert.Equal(KeptResults.HandedId(_step, kept), built.LogNamed(kept));

        // A step that reads files: the log's path, and the id of a log its roots do not hold - the worktree's leg log the
        // call keeps among its own records under builds/ alike.
        Assert.False((await Call(Open(legs: legs), AgentLegCalls.BuildToolName, "call_2", ("legs", new[] { "windows" }))).Ok);
        var copied = Path.Combine(AgentLegCalls.RecordsOf(_step, AgentLegCalls.BuildToolName, "call_2"), "logs", "windows.build.log");
        Assert.Equal((log, KeptResults.HandedId(_step, kept), KeptResults.HandedId(_step, copied)), (built.LogNamed(log), built.LogNamed(kept), built.LogNamed(copied)));

        // A log its policy's own rule keeps it from: nothing.
        Assert.False((await Call(Open(restrictions: [Restriction("Read(build/native.build.log)")], legs: legs), AgentLegCalls.BuildToolName, "call_3", ("legs", new[] { "windows" }))).Ok);
        Assert.Null(built.LogNamed(log));
    }

    /// <summary>
    /// A step that reads no file is told a handed file that does not read - a red leg's log that is binary, and one cut
    /// shorter after its pages were laid - by the id its read_result reads it by, with the refusal's own words after it,
    /// never by the log's path, which it cannot open: every refusal of a text's pages carries its file as typed data
    /// (TextUnread). Red where the refusal of a file that is no text, or of one that ends before its pages, says the file
    /// in its words alone (TextPages.NotText, TextPages.Shorter), so read_result can only repeat its path.
    /// </summary>
    [Fact]
    public async Task AStepThatReadsNoFile_IsToldAHandedLogThatDoesNotRead_ByItsId_BinaryOrCutShorter_NeverByItsPath()
    {
        AgentBuildCall? built = null;
        var legs = new AgentLegs
        {
            Build = (call, _) =>
            {
                built = call;
                return Task.FromResult(new AgentLegRun(new JsonObject { ["passed"] = false }, Refusal: null));
            },
            Legs = ["windows"],
        };
        var binary = Path.Combine(_worktree, "build", "native.build.log");
        var cut = Path.Combine(_worktree, "build", "native.test.log");
        Directory.CreateDirectory(Path.GetDirectoryName(binary)!);
        File.WriteAllBytes(binary, [0x6c, 0x6f, 0x67, 0x00, 0x0a]);
        File.WriteAllText(cut, string.Concat(Enumerable.Range(1, 20_000).Select(line => $"line {line} of the test's log\n")));
        var disk = new CutShorter(_harness.FileSystem, cut);
        var runtime = Open(capabilities: [AgentCapability.Run], fileSystem: disk, legs: legs);

        Assert.False((await Call(runtime, AgentLegCalls.BuildToolName, "call_1", ("legs", new[] { "windows" }))).Ok);

        var (binaryId, cutId) = (built!.LogNamed(binary)!, built.LogNamed(cut)!);
        var notText = await Call(runtime, AgentTools.ReadResult, "read_binary", ("id", binaryId));

        Assert.Equal((false, $"the result of '{binaryId}' does not read: '{binaryId}' is binary: {EncodedText.BinaryWhy}"), (notText.Ok, notText.Text));

        // Its first page laid and given, the log is cut shorter, its standing as it was: its second page ends before it begins.
        Assert.True((await Call(runtime, AgentTools.ReadResult, "read_first", ("id", cutId))).Ok);
        disk.Cut = true;
        var shorter = await Call(runtime, AgentTools.ReadResult, "read_second", ("id", cutId), ("page", 2));

        Assert.Equal((false, $"the result of '{cutId}' does not read: '{cutId}' does not read as it did when its pages were laid: it ends before them"), (shorter.Ok, shorter.Text));
        Assert.DoesNotContain(_worktree, notText.Text + shorter.Text, StringComparison.Ordinal);
    }

    /// <summary>A file system that, once told, gives every read of one file its first bytes alone: the file cut shorter, its standing as it was.</summary>
    private sealed class CutShorter(IFileSystem inner, string cut) : PassThroughFileSystem(inner)
    {
        /// <summary>Whether the file is read cut shorter.</summary>
        public bool Cut { get; set; }

        public override Stream OpenRead(string path)
        {
            if (!Cut || !string.Equals(Path.GetFullPath(path), Path.GetFullPath(cut), StringComparison.Ordinal))
            {
                return base.OpenRead(path);
            }

            using var whole = base.OpenRead(path);
            var head = new byte[64];
            var read = whole.ReadAtLeast(head, head.Length, throwOnEndOfStream: false);

            return new MemoryStream(head, 0, read, writable: false);
        }
    }

    /// <summary>
    /// list_tests is offered where the run gives it, alone in its turn, its leg one of the legs the run declares, in the
    /// configuration's order - a leg outside them refused by the schema, nothing listed. A call is handed its id, its leg,
    /// where its records go and what the agent may read, and is answered with each unit listed and the names its tests are
    /// listed by, a member and a name to a line, so a page of a long listing holds each name whole: done where the leg listed
    /// its tests, failed with why where it listed none, and kept, masked, in the call's records.
    /// </summary>
    [Fact]
    public async Task ListTests_IsOfferedWhereTheRunGivesIt_ItsLegOneOfTheRuns_AndItsAnswerAMemberAndANameToALine()
    {
        var asked = new List<AgentListTestsCall>();
        var legs = new AgentLegs
        {
            ListTests = (call, _) =>
            {
                asked.Add(call);
                return Task.FromResult(call.Leg == "windows"
                    ? new AgentTestListing([new LegListedUnit("Shop.CartTests", ["Shop.CartTests.Adds", "s3cr3t-value"]) { Off = ["Shop.CartTests.Adds"] }, new LegListedUnit("Shop.BoxTests", [])], Reason: null) { Verdict = "skipped-not-selected", RunDirectory = "runs/r1" }
                    : AgentTestListing.Refused("the leg 'linux' came to failed, so nothing listed its tests: the build failed") with { Verdict = "failed" });
            },
            Legs = ["windows", "linux"],
        };
        var runtime = Open(mask: new Masking("s3cr3t-value", "***"), legs: legs);
        var tool = runtime.Tools.Single(tool => tool.Name == AgentLegCalls.ListTestsToolName);

        Assert.True(tool.Barrier);
        Assert.Equal(["windows", "linux"], JsonNode.Parse(tool.Schema)!["properties"]!["leg"]!["enum"]!.AsArray().Select(name => name!.GetValue<string>()));
        Assert.DoesNotContain(AgentLegCalls.ListTestsToolName, Open(legs: legs with { ListTests = null }).Tools.Select(each => each.Name));
        Assert.DoesNotContain(AgentLegCalls.ListTestsToolName, Open(capabilities: [AgentCapability.Read, AgentCapability.Write], legs: legs).Tools.Select(each => each.Name));
        Assert.False(runtime.Locks(new AgentToolCallRequest("call_9", AgentLegCalls.ListTestsToolName, """{"leg":"windows"}""")));

        var listed = await Call(runtime, AgentLegCalls.ListTestsToolName, "toolu_01:L", ("leg", "windows"));
        var records = AgentLegCalls.RecordsOf(_step, AgentLegCalls.ListTestsToolName, "toolu_01:L");

        // The id its red entry's items are read by, as a build's: red where the call is handed no DigestRead.
        Assert.Equal(KeptResults.HandedId(_step, Path.Combine(_extra, "list.log")), asked[0].DigestRead(Path.Combine(_extra, "list.log"), DssHarness.Core.Results.ResultDigest.Of([], [], ["a line"])));
        var said = string.Join(
            "\n",
            "{",
            "  \"leg\": \"windows\",",
            "  \"listed\": true,",
            "  \"units\": [",
            "    {",
            "      \"unit\": \"Shop.CartTests\",",
            "      \"tests\": [",
            "        \"Shop.CartTests.Adds\",",
            "        \"***\"",
            "      ],",
            "      \"off\": [",
            "        \"Shop.CartTests.Adds\"",
            "      ]",
            "    },",
            "    {",
            "      \"unit\": \"Shop.BoxTests\",",
            "      \"tests\": []",
            "    }",
            "  ],",
            "  \"verdict\": \"skipped-not-selected\",",
            "  \"runDirectory\": \"runs/r1\",",
            $"  \"records\": {JsonValue.Create(records).ToJsonString(AgentEnvelope.Written)}",
            "}");

        Assert.True(listed.Ok, listed.Text);
        Assert.Equal(("toolu_01:L", "windows", records), (asked[0].Id, asked[0].Leg, asked[0].Records));
        Assert.Equal(Path.Combine(_step, "listings", AgentCallRecords.NameOf("toolu_01:L")), records);
        Assert.Equal(Path.Combine(_worktree, "build", "native.build.log"), asked[0].LogNamed(Path.Combine(_worktree, "build", "native.build.log")));
        Assert.Equal(said, listed.Text);
        Assert.Equal(said + "\n", File.ReadAllText(Path.Combine(records, AgentLegCalls.CallFileName)));

        var unlisted = await Call(runtime, AgentLegCalls.ListTestsToolName, "call_2", ("leg", "linux"));
        var why = JsonNode.Parse(unlisted.Text)!;

        Assert.False(unlisted.Ok);
        Assert.Equal(
            (false, "failed", "the leg 'linux' came to failed, so nothing listed its tests: the build failed"),
            (why["listed"]!.GetValue<bool>(), why["verdict"]!.GetValue<string>(), why["reason"]!.GetValue<string>()));
        Assert.Null(why["units"]);

        var undeclared = await Call(runtime, AgentLegCalls.ListTestsToolName, "call_3", ("leg", "macos"));

        Assert.False(undeclared.Ok);
        Assert.StartsWith("list_tests's input does not hold: ", undeclared.Text, StringComparison.Ordinal);
        Assert.Equal(2, asked.Count);
    }

    /// <summary>
    /// What no leg tool's call carries is refused before anything runs: an item of a list that is not one word - a choice's
    /// value a runner declares so, which its schema takes - which would part as items it never gave, and a secret of the run's in any of its values, a number's among them - its values reach
    /// the command lines its legs run and the run's records. A runner's call hands its
    /// legs what follows its writes of the tree - the run's graph synced by what the tree holds now, by no path - which they
    /// run inside what they hold of the tree where the runner writes it; the runtime follows nothing of a runner's itself.
    /// </summary>
    [Fact]
    public async Task ALegToolsCall_GivingAnItemOfTwoWords_OrASecret_RunsNothing_AndARunnerThatWroteIsFollowed()
    {
        var ran = new List<AgentRunnerCall>();
        var followed = new List<AgentGraphWrite>();
        var legs = new AgentLegs
        {
            Measure = (_, _) => throw new InvalidOperationException("nothing is measured"),
            Build = (_, _) => throw new InvalidOperationException("nothing is built"),
            RunRunner = async (call, _) =>
            {
                ran.Add(call);

                // The legs of a runner that writes the tree run what follows its writes as their last in the tree leaves it.
                if (call.Runner == "writer")
                {
                    await call.TreeWritten!();
                }

                return new AgentLegRun(new JsonObject { ["passed"] = false }, Refusal: null);
            },
            Runners = ["bench", "writer"],
            RunnerInputs = new Dictionary<string, IReadOnlyList<ActionInput>>
            {
                ["bench"] = [Kinded("token", InputKind.Name), Kinded("size", InputKind.Integer), Kinded("names", InputKind.List) with { ItemKind = InputKind.Choice, Values = ["a", "b c"] }],
            },
        };
        using var behind = new GraphBehindWrites(
            (write, _) =>
            {
                followed.Add(write);
                return Task.FromResult<string?>(null);
            },
            new TimerClock());
        var runtime = Open(
            mask: new Masking("s3cr3t-value", "***"),
            legs: legs,
            graph: new AgentGraphSupport(Tool: null, Behind: behind));

        var split = await Call(runtime, AgentLegCalls.RunRunnerToolName, "call_1", ("runner", "bench"), ("inputs", new { names = new[] { "a", "b c" } }));

        Assert.Equal(
            (false, "inputs gives 'names' the item 'b c', which is not one word: each item of a list is a word of its own, empty of white space"),
            (split.Ok, split.Text));

        (string Tool, (string Name, object? Value)[] Members)[] secrets =
        [
            (AgentLegCalls.RunRunnerToolName, [("runner", "bench"), ("inputs", new { token = "a-s3cr3t-value" })]),
            (AgentLegCalls.BuildToolName, [("legs", new[] { "s3cr3t-value" })]),
            (AgentMeasureSupport.ToolName, [("leg", "windows"), ("tests", new[] { "s3cr3t-value" }), ("cell", "x")]),
        ];

        foreach (var (tool, members) in secrets)
        {
            var secret = await Call(runtime, tool, "call_2", members);

            Assert.False(secret.Ok);
            Assert.Contains("the call holds a secret of this run's", secret.Text, StringComparison.Ordinal);
            Assert.DoesNotContain("s3cr3t-value", secret.Text, StringComparison.Ordinal);
        }

        Assert.Empty(ran);

        _ = await Call(runtime, AgentLegCalls.RunRunnerToolName, "call_3", ("runner", "bench"));

        Assert.False(behind.Owes);

        _ = await Call(runtime, AgentLegCalls.RunRunnerToolName, "call_4", ("runner", "writer"));
        await behind.UpToDateAsync(Token);

        Assert.Equal(AgentLegCalls.RunRunnerToolName, Assert.Single(followed).Tool);
        Assert.Null(followed[0].Paths);

        // A number that is a secret, asked of the step's next runtime: one runtime of a step holds its records at a time.
        runtime.Dispose();

        var masked = Open(mask: new Masking("424242"), legs: legs);
        var number = await Call(masked, AgentLegCalls.RunRunnerToolName, "call_5", ("runner", "bench"), ("inputs", new { size = 424242 }));

        Assert.Equal((false, "the call holds a secret of this run's, which the command lines its legs run and the run's records never carry"), (number.Ok, number.Text));

        // A number is looked at as the digits it reaches the legs as, never as its JSON spells it: 4.24242e5 is 424242 there.
        var spelled = await masked.RunAsync(new AgentToolCallRequest("call_6", AgentLegCalls.RunRunnerToolName, """{"runner":"bench","inputs":{"size":4.24242e5}}"""), Token);

        Assert.Equal((false, "the call holds a secret of this run's, which the command lines its legs run and the run's records never carry"), (spelled.Ok, spelled.Text));
        Assert.Equal(["bench", "writer"], ran.Select(call => call.Runner));
    }

    /// <summary>
    /// A run_runner call naming a runner whose action could not be read as the tools were offered is answered with why,
    /// whatever inputs it gives - never in the schema's words, which type none of that runner's inputs - and runs nothing;
    /// another runner's call runs as ever.
    /// </summary>
    [Fact]
    public async Task ARunnerWhoseActionCouldNotBeRead_IsAnsweredWithWhy_WhateverInputsTheCallGives()
    {
        const string Why = "'broken.yml' has 1 problem:\n  - a key no action file takes";
        var ran = new List<AgentRunnerCall>();
        var legs = new AgentLegs
        {
            RunRunner = (call, _) =>
            {
                ran.Add(call);
                return Task.FromResult(new AgentLegRun(new JsonObject { ["passed"] = true }, Refusal: null));
            },
            Runners = ["bench", "broken"],
            RunnerInputs = new Dictionary<string, IReadOnlyList<ActionInput>> { ["bench"] = [Kinded("size", InputKind.Integer)] },
            RunnersRefused = new Dictionary<string, string> { ["broken"] = Why },
        };
        var runtime = Open(legs: legs);

        var given = await Call(runtime, AgentLegCalls.RunRunnerToolName, "call_1", ("runner", "broken"), ("inputs", new { size = 3 }));
        var bare = await Call(runtime, AgentLegCalls.RunRunnerToolName, "call_2", ("runner", "broken"));

        const string Said = $"the runner 'broken' was not run, for its action could not be read: {Why}";
        Assert.Equal((false, Said), (given.Ok, given.Text));
        Assert.Equal((false, Said), (bare.Ok, bare.Text));
        Assert.Empty(ran);

        var bench = await Call(runtime, AgentLegCalls.RunRunnerToolName, "call_3", ("runner", "bench"), ("inputs", new { size = 3 }));

        Assert.True(bench.Ok);
        Assert.Equal(("bench", "3"), (Assert.Single(ran).Runner, ran[0].Inputs.Values["size"]));
    }

    /// <summary>
    /// run_runner's inputs are typed values, each reaching the runner service as the text its kind reads - a string as it
    /// is, a whole number as its plain digits, exact past what a long holds where its action's most is past it, a boolean
    /// as true or false, a list's items joined by one space - which holds them to the chosen runner's own declaration.
    /// </summary>
    [Fact]
    public async Task ARunnersInputs_AreTypedValues_EachReachingTheRunnerAsTheTextItsKindReads()
    {
        AgentRunnerCall? ran = null;
        var legs = new AgentLegs
        {
            RunRunner = (call, _) =>
            {
                ran = call;
                return Task.FromResult(new AgentLegRun(new JsonObject { ["passed"] = true }, Refusal: null));
            },
            Runners = ["bench"],
            RunnerInputs = new Dictionary<string, IReadOnlyList<ActionInput>>
            {
                ["bench"] =
                [
                    Kinded("size", InputKind.Integer) with { Maximum = "99999999999999999999" },
                    Kinded("fast", InputKind.Boolean),
                    Kinded("label", InputKind.Name),
                    Kinded("counts", InputKind.List) with { ItemKind = InputKind.Integer },
                    Kinded("modes", InputKind.List) with { ItemKind = InputKind.Choice, Values = ["quick", "deep"] },
                ],
            },
        };
        var runtime = Open(legs: legs);

        var given = await Call(
            runtime,
            AgentLegCalls.RunRunnerToolName,
            ("runner", "bench"),
            ("inputs", new { size = 12345678901234567890m, fast = true, label = "x.y", counts = new[] { 3, 40 }, modes = new[] { "deep", "quick" } }));

        Assert.True(given.Ok, given.Text);
        Assert.Equal(
            [("counts", "3 40"), ("fast", "true"), ("label", "x.y"), ("modes", "deep quick"), ("size", "12345678901234567890")],
            ran!.Inputs.Values.OrderBy(input => input.Key, StringComparer.Ordinal).Select(input => (input.Key, input.Value)));

        var none = await Call(runtime, AgentLegCalls.RunRunnerToolName, ("runner", "bench"), ("inputs", new { fast = false, counts = Array.Empty<int>() }));

        Assert.True(none.Ok, none.Text);
        Assert.Equal([("counts", string.Empty), ("fast", "false")], ran.Inputs.Values.OrderBy(input => input.Key, StringComparer.Ordinal).Select(input => (input.Key, input.Value)));
    }

    /// <summary>
    /// An integer input of run_runner's is a whole number as the schema reads one - 7.0, 1e2 and -0 among them, an item of a
    /// list of integers too - and reaches the runner service as the plain digits of the one exact reading of it, which the
    /// runner's declaration reads, never as its JSON spells it, which the declaration would refuse as no whole number; one
    /// whose action declares no most is held to a long's, as every whole number a tool takes is, and a call past it - an
    /// exponent saying more places than its digits - is refused in the schema's own wording before any runner work.
    /// </summary>
    [Fact]
    public async Task ARunnersIntegerInput_ReachesTheRunnerAsTheDigitsTheSchemaRead_HeldToALongsMostWhereItsActionSaysNone()
    {
        var ran = new List<AgentRunnerCall>();
        var legs = new AgentLegs
        {
            RunRunner = (call, _) =>
            {
                ran.Add(call);
                return Task.FromResult(new AgentLegRun(new JsonObject { ["passed"] = true }, Refusal: null));
            },
            Runners = ["bench"],
            RunnerInputs = new Dictionary<string, IReadOnlyList<ActionInput>>
            {
                ["bench"] = [Kinded("size", InputKind.Integer), Kinded("counts", InputKind.List) with { ItemKind = InputKind.Integer }],
            },
        };
        var runtime = Open(legs: legs);

        foreach (var (written, digits) in new[] { ("7.0", "7"), ("1e2", "100"), ("-0", "0"), ("0.9223372036854775807e19", "9223372036854775807") })
        {
            var given = await runtime.RunAsync(new AgentToolCallRequest("r", AgentLegCalls.RunRunnerToolName, $$$"""{"runner":"bench","inputs":{"size":{{{written}}},"counts":[{{{written}}},3]}}"""), Token);

            Assert.True(given.Ok, given.Text);
            Assert.Equal(
                [("counts", $"{digits} 3"), ("size", digits)],
                ran[^1].Inputs.Values.OrderBy(input => input.Key, StringComparer.Ordinal).Select(input => (input.Key, input.Value)));
        }

        foreach (var (written, problem) in new[]
        {
            ("9223372036854775808", "$.inputs.size: 9223372036854775808 is more than 9223372036854775807, the most it may be"),
            ("1e999999999", "$.inputs.size: 1e999999999 is more than 9223372036854775807, the most it may be"),
        })
        {
            var refused = await runtime.RunAsync(new AgentToolCallRequest("r", AgentLegCalls.RunRunnerToolName, $$$"""{"runner":"bench","inputs":{"size":{{{written}}}}}"""), Token);

            Assert.Equal((false, false), (refused.Ok, refused.Ran));
            Assert.StartsWith($"run_runner's input does not hold: {problem}; run_runner takes ", refused.Text, StringComparison.Ordinal);
        }

        Assert.Equal(4, ran.Count);
    }

    /// <summary>What the leg tools' legs are each, where the run declares the legs windows and linux and the leg set desktop.</summary>
    private const string LegsItems = """{"type":"string","enum":["windows","linux","desktop"]}""";

    /// <summary>An input of <paramref name="kind"/> named <paramref name="name"/>, with no default, required by nobody.</summary>
    private static ActionInput Kinded(string name, InputKind kind) => new(name, Default: null, Required: false, Description: null) { Kind = kind };

    /// <summary>
    /// Calls a client serves together stand as a turn's do: an edit asked while a measure runs waits for it to end, and one
    /// stopped as it waited lets those after it go on. Red where an edit lands under a leg's run, and is taken for the run's own.
    /// </summary>
    [Fact]
    public async Task AServedEdit_WaitsForTheMeasureAskedBeforeIt()
    {
        var begun = new TaskCompletionSource();
        var goOn = new TaskCompletionSource();
        var runtime = Open(legs: Measuring(async (_, _) =>
        {
            begun.SetResult();
            await goOn.Task;
            return new AgentMeasureAnswer(Measured: true, Passed: true, "passed", null, null);
        }));
        var file = Path.Combine(_worktree, "beside.txt");
        using var stop = new CancellationTokenSource();

        var measuring = runtime.ServeAsync(Request("m1", AgentMeasureSupport.ToolName, ("leg", "windows"), ("cell", "x")), Token);
        await begun.Task.WaitAsync(Token);
        var stopped = runtime.ServeAsync(Request("e0", AgentTools.CreateFile, ("path", "never.txt"), ("content", "x\n")), stop.Token);
        var editing = runtime.ServeAsync(Request("e1", AgentTools.CreateFile, ("path", "beside.txt"), ("content", "x\n")), Token);
        await stop.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => stopped);

        Assert.False(editing.IsCompleted);
        Assert.False(File.Exists(file));

        goOn.SetResult();

        Assert.True((await measuring).Ok);
        Assert.True((await editing).Ok);
        Assert.Equal((true, false), (File.Exists(file), File.Exists(Path.Combine(_worktree, "never.txt"))));
    }

    /// <summary>
    /// Reads of files asked beside a measure are answered while it runs, served and in a turn alike; an edit asked after them
    /// waits for the measure and for them, and a read asked after that edit for the edit - so what an agent reads is what stands
    /// as it asked. A read of files asked after a runner, which may write them, waits for it. Red where every call after a leg
    /// tool's waits for its build.
    /// </summary>
    [Fact]
    public async Task ReadsOfFiles_RunBesideAMeasure_AndWaitForWhatMayWriteThem()
    {
        Write("a.txt", "before\n");
        var (begun, goOn) = (new TaskCompletionSource(), new TaskCompletionSource());
        var runtime = Open(legs: Measuring(async (_, _) =>
        {
            begun.TrySetResult();
            await goOn.Task;
            return new AgentMeasureAnswer(Measured: true, Passed: true, "passed", null, null);
        }));
        AgentToolCallRequest Measure(string id) => Request(id, AgentMeasureSupport.ToolName, ("leg", "windows"), ("cell", "x"));

        var measuring = runtime.ServeAsync(Measure("m1"), Token);
        await begun.Task.WaitAsync(Token);

        var viewed = await runtime.ServeAsync(Request("v1", AgentTools.ViewFile, ("path", "a.txt")), Token).WaitAsync(TestBound.Hang, Token);
        var searched = await runtime.ServeAsync(Request("s1", AgentTools.SearchFiles, ("pattern", "before")), Token).WaitAsync(TestBound.Hang, Token);
        var second = runtime.ServeAsync(Measure("m2"), Token);
        var editing = runtime.ServeAsync(Request("e1", AgentTools.ReplaceInFile, ("path", "a.txt"), ("old_string", "before"), ("new_string", "after")), Token);
        var after = runtime.ServeAsync(Request("v2", AgentTools.ViewFile, ("path", "a.txt")), Token);

        Assert.Equal(("1\tbefore", "a.txt\n 1: before"), (viewed.Text, searched.Text));
        Assert.Equal((false, false, false, false), (measuring.IsCompleted, second.IsCompleted, editing.IsCompleted, after.IsCompleted));

        goOn.SetResult();

        Assert.True((await measuring).Ok && (await second).Ok);
        Assert.True((await editing).Ok, (await editing).Text);
        Assert.EndsWith("1\tafter", (await after).Text, StringComparison.Ordinal);

        // In a turn: the measure ends only once the read asked beside it was answered.
        var turn = Open(legs: Measuring(async (_, _) =>
        {
            await _events.Until(come => come is ToolCallFinished { Id: "t2" }).WaitAsync(TestBound.Hang, Token);
            return new AgentMeasureAnswer(Measured: true, Passed: true, "passed", null, null);
        }));
        var answers = await turn.RunTurnAsync([Measure("t1"), Request("t2", AgentTools.ViewFile, ("path", "a.txt")), Request("t3", AgentTools.CreateFile, ("path", "c.txt"), ("content", "x\n"))], Token);

        Assert.True(answers[0].Ok, answers[0].Text);
        Assert.EndsWith("1\tafter", answers[1].Text, StringComparison.Ordinal);
        Assert.True(answers[2].Ok, answers[2].Text);

        Assert.Equal(
            [(AgentMeasureSupport.ToolName, true), (AgentLegCalls.ListTestsToolName, true), (AgentLegCalls.BuildToolName, true), (AgentLegCalls.RunRunnerToolName, false), (AgentProgramCalls.ToolName, false), (AgentTools.CreateFile, false)],
            new[] { AgentMeasureSupport.ToolName, AgentLegCalls.ListTestsToolName, AgentLegCalls.BuildToolName, AgentLegCalls.RunRunnerToolName, AgentProgramCalls.ToolName, AgentTools.CreateFile }.Select(name => (name, AgentTools.LetsReadsBy(name))));
        Assert.False(AgentTools.ReadsBeside(AgentGraphSupport.ToolName) || AgentTools.ReadsBeside(AgentTools.HarnessRead));
    }
}
