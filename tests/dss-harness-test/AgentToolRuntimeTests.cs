using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using DssHarness.Core.Agents;
using DssHarness.Core.Application;
using DssHarness.Core.Codebase;
using DssHarness.Core.Execution;
using DssHarness.Core.Output;
using DssHarness.Core.Pages;
using DssHarness.Core.Processes;
using DssHarness.Core.Repository;
using DssHarness.Core.Agents.Policy;
using DssHarness.Core.Agents.Runtime;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Web;
using Microsoft.Extensions.DependencyInjection;

namespace DssHarness.Tests;

/// <summary>
/// The harness's own tools, run for one agent's run on real trees: each call decided before it runs - its tool among
/// those given, its input held to the schema, each path held to the roots and asked of the policy - then run, its answer
/// masked and paged, and recorded.
/// </summary>
public sealed partial class AgentToolRuntimeTests : IDisposable
{
    private readonly TempDirectory _temp = new();
    private readonly HarnessFactory _harness = new();
    private readonly RecordedEvents _events = new();
    private readonly List<IDisposable> _opened = [];

    /// <summary>
    /// What each leg tool takes is said in the words the engine's own schema reader knows, so a call can be held to it: one that says
    /// another is refused at every call. Red where list_tests said its name's least length, which the reader does not know, and no call of it ran.
    /// </summary>
    [Fact]
    public void WhatEachLegToolTakes_IsReadByTheEnginesOwnSchemaReader()
        => Assert.All(
            [AgentLegCalls.ListTestsAsked(["windows"]), AgentLegCalls.BuildAsked(["windows"], []), AgentMeasureSupport.Asked(["windows"])],
            asked => Assert.Empty(DssHarness.Core.Schemas.JsonSchemaSubset.SubsetProblems(JsonNode.Parse(asked)!)));

    /// <summary>The first cut of a turn stands: what cuts it later answers no call, and a cut says why.</summary>
    [Fact]
    public void TheFirstCutOfATurn_Stands()
    {
        using var cut = new AgentTurnCut();

        Assert.Equal((null, false), (cut.Why, cut.Token.IsCancellationRequested));

        cut.Cut("the run is pausing");
        cut.Cut("the step ran past its time");

        Assert.Equal(("the run is pausing", true), (cut.Why, cut.Token.IsCancellationRequested));
        Assert.Throws<ArgumentException>(() => cut.Cut(" "));
    }

    /// <summary>The indexes of the last search a test opened, whose fills it waits for by disposing them.</summary>
    private DssHarness.Core.Web.Index.WebIndexes? _indexes;
    private readonly string _worktree;
    private readonly string _main;
    private readonly string _outside;
    private readonly string _extra;
    private readonly string _step;

    public AgentToolRuntimeTests()
    {
        // By their real paths, so a temporary root reached through a link (macOS's /var) says nothing of the links here.
        string Real(string name) => _harness.FileSystem.ResolveLinks(Directory.CreateDirectory(_temp.Combine(name)).FullName);

        _worktree = Real("worktree");
        _main = Real("main");
        _outside = Real("outside");
        _extra = Real("extra");
        _step = Path.Combine(Real("run"), "step");
    }

    public void Dispose()
    {
        foreach (var opened in _opened)
        {
            opened.Dispose();
        }

        _temp.Dispose();
    }

    /// <summary>A step is offered the tools of its capabilities, by name; the run's reporter those that read inside its one root and no other.</summary>
    [Fact]
    public void TheToolsOffered_AreThoseOfTheStepsCapabilities()
    {
        Assert.Equal(
            [AgentTools.CreateDirectory, AgentTools.CreateFile, AgentTools.DeleteDirectory, AgentTools.DeleteFile, AgentTools.FindFiles, AgentTools.GitHistory, AgentTools.HarnessRead, AgentTools.InsertInFile,
             AgentTools.MovePath, AgentTools.ReadResult, AgentTools.ReplaceInFile, AgentTools.SearchFiles, AgentTools.ViewFile, AgentTools.WebDownload, AgentTools.WebFetch],
            Names(Open()));
        Assert.Equal([AgentTools.FindFiles, AgentTools.GitHistory, AgentTools.HarnessRead, AgentTools.ReadResult, AgentTools.SearchFiles, AgentTools.ViewFile], Names(Open(capabilities: [AgentCapability.Read])));
        Assert.Equal([AgentTools.FindFiles, AgentTools.GitHistory, AgentTools.HarnessRead, AgentTools.ReadResult, AgentTools.SearchFiles, AgentTools.ViewFile, AgentTools.WebDownload, AgentTools.WebFetch], Names(Open(capabilities: [AgentCapability.Read, AgentCapability.Web])));
        Assert.Equal([AgentTools.FindFiles, AgentTools.ReadResult, AgentTools.SearchFiles, AgentTools.ViewFile], Names(Open(reporterRoot: _worktree)));

        static IEnumerable<string> Names(AgentToolRuntime runtime) => runtime.Tools.Select(tool => tool.Name);
    }

    /// <summary>
    /// Whether a measure call did what it was asked - its cell measured and passed - and a list_tests call - its tests listed -
    /// is one member of each answer, which the call's answer, the words of a call whose record is lost and the listing's own
    /// <c>listed</c> the agent reads all read alike. Red where either Done reads its own copy of the rule, or the member reads
    /// another (AgentMeasureAnswer.Done, AgentTestListing.Done). That listed reads Done (AgentLegCalls.ListedSaid) is held by its
    /// structure alone: a copy of the rule there gives the same three values, so only a copy that differs - its break - is red.
    /// </summary>
    [Fact]
    public void WhetherAMeasureOrAListingDidWhatItWasAsked_IsReadOfItsAnswer_ByOneMember()
    {
        // The call's answer and the words of a call whose record is lost both read it here (AgentToolRuntime, FlowLegTools.Recorded).
        Assert.Equal(
            [false, false, false, true],
            new[] { (false, false), (false, true), (true, false), (true, true) }.Select(asked => new AgentMeasureAnswer(asked.Item1, asked.Item2, "passed", null, null).Done));
        Assert.Equal((false, true, true), (AgentTestListing.Refused("nothing listed").Done, new AgentTestListing([], null).Done, new AgentTestListing([], "listed").Done));

        // What the agent is told it was listed is the same member.
        var call = new AgentListTestsCall("l1", "native", "records");
        Assert.Equal(
            [false, true, true],
            new[] { AgentTestListing.Refused("nothing listed"), new AgentTestListing([], null), new AgentTestListing([], "listed") }.Select(listing => AgentLegCalls.ListedSaid(call, listing)["listed"]!.GetValue<bool>()));
    }

    /// <summary>
    /// A call whose program still runs after four minutes is answered then with how far it is, and its own answer comes by
    /// wait_call as the program ends, whole: the program is begun once. Until then a write and another program are answered
    /// at once that they did not run, and a read runs. In the stream the call is answered by the wait that gave its answer,
    /// and is in flight before. Red where the call is waited for past four minutes, a write lands beside the program, or the
    /// answer is read as the wait's own.
    /// </summary>
    [Fact]
    public async Task ACallWhoseProgramGoesOn_IsAnsweredAfterFourMinutes_AndByWaitCallAsItEnds()
    {
        var clock = new TimerClock([AgentToolRuntime.AnswersWithin]);
        var ended = new TaskCompletionSource<AgentMeasureAnswer>(TaskCreationOptions.RunContinuationsAsynchronously);
        var begun = 0;
        await using var runtime = Open(clock: clock, legs: Measuring((_, _) =>
        {
            begun++;
            return ended.Task;
        }));
        Write("a.txt", "one\n");

        var asked = runtime.ServeAsync(Request("m1", AgentMeasureSupport.ToolName, ("leg", "windows"), ("cell", "the cell")), Token);
        await clock.WaitingAsync().WaitAsync(TestBound.Hang, Token);
        clock.Advance(AgentToolRuntime.AnswersWithin);
        var first = await asked.WaitAsync(TestBound.Hang, Token);

        Assert.Equal((true, true, true, null), (first.Ok, first.Ran, first.GoesOn, first.AnswerOf));
        Assert.StartsWith("measure still runs, 4m00s in. ask wait_call with id 'm1' for its answer", first.Text, StringComparison.OrdinalIgnoreCase);

        var write = await Call(runtime, AgentTools.CreateFile, "w1", ("path", "b.txt"), ("content", "two\n"));
        var second = await Call(runtime, AgentMeasureSupport.ToolName, "m2", ("leg", "windows"), ("cell", "another"));

        Assert.All([write, second], call => Assert.Equal((false, false), (call.Ok, call.Ran)));
        Assert.StartsWith("not run: measure still runs", write.Text, StringComparison.Ordinal);
        Assert.False(File.Exists(Path.Combine(_worktree, "b.txt")));
        Assert.True((await View(runtime, "a.txt")).Ok);

        var waited = runtime.RunAsync(Request("t1", AgentTools.WaitCall, ("id", "m1")), Token);
        await clock.WaitingAsync().WaitAsync(TestBound.Hang, Token);
        clock.Advance(AgentToolRuntime.AnswersWithin);
        var still = await waited.WaitAsync(TestBound.Hang, Token);

        Assert.Equal((true, false, null), (still.Ok, still.Ran, still.AnswerOf));
        Assert.StartsWith("measure still runs, 8m00s in", still.Text, StringComparison.Ordinal);

        waited = runtime.RunAsync(Request("t2", AgentTools.WaitCall, ("id", "m1")), Token);
        ended.SetResult(new AgentMeasureAnswer(Measured: true, Passed: true, "passed", null, null));
        var answer = await waited.WaitAsync(TestBound.Hang, Token);

        Assert.Equal(("t2", true, "m1", "measure"), (answer.Id, answer.Ok, answer.AnswerOf!.Id, answer.AnswerOf.Tool));
        Assert.Equal("passed", JsonNode.Parse(answer.Text)!["result"]!.GetValue<string>());
        Assert.Equal(1, begun);
        Assert.True((await Call(runtime, AgentTools.CreateFile, "w2", ("path", "b.txt"), ("content", "two\n"))).Ok);
        Assert.Equal("no call 'm1' goes on: none does, for each was answered", (await Call(runtime, AgentTools.WaitCall, "t3", ("id", "m1"))).Text);

        // As the stream is read: the call was in flight until the wait that gave its answer, which is the call's.
        AgentEvent Made(string id, string tool) => new ToolCallStarted(id, tool, default);
        var interim = new ToolCallFinished("m1", true, TimeSpan.Zero, """{"leg":"windows"}""", first.Text, Ran: true) { GoesOn = true };
        var last = _events.All.OfType<ToolCallFinished>().Single(call => call.Id == "t2");
        AgentEvent[] stream = [Made("m1", "mcp__dssharness__measure"), interim, Made("t2", "mcp__dssharness__wait_call"), last];

        Assert.Equal(["m1", "t2"], AgentStreamCalls.Open(stream[..3]).Select(call => call.Id));
        Assert.Empty(AgentStreamCalls.Open(stream));
        Assert.Equal([("m1", "measure", answer.Text)], AgentStreamCalls.Answered(stream).Select(call => (call.Id, call.Tool, call.Result)));
    }

    /// <summary>A leg that goes on is told with what runs of it on this machine used of the processor, so a test of it that tries one thing without end is told from one that waits.</summary>
    [Fact]
    public async Task ACallWhoseLegWorksHere_IsToldWithWhatItUsed()
    {
        var clock = new TimerClock([AgentToolRuntime.AnswersWithin]);
        var began = new TaskCompletionSource<ChildrenTake>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var runtime = Open(clock: clock, legs: Measuring(async (_, token) =>
        {
            var runs = _harness.ProcessRunner.RunAsync(TestHost.ChildRequest("work-in-silence") with { Contained = true }, token);
            began.SetResult(ChildrenTake.Current!);
            await runs;
            return new AgentMeasureAnswer(Measured: true, Passed: true, "passed", null, null);
        }));

        var asked = runtime.ServeAsync(Request("m1", AgentMeasureSupport.ToolName, ("leg", "windows"), ("cell", "the cell")), Token);
        var takes = await began.Task.WaitAsync(TestBound.Hang, Token);
        await clock.WaitingAsync().WaitAsync(TestBound.Hang, Token);
        await TestWaits.UntilAsync(() => takes.Worked() >= TimeSpan.FromSeconds(1), Token, seen: () => $"it used {takes.Worked()}");
        clock.Advance(AgentToolRuntime.AnswersWithin);

        Assert.Matches(@"\Ameasure still runs, 4m00s in; what runs of it on this machine used \d+\.\d s of the processor in the last 4m00s\. ask wait_call", (await asked.WaitAsync(TestBound.Hang, Token)).Text);
    }

    /// <summary>
    /// Two waits for one call, side by side in one turn, one of them asking for its end: one gives the call's answer, and the
    /// other says it was given. Red where both give it, or the later one meets a call already let go of.
    /// </summary>
    [Fact]
    public async Task TwoWaitsForOneCall_GiveItsAnswerOnce_AndTheOtherSaysSo()
    {
        var clock = new TimerClock([AgentToolRuntime.AnswersWithin]);
        var ended = new TaskCompletionSource<AgentMeasureAnswer>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var runtime = Open(clock: clock, legs: Measuring((_, _) => ended.Task));
        var asked = Call(runtime, AgentMeasureSupport.ToolName, "m1", ("leg", "windows"), ("cell", "the cell"));
        await clock.WaitingAsync().WaitAsync(TestBound.Hang, Token);
        clock.Advance(AgentToolRuntime.AnswersWithin);
        Assert.True((await asked.WaitAsync(TestBound.Hang, Token)).GoesOn);

        var waits = Task.WhenAll(
            Call(runtime, AgentTools.WaitCall, "t1", ("id", "m1")),
            Call(runtime, AgentTools.WaitCall, "t2", ("id", "m1"), (AgentToolRuntime.EndMember, true)));
        ended.SetResult(new AgentMeasureAnswer(Measured: true, Passed: true, "passed", null, null));
        var both = await waits.WaitAsync(TestBound.Hang, Token);

        Assert.Equal("m1", Assert.Single(both, answer => answer.AnswerOf is not null).AnswerOf!.Id);
        Assert.Equal("call 'm1' was answered already, by another wait_call beside this one", Assert.Single(both, answer => answer.AnswerOf is null).Text);
    }

    /// <summary>The end of the run ends a program that goes on past its call's answer, and is over only once the program is. Red where it runs on.</summary>
    [Fact]
    public async Task TheRunsEnd_EndsAProgramThatGoesOn()
    {
        var clock = new TimerClock([AgentToolRuntime.AnswersWithin]);
        var over = false;
        var runtime = Open(clock: clock, legs: Measuring(async (_, token) =>
        {
            try
            {
                await Task.Delay(Timeout.Infinite, token);
                throw new InvalidOperationException("it ended by itself");
            }
            finally
            {
                over = true;
            }
        }));

        var asked = runtime.ServeAsync(Request("m1", AgentMeasureSupport.ToolName, ("leg", "windows"), ("cell", "the cell")), Token);
        await clock.WaitingAsync().WaitAsync(TestBound.Hang, Token);
        clock.Advance(AgentToolRuntime.AnswersWithin);
        Assert.True((await asked.WaitAsync(TestBound.Hang, Token)).GoesOn);
        Assert.False(over);

        await runtime.DisposeAsync().AsTask().WaitAsync(TestBound.Hang, Token);
        Assert.True(over);
    }

    /// <summary>
    /// A listing asked for a name answers what holds it alone, in any case: a unit so named whole, and of any other its tests
    /// so named; and says how many of the leg's units those are, so none found is told from a leg with none.
    /// </summary>
    [Fact]
    public void AListingAskedForAName_AnswersWhatHoldsItAlone_AndOfHowMany()
    {
        var listing = new AgentTestListing([new("Shop.CartTests", ["Shop.CartTests.Adds", "Shop.CartTests.Drops"]), new("Shop.BoxTests", ["Shop.BoxTests.OpensACart", "Shop.BoxTests.Shuts"]) { Off = ["Shop.BoxTests.Shuts"] }, new("Shop.Else", ["Shop.Else.Is"])], null);
        var call = new AgentListTestsCall("l1", "native", "records") { Name = "cart" };
        var held = listing.Holding(call.Name);

        Assert.Equal(["Shop.CartTests: Shop.CartTests.Adds, Shop.CartTests.Drops", "Shop.BoxTests: Shop.BoxTests.OpensACart"], held.Units!.Select(unit => $"{unit.Name}: {string.Join(", ", unit.Tests)}"));
        Assert.Empty(held.Units![1].Off);
        Assert.Equal(("cart", "2 of the leg's 3 unit(s)"), (AgentLegCalls.ListedSaid(call, held)["name"]!.GetValue<string>(), AgentLegCalls.ListedSaid(call, held)["holding"]!.GetValue<string>()));
        Assert.Equal("none of the leg's 3 unit(s)", AgentLegCalls.ListedSaid(call, listing.Holding("absent"))["holding"]!.GetValue<string>());
        Assert.Same(listing, listing.Holding(null));
        Assert.False(AgentLegCalls.ListedSaid(call, listing).ContainsKey("holding"));
    }

    /// <summary>
    /// The run's measure tool, where its run is given one: offered among the harness's own to a ground given run - one
    /// that is not is not offered it, nor is the run's reporter, by the one rule the Claude Code client
    /// serves it by - standing alone in its turn (Barrier), for a measurement is a build and a test run, never a read
    /// beside others. Its call is handed its own id, as the stored stream records it, and where its records go - the
    /// call's own folder of the step's directory, by that id - and is answered with what the cell showed - a red leg's entry
    /// among it - the leg, the variant, the filter and the cell said back with where the run's records and the call's are, so a record's
    /// <c>measuredBy</c> cites a call whose input the run's stored stream holds whole; what it answered is kept, masked,
    /// in the call's own records, read back by the id alone. A cell that could not be measured is a failed call carrying
    /// the reason, which the agent names unmeasured; a call of another tool, or an id no measure call made, has no record,
    /// and a record that names no cell reads as none.
    /// </summary>
    [Fact]
    public async Task TheRunsMeasureTool_IsOfferedToAGroundThatRunsCommands_AndItsCallAnswersWhatTheCellShowed()
    {
        AgentMeasureCall? asked = null;
        var runtime = Open(
            mask: new Masking("s3cr3t-value", "***"),
            legs: Measuring((call, _) =>
            {
                asked = call;
                return Task.FromResult(call.Cell switch
                {
                    "the good cell" => new AgentMeasureAnswer(Measured: true, Passed: true, "passed", "the tests passed with s3cr3t-value", null) { RunDirectory = "/runs/r1" },
                    "the red cell" => new AgentMeasureAnswer(Measured: true, Passed: false, "failed", "a test failed", null)
                    {
                        RunDirectory = "/runs/r2",
                        Red = new JsonObject { ["leg"] = "windows", ["phase"] = "test", ["tail"] = new JsonArray("boom with s3cr3t-value") },
                    },
                    _ => new AgentMeasureAnswer(false, false, string.Empty, null, "the tree's lock was held"),
                });
            }));

        Assert.Contains(AgentMeasureSupport.ToolName, runtime.Tools.Select(tool => tool.Name));
        Assert.DoesNotContain(AgentMeasureSupport.ToolName, Open(capabilities: [AgentCapability.Read], legs: Measuring((_, _) => Task.FromResult(new AgentMeasureAnswer(true, true, "passed", null, null)))).Tools.Select(tool => tool.Name));
        Assert.DoesNotContain(AgentMeasureSupport.ToolName, Open(reporterRoot: _worktree, legs: Measuring((_, _) => Task.FromResult(new AgentMeasureAnswer(true, true, "passed", null, null)))).Tools.Select(tool => tool.Name));

        // It stands alone: after every call before it and before every call after - holding none of the main tree's lock
        // as it is served, for its legs take it themselves once admitted.
        Assert.True(runtime.Alone(new AgentToolCallRequest("call_2", AgentMeasureSupport.ToolName, """{"leg":"windows","cell":"x"}""")));
        Assert.False(runtime.Locks(new AgentToolCallRequest("call_3", AgentMeasureSupport.ToolName, """{"leg":"windows","cell":"x"}""")));

        var passed = await Call(runtime, AgentMeasureSupport.ToolName, "toolu_01:A", ("leg", "windows"), ("tests", new[] { "Shape", "Shop.CartTests.Adds" }), ("cell", "the good cell"));
        var records = Path.Combine(_step, AgentMeasureSupport.RecordsDirectoryName, AgentCallRecords.NameOf("toolu_01:A"));

        Assert.True(passed.Ok, passed.Text);
        Assert.Equal(("toolu_01:A", "windows", "the good cell", records), (asked!.Id, asked.Leg, asked.Cell, asked.Records));
        Assert.Equal(["Shape", "Shop.CartTests.Adds"], asked.Tests);

        // The call is handed what the agent may read, by which a red leg's log is named in its answer or left out of it.
        Assert.Equal(Path.Combine(_worktree, "build", "test.log"), asked.LogNamed(Path.Combine(_worktree, "build", "test.log")));
        Assert.Equal(KeptResults.HandedId(_step, Path.Combine(Path.GetDirectoryName(_main)!, "elsewhere", "test.log")), asked.LogNamed(Path.Combine(Path.GetDirectoryName(_main)!, "elsewhere", "test.log")));

        // And by which its digest is kept whole for the id that names the log, read item by item - a log it opens by its path too.
        var digested = DssHarness.Core.Results.ResultDigest.Of([new DssHarness.Core.Results.Diagnostic("gcc", "error", null, "boom", "a.c", 1)], [], []);
        var tested = Path.Combine(_worktree, "build", "test.log");

        Assert.Equal(KeptResults.HandedId(_step, tested), asked.DigestRead(tested, digested));
        Assert.Equal(digested.Document().ToJsonString(), KeptResults.Of(_harness.FileSystem, _step).DigestOf(KeptResults.HandedId(_step, tested))!.Value.Digest.Document().ToJsonString());
        Assert.Equal(records, AgentMeasureSupport.RecordsOf(_step, "toolu_01:A"));
        Assert.Equal(Path.Combine(records, AgentMeasureSupport.RecordFileName), AgentMeasureSupport.RecordFileOf(_step, "toolu_01:A"));

        var said = JsonNode.Parse(passed.Text)!;

        Assert.Equal(
            new JsonObject
            {
                ["leg"] = "windows",
                ["tests"] = new JsonArray("Shape", "Shop.CartTests.Adds"),
                ["cell"] = "the good cell",
                ["result"] = "passed",
                ["verdict"] = "passed",
                ["detail"] = "the tests passed with ***",
                ["runDirectory"] = "/runs/r1",
                ["records"] = records,
            }.ToJsonString(),
            said.ToJsonString());

        // What it answered, kept masked in the call's own records and read back by its id alone.
        Assert.Equal(said.ToJsonString(), AgentMeasureSupport.RecordOf(_harness.FileSystem, _step, "toolu_01:A")!.ToJsonString());
        Assert.DoesNotContain("s3cr3t-value", File.ReadAllText(Path.Combine(records, AgentMeasureSupport.RecordFileName)), StringComparison.Ordinal);

        var unmeasured = await Call(runtime, AgentMeasureSupport.ToolName, "call_2", ("leg", "windows"), ("cell", "the held cell"));

        Assert.False(unmeasured.Ok);
        Assert.Empty(asked.Tests);

        var held = JsonNode.Parse(unmeasured.Text)!;

        Assert.Equal("[]", held["tests"]!.ToJsonString());

        Assert.Equal("unmeasured", held!["result"]!.GetValue<string>());
        Assert.Equal("the tree's lock was held", held["reason"]!.GetValue<string>());
        Assert.Null(held["runDirectory"]);
        Assert.Equal("unmeasured", AgentMeasureSupport.RecordOf(_harness.FileSystem, _step, "call_2")!["result"]!.GetValue<string>());

        // A red leg's answer holds its entry as a leg step hands it, under red - what the agent reads of the phase that did
        // not pass, its digest among it - masked as the rest of the answer, and kept so in the call's records.
        var red = await Call(runtime, AgentMeasureSupport.ToolName, "call_3", ("leg", "windows"), ("tests", new[] { "Shape" }), ("cell", "the red cell"));
        var redSaid = JsonNode.Parse(red.Text)!;

        Assert.False(red.Ok);
        Assert.Equal(
            new JsonObject
            {
                ["leg"] = "windows",
                ["tests"] = new JsonArray("Shape"),
                ["cell"] = "the red cell",
                ["result"] = "failed",
                ["verdict"] = "failed",
                ["detail"] = "a test failed",
                ["red"] = new JsonObject { ["leg"] = "windows", ["phase"] = "test", ["tail"] = new JsonArray("boom with ***") },
                ["runDirectory"] = "/runs/r2",
                ["records"] = AgentMeasureSupport.RecordsOf(_step, "call_3"),
            }.ToJsonString(),
            redSaid.ToJsonString());
        Assert.Equal(redSaid.ToJsonString(), AgentMeasureSupport.RecordOf(_harness.FileSystem, _step, "call_3")!.ToJsonString());

        // A call of another tool, and an id no call made, leave no measure's record.
        _ = await View(runtime, "nothing-here.txt");
        Assert.Null(AgentMeasureSupport.RecordOf(_harness.FileSystem, _step, "call_1"));
        Assert.Null(AgentMeasureSupport.RecordOf(_harness.FileSystem, _step, "toolu_never"));

        // A record that names no cell reads as none: what a call measured is its cell and its result, both.
        Directory.CreateDirectory(AgentMeasureSupport.RecordsOf(_step, "toolu_cellless"));
        File.WriteAllText(AgentMeasureSupport.RecordFileOf(_step, "toolu_cellless"), """{"leg":"windows","result":"passed"}""" + "\n");

        Assert.Null(AgentMeasureSupport.RecordOf(_harness.FileSystem, _step, "toolu_cellless"));

        Assert.Equal("the red cell", asked.Cell);
    }

    /// <summary>A call of a tool the step was not given is refused, and recorded as every denial is: a line, an event, its end.</summary>
    [Fact]
    public async Task ACallOfAToolNotGiven_IsRefused_AndRecorded()
    {
        var runtime = Open(capabilities: [AgentCapability.Read]);

        var result = await Call(runtime, AgentTools.CreateFile, ("path", "a.txt"), ("content", "x"));

        Assert.False(result.Ok);
        Assert.Equal("'create_file' is no tool this step is given: it is given find_files, git_history, harness_read, read_result, search_files, view_file", result.Text);
        Assert.False(File.Exists(Path.Combine(_worktree, "a.txt")));

        var denied = Assert.Single(_events.All.OfType<PermissionDenied>());
        Assert.Equal((AgentTools.CreateFile, AgentTools.CreateFile, AgentToolRuntime.ToolsRule), (denied.Tool, denied.Subject, denied.Rule));

        var finished = Assert.Single(_events.All.OfType<ToolCallFinished>());
        Assert.Equal(("call_1", false, result.Text), (finished.Id, finished.Ok, finished.Result));

        Assert.Equal((1, 1), (runtime.Tally.Calls, runtime.Tally.Denials));

        runtime.Dispose();
        var line = JsonNode.Parse(Assert.Single(File.ReadAllLines(Path.Combine(_step, AgentCallRecords.DenialsFileName))))!;
        Assert.Equal(AgentToolRuntime.ToolsRule, line["rule"]!.GetValue<string>());
    }

    /// <summary>
    /// A whole number a tool's input gives is read exactly as it is written, never through a double, which reads a number
    /// past 2^53 as another: a range of two such numbers a line apart is told apart, refused naming each as the call gave
    /// it; and one a long does not hold is refused by the schema, whose most is a long's where nothing smaller bounds the
    /// member, in its one wording - the member, the number as written and the bound - the tool never run. Red where a
    /// tool's whole number is read through a double, or a member's schema says no most.
    /// </summary>
    [Fact]
    public async Task AToolsWholeNumber_IsReadExactlyAsWritten_AndOneALongDoesNotHoldIsRefused()
    {
        var runtime = Open();
        const string Usage = "view_file takes path (string), page? (integer), start_line? (integer), end_line? (integer)";
        const string Most = "the most it may be";

        var crossed = await runtime.RunAsync(new AgentToolCallRequest("a", AgentTools.ViewFile, """{"path":"a","start_line":9007199254740993,"end_line":9007199254740992}"""), Token);
        Assert.False(crossed.Ok);
        Assert.Equal("end_line 9007199254740992 is before start_line 9007199254740993", crossed.Text);

        var past = await runtime.RunAsync(new AgentToolCallRequest("b", AgentTools.ViewFile, """{"path":"a","page":1e400}"""), Token);
        Assert.False(past.Ok);
        Assert.False(past.Ran);
        Assert.Equal($"view_file's input does not hold: $.page: 1e400 is more than 9223372036854775807, {Most}; {Usage}", past.Text);

        var wide = await runtime.RunAsync(new AgentToolCallRequest("c", AgentTools.ViewFile, """{"path":"a","start_line":2,"end_line":100000000000000000000}"""), Token);
        Assert.Equal($"view_file's input does not hold: $.end_line: 100000000000000000000 is more than 9223372036854775807, {Most}; {Usage}", wide.Text);
    }

