using DssHarness.Core.Build;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Help;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Platform;
using DssHarness.Core.Projects;
using DssHarness.Core.Testing;

namespace DssHarness.Tests;

/// <summary>What <c>init</c> seeds, which is the starting point every user edits from.</summary>
public sealed class DefaultConfigFactoryTests
{
    private const string Os = "linux";

    private const string Processor = "x86_64";

    /// <summary>
    /// A configuration init writes puts worktrees at the top of the tree, beside the orchestrators directory, whatever
    /// was detected; one that names no root keeps the default, so worktrees made before stay where they are.
    /// </summary>
    [Fact]
    public void TheSeededConfiguration_PutsWorktreesAtTheTopOfTheTree()
    {
        Assert.Equal(".worktrees", Create(new DetectedProject("cmake", ".", "CMakeLists.txt")).Worktrees.Root);
        Assert.Equal(".worktrees", DefaultConfigFactory.Create([], Os, Processor).Worktrees.Root);
        Assert.Equal(".harness-config/worktrees", new WorktreeSettings().Root);
    }

    /// <summary>
    /// The seeded configuration holds the agent sections whole, as the one template holds them - defaults.agentTier,
    /// providers and tierConfig - and none of what init writes no value of: no balanceKeyUsage, and no agentClients, each
    /// client used as it is built in. Saved and loaded back, the sections are what was written.
    /// </summary>
    [Fact]
    public void TheSeededConfiguration_HoldsTheAgentSectionsOfTheTemplate_AndNothingElseOfTheAgents()
    {
        var config = DefaultConfigFactory.Create([], Os, Processor);
        var (agentTier, providers, tierConfig) = DssHarness.Core.Agents.AgentProviderTemplates.Read();

        Assert.Equal("balanced", config.Defaults.AgentTier);
        Assert.Equal(agentTier, config.Defaults.AgentTier);
        Assert.Equal(
            ["anthropic: claude-fable-5-2, claude-opus-5-6, claude-sonnet-5-6, claude-haiku-5-5", "zai: glm-5.4, glm-5.3-flash"],
            config.Providers.Select(provider => $"{provider.Name}: {string.Join(", ", provider.Models.Select(model => model.Code))}"));
        Assert.Equal(providers.Select(provider => provider.Name), config.Providers.Select(provider => provider.Name));
        // The tier the analysis of a run's report runs on is seeded as every other tier is, so a configuration init wrote
        // analyses a run as it stands.
        Assert.Equal(["best", "high", "balanced", "fast", "reporting"], config.TierConfig.Keys);
        Assert.Equal(["claude-sonnet-5-6", "glm-5.3-flash"], config.TierConfig["reporting"]);
        Assert.All(tierConfig, tier => Assert.Equal(tier.Value, config.TierConfig[tier.Key]));
        Assert.Null(config.BalanceKeyUsage);
        Assert.Empty(config.AgentClients);

        using var written = new TempDirectory();
        var file = written.Combine("config.json");
        var store = new JsonConfigStore(new PhysicalFileSystem(FilePermissionsFactory.Create()));

        store.Save(file, config);

        var text = File.ReadAllText(file);

        Assert.DoesNotContain("balanceKeyUsage", text, StringComparison.Ordinal);
        Assert.DoesNotContain("agentClients", text, StringComparison.Ordinal);

        var loaded = store.Load(file);

        Assert.Equal(
            System.Text.Json.JsonSerializer.Serialize(config.Providers, JsonConfigOptions.Default),
            System.Text.Json.JsonSerializer.Serialize(loaded.Providers, JsonConfigOptions.Default));
        Assert.Equal(
            System.Text.Json.JsonSerializer.Serialize(config.TierConfig, JsonConfigOptions.Default),
            System.Text.Json.JsonSerializer.Serialize(loaded.TierConfig, JsonConfigOptions.Default));
    }

