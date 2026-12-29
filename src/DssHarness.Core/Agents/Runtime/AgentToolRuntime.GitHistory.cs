using System.Text.Json.Nodes;
using DssHarness.Core.Agents.Policy;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Output;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Worktrees;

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

        if (refusal is not null)
        {
            return refusal;
        }

        var full = Text(input, "format") == "full";
        await using var lines = _records.Lines(callId);
        var left = new HistoryLeftOut();

        // A log of no path is of the tree's own commits, and asks of no submodule.
        var found = paths.Count == 0 ? new HistoryPlaces([new(root, null, paths, new TreeGit(_host.Git, []))], [], [], [], new TreeGit(_host.Git, [])) : await HistoryInAsync(root, paths, cancellationToken).ConfigureAwait(false);

        foreach (var place in found.Places)
        {
            await PlaceLinesAsync(lines, place, left, () => PlaceAsync(place), cancellationToken).ConfigureAwait(false);

            if (refusal is not null)
            {
                return refusal;
            }
        }

        async Task PlaceAsync(HistoryIn place)
        {
            string? from = null;

            if (input.ContainsKey("from"))
            {
                (from, refusal) = await CommitRecordedAsync(place, input, "from", cancellationToken).ConfigureAwait(false);
            }

            string? to = null;

            if (refusal is null)
            {
                (to, refusal) = await CommitRecordedAsync(place, input, "to", cancellationToken).ConfigureAwait(false);
            }

            if (refusal is not null)
            {
                return;
            }

            var taken = new HistoryTaken(this, place, left);

            // A commit that records no such submodule holds nothing of it: none to tell up to it, and all of it since.
            if (to is not null && await HoldsAsync(lines, place, from is null ? [to] : [from, to], left, cancellationToken).ConfigureAwait(false))
            {
                await SubmoduleLineAsync(lines, place, cancellationToken).ConfigureAwait(false);

                await _host.Git.LogAsync(
                    place.Root,
                    from,
                    to,
                    taken.Under,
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
                    cancellationToken,
                    taken.All ? null : taken.Shows,
                    taken.AnyCase).ConfigureAwait(false);
            }
            else if (to is not null)
            {
                return;
            }

            left.Read = true;
            taken.Ended();
        }

        await UnreadLinesAsync(lines, found.UnreadNamed, left, cancellationToken).ConfigureAwait(false);

        if (lines.Count == 0)
        {
            await lines.LineAsync("no commit", cancellationToken).ConfigureAwait(false);
        }

        return await HistoryEndedAsync(callId, lines, refusedPaths, left, cancellationToken).ConfigureAwait(false);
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

        await using var lines = _records.Lines(callId);
        var left = new HistoryLeftOut();

        var found = await HistoryInAsync(root, paths, cancellationToken).ConfigureAwait(false);
        HistoryTaken? tree = null;
        string? treeFrom = null;
        string? treeTo = null;

        foreach (var place in found.Places)
        {
            await PlaceLinesAsync(lines, place, left, () => PlaceAsync(place), cancellationToken).ConfigureAwait(false);

            if (refusal is not null)
            {
                return refusal;
            }

            if (place.Submodule is null)
            {
                await SubmoduleChangesAsync(root, lines, found, treeFrom!, treeTo, tree!, left, ChangeLinesAsync, cancellationToken).ConfigureAwait(false);
            }
        }

        await UnreadLinesAsync(lines, found.UnreadNamed, left, cancellationToken).ConfigureAwait(false);
        tree?.Ended();

        async Task PlaceAsync(HistoryIn place)
        {
            (var from, refusal) = await CommitRecordedAsync(place, input, "from", cancellationToken).ConfigureAwait(false);
            string? to = null;

            if (refusal is null && input.ContainsKey("to"))
            {
                (to, refusal) = await CommitRecordedAsync(place, input, "to", cancellationToken).ConfigureAwait(false);
            }

            if (refusal is not null)
            {
                return;
            }

            var taken = new HistoryTaken(this, place, left, tree);

            if (place.Submodule is null)
            {
                (tree, treeFrom, treeTo) = (taken, from, to);
            }

            // Of a commit that records no such submodule, all of it was added since, or taken out by then.
            var none = from is null || (to is null && input.ContainsKey("to")) ? await _host.Git.EmptyTreeAsync(place.Root, cancellationToken).ConfigureAwait(false) : null;
            await ChangeLinesAsync(new HistoryChange(place, from ?? none!, input.ContainsKey("to") ? to ?? none : null, taken, Asked: true, [.. new[] { from, to }.OfType<string>()])).ConfigureAwait(false);
        }

        Task ChangeLinesAsync(HistoryChange change) => HistoryChangeLinesAsync(lines, change, Flag(input, "names_only"), left, cancellationToken);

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

        var found = await HistoryInAsync(root, paths, cancellationToken).ConfigureAwait(false);
        HistoryTaken? tree = null;

        foreach (var place in found.Places)
        {
            await PlaceLinesAsync(lines, place, left, () => PlaceAsync(place), cancellationToken).ConfigureAwait(false);

            if (place.Submodule is null)
            {
                await SubmoduleChangesAsync(root, lines, found, parent, commit.Hash, tree!, left, ChangeLinesAsync, cancellationToken).ConfigureAwait(false);
            }
        }

        async Task PlaceAsync(HistoryIn place)
        {
            var taken = new HistoryTaken(this, place, left, tree);

            if (place.Submodule is null)
            {
                tree = taken;
                await ChangeLinesAsync(new HistoryChange(place, parent, commit.Hash, taken, Asked: true, [])).ConfigureAwait(false);
            }
            else if (await place.Tree.CommitInAsync(root, commit.Hash, place.Submodule, cancellationToken).ConfigureAwait(false) is { } made)
            {
                // What a submodule's files changed in a commit is told between the commits it records of it, and its parent did.
                var before = commit.Parents.Count > 0 ? await place.Tree.CommitInAsync(root, parent, place.Submodule, cancellationToken).ConfigureAwait(false) : null;
                var was = before ?? await _host.Git.EmptyTreeAsync(place.Root, cancellationToken).ConfigureAwait(false);

                await ChangeLinesAsync(new HistoryChange(place, was, made, taken, Asked: true, before is null ? [made] : [before, made])).ConfigureAwait(false);
            }
            else
            {
                left.Read = true;
                taken.Ended();
            }
        }

        Task ChangeLinesAsync(HistoryChange change) => HistoryChangeLinesAsync(lines, change, named: false, left, cancellationToken);

        await UnreadLinesAsync(lines, found.UnreadNamed, left, cancellationToken).ConfigureAwait(false);
        tree?.Ended();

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

        var found = await HistoryInAsync(root, [relative!], cancellationToken).ConfigureAwait(false);

        if (found.UnreadNamed is [var unread, ..])
        {
            return Answer.Failed(unread.Said);
        }

        var place = found.Places[0];
        (var id, refusal) = await CommitOfAsync(place, input, "commit", cancellationToken).ConfigureAwait(false);

        if (refusal is not null)
        {
            return refusal;
        }

        var named = CommitSaid(input, "commit");
        var file = place.Paths is [var within] ? within : string.Empty;
        var held = file.Length == 0 ? GitHeld.Directory : (await _host.Git.HeldAtAsync(place.Root, id!, [file], cancellationToken).ConfigureAwait(false))[file];

        if (held.Blob is null)
        {
            var what = held.IsDirectory ? "a directory" : held.Commit is not null ? "a submodule's entry" : "nothing";
            return Answer.NotRun($"{named} holds {what} at '{relative}', no file");
        }

        var first = start ?? 1;
        long number = 0;
        await using var lines = _records.Lines(callId);

        await _host.Git.ReadBlobsAtCommitAsync(
            place.Root,
            id!,
            [file],
            async (_, stream, token) =>
            {
                var read = CharsetStream.Opened(stream, $"{relative} at {named}", CharsetOf(InRoot(root, relative!)), out var unread);
                await using var closing = read.ConfigureAwait(false);
                using var text = await StreamedText.OpenAsync(read, $"{relative} at {named}", null, token, unread).ConfigureAwait(false);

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

        // In a submodule, git is asked there, and each path said and matched from the tree's root all the same.
        var found = await HistoryInAsync(root, below is null ? [] : [below], cancellationToken).ConfigureAwait(false);

        if (found.UnreadNamed is [var unread, ..])
        {
            return Answer.Failed(unread.Said);
        }

        var at = found.Places[0];
        var (id, refusal) = await CommitOfAsync(at, input, "commit", cancellationToken).ConfigureAwait(false);

        if (refusal is not null)
        {
            return refusal;
        }

        var (pattern, glob, context) = (asked.Pattern!, asked.Glob, asked.Context);
        var named = CommitSaid(input, "commit");

        if (at.Paths is [var within]
            && (await _host.Git.HeldAtAsync(at.Root, id!, [within], cancellationToken).ConfigureAwait(false))[within] is { Blob: null, IsDirectory: false } held)
        {
            return Answer.NotRun($"{named} holds {(held.Commit is not null ? "a submodule's entry" : "nothing")} at '{below}', no file or directory");
        }

        var searched = below is null ? root : InRoot(root, below);
        var own = HarnessOwnFiles.Below(_run.Ground!, searched, _host.Platform.PathComparison);
        var names = (await _host.Git.ListFilesAtCommitAsync(at.Root, id!, cancellationToken).ConfigureAwait(false)).Select(name => name with { Text = at.Said(name.Text) }).Where(name => Searched(name.Text));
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

        var charsets = CharsetsNow();

        await _host.Git.ReadBlobsAtCommitAsync(
            at.Root,
            id!,
            [.. taken.Select(at.In)],
            (file, stream, token) => count.ReadAsync(stream, $"{at.Said(file)} at {named}", at.Said(file), pattern.IsMatch, context, Found, charsets(InRoot(root, at.Said(file))), token),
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
        // One the commit holds beneath the place searched, whose files its own repository names alone.
        if (at.Submodule is null)
        {
            foreach (var beneath in found.Read.Concat(found.Unread.Select(one => one.Submodule)).Where(one => below is null || one.StartsWith(below + "/", StringComparison.Ordinal)))
            {
                bool holds;

                try
                {
                    holds = await found.Tree.CommitInAsync(root, id!, beneath, cancellationToken).ConfigureAwait(false) is not null;
                }
                catch (HarnessException ex) when (KnownCauses.Answerable(ex))
                {
                    // Whether that commit holds it is not known: it was not searched, either way.
                    holds = true;
                }

                if (holds)
                {
                    await lines.LineAsync($"[not searched: submodule '{ReportText.Printable(beneath)}', a repository of its own: name it in path]", cancellationToken).ConfigureAwait(false);
                }
            }
        }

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

        var found = await HistoryInAsync(root, [relative!], cancellationToken).ConfigureAwait(false);

        if (found.UnreadNamed is [var unread, ..])
        {
            return Answer.Failed(unread.Said);
        }

        var place = found.Places[0];
        (var id, refusal) = await CommitOfAsync(place, input, "commit", cancellationToken).ConfigureAwait(false);

        if (refusal is not null)
        {
            return refusal;
        }

        await using var lines = _records.Lines(callId);
        var commits = new List<(string Commit, string Summary)>();
        var met = new HashSet<string>(StringComparer.Ordinal);

        await _host.Git.BlameAsync(
            place.Root,
            id!,
            place.Paths is [var within] ? within : relative!,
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
            cancellationToken,
            CharsetOf(InRoot(root, relative!))).ConfigureAwait(false);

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

    /// <summary>One repository a history operation reads: the tree's own, or a submodule's of it.</summary>
    /// <param name="Root">Where git is asked.</param>
    /// <param name="Submodule">The submodule, by its path from the tree's root; null for the tree's own.</param>
    /// <param name="Paths">The paths read alone, from that repository's root; none for the whole of it.</param>
    /// <param name="Tree">Says which commit of the submodule a commit of the tree records.</param>
    private sealed record HistoryIn(string Root, string? Submodule, IReadOnlyList<string> Paths, TreeGit Tree)
    {
        /// <summary>A path of the repository's as the tree names it.</summary>
        public string Said(string path) => Submodule is null ? path : $"{Submodule}/{path}";

        /// <summary>A path of the tree's as the repository names it.</summary>
        public string In(string path) => Submodule is null ? path : path[(Submodule.Length + 1)..];
    }

    /// <summary>A submodule a history operation could not read, and why.</summary>
    /// <param name="Submodule">The submodule, by its path from the tree's root.</param>
    /// <param name="Why">Why it could not be read.</param>
    /// <param name="Begun">Whether lines of it were told before it could be read no further.</param>
    private sealed record HistoryUnread(string Submodule, string Why, bool Begun = false)
    {
        /// <summary>What an answer says of it.</summary>
        public string Said => $"submodule '{ReportText.Printable(Submodule)}' was not read{(Begun ? " to its end, so what is told of it here is not whole" : ", so nothing of it is told here")}: {Why}";

        /// <summary>The same, as the answer's top says it.</summary>
        public string Told => $"submodule '{ReportText.Printable(Submodule)}' was not read{(Begun ? " to its end" : string.Empty)} ({Why})";
    }

    /// <summary>Where a history operation reads, and what it cannot.</summary>
    /// <param name="Places">The repositories the call's paths lie in, the tree's own first.</param>
    /// <param name="Read">Every submodule of the tree that can be read.</param>
    /// <param name="Unread">Every one that cannot.</param>
    /// <param name="UnreadNamed">Those of them a path of the call lies in.</param>
    /// <param name="Tree">Says which commit of each a commit of the tree records.</param>
    private sealed record HistoryPlaces(IReadOnlyList<HistoryIn> Places, IReadOnlyList<string> Read, IReadOnlyList<HistoryUnread> Unread, IReadOnlyList<HistoryUnread> UnreadNamed, TreeGit Tree);

    /// <summary>One repository's part of a change that is told.</summary>
    /// <param name="Place">The repository.</param>
    /// <param name="From">The commit, or the tree, it is told from.</param>
    /// <param name="To">The commit it is told to; null for the files as they stand.</param>
    /// <param name="Taken">Which files are shown.</param>
    /// <param name="Asked">Whether a path of the call lies there; else it is told for the tree's own change, and only where a line of it is shown.</param>
    /// <param name="Commits">The commits it is between, which a submodule's repository may lack.</param>
    private sealed record HistoryChange(HistoryIn Place, string From, string? To, HistoryTaken Taken, bool Asked, IReadOnlyList<string> Commits);

    /// <summary>
    /// The repositories <paramref name="paths"/> lie in, the tree's own first: a path that names a submodule of the tree the agent works in, or what is in one, is read there,
    /// where alone its history is. One with no path is the tree's own whole. A submodule that cannot be read is told with why, and no path in it is ever
    /// asked of the tree's own repository, which knows nothing of it.
    /// </summary>
    private async Task<HistoryPlaces> HistoryInAsync(string root, IReadOnlyList<string> paths, CancellationToken cancellationToken)
    {
        var submodules = new AgentSubmodules(_host.Git, _host.FileSystem);
        var recorded = submodules.MayRecordAny(root) && await _host.Git.ResolveCommitAsync(root, AgentCommit.Head, cancellationToken).ConfigureAwait(false) is { } head
            ? await submodules.RecordedAsync(root, head, cancellationToken, listsUnread: true).ConfigureAwait(false)
            : [];
        var unread = recorded
            .Select(one => (one.Path, Why: one.Missing ?? (_host.FileSystem.StandsAtNameOrUnlooked(InRoot(root, $"{one.Path}/{GitFile.Name}")) ? null : "it is not checked out in your tree")))
            .Where(one => one.Why is not null)
            .Select(one => new HistoryUnread(one.Path, one.Why!))
            .ToList();
        var unreadBy = unread.ToDictionary(one => one.Submodule, StringComparer.Ordinal);
        var tree = new TreeGit(_host.Git, [.. recorded.Select(one => one.Path)]);
        IReadOnlyList<string> read = [.. recorded.Select(one => one.Path).Where(path => !unreadBy.ContainsKey(path))];

        if (paths.Count == 0)
        {
            return new([new(root, null, paths, tree)], read, unread, [], tree);
        }

        var places = new List<HistoryIn>();
        var named = new List<HistoryUnread>();
        var own = new List<string>();

        // A path that names a submodule itself is asked of as one in it.
        foreach (var group in paths.GroupBy(path => tree.RepositoryOf(path + "/.")).OrderBy(group => group.Key, StringComparer.Ordinal))
        {
            if (group.Key is not { } submodule)
            {
                own.AddRange(group);
            }
            else if (unreadBy.TryGetValue(submodule, out var one))
            {
                // The tree's own repository tells of its entry alone.
                named.Add(one);
                own.AddRange(group.Where(path => path == submodule));
            }
            else
            {
                places.Add(new HistoryIn(InRoot(root, submodule), submodule, group.Contains(submodule) ? [] : [.. group.Select(path => path[(submodule.Length + 1)..])], tree));
            }
        }

        if (own.Count > 0)
        {
            places.Insert(0, new HistoryIn(root, null, own, tree));
        }

        return new(places, read, unread, named, tree);
    }

    /// <summary>
    /// What a change of the tree's own from <paramref name="from"/> to <paramref name="to"/> - its files as they stand where it is null - changed in the submodules
    /// its paths may take a file of and no path of the call lies in: the tree's repository tells of each only that its commit moved. One that moved and cannot be read is said
    /// in <paramref name="lines"/>.
    /// </summary>
    private async Task SubmoduleChangesAsync(string root, ResultLines lines, HistoryPlaces found, string from, string? to, HistoryTaken taken, HistoryLeftOut left, Func<HistoryChange, Task> tell, CancellationToken cancellationToken)
    {
        var named = found.Places.Select(place => place.Submodule).Concat(found.UnreadNamed.Select(one => one.Submodule)).ToHashSet(StringComparer.Ordinal);
        var unread = found.Unread.ToDictionary(one => one.Submodule, StringComparer.Ordinal);

        foreach (var submodule in found.Tree.Mended.Where(one => !named.Contains(one) && taken.MayTakeIn(one)))
        {
            var place = new HistoryIn(InRoot(root, submodule), submodule, [], found.Tree);
            await PlaceLinesAsync(lines, place, left, () => PlaceAsync(place), cancellationToken).ConfigureAwait(false);
        }

        async Task PlaceAsync(HistoryIn place)
        {
            var was = await found.Tree.CommitInAsync(root, from, place.Submodule, cancellationToken).ConfigureAwait(false);
            var now = await found.Tree.CommitInAsync(root, to ?? AgentCommit.Head, place.Submodule, cancellationToken).ConfigureAwait(false);
            var one = unread.GetValueOrDefault(place.Submodule!);

            // One taken out is told by its entry; one whose commit stands changed only in files that stand otherwise, which a diff to a commit tells nothing of.
            if (now is null || (was == now && (to is not null || one is not null)))
            {
                return;
            }

            if (one is not null)
            {
                await UnreadLinesAsync(lines, [one], left, cancellationToken).ConfigureAwait(false);
                return;
            }

            await tell(new HistoryChange(
                place,
                was ?? await _host.Git.EmptyTreeAsync(place.Root, cancellationToken).ConfigureAwait(false),
                to is null ? null : now,
                new HistoryTaken(this, place, left, taken, asked: false),
                Asked: false,
                [.. new[] { was, to is null ? null : now }.OfType<string>()])).ConfigureAwait(false);
        }
    }

    /// <summary>Says which submodule the lines after it are of, for they name each file from its own root; none for the tree's own repository.</summary>
    private static async Task SubmoduleLineAsync(ResultLines lines, HistoryIn place, CancellationToken cancellationToken)
    {
        if (place.Submodule is { } submodule)
        {
            await lines.LineAsync($"in submodule '{submodule}', a repository of its own, each path from its root:", cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// The commit the call's <paramref name="member"/> names in the repository of <paramref name="place"/>: in a submodule, the one that commit of the tree records there, or one
    /// of its own, which its log gives. One that records no such submodule is refused.
    /// </summary>
    private async Task<(string? Id, Answer? Refusal)> CommitOfAsync(HistoryIn place, JsonObject input, string member, CancellationToken cancellationToken)
    {
        var recorded = await CommitRecordedAsync(place, input, member, cancellationToken).ConfigureAwait(false);

        return recorded is (null, null)
            ? (null, Answer.NotRun($"{member} {CommitSaid(input, member)} records no submodule '{place.Submodule}'"))
            : recorded;
    }

    /// <summary>As <see cref="CommitOfAsync(HistoryIn, JsonObject, string, CancellationToken)"/> tells it, neither a commit nor a refusal where the commit named records no such submodule.</summary>
    private async Task<(string? Id, Answer? Refusal)> CommitRecordedAsync(HistoryIn place, JsonObject input, string member, CancellationToken cancellationToken)
    {
        if (place.Submodule is not { } submodule)
        {
            return await CommitOfAsync(place.Root, input, member, cancellationToken).ConfigureAwait(false);
        }

        // Its place is as many directories above it as its path has names.
        var root = submodule.Split('/').Aggregate(place.Root, (at, _) => Path.GetDirectoryName(at)!);
        var (id, refusal) = await CommitOfAsync(root, input, member, cancellationToken).ConfigureAwait(false);

        if (id is null)
        {
            var own = await CommitOfAsync(place.Root, input, member, cancellationToken).ConfigureAwait(false);
            return own.Id is null ? (null, refusal) : own;
        }

        return (await place.Tree.CommitInAsync(root, id, submodule, cancellationToken).ConfigureAwait(false), null);
    }

    /// <summary>
    /// The lines of the diff of <paramref name="change"/>, or where <paramref name="named"/> each changed path and how, written into <paramref name="lines"/>: the part of
    /// each file an answer of it shows (<see cref="HistoryTaken"/>), none of any other; a submodule's diff after the line that names it.
    /// </summary>
    private async Task HistoryChangeLinesAsync(ResultLines lines, HistoryChange change, bool named, HistoryLeftOut left, CancellationToken cancellationToken)
    {
        var (place, taken) = (change.Place, change.Taken);

        if (!await HoldsAsync(lines, place, change.Commits, left, cancellationToken).ConfigureAwait(false))
        {
            return;
        }

        var headed = named || place.Submodule is null;

        if (change.Asked && !headed)
        {
            headed = true;
            await SubmoduleLineAsync(lines, place, cancellationToken).ConfigureAwait(false);
        }

        await (named ? NamesAsync(LineAsync) : DiffAsync(LineAsync)).ConfigureAwait(false);
        left.Read = true;

        // The tree's own paths may still take a file of a submodule told after it.
        if (change.Asked && place.Submodule is not null)
        {
            taken.Ended();
        }

        async ValueTask LineAsync(string line, CancellationToken token)
        {
            if (!headed)
            {
                headed = true;
                await SubmoduleLineAsync(lines, place, token).ConfigureAwait(false);
            }

            await lines.LineAsync(line, token).ConfigureAwait(false);
        }

        Task DiffAsync(Func<string, CancellationToken, ValueTask> line)
        {
            var charsets = CharsetsNow();

            return _host.Git.DiffAsync(place.Root, change.From, change.To, taken.Under, taken.Shows, line, cancellationToken, path => charsets(InRoot(place.Root, path)), taken.AnyCase);
        }

        async Task NamesAsync(Func<string, CancellationToken, ValueTask> line)
        {
            foreach (var file in await _host.Git.ListChangesAsync(place.Root, change.From, change.To, taken.Under, cancellationToken, taken.AnyCase).ConfigureAwait(false))
            {
                if (taken.Shows(file.Path))
                {
                    await line($"{file.Kind}\t{place.Said(file.Path.Text)}", cancellationToken).ConfigureAwait(false);
                }
            }
        }
    }

    /// <summary>
    /// One repository's part of an answer, which <paramref name="tell"/> writes: a submodule's that cannot be read is said in its place with why, and takes nothing else of the
    /// answer with it. The tree's own that cannot be read fails the call.
    /// </summary>
    private static async Task PlaceLinesAsync(ResultLines lines, HistoryIn place, HistoryLeftOut left, Func<Task> tell, CancellationToken cancellationToken)
    {
        var before = lines.Count;

        try
        {
            await tell().ConfigureAwait(false);
        }
        catch (HarnessException ex) when (place.Submodule is not null && KnownCauses.Answerable(ex))
        {
            await UnreadLinesAsync(lines, [new(place.Submodule!, ex.Message.TrimEnd('.'), Begun: lines.Count > before)], left, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Whether the repository of <paramref name="place"/> holds each of <paramref name="commits"/>, said in its place where a submodule's lacks one: its history cut short there, or the
    /// commit taken back. The tree's own is not asked, for the commits named were read there.
    /// </summary>
    private async Task<bool> HoldsAsync(ResultLines lines, HistoryIn place, IReadOnlyList<string> commits, HistoryLeftOut left, CancellationToken cancellationToken)
    {
        if (place.Submodule is not { } submodule)
        {
            return true;
        }

        var held = await _host.Git.ResolveCommitsAsync(place.Root, commits, cancellationToken).ConfigureAwait(false);

        if (commits.Where((_, at) => held[at] is null).FirstOrDefault() is not { } lacking)
        {
            return true;
        }

        await UnreadLinesAsync(lines, [new(submodule, $"its repository holds no commit {AgentCommit.Short(lacking)}, which is recorded of it: its history is cut short, as a shallow fetch leaves it, or that commit was taken back")], left, cancellationToken).ConfigureAwait(false);

        return false;
    }

    /// <summary>Says each of <paramref name="unread"/> in its place in the answer, and keeps it for the answer's top.</summary>
    private static async Task UnreadLinesAsync(ResultLines lines, IReadOnlyList<HistoryUnread> unread, HistoryLeftOut left, CancellationToken cancellationToken)
    {
        foreach (var one in unread)
        {
            left.Unread.Add(one);
            await lines.LineAsync($"[{one.Said}]", cancellationToken).ConfigureAwait(false);
        }
    }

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
    /// paths the call named that the agent may not read, the files whose changes it may not read, each path that took no changed file, and those whose names no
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

        // Each path named that took nothing: an empty answer is then never read as a change that is not there.
        foreach (var (said, why) in left?.Unmet ?? [])
        {
            await lines.LineAsync($"[no changed file matches '{ReportText.Printable(said)}'{(why is null ? string.Empty : $": {why}")}]", cancellationToken).ConfigureAwait(false);
        }

        foreach (var note in left?.Unnamed.Notes ?? [])
        {
            await lines.LineAsync(note, cancellationToken).ConfigureAwait(false);
        }

        if (left is not { Unread.Count: > 0 })
        {
            return await EndedAsync(callId, lines, ok: true, cancellationToken).ConfigureAwait(false);
        }

        // Named first, so that an answer that lacks a part is never taken for one that has no change; and no answer at all where nothing else was asked.
        return await EndedAsync(callId, lines, ok: left.Read, cancellationToken, $"not whole - {string.Join("; ", left.Unread.Select(one => one.Told))}").ConfigureAwait(false);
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

        throw GitFailure.Of($"git names '{root}' the root of the work tree '{working}' is in, which is none of the directories it is in");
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
    /// refused, as is a call every one of whose paths the agent may not read, and one that spells neither a path nor a pattern. A pattern is decided here by
    /// the directory it begins with, for it names no place of its own, and each file it takes on its own. None where it names none.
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
            var pattern = PatternIn(root, path);
            var place = ReadPlace(pattern is null ? path : InRoot(root, GlobPattern.Begins(pattern)));

            if (place.Denied is { } denied)
            {
                refused++;
                firstRefused ??= Answer.Refused(path, denied);
                continue;
            }

            if (pattern is null && PathContainment.AreSame(root, place.Full!, _host.Platform.PathComparison))
            {
                whole = true;
            }
            else if ((pattern ?? AgentPolicy.Beneath(root, place.Full!, _host.Platform.PathComparison)) is { } relative)
            {
                if (GlobPattern.IsPattern(relative) && GlobPattern.ProblemOfFiles(relative) is { } problem)
                {
                    return ([], 0, Answer.NotRun($"'{path}' {problem}"));
                }

                paths.Add(relative);
            }
            else
            {
                return ([], 0, Answer.NotRun($"'{path}' is outside the repository at '{Said(root)}'"));
            }
        }

        return paths.Count == 0 && !whole ? ([], 0, firstRefused) : (whole ? [] : [.. paths.Distinct(StringComparer.Ordinal)], refused, null);
    }

    /// <summary>
    /// The pattern <paramref name="path"/> is (<see cref="GlobPattern.IsGlob"/>), from the repository's root with forward separators, either separator taken
    /// in it as in every pattern; null where it is a path, or leads out of the repository.
    /// </summary>
    private string? PatternIn(string root, string path)
    {
        if (!GlobPattern.IsGlob(path) || path.Contains('\0', StringComparison.Ordinal))
        {
            return null;
        }

        var written = PathPatterns.Slashed(path).Replace('/', Path.DirectorySeparatorChar);
        var relative = AgentPolicy.Beneath(root, Path.GetFullPath(written, _run.Ground!.WorkingDirectory), _host.Platform.PathComparison);

        // Asked again of what lies in the repository: a character of the directories above it makes no pattern.
        // One that ends in a separator takes what lies beneath a directory alone, and says so still.
        return relative is null || !GlobPattern.IsGlob(relative) ? null
            : written.EndsWith(Path.DirectorySeparatorChar) ? relative.TrimEnd('/') + "/"
            : relative;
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

        /// <summary>Each submodule the answer would tell of and could not read.</summary>
        public List<HistoryUnread> Unread { get; } = [];

        /// <summary>Whether anything asked for was read: the tree's own repository, or a submodule.</summary>
        public bool Read { get; set; }

        /// <summary>Each path named that took no file, as it is said, with why where that can be told.</summary>
        public List<(string Said, string? Why)> Unmet { get; } = [];
    }

    /// <summary>
    /// Which files an answer of <paramref name="place"/> shows: those the call's paths there take, each read as every list of a tree's paths is
    /// (<see cref="TreePaths"/>), and of them those the agent may read. git is asked of what the paths begin with, each a path and never a pattern, and each file it
    /// names is matched here, once however often it is named.
    /// </summary>
    /// <param name="runtime">Decides each file as a read.</param>
    /// <param name="place">The repository, and the paths of it.</param>
    /// <param name="left">Where what is left out is told.</param>
    /// <param name="tree">What the call's paths of the tree's own repository take, which may be files of this submodule too; null where there is none.</param>
    /// <param name="asked">Whether a path of the call lies in the repository.</param>
    private sealed class HistoryTaken(AgentToolRuntime runtime, HistoryIn place, HistoryLeftOut left, HistoryTaken? tree = null, bool asked = true)
    {
        private readonly Dictionary<GitName, bool> _shown = [];

        /// <summary>The call's paths; null where it named none, and a submodule named whole one that takes all of it.</summary>
        private readonly TreePaths? _paths = !asked || place is { Submodule: null, Paths.Count: 0 } ? null
            : new([.. place.Paths.Count == 0 ? [(place.Submodule!, string.Empty)] : place.Paths.Select(path => (place.Said(path), path))], runtime._host.Platform.PathComparison);

        /// <summary>Whether the call named no path, so that every commit counts.</summary>
        public bool All => _paths is null;

        /// <summary>What the tree's paths take of a submodule: only those that may take a file there at all.</summary>
        private readonly HistoryTaken? _tree = place.Submodule is { } of && tree?.MayTakeIn(of) is true ? tree : null;

        /// <summary>The paths git is asked of.</summary>
        public IReadOnlyList<string> Under => _tree is null ? _paths?.Under ?? [] : [];

        /// <summary>Whether the paths may take a file of the submodule <paramref name="submodule"/> of the tree, by the names each begins with.</summary>
        public bool MayTakeIn(string submodule)
            => Under.Count == 0 || Under.Any(under => string.Equals(under, submodule, Comparison) || submodule.StartsWith(under + "/", Comparison));

        private StringComparison Comparison => runtime._host.Platform.PathComparison;

        /// <summary>Whether a path takes the file, each of the call's and of the tree's asked, so that none that took one is told to have taken none.</summary>
        private bool Takes(string? path)
        {
            if (path is null)
            {
                return true;
            }

            var own = asked && (_paths?.Takes(path) ?? true);

            return (_tree is { } above && (above._paths?.Takes(place.Said(path)) ?? true)) || own;
        }

        /// <summary>Whether git compares them without their case.</summary>
        public bool AnyCase => _paths?.AnyCase ?? false;

        /// <summary>Whether the file is shown.</summary>
        public bool Shows(GitName name)
        {
            if (!_shown.TryGetValue(name, out var shown))
            {
                _shown[name] = shown = Takes(Lying(name.Text)) && runtime.MayReadIn(place.Root, name, left);
            }

            return shown;
        }

        /// <summary>
        /// The file as the paths are asked of it: a name of white space alone, which no pattern reads, as a character no path names, so a file left out by its
        /// name is still found where it lies; null where nothing reads it all the same.
        /// </summary>
        private static string? Lying(string path)
        {
            var read = GlobPattern.Reads(path) ? path : string.Join('/', path.Split('/').Select(name => string.IsNullOrWhiteSpace(name) ? "\uFFFD" : name));

            return GlobPattern.Reads(read) ? read : null;
        }

        /// <summary>Tells which paths took no file, once git has named every one.</summary>
        public void Ended() => left.Unmet.AddRange(_paths?.Unmet ?? []);
    }

    /// <summary>The place a path from the repository's root names, absolute.</summary>
    private static string InRoot(string root, string path) => Path.Combine(root, path.Replace('/', Path.DirectorySeparatorChar));
}
