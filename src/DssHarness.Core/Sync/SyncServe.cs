using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Hosts;
using DssHarness.Core.Json;
using DssHarness.Core.Output;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;

namespace DssHarness.Core.Sync;

/// <summary>
/// The operations one side of a sync asks the other to perform.
/// </summary>
/// <remarks>
/// A sync is the same conversation whichever host is on the far side, so the operations are named
/// once here and served by one command. The payload of a write travels inside the request the host
/// agent already carries on standard input, never on a command line: a command line is bounded, and
/// the words a remote shell reads literally are a small set that file content would leave at once.
/// Each value an operation takes is an argument of its own, after <see cref="OperandsFollow"/> - a
/// batch's files each as its path, its hash, whether it can be run, then its content, an index's files each as whether it can be run then its path - never a list inside
/// one argument, which the request would then carry as text escaped inside text.
/// </remarks>
public static class SyncServe
{
    /// <summary>The hidden command that serves these operations on a host.</summary>
    public const string CommandName = "sync-serve";

    /// <summary>
    /// What stands between an operation and the copy's root and everything after it: each of those is then read as what it
    /// is - a path starting with '@' as that path, not as a file of arguments to read in its place, and one starting with
    /// '-' as that path, not as an option.
    /// </summary>
    /// <remarks>
    /// Without it, a tree holding a file named '@notes' had its deletion on a host read the file 'notes' beside the copy
    /// and delete whatever path that named, and a file named '-v' was taken for the verbose option.
    /// </remarks>
    public const string OperandsFollow = "--";

    /// <summary>Reports what the copy holds, as a manifest.</summary>
    public const string Manifest = "manifest";

    /// <summary>
    /// Reports what the copy holds at the paths asked after, and no other (<see cref="ISyncTransport.ReadHeldAsync"/>):
    /// <c>held &lt;root&gt;</c>, then each path, answered as a manifest (<see cref="SyncManifestAnswer"/>) of the files among
    /// them that are there.
    /// </summary>
    public const string Held = "held";

    /// <summary>
    /// Reports whether the copy's root exists, whether the harness created it and whether its last sync finished, what
    /// configuration it holds, and - where it is a git repository of its own - where its HEAD stands and what it holds
    /// of the history asked of it: <c>inspect &lt;root&gt;</c>, then, where a tree is synced, what <see cref="Asking"/> spells.
    /// </summary>
    public const string Inspect = "inspect";

    /// <summary>
    /// Creates the copy's root, with its parents, and marks it as the harness's: complete, a takeover begun, or a sync
    /// begun. Marking a copy already there keeps how it came to be. A copy marked complete as a sync of it finishes is
    /// told the reading it now holds, as <see cref="Recording"/> spells it after the mark.
    /// </summary>
    public const string Create = "create";

    /// <summary>
    /// Makes the copy a git repository, which the harness there needs to find anything:
    /// <c>init-repository &lt;root&gt;</c>, then how one made there names its objects, where the tree synced says.
    /// </summary>
    public const string InitRepository = "init-repository";

    /// <summary>How a repository names its objects, as an <see cref="InitRepository"/> request carries it; none where it carries none.</summary>
    /// <param name="arguments">The request's arguments, the copy's root first.</param>
    /// <exception cref="HarnessException">It is no such word: the two ends are different builds.</exception>
    public static string? ObjectFormatIn(IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);

        if (arguments.Count <= 1)
        {
            return null;
        }

