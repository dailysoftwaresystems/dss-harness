using DssHarness.Core.Build;
using DssHarness.Core.Configuration;
using DssHarness.Core.Legs;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Platform;
using DssHarness.Core.Repository;
using DssHarness.Core.Worktrees;

namespace DssHarness.Tests;

/// <summary>
/// How long a path a build is counted to make, and which trees of a run it is counted in: arithmetic over lengths, held to
/// Windows' own limit on every system, of a repository whose folder has 54 characters.
/// </summary>
public sealed class PathReservesTests
{
    private const int WindowsLimit = 260;

    private static readonly VariantKey Gcc = new("x86_64", "gcc", "debug", null);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>
    /// The longer of what is declared and what the last build of the variant left is counted, the other said beside it: of
    /// each tree what its latest build recorded, never an old longer one; and never what another variant's build left.
    /// </summary>
    [Fact]
    public void TheLongerOfTheDeclaredAndTheMeasuredReserveCounts_AndEachTreesLatestBuildIsTheMeasure()
    {
        using var temp = new TempDirectory();
        var (main, other) = (temp.Combine("main"), temp.Combine("other"));
        var clang = new VariantKey("x86_64", "clang", "debug", null);

        Built(main, Gcc, 110);
        Built(other, Gcc, 120);
        Built(main, clang, 150);

        Assert.Equal(new CountedReserve(120, ReserveSource.Measured, Gcc.DirectoryName, "worktree one"), Reserves(null).For(Gcc));
        Assert.Equal(new CountedReserve(120, ReserveSource.Measured, Gcc.DirectoryName, "worktree one", 100), Reserves(100).For(Gcc));
        Assert.Equal(new CountedReserve(130, ReserveSource.Declared, Gcc.DirectoryName, string.Empty, 120), Reserves(130).For(Gcc));

        // Its names were made shorter, and it was built again.
        Built(other, Gcc, 100);
        Assert.Equal(new CountedReserve(110, ReserveSource.Measured, Gcc.DirectoryName, "the main checkout"), Reserves(null).For(Gcc));

        // A leg that builds nothing has none, whatever is declared.
        Assert.Null(Reserves(130).For(new VariantKey("x86_64", VariantKey.NoToolchain, "debug", null)));

        PathReserves Reserves(int? declared) => PathReserves.Of(
            new WorktreeSettings { PathBudgetReserve = declared },
            [(Gcc, Project("cmake")), (clang, Project("cmake"))],
            new HarnessConfig(),
            new HarnessFactory().FileSystem,
            [new RepositoryTree(main, "the main checkout"), new RepositoryTree(other, "worktree one")],
            new UnbuiltTree([], _ => null));
    }

    /// <summary>
    /// What CMake makes to check the compiler and removes again is counted where what was left, declared or guessed is shorter - a project measured at 54 passed for a tree its first configure failed in -
    /// and no reserve is named that would let such a tree through. Another build system that removes nothing is counted as it was measured.
    /// </summary>
    [Fact]
    public void ACMakeBuild_IsCountedAsNoLessThanWhatItsConfigureMakesAndRemoves()
    {
        using var temp = new TempDirectory();
        const int Check = 95;
        Built(temp.Path, Gcc, 54);

        var measured = Of("cmake", null).For(Gcc)!;

        Assert.Equal(new CountedReserve(Check, ReserveSource.Removed, Gcc.DirectoryName, "cmake", 54), measured);
        Assert.Equal(Check, Of("cmake", 60).For(Gcc)!.Length);
        Assert.Equal(Check, Of("cmake", 120).With(60).For(Gcc)!.Length);
        Assert.Equal((120, ReserveSource.Declared), Of("cmake", 120).For(Gcc) is { } declared ? (declared.Length, declared.Source) : default);
        Assert.Equal((54, ReserveSource.Measured), Of("dotnet", null).For(Gcc) is { } dotnet ? (dotnet.Length, dotnet.Source) : default);

        var budget = new PathBudget(new HostPlatform());
        PathBudgetResult At(int reserve) => budget.Check(new string('d', 150), reserve, 20, WindowsLimit);

        // 150 + a separator + 54 + 20 = 225 would pass; the check of the compiler does not fit.
        Assert.True(At(54).IsWithinBudget);
        Assert.Equal(
            " 95 of those characters are the longest path cmake itself makes below a build directory in every build and removes again, so no shorter name and no setting of the reserve mends it.",
            PathReserves.Mend(At(measured.Length), measured, reserve => At(Of("cmake", null).With(reserve).For(Gcc)!.Length)));

        PathReserves Of(string type, int? declared) => PathReserves.Of(
            new WorktreeSettings { PathBudgetReserve = declared },
            [(Gcc, Project(type))],
            new HarnessConfig(),
            new HarnessFactory().FileSystem,
            [new RepositoryTree(temp.Path, RepositoryTree.MainCheckout)],
            new UnbuiltTree([], _ => null));
    }

