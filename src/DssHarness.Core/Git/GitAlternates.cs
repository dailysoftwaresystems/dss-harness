using System.Text;
using DssHarness.Core.FileSystem;

namespace DssHarness.Core.Git;

/// <summary>
/// The one reading of a git directory's <c>objects/info/alternates</c>, as git reads it: each object directory it names,
/// whole (<see cref="Named"/>), and the chain git follows from them, each one's own alternates read in turn
/// (<see cref="Reached"/>). What the mirror makes of one (<see cref="FileSystem.TreeMirror"/>) and what tells whether a
/// sealed tree borrows objects the work may write (<see cref="GitDirectoryPins.BorrowsWritten"/>) read it alike.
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
    /// it; an empty one passed; and one that is not whole made so from <paramref name="objects"/>.
    /// </summary>
    /// <param name="bytes">The file's bytes.</param>
    /// <param name="objects">The object directory the file is in, whole, as the system names it - each link on its way followed, as git resolves a line from it.</param>
    /// <exception cref="DecoderFallbackException">An entry is no UTF-8.</exception>
    /// <exception cref="ArgumentException">An entry names no path the system can make whole.</exception>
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
                named.Add(Path.TrimEndingDirectorySeparator(Path.GetFullPath(entry, objects)));
            }
        }

        return named;
    }

    /// <summary>
    /// What git reads along the chain from the object directories <paramref name="named"/>: each one's own alternates read in
    /// turn, as git reads every store it adds, each line of one made whole from where that store stands, each link on its
    /// way followed, as git resolves it; every store met once, a chain that comes back to one ending there, in time linear
    /// in the stores and their lines, as deep as the chain goes - git stops five deep, and weighing more than it reads errs
    /// safe. Answers, for each store met whose chain - itself among it - reaches one the work of a live launch may write, or
    /// one whose alternates could not be read, the first such it reaches; for no other. A store the work may write is never
    /// read: what its alternates name is the work's, and git over a mirror reads the mirror of it, whose alternates the
    /// mirror makes by its own rule.
    /// </summary>
    /// <param name="named">The object directories a file names, whole (<see cref="Named"/>).</param>
    /// <param name="written">Whether the work of a live launch may write an object directory, whole.</param>
    /// <param name="alternatesOf">
    /// An object directory's own alternates (<see cref="Information"/>, <see cref="FileName"/>), read by handles, a pipe
    /// refused unopened: its bytes, with the object directory as the system names it, each link on its way followed; null
    /// where it has none. Asked only of one no work writes, so no name on the way to it is the work's.
    /// </param>
    public static IReadOnlyDictionary<string, GitAlternatesReach> Reached(IEnumerable<string> named, Func<string, bool> written, Func<string, (byte[] Bytes, string Objects)?> alternatesOf)
    {
        ArgumentNullException.ThrowIfNull(named);
        ArgumentNullException.ThrowIfNull(written);
        ArgumentNullException.ThrowIfNull(alternatesOf);

        var stores = new List<string>();
        var index = new Dictionary<string, int>(HeldDirectory.NamesComparer);
        var namedBy = new List<List<int>>();
        var reach = new List<GitAlternatesReach?>();
        var pending = new Queue<int>();
        var reached = new Queue<int>();

        int Met(string store)
        {
            if (!index.TryGetValue(store, out var at))
            {
                at = stores.Count;
                index[store] = at;
                stores.Add(store);
                namedBy.Add([]);
                reach.Add(null);
                pending.Enqueue(at);
            }

            return at;
        }

        foreach (var store in named)
        {
            Met(store);
        }

        // Each store met once, in the order git meets them: one the work may write, or one whose alternates could not be
        // read, is reached, and its own never read; each other's alternates read, every store they name met.
        while (pending.TryDequeue(out var at))
        {
            var store = stores[at];

            if (written(store))
            {
                reach[at] = new GitAlternatesReach(store, null);
                reached.Enqueue(at);
                continue;
            }

            IReadOnlyList<string> next;

            try
            {
                next = alternatesOf(store) is { } file ? Named(file.Bytes, file.Objects) : [];
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                reach[at] = new GitAlternatesReach(store, ex.Message.TrimEnd('.'));
                reached.Enqueue(at);
                continue;
            }

            foreach (var one in next)
            {
                var met = Met(one);
                namedBy[met].Add(at);
            }
        }

        // Back from each store reached along what names it: each store that reaches one marked once, with the first it
        // reaches.
        while (reached.TryDequeue(out var at))
        {
            foreach (var by in namedBy[at])
            {
                if (reach[by] is null)
                {
                    reach[by] = reach[at];
                    reached.Enqueue(by);
                }
            }
        }

        var answered = new Dictionary<string, GitAlternatesReach>(HeldDirectory.NamesComparer);

        for (var at = 0; at < stores.Count; at++)
        {
            if (reach[at] is { } one)
            {
                answered[stores[at]] = one;
            }
        }

        return answered;
    }
}

/// <summary>
/// What a store's chain of alternates reaches that git over a mirror must never read as it stands
/// (<see cref="GitAlternates.Reached"/>).
/// </summary>
/// <param name="Store">The store reached, whole.</param>
/// <param name="Unread">Why its alternates could not be read; null where it is one the work of a live launch may write.</param>
internal sealed record GitAlternatesReach(string Store, string? Unread)
{
    /// <summary>What it is, said of the store <paramref name="named"/>, a line of an alternates names, to end a clause.</summary>
    /// <param name="named">The store the line names, whole.</param>
    public string SaidOf(string named)
        => (string.Equals(named, Store, HeldDirectory.NamesCompared), Unread) switch
        {
            (true, null) => "and one the work may write",
            (true, { } why) => $"whose alternates could not be read: {why}",
            (false, null) => $"whose alternates lead to '{Store}', one the work may write",
            (false, { } why) => $"whose alternates lead to '{Store}', whose own could not be read: {why}",
        };
}
