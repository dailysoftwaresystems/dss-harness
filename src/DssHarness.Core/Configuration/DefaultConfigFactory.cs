using DssHarness.Core.Build;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Platform;
using DssHarness.Core.Projects;
using DssHarness.Core.Testing;

namespace DssHarness.Core.Configuration;

/// <summary>
/// Builds the configuration <c>init</c> writes. The result is a working starting
/// point shaped to what the repository actually contains, not an empty skeleton.
/// </summary>
public static class DefaultConfigFactory
{
    /// <summary>Name the first detected project is declared under.</summary>
    private const string PrimaryProject = "main";

    /// <summary>
    /// Creates a starter configuration for the detected projects, with legs for the machine
    /// <c>init</c> runs on, named by its operating system and processor as measured.
    /// </summary>
    public static HarnessConfig Create(IReadOnlyList<DetectedProject> detected, string os, string processor)
    {
        ArgumentNullException.ThrowIfNull(detected);
        ArgumentException.ThrowIfNullOrWhiteSpace(os);
        ArgumentException.ThrowIfNullOrWhiteSpace(processor);

        // The agent sections whole from the one template that holds them - providers with their models and prices,
        // and tierConfig - so that they are there to be read and changed. Nothing of a model is in the tool's code,
        // and an existing config is never changed.
        var agents = DssHarness.Core.Agents.AgentProviderTemplates.Read();

        // The web search's built-in sources and defaults, from their one template, so they too are there to be read and
        // changed: a repository's entry of a built-in's name changes it key by key, and a config without them has them.
        var search = DssHarness.Core.Web.Search.WebSearchSources.BuiltIn;

        var config = new HarnessConfig
        {
            // The default project exists exactly when a project was detected to declare.
            Defaults = new HarnessDefaults { Project = detected.Count == 0 ? null : PrimaryProject, AgentTier = agents.AgentTier },
            Worktrees = new WorktreeSettings { Root = WorktreeSettings.SeededRoot },
            BuildConfigs =
            {
                ["debug"] = new BuildConfiguration { CmakeBuildType = "Debug", DotnetConfiguration = "Debug", DartMode = "debug" },
                ["release"] = new BuildConfiguration { CmakeBuildType = "Release", DotnetConfiguration = "Release", DartMode = "release" },
            },
            Providers = [.. agents.Providers],
            TierConfig = new Dictionary<string, List<string>>(agents.TierConfig, StringComparer.OrdinalIgnoreCase),
            AgentWebSearch = new AgentWebSearchConfig { Defaults = [.. search.Defaults ?? []], Sources = new(search.Sources ?? [], StringComparer.Ordinal) },

            // The implementation workflow, declared by name: its definition is the file init writes under
            // workflows/implementation/, never an entry in this file.
            Workflows = [WorkflowTemplates.ShippedWorkflowName],
        };

        AddToolchains(config, detected);
        AddProjects(config, detected, os);
        AddLegs(config, os, processor);

        return config;
    }

    private static void AddToolchains(HarnessConfig config, IReadOnlyList<DetectedProject> detected)
    {
        // Only a native toolchain needs selecting. dotnet and dart resolve their own
        // compilers, so offering a toolchain axis for them would be noise.
        if (!detected.Any(project => project.Type == "cmake"))
        {
            return;
        }

        // cl is reached through Visual Studio's own environment, set up on the host that builds,
        // so a Windows clone builds from a plain shell rather than only from a developer prompt.
        config.DeveloperEnvironments["visualStudio"] = new DeveloperEnvironmentConfig { Kind = DeveloperEnvironmentKinds.VisualStudio };

        config.Toolchains["msvc"] = new ToolchainConfig
        {
            Platforms = ["windows"],
            Generator = "Ninja",
            Env = { ["CC"] = "cl", ["CXX"] = "cl" },
            DeveloperEnvironment = "visualStudio",
        };

        config.Toolchains["gcc"] = new ToolchainConfig
        {
            Platforms = ["linux", "windows"],
            Generator = "Ninja",
            Env = { ["CC"] = "gcc", ["CXX"] = "g++" },
        };

        config.Toolchains["clang"] = new ToolchainConfig
        {
            Platforms = ["all"],
            Generator = "Ninja",
            Env = { ["CC"] = "clang", ["CXX"] = "clang++" },
        };

        config.Sanitizers["asan"] = new VariantOverlay
        {
            Env =
            {
                ["CFLAGS"] = "-fsanitize=address,undefined",
                ["CXXFLAGS"] = "-fsanitize=address,undefined",
                ["LDFLAGS"] = "-fsanitize=address,undefined",
            },
        };
    }

