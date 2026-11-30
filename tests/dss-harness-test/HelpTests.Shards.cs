using DssHarness.Core.Execution;
using DssHarness.Core.Processes;
using DssHarness.Core.Testing.Shards;

namespace DssHarness.Tests;

public sealed partial class HelpTests
{
    /// <summary>
    /// The shards topic, asked for by either of its names, says how a leg's tests are split, dealt, held to what they were
    /// dealt and recorded, and how many run at once on a machine and in a run - every runner's name, bound and file as the
    /// code has it.
    /// </summary>
    [Theory]
    [InlineData("shards")]
    [InlineData("shard")]
    public void ShardsTopic_SaysHowTestsAreSplit_WhatTheyComeTo_AndHowManyRunAtOnce(string topic)
    {
        var text = Prose.Words(HelpText.Of(topic).StandardOutput);

        foreach (var said in (string[])
        [
            "--shards <n>, and shards on a workflow's test step ('help workflows'), split the tests of each leg into n shards, an integer from 1 to 64.",
            "over the leg's one build, its one tree and one instance of each of its set-ups. Absent, or 1, a leg's tests run in one process.",
            "--isolated-shards, and isolatedShards on a step, are reserved beside them alone, and refused: each shard's own set-ups are not supported yet.",
            "The runners are " + string.Join(' ', TestShardStrategies.All.Select(strategy => strategy.Runner)) + " xUnit v3's own executable is known by",
            "Any other runner is refused, 10, before anything is built",
            "Each shard's runner is given every unit the shard was dealt, however many they are",
            "VSTest reads none, and neither does a ctest before 3.29",
            "What every shard is given is made ready before any starts, so what its runner cannot be given is refused before any test runs.",
            $"kept for each leg in {TestCosts.FileName} beside the tree's runs; one never timed weighs by how many tests it holds.",
            "A leg whose units fill fewer shards than were asked for runs one shard for each, and its line says so.",
            "With --shard the units are dealt by their counts alone, whatever was timed",
            "A number above --shards is refused, 10, before the build;",
            "so a shard they do not reach fails its leg after it, before any test runs",
            "a RUN_SERIAL test runs once every other shard's tests have ended, one process at a time.",
            "is red, and every unit it did not report whole is named.",
            "need not match successPattern where another of the leg's does, or where --shard runs one shard alone.",
            "one count, its shards' together, and one digest, each failure in it naming its shard.",
            "from before the listing until the last shard ends, and its set-ups come up once.",
            "the log of every red shard is brought back from a host that ran its leg.",
            "each shard is a unit of the process class of its dispatch queue",
            "There are as many as processes says (the machine's logical processors where nothing says).",
            "A shard holds its slot only while its processes work, and gives it back however they end;",
            "Its leg holds its one heavy slot for all its work.",
            "Where no admission is declared, every shard starts at once.",
            "nothing that holds a process slot waits for a slot of either class that another command may hold.",
            $"is told of the slot its shard holds, in {LegAdmission.ProcessSlotVariable}: its own shards run under that slot, one at a time, and ask for none;",
            "it waits for one, takes as many of the others it has shards for as are free, and as many shards run at once as it holds.",
            "A workflow's test step takes one of its run's maxParallelProcesses for each shard, of those free as it starts, and always at least one.",
            "The cores a leg's tests are given are divided between the shards that may run at once, and each is given at least one.",
        ])
        {
            Assert.Contains(said, text, StringComparison.Ordinal);
        }

        Assert.Contains($"results/test/{LegShard.NameOf(1, 4)}/ its reports", text, StringComparison.Ordinal);
        Assert.Contains($"test.{ShardedTests.Listing}.log the listing;", text, StringComparison.Ordinal);
    }

