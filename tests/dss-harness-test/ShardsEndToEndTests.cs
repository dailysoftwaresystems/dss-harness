using System.Text.Json;
using System.Text.RegularExpressions;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.Processes;
using DssHarness.Core.Projects;
using DssHarness.Core.Results;
using DssHarness.Core.SetUps;
using DssHarness.Core.Testing;
using DssHarness.Core.Testing.Shards;

namespace DssHarness.Tests;

/// <summary>
/// The built CLI's <c>test --shards</c> over real runners, end to end: each shard a process of the runner, admitted by this
/// test run's own dispatch queue, whose reports together are the run that was not split.
/// </summary>
public sealed partial class ShardsEndToEndTests
{
    /// <summary>The solution of the two .NET test projects (<see cref="DotnetRepositoryAsync"/>).</summary>
    private const string Solution = "Tests.slnx";

    /// <summary>
    /// The tests of one project: a theory whose rows hold what each runner's filters read as their own, a class within
    /// another, a class whose one test is skipped, and a class the other project has too.
    /// </summary>
    private const string FirstTests = """
        using Xunit;

        namespace Shared
        {
            public class Both { [Fact] public void One() { } [Fact] public void Two() { } }
        }

        namespace First
        {
            public class Rows
            {
                [Theory]
                [InlineData("a|b & (c=1)!~\\")]
                [InlineData("a, b; %41 né 你好")]
                public void Each(string text) => Assert.NotEmpty(text);
            }

            public class Outer
            {
                [Fact] public void Shallow() { }

                public class Inner { [Fact] public void Deep() { } }
            }

            public class Quiet { [Fact(Skip = "not today")] public void Skipped() { } }
        }
        """;

    /// <summary>The tests of the other.</summary>
    private const string SecondTests = """
        using Xunit;

        namespace Shared
        {
            public class Both { [Fact] public void One() { } [Fact] public void Three() { } }
        }

        namespace Second
        {
            public class Only { [Fact] public void Ran() { } }
        }
        """;

    /// <summary>What <see cref="FirstTests"/> reports, each as often as it does, in order.</summary>
    private static readonly string[] FirstReports =
    [
        "First.Outer+Inner.Deep", "First.Outer.Shallow", "First.Quiet.Skipped", "First.Rows.Each", "First.Rows.Each", "Shared.Both.One", "Shared.Both.Two",
    ];

    /// <summary>
    /// This suite's own executable, xUnit v3's, runs the classes chosen in one shard each where more were asked for: every
    /// test of the run that was not split is in exactly one of them, by name and by count, and the leg's count is the same.
    /// One of two shards alone, and then the other, run them all between them too. The leg is built by the harness first,
    /// as its tests are run without building: skipped where this machine has no CMake.
    /// </summary>
    [Fact]
    public async Task AnXunitExecutablesShards_AreItsRunThatWasNotSplit_ByNameAndCount()
    {
        var harness = new HarnessFactory();

        BuildTools.Need(harness.ProcessRunner, "a build of the leg", "cmake");

        using var temp = new TempDirectory();

        await RepositoryAsync(
            temp,
            new TestInvocation
            {
                Runner = TestHost.DotnetExecutable,
                Args = ["exec", TestHost.AssemblyPath, "--results-directory", "{resultsDir}", "--report-xunit-trx"],
                FilterArg = "--filter-class",
                SuccessPattern = "Passed!",
                CountPattern = @"total:\s+(?<total>\d+)",
            },
            string.Empty);

        string[] chosen = [.. new[] { nameof(ShardDealerTests), nameof(BuildToolsTests), nameof(ReportedTestsTests) }.SelectMany(name => new[] { "--filter", $"DssHarness.Tests.{name}" })];

        var whole = await TestedAsync(temp, HarnessExit.Success, "*.trx", chosen);
        var split = await TestedAsync(temp, HarnessExit.Success, "*.trx", ["--shards", "4", .. chosen]);
        var first = await TestedAsync(temp, HarnessExit.Success, "*.trx", ["--shards", "2", "--shard", "1", .. chosen]);
        var second = await TestedAsync(temp, HarnessExit.Success, "*.trx", ["--shards", "2", "--shard", "2", .. chosen]);

        Assert.NotEmpty(whole.Reported);
        Assert.Equal(whole.Reported, split.Reported);
        Assert.Equal(whole.Count, split.Count);
        Assert.Equal((3, 3, whole.Count), Shards(split));
        Assert.Contains("3 shard(s) of the 4 asked for: its 3 unit(s) can be dealt to no more", split.Said, StringComparison.Ordinal);

        Assert.NotEmpty(first.Reported);
        Assert.NotEmpty(second.Reported);
        Assert.Equal(whole.Reported, first.Reported.Concat(second.Reported).Order(StringComparer.Ordinal));
        Assert.Equal((1, 3, first.Count), Shards(first));

        Assert.False(whole.Leg.TryGetProperty("shards", out _));
        Assert.False(whole.Leg.TryGetProperty("admission", out _));
    }

    /// <summary>
    /// A solution's projects, which the harness built and <c>dotnet test</c> runs as init seeds it, run in three shards every
    /// test of the run that was not split - by name, as often and by count - and so do two shards run alone, one after the
    /// other: on VSTest, and on Microsoft.Testing.Platform with xUnit v3's report. A shard of nothing but a skipped test
    /// passes, as the run that was not split does. The count is the whole run's in each: VSTest says a total of each
    /// assembly, and none at all of one a shard's filter matches no test of (measured with the .NET SDKs 10.0.115 and
    /// 11.0.100), and the count pattern init seeds adds them, in a run that is not split and in each shard's process alike.
    /// </summary>
    /// <param name="report">The report asked of the platform's applications; <see langword="null"/> for VSTest, whose logger init seeds.</param>
    /// <param name="listed">How many tests are listed: VSTest names a theory once, and an application each row.</param>
    [Theory]
    [InlineData(null, 9)]
    [InlineData("--report-xunit-trx", 10)]
    public Task DotnetTestsShards_AreItsRunThatWasNotSplit_ByNameAndCount(string? report, int listed) => DotnetTestsShardsAsync(report, listed);

    /// <summary>
    /// The same with the platform's own TRX report (<c>--report-trx</c>, Microsoft.Testing.Platform's TRX extension): a row
    /// apart from the theory, since the extension's package is not on every machine.
    /// </summary>
    [Fact]
    public Task DotnetTestsShards_WithThePlatformsTrxReport_AreItsRunThatWasNotSplit_ByNameAndCount() => DotnetTestsShardsAsync("--report-trx", 10);

