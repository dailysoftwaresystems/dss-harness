using DssHarness.Core.FileSystem;
using DssHarness.Core.Json;
using DssHarness.Core.Output;
using DssHarness.Core.Pages;

namespace DssHarness.Core.Results;

/// <summary>
/// A handed digest kept whole - the one owner of how it is written and read: its document (<see cref="ResultDigest.Document"/>)
/// in the file named for the place that keeps it with <see cref="Extension"/> after it, so the digest a model is handed the
/// root of is one read away, item by item (<see cref="ResultDigest.Item"/>), written and read by the one writer and the
/// one reader of the document, never a second form of it.
/// </summary>
public static class DigestKept
{
    /// <summary>What follows the name of the place a digest is kept by in the name of the file it is kept in.</summary>
    public const string Extension = ".digest.json";

    /// <summary>The file the digest kept by <paramref name="place"/> is kept in, beside it.</summary>
    /// <param name="place">The file the digest is kept beside.</param>
    public static string FileOf(string place)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(place);

        return place + Extension;
    }

    /// <summary>
    /// Keeps <paramref name="digest"/> whole beside <paramref name="place"/>, written over what was kept there before - an
    /// earlier call's, of a log written again.
    /// </summary>
    /// <param name="fileSystem">The file system it is kept through.</param>
    /// <param name="place">The file it is kept beside.</param>
    /// <param name="digest">The digest.</param>
    public static void Keep(IFileSystem fileSystem, string place, ResultDigest digest)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentNullException.ThrowIfNull(digest);

        fileSystem.WriteAllTextAtomic(FileOf(place), digest.Document().ToJsonString(Agents.AgentEnvelope.Written), CancellationToken.None);
    }

    /// <summary>The digest kept beside <paramref name="place"/>, read as its document is written (<see cref="ResultDigest.Read"/>); null where none is kept there.</summary>
    /// <param name="fileSystem">The file system it is read through.</param>
    /// <param name="place">The file it is kept beside.</param>
    /// <exception cref="System.Text.Json.JsonException">The file holds no digest's document.</exception>
    public static ResultDigest? Read(IFileSystem fileSystem, string place)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);

        var file = FileOf(place);

        return fileSystem.IsFileOrUnlooked(file) ? ResultDigest.Read(JsonDepth.ParseNode(fileSystem.ReadAllText(file))) : null;
    }

    /// <summary>
    /// Why what holds a digest kept whole - its own file, a step's ledger - does not read, as a conversation is told it: what
    /// failed the read (<see cref="KeptAnswers.FailureSaid"/>), or what is wrong with the document it holds, never the
    /// system's words, which name a path.
    /// </summary>
    /// <param name="failed">What reading it raised: a file failure, or the document's refusal.</param>
    public static string WhyUnread(Exception failed)
    {
        ArgumentNullException.ThrowIfNull(failed);

        return KnownCauses.FileFailure(failed) ? KeptAnswers.FailureSaid(failed, "reading it") : ReportText.Printable(failed.Message).TrimEnd('.');
    }

    /// <summary>
    /// Hands <paramref name="line"/> each line of <paramref name="log"/> from <paramref name="from"/> to <paramref name="to"/>,
    /// from 1, numbered as the log numbers them, read as a text's pages read it - its lines ended by the one rule of them, its
    /// characters decoded strictly by the one streamed reading of a text (<see cref="TextPages.TextSource"/>) - so a line an
    /// item gives is the line a page of the log gives, and a log the pages refuse is refused here in the same words. Read a
    /// line at a time, whatever its length, and never past the last asked: work linear in the text up to it, never the whole log.
    /// </summary>
    /// <param name="fileSystem">The file system the log is read through.</param>
    /// <param name="log">The log.</param>
    /// <param name="from">The first line handed, from 1.</param>
    /// <param name="to">The last line handed.</param>
    /// <param name="line">What is handed each line, by its number.</param>
    /// <param name="cancellationToken">Stops the read.</param>
    /// <returns>The last line read: <paramref name="to"/>, or the log's last where it ends before.</returns>
    /// <exception cref="InvalidDataException">The log, as far as it was read, is no text a page gives, or the system failed reading it (<see cref="TextUnread"/>).</exception>
    public static async Task<long> SpanAsync(IFileSystem fileSystem, string log, long from, long to, Func<long, string, ValueTask> line, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentNullException.ThrowIfNull(line);

        await using var stream = await ReadAsync(log, () => Task.FromResult(fileSystem.OpenRead(log))).ConfigureAwait(false);
        var text = await ReadAsync(log, () => TextPages.TextSource.OpenAsync(stream, log, hash: null, cancellationToken)).ConfigureAwait(false);
        var at = 0L;

        // An empty text is one empty line, as a page of it is.
        while (at < to && (at == 0 || !await ReadAsync(log, () => text.AtEndAsync(cancellationToken)).ConfigureAwait(false)))
        {
            Work.Step();
            at++;

            var read = await ReadAsync(log, () => LineAsync(text, kept: at >= from, cancellationToken)).ConfigureAwait(false);

            if (at >= from)
            {
                await line(at, read).ConfigureAwait(false);
            }
        }

        return at;
    }

    /// <summary>
    /// What <paramref name="read"/> reads of <paramref name="log"/>: a failure of the system's reading it, and a refusal of its
    /// reader's, told as the log that does not read (<see cref="TextUnread.Of(Exception, string)"/>) - so a failure of whoever
    /// is handed its lines is never said as the log's.
    /// </summary>
    private static async Task<T> ReadAsync<T>(string log, Func<Task<T>> read)
    {
        try
        {
            return await read().ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is InvalidDataException || KnownCauses.FileFailure(ex))
        {
            throw TextUnread.Of(ex, log).Refusal(ex);
        }
    }

    /// <summary>
    /// The next line of <paramref name="text"/>, without its ending, consumed with it - a piece at a time, however long it is;
    /// empty where it is not <paramref name="kept"/>, none of its characters held past their piece.
    /// </summary>
    private static async Task<string> LineAsync(TextPages.TextSource text, bool kept, CancellationToken cancellationToken)
    {
        var line = new System.Text.StringBuilder();

        while (true)
        {
            var (characters, ends) = await text.LineAheadAsync(TextPages.TextSource.Block, cancellationToken).ConfigureAwait(false);

            if (kept)
            {
                line.Append(text.Peek(characters));
            }

            if (ends)
            {
                await text.ConsumeLineAsync(characters, cancellationToken).ConfigureAwait(false);
                return line.ToString();
            }

            text.Consume(characters);
        }
    }
}

