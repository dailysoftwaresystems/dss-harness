using DssHarness.Core.Build;

namespace DssHarness.Tests;

/// <summary>Which CMake builds are in a build directory, and what runs each of them.</summary>
public sealed class CMakeBuildsTests
{
    /// <summary>
    /// The leg's own comes first, whatever is there of it, and then each other with a cache, or where CMake has generated
    /// rules: one whose cache was removed is still there. Those in what CMake keeps of its own are its checks', by whatever
    /// name it keeps that, and those FetchContent fetches by hold nothing of what they fetch; one that only has such a name
    /// is there.
    /// </summary>
    [Fact]
    public void EachBuild_IsToldByItsCache_OrByItsRules()
    {
        using var temp = new TempDirectory();

        string[] files =
        [
            temp.WriteFile("b/CMakeCache.txt"),
            temp.WriteFile("a/CMakeFiles/TargetDirectories.txt"),
            temp.WriteFile("a/b/CMakeCache.txt"),
            temp.WriteFile("a/b/CMakeFiles/TargetDirectories.txt"),
            temp.WriteFile("c/none/TargetDirectories.txt"),
            temp.WriteFile("CMakeFiles/CMakeScratch/try/CMakeCache.txt"),
            temp.WriteFile("CMakeFiles/4.3.2/CompilerIdC/CMakeFiles/TargetDirectories.txt"),
            temp.WriteFile("sub/.o/try/CMakeCache.txt"),
            temp.WriteFile("_deps/zlib-subbuild/CMakeCache.txt"),
            temp.WriteFile("_deps/zlib-build/CMakeCache.txt"),
            temp.WriteFile("mine-subbuild/CMakeCache.txt"),
        ];

        Assert.Equal([temp.Path, temp.Combine("_deps", "zlib-build"), temp.Combine("a"), temp.Combine("a", "b"), temp.Combine("b"), temp.Combine("mine-subbuild")], All());

        temp.WriteFile("CMakeCache.txt", "FETCHCONTENT_BASE_DIR:PATH=.\n");
        Assert.Equal([temp.Path, temp.Combine("_deps", "zlib-build"), temp.Combine("_deps", "zlib-subbuild"), temp.Combine("a"), temp.Combine("a", "b"), temp.Combine("b")], All());

        IEnumerable<string> All() => Builds(temp, files).All.Select(build => build.Directory);
    }

    /// <summary>
    /// What a build was generated with, and what builds it, is as its cache says. Without one, it is as its rules say by
    /// what they are in, and nothing is known where none are there. Where both are there, nothing says which holds, and
    /// that is refused.
    /// </summary>
    [Fact]
    public void WhatABuildWasGeneratedWith_IsAsItsCacheSays_OrItsRules()
    {
        using var temp = new TempDirectory();

        (string?, string?) Own() => Builds(temp).All[0] is var own ? (own.Generator, own.MakeProgram) : default;

        Assert.Equal((null, null), Own());

        temp.WriteFile("build.ninja");
        Assert.Equal(("Ninja", null), Own());

        temp.WriteFile("CMakeFiles/Makefile.cmake");
        Assert.Contains("has rules for ninja and for make, and no cache that says which builds it", Assert.Throws<IOException>(() => Own()).Message, StringComparison.Ordinal);

        File.Delete(temp.Combine("build.ninja"));
        Assert.Equal(("Unix Makefiles", null), Own());

        temp.WriteFile("build.ninja");
        temp.WriteFile("CMakeCache.txt", "CMAKE_GENERATOR:INTERNAL=NMake Makefiles\nCMAKE_MAKE_PROGRAM:FILEPATH=/tools/nmake\n");
        Assert.Equal(("NMake Makefiles", "/tools/nmake"), Own());
    }

