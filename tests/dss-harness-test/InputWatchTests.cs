using DssHarness.Core.Agents.Isolation;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Platform;
using Microsoft.Win32.SafeHandles;

namespace DssHarness.Tests;

/// <summary>
/// What a watch makes of what it is told, whatever tells it: these tell it themselves, as a platform would, through a
/// kind that watches nothing. A watch that cannot start is never made, and holds nothing; one that is lost while the
/// work runs leaves the span unanswered for; and a directory that goes, arrives or changes its name takes every input
/// in or below it along.
/// </summary>
public sealed class InputWatchTests
{
    private static readonly string[] Inputs = ["README.md", "src/a/x.cpp", "src/a/deep/y.cpp", "src/b/z.cpp"];

    /// <summary>
    /// A watch names to the kind that watches for it, once, the directories its inputs are in, for their entries, and
    /// each directory above them, for the names of the directories in it alone; and stops that watching when it is
    /// disposed of - once too.
    /// </summary>
    [Fact]
    public void AWatch_HandsItsKindTheDirectoriesItsInputsAreIn_AndThoseAboveThem_AndStopsItWhenDisposed()
    {
        using var temp = Tree();
        var kind = new ScriptedWatchKind();

        using (var watch = new InputWatch(new HarnessFactory().FileSystem, temp.Path, Inputs, StringComparer.Ordinal, kind))
        {
            Assert.Equal(1, kind.Starts);
            Assert.Equal(
                [
                    WatchTarget.Entries(temp.Path),
                    WatchTarget.NamesOnly(temp.Combine("src"), temp.Path),
                    WatchTarget.Entries(temp.Combine("src", "a"), temp.Path),
                    WatchTarget.Entries(temp.Combine("src", "a", "deep"), temp.Path),
                    WatchTarget.Entries(temp.Combine("src", "b"), temp.Path),
                ],
                kind.Targets!.OrderBy(target => target.Directory, StringComparer.Ordinal));
            Assert.Equal(kind.Targets!.OrderBy(target => target.Directory, StringComparer.Ordinal), watch.Watched);
            Assert.Same(watch, kind.Sink);
            Assert.Equal(0, kind.Stops);
        }

        Assert.Equal(1, kind.Stops);
    }

    /// <summary>
    /// A directory that holds inputs, or lies above some, arriving, going or changing its name counts every input in or
    /// below it: each went or arrived with it, whether or not it is back when the work ends.
    /// </summary>
    [Theory]
    [InlineData("src/a", new[] { "src/a/deep/y.cpp", "src/a/x.cpp" })]
    [InlineData("src/a/deep", new[] { "src/a/deep/y.cpp" })]
    [InlineData("src", new[] { "src/a/deep/y.cpp", "src/a/x.cpp", "src/b/z.cpp" })]
    public void ADirectoryThatHoldsInputsOrLiesAboveSome_Named_CountsEveryInputInOrBelowIt(string directory, string[] counted)
    {
        using var temp = Tree();
        var kind = new ScriptedWatchKind();
        using var watch = new InputWatch(new HarnessFactory().FileSystem, temp.Path, Inputs, StringComparer.Ordinal, kind);

        kind.Sink!.Named(temp.Combine(directory.Split('/')));

        Assert.Equal(counted, watch.Changed);
        Assert.Null(watch.Failure);
    }

    /// <summary>The tree itself going takes every input with it.</summary>
    [Fact]
    public void TheTreeItself_Named_CountsEveryInput()
    {
        using var temp = Tree();
        var kind = new ScriptedWatchKind();
        using var watch = new InputWatch(new HarnessFactory().FileSystem, temp.Path, Inputs, StringComparer.Ordinal, kind);

        kind.Sink!.Named(temp.Path);

        Assert.Equal(Inputs.Order(StringComparer.Ordinal), watch.Changed);
    }

    /// <summary>
    /// A directory above no input counts nothing, however it is named: a build directory made beside the sources, an
    /// object directory made below a directory of inputs. It is heard as any path no input is.
    /// </summary>
    [Theory]
    [InlineData("build")]
    [InlineData("src/a/objects")]
    [InlineData("src/ab")]
    [InlineData("sr")]
    public void ADirectoryAboveNoInput_Named_CountsNothing(string directory)
    {
        using var temp = Tree();
        var kind = new ScriptedWatchKind();
        var elsewhere = new List<string>();
        using var watch = new InputWatch(new HarnessFactory().FileSystem, temp.Path, Inputs, StringComparer.Ordinal, kind, heardElsewhere: elsewhere.Add);

        kind.Sink!.Named(temp.Combine(directory.Split('/')));

        Assert.Empty(watch.Changed);
        Assert.Equal([directory], elsewhere);
    }

