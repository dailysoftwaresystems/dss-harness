using System.Collections.Immutable;
using System.Globalization;
using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Results;

namespace DssHarness.Core.Pages;

/// <summary>
/// How a store of kept answers tells whether what it kept still answers: the ask it is kept for, what is wrong with it for
/// this build and this store, and the state of what it was computed on - which an answer asked under another state is not
/// given from.
/// </summary>
/// <typeparam name="TKept">The kept form.</typeparam>
public interface IKeptFreshness<in TKept>
{
    /// <summary>The ask <paramref name="kept"/> is kept for: its key, as <see cref="PageKey"/> spells it; a file of another ask never answers.</summary>
    /// <param name="kept">The kept form.</param>
    string KeyOf(TKept kept);

    /// <summary>
    /// What is wrong with <paramref name="kept"/>: a shape this build does not read, or rules the store does not read
    /// under; <see langword="null"/> where nothing is.
    /// </summary>
    /// <param name="kept">The kept form.</param>
    string? Problem(TKept kept);

    /// <summary>The state <paramref name="kept"/> was computed on, compared with the state an answer is asked under.</summary>
    /// <param name="kept">The kept form.</param>
    string StateOf(TKept kept);
}

/// <summary>
/// What a store found kept for an ask under the state asked of: the result, or why none reads - null for both where none
/// was kept - and whether one that reads was kept under another state.
/// </summary>
/// <typeparam name="TKept">The kept form.</typeparam>
/// <param name="Kept">The result kept under the state asked of; null where none reads under it.</param>
/// <param name="Why">Why what was kept does not read, where something was kept and none reads at all; null otherwise.</param>
public sealed record KeptFind<TKept>(TKept? Kept, string? Why)
    where TKept : class
{
    /// <summary>Nothing kept.</summary>
    public static KeptFind<TKept> None { get; } = new(null, null);

    /// <summary>
    /// Whether no result reads under the state asked of while one of the same ask reads under another: what the answer is
    /// computed on moved since page 1 was counted.
    /// </summary>
    public bool Moved { get; init; }
}

/// <summary>What every store of kept answers shares: the name of a kept file, and how a conversation's are put away.</summary>
public static class KeptAnswers
{
    /// <summary>What a kept file is named by: the ask's key, then this - its one JSON line, compressed.</summary>
    public const string Extension = ".json.gz";

    /// <summary>
    /// Puts away the directory of kept answers <paramref name="directory"/> whole: what a conversation leaves as it ends,
    /// so no page of it is asked again. Why it could not be, or null where it was - or was never made.
    /// </summary>
    /// <param name="directory">The directory, absolute.</param>
    /// <param name="fileSystem">The file system it is removed through.</param>
    public static string? PutAway(string directory, IFileSystem fileSystem)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        ArgumentNullException.ThrowIfNull(fileSystem);

        try
        {
            fileSystem.DeleteDirectory(directory);
            return null;
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return ex.Message.TrimEnd('.');
        }
    }

    /// <summary>
    /// Why a store's own file could not be read or written, as the page an agent is given says it: what failed it - the
    /// system denied it, the file system failed it with the code it failed with, or the system aborted it (a cancellation no
    /// stop made, read as whose it is: <see cref="KnownCauses.Stop"/>) - never the system's
    /// own words, which name the file's path, a place of the conversation's records an agent may not open and never reads:
    /// so no page, and no continuation record a page is replayed into, tells an agent a path through a store's failure. A
    /// write whose writer said it so already (<see cref="StoreWriteFailure"/>) is said as it said it: a read that had to
    /// write first failed writing.
    /// </summary>
    /// <param name="failure">The file failure caught (<see cref="KnownCauses.FileFailure"/>).</param>
    /// <param name="doing">What was done, as a clause that begins with a verb's <c>-ing</c> form: <c>writing the file they are kept in</c>.</param>
    public static string FailureSaid(Exception failure, string doing)
    {
        ArgumentNullException.ThrowIfNull(failure);
        ArgumentException.ThrowIfNullOrWhiteSpace(doing);

        return failure switch
        {
            StoreWriteFailure written => written.Message,
            UnauthorizedAccessException => $"the system denied {doing}",
            OperationCanceledException when !KnownCauses.Stop(failure) => $"the system aborted {doing}",
            _ => string.Create(CultureInfo.InvariantCulture, $"the file system failed {doing} (code 0x{failure.HResult:X8})"),
        };
    }

    /// <summary>
    /// The contract <typeparamref name="TKept"/> is written and read with under <paramref name="options"/>: the options made
    /// read-only first, their default resolver filled in where none is set, as the serializer itself does on their first
    /// use - without which the options give no contract at all before something has been serialized with them.
    /// </summary>
    /// <typeparam name="TKept">The kept form.</typeparam>
    /// <param name="options">The options its files are written with.</param>
    public static JsonTypeInfo<TKept> Contract<TKept>(JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        options.MakeReadOnly(populateMissingResolver: true);
        return (JsonTypeInfo<TKept>)options.GetTypeInfo(typeof(TKept));
    }
}