        // A word of letters and digits, as git's own are: it becomes part of an option on git's command line.
        return arguments[1].Length > 0 && arguments[1].All(char.IsAsciiLetterOrDigit)
            ? arguments[1]
            : throw DifferentBuilds($"'{arguments[1]}' is not how a git repository names its objects. The two ends are different builds.");
    }

    /// <summary>
    /// Keeps a piece of a pack of git objects aside in the copy's repository until the whole of it is taken:
    /// <c>history-piece &lt;root&gt; &lt;pack&gt; &lt;bytes before it&gt; &lt;hash&gt; &lt;content&gt;</c>, the hash its sender took of
    /// it, checked as a piece of a file is (<see cref="HistoryPieceIn"/>).
    /// </summary>
    public const string HistoryPiece = "history-piece";

    /// <summary>
    /// Takes the pack sent, where one was, and moves the copy's HEAD to the commit of the tree synced:
    /// <c>take-history &lt;root&gt; &lt;pack&gt; &lt;commit left out&gt;</c>, each of those two <see cref="Nothing"/> where
    /// there is none, then what <see cref="Asking"/> spells.
    /// </summary>
    public const string TakeHistory = "take-history";

    /// <summary>What stands where an operation takes a value and there is none: no object's name, and never empty.</summary>
    public const string Nothing = "-";

    /// <summary>
    /// What a request says of the history asked of a copy: the commit, how much behind it, how the tree's repository
    /// names its objects, how many commits its own history stops at and each, then each tag's
    /// name and what it names; <see cref="Nothing"/> for the commit
    /// where the tree has none yet, and nothing at all where what is synced is no repository's tree.
    /// </summary>
    /// <param name="wanted">What is asked, or <see langword="null"/> where nothing is.</param>
    public static IReadOnlyList<string> Asking(GitHistoryWanted? wanted)
        => wanted is null ? [] : 
        [
            wanted.Commit ?? Nothing, wanted.Depth, wanted.ObjectFormat,
            wanted.Boundary.Count.ToString(CultureInfo.InvariantCulture), .. wanted.Boundary,
            .. wanted.Tags.SelectMany(tag => (string[])[tag.Name, tag.Id]),
        ];

    /// <summary>The history a request asks of a copy, as <see cref="Asking"/> spelled it from <paramref name="at"/> on.</summary>
    /// <param name="arguments">The request's arguments, the copy's root first.</param>
    /// <param name="at">Where the commit stands among them.</param>
    /// <returns>What is asked, or <see langword="null"/> where the request asks for none.</returns>
    /// <exception cref="HarnessException">
    /// It arrived in part, or names how much is asked in a word this build does not know: the two ends are different builds.
    /// </exception>
    /// <remarks>
    /// Refused rather than read as less: a history taken short of what was asked would leave the copy's HEAD where
    /// the sync then says it is not.
    /// </remarks>
    public static GitHistoryWanted? WantedIn(IReadOnlyList<string> arguments, int at)
    {
        ArgumentNullException.ThrowIfNull(arguments);

        if (arguments.Count <= at)
        {
            return null;
        }

        if (arguments.Count < at + 4
            || arguments[at + 1] is not (GitHistoryWanted.HeadOnly or GitHistoryWanted.Full)
            || !int.TryParse(arguments[at + 3], NumberStyles.None, CultureInfo.InvariantCulture, out var stops)
            || stops > arguments.Count - at - 4
            || (arguments.Count - at - 4 - stops) % 2 != 0)
        {
            throw DifferentBuilds("The history asked of the copy arrived in a shape this build cannot read: a commit, then "
                + $"'{GitHistoryWanted.HeadOnly}' or '{GitHistoryWanted.Full}', then how its objects are named, "
                + "how many commits its history stops at and each, then each tag and what it names. The two ends are different builds.");
        }

        return new GitHistoryWanted(
            Given(arguments, at, Inspect),
            arguments[at + 1] == GitHistoryWanted.Full,
            arguments[at + 2],
            [.. arguments.Skip(at + 4).Take(stops)])
        {
            Tags = [.. arguments.Skip(at + 4 + stops).Chunk(2).Select(tag => new GitTag(tag[0], tag[1]))],
        };
    }

    /// <summary>The value at <paramref name="index"/> of a request, or <see langword="null"/> where it is <see cref="Nothing"/>.</summary>
    /// <param name="arguments">The request's arguments, the copy's root first.</param>
    /// <param name="index">Where the value stands.</param>
    /// <param name="operation">The operation, for the refusal.</param>
    /// <exception cref="HarnessException">The request is too short to hold it: the two ends are different builds.</exception>
    public static string? Given(IReadOnlyList<string> arguments, int index, string operation)
    {
        ArgumentNullException.ThrowIfNull(arguments);

        return index < arguments.Count
            ? string.Equals(arguments[index], Nothing, StringComparison.Ordinal) ? null : arguments[index]
            : throw DifferentBuilds(
                $"sync operation '{operation}' needs {ReportText.Counted(index + 1, "argument")}; it was given "
                + $"{arguments.Count.ToString(CultureInfo.InvariantCulture)}. The two ends are different builds.");
    }


    /// <summary>A count of bytes a request carries in digits - where a piece starts, how long a file is - as what it counts.</summary>
    /// <param name="text">The number, in digits.</param>
    /// <param name="what">What it counts, as the refusal names it.</param>
    /// <exception cref="HarnessException">It is no such number: the two ends are different builds.</exception>
    public static long BytesIn(string text, string what)
    {
        ArgumentNullException.ThrowIfNull(text);

        return long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var bytes)
            ? bytes
            : throw DifferentBuilds($"'{text}' is not {what}. The two ends are different builds.");
    }

    /// <summary>How many bytes at most a <see cref="Read"/> or <see cref="Pull"/> request asks a piece to hold.</summary>
    /// <param name="text">The number, in digits.</param>
    /// <exception cref="HarnessException">It is no such number, or more than one piece can hold: the two ends are different builds.</exception>
    public static int PieceBytesIn(string text)
        => BytesIn(text, PieceBytesAre) is var bytes and <= int.MaxValue
            ? (int)bytes
            : throw DifferentBuilds($"'{text}' is not {PieceBytesAre}. The two ends are different builds.");

    /// <summary>What the count a read asks a piece to hold is, as a refusal of one names it.</summary>
    private const string PieceBytesAre = "how many bytes a piece of a file holds";

    /// <summary>What mark a <see cref="Create"/> request asks for, spelled as the enum's own name.</summary>
    /// <param name="arguments">The request's arguments, the copy's root first.</param>
    /// <exception cref="HarnessException">The request names a mark this build cannot serve.</exception>
    /// <remarks>
    /// A request naming no mark is a complete copy: that is what every request meant before a mark
    /// was carried, and reading it as anything else would turn a finished copy into one that still
    /// needs somebody's permission.
    /// <para>
    /// A mark that is spelled and is not one of those a copy can carry is refused rather than
    /// read as complete. <see cref="Enum.TryParse{TEnum}(string, bool, out TEnum)"/> answers yes to
    /// any number, so <c>"7"</c> and <c>"0"</c> both parse - to no member, and to None - and writing
    /// either down would fail as a defect in this tool rather than name the cause. It means the two
    /// ends are different builds, which the version check should already have refused — the same
    /// reason an unknown operation is named rather than passed over.
    /// </para>
    /// </remarks>
    public static CopyMark MarkIn(IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);

        if (arguments.Count <= 1 || arguments[1].Length == 0)
        {
            return CopyMark.Complete;
        }

        return Enum.TryParse<CopyMark>(arguments[1], ignoreCase: false, out var mark)
            && mark is CopyMark.Complete or CopyMark.AdoptionStopped or CopyMark.Unfinished
                ? mark
                : throw DifferentBuilds($"'{arguments[1]}' is not a mark this build can record, so how '{arguments[0]}' "
                    + "came to be, or whether its last sync finished, would be written down wrong. The two ends are "
                    + "different builds.");
    }

    /// <summary>
    /// What a <see cref="Create"/> request says, after the mark, of the reading a finished copy holds: the run that read
    /// it, the commit, each <see cref="Nothing"/> where there is none, then the count of uncommitted changes, and last the
    /// tree it was read from, the machine whose tree it is and its place on the Windows machine it lies on
    /// (<see cref="CopiedFrom.Place"/>), each after the tree <see cref="Nothing"/> where there is none, where a tree is named.
    /// </summary>
    /// <param name="reading">The reading.</param>
    /// <param name="from">
    /// The tree it was read from, as the machine asking spells it, that machine and the tree's place on Windows; none leaves
    /// all three out.
    /// </param>
    public static IReadOnlyList<string> Recording(CopyReading reading, CopiedFrom? from)
    {
        ArgumentNullException.ThrowIfNull(reading);

        IReadOnlyList<string> recorded = [reading.ReadBy ?? Nothing, reading.Commit ?? Nothing, reading.UncommittedChanges.ToString(CultureInfo.InvariantCulture)];

        return from is { Tree.Length: > 0 } ? [.. recorded, from.Tree, from.Machine ?? Nothing, from.Place ?? Nothing] : recorded;
    }

    /// <summary>
    /// The tree, the machine whose tree it is and its place on Windows, a <see cref="Create"/> request that records a reading
    /// names, as <see cref="Recording"/> spelled them last; none where it names none, as a build from before the tree was
    /// carried sends it, no machine where it names the tree alone, as one from before the machine was, and no place where it
    /// names none after the machine, as one from before the place was.
    /// </summary>
    /// <param name="arguments">The request's arguments, the copy's root first, then the mark.</param>
    public static CopiedFrom? FromIn(IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);

        string? Named(int at) => arguments.Count > at && arguments[at] is { Length: > 0 } named && named != Nothing ? named : null;

        return arguments.Count is 6 or 7 or 8 && arguments[5].Length > 0
            ? new CopiedFrom(arguments[5], Named(6), Named(7))
            : null;
    }

    /// <summary>
    /// The reading a <see cref="Create"/> request records, as <see cref="Recording"/> spelled it after the mark; none
    /// where it carries none.
    /// </summary>
    /// <param name="arguments">The request's arguments, the copy's root first, then the mark.</param>
    /// <exception cref="HarnessException">
    /// It arrived in part, with a count that is no number, or beside a mark other than complete: the two ends are
    /// different builds.
    /// </exception>
    /// <remarks>
    /// Refused rather than read as no reading: a finished copy recorded without the reading it holds reads, to the leg
    /// that finds it, as another run's.
    /// </remarks>
    public static CopyReading? ReadingIn(IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);

        if (arguments.Count <= 2)
        {
            return null;
        }

        // Five where the build asking sends no tree - one from before it was carried - six where it sends the tree alone,
        // seven where it sends the machine whose tree it is too, and eight where it sends the tree's place on Windows as well.
        if (arguments.Count is not (5 or 6 or 7 or 8)
            || MarkIn(arguments) != CopyMark.Complete
            || !int.TryParse(arguments[4], NumberStyles.None, CultureInfo.InvariantCulture, out var changes))
        {
            throw DifferentBuilds($"The reading '{arguments[0]}' was to be marked as holding arrived in a shape this build cannot read: a "
                + "complete mark, then the run, the commit, a count of uncommitted changes, the tree it was read from, its machine and its place on Windows. The "
                + "two ends are different builds.");
        }

        return new CopyReading(Given(arguments, 2, Create), Given(arguments, 3, Create), changes);
    }

    /// <summary>
    /// Writes one file into the copy: <c>write &lt;root&gt; &lt;path&gt; &lt;its hash&gt; &lt;whether it can be run&gt; &lt;content&gt;</c>,
    /// checked against the hash its sender took of it as a piece is (<see cref="WrittenIn"/>).
    /// </summary>
    public const string Write = "write";

    /// <summary>
    /// Writes several files into the copy, in one request: after the copy's root, each file's path, its hash, whether it can be run (<see cref="RunsWord"/>), then its content,
    /// each checked against its hash as a piece is (<see cref="CarriedFiles"/>).
    /// </summary>
    /// <remarks>
    /// One request is one session on a host reached over ssh, and a session costs what opening one costs:
    /// a connection, an authentication, and whatever the far side's login profile does. Measured on a
    /// consumer's first sync of a worktree's copy, a file at a time opened 2,446 of them and ran 1,136
    /// seconds before the host slept mid-sync and the legs were left unavailable. A tree is thousands of
    /// files, and a copy per worktree makes a first full sync the ordinary case rather than a rare one.
    /// </remarks>
    public const string WriteMany = "write-many";

    /// <summary>
    /// The most content one batched write carries, in bytes, counted before encoding - and the most one piece of a file
    /// larger than that carries, whichever way it crosses.
    /// </summary>
    /// <remarks>
    /// Both ends hold a batch or a piece whole - encoded here, decoded there - so this bounds the memory a sync spends
    /// at once and the line a request is read as, and never what a file may be. It is a budget somebody chose, not a
    /// limit of the format: large enough that a tree of ordinary source files crosses in tens of requests rather than
    /// thousands, and small enough to be unremarkable on the smallest machine a leg runs on. A file larger than this
    /// crosses on its own, a piece to a request (<see cref="WritePiece"/>, <see cref="Read"/>), however large it is: held
    /// whole inside one request, the largest that could cross was one whose base64 a single string holds, about 767 MiB.
    /// </remarks>
    public const long LargestBatch = 8L * 1024 * 1024;

    /// <summary>
    /// The most files one batched write carries, however small they are, so that the overhead of a
    /// request is amortised without a batch of tiny files growing unbounded in entries.
    /// </summary>
    public const int MostFilesInABatch = 512;

    /// <summary>
    /// Makes the copy's git index hold exactly the files the sync placed there: <c>index &lt;root&gt;</c>, then for each whether
    /// it can be run and its path, and for each submodule the commit it is at and its path (<see cref="Indexing"/>,
    /// <see cref="Indexed"/>).
    /// </summary>
    public const string Index = "index";

    /// <summary>
    /// Reports what the copy holds at each directory asked about as a submodule's: <c>inspect-submodules &lt;root&gt;</c>, then
    /// for each its path, how many words follow, and what <see cref="Asking"/> spells of what is asked of it, answered with a
    /// <see cref="SubmodulesAnswer"/>.
    /// </summary>
    public const string InspectSubmodules = "inspect-submodules";

    /// <summary>
    /// Keeps pieces of the packs a copy's submodules lack, each in its submodule's own repository, made where there is none:
    /// <c>submodule-history &lt;root&gt;</c>, then for each its submodule's path, how that names its objects, the pack, the
    /// bytes before the piece, its hash and its content.
    /// </summary>
    public const string SubmoduleHistory = "submodule-history";

    /// <summary>
    /// Makes each submodule of the copy a repository of its own at its commit, its index holding its files:
    /// <c>place-submodules &lt;root&gt;</c>, then for each its path, how it names its objects, the pack to take and the commit
    /// it leaves out, or <see cref="Nothing"/>, and - each after how many words it is - what <see cref="Asking"/> spells of the
    /// history to take and what <see cref="Indexing"/> spells of its index; answered with a <see cref="SubmodulesPlacedAnswer"/>.
    /// </summary>
    public const string PlaceSubmodules = "place-submodules";

    /// <summary>
    /// Removes the repository a sync made for each submodule the tree no longer has: <c>remove-submodules &lt;root&gt;</c>,
    /// then each one's path.
    /// </summary>
    public const string RemoveSubmodules = "remove-submodules";

    /// <summary>What says a file a request carries is one that can be run.</summary>
    public const string Runs = "runs";

    /// <summary>What says a file a request carries is one that cannot be run.</summary>
    public const string RunsNot = "runs-not";

    /// <summary>The word a request says whether a file can be run by: <see cref="Runs"/>, <see cref="RunsNot"/>, or <see cref="Nothing"/> where nothing says.</summary>
    /// <param name="executable">Whether it can be run; null where nothing says.</param>
    public static string RunsWord(bool? executable) => executable switch
    {
        true => Runs,
        false => RunsNot,
        null => Nothing,
    };

    /// <summary>What <paramref name="word"/> says of whether the file at <paramref name="path"/> can be run (<see cref="RunsWord"/>).</summary>
    /// <exception cref="HarnessException">It is none of the words: the two ends are different builds.</exception>
    private static bool? RunsIn(string word, string path) => word switch
    {
        Runs => true,
        RunsNot => false,
        Nothing => null,
        _ => throw DifferentBuilds($"Whether '{path}' can be run arrived in a shape this build cannot read: '{word}', where it is '{Runs}', '{RunsNot}' or "
            + $"'{Nothing}'. The two ends are different builds."),
    };

    /// <summary>
    /// Refuses, before anything of a plan is carried, the first path of it the copy's machine would refuse to join to its
    /// root (<see cref="ISyncTransport.AdmitAsync"/>): <c>admit &lt;root&gt;</c>, then each path the plan acts on.
    /// </summary>
    public const string Admit = "admit";

    /// <summary>
    /// Answers which of some names the file system the copy is on takes for one (<see cref="ISyncTransport.TakenForOneAsync"/>,
    /// <see cref="SyncTakenAnswer"/>): <c>taken-for-one &lt;root&gt;</c>, then each name.
    /// </summary>
    public const string TakenForOne = "taken-for-one";

    /// <summary>
    /// Deletes files from the copy: <c>delete &lt;root&gt;</c>, then each file's path. Answered a line to a file, in order, as
    /// each is deleted or refused (<see cref="SyncDeletedAnswer"/>), so the machine that asked knows of each made before a
    /// connection was lost.
    /// </summary>
    public const string Delete = "delete";

    /// <summary>
    /// The files of <paramref name="paths"/>, from <paramref name="first"/> on, that one <see cref="Delete"/> request asks
    /// deleted: as many as its size takes - their paths no more than <paramref name="mostBytes"/> together - and one at
    /// the least. However many files a tree lost, they cross in as few requests as their paths' bytes fill.
    /// </summary>
    /// <param name="paths">Every file to delete, in order.</param>
    /// <param name="first">The first of them not yet asked.</param>
    /// <param name="mostBytes">The most bytes a request to the copy carries (<see cref="ISyncTransport.PieceBytes"/>).</param>
    /// <param name="most">How many to ask at most, where an earlier request ended before it was served whole.</param>
    public static IReadOnlyList<string> DeletedTogether(IReadOnlyList<string> paths, int first, int mostBytes, int most = int.MaxValue)
    {
        ArgumentNullException.ThrowIfNull(paths);

        var together = new List<string>();
        var held = 0L;

        for (var at = first; at < paths.Count && together.Count < most; at++)
        {
            held += Encoding.UTF8.GetByteCount(paths[at]);

            if (together.Count > 0 && held > mostBytes)
            {
                break;
            }

            together.Add(paths[at]);
        }

        return together;
    }

    /// <summary>
    /// Removes directories of the copy that hold nothing once its deletions are done: <c>prune &lt;root&gt;</c>, then for each
    /// <see cref="PruneEmptied"/> or <see cref="PruneHollow"/> and its path (<see cref="Pruning"/>, <see cref="Pruned"/>).
    /// </summary>
    public const string Prune = "prune";

    /// <summary>
    /// Renames directories of the copy to the tree's spelling, in order: <c>respell &lt;root&gt;</c>, then for each way its
    /// path as the copy spells it and as the tree does (<see cref="Respelling"/>, <see cref="Respelt"/>).
    /// </summary>
    public const string Respell = "respell";

    /// <summary>What starts a directory a <see cref="Prune"/> request carries that this sync's deletions emptied.</summary>
    public const string PruneEmptied = "emptied";

    /// <summary>
    /// What starts a directory a <see cref="Prune"/> request carries that held nothing at all as the copy was read
    /// (<see cref="SyncManifest.Hollow"/>).
    /// </summary>
    public const string PruneHollow = "hollow";

    /// <summary>
    /// Reads one piece of a file out of the copy, through no link the copy holds:
    /// <c>read &lt;root&gt; &lt;path&gt; &lt;bytes before it&gt; &lt;most bytes&gt;</c>. Answered with the file's length, its
    /// hash where the piece starts it, and the piece's own hash (<see cref="SyncFileAnswer"/>), the piece's bytes following.
    /// </summary>
    public const string Read = "read";

    /// <summary>
    /// Reads one piece of a file a pull brings back out of the copy, as <see cref="Read"/> does: the links along its path
    /// followed as it is spelt, never into a place the request hides (<see cref="ISyncTransport.PullFileAsync"/>) - what
    /// <see cref="Read"/> takes, then <see cref="Hiding"/>'s words for the places <see cref="Hidden"/> answered.
    /// </summary>
    public const string Pull = "pull";

    /// <summary>
    /// Answers the places no read of a pull out of the copy reaches, once for the pull (<see cref="ISyncTransport.HiddenAsync"/>):
    /// <c>hidden &lt;root&gt;</c>, then <see cref="Hiding"/>'s words for the places of the machine that asks this host
    /// reaches. Answered with the places the host's isolation hides, by the spellings it judged them by, and those, as the
    /// host reaches them (<see cref="SyncHiddenAnswer"/>); refused where a place the host's isolation would hide is one no
    /// reader can tell, or one whose spellings cannot all be told.
    /// </summary>
    public const string Hidden = "hidden";

    /// <summary>
    /// Answers what is mounted where the copy is read, as the host lists it for the process reading it
    /// (<see cref="ISyncTransport.MountsAsync"/>): <c>mounts &lt;root&gt;</c>. Answered with the list, or why it could not be
    /// read (<see cref="SyncMountsAnswer"/>).
    /// </summary>
    public const string Mounts = "mounts";

    /// <summary>What stands before the places a request hides, so a request hiding none is told from one asking no hiding.</summary>
    public const string HidingFollows = "hiding";

    /// <summary>What says a place a request hides is a directory, before its path.</summary>
    public const string HiddenDirectory = "directory";

    /// <summary>What says a place a request hides is a file, before its path.</summary>
    public const string HiddenFile = "file";

    /// <summary>
    /// The words a request carries the places it hides in: <see cref="HidingFollows"/>, then each place as whether it is a
    /// directory or a file and its path, each an argument of its own.
    /// </summary>
    /// <param name="hidden">The places.</param>
    public static IReadOnlyList<string> Hiding(IReadOnlyList<IsolatedPath> hidden)
    {
        ArgumentNullException.ThrowIfNull(hidden);

        return [HidingFollows, .. hidden.SelectMany(place => new[] { place.Directory ? HiddenDirectory : HiddenFile, place.Path })];
    }

    /// <summary>
    /// The places a request hides, as <see cref="Hiding"/> spells them from <paramref name="at"/> on, or
    /// <see langword="null"/> where it carries nothing there, asking no hiding.
    /// </summary>
    /// <param name="arguments">The request's arguments, the copy's root first.</param>
    /// <param name="at">Where the words start.</param>
    /// <param name="operation">The operation, for the refusal.</param>
    /// <exception cref="HarnessException">The words are in no shape <see cref="Hiding"/> writes: the two ends are different builds.</exception>
    public static IReadOnlyList<IsolatedPath>? HidingIn(IReadOnlyList<string> arguments, int at, string operation)
    {
        ArgumentNullException.ThrowIfNull(arguments);

        if (arguments.Count <= at)
        {
            return null;
        }

        var words = arguments.Skip(at + 1).ToList();

        return arguments[at] == HidingFollows
            && words.Count % 2 == 0
            && words.Chunk(2).All(place => place[0] is HiddenDirectory or HiddenFile && place[1].Length > 0)
            ? [.. words.Chunk(2).Select(place => new IsolatedPath(place[1], place[0] == HiddenDirectory))]
            : throw DifferentBuilds($"sync operation '{operation}' was given the places it hides in a shape this build cannot read: "
                + $"{ReportText.Counted(arguments.Count - at, "argument")} after what it acts on, where '{HidingFollows}' starts them and each "
                + $"is '{HiddenDirectory}' or '{HiddenFile}' then its path. The two ends are different builds.");
    }

    /// <summary>
    /// Keeps one piece of a file aside in the copy until the whole of it has arrived and is put in place
    /// (<see cref="PlacePieces"/>): <c>write-piece &lt;root&gt; &lt;path&gt; &lt;bytes before it&gt; &lt;its hash&gt;
    /// &lt;content&gt; &lt;the whole file's hash&gt;</c>. A piece at the start begins the file again; any other follows what arrived before it.
    /// </summary>
    public const string WritePiece = "write-piece";

    /// <summary>
    /// Answers what is kept of a file whose carrying a lost connection left part way (<see cref="ISyncTransport.BeginPiecesAsync"/>):
    /// <c>begin-pieces &lt;root&gt; &lt;path&gt; &lt;length&gt; &lt;hash&gt; &lt;bytes of a piece&gt;</c>, answered with a <see cref="PiecesHeld"/>.
    /// </summary>
    public const string BeginPieces = "begin-pieces";

    /// <summary>
    /// Answers the hashes of a file's first pieces (<see cref="ISyncTransport.HashPiecesAsync"/>): <c>hash-pieces &lt;root&gt; &lt;path&gt;
    /// &lt;bytes of a piece&gt; &lt;how many&gt;</c>, then <see cref="Hiding"/>'s words where a pull asks, answered with a <see cref="PiecesHeld"/>.
    /// </summary>
    public const string HashPieces = "hash-pieces";

    /// <summary>
    /// Reads the first pieces of several files for a pull, one after another (<see cref="ISyncTransport.PullFilesAsync"/>):
    /// <c>pull-many &lt;root&gt; &lt;bytes of a piece&gt; &lt;how many files&gt; &lt;paths&gt;</c>, then <see cref="Hiding"/>'s words, each
    /// answered with a <see cref="SyncFileAnswer"/> and its content's lines, until a piece's bytes are answered.
    /// </summary>
    public const string PullMany = "pull-many";

    /// <summary>
    /// Answers what is kept of a pack of history whose carrying a lost connection left part way
    /// (<see cref="ISyncTransport.BeginHistoryAsync"/>): <c>begin-history &lt;root&gt; &lt;submodule or none&gt; &lt;pack&gt; &lt;length&gt;
    /// &lt;bytes of a piece&gt;</c>, answered with a <see cref="PiecesHeld"/>.
    /// </summary>
    public const string BeginHistory = "begin-history";

    /// <summary>
    /// Puts a file whose pieces have all arrived in place, once what they hold together is what the file is said to hold:
    /// <c>place-pieces &lt;root&gt; &lt;path&gt; &lt;length&gt; &lt;hash&gt;</c>, answered with a <see cref="PiecesPlaced"/>.
    /// </summary>
    public const string PlacePieces = "place-pieces";

    /// <summary>
    /// Removes the pieces of a file kept aside, where carrying it stopped before it was put in place:
    /// <c>drop-pieces &lt;root&gt; &lt;path&gt;</c>.
    /// </summary>
    public const string DropPieces = "drop-pieces";

    /// <summary>
    /// Lists the files below one directory of the copy, each with its size, for a pull that names the directory
    /// (<see cref="ISyncTransport.ListFilesAsync"/>): <c>list &lt;root&gt; &lt;directory&gt;</c>, then <see cref="Hiding"/>'s
    /// words for the places <see cref="Hidden"/> answered - the links along its path followed as it is spelt, never into a
    /// place the request hides; where it carries none, through no link at all.
    /// </summary>
    public const string List = "list";

    /// <summary>Removes a whole copy the harness made, as deleting the worktree it holds asks.</summary>
    public const string RemoveCopy = "remove-copy";

    /// <summary>
    /// Lists the worktree copies kept beside the main copy its root names, each with what its marker says and how
    /// much its files hold, as listing a repository's worktrees with their hosts asks.
    /// </summary>
    public const string ListCopies = "list-copies";

    /// <summary>
    /// Reads the marker of the one copy its root names - what it says of how the copy came to be, or why it cannot be read -
    /// and of what an earlier removal of it left aside, as a removal of that copy asks before any of it goes:
    /// <c>read-marker &lt;root&gt;</c>, and <see cref="Weigh"/> after it to say what each holds too, as the removal's dry run
    /// asks. No other copy is looked at.
    /// </summary>
    public const string ReadMarker = "read-marker";

    /// <summary>What follows the root where <see cref="ReadMarker"/> is to weigh the copy as well.</summary>
    public const string Weigh = "weigh";

    /// <summary>Whether a <see cref="ReadMarker"/> request asks what the copy's files hold too.</summary>
    /// <param name="arguments">The request's arguments, the copy's root first.</param>
    /// <exception cref="HarnessException">The request carries something else after its root: the two ends are different builds.</exception>
    public static bool Weighs(IReadOnlyList<string> arguments) => Follows(ReadMarker, arguments, Weigh);

    /// <summary>
    /// Removes the mutation workers kept in the tree its root names - none where that tree is not there - as removing
    /// the tree's copy asks first: <c>remove-workers &lt;root&gt;</c>, and <see cref="MeasureOnly"/> after it to say what
    /// would go and remove nothing.
    /// </summary>
    public const string RemoveWorkers = "remove-workers";

    /// <summary>What follows the root where <see cref="RemoveWorkers"/> is only to measure.</summary>
    public const string MeasureOnly = "measure";

    /// <summary>Whether a <see cref="RemoveWorkers"/> request asks only to measure.</summary>
    /// <param name="operation">The operation asked.</param>
    /// <param name="arguments">The request's arguments, the tree's root first.</param>
    /// <exception cref="HarnessException">
    /// The request carries something else after its root: the two ends are different builds, and one that removed where
    /// the other asked for something it does not know would remove what nobody asked it to.
    /// </exception>
    public static bool MeasuresOnly(string operation, IReadOnlyList<string> arguments) => Follows(operation, arguments, MeasureOnly);

    /// <summary>Whether <paramref name="word"/> follows the root in a request of <paramref name="operation"/>, which takes it there or nothing.</summary>
    /// <param name="operation">The operation asked.</param>
    /// <param name="arguments">The request's arguments, its root first.</param>
    /// <param name="word">The one word the operation takes after its root.</param>
    /// <exception cref="HarnessException">Something else follows the root: the two ends are different builds.</exception>
    private static bool Follows(string operation, IReadOnlyList<string> arguments, string word)
    {
        ArgumentNullException.ThrowIfNull(arguments);

        if (arguments.Count <= 1)
        {
            return false;
        }

        return string.Equals(arguments[1], word, StringComparison.Ordinal)
            ? true
            : throw DifferentBuilds(
                $"sync operation '{operation}' takes '{word}' after its root, or nothing; it was given '{arguments[1]}'. The two ends are different builds.");
    }

    /// <summary>
    /// The piece of a file a <see cref="WritePiece"/> request carries, checked against the hash its sender took of it: after
    /// the copy's root, the file's path, how many bytes of it come before the piece, the piece's hash, its content's
    /// base64, and the hash of the whole file.
    /// </summary>
    /// <param name="arguments">The request's arguments, the copy's root first.</param>
    /// <exception cref="HarnessException">
    /// It arrived in another shape, or its content is not base64 - the two ends are different builds - or it arrived
    /// otherwise than it was sent, said naming the piece (<see cref="PieceChanged"/>, <see cref="ArrivedOtherwise"/>).
    /// </exception>
    public static SyncPieceWrite PieceIn(IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);

        // Read as a pack's piece is, and beside it what the pieces are kept under.
        return arguments.Count == 6
            ? PieceOf([.. arguments.Take(5)], "The piece of a file to write", "its file's path", PieceStartsAt) with { Whole = arguments[5] }
            : throw DifferentBuilds($"The piece of a file to write arrived in a shape this build cannot read: {ReportText.Counted(arguments.Count - 1, "argument")} "
                + "after the copy's root, where a piece is its file's path, the bytes before it, its hash, its content and the hash of the whole file. The two ends are different builds.");
    }

    /// <summary>
    /// The piece of a pack of history a <see cref="HistoryPiece"/> request carries, checked as a piece of a file is
    /// (<see cref="PieceIn"/>), its pack's name where a file's path is.
    /// </summary>
    /// <param name="arguments">The request's arguments, the copy's root first.</param>
    /// <exception cref="HarnessException">As <see cref="PieceIn"/> says, the pack named for the file.</exception>
    public static SyncPieceWrite HistoryPieceIn(IReadOnlyList<string> arguments)
        => PieceOf(arguments, "The piece of a pack of history to keep", "its pack's name", "how many bytes of a pack came before a piece of it");

    /// <summary>The one reading of a piece a request carries: a file's, or a pack of history's.</summary>
    /// <param name="arguments">The request's arguments, the copy's root first.</param>
    /// <param name="what">What arrived, as the refusal of another shape begins.</param>
    /// <param name="named">What names what it is a piece of, as that refusal says.</param>
    /// <param name="startsAt">What the count of where it starts is, as the refusal of one names it.</param>
    private static SyncPieceWrite PieceOf(IReadOnlyList<string> arguments, string what, string named, string startsAt)
    {
        ArgumentNullException.ThrowIfNull(arguments);

        if (arguments.Count != 5)
        {
            throw DifferentBuilds($"{what} arrived in a shape this build cannot read: {ReportText.Counted(arguments.Count - 1, "argument")} "
                + $"after the copy's root, where a piece is {named}, the bytes before it, its hash and its content. The two "
                + "ends are different builds.");
        }

        var offset = BytesIn(arguments[2], startsAt);

        return new SyncPieceWrite(arguments[1], offset, Arrived(arguments[1], offset, arguments[3], arguments[4]));
    }

    /// <summary>
    /// The file a <see cref="Write"/> request carries, checked against the hash its sender took of it as a piece is: after the
    /// copy's root, its path, its hash, whether it can be run (<see cref="RunsWord"/>) and its content's base64.
    /// </summary>
    /// <param name="arguments">The request's arguments, the copy's root first.</param>
    /// <exception cref="HarnessException">
    /// It arrived in another shape, or its content is not base64 - the two ends are different builds - or it arrived
    /// otherwise than it was sent, said naming the file (<see cref="PieceChanged"/>, <see cref="ArrivedOtherwise"/>).
    /// </exception>
    public static SyncFileContent WrittenIn(IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);

        if (arguments.Count != 5)
        {
            throw DifferentBuilds($"The file to write arrived in a shape this build cannot read: {ReportText.Counted(arguments.Count - 1, "argument")} "
                + "after the copy's root, where it is its path, its hash, whether it can be run and its content. The two ends are different builds.");
        }

        return new SyncFileContent(arguments[1], Arrived(arguments[1], offset: null, arguments[2], arguments[4]), RunsIn(arguments[3], arguments[1]));
    }

    /// <summary>
    /// The bytes <paramref name="content"/> carries of <paramref name="relativePath"/> - the piece at <paramref name="offset"/>,
    /// or the whole file where that is null - decoded, and checked against <paramref name="sent"/>, the hash its sender took of
    /// them: the one decoding and the one check of what a request carries into a copy, whichever it is. Decoded here rather
    /// than where the request is served, so a file that did not survive the journey is named and said as a transfer this
    /// build cannot read: left to the runtime it is a <see cref="FormatException"/>, which every command reports as a defect
    /// in this tool, naming no file of a batch of hundreds.
    /// </summary>
    /// <exception cref="HarnessException">
    /// Its content is not base64, so the two ends are different builds; or it arrived otherwise than it was sent
    /// (<see cref="ArrivedOtherwise"/>).
    /// </exception>
    private static byte[] Arrived(string relativePath, long? offset, string sent, string content)
    {
        byte[] bytes;

        try
        {
            bytes = Convert.FromBase64String(content);
        }
        catch (FormatException ex)
        {
            throw DifferentBuilds($"'{relativePath}' arrived in a shape this build cannot read: {ReportText.Sentence(ex.Message)} The two ends "
                + "are different builds.");
        }

        return PieceChanged(relativePath, offset, bytes, sent, "the machine that sent it and this host") is { } changed
            ? throw ArrivedOtherwise(changed)
            : bytes;
    }

    /// <summary>What where a piece of a file starts is, as a refusal of one names it.</summary>
    public const string PieceStartsAt = "how many bytes of a file came before a piece of it";

    /// <summary>
    /// The file a <see cref="PlacePieces"/> request puts in place, and what it is said to hold: after the copy's root, its
    /// path, how many bytes it holds, their hash and whether it can be run (<see cref="RunsWord"/>).
    /// </summary>
    /// <param name="arguments">The request's arguments, the copy's root first.</param>
    /// <exception cref="HarnessException">It arrived in another shape: the two ends are different builds.</exception>
    public static (string Path, FileContent Whole, bool? Executable) PlacedIn(IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);

        if (arguments.Count != 5)
        {
            throw DifferentBuilds($"The file to put in place arrived in a shape this build cannot read: {ReportText.Counted(arguments.Count - 1, "argument")} "
                + "after the copy's root, where it is its path, how many bytes it holds, their hash and whether it can be run. The two ends are different builds.");
        }

        return (arguments[1], new FileContent(BytesIn(arguments[2], "how many bytes a file holds"), arguments[3]), RunsIn(arguments[4], arguments[1]));
    }

    /// <summary>
    /// What refuses a piece of a file - or a whole file written in one request - whose bytes hash otherwise than the side that
    /// read them said they do, naming the piece - the journey between the two changed it, and nothing of it is kept - or
    /// <see langword="null"/> where it hashes as it was read. Each piece of a file, and each file written whole, is checked so
    /// as it arrives, whichever way it crosses, before anything is done with it, and refused by whichever side it arrived at
    /// as what arrived otherwise than it was sent: the connection's, never a command's failure (<see cref="ArrivedOtherwise"/>
    /// where it arrived at a host, <see cref="Hosts.HostOutages.ArrivedOtherwise"/> where it arrived here).
    /// </summary>
    /// <param name="relativePath">The file, relative to the copy's root.</param>
    /// <param name="offset">How many bytes of the file come before the piece; null where the bytes are the whole file.</param>
    /// <param name="bytes">The piece, as it arrived.</param>
    /// <param name="sent">The hash the side that read it took of it, before it was encoded and sent.</param>
    /// <param name="between">The two ends it crossed between, as the refusal names them: "ssh vps and here".</param>
    public static string? PieceChanged(string relativePath, long? offset, ReadOnlySpan<byte> bytes, string sent, string between)
    {
        var arrived = FileContentHash.Of(bytes);

        if (string.Equals(arrived, sent, StringComparison.Ordinal))
        {
            return null;
        }

        var what = offset is { } at
            ? $"its piece of {ReportText.Counted(bytes.Length, "byte")} at byte {at.ToString(CultureInfo.InvariantCulture)} was"
            : $"its {ReportText.Counted(bytes.Length, "byte")} were";

        return $"'{relativePath}' changed between {between}: {what} read as {sent} and arrived as {arrived}. Nothing of it was kept.";
    }

    /// <summary>
    /// The one maker of the refusal of something carried into a copy that arrived otherwise than it was
    /// sent - a piece, or a file written whole, whose bytes hash otherwise than its sender said (<see cref="PieceChanged"/>),
    /// a piece that does not follow what arrived before it, pieces that do not make the whole they were sent as
    /// (<see cref="ArrivingPieces"/>, <see cref="LocalSyncTransport.PlacePiecesAsync"/>), a file, whole or from its pieces,
    /// that reads back otherwise where it landed (<see cref="LocalSyncTransport.WriteFileAsync"/>) - marked so
    /// (<see cref="HarnessException.ArrivedOtherwise"/>). No
    /// command failed: where it arrived at a host, its agent answers it as what it is (<see cref="ArrivedOtherwisePrefix"/>)
    /// and the machine that sent it ends the request as the connection's, tried again as a host lost is
    /// (<see cref="Hosts.HostOutages.ArrivedOtherwise"/>); where it arrived on this machine, what the harness kept of it
    /// there was not what it wrote, a file failure the harness met (<see cref="HarnessExit.FileFailed"/>).
    /// </summary>
    /// <param name="said">What arrived otherwise, and how, as sentences of their own.</param>
    public static HarnessException ArrivedOtherwise(string said) => new(HarnessExit.FileFailed, said) { ArrivedOtherwise = true };

    /// <summary>
    /// The line a host's agent answers a request with whose carrying arrived otherwise than it was sent
    /// (<see cref="ArrivedOtherwise"/>), in place of its answer: marked as an answer is, so nothing else the command prints
    /// is taken for it, and apart from every answer, so no answer of an operation is ever read as it - the refusal's words
    /// after it, as JSON text.
    /// </summary>
    public const string ArrivedOtherwisePrefix = "sync-serve-arrived-otherwise ";

    /// <summary>The line that answers <paramref name="said"/> as what arrived otherwise than it was sent (<see cref="ArrivedOtherwisePrefix"/>).</summary>
    /// <param name="said">The refusal's words, as its one maker made them.</param>
    public static string ArrivedOtherwiseLine(string said) => ArrivedOtherwisePrefix + JsonSerializer.Serialize(said, JsonOptions);

    /// <summary>
    /// The words <paramref name="line"/> answers as what arrived otherwise than it was sent (<see cref="ArrivedOtherwiseLine"/>);
    /// <see langword="null"/> where it is no such line.
    /// </summary>
    /// <param name="line">A line the far side printed.</param>
    /// <exception cref="HarnessException">Its words are no JSON text: the two ends are different builds (<see cref="Unreadable"/>).</exception>
    public static string? ArrivedOtherwiseIn(string line)
    {
        if (line is null || !line.StartsWith(ArrivedOtherwisePrefix, StringComparison.Ordinal))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<string>(line.AsSpan(ArrivedOtherwisePrefix.Length), JsonOptions)
                ?? throw Unreadable("what arrived otherwise than it was sent was answered as none, which no build of this tool gives.");
        }
        catch (JsonException ex)
        {
            throw Unreadable(ex.Message, ex);
        }
    }

    /// <summary>How an answer is written, and read back, so both ends agree without guessing.</summary>
    public static JsonSerializerOptions JsonOptions { get; } = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,

        // An enum crosses as its name, the same spelling a request carries it in. As a number it
        // would be two spellings of one thing on one wire, and its meaning would depend on the
        // order the members happen to be declared in — so inserting one would silently change what
        // every older answer means. A name this build does not know fails the read, which is what
        // the two ends being different builds should do.
        Converters = { new JsonStringEnumConverter() },

        // A shape one end does not recognise is a hard failure rather than silent data loss, as it
        // is everywhere else this tool reads JSON, what a record makes of its own members and never
        // sends included.
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        TypeInfoResolver = new DefaultJsonTypeInfoResolver { Modifiers = { Configuration.IgnoredMembers.Remove } },

        // At any depth (JsonDepth): an answer is refused for what its shape cannot hold, never for how deep it nests.
        MaxDepth = JsonDepth.Unbounded,
    };

    /// <summary>
    /// The line an answer is written on, marked so it is told apart from anything else the command
    /// prints. Without the mark a diagnostic written to the same stream would be parsed as the answer.
    /// </summary>
    public const string AnswerPrefix = "sync-serve-answer ";

    /// <summary>
    /// The lines a file read on the far side follows its answer with, each carrying the next piece of its content as base64:
    /// marked as the answer is, so nothing else the command prints is taken for a piece of the file.
    /// </summary>
    /// <remarks>
    /// A line at a time, so the machine that asked decodes the file as it arrives and never holds it as text: as one line
    /// inside its answer, one 64 MiB file left the machine that read it holding 2 GiB, in copies of that line.
    /// </remarks>
    public const string ContentPrefix = "sync-serve-content ";

    /// <summary>
    /// The files a batched write carries, each checked against the hash its sender took of it as a piece is: after the copy's
    /// root, each file's path, its hash, whether it can be run (<see cref="RunsWord"/>), then its content's base64.
    /// </summary>
    /// <param name="arguments">The request's arguments, the copy's root first.</param>
    /// <exception cref="HarnessException">
    /// The request carries no file, or a file without its hash, whether it can be run or its content, or a content that is not base64: the two ends are
    /// different builds. Or one arrived otherwise than it was sent, said naming it (<see cref="ArrivedOtherwise"/>).
    /// </exception>
    /// <remarks>
    /// Refused rather than read as fewer files: a batch read short would write less than it was sent and answer as though
    /// every file in it had crossed, and the sync would go on to call the copy current. Every file is read and checked before
    /// any is written, so a batch one file of which arrived otherwise writes nothing.
    /// </remarks>
    public static IReadOnlyList<SyncFileContent> CarriedFiles(IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);

        if (arguments.Count < 5 || (arguments.Count - 1) % 4 != 0)
        {
            throw DifferentBuilds($"The files to write arrived in a shape this build cannot read: {ReportText.Counted(arguments.Count - 1, "argument")} "
                + "after the copy's root, where each file is its path, its hash, whether it can be run, then its content. The two ends are different builds.");
        }

        return [.. arguments.Skip(1).Chunk(4).Select(file => new SyncFileContent(file[0], Arrived(file[0], offset: null, file[1], file[3]), RunsIn(file[2], file[0])))];
    }

    /// <summary>
    /// The arguments a <see cref="Write"/> or <see cref="WriteMany"/> request carries for one file after the copy's root: its
    /// path, the hash taken here of its bytes, which the far side checks them against as they arrive
    /// (<see cref="WrittenIn"/>, <see cref="CarriedFiles"/>), whether it can be run, then its content, encoded as the request is written.
    /// </summary>
    /// <param name="file">The file.</param>
    public static IEnumerable<HostArgument> Carrying(SyncFileContent file)
    {
        ArgumentNullException.ThrowIfNull(file);

        return [HostArgument.Of(file.Path), HostArgument.Of(FileContentHash.Of(file.Contents)), HostArgument.Of(RunsWord(file.Executable)), HostArgument.Carrying(file.Contents)];
    }

    /// <summary>The words an <see cref="Index"/> request carries after the copy's root: each file after whether it can be run, then each submodule after its commit.</summary>
    /// <param name="holds">What the index is to hold.</param>
    public static IEnumerable<string> Indexing(IndexHolds holds)
    {
        ArgumentNullException.ThrowIfNull(holds);

        return holds.Paths.SelectMany(path => new[] { RunsWord(holds.Executable.Contains(path)), path })
            .Concat(holds.Submodules.SelectMany(submodule => new[] { submodule.Value, submodule.Key }));
    }

    /// <summary>
    /// What an <see cref="Index"/> request carries after the copy's root (<see cref="Indexing"/>), each path one
    /// <see cref="CarriedPaths"/> admits: what stands before a submodule's is a commit's whole name, which is none of the
    /// words that stand before a file's.
    /// </summary>
    /// <param name="arguments">The request's arguments, the copy's root first.</param>
    /// <exception cref="HarnessException">They are in another shape, or a path is no way of names: the two ends are different builds.</exception>
    public static IndexHolds Indexed(IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);

        if (arguments.Count == 0 || (arguments.Count - 1) % 2 != 0)
        {
            throw DifferentBuilds($"The files to index arrived in a shape this build cannot read: {ReportText.Counted(arguments.Count - 1, "argument")} "
                + "after the copy's root, where each is whether it can be run then its path. The two ends are different builds.");
        }

        var submodules = arguments.Skip(1).Chunk(2).ToLookup(entry => GitObjectId.IsWhole(entry[0]));
        var files = submodules[false].ToList();
        var paths = CarriedPaths([arguments[0], .. files.Select(file => file[1])], "The files to index");
        var recorded = new Dictionary<string, string>(StringComparer.Ordinal);

        _ = CarriedPaths([arguments[0], .. submodules[true].Select(submodule => submodule[1])], "The submodules to index");

        foreach (var submodule in submodules[true])
        {
            recorded[submodule[1]] = submodule[0];
        }

        return new(paths, files.Where(file => RunsIn(file[0], file[1]) is true).Select(file => file[1]).ToHashSet(StringComparer.Ordinal), recorded);
    }

    /// <summary>The words a <see cref="Respell"/> request carries after the copy's root for <paramref name="directories"/>, in order.</summary>
    /// <param name="directories">The directories to rename, each below those before it.</param>
    public static IEnumerable<string> Respelling(IReadOnlyList<RespeltDirectory> directories)
    {
        ArgumentNullException.ThrowIfNull(directories);

        return directories.SelectMany(directory => new[] { directory.Path, directory.To });
    }

    /// <summary>The directories a <see cref="Respell"/> request carries after the copy's root (<see cref="Respelling"/>).</summary>
    /// <param name="arguments">The request's arguments, the copy's root first.</param>
    /// <param name="operation">The operation, as a refusal names it.</param>
    /// <exception cref="HarnessException">They are in another shape: the two ends are different builds.</exception>
    public static IReadOnlyList<RespeltDirectory> Respelt(IReadOnlyList<string> arguments, string operation)
    {
        ArgumentNullException.ThrowIfNull(arguments);

        var words = arguments.Skip(1).ToList();

        // Each way the same names in another spelling, each one name, read by the way's own test: no empty one, no NUL, none
        // that leads anywhere but below.
        return words.Count % 2 == 0 && words.Chunk(2).All(way => RespeltDirectory.Respells(way[0], way[1]))
            ? [.. words.Chunk(2).Select(way => new RespeltDirectory(way[0], way[1]))]
            : throw DifferentBuilds($"sync operation '{operation}' was given the directories it renames in a shape this build cannot read: "
                + $"{ReportText.Counted(words.Count, "argument")} after the copy's root, where each is a way as the copy spells it "
                + "then the same names in another spelling. The two ends are different builds.");
    }

    /// <summary>The words a <see cref="Prune"/> request carries after the copy's root for <paramref name="directories"/>, in order.</summary>
    /// <param name="directories">The directories to remove where they hold nothing.</param>
    public static IEnumerable<string> Pruning(IReadOnlyList<PrunedDirectory> directories)
    {
        ArgumentNullException.ThrowIfNull(directories);

        return directories.SelectMany(directory => new[] { directory.Hollow ? PruneHollow : PruneEmptied, directory.Path });
    }

    /// <summary>
    /// The directories a <see cref="Prune"/> request carries after the copy's root (<see cref="Pruning"/>): each path a way
    /// of names, read by the directory's own test as a plan's are made (<see cref="PrunedDirectory.Path"/>) - the removal
    /// then walks it as this system reads it and cuts its answer from the names it walked, so the two are one reading.
    /// </summary>
    /// <param name="arguments">The request's arguments, the copy's root first.</param>
    /// <param name="operation">The operation, as a refusal names it.</param>
    /// <exception cref="HarnessException">They are in another shape, or a path is no way of names: the two ends are different builds.</exception>
    public static IReadOnlyList<PrunedDirectory> Pruned(IReadOnlyList<string> arguments, string operation)
    {
        ArgumentNullException.ThrowIfNull(arguments);

        var words = arguments.Skip(1).ToList();

        if (words.Count % 2 != 0 || !words.Chunk(2).All(directory => directory[0] is PruneEmptied or PruneHollow))
        {
            throw Unread();
        }

        try
        {
            return [.. words.Chunk(2).Select(directory => new PrunedDirectory(directory[1], directory[0] == PruneHollow))];
        }
        catch (ArgumentException)
        {
            // A path that is no way of names, as the directory's own test reads it.
            throw Unread();
        }

        HarnessException Unread() => DifferentBuilds($"sync operation '{operation}' was given the directories it removes in a shape this build cannot read: "
            + $"{ReportText.Counted(words.Count, "argument")} after the copy's root, where each is '{PruneEmptied}' or "
            + $"'{PruneHollow}' then its path, each of its names one name. The two ends are different builds.");
    }

    /// <summary>
    /// The names a request carries after the copy's root - the paths a manifest withholds - each in turn. An empty one names
    /// nothing: a path pattern that is empty matches no path.
    /// </summary>
    /// <param name="arguments">The request's arguments, the copy's root first.</param>
    public static IReadOnlyList<string> Named(IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);

        return [.. arguments.Skip(1)];
    }

    /// <summary>
    /// The paths an index request (<see cref="Indexed"/>), an admission (<see cref="Admit"/>), a question of which names are taken
    /// for one (<see cref="TakenForOne"/>) or of what the copy holds at them (<see cref="Held"/>) carries: everything after the
    /// copy's root.
    /// </summary>
    /// <param name="arguments">The request's arguments, the copy's root first.</param>
    /// <param name="carried">What the paths are, as the refusal names them: <c>The files to index</c>.</param>
    /// <exception cref="HarnessException">A path is no way of names below a copy's root: the two ends are different builds.</exception>
    /// <remarks>
    /// Refused rather than read as fewer, as a batch of files is: an index made to hold less than the copy does
    /// would unstage what it left out, and every build there would then fingerprint it again; a plan admitted by fewer
    /// paths than it acts on would meet the rest only as it acts. Refused only where it is no way of names, by the one test
    /// of one a sync's requests carry (<see cref="HeldDirectory.IsWayOfNames"/>, as <see cref="PrunedDirectory.WayBelowTheRoot"/>
    /// asks it): a name of spaces is a name the copy was written with, and is indexed as any other.
    /// </remarks>
    public static IReadOnlyList<string> CarriedPaths(IReadOnlyList<string> arguments, string carried)
    {
        ArgumentNullException.ThrowIfNull(arguments);

        var paths = arguments.Skip(1).ToList();

        return paths.FirstOrDefault(path => !HeldDirectory.IsWayOfNames(path, here: false)) is { } unread
            ? throw DifferentBuilds($"{carried} arrived in a shape this build cannot read: '{unread}' is no way of names below a copy's root. The two ends are different builds.")
            : paths;
    }

    /// <summary>Writes an answer for the other end to read.</summary>
    /// <typeparam name="T">The answer's shape.</typeparam>
    /// <param name="answer">The answer.</param>
    public static string Answer<T>(T answer) => AnswerPrefix + JsonSerializer.Serialize(answer, JsonOptions);

    /// <summary>
    /// The lines carrying <paramref name="contents"/> after its answer, <see cref="HostAgentProtocol.CarriedPiece"/> bytes to
    /// a line.
    /// </summary>
    /// <param name="contents">A file's bytes.</param>
    public static IEnumerable<string> ContentLines(byte[] contents)
    {
        ArgumentNullException.ThrowIfNull(contents);

        for (var at = 0; at < contents.Length; at += HostAgentProtocol.CarriedPiece)
        {
            yield return ContentPrefix + Convert.ToBase64String(contents.AsSpan(at, Math.Min(HostAgentProtocol.CarriedPiece, contents.Length - at)));
        }
    }

    /// <summary>
    /// Decodes the piece of a file <paramref name="line"/> carries into <paramref name="destination"/>, and says how many
    /// bytes it was; nothing where the line is not one of a file's content lines.
    /// </summary>
    /// <param name="line">A line the far side printed after its answer.</param>
    /// <param name="destination">Where the rest of the file goes.</param>
    /// <param name="relativePath">The file, as the request named it.</param>
    /// <exception cref="HarnessException">
    /// The line is not base64, or carries more than the answer said would follow it: the two ends are different builds, or
    /// the file did not survive the journey.
    /// </exception>
    public static int ReadContentLine(string line, Span<byte> destination, string relativePath)
    {
        ArgumentNullException.ThrowIfNull(line);

        if (!line.StartsWith(ContentPrefix, StringComparison.Ordinal))
        {
            return 0;
        }

        return Convert.TryFromBase64Chars(line.AsSpan(ContentPrefix.Length), destination, out var written)
            ? written
            : throw DifferentBuilds($"'{relativePath}' arrived in a shape this build cannot read: a line of it is not base64, or carries more than "
                + "its answer said would follow.");
    }

    /// <summary>
    /// The one refusal of what the other end of a sync sent in a shape this build cannot read, in either direction - a
    /// request the host's side was given, or an answer, or a line after one, the machine's side read: the two ends are
    /// different builds, a host this build cannot work with (<see cref="HarnessExit.HostUnavailable"/>), as the exit table
    /// names one a request or an answer passed with is in a shape the other end cannot read - never a usage error of a
    /// command line nobody typed, nor the wrapped command failing.
    /// </summary>
    /// <param name="said">What arrived in a shape this build cannot read, as a sentence or more.</param>
    /// <param name="inner">What the reading raised, where it raised something.</param>
    public static HarnessException DifferentBuilds(string said, Exception? inner = null) => new(HarnessExit.HostUnavailable, said, inner);

    /// <summary>
    /// The refusal of an answer the far side gave that no build of this tool gives (<see cref="DifferentBuilds"/>), saying
    /// why: an answer whose record refuses what it holds as it is read (<see cref="ReadAnswer{T}"/>), and what the answers
    /// say together where no copy could hold it - the bytes a pull's files hold, past what a count of bytes holds.
    /// </summary>
    /// <param name="why">Why it cannot be read.</param>
    /// <param name="inner">What the reading raised, where it raised something.</param>
    internal static HarnessException Unreadable(string why, Exception? inner = null)
        => DifferentBuilds($"The far side answered in a shape this build cannot read: {ReportText.Sentence(why)}", inner);

    /// <summary>
    /// <paramref name="length"/>, how many bytes a file the far side answered holds - a manifest entry's
    /// (<see cref="SyncEntry"/>), a piece's (<see cref="SyncFileAnswer"/>) and a listed file's (<see cref="SyncListedFile"/>)
    /// - read by the one rule of a count of bytes answered (<see cref="ByteCount"/>).
    /// </summary>
    /// <param name="length">The length answered.</param>
    /// <exception cref="ArgumentException">It is below none.</exception>
    internal static long FileLength(long length) => ByteCount(length, "file");

    /// <summary>
    /// <paramref name="bytes"/>, how many bytes something the far side answered holds, where it is none or more: the one
    /// refusal of a count of bytes answered below none - a file's (<see cref="FileLength"/>), a mutation worker's removed
    /// (<see cref="WorkerRemoved"/>), a copy's found (<see cref="HostCopyFound"/>), a host's room measured, its own and a
    /// build directory's (<see cref="Hosts.RoomReading.Measured"/>) - which nothing holds, so an answer saying so is one no
    /// build of this tool gives, refused as a shape this build cannot read: a sync's answer by its reader
    /// (<see cref="ReadAnswer{T}"/>), a host's description by the one that inspects the host
    /// (<see cref="Hosts.HostInspector"/>), which leaves the host unavailable - never read as a count.
    /// </summary>
    /// <param name="bytes">The count answered.</param>
    /// <param name="holder">
    /// What holds them, as the refusal names it: <c>file</c>, <c>mutation worker</c>, <c>copy</c>, <c>filesystem</c>,
    /// <c>filesystem's free room</c>, <c>build directory</c>.
    /// </param>
    /// <exception cref="ArgumentException">It is below none.</exception>
    internal static long ByteCount(long bytes, string holder)
        => bytes >= 0
            ? bytes
            : throw new ArgumentException($"A {holder} was answered holding {bytes.ToString(CultureInfo.InvariantCulture)} bytes, which no {holder} does.");

    /// <summary>
    /// <paramref name="value"/>, a member a host's answer holds, where it is not none: the one refusal of a member answered
    /// as none - <c>null</c>, or left out of an answer's record that takes it as it is made, which every build sends - that no
    /// build of this tool writes, refused naming the member, as an answer this build cannot read: a sync's answer by its
    /// reader (<see cref="ReadAnswer{T}"/>), a host's description's room measured (<see cref="Hosts.RoomReading.Measured"/>)
    /// by the one that inspects the host (<see cref="Hosts.HostInspector"/>), which leaves the host unavailable - a build
    /// directory's room and path left out are the protocol's to refuse (<see cref="Hosts.HostAgentProtocol.JsonOptions"/>);
    /// never read as a defect, nor said as a question
    /// the host did not answer.
    /// </summary>
    /// <typeparam name="T">What the member holds.</typeparam>
    /// <param name="value">The member as answered.</param>
    /// <param name="answer">What answered it, as the refusal names it: <c>A manifest</c>, <c>A piece of a file</c>.</param>
    /// <param name="member">The member, as the answer names it, which the refusal names.</param>
    /// <exception cref="ArgumentException">It is none.</exception>
    internal static T Answered<T>(T? value, string answer, string member)
        where T : class
        => value ?? throw new ArgumentException($"{answer} was answered with its '{member}' as none.");

    /// <summary>
    /// <paramref name="list"/>, a list a host's answer holds, where it and each of its members is not none
    /// (<see cref="Answered{T}"/>): the one refusal of a list, or a member of one, answered as none - a manifest's, a
    /// listing's and a pruning's lists of paths (<see cref="PrunedDirectory.WaysBelowTheRoot"/>), the copies a host keeps
    /// (<see cref="SyncCopiesAnswer"/>), the mutation workers a removal removed and left (<see cref="WorkersRemoval"/>), the
    /// places no pull out of a copy reaches (<see cref="SyncHiddenAnswer"/>) -
    /// refused naming the list, as an answer this build cannot read (<see cref="ReadAnswer{T}"/>), never read as a defect
    /// where a member of it is read; a host's description's lists and maps are held so by the protocol's strict reading
    /// (<see cref="Hosts.HostAgentProtocol.JsonOptions"/>), which the one that inspects the host reads it by
    /// (<see cref="Hosts.HostInspector"/>), leaving the host unavailable. One pass over the list.
    /// </summary>
    /// <typeparam name="T">What the list holds.</typeparam>
    /// <param name="list">The list as answered.</param>
    /// <param name="answer">What answered it, as the refusal names it.</param>
    /// <param name="member">The list, as the answer names it, which the refusal names.</param>
    /// <exception cref="ArgumentException">It is none, or a member of it is.</exception>
    internal static IReadOnlyList<T> AnsweredEach<T>(IReadOnlyList<T>? list, string answer, string member)
    {
        var each = Answered(list, answer, member);

        foreach (var item in each)
        {
            if (item is null)
            {
                throw new ArgumentException($"{answer} was answered with one of its '{member}' as none.");
            }
        }

        return each;
    }

    /// <summary>
    /// How many bytes <paramref name="counts"/> - each a count the far side answered, none or more (<see cref="ByteCount"/>)
    /// - hold together: the one sum of such counts - the files a pull lists, one host's or several hosts' together, the
    /// mutation workers a removal answers, the copies a host keeps - refused where it passes what a count of bytes holds,
    /// which no copy holds: an answer no build of this tool gives, refused as one this build cannot read
    /// (<see cref="Unreadable"/>), never a defect of this tool's. One pass over them.
    /// </summary>
    /// <param name="counts">The counts, each none or more.</param>
    /// <param name="what">What they are the counts of, as the refusal names them: <c>the files a pull names</c>.</param>
    /// <exception cref="HarnessException">They pass what a count of bytes holds together.</exception>
    internal static long Together(IEnumerable<long> counts, string what)
    {
        ArgumentNullException.ThrowIfNull(counts);

        var together = 0L;

        foreach (var count in counts)
        {
            together = count <= long.MaxValue - together
                ? together + count
                : throw Unreadable($"{what} were answered holding more than {long.MaxValue.ToString(CultureInfo.InvariantCulture)} bytes together, which no copy holds.");
        }

        return together;
    }

    /// <summary>
    /// Reads an answer the other end wrote, or null when the line is not one. An answer line holding the literal
    /// <c>null</c> is one no build writes - a request is answered with what it asked for, never with none - so it is refused
    /// as unreadable, naming the answer, never taken for a line that is no answer and said as a question the far side did
    /// not answer.
    /// </summary>
    /// <typeparam name="T">The answer's shape.</typeparam>
    /// <param name="line">A line the far side printed.</param>
    /// <exception cref="HarnessException">The line is an answer this build cannot read: the two ends are different builds (<see cref="DifferentBuilds"/>).</exception>
    public static T? ReadAnswer<T>(string line)
        where T : class
    {
        if (line is null || !line.StartsWith(AnswerPrefix, StringComparison.Ordinal))
        {
            return null;
        }

        // Read from bytes made here rather than from the text: read from text, the serializer rents a buffer three times
        // its length from the shared pool to hold its bytes, and the pool keeps it for good.
        var json = line.AsSpan(AnswerPrefix.Length);
        var utf8 = new byte[Encoding.UTF8.GetByteCount(json)];

        Encoding.UTF8.GetBytes(json, utf8);

        try
        {
            return JsonSerializer.Deserialize<T>(utf8, JsonOptions)
                ?? throw Unreadable($"its answer of a {typeof(T).Name} was none, which no build of this tool gives.");
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException)
        {
            // An answer's records refuse what no answer of this build holds, as they are made: a shape this build cannot
            // read, whichever of the two says so.
            throw Unreadable(ex.Message);
        }
    }
}

