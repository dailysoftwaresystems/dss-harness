using System.Collections.Concurrent;
using System.Diagnostics;
using NSubstitute;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Platform;

namespace DssHarness.Tests;

/// <summary>
/// Edit a file mid-run and some tests see the old one and some the new, and the report describes a
/// tree that never existed. This was measured: eight failures, all passing seconds later on the
/// unchanged tree. These pin what the fingerprints and the watch notice, and what they refuse to
/// call clean.
/// </summary>
public sealed class InputFingerprintTests
{
    private static readonly string[] Inputs = ["config/c.lang.json", "corpus/sample.txt"];

    [Fact]
    public async Task InputsThatHeldStill_CompareUnchanged()
    {
        using var temp = new TempDirectory();
        var fingerprint = Create();
        Seed(temp);

        var before = await fingerprint.TakeAsync(temp.Path, Inputs, TestContext.Current.CancellationToken);
        var after = await fingerprint.TakeAsync(temp.Path, Inputs, TestContext.Current.CancellationToken);

        var comparison = InputFingerprint.Compare(before, after);

        Assert.Equal(InputChange.Unchanged, comparison.Change);
        Assert.Null(comparison.Verdict());
    }

    [Fact]
    public async Task AnInputThatChanged_IsNamed()
    {
        using var temp = new TempDirectory();
        var fingerprint = Create();
        Seed(temp);

        var before = await fingerprint.TakeAsync(temp.Path, Inputs, TestContext.Current.CancellationToken);
        temp.WriteFile("config/c.lang.json", "{\"changed\": true}");
        var after = await fingerprint.TakeAsync(temp.Path, Inputs, TestContext.Current.CancellationToken);

        var comparison = InputFingerprint.Compare(before, after);

        Assert.Equal(InputChange.Moved, comparison.Change);
        Assert.Equal(["config/c.lang.json"], comparison.Changed);
        Assert.Equal(LegVerdict.InputsMoved, comparison.Verdict()!.Verdict);
        Assert.Equal(LegExit.InputsMoved, Verdicts.ExitCodeFor(comparison.Verdict()!.Verdict));
    }

    /// <summary>
    /// Many inputs that changed are each named where the detail has room for them - never three and a count - and the
    /// verdict carries every one of them whole, for the leg's line to keep in the ledger and --json, where the detail
    /// says the rest are. Forty here, which three names and "37 more" would have stood for.
    /// </summary>
    [Fact]
    public async Task ManyInputsThatChanged_AreNamedWhereTheyFit_AndTheVerdictCarriesThemAll()
    {
        using var temp = new TempDirectory();
        var fingerprint = Create();
        var inputs = Enumerable.Range(0, 40).Select(index => $"in/{index:00}.txt").ToList();

        foreach (var input in inputs)
        {
            temp.WriteFile(input, "before");
        }

        var before = await fingerprint.TakeAsync(temp.Path, inputs, TestContext.Current.CancellationToken);

        foreach (var input in inputs)
        {
            temp.WriteFile(input, "after!");
        }

        var after = await fingerprint.TakeAsync(temp.Path, inputs, TestContext.Current.CancellationToken);
        var verdict = InputFingerprint.Compare(before, after).Verdict()!;

        Assert.Equal((LegVerdict.InputsMoved, $"40 inputs changed: {string.Join(", ", inputs)}"), (verdict.Verdict, verdict.Detail));
        Assert.Equal(inputs, verdict.Named);

        // Decided among a leg's verdicts, the list goes with the detail that stands for it.
        var decided = new LegGuardReport(InputFingerprint.Compare(before, after), null).Decide("leg", [ReachedVerdict.Of(LegVerdict.Passed)]);

        Assert.Equal(LegVerdict.InputsMoved, decided.Verdict);
        Assert.Equal(inputs, decided.Named);
    }

    /// <summary>
    /// Inputs past what a detail's line holds are counted, with where every one of them is: the leg's line, which keeps
    /// the verdict's whole list.
    /// </summary>
    [Fact]
    public async Task InputsPastTheLinesRoom_AreCounted_SayingWhereTheyAllAre()
    {
        using var temp = new TempDirectory();
        var fingerprint = Create();
        var wide = new string('w', 200);
        var inputs = Enumerable.Range(0, 30).Select(index => $"in/{wide}{index:00}.txt").ToList();

        foreach (var input in inputs)
        {
            temp.WriteFile(input, "before");
        }

        var before = await fingerprint.TakeAsync(temp.Path, inputs, TestContext.Current.CancellationToken);

        foreach (var input in inputs)
        {
            temp.WriteFile(input, "after!");
        }

        var verdict = InputFingerprint.Compare(before, await fingerprint.TakeAsync(temp.Path, inputs, TestContext.Current.CancellationToken)).Verdict()!;
        // As many as the line's room holds, ", " between two, the first whatever its width.
        var (fits, width) = (1, inputs[0].Length);

        while (fits < inputs.Count && width + 2 + inputs[fits].Length <= DssHarness.Core.Pages.PageRoom.Line)
        {
            width += 2 + inputs[fits].Length;
            fits++;
        }

        Assert.InRange(fits, 2, inputs.Count - 1);

        Assert.Equal(
            $"30 inputs changed: {string.Join(", ", inputs.Take(fits))} and {inputs.Count - fits} more (all in {InputFingerprint.WholeList})",
            verdict.Detail);
        Assert.Equal(inputs, verdict.Named);
    }

    [Fact]
    public async Task AFileOfTheSameSizeWithOtherContent_IsStillAChange()
    {
        using var temp = new TempDirectory();
        var fingerprint = Create();
        temp.WriteFile("corpus/sample.txt", "aaaa");

        var before = await fingerprint.TakeAsync(temp.Path, ["corpus/sample.txt"], TestContext.Current.CancellationToken);
        temp.WriteFile("corpus/sample.txt", "bbbb");
        var after = await fingerprint.TakeAsync(temp.Path, ["corpus/sample.txt"], TestContext.Current.CancellationToken);

        // Content as well as size: a corpus fixture rewritten in place keeps its length.
        Assert.Equal(InputChange.Moved, InputFingerprint.Compare(before, after).Change);
    }

    [Fact]
    public async Task AnInputThatWasNeverThere_IsNotAChange()
    {
        using var temp = new TempDirectory();
        var fingerprint = Create();

        var before = await fingerprint.TakeAsync(temp.Path, ["missing.json"], TestContext.Current.CancellationToken);
        var after = await fingerprint.TakeAsync(temp.Path, ["missing.json"], TestContext.Current.CancellationToken);

        // Absence is a measurement, and it compares equal to absence. Unreadability is what leaves
        // the question open.
        Assert.Equal(InputChange.Unchanged, InputFingerprint.Compare(before, after).Change);
        Assert.Equal(InputFingerprint.AbsentContent, before.Files.Single().Content);
    }

    /// <summary>
    /// Whether a file is there is asked only of an input that could not be read: one that was read is, and asking each first
    /// cost, over 100,000 of them on Windows, more than opening them. What is no file - a directory, nothing, nothing below a
    /// file - is absent, never unread. Red where each input is asked before it is read.
    /// </summary>
    [Fact]
    public async Task WhetherAnInputIsThere_IsAskedOnlyOfOneThatCouldNotBeRead()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var kinds = new KindsAsked(factory.FileSystem);
        temp.WriteFile("a.txt", "a");
        temp.WriteFile("directory/b.txt", "b");

