using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;
using DssHarness.Core.Runs;
using DssHarness.Core.Testing;
using DssHarness.Core.Testing.Shards;

namespace DssHarness.Tests;

/// <summary>
/// The test applications of a <c>dotnet test</c> on Microsoft.Testing.Platform that write xUnit v3's own report, run beside
/// each other with a folder each where the .NET SDK gives them one, and one at a time where it does not.
/// </summary>
public sealed partial class TestServiceTests
{
    /// <summary>
    /// From the .NET SDK 11 on, by the version <c>dotnet</c> names, each application is given a folder of its own and as many
    /// run at once as the leg has cores; before it, where no version is named, and where the applications are handed their
    /// results directory, which no layout moves, they run one at a time. The option is never tried to find out.
    /// </summary>
    /// <param name="sdk">What <c>dotnet --version</c> says.</param>
    /// <param name="handed">What follows the invocation's own args.</param>
    /// <param name="given">What dotnet test is given for it, last of its own.</param>
    [Theory]
    [InlineData("11.0.101", new string[0], new[] { "--results-directory-layout", "per-module", "--max-parallel-test-modules", "6" })]
    [InlineData("12.0.100-preview.1", new string[0], new[] { "--results-directory-layout", "per-module", "--max-parallel-test-modules", "6" })]
    [InlineData("10.0.116", new string[0], new[] { "--max-parallel-test-modules", "1" })]
    [InlineData("", new string[0], new[] { "--max-parallel-test-modules", "1" })]
    [InlineData("11.0.101", new[] { "--", "--results-directory", "theirs" }, new[] { "--max-parallel-test-modules", "1" })]
    public async Task ApplicationsThatWriteXunitsReport_RunBesideEachOther_OnlyWhereTheSdkGivesEachAFolder(string sdk, string[] handed, string[] given)
    {
        using var temp = new TempDirectory();

        temp.WriteFile(Fixture, "fixture");
        temp.WriteFile("global.json", """{ "test": { "runner": "Microsoft.Testing.Platform" } }""");

        var runner = new ScriptedRunner(() => Task.CompletedTask, 0, "tests passed") { Sdk = sdk };
        var result = await Service(new HarnessFactory(), runner).RunAsync(
            Config(),
            Request(temp, new TestInvocation { Runner = "dotnet", Args = ["test", "--report-xunit-trx", "--results-directory", "{resultsDir}", .. handed], SuccessPattern = "tests passed" }),
            TestContext.Current.CancellationToken);

        Assert.Equal(["test", "--report-xunit-trx", "--results-directory", ResultsDirectory(temp), .. given, .. handed], runner.Started!.Arguments);
        Assert.Equal(runner.Started.Arguments, result.Command.Arguments);
    }

    /// <summary>
    /// Of applications with a folder each - two of them of projects of one name, which the SDK tells apart by a digest - the
    /// leg's results are read as if each had written to the directory itself, by a pattern as by a file's name: the red one's
    /// test is named beside the green ones', and none is said to write over another.
    /// </summary>
    /// <param name="results">What the leg's results name.</param>
    [Theory]
    [InlineData("{resultsDir}/*.trx")]
    [InlineData("r.trx")]
    [InlineData("{resultsDir}/**/*.trx")]
    public async Task ApplicationsWithAFolderEach_HaveTheirReportsRead_TheRedOneBesideTheGreen(string results)
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();

        temp.WriteFile(Fixture, "fixture");
        temp.WriteFile("global.json", """{ "test": { "runner": "Microsoft.Testing.Platform" } }""");
        _ = Says(temp, factory, made: ["T.dll", "U.dll", "V.dll"]);

