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

    /// <summary>
    /// An agent's tree, a repository of its own as <c>create-agent</c> makes one, is a checkout of the main one's repository. One that bears the mark and borrows nothing
    /// is not. Red where git's own worktrees alone are told, which no agent's tree is.
    /// </summary>
    [Fact]
    public async Task AnAgentsTree_IsACheckoutOfTheMainOnesRepository_WhereItBorrowsItsObjects()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var tree = Files.ResolveLinks(await kit.CreateAgentAsync("a1"));
        var main = Files.ResolveLinks(kit.Main);
        Assert.True(Directory.Exists(Path.Combine(tree, ".git")));

        var checkouts = await CodeGraphCheckouts.OfAsync(Files, tree, Token);

        Assert.Equal([main], checkouts.Others);
        Assert.Equal(new CodeGraphStand("lib/cart.dart", main, false), checkouts.Of(Path.Combine(main, "lib", "cart.dart")));

        await File.WriteAllTextAsync(Path.Combine(tree, ".git", "objects", "info", "alternates"), "# none\n", Token);
        Assert.Empty((await CodeGraphCheckouts.OfAsync(Files, tree, Token)).Others);
    }

    /// <summary>
    /// A repository around a worktree or an agent's tree that is none of theirs is passed over, whatever of it cannot be read: a configuration that does not parse, a
    /// <c>.git</c> that is a link, one that names no path. The tree's own <c>.git</c> may be such a link too, as a person keeps one elsewhere. Red where one of
    /// these is raised, which leaves every file of a language that asks bound to nothing.
    /// </summary>
    [Theory]
    [InlineData("configuration")]
    [InlineData("link")]
    [InlineData("file")]
    public async Task ARepositoryAroundTheTree_ThatCannotBeRead_IsPassedOver(string what)
    {
        using var temp = new TempDirectory();
        using var kept = new TempDirectory();
        var (main, tree) = Worktree(temp, "around/a");
        var git = temp.Combine("around", ".git");
        kept.WriteFile("config", "[core]\n");

        switch (what)
        {
            case "configuration":
                temp.WriteFile("around/.git/config", "[harness]\n\tmainCheckout = \"open\n");
                break;
            case "link":
                TestLinks.DirectoryLink(git, kept.Path);
                break;
            default:
                await File.WriteAllBytesAsync(git, [.. "gitdir: "u8, 0xFF, 0xFE, .. "\n"u8], Token);
                break;
        }

        try
        {
            Assert.Equal([main], (await CodeGraphCheckouts.OfAsync(Files, tree, Token)).Others);

            if (what != "file")
            {
                Assert.Empty((await CodeGraphCheckouts.OfAsync(Files, temp.Combine("around"), Token)).Others);
            }
        }
        finally
        {
            if (what == "link")
            {
                TestLinks.RemoveDirectoryLink(git);
            }
        }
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
