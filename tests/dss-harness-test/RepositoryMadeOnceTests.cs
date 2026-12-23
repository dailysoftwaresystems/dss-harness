namespace DssHarness.Tests;

/// <summary>The repository most tests begin from is a copy of one made once, and nothing tells it from one made in its place.</summary>
public sealed class RepositoryMadeOnceTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>
    /// A copy holds, file for file, what one made there holds - git's own times, ids and samples of hooks apart - and stands
    /// clean at its commit to a git that asks its index alone, which compares no file's text.
    /// </summary>
    /// <param name="initialised">Whether init has run in it.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACopy_HoldsWhatOneMadeThereHolds_AndStandsCleanToGit(bool initialised)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var copied = temp.Combine("copied");
        var made = Directory.CreateDirectory(temp.Combine("made")).FullName;

        await (initialised ? harness.InitializeHarnessAsync(copied, Token) : harness.InitializeGitRepositoryAsync(copied, Token));
        await (initialised ? harness.MakeHarnessAsync(made, Token) : harness.MakeGitRepositoryAsync(made, Token));

        Assert.Equal(Held(made), Held(copied));
        Assert.Equal(await StatusAsync(made), await StatusAsync(copied));

        // Asked of the index as it stands: without what a copy is told, each file reads as changed here.
        Assert.Equal(string.Empty, (await harness.RunGitAsync(copied, ["diff-files", "--name-only"], Token)).StandardOutput);

        async Task<string> StatusAsync(string path) => (await harness.RunGitAsync(path, ["status", "--porcelain", "--ignored"], Token)).StandardOutput;
    }

    /// <summary>What is done in one copy is in no other, nor in the one copied from; and a directory that holds something gets no copy.</summary>
    [Fact]
    public async Task EachCopy_IsARepositoryOfItsOwn_AndNoneIsLaidOverWhatADirectoryHolds()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var one = temp.Combine("one");
        await harness.InitializeGitRepositoryAsync(one, Token);
        temp.WriteFile(Path.Combine("one", "README.md"), "changed");
        await harness.CommitAllAsync(one, "changed", Token);

        var other = temp.Combine("other");
        await harness.InitializeGitRepositoryAsync(other, Token);

        Assert.Equal("test repository", File.ReadAllText(Path.Combine(other, "README.md")));
        Assert.Equal("1", (await harness.RunGitAsync(other, ["rev-list", "--count", "HEAD"], Token)).StandardOutput.Trim());

        temp.WriteFile(Path.Combine("held", "before.txt"), "before");
        await harness.InitializeGitRepositoryAsync(temp.Combine("held"), Token);

        Assert.Equal("README.md\nbefore.txt", (await harness.RunGitAsync(temp.Combine("held"), ["ls-files"], Token)).StandardOutput.Trim().ReplaceLineEndings("\n"));
    }

    /// <summary>Each file of <paramref name="root"/> with its text, and each directory that holds none, less what git makes otherwise each time.</summary>
    private static SortedDictionary<string, string> Held(string root)
    {
        var held = new SortedDictionary<string, string>(StringComparer.Ordinal);

        foreach (var directory in Directory.EnumerateDirectories(root, "*", SearchOption.AllDirectories))
        {
            held[Named(directory) + "/"] = string.Empty;
        }

        foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
        {
            held[Named(file)] = File.ReadAllText(file);
        }

        // Named or dated by the second each was made in: its objects, the commits its logs and its branch name, its index.
        foreach (var name in held.Keys.Where(name => name.StartsWith(".git/objects/", StringComparison.Ordinal) || name.StartsWith(".git/logs/", StringComparison.Ordinal) || name.StartsWith(".git/refs/heads/", StringComparison.Ordinal) || name is ".git/index" || name.EndsWith(".sample", StringComparison.Ordinal)).ToList())
        {
            held.Remove(name);
        }

        return held;

        string Named(string path) => Path.GetRelativePath(root, path).Replace(Path.DirectorySeparatorChar, '/');
    }
}