    /// <summary>
    /// A directory merely written to - as one is each time a file is made in it - took none of its inputs anywhere, and
    /// counts none: a build writing beside sources would otherwise count every source in the directory above it.
    /// </summary>
    [Theory]
    [InlineData("src/a")]
    [InlineData("src")]
    public void ADirectoryAboveInputs_MerelyWrittenTo_CountsNothing(string directory)
    {
        using var temp = Tree();
        var kind = new ScriptedWatchKind();
        using var watch = new InputWatch(new HarnessFactory().FileSystem, temp.Path, Inputs, StringComparer.Ordinal, kind);

        kind.Sink!.Written(temp.Combine(directory.Split('/')));

        Assert.Empty(watch.Changed);
    }

    /// <summary>An input written to, and one named, each count as that input, as word of any change to one always did.</summary>
    [Fact]
    public void AnInputWrittenTo_AndOneNamed_EachCountAsThatInput()
    {
        using var temp = Tree();
        var kind = new ScriptedWatchKind();
        using var watch = new InputWatch(new HarnessFactory().FileSystem, temp.Path, Inputs, StringComparer.Ordinal, kind);

        kind.Sink!.Written(temp.Combine("src", "b", "z.cpp"));
        kind.Sink!.Named(temp.Combine("README.md"));

        Assert.Equal(["README.md", "src/b/z.cpp"], watch.Changed);
    }

    /// <summary>
    /// A directory is found above its inputs as this platform compares paths: where two spellings are one directory, word
    /// of either counts the inputs below it, in the spelling the configuration declared them in.
    /// </summary>
    [Theory]
    [InlineData(true, new[] { "src/a/deep/y.cpp", "src/a/x.cpp" })]
    [InlineData(false, new string[0])]
    public void ADirectoryNamedInAnotherCase_CountsItsInputs_OnlyWherePathsCompareSo(bool ignoringCase, string[] counted)
    {
        using var temp = Tree();
        var kind = new ScriptedWatchKind();
        using var watch = new InputWatch(new HarnessFactory().FileSystem, temp.Path, Inputs, ignoringCase ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal, kind);

        kind.Sink!.Named(temp.Combine("SRC", "A"));

        Assert.Equal(counted, watch.Changed);
    }

    /// <summary>
    /// Where the watch can be told of something done before it began, as one on macOS can, a directory it is told of
    /// counts only the inputs below it that no longer stand as the work found them: told late of the checkout that made
    /// the directory, it counts none - and told of one moved aside, every input that went with it.
    /// </summary>
    [Theory]
    [InlineData(false, new[] { "src/a/deep/y.cpp", "src/a/x.cpp" })]
    [InlineData(true, new string[0])]
    public async Task ADirectoryToldOfLate_CountsOnlyTheInputsThatNoLongerStandAsFound_WhereTheWatchCanBeToldOfEarlierWrites(
        bool reportsEarlierWrites,
        string[] counted)
    {
        using var temp = Tree();
        var factory = new HarnessFactory();
        var found = await new InputFingerprint(factory.FileSystem, factory.Platform, factory.Output).TakeAsync(temp.Path, Inputs, TestContext.Current.CancellationToken);
        var kind = new ScriptedWatchKind();
        using var watch = new InputWatch(new HarnessFactory().FileSystem, temp.Path, Inputs, StringComparer.Ordinal, kind, reportsEarlierWrites, found.Files);

        kind.Sink!.Named(temp.Combine("src", "a"));

        Assert.Equal(counted, watch.Changed);

        // Moved aside, its inputs are not there to stand as they were found, whatever the watch can be told of.
        Directory.Move(temp.Combine("src", "a"), temp.Combine("src", "a.aside"));
        kind.Sink!.Named(temp.Combine("src", "a"));

        Assert.Equal(["src/a/deep/y.cpp", "src/a/x.cpp"], watch.Changed);
    }