    /// <summary>What a refusal says of the reserve: declared, measured and in which tree, or a guess; each with the other where both are known, and what mends it.</summary>
    [Fact]
    public void ARefusalSaysWhatTheReserveIsCountedBy_AndWhatMendsIt()
    {
        var budget = new PathBudget(new HostPlatform());
        PathBudgetResult Of(int reserve) => budget.Check(new string('d', 100), reserve, 20, WindowsLimit);
        string Said(CountedReserve counted) => PathReserves.Mend(Of(counted.Length), counted, Of);

        Assert.Equal(
            " 150 of those characters are the longest path the last build of 'v' made below its build directory, in worktree one: where its names are shorter by now, a build from clean there measures it again.",
            Said(new CountedReserve(150, ReserveSource.Measured, "v", "worktree one")));
        Assert.Equal(
            " 150 of those characters are the longest path the last build of 'v' made below its build directory, in worktree one, longer than the 100 worktrees.pathBudgetReserve declares: "
            + "where its names are shorter by now, a build from clean there measures it again.",
            Said(new CountedReserve(150, ReserveSource.Measured, "v", "worktree one", 100)));
        Assert.Equal(
            " 150 of those characters are a guess, for no build of 'v' was made on this machine yet: reckoned so. Build it once in the main checkout, which measures it; or, where no build of yours "
            + "makes a path longer than 138 below its build directory, set worktrees.pathBudgetReserve to 138 in config.json, and this fits.",
            Said(new CountedReserve(150, ReserveSource.Guessed, "v", "reckoned so")));
        Assert.Equal(
            " 150 of those characters are worktrees.pathBudgetReserve, the longest path a build makes below its build directory: where no build of yours makes one longer than 138, set it to 138 in "
            + "config.json, and this fits. The longest path the last build of 'v' here made there has 54, where worktrees.pathBudgetReserve declares 150.",
            Said(new CountedReserve(150, ReserveSource.Declared, "v", string.Empty, 54)));
        Assert.Equal(string.Empty, PathReserves.Mend(Of(150), null, Of));
    }

    /// <summary>
    /// A run is asked only for the trees its workflow can make, each build counted as it is known. The reported case, a
    /// workflow of one leg step that makes no agent's worktree, starts, and so does one that makes an agent's where the
    /// build's longest path is really 54; a build that really goes too deep is refused, and so is one of CMake never made
    /// here, saying that its length is a guess.
    /// </summary>
    /// <param name="type">The project's type.</param>
    /// <param name="agent">Whether the workflow makes an agent, whose worktree the leg step works in.</param>
    /// <param name="measured">How long a path the last build made; null where none was.</param>
    /// <param name="refused">What the refusal says; null where the run starts.</param>
    [Theory]
    [InlineData("cmake", false, null, null)]
    [InlineData("cmake", false, 163, null)]
    [InlineData("cmake", true, 54, null)]
    [InlineData("cmake", true, 163, " 163 of those characters are the longest path the last build of 'x86_64-gcc-debug' made below its build directory, in the main checkout: ")]
    [InlineData("cmake", true, null, " 163 of those characters are a guess, for no build of 'x86_64-gcc-debug' was made on this machine yet: ")]
    [InlineData("dotnet", true, null, null)]
    public void ARunsStart_AsksOnlyForTheTreesItsWorkflowMakes_ByWhatItsBuildsReallyNeed(string type, bool agent, int? measured, string? refused)
    {
        using var temp = new TempDirectory();
        var refusal = Start(temp, type, agent, measured, copy: false, folder: 54);

        if (refused is null)
        {
            Assert.Null(refusal);
        }
        else
        {
            Assert.StartsWith("run 'r1' of 'small' would work in paths too long for this machine - the deepest of its agents' worktrees ", refusal, StringComparison.Ordinal);
            Assert.Contains(refused, refusal, StringComparison.Ordinal);
            Assert.EndsWith(" Nothing was made.", refusal, StringComparison.Ordinal);
        }
    }