    /// <summary>
    /// The seeded configuration holds the web search's built-in sources and defaults whole, as the tool's data file holds them,
    /// which a repository then changes key by key; saved and loaded back, they are what was written and hold.
    /// </summary>
    [Fact]
    public void TheSeededConfiguration_HoldsTheBuiltInWebSearchSources()
    {
        var config = DefaultConfigFactory.Create([], Os, Processor);
        var builtIn = DssHarness.Core.Web.Search.WebSearchSources.BuiltIn;

        Assert.Equal(builtIn.Defaults, config.AgentWebSearch!.Defaults);
        Assert.Equal(builtIn.Sources!.Keys, config.AgentWebSearch.Sources!.Keys);
        Assert.All(builtIn.Sources, source => Assert.Equal(source.Value.GetRawText(), config.AgentWebSearch.Sources[source.Key].GetRawText()));
        Assert.Null(config.AgentWebSearch.MaxPerStep);

        using var written = new TempDirectory();
        var file = written.Combine("config.json");
        var store = new JsonConfigStore(new PhysicalFileSystem(FilePermissionsFactory.Create()));

        store.Save(file, config);
        var loaded = store.Load(file);
        var search = DssHarness.Core.Web.Search.WebSearchSources.Of(loaded, DssHarness.Core.Web.Search.WebSearchKinds.OfThisBuild);

        Assert.Contains("\"agentWebSearch\"", File.ReadAllText(file), StringComparison.Ordinal);
        Assert.Empty(search.Problems);
        Assert.Equal(builtIn.Sources.Keys, search.All.Select(source => source.Name));
        Assert.Equal(builtIn.Defaults, search.Defaults);
    }

    /// <summary>
    /// The seeded configuration declares the implementation workflow by name and nothing else: its definition is the file init
    /// writes under workflows/implementation/, never an entry in config.json, and the seed validates and round-trips with the
    /// declaration in it.
    /// </summary>
    [Fact]
    public void TheSeededConfiguration_DeclaresTheImplementationWorkflow_ByNameAlone()
    {
        var config = Create(new DetectedProject("cmake", ".", "CMakeLists.txt"));

        Assert.Equal([WorkflowTemplates.ShippedWorkflowName], config.Workflows);

        using var written = new TempDirectory();
        var file = written.Combine("config.json");
        var store = new JsonConfigStore(new PhysicalFileSystem(FilePermissionsFactory.Create()));

        store.Save(file, config);
        Assert.Equal(config.Workflows, store.Load(file).Workflows);
    }

