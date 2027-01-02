using System.Globalization;
using System.Reflection;
using System.Text.RegularExpressions;
using DssHarness.Core.Processes;

namespace DssHarness.Tests;

/// <summary>
/// What the workflow that runs this suite on every runner says of how it shares the suite out: nothing here runs it, so
/// what it says is what a test of it can hold.
/// </summary>
public sealed class TestMatrixTests
{
    /// <summary>
    /// Every shard of a run runs what the run's one deal handed it: the deal job, which every test job needs, deals
    /// every runner's shards before any starts and gives each runner's matrix in its output, and a shard reads its tests from
    /// that deal, never from a dealing or a listing of its own. A shard that deals itself reads whichever times another
    /// shard of the same run has just saved, so two shards of one runner dealt from different numbers run a class
    /// twice, or never, while the check goes green, and a failed shard run again deals itself anew. It names them by one
    /// kind of filter, for the suite runs nothing of two, and through a file, for Windows takes no command line of more
    /// than 32,767 characters.
    /// </summary>
    [Fact]
    public void EveryShard_RunsWhatTheRunsOneDealHandedIt()
    {
        var deal = WorkflowFiles.Job("test.yml", "deal");
        var test = WorkflowFiles.Job("test.yml", WorkflowFiles.Shards);

        Assert.Contains("matrices: ${{ steps.deal.outputs.matrices }}", deal);
        Assert.Contains("echo \"matrices={$matrices}\" >> \"$GITHUB_OUTPUT\"", WorkflowFiles.StepNamed("test.yml", "Deal"));

        // The deal reaches each shard as the artifact the deal job hands on, read before the suite runs.
        Assert.Contains("name: test-deal", WorkflowFiles.StepNamed("test.yml", "Hand on the deal"));
        Assert.Contains("name: test-deal", test);

        var shard = WorkflowFiles.StepNamed("test.yml", "Test");

        Assert.All(shard, line => Assert.Contains(line, test));
        Assert.Contains("\"@$filters\"", shard);
        Assert.DoesNotContain(shard, line => line.Contains("--filter-class", StringComparison.Ordinal));
        Assert.Contains("RUNS_ON: ${{ matrix.os }}", shard);
        Assert.Contains("SHARD: ${{ matrix.shard }}", shard);
        Assert.Contains("sed 's/^/--filter-method /' \"$deal/shards/$RUNS_ON/$SHARD.txt\" > \"$filters\"", shard);
        Assert.DoesNotContain(test, line => line.Contains("--xunit-list", StringComparison.Ordinal) || line.Contains("--list-tests", StringComparison.Ordinal) || line.Contains("-automated", StringComparison.Ordinal));
    }

    /// <summary>
    /// The packages of the samples go to the shard that runs them, told by the names of its tests: each test that runs a
    /// sample has such a name, or its shard would fetch them itself in every run.
    /// </summary>
    [Fact]
    public void TheShardOfTheSamples_IsToldByTheirTestsNames()
    {
        var step = string.Join('\n', WorkflowFiles.StepNamed("test.yml", "The samples' rows"));
        var said = Regex.Match(step, "grep -E '(?<pattern>[^']+)'").Groups["pattern"].Value;
        var samples = typeof(ShardsEndToEndTests).GetMethods()
            .Where(method => method.GetCustomAttributes<InlineDataAttribute>().ToList() is { Count: > 0 } rows && rows.TrueForAll(row => row.Data[0] is string sample && Samples.Contains(sample))).ToList();

        Assert.Equal(Samples, samples.SelectMany(method => method.GetCustomAttributes<InlineDataAttribute>()).Select(row => (string)row.Data[0]!).Distinct().Order(StringComparer.Ordinal));
        Assert.All(samples, method => Assert.Matches(said, $"{method.DeclaringType!.FullName}.{method.Name}"));
        Assert.Matches(said, $"{typeof(ShardsEndToEndTests).FullName}.*");
        Assert.DoesNotMatch(said, $"{typeof(ShardsEndToEndTests).FullName}.{nameof(ShardsEndToEndTests.VitestsShards_AreItsRunThatWasNotSplit)}");
    }

    /// <summary>The samples, by their directories.</summary>
    private static IReadOnlyList<string> Samples { get; } =
    [
        .. Assembly.GetExecutingAssembly().GetManifestResourceNames().Select(name => name.Replace('\\', '/').Split('/')).Where(parts => parts is ["side-by-side", _, _, ..]).Select(parts => parts[1])
            .Distinct().Order(StringComparer.Ordinal),
    ];

