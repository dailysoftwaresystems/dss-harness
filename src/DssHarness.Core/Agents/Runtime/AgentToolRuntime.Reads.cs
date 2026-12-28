using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using DssHarness.Core.Agents.Policy;
using DssHarness.Core.Codebase;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Json;
using DssHarness.Core.Output;
using DssHarness.Core.Pages;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Text;

namespace DssHarness.Core.Agents.Runtime;

/// <summary>The tools that read: a file viewed or a directory listed, files found by a pattern, files' text searched, a call's whole result read a page at a time.</summary>
public sealed partial class AgentToolRuntime
{
    /// <summary>
    /// <c>view_file</c>: a file's numbered lines a page at a time - the pages laid once by streaming the file through its
    /// decided open, and any page read by seeking to its mark (<see cref="TextPages"/>), so a file of any size, and a line
    /// of any width, is reachable page by page in the memory of a page - or the lines from a start to an end, within the
    /// page that holds the start, headed by the declarations they meet where the run's graph parsed the file, and how to ask
    /// for the rest; its digest recorded for an edit. A whole read the graph's narrowing takes is answered with the file's
    /// outline. A directory's entries.
    /// </summary>
    /// <param name="callId">The call's id, which a range whose head passes a page with its first line is kept and paged by.</param>
    /// <param name="input">The call's input.</param>
    /// <param name="cancellationToken">Stops the reading.</param>
    private async Task<Answer> ViewAsync(string callId, JsonObject input, CancellationToken cancellationToken)
    {
        var path = Text(input, "path")!;
        var start = Number(input, "start_line");
        var end = Number(input, "end_line");
        var page = Number(input, "page");

        if (page is not null && (start is not null || end is not null))
        {
            return Answer.NotRun("page and start_line or end_line are two ways to ask for a part of a file: give page alone, or a range");
        }

        if (RangeProblem(start, end) is { } wrong)
        {
            return wrong;
        }

        var place = ReadPlace(path);

        if (place.Denied is { } denied)
        {
            return Answer.Refused(path, denied);
        }

        var full = place.Full!;
        var files = _host.FileSystem;

        if (files.IsDirectory(full, out var unlooked))
        {
            if (page is not null)
            {
                return Answer.NotRun($"'{Said(full)}/' is a directory, and page is a file's: its entries are given whole, from start_line to end_line where they are given, a page at a time by read_result where they pass one");
            }

            Tally.Read(full);
            var entries = Entries(full);

            return entries.Count == 0
                ? Answer.Done($"{Said(full)}/ is empty")
                : Listed($"{Said(full)}/ holds {ReportText.Counted(entries.Count, "entry")}", entries, start, end);
        }

        if (LookedFiles.MayBeThere(unlooked))
        {
            // Whether a file or a directory is there could not be told: neither read, nor said to be one or none.
            return Answer.Failed($"'{Said(full)}' could not be looked at: {unlooked.Message.TrimEnd('.')}");
        }

        if (!files.IsFileOrUnlooked(full))
        {
            return Answer.Failed($"there is no file or directory at '{Said(full)}'");
        }

        TextPagesKept kept;
        string? note;

        try
        {
            (kept, note) = await ViewedAsync(full, cancellationToken).ConfigureAwait(false);
        }
        catch (AgentReadRefusedException moved)
        {
            return Answer.Refused(path, moved.Denied);
        }
        catch (InvalidDataException ex)
        {
            return Answer.Failed(ViewUnread(ex, full));
        }

        // A whole read of a parsed file the graph holds is narrowed (graphReads: narrow): answered with the file's outline
        // in its place, let by as an escape where the graph is not sure of the file or a wholeFile lifted it - each escape
        // and each outline given a line of the run's graph lines. An outline shows the agent the file's declarations and
        // none of its lines, so it is neither a view an edit may follow nor a read of the run's. A page or a range is no
        // whole read.
        if (start is null && end is null && page is null && await OutlinedAsync(full, kept.Lines, TokensOf(full), cancellationToken).ConfigureAwait(false) is { } outlined)
        {
            return Answer.Done(outlined);
        }

        // What an edit is checked against: the file as it was when its pages were laid, whatever part of it was viewed.
        _viewed[full] = kept.Digest;
        Tally.Read(full);

        if (kept.Lines == 1 && files.StandingOf(full) is { } standing && standing.Length == kept.Marks[0].Offset)
        {
            return Answer.Done($"'{Said(full)}' is empty");
        }

        try
        {
            return start is null && end is null
                ? await PageOfAsync(kept, page ?? 1, note, cancellationToken).ConfigureAwait(false)
                : await RangeAsync(callId, full, kept, start ?? 1, end, note, await DeclarationsAsync(full, again: true, cancellationToken).ConfigureAwait(false), cancellationToken).ConfigureAwait(false);
        }
        catch (AgentReadRefusedException moved)
        {
            return Answer.Refused(path, moved.Denied);
        }
        catch (InvalidDataException ex)
        {
            return Answer.Failed(ViewUnread(ex, full));
        }
    }

