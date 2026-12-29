using System.Text;
using DssHarness.Core.Anchors;
using DssHarness.Core.Configuration;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Platform;
using DssHarness.Core.Repository;
using DssHarness.Core.Worktrees;
using NSubstitute;

namespace DssHarness.Tests;

/// <summary>
/// The copy a tree's red tests are run again in without one work item's changes, over a real repository whose attributes
/// convert nothing: the item's changes taken out and everyone else's left, only what differs written, what the last view
/// held and this one does not put back to the commit, what cannot be taken out said and left as the tree holds it, the copy
/// kept between views and moved in place where its commit moves, and taken away leaving nothing, its wait for the main
/// tree's lock ended by the step's stop.
/// </summary>
public sealed class RerunTreeTests : AsTheEngineRuns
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
    /// A file of the tree that is changed and marked as one git need not look at - either mark - is in the view as any other changed file is, and the marks stay as whoever set them left them.
    /// </summary>
    [Fact]
    public async Task AFileMarkedAsNotToBeLookedAt_IsInTheViewAsTheTreeHoldsIt()
    {
        using var kit = await Kit.MakeAsync();
        await kit.Harness.RunGitAsync(kit.Main, ["update-index", "--assume-unchanged", "a.txt"], Token);
        await kit.Harness.RunGitAsync(kit.Main, ["update-index", "--skip-worktree", "b.txt"], Token);
        kit.Write("a.txt", Its);
        kit.Write("b.txt", "others'\n");

        var view = await kit.ViewAsync(await kit.HeadAsync(), Kit.Without());

        Assert.True(view.Whole);
        Assert.Equal((Its, "others'\n"), (kit.InCopy("a.txt"), kit.InCopy("b.txt")));
        Assert.Equal(["h a.txt", "S b.txt"], (await kit.Harness.RunGitAsync(kit.Main, ["ls-files", "-v", "a.txt", "b.txt"], Token)).StandardOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries));
    }

    /// <summary>
    /// A copy that stands at the commit with a submodule not placed in it - the run was stopped as it was checked out - has it
    /// placed at the next view, so no test is red for its want; and nothing else of the copy is written.
    /// </summary>
    [Fact]
    public async Task ACopyStoppedBeforeItsSubmoduleWasPlaced_HasItAtTheNextView_NothingElseWritten()
    {
        using var kit = await Kit.MakeAsync();
        using var elsewhere = new TempDirectory();
        await kit.Harness.InitializeGitRepositoryAsync(elsewhere.Path, Token);
        elsewhere.WriteFile("lib.txt", "lib\n");
        await kit.Harness.CommitAllAsync(elsewhere.Path, "the library", Token);
        await kit.Harness.RunGitAsync(kit.Main, ["-c", "protocol.file.allow=always", "submodule", "--quiet", "add", elsewhere.Path, "lib"], Token);
        kit.Write("a.txt", Its);
        var commit = await kit.CommitAsync("the item");
        var without = Kit.Without(kit.Sides("a.txt", Lines, Its));
        var view = await kit.ViewAsync(commit, without, kit.Counting());
        Assert.Equal("lib\n", kit.InCopy("lib/lib.txt"));

        var record = Path.Combine(view.Copy, ".git", "modules");
        kit.Harness.FileSystem.DeleteDirectory(Path.Combine(view.Copy, "lib"));
        kit.Harness.FileSystem.DeleteDirectory(record);
        Directory.CreateDirectory(Path.Combine(view.Copy, "lib"));
        kit.Age();

        await kit.ViewAsync(commit, without, kit.Counting());

        Assert.Equal("lib\n", kit.InCopy("lib/lib.txt"));
        Assert.Equal(Lines, kit.InCopy("a.txt"));
        Assert.Equal(LongAgo, File.GetLastWriteTimeUtc(Path.Combine(view.Copy, "a.txt")));
    }

    /// <summary>What a file was before the item's change is the tree's with that change taken out, others' of it kept; one that cannot be taken out says why.</summary>
    [Fact]
    public async Task WhatAFileWas_IsTheTreesWithTheItemsChangeTakenOut()
    {
        using var kit = await Kit.MakeAsync();
        kit.Write("a.txt", Theirs);
        kit.Write("x.txt", "x\n");
        kit.Write("y.txt", "others'\n");
        kit.Delete("b.txt");

        var before = await kit.Rerun().BeforeAsync(
            kit.Main,
            Kit.Without(kit.Sides("a.txt", Lines, Its), kit.Sides("b.txt", "b\n", null), kit.Sides("x.txt", null, "x\n"), kit.Sides("y.txt", null, "y\n")),
            AnchorIdRules.From(new AnchorSettings()),
            kit.Layout.TempDirectory,
            Token);

        Assert.Equal(
            [("a.txt", true, TheirsAlone, false), ("b.txt", true, "b\n", false), ("x.txt", false, null, false), ("y.txt", true, null, true)],
            before.Select(file => (file.Path, file.Stood, file.Content is { } held ? Encoding.UTF8.GetString(held) : null, file.Why is not null)));
        Assert.All(before, file => Assert.Null(file.Problem()));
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
            Doubts = [new ItemDoubt("b.txt", "its sides could not be kept", "f1", "a1"), new ItemDoubt(null, "an agent of it could not be weighed", null, Agent: null)],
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

    /// <summary>
    /// A file a build looks for above what it builds that the item made, and the view takes away, is looked for above the
    /// copy - which stands inside the main checkout - and the main checkout holds one there, the item's own, folded: the
    /// view is not the tree without the item, and says the copy would read the main tree's.
    /// </summary>
    [Fact]
    public async Task AFileABuildLooksForAbove_TakenAwayWhereTheMainCheckoutHoldsOneAboveTheCopy_IsUntaken()
    {
        using var kit = await Kit.MakeAsync();
        kit.Write("Directory.Build.props", "<Project />\n");
        var commit = await kit.CommitAsync("the item");

        var view = await kit.ViewAsync(commit, Kit.Without(kit.Sides("Directory.Build.props", null, "<Project />\n")));

        Assert.Equal(["Directory.Build.props"], view.TakenOut);
        Assert.Equal(
            [("Directory.Build.props", "it is taken away, and a build looks for it above what it builds, where the main checkout holds 'Directory.Build.props' above the copy: the copy would read the main tree's")],
            view.Untaken.Select(path => (path.Path, path.Why)));
        Assert.False(view.Whole);
        Assert.Null(kit.InCopy("Directory.Build.props"));
    }

    /// <summary>
    /// A file a build looks for above what it builds, that the item changed and the view takes out, is looked for as its
    /// reader looks (<see cref="Core.Build.UpwardLookups.Lookups"/>): in the copy first, from the path's own directory up - a nested
    /// Directory.Build.props taken away under the copy's own root one never leaves the copy, so the view is whole - and a
    /// name read at every level reads the main checkout's file above the copy whatever the view holds at the path, so a
    /// nuget.config the item changed is untaken, as an .editorconfig is unless the copy's own says root = true, and a tool
    /// manifest that says it is the root ends the search inside the copy. An MSBuild file read nearest alone that may import
    /// one of its name above itself - by GetPathOfFileAbove or GetDirectoryNameOfFileAbove, by a path that steps out of its
    /// directory, is rooted or is escaped, by a property that may name any place, or as text no XML reader reads - makes the
    /// name every one above for the copy, so the copy's root one restored over the item's reads the main checkout's above
    /// it; one that imports only within its directory, by its own directory's property in any letter case or by an SDK, or
    /// a nested one whose import above reaches the copy's own root one, which imports none, leaves the view whole.
    /// </summary>
    /// <param name="path">The file the item changed, which the main checkout held before it.</param>
    /// <param name="before">What it held before the item; null where the item made it.</param>
    /// <param name="after">What the item made of it.</param>
    /// <param name="above">The main checkout's file the view is untaken for; null where it is whole.</param>
    /// <param name="reads">How the copy's lookup reached the main checkout's file: nearest alone, every one above, or past a file that may import one above itself.</param>
    [Theory]
    [InlineData("src/lib/Directory.Build.props", null, "<Project />\n", null, "nearest")]
    [InlineData("nuget.config", "<configuration />\n", "<configuration><config /></configuration>\n", "nuget.config", "every")]
    [InlineData(".editorconfig", "[*]\nindent_size = 4\n", "[*]\nindent_size = 2\n", ".editorconfig", "every")]
    [InlineData(".editorconfig", "# the repository's\nROOT = True\n[*]\nindent_size = 4\n", "# the repository's\nROOT = True\n[*]\nindent_size = 2\n", null, "every")]
    [InlineData("src/.config/dotnet-tools.json", "{ \"isRoot\": true, \"tools\": {} }\n", "{ \"isRoot\": true, \"tools\": { \"t\": {} } }\n", null, "every")]
    [InlineData("Directory.Build.props", "<Project>\n  <Import Project=\"$([MSBuild]::GetPathOfFileAbove('Directory.Build.props', '$(MSBuildThisFileDirectory)../'))\" />\n</Project>\n", "<Project />\n", "Directory.Build.props", "imports")]
    [InlineData("Directory.Packages.props", "<Project>\n  <Import Project=\"$([MSBuild]::GetDirectoryNameOfFileAbove($(MSBuildThisFileDirectory).., Directory.Packages.props))/Directory.Packages.props\" />\n</Project>\n", "<Project />\n", "Directory.Packages.props", "imports")]
    [InlineData("Directory.Build.targets", "<Project>\n  <Import Project=\"..\\Directory.Build.targets\" Condition=\"Exists('..\\Directory.Build.targets')\" />\n</Project>\n", "<Project />\n", "Directory.Build.targets", "imports")]
    [InlineData("Directory.Build.props", "<Project>\n  <Import Project=\"$(RepositoryRoot)eng/Common.props\" />\n</Project>\n", "<Project />\n", "Directory.Build.props", "imports")]
    [InlineData("Directory.Build.props", "<Project>\n  <Import Project=\"eng/%2e%2e/%2e%2e/Common.props\" />\n</Project>\n", "<Project />\n", "Directory.Build.props", "imports")]
    [InlineData("Directory.Build.props", "<Project>\n  <Import Project=\"/Common.props\" />\n</Project>\n", "<Project />\n", "Directory.Build.props", "imports")]
    [InlineData("Directory.Build.props", "<Project>\n  <Import Project=\"D:\\eng\\Common.props\" />\n</Project>\n", "<Project />\n", "Directory.Build.props", "imports")]
    [InlineData("Directory.Build.props", "<Project>\n  <Import\n</Project>\n", "<Project />\n", "Directory.Build.props", "imports")]
    [InlineData("Directory.Build.props", "<Project>\n  <Import Project=\"eng/Versions.props\" />\n  <Import Project=\"$(MSBuildThisFileDirectory)eng\\Common.props\" />\n  <Import Project=\"$(msbuildthisfiledirectory)/eng/Tools.props\" />\n  <Import Project=\"Sdk.props\" Sdk=\"Microsoft.Build.Traversal\" />\n</Project>\n", "<Project />\n", null, "nearest")]
    [InlineData("src/lib/Directory.Build.props", "<Project>\n  <Import Project=\"$([MSBuild]::GetPathOfFileAbove('Directory.Build.props', '$(MSBuildThisFileDirectory)../'))\" />\n</Project>\n", "<Project />\n", null, "nearest")]
    public async Task AFileABuildLooksForAbove_TakenOut_IsLookedForAsItsReaderLooks(string path, string? before, string after, string? above, string reads)
    {
        using var kit = await Kit.MakeAsync();
        kit.Write("Directory.Build.props", "<Project />\n");
        kit.Write(".config/dotnet-tools.json", "{ \"tools\": {} }\n");

        if (before is not null)
        {
            kit.Write(path, before);
        }

        await kit.CommitAsync("before the item");
        kit.Write(path, after);
        var commit = await kit.CommitAsync("the item");

        var view = await kit.ViewAsync(commit, Kit.Without(kit.Sides(path, before, after)));

        string Why(string file) => reads switch
        {
            "nearest" => $"it is taken away, and a build looks for it above what it builds, where the main checkout holds '{file}' above the copy: the copy would read the main tree's",
            "every" => $"it is taken out, and a build reads every file of its name above what it builds, where the main checkout holds '{file}' above the copy: the copy would read the main tree's too",
            _ => $"it is taken out, and the file of its name a build reads above what it builds may import one above itself, where the main checkout holds '{file}' above the copy: the copy would read the main tree's too",
        };

        IReadOnlyList<(string Path, string Why)> untaken = above is null ? [] : [(path, Why(above))];

        Assert.Equal([path], view.TakenOut);
        Assert.Equal(untaken, view.Untaken.Select(each => (each.Path, each.Why)));
        Assert.Equal(above is null, view.Whole);
        Assert.Equal(before, kit.InCopy(path));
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
    /// The copy is kept between views - what its builds left, which git ignores, is still there - and, where the commit the
    /// tree stands on moves, moved to the new one in place, what its builds left kept, so they stay incremental; made again,
    /// its builds cold, only where it cannot be moved, saying why: here, no longer a worktree, its .git file gone.
    /// </summary>
    /// <param name="unmovable">Whether the copy is no longer a worktree when its commit moves.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheCopy_IsKeptBetweenViews_AndMovedInPlaceWhereItsCommitMoves_MadeAgainOnlyWhereItCannotBe(bool unmovable)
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

        if (unmovable)
        {
            kit.Harness.FileSystem.DeleteDirectory(Path.Combine(view.Copy, ".git", "refs"));
        }

        await kit.ViewAsync(moved, Kit.Without());

        Assert.Equal(!unmovable, File.Exists(built));
        Assert.Equal(
            unmovable ? new[] { "rerun: WARN - the copy red tests are run again in is made again, its builds cold: it stands on no commit, as one whose files were not all written" } : Array.Empty<string>(),
            kit.Harness.StandardError.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => line.TrimEnd('\r')).Where(line => line.Contains("WARN", StringComparison.Ordinal)));
        Assert.Equal(moved, await kit.Harness.GitClient.ResolveCommitAsync(view.Copy, "HEAD", Token));
        Assert.Equal("moved\n", kit.InCopy("e.txt"));
    }

    /// <summary>Taking the copy away leaves neither it nor what kept its commit alive, and asked again finds nothing to take.</summary>
    [Fact]
    public async Task TakingTheCopyAway_LeavesNothing_AndAgainFindsNothing()
    {
        using var kit = await Kit.MakeAsync();
        var view = await kit.ViewAsync(await kit.HeadAsync(), Kit.Without());

        Assert.Null(await kit.Rerun().TakeAwayAsync(kit.Layout, kit.Main, null, Token));
        Assert.False(Directory.Exists(view.Copy));
        Assert.Null(await kit.Harness.WorktreeService.FindCopyAsync(kit.Main, view.Copy, Token));
        Assert.Null(await kit.Rerun().TakeAwayAsync(kit.Layout, kit.Main, null, Token));
    }

    /// <summary>
    /// Once the copy is taken away, what the legs run in it left on hosts goes: asked by the copy's place, the copy gone and
    /// the main tree's lock let go by then, each copy there said - and of no host while the copy is left here.
    /// </summary>
    [Fact]
    public async Task TakingTheCopyAway_TakesWhatItLeftOnHosts_OnceItIsGone()
    {
        using var kit = await Kit.MakeAsync();
        var view = await kit.ViewAsync(await kit.HeadAsync(), Kit.Without());
        var context = new HarnessContext(new HarnessLayout(kit.Main, kit.Main), new Core.Configuration.HarnessConfig());
        var asked = new List<(string Directory, bool Stands)>();
        var left = true;
        var worktrees = Substitute.For<Core.Worktrees.IWorktreeService>();
        _ = worktrees.RemoveCopyAsync(Arg.Any<string>(), Arg.Any<string>()).Returns(call => left
            ? Task.FromResult(Core.Worktrees.WorktreeOutcome.Failed(Core.Results.CommandOutcome.Failed(Core.Results.HarnessExit.CommandFailed, "a file is held")))
            : kit.Harness.WorktreeService.RemoveCopyAsync(call.ArgAt<string>(0), call.ArgAt<string>(1)));
        _ = worktrees.RemoveCopiesOnHostsAsync(Arg.Any<HarnessContext>(), Arg.Any<string>(), Arg.Any<RemovalRecords>(), Arg.Any<CancellationToken>()).Returns(async call =>
        {
            asked.Add((call.ArgAt<string>(1), Directory.Exists(view.Copy)));
            using var _ = await MainTreeWriteLock.TakeAsync(kit.Main, Token);
            return (IReadOnlyList<string>)["ssh pi: removed its copy"];
        });
        var rerun = new RerunTree(worktrees, kit.Harness.GitClient, kit.Harness.FileSystem, kit.Harness.FilePermissions, kit.Harness.Platform, kit.Harness.Output, kit.Harness.OwnTakeOut);

        Assert.NotNull(await rerun.TakeAwayAsync(kit.Layout, context, null, Token));
        Assert.Empty(asked);

        left = false;
        Assert.Null(await rerun.TakeAwayAsync(kit.Layout, context, null, Token));
        Assert.Equal([(view.Copy, false)], asked);
        Assert.Contains("rerun: ssh pi: removed its copy", kit.Harness.StandardError.ToString() + kit.Harness.StandardOutput, StringComparison.Ordinal);
    }

    /// <summary>
    /// A link to nothing that stands where the copy is kept, git recording none there, is taken away as the copy is. Red where
    /// the place is asked by where a link leads, which says the copy is gone and leaves the link.
    /// </summary>
    [Fact]
    public async Task TakingTheCopyAway_TakesALinkToNothingInItsPlace()
    {
        using var kit = await Kit.MakeAsync();
        using var elsewhere = new TempDirectory();
        var gone = Directory.CreateDirectory(elsewhere.Combine("gone")).FullName;
        var copy = kit.Layout.RerunCopy(null);
        Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
        TestLinks.DirectoryLink(copy, gone);
        Directory.Delete(gone);

        Assert.Null(await kit.Rerun().TakeAwayAsync(kit.Layout, kit.Main, null, Token));
        Assert.Equal(PathKind.None, kit.Harness.FileSystem.KindAtName(copy));
    }

    /// <summary>
    /// A copy whose taking away a place the walk cannot see past stopped part way raises the place in the removal's own code
    /// and words, the place carried on - never a warning that the copy is left while the run goes on, nor the bare place with
    /// what the removal said of it lost - for its step to end naming it: 13 where the place alone stopped it, and 13 too
    /// where a removal's failure was met beside the place, for a place among what was met together ends the work refused,
    /// whatever failure it was met beside (KnownCauses.MeaningAmong) - the place carried on either way, never read as git's
    /// that it could not tell of a copy.
    /// </summary>
    [Fact]
    public async Task TheCopysTakingAway_StoppedPartWayByAnUntoldPlace_RaisesIt_NeverWarnsItLeft()
    {
        using var kit = await Kit.MakeAsync();
        var view = await kit.ViewAsync(await kit.HeadAsync(), Kit.Without());
        var untold = new UntoldPathException(view.Copy, Path.GetDirectoryName(view.Copy)!, "this user may not look into");
        var worktrees = Substitute.For<IWorktreeService>();
        _ = worktrees.RemoveCopyAsync(Arg.Any<string>(), Arg.Any<string>())
            .Returns(Task.FromResult(WorktreeOutcome.Failed(Core.Results.KnownCauses.PartWay(untold, Core.Results.HarnessExit.Incomplete).Outcome("stopped part way"))));
        var rerun = new RerunTree(worktrees, kit.Harness.GitClient, kit.Harness.FileSystem, kit.Harness.FilePermissions, kit.Harness.Platform, kit.Harness.Output, new OwnTakeOut(kit.Harness.GitClient, kit.Harness.FileSystem, kit.Harness.FilePermissions));

        var raised = await Assert.ThrowsAsync<Core.Results.HarnessException>(() => rerun.TakeAwayAsync(kit.Layout, kit.Main, null, Token));

        Assert.Equal((Core.Results.HarnessExit.Refused, "stopped part way"), (raised.ExitCode, raised.Message));
        Assert.Same(untold, raised.Untold);
        Assert.True(Directory.Exists(view.Copy));

        var beside = Core.Results.KnownCauses.Beside(new Core.Results.HarnessException(Core.Results.HarnessExit.CommandFailed, "git could not remove the worktree"), untold);
        _ = worktrees.RemoveCopyAsync(Arg.Any<string>(), Arg.Any<string>())
            .Returns(Task.FromResult(WorktreeOutcome.Failed(Core.Results.KnownCauses.PartWay(beside, Core.Results.HarnessExit.Incomplete).Outcome("stopped part way"))));

        var failed = await Assert.ThrowsAsync<Core.Results.HarnessException>(() => rerun.TakeAwayAsync(kit.Layout, kit.Main, null, Token));

        Assert.Equal((Core.Results.HarnessExit.Refused, "stopped part way"), (failed.ExitCode, failed.Message));
        Assert.Same(untold, failed.Untold);
    }

    /// <summary>
    /// A copy whose making a place the walk cannot see past stopped part way - an old copy's taking away first among it - is
    /// refused by the code its making answered (13), its words said, and the place kept as the refusal's cause and carried
    /// on it, for whoever reads the refusal by its meaning to find.
    /// </summary>
    [Fact]
    public async Task TheCopysMaking_StoppedPartWayByAnUntoldPlace_IsRefused_ThePlaceItsCause()
    {
        using var kit = await Kit.MakeAsync();
        var commit = await kit.HeadAsync();
        var copy = kit.Layout.RerunCopy(null);
        var untold = new UntoldPathException(copy, Path.GetDirectoryName(copy)!, "this user may not look into");
        var worktrees = Substitute.For<IWorktreeService>();
        _ = worktrees.FindCopyAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<Core.Git.GitWorktree?>(null));
        _ = worktrees.CreateCopyAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(WorktreeOutcome.Failed(Core.Results.KnownCauses.PartWay(untold, Core.Results.HarnessExit.Incomplete).Outcome("stopped part way"))));
        var rerun = new RerunTree(worktrees, kit.Harness.GitClient, kit.Harness.FileSystem, kit.Harness.FilePermissions, kit.Harness.Platform, kit.Harness.Output, new OwnTakeOut(kit.Harness.GitClient, kit.Harness.FileSystem, kit.Harness.FilePermissions));

        var refused = await Assert.ThrowsAsync<Core.Results.HarnessException>(() => rerun.ViewAsync(kit.Layout, kit.Main, kit.Main, null, commit, Kit.Without(), AnchorIdRules.From(new AnchorSettings()), Token));

        Assert.Equal(Core.Results.HarnessExit.Refused, refused.ExitCode);
        Assert.StartsWith("The copy red tests are run again in could not be made of commit ", refused.Message, StringComparison.Ordinal);
        Assert.EndsWith(": stopped part way.", refused.Message, StringComparison.Ordinal);
        Assert.Same(untold, refused.InnerException);
        Assert.Same(untold, refused.Untold);
        Assert.Same(untold, Core.Results.KnownCauses.Meaning(refused).Untold);
    }

    /// <summary>
    /// A view's look at a path of the tree - a link on its way, then what stands there - is work linear in how deep the
    /// path lies: the one look for a link on the way (<see cref="UnfollowedFiles.LinkOnTheWay"/>), never a walk of the
    /// view's own. Red where it asks each level by its whole path again.
    /// </summary>
    [Fact]
    public void AViewsLookAtAPathDeepInTheTree_IsWorkLinearInHowDeepItLies()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var rerun = new RerunTree(harness.WorktreeService, harness.GitClient, harness.FileSystem, harness.FilePermissions, harness.Platform, harness.Output, new OwnTakeOut(harness.GitClient, harness.FileSystem, harness.FilePermissions));

        LinearWork.Holds(
            depth =>
            {
                var names = Enumerable.Repeat("d", depth).ToArray();
                var tree = Directory.CreateDirectory(temp.Combine($"t{depth}")).FullName;

                Directory.CreateDirectory(Path.Combine([tree, .. names]));

                return () =>
                {
                    var (held, unread) = rerun.HeldAsync(tree, Path.Combine([.. names, "f"]), null, TestContext.Current.CancellationToken).GetAwaiter().GetResult();

                    Assert.Null(held);
                    Assert.Null(unread);
                };
            },
            10);
    }

    /// <summary>
    /// The copy's taking away waits for the main tree's lock as long as the step's stop leaves it, and no longer: a stop that
    /// meets the lock held - a side-task's write or command - ends the wait, and the taking away with it, nothing taken
    /// away: no removal asked, the copy left for the next making or the run's deletion. With the lock free, it is taken
    /// away, once. Red where the wait takes no stop: it is then seen to wait, the lock is let go, and the copy is taken away.
    /// </summary>
    [Fact]
    public async Task TheCopysTakingAway_WaitingForTheTreesLock_EndsWithTheStepsStop_NothingTakenAway()
    {
        using var kit = await Kit.MakeAsync();
        var view = await kit.ViewAsync(await kit.HeadAsync(), Kit.Without());
        var removals = 0;
        var worktrees = Substitute.For<IWorktreeService>();
        _ = worktrees.RemoveCopyAsync(Arg.Any<string>(), Arg.Any<string>()).Returns(call =>
        {
            removals++;
            return kit.Harness.WorktreeService.RemoveCopyAsync(call.ArgAt<string>(0), call.ArgAt<string>(1));
        });
        var rerun = new RerunTree(worktrees, kit.Harness.GitClient, kit.Harness.FileSystem, kit.Harness.FilePermissions, kit.Harness.Platform, kit.Harness.Output, new OwnTakeOut(kit.Harness.GitClient, kit.Harness.FileSystem, kit.Harness.FilePermissions));
        var tree = MainTreeWriteLock.NameFor(kit.Main);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Token);
        await stop.CancelAsync();

        using (var sideTask = MachineWideMutex.TryHold(tree, "a test as a side-task"))
        {
            Assert.NotNull(sideTask);

            // A take whose stop ends its wait never begins to wait; one that does is let go of, so nothing waits for ever.
            var waits = MachineWideHold.WaitBegins(tree);
            var takingAway = Task.Run(() => rerun.TakeAwayAsync(kit.Layout, kit.Main, null, stop.Token), Token);

            await Task.WhenAny(takingAway, waits);
            sideTask.Dispose();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => takingAway);
        }

        Assert.Equal(0, removals);
        Assert.True(Directory.Exists(view.Copy));

        Assert.Null(await rerun.TakeAwayAsync(kit.Layout, kit.Main, null, Token));
        Assert.Equal(1, removals);
        Assert.False(Directory.Exists(view.Copy));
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
            => Rerun(files).ViewAsync(Layout, Main, Main, null, commit, without, AnchorIdRules.From(new AnchorSettings()), Token);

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

        /// <summary>Every file of the main tree's copy, its git directory apart.</summary>
        public IReadOnlyList<string> CopyFiles()
        {
            var copy = Layout.RerunCopy(null);
            return [.. Directory.EnumerateFiles(copy, "*", SearchOption.AllDirectories).Where(file => !file.StartsWith(Path.Combine(copy, ".git") + Path.DirectorySeparatorChar, StringComparison.Ordinal))];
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
