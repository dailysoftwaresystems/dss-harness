using DssHarness.Core.Configuration;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Repository;
using DssHarness.Core.Sync;

namespace DssHarness.Tests;

/// <summary>
/// What sync.neverTransfer and sync.exclude cover. One matcher decides it for both sides of a sync,
/// because a file protected by the plan and listed by the host's walk is a file one side deletes
/// and the other keeps.
/// </summary>
public sealed class PathPatternsTests
{
    /// <summary>
    /// The configuration's reading of a path - either slash on every system - is said with what it covers where it is used
    /// (a runner's <c>cleanDirectories</c>, the worktrees root) and its exceptions, as the code reads them:
    /// <c>test.inputs</c>, a list of the tree's own paths, and a project's <c>path</c> and each <c>workingDirectory</c>, read
    /// as this machine spells a path, so on Linux and macOS a backslash in one is a character of a name. Red where the
    /// account said <c>test.inputs</c> was the one exception, or left out where the cleaned directories and the worktrees
    /// root are read.
    /// </summary>
    [Fact]
    public void TheArchitecture_SaysTestInputsAreReadAsThisMachineSpellsAPath()
    {
        var architecture = Prose.Document("docs", "architecture.md");

        Assert.Contains(
            Prose.Words(
                "a runner's `cleanDirectories` as they are emptied "
                + $"(`{nameof(DssHarness.Core.Runners.RunnerRunService)}`), the worktrees root as worktrees are made under it "
                + $"(`{nameof(HarnessLayout)}.{nameof(HarnessLayout.WorktreesDirectoryUnder)}`), `mutations.registry` and "
                + "`mutations.textDirectory` as a sweep, a listing and the arms' gate read them "
                + $"(`{nameof(DssHarness.Core.Mutations.TreeRegistryFiles)}.{nameof(DssHarness.Core.Mutations.TreeRegistryFiles.Configured)}`), each of "
                + $"`ci.workflows` as `check-ci-legs` reads it (`{nameof(DssHarness.Core.Ci.CiLegsService)}`), a project's `buildOutputs` as a build is held "
                + $"to them and `{{product}}` names one (`{nameof(ProjectConfig)}.{nameof(ProjectConfig.DeclaredOutputs)}`), each read where it is used as its "
                + "check at load reads it. "
                + "Its exceptions are `test.inputs`: a list of the tree's own paths, which a leg fingerprints, lists and watches as "
                + "this machine's file system names them, so each is read as this machine spells a path "
                + $"(`{nameof(DssHarness.Core.FileSystem.PathContainment)}.{nameof(DssHarness.Core.FileSystem.PathContainment.Forward)}`, "
                + $"`{nameof(DssHarness.Core.Testing.TestService)}.{nameof(DssHarness.Core.Testing.TestService.PatternsDirectory)}`)"),
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            Prose.Words(
                "and a project's `path` (`projects`) and each `workingDirectory` - a leg's, a runner step's, a set-up's - joined to "
                + "the tree as this machine spells a path wherever they are read"),
            architecture,
            StringComparison.Ordinal);
    }

    /// <summary>
    /// An entry is rooted unless it says otherwise, which is what every configuration written
    /// before this means. A bare name covering that name at any depth would quietly stop
    /// transferring nested directories to every host, and a build needing one would start failing
    /// for a reason nothing in the file changed to cause.
    /// </summary>
    [Theory]
    [InlineData("build", "build", true)]
    [InlineData("build", "build/app.o", true)]
    [InlineData("build", "src/build", false)]
    [InlineData("build", "src/build/app.o", false)]
    [InlineData("build", "rebuild", false)]
    public void ABareEntry_IsRooted(string pattern, string path, bool covered)
        => Assert.Equal(covered, PathPatterns.Matches([pattern], path));

