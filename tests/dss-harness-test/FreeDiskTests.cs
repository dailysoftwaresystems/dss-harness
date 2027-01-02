using System.Text.Json.Nodes;
using DssHarness.Core.Agents;
using DssHarness.Core.Build;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Runs;
using DssHarness.Core.Space;
using DssHarness.Core.Sync;
using DssHarness.Core.Worktrees;
using NSubstitute;

namespace DssHarness.Tests;

/// <summary>
/// <c>free-disk</c>: what of a machine's repositories may go, what a person chose of it, and that nothing else ever goes. Every
/// deletion here is of a repository the row made for itself in a folder of its own.
/// </summary>
public sealed partial class FreeDiskTests
{
    private const string Variant = "x86_64-gcc-debug";

    /// <summary>A day no file of a row is older than: thirty days before the row's clock stands.</summary>
    private static readonly DateTime Old = new(2026, 8, 31, 8, 0, 0, DateTimeKind.Utc);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>
    /// What was long not used and can be made again, or whose run is over, is recommended in a repository the person said they do not
    /// keep; the same is only listed, saying why, in one they keep, and in one they never decided on.
    /// </summary>
    /// <param name="kept">What the person said.</param>
    /// <param name="standing">How each item stands.</param>
    /// <param name="why">What the line says against it; null where it is recommended.</param>
    [Theory]
    [InlineData(false, SpaceStanding.Recommended, null)]
    [InlineData(true, SpaceStanding.Listed, "you keep this repository")]
    [InlineData(null, SpaceStanding.Listed, "you have not said yet whether you keep this repository")]
    public async Task WhatIsOldAndOfNoMoreUse_IsRecommended_OnlyWhereItsRepositoryIsSaidNotToBeKept(bool? kept, SpaceStanding standing, string? why)
    {
        using var scene = await Scene.MadeAsync(kept);
        var run = Path.GetDirectoryName(scene.OldRun())!;
        var build = scene.OldBuild();
        var obj = scene.OldOutput("app/app.csproj", "app/obj");

        var listing = await scene.Service.ListAsync([], 14, Token);

        Assert.Empty(listing.Unread);
        Assert.Equal(new[] { run, build, obj }.Order(StringComparer.Ordinal), Scene.Of(listing).Select(item => item.Path).Order(StringComparer.Ordinal));
        Assert.All(Scene.Of(listing), item => Assert.Equal(standing, item.Standing));
        Assert.All(Scene.Of(listing), item => Assert.True(item.Bytes > 0, item.Path));
        Assert.All(Scene.Of(listing), item => Assert.True(why is null || item.Why == why, item.Why));
        Assert.Equal([(scene.Root, kept)], listing.Repositories.Select(repository => (repository.Root, repository.Kept)));
    }

    /// <summary>A repository whose settings do not read is said, its build outputs are listed all the same, and every other is looked in.</summary>
    [Fact]
    public async Task ARepositoryWhoseSettingsDoNotRead_IsSaid_AndTheOthersAreLookedIn()
    {
        using var scene = await Scene.MadeAsync(kept: false);
        using var other = await Scene.MadeAsync(kept: false);
        var obj = scene.OldOutput("app/app.csproj", "app/obj");
        var run = other.OldBuild();

        scene.Write(HarnessLayout.ConfigFileRelative, """{"noSuchKey":1}""");
        scene.Repositories.Decide(other.Root, kept: false);

        var listing = await scene.Service.ListAsync([], 14, Token);

        Assert.Contains(HarnessLayout.ConfigFileName, Assert.Single(listing.Unread), StringComparison.Ordinal);
        Assert.Equal(new[] { obj, run }.Order(StringComparer.Ordinal), Scene.Of(listing).Select(item => item.Path).Order(StringComparer.Ordinal));
    }

    /// <summary>What was used within the days asked for is listed and not recommended.</summary>
    [Fact]
    public async Task WhatWasUsedOfLate_IsNotRecommended()
    {
        using var scene = await Scene.MadeAsync(kept: false);
        scene.OldBuild();

        Assert.Equal(SpaceStanding.Recommended, Assert.Single(Scene.Of(await scene.Service.ListAsync([], 14, Token))).Standing);

        var item = Assert.Single(Scene.Of(await scene.Service.ListAsync([], 60, Token)));

        Assert.Equal((SpaceStanding.Listed, "used within the last 60 day(s)"), (item.Standing, item.Why));
    }

    /// <summary>The chosen items go, and nothing that was not chosen.</summary>
    [Fact]
    public async Task WhatIsChosenGoes_AndNothingElse()
    {
        using var scene = await Scene.MadeAsync(kept: false);
        var run = scene.OldBuild();
        var other = scene.OldBuild();
        var build = scene.OldBuild();
        var obj = scene.OldOutput("app/app.csproj", "app/obj");

        var listing = await scene.Service.ListAsync([], 14, Token);
        var removed = await scene.Service.RemoveAsync(listing.Token, scene.Ids(listing, run, build, obj), Token);

        Assert.All(removed.Removals, removal => Assert.True(removal.Gone, removal.Why));
        Assert.Equal([false, false, false, true], new[] { run, build, obj, other }.Select(Directory.Exists));
        Assert.True(File.Exists(Path.Combine(scene.Root, "app", "app.csproj")));
        Assert.True(File.Exists(ReclaimedBuildNote.PathOf(build)));
    }

    /// <summary>
    /// A tree's runs long over are one item and those of late another; one still going is in use by itself, whatever its age, and
    /// an id of it deletes nothing at all, while the old ones go without it and without those of late.
    /// </summary>
    [Fact]
    public async Task TheRunsOfATree_GoTogether_ButNeverOneStillGoing_NorThoseOfLate()
    {
        using var scene = await Scene.MadeAsync(kept: false);
        var (held, first, second, late) = (scene.OldRun(), scene.OldRun(), scene.OldRun(), scene.OldRun());
        File.SetLastWriteTimeUtc(Path.Combine(late, "held.bin"), scene.Clock.GetUtcNow().UtcDateTime.AddDays(-1));
        Assert.True((await scene.Ownership.ClaimAsync(held, RunId.New(), cancellationToken: Token)).Taken);

        var listing = await scene.Service.ListAsync([], 14, Token);
        var old = scene.Named(listing, RunRecordsSpace.Old);

        Assert.Equal((SpaceStanding.Recommended, 6000L), (old.Standing, old.Bytes));
        Assert.Equal((SpaceStanding.Listed, 3000L), (scene.Named(listing, RunRecordsSpace.Late).Standing, scene.Named(listing, RunRecordsSpace.Late).Bytes));
        Assert.Equal(SpaceStanding.InUse, scene.At(listing, held).Standing);

        var refused = await Assert.ThrowsAsync<HarnessException>(() => scene.Service.RemoveAsync(listing.Token, [old.IdOn(listing.Machine), .. scene.Ids(listing, held)], Token));

        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.EndsWith("Nothing was deleted.", refused.Message, StringComparison.Ordinal);
        Assert.True(Directory.Exists(first));

        var removal = Assert.Single((await scene.Service.RemoveAsync(listing.Token, [old.IdOn(listing.Machine)], Token)).Removals);

        Assert.True(removal.Gone, removal.Why);
        Assert.Equal([false, false, true, true], new[] { first, second, held, late }.Select(Directory.Exists));
    }

