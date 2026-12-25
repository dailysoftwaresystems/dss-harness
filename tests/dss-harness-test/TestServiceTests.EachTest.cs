using System.Text.Json.Nodes;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Orchestration;

namespace DssHarness.Tests;

/// <summary>What a leg's run tells of each name its listing gives, from the run to its ledger and from there to the check that reads it.</summary>
public sealed partial class TestServiceTests
{
    /// <summary>
    /// A pytest leg run whole for a work item shows a cell by the node id its listing gives, which its report writes nowhere: the
    /// leg is listed before it runs, its line written to the step's ledger by the ledger's own writer, and the class-closure
    /// check reads it from there. A newer red run takes the pass back; one under a filter as written says nothing of the unit it
    /// passed in part, and is no run of the whole leg. Red where what a run told of its listing's names is left out of the ledger.
    /// </summary>
    [Fact]
    public async Task APytestLegsRun_ShowsACellByTheNameItsListingGives_ThroughItsOwnLedger()
    {
        using var home = new TempDirectory();
        const string leg = Leg;
        const string unit = "tests/test_cart.py::test_adds";
        var token = TestContext.Current.CancellationToken;
        var kit = await OrchestrationKit.PrepareAsync(home);
        kit.Harness.WriteConfig(kit.Main, new HarnessConfig { Worktrees = OrchestrationKit.Settings, BuildConfigs = { ["debug"] = new BuildConfiguration() }, Legs = { [leg] = new LegConfig { Os = "windows", Processor = "x86_64", Config = "debug" } } });
        await kit.Harness.CommitAllAsync(kit.Main, "a leg", token);
        await CheckStepRunnerTests.HomedAgentAsync(kit);
        var tree = kit.Worktree("builder");
        var entry = CheckStepRunnerTests.Entry("c-rate", home: "src/Home.cs", sites: [("src/Home.cs", "Home", "home")], searches: [], neighbours: [], tests: [], axes: ["formats"], claim: "The rate holds over all formats");
        entry["neighbours"] = new JsonArray(new JsonObject { ["cell"] = "json", ["leg"] = leg, ["tests"] = new JsonArray(unit), ["direction"] = "the same", ["form"] = "the same source" });
        var run = CheckStepRunnerTests.ClosureRun(kit, CheckStepRunnerTests.Class("c-rate", home: "src/Home.cs", symbol: "Home"), entry);
        var judging = CheckStepRunnerTests.Closure(kit, CheckStepRunnerTests.Weighing("src/Home.cs"));

        var filtered = await StepAsync("verify-1", minute: 0, red: false, filter: "adds");

        Assert.True(filtered.Filtered);
        Assert.DoesNotContain(filtered.Listed!, listed => listed.Name == unit);
        Assert.Equal(
            "class 'c-rate': the neighbour 'json' is not shown: nothing ran 'tests/test_cart.py::test_adds', by that whole name, on the leg 'win-msvc-release' in the tree as it is - the run's own test step, the newest there, ran the tests its filter chose: where those show it, name them under tests; else run them once",
            await ProblemAsync());

        var whole = await StepAsync("verify-2", minute: 1, red: false, filter: null);

        Assert.Equal((false, AgainPassed), (whole.Filtered, whole.Listed!.Single(listed => listed.Name == unit).Came));
        Assert.Null(await ProblemAsync());

        await StepAsync("verify-3", minute: 2, red: true, filter: null);
        Assert.Equal("class 'c-rate': the neighbour 'json' is not shown: the run's own test step, the newest to run 'tests/test_cart.py::test_adds' on the leg 'win-msvc-release', answered 'failed'", await ProblemAsync());

        async Task<string?> ProblemAsync()
            => (await judging.RunAsync(run, token)).Output!["problems"]!.AsArray().Select(problem => problem!.GetValue<string>()).SingleOrDefault(problem => problem.Contains("the neighbour", StringComparison.Ordinal));

        async Task<DssHarness.Core.Testing.LegReported> StepAsync(string name, int minute, bool red, string? filter)
        {
            using var temp = new TempDirectory();
            var factory = new HarnessFactory();
            temp.WriteFile(Fixture, "fixture");
            temp.WriteFile("tests/test_cart.py", "def test_adds():\n    pass\n");
            Assert.True((await factory.GitClient.RunAsync(temp.Path, ["init", "--quiet"], cancellationToken: token)).Succeeded);

            ScriptedRunner? runner = null;
            runner = new ScriptedRunner(
                () => Lists() ? Task.CompletedTask : File.WriteAllTextAsync(
                    Path.Combine(ResultsDirectory(temp), "junit.xml"),
                    $"""<testsuite name="pytest"><testcase classname="tests.test_cart" name="test_adds">{(red ? "<failure message=\"broke\"/>" : string.Empty)}</testcase><testcase classname="tests.test_cart" name="test_holds"/></testsuite>""",
                    token),
                0,
                ["tests/test_cart.py::test_adds", "tests/test_cart.py::test_holds", "", .. Shards.RootedIn(red ? Shards.PytestRan : Shards.PytestPassed, temp.Path).Split('\n')])
            {
                Exits = () => red && !Lists() ? 1 : 0,
            };

            bool Lists() => runner!.Started!.Arguments.Contains("--collect-only");

            var request = Request(temp, new TestInvocation { Runner = "pytest", Args = ["tests"], SuccessPattern = "passed" }, filterArg: "-k", results: ["{resultsDir}/junit.xml"]) with { Leg = leg, EachTest = true, Filters = filter is null ? [] : [filter] };
            var ran = (await Service(factory, runner).RunAsync(Config(), request, token)).Entry;

            Assert.Equal(red ? LegVerdict.Failed : LegVerdict.Passed, ran.Verdict);

            var step = kit.Layout.AgentStepDirectory("builder", name);
            var stood = (await LegTreeStand.OfAsync(kit.Harness.GitClient, tree, token))!;
            var ledger = Path.Combine(step, OrchestratorLayout.StepLedgerFileName);
            await LegTreeStand.KeepAsync(kit.Harness.FileSystem, kit.Harness.GitClient, tree, step, stood, stood, token);
            await File.WriteAllTextAsync(ledger, LedgerReport.From([ran], durationWarningFactor: 0).ToJson(cancelled: false, unfinished: []), token);
            File.SetLastWriteTimeUtc(ledger, new DateTime(2026, 12, 22, 7, minute, 0, DateTimeKind.Utc));

            return LedgerDocument.Read(await File.ReadAllTextAsync(ledger, token))!.Legs!.Single().Reported!;
        }
    }

    private const string AgainPassed = DssHarness.Core.Testing.Affected.AgainOutcomes.Passed;
}