    private static async Task DotnetTestsShardsAsync(string? report, int listed)
    {
        using var temp = new TempDirectory();

        // A real build, ordered by the times of the files it writes: on a clock that steps, it proves nothing.
        using var clock = new ClockWatch();

        await DotnetRepositoryAsync(
            temp,
            testingPlatform: report is not null,
            extension: report == "--report-trx",
            (seeded, _) =>
            {
                if (report is not null)
                {
                    seeded.Args!.Add(report);
                }

                return seeded;
            });

        try
        {
            string[] few = ["--filter", "FullyQualifiedName~First.Quiet", "--filter", "FullyQualifiedName~Second.Only"];

            await BuildAsync(temp);

            var whole = await TestedAsync(temp, HarnessExit.Success, "*.trx");
            var split = await TestedAsync(temp, HarnessExit.Success, "*.trx", "--shards", "3");
            var first = await TestedAsync(temp, HarnessExit.Success, "*.trx", "--shards", "2", "--shard", "1");
            var second = await TestedAsync(temp, HarnessExit.Success, "*.trx", "--shards", "2", "--shard", "2");
            var wholeFew = await TestedAsync(temp, HarnessExit.Success, "*.trx", few);
            var splitFew = await TestedAsync(temp, HarnessExit.Success, "*.trx", ["--shards", "2", .. few]);

            Assert.Equal(
                new[] { "Second.Only.Ran", "Shared.Both.One", "Shared.Both.Three" }.Concat(FirstReports).Order(StringComparer.Ordinal),
                whole.Reported);
            Assert.Equal(whole.Reported, split.Reported);
            Assert.Equal((3, 6, listed), Shards(split));

            Assert.NotEmpty(first.Reported);
            Assert.NotEmpty(second.Reported);
            Assert.Equal(whole.Reported, first.Reported.Concat(second.Reported).Order(StringComparer.Ordinal));
            Assert.Equal(Listing(first), Listing(second));
            Assert.Equal(Listing(split), Listing(first));

            Assert.Equal(["First.Quiet.Skipped", "Second.Only.Ran"], wholeFew.Reported);
            Assert.Equal(wholeFew.Reported, splitFew.Reported);
            Assert.Equal((2, 2, 2), Shards(splitFew));

            // The whole of it, in a run that is not split and in the shards' processes alike: VSTest says a total of each
            // assembly, and none of one a shard's filter matches no test of; the count pattern init seeds adds them.
            Assert.Equal(((int?)10, (int?)10, (int?)2, (int?)2), (whole.Count, split.Count, wholeFew.Count, splitFew.Count));
        }
        catch (Exception ex) when (clock.Explains(ex))
        {
            Assert.Skip($"Its builds did not run on an honest clock - {clock.Seen}: {ex.Message}");
        }

        static string Listing((JsonElement Leg, IReadOnlyList<string> Reported, int? Count, string Said) tested)
            => tested.Leg.GetProperty("shards").GetProperty("listing").GetString()!;
    }

    /// <summary>
    /// Two projects whose TestingPlatformCommandLineArguments ask their test applications for xUnit v3's own report, which
    /// nothing reads before their tests start, and the leg's results read from the TRX files of the run's results directory:
    /// dotnet test, not told to run them one at a time, is refused by MSBuild as a project's tests are about to start, naming
    /// the project and the property, and no test runs - never a run whose one report was written over by the other's. The
    /// leg fails, and says MSBuild refused what asked, naming it: the .NET SDK 11.0.100's dotnet test prints MSBuild's error,
    /// and 10.0.115's only that a project's ComputeRunArguments failed (measured).
    /// </summary>
    [Fact]
    public async Task ProjectsOwnArgumentsAskingForXunitsReport_SideBySide_AreRefusedByMSBuild_BeforeAnyTestRuns()
    {
        using var temp = new TempDirectory();

        // A real build, ordered by the times of the files it writes: on a clock that steps, it proves nothing.
        using var clock = new ClockWatch();
        var token = TestContext.Current.CancellationToken;

        await DotnetRepositoryAsync(
            temp,
            testingPlatform: true,
            extension: false,
            (seeded, _) => new TestInvocation
            {
                Runner = seeded.Runner,
                Args = seeded.Args,
                WorkingDirectory = seeded.WorkingDirectory,
                FilterArg = seeded.FilterArg,
                Env = seeded.Env,
                SuccessPattern = seeded.SuccessPattern,
                CountPattern = seeded.CountPattern,
                Results = ["{resultsDir}/*.trx"],
            },
            projectsOwn: "    <TestingPlatformCommandLineArguments>--report-xunit-trx</TestingPlatformCommandLineArguments>\n");

        try
        {
            await BuildAsync(temp);

            var tested = await CliRunner.RunAsync(["test", "--no-build", "--json", "-C", temp.Path], token);

            Assert.True(tested.ExitCode == HarnessExit.CommandFailed, tested.StandardError + tested.StandardOutput);

            using var document = JsonDocument.Parse(tested.StandardOutput);
            var run = Path.Combine(document.RootElement.GetProperty("runDirectory").GetString()!, "debug");
            var leg = document.RootElement.GetProperty("legs")[0];
            var detail = leg.GetProperty("detail").GetString()!;
            var log = await File.ReadAllTextAsync(Path.Combine(run, "test.log"), token);
            var results = Path.Combine(run, "results", "test");

            Assert.Equal("failed", leg.GetProperty("verdict").GetString());
            Assert.True(
                Regex.IsMatch(log, "dssharness: (First|Second) asks its test application for xUnit v3's own report in its TestingPlatformCommandLineArguments, ")
                    || log.Contains("Running the ComputeRunArguments target to discover run commands failed for this project", StringComparison.Ordinal),
                log);
            Assert.Matches(
                "the TestingPlatformCommandLineArguments of '[^']*(First|Second)[.]csproj'.* the test applications for xUnit v3's own report, .*; MSBuild refused it before any test started",
                detail);
            Assert.Empty(Directory.Exists(results) ? Directory.EnumerateFiles(results, "*.trx", SearchOption.AllDirectories) : Enumerable.Empty<string>());
        }
        catch (Exception ex) when (clock.Explains(ex))
        {
            Assert.Skip($"Its builds did not run on an honest clock - {clock.Seen}: {ex.Message}");
        }
    }

