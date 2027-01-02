using DssHarness.Core.Results;
using DssHarness.Core.Space;

namespace DssHarness.Tests;

/// <summary>Nothing is lost with a whole repository only where that is shown of it, of each of its submodules and of each repository a build put into it.</summary>
public sealed partial class FreeDiskTests
{
    /// <summary>
    /// A clone with submodules, one in another, goes where neither it nor any of them holds anything; each thing one of them alone holds
    /// is said, with the submodule, and keeps the whole of it.
    /// </summary>
    /// <param name="holds">What is held.</param>
    /// <param name="why">What is said of it; null where nothing is held.</param>
    [Theory]
    [InlineData("nothing", null)]
    [InlineData("a commit on a branch left again", "1 commit on no remote in submodule 'lib'")]
    [InlineData("a commit on no branch left again", "1 commit on no remote in submodule 'lib'")]
    [InlineData("a commit in one no longer checked out", "1 commit on no remote in submodule 'lib'")]
    [InlineData("a commit in the inner one", "1 commit on no remote in submodule 'lib/deep'")]
    [InlineData("a stash", "a stash in submodule 'lib'")]
    [InlineData("a new file", "work not committed in submodule 'lib'")]
    [InlineData("an ignored file", "in submodule 'lib'")]
    [InlineData("a marked file", "1 changed file git was told not to look at, as 'lib.txt' in submodule 'lib'")]
    [InlineData("a worktree", "1 worktree of it in submodule 'lib'")]
    [InlineData("files in its place", "work not committed in submodule 'lib (a submodule that is not checked out, with files in its place)'")]
    [InlineData("a borrower", "borrows its objects, and would lose them")]
    [InlineData("a borrower's submodule", "borrows its objects, and would lose them")]
    public async Task ARepositoryWithSubmodules_GoesOnlyWhereNoneOfThemHoldsAnything(string holds, string? why)
    {
        using var scene = await Scene.MadeAsync(kept: false);
        using var clones = new TempDirectory();
        var clone = await CloneWithSubmodulesAsync(scene, clones);
        var lib = Path.Combine(clone, "lib");

        switch (holds)
        {
            case "a commit on a branch left again":
                await GitAsync(lib, "checkout", "-q", "-b", "mine");
                await GitAsync(lib, "commit", "-q", "--allow-empty", "-m", "here alone");
                await GitAsync(clone, "submodule", "--quiet", "update");
                break;
            case "a commit on no branch left again":
                await GitAsync(lib, "checkout", "-q", "--detach");
                await GitAsync(lib, "commit", "-q", "--allow-empty", "-m", "here alone");
                await GitAsync(clone, "submodule", "--quiet", "update");
                break;
            case "a commit in one no longer checked out":
                await GitAsync(lib, "checkout", "-q", "-b", "mine");
                await GitAsync(lib, "commit", "-q", "--allow-empty", "-m", "here alone");
                await GitAsync(clone, "submodule", "--quiet", "deinit", "--force", "lib");
                break;
            case "a commit in the inner one":
                await GitAsync(Path.Combine(lib, "deep"), "checkout", "-q", "-b", "mine");
                await GitAsync(Path.Combine(lib, "deep"), "commit", "-q", "--allow-empty", "-m", "here alone");
                await GitAsync(lib, "submodule", "--quiet", "update");
                break;
            case "a stash":
                File.AppendAllText(Path.Combine(lib, "lib.txt"), "more\n");
                await GitAsync(lib, "stash", "-q");
                break;
            case "a new file":
                File.WriteAllText(Path.Combine(lib, "work.txt"), "work");
                break;
            case "an ignored file":
                Directory.CreateDirectory(Path.Combine(lib, "private"));
                File.WriteAllText(Path.Combine(lib, "private", "key.txt"), "mine");
                break;
            case "a marked file":
                await GitAsync(lib, "update-index", "--assume-unchanged", "lib.txt");
                File.AppendAllText(Path.Combine(lib, "lib.txt"), "more\n");
                break;
            case "a worktree":
                await GitAsync(lib, "worktree", "add", "-q", "--detach", clones.Combine("beside"));
                break;
            case "files in its place":
                await GitAsync(clone, "submodule", "--quiet", "deinit", "--force", "lib");
                Directory.CreateDirectory(lib);
                File.WriteAllText(Path.Combine(lib, "work.txt"), "work");
                break;
            case "a borrower":
                await GitAsync(clones.Path, "clone", "-q", "--shared", "--no-checkout", Path.Combine(clone, ".git", "modules", "lib"), clones.Combine("borrower"));
                break;
            case "a borrower's submodule":
                await GitAsync(clones.Path, "clone", "-q", "--recurse-submodules", scene.Root, clones.Combine("borrower"));
                File.WriteAllText(
                    clones.Combine("borrower", ".git", "modules", "lib", "objects", "info", "alternates"),
                    Path.Combine(clone, ".git", "modules", "lib", "objects").Replace('\\', '/') + "\n");
                break;
        }

        await GoesOnlyWhereNothingIsHeldAsync(scene, clones, clone, why);
    }

