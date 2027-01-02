using System.Collections.Concurrent;
using System.Text;
using System.Text.RegularExpressions;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Json;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Output;
using DssHarness.Core.Pages;
using DssHarness.Core.Results;
using DssHarness.Core.Text;
using DssHarness.Core.Waiting;

namespace DssHarness.Core.Agents.Runtime;

/// <summary>
/// The whole results of a conversation's calls, a page at a time: what <c>read_result</c> reads, and what a call's own
/// answer gives the first page of. A call's whole result is the file beside the stream its records keep it in
/// (<see cref="AgentCallRecords.ResultFile"/>) - an answer longer than a page, a command's log - and its pages are laid from
/// that file once (<see cref="TextPages"/>), not numbered, with the blocks its writer kept beside it
/// (<see cref="TextBlocks"/>) - a page that begins among a search's hits giving their
/// file's path and their declaration's line again first - at
/// the room of a tool's answer to a model, and kept for the conversation's life under the call's own key
/// (<see cref="PageKey.OfCall"/>) in the conversation's kept answers, the
/// step's <c>graph-pages</c> directory, which is put away when the conversation ends - so every page of a result, a resumed
/// conversation's among them, is read by seeking to its mark. A page asked of a file that changed since its pages were laid
/// is laid again, and says so (<see cref="TextPages.Relaid"/>). Beside a call's id, <c>read_result</c> reads a message of the
/// agent's a compaction record gives by reference, by the id the record names it by (<see cref="StoredStream.MessageId"/>),
/// kept whole among the results by the compaction that names it (<see cref="KeepMessage"/>) - or, where an earlier
/// release's compaction named it and kept none, by the first ask of a message not kept, which reads the conversation's
/// stored stream once and keeps every message of the agent's it holds (<see cref="StreamKeptFileName"/>) - the continuation
/// record a conversation was begun with by <see cref="ContinuationId"/>, and a file the engine handed the conversation by
/// the id it kept it under (<see cref="Hand"/>); and the same pages, numbered, are what <c>view_file</c> gives of a file.
/// They are the conversation's own records, each found through its own step directory - a handed file by the path kept
/// there under its id: every step reads them all, whatever its capabilities, and an id of another conversation's finds
/// nothing here.
/// </summary>
/// <remarks>
/// A file's digest is held by how it stands (<see cref="FileStanding"/>): it is laid again - which hashes it, in the one
/// pass that lays it - only where its standing changed since it was last laid, never hashed whole for each page asked. The
/// continuation record is the harness's own and only ever appended to, or written whole again: its one writer lays its
/// pages after each write - on from its last page, over what it appended alone - and keeps them beside it
/// (<see cref="RecordLaidAsync"/>), so a conversation finds them standing by its length and its last page read alone,
/// never laying the record whole again.
/// </remarks>
/// <param name="fileSystem">The file system the results are read through.</param>
/// <param name="stepDirectory">The step's directory, whose <c>tool-results</c> hold the conversation's whole results.</param>
/// <param name="pages">The conversation's kept answers, where each result's pages are kept.</param>
public sealed class KeptResults(IFileSystem fileSystem, string stepDirectory, KeptAnswers<TextPagesKept> pages)
{
    /// <summary>
    /// The id the continuation record a conversation was begun with is kept under, among its results: its first page is in
    /// the conversation's first message, and <c>read_result</c> gives every page of it by this id.
    /// </summary>
    public const string ContinuationId = "continuation-record";

    /// <summary>What the id a file the engine handed the conversation is kept under begins with (<see cref="Hand"/>).</summary>
    public const string HandedPrefix = "handed-";

    /// <summary>What ends the name of the file the path of a handed file is kept in, among the results under its id's key (<see cref="Hand"/>).</summary>
    public const string HandedExtension = ".handed";

    /// <summary>
    /// The file, among the results, that says what the one read of the conversation's stored stream came to
    /// (<see cref="KeptFromTheStream"/>): written once the stream was read, at the first ask of a well-formed message id not
    /// kept - for the messages an earlier release's compaction named and kept none of - empty where every message of the
    /// agent's it held was kept, else the line reading stopped at, a whole line that is no event, and why, the messages
    /// before it kept; so the stream is read for them once in the conversation's life.
    /// </summary>
    public const string StreamKeptFileName = "stream-messages.kept";

    /// <summary>An id of a handed thing: its prefix and a digest, by the pattern of a digest's one owner (<see cref="FileContentHash.Pattern"/>).</summary>
    private static readonly Regex HandedIds = LinearRegex.Compile(HandedPrefix + FileContentHash.Pattern);

    private readonly IFileSystem _fileSystem = fileSystem ?? throw new ArgumentNullException(nameof(fileSystem));
    private readonly string _stepDirectory = stepDirectory ?? throw new ArgumentNullException(nameof(stepDirectory));
    private readonly KeptAnswers<TextPagesKept> _pages = pages ?? throw new ArgumentNullException(nameof(pages));

    /// <summary>Held while the stored stream is read for the messages it holds, so two asks of this conversation read it once between them.</summary>
    private readonly Lock _streamRead = new();

    /// <summary>How each text's file stood when its pages were last laid, and the digest they were laid at, by the key they are kept under.</summary>
    private readonly ConcurrentDictionary<string, Laid> _laid = new(StringComparer.Ordinal);

    /// <summary>The characters a page of a result gives its lines: a tool's answer to a model, less what its header and its notes take.</summary>
    public static int Room { get; } = PageRoom.For(PageRoom.ModelAnswer, []);

    /// <summary>
    /// The whole results of the conversation whose step records are in <paramref name="stepDirectory"/>, their pages kept
    /// in its kept answers (<see cref="OrchestratorLayout.StepPagesDirectoryName"/>): the directory the engine puts away
    /// when the conversation ends, beside the pages its graph answers keep, under keys none of them holds.
    /// </summary>
    /// <param name="fileSystem">The file system the results are read through.</param>
    /// <param name="stepDirectory">The step's directory.</param>
    public static KeptResults Of(IFileSystem fileSystem, string stepDirectory)
    {
        ArgumentNullException.ThrowIfNull(stepDirectory);

        return new KeptResults(
            fileSystem,
            stepDirectory,
            new KeptAnswers<TextPagesKept>(Path.Combine(stepDirectory, OrchestratorLayout.StepPagesDirectoryName), fileSystem, TextPagesKept.Contract, new TextPagesFreshness()));
    }

