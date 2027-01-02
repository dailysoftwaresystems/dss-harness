using DssHarness.Core.Agents.Runtime;

namespace DssHarness.Tests;

/// <summary>What a search and a listing leave out of the harness's own files, how they say it, and a search of one file.</summary>
public sealed partial class AgentToolRuntimeTests
{
    private const string OwnLeftOut = "[2 file(s) of the harness's own left out: path '.harness-config' reaches them]";

    /// <summary>
    /// A search or a listing from above the harness's own directory answers of the project alone and says in one line how many
    /// files it left out and the path that reaches them - given that path, or one below it, nothing of it is left out. Red
    /// where the workflow's own text is searched with the code, as it was: nine files of ten on a small project.
    /// </summary>
    [Fact]
    public async Task ASearchAndAListingFromAbove_LeaveTheHarnesssOwnFilesOut_AndSayThePathThatReachesThem()
    {
        await _harness.InitializeGitRepositoryAsync(_worktree, Token);
        Write("src/a.c", "code\n");
        Write(".harness-config/config.json", "code\n");
        Write(".harness-config/workflows/flow/flow.yml", "code\n");
        Write(".harness-configured/b.c", "code\n");
        await _harness.CommitAllAsync(_worktree, "files", Token);
        var runtime = Open();
        async Task<string> Search(params (string, object?)[] members) => (await Call(runtime, AgentTools.SearchFiles, [("pattern", "code"), .. members])).Text;
        async Task<string> Find(params (string, object?)[] members) => (await Call(runtime, AgentTools.FindFiles, members)).Text;

        Assert.Equal($".harness-configured/b.c\n 1: code\nsrc/a.c\n 1: code\n{OwnLeftOut}", await Search());
        Assert.Equal(await Search(), await Search(("path", ".")));
        Assert.Equal($".harness-configured/b.c\nREADME.md\nsrc/a.c\n{OwnLeftOut}", await Find(("pattern", "**/*")));

        // What the glob does not take is not said to be left out.
        Assert.Equal(".harness-configured/b.c\n 1: code\nsrc/a.c\n 1: code", await Search(("glob", "*.c")));
        Assert.Equal("src/a.c\n 1: code", await Search(("path", "src")));

        Assert.Equal(".harness-config/config.json\n 1: code\n.harness-config/workflows/flow/flow.yml\n 1: code", await Search(("path", ".harness-config")));
        Assert.Equal(".harness-config/workflows/flow/flow.yml\n 1: code", await Search(("path", ".harness-config/workflows")));
        Assert.Equal(".harness-config/config.json\n.harness-config/workflows/flow/flow.yml", await Find(("pattern", "**/*"), ("path", ".harness-config")));
    }

    /// <summary>
    /// A search or a listing whose glob takes the harness's own files alone says so, never that nothing matches the glob, and
    /// one that found no hit in the project's files says that it left files out.
    /// </summary>
    [Fact]
    public async Task ASearchThatTakesTheHarnesssOwnFilesAlone_SaysSo()
    {
        await _harness.InitializeGitRepositoryAsync(_worktree, Token);
        Write(".harness-config/config.json", "code\n");
        Write(".harness-config/other.json", "code\n");
        var runtime = Open();

        Assert.Equal($"no file but the harness's own is taken\n{OwnLeftOut}", (await Call(runtime, AgentTools.SearchFiles, ("pattern", "code"), ("glob", "*.json"))).Text);
        Assert.Equal($"no file but the harness's own is taken\n{OwnLeftOut}", (await Call(runtime, AgentTools.FindFiles, ("pattern", "*.json"))).Text);
        Assert.Equal($"no line matches, in 1 file(s) read\n{OwnLeftOut}", (await Call(runtime, AgentTools.SearchFiles, ("pattern", "code"))).Text);
    }

    /// <summary>
    /// A grep of a commit leaves the harness's own files out as a search of the tree does, in the same line, and a path - a
    /// directory or a file of the commit, theirs or the project's - is searched alone; one the commit holds nothing at is
    /// said to be none. Red where a commit's workflow text is searched with its code.
    /// </summary>
    [Fact]
    public async Task AGrepOfACommit_LeavesTheHarnesssOwnFilesOut_AndSearchesAPathAlone()
    {
        await _harness.InitializeGitRepositoryAsync(_worktree, Token);
        Write("src/a.c", "code\n");
        Write("src/b.h", "code\n");
        Write("srcs/c.c", "code\n");
        Write(".harness-config/config.json", "code\n");
        Write(".harness-config/workflows/flow/flow.yml", "code\n");
        await _harness.CommitAllAsync(_worktree, "files", Token);
        var runtime = Open();
        async Task<(bool, string)> Grep(params (string, object?)[] members)
            => Said(await Call(runtime, AgentTools.GitHistory, [("op", "grep"), ("commit", AtRef("HEAD")), ("pattern", "code"), .. members]));

        Assert.Equal((true, $"src/a.c\n 1: code\nsrc/b.h\n 1: code\nsrcs/c.c\n 1: code\n{OwnLeftOut}"), await Grep());
        Assert.Equal(await Grep(), await Grep(("path", ".")));
        Assert.Equal((true, "src/a.c\n 1: code\nsrcs/c.c\n 1: code"), await Grep(("glob", "*.c")));
        Assert.Equal((true, "no file but the harness's own is taken\n[1 file(s) of the harness's own left out: path '.harness-config' reaches them]"), await Grep(("glob", "*.json")));

        Assert.Equal((true, "src/a.c\n 1: code\nsrc/b.h\n 1: code"), await Grep(("path", "src")));
        Assert.Equal((true, "src/a.c\n 1: code"), await Grep(("path", "src/a.c")));
        Assert.Equal((true, "no file's path under 'src' at HEAD matches the glob '*.ts'"), await Grep(("path", "src"), ("glob", "*.ts")));
        Assert.Equal((true, ".harness-config/config.json\n 1: code\n.harness-config/workflows/flow/flow.yml\n 1: code"), await Grep(("path", ".harness-config")));
        Assert.Equal((true, ".harness-config/config.json\n 1: code"), await Grep(("path", ".harness-config/config.json")));
        Assert.Equal((false, "HEAD holds nothing at 'src/none.c', no file or directory"), await Grep(("path", "src/none.c")));
    }