    /// <summary>What the repository itself holds that no status tells of keeps it too, and so does work in a repository a build put into it.</summary>
    /// <param name="holds">What is held.</param>
    /// <param name="why">What is said of it; null where nothing is held.</param>
    [Theory]
    [InlineData("a file assumed unchanged", "1 changed file git was told not to look at, as 'app/app.csproj'")]
    [InlineData("a file out of the work tree", "1 changed file git was told not to look at, as 'app/app.csproj'")]
    [InlineData("a clone in a build's folder", null)]
    [InlineData("a clone worked in, in a build's folder", "which holds 1 commit on no remote")]
    [InlineData("a clone with a worktree, in a build's folder", "which holds 1 worktree of it")]
    public async Task WhatNoStatusTellsOf_KeepsARepository(string holds, string? why)
    {
        using var scene = await Scene.MadeAsync(kept: false);
        using var clones = new TempDirectory();
        var clone = clones.Combine("clone");
        await GitAsync(clones.Path, "clone", "-q", scene.Root, clone);
        var fetched = Path.Combine(clone, "app", "obj", "fetched");

        if (holds.Contains("build's folder", StringComparison.Ordinal))
        {
            await GitAsync(clones.Path, "clone", "-q", scene.Root, fetched);
        }

        switch (holds)
        {
            case "a file assumed unchanged" or "a file out of the work tree":
                await GitAsync(clone, "update-index", holds.EndsWith("unchanged", StringComparison.Ordinal) ? "--assume-unchanged" : "--skip-worktree", "app/app.csproj");
                File.AppendAllText(Path.Combine(clone, "app", "app.csproj"), "\n");
                break;
            case "a clone worked in, in a build's folder":
                await GitAsync(fetched, "commit", "-q", "--allow-empty", "-m", "here alone");
                break;
            case "a clone with a worktree, in a build's folder":
                await GitAsync(fetched, "worktree", "add", "-q", "--detach", clones.Combine("beside"));
                break;
        }

        var listing = await GoesOnlyWhereNothingIsHeldAsync(scene, clones, clone, why);

        // The folder by itself is held by the same work.
        if (holds.Contains("build's folder", StringComparison.Ordinal))
        {
            Assert.Equal(why is not null, listing.Items.Single(item => item.Kind == SpaceKind.BuildOutput && item.Repository == clone).Standing == SpaceStanding.InUse);
        }
    }

    /// <summary>Commits only the reflog names hold nothing, for every amended one leaves such: how many would go is said, with the newest one's title and day, and that a borrower outside the list cannot be seen. The newest of two made in one second is the one made over the other.</summary>
    [Fact]
    public async Task CommitsOnlyTheReflogNames_AreSaid_AndKeepNothing()
    {
        using var scene = await Scene.MadeAsync(kept: false);
        using var clones = new TempDirectory();
        var clone = clones.Combine("clone");
        await GitAsync(clones.Path, "clone", "-q", scene.Root, clone);
        var tree = await GitAsync(clone, "rev-parse", "HEAD^{tree}");
        var over = await GitAsync(clone, "rev-parse", "HEAD");

        foreach (var title in new[] { "given up first", "given up last" })
        {
            var written = clones.Combine("commit");
            File.WriteAllText(written, $"tree {tree}\nparent {over}\nauthor A <a@example.invalid> 1798520400 +0000\ncommitter A <a@example.invalid> 1798520400 +0000\n\n{title}\n");
            over = await GitAsync(clone, "hash-object", "-t", "commit", "-w", "--no-filters", written);
            await GitAsync(clone, "reset", "-q", "--hard", over);
        }

        await GitAsync(clone, "reset", "-q", "--hard", "HEAD~2");
        scene.Repositories.Decide(clone, kept: false);

        var item = (await scene.Service.ListAsync([clones.Path], 0, Token)).Items.Single(item => item.Kind == SpaceKind.Repository && item.Path == clone);

        Assert.Equal(SpaceStanding.Listed, item.Standing);
        Assert.Matches(@"; 2 commits that only its reflog names, the newest 'given up last' of 2026-12-29, would go with it; ", item.Why);
        Assert.Contains("a repository outside this list that borrows its objects cannot be seen, and would lose them", item.Why, StringComparison.Ordinal);
    }