    /// <summary>A leg step that works in a copy kept in the main checkout is held to the limit there, with no agent anywhere: refused where the copy's build is too deep, started where it is not.</summary>
    [Theory]
    [InlineData(54, null)]
    [InlineData(150, "the main checkout with the copies and workers its leg steps keep inside it: ")]
    public void ALegStepsCopyInTheMainCheckout_IsHeldToTheLimitThere(int measured, string? refused)
    {
        using var temp = new TempDirectory();
        var refusal = Start(temp, "cmake", agent: false, measured, copy: true, folder: 80);

        Assert.Equal(refused is not null, refusal is not null);
        Assert.Contains(refused ?? string.Empty, refusal ?? string.Empty, StringComparison.Ordinal);
    }

    /// <summary>
    /// A sweep's workers are counted where it keeps them: in the main checkout, in the worktree of the agent it names, or
    /// in the copy of the commit its base names, in the run's own directory.
    /// </summary>
    [Theory]
    [InlineData("", "the main checkout with ")]
    [InlineData("    in: make\n", "the deepest of its agents' worktrees ")]
    [InlineData("    base: HEAD\n", "the copy of a commit a sweep of its ")]
    [InlineData("    base: HEAD\n", null, null)]
    [InlineData("    base: HEAD\n", null, "arms.txt", "dotnet")]
    public void ASweepsWorkers_AreCountedWhereItKeepsThem(string key, string? what, string? registry = "arms.txt", string type = "cmake")
    {
        var platform = new HostPlatform();
        var main = Path.Combine(Path.GetTempPath(), "repo");
        var definition = WorkflowFileParser.Parse(
            "workflows/small/small.yml",
            "name: small\nsteps:\n" + (key.Contains("make", StringComparison.Ordinal) ? "  - name: make\n    type: create-agent\n    agent: worker.md\n" : string.Empty) + "  - name: sweep\n    type: check-mutations\n" + key);
        var config = Config(type, copy: false, limit: 40, registry);
        var over = FlowRunPaths.AtStart(new PathBudget(platform), new HarnessContext(new HarnessLayout(main, main), config), "r1", definition, platform.PlatformKey, TestReserves.Of(config.Worktrees));

        // No sweep is made where the repository declares no arms, nor of a build no sweep can read: no tree of one is asked for.
        if (what is null)
        {
            Assert.Null(over);
            return;
        }

        Assert.StartsWith(what, over!.What, StringComparison.Ordinal);
        Assert.False(over.Result.IsWithinBudget);
        Assert.Equal(TestReserves.Longest, over.Counted!.Length);
    }

