using DssHarness.Core.Build;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Platform;
using DssHarness.Core.Results;
using DssHarness.Core.Processes;

namespace DssHarness.Tests;

/// <summary>Which tree a build directory belongs to, as the guard in front of every build reads it.</summary>
public sealed class BuildDirectoryGuardTests
{
    /// <summary>
    /// A build directory configured from the tree spelt through a link is that tree's own: CMake compares the
    /// two with the link followed, and git names the tree with it followed. Refused, it was deleted for nothing
    /// - and on a host answering another machine, which writes both spellings of its home as <c>~</c>, the
    /// refusal named one path twice. A directory configured from a tree that really is another is still refused.
    /// </summary>
    [Fact]
    public void ADirectoryConfiguredFromTheTreeThroughALink_IsItsOwn_AndOneFromAnotherTreeIsStillRefused()
    {
        using var temp = new TempDirectory();
        var tree = Directory.CreateDirectory(temp.Combine("real", "app")).FullName;
        var build = Directory.CreateDirectory(Path.Combine(tree, "build", "x")).FullName;
        var linked = temp.Combine("linked");
        var guard = new BuildDirectoryGuard(new LinkedTo(linked, temp.Combine("real")), new HostPlatform(), FilePermissionsFactory.Create());
        var cache = Path.Combine(build, BuildDirectoryGuard.CMakeCacheFileName);

        File.WriteAllText(cache, $"CMAKE_HOME_DIRECTORY:INTERNAL={Path.Combine(linked, "app").Replace('\\', '/')}\n");
        guard.Check(build, tree, null, null, null, new PathSearch(null, ProgramDirectories.None));

        File.WriteAllText(cache, $"CMAKE_HOME_DIRECTORY:INTERNAL={temp.Combine("other", "app").Replace('\\', '/')}\n");
        var refusal = Assert.Throws<HarnessException>(() => guard.Check(build, tree, null, null, null, new PathSearch(null, ProgramDirectories.None)));

        Assert.Equal(HarnessExit.Refused, refusal.ExitCode);
        Assert.Contains("was configured from", refusal.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A tree a build directory recorded, where a link on the way to it leads past a place the walk could not see past, is
    /// never compared as written - which would take the tree for another's, or another's for this one, by what cannot be
    /// told: the guard raises it, naming the place, for the build that asked to refuse the run.
    /// </summary>
    [Fact]
    public void ARecordedTreeUntoldPastAPlace_IsRaised_NeverComparedAsWritten()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var tree = Directory.CreateDirectory(temp.Combine("real", "app")).FullName;
        var build = Directory.CreateDirectory(Path.Combine(tree, "build", "x")).FullName;
        var linked = temp.Combine("linked");
        var untold = new UntoldPast(harness.FileSystem, linked);
        var guard = new BuildDirectoryGuard(untold, harness.Platform, harness.FilePermissions);

        TestLinks.DirectoryLink(linked, temp.Combine("real"));
        File.WriteAllText(Path.Combine(build, BuildDirectoryGuard.CMakeCacheFileName), $"CMAKE_HOME_DIRECTORY:INTERNAL={Path.Combine(linked, "app").Replace('\\', '/')}\n");

        var raised = Assert.Throws<UntoldPathException>(() => guard.Check(build, tree, null, null, null, new PathSearch(null, ProgramDirectories.None)));

        Assert.Same(Assert.Single(untold.Raised), raised);
        Assert.Equal(untold.Place, raised.Place);
    }

    /// <summary>
    /// CMake records the tree it configured whole, so what is recorded otherwise is no tree's record: not this process's
    /// directory by a path from it, nor what can be no path.
    /// </summary>
    [Theory]
    [InlineData(".")]
    [InlineData("a\0b")]
    public void ARecordThatIsNoWholePath_IsOfNoTree(string recorded)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var guard = new BuildDirectoryGuard(harness.FileSystem, harness.Platform, harness.FilePermissions);

        temp.WriteFile(BuildDirectoryGuard.CMakeCacheFileName, $"CMAKE_HOME_DIRECTORY:INTERNAL={recorded}\n");

        Assert.Equal(
            HarnessExit.Refused,
            Assert.Throws<HarnessException>(() => guard.Check(temp.Path, Environment.CurrentDirectory, null, null, null, new PathSearch(null, ProgramDirectories.None))).ExitCode);
    }

