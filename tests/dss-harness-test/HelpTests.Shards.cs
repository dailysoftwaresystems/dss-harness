using DssHarness.Core.Configuration;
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
            "What is dealt is a unit: one test for ctest, GoogleTest and Catch2; one test class for .NET's runners and PHPUnit; and one source file "
                + "for each of the others, for each project of Playwright's that has it.",
            "The runners are " + string.Join(' ', TestShardStrategies.All.Select(strategy => strategy.Runner)) + " xUnit v3's own executable is known by",
            "So are a GoogleTest program, by any option that begins with --gtest_, and a Catch2 one, by a reporter given its own file, as "
                + "xml::out=r.xml, or by an option such as --rng-seed or --allow-running-no-tests:",
            "dotnet is known by its test command. For the rest, see 'How a runner is started'.",
            "Any other runner is refused, 10, before anything is built. So are one that may be either of two, and a command that could not be split "
                + "as it stands, naming what to change:",
            "What only a listing of the leg's build can tell fails that leg alone, 20, before any of its tests runs:",
            "So does a listing that says none of the tests it names would run, as ctest says of those that are DISABLED, GoogleTest of those "
                + "named DISABLED_ where nothing may ask for them, Playwright of those marked to be skipped, and xUnit v3's own runner of those "
                + "its code skips and, from 4.0, of explicit ones it is not asked for.",
            "No other runner's listing says it, and nothing says it of a test that is skipped only as it runs: there, every "
                + "job of a --shard matrix may pass with no test of theirs run, where the whole run would not.",
            "Each shard's runner is given every unit the shard was dealt, however many they are",
            "VSTest reads none, and neither does a ctest before 3.29",
            "Nor do jest, vitest, Dart's runner, Flutter's and PHPUnit, nor a GoogleTest program built with Abseil's flags, which is found by asking it.",
            "What every shard is given is made ready before any starts, so what its runner cannot be given is refused before any test runs.",
            "A test application that runs its own tests is given their classes, or else their methods, where it takes either as xUnit v3 does "
                + "and the leg's command gives it no filter that goes with neither; else it is given their ids.",
            "has other ids in each, so where ids are what is given it is refused, by name.",
            "jest, vitest, Playwright, PHPUnit, Dart's runner and Flutter's are known where what a shard is given is sure to reach them.",
            "dart test, dart run test or flutter test, or any of them after fvm",
            "where there is a file called test it would run that, and is not known.",
            "Nor is fvm, which hands what it is given to cmd.exe there.",
            "A script counts where it is one command of plain words",
            "so one with a pre or a post script around it is refused; a Composer script is started as it is.",
            "pnpm and yarn given a -- are not known, for what they do with it depends on their version.",
            "so PHPUnit and Composer are refused as one, for each shard's filter is such: start PHP.",
            "GoogleTest's filter holds no name that has a ':', '*', '?' or '-' in it.",
            "Catch2's holds none that is empty, of several lines, begins or ends with '*', or begins with exclude:.",
            "so those tests are in one shard, and each shard's tests stand in place of the specs that chose them.",
            "jest, vitest, Dart's runner and Flutter's are given their shard's files in place of the ones their command names.",
            "vitest is 3.0 or later: nothing would show that the shards of an older one ran every file between them.",
            "Playwright is 1.56 or later, which reads the tests it runs from a file.",
            "A test left marked only keeps the rest of its shard from running, and that shard is red.",
            $"They end with {new DartShards().NoTests} where they find no test",
            "that passes where another shard here ran a test, and fails where --shard runs it alone.",
            "Every run of one of them writes a file that the others' compilers start from, so the shards of one leg run one at a time,",
            "and why, where they ran one at a time (oneAtATime) -",
            "PHPUnit 10 is refused where its command chooses tests by anything its listing passes over, as a filter or a group.",
            "so the shard is red, naming the test it wanted: run those without shards.",
            "What else a command writes, as coverage, each shard writes where its args say.",
            "anywhere else, one shard's takes the place of another's. A least coverage is asked of each shard alone.",
            $"kept for each leg in {TestCosts.FileName} beside the tree's runs; one never timed weighs by how many tests it names, a theory one however many rows it has.",
            "Only Playwright says the tests of a file, so the others' files that were never timed weigh alike.",
            "A leg whose units fill fewer shards than were asked for runs one shard for each, and its line says so.",
            "With --shard the units are dealt by those names alone, whatever was timed",
            "Its line, and listing in --json, say a fingerprint of the units and tests it dealt: the jobs of one matrix ran every test between them "
                + "only where they all say the same.",
            "A number above --shards is refused, 10, before the build;",
            "so a shard they do not reach fails its leg after it, before any test runs",
            "a RUN_SERIAL test runs once every other shard's tests have ended, one process at a time.",
            "Nothing of the kind is kept for .NET, whose listings do not say which tests may not run beside each other.",
            "are kept apart within one process only: in different shards they can overlap.",
            "So do those of GoogleTest, Catch2 and PHPUnit, which run one at a time in one process,",
            "its reports name every test it was dealt and no other.",
            "is red, and every unit it did not report whole is named - a file where no report says it was loaded, or names a test of it, but "
                + "Playwright's; and so is one that reported a test it was not dealt, each named with the shard it was dealt to, or as never listed.",
            "need not match successPattern where another of the leg's does, or where --shard runs one shard alone.",
            "A shard its machine did not take never hides one that is red: the leg is red, and says both.",
            "one phase, as long as at least one of their processes ran; and one digest, each failure in it naming its shard.",
            "from before the listing until the last shard ends, and its set-ups come up once.",
            "the units a shard did not report (unreported) and the tests it was not dealt (undealt).",
            "the log of every red shard is brought back from a host that ran its leg.",
            "Each shard is a unit of the process class of its machine's dispatch queue ('help admission'), whether or not the machine declares admission:",
            $"There are as many as processes says ({AdmissionSettings.MachinesProcessors} where nothing says).",
            "A shard holds its slot only while its processes work, and gives it back however they end;",
            "Where the machine declares admission, its leg holds one heavy slot for all its work.",
            "a shard that would run beside another of its leg's starts only while the memory in use is below maxMemoryPercent, read as it asks and "
                + "again as it is about to start.",
            "It waits for that holding neither a slot nor its turn within the run, and gives both back where the memory rose as it waited for them.",
            "Where none of its leg's runs, a shard starts whatever the memory, so a leg always gets on.",
            "nothing that holds a process slot waits for what another command may hold - a slot of either class, memory or room.",
            $"is told of the slot its shard holds, in {LegAdmission.ProcessSlotVariable}: its own shards run under that slot, one at a time, and ask for none.",
            "A heavy leg of it waits for its own command's legs to give it a slot, and only while no other command's leg is ahead of it in line; "
                + "the memory and the room are decided as they are first read. What that does not let start is not-admitted at once.",
            "A leg in a WSL distribution works on this machine, whose slots nothing there can ask for. It builds and lists its tests holding none. "
                + "Once its shards are ready it asks the command that sent it there how many may run at once, and starts none before it is told.",
            "That command waits for one slot, and takes each other that is free, up to one for each shard, while the memory is below the limit. "
                + "It holds them until the last process of the leg's shards has ended, which it is told.",
            "it holds them until what runs the leg there has ended, and says that it waits for that. An ssh host gives the shards of the legs "
                + "sent to it its own slots.",
            "A workflow's test step takes one of its run's maxParallelProcesses for each shard, of those free as it starts, and always at least one. "
                + "Its legs together run no more shards at once than it took, wherever they run: where the run has one, as it has unless it says more, "
                + "they run one shard at a time between them all.",
            "One in a WSL distribution or on an ssh host asks for its turns together, once its shards are ready, and holds them until the last has "
                + "ended: one that it waits for, and each other that is free, up to an equal share of them for each of the run's legs.",
            "validate-workflow names each step that asks for more shards than its maxParallelProcesses.",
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
    /// code has it: what a workflow's step takes of its run, what a red leg's entry holds, who asks the queue, what each
    /// runner's tests are listed and given by, and why nothing waits for ever.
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
            (readme, "each says a fingerprint of what it dealt, and they ran every test between them only where those are the same."),
            (readme, "Dart's and Flutter's shards run one at a time, and their leg's line says why."),
            (architecture, "So no two of one leg's shards run at once (`OneAtATime`)"),
            (architecture, "or, on Windows, one that `fvm` hands on (`RunnerStart.Reread`)."),
            (architecture, "(`OptionValues`, the one owner of how an option is given one)"),
            (readme, "is declared with the `=` that ends it, and refused without it."),
            (readme, "A shard whose reports lack a test it was dealt, or hold one it was not, is red, its units and tests named, whatever it exited."),
            (readme, "A runner started by `npx`, `npm`, `pnpm`, `yarn` or Composer, or by a script of the project's, or `dart run test` or fvm, is known where what a shard is given is sure to reach it."),
            (readme, "one verdict - a red shard's before that of one its machine did not take -"),
            (readme, "`processes` of them, or as many as its logical processors where nothing says, whether or not it declares `admission`"),
            (readme, "a leg in a WSL distribution takes its shards' together, from before the first starts until the last has ended, and none for its build."),
            (readme, "A run's `maxParallelProcesses` holds the shards of all its legs, wherever they run."),
            (readme, "starts only while the memory is below `maxMemoryPercent`, which it waits for holding nothing"),
            (readme, "No shard that holds a slot waits for another command's, nor does a command its tests start, so one slot of each is enough for every command to end."),
            (readme, "so those can overlap across shards. Run `dssharness help shards` for the rules."),
            (readme, "one names each `test` step that asks for more `shards` than the `maxParallelProcesses` it counts against"),
            (readme, "what it did not report (`unreported`), what it reported and was not dealt (`undealt`) and its own log"),
            (readme, "`maxParallelProcesses` - of which a `test` step with `shards` takes one for each, of those free as it starts and at least one"),
            (readme, "for a leg whose tests ran in shards each of them that did not pass, as `shards`"),
            (readme, "each red leg's failing log, and each of its red shards', in the step's directory"),
            (workflows, "maxParallelProcesses - of which a test step with shards takes one for each, of those free as it starts and at least one, and any other step that runs legs one -"),
            (workflows, "and each test step that asks for more shards than the maxParallelProcesses it counts against."),
            (workflows, "A red leg whose tests ran in shards ('help shards') also carries, in shards, each of them that did not pass: which it is (s2of4), its verdict, why, the units it was dealt and did not report (unreported), the tests it reported and was not dealt (undealt), and its own log."),
            (workflows, "the log of each red leg's phase that did not pass, and of each of its shards that did not, whole"),
            (architecture, "Heavy legs and shards ask it, each class a line of its own in one implementation (`ClassLine`)"),
            (architecture, "a build from before shards asked for slots never reads them"),
            (architecture, $"started on Windows through `contain-exec {ContainExec.Utf8Option}`"),
            (architecture, "a running step by the processes it took, `FlowInstance.Processes`"),
            (architecture, "each red leg's failing phase logs - its own, then each other red shard's (`LedgerLine.FailingLogs`)"),
            (architecture, "The leg's guards open before the listing and close after the last shard"),
            (architecture, "(`AdmissionSettings.BuiltInRule`): shards are always the queue's"),
            (architecture, "as the projects themselves say it (`VstestAssembly`, the one owner of asking MSBuild)"),
            (architecture, "is read as names and never counted."),
            (architecture, "An application that lists another number than `dotnet test` shows of it is refused"),
            (architecture, "by class, else by method, where each of them takes that as xUnit v3 does,"),
            (architecture, "Tests that two strategies would serve are refused, naming both."),
            (architecture, "ctest and the .NET runners were measured. Every other strategy is written from its runner's documentation and source, and says so:"),
            (architecture, "one that lists nothing read it, and is given each shard's names in such a file."),
            (architecture, "so a shard's tests are given in an `--input-file`, any of whose lines chooses,"),
            (architecture, "so the version is asked first, and an older one is refused."),
            (architecture, "A runner that cannot list its tests cannot be split: its own split would leave nothing to hold its shards to."),
            (architecture, "so a unit also has a line for each other file that defines a test of its file."),
            (architecture, "and a shard that reports them reports nothing it was not dealt (`TestListing.Needed`)."),
            (architecture, "by having the runner load it with a name no test can have;"),
            (architecture, "and is red where that says it skipped a test for want of one it was not given (`Otherwise`)."),
            (architecture, "each only where every argument added is sure to reach the runner, for one that did not would have each shard run everything."),
            (architecture, "and so is `true` or `false` after one that takes none,"),
            (architecture, "A run whose strategy knows its report by name says so (`ShardRun.Report`), and only that file is read:"),
            (architecture, "(`ITestShardStrategy.NoTests`, Dart's 79) passes too, where another process here showed that the leg's tests run: never under `--shard`,"),
            (architecture, "so each says a fingerprint of the units and the names it dealt (`ShardDealer.FingerprintOf`, `LegShards.Listing`)"),
            (architecture, "told before anything is dealt, so no job of a matrix passes where the whole run would not."),
            (architecture, "so it never hides a finding about it, while a guard's verdict outranks both."),
            (architecture, "its phase as long as at least one of their processes ran, each moment counted once,"),
            (architecture, "The memory is waited for before any of these but the leg's heavy slot, holding none of them (`ShardStarts`)"),
            (architecture, "that its own command's legs, which are certain to end, will give them (`ItsOwnGiveItASlot`)"),
            (architecture, "The memory and the room are decided as they are first read"),
            (architecture, "Every shard's processes are made ready before any starts or asks for a slot"),
            (architecture, "so each ctest is given `--no-tests=ignore` last"),
            (architecture, "and nothing that holds a later one asks for an earlier one, or for another of its own:"),
            (architecture, "runs its shards one at a time, under that slot and asking for none, and its heavy legs wait for one thing:"),
            (architecture, "as many turns are all that its legs' shards take (`ShardShares`, `ShardTurns`), so never more of them run than that"),
            (architecture, "Once every shard is ready it asks how many may run at once (`ShardsNote`, sent by `HostAsks`), and starts none before it is answered."),
            (architecture, "waits for one turn and then one slot, takes each other of both that is free up to the leg's equal share of the turns (`ShardShares.Each`)"),
            (architecture, "is read of the distribution's kernel, by its id and its stamp, as the ask gave them, and not of the tool there"),
            (architecture, "An ask has an id of its own, so one told again - its note or its answer was lost on the way - is taken once and answered as it was."),
            (architecture, "but one of them always waits for a slot alone, and nothing that holds a slot there waits for this run's turns."),
            (architecture, "form `host-agent: answer <nonce> <question> <base64>` - the request's nonce and the question's own"),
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