/// <summary>What the far side holds, as a manifest.</summary>
/// <remarks>
/// Each path it carries that a plan reads - an entry's, a link's, a directory's holding nothing, a directory's holding
/// only what is withheld - is a way of names below the copy's root, an entry's never twice, and each list is one, refused
/// as it is set (<see cref="PrunedDirectory.WayBelowTheRoot"/>): an answer holding another is one no build of this tool
/// gives, so a host's is refused as a shape this build cannot read (<see cref="SyncServe.ReadAnswer{T}"/>) before any
/// plan is made of it - never a removal asked of a path the plan cannot carry, nor a list or a path of none read as a
/// defect, the sync ending so after its deletions were made. Its links, its directories holding nothing and those holding
/// only what is withheld, where a list of them is left out, are one an earlier build did not send, and read as empty; its
/// entries, which every build sends, left out are refused as answered as none.
/// </remarks>
/// <param name="Entries">Every transferable file in the copy.</param>
public sealed record SyncManifestAnswer(IReadOnlyList<SyncEntry> Entries)
{
    /// <summary>What answers these lists, as a refusal of one names it.</summary>
    private const string Answered = "A manifest";

    private readonly IReadOnlyList<SyncEntry> _entries = Ways(Entries);
    private readonly IReadOnlyList<string> _links = [];
    private readonly IReadOnlyList<string> _hollow = [];
    private readonly IReadOnlyList<string> _withholding = [];
    private readonly IReadOnlyList<string> _repositories = [];