    /// <summary>
    /// The suite is dealt to these six runners, each system on x86_64 and on arm64, and the repository holds a file of times
    /// for each and for no other: a runner whose label has no file is dealt by counts, and a heavy shard of it runs past its
    /// limit. macOS on Intel is macOS 15, for GitHub loses the machines of its macOS 26 image on Intel in the middle of a job.
    /// </summary>
    [Fact]
    public void TheSuite_IsDealtToEverySystemOnBothProcessors_EachRunnerWithItsTimes()
    {
        var runners = Runners();

        Assert.Equal(
            [
                "ubuntu-latest: Linux x86_64",
                "ubuntu-24.04-arm: Linux arm64",
                "windows-latest: Windows x86_64",
                "windows-11-vs2026-arm: Windows arm64",
                "macos-15-intel: macOS x86_64",
                "macos-latest: macOS arm64",
            ],
            runners.Select(line => $"{line.Split(' ')[0]}: {line.Split("# ")[1]}"));
        Assert.Equal(
            runners.Select(line => $"{line.Split(' ')[0]}.txt").Order(StringComparer.Ordinal),
            Directory.GetFiles(Path.Combine(Prose.RepositoryRoot(), ".github", "test-times")).Select(file => Path.GetFileName(file)).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// The solution is built once a runner, by that runner's build job: one for every runner the suite is dealt to and for no
    /// other, each with a test job beside it that runs the same steps as every other. The deal waits for the build it lists the
    /// suite of alone, and a runner's shards for the deal and their own runner's build: one that waited for all would start with
    /// the slowest. A shard that built for itself would spend on every machine what one spends, and a runner dealt to and built on
    /// by none would have shards with nothing to run.
    /// </summary>
    [Fact]
    public void EachRunnersBuild_IsMadeOnce_AndTakenByItsShardsAndTheDeal()
    {
        const string Taken = "uses: ./.github/actions/take-test-build";
        var build = WorkflowFiles.Job("test.yml", WorkflowFiles.Build);
        var deal = WorkflowFiles.Job("test.yml", "deal");
        var test = WorkflowFiles.Job("test.yml", WorkflowFiles.Shards);

        var jobs = WorkflowFiles.Lines("test.yml").SkipWhile(line => line != "jobs:").Where(line => Regex.IsMatch(line, "^  [^ #].*:$")).Select(line => line.Trim().TrimEnd(':')).ToList();
        var systems = jobs.Where(job => job.StartsWith("build-", StringComparison.Ordinal)).Select(job => job["build-".Length..]).ToList();

        Assert.Equal(jobs.Order(StringComparer.Ordinal), systems.SelectMany(system => new[] { "build-" + system, "test-" + system }).Concat(["deal", "times"]).Order(StringComparer.Ordinal));
        Assert.Equal((WorkflowFiles.Build, WorkflowFiles.Shards), ("build-" + systems[0], "test-" + systems[0]));
        Assert.Equal(Runners().Count, systems.Count);

        foreach (var (system, runner) in systems.Zip(Runners().Select(line => line.Split(' ')[0])))
        {
            var (builds, tests) = (WorkflowFiles.Job("test.yml", "build-" + system), WorkflowFiles.Job("test.yml", "test-" + system));

            Assert.Contains($"os: [{runner}]", builds);
            Assert.DoesNotContain(builds, line => line.StartsWith("needs:", StringComparison.Ordinal));
            Assert.Contains($"needs: [deal, build-{system}]", tests);
            Assert.Contains($"matrix: ${{{{ fromJSON(needs.deal.outputs.matrices)['{runner}'] }}}}", tests);
            Assert.All([builds, tests], job => Assert.Contains("runs-on: ${{ matrix.os }}", job));
            Assert.Contains("fail-fast: false", tests);
            Assert.Contains(system == systems[0] ? "steps: &build-steps" : "steps: *build-steps", builds);
            Assert.Contains(system == systems[0] ? "steps: &test-steps" : "steps: *test-steps", tests);
        }

        Assert.Contains("needs: " + WorkflowFiles.Build, deal);

        Assert.Equal("run: dotnet build DssHarness.slnx --configuration Release --no-restore", Assert.Single(WorkflowFiles.Lines("test.yml"), line => line.Contains("dotnet build", StringComparison.Ordinal)).Trim());
        Assert.Contains("run: dotnet build DssHarness.slnx --configuration Release --no-restore", build);
        // A shard restores nothing of the solution's: of the samples alone, in the one step that keeps their packages.
        Assert.All(test.Where(line => line.Contains("dotnet restore", StringComparison.Ordinal)), line => Assert.Contains(line, WorkflowFiles.StepNamed("test.yml", "The samples' packages")));

        Assert.Equal([Taken, "with:", "os: ubuntu-latest"], deal.SkipWhile(line => line != Taken).Take(3));
        Assert.Equal([Taken, "with:", "os: ${{ matrix.os }}"], test.SkipWhile(line => line != Taken).Take(3));
        Assert.Contains("name: test-build-${{ matrix.os }}", WorkflowFiles.StepNamed("test.yml", "Hand on the build"));
        Assert.Contains("name: test-build-${{ inputs.os }}", WorkflowFiles.StepNamed("take-test-build.yml", "Download the build"));
    }

    /// <summary>
    /// Each artifact a job of the suite's takes is taken by the one action that tries again where the network failed it, and by
    /// nothing else: GitHub's own ends at the first request that finds no connection, and a shard with it, its tests never run.
    /// The three tries ask alike, each later one only where the one before failed, and by a pattern: by a name, one the run does
    /// not hold fails GitHub's action as a lost connection does, and would be asked for three times. The last one's failure is the job's.
    /// </summary>
    [Fact]
    public void EachArtifact_IsTakenByTheOneActionThatTriesAgain()
    {
        const string Action = "take-artifact.yml";
        const string Taken = "uses: ./.github/actions/take-artifact";
        const string Failed = "outcome == 'failure'";

        Assert.DoesNotContain(WorkflowFiles.Lines("test.yml").Concat(WorkflowFiles.Lines("take-test-build.yml")), line => line.Contains("actions/download-artifact", StringComparison.Ordinal));
        Assert.Contains(Taken, WorkflowFiles.StepNamed("take-test-build.yml", "Download the build"));
        Assert.Equal([Taken, "with:", "name: test-deal"], WorkflowFiles.Job("test.yml", WorkflowFiles.Shards).SkipWhile(line => line != Taken).Take(3));

        // A job has this repository's actions only where it checks it out first.
        var times = WorkflowFiles.Job("test.yml", "times");
        Assert.Equal(["name: test-deal", "pattern: test-report-*"], times.Index().Where(line => line.Item == Taken).Select(line => times[line.Index + 2]));
        Assert.Contains(times.TakeWhile(line => line != Taken), line => line.StartsWith("uses: actions/checkout@", StringComparison.Ordinal));

        var tries = new[] { "First try", "Second try", "Third try" }.Select(name => WorkflowFiles.StepNamed(Action, name)).ToList();
        var asked = tries[0].SkipWhile(line => !line.StartsWith("uses: actions/download-artifact@", StringComparison.Ordinal)).ToList();

        Assert.Contains("pattern: ${{ inputs.name || inputs.pattern }}", asked);
        Assert.DoesNotContain(asked, line => line.StartsWith("name:", StringComparison.Ordinal));
        Assert.All(tries, one => Assert.Equal(asked, one.SkipWhile(line => !line.StartsWith("uses:", StringComparison.Ordinal))));

        Assert.Equal([true, true, false], tries.Select(one => one.Contains("continue-on-error: true")));
        Assert.Contains("id: first", tries[0]);
        Assert.Contains("id: second", tries[1]);
        Assert.DoesNotContain(tries[0], line => line.StartsWith("if:", StringComparison.Ordinal));
        Assert.All(new[] { "Wait before the second", "Second try" }, name => Assert.Contains($"if: steps.first.{Failed}", WorkflowFiles.StepNamed(Action, name)));
        Assert.All(new[] { "Wait before the third", "Third try" }, name => Assert.Contains($"if: steps.second.{Failed}", WorkflowFiles.StepNamed(Action, name)));
        Assert.Contains("if: inputs.name != ''", WorkflowFiles.StepNamed(Action, "Say what is missing"));
    }

    /// <summary>
    /// Each artifact a job of the suite's hands on is handed on by the one action that tries again where GitHub did not take it, and by nothing
    /// else: a moment without a connection fails GitHub's own, and with it a job whose work is done. The two tries ask alike, over what an earlier
    /// attempt of the run handed on, and run whatever became of the job, as the caller asked; the second runs only where the first failed, and its
    /// failure is the job's, for the times job reads every shard's report.
    /// </summary>
    [Fact]
    public void EachArtifact_IsHandedOnByTheOneActionThatTriesAgain()
    {
        const string Action = "hand-on-artifact.yml";
        const string Failed = "if: always() && steps.first.outcome == 'failure'";

        Assert.DoesNotContain(WorkflowFiles.Lines("test.yml"), line => line.Contains("actions/upload-artifact", StringComparison.Ordinal));

        foreach (var (step, given) in new (string Step, string[] Given)[]
        {
            ("Hand on the build", ["name: test-build-${{ matrix.os }}", "path: ${{ runner.temp }}/test-build", "compression-level: 0"]),
            ("Hand on the deal", ["name: test-deal", "path: ${{ runner.temp }}/test-deal"]),
            ("Hand on the report", ["name: test-report-${{ matrix.os }}-${{ matrix.shard }}", "path: ${{ runner.temp }}/test-report/${{ matrix.os }}-${{ matrix.shard }}.xml", "if-no-files-found: ignore"]),
            ("Hand on the times", ["name: test-times", "path: ${{ runner.temp }}/test-times"]),
        })
        {
            Assert.Equal(["uses: ./.github/actions/hand-on-artifact", "with:", .. given], Lines("test.yml", step).SkipWhile(line => !line.StartsWith("uses:", StringComparison.Ordinal)));
        }

        Assert.Contains("if: always()", WorkflowFiles.StepNamed("test.yml", "Hand on the report"));

        var (first, second) = (Lines(Action, "First try"), Lines(Action, "Second try"));
        var asked = first.SkipWhile(line => !line.StartsWith("uses: actions/upload-artifact@", StringComparison.Ordinal)).ToList();

        Assert.Equal(
            ["with:", "name: ${{ inputs.name }}", "path: ${{ inputs.path }}", "if-no-files-found: ${{ inputs.if-no-files-found }}", "compression-level: ${{ inputs.compression-level }}", "overwrite: true"],
            asked.Skip(1));
        Assert.Equal(["- name: First try", "id: first", "if: always()", "continue-on-error: true", .. asked], first);
        Assert.Equal(["- name: Second try", Failed, .. asked], second);
        Assert.Contains(Failed, WorkflowFiles.StepNamed(Action, "Wait before the second"));
        Assert.Equal(["default: error", "default: \"6\""], WorkflowFiles.Lines(Action).Select(line => line.Trim()).Where(line => line.StartsWith("default:", StringComparison.Ordinal)));

        static IReadOnlyList<string> Lines(string workflow, string step) => [.. WorkflowFiles.StepNamed(workflow, step).Where(line => line.Length > 0)];
    }

    /// <summary>An artifact asked for by its name that the run does not hold fails the job at once, by that name, and one that is there does not.</summary>
    [Fact]
    public async Task AnArtifactTheRunDoesNotHold_FailsByItsName()
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.Skip("A bash of Windows may be another system's.");
            return;
        }

        using var temp = new TempDirectory();
        temp.WriteFile("taken/build.tar.gz", "of the build");
        Directory.CreateDirectory(temp.Combine("empty"));

        Assert.Equal(0, (await TakeAsync("taken")).ExitCode);

        foreach (var none in new[] { "empty", "never made" })
        {
            var missing = await TakeAsync(none);

            Assert.Equal(1, missing.ExitCode);
            Assert.StartsWith("::error::This run holds no artifact 'test-deal': ", missing.StandardOutput, StringComparison.Ordinal);
        }

        Task<ProcessResult> TakeAsync(string into)
            => RunAsync(temp, "Say what is missing", shards: 1, workflow: "take-artifact.yml", more: [("NAME", "test-deal"), ("TAKEN", temp.Combine(into))]);
    }

    /// <summary>
    /// What the build job packs is, where a job takes it, what was built: the suite and the CLI under <c>build/</c> of another
    /// checkout, each file's contents and its mode, by which a program starts; what the restore wrote of each project beside
    /// them; and, where NuGet keeps the machine's packages, each the restore names, less the archive it was unpacked from. What
    /// else was built, and what other packages the machine keeps, is left behind.
    /// </summary>
    [Fact]
    public async Task TheBuildPacked_IsTakenInAnotherCheckout_EachProgramStillOne()
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.Skip("A file of Windows has no mode to keep, and a bash there may be another system's.");
            return;
        }

        const UnixFileMode Program = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
        const UnixFileMode Plain = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        using var built = new TempDirectory();
        using var taken = new TempDirectory();
        (string Path, UnixFileMode Mode)[] files =
        [
            ("build/bin/DssHarness.Cli/release/DssHarness.Cli", Program),
            ("build/bin/DssHarness.Cli/release/DssHarness.Cli.dll", Plain),
            ("build/bin/dss-harness-test/release/dss-harness-test", Program),
            ("build/bin/dss-harness-test/release/en/Some.resources.dll", Plain),
            ("build/obj/App/App.csproj.nuget.dgspec.json", Plain),
            ("build/obj/App/App.csproj.nuget.g.props", Plain),
            ("build/obj/App/project.assets.json", Plain),
            ("home/.nuget/packages/acme/1.0.0/acme.1.0.0.nupkg.sha512", Plain),
            ("home/.nuget/packages/acme/1.0.0/lib/net10.0/Acme.dll", Plain),
        ];
        string[] left =
        [
            "build/obj/left.txt",
            "build/obj/App/release/App.dll",
            "home/.nuget/packages/acme/1.0.0/acme.1.0.0.nupkg",
            "home/.nuget/packages/acme/2.0.0/acme.2.0.0.nupkg.sha512",
        ];

        foreach (var (path, mode) in files.Concat(left.Select(path => (path, Plain))))
        {
            File.SetUnixFileMode(built.WriteFile(path, "of " + path), mode);
        }

        // The restore's cache names each package file it expects: one of the machine's packages, and one of a folder of the image's own.
        const string Cache = "build/obj/App/project.nuget.cache";
        var cache = $"{{\n  \"success\": true,\n  \"expectedPackageFiles\": [\n    \"{built.Combine("home", ".nuget", "packages", "acme", "1.0.0", "acme.1.0.0.nupkg.sha512")}\",\n    \"/image/packages/other/3.0.0/other.3.0.0.nupkg.sha512\"\n  ]\n}}\n";
        File.SetUnixFileMode(built.WriteFile(Cache, cache), Plain);

        var packed = await RunAsync(built, "Pack the build", shards: 1);
        Assert.True(packed.ExitCode == 0, packed.StandardOutput + packed.StandardError);

        Directory.CreateDirectory(taken.Combine("runner", "test-build"));
        foreach (var archive in Directory.GetFiles(built.Combine("runner", "test-build")))
        {
            File.Copy(archive, taken.Combine("runner", "test-build", Path.GetFileName(archive)));
        }

        var unpacked = await RunAsync(taken, "Unpack the build", shards: 1, workflow: "take-test-build.yml");
        Assert.True(unpacked.ExitCode == 0, unpacked.StandardOutput + unpacked.StandardError);

        Assert.Equal(
            files.Select(file => (file.Path, "of " + file.Path, file.Mode)).Append((Cache, cache, Plain)).OrderBy(file => file.Item1, StringComparer.Ordinal),
            new[] { "build", "home" }.SelectMany(folder => Directory.GetFiles(taken.Combine(folder), "*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0 }))
                .Select(file => (Path.GetRelativePath(taken.Path, file), File.ReadAllText(file), ModeOf(file)))
                .OrderBy(file => file.Item1, StringComparer.Ordinal));

        static UnixFileMode ModeOf(string file) => OperatingSystem.IsWindows() ? UnixFileMode.None : File.GetUnixFileMode(file);
    }

    /// <summary>
    /// The suite names the CLI it runs by where it lies from the suite itself, never by where the two were built: a
    /// runner's shards run what its build job built, and a runner image may keep its checkouts elsewhere than the one before it.
    /// </summary>
    [Fact]
    public void TheSuite_NamesTheCliByWhereItLiesFromItself()
    {
        var recorded = Assert.Single(typeof(TestMatrixTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>(), said => said.Key == "DssHarnessCliPath").Value!;

        Assert.False(Path.IsPathRooted(recorded), recorded);
        Assert.Equal(Path.GetFullPath(recorded, AppContext.BaseDirectory), CliRunner.BuiltAssemblyPath);
    }

    /// <summary>The two macOS runners ask for 44 shards at most between them: the organisation's other repositories have the rest of the machines GitHub runs at once.</summary>
    [Fact]
    public void TheMacOSRunners_AskForFortyFourShardsAtMost()
        => Assert.InRange(
            Runners().Where(line => line.StartsWith("macos-", StringComparison.Ordinal)).Sum(line => int.Parse(line.Split(' ')[1], CultureInfo.InvariantCulture)),
            2,
            44);

    /// <summary>The lines of the Deal step's <c>RUNNERS</c>: a runner's label, its shards, and after a <c>#</c> what it is.</summary>
    private static IReadOnlyList<string> Runners()
        => [.. WorkflowFiles.StepNamed("test.yml", "Deal")
            .SkipWhile(line => line != "RUNNERS: |")
            .Skip(1)
            .TakeWhile(line => line != "run: |")];

    /// <summary>
    /// The times a deal weighs are read once a run, by the deal alone, and kept once, by the job after every shard -
    /// whether the shards passed or not - under the key the next run's deal restores by: no shard reads or writes them,
    /// so no shard of a run is dealt from a file another shard of it wrote.
    /// </summary>
    [Fact]
    public void OnlyTheDealReadsTheTimes_AndOnlyTheJobAfterTheShardsKeepsThem()
    {
        const string Key = "key: test-seconds-${{ github.run_id }}-${{ github.run_attempt }}";
        var lines = WorkflowFiles.Lines("test.yml").Select(line => line.Trim()).ToList();
        var deal = WorkflowFiles.Job("test.yml", "deal");
        var times = WorkflowFiles.Job("test.yml", "times");

        Assert.Contains(Assert.Single(lines, line => line.Contains("actions/cache/restore@", StringComparison.Ordinal)), deal);
        Assert.Contains(Assert.Single(lines, line => line.Contains("actions/cache/save@", StringComparison.Ordinal)), times);
        Assert.Contains(Key, deal);
        Assert.Contains("restore-keys: test-seconds-", deal);
        Assert.Contains(Key, times);
        Assert.Contains($"needs: [deal, {string.Join(", ", WorkflowFiles.Lines("test.yml").Where(line => line.StartsWith("  test-", StringComparison.Ordinal)).Select(line => line.Trim().TrimEnd(':')))}]", times);
        Assert.Contains("if: always() && needs.deal.result == 'success'", times);
    }

    /// <summary>
    /// A test the deal would leave out, or deal twice, fails the run rather than pass unrun: the deal holds the suite's
    /// two listings - its classes, and its tests by name - to one set of classes, and each runner's shards to every method
    /// of every class once, each shard one at least, and ends the job, saying why, where any of them does not hold.
    /// </summary>
    [Fact]
    public void ATestTheDealWouldLeaveOut_FailsTheRun()
    {
        var deal = WorkflowFiles.StepNamed("test.yml", "Deal").ToList();

        foreach (var check in new[]
        {
            "if ! cmp -s - \"$deal/listed.txt\" <<< \"$named\"; then",
            "if [ ! -s \"$deal/shards/$os/$shard.txt\" ]; then",
            "{ print }' \"$deal/methods.txt\" - | LC_ALL=C sort | cmp -s - <(cut -d ' ' -f 2 \"$deal/methods.txt\" | LC_ALL=C sort); then",
        })
        {
            var at = deal.IndexOf(check);

            Assert.True(at >= 0, $"The deal does not check: {check}");
            Assert.StartsWith("echo \"::error::", deal[at + 1], StringComparison.Ordinal);
            Assert.Equal("exit 1", deal[at + 2]);
        }
    }

    /// <summary>
    /// The deal, run as the job runs it over a suite of five classes: by the times the last run kept; by the repository's own
    /// where that run kept none; and by the tests each class holds where the repository has no file, or one nobody can read.
    /// A line of the repository's that is no seconds and a class, or names a class that is gone, ends no deal, and a class it does not
    /// name weighs its tests at what a test it times took. A deal always holds every class once: a class of one method is dealt whole, however
    /// heavy it is.
    /// </summary>
    /// <param name="kept">The times the last run kept, a line each.</param>
    /// <param name="held">The times the repository holds, a line each; null for no file.</param>
    /// <param name="by">What the deal says it dealt by.</param>
    /// <param name="first">The classes of the first shard.</param>
    /// <param name="second">The classes of the second.</param>
    [Theory]
    [InlineData("", null, "the tests each class holds", "Suite.Many", "Suite.Few Suite.One Suite.Outer+Inner Suite.Two")]
    [InlineData("", "1.0 Suite.Many|90 Suite.One|2.5 Suite.Two|1 Suite.Few|1 Suite.Outer+Inner", "the times the repository holds", "Suite.One", "Suite.Few Suite.Many Suite.Outer+Inner Suite.Two")]
    [InlineData("", "?? Suite.One|<<<<<<< ours|90|Suite.One|9e9 Suite.One|-5 Suite.Two|", "the tests each class holds", "Suite.Many", "Suite.Few Suite.One Suite.Outer+Inner Suite.Two")]
    [InlineData("", "900 Suite.Gone|40 Suite.One|no line of it|2 Suite.Few", "the times the repository holds", "Suite.Many", "Suite.Few Suite.One Suite.Outer+Inner Suite.Two")]
    [InlineData("90 Suite.Two|1 Suite.Many|1 Suite.One|1 Suite.Few|1 Suite.Outer+Inner", "90 Suite.One", "the times the last run kept", "Suite.Two", "Suite.Few Suite.Many Suite.One Suite.Outer+Inner")]
    public async Task TheDeal_IsByTheTimesKept_ThenTheRepositorys_ThenTheTestsHeld(string kept, string? held, string by, string first, string second)
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "The deal runs on Linux.");

        using var temp = new TempDirectory();
        Suite(temp, ["Few.A", "One.A", "Outer+Inner.A", "Two.A", .. Enumerable.Range(1, 9).Select(at => $"Many.Holds(at: {at})")]);

        if (kept.Length > 0)
        {
            temp.WriteFile("runner/test-times/ubuntu-latest.txt", kept.Replace('|', '\n') + "\n");
        }

        if (held is not null)
        {
            temp.WriteFile(".github/test-times/ubuntu-latest.txt", held.Replace('|', '\n') + "\n");
        }

        var ran = await RunAsync(temp, "Deal", shards: 2);

        Assert.True(ran.ExitCode == 0, ran.StandardOutput + ran.StandardError);
        Assert.Contains($"ubuntu-latest: 5 test classes, 0 of them cut by their methods, in 2 shards, dealt by {by}.", ran.StandardOutput, StringComparison.Ordinal);
        Assert.Equal(first.Split(' ').Select(name => name + ".*"), Shard(temp, 1));
        Assert.Equal(second.Split(' ').Select(name => name + ".*"), Shard(temp, 2));

        // The runner's own matrix, by its label: what its test job runs by.
        Assert.Equal(
            "matrices={\"ubuntu-latest\":{\"include\":[{\"os\":\"ubuntu-latest\",\"shard\":1,\"shards\":2},{\"os\":\"ubuntu-latest\",\"shard\":2,\"shards\":2}]}}\n",
            File.ReadAllText(temp.Combine("output")));
    }

    /// <summary>Each runner has a matrix of its own shards alone, under its own label, for its test job takes that one and no other.</summary>
    [Fact]
    public async Task EachRunner_IsDealtAMatrixOfItsOwn()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "The deal runs on Linux.");