    /// <summary>What <c>read_result</c> is refused with for an id no result is kept for.</summary>
    /// <param name="id">The id asked.</param>
    public static string NoneKept(string id)
    {
        ArgumentNullException.ThrowIfNull(id);

        return $"no result is kept for '{ReportText.Printable(id)}' in this conversation";
    }

    /// <summary>
    /// How the header of a page a call's own answer gives says the next page is asked for (<see cref="Paging.Header"/>):
    /// of <c>read_result</c>, by the call's id - the page that follows is that tool's, not the call's.
    /// </summary>
    /// <param name="id">The call's id.</param>
    public static string AskOf(string id)
    {
        ArgumentNullException.ThrowIfNull(id);

        return $"ask {AgentTools.ReadResult} with id: '{ReportText.Printable(id)}',";
    }

    /// <summary>
    /// The id <c>read_result</c> reads <paramref name="file"/> by among the results of the conversation whose step directory
    /// is <paramref name="stepDirectory"/>: a file the engine handed the conversation - a continuation's copy, the file of a
    /// work's earlier visits, the log of the paths it changed - named to a step that is not told paths
    /// (<see cref="HandedPlaces.Handed"/>). The id is <see cref="HandedPrefix"/> and the digest of the file's path relative
    /// to the step directory, one id for one file however often it is named; the path is kept once under the id's key
    /// among the results, written where it is not there, and an id is read through what is kept for it alone - never a
    /// path made of what the agent asked.
    /// </summary>
    /// <param name="fileSystem">The file system the id is kept through.</param>
    /// <param name="stepDirectory">The step's directory, the conversation's results kept there.</param>
    /// <param name="file">The file, absolute.</param>
    public static string Hand(IFileSystem fileSystem, string stepDirectory, string file)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);

        var id = HandedId(stepDirectory, file);
        var kept = HandedFile(stepDirectory, id);

        if (!fileSystem.FileExists(kept))
        {
            fileSystem.CreateDirectory(Path.GetDirectoryName(kept)!);
            fileSystem.WriteAllTextAtomic(kept, Path.GetRelativePath(stepDirectory, file), CancellationToken.None);
        }

        return id;
    }

    /// <summary>
    /// The id <c>read_result</c> reads a red leg's handed digest by, the digest kept whole beside what is kept for the id
    /// (<see cref="Results.DigestKept"/>), so a leg tool's answer, which alone hands its root so - an entry of a step's, in a prompt or a
    /// continuation record, has an id of its own (<see cref="EntryId"/>) - one id gives, asked for an item of the root's rows, that item's detail and the lines of the log
    /// it was read from (<see cref="DigestOf"/>): of <paramref name="log"/>, where one is handed, the id the log is read by
    /// (<see cref="Hand"/>) - a page at a time without an item; of no log - one the step's policy keeps it from, or none here -
    /// an id of the digest's own, the digest itself the result kept for it (<see cref="DigestAlone"/>). Kept again at each
    /// hand, a later call's digest of a log written again in its place.
    /// </summary>
    /// <param name="fileSystem">The file system the id and the digest are kept through.</param>
    /// <param name="stepDirectory">The step's directory, the conversation's results kept there.</param>
    /// <param name="log">The log, absolute; null where no log is handed with the digest.</param>
    /// <param name="digest">What the log's phase printed, digested.</param>
    public static string HandDigest(IFileSystem fileSystem, string stepDirectory, string? log, Results.ResultDigest digest)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentNullException.ThrowIfNull(digest);

        if (log is not null)
        {
            var id = Hand(fileSystem, stepDirectory, log);
            Results.DigestKept.Keep(fileSystem, HandedFile(stepDirectory, id), digest);

            return id;
        }

        // A digest handed with no log is kept under an id of its own document, the file it is kept in what the id names: one
        // id for one digest however often it is handed, and read_result without an item pages the digest itself.
        var alone = HandedPrefix + FileContentHash.OfText(digest.Document().ToText(AgentEnvelope.Written));
        HandEntry(fileSystem, stepDirectory, alone, log: null, digest);

        return alone;
    }

    /// <summary>
    /// The id the items of the red entry named <paramref name="entry"/>, in the output of the step <paramref name="instance"/>,
    /// are read by in every conversation handed the entry, by its prompt or by its continuation record: a name, made of the two alone and of nothing read, so the entry
    /// carries it from its making on, before any digest is kept under it (<see cref="HandEntry"/>). No path is spelt so: the
    /// two are parted by a line's end.
    /// </summary>
    /// <param name="instance">The step's instance.</param>
    /// <param name="entry">What tells the entry from every other of the step's: a leg's name, a check's name and address.</param>
    public static string EntryId(string instance, string entry)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(instance);
        ArgumentException.ThrowIfNullOrWhiteSpace(entry);

        return HandedPrefix + FileContentHash.OfText($"{instance}\n{entry}");
    }

    /// <summary>Each id of a handed thing <paramref name="text"/> says, in its order, read in one pass over it.</summary>
    /// <param name="text">The text.</param>
    public static IEnumerable<string> IdsIn(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        return HandedIds.Matches(text).Select(id => id.Value);
    }

    /// <summary>
    /// Keeps <paramref name="digest"/> whole under <paramref name="id"/> among the results of the conversation whose step
    /// directory is <paramref name="stepDirectory"/>: <c>read_result</c> gives an item of it by the id, and without an item a
    /// page of <paramref name="log"/> - of the digest itself where no log is handed. Written each time it is handed, so what
    /// the id reads is what was handed last: the digest of a step that ran again, its log where it is now. Where the digest is
    /// not read where its step kept it, the id gives the log alone, and nothing where there is none: never the digest an
    /// earlier hand kept, which is another run's.
    /// </summary>
    /// <param name="fileSystem">The file system the digest is kept through.</param>
    /// <param name="stepDirectory">The step's directory, the conversation's results kept there.</param>
    /// <param name="id">The id (<see cref="EntryId"/>).</param>
    /// <param name="log">The log, absolute; null where none is handed with the digest.</param>
    /// <param name="digest">The digest, whole; null where it is not read.</param>
    public static void HandEntry(IFileSystem fileSystem, string stepDirectory, string id, string? log, Results.ResultDigest? digest)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);

        var place = HandedFile(stepDirectory, id);
        fileSystem.CreateDirectory(Path.GetDirectoryName(place)!);

        if (digest is null)
        {
            FileHolds.RemoveRecord(fileSystem, Results.DigestKept.FileOf(place));

            if (log is null)
            {
                FileHolds.RemoveRecord(fileSystem, place);
                return;
            }
        }
        else
        {
            Results.DigestKept.Keep(fileSystem, place, digest);
        }

        fileSystem.WriteAllTextAtomic(place, Path.GetRelativePath(stepDirectory, log ?? Results.DigestKept.FileOf(place)), CancellationToken.None);
    }

    /// <summary>
    /// The log <paramref name="id"/> names and the digest kept for it (<see cref="HandDigest"/>) - no log where the digest was
    /// handed with none, the id naming the digest itself (<see cref="DigestAlone"/>); null where the id is no handed file's, or
    /// none is kept for it, or no digest beside it.
    /// </summary>
    /// <param name="id">The id, as an answer gave it.</param>
    /// <exception cref="System.Text.Json.JsonException">The digest kept for the id is no digest's document.</exception>
    public (string? Log, Results.ResultDigest Digest)? DigestOf(string id)
    {
        ArgumentNullException.ThrowIfNull(id);

        return id.StartsWith(HandedPrefix, StringComparison.Ordinal) && FileOf(id) is { } log
            && Results.DigestKept.Read(_fileSystem, HandedFile(_stepDirectory, id)) is { } digest
            ? (DigestAlone(id, log) ? null : log, digest)
            : null;
    }

    /// <summary>
    /// Whether <paramref name="file"/>, what is kept for <paramref name="id"/>, is the digest kept for it itself - a digest
    /// handed with no log (<see cref="HandDigest"/>) - so an item read by the id names no log's lines.
    /// </summary>
    private bool DigestAlone(string id, string file)
        => string.Equals(file, Path.GetFullPath(Results.DigestKept.FileOf(HandedFile(_stepDirectory, id))), StringComparison.Ordinal);

    /// <summary>
    /// The id <see cref="Hand"/> keeps <paramref name="file"/> under among the results of the conversation whose step
    /// directory is <paramref name="stepDirectory"/>, made alone - nothing kept for it: <see cref="HandedPrefix"/> and the
    /// digest of the file's path relative to the step directory.
    /// </summary>
    /// <param name="stepDirectory">The step's directory.</param>
    /// <param name="file">The file, absolute.</param>
    internal static string HandedId(string stepDirectory, string file)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(stepDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(file);

        return HandedPrefix + FileContentHash.OfText(Path.GetRelativePath(stepDirectory, file));
    }

    /// <summary>
    /// Keeps <paramref name="text"/>, a message of the agent's a compaction record gives by reference, whole among the
    /// results under the id the record names it by (<see cref="StoredStream.MessageId"/>) - written once, where nothing is
    /// kept under the id, as <see cref="Hand"/> keeps a handed file - so <c>read_result</c> reads it as it reads a call's
    /// result, its file alone, never the stream again. A message an earlier release's compaction named, which kept none, is
    /// kept by the first ask of a message not kept, with every other the stream holds, from one read of the stream in the
    /// conversation's life (<see cref="StreamKeptFileName"/>); after it an id no message was kept under is none kept,
    /// found so with nothing read. The text is masked already, as every line of the stream it was read from is.
    /// </summary>
    /// <param name="text">The message's text, as the agent wrote it.</param>
    /// <returns>The id the message is kept under.</returns>
    public string KeepMessage(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        var id = StoredStream.MessageId(text);
        var file = AgentCallRecords.ResultFile(_stepDirectory, id);

        if (_fileSystem.StandingOf(file) is null)
        {
            var bytes = Encoding.UTF8.GetBytes(text);
            _fileSystem.CreateDirectory(Path.GetDirectoryName(file)!);
            _fileSystem.WriteOnDisk(file, stream => stream.Write(bytes), CancellationToken.None);
        }

        return id;
    }

    /// <summary>
    /// Keeps the answer of the call <paramref name="id"/>, another conversation's whose work this one goes on with, among the
    /// results under its id - written once, where nothing is kept under it - so <c>read_result</c> reads it as this
    /// conversation's own: a short answer's text, which only the stream held, or the file an answer longer than a page is
    /// whole in, with the blocks kept beside it.
    /// </summary>
    /// <param name="id">The call's id.</param>
    /// <param name="text">Its answer, as the stream holds it; null where only <paramref name="whole"/> holds it, and nothing is kept where that is gone or may not be looked at.</param>
    /// <param name="whole">The file its answer is whole in; null where the text is all of it.</param>
    public void KeepAnswer(string id, string? text, string? whole)
    {
        ArgumentNullException.ThrowIfNull(id);

        var file = AgentCallRecords.ResultFile(_stepDirectory, id);

        if (_fileSystem.StandingOf(file) is not null)
        {
            return;
        }

        // A file gone since, or one that may not be looked at now, leaves what the stream holds: the page its conversation was given.
        if (whole is null || !MayBeLookedAt(whole))
        {
            if (text is null)
            {
                return;
            }

            var bytes = Encoding.UTF8.GetBytes(text);
            _fileSystem.CreateDirectory(Path.GetDirectoryName(file)!);
            _fileSystem.WriteOnDisk(file, stream => stream.Write(bytes), CancellationToken.None);
            return;
        }

        _fileSystem.CreateDirectory(Path.GetDirectoryName(file)!);

        // Its blocks first: a file that stands is whole, and is never written again.
        if (_fileSystem.StandingOf(TextBlocks.FileOf(whole)) is not null)
        {
            Copy(TextBlocks.FileOf(whole), TextBlocks.FileOf(file));
        }

        Copy(whole, file);

        void Copy(string from, string to)
        {
            using var read = _fileSystem.OpenRead(from);
            _fileSystem.WriteOnDisk(to, read.CopyTo, CancellationToken.None);
        }

        bool MayBeLookedAt(string path)
        {
            try
            {
                return _fileSystem.StandingOf(path) is not null;
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
            {
                return false;
            }
        }
    }

    /// <summary>
    /// Whether a text of <paramref name="characters"/> characters is one page of a call's answer, however its lines fall: a
    /// page gives a line its characters and one for its end, and each line but the last ends with a character of its own.
    /// </summary>
    /// <param name="characters">How many characters the text holds.</param>
    public static bool OnePage(long characters) => characters < Room;

    /// <summary>Whether <paramref name="text"/> is one page of a call's answer, however its lines fall (<see cref="OnePage(long)"/>).</summary>
    /// <param name="text">The text.</param>
    public static bool OnePage(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        return OnePage(text.Length);
    }

    /// <summary>Whether <paramref name="text"/> is one page of a call's answer, however its lines fall (<see cref="OnePage(long)"/>).</summary>
    /// <param name="text">The text.</param>
    public static bool OnePage(StringBuilder text)
    {
        ArgumentNullException.ThrowIfNull(text);

        return OnePage(text.Length);
    }

    /// <summary>
    /// The first page of the call <paramref name="id"/>'s answer, laid from <paramref name="bytes"/> - the bytes its file
    /// <paramref name="file"/> is to hold, in memory, an answer that keeps no blocks beside it - by the one lay of a
    /// result's pages <c>read_result</c> lays them from the file by (<see cref="LayAsync"/>), so the page it gives next
    /// goes on where this one ends: its header says how many pages the answer holds, how <c>read_result</c> gives the
    /// next (<see cref="AskOf"/>) and, to a step told paths, where the whole is (<see cref="KeptPlaces.WholeIn"/>). Null where
    /// the answer is one page, and is given whole.
    /// </summary>
    /// <param name="bytes">The answer as its file is to hold it: UTF-8, with no mark.</param>
    /// <param name="id">The call's id.</param>
    /// <param name="file">The call's file (<see cref="AgentCallRecords.ResultFile"/>).</param>
    /// <param name="places">How the step is told where the whole is.</param>
    public static string? FirstPageOf(byte[] bytes, string id, string file, KeptPlaces places)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        ArgumentNullException.ThrowIfNull(id);
        ArgumentException.ThrowIfNullOrWhiteSpace(file);
        ArgumentNullException.ThrowIfNull(places);

        Stream Held(string _) => new MemoryStream(bytes, writable: false);

        // Bytes in memory are read without waiting: each step of the lay and of the page is done when it returns.
        var kept = Done(LayAsync(Held, file, PagesLay.OfResult(id), blocks: null, CancellationToken.None));

        return kept.Marks.Count == 1
            ? null
            : Done(TextPages.PageAsync(Held, kept, 1, numbered: false, places.WholeIn(file), AskOf(id), CancellationToken.None)).Text;
    }

    /// <summary>
    /// The <paramref name="page"/> of the whole result kept for <paramref name="id"/>: a call's, a message of the agent's a
    /// compaction record named (kept by the compaction, <see cref="KeepMessage"/>, or - an earlier release's, which kept none
    /// - from the one read of the stored stream the first ask of a message not kept makes), the continuation record (<see cref="ContinuationId"/>), or a file the engine handed the conversation, by
    /// what is kept for its id (<see cref="Hand"/>) - from the pages kept where the file is the one they were laid on, laid
    /// again - and said so, where pages laid on the file as it was are kept - where it is not; null where no result is kept
    /// for the id. A handed file gone since is refused as there no more, never as one nothing is kept for.
    /// </summary>
    /// <param name="id">The id, as a call's client named it or a record gave it.</param>
    /// <param name="page">The page asked, from 1: one past what an int counts is past the last, said by its own number.</param>
    /// <param name="cancellationToken">Stops the read.</param>
    /// <exception cref="InvalidDataException">
    /// The result's file is a handed one there no more, or does not read as text, or no longer as it did when its pages were laid, or the system failed reading
    /// it, or its reader refused it in words of its own - each said as the file by what refused it, never in those words (<see cref="TextUnread.Of(Exception, string)"/>);
    /// or the message is not kept and the one read of the stored stream stopped at a whole line that is no event: the file,
    /// the line and why, in the one shape, for the one who says it to name the file as the step is told where a file is
    /// (<see cref="TextUnread"/>); or the message is not kept and the stream's reader refused the stream in words of its
    /// own - said as the stream refused by its reader, never in those words (<see cref="TextUnread.Of(Exception, string)"/>).
    /// </exception>
    public async Task<PageAnswer<TextEntry>?> ReadAsync(string id, long page, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(id);
        ArgumentOutOfRangeException.ThrowIfLessThan(page, 1);

        if (FileOf(id) is not { } file)
        {
            return null;
        }

        if (!Stands(file) && !KeptFromTheStream(id, file))
        {
            // A handed file's id keeps its path, so the file was there when it was handed and is gone since.
            return id.StartsWith(HandedPrefix, StringComparison.Ordinal) ? throw TextUnread.Gone(file).Refusal() : null;
        }

        return await ReadOfAsync(file, async () =>
        {
            var (kept, note) = await ResultLaidAsync(id, file, cancellationToken).ConfigureAwait(false);

            return await TextPages.PageAsync(_fileSystem.OpenRead, kept, page, numbered: false, note, Paging.AskAgain, cancellationToken).ConfigureAwait(false);
        }).ConfigureAwait(false);
    }

    /// <summary>Whether the result's <paramref name="file"/> is there; one that may not be looked at is raised as a file that does not read, as its read would be (<see cref="ReadOfAsync"/>), never said to be kept by nobody.</summary>
    private bool Stands(string file)
    {
        try
        {
            return _fileSystem.StandingOf(file) is not null;
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            throw TextUnread.Of(ex, file).Refusal(ex);
        }
    }

    /// <summary>
    /// What <paramref name="read"/> reads of <paramref name="file"/>, a result's: a reader's refusal in words of its own, and
    /// the system's of the file, may name any path, so each is raised as the result's file that does not read, by what refused
    /// it (<see cref="TextUnread.Of(Exception, string)"/>).
    /// </summary>
    private static async Task<T> ReadOfAsync<T>(string file, Func<Task<T>> read)
    {
        try
        {
            return await read().ConfigureAwait(false);
        }
        catch (Exception ex) when (TextUnread.Of(ex) is null && (ex is InvalidDataException || KnownCauses.FileFailure(ex)))
        {
            throw TextUnread.Of(ex, file).Refusal(ex);
        }
    }

    /// <summary>
    /// Whether the message of the agent's <paramref name="id"/> names (<see cref="StoredStream.MessageId"/>), not kept in
    /// <paramref name="file"/>, is kept there now from the conversation's stored stream: a message an earlier release's
    /// compaction gave by reference, which kept none - that release read it out of the stream at each first ask, and a
    /// conversation it compacted may still be going on. The stream is read once in the conversation's life, a line at a
    /// time, and every message of the agent's it holds kept then (<see cref="KeepMessage"/>, the one keeper) - which of them
    /// such a record names is told by nothing but its text - and the file saying so written
    /// (<see cref="StreamKeptFileName"/>), so every later ask, of a message or of an id no message has, reads its file alone
    /// or nothing; false at once where the id is not spelt as a message's. The read's outcome is kept whatever it is: where a
    /// whole line of the stream is no event, the messages before it are kept, and the file says the line reading stopped at
    /// and why; where the stream's reader refuses it in words of its own, the file says it was refused by its reader - so
    /// every later ask of a message not kept is told that from the file, the stream never read again.
    /// </summary>
    /// <exception cref="InvalidDataException">The message is not kept, and the stream's read stopped at a whole line that is no event: the stream, the line and why (<see cref="TextUnread"/>); or the stream's reader refused it in words of its own, said as the stream refused by its reader (<see cref="TextUnread.Of(Exception, string)"/>).</exception>
    private bool KeptFromTheStream(string id, string file)
    {
        if (!StoredStream.NamesAMessage(id))
        {
            return false;
        }

        var read = Path.Combine(_stepDirectory, AgentCallRecords.ToolResultsDirectoryName, StreamKeptFileName);
        var stream = Path.Combine(_stepDirectory, StoredStream.FileName);
        TextUnread? stopped;

        lock (_streamRead)
        {
            stopped = _fileSystem.IsFileOrUnlooked(read) ? StoppedAt(stream, read) : Swept(stream, read);
        }

        return Stands(file) || (stopped is null ? false : throw stopped.Refusal());
    }

    /// <summary>
    /// Reads the stored stream at <paramref name="stream"/> once, keeping every message of the agent's it holds
    /// (<see cref="KeepMessage"/>) a line at a time, then writes <paramref name="read"/> saying what the read came to: empty
    /// where it read the stream whole; where a whole line is no event, the messages before it kept, the line it stopped at
    /// and why; where the stream's reader refused it in words of its own, no line and why - refused by its reader, never in
    /// its words (<see cref="TextUnread.Of(Exception, string)"/>) - (<see cref="StoppedAt"/> reads each back). What it
    /// stopped at, null where it read the stream whole.
    /// </summary>
    /// <exception cref="StoreWriteFailure">A message, or what the read came to, could not be kept: what asked for the read is cut there.</exception>
    private TextUnread? Swept(string stream, string read)
    {
        TextUnread? stopped = null;

        try
        {
            foreach (var text in StoredStream.MessagesOf(_fileSystem, _stepDirectory))
            {
                Kept(() => _ = KeepMessage(text));
            }
        }
        catch (InvalidDataException ex) when (TextUnread.Of(ex) is { Line: not null } at && string.Equals(at.File, stream, StringComparison.Ordinal))
        {
            stopped = at;
        }
        catch (InvalidDataException ex) when (TextUnread.Of(ex) is null)
        {
            // A reader's refusal in words of its own, which may name any path, is the stream refused by its reader: kept
            // as the read's outcome, as a line that is no event is.
            stopped = TextUnread.Of(ex, stream);
        }

        Kept(() =>
        {
            _fileSystem.CreateDirectory(Path.GetDirectoryName(read)!);
            _fileSystem.WriteAllTextAtomic(
                read,
                stopped is null ? string.Empty : $"{stopped.Line?.ToString(System.Globalization.CultureInfo.InvariantCulture)}\n{stopped.Why}",
                CancellationToken.None);
        });
        return stopped;

        // What fails here failed writing, and the ask that swept says so: never that the stream failed to be read.
        static void Kept(Action write)
        {
            try
            {
                write();
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
            {
                throw new StoreWriteFailure(ex, "keeping the messages of the stored stream");
            }
        }
    }

    /// <summary>
    /// Where the one read of the stored stream at <paramref name="stream"/> stopped, as <paramref name="read"/> - written by
    /// <see cref="Swept"/> - says: null where it read the stream whole (the file empty); else the line it stopped at, its
    /// first line - empty where the stream's reader refused it, at no line - and why, the rest.
    /// </summary>
    private TextUnread? StoppedAt(string stream, string read)
    {
        var said = _fileSystem.ReadAllText(read);

        if (said.Length == 0)
        {
            return null;
        }

        var end = said.IndexOf('\n', StringComparison.Ordinal);

        return end == 0 ? new TextUnread(stream, Line: null, said[1..])
            : end > 0 && long.TryParse(said.AsSpan(0, end), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var line)
                ? new TextUnread(stream, line, said[(end + 1)..])
                : new TextUnread(read, Line: 1, "says no line the stored stream's read stopped at");
    }

    /// <summary>
    /// The first page of the call <paramref name="id"/>'s answer, from the file that holds it whole already - a command's
    /// log, an answer written there a line at a time (<see cref="ResultLines"/>) - as the call's own answer gives it: its
    /// header saying how <c>read_result</c> gives the next page and, to a step told paths, where the whole is; the page
    /// whole, with no header, where the file is one page.
    /// </summary>
    /// <param name="id">The call's id.</param>
    /// <param name="places">How the step is told where the whole is.</param>
    /// <param name="cancellationToken">Stops the read.</param>
    /// <exception cref="InvalidDataException">The file does not read as text.</exception>
    public Task<string> FirstPageAsync(string id, KeptPlaces places, CancellationToken cancellationToken) => PageAsync(id, 1, places, cancellationToken);

    /// <summary>
    /// The <paramref name="page"/> of the call <paramref name="id"/>'s answer, from the file that holds it whole already, as
    /// the first page is given (<see cref="FirstPageAsync"/>): its header saying how <c>read_result</c> gives the next page and,
    /// to a step told paths, where the whole is; the page whole, with no header, where the file is one page.
    /// </summary>
    /// <param name="id">The call's id.</param>
    /// <param name="page">The page, from 1.</param>
    /// <param name="places">How the step is told where the whole is.</param>
    /// <param name="cancellationToken">Stops the read.</param>
    /// <exception cref="InvalidDataException">The file does not read as text, or the system failed reading it, said as <see cref="ReadAsync"/> says it.</exception>
    public async Task<string> PageAsync(string id, long page, KeptPlaces places, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(id);
        ArgumentOutOfRangeException.ThrowIfLessThan(page, 1);
        ArgumentNullException.ThrowIfNull(places);

        var file = KeptFileOf(id);

        return await ReadOfAsync(file, async () =>
        {
            var (kept, note) = await ResultLaidAsync(id, file, cancellationToken).ConfigureAwait(false);

            return await PageOfAsync(id, file, kept, note, page, places, _fileSystem.OpenRead, cancellationToken).ConfigureAwait(false);
        }).ConfigureAwait(false);
    }

    /// <summary>
    /// The <paramref name="page"/> of the call <paramref name="id"/>'s answer from its pages as <paramref name="kept"/> laid
    /// them - the continuation record's, as its one writer laid them after its write (<see cref="RecordLaidAsync"/>) - as
    /// <see cref="PageAsync(string, long, KeptPlaces, CancellationToken)"/> gives it: that page read alone.
    /// </summary>
    /// <param name="id">The call's id.</param>
    /// <param name="kept">The pages of its file, as they were laid.</param>
    /// <param name="page">The page, from 1.</param>
    /// <param name="places">How the step is told where the whole is.</param>
    /// <param name="cancellationToken">Stops the read.</param>
    /// <exception cref="InvalidDataException">The file does not read as it did when its pages were laid.</exception>
    internal Task<string> PageAsync(string id, TextPagesKept kept, long page, KeptPlaces places, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(id);
        ArgumentNullException.ThrowIfNull(kept);
        ArgumentOutOfRangeException.ThrowIfLessThan(page, 1);
        ArgumentNullException.ThrowIfNull(places);

        return PageOfAsync(id, KeptFileOf(id), kept, note: null, page, places, _fileSystem.OpenRead, cancellationToken);
    }

    /// <summary>
    /// The pages of the continuation record in <paramref name="stepDirectory"/> (<see cref="ContinuationId"/>) as its one writer
    /// lays them after each write, kept in the log beside it (<see cref="TextPagesFreshness.KeepBeside"/>): on from where the
    /// last page of <paramref name="laid"/> begins, over the bytes after it alone, where those are its pages as it stood at or
    /// before the append - a line of the marks of the pages laid on appended to the log where they are its last line's; from its
    /// start where <paramref name="laid"/> is null - a record written whole, or one no pages kept stand for - the log made anew
    /// - so <c>read_result</c> finds them standing with one page read, never laying the record whole again, and each write adds
    /// to the log the marks of its own pages alone.
    /// </summary>
    /// <param name="fileSystem">The file system the record is read and its pages written through.</param>
    /// <param name="stepDirectory">The step's directory, its results kept there.</param>
    /// <param name="laid">The record's pages as they stood before the append, and whether they are the log's last line's; null to lay it from its start.</param>
    /// <param name="clock">Times a wait for another open's hold on the log.</param>
    /// <param name="cancellationToken">Stops the read, and is the stop of the work the record is written for.</param>
    /// <exception cref="InvalidDataException">The record does not read as text.</exception>
    internal static async Task<TextPagesKept> RecordLaidAsync(IFileSystem fileSystem, string stepDirectory, TextPagesBeside? laid, TimeProvider clock, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentNullException.ThrowIfNull(stepDirectory);
        ArgumentNullException.ThrowIfNull(clock);

        var pages = await LayAppendedAsync(
            fileSystem.OpenRead,
            AgentCallRecords.ResultFile(stepDirectory, ContinuationId),
            laid?.Pages,
            PagesLay.OfResult(ContinuationId),
            cancellationToken).ConfigureAwait(false);

        TextPagesFreshness.KeepBeside(
            fileSystem,
            pages,
            laid is { Last: true } after ? after.Pages : null,
            log => AppendLog.OpenOnceFree(fileSystem, log, Waits.Told, clock, cancellationToken),
            cancellationToken);
        return pages;
    }

    /// <summary>
    /// The pages of the continuation record in <paramref name="stepDirectory"/> its writer kept in the log beside it, where
    /// they stand for it up to the bytes they were laid on, at most <paramref name="length"/>
    /// (<see cref="TextPagesFreshness.KeptBesideAsync"/>); null where none stand.
    /// </summary>
    /// <param name="fileSystem">The file system the record and its pages are read through.</param>
    /// <param name="stepDirectory">The step's directory, its results kept there.</param>
    /// <param name="length">How many bytes the record holds.</param>
    /// <param name="cancellationToken">Stops the read.</param>
    internal static Task<TextPagesBeside?> RecordKeptAsync(IFileSystem fileSystem, string stepDirectory, long length, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(stepDirectory);

        return TextPagesFreshness.KeptBesideAsync(fileSystem, AgentCallRecords.ResultFile(stepDirectory, ContinuationId), PageKey.OfCall(ContinuationId), length, cancellationToken);
    }

    /// <summary>
    /// The <paramref name="page"/> of the answer kept for <paramref name="id"/> in <paramref name="file"/>, from
    /// <paramref name="kept"/>, its header saying how <c>read_result</c> gives the next page, where the whole is to a step
    /// told paths (<see cref="KeptPlaces.WholeIn"/>), and <paramref name="note"/> before it where one is said - the file read
    /// through <paramref name="open"/>.
    /// </summary>
    private static async Task<string> PageOfAsync(string id, string file, TextPagesKept kept, string? note, long page, KeptPlaces places, Func<string, Stream> open, CancellationToken cancellationToken)
    {
        var whole = kept.Marks.Count == 1 ? null : places.WholeIn(file);
        var said = whole is null ? note : note is null ? whole : $"{note} · {whole}";

        return (await TextPages.PageAsync(open, kept, page, numbered: false, said, AskOf(id), cancellationToken).ConfigureAwait(false)).Text;
    }

    /// <summary>
    /// The first page of the result kept for <paramref name="id"/> in <paramref name="file"/> - a copy of a call's whole result
    /// handed the conversation, replayed into its record (<see cref="HandedPlaces.Replayed"/>) - as a call's own answer gives
    /// it: laid from the file by the one place a result's pages are laid (<see cref="ResultLaidAsync(string, string, CancellationToken)"/>), with the blocks
    /// kept beside it, its pages kept under the id's key so <c>read_result</c>'s next page goes on where this one ends, and
    /// read in place - a block of the file at a time, each read done as it returns - so a record written under its keeper's
    /// hold lays it there, holding a page of it in memory, never the whole. Null where the file is one page.
    /// </summary>
    /// <param name="id">The id the conversation's <c>read_result</c> reads the file by.</param>
    /// <param name="file">The file, absolute.</param>
    /// <param name="places">How the step is told where the whole is.</param>
    /// <exception cref="InvalidDataException">The file does not read as text.</exception>
    internal string? FirstPageInPlace(string id, string file, KeptPlaces places)
    {
        ArgumentNullException.ThrowIfNull(id);
        ArgumentException.ThrowIfNullOrWhiteSpace(file);
        ArgumentNullException.ThrowIfNull(places);

        var (kept, note) = Done(ResultLaidAsync(id, file, InPlace, CancellationToken.None));

        return kept.Marks.Count == 1 ? null : Done(PageOfAsync(id, file, kept, note, 1, places, InPlace, CancellationToken.None));
    }

    /// <summary>The file at <paramref name="file"/> opened to read in place: each read done as it returns (<see cref="InPlaceReads"/>).</summary>
    private Stream InPlace(string file) => new InPlaceReads(_fileSystem.OpenRead(file));

    /// <summary>
    /// The pages of the whole result kept for <paramref name="id"/> in <paramref name="file"/> - the file
    /// <see cref="FileOf"/> resolves the id to - as every page of it is given from them, the one place a result's pages are
    /// laid: its first in the call's own answer, a copy's first page a record replays (<see cref="FirstPageInPlace"/>), and each
    /// <c>read_result</c> asks: laid from the file as
    /// <see cref="LaidAsync"/> lays a text, under the id's key (<see cref="PageKey.OfCall"/>), not numbered, with the blocks
    /// its writer kept beside it where it kept any (<see cref="TextBlocks"/>), so a page that begins inside one - among a
    /// declaration's hits - gives its head again first, and the page <c>read_result</c> gives after a call's first page goes
    /// on where that page ended.
    /// </summary>
    /// <param name="id">The id, as a call's client named it or a record gave it.</param>
    /// <param name="file">The file the id is kept in (<see cref="FileOf"/>).</param>
    /// <param name="cancellationToken">Stops the read.</param>
    /// <exception cref="InvalidDataException">The result's file does not read as text.</exception>
    internal Task<(TextPagesKept Kept, string? Note)> ResultLaidAsync(string id, string file, CancellationToken cancellationToken)
        => ResultLaidAsync(id, file, _fileSystem.OpenRead, cancellationToken);

    /// <summary>The pages of the whole result kept for <paramref name="id"/> in <paramref name="file"/>, as <see cref="ResultLaidAsync(string, string, CancellationToken)"/> lays them, the file read through <paramref name="open"/>.</summary>
    private Task<(TextPagesKept Kept, string? Note)> ResultLaidAsync(string id, string file, Func<string, Stream> open, CancellationToken cancellationToken)
        => LaidAsync(file, PagesLay.OfResult(id), open, blocked: true, KeptBeside(id), cancellationToken);

    /// <summary>The file the result kept for <paramref name="id"/> is in (<see cref="FileOf"/>), which a call's answer or the continuation record names.</summary>
    /// <exception cref="InvalidOperationException">The id is a handed file's whose path is kept nowhere: no answer names one.</exception>
    private string KeptFileOf(string id)
        => FileOf(id) ?? throw new InvalidOperationException(NoneKept(id));

    /// <summary>
    /// Whether the pages of <paramref name="id"/>'s result are kept in a log beside it - the continuation record's alone,
    /// laid on from its last page as each answer appends a part (<see cref="TextPagesFreshness.KeptBesideAsync"/>); every
    /// other result is laid by its own bytes, a log planted beside it never read.
    /// </summary>
    private static bool KeptBeside(string id) => string.Equals(id, ContinuationId, StringComparison.Ordinal);

    /// <summary>
    /// The pages of the text at <paramref name="file"/> kept for <paramref name="lay"/>'s key: those kept where the file stands as
    /// it did when they were last laid and they are still kept; else, of the continuation record alone
    /// (<paramref name="keptBeside"/>), those its one writer kept in the log beside it, where they stand for it (<see cref="TextPagesFreshness.KeptBesideAsync"/>: its last page read alone),
    /// laid on from their last page over what the record gained after them alone where it grew since; else laid again in one
    /// pass - which hashes it - and, where
    /// pages laid on the same bytes are kept (a resumed conversation's), those; else the new ones, kept, and said why: the
    /// text changed since pages of it were laid (<see cref="TextPages.Relaid"/>), or they could not be kept
    /// (<see cref="TextPages.Unkept"/>). What the page given from them says after its counts, null where nothing is said.
    /// </summary>
    /// <param name="file">The text's file, absolute.</param>
    /// <param name="lay">How its pages are laid: the ask they are kept for, how they name it, whether its lines are numbered.</param>
    /// <param name="open">Opens the file to read: a reader that decides where an open file stands opens it so.</param>
    /// <param name="blocked">
    /// Whether the text is laid with the blocks its writer kept beside it, where it kept any (<see cref="TextBlocks"/>): a
    /// call's result is; a file viewed never is, whatever is beside it.
    /// </param>
    /// <param name="keptBeside">
    /// Whether the text is the continuation record, whose one writer keeps its pages in the log beside it
    /// (<see cref="TextPagesFreshness.KeptBesideAsync"/>): every other text - another call's result, a file viewed, beside
    /// which an agent may write what it likes - is laid by its own bytes alone, whatever file stands beside it.
    /// </param>
    /// <param name="cancellationToken">Stops the read.</param>
    /// <exception cref="InvalidDataException">The file does not read as text.</exception>
    internal async Task<(TextPagesKept Kept, string? Note)> LaidAsync(string file, PagesLay lay, Func<string, Stream> open, bool blocked, bool keptBeside, CancellationToken cancellationToken)
    {
        var key = lay.Key;
        var standing = _fileSystem.StandingOf(file);

        if (standing is not null
            && _laid.TryGetValue(key, out var laid)
            && laid.Standing == standing
            && (laid.Beside ?? (_pages.Find(key, laid.Digest) is { Kept: { } stood } && stood.Path == file ? stood : null)) is { } held)
        {
            return (held, null);
        }

        // The pages the one writer of an append-only record - the continuation record - kept in the log beside it, where they
        // stand for it: its last page read alone, never the record whole, at the first ask of each change of it - laid on from
        // that page over what the record gained after them alone, where an end of the process took the line of its last write.
        if (keptBeside && standing is not null && await TextPagesFreshness.KeptBesideAsync(_fileSystem, file, key, standing.Length, cancellationToken).ConfigureAwait(false) is { } beside)
        {
            var on = beside.Pages.Appended == standing.Length
                ? beside.Pages
                : await LayAppendedAsync(open, file, beside.Pages, lay, cancellationToken).ConfigureAwait(false);

            _laid[key] = new Laid(standing, on.Digest, on);
            return (on, null);
        }

        // Laid again, which reads the file once - its blocks with it, where it is laid with them: pages kept on the same
        // bytes - by a resumed conversation - are the pages its earlier ones were given from, and pages kept on other bytes
        // say the text changed.
        TextPagesKept fresh;

        using (var blocks = blocked ? TextBlocks.Read(_fileSystem, file) : null)
        {
            fresh = await LayAsync(open, file, lay, blocks, cancellationToken).ConfigureAwait(false);
        }

        var found = _pages.Find(key, fresh.Digest);
        TextPagesKept kept;
        string? note = null;

        if (found.Kept is { } same && same.Path == file)
        {
            kept = same;
        }
        else
        {
            // Kept for a resume; where the disk refuses it, the page that laid them says so, and they are held here.
            kept = fresh;
            note = found.Moved ? TextPages.Relaid : null;

            if (_pages.Keep(fresh) is { } unkept)
            {
                note = note is null ? TextPages.Unkept(unkept) : $"{note} · {TextPages.Unkept(unkept)}";
            }
        }

        if (standing is not null)
        {
            _laid[key] = new Laid(standing, fresh.Digest);
        }

        return (kept, note);
    }

    /// <summary>
    /// The file the result kept for <paramref name="id"/> is in: a handed file's, by what is kept for its id
    /// (<see cref="Hand"/>), null where nothing is; else the call's, or the record's, among the results.
    /// </summary>
    private string? FileOf(string id)
    {
        if (!id.StartsWith(HandedPrefix, StringComparison.Ordinal))
        {
            return AgentCallRecords.ResultFile(_stepDirectory, id);
        }

        var kept = HandedFile(_stepDirectory, id);

        return _fileSystem.IsFileOrUnlooked(kept) ? Path.GetFullPath(Path.Combine(_stepDirectory, _fileSystem.ReadAllText(kept))) : null;
    }

    /// <summary>Where the path of the handed file <paramref name="id"/> names is kept among the results (<see cref="Hand"/>).</summary>
    private static string HandedFile(string stepDirectory, string id)
        => Path.Combine(stepDirectory, AgentCallRecords.ToolResultsDirectoryName, PageKey.OfCall(id) + HandedExtension);

    /// <summary>How the pages of the result kept for <paramref name="id"/> name what was asked, for a page past the last to say.</summary>
    private static string Asked(string id) => $"{AgentTools.ReadResult} {ReportText.Printable(id)}";

    /// <summary>
    /// The one lay of a text's pages for the conversation (<see cref="TextPages.LayAsync(Func{string, Stream}, string, string, string, int, bool, TextBlocks?, CancellationToken)"/>):
    /// under <paramref name="lay"/>'s key, naming what it says was asked, numbered as it says, at the room of a tool's answer
    /// (<see cref="Room"/>) - a result's from its file, an answer's in memory, a file viewed alike.
    /// </summary>
    private static Task<TextPagesKept> LayAsync(Func<string, Stream> open, string file, PagesLay lay, TextBlocks? blocks, CancellationToken cancellationToken)
        => TextPages.LayAsync(open, file, lay.Key, lay.Asked, Room, lay.Numbered, blocks, cancellationToken);

    /// <summary>The one lay of an append-only text's pages on from <paramref name="laid"/>, over what it gained after them alone (<see cref="TextPages.LayAppendedAsync"/>), as <see cref="LayAsync"/> lays them.</summary>
    private static Task<TextPagesKept> LayAppendedAsync(Func<string, Stream> open, string file, TextPagesKept? laid, PagesLay lay, CancellationToken cancellationToken)
        => TextPages.LayAppendedAsync(open, file, laid, lay.Key, lay.Asked, Room, cancellationToken);

    /// <summary>
    /// How a text's pages are laid for the conversation (<see cref="LayAsync"/>): the ask they are kept for
    /// (<see cref="PageKey"/>), how they name what was asked, for a page past the last to say, and whether each line is
    /// numbered, as a file viewed numbers its lines.
    /// </summary>
    /// <param name="Key">The ask the pages are kept for.</param>
    /// <param name="Asked">How the pages name what was asked.</param>
    /// <param name="Numbered">Whether each line is numbered.</param>
    internal readonly record struct PagesLay(string Key, string Asked, bool Numbered)
    {
        /// <summary>How the pages of the result kept for <paramref name="id"/> are laid: under the call's key, naming <c>read_result</c> and the id, not numbered.</summary>
        /// <param name="id">The id.</param>
        public static PagesLay OfResult(string id) => new(PageKey.OfCall(id), KeptResults.Asked(id), Numbered: false);
    }

    /// <summary>A task over bytes in memory, which is done when it returns: what it gave.</summary>
    private static T Done<T>(Task<T> task)
        => task.IsCompleted
            ? task.GetAwaiter().GetResult()
            : throw new InvalidOperationException("a text held in memory is read without waiting, and its read waited");

    /// <summary>
    /// How a result's file stood when its pages were laid, and the digest of the bytes they were laid on; or, for an
    /// append-only record whose writer kept its pages beside it, those pages, found standing for it as it stood.
    /// </summary>
    private sealed record Laid(FileStanding Standing, string Digest, TextPagesKept? Beside = null);
}
