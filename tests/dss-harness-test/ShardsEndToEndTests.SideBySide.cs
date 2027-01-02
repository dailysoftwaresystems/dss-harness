using System.Reflection;
using System.Text.RegularExpressions;
using DssHarness.Core.Configuration;
using DssHarness.Core.Processes;
using DssHarness.Core.Projects;
using DssHarness.Core.Results;
using DssHarness.Core.Testing.Shards;
using DssHarness.Core.Text;

namespace DssHarness.Tests;

/// <summary>The real runs of the sample projects of <c>tests/side-by-side</c>, one of each .NET test framework and of each runner of Node.js whose configuration says one at a time.</summary>
public sealed partial class ShardsEndToEndTests
{
    /// <summary>
    /// A sample of each .NET test framework, restored and built for real: its classes marked never to run beside one another,
    /// each of whose tests holds what it must not share while it runs, over every process of the run, and is red where another
    /// holds it. Whole they pass, two with no mark meeting, so the framework does run classes side by side and keeps its marks;
    /// split in three they pass and are the same tests, by name and count. The marks are read of the assembly the build made as
    /// <paramref name="dealt"/> says: each class, <c>=</c> and the first of those it is dealt with, and <c>!</c> where it runs
    /// alone. Red where a framework changes its marks, or what they mean.
    /// </summary>
    /// <param name="sample">The framework's directory there.</param>
    /// <param name="report">The report asked of its application; <see langword="null"/> for VSTest, whose logger init seeds.</param>
    /// <param name="dealt">How its classes are dealt.</param>
    [Theory]
    [InlineData("xunit", "--report-xunit-trx", "ApartOne=ApartOne! ApartTwo=ApartOne! BasedOne=BasedOne BasedTwo=BasedOne FreeOne FreeTwo NamedOne=NamedOne NamedTwo=NamedOne TypedOne=TypedOne TypedTwo=TypedOne")]
    [InlineData("xunit-vstest", null, "ApartOne=ApartOne! ApartTwo=ApartOne! BasedOne=BasedOne BasedTwo=BasedOne FreeOne FreeTwo NamedOne=NamedOne NamedTwo=NamedOne")]
    [InlineData("nunit", "--report-trx", "BasedOne! BasedTwo! ByMethod! FreeOne FreeTwo Marked! Scoped! Space.InSpaceOne! Space.InSpaceTwo!")]
    [InlineData("mstest", "--report-trx", "BasedOne! BasedTwo! ByMethod! FreeOne FreeTwo MarkedOne! MarkedTwo!")]
    [InlineData("tunit", "--report-trx", "AloneOne! AloneTwo! Api=Api BasedOne=BasedOne BasedTwo=BasedOne ByMethod=Api DbAndNet=DbAndNet DbOne=DbAndNet FreeOne FreeTwo Grouped! LimitedOne=LimitedOne LimitedTwo=LimitedOne Net=DbAndNet")]
    public async Task ClassesAFrameworksMarksKeepApart_AreKeptApartInShards(string sample, string? report, string dealt)
    {
        using var temp = new TempDirectory();
        using var held = new TempDirectory();
        using var clock = new ClockWatch();

        await SideBySideAsync(temp, sample, report);

        try
        {
            await BuildAsync(temp);

            var whole = await RunAsync("whole", new() { ["SIDE_BY_SIDE_MEET"] = "1" });
            var split = await RunAsync("split", [], "--shards", "3");

            Assert.NotEmpty(whole.Reported);
            Assert.Equal(whole.Reported, split.Reported);
            Assert.Equal(whole.Count, split.Count);
            Assert.Equal((3, dealt.Split(' ').Length), (Shards(split).Item1, Shards(split).Item2));
            Assert.DoesNotContain("one at a time", split.Said, StringComparison.Ordinal);

            var assembly = Directory.EnumerateFiles(temp.Path, "SideBySide.dll", SearchOption.AllDirectories).First(file => file.Replace('\\', '/').Contains("/bin/SideBySide/", StringComparison.Ordinal));
            var (marks, unread) = DotnetMarks.Read(Tests.Shards.Tests(temp.Path, "dotnet", _ => ["test"], new Answers((_, _) => new ShardAnswer(0, string.Empty, string.Empty))), assembly, temp.Path);

            Assert.Null(unread);

            string[] classes = [.. dealt.Split(' ').Select(unit => $"SideBySide.{unit.TrimEnd('!').Split('=')[0]}")];

            Assert.Equal(dealt, string.Join(' ', DotnetClasses.Of(classes.Select(name => (name, new ListedTest(name, name))), [(marks!, classes)])
                .Select(unit => $"{Short(unit.Name)}{(unit.Together is { } with ? $"={Short(with)}" : string.Empty)}{(unit.Alone ? "!" : string.Empty)}")));
        }
        catch (Exception ex) when (clock.Explains(ex))
        {
            Assert.Skip($"Its builds did not run on an honest clock - {clock.Seen}: {ex.Message}");
        }

        async Task<(System.Text.Json.JsonElement Leg, IReadOnlyList<string> Reported, int? Count, string Said)> RunAsync(string run, Dictionary<string, string?> environment, params string[] options)
        {
            environment["SIDE_BY_SIDE"] = held.Combine(run);

            return (await EndedAsync(temp, [HarnessExit.Success], "*.trx", options, environment)).Tested;
        }

        static string Short(string name) => name["SideBySide.".Length..];
    }

