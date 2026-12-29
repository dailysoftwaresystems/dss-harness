using DssHarness.Core.Git;
using DssHarness.Core.Orchestration.Flow;

namespace DssHarness.Tests;

/// <summary>What a work tree is told to hold otherwise than a commit, where git's index says of a file that git need not look at it.</summary>
public sealed class GitDifferingTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>
    /// Each file marked, by either mark, is told as any other is - changed, gone, staged and marked after, or as the commit has it, which is no change - in a tree and in its
    /// submodule, and so is a submodule whose own entry is marked and which stands at another commit. The index is left as it was.
    /// </summary>
    [Fact]
    public async Task AMarkedFile_IsToldAsAnyOther_InATreeAndInItsSubmodule()
    {
        using var temp = new TempDirectory();
        using var elsewhere = new TempDirectory();
        var harness = new HarnessFactory();
        await FilledAsync(harness, elsewhere);
        await FilledAsync(harness, temp);
        await harness.RunGitAsync(temp.Path, ["-c", "protocol.file.allow=always", "submodule", "--quiet", "add", elsewhere.Path, "lib"], Token);
        await harness.CommitAllAsync(temp.Path, "a submodule", Token);
        var lib = temp.Combine("lib");

        foreach (var tree in new[] { temp.Path, lib })
        {
            await File.WriteAllTextAsync(Path.Combine(tree, "staged.txt"), "changed\n", Token);
            await harness.RunGitAsync(tree, ["add", "staged.txt"], Token);
            await harness.RunGitAsync(tree, ["update-index", "--assume-unchanged", "assumed.txt", "assumed-gone.txt", "assumed-same.txt", "staged.txt"], Token);
            await harness.RunGitAsync(tree, ["update-index", "--skip-worktree", "skipped.txt", "skipped-gone.txt", "skipped-same.txt"], Token);
            await File.WriteAllTextAsync(Path.Combine(tree, "assumed.txt"), "changed\n", Token);
            await File.WriteAllTextAsync(Path.Combine(tree, "skipped.txt"), "changed\n", Token);
            File.Delete(Path.Combine(tree, "assumed-gone.txt"));
            File.Delete(Path.Combine(tree, "skipped-gone.txt"));
        }

        string[] changed = ["assumed-gone.txt", "assumed.txt", "skipped-gone.txt", "skipped.txt", "staged.txt"];
        var index = await harness.GitClient.GetIndexFileAsync(temp.Path, Token);
        var before = await File.ReadAllBytesAsync(index, Token);

        Assert.Equal(changed, await NamesAsync(harness, temp.Path));
        Assert.Equal(changed, await NamesAsync(harness, lib));
        Assert.Equal(before, await File.ReadAllBytesAsync(index, Token));

        await harness.RunGitAsync(temp.Path, ["update-index", "--assume-unchanged", "lib"], Token);
        await harness.RunGitAsync(lib, ["-c", "user.name=t", "-c", "user.email=t@example.com", "commit", "--quiet", "--allow-empty", "-m", "moved"], Token);
        Assert.Contains("lib", await NamesAsync(harness, temp.Path));
    }

    /// <summary>
    /// A file a sparse checkout left out carries the same mark and is not there on purpose, so it is no change; one written in its place all the same is.
    /// </summary>
    [Fact]
    public async Task AFileASparseCheckoutLeftOut_IsNoChange_AndOneWrittenThereIs()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        await harness.InitializeGitRepositoryAsync(temp.Path, Token);
        temp.WriteFile("kept/a.txt", "a\n");
        temp.WriteFile("left/b.txt", "b\n");
        temp.WriteFile("left/c.txt", "c\n");
        await harness.CommitAllAsync(temp.Path, "two directories", Token);
        await harness.RunGitAsync(temp.Path, ["sparse-checkout", "set", "kept"], Token);
        Assert.False(File.Exists(temp.Combine("left", "b.txt")));

        Assert.Empty(await NamesAsync(harness, temp.Path));
        temp.WriteFile("left/b.txt", "changed\n");
        Assert.Equal(["left/b.txt"], await NamesAsync(harness, temp.Path));
    }

    /// <summary>A tree in which a marked file was edited since legs ran is not the tree they ran on, so a green run of theirs is not taken for one of the tree as it is.</summary>
    /// <param name="mark">The mark.</param>
    [Theory]
    [InlineData("--assume-unchanged")]
    [InlineData("--skip-worktree")]
    public async Task AMarkedFileEditedSinceLegsRan_MovesTheTreeTheyStoodOn(string mark)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        await FilledAsync(harness, temp);
        await harness.RunGitAsync(temp.Path, ["update-index", mark, "assumed.txt", "assumed-gone.txt"], Token);
        var stood = await LegTreeStand.OfAsync(harness.GitClient, temp.Path, Token);
        Assert.Empty(stood!.Files);

        await File.WriteAllTextAsync(temp.Combine("assumed.txt"), "changed\n", Token);
        File.Delete(temp.Combine("assumed-gone.txt"));
        var now = await LegTreeStand.OfAsync(harness.GitClient, temp.Path, Token);

        Assert.False(stood.HoldsAs(now));
        Assert.Equal([new LegTreeMoved("assumed-gone.txt", 2)], await LegTreeStand.MovedSinceAsync(harness.GitClient, temp.Path, now, [(stood, default)], Token));
    }

    /// <summary>A marked file whose name is not UTF-8 is told too, by its name as git holds it. Skipped where the system keeps no such name.</summary>
    [Fact]
    public async Task AMarkedFileWhoseNameIsNotUtf8_IsTold()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        await harness.InitializeGitRepositoryAsync(temp.Path, Token);
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Linux alone keeps a name of any bytes.");
        await ShellAsync("printf 'a' > \"$(printf 'n\\351\\042')\"");
        await harness.CommitAllAsync(temp.Path, "a name", Token);
        await ShellAsync("git update-index --assume-unchanged -- n* && printf 'b' > \"$(printf 'n\\351\\042')\"");

        var told = Assert.Single(await GitDiffering.NamesAsync(harness.GitClient, temp.Path, "HEAD", Token));

        Assert.Equal((false, "n\\351\""), (told.IsUtf8, told.Quoted));

        async Task ShellAsync(string line)
        {
            var ran = await harness.ProcessRunner.RunAsync(new DssHarness.Core.Processes.ProcessRequest { FileName = "/bin/sh", Arguments = ["-c", line], WorkingDirectory = temp.Path }, Token);
            Assert.True(ran.ExitCode == 0, ran.StandardError);
        }
    }

    private static async Task FilledAsync(HarnessFactory harness, TempDirectory at)
    {
        await harness.InitializeGitRepositoryAsync(at.Path, Token);

        foreach (var name in new[] { "assumed", "assumed-gone", "assumed-same", "skipped", "skipped-gone", "skipped-same", "staged" })
        {
            at.WriteFile($"{name}.txt", "main\n");
        }

        await harness.CommitAllAsync(at.Path, "files", Token);
    }

    private static async Task<string[]> NamesAsync(HarnessFactory harness, string tree)
        => [.. (await GitDiffering.NamesAsync(harness.GitClient, tree, "HEAD", Token)).Select(name => name.Text)];
}
