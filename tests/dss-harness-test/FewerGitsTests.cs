using System.Runtime.Versioning;
using DssHarness.Core.Configuration;
using DssHarness.Core.Git;
using DssHarness.Core.Results;
using DssHarness.Core.Sync;

namespace DssHarness.Tests;

/// <summary>
/// What a sync asks of git once where it was asked several times: how a repository stands, by one git and by one question each where git does not answer all
/// of it; and whether git still ignores each path withheld, by the one status of the whole tree, which says what a status of each path would.
/// </summary>
public sealed class FewerGitsTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static async Task<(HarnessFactory Harness, CountingProcesses Counted)> PrepareAsync(TempDirectory temp)
    {
        CountingProcesses? counted = null;
        var harness = new HarnessFactory(processes: inner => counted = new CountingProcesses(inner));
        await harness.InitializeGitRepositoryAsync(temp.Path, Token);

        return (harness, counted!);
    }

    /// <summary>What <paramref name="work"/> answers, and the subcommand of each git it starts, in order.</summary>
    private static async Task<(T Answer, IReadOnlyList<string> Gits)> AskedAsync<T>(CountingProcesses counted, Func<Task<T>> work)
    {
        var from = counted.Started.Count;
        var answer = await work();

        return (answer, [.. counted.Started.Skip(from).Select(CountingProcesses.Named)]);
    }

    /// <summary>
    /// Whether git still ignores each path a sync withholds is told of the whole tree's status as a status of each path tells it: over a directory that is a
    /// repository of its own, with a commit and with none, one that holds such a repository, a submodule, an ignored directory with a tracked file in it,
    /// names git quotes, one spelt in another case, a file, a deletion staged, a pattern and a name git reads as magic; with untracked files hidden and an
    /// untracked cache kept by the person's own configuration.
    /// </summary>
    [Theory]
    [InlineData("nothing", false, "build")]
    [InlineData("files", true, "build", "build/a", "build/a/f", "buil")]
    [InlineData("own repository", true, "build", "build/out")]
    [InlineData("own repository, no commit", null, "build")]
    [InlineData("repository deeper", true, "build", "build/deep", "build/deep/f")]
    [InlineData("submodule", false, "build", "build/out")]
    [InlineData("ignored", false, "build", "build/t")]
    [InlineData("names", true, "é b", "#a", "-d", "with space")]
    [InlineData("another case", true, "Build", "build")]
    [InlineData("a file", true, "build")]
    [InlineData("deletion staged", true, "build")]
    [InlineData("untracked files hidden", true, "build")]
    [InlineData("untracked cache", true, "build")]
    [InlineData("pattern", null, "**/build", "*.log", "a/*", "a/[b]uild")]
    [InlineData("magic", null, ":(top)a", ":(icase)A")]
    public async Task TheWholeStatus_SaysOfEachPathWithheld_WhatAStatusOfItWould(string tree, bool? anyHeld, params string[] paths)
    {
        using var temp = new TempDirectory();
        var (harness, counted) = await PrepareAsync(temp);
        await LayAsync(harness, temp, tree);
        var held = new List<string>();

        // Each path asked alone, as it was before: what the whole is held to.
        foreach (var path in paths)
        {
            var alone = await harness.RunGitAsync(temp.Path, ["status", "--porcelain=v1", "--untracked-files=all", "--", path], Token);

            if (alone.OutputLines.Any(line => line.StartsWith("?? ", StringComparison.Ordinal)))
            {
                held.Add(path);
            }
        }

        if (anyHeld is { } expected)
        {
            Assert.Equal(expected, held.Count > 0);
        }

        foreach (var path in paths)
        {
            var exclusions = new SyncExclusions(new SyncConfig { NeverTransfer = [path] }, string.Empty);
            var status = await harness.GitClient.ReadStatusAsync(temp.Path, Token);
            var (refused, gits) = await AskedAsync(counted, async () => await Record.ExceptionAsync(() => exclusions.RefuseWhenNoLongerIgnoredAsync(harness.GitClient, temp.Path, status, Token)));

            string[] asked = tree is "pattern" or "magic" ? ["git status"] : [];

            Assert.Equal(asked, gits);

            if (held.Contains(path))
            {
                Assert.Equal(HarnessExit.Refused, Assert.IsType<HarnessException>(refused).ExitCode);
                Assert.Contains($"sync.neverTransfer's '{path}' now holds files", refused.Message, StringComparison.Ordinal);
            }
            else
            {
                Assert.Null(refused);
            }
        }
    }

    private static async Task LayAsync(HarnessFactory harness, TempDirectory temp, string tree)
    {
        async Task RepositoryAsync(string at, bool commit)
        {
            Directory.CreateDirectory(temp.Combine(at));
            await harness.RunGitAsync(temp.Combine(at), ["init", "--quiet", "."], Token);

            if (commit)
            {
                temp.WriteFile(Path.Combine(at, "f"), "f\n");
                await harness.RunGitAsync(temp.Combine(at), ["add", "f"], Token);
                await harness.RunGitAsync(temp.Combine(at), ["-c", "user.name=a", "-c", "user.email=a@example.com", "commit", "--quiet", "-m", "one"], Token);
            }
        }

        switch (tree)
        {
            case "nothing":
                break;
            case "files":
                temp.WriteFile(Path.Combine("build", "a", "f"), "f\n");
                break;
            case "own repository":
                await RepositoryAsync("build", commit: true);
                temp.WriteFile(Path.Combine("build", "out", "g"), "g\n");
                break;
            case "own repository, no commit":
                await RepositoryAsync("build", commit: false);
                break;
            case "repository deeper":
                await RepositoryAsync(Path.Combine("build", "deep"), commit: true);
                temp.WriteFile(Path.Combine("build", "x"), "x\n");
                break;
            case "submodule":
                await RepositoryAsync("build", commit: true);
                await harness.RunGitAsync(temp.Path, ["add", "build"], Token);
                await harness.RunGitAsync(temp.Path, ["commit", "--quiet", "-m", "a submodule"], Token);
                temp.WriteFile(Path.Combine("build", "out", "g"), "g\n");
                break;
            case "ignored":
                temp.WriteFile(".gitignore", "/build/\n");
                temp.WriteFile(Path.Combine("build", "t"), "t\n");
                temp.WriteFile(Path.Combine("build", "u"), "u\n");
                await harness.RunGitAsync(temp.Path, ["add", "--force", "build/t", ".gitignore"], Token);
                await harness.RunGitAsync(temp.Path, ["commit", "--quiet", "-m", "tracked where ignored"], Token);
                break;
            case "names":
                foreach (var name in new[] { "é b", "#a", "-d", "with space" })
                {
                    temp.WriteFile(Path.Combine(name, "f ü"), "f\n");
                }

                break;
            case "another case":
                temp.WriteFile(Path.Combine("Build", "f"), "f\n");
                break;
            case "a file":
                temp.WriteFile("build", "a file\n");
                break;
            case "deletion staged":
                temp.WriteFile(Path.Combine("build", "f"), "f\n");
                await harness.CommitAllAsync(temp.Path, "tracked", Token);
                await harness.RunGitAsync(temp.Path, ["rm", "--quiet", "--cached", "build/f"], Token);
                break;
            case "untracked files hidden":
                await harness.RunGitAsync(temp.Path, ["config", "status.showUntrackedFiles", "no"], Token);
                temp.WriteFile(Path.Combine("build", "f"), "f\n");
                break;
            case "untracked cache":
                await harness.RunGitAsync(temp.Path, ["config", "core.untrackedCache", "true"], Token);
                temp.WriteFile(Path.Combine("build", "f"), "f\n");
                await harness.RunGitAsync(temp.Path, ["status"], Token);
                temp.WriteFile(Path.Combine("build", "g"), "g\n");
                break;
            case "pattern" or "magic":
                temp.WriteFile(Path.Combine("a", "build", "f"), "f\n");
                temp.WriteFile(Path.Combine("a", "x.log"), "x\n");
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(tree), tree, "no such tree");
        }
    }

    /// <summary>
    /// How a repository stands is told by one git as each question asked alone tells it - on a branch whose name a tag or a remote's branch has too, on none, in a linked
    /// worktree - and by the questions alone where git does not answer all of them: no commit yet, a repository with no work tree.
    /// </summary>
    [Theory]
    [InlineData("branch", true)]
    [InlineData("branch a tag is named as", true)]
    [InlineData("branch a remote's is named as", true)]
    [InlineData("detached", true)]
    [InlineData("shallow", true)]
    [InlineData("linked worktree", true)]
    [InlineData("no commit", false)]
    public async Task HowARepositoryStands_IsToldByOneGit_AsEachQuestionAloneTellsIt(string of, bool byOne)
    {
        using var temp = new TempDirectory();
        var (harness, counted) = await PrepareAsync(temp);
        var git = harness.GitClient;
        var directory = temp.Path;

        switch (of)
        {
            case "branch a tag is named as":
                await harness.RunGitAsync(directory, ["checkout", "--quiet", "-b", "both/named"], Token);
                await harness.RunGitAsync(directory, ["tag", "both/named"], Token);
                break;
            case "branch a remote's is named as":
                // The branch 'named' of a remote 'both': git spells the local one short where it is asked loosely, and by its ref where strictly.
                await harness.RunGitAsync(directory, ["checkout", "--quiet", "-b", "both/named"], Token);
                await harness.RunGitAsync(directory, ["update-ref", "refs/remotes/both/named", "HEAD"], Token);
                break;
            case "detached":
                await harness.RunGitAsync(directory, ["checkout", "--quiet", "--detach"], Token);
                break;
            case "shallow":
                File.WriteAllText(temp.Combine(".git", "shallow"), (await git.ResolveCommitAsync(directory, "HEAD", Token))! + "\n");
                break;
            case "linked worktree":
                directory = temp.Combine("linked");
                await harness.RunGitAsync(temp.Path, ["worktree", "add", "--quiet", "-b", "other", directory], Token);
                break;
            case "no commit":
                directory = temp.Combine("unborn");
                Directory.CreateDirectory(directory);
                await harness.RunGitAsync(directory, ["init", "--quiet", "."], Token);
                break;
        }

        var head = await git.ResolveCommitAsync(directory, "HEAD", Token);
        var branch = head is null ? null : await git.GetBranchAsync(directory, Token);
        var (held, gits) = await AskedAsync(counted, () => git.ReadOwnHistoryAsync(directory, wanted: null, Token));

        Assert.NotNull(held);
        Assert.Equal((head, branch), (held.Head, held.Branch));
        Assert.Equal(of is "detached" or "no commit", held.Branch is null);
        Assert.Equal(byOne, gits is ["git rev-parse"]);
        Assert.Equal(await git.GetBranchAsync(directory, Token), (await git.GetBranchAndMergeHeadsAsync(directory, Token)).Branch);

        // What is asked of the repository's history is answered the same whichever way it was told how it stands.
        if (head is not null)
        {
            var wanted = await git.DescribeHistoryAsync(directory, whole: false, Token);
            var told = await git.DescribeHistoryAsync(directory, head, whole: false, Token);
            var own = await git.ReadOwnHistoryAsync(directory, wanted, Token);

            Assert.Equal((wanted.Commit, wanted.ObjectFormat), (told.Commit, told.ObjectFormat));
            Assert.Equal(wanted.Boundary, told.Boundary);
            Assert.Equal(of == "shallow" ? [head] : [], wanted.Boundary);
            Assert.True(own!.Holds);
        }
    }

    /// <summary>A directory in another's work tree, and one in no repository, is no repository of its own: nothing is told of the one around it, and nothing more is asked of it.</summary>
    [Fact]
    public async Task ADirectoryThatIsNoRepositorysTop_IsToldNothingOfTheOneAroundIt()
    {
        using var temp = new TempDirectory();
        using var outside = new TempDirectory();
        var (harness, counted) = await PrepareAsync(temp);
        var below = Directory.CreateDirectory(temp.Combine("a", "b")).FullName;

        var (held, gits) = await AskedAsync(counted, () => harness.GitClient.ReadOwnHistoryAsync(below, wanted: null, Token));

        Assert.Null(held);
        Assert.Equal(["git rev-parse"], gits);
        Assert.Null(await harness.GitClient.ReadOwnHistoryAsync(outside.Path, wanted: null, Token));
    }

    /// <summary>
    /// The gits of a sync that finds nothing changed: each of the tree's questions once, its status one for all it withholds, and how the copy stands by one.
    /// One more here is a start every leg of every run makes.
    /// </summary>
    [Fact]
    public async Task ASyncThatFindsNothingChanged_AsksEachQuestionOnce()
    {
        using var temp = new TempDirectory();
        CountingProcesses? counted = null;
        var harness = new HarnessFactory(processes: inner => counted = new CountingProcesses(inner));
        temp.WriteFile(Path.Combine("src", "a.c"), "a\n");
        temp.WriteFile(".gitignore", "build/\n");
        await harness.InitializeHarnessAsync(temp.Path, Token, new HarnessConfig());
        await harness.CommitAllAsync(temp.Path, "the harness", Token);
        var service = SyncKit.Service(harness);
        var copy = SyncKit.CopyPath(temp);

        try
        {
            await service.SyncAsync(temp.Path, SyncKit.Transport(harness), copy, new SyncOptions(), Token);
            var from = counted!.Started.Count;

            await service.SyncAsync(temp.Path, SyncKit.Transport(harness), copy, new SyncOptions(), Token);

            var gits = counted.Started.Skip(from).ToLookup(git => string.Equals(git.WorkingDirectory, temp.Path, StringComparison.OrdinalIgnoreCase));

            // Whether modes are trusted is asked of git's settings where the system keeps them.
            var tree = gits[true].Where(git => CountingProcesses.Named(git) != "git config").Select(git => string.Join(' ', git.Arguments)).ToList();
            var there = gits[false].Select(CountingProcesses.Named).Where(git => git != "git config").ToList();

            Assert.Equal(tree.Distinct(StringComparer.Ordinal), tree);
            Assert.Single(tree, asked => asked.Contains(" status ", StringComparison.Ordinal));
            Assert.Single(tree, asked => asked.Contains("ls-files --stage", StringComparison.Ordinal));
            Assert.Equal(["git rev-parse", "git cat-file", "git rev-parse", "git rev-parse", "git ls-files"], there);
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
        }
    }

    /// <summary>
    /// A copy's index that lists what it is to list already is left as it is, bytes and all, with what a git wrote in it of each file's standing; and one that
    /// differs in anything - a file's bytes, its mode, one more, one less, a mark that hides an edit, a conflict, bytes no git reads, a part of it kept in a
    /// second file - is built afresh.
    /// </summary>
    [Theory]
    [InlineData("nothing")]
    [InlineData("content")]
    [InlineData("mode")]
    [InlineData("one more")]
    [InlineData("one less")]
    [InlineData("marked")]
    [InlineData("conflict")]
    [InlineData("damaged")]
    [InlineData("split")]
    [InlineData("gone")]
    public async Task AnIndexThatListsWhatItIsTo_IsLeftAsItIs_AndAnyOtherIsBuiltAfresh(string differs)
    {
        using var temp = new TempDirectory();
        var (harness, counted) = await PrepareAsync(temp);
        temp.WriteFile("a.txt", "a\n");
        temp.WriteFile("run é.sh", "run\n");
        string[] files = ["a.txt", "run é.sh"];
        var runs = OperatingSystem.IsWindows() ? new HashSet<string>(StringComparer.Ordinal) { "run é.sh" } : [];
        var index = temp.Combine(".git", "index");
        await harness.GitClient.IndexExactlyAsync(temp.Path, files, runs, Token);
        await harness.RunGitAsync(temp.Path, ["status"], Token);
        var wanted = await harness.GitClient.ListIndexAsync(temp.Path, Token);
        Assert.Equal(files, wanted.Select(entry => entry.Path));

        switch (differs)
        {
            case "content":
                temp.WriteFile("a.txt", "b\n");
                break;
            case "mode":
                await harness.RunGitAsync(temp.Path, ["update-index", "--chmod=+x", "a.txt"], Token);
                break;
            case "one more":
                temp.WriteFile("c.txt", "c\n");
                await harness.RunGitAsync(temp.Path, ["add", "c.txt"], Token);
                break;
            case "one less":
                await harness.RunGitAsync(temp.Path, ["rm", "--quiet", "--cached", "a.txt"], Token);
                break;
            case "marked":
                await harness.RunGitAsync(temp.Path, ["update-index", "--assume-unchanged", "a.txt"], Token);
                break;
            case "conflict":
                // Changed there and deleted here since what both came from: two entries, as many as are wanted, both of one file.
                await harness.RunGitAsync(temp.Path, ["rm", "--quiet", "--cached", "run é.sh"], Token);
                var both = await TreeAsync();
                temp.WriteFile("a.txt", "theirs\n");
                await harness.RunGitAsync(temp.Path, ["add", "a.txt"], Token);
                var theirs = await TreeAsync();
                temp.WriteFile("a.txt", "a\n");
                await harness.RunGitAsync(temp.Path, ["read-tree", "--empty"], Token);
                var ours = await TreeAsync();
                await harness.RunGitAsync(temp.Path, ["read-tree", "-m", both, ours, theirs], Token);
                Assert.Equal([1, 3], (await harness.GitClient.ListIndexAsync(temp.Path, Token)).Select(entry => entry.Stage));
                break;
            case "damaged":
                File.WriteAllBytes(index, new byte[File.ReadAllBytes(index).Length]);
                break;
            case "split":
                await harness.RunGitAsync(temp.Path, ["update-index", "--split-index"], Token);
                Assert.NotEmpty(Directory.GetFiles(temp.Combine(".git"), "sharedindex.*"));
                break;
            case "gone":
                File.Delete(index);
                break;
        }

        var before = File.Exists(index) ? await File.ReadAllBytesAsync(index, Token) : [];
        var (_, gits) = await AskedAsync(counted, async () =>
        {
            await harness.GitClient.IndexExactlyAsync(temp.Path, files, runs, Token);
            return true;
        });
        var after = await harness.GitClient.ListIndexAsync(temp.Path, Token);

        Assert.Equal(differs != "nothing", gits.Contains("git update-index"));

        // git reads, and writes an object of, a file the index does not list as it stands, and no other.
        Assert.Equal(differs is "content" or "one less" or "conflict" or "damaged" or "split" or "gone", gits.Contains("git hash-object"));
        Assert.Equal(differs == "nothing", Convert.ToHexString(before) == Convert.ToHexString(await File.ReadAllBytesAsync(index, Token)));
        Assert.Equal(differs == "content", !wanted.SequenceEqual(after));
        Assert.Equal(files, after.Select(entry => entry.Path));
        Assert.All(after, entry => Assert.Equal(('H', 0), (entry.Tag, entry.Stage)));

        async Task<string> TreeAsync() => Assert.Single((await harness.RunGitAsync(temp.Path, ["write-tree"], Token)).OutputLines);
    }

    /// <summary>
    /// A pipe put in the place of a copy's index, as what works there can put one, is never waited on, and neither is one in the place of the second file a split
    /// index names: the index is built afresh over it, and lists the files.
    /// </summary>
    /// <param name="at">Where the pipe is put.</param>
    [Theory]
    [InlineData("index")]
    [InlineData("second file")]
    [InlineData("second file, its name in another case")]
    [UnsupportedOSPlatform("windows")]
    public async Task APipeInTheIndexsPlace_IsNeverWaitedOn(string at)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows keeps no pipe in a directory.");

        using var temp = new TempDirectory();
        var (harness, _) = await PrepareAsync(temp);
        temp.WriteFile("a.txt", "a\n");
        var none = new HashSet<string>(StringComparer.Ordinal);
        await harness.GitClient.IndexExactlyAsync(temp.Path, ["a.txt"], none, Token);

        if (at != "index")
        {
            await harness.RunGitAsync(temp.Path, ["update-index", "--split-index"], Token);
        }

        var piped = at == "index" ? temp.Combine(".git", "index") : Assert.Single(Directory.GetFiles(temp.Combine(".git"), "sharedindex.*"));
        File.Delete(piped);
        TestLinks.Fifo(at.EndsWith("case", StringComparison.Ordinal) ? piped.Replace("sharedindex.", "SharedIndex.", StringComparison.Ordinal) : piped);

        await harness.GitClient.IndexExactlyAsync(temp.Path, ["a.txt"], none, Token).WaitAsync(TestBound.Hang.Span, Token);

        Assert.Equal(["a.txt"], (await harness.GitClient.ListIndexAsync(temp.Path, Token)).Select(entry => entry.Path));
    }
}