/// <summary>A red entry's digest whole, as the step that made the entry kept it, or why it is not read: one of the two, and never neither (<see cref="Of"/>, <see cref="Unread"/>).</summary>
public sealed record DigestFound
{
    private DigestFound(ResultDigest? digest, string? why) => (Digest, Why) = (digest, why);

    /// <summary>The digest; null where it is not read.</summary>
    public ResultDigest? Digest { get; }

    /// <summary>Why it is not read, as a clause naming no path; null where it is.</summary>
    public string? Why { get; }

    /// <summary><paramref name="digest"/>, read.</summary>
    /// <param name="digest">The digest.</param>
    public static DigestFound Of(ResultDigest digest)
    {
        ArgumentNullException.ThrowIfNull(digest);

        return new(digest, null);
    }

    /// <summary>None read, and why.</summary>
    /// <param name="why">Why, as a clause naming no path.</param>
    public static DigestFound Unread(string why)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(why);

        return new(null, why);
    }
}

/// <summary>
/// What a leg step's ledger holds of what each leg's phase printed - its digest, its last lines - by their legs' names
/// (<see cref="Held"/>), or why the ledger gives none (<see cref="Unread"/>).
/// </summary>
internal sealed class LedgerDigests
{
    private readonly IReadOnlyDictionary<string, (ResultDigest? Digest, IReadOnlyList<string> Lines)>? _held;
    private readonly string? _unread;

    private LedgerDigests(IReadOnlyDictionary<string, (ResultDigest? Digest, IReadOnlyList<string> Lines)>? held, string? unread) => (_held, _unread) = (held, unread);

    /// <summary>A ledger that was read, holding <paramref name="legs"/>.</summary>
    /// <param name="legs">What it holds of each leg: its digest where it has one, and the last lines its phase printed.</param>
    public static LedgerDigests Held(IReadOnlyDictionary<string, (ResultDigest? Digest, IReadOnlyList<string> Lines)> legs) => new(legs, null);

    /// <summary>A ledger that gives nothing, and why.</summary>
    /// <param name="why">Why, as a clause naming no path.</param>
    public static LedgerDigests Unread(string why) => new(null, why);

    /// <summary>
    /// The digest of <paramref name="leg"/>, or why there is none - the ledger's own reason, else that it holds none of the leg
    /// - and the last lines the leg's phase printed, whether it was digested or not; null where the ledger gives nothing of it.
    /// </summary>
    /// <param name="leg">The leg's name.</param>
    public (DigestFound Found, IReadOnlyList<string>? Lines) Of(string leg)
        => _held is null ? (DigestFound.Unread(_unread!), null)
            : _held.TryGetValue(leg, out var found) ? (found.Digest is { } digest ? DigestFound.Of(digest) : DigestFound.Unread(NoDigest), found.Lines)
            : (DigestFound.Unread(NoDigest), null);

    /// <summary>Why there is no digest of a leg the ledger digested nothing of, or does not hold.</summary>
    private const string NoDigest = "its step's ledger holds no digest of it";
}
