using System.Text;
using DssHarness.Core.Git;
using DssHarness.Core.Results;

namespace DssHarness.Tests;

/// <summary>
/// What a repository in the tree holds is listed by the tree's own git, and what is asked of a repository's own is asked so
/// that nothing is fetched: neither runs a program that repository's configuration names. Against real git, each where its
/// own git, asked as any other is, is first seen to run one.
/// </summary>
public sealed class NestedRepositoryTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>
    /// The files of a nested repository are those its work tree holds, whatever directory its configuration names, and what
    /// its index lists of them, and none of its configuration's programs runs, though its index lacks an object that its
    /// own git starts one to fetch. One of its own without an index lists every file as one it would add.
    /// </summary>
    [Fact]
    public async Task WhatANestedRepositoryHolds_IsListed_AndNothingItsConfigurationNamesRuns()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var root = temp.Combine("tree");
        var inner = Path.Combine(root, "libs", "inner");
        var marker = temp.Combine("ran");

        Directory.CreateDirectory(inner);
        await harness.InitializeGitRepositoryAsync(root, Token);
        await File.WriteAllTextAsync(Path.Combine(root, ".gitignore"), "kept.txt\n", Token);

        Write(Path.Combine("left", "in", "x.txt"));
        Write(Path.Combine("kept", "y.txt"));
        Write(".gitignore", "*.log\nwhole/\n");
        await harness.InitializeGitRepositoryAsync(inner, Token);
        await harness.RunGitAsync(inner, ["sparse-checkout", "init", "--cone", "--sparse-index"], Token);
        await harness.RunGitAsync(inner, ["sparse-checkout", "set", "kept"], Token);

        Write("new.txt");
        Write("kept.txt");
        Write("some.log");
        Write(Path.Combine("whole", "o.txt"));
        Write(Path.Combine("deep", "d.txt"));
        Directory.CreateDirectory(Path.Combine(inner, "deep", "inner"));
        await harness.InitializeGitRepositoryAsync(Path.Combine(inner, "deep", "inner"), Token);

        var nested = await NestedRepository.AtAsync(harness.FileSystem, inner, Token);

        async Task<string[]> FilesAsync(NestedRepository repository) => Texts(await harness.GitClient.ListTreeFilesAsync(root, cancellationToken: Token, nested: repository));

        string[] files = [".gitignore", "README.md", "deep/d.txt", "deep/inner/", "kept.txt", "kept/y.txt", "new.txt"];

        Assert.Equal((inner, Path.Combine(inner, ".git")), (nested.WorkTree, nested.GitDirectory));
        Assert.Equal(files, (await FilesAsync(nested)).Where(file => !file.StartsWith("left/", StringComparison.Ordinal)));
        Assert.Equal(["some.log"], Texts(await harness.GitClient.ListIgnoredFilesAsync(root, Token, nested)));
        Assert.Equal(files, await FilesAsync(nested with { GitDirectory = temp.Combine("none") }));

        await harness.LoseObjectAsync(inner, "HEAD:left", Token);
        await FetchesByAsync(harness, temp, inner, marker);
        await harness.GitClient.RunAsync(inner, ["ls-files", "--stage"], cancellationToken: Token);
        Assert.True(File.Exists(marker), "This git ran nothing to fetch what an index lacks, so the rest would say nothing of it.");
        File.Delete(marker);
        await harness.RunGitAsync(inner, ["config", "core.worktree", temp.Path.Replace('\\', '/')], Token);

        Assert.Equal(files, await FilesAsync(nested));
        Assert.Equal(["some.log"], Texts(await harness.GitClient.ListIgnoredFilesAsync(root, Token, nested)));
        Assert.Equal([".gitignore", "README.md", "kept/y.txt"], (await harness.GitClient.ListIndexAsync(root, Token, nested)).Select(entry => entry.Path).Order(StringComparer.Ordinal));
        Assert.False(File.Exists(marker));

        void Write(string name, string content = "text")
        {
            var file = Path.Combine(inner, name);

            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, content);
        }
    }

    /// <summary>
    /// Whether a repository has a stash, and how many of its commits no remote has, are answered though what they name is
    /// not there, and nothing is fetched for it by whatever its configuration says it is fetched with, be that an alias
    /// for what git calls the helper of a transport.
    /// </summary>
    [Theory]
    [InlineData("./none", null)]
    [InlineData("none::x", null)]
    [InlineData("./none", "none")]
    public async Task WhatIsAskedOfARepositoryAlone_FetchesNothing(string url, string? transport)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var inner = temp.Combine("inner");
        var git = Path.Combine(inner, ".git");
        var marker = temp.Combine("ran");

        Directory.CreateDirectory(inner);
        await harness.InitializeGitRepositoryAsync(inner, Token);
        await harness.CommitAllAsync(inner, "two", Token);
        Assert.False(await harness.GitClient.HasStashAsync(git, Token));
        Assert.Equal(2, await harness.GitClient.CountRepositoryCommitsAsync(git, ["HEAD"], Token));

        await File.WriteAllTextAsync(Path.Combine(inner, "README.md"), "stashed", Token);
        await harness.RunGitAsync(inner, ["stash", "--quiet"], Token);
        Assert.True(await harness.GitClient.HasStashAsync(git, Token));

        await harness.LoseObjectAsync(inner, "refs/stash", Token);
        await FetchesByAsync(harness, temp, inner, marker, url, transport);
        await harness.GitClient.RunAsync(inner, ["rev-parse", "--verify", "--quiet", "refs/stash^{commit}"], cancellationToken: Token);
        Assert.True(File.Exists(marker), "This git ran nothing to fetch a commit it lacks, so the rest would say nothing of it.");
        File.Delete(marker);

        Assert.True(await harness.GitClient.HasStashAsync(git, Token));
        Assert.False(File.Exists(marker));

        // One that a question of it would have to read, as a stash of an older git's is.
        await Assert.ThrowsAsync<HarnessException>(() => harness.GitClient.CountRepositoryCommitsAsync(git, ["refs/stash"], Token));
        Assert.False(File.Exists(marker));
    }

    /// <summary>
    /// A nested repository's git directory is the one its <c>.git</c> file names, from where that file is, though it is not
    /// there; and what is at its <c>.git</c> where that is no such file. The file is read as git reads it, by the one reading
    /// (<see cref="GitFile.Followed"/>): whole - a second line is part of the path, the line feeds and carriage returns at the
    /// file's end taken off, the path ended at its first NUL - and one larger than git reads names nothing. A path that is
    /// no UTF-8 is refused: no name the tool takes says it.
    /// </summary>
    [Fact]
    public async Task AGitDirectory_IsTheOneItsFileNames()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var file = temp.Combine(".git");

        async Task<string> NamedAsync(string content) => await BytesNamedAsync(Encoding.UTF8.GetBytes(content));

        async Task<string> BytesNamedAsync(byte[] content)
        {
            await File.WriteAllBytesAsync(file, content, Token);

            return (await NestedRepository.AtAsync(harness.FileSystem, temp.Path, Token)).GitDirectory;
        }

        Assert.Equal(file, (await NestedRepository.AtAsync(harness.FileSystem, temp.Path, Token)).GitDirectory);
        Assert.Equal(temp.Combine("modules", "a b"), await NamedAsync("gitdir: modules/a b\r\n\n"));
        Assert.Equal(Path.GetFullPath("modules/a b/\nmore", temp.Path), await NamedAsync("gitdir: modules/a b/\nmore\n"));
        Assert.Equal(Path.GetFullPath(Path.Combine(temp.Path, "..", "elsewhere")), await NamedAsync("gitdir: ../elsewhere"));
        Assert.Equal(temp.Combine("whole"), await NamedAsync($"gitdir: {temp.Combine("whole")}"));
        Assert.Equal(temp.Combine("a"), await NamedAsync("gitdir: a\0b"));
        Assert.Equal(Path.TrimEndingDirectorySeparator(Path.GetFullPath(" ", temp.Path)), await NamedAsync("gitdir:  "));
        Assert.Equal(file, await NamedAsync("gitdir: \n"));
        Assert.Equal(file, await NamedAsync("gitdir:modules"));
        Assert.Equal(file, await NamedAsync("another: modules"));
        Assert.Equal(file, await NamedAsync(string.Empty));
        Assert.Equal(file, await NamedAsync("gitdir: " + new string('m', GitFile.Largest)));
        Assert.Equal(temp.Combine(new string('m', 200)), await NamedAsync("gitdir: " + new string('m', 200)));
        await Assert.ThrowsAsync<IOException>(() => BytesNamedAsync([.. "gitdir: a"u8, 0xFF]));

        File.Delete(file);
        Directory.CreateDirectory(file);

        var nested = await NestedRepository.AtAsync(harness.FileSystem, temp.Path, Token);

        Assert.Equal((file, Path.Combine(file, "index")), (nested.GitDirectory, nested.Index));
    }

    /// <summary>A <c>.git</c> file is never read through a link, though one leads to a file that names a git directory: it is refused.</summary>
    [Fact]
    public async Task AGitFileThatIsALink_IsNotRead()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var file = temp.Combine("inner", ".git");

        Directory.CreateDirectory(temp.Combine("inner"));
        TestLinks.OrSkip(() => File.CreateSymbolicLink(file, temp.WriteFile("named", "gitdir: modules/inner\n")));

        Assert.StartsWith(
            $"'{file}' is reached through the link '{file}'",
            (await Assert.ThrowsAnyAsync<IOException>(() => NestedRepository.AtAsync(harness.FileSystem, temp.Combine("inner"), Token))).Message,
            StringComparison.Ordinal);
    }

    /// <summary>
    /// How a repository names its objects is what its configuration says, in any letter case, quoted or not, and by SHA-1
    /// where it says nothing. A linked worktree's is that of the repository it is of.
    /// </summary>
    [Theory]
    [InlineData("[extensions]\n\tobjectFormat = sha256\n", "sha256")]
    [InlineData("[extensions]\n  OBJECTFORMAT=\"SHA256\"\n", "sha256")]
    [InlineData("[core]\n\tbare = false\n", "sha1")]
    [InlineData(null, "sha1")]
    public void HowARepositoryNamesItsObjects_IsWhatItsConfigurationSays(string? configuration, string named)
    {
        using var temp = new TempDirectory();
        var files = new HarnessFactory().FileSystem;
        var git = temp.Combine("of", ".git");
        var worktrees = Path.Combine(git, "worktrees", "inner");

        Directory.CreateDirectory(worktrees);

        if (configuration is not null)
        {
            File.WriteAllText(Path.Combine(git, "config"), configuration);
        }

        Assert.Equal(named, new NestedRepository(temp.Combine("of"), git).NamesObjectsBy(files));
        Assert.Equal(named, new NestedRepository(temp.Combine("inner"), worktrees).NamesObjectsBy(files));
    }

    /// <summary>The git directory a linked worktree's is in is the one they share, and any other's is its own.</summary>
    [Theory]
    [InlineData("repo/.git/worktrees/one", "repo/.git")]
    [InlineData("repo/.git/modules/lib/worktrees/one", "repo/.git/modules/lib")]
    [InlineData("repo/.git", "repo/.git")]
    [InlineData("repo/.git/modules/worktrees", "repo/.git/modules/worktrees")]
    [InlineData("worktrees/one/.git", "worktrees/one/.git")]
    public void AGitDirectoryOfALinkedWorktree_IsInTheOneTheyShare(string directory, string shared)
    {
        using var temp = new TempDirectory();

        Assert.Equal(temp.Combine(shared.Split('/')), NestedRepository.SharedBy(temp.Combine(directory.Split('/'))));
    }

    private static string[] Texts(IEnumerable<GitName> names) => [.. names.Select(name => name.Text).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];

    /// <summary>
    /// Makes <paramref name="repository"/> one whose git fetches what it lacks with a program of the test's, which writes
    /// <paramref name="marker"/> and fails: at <paramref name="url"/>, or by <paramref name="transport"/>.
    /// </summary>
    private static async Task FetchesByAsync(
        HarnessFactory harness,
        TempDirectory temp,
        string repository,
        string marker,
        string url = "./none",
        string? transport = null)
    {
        var program = temp.WriteFile("fetch.sh", $"echo ran > '{marker.Replace('\\', '/')}'\nexit 1\n").Replace('\\', '/');

        foreach (var (name, value) in new[]
        {
            ("core.repositoryformatversion", "1"),
            ("extensions.partialclone", "origin"),
            ("remote.origin.url", url),
            ("remote.origin.promisor", "true"),
            ("remote.origin.uploadpack", $"sh '{program}'"),
            ("remote.origin.vcs", transport),
            ("alias.remote-none", $"!sh '{program}'"),
            ("protocol.allow", "always"),
        }.Where(one => one.Item2 is not null))
        {
            await harness.RunGitAsync(repository, ["config", name, value!], Token);
        }
    }
}