    /// <summary>Every transferable file in the copy, each by a way of names below its root, none twice.</summary>
    /// <exception cref="ArgumentException">It is none, or an entry is none, by no way of names, or named twice.</exception>
    public IReadOnlyList<SyncEntry> Entries
    {
        get => _entries;
        init => _entries = Ways(value);
    }

    /// <summary>
    /// Every link the far side's walk refused to follow, by relative path. Carried because it is
    /// the only way the asking machine can learn of them: every host a sync reaches is a far side,
    /// so a manifest that drops these leaves the list an adoption prints silent about exactly the
    /// paths no plan can speak for.
    /// </summary>
    /// <remarks>
    /// An answer from a build that did not send these leaves it empty rather than failing. Missing
    /// is legal here, unknown is not — <see cref="SyncServe.JsonOptions"/> refuses a member it does not know.
    /// </remarks>
    /// <exception cref="ArgumentException">It is none, or a link in it is none, or by no way of names.</exception>
    public IReadOnlyList<string> Links
    {
        get => _links;
        init => _links = PrunedDirectory.WaysBelowTheRoot(value, Answered, "links", path => path);
    }

    /// <summary>
    /// Every directory the far side's walk went into that holds nothing at all (<see cref="SyncManifest.Hollow"/>), by
    /// relative path: what a removal of the sync's own that was refused or cut off there left, or anything else that made
    /// one there and put nothing in it, a leg's work among them, which only this list points the next
    /// sync at. An answer from a build that did not send these leaves it empty, and nothing more is removed.
    /// </summary>
    /// <exception cref="ArgumentException">It is none, or a directory in it is none, or by no way of names.</exception>
    public IReadOnlyList<string> Hollow
    {
        get => _hollow;
        init => _hollow = PrunedDirectory.WaysBelowTheRoot(value, Answered, "hollow", path => path);
    }

    /// <summary>
    /// Every directory the far side's walk went into that holds only what the walk withholds (<see cref="SyncManifest.Withholding"/>),
    /// by relative path: how the copy spells it, which a plan on a copy that finds the tree's spelling of it as the same
    /// directory renames before a write below it. An answer from a build that did not send these leaves it empty.
    /// </summary>
    /// <exception cref="ArgumentException">It is none, or a directory in it is none, or by no way of names.</exception>
    public IReadOnlyList<string> Withholding
    {
        get => _withholding;
        init => _withholding = PrunedDirectory.WaysBelowTheRoot(value, Answered, "withholding", path => path);
    }

    /// <summary>
    /// Every directory the far side's walk went into, below the root, that holds a <c>.git</c> of its own
    /// (<see cref="SyncManifest.Repositories"/>), by relative path: where a submodule the tree no longer has stood.
    /// </summary>
    /// <exception cref="ArgumentException">It is none, or a directory in it is none, or by no way of names.</exception>
    public IReadOnlyList<string> Repositories
    {
        get => _repositories;
        init => _repositories = PrunedDirectory.WaysBelowTheRoot(value, Answered, "repositories", path => path);
    }

    /// <summary>
    /// Whether the far side's file system finds a name in any case where the copy's root is
    /// (<see cref="SyncManifest.NamesIgnoreCase"/>), asked there as the copy was read: how the plan compares the copy's names
    /// as places. An answer from a build that did not send it compares them exactly, as a case-sensitive copy's.
    /// </summary>
    public bool NamesIgnoreCase { get; init; }

    /// <summary>
    /// <paramref name="entries"/>, each by a way of names below the copy's root (<see cref="PrunedDirectory.WaysBelowTheRoot"/>)
    /// and none twice; refused otherwise.
    /// </summary>
    private static IReadOnlyList<SyncEntry> Ways(IReadOnlyList<SyncEntry>? entries)
    {
        var ways = PrunedDirectory.WaysBelowTheRoot(entries, Answered, "entries", entry => entry?.Path);
        var named = new HashSet<string>(StringComparer.Ordinal);

        foreach (var entry in ways)
        {
            if (!named.Add(entry.Path))
            {
                throw new ArgumentException($"'{entry.Path}' was answered as two entries.");
            }
        }

        return ways;
    }
}

/// <summary>
/// A directory a sync asks a copy to remove where it holds nothing once the deletions are done, and why it would hold nothing.
/// </summary>
/// <param name="Path">Its path, relative to the copy's root.</param>
/// <param name="Hollow">
/// Whether it held nothing at all as the copy was read (<see cref="SyncManifest.Hollow"/>) - left so by an earlier removal
/// refused or cut off, or made and left empty by anything else - rather than emptied by this sync's deletions: what its removal, a refusal of it and a warning of it say.
/// </param>
public sealed record PrunedDirectory(string Path, bool Hollow)
{
    /// <summary>
    /// Its path, relative to the copy's root: a way of names (<see cref="HeldDirectory.IsWayOfNames"/>) as the copy's own
    /// system spells them - a removal walks it as a path, so one a plan made for a copy on another system, a name holding
    /// <c>\</c> on Linux, is one whichever system made it.
    /// </summary>
    /// <exception cref="ArgumentException">It is no way of names: empty, or a name in it empty, <c>.</c>, <c>..</c> or holding a NUL.</exception>
    public string Path { get; } = WayBelowTheRoot(Path);

    /// <summary>
    /// <paramref name="path"/>, where it is a way of names below a copy's root (<see cref="HeldDirectory.IsWayOfNames"/>,
    /// as a removal walks it, a path): the one refusal of a path a plan or a host's answer carries below a copy's root that
    /// is none - a removal asks it of what a plan made, a host's manifest answer of each path it names
    /// (<see cref="SyncManifestAnswer"/>), a host's chain of directories a deletion emptied of the one it was asked
    /// (<see cref="EmptiedDirectory"/>).
    /// </summary>
    /// <param name="path">The path, its names joined by <c>/</c>.</param>
    /// <exception cref="ArgumentException">It is none, or no way of names: empty, or a name in it empty, <c>.</c>, <c>..</c> or holding a NUL.</exception>
    internal static string WayBelowTheRoot(string? path)
        => path is null ? throw new ArgumentException("A path below a copy's root was answered as none.")
            : HeldDirectory.IsWayOfNames(path, here: false) ? path
            : throw new ArgumentException($"'{path}' is no way of names below a copy's root.");

    /// <summary>
    /// <paramref name="list"/>, a list of paths below a copy's root a host's answer carries, each path in it a way of names
    /// (<see cref="WayBelowTheRoot"/>): the one reading of such a list - a manifest's entries, links and directories
    /// (<see cref="SyncManifestAnswer"/>), a listing's files and links (<see cref="SyncDirectoryListing"/>), the directories a
    /// pruning answers (<see cref="SyncPruneAnswer"/>) - refused where the list itself, or a member of it, is answered as
    /// none, by the one rule of a list answered so (<see cref="SyncServe.AnsweredEach{T}"/>), which no build of this tool
    /// writes. Whether a list left out comes here as none or as empty is its record's to say: a positional one comes as
    /// none, an <c>init</c> one never comes, and keeps its empty list. Two passes over the list: its members, then their paths.
    /// </summary>
    /// <typeparam name="T">What the list holds.</typeparam>
    /// <param name="list">The list as answered.</param>
    /// <param name="answered">What answered it, as the refusal names it.</param>
    /// <param name="member">The member it was answered as, which the refusal names.</param>
    /// <param name="path">The path below the copy's root an item of the list stands for; none for an item of none.</param>
    /// <exception cref="ArgumentException">The list is none, or a path in it is none, or no way of names.</exception>
    internal static IReadOnlyList<T> WaysBelowTheRoot<T>(IReadOnlyList<T>? list, string answered, string member, Func<T, string?> path)
    {
        var each = SyncServe.AnsweredEach(list, answered, member);

        foreach (var item in each)
        {
            WayBelowTheRoot(path(item));
        }

        return each;
    }
}

/// <summary>
/// The way to a directory of a copy, along which the copy spells one directory or more otherwise than the tree though its
/// file system finds the two as one - in case alone, or in names it takes for one (<see cref="NamesTaken"/>): each renamed, from the root down, to the tree's spelling before the
/// sync's removals and writes (<see cref="SyncPlan.Respelt"/>). One way names each directory once however deep it lies, so
/// what a plan holds of them grows with the tree's paths, never with the square of how deep they go.
/// </summary>
public sealed record RespeltDirectory
{
    /// <summary>A way and its spelling in the tree, where the two are one (<see cref="Respells"/>).</summary>
    /// <param name="path">The way as the copy spells it (<see cref="Path"/>).</param>
    /// <param name="to">The same way as the tree spells it (<see cref="To"/>).</param>
    /// <exception cref="ArgumentException">The two are no one way spelt two ways, each name one name.</exception>
    public RespeltDirectory(string path, string to)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(to);

        if (!Respells(path, to))
        {
            throw new ArgumentException(
                $"'{path}' and '{to}' are no one way spelt otherwise, each of its names one name.",
                nameof(to));
        }

        Path = path;
        To = to;
    }

    /// <summary>
    /// The way as the copy spells it, relative to its root, its names joined by '/' - a directory an earlier way renamed spelt
    /// as the tree spells it.
    /// </summary>
    public string Path { get; }

    /// <summary>The same way as the tree spells it: as many names, each the copy's or another spelling of it (<see cref="Respells"/>).</summary>
    public string To { get; }

    /// <summary>
    /// Whether <paramref name="path"/> and <paramref name="to"/> are one way spelt two ways: as many names, each the same as
    /// the other's to some file system - in case alone, or by its key (<see cref="UnicodeFolding.Key"/>) - and each a way
    /// renamed here a name at a time (<see cref="HeldDirectory.IsWayOfNames"/>) - the one test of it,
    /// for a way a plan makes and one a request carries alike, so a rename never leaves the way. A plan makes one only of
    /// names the copy's own file system finds as one (<see cref="SyncManifest.Names"/>), so it replaces no other directory.
    /// </summary>
    /// <param name="path">The way as the copy spells it.</param>
    /// <param name="to">The way as the tree spells it.</param>
    public static bool Respells(string path, string to)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(to);

        var copy = path.Split('/');
        var tree = to.Split('/');

        // Each side a way acted on here a name at a time, the one test of a way's names.
        return HeldDirectory.IsWayOfNames(path, here: true)
            && HeldDirectory.IsWayOfNames(to, here: true)
            && copy.Length == tree.Length
            && copy.Zip(tree).All(names => NamesTaken.CaseAlone(names.First, names.Second)
                || string.Equals(UnicodeFolding.Key(names.First), UnicodeFolding.Key(names.Second), StringComparison.Ordinal));
    }
}

/// <summary>
/// One directory a deletion emptied, or that held nothing, and what became of it - and, where it was removed, each parent
/// the removal took above it in turn, by its word alone (<see cref="Above"/>): one chain, whose paths are made only as it
/// is said (<see cref="Chain"/>).
/// </summary>
/// <remarks>
/// Buildable in the two states that mean something alone, both through its one constructor, which checks every rule of
/// them together whatever order an answer's members come in: removed, holding nothing, with each parent the removal took
/// above it (<see cref="Gone"/>); or kept, holding something by name, with no parent taken above it (<see cref="Kept"/>).
/// Removed-with-names and kept-with-nothing are both readable as a sentence and neither is true of anything, so an answer
/// saying either - or a kept directory naming a parent removed above it, or a path it is below the copy's root by fewer
/// directories than it names - is one no build of this tool gives, and a host's is refused as a shape this build cannot
/// read (<see cref="SyncServe.ReadAnswer{T}"/>) before anything of it is said.
/// <para>
/// <see cref="Held"/> and <see cref="Above"/> read as empty where an answer leaves them out: a far side answering without
/// the member at all gives null for it, and null here is dereferenced while composing the line that names the directory.
/// </para>
/// </remarks>
public sealed record EmptiedDirectory
{
    /// <summary>
    /// A directory in one of its two states, every rule of them checked together (<see cref="EmptiedDirectory"/>): how an
    /// answer is read, and how <see cref="Gone"/> and <see cref="Kept"/> make one.
    /// </summary>
    /// <param name="path">Its path, relative to the copy's root.</param>
    /// <param name="removed">Whether it was removed.</param>
    /// <param name="hollow">Whether it held nothing as the copy was read (<see cref="Hollow"/>).</param>
    /// <param name="held">What kept it, by name; none for one removed.</param>
    /// <param name="above">The word of each parent the removal took above it, nearest first; none for one kept.</param>
    /// <exception cref="ArgumentException">
    /// It names no path, or one that is no way of names below the copy's root (<see cref="PrunedDirectory.WayBelowTheRoot"/>);
    /// it is removed and names what it held; it is kept and names nothing it held, or a parent removed above it; or it names
    /// more parents removed above it than its path is below the copy's root.
    /// </exception>
    [JsonConstructor]
    public EmptiedDirectory(string path, bool removed, bool hollow, IReadOnlyList<string>? held, IReadOnlyList<bool>? above)
    {
        // A path is what the chain is said by and what a removal walks: an answer naming none, or no way of names below
        // the copy's root, is one no build gives, refused as it is read by the one refusal of such a path.
        Path = PrunedDirectory.WayBelowTheRoot(path);
        Removed = removed;
        Hollow = hollow;
        Held = held ?? [];
        Above = above ?? [];

        if (removed && Held.Count > 0)
        {
            throw new ArgumentException($"'{path}' was answered removed, and holding {Held.Count} entries.");
        }

        if (!removed && Held.Count == 0)
        {
            throw new ArgumentException($"'{path}' was answered kept, and holding nothing.");
        }

        if (!removed && Above.Count > 0)
        {
            throw new ArgumentException($"'{path}' was answered kept, and with {Above.Count} directories removed above it.");
        }

        if (Above.Count > path.AsSpan(Math.Min(1, path.Length)).Count('/'))
        {
            throw new ArgumentException($"'{path}' was answered with {Above.Count} directories removed above it, more than it is below the copy's root.");
        }
    }