    /// <summary>
    /// What a build makes, and each step it has, are as its own tool's rules say: ninja's, where they are generated, but for
    /// what its configure makes; or make's, which says what it makes as what it cleans. Nothing is told of another tool's.
    /// </summary>
    [Fact]
    public void WhatABuildMakes_IsAsItsOwnToolsRulesSay()
    {
        using var temp = new TempDirectory();

        temp.WriteFile("build.ninja", "rule make\n  command = make\nrule RERUN_CMAKE\n  command = cmake\nbuild ninjas: make in\nbuild build.ninja: RERUN_CMAKE a.cmake\n");
        temp.WriteFile("CMakeFiles/TargetDirectories.txt", temp.Combine("CMakeFiles", "app.dir").Replace('\\', '/') + "\n");
        temp.WriteFile("CMakeFiles/app.dir/cmake_clean.cmake", "file(REMOVE_RECURSE\n  \"cleaned\"\n)\n");
        temp.WriteFile("CMakeFiles/app.dir/build.make", "makes: in\n");

        Assert.Equal([temp.Combine("ninjas")], Made("Ninja Multi-Config"));
        Assert.Equal(["ninjas", "build.ninja"], Steps("Ninja"));
        Assert.Equal([temp.Combine("cleaned")], Made("Unix Makefiles"));
        Assert.Equal(["makes"], Steps("MinGW Makefiles"));
        Assert.Empty(Made("Xcode").Concat(Steps("Xcode")));

        File.Delete(temp.Combine("build.ninja"));
        Assert.Empty(Made("Ninja"));

        CMakeBuilds Of(string generator)
        {
            temp.WriteFile("CMakeCache.txt", $"CMAKE_GENERATOR:INTERNAL={generator}\n");

            return Builds(temp);
        }

        IEnumerable<string> Made(string generator) => Of(generator) is var builds ? builds.MadeBy(builds.All[0]) : [];

        IEnumerable<string> Steps(string generator)
            => Of(generator) is var builds ? builds.StepsOf(builds.All[0]).SelectMany(step => step.Makes).Select(path => Path.GetRelativePath(temp.Path, path)) : [];
    }