    /// <summary>
    /// Two projects whose TestingPlatformCommandLineArguments name one file for xUnit v3's TRX, run one at a time in the one
    /// results directory the leg gives them and reads its results from: the second writes its report over the first's, and
    /// what is read says one project's tests alone. The leg is never passed on it: what MSBuild said as the tests started
    /// names each project, the property and the file, after the run - the targets file says where each report goes as it
    /// is, and the harness alone judges it.
    /// </summary>
    [Fact]
    public async Task ProjectsOwnArgumentsNamingOneReportFile_AreHeldAfterTheRun_NamingEachProjectAndTheFile()
    {
        using var temp = new TempDirectory();

        // A real build, ordered by the times of the files it writes: on a clock that steps, it proves nothing.
        using var clock = new ClockWatch();
        var token = TestContext.Current.CancellationToken;

        await DotnetRepositoryAsync(
            temp,
            testingPlatform: true,
            extension: false,
            (seeded, _) => new TestInvocation
            {
                Runner = seeded.Runner,
                Args = [.. seeded.Args!, DotnetTest.ParallelApplicationsOption, "1"],
                WorkingDirectory = seeded.WorkingDirectory,
                FilterArg = seeded.FilterArg,
                Env = seeded.Env,
                SuccessPattern = seeded.SuccessPattern,
                CountPattern = seeded.CountPattern,
                Results = ["{resultsDir}/*.trx"],
            },
            projectsOwn: "    <TestingPlatformCommandLineArguments>--report-xunit-trx --report-xunit-trx-filename one.trx</TestingPlatformCommandLineArguments>\n");

        try
        {
            await BuildAsync(temp);

            var tested = await CliRunner.RunAsync(["test", "--no-build", "--json", "-C", temp.Path], token);

            Assert.True(tested.ExitCode == LegExit.Unwitnessed, tested.StandardError + tested.StandardOutput);

            using var document = JsonDocument.Parse(tested.StandardOutput);
            var leg = document.RootElement.GetProperty("legs")[0];
            var results = Path.Combine(document.RootElement.GetProperty("runDirectory").GetString()!, "debug", "results", "test");

            Assert.Equal("unwitnessed", leg.GetProperty("verdict").GetString());
            Assert.Matches(
                "^its tests passed, and prove nothing of this leg: 2 test applications each wrote their report to '[^']*one[.]trx', as "
                    + "'--report-xunit-trx-filename' in the TestingPlatformCommandLineArguments of '[^']*First[.]csproj', "
                    + "'--report-xunit-trx-filename' in the TestingPlatformCommandLineArguments of '[^']*Second[.]csproj' name it, over the "
                    + "one before it, and the leg's results are read from that file, which says one application's tests alone; leave the "
                    + "file's name out, and each writes one of its own$",
                leg.GetProperty("detail").GetString());
            Assert.Equal(["one.trx"], Directory.EnumerateFiles(results, "*.trx", SearchOption.AllDirectories).Select(report => Path.GetFileName(report)));
        }
        catch (Exception ex) when (clock.Explains(ex))
        {
            Assert.Skip($"Its builds did not run on an honest clock - {clock.Seen}: {ex.Message}");
        }
    }

    /// <summary>
    /// A response file the leg's args hand the test applications after <c>--</c> is read from where <c>dotnet test</c> starts
    /// them - each project's RunWorkingDirectory, one directory for both here, as the build said it - never from where
    /// <c>dotnet test</c> starts, where no such file is: what it asks there, one file both applications would write their
    /// report to, which the leg's results read, is refused before any test runs, naming the option and the file, where they
    /// run one at a time in one directory. Where nothing says how many run at once, the .NET SDK 11 this test runs on gives
    /// each a folder of its own: both reports are kept, and the leg passes on every test they name.
    /// </summary>
    /// <param name="oneAtATime">Whether the leg's args ask for one application at a time.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AResponseFileTheApplicationsAreHanded_IsReadFromTheRunWorkingDirectoryTheirProjectsName(bool oneAtATime)
    {
        using var temp = new TempDirectory();

        // A real build, ordered by the times of the files it writes: on a clock that steps, it proves nothing.
        using var clock = new ClockWatch();
        var token = TestContext.Current.CancellationToken;

        temp.WriteFile("run/a.rsp", "--report-xunit-trx --report-xunit-trx-filename one.trx\n");

        await DotnetRepositoryAsync(
            temp,
            testingPlatform: true,
            extension: false,
            (seeded, _) => new TestInvocation
            {
                Runner = seeded.Runner,
                Args = [.. seeded.Args!, .. oneAtATime ? [DotnetTest.ParallelApplicationsOption, "1"] : Array.Empty<string>(), DotnetOptions.Ends, "@a.rsp"],
                WorkingDirectory = seeded.WorkingDirectory,
                FilterArg = seeded.FilterArg,
                Env = seeded.Env,
                SuccessPattern = seeded.SuccessPattern,
                CountPattern = seeded.CountPattern,
                Results = ["{resultsDir}/*.trx"],
            },
            projectsOwn: "    <RunWorkingDirectory>$(MSBuildProjectDirectory)/../run</RunWorkingDirectory>\n");

        try
        {
            await BuildAsync(temp);

            var tested = await CliRunner.RunAsync(["test", "--no-build", "--json", "-C", temp.Path], token);

            using var document = JsonDocument.Parse(tested.StandardOutput);
            var leg = document.RootElement.GetProperty("legs")[0];
            var results = Path.Combine(document.RootElement.GetProperty("runDirectory").GetString()!, "debug", "results", "test");

            if (!oneAtATime)
            {
                Assert.True(tested.ExitCode == HarnessExit.Success, tested.StandardError + tested.StandardOutput);
                Assert.Equal("passed", leg.GetProperty("verdict").GetString());
                Assert.Equal(
                    ["First/one.trx", "Second/one.trx"],
                    Directory.EnumerateFiles(results, "*.trx", SearchOption.AllDirectories)
                        .Select(report => Path.GetRelativePath(results, report).Replace('\\', '/').Split('/'))
                        .Select(parts => $"{parts[0]}/{parts[^1]}")
                        .Order(StringComparer.Ordinal));
                return;
            }

            Assert.True(tested.ExitCode == HarnessExit.CommandFailed, tested.StandardError + tested.StandardOutput);
            Assert.Equal(
                ("failed",
                    "The leg's 2 test applications each write their report to 'one.trx', as '--report-xunit-trx-filename' in 'a.rsp' "
                        + "names it, over the one before it, and its results are read from that file, which would say one application's "
                        + $"tests alone. No test was run. {DotnetTest.Sentence(DotnetTest.OwnReportFiles)}"),
                (leg.GetProperty("verdict").GetString(), leg.GetProperty("detail").GetString()));
            Assert.False(Directory.Exists(results) && Directory.EnumerateFiles(results, "*.trx", SearchOption.AllDirectories).Any());
        }
        catch (Exception ex) when (clock.Explains(ex))
        {
            Assert.Skip($"Its builds did not run on an honest clock - {clock.Seen}: {ex.Message}");
        }
    }

