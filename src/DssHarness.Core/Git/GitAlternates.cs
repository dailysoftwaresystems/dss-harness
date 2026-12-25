using System.Text;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Platform;
using DssHarness.Core.Results;

namespace DssHarness.Core.Git;

/// <summary>
/// The one reading of a git directory's <c>objects/info/alternates</c>, as git reads it: each object directory it names,
/// whole (<see cref="Named"/>), and the chain git follows from them, each one's own alternates read in turn
/// (<see cref="GitAlternatesWalk"/>). What the mirror makes of one (<see cref="FileSystem.TreeMirror"/>) and what tells
/// whether a sealed tree borrows objects the work may write (<see cref="GitDirectoryPins.BorrowsWritten"/>) read it alike.
/// </summary>
internal static class GitAlternates
{
    /// <summary>The file in an object directory that names the directories it borrows from.</summary>
    public const string FileName = "alternates";

    /// <summary>The directory of an object directory the file is kept in.</summary>
    public const string Information = "info";

    /// <summary>How a name is read as text: UTF-8, a byte that is none refused, never replaced.</summary>
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>
    /// Each object directory <paramref name="bytes"/> name, whole, with no separator at its end, in order - read as git reads
    /// the file (<c>read_info_alternates</c>): up to its first NUL, as git reads it as a string; an entry from each place to the
    /// line feed that ends it, the one character after it passed; one that begins with <c>#</c> a comment; one that begins with
    /// a double quote and closes it read back as git reads its quoting (<see cref="GitName.Unquoted"/>), any other - one whose
    /// quoting does not read back among them - as it stands, a carriage return before its line feed part of it as git keeps
    /// it; an empty one passed; and each read from <paramref name="objects"/> where it is relative, as git reads it, never
    /// trimmed, and made whole by the one reading of a directory (<see cref="PlatformPaths.TryMadeWhole"/>), as git joining
    /// <c>pack</c> to it reads it: one that reading makes none of is refused, never trimmed into another place - on Windows
    /// one whose last name ends in a space, whose packs git reads in the directory of that name while Windows reads the
    /// directory itself without the space, one rooted on no drive (<c>/x/objects</c>, <c>\x\objects</c>), which git takes
    /// as no relative line and reads on the reading process's current drive, and one on a drive from no root of it
    /// (<c>C:x\objects</c>), which git reads from that drive's current directory of the reading process - so either names no
    /// single place: no whole path, read from wherever each program reading it starts.
    /// </summary>
    /// <param name="bytes">The file's bytes.</param>
    /// <param name="objects">The object directory the file is in, whole, as the system names it - each link on its way followed, as git resolves a line from it.</param>
    /// <exception cref="DecoderFallbackException">An entry is no UTF-8.</exception>
    /// <exception cref="ArgumentException">An entry names no place the one reading can make whole, naming it and why.</exception>
    public static IReadOnlyList<string> Named(byte[] bytes, string objects)
    {
        ArgumentNullException.ThrowIfNull(bytes);

        var text = bytes.AsSpan();

        if (text.IndexOf((byte)0) is var nul and >= 0)
        {
            text = text[..nul];
        }

        var named = new List<string>();

        while (!text.IsEmpty)
        {
            var line = text.IndexOf((byte)'\n') is var feed and >= 0 ? feed : text.Length;
            string? entry = null;
            var end = line;

            // A comment runs to its line's end, and names nothing.
            if (text[0] != (byte)'#' && GitName.Unquoted(text, out var closed) is { } unquoted)
            {
                entry = StrictUtf8.GetString(unquoted);
                end = closed;
            }
            else if (text[0] != (byte)'#')
            {
                entry = StrictUtf8.GetString(text[..line]);
            }

            // Past the one character that ends it, as git goes on: its line feed, where the quoting closed before it the
            // character after the closing quote.
            text = text[Math.Min(end + 1, text.Length)..];

            if (entry is { Length: > 0 })
            {
                var windows = OperatingSystem.IsWindows();
                var read = Path.Combine(objects, entry);

                named.Add(PlatformPaths.TryMadeWhole(read, windows, directory: true, out var whole, out var why)
                    ? whole
                    : throw new ArgumentException(PlatformPaths.Untold($"the alternates entry '{entry}'", why)));
            }
        }

        return named;
    }

}

/// <summary>
/// One walk of the chain git reads from object directories (<see cref="GitAlternates.Named"/>), kept for as long as one
/// judgement of it holds - a sync of a mirror, every alternates file it makes asking it; a question of one pin: each one's
/// own alternates read in turn, as git reads every store it adds, each line of one made whole from where that store stands,
/// each link on its way followed, as git resolves it; every store met once however many asks and lines name it - read once
/// and judged once - and a chain that comes back to one ending there, so the whole of what one judgement asks is linear in
/// the stores and their lines, as deep as the chain goes - git stops five deep, and weighing more than it reads errs safe.
/// A store the work may write is never read: what its alternates name is the work's, and git over a mirror reads the
/// mirror of it, whose alternates the mirror makes by its own rule.
/// </summary>
/// <param name="written">Whether the work of a live launch may write an object directory, whole.</param>
/// <param name="alternatesOf">
/// An object directory's own alternates (<see cref="GitAlternates.Information"/>, <see cref="GitAlternates.FileName"/>),
/// read by handles, a pipe refused unopened: its bytes, with the object directory as the system names it, each link on its
/// way followed; null where it has none. Asked only of one no work writes, so no name on the way to it is the work's, and
/// only once of each.
/// </param>
internal sealed class GitAlternatesWalk(Func<string, bool> written, Func<string, (byte[] Bytes, string Objects)?> alternatesOf)
{
    /// <summary>Each store met, whole, in the order met.</summary>
    private readonly List<string> _stores = [];