    /// <summary>
    /// The README, the architecture document and the workflows topic say what shards do where each speaks of it, as the
    /// code has it: what a workflow's step takes of its run, what a red leg's entry holds, who asks the queue, and why
    /// nothing waits for ever.
    /// </summary>
    [Fact]
    public void TheReadmeTheArchitectureAndTheWorkflowsTopic_SayWhatShardsDo()
    {
        var readme = Prose.Document("README.md");
        var architecture = Prose.Document("docs", "architecture.md");
        var workflows = Prose.Words(HelpText.Of("workflows").StandardOutput);

        foreach (var (text, said) in ((string, string)[])
        [
            (readme, "[--shards n [--shard i]]"),
            (readme, "`--shards` runs each leg's tests in that many processes at once, 1 to 64, and `--shard` that one of them alone"),
            (readme, "Heavy legs and shards are each granted their class's slots by deficit round-robin over their tenants"),
            (readme, "The agent class is shown with its capacity, and asked by no unit yet."),
            (readme, "A shard whose reports lack a test it was dealt is red, its units named, whatever it exited."),
            (readme, "each shard also takes one of its `processes` slots - as many as its logical processors, where nothing says"),
            (readme, "so one slot of each is enough for every command to end. Run `dssharness help shards` for the rules."),
            (readme, "`maxParallelProcesses` - of which a `test` step with `shards` takes one for each, of those free as it starts and at least one"),
            (readme, "for a leg whose tests ran in shards each of them that did not pass, as `shards`"),
            (readme, "each red leg's failing log, and each of its red shards', in the step's directory"),
            (workflows, "maxParallelProcesses - of which a test step with shards takes one for each, of those free as it starts and at least one, and any other step of them one -"),
            (workflows, "A red leg whose tests ran in shards ('help shards') also carries, in shards, each of them that did not pass: which it is (s2of4), its verdict, why, the units it was dealt and did not report, and its own log."),
            (workflows, "the log of each red leg's phase that did not pass, and of each of its shards that did not, whole"),
            (architecture, "Heavy legs and shards ask it, each class a line of its own in one implementation (`ClassLine`)"),
            (architecture, "a build from before shards asked for slots never reads them"),
            (architecture, $"started on Windows through `contain-exec {ContainExec.Utf8Option}`"),
            (architecture, "a running step by the processes it took, `FlowInstance.Processes`"),
            (architecture, "each red leg's failing phase logs - its own, then each other red shard's (`LedgerLine.FailingLogs`)"),
            (architecture, "The leg's guards open before the listing and close after the last shard"),
            (architecture, "Every shard's processes are made ready before any starts or asks for a slot"),
            (architecture, "so each ctest is given `--no-tests=ignore` last"),
            (architecture, "and nothing that holds a later one asks for an earlier one, or for another of its own:"),
            (architecture, "runs its shards one at a time, under that slot and asking for none, and waits for no other command's heavy slot"),
            (architecture, "One process is asked for no match: a shard's whose own reports name its tests and say that none of them ran"),
        ])
        {
            Assert.Contains(said, text, StringComparison.Ordinal);
        }

        // Each strategy by its class, and where what its runner printed is kept.
        Assert.All(TestShardStrategies.All, strategy => Assert.Contains($"(`{strategy.GetType().Name}`)", architecture, StringComparison.Ordinal));
        Assert.Contains("`tests/dss-harness-test/fixtures/shards/<runner>/`", architecture, StringComparison.Ordinal);
    }

    /// <summary>Each option that splits a run's tests, and each key of a step that does, names the topic that says the rest.</summary>
    [Fact]
    public async Task WhatSplitsTests_NamesTheShardsTopic()
    {
        var command = await CliRunner.RunAsync(["test", "--help"], TestContext.Current.CancellationToken);

        Assert.Contains("See 'dssharness help shards'.", Prose.Words(command.StandardOutput), StringComparison.Ordinal);
        Assert.Contains("see 'dssharness help shards'", Prose.Words(HelpText.Of("workflows").StandardOutput), StringComparison.Ordinal);
        Assert.Contains("(see 'dssharness help shards')", Prose.Words(HelpText.Of("admission").StandardOutput), StringComparison.Ordinal);
    }
}