    /// <summary>
    /// What a whole read of the file at <paramref name="full"/> is answered with under the narrowing of reads, where the run
    /// is given a graph that narrows (<c>graphReads: narrow</c>): the file's outline in its place, recorded as a line of the
    /// run's graph with what it cost and what the whole read would have, where the graph holds the file as parsed and it is
    /// over <see cref="CodebaseGraphTool.NarrowLines"/> lines (<see cref="CodebaseGraphTool.WholeReadAsync"/>); null where the
    /// read passes - an escape let by, recorded, where the graph is not sure of the file, and plainly else. A range, a page,
    /// a search and a write are never narrowed, and neither is a file the graph does not parse.
    /// </summary>
    /// <param name="full">The file, absolute.</param>
    /// <param name="lines">How many lines the file holds, as a view counts them.</param>
    /// <param name="tokens">The file's estimated tokens.</param>
    /// <param name="cancellationToken">Stops the reading of the outline.</param>
    private async Task<string?> OutlinedAsync(string full, long lines, int tokens, CancellationToken cancellationToken)
    {
        if (_run.Graph is not { Narrow: true, Tool: { } tool } graph || tool.PathOf(full) is not { } relative)
        {
            return null;
        }

        var counted = (int)Math.Min(lines, int.MaxValue);
        var whole = await tool.WholeReadAsync(relative, counted, cancellationToken).ConfigureAwait(false);

        if (whole.Narrowed)
        {
            graph.Recorded?.Invoke(new GraphOutlinedLine(whole.Path ?? relative, counted, tokens, EstimatedTokens.Of(whole.Text)));
            return whole.Text;
        }

        if (whole.Escape is { } escape)
        {
            graph.Recorded?.Invoke(new GraphEscapeLine(whole.Path ?? relative, counted, tokens, escape, whole.Text));
        }

        return null;
    }

    /// <summary>
    /// The declarations of the file at <paramref name="full"/> as it stands now, where the run is given a graph whose view -
    /// of the tree that file is beneath, by the tool's own mapping (<see cref="CodebaseGraphTool.PathOf"/>) - holds it as a
    /// file it parsed (<see cref="CodebaseGraphTool.DeclarationsAsync"/>) - what a range of it is named by - the file
    /// checked again by the graph where any moved, or, for a search that checks every moved file of its call together, those
    /// its lines confirm alone (<paramref name="again"/> false, <see cref="CodebaseGraphTool.ConfirmedDeclarationsAsync"/>);
    /// null where the run has no graph, the file is beneath no tree of the view's, or the graph parsed no such file.
    /// </summary>
    /// <param name="full">The file, absolute.</param>
    /// <param name="again">Whether a file whose declarations moved is checked again by the graph here, on its own.</param>
    /// <param name="cancellationToken">Stops the reading of the file.</param>
    /// <param name="charsets">What says the character set of each file by its absolute path, asked once for a call that reads several (<see cref="CharsetsNow"/>); null of a call that reads this one alone.</param>
    private async Task<GraphFileDeclarations?> DeclarationsAsync(string full, bool again, CancellationToken cancellationToken, Func<string, Func<CharacterSet?>?>? charsets = null)
        => _run.Graph is { Tool: { } tool } && tool.PathOf(full) is { } relative
            ? again
                ? await tool.DeclarationsAsync(relative, cancellationToken).ConfigureAwait(false)
                : await tool.ConfirmedDeclarationsAsync(relative, cancellationToken, charsets is null ? null : _ => charsets(full)).ConfigureAwait(false)
            : null;

    /// <summary>
    /// The pages of the file at <paramref name="full"/> as a view gives them, numbered: those kept for it where it stands
    /// as it did when they were laid, else laid again by streaming it once through its open - the place the open file
    /// stands at decided again before a byte of it is read, as every page read after is - and what the page given from
    /// them says after its counts.
    /// </summary>
    /// <exception cref="AgentReadRefusedException">The open file stands where the reader may not read.</exception>
    /// <exception cref="InvalidDataException">The file does not read as text.</exception>
    private Task<(TextPagesKept Kept, string? Note)> ViewedAsync(string full, CancellationToken cancellationToken)
        => _results.LaidAsync(full, new KeptResults.PagesLay(PageKey.Of(AgentTools.ViewFile, new JsonObject { ["path"] = full, ["charset"] = TurnedOf(full)?.Set }), $"{AgentTools.ViewFile} {Said(full)}", Numbered: true), OpenToView, blocked: false, keptBeside: false, cancellationToken);

    /// <summary>
    /// A file a view reads opened as itself, where it stands decided again as a read before a byte is read (<see cref="AgentFiles.OpenedOrRefused(string, Func{string, AgentPolicyAnswer.Denied?})"/>): its own bytes, or the
    /// UTF-8 its text was turned into where it is of another character set (<see cref="TurnedOf"/>).
    /// </summary>
    private Stream OpenToView(string file)
    {
        var turned = TurnedOf(file);
        var plain = OpenPlain(file);

        if (turned is null)
        {
            return plain;
        }

        plain.Dispose();
        return new MemoryStream(turned.Utf8, writable: false);
    }

    private Stream OpenPlain(string file) => _host.Files.OpenedOrRefused(file, opened => OpenedPlace(opened, write: false).Denied);

    /// <summary>What says the character set of the file at <paramref name="full"/>, there or not, where its bytes do not: its run's graph, of a file of the tree the graph is of; null where nothing does.</summary>
    private Func<CharacterSet?>? CharsetOf(string full) => CharsetsNow()(full);

    /// <summary>What says the character set of each file, by its absolute path, as <see cref="CharsetOf"/> does, for one call that reads several (<see cref="CodebaseGraphTool.CharsetsNow"/>).</summary>
    private Func<string, Func<CharacterSet?>?> CharsetsNow()
    {
        if (_run.Graph?.Tool is not { } tool)
        {
            return _ => null;
        }

        var charsets = tool.CharsetsNow();
        return full => tool.PathOf(full) is { } relative ? charsets(relative) : null;
    }