    /// <summary>
    /// A watch told it was lost - events dropped, or the watch itself gone - leaves the span unanswered for: unmeasured
    /// as it ends, in the words it was told, and never unchanged. The first loss told is the one said.
    /// </summary>
    [Fact]
    public void AWatchLostWhileTheWorkRan_IsUnmeasuredAsTheSpanEnds_InTheWordsItWasTold()
    {
        using var temp = Tree();
        var kind = new ScriptedWatchKind();
        using var watch = new InputWatch(new HarnessFactory().FileSystem, temp.Path, Inputs, StringComparer.Ordinal, kind);
        var snapshot = new InputSnapshot([new FileFingerprint("README.md", 6, "abcdef")], []);

        Assert.Null(watch.Failure);
        Assert.Equal(InputChange.Unchanged, InputFingerprint.Compare(snapshot, snapshot, watch).Change);

        kind.Sink!.Lost("the queue of events overflowed");
        kind.Sink!.Lost("and again");

        Assert.Equal("the queue of events overflowed", watch.Failure);

        var comparison = InputFingerprint.Compare(snapshot, snapshot, watch);

        Assert.Equal(
            (InputChange.Unmeasured, "the inputs could not be watched while the phase ran: the queue of events overflowed"),
            (comparison.Change, comparison.Detail));
        Assert.Equal(LegVerdict.Unmeasured, comparison.Verdict()!.Verdict);
    }

    /// <summary>
    /// An input whether the isolation keeps from the work cannot be told - the walk to it raised, as where a link on the way
    /// cannot be followed or a directory this process may not pass (<see cref="IFileSystem.IsHidden"/>) - is read as
    /// hidden, nothing of it counted, and leaves the span unanswered for, naming it and why: never up to date, and nothing
    /// raised out of the watch, which a platform's watcher tells on a thread of its own. An input beside it is counted still.
    /// </summary>
    /// <param name="denied">Whether the walk was denied, rather than unable to go on.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnInputWhetherHiddenCannotBeTold_LeavesTheSpanUnansweredFor_AndNothingLeavesTheWatch(bool denied)
    {
        using var temp = Tree();
        var kind = new ScriptedWatchKind();
        using var watch = new InputWatch(
            new UntoldHidden("x.cpp", denied ? new UnauthorizedAccessException("Where it leads cannot be told.") : new IOException("Where it leads cannot be told.")),
            temp.Path,
            Inputs,
            StringComparer.Ordinal,
            kind);
        var snapshot = new InputSnapshot([new FileFingerprint("README.md", 6, "abcdef")], []);
        var why = "whether the input 'src/a/x.cpp' is kept from the work cannot be told (Where it leads cannot be told), so nothing of it was read";

        kind.Sink!.Written(temp.Combine("src", "a", "x.cpp"));
        kind.Sink!.Written(temp.Combine("src", "b", "z.cpp"));

        Assert.Equal(why, watch.Failure);
        Assert.Equal(["src/b/z.cpp"], watch.Changed);

        var comparison = InputFingerprint.Compare(snapshot, snapshot, watch);

        Assert.Equal(
            (InputChange.Unmeasured, $"the inputs could not be watched while the phase ran: {why}"),
            (comparison.Change, comparison.Detail));
    }

    /// <summary>
    /// An input whether the isolation keeps from the work cannot be told past a place the walk could not see past is never
    /// read as one whether hidden cannot be told: nothing of it counted, no failure said, and the place kept, raised where
    /// what the watch saw is compared, naming it. An input beside it is counted still. Red where it leaves the span
    /// unanswered for.
    /// </summary>
    [Fact]
    public void AnInputWhetherHiddenUntoldPastAPlace_IsRaisedWhereWhatTheWatchSawIsCompared()
    {
        using var temp = Tree();
        var kind = new ScriptedWatchKind();
        var untold = new UntoldPathException(temp.Combine("src", "a", "x.cpp"), temp.Combine("src", "a"), UntoldPast.Why);
        using var watch = new InputWatch(new UntoldHidden("x.cpp", untold), temp.Path, Inputs, StringComparer.Ordinal, kind);
        var snapshot = new InputSnapshot([new FileFingerprint("README.md", 6, "abcdef")], []);

        kind.Sink!.Written(temp.Combine("src", "a", "x.cpp"));
        kind.Sink!.Written(temp.Combine("src", "b", "z.cpp"));

        Assert.Null(watch.Failure);
        Assert.Equal(["src/b/z.cpp"], watch.Changed);
        Assert.Same(untold, watch.Untold);
        Assert.Same(untold, Assert.Throws<UntoldPathException>(() => InputFingerprint.Compare(snapshot, snapshot, watch)));
    }