    /// <summary>
    /// A sample of each runner of Node.js whose configuration may say that its files run one at a time, installed from its lock
    /// and run for real: each such file is red where another runs beside it. Whole they pass, two files with no such word
    /// meeting, so the runner does run files side by side; split they pass and are the same tests, by name and count. Red where
    /// a runner says it otherwise, or the harness no longer hears it.
    /// </summary>
    /// <param name="sample">The runner's directory there.</param>
    /// <param name="configuration">The configuration it is run by.</param>
    /// <param name="tests">How many tests that has.</param>
    /// <param name="said">What the leg's line says of its shards.</param>
    [Theory]
    [InlineData("jest", "one.config.js", 3, "3 shard(s) of 3 unit(s), one at a time: its configuration gives jest one worker, which runs its files one at a time")]
    [InlineData("jest", "many.config.js", 2, "2 shard(s) of the 3 asked for: its 2 unit(s) can be dealt to no more")]
    [InlineData("vitest", "one.config.mjs", 3, "3 shard(s) of 3 unit(s), one at a time: each of its units is marked to run with nothing beside it")]
    [InlineData("vitest", "projects.config.mjs", 5, "3 shard(s) of 5 unit(s)")]
    public async Task FilesAConfigurationKeepsApart_AreKeptApartInShards(string sample, string configuration, int tests, string said)
    {
        using var temp = new TempDirectory();
        using var held = new TempDirectory();
        using var own = new TempDirectory();
        var caches = new ToolCaches(own.Path);
        var harness = new HarnessFactory();

        BuildTools.Need(harness.ProcessRunner, "a real run of a sample of Node.js", "cmake", "node", OperatingSystem.IsWindows() ? "npm.cmd" : "npm");

        TestInvocation invocation = sample == "jest"
            ? Node(harness, "jest/bin/jest.js", $"--config={configuration}", "--json", "--outputFile={resultsDir}/jest.json", $"--cacheDirectory={caches.Jest}")
            : Node(harness, "vitest/vitest.mjs", "run", $"--config={configuration}", "--reporter=default", "--reporter=json", "--outputFile.json={resultsDir}/vitest.json");

        await RepositoryAsync(temp, new() { Runner = invocation.Runner, Args = invocation.Args, WorkingDirectory = sample, SuccessPattern = invocation.SuccessPattern }, string.Empty);
        await SampleAsync(temp, sample, sample);
        File.AppendAllText(temp.Combine(".gitignore"), ShardProject.Ignored);
        await harness.CommitAllAsync(temp.Path, "a sample of a test runner", TestContext.Current.CancellationToken);

        var npm = Found(harness, OperatingSystem.IsWindows() ? "npm.cmd" : "npm");
        var installed = await harness.ProcessRunner.RunAsync(
            new ProcessRequest
            {
                FileName = npm,
                Arguments = [.. NpmInstall.Where(word => word != "--offline"), .. BuildTools.MayFetch() ? (string[])["--prefer-offline"] : ["--offline"]],
                WorkingDirectory = temp.Combine(sample),
                Environment = caches.Npm(await ToolCaches.NpmCacheAsync(harness.ProcessRunner, npm, temp.Path), temp.Combine(sample, "package-lock.json")),
                Timeout = TimeSpan.FromMinutes(5),
            },
            TestContext.Current.CancellationToken);

        if (installed.ExitCode != 0)
        {
            BuildTools.LacksPackages($"This machine could not install the packages {sample}'s lock names: {installed.StandardOutput.Trim()} {installed.StandardError.Trim()}");
        }

        var whole = await RunAsync("whole", new() { ["SIDE_BY_SIDE_MEET"] = "1" });
        var split = await RunAsync("split", [], "--shards", "3");

        Assert.Equal(tests, whole.Reported.Count);
        Assert.Equal(whole.Reported, split.Reported);
        Assert.Contains(LineEnds.Lines(split.Said), line => line.EndsWith($" runs its tests in {said}", StringComparison.Ordinal));

        async Task<(System.Text.Json.JsonElement Leg, IReadOnlyList<string> Reported, int? Count, string Said)> RunAsync(string run, Dictionary<string, string?> environment, params string[] options)
        {
            environment["SIDE_BY_SIDE"] = held.Combine(run);

            return (await EndedAsync(temp, [HarnessExit.Success], $"{sample}.json", options, environment)).Tested;
        }
    }