    /// <summary>
    /// Where the projects of the leg's build name different RunWorkingDirectories - each its own <c>run</c> - nothing says one
    /// directory a response file the args hand the applications is read from: <c>dotnet test</c> starts each application in
    /// its own, where each finds the file, and the tests run and pass, and prove nothing, naming the file.
    /// </summary>
    [Fact]
    public async Task AResponseFileTheApplicationsAreHanded_WhereTheirProjectsNameDifferentRunWorkingDirectories_ProvesNothing()
    {
        using var temp = new TempDirectory();

        // A real build, ordered by the times of the files it writes: on a clock that steps, it proves nothing.
        using var clock = new ClockWatch();
        var token = TestContext.Current.CancellationToken;

        // Only where each application starts: started anywhere else, it would refuse the file it cannot find.
        temp.WriteFile("First/run/a.rsp", "--no-progress\n");
        temp.WriteFile("Second/run/a.rsp", "--no-progress\n");

        await DotnetRepositoryAsync(
            temp,
            testingPlatform: true,
            extension: false,
            (seeded, _) => new TestInvocation
            {
                Runner = seeded.Runner,
                Args = [.. seeded.Args!, DotnetOptions.Ends, "@a.rsp"],
                WorkingDirectory = seeded.WorkingDirectory,
                FilterArg = seeded.FilterArg,
                Env = seeded.Env,
                SuccessPattern = seeded.SuccessPattern,
                CountPattern = seeded.CountPattern,
            },
            projectsOwn: "    <RunWorkingDirectory>run</RunWorkingDirectory>\n");

        try
        {
            await BuildAsync(temp);

            var tested = await CliRunner.RunAsync(["test", "--no-build", "--json", "-C", temp.Path], token);

            using var document = JsonDocument.Parse(tested.StandardOutput);
            var leg = document.RootElement.GetProperty("legs")[0];

            Assert.True(tested.ExitCode == LegExit.Unwitnessed, tested.StandardError + tested.StandardOutput);
            Assert.Equal(
                ("unwitnessed",
                    "its tests passed, and prove nothing of this leg: what its test applications are handed names '@a.rsp', which each "
                        + "reads from where dotnet test starts it - its project's RunWorkingDirectory - and the leg's build said no one "
                        + "such directory for them all, so what they read is not known"),
                (leg.GetProperty("verdict").GetString(), leg.GetProperty("detail").GetString()));
        }
        catch (Exception ex) when (clock.Explains(ex))
        {
            Assert.Skip($"Its builds did not run on an honest clock - {clock.Seen}: {ex.Message}");
        }
    }

    /// <summary>
    /// Where the leg's test args alone give the applications' RunWorkingDirectory - its build's do not - <c>dotnet test</c>
    /// starts them where the build did not say, where each finds the response file the args hand them, and the tests run
    /// and pass; what they were held to before the run was read where the build said they start, so they prove nothing,
    /// naming the file and where the run's own records say they started.
    /// </summary>
    [Fact]
    public async Task AResponseFileTheApplicationsAreHanded_WhereTheTestsAloneGiveTheirRunWorkingDirectory_ProvesNothing()
    {
        using var temp = new TempDirectory();

        // A real build, ordered by the times of the files it writes: on a clock that steps, it proves nothing.
        using var clock = new ClockWatch();
        var token = TestContext.Current.CancellationToken;
        var run = temp.Combine("run");

        // Only where the tests' own property starts them: started where the build said, each would refuse the file it cannot find.
        temp.WriteFile("run/a.rsp", "--no-progress\n");

        await DotnetRepositoryAsync(
            temp,
            testingPlatform: true,
            extension: false,
            (seeded, _) => new TestInvocation
            {
                Runner = seeded.Runner,
                Args = [.. seeded.Args!, $"-p:RunWorkingDirectory={run}", DotnetOptions.Ends, "@a.rsp"],
                WorkingDirectory = seeded.WorkingDirectory,
                FilterArg = seeded.FilterArg,
                Env = seeded.Env,
                SuccessPattern = seeded.SuccessPattern,
                CountPattern = seeded.CountPattern,
            });

        try
        {
            await BuildAsync(temp);

            var tested = await CliRunner.RunAsync(["test", "--no-build", "--json", "-C", temp.Path], token);

            using var document = JsonDocument.Parse(tested.StandardOutput);
            var leg = document.RootElement.GetProperty("legs")[0];

            Assert.True(tested.ExitCode == LegExit.Unwitnessed, tested.StandardError + tested.StandardOutput);
            Assert.Equal(
                ("unwitnessed",
                    "its tests passed, and prove nothing of this leg: what its test applications are handed names '@a.rsp', which each "
                        + "reads from where dotnet test starts it - its project's RunWorkingDirectory - and the run started them in "
                        + $"'{run}', not where the leg's build said, so what they read is not known"),
                (leg.GetProperty("verdict").GetString(), leg.GetProperty("detail").GetString()));
        }
        catch (Exception ex) when (clock.Explains(ex))
        {
            Assert.Skip($"Its builds did not run on an honest clock - {clock.Seen}: {ex.Message}");
        }
    }

    /// <summary>
    /// xUnit v3's own executable, on its own command line, runs in three shards every test of its run that was not split, by
    /// name and by count.
    /// </summary>
    [Fact]
    public async Task AnXunitExecutablesShards_OnItsOwnCommandLine_AreItsRunThatWasNotSplit()
    {
        using var temp = new TempDirectory();

        // A real build, ordered by the times of the files it writes: on a clock that steps, it proves nothing.
        using var clock = new ClockWatch();

        await DotnetRepositoryAsync(
            temp,
            testingPlatform: false,
            extension: false,
            (_, dotnet) => new TestInvocation
            {
                Runner = dotnet,
                Args = ["exec", "{buildDir}/bin/First/debug/First.dll", "-result-trx", "{resultsDir}/whole.trx"],
                FilterArg = "-class",
                SuccessPattern = "Errors: 0, Failed: 0",
                CountPattern = @"Total: (?<total>\d+)",
            });

        try
        {
            await BuildAsync(temp);

            var whole = await TestedAsync(temp, HarnessExit.Success, "*.trx");
            var split = await TestedAsync(temp, HarnessExit.Success, "*.trx", "--shards", "3");

            Assert.Equal(FirstReports, whole.Reported);
            Assert.Equal(whole.Reported, split.Reported);
            Assert.Equal(((int?)7, (int?)7), (whole.Count, split.Count));
            Assert.Equal((3, 5, 6), Shards(split));
        }
        catch (Exception ex) when (clock.Explains(ex))
        {
            Assert.Skip($"Its builds did not run on an honest clock - {clock.Seen}: {ex.Message}");
        }
    }

    /// <summary>
    /// ctest, as init seeds it, runs four shards whose reports together are the run that was not split, whatever its tests
    /// are named. One of them fails, so its shard and the leg are red, the failure named with its shard; an empty selection
    /// runs nothing and fails.
    /// </summary>
    [Fact]
    public async Task CtestsShards_AreItsRunThatWasNotSplit_AndTheRedOneNamesItsFailure()
    {
        var harness = new HarnessFactory();

        BuildTools.Need(harness.ProcessRunner, "a build of the leg and a real run of ctest", "cmake", "ctest");

        using var temp = new TempDirectory();
        var seeded = DefaultConfigFactory.Create([new DetectedProject("cmake", ".", "CMakeLists.txt")], harness.Platform.PlatformKey, harness.Platform.Processor);

        // The tests the project declares, which its configure writes for ctest to read.
        string[] names = ["plain", "with spaces", "a+b(c)[d]", "x;y", "fails", "Plain", "dollar$", "Réservé 你好"];

        await RepositoryAsync(
            temp,
            seeded.Projects.Single().Test!.All!,
            string.Concat(names.Select(name => $"add_test([=[{name}]=] \"cmake\" \"-E\" \"{(name == "fails" ? "false" : "true")}\")\n")));

        var whole = await TestedAsync(temp, HarnessExit.CommandFailed, "*.xml");
        var split = await TestedAsync(temp, HarnessExit.CommandFailed, "*.xml", "--shards", "4");
        var none = await TestedAsync(temp, HarnessExit.CommandFailed, "*.xml", "--shards", "4", "--filter", "nothing-is-named-so");

        Assert.Equal(names.Order(StringComparer.Ordinal), whole.Reported);
        Assert.Equal(whole.Reported, split.Reported);
        Assert.Equal(((int?)8, (int?)8), (whole.Count, split.Count));
        Assert.Equal((4, 8, 8), Shards(split));

        var red = Assert.Single(split.Leg.GetProperty("shards").GetProperty("ran").EnumerateArray(), shard => shard.GetProperty("verdict").GetString() != "passed");
        var index = red.GetProperty("index").GetInt32();
        var failure = Assert.Single(split.Leg.GetProperty("digest").GetProperty("failures").EnumerateArray());

        Assert.Equal(("failed", $"test.s{index}of4"), (red.GetProperty("verdict").GetString(), split.Leg.GetProperty("tailPhase").GetString()));
        Assert.Equal(("fails", index, 4), (failure.GetProperty("id").GetString(), failure.GetProperty("shard").GetProperty("index").GetInt32(), failure.GetProperty("shard").GetProperty("count").GetInt32()));

        Assert.Empty(none.Reported);
        Assert.Contains("No test was run.", none.Leg.GetProperty("detail").GetString(), StringComparison.Ordinal);
    }