    /// <summary>
    /// A search given a file as its path searches that file, with its context, whether or not git lists it; a path nothing
    /// stands at is said to be none. Red where a file is answered as no directory, so the agent has to ask again.
    /// </summary>
    [Fact]
    public async Task ASearchGivenAFile_SearchesThatFile()
    {
        await _harness.InitializeGitRepositoryAsync(_worktree, Token);
        Write(".gitignore", "made/\n");
        Write("src/a.c", "one\ntwo\nthree\n");
        Write("src/b.c", "two\n");
        Write("made/c.c", "two\n");
        Write(".harness-config/config.json", "two\n");
        var runtime = Open();
        async Task<string> Search(string path) => (await Call(runtime, AgentTools.SearchFiles, ("pattern", "two"), ("path", path), ("context", 1))).Text;

        Assert.Equal("src/a.c\n 1- one\n 2: two\n 3- three", await Search("src/a.c"));
        Assert.Equal("made/c.c\n 1: two", await Search("made/c.c"));
        Assert.Equal(".harness-config/config.json\n 1: two", await Search(".harness-config/config.json"));
        Assert.Equal("no line matches, in 1 file(s) read", await Search(".gitignore"));
        Assert.Equal("there is no file or directory at 'src/none.c'", await Search("src/none.c"));
    }

    /// <summary>
    /// Every file named by its path is searched, one of the harness's own state among them: neither a search nor a grep of a
    /// commit leaves out the one file it was asked for. Red where it is left out and the answer names the path just given.
    /// </summary>
    [Fact]
    public async Task ASearchGivenAFileOfTheHarnesssOwnState_SearchesIt()
    {
        await _harness.InitializeGitRepositoryAsync(_worktree, Token);

        foreach (var name in new[] { "lock.json", "synced-copy.json" })
        {
            Write($".harness-config/{name}", "code\n");
        }

        await _harness.CommitAllAsync(_worktree, "files", Token);
        var runtime = Open();

        foreach (var name in new[] { "lock.json", "synced-copy.json" })
        {
            var path = $".harness-config/{name}";

            Assert.Equal((true, $"{path}\n 1: code"), Said(await Call(runtime, AgentTools.SearchFiles, ("pattern", "code"), ("path", path))));
            Assert.Equal(
                (true, $"{path}\n 1: code"),
                Said(await Call(runtime, AgentTools.GitHistory, ("op", "grep"), ("commit", AtRef("HEAD")), ("pattern", "code"), ("path", path))));
        }
    }

    /// <summary>
    /// A link given by its path is searched as what it leads to, as view_file reads it, and refused where that is outside the
    /// agent's roots. Red where the call says nothing is there.
    /// </summary>
    [Fact]
    public async Task ASearchGivenALinkToAFile_SearchesWhatItLeadsTo()
    {
        await _harness.InitializeGitRepositoryAsync(_worktree, Token);
        Write("AGENTS.md", "code\n");
        var outside = Path.Combine(_outside, "outside.md");
        File.WriteAllText(outside, "code\n");
        TestLinks.OrSkip(() => File.CreateSymbolicLink(Path.Combine(_worktree, "CLAUDE.md"), Path.Combine(_worktree, "AGENTS.md")));
        TestLinks.OrSkip(() => File.CreateSymbolicLink(Path.Combine(_worktree, "OUT.md"), outside));
        var runtime = Open();

        Assert.Equal((true, "CLAUDE.md\n 1: code"), Said(await Call(runtime, AgentTools.SearchFiles, ("pattern", "code"), ("path", "CLAUDE.md"))));

        var refused = await Call(runtime, AgentTools.SearchFiles, ("pattern", "code"), ("path", "OUT.md"));
        Assert.False(refused.Ok);
        Assert.DoesNotContain("OUT.md:1", refused.Text, StringComparison.Ordinal);
    }
}