    /// <summary>Its path, relative to the copy's root.</summary>
    public string Path { get; }

    /// <summary>Whether it was removed.</summary>
    public bool Removed { get; }

    /// <summary>
    /// Whether it held nothing as the copy was read (<see cref="PrunedDirectory.Hollow"/>), rather than emptied by the
    /// deletion: for a directory a removal took above the one asked, what the plan says of it where it names it, and where it
    /// names it not, held nothing only where no directory removed as emptied by the deletion in the same request was in it -
    /// one a deletion emptied below it makes it emptied by the deletion too, whatever the one asked held.
    /// </summary>
    public bool Hollow { get; }

    /// <summary>
    /// What was still in it when it was not, by name, so a reader can see what kept it: something for one kept, empty for one
    /// that went, and never null however the far side spelled its answer.
    /// </summary>
    public IReadOnlyList<string> Held { get; }

    /// <summary>
    /// For one removed, each directory the removal took above it, nearest first, by its word alone (<see cref="Hollow"/>):
    /// each is the one before it's parent, so its path is never carried, and is made only as the chain is said
    /// (<see cref="Chain"/>). Empty for one that stayed, for one whose parent stayed, and however the far side spelled its
    /// answer; never more than its path is below the copy's root.
    /// </summary>
    public IReadOnlyList<bool> Above { get; }

    /// <summary>A directory the deletion emptied, or that held nothing, and this removed, with each parent the removal took above it.</summary>
    /// <param name="path">Its path, relative to the copy's root.</param>
    /// <param name="hollow">Whether it held nothing, as the plan says of it, or as what was removed below it says (<see cref="Hollow"/>).</param>
    /// <param name="above">The word of each parent the removal took above it, nearest first (<see cref="Above"/>); none where none went.</param>
    /// <exception cref="ArgumentException">It names more parents than its path is below the copy's root.</exception>
    public static EmptiedDirectory Gone(string path, bool hollow, IReadOnlyList<bool>? above = null)
        => new(path, removed: true, hollow, held: [], above);

    /// <summary>
    /// Each directory this says, with its word: itself, then each the removal took above it, nearest first - each one's path,
    /// relative to the copy's root, cut a name at a time from its own as it is reached, its text made then
    /// (<see cref="Work.Text"/>): so a chain however deep is carried as one path and a word a level, and each path is made
    /// only where it is said. Its path is below the root by as many directories as it names above it at least, as it was made
    /// (<see cref="Above"/>).
    /// </summary>
    public IEnumerable<(string Path, bool Hollow)> Chain()
    {
        yield return (Path, Hollow);

        var end = Path.Length;

        foreach (var word in Above)
        {
            end = Path.LastIndexOf('/', end - 1);

            yield return (Work.Text(Path[..end]), word);
        }
    }

    /// <summary>A directory that stayed, and what was still in it.</summary>
    /// <param name="path">Its path, relative to the copy's root.</param>
    /// <param name="held">What kept it, by name: something, for a directory holding nothing stayed for nothing.</param>
    /// <param name="hollow">Whether it held nothing as the copy was read (<see cref="Hollow"/>).</param>
    /// <exception cref="ArgumentException"><paramref name="held"/> names nothing.</exception>
    public static EmptiedDirectory Kept(string path, IReadOnlyList<string> held, bool hollow)
        => new(path, removed: false, hollow, held, above: []);

    /// <summary>
    /// How it came to hold nothing, as a line says it after its name: held nothing as the copy was read, or emptied by the
    /// deletion - the one wording of its removal, a refusal of it, and a warning of it, shaped for each: a clause of what
    /// was removed or could not be, and, where it <paramref name="stayed"/> holding what the sync does not manage, what it
    /// did despite that.
    /// </summary>
    /// <param name="hollow">Whether it held nothing (<see cref="Hollow"/>).</param>
    /// <param name="stayed">Whether it is said of one that stayed, as a warning says it, rather than of its removal.</param>
    public static string Why(bool hollow, bool stayed = false) => (hollow, stayed) switch
    {
        (true, false) => "which held nothing",
        (false, false) => "which the deletion emptied",
        (true, true) => "stayed, though it held nothing as the copy was read",
        (false, true) => "stayed although the deletion emptied it of everything else",
    };
}

/// <summary>What the far side answers of one file asked deleted (<see cref="SyncServe.Delete"/>).</summary>
/// <param name="Path">The file, as the request named it.</param>
/// <param name="Refused">Why it was not deleted; none where no file is there any more.</param>
public sealed record SyncDeletedAnswer(string Path, SyncDeletionRefused? Refused = null);

/// <summary>Why a file asked deleted was not, as the far side's refusal ends and says it.</summary>
/// <param name="ExitCode">The code it ends in: never success, which refuses nothing.</param>
/// <param name="Why">What it says, naming the file.</param>
public sealed record SyncDeletionRefused(int ExitCode, string Why)
{
    /// <summary>The code it ends in.</summary>
    /// <exception cref="ArgumentException">It is success.</exception>
    public int ExitCode { get; } = ExitCode != HarnessExit.Success ? ExitCode : throw new ArgumentException("A deletion was answered refused with the code of a success.");

    /// <summary>What it says.</summary>
    /// <exception cref="ArgumentException">It says nothing.</exception>
    public string Why { get; } = !string.IsNullOrWhiteSpace(Why) ? Why : throw new ArgumentException("A deletion was answered refused with no reason.");
}

/// <summary>What the far side did with the directories a deletion emptied, or that held nothing.</summary>
/// <remarks>
/// Its list, and each directory in it, is refused as it is set where it is none or by no way of names below the copy's
/// root (<see cref="PrunedDirectory.WaysBelowTheRoot"/>), as a manifest's and a listing's are: an answer holding one is one
/// no build of this tool gives, so a host's is refused as a shape this build cannot read
/// (<see cref="SyncServe.ReadAnswer{T}"/>) before any of it is said - never a list or a directory of none read as a defect.
/// Its list, which every build sends, left out is refused as answered as none.
/// </remarks>
/// <param name="Directories">One entry per directory considered.</param>
public sealed record SyncPruneAnswer(IReadOnlyList<EmptiedDirectory> Directories)
{
    private readonly IReadOnlyList<EmptiedDirectory> _directories = Pruned(Directories);

    /// <summary>One entry per directory considered.</summary>
    /// <exception cref="ArgumentException">It is none, or a directory in it is none, or by no way of names.</exception>
    public IReadOnlyList<EmptiedDirectory> Directories
    {
        get => _directories;
        init => _directories = Pruned(value);
    }

    /// <summary>
    /// <paramref name="directories"/>, each by a way of names below the copy's root (<see cref="PrunedDirectory.WaysBelowTheRoot"/>);
    /// refused where it or one of them is none.
    /// </summary>
    private static IReadOnlyList<EmptiedDirectory> Pruned(IReadOnlyList<EmptiedDirectory>? directories)
        => PrunedDirectory.WaysBelowTheRoot(directories, "A pruning of directories", "directories", directory => directory?.Path);
}

/// <summary>The places no read of a pull out of a host's copy reaches, as the host names them (<see cref="SyncServe.Hidden"/>).</summary>
/// <param name="Places">The places its isolation hides, then those of the machine that asks, as the host reaches them.</param>
/// <param name="KeepsExecutable">
/// Whether what the copy's files say of whether they can be run means anything (<see cref="Git.IGitClient.TrustsExecutableAsync"/>):
/// not on Windows, nor on a file system that gives every file the mode its mount says.
/// </param>
public sealed record SyncHiddenAnswer(IReadOnlyList<IsolatedPath> Places, bool KeepsExecutable)
{
    /// <summary>What answers the places, as a refusal of one of none names it.</summary>
    internal const string Answered = "A listing of hidden places";

    /// <summary>
    /// The places its isolation hides, then those of the machine that asks: an answer whose list, which every build sends, or
    /// a place in it, or a place's path, is answered as none or left out is refused as it is read, naming the member
    /// (<see cref="SyncServe.AnsweredEach{T}"/>, <see cref="SyncServe.Answered{T}"/>) - never read as a defect where a place
    /// is read, nor said as a question the host did not answer.
    /// </summary>
    /// <exception cref="ArgumentException">It is none, or a place in it is, or a place's path is.</exception>
    public IReadOnlyList<IsolatedPath> Places { get; } = Read(Places);

    /// <summary><paramref name="places"/>, where neither it, nor a place in it, nor a place's path is none. One pass.</summary>
    private static IReadOnlyList<IsolatedPath> Read(IReadOnlyList<IsolatedPath>? places)
    {
        var each = SyncServe.AnsweredEach(places, Answered, "places");

        foreach (var place in each)
        {
            _ = SyncServe.Answered(place.Path, "A hidden place", "path");
        }

        return each;
    }
}

/// <summary>
/// What is mounted where a host's copy is read, as the host lists it (<see cref="SyncServe.Mounts"/>), or why it could not be
/// read: exactly one of the two, so a table that could not be read always says why.
/// </summary>
/// <param name="Table">What the host's mount table holds; <see langword="null"/> where it could not be read.</param>
/// <param name="Why">Why it could not be read, where it could not; <see langword="null"/> else.</param>
/// <exception cref="ArgumentException">
/// It holds neither a table nor why there is none, or both - as made, or as a host's answer is read, which then is refused as
/// one in a shape this build cannot read (<see cref="SyncServe.ReadAnswer{T}"/>).
/// </exception>
/// <remarks>
/// Both are set only as it is made, and checked there: neither can be set on a copy of one, so every way one is made - a copy
/// of another among them - holds the check.
/// </remarks>
public sealed record SyncMountsAnswer(string? Table, string? Why)
{
    /// <inheritdoc cref="SyncMountsAnswer" path="/param[@name='Table']"/>
    public string? Table { get; } = Table;

    /// <inheritdoc cref="SyncMountsAnswer" path="/param[@name='Why']"/>
    public string? Why { get; } = (Table is null ? !string.IsNullOrWhiteSpace(Why) : Why is null)
        ? Why
        : throw new ArgumentException(
            Table is null
                ? "What is mounted where a copy is read is answered with neither its table nor why it could not be read."
                : "What is mounted where a copy is read is answered with its table and why it could not be read, both.");
}

/// <summary>What removing a copy found there, and so did - or why it was left: its marker could not be read, or a run keeps it.</summary>
/// <param name="Removal">What was at the path; <see langword="null"/> where its marker could not be read, or a run keeps it.</param>
/// <param name="ProblemCode">
/// The code of why its marker could not be read, where it could not (<see cref="HarnessException.MarkerUnread"/>), as a
/// listing's copy carries it (<see cref="HostCopyFound.ProblemCode"/>): a marker the disk would not give a file failure the
/// harness met (<see cref="HarnessExit.FileFailed"/>), one that does not hold what this tool writes there refused
/// (<see cref="HarnessExit.Refused"/>). Given where no removal is, and only there.
/// </param>
/// <param name="Problem">Why its marker could not be read, in the host's words; given with <paramref name="ProblemCode"/> alone.</param>
/// <param name="Kept">
/// What kept the copy as it went: itself, or a leg copy kept in it, which a run holds there or whose lock does not say
/// (<see cref="HarnessException.KeptBy"/>). Given where neither of the others is, and only there.
/// </param>
/// <exception cref="ArgumentException">
/// Two are given of a removal, why a marker could not be read and what kept the copy, or none is, or a code without its
/// words, words without their code or left empty, or success (<see cref="UnreadMarker.Of"/>) - as made, or as a host's
/// answer is read (<see cref="SyncServe.ReadAnswer{T}"/>).
/// </exception>
/// <param name="Bytes">What its removal freed, added up as it went; null where it was not removed.</param>
/// <remarks>
/// A copy whose marker could not be read, or which a run keeps, is answered so, since protocol 29, rather than as the host's
/// failure: its exit code alone, which other refusals share, could not tell the machine asking why the copy was left.
/// </remarks>
public sealed record SyncRemoveAnswer(CopyRemoval? Removal, int? ProblemCode = null, string? Problem = null, WorkerLeft? Kept = null, long? Bytes = null)
{
    /// <inheritdoc cref="SyncRemoveAnswer" path="/param[@name='Removal']"/>
    public CopyRemoval? Removal { get; } = (Removal, UnreadMarker.Of(ProblemCode, Problem), Kept) switch
    {
        ({ }, null, null) => Removal,
        (null, { }, null) or (null, null, { }) => null,
        _ => throw new ArgumentException(
            "A removal of a copy is answered with what was at its path, with the code and the words of why its marker could not be read, or with what keeps it: one of them, never two or none."),
    };

    /// <inheritdoc cref="SyncRemoveAnswer" path="/param[@name='Kept']"/>
    public WorkerLeft? Kept { get; } = Kept;

    /// <inheritdoc cref="SyncRemoveAnswer" path="/param[@name='ProblemCode']"/>
    public int? ProblemCode { get; } = ProblemCode;

    /// <inheritdoc cref="SyncRemoveAnswer" path="/param[@name='Problem']"/>
    public string? Problem { get; } = Problem;
}

/// <summary>
/// Why a copy's marker could not be read, as the copy is answered for: the code of what kept it from being read - a file
/// failure the harness met (<see cref="HarnessExit.FileFailed"/>) where the disk would not give it, refused
/// (<see cref="HarnessExit.Refused"/>) where it does not hold what this tool writes there - and the words of why, never one
/// without the other, never success, never words left empty. The one pair a listing's copy (<see cref="HostCopyFound"/>)
/// and a removal's answer (<see cref="SyncRemoveAnswer"/>) carry, as does what one copy's marker was read as
/// (<see cref="CopyMarkerRead"/>), checked here as each is made or read from a host.
/// </summary>
public static class UnreadMarker
{
    /// <summary>
    /// The pair as given beside <paramref name="origin"/>, checked (<see cref="Of"/>): given for a marker that could not be
    /// read (<see cref="CopyOrigin.Unreadable"/>), and for no other - the one check of what a copy's marker says beside why it
    /// could not be read, for a listing's copy (<see cref="HostCopyFound"/>) and one copy's marker read
    /// (<see cref="CopyMarkerRead"/>) alike.
    /// </summary>
    /// <param name="origin">What the copy's marker says of how it came to be; <see langword="null"/> where no copy is there.</param>
    /// <param name="code">The code of why the marker could not be read.</param>
    /// <param name="why">Why it could not be read, in the words of whatever met it.</param>
    /// <param name="named">The copy, as a refusal of the pair names it.</param>
    /// <exception cref="ArgumentException">
    /// A marker that could not be read is given no code, or the pair as <see cref="Of"/> refuses it; or another is given either.
    /// </exception>
    public static (int Code, string Why)? Beside(CopyOrigin? origin, int? code, string? why, string named)
        => origin == CopyOrigin.Unreadable
            ? code is null
                ? throw new ArgumentException($"{named} was found with a marker that cannot be read and no code of why: one found so carries the code of what kept its marker from being read.")
                : Of(code, why)
            : code is null && why is null
                ? null
                : throw new ArgumentException($"Why its marker could not be read is carried by {named}, whose marker was read: only a copy whose marker could not be read carries it.");

    /// <summary>
    /// The pair as given, checked: <see langword="null"/> where neither is given; the two where both are, the code not
    /// success and the words not empty.
    /// </summary>
    /// <param name="code">The code of why the marker could not be read.</param>
    /// <param name="why">Why it could not be read, in the words of whatever met it.</param>
    /// <exception cref="ArgumentException">One is given without the other, the code is success, or the words are empty.</exception>
    public static (int Code, string Why)? Of(int? code, string? why) => (code, why) switch
    {
        (null, null) => null,
        ({ } given, { } words) when given != HarnessExit.Success && !string.IsNullOrWhiteSpace(words) => (given, words),
        _ => throw new ArgumentException(
            "Why a copy's marker could not be read is given in the code of what kept it from being read and in words of why, both, the code never success and the words never empty."),
    };
}

/// <summary>What became of a copy that was to be removed.</summary>
/// <param name="As">What was found at its path, and so done.</param>
/// <param name="Bytes">What the removal freed, added up as each file went, one another name holds still counting nothing; null where none was made, or nobody counted.</param>
public readonly record struct CopyRemoved(CopyRemoval As, long? Bytes = null)
{
    /// <summary>What was found, with nothing counted.</summary>
    /// <param name="removal">What was found at its path.</param>
    public static implicit operator CopyRemoved(CopyRemoval removal) => new(removal);
}

/// <summary>What removing a copy found at its path, and so did.</summary>
public enum CopyRemoval
{
    /// <summary>
    /// A copy the harness made, or a directory holding nothing at all - what a removal whose last step failed
    /// leaves: removed.
    /// </summary>
    Removed,

    /// <summary>Nothing: there was nothing to remove.</summary>
    Absent,

    /// <summary>A directory the harness took over, somebody's before it was a copy: left where it is.</summary>
    Adopted,

    /// <summary>A directory holding no mark of the harness's: left where it is.</summary>
    NotACopy,
}

/// <summary>What removing the mutation workers kept in a tree did.</summary>
/// <param name="Workers">Each worker removed, and each left.</param>
/// <remarks>
/// What it did, which every build sends, answered as none or left out is refused as it is read
/// (<see cref="SyncServe.Answered{T}"/>), an answer this build cannot read - never said as a removal the host did not answer.
/// </remarks>
public sealed record SyncWorkersAnswer(WorkersRemoval Workers)
{
    /// <summary>Each worker removed, and each left.</summary>
    /// <exception cref="ArgumentException">It is none.</exception>
    public WorkersRemoval Workers { get; } = SyncServe.Answered(Workers, WorkersRemoval.Answered, "workers");
}

/// <summary>
/// What removing the mutation workers kept in a tree did or, asked only to measure, would do: each copy of the
/// family a sync made is removed, with what an unfinished removal of one left aside, and every other directory of the
/// family is left, saying why.
/// </summary>
/// <param name="Removed">Each worker removed, or that would be, with what its files held, in the order of their paths.</param>
/// <param name="Left">Each directory of the family left where it is, and why.</param>
/// <remarks>
/// Each of its lists, and each member of one, is refused as it is set where it is none (<see cref="SyncServe.AnsweredEach{T}"/>):
/// a host's answer holding one is one no build of this tool gives, refused as a shape this build cannot read
/// (<see cref="SyncServe.ReadAnswer{T}"/>) before any of it is said, never read as a defect. Its lists, which every build
/// sends, left out are refused as answered as none.
/// </remarks>
public sealed record WorkersRemoval(IReadOnlyList<WorkerRemoved> Removed, IReadOnlyList<WorkerLeft> Left)
{
    /// <summary>What answers a removal of mutation workers, as a refusal of one of its members names it.</summary>
    internal const string Answered = "A removal of mutation workers";

    private readonly (IReadOnlyList<WorkerRemoved> Workers, long Bytes) _removed = Weighed(Removed);
    private readonly IReadOnlyList<WorkerLeft> _left = SyncServe.AnsweredEach(Left, Answered, "left");

    /// <summary>No worker in the tree, so nothing removed and nothing left.</summary>
    public static WorkersRemoval None { get; } = new([], []);

    /// <summary>
    /// Each worker removed, or that would be, with what its files held, in the order of their paths - weighed together as it
    /// is set (<see cref="Bytes"/>), however it is set, so what the removal says it removed and how much never disagree.
    /// </summary>
    /// <exception cref="ArgumentException">It is none, or a worker in it is.</exception>
    /// <exception cref="HarnessException">Its workers pass what a count of bytes holds together.</exception>
    public IReadOnlyList<WorkerRemoved> Removed
    {
        get => _removed.Workers;
        init => _removed = Weighed(value);
    }