        void Wrote(string folder, string test, bool red)
        {
            var directory = Path.Combine(ResultsDirectory(temp), folder, "net11.0_x64");

            Directory.CreateDirectory(directory);
            File.WriteAllText(
                Path.Combine(directory, "r.trx"),
                $"""
                <TestRun xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010"><Results>
                <UnitTestResult testName="{test}" testId="1" outcome="{(red ? "Failed" : "Passed")}">{(red ? "<Output><ErrorInfo><Message>broke</Message></ErrorInfo></Output>" : string.Empty)}</UnitTestResult>
                </Results><TestDefinitions><UnitTest name="{test}" id="1"><TestMethod className="{test[..test.IndexOf('.', StringComparison.Ordinal)]}" name="{test[(test.IndexOf('.', StringComparison.Ordinal) + 1)..]}" codeBase="C:\build\{folder.Split('_')[0]}.dll" /></UnitTest></TestDefinitions></TestRun>
                """);
        }

        var runner = new ScriptedRunner(
            () =>
            {
                Wrote("App_1fb27e912cf3e94f", "Green.One", red: false);
                Wrote("App_186b4c8717ad10ab", "Red.One", red: true);
                Wrote("Other", "Green.Two", red: false);
                return Task.CompletedTask;
            },
            2,
            "tests ran") { Sdk = "11.0.101" };

        var result = await Service(factory, runner).RunAsync(
            Config(),
            Request(
                temp,
                new TestInvocation
                {
                    Runner = "dotnet",
                    Args = ["test", "{buildProject}", "--no-build", "{buildArgs}", "--report-xunit-trx", "--report-xunit-trx-filename", "r.trx", "--results-directory", "{resultsDir}"],
                    SuccessPattern = "tests passed",
                },
                results: [results]) with
            {
                Build = Built,
            },
            TestContext.Current.CancellationToken);

