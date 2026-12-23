using System.Text.Json.Nodes;
using DssHarness.Core.Agents.Policy;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Output;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;

namespace DssHarness.Core.Agents.Runtime;

/// <summary>
/// The tool that reads history: <c>git_history</c>, the history of the git repository the agent's working directory is
/// in, read through this harness's own git (<see cref="IGitClient"/>) - its settings, its pins and its mirror - never a
/// shell's.
/// </summary>
public sealed partial class AgentToolRuntime
{
    /// <summary>
    /// <c>git_history</c>: one operation of its schema, each taking its own members alone (<see cref="GitHistoryTool.Problem"/>),
    /// run in the repository the working directory is in. Every value git is handed is a commit's id a commit of the call's
    /// resolved to (<see cref="AgentCommit"/>) - no word of git's revision grammar from the call - or a path from the
    /// repository's root decided as a read; every file an answer would show is decided as a read on its own - a path named among them, a file a diff,
    /// a status or a grep meets - and one the agent may not read is left out and counted, never shown, as is one whose name
    /// is no UTF-8 or no pattern reads, counted by why (<see cref="AgentNamesLeftOut"/>). Every answer is written a line at a time into the call's answer: a page of it given, every
    /// page by <c>read_result</c>.
    /// </summary>
    /// <param name="callId">The call's id, which the answer is kept and paged by.</param>
    /// <param name="input">The call's input, held to the schema.</param>
    /// <param name="cancellationToken">Stops git and the reading.</param>
    private async Task<Answer> GitHistoryAsync(string callId, JsonObject input, CancellationToken cancellationToken)
    {
        var op = Text(input, "op")!;

        if (GitHistoryTool.Problem(op, input) is { } problem)
        {
            return Answer.NotRun(problem);
        }

        if (await HistoryRootAsync(cancellationToken).ConfigureAwait(false) is not { } root)
        {
            return Answer.NotRun($"your working directory '{Said(_run.Ground!.WorkingDirectory)}' is in no git work tree");
        }

        return op switch
        {
            "log" => await HistoryLogAsync(callId, root, input, cancellationToken).ConfigureAwait(false),
            "diff" => await HistoryDiffAsync(callId, root, input, cancellationToken).ConfigureAwait(false),
            "show" => await HistoryShowAsync(callId, root, input, cancellationToken).ConfigureAwait(false),
            "file" => await HistoryFileAsync(callId, root, input, cancellationToken).ConfigureAwait(false),
            "grep" => await HistoryGrepAsync(callId, root, input, cancellationToken).ConfigureAwait(false),
            "blame" => await HistoryBlameAsync(callId, root, input, cancellationToken).ConfigureAwait(false),
            "status" => await HistoryStatusAsync(callId, root, cancellationToken).ConfigureAwait(false),
            "refs" => await HistoryRefsAsync(callId, root, cancellationToken).ConfigureAwait(false),
            _ => throw new InvalidOperationException($"git_history's schema holds '{op}', which it runs no operation for"),
        };
    }