        var taken = await new InputFingerprint(kinds, factory.Platform, factory.Output)
            .TakeAsync(temp.Path, ["a.txt", "directory", "directory/b.txt", "gone/c.txt", "missing.txt"], TestContext.Current.CancellationToken);

        Assert.Empty(taken.Unreadable);
        Assert.Equal(["directory", "gone/c.txt", "missing.txt"], taken.Files.Where(file => file.Content == InputFingerprint.AbsentContent).Select(file => file.Path));
        Assert.Equal(
            ["directory", "gone/c.txt", "missing.txt"],
            kinds.Asked.Select(path => Path.GetRelativePath(temp.Path, path).Replace('\\', '/')).Distinct().Order(StringComparer.Ordinal));
    }

    /// <summary>This machine's file system, keeping each path it is asked the kind of what is at.</summary>
    private sealed class KindsAsked(IFileSystem inner) : PassThroughFileSystem(inner)
    {
        /// <summary>The paths, in the order asked.</summary>
        public List<string> Asked { get; } = [];

        public override PathKind KindOf(string path)
        {
            Asked.Add(path);

            return base.KindOf(path);
        }

        public override PathKind KindOf(string path, bool linkKind)
        {
            Asked.Add(path);

            return base.KindOf(path, linkKind);
        }
    }

    [Fact]
    public async Task AnInputThatAppearedWhileTheTestsRan_IsAChange()
    {
        using var temp = new TempDirectory();
        var fingerprint = Create();

        var before = await fingerprint.TakeAsync(temp.Path, ["generated.json"], TestContext.Current.CancellationToken);
        temp.WriteFile("generated.json", "{}");
        var after = await fingerprint.TakeAsync(temp.Path, ["generated.json"], TestContext.Current.CancellationToken);

        Assert.Equal(InputChange.Moved, InputFingerprint.Compare(before, after).Change);
    }

    [Fact]
    public void ASnapshotThatCouldNotBeTaken_IsNeverReportedAsClean()
    {
        var files = new[] { new FileFingerprint("config/c.lang.json", 4, "abcd") };
        var complete = new InputSnapshot(files, []);
        var incomplete = new InputSnapshot(files, [new UnreadableInput("corpus/sample.txt", "the file is held by another process")]);

        var comparison = InputFingerprint.Compare(complete, incomplete);

        Assert.Equal(InputChange.Unmeasured, comparison.Change);
        Assert.Equal(LegVerdict.Unmeasured, comparison.Verdict()!.Verdict);
        Assert.Contains("corpus/sample.txt", comparison.Detail, StringComparison.Ordinal);
        Assert.False(incomplete.Complete);
    }

    [Fact]
    public async Task AnInputThatCannotBeRead_MakesTheSnapshotIncomplete()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows refuses a read while another program holds the file open.");

        using var temp = new TempDirectory();
        var fingerprint = Create();
        var path = temp.WriteFile("corpus/sample.txt", "held");

        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var snapshot = await fingerprint.TakeAsync(temp.Path, ["corpus/sample.txt"], TestContext.Current.CancellationToken);

            Assert.False(snapshot.Complete);
            Assert.Equal("corpus/sample.txt", snapshot.Unreadable.Single().Path);
            Assert.Empty(snapshot.Files);
        }
    }

    [Fact]
    public async Task AnEditMadeAndUndoneWhileTheTestsRan_IsStillCaught()
    {
        using var temp = new TempDirectory();
        var fingerprint = Create();
        Seed(temp);
        var original = await File.ReadAllTextAsync(temp.Combine("config/c.lang.json"), TestContext.Current.CancellationToken);

        var before = await fingerprint.TakeAsync(temp.Path, Inputs, TestContext.Current.CancellationToken);

        using var watch = Watching(() => fingerprint.Watch(temp.Path, Inputs, before));

        temp.WriteFile("config/c.lang.json", "{\"rewritten\": true}");
        await WaitForAsync(watch, "config/c.lang.json", TestContext.Current.CancellationToken);

        // Put back exactly as it was, which is what makes the two snapshots agree and the whole
        // rewrite invisible without the watch.
        await File.WriteAllTextAsync(temp.Combine("config/c.lang.json"), original, TestContext.Current.CancellationToken);

        var after = await fingerprint.TakeAsync(temp.Path, Inputs, TestContext.Current.CancellationToken);

        Assert.Equal(InputChange.Unchanged, InputFingerprint.Compare(before, after).Change);

        var withWatch = InputFingerprint.Compare(before, after, watch);
        Assert.Equal(InputChange.Moved, withWatch.Change);
        Assert.Contains("config/c.lang.json", withWatch.Changed);
    }

    /// <summary>
    /// On Linux and macOS an input below a directory named <c>a\b</c> is one input of its own, named as the tree has it,
    /// beside <c>a/b/x.c</c>, another file: its change is named alone, the watch hears a write to it by that name, and a link
    /// input leading to it hears it too - never both keyed <c>a/b/x.c</c>, one taken for the other and the comparison of the
    /// two ending raw. Red where a backslash was turned to '/' on every system, by the snapshot, the watch or the name of
    /// where a link leads. Windows reads a backslash as a separator, so no tree there holds such a name.
    /// </summary>
    [Fact]
    public async Task AnInputBelowADirectoryNamedWithABackslash_IsAnInputOfItsOwn()
    {
        Assert.SkipWhen(PathContainment.IsSeparator('\\'), "Only a system whose separator is '/' alone holds a backslash in a name.");

        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        string[] inputs = ["a\\b/x.c", "a/b/x.c"];
        var fingerprint = Create();

        temp.WriteFile(Path.Combine("a\\b", "x.c"), "one\n");
        temp.WriteFile(Path.Combine("a", "b", "x.c"), "other\n");

        var before = await fingerprint.TakeAsync(temp.Path, inputs, cancellationToken);

        temp.WriteFile(Path.Combine("a\\b", "x.c"), "changed\n");

        var after = await fingerprint.TakeAsync(temp.Path, inputs, cancellationToken);

        Assert.Equal(["a\\b/x.c"], InputFingerprint.Compare(before, after).Changed);

        File.CreateSymbolicLink(temp.Combine("l"), temp.Combine("a\\b", "x.c"));

        var kind = new ScriptedWatchKind(wholeRoot: true);

        using var watch = new InputWatch(new HarnessFactory().FileSystem, temp.Path, [.. inputs, "l"], StringComparer.Ordinal, kind);

        kind.Sink!.Written(temp.Combine("a\\b", "x.c"));
        Assert.Equal(["a\\b/x.c", "l"], watch.Changed);
    }

    [Fact]
    public async Task AWatchThatLostItsEvents_IsUnmeasured()
    {
        using var temp = new TempDirectory();
        var kind = new ScriptedWatchKind();
        var factory = new HarnessFactory();
        var fingerprint = new InputFingerprint(factory.FileSystem, factory.Platform, kind);
        Seed(temp);

        var before = await fingerprint.TakeAsync(temp.Path, Inputs, TestContext.Current.CancellationToken);
        using var watch = fingerprint.Watch(temp.Path, Inputs, before);
        var after = await fingerprint.TakeAsync(temp.Path, Inputs, TestContext.Current.CancellationToken);

        Assert.Equal(InputChange.Unchanged, InputFingerprint.Compare(before, after, watch).Change);

        // What the machine that runs out of watches mid-run says, or one whose buffer of events
        // overflowed: either way the question can no longer be answered.
        kind.Sink!.Lost("too many changes at once in directory");

        Assert.NotNull(watch.Failure);
        Assert.Equal(InputChange.Unmeasured, InputFingerprint.Compare(before, after, watch).Change);
    }

    /// <summary>
    /// The inputs are read beside each other, and told in the order of their names whichever was read first: the first of them
    /// here is given only once the other was asked for too. Red where one is read after another: the first waits for ever.
    /// </summary>
    [Fact]
    public async Task InputsAreReadBesideEachOther_AndToldInTheirOrder()
    {
        Assert.SkipWhen(Environment.ProcessorCount == 1, "One processor reads one file at a time.");

        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        Seed(temp);
        using var other = new ManualResetEventSlim();
        var read = await new InputFingerprint(new FirstWaits(factory.FileSystem, other), factory.Platform, factory.Output).TakeAsync(temp.Path, Inputs, TestContext.Current.CancellationToken);

        Assert.Empty(read.Unreadable);
        Assert.Equal(Inputs, read.Files.Select(file => file.Path));
    }

    /// <summary>The real file system, but that the opening of the first input ends only once the other was opened.</summary>
    private sealed class FirstWaits(IFileSystem inner, ManualResetEventSlim other) : PassThroughFileSystem(inner)
    {
        public override Stream OpenRead(string path)
        {
            if (Path.GetFileName(path) != "c.lang.json")
            {
                other.Set();
            }
            else if (!other.Wait(TestBound.Hang.Span))
            {
                throw new TimeoutException("The other input was never opened while the first was being read.");
            }

            return base.OpenRead(path);
        }
    }

    /// <summary>
    /// A watch that cannot start is refused, and holds nothing: a tree that is not there, or a machine that will not
    /// watch, is known before the work begins, and the work is not to run under a watch that never was.
    /// </summary>
    [Fact]
    public async Task AWatchThatCannotStart_IsRefused_BeforeAnyWorkRunsUnderIt()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        Seed(temp);

        var refusing = new InputFingerprint(factory.FileSystem, factory.Platform, ScriptedWatchKind.Refusing());
        var before = await refusing.TakeAsync(temp.Path, Inputs, TestContext.Current.CancellationToken);

        Assert.Equal(
            ScriptedWatchKind.Refused,
            Assert.Throws<InputsUnwatchedException>(() => refusing.Watch(temp.Path, Inputs, before)).Message);

        // With this machine's own watcher: a tree that is not there.
        Assert.Equal(
            $"the inputs could not be watched, so none of this work was run: '{temp.Combine("gone")}' is not a directory",
            Assert.Throws<InputsUnwatchedException>(() => Create().Watch(temp.Combine("gone"), Inputs, before)).Message);
    }

    /// <summary>
    /// A directory of inputs moved aside while the work ran, and put back before it ended, counts every input in it: put
    /// back, each reads as it did at both ends, while the work found none of them in between. Heard through the directory
    /// above it - here the root, which holds no input, and is watched for the names of the directories in it.
    /// </summary>
    [Fact]
    public async Task ADirectoryOfInputsMovedAsideAndPutBack_CountsItsInputs()
    {
        using var temp = new TempDirectory();
        var fingerprint = Create();
        Seed(temp);
        string[] inputs = Inputs;

        var before = await fingerprint.TakeAsync(temp.Path, inputs, TestContext.Current.CancellationToken);
        using var watch = Watching(() => fingerprint.Watch(temp.Path, inputs, before));

        // Looked at while it is aside, so a watch that can be told of earlier writes finds the file gone.
        Directory.Move(temp.Combine("config"), temp.Combine("config.aside"));
        await WaitForAsync(watch, "config/c.lang.json", TestContext.Current.CancellationToken);
        Directory.Move(temp.Combine("config.aside"), temp.Combine("config"));

        var after = await fingerprint.TakeAsync(temp.Path, inputs, TestContext.Current.CancellationToken);

        Assert.Equal(InputChange.Unchanged, InputFingerprint.Compare(before, after).Change);

        var comparison = InputFingerprint.Compare(before, after, watch);
        Assert.Equal(InputChange.Moved, comparison.Change);
        Assert.Equal(["config/c.lang.json"], comparison.Changed);
    }

    /// <summary>
    /// A file renamed while the work ran counts the input at the name it left and the input at the name it took: the
    /// first is gone, and the second holds what it did not.
    /// </summary>
    [Fact]
    public async Task AFileRenamedWhileTheWorkRan_CountsTheInputAtItsOldName_AndTheOneAtItsNew()
    {
        using var temp = new TempDirectory();
        var fingerprint = Create();
        temp.WriteFile("config/old.json", "{}");
        string[] inputs = ["config/old.json", "config/new.json", "config/other.json"];
        temp.WriteFile("config/other.json", "{}");

        var before = await fingerprint.TakeAsync(temp.Path, inputs, TestContext.Current.CancellationToken);
        using var watch = Watching(() => fingerprint.Watch(temp.Path, inputs, before));

        File.Move(temp.Combine("config", "old.json"), temp.Combine("config", "new.json"));
        await WaitForAsync(watch, "config/old.json", TestContext.Current.CancellationToken);
        await WaitForAsync(watch, "config/new.json", TestContext.Current.CancellationToken);

        Assert.Equal(["config/new.json", "config/old.json"], watch.Changed);
    }

    /// <summary>
    /// A watch that can be told of a write made before it began - as one on macOS can - counts a file it
    /// is told of only where the file no longer stands as the work found it: told late of the write the
    /// first reading already holds, it counts nothing. A watch that cannot be told of one counts every
    /// report, as it always did.
    /// </summary>
    [Theory]
    [InlineData(true, InputChange.Unchanged)]
    [InlineData(false, InputChange.Moved)]
    public async Task WordOfAWriteTheWorkFoundDone_CountsOnlyWhereTheWatchCannotBeToldOfEarlierWrites(
        bool reportsEarlierWrites,
        InputChange expected)
    {
        using var temp = new TempDirectory();
        var fingerprint = Create();
        Seed(temp);

        var before = await fingerprint.TakeAsync(temp.Path, Inputs, TestContext.Current.CancellationToken);
        using var watch = Watching(() => new InputWatch(new HarnessFactory().FileSystem, temp.Path, Inputs, StringComparer.Ordinal, Runtime, reportsEarlierWrites, before.Files));

        // What macOS delivers late: word of the write that made the file, after the first reading held it.
        watch.Record(temp.Combine("config/c.lang.json"));

        var after = await fingerprint.TakeAsync(temp.Path, Inputs, TestContext.Current.CancellationToken);

        Assert.Equal(expected, InputFingerprint.Compare(before, after, watch).Change);
    }

    /// <summary>
    /// A file moved aside while the work ran, and put back before it ended, still counts where the watch
    /// can be told of earlier writes: put back, it reads as it did at both ends, while the work read
    /// something else in between. Judged by the two readings alone, it passed as clean.
    /// </summary>
    [Fact]
    public async Task AFileMovedAsideAndPutBack_StillCounts_WhereTheWatchCanBeToldOfEarlierWrites()
    {
        using var temp = new TempDirectory();
        var fingerprint = Create();
        Seed(temp);
        var path = temp.Combine("config/c.lang.json");

        var before = await fingerprint.TakeAsync(temp.Path, Inputs, TestContext.Current.CancellationToken);
        using var watch = Watching(() => new InputWatch(new HarnessFactory().FileSystem, temp.Path, Inputs, StringComparer.Ordinal, Runtime, reportsEarlierWrites: true, before.Files));

        File.Move(path, path + ".aside");
        await File.WriteAllTextAsync(path, "{\"for this run\": true}", TestContext.Current.CancellationToken);
        await WaitForAsync(watch, "config/c.lang.json", TestContext.Current.CancellationToken);
        File.Move(path + ".aside", path, overwrite: true);

        var after = await fingerprint.TakeAsync(temp.Path, Inputs, TestContext.Current.CancellationToken);

        Assert.Equal(InputChange.Unchanged, InputFingerprint.Compare(before, after).Change);

        var comparison = InputFingerprint.Compare(before, after, watch);
        Assert.Equal(InputChange.Moved, comparison.Change);
        Assert.Contains("config/c.lang.json", comparison.Changed);
    }

    /// <summary>
    /// An edit of the same size, made in place and undone while the work ran, still counts where the
    /// watch can be told of earlier writes: the file is the same size and the same file, and was written
    /// since the work found it.
    /// </summary>
    [Fact]
    public async Task AnEditUndoneInPlaceWhileTheWorkRan_StillCounts_WhereTheWatchCanBeToldOfEarlierWrites()
    {
        using var temp = new TempDirectory();
        var fingerprint = Create();
        Seed(temp);
        var path = temp.Combine("config/c.lang.json");
        var original = await File.ReadAllTextAsync(path, TestContext.Current.CancellationToken);

        // Dated well back, so the edit's own time differs from it however coarse the clock that
        // stamps files is.
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddHours(-1));

        var before = await fingerprint.TakeAsync(temp.Path, Inputs, TestContext.Current.CancellationToken);
        using var watch = Watching(() => new InputWatch(new HarnessFactory().FileSystem, temp.Path, Inputs, StringComparer.Ordinal, Runtime, reportsEarlierWrites: true, before.Files));

        await File.WriteAllTextAsync(path, "{\"rewrite!\": true}", TestContext.Current.CancellationToken);
        Assert.Equal(original.Length, (await File.ReadAllTextAsync(path, TestContext.Current.CancellationToken)).Length);
        await WaitForAsync(watch, "config/c.lang.json", TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(path, original, TestContext.Current.CancellationToken);

        var after = await fingerprint.TakeAsync(temp.Path, Inputs, TestContext.Current.CancellationToken);

        Assert.Equal(InputChange.Unchanged, InputFingerprint.Compare(before, after).Change);

        var comparison = InputFingerprint.Compare(before, after, watch);
        Assert.Equal(InputChange.Moved, comparison.Change);
        Assert.Contains("config/c.lang.json", comparison.Changed);
    }

    /// <summary>
    /// A file the work found absent has no times to stand as it was found, so word of it counts even
    /// where the watch can be told of earlier writes, and even once it is gone again: made and removed
    /// while the work ran, it may have been read.
    /// </summary>
    [Fact]
    public async Task AFileMadeAndRemovedWhileTheWorkRan_StillCounts_WhereTheWatchCanBeToldOfEarlierWrites()
    {
        using var temp = new TempDirectory();
        var fingerprint = Create();
        Seed(temp);
        File.Delete(temp.Combine("corpus/sample.txt"));

        var before = await fingerprint.TakeAsync(temp.Path, Inputs, TestContext.Current.CancellationToken);
        using var watch = Watching(() => new InputWatch(new HarnessFactory().FileSystem, temp.Path, Inputs, StringComparer.Ordinal, Runtime, reportsEarlierWrites: true, before.Files));

        // Word of the file, looked at only once it has gone again: absent then and absent now.
        watch.Record(temp.Combine("corpus/sample.txt"));

        var after = await fingerprint.TakeAsync(temp.Path, Inputs, TestContext.Current.CancellationToken);

        var comparison = InputFingerprint.Compare(before, after, watch);
        Assert.Equal(InputChange.Moved, comparison.Change);
        Assert.Contains("corpus/sample.txt", comparison.Changed);
    }

    /// <summary>
    /// A file replaced while the work ran by one holding the same bytes and dated as it was - as a copy
    /// that keeps times puts one back - still counts where the watch can be told of earlier writes: the
    /// file in its place was created since.
    /// </summary>
    [Fact]
    public async Task AFileReplacedByItsOwnBytesAndTime_StillCounts_WhereTheWatchCanBeToldOfEarlierWrites()
    {
        Assert.SkipWhen(
            OperatingSystem.IsWindows(),
            "NTFS gives a file renamed into a name the creation time of the file that name last held.");

        using var temp = new TempDirectory();
        var fingerprint = Create();
        Seed(temp);
        var path = temp.Combine("config/c.lang.json");
        var bytes = await File.ReadAllBytesAsync(path, TestContext.Current.CancellationToken);
        var written = File.GetLastWriteTimeUtc(path);

        var before = await fingerprint.TakeAsync(temp.Path, Inputs, TestContext.Current.CancellationToken);
        using var watch = Watching(() => new InputWatch(new HarnessFactory().FileSystem, temp.Path, Inputs, StringComparer.Ordinal, Runtime, reportsEarlierWrites: true, before.Files));

        // Made a while after the original, so a coarse clock that stamps files still tells the two
        // apart; then dated as the original and moved over it.
        await Task.Delay(TimeSpan.FromMilliseconds(50), TestContext.Current.CancellationToken);
        var copy = temp.Combine("config/c.lang.json.copy");
        await File.WriteAllBytesAsync(copy, bytes, TestContext.Current.CancellationToken);
        File.SetLastWriteTimeUtc(copy, written);

        if (File.GetCreationTimeUtc(copy) <= written)
        {
            Assert.Skip("The runtime reads no time of creation here, and gives the file's earliest other time instead.");
        }

        File.Move(copy, path, overwrite: true);
        await WaitForAsync(watch, "config/c.lang.json", TestContext.Current.CancellationToken);

        var after = await fingerprint.TakeAsync(temp.Path, Inputs, TestContext.Current.CancellationToken);

        Assert.Equal(
            before.Files.Single(file => file.Path == "config/c.lang.json").Written,
            after.Files.Single(file => file.Path == "config/c.lang.json").Written);
        Assert.Equal(InputChange.Moved, InputFingerprint.Compare(before, after, watch).Change);
    }

    /// <summary>Only a watch on macOS can be told of a write made before it began.</summary>
    [Theory]
    [InlineData(PlatformId.MacOs, true)]
    [InlineData(PlatformId.Linux, false)]
    [InlineData(PlatformId.Windows, false)]
    public async Task OnlyAWatchOnMacOs_LooksAtWhatItIsToldOfAgainstWhatTheWorkFound(PlatformId platform, bool looks)
    {
        using var temp = new TempDirectory();
        Seed(temp);

        var host = Substitute.For<IHostPlatform>();
        host.Current.Returns(platform);
        host.PathComparison.Returns(new HostPlatform().PathComparison);

        var fingerprint = new InputFingerprint(new HarnessFactory().FileSystem, host, new ScriptedWatchKind());
        var before = await fingerprint.TakeAsync(temp.Path, Inputs, TestContext.Current.CancellationToken);

        using var watch = fingerprint.Watch(temp.Path, Inputs, before);

        Assert.Equal(looks, watch.ReportsEarlierWrites);

        // And looks at it against the readings it was handed: late word of a file standing as it was
        // found counts on macOS for nothing, and elsewhere as every word does.
        watch.Record(temp.Combine("config/c.lang.json"));
        Assert.Equal(looks ? Array.Empty<string>() : ["config/c.lang.json"], watch.Changed);
    }

    /// <summary>
    /// A watch goes as deep as the inputs: a directory holding inputs is watched for its own files only, so a directory
    /// tracked for one placeholder costs one shallow watch - the worktrees root, whose agents' builds overflowed a watch
    /// taken all the way down and voided a main-tree run that only read its own inputs.
    /// </summary>
    [Fact]
    public void AWatch_GoesAsDeepAsTheInputs()
    {
        using var temp = new TempDirectory();
        temp.WriteFile(".worktrees/.gitkeep", string.Empty);
        temp.WriteFile(".worktrees/o1/ag/build/obj.o", "an agent's build");
        temp.WriteFile("src/a/x.cpp", "x");
        temp.WriteFile("src/b/y.cpp", "y");
        temp.WriteFile("README.md", "readme");

        using var watch = new InputWatch(new HarnessFactory().FileSystem, temp.Path, [".worktrees/.gitkeep", "src/a/x.cpp", "src/b/y.cpp", "README.md"], StringComparer.Ordinal, new ScriptedWatchKind());

        Assert.Null(watch.Failure);
        Assert.Equal(
            [
                WatchTarget.Entries(temp.Path),
                WatchTarget.Entries(temp.Combine(".worktrees"), temp.Path),
                WatchTarget.NamesOnly(temp.Combine("src"), temp.Path),
                WatchTarget.Entries(temp.Combine("src", "a"), temp.Path),
                WatchTarget.Entries(temp.Combine("src", "b"), temp.Path),
            ],
            watch.Watched);
    }

    /// <summary>
    /// A watch never goes into what a tree keeps in its slots: a slot tracked for its placeholder alone is watched for its
    /// own entries, and with a real watch a sweep's worker building there, or a leg's copy written there, is never heard,
    /// so the leg's own work is never voided for a copy of it.
    /// </summary>
    [Fact]
    public async Task AWatch_NeverGoesIntoTheCopiesATreeKeepsInItsSlots()
    {
        using var temp = new TempDirectory();
        string[] inputs = [".m/.gitkeep", ".legs/.gitkeep", "src/a.c"];

        foreach (var input in inputs)
        {
            temp.WriteFile(input, string.Empty);
        }

        Directory.CreateDirectory(temp.Combine(".m", "357e24cw-1", "build"));
        Directory.CreateDirectory(temp.Combine(".legs", "357e24c", "build"));

        using (var scripted = new InputWatch(new HarnessFactory().FileSystem, temp.Path, inputs, StringComparer.Ordinal, new ScriptedWatchKind()))
        {
            Assert.Equal(
                [
                    WatchTarget.NamesOnly(temp.Path),
                    WatchTarget.Entries(temp.Combine(".legs"), temp.Path),
                    WatchTarget.Entries(temp.Combine(".m"), temp.Path),
                    WatchTarget.Entries(temp.Combine("src"), temp.Path),
                ],
                scripted.Watched);
        }

        var fingerprint = Create();
        var before = await fingerprint.TakeAsync(temp.Path, inputs, TestContext.Current.CancellationToken);
        var heard = new ConcurrentQueue<string>();

        using var watch = Watching(() => fingerprint.Watch(temp.Path, inputs, before, heard.Enqueue));

        temp.WriteFile(".m/357e24cw-1/build/357e24c/obj.o", "a worker's build");
        temp.WriteFile(".legs/357e24c/build/obj.o", "a leg's copy's build");
        temp.WriteFile("src/a.c", "edited");
        await WaitForAsync(watch, "src/a.c", TestContext.Current.CancellationToken);
        await HeardUpToAsync(temp, "src/last.txt", heard);

        var after = await fingerprint.TakeAsync(temp.Path, inputs, TestContext.Current.CancellationToken);

        // Heard in order: word of either write, had the watch been told of it, came before word of the last file.
        Assert.DoesNotContain(
            heard,
            path => path.StartsWith(".m/357e24cw-1/", StringComparison.Ordinal) || path.StartsWith(".legs/357e24c/", StringComparison.Ordinal));
        Assert.Equal(["src/a.c"], watch.Changed);
        Assert.Equal(InputChange.Moved, InputFingerprint.Compare(before, after, watch).Change);
    }

    /// <summary>
    /// Where the tree's names fold case, a directory above inputs spelt two ways by them is one directory, watched once:
    /// what lies above an input is told by the comparer the inputs are, never by their spelling alone.
    /// </summary>
    [Fact]
    public void ADirectoryTheInputsSpellTwoWays_WhereNamesFoldCase_IsWatchedOnce()
    {
        using var temp = new TempDirectory();
        string[] inputs = ["Src/x/a.cpp", "src/y/b.cpp"];

        foreach (var input in inputs)
        {
            temp.WriteFile(input, "f");
        }

        using var watch = new InputWatch(new HarnessFactory().FileSystem, temp.Path, inputs, StringComparer.OrdinalIgnoreCase, new ScriptedWatchKind());

        Assert.Single(watch.Watched, target => string.Equals(target.Directory, temp.Combine("src"), StringComparison.OrdinalIgnoreCase));
        Assert.Equal(4, watch.Watched.Count);
    }

    /// <summary>
    /// Through a kind that watches a tree through one watch of its root - .NET's watcher, on Windows and macOS - inputs in
    /// forty thousand directories are watched by that one watch, all the way down, and nothing else: no directory is
    /// left out for a number of watches the tool once allowed itself, past which top-level directories were taken whole.
    /// </summary>
    [Fact]
    public void FortyThousandInputDirectories_AreWatched()
    {
        using var temp = new TempDirectory();
        var inputs = Enumerable.Range(0, 40_000).Select(index => $"t{index % 4}/d{index:00000}/f.cpp").ToList();
        var kind = new ScriptedWatchKind(wholeRoot: true);

        using var watch = new InputWatch(new HarnessFactory().FileSystem, temp.Path, inputs, StringComparer.Ordinal, kind);

        Assert.Null(watch.Failure);
        Assert.Equal([WatchTarget.AllTheWayDown(temp.Path)], watch.Watched);

        // What it hears counts where it names an input, however deep, and nowhere else.
        kind.Sink!.Written(temp.Combine("t3", "d39999", "f.cpp"));
        kind.Sink.Written(temp.Combine("build", "f.o"));
        Assert.Equal(["t3/d39999/f.cpp"], watch.Changed);
    }

    /// <summary>
    /// Events lost to an overflow while the watch goes on have every input looked at again against how the work found it:
    /// one written since, one gone and one arrived count, one that stands as found does not, and the span stays answered
    /// for - a build below the root writing faster than a watch of the root is read once made the work unmeasured.
    /// </summary>
    [Fact]
    public async Task AnOverflow_HasEveryInputLookedAtAgain_CountingThoseThatNoLongerStandAsFound()
    {
        using var temp = new TempDirectory();
        string[] inputs = ["kept.txt", "written.txt", "gone.txt", "arrived.txt"];
        var kind = new ScriptedWatchKind(wholeRoot: true);
        var factory = new HarnessFactory();
        var fingerprint = new InputFingerprint(factory.FileSystem, factory.Platform, kind);

        temp.WriteFile("kept.txt", "kept");
        temp.WriteFile("written.txt", "first");
        temp.WriteFile("gone.txt", "gone");

        var before = await fingerprint.TakeAsync(temp.Path, inputs, TestContext.Current.CancellationToken);
        using var watch = fingerprint.Watch(temp.Path, inputs, before);

        temp.WriteFile("written.txt", "written again");
        File.Delete(temp.Combine("gone.txt"));
        temp.WriteFile("arrived.txt", "arrived");

        kind.Sink!.Overflowed("Too many changes at once in directory.");

        Assert.Null(watch.Failure);
        Assert.Equal(["arrived.txt", "gone.txt", "written.txt"], watch.Changed);
    }

    /// <summary>
    /// An overflow that leaves an input with no record of how the work found it - one that could not be read then - leaves
    /// the span unanswered for, saying what overflowed and which input could not be looked at again, never passed over as
    /// standing still.
    /// </summary>
    [Fact]
    public void AnOverflow_WithAnInputThatCannotBeLookedAtAgain_LeavesTheSpanUnansweredFor()
    {
        using var temp = new TempDirectory();
        var kind = new ScriptedWatchKind(wholeRoot: true);

        using var watch = new InputWatch(new HarnessFactory().FileSystem, temp.Path, ["unread.txt"], StringComparer.Ordinal, kind);

        kind.Sink!.Overflowed("Too many changes at once in directory.");

        Assert.Equal("Too many changes at once in directory, and the input 'unread.txt' cannot be looked at again against how the work found it", watch.Failure);
        Assert.Empty(watch.Changed);
    }

    /// <summary>
    /// With macOS's own watch, an input whose mode is changed while the work runs, and one a hard link is made of, as a
    /// build makes a script runnable or links an input into its output, leave the span as they always did: its change time
    /// is another, and the watch told of it or the look says its mode or its links are. Red where a change time alone leaves
    /// the span unanswered for, or only word of a write excuses it: macOS tells of none of a file a link is made of.
    /// </summary>
    /// <param name="linked">Whether a hard link is made of it, rather than its mode changed.</param>
    /// <param name="last">Whether that is the last the work does, its end weighed at once, rather than word of it waited for.</param>
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task OnMacOs_AnInputMadeRunnableOrLinkedInTheRun_LeavesTheSpanAsItWas(bool linked, bool last)
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "Only a watch on macOS is held to what it told nothing of.");

        using var temp = new TempDirectory();
        Seed(temp);
        temp.WriteFile("out/kept.txt", "kept");
        var path = temp.Combine("config", "c.lang.json");
        var fingerprint = Create();
        var before = await fingerprint.TakeAsync(temp.Path, Inputs, TestContext.Current.CancellationToken);

        // So that what is told of is what is done below.
        await WordOfTheSeedingGoneByAsync(temp);

        var heard = new ConcurrentQueue<string>();
        using var watch = Watching(() => fingerprint.Watch(temp.Path, Inputs, before, heard.Enqueue));

        if (linked)
        {
            TestLinks.FileLink(temp.Combine("out", "c.lang.json"), path);
        }
        else if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(path, File.GetUnixFileMode(path) | UnixFileMode.UserExecute);
        }

        if (!last)
        {
            // Written after it, and heard after it.
            temp.WriteFile("corpus/notes.txt", "beside an input");
            await TestWaits.UntilAsync(() => heard.Contains("corpus/notes.txt"), TestContext.Current.CancellationToken, seen: () => string.Join(", ", heard));
        }

        var comparison = InputFingerprint.Compare(before, await fingerprint.TakeAsync(temp.Path, Inputs, TestContext.Current.CancellationToken), watch);

        Assert.Equal((InputChange.Unchanged, string.Empty), (comparison.Change, comparison.Detail));
    }

    /// <summary>
    /// With macOS's own watch, an input written while the work runs counts though it was also linked or made runnable, and
    /// though its old bytes and its old time were put back with that: its mode or its links excuse no write the watch heard of.
    /// </summary>
    /// <param name="linked">Whether a hard link is made of it, its bytes restored alone; else its old time is put back too, and it is made runnable.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OnMacOs_AnInputWrittenAndMadeRunnableOrLinkedInTheRun_StillCounts(bool linked)
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "Only a watch on macOS is held to what it told nothing of.");

        using var temp = new TempDirectory();
        Seed(temp);
        temp.WriteFile("out/kept.txt", "kept");
        var path = temp.Combine("config", "c.lang.json");
        var (bytes, written) = (await File.ReadAllBytesAsync(path, TestContext.Current.CancellationToken), File.GetLastWriteTimeUtc(path));
        var fingerprint = Create();
        var before = await fingerprint.TakeAsync(temp.Path, Inputs, TestContext.Current.CancellationToken);
        using var watch = Watching(() => fingerprint.Watch(temp.Path, Inputs, before));

        await File.WriteAllTextAsync(path, "another", TestContext.Current.CancellationToken);

        if (linked)
        {
            // Not waited for: its other time of last write tells it, heard or not.
            await File.WriteAllBytesAsync(path, bytes, TestContext.Current.CancellationToken);
            TestLinks.FileLink(temp.Combine("out", "c.lang.json"), path);
        }
        else if (!OperatingSystem.IsWindows())
        {
            await WaitForAsync(watch, "config/c.lang.json", TestContext.Current.CancellationToken);
            await File.WriteAllBytesAsync(path, bytes, TestContext.Current.CancellationToken);
            File.SetLastWriteTimeUtc(path, written);
            File.SetUnixFileMode(path, File.GetUnixFileMode(path) | UnixFileMode.UserExecute);
        }

        var comparison = InputFingerprint.Compare(before, await fingerprint.TakeAsync(temp.Path, Inputs, TestContext.Current.CancellationToken), watch);

        Assert.Equal((InputChange.Moved, "1 input changed: config/c.lang.json"), (comparison.Change, comparison.Detail));
    }

    /// <summary>
    /// With macOS's own watch, an input that another took the place of for a moment, by renames alone, and that is linked then, is
    /// never believed to have held still: the watch tells its name, and its links excuse none of it.
    /// </summary>
    [Fact]
    public async Task OnMacOs_AnInputSwappedByRenamesAndThenLinked_IsNeverBelieved()
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "Only a watch on macOS is held to what it told nothing of.");

        using var temp = new TempDirectory();
        Seed(temp);
        temp.WriteFile("out/kept.txt", "kept");
        temp.WriteFile("corpus/other.json", "another");
        var (path, other, aside) = (temp.Combine("config", "c.lang.json"), temp.Combine("corpus", "other.json"), temp.Combine("corpus", "aside.json"));
        var fingerprint = Create();
        var before = await fingerprint.TakeAsync(temp.Path, Inputs, TestContext.Current.CancellationToken);
        var heard = new ConcurrentQueue<string>();
        using var watch = Watching(() => fingerprint.Watch(temp.Path, Inputs, before, heard.Enqueue));

        File.Move(path, aside);
        File.Move(other, path);
        File.Move(path, other);
        File.Move(aside, path);

        // Written after them, and heard after them.
        temp.WriteFile("corpus/notes.txt", "beside an input");
        await TestWaits.UntilAsync(() => heard.Contains("corpus/notes.txt"), TestContext.Current.CancellationToken, seen: () => string.Join(", ", heard));
        await HeardUpToAsync(temp, "config/last.txt", heard);
        TestLinks.FileLink(temp.Combine("out", "c.lang.json"), path);

        var comparison = InputFingerprint.Compare(before, await fingerprint.TakeAsync(temp.Path, Inputs, TestContext.Current.CancellationToken), watch);

        // Counted where a look met the other in its place, in doubt where each came once it was back.
        Assert.NotEqual(InputChange.Unchanged, comparison.Change);
    }

    /// <summary>
    /// With a real watch, a write below a directory only a placeholder of it is tracked in is never heard - an agent's build
    /// below the worktrees root - while a write beside the placeholder is, and an edit of the placeholder made and undone is
    /// still caught.
    /// </summary>
    [Fact]
    public async Task AWriteBelowAnUntrackedSubtree_IsNotHeard_WhileAnEditOfTheTrackedFileIsCaught()
    {
        using var temp = new TempDirectory();
        temp.WriteFile(".worktrees/.gitkeep", string.Empty);
        Directory.CreateDirectory(temp.Combine(".worktrees", "o1", "ag", "build"));
        string[] inputs = [".worktrees/.gitkeep"];
        var fingerprint = Create();
        var before = await fingerprint.TakeAsync(temp.Path, inputs, TestContext.Current.CancellationToken);

        var heard = new ConcurrentQueue<string>();

        using var watch = Watching(() => fingerprint.Watch(temp.Path, inputs, before, heard.Enqueue));

        temp.WriteFile(".worktrees/o1/ag/build/obj.o", "an agent's build");
        temp.WriteFile(".worktrees/notes.txt", "beside the placeholder");
        temp.WriteFile(".worktrees/.gitkeep", "edited");
        await WaitForAsync(watch, ".worktrees/.gitkeep", TestContext.Current.CancellationToken);
        await HeardUpToAsync(temp, ".worktrees/last.txt", heard);
        await File.WriteAllTextAsync(temp.Combine(".worktrees", ".gitkeep"), string.Empty, TestContext.Current.CancellationToken);

        var after = await fingerprint.TakeAsync(temp.Path, inputs, TestContext.Current.CancellationToken);

        // Heard in order: word of either write, had the watch been told of it, came before word of the last file. On
        // macOS a watch is sometimes told of what was made just before it began (InputWatch.ReportsEarlierWrites): the
        // directory beside the placeholder is such, no input is in it, and its name is none of the write's below it.
        Assert.Equal(
            [".worktrees/last.txt", ".worktrees/notes.txt"],
            heard.Distinct(StringComparer.Ordinal).Where(path => !OperatingSystem.IsMacOS() || path != ".worktrees/o1").Order(StringComparer.Ordinal));
        Assert.Equal([".worktrees/.gitkeep"], watch.Changed);
        Assert.Equal(InputChange.Moved, InputFingerprint.Compare(before, after, watch).Change);
    }

    /// <summary>
    /// With a real watch, inputs that lie only deep in the tree - no input above them - count every one of them where the
    /// directory they are in, or a directory above it, is moved aside and put back while the work runs.
    /// </summary>
    [Theory]
    [InlineData("tests/unit")]
    [InlineData("tests")]
    public async Task ADirectoryAboveDeepInputsMovedAsideAndPutBack_CountsThem_ThoughNoInputLiesAboveThem(string moved)
    {
        Assert.SkipWhen(
            OperatingSystem.IsWindows() && moved != "tests/unit",
            "Windows refuses to rename a directory while a handle is open below it - the watch's own, on the directory of "
            + "inputs - so there a directory above a watched one cannot move while the work runs.");

        using var temp = new TempDirectory();
        string[] inputs = ["tests/unit/a.cpp", "tests/unit/b.cpp"];

        foreach (var input in inputs)
        {
            temp.WriteFile(input, input);
        }

        var fingerprint = Create();
        var before = await fingerprint.TakeAsync(temp.Path, inputs, TestContext.Current.CancellationToken);
        using var watch = Watching(() => fingerprint.Watch(temp.Path, inputs, before));
        var path = temp.Combine(moved.Split('/'));

        Directory.Move(path, path + ".aside");

        // Each of them, not one for both: on macOS word of the one's making, told late, counts that one alone while it is aside.
        foreach (var input in inputs)
        {
            await WaitForAsync(watch, input, TestContext.Current.CancellationToken);
        }

        Directory.Move(path + ".aside", path);

        var after = await fingerprint.TakeAsync(temp.Path, inputs, TestContext.Current.CancellationToken);

        Assert.Equal(InputChange.Unchanged, InputFingerprint.Compare(before, after).Change);
        Assert.Equal(inputs, InputFingerprint.Compare(before, after, watch).Changed);
    }

    /// <summary>
    /// An input that is a link whose walk meets a place it cannot see past is raised as its times are read, naming the
    /// place: never read without its times, nor recorded as an input that could not be read.
    /// </summary>
    [Fact]
    public async Task AnInputThatLeadsUntoldPastAPlace_IsRaisedAsItIsRead_NeverReadWithoutItsTimes()
    {
        using var temp = new TempDirectory();
        Seed(temp);
        var factory = new HarnessFactory();
        var input = temp.Combine("corpus", "sample.txt");
        var untold = new UntoldPast(new BecomesALink(factory.FileSystem, input) { Linked = true }, input);
        var fingerprint = new InputFingerprint(untold, factory.Platform, factory.Output);

        var raised = await Assert.ThrowsAsync<UntoldPathException>(() => fingerprint.TakeAsync(temp.Path, Inputs, TestContext.Current.CancellationToken));

        Assert.Same(Assert.Single(untold.Raised), raised);
        Assert.Equal(untold.Message(Path.Combine(temp.Path, "corpus/sample.txt")), raised.Message);
    }

    /// <summary>
    /// Where an input that is a link leads cannot be told past a place, the watch is not made, naming the place: never left
    /// unwatched there while the work runs.
    /// </summary>
    [Fact]
    public async Task AWatchOfALinkThatLeadsUntoldPastAPlace_IsNotMade_NamingThePlace()
    {
        using var temp = new TempDirectory();
        Seed(temp);
        var factory = new HarnessFactory();
        var input = temp.Combine("corpus", "sample.txt");
        var before = await Create().TakeAsync(temp.Path, Inputs, TestContext.Current.CancellationToken);
        var untold = new UntoldPast(new BecomesALink(factory.FileSystem, input) { Linked = true }, input);
        var kind = new ScriptedWatchKind();

        var raised = Assert.Throws<UntoldPathException>(() => new InputFingerprint(untold, factory.Platform, kind).Watch(temp.Path, Inputs, before));

        Assert.Same(Assert.Single(untold.Raised), raised);
        Assert.Equal(untold.Place, raised.Place);
        Assert.Equal(0, kind.Starts);
    }

    /// <summary>
    /// An input that becomes a link while the work runs, leading past a place the walk cannot see past, is kept as the
    /// watch is told of it and looks at it again, and raised where what the watch saw is read, naming the place: never a
    /// change alone.
    /// </summary>
    [Fact]
    public async Task AnInputLookedAtAgainAsTheWatchIsToldOfIt_ThatLeadsUntoldPastAPlace_IsRaisedWhereTheWatchIsRead()
    {
        using var temp = new TempDirectory();
        Seed(temp);
        var factory = new HarnessFactory();
        var input = temp.Combine("corpus", "sample.txt");
        var before = await Create().TakeAsync(temp.Path, Inputs, TestContext.Current.CancellationToken);
        var linked = new BecomesALink(factory.FileSystem, input);
        var untold = new UntoldPast(linked, input);
        using var watch = new InputWatch(untold, temp.Path, Inputs, StringComparer.Ordinal, new ScriptedWatchKind(), reportsEarlierWrites: true, before.Files);

        linked.Linked = true;
        watch.Record(input);

        var kept = watch.Untold;

        Assert.Same(Assert.Single(untold.Raised), kept);
        Assert.Same(kept, Assert.Throws<UntoldPathException>(() => InputFingerprint.Compare(before, before, watch)));
    }

    /// <summary>
    /// An input that becomes a link while the work runs, leading past a place the walk cannot see past, is kept as an
    /// overflow has it looked at again, and raised where what the watch saw is read, naming the place: never a span left
    /// unanswered for alone.
    /// </summary>
    [Fact]
    public async Task AnInputLookedAtAgainAfterAnOverflow_ThatLeadsUntoldPastAPlace_IsRaisedWhereTheWatchIsRead()
    {
        using var temp = new TempDirectory();
        Seed(temp);
        var factory = new HarnessFactory();
        var input = temp.Combine("corpus", "sample.txt");
        var before = await Create().TakeAsync(temp.Path, Inputs, TestContext.Current.CancellationToken);
        var linked = new BecomesALink(factory.FileSystem, input);
        var untold = new UntoldPast(linked, input);
        var kind = new ScriptedWatchKind(wholeRoot: true);
        using var watch = new InputWatch(untold, temp.Path, Inputs, StringComparer.Ordinal, kind, found: before.Files);

        linked.Linked = true;
        kind.Sink!.Overflowed("Too many changes at once in directory.");

        // Looked at as what the watch saw is asked, and once.
        var kept = watch.Untold;

        Assert.Same(Assert.Single(untold.Raised), kept);
        Assert.Same(kept, Assert.Throws<UntoldPathException>(() => InputFingerprint.Compare(before, before, watch)));
    }

    /// <summary>A disk on which one file is said to be a link once <see cref="Linked"/> is set: by its standing and its kind.</summary>
    private sealed class BecomesALink(IFileSystem inner, string file) : PassThroughFileSystem(inner)
    {
        /// <summary>Whether the file is said to be a link now.</summary>
        public bool Linked { get; set; }

        public override FileStanding? StandingOf(string path)
            => Is(path) && base.StandingOf(path) is { } standing ? standing with { Link = true } : base.StandingOf(path);

        public override PathKind KindOf(string path) => Is(path) ? PathKind.Link : base.KindOf(path);

        private bool Is(string path) => Linked && string.Equals(Path.GetFullPath(path), Path.GetFullPath(file), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The runtime's own watcher, which the tests of a real watch run under.</summary>
    private static readonly FileSystemWatcherKind Runtime = new();

    private static InputFingerprint Create()
    {
        var factory = new HarnessFactory();
        return new InputFingerprint(factory.FileSystem, factory.Platform, factory.Output);
    }

    /// <summary>
    /// The watch a test of a real one runs under, or the test skipped where this machine cannot watch the tree: a
    /// machine that cannot refuses the watch, and what these pin is what a watch that started sees.
    /// </summary>
    private static InputWatch Watching(Func<InputWatch> start)
    {
        try
        {
            return start();
        }
        catch (InputsUnwatchedException ex)
        {
            Assert.Skip($"This machine cannot watch the tree: {ex.Why}");
            throw;
        }
    }

    private static void Seed(TempDirectory temp)
    {
        temp.WriteFile("config/c.lang.json", "{\"original\": true}");
        temp.WriteFile("corpus/sample.txt", "sample");
    }

    /// <summary>
    /// Waits until the watch has told of all that was done so far: by word of <paramref name="last"/>, written now. Never by
    /// word of a file that was there before the watch began: on macOS that can be word of its making, told late
    /// (<see cref="InputWatch.ReportsEarlierWrites"/>), which says nothing of what was done since.
    /// </summary>
    /// <param name="temp">The tree.</param>
    /// <param name="last">A file nothing made yet, beside an input.</param>
    /// <param name="heard">What the watch told of beside its inputs.</param>
    private static async Task HeardUpToAsync(TempDirectory temp, string last, ConcurrentQueue<string> heard)
    {
        Assert.False(File.Exists(temp.Combine(last.Split('/'))), $"'{last}' was there before.");
        temp.WriteFile(last, "written last");
        await TestWaits.UntilAsync(() => heard.Contains(last), TestContext.Current.CancellationToken, seen: () => $"The watch never told of '{last}'. It told of: {string.Join(", ", heard)}");
    }

    /// <summary>
    /// Waits until macOS has told of all that was written to the tree so far, by a watch of its own that hears of a file
    /// written after it: a watch that begins then is told of nothing earlier.
    /// </summary>
    /// <param name="temp">The tree.</param>
    private static async Task WordOfTheSeedingGoneByAsync(TempDirectory temp)
    {
        var sink = new RecordingWatchSink();
        using var watching = new FileSystemWatcherKind(fsEvents: true).Start([WatchTarget.AllTheWayDown(temp.Path)], sink);

        await sink.WaitForAsync(RecordingWatchSink.WasNamed, temp.WriteFile("seeded.txt", "after the seeding"), TestContext.Current.CancellationToken);
    }

    /// <summary>
    /// Waits for the watch to notice <paramref name="path"/>. File system notifications are
    /// delivered by the operating system when it gets to them, so the wait is generous and its
    /// failure is a real one: an edit that was never noticed is the failure this exists to catch.
    /// </summary>
    private static Task WaitForAsync(InputWatch watch, string path, CancellationToken cancellationToken)
        => TestWaits.UntilAsync(() => watch.Changed.Contains(path), cancellationToken, seen: () => $"The watch never noticed '{path}' changing.");
}