    /// <summary>
    /// A .NET build never made is reckoned from the names its artifacts layout is made of: no shorter than what a build of
    /// such projects was measured to make, longer for a longer project, framework, runtime or package.
    /// </summary>
    [Fact]
    public void ADotnetBuildNeverMade_IsReckonedFromTheNamesOfItsProjectsAndPackages()
    {
        // This repository's own: its builds were measured to make paths of 95 and 93 characters.
        const string Tool = "src/DssHarness.BuildTool/DssHarness.BuildTool.csproj";
        const string Tests = "tests/dss-harness-test/dss-harness-test.csproj";
        const string Kept = @"obj\DssHarness.BuildTool\release\DssHarness.BuildTool.GeneratedMSBuildEditorConfig.editorconfig";
        const string Put = @"bin\dss-harness-test\release\runtimes\win\lib\net6.0\System.Diagnostics.EventLog.Messages.dll";

        Assert.InRange(Of((Tool, "<Project />")), Kept.Length, Kept.Length + 10);
        Assert.InRange(Of((Tests, "<Project />")), Put.Length, Put.Length + 10);

        var plain = Of((Tests, "<Project />"));
        Assert.Equal(plain + "_net10.0-android".Length, Of((Tests, "<Project><PropertyGroup><TargetFrameworks>net9.0;net10.0-android</TargetFrameworks></PropertyGroup></Project>")));
        Assert.Equal(plain + "_linux-musl-arm64".Length, Of((Tests, "<Project />"), ("Directory.Build.props", "<Project><PropertyGroup><RuntimeIdentifier>linux-musl-arm64</RuntimeIdentifier></PropertyGroup></Project>")));
        Assert.True(Of((Tests, $"<Project><ItemGroup><PackageReference Include=\"{new string('p', 60)}\" /></ItemGroup></Project>")) > plain);

        // A file that is no project's says nothing of itself, and a name another property makes is not one.
        Assert.Equal(plain, Of((Tests, "<Project><PropertyGroup>")));
        Assert.Equal(plain, Of((Tests, "<Project><PropertyGroup><AssemblyName>$(ALongPropertyThatNamesTheAssemblyOfTheProjectAndMoreThanThatToo)</AssemblyName></PropertyGroup></Project>")));

        static int Of(params (string Path, string Text)[] files)
        {
            var config = new HarnessConfig { BuildConfigs = { ["release"] = new BuildConfiguration { DotnetConfiguration = "Release" } } };

            return BuildAdapters.Find("dotnet")!
                .Unbuilt(config, Project("dotnet"), new VariantKey("x86_64", "dotnet", "release", null), new UnbuiltTree([.. files.Select(file => file.Path)], path => files.First(file => file.Path == path).Text))
                .Length;
        }
    }

    /// <summary>
    /// Read of a repository: a guess from the files it tracks until a build is made in one of its trees, then what that build
    /// left - in the main checkout, in a worktree, or in a leg's copy kept in one.
    /// </summary>
    [Fact]
    public async Task TheReservesOfARepository_AreReadOfItsTreesAndItsFiles()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var config = Config("dotnet", copy: false, limit: 4000);
        temp.WriteFile("src/A/ProjectOfALongName.csproj", "<Project />");
        await harness.InitializeHarnessAsync(temp.Path, Token, config);
        await harness.CommitAllAsync(temp.Path, "a project", Token);
        var context = await harness.ContextLoader.LoadAsync(temp.Path, Token);
        var variant = VariantKey.For(config, config.Legs["here"], harness.Platform.PlatformKey);

        async Task<CountedReserve> ReadAsync()
            => (await PathReserves.ReadAsync(context, harness.GitClient, harness.FileSystem, harness.Platform, _ => { }, Token)).For(variant)!;

        var guessed = await ReadAsync();
        Assert.Equal(ReserveSource.Guessed, guessed.Source);
        Assert.Contains("the names of the repository's projects", guessed.Said, StringComparison.Ordinal);

        Built(temp.Path, variant, 60);
        Assert.Equal((60, ReserveSource.Measured, RepositoryTree.MainCheckout), (await ReadAsync() is var here ? (here.Length, here.Source, here.Said) : default));