/// <summary>
/// The answers a conversation keeps, one file an ask, in a directory of the conversation's records: the page that computes
/// a result of more than one page keeps it, and a later page of the same ask - in the same process, or a conversation
/// resumed over the same directory - reads what was kept, so it is a page of that one result. A conversation that goes on
/// with earlier work reads too what the directories of that work kept, the work it went on from nearest first, where its
/// own holds nothing under the state asked of, and keeps what it reads there as its own; the visits of one thread of that
/// work read once for all of them as it goes on, found by ask and state (<see cref="KeptEarlier{TKept}"/>).
/// </summary>
/// <remarks>
/// A kept result is a cache of one computation, not a record of what is true: one that does not read - a shape this build
/// does not know, a file no disk gives, a result kept under other rules (<see cref="IKeptFreshness{TKept}.Problem"/>) - is
/// made again, and the page says why. Every result is kept for the conversation's life, whatever it holds and however many
/// there are: in memory as it was computed or read, and in its file packed - its one JSON line compressed - for a resume;
/// one that cannot be written is held in memory alone, and its keeper is told why. What a directory keeps for an ask is
/// read and unpacked once: a later find of it is answered from memory, never read from the disk again. The directory is
/// put away whole when its conversation ends (<see cref="KeptAnswers.PutAway"/>).
/// </remarks>
/// <typeparam name="TKept">The kept form.</typeparam>
public sealed class KeptAnswers<TKept>
    where TKept : class
{
    private readonly string _directory;
    private readonly IFileSystem _fileSystem;
    private readonly JsonTypeInfo<TKept> _json;
    private readonly IKeptFreshness<TKept> _freshness;
    private readonly IReadOnlyList<string> _earlier;

    /// <summary>What the earlier work's own visits kept, read once for all of them and found by ask and state: looked at before <see cref="_earlier"/>, for they are nearer.</summary>
    private readonly KeptEarlier<TKept> _thread;
    private readonly object _lock = new();

    /// <summary>
    /// What this store holds for each ask, by its key: the result it kept, or took from the earlier work as its own, or
    /// what its own directory was found to keep once it was read - a result, or why none reads.
    /// </summary>
    private readonly Dictionary<string, Visit> _own = new(StringComparer.Ordinal);

    /// <summary>What each of the earlier work's directories was found to keep for an ask, by the directory and the ask's key: each read once.</summary>
    private readonly Dictionary<(string Directory, string Key), Visit> _visited = [];

    /// <summary>The store over <paramref name="directory"/>, read and written through <paramref name="fileSystem"/>.</summary>
    /// <param name="directory">The directory its results are kept in, absolute.</param>
    /// <param name="fileSystem">The file system its files are read and written through.</param>
    /// <param name="json">The contract a result is written and read with (<see cref="KeptAnswers.Contract"/>).</param>
    /// <param name="freshness">What tells whether a result kept still answers: its ask, what is wrong with it, its state.</param>
    /// <param name="earlier">
    /// The directories of the work this conversation goes on with, the nearest first - the order that work went, newest
    /// first: read, never written, where this store's own holds nothing for an ask under the state asked of.
    /// </param>
    /// <param name="thread">
    /// What the directories of the visits of the work nearer than <paramref name="earlier"/> keep, read once for all of them
    /// (<see cref="Nearer"/>): looked at after this store's own and before <paramref name="earlier"/>, a directory read only
    /// where it keeps the ask under the state asked of.
    /// </param>
    public KeptAnswers(string directory, IFileSystem fileSystem, JsonTypeInfo<TKept> json, IKeptFreshness<TKept> freshness, IReadOnlyList<string>? earlier = null, KeptEarlier<TKept>? thread = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentNullException.ThrowIfNull(json);
        ArgumentNullException.ThrowIfNull(freshness);

        _directory = directory;
        _fileSystem = fileSystem;
        _json = json;
        _freshness = freshness;
        _earlier = earlier ?? [];
        _thread = thread ?? KeptEarlier<TKept>.None;
    }

    /// <summary>
    /// <paramref name="kept"/> with <paramref name="directory"/> - the directory of a visit of the work nearer than every one
    /// it holds - read whole, once: each result it keeps under this store's rules, by its ask and the state it was computed
    /// on, and why each that does not read does not. Only what a read settled is kept so: a directory whose listing or one of
    /// whose files the file system failed to read is held unfolded, in its place among the visits, and read again, an ask
    /// at a time, by each store that looks past the visits nearer than it (<see cref="KeptEarlier{TKept}.Unfolded"/>) - a
    /// failure of the moment never kept as what the visit holds, and never raised to the step whose pages it is. A directory
    /// that is not there keeps nothing.
    /// </summary>
    /// <param name="kept">What the visits before it keep.</param>
    /// <param name="directory">The visit's directory, absolute.</param>
    public KeptEarlier<TKept> Nearer(KeptEarlier<TKept> kept, string directory)
    {
        ArgumentNullException.ThrowIfNull(kept);
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);

        try
        {
            if (_fileSystem.KindOf(directory) != PathKind.Directory)
            {
                return kept;
            }

            var found = new List<(string Key, string? State, string? Why)>();

            foreach (var file in Work.Each(_fileSystem.EnumerateFiles(directory, recursive: false)))
            {
                var name = Path.GetFileName(file);

                if (!name.EndsWith(KeptAnswers.Extension, StringComparison.Ordinal) || name.Length == KeptAnswers.Extension.Length)
                {
                    continue;
                }

                var key = name[..^KeptAnswers.Extension.Length];
                var read = ReadIn(directory, key);

                if (read.Unsettled)
                {
                    return kept.Unfolded(directory);
                }

                found.Add((key, read.Kept is { } result ? _freshness.StateOf(result) : null, read.Kept is null ? read.Why : null));
            }

            return kept.Nearer(directory, found);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            // The visit's pages could not be listed: what it keeps is read again by the stores that look at it.
            return kept.Unfolded(directory);
        }
    }

    /// <summary>
    /// The result kept for <paramref name="key"/> under <paramref name="state"/>, where one reads: this store's own - held,
    /// or read once from its directory - else the earlier work's, the nearest first, one found there kept as this store's
    /// own; the nearest one under the state asked of answering, whatever a nearer one kept under another holds. Where none
    /// reads under it: whether one that reads was kept under another state, and else why the nearest one kept does not
    /// read, or nothing where none was kept.
    /// </summary>
    /// <param name="key">The ask's key, as <see cref="PageKey"/> spells it.</param>
    /// <param name="state">The state the answer is asked under (<see cref="IKeptFreshness{TKept}.StateOf"/>).</param>
    public KeptFind<TKept> Find(string key, string state)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentException.ThrowIfNullOrWhiteSpace(state);

        lock (_lock)
        {
            // The visits of the work kept apart (_thread) are looked at after its own: only the directory that keeps the ask
            // under the state asked of is read - and each visit nearer than it held unfolded - and whether one keeps it under
            // another, or why the nearest does not read, is known of them all without reading any.
            var (looks, moved) = _thread.Find(key, state);
            string? why = null;

            for (var at = -1; at < looks.Count + _earlier.Count; at++)
            {
                Visit visit;

                if (at == -1)
                {
                    visit = Own(key);
                }
                else if (at < looks.Count)
                {
                    if (looks[at].Directory is not { } directory)
                    {
                        why ??= looks[at].Why;
                        continue;
                    }

                    visit = Earlier(directory, key);
                }
                else
                {
                    visit = Earlier(_earlier[at - looks.Count], key);
                }

                if (visit.Kept is not { } kept)
                {
                    why ??= visit.Why;
                    continue;
                }

                if (!string.Equals(_freshness.StateOf(kept), state, StringComparison.Ordinal))
                {
                    moved = true;
                    continue;
                }

                // What the earlier work kept is this store's own from now on, for a conversation that goes on from this one
                // in turn; where it cannot be written, it is held here, as every result this store holds is.
                if (at > -1)
                {
                    _own[key] = visit;
                    _ = Write(key, Packed(kept));
                }

                return new KeptFind<TKept>(kept, null);
            }

            return moved ? new KeptFind<TKept>(null, null) { Moved = true } : new KeptFind<TKept>(null, why);
        }
    }

    /// <summary>
    /// Keeps <paramref name="kept"/> for its ask (<see cref="IKeptFreshness{TKept}.KeyOf"/>), for the conversation's life:
    /// in memory, and packed in the store's directory for a resume. Where it is not written, why - what the page that
    /// computed it says, for a resumed conversation counts its later pages again: the disk refused it, said without the
    /// file's path (<see cref="KeptAnswers.FailureSaid"/>); null where it was written.
    /// </summary>
    /// <param name="kept">The result to keep.</param>
    /// <exception cref="ArgumentException">It is no result this store keeps (<see cref="IKeptFreshness{TKept}.Problem"/>), named in the message.</exception>
    public string? Keep(TKept kept)
    {
        ArgumentNullException.ThrowIfNull(kept);

        if (_freshness.Problem(kept) is { } problem)
        {
            throw new ArgumentException(problem, nameof(kept));
        }

        var key = _freshness.KeyOf(kept);
        var bytes = Packed(kept);

        lock (_lock)
        {
            _own[key] = new Visit(kept, null);
            return Write(key, bytes);
        }
    }

    /// <summary>The bytes <paramref name="kept"/> is held and written as: its one JSON line, compressed.</summary>
    private byte[] Packed(TKept kept)
    {
        using var packed = new MemoryStream();

        using (var compressing = new GZipStream(packed, CompressionLevel.Optimal, leaveOpen: true))
        {
            JsonSerializer.Serialize(compressing, kept, _json);
        }

        return packed.ToArray();
    }

    /// <summary>The result <paramref name="bytes"/> pack (<see cref="Packed"/>); null where they hold null.</summary>
    /// <exception cref="JsonException">They do not read as a result.</exception>
    /// <exception cref="InvalidDataException">They are not compressed as a result is.</exception>
    private TKept? Unpacked(byte[] bytes)
    {
        using var decompressing = new GZipStream(new MemoryStream(bytes, writable: false), CompressionMode.Decompress);
        return JsonSerializer.Deserialize(decompressing, _json);
    }

    /// <summary>
    /// What this store holds for <paramref name="key"/>: what it kept or took, else what its own directory keeps, read once
    /// where the read settles it - again at the next ask where the file system failed it.
    /// </summary>
    private Visit Own(string key)
    {
        if (!_own.TryGetValue(key, out var own) && !(own = ReadIn(_directory, key)).Unsettled)
        {
            _own[key] = own;
        }

        return own;
    }

    /// <summary>
    /// What the earlier work's directory <paramref name="directory"/> keeps for <paramref name="key"/>, read once where the
    /// read settles it - again at the next ask where the file system failed it.
    /// </summary>
    private Visit Earlier(string directory, string key)
    {
        if (!_visited.TryGetValue((directory, key), out var visit) && !(visit = ReadIn(directory, key)).Unsettled)
        {
            _visited[(directory, key)] = visit;
        }

        return visit;
    }

    /// <summary>
    /// The result <paramref name="directory"/> keeps for <paramref name="key"/>, unpacked, where it reads under this store's
    /// rules; else why not; nothing where it keeps none.
    /// </summary>
    private Visit ReadIn(string directory, string key)
    {
        var file = Path.Combine(directory, key + KeptAnswers.Extension);

        try
        {
            if (_fileSystem.StandingOf(file) is null)
            {
                return Visit.None;
            }

            byte[] bytes;

            using (var stream = _fileSystem.OpenRead(file))
            using (var held = new MemoryStream())
            {
                stream.CopyTo(held);
                bytes = held.ToArray();
            }

            var read = Unpacked(bytes);

            return read is null ? new(null, "its file holds nothing")
                : _freshness.Problem(read) is { } problem ? new(null, problem)
                : !string.Equals(_freshness.KeyOf(read), key, StringComparison.Ordinal) ? new(null, "its file is of another ask")
                : new(read, null);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            // The file system failed the read: nothing is settled of what the file holds.
            return new(null, $"its file does not read: {KeptAnswers.FailureSaid(ex, "reading it")}") { Unsettled = true };
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException or InvalidDataException)
        {
            // A file not compressed as a result is - another build's, or written over - is one that does not read.
            return new(null, $"its file does not read: {ex.Message.TrimEnd('.')}");
        }
    }

    /// <summary>Writes the result packed as <paramref name="bytes"/> in the store's directory for <paramref name="key"/>; why it was not written, or null.</summary>
    private string? Write(string key, byte[] bytes)
    {
        try
        {
            _fileSystem.CreateDirectory(_directory);
            _fileSystem.WriteAtomic(Path.Combine(_directory, key + KeptAnswers.Extension), stream => stream.Write(bytes), CancellationToken.None);
            return null;
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return KeptAnswers.FailureSaid(ex, "writing the file they are kept in");
        }
    }

    /// <summary>What a directory was found to keep for an ask: a result that reads, or why none does; neither where none is kept.</summary>
    private sealed record Visit(TKept? Kept, string? Why)
    {
        public static Visit None { get; } = new(null, null);

        /// <summary>Whether the file system failed the read, so nothing is settled of what the directory keeps: read again.</summary>
        public bool Unsettled { get; init; }
    }
}