    /// <summary>
    /// While isolated, a build directory configured from another machine's tree is another tree's, and nothing is asked of
    /// where that is: isolated work can have written it.
    /// </summary>
    [Fact]
    public void ARecordOnAnotherMachine_IsOfAnotherTree_AndIsNotFollowed_WhileIsolated()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows spells another machine in a path.");

        using var temp = new TempDirectory();
        var files = new Following();
        var guard = new BuildDirectoryGuard(files, new HostPlatform(), FilePermissionsFactory.Create());

        temp.WriteFile(BuildDirectoryGuard.CMakeCacheFileName, "CMAKE_HOME_DIRECTORY:INTERNAL=//machine.invalid/share/app\n");

        using var held = TestIsolation.Hiding(temp.Combine("secrets"));

        Assert.Equal(
            HarnessExit.Refused,
            Assert.Throws<HarnessException>(() => guard.Check(temp.Path, temp.Path, null, null, null, new PathSearch(null, ProgramDirectories.None))).ExitCode);
        Assert.Empty(files.Followed);
    }

    /// <summary>
    /// Each dependency FetchContent declared is read from the cache by its <c>FETCHCONTENT_SOURCE_DIR_&lt;NAME&gt;</c> entry -
    /// with the directory it names, or nothing where the build fetched it - by that entry's type alone, never the one CMake
    /// marks it advanced with; where FetchContent puts what it fetches is read beside them, and a cache declaring none has
    /// none.
    /// </summary>
    [Fact]
    public void EachDependencyFetchContentDeclared_IsReadFromTheCache_ByItsPathEntryAlone()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var guard = new BuildDirectoryGuard(harness.FileSystem, harness.Platform, harness.FilePermissions);

        temp.WriteFile(
            Path.Combine("fetched", BuildDirectoryGuard.CMakeCacheFileName),
            string.Join(
                "\r\n",
                "CMAKE_HOME_DIRECTORY:INTERNAL=/src/app",
                "FETCHCONTENT_BASE_DIR:PATH=/src/app/build/_deps",
                "FETCHCONTENT_FULLY_DISCONNECTED:BOOL=OFF",
                "FETCHCONTENT_SOURCE_DIR_GOOGLETEST:PATH=",
                "FETCHCONTENT_SOURCE_DIR_GOOGLETEST-ADVANCED:INTERNAL=1",
                "FETCHCONTENT_SOURCE_DIR_JSON:PATH=/opt/json ",
                "FETCHCONTENT_UPDATES_DISCONNECTED_JSON:BOOL=OFF",
                string.Empty));
        temp.WriteFile(Path.Combine("plain", BuildDirectoryGuard.CMakeCacheFileName), "CMAKE_HOME_DIRECTORY:INTERNAL=/src/app\n");

        var fetched = guard.Read(temp.Combine("fetched"))!;
        var plain = guard.Read(temp.Combine("plain"))!;

        Assert.Equal(
            [("GOOGLETEST", string.Empty), ("JSON", "/opt/json")],
            fetched.FetchContentSources.OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => (pair.Key, pair.Value)));
        Assert.Equal("/src/app/build/_deps", fetched.FetchContentBaseDirectory);
        Assert.Equal("/src/app", fetched.HomeDirectory);
        Assert.Empty(plain.FetchContentSources);
        Assert.Null(plain.FetchContentBaseDirectory);
    }

    /// <summary>The real file system, except that it follows no link, and says which paths it was to follow them in.</summary>
    private sealed class Following() : PassThroughFileSystem(new PhysicalFileSystem(FilePermissionsFactory.Create()))
    {
        public List<string> Followed { get; } = [];

        public override string ResolveLinks(string path)
        {
            Followed.Add(path);

            return path;
        }
    }

    /// <summary>The real file system, except that <paramref name="link"/> leads to <paramref name="target"/>.</summary>
    private sealed class LinkedTo(string link, string target) : PassThroughFileSystem(new PhysicalFileSystem(FilePermissionsFactory.Create()))
    {
        public override string ResolveLinks(string path)
            => path.StartsWith(link, StringComparison.OrdinalIgnoreCase) ? target + path[link.Length..] : base.ResolveLinks(path);
    }
}
