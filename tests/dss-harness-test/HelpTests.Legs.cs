using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using DssHarness.Core.Anchors;
using DssHarness.Core.Ci;
using DssHarness.Core.Agents.Policy;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Help;
using DssHarness.Core.Hosts;
using DssHarness.Core.Legs;
using DssHarness.Core.Mutations;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Runners;
using DssHarness.Core.Runs;
using DssHarness.Core.Sync;
using DssHarness.Core.Waiting;

namespace DssHarness.Tests;

public sealed partial class HelpTests
{
    /// <summary>
    /// --use-staged says, for each command that takes it, which copies end their legs inputs-moved: one part made, one
    /// that is not there, and one this tool did not make - of each copy, a host's as a leg's own alike.
    /// </summary>
    [Theory]
    [InlineData("build", "Build")]
    [InlineData("test", "Test")]
    [InlineData("run", "Run against")]
    [InlineData("check-mutations", "Sweep")]
    public async Task UseStaged_SaysWhichCopiesEndTheirLegsInputsMoved(string command, string verb)
    {
        var result = await CliRunner.RunAsync([command, "--help"], TestContext.Current.CancellationToken);

        Assert.Contains(
            $"{verb} what is already staged on each copy, without syncing again. Legs on a copy a sync or a takeover began and did "
                + "not finish, that is not there, or that holds no copy this tool made are inputs-moved.",
            Prose.Words(result.StandardOutput),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// --keep-going is taken by each command that builds its legs, and by no other, and its help says what each build tool
    /// is given - the arguments its adapter's way names - and what is refused, with the exits from the code.
    /// </summary>
    [Theory]
    [InlineData("build", true)]
    [InlineData("test", true)]
    [InlineData("run", true)]
    [InlineData("check-mutations", false)]
    public async Task KeepGoing_IsTakenByEachCommandThatBuildsItsLegs_SayingWhatEachToolIsGiven(string command, bool takes)
    {
        var help = Prose.Words((await CliRunner.RunAsync([command, "--help"], TestContext.Current.CancellationToken)).StandardOutput);

        if (!takes)
        {
            Assert.DoesNotContain(DssHarness.Core.Build.KeepGoing.Option, help, StringComparison.Ordinal);
            return;
        }

        var told = DssHarness.Core.Build.BuildAdapters.All
            .SelectMany(adapter => adapter.KeepGoingWays)
            .Where(way => way.How == DssHarness.Core.Build.KeepGoingHow.WhenTold)
            .Select(way => string.Join(' ', way.Arguments))
            .ToList();

        Assert.Equal(new[] { "-k 0", "-k" }, told);
        Assert.Contains(
            $"{DssHarness.Core.Build.KeepGoing.Option} Have each leg's build go on past the units that fail to build, so its line names "
                + "every one and counts them: ninja is given -k 0 and make -k; MSBuild, dotnet and dart go on by themselves; a leg "
                + "whose toolchain names no generator, or a generator with no known way, NMake's and Xcode's among them, is refused "
                + $"before anything runs ({HarnessExit.Refused.ToString(CultureInfo.InvariantCulture)}), and so is a run that builds "
                + $"none of its legs ({HarnessExit.UsageError.ToString(CultureInfo.InvariantCulture)}). help legs lists each generator's way.",
            help,
            StringComparison.Ordinal);
    }

    /// <summary>
    /// The legs topic says what a failed build names of the units it failed to build, and how --keep-going has each build
    /// tool go on past them - every way an adapter answers, as the adapter says it - and the README and the architecture
    /// say the same, the architecture naming each owner by the type that is it.
    /// </summary>
    [Fact]
    public void LegsTopic_SaysWhatAFailedBuildNamesOfItsUnits_AndEachToolsWayToGoOn()
    {
        var help = HelpText.Of("legs").StandardOutput;
        var prose = Prose.Words(help);

        Assert.Contains(
            "A leg whose build its own tool failed names each unit it failed to build: by its source, as ninja's manifest names "
                + "the source a failed step compiles - a step that links or runs a command by its output - or by the target make "
                + "says failed, which is the object it was building. Its line says how many, they are listed beneath the table, "
                + "and --json carries them as failedUnits: each unit's source and step, the count, the tool, whether its tool went on "
                + "past failing units, how many failing lines could not be told its own, and how far it got. Only the build's own "
                + "steps are units: ninja's FAILED line directly after a status line of its own - one printing what a build line of "
                + "its manifest prints, at a count no lower than the build stands at and no more than one higher, two after a console "
                + "step's FAILED line, whose end has no status, and any higher while a console step runs, for ninja holds back every "
                + "other step's lines until it ends and then writes only some of their statuses - and its last such status for how "
                + "far it got, one more where a console step's FAILED line or start came after it, and not said where a console step "
                + "that did not fail was followed by statuses of its own, which it may have ended before or after; samurai's failed "
                + "jobs whose commands a build line runs, and its last status of its own - written as each step starts, none for one "
                + "it starts while a console step runs - for how far it got, never one more for a console step's end, and not said "
                + "where that status is a console step's start before the last step it planned; make's failing step of a target's "
                + "own makefile, and a failure of CMake's driving makefiles that no deeper failure of its target explains, read by its "
                + "structure in any language - the makefile and line parted from the target as each catalog writes the colon, "
                + "French's ' : ' and Simplified Chinese's full-width one among them - and whatever signal ended it. A build nested "
                + "in a step - an external project's - is that step's unit, never its own lines: a failing line ninja wrote is a "
                + "nested build's only within a failed step's output, before the nested build's own end, and a failure make wrote "
                + "only where a shallower step known to be the build's own failed after it - its makefile read and none of the "
                + "driving ones, or, where no failure names a makefile, as make before 4 writes them, its target no driving "
                + "makefile's goal. One that cannot be told the build's own or a "
                + "nested build's - after a status line not its own, as every one is where NINJA_STATUS spells the status otherwise "
                + "- is counted on the line as perhaps a unit of its own, never read as clean; and check-mutations judges an arm's "
                + "build by the same reading: its own failing steps and every one that cannot be told apart, a nested build's alone "
                + "left out. Where which units failed is not read - MSBuild's, dotnet's and dart's output is not, nor a log that could "
                + "not be read back, nor one in which no line of the build's own named a failed unit - the line says so and why, "
                + "never that none failed. ninja and make stop at their first failures, so the line of a build of theirs not kept "
                + "going says that every unit it never reached was not built and says nothing of the code, and - where ninja's own "
                + "[run/planned] status says it - how many of the steps it had to run it ran: 'ran 22 of the 1093 steps it had to run'.",
            prose,
            StringComparison.Ordinal);
        Assert.Contains(
            "--keep-going, on build, test and run - and keepGoing on a workflow's build, test and run steps - has each leg's "
                + "build go on past its failing units, so its line names every one.",
            prose,
            StringComparison.Ordinal);
        Assert.Contains(
            "A toolchain that names no generator - CMake would pick its build tool as it configures - and a generator no way is "
                + "known for, Xcode's among them, refuse --keep-going for each leg they build before anything runs "
                + $"({HarnessExit.Refused.ToString(CultureInfo.InvariantCulture)}), naming every one; and a run that builds none of "
                + $"its legs refuses it too ({HarnessExit.UsageError.ToString(CultureInfo.InvariantCulture)}). A leg that builds in a "
                + "copy of its tree builds by the copy's configuration, so where the copy's gives its tool no way, its build is "
                + $"refused before it starts ({HarnessExit.Refused.ToString(CultureInfo.InvariantCulture)}): no tool is run without its "
                + "way while the build was asked for it. Whether a tool went on is read from what its build ran with, and a ninja told "
                + "to go on ended its build only where its last word says so - 'cannot make progress due to previously encountered "
                + "errors', or an error of its own - a failed step, ninja's FAILED line or samurai's failed job, never being its last "
                + "word: killed after a step failed, it says nothing, and the build is stopped, never one whose unrun steps need one "
                + "that failed. check-mutations takes none: an arm's build is judged by whether, and where, it fails.",
            prose,
            StringComparison.Ordinal);

        var ways = DssHarness.Core.Build.BuildAdapters.All.SelectMany(adapter => adapter.KeepGoingWays).ToList();
        var lines = help.ReplaceLineEndings("\n").Split('\n');

        Assert.Equal(6, ways.Count);
        Assert.All(ways, way =>
        {
            var how = way.How switch
            {
                DssHarness.Core.Build.KeepGoingHow.WhenTold => $"given {string.Join(' ', way.Arguments)}",
                DssHarness.Core.Build.KeepGoingHow.ByItself => "given nothing",
                _ => $"refused ({HarnessExit.Refused.ToString(CultureInfo.InvariantCulture)})",
            };

            Assert.Contains($"  {way.Builds}", lines);
            Assert.Contains($"{way.Builds} {how}: {way.Said}.", prose, StringComparison.Ordinal);
        });

        var readme = Prose.Document("README.md");

        Assert.Contains("| `build [--legs a,b] [--time] [--keep-going]` |", readme, StringComparison.Ordinal);
        Assert.Contains("| `test [--legs a,b] [--affected [ref]] [--time] [--set-up] [--keep-going] [--shards n [--shard i]] [--prove-shards]` |", readme, StringComparison.Ordinal);
        Assert.Contains("| `run <runner> [--legs a,b] [--time] [--input name=value] [--set-up] [--keep-going]` |", readme, StringComparison.Ordinal);
        Assert.Contains(
            "`--keep-going`, on `build`, `test` and `run` - and `keepGoing` on a workflow's `build`, `test` and `run` steps - has "
                + "each leg's build go on past its failing units: ninja is given `-k 0` and make `-k`, MSBuild, dotnet and dart go on "
                + "by themselves and are given nothing, and a leg whose toolchain names no generator, or one no way is known for - "
                + $"NMake's and Xcode's - is refused ({HarnessExit.Refused.ToString(CultureInfo.InvariantCulture)}) before anything "
                + "runs, as is the option on a run that builds none of its legs "
                + $"({HarnessExit.UsageError.ToString(CultureInfo.InvariantCulture)}); a leg built in a copy whose configuration gives "
                + $"its tool no way is refused before its build starts ({HarnessExit.Refused.ToString(CultureInfo.InvariantCulture)}). "
                + "Whether a tool went on is read from what its build ran with, and a ninja told to go on that never said it ended its "
                + "build - a failed step, ninja's or samurai's, is no such word - was stopped from outside.",
            readme,
            StringComparison.Ordinal);
        Assert.Contains(
            "Only the build's own steps are units: a build nested in one of them, an external project's, is that step's unit, "
                + "never its own lines; a failing line ninja wrote that cannot be told the build's own or a nested build's - every "
                + "one, where `NINJA_STATUS` spells its status otherwise - is counted on the line as perhaps a unit of its own, never "
                + "read as clean, and `check-mutations` judges an arm's build by the same reading, a nested build's lines alone left "
                + "out; make's lines are read by their structure, in any language - French's space before a colon and Simplified "
                + "Chinese's full-width colon among them - and whatever signal ended a step.",
            readme,
            StringComparison.Ordinal);
        Assert.Contains(
            "ninja and make stop at their first failures, so a build of theirs says that every unit it never reached was not "
                + "built, and how many of the steps it had to run it ran where ninja's status says it - not where a step in the "
                + "console pool that did not fail, whose end ninja writes no status for, may have ended after the last, nor where "
                + "samurai's last status is a console step's start before the last step it planned, for samurai counts each step "
                + "as it starts and writes no status for one it starts while that runs.",
            readme,
            StringComparison.Ordinal);

        var architecture = Prose.Document("docs", "architecture.md");

        Assert.Contains(
            "and `--json` carries them on the leg as `failedUnits`: `tool`, `count`, `units` - each one's `source` and `step` - "
                + "`unread`, `keptGoing`, `stopsAtFirst`, `stepsRun`, `stepsPlanned`, `unattributed` and `said`, the line's own words "
                + "(`FailedUnits.Document`, which a workflow step's red entry carries too).",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            "So from a console step's start until its own `FAILED:` line, the count is held to from below alone.",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            "samurai counts otherwise: its `[%s/%t]` is written as each step starts, its count the steps it has started with that "
                + "one, and it writes none for a step it starts while a console step runs - so its last status of its own is how far "
                + "it got, a console step's start among them, never one more for that step's end, and is not said where it is a "
                + "console step's start and the build planned more, for what samurai started while that step ran is written nowhere.",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            "the makefile and line parted from the target as each catalog writes the colon: `: ` in English and most, ` : ` in "
                + "French, a full-width `：` in Simplified Chinese",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            "A failure is a nested build's where a step of this build at a shallower depth failed after it, the step whose make "
                + "ran that build - one known to be a step: its makefile read and none of the driving ones, or, where no failure "
                + "names a makefile, its target no driving makefile's goal.",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            "so a failed step is no end of its build - ninja's `FAILED:` line, or samurai's `job failed with status`, `job "
                + "terminated due to signal` or `job status unknown` under its name:",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            "`check-mutations` judges an arm's failed build by the same reading (`Ninja.FailedOutputs`, `OwnSteps.NotNested`): "
                + "its own failing steps and every one that cannot be told apart, so none that could be a step not depending on a "
                + "site is lost, and a nested build's alone left out - where nothing is nested, every failing line, as before.",
            architecture,
            StringComparison.Ordinal);

        foreach (var owner in new[]
        {
            $"{nameof(DssHarness.Core.Build.IBuildAdapter)}.{nameof(DssHarness.Core.Build.IBuildAdapter.FailedUnitsOf)}",
            $"{nameof(DssHarness.Core.Build.IBuildAdapter)}.{nameof(DssHarness.Core.Build.IBuildAdapter.KeepGoingFor)}",
            $"{nameof(DssHarness.Core.Build.IBuildAdapter)}.{nameof(DssHarness.Core.Build.IBuildAdapter.KeepGoingWays)}",
            nameof(DssHarness.Core.Build.FailedUnits),
            nameof(DssHarness.Core.Build.KeepGoingWay),
            $"{nameof(DssHarness.Core.Build.KeepGoing)}.{nameof(DssHarness.Core.Build.KeepGoing.Option)}",
            $"{nameof(DssHarness.Core.Build.KeepGoing)}.{nameof(DssHarness.Core.Build.KeepGoing.Require)}",
            $"{nameof(DssHarness.Core.Build.Ninja)}.{nameof(DssHarness.Core.Build.Ninja.Own)}",
            $"{nameof(DssHarness.Core.Build.Ninja)}.{nameof(DssHarness.Core.Build.Ninja.Stopped)}",
            $"{nameof(DssHarness.Core.Build.NinjaEdge)}.{nameof(DssHarness.Core.Build.NinjaEdge.Description)}",
            $"{nameof(DssHarness.Core.Build.KeepGoing)}.{nameof(DssHarness.Core.Build.KeepGoing.RequireFor)}",
            $"{nameof(DssHarness.Core.Build.KeepGoingWay)}.{nameof(DssHarness.Core.Build.KeepGoingWay.GivenIn)}",
            $"{nameof(DssHarness.Core.Build.CMakeAdapter)}.{nameof(DssHarness.Core.Build.CMakeAdapter.KeptGoing)}",
            $"{nameof(DssHarness.Core.Build.FailedUnits)}.{nameof(DssHarness.Core.Build.FailedUnits.WhyUnread)}",
            $"{nameof(DssHarness.Core.Build.FailedUnits)}.{nameof(DssHarness.Core.Build.FailedUnits.Document)}",
            $"{nameof(DssHarness.Core.Build.CMakeNinjaRule)}.{nameof(DssHarness.Core.Build.CMakeNinjaRule.Compiles)}",
            $"{nameof(DssHarness.Core.Build.BuildRequest)}.{nameof(DssHarness.Core.Build.BuildRequest.KeepGoing)}",
            $"{nameof(LegWork)}.{nameof(LegWork.BuildRequest)}",
            $"{nameof(DssHarness.Core.Build.Make)}.{nameof(DssHarness.Core.Build.Make.FailedTargets)}",
            $"{nameof(DssHarness.Core.Build.Ninja)}.{nameof(DssHarness.Core.Build.Ninja.FailedOutputs)}",
            $"{nameof(DssHarness.Core.Build.Ninja.OwnSteps)}.{nameof(DssHarness.Core.Build.Ninja.OwnSteps.NotNested)}",
            $"{nameof(DssHarness.Core.Build.FailedUnits)}.{nameof(DssHarness.Core.Build.FailedUnits.Unattributed)}",
        })
        {
            Assert.Contains($"`{owner}`", architecture, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// The legs topic says that a leg whose tests ran under a filter given their runner as written keeps every test its
    /// reports named, and why they may not be every one - and the README and the architecture say the same, the
    /// architecture naming each owner by the type that is it.
    /// </summary>
    [Fact]
    public void LegsTopic_SaysALegRunUnderAFilterAsWrittenKeepsEveryTestItsReportsNamed()
    {
        Assert.Contains(
            "A leg whose tests ran under a filter given their runner as written keeps, whatever it came to, every test its reports "
                + "named, each once by its name - what that filter selected, known from its own run, for no listing is run for it - "
                + "and --json carries them on the leg as reported: tests; skipped, those every report that named them says did not "
                + "run - skipped, disabled, or left for a run that asks for them - where any is; and unknown, which says why they may "
                + "not be every test it ran - a run a bound stopped, naming the bound, for what it had still to run went unreported, "
                + $"'{DssHarness.Core.Testing.LegReported.NoReport}', a report that could not be read whole, a shard that did not report what it was "
                + "dealt whole or ran alone here, a run that failed though its reports name no red test or may have failed beyond its "
                + "red tests - a crash of its tests' process among them - or one that neither passed nor failed. A run stopped by the "
                + "harness or by the user reaches no verdict, and its leg has no line to keep them. A work item's own run of a leg keeps "
                + "them the same way, whatever it chose of its tests - its changes' choice, units given by name, or every test, the leg "
                + "run whole - so a test of a unit, or of a leg run whole, that passed in a work item's own run, or was red there by other "
                + "tests alone, is judged at the gate by how the test itself came out there: skipped where its reports said it did not "
                + "run, and not known, saying why, where they do not say it ran - its tests write no report of each test among them - "
                + "never passed from its unit's pass nor red from its unit's red.",
            Prose.Words(HelpText.Of("legs").StandardOutput),
            StringComparison.Ordinal);
        Assert.Contains(
            "A work item's own run of a leg keeps them the same way, whatever it chose of its tests - its changes' choice, units "
                + "given by name, or every test, the leg run whole - so the gate judges a test of a unit, or of a leg run whole, that "
                + "passed in a work item's own run, or was red there by other tests alone, by how the test itself came out there",
            Prose.Document("README.md"),
            StringComparison.Ordinal);
        Assert.Contains(
            "A leg whose tests ran under a filter given their runner as written keeps, whatever it came to, every test its reports "
                + "named, each once by its name, and why they may not be every test it ran - a bound stopped its run, naming the bound",
            Prose.Document("README.md"),
            StringComparison.Ordinal);

        var architecture = Prose.Document("docs", "architecture.md");

        foreach (var owner in new[]
        {
            $"{nameof(LegEntry)}.{nameof(LegEntry.Reported)}",
            nameof(DssHarness.Core.Testing.LegReported),
            $"{nameof(DssHarness.Core.Testing.LegReported)}.{nameof(DssHarness.Core.Testing.LegReported.NoReport)}",
            $"{nameof(DssHarness.Core.Testing.LegReported)}.{nameof(DssHarness.Core.Testing.LegReported.Unfinished)}",
            $"{nameof(DssHarness.Core.Testing.LegReported)}.{nameof(DssHarness.Core.Testing.LegReported.Stopped)}",
            $"{nameof(PhaseResult)}.{nameof(PhaseResult.StoppedWhy)}",
            $"{nameof(DssHarness.Core.Testing.LegReported)}.{nameof(DssHarness.Core.Testing.LegReported.Uncollected)}",
            $"{nameof(DssHarness.Core.Testing.LegReported)}.{nameof(DssHarness.Core.Testing.LegReported.Skipped)}",
            nameof(DssHarness.Core.Orchestration.Flow.FlowAffectedReported),
            $"{nameof(DssHarness.Core.Orchestration.Flow.FlowAffectedResults)}.{nameof(DssHarness.Core.Orchestration.Flow.FlowAffectedResults.UnderFilter)}",
            $"{nameof(DssHarness.Core.Orchestration.Flow.FlowAffectedResults)}.{nameof(DssHarness.Core.Orchestration.Flow.FlowAffectedResults.NoneKept)}",
            $"{nameof(DssHarness.Core.Testing.TestRequest)}.{nameof(DssHarness.Core.Testing.TestRequest.EachTest)}",
        })
        {
            Assert.Contains($"`{owner}`", architecture, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// The legs topic says that a leg whose tests failed names every test its run reported red, however many, by the rule
    /// each form's failures are read by, with its unit and its shard, and why which are red is not known where it is not -
    /// and the README and the architecture say the same, the architecture naming each owner by the type that is it.
    /// </summary>
    [Fact]
    public void LegsTopic_SaysARedLegNamesEveryTestItsRunReportedRed()
    {
        var prose = Prose.Words(HelpText.Of("legs").StandardOutput);

        Assert.Contains(
            "A leg whose tests failed names each test its run reported red, by its name - its class and its name where its report "
                + "says both, else the file that holds it and its name where its report says that file - however many there are, read from every report of each test it wrote - a TRX's, JUnit's, Catch2's, "
                + "doctest's, Boost.Test's, jest's and vitest's, Playwright's, Mocha's and Dart's: one its report says failed, errored, "
                + "timed out or crashed, by the rule the digest reads that form's failures by where it reads them; of Playwright's, as "
                + "its last try ended, so a pass on a retry is none; of Dart's, one an error names after it ended in success too; of "
                + "jest's and vitest's, a file that failed of itself, none of its tests red, by the file's name. Tests "
                + "in shards, or chosen by a work item's changes, name with each the unit of the leg's listing that holds it and the "
                + "shard that ran it, and a test a TRX names, the project whose program holds it. The leg's line counts them, with 'maybe more' where its run may have failed beyond them, and they are listed beneath it, but for those what the leg digested has named above, and --json carries every one on the leg as red: tests, each one's "
                + "name, class, source and project as its report named it, its unit and its shard, and unknown, which says why "
                + "which tests are red is not known, or not all of it - "
                + $"'{DssHarness.Core.Testing.LegRed.NoReport}', no report written where its results name one, a report that could not be read whole, a unit a shard did not report whole, a "
                + "failure a report names by no test its runner can be given, as Mocha's for a hook that threw, which is no red test, or a process, "
                + "a shard or the whole command that failed though its reports name no red test - never that "
                + "none was. The digest beside them keeps every failure for a reader; the list --json carries cuts none either.",
            prose,
            StringComparison.Ordinal);
        Assert.Contains(
            "A leg's red tests can be run again, to tell who broke them: the leg lists its tests on its own build and runs only the units that hold them, each found in its listing by the names its runner lists a test its report named by; one no unit holds is absent, and never given to the runner; it runs whole where no strategy serves its runner. Where nothing names a red test of it - its build failed, or which of its tests are red is not known whole - the leg itself is the one red test, and it runs again as the run that found it red ran it, never more, so a red elsewhere in the leg never stands for it: the units that run chose, each found by its name and dealt as a shard of them is, those named for its work item found again in its listing as they were named, and those it listed under a filter as a person wrote it listed under that filter again, as written, so one listed only so is found again - none of its tests runs where none of them is listed now, or they cannot be chosen so - or every test the filter it was given chooses, or every test where it ran whole. Its line says it ran its red tests again, they are listed beneath the table with how each came out - passed, red, skipped, absent, or unreported where it ran and no report named it - and --json carries them on the leg as again: each one's name, unit and came.",
            prose,
            StringComparison.Ordinal);

        Assert.Contains(
            "A leg whose tests failed names every test its run reported red, however many - by its name, with the unit of the leg's "
                + "listing that holds it and the shard that ran it where its tests ran in shards or were chosen - lists them under the "
                + "ledger, but for those its digest has named there, which are counted, and carries them in `--json` as `red`, with `unknown` saying why which tests are red is not known, or not all "
                + "of it, where it is not: its tests write no report of each test the harness reads, a report could not be read "
                + "whole, a shard did not report a unit it was dealt whole, a report names a failure by no test its runner can be "
                + "given - as Mocha's for a hook that threw - which is no red test, or a process, a shard or the whole command failed "
                + "though its reports name no red test, so its failure is none of their tests'. A test is red where its report says it failed, errored, "
                + "timed out or crashed, by the rule the digest reads that form's failures by where it reads them, so the digest's "
                + "first failures are among them; the digest keeps every failure for a reader, and this list cuts none either.",
            Prose.Document("README.md"),
            StringComparison.Ordinal);

        var architecture = Prose.Document("docs", "architecture.md");

        Assert.Contains(
            "The leg's red tests are counted on its line and listed beneath it, but for those its digest's block has named just above (`LedgerReport.SaidByTheDigest`), and `--json` carries them as `red`: `tests`, each one's `name`, "
                + "`class`, `source` and `project` as its report named it - its source named as its runner names it from where the "
                + "leg's tests start, so a copy of the tree elsewhere names it alike - its `unit` and its `shard`, and `unknown`; a "
                + "host's line carries them back as it carries the rest, and a line an earlier release wrote, which names none, reads "
                + "as one that named none.",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            "a red test no unit holds is `Absent`, never given to the runner as a filter.",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            "A leg's red tests can be run again, to tell who broke them: the leg lists its tests on its own build and runs only the "
                + "units that hold them, each found by the names its runner lists a test its report named by - one no unit holds is "
                + "absent, never given to the runner - or runs whole where no strategy serves its runner. Where nothing names a red "
                + "test of it, the leg itself is the one red test, and it runs again as the run that found it red ran it, never more, "
                + "so a red elsewhere in the leg never stands for it: the units that run chose, by their names, and those it listed "
                + "under a filter as a person wrote it under that filter again - none of its tests "
                + "where none of them is listed now - or under the filter it was given, or whole where it ran whole. Its line says "
                + "how each came out - passed, red, skipped, absent or unreported - beneath the ledger and in `--json` as `again`.",
            Prose.Document("README.md"),
            StringComparison.Ordinal);

        foreach (var owner in new[]
        {
            $"{nameof(LegEntry)}.{nameof(LegEntry.Red)}",
            $"{nameof(DssHarness.Core.Results.ResultFiles)}.{nameof(DssHarness.Core.Results.ResultFiles.ReadTests)}",
            $"{nameof(DssHarness.Core.Mutations.JUnitCase)}.{nameof(DssHarness.Core.Mutations.JUnitCase.RanRed)}",
            "TrxFailedAs",
            "DoctestRed",
            "BoostRed",
            "DartStream.Failed",
            $"{nameof(DssHarness.Core.Testing.Shards.ITestShardStrategy)}.{nameof(DssHarness.Core.Testing.Shards.ITestShardStrategy.ListedAs)}",
            $"{nameof(DssHarness.Core.Testing.LegRed)}.{nameof(DssHarness.Core.Testing.LegRed.Unknown)}",
            $"{nameof(DssHarness.Core.Testing.LegRed)}.{nameof(DssHarness.Core.Testing.LegRed.NoReport)}",
            $"{nameof(DssHarness.Core.Testing.LegRed)}.{nameof(DssHarness.Core.Testing.LegRed.Unexplained)}",
            $"{nameof(DssHarness.Core.Testing.LegRed)}.{nameof(DssHarness.Core.Testing.LegRed.Of)}",
            $"{nameof(DssHarness.Core.Testing.Shards.TestsRan)}.{nameof(DssHarness.Core.Testing.Shards.TestsRan.Red)}",
            $"{nameof(DssHarness.Core.Testing.Shards.TestsRan)}.{nameof(DssHarness.Core.Testing.Shards.TestsRan.RedUnread)}",
            $"{nameof(DssHarness.Core.Testing.TestRequest)}.{nameof(DssHarness.Core.Testing.TestRequest.Again)}",
            $"{nameof(DssHarness.Core.Application.Legs.TestLegsRequest)}.{nameof(DssHarness.Core.Application.Legs.TestLegsRequest.Again)}",
            "TestService.AgainAsync",
            "ChooseAsync",
            $"{nameof(DssHarness.Core.Testing.Shards.ShardedTests)}.{nameof(DssHarness.Core.Testing.Shards.ShardedTests.UnitOf)}",
            $"{nameof(DssHarness.Core.Testing.LegRedTest)}.{nameof(DssHarness.Core.Testing.LegRedTest.Reported)}",
            $"{nameof(DssHarness.Core.Testing.Affected.AffectedTests)}.{nameof(DssHarness.Core.Testing.Affected.AffectedTests.Again)}",
            $"{nameof(DssHarness.Core.Testing.Affected.AffectedTests)}.{nameof(DssHarness.Core.Testing.Affected.AffectedTests.AgainWhole)}",
            $"{nameof(DssHarness.Core.Testing.Affected.AgainAsk)}.{nameof(DssHarness.Core.Testing.Affected.AgainAsk.ItsLeg)}",
            $"{nameof(DssHarness.Core.Testing.Affected.AgainAsk)}.{nameof(DssHarness.Core.Testing.Affected.AgainAsk.AsRan)}",
            $"{nameof(DssHarness.Core.Testing.Affected.AgainAsk)}.{nameof(DssHarness.Core.Testing.Affected.AgainAsk.Ran)}",
            $"{nameof(DssHarness.Core.Testing.Affected.AgainAsk)}.{nameof(DssHarness.Core.Testing.Affected.AgainAsk.Filters)}",
            $"{nameof(DssHarness.Core.Testing.Affected.AffectedLeg)}.{nameof(DssHarness.Core.Testing.Affected.AffectedLeg.AsRan)}",
            $"{nameof(DssHarness.Core.Testing.Affected.AffectedLeg)}.{nameof(DssHarness.Core.Testing.Affected.AffectedLeg.NamedFor)}",
            $"{nameof(DssHarness.Core.Testing.Affected.AffectedLeg)}.{nameof(DssHarness.Core.Testing.Affected.AffectedLeg.Filters)}",
            $"{nameof(DssHarness.Core.Testing.Affected.AffectedTogether)}.{nameof(DssHarness.Core.Testing.Affected.AffectedTogether.Filters)}",
            "TestService.PersonsFilters",
            $"{nameof(DssHarness.Core.Testing.Affected.AffectedTests)}.{nameof(DssHarness.Core.Testing.Affected.AffectedTests.Kept)}",
            "TestService.Filtered",
            $"{nameof(DssHarness.Core.Testing.LegRed)}.{nameof(DssHarness.Core.Testing.LegRed.Unnamed)}",
            $"{nameof(DssHarness.Core.Testing.Affected.AgainOutcomes)}.{nameof(DssHarness.Core.Testing.Affected.AgainOutcomes.Tell)}",
            $"{nameof(LegEntry)}.{nameof(LegEntry.Again)}",
            nameof(DssHarness.Core.Testing.Affected.LegAgainTest),
            nameof(DssHarness.Core.Testing.Affected.AgainAsk),
        })
        {
            Assert.Contains($"`{owner}`", architecture, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// The legs topic says which runners say a failed run's failure is its red tests' alone, by what each defines, read of
    /// that run where the runner reads it, and which leave it untold - and that a leg whose run may have failed beyond them
    /// is never held as red before a work item's changes; the README and the architecture say the same, the architecture
    /// naming each owner by the type that is it.
    /// </summary>
    [Fact]
    public void LegsTopic_SaysWhichRunnersTellAFailureIsItsRedTestsAlone_AndWhichLeaveItUntold()
    {
        var untold = DssHarness.Core.Testing.Shards.TestShardStrategies.All.Where(strategy => strategy.Tells is null).Select(strategy => strategy.Runner).ToList();

        var told = DssHarness.Core.Testing.Shards.TestShardStrategies.All.Where(strategy => strategy.Tells is not null).Select(strategy => $"{strategy.Runner} by {strategy.Tells}").ToList();
        var words = Prose.Words(HelpText.Of("legs").StandardOutput);

        Assert.DoesNotContain("dotnet test on Microsoft.Testing.Platform", untold);
        Assert.DoesNotContain("pytest", untold);
        Assert.DoesNotContain("dotnet test on VSTest", untold);
        Assert.Contains(
            "A process, a shard or the whole command that failed and whose reports name red tests may have failed beyond them, "
                + "and --json carries that on the leg as red: beyond - the part, and why, and shown where how it ended or what it reported shows that more failed, which the text says whole too - beside told, which every "
                + "line this release writes holds: a red read back without it that names red tests, an earlier release's, is read as one "
                + "whose run may have failed beyond them. The one strategy that "
                + "serves its runner says whether that failure is theirs alone, by what the runner itself defines - its exit codes, "
                + "its report's own fields - read of that run where the runner reads it, and nothing else; anything it leaves unread "
                + "leaves it untold, naming what: "
                + string.Join("; ", told)
                + ". Every other leaves it untold, naming why: "
                + string.Join(", ", untold)
                + "; and where no one strategy serves a runner, nothing it defines is read. A leg whose run may have failed beyond the "
                + "tests it named is never held as red before a work item's changes ('help workflows').",
            words,
            StringComparison.Ordinal);
        Assert.Contains(
            "dotnet test on Microsoft.Testing.Platform by its exit code 2, which dotnet test "
                + "ends with only where each test application that failed ended 2, as one does where a test failed, where each test "
                + "it was dealt reported an outcome - a leg run as one process lists none it was dealt - and nothing its applications "
                + "read - their command line, their configuration file, their variables, their project's own - asks for a least "
                + "count of tests, coverage or a deadline, and their builds register no extension but "
                + "Microsoft.Testing.Platform.MSBuild, Microsoft.Testing.Extensions.Telemetry, Microsoft.Testing.Extensions.TrxReport "
                + "- what one registers read only of the entry point its build generates, where the platform's MSBuild package is "
                + "there to generate it, never of its project's own - each as its build said it before the tests started, which the "
                + "record MSBuild wrote as they started must say the same of",
            words,
            StringComparison.Ordinal);
        Assert.Contains(
            "pytest by its exit code 1, which pytest ends with where "
                + "tests it collected and ran failed - and with none of its other codes: 2 where its run was interrupted, 3 at an "
                + "internal error, 4 at a usage error, 5 where it collected no test - where its header names a final release from "
                + "9.0.0 through 9.2; it was started as pytest "
                + "found on its search path, as the script an installer writes for pytest's command, or as Python given -m pytest "
                + "where it starts holds no module or package of pytest's name; its reports hold an outcome of each test it was to "
                + "run - each a shard was dealt, or as many as it says it collected, with no error collecting - its output says "
                + "nothing between rows of ! and ends with its summary, what it wrote to stderr, kept apart from its stdout, holds no "
                + "line that holds Traceback (most recent call last):, with which Python begins its report of an exception nothing "
                + "caught, as one raised once its tests ended writes, and that of a group of them after an indent and a margin - "
                + "with -s or --capture=no a test's own such report goes there too and leaves the run untold - and no -x, --maxfail "
                + "or --stepwise stops it early; and it "
                + "loads no plugin beyond pytest's own: its header names none, -p names none but one it unloads (no:) on its "
                + "command line, in PYTEST_ADDOPTS, in an addopts -o gives or in its configuration file's addopts, each file of "
                + "arguments (@) read in place, PYTEST_PLUGINS is not set, no test module or package's "
                + "__init__.py it may import binds pytest_plugins at its top, and no conftest.py pytest may load for its tests binds "
                + "pytest_plugins or any other name that begins pytest_, a hook's, at its top - none of them binding a name there by "
                + "code no statement of it says, globals(), exec or its own module through sys.modules - one in each directory from "
                + "each path it is given - its testpaths, or where it starts, where it is given none - up to its root directory, or "
                + "past it up to where --confcutdir or its configuration file's directory stops it, "
                + "and each below a directory it is given, ignored or not, as its tree's listing lists them, but in "
                + "a directory pytest passes by - its norecursedirs, a virtual environment, __pycache__",
            words,
            StringComparison.Ordinal);
        Assert.Contains(
            "Where a process, a shard or the whole command failed and its reports name red tests, `red` carries `beyond` - the "
                + "part, and why, and `shown` where how it ended or what it reported shows it - where its run may have failed beyond them. Only the runner's own strategy says that failure is "
                + "theirs alone, by what the runner itself defines, read of that run where the runner reads it, and anything unread "
                + "leaves it untold, naming what: pytest, by its exit code 1 where its header names a final release from 9.0.0 "
                + "through 9.2, it was started as pytest itself, its reports hold an outcome of each "
                + "test it collected and nothing stopped it early, and its run loads no plugin beyond pytest's own - its header names "
                + "none, no `-p` loads one on its command line, in `PYTEST_ADDOPTS` or in its configuration file's `addopts`, a file "
                + "of arguments (`@`) among them, `PYTEST_PLUGINS` is not set, no test module or package's `__init__.py` it may "
                + "import binds `pytest_plugins`, and no `conftest.py` it may load for its tests - one in each directory up to its "
                + "root directory from each path it is given, and each below a directory it is given, ignored or not, but in a "
                + "directory pytest passes by - binds `pytest_plugins` or a hook at its top, by a statement that says it; "
                + "Microsoft.Testing.Platform, by `dotnet test` ending 2, which it ends with only where each "
                + "application that failed ended 2, where each test it was dealt reported an outcome - a leg run as one process "
                + "lists none - nothing its applications read - their command line, their configuration file, their variables, "
                + "their project's own - asks for a least count of tests, coverage or a deadline, and their builds register no "
                + "extension but those shown unable to end a session, read of the entry point a build generates and never of a "
                + "project's own, as the build said it before the tests started - a test failed ends it 2 before it asks of any of "
                + "those; VSTest, by `dotnet test` ending 1 where each test it was dealt reported an outcome - a leg run as one process lists none -, each test project it started wrote a TRX, each of them that says its run failed holds a red test, none names an error beside its tests - "
                + "a clean-up that threw, a host that died - and MSBuild printed none; `dart test` and `flutter test`, by their exit code 1 where the JSON report their command has them write to "
                + "a file ends by saying that every test ended and one did not pass, of the releases whose code was read, Flutter given "
                + "nothing that collects coverage; "
                + "jasmine, by its exit code 3 where the reporter it is given named no failure outside a spec; "
                + "unittest, by its exit code 1 where the report of the program it is started as was written; "
                + "Catch2, by its exit code 42 where its own XML report was written by a release whose code was read; "
                + "Boost.Test, by its exit code 201 where its XML report counts no failed check outside a test; "
                + "mocha, by its exit code where that is as many failures as its JSON report counts; "
                + "Playwright, by its exit code 1 where its JSON report names no error outside a test and counts no flaky one; "
                + "PHPUnit, by its exit codes 1 and 2 where it counts at its end nothing but tests, assertions, errors and failures, as many as its report. A red read back that names red tests and not `told`, which every line this release writes holds, is read "
                + "as one whose run may have failed beyond them. Every other runner leaves it "
                + "untold, naming why - jest's and vitest's reports say one success, "
                + "false wherever a test failed - and `dssharness help legs` lists which runners say it and how. A leg whose run may "
                + "have failed beyond its named tests is never held as red before a work item's changes.",
            Prose.Document("README.md"),
            StringComparison.Ordinal);

        var architecture = Prose.Document("docs", "architecture.md");

        Assert.Contains(
            "A part that failed and whose reports name red tests may have failed beyond them, and `LegRed.Beyond` says why where "
                + "it may (`LegRedBeyond`, the part and why, carried in `--json` as `red.beyond`): a structured entry of the leg's "
                + "red, never text in its digest.",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            "pytest says it by its exit code 1, which it ends with only where tests it ran failed - 2 where its run was "
                + "interrupted, 3 at an internal error, 4 at a usage error, 5 where it collected no test - read by the rules of its "
                + "final releases from 9.0.0 through 9.2 (`PytestRules`), where the version its header names is one: any other - a pre-release, a development build, an older or a newer one - leaving it "
                + "untold; where what started it was pytest (`PytestShards.Started`): its own program, bare, the console script "
                + "an installer writes for its command, named by a path and read from its text, or Python - by the one rule of its "
                + "names (`PythonStart.Reads`), Windows' launcher `py` among them, bare or by a path - given `-m pytest` where it "
                + "starts holds no module or package "
                + "of pytest's name, which Python imports first; where its reports hold an outcome of each test it was to run - "
                + "each a shard was dealt, and of one process as many as its line of what it collected says "
                + "(`PytestShards.Collected`), none read where it says an error collecting - its output says nothing between rows "
                + "of `!` and ends with its summary, what it wrote to stderr, kept apart from its stdout by the runner's capture "
                + "(`PhaseRequest.ErrorsApart`), holds no line that holds `Traceback (most recent call last):` anywhere in it - "
                + "with which Python begins its report of an exception nothing caught, as one raised once its tests ended writes, "
                + "after the summary pytest wrote to stdout, and that of a group of them after an indent and a margin "
                + "(`+ Exception Group Traceback (most recent call last):` after its indent, each nested one after `| `), as "
                + "pytest raises where, as it cleans up, it collected more than one exception Python could not raise, as one in a "
                + "`__del__`, or more than one a thread did not catch; "
                + "with `-s` or `--capture=no` a test's own such report goes there too and leaves the run untold - and no "
                + "`-x`, `--maxfail` or `--stepwise` is given in any place it reads its "
                + "options; and where that run loads no plugin beyond pytest's own, by any way pytest loads one, each read through "
                + "its one owner: the header that run printed names none it ran with, its `plugins:` line absent or empty - a "
                + "header its output does not show, as `-q` and `--no-header` leave it, is not read; no `-p` loads one - `-p no:` "
                + "unloads one - on its command line, in `PYTEST_ADDOPTS` of its environment, in an `addopts` either of those sets "
                + "with `-o`, or in the `addopts` of the configuration file its header names from its root directory, read by the "
                + "owner that reads its `python_files` and the rest (`PytestConfiguration.PytestArgs`), each file of arguments (`@`) "
                + "read in its place (`PytestRules.Expanded`, the one reader of them for what tells a "
                + "run and for each shard's command alike); `PYTEST_PLUGINS` is not set; no test module or package's `__init__.py` "
                + "pytest may import for its tests binds `pytest_plugins` at its top; and no `conftest.py` pytest may load for its "
                + "tests binds a name at its top that begins `pytest_`, its `pytest_plugins` or a hook, declared, assigned or "
                + "imported alike, as the graph's reading of Python reads it (`IPythonModuleTops.TopNames`): one that holds fixtures "
                + "alone leaves it told, and one that cannot be read whole, or whose `*` import may bind any name, is not read, nor "
                + "one whose code may bind a name at its top that no statement of it says - a write through `globals()`, or "
                + "`vars()` or `locals()` given nothing, a function's or a frame's globals, `exec` or `eval`, its own module "
                + "through `sys.modules` or imported by its name, a `__getattr__` or `__dir__` of its own - while each name a "
                + "`global` statement declares is one it binds. The modules it may import are each file it is given, the "
                + "`__init__.py` of each directory a `conftest.py` it may load may be in, and below a directory it is given each "
                + "`__init__.py` and each module the patterns of its `python_files` name - its configuration file's, pytest's own "
                + "where it reads none, and each `-o` sets - or each module where one of them cannot be matched. Those it may load "
                + "are read as more than it loads, never "
                + "fewer (`PytestShards.ConftestsAsync`): one in each directory from each path it is given - a node id by its "
                + "file; where it is given none, each of its `testpaths` where it starts in its root directory, and where it "
                + "starts where it does not, or where none of them may be there - up to the highest of its root directory, its "
                + "configuration file's directory and each `--confcutdir` names, where pytest stops at one of them; and every one "
                + "below each directory it is given, ignored or not, as the tree's own listing lists them (`SplitTests.Listed`, "
                + "the listing `GitTreeFiles.ListTreeFilesAsync` makes with what git ignores), but in a directory pytest passes "
                + "by as it collects: one a pattern of its name matches in every `norecursedirs` it may read - pytest's own where "
                + "its configuration file sets none, each `-o` sets, as fnmatch matches it on every system, letters' case as "
                + "written and in lower case alike (`PytestNaming.FnmatchEverywhere`), a pattern of a path read past - a "
                + "virtual environment unless `--collect-in-virtualenv` is given, and `__pycache__`; never one it is given or "
                + "above one, nor below the plain part of a pattern, and the `conftest.py` of one right below a directory it is "
                + "given whose name begins `test` read all the same, as pytest loads it before it collects. A path the tree "
                + "cannot place, a `conftest.py` not named in UTF-8, a tree whose files cannot be listed, what its listing names "
                + "as one entry that may be a directory pytest collects in - a repository of its own, a submodule, a link, a name "
                + "not in UTF-8 - `--pyargs` - with which pytest finds what it is given as modules where Python imports them - "
                + "and a word that may be an option's value or a test beside it each leave it untold.",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            "and none is read of a project whose own entry point registers what its code says, nor of one without that package, "
                + "which generates none: what such an application registers leaves the part untold; and each test it was dealt "
                + "reported - a leg run as one process lists none it was dealt, and is untold there.",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            "A leg whose run may have failed beyond its named tests is never held as red before a work item's changes "
                + "(`FlowProof.HeldOnly`), whatever those tests were proved.",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            "each held to what the last build of its project said, as the harness saved it as that build ended, in the tree's "
                + "own state, which the leg's work cannot write (`MSBuildWitness.EndBuild`, gone as the next begins), and read "
                + "once, before the leg's first process of tests started - the tests are the work's own code, and can write a "
                + "record after it was written, as an earlier run's could, and anything else in the build directory: a run that "
                + "does not build reads the copy saved, never MSBuild's record again, and every reading of what a build said as "
                + "its tests run and after them reads that copy - a record that says another of what it registers or of its "
                + "variables, or whose build said nothing of it, or where nothing was saved, leaving the part untold "
                + "(`BuiltApplication.Differs`), and the options the build said read beside the record's;",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            "What one that finished said is saved by the harness as it ends, out of the build directory - in the tree's own "
                + "state, `.harness-config/builds-said/`, which ignores itself and which the leg's isolated work cannot write "
                + "(`HarnessLayout.BuildsSaidDirectoryRelative`, one of the tool's state paths, sealed to that work), by the build "
                + "directory and the project - and replaced as the next build of that directory begins (`MSBuildWitness.EndBuild`, "
                + "`BeginBuild`); one owner says when it goes (`MSBuildWitness.Forget`): with what MSBuild wrote, as a build of the "
                + "directory starts from clean, and as the directory is removed (`BuildDirectoryRemoval`, under the lock a build of "
                + "it takes, so no build saves anew meanwhile), and with the tree or copy whose state it is. Which project each "
                + "thing a build of the directory made was made of is kept beside it, by the build directory alone, with a mark "
                + "of each build there that began and has not ended, and goes with it (below).",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            "The harness keeps it in the tree's own state, beside what the builds said and never in the build directory, "
                + "which the tests can rewrite: each build adds what it made to it as it ends, finished or not "
                + "(`MSBuildWitness.EndBuild`, `Ended`) - or, where what it said cannot be read, that what it made cannot be "
                + "told, naming the record and why, which every build after it says until the directory starts from clean: a "
                + "record that a build that ended unfinished left not saying all of it is of a build stopped as it said it, and "
                + "is said to be - and a mark says, while it runs, that it began. A build that was cut - "
                + "stopped by a person, a time limit, its silence or a disk that filled, or killed, or its harness was - keeps that "
                + "mark: it can have left a file half written and newer than its sources, which MSBuild takes as made "
                + "(`MSBuildWitness.Ended`). The mark is there from when the phase has its process slot, before dotnet starts, for a "
                + "project's own target can write before any of the harness's: one cut as it restored, or that dotnet refused, starts the "
                + "next from clean for nothing, which nothing tells; a dotnet that could not be started leaves no mark. Where the harness lives and only dotnet, a node of MSBuild's or a compiler was "
                + "killed, that is told from a build that failed (`MSBuildEnd`): by the exit code (`ChildEnd`), by MSBuild's own "
                + "errors for a node that is gone and for a tool's exit, and by the time it took, which MSBuild says last of every "
                + "build it ends itself, whatever its language and verbosity - but with its terminal logger, whose words differ, so a "
                + "build starts with that one off unless its own configuration asks for it (`DotnetAdapter.TerminalLogger`), and so "
                + "does `dotnet test`, for it says neither `Passed!` nor `Total:` of VSTest's tests, which a leg's patterns read. A "
                + "build from clean its bound stops is from clean again "
                + "the next time, so the second in a row says that it needs more than its bound, and which key to raise. And while a "
                + "process that a stop could not end still runs, no build of any kind begins in that directory: it is `contended`, "
                + "naming it (`LeftRunning`), for whatever is removed under it, it can write again. The next build there, of any project, finds a mark, or a record cut as it was said, "
                + "before it begins, starts from clean at once and says why (`MSBuildWitness.WhyUntold`), so its tests are "
                + "judged by what it says itself. Found only as it ended, a build that passed all its tests proved nothing, and a "
                + "run's step failed for a stop of the run before. All of it has the one owner of what the builds said "
                + "(`MSBuildWitness.Forget`), which forgets it as the directory starts from clean, as it is removed, and where "
                + "nothing records a build there, first of all that goes: it is then of things that are gone.",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            "Every line this release writes says `told`, that what wrote it was told whether the leg's run failed beyond its "
                + "red tests: one read back without it that names red tests, an earlier release's, reads as one whose run may "
                + "have (`LegRed.Unsaid`), as a proof's leg read back without it does (`FlowProofLeg.Said`).",
            architecture,
            StringComparison.Ordinal);

        foreach (var owner in new[]
        {
            $"{nameof(DssHarness.Core.Testing.LegRed)}.{nameof(DssHarness.Core.Testing.LegRed.Beyond)}",
            $"{nameof(DssHarness.Core.Testing.LegRed)}.{nameof(DssHarness.Core.Testing.LegRed.BeyondOfAsync)}",
            $"{nameof(DssHarness.Core.Testing.LegRed)}.{nameof(DssHarness.Core.Testing.LegRed.NoStrategy)}",
            nameof(DssHarness.Core.Testing.LegRedBeyond),
            $"{nameof(DssHarness.Core.Testing.Shards.ITestShardStrategy)}.{nameof(DssHarness.Core.Testing.Shards.ITestShardStrategy.Tells)}",
            $"{nameof(DssHarness.Core.Testing.Shards.ITestShardStrategy)}.{nameof(DssHarness.Core.Testing.Shards.ITestShardStrategy.Untold)}",
            nameof(DssHarness.Core.Testing.Shards.RedRunEnded),
            $"{nameof(DssHarness.Core.Testing.DotnetTest)}.{nameof(DssHarness.Core.Testing.DotnetTest.Reading)}",
            $"{nameof(DssHarness.Core.Build.MSBuildWitness)}.{nameof(DssHarness.Core.Build.MSBuildWitness.Applications)}",
            $"{nameof(DssHarness.Core.Testing.Shards.RedRunEnded)}.{nameof(DssHarness.Core.Testing.Shards.RedRunEnded.Started)}",
            $"{nameof(DssHarness.Core.Codebase.Pytest.PytestConfiguration)}.{nameof(DssHarness.Core.Codebase.Pytest.PytestConfiguration.PytestArgs)}",
            $"{nameof(DssHarness.Core.Codebase.Pytest.IPythonModuleTops)}.{nameof(DssHarness.Core.Codebase.Pytest.IPythonModuleTops.TopNames)}",
            $"{nameof(DssHarness.Core.Codebase.Pytest.PytestNaming)}.{nameof(DssHarness.Core.Codebase.Pytest.PytestNaming.FnmatchEverywhere)}",
            $"{nameof(DssHarness.Core.Testing.Shards.SplitTests)}.{nameof(DssHarness.Core.Testing.Shards.SplitTests.Listed)}",
            $"{nameof(DssHarness.Core.Git.GitTreeFiles)}.{nameof(DssHarness.Core.Git.GitTreeFiles.ListTreeFilesAsync)}",
            $"{nameof(DssHarness.Core.Testing.Shards.TestsRan)}.{nameof(DssHarness.Core.Testing.Shards.TestsRan.RedBeyond)}",
            $"{nameof(DssHarness.Core.Orchestration.Flow.FlowProof)}.{nameof(DssHarness.Core.Orchestration.Flow.FlowProof.HeldOnly)}",
            $"{nameof(DssHarness.Core.Orchestration.Flow.FlowProofLeg)}.{nameof(DssHarness.Core.Orchestration.Flow.FlowProofLeg.Said)}",
            $"{nameof(DssHarness.Core.Testing.LegRed)}.{nameof(DssHarness.Core.Testing.LegRed.Unsaid)}",
            $"{nameof(DssHarness.Core.Testing.Shards.ITestShardStrategy)}.{nameof(DssHarness.Core.Testing.Shards.ITestShardStrategy.Collected)}",
            $"{nameof(DssHarness.Core.Testing.Shards.PytestShards)}.{nameof(DssHarness.Core.Testing.Shards.PytestShards.Collected)}",
            nameof(DssHarness.Core.Testing.Shards.PytestRules),
            $"{nameof(DssHarness.Core.Testing.Shards.PytestRules)}.{nameof(DssHarness.Core.Testing.Shards.PytestRules.Expanded)}",
            $"{nameof(DssHarness.Core.Testing.Shards.PythonStart)}.{nameof(DssHarness.Core.Testing.Shards.PythonStart.Reads)}",
            $"{nameof(DssHarness.Core.Testing.Shards.BuiltApplication)}.{nameof(DssHarness.Core.Testing.Shards.BuiltApplication.Differs)}",
            $"{nameof(DssHarness.Core.Orchestration.Flow.FlowProofLeg)}.{nameof(DssHarness.Core.Orchestration.Flow.FlowProofLeg.Beyond)}",
        })
        {
            Assert.Contains($"`{owner}`", architecture, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// The legs topic says that a host's DssHarness ending with 3 or 16 and no line for the leg - the machine's failure there -
    /// is an unmeasured leg, naming the host, the code and what the host said, its check before admission read the same way,
    /// as the runner reads it (LegExit.UnmeasuredAtAHost).
    /// </summary>
    [Fact]
    public void LegsTopic_SaysAHostsDssHarnessEndingOnTheMachinesFailureWithNoLine_IsAnUnmeasuredLeg()
    {
        Assert.Contains(
            $"A leg whose host's DssHarness ends with exit {LegExit.InputsMoved} or {HarnessExit.FileFailed} and no line for it - the "
                + "machine's failure there before the leg had its line: a file of its copy that could not be read, written or "
                + "removed, a child whose output could be read no more, a file its DssHarness met that the disk or the system "
                + "refused - is unmeasured, its line naming the host, the code and what the host said; its check there before "
                + "admission is read the same way.",
            Prose.Words(HelpText.Of("legs").StandardOutput),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// The legs topic says that a host's DssHarness failing as a defect is a poisoned leg, that one failing so before
    /// anything ran is started once more for each cause not met before - never a count of starts - how the line, or what
    /// ends the leg with none, says it, and that a WSL distribution's check of a heavy leg before its slot is asked once
    /// more alike, a cause met again being the leg's poisoned line with no slot waited for, said on whatever line the leg
    /// then reaches.
    /// </summary>
    [Fact]
    public void LegsTopic_SaysAHostsDssHarnessFailingAsItStarts_IsStartedOnceMore_ItsCheckBeforeTheSlotAlike()
    {
        var words = Prose.Words(HelpText.Of("legs").StandardOutput);

        foreach (var text in new[]
        {
            $"A leg whose host's DssHarness fails as a defect (exit {HarnessExit.InternalError}) with no line for it is poisoned - "
                + "the harness failing, never a host that could not be reached - its line naming the host, the code and what the "
                + "host said.",
            "the leg is started there again, which is safe since nothing ran: a runtime or a tool replaced there while it "
                + "started fails that way once. It is started again for each cause not met before - the code and what the "
                + "failure line said - after a pause that begins at 1s and doubles, to 5 minutes at most, each pause said as it "
                + "begins; a start that fails of a cause met before ends the starts.",
            "A start that then answers is the leg's line, which says what each failed start said ('retried once: ...', and "
                + "retried in --json); one that fails of a cause met before is poisoned, saying it was retried; and one that "
                + "ends with no line for the leg says it in what ends it. Once anything ran there, the leg is never started again.",
            "A WSL distribution asked to check a heavy leg before this machine takes its slot is asked once more alike - a "
                + "check runs nothing - and one that fails of a cause met before is the leg's poisoned line, with no slot waited "
                + "for; what its failed starts said is said on whatever line the leg then reaches, before what its run's own "
                + "starts said.",
            "A defect the host's command met in its own end, once the leg had its line, leaves the leg its verdict - poisoned "
                + $"among them, whose exit {HarnessExit.InternalError} is the same - and is said on its line after its own words "
                + $"as '<host>: <defect>', as its --json document says each, in {Core.Application.CommandSession.MetAtItsEnd}.",
        })
        {
            Assert.Contains(text, words, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// The legs topic says where a leg works - its tree, its host's copy, or its own in the tree's .legs - and the order
    /// of precedence in one sentence: the command's option, a runner's writesTree, the leg's own key, the default, the
    /// tree.
    /// </summary>
    [Fact]
    public async Task LegsTopic_SaysWhereALegWorks_AndTheOrderOfPrecedence()
    {
        var result = HelpText.Of("legs");

        Assert.Contains(
            "A leg a host runs works in that host's copy of its tree, whatever anything else says. A leg this machine runs "
                + "itself works where the first of these says anything: --local-copy or --in-place on the command, for that run "
                + "(build, test, run); a runner's writesTree, which is in place ('help runners'); the leg's own localCopy, true "
                + "or false; defaults.localCopy, a default for every leg of the repository; and, where none says, its tree itself.",
            Prose.Words(result.StandardOutput),
            StringComparison.Ordinal);
        Assert.Contains(
            "made from the run's one reading of the tree and kept warm between runs: a write the tree receives while the leg "
                + "runs - a fold, a commit, an edit - ends nothing of the leg's",
            Prose.Words(result.StandardOutput),
            StringComparison.Ordinal);
    }

    /// <summary>build, test and run each take --local-copy and --in-place, one description for the three.</summary>
    [Theory]
    [InlineData("build")]
    [InlineData("test")]
    [InlineData("run")]
    public async Task EachCommandThatRunsLegs_TakesLocalCopyAndInPlace(string command)
    {
        var result = await CliRunner.RunAsync([command, "--help"], TestContext.Current.CancellationToken);

        Assert.Contains(
            "Every leg this machine runs itself works in a copy of its tree kept in the tree's .legs, for this run: over the "
                + "leg's own localCopy and defaults.localCopy.",
            Prose.Words(result.StandardOutput),
            StringComparison.Ordinal);
        Assert.Contains(
            "Every leg this machine runs itself works in its tree itself, for this run: over the leg's own localCopy and "
                + "defaults.localCopy.",
            Prose.Words(result.StandardOutput),
            StringComparison.Ordinal);
    }

    /// <summary>Both given, --local-copy and --in-place are a usage error; neither is passed to a host.</summary>
    [Theory]
    [InlineData("build", "")]
    [InlineData("test", "")]
    [InlineData("run", "probe")]
    public async Task LocalCopyAndInPlaceTogether_AreAUsageError(string command, string argument)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();

        await harness.InitializeHarnessAsync(
            temp.Path,
            TestContext.Current.CancellationToken,
            new HarnessConfig
            {
                PredefinedRunners = { ["probe"] = new RunnerConfig { Phases = [new RunnerPhase { Name = "p", Command = ["true"] }] } },
            });

        string[] arguments = command is "build" or "test"
            ? [command, "--local-copy", "--in-place", "--directory", temp.Path]
            : [command, argument, "--local-copy", "--in-place", "--directory", temp.Path];

        var outcome = await CliRunner.RunAsync([.. arguments], TestContext.Current.CancellationToken);

        Assert.Equal(HarnessExit.UsageError, outcome.ExitCode);
        Assert.Contains(
            "--local-copy and --in-place say opposite things about where this run's own legs work. Give one.",
            outcome.StandardOutput + outcome.StandardError,
            StringComparison.Ordinal);
    }

    /// <summary>
    /// sync's --pull says a directory is named by a separator at its end - on Windows a backslash too, as this machine
    /// reads a path given to it - and that each path is spelt plainly below the copy's root, one holding a '.' or '..' name
    /// refused (10). Red where the option said a <c>/</c> alone, or nothing of the dots.
    /// </summary>
    [Fact]
    public async Task SyncsPull_SaysADirectoryIsNamedByASeparatorAtItsEnd_OnWindowsABackslashToo()
    {
        var result = await CliRunner.RunAsync(["sync", "--help"], TestContext.Current.CancellationToken);

        Assert.Contains(
            "Bring these paths back from each host's copy instead of syncing to it, verified on arrival: each a file, or with a '/' "
                + "at its end (on Windows a '\\' too) a directory, whose every file comes back, each named. Each is spelt plainly below "
                + "the copy's root, name by name: one holding a '.', '..' or empty name, or naming the whole copy, is refused (10) before "
                + "any host is asked.",
            Prose.Words(result.StandardOutput),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// sync's --pull-by-host says where each host's files land - under its kind and name - and that it lifts two hosts'
    /// clashes alone. Red where the option said a host's name alone, or that it lifted every clash.
    /// </summary>
    [Fact]
    public async Task SyncsPullByHost_SaysEachHostsFilesLandUnderItsKindAndName_LiftingTwoHostsClashesAlone()
    {
        var result = await CliRunner.RunAsync(["sync", "--help"], TestContext.Current.CancellationToken);

        Assert.Contains(
            "Land each host's pulled files under the host's kind and name in the tree - <kind>/<name>/<path>, ssh/pi/out/x.bin or "
                + "wsl/pi/out/x.bin, the name the configuration gives it - so two hosts' files of one path land apart, a wsl and an ssh "
                + "host of one name too; without it a pull whose files would land on one place is refused (13). It lifts two hosts' "
                + "clashes alone: a host's own two spellings of a name the file system finds as one, or a path named in another such spelling than its host "
                + "lists it, stay refused (13). Only with --pull.",
            Prose.Words(result.StandardOutput),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// sync says what it keeps where it ends at one host, and that each copy it writes is held as a run's legs hold it. Red
    /// where either was left out, or said otherwise than the command does.
    /// </summary>
    [Fact]
    public async Task Sync_SaysWhatItKeepsWhereItEndsAtOneHost_AndThatItHoldsEachCopyItWrites()
    {
        var result = await CliRunner.RunAsync(["sync", "--help"], TestContext.Current.CancellationToken);

        Assert.Contains(
            "A sync, a carry or a pull that ends at one host - lost, refused or interrupted - still says what it did for the hosts "
                + "before it, and leaves the hosts after it as they are. Each copy it writes is held as a run's legs hold it, before any "
                + "host is written: one a run works in, or another sync writes, is refused (13), naming its holder, and nothing is changed. "
                + "Each write holds the copy's place as it writes: a worktree's deletion holding it refuses the sync there (13), part way, "
                + "naming the deletion - what was written before stays, and --dry-run cannot see it; on a disk with no room to record the "
                + "place, where nothing holds it, the write goes on unheld, warned.",
            Prose.Words(result.StandardOutput),
            StringComparison.Ordinal);
    }

    /// <summary>sync's --dry-run says it exits as the sync would, naming each refusal it would make.</summary>
    [Fact]
    public async Task SyncsDryRun_SaysItExitsAsTheSyncWould()
    {
        var result = await CliRunner.RunAsync(["sync", "--help"], TestContext.Current.CancellationToken);

        Assert.Contains(
            "List what would be written and deleted, and each directory that would be renamed to the tree's spelling, change nothing, "
                + "and exit as the sync would: 13 where it would refuse - a "
                + "directory it did not make, without --adopt; more deleted than sync.maxDeleteFraction allows; a worktree's copy "
                + "another worktree of the same name holds.",
            Prose.Words(result.StandardOutput),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// The legs topic says a toolchain names its compiler, that a build directory is held to the
    /// compiler it was configured with by the file it starts, not by its name, and where a language
    /// only a subproject enables is identified.
    /// </summary>
    [Fact]
    public async Task LegsTopic_SaysAToolchainNamesItsCompiler_AndHowABuildDirectoryIsHeldToIt()
    {
        var result = HelpText.Of("legs");

        Assert.Contains("A toolchain CMake builds with also names its compiler - CC or CXX under env,", result.StandardOutput, StringComparison.Ordinal);
        Assert.Contains("One only .NET or Dart builds with names none.", result.StandardOutput, StringComparison.Ordinal);
        Assert.Contains("build directory is then held to the compiler it was configured with by the file that", result.StandardOutput, StringComparison.Ordinal);
        Assert.Contains("and by its name only where that PATH holds", result.StandardOutput, StringComparison.Ordinal);
        Assert.Contains("\"compilerId\": { \"C\": \"MSVC\", \"CXX\": \"MSVC\" }", result.StandardOutput, StringComparison.Ordinal);
        Assert.Contains("A build CMake configured with another compiler fails before anything is built with", result.StandardOutput, StringComparison.Ordinal);
        Assert.Contains("loaded: CMakeFiles/<version>/CMake<language>Compiler.cmake - where the record names", result.StandardOutput, StringComparison.Ordinal);
        Assert.Contains(
            "where the record names the compiler the answer names and no configure has failed since that answer - which the error "
            + "index CMake 4 writes in an answer's place says - since a configure that identified the compiler again and then failed "
            + "leaves a record of one nothing built with. Never by when either was written, which a clock that steps gets wrong; "
            + "before CMake 4 a failed configure leaves nothing of itself, and the record is read as it names it.",
            Prose.Words(result.StandardOutput),
            StringComparison.Ordinal);
        Assert.DoesNotContain("no newer than the answer", Prose.Words(result.StandardOutput), StringComparison.Ordinal);

        // And which ssh reaches a host, what it is given, and when it is given nothing.
        Assert.Contains("The ssh that runs is the first on the PATH. It is asked first what it would do, with", result.StandardOutput, StringComparison.Ordinal);
        Assert.Contains("refused before ssh starts. Every call the run makes is then given the address it", result.StandardOutput, StringComparison.Ordinal);
        Assert.Contains("the address. Each still goes to the address declared, so every Host block written for", result.StandardOutput, StringComparison.Ordinal);
        Assert.Contains("where ssh reaches the host through a ProxyJump or a ProxyCommand, which do their own", result.StandardOutput, StringComparison.Ordinal);
    }

    [Fact]
    public async Task LegsTopic_DocumentsTheNamesTheRulesAndTheExitCodes_FromTheCode()
    {
        var result = HelpText.Of("legs");


        // Every name the validator accepts for a leg is listed, so the help never leaves out a name a leg can use.
        foreach (var name in PlatformNames.OperatingSystems.Concat(PlatformNames.Processors))
        {
            Assert.Contains(name, result.StandardOutput, StringComparison.Ordinal);
        }

        var expected = new[]
        {
            "--legs",
            "host-exec --ssh",
            "--wsl",
            ".harness-config/sshItems/<name>/",
            $".NET {ToolPackage.MinimumSdkMajor} SDK",
            "never downgraded",
            "witness",
        };

        foreach (var text in expected)
        {
            Assert.Contains(text, result.StandardOutput, StringComparison.Ordinal);
        }

        Assert.Contains($"{LegsExit.Unavailable,3}  legs, sync:", result.StandardOutput, StringComparison.Ordinal);
        Assert.Contains($"{HarnessExit.Incomplete,3}  legs, sync: so, and a host of such a leg was lost", result.StandardOutput, StringComparison.Ordinal);
        Assert.Contains(
            $"{LegExit.InputsMoved,3}  sync: a file of the tree or of a copy could not be read, written or removed, here or at a host",
            result.StandardOutput,
            StringComparison.Ordinal);
        Assert.Contains(
            $"sync --dry-run exits as the sync would: {HarnessExit.Refused} with each refusal of a host the sync would refuse - one whose directory "
                + "the harness did not create, one whose deletions are over sync.maxDeleteFraction - also where a later host ended the dry run, "
                + "lost or refused, which is said after them. A copy a run works in, or another sync writes, is asked of every host first: one "
                + $"held ends it before any host is listed, naming each holder, {HarnessExit.Refused} too.",
            Prose.Words(result.StandardOutput),
            StringComparison.Ordinal);
        Assert.Contains(
            "For a directory the tool did not create, and for one whose deletions are over the bound, the dry run lists what the sync would do",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
        Assert.Contains(
            "13 with each refusal of a host whose directory the harness did not create or whose deletions are over the bound, also where a later "
                + "host ended the dry run, said after them, any other refusal ending it at that host as it ends the sync - but a copy a run works "
                + "in, or another sync writes, asked of every host first, which ends it before any host is listed, naming each holder;",
            Prose.Document("README.md"),
            StringComparison.Ordinal);
        Assert.Contains(
            "those refusals and their 13, then what ended the dry run (`SyncService.DryRunRefusal`, the one maker of them, whichever way it ends). "
                + "Any other refusal - of a worktree's copy another worktree of the same name still holds, of another tree's copy - lists nothing of "
                + "that host and ends the dry run there (`13`), as it ends the sync, the hosts after it not looked at. A copy a run works in, or "
                + "another sync writes, comes before any of it: every host's copy is asked who holds it first, and one held ends the dry run, as it "
                + "ends the sync, before any host is listed, naming each holder (`13`).",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
        Assert.Contains(
            "here or at a host, whichever way it was carried: synced, pulled - named or listed - or an artifact carried",
            Prose.Words(result.StandardOutput),
            StringComparison.Ordinal);
        Assert.Contains(
            "Every end of a host's work - its sync, a run's artifacts carried to it, a pull from it, and what each asks of every host before "
                + "the first is written or read: whether its copy can be carried into, the places hidden there, the listing of a directory "
                + "pulled - is read in one place (`SyncService.EndOf`), so a file a machine could not read ends `3` whichever request met it, "
                + "a kept artifact this machine cannot read to carry it, and a directory of kept artifacts it cannot list, among them (`SyncRefusals.Unread`),",
            Prose.Words(Prose.Document("docs", "architecture.md")),
            StringComparison.Ordinal);
        Assert.Contains($"{HarnessExit.HostUnavailable,3}  host-exec:", result.StandardOutput, StringComparison.Ordinal);

        // What ends a run on its hosts, from the numbers both ends count by.
        var prose = Prose.Words(result.StandardOutput);

        Assert.Contains(
            "No host-exec, sync's operation or leg's work in a WSL distribution that a host runs for this machine outlives the command that asked "
            + "for it, whatever carries it there; only what holds a host awake between commands (holdAwakeSeconds) is started to outlast one, "
            + "and a leg's run on an ssh host outlasts a connection lost under it by its hold (above).",
            prose,
            StringComparison.Ordinal);

        // What a host's shell prints while it starts is dropped by the mark it writes first, before the command's fixed words.
        Assert.Contains(
            "The command line ssh hands a remote shell holds only fixed words, after a mark the shell writes first so that what its "
            + "startup files print is dropped, and no argument is ever reinterpreted by sh, cmd or PowerShell.",
            prose,
            StringComparison.Ordinal);

        // The silence a host lets pass, how often it looks for it, and so the longest a leg runs on unheard: 15, 8 and 4.
        Assert.Equal((15, 8, 4), (HostAgentProtocol.BeatSeconds, HostAgentProtocol.BeatsMissed, HostAgentProtocol.SilenceLooks));
        Assert.Contains(
            "when the beat this machine writes on it every 15 seconds has gone unheard for 120, which the host looks for every 30: a dispatcher "
            + "killed where nothing closes its end of the connection leaves what it asked cancelled within 150 seconds of its last beat - but for "
            + "a leg's run on an ssh host, which is held from then - and the host says why where this machine would read it.",
            prose,
            StringComparison.Ordinal);
        Assert.Contains("On Linux and macOS a session hung up cancels it the same way.", prose, StringComparison.Ordinal);

        // What a cancelled command is waited for while: no time of the code's own, only what it started still running.
        Assert.Contains(
            "What the host started is then waited for while anything it started still runs, however long that takes to stop, and said every "
            + $"{Waits.SaidEvery.TotalMinutes} minutes where this machine would read it; once nothing it started runs and it still has not ended - a "
            + "command reading the output of something its child left running, or writing a line nobody reads - it is ended, and the host's "
            + "DssHarness with it, so the host is never held by a run nobody reads, as it is where the host's DssHarness is itself stopped "
            + "meanwhile. A command that finishes what it began - a deletion, a fold, a hand-over - is waited for to its end, as it is where it "
            + "is typed and interrupted. Where this machine cannot write to the connection while a host works, it says so here, with why: a host that hears no more of "
            + "it stops what it was asked. To end a run on its hosts, stop the command that dispatched it.",
            prose,
            StringComparison.Ordinal);

        // The one door this machine's own tool is updated through, from the names and the codes the command uses.
        Assert.Contains(
            "This machine's own DssHarness is updated through 'dssharness update-tool', never by a 'dotnet tool update' typed beside running "
            + "commands:",
            prose,
            StringComparison.Ordinal);
        Assert.Contains(
            $"only while no other DssHarness process runs on the machine: with one running it changes nothing and names each by its process and "
            + $"command ({HarnessExit.Refused}), and with --wait it waits for them to end, saying who it waits for as it starts and every "
            + $"{ToolUpdateService.SaidAgainEvery.TotalMinutes} minutes - but for a wait asked from inside a running DssHarness, which would never "
            + "end and is refused, as is one where the process table names no process's parent.",
            prose,
            StringComparison.Ordinal);
        Assert.Contains(
            "Two updates of one place never change it together: the change holds a machine-wide lock on the directory the tool is kept in, "
            + "and an update that finds it held - two run beside the installed tool are each the program dotnet, and neither counts the "
            + $"other - changes nothing and is refused ({HarnessExit.Refused}), with {ToolUpdateService.WaitOption} or without, since it "
            + "read the machine before the other changed it.",
            prose,
            StringComparison.Ordinal);
        Assert.Contains(
            "Once the update has begun this command does not stop it, interrupted or not, and reads back what it left: it says the update done only once "
            + $"the tool is listed as that release, and a failure with what dotnet said and what is listed since, or why that is not known "
            + $"({HarnessExit.CommandFailed}). dotnet is waited for to its end, however long it takes, and said every {Waits.SaidEvery.TotalMinutes} "
            + "minutes while it lasts.",
            prose,
            StringComparison.Ordinal);
        Assert.Contains(
            "DssHarness runs on .NET 11, and is installed and updated by its SDK or a newer one. The first dotnet that has one makes the update - on the "
            + "PATH, then in each directory an installer puts one - run in the home directory, so no repository's global.json chooses it; with none "
            + $"new enough the update is refused, naming the SDKs there are ({HarnessExit.ToolMissing}). Before the installed tool is replaced, the new "
            + "release is put in a directory of its own, started there and taken away:",
            prose,
            StringComparison.Ordinal);
        Assert.Contains(
            $"where it does not start, nothing is replaced and .NET's own words are said ({HarnessExit.ToolMissing}). A host is updated the same way, or "
            + $"its legs are refused ({HarnessExit.HostUnavailable}) with its old DssHarness left as it was.",
            prose,
            StringComparison.Ordinal);
        Assert.Contains(
            "Where nuget.org does not say which release is the newest it says why - no route to it, a refusal, an answer it cannot read - "
            + "and changes nothing, unless the copy asking is itself a release newer than the installed one, which it then moves to, saying so.",
            prose,
            StringComparison.Ordinal);
        Assert.Contains(
            "Windows replaces no program while it runs, and 'dssharness update-tool' is itself a DssHarness running: there it changes nothing and "
            + "says the command that does, with the options it was typed with - the door on every system, which is the newest release run beside "
            + "the installed one, without installing it, its exit code the update's. With --wait:",
            prose,
            StringComparison.Ordinal);
        Assert.Contains(
            "  dotnet tool exec DssHarness --yes --no-http-cache --source https://api.nuget.org/v3/index.json -- update-tool --wait",
            result.StandardOutput,
            StringComparison.Ordinal);
    }

    /// <summary>
    /// The legs topic says a developer environment may hold its legs to one MSVC toolset with the optional toolsVersion -
    /// what it names, that it is optional and only its form is read, with no toolset built in - and how the survey and
    /// the setup hold a leg to it; the config topic names it beside developerEnvironments.
    /// </summary>
    [Fact]
    public void LegsTopic_SaysADeveloperEnvironmentMayHoldItsLegsToOneToolset()
    {
        var legs = Prose.Words(HelpText.Of("legs").StandardOutput);

        Assert.Contains(
            @"toolsVersion, optional, holds an environment's legs to one MSVC toolset, named as VC\Tools\MSVC names its toolsets: "
            + "by two numbers, for the newest of that line, or by all three, for that one - for a compiler such as a CUDA "
            + "toolkit's nvcc, which refuses an MSVC newer than it knows. Left out, vcvarsall.bat sets up the instance's default "
            + "toolset. Only its form is checked when the file is read: no toolset is built into this tool. The survey then "
            + "takes the newest instance holding a toolset it names, with the newest of those, and a host with none turns the "
            + "leg away as a tool missing, naming what each instance holds. vcvarsall.bat is run with -vcvars_ver= and that "
            + "toolset, and one that sets up another fails the leg; the leg's line names the MSVC set up. Two environments of "
            + "one kind keep two toolsets apart on one machine:",
            legs,
            StringComparison.Ordinal);
        Assert.Contains(
            "\"developerEnvironments\": { \"visualStudio\": { \"kind\": \"visualStudio\" }, \"cuda\": { \"kind\": \"visualStudio\", "
            + "\"toolsVersion\": \"14.44\" } }",
            legs,
            StringComparison.Ordinal);
        Assert.Contains(
            "developerEnvironments what a toolchain's legs start in, set up on the host that runs them: visualStudio runs that "
            + "instance's vcvarsall.bat, for the MSVC toolset an optional toolsVersion names ('help legs')",
            Prose.Words(HelpText.Of("config").StandardOutput),
            StringComparison.Ordinal);

        // The README and the architecture say the same: optional, its form alone checked, and held to on both sides.
        Assert.Contains(
            "Left out, `vcvarsall.bat` sets up the instance's default toolset. Only its form is checked when `config.json` is "
            + "read: no toolset is built into the tool.",
            Prose.Document("README.md"),
            StringComparison.Ordinal);
        Assert.Contains(
            "**A developer environment may hold its legs to one MSVC toolset**, with the optional `toolsVersion`",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
        Assert.Contains(
            "and fails the leg where `VCToolsVersion` comes out as anything else.",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// The legs topic says what a wake window retries and what it never does, with the delay the code uses.
    /// </summary>
    [Fact]
    public async Task LegsTopic_SaysWhatAWakeWindowTriesAgain_AndWhatItNeverDoes()
    {
        var result = HelpText.Of("legs");
        var text = Prose.Words(result.StandardOutput);

        Assert.Contains("hosts.ssh.<name>.wakeWaitSeconds", text, StringComparison.Ordinal);
        Assert.Contains($"every {SshWakeWindow.DefaultPollDelay.TotalSeconds:0} seconds until that many seconds have passed", text, StringComparison.Ordinal);
        Assert.Contains("a key or a login the host refuses is never waited on", text, StringComparison.Ordinal);
    }

    /// <summary>
    /// The legs topic says an ssh host lost under a leg's work is tried again on the schedule the code waits by - what is
    /// tried, how a run is taken up, the build directory cleared after a restart and kept otherwise, what is never tried
    /// again, how a run whose keeper ended is read, the leg spent - and where each try is said and kept; and how long the host holds the run, from the settings
    /// and the schedule the hold is worked out from. The exit codes, the verdicts, the README and the architecture say the
    /// same.
    /// </summary>
    [Fact]
    public void LegsTopic_SaysAHostLostUnderALegsWork_IsTriedAgain_AndHowLongTheHostHoldsItsRun()
    {
        var legs = Prose.Words(HelpText.Of("legs").StandardOutput);

        // The schedule and the hold's terms, so the numbers below are the code's: 5, 10 and 30 seconds; 3 connects a try;
        // 330 seconds with the defaults (keep-alive 30, connect 25, wake 0).
        Assert.Equal(new[] { 5d, 10d, 30d }, HostOutages.Schedule.Select(wait => wait.TotalSeconds).ToArray());
        Assert.Equal(3, HostOutages.ConnectsPerTry);

        var defaults = new SshHostConfig { RepositoryPath = string.Empty };

        Assert.Equal((25, 30, 0), (defaults.ConnectTimeoutSeconds, defaults.KeepAliveSeconds, defaults.WakeWaitSeconds));
        Assert.Equal(
            330,
            HostOutages.HoldSeconds(new HostConnection
            {
                Host = HostId.Ssh("host"),
                ConnectTimeoutSeconds = defaults.ConnectTimeoutSeconds,
                KeepAliveSeconds = defaults.KeepAliveSeconds,
                WakeWaitSeconds = defaults.WakeWaitSeconds,
            }));

        Assert.Contains(
            "The window is kept again by each request of a sync, and by each try made of an ssh host lost under a leg's work (below).",
            legs,
            StringComparison.Ordinal);
        Assert.Contains(
            "An ssh host lost under a leg's work - the connection ended, or ssh or the machine went, with no word from the host of how the "
            + "work finished - is tried again 5s after the try that lost it, and again 10s after that one, and again 30s after that, each wait "
            + "said as it begins, as a warning naming the "
            + "legs that wait: the leg's run there - a build and its tests, a clean, a sweep - its check before this machine takes its slot, "
            + "the sync of its copy and of the copy its own copy is kept in, and the read of a log brought back; and so is what a host is "
            + "asked before any leg's work there - which shell answers, where its programs are, what its DssHarness says - asked again from its "
            + "start, the wait naming the host, and hosts lost at once waiting beside each other. A host that never answers at first is not: "
            + "only its wakeWaitSeconds waits for it. Nor is one lost while DssHarness was being installed or updated there, which may go on "
            + "there still: it is lost for the command. A run is taken up where it "
            + "was - reattached where it went on, its result read where it ended meanwhile, started again from its start where nothing of it "
            + "runs - each said, and a try that found it going on or ended and handed on lines of it, or its end, starts the waits over, so a "
            + "connection that comes and goes is followed for as long as the run lasts; one that handed on nothing, or started the run again, "
            + "waits the next wait, so a host that finds the run and cannot relay it spends the tries. A run is started again at most 3 times "
            + "in a stage, counted for the whole stage whatever the waits did: found gone once more, the leg is unavailable, the try recorded "
            + "as gone-again. A piece of a file a sync or a log's read carries, or a file a sync carries whole, that arrives otherwise than it "
            + "was sent - its bytes hashing otherwise, cut short, out of its turn, or reading back otherwise where they landed - is the "
            + "connection's alike, never the leg's failure: over a WSL distribution the leg is "
            + "unavailable at once. A sync, or a log's read, is made again whole once the request lost before it has ended "
            + "on the host. A run found gone after its host restarted under it has the leg's build directory cleared before it starts again, "
            + "said, since an object its build was cut short writing may look newer than its source; one gone on the same boot keeps it, as a "
            + "stopped build does. A restart is told on every system alike, by the boot it names: Linux's boot id, macOS's boot session, "
            + "Windows' boot count. A build or a test that failed, crashed or aborted on its own is a result, and is never tried again; nor is "
            + "the host's own DssHarness failing as a defect with no report - the runtime saying an exception ended it after the agent's own "
            + "started line, whatever the code, or, where the program there gave a code of its own (over ssh none above 128), anywhere, or "
            + $"exit {HarnessExit.InternalError} - which is said at once, in its "
            + "words; nor host-exec, nor work in a WSL distribution. A later "
            + "try that meets an end no waiting changes - that defect, ssh refusing the host's key or the host its login, the host's agent "
            + "ending before it served the work - ends the leg as that end always did, recorded as final with what ended it, never counted "
            + "as a time the host was lost. A command stopped while a leg waits to try its host again ends the wait at once, "
            + "with no try after it, the stop the leg's last try; its run there stays held until its hold ends, or until this machine next "
            + "asks that host a run of the same leg in the same copy, or one into the same room (below). Lost on every try, "
            + $"the leg is skipped-unavailable, every try said, and the run exits {HarnessExit.Incomplete} where nothing failed, though no other leg ran. Each try is on "
            + "the leg's line - 'lost the host twice (sync started-again, run reattached), its tries in ...' - beneath it in --json, as "
            + "outages: its stage (ask, sync, holder-sync, run, check, bring-back), its try, the wait before it (waitedSeconds), how it lost the "
            + "host, or what ended the work where it came to final (cause) and what it came to (lost, started, reattached, ended-meanwhile, started-again, started-again-after-restart, "
            + "gone-again, lost-again, final, spent, stopped) - and in the run's records as it is made, one line of JSON to a try, in "
            + "<run>/<leg>/outages.jsonl, which the run's closing lines ('outages of <leg>: ...') and --json (outageRecords) name on every "
            + "exit, for a leg stopped with no line too - as does the run's own record, run.jsonl, as its legs run, from each leg's first try "
            + "kept, and every ledger read back as the run saved it.",
            legs,
            StringComparison.Ordinal);
        Assert.Contains(
            "A leg's run on an ssh host - a build and its tests, a clean, a sweep, and its check before this machine's slot - is served there "
            + "by a keeper of its own, apart from the connection it was asked over, so a connection lost while it works ends nothing of it: the "
            + "host holds it for 330 seconds with the defaults, and stops it as any run whose machine has gone only once no machine has come "
            + "back for it within that time. The hold is this machine's to work out, from the host's own settings, so that it outlasts every "
            + "try: two keep-alives (keepAliveSeconds), for this machine may notice the loss that much after the host; the 45 seconds the "
            + "waits between tries add up to; and for each of the 3 tries the wake window (wakeWaitSeconds) and 3 connect timeouts "
            + "(connectTimeoutSeconds) - a pinned address, the name once its pin is dropped, and the name's own lookup. A command interrupted "
            + "or stopped here stops the run at once all the same: the stop is written to the run, then its input is ended, so the host's agent "
            + "ends whether or not the host answers - nothing here waits for the run's end, no try follows, and the host forgets the run once "
            + "its hold has passed. A run whose "
            + "dispatcher was killed is held, and stopped at once, said, before the next run this machine asks that host starts: one of the "
            + "same leg in the same copy, or one into the same room - the filesystem the leg's build fills there; one that has ended "
            + "meanwhile is passed over, and one whose stop the host cannot write ends the connection, the next try asking again. A held "
            + "run names the "
            + "process that asked it, and the host's survey names the runs it holds, so this machine names to the host those a process of "
            + "its own left as it ended, never another machine's; one left after a command's survey is named by the next command's. "
            + "Each agent that relays the run says first that it serves it, then how it found it, and relays each stream from the line this "
            + "machine last read, each of the run's lines framed by its length and the agent's name, so ssh's own words, which travel beside "
            + "the run's errors, are never taken for one, and each line reaches this machine once; this machine acknowledges the run's end once "
            + "it has read both "
            + "streams to it, and the host then forgets it. A Windows host's ssh server may end the keeper with its connection, so a run "
            + "there may be found gone and started again from its start rather than taken up.",
            legs,
            StringComparison.Ordinal);
        Assert.Contains(
            "A keeper that ends with no result while its run is relayed - killed, or stopped by the host - ends that connection there and "
            + "then, so the next try finds the run gone and starts it again; a run whose keeper wrote its result is read, after the host "
            + "restarted too, and never run again; and a keeper's own defect, recorded where its journal can still take it, or an end "
            + "it recorded that the host cannot read, is said as the run's end, never started again - one met once the run wrote its "
            + "result is said after that result, which is read, whether this machine relayed the run then or takes it up later; a "
            + "defect its journal cannot take is recorded nowhere, so a run that wrote its result is read as that result, and any "
            + "other is found gone and started again; a keeper whose record the host cannot read is never "
            + "taken for one that ended, nor "
            + "a run whose output it cannot read for one that ended with no result, so the connection ends and the next try finds how "
            + "the run stands; nor is an earlier run whose keeper's record or request the "
            + "host cannot read taken for one that is not there: the host reads each field that decides it alone, so one another build "
            + "wrote is judged as any other, and only a new run that a field it cannot read even so may concern is not started beside "
            + "it, the connection ending with which run, why and where its journal is - which may be removed once nothing of that run "
            + "runs - and the next try asks again. A run's journal the host cannot remove - a file of it held elsewhere - is kept and "
            + "said, with where it is and why, and the host removes it later, once nothing of that run runs: it never fails what the "
            + "host was doing. A run's journal is seen there whole or not at all: made under another name and moved into place with "
            + "what names its run, so a try that comes meanwhile never finds the run gone while it may yet start; one the host cannot "
            + "make ends the connection, the next try asking again. A keeper the host's journal cannot take up - its record or its "
            + "streams refused, or its journal removed once it read the run's request, which nothing makes again - ends as the host's "
            + "file failure (exit 15); one whose journal was removed before it read that request finds no run kept there and ends so "
            + "(exit 10); and one whose streams fail as it serves the run ends in its own; none is its own defect, nor recorded, so "
            + "the next try finds the run gone and starts it again - unless it then meets a defect as it ends, recorded as the run's end where its "
            + "journal can still take it, which is never started again - where it cannot, nothing is recorded, and the run is found "
            + "gone and started again. A keeper whose journal refuses the record of its run's stop records its own defect in that record's "
            + "place, where the journal takes that, so the run is said as that defect, never started again. A keeper that ends with no report "
            + "while the agent that started it relays it is said by that agent with how it ended - its exit code and the last line it "
            + "said, read off its own standard error, a failure its work raised said there last, in the code that failure comes to - so "
            + "the try is recorded with that cause, in outages.jsonl and the ledger, and the "
            + "leg's reason names it once the tries are spent. A keeper the host's agent started "
            + "that has not recorded itself yet is untold: a new run of its leg in its copy is not started beside it, nor is its run "
            + "found gone - the try ends as the host's, and is tried again - until it has recorded itself, or the agent that started "
            + "it has ended and nobody has written to the run's journal for its hold.",
            legs,
            StringComparison.Ordinal);

        // The exit codes, in the legs topic and the exit codes topic.
        Assert.Contains(
            $"{HarnessExit.Incomplete} legs: the legs that answered can run, and a host did not answer a command that runs legs: a leg's ssh "
            + "host was lost on every try, and nothing failed",
            legs,
            StringComparison.Ordinal);
        Assert.Contains(
            $"so it may have run only in part, which is never tried again {HarnessExit.FileFailed} host-exec: the host could not look at its copy of the tree, "
            + $"and nothing ran {HarnessExit.Refused} host-exec: a link leads that copy past a place the host cannot look in, and nothing ran host-exec otherwise returns",
            legs,
            StringComparison.Ordinal);
        Assert.Contains(
            $"{HarnessExit.HostUnavailable} when nothing ran there, or the command never reported how it finished, which is never tried again; "
            + $"or, with nothing run, {HarnessExit.FileFailed} where the host could not look at its copy of the tree and {HarnessExit.Refused} where a link leads the copy past a "
            + "place the host cannot look in. A leg's work on an ssh host is tried again when the host is lost under it, 5s after the try that lost it, and again 10s "
            + "after that one, and again 30s after that, and then the leg is skipped-unavailable ('help legs').",
            Prose.Words(HelpText.Of("exit-codes").StandardOutput),
            StringComparison.Ordinal);

        // The verdicts: the leg spent, and what a stop reaches of a held run.
        var verdicts = Prose.Words(HelpText.Of("verdicts").StandardOutput);

        Assert.Contains(
            $"exits {HarnessExit.Incomplete}, not 0, and names the legs that did not report. A leg whose work lost its ssh host, and lost it "
            + "again on every try made after it - 5s after the try that lost it, and again 10s after that one, and again 30s after that - is "
            + "skipped-unavailable, every try said ('help legs').",
            verdicts,
            StringComparison.Ordinal);
        Assert.Contains(
            $"A leg's run on an ssh host is held there apart from its connection ('help legs'): Ctrl+C and {RunStopService.CommandName} reach "
            + "it at once - and while its leg waits to try its lost host again, end that wait at once, the run left held there - while --now, "
            + "a second Ctrl+C or a kill leave it running there until its hold ends, or this machine's next run there of that leg in that "
            + "copy, or one into the same room, stops it.",
            verdicts,
            StringComparison.Ordinal);

        // The README and the architecture say the hold, the schedule, the clear after a restart and the orphan's stop.
        var readme = Prose.Document("README.md");

        Assert.Contains(
            "A leg's run on an ssh host is served there by a keeper of its own, apart from its connection, so losing the connection, ssh or "
            + "the machine ends nothing of it. The host holds it for 330 seconds with the default settings - two keep-alives, the 45 seconds "
            + "the waits between tries add up to, and for each of the three tries the wake window and three connect timeouts - and this "
            + "machine tries the host again 5 s after the try that lost it, and again 10 s after that one, and again 30 s after that: it takes the "
            + "run up where it was, reads its result "
            + "where it ended meanwhile, and starts it again where nothing of it runs, with the leg's build directory cleared first where the "
            + "host restarted under it.",
            readme,
            StringComparison.Ordinal);
        Assert.Contains(
            "Each of the run's lines comes framed by its length, so ssh's own words as a connection ends are never taken for one, and the "
            + "next try names the lines read whole.",
            readme,
            StringComparison.Ordinal);
        Assert.Contains(
            "A run whose keeper wrote its result is read, after a restart too, and never run again; one whose keeper ended with no result - "
            + "killed, or stopped by the host - is started again, the connection relaying it ended there and then; and a keeper's own defect, "
            + "recorded where its journal can still take it, or an end it recorded that the host cannot read, is said as the run's "
            + "end, never started again - one met once the run wrote its result is said after that result, which is read, whether "
            + "this machine relayed the run then or takes it up later; a defect its journal cannot take is recorded nowhere, so a run "
            + "that wrote its result is read as that result, and any other is found gone and started again; a keeper whose record the "
            + "host cannot read is never taken for one that ended, nor a run whose output it cannot read for one that ended with no "
            + "result, so the connection ends and the next try finds how the run stands; nor is "
            + "an earlier run whose keeper's record or request the host cannot read taken for one that is not there: the host reads each "
            + "field that decides it alone, so one another build wrote is judged as any other, and only a new run that a field it cannot "
            + "read even so may concern is not started beside it, the connection ending with which run, why and where its journal is - "
            + "which may be removed once nothing of that run runs - and the next try asks again. A run's journal the host cannot "
            + "remove - a file of it held elsewhere - is kept and said, with where it is and why, and the host removes it later, once "
            + "nothing of that run runs: it never fails what the host was doing. A run's journal is seen there whole or not at all: "
            + "made under another name and moved into place with what names its run, so a try that comes meanwhile never finds the run "
            + "gone while it may yet start; one the host cannot make ends the connection, the next try asking again. A keeper the "
            + "host's journal cannot take up - its record or its streams refused, or its journal removed once it read the run's "
            + "request, which nothing makes again - ends as the host's file failure (exit 15); one whose journal was removed before "
            + "it read that request finds no run kept there and ends so (exit 10); and one whose streams fail as it serves the run "
            + "ends in its own; none is its own defect, nor recorded, so the next try finds the run gone and starts it again - unless it then meets a "
            + "defect as it ends, recorded as the run's end where its journal can still take it, which is never started again - "
            + "where it cannot, nothing is recorded, and the run is found gone and started again. A keeper whose journal refuses the "
            + "record of its run's stop records its own defect in that record's place, where the journal takes that, so the run is "
            + "said as that defect, never started again. "
            + "A keeper that ends with no report while the agent that started it relays it is said by that agent "
            + "with how it ended - its exit code and the last line it said, read off its own standard error, a failure its work raised "
            + "said there last, in the code that failure comes to - so the try is recorded "
            + "with that cause, in outages.jsonl and the ledger, and the leg's reason names it once the tries are spent. A keeper the "
            + "host's agent started that has not recorded itself yet is untold: a new run of its "
            + "leg in its copy is not started beside it, nor is its run found gone - the try ends as the host's, and is tried again - "
            + "until it has recorded itself, or the agent that started it has ended and nobody has written to the run's journal for "
            + "its hold. "
            + "A try that found the run going on and handed on lines of it starts the waits "
            + "over; one that handed on nothing, or started the run again, waits the next wait, so a host that finds the run and cannot "
            + "relay it spends the tries. A run is started again at most three times in a stage, however the waits went: found gone once "
            + "more, the leg is unavailable.",
            readme,
            StringComparison.Ordinal);
        Assert.Contains(
            "A sync and a log brought back are made again whole the same way. So is what a host is asked before any leg's work there - which "
            + "shell answers, where its programs are, what its DssHarness says - with hosts lost at once waiting beside each other; but not a "
            + "host that never answers at first, which only its `wakeWaitSeconds` waits for, nor one lost while DssHarness was being installed "
            + "or updated there, which may go on there still. A build or a test that failed on its own is a result and is "
            + "never tried again; nor is the host's own DssHarness failing as a defect with no report - the runtime saying an exception "
            + "ended it after the agent's own started line, whatever the code, or, where the program there gave a code of its own (over "
            + $"ssh none above 128), anywhere, or exit {HarnessExit.InternalError} - which is said at once, in its words; nor `host-exec`.",
            readme,
            StringComparison.Ordinal);
        Assert.Contains(
            "A later try that meets an end no waiting changes - that defect, the host's key or the login refused - ends the leg as that "
            + "end always did, recorded `final` with what ended it, never counted as a time the host was lost.",
            readme,
            StringComparison.Ordinal);
        Assert.Contains(
            $"Lost on every try, the leg is `skipped-unavailable` and the run exits {HarnessExit.Incomplete}, though no other leg ran. Stopping the command still stops "
            + "the run at once - the stop is written to the run, then its input ended, so nothing waits on the host's answer and no try "
            + "follows - and a stop while the leg waits to try the host again ends that wait at once, leaving the run held there; a "
            + "run whose dispatcher was killed, or left so, stays held until the hold ends, or until this machine next asks that host a run "
            + "of the same leg in the same copy, or one into the same room - the filesystem the leg's build fills there. A host's restart is "
            + "told on every system, a Windows host's by its boot count; a Windows host's ssh server may end the keeper with the "
            + "connection, so the work there may be started again rather than taken up. Each try is said as it happens, on the leg's line, "
            + "in `--json` (`outages` beneath the leg, `outageRecords` beside the legs, and in the run's `run.jsonl` as its legs run) and in "
            + "`<run>/<leg>/outages.jsonl`, written as each try is made (`help legs`).",
            readme,
            StringComparison.Ordinal);

        var architecture = Prose.Document("docs", "architecture.md");

        // The protocol held runs came in, as the paragraph names it: every later protocol keeps them, so the paragraph's
        // number is never the one this build speaks.
        Assert.Contains(
            "**Held runs (protocol 19).** A leg's run on an ssh host - a build and its tests, a clean, a sweep, and "
            + "its check before this machine's slot - is held instead (`HostAgentRequest.HoldSeconds`)",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            "Each line of the run's journal is relayed framed (`HostAgentProtocol.Framed`: the agent's name and the line's length before it, "
            + "the agent's name after it), so the asker counts, and hands on as the run's, only the lines it unframes whole (`TryUnframe`): "
            + "a line a lost connection cut short, on either stream, and ssh's own words as it ends, which travel on standard error beside "
            + "the run's lines, glued onto a line cut short as often as not, are never counted nor shown - the cause of the host lost, and "
            + "the end of a run that never reported, quote standard error's with the agent's own words, never the run's lines "
            + "(`HostAgentProtocol.Unrelayed`) - so a `Resume` names the lines read whole, none passed over "
            + "and none read twice.",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            "A stop asked here is written to the run (`stop`), and the input then ended (`ChildLines.End`: the process runner closes a "
            + "child's input held open once the last line written before is), so a held run is stopped at once as one that is not held is, "
            + "and the relay ends as it reads the input's end: no wait here hangs on the host answering, the connection is never cut, and no "
            + "try follows a stop - a run found gone meanwhile is never started again.",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            "Otherwise the asker acknowledges the run's end (`ack`) once it has read both streams to it - the relayed line (`RelayedLine`) "
            + "and the completion line, in whichever order they come - exactly once: the mark that brings the second of them in claims the "
            + "acknowledgement in the same atomic transition of the run's one end state, which every taker goes through "
            + $"(`{nameof(HeldRunEnding)}`, a compare-and-set of one immutable value; a stop, or the keeper's defect, refuses an "
            + "acknowledgement not claimed yet), and the host then forgets it;",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            "and a relay whose keeper ended with no report it may read as the run's result ends its connection there and then, saying "
            + "so - with how the keeper ended where the agent relaying it started it: its exit code and the last line it said, which that "
            + "agent reads off the keeper's own standard error for as long as it runs (`IDetachedProcessLauncher.StartSelf`, "
            + "`DetachedProcess`), the keeper saying there all it says while its console is not the run's (`HostKeeperStart.Said`), and "
            + "what ended it said there last as its failure line, in the code the one reader of an end gives it - never the command "
            + "line's own handler's 1 with a stack frame for its last line (`HostKeeperStart.RunAsync`) - so "
            + "the asker's try is recorded with that cause - and the asker's next try finds the run gone and starts it again:",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            "A keeper asked for a run this host does not keep is refused and writes nothing under `host-runs/<nonce>`: an end is recorded "
            + "only into a run's journal that is kept, never beginning one (`HostRunJournal.RecordEnd`), and a journal left naming no run "
            + "- removed as the end was recorded, or only in part - is removed by the next sweep (`HostRunJournal.NamesNoRun`).",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            "Each record of a run's journal is read one of three ways - read, not there, or there and unreadable, with why "
            + "(`HostRunRecord`) - so a record that cannot be read is never taken for one that is not there: an end recorded that cannot "
            + "be read is the run's defect, said with why, never its report read as its result nor a run gone to start again; a keeper's "
            + "record, or the record of the agent preparing the run and starting its keeper, that cannot be read answers nothing of the "
            + "run - the connection asking ends, saying why "
            + "(`HostHeldRuns.JournalFailedAsync`), never the run answered gone and started a second time - and so does a stream of the run's "
            + "that cannot be read, relayed or read for its report as a run whose keeper has ended is settled (`HostHeldRuns.NextOf`), "
            + "never taken for no report: the next try takes the run up again. The journal is every build's on the host account, so what "
            + "any agent decides of a run by it - the keeper's process, stamp and boot, the agent's process and stamp, the end's defect and "
            + "whether it came after the run's report, and the request's hold, copy, leg, room and asker - is read field by field, each alone, by one reader (`HostRunJournal.Fields`), "
            + "whatever else a build wrote beside it, and a journal another build began is judged as any other; the keeper alone reads its "
            + "run's request whole, to run it. An earlier run's keeper's record, or a field of its request, that cannot be read even so, "
            + "where whether a new run stops it first turns on it, refuses the new run - and only a run it may concern: each rule is told "
            + "no by any field it reads that says another, a request whose copy reads as another none of a run in this one whatever its "
            + "leg, and untold only where nothing read tells no (`HostHeldRuns.StopOf`) - every earlier run decided before any is stopped, "
            + "the connection ending with which run, why and where its journal is, which may be removed once nothing of that run runs, the "
            + "new run's journal removed (`HostHeldRuns.Stoppable`) - never a run started beside one that may still run in its copy; and the "
            + "sweep removes a journal on a definite answer alone, leaving one whose keeper's or agent's record, or whose request naming its "
            + "hold, cannot be read - each said, once nothing else keeps it, with why, where it is and that it may be removed once nothing "
            + "of that run runs, as a warning of the host's agent (`HostHeldRuns.Unjudged`): a keeper's record past its hold, since within "
            + "it the journal is kept whatever its keeper. The sweep reads a run's hold alone from its request (`HostRunJournal.Hold`), "
            + "whatever else of it this build reads, so a journal another build began is removed once its hold has passed as any other is; "
            + "one whose hold still cannot be read is kept - a hold taken for none would remove an ended run's result inside its hold - and "
            + "said so. Every removal of a journal - a run forgotten, refused or left before it started, one not held once served, the "
            + "sweep's - goes through one owner (`HostHeldRuns.RemoveJournal`): one that cannot be removed whole, a file of it held "
            + "elsewhere, is kept, what was removed before staying removed, said as a warning of the host's agent with where it is and "
            + "why, and removed by a later sweep once nothing of that run runs - never a defect of what the agent was doing, which goes "
            + "on as it would have.",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            "A sync, a holder's sync and a log brought back are made again whole (`HostOutages.StageAsync`): their requests are many and "
            + "short, so one that came to no report carries how it ended and what ended it (`HostOutages.NoReport`, `HostOutages.Unreported`, "
            + "`HostWorkUnreportedException`) - a lost one is made again once the transport that asked it settles it - waits, through a "
            + "`Resume`, until the host says nothing of it runs - before its next request, one transport for every try of a stage; and a "
            + "later try that meets an end no waiting changes ends the stage as that end always did, recorded `final` with what ended it, "
            + "as a run's is.",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            "and nothing is started or taken up for a machine that has stopped or gone, nor an earlier run stopped for it (`StopLeftAsync` "
            + "looks before each stop); a held run's journal is begun, with the agent preparing it recorded (`HostRunJournal.Begin`), "
            + "before any wait - the sweep's the first - so a `Resume` that comes meanwhile waits for that agent until it records the "
            + "keeper it starts, and a leg is never run by two keepers in one copy. Each file of a journal has one writer: the keeper "
            + "alone records itself (`HostHeldRuns.Keep`), and the agent that began the journal its own record, kept as long as the "
            + "journal is - with the keeper it starts: that it starts one, before the keeper's process is started, and the keeper's "
            + "process, stamp and boot once it is (`HostRunJournal.RecordStart`). Every reader - the survey's held runs, the stop of an "
            + "earlier run, a `Resume`, the relay and the sweep - reads a run's keeper from one owner (`HostHeldRuns.KeeperOf`): its own "
            + "record, else that agent's, the agent judged ended before what it recorded is read. A keeper recorded as starting and not "
            + "by itself yet is untold: a new run of its leg in its copy is refused as the host's file failure - tried again, exit 21 "
            + "once the tries are spent - and a `Resume` answered so too, never gone, nor a wait on the agent that started it, until "
            + "the keeper records itself, or that agent has ended and nobody has written to the journal for its hold, when the sweep "
            + "removes it. A record written late never makes a journal again (`IFileSystem.WriteAtomicIntoExisting`), so a keeper "
            + "whose journal went before it took its run up runs nothing; a keeper whose journal cannot take its record or open its "
            + "streams ends as the host's file failure, never its defect, so the run is found gone and started again - but where its "
            + "way out then meets a defect, recorded crashed where its journal can still take it, the run's end, never started again "
            + "- else nothing is recorded, and the run is found gone and started again (`HostAgentService.KeepAsync`); a run whose "
            + "keeper ended before it recorded itself, or whose agent ended before it started one, is settled as any whose keeper "
            + "ended, its defect read where its keeper recorded one as it ended; and the sweep removes at once the journal of an "
            + "agent that ended before it started any keeper. An agent serving a run that is not held records that it serves it "
            + "(`HostHeldRuns.Serving`, `HostRunJournal.BeginServed`), so a `Resume` that comes meanwhile waits for it, removes the "
            + "record as it ends, and sweeps as a relay does once it has said it serves the run: the record an agent killed outright "
            + "left goes with the next run served on that host, held or not, however long ago it was left. Journals the sweep cannot "
            + "list are said, none removed, and the next sweep looks again; a way to them, or to one of them, past a place the walk "
            + "cannot see past is never taken for one that cannot be listed, read or removed, but raised, naming the place "
            + "(`HostHeldRuns.Listed`, `SweepAsync`, `Removing`), so the run served ends refused (13). A journal is seen whole or not "
            + "at all: made under a name no reader nor the "
            + "sweep takes for a run's - its nonce, its agent's process id, stamp and boot, and `.begun` - the agent's record first, then "
            + "the request and "
            + "the streams, and moved into place at once (`HostRunJournal.Made`, for a run not held too), so none is ever seen without what "
            + "names its run, nor a `Resume` answered gone in between; one that cannot be made ends the connection as the host's file "
            + "failure, tried again, and what was made of it is removed - as it is where the agent's stop ends a wait for a holder as "
            + "it is made - of a record's put in place or its move - the stop raised (`HostHeldRuns.Begin`), or, for a held run's, "
            + "where the machine that asked stops the run or "
            + "leaves meanwhile, which ends that wait as it ends every later wait of the relay, said as a run that machine stopped or "
            + "left before it was started (`HostHeldRuns.RelayAsync`) - or, where that cannot be removed, said and left to the sweep, "
            + "which removes a journal begun once the agent that began it has ended - that agent named whole, as a keeper's record names a "
            + "keeper (`HostRunProcess`), so a later process given its id, or one of another boot, keeps nothing (`HostRunJournal.Begun`); "
            + "and a run another agent "
            + "began meanwhile is a run kept already, refused.",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            "its keeper's defect, recorded whole - the exception's every line, one no catch took on any thread among them "
            + "(`HostHeldRuns.RecordsDefects`), one met as its console was put back or the run's streams let go of, however its serving "
            + "ended - its run answered, stopped, or its journal failing, where that journal can still take the record, else nothing "
            + "is recorded: a run that answered and recorded no stop is its completion line; a stopped one, and any other, is found gone "
            + "and started again - but where a "
            + "defect stands recorded already, the first a keeper "
            + "records being its run's end, never written over (`HostAgentService.KeepAsync`, `HostRunRecorder`; a failure is that defect "
            + "where it, read over all raised together, means a defect's code (70) - a defect, or a failure of the keeper's own raised "
            + "in that code, a request it cannot read among them, `KnownCauses.Meaning`, recorded as it is met, by its serving before "
            + "its way out runs or by its way out, beside a place too; the end whole recorded, once the way out is done, where it "
            + "means that code and no defect stands recorded - a defect's record refused as it was met among it - in the words the "
            + "keeper ends in, "
            + $"`{nameof(HostRunRecorder)}.{nameof(HostRunRecorder.RecordsAsItsDefect)}`; any other - a stop, a file failure of its "
            + "journal or its streams, a place - records nothing: met on the way out it leaves the run's end as its completion line, or "
            + "what ended its serving, says it, and met serving the run it ends the keeper in its own code, the run found gone and "
            + "started again; a place the walk cannot see past, or a defect, met "
            + "as such a defect is recorded is raised beside the defect, never in its place, `HostRunRecorder.Crash`), a request the "
            + "keeper could not read, and whatever ended the keeper before it took its "
            + "run up, from its process's first step: its session not begun, its services not built, the session refusing it in its own "
            + "words, or its exit code where it said nothing (`HostKeeperStart`, a place or a defect met as its failure is recorded raised beside "
            + "that failure, never in its place, an exit code of a defect's (70) raised as the defect it is) - and said by its first line,",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            "ended too, where that defect was recorded once the run's own completion line stood in its journal and no abandonment before "
            + "it (`HostRunEnd.AfterItsReport`, judged by its one recorder, `HostRunRecorder`, by what the keeper knows - its completion "
            + "line written and flushed, no abandonment recorded - never by reading the journal back): its report relayed as an ended "
            + "run's is",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            "A stop whose abandonment the run's journal cannot take, or whose record meets a defect as it is made, is never read as the "
            + "run's result, the run stopped all the same: the keeper records its defect in its place, told with the record's failure, "
            + "where the journal can take that, and ends on the run's path in the code they come to (16 for a file failure alone, 13 "
            + "where a place is met by either record and no defect, 70 where a defect was met, a place beside it too) - any other as that defect (70) only by its last resort - writing no completion line "
            + "(`HostRunRecorder.Abandon`, `Gone.Unrecorded`) but the record's failure on the run's error stream, in the words the one "
            + "reader of an end gives it (`KnownCauses.Words`, `Gone.LineOf`), by whichever path it ends "
            + "(`HostAgentProtocol.UnrecordedStopLine`)",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            "every other end - a key not the one known, a login refused, a bound the person set, and, for every request alike, the host's own "
            + "DssHarness failing as a defect with no report, the runtime saying an exception ended it (`DotNetStackParser.EndedTheProcess`) "
            + "after the agent's own started line whatever the code - read by the reader of the connection's lines as they arrive "
            + "(`HostAgentStart`), never searched for in the stream's kept end, which past its length holds nothing of that line - or, "
            + "where the program there gave a code of its own "
            + "(`HostOutages.GaveItsOwnCode`: over ssh none above 128, which an `ssh` here a signal ended has as well), anywhere, or exit "
            + $"{HarnessExit.InternalError}, which running it again only meets again - is as it "
            + "was, carrying what ended it, "
            + "classified and said in its own words (`HostCallEnd.Ended.Cause`)), the schedule",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            "A later try that meets an end no waiting changes ends the run as that end always did, recorded `final` with what ended it "
            + "(`HostOutageTries.Final`), never counted as a time the host was lost (`HostOutage.LostTheHost`).",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            "a try that took the same run up - found it going on or ended - and handed on new lines of it, or its end, starts the waits "
            + "over, for as long as the run brings itself on, which its own end bounds, so a connection that comes and goes is followed for "
            + "as long as the run lasts, while one that handed on nothing - whatever it found - and one that started it again do not, so a "
            + "host that finds the run and cannot relay it spends the schedule. How many times a run is started again is counted for the "
            + "whole stage apart from the waits, and never started over (`HostOutageTries.TryStartAgain`): a run is started again at most "
            + "three times in a stage - as many times as the schedule waits - and a try that finds it gone once more ends the leg "
            + "unavailable, recorded `gone-again` (`HostOutageTries.GoneAgain`).",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            "How a run whose keeper no longer runs ended is read one way, by a relay as its keeper ends and by an agent asked to take it up "
            + "alike (`HostHeldRuns.SettledAsync`): ended, where its completion line was written and its keeper recorded neither an "
            + "abandonment nor a defect - on whichever boot, so a result is never run again after a restart;",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            "A machine that starts a new run of a leg while an earlier run of that leg is held in the same copy is the one that left it, so "
            + "the earlier run is stopped at once, and said so (`HostHeldRuns.StopLeftAsync`). So is a run of another leg, or in another "
            + "copy, that the machine names as left by a process of its own that has ended, where it was asked into the same room - the "
            + "filesystem the new run's build directory is on (`HostAgentRequest.Room`, `HostPlaces.RoomOf`, the one reading of a place a "
            + "request names on the host). Each earlier run is decided before any is stopped, and one whose journal has gone by its stop "
            + "has ended meanwhile - removed by the agent that saw it end, or the sweep - and is passed over, never a defect; a stop that "
            + "cannot be written for anything else ends the connection as the host's file failure, which the machine tries again as a "
            + "lost one (`HostHeldRuns.StoppedAsync`).",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            "Which boot a host is on is what the system says (`IMachineBoot`, the one reading): Linux's boot id, macOS's boot session and "
            + "Windows' boot count (`BootId`, `MachineBoot.WindowsBootKey`), so a restart is told on each alike, and a run gone after one "
            + "has its build directory cleared on each.",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            "A stop that comes while a try waits ends the wait at once - `Retrying.RunAsync` waits on the stop's token - and no try is made "
            + "after it: it is recorded as the stage's last try, `stopped`, numbered as the try it stopped, its wait as far as it went "
            + "(`HostOutageTries.Stopped`),",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            "Each try's stage and what it came to are written as their words through one table (`HostOutageWords`), read back "
            + "from it alone, a word it does not hold refused naming those it does, and listed by the help from it; and a try read back from a ledger is held to "
            + "the kinds of try a stage makes (`HostOutage.Problem`: numbered from 1, a cause where it came to `lost`, "
            + "`lost-again` or `final`, none where it came to `gone-again`, `spent` or `stopped`), refused naming the leg before anything "
            + "counts it.",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            "A ledger read back holds each record to the members it must have - a try's stage, number and end, a kept record's "
            + "leg and file, a set-up's leg and name, a phase's name, and of each record another owner keeps beneath a leg's line "
            + "(a compiler, a build's space, an arm's hold, a shard and the rest) every member every release that wrote the record "
            + "wrote, each record's remarks naming the others and what each is read as where it is left out - every member "
            + "declared never null to a value, and every list to items that are not null (`LedgerDocument.Read`, `NonNullLists`): "
            + "one left out, or null, is refused, saying where in the document it was wanted, never read as the first stage or "
            + "end there is, nor as nothing.",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            "(`Schedule`: waits of 5 s, 10 s and 30 s, each taken after the try before it, so the tries come 5, 15 and 45 s after the "
            + "loss, through `Retrying`, with no setting of its own; said by one wording of them, `Chained`)",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            "A clean on an ssh host is held as any leg's run there, but keeps no run directory of records, so its tries are on its line "
            + "alone, with no `outages.jsonl`.",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            "pieces that could not be removed once it is there said beside it and cleared by the next carrying of it (`PiecesPlaced.LeftAside`), "
            + "never a file that was not placed - so a pull lists it as brought back and a carry goes on -,",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            "and what a carry that stopped part way had written is taken back (`SyncService.TakeBackAsync`) - a file counted as one that may be "
            + "there before the one request that can put it in place, and uncounted only where what ended that request proves nothing was put "
            + "there (`SyncPieces.PutNothing`: the landing refused it, it arrived otherwise than it was sent, or the host never served the "
            + "request), so one whose answer was lost, whatever a later try of it came to, is taken back too, or named as one that may be there - as one that is there, what it holds "
            + "untold, where a file stood in its place before the carry; a file is said to be there only where its removal was not asked, or "
            + "what it ended with proves it was not made (`SyncPieces.RemovedNothing`) - the host refused it, or never served it: told by the "
            + "request, not sent as the wait for an earlier one ended first or ended before its agent started (`HostOutages.NeverServed`), never "
            + "by what its end is called - and one whose removal may have been made, its answer lost or its output read here no more, is said to "
            + "be one that may have been removed, each such file of them; what the copy holds of the run is "
            + "asked once before the first write (`ISyncTransport.ReadHeldAsync`, `held`), and a file there holding the same is left, neither "
            + "sent nor counted as this carry's, so a carry made again and stopped never takes back part of what an earlier one landed, and "
            + "\"That run has nothing there\" is said only where nothing of the run is left there, else each file that stood there and was not "
            + "written over is named and the run "
            + "said to be there in part - or not there as it was kept, where one holds something else than the run kept, named so: which do "
            + "is told by content, each kept file that has one there hashed here before the first write, never by how many of the run's "
            + "names stand there; one never compared - the carry ended first, or the kept file could not be read here - is named as not "
            + "compared, never left to read as alike, and the run is then not told to be there as it was kept; where the carry ended once it had "
            + "asked a copy anything - whether it is one to carry into, which names it takes for one, whether it can hold each, what it holds - "
            + "and before that copy said what it holds of the run, at that copy's question or another's, or between them (the holds on the "
            + "copies, a stop before its files), by any end but a refusal, which says what it refused - a host lost, a stop, a file there that "
            + "could not be read, a defect of this tool's, raised as it is once they are named - every file of the run is named as "
            + "untold there, once, at the command's one end (`SyncService.SayUntold`, the copies asked kept by `SyncService.CarryQuestions`, "
            + "a copy whose host answered that it is not there told by that answer), but never in a dry run, which "
            + "carries nothing, as none is named where the carry ended before it asked that copy anything; past that, nothing is said only where the carry had put nothing there and was told that either none of the run "
            + "stands there or every file of it does as it was kept; and a second interrupt, which ends the process with nothing more taken back, first names each "
            + "file the copy may then hold of what the carry wrote (`LeftByAHardStop`, told by `SyncService.CarryAsync` from the request that can "
            + "put a file in place until it is seen removed) and, beside any such, each file of the run that stood there before it and was not "
            + "written over, with what was told of it, in the words the carry itself says them -, each under the one rule of "
            + "a clean-up after a stop (`SyncPieces.CleanUpUnder`): never cut short by the stop that ended the carrying, which is what it "
            + "answers, but by one that comes while it waits for the host; the removals asked in one request, and one the host did not answer, or that such a stop "
            + "ended, leaves each file it had not answered and every one after them named as stayed, none asked again (`SyncPieces.Unanswered`) - one that came to "
            + "no report, told by what raised it (`HostOutages.UnreportedIn`), never by its code, which a host that answered in a shape "
            + "this build cannot read ends in too, whose files after the one it ended at are still asked - so a host lost "
            + "under a carry is waited for once, never once a file, and a stopped carrying's pieces that stayed are said by the same "
            + "reading of what ended their removal (`SyncPieces.WhyStayed`).",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            "A request carrying what no request of its kind does - every member belongs to the kinds named for it: what to look for "
            + "and where to measure the room to an `Info`; a hold of the host awake to a `Hold`; the command that keeps the host "
            + "awake, with its environment and directories, to a `Run` or a `Hold`; the directory, the command, its run and that "
            + "run's priority, its shards and slots, a WSL leg's drive, admission and distributions, a hold, and a build directory "
            + "cleared first, to a `Run`; a held run's asker, room and runs left to a held run; the run taken up and the lines read "
            + "of it to a `Resume`; a beat to a `Run` or a `Resume`, the only kinds whose asker writes one, and by default to no "
            + "other; and a nonce to any but a `Resume`, which names its run by the run it takes up - or a count of lines read "
            + "below none is refused where the agent reads it (`HostAgentRequest.Problem`), never ignored.",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            "`outageRecords` beside the legs, a leg once, its first record standing (`LegOutageRecords`, the one keeping of them for a "
            + "run's ledger, a flow step's and a saved one read back)",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            "Tries that came to no answer - the schedule spent, or a stop - end through one owner for a held run and a stage alike "
            + "(`HostOutageTries.Unanswered`): it records the last try, says a stop that came in a wait, and gives what the work ends with.",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            "The tries are made for the work they try - a stage made whole again (`HostStage`) or a held run (`HeldRunPlan`) - so the "
            + "host their ends name, the work and a held run's hold are that work's, given once (`HostOutageTries.Of`).",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            "A run's own record, kept as its legs run, names each leg's file from its first try kept (`ILegRunWatch.OutagesKept`, "
            + "`RunLog`); and a saved ledger read back names each as the run did "
            + "(`LedgerDocument.Report`, the one reader of that shape).",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            "With the defaults (keep-alive 30, connect 25, wake 0) it is 330 seconds, where a run that is not held is stopped two to two and "
            + "a half minutes after its last beat.",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            "A run found gone after its host restarted (`GoneAfterRestart`) is asked again with the leg's build directory cleared first "
            + "(`HostOutages.ClearsTheBuild`: a run's stage alone, never a check, which builds nothing), said on the console and recorded as "
            + "`started-again-after-restart`;",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            "and every arm of the leg with it; or its ssh host was lost under its work on every try | warning |",
            architecture,
            StringComparison.Ordinal);
    }

    /// <summary>
    /// The legs topic says that, for a host whose name is looked up here, no address its name resolved to is named,
    /// wherever ssh names one - and where the name is looked up again, and how far that reaches.
    /// </summary>
    [Fact]
    public async Task LegsTopic_SaysNoAddressAHostsNameResolvedToIsNamed()
    {
        var result = HelpText.Of("legs");
        var text = Prose.Words(result.StandardOutput);

        Assert.Contains(
            "For a host whose name is looked up here, no reason, relayed line or document names an address the name resolved "
            + "to: wherever ssh, or a program there, names one as a word, it reads as the address declared.",
            text,
            StringComparison.Ordinal);
        Assert.Contains(
            "The name is looked up again, afresh, before every call that lets ssh look it up itself - one never pinned, though "
            + "not through a ProxyJump or a ProxyCommand, or once its pin is dropped - so an address it has moved to is withheld "
            + "too, wherever this machine's own lookup finds it as well.",
            text,
            StringComparison.Ordinal);
    }

    /// <summary>
    /// The legs topic, the README and the architecture document say that a host's copy's own marker names the tree of the
    /// machine it is a copy of, and that a sync from another tree - a separate clone - is refused naming that tree, with the
    /// setting that keeps the clone a copy of its own: the rule a consumer's two runs into one copy needed.
    /// </summary>
    [Fact]
    public void TheLegsTopic_SaysASyncFromAnotherTreeIsRefusedItsCopy()
    {
        Assert.Contains(
            "A copy's own marker says which tree of which machine it is a copy of: a sync from another tree - a separate clone of the "
                + "repository, its own main checkout, names the main checkout's copy - is refused (13), naming that tree, and "
                + "REPOSITORY_PATH in the clone's item for the host keeps a copy of its own. A copy whose marker names no tree, as a release "
                + "before trees were recorded left it, or a tree of this machine seen to be gone, becomes the syncing tree's, said.",
            Prose.Words(HelpText.Of("legs").StandardOutput),
            StringComparison.Ordinal);
        Assert.Contains(
            "A run, test or build whose legs reach a host says, before anything syncs and whether or not --legs named them, each leg and "
                + "where it works: a host's leg the tree here and the copy on that host it syncs to, as 'legs' says the copy's place, one "
                + "here the tree it works in; --json carries them as copies beside the legs.",
            Prose.Words(HelpText.Of("legs").StandardOutput),
            StringComparison.Ordinal);
        Assert.Contains(
            $"every sync into a host's copy reads that before it plans anything (`{nameof(HostCopyRecord)}.{nameof(HostCopyRecord.Marked)}`, the "
                + "rule the claim records by, read from the copy)",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
        Assert.Contains(
            "a copy whose marker names another tree - a separate clone's sync into the main checkout's - is refused, naming that tree",
            Prose.Document("README.md"),
            StringComparison.Ordinal);
        Assert.Contains(
            "A `run`, `test` or `build` whose legs reach a host says, before anything syncs and whether or not `--legs` named them, "
                + "each leg and where it works: a host's leg the tree here and the copy on that host it syncs to, as `legs` says the "
                + "copy's place; `--json` carries them as `copies` beside the legs.",
            Prose.Document("README.md"),
            StringComparison.Ordinal);
        Assert.Contains(
            $"said by `{nameof(LegRunService)}.CopiesOf` through the ledger (`{nameof(LegLedger)}.{nameof(LegLedger.Copies)}`), whether "
                + "or not `--legs` named them, and carried in `--json` as `copies` beside the legs on every exit that placed a leg",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// The legs topic, the README and the architecture document say that one checkout synced into a host's copy from Windows
    /// and from its WSL is one tree, told by which it is and never by its spelling, through WSL's mount of the drive, and
    /// one machine, told by its MachineGuid, which WSL asks it for through its interop, and never by a name.
    /// </summary>
    [Fact]
    public void TheLegsTopic_SaysOneCheckoutSyncedFromWindowsAndFromItsWslIsOneTree()
    {
        Assert.Contains(
            "A tree is told by which it is, never by its spelling: one checkout synced from Windows and from its WSL - "
                + @"D:\work\repo and /mnt/d/work/repo - is one tree, WSL's mount of the drive telling its place on Windows, and one machine, "
                + "told by that machine's own MachineGuid, which WSL asks it for through its interop (powershell.exe), never by a name: a "
                + "wsl.conf hostname splits nothing. Where WSL cannot ask it, the tree is its own system's; where Windows cannot read its own "
                + "MachineGuid, the tree is recorded under the machine's name, saying why - a name WSL never records for it; either way a copy "
                + "the other marked is refused it, saying why. The record of which hosts hold a copy of which worktree tells its trees so too: a worktree's "
                + "copy synced from Windows is its own to a sync from its WSL, and the other way round.",
            Prose.Words(HelpText.Of("legs").StandardOutput),
            StringComparison.Ordinal);
        Assert.Contains(
            $"A tree is told by which it is, never by its spelling (`{nameof(CopiedFrom)}.{nameof(CopiedFrom.Identity)}`)",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
        Assert.Contains(
            $"The two are one machine, told by what tells a machine from every other, never by a name (`{nameof(TreeMachines)}`)",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
        Assert.Contains(
            $"The record of copies tells its trees by which each is too, as the marker does (`{nameof(HostCopyRecord)}.{nameof(HostCopyRecord.SameTree)}`, "
                + $"over `{nameof(HostCopyEntry)}.{nameof(HostCopyEntry.Identity)}`: two whole paths of this system by where each leads",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
        Assert.Contains(
            "a place by a drive letter that stands for another place is keyed as that place, on Windows and on its WSL alike, by the rule a "
                + $"hold of it is spelt by (`{nameof(TreeMachines)}.{nameof(TreeMachines.ByItsLetter)}`), so one checkout spelt `S:\\repo` and "
                + "`D:\\work\\repo` is one tree, a letter that cannot be told leaving it as spelt - never recorded so, for a release before "
                + "this one compares what is recorded as it is spelt)",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
        Assert.Contains(
            "is refused, naming that tree, while one checkout synced from Windows and from its WSL is one tree of one machine, told by its "
                + "MachineGuid and never by a name;",
            Prose.Document("README.md"),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// The legs topic, the README and the architecture document say that a sync holds the place of a copy in the record of the
    /// system whose files the copy lies on, as that system spells it - from Windows, a copy in a WSL distribution's files in
    /// the record that distribution keeps, asked through wsl.exe - so Windows and its WSL meet, and that where that record
    /// cannot be named the write is refused (13), naming the copy and why, with nothing changed.
    /// </summary>
    [Fact]
    public void TheLegsTopic_SaysACopysPlaceIsHeldInTheRecordOfTheSystemWhoseFilesItLiesOn()
    {
        Assert.Contains(
            "A copy's place is held in the record of the system whose files it lies on, as that system spells it: from Windows, a copy "
                + @"under \\wsl$ or \\wsl.localhost in the record its WSL distribution keeps, which wsl.exe asks the distribution where its "
                + "user's records live and which machine-id names it - as a program wsl.exe starts there is given them, no shell's start-up "
                + "file read; from WSL, a copy in the mount of a Windows drive in the record its Windows machine keeps - so Windows and its "
                + "WSL holding one copy meet, and one reached through a junction, a link, a short name or a drive letter standing for a folder or a share is the copy it leads to, to both. Where that record cannot be named - from Windows, the distribution cannot be reached, or "
                + "tells no machine-id or home, or not where the copy leads; from WSL, what is mounted cannot be read, or not told which place of Windows it is "
                + "(a virtiofs mount, or a drive letter or a short name not told), or Windows cannot be asked through interop, tells no identifier or directory, or keeps that directory on no drive mounted there - the "
                + $"write is refused ({HarnessExit.Refused}), naming the copy and why, and nothing is changed; a run's take of such a "
                + "copy is refused alike.",
            Prose.Words(HelpText.Of("legs").StandardOutput),
            StringComparison.Ordinal);
        Assert.Contains(
            "its place held in the record of the system whose files the copy lies on, as that system spells it - from Windows a copy "
                + "under `\\\\wsl$` or `\\\\wsl.localhost` in the record its WSL distribution keeps, asked through `wsl.exe` where that "
                + "user's records live and which machine-id names it, from WSL a copy in the mount of a Windows drive in the record its "
                + "Windows machine keeps - so Windows and its WSL holding one copy meet, one reached through a junction, a link, a short name "
                + "or a drive letter standing for a folder or a share being the copy it leads to, and refused (13) naming the copy and why, nothing "
                + "changed, where that record cannot be named;",
            Prose.Document("README.md"),
            StringComparison.Ordinal);
        Assert.Contains(
            "Each copy's place is held in the record of the system whose files it lies on, spelt as that system spells it, and said "
                + $"back as this one does (`{nameof(TreeMachines)}.{nameof(TreeMachines.PlaceOf)}`, `{nameof(PlaceRecord)}`)",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
        Assert.Contains(
            $"distribution keeps, which that distribution is asked through `wsl.exe` - argument lists, no shell - where its user's records "
                + $"live and which machine-id names it (`{nameof(WslHost)}`), as the harness there reads them - the files a Linux system "
                + "keeps its machine-id in read in the one order both read (`HostPlatform.LinuxMachineIdFiles`);",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
        Assert.Contains(
            "A place is told and recorded by where it leads, never as asked, since the system that reads the record cannot follow the "
                + "other's links: a junction, a link, a short name, or a drive letter `subst` put over a folder or mapped to a share "
                + "(`TreeMachines.Led`, the run lock's key of a tree too) is followed by Windows, and a link in a distribution by the distribution "
                + "itself, asked by `readlink -f` - what is not there yet spelt as asked only where `test` shows its first name missing - "
                + "and, for one leading back to a drive of Windows, its table of mounts "
                + $"(`{nameof(WslHost)}.{nameof(WslHost.PlaceAsync)}`)",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
        Assert.Contains(
            "A letter a distribution mounts is read by the same rule (`TreeMachines.ByWhatLettersStandFor`), from what Windows tells of its "
                + $"letters in the one ask of it (`{nameof(WindowsHostTold)}.{nameof(WindowsHostTold.Letters)}`), the way to the folder it stands for "
                + "walked through the mount of that folder's drive: a letter Windows names nothing for, or a folder on a drive mounted nowhere there, is "
                + "untold. Where this user may not open a directory above the folder a letter stands for, the folder is the one the letter "
                + "was told to stand for, since the letter opens it, and the names below it are as they were walked through the letter.",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
        Assert.Contains(
            "A Windows short name is one place with its long one on both: Windows tells a folder a letter stands for by its long names in that "
                + $"one ask (`{nameof(ToldLetters)}`); under a mount of Windows files, told by the kind of its file system "
                + "(`IHeldNative.IsOnAWindowsMount`), a name spelled as a short one is walked as the name its directory lists for that very "
                + "entry (`HeldDirectory.KeptNameOf`), itself where the listing holds it; and a mount that names its folder by one is walked "
                + "through a mount above it that names none (`TreeMachines.ByLongNames`) - one whose long name is told by none of these is untold.",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
        Assert.Contains(
            "Where that record cannot be named - from Windows, the distribution cannot be reached, or tells no machine-id or home, or not "
                + "where the place leads; from WSL, the mounts cannot be read, or do not say which place of Windows the mount holding the copy is "
                + $"(`{nameof(WindowsMountTable)}.{nameof(WindowsMountTable.OnWindows)}`: a `virtiofs` mount, a place WSL 1 mounts twice, a line "
                + "that does not read), or Windows cannot be asked through interop, does not tell what the mount's drive letter stands for, tells no "
                + "identifier or directory, or keeps that directory on no drive the distribution mounts - what holds or asks of the place, "
                + "a run's take of the copy's own lock among them, is refused, 13, naming the copy and why, with nothing changed (`RunLock.PlaceOf`). Where the "
                + "copy's way cannot be walked to tell which system's files it lies on, that is said alike, naming the copy, in the code of what "
                + "the walk met - 16, or 13 for a place it could not see past or a way that leads nowhere - never held as it is "
                + "spelt, which the other system's hold would not meet, nor let out bare.",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// The legs topic, the README and the architecture document say that the sync command holds each host's copy it writes
    /// as a run's legs do, and that one a run works in, or another sync writes, is refused naming its holder.
    /// </summary>
    [Fact]
    public void TheLegsTopic_SaysTheSyncCommandHoldsEachCopyItWrites()
    {
        Assert.Contains(
            "The sync command holds each copy it writes as a run's legs hold it, before any host is written, until it ends: one a run "
                + "works in, or another sync writes, is refused (13), naming its holder, and nothing is changed; a dry run takes nothing "
                + "and exits so too. Each write into a copy holds the copy's place for as long as it writes: a worktree's deletion holding "
                + $"that place refuses the write ({HarnessExit.Refused}) part way through the sync, naming the "
                + "deletion; what it wrote before stays, and a dry run, which writes nothing, cannot see it. Where the disk has no room to "
                + "record the place and nothing holds it, the write goes on unheld, warned.",
            Prose.Words(HelpText.Of("legs").StandardOutput),
            StringComparison.Ordinal);
        Assert.Contains(
            "each write into a copy holds its place as it writes, so a worktree's deletion holding it refuses the sync (13) part way, "
                + "naming the deletion, what was written before staying and no dry run seeing it, and on a disk with no room to record the "
                + "place, where nothing holds it, the write goes on unheld, warned;",
            Prose.Document("README.md"),
            StringComparison.Ordinal);
        Assert.Contains(
            $"the copy taken whole (`{nameof(LegCopies)}.{nameof(LegCopies.Whole)}`), in the one record of holds on hosts' copies",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
        Assert.Contains(
            "a copy a run works in, or another sync writes, is refused (13), naming its holder, nothing changed, for the sync holds each copy it writes as a run's legs do, its place held in the record of the system whose files the copy lies on,",
            Prose.Document("README.md"),
            StringComparison.Ordinal);
    }
}