    /// <summary>
    /// <c>log</c>: the commits of <c>from..to</c> - <c>to</c> HEAD where it is left out, its whole history where
    /// <c>from</c> is - of those that change <c>paths</c> where they are given, newest first: each a line of its id, date,
    /// author and subject, or with <c>format: full</c> its whole message.
    /// </summary>
    private async Task<Answer> HistoryLogAsync(string callId, string root, JsonObject input, CancellationToken cancellationToken)
    {
        var (paths, refusedPaths, refusal) = HistoryPaths(root, input);
        string? from = null;

        if (refusal is null && input.ContainsKey("from"))
        {
            (from, refusal) = await CommitOfAsync(root, input, "from", cancellationToken).ConfigureAwait(false);
        }

        if (refusal is not null)
        {
            return refusal;
        }

        (var to, refusal) = await CommitOfAsync(root, input, "to", cancellationToken).ConfigureAwait(false);

        if (refusal is not null)
        {
            return refusal;
        }

        var full = Text(input, "format") == "full";
        await using var lines = _records.Lines(callId);

        await _host.Git.LogAsync(
            root,
            from,
            to!,
            paths,
            async (commit, token) =>
            {
                if (full)
                {
                    await CommitLinesAsync(lines, commit, token).ConfigureAwait(false);
                    await lines.LineAsync(string.Empty, token).ConfigureAwait(false);
                }
                else
                {
                    await lines.LineAsync($"{AgentCommit.Short(commit.Hash)}\t{commit.Date}\t{commit.Author}\t{commit.Subject}", token).ConfigureAwait(false);
                }
            },
            cancellationToken).ConfigureAwait(false);

        if (lines.Count == 0)
        {
            await lines.LineAsync("no commit", cancellationToken).ConfigureAwait(false);
        }

        return await HistoryEndedAsync(callId, lines, refusedPaths, null, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// <c>diff</c>: the unified diff from the commit <c>from</c> - HEAD where neither end is given - to the commit <c>to</c>, or to the tree's tracked files as
    /// they stand; or with <c>names_only</c> each changed path and how. Each file decided as a read, one the agent may not
    /// read left out and counted.
    /// </summary>
    private async Task<Answer> HistoryDiffAsync(string callId, string root, JsonObject input, CancellationToken cancellationToken)
    {
        var (paths, refusedPaths, refusal) = HistoryPaths(root, input);

        if (refusal is not null)
        {
            return refusal;
        }

        (var from, refusal) = await CommitOfAsync(root, input, "from", cancellationToken).ConfigureAwait(false);
        string? to = null;

        if (refusal is null && input.ContainsKey("to"))
        {
            (to, refusal) = await CommitOfAsync(root, input, "to", cancellationToken).ConfigureAwait(false);
        }

        if (refusal is not null)
        {
            return refusal;
        }

        await using var lines = _records.Lines(callId);
        var left = new HistoryLeftOut();

        if (Flag(input, "names_only"))
        {
            foreach (var change in await _host.Git.ListChangesAsync(root, from!, to, paths, cancellationToken).ConfigureAwait(false))
            {
                if (!MayReadIn(root, change.Path, left))
                {
                    continue;
                }

                await lines.LineAsync($"{change.Kind}\t{change.Path.Text}", cancellationToken).ConfigureAwait(false);
            }
        }
        else
        {
            await HistoryDiffLinesAsync(lines, root, from!, to, paths, left, cancellationToken).ConfigureAwait(false);
        }

        if (lines.Count == 0 && !left.Any)
        {
            await lines.LineAsync("no change", cancellationToken).ConfigureAwait(false);
        }

        return await HistoryEndedAsync(callId, lines, refusedPaths, left, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// <c>show</c>: a commit's message, then its change against its first parent - against the empty tree for a commit with
    /// none - of <c>paths</c> where they are given, each file decided as a read.
    /// </summary>
    private async Task<Answer> HistoryShowAsync(string callId, string root, JsonObject input, CancellationToken cancellationToken)
    {
        var (paths, refusedPaths, refusal) = HistoryPaths(root, input);

        if (refusal is not null)
        {
            return refusal;
        }

        (var id, refusal) = await CommitOfAsync(root, input, "commit", cancellationToken).ConfigureAwait(false);

        if (refusal is not null)
        {
            return refusal;
        }

        var commit = await _host.Git.ReadCommitAsync(root, id!, cancellationToken).ConfigureAwait(false);
        var parent = commit.Parents.Count > 0 ? commit.Parents[0] : await _host.Git.EmptyTreeAsync(root, cancellationToken).ConfigureAwait(false);
        await using var lines = _records.Lines(callId);

        await CommitLinesAsync(lines, commit, cancellationToken).ConfigureAwait(false);
        await lines.LineAsync(string.Empty, cancellationToken).ConfigureAwait(false);

        var left = new HistoryLeftOut();
        await HistoryDiffLinesAsync(lines, root, parent, commit.Hash, paths, left, cancellationToken).ConfigureAwait(false);

        return await HistoryEndedAsync(callId, lines, refusedPaths, left, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// <c>file</c>: a file as a commit holds it, each line numbered as <c>view_file</c> numbers it, from <c>start_line</c>
    /// to <c>end_line</c> where they are given; the file decided as a read.
    /// </summary>
    private async Task<Answer> HistoryFileAsync(string callId, string root, JsonObject input, CancellationToken cancellationToken)
    {
        var start = Number(input, "start_line");
        var end = Number(input, "end_line");

        if (RangeProblem(start, end) is { } wrong)
        {
            return wrong;
        }

        var (relative, refusal) = HistoryFile(root, Text(input, "path")!);

        if (refusal is not null)
        {
            return refusal;
        }

        (var id, refusal) = await CommitOfAsync(root, input, "commit", cancellationToken).ConfigureAwait(false);

        if (refusal is not null)
        {
            return refusal;
        }

        var named = CommitSaid(input, "commit");
        var held = (await _host.Git.HeldAtAsync(root, id!, [relative!], cancellationToken).ConfigureAwait(false))[relative!];

        if (held.Blob is null)
        {
            var what = held.IsDirectory ? "a directory" : held.Commit is not null ? "a submodule's entry" : "nothing";
            return Answer.NotRun($"{named} holds {what} at '{relative}', no file");
        }

        var first = start ?? 1;
        long number = 0;
        await using var lines = _records.Lines(callId);

        await _host.Git.ReadBlobsAtCommitAsync(
            root,
            id!,
            [relative!],
            async (_, stream, token) =>
            {
                using var text = await StreamedText.OpenAsync(stream, $"{relative} at {named}", null, token).ConfigureAwait(false);

                await foreach (var line in text.LinesAsync(token).ConfigureAwait(false))
                {
                    number++;

                    if (end is { } last && number > last)
                    {
                        break;
                    }

                    if (number >= first)
                    {
                        await lines.LineAsync($"{Count(number)}\t{line}", token).ConfigureAwait(false);
                    }
                }
            },
            cancellationToken).ConfigureAwait(false);

        if (lines.Count == 0)
        {
            return Answer.Failed(number == 0
                ? $"'{relative}' at {named} is empty"
                : $"'{relative}' at {named} has {ReportText.Counted(number, "line")}: start_line {Count(first)} is past its end");
        }

        return await EndedAsync(callId, lines, ok: true, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// <c>grep</c>: every line of a commit's files a pattern matches, as <c>search_files</c> gives them - each hit's file by
    /// its path from the repository's root - or of the file or the directory <c>path</c> names alone, the files <c>glob</c>
    /// takes where it is given, the harness's own below what is searched left out and said as a search of the tree says them
    /// (<see cref="HarnessOwnFiles"/>), each other decided as a read, one the agent may not read left out and counted; every
    /// file read whatever its size, one at a time, one that is no text passed over and counted.
    /// </summary>
    private async Task<Answer> HistoryGrepAsync(string callId, string root, JsonObject input, CancellationToken cancellationToken)
    {
        var asked = SearchAsked(input);

        if (asked.Refusal is { } wrong)
        {
            return wrong;
        }

        // What is searched: the file or the directory the path names, from the root; null for the whole commit.
        string? below = null;

        if (Text(input, "path") is { } path)
        {
            var place = ReadPlace(path);

            if (place.Denied is { } denied)
            {
                return Answer.Refused(path, denied);
            }

            below = AgentPolicy.Beneath(root, place.Full!, _host.Platform.PathComparison);

            if (below is null && !PathContainment.AreSame(root, place.Full!, _host.Platform.PathComparison))
            {
                return Answer.NotRun($"'{path}' is outside the repository at '{Said(root)}'");
            }
        }

        var (id, refusal) = await CommitOfAsync(root, input, "commit", cancellationToken).ConfigureAwait(false);

        if (refusal is not null)
        {
            return refusal;
        }

        var (pattern, glob, context) = (asked.Pattern!, asked.Glob, asked.Context);
        var named = CommitSaid(input, "commit");

        if (below is not null
            && (await _host.Git.HeldAtAsync(root, id!, [below], cancellationToken).ConfigureAwait(false))[below] is { Blob: null, IsDirectory: false } held)
        {
            return Answer.NotRun($"{named} holds {(held.Commit is not null ? "a submodule's entry" : "nothing")} at '{below}', no file or directory");
        }

        var searched = below is null ? root : InRoot(root, below);
        var own = HarnessOwnFiles.Below(_run.Ground!, searched, _host.Platform.PathComparison);
        var names = (await _host.Git.ListFilesAtCommitAsync(root, id!, cancellationToken).ConfigureAwait(false)).Where(name => Searched(name.Text));
        var unnamed = new AgentNamesLeftOut();
        var listing = AgentListing.Named(names.Where(unnamed.IsUtf8).Select(name => name.Text), unnamed, 0, null);
        var count = new AgentSearchCount();
        var taken = new List<string>();

        bool Searched(string file)
            => below is null || file == below || (file.Length > below.Length && file[below.Length] == '/' && file.StartsWith(below, StringComparison.Ordinal));

        foreach (var file in listing.Files)
        {
            if ((glob is not null && !glob.Matches(file, _host.Platform.PathComparison))
                || own.LeavesOut(below is null || file == below ? file : file[(below.Length + 1)..]))
            {
                continue;
            }

            count.Took();

            if (!MayRead(InRoot(root, file)))
            {
                count.Refused();
                continue;
            }

            taken.Add(file);
        }

        await using var lines = _records.Lines(callId);
        var any = false;

        async ValueTask Found(AgentSearchHit hit, CancellationToken token)
        {
            if (context > 0 && any)
            {
                await lines.LineAsync("--", token).ConfigureAwait(false);
            }

            any = true;

            foreach (var line in hit.Lines(hit.Path))
            {
                await lines.LineAsync(line, token).ConfigureAwait(false);
            }
        }

        await _host.Git.ReadBlobsAtCommitAsync(
            root,
            id!,
            taken,
            (file, stream, token) => count.ReadAsync(stream, $"{file} at {named}", file, pattern.IsMatch, context, Found, token),
            cancellationToken).ConfigureAwait(false);

        var search = count.Search(listing);

        if (search.Found == 0)
        {
            await lines.LineAsync(
                search.Taken == 0 && own.Count > 0 ? HarnessOwnFiles.NoOther : search.NoneMatched(glob, below is null ? $"at {named}" : $"under '{below}' at {named}"),
                cancellationToken).ConfigureAwait(false);
        }

        foreach (var note in search.LeftOut(file => file))
        {
            await lines.LineAsync(note, cancellationToken).ConfigureAwait(false);
        }

        // Said as a call's path takes it, from the agent's working directory.
        if (own.Note(SaidIn(searched)) is { } leftOut)
        {
            await lines.LineAsync(leftOut, cancellationToken).ConfigureAwait(false);
        }

        return await EndedAsync(callId, lines, ok: true, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// <c>blame</c>: each line of a file at a commit - HEAD where it is left out - from <c>start_line</c> to <c>end_line</c>
    /// where they are given, with the commit that last changed it, its date and author; then each of those commits'
    /// subject, once. The file decided as a read.
    /// </summary>
    private async Task<Answer> HistoryBlameAsync(string callId, string root, JsonObject input, CancellationToken cancellationToken)
    {
        var start = Number(input, "start_line");
        var end = Number(input, "end_line");

        if (RangeProblem(start, end) is { } wrong)
        {
            return wrong;
        }

        var (relative, refusal) = HistoryFile(root, Text(input, "path")!);

        if (refusal is not null)
        {
            return refusal;
        }

        (var id, refusal) = await CommitOfAsync(root, input, "commit", cancellationToken).ConfigureAwait(false);

        if (refusal is not null)
        {
            return refusal;
        }

        await using var lines = _records.Lines(callId);
        var commits = new List<(string Commit, string Summary)>();
        var met = new HashSet<string>(StringComparer.Ordinal);

        await _host.Git.BlameAsync(
            root,
            id!,
            relative!,
            start,
            end,
            async (line, token) =>
            {
                await lines.LineAsync($"{Count(line.Line)}\t{AgentCommit.Short(line.Commit)} {line.Date} {line.Author}\t{line.Text}", token).ConfigureAwait(false);

                if (met.Add(line.Commit))
                {
                    commits.Add((line.Commit, line.Summary));
                }
            },
            cancellationToken).ConfigureAwait(false);

        if (commits.Count == 0)
        {
            return Answer.Failed($"'{relative}' at {CommitSaid(input, "commit")} is empty");
        }

        await lines.LineAsync(string.Empty, cancellationToken).ConfigureAwait(false);

        foreach (var commit in commits)
        {
            await lines.LineAsync($"{AgentCommit.Short(commit.Commit)}\t{commit.Summary}", cancellationToken).ConfigureAwait(false);
        }

        return await EndedAsync(callId, lines, ok: true, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// <c>status</c>: the tree's changes as git's status tells them - staged, changed, and each untracked file - a line each,
    /// its two letters and its path, a rename's or a copy's with the path it came from; each path decided as a read.
    /// </summary>
    private async Task<Answer> HistoryStatusAsync(string callId, string root, CancellationToken cancellationToken)
    {
        var entries = await _host.Git.ReadStatusAsync(root, cancellationToken).ConfigureAwait(false);
        await using var lines = _records.Lines(callId);
        var left = new HistoryLeftOut();

        foreach (var entry in entries)
        {
            // Left out once, for the first of its paths that is left out.
            if (!MayReadIn(root, entry.Path, left) || (entry.Source is { } source && !MayReadIn(root, source, left)))
            {
                continue;
            }

            var from = entry.Source is { } came ? $" <- {came.Text}" : string.Empty;
            await lines.LineAsync($"{entry.Index}{entry.WorkTree} {entry.Path.Text}{from}", cancellationToken).ConfigureAwait(false);
        }

        if (entries.Count == 0)
        {
            await lines.LineAsync("no change: the tree is as its index and HEAD hold it", cancellationToken).ConfigureAwait(false);
        }

        return await HistoryEndedAsync(callId, lines, 0, left, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// <c>refs</c>: HEAD, where it names a commit, then every ref of the repository's in git's order, each a line of its full
    /// name - what a call's <c>ref</c> names exactly (<see cref="AgentCommit"/>) - and the short id of what it names.
    /// </summary>
    private async Task<Answer> HistoryRefsAsync(string callId, string root, CancellationToken cancellationToken)
    {
        await using var lines = _records.Lines(callId);

        if (await _host.Git.ResolveCommitAsync(root, AgentCommit.Head, cancellationToken).ConfigureAwait(false) is { } head)
        {
            await lines.LineAsync($"{AgentCommit.Head}\t{AgentCommit.Short(head)}", cancellationToken).ConfigureAwait(false);
        }

        foreach (var listed in await _host.Git.ListRefsAsync(root, cancellationToken).ConfigureAwait(false))
        {
            await lines.LineAsync($"{listed.Name}\t{AgentCommit.Short(listed.Object)}", cancellationToken).ConfigureAwait(false);
        }

        if (lines.Count == 0)
        {
            await lines.LineAsync("no ref: the repository has no commit yet", cancellationToken).ConfigureAwait(false);
        }

        return await EndedAsync(callId, lines, ok: true, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// The lines of the diff from <paramref name="from"/> to <paramref name="to"/> - the work tree where it is null - of
    /// <paramref name="paths"/> written into <paramref name="lines"/>: each file's part where the agent may read the file,
    /// none of any other, each such counted in <paramref name="left"/> (<see cref="MayReadIn"/>).
    /// </summary>
    private async Task HistoryDiffLinesAsync(ResultLines lines, string root, string from, string? to, IReadOnlyList<string> paths, HistoryLeftOut left, CancellationToken cancellationToken)
        => await _host.Git.DiffAsync(root, from, to, paths, name => MayReadIn(root, name, left), lines.LineAsync, cancellationToken).ConfigureAwait(false);

    /// <summary>A commit's header and message, as <c>git log</c> tells one: its id, its parents where it merged, its author, its date, and each line of its message indented.</summary>
    private static async Task CommitLinesAsync(ResultLines lines, GitCommitEntry commit, CancellationToken cancellationToken)
    {
        await lines.LineAsync($"commit {commit.Hash}", cancellationToken).ConfigureAwait(false);

        if (commit.Parents.Count > 1)
        {
            await lines.LineAsync($"Merge: {string.Join(' ', commit.Parents.Select(AgentCommit.Short))}", cancellationToken).ConfigureAwait(false);
        }

        await lines.LineAsync($"Author: {commit.Author} <{commit.Email}>", cancellationToken).ConfigureAwait(false);
        await lines.LineAsync($"Date:   {commit.Date}", cancellationToken).ConfigureAwait(false);
        await lines.LineAsync(string.Empty, cancellationToken).ConfigureAwait(false);

        foreach (var line in commit.Message.Split('\n'))
        {
            var text = line.EndsWith('\r') ? line[..^1] : line;
            await lines.LineAsync(text.Length == 0 ? text : "    " + text, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// The answer a history operation's lines come to (<see cref="EndedAsync(string, ResultLines, bool, CancellationToken, string?)"/>), each note of what it left out last: the
    /// paths the call named that the agent may not read, the files whose changes it may not read, and those whose names no
    /// pattern reads, a note for each cause (<see cref="AgentNamesLeftOut.Notes"/>).
    /// </summary>
    private async Task<Answer> HistoryEndedAsync(string callId, ResultLines lines, int refusedPaths, HistoryLeftOut? left, CancellationToken cancellationToken)
    {
        if (refusedPaths > 0)
        {
            await lines.LineAsync(AgentListing.Refused(refusedPaths, "path"), cancellationToken).ConfigureAwait(false);
        }

        if (left is { Refused: > 0 })
        {
            await lines.LineAsync(AgentListing.Refused(left.Refused), cancellationToken).ConfigureAwait(false);
        }

        foreach (var note in left?.Unnamed.Notes ?? [])
        {
            await lines.LineAsync(note, cancellationToken).ConfigureAwait(false);
        }

        return await EndedAsync(callId, lines, ok: true, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// The root of the git work tree the agent's working directory is in, spelled as the working directory is: that
    /// directory, or the one of those it is in that git names the root, links resolved on both sides - so a path decided
    /// against the working directory is beneath it as spelled. Null where the working directory is in no work tree.
    /// </summary>
    /// <exception cref="HarnessException">git names a root that is none of the directories the working directory is in.</exception>
    private async Task<string?> HistoryRootAsync(CancellationToken cancellationToken)
    {
        var working = Path.TrimEndingDirectorySeparator(Path.GetFullPath(_run.Ground!.WorkingDirectory));

        if (await _host.Git.GetRepositoryRootAsync(working, cancellationToken).ConfigureAwait(false) is not { } root)
        {
            return null;
        }

        // Where the root leads walked once, each directory the working directory is in told against it by the one rule.
        var resolved = PathContainment.PlaceOf(_host.FileSystem, root);

        for (var at = working; at is not null; at = Path.GetDirectoryName(at))
        {
            if (PathContainment.LeadsTo(_host.FileSystem, at, root, resolved, _host.Platform.PathComparison))
            {
                return at;
            }
        }

        throw new HarnessException(HarnessExit.CommandFailed, $"git names '{root}' the root of the work tree '{working}' is in, which is none of the directories it is in");
    }

    /// <summary>
    /// The commit the call's <paramref name="member"/> names - HEAD where it is left out - resolved to its id by the one
    /// owner of an agent's commit (<see cref="AgentCommit.ResolveAsync"/>), its form held before git was asked
    /// (<see cref="GitHistoryTool.Problem"/>); or why it names none of the repository's, said after the member.
    /// </summary>
    private async Task<(string? Id, Answer? Refusal)> CommitOfAsync(string root, JsonObject input, string member, CancellationToken cancellationToken)
    {
        var (id, refusal) = await AgentCommit.ResolveAsync(_host.Git, root, CommitOf(input, member), cancellationToken).ConfigureAwait(false);

        return id is not null ? (id, null) : (null, Answer.NotRun($"{member} {refusal}"));
    }

    /// <summary>The commit the call's <paramref name="member"/> names, HEAD where it is left out.</summary>
    private static JsonObject CommitOf(JsonObject input, string member)
        => input[member] as JsonObject ?? new JsonObject { [AgentCommit.Ref] = AgentCommit.Head };

    /// <summary>How the commit the call's <paramref name="member"/> names is said in an answer (<see cref="AgentCommit.Said"/>).</summary>
    private static string CommitSaid(JsonObject input, string member) => AgentCommit.Said(CommitOf(input, member));

    /// <summary>
    /// The paths the call's <c>paths</c> names, each from the repository's root: decided as a read, one the agent may not
    /// read left out and counted; the root itself the whole repository, so none is named; one outside the repository
    /// refused, as is a call every one of whose paths the agent may not read. None where it names none.
    /// </summary>
    private (IReadOnlyList<string> Paths, int Refused, Answer? Refusal) HistoryPaths(string root, JsonObject input)
    {
        if (input["paths"] is not JsonArray given || given.Count == 0)
        {
            return ([], 0, null);
        }

        var paths = new List<string>();
        var whole = false;
        var refused = 0;
        Answer? firstRefused = null;

        foreach (var node in given)
        {
            var path = node!.GetValue<string>();
            var place = ReadPlace(path);

            if (place.Denied is { } denied)
            {
                refused++;
                firstRefused ??= Answer.Refused(path, denied);
                continue;
            }

            if (PathContainment.AreSame(root, place.Full!, _host.Platform.PathComparison))
            {
                whole = true;
            }
            else if (AgentPolicy.Beneath(root, place.Full!, _host.Platform.PathComparison) is { } relative)
            {
                paths.Add(relative);
            }
            else
            {
                return ([], 0, Answer.NotRun($"'{path}' is outside the repository at '{Said(root)}'"));
            }
        }

        return paths.Count == 0 && !whole ? ([], 0, firstRefused) : (whole ? [] : paths, refused, null);
    }

    /// <summary>The file a call's <c>path</c> names, from the repository's root, decided as a read; or why it is none to read.</summary>
    private (string? Relative, Answer? Refusal) HistoryFile(string root, string path)
    {
        var place = ReadPlace(path);

        if (place.Denied is { } denied)
        {
            return (null, Answer.Refused(path, denied));
        }

        return AgentPolicy.Beneath(root, place.Full!, _host.Platform.PathComparison) is { } relative
            ? (relative, null)
            : (null, Answer.NotRun($"'{path}' is no file in the repository at '{Said(root)}'"));
    }

    /// <summary>
    /// Whether the agent may read the file git names <paramref name="name"/>, from the repository's root: a name in UTF-8
    /// that a pattern reads, as a listing names a file, decided as a read. One that is not names no place a decision is of,
    /// and is counted in <paramref name="left"/> by why (<see cref="AgentNamesLeftOut.Reads(GitName)"/>); one the agent
    /// may not read, as refused.
    /// </summary>
    private bool MayReadIn(string root, GitName name, HistoryLeftOut left)
    {
        if (!left.Unnamed.Reads(name))
        {
            return false;
        }

        if (MayRead(InRoot(root, name.Text)))
        {
            return true;
        }

        left.Refused++;
        return false;
    }

    /// <summary>
    /// What a history answer left out of the files git names in it: those whose names no pattern reads, counted by why,
    /// and those the agent may not read.
    /// </summary>
    private sealed class HistoryLeftOut
    {
        /// <summary>The files left out by their names, by why.</summary>
        public AgentNamesLeftOut Unnamed { get; } = new();

        /// <summary>How many files the agent may not read were left out.</summary>
        public int Refused { get; set; }

        /// <summary>Whether any file was left out.</summary>
        public bool Any => Refused > 0 || Unnamed.Any;
    }

    /// <summary>The place a path from the repository's root names, absolute.</summary>
    private static string InRoot(string root, string path) => Path.Combine(root, path.Replace('/', Path.DirectorySeparatorChar));
}