    /// <summary>Each directory of the family left where it is, and why.</summary>
    /// <exception cref="ArgumentException">It is none, or a directory in it is.</exception>
    public IReadOnlyList<WorkerLeft> Left
    {
        get => _left;
        init => _left = SyncServe.AnsweredEach(value, Answered, "left");
    }

    /// <summary>
    /// Whether the removal was stopped before every worker had been dealt with: what is here is what it had done by
    /// then, and a worker it names nowhere was not reached.
    /// </summary>
    public bool Interrupted { get; init; }

    /// <summary>
    /// Whether it was asked only to measure: what it names as removed is what would go, and stands. Known to whoever asked and
    /// set there (<see cref="ISyncTransport.RemoveWorkersAsync"/>), never sent: a host answers what it was asked.
    /// </summary>
    [JsonIgnore]
    public bool Measured { get; init; }

    /// <summary>
    /// Each directory entry the removal's walk claimed for a copy, as this machine spells it - of the copies hosts keep in a
    /// tree, as the one walk that finds them claimed them (<see cref="LocalSyncTransport.HostCopiesIn"/>): each copy, those it
    /// removed or would, those it left, and any it had not reached where it was stopped, and each directory aside of one it
    /// stopped at. What a removal of the tree that holds them leaves out of the tree's own work. Empty for every other family,
    /// whose copies its slot holds. Known where the walk ran, never sent.
    /// </summary>
    [JsonIgnore]
    public IReadOnlyList<string> Found { get; init; } = [];

    /// <summary>
    /// Whether what holds a place in the tree held the removal off - a sync's write into a copy in it, or another removal,
    /// met by the removal's hold of the tree, or, where it was only measured, holding a copy's place, which would hold that
    /// hold off: of the copies hosts keep in a tree (<see cref="LocalSyncTransport.RemoveHostCopiesInTreeAsync(string, RunId, TreeTaken, CancellationToken)"/>),
    /// none is then removed, each left held, and the tree is kept whether its removal is forced or not - a force never takes
    /// another's hold. False for every other family. Known where the walk ran, never sent.
    /// </summary>
    [JsonIgnore]
    public bool HeldOff { get; init; }

    /// <summary>
    /// Whether who holds a place in the tree could not be told - the record of the places of hosts' copies did not read, or the
    /// removal's hold of the tree could not be taken - so a sync writing into a copy there is not ruled out, which what offers
    /// a force past it says. False for every other family. Known where the walk ran, never sent.
    /// </summary>
    [JsonIgnore]
    public bool PlacesUntold { get; init; }

    /// <summary>
    /// The place the walk could not see past that ended the removal once something of it had gone, or
    /// <see langword="null"/> where none did: what is here is what it had done by then. Met before anything went, or where
    /// the removal was asked only to measure, the place is raised instead. Weighed beside what was left as the refusal it is
    /// (<see cref="EndBeside"/>), as an interruption is, so a removal a place ended is never one that passed, whoever reads
    /// its end; a command that asked says what went and then ends on the place itself, naming it.
    /// </summary>
    public UntoldPlace? Untold { get; init; }

    /// <summary>
    /// What the workers removed held together, summed as they are set (<see cref="Removed"/>, <see cref="SyncServe.Together"/>)
    /// - as it is made, a host's answer as it is read, and as a copy of one is given others - so a removal whose workers
    /// pass what a count of bytes holds together is refused as an answer this build cannot read before any of it is said,
    /// and the sum is always its workers'.
    /// </summary>
    [JsonIgnore]
    public long Bytes => _removed.Bytes;

    /// <summary>
    /// This removal and <paramref name="then"/> as one: what each removed and left, this one's first, and stopped where
    /// either was, the place that ended either kept (<see cref="Untold"/>) - so a removal stopped part way is never said as
    /// finished for one that came after it and found nothing to stop in.
    /// </summary>
    /// <param name="then">The removal that came after this one.</param>
    public WorkersRemoval And(WorkersRemoval then)
    {
        ArgumentNullException.ThrowIfNull(then);

        return new WorkersRemoval([.. Removed, .. then.Removed], [.. Left, .. then.Left])
        {
            Interrupted = Interrupted || then.Interrupted,
            Measured = Measured || then.Measured,
            Untold = Untold ?? then.Untold,
            Found = [.. Found, .. then.Found],
            HeldOff = HeldOff || then.HeldOff,
            PlacesUntold = PlacesUntold || then.PlacesUntold,
        };
    }

    /// <summary>
    /// What became of the workers, as the one verdict every command that removes them reads: refused-locked where a
    /// sweep still running holds one, which ends by waiting; where one could not be removed, or told, the verdict its code
    /// comes to by the one map of such a code (<see cref="WorkerLeft.Verdict"/>, <see cref="Verdicts.OfACopyLeft"/>) -
    /// file-failed for a file the harness met (16), stopped where a stop left it part way (130), failed for a program it ran
    /// (20) and for a refusal (a marker that does not hold what the harness writes, 13), as where a place ended the removal
    /// (<see cref="Untold"/>); stopped where the removal was stopped before each had been dealt with; and passed where none of that is - the most
    /// fundamental of them where several are, by the one rule of a removal that leaves copies (<see cref="Verdicts.OfARemoval"/>).
    /// A command's own code for it is <see cref="ExitCode"/>.
    /// </summary>
    [JsonIgnore]
    public LegVerdict Verdict => End.Verdict;

    /// <summary>
    /// The worker that keeps its tree from being removed with the others, or <see langword="null"/> where none does: of
    /// those of the kind <see cref="Verdict"/> ranks first, the one whose code is the highest among them, the first found
    /// where two carry it (<see cref="Verdicts.OfARemoval"/>, the one rule of every removal that leaves copies, a worktree's
    /// copies on hosts among them) - so what is said of it is what the verdict says, and its code the one a deletion ends
    /// in among several: one left for a file failure the harness met (16) and one for a marker that does not hold what the
    /// harness writes (13) end it in 16, whatever order they were found in. A worker may be left stopped - a stop left its
    /// removal part way (130) - and is kept so where stopped is the verdict; where the removal alone was stopped before
    /// each had been dealt with, and no worker was left as anything its verdict ranks first, none is kept, and the stop's
    /// code is the command's (<see cref="ExitCode"/>); nor is one where the place that ended the removal ranks first
    /// (<see cref="Untold"/>).
    /// </summary>
    [JsonIgnore]
    public WorkerLeft? Kept => End.KeptAt is { } at && at < Left.Count ? Left[at] : null;

    /// <summary>
    /// The code a command that removes the workers ends in where they keep its tree: the code the worker that keeps it
    /// carries (<see cref="Kept"/>, <see cref="WorkerLeft.ExitCode"/>) - one a sweep still running holds refused, one that
    /// could not be removed or told in the code of what left it so, a file the system would not let go or a marker the
    /// disk would not give a file failure the harness met (<see cref="HarnessExit.FileFailed"/>), a marker that does not
    /// hold what the harness writes there refused (<see cref="HarnessExit.Refused"/>); and a stop - a worker a stop left
    /// part way (130), or the removal stopped before each had been dealt with, none kept - the stopped verdict's, as every
    /// stop a command carries ends it (<see cref="Verdicts.ExitCodeFor"/>, <see cref="HarnessExit.Incomplete"/>: a deletion
    /// stopped part way), the command a person interrupted saying 130 by its own word;
    /// <see langword="null"/> where nothing keeps it (<see cref="Verdict"/> passed). The one code every command
    /// that removes them reads, so a worker left so and the copy it is kept in, left for the same failure, end a command
    /// in the same code.
    /// </summary>
    [JsonIgnore]
    public int? ExitCode => End.ExitCode;

    /// <summary>What the removal ends in, by the one rule of a removal that leaves copies: each worker left by its verdict and code, the place that ended it, and the interruption.</summary>
    private RemovalEnd End => EndBeside([]);

    /// <summary>
    /// <paramref name="removed"/>, where neither it nor a worker in it is none (<see cref="SyncServe.AnsweredEach{T}"/>), and
    /// what its workers hold together (<see cref="SyncServe.Together"/>): the one place a removal's workers are set and weighed.
    /// </summary>
    private static (IReadOnlyList<WorkerRemoved> Workers, long Bytes) Weighed(IReadOnlyList<WorkerRemoved>? removed)
    {
        var each = SyncServe.AnsweredEach(removed, Answered, "removed");

        return (each, SyncServe.Together(each.Select(worker => worker.Bytes), "the mutation workers removed"));
    }

    /// <summary>
    /// What the removal ends in beside what else kept its tree from being removed, by the one rule of a removal that leaves
    /// copies (<see cref="Verdicts.OfARemoval"/>): each worker left by its verdict and code, in order, then each of
    /// <paramref name="beside"/> - a family of copies that could not be looked for, weighed by what kept it - then the place
    /// that ended the removal, as the refusal it is (<see cref="Untold"/>, <see cref="HarnessExit.Refused"/>), and the
    /// interruption. Where what ends it is one of <paramref name="beside"/>, or the place after them, the end's
    /// <see cref="RemovalEnd.KeptAt"/> is past every worker left (<see cref="Left"/>).
    /// </summary>
    /// <param name="beside">What else kept the tree, each by its verdict and its code.</param>
    public RemovalEnd EndBeside(IReadOnlyList<(LegVerdict Verdict, int ExitCode)> beside)
        => Verdicts.OfARemoval(
            [
                .. Left.Select(worker => worker.Ranked()),
                .. beside,
                .. Untold is null ? Array.Empty<(LegVerdict, int)>() : [(Verdicts.OfACopyLeft(HarnessExit.Refused), HarnessExit.Refused)],
            ],
            Interrupted);
}

/// <summary>One mutation worker removed, or that would be.</summary>
/// <param name="Path">Where it was, spelt from the tree it was asked about.</param>
/// <param name="Bytes">How many bytes its files held.</param>
public sealed record WorkerRemoved(string Path, long Bytes)
{
    /// <summary>How many bytes its files held: none or more (<see cref="SyncServe.ByteCount"/>).</summary>
    /// <exception cref="ArgumentException">It is below none.</exception>
    public long Bytes { get; } = SyncServe.ByteCount(Bytes, "mutation worker");
}

/// <summary>One directory of a tree's mutation workers left where it is.</summary>
/// <param name="Path">Where it is.</param>
/// <param name="Why">Why it was left, as a line says it.</param>
/// <param name="As">What it was left as, which says what would have it go.</param>
/// <param name="Claim">
/// What the claim of its family's own that holds it records of the run holding it - its machine, its process, its run and
/// when it claimed it - where it was left held and such a claim, read, names that run; <see langword="null"/> otherwise.
/// </param>
/// <param name="Code">
/// The code of what left it not removed: what stopped its removal, as the one owner of the code of what stopped work gives
/// it (<see cref="KnownCauses.CodeOfWhatStopped(Exception)"/>) - a file the system would not let go, what a removal left
/// aside that could not be removed, a file failure the harness met, <see cref="HarnessExit.FileFailed"/>; a refusal raised
/// in a code of its own, that code - or why its marker could not be read, as the copy found carries it
/// (<see cref="HostCopyFound.ProblemCode"/>): a marker the disk would not give a file failure the harness met
/// (<see cref="HarnessExit.FileFailed"/>), one that does not hold what the harness writes there refused
/// (<see cref="HarnessExit.Refused"/>). Given for a copy left not removed, and for no other.
/// </param>
/// <exception cref="ArgumentException">
/// A claim is given for a copy left otherwise than held, or a code for one left otherwise than not removed, or none, or
/// success, for one left not removed - as made, or as a host's answer is read.
/// </exception>
/// <remarks>
/// What it was left as, its claim and its code are set only as it is made, each checked against what it was left as there:
/// none can be set on a copy of one, so every way one is made - a copy of another among them - holds the check.
/// </remarks>
public sealed record WorkerLeft(string Path, string Why, WorkerLeftAs As, LogOwner? Claim = null, int? Code = null)
{
    /// <summary>What answers a worker left, as a refusal of a member of it answered as none names it.</summary>
    private const string Answered = "A mutation worker left";

    /// <inheritdoc cref="WorkerLeft" path="/param[@name='Path']"/>
    /// <exception cref="ArgumentException">It is answered as none (<see cref="SyncServe.Answered{T}"/>).</exception>
    public string Path
    {
        get => _path;
        init => _path = SyncServe.Answered(value, Answered, "path");
    }

    /// <inheritdoc cref="WorkerLeft" path="/param[@name='Why']"/>
    /// <exception cref="ArgumentException">It is answered as none (<see cref="SyncServe.Answered{T}"/>).</exception>
    public string Why
    {
        get => _why;
        init => _why = SyncServe.Answered(value, Answered, "why");
    }

    private readonly string _path = SyncServe.Answered(Path, Answered, "path");
    private readonly string _why = SyncServe.Answered(Why, Answered, "why");

    /// <inheritdoc cref="WorkerLeft" path="/param[@name='As']"/>
    public WorkerLeftAs As { get; } = As;

    /// <summary>
    /// Which copy was left: one of the family the removal removes, as the family's claims say it
    /// (<see cref="ICopyClaims.Copy"/>) - a mutation worker, or a leg copy - or, where a host asked for a tree's copy finds a
    /// run in it, that copy itself or a leg copy kept in it; or a copy a host keeps on this machine that lies in a worktree
    /// (<see cref="KeptCopy.Host"/>), held by a run in it or in a leg copy kept in it, or by a sync's write holding its place,
    /// whichever lock that was asked of carried with it (<see cref="Asked"/>) - which says how a line names it
    /// (<see cref="Worktrees.KeptCopyLine.Called"/>), and nothing of how it is weighed.
    /// </summary>
    public KeptCopy Copy { get; init; }

    /// <summary>
    /// What it holds, or why that could not be counted, where the removal was asked only to measure: what it leaves is there
    /// too. <see langword="null"/> for a removal's, which says what went.
    /// </summary>
    public CopyHolding? Holds { get; init; }

    /// <summary>
    /// What a lock of this machine was asked for the run that holds it, and which lock - the copy's own, for a host's copy
    /// kept here or a leg copy kept in one (<see cref="Legs.LegCopies.InIt"/>), or the record of the holds on the
    /// places of hosts' copies, for one whose place a sync's write holds (<see cref="RunLock.PlaceAsked"/>) - where it was
    /// left held so; <see langword="null"/> otherwise, and for one a claim holds (<see cref="Claim"/>). Set where it is asked
    /// on this machine, so whoever names the holder after asks the same lock the same thing; never sent: a host answers its
    /// own copies, and the holder of one is named there.
    /// </summary>
    /// <exception cref="ArgumentException">It is given for a copy not left held.</exception>
    [JsonIgnore]
    public LockAsked? Asked
    {
        get => _asked;
        init => _asked = value is null || As == WorkerLeftAs.Held
            ? value
            : throw new ArgumentException($"A lock asked is carried by '{Path}', which was not left held: only a copy left held is held by a lock.");
    }

    private readonly LockAsked? _asked;

    /// <inheritdoc cref="WorkerLeft" path="/param[@name='Claim']"/>
    public LogOwner? Claim { get; } = Claim is null || As == WorkerLeftAs.Held
        ? Claim
        : throw new ArgumentException($"A claim is carried by '{Path}', which was not left held: only a copy left held is held by a claim.");

    /// <inheritdoc cref="WorkerLeft" path="/param[@name='Code']"/>
    public int? Code { get; } = As == WorkerLeftAs.NotRemoved
        ? Code is { } code && code != HarnessExit.Success
            ? Code
            : throw new ArgumentException($"'{Path}' was left not removed with no code of what left it so: one left not removed carries the code of a failure.")
        : Code is null
            ? null
            : throw new ArgumentException($"A code is carried by '{Path}', which was not left not removed: only a copy left not removed carries the code of what left it.");

    /// <summary>
    /// The code it leaves a command that removes it in: held, refused (<see cref="HarnessExit.Refused"/>, its verdict's),
    /// which ends by waiting; not removed, the code of what left it so (<see cref="Code"/>) - but a stop's, a removal of it
    /// stopped part way (130, or the stopped verdict's 21), which the removal ends in as the stopped verdict's code
    /// (<see cref="HarnessExit.Incomplete"/>, <see cref="Verdicts.OfARemoval"/>): 21 for a stop on a host or part way, a
    /// deletion stopped part way, while a command that was itself interrupted ends 130, said by its own word
    /// (<see cref="WorkersRemoval.ExitCode"/>); somebody's, none - nothing that keeps its tree.
    /// </summary>
    [JsonIgnore]
    public int? ExitCode => As switch
    {
        WorkerLeftAs.NotRemoved => Code,
        WorkerLeftAs.Somebodys => null,
        _ => Verdicts.ExitCodeFor(Verdict),
    };

    /// <summary>
    /// What it says of its tree, as the one verdict every command that removes such copies reads, and every line that
    /// says one weighs: held, refused-locked, which ends by waiting; not removed, the verdict the code of what left it so
    /// comes to by the one map of such a code (<see cref="Code"/>, <see cref="Verdicts.OfACopyLeft"/>) - a file the harness
    /// met file-failed (16), a program it ran failed (20), a stop that left it part way stopped (130), and a refusal (a
    /// marker that does not hold what the harness writes, 13) failed, which waiting never ends; somebody's, passed -
    /// nothing that keeps its tree. The one place that maps what a copy was left as.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">It was left as something this build cannot weigh.</exception>
    [JsonIgnore]
    public LegVerdict Verdict => As switch
    {
        WorkerLeftAs.Held => LegVerdict.RefusedLocked,
        WorkerLeftAs.NotRemoved => Verdicts.OfACopyLeft(Code!.Value),
        WorkerLeftAs.Somebodys => LegVerdict.Passed,
        _ => throw new ArgumentOutOfRangeException(nameof(As), As, "This build cannot weigh what a copy was left as."),
    };

    /// <summary>
    /// What it adds to the end of a removal that left it, by the one rule of a removal that leaves copies
    /// (<see cref="Verdicts.OfARemoval"/>): its verdict (<see cref="Verdict"/>) and its code (<see cref="ExitCode"/>) -
    /// success for one that is somebody's, which keeps nothing. The one part a worker left gives every removal that weighs
    /// it, the workers' own (<see cref="WorkersRemoval.EndBeside"/>) and a clean's of a leg's copies alike.
    /// </summary>
    public (LegVerdict Verdict, int ExitCode) Ranked() => (Verdict, ExitCode ?? HarnessExit.Success);

    /// <summary>
    /// The refusal of a removal of one whole copy that this keeps, carrying it (<see cref="HarnessException.KeptBy"/>), in the
    /// code it leaves a command in: the one maker of it, where the removal finds it and where a host answers it.
    /// </summary>
    /// <param name="said">The refusal's words.</param>
    internal HarnessException Keeps(string said) => new(ExitCode ?? HarnessExit.Refused, said) { KeptBy = this };

    /// <summary>Why it was left, naming it: its path first, where what is said of it does not name it already.</summary>
    public string Told() => Why.Contains(Path, StringComparison.Ordinal) ? Why : $"'{Path}': {Why}";

    /// <summary>
    /// <paramref name="copy"/>, left not removed because whether a run holds it cannot be told - what the asking
    /// (<see cref="ICopyClaims.Keeping"/>) raised is a failure no place made (<see cref="KnownCauses.Unplaced"/>, the one
    /// test every removal of copies kept in a tree that asks catches by): a file failure the harness met, or a refusal of
    /// its own, a lock, the record beside it or a sweep's claim that does not read; a place the walk could not see past,
    /// or a refusal carrying one, is no answer of the removal's and passes its catch, as every untold place does -
    /// in the code of what kept it from being told (<see cref="KnownCauses.CodeOfWhatStopped(Exception)"/>) - refused (13)
    /// where a lock, a record or a claim does not read, a file failure the harness met (16) where the disk would not give
    /// it - so failed or file-failed by the one map of such a code (<see cref="Verdicts.OfACopyLeft"/>), never held, which
    /// waiting would end: nothing that waiting ends is known to keep it. The one way every removal of copies kept in a tree
    /// leaves such a copy, and says it, whatever else it goes on to remove.
    /// </summary>
    /// <param name="copy">Where the copy is.</param>
    /// <param name="asked">What the asking raised.</param>
    public static WorkerLeft Untold(string copy, Exception asked)
    {
        ArgumentNullException.ThrowIfNull(asked);

        return new WorkerLeft(copy, asked.Message, WorkerLeftAs.NotRemoved, Code: KnownCauses.CodeOfWhatStopped(asked));
    }

