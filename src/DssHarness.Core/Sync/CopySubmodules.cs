using System.Globalization;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Hosts;
using DssHarness.Core.Output;

namespace DssHarness.Core.Sync;

/// <summary>A directory of a copy asked about as a submodule's (<see cref="ISyncTransport.InspectSubmodulesAsync"/>).</summary>
/// <param name="Path">The directory, relative to the copy's root, with forward separators.</param>
/// <param name="Wanted">
/// What a repository there is asked to hold, where the tree has a submodule there; <see langword="null"/> where it has none,
/// and the question is whose repository stands there.
/// </param>
public sealed record SubmoduleAsked(string Path, GitHistoryWanted? Wanted);

/// <summary>What a copy holds at a directory asked about as a submodule's, answered in the order asked.</summary>
/// <param name="Repository">Where the HEAD of the repository there stands and what it holds of what was asked; <see langword="null"/> where there is none of its own, or nothing was asked of it.</param>
/// <param name="Made">Whether a sync made that repository, as its own record in it says, so nothing in it is anybody's work.</param>
/// <param name="Recorded">Whether the copy's index, or that of a submodule in it, records a submodule there; asked only of one no sync made.</param>
public sealed record SubmoduleHeld(GitHistoryHeld? Repository, bool Made, bool Recorded);

/// <summary>What a copy holds at each directory asked about (<see cref="SyncServe.InspectSubmodules"/>).</summary>
/// <param name="Submodules">What each holds, in the order asked.</param>
public sealed record SubmodulesAnswer(IReadOnlyList<SubmoduleHeld> Submodules)
{
    /// <summary>What each holds, none of them none.</summary>
    /// <exception cref="ArgumentException">It is none, or one of them is.</exception>
    public IReadOnlyList<SubmoduleHeld> Submodules { get; } = SyncServe.Answered(Submodules, "What the submodules of a copy hold", "submodules");
}

/// <summary>A piece of the pack of a submodule's history on its way into a copy.</summary>
/// <param name="Path">The submodule's directory, relative to the copy's root.</param>
/// <param name="ObjectFormat">How its repository names its objects, for one made there to take the piece.</param>
/// <param name="Pack">The name git gave the pack.</param>
/// <param name="Offset">How many bytes of the pack come before the piece.</param>
/// <param name="Bytes">The piece.</param>
public sealed record SubmodulePiece(string Path, string ObjectFormat, string Pack, long Offset, byte[] Bytes);

/// <summary>What a repository's index in a copy is made to hold.</summary>
/// <param name="Paths">Its files, each by its path from the repository's own root.</param>
/// <param name="Executable">Those of them that can be run.</param>
/// <param name="Submodules">The submodules it records, each by its path from there and the commit it is at.</param>
public sealed record IndexHolds(IReadOnlyList<string> Paths, IReadOnlySet<string> Executable, IReadOnlyDictionary<string, string> Submodules);

/// <summary>A submodule of the tree as its copy is to hold it (<see cref="ISyncTransport.PlaceSubmodulesAsync"/>).</summary>
/// <param name="Path">Its directory, relative to the copy's root, with forward separators.</param>
/// <param name="ObjectFormat">How its repository names its objects.</param>
/// <param name="Taken">The history its repository is to take; <see langword="null"/> where it needs none.</param>
/// <param name="Index">What its index is to hold.</param>
public sealed record SubmodulePlaced(string Path, string ObjectFormat, GitHistoryTaken? Taken, IndexHolds Index);

/// <summary>Where the HEAD of each submodule placed was, in their order (<see cref="SyncServe.PlaceSubmodules"/>).</summary>
/// <param name="Moved">What taking its history came to; none for one given none to take.</param>
public sealed record SubmodulesPlacedAnswer(IReadOnlyList<GitHeadMoved?> Moved);

/// <summary>
/// How a request carries what it asks of a copy's submodules, and how the host reads it: words after the copy's root, a list
/// of them inside another told by how many follow. One request carries every submodule, however many there are: each is a
/// connection and a start of the host's DssHarness.
/// </summary>
internal static class SubmoduleWords
{
    /// <summary>The words of a <see cref="SyncServe.InspectSubmodules"/> request: each path, then what is asked of it, counted.</summary>
    public static IEnumerable<string> Asking(IReadOnlyList<SubmoduleAsked> asked)
        => asked.SelectMany(each => (string[])[each.Path, .. Counted(SyncServe.Asking(each.Wanted))]);

    /// <summary>What <see cref="Asking"/> spelled.</summary>
    public static IReadOnlyList<SubmoduleAsked> Asked(IReadOnlyList<string> arguments)
        => Read(arguments, "The submodules asked about", words => new SubmoduleAsked(words.Path(), SyncServe.WantedIn(words.Counted(), 0)));

