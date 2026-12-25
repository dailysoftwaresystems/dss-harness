using System.Globalization;
using System.Text.Json.Nodes;
using DssHarness.Core.Agents.Runtime;
using DssHarness.Core.Git;
using DssHarness.Core.Processes;
using NSubstitute;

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
            Said(await Call(runtime, AgentTools.GitHistory, ("op", "log"), ("commit", AtRef("HEAD")))));
        Assert.Equal(
            (false, "file needs path: it takes commit, path, start_line, end_line"),
            Said(await Call(runtime, AgentTools.GitHistory, ("op", "file"), ("commit", AtRef("HEAD")))));
        Assert.Equal(
            (false, "status does not take paths: it takes no other member"),
            Said(await Call(runtime, AgentTools.GitHistory, ("op", "status"), ("paths", new[] { "a.txt" }))));
        Assert.Equal(
            (false, "refs does not take from: it takes no other member"),
            Said(await Call(runtime, AgentTools.GitHistory, ("op", "refs"), ("from", AtRef("HEAD")))));
    }

    /// <summary>
    /// A commit is never a text: one given as a word of git's revision grammar - an option, a step to an ancestor, a search
    /// of the commits' messages, a reflog's entry, a range - is refused by the schema before git is asked, and nothing is
    /// written where an option of git's would point.
    /// </summary>
    [Fact]
    public async Task GitHistory_ACommitGivenAsAText_IsRefusedByTheSchema_BeforeGitIsAsked()
    {
        await _harness.InitializeGitRepositoryAsync(_worktree, Token);
        var runtime = Open();

        foreach (var (member, named) in new[] { ("to", "--output=written"), ("from", "HEAD~1"), ("from", ":/initial"), ("from", "HEAD@{1}"), ("from", "HEAD..HEAD") })
        {
            var (ok, text) = Said(await Call(runtime, AgentTools.GitHistory, ("op", "log"), (member, named)));

            Assert.False(ok, named);
            Assert.StartsWith($"git_history's input does not hold: $.{member}: ", text, StringComparison.Ordinal);
            Assert.Contains(" is not an object; git_history takes ", text, StringComparison.Ordinal);
        }

        Assert.False(File.Exists(Path.Combine(_worktree, "written")));
    }

    /// <summary>
    /// A commit's form is held before git is asked, each refusal naming how a commit is named: an id or a ref, never both
    /// nor neither; an id of 4 to 64 of the hex digits 0-9 and a-f alone - a name, an option, a digit in upper case, too few
    /// or too many refused; a ref that is empty or holds a control character. Its steps' bounds are its schema's
    /// (<see cref="GitHistory_ACommitsSteps_AreHeldToTheirBoundsByTheSchema_BeforeGitIsAsked"/>).
    /// </summary>
    [Fact]
    public void GitHistory_ACommitsForm_IsHeldBeforeGitIsAsked_NamingHowACommitIsNamed()
    {
        string? Problem(JsonObject from) => GitHistoryTool.Problem("log", new JsonObject { ["op"] = "log", ["from"] = from });
        var named = AgentCommit.Named;

        Assert.Equal($"from gives neither id nor ref: name a commit by one, {named}", Problem(new JsonObject { ["ancestor"] = 1 }));
        Assert.Equal($"from gives both id and ref: name a commit by one, {named}", Problem(new JsonObject { ["id"] = "abcd", ["ref"] = "HEAD" }));
        Assert.Equal($"from id 'HEAD~1' is no commit's id: it holds 'H', which is no hex digit 0-9 or a-f; {named}", Problem(AtId("HEAD~1")));
        Assert.Equal($"from id 'head' is no commit's id: it holds 'h', which is no hex digit 0-9 or a-f; {named}", Problem(AtId("head")));
        Assert.Equal($"from gives both id and ref: name a commit by one, {named}", Problem(new JsonObject { ["id"] = "HEAD", ["ref"] = "HEAD" }));
        Assert.Null(Problem(AtId("HEAD", ancestor: 1)));
        Assert.Equal($"from id '--output=x' is no commit's id: it holds '-', which is no hex digit 0-9 or a-f; {named}", Problem(AtId("--output=x")));
        Assert.Equal($"from id 'ABCDEF' is no commit's id: it holds 'A', which is no hex digit 0-9 or a-f; {named}", Problem(AtId("ABCDEF")));
        Assert.Equal($"from id 'abc' is no commit's id: it is 3 digit(s) long, where an id or its start is 4 to 64; {named}", Problem(AtId("abc")));
        Assert.Equal($"from id '{new string('a', 65)}' is no commit's id: it is 65 digit(s) long, where an id or its start is 4 to 64; {named}", Problem(AtId(new string('a', 65))));
        Assert.Equal("from ref is empty: name a ref exactly as refs lists it, or HEAD", Problem(AtRef(string.Empty)));
        Assert.Equal("from ref holds a control character, which no ref's name holds", Problem(AtRef("main\nx")));
        Assert.Null(Problem(AtId("abcd", ancestor: 0, parent: 1)));
        Assert.Null(Problem(AtId(new string('f', 64))));
        Assert.Null(Problem(AtRef("refs/heads/main")));
    }

    /// <summary>
    /// An id of HEAD, which no commit's id can be, has one meaning and is read as the ref HEAD: the call is answered as the
    /// one that names the ref is, its steps walked alike. Red where it is refused for its form, so an agent has to ask again.
    /// </summary>
    [Fact]
    public async Task GitHistory_AnIdOfHead_IsReadAsTheRefHead()
    {
        await _harness.InitializeGitRepositoryAsync(_worktree, Token);
        var first = (await _harness.GitClient.ResolveCommitAsync(_worktree, "HEAD", Token))!;
        Write("a.txt", "two\n");
        await _harness.CommitAllAsync(_worktree, "second", Token);
        var head = (await _harness.GitClient.ResolveCommitAsync(_worktree, "HEAD", Token))!;
        var runtime = Open();
        var byId = await Call(runtime, AgentTools.GitHistory, ("op", "show"), ("commit", AtId("HEAD")));

        Assert.StartsWith($"commit {head}\n", byId.Text, StringComparison.Ordinal);
        Assert.Equal(Said(await Call(runtime, AgentTools.GitHistory, ("op", "show"), ("commit", AtRef("HEAD")))), Said(byId));
        Assert.Equal((first, null), await AgentCommit.ResolveAsync(_harness.GitClient, _worktree, AtId("HEAD", ancestor: 1), Token));
    }

    /// <summary>
    /// A diff given neither end is what the tree changed since HEAD, answered as the one from HEAD is; one given only the
    /// commit it reads to has no one meaning, and is refused saying both ways to ask. Red where the first is refused.
    /// </summary>
    [Fact]
    public async Task GitHistory_ADiffWithNeitherEnd_IsTheTreesChangeSinceHead_AndOneWithToAloneSaysHowToAsk()
    {
        Write("a.txt", "one\n");
        await _harness.InitializeGitRepositoryAsync(_worktree, Token);
        await _harness.CommitAllAsync(_worktree, "a.txt", Token);
        Write("a.txt", "two\n");
        var runtime = Open();
        var bare = Said(await Call(runtime, AgentTools.GitHistory, ("op", "diff")));

        Assert.Contains("\n-one\n+two", bare.Text, StringComparison.Ordinal);
        Assert.Equal(Said(await Call(runtime, AgentTools.GitHistory, ("op", "diff"), ("from", AtRef("HEAD")))), bare);
        Assert.Equal((true, "M\ta.txt"), Said(await Call(runtime, AgentTools.GitHistory, ("op", "diff"), ("names_only", true))));
        Assert.Equal(
            (false, "diff to a commit needs from, the commit to compare it with: give from beside to, or leave both out for what your tree changed since HEAD"),
            Said(await Call(runtime, AgentTools.GitHistory, ("op", "diff"), ("to", AtRef("HEAD")))));
    }

    /// <summary>
    /// A commit's steps are whole numbers its schema bounds - an ancestor 0 or more, a parent 1 or more, each no more than
    /// an int holds - and a call past one is refused by the schema, naming the member and the bound, before git is asked;
    /// a line below 1 and a context below 0 likewise.
    /// </summary>
    [Fact]
    public async Task GitHistory_ACommitsSteps_AreHeldToTheirBoundsByTheSchema_BeforeGitIsAsked()
    {
        await _harness.InitializeGitRepositoryAsync(_worktree, Token);
        var runtime = Open();

        foreach (var (input, problem) in new (JsonObject, string)[]
        {
            (new JsonObject { ["op"] = "log", ["from"] = AtRef("HEAD", ancestor: -1) }, "$.from.ancestor: -1 is less than 0, the least it may be"),
            (new JsonObject { ["op"] = "log", ["from"] = AtRef("HEAD", parent: 0) }, "$.from.parent: 0 is less than 1, the least it may be"),
            (new JsonObject { ["op"] = "show", ["commit"] = AtRef("HEAD", ancestor: 3_000_000_000L) }, "$.commit.ancestor: 3000000000 is more than 2147483647, the most it may be"),
            (new JsonObject { ["op"] = "file", ["commit"] = AtRef("HEAD"), ["path"] = "a.txt", ["start_line"] = 0 }, "$.start_line: 0 is less than 1, the least it may be"),
            (new JsonObject { ["op"] = "grep", ["commit"] = AtRef("HEAD"), ["pattern"] = "a", ["context"] = -1 }, "$.context: -1 is less than 0, the least it may be"),
        })
        {
            var refused = await runtime.RunAsync(new AgentToolCallRequest("g", AgentTools.GitHistory, input.ToJsonString()), Token);

            Assert.False(refused.Ok, problem);
            Assert.StartsWith($"git_history's input does not hold: {problem}; git_history takes ", refused.Text, StringComparison.Ordinal);
        }

        Assert.Equal(0, runtime.Tally.Denials);
    }

    /// <summary>
    /// A line or a context a long does not hold is refused by git_history's schema, whose most for each is a long's, before
    /// any of the tool's work: git is never asked - not even for the work tree's root - and the refusal, in the schema's one
    /// wording, names the member, the number as the call gave it and the bound. Red where such a member's schema says no
    /// most, so the number is met only where the tool reads it, after git has run.
    /// </summary>
    [Fact]
    public async Task GitHistory_ALineOrAContextALongDoesNotHold_IsRefusedByTheSchema_NoGitQuestionAsked()
    {
        await _harness.InitializeGitRepositoryAsync(_worktree, Token);
        var asked = 0;
        var runtime = Open(git: new InterceptingGitClient(_harness.GitClient) { BeforeEveryCall = () => asked++ });

        // What opening the runtime asks git is no call's question.
        asked = 0;

        foreach (var (input, problem) in new (JsonObject, string)[]
        {
            (new JsonObject { ["op"] = "file", ["commit"] = AtRef("HEAD"), ["path"] = "a.txt", ["start_line"] = JsonNode.Parse("1e400") }, "$.start_line: 1e400 is more than 9223372036854775807, the most it may be"),
            (new JsonObject { ["op"] = "blame", ["commit"] = AtRef("HEAD"), ["path"] = "a.txt", ["end_line"] = JsonNode.Parse("9223372036854775808") }, "$.end_line: 9223372036854775808 is more than 9223372036854775807, the most it may be"),
            (new JsonObject { ["op"] = "grep", ["commit"] = AtRef("HEAD"), ["pattern"] = "a", ["context"] = JsonNode.Parse("1e20") }, "$.context: 1e20 is more than 9223372036854775807, the most it may be"),
        })
        {
            var refused = await runtime.RunAsync(new AgentToolCallRequest("g", AgentTools.GitHistory, input.ToJsonString()), Token);

            Assert.Equal((false, false), (refused.Ok, refused.Ran));
            Assert.StartsWith($"git_history's input does not hold: {problem}; git_history takes ", refused.Text, StringComparison.Ordinal);
        }

        Assert.Equal(0, asked);
    }

    /// <summary>
    /// A commit named by its id is the one commit the repository holds whose id begins with it, read from its objects
    /// alone: its start or its whole id reads it, and a branch spelled as that start, pointing at another commit, never
    /// answers in its place; an id no commit's id begins with - a branch spelled in hex digits among them - is said to.
    /// </summary>
    [Fact]
    public async Task GitHistory_ACommitNamedByItsId_IsTheCommitWhoseIdBeginsWithIt_NeverARefsSpelledInHex()
    {
        await _harness.InitializeGitRepositoryAsync(_worktree, Token);
        var first = (await _harness.GitClient.ResolveCommitAsync(_worktree, "HEAD", Token))!;
        Write("a.txt", "two\n");
        await _harness.CommitAllAsync(_worktree, "second", Token);
        var head = (await _harness.GitClient.ResolveCommitAsync(_worktree, "HEAD", Token))!;
        await _harness.RunGitAsync(_worktree, ["branch", head[..8], first], Token);
        await _harness.RunGitAsync(_worktree, ["branch", "abcdef12", first], Token);
        var runtime = Open();

        foreach (var id in new[] { head[..12], head, head[..8], head[..7] })
        {
            var shown = await Call(runtime, AgentTools.GitHistory, ("op", "show"), ("commit", AtId(id)));

            Assert.True(shown.Ok, shown.Text);
            Assert.StartsWith($"commit {head}\n", shown.Text, StringComparison.Ordinal);
        }

        Assert.Equal(
            (false, "commit id '0000000000' begins the id of no commit the repository holds"),
            Said(await Call(runtime, AgentTools.GitHistory, ("op", "show"), ("commit", AtId("0000000000")))));
        Assert.Equal(
            (false, "commit id 'abcdef12' begins the id of no commit the repository holds"),
            Said(await Call(runtime, AgentTools.GitHistory, ("op", "show"), ("commit", AtId("abcdef12")))));
    }

    /// <summary>
    /// An id names a commit only where exactly one commit's id begins with it: two commits whose ids share a start are
    /// refused, naming how many it begins, and an object of another kind whose id shares a commit's start - a blob - is no
    /// commit, so the one commit beside it answers; a whole id answers as itself. Each is one question of git's, however
    /// many objects share the start - a tool's member and an action's commit input alike, resolved by the one owner
    /// (AgentCommit.ResolveIdAsync), the input's refusal said after its value.
    /// </summary>
    [Fact]
    public async Task GitHistory_AnIdThatBeginsSeveralCommitsIds_IsRefused_NamingHowMany_AnotherKindNeverCounted()
    {
        await _harness.InitializeGitRepositoryAsync(_worktree, Token);
        var head = (await _harness.GitClient.ResolveCommitAsync(_worktree, "HEAD", Token))!;
        var tree = (await _harness.RunGitAsync(_worktree, ["rev-parse", "HEAD^{tree}"], Token)).StandardOutput.Trim();
        var commits = await HashedAsync("commit", index => $"tree {tree}\nauthor A <a@example.com> 1700000000 +0000\ncommitter A <a@example.com> 1700000000 +0000\n\nm{index}\n");
        var blobs = await HashedAsync("blob", index => $"b{index}\n");

        // Starts no commit the repository held before shares, so each count below is of the objects written here alone.
        var pair = commits.Where(each => !head.StartsWith(each.Id[..4], StringComparison.Ordinal))
            .GroupBy(each => each.Id[..4], StringComparer.Ordinal)
            .First(group => group.Count() >= 2)
            .Take(2)
            .ToList();
        var blobStarts = blobs.Select(each => each.Id[..4]).ToHashSet(StringComparer.Ordinal);
        var beside = commits.First(each => !head.StartsWith(each.Id[..4], StringComparison.Ordinal) && each.Id[..4] != pair[0].Id[..4] && blobStarts.Contains(each.Id[..4]));
        var blob = blobs.First(each => each.Id[..4] == beside.Id[..4]);

        await WrittenAsync("commit", [.. pair, beside]);
        await WrittenAsync("blob", [blob]);

        foreach (var (start, answer, input) in new (string, (string?, string?), (string?, string?))[]
        {
            (pair[0].Id[..4], (null, $"id '{pair[0].Id[..4]}' begins the ids of 2 commit(s) the repository holds: give more of its id"), (null, "begins the ids of 2 commit(s) the repository holds: give more of its id")),
            (pair[0].Id, (pair[0].Id, null), (pair[0].Id, null)),
            (pair[1].Id, (pair[1].Id, null), (pair[1].Id, null)),
            (beside.Id[..4], (beside.Id, null), (beside.Id, null)),
            (blob.Id, (null, $"id '{blob.Id}' begins the id of no commit the repository holds"), (null, "begins the id of no commit the repository holds")),
        })
        {
            var asked = 0;
            var git = new InterceptingGitClient(_harness.GitClient) { BeforeEveryCall = () => asked++ };

            Assert.Equal(answer, await AgentCommit.ResolveAsync(git, _worktree, AtId(start), Token));
            Assert.Equal(input, await AgentCommit.ResolveIdAsync(git, _worktree, start, Token));
            Assert.Equal(2, asked);
        }

        var runtime = Open();

        Assert.Equal(
            (false, $"commit id '{pair[0].Id[..4]}' begins the ids of 2 commit(s) the repository holds: give more of its id"),
            Said(await Call(runtime, AgentTools.GitHistory, ("op", "show"), ("commit", AtId(pair[0].Id[..4])))));
        Assert.Equal(
            (false, $"commit id '{blob.Id}' begins the id of no commit the repository holds"),
            Said(await Call(runtime, AgentTools.GitHistory, ("op", "show"), ("commit", AtId(blob.Id)))));
    }

    /// <summary>
    /// The id git gives each of 2000 objects of <paramref name="kind"/>, the index-th holding <paramref name="text"/>(index),
    /// hashed by one git and written nowhere: enough that two share their first 4 digits, and the file each is read from.
    /// </summary>
    private async Task<IReadOnlyList<(string Name, string Id)>> HashedAsync(string kind, Func<int, string> text)
    {
        var directory = Directory.CreateDirectory(Path.Combine(_extra, kind)).FullName;
        var names = new List<string>();

        for (var index = 0; index < 2000; index++)
        {
            names.Add(index.ToString(CultureInfo.InvariantCulture));
            await File.WriteAllTextAsync(Path.Combine(directory, names[^1]), text(index), Token);
        }

        var ids = (await _harness.RunGitAsync(directory, [$"--git-dir={Path.Combine(_worktree, ".git")}", "hash-object", "--no-filters", "-t", kind, "--", .. names], Token)).OutputLines;

        Assert.Equal(names.Count, ids.Count);
        return [.. names.Select((name, at) => ($"{kind}/{name}", ids[at]))];
    }

    /// <summary>Writes <paramref name="objects"/> of <paramref name="kind"/> into the repository, each read from its file below the extra directory, under the id it was hashed to.</summary>
    private async Task WrittenAsync(string kind, (string Name, string Id)[] objects)
    {
        var written = await _harness.RunGitAsync(_extra, [$"--git-dir={Path.Combine(_worktree, ".git")}", "hash-object", "-w", "--no-filters", "-t", kind, "--", .. objects.Select(each => each.Name)], Token);

        Assert.Equal(objects.Select(each => each.Id), written.OutputLines);
    }

    /// <summary>
    /// refs lists HEAD, then every ref by its full name, each with the short id of the commit it names - a tag's own object
    /// peeled to it; a commit named by a ref is one of those by that name exactly, a short name refused naming the listing,
    /// and a ref that names no commit is said to.
    /// </summary>
    [Fact]
    public async Task GitHistory_ACommitNamedByARef_IsOneRefsLists_ByItsFullName()
    {
        await _harness.InitializeGitRepositoryAsync(_worktree, Token);
        var first = (await _harness.GitClient.ResolveCommitAsync(_worktree, "HEAD", Token))!;
        Write("a.txt", "two\n");
        await _harness.CommitAllAsync(_worktree, "second", Token);
        var head = (await _harness.GitClient.ResolveCommitAsync(_worktree, "HEAD", Token))!;
        var branch = (await _harness.GitClient.GetBranchAsync(_worktree, Token))!;
        await _harness.RunGitAsync(_worktree, ["branch", "older", first], Token);
        await _harness.RunGitAsync(_worktree, ["tag", "--annotate", "--message=first", "v1", first], Token);
        await _harness.RunGitAsync(_worktree, ["tag", "treetag", first + "^{tree}"], Token);
        var runtime = Open();

        var refs = await Call(runtime, AgentTools.GitHistory, ("op", "refs"));
        var listed = refs.Text.Split('\n');
        var tree = listed.Single(line => line.StartsWith("refs/tags/treetag\t", StringComparison.Ordinal)).Split('\t')[1];

        Assert.True(refs.Ok, refs.Text);
        Assert.Equal(
            [$"HEAD\t{head[..12]}", .. new[] { $"refs/heads/{branch}\t{head[..12]}", $"refs/heads/older\t{first[..12]}", $"refs/tags/treetag\t{tree}", $"refs/tags/v1\t{first[..12]}" }.Order(StringComparer.Ordinal)],
            listed);

        foreach (var (named, id) in new[] { ("HEAD", head), ($"refs/heads/{branch}", head), ("refs/heads/older", first), ("refs/tags/v1", first) })
        {
            var shown = await Call(runtime, AgentTools.GitHistory, ("op", "show"), ("commit", AtRef(named)));

            Assert.True(shown.Ok, shown.Text);
            Assert.StartsWith($"commit {id}\n", shown.Text, StringComparison.Ordinal);
        }

        Assert.Equal(
            (false, "commit ref 'older' is no ref the repository lists: name one exactly as git_history's refs lists it (refs/heads/main), or HEAD"),
            Said(await Call(runtime, AgentTools.GitHistory, ("op", "show"), ("commit", AtRef("older")))));
        Assert.Equal(
            (false, $"commit ref 'refs/tags/treetag' names {tree}, which is no commit"),
            Said(await Call(runtime, AgentTools.GitHistory, ("op", "show"), ("commit", AtRef("refs/tags/treetag")))));
    }

    /// <summary>
    /// The steps after a commit are walked by the harness itself: ancestor first parents back, a merge's first parent
    /// among them, then the parent-th parent of the commit stepped to - each counted exactly, and a step past the history
    /// the repository holds, or past a commit's parents, said to be.
    /// </summary>
    [Fact]
    public async Task GitHistory_TheStepsAfterACommit_AreWalkedByTheHarness_FirstParentsThenAParent()
    {
        await _harness.InitializeGitRepositoryAsync(_worktree, Token);
        var root = (await _harness.GitClient.ResolveCommitAsync(_worktree, "HEAD", Token))!;
        Write("a.txt", "one\n");
        await _harness.CommitAllAsync(_worktree, "c1", Token);
        var c1 = (await _harness.GitClient.ResolveCommitAsync(_worktree, "HEAD", Token))!;
        await _harness.RunGitAsync(_worktree, ["branch", "side"], Token);
        Write("a.txt", "two\n");
        await _harness.CommitAllAsync(_worktree, "c2", Token);
        var c2 = (await _harness.GitClient.ResolveCommitAsync(_worktree, "HEAD", Token))!;
        await _harness.RunGitAsync(_worktree, ["checkout", "--quiet", "side"], Token);
        Write("b.txt", "side\n");
        await _harness.CommitAllAsync(_worktree, "s1", Token);
        var s1 = (await _harness.GitClient.ResolveCommitAsync(_worktree, "HEAD", Token))!;
        await _harness.RunGitAsync(_worktree, ["checkout", "--quiet", "-"], Token);
        await _harness.RunGitAsync(_worktree, ["merge", "--quiet", "--no-ff", "-m", "merge", "side"], Token);
        var merge = (await _harness.GitClient.ResolveCommitAsync(_worktree, "HEAD", Token))!;
        Write("a.txt", "three\n");
        await _harness.CommitAllAsync(_worktree, "c3", Token);
        var c3 = (await _harness.GitClient.ResolveCommitAsync(_worktree, "HEAD", Token))!;
        var runtime = Open();

        foreach (var (commit, id) in new[]
        {
            (AtRef("HEAD", ancestor: 0), c3),
            (AtRef("HEAD", ancestor: 1), merge),
            (AtRef("HEAD", ancestor: 2), c2),
            (AtRef("HEAD", ancestor: 3), c1),
            (AtRef("HEAD", ancestor: 4), root),
            (AtRef("HEAD", ancestor: 1, parent: 1), c2),
            (AtRef("HEAD", ancestor: 1, parent: 2), s1),
            (AtRef("HEAD", parent: 1), merge),
            (AtId(c3[..12], ancestor: 2), c2),
            (AtRef("refs/heads/side", parent: 1), c1),
        })
        {
            var shown = await Call(runtime, AgentTools.GitHistory, ("op", "show"), ("commit", commit));

            Assert.True(shown.Ok, $"{commit.ToJsonString()}: {shown.Text}");
            Assert.StartsWith($"commit {id}\n", shown.Text, StringComparison.Ordinal);
        }

        Assert.Equal(
            (false, "commit HEAD has no commit 5 first parent(s) back: its history ends 4 first parent(s) back"),
            Said(await Call(runtime, AgentTools.GitHistory, ("op", "show"), ("commit", AtRef("HEAD", ancestor: 5)))));
        Assert.Equal(
            (false, "commit HEAD 1 first parent(s) back has 2 parent(s): parent 3 is past them"),
            Said(await Call(runtime, AgentTools.GitHistory, ("op", "show"), ("commit", AtRef("HEAD", ancestor: 1, parent: 3)))));
        Assert.Equal(
            (false, "commit HEAD 4 first parent(s) back has 0 parent(s): parent 1 is past them"),
            Said(await Call(runtime, AgentTools.GitHistory, ("op", "show"), ("commit", AtRef("HEAD", ancestor: 4, parent: 1)))));
        Assert.Equal(
            (false, "HEAD (3 first parent(s) back, then parent 1) holds nothing at 'b.txt', no file"),
            Said(await Call(runtime, AgentTools.GitHistory, ("op", "file"), ("commit", AtRef("HEAD", ancestor: 3, parent: 1)), ("path", "b.txt"))));
    }

    /// <summary>
    /// The harness walks a commit's steps a question of git's each, reading each commit's own object: walking N first
    /// parents back from HEAD asks git N + 2 questions - HEAD resolved, each step's parents read, the commit stepped to
    /// checked as one the repository holds - however long the history.
    /// </summary>
    [Fact]
    public async Task GitHistory_EachStepAfterACommit_IsOneQuestionOfGits()
    {
        await _harness.InitializeGitRepositoryAsync(_worktree, Token);
        var commits = new List<string> { (await _harness.GitClient.ResolveCommitAsync(_worktree, "HEAD", Token))! };

        for (var at = 1; at <= 6; at++)
        {
            await _harness.CommitAllAsync(_worktree, $"c{at}", Token);
            commits.Add((await _harness.GitClient.ResolveCommitAsync(_worktree, "HEAD", Token))!);
        }

        foreach (var steps in new[] { 0, 1, 3, 6 })
        {
            var asked = 0;
            var git = new InterceptingGitClient(_harness.GitClient) { BeforeEveryCall = () => asked++ };

            var (id, refusal) = await AgentCommit.ResolveAsync(git, _worktree, AtRef("HEAD", ancestor: steps), Token);

            Assert.Equal((commits[^(steps + 1)], (string?)null), (id, refusal));
            Assert.Equal(steps == 0 ? 1 : steps + 2, asked);
        }
    }

    /// <summary>
    /// A step past the commits a shallow clone holds - to the parent its first commit's own object names, which the clone
    /// never fetched - is refused, naming the commit it stepped to; the commits it holds are walked to.
    /// </summary>
    [Fact]
    public async Task GitHistory_AStepPastWhatAShallowCloneHolds_IsRefused_NamingTheCommitItSteppedTo()
    {
        await _harness.InitializeGitRepositoryAsync(_worktree, Token);
        var first = (await _harness.GitClient.ResolveCommitAsync(_worktree, "HEAD", Token))!;
        await _harness.CommitAllAsync(_worktree, "second", Token);
        var shallow = Path.Combine(_extra, "shallow");
        await _harness.RunGitAsync(_extra, ["clone", "--quiet", "--depth=1", new Uri(_worktree).AbsoluteUri, shallow], Token);
        var head = (await _harness.GitClient.ResolveCommitAsync(shallow, "HEAD", Token))!;
        var runtime = Open(working: shallow);

        Assert.StartsWith($"commit {head}\n", (await Call(runtime, AgentTools.GitHistory, ("op", "show"), ("commit", AtRef("HEAD", ancestor: 0)))).Text, StringComparison.Ordinal);
        Assert.Equal(
            (false, $"commit HEAD (1 first parent(s) back) is {first[..12]}, which the repository does not hold: its history stops before it, as a shallow clone's does"),
            Said(await Call(runtime, AgentTools.GitHistory, ("op", "show"), ("commit", AtRef("HEAD", ancestor: 1)))));
        Assert.Equal(
            (false, $"commit HEAD 1 first parent(s) back is {first[..12]}, which the repository does not hold: its history stops before it, as a shallow clone's does"),
            Said(await Call(runtime, AgentTools.GitHistory, ("op", "show"), ("commit", AtRef("HEAD", ancestor: 2)))));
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

        var diff = await Call(runtime, AgentTools.GitHistory, ("op", "diff"), ("from", AtRef("HEAD", ancestor: 1)), ("to", AtRef("HEAD")));
        var worked = await Call(runtime, AgentTools.GitHistory, ("op", "diff"), ("from", AtRef("HEAD")));
        var shown = await Call(runtime, AgentTools.GitHistory, ("op", "show"), ("commit", AtRef("HEAD")));
        var grep = await Call(runtime, AgentTools.GitHistory, ("op", "grep"), ("commit", AtRef("HEAD")), ("pattern", "beta"));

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
            Said(await Call(runtime, AgentTools.GitHistory, ("op", "diff"), ("from", AtRef("HEAD", ancestor: 1)), ("to", AtRef("HEAD")), ("names_only", true))));
        Assert.Equal((true, $" M src/a.cs\n{LeftOut}"), Said(await Call(runtime, AgentTools.GitHistory, ("op", "status"))));

        foreach (var refused in new[]
        {
            await Call(runtime, AgentTools.GitHistory, ("op", "file"), ("commit", AtRef("HEAD")), ("path", "src/secret.cs")),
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
    /// A file whose name no pattern reads - one of white space alone - is left out of every answer git_history gives of the
    /// files it meets - a diff, a commit's change, the changed names, a grep and the status - and counted with why, never as
    /// one the agent may not read.
    /// </summary>
    [Fact]
    public async Task GitHistory_AFileWhoseNameNoPatternReads_IsLeftOutOfEveryAnswer_CountedWithWhy()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows takes the spaces off the end of a name.");

        await _harness.InitializeGitRepositoryAsync(_worktree, Token);
        Write("src/a.cs", "beta one\n");
        File.WriteAllText(Path.Combine(_worktree, "src", "   "), "beta blank one\n");
        await _harness.CommitAllAsync(_worktree, "first", Token);
        Write("src/a.cs", "beta two\n");
        File.WriteAllText(Path.Combine(_worktree, "src", "   "), "beta blank two\n");
        await _harness.CommitAllAsync(_worktree, "second", Token);
        Write("src/a.cs", "beta three\n");
        File.WriteAllText(Path.Combine(_worktree, "src", "   "), "beta blank three\n");
        var runtime = Open();
        const string LeftOut = "[1 file(s) whose names no pattern reads were left out: it holds a name of white space alone]";

        var diff = await Call(runtime, AgentTools.GitHistory, ("op", "diff"), ("from", AtRef("HEAD", ancestor: 1)), ("to", AtRef("HEAD")));
        var worked = await Call(runtime, AgentTools.GitHistory, ("op", "diff"), ("from", AtRef("HEAD")));
        var shown = await Call(runtime, AgentTools.GitHistory, ("op", "show"), ("commit", AtRef("HEAD")));

        foreach (var answer in new[] { diff, worked, shown })
        {
            Assert.True(answer.Ok, answer.Text);
            Assert.DoesNotContain("blank", answer.Text, StringComparison.Ordinal);
            Assert.EndsWith($"\n{LeftOut}", answer.Text, StringComparison.Ordinal);
        }

        Assert.Equal((true, $"src/a.cs:1: beta two\n{LeftOut}"), Said(await Call(runtime, AgentTools.GitHistory, ("op", "grep"), ("commit", AtRef("HEAD")), ("pattern", "beta"))));
        Assert.Equal(
            (true, $"M\tsrc/a.cs\n{LeftOut}"),
            Said(await Call(runtime, AgentTools.GitHistory, ("op", "diff"), ("from", AtRef("HEAD", ancestor: 1)), ("to", AtRef("HEAD")), ("names_only", true))));
        Assert.Equal((true, $" M src/a.cs\n{LeftOut}"), Said(await Call(runtime, AgentTools.GitHistory, ("op", "status"))));
    }

    /// <summary>
    /// A file git names in no UTF-8 is left out of a listing of a work tree, a grep of a commit and the status, counted with
    /// why - never taken by the text its name decodes to, which names another file or none.
    /// </summary>
    [Fact]
    public async Task AFileGitNamesInNoUtf8_IsLeftOutOfAListingAndTheHistory_CountedWithWhy()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "a file named in no UTF-8 is made through Linux's file system alone.");

        await _harness.InitializeGitRepositoryAsync(_worktree, Token);
        Write("src/a.cs", "beta one\n");
        Shell("printf 'beta one\\n' > \"src/$(printf 'caf\\351.cs')\"");
        await _harness.CommitAllAsync(_worktree, "first", Token);
        Write("src/a.cs", "beta two\n");
        Shell("printf 'beta two\\n' > \"src/$(printf 'caf\\351.cs')\"");
        var runtime = Open();
        const string LeftOut = "[1 file(s) whose names no pattern reads were left out: it is not UTF-8]";

        Assert.Equal((true, $"src/a.cs\n{LeftOut}"), Said(await Call(runtime, AgentTools.FindFiles, ("pattern", "*.cs"), ("path", "src"))));
        Assert.Equal((true, $"src/a.cs:1: beta one\n{LeftOut}"), Said(await Call(runtime, AgentTools.GitHistory, ("op", "grep"), ("commit", AtRef("HEAD")), ("pattern", "beta"))));
        Assert.Equal((true, $" M src/a.cs\n{LeftOut}"), Said(await Call(runtime, AgentTools.GitHistory, ("op", "status"))));

        void Shell(string command)
        {
            using var shell = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("sh", ["-c", command]) { WorkingDirectory = _worktree })!;
            shell.WaitForExit();
            Assert.Equal(0, shell.ExitCode);
        }
    }

    /// <summary>
    /// A directory whose every name git lists is in no UTF-8 is listed as git lists it - no file, each such name counted
    /// with why - never as the directory holds it: git named something, so a file its ignore rules leave out, which the
    /// directory holds beside, is never listed in git's place. git is asked as a stand-in, so every system makes the name.
    /// </summary>
    [Fact]
    public async Task ADirectoryGitNamesOnlyInNoUtf8_IsListedAsGitListsIt_NoFileItLeavesOutTakenInstead()
    {
        Write("latin/built.cs", "beta");
        var directory = Path.Combine(_worktree, "latin");
        var git = Substitute.For<IGitClient>();
        git.GetRepositoryRootAsync(directory, Arg.Any<CancellationToken>()).Returns(Task.FromResult<string?>(_worktree));
        git.ListNamesAsync(directory, Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>(), Arg.Any<NestedRepository?>())
            .Returns(Task.FromResult<IReadOnlyList<GitName>>([GitName.FromBytes("café.cs")]));

        var listing = await new AgentFiles(git, _harness.FileSystem).ListAsync(directory, Token);

        Assert.Empty(listing.Files);
        Assert.Equal(["[1 file(s) whose names no pattern reads were left out: it is not UTF-8]"], listing.LeftOut(path => path));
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
        var full = (await Call(runtime, AgentTools.GitHistory, ("op", "log"), ("from", AtRef("HEAD", ancestor: 1)), ("format", "full"))).Text.Split('\n');

        Assert.Equal((head[..12], "Harness Test", "adds a"), (log[0], log[2], log[3]));
        Assert.Equal(["commit " + head, "Author: Harness Test <harness@test.invalid>"], full[..2]);
        Assert.Equal(["    adds a", "", "    with a body"], full[4..7]);
        Assert.Equal((true, "1\tone\n2\ttwo"), Said(await Call(runtime, AgentTools.GitHistory, ("op", "file"), ("commit", AtRef("HEAD")), ("path", "a.txt"))));
        Assert.Equal((true, "2\ttwo"), Said(await Call(runtime, AgentTools.GitHistory, ("op", "file"), ("commit", AtRef("HEAD")), ("path", "a.txt"), ("start_line", 2))));
        Assert.Equal(
            (false, "'a.txt' at HEAD has 2 line(s): start_line 3 is past its end"),
            Said(await Call(runtime, AgentTools.GitHistory, ("op", "file"), ("commit", AtRef("HEAD")), ("path", "a.txt"), ("start_line", 3))));

        var blame = (await Call(runtime, AgentTools.GitHistory, ("op", "blame"), ("path", "a.txt"), ("end_line", 1))).Text.Split('\n');

        Assert.Equal(3, blame.Length);
        Assert.StartsWith($"1\t{head[..12]} ", blame[0], StringComparison.Ordinal);
        Assert.EndsWith(" Harness Test\tone", blame[0], StringComparison.Ordinal);
        Assert.Equal(["", $"{head[..12]}\tadds a"], blame[1..]);

        var backtracking = await Call(runtime, AgentTools.GitHistory, ("op", "grep"), ("commit", AtRef("HEAD")), ("pattern", "(o)\\1"));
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

        Assert.Equal((true, "1\tbeta"), Said(await Call(runtime, AgentTools.GitHistory, ("op", "file"), ("commit", AtRef("HEAD")), ("path", "src/a.cs"))));
        Assert.Equal((true, "src/a.cs:1: beta"), Said(await Call(runtime, AgentTools.GitHistory, ("op", "grep"), ("commit", AtRef("HEAD")), ("pattern", "beta"), ("glob", "src/*"))));
    }

    /// <summary>
    /// A grep of a commit reads its glob as every tool reads one - a choice and a class - and with no hit tells a glob that
    /// takes no file of the commit from files read in which no line matches; a glob that cannot be read is refused.
    /// </summary>
    [Fact]
    public async Task GitHistory_AGrepsGlob_IsReadAsEveryTools_AndOneThatTakesNoFileIsToldApart()
    {
        await _harness.InitializeGitRepositoryAsync(_worktree, Token);
        Write("src/a.c", "beta\n");
        Write("src/a.h", "beta\n");
        Write("src/a.cs", "beta\n");
        await _harness.CommitAllAsync(_worktree, "adds them", Token);
        var runtime = Open();

        async Task<(bool, string)> Grep(string pattern, string glob)
            => Said(await Call(runtime, AgentTools.GitHistory, ("op", "grep"), ("commit", AtRef("HEAD")), ("pattern", pattern), ("glob", glob)));

        Assert.Equal((true, "src/a.c:1: beta\nsrc/a.h:1: beta"), await Grep("beta", "*.{c,h}"));
        Assert.Equal((true, "src/a.c:1: beta\nsrc/a.h:1: beta"), await Grep("beta", "src/*.[ch]"));
        Assert.Equal((true, "src/a.cs:1: beta"), await Grep("beta", "!*.{c,h}"));
        Assert.Equal((true, "no line matches, in 2 file(s) read"), await Grep("zeta", "*.{c,h}"));
        Assert.Equal((true, "no file's path at HEAD matches the glob '*.{ts,tsx}'"), await Grep("beta", "*.{ts,tsx}"));
        Assert.Equal((false, "glob '*.{c,h' holds a '{' no '}' closes: write a choice '{a,b}', or '?' where the character is part of a name"), await Grep("beta", "*.{c,h"));
    }

    /// <summary>A working directory in no git work tree has no history to read, and is said to be one.</summary>
    [Fact]
    public async Task GitHistory_OutsideAWorkTree_SaysThereIsNone()
    {
        var runtime = Open();

        Assert.Equal((false, "your working directory '.' is in no git work tree"), Said(await Call(runtime, AgentTools.GitHistory, ("op", "status"))));
    }

    /// <summary>
    /// The parts of a bare repository an agent's file tools may write in its working directory - a HEAD, objects and refs,
    /// no <c>.git</c> - make no repository git_history enters: every git of the tool's takes a bare one only where its
    /// command names it (<see cref="GitOwnSettings.NoBareDiscovery"/>), so none reads what such a repository's
    /// configuration says. A git given no setting takes the directory for one, which the scene proves. Red where the tool's
    /// gits find a bare repository by looking: git then says the directory has no work tree.
    /// </summary>
    [Fact]
    public async Task GitHistory_ABareRepositoryAnAgentsFilesMake_IsNeverEntered()
    {
        Write("HEAD", "ref: refs/heads/x\n");
        Directory.CreateDirectory(Path.Combine(_worktree, "objects"));
        Directory.CreateDirectory(Path.Combine(_worktree, "refs"));
        var runtime = Open();
        var found = await _harness.ProcessRunner.RunAsync(
            new ProcessRequest { FileName = "git", Arguments = ["rev-parse", "--is-bare-repository"], WorkingDirectory = _worktree },
            Token);

        Assert.Equal((0, "true"), (found.ExitCode, found.StandardOutput.TrimEnd()));

        var refused = await _harness.GitClient.RunAsync(_worktree, ["rev-parse", "--show-toplevel"], cancellationToken: Token);

        Assert.StartsWith("fatal: cannot use bare repository '", refused.StandardError, StringComparison.Ordinal);
        Assert.Equal(
            (false, $"git_history failed: git could not inspect '{_worktree}': {refused.FailureSentence.TrimEnd('.')}"),
            Said(await Call(runtime, AgentTools.GitHistory, ("op", "status"))));
    }

    private static (bool Ok, string Text) Said(AgentToolCallResult result) => (result.Ok, result.Text);

    /// <summary>A commit named by a ref's full name, or HEAD, with the steps after it where given.</summary>
    private static JsonObject AtRef(string name, long? ancestor = null, long? parent = null) => Commit(AgentCommit.Ref, name, ancestor, parent);

    /// <summary>A commit named by its id or the start of it, with the steps after it where given.</summary>
    private static JsonObject AtId(string id, long? ancestor = null, long? parent = null) => Commit(AgentCommit.Id, id, ancestor, parent);

    private static JsonObject Commit(string member, string value, long? ancestor, long? parent)
    {
        var commit = new JsonObject { [member] = value };

        if (ancestor is { } back)
        {
            commit[AgentCommit.Ancestor] = back;
        }

        if (parent is { } which)
        {
            commit[AgentCommit.Parent] = which;
        }

        return commit;
    }
}