        var made = await harness.WorktreeService.CreateAsync(temp.Path, "wt", useRandomName: false, Token);
        Assert.True(made.Succeeded, made.Outcome.Message);
        Built(LegCopies.PathOf(made.Path!, variant), variant, 70);
        Assert.Equal((70, "worktree wt's leg copy"), (await ReadAsync() is var there ? (there.Length, there.Said) : default));
    }

    /// <summary>Where the repository's trees could not all be listed, the reading says so in a line, with why and by whose builds the paths are measured then; and nothing where all were.</summary>
    [Theory]
    [InlineData(null, false, "")]
    [InlineData("git did not answer.", false, "not every worktree of the repository here could be listed, so how long the paths of a build are is measured by the builds in the main checkout alone: git did not answer.")]
    [InlineData("git did not answer", true, "not every worktree of the repository here could be listed, so how long the paths of a build are is measured by the builds in the trees that were listed alone: git did not answer.")]
    public async Task TreesThatCannotBeListed_AreSaid_WithWhy(string? unlisted, bool another, string said)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var config = Config("cmake", copy: false, limit: 4000);
        var lines = new List<string>();
        Built(temp.Path, Gcc, 100);
        List<RepositoryTree> trees = [new(temp.Path, RepositoryTree.MainCheckout)];

        if (another)
        {
            trees.Add(new RepositoryTree(temp.Combine("wt"), "worktree wt"));
        }

        var reserves = await PathReserves.ReadAsync(
            new HarnessContext(new HarnessLayout(temp.Path, temp.Path), config),
            [(Gcc, config.Projects[0])],
            _ => Task.FromResult(new RepositoryTreesFound(trees, unlisted)),
            harness.GitClient,
            harness.FileSystem,
            lines.Add,
            Token);

        Assert.Equal(100, reserves.For(Gcc)!.Length);
        Assert.Equal(said, string.Join("|", lines));
    }

    /// <summary>What a start of a one-step workflow says in a repository whose folder has <paramref name="folder"/> characters, whose builds are recorded in <paramref name="temp"/>.</summary>
    private static string? Start(TempDirectory temp, string type, bool agent, int? measured, bool copy, int folder)
    {
        var platform = new HostPlatform();
        var root = Path.GetPathRoot(Path.GetTempPath())!;
        var main = root + new string('r', folder - root.Length);
        var config = Config(type, copy, WindowsLimit);
        var variant = VariantKey.For(config, config.Legs["here"], platform.PlatformKey);
        var definition = WorkflowFileParser.Parse(
            "workflows/small/small.yml",
            "name: small\nsteps:\n" + (agent ? "  - name: make\n    type: create-agent\n    agent: worker.md\n" : string.Empty) + "  - name: build\n    type: build\n" + (agent ? "    in: make\n" : string.Empty));

        if (measured is { } length)
        {
            Built(temp.Path, variant, length);
        }

        var reserves = PathReserves.Of(
            config.Worktrees,
            [(variant, config.Projects[0])],
            config,
            new HarnessFactory().FileSystem,
            [new RepositoryTree(temp.Path, "the main checkout")],
            new UnbuiltTree(["src/Shop.Catalogue.Service/Shop.Catalogue.Service.csproj"], _ => "<Project />"));

        return FlowRunPaths.RefusalAtStart(new PathBudget(platform), new HarnessContext(new HarnessLayout(main, main), config), "r1", definition, platform.PlatformKey, reserves, written: 60);
    }

    private static HarnessConfig Config(string type, bool copy, int limit, string? registry = null) => new()
    {
        BuildConfigs = { ["debug"] = new BuildConfiguration() },
        Toolchains = { ["gcc"] = new ToolchainConfig { Generator = "Ninja", Env = { ["CC"] = "gcc" } } },
        Mutations = new MutationSettings { Registry = registry },
        Projects = [Project(type)],
        Legs = { ["here"] = new LegConfig { Os = new HostPlatform().PlatformKey, Processor = "x86_64", Toolchain = type == "cmake" ? "gcc" : null, Config = "debug", LocalCopy = copy } },
        Worktrees = new WorktreeSettings { PathLimit = limit },
    };

    private static ProjectConfig Project(string type) => new() { Name = "app", Type = type };

    /// <summary>A build of <paramref name="variant"/> in <paramref name="tree"/> that left a longest path of <paramref name="deepest"/>, as its record says it.</summary>
    private static void Built(string tree, VariantKey variant, int deepest)
    {
        var directory = variant.DirectoryUnder(tree);

        Directory.CreateDirectory(directory);
        File.WriteAllText(
            Path.Combine(directory, BuildRecord.FileName),
            new BuildRecord(null, variant.DirectoryName, null, new Dictionary<string, string>(), new Dictionary<string, DateTime>()) { Deepest = deepest, Project = "app" }.Write());
    }
}
