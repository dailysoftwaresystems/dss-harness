using DssHarness.Core.Agents.Runtime;

namespace DssHarness.Tests;

public sealed partial class AgentToolRuntimeTests
{
    /// <summary>
    /// Each operation of git_history takes its own members alone: one it does not read, and one it needs left out, are
    /// refused before git is asked, naming what it takes.
    /// </summary>
    [Fact]
    public async Task GitHistory_EachOperation_TakesItsOwnMembersAlone()
    {
        await _harness.InitializeGitRepositoryAsync(_worktree, Token);
        var runtime = Open();

        Assert.Equal(
            (false, "log does not take commit: it takes from, to, paths, format"),
            Said(await Call(runtime, AgentTools.GitHistory, ("op", "log"), ("commit", "HEAD"))));
        Assert.Equal(
            (false, "file needs path: it takes commit, path, start_line, end_line"),
            Said(await Call(runtime, AgentTools.GitHistory, ("op", "file"), ("commit", "HEAD"))));
        Assert.Equal(
            (false, "status does not take paths: it takes no other member"),
            Said(await Call(runtime, AgentTools.GitHistory, ("op", "status"), ("paths", new[] { "a.txt" }))));
    }

    /// <summary>
    /// A commit is named by a name git resolves to a commit's id, which alone reaches git: a word that begins with '-' is
    /// refused before git reads it - never an option it obeys, nothing written where it points - and a name of no commit
    /// is said to be one.
    /// </summary>
    [Fact]
    public async Task GitHistory_ACommitNamedByAWordThatBeginsWithADash_IsRefusedBeforeGitReadsIt()
    {
        await _harness.InitializeGitRepositoryAsync(_worktree, Token);
        var runtime = Open();
        Assert.Equal(
            (false, "to '--output=written' is no name of a commit: name one by its hash, a branch, a tag or HEAD, never by a word that begins with '-'"),
            Said(await Call(runtime, AgentTools.GitHistory, ("op", "log"), ("to", "--output=written"))));
        Assert.False(File.Exists(Path.Combine(_worktree, "written")));
        Assert.Equal(
            (false, "commit 'no-such-branch' names no commit of the repository at '.'"),
            Said(await Call(runtime, AgentTools.GitHistory, ("op", "show"), ("commit", "no-such-branch"))));
    }

    /// <summary>
    /// A file the agent may not read is left out of every answer git_history gives - a diff, a commit's change, the
    /// changed names, a grep, the status - and counted, never shown; named alone, as a path or as the file to read or
    /// blame, it is refused.
    /// </summary>
    [Fact]
    public async Task GitHistory_AFileTheAgentMayNotRead_IsLeftOutOfEveryAnswer_AndCounted()
    {
        await _harness.InitializeGitRepositoryAsync(_worktree, Token);
        Write("src/a.cs", "beta one\n");
        Write("src/secret.cs", "beta hidden one\n");
        await _harness.CommitAllAsync(_worktree, "first", Token);
        Write("src/a.cs", "beta two\n");
        Write("src/secret.cs", "beta hidden two\n");
        await _harness.CommitAllAsync(_worktree, "second", Token);
        Write("src/a.cs", "beta three\n");
        Write("src/secret.cs", "beta hidden three\n");
        var runtime = Open(restrictions: [Restriction("Read(src/secret.cs)")]);
        const string LeftOut = "[1 file(s) you may not read were left out]";

        var diff = await Call(runtime, AgentTools.GitHistory, ("op", "diff"), ("from", "HEAD~1"), ("to", "HEAD"));
        var worked = await Call(runtime, AgentTools.GitHistory, ("op", "diff"), ("from", "HEAD"));
        var shown = await Call(runtime, AgentTools.GitHistory, ("op", "show"), ("commit", "HEAD"));
        var grep = await Call(runtime, AgentTools.GitHistory, ("op", "grep"), ("commit", "HEAD"), ("pattern", "beta"));

        foreach (var answer in new[] { diff, worked, shown, grep })
        {
            Assert.True(answer.Ok, answer.Text);
            Assert.DoesNotContain("hidden", answer.Text, StringComparison.Ordinal);
            Assert.EndsWith(LeftOut, answer.Text, StringComparison.Ordinal);
        }

        Assert.Contains("+beta two", diff.Text, StringComparison.Ordinal);
        Assert.Contains("+beta three", worked.Text, StringComparison.Ordinal);
        Assert.Contains("    second", shown.Text, StringComparison.Ordinal);
        Assert.Equal($"src/a.cs:1: beta two\n{LeftOut}", grep.Text);
        Assert.Equal(
            (true, $"M\tsrc/a.cs\n{LeftOut}"),
            Said(await Call(runtime, AgentTools.GitHistory, ("op", "diff"), ("from", "HEAD~1"), ("to", "HEAD"), ("names_only", true))));
        Assert.Equal((true, $" M src/a.cs\n{LeftOut}"), Said(await Call(runtime, AgentTools.GitHistory, ("op", "status"))));

        foreach (var refused in new[]
        {
            await Call(runtime, AgentTools.GitHistory, ("op", "file"), ("commit", "HEAD"), ("path", "src/secret.cs")),
            await Call(runtime, AgentTools.GitHistory, ("op", "blame"), ("path", "src/secret.cs")),
            await Call(runtime, AgentTools.GitHistory, ("op", "log"), ("paths", new[] { "src/secret.cs" })),
        })
        {
            Assert.False(refused.Ok);
            Assert.DoesNotContain("hidden", refused.Text, StringComparison.Ordinal);
            Assert.Contains("src/secret.cs", refused.Text, StringComparison.Ordinal);
        }

        var named = await Call(runtime, AgentTools.GitHistory, ("op", "log"), ("paths", new[] { "src/a.cs", "src/secret.cs" }));
        Assert.Equal(
            ["second", "first", "[1 path(s) you may not read were left out]"],
            named.Text.Split('\n').Select(line => line.Split('\t')[^1]));
    }