    /// <summary>What a run took since the listing is left, saying so, and the rest goes on.</summary>
    [Fact]
    public async Task WhatARunTookSinceTheListing_IsLeft_AndTheRestGoes()
    {
        using var scene = await Scene.MadeAsync(kept: false);
        var (held, free) = (scene.OldRun(), scene.OldRun());
        var listing = await scene.Service.ListAsync([], 14, Token);
        Assert.True((await scene.Ownership.ClaimAsync(held, RunId.New(), cancellationToken: Token)).Taken);

        var removal = Assert.Single((await scene.Service.RemoveAsync(listing.Token, [scene.Named(listing, RunRecordsSpace.Old).IdOn(listing.Machine)], Token)).Removals);

        Assert.False(removal.Gone);
        Assert.Contains($"{Path.GetFileName(held)}: its run is still going", removal.Why, StringComparison.Ordinal);
        Assert.Equal([true, false], new[] { held, free }.Select(Directory.Exists));
    }

    /// <summary>A folder a link took the place of since the listing is left, and what the link leads to stands whole.</summary>
    [Fact]
    public async Task ALinkPutInAnItemsPlace_IsNeverFollowed()
    {
        using var scene = await Scene.MadeAsync(kept: false);
        using var elsewhere = new TempDirectory();
        var obj = scene.OldOutput("app/app.csproj", "app/obj");
        var precious = elsewhere.WriteFile("precious.txt", "work");
        var listing = await scene.Service.ListAsync([], 14, Token);

        Directory.Delete(obj, recursive: true);
        scene.Harness.FileSystem.CreateDirectoryLink(obj, elsewhere.Path);

        var removal = Assert.Single((await scene.Service.RemoveAsync(listing.Token, scene.Ids(listing, obj), Token)).Removals);

        Assert.False(removal.Gone);
        Assert.StartsWith("a link stands on the way to it now", removal.Why, StringComparison.Ordinal);
        Assert.Equal("work", File.ReadAllText(precious));
    }

    /// <summary>
    /// Of what git ignores only a folder a project file git holds stands beside is an item; packages with no lock file beside them are
    /// never recommended, for the same ones may not be found again; and a person's own ignored folder is no item at all.
    /// </summary>
    [Fact]
    public async Task OfWhatGitIgnores_OnlyABuildsOutputIsAnItem_AndPackagesWithNoLockFileAreNotRecommended()
    {
        using var scene = await Scene.MadeAsync(kept: false);
        scene.Write("web/package.json", "{}");
        scene.Write("locked/package.json", "{}");
        scene.Write("locked/package-lock.json", "{}");
        var unlocked = scene.OldFolder("web/node_modules");
        var locked = scene.OldFolder("locked/node_modules");
        scene.OldFolder("private");
        scene.OldFolder("nowhere/obj");
        await scene.CommitAsync();

        var listing = await scene.Service.ListAsync([], 14, Token);

        Assert.Equal(new[] { locked, unlocked }.Order(StringComparer.Ordinal), Scene.Of(listing).Select(item => item.Path).Order(StringComparer.Ordinal));
        Assert.Equal(SpaceStanding.Recommended, scene.At(listing, locked).Standing);
        Assert.Equal((SpaceStanding.Listed, "no file git holds beside 'web/package.json' says which packages to fetch again"), (scene.At(listing, unlocked).Standing, scene.At(listing, unlocked).Why));
    }

    /// <summary>A worktree with work that is not committed is in use, in the words its own deletion is refused by; a clean one may go, by that deletion.</summary>
    [Fact]
    public async Task AWorktreeWithUncommittedWork_CannotBeChosen_AndACleanOneGoesAsItsDeletionTakesIt()
    {
        using var scene = await Scene.MadeAsync(kept: false);
        var dirty = await scene.WorktreeAsync("dirty");
        var clean = await scene.WorktreeAsync("clean");
        File.WriteAllText(Path.Combine(dirty, "work.txt"), "not committed");

        var listing = await scene.Service.ListAsync([], 0, Token);

        Assert.Equal(SpaceStanding.InUse, scene.Named(listing, "dirty").Standing);
        Assert.NotEqual(SpaceStanding.InUse, scene.Named(listing, "clean").Standing);

        var removal = Assert.Single((await scene.Service.RemoveAsync(listing.Token, [scene.Named(listing, "clean").IdOn(listing.Machine)], Token)).Removals);

        Assert.True(removal.Gone, removal.Why);
        Assert.False(Directory.Exists(clean));
        Assert.True(File.Exists(Path.Combine(dirty, "work.txt")));
    }