    private static void AddProjects(HarnessConfig config, IReadOnlyList<DetectedProject> detected, string os)
    {
        if (detected.Count == 0)
        {
            return;
        }

        var primary = detected[0];

        config.Projects.Add(new ProjectConfig
        {
            Name = PrimaryProject,
            Type = primary.Type,
            Path = primary.Path,
            DefaultToolchain = primary.Type == "cmake"
                ? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["windows"] = "msvc",
                    ["linux"] = "gcc",
                    ["macos"] = "clang",
                }
                : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),

            // What its build leaves, so a build of it is witnessed rather than taken on its exit code: for .NET, each
            // project's assembly where the build's artifacts layout puts it, its configuration's directory left to the
            // leg ({configDir}).
            BuildOutputs = [.. primary.BuildOutputs.Select(BuildOutput.Everywhere)],
            Test = CreateTestConfig(primary, os),
        });
    }

    private static TestConfig CreateTestConfig(DetectedProject project, string os) => new()
    {
        All = project.Type switch
        {
            "cmake" => new TestInvocation
            {
                Runner = Ctest.Program,

                // Where the leg was built: started at the tree root with nothing to point it there, ctest finds no test.
                // Every toolchain seeded generates for Ninja, which builds one configuration in a build directory, so
                // the directory alone says which is tested.
                Args = ["--test-dir", "{buildDir}", "--output-on-failure", "--no-tests=error", "--output-junit", "{resultsDir}/junit.xml"],

                // The results the runner writes as data, read where the leg did not pass: ctest's JUnit XML, the
                // file the digest of a red test run starts from. Written into the run's own results directory, which
                // the harness makes empty before the runner starts, so the file read is this run's or none.
                Results = ["{resultsDir}/junit.xml"],

                // Several filter units reach ctest - and dotnet test and dart test below - joined by the one join each
                // reads as alternatives, which the harness owns (FilterUnits.JoinOf), so no filterJoin is written.
                FilterArg = Ctest.FilterArg,
                ExcludeArg = Ctest.ExcludeArg,

                // ctest leaves out only a test matching every -LE it is given, and one regular expression
                // joined by | leaves out what any of them matches.
                ExcludeJoin = Ctest.ExcludeJoin,
                LabelArg = Ctest.LabelArg,

                // ctest reads this itself, so a -j someone adds to args still wins.
                CoresEnv = ["CTEST_PARALLEL_LEVEL"],
                SuccessPattern = "tests passed",
                CountPattern = Ctest.CountPattern,
            },
            // On VSTest, the TRX logger: every TRX the run wrote - a solution's projects each write their own, named by
            // machine and moment - read as one digest, from the run's own results directory, so no earlier run's is
            // among them; the logger changes nothing the summary says, so the witness and the count stand. On
            // Microsoft.Testing.Platform, which refuses VSTest's --logger as an argument it cannot read (exit 5, before a
            // test runs), a report is an option of each test framework's own - --report-trx where Microsoft's TRX
            // extension is referenced, xUnit v3's --report-xunit-trx - and every test application of the solution is
            // given the same arguments, so one that does not know the option fails the whole run: none is seeded, the
            // digest of a red run is read from the platform's own summary, and a repository whose test projects share
            // one adds it with the results it writes - xUnit v3's then has each write in a folder of its own, or run one at a
            // time, since it names a report by the moment alone (DotnetTest.KeepingEachReport). Its results directory is the
            // run's still, where what the platform writes - a crash's or a hang's dump among it - stays inside the run.
            "dotnet" => new TestInvocation
            {
                Runner = "dotnet",

                // On the build the leg made, whole: given nothing that names it, dotnet test builds again, in its default
                // configuration, and tests that. The file named as what MSBuild takes it for on the system the seeded legs
                // run on.
                Args = project.TestingPlatform
                    ? ["test", .. DotnetTest.OnTheLegsBuild(project.Path, testingPlatform: true, os), "--results-directory", "{resultsDir}"]
                    : ["test", .. DotnetTest.OnTheLegsBuild(project.Path, testingPlatform: false, os), "--logger", "trx", "--results-directory", "{resultsDir}"],
                Results = project.TestingPlatform ? null : ["{resultsDir}/*.trx"],

                // Both platforms read --filter as one VSTest filter expression: on Microsoft.Testing.Platform each
                // framework declares it - xUnit v3 4.0.2's own help lists it so, and a run with it was measured.
                FilterArg = "--filter",

                // The summary is matched as text, and dotnet otherwise translates it into the
                // machine's language: the same run would be witnessed on one host and not another.
                Env = new EnvironmentVariables
                {
                    ["DOTNET_CLI_UI_LANGUAGE"] = "en",
                },
                SuccessPattern = "Passed!",

                // Microsoft.Testing.Platform prints "total: 12" once, of every project; VSTest "Total:     12" of each.
                CountPattern = project.TestingPlatform
                    ? $@"total:\s+(?<{TestService.TotalGroup}>\d+)"
                    : $@"Total:\s+(?<{TestService.PartGroup}>\d+)",
            },
            "dart" => new TestInvocation
            {
                // Flutter's own, where the package takes its SDK: it runs the same package:test, by the same options. On
                // Windows it is a batch file, named by that system's section below: the file is shared, whichever system
                // wrote it, by legs of all three.
                Runner = project.Flutter ? DartAdapter.FlutterProgram(PlatformNames.Linux) : "dart",

                // Its reporter named, whose words the witness and the count read: given none, it chooses one by where it runs,
                // which on a CI machine or under a coding agent ends in others (DartTest).
                Args = ["test", DartTest.ReporterArg, "--file-reporter", "json:{resultsDir}/dart-test-results.jsonl"],

                // The JSON stream beside the reporter the console keeps, in the run's own results directory: the digest
                // of a red dart run comes from it, and the console's own summary - the witness and the count - is
                // unchanged by the file beside it.
                Results = ["{resultsDir}/dart-test-results.jsonl"],
                FilterArg = "--name",
                CoresArgs = ["--concurrency={cores}"],
                SuccessPattern = DartTest.Passed,
                CountPattern = $@"\+(?<total>\d+)(?: ~\d+)?: {DartTest.Passed}",
            },
            _ => null,
        },
        Windows = project.Flutter ? new TestInvocation { Runner = DartAdapter.FlutterProgram(PlatformNames.Windows) } : null,
    };

    private static void AddLegs(HarnessConfig config, string os, string processor)
    {
        if (config.Projects.Count == 0)
        {
            return;
        }

        var names = new List<string>();

        foreach (var buildConfig in new[] { "debug", "release" })
        {
            // Named for what the leg needs rather than for the machine that wrote it, because the
            // file is shared: from another machine the same leg runs wherever such a host is found.
            var name = $"{os}-{processor}-{buildConfig}";

            config.Legs[name] = new LegConfig
            {
                Os = os,
                Processor = processor,
                Project = PrimaryProject,
                Config = buildConfig,
                Description = $"{buildConfig} build and test on {os} {processor}",
            };

            names.Add(name);
        }

        config.LegSets["gate"] = names;
    }
}