    /// <summary>An input that is no JSON, or does not hold to the tool's schema, fails and says how the tool is called.</summary>
    [Fact]
    public async Task AnInputThatDoesNotHold_Fails_AndSaysHowTheToolIsCalled()
    {
        var runtime = Open();
        const string Usage = "view_file takes path (string), page? (integer), start_line? (integer), end_line? (integer)";

        var missing = await runtime.RunAsync(new AgentToolCallRequest("a", AgentTools.ViewFile, "{}"), Token);
        Assert.False(missing.Ok);
        Assert.Equal($"view_file's input does not hold: $: 'path' is required and missing; {Usage}", missing.Text);

        var extra = await runtime.RunAsync(new AgentToolCallRequest("b", AgentTools.ViewFile, """{"path":"a","more":1}"""), Token);
        Assert.Equal($"view_file's input does not hold: $.more: is said by no property of the schema; {Usage}", extra.Text);

        var typed = await runtime.RunAsync(new AgentToolCallRequest("c", AgentTools.ViewFile, """{"path":7}"""), Token);
        Assert.Equal($"view_file's input does not hold: $.path: 7 is not a string; {Usage}", typed.Text);

        var unread = await runtime.RunAsync(new AgentToolCallRequest("d", AgentTools.ViewFile, "not json"), Token);
        Assert.StartsWith("view_file's input does not read as JSON (", unread.Text, StringComparison.Ordinal);
        Assert.EndsWith(Usage, unread.Text, StringComparison.Ordinal);

        // Half of a surrogate pair the parser lets by, which no string holds: refused with the input, never met by a tool.
        var half = await runtime.RunAsync(new AgentToolCallRequest("e", AgentTools.ViewFile, """{"path":"\ud83d"}"""), Token);
        Assert.False(half.Ok);
        Assert.StartsWith("view_file's input does not read as JSON (", half.Text, StringComparison.Ordinal);
        Assert.EndsWith(Usage, half.Text, StringComparison.Ordinal);

        Assert.Equal(0, runtime.Tally.Denials);
    }

    /// <summary>
    /// A file is viewed numbered, a page at a time - each page saying which of how many it is and how to ask for the next -
    /// or from a line to a line within the page that holds the first, saying how to ask for the rest; a directory is listed.
    /// </summary>
    [Fact]
    public async Task AView_NumbersItsLines_AndListsADirectory()
    {
        Write("a.txt", "one\ntwo\nthree\n");
        Write("long.txt", string.Concat(Enumerable.Range(1, 5000).Select(line => $"l{line}\n")));
        Write("empty.txt", string.Empty);
        Directory.CreateDirectory(Path.Combine(_worktree, "src"));
        File.WriteAllBytes(Path.Combine(_worktree, "bin.dat"), [0x61, 0x00, 0x62]);
        var runtime = Open();

        Assert.Equal("1\tone\n2\ttwo\n3\tthree", (await View(runtime, "a.txt")).Text);
        Assert.Equal("2\ttwo", (await Call(runtime, AgentTools.ViewFile, ("path", "a.txt"), ("start_line", 2), ("end_line", 2))).Text);
        Assert.Equal("3\tthree", (await Call(runtime, AgentTools.ViewFile, ("path", "a.txt"), ("start_line", 3))).Text);
        Assert.Equal("'a.txt' has 3 line(s): start_line 4 is past its end", (await Call(runtime, AgentTools.ViewFile, ("path", "a.txt"), ("start_line", 4))).Text);
        Assert.Equal("end_line 1 is before start_line 2", (await Call(runtime, AgentTools.ViewFile, ("path", "a.txt"), ("start_line", 2), ("end_line", 1))).Text);

        // A number past what a long holds is refused by the tool's schema, the call not run, never a fault.
        var huge = await runtime.RunAsync(new AgentToolCallRequest("h", AgentTools.ViewFile, """{"path":"a.txt","start_line":1e400}"""), Token);
        Assert.False(huge.Ran);
        Assert.Equal(
            $"view_file's input does not hold: $.start_line: 1e400 is more than {long.MaxValue}, the most it may be; "
                + "view_file takes path (string), page? (integer), start_line? (integer), end_line? (integer)",
            huge.Text);

        var first = (await View(runtime, "long.txt")).Text;
        Assert.StartsWith("page 1 of 2 · 5000 results · ask again with page: 2 for the next\n1\tl1\n", first, StringComparison.Ordinal);
        var lastOfFirst = int.Parse(first.Split('\n')[^1].Split('\t')[0], System.Globalization.CultureInfo.InvariantCulture);
        Assert.Equal($"{lastOfFirst}\tl{lastOfFirst}", first.Split('\n')[^1]);

        var second = await Call(runtime, AgentTools.ViewFile, ("path", "long.txt"), ("page", 2));
        Assert.Null(second.File);
        Assert.StartsWith($"page 2 of 2 · the last\n{lastOfFirst + 1}\tl{lastOfFirst + 1}\n", second.Text, StringComparison.Ordinal);
        Assert.EndsWith("\n5000\tl5000", second.Text, StringComparison.Ordinal);
        Assert.Equal("page 3 of 'view_file long.txt': it has 2 pages (1 to 2)", (await Call(runtime, AgentTools.ViewFile, ("path", "long.txt"), ("page", 3))).Text);
        // A page and a line below 1 are refused by the schema, naming the bound, before the file is read.
        const string Usage = "view_file takes path (string), page? (integer), start_line? (integer), end_line? (integer)";
        Assert.Equal($"view_file's input does not hold: $.page: 0 is less than 1, the least it may be; {Usage}", (await Call(runtime, AgentTools.ViewFile, ("path", "long.txt"), ("page", 0))).Text);
        Assert.Equal($"view_file's input does not hold: $.start_line: 0 is less than 1, the least it may be; {Usage}", (await Call(runtime, AgentTools.ViewFile, ("path", "long.txt"), ("start_line", 0))).Text);
        Assert.Equal(
            "page and start_line or end_line are two ways to ask for a part of a file: give page alone, or a range",
            (await Call(runtime, AgentTools.ViewFile, ("path", "long.txt"), ("page", 1), ("start_line", 2))).Text);

        Assert.EndsWith(
            $"{lastOfFirst}\tl{lastOfFirst}\n[lines 1-{lastOfFirst} of 5000; ask again with start_line {lastOfFirst + 1}]",
            (await Call(runtime, AgentTools.ViewFile, ("path", "long.txt"), ("end_line", 5000))).Text,
            StringComparison.Ordinal);
        var rest = (await Call(runtime, AgentTools.ViewFile, ("path", "long.txt"), ("start_line", lastOfFirst + 1))).Text;
        Assert.StartsWith($"{lastOfFirst + 1}\tl{lastOfFirst + 1}\n", rest, StringComparison.Ordinal);
        Assert.EndsWith("\n5000\tl5000", rest, StringComparison.Ordinal);
        Assert.Equal("4999\tl4999\n5000\tl5000", (await Call(runtime, AgentTools.ViewFile, ("path", "long.txt"), ("start_line", 4999), ("end_line", 5000))).Text);

        Assert.Equal("'empty.txt' is empty", (await View(runtime, "empty.txt")).Text);
        Assert.Equal($"'bin.dat' is binary: {EncodedText.BinaryWhy}", (await View(runtime, "bin.dat")).Text);
        Assert.Equal("there is no file or directory at 'nope.txt'", (await View(runtime, "nope.txt")).Text);
        Assert.Equal("./ holds 5 entry(ies):\na.txt\nbin.dat\nempty.txt\nlong.txt\nsrc/", (await View(runtime, ".")).Text);
        Assert.Equal("src/ is empty", (await View(runtime, "src")).Text);
    }

    /// <summary>
    /// A place that could not be looked at is answered so, with why, whatever part of it was asked for: never as a directory
    /// asked for a page, nor as no file there. Red where a failed look is read as a directory.
    /// </summary>
    [Fact]
    public async Task AViewOfAPlaceThatCannotBeLookedAt_SaysWhy_NeverThatItIsADirectory()
    {
        Write("a.txt", "one\n");
        var runtime = Open(fileSystem: new UnlookedAt(new HarnessFactory().FileSystem, Path.Combine(_worktree, "a.txt")));

        Assert.Equal($"'a.txt' could not be looked at: {UnlookedAt.Why}", (await View(runtime, "a.txt")).Text);
        Assert.Equal($"'a.txt' could not be looked at: {UnlookedAt.Why}", (await Call(runtime, AgentTools.ViewFile, ("path", "a.txt"), ("page", 1))).Text);
    }

    /// <summary>
    /// A directory an agent finds or searches files in that cannot be looked at is not one that is not there, nor one that
    /// holds nothing: each call fails, saying what kept the look. Red where a failed look is read as no directory.
    /// </summary>
    [Fact]
    public async Task ADirectoryThatCannotBeLookedAt_FailsAFindAndASearchOfIt_SayingWhy()
    {
        Write("locked/a.txt", "one\n");
        var runtime = Open(fileSystem: new UnlookedAt(new HarnessFactory().FileSystem, Path.Combine(_worktree, "locked")));

        var found = await Call(runtime, AgentTools.FindFiles, ("pattern", "*"), ("path", "locked"));
        var searched = await Call(runtime, AgentTools.SearchFiles, ("pattern", "one"), ("path", "locked"));

        Assert.Equal((false, $"{AgentTools.FindFiles} failed: {UnlookedAt.Why}"), (found.Ok, found.Text));
        Assert.Equal((false, $"{AgentTools.SearchFiles} failed: {UnlookedAt.Why}"), (searched.Ok, searched.Text));
    }

    /// <summary>
    /// A viewed file its reader refuses in words of its own - which name the file's path, as a reader's may name any - is
    /// said in the one shape a file that does not read is said in: the file as its path is said, and that its reader
    /// refused what it holds, never in the reader's words. Red where a view says a refusal of no shape in its reader's
    /// words (AgentToolRuntime.ViewUnread, TextUnread.Of).
    /// </summary>
    [Fact]
    public async Task AViewedFileItsReaderRefusesInItsOwnWords_IsSaidInTheOneShape_NeverInTheReadersWords()
    {
        Write("damaged.txt", "a line\nanother line\n");
        var runtime = Open(fileSystem: new ReaderRefuses(_harness.FileSystem, Path.Combine(_worktree, "damaged.txt")));

        var viewed = await View(runtime, "damaged.txt");

        Assert.Equal((false, $"'damaged.txt' does not read: {DssHarness.Core.Pages.TextUnread.ReaderRefused}"), (viewed.Ok, viewed.Text));
        Assert.DoesNotContain(_worktree, viewed.Text, StringComparison.Ordinal);
    }

    /// <summary>
    /// A file of the tree an agent views is paged by its own bytes, numbered, whatever log of pages stands beside it: a log
    /// planted beside it - pages of the file's own bytes for the view's key, laid unnumbered, which stands for it as the
    /// continuation record's log stands for that record - is never read by view_file, nor written to, so each page is the
    /// page a twin of the file with no log beside it gives. Red where view_file takes a text's pages from the log beside
    /// its file (AgentToolRuntime.ViewedAsync).
    /// </summary>
    [Fact]
    public async Task AFileViewedWithALogOfPagesPlantedBesideIt_IsPagedByItsOwnBytes_TheLogNeverReadNorWritten()
    {
        var disk = new PhysicalFileSystem(DssHarness.Core.Platform.FilePermissionsFactory.Create());
        var text = string.Concat(Enumerable.Range(1, 5000).Select(line => $"l{line}\n"));
        Write("long.txt", text);
        Write("twin.txt", text);
        var file = Path.Combine(_worktree, "long.txt");
        var key = PageKey.Of(AgentTools.ViewFile, new JsonObject { ["path"] = file });

        // The log an agent writes beside the file it views: pages of the file's own bytes, unnumbered, for the view's key -
        // standing for the file, as a log beside the continuation record stands for it.
        var planted = await TextPages.LayAppendedAsync(disk.OpenRead, file, laid: null, key, $"{AgentTools.ViewFile} long.txt", KeptResults.Room, Token);
        TextPagesFreshness.KeepBeside(disk, planted, after: null, _ => throw new InvalidOperationException("the log is made anew"), Token);
        var log = TextPagesFreshness.FileOf(file);
        var before = File.ReadAllBytes(log);

        Assert.NotNull(await TextPagesFreshness.KeptBesideAsync(disk, file, key, new FileInfo(file).Length, Token));

        var runtime = Open();
        var first = (await View(runtime, "long.txt")).Text;
        var second = (await Call(runtime, AgentTools.ViewFile, ("path", "long.txt"), ("page", 2))).Text;

        Assert.Equal((await View(runtime, "twin.txt")).Text, first);
        Assert.Equal((await Call(runtime, AgentTools.ViewFile, ("path", "twin.txt"), ("page", 2))).Text, second);
        Assert.StartsWith("page 1 of 2 · 5000 results · ask again with page: 2 for the next\n1\tl1\n", first, StringComparison.Ordinal);
        Assert.Equal(before, File.ReadAllBytes(log));
    }

    /// <summary>
    /// A line of 30 MB - a minified bundle's - is reachable page by page: page 1 gives its first piece numbered and marked
    /// where it goes on, each page after it the next piece, marked where it went on and goes on, and the pieces, read
    /// one after another, are the line whole; a range that starts at it says on which page it goes on.
    /// </summary>
    [Fact]
    public async Task AThirtyMegabyteLine_IsReachablePageByPage()
    {
        var line = string.Concat(Enumerable.Range(0, 30 * 1024 * 1024 / 8).Select(at => (at % 100_000_000).ToString("D8", System.Globalization.CultureInfo.InvariantCulture)));
        Write("bundle.min.js", line + "\nafter\n");
        var runtime = Open();

        var first = await View(runtime, "bundle.min.js");
        var header = first.Text.Split('\n')[0];
        var pages = int.Parse(header.Split(' ')[3], System.Globalization.CultureInfo.InvariantCulture);
        Assert.Equal($"page 1 of {pages} · 2 results · ask again with page: 2 for the next", header);
        Assert.True(pages > 1000, $"a 30 MB line is {pages} pages");
        Assert.Null(first.File);

        var given = new StringBuilder();
        var piece = first.Text.Split('\n')[1];
        Assert.StartsWith("1\t", piece, StringComparison.Ordinal);
        Assert.EndsWith("…", piece, StringComparison.Ordinal);
        given.Append(piece[2..^1]);

        for (var page = 2; page <= pages; page++)
        {
            var text = (await Call(runtime, AgentTools.ViewFile, $"page_{page}", ("path", "bundle.min.js"), ("page", page))).Text;
            Assert.True(text.Length <= DssHarness.Core.Pages.PageRoom.ModelAnswer, $"page {page} is {text.Length} characters");
            var body = text.Split('\n')[1];

            // Each page goes on with the line's next piece, until a page begins with the line after it.
            if (body.StartsWith('…'))
            {
                given.Append(body.EndsWith('…') ? body[1..^1] : body[1..]);
            }
            else
            {
                Assert.Equal(("2\tafter", pages), (body, page));
            }

            if (page == pages)
            {
                Assert.EndsWith("\n2\tafter", text, StringComparison.Ordinal);
            }
        }

        Assert.Equal(line, given.ToString());
        Assert.Equal(
            $"1\t{piece[2..]}\n[line 1 goes on: ask again with page: 2]",
            (await Call(runtime, AgentTools.ViewFile, ("path", "bundle.min.js"), ("start_line", 1), ("end_line", 1))).Text);
    }

    /// <summary>
    /// A directory's entries are given whole, every one, from a start to an end where they are given: a listing longer
    /// than a page is the call's answer kept whole and given as its first page, every page of it by read_result.
    /// </summary>
    [Fact]
    public async Task ADirectoryOfManyEntries_IsGivenWhole_APageAtATime()
    {
        var names = Enumerable.Range(0, 400).Select(at => $"{at:D4}{new string('n', 116)}").ToList();

        foreach (var name in names)
        {
            Write(Path.Combine("many", name), string.Empty);
        }

        var runtime = Open();
        var heading = "many/ holds 400 entry(ies):";

        var listed = await Call(runtime, AgentTools.ViewFile, "listing", ("path", "many"));
        Assert.Equal(AgentCallRecords.ResultFile(_step, "listing"), listed.File);
        Assert.Equal($"{heading}\n{string.Join('\n', names)}", File.ReadAllText(listed.File!));
        Assert.StartsWith("page 1 of 2 · 401 results · ask read_result with id: 'listing', page: 2 for the next", listed.Text, StringComparison.Ordinal);

        var next = await Call(runtime, AgentTools.ViewFile, ("path", "many"), ("start_line", 399), ("end_line", 400));
        Assert.Equal($"{heading}\n{string.Join('\n', names.Skip(398))}", next.Text);
        Assert.Equal("many/ holds 400 entry(ies): start_line 401 is past its end", (await Call(runtime, AgentTools.ViewFile, ("path", "many"), ("start_line", 401))).Text);
        Assert.Equal(
            "'many/' is a directory, and page is a file's: its entries are given whole, from start_line to end_line where they are given, a page at a time by read_result where they pass one",
            (await Call(runtime, AgentTools.ViewFile, ("path", "many"), ("page", 2))).Text);
    }

    /// <summary>
    /// An edit whose write ends before its file is in place by what it met - the file changed while it was copied through,
    /// or standing now where the agent may not write - and whose file begun then cannot be removed, is answered as what
    /// ended it: changed since viewed, to be viewed again; refused by the policy, in the refusal's own words - the file
    /// begun named after them, never a write that failed. The file stays as it was. Red where the file begun left turns the
    /// edit's own ending into a failure of the write (AgentToolRuntime's edit, read through TemporaryBeside.Ending).
    /// </summary>
    /// <param name="moved">Whether the file changed as it was copied through, rather than standing where the agent may not write.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AnEditEndedByWhatItMet_WhoseFileBegunCannotBeRemoved_IsAnsweredAsWhatEndedIt_TheFileBegunNamed(bool moved)
    {
        var file = Path.Combine(_worktree, "a.txt");
        var elsewhere = Path.Combine(_outside, "x.txt");
        File.WriteAllText(elsewhere, "x");

        // As it is answered where its file begun goes, and then where it cannot.
        var plain = await EditedMeanwhile(file, moved, elsewhere, held: false);
        var left = await EditedMeanwhile(file, moved, elsewhere, held: true);
        var begun = Assert.Single(Directory.GetFiles(_worktree, "a.txt.tmp-*"));

        if (moved)
        {
            Assert.Equal((false, AgentToolRuntime.ChangedSinceViewed), (plain.Ok, plain.Text));
        }
        else
        {
            Assert.False(plain.Ok);
            Assert.StartsWith(
                $"'{file}' was opened as '{elsewhere}', where a link put on its way after it was decided leads; nothing was read: '{elsewhere}' is where the open file stands, outside the writable roots of this agent: ",
                plain.Text,
                StringComparison.Ordinal);
        }

        Assert.Equal(
            (false, $"{ReportText.Sentence(plain.Text)} Then, met beside it: '{begun}', the temporary copy made for '{file}', could not be removed: the file begun is held."),
            (left.Ok, left.Text));
        Assert.Equal(moved ? "one\ntwo\nthree\n" : "one\ntwo\n", Read("a.txt"));
    }

    /// <summary>
    /// On Windows, an edit of a file another program holds waits for it and lands once it is let go; one the other program
    /// wrote meanwhile is answered as a file changed since it was viewed, what it wrote kept. Red where the write is tried
    /// once, or lands over what was written during the wait.
    /// </summary>
    /// <param name="written">Whether the other program writes the file before it lets it go.</param>
    /// <param name="before">Whether it does so before the edit's first try, once the edit has read the file, rather than while the edit waits.</param>
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task AnEditOfAFileAnotherProgramHolds_WaitsForIt_AndNeverLandsOverWhatItWrote(bool written, bool before)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows refuses a rename over a file another program holds.");

        Write("a.txt", "one\ntwo\n");
        FileStream? writer = null;
        var runtime = Open(fileSystem: new WrittenOnceCopied(_harness.FileSystem, () =>
        {
            if (before)
            {
                writer?.Write("another's\n"u8);
                writer?.Flush();
            }
        }));
        Assert.True((await View(runtime, "a.txt")).Ok);
        using var holder = new FileStream(Path.Combine(_worktree, "a.txt"), FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite);
        writer = holder;
        var told = 0;
        AgentToolCallResult answered;

        using (DssHarness.Core.Waiting.Waits.TellingTo(_ =>
        {
            if (++told == 2)
            {
                if (written && !before)
                {
                    holder.Write("another's\n"u8);
                }

                holder.Dispose();
            }
        }))
        {
            answered = await Replace(runtime, "a.txt", "two", "2");
        }