    /// <summary>
    /// Why <paramref name="copy"/>, which a sync made, may not be removed, or <see langword="null"/> where it may: a run
    /// still running holds it, whether one does cannot be told (<see cref="Untold"/>), or what it holds could not be counted
    /// (<see cref="Uncounted"/>) - asked in that order. The one owner of the question, for every removal of copies kept in a
    /// tree and every dry run of one: a clean, the removal of a tree's slots, and a sweep's of the workers beyond its cap.
    /// </summary>
    /// <param name="copy">The copy, as a listing found it.</param>
    /// <param name="heldBy">Asks the family for the run that holds it, as a line says one.</param>
    public static WorkerLeft? Keeping(HostCopyFound copy, Func<CopyHolder?> heldBy)
    {
        ArgumentNullException.ThrowIfNull(copy);
        ArgumentNullException.ThrowIfNull(heldBy);

        CopyHolder? holder;

        try
        {
            holder = heldBy();
        }
        catch (Exception ex) when (KnownCauses.Unplaced(ex))
        {
            return Untold(copy.Path, ex);
        }

        return holder is not null ? new WorkerLeft(copy.Path, holder.Said, WorkerLeftAs.Held, holder.Claim)
            : copy.Unmeasured is { } unmeasured ? Uncounted(copy.Path, unmeasured)
            : null;
    }

    /// <summary>
    /// <paramref name="copy"/>, left not removed because what it holds could not be counted, in the code of what kept it: a
    /// removal says what went, so a copy that could not be looked in is left, and the others go.
    /// </summary>
    /// <param name="copy">Where the copy is.</param>
    /// <param name="unmeasured">Why it could not be counted.</param>
    public static WorkerLeft Uncounted(string copy, CopyUnmeasured unmeasured)
    {
        ArgumentNullException.ThrowIfNull(unmeasured);

        return new WorkerLeft(copy, $"what it holds could not be measured: {unmeasured.Why}", WorkerLeftAs.NotRemoved, Code: unmeasured.Code);
    }

    /// <summary>
    /// <paramref name="aside"/>, what an earlier removal of a copy left aside, left there still, as it could not be measured or
    /// removed, in the code of what kept it: its own problem, so whatever asks goes on to the rest. The one way every removal of
    /// copies kept in a tree, and every dry run of one, leaves one and says it.
    /// </summary>
    /// <param name="aside">Where it is.</param>
    /// <param name="measuring">Whether it was only to be measured.</param>
    /// <param name="met">What kept it.</param>
    internal static WorkerLeft Aside(string aside, bool measuring, Exception met)
    {
        ArgumentNullException.ThrowIfNull(met);

        return new WorkerLeft(
            aside,
            $"what a removal left aside could not be {(measuring ? "measured" : "removed")}: {met.Message}",
            WorkerLeftAs.NotRemoved,
            Code: KnownCauses.CodeOfWhatStopped(met));
    }

    /// <summary>
    /// <paramref name="directory"/> - a copy, or what an earlier removal left aside of one - whose removal a stop ended part
    /// way: left there, its marker last so what is left of it is still the harness's to remove, said so
    /// (<see cref="LocalSyncTransport.StoppedPartWay"/>), in the code of what stopped it
    /// (<see cref="KnownCauses.CodeOfWhatStopped(Exception)"/>). The one way every removal of copies kept in a tree leaves one.
    /// </summary>
    /// <param name="directory">Where it is.</param>
    /// <param name="stop">The stop that ended its removal.</param>
    internal static WorkerLeft PartWay(string directory, Exception stop)
    {
        ArgumentNullException.ThrowIfNull(stop);

        return new WorkerLeft(directory, LocalSyncTransport.StoppedPartWay, WorkerLeftAs.NotRemoved, Code: KnownCauses.CodeOfWhatStopped(stop));
    }
}

/// <summary>
/// What a removal's hold of its tree in the record of the places of hosts' copies came to
/// (<see cref="LocalSyncTransport.TreeHeldAsync"/>). The default is a removal's that holds nothing.
/// </summary>
/// <param name="Held">
/// Whether the removal goes on as one that holds it: it was taken, or is held by nothing where the disk had no room to
/// record the hold (<see cref="RunLock.TakenOrAskedAsync"/>) - which holds nothing off, as its warning says.
/// </param>
/// <param name="Holder">
/// What holds a place in the tree, so holds the removal off: the tree it holds, as its entry names it, and the holder as the
/// record says it, with the question of the tree's place it answered - what each line naming it carries, nothing asked again.
/// </param>
/// <param name="Untaken">Why the hold was neither taken nor found held off.</param>
public readonly record struct TreeTaken(bool Held, (string Tree, PlaceHeld By)? Holder, Exception? Untaken)
{
    /// <summary>What letting the record go met beside the holder that held the tree off (<see cref="LockAttempts.Met"/>); null where nothing was.</summary>
    public Exception? Met { get; init; }
}

/// <summary>Which of the copies a removal of those kept in a tree asks about one was (<see cref="WorkerLeft.Copy"/>).</summary>
public enum KeptCopy
{
    /// <summary>A mutation worker kept in the tree, which a sweep mutates.</summary>
    Worker,

    /// <summary>A leg copy kept in the tree, which a run works in.</summary>
    Leg,

    /// <summary>The tree itself, which a run works in.</summary>
    Tree,

    /// <summary>
    /// A copy a host keeps that lies in the tree, where a host's repositoryPath names a directory of it
    /// (<see cref="LocalSyncTransport.RemoveHostCopiesInTreeAsync(string, bool, CancellationToken)"/>), which a run another machine sent works in.
    /// </summary>
    Host,
}

/// <summary>What a directory of a tree's mutation workers was left as, which says whether asking again removes it.</summary>
public enum WorkerLeftAs
{
    /// <summary>Somebody's: nothing the harness may remove, and nothing that keeps its tree.</summary>
    Somebodys,

    /// <summary>Held: a sweep still running holds it, and asking again removes it once the sweep has ended.</summary>
    Held,

    /// <summary>
    /// Not removed: its removal failed or was stopped part way, or what it is could not be told - its marker cannot be
    /// read. Nothing holds it that waiting would end: asking again removes it, or says whose it is, once that is put right.
    /// </summary>
    NotRemoved,
}

/// <summary>
/// Which of the names asked after the file system a copy is on takes for one (<see cref="SyncServe.TakenForOne"/>).
/// </summary>
/// <param name="TakenAs">For each name, the place among them of the first it is taken for: its own where it is none but itself.</param>
public sealed record SyncTakenAnswer(IReadOnlyList<int> TakenAs)
{
    /// <summary>
    /// For each name, the place among them of the first it is taken for, one taken for no other: an answer naming one after it,
    /// or one itself taken for another, is one no build of this tool gives, refused as this build cannot read it.
    /// </summary>
    /// <exception cref="ArgumentException">It is none, or a name is taken for one that is no first.</exception>
    public IReadOnlyList<int> TakenAs { get; } = Firsts(TakenAs);

    private static IReadOnlyList<int> Firsts(IReadOnlyList<int>? takenAs)
    {
        var each = SyncServe.Answered(takenAs, "Which names are taken for one", "takenAs");

        for (var at = 0; at < each.Count; at++)
        {
            if (each[at] < 0 || each[at] > at || each[each[at]] != each[at])
            {
                throw new ArgumentException($"Name {at} was answered taken for name {each[at]}, which is no first of them.");
            }
        }

        return each;
    }
}

/// <summary>The worktree copies a host keeps beside its main copy.</summary>
/// <param name="Copies">One for each, in the order of their names.</param>
public sealed record SyncCopiesAnswer(IReadOnlyList<HostCopyFound> Copies)
{
    /// <summary>
    /// One for each, in the order of their names, what they hold together summed as it is read
    /// (<see cref="SyncServe.Together"/>): an answer whose copies pass what a count of bytes holds together is refused as one
    /// this build cannot read before any of it is said, and so is one whose list, which every build sends, or a copy in it
    /// is answered as none or left out (<see cref="SyncServe.AnsweredEach{T}"/>) - never read as a defect, nor said as a
    /// question the host did not answer.
    /// </summary>
    /// <exception cref="ArgumentException">It is none, or a copy in it is.</exception>
    /// <exception cref="HarnessException">They pass what a count of bytes holds together.</exception>
    public IReadOnlyList<HostCopyFound> Copies { get; } = Weighed(Copies);

    /// <summary><paramref name="copies"/>, where neither it nor a copy in it is none, and what they hold together is a count of bytes.</summary>
    private static IReadOnlyList<HostCopyFound> Weighed(IReadOnlyList<HostCopyFound>? copies)
    {
        var each = SyncServe.AnsweredEach(copies, "A listing of a host's copies", "copies");

        _ = SyncServe.Together(each.Select(copy => copy.Bytes).OfType<long>(), HostCopyFound.KeptCopies);

        return each;
    }
}

/// <summary>One worktree copy a host keeps beside its main copy, as the host found it.</summary>
/// <param name="Name">The name it is kept under: what follows <see cref="HostCopies.WorktreeSuffix"/>.</param>
/// <param name="Path">
/// Where it is, spelt from the repositoryPath the host was asked about, as a sync spells the copy it records, so
/// that the two compare.
/// </param>
/// <param name="Origin">What its marker says of how it came to be.</param>
/// <param name="Bytes">How many bytes its files hold, where they were counted: given so, or <paramref name="Unmeasured"/> in its place.</param>
/// <param name="ProblemCode">
/// The code of why its marker could not be read, where it could not: a marker the disk would not give a file failure the
/// harness met (<see cref="HarnessExit.FileFailed"/>), one that does not hold what this tool writes there refused
/// (<see cref="HarnessExit.Refused"/>) - what a copy, or a worker, left for it ends a command in. Given for a copy whose
/// marker could not be read (<see cref="CopyOrigin.Unreadable"/>), and for no other.
/// </param>
/// <param name="Problem">Why its marker could not be read, given with <paramref name="ProblemCode"/> alone, never empty.</param>
/// <param name="Unmeasured">
/// Why what its files hold could not be counted, in the code of what kept it, given in place of <paramref name="Bytes"/>. The
/// copy's own problem, beside whatever its marker says: the others of its listing are weighed all the same.
/// </param>
/// <exception cref="ArgumentException">
/// A copy whose marker could not be read is given no code, or success, or no words of why, or empty ones
/// (<see cref="UnreadMarker.Of"/>), or another is given either; or what it holds is given both as a count and as why it could
/// not be counted, or as neither; or it is given beside a reading of it that says otherwise (<see cref="Read"/>) - as made, or
/// as a host's answer is read.
/// </exception>
/// <remarks>
/// What its marker says, the code and the words, and what it holds are set only as it is made, each checked there: none can
/// be set on a copy of one, so every way one is made holds the check, and a reader of any never checks it.
/// </remarks>
public sealed record HostCopyFound(string Name, string Path, CopyOrigin Origin, long? Bytes = null, int? ProblemCode = null, string? Problem = null, CopyUnmeasured? Unmeasured = null)
{
    /// <summary>What the copies a host keeps are, as a refusal of what they hold together names them (<see cref="SyncServe.Together"/>).</summary>
    internal const string KeptCopies = "the copies a host keeps";

    /// <summary>
    /// How many bytes its files hold: none or more (<see cref="SyncServe.ByteCount"/>), or <see langword="null"/> where they
    /// could not be counted, which <see cref="Unmeasured"/> then says why - never a size of nothing for one.
    /// </summary>
    /// <exception cref="ArgumentException">It is below none, or given beside why it could not be counted, or neither is given.</exception>
    public long? Bytes { get; } = (Bytes, Unmeasured) switch
    {
        ({ } counted, null) => SyncServe.ByteCount(counted, "copy"),
        (null, not null) => null,
        _ => throw new ArgumentException($"What '{Path}' holds is given as how many bytes, or as why they could not be counted: one of the two, never both nor neither."),
    };

    /// <inheritdoc cref="HostCopyFound" path="/param[@name='Origin']"/>
    public CopyOrigin Origin { get; } = Origin;

    /// <summary>Why its marker could not be read, the pair checked as one (<see cref="UnreadMarker.Of"/>); none where it was read.</summary>
    private readonly (int Code, string Why)? _unread = UnreadMarker.Beside(Origin, ProblemCode, Problem, $"'{Path}'");

    /// <inheritdoc cref="HostCopyFound" path="/param[@name='ProblemCode']"/>
    public int? ProblemCode => _unread?.Code;

    /// <inheritdoc cref="HostCopyFound" path="/param[@name='Problem']"/>
    public string? Problem => _unread?.Why;

    /// <inheritdoc cref="HostCopyFound" path="/param[@name='Unmeasured']"/>
    public CopyUnmeasured? Unmeasured { get; } = Unmeasured;

    /// <summary>
    /// The copy as a removal of it reads it (<see cref="ISyncTransport.ReadMarkerAsync"/>), weighed, where the host's worktree
    /// copies were listed (<see cref="ISyncTransport.ListCopiesAsync"/>): what is at its own place, or that nothing is, and what
    /// an earlier removal of it left aside - so a listing says what a removal would do with it by what that removal goes by,
    /// and <see cref="Bytes"/> is what that removal takes of both, or what the copy holds where it stays
    /// (<see cref="CopyMarkerRead.Together"/>). <see langword="null"/> for a copy
    /// kept in a tree, where what is aside is listed for itself.
    /// </summary>
    /// <exception cref="ArgumentException">
    /// It reads a copy that is not there with nothing aside of it, or says otherwise than the copy found: another origin, code
    /// or words of why its marker could not be read, or another size, or why it has none.
    /// </exception>
    public CopyMarkerRead? Read
    {
        get => field;
        init => field = value is null || Says(value)
            ? value
            : throw new ArgumentException($"'{Path}' was found as a copy its own reading says otherwise of: what is found of a copy is what its removal reads of it.");
    }

    /// <summary>
    /// Whether <paramref name="read"/> says of the copy what it was found as: its marker's - or, the copy itself gone, that of
    /// what is aside of it - and what a removal of it would take (<see cref="CopyMarkerRead.Together"/>).
    /// </summary>
    private bool Says(CopyMarkerRead read)
        => (read.Origin is null ? read.Aside?.Read : read) is { } marked
            && (marked.Origin, marked.ProblemCode, marked.Problem) == (Origin, ProblemCode, Problem)
            && read.Together == (Bytes, Unmeasured);

    /// <summary>The machine its marker says made it, where it has a marker that could be read.</summary>
    public string? CreatedBy { get; init; }

    /// <summary>When its marker says it was made, where it has a marker that could be read.</summary>
    public string? CreatedUtc { get; init; }

    /// <summary>
    /// The tree its marker says it was last made from, as the machine whose sync finished it spells it; none where the
    /// marker names none - one finished by a build from before it was recorded, or one never finished.
    /// </summary>
    public string? Tree { get; init; }

    /// <summary>
    /// The place on the Windows machine that tree lies on, as its marker records it where a WSL distribution synced it from
    /// a mount of that machine's drive (<see cref="CopiedFrom.Place"/>); none where the marker records none. What the other
    /// system of the machine looks for the tree by (<see cref="HostCopyRecord.Look(string, string?, string)"/>), so a copy no
    /// record holds is told its tree's on Windows and in its WSL alike.
    /// </summary>
    public string? Place { get; init; }
}

/// <summary>
/// Why what a copy holds could not be counted (<see cref="HostCopyFound.Unmeasured"/>, <see cref="CopyHolding.Unmeasured"/>),
/// or whether it holds anything could not be told (<see cref="CopyHolding.Unlooked"/>).
/// </summary>
/// <param name="Code">The code of what kept it from being, never success: a file failure the harness met (<see cref="HarnessExit.FileFailed"/>).</param>
/// <param name="Why">Why, in the words of whatever kept it, never empty.</param>
/// <exception cref="ArgumentException">The code is success, or the words are empty - as made, or as a host's answer is read.</exception>
public sealed record CopyUnmeasured(int Code, string Why)
{
    /// <inheritdoc cref="CopyUnmeasured" path="/param[@name='Code']"/>
    public int Code { get; } = Code != HarnessExit.Success
        ? Code
        : throw new ArgumentException("Why what a copy holds could not be counted is given in the code of what kept it, never success.");

    /// <inheritdoc cref="CopyUnmeasured" path="/param[@name='Why']"/>
    public string Why { get; } = !string.IsNullOrWhiteSpace(Why)
        ? Why
        : throw new ArgumentException("Why what a copy holds could not be counted is given in words, never empty.");
}

/// <summary>
/// What looking in a copy came to: how many bytes its files hold, that it holds nothing at all, why its files could not be
/// counted, or why it could not be looked in - one of them, and never two or none, checked here as it is made or read from
/// a host, so that no reader weighs one answer against another.
/// </summary>
/// <param name="Bytes">How many bytes its files hold, where they were counted.</param>
/// <param name="Unmeasured">Why its files could not be counted, where they could not: it keeps nothing from going, as a removal counts nothing.</param>
/// <param name="Unlooked">
/// Why whether it holds anything at all cannot be told, where a copy no marker is in could not be looked in: what decides
/// whether a removal takes it, so that removal leaves it for this, in its code - never said as files that could not be
/// counted, which keep nothing.
/// </param>
/// <param name="Nothing">Whether it holds nothing at all, no file and no link at any depth, which a removal takes whatever marks it.</param>
/// <exception cref="ArgumentException">Two of them are given, or none is - as made, or as a host's answer is read.</exception>
public sealed record CopyHolding(long? Bytes = null, CopyUnmeasured? Unmeasured = null, CopyUnmeasured? Unlooked = null, bool Nothing = false)
{
    /// <inheritdoc cref="CopyHolding" path="/param[@name='Bytes']"/>
    /// <exception cref="ArgumentException">It is below none (<see cref="SyncServe.ByteCount"/>).</exception>
    public long? Bytes { get; } = (Bytes is null ? 0 : 1) + (Unmeasured is null ? 0 : 1) + (Unlooked is null ? 0 : 1) + (Nothing ? 1 : 0) == 1
        ? Bytes is { } bytes ? SyncServe.ByteCount(bytes, "copy") : null
        : throw new ArgumentException(
            "What a copy holds is given as how much, as nothing at all, as why it could not be counted, or as why it could not be looked in: one of them, never two or none.");

    /// <inheritdoc cref="CopyHolding" path="/param[@name='Unmeasured']"/>
    public CopyUnmeasured? Unmeasured { get; } = Unmeasured;

    /// <inheritdoc cref="CopyHolding" path="/param[@name='Unlooked']"/>
    public CopyUnmeasured? Unlooked { get; } = Unlooked;

    /// <inheritdoc cref="CopyHolding" path="/param[@name='Nothing']"/>
    public bool Nothing { get; } = Nothing;

    /// <summary>Why how much it holds is not known, whichever kept it from being; <see langword="null"/> where it is, nothing at all among that.</summary>
    [JsonIgnore]
    internal CopyUnmeasured? Unknown => Unmeasured ?? Unlooked;
}

/// <summary>What an earlier removal of a copy that did not finish left aside of it, beside where the copy is kept (<see cref="RemovalAside"/>).</summary>
/// <param name="Path">Where it is, as the machine it is on spells it.</param>
/// <param name="Read">What it is, read as the copy itself is: its marker, and what looking in it came to.</param>
/// <exception cref="ArgumentException">Nothing is said to be there, or it is said to have left something aside itself - as made, or as a host's answer is read.</exception>
public sealed record CopyAside(string Path, CopyMarkerRead Read)
{
    /// <inheritdoc cref="CopyAside" path="/param[@name='Path']"/>
    public string Path { get; } = SyncServe.Answered(Path, "What a removal left aside", "path");

    /// <inheritdoc cref="CopyAside" path="/param[@name='Read']"/>
    public CopyMarkerRead Read { get; } = Read is { Origin: not null, Aside: null }
        ? Read
        : throw new ArgumentException("What a removal left aside is there, and leaves nothing aside itself.");
}

/// <summary>How a copy came to be, as its marker says: what decides whether removing it takes it.</summary>
public enum CopyOrigin
{
    /// <summary>The harness made it, so removing it takes it.</summary>
    Made,

    /// <summary>The harness took over a directory that was already there, so removing it leaves it.</summary>
    TakenOver,

    /// <summary>Nothing there says the harness made it, so removing it leaves it unless it holds nothing at all.</summary>
    Unmarked,