    /// <summary>
    /// An input whose path the walk refuses by its text - a name on the way no entry can have - is one whether hidden
    /// cannot be told, as any the walk cannot tell: nothing of it counted, the span left unanswered for, naming it and why,
    /// and nothing raised out of the watch. An input beside it is counted still.
    /// </summary>
    [Fact]
    public void AnInputWhosePathTheWalkRefusesByItsText_LeavesTheSpanUnansweredFor_AndNothingLeavesTheWatch()
    {
        using var temp = Tree();
        var kind = new ScriptedWatchKind();
        using var held = TestIsolation.Hiding(temp.Combine("secrets"));
        using var watch = new InputWatch(new IsolatedFiles(new HeldThrough(new HarnessFactory().FileSystem, new Unnameable("x.cpp"))), temp.Path, Inputs, StringComparer.Ordinal, kind);
        var full = temp.Combine("src", "a", "x.cpp");
        var why = $"whether the input 'src/a/x.cpp' is kept from the work cannot be told (Where '{full}' leads cannot be told: its text is no path the system takes (x.cpp)), so nothing of it was read";

        kind.Sink!.Written(full);
        kind.Sink!.Written(temp.Combine("src", "b", "z.cpp"));

        Assert.Equal(why, watch.Failure);
        Assert.Equal(["src/b/z.cpp"], watch.Changed);
    }

    /// <summary>
    /// A watch its kind cannot start is never made: the kind's refusal leaves as it was raised, for the work to be
    /// stopped before it begins - never kept as a watch that failed, which the work would run under to its end.
    /// </summary>
    [Fact]
    public void AWatchItsKindCannotStart_IsNeverMade_AndTheRefusalLeaves()
    {
        using var temp = Tree();
        var kind = ScriptedWatchKind.Refusing();

        var refused = Assert.Throws<InputsUnwatchedException>(() => new InputWatch(new HarnessFactory().FileSystem, temp.Path, Inputs, StringComparer.Ordinal, kind));

        Assert.Equal(ScriptedWatchKind.Refused, refused.Message);
        Assert.Equal(ScriptedWatchKind.SystemsWords, refused.Why);
        Assert.IsType<IOException>(refused.InnerException);
        Assert.Equal(1, kind.Starts);
    }

    /// <summary>A tree that is not there cannot be watched, and its watch is never made: no kind is asked.</summary>
    [Fact]
    public void AWatchOfATreeThatIsNotThere_IsNeverMade_AndSaysSo()
    {
        using var temp = Tree();
        var kind = new ScriptedWatchKind();
        var gone = temp.Combine("gone");

        var refused = Assert.Throws<InputsUnwatchedException>(() => new InputWatch(new HarnessFactory().FileSystem, gone, Inputs, StringComparer.Ordinal, kind));

        Assert.Equal($"the inputs could not be watched, so none of this work was run: '{gone}' is not a directory", refused.Message);
        Assert.Equal(0, kind.Starts);
    }

    /// <summary>
    /// A watch none of whose inputs' directories is there is put on the directories above them that are - the root at
    /// least - for the names of the directories in them: a directory of inputs arriving while the work runs counts every
    /// input in or below it.
    /// </summary>
    [Fact]
    public void AWatchWithNoDirectoryOfAnInputThere_WatchesThoseAboveThem_ForADirectoryOfThemArriving()
    {
        using var temp = new TempDirectory();
        var kind = new ScriptedWatchKind();

        using var watch = new InputWatch(new HarnessFactory().FileSystem, temp.Path, ["gen/a.json", "gen/deep/b.json", "out/c.json"], StringComparer.Ordinal, kind);

        Assert.Equal([WatchTarget.NamesOnly(temp.Path)], watch.Watched);

        kind.Sink!.Named(temp.Combine("gen"));

        Assert.Equal(["gen/a.json", "gen/deep/b.json"], watch.Changed);
    }