    [Fact]
    public void ACmakeProject_GetsToolchains_ASanitizer_AndLegsForBothConfigurations()
    {
        var config = Create(new DetectedProject("cmake", ".", "CMakeLists.txt"));

        Assert.Equal(["clang", "gcc", "msvc"], config.Toolchains.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(["windows"], config.Toolchains["msvc"].Platforms);

        // Each names its compiler, as every toolchain must: msvc's is cl, for both languages.
        Assert.Equal("cl", config.Toolchains["msvc"].Env["CC"]);
        Assert.Equal("cl", config.Toolchains["msvc"].Env["CXX"]);
        Assert.All(config.Toolchains.Values, toolchain => Assert.True(CompilerValue.Named(toolchain.CacheVars, toolchain.Env)));

        // cl is reached through the environment Visual Studio sets up where the leg runs, so a clone
        // builds from a plain shell; no other toolchain needs one.
        Assert.Equal("visualStudio", config.Toolchains["msvc"].DeveloperEnvironment);
        Assert.Equal(DeveloperEnvironmentKinds.VisualStudio, Assert.Single(config.DeveloperEnvironments, pair => pair.Key == "visualStudio").Value.Kind);
        Assert.Null(config.Toolchains["gcc"].DeveloperEnvironment);
        Assert.Null(config.Toolchains["clang"].DeveloperEnvironment);
        Assert.Contains("asan", config.Sanitizers.Keys);

        var project = Assert.Single(config.Projects);
        Assert.Equal("cmake", project.Type);
        Assert.Equal(project.Name, config.Defaults.Project);
        Assert.Equal("msvc", project.DefaultToolchain["windows"]);
        Assert.Equal("gcc", project.DefaultToolchain["linux"]);
        Assert.Equal("clang", project.DefaultToolchain["macos"]);
        Assert.Equal("ctest", project.Test?.All?.Runner);

        // A test is chosen by name with -R, and by the label ctest groups it under with -L; a label is
        // left out with -LE, as the help for all three says, and several joined into one, which ctest
        // otherwise reads as leaving out only a test that carries every one. Several filter units are
        // joined the same way, since ctest keeps only the last -R - by the join the harness owns for
        // ctest, so none is written.
        Assert.Equal("-R", project.Test?.All?.FilterArg);
        Assert.Null(project.Test?.All?.FilterJoin);

        // The results the seed asks ctest to write, read as the digest of a red run: beside the failure output the
        // runner already gives, the JUnit XML the whole suite's verdicts come from.
        Assert.Equal(["{resultsDir}/junit.xml"], project.Test?.All?.Results);
        Assert.Equal(
            ["--test-dir", "{buildDir}", "--output-on-failure", "--no-tests=error", "--output-junit", "{resultsDir}/junit.xml", "-R", "parser|lexer"],
            TestInvocationResolver.CommandFor(TestInvocationResolver.Resolve(project.Test!, Os), cores: 6, filters: ["parser", "lexer"], excludes: null).Arguments);
        Assert.Equal("-L", project.Test?.All?.LabelArg);
        Assert.Equal("-LE", project.Test?.All?.ExcludeArg);
        Assert.Equal("|", project.Test?.All?.ExcludeJoin);

        Assert.Equal(["linux-x86_64-debug", "linux-x86_64-release"], config.Legs.Keys.Order(StringComparer.Ordinal));
        Assert.All(config.Legs.Values, leg =>
        {
            Assert.Equal(project.Name, leg.Project);
            Assert.Equal(Os, leg.Os);
            Assert.Equal(Processor, leg.Processor);
            Assert.Null(leg.Emulator);
            Assert.Null(leg.Wsl);
            Assert.Null(leg.Ssh);
        });
        Assert.Equal(["linux-x86_64-debug", "linux-x86_64-release"], config.LegSets["gate"]);
    }

    [Fact]
    public void SeededLegs_AreForTheMachineInitRanOn()
    {
        var config = DefaultConfigFactory.Create([new DetectedProject("dotnet", "App.slnx", "App.slnx")], "windows", "arm64");

        Assert.Equal(["windows-arm64-debug", "windows-arm64-release"], config.Legs.Keys.Order(StringComparer.Ordinal));
        Assert.All(config.Legs.Values, leg =>
        {
            Assert.Equal("windows", leg.Os);
            Assert.Equal("arm64", leg.Processor);
        });
    }

    [Fact]
    public void ADotnetProject_NeedsNoToolchain_AndPointsAtItsSolution()
    {
        // dotnet resolves its own compiler, so a toolchain axis would only be noise - and every leg seeded builds all the
        // same, as the project type, witnessed by the assemblies the detector read: each was refused as naming no toolchain,
        // and with no outputs declared every build that passed was unwitnessed.
        var config = Create(new DetectedProject("dotnet", "App.slnx", "App.slnx") { BuildOutputs = ["bin/App/{configDir}/App.dll"] });

        Assert.Empty(config.Toolchains);
        Assert.Empty(config.Sanitizers);

        var project = Assert.Single(config.Projects);
        Assert.Equal("App.slnx", project.Path);
        Assert.Empty(project.DefaultToolchain);
        Assert.Equal(["bin/App/{configDir}/App.dll"], project.BuildOutputs.Select(output => output.Plain));
        Assert.Empty(HarnessConfigValidator.Validate(config));

        Assert.All(config.Legs, leg =>
        {
            var variant = VariantKey.For(config, leg.Value, leg.Value.Os);

            Assert.True(variant.CanBuild(leg.Key, project, leg.Value.Os, out var why), why);
            Assert.Equal($"bin/App/{leg.Value.Config}/App.dll", variant.BuiltProject(config, project).BuildOutputs[0].Plain);
        });
        Assert.Equal("dotnet", project.Test?.All?.Runner);
        Assert.Equal("--filter", project.Test?.All?.FilterArg);

        // A filter expression joins its alternatives by |, so the tests any of several units names run: the join the
        // harness owns for dotnet test, which init does not write.
        Assert.Null(project.Test?.All?.FilterJoin);

        // The results the seed asks dotnet test to write: a TRX per test project, read together as one digest. The
        // logger changes nothing the summary says, so the witness and the count stand.
        Assert.Equal(["{resultsDir}/*.trx"], project.Test?.All?.Results);
        Assert.Equal(
            ["test", "{buildProject}", "--no-build", "{buildArgs}", "--logger", "trx", "--results-directory", "{resultsDir}", "--filter", "ReportTests|FrameTests"],
            TestInvocationResolver.CommandFor(TestInvocationResolver.Resolve(project.Test!, Os), cores: 6, filters: ["ReportTests", "FrameTests"], excludes: null).Arguments);
    }

    [Fact]
    public void ADotnetProject_OnTheTestingPlatform_IsSeededWhatThePlatformReads()
    {
        // Microsoft.Testing.Platform refuses VSTest's --logger as an argument it cannot read, and gives every test
        // application of the solution the same arguments, so no framework's own report is seeded and none is read.
        var project = Assert.Single(Create(new DetectedProject("dotnet", "App.slnx", "App.slnx", TestingPlatform: true)).Projects);

        Assert.Null(project.Test?.All?.Results);
        Assert.Equal(
            ["test", "--solution", "{buildProject}", "--no-build", "{buildArgs}", "--no-launch-profile", "--results-directory", "{resultsDir}", "--filter", "ReportTests|FrameTests"],
            TestInvocationResolver.CommandFor(TestInvocationResolver.Resolve(project.Test!, Os), cores: 6, filters: ["ReportTests", "FrameTests"], excludes: null).Arguments);
    }

    /// <summary>
    /// The seeded dotnet test on Microsoft.Testing.Platform names the file by the option of what MSBuild on the seeded legs'
    /// system takes it for (SolutionFile.IsSolutionOn): a solution named in capitals is one on Windows and macOS and a
    /// project's on Linux, whatever system this test runs on.
    /// </summary>
    [Theory]
    [InlineData("windows", "--solution")]
    [InlineData("macos", "--solution")]
    [InlineData("linux", "--project")]
    public void ADotnetSolutionInCapitals_IsSeededAsWhatMSBuildOnTheLegsSystemTakesItFor(string os, string option)
    {
        var config = DefaultConfigFactory.Create([new DetectedProject("dotnet", "App.SLN", "App.SLN", TestingPlatform: true)], os, "x86_64");

        Assert.Equal(
            ["test", option, "{buildProject}", "--no-build", "{buildArgs}", "--no-launch-profile", "--results-directory", "{resultsDir}"],
            Assert.Single(config.Projects).Test?.All?.Args);
    }

    /// <summary>
    /// A package that takes the Flutter SDK is given <c>flutter test</c>, on a leg of each system by the program that system
    /// starts it by, whichever system wrote the file, which legs of all three share; and whatever else <c>dart test</c> is
    /// given, which both read alike.
    /// </summary>
    /// <param name="written">The system <c>init</c> runs on.</param>
    [Theory]
    [InlineData("windows")]
    [InlineData("linux")]
    [InlineData("macos")]
    public void AFlutterPackage_RunsFlutterTest_OnALegOfEachSystem(string written)
    {
        var dart = DefaultConfigFactory.Create([new DetectedProject("dart", ".", "pubspec.yaml")], written, "x86_64").Projects[0].Test!;
        var flutter = DefaultConfigFactory.Create([new DetectedProject("dart", ".", "pubspec.yaml") { Flutter = true }], written, "x86_64").Projects[0].Test!;

        Assert.Null(dart.Windows);

        foreach (var (os, runner) in new[] { ("windows", "flutter.bat"), ("linux", "flutter"), ("macos", "flutter") })
        {
            var given = TestInvocationResolver.Resolve(dart, os);
            var resolved = TestInvocationResolver.Resolve(flutter, os);

            Assert.Equal(("dart", runner), (given.Runner, resolved.Runner));
            Assert.Equal(given.Args, resolved.Args);
            Assert.Equal(given.CoresArgs, resolved.CoresArgs);
            Assert.Equal(given.Results, resolved.Results);
            Assert.Equal((given.FilterArg, given.SuccessPattern, given.CountPattern), (resolved.FilterArg, resolved.SuccessPattern, resolved.CountPattern));
        }
    }

    [Fact]
    public void ADartProject_RunsDartTest()
    {
        var config = Create(new DetectedProject("dart", ".", "pubspec.yaml"));

        Assert.Equal("dart", Assert.Single(config.Projects).Test?.All?.Runner);

        // dart runs only a test every --name matches, so several units reach it as one regular expression, joined by
        // the join the harness owns for dart test, which init does not write.
        Assert.Equal(("--name", (string?)null), (config.Projects[0].Test?.All?.FilterArg, config.Projects[0].Test?.All?.FilterJoin));

        // The results the seed asks dart test to write: the JSON stream beside the reporter the console keeps, its
        // summary - the witness and the count - unchanged by the file beside it.
        Assert.Equal(["{resultsDir}/dart-test-results.jsonl"], config.Projects[0].Test?.All?.Results);
        Assert.Equal(
            ["test", "--reporter=expanded", "--file-reporter", "json:{resultsDir}/dart-test-results.jsonl", "--name", "parser|lexer", "--concurrency=6"],
            TestInvocationResolver.CommandFor(TestInvocationResolver.Resolve(config.Projects[0].Test!, Os), cores: 6, filters: ["parser", "lexer"], excludes: null).Arguments);
    }

    [Theory]
    [InlineData("100% tests passed, 0 tests failed out of 12", "cmake", false, 12)]
    [InlineData("100% tests passed out of 12", "cmake", false, 12)]
    [InlineData("88% tests passed, 1 tests failed out of 8", "cmake", false, 8)]
    [InlineData("Test run summary: Passed!\n  total: 259\n  failed: 0\n  succeeded: 257", "dotnet", true, 259)]
    [InlineData(
        "Passed!  - Failed:     0, Passed:    42, Skipped:     0, Total:    42, Duration: 1 s - U.dll (net10.0)\n"
            + "Passed!  - Failed:     0, Passed:     7, Skipped:     1, Total:     8, Duration: 2 s - T.dll (net10.0)",
        "dotnet",
        false,
        50)]
    [InlineData("00:02 +42 ~1: All tests passed!", "dart", false, 42)]
    [InlineData("00:02 +42: All tests passed!", "dart", false, 42)]
    public void SeededPatterns_MatchTheirRunnersSummaries(string summary, string projectType, bool testingPlatform, int total)
    {
        // A seeded pattern that never matches would report every healthy run as unwitnessed.
        var invocation = Assert.Single(Create(new DetectedProject(projectType, ".", "marker", testingPlatform)).Projects).Test?.All;

        Assert.NotNull(invocation);
        Assert.Matches(invocation.SuccessPattern!, summary);
        Assert.Equal(total, TestService.CountFrom(TestService.CompileCountPattern(invocation.CountPattern), PhaseOutput.Of(summary)));
    }

    /// <summary>
    /// The README and 'help config' name the count pattern init writes for ctest as it is written, so a configuration an
    /// earlier version wrote is mended by what they say.
    /// </summary>
    [Fact]
    public void CtestsCountPattern_IsTheOneTheDocumentsName()
    {
        var written = Create(new DetectedProject("cmake", ".", "CMakeLists.txt")).Projects[0].Test!.All!.CountPattern!;

        Assert.Contains($"changed to `{written}`, which `init` writes now", Prose.Document("README.md"), StringComparison.Ordinal);
        Assert.Contains($"the pattern init writes, '{written}', reads both", Prose.Words(HelpTopics.Render("config")), StringComparison.Ordinal);
    }

    [Fact]
    public void SeededTestRunners_ReceiveTheirCoreCount()
    {
        var ctest = Create(new DetectedProject("cmake", ".", "CMakeLists.txt")).Projects[0].Test?.All;
        var dart = Create(new DetectedProject("dart", ".", "pubspec.yaml")).Projects[0].Test?.All;

        Assert.Equal(["CTEST_PARALLEL_LEVEL"], ctest?.CoresEnv);
        Assert.Equal(["--concurrency={cores}"], dart?.CoresArgs);
    }

    [Fact]
    public void OnlyTheFirstDetectedProject_IsDeclared()
    {
        // Detection order is the priority order; the rest are for the user to add.
        var config = DefaultConfigFactory.Create(
            [
                new DetectedProject("cmake", ".", "CMakeLists.txt"),
                new DetectedProject("dotnet", "App.sln", "App.sln"),
            ],
            Os,
            Processor);

        Assert.Equal("cmake", Assert.Single(config.Projects).Type);
    }

    [Fact]
    public void NothingDetected_StillYieldsConfigurations_ButNoLegs()
    {
        var config = DefaultConfigFactory.Create([], Os, Processor);

        Assert.Null(config.Defaults.Project);
        Assert.Empty(config.Projects);
        Assert.Empty(config.Legs);
        Assert.Empty(config.LegSets);
        Assert.Empty(config.Hosts.Wsl);
        Assert.Empty(config.Hosts.Ssh);
        Assert.Equal(["debug", "release"], config.BuildConfigs.Keys.Order(StringComparer.Ordinal));
    }

    [Theory]
    [InlineData("cmake")]
    [InlineData("dotnet")]
    [InlineData("dart")]
    [InlineData(null)]
    public void TheSeed_PassesValidation_AndSurvivesTheFileUnchanged(string? projectType)
    {
        // init must never write a configuration the tool then refuses to read.
        IReadOnlyList<DetectedProject> detected = projectType is null
            ? []
            : [new DetectedProject(projectType, ".", "marker")];

        var config = DefaultConfigFactory.Create(detected, Os, Processor);
        Assert.Empty(HarnessConfigValidator.Validate(config));

        using var temp = new TempDirectory();
        var store = new JsonConfigStore(new PhysicalFileSystem(FilePermissionsFactory.Create()));
        var path = temp.Combine("config.json");

        store.Save(path, config);
        var loaded = store.Load(path);

        Assert.Equal(store.Serialize(config), store.Serialize(loaded));
    }

    private static HarnessConfig Create(DetectedProject project) => DefaultConfigFactory.Create([project], Os, Processor);
}