    /// <summary>
    /// A shard that holds nothing but a disabled test of ctest's passes, its test reported, as the whole run does: ctest
    /// says it found no test there, and prints no summary for the success pattern to match. Where every test is disabled,
    /// the listing says so, and the leg is red before any shard runs, as its whole run is red: one shard run alone too.
    /// </summary>
    [Fact]
    public async Task AShardOfADisabledTestAlone_PassesWhereTheWholeRunDoes()
    {
        var harness = new HarnessFactory();

        BuildTools.Need(harness.ProcessRunner, "a build of the leg and a real run of ctest", "cmake", "ctest");

        using var temp = new TempDirectory();
        var seeded = DefaultConfigFactory.Create([new DetectedProject("cmake", ".", "CMakeLists.txt")], harness.Platform.PlatformKey, harness.Platform.Processor);
        const string off = "add_test(off \"cmake\" \"-E\" \"false\")\nset_tests_properties(off PROPERTIES DISABLED TRUE)\n";

        await RepositoryAsync(temp, seeded.Projects.Single().Test!.All!, off + "add_test(on \"cmake\" \"-E\" \"true\")\n");

        var whole = await TestedAsync(temp, HarnessExit.Success, "*.xml");
        var split = await TestedAsync(temp, HarnessExit.Success, "*.xml", "--shards", "2");
        var alone = await TestedAsync(temp, HarnessExit.Success, "*.xml", "--shards", "2", "--shard", "1");

        Assert.Equal(["off", "on"], whole.Reported);
        Assert.Equal(whole.Reported, split.Reported);
        Assert.Equal((2, 2, 2), Shards(split));
        Assert.Equal((whole.Count, 1), (split.Count, whole.Count));
        Assert.Equal(["off"], alone.Reported);

        // Two disabled tests and no other, as a project comes to declare them: built again, as the leg's tests are run without building.
        temp.WriteFile("CMakeLists.txt", NoLanguage + off + off.Replace("off", "dark", StringComparison.Ordinal));
        await BuildAsync(temp);

        var dark = await TestedAsync(temp, HarnessExit.CommandFailed, "*.xml");

        Assert.Equal(["dark", "off"], dark.Reported);
        Assert.Equal("failed", dark.Leg.GetProperty("verdict").GetString());

        foreach (string[] shard in (string[][])[[], ["--shard", "1"]])
        {
            var darkShards = await TestedAsync(temp, HarnessExit.CommandFailed, "*.xml", ["--shards", "2", .. shard]);

            Assert.Empty(darkShards.Reported);
            Assert.Equal(
                ("failed",
                    "ctest lists 2 test(s) of the leg's build that its command chooses, and says it would run none of them: each is skipped or "
                    + "disabled, or runs only where that is asked for. No test was run."),
                (darkShards.Leg.GetProperty("verdict").GetString(), darkShards.Leg.GetProperty("detail").GetString()));
        }
    }

    /// <summary>
    /// On a machine that takes one process unit, the shards of two commands in two repositories, each with two legs at
    /// once, run one at a time - every test holds one file for itself as it runs, and fails where another has it - and both
    /// commands end: no leg, which holds its heavy slot while its shards wait, keeps another's from their turn.
    /// </summary>
    [Fact]
    public async Task EveryCommandsShards_RunOneAtATime_WhereTheMachineTakesOneProcessUnit()
    {
        var harness = new HarnessFactory();

        BuildTools.Need(harness.ProcessRunner, "a build of the legs and a real run of ctest", "cmake", "ctest");

        using var machine = new TempDirectory();
        using var first = new TempDirectory();
        using var second = new TempDirectory();
        var alone = machine.WriteFile(
            "alone.cmake",
            """
            file(LOCK "${CMAKE_CURRENT_LIST_DIR}/held" GUARD PROCESS RESULT_VARIABLE held TIMEOUT 0)
            if(NOT held EQUAL 0)
              message(FATAL_ERROR "another shard is running: ${held}")
            endif()
            execute_process(COMMAND "${CMAKE_COMMAND}" -E sleep 0.2)
            """).Replace('\\', '/');
        var admission = new AdmissionSettings { HeavyLegs = 4, Processes = 1, PollSeconds = 1, MaxMemoryPercent = 100, SettleSeconds = [0, 0], MaxWaitMinutes = 5 };
        var state = CliRunner.OwnUserState(machine.Combine("state"));
        var declared = string.Concat(Enumerable.Range(1, 3).Select(test => $"add_test(test{test} \"cmake\" \"-P\" \"{alone}\")\n"));

        foreach (var repository in (TempDirectory[])[first, second])
        {
            await RepositoryAsync(
                repository,
                new TestInvocation { Runner = Ctest.Program, Args = ["--test-dir", "{buildDir}", "--output-on-failure", "-j", "1"], SuccessPattern = "tests passed" },
                declared,
                admission,
                setUp: null,
                outputs: null,
                "debug",
                "release");
        }

        var ran = await Task.WhenAll(((TempDirectory[])[first, second]).Select(repository => CliRunner.RunAsync(
            ["test", "--no-build", "--shards", "3", "--json", "-C", repository.Path],
            TestContext.Current.CancellationToken,
            environment: state)));

        foreach (var tested in ran)
        {
            Assert.True(tested.ExitCode == HarnessExit.Success, tested.StandardError + tested.StandardOutput);

            using var document = JsonDocument.Parse(tested.StandardOutput);

            Assert.Equal(
                [3, 3],
                document.RootElement.GetProperty("legs").EnumerateArray().Select(leg => leg.GetProperty("shards").GetProperty("ran").GetArrayLength()));
        }

        // Nothing is left holding a slot or waiting for one.
        var record = Path.Combine(machine.Combine("state"), MachineDispatchQueue.FileNameFor(harness.Platform.MachineId.Id));

        Assert.True(File.Exists(MachineDispatchQueue.ProcessPathFor(record)));
        Assert.Empty(AdmissionKit.Read(record));
        Assert.Empty(AdmissionKit.Read(MachineDispatchQueue.ProcessPathFor(record)));
    }