        using var temp = new TempDirectory();
        Suite(temp, ["One.A", "Two.A", "Three.A"]);

        var ran = await RunAsync(temp, "Deal", shards: 2, more: [("RUNNERS", "ubuntu-latest 2  # Linux\nmacos-latest 1  # macOS\n")]);

        Assert.True(ran.ExitCode == 0, ran.StandardOutput + ran.StandardError);
        Assert.Equal(
            "matrices={\"ubuntu-latest\":{\"include\":[{\"os\":\"ubuntu-latest\",\"shard\":1,\"shards\":2},{\"os\":\"ubuntu-latest\",\"shard\":2,\"shards\":2}]},"
                + "\"macos-latest\":{\"include\":[{\"os\":\"macos-latest\",\"shard\":1,\"shards\":1}]}}\n",
            File.ReadAllText(temp.Combine("output")));
    }

    /// <summary>
    /// A class heavier than a fourth of an even shard is dealt by its methods, in pieces no heavier: each method of it to one
    /// shard, once, whole with its cases - one the times do not name, one a nested class holds, one the class takes from
    /// another and lists as its own -, while a method the times name and the suite lists no more is dealt to none, and
    /// every other class is dealt whole. A method alone heavier than a piece is a piece.
    /// </summary>
    [Fact]
    public async Task AClassTooHeavyForAShard_IsDealtByItsMethods_EachOnce()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "The deal runs on Linux.");

        using var temp = new TempDirectory();
        string[] methods = ["Suite.Heavy.A", "Suite.Heavy.B", "Suite.Heavy.C", "Suite.Heavy.Came", "Suite.Heavy.FromItsBase", "Suite.Heavy+Nested.D", "Suite.Heavy+Nested.E"];
        Suite(temp, ["Heavy.A(at: 1)", "Heavy.A(at: 2)", "Heavy.B", "Heavy.C", "Heavy.Came", "Heavy.FromItsBase", "Heavy+Nested.D", "Heavy+Nested.E", "Light.A", "Light.B", "Lighter.A"]);
        temp.WriteFile(
            "runner/test-times/ubuntu-latest.txt",
            """
            100 Suite.Heavy
            60 Suite.Heavy.A
            20 Suite.Heavy.B
            10 Suite.Heavy.C
            10 Suite.Heavy.Gone
            40 Suite.Heavy+Nested
            20 Suite.Heavy+Nested.D
            20 Suite.Heavy+Nested.E
            5 Suite.Light
            5 Suite.Lighter

            """.ReplaceLineEndings("\n"));

        var ran = await RunAsync(temp, "Deal", shards: 2);

        Assert.True(ran.ExitCode == 0, ran.StandardOutput + ran.StandardError);
        Assert.Contains("ubuntu-latest: 4 test classes, 2 of them cut by their methods, in 2 shards", ran.StandardOutput, StringComparison.Ordinal);

        var dealt = Shard(temp, 1).Concat(Shard(temp, 2)).Order(StringComparer.Ordinal);
        Assert.Equal(methods.Concat(["Suite.Light.*", "Suite.Lighter.*"]).Order(StringComparer.Ordinal), dealt);
        Assert.Equal(1, Enumerable.Range(1, 2).Count(shard => Shard(temp, shard).Contains("Suite.Heavy.A")));
        Assert.DoesNotContain("Suite.Heavy.A", Shard(temp, Shard(temp, 1).Contains("Suite.Heavy.B") ? 1 : 2));
    }

    /// <summary>
    /// A shard runs the pieces of one class one after the other, so none takes a second while another has none, though it be the
    /// lightest: they are dealt apart as far as there are shards, and evenly past that.
    /// </summary>
    /// <param name="shards">How many shards there are.</param>
    /// <param name="held">How many of the class's four methods each holds, fewest first.</param>
    [Theory]
    [InlineData(2, "2 2")]
    [InlineData(4, "1 1 1 1")]
    [InlineData(5, "0 1 1 1 1")]
    public async Task ThePiecesOfAClass_AreDealtApart(int shards, string held)
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "The deal runs on Linux.");

        using var temp = new TempDirectory();
        Suite(temp, ["Heavy.A", "Heavy.B", "Heavy.C", "Heavy.D", .. Enumerable.Range(1, 5).Select(at => $"Whole{at.ToString(CultureInfo.InvariantCulture)}.A")]);
        temp.WriteFile(
            "runner/test-times/ubuntu-latest.txt",
            "80 Suite.Heavy\n20 Suite.Heavy.A\n20 Suite.Heavy.B\n20 Suite.Heavy.C\n20 Suite.Heavy.D\n60 Suite.Whole1\n60 Suite.Whole2\n60 Suite.Whole3\n1 Suite.Whole4\n1 Suite.Whole5\n");

        var ran = await RunAsync(temp, "Deal", shards);

        Assert.True(ran.ExitCode == 0, ran.StandardOutput + ran.StandardError);
        Assert.Equal(held, string.Join(' ', Enumerable.Range(1, shards).Select(shard => Shard(temp, shard).Count(name => name.StartsWith("Suite.Heavy.", StringComparison.Ordinal))).Order()));
    }

    /// <summary>
    /// A class that runs with nothing beside it holds its shard three times as long as one that others run beside, and
    /// is dealt as one that heavy.
    /// </summary>
    [Fact]
    public async Task AClassThatRunsAlone_WeighsThreeTimesItsSeconds()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "The deal runs on Linux.");

        using var temp = new TempDirectory();
        Suite(temp, ["Alone.A", "Few.A", "Many.A", "Two.A"]);
        temp.WriteFile(".github/tests-alone.txt", "Suite.Alone\nSuite.Gone\n");
        temp.WriteFile("runner/test-times/ubuntu-latest.txt", "20 Suite.Alone\n30 Suite.Few\n25 Suite.Many\n24 Suite.Two\n");

        var ran = await RunAsync(temp, "Deal", shards: 2);

        Assert.True(ran.ExitCode == 0, ran.StandardOutput + ran.StandardError);
        Assert.Equal(["Suite.Alone.*"], Shard(temp, 1));
        Assert.Equal(["Suite.Few.*", "Suite.Many.*", "Suite.Two.*"], Shard(temp, 2));
    }

    /// <summary>
    /// A class whose tests share what the first of them makes is dealt whole to one shard, though it is heavier than a piece, and by
    /// the weight it has: another as heavy that shares nothing is cut.
    /// </summary>
    [Fact]
    public async Task AClassWhoseTestsShareWhatTheFirstMakes_IsNeverCut()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "The deal runs on Linux.");

        using var temp = new TempDirectory();
        Suite(temp, ["Cut.A", "Cut.B", "Few.A", "Shared.A", "Shared.B", "Shared.C"]);
        temp.WriteFile(".github/tests-whole.txt", "Suite.Shared\nSuite.Gone\n");
        temp.WriteFile("runner/test-times/ubuntu-latest.txt", "40 Suite.Cut\n20 Suite.Cut.A\n20 Suite.Cut.B\n30 Suite.Few\n60 Suite.Shared\n20 Suite.Shared.A\n20 Suite.Shared.B\n20 Suite.Shared.C\n");

        var ran = await RunAsync(temp, "Deal", shards: 2);

        Assert.True(ran.ExitCode == 0, ran.StandardOutput + ran.StandardError);
        Assert.Contains("ubuntu-latest: 3 test classes, 1 of them cut by their methods, in 2 shards", ran.StandardOutput, StringComparison.Ordinal);
        Assert.Equal(["Suite.Cut.B", "Suite.Shared.*"], Shard(temp, 1));
        Assert.Equal(["Suite.Cut.A", "Suite.Few.*"], Shard(temp, 2));
    }

    /// <summary>
    /// The classes the deal is told to keep whole are those with a fixture of their own, and no other: what a fixture makes is made once a
    /// process. None has a test dealt by itself for its disk, which would cut it.
    /// </summary>
    [Fact]
    public void TheClassesTheDealIsToldToKeepWhole_AreThoseWithAFixtureOfTheirOwn()
    {
        var github = Path.Combine(Prose.RepositoryRoot(), ".github");
        var whole = File.ReadAllLines(Path.Combine(github, "tests-whole.txt"));

        Assert.NotEmpty(whole);
        Assert.Equal(
            typeof(TestMatrixTests).Assembly.GetTypes()
                .Where(type => !type.IsAbstract && type.GetInterfaces().Any(of => of.IsGenericType && of.GetGenericTypeDefinition() == typeof(IClassFixture<>)))
                .Select(type => type.FullName!)
                .Order(StringComparer.Ordinal),
            whole);
        Assert.DoesNotContain(File.ReadAllLines(Path.Combine(github, "tests-disk.txt")), name => whole.Contains(name[..name.LastIndexOf('.')]));
    }

    /// <summary>
    /// A test whose time is the disk's is dealt by itself and by its own time, though its class is too light to be cut, and no shard
    /// takes a second while another has none, however much lighter it is: on a machine with a slow disk they would all be slow together.
    /// </summary>
    [Fact]
    public async Task TheTestsWhoseTimeIsTheDisks_AreDealtApart_EachByItsOwnTime()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "The deal runs on Linux.");

        using var temp = new TempDirectory();
        Suite(temp, ["Big.A", "Huge.A", "Huge.B", "Rest.A"]);
        temp.WriteFile(".github/tests-disk.txt", "Suite.Big.A\nSuite.Huge.A\nSuite.Gone.A\n");
        temp.WriteFile("runner/test-times/ubuntu-latest.txt", "10 Suite.Big\n10 Suite.Huge\n9 Suite.Huge.A\n1 Suite.Huge.B\n100 Suite.Rest\n");

        var ran = await RunAsync(temp, "Deal", shards: 2);

        Assert.True(ran.ExitCode == 0, ran.StandardOutput + ran.StandardError);
        Assert.Equal(["Suite.Huge.A", "Suite.Rest.*"], Shard(temp, 1));
        Assert.Equal(["Suite.Big.A", "Suite.Huge.B"], Shard(temp, 2));
    }

    /// <summary>The methods of a class with a test whose time is the disk's are kept however light it is: that test is dealt by its own time.</summary>
    [Fact]
    public async Task AClassWithATestWhoseTimeIsTheDisks_KeepsItsMethodsTimes()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "The deal runs on Linux.");

        using var temp = new TempDirectory();
        Suite(temp, ["Beside.A", "Huge.A", "Huge.B", "Rest.A"]);
        temp.WriteFile(".github/tests-disk.txt", "Suite.Huge.A\n");
        Assert.Equal(0, (await RunAsync(temp, "Deal", shards: 1)).ExitCode);
        temp.WriteFile("runner/test-report/ubuntu-latest-1.xml", "<testsuites>" + string.Concat(new[] { ("Beside.A", 5), ("Huge.A", 4), ("Huge.B", 1), ("Rest.A", 90) }.Select(test => $"<testcase name=\"Suite.{test.Item1}\" time=\"{test.Item2}\" classname=\"Suite\" />")) + "</testsuites>");

        var ran = await RunAsync(temp, "Keep test times", shards: 1);

        Assert.True(ran.ExitCode == 0, ran.StandardOutput + ran.StandardError);
        Assert.Equal(["5.000 Suite.Beside", "5.000 Suite.Huge", "4.000 Suite.Huge.A", "1.000 Suite.Huge.B", "90.000 Suite.Rest", "90.000 Suite.Rest.A"], File.ReadAllLines(temp.Combine("runner", "test-times", "ubuntu-latest.txt")));
    }

    /// <summary>Each test the deal is told takes the disk's time is one of the suite's, of a class that runs alone: beside others its time would be theirs too.</summary>
    [Fact]
    public void TheTestsTheDealIsToldTakeTheDisksTime_AreTestsOfTheSuiteThatRunAlone()
    {
        var github = Path.Combine(Prose.RepositoryRoot(), ".github");
        var alone = File.ReadAllLines(Path.Combine(github, "tests-alone.txt"));
        var named = File.ReadAllLines(Path.Combine(github, "tests-disk.txt"));

        Assert.NotEmpty(named);
        Assert.All(named, name =>
        {
            var at = name.LastIndexOf('.');
            var method = typeof(TestMatrixTests).Assembly.GetType(name[..at])?.GetMethod(name[(at + 1)..]);

            Assert.True(method?.IsDefined(typeof(FactAttribute), inherit: true) == true, $"'{name}' is no test of the suite.");
            Assert.Contains(name[..at], alone);
        });
    }

    /// <summary>
    /// A test the suite lists as explicit is dealt to no shard and weighs nothing: a class is dealt by the tests of it that run,
    /// one whose tests are all explicit is not dealt, and a theory is by those of its cases that are not.
    /// </summary>
    [Fact]
    public async Task AnExplicitTest_IsDealtToNoShard_AndWeighsNothing()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "The deal runs on Linux.");

        using var temp = new TempDirectory();
        Suite(temp, ["Few.A", "Few.B", "Many.A(at: 1)", "!Many.A(at: 2)", .. Enumerable.Range(1, 9).Select(at => $"!Many.Asked(at: {at})"), "!OnlyAsked.A"]);

        var ran = await RunAsync(temp, "Deal", shards: 2);

        Assert.True(ran.ExitCode == 0, ran.StandardOutput + ran.StandardError);
        Assert.Contains("ubuntu-latest: 2 test classes, ", ran.StandardOutput, StringComparison.Ordinal);
        Assert.Equal(["1 Suite.Many", "2 Suite.Few"], File.ReadAllLines(temp.Combine("runner", "test-deal", "tests.txt")).Order(StringComparer.Ordinal));
        Assert.Equal(["1 Suite.Many.A", "1 Suite.OnlyAsked.A", "9 Suite.Many.Asked"], File.ReadAllLines(temp.Combine("runner", "test-deal", "explicit.txt")).Order(StringComparer.Ordinal));
        Assert.DoesNotContain(Shard(temp, 1).Concat(Shard(temp, 2)), name => name.Contains("Asked", StringComparison.Ordinal));
    }

    /// <summary>A listing that says a test in a form the deal does not read ends the deal, naming the test, rather than leave it out.</summary>
    [Fact]
    public async Task ATestListedInAFormTheDealDoesNotRead_FailsTheRun()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "The deal runs on Linux.");

        using var temp = new TempDirectory();
        Suite(temp, ["Few.A", "Few.B"], said: listing => listing.Replace("\"Method\":\"B\",\"Explicit\":false", "\"Method\":\"B\"", StringComparison.Ordinal));

        var ran = await RunAsync(temp, "Deal", shards: 1);

        Assert.NotEqual(0, ran.ExitCode);
        Assert.Contains("::error::The suite lists a test in a form the deal does not read: \"ID\":\"1\",\"Class\":\"Suite.Few\",\"Method\":\"B\"", ran.StandardError, StringComparison.Ordinal);
    }

    /// <summary>
    /// The suite itself says which of its tests are explicit, as the deal asks it: a test of each kind, one after another in the
    /// form the deal reads, and each it says is explicit is one its source marks so.
    /// </summary>
    [Fact]
    public async Task TheSuite_SaysWhichOfItsTestsAreExplicit()
    {
        var marked = typeof(TestMatrixTests).Assembly.GetTypes()
            .Where(type => type is { IsClass: true, IsAbstract: false })
            .SelectMany(type => type.GetMethods()
                .Where(method => method.GetCustomAttributes(typeof(FactAttribute), inherit: true).Cast<FactAttribute>().Any(fact => fact.Explicit))
                .Select(method => (Class: type.FullName!, method.Name)))
            .Order()
            .ToList();
        Assert.NotEmpty(marked);

        var asked = new List<string> { "-automated", "-list", "full", "-preEnumerateTheories", "-class", typeof(TestMatrixTests).FullName! };
        asked.AddRange(marked.Select(test => test.Class).Distinct(StringComparer.Ordinal).SelectMany(name => new[] { "-class", name }));
        var ran = await new HarnessFactory().ProcessRunner.RunAsync(
            new ProcessRequest { FileName = TestHost.Itself.Program, Arguments = [.. TestHost.Itself.First, .. asked], WorkingDirectory = AppContext.BaseDirectory },
            TestContext.Current.CancellationToken);

        Assert.True(ran.ExitCode == 0, ran.StandardOutput + ran.StandardError);
        var said = Regex.Matches(ran.StandardOutput, @"""ID"":""[^""]*"",""Class"":""([^""\\]+)"",""Method"":""([^""\\]+)"",""Explicit"":(true|false)");
        Assert.Equal(Regex.Count(ran.StandardOutput, @"""ID"":"""), said.Count);
        Assert.Contains(said, test => test.Groups[1].Value == typeof(TestMatrixTests).FullName && test.Groups[3].Value == "false");
        Assert.Equal(marked, said.Where(test => test.Groups[3].Value == "true").Select(test => (Class: test.Groups[1].Value, Name: test.Groups[2].Value)).Distinct().Order());
    }

    /// <summary>The classes the deal is told run alone are those the suite runs so: each of a collection nothing runs beside, and no other.</summary>
    [Fact]
    public void TheClassesTheDealIsToldRunAlone_AreThoseTheSuiteRunsAlone()
    {
        var types = typeof(TestMatrixTests).Assembly.GetTypes();
        var alone = types
            .Select(type => type.GetCustomAttributes(typeof(CollectionDefinitionAttribute), inherit: false).Cast<CollectionDefinitionAttribute>().SingleOrDefault())
            .Where(definition => definition is { DisableParallelization: true })
            .Select(definition => definition!.Name)
            .ToHashSet(StringComparer.Ordinal);

        Assert.NotEmpty(alone);
        Assert.Equal(
            types
                .Where(type => type.GetCustomAttributes(typeof(CollectionAttribute), inherit: true).Cast<CollectionAttribute>().Any(of => alone.Contains(of.Name)))
                .Select(type => type.FullName!)
                .Order(StringComparer.Ordinal),
            File.ReadAllLines(Path.Combine(Prose.RepositoryRoot(), ".github", "tests-alone.txt")));
    }

    /// <summary>
    /// The job that joins the shards fails, naming the method, where a test the suite lists was reported by none, or by two,
    /// or with fewer cases than it lists, or with more though it lists several, and where one was reported that it does not
    /// list; it passes where each was reported once, a theory it lists by its method alone with whatever cases it found as it ran.
    /// A test the suite lists as explicit passes unreported, and fails the run where one was reported.
    /// </summary>
    /// <param name="first">What the first shard reported, a test each; null for no report.</param>
    /// <param name="second">What the second reported.</param>
    /// <param name="said">What the job says of it; null where it passes.</param>
    [Theory]
    [InlineData("Few.A|Few.B(at: 1)|Few.B(at: 2)", "Found.Each(of: 1)|Found.Each(of: 2)|Outer+Inner.A", null)]
    [InlineData("Few.A|Few.B(at: 1)|Few.B(at: 2)", "Outer+Inner.A", "Suite.Found.Each: 0 of its 1 tests reported")]
    [InlineData("Few.A|Few.B(at: 1)", "Found.Each|Outer+Inner.A", "Suite.Few.B: 1 of its 2 tests reported")]
    [InlineData("Few.A|Few.B(at: 1)|Few.B(at: 2)", "Few.A|Found.Each|Outer+Inner.A", "Suite.Few.A: reported by shards 1 2")]
    [InlineData("Few.A|Few.B(at: 1)|Few.B(at: 2)|Few.B(at: 2)", "Found.Each|Outer+Inner.A", "Suite.Few.B: 3 tests reported, of the 2 it lists")]
    [InlineData("Few.A|Few.B(at: 1)|Few.B(at: 2)", "Found.Each|Outer+Inner.A|Outer.A", "Suite.Outer.A: reported, and not listed")]
    [InlineData(null, "Found.Each|Outer+Inner.A", "Suite.Few.A: 0 of its 1 tests reported")]
    [InlineData("Few.A|Few.B(at: 1)|Few.B(at: 2)", "Found.Each|Outer+Inner.A|Few.Asked(at: 1)", "Suite.Few.Asked: reported, and explicit, so no shard was to run it")]
    [InlineData("Few.A|Few.B(at: 1)|Few.B(at: 2)", "Found.Each|Outer+Inner.A(at: 1)|Outer+Inner.A(at: 2)", "Suite.Outer+Inner.A: 2 tests reported, of the 1 it lists")]
    public async Task ATestTheShardsDidNotReportOnce_FailsTheRun(string? first, string second, string? said)
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "The deal runs on Linux.");

        using var temp = new TempDirectory();
        Suite(temp, ["Few.A", "Few.B(at: 1)", "Few.B(at: 2)", "!Few.Asked(at: 1)", "!Few.Asked(at: 2)", "Found.Each", "Outer+Inner.A", "!Outer+Inner.A(at: 2)", "!OnlyAsked.A"]);
        var dealt = await RunAsync(temp, "Deal", shards: 2);
        Assert.True(dealt.ExitCode == 0, dealt.StandardOutput + dealt.StandardError);

        foreach (var (number, tests) in new[] { (1, first), (2, second) })
        {
            if (tests is not null)
            {
                temp.WriteFile(
                    $"runner/test-report/ubuntu-latest-{number}.xml",
                    $"<testsuites>{string.Concat(tests.Split('|').Select(test => $"<testcase name=\"Suite.{test}\" time=\"1.5\" classname=\"Suite.{test[..test.LastIndexOf('.')]}\" />"))}</testsuites>");
            }
        }

        var ran = await RunAsync(temp, "Every test ran once", shards: 2);

        if (said is null)
        {
            Assert.True(ran.ExitCode == 0, ran.StandardOutput + ran.StandardError);
            Assert.Contains("ubuntu-latest: every test the suite lists was reported once, and none of the 4 explicit ones.", ran.StandardOutput, StringComparison.Ordinal);
            return;
        }

        Assert.Equal(1, ran.ExitCode);
        Assert.Contains(said, ran.StandardOutput.Split('\n'));

        // A shard that left no report is named in the one line the job is read by: its own job says why.
        Assert.Equal(first is null, ran.StandardOutput.Contains("no report was left by shard 1, whose own job says why", StringComparison.Ordinal));
    }

    /// <summary>
    /// The job that joins the shards says how many of the rows that start work inside Windows' container ran on each Windows runner, and why
    /// the others were passed over; and fails where a runner of Windows 11, which has the container, ran none of them.
    /// </summary>
    /// <param name="server">What the shard on Windows Server reported.</param>
    /// <param name="client">What the one on Windows 11 did; null for no report.</param>
    /// <param name="passes">Whether the job passes.</param>
    /// <param name="said">What it says of Windows 11.</param>
    [Theory]
    [InlineData("-OnWindows_A_ForReal", "OnWindows_A_ForReal(at: 1)|-OnWindows_B_ForReal|OnWindows_C", true, "windows-11-arm: 1 of the 2 rows inside Windows' container ran.")]
    [InlineData("OnWindows_A_ForReal", "-OnWindows_A_ForReal|-OnWindows_B_ForReal|OnWindows_C", false, "windows-11-arm: 0 of the 2 rows inside Windows' container ran.")]
    [InlineData("-OnWindows_A_ForReal", null, false, "windows-11-arm: 0 of the 0 rows inside Windows' container ran.")]
    public async Task AWindows11ThatRanNothingInItsContainer_FailsTheRun(string server, string? client, bool passes, string said)
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "The job runs on Linux.");

        using var temp = new TempDirectory();

        foreach (var (os, tests) in new[] { ("windows-latest", server), ("windows-11-arm", client), ("ubuntu-latest", "OnWindows_A_ForReal") })
        {
            temp.WriteFile($"runner/test-deal/shards/{os}/1.txt", "Suite.*\n");

            if (tests is not null)
            {
                temp.WriteFile(
                    $"runner/test-report/{os}-1.xml",
                    $"<testsuites>{string.Concat(tests.Split('|').Select(test => $"<testcase name=\"Suite.Few.{test.TrimStart('-')}\" time=\"1.5\" classname=\"Suite.Few\">{(test[0] == '-' ? "<skipped>No container.</skipped>" : string.Empty)}</testcase>"))}</testsuites>");
            }
        }

        var ran = await RunAsync(temp, "Windows' container was tried", shards: 1);

        Assert.Equal(passes ? 0 : 1, ran.ExitCode);
        Assert.Contains(said, ran.StandardOutput.Split('\n'));
        Assert.Equal(!passes, ran.StandardOutput.Contains("::error::windows-11-arm: no row ran inside Windows' container", StringComparison.Ordinal));
        Assert.Equal(server[0] == '-', ran.StandardOutput.Split('\n').Contains("  1 passed over: No container."));
        Assert.DoesNotContain("ubuntu", ran.StandardOutput, StringComparison.Ordinal);
    }

    /// <summary>
    /// The times kept of a run: each class's, summed over the shards its methods were dealt to, and each method's of one near
    /// what the deal cuts - half of it what this run took and half the time it had, for a runner's machines are not alike -; a class no shard reported keeps the time it had, and one the suite lists no more is let go.
    /// </summary>
    [Fact]
    public async Task TheTimesKept_AreOfEachClass_AndOfEachMethodOfALongOne()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "The deal runs on Linux.");

        using var temp = new TempDirectory();
        Suite(temp, ["Long.A", "Long.B(at: 1)", "Long.B(at: 2)", "Short.A", "Unreported.A"]);
        temp.WriteFile("runner/test-times/ubuntu-latest.txt", "7 Suite.Gone\n9 Suite.Unreported\n4 Suite.Long\n");
        Assert.Equal(0, (await RunAsync(temp, "Deal", shards: 2)).ExitCode);
        temp.WriteFile("runner/test-report/ubuntu-latest-1.xml", "<testsuites><testcase name=\"Suite.Long.A\" time=\"50\" classname=\"Suite.Long\" /><testcase name=\"Suite.Short.A\" time=\"2\" classname=\"Suite.Short\" /></testsuites>");
        temp.WriteFile("runner/test-report/ubuntu-latest-2.xml", "<testsuites><testcase name=\"Suite.Long.B(at: 1)\" time=\"10\" classname=\"Suite.Long\" /><testcase name=\"Suite.Long.B(at: 2)\" time=\"5\" classname=\"Suite.Long\" /></testsuites>");

        var ran = await RunAsync(temp, "Keep test times", shards: 2);

        Assert.True(ran.ExitCode == 0, ran.StandardOutput + ran.StandardError);
        Assert.Contains("ubuntu-latest: 3 of 3 test classes timed.", ran.StandardOutput, StringComparison.Ordinal);
        Assert.Equal(["34.500 Suite.Long", "50.000 Suite.Long.A", "15.000 Suite.Long.B", "2.000 Suite.Short", "9.000 Suite.Unreported"], File.ReadAllLines(temp.Combine("runner", "test-times", "ubuntu-latest.txt")));
    }

    /// <summary>
    /// A class cut among shards is timed by its methods where a shard of it handed on no report: each method reported by what it
    /// took and the time it had, half and half, one no shard reported by the time it had alone, and one never timed by what a test of the others took.
    /// </summary>
    [Fact]
    public async Task ACutClassWithAPieceUnreported_KeepsThatPiecesTime()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "The deal runs on Linux.");

        using var temp = new TempDirectory();
        Suite(temp, ["Cut.Heavy", "Cut.Light", "Cut.New", "Cut.Rows(at: 1)", "Cut.Rows(at: 2)", "!Cut.Asked", "Short.A"]);
        temp.WriteFile("runner/test-times/ubuntu-latest.txt", "103 Suite.Cut\n100 Suite.Cut.Heavy\n3 Suite.Cut.Light\n1 Suite.Short\n");
        Assert.Equal(0, (await RunAsync(temp, "Deal", shards: 2)).ExitCode);
        temp.WriteFile("runner/test-report/ubuntu-latest-2.xml", "<testsuites><testcase name=\"Suite.Cut.Light\" time=\"7\" classname=\"Suite.Cut\" /><testcase name=\"Suite.Cut.Rows(at: 1)\" time=\"8\" classname=\"Suite.Cut\" /></testsuites>");

        var ran = await RunAsync(temp, "Keep test times", shards: 2);

        // 100 kept, 5 of the 3 it had and the 7 it took, and twice 8 it never had: 121 over four tests, and the fifth at 30.25.
        Assert.True(ran.ExitCode == 0, ran.StandardOutput + ran.StandardError);
        Assert.Equal(["151.250 Suite.Cut", "100.000 Suite.Cut.Heavy", "5.000 Suite.Cut.Light", "16.000 Suite.Cut.Rows", "1.000 Suite.Short"], File.ReadAllLines(temp.Combine("runner", "test-times", "ubuntu-latest.txt")));
    }

    /// <summary>
    /// A machine that runs its whole shard slower than the runner's others leaves its tests no longer times: what its shard took
    /// against the times its tests had is set against the middle shard's, and only what a test took beyond that is its own. What
    /// every shard took longer is the tests' own, and is kept.
    /// </summary>
    /// <param name="first">What the test of the first shard took, whose class had 10 seconds.</param>
    /// <param name="second">What the second's took.</param>
    /// <param name="third">What the third's took.</param>
    /// <param name="kept">The time kept of each: half of what it had, and half of what it took, its machine's pace out of it.</param>
    [Theory]
    [InlineData(10, 30, 10, "10.000 10.000 10.000")]
    [InlineData(20, 20, 60, "15.000 15.000 15.000")]
    [InlineData(5, 10, 10, "10.000 10.000 10.000")]
    public async Task AMachineSlowerThanTheRunnersOthers_LeavesItsTestsTheTimesTheyHad(int first, int second, int third, string kept)
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "The deal runs on Linux.");

        using var temp = new TempDirectory();
        Suite(temp, ["One.A", "Three.A", "Two.A"]);
        temp.WriteFile("runner/test-times/ubuntu-latest.txt", "10 Suite.One\n10 Suite.Three\n10 Suite.Two\n");
        Assert.Equal(0, (await RunAsync(temp, "Deal", shards: 3)).ExitCode);

        foreach (var (number, seconds) in new[] { (1, first), (2, second), (3, third) })
        {
            var name = Assert.Single(Shard(temp, number))[..^2];
            temp.WriteFile($"runner/test-report/ubuntu-latest-{number}.xml", $"<testsuites><testcase name=\"{name}.A\" time=\"{seconds}\" classname=\"{name}\" /></testsuites>");
        }

        var ran = await RunAsync(temp, "Keep test times", shards: 3);

        Assert.True(ran.ExitCode == 0, ran.StandardOutput + ran.StandardError);
        Assert.Equal(kept, string.Join(' ', File.ReadAllLines(temp.Combine("runner", "test-times", "ubuntu-latest.txt")).Where(line => line.Split('.').Length == 3).Select(line => line.Split(' ')[0])));
    }

    /// <summary>
    /// The methods of a class that runs alone are kept where the class, weighed as the deal weighs it, is near what the deal cuts:
    /// the deal cuts it by what it weighs, three times its seconds.
    /// </summary>
    [Fact]
    public async Task AClassThatRunsAlone_KeepsItsMethodsTimes_ByWhatItWeighs()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "The deal runs on Linux.");

        using var temp = new TempDirectory();
        Suite(temp, ["Alone.A", "Alone.B", "Beside.A", "Beside.B", "Rest.A"]);
        temp.WriteFile(".github/tests-alone.txt", "Suite.Alone\n");
        Assert.Equal(0, (await RunAsync(temp, "Deal", shards: 1)).ExitCode);
        temp.WriteFile("runner/test-report/ubuntu-latest-1.xml", "<testsuites>" + string.Concat(new[] { ("Alone.A", 4), ("Alone.B", 1), ("Beside.A", 4), ("Beside.B", 1), ("Rest.A", 75) }.Select(test => $"<testcase name=\"Suite.{test.Item1}\" time=\"{test.Item2}\" classname=\"Suite\" />")) + "</testsuites>");

        var ran = await RunAsync(temp, "Keep test times", shards: 1);

        // The whole weighs 95, so 11.875 is near what is cut: 15 is past it, and 5 is not.
        Assert.True(ran.ExitCode == 0, ran.StandardOutput + ran.StandardError);
        Assert.Equal(["5.000 Suite.Alone", "4.000 Suite.Alone.A", "1.000 Suite.Alone.B", "5.000 Suite.Beside", "75.000 Suite.Rest", "75.000 Suite.Rest.A"], File.ReadAllLines(temp.Combine("runner", "test-times", "ubuntu-latest.txt")));
    }

    /// <summary>
    /// The suite takes its filters from a file as a shard hands them to it, longer than any command line Windows takes: a class whole by its name and
    /// <c>.*</c>, no class nested in it with it, a nested one by its own, and one method of a class.
    /// </summary>
    [Fact]
    public async Task TheSuite_TakesAShardsFiltersFromAFile_LongerThanACommandLine()
    {
        using var temp = new TempDirectory();
        var filters = temp.WriteFile("filters.rsp", string.Concat(new[]
        {
            $"{typeof(TestMatrixTests).FullName}.*",
            $"{typeof(Named).FullName}.*",
            $"{typeof(FlowRandomRunTests).FullName}.{nameof(FlowRandomRunTests.TheLastFiveHundredRunsDrawnFromASeed_DoWhatTheirSchedulesRulesSay_InEveryPass)}",
        }.Concat(Enumerable.Range(0, 1_000).Select(at => $"DssHarness.Tests.NoClassOfThisName{at.ToString(CultureInfo.InvariantCulture)}.*")).Select(filter => $"--filter-method {filter}\n")));
        Assert.True(new FileInfo(filters).Length > 32_767);

        var ran = await new HarnessFactory().ProcessRunner.RunAsync(
            new ProcessRequest { FileName = TestHost.Itself.Program, Arguments = [.. TestHost.Itself.First, "--list-tests", $"@{filters}"], WorkingDirectory = temp.Path },
            TestContext.Current.CancellationToken);

        Assert.True(ran.ExitCode == 0, ran.StandardOutput + ran.StandardError);
        var listed = Regex.Matches(ran.StandardOutput, @"^  (DssHarness\.[^(\r\n]*)", RegexOptions.Multiline).Select(match => match.Groups[1].Value).Distinct(StringComparer.Ordinal).ToList();
        Assert.Contains($"{typeof(TestMatrixTests).FullName}.{nameof(TheSuite_TakesAShardsFiltersFromAFile_LongerThanACommandLine)}", listed);
        Assert.Contains($"{typeof(Named).FullName}.{nameof(Named.ANestedClass_IsListedByItsOwnName)}", listed);
        Assert.Single(listed, name => name.StartsWith($"{typeof(FlowRandomRunTests).FullName}.", StringComparison.Ordinal));
        Assert.All(listed, name => Assert.StartsWith("DssHarness.Tests.", name, StringComparison.Ordinal));
        Assert.Equal(typeof(TestMatrixTests).GetMethods().Count(method => method.GetCustomAttributes(typeof(FactAttribute), inherit: true).Length > 0) + 2, listed.Count);
    }

    /// <summary>A class nested in another, for the row above to name.</summary>
    public sealed class Named
    {
        /// <summary>The suite writes a nested class's name with a <c>+</c>, which a filter of the class it is in does not reach.</summary>
        [Fact]
        public void ANestedClass_IsListedByItsOwnName() => Assert.Equal("DssHarness.Tests.TestMatrixTests+Named", typeof(Named).FullName);
    }

    /// <summary>
    /// A suite of the tests <paramref name="tests"/>, below <c>Suite.</c>, one after a <c>!</c> explicit, that lists itself as this one does where
    /// the jobs build it: its classes a line each, and its tests as JSON on one line, a terminal's reset after it, as the suite ends its own on Linux.
    /// </summary>
    /// <param name="temp">Where it is written.</param>
    /// <param name="tests">Its tests.</param>
    /// <param name="said">What becomes of the listing of its tests; null where it is said as it is.</param>
    private static void Suite(TempDirectory temp, IReadOnlyList<string> tests, Func<string, string>? said = null)
    {
        var parts = tests.Select(test => (Explicit: test[0] == '!', Method: test.TrimStart('!').Split('(')[0]))
            .Select(test => (test.Explicit, Class: test.Method[..test.Method.LastIndexOf('.')], Method: test.Method[(test.Method.LastIndexOf('.') + 1)..])).ToList();
        var classes = parts.Select(test => test.Class).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal);
        var listing = "[" + string.Join(',', parts.Select((test, at) =>
            $"{{\"Assembly\":\"suite.dll\",\"DisplayName\":\"Suite.{test.Class}.{test.Method}(of: \\\"ID\\\":\\\"0\\\")\",\"ID\":\"{at.ToString(CultureInfo.InvariantCulture)}\",\"Class\":\"Suite.{test.Class}\",\"Method\":\"{test.Method}\",\"Explicit\":{(test.Explicit ? "true" : "false")}}}")) + "]";
        var suite = temp.WriteFile(
            "build/bin/dss-harness-test/release/dss-harness-test",
            $"#!/bin/sh\nif [ \"$1\" = --xunit-list ]; then\ncat <<'END'\n{string.Concat(classes.Select(name => $"Suite.{name}\n"))}END\nelse\ncat <<'END'\n{said?.Invoke(listing) ?? listing}\n\u001b[0m\nEND\nfi\n");

        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(suite, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        }
    }

    /// <summary>
    /// Of a suite that ended before its rows did, the step names those rows, each with its values; and on macOS says what the
    /// system's own report of that very process says - how it died, the memory it touched, the calls of the thread that did -
    /// and nothing of another program's report beside it.
    /// </summary>
    [Fact]
    public async Task ASuiteTheSystemEnded_IsSaidByTheRowsItLeft_AndTheSystemsReportOfIt()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "What reads the report runs on macOS, and on Linux as it does there.");
        Assert.SkipUnless(new HarnessFactory().ProcessRunner.Locate("jq").Present, "No jq is on this machine; every runner's image has one.");

        using var temp = new TempDirectory();
        const string Reports = "home/Library/Logs/DiagnosticReports";
        temp.WriteFile("runner/rows.txt", "= 71\n+ a1 Suite.One.Row(at: 1)\n+ b2 Suite.Two.Row(at: 2)\n- a1\n+ c3 Suite.Three.Row\n");
        temp.WriteFile($"{Reports}/dss-harness-test-1.ips", "{\"name\":\"dss-harness-test\"}\n{\"pid\":70,\"exception\":{\"type\":\"ANOTHER\"},\"threads\":[{\"frames\":[]}]}\n");
        temp.WriteFile(
            $"{Reports}/dss-harness-test-2.ips",
            """
            {"name":"dss-harness-test"}
            {
              "pid": 71,
              "exception": {"type":"EXC_BAD_ACCESS","signal":"SIGBUS","subtype":"KERN_PROTECTION_FAILURE at 0x10"},
              "vmRegionInfo": "0x10 is in 0x0-0x20\n--->  Stack Guard  0-20",
              "faultingThread": 1,
              "threads": [{"name":"another","frames":[{"imageOffset":1,"symbol":"waits","symbolLocation":1,"imageIndex":0}]},
                          {"name":".NET worker","frames":[{"imageOffset":9,"symbol":"readdir","symbolLocation":4,"imageIndex":0},{"imageOffset":77,"imageIndex":1}]}],
              "usedImages": [{"name":"libsystem_c.dylib"},{"size":0}]
            }

            """.ReplaceLineEndings("\n"));

        var ran = await RunAsync(temp, "Rows cut off", shards: 1, more: [("REPORTS", "1")]);

        Assert.True(ran.ExitCode == 0, ran.StandardOutput + ran.StandardError);
        Assert.Equal(
            """
            The suite ended while these rows ran:
              Suite.Two.Row(at: 2)
              Suite.Three.Row
            What macOS says of it:
              EXC_BAD_ACCESS SIGBUS KERN_PROTECTION_FAILURE at 0x10
              0x10 is in 0x0-0x20
              --->  Stack Guard  0-20
              the thread .NET worker:
                libsystem_c.dylib  readdir + 4
                code made as it ran  ? + 77

            """.ReplaceLineEndings("\n"),
            ran.StandardOutput);
    }

    /// <summary>A suite that failed and ended by itself left no row, and the step says so and looks for no report.</summary>
    [Fact]
    public async Task ASuiteThatEndedByItself_LeftNoRow()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "What reads the report runs on macOS, and on Linux as it does there.");

        using var temp = new TempDirectory();
        temp.WriteFile("runner/rows.txt", "= 71\n+ a1 Suite.One.Row\n- a1\n");

        var ran = await RunAsync(temp, "Rows cut off", shards: 1, more: [("REPORTS", "1")]);

        Assert.Equal((0, "Every row that started ended.\n"), (ran.ExitCode, ran.StandardOutput));
    }

    /// <summary>Runs the script of the step <paramref name="step"/> of <paramref name="workflow"/> as its job does, on one runner of <paramref name="shards"/> shards, in an environment <paramref name="more"/> adds to and has the last word of.</summary>
    private static Task<ProcessResult> RunAsync(TempDirectory temp, string step, int shards, string workflow = "test.yml", params IEnumerable<(string Name, string Value)> more)
        => new HarnessFactory().ProcessRunner.RunAsync(
            new ProcessRequest
            {
                FileName = "bash",
                Arguments = [temp.WriteFile("step.sh", WorkflowFiles.Script(workflow, step))],
                WorkingDirectory = temp.Path,
                Environment = new (string Name, string Value)[]
                {
                    ("RUNNER_TEMP", temp.Combine("runner")),
                    ("HOME", temp.Combine("home")),
                    ("RUNNERS", $"ubuntu-latest {shards.ToString(CultureInfo.InvariantCulture)}  # Linux\n"),
                    ("GITHUB_OUTPUT", temp.Combine("output")),
                }
                    .Concat(more).GroupBy(one => one.Name, StringComparer.Ordinal).ToDictionary(one => one.Key, one => (string?)one.Last().Value, StringComparer.Ordinal),
            },
            TestContext.Current.CancellationToken);

    private static string[] Shard(TempDirectory temp, int number)
        => [.. File.ReadAllLines(temp.Combine("runner", "test-deal", "shards", "ubuntu-latest", $"{number.ToString(CultureInfo.InvariantCulture)}.txt")).Order(StringComparer.Ordinal)];

    /// <summary>
    /// No awk of the matrix's is handed a value through <c>-v</c>, which reads the escapes in it: on Windows the runner's
    /// temporary directory, <c>D:\a\_temp</c>, comes through as <c>D:</c>, a bell and <c>_temp</c>, the files under it are
    /// never read, and every class weighs alike while nothing says so. Each file reaches awk as an operand, which it opens
    /// as named and fails on where it cannot, and each number through its environment.
    /// </summary>
    [Fact]
    public void NoAwkOfTheMatrix_IsHandedAValueThroughV()
    {
        var lines = WorkflowFiles.Lines("test.yml");

        // The matrix deals with awk at all, or the rule below holds of nothing.
        Assert.Contains(lines, line => Regex.IsMatch(line, @"\bawk\s+'"));
        Assert.DoesNotContain(lines, line => Regex.IsMatch(line, @"\bawk(\s+-\S+)*\s+-v\b"));
    }
}