    /// <summary>
    /// Through a kind of a watch a directory - inotify's hub on Linux - every directory that holds an input is watched for
    /// its own entries, the root among them, and none all the way down: past the 64 .NET's watcher once took, and however
    /// far past, spread over one top-level directory or over many, the tree's other directories stay unheard.
    /// </summary>
    [Theory]
    [InlineData(65, 1)]
    [InlineData(65, 65)]
    [InlineData(5000, 100)]
    public void ThroughAKindWithNoBound_EveryDirectoryOfInputsIsWatchedForItself_NoneAllTheWayDown(int directories, int tops)
    {
        using var temp = new TempDirectory();
        string[] inputs =
        [
            "README.md",
            .. Enumerable.Range(0, directories).Select(index => $"t{index % tops:000}/d{index:0000}/f.cpp"),
        ];

        foreach (var input in inputs)
        {
            temp.WriteFile(input, "f");
        }

        var kind = new ScriptedWatchKind();

        using var watch = new InputWatch(new HarnessFactory().FileSystem, temp.Path, inputs, StringComparer.Ordinal, kind);

        var holding = inputs.Skip(1).Select(input => temp.Combine(input[..input.LastIndexOf('/')].Split('/'))).Append(temp.Path).ToList();
        var above = Enumerable.Range(0, tops).Select(top => temp.Combine($"t{top:000}")).ToList();

        Assert.Equal(
            holding.Select(directory => WatchTarget.Entries(directory, temp.Path))
                .Concat(above.Select(directory => WatchTarget.NamesOnly(directory, temp.Path)))
                .OrderBy(target => target.Directory, StringComparer.Ordinal),
            watch.Watched);
        Assert.Equal(directories + 1 + tops, kind.Targets!.Count);
    }

    /// <summary>
    /// Inputs that lie only deep in the tree are watched where they lie, and every directory from the root down to
    /// theirs is watched for the names of the directories in it: so a directory above them going, arriving or changing
    /// its name - one whose parent holds no input - counts every input below it, and nothing else in those directories
    /// is asked for.
    /// </summary>
    [Theory]
    [InlineData("tests/unit", new[] { "tests/unit/a.cpp", "tests/unit/deep/b.cpp" })]
    [InlineData("tests", new[] { "tests/unit/a.cpp", "tests/unit/deep/b.cpp" })]
    [InlineData("tests/unit/deep", new[] { "tests/unit/deep/b.cpp" })]
    public void InputsDeepInTheTree_AreWatchedWhereTheyLie_AndADirectoryAboveThemNamedCountsThem(string directory, string[] counted)
    {
        using var temp = new TempDirectory();
        string[] inputs = ["tests/unit/a.cpp", "tests/unit/deep/b.cpp"];

        foreach (var input in inputs)
        {
            temp.WriteFile(input, input);
        }

        var kind = new ScriptedWatchKind();

        using var watch = new InputWatch(new HarnessFactory().FileSystem, temp.Path, inputs, StringComparer.Ordinal, kind);

        Assert.Equal(
            [
                WatchTarget.NamesOnly(temp.Path),
                WatchTarget.NamesOnly(temp.Combine("tests"), temp.Path),
                WatchTarget.Entries(temp.Combine("tests", "unit"), temp.Path),
                WatchTarget.Entries(temp.Combine("tests", "unit", "deep"), temp.Path),
            ],
            watch.Watched);

        kind.Sink!.Named(temp.Combine(directory.Split('/')));

        Assert.Equal(counted, watch.Changed);
    }

    /// <summary>
    /// A directory that a link in the tree leads to is watched where it is, never through the link, and so is one that a
    /// link in that one leads to: an input below both is counted by what happens to it there, to a directory above it
    /// there, and to either link, which is heard where it is.
    /// </summary>
    [Theory]
    [InlineData(false, "held/far/x.cpp")]
    [InlineData(true, "held")]
    [InlineData(true, "held/far")]
    [InlineData(true, "real")]
    [InlineData(true, "real/in")]
    [InlineData(true, "way")]
    public void AnInputBelowALinkInTheTree_IsHeardWhereItIs_AndByEachLinkChanging(bool named, string heard)
    {
        using var temp = new TempDirectory();
        var kind = new ScriptedWatchKind();

        temp.WriteFile(Path.Combine("held", "far", "x.cpp"), "x");
        temp.WriteFile(Path.Combine("real", "note.txt"), "real");
        TestLinks.DirectoryLink(temp.Combine("real", "in"), temp.Combine("held"));
        TestLinks.DirectoryLink(temp.Combine("way"), temp.Combine("real"));

        using var watch = new InputWatch(new HarnessFactory().FileSystem, temp.Path, ["way/in/far/x.cpp"], StringComparer.Ordinal, kind);

        Assert.Equal(
            [
                WatchTarget.Entries(temp.Path),
                WatchTarget.NamesOnly(temp.Combine("held"), temp.Path),
                WatchTarget.Entries(temp.Combine("held", "far"), temp.Path),
                WatchTarget.Entries(temp.Combine("real"), temp.Path),
            ],
            watch.Watched);

        if (named)
        {
            kind.Sink!.Named(temp.Combine(heard.Split('/')));
        }
        else
        {
            kind.Sink!.Written(temp.Combine(heard.Split('/')));
        }

        Assert.Equal(["way/in/far/x.cpp"], watch.Changed);
    }