    /// <summary>Writes the sample <paramref name="sample"/> below <paramref name="temp"/>, in the directory <paramref name="into"/>, with what stands beside the samples, which is every one's; gives its manifest.</summary>
    private static async Task<string> SampleAsync(TempDirectory temp, string sample, string into)
    {
        const string From = "side-by-side/";

        var project = string.Empty;

        foreach (var name in Assembly.GetExecutingAssembly().GetManifestResourceNames())
        {
            var file = name.Replace('\\', '/');

            if (!file.StartsWith(From, StringComparison.Ordinal) || (file.LastIndexOf('/') > From.Length && !file.StartsWith($"{From}{sample}/", StringComparison.Ordinal)))
            {
                continue;
            }

            using var reader = new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream(name)!);
            var text = await reader.ReadToEndAsync(TestContext.Current.CancellationToken);
            var below = file[From.Length..];

            temp.WriteFile(below.StartsWith($"{sample}/", StringComparison.Ordinal) ? into + below[sample.Length..] : below, text);
            project = file.EndsWith(".csproj", StringComparison.Ordinal) ? text : project;
        }

        return project;
    }

    /// <summary>A repository of the sample project <paramref name="sample"/>, with one leg, its packages restored (<see cref="RestoredAsync"/>).</summary>
    private static async Task SideBySideAsync(TempDirectory temp, string sample, string? report)
    {
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;

        BuildTools.Need(harness.ProcessRunner, "a real run of dotnet test", "dotnet");

        var seeded = DefaultConfigFactory
            .Create([new DetectedProject("dotnet", Solution, Solution, report is not null)], harness.Platform.PlatformKey, harness.Platform.Processor)
            .Projects.Single();

        if (report is not null)
        {
            seeded.Test!.All!.Args!.Add(report);
            temp.WriteFile("global.json", "{ \"test\": { \"runner\": \"Microsoft.Testing.Platform\" } }\n");
        }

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
                        BuildOutputs = [$"bin/SideBySide/{BuildOutput.ConfigDirectoryPlaceholder}/SideBySide.dll"],
                        Test = new TestConfig { All = seeded.Test!.All! },
                    },
                },
                Legs = { ["debug"] = new LegConfig { Os = harness.Platform.PlatformKey, Processor = harness.Platform.Processor, Project = seeded.Name, Config = "debug" } },
            });

        var project = await SampleAsync(temp, sample, "SideBySide");

        temp.WriteFile(Solution, "<Solution>\n  <Project Path=\"SideBySide/SideBySide.csproj\" />\n</Solution>\n");
        temp.WriteFile("nuget.config", NuGetConfig(BuildTools.MayFetch()));
        File.AppendAllText(temp.Combine(".gitignore"), "build/\nbin/\nobj/\n");
        await harness.CommitAllAsync(temp.Path, "a sample of a test framework", token);
        await RestoredAsync(harness, temp, string.Join(", ", PackageNamed().Matches(project).Select(package => $"{package.Groups["name"].Value} {package.Groups["version"].Value}")));
    }

    [GeneratedRegex("""<PackageReference Include="(?<name>[^"]+)" Version="(?<version>[^"]+)" />""")]
    private static partial Regex PackageNamed();
}