        Assert.Contains(DotnetTest.OwnFolders, runner.Started!.Arguments);
        Assert.Equal(LegVerdict.Failed, result.Verdict.Verdict);
        Assert.Equal(["Red.One (project 'App')"], result.Entry.Red!.Tests.Select(test => test.Describe()));
        Assert.Equal(["broke"], result.Entry.Digest!.Failures.Select(failure => failure.Message));
        Assert.DoesNotContain("named no file", string.Join('\n', result.Entry.Digest.Unparsed), StringComparison.Ordinal);
    }

    /// <summary>
    /// A report's file named in another case is found in an application's folder where the directory's file system finds it so,
    /// as it is in the directory itself; and a folder that cannot be read is said, for it may hold one.
    /// </summary>
    [Fact]
    public void AFileNamedPlainly_IsFoundInAFolder_AsTheFileSystemNamesIt_AndAFolderUnreadIsSaid()
    {
        using var temp = new TempDirectory();
        var files = new HarnessFactory().FileSystem;
        var paths = new LegPaths(temp.Path, temp.Combine("build"));
        var results = temp.Combine("results");

        temp.WriteFile("results/A/net11.0_x64/r.trx", "a");
        temp.WriteFile("results/B/net11.0_x64/r.trx", "b");

        DeclaredFiles Found(Core.FileSystem.IFileSystem from, string name) => DeclaredFiles.Find(from, [name], paths, results, results, "test.results", DotnetTest.FromItsFolder);

        var other = Found(files, "R.trx");
        var alike = File.Exists(temp.Combine("results", "A", "net11.0_x64", "R.trx"));

        Assert.Equal(alike ? ["A/net11.0_x64/r.trx", "B/net11.0_x64/r.trx"] : [], other.Files);
        Assert.Equal(alike ? [] : ["R.trx"], other.NamedNothing);

        var held = Found(new UnlistedFolder(files, Path.Combine(results, "B")), "r.trx");

        Assert.Equal(["A/net11.0_x64/r.trx"], held.Files);
        Assert.Equal(["B"], held.UnreadableDirectories);
        Assert.Empty(held.NamedNothing);
    }

    /// <summary>The real file system, save that a walk passes <paramref name="unread"/> by, as one it cannot read.</summary>
    private sealed class UnlistedFolder(Core.FileSystem.IFileSystem inner, string unread) : PassThroughFileSystem(inner)
    {
        public override IEnumerable<string> EnumerateReachableFiles(string path, Action<string, Exception> passedBy)
        {
            passedBy(unread, new UnauthorizedAccessException("denied"));

            return base.EnumerateReachableFiles(path, passedBy).Where(file => !file.StartsWith(unread + Path.DirectorySeparatorChar, StringComparison.Ordinal));
        }
    }

    /// <summary>
    /// Applications run beside each other are one process of <c>dotnet test</c>, which a stop ends as it ends any run: the
    /// leg is stopped, that process has ended, whose tree a stop ends whole (<see cref="ProcessRunnerTests"/>), and no
    /// other was started for a program of it.
    /// </summary>
    [Fact]
    public async Task ApplicationsRunBesideEachOther_AreStoppedTogether()
    {
        using var temp = new TempDirectory();

        temp.WriteFile(Fixture, "fixture");
        temp.WriteFile("global.json", """{ "test": { "runner": "Microsoft.Testing.Platform" } }""");

        using var stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var runner = new ScriptedRunner(stop.CancelAsync, 0, "tests passed") { Sdk = "11.0.101", Stalled = true };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Service(new HarnessFactory(), runner).RunAsync(
            Config(),
            Request(temp, new TestInvocation { Runner = "dotnet", Args = ["test", "--report-xunit-trx", "--results-directory", "{resultsDir}"], SuccessPattern = "tests passed" }),
            stop.Token));

        Assert.Contains(DotnetTest.OwnFolders, runner.Started!.Arguments);
        Assert.Equal((1, 0), (runner.Began, runner.Running));
    }

    /// <summary>
    /// Each shard's applications run beside each other on the cores that shard has, asked of the SDK once for them all; and a
    /// file the project names for them all is one in each application's folder, never written over.
    /// </summary>
    /// <param name="sdk">What <c>dotnet --version</c> says.</param>
    /// <param name="given">What each shard's dotnet test is given for it.</param>
    /// <param name="verdict">What the leg comes to.</param>
    [Theory]
    [InlineData("11.0.101", new[] { "per-module", "3" }, LegVerdict.Passed)]
    [InlineData("10.0.116", new[] { "1" }, LegVerdict.Unwitnessed)]
    public async Task EachShardsApplications_RunBesideEachOther_OnItsOwnCores(string sdk, string[] given, LegVerdict verdict)
    {
        using var temp = new TempDirectory();
        var kit = ASplitDotnet(temp, new HarnessFactory(), _ => [("T.dll", PlatformArguments), ("U.dll", PlatformArguments)], selection: "--filter-uid", handed: "--report-trx-filename=r.xml");

        kit.Runner.Sdk = sdk;
        temp.WriteFile("global.json", """{ "test": { "runner": "Microsoft.Testing.Platform" } }""");

        var result = await kit.RunAsync(new Filtering("--filter-uid", Units("T", "U")), new ShardSplit(2), before: ["--report-xunit-trx", "--results-directory", "{resultsDir}"]);

        Assert.Equal(2, kit.Runner.ShardCommands.Count);
        Assert.All(
            kit.Runner.ShardCommands,
            arguments =>
            {
                var own = DotnetOptions.Parts(arguments).Own;

                Assert.Equal<string[]>(given, [.. DotnetOptions.Values(own, DotnetTest.LayoutOption), .. DotnetOptions.Values(own, DotnetTest.ParallelApplicationsOption)]);
            });
        Assert.Equal(verdict, result.Verdict.Verdict);
    }

    /// <summary>What <c>dotnet --version</c> answers.</summary>
    private static ProcessResult SaidSdk(ProcessRequest request, string sdk)
    {
        request.OnOutputLine?.Invoke(sdk);

        return new ProcessResult(0, sdk + "\n", string.Empty, TimeSpan.FromMilliseconds(5), TimedOut: false);
    }
}