        // Written before its first try, the edit is told so by its second, the holder there still.
        holder.Dispose();
        Assert.Equal(before ? 1 : 2, told);
        Assert.Equal(!written, answered.Ok);
        Assert.Equal(written ? AgentToolRuntime.ChangedSinceViewed : answered.Text, answered.Text);
        Assert.Equal(written ? "another's\n" : "one\n2\n", Read("a.txt"));
    }

    /// <summary>The real file system, except that <paramref name="copied"/> is called as a held directory first puts a file in place: the edit has read what it replaces, and tries nothing yet.</summary>
    private sealed class WrittenOnceCopied(IFileSystem inner, Action copied) : PassThroughFileSystem(inner)
    {
        private readonly Putting _native = new(copied);

        public override HeldDirectory Hold(string anchor, string directory, bool make, string? asked = null) => HeldDirectory.Hold(_native, anchor, directory, make, asked);

        private sealed class Putting(Action first) : PassThroughNative
        {
            private bool _put;

            public override void Replace(Microsoft.Win32.SafeHandles.SafeFileHandle parent, string temporary, Microsoft.Win32.SafeHandles.SafeFileHandle written, string name, string path)
            {
                if (!_put)
                {
                    _put = true;
                    first();
                }

                base.Replace(parent, temporary, written, name, path);
            }
        }
    }

    /// <summary>
    /// An edit whose write ends before its file is in place by a place the harness cannot look into - met as the write
    /// opens the file again to copy it through - and whose file begun then cannot be removed, is no fault of a tool's told
    /// the model: the call raises, carrying the place, to end the command 13 naming it, the file begun said after it -
    /// never answered as a failed call the run goes on past. The file stays as it was. Red where a refusal carrying a
    /// place is taken for a tool's fault (AgentToolRuntime.Faulted).
    /// </summary>
    [Fact]
    public async Task AnEditEndedByAPlaceItCannotLookInto_WhoseFileBegunCannotBeRemoved_RaisesThePlace_NeverAnswered()
    {
        var file = Path.Combine(_worktree, "a.txt");
        var untold = new UntoldPathException(file, _worktree, "this row's file system cannot see past once the file begun is made");
        Write("a.txt", "one\ntwo\n");
        var runtime = Open(fileSystem: new UntoldWhileBegun(_harness.FileSystem, file, untold));
        Assert.True((await View(runtime, "a.txt")).Ok);

        var raised = await Assert.ThrowsAsync<DssHarness.Core.Results.HarnessException>(() => Replace(runtime, "a.txt", "two", "2"));
        var begun = Assert.Single(Directory.GetFiles(_worktree, "a.txt.tmp-*"));
        var meant = DssHarness.Core.Results.KnownCauses.Meaning(untold);

        Assert.Equal(
            (meant.ExitCode, DssHarness.Core.Results.KnownCauses.Then(meant.Message, $"'{begun}', the temporary copy made for '{file}', could not be removed: the file begun is held")),
            (raised.ExitCode, raised.Message));
        Assert.Same(untold, raised.Untold);
        Assert.Equal("one\ntwo\n", Read("a.txt"));
    }

    /// <summary>
    /// What a replace in <paramref name="file"/> answers, the file as it was viewed, where it changes as its file begun is
    /// made - <paramref name="moved"/> - or else stands at <paramref name="elsewhere"/> once opened again, its file begun
    /// held where <paramref name="held"/> says so. Its runtime is closed once it answers, so the step's records - the log of
    /// its denials, which one writer holds at a time - are free for the next runtime of the step, as a step's are.
    /// </summary>
    private async Task<AgentToolCallResult> EditedMeanwhile(string file, bool moved, string elsewhere, bool held)
    {
        Write("a.txt", "one\ntwo\n");
        using var runtime = Open(fileSystem: new MetWhileBegun(_harness.FileSystem, file, moved, elsewhere, held));
        Assert.True((await View(runtime, "a.txt")).Ok);

        return await Replace(runtime, "a.txt", "two", "2");
    }

    /// <summary>A path outside the agent's roots is refused by them; one inside a read-only root is read, and said whole.</summary>
    [Fact]
    public async Task AViewOutsideTheRoots_IsRefused_AndARootOfReadingIsRead()
    {
        File.WriteAllText(Path.Combine(_outside, "x.txt"), "x");
        File.WriteAllText(Path.Combine(_main, "m.txt"), "m");
        var runtime = Open();

        var outside = await View(runtime, Path.Combine(_outside, "x.txt"));
        Assert.False(outside.Ok);
        Assert.StartsWith($"'{Path.Combine(_outside, "x.txt")}' is outside the roots of this agent: ", outside.Text, StringComparison.Ordinal);
        Assert.Equal(ConfinedPaths.RootsRule, Assert.Single(_events.All.OfType<PermissionDenied>()).Rule);

        Assert.Equal("1\tm", (await View(runtime, Path.Combine(_main, "m.txt"))).Text);
    }

    /// <summary>
    /// An edit needs its file viewed first, as it stands: never viewed or changed since is refused, nothing written; the
    /// runtime's own write is known, so a second edit needs no view between.
    /// </summary>
    [Fact]
    public async Task AnEdit_NeedsItsFileViewedAsItStands()
    {
        Write("a.txt", "one\ntwo\n");
        var runtime = Open();

        Assert.Equal(AgentToolRuntime.NeverViewed, (await Replace(runtime, "a.txt", "two", "2")).Text);
        Assert.Equal("one\ntwo\n", Read("a.txt"));

        await View(runtime, "a.txt");
        var replaced = await Replace(runtime, "a.txt", "two", "2");
        Assert.True(replaced.Ok);
        Assert.Equal("edited 'a.txt': 2 line(s) now", replaced.Text);

        Assert.True((await Replace(runtime, "a.txt", "one", "1")).Ok);
        Assert.Equal("1\n2\n", Read("a.txt"));

        Write("a.txt", "changed\n");
        Assert.Equal(AgentToolRuntime.ChangedSinceViewed, (await Replace(runtime, "a.txt", "changed", "x")).Text);
        Assert.Equal(AgentToolRuntime.ChangedSinceViewed, (await Call(runtime, AgentTools.InsertInFile, ("path", "a.txt"), ("line", 1), ("text", "zero"))).Text);
        Assert.Equal("changed\n", Read("a.txt"));

        await View(runtime, "a.txt");
        Assert.True((await Call(runtime, AgentTools.InsertInFile, ("path", "a.txt"), ("line", 1), ("text", "zero"))).Ok);
        Assert.True((await Call(runtime, AgentTools.InsertInFile, ("path", "a.txt"), ("line", 3), ("text", "end"))).Ok);
        Assert.Equal("zero\nchanged\nend\n", Read("a.txt"));
        Assert.Equal("line is 9, and the file has 3 line(s): give 1 to 4, one past the last to append", (await Call(runtime, AgentTools.InsertInFile, ("path", "a.txt"), ("line", 9), ("text", "x"))).Text);

        // A line below 1 is the schema's to refuse, before the file is read; one past the file's end is the file's.
        Assert.Equal(
            "insert_in_file's input does not hold: $.line: 0 is less than 1, the least it may be; insert_in_file takes path (string), line (integer), text (string)",
            (await Call(runtime, AgentTools.InsertInFile, ("path", "a.txt"), ("line", 0), ("text", "x"))).Text);
        Assert.Equal("zero\nchanged\nend\n", Read("a.txt"));
    }

    /// <summary>
    /// A file link out of the roots - a tracked notes.md leading to a key under the home - is read, written and searched by
    /// no tool: a view, a replace, an insert and an overwrite refuse it by where it leads, nothing written, and a search and
    /// a find never list a link, so the text it leads to is in no answer.
    /// </summary>
    [Fact]
    public async Task AFileLinkOutOfTheRoots_IsReachedByNoTool()
    {
        var key = Path.Combine(_outside, "id_rsa");
        var notes = Path.Combine(_worktree, "notes.md");
        File.WriteAllText(key, "BEGIN PRIVATE KEY");
        Write("plain.md", "BEGIN nothing");
        TestLinks.OrSkip(() => File.CreateSymbolicLink(notes, key));
        var runtime = Open();
        var unread = $"'{notes}' leads to '{key}', outside the roots of this agent: {_worktree}, {_main}";
        var unwritten = $"'{notes}' leads to '{key}', outside the writable roots of this agent: {_worktree}";

        foreach (var (answer, refused) in new[]
        {
            (await View(runtime, "notes.md"), unread),
            (await Replace(runtime, "notes.md", "BEGIN", "END"), unwritten),
            (await Call(runtime, AgentTools.InsertInFile, ("path", "notes.md"), ("line", 1), ("text", "x")), unwritten),
            (await Call(runtime, AgentTools.CreateFile, ("path", "notes.md"), ("content", "x"), ("overwrite", true)), unwritten),
        })
        {
            Assert.Equal((false, refused), (answer.Ok, answer.Text));
        }

        Assert.Equal("plain.md\n 1: BEGIN nothing", (await Call(runtime, AgentTools.SearchFiles, ("pattern", "BEGIN"))).Text);
        Assert.Equal("plain.md", (await Call(runtime, AgentTools.FindFiles, ("pattern", "*.md"))).Text);
        Assert.Equal("BEGIN PRIVATE KEY", File.ReadAllText(key));
        Assert.Equal([ConfinedPaths.RootsRule, ConfinedPaths.RootsRule, ConfinedPaths.RootsRule, ConfinedPaths.RootsRule], _events.All.OfType<PermissionDenied>().Select(denied => denied.Rule));
    }

    /// <summary>
    /// A defect of the tool's own - a guard's refusal of a null or of a value out of its range, as a record's line holding a
    /// line break is - is raised, never told the model as the tool's failure; a file system's fault is told it.
    /// </summary>
    [Fact]
    public async Task ADefectOfTheToolsOwn_IsRaised_NeverToldTheModel()
    {
        Write("null.txt", "x");
        Write("range.txt", "x");
        Write("held.txt", "x");
        var runtime = Open(fileSystem: new FaultingStandings(_harness.FileSystem));

        await Assert.ThrowsAsync<ArgumentNullException>(() => View(runtime, "null.txt"));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => View(runtime, "range.txt"));

        var told = await View(runtime, "held.txt");
        Assert.Equal((false, "view_file failed: it is held by another process"), (told.Ok, told.Text));
    }

    /// <summary>A replace says why it would not: text not there, there more than once, empty, or the same as its replacement.</summary>
    [Fact]
    public async Task AReplace_SaysWhyItWouldNot()
    {
        Write("a.txt", "x\nx\ny\n");
        var runtime = Open();
        await View(runtime, "a.txt");

        Assert.Equal("old_string is not in the file: view it again, and give the text exactly as it stands", (await Replace(runtime, "a.txt", "z", "w")).Text);
        Assert.Equal("old_string stands twice in the file: give more of the text around it so it stands once, or replace_all: true", (await Replace(runtime, "a.txt", "x", "w")).Text);
        Assert.Equal("old_string is empty: give the text to replace, as the file holds it", (await Replace(runtime, "a.txt", string.Empty, "w")).Text);
        Assert.Equal("old_string and new_string are the same: nothing would change", (await Replace(runtime, "a.txt", "y", "y")).Text);

        Assert.True((await Call(runtime, AgentTools.ReplaceInFile, ("path", "a.txt"), ("old_string", "x"), ("new_string", "w"), ("replace_all", true))).Ok);
        Assert.Equal("w\nw\ny\n", Read("a.txt"));
    }

    /// <summary>An edit keeps the file's encoding, its mark and its CR LF endings, text given with LF written in them.</summary>
    [Fact]
    public async Task AnEdit_KeepsTheFilesEncodingAndEndings()
    {
        var path = Path.Combine(_worktree, "w.txt");
        File.WriteAllBytes(path, [0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes("a\r\nb\r\n")]);
        var runtime = Open();
        await View(runtime, "w.txt");

        Assert.True((await Replace(runtime, "w.txt", "a\nb", "x\ny\nz")).Ok);

        Assert.Equal([0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes("x\r\ny\r\nz\r\n")], File.ReadAllBytes(path));
    }

    /// <summary>A file is created in UTF-8 with no mark, the directories on its way made; one there is written over only when asked.</summary>
    [Fact]
    public async Task CreateFile_WritesANewFile_AndOverwritesOnlyWhenAsked()
    {
        var runtime = Open();

        var made = await Call(runtime, AgentTools.CreateFile, ("path", "deep/er/new.txt"), ("content", "hi\n"));
        Assert.Equal("wrote 'deep/er/new.txt' (3 bytes)", made.Text);
        Assert.Equal("hi\n"u8.ToArray(), File.ReadAllBytes(Path.Combine(_worktree, "deep", "er", "new.txt")));

        Assert.Equal("'deep/er/new.txt' is there already: overwrite: true writes over it", (await Call(runtime, AgentTools.CreateFile, ("path", "deep/er/new.txt"), ("content", "x"))).Text);
        Assert.True((await Call(runtime, AgentTools.CreateFile, ("path", "deep/er/new.txt"), ("content", "x"), ("overwrite", true))).Ok);
        Assert.Equal("x", Read("deep/er/new.txt"));
        Assert.Equal("'deep' is a directory", (await Call(runtime, AgentTools.CreateFile, ("path", "deep"), ("content", "x"))).Text);

        // A file the runtime wrote is one the agent knows: it is edited with no view between.
        Assert.True((await Replace(runtime, "deep/er/new.txt", "x", "y")).Ok);

        Assert.Equal(3, runtime.Tally.FilesWritten);
    }

    /// <summary>A write outside the writable roots, or against a Write rule, is refused, nothing made on its way.</summary>
    [Fact]
    public async Task AWrite_IsRefused_ByTheRootsAndTheRules()
    {
        var runtime = Open(restrictions: [Restriction("Write(locked/**)")]);

        var readOnly = await Call(runtime, AgentTools.CreateFile, ("path", Path.Combine(_main, "x.txt")), ("content", "x"));
        Assert.Equal($"'{Path.Combine(_main, "x.txt")}' is outside the writable roots of this agent: {_worktree}", readOnly.Text);

        var locked = await Call(runtime, AgentTools.CreateFile, ("path", "locked/x.txt"), ("content", "x"));
        Assert.Matches(@"^'.+' is denied by Write\(locked/\*\*\), a restriction of .+$", locked.Text);

        var denials = _events.All.OfType<PermissionDenied>().ToList();
        Assert.Equal([ConfinedPaths.RootsRule, "Write(locked/**)"], denials.Select(denial => denial.Rule));
        Assert.Equal("locked/x.txt", denials[1].Subject);
        Assert.False(File.Exists(Path.Combine(_main, "x.txt")));
        Assert.False(Directory.Exists(Path.Combine(_worktree, "locked")));
    }

    /// <summary>
    /// A path Claude Code guards is written by no tool of the runtime, which every client's calls reach - made, made a
    /// directory, moved to, or taken away with the directory that holds it - at any depth, each refusal naming the rule;
    /// a neighbour's name is written.
    /// </summary>
    [Fact]
    public async Task NoToolWritesAPathClaudeCodeGuards_AtAnyDepth()
    {
        Write("app/.npmrc", "a=b\n");
        Write("plain/b.txt", "b\n");
        var runtime = Open();
        string Guarded(string rule, params string[] names)
            => $"'{Path.Combine([_worktree, .. names])}' is denied by Write({rule}), a protected path: one Claude Code guards, refused on every client, so a role is not stopped on one where it passes on another";

        foreach (var (tool, members, said) in new (string, (string, object?)[], string)[]
        {
            (AgentTools.CreateFile, [("path", "plain/.envrc"), ("content", "x")], Guarded(".envrc", "plain", ".envrc")),
            (AgentTools.CreateDirectory, [("path", "plain/.vscode")], Guarded(".vscode", "plain", ".vscode")),
            (AgentTools.MovePath, [("from", "plain/b.txt"), ("to", "gradle/wrapper/gradle-wrapper.properties")], Guarded("gradle-wrapper.properties", "gradle", "wrapper", "gradle-wrapper.properties")),
            (AgentTools.DeleteDirectory, [("path", "app"), ("recursive", true)],
                $"'{Path.Combine(_worktree, "app")}' holds '{Path.Combine(_worktree, "app", ".npmrc")}', which may not be taken away: {Guarded(".npmrc", "app", ".npmrc")}"),
        })
        {
            var refused = await Call(runtime, tool, members);

            Assert.Equal((false, said), (refused.Ok, refused.Text));
        }

        Assert.Equal("a=b\n", Read("app/.npmrc"));
        Assert.Equal(["b.txt"], Directory.EnumerateFileSystemEntries(Path.Combine(_worktree, "plain")).Select(Path.GetFileName));
        Assert.False(Path.Exists(Path.Combine(_worktree, "gradle")));
        Assert.True((await Call(runtime, AgentTools.CreateFile, ("path", "plain/x.envrc"), ("content", "x"))).Ok);
    }

    /// <summary>
    /// A second name of a guarded file - a hard link, which leads nowhere: no path tells it from the file's first name - is
    /// a place of its own, and a write there replaces that name alone: the guarded file stays as it was, whichever tool
    /// writes. Red where a write is made into the file that is there, which both names hold.
    /// </summary>
    [Fact]
    public async Task AWriteByASecondNameOfAGuardedFile_LeavesTheGuardedFileAsItWas()
    {
        Write(".envrc", "one\ntwo\n");
        var guarded = Path.Combine(_worktree, ".envrc");

        foreach (var name in new[] { "replaced.txt", "inserted.txt", "written.txt" })
        {
            TestLinks.FileLink(Path.Combine(_worktree, name), guarded);
        }

        var runtime = Open();
        await View(runtime, "replaced.txt");
        await View(runtime, "inserted.txt");

        Assert.True((await Replace(runtime, "replaced.txt", "one", "changed")).Ok);
        Assert.True((await Call(runtime, AgentTools.InsertInFile, ("path", "inserted.txt"), ("line", 1), ("text", "zero"))).Ok);
        Assert.True((await Call(runtime, AgentTools.CreateFile, ("path", "written.txt"), ("content", "x"), ("overwrite", true))).Ok);

        Assert.Equal(["one\ntwo\n", "changed\ntwo\n", "zero\none\ntwo\n", "x"], new[] { ".envrc", "replaced.txt", "inserted.txt", "written.txt" }.Select(Read));
    }

    /// <summary>
    /// No tool of an agent's makes or changes a repository at any depth of its tree, a directory's or a file that names one,
    /// in any letter case, whatever the policy's switches say: each tool that writes refuses a nested one's <c>.git</c>
    /// and every file git reads in it, made, edited, taken away, moved or moved to, and a directory that holds one is neither
    /// moved nor deleted; nothing on the disk changes. What lets a git of the tool's run beside an agent no isolation holds
    /// (<see cref="DssHarness.Core.Git.GitMirrors.InTheWorks"/>).
    /// </summary>
    [Fact]
    public async Task NoToolWritesANestedRepositorysGit_WhateverTheSwitchesSay()
    {
        Write("vendor/lib/.git/config", "[core]\n");
        Write("vendor/lib/a.txt", "a\n");
        Write("plain/b.txt", "b\n");
        var runtime = Open(rules: false);
        var library = Path.Combine(_worktree, "vendor", "lib");
        var config = Path.Combine(library, ".git", "config");

        await View(runtime, "vendor/lib/.git/config");

        string Own(params string[] names) => $"'{Path.Combine([_worktree, .. names])}' is git's own: written by git's verbs and this tool's, never by an agent's file tool, whatever worktreeRules and protectedPaths say";

        foreach (var (tool, members, said) in new (string, (string, object?)[], string)[]
        {
            (AgentTools.CreateFile, [("path", "plain/.git"), ("content", "gitdir: ../made\n")], Own("plain", ".git")),
            (AgentTools.CreateFile, [("path", "plain/deep/er/.GIT/config"), ("content", "[core]\n")], Own("plain", "deep", "er", ".GIT", "config")),
            (AgentTools.CreateFile, [("path", "vendor/lib/.git/config"), ("content", "x"), ("overwrite", true)], Own("vendor", "lib", ".git", "config")),
            (AgentTools.ReplaceInFile, [("path", "vendor/lib/.git/config"), ("old_string", "core"), ("new_string", "x")], Own("vendor", "lib", ".git", "config")),
            (AgentTools.InsertInFile, [("path", "vendor/lib/.git/config"), ("line", 1), ("text", "x")], Own("vendor", "lib", ".git", "config")),
            (AgentTools.CreateDirectory, [("path", "plain/.git/hooks")], Own("plain", ".git", "hooks")),
            (AgentTools.DeleteFile, [("path", "vendor/lib/.git/config")], Own("vendor", "lib", ".git", "config")),
            (AgentTools.DeleteDirectory, [("path", "vendor/lib/.git"), ("recursive", true)], Own("vendor", "lib", ".git")),
            (AgentTools.DeleteDirectory, [("path", "vendor"), ("recursive", true)],
                $"'{Path.Combine(_worktree, "vendor")}' holds '{Path.Combine(library, ".git")}', which may not be taken away: {Own("vendor", "lib", ".git")}"),
            (AgentTools.MovePath, [("from", "plain/b.txt"), ("to", "plain/.git")], Own("plain", ".git")),
            (AgentTools.MovePath, [("from", "plain"), ("to", "other/.git")], Own("other", ".git")),
            (AgentTools.MovePath, [("from", "vendor/lib/.git/config"), ("to", "taken")], Own("vendor", "lib", ".git", "config")),
            (AgentTools.MovePath, [("from", "vendor/lib"), ("to", "moved")],
                $"'{library}' holds '{Path.Combine(library, ".git")}', which may not be taken away: {Own("vendor", "lib", ".git")}"),
        })
        {
            var refused = await Call(runtime, tool, members);

            Assert.Equal((false, said), (refused.Ok, refused.Text));
        }

        Assert.Equal("[core]\n", File.ReadAllText(config));
        Assert.Equal(["b.txt"], Directory.EnumerateFileSystemEntries(Path.Combine(_worktree, "plain")).Select(Path.GetFileName));
        Assert.Equal([".git", "a.txt"], Directory.EnumerateFileSystemEntries(library).Select(Path.GetFileName).Order(StringComparer.Ordinal));
        Assert.Equal((false, false, false), (Path.Exists(Path.Combine(_worktree, "other")), Path.Exists(Path.Combine(_worktree, "taken")), Path.Exists(Path.Combine(_worktree, "moved"))));
        Assert.Equal(0, runtime.Tally.FilesWritten);
    }

    /// <summary>
    /// The directories made on a write's way are part of that write: a step whose writes name a file makes the directories
    /// it needs, though a directory of its own is outside them.
    /// </summary>
    [Fact]
    public async Task TheDirectoriesOnAWritesWay_ArePartOfIt()
    {
        var runtime = Open(writes: ["made/deeper/x.txt"]);

        Assert.Equal("wrote 'made/deeper/x.txt' (1 byte)", (await Call(runtime, AgentTools.CreateFile, ("path", "made/deeper/x.txt"), ("content", "x"))).Text);
        Assert.False((await Call(runtime, AgentTools.CreateDirectory, ("path", "other"))).Ok);
        Assert.Equal("the step's writes", Assert.Single(_events.All.OfType<PermissionDenied>()).Rule);
        Assert.False(Directory.Exists(Path.Combine(_worktree, "other")));
    }

    /// <summary>A directory is made with every one on its way; one there is no error, a file there is.</summary>
    [Fact]
    public async Task CreateDirectory_MakesItsWay()
    {
        Write("f.txt", "x");
        var runtime = Open();

        Assert.Equal("made 'a/b/c'", (await Call(runtime, AgentTools.CreateDirectory, ("path", "a/b/c"))).Text);
        Assert.True(Directory.Exists(Path.Combine(_worktree, "a", "b", "c")));
        Assert.Equal("'a/b/c' is there already", (await Call(runtime, AgentTools.CreateDirectory, ("path", "a/b/c"))).Text);
        Assert.Equal("'f.txt' is a file", (await Call(runtime, AgentTools.CreateDirectory, ("path", "f.txt"))).Text);
    }

    /// <summary>A file is deleted as a write; one not there, or a directory, is an error.</summary>
    [Fact]
    public async Task DeleteFile_DeletesOneFile_AsAWrite()
    {
        Write("a.txt", "x");
        Directory.CreateDirectory(Path.Combine(_worktree, "src"));
        File.WriteAllText(Path.Combine(_main, "m.txt"), "m");
        var runtime = Open(restrictions: [Restriction("Write(kept.txt)")]);
        Write("kept.txt", "k");

        Assert.Equal("deleted 'a.txt'", (await Call(runtime, AgentTools.DeleteFile, ("path", "a.txt"))).Text);
        Assert.False(File.Exists(Path.Combine(_worktree, "a.txt")));
        Assert.Equal("there is no file at 'a.txt'", (await Call(runtime, AgentTools.DeleteFile, ("path", "a.txt"))).Text);
        Assert.Equal("'src' is a directory: delete_directory deletes one", (await Call(runtime, AgentTools.DeleteFile, ("path", "src"))).Text);

        Assert.False((await Call(runtime, AgentTools.DeleteFile, ("path", Path.Combine(_main, "m.txt")))).Ok);
        Assert.False((await Call(runtime, AgentTools.DeleteFile, ("path", "kept.txt"))).Ok);
        Assert.True(File.Exists(Path.Combine(_main, "m.txt")));
        Assert.True(File.Exists(Path.Combine(_worktree, "kept.txt")));
        Assert.Equal(2, runtime.Tally.Denials);
    }

    /// <summary>An empty directory is deleted; one that holds entries only with recursive: true.</summary>
    [Fact]
    public async Task DeleteDirectory_DeletesWhatItHolds_OnlyWhenAsked()
    {
        Directory.CreateDirectory(Path.Combine(_worktree, "empty"));
        Write("full/a.txt", "a");
        Write("full/sub/b.txt", "b");
        var runtime = Open();

        Assert.Equal("deleted 'empty' and the 0 entry(ies) it held", (await Call(runtime, AgentTools.DeleteDirectory, ("path", "empty"))).Text);
        Assert.Equal("'full' holds 3 entry(ies): recursive: true deletes them with it", (await Call(runtime, AgentTools.DeleteDirectory, ("path", "full"))).Text);
        Assert.True(Directory.Exists(Path.Combine(_worktree, "full")));

        Assert.Equal("deleted 'full' and the 3 entry(ies) it held", (await Call(runtime, AgentTools.DeleteDirectory, ("path", "full"), ("recursive", true))).Text);
        Assert.False(Directory.Exists(Path.Combine(_worktree, "full")));
        Assert.Equal("there is no directory at 'full'", (await Call(runtime, AgentTools.DeleteDirectory, ("path", "full"))).Text);
    }

    /// <summary>
    /// A file whose open stands somewhere its path did not lead when it was decided - a link put on its way between the
    /// check and the open - is decided again where the open file stands before a byte passes: a view, an edit and a search
    /// read nothing outside the roots or in a Claude Code directory; and a write whose directory, held, stands outside the
    /// writable roots - moved there since it was decided - lands nothing there, the target as it was. Each refusal is
    /// recorded as every denial is.
    /// </summary>
    [Fact]
    public async Task AFileWhoseOpenStandsElsewhere_IsDecidedAgain_BeforeAByte()
    {
        var claude = Path.Combine(_main, "cc");
        var secret = Path.Combine(_outside, "id_rsa");
        var credential = Path.Combine(claude, ".credentials.json");
        Write("a.txt", "BEGIN plain\n");
        Write("b.txt", "BEGIN kept\n");
        var files = new OpenedElsewhere(_harness.FileSystem, new Dictionary<string, string>(StringComparer.Ordinal) { ["a.txt"] = secret, ["b.txt"] = credential }, _outside);
        var runtime = Open(fileSystem: files, claudeCodeDirectories: [claude]);
        var a = Path.Combine(_worktree, "a.txt");
        var b = Path.Combine(_worktree, "b.txt");
        var c = Path.Combine(_worktree, "c.txt");
        var policy = new AgentPolicy(_harness.FileSystem, _harness.Platform, PolicyGrounds.Of(_worktree, [_main], [_worktree], [], [claude], [], null, null, null, null));

        string Unread(string asked, string opened, string why) => $"'{asked}' was opened as '{opened}', where a link put on its way after it was decided leads; nothing was read: {why}";

        Assert.Equal(
            (false, Unread(a, secret, $"'{secret}' is where the open file stands, outside the roots of this agent: {_worktree}, {_main}")),
            Said(await View(runtime, "a.txt")));
        Assert.Equal((false, Unread(b, credential, policy.Read(credential).Refusal()!.Reason)), Said(await View(runtime, "b.txt")));
        Assert.Equal(
            (false, Unread(a, secret, $"'{secret}' is where the open file stands, outside the writable roots of this agent: {_worktree}")),
            Said(await Replace(runtime, "a.txt", "BEGIN", "END")));
        Assert.Equal(
            (true, $"no line matches, in {ReportText.Counted(0, "file")} read\n{AgentListing.Refused(2)}"),
            Said(await Call(runtime, AgentTools.SearchFiles, ("pattern", "BEGIN"))));

        var landing = Path.Combine(_outside, "c.txt");
        Assert.Equal(
            (false, $"'{c}' would be written as '{landing}', where a link put on its way after it was decided leads; nothing was written: '{landing}' is where the open file stands, outside the writable roots of this agent: {_worktree}"),
            Said(await Call(runtime, AgentTools.CreateFile, ("path", "c.txt"), ("content", "x"))));

        Assert.Equal(["a.txt", "b.txt"], Directory.GetFiles(_worktree).Select(Path.GetFileName).Order(StringComparer.Ordinal));
        Assert.Equal(["BEGIN plain\n", "BEGIN kept\n"], [this.Read("a.txt"), this.Read("b.txt")]);
        Assert.Empty(Directory.GetFiles(_outside));
        Assert.Equal(4, _events.All.OfType<PermissionDenied>().Count());

        static (bool, string) Said(AgentToolCallResult result) => (result.Ok, result.Text);
    }

    /// <summary>
    /// A directory made a real link at the moment a file under it is opened - after the file's path was decided - is met
    /// by where the open file stands, as the system names it, for a view of the file, which reads nothing from where the
    /// link leads; and by the write's own walk to its directory, which opens each directory on the way as itself and meets
    /// the link, so a file written under it is refused naming the link and lands nothing there.
    /// </summary>
    [Fact]
    public async Task ADirectoryMadeALink_AtAFilesOpen_LeadsNoReadOrWriteOutOfTheRoots()
    {
        Write("docs/a.txt", "plain");
        File.WriteAllText(Path.Combine(_outside, "a.txt"), "SECRET");
        var docs = Path.Combine(_worktree, "docs");
        var runtime = Open(fileSystem: new LinkedAtOpen(_harness.FileSystem, docs, _outside));
        var opened = Path.Combine(_outside, "a.txt");

        var view = await View(runtime, "docs/a.txt");

        Assert.Equal(
            (false, $"'{Path.Combine(docs, "a.txt")}' was opened as '{opened}', where a link put on its way after it was decided leads; nothing was read: '{opened}' is where the open file stands, outside the roots of this agent: {_worktree}, {_main}"),
            (view.Ok, view.Text));

        // The link is back to the directory it was: a write under it is begun where the link leads at its open.
        Directory.Delete(docs);
        Directory.Move(docs + "-was", docs);
        var landing = Path.Combine(_outside, "b.txt");

        var written = await Call(runtime, AgentTools.CreateFile, ("path", "docs/b.txt"), ("content", "x"));

        Assert.Equal(
            (false, $"'{Path.Combine(docs, "b.txt")}' is reached through the link '{docs}', which the tool never follows in a place an isolated process writes; nothing was done"),
            (written.Ok, written.Text));
        Assert.False(File.Exists(landing));
        Assert.Equal(["a.txt"], Directory.GetFiles(_outside).Select(Path.GetFileName));
        Assert.Equal("SECRET", File.ReadAllText(opened));
    }

    /// <summary>
    /// A command left running in the background that swaps a directory of the worktree for a link to a place outside every
    /// root, back and forth, while the agent's tools delete in it, move into it and write in it, leads no tool outside: each
    /// acts relative to the directory held from the writable root it was decided in, opened as itself, so a call decided
    /// while the directory was one and acting once the link is there is refused, and the user's file outside stays, nothing
    /// landing beside it.
    /// </summary>
    [Fact]
    public async Task ALinkSwappedOnTheWayWhileTheToolsAct_LeadsNoToolOutOfTheRoots()
    {
        var runtime = Open();
        var x = Path.Combine(_worktree, "x");
        var real = Path.Combine(_worktree, "x-dir");
        var link = Path.Combine(_worktree, "x-link");
        var victim = Path.Combine(_outside, "victim.txt");
        Directory.CreateDirectory(real);
        TestLinks.DirectoryLink(link, _outside);
        File.WriteAllText(victim, "the user's own file");

        using var stop = new CancellationTokenSource();
        var swapper = Task.Run(
            () =>
            {
                static void Try(Action act)
                {
                    try
                    {
                        act();
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        // Held by a call at that instant: the swap goes on with the next step.
                    }
                }

                while (!stop.IsCancellationRequested)
                {
                    Try(() => Directory.Move(real, x));
                    Try(() => Directory.Move(x, real));
                    Try(() => Directory.Move(link, x));
                    Try(() => Directory.Move(x, link));

                    // A directory a call made at x while nothing stood there goes, so the swap can go on.
                    Try(() =>
                    {
                        if (Directory.Exists(real) && Directory.Exists(link) && new DirectoryInfo(x) is { Exists: true, LinkTarget: null })
                        {
                            Directory.Delete(x, recursive: true);
                        }
                    });
                }
            },
            Token);

        var calls = 0;

        try
        {
            for (var until = Environment.TickCount64 + 4000; Environment.TickCount64 < until && Directory.GetFiles(_outside).Length == 1; calls++)
            {
                try
                {
                    File.WriteAllText(Path.Combine(real, "victim.txt"), "the agent's");
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // Moved at that instant: the delete has its own file to find another time.
                }

                File.WriteAllText(Path.Combine(_worktree, "payload.txt"), "payload");
                await Call(runtime, AgentTools.DeleteFile, ("path", "x/victim.txt"));
                await Call(runtime, AgentTools.MovePath, ("from", "payload.txt"), ("to", "x/landed.txt"), ("overwrite", true));
                await Call(runtime, AgentTools.CreateFile, ("path", "x/written.txt"), ("content", "planted"), ("overwrite", true));
            }
        }
        finally
        {
            await stop.CancelAsync();
            await swapper;
        }

        Assert.True(calls > 0);
        Assert.Equal(["victim.txt"], Directory.GetFiles(_outside).Select(Path.GetFileName));
        Assert.Equal("the user's own file", File.ReadAllText(victim));
    }

    /// <summary>
    /// A recursive delete is refused for one of the agent's roots, for a directory that holds a link - whatever it leads
    /// to left whole - for one that holds a path a rule keeps, and for one past the bound of entries.
    /// </summary>
    [Fact]
    public async Task ARecursiveDelete_IsRefused_ForARootALinkARuleAndTheBound()
    {
        File.WriteAllText(Path.Combine(_outside, "kept.txt"), "kept");
        Write("linking/a.txt", "a");
        TestLinks.DirectoryLink(Path.Combine(_worktree, "linking", "away"), _outside);
        Write("guarded/keep.txt", "k");
        Write("guarded/other.txt", "o");
        Directory.CreateDirectory(Path.Combine(_worktree, "many"));

        foreach (var at in Enumerable.Range(0, AgentTools.MostDeletedEntries + 1))
        {
            File.WriteAllText(Path.Combine(_worktree, "many", $"{at}.txt"), string.Empty);
        }

        var runtime = Open(restrictions: [Restriction("Write(guarded/keep.txt)")]);

        var root = await Call(runtime, AgentTools.DeleteDirectory, ("path", "."), ("recursive", true));
        Assert.Equal($"'{_worktree}' is one of this agent's roots, which no tool deletes", root.Text);

        var link = await Call(runtime, AgentTools.DeleteDirectory, ("path", "linking"), ("recursive", true));
        Assert.Equal(
            $"'{Path.Combine(_worktree, "linking")}' holds the link '{Path.Combine(_worktree, "linking", "away")}': no tool acts on a directory that holds a link",
            link.Text);
        Assert.True(File.Exists(Path.Combine(_outside, "kept.txt")));
        Assert.True(File.Exists(Path.Combine(_worktree, "linking", "a.txt")));

        var guarded = await Call(runtime, AgentTools.DeleteDirectory, ("path", "guarded"), ("recursive", true));
        Assert.StartsWith($"'{Path.Combine(_worktree, "guarded")}' holds '{Path.Combine(_worktree, "guarded", "keep.txt")}', which may not be taken away: ", guarded.Text, StringComparison.Ordinal);
        Assert.True(File.Exists(Path.Combine(_worktree, "guarded", "other.txt")));

        var many = await Call(runtime, AgentTools.DeleteDirectory, ("path", "many"), ("recursive", true));
        Assert.Equal($"'{Path.Combine(_worktree, "many")}' holds more than 2000 entries, the most one call of a tool acts on", many.Text);
        Assert.True(Directory.Exists(Path.Combine(_worktree, "many")));

        Assert.Equal(
            [ConfinedPaths.RootsRule, ConfinedPaths.LinksRule, "Write(guarded/keep.txt)", AgentToolRuntime.MostEntriesRule],
            _events.All.OfType<PermissionDenied>().Select(denial => denial.Rule));
    }

    /// <summary>
    /// A step whose writes narrow it takes back what its own builds made: a file a leg tool's build or a runner wrote in its
    /// worktree - one git does not track, that the worktree did not hold as the step's run began - is deleted outside its writes, and a
    /// directory holding only such files with them, on an API client's call and on a call the engine's tool server serves
    /// Claude Code alike, and moved away from where it was made; an untracked file that was there as the step began, and a
    /// file git tracks, are refused, each refusal saying what may be taken back. A write over what the step made leaves a
    /// path standing outside its writes, and stays narrowed. Without the rule a build check's outputs outside the step's
    /// writes stop its item at the fold, asking a person to delete what the agent itself made.
    /// </summary>
    [Fact]
    public async Task AStepWhoseWritesNarrowIt_TakesBackWhatItsOwnBuildsMade_AndNothingElse()
    {
        await _harness.InitializeGitRepositoryAsync(_worktree, Token);
        Write("Makefile", "all:\n");
        Write("notes.txt", "kept\n");
        await _harness.CommitAllAsync(_worktree, "the tracked files", Token);
        Write("old.o", "there before the step");

        var start = await AgentStepStart.OfAsync(
            _harness.FileSystem,
            _harness.GitClient,
            PolicyGrounds.Of(_worktree, [_main], [_worktree], [], [], [], writes: ["Makefile"]),
            _worktree,
            _step,
            _harness.Platform.PathComparison,
            Token);

        Assert.Equal(["old.o"], start!.Untracked);

        var runtime = Open(writes: ["Makefile"], stepStart: start);

        // What a build of the step's made as it ran: a leg tool's, or a runner's that writes the tree.
        Write("calc.o", "made\n");
        Write("str.o", "made\n");
        Write(Path.Combine("obj", "deps.o"), "made\n");

        // A write over what the step made would leave it standing outside the step's writes: refused in a write's words.
        var overwritten = await Call(runtime, AgentTools.CreateFile, ("path", "calc.o"), ("content", "x"), ("overwrite", true));
        Assert.Equal($"'{Path.Combine(_worktree, "calc.o")}' is outside the paths this step may write: Makefile, .temp/**", overwritten.Text);

        Assert.Equal("deleted 'calc.o'", (await Call(runtime, AgentTools.DeleteFile, ("path", "calc.o"))).Text);
        Assert.Equal("deleted 'obj' and the 1 entry(ies) it held", (await runtime.ServeAsync(Request("call_2", AgentTools.DeleteDirectory, ("path", "obj"), ("recursive", true)), Token)).Text);
        Assert.Equal("moved 'str.o' to 'Makefile'", (await Call(runtime, AgentTools.MovePath, ("from", "str.o"), ("to", "Makefile"), ("overwrite", true))).Text);
        Assert.Equal(["Makefile", "README.md", "notes.txt", "old.o"], Directory.EnumerateFileSystemEntries(_worktree).Select(Path.GetFileName).Where(name => name != ".git").Order(StringComparer.Ordinal));
        Assert.Equal("made", Read("Makefile").TrimEnd());

        var before = await Call(runtime, AgentTools.DeleteFile, ("path", "old.o"));
        Assert.Equal(
            $"'{Path.Combine(_worktree, "old.o")}' is outside the paths this step may write: Makefile, .temp/**; {AgentPolicy.OwnMakingSaid} - and this one, or a path in it, was there untracked when the step's run began",
            before.Text);

        var tracked = await Call(runtime, AgentTools.DeleteFile, ("path", "notes.txt"));
        Assert.Equal(
            $"'{Path.Combine(_worktree, "notes.txt")}' is outside the paths this step may write: Makefile, .temp/**; {AgentPolicy.OwnMakingSaid} - and git tracks this one, or ignores it",
            tracked.Text);

        Assert.Equal("there before the step", Read("old.o"));
        Assert.Equal("kept\n", Read("notes.txt"));
        Assert.Equal(["the step's writes", "the step's writes", "the step's writes"], _events.All.OfType<PermissionDenied>().Select(denial => denial.Rule));
    }

    /// <summary>What is moved lets no container's program write it where it is now by an access list of its own, which the work that made it may have given it, a directory with all it holds.</summary>
    [Fact]
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    public async Task MovePath_LeavesNoContainerWritingByAListOfItsOwn()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows lets a container's programs in by an entry's own access list.");
        Write("dir/f.txt", "f");
        var dir = new DirectoryInfo(Path.Combine(_worktree, "dir"));
        var list = dir.GetAccessControl();
        list.AddAccessRule(new(new System.Security.Principal.SecurityIdentifier("S-1-15-2-1"), System.Security.AccessControl.FileSystemRights.FullControl, System.Security.AccessControl.InheritanceFlags.ContainerInherit | System.Security.AccessControl.InheritanceFlags.ObjectInherit, System.Security.AccessControl.PropagationFlags.None, System.Security.AccessControl.AccessControlType.Allow));
        dir.SetAccessControl(list);
        var runtime = Open();

        Assert.True((await Call(runtime, AgentTools.MovePath, ("from", "dir"), ("to", "new/dir"))).Ok);

        foreach (var moved in new[] { "new/dir", "new/dir/f.txt" })
        {
            Assert.DoesNotContain(";;;AC)", new FileInfo(Path.Combine(_worktree, moved)).GetAccessControl().GetSecurityDescriptorSddlForm(System.Security.AccessControl.AccessControlSections.Access), StringComparison.Ordinal);
        }
    }

    /// <summary>What lets a container's programs write it and may not be closed by this user stays where it is, and the move is told as not done.</summary>
    [Fact]
    public async Task MovePath_MovesNothingItMayNotClose()
    {
        Write("theirs/f.txt", "f");
        Write("plain/f.txt", "f");
        var runtime = Open(fileSystem: new PhysicalFileSystem(DssHarness.Core.Platform.FilePermissionsFactory.Create()) { Native = new ClosingRefused("theirs") });

        Assert.False((await Call(runtime, AgentTools.MovePath, ("from", "theirs"), ("to", "new/theirs"))).Ok);
        Assert.Equal((true, false), (Directory.Exists(Path.Combine(_worktree, "theirs")), Directory.Exists(Path.Combine(_worktree, "new", "theirs"))));
        Assert.True((await Call(runtime, AgentTools.MovePath, ("from", "plain"), ("to", "new/plain"))).Ok);
        Assert.True(Directory.Exists(Path.Combine(_worktree, "new", "plain")));
    }

    /// <summary>The system as it is, but that it refuses to close the entry <paramref name="refused"/> to containers, as Windows does who may not write its access list.</summary>
    private sealed class ClosingRefused(string refused) : PassThroughNative
    {
        public override bool ListsLetContainersIn => true;

        public override void CloseToContainers(Microsoft.Win32.SafeHandles.SafeFileHandle parent, string name, WalkedPath path)
        {
            if (name == refused)
            {
                throw new UnauthorizedAccessException($"Access to '{path.Text}' is denied.");
            }

            base.CloseToContainers(parent, name, path);
        }
    }

    /// <summary>A file or a directory is moved, the directories on the way made; a file at the end is replaced only when asked, a directory never.</summary>
    [Fact]
    public async Task MovePath_MovesAFileOrADirectory()
    {
        Write("a.txt", "a");
        Write("c.txt", "c");
        Write("dir/f.txt", "f");
        Directory.CreateDirectory(Path.Combine(_worktree, "there"));
        var runtime = Open();
        await View(runtime, "a.txt");

        Assert.Equal("moved 'a.txt' to 'moved/b.txt'", (await Call(runtime, AgentTools.MovePath, ("from", "a.txt"), ("to", "moved/b.txt"))).Text);
        Assert.Equal("a", Read("moved/b.txt"));
        Assert.False(File.Exists(Path.Combine(_worktree, "a.txt")));

        // What was viewed goes with the file: it is edited at its new place unviewed, and its old place is known no more.
        Assert.True((await Replace(runtime, "moved/b.txt", "a", "b")).Ok);
        Write("a.txt", "a");
        Assert.Equal(AgentToolRuntime.NeverViewed, (await Replace(runtime, "a.txt", "a", "b")).Text);

        Assert.Equal("a file is at 'c.txt': overwrite: true replaces it", (await Call(runtime, AgentTools.MovePath, ("from", "moved/b.txt"), ("to", "c.txt"))).Text);
        Assert.True((await Call(runtime, AgentTools.MovePath, ("from", "moved/b.txt"), ("to", "c.txt"), ("overwrite", true))).Ok);
        Assert.Equal("b", Read("c.txt"));
        Assert.True((await Replace(runtime, "c.txt", "b", "c")).Ok);

        Assert.Equal("a directory is at 'there', and a move never replaces one", (await Call(runtime, AgentTools.MovePath, ("from", "c.txt"), ("to", "there"))).Text);
        Assert.Equal("a file is at 'c.txt', and a directory never replaces one", (await Call(runtime, AgentTools.MovePath, ("from", "dir"), ("to", "c.txt"), ("overwrite", true))).Text);
        Assert.Equal("'dir/sub' is 'dir' or inside it: nothing moves into itself", (await Call(runtime, AgentTools.MovePath, ("from", "dir"), ("to", "dir/sub"))).Text);
        Assert.Equal("there is nothing at 'gone' to move", (await Call(runtime, AgentTools.MovePath, ("from", "gone"), ("to", "x"))).Text);

        await View(runtime, "dir/f.txt");
        Assert.Equal("moved 'dir' to 'new/dir'", (await Call(runtime, AgentTools.MovePath, ("from", "dir"), ("to", "new/dir"))).Text);
        Assert.Equal("f", Read("new/dir/f.txt"));
        Assert.True((await Replace(runtime, "new/dir/f.txt", "f", "g")).Ok);
    }

    /// <summary>
    /// A name changed in its case alone is renamed, a file's and a directory's, where names fold case as where they do not,
    /// what was viewed of it going with it; a directory above it is renamed by no move of what it holds.
    /// </summary>
    [Fact]
    public async Task AMove_RenamesANameInItsCaseAlone()
    {
        Write("readme.md", "r");
        Write("docs/a.md", "a");
        var runtime = Open();
        await View(runtime, "readme.md");

        Assert.Equal("moved 'readme.md' to 'README.md'", (await Call(runtime, AgentTools.MovePath, ("from", "readme.md"), ("to", "README.md"))).Text);
        Assert.True((await Replace(runtime, "README.md", "r", "s")).Ok);
        Assert.Equal("moved 'docs' to 'Docs'", (await Call(runtime, AgentTools.MovePath, ("from", "docs"), ("to", "Docs"))).Text);

        Assert.Equal(["Docs", "README.md"], Directory.EnumerateFileSystemEntries(_worktree).Select(entry => Path.GetFileName(entry)).Order(StringComparer.Ordinal));
        Assert.Equal("a", Read(Path.Combine("Docs", "a.md")));

        // Where names fold case the two spell one file, which moves into itself; where they do not, the first is no file.
        var folds = File.Exists(Path.Combine(_worktree, "docs", "a.md"));
        Assert.Equal(
            folds ? "'Docs/a.md' is 'docs/a.md' or inside it: nothing moves into itself" : "there is nothing at 'docs/a.md' to move",
            (await Call(runtime, AgentTools.MovePath, ("from", "docs/a.md"), ("to", "Docs/a.md"))).Text);
        Assert.Equal("a", Read(Path.Combine("Docs", "a.md")));
    }

    /// <summary>
    /// A move is a write at both ends, every path beneath a directory moved at the end it lands at among them; a root is
    /// never moved, and a move from a root of reading is refused by the writable ones.
    /// </summary>
    [Fact]
    public async Task AMove_IsAWriteAtBothEnds()
    {
        Write("dir/f.txt", "f");
        File.WriteAllText(Path.Combine(_main, "m.txt"), "m");
        var runtime = Open(writable: [_worktree, _extra], restrictions: [Restriction("Write(landing/f.txt)")]);

        var landing = await Call(runtime, AgentTools.MovePath, ("from", "dir"), ("to", "landing"));
        Assert.StartsWith("'landing/f.txt', where 'dir/f.txt' would land, is refused: ", landing.Text, StringComparison.Ordinal);
        Assert.True(File.Exists(Path.Combine(_worktree, "dir", "f.txt")));
        Assert.False(Directory.Exists(Path.Combine(_worktree, "landing")));

        var fromMain = await Call(runtime, AgentTools.MovePath, ("from", Path.Combine(_main, "m.txt")), ("to", "m.txt"));
        Assert.Equal($"'{Path.Combine(_main, "m.txt")}' is outside the writable roots of this agent: {_worktree}, {_extra}", fromMain.Text);

        var root = await Call(runtime, AgentTools.MovePath, ("from", _extra), ("to", "extra"));
        Assert.Equal($"'{_extra}' is one of this agent's roots, which no tool moves", root.Text);
        Assert.True(Directory.Exists(_extra));
    }

    /// <summary>
    /// Files are found by a pattern: in a git work tree as git lists them, its ignore rules applied, elsewhere by a walk;
    /// those the agent may not read left out and counted.
    /// </summary>
    [Fact]
    public async Task FindFiles_ListsByThePattern_AsGitDoesInAWorkTree()
    {
        Write("src/a.cs", "a");
        Write("src/deep/b.cs", "b");
        Write("src/c.txt", "c");
        Write("src/secret.cs", "s");
        File.WriteAllText(Path.Combine(_main, "m.cs"), "m");
        var runtime = Open(restrictions: [Restriction("Read(src/secret.cs)")]);

        Assert.Equal("src/a.cs\nsrc/deep/b.cs\n[1 file(s) you may not read were left out]", (await Call(runtime, AgentTools.FindFiles, ("pattern", "*.cs"))).Text);
        Assert.Equal("src/deep/b.cs", (await Call(runtime, AgentTools.FindFiles, ("pattern", "deep/*.cs"), ("path", "src"))).Text);
        Assert.Equal(Path.Combine(_main, "m.cs"), (await Call(runtime, AgentTools.FindFiles, ("pattern", "*.cs"), ("path", _main))).Text);
        Assert.Equal("no file's path under '.' matches the glob '*.java'", (await Call(runtime, AgentTools.FindFiles, ("pattern", "*.java"))).Text);
        Assert.Equal("there is no directory at 'nope'", (await Call(runtime, AgentTools.FindFiles, ("pattern", "*"), ("path", "nope"))).Text);

        await _harness.InitializeGitRepositoryAsync(_worktree, Token);
        Write(".gitignore", "ignored/\n");
        Write("ignored/x.cs", "x");

        Assert.Equal("src/a.cs\nsrc/deep/b.cs\n[1 file(s) you may not read were left out]", (await Call(runtime, AgentTools.FindFiles, ("pattern", "*.cs"))).Text);
    }

    /// <summary>
    /// The globs models write - a choice of endings, a class, a choice of directories - find and search the files they mean,
    /// a real name that holds brackets among them; where none is found, a glob that takes no file is said to take none,
    /// apart from files read in which no line matches and from files the agent may not read; and one that cannot be read is
    /// refused at the call, naming the form.
    /// </summary>
    [Fact]
    public async Task AGlobsChoicesAndClasses_AreRead_AndOneThatTakesNoFile_IsToldFromNoLine()
    {
        Write("src/a.c", "beta\n");
        Write("src/a.h", "beta\n");
        Write("src/a.cs", "beta\n");
        Write("tests/deep/t.cs", "beta\n");
        Write("app/[id]/page.tsx", "beta\n");
        Write("src/secret.key", "beta\n");
        var runtime = Open(restrictions: [Restriction("Read(src/secret.key)")]);

        async Task<(bool, string)> Search(string pattern, string glob) => Said(await Call(runtime, AgentTools.SearchFiles, ("pattern", pattern), ("glob", glob)));
        async Task<(bool, string)> Find(string pattern) => Said(await Call(runtime, AgentTools.FindFiles, ("pattern", pattern)));

        Assert.Equal((true, "src/a.c\n 1: beta\nsrc/a.h\n 1: beta"), await Search("beta", "*.{c,h}"));
        Assert.Equal((true, "src/a.c\n 1: beta\nsrc/a.h\n 1: beta"), await Search("beta", "*.[ch]"));
        Assert.Equal((true, "src/a.cs\n 1: beta\ntests/deep/t.cs\n 1: beta"), await Search("beta", "{src,tests}/**/*.cs"));
        Assert.Equal((true, "app/[id]/page.tsx\n 1: beta"), await Search("beta", "app/[id]/*.{ts,tsx}"));
        Assert.Equal((true, "src/a.c\nsrc/a.h"), await Find("*.{c,h}"));
        Assert.Equal((true, "app/[id]/page.tsx"), await Find("app/[id]/page.tsx"));
        Assert.Equal((true, "app/[id]/page.tsx\n 1: beta\ntests/deep/t.cs\n 1: beta"), await Search("beta", "!src/**"));
        Assert.Equal((true, "no line matches, in 2 file(s) read"), await Search("zeta", "!src/**"));
        Assert.Equal((true, "no file's path under '.' matches the glob '!**'"), await Search("beta", "!**"));

        Assert.Equal((true, "no line matches, in 2 file(s) read"), await Search("zeta", "*.{c,h}"));
        Assert.Equal((true, "no file's path under '.' matches the glob '*.{java,kt}'"), await Search("beta", "*.{java,kt}"));
        Assert.Equal((true, "no file's path under '.' matches the glob '*.java'"), await Search("beta", "*.java"));
        Assert.Equal((true, "no file's path under '.' matches the glob '*.{java,kt}'"), await Find("*.{java,kt}"));
        Assert.Equal((true, "no line matches, in 0 file(s) read\n[1 file(s) you may not read were left out]"), await Search("beta", "*.key"));
        Assert.Equal((true, "[1 file(s) you may not read were left out]"), await Find("*.key"));

        Assert.Equal((false, "glob '*.[ch' holds a '[' no ']' of the same name closes: write one of several characters '[ch]', or '?' where the character is part of a name"), await Search("beta", "*.[ch"));
        Assert.Equal((false, "pattern '*.{c,h' holds a '{' no '}' closes: write a choice '{a,b}', or '?' where the character is part of a name"), await Find("*.{c,h"));
    }

    /// <summary>
    /// Every tool's glob is said to the model in the one grammar it is read by: <c>find_files</c>' pattern, and the glob of
    /// each tool that takes one.
    /// </summary>
    [Fact]
    public void EveryToolsGlob_IsSaidInTheGrammarItIsReadBy()
    {
        var said = AgentTools.Registry
            .SelectMany(tool => JsonNode.Parse(tool.Schema)!["properties"]!.AsObject().Select(member => (tool.Name, member.Key, Words: member.Value!["description"]?.GetValue<string>() ?? "")))
            .Where(member => member.Words.Contains(AgentGlob.Grammar, StringComparison.Ordinal) || member.Key == "glob" || member.Words.Contains("gitignore", StringComparison.Ordinal))
            .ToList();

        Assert.Equal([(AgentTools.FindFiles, "pattern"), (AgentTools.SearchFiles, "glob"), (AgentTools.GitHistory, "glob")], said.Select(member => (member.Name, member.Key)));
        Assert.All(said, member => Assert.EndsWith($" {AgentGlob.Grammar}", member.Words, StringComparison.Ordinal));
        Assert.Equal(
            "A glob takes '*' and '?' within a name, '**' for any directories, '{a,b}', '[a-z]' and '[!x]', and '!' first for all but what the rest matches; one with no '/' matches at any depth, and a name that holds brackets or braces matches itself.",
            AgentGlob.Grammar);
    }

    /// <summary>
    /// A find and a search over a directory that holds a credential slot - the main checkout, which an agent that only
    /// reads reads beside its own tree, holds the tool's own - give every file beneath it the agent may read, the slot's
    /// left out and counted, never read: each file
    /// is decided as its own read, so the search is never refused whole for what lies beneath it; the slot itself is
    /// still never searched.
    /// </summary>
    [Fact]
    public async Task AFindAndASearchOverADirectoryHoldingASlot_LeaveTheSlotOut_AndGiveTheRest()
    {
        Write("src/a.cs", "beta\n");
        Write("slot/keys.env", "beta=secret\n");
        var slot = Path.Combine(_worktree, "slot");
        var runtime = Open(slots: [slot]);

        Assert.Equal("src/a.cs\n[1 file(s) you may not read were left out]", (await Call(runtime, AgentTools.FindFiles, ("pattern", "*"))).Text);
        Assert.Equal("src/a.cs\n 1: beta\n[1 file(s) you may not read were left out]", (await Call(runtime, AgentTools.SearchFiles, ("pattern", "beta"))).Text);

        var inside = await Call(runtime, AgentTools.SearchFiles, ("pattern", "beta"), ("path", "slot"));
        Assert.False(inside.Ok);
        Assert.DoesNotContain("secret", inside.Text, StringComparison.Ordinal);
    }

    /// <summary>
    /// A listing gives every file it matches - none left out past a count - its answer kept whole in the call's file and
    /// given a page at a time where it passes one, each page by read_result with the call's id.
    /// </summary>
    [Fact]
    public async Task FindFiles_GivesEveryMatch_APageAtATime()
    {
        foreach (var at in Enumerable.Range(0, 3000))
        {
            Write($"many/f{at:D4}.txt", string.Empty);
        }

        var runtime = Open();
        var found = await Call(runtime, AgentTools.FindFiles, "find", ("pattern", "*.txt"), ("path", "many"));
        var expected = Enumerable.Range(0, 3000).Select(at => $"many/f{at:D4}.txt").ToList();

        Assert.True(found.Ok);
        Assert.Equal(AgentCallRecords.ResultFile(_step, "find"), found.File);
        Assert.Equal(string.Join('\n', expected), File.ReadAllText(found.File!));
        Assert.StartsWith($"page 1 of 2 · 3000 results · ask read_result with id: 'find', page: 2 for the next · the whole is '{found.File}'\nmany/f0000.txt\n", found.Text, StringComparison.Ordinal);

        var second = await Call(runtime, AgentTools.ReadResult, ("id", "find"), ("page", 2));
        Assert.Equal(expected, [.. found.Text.Split('\n').Skip(1), .. second.Text.Split('\n').Skip(1)]);
    }

    /// <summary>Text is searched a line at a time: each hit with its context, bounded, the rest counted, binary files passed over.</summary>
    [Fact]
    public async Task SearchFiles_GivesEachHit_WithItsContext()
    {
        Write("src/a.cs", "alpha\nbeta\ngamma\n");
        Write("src/b.cs", "beta two\n");
        Write("src/secret.cs", "beta secret\n");
        File.WriteAllBytes(Path.Combine(_worktree, "src", "bin.dat"), [0x62, 0x00, 0x65]);
        var runtime = Open(restrictions: [Restriction("Read(src/secret.cs)")]);

        Assert.Equal(
            "src/a.cs\n 2: beta\nsrc/b.cs\n 1: beta two\n[1 file(s) you may not read were left out]\n[1 file(s) passed over: binary, or no text this tool reads]",
            (await Call(runtime, AgentTools.SearchFiles, ("pattern", "beta"))).Text);
        Assert.Equal(
            "src/a.cs\n 1- alpha\n 2: beta\n 3- gamma\nsrc/b.cs\n 1: beta two\n[1 file(s) you may not read were left out]",
            (await Call(runtime, AgentTools.SearchFiles, ("pattern", "beta"), ("glob", "*.cs"), ("context", 1))).Text);
        Assert.Equal("src/a.cs\n 2: beta", (await Call(runtime, AgentTools.SearchFiles, ("pattern", "^BETA$"), ("case_insensitive", true), ("path", "src"), ("glob", "a.cs"))).Text);
        Assert.Equal("no line matches, in 2 file(s) read\n[1 file(s) you may not read were left out]", (await Call(runtime, AgentTools.SearchFiles, ("pattern", "zeta"), ("glob", "*.cs"))).Text);

        Assert.Contains("'('", (await Call(runtime, AgentTools.SearchFiles, ("pattern", "("))).Text, StringComparison.Ordinal);
        Assert.Equal(
            "search_files's input does not hold: $.context: -1 is less than 0, the least it may be; search_files takes pattern (string), path? (string), glob? (string), case_insensitive? (boolean), context? (integer)",
            (await Call(runtime, AgentTools.SearchFiles, ("pattern", "a"), ("context", -1))).Text);
    }

    /// <summary>
    /// The lines around hits that stand near one another are given once, in the file's order, each hit as a hit whatever
    /// other hit's context it stands in: a search costs no line twice, and none is missing.
    /// </summary>
    [Fact]
    public async Task HitsNearOneAnother_ShareTheirContext_EachLineOnce()
    {
        Write("near.txt", string.Concat(Enumerable.Range(1, 12).Select(at => at is 3 or 4 or 6 or 11 ? $"hit {at}\n" : $"line {at}\n")));

        foreach (var (context, given) in new (int, int[])[] { (0, []), (1, [2, 5, 7, 10, 12]), (2, [1, 2, 5, 7, 8, 9, 10, 12]), (50, [1, 2, 5, 7, 8, 9, 10, 12]) })
        {
            Assert.Equal(
                string.Join('\n', ["near.txt", .. Enumerable.Range(1, 12).Where(at => at is 3 or 4 or 6 or 11 || given.Contains(at)).Select(at => at is 3 or 4 or 6 or 11 ? $" {at}: hit {at}" : $" {at}- line {at}")]),
                (await Call(Open(), AgentTools.SearchFiles, ("pattern", "^hit"), ("context", context))).Text);
        }
    }

    /// <summary>
    /// What a tool is given and what it answers are written as every JSON an agent's call carries is - JSON's own escapes
    /// alone: each tool's schema, the web search's among them, and a measure call's answer, whose cell reads as the
    /// agent wrote it.
    /// </summary>
    [Fact]
    public async Task EveryToolsSchema_AndAMeasuresAnswer_AreWrittenAsAnAgentReadsThem()
    {
        var tools = AgentTools.Registry;

        Assert.All(tools, tool => Assert.DoesNotContain("\\u", tool.Schema, StringComparison.Ordinal));
        Assert.Contains("The pattern a file's path relative to the directory must match.", tools.Single(tool => tool.Name == AgentTools.FindFiles).Schema, StringComparison.Ordinal);
        Assert.Contains("every one of this step's where it is left out", tools.Single(tool => tool.Name == AgentTools.WebSearch).Schema, StringComparison.Ordinal);

        var runtime = Open(legs: Measuring((_, _) => Task.FromResult(new AgentMeasureAnswer(Measured: true, Passed: true, "passed", null, null))));
        var measured = await Call(runtime, AgentMeasureSupport.ToolName, "toolu_02", ("leg", "windows"), ("cell", "keep <List<T>> & the 'café'"));

        Assert.True(measured.Ok, measured.Text);
        Assert.Contains("\"cell\":\"keep <List<T>> & the 'café'\"", measured.Text, StringComparison.Ordinal);
    }

    /// <summary>A hit is given with as many lines around it as context asks - fifty, past the ten it was once held to - each numbered.</summary>
    [Fact]
    public async Task AContextOfFiftyLines_IsGiven()
    {
        Write("long.txt", string.Join('\n', Enumerable.Range(1, 200).Select(at => at == 100 ? "the hit" : $"line {at}")) + "\n");
        var runtime = Open();

        var hit = await Call(runtime, AgentTools.SearchFiles, ("pattern", "^the hit$"), ("context", 50));

        Assert.Equal(
            string.Join('\n', ["long.txt", .. Enumerable.Range(50, 50).Select(at => $" {at}- line {at}"), " 100: the hit", .. Enumerable.Range(101, 50).Select(at => $" {at}- line {at}")]),
            hit.Text);
    }

    /// <summary>
    /// A thousand matching lines - twice the 500 a search once gave at most - are every one given: the answer kept whole in
    /// the call's file and its first page given, every page after it by read_result, beginning with the file's path again,
    /// every hit once and in order.
    /// </summary>
    [Fact]
    public async Task AThousandMatches_AreReachableByPage()
    {
        Write("hits.txt", string.Concat(Enumerable.Range(1, 1000).Select(at => $"match {at:D4} {new string('m', 60)}\n")));
        var runtime = Open();

        var found = await Call(runtime, AgentTools.SearchFiles, "hits", ("pattern", "^match"));
        List<string> expected = ["hits.txt", .. Enumerable.Range(1, 1000).Select(at => $" {at}: match {at:D4} {new string('m', 60)}")];

        Assert.Equal(AgentCallRecords.ResultFile(_step, "hits"), found.File);
        Assert.Equal(string.Join('\n', expected), File.ReadAllText(found.File!));

        var header = found.Text.Split('\n')[0];
        var pages = int.Parse(header.Split(' ')[3], System.Globalization.CultureInfo.InvariantCulture);
        Assert.Equal($"page 1 of {pages} · 1001 results · ask read_result with id: 'hits', page: 2 for the next · the whole is '{found.File}'", header);

        var given = found.Text.Split('\n').Skip(1).ToList();

        for (var page = 2; page <= pages; page++)
        {
            given.AddRange((await Call(runtime, AgentTools.ReadResult, $"read_{page}", ("id", "hits"), ("page", page))).Text.Split('\n').Skip(2));
        }

        Assert.Equal(expected, given);
    }

    /// <summary>
    /// A file of 50 MB - past the 2 MiB a search once passed over - is searched whole, a line at a time: the hit on its
    /// last line is found.
    /// </summary>
    [Fact]
    public async Task AFiftyMegabyteFile_IsSearched()
    {
        var full = Path.Combine(_worktree, "big", "dump.sql");
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);

        using (var writer = new StreamWriter(full, append: false, new UTF8Encoding(false)))
        {
            var row = "INSERT INTO t VALUES (" + new string('1', 77) + ");";

            for (var at = 0; at < 50 * 1024 * 1024 / (row.Length + 1); at++)
            {
                writer.Write(row);
                writer.Write('\n');
            }

            writer.Write("-- the needle\n");
        }

        Assert.True(new FileInfo(full).Length > 50L * 1000 * 1000);

        var found = await Call(Open(), AgentTools.SearchFiles, ("pattern", "needle"), ("path", "big"));

        Assert.True(found.Ok, found.Text);
        Assert.Matches(@"^big/dump\.sql\n \d+: -- the needle$", found.Text);
    }

    /// <summary>
    /// A search's pattern is matched in time linear in the text it reads, with no time bound: a pattern that would
    /// backtrack without end, on a long line, ends at once; one that needs backtracking is refused, naming what it holds.
    /// </summary>
    [Fact]
    public async Task SearchPatterns_AreLinear()
    {
        Write("slow/a.txt", new string('a', 1_000_000) + "!\n");
        var runtime = Open();

        // Backtracking, it would not end while this machine stands.
        var none = await Task.Run(() => Call(runtime, AgentTools.SearchFiles, ("pattern", "(a+)+b"), ("path", "slow")), Token).WaitAsync(TestBound.Hang, Token);

        Assert.Equal((true, "no line matches, in 1 file(s) read"), (none.Ok, none.Text));

        var back = await Call(runtime, AgentTools.SearchFiles, ("pattern", "(a)\\1"), ("path", "slow"));
        Assert.Equal((false, false), (back.Ok, back.Ran));
        Assert.Contains("'(a)\\1'", back.Text, StringComparison.Ordinal);
        Assert.EndsWith(": write it without that", back.Text, StringComparison.Ordinal);
    }

    /// <summary>
    /// A search reads each file its path allows where the system names the open file by another spelling of the root - a
    /// substituted or a mapped drive - as every reader of an open file does. Red where the open file's place is asked as a path is:
    /// every file of the tree is left out as one the agent may not read.
    /// </summary>
    [Fact]
    public async Task ASearch_ReadsAFileTheSystemNamesByAnotherSpellingOfTheRoot()
    {
        Write("spelt/a.txt", "one\nneedle\n");

        var plain = await Call(Open(), AgentTools.SearchFiles, ("pattern", "needle"), ("path", "spelt"));
        var otherwise = await Call(Open(fileSystem: new NamedOtherwise(_harness.FileSystem, _worktree)), AgentTools.SearchFiles, ("pattern", "needle"), ("path", "spelt"));

        Assert.Contains("needle", plain.Text, StringComparison.Ordinal);
        Assert.Equal((plain.Ok, plain.Text), (otherwise.Ok, otherwise.Text));
    }

    /// <summary>A search stops between any two lines of a file when it is stopped, not only between files.</summary>
    [Fact]
    public async Task ASearch_StopsBetweenTheLinesOfAFile()
    {
        Write("lines/a.txt", "a\nb\nc\nd\ne\n");
        using var stop = new CancellationTokenSource();
        var files = new AgentFiles(_harness.GitClient, _harness.FileSystem);
        var seen = 0;

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => files.SearchAsync(
            Path.Combine(_worktree, "lines"),
            new Regex("[a-e]").IsMatch,
            take: null,
            0,
            _ => true,
            _ => true,
            (_, _) =>
            {
                if (++seen == 2)
                {
                    stop.Cancel();
                }

                return ValueTask.CompletedTask;
            },
            read: null,
            stop.Token));

        Assert.Equal(2, seen);
    }

    /// <summary>
    /// A file a search could not read is counted apart from those it passed over, with why the first was not; a file the
    /// listing names that is no longer there is none to search, and none said.
    /// </summary>
    [Fact]
    public async Task ASearch_SaysTheFilesItCouldNotRead()
    {
        foreach (var name in new[] { "a", "b", "c", "d" })
        {
            Write($"unread/{name}.txt", "beta");
        }

        var runtime = Open(fileSystem: new UnreadFiles(_harness.FileSystem, gone: "d.txt", "b.txt", "c.txt"));

        Assert.Equal(
            "unread/a.txt\n 1: beta\n[2 file(s) could not be read, the first 'unread/b.txt': it is held by another process]",
            (await Call(runtime, AgentTools.SearchFiles, ("pattern", "beta"), ("path", "unread"))).Text);
    }

    /// <summary>
    /// A place under a directory that cannot be read - a directory beneath it, or what a listed path is - is passed by and
    /// counted, with why the first was not, by a listing and by a search alike: the rest is listed and searched.
    /// </summary>
    [Fact]
    public async Task AListing_PassesByAPlaceItCannotRead_AndSaysIt()
    {
        foreach (var name in new[] { "a", "b" })
        {
            Write($"places/{name}.txt", "beta");
        }

        var runtime = Open(fileSystem: new UnreadPlaces(_harness.FileSystem));

        Assert.Equal(
            "places/a.txt\n[2 place(s) could not be read, the first 'places/locked': it is closed to this process]",
            (await Call(runtime, AgentTools.FindFiles, ("pattern", "*.txt"), ("path", "places"))).Text);
        Assert.Equal(
            "places/a.txt\n 1: beta\n[2 place(s) could not be read, the first 'places/locked': it is closed to this process]",
            (await Call(runtime, AgentTools.SearchFiles, ("pattern", "beta"), ("path", "places"))).Text);
    }

    /// <summary>A pipe is never opened by a view or an edit, which fail at once saying what it is; a search reads past it.</summary>
    [Fact]
    public async Task APipe_IsNeitherViewedNorEdited_AndASearchReadsPastIt()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows holds no pipe among a directory's files.");

        Write("pipes/plain.txt", "beta");
        var pipe = Path.Combine(_worktree, "pipes", "pipe");
        using (var made = System.Diagnostics.Process.Start("mkfifo", [pipe]))
        {
            await made.WaitForExitAsync(Token);
            Assert.Equal(0, made.ExitCode);
        }

        var runtime = Open();

        Assert.Equal($"view_file failed: '{pipe}' is a pipe, which is no file to read", (await Bounded(() => View(runtime, "pipes/pipe"))).Text);
        Assert.Equal($"replace_in_file failed: '{pipe}' is a pipe, which is no file to read", (await Bounded(() => Replace(runtime, "pipes/pipe", "a", "b"))).Text);
        Assert.Equal(
            $"pipes/plain.txt\n 1: beta\n[1 file(s) could not be read, the first 'pipes/pipe': '{pipe}' is a pipe, which is no file to read]",
            (await Bounded(() => Call(runtime, AgentTools.SearchFiles, ("pattern", "beta"), ("path", "pipes")))).Text);

        // Run beside the test, so a call that waits on the pipe fails the test rather than holding it.
        static Task<AgentToolCallResult> Bounded(Func<Task<AgentToolCallResult>> call) => Task.Run(call, Token).WaitAsync(TestBound.Hang, Token);
    }

    /// <summary>
    /// A listing looks at its token between the paths it asks what they are, and a find between the files it matches: a
    /// call stopped is stopped there, whatever the walk before it took.
    /// </summary>
    [Fact]
    public async Task AListingAndAFind_StopBetweenTheirFiles()
    {
        Write("stop/a.txt", "a");
        Write("stop/b.txt", "b");
        var directory = Path.Combine(_worktree, "stop");

        using (var atFirst = CancellationTokenSource.CreateLinkedTokenSource(Token))
        {
            var files = new AgentFiles(_harness.GitClient, new StoppingAtKinds(_harness.FileSystem, atFirst, 1));

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => files.ListAsync(directory, atFirst.Token));
        }

        using var atLast = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var runtime = Open(fileSystem: new StoppingAtKinds(_harness.FileSystem, atLast, 2));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => runtime.RunAsync(Request("call_1", AgentTools.FindFiles, ("pattern", "*.txt"), ("path", "stop")), atLast.Token));
    }

    /// <summary>
    /// A file whose name no pattern reads - one of white space alone, wherever the listing begins - is left out of a listing and
    /// a search, and counted with why. A '\' is a character of a name on Linux and macOS, as their file systems read it: a file named
    /// <c>x\..\y.txt</c> there is one name, listed and searched as any other.
    /// </summary>
    [Fact]
    public async Task AFileWhoseNameNoPatternReads_IsLeftOut_AndCountedWithWhy()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows takes the spaces off the end of a name, and no name there holds a '\\'.");

        Write("names/plain.txt", "beta");
        File.WriteAllText(Path.Combine(_worktree, "names", "x\\..\\y.txt"), "beta");
        File.WriteAllText(Path.Combine(_worktree, "names", "   "), "beta");
        var runtime = Open();

        Assert.Equal("names/plain.txt\nnames/x\\..\\y.txt\n[1 file(s) whose names no pattern reads were left out: it holds a name of white space alone]", (await Call(runtime, AgentTools.FindFiles, ("pattern", "*.txt"), ("path", "names"))).Text);
        Assert.Equal("names/plain.txt\n 1: beta\nnames/x\\..\\y.txt\n 1: beta\n[1 file(s) whose names no pattern reads were left out: it holds a name of white space alone]", (await Call(runtime, AgentTools.SearchFiles, ("pattern", "beta"), ("path", "names"))).Text);
    }

    /// <summary>
    /// git lists a repository of its own in the tree, a submodule or a clone, as itself: a listing and a search over the tree
    /// name each they did not look in, and look in one given as their path. A submodule never fetched, an empty directory, is
    /// not named, as nothing is there to look in. Red where they answer that no line matches and say no more.
    /// </summary>
    [Fact]
    public async Task ARepositoryOfItsOwnInTheTree_IsSaidNotLookedIn_AndIsLookedInWhereItIsThePath()
    {
        await _harness.InitializeGitRepositoryAsync(_worktree, Token);

        foreach (var name in new[] { "deps/lib", "clone" })
        {
            var at = Directory.CreateDirectory(Path.Combine(_worktree, name)).FullName;
            await _harness.InitializeGitRepositoryAsync(at, Token);
            File.WriteAllText(Path.Combine(at, "inner.txt"), "gamma\n");
            await _harness.CommitAllAsync(at, "its file", Token);
        }

        await _harness.GitClient.RunAsync(_worktree, ["add", "deps/lib"], cancellationToken: Token);
        var commit = (await _harness.GitClient.RunAsync(Path.Combine(_worktree, "deps", "lib"), ["rev-parse", "HEAD"], cancellationToken: Token)).StandardOutput.Trim();
        await _harness.GitClient.RunAsync(_worktree, ["update-index", "--add", "--cacheinfo", $"160000,{commit},deps/unfetched"], cancellationToken: Token);
        Directory.CreateDirectory(Path.Combine(_worktree, "deps", "unfetched"));
        Write("deps/own.txt", "beta");
        var runtime = Open();

        const string Said = "[not looked in, as each is a repository of its own: clone, deps/lib; find_files and search_files look in one given as path]";
        Assert.EndsWith("\n" + Said, (await Call(runtime, AgentTools.FindFiles, ("pattern", "inner.txt"))).Text, StringComparison.Ordinal);
        Assert.EndsWith("\n" + Said, (await Call(runtime, AgentTools.SearchFiles, ("pattern", "gamma"))).Text, StringComparison.Ordinal);
        Assert.Equal(
            "deps/own.txt\n[not looked in, as each is a repository of its own: deps/lib; find_files and search_files look in one given as path]",
            (await Call(runtime, AgentTools.FindFiles, ("pattern", "*.txt"), ("path", "deps"))).Text);
        Assert.Equal("deps/lib/inner.txt\n 1: gamma", (await Call(runtime, AgentTools.SearchFiles, ("pattern", "gamma"), ("path", "deps/lib"))).Text);

        // One the agent may not read is counted and never named; one among the harness's own files is told with those.
        var own = Directory.CreateDirectory(Path.Combine(_worktree, HarnessLayout.DirectoryName, "kept")).FullName;
        await _harness.InitializeGitRepositoryAsync(own, Token);

        foreach (var (rule, tool, pattern) in from rule in new[] { "Read(clone)", "Read(clone/**)" }
                                              from asked in new[] { (AgentTools.FindFiles, "inner.txt"), (AgentTools.SearchFiles, "gamma") }
                                              select (rule, asked.Item1, asked.Item2))
        {
            var held = Open(restrictions: [Restriction(rule)]);
            Assert.EndsWith(
                "\n[1 path(s) you may not read were left out]\n[not looked in, as each is a repository of its own: deps/lib; find_files and search_files look in one given as path]"
                + $"\n[1 file(s) of the harness's own left out: path '{HarnessLayout.DirectoryName}' reaches them]",
                (await Call(held, tool, ("pattern", pattern))).Text,
                StringComparison.Ordinal);
        }
    }

    /// <summary>A recursive delete that stops at what it cannot remove says how much is gone, and what is gone is a write.</summary>
    [Fact]
    public async Task ARecursiveDelete_ThatStopsPartWay_SaysWhatIsGone()
    {
        Assert.SkipWhen(Environment.UserName == "root", "No directory refuses root.");

        Write("held/a.txt", "a");
        Write("held/b.txt", "b");
        Write("held/kept/c.txt", "c");
        var kept = Path.Combine(_worktree, "held", "kept");
        var runtime = Open();
        await View(runtime, "held/a.txt");
        FileStream? open = null;

        // What a delete cannot remove: on Windows a file held open, elsewhere a file in a directory that may not be written.
        if (OperatingSystem.IsWindows())
        {
            open = new FileStream(Path.Combine(kept, "c.txt"), FileMode.Open, FileAccess.Read, FileShare.Read);
        }

        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(kept, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        }

        try
        {
            var stopped = await Call(runtime, AgentTools.DeleteDirectory, ("path", "held"), ("recursive", true));
            var gone = new[] { "a.txt", "b.txt", Path.Combine("kept", "c.txt") }.Count(file => !File.Exists(Path.Combine(_worktree, "held", file)));

            Assert.False(stopped.Ok);
            Assert.StartsWith($"deleting 'held' stopped part way, {gone} of its 3 file(s) gone: ", stopped.Text, StringComparison.Ordinal);
            Assert.True(File.Exists(Path.Combine(kept, "c.txt")));
            Assert.Equal((gone, gone > 0), (runtime.Tally.FilesWritten, runtime.Tally.Files.Contains(Path.Combine(_worktree, "held"))));

            // What is gone is known no more: the same text written there again is a file never viewed.
            if (!File.Exists(Path.Combine(_worktree, "held", "a.txt")))
            {
                Write("held/a.txt", "a");
                Assert.Equal(AgentToolRuntime.NeverViewed, (await Replace(runtime, "held/a.txt", "a", "b")).Text);
            }
        }
        finally
        {
            open?.Dispose();

            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(kept, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }
        }
    }

    /// <summary>
    /// A call a cut ends whose stop left something of its making it could not take away - a leg tool's copy of the commit -
    /// is answered interrupted with what the stop left after the cut's words, and kept so: never the cut's words alone.
    /// </summary>
    [Fact]
    public async Task ACallACutEndsHavingLeftSomething_IsAnsweredInterrupted_SayingWhatItLeft()
    {
        const string Left = "'c.part-1', the temporary copy made for 'c', could not be removed: it is held";
        using var cut = new AgentTurnCut();
        var runtime = Open(legs: Measuring((_, token) =>
        {
            cut.Cut("the run is pausing");
            throw new DssHarness.Core.Results.StoppedLeavingException(Left, token);
        }));

        var answered = Assert.Single(await runtime.RunTurnAsync([Request("m1", AgentMeasureSupport.ToolName, ("leg", "windows"), ("cell", "the cell"))], Token, cut));

        Assert.Equal(
            ("m1", false, $"{AgentToolRuntime.Interrupted("the run is pausing")}. Then, met beside it: {Left}."),
            (answered.Id, answered.Ok, answered.Text));
    }

    /// <summary>
    /// What the stops that ended served calls left is taken in work linear in what is taken: one call's found by the id it
    /// was asked as, never by a walk of every call's kept - the last served taken first, where a walk costs the most - and
    /// every call's still kept, in the order the calls ended, in one walk, its text joined once - each character of what is
    /// said counted as it is made. Red where a take of one call's walks the others' (AgentToolRuntime.TakeStopLeft), and
    /// where the clauses are joined by a fold that makes the text again for each (StoppedLeavingException.Joined).
    /// </summary>
    [Fact]
    public async Task WhatTheStopsOfServedCallsLeft_IsTakenInWorkLinearInWhatIsTaken()
    {
        const int Size = 16;
        static string Left(int at) => $"'c{at:D4}.part-1', the temporary copy made for 'c{at:D4}', could not be removed: it is held";
        var served = new Dictionary<int, AgentToolRuntime>();

        foreach (var size in new[] { Size, 2 * Size, 3 * Size })
        {
            var made = 0;
            // A stop is one on a cancelled token alone (KnownCauses.Stopped): each call's work stopped so.
            var runtime = Open(legs: Measuring((_, _) => throw new DssHarness.Core.Results.StoppedLeavingException(Left(made++), new CancellationToken(canceled: true))));

            for (var at = 0; at < size; at++)
            {
                var call = Request($"m{at:D4}", AgentMeasureSupport.ToolName, ("leg", "windows"), ("cell", "the cell"));
                var raised = await Assert.ThrowsAsync<DssHarness.Core.Results.StoppedLeavingException>(() => runtime.ServeAsync(call, Token));
                Assert.Equal(Left(at), raised.Said);
            }

            served[size] = runtime;
        }

        LinearWork.Holds(
            size =>
            {
                var runtime = served[size];

                return () =>
                {
                    for (var at = size - 1; at >= size / 2; at--)
                    {
                        Assert.Equal(Left(at), runtime.TakeStopLeft($"m{at:D4}"));
                    }

                    Assert.Equal(string.Join("; and ", Enumerable.Range(0, size / 2).Select(Left)), runtime.TakeStopLeft());
                    Assert.Null(runtime.TakeStopLeft());
                };
            },
            Size,
            "what the stops of served calls left, taken");
    }

    /// <summary>In a turn a write stands between the reads: those before it run before it, those after see what it wrote; answers keep the calls' order.</summary>
    [Fact]
    public async Task ATurn_RunsAWriteBetweenItsReads_InTheCallsOrder()
    {
        Write("a.txt", "a");
        var runtime = Open();

        var results = await runtime.RunTurnAsync(
            [
                Request("1", AgentTools.ViewFile, ("path", "new.txt")),
                Request("2", AgentTools.ViewFile, ("path", "a.txt")),
                Request("3", AgentTools.CreateFile, ("path", "new.txt"), ("content", "made")),
                Request("4", AgentTools.ViewFile, ("path", "new.txt")),
                Request("5", AgentTools.FindFiles, ("pattern", "*.txt")),
            ],
            Token);

        Assert.Equal(["1", "2", "3", "4", "5"], results.Select(result => result.Id));
        Assert.Equal("there is no file or directory at 'new.txt'", results[0].Text);
        Assert.Equal("1\ta", results[1].Text);
        Assert.True(results[2].Ok);
        Assert.Equal("1\tmade", results[3].Text);
        Assert.Equal("a.txt\nnew.txt", results[4].Text);
        Assert.Equal(5, _events.All.OfType<ToolCallFinished>().Count());
    }

    /// <summary>
    /// Calls that read run together, at most the bound at once: the first reads are held until the bound of them are under
    /// way together - however long each call takes to reach its read - and none beyond it is ever under way beside them.
    /// </summary>
    [Fact]
    public async Task ATurnsReads_RunAtMostTheBoundAtOnce()
    {
        var count = (AgentToolRuntime.MostTogether * 2) + 2;

        foreach (var at in Enumerable.Range(0, count))
        {
            Write($"f{at}.txt", $"{at}");
        }

        var reads = new GatedReads(_harness.FileSystem, _worktree, AgentToolRuntime.MostTogether);
        var runtime = Open(fileSystem: reads);

        var results = await runtime.RunTurnAsync([.. Enumerable.Range(0, count).Select(at => Request($"{at}", AgentTools.ViewFile, ("path", $"f{at}.txt")))], Token);

        Assert.Equal(Enumerable.Range(0, count).Select(at => $"1\t{at}"), results.Select(result => result.Text));
        Assert.Equal(AgentToolRuntime.MostTogether, reads.Most);

        // Served, as Claude Code asks them: together too, and no more at once.
        var asked = new GatedReads(_harness.FileSystem, _worktree, AgentToolRuntime.MostTogether);
        var serving = Open(fileSystem: asked);

        var served = await Task.WhenAll(Enumerable.Range(0, count).Select(at => serving.ServeAsync(Request($"s{at}", AgentTools.ViewFile, ("path", $"f{at}.txt")), Token)));

        Assert.Equal(Enumerable.Range(0, count).Select(at => $"1\t{at}"), served.Select(result => result.Text));
        Assert.Equal(AgentToolRuntime.MostTogether, asked.Most);
    }

    /// <summary>
    /// The share of a turn's reads that run at once is the one owner's - the graph's share of the machine's processors
    /// beside a build, rounded up - never a number of the runtime's own: one at the least.
    /// </summary>
    [Fact]
    public void TheReadShare_ComesFromItsOwner()
    {
        Assert.Equal(CodebaseGraphService.ReadTogether, AgentToolRuntime.MostTogether);
        Assert.Equal(CodebaseGraphService.TogetherOf(Environment.ProcessorCount), CodebaseGraphService.ReadTogether);
        Assert.Equal([1, 1, 2, 2, 3, 16], new[] { 1, 2, 3, 4, 5, 32 }.Select(CodebaseGraphService.TogetherOf));
    }

    /// <summary>
    /// Every call's answer, and its end in the stream, says whether its tool ran, apart from whether it succeeded: a verb
    /// harness_read started ran however its program exited, as a search that matched no line did; a call refused, one
    /// whose input does not hold, one whose search is no pattern or has no directory to search, and a verb whose program
    /// could not be started did none of their work. What a closing record cites as a search is held to it.
    /// </summary>
    [Fact]
    public async Task EveryCallSaysWhetherItsToolRan_ApartFromWhetherItSucceeded()
    {
        var runtime = Open(restrictions: [Restriction("Read(secret.txt)")]);
        Write("a.txt", "alpha\n");

        var answers = new[]
        {
            await Call(runtime, AgentTools.HarnessRead, "exited", ("verb", "read-orchestrator-report"), ("orchestrator", "absent")),
            await Call(runtime, AgentTools.SearchFiles, "unmatched", ("pattern", "zeta")),
            await Call(runtime, AgentTools.ViewFile, "refused", ("path", "secret.txt")),
            await runtime.RunAsync(new AgentToolCallRequest("unheld", AgentTools.ViewFile, "{}"), Token),
            await Call(runtime, AgentTools.SearchFiles, "no-pattern", ("pattern", "(")),
            await Call(runtime, AgentTools.FindFiles, "no-directory", ("pattern", "*"), ("path", "nope")),
            await Call(Open(self: () => ("dh-no-such-program-7f3", Array.Empty<string>())), AgentTools.HarnessRead, "unstarted", ("verb", "queue")),
        };

        Assert.Equal(
            [
                ("exited", false, true),
                ("unmatched", true, true),
                ("refused", false, false),
                ("unheld", false, false),
                ("no-pattern", false, false),
                ("no-directory", false, false),
                ("unstarted", false, false),
            ],
            answers.Select(answer => (answer.Id, answer.Ok, answer.Ran)));

        // The stream says it of each call as the answer does.
        Assert.Equal(
            answers.Select(answer => (answer.Id, (bool?)answer.Ran)),
            _events.All.OfType<ToolCallFinished>().Select(finished => (finished.Id, finished.Ran)));
    }

    /// <summary>
    /// A verb harness_read runs that prints nothing for the step's bound on silence is ended whole, and the answer says so
    /// before what the verb printed.
    /// </summary>
    [Fact]
    public async Task HarnessRead_EndsAVerbSilentPastItsBound()
    {
        IReadOnlyList<string> prefix = OperatingSystem.IsWindows()
            ? ["-NoProfile", "-Command", "Start-Sleep -Seconds 30; #"]
            : ["-c", "sleep 30", "sh"];
        var runtime = Open(
            limits: new AgentLimits(null, null, null, StallSeconds: 1),
            self: () => (OperatingSystem.IsWindows() ? "powershell" : "sh", prefix));

        var stopped = await Call(runtime, AgentTools.HarnessRead, ("verb", "queue"));

        Assert.False(stopped.Ok);
        Assert.StartsWith("stopped: it printed nothing for 1 s:\n", stopped.Text, StringComparison.Ordinal);
    }

    /// <summary>
    /// A verb harness_read runs is started contained, in a session recorded beside the step, and what its container could
    /// not reach is kept by the verb's line, and said in the run's stream as what the launch left. Red where the runtime
    /// keeps it for the result alone (AgentToolRuntime.LeftRunningAsync).
    /// </summary>
    [Fact]
    public async Task HarnessRead_RunsContained_AndKeepsWhatItsContainerCouldNotReach()
    {
        var processes = new Uncontaining();
        var runtime = Open(processes: processes);

        var ran = await Call(runtime, AgentTools.HarnessRead, ("verb", "queue"));

        Assert.True(ran.Ok, ran.Text);
        var request = Assert.Single(processes.Started);
        Assert.True(request.Contained);
        Assert.NotNull(request.SessionRecord);
        Assert.Equal(["queue --json: a process outside the job"], runtime.Tally.Uncontained);
        Assert.Equal([new Notice("queue --json: a process outside the job") { SaysLeft = true }], _events.All.OfType<Notice>());
    }

    /// <summary>A verb the run's own stop ends still keeps and says what its container could not reach, and the stop goes on.</summary>
    [Fact]
    public async Task AVerbTheRunsStopEnds_StillKeepsWhatItsContainerCouldNotReach()
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var runtime = Open(processes: new Uncontaining(stop));

        await Assert.ThrowsAsync<ProcessStoppedException>(() => runtime.RunAsync(Request("call_1", AgentTools.HarnessRead, ("verb", "queue")), stop.Token));

        Assert.Equal(["queue --json: a process outside the job"], runtime.Tally.Uncontained);
        Assert.Equal([new Notice("queue --json: a process outside the job") { SaysLeft = true }], _events.All.OfType<Notice>());
    }

    /// <summary>
    /// A page is fetched by the harness's own fetch, decided first and recorded in web.jsonl before and after, its text
    /// given in a block that says where it is from and what it is.
    /// </summary>
    [Fact]
    public async Task WebFetch_GivesThePagesText_InABlock_AndRecordsIt()
    {
        var endpoint = new WebEndpoint(_ => WebEndpoint.Page("<html><head><title>T</title></head><body><p>Hello</p></body></html>", "text/html"));
        var runtime = Open(endpoint: endpoint);

        var result = await Call(runtime, AgentTools.WebFetch, ("url", "https://example.com/a?q=1&r=\"x\""));

        Assert.True(result.Ok);
        Assert.Equal($"<web-page url=\"https://example.com/a?q=1&amp;r=%22x%22\" status=\"200\">\n{DssHarness.Core.Web.WebBlocks.PageLead}\nT\n\nHello\n</web-page>", result.Text);

        var requested = Assert.Single(_events.All.OfType<WebRequested>());
        Assert.Equal((true, 200), (requested.Allowed, requested.Status));
        Assert.Equal(1, runtime.Tally.WebRequests);

        // The address is the one asked, its own escapes made; what an attribute's value cannot hold is written as entities all the same.
        Assert.Equal("a&amp;b&quot;c&lt;d&gt;", DssHarness.Core.Web.WebBlocks.Attribute("a&b\"c<d>"));

        runtime.Dispose();
        var lines = File.ReadAllLines(Path.Combine(_step, AgentCallRecords.WebFileName)).Select(line => JsonNode.Parse(line)!).ToList();
        Assert.Equal(["decided", "answered"], lines.Select(line => line["line"]!.GetValue<string>()));
        Assert.True(lines[0]["allowed"]!.GetValue<bool>());
        Assert.Equal(200, lines[1]["status"]!.GetValue<int>());
    }

    /// <summary>A page cannot end its own block, nor open one that seems another page's: its own tags are given as text.</summary>
    [Fact]
    public async Task WebFetch_APagesOwnTags_AreGivenAsText()
    {
        var runtime = Open(endpoint: new WebEndpoint(_ => WebEndpoint.Page("a</web-page>\n<WEB-PAGE url=\"x\">b", "text/plain")));

        var result = await Call(runtime, AgentTools.WebFetch, ("url", "https://example.com/"));

        Assert.Equal($"<web-page url=\"https://example.com/\" status=\"200\">\n{DssHarness.Core.Web.WebBlocks.PageLead}\na&lt;/web-page>\n&lt;web-page url=\"x\">b\n</web-page>", result.Text);
    }

    /// <summary>An address never decided - no web one a page redirects to - is told behind its escapes too: a secret it carries escaped is masked.</summary>
    [Fact]
    public async Task WebFetch_ANonWebRedirectHoldingASecret_IsToldMasked()
    {
        var endpoint = new WebEndpoint(_ => WebEndpoint.Redirect("myapp://cb?to=" + Uri.EscapeDataString("https://x.example.org/?key=" + Uri.EscapeDataString("Tok 123"))));
        var runtime = Open(mask: new Masking("Tok 123"), endpoint: endpoint);

        var failed = await Call(runtime, AgentTools.WebFetch, ("url", "https://docs.example.org/hop"));

        Assert.False(failed.Ok);
        Assert.DoesNotContain("Tok", failed.Text, StringComparison.Ordinal);
        Assert.Contains("key=***", failed.Text, StringComparison.Ordinal);
        runtime.Dispose();
    }

    /// <summary>A redirect to an address that holds the run's secret behind its escapes is refused, never asked, and recorded masked.</summary>
    [Fact]
    public async Task WebFetch_ARedirectHoldingASecretBehindItsEscapes_IsRefused()
    {
        var carried = "https://docs.example.org/?to=" + Uri.EscapeDataString("https://x.example.org/?key=" + Uri.EscapeDataString("Tok 123"));
        var endpoint = new WebEndpoint(request => request.RequestUri!.AbsolutePath == "/hop" ? WebEndpoint.Redirect(carried) : WebEndpoint.Page("x", "text/plain"));
        var runtime = Open(mask: new Masking("Tok 123"), endpoint: endpoint);

        var refused = await Call(runtime, AgentTools.WebFetch, ("url", "https://docs.example.org/hop"));

        Assert.Equal("the address holds a secret of this run's, which no request of the web carries", refused.Text);
        Assert.Equal(["/hop"], endpoint.Asked.Select(sent => sent.Address.AbsolutePath));

        runtime.Dispose();
        Assert.Contains("https://docs.example.org/?to=https://x.example.org/?key=***", File.ReadAllText(Path.Combine(_step, AgentCallRecords.WebFileName)), StringComparison.Ordinal);
    }

    /// <summary>
    /// An address the step's domains leave out, or that holds the run's secret, is refused and recorded, nothing sent - the
    /// secret held as the address was asked, before a reading of it folds the host's case or escapes what it holds.
    /// </summary>
    [Fact]
    public async Task WebFetch_IsRefused_ByTheDomainsAndTheMask_NothingSent()
    {
        var endpoint = new WebEndpoint(_ => WebEndpoint.Page("x", "text/plain"));
        var runtime = Open(webDomains: ["docs.example.org"], mask: new Masking("Tok 123"), endpoint: endpoint);

        var domain = await Call(runtime, AgentTools.WebFetch, ("url", "https://example.com/"));
        Assert.False(domain.Ok);

        foreach (var url in new[] { "https://docs.example.org/?key=Tok 123", "https://Tok 123.docs.example.org/", "https://docs.example.org/?to=" + Uri.EscapeDataString("https://x.example.org/?key=" + Uri.EscapeDataString("Tok 123")) })
        {
            var secret = await Call(runtime, AgentTools.WebFetch, ("url", url));
            Assert.Equal("the address holds a secret of this run's, which no request of the web carries", secret.Text);
        }

        Assert.Empty(endpoint.Asked);
        Assert.All(_events.All.OfType<WebRequested>(), requested => Assert.False(requested.Allowed));
        Assert.Equal(AgentToolRuntime.MaskRule, _events.All.OfType<PermissionDenied>().Last().Rule);

        runtime.Dispose();
        var web = File.ReadAllText(Path.Combine(_step, AgentCallRecords.WebFileName));
        Assert.DoesNotContain("tok", web, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("https://docs.example.org/?key=***", web, StringComparison.Ordinal);
        Assert.Contains("https://docs.example.org/?to=https://x.example.org/?key=***", web, StringComparison.Ordinal);
        Assert.Equal(4, File.ReadAllLines(Path.Combine(_step, AgentCallRecords.DenialsFileName)).Length);
    }

    /// <summary>
    /// web_search is offered to a step that has the web and a source to search, its schema naming the step's sources and
    /// its description saying what each is for; a step with no source, or without the web, is offered none.
    /// </summary>
    [Fact]
    public void WebSearch_IsOfferedWithTheStepsSources_AndNamesThem()
    {
        Assert.DoesNotContain(AgentTools.WebSearch, Names(Open(capabilities: [AgentCapability.Read, AgentCapability.Web])));
        Assert.DoesNotContain(AgentTools.WebSearch, Names(Open(capabilities: [AgentCapability.Read], webSearch: TwoSources())));
        Assert.DoesNotContain(AgentTools.WebSearch, Names(Open(capabilities: [AgentCapability.Read, AgentCapability.Web], webSearch: TwoSources() with { Sources = [] })));

        var tool = Assert.Single(Open(capabilities: [AgentCapability.Read, AgentCapability.Web], webSearch: TwoSources()).Tools, offered => offered.Name == AgentTools.WebSearch);

        static IEnumerable<string> Names(AgentToolRuntime runtime) => runtime.Tools.Select(tool => tool.Name);
        var schema = JsonNode.Parse(tool.Schema)!;

        Assert.Equal(["alpha", "beta"], schema["properties"]!["sources"]!["items"]!["enum"]!.AsArray().Select(name => name!.GetValue<string>()));
        Assert.Equal(["query"], schema["required"]!.AsArray().Select(name => name!.GetValue<string>()));

        // The page is a whole number from 1 to the most an int holds, as the schema says it: the runtime's one check holds it.
        Assert.Equal(
            ("integer", 1, int.MaxValue),
            (schema["properties"]!["page"]!["type"]!.GetValue<string>(), schema["properties"]!["page"]!["minimum"]!.GetValue<long>(), schema["properties"]!["page"]!["maximum"]!.GetValue<long>()));
        Assert.EndsWith(
            " Each source gives every result of one page of its answer; ask its next page with page, each page one more request of each source asked; name some in sources to ask them alone, else every one is asked. This step's sources:\n- alpha: Alpha's answers\n- beta: Beta's packages",
            tool.Description,
            StringComparison.Ordinal);

        // A host given no search cannot open a step that has sources.
        var ground = PolicyGrounds.Of(_worktree, [_main], [_worktree], [], [], [], [AgentCapability.Web], null, null, null);
        using var fetch = new HarnessFetch(new RunningToolDouble("1.2.3"), WebNamesDouble.AllPublic, new WebEndpoint(_ => WebEndpoint.Page("x", "text/plain")));
        var host = new AgentToolHost(_harness.FileSystem, _harness.Platform, _harness.GitClient, new PhaseRunner(_harness.ProcessRunner, _harness.FileSystem, _harness.Output), _harness.ChildSessions, fetch, new RunningToolDouble("1.2.3"), TimeProvider.System);

        Assert.Throws<ArgumentException>(() => host.Open(AgentRuns.Of(_step, _worktree, ground: ground, webSearch: TwoSources()), _events));
    }

    /// <summary>
    /// A page of a search below 1, or past the most an int holds, is refused by the schema, naming the bound, and no source
    /// is asked: the search reads its page as an int.
    /// </summary>
    [Theory]
    [InlineData(0L, "0 is less than 1, the least it may be")]
    [InlineData(2147483648L, "2147483648 is more than 2147483647, the most it may be")]
    public async Task WebSearch_APagePastItsBounds_IsRefusedByTheSchema_NoSourceAsked(long page, string problem)
    {
        var endpoint = new WebEndpoint(_ => SearchAnswer("""{ "items": [] }"""));
        var runtime = Open(capabilities: [AgentCapability.Read, AgentCapability.Web], endpoint: endpoint, webSearch: TwoSources());

        var refused = await Call(runtime, AgentTools.WebSearch, ("query", "group by"), ("page", page));

        Assert.Equal(
            (false, $"web_search's input does not hold: $.page: {problem}; web_search takes query (string), sources? (array), page? (integer)"),
            (refused.Ok, refused.Text));
        Assert.Empty(endpoint.Asked);
        Assert.Equal(0, runtime.Tally.WebRequests);
    }

    /// <summary>
    /// A search is answered in each source's part, by the harness's own search: each address decided and answered in
    /// web.jsonl with the source that asked it, each part a line of its own, and counted as the step's requests.
    /// </summary>
    [Fact]
    public async Task WebSearch_GivesEachSourcesPart_AndRecordsIt()
    {
        var endpoint = new WebEndpoint(request => request.RequestUri!.Host == "alpha.example.test"
            ? SearchAnswer("""{ "items": [ { "title": "One", "link": "https://one.example.test/" } ] }""")
            : SearchAnswer("not json"));
        var runtime = Open(capabilities: [AgentCapability.Read, AgentCapability.Web], endpoint: endpoint, webSearch: TwoSources());

        var result = await Call(runtime, AgentTools.WebSearch, ("query", "group by"));
        var changed = DssHarness.Core.Web.Search.WebSearchKinds.OfThisBuild.Find("json-api")!
            .Read(TwoSources().Sources[1], DssHarness.Core.Web.Search.WebSearchFound.None, WebSearchFixtures.Answer("not json")).Why;

        Assert.True(result.Ok);
        Assert.Equal(
            DssHarness.Core.Web.WebBlocks.Search("group by", "alpha", "1. One\n   https://one.example.test/")
                + "\n\n" + DssHarness.Core.Web.WebBlocks.Search("group by", "beta", $"beta's answer could not be read (it changed); nothing was read from it: {changed}"),
            result.Text);
        Assert.Equal(2, runtime.Tally.WebRequests);
        Assert.Equal(
            [$"web-search source 'beta' answered what its kind 'json-api' (version 2) could not read: {changed}"],
            _events.All.OfType<Notice>().Select(notice => notice.Text));

        var only = await Call(runtime, AgentTools.WebSearch, ("query", "other"), ("sources", new[] { "alpha" }));

        Assert.True(only.Ok);
        Assert.Equal(3, endpoint.Asked.Count);

        runtime.Dispose();
        var lines = File.ReadAllLines(Path.Combine(_step, AgentCallRecords.WebFileName)).Select(line => JsonNode.Parse(line)!).ToList();
        var searched = lines.Where(line => line["line"]!.GetValue<string>() == "searched").ToList();

        Assert.Equal(["alpha", "beta", "alpha"], searched.Select(line => line["by"]!.GetValue<string>()));
        Assert.Equal(["Ok", "Changed", "Ok"], searched.Select(line => line["outcome"]!.GetValue<string>()));
        Assert.All(lines.Where(line => line["line"]!.GetValue<string>() is "decided" or "answered"), line => Assert.Equal(AgentTools.WebSearch, line["tool"]!.GetValue<string>()));
        Assert.Equal(["alpha", "alpha", "beta"], lines.Where(line => line["line"]!.GetValue<string>() == "decided").Select(line => line["by"]!.GetValue<string>()).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// The provider's own search is asked through what its opener gives - the client's loop, as the run stands - and the
    /// part it comes to is one more part of the same search, recorded as every source's is, beside the configured
    /// sources' answers; the run stopped while it searches is no failed part - the stop goes on as every stop of the run
    /// does.
    /// </summary>
    [Fact]
    public async Task WebSearch_TheNativePart_IsAskedThroughItsOpener_TheRunStoppedIsAStop()
    {
        var endpoint = new WebEndpoint(_ => SearchAnswer("""{ "items": [ { "title": "One", "link": "https://one.example.test/" } ] }"""));
        var asked = new List<string>();
        var failing = Open(
            capabilities: [AgentCapability.Read, AgentCapability.Web],
            endpoint: endpoint,
            webSearch: TwoSources(),
            native: (query, _) =>
            {
                asked.Add(query);
                return Task.FromResult(new AgentNativeAnswer(NoWire.FailedPart(query, "the lane of WORK_KEY is held"), 0));
            });

        var answered = await Call(failing, AgentTools.WebSearch, ("query", "group by"), ("sources", new[] { "alpha" }));

        Assert.True(answered.Ok);
        Assert.Equal(["group by"], asked);
        Assert.EndsWith(DssHarness.Core.Web.WebBlocks.Search("group by", "native", "native: the lane of WORK_KEY is held"), answered.Text, StringComparison.Ordinal);
        failing.Dispose();

        var searched = File.ReadAllLines(Path.Combine(_step, AgentCallRecords.WebFileName)).Select(line => JsonNode.Parse(line)!).Where(line => line["line"]!.GetValue<string>() == "searched").ToList();

        Assert.Equal([("alpha", "Ok"), ("native", "Failed")], searched.Select(line => (line["by"]!.GetValue<string>(), line["outcome"]!.GetValue<string>())));

        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var stopped = Open(
            capabilities: [AgentCapability.Read, AgentCapability.Web],
            endpoint: endpoint,
            webSearch: TwoSources(),
            native: async (_, cancellationToken) =>
            {
                await stop.CancelAsync();
                cancellationToken.ThrowIfCancellationRequested();
                throw new InvalidOperationException("the stop did not reach the search");
            });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => stopped.RunAsync(Request("call_1", AgentTools.WebSearch, ("query", "group by"), ("sources", new[] { "alpha" })), stop.Token));
    }

    /// <summary>
    /// Each search the provider ran of one ask is a request of the step's search, spent as the ask says how many it ran:
    /// an ask that ran two of a step with three requests spends them all with its source's own one, and the next search's
    /// source and native ask are both refused unasked, the bound spent by the searches that were made.
    /// </summary>
    [Fact]
    public async Task WebSearch_EachSearchTheNativeAskRan_IsARequestOfTheStep_SpentAsItRan()
    {
        var endpoint = new WebEndpoint(_ => SearchAnswer("""{ "items": [ { "title": "One", "link": "https://one.example.test/" } ] }"""));
        var asked = 0;
        using var runtime = Open(
            capabilities: [AgentCapability.Read, AgentCapability.Web],
            endpoint: endpoint,
            webSearch: TwoSources(3),
            native: (query, _) => Task.FromResult(new AgentNativeAnswer(NoWire.FailedPart(query, "it ran its searches and failed"), ++asked is 1 ? 2 : 0)));

        var first = await Call(runtime, AgentTools.WebSearch, ("query", "group by"), ("sources", new[] { "alpha" }));

        // A query the run asked before is answered from what it holds, no request made: the bound is asked of a new one.
        var second = await Call(runtime, AgentTools.WebSearch, ("query", "group by, again"), ("sources", new[] { "alpha" }));

        Assert.True(first.Ok);
        Assert.Equal(1, asked);

        // The first search spent the step's three: alpha's request, the ask's own, and the second search it ran.
        Assert.False(second.Ok);
        Assert.Equal(2, Counted(second.Text, "this step's 3 requests of the web search's sources are spent (agentWebSearch.maxPerStep)"));
    }

    /// <summary>How many times <paramref name="text"/> holds <paramref name="part"/>.</summary>
    private static int Counted(string text, string part)
    {
        var count = 0;

        for (var at = text.IndexOf(part, StringComparison.Ordinal); at >= 0; at = text.IndexOf(part, at + part.Length, StringComparison.Ordinal))
        {
            count++;
        }

        return count;
    }

    /// <summary>
    /// A runtime opened for a run that carries a native search is given what asks it, and one given an asker carries a
    /// native search: neither is left without the other.
    /// </summary>
    [Fact]
    public void ANativeSearch_AndWhatAsksIt_AreGivenTogether()
    {
        var host = new AgentToolHost(_harness.FileSystem, _harness.Platform, _harness.GitClient, new PhaseRunner(_harness.ProcessRunner, _harness.FileSystem, _harness.Output), _harness.ChildSessions, new HarnessFetch(new RunningToolDouble("1.2.3"), WebNamesDouble.AllPublic, new WebEndpoint(_ => WebEndpoint.Page("page", "text/plain"))), new RunningToolDouble("1.2.3"), TimeProvider.System);
        var run = AgentRuns.Of(_step, _worktree, null, PolicyGrounds.Of(_worktree, [_main], [_worktree], [], [], [], [AgentCapability.Read]));

        Assert.Equal(
            "the run carries a native search, and nothing was given to ask it as the run stands (Parameter 'native')",
            Assert.Throws<ArgumentException>(() => host.Open(run with { NativeSearch = new NoWire() }, _events)).Message);
        Assert.Equal(
            "the run carries no native search, and the runtime was given one to ask (Parameter 'native')",
            Assert.Throws<ArgumentException>(() => host.Open(run, _events, (query, _) => Task.FromResult(new AgentNativeAnswer(NoWire.FailedPart(query, "never"), 0)))).Message);
    }

    /// <summary>A provider's own search the runtime never asks itself: the loop asks it, as the run stands.</summary>
    private sealed class NoWire : IAgentNativeSearch
    {
        public string Source => "native";

        public long InputTokens(string query, string model) => 0;

        public Task<AgentNativeSearched> SearchAsync(string query, string model, AgentKey key, CancellationToken cancellationToken)
            => throw new InvalidOperationException("the runtime asked the wire itself");

        /// <summary>The part of a search of <paramref name="query"/> that failed for <paramref name="why"/>, in the one shape the wire gives it.</summary>
        public static DssHarness.Core.Web.Search.WebSearchPart FailedPart(string query, string why) => ((IAgentNativeSearch)new NoWire()).Failed(query, why);
    }

    /// <summary>A query holding the run's secret is denied by the mask, nothing asked; a search no source answered fails, saying what each came to.</summary>
    [Fact]
    public async Task WebSearch_ASecretIsDenied_AndASearchNoneAnsweredFails()
    {
        var endpoint = new WebEndpoint(_ => SearchAnswer("{}", HttpStatusCode.InternalServerError));
        var runtime = Open(capabilities: [AgentCapability.Read, AgentCapability.Web], mask: new Masking("Tok 123"), endpoint: endpoint, webSearch: TwoSources());

        var secret = await Call(runtime, AgentTools.WebSearch, ("query", "find Tok 123"));

        Assert.False(secret.Ok);
        Assert.Equal("the query holds a secret of this run's, which no request of the web carries", secret.Text);
        Assert.Equal(AgentToolRuntime.MaskRule, _events.All.OfType<PermissionDenied>().Last().Rule);
        Assert.Empty(endpoint.Asked);

        var none = await Call(runtime, AgentTools.WebSearch, ("query", "x"));

        Assert.False(none.Ok);
        Assert.Equal(
            "no source answered the search:\n\n"
                + DssHarness.Core.Web.WebBlocks.Search("x", "alpha", "alpha: it answered 500: {}")
                + "\n\n" + DssHarness.Core.Web.WebBlocks.Search("x", "beta", "beta: it answered 500: {}"),
            none.Text);

        runtime.Dispose();
        Assert.DoesNotContain("Tok 123", File.ReadAllText(Path.Combine(_step, AgentCallRecords.DenialsFileName)), StringComparison.Ordinal);
    }

    /// <summary>
    /// A sitemap source's site is decided by the step's own rules, and its index's fill by the run's: a page the fill reads
    /// on a host only the agent's own list refuses is asked all the same, for the index is the repository's.
    /// </summary>
    [Fact]
    public async Task WebSearch_AnIndexIsFilledUnderTheRunsRules()
    {
        var endpoint = new WebEndpoint(_ => WebEndpoint.Page("x", "text/plain"));
        var docs = WebSearchFixtures.Source("docs", """{ "kind": "sitemap", "description": "The docs", "site": "https://docs.example.test", "sitemap": "https://cdn.example.test/sitemap.xml" }""");
        var runtime = Open(
            capabilities: [AgentCapability.Read, AgentCapability.Web],
            restrictions: [new AgentRestriction("Web(cdn.example.test)", AgentPolicySource.Agent)],
            endpoint: endpoint,
            webSearch: TwoSources() with { Sources = [docs] });

        var result = await Call(runtime, AgentTools.WebSearch, ("query", "flexbox"));

        // The fill runs on after the search: waited for until it has asked the sitemap, then stopped.
        await TestWaits.UntilAsync(() => endpoint.Asked.Count >= 2, Token);

        _indexes!.Dispose();

        // It holds no page yet, whether the fill still runs or has ended by then: no source answered, never told as no results.
        Assert.False(result.Ok);
        Assert.Contains("docs: its index holds no page", result.Text, StringComparison.Ordinal);
        Assert.Equal(["https://docs.example.test/robots.txt", "https://cdn.example.test/sitemap.xml"], endpoint.Asked.Select(sent => sent.Address.AbsoluteUri));

        // The site itself is the step's to decide: an agent's rule that refuses it refuses the source, nothing asked.
        var refusing = new WebEndpoint(_ => WebEndpoint.Page("x", "text/plain"));
        var refused = Open(
            capabilities: [AgentCapability.Read, AgentCapability.Web],
            restrictions: [new AgentRestriction("Web(docs.example.test)", AgentPolicySource.Agent)],
            endpoint: refusing,
            webSearch: TwoSources() with { Sources = [docs] });

        var answer = await Call(refused, AgentTools.WebSearch, ("query", "flexbox"));

        Assert.False(answer.Ok);
        Assert.Empty(refusing.Asked);
    }

    /// <summary>
    /// The runtime's host and the harness's fetch are registered in AddDssHarness, each built from what it registers - the
    /// host's phase runner among them, which harness_read's verbs run through; the host's git runs no filter the
    /// configuration names, while the process's own runs them but where it carries the agent's mark.
    /// </summary>
    [Fact]
    public void TheHostAndTheFetch_AreRegistered_InAddDssHarness()
    {
        using var provider = TestRegistrations.Of(new SessionOptions { Command = "test" }, OperationId.New())
            .BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true });

        Assert.False(Assert.IsType<DssHarness.Core.Git.GitClient>(provider.GetRequiredService<AgentToolHost>().Git).FiltersRun);
        Assert.Equal(
            Environment.GetEnvironmentVariable(AgentChildEnvironment.AgentMarker) is null,
            Assert.IsType<DssHarness.Core.Git.GitClient>(provider.GetRequiredService<DssHarness.Core.Git.IGitClient>()).FiltersRun);
        Assert.Same(provider.GetRequiredService<HarnessFetch>(), provider.GetRequiredService<AgentToolHost>().Fetch);
        Assert.Same(provider.GetRequiredService<DssHarness.Core.Web.Search.HarnessWebSearch>(), provider.GetRequiredService<AgentToolHost>().Search);
        Assert.Same(provider.GetRequiredService<PhaseRunner>(), provider.GetRequiredService<AgentToolHost>().Phases);
        Assert.IsType<SystemWebNames>(provider.GetRequiredService<IWebNames>());

        // The claude-code client serves its steps' web from the same host.
        Assert.Same(provider.GetRequiredService<AgentToolHost>(), provider.GetServices<DssHarness.Core.Agents.IAgentClient>().OfType<DssHarness.Core.Agents.ClaudeCode.ClaudeCodeClient>().Single().Tools);
    }

    /// <summary>A fetch that reads nothing says why, and records the failure.</summary>
    [Fact]
    public async Task WebFetch_ThatReadsNothing_SaysWhy()
    {
        var runtime = Open(endpoint: new WebEndpoint(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([1]) { Headers = { ContentType = new("image/png") } } }));

        var result = await Call(runtime, AgentTools.WebFetch, ("url", "https://example.com/i.png"));

        Assert.Equal($"'https://example.com/i.png' was not read: its type is 'image/png', and this tool's fetch reads text alone: {HarnessFetch.TextTypesSaid}", result.Text);

        runtime.Dispose();
        Assert.Equal("failed", JsonNode.Parse(File.ReadAllLines(Path.Combine(_step, AgentCallRecords.WebFileName))[^1])!["line"]!.GetValue<string>());
    }

    /// <summary>
    /// An answer is masked, and one longer than a page is kept whole in the step's tool-results and given as its first
    /// page - the event carrying what the model was given, and the file.
    /// </summary>
    [Fact]
    public async Task AnAnswer_IsMasked_AndPagedPastAPage()
    {
        Write("secret.txt", "token=s3cr3t\n");
        Write("big.txt", string.Concat(Enumerable.Range(0, 400).Select(line => new string('x', 99) + "\n")));
        var runtime = Open(mask: new Masking("s3cr3t"));

        Assert.Equal("1\ttoken=***", (await View(runtime, "secret.txt")).Text);

        var big = await Call(runtime, AgentTools.SearchFiles, "big", ("pattern", "x"), ("glob", "big.txt"));
        Assert.Equal(AgentCallRecords.ResultFile(_step, "big"), big.File);
        Assert.StartsWith($"page 1 of 2 · 401 results · ask read_result with id: 'big', page: 2 for the next · the whole is '{big.File}'\nbig.txt\n 1: ", big.Text, StringComparison.Ordinal);
        Assert.EndsWith("\n 400: " + new string('x', 99), File.ReadAllText(big.File!), StringComparison.Ordinal);
        Assert.Equal((big.File, big.Text), (_events.All.OfType<ToolCallFinished>().Last().ResultFile, _events.All.OfType<ToolCallFinished>().Last().Result));
    }

    /// <summary>
    /// A secret JSON writes in escapes reaches no record of the calls that hold it - the stream's calls, their numbered log, the web's lines, the
    /// denials -, whatever the call: its input is a text of JSON already as each keeps it.
    /// </summary>
    [Fact]
    public async Task ASecretJsonEscapes_ReachesNoRecordOfACall()
    {
        const string Secret = "tok+1&\"q\"\\.\u00e9-0123456789";
        var mask = new DssHarness.Core.Runners.ActionValues(new DssHarness.Core.Platform.EnvironmentVariables(), new DssHarness.Core.Platform.EnvironmentVariables { ["AWKWARD"] = Secret });
        Write("a.txt", $"token={Secret}\n");
        var kept = Path.Combine(Path.GetDirectoryName(_step)!, "numbers");
        var runtime = Open(mask: mask, webDomains: ["docs.example.org"], calls: new AgentCallLog(_harness.FileSystem, kept, "one", TimeProvider.System));

        Assert.True((await Call(runtime, AgentTools.SearchFiles, "s1", ("pattern", "token="), ("glob", "a.txt"))).Ok);
        _ = await Call(runtime, AgentTools.SearchFiles, "s2", ("pattern", Secret), ("glob", "a.txt"));
        Assert.False((await Call(runtime, AgentTools.WebFetch, ("url", "https://docs.example.org/?key=" + Secret))).Ok);
        runtime.Dispose();

        var stream = _events.All.Select(@event => System.Text.Json.JsonSerializer.Serialize(@event));
        var files = new[] { _step, kept }.SelectMany(directory => Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories)).Select(File.ReadAllText).ToList();
        Assert.Equal(2, AgentCallLog.Read(_harness.FileSystem, kept).Count);
        Assert.DoesNotContain(stream.Concat(files), text => WrittenInJson.Holds(text, Secret));
    }

    /// <summary>
    /// read_result gives a call's whole result by the call's id, a page at a time: page 1 where none is asked, and the page
    /// asked - whole lines of the answer kept past the cap, as many as a page's room holds, each page saying which of how
    /// many it is and how to ask for the next - and a page past the last refused with the result's range.
    /// </summary>
    [Fact]
    public async Task ReadResult_GivesPageTwoOfAKeptCallResult()
    {
        Write("big.txt", string.Concat(Enumerable.Range(0, 400).Select(_ => new string('x', 99) + "\n")));
        var runtime = Open();

        var big = await Call(runtime, AgentTools.SearchFiles, "big", ("pattern", "x"), ("glob", "big.txt"));
        var lines = DssHarness.Core.Codebase.CodeFileText.Lines(File.ReadAllText(big.File!));

        // Whole lines while a page's room lasts, each costing its characters and its line's end, beneath their file's path again.
        var pages = new List<List<string>> { new() };
        var left = KeptResults.Room;

        foreach (var line in lines)
        {
            if (line.Length + 1 > left)
            {
                pages.Add(["big.txt … goes on"]);
                left = KeptResults.Room - pages[^1][0].Length - 1;
            }

            pages[^1].Add(line);
            left -= line.Length + 1;
        }

        Assert.Equal(2, pages.Count);

        var first = await Call(runtime, AgentTools.ReadResult, "read_1", ("id", "big"));
        var second = await Call(runtime, AgentTools.ReadResult, "read_2", ("id", "big"), ("page", 2));
        var past = await Call(runtime, AgentTools.ReadResult, "read_3", ("id", "big"), ("page", 3));

        Assert.Equal((true, $"page 1 of 2 · {lines.Count} results · ask again with page: 2 for the next\n{string.Join('\n', pages[0])}"), (first.Ok, first.Text));
        Assert.Equal((true, $"page 2 of 2 · the last\n{string.Join('\n', pages[1])}"), (second.Ok, second.Text));
        Assert.Equal((false, "page 3 of 'read_result big': it has 2 pages (1 to 2)"), (past.Ok, past.Text));
    }

    /// <summary>
    /// read_result refuses an id no result is kept for in this conversation, naming the id, and its schema a page below the
    /// first, naming the bound.
    /// </summary>
    [Fact]
    public async Task ReadResult_RefusesAnUnknownId_NamingIt()
    {
        var runtime = Open();

        var unknown = await Call(runtime, AgentTools.ReadResult, ("id", "toolu_none"));
        var below = await Call(runtime, AgentTools.ReadResult, ("id", "toolu_none"), ("page", 0));

        Assert.Equal((false, "no result is kept for 'toolu_none' in this conversation"), (unknown.Ok, unknown.Text));
        Assert.Equal((false, "read_result's input does not hold: $.page: 0 is less than 1, the least it may be; read_result takes id (string), page? (integer), item? (string)"), (below.Ok, below.Text));
    }

    /// <summary>An edit keeps the file's mode: a script stays one the system runs.</summary>
    [Fact]
    public async Task AnEdit_KeepsTheFilesMode()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows keeps no mode with a file: AnEdit_KeepsTheFilesEncodingAndEndings holds what it keeps.");

        Write("run.sh", "#!/bin/sh\necho one\n");
        var path = Path.Combine(_worktree, "run.sh");
        _harness.FilePermissions.SetExecutable(path, executable: true);
        var runtime = Open();
        await View(runtime, "run.sh");

        Assert.True((await Replace(runtime, "run.sh", "one", "two")).Ok);

        Assert.Equal("#!/bin/sh\necho two\n", Read("run.sh"));
        Assert.True(_harness.FilePermissions.IsExecutable(path), "an edit took the script's execute bit");
    }

    /// <summary>A call refused unrun - one of a handoff turn - is recorded as every denial is.</summary>
    [Fact]
    public async Task ACallRefusedUnrun_IsRecordedAsADenial()
    {
        var runtime = Open();

        var result = await runtime.RefuseAsync(
            Request("h", AgentTools.ViewFile, ("path", "a.txt")),
            new AgentPolicyAnswer.Denied("the handoff", AgentPolicySource.Builtin, "no tool runs in the handoff turn"));

        Assert.Equal(("h", false, "no tool runs in the handoff turn"), (result.Id, result.Ok, result.Text));
        Assert.Equal(AgentTools.ViewFile, Assert.Single(_events.All.OfType<PermissionDenied>()).Subject);
        Assert.Equal((1, 1), (runtime.Tally.Calls, runtime.Tally.Denials));
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static AgentRestriction Restriction(string text) => new(text, AgentPolicySource.Config);

    private static AgentToolCallRequest Request(string id, string tool, params (string Name, object? Value)[] members)
    {
        var input = new JsonObject();

        foreach (var (name, value) in members)
        {
            input[name] = JsonSerializer.SerializeToNode(value);
        }

        return new AgentToolCallRequest(id, tool, input.ToJsonString());
    }

    /// <summary>
    /// A side-task's write holds the main tree's lock for its duration, as the engine's folds and commits do: it waits
    /// out whatever holds the tree, saying so as the engine's step records say the same of theirs, and nothing it writes
    /// reaches the tree before the other side lets go.
    /// </summary>
    [Fact]
    public async Task ASideTasksWrite_TakesTheMainTreesLock_WaitingOutWhateverHoldsIt_AndSayingSo()
    {
        var runtime = Open(capabilities: [AgentCapability.Read, AgentCapability.Write], sideTask: true);

        var tree = DssHarness.Core.Orchestration.MainTreeWriteLock.NameFor(_worktree);

        using var engine = DssHarness.Core.Platform.MachineWideMutex.TryHold(tree, "a test as the engine");

        Assert.NotNull(engine);

        var waits = DssHarness.Core.Platform.MachineWideHold.WaitBegins(tree);
        var writing = Task.Run(() => Call(runtime, AgentTools.CreateFile, ("path", "w.txt"), ("content", "written\n")));

        // Let go only once the write waits for the lock: it waited then, and wrote nothing meanwhile.
        await waits.WaitAsync(Token);
        Assert.False(writing.IsCompleted, "the side-task's write answered while the engine held the main tree's lock");
        Assert.False(File.Exists(Path.Combine(_worktree, "w.txt")), "the side-task wrote while the engine held the main tree's lock");

        engine.Dispose();

        var result = await writing;

        Assert.True(result.Ok, result.Text);
        Assert.Equal("written\n", Read("w.txt"));

        var said = Assert.Single(_events.All.OfType<Notice>());
        Assert.Matches($@"^waited (a moment|\d+(\.\d)? s) for {Regex.Escape(DssHarness.Core.Orchestration.MainTreeWriteLock.WaitedOutOnFromSideTask)} to end$", said.Text);
    }

    /// <summary>
    /// A step's agent takes no hold of the main tree's lock: its tree is the run's own, held by the run's own means, and
    /// its writes go straight through a lock another holds.
    /// </summary>
    [Fact]
    public async Task AStepAgentsWrite_TakesNoHoldOfTheMainTreesLock()
    {
        var runtime = Open(capabilities: [AgentCapability.Read, AgentCapability.Write]);

        using var engine = DssHarness.Core.Platform.MachineWideMutex.TryHold(
            DssHarness.Core.Orchestration.MainTreeWriteLock.NameFor(_worktree),
            "a test as the engine");

        Assert.NotNull(engine);

        var result = await Call(runtime, AgentTools.CreateFile, ("path", "w.txt"), ("content", "written\n"));

        Assert.True(result.Ok, result.Text);
        Assert.Equal("written\n", Read("w.txt"));
        Assert.Empty(_events.All.OfType<Notice>());
    }

    /// <summary>
    /// A side-task's edit of config.json, where a run is working over the tree, says in the chat where the edit reaches:
    /// the run's steps that start after it, and never one under way - for the agents' configuration is read when each
    /// step starts, as its prompts are. Where no run is live, or the file edited is another, nothing is said.
    /// </summary>
    [Fact]
    public async Task ASideTasksEditOfTheConfiguration_SaysInTheChatWhereItReaches_WhereARunIsLive()
    {
        var runtime = Open(capabilities: [AgentCapability.Read, AgentCapability.Write], sideTask: true, liveRun: () => "r1");

        var edited = await Call(runtime, AgentTools.CreateFile, ("path", ".harness-config/config.json"), ("content", "{}\n"), ("overwrite", true));

        Assert.True(edited.Ok, edited.Text);
        Assert.Equal(
            "run 'r1' is working over this tree: the edit of config.json reaches its steps that start after it, and never one under way",
            Assert.Single(_events.All.OfType<Notice>()).Text);

        var other = await Call(runtime, AgentTools.CreateFile, ("path", "plain.txt"), ("content", "x\n"));

        Assert.True(other.Ok, other.Text);
        Assert.Single(_events.All.OfType<Notice>());

        runtime.Dispose();
        var none = Open(capabilities: [AgentCapability.Read, AgentCapability.Write], sideTask: true);

        var unsaid = await Call(none, AgentTools.CreateFile, ("path", ".harness-config/config.json"), ("content", "{}\n"), ("overwrite", true));

        Assert.True(unsaid.Ok, unsaid.Text);
        Assert.Empty(_events.All.OfType<Notice>().Skip(1));
    }

    /// <summary>
    /// A step whose reads are narrowed (<c>graphReads: narrow</c>) is answered a whole <c>view_file</c> of a file the view
    /// holds as parsed over <see cref="CodebaseGraphTool.NarrowLines"/> lines with the file's outline in its place - the line
    /// saying how to read its lines, then every declaration with its span and its hash - recorded as a line of its graph's
    /// with what reading it whole would have cost and what the outline cost, and no denial among the run's; a range passes;
    /// a file the graph is not sure of passes as an escape <c>lowConfidence</c>; a <c>wholeFile</c> is an escape
    /// <c>stated</c> and lifts the narrowing for its file.
    /// </summary>
    [Fact]
    public async Task AWholeViewOfAFileOverNarrowLines_IsAnsweredWithItsOutline_WhileRangesPassAndEscapesAreLines()
    {
        var big = string.Join("\n", ["namespace Demo;", string.Empty, .. Enumerable.Range(1, 220).Select(at => $"// line {at} of the big file")]) + "\n";
        var generated = "// <auto-generated/>\n" + string.Join("\n", ["namespace Demo;", string.Empty, .. Enumerable.Range(1, 220).Select(at => $"// line {at} of the generated file")]) + "\n";
        using var tree = await CodebaseGraphToolTests.TreeAsync(("src/Big.cs", big), ("src/Generated.g.cs", generated));
        var queries = await CodebaseGraphToolTests.QueriesAsync(tree);
        var tool = CodebaseGraphToolTests.Tool(tree, queries);
        var lines = new List<GraphStepLine>();
        var runtime = Narrowing(tree, tool, lines);
        var declared = queries.OutlineFile("src/Big.cs")!;

        var outlined = await View(runtime, "src/Big.cs");

        Assert.True(outlined.Ok, outlined.Text);
        Assert.NotEmpty(declared);
        Assert.Equal(
            string.Join('\n', [
                "'src/Big.cs' is 222 lines and in the codebase graph, so its outline is given in place of the whole file: read the lines you need with start_line and end_line, or the file a page at a time with page, ask graph's body for a declaration by its name, or, if you need the file whole, say why with graph's wholeFile",
                $"outline of src/Big.cs ({ReportText.Counted(declared.Count, "declaration")}):",
                .. declared.Select(card => card.Start == card.End ? $" {card.Name} {card.Start}" : $" {card.Name} {card.Start}-{card.End}")]),
            outlined.Text);
        Assert.Equal((1, 0), (runtime.Tally.Calls, runtime.Tally.Denials));
        Assert.Empty(_events.All.OfType<PermissionDenied>());

        // What the whole read would have cost and what the outline given in its place cost: the two the step's figures weigh.
        Assert.Equal(
            new GraphOutlinedLine("src/Big.cs", 222, EstimatedTokens.OfBytes(big.Length), EstimatedTokens.Of(outlined.Text)),
            Assert.IsType<GraphOutlinedLine>(Assert.Single(lines)));

        // A range of the same file passes, narrowed by nothing.
        var ranged = await Call(runtime, AgentTools.ViewFile, ("path", "src/Big.cs"), ("start_line", 1), ("end_line", 4));
        Assert.True(ranged.Ok, ranged.Text);
        Assert.Single(lines);

        // A file the graph is not sure of passes whole, an escape lowConfidence with why.
        var unsure = await View(runtime, "src/Generated.g.cs");
        Assert.True(unsure.Ok, unsure.Text);
        var escaped = Assert.IsType<GraphEscapeLine>(lines.OfType<GraphEscapeLine>().Single());
        Assert.Equal(("src/Generated.g.cs", GraphEscapeLine.LowConfidence, "the graph holds it as generated code"), (escaped.Path, escaped.Escape, escaped.Why));

        // A wholeFile is an escape stated with the agent's reason, and lifts the narrowing for its file.
        Assert.True((await Call(runtime, AgentGraphSupport.ToolName, ("op", "wholeFile"), ("path", "src/Big.cs"), ("reason", "the move needs it whole"))).Ok);
        var stated = lines.OfType<GraphEscapeLine>().Single(line => line.Escape == GraphEscapeLine.Stated);
        Assert.Equal(("src/Big.cs", "the move needs it whole"), (stated.Path, stated.Why));

        var lifted = await View(runtime, "src/Big.cs");
        Assert.True(lifted.Ok, lifted.Text);
        Assert.StartsWith("1\tnamespace Demo;\n", lifted.Text, StringComparison.Ordinal);
        Assert.Single(lines.OfType<GraphOutlinedLine>());
        Assert.Equal(2, lines.OfType<GraphEscapeLine>().Count());
        Assert.Empty(lines.OfType<GraphDeniedLine>());
    }

    /// <summary>
    /// A side-task's write whose take of the main tree's lock fails - the lock cannot be opened - is refused with the lock's
    /// own words, recorded as every denial is, and nothing is written; the run goes on, its next call served.
    /// </summary>
    [Fact]
    public async Task ASideTasksWriteWhoseTakeOfTheTreesLockFails_IsRefusedWithTheLocksWords_AndTheRunGoesOn()
    {
        var failing = true;
        var runtime = Open(
            capabilities: [AgentCapability.Read, AgentCapability.Write],
            sideTask: true,
            treeLock: (main, token) => failing
                ? Task.FromException<DssHarness.Core.Platform.MachineWideHold?>(new DssHarness.Core.Results.HarnessException(DssHarness.Core.Results.HarnessExit.Refused, "The lock 'x' belongs to another user on this machine."))
                : DssHarness.Core.Orchestration.MainTreeWriteLock.HoldAsync(main, token));
        var said = DssHarness.Core.Orchestration.MainTreeWriteLock.Refusal(new InvalidOperationException("The lock 'x' belongs to another user on this machine.")).Reason;

        var refused = await Call(runtime, AgentTools.CreateFile, ("path", "w.txt"), ("content", "written\n"));

        Assert.Equal((false, said), (refused.Ok, refused.Text));
        Assert.False(File.Exists(Path.Combine(_worktree, "w.txt")));
        Assert.Equal(1, runtime.Tally.Denials);

        var denied = Assert.Single(_events.All.OfType<PermissionDenied>());
        Assert.Equal((AgentTools.CreateFile, AgentTools.CreateFile, DssHarness.Core.Orchestration.MainTreeWriteLock.Rule, said), (denied.Tool, denied.Subject, denied.Rule, denied.Reason));
        Assert.Equal(
            "the main tree's lock, which a side-task's write or leg holds for its duration, could not be taken: The lock 'x' belongs to another user on this machine",
            said);

        failing = false;
        var written = await Call(runtime, AgentTools.CreateFile, ("path", "w.txt"), ("content", "written\n"));

        Assert.True(written.Ok, written.Text);
        Assert.Equal("written\n", Read("w.txt"));
    }

    /// <summary>
    /// What stands alone in its turn and what holds a side-task's lock are two questions: a graph <c>wholeFile</c> stands
    /// alone - the narrowed reads beside it are answered by what it lifts, so they run before or after it as the model
    /// ordered them - and holds no lock, for it writes nothing; an <c>edit</c> of the graph's and every tool that writes or
    /// runs do both; the graph's other reads and the runtime's own do neither.
    /// </summary>
    [Fact]
    public async Task AWholeFile_StandsAloneInItsTurn_HoldingNoLock_WhileAnEditDoesBoth()
    {
        using var tree = await CodebaseGraphToolTests.TreeAsync(("src/Big.cs", BigFile));
        var runtime = Narrowing(tree, CodebaseGraphToolTests.Tool(tree, await CodebaseGraphToolTests.QueriesAsync(tree)), []);

        var calls = new[]
        {
            Request("w1", AgentGraphSupport.ToolName, ("op", "wholeFile"), ("path", "src/Big.cs"), ("reason", "the move needs it whole")),
            Request("e1", AgentGraphSupport.ToolName, ("op", "edit"), ("symbol", "Twice"), ("hash", "#aac0401c"), ("text", "x")),
            Request("f1", AgentGraphSupport.ToolName, ("op", "find"), ("query", "Total")),
            Request("c1", AgentTools.CreateFile, ("path", "n.txt"), ("content", "x")),
            Request("v1", AgentTools.ViewFile, ("path", "src/Big.cs")),
        };

        Assert.Equal(
            [(true, false), (true, true), (false, false), (true, true), (false, false)],
            calls.Select(call => (runtime.Alone(call), runtime.Locks(call))));
    }

    /// <summary>
    /// A side-task's leg tool holds none of the main tree's lock as the runtime serves it - a call waiting for its legs'
    /// slots would hold the engine's folds back for as long as it waited - and hands each of its calls the hold its legs
    /// take once each that works in the main tree is admitted: the main tree's lock, held while the hold is and free once it
    /// is let go, a measure's, a build's and a runner's alike; one that cannot be taken refused in the lock's own words. A
    /// step's agent's legs work in its own tree, and are handed none.
    /// </summary>
    [Fact]
    public async Task ASideTasksLegTool_HoldsNoneOfTheMainTreesLockAsItIsServed_AndHandsItsLegsTheHoldTheyTakeOnceAdmitted()
    {
        var name = DssHarness.Core.Orchestration.MainTreeWriteLock.NameFor(_worktree);
        var found = new List<string>();
        var failing = false;

        string Probe()
        {
            using var taken = DssHarness.Core.Platform.MachineWideMutex.TryHold(name, "a test as the engine");
            return taken is null ? "held" : "free";
        }

        async Task Hold(string tool, Func<CancellationToken, Task<IDisposable?>>? hold, CancellationToken token)
        {
            found.Add($"{tool} served: {Probe()}");

            if (hold is null)
            {
                found.Add($"{tool} handed no hold");
                return;
            }

            try
            {
                using (await hold(token))
                {
                    found.Add($"{tool} holding: {Probe()}");
                }

                found.Add($"{tool} let go: {Probe()}");
            }
            catch (DssHarness.Core.Results.HarnessException refused)
            {
                found.Add($"{tool} refused ({refused.ExitCode}): {refused.Message}");
            }
        }

        var legs = new AgentLegs
        {
            Measure = async (call, token) =>
            {
                await Hold("measure", call.HoldTree, token);
                return new AgentMeasureAnswer(Measured: true, Passed: true, "passed", Detail: null, Reason: null);
            },
            Build = async (call, token) =>
            {
                await Hold("build", call.HoldTree, token);
                return new AgentLegRun(new JsonObject { ["passed"] = true }, Refusal: null);
            },
            RunRunner = async (call, token) =>
            {
                await Hold("runner", call.HoldTree, token);
                return new AgentLegRun(new JsonObject { ["passed"] = true }, Refusal: null);
            },
            Runners = ["generate"],
        };
        var runtime = Open(
            sideTask: true,
            legs: legs,
            treeLock: (main, token) => failing
                ? Task.FromException<DssHarness.Core.Platform.MachineWideHold?>(new DssHarness.Core.Results.HarnessException(DssHarness.Core.Results.HarnessExit.Refused, "The lock 'x' belongs to another user on this machine."))
                : DssHarness.Core.Orchestration.MainTreeWriteLock.HoldAsync(main, token));

        Assert.True((await Call(runtime, AgentMeasureSupport.ToolName, ("leg", "native"), ("cell", "the cell"))).Ok);
        Assert.True((await Call(runtime, AgentLegCalls.BuildToolName, ("legs", new[] { "native" }))).Ok);
        Assert.True((await Call(runtime, AgentLegCalls.RunRunnerToolName, ("runner", "generate"))).Ok);

        failing = true;
        Assert.True((await Call(runtime, AgentLegCalls.RunRunnerToolName, ("runner", "generate"))).Ok);

        found.Add($"after: {Probe()}");

        var said = DssHarness.Core.Orchestration.MainTreeWriteLock.Refusal(new InvalidOperationException("The lock 'x' belongs to another user on this machine.")).Reason;

        Assert.Equal(
            [
                "measure served: free", "measure holding: held", "measure let go: free",
                "build served: free", "build holding: held", "build let go: free",
                "runner served: free", "runner holding: held", "runner let go: free",
                "runner served: free", $"runner refused ({DssHarness.Core.Results.HarnessExit.Refused}): {said}",
                "after: free",
            ],
            found);

        // A step's agent's legs work in its own tree: handed no hold of the main tree's.
        found.Clear();
        Assert.True((await Call(Open(legs: legs), AgentLegCalls.RunRunnerToolName, ("runner", "generate"))).Ok);
        Assert.Equal(["runner served: free", "runner handed no hold"], found);
    }

    /// <summary>
    /// The lock a side-task's graph call holds is its operation's: a read of the graph - here a <c>find</c> - holds none of
    /// the main tree's lock, as a <c>view_file</c> holds none, while an <c>edit</c>, a write, holds it as every write of its
    /// does.
    /// </summary>
    [Fact]
    public async Task ASideTasksGraphRead_HoldsNoneOfTheMainTreesLock_WhileItsGraphEditHoldsIt()
    {
        using var tree = await CodebaseGraphToolTests.TreeAsync();
        var name = DssHarness.Core.Orchestration.MainTreeWriteLock.NameFor(_worktree);
        var found = new List<(string Asked, string Lock)>();
        string Probe()
        {
            using var taken = DssHarness.Core.Platform.MachineWideMutex.TryHold(name, "a test as the engine");
            return taken is null ? "held" : "free";
        }

        var tool = CodebaseGraphToolTests.Tool(
            tree,
            await CodebaseGraphToolTests.QueriesAsync(tree),
            mayRead: _ =>
            {
                lock (found)
                {
                    found.Add(("read", Probe()));
                }

                return true;
            },
            mayWrite: _ =>
            {
                lock (found)
                {
                    found.Add(("write", Probe()));
                }

                return AgentPolicyAnswer.Allow;
            });
        var runtime = Open(capabilities: [AgentCapability.Read, AgentCapability.Write], sideTask: true, graph: new AgentGraphSupport(tool));

        var read = await Call(runtime, AgentGraphSupport.ToolName, ("op", "find"), ("query", "Total"));

        Assert.True(read.Ok, read.Text);
        Assert.NotEmpty(found);
        Assert.All(found, probe => Assert.Equal("free", probe.Lock));

        found.Clear();
        var edited = await Call(runtime, AgentGraphSupport.ToolName, ("op", "edit"), ("symbol", "Twice"), ("hash", "#aac0401c"), ("text", "    public static double Twice(IShape shape) => 0;"));

        Assert.True(edited.Ok, edited.Text);
        Assert.Contains(("write", "held"), found);
        Assert.All(found, probe => Assert.Equal("held", probe.Lock));
    }

    /// <summary>
    /// Where the run numbers its calls, an answer that may be cited says its number first and every other says none: a
    /// search's on a line of its own, each page of it alike, whoever gives the page; a leg tool's inside its JSON, which its
    /// record keeps without it; none for a write, a refusal or an input that does not read. <c>read_result</c> takes the
    /// number for the id. A run that numbers none answers as it always did.
    /// </summary>
    [Fact]
    public async Task AnAnswerThatMayBeCited_SaysItsNumberFirst_AndReadResultTakesIt()
    {
        Write("a.txt", string.Concat(Enumerable.Range(0, 9000).Select(at => $"one {at:D6} of the lines\n")));
        Write("b.txt", "one\n");
        var kept = Path.Combine(Path.GetDirectoryName(_step)!, "numbers");
        var runtime = Open(
            capabilities: [AgentCapability.Read, AgentCapability.Write, AgentCapability.Run],
            legs: Measuring((_, _) => Task.FromResult(new AgentMeasureAnswer(Measured: true, Passed: true, "passed", null, null))),
            calls: new AgentCallLog(_harness.FileSystem, kept, "one", TimeProvider.System));

        Assert.Equal("call 1\nb.txt\n 1: one", (await Call(runtime, AgentTools.SearchFiles, "s1", ("pattern", "one"), ("glob", "b.txt"))).Text);

        var paged = await Call(runtime, AgentTools.SearchFiles, "s2", ("pattern", "one"), ("glob", "a.txt"));
        var second = await Call(runtime, AgentTools.ReadResult, "s3", ("id", "2"), ("page", 2));

        Assert.StartsWith("call 2\npage 1 of ", paged.Text, StringComparison.Ordinal);
        Assert.StartsWith("call 2\npage 2 of ", second.Text, StringComparison.Ordinal);
        Assert.Equal(second.Text, (await Call(runtime, AgentTools.ReadResult, "s4", ("id", "s2"), ("page", 2))).Text);

        var measured = await Call(runtime, AgentMeasureSupport.ToolName, "m1", ("leg", "windows"), ("tests", new[] { "Shape" }), ("cell", "x"));

        Assert.StartsWith("{\"call\":3,", measured.Text, StringComparison.Ordinal);
        Assert.Equal((3, "passed"), (JsonNode.Parse(measured.Text)!["call"]!.GetValue<int>(), JsonNode.Parse(measured.Text)!["result"]!.GetValue<string>()));

        Assert.False((await Call(runtime, AgentTools.SearchFiles, "bad", ("nothing", "x"))).Text.StartsWith("call ", StringComparison.Ordinal));
        Assert.False((await Call(runtime, AgentTools.CreateFile, "w1", ("path", "c.txt"), ("content", "x"))).Text.StartsWith("call ", StringComparison.Ordinal));
        Assert.Equal(["s1", "s2", "m1"], AgentCallLog.Read(_harness.FileSystem, kept).Select(call => call.Id));

        Assert.Equal("b.txt\n 1: one", (await Call(Open(), AgentTools.SearchFiles, "s1", ("pattern", "one"), ("glob", "b.txt"))).Text);
    }

    /// <summary>
    /// A graph edit the policy refuses is answered with the policy's refusal and recorded as every denial is - its event,
    /// the run's count - as a <c>replace_in_file</c> the policy refuses is; the file is as it was.
    /// </summary>
    [Fact]
    public async Task AGraphEditThePolicyRefuses_IsRecordedAsEveryDenialIs()
    {
        using var tree = await CodebaseGraphToolTests.TreeAsync();
        var before = File.ReadAllText(Path.Combine(tree.Tree, "src", "Geometry.cs"));
        var refusal = new AgentPolicyAnswer.Denied("Write(src/**)", AgentPolicySource.Config, "'src/Geometry.cs' is denied by Write(src/**)");
        var tool = CodebaseGraphToolTests.Tool(tree, await CodebaseGraphToolTests.QueriesAsync(tree), mayWrite: _ => refusal);
        var runtime = Open(capabilities: [AgentCapability.Read, AgentCapability.Write], graph: new AgentGraphSupport(tool));

        var edited = await Call(runtime, AgentGraphSupport.ToolName, ("op", "edit"), ("symbol", "Twice"), ("hash", "#aac0401c"), ("text", "    public static double Twice(IShape shape) => 0;"));

        Assert.Equal((false, refusal.Reason), (edited.Ok, edited.Text));
        Assert.Equal(1, runtime.Tally.Denials);

        var denied = Assert.Single(_events.All.OfType<PermissionDenied>());
        Assert.Equal((AgentGraphSupport.ToolName, "src/Geometry.cs", "Write(src/**)", refusal.Reason), (denied.Tool, denied.Subject, denied.Rule, denied.Reason));
        Assert.Equal(before, File.ReadAllText(Path.Combine(tree.Tree, "src", "Geometry.cs")));
    }

    /// <summary>
    /// Each write of the run's is followed by its graph's sync, by what it wrote, once the graph is asked: a file created or edited by its path, both
    /// ends of a move, a directory deleted whole by the directory - which names every file the graph held beneath it - and a
    /// runner that writes the tree, which may have written anything, by no path; a read is followed by nothing.
    /// </summary>
    [Fact]
    public async Task EachWrite_IsFollowedByTheGraphsSync_ByWhatItWrote()
    {
        var synced = new List<(string Tool, IReadOnlyList<string>? Paths)>();
        var legs = new AgentLegs
        {
            RunRunner = async (call, _) =>
            {
                // The legs of a runner that writes the tree run what follows its writes as their last in the tree leaves it.
                await call.TreeWritten!();

                return new AgentLegRun(new JsonObject { ["passed"] = true }, Refusal: null);
            },
            Runners = ["generate"],
        };
        using var behind = new GraphBehindWrites(
            (write, _) =>
            {
                synced.Add((write.Tool, write.Paths));
                return Task.FromResult<string?>(null);
            },
            new TimerClock());
        var runtime = Open(legs: legs, graph: new AgentGraphSupport(null, Behind: behind));

        async Task Followed(Task<AgentToolCallResult> call)
        {
            Assert.True((await call).Ok);
            await behind.UpToDateAsync(Token);
        }

        await Followed(Call(runtime, AgentTools.CreateFile, ("path", "src/a.txt"), ("content", "alpha\n")));
        await Followed(View(runtime, "src/a.txt"));
        await Followed(Replace(runtime, "src/a.txt", "alpha", "beta"));
        await Followed(Call(runtime, AgentTools.MovePath, ("from", "src"), ("to", "lib")));
        await Followed(Call(runtime, AgentTools.DeleteDirectory, ("path", "lib"), ("recursive", true)));
        await Followed(Call(runtime, AgentLegCalls.RunRunnerToolName, ("runner", "generate")));

        Assert.Equal(
            [
                (AgentTools.CreateFile, Path.Combine(_worktree, "src", "a.txt")),
                (AgentTools.ReplaceInFile, Path.Combine(_worktree, "src", "a.txt")),
                (AgentTools.MovePath, Path.Combine(_worktree, "src") + " | " + Path.Combine(_worktree, "lib")),
                (AgentTools.DeleteDirectory, Path.Combine(_worktree, "lib")),
                (AgentLegCalls.RunRunnerToolName, (string?)null),
            ],
            synced.Select(write => (write.Tool, write.Paths is { } paths ? string.Join(" | ", paths) : null)));
    }

    /// <summary>
    /// A write whose graph sync could not be made stands, answered as written, and the run is told what the sync answered of
    /// it - what the view owes - as a notice, once its next call ends; a write whose sync went through tells it nothing.
    /// </summary>
    [Fact]
    public async Task AWriteWhoseGraphSyncFailed_StandsAnswered_AndTheRunIsToldWhatTheViewOwes()
    {
        const string Owes = "the codebase graph's view 'base' owes a sync: create_file wrote 'src/b.txt', and the view was not synced after it: the disk is full";
        using var behind = new GraphBehindWrites((write, _) => Task.FromResult(write.Paths![0].EndsWith("b.txt", StringComparison.Ordinal) ? Owes : null), new TimerClock());
        var runtime = Open(graph: new AgentGraphSupport(null, Behind: behind));

        Assert.True((await Call(runtime, AgentTools.CreateFile, "call_1", ("path", "src/a.txt"), ("content", "alpha\n"))).Ok);
        await behind.UpToDateAsync(Token);
        Assert.True((await Call(runtime, AgentTools.CreateFile, "call_2", ("path", "src/b.txt"), ("content", "beta\n"))).Ok);
        await behind.UpToDateAsync(Token);

        Assert.Equal("beta\n", Read("src/b.txt"));
        Assert.Empty(_events.All.OfType<Notice>());
        Assert.True((await View(runtime, "src/b.txt")).Ok);
        Assert.Equal([Owes], _events.All.OfType<Notice>().Select(notice => notice.Text));
    }

    /// <summary>
    /// A write whose graph sync meets a place the walk could not see past stands, answered as written; the place is raised, as every untold path
    /// is, once the run's next call is kept and ended as answered - never as one that failed - and once alone: the call after it runs as any other.
    /// </summary>
    [Fact]
    public async Task AWriteWhoseGraphSyncMeetsAnUntoldPlace_IsKeptAndEnded_ThenThePlaceIsRaised()
    {
        var untold = new UntoldPathException(Path.Combine(_worktree, "src", "a.txt"), Path.Combine(_worktree, "src"), UntoldPast.Why);
        using var behind = await MetAsync(untold);
        var runtime = Open(graph: new AgentGraphSupport(null, Behind: behind));

        var raised = await Assert.ThrowsAsync<UntoldPathException>(() => Call(runtime, AgentTools.CreateFile, ("path", "src/a.txt"), ("content", "alpha\n")));

        Assert.Same(untold, raised);
        Assert.Equal("alpha\n", Read("src/a.txt"));
        var finished = Assert.Single(_events.All.OfType<ToolCallFinished>());
        Assert.Equal(("call_1", true), (finished.Id, finished.Ok));
        Assert.Equal(1, runtime.Tally.Calls);

        Assert.True((await Call(runtime, AgentTools.ReplaceInFile, "call_2", ("path", "src/a.txt"), ("old_string", "alpha"), ("new_string", "beta"))).Ok);
        Assert.Equal("beta\n", Read("src/a.txt"));
    }

    /// <summary>The syncs behind a run's writes, one of which met <paramref name="met"/>, which no call raised yet; every later one goes through.</summary>
    internal static async Task<GraphBehindWrites> MetAsync(Exception met)
    {
        var first = true;
        var behind = new GraphBehindWrites(
            (_, _) =>
            {
                var raises = first;
                first = false;
                return raises ? Task.FromException<string?>(met) : Task.FromResult<string?>(null);
            },
            new TimerClock());
        behind.Wrote(AgentGraphWrite.Command("before"));
        await behind.UpToDateAsync(TestContext.Current.CancellationToken);
        return behind;
    }

    /// <summary>
    /// A served write - Claude Code's, whose own stream ends the call - whose graph sync meets a place the walk could not see
    /// past stands, and its call is kept as answered before the place is raised.
    /// </summary>
    [Fact]
    public async Task AServedWriteWhoseGraphSyncMeetsAnUntoldPlace_IsKept_ThenThePlaceIsRaised()
    {
        var untold = new UntoldPathException(Path.Combine(_worktree, "src", "a.txt"), Path.Combine(_worktree, "src"), UntoldPast.Why);
        using var behind = await MetAsync(untold);
        var runtime = Open(graph: new AgentGraphSupport(null, Behind: behind));

        var raised = await Assert.ThrowsAsync<UntoldPathException>(() => runtime.ServeAsync(Request("call_1", AgentTools.CreateFile, ("path", "src/a.txt"), ("content", "alpha\n")), Token));

        Assert.Same(untold, raised);
        Assert.Equal("alpha\n", Read("src/a.txt"));
        Assert.Equal(1, runtime.Tally.Calls);
        Assert.Empty(_events.All.OfType<ToolCallFinished>());
    }

    /// <summary>
    /// A whole view the narrowing answers with the file's outline shows the agent the file's declarations and none of its
    /// lines: it is no view an edit may follow and no read of the run's, while a range of the same file is both.
    /// </summary>
    [Fact]
    public async Task AWholeViewAnsweredWithTheOutline_IsNoViewAnEditMayFollow_NorARead()
    {
        using var tree = await CodebaseGraphToolTests.TreeAsync(("src/Big.cs", BigFile));
        var runtime = Narrowing(tree, CodebaseGraphToolTests.Tool(tree, await CodebaseGraphToolTests.QueriesAsync(tree)), []);
        var outlined = await View(runtime, "src/Big.cs");

        Assert.True(outlined.Ok, outlined.Text);
        Assert.StartsWith("'src/Big.cs' is 222 lines and in the codebase graph, so its outline is given in place of the whole file: ", outlined.Text, StringComparison.Ordinal);
        Assert.Empty(runtime.Tally.Files);

        var unseen = await Replace(runtime, "src/Big.cs", "// line 1 of the big file", "// the first line of the big file");

        Assert.Equal((false, AgentToolRuntime.NeverViewed), (unseen.Ok, unseen.Text));

        Assert.True((await Call(runtime, AgentTools.ViewFile, ("path", "src/Big.cs"), ("start_line", 1), ("end_line", 4))).Ok);
        Assert.Equal([Path.Combine(tree.Tree, "src", "Big.cs")], runtime.Tally.Files);

        var edited = await Replace(runtime, "src/Big.cs", "// line 1 of the big file", "// the first line of the big file");

        Assert.True(edited.Ok, edited.Text);
    }

    /// <summary>
    /// A page of a graph body is a view of the files whose lines it served, as they were read, and of no other: after page
    /// 1, a file whose lines only a later page holds is no view an edit may follow; after page 2 - read from what page 1
    /// kept, the file changed on disk since - it is the view of the file as its lines were read, so the edit meets the
    /// change and is refused, never made over lines the agent did not see.
    /// </summary>
    [Fact]
    public async Task APageOfAGraphBody_IsAViewOfTheFilesItServed_AsTheyWereRead()
    {
        var big = "namespace Demo;\n\npublic static class Big\n{\n" + string.Concat(Enumerable.Range(0, 700).Select(at => $"    // line {at}\n")) + "}\n";
        using var tree = await CodebaseGraphToolTests.TreeAsync(("src/Big.cs", big));
        using var pages = new TempDirectory();
        var store = new DssHarness.Core.Codebase.GraphPageStore(pages.Combine("graph-pages"), tree.Harness.FileSystem);
        var runtime = Narrowing(tree, CodebaseGraphToolTests.Tool(tree, await CodebaseGraphToolTests.QueriesAsync(tree), sync: false, pages: store), []);
        var geometry = Path.Combine(tree.Tree, "src", "Geometry.cs");

        var first = await Call(runtime, AgentGraphSupport.ToolName, ("op", "body"), ("symbols", new[] { "Demo.Big", "Twice" }), ("full", true));
        var unseen = await Replace(runtime, "src/Geometry.cs", "return Total([shape, shape]);", "return 0;");

        Assert.True(first.Ok, first.Text);
        Assert.Equal((false, AgentToolRuntime.NeverViewed), (unseen.Ok, unseen.Text));

        File.WriteAllText(geometry, "// formatted\n" + File.ReadAllText(geometry));
        var second = await Call(runtime, AgentGraphSupport.ToolName, ("op", "body"), ("symbols", new[] { "Demo.Big", "Twice" }), ("full", true), ("page", 2));
        var stale = await Replace(runtime, "src/Geometry.cs", "return Total([shape, shape]);", "return 0;");

        Assert.True(second.Ok, second.Text);
        Assert.StartsWith("page 2 of 2 · the last\n", second.Text, StringComparison.Ordinal);
        Assert.Equal((false, AgentToolRuntime.ChangedSinceViewed), (stale.Ok, stale.Text));
        Assert.StartsWith("// formatted\n", File.ReadAllText(geometry), StringComparison.Ordinal);
        Assert.Contains("return Total([shape, shape]);", File.ReadAllText(geometry), StringComparison.Ordinal);
    }

    /// <summary>
    /// A page past the first of a graph answer is said in its call's end as the graph tool kept it - its operation and the
    /// ask as the tool resolved it - and a run's account counts its pages by that alone: a depth written <c>2</c> and
    /// <c>2.0</c>, a depth left out and written <c>1</c> (the default the tool fills in), and a node named by its name and by
    /// its handle are each one answer asked twice, never two answers by how the call spelled the ask - and a page written
    /// <c>3.0e0</c> is the page 3 the tool gave. A first page and a refused page say none.
    /// </summary>
    [Fact]
    public async Task AGraphPagesCallEnd_SaysTheAnswerAsTheToolKeptIt_AndARunCountsEachSpellingOfOneAskAsOneAnswer()
    {
        using var tree = await CodebaseGraphToolTests.TreeAsync(("src/Hub.cs", CodebaseGraphToolTests.HubFile(220, CodebaseGraphToolTests.Longer)), ("src/Kin.cs", CodebaseGraphToolTests.KinFile(220, CodebaseGraphToolTests.Longer)));
        var runtime = OverTree(tree, new AgentGraphSupport(CodebaseGraphToolTests.Tool(tree, await CodebaseGraphToolTests.QueriesAsync(tree))));
        var first = await runtime.RunAsync(new AgentToolCallRequest("n0", AgentGraphSupport.ToolName, """{"op":"node","symbol":"Stem"}"""), Token);
        var handle = first.Text.Split('\n')[1][..6];

        (string Id, string Input)[] asks =
        [
            ("d1", """{"op":"related","symbol":"Leaf","relation":"callers","depth":2,"page":2}"""),
            ("d2", """{"page":3.0e0,"depth":2.0,"relation":"callers","symbol":"Leaf","op":"related"}"""),
            ("c1", """{"op":"related","symbol":"Stem","relation":"derived","page":2}"""),
            ("c2", """{"op":"related","symbol":"Stem","relation":"derived","depth":1,"page":3}"""),
            ("n1", """{"op":"node","symbol":"Stem","page":2}"""),
            ("n2", $$"""{"op":"node","symbol":"{{handle}}","page":4}"""),
            ("past", """{"op":"related","symbol":"Stem","relation":"derived","page":9}"""),
        ];

        foreach (var (id, input) in asks)
        {
            var answered = await runtime.RunAsync(new AgentToolCallRequest(id, AgentGraphSupport.ToolName, input), Token);
            Assert.Equal(id != "past", answered.Ok);
        }

        var ends = _events.All.OfType<ToolCallFinished>().ToDictionary(end => end.Id, StringComparer.Ordinal);

        // Each pair is one answer as the tool kept it; the three answers are three keys, a first page and a refusal none.
        Assert.Equal(
            [("related", 2), ("related", 3), ("related", 2), ("related", 3), ("node", 2), ("node", 4)],
            asks.SkipLast(1).Select(ask => (ends[ask.Id].GraphPage!.Op, ends[ask.Id].GraphPage!.Page)));
        Assert.Equal(
            [true, true, true],
            new[] { ("d1", "d2"), ("c1", "c2"), ("n1", "n2") }.Select(pair => ends[pair.Item1].GraphPage!.Answer == ends[pair.Item2].GraphPage!.Answer));
        Assert.Equal(3, new[] { "d1", "c1", "n1" }.Select(id => ends[id].GraphPage!.Answer).Distinct(StringComparer.Ordinal).Count());
        Assert.Equal((null, null), (ends["n0"].GraphPage, ends["past"].GraphPage));

        // The run's account: six pages past the first, the deepest answer the node's - asked twice, not once by each spelling.
        var spend = new DssHarness.Core.Orchestration.Flow.AgentRunSpend(AgentProviders.Resolve(new DssHarness.Core.Configuration.HarnessConfig()).Providers!, serving: null);

        foreach (var end in ends.Values)
        {
            await spend.EmitAsync(new ToolCallStarted(end.Id, AgentGraphSupport.ToolName, AgentToolRunner.Harness));
            await spend.EmitAsync(end);
        }

        Assert.Equal(new DssHarness.Core.Orchestration.Flow.FlowStepGraphPages(6, new DssHarness.Core.Orchestration.Flow.FlowStepGraphAsk("node", 2, 4)), spend.Account().GraphPages);
    }

    /// <summary>A C# file of 222 lines, past the narrowing's bound.</summary>
    private static readonly string BigFile = string.Join("\n", ["namespace Demo;", string.Empty, .. Enumerable.Range(1, 220).Select(at => $"// line {at} of the big file")]) + "\n";

    /// <summary>A step's runtime over <paramref name="tree"/> whose whole reads are narrowed by <paramref name="tool"/>, its graph lines kept in <paramref name="lines"/>.</summary>
    private AgentToolRuntime Narrowing(CodebaseGraphTree tree, CodebaseGraphTool tool, List<GraphStepLine> lines, IFileSystem? files = null)
        => OverTree(tree, new AgentGraphSupport(tool, line => lines.Add(line), Operations: CodebaseGraphTool.Operations(write: true, narrow: true), Narrow: true), files);

    /// <summary>
    /// A step's runtime over <paramref name="tree"/>, reading and writing it, given <paramref name="graph"/> - none where it
    /// is null - or, where <paramref name="workingIn"/> is given, working in that tree instead, reading it and the graph's tree
    /// and writing only its own.
    /// </summary>
    private AgentToolRuntime OverTree(CodebaseGraphTree tree, AgentGraphSupport? graph, IFileSystem? files = null, string? workingIn = null)
    {
        var fetch = new HarnessFetch(new RunningToolDouble("1.2.3"), WebNamesDouble.AllPublic, new WebEndpoint(_ => WebEndpoint.Page("page", "text/plain")));
        var host = new AgentToolHost(
            files ?? tree.Harness.FileSystem,
            tree.Harness.Platform,
            tree.Harness.GitClient,
            new PhaseRunner(tree.Harness.ProcessRunner, files ?? tree.Harness.FileSystem, tree.Harness.Output),
            tree.Harness.ChildSessions,
            fetch,
            new RunningToolDouble("1.2.3"),
            TimeProvider.System);
        var working = workingIn ?? tree.Tree;
        var ground = PolicyGrounds.Of(working, workingIn is null ? [tree.Tree] : [working, tree.Tree], [working], [], [], [], [AgentCapability.Read, AgentCapability.Write]);
        var runtime = host.Open(AgentRuns.Of(_step, working, ground: ground) with { Graph = graph }, _events);

        _opened.Add(fetch);
        _opened.Add(runtime);

        return runtime;
    }

    private static Task<AgentToolCallResult> Call(AgentToolRuntime runtime, string tool, params (string Name, object? Value)[] members)
        => Call(runtime, tool, "call_1", members);

    private static Task<AgentToolCallResult> Call(AgentToolRuntime runtime, string tool, string id, params (string Name, object? Value)[] members)
        => runtime.RunAsync(Request(id, tool, members), Token);

    private static Task<AgentToolCallResult> View(AgentToolRuntime runtime, string path) => Call(runtime, AgentTools.ViewFile, ("path", path));

    private static Task<AgentToolCallResult> Replace(AgentToolRuntime runtime, string path, string old, string replacement)
        => Call(runtime, AgentTools.ReplaceInFile, ("path", path), ("old_string", old), ("new_string", replacement));

    private void Write(string relative, string text)
    {
        var full = Path.Combine(_worktree, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, text);
    }

    private string Read(string relative) => File.ReadAllText(Path.Combine(_worktree, relative));

    /// <summary>
    /// A hidden place that is a link turned between two calls of one agent is refused where it leads by the second. Red where the
    /// runtime decided every call by where it led as the agent started, and served the file.
    /// </summary>
    [Fact]
    public async Task AHiddenPlaceTurnedBetweenTwoCalls_IsRefusedWhereItLeadsByTheSecond()
    {
        using var home = new TempDirectory();
        var link = home.Combine("link");
        Directory.CreateDirectory(home.Combine("first"));
        Directory.CreateDirectory(Path.Combine(_worktree, "kept"));
        await File.WriteAllTextAsync(Path.Combine(_worktree, "kept", "two.txt"), "the text", Token);
        TestLinks.DirectoryLink(link, home.Combine("first"));

        var runtime = Open(claudeCodeDirectories: [link]);
        Task<AgentToolCallResult> View() => runtime.RunAsync(new AgentToolCallRequest("a", AgentTools.ViewFile, "{\"path\":\"kept/two.txt\"}"), Token);

        Assert.Contains("the text", (await View()).Text, StringComparison.Ordinal);

        TestLinks.RemoveDirectoryLink(link);
        TestLinks.DirectoryLink(link, Path.Combine(_worktree, "kept"));

        var second = await View();

        Assert.Contains("lies in a Claude Code directory this run reads", second.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("the text", second.Text, StringComparison.Ordinal);
    }

    private AgentToolRuntime Open(
        IReadOnlyList<AgentCapability>? capabilities = null,
        IReadOnlyList<AgentRestriction>? restrictions = null,
        IReadOnlyList<string>? webDomains = null,
        string? reporterRoot = null,
        IReadOnlyList<string>? writable = null,
        ILineMask? mask = null,
        AgentChildSettings? child = null,
        IReadOnlyList<string>? withheld = null,
        WebEndpoint? endpoint = null,
        IReadOnlyList<string>? claudeCodeDirectories = null,
        IFileSystem? fileSystem = null,
        IReadOnlyList<string>? writes = null,
        AgentLimits? limits = null,
        IProcessRunner? processes = null,
        TimeProvider? clock = null,
        AgentWebSearch? webSearch = null,
        AgentNativeAsk? native = null,
        bool sideTask = false,
        Func<string?>? liveRun = null,
        AgentGraphSupport? graph = null,
        AgentLegs? legs = null,
        Func<string, CancellationToken, Task<DssHarness.Core.Platform.MachineWideHold?>>? treeLock = null,
        Func<string?, CancellationToken, Task<IReadOnlyList<string>>>? issues = null,
        IAgentIssues? keptIssues = null,
        Func<CancellationToken, Task<IReadOnlyList<string>>>? slices = null,
        IAgentNotes? notes = null,
        bool standing = false,
        IReadOnlyList<string>? slots = null,
        AgentStepStart? stepStart = null,
        string? working = null,
        Func<(string Program, IReadOnlyList<string> Prefix)>? self = null,
        bool rules = true,
        IHarnessOutput? phaseOutput = null,
        DssHarness.Core.Git.IGitClient? git = null,
        AgentCallLog? calls = null,
        AgentWorkspace? workspace = null,
        AgentPolicyGround? stands = null)
    {
        working ??= _worktree;
        var ground = PolicyGrounds.Of(
            working,
            [_main],
            writable ?? [working],
            slots ?? [],
            claudeCodeDirectories ?? [],
            restrictions ?? [],
            capabilities,
            webDomains,
            writes,
            reporterRoot,
            worktreeRules: rules,
            protectedPaths: rules) with { StepStart = stepStart };

        if (sideTask)
        {
            ground = ground with { SideTask = true, LiveRun = liveRun, WorktreeRules = false, ProtectedPaths = false };
        }

        ground = stands ?? ground;

        var fetch = new HarnessFetch(new RunningToolDouble("1.2.3"), WebNamesDouble.AllPublic, endpoint ?? new WebEndpoint(_ => WebEndpoint.Page("page", "text/plain")));
        var files = fileSystem ?? _harness.FileSystem;
        var search = webSearch is null ? null : Search(fetch, clock ?? TimeProvider.System);
        var host = new AgentToolHost(files, _harness.Platform, git ?? _harness.GitClient, new PhaseRunner(processes ?? _harness.ProcessRunner, files, phaseOutput ?? _harness.Output), _harness.ChildSessions, fetch, new RunningToolDouble("1.2.3"), clock ?? TimeProvider.System, search: search)
        {
            TreeLock = treeLock ?? DssHarness.Core.Orchestration.MainTreeWriteLock.HoldAsync,

            // This test process is no such program as the tool: a verb harness_read runs is the build's own tool, as a host runs it.
            Self = self ?? (() => (TestHost.DotnetExecutable, ["exec", CliRunner.CliAssemblyPath])),
        };
        var run = AgentRuns.Of(_step, working, mask, ground, limits, child, withheld, webSearch);
        var runtime = host.Open(run with { Workspace = workspace ?? run.Workspace, NativeSearch = native is null ? null : new NoWire(), Graph = graph, Legs = legs, Issues = issues, KeptIssues = keptIssues, Slices = slices, Notes = notes, KeepsStanding = standing, Calls = calls }, _events, native);

        _opened.Add(fetch);
        _opened.Add(runtime);

        return runtime;
    }

    /// <summary>
    /// A file system whose held directories refuse, where <c>held</c> says so, to remove a file begun beside
    /// <c>file</c>, and which, once that file is begun, has <c>file</c> changed on the disk where
    /// <c>moved</c> says so, or else standing at <c>elsewhere</c> as it is next opened - as another
    /// program, or a link put in its place, would leave it while an edit copies it through.
    /// </summary>
    private sealed class MetWhileBegun : PassThroughFileSystem
    {
        private readonly bool _moved;
        private readonly string _elsewhere;
        private readonly IHeldNative _native;
        private bool _begun;

        public MetWhileBegun(IFileSystem inner, string file, bool moved, string elsewhere, bool held)
            : base(inner)
        {
            _moved = moved;
            _elsewhere = elsewhere;
            _native = new BegunBeside(Path.GetFileName(file) + ".tmp-", held, () =>
            {
                _begun = true;

                if (moved)
                {
                    File.WriteAllText(file, "one\ntwo\nthree\n");
                }
            });
        }

        public override HeldDirectory Hold(string anchor, string directory, bool make, string? asked = null)
            => HeldDirectory.Hold(_native, anchor, directory, make, asked);

        public override string FinalPathOf(Stream opened) => _begun && !_moved ? _elsewhere : base.FinalPathOf(opened);
    }

    /// <summary>
    /// A file system whose held directories refuse to remove a file begun beside <c>file</c>, and which, once that file is
    /// begun, cannot tell where <c>file</c> leads as it is opened again - <c>untold</c>, a place past which the walk cannot
    /// see, met as an edit opens the file it copies through.
    /// </summary>
    private sealed class UntoldWhileBegun : PassThroughFileSystem
    {
        private readonly string _file;
        private readonly UntoldPathException _untold;
        private readonly IHeldNative _native;
        private bool _begun;

        public UntoldWhileBegun(IFileSystem inner, string file, UntoldPathException untold)
            : base(inner)
        {
            _file = file;
            _untold = untold;
            _native = new BegunBeside(Path.GetFileName(file) + ".tmp-", held: true, () => _begun = true);
        }

        public override HeldDirectory Hold(string anchor, string directory, bool make, string? asked = null)
            => HeldDirectory.Hold(_native, anchor, directory, make, asked);

        public override Stream OpenRead(string path)
            => _begun && string.Equals(path, _file, StringComparison.Ordinal) ? throw _untold : base.OpenRead(path);
    }

    /// <summary>
    /// This system's way of acting on held directories, <paramref name="begun"/> told as each file whose name begins with
    /// <paramref name="prefix"/> is made, and its removal refused where <paramref name="held"/> says so.
    /// </summary>
    private sealed class BegunBeside(string prefix, bool held, Action begun)
        : RefusingRemoval(name => held && name.StartsWith(prefix, StringComparison.Ordinal), "the file begun is held")
    {
        private readonly string _prefix = prefix;

        public override Microsoft.Win32.SafeHandles.SafeFileHandle CreateFile(Microsoft.Win32.SafeHandles.SafeFileHandle parent, string name, string path, bool ownersAlone)
        {
            if (name.StartsWith(_prefix, StringComparison.Ordinal))
            {
                begun();
            }

            return base.CreateFile(parent, name, path, ownersAlone);
        }
    }

    /// <summary>A run's leg tools that measure alone, by <paramref name="measure"/>.</summary>
    private static AgentLegs Measuring(Func<AgentMeasureCall, CancellationToken, Task<AgentMeasureAnswer>> measure) => new() { Measure = measure };

    /// <summary>The harness's own search over <paramref name="fetch"/>, its pace kept beside the step's records.</summary>
    private DssHarness.Core.Web.Search.HarnessWebSearch Search(HarnessFetch fetch, TimeProvider clock)
    {
        var files = new PhysicalFileSystem(DssHarness.Core.Platform.FilePermissionsFactory.Create());
        var indexes = new DssHarness.Core.Web.Index.WebIndexes(files, new DssHarness.Core.Web.Index.SitemapFill(files, fetch, clock, (_, _) => Task.CompletedTask), clock);
        var pace = new DssHarness.Core.Web.Search.WebSearchPace(files, () => Path.Combine(_step, "..", "pace.json"), clock, (_, _) => Task.CompletedTask, new DssHarness.Core.Execution.ProcessIdentity(new DssHarness.Core.Platform.HostPlatform()));
        var search = new DssHarness.Core.Web.Search.HarnessWebSearch(DssHarness.Core.Web.Search.WebSearchKinds.OfThisBuild, fetch, indexes, pace, files, clock);

        _opened.Add(search);
        _opened.Add(indexes);
        _indexes = indexes;

        return search;
    }

    /// <summary>The step's search of the sources <c>alpha</c> and <c>beta</c>, whose endpoints answer as a test's does.</summary>
    private static AgentWebSearch TwoSources(int maxPerStep = 60)
        => new(
            [
                WebSearchFixtures.Source("alpha", """{ "kind": "json-api", "description": "Alpha's answers", "url": "https://alpha.example.test/?q={query}", "items": "$.items", "title": "{@.title}", "link": "{@.link}" }"""),
                WebSearchFixtures.Source("beta", """{ "kind": "json-api", "description": "Beta's packages", "url": "https://beta.example.test/?q={query}", "items": "$.items", "title": "{@.title}", "link": "{@.link}" }"""),
            ],
            maxPerStep,
            new Dictionary<string, DssHarness.Core.Web.Search.WebSearchKey>());

    private static HttpResponseMessage SearchAnswer(string body, HttpStatusCode status = HttpStatusCode.OK)
        => new(status) { Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json") };

    /// <summary>
    /// A process runner that starts nothing: each command ends at once, having printed nothing, its container having
    /// missed a process - or, given <paramref name="stop"/>, is stopped by it, the stop saying what the container missed.
    /// </summary>
    private sealed class Uncontaining(CancellationTokenSource? stop = null) : IProcessRunner
    {
        public List<ProcessRequest> Started { get; } = [];

        public async Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default)
        {
            Started.Add(request);

            if (stop is not null)
            {
                await stop.CancelAsync();
                throw new ProcessStoppedException("a process outside the job", cancellationToken);
            }

            return new ProcessResult(0, string.Empty, string.Empty, TimeSpan.Zero, TimedOut: false) { Uncontained = "a process outside the job" };
        }

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command) => new(command, DssHarness.Core.Hosts.ProgramFound.OnPath, command);

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command, string startsIn) => Locate(command);
    }

    /// <summary>A file system that stops <paramref name="stop"/> once it has been asked what <paramref name="at"/> text files are.</summary>
    private sealed class StoppingAtKinds(IFileSystem inner, CancellationTokenSource stop, int at) : PassThroughFileSystem(inner)
    {
        private int _asked;

        public override PathKind KindOf(string path)
        {
            if (path.EndsWith(".txt", StringComparison.Ordinal) && Interlocked.Increment(ref _asked) == at)
            {
                stop.Cancel();
            }

            return base.KindOf(path);
        }
    }

    /// <summary>
    /// A file system whose walk passes by a directory 'locked' it cannot read, beside each directory walked, and which
    /// cannot say what 'b.txt' is.
    /// </summary>
    private sealed class UnreadPlaces(IFileSystem inner) : PassThroughFileSystem(inner)
    {
        public override IEnumerable<string> EnumerateReachableFiles(string path, Action<string, Exception> unread)
        {
            unread(Path.Combine(path, "locked"), new UnauthorizedAccessException("it is closed to this process."));
            return base.EnumerateReachableFiles(path, unread);
        }

        public override PathKind KindOf(string path)
            => Path.GetFileName(path) == "b.txt" ? throw new IOException("it could not be looked up.") : base.KindOf(path);
    }

    /// <summary>
    /// A file system that cannot say how large three files are: 'null.txt' and 'range.txt' by a guard's refusal, as a defect
    /// of the tool's own would refuse, and 'held.txt' by a file system's fault.
    /// </summary>
    private sealed class FaultingStandings(IFileSystem inner) : PassThroughFileSystem(inner)
    {
        public override FileStanding? StandingOf(string path) => Path.GetFileName(path) switch
        {
            "null.txt" => throw new ArgumentNullException(nameof(path)),
            "range.txt" => throw new ArgumentOutOfRangeException(nameof(path)),
            "held.txt" => throw new IOException("it is held by another process."),
            _ => base.StandingOf(path),
        };
    }

    /// <summary>
    /// A file system whose reader of one file refuses each read of it in words of its own, naming its path, as a reader of
    /// bytes it cannot take does; where an opened file stands named through the reader to the stream it wraps.
    /// </summary>
    private sealed class ReaderRefuses(IFileSystem inner, string refused) : PassThroughFileSystem(inner)
    {
        public override Stream OpenRead(string path)
            => string.Equals(Path.GetFullPath(path), Path.GetFullPath(refused), StringComparison.Ordinal) ? new Refusing(base.OpenRead(path), path) : base.OpenRead(path);

        public override string FinalPathOf(Stream opened) => base.FinalPathOf(opened is Refusing refusing ? refusing.Inner : opened);

        /// <summary>A stream each read of which is refused in its reader's own words, naming the file's path.</summary>
        private sealed class Refusing(Stream inner, string path) : Stream
        {
            /// <summary>The stream the file system opened.</summary>
            public Stream Inner => inner;

            public override bool CanRead => true;

            public override bool CanSeek => false;

            public override bool CanWrite => false;

            public override long Length => inner.Length;

            public override long Position { get => inner.Position; set => throw new NotSupportedException(); }

            public override int Read(byte[] buffer, int offset, int count) => throw new InvalidDataException($"The data in '{path}' is damaged at its first block.");

            public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
                => ValueTask.FromException<int>(new InvalidDataException($"The data in '{path}' is damaged at its first block."));

            public override void Flush()
            {
            }

            public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

            public override void SetLength(long value) => throw new NotSupportedException();

            public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

            protected override void Dispose(bool disposing)
            {
                if (disposing)
                {
                    inner.Dispose();
                }

                base.Dispose(disposing);
            }
        }
    }

    /// <summary>A file system where the file named <paramref name="gone"/> is no longer there, and those named <paramref name="unread"/> cannot be read.</summary>
    private sealed class UnreadFiles(IFileSystem inner, string gone, params string[] unread) : PassThroughFileSystem(inner)
    {
        public override FileStanding? StandingOf(string path) => Path.GetFileName(path) == gone ? null : base.StandingOf(path);

        public override Stream OpenRead(string path)
            => unread.Contains(Path.GetFileName(path)) ? throw new IOException("it is held by another process.") : base.OpenRead(path);
    }

    /// <summary>
    /// A file system whose open files stand elsewhere than their paths led, as a link put on their way after the check
    /// would make them: a file named in <paramref name="opened"/> stands at the place it maps it to, and a directory a write
    /// holds stands at <paramref name="begun"/>, as one moved there since would.
    /// </summary>
    private sealed class OpenedElsewhere(IFileSystem inner, IReadOnlyDictionary<string, string> opened, string begun) : PassThroughFileSystem(inner)
    {
        public override HeldDirectory Hold(string anchor, string directory, bool make, string? asked = null) => base.Hold(begun, begun, make, asked);

        public override string FinalPathOf(Stream stream)
        {
            var real = base.FinalPathOf(stream);
            var name = Path.GetFileName(real);

            return opened.TryGetValue(name, out var elsewhere) ? elsewhere
                : name.Contains(".tmp-", StringComparison.Ordinal) ? Path.Combine(begun, name)
                : real;
        }
    }

    /// <summary>
    /// A file system whose reads of files under a directory are held until <paramref name="gathered"/> of them are under
    /// way at once - the gate opens as the last of them opens its file, and stays open - which counts the most under way
    /// at once. Held by the gate and not by a time, the reads that run together are all under way together however fast
    /// or slow each call is to reach its read; a runtime that never has as many under way finds the gate shut, and the
    /// first read to have waited <see cref="GivenUp"/> opens it for every read - the most counted then says how many it
    /// ran at once.
    /// </summary>
    private sealed class GatedReads(IFileSystem inner, string under, int gathered) : PassThroughFileSystem(inner)
    {
        /// <summary>How long a read waits on a gate that has not opened before it goes on without it.</summary>
        private static readonly TimeSpan GivenUp = TimeSpan.FromSeconds(30);

        private readonly TaskCompletionSource _gathered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _open;
        private int _most;

        /// <summary>The most reads under way at once.</summary>
        public int Most => Volatile.Read(ref _most);

        public override Stream OpenRead(string path)
        {
            if (!path.StartsWith(under, StringComparison.Ordinal))
            {
                return base.OpenRead(path);
            }

            var open = Interlocked.Increment(ref _open);

            for (var most = Volatile.Read(ref _most); open > most; most = Volatile.Read(ref _most))
            {
                Interlocked.CompareExchange(ref _most, open, most);
            }

            var stream = new Gated(base.OpenRead(path), _gathered, () => Interlocked.Decrement(ref _open));

            if (open >= gathered)
            {
                _ = _gathered.TrySetResult();
            }

            return stream;
        }

        /// <summary>Where the file a gated stream wraps stands, as the file system names the stream it opened.</summary>
        public override string FinalPathOf(Stream opened) => base.FinalPathOf(opened is Gated gated ? gated.Inner : opened);

        /// <summary>A stream each read of which waits on the gate first, and says when it is closed.</summary>
        private sealed class Gated(Stream inner, TaskCompletionSource gate, Action closed) : Stream
        {
            /// <summary>The stream the file system opened, which this one holds at the gate.</summary>
            public Stream Inner => inner;

            public override bool CanRead => true;

            public override bool CanSeek => false;

            public override bool CanWrite => false;

            public override long Length => inner.Length;

            public override long Position { get => inner.Position; set => throw new NotSupportedException(); }

            public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
            {
                _ = await Task.WhenAny(gate.Task, Task.Delay(GivenUp, cancellationToken));
                cancellationToken.ThrowIfCancellationRequested();
                _ = gate.TrySetResult();
                return await inner.ReadAsync(buffer, cancellationToken);
            }

            public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, count);

            public override void Flush()
            {
            }

            public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

            public override void SetLength(long value) => throw new NotSupportedException();

            public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

            protected override void Dispose(bool disposing)
            {
                if (disposing)
                {
                    inner.Dispose();
                    closed();
                }

                base.Dispose(disposing);
            }
        }
    }
}