    /// <summary>
    /// A leg's set-ups come up once, before the first of its shards, and go down once, after the last, however many it
    /// runs: every shard runs over the one instance of each.
    /// </summary>
    [Fact]
    public async Task ALegsSetUps_ComeUpOnce_AroundAllItsShards()
    {
        var harness = new HarnessFactory();

        BuildTools.Need(harness.ProcessRunner, "a build of the leg and a real run of ctest", "cmake", "ctest");

        using var temp = new TempDirectory();
        var log = temp.Combine(SetUpScripts.LogName).Replace('\\', '/');
        var said = temp.WriteFile("said.cmake", $"file(LOCK \"{log}.lock\")\nfile(APPEND \"{log}\" \"tested\\n\")\n").Replace('\\', '/');

        SetUpScripts.Write(temp.Path);
        await RepositoryAsync(
            temp,
            new TestInvocation
            {
                Runner = Ctest.Program,
                Args = ["--test-dir", "{buildDir}", "--output-on-failure"],
                SuccessPattern = "tests passed",
                SetUp = ["db"],
            },
            string.Concat(Enumerable.Range(1, 3).Select(test => $"add_test(test{test} \"cmake\" \"-P\" \"{said}\")\n")),
            setUp: ("db", SetUpScripts.SetUp("db")));

        var tested = await TestedAsync(temp, HarnessExit.Success, "*.xml", LegSetUps.Option, "--shards", "3");

        Assert.Equal((3, 3, 3), Shards(tested));
        Assert.Equal<string>(["up-db", "tested", "tested", "tested", "down-db"], SetUpScripts.Logged(temp.Path));
    }

    /// <summary>How many shards ran, how many units they were dealt, and how many tests.</summary>
    private static (int Ran, int Units, int? Tests) Shards((JsonElement Leg, IReadOnlyList<string> Reported, int? Count, string Said) tested)
    {
        var shards = tested.Leg.GetProperty("shards");
        var ran = shards.GetProperty("ran").EnumerateArray().ToList();

        return (ran.Count, shards.GetProperty("units").GetInt32(), ran.Sum(shard => shard.GetProperty("tests").GetInt32()));
    }

    /// <summary>
    /// Tests the repository's leg with <paramref name="options"/>, and gives its line, every test its reports hold - each as
    /// often as they do, in order - how many tests it counted, and what was said.
    /// </summary>
    private static async Task<(JsonElement Leg, IReadOnlyList<string> Reported, int? Count, string Said)> TestedAsync(
        TempDirectory temp,
        int exit,
        string reports,
        params string[] options)
        => (await EndedAsync(temp, [exit], reports, options)).Tested;

    /// <summary>
    /// Tests the repository's leg with <paramref name="options"/> as <see cref="TestedAsync"/> does, where it may end with any
    /// of <paramref name="exits"/> - as a shard run alone fails only where it was dealt a test that fails, which is the
    /// dealer's to say - and gives which it ended with too.
    /// </summary>
    private static async Task<(int Exit, (JsonElement Leg, IReadOnlyList<string> Reported, int? Count, string Said) Tested)> EndedAsync(
        TempDirectory temp,
        IReadOnlyCollection<int> exits,
        string reports,
        IReadOnlyList<string> options,
        IReadOnlyDictionary<string, string?>? environment = null)
    {
        var tested = await CliRunner.RunAsync(["test", "--no-build", "--json", .. options, "-C", temp.Path], TestContext.Current.CancellationToken, environment: environment);

        Assert.True(exits.Contains(tested.ExitCode), tested.StandardError + tested.StandardOutput);

        using var document = JsonDocument.Parse(tested.StandardOutput);
        var leg = document.RootElement.GetProperty("legs")[0].Clone();
        var results = Path.Combine(document.RootElement.GetProperty("runDirectory").GetString()!, "debug", "results", "test");

        return (
            tested.ExitCode,
            (leg,
                ReportedUnder(results, reports),
                leg.TryGetProperty("testCount", out var count) ? count.GetInt32() : null,
                tested.StandardError));
    }

    /// <summary>
    /// Every test the <paramref name="reports"/> under <paramref name="results"/> hold, by the name its report gives it without
    /// the file that holds it (<see cref="ReportedTest.Joined"/>), each as often as they do, in order -
    /// save what <c>dotnet test</c> merges the applications' reports into (<see cref="TestingPlatformShards.MergedReports"/>),
    /// which repeats them and sits under each run's own directory: the leg's, where it was not split, or a shard's. No other
    /// runner of these rows makes one. That a file was loaded is none.
    /// </summary>
    private static IReadOnlyList<string> ReportedUnder(string results, string reports)
    {
        var merged = new TestingPlatformShards().MergedReports;
        var reported = new List<ReportedTest>();

        foreach (var report in Directory.EnumerateFiles(results, reports, SearchOption.AllDirectories))
        {
            if (merged is not null && Path.GetRelativePath(results, report).Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Contains(merged, StringComparer.Ordinal))
            {
                continue;
            }

            Assert.Null(ResultFiles.ReadTests(() => File.OpenRead(report), reported.Add));
        }

        return [.. reported.Where(test => !test.Loaded).Select(test => test.Joined).Order(StringComparer.Ordinal)];
    }

    /// <summary>Every test <paramref name="reports"/> hold, named as <see cref="ReportedUnder"/> names it, each as often as they do, in order; that a file was loaded is none.</summary>
    private static IReadOnlyList<string> ReportedIn(IEnumerable<string> reports)
    {
        var reported = new List<ReportedTest>();

        foreach (var report in reports)
        {
            Assert.Null(ResultFiles.ReadTests(() => File.OpenRead(report), reported.Add));
        }

        return [.. reported.Where(test => !test.Loaded).Select(test => test.Joined).Order(StringComparer.Ordinal)];
    }

    /// <summary>Builds the repository's legs, as the harness does.</summary>
    private static async Task BuildAsync(TempDirectory temp)
    {
        var built = await CliRunner.RunAsync(["build", "-C", temp.Path], TestContext.Current.CancellationToken);

        Assert.True(built.ExitCode == HarnessExit.Success, built.StandardError + built.StandardOutput);
    }

    /// <summary>A CMake project that declares no language and its tests, so building it needs CMake and no compiler; its one output is what its configure writes for ctest.</summary>
    private const string NoLanguage = "cmake_minimum_required(VERSION 3.20)\nproject(app NONE)\nenable_testing()\n";

    /// <summary>What the configure of <see cref="NoLanguage"/> writes, which is all ctest reads of a build.</summary>
    private static readonly BuildOutput[] CtestFile = ["CTestTestfile.cmake"];