    /// <summary>
    /// An input that is a link to a file of the tree is counted by what happens to that file, where it is, and to the link,
    /// whether each directory is watched for itself or the whole tree at once; another file beside it there counts nothing.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnInputThatIsALinkInTheTree_IsHeardWhereItLeads_AndByTheLinkChanging(bool wholeRoot)
    {
        using var temp = new TempDirectory();
        var elsewhere = new List<string>();
        WatchTarget[] watched = wholeRoot
            ? [WatchTarget.AllTheWayDown(temp.Path)]
            :
            [
                WatchTarget.NamesOnly(temp.Path),
                WatchTarget.NamesOnly(temp.Combine("real"), temp.Path),
                WatchTarget.Entries(temp.Combine("real", "deep"), temp.Path),
                WatchTarget.Entries(temp.Combine("src"), temp.Path),
            ];

        temp.WriteFile(Path.Combine("real", "deep", "x.cpp"), "x");
        temp.WriteFile(Path.Combine("src", "note.txt"), "note");
        TestLinks.OrSkip(() => File.CreateSymbolicLink(temp.Combine("src", "x.cpp"), temp.Combine("real", "deep", "x.cpp")));

        foreach (var heard in new[] { temp.Combine("real", "deep", "x.cpp"), temp.Combine("src", "x.cpp") })
        {
            var kind = new ScriptedWatchKind(wholeRoot: wholeRoot);
            using var watch = new InputWatch(new HarnessFactory().FileSystem, temp.Path, ["src/x.cpp"], StringComparer.Ordinal, kind, heardElsewhere: elsewhere.Add);

            Assert.Equal(watched, watch.Watched);

            kind.Sink!.Written(temp.Combine("real", "deep", "y.cpp"));
            Assert.Empty(watch.Changed);

            kind.Sink.Written(heard);
            Assert.Equal(["src/x.cpp"], watch.Changed);
        }

        Assert.Equal(["real/deep/y.cpp", "real/deep/y.cpp"], elsewhere);
    }

    /// <summary>
    /// Nothing is watched where a link leads out of the tree, or to nothing, only the link itself: what changed there is
    /// told by the snapshots on either side. A tree that is itself reached through a link has its own directories in it all
    /// the same.
    /// </summary>
    [Fact]
    public async Task WhereALinkLeadsOutOfTheTree_NothingIsWatched_AndTheSnapshotsTell()
    {
        using var temp = new TempDirectory();
        var kind = new ScriptedWatchKind();
        var factory = new HarnessFactory();
        var fingerprint = new InputFingerprint(factory.FileSystem, factory.Platform, kind);
        string[] inputs = ["in/y.cpp", "none/z.cpp", "out/x.cpp"];

        temp.WriteFile(Path.Combine("beside", "x.cpp"), "x");
        temp.WriteFile(Path.Combine("tree", "real", "y.cpp"), "y");
        Directory.CreateDirectory(temp.Combine("tree", "gone", "deep"));
        TestLinks.DirectoryLink(temp.Combine("tree", "none"), temp.Combine("tree", "gone", "deep"));
        Directory.Delete(temp.Combine("tree", "gone"), recursive: true);
        TestLinks.DirectoryLink(temp.Combine("tree", "in"), temp.Combine("tree", "real"));
        TestLinks.DirectoryLink(temp.Combine("tree", "out"), temp.Combine("beside"));
        TestLinks.DirectoryLink(temp.Combine("alias"), temp.Combine("tree"));

        var root = temp.Combine("alias");
        var before = await fingerprint.TakeAsync(root, inputs, TestContext.Current.CancellationToken);
        using var watch = fingerprint.Watch(root, inputs, before);

        Assert.Equal([WatchTarget.Entries(root), WatchTarget.Entries(Path.Combine(root, "real"), root)], watch.Watched);

        temp.WriteFile(Path.Combine("beside", "x.cpp"), "x, edited");

        Assert.Empty(watch.Changed);
        Assert.Equal(
            (InputChange.Moved, "1 input changed: out/x.cpp"),
            InputFingerprint.Compare(before, await fingerprint.TakeAsync(root, inputs, TestContext.Current.CancellationToken), watch) is var told ? (told.Change, told.Detail) : default);

        kind.Sink!.Named(Path.Combine(root, "out"));
        Assert.Equal(["out/x.cpp"], watch.Changed);
    }

