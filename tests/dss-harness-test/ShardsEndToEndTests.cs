using System.Text.Json;
using DssHarness.Core.Configuration;
using DssHarness.Core.Projects;
using DssHarness.Core.Results;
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
        string[] names = ["plain", "with spaces", "a+b(c)[d]", "x;y", "fails", "Plain", "dollar$", "last"];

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

    /// <summary>The leg's build directory, relative to its repository.</summary>
    private static string Build(HarnessFactory harness) => Path.Combine("build", $"{harness.Platform.Processor}-cc-debug");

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
        var results = Path.Combine(document.RootElement.GetProperty("runDirectory").GetString()!, "native", "results", "test");
        var reported = new List<string>();

        foreach (var report in Directory.EnumerateFiles(results, reports, SearchOption.AllDirectories))
        {
            Assert.Null(ResultFiles.ReadTests(() => File.OpenRead(report), test => reported.Add(test.Full)));
        }

        return (leg, [.. reported.Order(StringComparer.Ordinal)], leg.TryGetProperty("testCount", out var count) ? count.GetInt32() : null, tested.StandardError);
    }

    /// <summary>A repository whose one leg's tests are <paramref name="tests"/>, on a build it has.</summary>
    private static async Task RepositoryAsync(TempDirectory temp, TestInvocation tests)
    {
        var harness = new HarnessFactory();

        await harness.InitializeHarnessAsync(temp.Path, TestContext.Current.CancellationToken, new HarnessConfig
        {
            Toolchains = { ["cc"] = new ToolchainConfig { Platforms = [harness.Platform.PlatformKey], Env = { ["CC"] = "cc" } } },
            BuildConfigs = { ["debug"] = new BuildConfiguration() },
            Projects = { new ProjectConfig { Name = "app", Type = "cmake", Path = ".", Test = new TestConfig { All = tests } } },
            Legs = { ["native"] = new LegConfig { Os = harness.Platform.PlatformKey, Processor = harness.Platform.Processor, Config = "debug", Toolchain = "cc" } },
        });

        temp.WriteFile(Path.Combine(Build(harness), ".keep"), string.Empty);
    }
}