    /// <summary>The words of a <see cref="SyncServe.SubmoduleHistory"/> request: each piece's submodule, object format, pack, start, hash and content.</summary>
    public static IEnumerable<HostArgument> Carrying(IReadOnlyList<SubmodulePiece> pieces)
        => pieces.SelectMany(piece => (HostArgument[])
        [
            HostArgument.Of(piece.Path),
            HostArgument.Of(piece.ObjectFormat),
            HostArgument.Of(piece.Pack),
            HostArgument.Of(piece.Offset.ToString(CultureInfo.InvariantCulture)),
            HostArgument.Of(FileContentHash.Of(piece.Bytes)),
            HostArgument.Carrying(piece.Bytes),
        ]);

    /// <summary>The pieces <see cref="Carrying"/> spelled, each checked against its hash as a piece of the copy's own history is.</summary>
    public static IReadOnlyList<SubmodulePiece> Carried(IReadOnlyList<string> arguments)
        => Read(arguments, "The history of submodules", words =>
        {
            var (path, format, pack) = (words.Path(), words.Format(), words.Next());
            var piece = SyncServe.HistoryPieceIn([arguments[0], pack, words.Next(), words.Next(), words.Next()]);

            return new SubmodulePiece(path, format, pack, piece.Offset, piece.Bytes);
        });

    /// <summary>The words of a <see cref="SyncServe.PlaceSubmodules"/> request.</summary>
    public static IEnumerable<string> Placing(IReadOnlyList<SubmodulePlaced> submodules)
        => submodules.SelectMany(each => (string[])
        [
            each.Path,
            each.ObjectFormat,
            each.Taken?.Pack ?? SyncServe.Nothing,
            each.Taken?.LeftOut ?? SyncServe.Nothing,
            .. Counted(SyncServe.Asking(each.Taken?.Wanted)),
            .. Counted([.. SyncServe.Indexing(each.Index)]),
        ]);

    /// <summary>What <see cref="Placing"/> spelled.</summary>
    public static IReadOnlyList<SubmodulePlaced> Placed(IReadOnlyList<string> arguments)
        => Read(arguments, "The submodules to place", words =>
        {
            var (path, format, pack, leftOut) = (words.Path(), words.Format(), words.Given(), words.Given());
            var wanted = SyncServe.WantedIn(words.Counted(), 0);

            return new SubmodulePlaced(
                path,
                format,
                wanted is null ? null : new GitHistoryTaken(wanted, pack, leftOut),
                SyncServe.Indexed([arguments[0], .. words.Counted()]));
        });

    /// <summary><paramref name="words"/> after how many they are.</summary>
    private static IEnumerable<string> Counted(IReadOnlyList<string> words) => [words.Count.ToString(CultureInfo.InvariantCulture), .. words];

    /// <summary>Reads one after another with <paramref name="one"/> until no word is left.</summary>
    /// <exception cref="Results.HarnessException">The words are in another shape: the two ends are different builds.</exception>
    private static List<T> Read<T>(IReadOnlyList<string> arguments, string what, Func<Words, T> one)
    {
        ArgumentNullException.ThrowIfNull(arguments);

        var words = new Words(arguments, what);
        var read = new List<T>();

        while (words.More)
        {
            read.Add(one(words));
        }

        return read;
    }

    /// <summary>The words of a request after the copy's root, read in order.</summary>
    private sealed class Words(IReadOnlyList<string> arguments, string what)
    {
        private int _at = 1;

        public bool More => _at < arguments.Count;

        public string Next() => More ? arguments[_at++] : throw Unread("it ends part way");

        public string? Given() => Next() is var word && word == SyncServe.Nothing ? null : word;

        public string Path() => Next() is var path && HeldDirectory.IsWayOfNames(path, here: false) ? path : throw Unread($"'{path}' is no way of names below a copy's root");

        // By the one reading of how a repository names its objects, which becomes part of an option of git's.
        public string Format() => SyncServe.ObjectFormatIn([arguments[0], Next()])!;

        public IReadOnlyList<string> Counted()
        {
            var word = Next();

            if (!int.TryParse(word, NumberStyles.None, CultureInfo.InvariantCulture, out var count) || count > arguments.Count - _at)
            {
                throw Unread($"'{ReportText.Printable(word)}' is not how many words follow it");
            }

            var words = new string[count];

            for (var at = 0; at < count; at++)
            {
                words[at] = arguments[_at++];
            }

            return words;
        }

        private Results.HarnessException Unread(string why)
            => SyncServe.DifferentBuilds($"{what} arrived in a shape this build cannot read: {why}. The two ends are different builds.");
    }
}