    /// <summary>
    /// The log names each commit by its short id, its date, its author and its subject, or tells its whole message; a
    /// file is read as a commit holds it, its lines numbered and ranged as a view ranges them; a blame tells each line its
    /// commit, then each commit's subject once; and a grep refuses a pattern that needs backtracking, as search_files does.
    /// </summary>
    [Fact]
    public async Task GitHistory_TellsTheLog_AFileAsACommitHoldsIt_AndItsBlame()
    {
        await _harness.InitializeGitRepositoryAsync(_worktree, Token);
        Write("a.txt", "one\ntwo\n");
        await _harness.CommitAllAsync(_worktree, "adds a\n\nwith a body", Token);
        var head = (await _harness.GitClient.ResolveCommitAsync(_worktree, "HEAD", Token))!;
        Write("a.txt", "changed since\n");
        var runtime = Open();

        var log = (await Call(runtime, AgentTools.GitHistory, ("op", "log"), ("paths", new[] { "a.txt" }))).Text.Split('\t');
        var full = (await Call(runtime, AgentTools.GitHistory, ("op", "log"), ("from", "HEAD~1"), ("format", "full"))).Text.Split('\n');

        Assert.Equal((head[..12], "Harness Test", "adds a"), (log[0], log[2], log[3]));
        Assert.Equal(["commit " + head, "Author: Harness Test <harness@test.invalid>"], full[..2]);
        Assert.Equal(["    adds a", "", "    with a body"], full[4..7]);
        Assert.Equal((true, "1\tone\n2\ttwo"), Said(await Call(runtime, AgentTools.GitHistory, ("op", "file"), ("commit", "HEAD"), ("path", "a.txt"))));
        Assert.Equal((true, "2\ttwo"), Said(await Call(runtime, AgentTools.GitHistory, ("op", "file"), ("commit", "HEAD"), ("path", "a.txt"), ("start_line", 2))));
        Assert.Equal(
            (false, "'a.txt' at HEAD has 2 line(s): start_line 3 is past its end"),
            Said(await Call(runtime, AgentTools.GitHistory, ("op", "file"), ("commit", "HEAD"), ("path", "a.txt"), ("start_line", 3))));

        var blame = (await Call(runtime, AgentTools.GitHistory, ("op", "blame"), ("path", "a.txt"), ("end_line", 1))).Text.Split('\n');

        Assert.Equal(3, blame.Length);
        Assert.StartsWith($"1\t{head[..12]} ", blame[0], StringComparison.Ordinal);
        Assert.EndsWith(" Harness Test\tone", blame[0], StringComparison.Ordinal);
        Assert.Equal(["", $"{head[..12]}\tadds a"], blame[1..]);

        var backtracking = await Call(runtime, AgentTools.GitHistory, ("op", "grep"), ("commit", "HEAD"), ("pattern", "(o)\\1"));
        Assert.False(backtracking.Ok);
        Assert.EndsWith(": write it without that", backtracking.Text, StringComparison.Ordinal);
    }

    /// <summary>
    /// A working directory reached through a link reads the history of the work tree it leads to, each path decided as the
    /// agent spells it: the root git names, its links resolved, is taken for the working directory as the agent spells it,
    /// never for a place every path of the agent's lies outside.
    /// </summary>
    [Fact]
    public async Task GitHistory_FromAWorkingDirectoryReachedThroughALink_ReadsThePathsAsTheAgentSpellsThem()
    {
        await _harness.InitializeGitRepositoryAsync(_worktree, Token);
        Write("src/a.cs", "beta\n");
        await _harness.CommitAllAsync(_worktree, "adds a", Token);
        var link = Path.Combine(_extra, "link");
        TestLinks.DirectoryLink(link, _worktree);
        var runtime = Open(working: link);

        Assert.Equal((true, "1\tbeta"), Said(await Call(runtime, AgentTools.GitHistory, ("op", "file"), ("commit", "HEAD"), ("path", "src/a.cs"))));
        Assert.Equal((true, "src/a.cs:1: beta"), Said(await Call(runtime, AgentTools.GitHistory, ("op", "grep"), ("commit", "HEAD"), ("pattern", "beta"), ("glob", "src/*"))));
    }

    /// <summary>A working directory in no git work tree has no history to read, and is said to be one.</summary>
    [Fact]
    public async Task GitHistory_OutsideAWorkTree_SaysThereIsNone()
    {
        var runtime = Open();

        Assert.Equal((false, "your working directory '.' is in no git work tree"), Said(await Call(runtime, AgentTools.GitHistory, ("op", "status"))));
    }

    private static (bool Ok, string Text) Said(AgentToolCallResult result) => (result.Ok, result.Text);
}