    /// <summary>
    /// An entry of the harness's own configuration is read with either slash parting its names on every system, for one
    /// configuration serves every system it runs on: <c>src\gen/</c> is the directory <c>src/gen</c> on Linux and macOS
    /// too, where a path of the system itself holds a backslash as a character of a name
    /// (<see cref="PathPatterns.NormalizePath"/>). One owner reads it so (<see cref="PathPatterns.Slashed"/>), and
    /// <see cref="PathPatterns.Normalize"/> reads through it.
    /// </summary>
    [Fact]
    public void AConfiguredEntry_IsReadWithEitherSlashOnEverySystem()
    {
        Assert.Equal("src/gen/", PathPatterns.Slashed(@"src\gen/"));
        Assert.Equal("src/gen", PathPatterns.Normalize(@".\src\gen\"));
        Assert.Equal(OperatingSystem.IsWindows() ? "src/gen" : @"src\gen", PathPatterns.NormalizePath(@"src\gen"));
    }

    /// <summary>
    /// A cache directory appears wherever its language put it, and a list that can only name one
    /// path at a time is a list nobody can keep correct. Measured on a consumer's host: two
    /// directories a deletion wave emptied survived because __pycache__ remained in them.
    /// </summary>
    [Theory]
    [InlineData("**/__pycache__", "__pycache__", true)]
    [InlineData("**/__pycache__", "scripts/a/__pycache__", true)]
    [InlineData("**/__pycache__", "scripts/a/__pycache__/x.pyc", true)]
    [InlineData("**/__pycache__", "scripts/a/x.py", false)]
    [InlineData("**/node_modules", "web/ui/node_modules/left-pad/index.js", true)]
    public void AnAnyDepthEntry_CoversThatNameWhereverItIs(string pattern, string path, bool covered)
        => Assert.Equal(covered, PathPatterns.Matches([pattern], path));

    /// <summary>
    /// On whole segments. Without that, '**/cache' would cover 'src/mycache', a different directory
    /// with a similar name, and the reader would never see it go.
    /// </summary>
    [Theory]
    [InlineData("src/mycache")]
    [InlineData("src/mycache/x")]
    [InlineData("cacheable")]
    public void AnAnyDepthEntry_MatchesWholeSegmentsOnly(string path)
        => Assert.False(PathPatterns.Matches(["**/cache"], path));

    /// <summary>
    /// A pattern that looks like a glob and is compared as text matches nothing. Refused where the
    /// configuration is read, so the reader gets the line rather than a list that silently protects
    /// nothing.
    /// </summary>
    [Theory]
    [InlineData("src/**/cache")]
    [InlineData("*.pyc")]
    [InlineData("**/")]
    [InlineData("")]
    [InlineData("build/./x")]
    [InlineData("build//x")]
    [InlineData("**/./x")]
    [InlineData("{.env,secrets}")]
    [InlineData("**/{a,b}")]
    [InlineData("x{y{a},b}/z")]
    [InlineData("{src/a,lib}")]
    public void APatternThisCannotUnderstand_IsRefused(string pattern)
        => Assert.NotNull(PathPatterns.Problem(pattern));

    [Theory]
    [InlineData("build")]
    [InlineData("**/__pycache__")]
    [InlineData(".harness-config")]
    [InlineData("./build")]
    [InlineData("tools/build/")]
    [InlineData("app/[id]")]
    [InlineData("{{cookiecutter.slug}}")]
    [InlineData("a{b")]
    [InlineData("a{b,c")]
    [InlineData("a,b}")]
    [InlineData("a,{b}")]
    public void APatternThisUnderstands_IsAccepted(string pattern)
        => Assert.Null(PathPatterns.Problem(pattern));

    /// <summary>
    /// A path spelled with a '.' segment or a doubled separator inside it names, to the file system, the
    /// path without them - and compared as written, matches nothing. Said with the one spelling to write;
    /// a leading './' and a trailing separator are read past everywhere, and are not counted.
    /// </summary>
    [Theory]
    [InlineData(".harness-config/./worktrees", ".harness-config/worktrees")]
    [InlineData("wt//trees", "wt/trees")]
    [InlineData("**/./x", "**/x")]
    public void APathSpelledTwoWays_IsNamedWithTheOneSpelling(string path, string spelling)
    {
        Assert.EndsWith($"write '{spelling}'", PathPatterns.Misspelling(path), StringComparison.Ordinal);
        Assert.EndsWith($"write '{spelling}'", PathPatterns.Problem(path), StringComparison.Ordinal);
    }

    /// <summary>Both spellings arrive, and a Windows source must match a Linux copy.</summary>
    [Theory]
    [InlineData(@"scripts\a\__pycache__")]
    [InlineData("./scripts/a/__pycache__")]
    [InlineData("/scripts/a/__pycache__/")]
    public void APathSpelledAnyWay_IsTheSamePath(string path)
        => Assert.True(PathPatterns.Matches(["**/__pycache__"], path));
}

/// <summary>
/// A protective rule that silently matches nothing is worse than no rule: the name in the file
/// reads as evidence the thing is protected, and any reader stops there. Measured on a consumer's
/// tree, of seventeen entries three protected nothing — one of them '.secrets', while a second
/// .secrets three levels down, the directory this tool's own design names as where a host
/// credential goes, was covered by nothing.
/// </summary>
public sealed class SyncExclusionsReachTests
{
    [Fact]
    public void ARootedEntryThatMatchesNothing_WhileTheNameExistsDeeper_IsNamed()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();

        // No .secrets at the root; one three levels down, exactly the shape that was measured.
        Directory.CreateDirectory(temp.Combine(".harness-config", "sshItems", "vps", ".secrets"));
        Directory.CreateDirectory(temp.Combine("build"));

        var exclusions = new SyncExclusions(
            new SyncConfig { NeverTransfer = [".secrets", "build"] },
            worktreesRoot: ".worktrees");

        var named = Searched(exclusions, harness, temp.Path);

        // '.secrets' protects nothing and is named; 'build' is at the root and is not.
        Assert.Equal([".secrets"], named.MatchingNothing);
    }

    /// <summary>
    /// What a sync.neverTransfer entry covers, and the worktrees root, are not searched: what they hold
    /// is kept from every sync already, by an entry the configuration's author wrote, and each worktree
    /// is a checkout of its own. Measured on a consumer's tree, nearly every directory lay in there, and a
    /// search that went in spent its whole budget before it reached the rest, saying so on every sync.
    /// Left out, the search finishes, and still names the entry a name outside them shows protects
    /// nothing - never one whose name is found only in there.
    /// </summary>
    [Fact]
    public void WhatAnotherEntryWithholds_IsNotSearched_SoTheSearchFinishes()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();

        for (var index = 0; index < 20; index++)
        {
            Directory.CreateDirectory(temp.Combine("build", $"b{index}"));
            Directory.CreateDirectory(temp.Combine(".worktrees", $"w{index}", "node_modules"));
        }

        Directory.CreateDirectory(temp.Combine("build", "lib", ".secrets"));
        Directory.CreateDirectory(temp.Combine("scripts", "a", "__pycache__"));

        var exclusions = new SyncExclusions(
            new SyncConfig { NeverTransfer = ["build", "__pycache__", ".secrets", "node_modules"] },
            worktreesRoot: ".worktrees");

        var report = Searched(exclusions, harness, temp.Path);

        Assert.Equal(["__pycache__"], report.MatchingNothing);
    }

