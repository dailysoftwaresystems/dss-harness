using DssHarness.Core.Git;

namespace DssHarness.Tests;

/// <summary>
/// The questions one git answers together (<see cref="IGitClient.GetStatusAtHeadAsync"/>,
/// <see cref="IGitClient.ReadStatusAtHeadAsync(string, CancellationToken)"/>, <see cref="IGitClient.ListWorkingFilesAtHeadAsync"/>,
/// <see cref="IGitClient.GetLocationAtHeadAsync"/>, <see cref="IGitClient.ResolveCommitsAsync"/>,
/// <see cref="IGitClient.DeleteRefsAsync"/>, <see cref="IGitClient.GetBranchAndMergeHeadsAsync"/>, <see cref="GitRemotes.RemotesAsync"/>): each answers what its parts answer asked one by one, over every kind of
/// change, and starts git once.
/// </summary>
public sealed class GitQuestionsJoinedTests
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
    /// A tree in the middle of a merge that stopped at a conflict, holding one change of every kind status tells: the
    /// conflicted path sorted between the others, a file staged, one renamed, one edited, one staged and edited again, one
    /// deleted, one untracked beside a directory of two, names with a space and with a letter outside ASCII among them.
    /// </summary>
    private static async Task EveryChangeAsync(HarnessFactory harness, TempDirectory temp)
    {
        foreach (var name in new[] { "b edited.txt", "c conflict.txt", "d deleted.txt", "e twice.txt", "from.txt", "é.txt" })
        {
            temp.WriteFile(name, string.Concat(Enumerable.Range(1, 20).Select(line => $"{name} {line}\n")));
        }

        await harness.CommitAllAsync(temp.Path, "base", Token);
        await harness.RunGitAsync(temp.Path, ["checkout", "--quiet", "-b", "other"], Token);
        temp.WriteFile("c conflict.txt", "theirs\n");
        await harness.CommitAllAsync(temp.Path, "theirs", Token);
        await harness.RunGitAsync(temp.Path, ["checkout", "--quiet", "-"], Token);
        temp.WriteFile("c conflict.txt", "ours\n");
        await harness.CommitAllAsync(temp.Path, "ours", Token);
        Assert.False((await harness.GitClient.RunAsync(temp.Path, ["merge", "other"], cancellationToken: Token)).Succeeded);

        temp.WriteFile("a staged.txt", "new\n");
        temp.WriteFile("e twice.txt", "once\n");
        await harness.RunGitAsync(temp.Path, ["add", "--", "a staged.txt", "e twice.txt"], Token);
        temp.WriteFile("e twice.txt", "twice\n");
        await harness.RunGitAsync(temp.Path, ["mv", "from.txt", "to the end.txt"], Token);
        temp.WriteFile("b edited.txt", "edited\n");
        temp.WriteFile("é.txt", "edited\n");
        File.Delete(temp.Combine("d deleted.txt"));
        temp.WriteFile("untracked.txt", "new\n");
        temp.WriteFile(Path.Combine("made", "one.txt"), "one\n");
        temp.WriteFile(Path.Combine("made", "two.txt"), "two\n");
    }

    /// <summary>A status told with HEAD holds the entries the status alone does, in its order, and the commit HEAD names - untracked directories whole or file by file, and with a directory left out.</summary>
    [Fact]
    public async Task AStatusAtHead_IsTheStatusAndTheCommit_OverEveryKindOfChange_ByOneGit()
    {
        using var temp = new TempDirectory();
        var (harness, counted) = await PrepareAsync(temp);
        await EveryChangeAsync(harness, temp);
        await harness.RunGitAsync(temp.Path, ["config", "core.ignorecase", "true"], Token);
        var git = harness.GitClient;
        var head = await git.ResolveCommitAsync(temp.Path, "HEAD", Token);
        var whole = await git.GetStatusAsync(temp.Path, Token);

        Assert.Equal(
            ["A  a staged.txt", " M b edited.txt", "UU c conflict.txt", " D d deleted.txt", "MM e twice.txt", "R  to the end.txt", " M é.txt", "?? made/", "?? untracked.txt"],
            whole.Select(entry => entry.Line));

        // Beside each status, whether the repository ignores case, asked where a file is untracked and the disk finds its name in another case.
        string[] once = Core.FileSystem.PathCase.In(harness.FileSystem, temp.Path).Equals("a", "A") ? ["git status", "git config"] : ["git status"];
        var (normal, normalGits) = await AskedAsync(counted, () => git.GetStatusAtHeadAsync(temp.Path, [], Token));
        var (all, allGits) = await AskedAsync(counted, () => git.ReadStatusAtHeadAsync(temp.Path, Token));
        var (less, lessGits) = await AskedAsync(counted, () => git.GetStatusAtHeadAsync(temp.Path, [temp.Combine("made")], Token));
        var (allLess, allLessGits) = await AskedAsync(counted, () => git.ReadStatusAtHeadAsync(temp.Path, [temp.Combine("made")], Token));

        Assert.Equal(head, normal.Head);
        Assert.Equal(once, normalGits);
        Assert.Equal(whole, normal.Entries);
        Assert.Equal(head, all.Head);
        Assert.Equal(once, allGits);
        Assert.Equal(await git.ReadStatusAsync(temp.Path, Token), all.Entries);
        Assert.Equal(head, less.Head);
        Assert.Equal(once, lessGits);
        Assert.Equal(whole.Where(entry => entry.Path.Text != "made/"), less.Entries);
        Assert.Equal(head, allLess.Head);
        Assert.Equal(once, allLessGits);
        Assert.Equal(all.Entries.Where(entry => !entry.Path.Text.StartsWith("made/", StringComparison.Ordinal)), allLess.Entries);
    }

    /// <summary>
    /// The branch and the commits a merge brings in are told together as each is told alone: on a branch, one a tag is named as, one named as the
    /// words git writes for none, on none, with no commit yet, one named HEAD, and in a merge that stopped - by one git but where git does not answer both.
    /// </summary>
    [Theory]
    [InlineData("work", true)]
    [InlineData("tagged", true)]
    [InlineData("(detached)", true)]
    [InlineData("none", true)]
    [InlineData("merging", true)]
    [InlineData("HEAD", false)]
    [InlineData("no commit", false)]
    public async Task TheBranchAndTheMergeUnderWay_AreEachAsAskedAlone(string on, bool byOne)
    {
        using var temp = new TempDirectory();
        var (harness, counted) = await PrepareAsync(temp);
        var git = harness.GitClient;
        string[][] made = on switch
        {
            "merging" => [],
            "tagged" => [["checkout", "--quiet", "-b", "tagged"], ["tag", "tagged"]],
            "none" => [["checkout", "--quiet", "--detach"]],
            "HEAD" => [["update-ref", "refs/heads/HEAD", "HEAD"], ["symbolic-ref", "HEAD", "refs/heads/HEAD"]],
            "no commit" => [["symbolic-ref", "HEAD", "refs/heads/unborn"]],
            _ => [["checkout", "--quiet", "-b", on]],
        };

        foreach (var arguments in made)
        {
            await harness.RunGitAsync(temp.Path, arguments, Token);
        }

        if (on == "merging")
        {
            await EveryChangeAsync(harness, temp);
        }

        var branch = await git.GetBranchAsync(temp.Path, Token);
        var heads = await git.ListMergeHeadsAsync(temp.Path, Token);
        var ((said, merging), gits) = await AskedAsync(counted, () => git.GetBranchAndMergeHeadsAsync(temp.Path, Token));

        Assert.Equal((branch, on == "none"), (said, said is null));
        Assert.Equal(heads, merging);
        Assert.Equal(on == "merging" ? 1 : 0, merging.Count);
        Assert.Equal(byOne ? ["git rev-parse"] : ["git rev-parse", "git symbolic-ref", "git rev-parse"], gits);
    }

    /// <summary>
    /// The remotes and the one each branch tracks, told together, are those git lists and says one by one: names with a dot, a space and capitals, one with no address,
    /// a setting of no remote, one git passes by, a branch set twice, one that tracks the repository itself, and none at all.
    /// </summary>
    [Fact]
    public async Task TheRemotesNamed_AreThoseGitLists_AndSaysOfEachBranch()
    {
        using var temp = new TempDirectory();
        var (harness, counted) = await PrepareAsync(temp);
        var git = harness.GitClient;

        var none = await git.RemotesAsync(temp.Path, Token);
        Assert.Empty(none.Names);
        Assert.Empty(none.Tracked);

        await File.AppendAllTextAsync(
            temp.Combine(".git", "config"),
            "[remote \"up.stream\"]\n\turl = u\n\tfetch = +refs/heads/*:refs/remotes/up/*\n[remote \"Fork\"]\n\tprune = true\n[remote \"a b\"]\n\turl = v\n[remote]\n\tpushDefault = nowhere\n"
                + "[remote \"/passed\"]\n\turl = w\n[branch \"work/one.two\"]\n\tremote = Fork\n\tremote = up.stream\n\tmerge = refs/heads/x\n[branch \"own\"]\n\tremote = .\n[branch \"bare\"]\n\tmerge = refs/heads/x\n",
            Token);

        var (told, gits) = await AskedAsync(counted, () => git.RemotesAsync(temp.Path, Token));

        Assert.Equal(["git config"], gits);
        Assert.Equal(["Fork", "a b", "up.stream"], told.Names);
        Assert.Equal((await harness.RunGitAsync(temp.Path, ["remote"], Token)).OutputLines, told.Names);
        Assert.Equal([("own", "."), ("work/one.two", "up.stream")], told.Tracked.Select(branch => (branch.Key, branch.Value)).Order());

        foreach (var (branch, remote) in told.Tracked)
        {
            Assert.Equal([remote], (await harness.RunGitAsync(temp.Path, ["config", "--get", $"branch.{branch}.remote"], Token)).OutputLines);
        }
    }

    /// <summary>The working files told with HEAD are those told alone, and the commit is HEAD's, by one git.</summary>
    [Fact]
    public async Task TheWorkingFilesAtHead_AreTheWorkingFilesAndTheCommit_ByOneGit()
    {
        using var temp = new TempDirectory();
        var (harness, counted) = await PrepareAsync(temp);
        await EveryChangeAsync(harness, temp);
        var git = harness.GitClient;
        var alone = await git.ListWorkingFilesAsync(temp.Path, Token);

        var (told, gits) = await AskedAsync(counted, () => git.ListWorkingFilesAtHeadAsync(temp.Path, Token));

        Assert.Equal(["git status"], gits);
        Assert.Equal(alone, told.Files);
        Assert.Equal(11, told.Files.Count);
        Assert.Equal(await git.ResolveCommitAsync(temp.Path, "HEAD", Token), told.Head);
    }

    /// <summary>Between two askings HEAD moves and the tree changes, by a git that is not the tool's: each asking answers the tree as it stands then, a repository with no commit yet among them.</summary>
    [Fact]
    public async Task EachAsking_AnswersTheTreeAsItStandsThen_NoCommitYetAmongThem()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var git = harness.GitClient;
        await harness.RunGitAsync(temp.Path, ["init", "--quiet", "."], Token);
        await harness.RunGitAsync(temp.Path, ["config", "user.name", "a"], Token);
        await harness.RunGitAsync(temp.Path, ["config", "user.email", "a@example.com"], Token);
        temp.WriteFile("one.txt", "one\n");

        var unborn = await git.GetStatusAtHeadAsync(temp.Path, [], Token);
        Assert.Null(unborn.Head);
        Assert.Equal(["?? one.txt"], unborn.Entries.Select(entry => entry.Line));
        Assert.Null((await git.ListWorkingFilesAtHeadAsync(temp.Path, Token)).Head);
        Assert.Equal((await git.GetLocationAsync(temp.Path, Token), null), await git.GetLocationAtHeadAsync(temp.Path, Token));

        await harness.CommitAllAsync(temp.Path, "first", Token);
        var first = await git.ResolveCommitAsync(temp.Path, "HEAD", Token);
        var clean = await git.GetStatusAtHeadAsync(temp.Path, [], Token);
        Assert.NotNull(first);
        Assert.Equal(first, clean.Head);
        Assert.Empty(clean.Entries);
        Assert.Equal((await git.GetLocationAsync(temp.Path, Token), first), await git.GetLocationAtHeadAsync(temp.Path, Token));

        temp.WriteFile("one.txt", "two\n");
        await harness.CommitAllAsync(temp.Path, "second", Token);
        temp.WriteFile("one.txt", "three\n");
        var second = await git.ResolveCommitAsync(temp.Path, "HEAD", Token);
        var moved = await git.GetStatusAtHeadAsync(temp.Path, [], Token);
        Assert.NotEqual(first, second);
        Assert.Equal(second, moved.Head);
        Assert.Equal([" M one.txt"], moved.Entries.Select(entry => entry.Line));
        Assert.Equal(second, (await git.ListWorkingFilesAtHeadAsync(temp.Path, Token)).Head);
        Assert.Equal(second, (await git.GetLocationAtHeadAsync(temp.Path, Token)).Head);
    }

    /// <summary>Where a directory is and its HEAD are asked of one git, below the top too.</summary>
    [Fact]
    public async Task ALocationAtHead_IsTheLocationAndTheCommit_ByOneGit()
    {
        using var temp = new TempDirectory();
        var (harness, counted) = await PrepareAsync(temp);
        var below = Directory.CreateDirectory(temp.Combine("a", "b")).FullName;
        var head = await harness.GitClient.ResolveCommitAsync(temp.Path, "HEAD", Token);
        var location = await harness.GitClient.GetLocationAsync(below, Token);

        var (told, gits) = await AskedAsync(counted, () => harness.GitClient.GetLocationAtHeadAsync(below, Token));

        Assert.Equal(["git rev-parse"], gits);
        Assert.Equal("a/b/", location!.Prefix);
        Assert.Equal((location, head), told);
    }

    /// <summary>The commits many refs name are asked of one git, each in its place: a ref that is not there, and one that names no commit, name none; of none where none is asked.</summary>
    [Fact]
    public async Task TheCommitsManyRefsName_AreAskedOfOneGit_EachInItsPlace()
    {
        using var temp = new TempDirectory();
        var (harness, counted) = await PrepareAsync(temp);
        temp.WriteFile("one.txt", "one\n");
        await harness.CommitAllAsync(temp.Path, "one", Token);
        var blob = Assert.Single((await harness.RunGitAsync(temp.Path, ["rev-parse", "HEAD:one.txt"], Token)).OutputLines);
        await harness.RunGitAsync(temp.Path, ["update-ref", "refs/harness/worktree-base/a", "HEAD~1"], Token);
        await harness.RunGitAsync(temp.Path, ["update-ref", "refs/harness/worktree-base/b", "HEAD"], Token);
        await harness.RunGitAsync(temp.Path, ["update-ref", "refs/harness/worktree-base/blob", blob], Token);
        await harness.RunGitAsync(temp.Path, ["tag", "-a", "-m", "tagged", "v1", "HEAD"], Token);
        string[] references = ["refs/harness/worktree-base/b", "refs/harness/worktree-base/gone", "refs/harness/worktree-base/a", "refs/harness/worktree-base/blob", "refs/tags/v1"];
        var alone = new List<string?>();

        foreach (var reference in references)
        {
            alone.Add(await harness.GitClient.ResolveCommitAsync(temp.Path, reference, Token));
        }

        var (told, gits) = await AskedAsync(counted, () => harness.GitClient.ResolveCommitsAsync(temp.Path, references, Token));
        var (none, noGits) = await AskedAsync(counted, () => harness.GitClient.ResolveCommitsAsync(temp.Path, [], Token));

        Assert.Equal(["git cat-file"], gits);
        Assert.Equal(alone, told);
        Assert.Equal([true, false, true, false, true], told.Select(commit => commit is not null));
        Assert.Equal(told[0], told[4]);
        Assert.Empty(none);
        Assert.Empty(noGits);
    }

    /// <summary>Refs are deleted by one git, one that is not there deleted already; one that cannot be deleted keeps no other, and is said with why.</summary>
    [Fact]
    public async Task RefsAreDeletedByOneGit_AndOneThatCannotBe_KeepsNoOther()
    {
        using var temp = new TempDirectory();
        var (harness, counted) = await PrepareAsync(temp);
        const string Base = "refs/harness/worktree-base/a";
        const string Moving = "refs/harness/worktree-moving/a";

        async Task<IReadOnlyList<string>> StandingAsync()
            => (await harness.RunGitAsync(temp.Path, ["for-each-ref", "--format=%(refname)", "refs/harness"], Token)).OutputLines;

        await harness.RunGitAsync(temp.Path, ["update-ref", Base, "HEAD"], Token);
        var (left, gits) = await AskedAsync(counted, () => harness.GitClient.DeleteRefsAsync(temp.Path, [Base, Moving], Token));

        Assert.Equal(["git update-ref"], gits);
        Assert.Empty(left);
        Assert.Empty(await StandingAsync());

        // Another git's lock on the one: the other goes all the same.
        await harness.RunGitAsync(temp.Path, ["update-ref", Base, "HEAD"], Token);
        await harness.RunGitAsync(temp.Path, ["update-ref", Moving, "HEAD"], Token);
        File.WriteAllText(temp.Combine(".git", "refs", "harness", "worktree-base", "a.lock"), string.Empty);

        var (kept, keptGits) = await AskedAsync(counted, () => harness.GitClient.DeleteRefsAsync(temp.Path, [Base, Moving], Token));

        Assert.Equal(["git update-ref", "git update-ref", "git update-ref"], keptGits);
        var (reference, why) = Assert.Single(kept);
        Assert.Equal(Base, reference);
        Assert.Contains("a.lock", why, StringComparison.Ordinal);
        Assert.Equal([Base], await StandingAsync());
    }
}
