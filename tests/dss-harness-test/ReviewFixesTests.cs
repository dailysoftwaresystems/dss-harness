using System.Text.Json;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.Hosts;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Sync;

namespace DssHarness.Tests;

/// <summary>
/// The defects a review of this branch found, each pinned by the behaviour that was wrong. Every one
/// of them was a guard reporting something it had not established, or a rule claiming ownership of
/// text it did not own — so each test here fails if the fix is reverted, rather than merely covering
/// the line.
/// </summary>
public sealed class ReviewFixesTests
{
    private const string Tree = "/tree";
    private const string Build = "/tree/build/x86_64-gcc-debug";

    private static LegPaths Paths => new(Tree, Build);

    /// <summary>
    /// A step's run line is a program's own text. Refusing every brace group in it turned away
    /// working action files for using the shell, which is the ordinary way to write one.
    /// </summary>
    [Theory]
    [InlineData("${HOME}/out")]
    [InlineData("${PWD}/opt")]
    [InlineData("awk '{print}'")]
    [InlineData("--prefix=${VERSION}")]
    public void ABraceGroupThisToolDoesNotOwn_SurvivesAnActionRunLine(string written)
    {
        Assert.Equal(written, LegPathNames.Expand(written, Paths, "step", PlaceholderPolicy.LeaveAsWritten));

        // And the load-time check over the whole file agrees with what expansion does, which is the
        // only way the two can be read as one rule.
        LegPathNames.RefuseUnknown(written, "step", PlaceholderPolicy.LeaveAsWritten);
    }