    /// <summary>
    /// A worktree git records that this tool did not make is an item too: in use where its work is uncommitted or on no branch, and gone,
    /// with git's record of it, where a branch keeps it all.
    /// </summary>
    [Fact]
    public async Task AWorktreeOfGitsOwn_IsAnItem_AndGoesOnlyWhereABranchKeepsItsWork()
    {
        using var scene = await Scene.MadeAsync(kept: false);
        using var beside = new TempDirectory();
        string[] names = ["kept", "dirty", "loose", "noted"];

        foreach (var name in names)
        {
            Assert.True((await scene.GitAsync("worktree", "add", "-q", "-b", name, beside.Combine(name))).Succeeded);
        }

        File.WriteAllText(beside.Combine("dirty", "work.txt"), "not committed");

        // What git ignores is no change to it, and goes with the worktree all the same: a build's is made again, and a person's is not.
        foreach (var (name, folder) in new[] { ("kept", "app/obj"), ("noted", "private") })
        {
            var held = Path.Combine(beside.Combine(name), folder.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(held);
            File.WriteAllText(Path.Combine(held, "held.txt"), "held");
        }
        Assert.True((await scene.GitAsync("-C", beside.Combine("loose"), "checkout", "-q", "--detach")).Succeeded);
        Assert.True((await scene.GitAsync("-C", beside.Combine("loose"), "commit", "-q", "--allow-empty", "-m", "on no branch")).Succeeded);

        var listing = await scene.Service.ListAsync([], 0, Token);
        var made = listing.Items.Where(item => item.Kind == SpaceKind.GitWorktree).ToDictionary(item => Path.GetFileName(item.Path));

        Assert.Equal(names.Order(StringComparer.Ordinal), made.Keys.Order(StringComparer.Ordinal));
        Assert.Equal((SpaceStanding.InUse, "it holds 1 changed file not committed"), (made["dirty"].Standing, made["dirty"].Why));
        Assert.Equal((SpaceStanding.InUse, "it holds 1 commit on no branch or tag"), (made["loose"].Standing, made["loose"].Why));
        Assert.Equal(SpaceStanding.InUse, made["noted"].Standing);
        Assert.StartsWith("it holds what git ignores and nothing makes again: 'private", made["noted"].Why, StringComparison.Ordinal);
        Assert.NotEqual(SpaceStanding.InUse, made["kept"].Standing);

        var removal = Assert.Single((await scene.Service.RemoveAsync(listing.Token, [made["kept"].IdOn(listing.Machine)], Token)).Removals);

        Assert.Equal((true, null), (removal.Gone, removal.Why));
        Assert.Equal([false, true, true, true], names.Select(name => Directory.Exists(beside.Combine(name))));
        Assert.DoesNotContain("/kept", (await scene.GitAsync("worktree", "list")).StandardOutput.Replace('\\', '/'), StringComparison.Ordinal);
    }

    /// <summary>
    /// A whole repository may go only where nothing of it is lost: each thing it alone holds is said and keeps it, and with none of
    /// them it is listed, never recommended, and goes whole.
    /// </summary>
    /// <param name="holds">What it holds.</param>
    /// <param name="why">What is said of it.</param>
    [Theory]
    [InlineData("nothing", null)]
    [InlineData("a file", "it holds 1 changed file not committed")]
    [InlineData("a commit", "it holds 1 commit on no remote")]
    [InlineData("a stash", "a stash")]
    [InlineData("a secret", "it holds what git ignores and nothing makes again: 'private")]
    [InlineData("a borrower", "borrows its objects, and would lose them")]
    public async Task AWholeRepository_GoesOnlyWhereItAloneHoldsNothing_AndIsNeverRecommended(string holds, string? why)
    {
        using var scene = await Scene.MadeAsync(kept: false);
        using var clones = new TempDirectory();
        var clone = clones.Combine("clone");
        Assert.True((await scene.GitAsync("clone", "-q", scene.Root, clone)).Succeeded);
        Directory.CreateDirectory(Path.Combine(clone, "app", "obj"));
        File.WriteAllText(Path.Combine(clone, "app", "obj", "made.txt"), "made again");

        switch (holds)
        {
            case "a file":
                File.WriteAllText(Path.Combine(clone, "work.txt"), "work");
                break;
            case "a commit":
                Assert.True((await scene.GitAsync("-C", clone, "-c", "user.name=A", "-c", "user.email=a@example.invalid", "commit", "-q", "--allow-empty", "-m", "here alone")).Succeeded);
                break;
            case "a stash":
                File.AppendAllText(Path.Combine(clone, "app", "app.csproj"), "\n");
                Assert.True((await scene.GitAsync("-C", clone, "stash", "-q")).Succeeded);
                break;
            case "a secret":
                Directory.CreateDirectory(Path.Combine(clone, "private"));
                File.WriteAllText(Path.Combine(clone, "private", "key.txt"), "mine");
                break;
            case "a borrower":
                Assert.True((await scene.GitAsync("clone", "-q", "--shared", clone, clones.Combine("borrower"))).Succeeded);
                break;
        }

        scene.Repositories.Decide(clone, kept: false);

        var listing = await scene.Service.ListAsync([clones.Path], 0, Token);
        var item = listing.Items.Single(item => item.Kind == SpaceKind.Repository && item.Path == clone);

        Assert.Equal(why is null ? SpaceStanding.Listed : SpaceStanding.InUse, item.Standing);
        Assert.Contains(why ?? "only you know whether you are done with it", item.Why, StringComparison.Ordinal);
        Assert.Equal(why is not null && !why.StartsWith("borrows", StringComparison.Ordinal) ? "not measured" : DssHarness.Core.FileSystem.DiskSpace.Size(item.Bytes!.Value), SpaceDigest.Size(item));

        if (why is null)
        {
            // Work come since the listing keeps it still.
            File.WriteAllText(Path.Combine(clone, "late.txt"), "late");
            Assert.Equal("it holds 1 changed file not committed", Assert.Single((await scene.Service.RemoveAsync(listing.Token, [item.IdOn(listing.Machine)], Token)).Removals).Why);
            File.Delete(Path.Combine(clone, "late.txt"));

            var removal = Assert.Single((await scene.Service.RemoveAsync(listing.Token, [item.IdOn(listing.Machine)], Token)).Removals);
            Assert.True(removal.Gone, removal.Why);
        }

        Assert.Equal(why is not null, Directory.Exists(clone));
        Assert.True(Directory.Exists(scene.Root));
    }

    /// <summary>
    /// A copy a sync made is found beside a place that is known, by the marker in it and under any name; one that says it is of a
    /// repository the person keeps is not recommended; a folder a sync took over from somebody, or with no marker, is no copy.
    /// </summary>
    [Fact]
    public async Task ACopyASyncMade_IsFoundByItsMarker_AndGoesWhole()
    {
        using var scene = await Scene.MadeAsync(kept: false);
        using var elsewhere = new TempDirectory();
        var known = elsewhere.Combine("known");
        var transport = scene.Harness.LocalTransport;
        var (stray, taken, plain) = (elsewhere.Combine("any-name"), elsewhere.Combine("taken"), elsewhere.Combine("plain"));

        Directory.CreateDirectory(known);
        Directory.CreateDirectory(taken);
        File.WriteAllText(Path.Combine(taken, "somebody.txt"), "somebody's");
        Directory.CreateDirectory(plain);
        await transport.CreateRootAsync(stray, CopyMark.Complete, Token);
        File.WriteAllText(Path.Combine(stray, "synced.txt"), "synced");
        await transport.CreateRootAsync(taken, CopyMark.AdoptionStopped, Token);

        foreach (var file in Directory.EnumerateFiles(stray, "*", SearchOption.AllDirectories))
        {
            File.SetLastWriteTimeUtc(file, Old);
        }

        scene.Repositories.Decide(known, kept: false);

        var listing = await scene.Service.ListAsync([], 0, Token);
        var item = Assert.Single(listing.Items, item => item.Kind == SpaceKind.SyncedCopy);

        Assert.Equal((stray, SpaceStanding.Recommended), (item.Path, item.Standing));

        var removal = Assert.Single((await scene.Service.RemoveAsync(listing.Token, [item.IdOn(listing.Machine)], Token)).Removals);

        Assert.True(removal.Gone, removal.Why);
        Assert.Equal([false, true, true], new[] { stray, taken, plain }.Select(Directory.Exists));
    }

    /// <summary>The one folder .NET writes every project's outputs to is an item under whatever name; with a file of another's in it, it is not recommended.</summary>
    /// <param name="other">Whether it holds something no build put there.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheArtifactsFolderOfDotNet_IsAnItem_ByWhatIsInIt(bool other)
    {
        using var scene = await Scene.MadeAsync(kept: false);
        scene.Write("Directory.Build.props", "<Project />");
        File.AppendAllText(Path.Combine(scene.Root, ".gitignore"), "\nmade/\n");
        await scene.CommitAsync();
        File.SetLastWriteTimeUtc(scene.Write("made/obj/app/project.assets.json", "{}"), Old);
        scene.OldFolder("made/bin/app/release");

        if (other)
        {
            scene.OldFolder("made/notes");
        }

        var item = scene.At(await scene.Service.ListAsync([], 14, Token), Path.Combine(scene.Root, "made"));

        Assert.Equal((SpaceKind.BuildOutput, other ? SpaceStanding.Listed : SpaceStanding.Recommended), (item.Kind, item.Standing));
        Assert.Equal(other ? "it holds 'notes' too, which no build of .NET's put there" : "its build makes it again", item.Why);
    }

    /// <summary>A listing is acted on only while it is less than a day old, and no repository was marked since; nothing goes otherwise.</summary>
    /// <param name="ended">What ended it.</param>
    [Theory]
    [InlineData("a day")]
    [InlineData("a mark")]
    public async Task AListingThatNoLongerStands_DeletesNothing(string ended)
    {
        using var scene = await Scene.MadeAsync(kept: false);
        var run = scene.OldBuild();
        var listing = await scene.Service.ListAsync([], 14, Token);

        switch (ended)
        {
            case "a day":
                scene.Clock.Advance(TimeSpan.FromDays(1));
                break;
            default:
                scene.Repositories.Decide(scene.Root, kept: true);
                break;
        }

        var refused = await Assert.ThrowsAsync<HarnessException>(() => scene.Service.RemoveAsync(listing.Token, scene.Ids(listing, run), Token));

        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.EndsWith("List again and choose from that listing. Nothing was deleted.", refused.Message, StringComparison.Ordinal);
        Assert.True(Directory.Exists(run));
    }

    /// <summary>An item keeps its id from one listing to the next, however many stand before it, and an id no item has deletes nothing.</summary>
    [Fact]
    public async Task AnId_IsItsItemsInEveryListing_AndNoOthers()
    {
        using var scene = await Scene.MadeAsync(kept: false);
        var run = scene.OldBuild();
        var first = await scene.Service.ListAsync([], 14, Token);
        var other = scene.OldBuild();
        var second = await scene.Service.ListAsync([], 14, Token);

        Assert.Equal(scene.Ids(first, run), scene.Ids(second, run));
        Assert.NotEqual(scene.Ids(second, run), scene.Ids(second, other));
        Assert.Equal(HarnessExit.UsageError, (await Assert.ThrowsAsync<HarnessException>(() => scene.Service.RemoveAsync(second.Token, ["000000000000", .. scene.Ids(second, run)], Token))).ExitCode);
        Assert.True(Directory.Exists(run));
    }

    /// <summary>
    /// A listing walks each folder once, however many items and repositories lie in one another - a build in a repository in another's
    /// ignored folder - and each is still told whole.
    /// </summary>
    [Fact]
    public async Task EachFolder_IsWalkedOnce_HoweverManyItemsLieInOneAnother()
    {
        using var scene = await Scene.MadeAsync(kept: false);
        var files = new Listed(scene.Harness.FileSystem);
        scene.Write("a/one.bin", "1234");
        scene.Write("a/inner/two.bin", "12345678");
        scene.Write("a/inner/build/three.bin", "12");
        string Place(string relative) => Path.Combine(scene.Root, relative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Place("a/inner/.git"));
        var measures = new FolderMeasures();

        Assert.Equal(2, measures.Of(files, Place("a/inner/build"), Token).Bytes);
        Assert.Equal(14, measures.Of(files, Place("a"), Token).Bytes);
        Assert.Equal(10, measures.Of(files, Place("a/inner"), Token).Bytes);

        // The repository's own folder is listed once more, as it is met: its listing is what tells it is one.
        Assert.Equal(new[] { Place("a"), Place("a/inner"), Place("a/inner"), Place("a/inner/.git"), Place("a/inner/build") }, files.Listings.Order(StringComparer.Ordinal));
    }

    /// <summary>The real file system, telling each folder a measure lists.</summary>
    private sealed class Listed(DssHarness.Core.FileSystem.IFileSystem inner) : PassThroughFileSystem(inner)
    {
        public System.Collections.Concurrent.ConcurrentQueue<string> Listings { get; } = [];

        public override (IReadOnlyList<DssHarness.Core.FileSystem.WrittenFile> Files, IReadOnlyList<string> Directories) ListWritten(string path)
        {
            Listings.Enqueue(path);
            return base.ListWritten(path);
        }
    }

    /// <summary>
    /// A listing of many is read by its largest, each a line, and by one line for the smaller of a kind that stand alike, which chooses
    /// all of them: no item is on none, what is in use has no number, and one whose size is not known stands first.
    /// </summary>
    [Fact]
    public async Task ALongListing_ShowsTheLargest_AndSumsTheSmallerByTheirKind()
    {
        using var scene = await Scene.MadeAsync(kept: false);
        SpaceItem Item(SpaceKind kind, int at, long? bytes, SpaceStanding standing = SpaceStanding.Listed) => new(scene.Root, kind, Path.Combine(scene.Root, $"{kind}{at}"), "one", bytes, null, standing, "it may");
        SpaceItem[] items =
        [
            Item(SpaceKind.Build, 0, null),
            .. Enumerable.Range(1, 40).Select(at => Item(SpaceKind.Build, at, 1000 * at)),
            .. Enumerable.Range(1, 9).Select(at => Item(SpaceKind.Graph, at, at)),
            Item(SpaceKind.LegCopy, 1, 5, SpaceStanding.InUse),
        ];
        var listing = new FreeDiskListing("token", "machine", scene.Clock.GetUtcNow(), 14, [], items, []);

        var (free, held) = SpaceDigest.Of(listing.Choices(), scene.Service.BytesOf);

        Assert.Equal(SpaceDigest.Largest + 2, free.Count);
        Assert.Null(free[0].Choices[0].Item.Bytes);
        Assert.Equal((40_000, false), (free[1].Bytes, free[1].Together));
        Assert.Equal([(SpaceKind.Build, 11, 66_000), (SpaceKind.Graph, 9, 45L)], free.TakeLast(2).Select(line => (line.Choices[0].Item.Kind, line.Choices.Count, line.Bytes)));
        Assert.Equal(items.Length, free.Concat(held).Sum(line => line.Choices.Count));

        var lines = FreeDiskReports.Lines(listing, scene.Service.BytesOf);

        Assert.StartsWith("     1     not known", lines[0], StringComparison.Ordinal);
        Assert.Contains(lines, line => line.StartsWith("     -", StringComparison.Ordinal) && line.Contains("LegCopy1", StringComparison.Ordinal));
        Assert.Contains(lines, line => line.Contains("9 smaller item(s) of kind Graph", StringComparison.Ordinal));
    }

    /// <summary>What lies in an item is counted with it once.</summary>
    [Fact]
    public async Task WhatLiesInAnotherItem_IsCountedOnce()
    {
        using var scene = await Scene.MadeAsync(kept: false);
        SpaceItem Item(string path, long bytes) => new(scene.Root, SpaceKind.Build, Path.Combine(scene.Root, path), path, bytes, null, SpaceStanding.Listed, "it may");

        Assert.Equal(17, scene.Service.BytesOf([Item("a/inside", 4), Item("a", 10), Item("ab", 7)]));
    }

    /// <summary>A repository a command ran in is found by that alone, and one below a folder that is named; a worktree's or a submodule's <c>.git</c> file makes none.</summary>
    [Fact]
    public async Task ARepository_IsFoundByACommandThatRanInIt_OrBelowANamedFolder()
    {
        using var scene = await Scene.MadeAsync(kept: false);
        using var folder = new TempDirectory();
        var below = folder.Combine("work", "other");
        folder.WriteFile(Path.Combine("work", "part", ".git"), "gitdir: elsewhere");
        Directory.CreateDirectory(below);
        await scene.Harness.RunGitAsync(below, ["init", "--quiet", "."], Token);

        Assert.Equal([scene.Root], (await scene.Service.ListAsync([], 14, Token)).Repositories.Select(repository => repository.Root));
        Assert.Equal(
            new[] { scene.Root, below }.Order(StringComparer.Ordinal),
            (await scene.Service.ListAsync([folder.Path], 14, Token)).Repositories.Select(repository => repository.Root));
    }

    /// <summary>A repository gone from the machine leaves the record as it is next written, but one the person decided on, whose disk may only be away.</summary>
    [Fact]
    public async Task ARepositoryThatIsGone_LeavesTheRecord_ButOneThePersonDecidedOn()
    {
        using var scene = await Scene.MadeAsync(kept: false);
        string seen, decided;

        using (var gone = new TempDirectory())
        using (var away = new TempDirectory())
        {
            (seen, decided) = (Path.GetFileName(gone.Path), Path.GetFileName(away.Path));
            scene.Repositories.Seen(gone.Path);
            scene.Repositories.Decide(away.Path, kept: true);
            Assert.Contains(seen, scene.Recorded, StringComparison.Ordinal);
        }

        scene.Repositories.Decide(scene.Root, kept: false);

        Assert.DoesNotContain(seen, scene.Recorded, StringComparison.Ordinal);
        Assert.Contains(decided, scene.Recorded, StringComparison.Ordinal);
        Assert.Equal([scene.Root], scene.Repositories.All().Select(repository => repository.Root));
    }

    /// <summary>What a person types to choose: numbers and ranges, each once; anything else chooses nothing and says which part.</summary>
    /// <param name="typed">What was typed.</param>
    /// <param name="picked">The numbers; null where it does not read.</param>
    [Theory]
    [InlineData("1,3-5", new[] { 1, 3, 4, 5 })]
    [InlineData(" 2 2,1 ", new[] { 1, 2 })]
    [InlineData("7", new[] { 7 })]
    [InlineData("8", null)]
    [InlineData("0", null)]
    [InlineData("5-3", null)]
    [InlineData("1-2-3", null)]
    [InlineData("-1", null)]
    [InlineData("1,x", null)]
    [InlineData("all", null)]
    public void WhatIsTyped_ChoosesTheseNumbers_OrNone(string typed, int[]? picked)
    {
        Assert.Equal(picked, ItemPick.Read(typed, 7, out var problem));
        Assert.Equal(picked is null, problem.Length > 0);
    }

    /// <summary>
    /// At a terminal the person is asked once which repositories they keep, then what to delete, then for one yes with the total;
    /// only a yes deletes, and what they said of the repositories is asked no more.
    /// </summary>
    /// <param name="answer">What they answer to the last question.</param>
    /// <param name="deletes">Whether that deletes.</param>
    [Theory]
    [InlineData("yes", true)]
    [InlineData("y", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public async Task AtATerminal_ItAsksWhatIsKept_ThenWhatToDelete_AndOnlyAYesDeletes(string? answer, bool deletes)
    {
        using var scene = await Scene.MadeAsync(kept: null);
        var run = scene.OldBuild();

        var outcome = await scene.Command.RunAsync(Asked(new Queue<string?>(["none", "recommended", answer]).Dequeue), Token);

        Assert.True(outcome.Succeeded, outcome.Message);
        Assert.Equal(!deletes, Directory.Exists(run));
        Assert.Equal(false, Assert.Single(scene.Repositories.All()).Kept);
        Assert.Contains("This cannot be undone.", scene.Harness.StandardOutput.ToString(), StringComparison.Ordinal);

        // Asked of the repositories no more: the first line typed answers what to delete.
        var again = await scene.Command.RunAsync(Asked(new Queue<string?>([""]).Dequeue), Token);
        Assert.StartsWith("nothing was deleted", again.Message, StringComparison.Ordinal);
    }

    /// <summary>With nobody at a terminal it lists and deletes nothing, saying first which repositories were never decided on; the document names each item by the id a deletion takes.</summary>
    [Fact]
    public async Task WithNobodyAtATerminal_ItListsAlone_AndADeletionTakesTheIdsItGave()
    {
        using var scene = await Scene.MadeAsync(kept: null);
        var run = scene.OldBuild();

        var lines = await scene.Command.RunAsync(Asked(typed: null), Token);
        Assert.StartsWith("You have not said yet whether you keep this repository", lines.Details![0], StringComparison.Ordinal);
        Assert.True(Directory.Exists(run));

        var listed = JsonNode.Parse(Assert.Single((await scene.Command.RunAsync(Asked(typed: null) with { Json = true }, Token)).Data))!;
        Assert.Equal([scene.Root], listed["undecided"]!.AsArray().Select(root => root!.GetValue<string>()));

        var deleted = await scene.Command.RunAsync(
            Asked(typed: null) with { Listing = listed["listing"]!.GetValue<string>(), Delete = [listed["items"]!.AsArray().Single(item => (string?)item!["path"] == run)!["id"]!.GetValue<string>()], Json = true },
            Token);

        Assert.True(deleted.Succeeded, deleted.Message);
        Assert.False(Directory.Exists(run));
    }

    /// <summary>A command taken for an agent's deletes nothing and marks nothing; it may list.</summary>
    [Fact]
    public async Task UnderAnAgent_NothingIsDeletedOrMarked()
    {
        using var scene = await Scene.MadeAsync(kept: false);
        var run = scene.OldBuild();
        var listing = await scene.Service.ListAsync([], 14, Token);
        var agents = scene.CommandWith(name => name == AgentChildEnvironment.AgentMarker ? "1" : null);

        foreach (var call in new[]
        {
            Asked(typed: null) with { Listing = listing.Token, Delete = scene.Ids(listing, run) },
            Asked(typed: null) with { Keep = [scene.Root] },
            Asked(typed: () => "recommended"),
        })
        {
            Assert.Equal(HarnessExit.Refused, (await agents.RunAsync(call, Token)).ExitCode);
        }

        Assert.True((await agents.RunAsync(Asked(typed: null), Token)).Succeeded);
        Assert.True(Directory.Exists(run));
        Assert.Equal(false, Assert.Single(scene.Repositories.All()).Kept);
    }

    /// <summary>A mark is of a repository's main checkout alone, and is told back.</summary>
    [Fact]
    public async Task AMark_IsOfAMainCheckoutAlone()
    {
        using var scene = await Scene.MadeAsync(kept: false);

        Assert.Equal(HarnessExit.UsageError, (await scene.Command.RunAsync(Asked(typed: null) with { Keep = [Path.Combine(scene.Root, "app")] }, Token)).ExitCode);
        Assert.True((await scene.Command.RunAsync(Asked(typed: null) with { Keep = [scene.Root] }, Token)).Succeeded);
        Assert.Equal(true, Assert.Single(scene.Repositories.All()).Kept);
    }

    /// <summary>
    /// Every machine the repositories declare is asked, side by side and each once: its items are chosen with this machine's, each by
    /// an id that names its machine, and a deletion goes to the machine an item is on and takes no other's there.
    /// </summary>
    [Fact]
    public async Task OnAllMachines_EachItemIsDeletedOnItsOwn_AndNothingElse()
    {
        using var here = await Scene.MadeAsync(kept: false);
        using var there = await Scene.MadeAsync(kept: false, machine: "another");
        here.Declare(("vps", there.Root), ("alias", there.Root), ("silent", "/srv/copy"));
        here.Hosts["vps"] = there;
        here.Hosts["alias"] = there;
        var mine = here.OldBuild();
        var theirs = there.OldBuild();
        var left = there.OldBuild();

        var listing = await here.Service.ListAsync([], 14, Token, [SpaceMachines.All]);

        Assert.Equal(["ssh alias", "ssh silent", "ssh vps"], listing.Machines.Select(machine => machine.Host));
        Assert.Equal("ssh silent cannot be asked: no route to it", listing.Machines[1].Why);
        Assert.Equal("it is ssh alias, listed already", listing.Machines[2].Why);
        Assert.All(listing.Machines, machine => Assert.Equal(here.Root, machine.ReachedBy));

        var chosen = listing.Choices().Where(choice => choice.Item.Path == mine || choice.Item.Path == theirs).ToList();
        Assert.Equal([null, "ssh alias"], chosen.Select(choice => choice.Host));

        var removed = await here.Service.RemoveAsync(listing.Token, [.. chosen.Select(choice => choice.Id)], Token);

        Assert.All(removed.Removals, removal => Assert.True(removal.Gone, removal.Why));
        Assert.Equal([false, false, true], new[] { mine, theirs, left }.Select(Directory.Exists));
    }

    /// <summary>
    /// A listing made on a host since takes nothing from the one this machine chose from: what was chosen goes, as it does where a
    /// host is asked under two names at once. One past its day is gone with the next made there, said of each item, and nothing goes.
    /// </summary>
    [Fact]
    public async Task AListingMadeOnAHostSince_TakesNothingFromTheOneChosenFrom_UntilItsDayIsOver()
    {
        using var here = await Scene.MadeAsync(kept: false);
        using var there = await Scene.MadeAsync(kept: false, machine: "another");
        here.Declare(("vps", there.Root));
        here.Hosts["vps"] = there;
        var (theirs, left) = (there.OldBuild(), there.OldBuild());
        var listing = await here.Service.ListAsync([], 14, Token, ["ssh vps"]);
        _ = await there.Service.ListAsync([], 14, Token);

        Assert.True((await RemovedAsync(theirs)).Gone);
        Assert.False(Directory.Exists(theirs));

        there.Listings.ForEach(file => File.SetLastWriteTimeUtc(file, Old));
        var next = await there.Service.ListAsync([], 14, Token);
        var removal = await RemovedAsync(left);

        Assert.Equal([$"{next.Token}.json"], there.Listings.Select(Path.GetFileName));
        Assert.False(removal.Gone);
        Assert.Contains("names no listing that stands on this machine", removal.Why, StringComparison.Ordinal);
        Assert.True(Directory.Exists(left));

        async Task<SpaceRemoval> RemovedAsync(string path)
            => Assert.Single((await here.Service.RemoveAsync(listing.Token, [listing.Choices().Single(choice => choice.Item.Path == path).Id], Token)).Removals);
    }

    /// <summary>A copy a host keeps of a repository of this machine is kept there where the repository is kept here, whatever the host's own record says.</summary>
    [Fact]
    public async Task ACopyOfAKeptRepository_IsNeverRecommendedOnItsHost()
    {
        using var here = await Scene.MadeAsync(kept: true);
        using var there = await Scene.MadeAsync(kept: false, machine: "another");
        here.Declare(("vps", there.Root));
        here.Hosts["vps"] = there;
        var theirs = there.OldBuild();

        var listing = await here.Service.ListAsync([], 14, Token, ["ssh vps"]);
        var item = listing.Choices().Single(choice => choice.Item.Path == theirs).Item;

        Assert.Equal((SpaceStanding.Listed, "you keep this repository"), (item.Standing, item.Why));
    }

    /// <summary>A copy whose tree is gone from this machine is one item, whole, and goes by the removal that owns such copies, that one alone.</summary>
    [Fact]
    public async Task ACopyOfATreeGoneFromHere_GoesWhole_ByTheOwnerOfThatRemoval()
    {
        using var here = await Scene.MadeAsync(kept: false);
        using var there = await Scene.MadeAsync(kept: null, machine: "another");
        here.Declare(("vps", "/srv/none"));
        here.Hosts["vps"] = there;
        there.OldBuild();
        here.KeepsCopy(new HostCopyEntry("gone", "ssh vps", there.Root, Path.Combine(here.Root, "gone")));

        var listing = await here.Service.ListAsync([], 0, Token, ["ssh vps"]);
        var choice = Assert.Single(listing.Choices(), choice => choice.Host is not null);

        Assert.Equal((SpaceKind.HostCopy, there.Root), (choice.Item.Kind, choice.Item.Path));
        Assert.True(Assert.Single((await here.Service.RemoveAsync(listing.Token, [choice.Id], Token)).Removals).Gone);
        Assert.Equal([there.Root], here.CopiesRemoved.Asked);
        Assert.Single(there.Asked);
    }

    /// <summary>A machine no repository declares is refused by name, and none is asked.</summary>
    [Fact]
    public async Task AMachineNoRepositoryDeclares_IsRefused_NamingThoseThatAre()
    {
        using var here = await Scene.MadeAsync(kept: false);
        here.Declare(("vps", "/srv/copy"));

        var refused = await Assert.ThrowsAsync<HarnessException>(() => here.Service.ListAsync([], 14, Token, ["ssh nobody"]));

        Assert.Equal((HarnessExit.UsageError, "No repository found declares 'ssh nobody': the machines declared are 'ssh vps'."), (refused.ExitCode, refused.Message));
    }

    /// <summary>A repository of a host the person never decided on is asked about with this machine's, and marked on the host.</summary>
    [Fact]
    public async Task ARepositoryOfAHost_IsMarkedThere_AsThePersonSays()
    {
        using var here = await Scene.MadeAsync(kept: false);
        using var there = await Scene.MadeAsync(kept: null, machine: "another");
        here.Declare(("vps", "/srv/none"));
        here.Hosts["vps"] = there;
        there.OldBuild();

        _ = await here.Command.RunAsync(Asked(new Queue<string?>(["1", ""]).Dequeue) with { Machines = ["ssh vps"] }, Token);

        Assert.Equal(true, Assert.Single(there.Repositories.All()).Kept);
        Assert.Equal(false, Assert.Single(here.Repositories.All()).Kept);
    }

    private static FreeDiskCall Asked(Func<string?>? typed) => new([], 14, [], [], null, [], Json: false, typed);

    /// <summary>One repository of a row's own, recorded as one a command ran in, and the command over it.</summary>
    private sealed partial class Scene : IDisposable
    {
        private readonly TempDirectory _temp = new();
        private readonly TempDirectory _state = new();

        private readonly SpaceMachines _machines;

        private Scene(string? machine)
        {
            var platform = Harness.Platform;

            if (machine is not null)
            {
                platform = Substitute.For<IHostPlatform>();
                platform.MachineId.Returns(new MachineIdentity(machine, null));
                platform.PathComparison.Returns(Harness.Platform.PathComparison);
                platform.HomeDirectory.Returns(Harness.Platform.HomeDirectory);
            }

            var (files, git) = (Harness.FileSystem, Harness.GitClient);

            var record = new HostCopyRecord(files, Harness.Platform.PathComparison);
            var inspector = new RecordingInspector(host => Hosts.ContainsKey(host.Name) ? Reachable(host) : new HostReport { Host = host, Reason = "no route to it" });
            var commands = new ScriptedHostCommands((host, command) => Hosts[host.Host.Name].Served(command));

            var loss = new RepositoryLoss(git, files, Harness.Platform, Harness.Output);

            _machines = new SpaceMachines(Harness.ContextLoader, record, CopiesRemoved, inspector, commands, Harness.Output);
            Sent = new HostVariantRecord(files);
            Unused = new UnusedVariants(
                Harness.ContextLoader,
                new RepositoryTrees(git, Harness.LocalTransport, files, Harness.Platform),
                new BuildsSpace(files, Harness.RunLock, loss, Clock),
                new KeptCopiesSpace(Harness.LocalTransport, Harness.RunLock, files, loss, Harness.Output, Harness.Identity),
                Sent,
                record,
                new SyncedCopiesSpace(Harness.LocalTransport, files),
                new HostPlaces(files, platform),
                files,
                inspector,
                commands,
                Harness.Output,
                Clock);
            Repositories = new MachineRepositories(files, Harness.Platform, Clock, () => _state.Combine("repositories.json"));
            Ownership = new LogOwnership(files, Harness.Output, Harness.Identity);
            Service = new FreeDiskService(
                Repositories,
                Harness.ContextLoader,
                new RepositoryTrees(git, Harness.LocalTransport, files, Harness.Platform),
                new RunRecordsSpace(files, Ownership, new RunStates(files, Ownership, Harness.Identity, Clock)),
                new BuildsSpace(files, Harness.RunLock, loss, Clock),
                new KeptCopiesSpace(Harness.LocalTransport, Harness.RunLock, files, loss, Harness.Output, Harness.Identity),
                new SyncedCopiesSpace(Harness.LocalTransport, files),
                new CheckoutsSpace(git, files, Harness.Platform, Harness.Output, loss),
                new WorktreesSpace(Harness.WorktreeService, files),
                new OrchestratorsSpace(Harness.OrchestratorService, Harness.OrchestrationStore, Harness.Identity, files, Clock),
                new BuildOutputsSpace(git, files, Harness.RunLock, loss),
                loss,
                new SharedSpace(new WorkflowCacheService(new WorkflowCache(files, _state.Combine("workflows")), Clock), files),
                _machines,
                new HostPlaces(files, platform),
                files,
                platform,
                Harness.Output,
                Clock,
                () => _state.Combine("listings"));
            Command = CommandWith(_ => null);
        }

        public HarnessFactory Harness { get; } = new();

        public ManualClock Clock { get; } = new();

        public MachineRepositories Repositories { get; }

        public LogOwnership Ownership { get; }

        public FreeDiskService Service { get; }

        public FreeDiskCommand Command { get; }

        public UnusedVariants Unused { get; }

        /// <summary>What was built for this machine on which host.</summary>
        public HostVariantRecord Sent { get; }

        /// <summary>Each listing this machine keeps, by its file.</summary>
        public List<string> Listings => [.. Directory.EnumerateFiles(_state.Combine("listings"))];

        /// <summary>The record of the repositories, as it is written.</summary>
        public string Recorded => File.ReadAllText(_state.Combine("repositories.json"));

        /// <summary>In a folder of the scene's own: a copy a sync made is looked for beside a repository too, where another row's may stand.</summary>
        public string Root => Path.Combine(_temp.Path, "repository");

        /// <summary>The machines this one's settings reach, by the names they declare them under.</summary>
        public Dictionary<string, Scene> Hosts { get; } = new(StringComparer.OrdinalIgnoreCase);

        public CopiesGone CopiesRemoved { get; } = new();

        /// <summary>Declares ssh hosts in the repository's settings, each keeping its copy at a place of its own.</summary>
        public void Declare(params (string Name, string Copy)[] hosts)
        {
            var config = Harness.ConfigStore.Load(Path.Combine(Root, HarnessLayout.ConfigFileRelative));

            foreach (var (name, copy) in hosts)
            {
                config.SshItems.Add(name);
                config.Hosts.Ssh[name] = new SshHostConfig { RepositoryPath = copy };
            }

            Harness.WriteConfig(Root, config);
        }

        /// <summary>What this machine's DssHarness answers <paramref name="command"/>, run as its host agent runs one: under an agent's mark, which it is not to judge.</summary>
        private ProcessResult Served(HostCommand command)
        {
            var words = System.Text.Json.JsonSerializer.Deserialize<HostAgentRequest>(command.StandardInput.Read(), HostAgentProtocol.JsonOptions)!.Arguments.Select(word => word.Text).ToList();
            string? After(string option) => words.IndexOf(option) is >= 0 and var at ? words[at + 1] : null;
            IReadOnlyList<string> Many(string option) => After(option) is { } one ? one.Split(',') : [];

            Asked.Add(words);

            var outcome = CommandWith(name => name == AgentChildEnvironment.AgentMarker ? "1" : null, CommandOrigin.Agent)
                .RunAsync(
                    new FreeDiskCall([], int.Parse(After("--older-than") ?? "14", System.Globalization.CultureInfo.InvariantCulture), Many("--keep"), Many("--unkeep"), After("--listing"), Many("--delete"), Json: true, Typed: null) { Copies = After(SpaceMachines.CopiesOption), Unused = After(UnusedVariants.Option) },
                    Token)
                .GetAwaiter()
                .GetResult();

            ScriptedHostCommands.Answer(command, Assert.Single(outcome.Data));
            return HostResults.Finished(command, outcome.ExitCode);
        }

        /// <summary>What this machine was asked, each the words of one command.</summary>
        public List<IReadOnlyList<string>> Asked { get; } = [];

        private static HostReport Reachable(HostId host) => new()
        {
            Host = host,
            Os = "linux",
            Processor = "x86_64",
            Session = new HostSession(
                new HostConnection { Host = host, Address = "host.invalid", User = "harness", KeyFile = "/repo/.key", KnownHostsFile = "/repo/known_hosts" },
                ".dotnet/tools/dssharness"),
        };

        public static async Task<Scene> MadeAsync(bool? kept, string? machine = null)
        {
            var scene = new Scene(machine);

            Directory.CreateDirectory(scene.Root);
            await scene.Harness.InitializeHarnessAsync(scene.Root, Token);
            File.AppendAllText(Path.Combine(scene.Root, ".gitignore"), "\nobj/\nnode_modules/\nprivate/\n");
            scene.Write("app/app.csproj", "<Project />");
            await scene.CommitAsync();
            scene.Repositories.Seen(scene.Root);

            if (kept is { } said)
            {
                scene.Repositories.Decide(scene.Root, said);
            }

            return scene;
        }

        /// <summary>The command, under no process of the tool's, in an environment <paramref name="environment"/> reads.</summary>
        public FreeDiskCommand CommandWith(Func<string, string?> environment, CommandOrigin? origin = null)
            => new(Service, Repositories, _machines, Unused, Ancestry, origin ?? CommandOrigin.Typed, Harness.Output, environment);

        /// <summary>The tools of a person's own agent, in an environment <paramref name="environment"/> reads.</summary>
        public FreeDiskTools ToolsWith(Func<string, string?> environment) => new(Service, Ancestry, environment);

        private AgentAncestry Ancestry => new(
            new AgentAncestryTests.FixedTable(new ProcessTableReading([new SampledProcess(Harness.Identity.CurrentId, 1, "dssharness", null, null)], null)),
            Harness.Identity,
            new AgentAncestryTests.OwnProgramAt(null),
            Harness.Platform,
            Harness.FileSystem);

        /// <summary>Records a copy a host keeps of a tree of this machine's.</summary>
        public void KeepsCopy(HostCopyEntry entry) => Assert.Null(new HostCopyRecord(Harness.FileSystem, Harness.Platform.PathComparison).Claim(new HarnessLayout(Root, Root), entry));

        public string Write(string relative, string text) => _temp.WriteFile(Path.Combine("repository", relative.Replace('/', Path.DirectorySeparatorChar)), text);

        public Task<DssHarness.Core.Git.GitCommandResult> GitAsync(params string[] arguments) => Harness.GitClient.RunAsync(Root, arguments, cancellationToken: Token);

        public Task CommitAsync() => Harness.CommitAllAsync(Root, "as the row has it", Token);

        /// <summary>The records of a run that is over, long not written.</summary>
        public string OldRun() => OldFolder($"{HarnessLayout.RunsDirectoryRelative}/{RunId.New()}");

        /// <summary>A build a leg of the tool recorded, long not written.</summary>
        public string OldBuild()
        {
            var variant = $"{Variant}{++_builds}";

            File.SetLastWriteTimeUtc(Write($"{VariantKey.BuildRootName}/{variant}/{BuildRecord.FileName}", $"clean\n{variant}\n"), Old);
            return OldFolder($"{VariantKey.BuildRootName}/{variant}");
        }

        private int _builds;

        /// <summary>The items of <paramref name="listing"/> but the whole repository, which every listing has.</summary>
        public static IReadOnlyList<SpaceItem> Of(FreeDiskListing listing) => [.. listing.Items.Where(item => item.Kind != SpaceKind.Repository)];

        /// <summary>What a build wrote beside the project <paramref name="project"/>, long not written.</summary>
        public string OldOutput(string project, string folder)
        {
            Assert.True(File.Exists(Path.Combine(Root, project.Replace('/', Path.DirectorySeparatorChar))));
            return OldFolder(folder);
        }

        public string OldFolder(string relative)
        {
            var file = Write($"{relative}/held.bin", new string('x', 3000));

            File.SetLastWriteTimeUtc(file, Old);
            return Path.GetDirectoryName(file)!;
        }

        public async Task<string> WorktreeAsync(string name)
        {
            var made = await Harness.WorktreeService.CreateAsync(Root, name, useRandomName: false, Token);

            Assert.True(made.Succeeded, made.Outcome.Message);
            return made.Path;
        }

        public SpaceItem At(FreeDiskListing listing, string path) => listing.Items.Single(item => item.Path == path);

        public SpaceItem Named(FreeDiskListing listing, string name) => listing.Items.Single(item => item.Name == name);

        public IReadOnlyList<string> Ids(FreeDiskListing listing, params string[] paths) => [.. paths.Select(path => At(listing, path).IdOn(listing.Machine))];

        public void Dispose()
        {
            _temp.Dispose();
            _state.Dispose();
        }
    }

    /// <summary>The removal of gone copies, each said as removed.</summary>
    private sealed class CopiesGone : IHostCopyRemover
    {
        public List<string> Asked { get; } = [];

        public Task<HostCopyRemoval> RemoveAsync(HarnessContext context, string worktree, string tree, HarnessConfig? treeConfig, RemovalRecords records, CancellationToken cancellationToken = default)
            => throw new InvalidOperationException("no worktree is deleted here");

        public IReadOnlyList<LockRequest> RemovalLocks(HarnessContext context, string worktree, string tree, RunId runId, RemovalRecords records) => [];

        public IReadOnlyList<string> HostsHoldingGone(HarnessContext context) => [];

        public Task<HostCopyRemoval> RemoveGoneAsync(HarnessContext context, string host, bool measureOnly, CancellationToken cancellationToken = default)
            => throw new InvalidOperationException("every gone copy is not what was chosen");

        public Task<HostCopyRemoval> RemoveGoneCopyAsync(HarnessContext context, HostCopyEntry copy, CancellationToken cancellationToken = default)
        {
            Asked.Add(copy.Path);
            return Task.FromResult(HostCopyRemoval.None);
        }

        public Task<HostCopyRemoval> RemoveUnderAsync(HarnessContext context, string directory, RemovalRecords records, CancellationToken cancellationToken = default)
            => throw new InvalidOperationException("every copy of the tree is not what was chosen");
    }
}