    /// <summary>
    /// The toolchain file the leg's names, as a toolchain CMake builds with names a compiler: one that names none, for a
    /// project of no language needs none, and one of a language takes the first CMake finds.
    /// </summary>
    private const string NoCompiler = "no-compiler.cmake";

    /// <summary>
    /// A repository with a leg for each configuration of <paramref name="builds"/> - one, where none is given - of a CMake
    /// project that declares no language (<see cref="NoLanguage"/>), built by the harness so that its tests, run without
    /// building, are witnessed on the build it made: a leg's tests prove nothing of a build directory no recorded build
    /// made. What ctest runs is what <paramref name="declared"/> adds to the project, as a real one's configure writes it;
    /// <see langword="null"/> where the project brings its own CMake project, which its leg builds for itself, and whose
    /// outputs are then <paramref name="outputs"/>. The leg's tests are <paramref name="tests"/>, its machine admits by
    /// <paramref name="admission"/>, and it declares <paramref name="setUp"/>.
    /// </summary>
    private static async Task RepositoryAsync(
        TempDirectory temp,
        TestInvocation tests,
        string? declared,
        AdmissionSettings? admission = null,
        (string Name, SetUpConfig SetUp)? setUp = null,
        IReadOnlyList<BuildOutput>? outputs = null,
        params string[] builds)
    {
        var harness = new HarnessFactory();
        var config = new HarnessConfig
        {
            // No generator of its own: CMake takes the machine's, as a project with nothing to compile needs none whose
            // dependency records are read (a Ninja build with no object is unmeasured, as nothing shows it recorded headers).
            Toolchains = { ["cc"] = new ToolchainConfig { Platforms = [harness.Platform.PlatformKey], CacheVars = { ["CMAKE_TOOLCHAIN_FILE"] = NoCompiler } } },
            Projects = { new ProjectConfig { Name = "app", Type = "cmake", Path = ".", BuildOutputs = declared is null ? [.. outputs ?? []] : [.. CtestFile], Test = new TestConfig { All = tests } } },
            Defaults = new HarnessDefaults { Admission = admission },
        };

        if (setUp is { } named)
        {
            config.SetUp[named.Name] = named.SetUp;
        }

        foreach (var build in builds is [] ? ["debug"] : builds)
        {
            config.BuildConfigs[build] = new BuildConfiguration();
            config.Legs[build] = new LegConfig { Os = harness.Platform.PlatformKey, Processor = harness.Platform.Processor, Config = build, Toolchain = "cc" };
        }

        if (declared is not null)
        {
            temp.WriteFile("CMakeLists.txt", NoLanguage + declared);
        }

        temp.WriteFile(NoCompiler, "# Names no compiler: a project of no language needs none, and one of a language takes the first CMake finds.\n");

        await harness.InitializeHarnessAsync(temp.Path, TestContext.Current.CancellationToken, config);

        // Committed where a set-up is declared: a run's set-ups are read as the tree's HEAD holds them.
        if (setUp is not null)
        {
            await harness.CommitAllAsync(temp.Path, "harness", TestContext.Current.CancellationToken);
        }

        if (declared is not null)
        {
            await BuildAsync(temp);
        }
    }

    /// <summary>nuget.org's index, the one source a machine that says packages may be fetched restores from.</summary>
    private const string NuGetOrg = "https://api.nuget.org/v3/index.json";

    /// <summary>
    /// The NuGet configuration the .NET fixture restores under (<see cref="DotnetRepositoryAsync"/>): the machine's own
    /// sources cleared, whatever its settings add, disable or map, and then none - so a package is taken only from what the
    /// machine keeps of it, and one it keeps not fails the restore, nothing being ever fetched - or nuget.org alone, where
    /// the machine says a test's restore may fetch packages (<see cref="BuildTools.MayFetch(bool)"/>): a continuous
    /// integration runner, and no developer's machine.
    /// </summary>
    /// <param name="mayFetch">Whether the machine says a test's restore may fetch packages.</param>
    internal static string NuGetConfig(bool mayFetch) => $"""
        <configuration>
          <packageSources>
            <clear />
        {(mayFetch ? $"            <add key=\"nuget.org\" value=\"{NuGetOrg}\" />" : string.Empty)}
          </packageSources>
          <disabledPackageSources>
            <clear />
          </disabledPackageSources>
          <packageSourceMapping>
            <clear />
          </packageSourceMapping>
        </configuration>

        """;

    /// <summary>
    /// The .NET fixture's NuGet configuration clears the machine's own sources and then names none, unless the machine says
    /// a test's restore may fetch packages (<see cref="BuildTools.MayFetch(bool)"/>): a package is restored only from what
    /// the machine keeps of it, and one it keeps not fails the restore, so nothing is ever fetched here, whatever the
    /// machine's settings add, disable or map.
    /// </summary>
    /// <param name="mayFetch">Whether the machine says packages may be fetched.</param>
    /// <param name="sources">What the configuration ends by naming, after clearing the machine's own.</param>
    [Theory]
    [InlineData(false, "")]
    [InlineData(true, "            <add key=\"nuget.org\" value=\"https://api.nuget.org/v3/index.json\" />")]
    public void TheDotnetFixturesNuGetConfig_NamesNoSource_UnlessTheMachineSaysPackagesMayBeFetched(bool mayFetch, string sources)
        => Assert.Equal(
            $"""
            <configuration>
              <packageSources>
                <clear />
            {sources}
              </packageSources>
              <disabledPackageSources>
                <clear />
              </disabledPackageSources>
              <packageSourceMapping>
                <clear />
              </packageSourceMapping>
            </configuration>

            """,
            NuGetConfig(mayFetch));

    /// <summary>
    /// Under the fixture's configuration with no source (<see cref="NuGetConfig"/>), a restore takes only what the machine
    /// keeps: a project naming a package no cache holds fails its restore, naming it, and the package is not in the
    /// machine's packages folder afterwards. Needs dotnet; restores once, offline.
    /// </summary>
    [Fact]
    public async Task APackageTheMachineKeepsNot_FailsTheRestore_AndIsInNoCacheAfterwards()
    {
        var harness = new HarnessFactory();

        BuildTools.Need(harness.ProcessRunner, "a real restore", "dotnet");

        using var temp = new TempDirectory();

        temp.WriteFile("nuget.config", NuGetConfig(false));
        temp.WriteFile(
            "Proof.csproj",
            """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net$(BundledNETCoreAppTargetFrameworkVersion)</TargetFramework>
                <NuGetAudit>false</NuGetAudit>
              </PropertyGroup>
              <ItemGroup>
                <PackageReference Include="DssHarness.Proof.NeverCached" Version="1.0.0" />
              </ItemGroup>
            </Project>

            """);

        using var artifacts = new TempDirectory();
        var restored = await harness.ProcessRunner.RunAsync(
            new ProcessRequest
            {
                FileName = TestHost.DotnetExecutable,
                Arguments = ["restore", "Proof.csproj", "--artifacts-path", artifacts.Path, "-nodeReuse:false"],
                WorkingDirectory = temp.Path,
                Timeout = TimeSpan.FromMinutes(5),
            },
            TestContext.Current.CancellationToken);
        var said = restored.StandardOutput + restored.StandardError;

        Assert.NotEqual(0, restored.ExitCode);
        Assert.Contains("DssHarness.Proof.NeverCached", said, StringComparison.Ordinal);

        var kept = Environment.GetEnvironmentVariable("NUGET_PACKAGES") is { Length: > 0 } packages
            ? packages
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".nuget", "packages");