    /// <summary>An input below a link to the tree itself is heard where it is in the tree, and by that link changing.</summary>
    [Theory]
    [InlineData("src", "x.cpp")]
    [InlineData("self")]
    public void AnInputBelowALinkToTheTree_IsHeardInIt(params string[] heard)
    {
        using var temp = new TempDirectory();
        var kind = new ScriptedWatchKind();

        temp.WriteFile(Path.Combine("src", "x.cpp"), "x");
        TestLinks.DirectoryLink(temp.Combine("self"), temp.Path);

        using var watch = new InputWatch(new HarnessFactory().FileSystem, temp.Path, ["self/src/x.cpp"], StringComparer.Ordinal, kind);

        Assert.Equal([WatchTarget.Entries(temp.Path), WatchTarget.Entries(temp.Combine("src"), temp.Path)], watch.Watched);

        kind.Sink!.Named(temp.Combine(heard));
        Assert.Equal(["self/src/x.cpp"], watch.Changed);
    }

    /// <summary>An input outside the tree is watched where it lies too, each directory on the way to it reached from where its name leaves the tree.</summary>
    [Fact]
    public void AnInputOutsideTheTree_IsWatchedFromWhereItsNameLeavesIt()
    {
        using var temp = new TempDirectory();
        var kind = new ScriptedWatchKind();

        Directory.CreateDirectory(temp.Combine("tree"));
        temp.WriteFile(Path.Combine("shared", "deep", "x.cpp"), "x");

        using var watch = new InputWatch(new HarnessFactory().FileSystem, temp.Combine("tree"), ["../shared/deep/x.cpp"], StringComparer.Ordinal, kind);

        Assert.Equal(
            [
                WatchTarget.NamesOnly(temp.Path),
                WatchTarget.NamesOnly(temp.Combine("shared"), temp.Path),
                WatchTarget.Entries(temp.Combine("shared", "deep"), temp.Path),
                WatchTarget.NamesOnly(temp.Combine("tree")),
            ],
            watch.Watched);

        kind.Sink!.Written(temp.Combine("shared", "deep", "x.cpp"));
        Assert.Equal(["../shared/deep/x.cpp"], watch.Changed);
    }

    /// <summary>
    /// While the work is isolated, what it hides is neither watched nor followed into, and nothing that happens there
    /// counts, whichever thread tells of it and whatever it told before: the span says nothing of whether something is there.
    /// What is not hidden is counted when all above it goes - written since, so a watch that can be told of a write made
    /// before it began, macOS's, counts it too, on every system as on macOS - and the hidden file written since is left by
    /// the hiding alone.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhatTheIsolationHides_IsNeitherWatchedNorCounted_WhicheverThreadTellsOfIt(bool toldOfEarlierWrites)
    {
        using var temp = new TempDirectory();
        var kind = new ScriptedWatchKind();
        var factory = new HarnessFactory();
        var fingerprint = new InputFingerprint(factory.FileSystem, HostDoubles.Platform(toldOfEarlierWrites ? PlatformId.MacOs : PlatformId.Linux), kind);
        string[] inputs = ["kept/secrets/key.env", "late/key.env", "src/app.cpp", "way/key.env"];
        InputWatch watch;

        temp.WriteFile(Path.Combine("kept", "secrets", "key.env"), "key");
        temp.WriteFile(Path.Combine("src", "app.cpp"), "app");
        TestLinks.DirectoryLink(temp.Combine("way"), temp.Combine("kept", "secrets"));

        using (TestIsolation.Hiding(temp.Combine("kept", "secrets")))
        {
            watch = fingerprint.Watch(temp.Path, inputs, await fingerprint.TakeAsync(temp.Path, inputs, TestContext.Current.CancellationToken));
        }

        using (watch)
        {
            Assert.Equal(toldOfEarlierWrites, watch.ReportsEarlierWrites);
            Assert.Equal(
                [WatchTarget.Entries(temp.Path), WatchTarget.NamesOnly(temp.Combine("kept"), temp.Path), WatchTarget.Entries(temp.Combine("src"), temp.Path)],
                watch.Watched);

            // Nothing holds the isolation here, as nothing does on the thread that a watch tells from.
            Assert.Null(PhaseIsolation.Current);
            temp.WriteFile(Path.Combine("kept", "secrets", "key.env"), "another key");
            kind.Sink!.Written(temp.Combine("kept", "secrets", "key.env"));
            kind.Sink.Named(temp.Combine("kept", "secrets"));
            kind.Sink.Overflowed("Too many changes at once in directory.");
            Assert.Empty(watch.Changed);

            // Looked for while nothing was there, and now a link that leads to what is hidden.
            TestLinks.DirectoryLink(temp.Combine("late"), temp.Combine("kept", "secrets"));
            kind.Sink.Overflowed("Too many changes at once in directory.");
            Assert.Empty(watch.Changed);
            Assert.Null(watch.Failure);

            // All that is above it going takes what is not hidden along, and nothing else: the file that is not hidden written
            // since, as the hidden one was, so neither stands as the work found it.
            temp.WriteFile(Path.Combine("src", "app.cpp"), "another app");
            kind.Sink.Named(temp.Path);
            Assert.Equal(["src/app.cpp"], watch.Changed);
        }
    }

