using System.Text.Json;
using DssHarness.Core.Configuration;
using DssHarness.Core.Results;

namespace DssHarness.Tests;

/// <summary>
/// The same over a test program of a repository's own, which nothing here knows: its invocation's shard form says how it
/// is split, and a run of its whole command whether it is split whole.
/// </summary>
public sealed partial class ShardsEndToEndTests
{
    /// <summary>
    /// A test program of a repository's own. It names its tests, each with the unit it is in; runs those of the units in the
    /// file <c>OWN_UNITS</c> names, and every one where it names none; and reports what it ran in the directory it is given.
    /// Where <c>build/forgets</c> is there, it does not name the last, and runs it all the same.
    /// </summary>
    private const string OwnProgramSource = """
        using System;
        using System.IO;
        using System.Linq;
        using System.Xml.Linq;

        (string Unit, string Class, string Name)[] tests =
            [("first", "Alpha", "One"), ("first", "Alpha", "Two"), ("second", "Beta", "One"), ("last", "Gamma", "One")];

        if (args.Contains("--list"))
        {
            foreach (var test in tests.Where(test => test.Unit != "last" || !File.Exists("build/forgets")))
            {
                Console.WriteLine($"{test.Unit}\t{test.Class}.{test.Name}");
            }

            return;
        }

        var units = Environment.GetEnvironmentVariable("OWN_UNITS") is { } file ? File.ReadAllLines(file) : null;
        var ran = tests.Where(test => units is null || units.Contains(test.Unit)).ToList();

        foreach (var directory in args.Where(argument => argument.StartsWith("--report=", StringComparison.Ordinal)).Select(argument => argument["--report=".Length..]))
        {
            new XElement(
                "testsuite",
                ran.Select(test => new XElement("testcase", new XAttribute("classname", test.Class), new XAttribute("name", test.Name), new XAttribute("time", "0.1"))))
                .Save(Path.Combine(directory, "own.xml"));
        }

        Console.WriteLine($"{ran.Count} tests passed");
        """;

    /// <summary>
    /// A program that nothing here knows runs, in the shards its invocation's form says, every test of its whole command,
    /// and is shown to where that is asked. Where its list leaves one out, no shard runs it and nothing in an ordinary run
    /// says so: its whole command, where its shards are held to it, names it, and its leg is red.
    /// </summary>
    [Fact]
    public async Task AProgramsShards_ByAFormOfItsOwn_AreItsWholeCommand_AndHeldToItATestItsListLeavesOutIsNamed()
    {
        using var temp = new TempDirectory();

        // A real build, ordered by the times of the files it writes: on a clock that steps, it proves nothing.
        using var clock = new ClockWatch();

        var harness = new HarnessFactory();

        BuildTools.Need(harness.ProcessRunner, "a real build of a test program", "dotnet");

        await harness.InitializeHarnessAsync(
            temp.Path,
            TestContext.Current.CancellationToken,
            new HarnessConfig
            {
                BuildConfigs = { ["debug"] = new BuildConfiguration { DotnetConfiguration = "Debug" } },
                Projects =
                {
                    new ProjectConfig
                    {
                        Name = "own",
                        Type = "dotnet",
                        Path = "Own.csproj",
                        BuildOutputs = [$"bin/Own/{BuildOutput.ConfigDirectoryPlaceholder}/Own.dll"],
                        Test = new TestConfig
                        {
                            All = new TestInvocation
                            {
                                Runner = TestHost.DotnetExecutable,
                                Args = ["exec", "{buildDir}/bin/Own/debug/Own.dll"],
                                SuccessPattern = "tests passed",
                                CountPattern = @"(?<total>\d+) tests passed",
                                Shard = new ShardForm
                                {
                                    List = ["--list"],
                                    Env = new() { ["OWN_UNITS"] = "{units}" },
                                    Report = ["--report={resultsDir}"],
                                },
                            },
                        },
                    },
                },
                Legs = { ["debug"] = new LegConfig { Os = harness.Platform.PlatformKey, Processor = harness.Platform.Processor, Project = "own", Config = "debug" } },
            });

        temp.WriteFile("Own.cs", OwnProgramSource + "\n");
        temp.WriteFile(
            "Own.csproj",
            """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <OutputType>Exe</OutputType>
                <TargetFramework>net$(BundledNETCoreAppTargetFrameworkVersion)</TargetFramework>
                <UseAppHost>false</UseAppHost>
                <NuGetAudit>false</NuGetAudit>
              </PropertyGroup>
            </Project>

            """);

        // Ignored, as a repository ignores its builds: committed, a build's own files would be inputs it changes.
        File.AppendAllText(temp.Combine(".gitignore"), "build/\nbin/\nobj/\n");
        await harness.CommitAllAsync(temp.Path, "a test program of its own", TestContext.Current.CancellationToken);

        try
        {
            await BuildAsync(temp);

            var split = await TestedAsync(temp, HarnessExit.Success, "own.xml", "--shards", "3");
            var held = await TestedAsync(temp, HarnessExit.Success, "own.xml", "--shards", "3", "--prove-shards");

            temp.WriteFile(Path.Combine("build", "forgets"), string.Empty);

            var unseen = await TestedAsync(temp, HarnessExit.Success, "own.xml", "--shards", "2");
            var named = await TestedAsync(temp, HarnessExit.CommandFailed, "own.xml", "--shards", "2", "--prove-shards");

            string[] tests = ["Alpha.One", "Alpha.Two", "Beta.One", "Gamma.One"];

            Assert.Equal(tests, split.Reported);
            Assert.Equal((3, 3, 4), Shards(split));
            Assert.False(split.Leg.GetProperty("shards").TryGetProperty("whole", out _));

            // Each test once in a shard, and once more in the whole command, which adds nothing to the leg's count.
            Assert.Equal(tests.Concat(tests).Order(StringComparer.Ordinal), held.Reported);
            Assert.Equal((3, 3, 4), Shards(held));
            Assert.Equal((4, "passed", string.Empty), Whole(held));
            Assert.Equal(((int?)4, (int?)4), (split.Count, held.Count));

            Assert.Equal(tests[..3], unseen.Reported);
            Assert.Equal((2, 2, 3), Shards(unseen));

            Assert.Equal((2, 2, 3), Shards(named));
            Assert.Equal((4, "failed", "Gamma.One"), Whole(named));
            Assert.Equal(("failed", "test.whole"), (named.Leg.GetProperty("verdict").GetString(), named.Leg.GetProperty("tailPhase").GetString()));
        }
        catch (Exception ex) when (clock.Explains(ex))
        {
            Assert.Skip($"Its builds did not run on an honest clock - {clock.Seen}: {ex.Message}");
        }

        // How many tests the whole command reported, what it came to, and each the shards missed.
        static (int Tests, string? Verdict, string Missed) Whole((JsonElement Leg, IReadOnlyList<string> Reported, int? Count, string Said) tested)
        {
            var whole = tested.Leg.GetProperty("shards").GetProperty("whole");

            return (
                whole.GetProperty("tests").GetInt32(),
                whole.GetProperty("verdict").GetString(),
                whole.TryGetProperty("missed", out var missed) ? string.Join(", ", missed.EnumerateArray().Select(test => test.GetString())) : string.Empty);
        }
    }
}