    /// <summary>
    /// The typo that is still worth refusing, under either policy: no other vocabulary spells a name
    /// that differs from one of these only in case, and left alone it reaches the runner as literal
    /// text.
    /// </summary>
    [Theory]
    [InlineData("{builddir}")]
    [InlineData("{BuildDir}")]
    [InlineData("{TREEDIR}")]
    public void AKnownNameSpelledDifferently_IsRefusedEvenWhereBracesAreLeftAlone(string written)
    {
        var refusal = Assert.Throws<HarnessException>(
            () => LegPathNames.Expand(written, Paths, "step", PlaceholderPolicy.LeaveAsWritten));

        Assert.Equal(HarnessExit.ConfigInvalid, refusal.ExitCode);
        Assert.Contains("spelled differently", refusal.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A setting this tool owns keeps the refusal: there is no shell in <c>test.args</c>, so a name
    /// nothing fills in is a typo, and found at load it names the line instead of costing the build
    /// that would have preceded it.
    /// </summary>
    [Fact]
    public void AnUnknownNameInASettingThisToolOwns_IsStillRefused()
    {
        var refusal = Assert.Throws<HarnessException>(
            () => LegPathNames.RefuseUnknown("{buildDirectory}", "test.args"));

        Assert.Equal(HarnessExit.ConfigInvalid, refusal.ExitCode);
    }

    /// <summary>
    /// The core count is spliced into <c>coresArgs</c> and nowhere else, so the same name in
    /// <c>args</c> reaches the runner as text. The check and the expansion disagreed about it: one
    /// waved it through at load and the other killed the leg at run time.
    /// </summary>
    [Fact]
    public void TheCoreCountsName_IsLegalWhereItIsSpliced_AndRefusedWhereItIsNot()
    {
        LegPathNames.RefuseUnknown(
            CoreCounts.Placeholder,
            "test.coresArgs",
            PlaceholderPolicy.Refuse,
            [CoreCounts.PlaceholderName]);

        Assert.Throws<HarnessException>(
            () => LegPathNames.RefuseUnknown(CoreCounts.Placeholder, "test.args"));
    }

    /// <summary>
    /// Substituting the tree root for a build directory nobody has is the exact failure this
    /// vocabulary was written to end: ctest started at the tree root of an out-of-source project
    /// reports no tests and exits in under a fifth of a second.
    /// </summary>
    [Fact]
    public void TheBuildDirectorysName_WithNoLegToSupplyIt_IsRefusedRatherThanSubstituted()
    {
        var refusal = Assert.Throws<HarnessException>(() => LegPathNames.Expand(
            "--test-dir {buildDir}",
            new LegPaths(Tree, buildDirectory: null),
            "step",
            PlaceholderPolicy.LeaveAsWritten));

        Assert.Equal(HarnessExit.UsageError, refusal.ExitCode);
        Assert.Contains("reaches no leg", refusal.Message, StringComparison.Ordinal);
    }

    /// <summary>Each of the three names this vocabulary owns resolves to its own directory.</summary>
    [Fact]
    public void EveryNameThisVocabularyOwns_ResolvesToItsOwnDirectory()
    {
        Assert.Equal(Build, LegPathNames.Expand("{buildDir}", Paths, "test.args"));
        Assert.Equal(Tree, LegPathNames.Expand("{treeDir}", Paths, "test.args"));
        Assert.Equal(Paths.HarnessDirectory, LegPathNames.Expand("{harnessDir}", Paths, "test.args"));

        // Not the same directory as the tree, which is what a reader would never notice going wrong.
        Assert.NotEqual(Tree, Paths.HarnessDirectory);
    }

    /// <summary>
    /// A set that is empty because nothing matched and a set nobody could establish are opposite
    /// facts, and written as a list beside a reason they were one forgotten field apart. One member
    /// with three named states cannot be built into the fourth.
    /// </summary>
    [Fact]
    public void AnEmptySetOfInputs_IsTheSameThingAsNoneAtAll()
    {
        Assert.Same(LegInputs.None, LegInputs.Watch([]));
        Assert.False(LegInputs.None.Watching);
        Assert.Null(LegInputs.None.Unmeasurable);

        Assert.True(LegInputs.Watch(["src/a.cpp"]).Watching);

        var unmeasured = LegInputs.Unmeasured("git could not be asked");
        Assert.False(unmeasured.Watching);
        Assert.Equal("git could not be asked", unmeasured.Unmeasurable);
    }

    /// <summary>
    /// A far side that answers the prune of a removed directory without the member at all deserialises it as null, and the
    /// null is dereferenced while composing the line that names the directory: it reads as empty. (A kept directory
    /// answered so is one kept by nothing, refused: <see cref="ADirectoryAnsweredFor_IsEitherGoneOrKeptBySomething"/>.)
    /// </summary>
    [Fact]
    public void APruneAnswerWithNoHeldMember_ReadsAsAnEmptyList_NotNull()
    {
        var answer = JsonSerializer.Deserialize<EmptiedDirectory>(
            """{"path":"docs","removed":true}""",
            HostAgentProtocol.JsonOptions);

        Assert.NotNull(answer);
        Assert.NotNull(answer.Held);
        Assert.Empty(answer.Held);
        Assert.Empty(answer.Above);

        // And the sentence that reads it does not throw.
        Assert.Equal(string.Empty, string.Join(", ", answer.Held));
    }

    /// <summary>
    /// A chain answer naming more directories removed above its path than the path is below the copy's root - an answer no
    /// build of this tool gives - is refused as it is made, naming the path and the count, never cut to what the path has nor
    /// said with a path made of nothing; and a host's, whichever order its members come in, is refused as a shape this build
    /// cannot read before anything of it is said. Red where the count was checked only as the chain was said: the directory
    /// itself was said removed, then the saying broke off raw.
    /// </summary>
    [Fact]
    public void AChainAnswerNamingMoreParentsThanItsPathHas_IsRefusedAsItIsMade()
    {
        var refused = Assert.Throws<ArgumentException>(() => EmptiedDirectory.Gone("a/b", hollow: false, [false, false]));

        Assert.Equal("'a/b' was answered with 2 directories removed above it, more than it is below the copy's root.", refused.Message);
        Assert.Equal<(string Path, bool Hollow)>([("a/b", false), ("a", true)], EmptiedDirectory.Gone("a/b", hollow: false, [true]).Chain());

        foreach (var json in new[] { """{"directories":[{"path":"a","removed":true,"above":[false]}]}""", """{"directories":[{"above":[false],"removed":true,"path":"a"}]}""" })
        {
            var unread = Assert.Throws<HarnessException>(() => SyncServe.ReadAnswer<SyncPruneAnswer>(SyncServe.AnswerPrefix + json));

            Assert.Equal(
                (HarnessExit.HostUnavailable, "The far side answered in a shape this build cannot read: 'a' was answered with 1 directories removed above it, more than it is below the copy's root."),
                (unread.ExitCode, unread.Message));
        }
    }

    /// <summary>
    /// A host's chain answer naming no path, or one that is no way of names below the copy's root - an answer no build of
    /// this tool gives - is refused as it is read, as every answer this build cannot read is, before anything of it is said,
    /// by the one refusal of such a path (<see cref="PrunedDirectory.WayBelowTheRoot"/>): never a directory taken with no
    /// path, its chain breaking off raw as it was said (70), nor one whose path climbs out of the copy, walked by a removal.
    /// Red where a missing or climbing path was taken as the answer was read, or said in words of its own.
    /// </summary>
    /// <param name="path">The path answered, as the host's answer writes it.</param>
    /// <param name="expected">What the refusal says of it.</param>
    [Theory]
    [InlineData("null", "A path below a copy's root was answered as none.")]
    [InlineData("\"\"", "'' is no way of names below a copy's root.")]
    [InlineData("\"a/../b\"", "'a/../b' is no way of names below a copy's root.")]
    [InlineData("\"..\"", "'..' is no way of names below a copy's root.")]
    public void AChainAnswerNamingNoPath_IsRefusedAsItIsRead(string path, string expected)
    {
        var garbled = Assert.Throws<HarnessException>(() => SyncServe.ReadAnswer<SyncPruneAnswer>(SyncServe.AnswerPrefix + "{"));
        var unread = Assert.Throws<HarnessException>(
            () => SyncServe.ReadAnswer<SyncPruneAnswer>(SyncServe.AnswerPrefix + $$"""{"directories":[{"path":{{path}},"removed":true,"above":[]}]}"""));

        Assert.Equal(
            (garbled.ExitCode, $"The far side answered in a shape this build cannot read: {expected}"),
            (unread.ExitCode, unread.Message));
        Assert.Equal(
            expected,
            Assert.Throws<ArgumentException>(
                () => new EmptiedDirectory(path == "null" ? null! : path.Trim('"'), removed: true, hollow: false, held: null, above: null)).Message);
    }

    /// <summary>
    /// The two states that mean something are the only two that can be made: removed holding nothing, or kept holding
    /// something with no parent taken above it. Removed-with-names and kept-with-nothing are both readable as a sentence and
    /// neither is true of anything; a host's answer saying either, or a kept directory naming a parent removed above it, is
    /// refused as it is read, whichever member comes first, as every answer this build cannot read is - and none of them can
    /// be made here either. Red where such an answer was taken: the directory said removed and kept at once, or kept by a
    /// line naming nothing that kept it.
    /// </summary>
    [Fact]
    public void ADirectoryAnsweredFor_IsEitherGoneOrKeptBySomething()
    {
        var garbled = Assert.Throws<HarnessException>(() => SyncServe.ReadAnswer<SyncPruneAnswer>(SyncServe.AnswerPrefix + "{"));
        var unreadable = new (string Json, string Why)[]
        {
            ("""{"directories":[{"path":"a","removed":true,"held":["x"]}]}""", "'a' was answered removed, and holding 1 entries."),
            ("""{"directories":[{"held":["x"],"path":"a","removed":true}]}""", "'a' was answered removed, and holding 1 entries."),
            ("""{"directories":[{"path":"a","removed":false}]}""", "'a' was answered kept, and holding nothing."),
            ("""{"directories":[{"removed":false,"held":[],"path":"a"}]}""", "'a' was answered kept, and holding nothing."),
            ("""{"directories":[{"path":"a/b","removed":false,"held":["x"],"above":[true]}]}""", "'a/b' was answered kept, and with 1 directories removed above it."),
            ("""{"directories":[{"above":[true],"held":["x"],"path":"a/b"}]}""", "'a/b' was answered kept, and with 1 directories removed above it."),
        };

        foreach (var (json, why) in unreadable)
        {
            var unread = Assert.Throws<HarnessException>(() => SyncServe.ReadAnswer<SyncPruneAnswer>(SyncServe.AnswerPrefix + json));

            Assert.Equal((garbled.ExitCode, $"The far side answered in a shape this build cannot read: {why}"), (unread.ExitCode, unread.Message));
        }

        Assert.Equal("'docs' was answered kept, and holding nothing.", Assert.Throws<ArgumentException>(() => EmptiedDirectory.Kept("docs", [], hollow: false)).Message);

        var gone = EmptiedDirectory.Gone("docs/old", hollow: false);
        Assert.Equal((true, false), (gone.Removed, gone.Hollow));
        Assert.Empty(gone.Held);

        var kept = EmptiedDirectory.Kept("docs", ["cache.pyc"], hollow: true);
        Assert.Equal((false, true), (kept.Removed, kept.Hollow));
        Assert.Equal(["cache.pyc"], kept.Held);
    }

    /// <summary>
    /// The prune walks up from the directory it emptied, and a parent that still holds something is
    /// where the tree keeps its other files. Reported as a copy that diverges, it put a warning with
    /// every clause false on almost every sync that deletes a nested directory.
    /// </summary>
    [Fact]
    public async Task ANonEmptyParentOfAnEmptiedDirectory_IsNotReportedAsADivergence()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;

        // What the tree keeps, beside a directory the deletion has just emptied.
        Directory.CreateDirectory(temp.Combine("src", "retired"));
        await File.WriteAllTextAsync(temp.Combine("src", "keep.txt"), "kept", token);

        var answered = await Transport(harness)
            .RemoveEmptyDirectoriesAsync(temp.Path, [new PrunedDirectory("src/retired", Hollow: false)], answered: null, token);

        var gone = Assert.Single(answered);
        Assert.Equal("src/retired", gone.Path);
        Assert.True(gone.Removed);

        // 'src' is not answered for at all: it holds keep.txt, which this sync manages, and it was
        // never emptied by anything.
        Assert.DoesNotContain(answered, entry => entry.Path == "src");
        Assert.True(Directory.Exists(temp.Combine("src")));
    }

    /// <summary>
    /// The directory the plan emptied, kept alive by content the configuration protects, is still
    /// answered for — that is the case the check exists for, and narrowing the report must not have
    /// cost it.
    /// </summary>
    [Fact]
    public async Task ADirectoryTheDeletionEmptied_ThatSomethingElseKeeps_IsStillNamed()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;

        Directory.CreateDirectory(temp.Combine("pkg"));
        await File.WriteAllTextAsync(temp.Combine("pkg", "cache.pyc"), "bytecode", token);

        var answered = await Transport(harness)
            .RemoveEmptyDirectoriesAsync(temp.Path, [new PrunedDirectory("pkg", Hollow: false)], answered: null, token);

        var kept = Assert.Single(answered);
        Assert.Equal("pkg", kept.Path);
        Assert.False(kept.Removed);
        Assert.Contains("cache.pyc", kept.Held);
    }

