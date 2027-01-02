using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;

namespace DssHarness.Tests;

/// <summary>Whether a linked worktree inside a checkout is known by the repository's record of it, whichever way that names its place.</summary>
public sealed class NestedRepositoryRecordTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>
    /// A record that names the worktree's place through a link knows it as one that names it straight does, and one that names another place does not. A link
    /// isolated work can have made on that way is not followed.
    /// </summary>
    /// <param name="named">How the record names it.</param>
    /// <param name="written">Whether isolated work writes the tree, and so can have made a link in it.</param>
    /// <param name="known">Whether it is known as a worktree of the repository.</param>
    [Theory]
    [InlineData("straight", false, true)]
    [InlineData("straight", true, true)]
    [InlineData("by a link outside the tree", false, true)]
    [InlineData("by a link outside the tree", true, true)]
    [InlineData("by a link in the tree", false, true)]
    [InlineData("by a link in the tree", true, false)]
    [InlineData("another place", false, false)]
    [InlineData("another place", true, false)]
    public async Task AWorktreeTheRecordNames_IsKnownByWhicheverWayItIsNamed(string named, bool written, bool known)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var made = temp.Combine("tree");
        Directory.CreateDirectory(made);
        await harness.InitializeGitRepositoryAsync(made, Token);
        await File.WriteAllTextAsync(Path.Combine(made, "a.c"), "a\n", Token);
        await harness.CommitAllAsync(made, "a", Token);
        await harness.RunGitAsync(made, ["worktree", "add", "--quiet", "--detach", Path.Combine(made, "inside")], Token);

        var tree = (await harness.GitClient.GetRepositoryRootAsync(made, Token))!;
        var git = Path.Combine(tree, ".git");
        var beside = Path.Combine(Path.GetDirectoryName(tree)!, "beside");
        TestLinks.DirectoryLink(beside, tree);
        TestLinks.DirectoryLink(Path.Combine(tree, "led"), tree);

        var place = named switch
        {
            "straight" => Path.Combine(tree, "inside"),
            "by a link outside the tree" => Path.Combine(beside, "inside"),
            "by a link in the tree" => Path.Combine(tree, "led", "inside"),
            _ => Path.Combine(tree, "gone"),
        };
        await File.WriteAllTextAsync(Path.Combine(git, "worktrees", "inside", "gitdir"), Path.Combine(place, ".git").Replace('\\', '/') + "\n", Token);

        var pins = new GitDirectoryPins();

        if (written)
        {
            pins.Pin(tree, git, git, written: [tree]);
        }

        var nested = await NestedRepository.AtAsync(harness.FileSystem, Path.Combine(tree, "inside"), Token);

        Assert.Equal(known, nested.IsLinkedWorktreeOf(harness.FileSystem, pins, git));
    }
}