        Assert.False(Directory.Exists(Path.Combine(kept, "dssharness.proof.nevercached")));
    }

    /// <summary>
    /// A repository of two .NET test projects in a solution, with one leg, tested as <paramref name="tests"/> makes of what
    /// init seeds. Their packages are restored here first, only from what this machine keeps of them unless it says they may
    /// be fetched (<see cref="NuGetConfig"/>). Where the restore fails the test is skipped, for want of packages the machine
    /// keeps not - and fails where they may be fetched (<see cref="BuildTools.LacksPackages(string)"/>).
    /// </summary>
    /// <param name="temp">Where it is made.</param>
    /// <param name="testingPlatform">
    /// Whether <c>dotnet test</c> runs it on Microsoft.Testing.Platform, its projects being xUnit v3's. On VSTest they are
    /// xUnit v2's, unless <paramref name="tests"/> runs no <c>dotnet test</c>, which takes xUnit v3's as they are by themselves.
    /// </param>
    /// <param name="extension">Whether the projects reference the platform's own TRX extension.</param>
    /// <param name="tests">The leg's invocation, of the one init seeds and of the program that runs <c>dotnet</c>.</param>
    /// <param name="projectsOwn">What each project sets besides, as lines of its property group.</param>
    private static async Task DotnetRepositoryAsync(
        TempDirectory temp,
        bool testingPlatform,
        bool extension,
        Func<TestInvocation, string, TestInvocation> tests,
        string projectsOwn = "")
    {
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;

        BuildTools.Need(harness.ProcessRunner, "a real run of dotnet test", "dotnet");

        var seeded = DefaultConfigFactory
            .Create([new DetectedProject("dotnet", Solution, Solution, testingPlatform)], harness.Platform.PlatformKey, harness.Platform.Processor)
            .Projects.Single();
        var invocation = tests(seeded.Test!.All!, TestHost.DotnetExecutable);
        var alone = !invocation.Args!.Contains("test", StringComparer.Ordinal);

        string[] packages =
        [
            .. testingPlatform || alone
                ? (string[])["xunit.v3.mtp-v2 4.0.4"]
                : ["Microsoft.NET.Test.Sdk 18.13.0", "xunit 2.9.3", "xunit.runner.visualstudio 4.0.2"],
            .. extension ? (string[])["Microsoft.Testing.Extensions.TrxReport 2.5.3"] : [],
        ];
        var references = string.Concat(packages
            .Select(package => package.Split(' '))
            .Select(package => $"    <PackageReference Include=\"{package[0]}\" Version=\"{package[1]}\" />\n"));
        var executable = testingPlatform || alone
            ? $"    <OutputType>Exe</OutputType>\n    <UseMicrosoftTestingPlatformRunner>{(alone ? "false" : "true")}</UseMicrosoftTestingPlatformRunner>\n"
            : string.Empty;

        await harness.InitializeHarnessAsync(
            temp.Path,
            token,
            new HarnessConfig
            {
                BuildConfigs = { ["debug"] = new BuildConfiguration { DotnetConfiguration = "Debug" } },
                Projects =
                {
                    new ProjectConfig
                    {
                        Name = seeded.Name,
                        Type = seeded.Type,
                        Path = seeded.Path,
                        BuildOutputs = [.. new[] { "First", "Second" }.Select(name => (BuildOutput)$"bin/{name}/{BuildOutput.ConfigDirectoryPlaceholder}/{name}.dll")],
                        Test = new TestConfig { All = invocation },
                    },
                },
                Legs = { ["debug"] = new LegConfig { Os = harness.Platform.PlatformKey, Processor = harness.Platform.Processor, Project = seeded.Name, Config = "debug" } },
            });

        foreach (var (name, source) in ((string, string)[])[("First", FirstTests), ("Second", SecondTests)])
        {
            temp.WriteFile($"{name}/{name}.cs", source + "\n");
            temp.WriteFile(
                $"{name}/{name}.csproj",
                $"""
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFramework>net$(BundledNETCoreAppTargetFrameworkVersion)</TargetFramework>
                    <NuGetAudit>false</NuGetAudit>
                {executable}{projectsOwn}  </PropertyGroup>
                  <ItemGroup>
                {references}  </ItemGroup>
                </Project>

                """);
        }

        temp.WriteFile(Solution, "<Solution>\n  <Project Path=\"First/First.csproj\" />\n  <Project Path=\"Second/Second.csproj\" />\n</Solution>\n");

        // No source unless the machine says a test's restore may fetch: a package this machine keeps is asked of none, and
        // one it keeps not fails the restore. No developer's machine fetches anything.
        temp.WriteFile("nuget.config", NuGetConfig(BuildTools.MayFetch()));

        if (testingPlatform)
        {
            temp.WriteFile("global.json", "{ \"test\": { \"runner\": \"Microsoft.Testing.Platform\" } }\n");
        }

        // Ignored, as a repository ignores its builds: committed, a build's own files would be inputs it changes.
        File.AppendAllText(temp.Combine(".gitignore"), "build/\nbin/\nobj/\n");
        await harness.CommitAllAsync(temp.Path, "two projects of tests", token);
        await RestoredAsync(harness, temp, string.Join(", ", packages));
    }

    /// <summary>
    /// Restores the solution of <paramref name="temp"/>, as its own NuGet configuration says (<see cref="NuGetConfig"/>). Where
    /// it fails the test is skipped, for want of packages the machine keeps not - and fails where they may be fetched
    /// (<see cref="BuildTools.LacksPackages(string)"/>).
    /// </summary>
    /// <param name="harness">What runs it.</param>
    /// <param name="temp">Where the solution is.</param>
    /// <param name="packages">The packages it names, as the skip says them.</param>
    private static async Task RestoredAsync(HarnessFactory harness, TempDirectory temp, string packages)
    {
        using var artifacts = new TempDirectory();
        var restored = await harness.ProcessRunner.RunAsync(
            new ProcessRequest
            {
                FileName = TestHost.DotnetExecutable,
                Arguments = ["restore", Solution, "--artifacts-path", artifacts.Path, "-nodeReuse:false"],
                WorkingDirectory = temp.Path,
                Timeout = TimeSpan.FromMinutes(5),
            },
            TestContext.Current.CancellationToken);

        if (restored.ExitCode != 0)
        {
            BuildTools.LacksPackages($"This machine could not restore {packages}: {restored.StandardOutput.Trim()} {restored.StandardError.Trim()}");
        }
    }
}