/// <summary>
/// What the directories of the visits of earlier work a conversation goes on with keep (<see cref="KeptAnswers{TKept}"/>),
/// each read whole once as it is added, the nearest last (<see cref="KeptAnswers{TKept}.Nearer"/>), and found by ask and
/// state: for each ask, the nearest directory that keeps it under each state it was computed on, and why the nearest one
/// that does not read does not. So a store finds what the visits keep for an ask by reading the one directory that keeps
/// it under the state asked of, and none where none does, however many visits the work went over. A visit whose read the
/// file system failed is held unfolded in its place (<see cref="Unfolded"/>): a store reads it, an ask at a time, where it
/// is nearer than the directory that answers - none is held so where every read settled. Held by value: one made nearer
/// leaves what was handed before as it was.
/// </summary>
/// <typeparam name="TKept">The kept form.</typeparam>
public sealed class KeptEarlier<TKept>
    where TKept : class
{
    /// <summary>No visit's directory.</summary>
    public static KeptEarlier<TKept> None { get; } = new(ImmutableDictionary.Create<string, Asked>(StringComparer.Ordinal), [], 0);

    /// <summary>What the visits keep for each ask, by its key.</summary>
    private readonly ImmutableDictionary<string, Asked> _asks;

    /// <summary>The visits held unfolded, each with its place among the visits, the nearest last.</summary>
    private readonly ImmutableList<(int At, string Directory)> _unfolded;

    /// <summary>How many visits it holds: the place the next one takes.</summary>
    private readonly int _count;

    private KeptEarlier(ImmutableDictionary<string, Asked> asks, ImmutableList<(int At, string Directory)> unfolded, int count)
        => (_asks, _unfolded, _count) = (asks, unfolded, count);

    /// <summary>
    /// This with <paramref name="directory"/> nearer than every directory it holds: each ask it keeps a result of under a
    /// state found there for that state, and the why of each that does not read the nearest why of its ask.
    /// </summary>
    /// <param name="directory">The directory.</param>
    /// <param name="found">What it keeps, each ask once: the state the result was computed on, or why it does not read.</param>
    internal KeptEarlier<TKept> Nearer(string directory, IEnumerable<(string Key, string? State, string? Why)> found)
    {
        var asks = _asks.ToBuilder();

        foreach (var (key, state, why) in Work.Each(found))
        {
            var asked = asks.GetValueOrDefault(key) ?? Asked.None;
            asks[key] = state is not null
                ? asked with { Nearest = asked.Nearest.SetItem(state, (directory, _count)) }
                : why is null ? asked : asked with { Why = (why, _count) };
        }

        return new(asks.ToImmutable(), _unfolded, _count + 1);
    }

    /// <summary>
    /// This with <paramref name="directory"/> nearer than every directory it holds, held unfolded: what it keeps is read by
    /// each store that looks at it, for the file system failed its read (<see cref="KeptAnswers{TKept}.Nearer"/>).
    /// </summary>
    /// <param name="directory">The directory.</param>
    internal KeptEarlier<TKept> Unfolded(string directory) => new(_asks, _unfolded.Add((_count, directory)), _count + 1);

    /// <summary>
    /// What the visits keep for <paramref name="key"/>, as what a store looks at, the nearest first: each visit held unfolded
    /// that is nearer than the directory that keeps it under <paramref name="state"/> - every one where none does - that
    /// directory, and why the nearest one of it that does not read does not, each in its place; and whether one keeps it
    /// under another state.
    /// </summary>
    /// <param name="key">The ask's key.</param>
    /// <param name="state">The state the answer is asked under.</param>
    internal (IReadOnlyList<KeptLook> Looks, bool Moved) Find(string key, string state)
    {
        var asked = _asks.GetValueOrDefault(key) ?? Asked.None;
        var nearest = asked.Nearest.TryGetValue(state, out var found) ? found : ((string Directory, int At)?)null;
        var from = nearest?.At ?? -1;
        var looks = new List<KeptLook>();
        var (why, nearer) = (asked.Why, nearest);

        // The unfolded visits nearer than the one that answers, the nearest first, the why and that one each in its place.
        for (var at = _unfolded.Count - 1; ; at--)
        {
            var place = at >= 0 && _unfolded[at].At > from ? _unfolded[at].At : int.MinValue;

            if (why is { } said && said.At > place)
            {
                looks.Add(new KeptLook(null, said.Why));
                why = null;
            }

            if (nearer is { } answers && answers.At > place)
            {
                looks.Add(new KeptLook(answers.Directory, null));
                nearer = null;
            }

            if (place == int.MinValue)
            {
                break;
            }

            looks.Add(new KeptLook(_unfolded[at].Directory, null));
        }

        return (looks, asked.Nearest.Count > (nearest is null ? 0 : 1));
    }

    /// <summary>What the visits keep for one ask.</summary>
    /// <param name="Nearest">The nearest directory that keeps a result of it under each state, with its place among the visits.</param>
    /// <param name="Why">Why the nearest one that does not read does not, with its place; null where every one reads.</param>
    private sealed record Asked(ImmutableDictionary<string, (string Directory, int At)> Nearest, (string Why, int At)? Why)
    {
        public static Asked None { get; } = new(ImmutableDictionary.Create<string, (string Directory, int At)>(StringComparer.Ordinal), null);
    }
}

/// <summary>
/// One thing a store looks at among the visits of a thread (<see cref="KeptEarlier{TKept}.Find"/>): a directory it reads,
/// or why the nearest one that keeps the ask and does not read does not.
/// </summary>
/// <param name="Directory">The visit's directory to read; null where this is a why.</param>
/// <param name="Why">Why the nearest one that does not read does not; null where this is a directory.</param>
internal readonly record struct KeptLook(string? Directory, string? Why);