    /// <summary>Its marker is there and cannot be read, so removing it is refused.</summary>
    Unreadable,
}

/// <summary>
/// What the marker of one copy says, as its host read it there for a removal of that copy (<see cref="SyncServe.ReadMarker"/>,
/// <see cref="ISyncTransport.ReadMarkerAsync"/>): how the copy came to be, or the code and the words of why its marker could
/// not be read - the very words a listing finds the copy with (<see cref="HostCopyFound.Problem"/>) - and the same of what an
/// earlier removal of it left aside (<see cref="Aside"/>), apart. A removal, its dry run and a listing of the copies a host
/// keeps read it alike, the last two asking what each holds as well (<see cref="Holds"/>), so each says it alike, and what
/// that removal does with it is told from it in one place (<see cref="Removal"/>, <see cref="AsideTaken"/>,
/// <see cref="InTheWay"/>).
/// </summary>
/// <param name="Origin">
/// What its marker says of how it came to be; <see langword="null"/> where nothing is at its own root, whatever an earlier
/// removal left aside of it.
/// </param>
/// <param name="ProblemCode">
/// The code of why its marker could not be read, where it could not (<see cref="CopyOrigin.Unreadable"/>), as a listing's copy
/// carries it (<see cref="HostCopyFound.ProblemCode"/>); given for such a marker, and for no other.
/// </param>
/// <param name="Problem">Why its marker could not be read, given with <paramref name="ProblemCode"/> alone, never empty.</param>
/// <exception cref="ArgumentException">
/// A marker that could not be read is given no code, or success, or no words of why, or empty ones, or another is given
/// either (<see cref="UnreadMarker.Beside"/>) - as made, or as a host's answer is read (<see cref="SyncServe.ReadAnswer{T}"/>).
/// </exception>
public sealed record CopyMarkerRead(CopyOrigin? Origin, int? ProblemCode = null, string? Problem = null)
{
    /// <inheritdoc cref="CopyMarkerRead" path="/param[@name='Origin']"/>
    public CopyOrigin? Origin { get; } = Origin;

    /// <summary>Why its marker could not be read, the pair checked as one beside what it says (<see cref="UnreadMarker.Beside"/>).</summary>
    private readonly (int Code, string Why)? _unread = UnreadMarker.Beside(Origin, ProblemCode, Problem, "a copy's marker read");

    /// <summary>
    /// What looking in the copy came to: of one no marker is in (<see cref="CopyOrigin.Unmarked"/>), that it holds nothing at
    /// all or why it could not be looked in, told whether or not it is weighed, as a removal goes by it; of any other, how much
    /// its files hold or why they could not be counted, where that was asked (<see cref="SyncServe.Weigh"/>).
    /// <see langword="null"/> where nothing of it was asked - an unmarked one then holds something - or no copy is there.
    /// </summary>
    /// <exception cref="ArgumentException">
    /// It is given of a copy that is not there, or holding nothing, or not looked in, of one a marker is in, which neither
    /// decides anything of.
    /// </exception>
    public CopyHolding? Holds
    {
        get => field;
        init => field = value is null || (Origin is not null && (Origin == CopyOrigin.Unmarked || value is { Nothing: false, Unlooked: null }))
            ? value
            : throw new ArgumentException("What a copy holds is told of one that is there, and whether it holds anything at all only of one no marker is in.");
    }

    /// <summary>
    /// What an earlier removal of the copy that did not finish left aside of it, which the next removal of it takes first, the
    /// copy itself there or not; <see langword="null"/> where it left nothing.
    /// </summary>
    public CopyAside? Aside { get; init; }

    /// <summary>
    /// What a removal does with the copy at its own place, or with what one left aside where this is what was read of that:
    /// one the harness made, or that holds nothing at all, removed; one taken over, or nobody's, left; none there, nothing to
    /// do; and <see langword="null"/> where it cannot be told, its marker not reading or no look in it answered, which leaves
    /// it. The one place that tells it, for the removal, its dry run and a listing of what it would do.
    /// </summary>
    [JsonIgnore]
    internal CopyRemoval? Removal => Origin switch
    {
        null => CopyRemoval.Absent,
        CopyOrigin.Made => CopyRemoval.Removed,
        CopyOrigin.TakenOver => CopyRemoval.Adopted,
        CopyOrigin.Unmarked when Holds is { Nothing: true } => CopyRemoval.Removed,
        CopyOrigin.Unmarked when Holds is not { Unlooked: not null } => CopyRemoval.NotACopy,
        _ => null,
    };

    /// <summary>What is aside that a removal of the copy takes, before the copy itself; <see langword="null"/> where it takes none.</summary>
    [JsonIgnore]
    internal CopyAside? AsideTaken => Aside is { Read.Removal: CopyRemoval.Removed } ? Aside : null;

    /// <summary>
    /// What is aside that is weighed with the copy (<see cref="Together"/>) and said as part of what it holds: all of it where
    /// the copy itself is not there, and what its removal takes beside it where it takes both (<see cref="AsideTaken"/>). The one
    /// rule of it, which the size of the copy and the words of that size alike read, so the two never say different things of
    /// one copy. <see langword="null"/> where nothing is aside, or what is stays apart: beside a copy that stays where it is, or
    /// one that removal does not take, it is said for itself (<see cref="Aside"/>).
    /// </summary>
    [JsonIgnore]
    internal CopyAside? WeighedAside => Origin is null ? Aside : Removal == CopyRemoval.Removed ? AsideTaken : null;

    /// <summary>
    /// What is aside that is not the harness's to remove, where the copy itself is to be moved there to go: that removal is
    /// refused before any of the copy goes, its mutation workers among it. <see langword="null"/> where nothing is, or the
    /// copy would stay where it is, or is not there.
    /// </summary>
    [JsonIgnore]
    internal CopyAside? InTheWay
        => Removal == CopyRemoval.Removed && Aside is { Read.Removal: CopyRemoval.Adopted or CopyRemoval.NotACopy } ? Aside : null;

    /// <summary>
    /// What the copy holds, with what is aside of it weighed with it (<see cref="WeighedAside"/>): what its removal takes beside
    /// it, or all of it where the copy itself is not there; or, with no size, why one of them has none, the copy's own first - the two as a copy found is given
    /// them (<see cref="HostCopyFound.Bytes"/>, <see cref="HostCopyFound.Unmeasured"/>). What is aside of a copy that stays where it
    /// is, and what that removal does not take, is weighed with nothing: it is said for itself (<see cref="Aside"/>).
    /// </summary>
    /// <exception cref="HarnessException">They pass what a count of bytes holds together.</exception>
    [JsonIgnore]
    internal (long? Bytes, CopyUnmeasured? Unmeasured) Together
    {
        get
        {
            CopyHolding?[] held = [Holds, WeighedAside?.Read.Holds];

            return held.Select(each => each?.Unknown).FirstOrDefault(why => why is not null) is { } unknown
                ? (null, unknown)
                : (SyncServe.Together(held.Select(each => each?.Bytes ?? 0L), "a copy and what is aside of it"), null);
        }
    }

    /// <inheritdoc cref="CopyMarkerRead" path="/param[@name='ProblemCode']"/>
    public int? ProblemCode => _unread?.Code;

    /// <inheritdoc cref="CopyMarkerRead" path="/param[@name='Problem']"/>
    public string? Problem => _unread?.Why;
}

/// <summary>What the far side's root looks like.</summary>
/// <param name="Exists">Whether the root directory is there.</param>
/// <param name="Mark">What the harness has recorded about it.</param>
/// <param name="Configuration">
/// What the configuration the copy holds is, by content, so a sync knows whether placing its own changes the copy;
/// <see langword="null"/> where it holds none, or one that cannot be read.
/// </param>
public sealed record SyncInspectAnswer(bool Exists, CopyMark Mark, string? Configuration = null)
{
    /// <summary>
    /// Where the HEAD of the copy's git repository stands, how that repository names its objects and what it holds of
    /// the history asked of it; <see langword="null"/> where the root is not the top of a repository of its own - one
    /// is then made for it, which holds nothing.
    /// </summary>
    public GitHistoryHeld? Repository { get; init; }

    /// <summary>
    /// The reading the copy holds, as the sync that last finished it recorded it; <see langword="null"/> where it records
    /// none - a copy no finished sync of this build marked, or one whose sync has not finished.
    /// </summary>
    public CopyReading? Reading { get; init; }

    /// <summary>
    /// Whether the file system the root is on, or is to be made on, finds a name in any case, as the root answers, or its
    /// nearest directory that is there (<see cref="ManifestBuilder.FindsNamesInAnyCase"/>): so the plan of a copy the sync is
    /// to make compares the tree's names as the copy will, and a carry of a run's kept artifacts, which reads no copy's
    /// manifest, the names it writes as the copy it writes them into does - and a tree spelling one place - a directory, a
    /// file, a link - two ways the file system finds as one, or such a run spelling so a place a file of it ends at, is refused
    /// (<see cref="HarnessExit.Refused"/>) before anything is
    /// written, a refusal of the run (<see cref="SyncPlan.SpeltTwice"/>). The plan of a copy that is there asks its reading
    /// (<see cref="SyncManifest.NamesIgnoreCase"/>).
    /// </summary>
    public bool NamesIgnoreCase { get; init; }

    /// <summary>
    /// The tree of the machine the copy is a copy of, as its marker records it, whatever its mark; <see langword="null"/>
    /// where the marker names no tree - none is there, or a release from before trees were recorded wrote it.
    /// </summary>
    public CopiedFrom? From { get; init; }
}

/// <summary>What a copy's marker says about how it came to be, and whether the last sync of it finished.</summary>
public enum CopyMark
{
    /// <summary>There is no marker: whatever is there, this tool did not make it.</summary>
    None,

    /// <summary>A copy this tool made, or finished taking over, whose last sync finished.</summary>
    Complete,

    /// <summary>
    /// A copy this tool began taking over and did not finish. Neither the checkout somebody had nor
    /// a copy of the source: some of what was there is already gone, and what is left is not what a
    /// plan would now report, because a plan can only see what survived.
    /// </summary>
    AdoptionStopped,

    /// <summary>
    /// A copy this tool made or took over, which a sync began writing and has not finished - stopped,
    /// or still writing: part of the tree that sync was given and part of the one before, which no run
    /// began with. Still this tool's own, which the next sync puts right; until then a run on what is
    /// staged makes its legs inputs-moved, and a carry writes nothing into it.
    /// </summary>
    Unfinished,
}

/// <summary>
/// One piece of a file read on the far side, whose bytes follow its answer as <see cref="SyncServe.ContentLines"/>, base64
/// encoded so they survive a line of text intact: as many as the file holds from where the piece starts, and at most as many
/// as were asked for.
/// </summary>
/// <param name="Length">
/// How many bytes the whole file holds, as it stood when the piece was read: none or more, refused below none as it is set
/// (<see cref="SyncServe.FileLength"/>).
/// </param>
/// <param name="ContentHash">
/// The SHA-256 the far side computed of the whole file, where the piece starts it; <see langword="null"/> for a later piece,
/// which the machine asking holds to the first piece's. Carried so the machine that asked can check what arrived against
/// what was read, rather than against itself: a hash taken here of the bytes that arrived agrees with them whatever happened
/// on the way.
/// </param>
/// <param name="PieceHash">The SHA-256 the far side computed of the piece's own bytes, before they were encoded and sent.</param>
/// <param name="Executable">Whether the file can be run, where the piece starts it and the far side keeps that; <see langword="null"/> otherwise.</param>
public sealed record SyncFileAnswer(long Length, string? ContentHash, string PieceHash, bool? Executable = null)
{
    /// <summary>How many bytes the whole file holds, as it stood when the piece was read: none or more.</summary>
    /// <exception cref="ArgumentException">It is below none.</exception>
    public long Length { get; } = SyncServe.FileLength(Length);

    /// <summary>
    /// The hash the far side took of the piece as it read it, which every build sends: answered as none, or left out, it is
    /// refused as it is read (<see cref="SyncServe.Answered{T}"/>), an answer this build cannot read - never weighed against
    /// what arrived and said as a file that changed on the way.
    /// </summary>
    /// <exception cref="ArgumentException">It is answered as none.</exception>
    public string PieceHash { get; } = SyncServe.Answered(PieceHash, "A piece of a file", "pieceHash");
}

/// <summary>One piece of a file a <see cref="SyncServe.WritePiece"/> request carries, as the far side reads it.</summary>
/// <param name="Path">The file, relative to the copy's root.</param>
/// <param name="Offset">How many bytes of the file come before the piece.</param>
/// <param name="Bytes">The piece, decoded and checked against the hash its sender took of it.</param>
/// <param name="Whole">The hash of the whole file; empty for a pack of history, which its name says.</param>
public sealed record SyncPieceWrite(string Path, long Offset, byte[] Bytes, string Whole = "");

/// <summary>What one directory of a copy holds, as a pull that names it brings it back.</summary>
/// <remarks>
/// Each list, and each path in it, is refused as it is set where it is none or no way of names below the copy's root
/// (<see cref="PrunedDirectory.WayBelowTheRoot"/>): an answer holding one is one no build of this tool gives, so a host's
/// is refused as a shape this build cannot read (<see cref="SyncServe.ReadAnswer{T}"/>) before any file of it is asked
/// for - never a list or a path of none read as a defect. Its links left out are a list an earlier build did not send, and
/// read as empty; its files, which every build sends, left out are refused as answered as none.
/// </remarks>
/// <param name="Files">Every file below it, by path relative to the copy's root, in the order of their paths.</param>
public sealed record SyncDirectoryListing(IReadOnlyList<SyncListedFile> Files)
{
    /// <summary>What answers these lists, as a refusal of one names it.</summary>
    private const string Answered = "A directory's listing";

    private readonly IReadOnlyList<SyncListedFile> _files = Listed(Files);
    private readonly IReadOnlyList<string> _links = [];

    /// <summary>Every file below it, by path relative to the copy's root, in the order of their paths.</summary>
    /// <exception cref="ArgumentException">It is none, or a file in it is none, or by no way of names.</exception>
    public IReadOnlyList<SyncListedFile> Files
    {
        get => _files;
        init => _files = Listed(value);
    }

    /// <summary>
    /// Every link below it, which the walk neither followed nor read - a directory's with a trailing separator - by path
    /// relative to the copy's root: named, since what a link leads to is nothing the copy holds, and never brought back.
    /// </summary>
    /// <exception cref="ArgumentException">It is none, or a link in it is none, or by no way of names.</exception>
    public IReadOnlyList<string> Links
    {
        get => _links;
        init => _links = PrunedDirectory.WaysBelowTheRoot(value, Answered, "links", link => link is not null && link.EndsWith('/') ? link[..^1] : link);
    }

    /// <summary>
    /// <paramref name="files"/>, each by a way of names below the copy's root (<see cref="PrunedDirectory.WaysBelowTheRoot"/>);
    /// refused where it or one of them is none.
    /// </summary>
    private static IReadOnlyList<SyncListedFile> Listed(IReadOnlyList<SyncListedFile>? files)
        => PrunedDirectory.WaysBelowTheRoot(files, Answered, "files", file => file?.Path);
}

/// <summary>One file a directory of a copy holds.</summary>
/// <param name="Path">Where it is, relative to the copy's root, with forward separators.</param>
/// <param name="Length">How many bytes it holds: none or more, refused below none as it is set (<see cref="SyncServe.FileLength"/>).</param>
public sealed record SyncListedFile(string Path, long Length)
{
    /// <summary>How many bytes it holds: none or more.</summary>
    /// <exception cref="ArgumentException">It is below none.</exception>
    public long Length { get; } = SyncServe.FileLength(Length);
}

/// <summary>
/// The paths a pull was given, each spelt plainly below the copy's root, name by name: made by
/// <see cref="SyncPull.RefuseUnplain"/> alone, so a listing of a pull's files (<see cref="SyncService.PullAsync"/>,
/// <see cref="SyncService.SyncHostsAsync"/>) reads no path that rule has not passed - none naming the whole copy, none
/// holding a '.', a '..' or an empty name.
/// </summary>
public sealed class PlainPullPaths
{
    /// <summary>Holds <paramref name="paths"/>, which <see cref="SyncPull.RefuseUnplain"/> passed.</summary>
    /// <param name="paths">The paths, as given.</param>
    internal PlainPullPaths(IReadOnlyList<string> paths) => Paths = paths;

    /// <summary>The paths, as given.</summary>
    public IReadOnlyList<string> Paths { get; }
}

/// <summary>What a pull brought back, or would.</summary>
/// <param name="Files">Each file, relative to the copy's root: the files named, and every file below each directory named.</param>
/// <param name="Links">Each link below a directory named, passed over: never followed, and never brought back.</param>
public sealed record SyncPull(IReadOnlyList<string> Files, IReadOnlyList<string> Links)
{
    /// <summary>
    /// Why the pull stopped before every file had been brought, where it did; <see langword="null"/> where it brought
    /// them all. <see cref="Files"/> is then what crossed before it, each left where it was written. The code the pull fails
    /// with, what stopped it in its own words, and the place the walk could not see past, where one did.
    /// </summary>
    public KnownCauses.PartWayOf? Stopped { get; init; }

    /// <summary>Each file not brought back, where the pull stopped: the one it stopped at, then every one after it.</summary>
    public IReadOnlyList<string> Left { get; init; } = [];

    /// <summary>
    /// Refuses a path a pull was given that is not spelt plainly below the copy's root, before any host is asked or any copy
    /// read: one naming the whole copy - nothing, separators alone or <c>.</c> alone, a file's or a directory's - which a pull
    /// never brings back, and one holding a <c>.</c>, a <c>..</c> or an empty name - two separators together, or one it starts
    /// with - each named, its names parted as this machine parts a path (<see cref="PathContainment.Forward"/>: on Windows at
    /// either separator, on Linux and macOS at '/' alone, a '\' a character of a name there), the separators a directory's
    /// path ends with ending it, no name - a path below the copy's root is spelt name by name, so what a pull brings back, and
    /// where it lands, is what the path says, never a place its dots or its empty names reach. The one rule of a pull's paths as given: asked before the
    /// hosts are measured (<see cref="SyncService.SyncHostsAsync"/>) and before a copy is read (<see cref="SyncService.PullAsync"/>),
    /// its answer the one way a listing of a pull's files is given its paths (<see cref="PlainPullPaths"/>).
    /// </summary>
    /// <param name="paths">The paths the pull was given.</param>
    /// <returns>The paths, each spelt plainly.</returns>
    /// <exception cref="HarnessException">A path names the whole copy, or holds a '.', a '..' or an empty name (<see cref="HarnessExit.UsageError"/>).</exception>
    public static PlainPullPaths RefuseUnplain(IReadOnlyList<string> paths)
    {
        ArgumentNullException.ThrowIfNull(paths);

        foreach (var path in paths)
        {
            ArgumentNullException.ThrowIfNull(path);

            var whole = PathContainment.Forward(path).TrimEnd('/');

            if (whole is "" or ".")
            {
                throw new HarnessException(
                    HarnessExit.UsageError,
                    $"--pull '{path}' names the whole copy, which a pull never brings back: name a directory in it, or the files.");
            }

            foreach (var name in whole.Split('/'))
            {
                if (name is "" or "." or "..")
                {
                    throw new HarnessException(
                        HarnessExit.UsageError,
                        $"--pull '{path}' holds {(name.Length == 0 ? "an empty name" : $"'{name}'")}, and a pull names a path below the copy's "
                        + "root plainly, name by name: spell it without '.', '..' or an empty name. Nothing was brought back.");
                }
            }
        }

        return new PlainPullPaths([.. paths]);
    }

    /// <summary>
    /// Whether <paramref name="path"/>, as a pull was given it on this machine, names a directory: it ends with a separator of
    /// this machine's (<see cref="PathContainment.IsSeparator"/>) - on Linux and macOS a '\' is a character of a name.
    /// </summary>
    /// <param name="path">A path a pull names.</param>
    public static bool NamesADirectory(string path)
    {
        ArgumentNullException.ThrowIfNull(path);

        return path.Length > 0 && PathContainment.IsSeparator(path[^1]);
    }

    /// <summary>
    /// The directory <paramref name="path"/> names (<see cref="NamesADirectory"/>), as a pull asks for it and says it: its names
    /// parted as this machine parts a path (<see cref="PathContainment.Forward"/>), its closing separator gone.
    /// </summary>
    /// <param name="path">A path a pull names, spelt plainly, that names a directory.</param>
    public static string DirectoryNamed(string path) => PathContainment.Forward(path).TrimEnd('/');
}
