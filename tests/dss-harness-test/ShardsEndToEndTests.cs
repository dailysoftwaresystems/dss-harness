using System.Text.Json;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.Projects;
using DssHarness.Core.Results;
using DssHarness.Core.SetUps;
using DssHarness.Core.Testing;

namespace DssHarness.Tests;

/// <summary>
/// The built CLI's <c>test --shards</c> over real runners, end to end: each shard a process of the runner, admitted by this
/// test run's own dispatch queue, whose reports together are the run that was not split.
/// </summary>
public sealed class ShardsEndToEndTests
{
    /// <summary>
    /// This suite's own executable, xUnit v3's, runs the classes chosen in one shard each where more were asked for: every
    /// test of the run that was not split is in exactly one of them, by name and by count, and the leg's count is the same.
    /// One of two shards alone, and then the other, run them all between them too.
    /// </summary>
    [Fact]
    public async Task AnXunitExecutablesShards_AreItsRunThatWasNotSplit_ByNameAndCount()
    {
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
            });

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
    /// ctest, as init seeds it, runs four shards whose reports together are the run that was not split, whatever its tests
    /// are named. One of them fails, so its shard and the leg are red, the failure named with its shard; an empty selection
    /// runs nothing and fails.
    /// </summary>
    [Fact]
    public async Task CtestsShards_AreItsRunThatWasNotSplit_AndTheRedOneNamesItsFailure()
    {
        var harness = new HarnessFactory();

        BuildTools.Need(harness.ProcessRunner, "a real run of ctest", "cmake", "ctest");

        using var temp = new TempDirectory();
        var seeded = DefaultConfigFactory.Create([new DetectedProject("cmake", ".", "CMakeLists.txt")], harness.Platform.PlatformKey, harness.Platform.Processor);

        await RepositoryAsync(temp, seeded.Projects.Single().Test!.All!);

        // The tests a configure would write, which is all ctest reads of a build.
        string[] names = ["plain", "with spaces", "a+b(c)[d]", "x;y", "fails", "Plain", "dollar$", "Réservé 你好"];

        temp.WriteFile(
            Path.Combine(Build(harness), "CTestTestfile.cmake"),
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
    /// no shard shows that any ran, and the leg is red as its whole run is.
    /// </summary>
    [Fact]
    public async Task AShardOfADisabledTestAlone_PassesWhereTheWholeRunDoes()
    {
        var harness = new HarnessFactory();

        BuildTools.Need(harness.ProcessRunner, "a real run of ctest", "cmake", "ctest");

        using var temp = new TempDirectory();
        var seeded = DefaultConfigFactory.Create([new DetectedProject("cmake", ".", "CMakeLists.txt")], harness.Platform.PlatformKey, harness.Platform.Processor);
        const string off = "add_test(off \"cmake\" \"-E\" \"false\")\nset_tests_properties(off PROPERTIES DISABLED TRUE)\n";

        await RepositoryAsync(temp, seeded.Projects.Single().Test!.All!);
        temp.WriteFile(Path.Combine(Build(harness), "CTestTestfile.cmake"), $"{off}add_test(on \"cmake\" \"-E\" \"true\")\n");

        var whole = await TestedAsync(temp, HarnessExit.Success, "*.xml");
        var split = await TestedAsync(temp, HarnessExit.Success, "*.xml", "--shards", "2");
        var alone = await TestedAsync(temp, HarnessExit.Success, "*.xml", "--shards", "2", "--shard", "1");

        Assert.Equal(["off", "on"], whole.Reported);
        Assert.Equal(whole.Reported, split.Reported);
        Assert.Equal((2, 2, 2), Shards(split));
        Assert.Equal((whole.Count, 1), (split.Count, whole.Count));
        Assert.Equal(["off"], alone.Reported);

        temp.WriteFile(Path.Combine(Build(harness), "CTestTestfile.cmake"), $"{off}{off.Replace("off", "dark", StringComparison.Ordinal)}");

        var dark = await TestedAsync(temp, LegExit.Unwitnessed, "*.xml", "--shards", "2");

        Assert.Equal(["dark", "off"], dark.Reported);
        Assert.Equal("unwitnessed", dark.Leg.GetProperty("verdict").GetString());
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

        BuildTools.Need(harness.ProcessRunner, "a real run of ctest", "cmake", "ctest");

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

        foreach (var repository in (TempDirectory[])[first, second])
        {
            await RepositoryAsync(
                repository,
                new TestInvocation { Runner = Ctest.Program, Args = ["--test-dir", "{buildDir}", "--output-on-failure", "-j", "1"], SuccessPattern = "tests passed" },
                admission,
                setUp: null,
                "debug",
                "release");

            foreach (var build in (string[])["debug", "release"])
            {
                repository.WriteFile(
                    Path.Combine(Build(harness, build), "CTestTestfile.cmake"),
                    string.Concat(Enumerable.Range(1, 3).Select(test => $"add_test(test{test} \"cmake\" \"-P\" \"{alone}\")\n")));
            }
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

        BuildTools.Need(harness.ProcessRunner, "a real run of ctest", "cmake", "ctest");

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
            setUp: ("db", SetUpScripts.SetUp("db")));
        temp.WriteFile(
            Path.Combine(Build(harness), "CTestTestfile.cmake"),
            string.Concat(Enumerable.Range(1, 3).Select(test => $"add_test(test{test} \"cmake\" \"-P\" \"{said}\")\n")));

        var tested = await TestedAsync(temp, HarnessExit.Success, "*.xml", LegSetUps.Option, "--shards", "3");

        Assert.Equal((3, 3, 3), Shards(tested));
        Assert.Equal<string>(["up-db", "tested", "tested", "tested", "down-db"], SetUpScripts.Logged(temp.Path));
    }

    /// <summary>The build directory of a leg built by the configuration <paramref name="build"/>, relative to its repository.</summary>
    private static string Build(HarnessFactory harness, string build = "debug") => Path.Combine("build", $"{harness.Platform.Processor}-cc-{build}");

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
    {
        var tested = await CliRunner.RunAsync(["test", "--no-build", "--json", .. options, "-C", temp.Path], TestContext.Current.CancellationToken);

        Assert.True(tested.ExitCode == exit, tested.StandardError + tested.StandardOutput);

        using var document = JsonDocument.Parse(tested.StandardOutput);
        var leg = document.RootElement.GetProperty("legs")[0].Clone();
        var results = Path.Combine(document.RootElement.GetProperty("runDirectory").GetString()!, "debug", "results", "test");
        var reported = new List<string>();

        foreach (var report in Directory.EnumerateFiles(results, reports, SearchOption.AllDirectories))
        {
            Assert.Null(ResultFiles.ReadTests(() => File.OpenRead(report), test => reported.Add(test.Full)));
        }

        return (leg, [.. reported.Order(StringComparer.Ordinal)], leg.TryGetProperty("testCount", out var count) ? count.GetInt32() : null, tested.StandardError);
    }

    /// <summary>
    /// A repository with a leg for each configuration of <paramref name="builds"/> - one, where none is given - each built
    /// already, whose tests are <paramref name="tests"/>, whose machine admits by <paramref name="admission"/>, and which
    /// declares <paramref name="setUp"/>.
    /// </summary>
    private static async Task RepositoryAsync(
        TempDirectory temp,
        TestInvocation tests,
        AdmissionSettings? admission = null,
        (string Name, SetUpConfig SetUp)? setUp = null,
        params string[] builds)
    {
        var harness = new HarnessFactory();
        var config = new HarnessConfig
        {
            Toolchains = { ["cc"] = new ToolchainConfig { Platforms = [harness.Platform.PlatformKey], Env = { ["CC"] = "cc" } } },
            Projects = { new ProjectConfig { Name = "app", Type = "cmake", Path = ".", Test = new TestConfig { All = tests } } },
            Defaults = new HarnessDefaults { Admission = admission },
        };

        if (setUp is { } declared)
        {
            config.SetUp[declared.Name] = declared.SetUp;
        }

        foreach (var build in builds is [] ? ["debug"] : builds)
        {
            config.BuildConfigs[build] = new BuildConfiguration();
            config.Legs[build] = new LegConfig { Os = harness.Platform.PlatformKey, Processor = harness.Platform.Processor, Config = build, Toolchain = "cc" };
            temp.WriteFile(Path.Combine(Build(harness, build), ".keep"), string.Empty);
        }

        await harness.InitializeHarnessAsync(temp.Path, TestContext.Current.CancellationToken, config);
    }
}