    /// <summary>
    /// The text of the file at <paramref name="full"/> turned from another character set, with the set it is in, which its pages are kept by, for they are laid over the text turned; null of one that is read as it is. The
    /// file is read through to tell once for as long as it stands as it did, so a page of one read as it is costs its own bytes. Of the files turned the text of the last is kept, while the builds name its set: its pages
    /// cost no reading of it again, and going from one such file to another costs each its size.
    /// </summary>
    private TurnedFile? TurnedOf(string full)
    {
        if (CharsetOf(full) is not { } said)
        {
            return null;
        }

        var standing = _host.FileSystem.StandingOf(full);

        if (standing is not null)
        {
            if (_readAsItIs.TryGetValue(full, out var was) && was == standing)
            {
                return null;
            }

            if (_turned is { } last && last.Full == full && last.Standing == standing && last.Set == said()?.Name)
            {
                return last;
            }
        }

        using var plain = OpenPlain(full);

        if (CharsetStream.Turned(plain, full, said) is not { } turned)
        {
            if (standing is not null)
            {
                _readAsItIs[full] = standing;
            }

            return null;
        }

        var made = new TurnedFile(full, standing, turned.Set, turned.Utf8);
        _turned = made;
        return made;
    }

    /// <summary>A file of another character set as it was turned into UTF-8.</summary>
    /// <param name="Full">The file, absolute.</param>
    /// <param name="Standing">How it stood before it was read; null where that was not told, and it is turned again.</param>
    /// <param name="Set">Its character set.</param>
    /// <param name="Utf8">Its text.</param>
    private sealed record TurnedFile(string Full, FileStanding? Standing, string Set, byte[] Utf8);

    /// <summary>The <paramref name="page"/> of a file's pages, its header saying how to ask for the next; a page past the last refused with the file's range.</summary>
    private async Task<Answer> PageOfAsync(TextPagesKept kept, long page, string? note, CancellationToken cancellationToken)
    {
        var answer = await TextPages.PageAsync(OpenToView, kept, page, numbered: true, note, Paging.AskAgain, cancellationToken).ConfigureAwait(false);

        return answer.Refusal is null ? Answer.Page(answer.Text) : Answer.Failed(answer.Text);
    }

    /// <summary>What heads the declarations a range of a file meets, where the run's graph holds the file as parsed.</summary>
    internal const string RangeDeclarations = "[the codebase graph's declarations these lines meet:]";

    /// <summary>
    /// The lines of a file from <paramref name="first"/> to <paramref name="end"/> - as far as its last where no end is
    /// given - within the page that holds the first (<see cref="TextPages.PageOfLine"/>), numbered, and how to ask for the
    /// rest: the next start, or the next page where the page ends inside a line wider than its room. Where the run's graph
    /// holds the file as parsed, the <paramref name="declarations"/> the lines given meet head them, each as the graph names
    /// a node - its handle, kind, signature and <c>path:start-end #hash</c> - so the agent can ask a body of one, or read the
    /// lines beside it, exactly; the head is charged to the page's room with the lines (<see cref="KeptResults.Room"/>), the
    /// first line's among them, the lines stopping where the two would pass it, the rest asked for as any is - and a head
    /// that passes the room with the first line is never sent over it: the two are written as a call's answer a line at a
    /// time (<see cref="ResultLines"/>), the head a block, kept and given a page at a time by <c>read_result</c> as every
    /// answer longer than a page is, a later page that begins inside the head giving its first line again, the last line
    /// saying how to ask for the lines after the first.
    /// </summary>
    private async Task<Answer> RangeAsync(string callId, string full, TextPagesKept kept, long first, long? end, string? note, GraphFileDeclarations? declarations, CancellationToken cancellationToken)
    {
        if (first > kept.Lines)
        {
            return Answer.Failed($"'{Said(full)}' has {ReportText.Counted(kept.Lines, "line")}: start_line {Count(first)} is past its end");
        }

        var holding = TextPages.PageOfLine(kept, first);
        var answer = await TextPages.PageAsync(OpenToView, kept, holding, numbered: true, null, Paging.AskAgain, cancellationToken).ConfigureAwait(false);
        var mark = kept.Marks[holding - 1];
        var entries = answer.Sections.SelectMany(section => section.Entries).ToList();
        var last = Math.Min(end ?? long.MaxValue, kept.Lines);
        var cut = holding < kept.Marks.Count && kept.Marks[holding].FirstColumn > 0;
        var builder = new StringBuilder();

        if (note is not null)
        {
            builder.Append('[').Append(note).Append("]\n");
        }

        // The declarations the lines may meet, in the order they begin, each said as the graph names a node: one joins the
        // head once a line given reaches its first line, so the head names those the lines given meet, and no other.
        var cards = declarations?.Meeting(first, last) ?? [];
        var meeting = cards.Select(card => "  " + GraphLines.Of(card)).ToList();
        var given = new StringBuilder();
        var joined = 0;
        var headCost = 0;
        var shown = first - 1;
        var goesOn = false;
        var paged = false;

        // Entry k of the page is of line FirstLine + k: a page's entries are its lines in order, a piece one of its own.
        for (var at = 0; at < entries.Count; at++)
        {
            var line = mark.FirstLine + at;

            if (line < first)
            {
                continue;
            }

            if (line > last)
            {
                break;
            }

            var joins = joined;
            var headed = headCost;

            while (joins < meeting.Count && cards[joins].Start <= line)
            {
                headed += meeting[joins].Length + 1;
                joins++;
            }

            // The head is charged to the page's room with the lines, the first line's among them: a line the room no longer
            // holds beside the head and the lines before it is asked for again, and a first line it does not hold beside the
            // head is paged with it. The page's own lines fit its room, so a range with no head is given as its page holds it.
            if (headed > 0 && headed + given.Length + entries[at].Text.Length + 1 > KeptResults.Room)
            {
                if (shown >= first)
                {
                    break;
                }

                paged = true;
            }

            joined = joins;
            headCost = headed;
            given.Append(entries[at].Text).Append('\n');
            shown = line;
            goesOn = cut && at == entries.Count - 1;

            if (paged)
            {
                break;
            }
        }

        var rest = goesOn ? $"[line {Count(shown)} goes on: ask again with page: {Count(holding + 1)}]"
            : shown < last ? Rest("lines", first, shown, kept.Lines)
            : null;

        if (paged)
        {
            return await PagedRangeAsync(callId, note, meeting.Take(joined), given.ToString().TrimEnd('\n'), rest, cancellationToken).ConfigureAwait(false);
        }

        if (joined > 0)
        {
            builder.Append(RangeDeclarations).Append('\n');

            foreach (var said in meeting.Take(joined))
            {
                builder.Append(said).Append('\n');
            }
        }

        builder.Append(given).Append(rest);

        return Answer.Page(builder.ToString().TrimEnd('\n'));
    }

