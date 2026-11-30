using System.Text;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.Hosts;
using DssHarness.Core.Results;
using DssHarness.Core.Testing.Shards;

namespace DssHarness.Core.Help;

public static partial class HelpTopics
{
    private static string RenderShards()
    {
        var builder = new StringBuilder();

        builder.AppendLine("Shards: a leg's tests in several processes at once");
        builder.AppendLine();
        builder.AppendLine($"  {ToolPackage.Command} test {ShardSplit.ShardsOption} 4             every shard, here");
        builder.AppendLine($"  {ToolPackage.Command} test {ShardSplit.ShardsOption} 4 {ShardSplit.ShardOption} 2   the second of the four alone");
        builder.AppendLine();
        builder.AppendLine($"{ShardSplit.ShardsOption} <n>, and {ShardSplit.ShardsKey} on a workflow's test step ('help workflows'), split the");
        builder.AppendLine($"tests of each leg into n shards, {ShardSplit.CountAllowed}. Each shard is a process");
        builder.AppendLine("of the leg's test runner, beside the others, over the leg's one build, its one tree");
        builder.AppendLine("and one instance of each of its set-ups. Absent, or 1, a leg's tests run in one");
        builder.AppendLine($"process. {ShardSplit.IsolatedOption}, and {ShardSplit.IsolatedKey} on a step, are reserved beside them");
        builder.AppendLine("alone, and refused: each shard's own set-ups are not supported yet.");
        builder.AppendLine();
        builder.AppendLine("What is split");
        builder.AppendLine();
        builder.AppendLine("The runner is asked which tests of the leg's build its command chooses, with every");
        builder.AppendLine("filter, exclusion and label the run was given, and none of them is run. What is dealt");
        builder.AppendLine("is a unit: one test for ctest, one test class for each of the others. The runners are");
        builder.AppendLine();

        foreach (var strategy in TestShardStrategies.All)
        {
            builder.AppendLine($"  {strategy.Runner}");
        }

        builder.AppendLine();
        builder.AppendLine("xUnit v3's own executable is known by an option only it takes, as its invocation's");
        builder.AppendLine($"filterArg or among its args. Any other runner is refused, {HarnessExit.UsageError}, before anything is");
        builder.AppendLine("built, and so is a command that could not be split as it stands, naming what to");
        builder.AppendLine("change: a dotnet test that builds, one given the option each shard is given its tests");
        builder.AppendLine("by, a ctest that reruns what failed last, a report each shard would write over the");
        builder.AppendLine("others'. A listing that fails, or names no test, fails its leg before any test runs.");
        builder.AppendLine();
        builder.AppendLine("Each shard's runner is given every unit the shard was dealt, however many they are:");
        builder.AppendLine("in a file, where it reads one, and else over as many processes as hold them, one after");
        builder.AppendLine("another. VSTest reads none, and neither does a ctest before 3.29, which is refused");
        builder.AppendLine("where --union, or its test preset, could have it choose more than it is given. What");
        builder.AppendLine("every shard is given is made ready before any starts, so what its runner cannot be");
        builder.AppendLine("given is refused before any test runs.");
        builder.AppendLine();
        builder.AppendLine("How they are dealt");
        builder.AppendLine();
        builder.AppendLine("Every unit is in one shard, and in one only: the heaviest first, each to the shard");
        builder.AppendLine("lightest so far. A unit weighs the seconds it took when a shard last reported it,");
        builder.AppendLine($"kept for each leg in {TestCosts.FileName} beside the tree's runs; one never timed weighs by");
        builder.AppendLine("how many tests it holds. A leg whose units fill fewer shards than were asked for runs");
        builder.AppendLine("one shard for each, and its line says so.");
        builder.AppendLine();
        builder.AppendLine($"With {ShardSplit.ShardOption} the units are dealt by their counts alone, whatever was timed: so each job");
        builder.AppendLine("of a CI matrix, each with its own number, deals the same tests alike. A number above");
        builder.AppendLine($"{ShardSplit.ShardsOption} is refused, {HarnessExit.UsageError}, before the build; how many units there are is known only once");
        builder.AppendLine("the build is there, so a shard they do not reach fails its leg after it, before any");
        builder.AppendLine("test runs, saying how many shards they can be dealt to.");
        builder.AppendLine();
        builder.AppendLine("What ctest keeps only within one process is kept: tests that share a fixture, a");
        builder.AppendLine("resource lock or the resources of RESOURCE_GROUPS, and a test and what it depends on,");
        builder.AppendLine("are in one shard, and a RUN_SERIAL test runs once every other shard's tests have");
        builder.AppendLine("ended, one process at a time.");
        builder.AppendLine();
        builder.AppendLine("What they come to");
        builder.AppendLine();
        builder.AppendLine("A shard passes where each of its processes passes as the leg's whole run would, and");
        builder.AppendLine("its reports name every test it was dealt: one that crashed, ended early or ran fewer");
        builder.AppendLine("is red, and every unit it did not report whole is named. A process whose reports say");
        builder.AppendLine("none of its tests ran, each skipped or disabled, need not match successPattern where");
        builder.AppendLine($"another of the leg's does, or where {ShardSplit.ShardOption} runs one shard alone.");
        builder.AppendLine();
        builder.AppendLine("The leg has one verdict, its worst shard's - and of those, one a bound stopped ahead");
        builder.AppendLine("of one that failed - one count, its shards' together, and one digest, each failure in");
        builder.AppendLine("it naming its shard. Its tree and its build directory are watched as for one process,");
        builder.AppendLine("from before the listing until the last shard ends, and its set-ups come up once.");
        builder.AppendLine();
        builder.AppendLine("Below the ledger's table, and in --json under shards, each leg says how many shards");
        builder.AppendLine("it ran of how many units, and each shard its units, its tests, its time, its verdict");
        builder.AppendLine("and what it did not report. A workflow's step keeps each one's time in its measure,");
        builder.AppendLine("and each red one in its red entry. Beside the leg's records,");
        builder.AppendLine();
        builder.AppendLine("  test.list.log            the listing; test.list.2.log, and on, what else was asked");
        builder.AppendLine("  test.s1of4.log           shard 1 of 4; test.s1of4.2.log, and on, its next processes");
        builder.AppendLine("  results/test/s1of4/      its reports, the {resultsDir} of its own command");
        builder.AppendLine("  results/test/s1of4.given the units it was given, where its runner reads a file");
        builder.AppendLine();
        builder.AppendLine("and the log of every red shard is brought back from a host that ran its leg.");
        builder.AppendLine();
        builder.AppendLine("How many run at once");
        builder.AppendLine();
        builder.AppendLine("Where the machine declares admission ('help admission'), each shard is a unit of the");
        builder.AppendLine("process class of its dispatch queue: it starts once it holds one of the machine's");
        builder.AppendLine("process slots, which are shared by every command this user runs there, whatever its");
        builder.AppendLine("repository and its tree, and are given in the queue's one fair order. There are as");
        builder.AppendLine($"many as processes says ({AdmissionSettings.MachinesProcessors} where nothing says). A");
        builder.AppendLine("shard holds its slot only while its processes work, and gives it back however they");
        builder.AppendLine("end; the slot of one that was killed is taken back by the next that looks. Its leg");
        builder.AppendLine($"holds its one heavy slot for all its work. '{ToolPackage.Command} queue' shows who holds each slot");
        builder.AppendLine("and who waits. Where no admission is declared, every shard starts at once.");
        builder.AppendLine();
        builder.AppendLine("They never wait on each other for ever, even where the machine takes one heavy leg and");
        builder.AppendLine("one process: a leg takes its heavy slot before its shards ask for theirs, and nothing");
        builder.AppendLine("that holds a process slot waits for a slot of either class that another command may");
        builder.AppendLine($"hold. A {ToolPackage.Command} command that a test starts is told of the slot its shard holds, in");
        builder.AppendLine($"{LegAdmission.ProcessSlotVariable}: its own shards run under that slot, one at a time, and ask for");
        builder.AppendLine("none; and a heavy leg of it that would wait for another command's slot is not-admitted");
        builder.AppendLine("at once. A program a test leaves running keeps the variable, so a command that program");
        builder.AppendLine("starts later is held to the same.");
        builder.AppendLine();
        builder.AppendLine("A leg in a WSL distribution works on this machine, and the command that sends it there");
        builder.AppendLine("holds its process slots for as long as it is there, its build among that: it waits for");
        builder.AppendLine("one, takes as many of the others it has shards for as are free, and as many shards run");
        builder.AppendLine("at once as it holds. An ssh host gives the shards of the legs sent to it its own slots.");
        builder.AppendLine();
        builder.AppendLine("A workflow's test step takes one of its run's maxParallelProcesses for each shard, of");
        builder.AppendLine("those free as it starts, and always at least one. Its legs together run no more shards");
        builder.AppendLine("at once than it took, though each leg may always run one: where the run has one, as it");
        builder.AppendLine("has unless it says more, each leg runs its shards one after another.");
        builder.AppendLine();
        builder.AppendLine("The cores a leg's tests are given are divided between the shards that may run at once,");
        builder.AppendLine("and each is given at least one.");

        return builder.ToString();
    }
}