    /// <summary>
    /// The harness's own directory is still searched, though git ignores most of it by design - a host's
    /// directory under sshItems among it, as git lists it to a sync under init's own rules, or all of it
    /// in a tree that ignores the whole directory - since a .secrets there is what this was written to
    /// find. The worktrees root inside it, where it is by default, is not gone into, however many
    /// directories its worktrees hold.
    /// </summary>
    [Theory]
    [InlineData(".harness-config/sshItems/vps")]
    [InlineData(".harness-config")]
    public void TheHarnessDirectory_IsSearched_ButNotTheWorktreesRootInsideIt(string ignored)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();

        Directory.CreateDirectory(temp.Combine(".harness-config", "sshItems", "vps", ".secrets"));
        Directory.CreateDirectory(temp.Combine(".harness-config", "worktrees", "feature", "node_modules"));

        for (var index = 0; index < 20; index++)
        {
            Directory.CreateDirectory(temp.Combine(".harness-config", "worktrees", "feature", $"src{index}"));
        }

        var exclusions = new SyncExclusions(
            new SyncConfig { NeverTransfer = [".secrets", "node_modules"] },
            worktreesRoot: ".harness-config/worktrees",
            gitIgnored: [ignored, ".harness-config/worktrees"]);

        var report = Searched(exclusions, harness, temp.Path);