    /// <summary>
    /// A range whose head passes a page's room with its first line, as the call <paramref name="callId"/>'s answer: what
    /// its view says, the head - <see cref="RangeDeclarations"/> heading a block of every declaration <paramref name="head"/>
    /// says - the first line, and how to ask for the lines after it, written a line at a time and given as every answer
    /// written so is: whole where it fits a page, else kept and given a page at a time by <c>read_result</c>, a page that
    /// begins among the declarations giving the head's first line again.
    /// </summary>
    private async Task<Answer> PagedRangeAsync(string callId, string? note, IEnumerable<string> head, string line, string? rest, CancellationToken cancellationToken)
    {
        await using var lines = _records.Lines(callId);

        if (note is not null)
        {
            await lines.LineAsync($"[{note}]", cancellationToken).ConfigureAwait(false);
        }

        await lines.HeadAsync(RangeDeclarations, cancellationToken).ConfigureAwait(false);

        foreach (var said in head)
        {
            await lines.BlockLineAsync(said, cancellationToken).ConfigureAwait(false);
        }

        await lines.LineAsync(line, cancellationToken).ConfigureAwait(false);

        if (rest is not null)
        {
            await lines.LineAsync(rest, cancellationToken).ConfigureAwait(false);
        }

        return await EndedAsync(callId, lines, ok: true, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// A directory's entries, under what <paramref name="said"/> says of it, from <paramref name="start"/> to
    /// <paramref name="end"/> where they are given: every one, a listing longer than a page given a page at a time by
    /// <c>read_result</c> as every answer is.
    /// </summary>
    private static Answer Listed(string said, IReadOnlyList<string> entries, long? start, long? end)
    {
        var first = start ?? 1;

        if (first > entries.Count)
        {
            return Answer.Failed($"{said}: start_line {Count(first)} is past its end");
        }

        var last = Math.Min(end ?? long.MaxValue, entries.Count);
        var builder = new StringBuilder($"{said}:\n");

        for (var at = (int)first; at <= last; at++)
        {
            builder.Append(entries[at - 1]).Append('\n');
        }

        return Answer.Done(builder.ToString().TrimEnd('\n'));
    }

    /// <summary>What a view says where it stops before what was asked for: what it gave, and how to ask for the rest.</summary>
    private static string Rest(string plural, long first, long shown, long count)
        => $"[{plural} {Count(first)}-{Count(shown)} of {Count(count)}; ask again with start_line {Count(shown + 1)}]";

    /// <summary>The estimated tokens of the file at <paramref name="full"/>, by its bytes as it stands.</summary>
    private int TokensOf(string full)
        => _host.FileSystem.StandingOf(full) is { } standing ? EstimatedTokens.OfBytes(Math.Min(standing.Length, (long)int.MaxValue * EstimatedTokens.BytesPerToken)) : 0;

    /// <summary>
    /// Why a file does not read, as a view says it: by the one shape of the refusal (<see cref="TextUnread"/>), the file it
    /// is of named as every answer names a path; where its reader refused it in words of its own, the viewed file refused
    /// by its reader in that shape's words, never the reader's (<see cref="TextUnread.Of(Exception, string)"/>).
    /// </summary>
    /// <param name="ex">What the read threw.</param>
    /// <param name="full">The viewed file, absolute.</param>
    private string ViewUnread(InvalidDataException ex, string full)
    {
        var unread = TextUnread.Of(ex, full);

        return unread.SaidAs($"'{Said(unread.File)}'");
    }

    /// <summary>A directory's entries, a directory's name ending with a separator, in ordinal order.</summary>
    private List<string> Entries(string directory)
    {
        var files = _host.FileSystem;

        return [.. files.EnumerateDirectories(directory).Select(entry => Path.GetFileName(entry) + "/")
            .Concat(files.EnumerateFiles(directory, recursive: false).Select(entry => Path.GetFileName(entry)))
            .Order(StringComparer.Ordinal)];
    }

    /// <summary>
    /// <c>find_files</c>: every file under a directory whose path matches a pattern, written a line at a time into the
    /// call's answer as it is found - a page of it given, every page of it by <c>read_result</c> - those the agent may not
    /// read left out and counted, and the harness's own below the directory left out and said (<see cref="HarnessOwnFiles"/>).
    /// </summary>
    private async Task<Answer> FindAsync(string callId, JsonObject input, CancellationToken cancellationToken)
    {
        var (pattern, wrong) = GlobAsked(input, "pattern");

        if (wrong is not null)
        {
            return wrong;
        }

        var path = Text(input, "path") ?? ".";
        var place = SearchPlace(path);

        if (place.Denied is { } denied)
        {
            return Answer.Refused(path, denied);
        }

        var directory = place.Full!;

        if (!_host.FileSystem.IsDirectoryOrUnlooked(directory))
        {
            return Answer.NotRun($"there is no directory at '{Said(directory)}'");
        }

        var refused = 0;
        var own = HarnessOwnFiles.Below(_run.Ground!, directory, _host.Platform.PathComparison);
        var listing = await _host.Files.ListAsync(directory, cancellationToken).ConfigureAwait(false);
        await using var lines = _records.Lines(callId);

        foreach (var file in listing.Files)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (!pattern!.Matches(file, _host.Platform.PathComparison) || own.LeavesOut(file))
            {
                continue;
            }

            var full = Path.Combine(directory, file.Replace('/', Path.DirectorySeparatorChar));

            if (!MayRead(full))
            {
                refused++;
                continue;
            }

            await lines.LineAsync(Said(full), cancellationToken).ConfigureAwait(false);
        }

        // Files the pattern takes and the agent may not read are said to be left out, never to be none.
        if (lines.Count == 0 && refused == 0)
        {
            await lines.LineAsync(own.Count > 0 ? HarnessOwnFiles.NoOther : pattern!.TookNone($"under '{Said(directory)}'"), cancellationToken).ConfigureAwait(false);
        }

        if (refused > 0)
        {
            await lines.LineAsync(AgentListing.Refused(refused), cancellationToken).ConfigureAwait(false);
        }

        foreach (var note in listing.Without(own.LeavesOut).HeldTo(path => MayRead(Path.Combine(directory, path.Replace('/', Path.DirectorySeparatorChar)))).LeftOut(SaidIn(directory)))
        {
            await lines.LineAsync(note, cancellationToken).ConfigureAwait(false);
        }

        if (own.Note(SaidIn(directory)) is { } leftOut)
        {
            await lines.LineAsync(leftOut, cancellationToken).ConfigureAwait(false);
        }

        return await EndedAsync(callId, lines, ok: true, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// <c>search_files</c>: every line of a file, or under a directory - the harness's own files below it left out and said
    /// (<see cref="HarnessOwnFiles"/>) - a pattern matches - the pattern matched in time linear in each
    /// line (<see cref="LinearRegex"/>), every file read whatever its size, a line at a time - written into the call's
    /// answer as each hit is found, with as many lines of context around it as are asked: a page of it given, every page
    /// of it by <c>read_result</c>. Where the run has a graph, a hit inside a declaration of a file the graph parsed is
    /// written under that declaration's line, as the graph names a node, as the file stands now
    /// (<see cref="CodebaseGraphTool.DeclarationsAsync"/>), so the agent knows the declaration and the lines to read next
    /// without a view; a line each, paged as every line of the answer is, a page that begins among a declaration's lines
    /// giving its line again first (<see cref="ResultLines.HeadAsync"/>). Every file of the call whose declarations moved
    /// since the graph read it is checked again in one check before any hit is written under them
    /// (<see cref="CodebaseGraphTool.ReadAgainAsync"/>), so a call pays for those files and one view, however many it meets.
    /// </summary>
    private async Task<Answer> SearchAsync(string callId, JsonObject input, CancellationToken cancellationToken)
    {
        var asked = SearchAsked(input);

        if (asked.Refusal is { } refusal)
        {
            return refusal;
        }

        var (pattern, glob, context) = (asked.Pattern!, asked.Glob, asked.Context);
        var path = Text(input, "path") ?? ".";
        var place = SearchPlace(path);

        if (place.Denied is { } denied)
        {
            return Answer.Refused(path, denied);
        }

        var full = place.Full!;
        var alone = !_host.FileSystem.IsDirectoryOrUnlooked(full);

        // A link is read as what it leads to, as view_file reads it; where that is was decided with the path.
        if (alone && !_host.FileSystem.IsFileOrUnlooked(full))
        {
            return Answer.NotRun($"there is no file or directory at '{Said(full)}'");
        }

        var directory = alone ? Path.GetDirectoryName(full)! : full;
        var own = HarnessOwnFiles.Below(_run.Ground!, full, _host.Platform.PathComparison);

        var charsets = CharsetsNow();

        // The files taken: the one the path names, or of the directory's those the glob takes and that are not the harness's own.
        Task<AgentSearch> Searched(Func<string, bool> take, Func<AgentSearchHit, CancellationToken, ValueTask> found)
            => alone
                ? _host.Files.SearchFileAsync(full, pattern.IsMatch, take, context, MayRead, MayReadOpened, found, cancellationToken, file => charsets(Path.Combine(directory, file)))
                : _host.Files.SearchAsync(directory, pattern.IsMatch, take, context, MayRead, MayReadOpened, found, read: null, cancellationToken, file => charsets(Path.Combine(directory, file.Replace('/', Path.DirectorySeparatorChar))));

        // Where the run has a graph, each hit inside a declaration of a file it parsed is shown under that declaration -
        // the innermost that holds the hit's line, as the file stands now - its line said as the graph names a node, the
        // declaration's hits and their context indented beneath it; a hit outside every declaration is shown as it is. Hits
        // come file by file, each file's in its order, so one file's declarations are read at its first hit and held while
        // its hits are written, and a declaration is said again only where a hit outside it came between. The declaration's
        // line heads a block of the answer and the lines beneath it are the block's (ResultLines.HeadAsync), so a page of
        // the answer that begins among them gives the declaration's line again first.
        var tool = _run.Graph?.Tool;
        var lines = _records.Lines(callId);
        GraphFileDeclarations? declarations = null;
        string? under = null;
        var any = false;

        // A hit written into the answer, under the declaration of its file's that holds its line, where one does.
        async ValueTask WrittenAsync(AgentSearchHit hit, CancellationToken token)
        {
            var said = Said(Path.Combine(directory, hit.Path.Replace('/', Path.DirectorySeparatorChar)));
            var card = declarations?.Holding(hit.Line);
            var opens = card is not null && !string.Equals(card.Id, under, StringComparison.Ordinal);

            // A line of the hit, beneath its declaration's line where it is inside one: a line of that block.
            ValueTask Beneath(string line) => card is null ? lines.LineAsync(line, token) : lines.BlockLineAsync("  " + line, token);

            if (context > 0 && any)
            {
                // The separator before a declaration's line is no line of its block.
                await (opens ? lines.LineAsync("--", token) : Beneath("--")).ConfigureAwait(false);
            }

            any = true;
            under = card?.Id;

            if (opens)
            {
                await lines.HeadAsync(GraphLines.Of(card!), token).ConfigureAwait(false);
            }

            foreach (var line in hit.Lines(said))
            {
                await Beneath(line).ConfigureAwait(false);
            }
        }

        // The files that held a hit, in the order met, and those of them whose declarations moved since the graph read them
        // - an edit no sync followed. From the first such file the search writes nothing and only finds the rest: each is
        // checked again by the graph, all of them in one check, before any hit is written under their declarations.
        var held = new List<string>();
        var moved = new List<string>();

        async ValueTask Found(AgentSearchHit hit, CancellationToken token)
        {
            if (held.Count == 0 || !string.Equals(held[^1], hit.Path, StringComparison.Ordinal))
            {
                held.Add(hit.Path);
                declarations = tool is null ? null : await DeclarationsAsync(Path.Combine(directory, hit.Path.Replace('/', Path.DirectorySeparatorChar)), again: false, token, charsets).ConfigureAwait(false);
                under = null;

                if (declarations is { Moved: > 0 } && tool!.ChecksAgain)
                {
                    moved.Add(declarations.Path);
                }
            }

            if (moved.Count == 0)
            {
                await WrittenAsync(hit, token).ConfigureAwait(false);
            }
        }

        try
        {
            var search = await Searched(
                file => (glob is null || glob.Matches(file, _host.Platform.PathComparison)) && !own.LeavesOut(file),
                Found).ConfigureAwait(false);

            if (moved.Count > 0)
            {
                // The moved files checked again together, the answer begun again, and the files that held a hit searched
                // again for it - every hit written under its declarations as the files stand now; one that moved again since
                // is given those its lines still confirm.
                _ = await tool!.ReadAgainAsync(moved, cancellationToken).ConfigureAwait(false);
                await lines.DisposeAsync().ConfigureAwait(false);

                lines = _records.Lines(callId);
                var again = held.ToHashSet(StringComparer.Ordinal);
                string? file = null;
                any = false;

                async ValueTask FoundAgain(AgentSearchHit hit, CancellationToken token)
                {
                    if (!string.Equals(file, hit.Path, StringComparison.Ordinal))
                    {
                        file = hit.Path;
                        declarations = await DeclarationsAsync(Path.Combine(directory, hit.Path.Replace('/', Path.DirectorySeparatorChar)), again: false, token, charsets).ConfigureAwait(false);
                        under = null;
                    }

                    await WrittenAsync(hit, token).ConfigureAwait(false);
                }

                _ = await Searched(again.Contains, FoundAgain).ConfigureAwait(false);
            }

            if (search.Found == 0)
            {
                await lines.LineAsync(
                    search.Taken == 0 && own.Count > 0 ? HarnessOwnFiles.NoOther : search.NoneMatched(glob, $"under '{Said(directory)}'"),
                    cancellationToken).ConfigureAwait(false);
            }

            foreach (var note in (search with { Listing = search.Listing.Without(own.LeavesOut) }).LeftOut(SaidIn(directory)))
            {
                await lines.LineAsync(note, cancellationToken).ConfigureAwait(false);
            }

            if (own.Note(SaidIn(directory)) is { } leftOut)
            {
                await lines.LineAsync(leftOut, cancellationToken).ConfigureAwait(false);
            }

            return await EndedAsync(callId, lines, ok: true, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            await lines.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>
    /// What a search's call asks of the lines it reads, held to the rules - the one reading of it, <c>search_files</c>' and
    /// <c>git_history</c>'s grep alike: its pattern compiled to match in time linear in each line (<see cref="LinearRegex"/>),
    /// case folded where it asks; the glob its files are narrowed by, where it names one; and how many lines of context
    /// each hit is given, 0 or more as its schema holds it. Or why it is not run.
    /// </summary>
    private static SearchAsk SearchAsked(JsonObject input)
    {
        var text = Text(input, "pattern")!;
        var asked = Number(input, "context") ?? 0;

        if (!LinearRegex.TryCompile(text, Flag(input, "case_insensitive") ? RegexOptions.IgnoreCase : RegexOptions.None, out var pattern, out var refusal))
        {
            return new SearchAsk(null, null, 0, Answer.NotRun($"{refusal.TrimEnd('.')}: write it without that"));
        }

        var (glob, wrong) = GlobAsked(input, "glob");

        if (wrong is not null)
        {
            return new SearchAsk(null, null, 0, wrong);
        }

        // More lines than a file holds are as many as it holds: a count past an int's is every line around a hit.
        return new SearchAsk(pattern, glob, (int)Math.Min(asked, int.MaxValue), null);
    }

    /// <summary>
    /// The glob a call gives as <paramref name="member"/> (<see cref="AgentGlob"/>), null where it gives none; or why the call
    /// is not run, where the glob cannot be read: the one reading of every tool's glob.
    /// </summary>
    private static (AgentGlob? Glob, Answer? Refusal) GlobAsked(JsonObject input, string member)
        => Text(input, member) is not { } text ? (null, null)
            : AgentGlob.Read(text, out var glob, out var problem) ? (glob, null)
            : (null, Answer.NotRun($"{member} '{text}' {problem}"));

    /// <summary>
    /// Why a call's <c>start_line</c> and <c>end_line</c> ask for no lines - an end before its start, a bound of one against
    /// the other that no schema says, each 1 or more as its schema holds it - the one check of a range of lines,
    /// <c>view_file</c>'s and <c>git_history</c>'s alike; null where they ask for some, or where either is left out.
    /// </summary>
    private static Answer? RangeProblem(long? start, long? end)
        => start is { } from && end is { } to && to < from ? Answer.Failed($"end_line {to} is before start_line {from}") : null;

    /// <summary>What a search's call asks (<see cref="SearchAsked"/>): its pattern, glob and context; or, alone, why it is not run.</summary>
    private sealed record SearchAsk(Regex? Pattern, AgentGlob? Glob, int Context, Answer? Refusal);

    /// <summary>
    /// The answer a call written a line at a time comes to, once its last line is written: the lines whole where they fit
    /// a page; else the first page of the call's file, which holds every one, its header saying how <c>read_result</c>
    /// gives the next and, to a step that reads files, where the whole is - each after <paramref name="ended"/>, where it
    /// is said.
    /// </summary>
    /// <param name="callId">The call's id, which names its file.</param>
    /// <param name="lines">The call's lines, every one written.</param>
    /// <param name="ok">Whether the call did what it was asked.</param>
    /// <param name="cancellationToken">The hard stop.</param>
    /// <param name="ended">How what the call ran ended, said before its lines; null where the lines are the answer alone.</param>
    private async Task<Answer> EndedAsync(string callId, ResultLines lines, bool ok, CancellationToken cancellationToken, string? ended = null)
    {
        await lines.EndAsync().ConfigureAwait(false);

        if (lines.Text is { } whole)
        {
            var said = ended is null ? whole : $"{ended}:\n{whole}";

            return ok ? Answer.Done(said) : Answer.Failed(said);
        }

        return await FirstPageAsync(callId, lines.File!, ok, cancellationToken, ended).ConfigureAwait(false);
    }

    /// <summary>
    /// A call's answer kept whole in <paramref name="file"/> already, given as its first page (<see cref="KeptResults.FirstPageAsync"/>);
    /// where the file kept does not read, what the call ran is said, that its answer stands and why it is not given - the file
    /// named as the step is told where a file is, never in the system's words - and how <c>read_result</c> gives it.
    /// </summary>
    private async Task<Answer> FirstPageAsync(string callId, string file, bool ok, CancellationToken cancellationToken, string? ended = null)
    {
        try
        {
            var first = await _results.FirstPageAsync(callId, _places.Calls, cancellationToken).ConfigureAwait(false);

            return Answer.Kept(ok, ended is null ? first : $"{ended}:\n{first}", file);
        }
        catch (InvalidDataException ex) when (TextUnread.Of(ex) is { } unread)
        {
            return Answer.NotSaid(ok, $"its answer, kept whole, is not given: {_places.Unread(unread, ReachOf(unread.File), callId).TrimEnd('.')}; {AgentTools.ReadResult} with id '{ReportText.Printable(callId)}' gives it once it reads", file);
        }
    }

    /// <summary>
    /// <c>read_result</c>: a page of the whole result of a call of this conversation, by the call's id, from the file its
    /// records keep it in (<see cref="KeptResults"/>) - a message of the agent's a compaction gave by its id, kept by it
    /// or, an earlier release's that kept none, by the one read of the stored stream its first ask makes, and the continuation record the conversation began with, among them - page 1 where none is asked, from 1 as its
    /// schema holds it, a page past the last refused with the result's range, an id no result is kept for in this
    /// conversation named, and a result that does not read refused with its file named as the step is told where a file is
    /// (<see cref="HandedPlaces.Unread"/>), never by a path it may not open - every step's alike, for each reads its own
    /// conversation's records alone, another's never kept among them.
    /// </summary>
    private async Task<Answer> ReadResultAsync(string callId, JsonObject input, CancellationToken cancellationToken)
    {
        // A call is named by its number as by its id: the results are kept by the id alone.
        var id = Text(input, "id")!;
        id = _run.Calls?.IdOf(id) ?? id;

        if (Text(input, "item") is { } item)
        {
            return await ItemAsync(callId, id, item, cancellationToken).ConfigureAwait(false);
        }

        var page = Number(input, "page") ?? 1;
        PageAnswer<TextEntry>? answer;

        try
        {
            answer = await _results.ReadAsync(id, page, cancellationToken).ConfigureAwait(false);
        }
        catch (InvalidDataException ex) when (TextUnread.Of(ex) is { } unread)
        {
            return Answer.Failed($"the result of '{ReportText.Printable(id)}' does not read: {_places.Unread(unread, ReachOf(unread.File), id).TrimEnd('.')}");
        }
        catch (Exception ex) when (ex is not StoreWriteFailure && KnownCauses.FileFailure(ex))
        {
            // What the conversation keeps of the id - the path kept for a handed file's, the stored stream - and not
            // the result itself, which the read above names: said by what failed it, never in the system's words, which name
            // the records' path. A message of the stream's that could not be kept is a write's failure, said as every one is
            // (KeptCallAsync).
            await LeftAsync(ex).ConfigureAwait(false);
            return Answer.Failed($"the result of '{ReportText.Printable(id)}' does not read: {KeptAnswers.FailureSaid(ex, "reading what is kept of it")}");
        }

        return answer is null ? Answer.Failed(KeptResults.NoneKept(id))
            : answer.Refusal is null ? Answer.Page(answer.Text)
            : Answer.Failed(answer.Text);
    }

    /// <summary>
    /// <c>read_result</c> with an <c>item</c>: the detail of the item of the digest kept for <paramref name="id"/>
    /// (<see cref="KeptResults.DigestOf"/>) - the item whole, its stack and its error's every level row
    /// (<see cref="Results.ResultDigest.Item"/>), as one line - then the lines of the log it was read from, numbered as the
    /// log numbers them; the answer longer than a page kept whole and given a page at a time, as every call's. The log is
    /// read a line at a time up to the item's last line, never whole, as a page of it reads it; a log that is gone, that ends
    /// before the item's last line or that does not read is said so after the item, in the words a page of it is refused in
    /// (<see cref="HandedPlaces.Unread"/>), and where no log was handed with the digest - the step's policy keeps it from it, or
    /// it was not here to hand - that (<see cref="NoLogHanded"/>), never left out in silence. An id that keeps no digest is refused, saying the id
    /// a red entry gives is the one; an item the digest does not hold is refused, naming the ids it holds; a
    /// digest kept that does not read is refused saying why.
    /// </summary>
    private async Task<Answer> ItemAsync(string callId, string id, string item, CancellationToken cancellationToken)
    {
        (string? Log, Results.ResultDigest Digest)? kept;

        try
        {
            kept = _results.DigestOf(id);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex) || ex is System.Text.Json.JsonException)
        {
            return Answer.Failed($"the digest kept for '{ReportText.Printable(id)}' does not read: {Results.DigestKept.WhyUnread(ex)}");
        }

        if (kept is not { } found)
        {
            return Answer.Failed($"'{ReportText.Printable(id)}' keeps no digest in this conversation: an item is read by the id a red entry gives, its read, or its log where that is an id");
        }

        var (log, digest) = found;

        if (digest.Item(item) is not { } detail)
        {
            return Answer.Failed($"the digest of '{ReportText.Printable(id)}' holds no item '{ReportText.Printable(item)}': it holds {digest.Held()}");
        }

        await using var lines = _records.Lines(callId);
        await lines.LineAsync(detail.ToText(AgentEnvelope.Written), cancellationToken).ConfigureAwait(false);

        if (detail["log"] is JsonArray { Count: 2 } range)
        {
            var why = log is null ? NoLogHanded
                : await LogLinesAsync(log, range[0]!.GetValue<int>(), range[1]!.GetValue<int>(), lines, cancellationToken).ConfigureAwait(false) is { } unread ? _places.Unread(unread, ReachOf(unread.File), id).TrimEnd('.')
                : null;

            if (why is not null)
            {
                await lines.LineAsync($"not every line it was read from is given: {why}", cancellationToken).ConfigureAwait(false);
            }
        }

        return await EndedAsync(callId, lines, ok: true, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Why an item's log gives none of the lines it names where its digest was handed with no log: in no path's words, for the step may be kept from it.</summary>
    internal const string NoLogHanded = "its log was not handed with it";

    /// <summary>
    /// Writes the lines of <paramref name="log"/> from <paramref name="from"/> to <paramref name="to"/> to
    /// <paramref name="lines"/>, numbered as the log numbers them; why not every one is there to write - the log gone, not
    /// reading, or ending before the last - or null where each is written.
    /// </summary>
    private async Task<TextUnread?> LogLinesAsync(string log, int from, int to, ResultLines lines, CancellationToken cancellationToken)
    {
        if (!_host.FileSystem.IsFileOrUnlooked(log))
        {
            return TextUnread.Gone(log);
        }

        try
        {
            var last = await Results.DigestKept.SpanAsync(
                _host.FileSystem,
                log,
                from,
                to,
                (at, line) => lines.LineAsync(TextPages.Numbered(at, line), cancellationToken),
                cancellationToken).ConfigureAwait(false);

            return last < to ? new TextUnread(log, Line: null, string.Create(CultureInfo.InvariantCulture, $"ends at line {last}, before line {to}")) : null;
        }
        catch (InvalidDataException ex) when (TextUnread.Of(ex) is { } unread)
        {
            return unread;
        }
    }

    /// <summary>How a place under <paramref name="directory"/> is said, from its path relative to it, as every path an answer gives is said.</summary>
    private Func<string, string> SaidIn(string directory)
        => relative => Said(Path.Combine(directory, relative.Replace('/', Path.DirectorySeparatorChar)));

    /// <summary>Whether the agent may read <paramref name="file"/>, absolute: inside its roots by where it leads, and allowed by the policy.</summary>
    private bool MayRead(string file) => ReadPlace(file).Full is not null;

    /// <summary>Whether the agent may read the file open at <paramref name="opened"/>, as the system names where it stands: the same decision of an open file's place.</summary>
    private bool MayReadOpened(string opened) => OpenedPlace(opened, write: false).Full is not null;

    /// <summary>
    /// How the agent may reach <paramref name="file"/>, absolute, a file the engine names to it (<see cref="HandedPlaces.Named"/>),
    /// by the one decision of it (<see cref="FileReaches.Of"/>).
    /// </summary>
    private FileReach ReachOf(string file) => FileReaches.Of(file, _reach);

    /// <summary>
    /// <paramref name="full"/> as an answer says it: relative to the agent's working directory with forward separators,
    /// where it is inside it; else whole.
    /// </summary>
    private string Said(string full)
    {
        var working = _run.Ground!.WorkingDirectory;

        return AgentPolicy.Beneath(working, full, _host.Platform.PathComparison) is { } relative ? relative
            : PathContainment.AreSame(Path.GetFullPath(working), full, _host.Platform.PathComparison) ? "."
            : full;
    }
}
