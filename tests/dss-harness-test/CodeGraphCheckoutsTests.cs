using DssHarness.Core.Codebase;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Platform;

namespace DssHarness.Tests;

/// <summary>A file of another checkout of the tree's repository is the tree's own at its path, and one of no checkout of it, or of a repository around it, is none.</summary>
public sealed class CodeGraphCheckoutsTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static IFileSystem Files { get; } = new PhysicalFileSystem(FilePermissionsFactory.Create());

    /// <summary>
    /// Of a worktree, wherever it stands: its own files are here, the main checkout's are its own by their paths and stand there, and it is asked first, though it
    /// stands inside that. Red where the main checkout is looked for only above the worktree, or before it.
    /// </summary>
    /// <param name="inside">Whether the worktree stands inside the main checkout.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AMainCheckoutsFile_IsTheWorktreesOwn_ByItsPath_AndSaidToStandThere(bool inside)
    {
        using var temp = new TempDirectory();
        var (main, tree) = Worktree(temp, inside ? "main/.trees/a" : "apart/a");

        var checkouts = await CodeGraphCheckouts.OfAsync(Files, tree, Token);

        Assert.Equal([main], checkouts.Others);
        Assert.Equal(new CodeGraphStand("lib/cart.dart", tree, true), checkouts.Of(Path.Combine(tree, "lib", "cart.dart")));
        Assert.Equal(new CodeGraphStand("lib/cart.dart", main, false), checkouts.Of(Path.Combine(main, "lib", "cart.dart")));
        Assert.Null(checkouts.Of(temp.Combine("other", "lib", "cart.dart")));
    }

    /// <summary>A checkout that is no worktree has no other, and neither has a submodule: the repository around it is another one.</summary>
    [Fact]
    public async Task ASubmodule_AndAMainCheckout_HaveNoOther()
    {
        using var temp = new TempDirectory();
        Directory.CreateDirectory(temp.Combine("main", ".git", "modules", "lib"));
        temp.WriteFile("main/lib/.git", "gitdir: ../.git/modules/lib\n");

        var submodule = await CodeGraphCheckouts.OfAsync(Files, temp.Combine("main", "lib"), Token);

        Assert.Empty(submodule.Others);
        Assert.Null(submodule.Of(temp.Combine("main", "cart.dart")));
        Assert.Empty((await CodeGraphCheckouts.OfAsync(Files, temp.Combine("main"), Token)).Others);
    }

    /// <summary>A package the main checkout's package folder links to its sources is found by where the link leads, never by where it stands.</summary>
    [Fact]
    public async Task APackageLinkedIntoAPackageFolder_StandsWhereTheLinkLeads()
    {
        using var temp = new TempDirectory();
        var (main, tree) = Worktree(temp, "main/.trees/a");
        temp.WriteFile("main/packages/core/index.ts", "export {};\n");
        Directory.CreateDirectory(Path.Combine(main, "node_modules"));
        var link = Path.Combine(main, "node_modules", "core");
        TestLinks.DirectoryLink(link, Path.Combine(main, "packages", "core"));

        try
        {
            var checkouts = await CodeGraphCheckouts.OfAsync(Files, tree, Token);
            var named = Path.Combine(link, "index.ts");

            Assert.Equal("node_modules/core/index.ts", checkouts.Of(named)?.Path);
            Assert.Equal(new CodeGraphStand("packages/core/index.ts", main, false), checkouts.Linked(named));
        }
        finally
        {
            TestLinks.RemoveDirectoryLink(link);
        }
    }

    /// <summary>A main checkout with one worktree at <paramref name="at"/>, as git makes one, by their real paths.</summary>
    private static (string Main, string Tree) Worktree(TempDirectory temp, string at)
    {
        temp.WriteFile("main/.git/worktrees/a/HEAD", "ref: refs/heads/a\n");
        var main = Files.ResolveLinks(temp.Combine("main"));
        temp.WriteFile($"{at}/.git", $"gitdir: {Path.Combine(main, ".git", "worktrees", "a").Replace('\\', '/')}\n");
        return (main, Files.ResolveLinks(temp.Combine(at.Split('/'))));
    }
}