    /// <summary>A worktree git records is asked of its submodules too, for what no look at its own status tells.</summary>
    [Fact]
    public async Task AWorktreeOfGitsOwn_IsHeldByWhatItsSubmoduleIgnores()
    {
        using var scene = await Scene.MadeAsync(kept: false);
        using var clones = new TempDirectory();
        var clone = await CloneWithSubmodulesAsync(scene, clones);
        var tree = clones.Combine("tree");
        await GitAsync(clone, "worktree", "add", "-q", "-b", "side", tree);
        await GitAsync(tree, "submodule", "--quiet", "update", "--init", "--recursive");
        scene.Repositories.Decide(clone, kept: false);

        Assert.NotEqual(SpaceStanding.InUse, (await scene.Service.ListAsync([], 0, Token)).Items.Single(item => item.Kind == SpaceKind.GitWorktree).Standing);

        Directory.CreateDirectory(Path.Combine(tree, "lib", "private"));
        File.WriteAllText(Path.Combine(tree, "lib", "private", "key.txt"), "mine");

        var item = (await scene.Service.ListAsync([], 0, Token)).Items.Single(item => item.Kind == SpaceKind.GitWorktree);

        Assert.Equal(SpaceStanding.InUse, item.Standing);
        Assert.EndsWith("in submodule 'lib'", item.Why, StringComparison.Ordinal);
    }

    private static async Task<FreeDiskListing> GoesOnlyWhereNothingIsHeldAsync(Scene scene, TempDirectory clones, string clone, string? why)
    {
        scene.Repositories.Decide(clone, kept: false);

        var listing = await scene.Service.ListAsync([clones.Path], 0, Token);
        var item = listing.Items.Single(item => item.Kind == SpaceKind.Repository && item.Path == clone);

        if (why is null)
        {
            Assert.Equal((SpaceStanding.Listed, true), (item.Standing, item.Why.EndsWith("a repository outside this list that borrows its objects cannot be seen, and would lose them; only you know whether you are done with it", StringComparison.Ordinal)));

            var removal = Assert.Single((await scene.Service.RemoveAsync(listing.Token, [item.IdOn(listing.Machine)], Token)).Removals);

            Assert.True(removal.Gone, removal.Why);
            Assert.False(Directory.Exists(clone));
            return listing;
        }

        Assert.Equal(SpaceStanding.InUse, item.Standing);
        Assert.Contains(why, item.Why, StringComparison.Ordinal);
        Assert.Equal(HarnessExit.Refused, (await Assert.ThrowsAsync<HarnessException>(() => scene.Service.RemoveAsync(listing.Token, [item.IdOn(listing.Machine)], Token))).ExitCode);
        Assert.True(Directory.Exists(clone));
        return listing;
    }

    /// <summary>A clone of the scene's repository with its submodule 'lib', which has one of its own, 'deep'; everything in them is on a remote.</summary>
    private static async Task<string> CloneWithSubmodulesAsync(Scene scene, TempDirectory clones)
    {
        var sources = Directory.CreateDirectory(clones.Combine("sources")).FullName;

        foreach (var name in new[] { "deep", "lib" })
        {
            var source = Path.Combine(sources, name);
            await GitAsync(sources, "init", "-q", source);
            File.WriteAllText(Path.Combine(source, $"{name}.txt"), $"{name}\n");
            File.WriteAllText(Path.Combine(source, ".gitignore"), "private/\n");

            if (name == "lib")
            {
                await GitAsync(source, "submodule", "--quiet", "add", Path.Combine(sources, "deep"), "deep");
            }

            await GitAsync(source, "add", "-A");
            await GitAsync(source, "commit", "-q", "-m", name);
        }

        await GitAsync(scene.Root, "submodule", "--quiet", "add", Path.Combine(sources, "lib"), "lib");
        await scene.CommitAsync();

        var clone = clones.Combine("clone");
        await GitAsync(clones.Path, "clone", "-q", "--recurse-submodules", scene.Root, clone);
        return clone;
    }

    private static async Task<string> GitAsync(string directory, params string[] arguments)
    {
        var harness = new HarnessFactory();
        var result = await harness.GitClient.RunAsync(directory, ["-c", "protocol.file.allow=always", "-c", "user.name=A", "-c", "user.email=a@example.invalid", .. arguments], cancellationToken: Token);

        Assert.True(result.Succeeded, $"git {string.Join(' ', arguments)}: {result.StandardError}");
        return result.StandardOutput.Trim();
    }
}
