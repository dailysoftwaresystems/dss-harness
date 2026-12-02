using System.Text;
using DssHarness.Core.Configuration;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Processes;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;

namespace DssHarness.Tests;

/// <summary>
/// Both sides of each file a work item changed itself, over a real repository: kept byte for byte with each record and
/// before it, each content once, and given by the one call that tells what the item changed - so its change can be taken
/// out of a tree and everyone else's left there.
/// </summary>
public sealed class ItemSidesTests
{
    /// <summary>How the kit's files are checked out, whatever this machine's git is set to: one with carriage returns git stores without.</summary>
    private const string Attributes = "*.txt text eol=lf\n*.sh text eol=lf\ncrlf.txt text eol=crlf\n*.bin binary\n";

    /// <summary>A file of twelve lines (<see cref="AgentFoldMergeTests.Text"/>).</summary>
    private const string Both = "both.txt";

    private const string Why = "as the change made it, the content kept of it ";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>
    /// Each side is the file as the trees held it, byte for byte - with carriage returns though git stores none, with no
    /// newline at its end, not text, one that can be run, and no file where one was added or removed - and the same before
    /// its fold and after it, when the main tree holds each as the agent made it.
    /// </summary>
    [Fact]
    public async Task BothSidesOfEachFile_AreByteForByte_BeforeItsFoldAndAfter()
    {
        using var temp = new TempDirectory();
        var (kit, items) = await ReadyAsync(temp);
        var mine = await items.AgentAsync(ItemSteps.One, "a1");
        OrchestrationKit.Write(mine, "added.txt", "new");
        File.Delete(Path.Combine(mine, "b.txt"));
        OrchestrationKit.Write(mine, "crlf.txt", "one\r\nTWO\r\n");
        File.WriteAllBytes(Path.Combine(mine, "data.bin"), [0, 1, 3, 255, 0]);
        OrchestrationKit.Write(mine, "open.txt", "one\nTWO");
        OrchestrationKit.Write(mine, "run.sh", "echo two\n");
        var run = MakeRunnable(Path.Combine(mine, "run.sh"));
        (string, string?, string?)[] sides =
        [
            ("added.txt", null, "file new"),
            ("b.txt", "file two\n", null),
            ("crlf.txt", "file one\r\ntwo\r\n", "file one\r\nTWO\r\n"),
            ("data.bin", "file \0\u0001\u0002\u00FF", "file \0\u0001\u0003\u00FF\0"),
            ("open.txt", "file one\ntwo", "file one\nTWO"),
            ("run.sh", "file echo one\n", $"{run} echo two\n"),
        ];

        Assert.Equal("one\ntwo\n", Encoding.UTF8.GetString(Assert.Single(await kit.Harness.GitClient.ReadBlobsAsync(kit.Main, ["HEAD:crlf.txt"], Token))!));
        Assert.Equal(sides.Select(side => (side.Item1, side.Item2, side.Item3, (string?)null)), await SidesAsync(items, ItemSteps.One));

        await items.FoldAsync($"{ItemSteps.One}.fold", "a1");

        Assert.Equal(sides.Select(side => (side.Item1, side.Item2, side.Item3, (string?)"f1")), await SidesAsync(items, ItemSteps.One));
        var folded = await items.ChangesAsync(ItemSteps.One, sides: true);
        Assert.Equal([new ItemDoubt(null, "what reached what it took out could not be told: the run has no codebase graph", "f1")], folded.Doubts);
        Assert.All(folded.Sides, side => Assert.Equal((true, false, false, "a1"), (side.OwnerKnown, side.Partly, side.Rows, side.Agent)));
        Assert.All(folded.Sides, side => Assert.Equal(side.After is { } after ? File.ReadAllBytes(after.File) : null, Held(kit.Main, side.Path)));
    }

    /// <summary>
    /// Each content is kept once, whichever sides of whichever files and folds name it, and one that is kept already is
    /// not written again by a later fold.
    /// </summary>
    [Fact]
    public async Task AContentTwoFoldsName_IsKeptOnce_AndNeverWrittenAgain()
    {
        using var temp = new TempDirectory();
        var (kit, items) = await ReadyAsync(temp);
        var mine = await items.AgentAsync(ItemSteps.One, "a1");
        var longAgo = new DateTime(2001, 2, 3, 4, 5, 6, DateTimeKind.Utc);
        string[] contents = [.. new[] { Digest("one\n"), Digest("two\n") }.Order(StringComparer.Ordinal)];

        // What the main tree's b.txt holds too.
        OrchestrationKit.Write(mine, "a.txt", "two\n");
        await items.FoldAsync($"{ItemSteps.One}.fold", "a1");

        foreach (var content in contents)
        {
            File.SetLastWriteTimeUtc(kit.Layout.OwnContentFile(content), longAgo);
        }

        OrchestrationKit.Write(mine, "a.txt", "one\n");
        File.Delete(Path.Combine(mine, "b.txt"));
        await items.FoldAsync($"{ItemSteps.One}.refold", "a1");

        Assert.Equal(
            [
                ("a.txt", "file one\n", "file two\n", "f1"),
                ("a.txt", "file two\n", "file one\n", "f2"),
                ("b.txt", "file two\n", null, "f2"),
            ],
            await SidesAsync(items, ItemSteps.One));
        Assert.Equal(contents, Contents(kit));
        Assert.All(contents, content => Assert.Equal(longAgo, File.GetLastWriteTimeUtc(kit.Layout.OwnContentFile(content))));
    }

