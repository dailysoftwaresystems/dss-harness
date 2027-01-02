using DssHarness.Core.Agents.Isolation;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Testing;
using DssHarness.Core.Testing.Affected;

namespace DssHarness.Tests;

/// <summary>
/// What a leg's test runner writes of its tests - a report, a listing - inside this machine's own isolation, run for real: it is written, and read, and nothing else of
/// the run's records is.
/// </summary>
public sealed class ResultsInIsolationTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private const string Leg = "native";

    /// <summary>
    /// What a phase starts writes that phase's own results directory, while it runs: never another phase's, another leg's, a log, nor its own once it ended - by
    /// what was started before it, or after. Red where the records are sealed whole, or written whole.
    /// </summary>
    [Fact]
    public async Task APhaseWritesItsOwnResults_AndNothingElseOfTheRun()
    {
        RealIsolation.NeedsADesktop();
        using var temp = new TempDirectory();
        using var home = RealIsolation.Home();
        var (work, launch) = await RealIsolation.HeldAsync(temp, home);
        var files = launch.Kit.Harness.FileSystem;
        var run = RunOf(launch.Worktree);
        var records = new LegRecords(run, Leg);
        var results = TestResults.DirectoryFor(run, Leg, "test");
        var earlier = TestResults.DirectoryFor(run, Leg, "test.earlier");
        var other = TestResults.DirectoryFor(run, "another", "test");

        foreach (var (at, root) in new[] { (results, records.Directory), (earlier, records.Directory), (other, new LegRecords(run, "another").Directory) })
        {
            TestResults.MakeEmpty(files, root, at);
        }

        using var held = PhaseIsolation.Enter(work, WindowsDouble.Disks());

        Assert.False(await WritesAsync(Path.Combine(results, "before.trx")));

        using (TestResults.Written(files, records.Directory, results))
        {
            Assert.True(await WritesAsync(Path.Combine(results, "a.trx")));
            Assert.True(await WritesAsync(Path.Combine(results, "list", "assemblies", "a.assembly")));
            Assert.False(await WritesAsync(Path.Combine(earlier, "a.trx")));
            Assert.False(await WritesAsync(Path.Combine(other, "a.trx")));
            Assert.False(await WritesAsync(records.PhaseLog("test")));
            Assert.False(await WritesAsync(Path.Combine(run, "run.json")));
            Assert.False(await WritesAsync(Path.Combine(launch.Worktree, HarnessLayout.DirectoryName, "config.json"), "made"));
        }

        Assert.False(await WritesAsync(Path.Combine(results, "after.trx")));

        async Task<bool> WritesAsync(string path, string text = "made")
        {
            await PhaseIsolation.RunAsync(RealIsolation.Runner(), TestHost.ChildRequest("write-file", path, text) with { WorkingDirectory = launch.Worktree, Contained = true, Timeout = TestBound.Hang.Span }, Token);

            return File.Exists(path) && await File.ReadAllTextAsync(path, Token) == text;
        }
    }

    /// <summary>
    /// The report CTest writes of a red leg inside the isolation is read, and names the red test; what the leg's entry says of it was read as the leg was judged, so a
    /// report changed afterwards changes nothing of it.
    /// </summary>
    [Fact]
    public async Task CtestsReport_NamesTheRedTest()
    {
        RealIsolation.NeedsADesktop();
        using var temp = new TempDirectory();
        using var home = RealIsolation.Home();
        var (work, launch) = await RealIsolation.HeldAsync(temp, home);
        BuildTools.Need(launch.Kit.Harness.ProcessRunner, "a real run of ctest", "ctest");
        var build = Directory.CreateDirectory(Path.Combine(launch.Worktree, "build", "native")).FullName;
        // On Windows a program that takes its words quoted, as ctest hands them on: cmd does not.
        var where = $"[[{Path.Combine(Environment.SystemDirectory, "where.exe")}]] /q";
        var (green, red) = OperatingSystem.IsWindows() ? ($"{where} cmd.exe", $"{where} no-such-program") : ("/bin/sh -c \"exit 0\"", "/bin/sh -c \"exit 1\"");
        await File.WriteAllTextAsync(Path.Combine(build, "CTestTestfile.cmake"), $"add_test(green {green})\nadd_test(red {red})\n", Token);

        var result = await RunAsync(work, launch, build, new TestInvocation
        {
            Runner = "ctest",
            Args = ["--test-dir", "{buildDir}", "--output-junit", "{resultsDir}/ctest.xml"],
            SuccessPattern = "100% tests passed",
            Results = ["{resultsDir}/ctest.xml"],
        });

        var report = Path.Combine(TestResults.DirectoryFor(RunOf(launch.Worktree), Leg, "test"), "ctest.xml");
        Assert.Contains("red", await File.ReadAllTextAsync(report, Token), StringComparison.Ordinal);
        await File.WriteAllTextAsync(report, "<testsuite tests=\"1\"><testcase name=\"other\"><failure message=\"later\"/></testcase></testsuite>", Token);

        Assert.Equal(LegVerdict.Failed, result.Verdict.Verdict);
        Assert.Null(result.Entry.Red!.Unknown);
        Assert.Equal(["red"], result.Entry.Red.Tests.Select(test => test.Name));
        Assert.Equal(["red"], result.Entry.Digest!.Failures.Select(failure => failure.Name ?? failure.Id));
    }

    /// <summary>
    /// What tells a git of the tool's inside which trees its isolation was made over reaches the work alone, though it stands on the line that starts the isolation: no log or record of the
    /// run holds it, nor the leg's result as it is written, nor what the tool says - of a leg that passes, one that fails, and one whose program is not there. The one file that holds it is the launches' own record.
    /// </summary>
    [Fact]
    public async Task WhatTellsTheTreesHeld_IsInNoLogNorRecordOfTheRun()
    {
        using var temp = new TempDirectory();
        using var home = RealIsolation.Home();
        var file = GitWorkRecords.FileIn(new HomedPlatform(home.Path))!;
        var pins = new GitDirectoryPins(new GitWorkRecords(new HarnessFactory().FileSystem, new ProcessIdentity(new HostPlatform()), file));
        var (work, launch) = await RealIsolation.HeldAsync(temp, home, pins);
        var mark = pins.MarkOf(launch.Worktree);

        Assert.Contains(mark, string.Join('\n', work.Command("git", ["--version"]).Arguments), StringComparison.Ordinal);

        // The system's own shell, which Windows' container starts in a session with no desktop too, as it does not git.
        var (shell, asked) = OperatingSystem.IsWindows() ? ("cmd", "/c") : ("/bin/sh", "-c");

        foreach (var (phase, runner, words, verdict) in new[]
        {
            ("passes", shell, "echo held", LegVerdict.Passed), ("fails", shell, "exit 3", LegVerdict.Failed), ("unstarted", "no-such-program", "x", (LegVerdict?)null),
        })
        {
            string said;

            try
            {
                var result = await RunAsync(work, launch, launch.Worktree, new TestInvocation { Runner = runner, Args = [asked, words], SuccessPattern = "held" }, request => request with { PhaseName = $"test.{phase}" });
                Assert.True(verdict is null || result.Verdict.Verdict == verdict, result.Verdict.Detail);
                said = $"{result.Verdict.Detail}{System.Text.Json.JsonSerializer.Serialize(result.Entry, JsonStateFile.Options)}";
            }
            catch (Exception ex) when (verdict is null)
            {
                said = ex.ToString();
            }

            Assert.DoesNotContain(mark, said, StringComparison.Ordinal);
        }

        var harness = launch.Kit.Harness;
        Assert.DoesNotContain(mark, harness.StandardOutput.ToString() + harness.StandardError, StringComparison.Ordinal);
        Assert.NotEmpty(Directory.GetFiles(RunOf(launch.Worktree), "*", SearchOption.AllDirectories));
        Assert.Equal([file], new[] { temp.Path, home.Path }.SelectMany(root => Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)).Where(Holds));

        bool Holds(string path) => File.ReadAllBytes(path).AsSpan().IndexOf(System.Text.Encoding.UTF8.GetBytes(mark)) >= 0;
    }

    /// <summary>
    /// <c>dotnet test</c> on VSTest, inside the isolation, writes its TRX, which names the red test; and lists its tests, so one of them is chosen and run alone.
    /// Red where neither is written: the leg is red with no name, and no test of it can be chosen.
    /// </summary>
    [Fact]
    public async Task DotnetsReport_NamesTheRedTest_AndItsListingChoosesOne()
    {
        RealIsolation.NeedsADesktop();
        using var temp = new TempDirectory();
        using var home = RealIsolation.Home();
        var (work, launch) = await RealIsolation.HeldAsync(temp, home);
        var harness = launch.Kit.Harness;
        BuildTools.Need(harness.ProcessRunner, "a real run of dotnet test", "dotnet");
        var project = Path.Combine(launch.Worktree, "Shop", "Shop.csproj");
        Directory.CreateDirectory(Path.GetDirectoryName(project)!);
        await File.WriteAllTextAsync(project, """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net$(BundledNETCoreAppTargetFrameworkVersion)</TargetFramework>
                <NuGetAudit>false</NuGetAudit>
              </PropertyGroup>
              <ItemGroup>
                <PackageReference Include="Microsoft.NET.Test.Sdk" Version="18.13.0" />
                <PackageReference Include="xunit" Version="2.9.3" />
                <PackageReference Include="xunit.runner.visualstudio" Version="4.0.2" />
              </ItemGroup>
            </Project>
            """, Token);
        await File.WriteAllTextAsync(Path.Combine(launch.Worktree, "Shop", "Prices.cs"), "using Xunit;\npublic class Prices\n{\n    [Fact] public void Kept() { }\n}\npublic class Rounding\n{\n    [Fact] public void Rounded() => Assert.Equal(1, 2);\n}\n", Token);
        await File.WriteAllTextAsync(Path.Combine(launch.Worktree, "nuget.config"), ShardsEndToEndTests.NuGetConfig(BuildTools.MayFetch()), Token);

        // Built outside: what is asked here is where its tests' reports go, never whether a build runs inside.
        var built = await harness.ProcessRunner.RunAsync(new ProcessRequest { FileName = TestHost.DotnetExecutable, Arguments = ["build", project, "-nodeReuse:false"], WorkingDirectory = launch.Worktree, Timeout = TestBound.Hang.Span }, Token);

        if (built.ExitCode != 0)
        {
            BuildTools.LacksPackages(built.StandardOutput);
        }

        var tests = new TestInvocation
        {
            Runner = TestHost.DotnetExecutable,
            Args = ["test", project, "--no-build", "--logger", "trx", "--results-directory", "{resultsDir}"],
            Env = new EnvironmentVariables { ["DOTNET_CLI_UI_LANGUAGE"] = "en" },
            FilterArg = "--filter",
            SuccessPattern = "Passed!",
            Results = ["{resultsDir}/*.trx"],
        };

        var red = await RunAsync(work, launch, launch.Worktree, tests);

        Assert.Equal(LegVerdict.Failed, red.Verdict.Verdict);
        Assert.Null(red.Entry.Red!.Unknown);
        Assert.Equal(["Rounding.Rounded"], red.Entry.Red.Tests.Select(test => test.Name));

        // Listed inside, and the one named run alone, whichever way it comes out: what ran is what its report names.
        foreach (var (name, verdict, reds) in new[] { ("Rounding.Rounded", LegVerdict.Failed, new[] { "Rounding.Rounded" }), ("Prices.Kept", LegVerdict.Passed, []) })
        {
            var chosen = await RunAsync(work, launch, launch.Worktree, tests, request => request with { PhaseName = $"test.{name}", Tests = new NamedTestsAsk([name]), EachTest = true });

            Assert.True(chosen.Verdict.Verdict == verdict, chosen.Verdict.Detail);
            Assert.False(chosen.Entry.Affected!.Whole);
            Assert.Equal([name], chosen.Entry.Reported!.Tests);
            Assert.Equal(reds, chosen.Entry.Red?.Tests.Select(test => test.Name) ?? []);
        }

        // In two shards, each writes its own report below the one directory.
        var split = await RunAsync(work, launch, launch.Worktree, tests, request => request with { PhaseName = "test.split", Split = new Core.Testing.Shards.ShardSplit(2), EachTest = true });

        Assert.True(split.Verdict.Verdict == LegVerdict.Failed && split.Entry.Shards is not null, split.Verdict.Detail);
        Assert.Equal([("Rounding.Rounded", true)], split.Entry.Red!.Tests.Select(test => (test.Name, test.Shard is not null)));
        Assert.Equal(["Prices.Kept", "Rounding.Rounded"], split.Entry.Reported!.Tests);
    }

    /// <summary>A runner told to write a report that wrote none is said so, with what stands where it was looked for, on a red leg: never taken for one that writes none.</summary>
    [Fact]
    public async Task AReportThatWasNotWritten_IsSaid()
    {
        RealIsolation.NeedsADesktop();
        using var temp = new TempDirectory();
        using var home = RealIsolation.Home();
        var (work, launch) = await RealIsolation.HeldAsync(temp, home);

        var result = await RunAsync(work, launch, launch.Worktree, new TestInvocation
        {
            Runner = TestHost.DotnetExecutable,
            Args = ["exec", TestHost.AssemblyPath, "1"],
            Env = new EnvironmentVariables { [TestHost.ChildModeVariable] = "exit" },
            SuccessPattern = "never",
            Results = ["{resultsDir}/*.trx"],
        });

        // The runner's own exit: red where the isolation started nothing, which leaves no report either.
        Assert.Contains("exited 1", result.Verdict.Detail, StringComparison.Ordinal);
        Assert.DoesNotContain($"exited {ContainExec.Failed}", result.Verdict.Detail, StringComparison.Ordinal);

        var said = LegRed.Unwritten(["{resultsDir}/*.trx"], TestResults.DirectoryFor(RunOf(launch.Worktree), Leg, "test"), []);
        Assert.Equal((LegVerdict.Failed, said), (result.Verdict.Verdict, result.Entry.Red!.Unknown));
        Assert.EndsWith("where nothing is there, so which of its tests are red is not known from one: what its runner printed says it alone", said, StringComparison.Ordinal);
    }

    /// <summary>
    /// What the work leaves in its results directory leads the tool nowhere: made empty again, a link there is removed, and what it led to stands; one on the way to
    /// a place the tool makes or writes there is refused; and a link in a listing's place is no listing.
    /// </summary>
    [Fact]
    public void ALinkLeftInTheResults_LeadsTheToolNowhere()
    {
        using var temp = new TempDirectory();
        var files = new HarnessFactory().FileSystem;
        var outside = temp.Combine("outside");
        Directory.CreateDirectory(outside);
        File.WriteAllText(Path.Combine(outside, "kept.txt"), "kept");
        var records = temp.Combine("run", Leg);
        var results = Path.Combine(records, "results", "test");
        TestResults.MakeEmpty(files, records, results);
        TestLinks.DirectoryLink(Path.Combine(results, "list"), outside);

        Assert.Throws<LinkOnTheWayException>(() => TestResults.MakeEmpty(files, records, Path.Combine(results, "list", "assemblies")));
        Assert.Equal(["kept.txt"], Directory.GetFileSystemEntries(outside).Select(Path.GetFileName));

        TestResults.MakeEmpty(files, records, results);

        Assert.Empty(Directory.GetFileSystemEntries(results));
        Assert.Equal("kept", File.ReadAllText(Path.Combine(outside, "kept.txt")));
    }

    private static string RunOf(string worktree) => Path.Combine(worktree, HarnessLayout.RunsDirectoryRelative.Replace('/', Path.DirectorySeparatorChar), "r1");

    private static async Task<TestLegResult> RunAsync(ProcessIsolation work, RealIsolation.StepLaunch launch, string build, TestInvocation tests, Func<TestRequest, TestRequest>? with = null)
    {
        var harness = launch.Kit.Harness;
        var files = new IsolatedFiles(harness.FileSystem);
        var service = new TestService(
            new PhaseRunner(RealIsolation.Runner(), files, harness.Output),
            new InputFingerprint(files, harness.Platform, harness.Output),
            new ProcessSampler(new QuietProcessTable(), harness.Platform, harness.Output),
            files,
            harness.GitClient,
            harness.Output);
        var request = new TestRequest
        {
            Leg = Leg,
            TreeRoot = launch.Worktree,
            BuildDirectory = build,
            RunDirectory = RunOf(launch.Worktree),
            LegSettings = new LegConfig { Os = harness.Platform.PlatformKey, Processor = harness.Platform.Processor, Config = "debug", Test = new TestConfig { All = tests } },
            PlatformKey = harness.Platform.PlatformKey,
        };

        using var held = PhaseIsolation.Enter(work, WindowsDouble.Disks());

        return await service.RunAsync(new HarnessConfig { Defaults = new HarnessDefaults { ProcessSampleSeconds = 0 } }, with?.Invoke(request) ?? request, Token);
    }
}
