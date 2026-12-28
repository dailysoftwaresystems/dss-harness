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

    /// <summary>What a row does to a tree while its watch hears nothing, or loses what it heard.</summary>
    public enum Done
    {
        /// <summary>Nothing.</summary>
        Nothing,

        /// <summary>A file no input is made beside one.</summary>
        MadeBeside,

        /// <summary>An input rewritten, and its old bytes written back.</summary>
        Restored,

        /// <summary>That, its old time of last write put back with them.</summary>
        RestoredWithItsTime,

        /// <summary>An input moved aside, another in its place, and moved back.</summary>
        MovedAsideAndBack,

        /// <summary>The directory of an input moved aside and back.</summary>
        DirectoryMovedAsideAndBack,

        /// <summary>That, and a file made in it once it was back.</summary>
        DirectoryMovedAsideAndBackThenWrittenTo,

        /// <summary>The directory above that one moved aside and back.</summary>
        DirectoryAboveMovedAsideAndBack,

        /// <summary>An input that was not there made and removed again.</summary>
        AbsentMadeAndRemoved,
    }

    /// <summary>
    /// What was done while events were dropped, and undone before the work ended, is never believed in silence: an input's
    /// times that are others count it, a change time that alone is another leaves the span unanswered for, naming what was
    /// touched, and where nothing was touched - a file made beside the inputs among it - the span stays answered for. Red
    /// where an input that stands as it was found is taken for one that held still.
    /// </summary>
    /// <param name="done">What is done.</param>
    /// <param name="change">What the span ends as.</param>
    /// <param name="said">What it says after what was dropped, or whole where an input moved.</param>
    [Theory]
    [InlineData(Done.Nothing, InputChange.Unchanged, "")]
    [InlineData(Done.MadeBeside, InputChange.Unchanged, "")]
    [InlineData(Done.Restored, InputChange.Moved, "1 input changed: src/a/x.cpp")]
    [InlineData(Done.RestoredWithItsTime, InputChange.Unmeasured, Touched)]
    [InlineData(Done.MovedAsideAndBack, InputChange.Unmeasured, Touched)]
    [InlineData(Done.DirectoryMovedAsideAndBack, InputChange.Unmeasured, MovedA)]
    [InlineData(Done.DirectoryMovedAsideAndBackThenWrittenTo, InputChange.Unmeasured, MovedA)]
    [InlineData(Done.DirectoryAboveMovedAsideAndBack, InputChange.Unmeasured, MovedSrc)]
    [InlineData(Done.AbsentMadeAndRemoved, InputChange.Unmeasured, "'src/b/absent.cpp', which was not there as the work began, can have been there meanwhile")]
    public async Task WhatIsDoneAndUndoneWhileEventsAreDropped_IsNeverBelievedInSilence(Done done, InputChange change, string said)
    {
        var comparison = await AfterAsync(done, PlatformId.Linux, (kind, _) => kind.Sink!.Overflowed("Too many changes at once in directory."));

        Assert.Equal(
            (change, change == InputChange.Unmeasured ? $"{WhileItRan}Too many changes at once in directory, and {said}" : said),
            (comparison.Change, comparison.Detail));
    }

    /// <summary>
    /// A watch on macOS that told nothing of what was done is not believed either, though it says nothing was dropped: what
    /// was touched is told by its times as the work ends. What was not there and is not has none, and a directory written to
    /// since it was moved tells no more than that, the watch having told nothing. Red where a silent watch is taken at its
    /// word.
    /// </summary>
    /// <param name="done">What is done.</param>
    /// <param name="change">What the span ends as.</param>
    /// <param name="said">What it says of what was touched, or whole where an input moved.</param>
    [Theory]
    [InlineData(Done.Nothing, InputChange.Unchanged, "")]
    [InlineData(Done.MadeBeside, InputChange.Unchanged, "")]
    [InlineData(Done.Restored, InputChange.Moved, "1 input changed: src/a/x.cpp")]
    [InlineData(Done.RestoredWithItsTime, InputChange.Unmeasured, Touched)]
    [InlineData(Done.MovedAsideAndBack, InputChange.Unmeasured, Touched)]
    [InlineData(Done.DirectoryMovedAsideAndBack, InputChange.Unmeasured, MovedA)]
    [InlineData(Done.DirectoryMovedAsideAndBackThenWrittenTo, InputChange.Unmeasured, MovedA)]
    [InlineData(Done.DirectoryAboveMovedAsideAndBack, InputChange.Unmeasured, MovedSrc)]
    public async Task WhatAWatchOnMacOsToldNothingOf_IsToldByItsTimesAsTheWorkEnds(Done done, InputChange change, string said)
    {
        var comparison = await AfterAsync(done, PlatformId.MacOs, (_, _) => { });

        Assert.Equal(
            (change, change == InputChange.Unmeasured ? $"{WhileItRan}{said}: the watch told nothing that says what" : said),
            (comparison.Change, comparison.Detail));
    }

    /// <summary>
    /// Elsewhere a watch that dropped nothing is taken at its word: nothing is held to its times there, where no watch
    /// falls silent without a word.
    /// </summary>
    [Fact]
    public async Task ElsewhereAWatchThatDroppedNothing_IsTakenAtItsWord()
    {
        var comparison = await AfterAsync(Done.RestoredWithItsTime, PlatformId.Linux, (_, _) => { });

        Assert.Equal((InputChange.Unchanged, string.Empty), (comparison.Change, comparison.Detail));
    }

    /// <summary>
    /// What a watch on macOS told of counts as it did when it told it: an input whose change time alone is another - made
    /// runnable, or linked into a build's output - leaves the span answered for where the watch told of that input, for it
    /// was not deaf there. Told of another alone, it was, as far as can be told. After a drop no word is enough.
    /// </summary>
    /// <param name="toldOf">What the watch tells of.</param>
    /// <param name="dropped">Whether it says events were dropped too.</param>
    /// <param name="change">What the span ends as.</param>
    [Theory]
    [InlineData("src/a/x.cpp", false, InputChange.Unchanged)]
    [InlineData("src/b/z.cpp", false, InputChange.Unmeasured)]
    [InlineData("src/a/x.cpp", true, InputChange.Unmeasured)]
    public async Task AnInputTouchedAndToldOf_OnMacOs_CountsAsItsWordDid(string toldOf, bool dropped, InputChange change)
    {
        var comparison = await AfterAsync(
            Done.RestoredWithItsTime,
            PlatformId.MacOs,
            (kind, temp) =>
            {
                kind.Sink!.Written(temp.Combine(toldOf.Split('/')));

                if (dropped)
                {
                    kind.Sink.Overflowed("Too many changes at once in directory.");
                }
            });

        Assert.Equal(change, comparison.Change);
    }

    /// <summary>
    /// Word on macOS excuses only what it tells of: late word of the writes before the run, looked at before anything is
    /// done, excuses no edit after it that the watch did not tell of, and word of a directory's or an input's name going or
    /// coming excuses no change time, for each held something else below its name meanwhile. Red where a name told of at all
    /// is taken for one told of what is found at the end.
    /// </summary>
    /// <param name="done">What is done.</param>
    /// <param name="named">What is told of, as its name.</param>
    /// <param name="late">What is told of as written, before anything is done.</param>
    /// <param name="said">What the span says.</param>
    [Theory]
    [InlineData(Done.RestoredWithItsTime, null, "src/a/x.cpp", Touched)]
    [InlineData(Done.MovedAsideAndBack, "src/a/x.cpp", null, Touched)]
    [InlineData(Done.DirectoryMovedAsideAndBack, "src/a", null, MovedA)]
    public async Task WordOnMacOs_ExcusesOnlyWhatItTellsOf(Done done, string? named, string? late, string said)
    {
        var comparison = await AfterAsync(
            done,
            PlatformId.MacOs,
            (kind, temp) =>
            {
                if (named is not null)
                {
                    kind.Sink!.Named(temp.Combine(named.Split('/')));
                }
            },
            (kind, temp) =>
            {
                if (late is not null)
                {
                    kind.Sink!.Written(temp.Combine(late.Split('/')));
                }
            });

        Assert.Equal((InputChange.Unmeasured, $"{WhileItRan}{said}: the watch told nothing that says what"), (comparison.Change, comparison.Detail));
    }

    /// <summary>
    /// An input whose mode or whose number of hard links is another as the work ends was made runnable or linked, which its
    /// change time tells and nothing it holds: on macOS, whose watch tells of no write of a file a link is made of, that leaves
    /// the span answered for where nothing was told since the watch began. It excuses no write and no swap: one written meanwhile counts, one the watch told a
    /// write or a name of before leaves the span in doubt, as does one with neither another, and any after a drop. Red where only what
    /// the watch told excuses a change time, or where another mode or link excuses whatever was done.
    /// </summary>
    /// <param name="mode">Its mode as the work ends; 420 as it began.</param>
    /// <param name="links">How many links it has as the work ends; one as it began.</param>
    /// <param name="done">What else was done: nothing, its bytes written, a write told of whose old time was put back, its name told of as it is moved aside and back, or as it was made before the watch began, or events dropped.</param>
    /// <param name="change">What the span ends as.</param>
    [Theory]
    [InlineData(420, 2, "", InputChange.Unchanged)]
    [InlineData(493, 1, "", InputChange.Unchanged)]
    [InlineData(420, 1, "", InputChange.Unmeasured)]
    [InlineData(420, 2, "written", InputChange.Moved)]
    [InlineData(493, 1, "written", InputChange.Moved)]
    [InlineData(493, 1, "told", InputChange.Unmeasured)]
    [InlineData(420, 2, "told", InputChange.Unmeasured)]
    [InlineData(420, 2, "named", InputChange.Unmeasured)]
    [InlineData(420, 2, "named late", InputChange.Unchanged)]
    [InlineData(493, 2, "dropped", InputChange.Unmeasured)]
    public async Task OnMacOs_AnInputMadeRunnableOrLinked_IsToldByItsModeAndItsLinks_WhichExcuseNoWrite(int mode, int links, string done, InputChange change)
    {
        using var temp = Tree();
        var native = new Marking();
        var kind = new ScriptedWatchKind();
        var fingerprint = new InputFingerprint(new HeldThrough(new HarnessFactory().FileSystem, native), HostDoubles.Platform(PlatformId.MacOs), kind);
        var before = await fingerprint.TakeAsync(temp.Path, Inputs, TestContext.Current.CancellationToken);
        using var watch = fingerprint.Watch(temp.Path, Inputs, before);

        if (done is "told" or "named" or "named late")
        {
            native.Changed = done == "named late" ? TimeSpan.Zero : TimeSpan.FromSeconds(1);

            if (done == "told")
            {
                kind.Sink!.Written(temp.Combine("src", "a", "x.cpp"));
            }
            else
            {
                kind.Sink!.Named(temp.Combine("src", "a", "x.cpp"));
            }

            // Looked at as it stands now, which asking waits for.
            Assert.Empty(watch.Changed);
        }

        if (done == "written")
        {
            await File.WriteAllTextAsync(temp.Combine("src", "a", "x.cpp"), "another", TestContext.Current.CancellationToken);
        }

        (native.Marks, native.Changed) = ((mode, links), TimeSpan.FromSeconds(2));

        if (done == "dropped")
        {
            kind.Sink!.Overflowed("Too many changes at once in directory.");
        }

        var comparison = InputFingerprint.Compare(before, before, watch);

        Assert.Equal(change, comparison.Change);
        Assert.Equal(change == InputChange.Moved ? ["src/a/x.cpp"] : [], comparison.Changed);
    }

    /// <summary>This system's way of acting on held directories, but that <c>x.cpp</c> has, by each look at it, the mode, the links and the change time a row gives it, as macOS's look says them.</summary>
    private sealed class Marking : PassThroughNative
    {
        /// <summary>Its mode and its number of links now.</summary>
        public (int Mode, int Links) Marks { get; set; } = (420, 1);

        /// <summary>How long after its own change time it is said to have last changed.</summary>
        public TimeSpan Changed { get; set; }

        public override bool ListsStandings => false;

        public override HeldStanding? StandingAt(SafeFileHandle parent, string name, string path)
            => base.StandingAt(parent, name, path) is not { } standing ? null
                : name != "x.cpp" ? standing
                : standing with { Marks = Marks, Changed = standing.Changed + Changed };
    }

    /// <summary>
    /// The thread that tells a watch of something is never kept by a look at a file: it takes the name down and goes on, and
    /// the look is taken on another. Every watch of a process on macOS hears on one thread, and a look there makes each of
    /// them late, and has events dropped. Red where the look is taken as the watch is told.
    /// </summary>
    [Fact]
    public async Task TheThreadThatTells_IsNeverKeptByALook()
    {
        using var temp = Tree();
        using var looked = new ManualResetEventSlim();
        using var go = new ManualResetEventSlim();
        var kind = new ScriptedWatchKind();
        using var watch = new InputWatch(new KeptAsHiddenIsAsked(looked, go), temp.Path, Inputs, StringComparer.Ordinal, kind);

        // Returns with the look not let go; the timeout is for the row that is red alone.
        await Task.Run(
                () =>
                {
                    kind.Sink!.Written(temp.Combine("src", "a", "x.cpp"));
                    kind.Sink.Named(temp.Combine("src", "b"));
                    kind.Sink.Overflowed("Too many changes at once in directory.");
                },
                TestContext.Current.CancellationToken)
            .WaitAsync(TestBound.Hang, TestContext.Current.CancellationToken);

        looked.Wait(TestContext.Current.CancellationToken);
        go.Set();

        Assert.Equal(["src/a/x.cpp", "src/b/z.cpp"], watch.Changed);
    }

    private const string WhileItRan = "the inputs could not be watched while the phase ran: ";
    private const string Touched = "'src/a/x.cpp' was touched - its change time is another, its size and its other times are not - and what it held meanwhile cannot be told";
    private const string MovedA = "the directory 'src/a' was touched - moved aside and back, or its mode changed - and what was below it meanwhile cannot be told";
    private const string MovedSrc = "the directory 'src' was touched - moved aside and back, or its mode changed - and what was below it meanwhile cannot be told";

    /// <summary>
    /// What a span ends as whose tree has <paramref name="done"/> done to it, watched as <paramref name="platform"/> watches
    /// it by a kind that hears nothing but what <paramref name="tell"/> tells once it is done, and <paramref name="first"/>
    /// before; its directories held through <paramref name="native"/>, this system's own way where none is given.
    /// </summary>
    private static async Task<InputComparison> AfterAsync(
        Done done,
        PlatformId platform,
        Action<ScriptedWatchKind, TempDirectory> tell,
        Action<ScriptedWatchKind, TempDirectory>? first = null,
        IHeldNative? native = null)
    {
        using var temp = Tree();
        var kind = new ScriptedWatchKind();
        var fingerprint = new InputFingerprint(new HeldThrough(new HarnessFactory().FileSystem, native ?? HeldDirectory.SystemNative), HostDoubles.Platform(platform), kind);
        string[] inputs = [.. Inputs, "src/b/absent.cpp"];
        var input = temp.Combine("src", "a", "x.cpp");
        var cancellationToken = TestContext.Current.CancellationToken;
        var before = await fingerprint.TakeAsync(temp.Path, inputs, cancellationToken);
        using var watch = fingerprint.Watch(temp.Path, inputs, before);

        first?.Invoke(kind, temp);

        // Looked at before anything is done, as what is asked of the watch waits for.
        Assert.Empty(watch.Changed);

        // Past the tick of the clock that the file system stamps files by.
        await Task.Delay(TimeSpan.FromMilliseconds(100), cancellationToken);

        switch (done)
        {
            case Done.MadeBeside:
                temp.WriteFile(Path.Combine("src", "a", "made.o"), "made");
                break;

            case Done.Restored:
            case Done.RestoredWithItsTime:
                var (bytes, written) = (await File.ReadAllBytesAsync(input, cancellationToken), File.GetLastWriteTimeUtc(input));

                await File.WriteAllTextAsync(input, "another", cancellationToken);
                await File.WriteAllBytesAsync(input, bytes, cancellationToken);

                if (done == Done.RestoredWithItsTime)
                {
                    File.SetLastWriteTimeUtc(input, written);
                }

                break;

            case Done.MovedAsideAndBack:
                File.Move(input, input + ".aside");
                await File.WriteAllTextAsync(input, "another", cancellationToken);
                File.Move(input + ".aside", input, overwrite: true);
                break;

            case Done.DirectoryMovedAsideAndBack:
            case Done.DirectoryMovedAsideAndBackThenWrittenTo:
            case Done.DirectoryAboveMovedAsideAndBack:
                var directory = done == Done.DirectoryAboveMovedAsideAndBack ? temp.Combine("src") : temp.Combine("src", "a");

                Directory.Move(directory, directory + ".aside");
                Directory.Move(directory + ".aside", directory);

                if (done == Done.DirectoryMovedAsideAndBackThenWrittenTo)
                {
                    temp.WriteFile(Path.Combine("src", "a", "made.o"), "made");
                }

                break;

            case Done.AbsentMadeAndRemoved:
                temp.WriteFile(Path.Combine("src", "b", "absent.cpp"), "made");
                File.Delete(temp.Combine("src", "b", "absent.cpp"));
                break;
        }

        tell(kind, temp);

        return InputFingerprint.Compare(before, await fingerprint.TakeAsync(temp.Path, inputs, cancellationToken), watch);
    }

    /// <summary>This machine's file system, on which asking whether something is hidden waits until <paramref name="go"/> is set, once <paramref name="looked"/> says it was asked.</summary>
    private sealed class KeptAsHiddenIsAsked(ManualResetEventSlim looked, ManualResetEventSlim go) : PassThroughFileSystem(new HarnessFactory().FileSystem)
    {
        public override bool IsHidden(string path)
        {
            looked.Set();
            go.Wait(TestContext.Current.CancellationToken);

            return base.IsHidden(path);
        }
    }

    /// <summary>
    /// As a watch begins, an input that its directory's listing has as the work found it is taken so, and never opened: only
    /// what no listing says so of is asked itself - each directory, and an input that is not there. Red where the first look
    /// asks each input, which over 100,000 of them on Windows was most of what a watch cost to begin.
    /// </summary>
    [Fact]
    public async Task AsAWatchBegins_AnInputListedAsTheWorkFoundIt_IsNeverOpened()
    {
        using var temp = Tree();
        var listing = new Listing();

        await SpanAsync(temp, listing);

        Assert.Equal(["a", "absent.cpp", "b", "deep", "src"], listing.AskedAsItBegan.Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// A listing that lags behind an input spoils no belief and makes none: one that has it otherwise than the work found it
    /// is not taken, so the input counts for nothing it did not do; one whose change time alone lags leaves the span in
    /// doubt after a drop, never answered for. A directory that cannot be listed has each input asked itself. Red where a
    /// listing is taken unseen: the input then counts as written to meanwhile.
    /// </summary>
    /// <param name="lag">What the listing has otherwise.</param>
    /// <param name="change">What the span ends as.</param>
    /// <param name="said">What it says of it.</param>
    [Theory]
    [InlineData(Lag.None, InputChange.Unchanged, "")]
    [InlineData(Lag.Length, InputChange.Unchanged, "")]
    [InlineData(Lag.Written, InputChange.Unchanged, "")]
    [InlineData(Lag.Created, InputChange.Unchanged, "")]
    [InlineData(Lag.Changed, InputChange.Unmeasured, Touched)]
    [InlineData(Lag.Refused, InputChange.Unchanged, "")]
    public async Task AListingThatLagsAsAWatchBegins_IsNeverBelievedForIt(Lag lag, InputChange change, string said)
    {
        using var temp = Tree();

        var comparison = await SpanAsync(temp, new Listing { Lag = lag });

        Assert.Equal(
            (change, change == InputChange.Unmeasured ? $"{WhileItRan}events were dropped, and {said}" : said),
            (comparison.Change, comparison.Detail));
    }

    /// <summary>
    /// An input taken as listed is held to that as the work ends: rewritten and put back with its old time while events were
    /// dropped, it leaves the span in doubt.
    /// </summary>
    [Fact]
    public async Task AnInputTakenAsListed_TouchedWhileEventsWereDropped_LeavesTheSpanInDoubt()
    {
        var comparison = await AfterAsync(
            Done.RestoredWithItsTime,
            PlatformId.Linux,
            (kind, _) => kind.Sink!.Overflowed("events were dropped"),
            native: new Listing());

        Assert.Equal((InputChange.Unmeasured, $"{WhileItRan}events were dropped, and {Touched}"), (comparison.Change, comparison.Detail));
    }

    /// <summary>What a span of work that does nothing over <paramref name="temp"/> ends as, events dropped in it, where <paramref name="listing"/> lists.</summary>
    private static async Task<InputComparison> SpanAsync(TempDirectory temp, Listing listing)
    {
        var kind = new ScriptedWatchKind();
        var files = new HeldThrough(new HarnessFactory().FileSystem, listing);
        var fingerprint = new InputFingerprint(files, HostDoubles.Platform(PlatformId.Linux), kind);
        string[] inputs = [.. Inputs, "src/b/absent.cpp"];
        var before = await fingerprint.TakeAsync(temp.Path, inputs, TestContext.Current.CancellationToken);

        listing.Asked.Clear();
        using var watch = fingerprint.Watch(temp.Path, inputs, before);
        listing.AskedAsItBegan = [.. listing.Asked];

        kind.Sink!.Overflowed("events were dropped");

        return InputFingerprint.Compare(before, await fingerprint.TakeAsync(temp.Path, inputs, TestContext.Current.CancellationToken), watch);
    }

    /// <summary>What a listing has of <c>x.cpp</c> otherwise than the file.</summary>
    public enum Lag
    {
        /// <summary>Nothing.</summary>
        None,

        /// <summary>How many bytes it holds.</summary>
        Length,

        /// <summary>When it was last written.</summary>
        Written,

        /// <summary>When it was created.</summary>
        Created,

        /// <summary>When it last changed.</summary>
        Changed,

        /// <summary>All of it: its directory cannot be listed.</summary>
        Refused,
    }

    /// <summary>This system's way of acting on held directories, but that a listing says how each entry stands, as Windows' does, on every system.</summary>
    private sealed class Listing : PassThroughNative
    {
        /// <summary>What the listing has of <c>x.cpp</c> otherwise.</summary>
        public Lag Lag { get; init; }

        /// <summary>The name of each entry asked how it stands.</summary>
        public List<string> Asked { get; } = [];

        /// <summary>Those asked as the watch began.</summary>
        public IReadOnlyList<string> AskedAsItBegan { get; set; } = [];

        public override bool ListsStandings => true;

        public override HeldStanding? StandingAt(SafeFileHandle parent, string name, string path)
        {
            Asked.Add(name);

            return base.StandingAt(parent, name, path);
        }

        public override IReadOnlyList<HeldName> Entries(SafeFileHandle directory, string path)
            => [.. base.Entries(directory, path).Select(entry => entry with { Standing = Lagging(entry.Name, base.StandingAt(directory, entry.Name, path)!) })];

        private HeldStanding Lagging(string name, HeldStanding standing)
            => name != "x.cpp" ? standing : Lag switch
            {
                Lag.Length => standing with { Length = standing.Length + 1 },
                Lag.Written => standing with { Written = standing.Written.AddSeconds(-1) },
                Lag.Created => standing with { Created = standing.Created.AddSeconds(-1) },
                Lag.Changed => standing with { Changed = standing.Changed.AddSeconds(-1) },
                Lag.Refused => throw new IOException("listed no more"),
                _ => standing,
            };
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