    /// <summary>
    /// After an overflow an input that is a link is looked at where it leads, as the snapshot read it: one that stands so
    /// is not counted, nor one that leads to a directory, which is no file then or now, and one whose file was written
    /// since is.
    /// </summary>
    [Fact]
    public async Task AfterAnOverflow_AnInputThatIsALink_IsLookedAtWhereItLeads()
    {
        using var temp = new TempDirectory();
        var kind = new ScriptedWatchKind();
        var factory = new HarnessFactory();
        var fingerprint = new InputFingerprint(factory.FileSystem, factory.Platform, kind);
        string[] inputs = ["directory.txt", "edited.txt", "kept.txt"];

        Directory.CreateDirectory(temp.Combine("real"));
        temp.WriteFile(Path.Combine("real", "edited.txt"), "first");
        temp.WriteFile(Path.Combine("real", "kept.txt"), "kept");
        TestLinks.OrSkip(() =>
        {
            Directory.CreateSymbolicLink(temp.Combine("directory.txt"), temp.Combine("real"));
            File.CreateSymbolicLink(temp.Combine("edited.txt"), temp.Combine("real", "edited.txt"));
            File.CreateSymbolicLink(temp.Combine("kept.txt"), temp.Combine("real", "kept.txt"));
        });

        var found = await fingerprint.TakeAsync(temp.Path, inputs, TestContext.Current.CancellationToken);
        using var watch = fingerprint.Watch(temp.Path, inputs, found);

        Assert.Equal(
            [("directory.txt", null), .. inputs[1..].Select(input => (input, (DateTime?)File.GetLastWriteTimeUtc(temp.Combine("real", input))))],
            found.Files.Select(file => (file.Path, file.Written)));
        kind.Sink!.Overflowed("Too many changes at once in directory.");
        Assert.Empty(watch.Changed);

        temp.WriteFile(Path.Combine("real", "edited.txt"), "written again");
        kind.Sink.Overflowed("Too many changes at once in directory.");
        Assert.Equal(["edited.txt"], watch.Changed);
        Assert.Null(watch.Failure);
    }

    /// <summary>This system's way of acting on held directories, but that it refuses the name <paramref name="name"/> as no name an entry can have.</summary>
    private sealed class Unnameable(string name) : PassThroughNative
    {
        public override HeldOpen OpenToPass(SafeFileHandle parent, string entry, WalkedPath path)
            => string.Equals(entry, name, StringComparison.Ordinal) ? throw new ArgumentException(name) : base.OpenToPass(parent, entry, path);
    }

    /// <summary>
    /// This machine's file system, but that whether a file named <paramref name="name"/> is hidden cannot be told: asking
    /// raises <paramref name="raised"/>, as the walk raises what stops it.
    /// </summary>
    /// <param name="name">The file's name, in whichever directory it is.</param>
    /// <param name="raised">What asking raises.</param>
    private sealed class UntoldHidden(string name, Exception raised) : PassThroughFileSystem(new HarnessFactory().FileSystem)
    {
        public override bool IsHidden(string path)
            => !string.Equals(Path.GetFileName(path), name, StringComparison.Ordinal) ? base.IsHidden(path) : throw raised;
    }

    /// <summary>A tree holding every one of <see cref="Inputs"/>.</summary>
    private static TempDirectory Tree()
    {
        var temp = new TempDirectory();

        foreach (var input in Inputs)
        {
            temp.WriteFile(input, input);
        }

        return temp;
    }
}