    /// <summary>
    /// A fold that merged gives the agent's own side and the one both trees held, never the merged file: merged back from
    /// them, the main tree's file keeps what the other item did, and what the main tree did since.
    /// </summary>
    [Fact]
    public async Task AMergedFold_GivesTheAgentsSideAndTheCommonOne_SoTakingItOutLeavesEveryoneElses()
    {
        using var temp = new TempDirectory();
        var (kit, items) = await ReadyAsync(temp);
        var mine = await items.AgentAsync(ItemSteps.One, "a1");
        var theirs = await items.AgentAsync(ItemSteps.Two, "a2");
        OrchestrationKit.Write(theirs, Both, AgentFoldMergeTests.Text((6, "THEIRS 6")));
        OrchestrationKit.Write(mine, Both, AgentFoldMergeTests.Text((2, "MINE 2")));
        await items.FoldAsync($"{ItemSteps.Two}.fold", "a2");
        await items.FoldAsync($"{ItemSteps.One}.fold", "a1", new FlowAllow([], null, [], new FlowList([Both], null), []));
        Assert.Equal(AgentFoldMergeTests.Text((2, "MINE 2"), (6, "THEIRS 6")), OrchestrationKit.Read(kit.Main, Both));
        OrchestrationKit.Write(kit.Main, Both, AgentFoldMergeTests.Text((2, "MINE 2"), (6, "THEIRS 6"), (11, "SINCE 11")));

        var sides = Assert.Single((await items.ChangesAsync(ItemSteps.One, sides: true)).Sides);
        var without = await kit.Harness.GitClient.MergeAsync(
            kit.Main,
            Both,
            [new GitContent.File(sides.After!.File), new GitContent.File(Path.Combine(kit.Main, Both)), new GitContent.File(sides.Before!.File)],
            new GitMergeNames("the tree", "with the change", "without it"),
            Token);

        Assert.Equal(("f2", true), (sides.Fold, sides.OwnerKnown));
        Assert.Equal((AgentFoldMergeTests.Text(), AgentFoldMergeTests.Text((2, "MINE 2"))), (File.ReadAllText(sides.Before!.File), File.ReadAllText(sides.After!.File)));
        Assert.Equal(
            AgentFoldMergeTests.Text((6, "THEIRS 6"), (11, "SINCE 11")),
            Encoding.UTF8.GetString(Assert.Single(await kit.Harness.GitClient.ReadBlobsAsync(kit.Main, [without.Blob!], Token))!));

        Assert.Contains(
            "from the newest to the oldest, a file that holds what the change made is put back as it was before it; one that already is needs nothing; and one "
                + "others changed too is merged three ways (`IGitClient.MergeAsync`) from what the change made, the copy's file on one side and what was there "
                + "before the change on the other.",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// The sides of a change the main tree holds some of alike are nobody's known, before its fold and after, though the
    /// agent changed more of the file itself: taking them out would take the other item's edit with them. That item folded
    /// it first, so its own are its own all along.
    /// </summary>
    [Fact]
    public async Task TheSidesOfAChangeTheMainTreeHoldsSomeOfAlike_AreNobodysKnown()
    {
        using var temp = new TempDirectory();
        var (kit, items) = await ReadyAsync(temp);
        var mine = await items.AgentAsync(ItemSteps.One, "a1");
        var theirs = await items.AgentAsync(ItemSteps.Two, "a2");
        OrchestrationKit.Write(theirs, Both, AgentFoldMergeTests.Text((6, "THE SAME 6")));
        OrchestrationKit.Write(mine, Both, AgentFoldMergeTests.Text((2, "MINE 2"), (6, "THE SAME 6")));
        await items.FoldAsync($"{ItemSteps.Two}.fold", "a2");

        async Task<IEnumerable<(string? Fold, bool OwnerKnown)>> KnownAsync(string item)
            => (await items.ChangesAsync(item, sides: true)).Sides.Select(sides => (sides.Fold, sides.OwnerKnown));

        Assert.Equal([(null, false)], await KnownAsync(ItemSteps.One));

        await items.FoldAsync($"{ItemSteps.One}.fold", "a1", new FlowAllow([], null, [], new FlowList([Both], null), []));

        Assert.Equal([("f2", false)], await KnownAsync(ItemSteps.One));
        Assert.Equal([("f1", true)], await KnownAsync(ItemSteps.Two));
        Assert.Contains(
            "what the agent changed between two of them stands apart only where the main tree holds that place as it was, and nowhere a line the agent made new there.",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// The sides of a change nothing else tells, of a file made no text, say whose it is all the same: the item's where its
    /// steps alone worked in its agent, and nobody's known once another item's step does.
    /// </summary>
    [Fact]
    public async Task TheSidesOfAChangeNothingElseTells_SayWhoseItIsAllTheSame()
    {
        using var temp = new TempDirectory();
        var (_, items) = await ReadyAsync(temp);
        File.WriteAllBytes(Path.Combine(await items.AgentAsync(ItemSteps.One, "a1"), "a.txt"), [0, 1]);

        async Task<bool> KnownAsync()
        {
            var changes = await items.ChangesAsync(ItemSteps.One, sides: true);

            Assert.Equal((0, 0), (changes.Declarations.Count, changes.Files.Count));
            Assert.Equal("a.txt", Assert.Single(changes.Doubts).Path);
            return Assert.Single(changes.Sides).OwnerKnown;
        }

        Assert.True(await KnownAsync());

        items.Record(ItemSteps.Working($"{ItemSteps.Two}.review", "a1"));

        Assert.False(await KnownAsync());
    }

    /// <summary>
    /// Where the main tree moved on a file too, the sides are its item's known only where every piece of the change is
    /// proved to stand apart from what the main tree made of the file: an edit with an unchanged line between it and each of
    /// the main tree's is. Nothing is proved of an edit on top of the main tree's or beside it, where the main tree moved
    /// what it changed, of one both made, whatever else either changed - though they conflict there - of a line both added,
    /// wherever each did, of bytes that are no text, of a file both trees added, or of one the agent took out or the main
    /// tree did. What is told of the file itself is the item's where one piece at least stands apart.
    /// </summary>
    [Fact]
    public async Task TheSidesOfAChangeBesideTheMainTreesOwn_AreKnownOnlyWhereEveryPieceStandsApart()
    {
        using var temp = new TempDirectory();
        var (kit, items) = await ReadyAsync(temp);
        (string Path, (int, string)[]? Mine, (int, string)[]? Theirs, bool Sides, bool File)[] edits =
        [
            ("edits/apart.txt", [(2, "MINE 2"), (10, "MINE 10")], [(6, "THEIRS 6")], true, true),
            ("edits/beside.txt", [(2, "MINE 2")], [(3, "THEIRS 3")], false, false),
            ("edits/conflicting.txt", [(6, "THE SAME 6"), (10, "MINE 10")], [(6, "THE SAME 6"), (10, "THEIRS 10")], false, false),
            ("edits/moved.txt", [(2, "MINE 2")], [(2, "line 3"), (3, "line 2")], false, false),
            ("edits/over.txt", [(6, "MINE 6")], [(6, "THEIRS 6")], false, false),
            ("edits/shared.txt", [(2, "MINE 2"), (6, "THE SAME 6")], [(6, "THE SAME 6")], false, true),
            ("edits/taken-out-there.txt", [(6, "MINE 6")], null, false, false),
            ("edits/taken-out.txt", null, [(6, "THEIRS 6")], false, true),
            ("edits/twice.txt", [(2, "line 2\nADDED")], [(10, "line 10\nADDED")], false, false),
        ];

        foreach (var (path, _, _, _, _) in edits)
        {
            OrchestrationKit.Write(kit.Main, path, AgentFoldMergeTests.Text());
        }

        await kit.Harness.CommitAllAsync(kit.Main, "files two will change", Token);
        var mine = await items.AgentAsync(ItemSteps.One, "a1");

        foreach (var (path, own, theirs, _, _) in edits)
        {
            Make(mine, path, own);
            Make(kit.Main, path, theirs);
        }

        OrchestrationKit.Write(mine, "a.txt", "mine\n");
        OrchestrationKit.Write(mine, "added.txt", "mine\n");
        OrchestrationKit.Write(kit.Main, "added.txt", "theirs\n");
        OrchestrationKit.Write(mine, "b.txt", "the same\n");
        OrchestrationKit.Write(kit.Main, "b.txt", "the same\n");
        File.WriteAllBytes(Path.Combine(mine, "data.bin"), [0, 1, 10, 2, 10, 3, 255]);
        File.WriteAllBytes(Path.Combine(kit.Main, "data.bin"), [0, 1, 2, 255, 10, 4]);

        var changes = await items.ChangesAsync(ItemSteps.One, sides: true);

        Assert.Empty(changes.Doubts);
        Assert.Equal(
            [("a.txt", true), ("added.txt", false), ("b.txt", false), ("data.bin", false), .. edits.Select(edit => (edit.Path, edit.Sides))],
            changes.Sides.Select(sides => (sides.Path, sides.OwnerKnown)).OrderBy(sides => sides.Path, StringComparer.Ordinal));
        Assert.Equal(
            [("a.txt", true), ("added.txt", false), ("b.txt", false), ("data.bin", false), .. edits.Select(edit => (edit.Path, edit.File))],
            changes.Files.Select(file => (file.Path, file.OwnerKnown)).OrderBy(file => file.Path, StringComparer.Ordinal));

        static void Make(string tree, string path, (int, string)[]? edited)
        {
            if (edited is null)
            {
                File.Delete(Path.Combine(tree, path));
            }
            else
            {
                OrchestrationKit.Write(tree, path, AgentFoldMergeTests.Text(edited));
            }
        }
    }

    /// <summary>
    /// A file is held to the main tree's byte for byte, as each was weighed, so one git stores with the carriage returns
    /// <c>core.autocrlf</c> would take out of a new one is proved apart as any other is.
    /// </summary>
    [Fact]
    public async Task TheSidesOfAFileStoredWithCarriageReturns_AreHeldByteForByte()
    {
        using var temp = new TempDirectory();
        var (kit, items) = await ReadyAsync(temp);
        OrchestrationKit.Write(kit.Main, "stored.crlf", Returned());
        await kit.GitAsync(kit.Main, "-c", "core.autocrlf=false", "add", "stored.crlf");
        await kit.GitAsync(kit.Main, "commit", "--quiet", "-m", "carriage returns git stores");
        await kit.GitAsync(kit.Main, "config", "core.autocrlf", "true");
        Assert.Equal(Returned(), Encoding.UTF8.GetString(Assert.Single(await kit.Harness.GitClient.ReadBlobsAsync(kit.Main, ["HEAD:stored.crlf"], Token))!));
        var mine = await items.AgentAsync(ItemSteps.One, "a1");
        OrchestrationKit.Write(mine, "stored.crlf", Returned((2, "MINE 2")));
        OrchestrationKit.Write(kit.Main, "stored.crlf", Returned((6, "THEIRS 6")));

        var sides = Assert.Single((await items.ChangesAsync(ItemSteps.One, sides: true)).Sides);

        Assert.Equal(("stored.crlf", true), (sides.Path, sides.OwnerKnown));
        Assert.Equal((Returned(), Returned((2, "MINE 2"))), (File.ReadAllText(sides.Before!.File), File.ReadAllText(sides.After!.File)));

        static string Returned(params (int, string)[] edited) => AgentFoldMergeTests.Text(edited).Replace("\n", "\r\n", StringComparison.Ordinal);
    }

    /// <summary>
    /// What the main tree holds is proved nothing of where it is no longer what was weighed, though what it holds now would
    /// prove the whole change the item's own: of the change nothing is said to be known, and its sides are kept.
    /// </summary>
    [Fact]
    public async Task AMainTreeFileThatMovedSinceItWasWeighed_ProvesNothing()
    {
        using var temp = new TempDirectory();
        var (kit, items) = await ReadyAsync(temp);
        var mine = await items.AgentAsync(ItemSteps.One, "a1");
        OrchestrationKit.Write(mine, Both, AgentFoldMergeTests.Text((2, "MINE 2")));
        OrchestrationKit.Write(kit.Main, Both, AgentFoldMergeTests.Text((2, "MINE 2"), (6, "THEIRS 6")));
        var context = await kit.Harness.ContextLoader.LoadAsync(kit.Main, Token);
        var planned = (await kit.Harness.AgentService.FoldAsync(
            new FoldAgentRequest(kit.Main, OrchestrationKit.Orchestrator, "a1", new FoldAllowances(), Apply: false) { ByRun = true },
            Token)).Facts!.Planned!;
        OrchestrationKit.Write(kit.Main, Both, AgentFoldMergeTests.Text((6, "THEIRS 6")));

        var told = await kit.Harness.ItemChanges.TellAsync(items.Place(), context, $"{ItemSteps.One}.fold", "a1", planned, Token);

        Assert.Equal([(Both, (bool?)true)], told.Sides.Select(sides => (sides.Path, sides.OwnerUnknown)));
        Assert.Equal([(Both, (bool?)true)], told.Files.Select(file => (file.Path, file.OwnerUnknown)));
        Assert.Empty(told.Doubts);
    }

    /// <summary>Whether a file can be run is a piece of its change of its own: nobody's known where the main tree made that change of it too, and else the item's.</summary>
    [Fact]
    public async Task WhetherAFileCanBeRun_IsAPieceOfItsChange()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows keeps no such bit: what runs there is decided by a file's name.");
        using var temp = new TempDirectory();
        var (kit, items) = await ReadyAsync(temp);
        OrchestrationKit.Write(kit.Main, "too.sh", "echo one\n");
        await kit.Harness.CommitAllAsync(kit.Main, "another to run", Token);
        var mine = await items.AgentAsync(ItemSteps.One, "a1");
        _ = MakeRunnable(Path.Combine(mine, "run.sh"));
        _ = MakeRunnable(Path.Combine(mine, "too.sh"));
        _ = MakeRunnable(Path.Combine(kit.Main, "run.sh"));
        OrchestrationKit.Write(kit.Main, "run.sh", "echo two\n");
        OrchestrationKit.Write(kit.Main, "too.sh", "echo two\n");

        var changes = await items.ChangesAsync(ItemSteps.One, sides: true);

        Assert.Equal([("run.sh", false), ("too.sh", true)], changes.Sides.Select(sides => (sides.Path, sides.OwnerKnown)));
        Assert.Equal([("run.sh", false), ("too.sh", true)], changes.Files.Select(file => (file.Path, file.OwnerKnown)).OrderBy(file => file.Path, StringComparer.Ordinal));
    }

    /// <summary>
    /// A commit's entry that can be run is one that can be run only where the platform keeps the bit with a file: on
    /// Windows, which keeps none, the base's side of it is a file as any other, and no change of mode is told of the
    /// agent's edit of it, though git names the entry one that runs.
    /// </summary>
    [Fact]
    public async Task ACommitThatNamesAFileRunnable_IsToldSo_OnlyWhereThePlatformKeepsTheBit()
    {
        using var temp = new TempDirectory();
        var (kit, items) = await ReadyAsync(temp);
        await kit.GitAsync(kit.Main, "update-index", "--chmod=+x", "run.sh");
        await kit.GitAsync(kit.Main, "commit", "--quiet", "-m", "one that runs");
        OrchestrationKit.Write(await items.AgentAsync(ItemSteps.One, "a1"), "run.sh", "echo two\n");

        var changes = await items.ChangesAsync(ItemSteps.One, sides: true);
        var said = kit.Harness.FilePermissions.KeepsExecutable ? "run" : "file";

        Assert.Equal([("run.sh", $"{said} echo one\n", $"{said} echo two\n", (string?)null)], await SidesAsync(items, ItemSteps.One));
        Assert.DoesNotContain(changes.Files, file => file.Kind == FlowOwnFile.Mode);
    }

    /// <summary>
    /// However many files both trees changed, telling an agent's change of them and asking for its sides start the same git
    /// processes as for one, none of them a merge, and add no object to the repository - the same where git cannot check
    /// one of them out, which costs none of the others its sides.
    /// </summary>
    [Fact]
    public async Task HoweverManyFilesBothTreesChanged_TellingAndAskingStartTheSameGitProcesses_AndAddNoObject()
    {
        var one = await StartedAsync(1);

        Assert.DoesNotContain(one, started => started.Contains("merge", StringComparison.Ordinal));
        Assert.Equal(one, await StartedAsync(10));
        Assert.Equal(one, await StartedAsync(100));

        static async Task<IReadOnlyList<string>> StartedAsync(int files)
        {
            using var temp = new TempDirectory();
            CountingProcesses? processes = null;
            var (kit, items) = await ReadyAsync(temp, inner => processes = new CountingProcesses(inner));
            string[] paths = [.. Enumerable.Range(0, files).Select(at => FormattableString.Invariant($"many/{at}.txt"))];

            foreach (var path in paths)
            {
                OrchestrationKit.Write(kit.Main, path, AgentFoldMergeTests.Text());
            }

            OrchestrationKit.Write(kit.Main, ".gitattributes", $"{Attributes}b.txt filter=broken\n");
            await kit.Harness.CommitAllAsync(kit.Main, "files two will change", Token);
            var mine = await items.AgentAsync(ItemSteps.One, "a1");
            OrchestrationKit.Write(mine, "b.txt", "mine\n");

            foreach (var path in paths)
            {
                OrchestrationKit.Write(mine, path, AgentFoldMergeTests.Text((2, "MINE 2")));
                OrchestrationKit.Write(kit.Main, path, AgentFoldMergeTests.Text((6, "THEIRS 6")));
            }

            await BreakAsync(kit);

            var context = await kit.Harness.ContextLoader.LoadAsync(kit.Main, Token);
            var planned = (await kit.Harness.AgentService.FoldAsync(
                new FoldAgentRequest(kit.Main, OrchestrationKit.Orchestrator, "a1", new FoldAllowances(), Apply: false) { ByRun = true },
                Token)).Facts!.Planned!;
            var objects = Objects();
            var before = processes!.Started.Count;

            _ = await kit.Harness.ItemChanges.TellAsync(items.Place(), context, $"{ItemSteps.One}.fold", "a1", planned, Token);

            var told = processes.Started.Count;
            var changes = await items.ChangesAsync(ItemSteps.One, sides: true);

            Assert.Equal(paths.Order(StringComparer.Ordinal), changes.Sides.Where(sides => sides.OwnerKnown).Select(sides => sides.Path).Order(StringComparer.Ordinal));
            Assert.Equal("b.txt", Assert.Single(changes.Doubts).Path);
            Assert.Equal(objects, Objects());

            return
            [
                .. processes.Started.Take(told).Skip(before).Select(CountingProcesses.Named).Order(StringComparer.Ordinal),
                "and asking",
                .. processes.Started.Skip(told).Select(CountingProcesses.Named).Order(StringComparer.Ordinal),
            ];

            IEnumerable<string> Objects()
                => Directory.EnumerateFiles(Path.Combine(kit.Main, ".git", "objects"), "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal).ToList();
        }
    }

    /// <summary>
    /// Once it is weighed, an agent's file is opened once, whatever reads what it held - the content kept of it, or what is
    /// compared of it - and what is written only to be compared is gone with the question.
    /// </summary>
    /// <param name="sides">Whether the sides are asked for, and kept.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnAgentsFile_IsOpenedOnceAfterItWasWeighed_AndWhatIsOnlyComparedIsGoneAfter(bool sides)
    {
        using var temp = new TempDirectory();
        var (kit, items) = await ReadyAsync(temp);
        var mine = await items.AgentAsync(ItemSteps.One, "a1");
        OrchestrationKit.Write(mine, "a.txt", "mine\n");
        OrchestrationKit.Write(mine, Both, AgentFoldMergeTests.Text((2, "MINE 2")));
        OrchestrationKit.Write(kit.Main, Both, AgentFoldMergeTests.Text((6, "THEIRS 6")));
        var context = await kit.Harness.ContextLoader.LoadAsync(kit.Main, Token);
        var files = new TouchedFileSystem(kit.Harness.FileSystem);

        var changes = await Over(kit, files).Changes.OfAsync(items.Place(), context, ItemSteps.One, reach: false, sides, Token);

        Assert.Equal((2, sides ? 2 : 0, 0), (changes!.Files.Count, changes.Sides.Count, changes.Doubts.Count));
        Assert.Equal(
            [Path.Combine(mine, "a.txt"), Path.Combine(mine, Both)],
            files.Opened.Where(file => file.StartsWith(mine, StringComparison.Ordinal)).Order(StringComparer.Ordinal));

        // The main tree's file is compared as the agent's is, and never kept.
        var compared = files.Put.Where(file => !file.StartsWith(kit.Main, StringComparison.Ordinal)).ToList();
        Assert.NotEmpty(compared);
        Assert.All(compared, file => Assert.False(Directory.Exists(Path.GetDirectoryName(file)), file));
        Assert.Equal(
            sides,
            Directory.Exists(ContentsDirectory(kit)) && Contents(kit).Contains(Digest(AgentFoldMergeTests.Text((2, "MINE 2")))));
        Assert.DoesNotContain(Digest(AgentFoldMergeTests.Text((6, "THEIRS 6"))), Directory.Exists(ContentsDirectory(kit)) ? Contents(kit) : []);
    }

    /// <summary>
    /// A link put on the way to an agent's file once it was weighed leads nothing to be kept or compared, though the file it
    /// leads to holds the very same bytes: the file is in doubt, and has no sides.
    /// </summary>
    /// <param name="sides">Whether the sides are asked for.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ALinkPutOnTheWayToAnAgentsFileOnceItWasWeighed_LeadsToNothingKeptOrCompared(bool sides)
    {
        using var temp = new TempDirectory();
        using var outside = new TempDirectory();
        var (kit, items) = await ReadyAsync(temp);
        var mine = await items.AgentAsync(ItemSteps.One, "a1");
        OrchestrationKit.Write(mine, "docs/x.md", "mine\n");
        outside.WriteFile("x.md", "mine\n");
        var context = await kit.Harness.ContextLoader.LoadAsync(kit.Main, Token);
        var linking = new LinkedAtOpen(kit.Harness.FileSystem, Path.Combine(mine, "docs"), outside.Path);

        var changes = await Over(kit, linking).Changes.OfAsync(items.Place(), context, ItemSteps.One, reach: false, sides, Token);

        Assert.Equal((0, 0), (changes!.Files.Count, changes.Sides.Count));
        Assert.NotEmpty(changes.Doubts);
        Assert.All(changes.Doubts, doubt =>
        {
            Assert.Equal("docs/x.md", doubt.Path);
            Assert.Contains("link", doubt.Why, StringComparison.Ordinal);
        });
        Assert.DoesNotContain(Digest("mine\n"), Directory.Exists(ContentsDirectory(kit)) ? Contents(kit) : []);
    }

    /// <summary>
    /// A link put on the way to the main tree's file once it was weighed proves nothing of what the main tree made of it,
    /// though the file it leads to holds the very same bytes: whose the change is is not known, and its sides are kept.
    /// </summary>
    [Fact]
    public async Task ALinkPutOnTheWayToTheMainTreesFileOnceItWasWeighed_ProvesNothing()
    {
        using var temp = new TempDirectory();
        using var outside = new TempDirectory();
        var (kit, items) = await ReadyAsync(temp);
        OrchestrationKit.Write(kit.Main, "docs/both.txt", AgentFoldMergeTests.Text());
        await kit.Harness.CommitAllAsync(kit.Main, "a file two will change", Token);
        var mine = await items.AgentAsync(ItemSteps.One, "a1");
        OrchestrationKit.Write(mine, "docs/both.txt", AgentFoldMergeTests.Text((2, "MINE 2")));
        OrchestrationKit.Write(kit.Main, "docs/both.txt", AgentFoldMergeTests.Text((6, "THEIRS 6")));
        outside.WriteFile("both.txt", AgentFoldMergeTests.Text((6, "THEIRS 6")));
        var context = await kit.Harness.ContextLoader.LoadAsync(kit.Main, Token);

        Assert.True(Assert.Single((await items.ChangesAsync(ItemSteps.One, sides: true)).Sides).OwnerKnown);

        var linking = new LinkedAtOpen(kit.Harness.FileSystem, Path.Combine(kit.Main, "docs"), outside.Path);
        var changes = await Over(kit, linking).Changes.OfAsync(items.Place(), context, ItemSteps.One, reach: false, sides: true, Token);

        Assert.False(Assert.Single(changes!.Sides).OwnerKnown);
        Assert.All(changes.Files, file => Assert.False(file.OwnerKnown));
    }

    /// <summary>
    /// A link put on the way to the main tree's file after the fold weighed it, as its side is about to be compared,
    /// proves nothing of what the main tree made of it, though the file it leads to holds the very same bytes: the item's
    /// sides are not known to be its own, and are kept.
    /// </summary>
    [Fact]
    public async Task ALinkPutOnTheWayToTheMainTreesFileAfterItWasWeighed_ProvesNothing()
    {
        using var temp = new TempDirectory();
        using var outside = new TempDirectory();
        var (kit, items) = await ReadyAsync(temp);
        OrchestrationKit.Write(kit.Main, "docs/both.txt", AgentFoldMergeTests.Text());
        await kit.Harness.CommitAllAsync(kit.Main, "a file two will change", Token);
        var mine = await items.AgentAsync(ItemSteps.One, "a1");
        OrchestrationKit.Write(mine, "docs/both.txt", AgentFoldMergeTests.Text((2, "MINE 2")));
        OrchestrationKit.Write(kit.Main, "docs/both.txt", AgentFoldMergeTests.Text((6, "THEIRS 6")));
        outside.WriteFile("both.txt", AgentFoldMergeTests.Text((6, "THEIRS 6")));
        var context = await kit.Harness.ContextLoader.LoadAsync(kit.Main, Token);

        // The copy of the main tree's side, made to compare it, opens the file here once; the link stands before the next.
        var later = new LinkedAtOpening(kit.Harness.FileSystem, Path.Combine(kit.Main, "docs"), outside.Path, at: 2);
        var changes = await Over(kit, later).Changes.OfAsync(items.Place(), context, ItemSteps.One, reach: false, sides: true, Token);

        Assert.Equal(["docs/both.txt"], changes!.Sides.Select(sides => sides.Path));
        Assert.False(Assert.Single(changes.Sides).OwnerKnown);
    }

    /// <summary>
    /// The same where the base held no line at all, so nothing stands apart for the main tree to have left alone: a
    /// main tree's file that cannot be read is no file of no line, and the change is nobody's known.
    /// </summary>
    [Fact]
    public async Task ALinkPutOnTheWayToTheMainTreesFileAfterItWasWeighed_ProvesNothing_EvenWhereTheBaseHeldNoLine()
    {
        using var temp = new TempDirectory();
        using var outside = new TempDirectory();
        var (kit, items) = await ReadyAsync(temp);
        File.WriteAllBytes(Path.Combine(kit.Main, "docs/empty.txt"), []);
        await kit.Harness.CommitAllAsync(kit.Main, "an empty file", Token);
        var mine = await items.AgentAsync(ItemSteps.One, "a1");
        OrchestrationKit.Write(mine, "docs/empty.txt", "agent\n");
        OrchestrationKit.Write(kit.Main, "docs/empty.txt", "main\n");
        outside.WriteFile("empty.txt", "main\n");
        var context = await kit.Harness.ContextLoader.LoadAsync(kit.Main, Token);

        var later = new LinkedAtOpening(kit.Harness.FileSystem, Path.Combine(kit.Main, "docs"), outside.Path, at: 2);
        var changes = await Over(kit, later).Changes.OfAsync(items.Place(), context, ItemSteps.One, reach: false, sides: true, Token);

        var side = Assert.Single(changes!.Sides);

        Assert.Equal("docs/empty.txt", side.Path);
        Assert.NotNull(side.Before);
        Assert.NotNull(side.After);
        Assert.False(side.OwnerKnown);
    }

    /// <summary>
    /// A content that is gone, or no longer holds what it is named by, is a doubt of the file it is a side of, by the fold
    /// that took it: that change of it has no sides, and every other file's are given. Told without its sides, nothing of
    /// it is in doubt.
    /// </summary>
    [Theory]
    [InlineData(true, Why + "is gone")]
    [InlineData(false, Why + "no longer holds it")]
    public async Task AContentThatIsGoneOrChanged_IsADoubtOfItsFile_AndCostsNoOther(bool gone, string why)
    {
        using var temp = new TempDirectory();
        var (kit, items) = await ReadyAsync(temp);
        var mine = await items.AgentAsync(ItemSteps.One, "a1");
        OrchestrationKit.Write(mine, "a.txt", "mine\n");
        OrchestrationKit.Write(mine, "open.txt", "mine too");
        await items.FoldAsync($"{ItemSteps.One}.fold", "a1");
        var content = kit.Layout.OwnContentFile(Digest("mine\n"));

        if (gone)
        {
            File.Delete(content);
        }
        else
        {
            File.WriteAllText(content, "other\n");
        }

        Assert.Equal([("open.txt", "file one\ntwo", "file mine too", "f1")], await SidesAsync(items, ItemSteps.One));
        Assert.Equal([new ItemDoubt("a.txt", why, "f1")], (await items.ChangesAsync(ItemSteps.One, sides: true)).Doubts);
        Assert.Empty((await items.ChangesAsync(ItemSteps.One)).Doubts);
    }

    /// <summary>
    /// A side that cannot be kept is a doubt of its file, which its record holds with the change it tells, and stops no
    /// fold.
    /// </summary>
    [Fact]
    public async Task ASideThatCannotBeKept_IsADoubtOfItsFile_AndItsFoldGoesOn()
    {
        using var temp = new TempDirectory();
        var (kit, items) = await ReadyAsync(temp);
        var mine = await items.AgentAsync(ItemSteps.One, "a1");
        OrchestrationKit.Write(mine, "a.txt", "mine\n");
        OrchestrationKit.Write(Path.GetDirectoryName(ContentsDirectory(kit))!, OrchestratorLayout.OwnContentsDirectoryName, "a file where the directory goes\n");

        await items.FoldAsync($"{ItemSteps.One}.fold", "a1");

        var changes = await items.ChangesAsync(ItemSteps.One, sides: true);
        Assert.Equal("mine\n", OrchestrationKit.Read(kit.Main, "a.txt"));
        Assert.Equal(["a.txt"], changes.Files.Select(file => file.Path));
        Assert.Empty(changes.Sides);
        Assert.All(changes.Doubts, doubt => Assert.Equal(("a.txt", "f1"), (doubt.Path, doubt.Fold)));
        Assert.Collection(
            changes.Doubts,
            doubt => Assert.StartsWith("as it was before the change, it could not be kept: ", doubt.Why, StringComparison.Ordinal),
            doubt => Assert.StartsWith("as the change made it, it could not be kept: ", doubt.Why, StringComparison.Ordinal));
    }

    /// <summary>
    /// A file of the base that git cannot check out costs that file alone its sides: it is a doubt, which says why, and
    /// never a file that was not there, and each of the others has its own.
    /// </summary>
    [Fact]
    public async Task AFileGitCannotCheckOut_IsADoubtOfItsOwn_AndCostsNoOtherItsSides()
    {
        using var temp = new TempDirectory();
        var (kit, items) = await ReadyAsync(temp);
        OrchestrationKit.Write(kit.Main, ".gitattributes", $"{Attributes}b.txt filter=broken\n");
        await kit.Harness.CommitAllAsync(kit.Main, "a filter", Token);
        var mine = await items.AgentAsync(ItemSteps.One, "a1");
        OrchestrationKit.Write(mine, "a.txt", "mine\n");
        OrchestrationKit.Write(mine, "b.txt", "mine too\n");
        await BreakAsync(kit);

        var doubt = Assert.Single((await items.ChangesAsync(ItemSteps.One, sides: true)).Doubts);

        Assert.Equal([("a.txt", "file one\n", "file mine\n", (string?)null)], await SidesAsync(items, ItemSteps.One));
        Assert.Equal(("b.txt", "as it was before the change, it could not be kept: its filter 'broken' failed on it"), (doubt.Path, doubt.Why));
    }

    /// <summary>
    /// A file git takes for changed whose sides come to the same - stored with carriage returns its attributes have it
    /// stored without, and written again as it was - is no change: it has no sides and no doubt, and costs no other its own.
    /// </summary>
    [Fact]
    public async Task AFileWhoseSidesComeToTheSame_IsNoChange_AndCostsNoOtherItsSides()
    {
        using var temp = new TempDirectory();
        var (kit, items) = await ReadyAsync(temp);
        OrchestrationKit.Write(kit.Main, "stored.txt", "one\r\ntwo\r\n");
        OrchestrationKit.Write(kit.Main, ".gitattributes", $"{Attributes}stored.txt text eol=crlf\n");
        var stored = (await kit.Harness.RunGitAsync(kit.Main, ["hash-object", "-w", "--no-filters", "stored.txt"], Token)).StandardOutput.Trim();
        await kit.GitAsync(kit.Main, "add", ".gitattributes");
        await kit.GitAsync(kit.Main, "update-index", "--add", "--cacheinfo", $"100644,{stored},stored.txt");
        await kit.GitAsync(kit.Main, "commit", "--quiet", "-m", "carriage returns git would not store");
        var mine = await kit.CreateAgentAsync("a1", empty: true);
        items.Record(ItemSteps.Making($"{ItemSteps.One}.agent", "a1"));
        OrchestrationKit.Write(mine, "a.txt", "mine\n");
        OrchestrationKit.Write(mine, "stored.txt", "one\r\ntwo\r\n");
        File.SetLastWriteTimeUtc(Path.Combine(mine, "stored.txt"), new DateTime(2001, 2, 3, 4, 5, 6, DateTimeKind.Utc));
        var planned = (await kit.Harness.AgentService.FoldAsync(
            new FoldAgentRequest(kit.Main, OrchestrationKit.Orchestrator, "a1", new FoldAllowances(), Apply: false) { ByRun = true },
            Token)).Facts!.Planned!;

        var changes = await items.ChangesAsync(ItemSteps.One, sides: true);

        Assert.Equal(["a.txt", "stored.txt"], planned.Own!.Select(path => path.Path).Order(StringComparer.Ordinal));
        Assert.Equal([("a.txt", "file one\n", "file mine\n", (string?)null)], await SidesAsync(items, ItemSteps.One));
        Assert.Equal(["a.txt"], changes.Files.Select(file => file.Path));
        Assert.Empty(changes.Doubts);
    }

    /// <summary>
    /// A content looked for before any was kept is found once it is: where the copy of what one file held is gone, so it
    /// could not be compared and is in doubt, both its sides are there all the same once another file that holds the same
    /// bytes has them kept.
    /// </summary>
    [Fact]
    public async Task AContentLookedForBeforeItWasKept_IsFoundOnceItIs()
    {
        using var temp = new TempDirectory();
        var (kit, items) = await ReadyAsync(temp);
        OrchestrationKit.Write(kit.Main, "a.txt", "handed\n");
        var mine = await items.AgentAsync(ItemSteps.One, "a1");
        File.Delete(kit.Layout.SharedFile("a1", Digest("handed\n")));
        OrchestrationKit.Write(mine, "a.txt", "mine\n");
        OrchestrationKit.Write(mine, "z.txt", "handed\n");

        var changes = await items.ChangesAsync(ItemSteps.One, sides: true);

        Assert.Equal(
            [("a.txt", "handed\n", "mine\n"), ("z.txt", null, "handed\n")],
            changes.Sides.Select(sides => (sides.Path, sides.Before is { } before ? File.ReadAllText(before.File) : null, File.ReadAllText(sides.After!.File))));
        Assert.Equal([new ItemDoubt("a.txt", "as it was before the change, no copy of what both trees held was kept", Fold: null)], changes.Doubts);
    }

    /// <summary>
    /// A fold's contents are kept before the record that names them is written, and that before the ledger's entry names
    /// it: so a crash anywhere between leaves nothing named that is not there.
    /// </summary>
    [Fact]
    public async Task TheContents_AreKeptBeforeTheirRecord_AndThatBeforeItsEntry()
    {
        using var temp = new TempDirectory();
        var (kit, items) = await ReadyAsync(temp);
        var mine = await items.AgentAsync(ItemSteps.One, "a1");
        OrchestrationKit.Write(mine, "a.txt", "mine\n");
        OrchestrationKit.Write(mine, "added.txt", "new");
        var files = new TouchedFileSystem(kit.Harness.FileSystem);
        var (changes, ledger) = Over(kit, files);
        var context = await kit.Harness.ContextLoader.LoadAsync(kit.Main, Token);
        var planned = (await kit.Harness.AgentService.FoldAsync(
            new FoldAgentRequest(kit.Main, OrchestrationKit.Orchestrator, "a1", new FoldAllowances(), Apply: false) { ByRun = true },
            Token)).Facts!.Planned!;

        var told = await changes.TellAsync(items.Place(), context, $"{ItemSteps.One}.fold", "a1", planned, Token);
        var id = await ledger.IntendAsync(kit.Layout, kit.Main, $"{ItemSteps.One}.fold", 1, "fold", "a1", planned, told, Token);

        string[] contents = [kit.Layout.OwnContentFile(Digest("one\n")), kit.Layout.OwnContentFile(Digest("mine\n")), kit.Layout.OwnContentFile(Digest("new"))];
        string[] records = [kit.Layout.OwnChangesFile(id), kit.Layout.FoldsFile];
        var put = files.Put.Where(path => contents.Contains(path) || records.Contains(path)).ToList();

        Assert.Equal(contents.Order(StringComparer.Ordinal), put.Take(3).Order(StringComparer.Ordinal));
        Assert.Equal(records, put.Skip(3));
    }

    /// <summary>
    /// An item's changes come in the order the run's ledger took them, folds and moves alike, whatever the clock said as
    /// each was written: what takes them out takes the newest first.
    /// </summary>
    [Fact]
    public async Task ChangesComeInTheOrderTheyWereTaken_WhateverTheClockSaid()
    {
        using var temp = new TempDirectory();
        var (kit, items) = await ReadyAsync(temp);
        var mine = await items.AgentAsync(ItemSteps.One, "a1");
        var (changes, ledger) = Over(kit, kit.Harness.FileSystem, new ManualClock(new DateTimeOffset(2001, 2, 3, 4, 5, 6, TimeSpan.Zero)));
        var context = await kit.Harness.ContextLoader.LoadAsync(kit.Main, Token);

        async Task TakeInAsync()
        {
            var told = await changes.TakingInAsync(items.Place(), context, $"{ItemSteps.One}.rebase", "a1", ["a.txt", "b.txt"], Token);

            Assert.Equal("a.txt", Assert.Single(told.Own!).Path);
            _ = ledger.Move(kit.Layout, told.Instance, "a1", ["a.txt"], told.Changes);
        }

        OrchestrationKit.Write(mine, "a.txt", "first\n");
        await TakeInAsync();
        await items.FoldAsync($"{ItemSteps.One}.fold", "a1");
        OrchestrationKit.Write(mine, "a.txt", "second\n");
        await TakeInAsync();
        OrchestrationKit.Write(mine, "a.txt", "third\n");
        await TakeInAsync();
        await items.FoldAsync($"{ItemSteps.One}.refold", "a1");

        Assert.Equal(
            [
                ("a.txt", "file one\n", "file first\n", "m1"),
                ("a.txt", "file one\n", "file first\n", "f1"),
                ("a.txt", "file first\n", "file second\n", "m2"),
                ("a.txt", "file first\n", "file third\n", "m3"),
                ("a.txt", "file first\n", "file third\n", "f2"),
            ],
            await SidesAsync(items, ItemSteps.One));
        Assert.Equal([null, "f1", "f1"], items.Ledger.Moves.Select(move => move.After));
    }

    /// <summary>
    /// What is not folded gives its sides by the same call, as its agent's own fold would weigh them, and keeps them where
    /// they hold still whatever the agent does next - and records nothing. Told without its sides, nothing of it is kept.
    /// </summary>
    [Fact]
    public async Task WorkNotFolded_GivesItsSidesByTheSameCall_AndTheyHoldStill()
    {
        using var temp = new TempDirectory();
        var (kit, items) = await ReadyAsync(temp);
        var mine = await items.AgentAsync(ItemSteps.One, "a1");
        OrchestrationKit.Write(mine, "a.txt", "mine\n");

        Assert.Empty((await items.ChangesAsync(ItemSteps.One)).Sides);
        Assert.False(Directory.Exists(ContentsDirectory(kit)));

        var sides = Assert.Single((await items.ChangesAsync(ItemSteps.One, sides: true)).Sides);
        OrchestrationKit.Write(mine, "a.txt", "mine again\n");

        Assert.Equal(((string?)null, false, true), (sides.Fold, sides.Partly, sides.OwnerKnown));
        Assert.Equal(("one\n", "mine\n"), (File.ReadAllText(sides.Before!.File), File.ReadAllText(sides.After!.File)));
        Assert.Equal([("a.txt", "file one\n", "file mine again\n", (string?)null)], await SidesAsync(items, ItemSteps.One));
        Assert.Null(kit.Harness.OrchestrationStore.ReadFolds(kit.Layout));
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(ContentsDirectory(kit))!));
    }

    /// <summary>
    /// What is read grows with the item's own changes alone: its contents, each once, where its sides are asked for, and
    /// none of another item's; and no content at all where they are not.
    /// </summary>
    [Fact]
    public async Task OnlyTheItemsOwnContents_AreRead_EachOnce_AndNoneWithoutItsSides()
    {
        using var temp = new TempDirectory();
        var (kit, items) = await ReadyAsync(temp);
        var mine = await items.AgentAsync(ItemSteps.One, "a1");
        var theirs = await items.AgentAsync(ItemSteps.Two, "a2");
        OrchestrationKit.Write(mine, "a.txt", "mine\n");
        OrchestrationKit.Write(theirs, "open.txt", "theirs");
        await items.FoldAsync($"{ItemSteps.One}.fold", "a1");
        await items.FoldAsync($"{ItemSteps.Two}.fold", "a2");
        OrchestrationKit.Write(mine, "a.txt", "one\n");
        await items.FoldAsync($"{ItemSteps.One}.refold", "a1");
        var context = await kit.Harness.ContextLoader.LoadAsync(kit.Main, Token);
        var files = new TouchedFileSystem(kit.Harness.FileSystem);
        var (changes, _) = Over(kit, files);

        async Task<IEnumerable<string>> ReadAsync(bool sides)
        {
            files.Opened.Clear();
            _ = await changes.OfAsync(items.Place(), context, ItemSteps.One, reach: false, sides, Token);

            return files.Opened.Where(file => Path.GetDirectoryName(file) == ContentsDirectory(kit)).Select(file => Path.GetFileName(file)).Order(StringComparer.Ordinal);
        }

        Assert.Empty(await ReadAsync(sides: false));
        Assert.Equal(new[] { Digest("one\n"), Digest("mine\n") }.Order(StringComparer.Ordinal), await ReadAsync(sides: true));
    }

    /// <summary>
    /// The rows an agent filed give both sides of the registry they change - the main tree's file, and that file with them
    /// applied, which is what the fold leaves there - and the same before their fold, when nobody has named a new one new,
    /// and after it.
    /// </summary>
    [Fact]
    public async Task TheRowsAnAgentFiled_GiveBothSidesOfTheirRegistry_BeforeTheirFoldAndAfter()
    {
        const string Registry = AnchorSettings.DefaultPendingAnchorsPath;
        using var temp = new TempDirectory();
        var (kit, items) = await ReadyAsync(temp);
        _ = await items.AgentAsync(ItemSteps.One, "a1");
        FileRow(kit, priority: "P2");
        var before = OrchestrationKit.Read(kit.Main, Registry);

        var unfolded = Assert.Single(await SidesAsync(items, ItemSteps.One));
        await items.FoldAsync($"{ItemSteps.One}.fold", "a1", new FlowAllow([], new FlowList(["D-TEST-ITEM-ROW"], null), [], null, []));
        var folded = Assert.Single(await SidesAsync(items, ItemSteps.One));
        var after = OrchestrationKit.Read(kit.Main, Registry);

        Assert.NotEqual(before, after);
        Assert.Equal((Registry, $"file {Latin(before)}", $"file {Latin(after)}", (string?)null), unfolded);
        Assert.Equal((Registry, $"file {Latin(before)}", $"file {Latin(after)}", (string?)"f1"), folded);
        Assert.Equal((true, true), (Assert.Single((await items.ChangesAsync(ItemSteps.One, sides: true)).Sides).Rows, Assert.Single((await items.ChangesAsync(ItemSteps.One, sides: true)).Sides).OwnerKnown));
    }

    /// <summary>
    /// What rows that cannot be applied would change is not known - one refused, what does not read as one, and registries
    /// that do not read: a doubt of each registry, whichever they would have gone into, and never nothing.
    /// </summary>
    /// <param name="what">What cannot be applied.</param>
    /// <param name="why">Why not, as its doubts say it.</param>
    [Theory]
    [InlineData("refused", "D-TEST-ITEM-ROW: 'D-TEST-ITEM-ROW' has no row yet, and a new anchor needs a priority")]
    [InlineData("stray", "stray.txt' is a file directly in the rows directory: each row is a directory named for its anchor, holding a file for each cell")]
    [InlineData("registries", "its rows, or the registries they go in, cannot be read - The registry is being used by another process")]
    public async Task RowsThatCannotBeApplied_AreADoubtOfEachRegistry(string what, string why)
    {
        using var temp = new TempDirectory();
        var (kit, items) = await ReadyAsync(temp);
        OrchestrationKit.Write(await items.AgentAsync(ItemSteps.One, "a1"), "a.txt", "mine\n");
        FileRow(kit, what == "refused" ? null : "P2");

        if (what == "stray")
        {
            OrchestrationKit.Write(kit.Layout.RowsDirectory("a1"), "stray.txt", "a cell of no row\n");
        }

        var agents = what == "registries" ? kit.Harness.Agents(kit.Harness.FileSystem, new AgentRowsTests.UnreadableRegistries(kit.Harness.AnchorRegistryService)) : null;
        var context = await kit.Harness.ContextLoader.LoadAsync(kit.Main, Token);

        var changes = await Over(kit, kit.Harness.FileSystem, agents: agents).Changes.OfAsync(items.Place(), context, ItemSteps.One, reach: false, sides: true, Token);

        // What else the agent changed is told beside it.
        Assert.Equal("a.txt", Assert.Single(changes!.Sides).Path);
        Assert.Equal(new[] { AnchorSettings.DefaultDoneAnchorsPath, AnchorSettings.DefaultPendingAnchorsPath }.Order(StringComparer.Ordinal), changes.Doubts.Select(doubt => doubt.Path));
        Assert.All(changes.Doubts, doubt =>
        {
            Assert.StartsWith("what the rows agent 'a1' filed change there is not all known: ", doubt.Why, StringComparison.Ordinal);
            Assert.Contains(why, doubt.Why, StringComparison.Ordinal);
        });
    }

    /// <summary>
    /// A symbolic link is a side as the link itself, its content the target it names as git stores it, whether the agent
    /// put it there or its base holds it - and nothing it leads to is read as it. Its change is a doubt still, for nothing
    /// compares a link with a file, and nobody's to blame where the main tree moved there too, whatever each holds there.
    /// </summary>
    [Fact]
    public async Task ALink_IsASideAsTheLinkItself_AndItsChangeIsADoubtStill()
    {
        using var temp = new TempDirectory();
        var (kit, items) = await ReadyAsync(temp);
        TestLinks.OrSkip(() => File.CreateSymbolicLink(Path.Combine(kit.Main, "link.txt"), Path.Combine("docs", "x.md")));
        File.CreateSymbolicLink(Path.Combine(kit.Main, "old.txt"), Path.Combine("docs", "x.md"));
        await kit.GitAsync(kit.Main, "config", "core.symlinks", "true");
        await kit.Harness.CommitAllAsync(kit.Main, "two links", Token);
        var mine = await items.AgentAsync(ItemSteps.One, "a1");

        foreach (var linked in new[] { "a.txt", "b.txt" })
        {
            File.Delete(Path.Combine(mine, linked));
            File.CreateSymbolicLink(Path.Combine(mine, linked), Path.Combine("docs", "x.md"));
        }

        foreach (var file in new[] { "link.txt", "old.txt" })
        {
            File.Delete(Path.Combine(mine, file));
            OrchestrationKit.Write(mine, file, "a file\n");
        }

        OrchestrationKit.Write(kit.Main, "b.txt", "the main tree's\n");
        File.Delete(Path.Combine(kit.Main, "old.txt"));

        var changes = await items.ChangesAsync(ItemSteps.One, sides: true);

        Assert.Equal(
            [
                ("a.txt", "file one\n", "link docs/x.md", (string?)null),
                ("b.txt", "file two\n", "link docs/x.md", null),
                ("link.txt", "link docs/x.md", "file a file\n", null),
                ("old.txt", "link docs/x.md", "file a file\n", null),
            ],
            await SidesAsync(items, ItemSteps.One));
        Assert.Equal([true, false, true, false], changes.Sides.Select(sides => sides.OwnerKnown));
        Assert.Equal(["a.txt", "b.txt", "link.txt", "old.txt"], changes.Doubts.Select(doubt => doubt.Path).Order(StringComparer.Ordinal));
        Assert.StartsWith(
            "it is reached through a symbolic link or junction in the agent's worktree, at '",
            Assert.Single(changes.Doubts, doubt => doubt.Path == "a.txt").Why,
            StringComparison.Ordinal);
        Assert.Equal($"the agent's base {OrchestrationReports.Base(kit.Record("a1").Base!)} holds a symbolic link there", Assert.Single(changes.Doubts, doubt => doubt.Path == "old.txt").Why);
        Assert.Empty(changes.Files);
    }

    /// <summary>
    /// A path the agent left as it was handed is no change of its own, though the main tree holds a link there since; what
    /// it changes there after is, with what it was handed as what was there before, and nobody's to blame.
    /// </summary>
    [Fact]
    public async Task APathLeftAsItWasHanded_IsNoChange_ThoughTheMainTreeHoldsALinkThere()
    {
        using var temp = new TempDirectory();
        var (kit, items) = await ReadyAsync(temp);
        OrchestrationKit.Write(kit.Main, "a.txt", "handed\n");
        var mine = await items.AgentAsync(ItemSteps.One, "a1");
        Assert.Equal("handed\n", OrchestrationKit.Read(mine, "a.txt"));
        File.Delete(Path.Combine(kit.Main, "a.txt"));
        TestLinks.OrSkip(() => File.CreateSymbolicLink(Path.Combine(kit.Main, "a.txt"), "b.txt"));

        var handed = await items.ChangesAsync(ItemSteps.One, sides: true);
        Assert.Equal((0, 0), (handed.Sides.Count, handed.Doubts.Count));

        OrchestrationKit.Write(mine, "a.txt", "mine\n");

        var changed = await items.ChangesAsync(ItemSteps.One, sides: true);
        Assert.Equal([("a.txt", "file handed\n", "file mine\n", (string?)null)], await SidesAsync(items, ItemSteps.One));
        Assert.False(Assert.Single(changed.Sides).OwnerKnown);
        Assert.Equal("a.txt", Assert.Single(changed.Doubts).Path);
    }

    /// <summary>A repository the agent made in its worktree gives no sides, and is a doubt: git looks into none, and what it holds is not known.</summary>
    [Fact]
    public async Task ARepositoryOfItsOwnInTheWorktree_GivesNoSides_AndIsADoubt()
    {
        using var temp = new TempDirectory();
        var (kit, items) = await ReadyAsync(temp);
        var nested = Path.Combine(await items.AgentAsync(ItemSteps.One, "a1"), "nested");
        OrchestrationKit.Write(nested, "held.txt", "held\n");
        await kit.Harness.InitializeGitRepositoryAsync(nested, Token);
        await kit.Harness.CommitAllAsync(nested, "held", Token);

        var changes = await items.ChangesAsync(ItemSteps.One, sides: true);

        Assert.Empty(changes.Sides);
        Assert.Equal(
            [("nested", "it is a directory in the agent's worktree - a submodule, or a repository of its own")],
            changes.Doubts.Select(doubt => (doubt.Path, doubt.Why)));
    }

    /// <summary>A link whose target is not read as it is, for it is no text, gives no sides, and is a doubt: its bytes are not known.</summary>
    [Fact]
    public async Task ALinkWhoseTargetIsNotReadAsItIs_GivesNoSides_AndIsADoubt()
    {
        using var temp = new TempDirectory();
        var (kit, items) = await ReadyAsync(temp);
        var link = Path.Combine(await items.AgentAsync(ItemSteps.One, "a1"), "added.txt");
        TestLinks.OrSkip(() => File.CreateSymbolicLink(link, "a.txt"));
        var agents = kit.Harness.Agents(new TargetNotRead(kit.Harness.FileSystem, link), kit.Harness.AnchorRegistryService);
        var context = await kit.Harness.ContextLoader.LoadAsync(kit.Main, Token);

        var changes = await Over(kit, kit.Harness.FileSystem, agents: agents).Changes.OfAsync(items.Place(), context, ItemSteps.One, reach: false, sides: true, Token);

        Assert.Empty(changes!.Sides);
        Assert.Equal("added.txt", Assert.Single(changes.Doubts).Path);
        Assert.Equal([("added.txt", null, "link a.txt", (string?)null)], await SidesAsync(items, ItemSteps.One));
    }

    /// <summary>A file the agent's worktree reaches through a link above it gives no sides, and is a doubt: what is there is another file.</summary>
    [Fact]
    public async Task AFileReachedThroughALinkAboveIt_GivesNoSides_AndIsADoubt()
    {
        using var temp = new TempDirectory();
        var (_, items) = await ReadyAsync(temp);
        var mine = await items.AgentAsync(ItemSteps.One, "a1");
        Directory.Move(Path.Combine(mine, "docs"), Path.Combine(mine, "moved"));
        OrchestrationKit.Write(mine, "moved/x.md", "another file\n");
        TestLinks.OrSkip(() => Directory.CreateSymbolicLink(Path.Combine(mine, "docs"), "moved"));

        var changes = await items.ChangesAsync(ItemSteps.One, sides: true);

        Assert.DoesNotContain(changes.Sides, sides => sides.Path == "docs/x.md");
        Assert.StartsWith(
            "it is reached through a symbolic link or junction in the agent's worktree",
            Assert.Single(changes.Doubts, doubt => doubt.Path == "docs/x.md").Why,
            StringComparison.Ordinal);
    }

    /// <summary>
    /// A link the agent's worktree reaches through a link above it is no side either: nothing of it is read, not even that
    /// it is a link, and it is a doubt at the link above, as a file there is.
    /// </summary>
    [Fact]
    public async Task ALinkReachedThroughALinkAboveIt_GivesNoSides_AndIsADoubt()
    {
        using var temp = new TempDirectory();
        var (_, items) = await ReadyAsync(temp);
        var mine = await items.AgentAsync(ItemSteps.One, "a1");
        Directory.Move(Path.Combine(mine, "docs"), Path.Combine(mine, "moved"));
        TestLinks.OrSkip(() =>
        {
            File.Delete(Path.Combine(mine, "moved", "x.md"));
            File.CreateSymbolicLink(Path.Combine(mine, "moved", "x.md"), Path.Combine("..", "a.txt"));
            Directory.CreateSymbolicLink(Path.Combine(mine, "docs"), "moved");
        });

        var changes = await items.ChangesAsync(ItemSteps.One, sides: true);

        Assert.DoesNotContain(changes.Sides, sides => sides.Path == "docs/x.md");
        Assert.StartsWith(
            "it is reached through a symbolic link or junction in the agent's worktree",
            Assert.Single(changes.Doubts, doubt => doubt.Path == "docs/x.md").Why,
            StringComparison.Ordinal);
    }

    /// <summary>
    /// A file the agent renamed in case alone, where its worktree finds it by either name, gives no sides by either, and is
    /// a doubt at both: what is read there by one name is what is there by the other.
    /// </summary>
    [Fact]
    public async Task AFileRenamedInCaseAlone_GivesNoSides_AndIsADoubtAtBothNames()
    {
        const string Renamed = "the agent renamed it in case alone, and its worktree finds it by either name";
        using var temp = new TempDirectory();
        var (kit, items) = await ReadyAsync(temp);
        var mine = await items.AgentAsync(ItemSteps.One, "a1");
        await AgentFoldTests.CaseFoldedAsync(kit, ignoresCase: false);
        await kit.GitAsync(mine, "mv", "-f", "a.txt", "A.txt");

        var changes = await items.ChangesAsync(ItemSteps.One, sides: true);

        Assert.Empty(changes.Sides);
        Assert.Empty(changes.Files);
        Assert.Equal([("A.txt", Renamed), ("a.txt", Renamed)], changes.Doubts.Select(doubt => (doubt.Path, doubt.Why)).OrderBy(doubt => doubt.Path, StringComparer.Ordinal));
    }

    /// <summary>
    /// A file whose name the agent's base spells otherwise, where its git holds the new name as one more file beside the old
    /// - renamed on disk alone, and added while git heeds case - gives no sides, and is a doubt: it is the file the base
    /// holds, and neither one added nor one left as it was.
    /// </summary>
    [Fact]
    public async Task AFileTheBaseSpellsOtherwise_GivesNoSides_AndIsADoubt()
    {
        using var temp = new TempDirectory();
        var (kit, items) = await ReadyAsync(temp);
        var mine = await items.AgentAsync(ItemSteps.One, "a1");
        await AgentFoldTests.CaseFoldedAsync(kit, ignoresCase: false);
        File.Move(Path.Combine(mine, "a.txt"), Path.Combine(mine, "renamed.txt"));
        File.Move(Path.Combine(mine, "renamed.txt"), Path.Combine(mine, "A.txt"));
        await kit.GitAsync(mine, "-c", "core.ignorecase=false", "add", "A.txt");

        var changes = await items.ChangesAsync(ItemSteps.One, sides: true);

        Assert.Empty(changes.Sides);
        Assert.Equal(
            [("A.txt", $"the agent's base {OrchestrationReports.Base(kit.Record("a1").Base!)} holds it as 'a.txt', which the main tree finds by either name")],
            changes.Doubts.Select(doubt => (doubt.Path, doubt.Why)));
    }

    /// <summary>
    /// A file the agent put where its base holds a directory - by its name, or by one it finds in another case - had nothing
    /// before it, and each file the directory held is one the agent took out.
    /// </summary>
    /// <param name="name">The file's name.</param>
    /// <param name="otherwise">Whether the base spells the directory otherwise.</param>
    [Theory]
    [InlineData("docs", false)]
    [InlineData("DOCS", true)]
    public async Task AFileWhereTheBaseHoldsADirectory_HadNothingBeforeIt(string name, bool otherwise)
    {
        using var temp = new TempDirectory();
        var (kit, items) = await ReadyAsync(temp);
        var mine = await items.AgentAsync(ItemSteps.One, "a1");

        if (otherwise)
        {
            await AgentFoldTests.CaseFoldedAsync(kit, ignoresCase: false);
        }

        Directory.Delete(Path.Combine(mine, "docs"), recursive: true);
        OrchestrationKit.Write(mine, name, "a file\n");

        Assert.Equal(
            [(name, null, "file a file\n", (string?)null), ("docs/x.md", "file x\n", null, null)],
            (await SidesAsync(items, ItemSteps.One)).OrderBy(sides => sides.Path.Length));
        Assert.Empty((await items.ChangesAsync(ItemSteps.One)).Doubts);
    }

    /// <summary>
    /// A file the agent put where its base holds a submodule gives no sides, and is a doubt: nothing there says what it was
    /// before, and to say it was nothing would take the submodule's entry for none.
    /// </summary>
    [Fact]
    public async Task AFileWhereTheBaseHoldsASubmodule_GivesNoSides_AndIsADoubt()
    {
        using var temp = new TempDirectory();
        var (kit, items) = await ReadyAsync(temp);
        var head = await kit.Harness.GitClient.ResolveCommitAsync(kit.Main, "HEAD", Token);
        Directory.CreateDirectory(Path.Combine(kit.Main, "sub"));
        await kit.GitAsync(kit.Main, "update-index", "--add", "--cacheinfo", $"160000,{head},sub");
        await kit.GitAsync(kit.Main, "commit", "--quiet", "-m", "a submodule");
        var mine = await items.AgentAsync(ItemSteps.One, "a1");

        if (Directory.Exists(Path.Combine(mine, "sub")))
        {
            Directory.Delete(Path.Combine(mine, "sub"));
        }

        OrchestrationKit.Write(mine, "sub", "a file\n");

        var changes = await items.ChangesAsync(ItemSteps.One, sides: true);
        var doubt = Assert.Single(changes.Doubts);

        Assert.Empty(changes.Sides);
        Assert.Equal("sub", doubt.Path);
        Assert.EndsWith(" holds a submodule there", doubt.Why, StringComparison.Ordinal);
    }

    /// <summary>
    /// The sides of an edit the main tree holds alike are nobody's to blame, as the change told of their file is - and so
    /// are those of a whole file both items added, or both took out: those of the item that folded it first are its own all
    /// along.
    /// </summary>
    [Fact]
    public async Task TheSidesOfAnEditTwoItemsMadeAlike_AreNobodysToBlame()
    {
        using var temp = new TempDirectory();
        var (_, items) = await ReadyAsync(temp);
        var mine = await items.AgentAsync(ItemSteps.One, "a1");
        var theirs = await items.AgentAsync(ItemSteps.Two, "a2");
        (string, string?, string?)[] sides = [("a.txt", "file one\n", "file the same\n"), ("added.txt", null, "file added\n"), ("b.txt", "file two\n", null)];

        foreach (var tree in new[] { mine, theirs })
        {
            OrchestrationKit.Write(tree, "a.txt", "the same\n");
            OrchestrationKit.Write(tree, "added.txt", "added\n");
            File.Delete(Path.Combine(tree, "b.txt"));
        }

        await items.FoldAsync($"{ItemSteps.One}.fold", "a1");
        await items.FoldAsync($"{ItemSteps.Two}.fold", "a2");

        foreach (var (item, fold, known) in new[] { (ItemSteps.One, "f1", true), (ItemSteps.Two, "f2", false) })
        {
            var changes = await items.ChangesAsync(item, sides: true);

            Assert.Equal(sides.Select(side => (side.Item1, side.Item2, side.Item3, (string?)fold)), await SidesAsync(items, item));
            Assert.Equal(sides.Select(side => (side.Item1, known)), changes.Sides.Select(one => (one.Path, one.OwnerKnown)));
            Assert.Equal(sides.Select(side => (side.Item1, known)), changes.Files.Select(file => (file.Path, file.OwnerKnown)).OrderBy(file => file.Path, StringComparer.Ordinal));
        }
    }

    /// <summary>
    /// A refresh that takes in what both trees hold alike keeps both sides of it with what it records first, so what it
    /// took can still be taken out.
    /// </summary>
    [Fact]
    public async Task WhatARefreshTakesIn_KeepsItsSides()
    {
        using var temp = new TempDirectory();
        var (kit, items) = await ReadyAsync(temp);
        var mine = await items.AgentAsync(ItemSteps.One, "a1");
        OrchestrationKit.Write(mine, "a.txt", "the same\n");
        OrchestrationKit.Write(kit.Main, "a.txt", "the same\n");

        var refreshed = await items.RefreshAsync($"{ItemSteps.One}.refresh", "a1");

        Assert.True(refreshed.Passed, refreshed.Error);
        Assert.Equal([("a.txt", "file one\n", "file the same\n", "m1")], await SidesAsync(items, ItemSteps.One));
    }

    /// <summary>
    /// The contents are the run's own records, beside what names them: git ignores them, so no status lists them and no
    /// commit takes them, and they are on the floor of what is never copied to a host, handed to an agent or folded.
    /// </summary>
    [Fact]
    public async Task TheContents_AreIgnored_AndNeverSyncedHandedOrFolded()
    {
        using var temp = new TempDirectory();
        var (kit, items) = await ReadyAsync(temp);
        OrchestrationKit.Write(await items.AgentAsync(ItemSteps.One, "a1"), "a.txt", "mine\n");
        await items.FoldAsync($"{ItemSteps.One}.fold", "a1");

        string[] contents = [.. Contents(kit).Select(content => Path.GetRelativePath(kit.Main, kit.Layout.OwnContentFile(content)).Replace(Path.DirectorySeparatorChar, '/'))];

        Assert.Equal(2, contents.Length);
        Assert.All(contents, content => Assert.StartsWith(".orchestrators/o1/changes/contents/", content, StringComparison.Ordinal));
        Assert.Equal(contents, (await kit.Harness.GitClient.FindIgnoredAsync(kit.Main, contents, Token)).Order(StringComparer.Ordinal));
        Assert.All(contents, content => Assert.True(TreeFloor.Covers(TreeFloor.Of(OrchestrationKit.Settings.Root), content), content));
        Assert.All(contents, content => Assert.True(TreeFloor.Covers(SyncConfig.NeverTransferFloor, content), content));
    }

    /// <summary>Has the filter <c>broken</c> of the main tree take a file in as it is, and fail on one checked out.</summary>
    private static async Task BreakAsync(OrchestrationKit kit)
    {
        foreach (var (key, value) in new[] { ("clean", "cat"), ("smudge", "false"), ("required", "true") })
        {
            await kit.GitAsync(kit.Main, "config", $"filter.broken.{key}", value);
        }
    }

    /// <summary>The kit with files of each kind committed, every program it starts through <paramref name="processes"/> where given, and the steps of its two items.</summary>
    private static async Task<(OrchestrationKit Kit, ItemSteps Items)> ReadyAsync(TempDirectory temp, Func<IProcessRunner, IProcessRunner>? processes = null)
    {
        var kit = await OrchestrationKit.PrepareAsync(temp, processes: processes);
        OrchestrationKit.Write(kit.Main, ".gitattributes", Attributes);
        OrchestrationKit.Write(kit.Main, "crlf.txt", "one\r\ntwo\r\n");
        File.WriteAllBytes(Path.Combine(kit.Main, "data.bin"), [0, 1, 2, 255]);
        OrchestrationKit.Write(kit.Main, "open.txt", "one\ntwo");
        OrchestrationKit.Write(kit.Main, "run.sh", "echo one\n");
        OrchestrationKit.Write(kit.Main, Both, AgentFoldMergeTests.Text());
        await kit.Harness.CommitAllAsync(kit.Main, "files of each kind", Token);

        return (kit, new ItemSteps(kit));
    }

    /// <summary>What tells an item's changes and the ledger it records in, their files read and written through <paramref name="files"/>.</summary>
    private static (ItemChanges Changes, FoldLedger Ledger) Over(OrchestrationKit kit, IFileSystem files, TimeProvider? clock = null, IAgentService? agents = null)
    {
        var store = new OrchestrationStore(files, kit.Harness.Output);
        var ledger = new FoldLedger(store, files, clock ?? TimeProvider.System);

        return (new ItemChanges(store, agents ?? kit.Harness.AgentService, kit.Harness.CodebaseGraph, kit.Harness.GitClient, files, kit.Harness.FilePermissions, kit.Harness.Output), ledger);
    }

    /// <summary>
    /// Both sides of each file the item of <paramref name="instance"/> changed, in their order, as what each is - a
    /// <c>file</c>, one to <c>run</c>, or a <c>link</c> - and its bytes, a character each; null where there was none; with
    /// the entry that took them.
    /// </summary>
    private static async Task<IReadOnlyList<(string Path, string? Before, string? After, string? Fold)>> SidesAsync(ItemSteps items, string instance)
    {
        static string? Said(ItemSide? side)
        {
            if (side is null)
            {
                return null;
            }

            var bytes = File.ReadAllBytes(side.File);

            Assert.Equal(side.Digest, FileContentHash.Of(bytes));
            return $"{(side.Link ? "link" : side.Executable ? "run" : "file")} {Encoding.Latin1.GetString(bytes)}";
        }

        return [.. (await items.ChangesAsync(instance, sides: true)).Sides.Select(sides => (sides.Path, Said(sides.Before), Said(sides.After), sides.Fold))];
    }

    /// <summary>The UTF-8 bytes of <paramref name="text"/>, a character each.</summary>
    private static string Latin(string text) => Encoding.Latin1.GetString(Encoding.UTF8.GetBytes(text));

    /// <summary>The SHA-256 of <paramref name="text"/> as UTF-8.</summary>
    private static string Digest(string text) => FileContentHash.Of(Encoding.UTF8.GetBytes(text));

    /// <summary>What <paramref name="tree"/> holds at <paramref name="path"/>; null where it holds no file there.</summary>
    private static byte[]? Held(string tree, string path) => File.Exists(Path.Combine(tree, path)) ? File.ReadAllBytes(Path.Combine(tree, path)) : null;

    /// <summary>Where the run keeps its contents.</summary>
    private static string ContentsDirectory(OrchestrationKit kit) => Path.GetDirectoryName(kit.Layout.OwnContentFile("0"))!;

    /// <summary>The name of each content the run keeps, in order.</summary>
    private static IEnumerable<string> Contents(OrchestrationKit kit)
        => Directory.GetFiles(ContentsDirectory(kit)).Select(file => Path.GetFileName(file)).Order(StringComparer.Ordinal);

    /// <summary>Makes the file at <paramref name="path"/> one that can be run, where the platform keeps that, and answers what a side of it then is.</summary>
    private static string MakeRunnable(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            return "file";
        }

        File.SetUnixFileMode(path, File.GetUnixFileMode(path) | UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute);
        return "run";
    }

    /// <summary>Files a row no registry holds as agent <c>a1</c>, with <paramref name="priority"/> where given.</summary>
    private static void FileRow(OrchestrationKit kit, string? priority)
    {
        var cells = new Dictionary<string, string>
        {
            ["status"] = "open",
            ["trigger"] = "something the agent found",
            ["closing"] = "the fix",
            ["cross-refs"] = "a.txt",
        };

        if (priority is not null)
        {
            cells["priority"] = priority;
        }

        kit.FileRow("a1", "D-TEST-ITEM-ROW", cells);
    }

    /// <summary>The real file system, which reads the target of <paramref name="link"/> as one that is no text.</summary>
    private sealed class TargetNotRead(IFileSystem inner, string link) : PassThroughFileSystem(inner)
    {
        public override string? SymbolicLinkTarget(string path) => base.SymbolicLinkTarget(path) is { } target && path == link ? target + char.ConvertFromUtf32(0xFFFD) : base.SymbolicLinkTarget(path);
    }

    /// <summary>The real file system, which keeps the path of each file opened to be read, and of each put in place, in order.</summary>
    private sealed class TouchedFileSystem(IFileSystem inner) : OpeningFileSystem(inner)
    {
        /// <summary>Every file opened, once for each time it was.</summary>
        public List<string> Opened { get; } = [];

        /// <summary>Every file put in place: written whole, or made of one that was.</summary>
        public List<string> Put { get; } = [];

        protected override void Opening(string path) => Opened.Add(path);

        public override void WriteAtomic(string path, Action<Stream> write)
        {
            base.WriteAtomic(path, write);
            Put.Add(path);
        }

        public override void ReplaceFile(string source, string destination)
        {
            base.ReplaceFile(source, destination);
            Put.Add(destination);
        }
    }
}