        Assert.Equal([".secrets"], report.MatchingNothing);
    }

    /// <summary>
    /// What the harness writes as it works - an action's own build and artifacts, each run's records, the dependency
    /// sources a mutation worker is given - is the run state of whichever machine made it: a name there neither counts
    /// nor is looked for below. Measured: in a
    /// fresh worktree, its own build not made yet, a run's sync said the build entry init writes protected
    /// nothing, having found an action's working space, and advised **/build, which would withhold every source
    /// directory of that name. An action's own file of such a name, which a sync carries, still counts.
    /// </summary>
    [Fact]
    public void WhatTheHarnessWritesAsItWorks_IsNotTheTreesName_NorSearched()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var actions = temp.Combine(".harness-config", "runner", "actions");

        for (var index = 0; index < 20; index++)
        {
            Directory.CreateDirectory(Path.Combine(actions, "group", "probe", "build", "run", $"o{index}"));
            Directory.CreateDirectory(temp.Combine(".harness-config", "runs", $"r{index}", "build"));
        }

        // A dependency's own sources, as a mutation worker keeps them: whatever they name is the dependency's.
        Directory.CreateDirectory(temp.Combine(".harness-config", "deps", "googletest", "build", "artifacts"));
        Directory.CreateDirectory(Path.Combine(actions, "census", "artifacts", ".secrets"));
        Directory.CreateDirectory(Path.Combine(actions, "probe", "build", "step", ".env"));
        temp.WriteFile(Path.Combine(".harness-config", "runner", "actions", "probe", "node_modules"), "kept\n");

        var exclusions = new SyncExclusions(
            new SyncConfig { NeverTransfer = ["build", "artifacts", ".secrets", ".env", "node_modules"] },
            worktreesRoot: ".worktrees");

        var report = Searched(exclusions, harness, temp.Path);

        Assert.Equal(["node_modules"], report.MatchingNothing);
    }


    /// <summary>
    /// A name counts only where nothing the configuration writes covers it: an entry for any depth, as the
    /// warning advises writing, and the worktrees root. Counted, the author who wrote **/.env as advised
    /// would be told to write it on every sync.
    /// </summary>
    [Fact]
    public void ANameTheConfigurationAlreadyCovers_DoesNotCount()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();

        temp.WriteFile(Path.Combine("services", "api", ".env"), "KEY=value\n");
        Directory.CreateDirectory(temp.Combine(".harness-config", "worktrees", "feature"));

        var exclusions = new SyncExclusions(
            new SyncConfig { NeverTransfer = [".env", "**/.env", "worktrees"] },
            worktreesRoot: ".harness-config/worktrees");

        var report = Searched(exclusions, harness, temp.Path);

        Assert.Empty(report.MatchingNothing);
    }

    /// <summary>
    /// An entry covers its own path and nothing that shares its name deeper: build/ at the root is not
    /// searched, while tools/build, which a sync carries, is - and a .secrets there counts.
    /// </summary>
    [Fact]
    public void ADirectoryASyncCarries_IsSearched_ThoughAnEntryNamesItsNameAtTheRoot()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();

        Directory.CreateDirectory(temp.Combine("build"));
        Directory.CreateDirectory(temp.Combine("tools", "build", ".secrets"));

        var exclusions = new SyncExclusions(new SyncConfig { NeverTransfer = ["build", ".secrets"] }, worktreesRoot: ".worktrees");

        var report = Searched(exclusions, harness, temp.Path);

        Assert.Equal([".secrets"], report.MatchingNothing);
    }

    /// <summary>
    /// A directory git ignores outside the harness's own is not gone into - what it holds is generated or
    /// fetched, and it is where a tree's size is - though its own name, seen from the directory holding
    /// it, still counts.
    /// </summary>
    [Fact]
    public void WhatGitIgnores_IsNotGoneInto_ThoughItsOwnNameCounts()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();

        for (var index = 0; index < 20; index++)
        {
            Directory.CreateDirectory(temp.Combine("web", "node_modules", $"p{index}"));
        }

        temp.WriteFile(Path.Combine("web", "node_modules", "p0", ".env"), "KEY=value\n");

        var exclusions = new SyncExclusions(
            new SyncConfig { NeverTransfer = ["node_modules", ".env"] },
            worktreesRoot: ".worktrees",
            gitIgnored: ["web/node_modules"]);

        var report = Searched(exclusions, harness, temp.Path);

        Assert.Equal(["node_modules"], report.MatchingNothing);
    }

    /// <summary>
    /// An entry already written for any depth is doing what it says, and a name that exists nowhere
    /// at all is not evidence of anything — neither is worth a line somebody has to read past.
    /// </summary>
    [Fact]
    public void AnEntryThatSaysAnyDepth_AndOneThatMatchesNothingAnywhere_AreBothLeftAlone()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();

        Directory.CreateDirectory(temp.Combine("scripts", "a", "__pycache__"));

        var exclusions = new SyncExclusions(
            new SyncConfig { NeverTransfer = ["**/__pycache__", "nothing-like-this"] },
            worktreesRoot: ".worktrees");

        Assert.Empty(Searched(exclusions, harness, temp.Path).MatchingNothing);
    }

    /// <summary>
    /// An entry whose name is a link at the root is there, wherever the link leads - to nothing, or past a place this user may
    /// not look in - so it is never said to match nothing though another of its name is deeper, and the place never ends the
    /// sync that asks. Red where the name is asked by where the link leads.
    /// </summary>
    /// <param name="untold">Whether the link leads past a place; else to nothing.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnEntryThatIsALinkAtTheRoot_IsThere_WhereverItLeads(bool untold)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var link = temp.Combine("build");
        var target = Directory.CreateDirectory(temp.Combine("gone")).FullName;

        TestLinks.DirectoryLink(link, target);
        Directory.Delete(target);
        Directory.CreateDirectory(temp.Combine("a", "build"));

        var exclusions = new SyncExclusions(new SyncConfig { NeverTransfer = ["build", "absent"] }, worktreesRoot: ".worktrees");
        Directory.CreateDirectory(temp.Combine("a", "absent"));
        IFileSystem files = untold ? new LinkToUntold(harness.FileSystem, link, temp.Combine("locked")) : harness.FileSystem;

        Assert.Equal(["absent"], Searched(exclusions, files, harness, temp.Path).MatchingNothing);
    }

    /// <summary>
    /// What the search for rooted entries matching nothing finds in the tree at <paramref name="root"/>, made as the tree's
    /// manifest is read, as a sync reads it.
    /// </summary>
    private static RootedEntryReport Searched(SyncExclusions exclusions, HarnessFactory harness, string root)
        => Searched(exclusions, harness.FileSystem, harness, root);

    private static RootedEntryReport Searched(SyncExclusions exclusions, IFileSystem files, HarnessFactory harness, string root)
    {
        var search = exclusions.SearchRootedEntries(files, root);

        new ManifestBuilder(files, harness.Platform)
            .BuildAsync(root, exclusions.IsWithheldFromTransfer, search, TestContext.Current.CancellationToken)
            .GetAwaiter()
            .GetResult();

        return search.Report();
    }
}