    /// <summary>
    /// A directory found holding something whose listing then names nothing - emptied between the look and the listing - is
    /// the empty directory it now is: its removal is tried and it goes, said as the plan says it, never answered kept by
    /// nothing, a state no build gives. Red where it was answered kept by the listing it got: refused as it was made, the
    /// walk ended raw.
    /// </summary>
    [Fact]
    public async Task ADirectoryWhoseListingNamesNothing_IsRemovedAsTheEmptyOneItIs()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;

        Directory.CreateDirectory(temp.Combine("pkg"));

        var answered = await SyncKit.Transport(harness, new NamelessEntry(harness.FileSystem, temp.Combine("pkg")))
            .RemoveEmptyDirectoriesAsync(temp.Path, [new PrunedDirectory("pkg", Hollow: false)], answered: null, token);

        var gone = Assert.Single(answered);
        Assert.Equal(("pkg", true, false), (gone.Path, gone.Removed, gone.Hollow));
        Assert.Empty(gone.Held);
        Assert.Empty(gone.Above);
        Assert.False(Directory.Exists(temp.Combine("pkg")));
    }

    /// <summary>
    /// A file system whose listing of <paramref name="directory"/> names one more entry, with no name of its own: the one
    /// test of a directory holding nothing finds it holding something, and what it holds by name is nothing - as a listing
    /// made after whatever it held went gives it.
    /// </summary>
    /// <param name="inner">The file system the rest passes to.</param>
    /// <param name="directory">The directory whose listing names the entry.</param>
    private sealed class NamelessEntry(DssHarness.Core.FileSystem.IFileSystem inner, string directory) : PassThroughFileSystem(inner)
    {
        public override IEnumerable<string> EnumerateFiles(string path, bool recursive)
            => DssHarness.Core.FileSystem.PathContainment.AreSame(path, directory, StringComparison.Ordinal)
                ? [.. base.EnumerateFiles(path, recursive), directory + Path.DirectorySeparatorChar]
                : base.EnumerateFiles(path, recursive);
    }

    /// <summary>
    /// <c>lineEndings.exclude</c> is read by the matcher <c>sync.exclude</c> is read by, so an entry
    /// written the same way covers the same thing. Compared as literal text, as it was, it covered
    /// nothing and said nothing.
    /// </summary>
    [Fact]
    public void AnyDepthInLineEndingsExclude_CoversWhatItDoesInSyncExclude()
    {
        Assert.True(PathPatterns.Matches(["**/node_modules"], "web/app/node_modules/x.js"));

        // Whole segments, here as everywhere: a directory with a similar name is a different one.
        Assert.False(PathPatterns.Matches(["**/node_modules"], "web/my_node_modules/x.js"));
    }

    /// <summary>
    /// And the setting is checked by the rule its sibling is checked by, so a pattern that would be
    /// compared as text is named at load instead of sitting in the file reading as protection.
    /// </summary>
    [Fact]
    public void APatternLineEndingsCannotHonour_IsNamedWhenTheConfigurationIsRead()
    {
        var problems = HarnessConfigValidator.Validate(new HarnessConfig
        {
            LineEndings = new LineEndingSettings { Exclude = ["src/**/cache"] },
        });

        Assert.Contains(
            problems,
            problem => problem.Contains("lineEndings.exclude", StringComparison.Ordinal)
                && problem.Contains("src/**/cache", StringComparison.Ordinal));
    }

    private static LocalSyncTransport Transport(HarnessFactory harness) => SyncKit.Transport(harness);
}