    /// <summary>
    /// A project is added in the build that what says its directories is in, the innermost: but for the one it is built in,
    /// where its own files are below that, as where that is its prefix, and the one its sources are in: the leg's own, where
    /// none is left. What says it is built, and each on the way, is what has the leg's own build run it; with its cache,
    /// what says that it is configured has it configured as from nothing. Where something else runs one on the way, that
    /// is not all, and where nothing is known to run one, or only one that another runs, it is none of ExternalProject's.
    /// </summary>
    [Fact]
    public void EachBuild_IsRunByTheOneItsProjectIsAddedIn()
    {
        using var temp = new TempDirectory();
        var files = new List<string>
        {
            temp.WriteFile("outer/CMakeCache.txt"),
            temp.WriteFile("outer/inner/CMakeCache.txt"),
            temp.WriteFile("other/CMakeCache.txt"),
            temp.WriteFile("other/within/CMakeCache.txt"),
            temp.WriteFile("round/CMakeCache.txt"),
            temp.WriteFile("round/a/build/made"),
        };

        Project("outer", prefix: "outer", source: "outer-source", binary: "outer");
        Project("inner", prefix: "outer/inner", source: "outer/inner-source", binary: "outer/inner");
        Project("within", prefix: "other/within-prefix", source: "within-source", binary: "other/within");
        Project("beside", prefix: "other/beside-prefix", source: "beside-source", binary: "beside");
        Project("round", prefix: "round/a/prefix", source: "round", binary: "round/a/build");
        Project("top", prefix: "top-prefix", source: ".", binary: "top");

        var builds = Builds(temp, files);

        Assert.Equal(
            [("beside", "other"), ("inner", "outer"), ("outer", "."), ("round", "."), ("top", "."), ("within", "other")],
            builds.Projects.OrderBy(project => project.Name, StringComparer.Ordinal).Select(project => (project.Name, Path.GetRelativePath(temp.Path, builds.AddedIn(project)))));

        Assert.Equal((string.Empty, true), To("."));
        Assert.Equal(("outer", true), To("outer"));
        Assert.Equal(("inner outer", true), To("outer/inner"));
        Assert.Equal((string.Empty, false), To("other"));
        Assert.Equal(("within", false), To("other/within"));
        Assert.Equal((string.Empty, false), To("round"));
        Assert.Equal(["beside-build", "outer-build"], new[] { "beside", "outer" }.SelectMany(name => builds.StampsOf(builds.Projects.Single(project => project.Name == name))).Select(Path.GetFileName));
        Assert.Equal(["inner-build", "outer-build"], builds.StampsOf(builds.Projects.Single(project => project.Name == "inner")).Select(Path.GetFileName));

        Assert.Equal(
            [temp.Combine("outer", "inner", "CMakeCache.txt"), temp.Combine("outer", "inner", "src", "inner-stamp", "inner-configure")],
            builds.ConfiguredBy(Find("outer/inner")));
        Assert.Empty(builds.ConfiguredBy(Find("other")));

        CMakeBuild Find(string directory) => builds.All.Single(build => build.Directory == temp.Combine(directory.Split('/')));

        (string, bool) To(string directory)
            => builds.StampsTo(directory == "." ? temp.Path : temp.Combine(directory.Split('/'))) is var (stamps, all)
                ? (string.Join(' ', stamps.Select(stamp => Path.GetFileName(stamp).Replace("-build", string.Empty, StringComparison.Ordinal))), all)
                : default;

        void Project(string name, string prefix, string source, string binary)
        {
            string Whole(string path) => temp.Combine(path.Split('/')).Replace('\\', '/');

            files.Add(temp.WriteFile(
                $"{prefix}/tmp/{name}-mkdirs.cmake",
                $"file(MAKE_DIRECTORY {string.Join(' ', new[] { source, binary, prefix, prefix + "/tmp", $"{prefix}/src/{name}-stamp" }.Select(path => $"\"{Whole(path)}\""))})"));
            files.AddRange(new[] { "configure", "build" }.Select(step => temp.WriteFile($"{prefix}/src/{name}-stamp/{name}-{step}")));
        }
    }

    /// <summary>
    /// A project whose own steps are a cycle of builds that run each other, or that is fetched by what FetchContent fetches
    /// by, is never reached: what says the first are built is said to be not all, and the second is no project.
    /// </summary>
    [Fact]
    public void WhatTheLegsOwnBuildDoesNotReach_IsNotAll_OrIsNone()
    {
        using var temp = new TempDirectory();
        var files = new List<string> { temp.WriteFile("a/CMakeCache.txt"), temp.WriteFile("b/CMakeCache.txt"), temp.WriteFile("_deps/z-subbuild/CMakeCache.txt") };

        foreach (var (name, addedIn, binary) in new[] { ("one", "a", "b"), ("two", "b", "a"), ("fetched", "_deps/z-subbuild", "z") })
        {
            files.AddRange(LeaveProject(temp, name, addedIn, binary));
        }

        var builds = Builds(temp, files);
        var (stamps, all) = builds.StampsTo(temp.Combine("a"));

        Assert.Equal(["one", "two"], builds.Projects.Select(project => project.Name).Order(StringComparer.Ordinal));
        Assert.Equal(("one-build two-build", false), (string.Join(' ', stamps.Select(Path.GetFileName).Order(StringComparer.Ordinal)), all));
    }

    /// <summary>
    /// What more than one project builds in one directory is run by each: what says that any is built goes, and each on the
    /// way to each, once, though builds run each other on it. That is all there is only where each way goes back to the
    /// leg's own. It is configured by each too.
    /// </summary>
    [Fact]
    public void ABuildThatMoreThanOneRuns_IsRunByEach()
    {
        using var temp = new TempDirectory();
        var files = new[] { "outer", "other", "shared", "both" }.Select(name => temp.WriteFile(name + "/CMakeCache.txt")).ToList();

        foreach (var (name, addedIn, binary) in new[]
        {
            ("outer", ".", "outer"),
            ("round", "shared", "outer"),
            ("first", ".", "shared"),
            ("second", "outer", "shared"),
            ("third", ".", "both"),
            ("fourth", "other", "both"),
        })
        {
            files.AddRange(LeaveProject(temp, name, addedIn, binary));
        }

        var builds = Builds(temp, files);

        (string, bool) To(string directory)
            => builds.StampsTo(temp.Combine(directory)) is var (stamps, all) ? (string.Join(' ', stamps.Select(Path.GetFileName).Order(StringComparer.Ordinal)), all) : default;

        Assert.Equal(("first-build outer-build round-build second-build", true), To("shared"));
        Assert.Equal(("first-build outer-build round-build second-build", true), To("outer"));
        Assert.Equal(("fourth-build third-build", false), To("both"));
        Assert.Equal(["first-build"], builds.StampsOf(builds.Projects.Single(project => project.Name == "first")).Select(Path.GetFileName));
        Assert.Equal(
            ["CMakeCache.txt", "first-configure", "second-configure"],
            builds.ConfiguredBy(builds.All.Single(build => build.Directory == temp.Combine("shared"))).Select(Path.GetFileName));
    }

    /// <summary>
    /// Where names that differ by case alone are one, so are directories: one build is there by each of its names, and the
    /// project that is built there, or added there, by another is. So is the leg's own build, which a way to a build ends at.
    /// </summary>
    [Fact]
    public void ADirectoryByAnotherCase_IsTheSame_WhereCaseTellsNothing()
    {
        using var temp = new TempDirectory();
        var files = new List<string>
        {
            temp.Combine("Outer", "CMakeCache.txt"),
            temp.Combine("OUTER", "CMakeFiles", "TargetDirectories.txt"),
        };

        files.AddRange(LeaveProject(temp, "outer", ".", "oUTER"));
        files.AddRange(LeaveProject(temp, "inner", "outer", "inner"));

        var builds = Builds(temp, files, StringComparer.OrdinalIgnoreCase);

        Assert.Equal([temp.Path, temp.Combine("Outer")], builds.All.Select(build => build.Directory));
        Assert.Equal(["inner", "outer"], builds.Projects.Select(project => project.Name).Order(StringComparer.Ordinal));
        Assert.Equal((1, true), builds.StampsTo(temp.Combine("OUTER")) is var (stamps, all) ? (stamps.Count, all) : default);
        Assert.Equal(["inner-build", "outer-build"], builds.StampsOf(builds.Projects.Single(project => project.Name == "inner")).Select(Path.GetFileName));
        Assert.Equal(["CMakeCache.txt", "outer-configure"], builds.ConfiguredBy(builds.All[1]).Select(Path.GetFileName));
        Assert.Equal([temp.Path, temp.Combine("OUTER"), temp.Combine("Outer")], Builds(temp, files).All.Select(build => build.Directory));
        Assert.Equal(
            (1, true),
            Builds(temp, files, StringComparer.OrdinalIgnoreCase, temp.Path.ToUpperInvariant()).StampsTo(temp.Combine("Outer")) is var (upper, reached) ? (upper.Count, reached) : default);
    }

    /// <summary>
    /// Where a CMake leaves no file that names a project's directories, what makes them in the rules of the build it is
    /// added in does, be they ninja's or make's: there alone, whatever another build's say, the leg's own among them where
    /// the project is added in a build below it.
    /// </summary>
    [Theory]
    [InlineData("Ninja", ".")]
    [InlineData("Unix Makefiles", ".")]
    [InlineData("Xcode", ".")]
    [InlineData("Ninja", "inner")]
    [InlineData("Unix Makefiles", "inner")]
    public void AnOlderCMakesProject_IsToldByTheRulesItIsIn(string generator, string addedIn)
    {
        using var temp = new TempDirectory();
        var stamp = Path.GetFullPath(temp.WriteFile($"{addedIn}/sub/one-prefix/src/one-stamp/one-mkdir"));
        string[] directories = [.. new[] { "s", "b", "i", "t", "n" }.Select(name => temp.Combine(name))];
        var command = string.Join(" && ", directories.Select(directory => $"cmake -E make_directory \"{directory.Replace('\\', '/')}\""));
        var caches = new List<string>();

        // The leg's own build first: where the project is added in that one, the rules written next take the place of these.
        foreach (var (at, says) in new[] { (".", "cmake -E make_directory /none"), (addedIn, command), ($"{addedIn}/sub/one-prefix/src/b", "cmake -E make_directory /none") })
        {
            var made = Path.GetRelativePath(Path.GetFullPath(at, temp.Path), stamp).Replace('\\', '/');

            caches.Add(Path.GetFullPath(temp.WriteFile($"{at}/CMakeCache.txt", $"CMAKE_GENERATOR:INTERNAL={generator}\n")));
            temp.WriteFile($"{at}/build.ninja", $"rule run\n  command = $says\nbuild {made}: run\n  says = {says.Replace(":", "$:", StringComparison.Ordinal)}\n");
            temp.WriteFile($"{at}/CMakeFiles/TargetDirectories.txt", Path.GetFullPath($"{at}/sub/CMakeFiles/one.dir", temp.Path).Replace('\\', '/') + "\n");
            temp.WriteFile($"{at}/sub/CMakeFiles/one.dir/build.make", $"{made}:\n\t{says}\n");
        }

        var found = Builds(temp, [.. caches.Distinct(StringComparer.Ordinal), stamp]).Projects;

        Assert.Equal(generator == "Xcode" ? [] : directories, found.SelectMany(project => project.Directories));
    }

    /// <summary>
    /// What is CMake's own is told by the name of a directory it is below in the build, or is, whole: not by one that the
    /// build is below.
    /// </summary>
    [Theory]
    [InlineData("CMakeFiles/app.dir/a.o", true)]
    [InlineData("sub/CMakeFiles", true)]
    [InlineData(".cmake/api/v1/reply/index.json", true)]
    [InlineData("sub/.o/0a1b2c/a.o", true)]
    [InlineData("sub/a.o", false)]
    [InlineData("myCMakeFiles/a.h", false)]
    [InlineData("gen/.cmakes/a.h", false)]
    public void WhatIsCMakesOwn_IsToldByADirectorysName(string file, bool own)
    {
        using var temp = new TempDirectory();

        foreach (var build in new[] { temp.Path, temp.Combine("CMakeFiles", "build") })
        {
            Assert.Equal(own, CMakeBuilds.IsCMakesOwn(build, Path.Combine([build, .. file.Split('/')])));
        }
    }

    /// <summary>
    /// What is CMake's own is told by how its path is spelt alone: a short name of what CMake keeps of its own is not asked
    /// what it stands for, as Windows would ask whichever machine a link on the way leads to.
    /// </summary>
    [Fact]
    public void WhatIsCMakesOwn_IsToldByItsSpelling_NotByWhereAShortNameLeads()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows gives what is there a short name.");

        using var temp = new TempDirectory();
        var shortName = Path.GetFileName(TestLinks.ShortOf(Directory.CreateDirectory(temp.Combine(CMakeBuilds.OwnDirectoryName)).FullName) ?? string.Empty);

        Assert.SkipUnless(shortName.Contains('~', StringComparison.Ordinal), "This volume makes no short names.");
        Assert.Equal(
            (true, false),
            (CMakeBuilds.IsCMakesOwn(temp.Path, temp.Combine(CMakeBuilds.OwnDirectoryName, "a.o")), CMakeBuilds.IsCMakesOwn(temp.Path, temp.Combine(shortName, "a.o"))));
    }

    /// <summary>
    /// Leaves what ExternalProject does of a project that is added in one directory of the build, where its stamps are, and
    /// built in another: which files it has.
    /// </summary>
    private static string[] LeaveProject(TempDirectory temp, string name, string addedIn, string binary)
    {
        string[] directories = [.. new[] { "s", binary, "i", "t", $"{addedIn}/stamps" }.Select(path => Path.GetFullPath(path, temp.Path).Replace('\\', '/'))];

        return
        [
            temp.WriteFile($"{addedIn}/{name}-mkdirs.cmake", $"file(MAKE_DIRECTORY {string.Join(' ', directories.Select(path => $"\"{path}\""))})"),
            temp.WriteFile($"{addedIn}/stamps/{name}-configure"),
            temp.WriteFile($"{addedIn}/stamps/{name}-build"),
        ];
    }

    private static CMakeBuilds Builds(TempDirectory temp, params IReadOnlyCollection<string> files) => Builds(temp, files, StringComparer.Ordinal);

    private static CMakeBuilds Builds(TempDirectory temp, IReadOnlyCollection<string> files, StringComparer paths, string? directory = null)
    {
        var harness = new HarnessFactory();

        return new(
            harness.FileSystem,
            new BuildDirectoryGuard(harness.FileSystem, harness.Platform, harness.FilePermissions),
            (directory ?? temp.Path) + Path.DirectorySeparatorChar,
            [.. files.Select(Path.GetFullPath)],
            paths,
            harness.Platform.Current);
    }
}