    /// <summary>Where each store met stands among them, by the one rule of whether two paths are one place.</summary>
    private readonly Dictionary<string, int> _index = new(PathCase.Comparer);

    /// <summary>For each store met, the stores whose own alternates name it.</summary>
    private readonly List<List<int>> _namedBy = [];

    /// <summary>For each store met, the first store its chain - itself among it - reaches that git over a mirror must never read as it stands; null where none.</summary>
    private readonly List<GitAlternatesReach?> _reach = [];

    /// <summary>Each store's own alternates as they were read, by the object directory as the system names it.</summary>
    private readonly Dictionary<string, (byte[] Bytes, string Objects)> _read = new(PathCase.Comparer);

    /// <summary>
    /// Walks the chain from the object directories <paramref name="named"/>: each store no ask of this walk met before read
    /// and judged, in the order git meets them; one an earlier ask met is judged already, its whole chain with it, and is
    /// never read again. Answers, for each store met whose chain - itself among it - reaches one the work of a live launch
    /// may write, or one whose alternates could not be read, the first such it reaches (<see cref="ReachOf"/>); for no other.
    /// </summary>
    /// <param name="named">The object directories a file names, whole (<see cref="GitAlternates.Named"/>).</param>
    public void Walk(IEnumerable<string> named)
    {
        ArgumentNullException.ThrowIfNull(named);

        // Every store met before this ask is judged whole: all its chain was met with it.
        var judged = _stores.Count;
        var pending = new Queue<int>();
        var reached = new Queue<int>();

        int Met(string store)
        {
            if (!_index.TryGetValue(store, out var at))
            {
                at = _stores.Count;
                _index[store] = at;
                _stores.Add(store);
                _namedBy.Add([]);
                _reach.Add(null);
                pending.Enqueue(at);
            }

            return at;
        }

        foreach (var store in named)
        {
            Met(store);
        }

        // Each store met once, in the order git meets them: one the work may write, or one whose alternates could not be
        // read, is reached, and its own never read; each other's alternates read, every store they name met - one judged
        // before, whose chain reaches one, reaching it for this one too.
        while (pending.TryDequeue(out var at))
        {
            var store = _stores[at];

            if (written(store))
            {
                _reach[at] = new GitAlternatesReach(store, null);
                reached.Enqueue(at);
                continue;
            }

            IReadOnlyList<string> next;

            try
            {
                if (alternatesOf(store) is { } file)
                {
                    next = GitAlternates.Named(file.Bytes, file.Objects);
                    _read.TryAdd(file.Objects, file);
                }
                else
                {
                    next = [];
                }
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex) || ex is ArgumentException)
            {
                _reach[at] = new GitAlternatesReach(store, ex.Message.TrimEnd('.'));
                reached.Enqueue(at);
                continue;
            }

            foreach (var one in next)
            {
                var met = Met(one);
                _namedBy[met].Add(at);

                if (met < judged && _reach[met] is { } reach && _reach[at] is null)
                {
                    _reach[at] = reach;
                    reached.Enqueue(at);
                }
            }
        }

        // Back from each store reached along what names it: each store that reaches one marked once, with the first it
        // reaches.
        while (reached.TryDequeue(out var at))
        {
            foreach (var by in _namedBy[at])
            {
                if (_reach[by] is null)
                {
                    _reach[by] = _reach[at];
                    reached.Enqueue(by);
                }
            }
        }
    }

    /// <summary>
    /// The first store the chain of <paramref name="store"/> - itself among it - reaches that git over a mirror must never
    /// read as it stands: one the work of a live launch may write, or one whose alternates could not be read; null where it
    /// reaches none, or no ask of this walk met it.
    /// </summary>
    /// <param name="store">An object directory, whole.</param>
    public GitAlternatesReach? ReachOf(string store) => _index.TryGetValue(store, out var at) ? _reach[at] : null;

    /// <summary>
    /// The alternates of the object directory the system names <paramref name="objects"/>, as an ask of this walk read them,
    /// with that directory: what a copy of them is made from, so no store's are read twice in one judgement of them; null
    /// where no ask read them.
    /// </summary>
    /// <param name="objects">An object directory, whole, as the system names it, each link on its way followed.</param>
    public (byte[] Bytes, string Objects)? ReadOf(string objects) => _read.TryGetValue(objects, out var read) ? read : null;
}

/// <summary>
/// What a store's chain of alternates reaches that git over a mirror must never read as it stands
/// (<see cref="GitAlternatesWalk.ReachOf"/>).
/// </summary>
/// <param name="Store">The store reached, whole.</param>
/// <param name="Unread">Why its alternates could not be read; null where it is one the work of a live launch may write.</param>
internal sealed record GitAlternatesReach(string Store, string? Unread)
{
    /// <summary>What it is, said of the store <paramref name="named"/>, a line of an alternates names, to end a clause.</summary>
    /// <param name="named">The store the line names, whole.</param>
    public string SaidOf(string named)
        => (string.Equals(named, Store, PathCase.Compared), Unread) switch
        {
            (true, null) => "and one the work may write",
            (true, { } why) => $"whose alternates could not be read: {why}",
            (false, null) => $"whose alternates lead to '{Store}', one the work may write",
            (false, { } why) => $"whose alternates lead to '{Store}', whose own could not be read: {why}",
        };
}
