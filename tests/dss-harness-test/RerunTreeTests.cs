using System.Text;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Repository;

namespace DssHarness.Tests;

/// <summary>
/// The copy a tree's red tests are run again in without one work item's changes, over a real repository whose attributes
/// convert nothing: the item's changes taken out and everyone else's left, only what differs written, what the last view
/// held and this one does not put back to the commit, what cannot be taken out said and left as the tree holds it, the copy
/// kept between views and made again where its commit moves, and taken away leaving nothing.
/// </summary>
public sealed class RerunTreeTests
{
    private const string Item = "item-1";

    /// <summary>a.txt before the item's change.</summary>
    private const string Lines = "1\n2\n3\n4\n5\n6\n7\n";

    /// <summary>a.txt as the item's change left it: its second line.</summary>
    private const string Its = "1\ntwo\n3\n4\n5\n6\n7\n";

    /// <summary>a.txt with others' sixth line on top of the item's.</summary>
    private const string Theirs = "1\ntwo\n3\n4\n5\nsix\n7\n";

    /// <summary>Theirs, the item's change taken out.</summary>
    private const string TheirsAlone = "1\n2\n3\n4\n5\nsix\n7\n";

    /// <summary>A time long past, that no write now gives a file.</summary>
    private static readonly DateTime LongAgo = new(2001, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>
    /// A view of the main tree takes the item's committed change out - its line of a file others changed too, a file it made
    /// and one it took away - and keeps everyone else's, their own new file among it; viewed again unchanged, it writes
    /// nothing, and every path keeps its time.
    /// </summary>
    [Fact]
    public async Task AView_TakesTheItemOut_LeavesEveryoneElses_AndWritesOnlyWhatDiffers()
    {
        using var kit = await Kit.MakeAsync();
        kit.Write("a.txt", Its);
        kit.Write("x.txt", "x\n");
        kit.Delete("b.txt");
        var commit = await kit.CommitAsync("the item");
        var without = Kit.Without(kit.Sides("a.txt", Lines, Its), kit.Sides("b.txt", "b\n", null), kit.Sides("x.txt", null, "x\n"));
        kit.Write("a.txt", Theirs);
        kit.Write("o.txt", "o\n");

        var first = kit.Counting();
        var view = await kit.ViewAsync(commit, without, first);

        Assert.True(view.Whole, string.Join("; ", view.Untaken.Select(path => $"{path.Path}: {path.Why}")));
        Assert.Equal(kit.Layout.RerunCopy(null), view.Copy);
        Assert.Equal(["a.txt", "b.txt", "x.txt"], view.TakenOut);
        Assert.Equal(TheirsAlone, kit.InCopy("a.txt"));
        Assert.Equal("b\n", kit.InCopy("b.txt"));
        Assert.Null(kit.InCopy("x.txt"));
        Assert.Equal("o\n", kit.InCopy("o.txt"));
        Assert.Equal("c\n", kit.InCopy("d/c.txt"));
        Assert.Equal(3, first.Writes);

        kit.Age();
        var second = kit.Counting();
        var again = await kit.ViewAsync(commit, without, second);

        Assert.True(again.Whole);
        Assert.Equal(0, second.Writes);
        Assert.All(kit.CopyFiles(), file => Assert.Equal(LongAgo, File.GetLastWriteTimeUtc(file)));
    }

    /// <summary>
    /// What the last view wrote and this one does not name goes back to the commit: a file the commit holds is put back as
    /// it holds it, and one it does not is removed with the directories that leaves empty; what stayed alike keeps its time.
    /// </summary>
    [Fact]
    public async Task APathTheLastViewHeld_ThatThisOneDoesNotName_GoesBackToTheCommit()
    {
        using var kit = await Kit.MakeAsync();
        var commit = await kit.HeadAsync();
        kit.Write("d/c.txt", "C\n");
        kit.Write("n/deep/f.txt", "f\n");
        kit.Write("e.txt", "E\n");

        var view = await kit.ViewAsync(commit, Kit.Without());

        Assert.True(view.Whole);
        Assert.Equal("C\n", kit.InCopy("d/c.txt"));
        Assert.Equal("f\n", kit.InCopy("n/deep/f.txt"));

        kit.Write("d/c.txt", "c\n");
        kit.Delete("n/deep/f.txt");
        kit.Age();
        var back = await kit.ViewAsync(commit, Kit.Without());

        Assert.True(back.Whole);
        Assert.Equal("c\n", kit.InCopy("d/c.txt"));
        Assert.Null(kit.InCopy("n/deep/f.txt"));
        Assert.False(Directory.Exists(Path.Combine(view.Copy, "n")));
        Assert.Equal("E\n", kit.InCopy("e.txt"));
        Assert.Equal(LongAgo, File.GetLastWriteTimeUtc(Path.Combine(view.Copy, "e.txt")));
    }

    /// <summary>
    /// A change that cannot be taken out - others changed the item's own line - is left as the tree holds it, never as it
    /// was before the item, and the view says so; a doubt of the item at a path is untaken, and one of no path untold.
    /// </summary>
    [Fact]
    public async Task AChangeThatCannotBeTakenOut_IsLeftAsTheTreeHoldsIt_AndTheViewSaysSo_AsADoubtDoes()
    {
        using var kit = await Kit.MakeAsync();
        kit.Write("a.txt", Its);
        var commit = await kit.CommitAsync("the item");
        var without = Kit.Without(kit.Sides("a.txt", Lines, Its)) with
        {
            Doubts = [new ItemDoubt("b.txt", "its sides could not be kept", "f1"), new ItemDoubt(null, "an agent of it could not be weighed", null)],
        };
        const string Again = "1\nTWO\n3\n4\n5\n6\n7\n";
        kit.Write("a.txt", Again);

        var view = await kit.ViewAsync(commit, without);

        Assert.False(view.Whole);
        Assert.Equal(
            [
                ("a.txt", $"taking out {Item}'s change of 'a.txt' conflicts with what else changed it, in 1 place(s)"),
                ("b.txt", "its sides could not be kept"),
            ],
            view.Untaken.Select(path => (path.Path, path.Why)));
        Assert.Equal("an agent of it could not be weighed", view.Untold);
        Assert.Empty(view.TakenOut);
        Assert.Equal(Again, kit.InCopy("a.txt"));
    }

    /// <summary>Two folds of one file, kept oldest first, are taken out newest first, each over what the one after it left.</summary>
    [Fact]
    public async Task TwoFoldsOfAFile_AreTakenOutNewestFirst()
    {
        using var kit = await Kit.MakeAsync();
        kit.Write("e.txt", "b\n");
        await kit.CommitAsync("the item's first fold");
        kit.Write("e.txt", "c\n");
        var commit = await kit.CommitAsync("the item's second fold");

        var view = await kit.ViewAsync(commit, Kit.Without(kit.Sides("e.txt", "a\n", "b\n", "f1"), kit.Sides("e.txt", "b\n", "c\n", "f2")));

        Assert.True(view.Whole, string.Join("; ", view.Untaken.Select(path => $"{path.Path}: {path.Why}")));
        Assert.Equal("a\n", kit.InCopy("e.txt"));
    }

    /// <summary>
    /// The copy is kept between views - what its builds left, which git ignores, is still there - and made again where the
    /// commit the tree stands on moves, standing on the new one.
    /// </summary>
    [Fact]
    public async Task TheCopy_IsKeptBetweenViews_AndMadeAgainWhereItsCommitMoves()
    {
        using var kit = await Kit.MakeAsync();
        var first = await kit.HeadAsync();
        var view = await kit.ViewAsync(first, Kit.Without());
        var built = Path.Combine(view.Copy, "build", "out.o");
        Directory.CreateDirectory(Path.GetDirectoryName(built)!);
        File.WriteAllText(built, "built");

        await kit.ViewAsync(first, Kit.Without());

        Assert.True(File.Exists(built));

        kit.Write("e.txt", "moved\n");
        var moved = await kit.CommitAsync("the base moves");
        await kit.ViewAsync(moved, Kit.Without());

        Assert.False(File.Exists(built));
        Assert.Equal(moved, await kit.Harness.GitClient.ResolveCommitAsync(view.Copy, "HEAD", Token));
        Assert.Equal("moved\n", kit.InCopy("e.txt"));
    }

    /// <summary>Taking the copy away leaves neither it nor git's record of it, and asked again finds nothing to take.</summary>
    [Fact]
    public async Task TakingTheCopyAway_LeavesNothing_AndAgainFindsNothing()
    {
        using var kit = await Kit.MakeAsync();
        var view = await kit.ViewAsync(await kit.HeadAsync(), Kit.Without());

        Assert.Null(await kit.Rerun().TakeAwayAsync(kit.Layout, kit.Main, null));
        Assert.False(Directory.Exists(view.Copy));
        Assert.Null(await kit.Harness.WorktreeService.FindCopyAsync(kit.Main, view.Copy, Token));
        Assert.Null(await kit.Rerun().TakeAwayAsync(kit.Layout, kit.Main, null));
    }

    /// <summary>
    /// A repository whose attributes convert nothing and whose run directory git ignores, holding a.txt, b.txt, d/c.txt and
    /// e.txt, with the run's own files each side is kept in.
    /// </summary>
    private sealed class Kit : IDisposable
    {
        private readonly TempDirectory _temp = new();

        private readonly TempDirectory _own = new();

        private Kit()
        {
        }

        public HarnessFactory Harness { get; } = new();

        public string Main => _temp.Path;

        public OrchestratorLayout Layout => OrchestratorLayout.Of(new HarnessLayout(Main, Main), "o1");

        public static async Task<Kit> MakeAsync()
        {
            var kit = new Kit();
            await kit.Harness.InitializeGitRepositoryAsync(kit.Main, Token);
            kit.Write(".gitignore", $"{HarnessLayout.OrchestratorsDirectoryName}/\nbuild/\n");
            kit.Write(".gitattributes", "* -text\n");
            kit.Write("a.txt", Lines);
            kit.Write("b.txt", "b\n");
            kit.Write("d/c.txt", "c\n");
            kit.Write("e.txt", "a\n");
            await kit.CommitAsync("the base");
            return kit;
        }

        public static ItemOwnChanges Without(params ItemFileSides[] oldestFirst) => new(Item, [], [], oldestFirst, [], []);

        public void Write(string path, string text)
        {
            var file = Path.Combine(Main, path);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllBytes(file, Encoding.UTF8.GetBytes(text));
        }

        public void Delete(string path) => File.Delete(Path.Combine(Main, path));

        public async Task<string> CommitAsync(string message)
        {
            await Harness.CommitAllAsync(Main, message, Token);
            return await HeadAsync();
        }

        public async Task<string> HeadAsync() => (await Harness.GitClient.ResolveCommitAsync(Main, "HEAD", Token))!;

        /// <summary>The item's sides of <paramref name="path"/> as a fold of it kept them; null for none.</summary>
        public ItemFileSides Sides(string path, string? before, string? after, string fold = "f1")
            => new(path, Side(before), Side(after), "a1", fold, Partly: false, OwnerKnown: true, Rows: false);

        public Task<RerunView> ViewAsync(string commit, ItemOwnChanges without, IFileSystem? files = null)
            => Rerun(files).ViewAsync(Layout, Main, Main, null, commit, without, Token);

        public RerunTree Rerun(IFileSystem? files = null)
        {
            var through = files ?? Harness.FileSystem;
            return new RerunTree(Harness.WorktreeService, Harness.GitClient, through, Harness.FilePermissions, Harness.Platform, Harness.Output, new OwnTakeOut(Harness.GitClient, through, Harness.FilePermissions));
        }

        /// <summary>The file system, counting each write into the main tree's copy.</summary>
        public CountingWrites Counting() => new(Harness.FileSystem, Layout.RerunCopy(null));

        /// <summary>What the main tree's copy holds at <paramref name="path"/>; null for no file.</summary>
        public string? InCopy(string path)
        {
            var file = Path.Combine(Layout.RerunCopy(null), path);
            return File.Exists(file) ? File.ReadAllText(file) : null;
        }

        /// <summary>Every file of the main tree's copy, its .git file apart.</summary>
        public IReadOnlyList<string> CopyFiles()
        {
            var copy = Layout.RerunCopy(null);
            return [.. Directory.EnumerateFiles(copy, "*", SearchOption.AllDirectories).Where(file => file != Path.Combine(copy, ".git"))];
        }

        /// <summary>Gives every file of the copy a time long past, so a write since shows.</summary>
        public void Age()
        {
            foreach (var file in CopyFiles())
            {
                File.SetLastWriteTimeUtc(file, LongAgo);
            }
        }

        public void Dispose()
        {
            _temp.Dispose();
            _own.Dispose();
        }

        private ItemSide? Side(string? text)
        {
            if (text is null)
            {
                return null;
            }

            var file = Path.Combine(_own.Path, Guid.NewGuid().ToString("N"));
            File.WriteAllBytes(file, Encoding.UTF8.GetBytes(text));
            return new ItemSide(file, FileContentHash.Of(Encoding.UTF8.GetBytes(text)), Executable: false, Link: false);
        }
    }

    /// <summary>A file system that counts each file written into <paramref name="copy"/>: each directory held there to write in.</summary>
    private sealed class CountingWrites(IFileSystem inner, string copy) : PassThroughFileSystem(inner)
    {
        public int Writes { get; private set; }

        public override HeldDirectory Hold(string anchor, string directory, bool make, string? asked = null)
        {
            if (make && string.Equals(anchor, copy, StringComparison.Ordinal))
            {
                Writes++;
            }

            return base.Hold(anchor, directory, make, asked);
        }
    }
}
