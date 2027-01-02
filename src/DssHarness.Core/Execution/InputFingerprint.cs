using System.Runtime.ExceptionServices;
using System.Security.Cryptography;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Results;

namespace DssHarness.Core.Execution;

/// <summary>One input file as it stood at one moment.</summary>
/// <param name="Path">The file, relative to the tree and always spelled with forward slashes.</param>
/// <param name="Length">Its size in bytes, or <see cref="InputFingerprint.AbsentLength"/> when it was not there.</param>
/// <param name="Content">A hash of its bytes, or <see cref="InputFingerprint.AbsentContent"/> when it was not there.</param>
/// <remarks>
/// Content and size decide whether it changed, never a timestamp. Change is detected by equality,
/// which a clock cannot distort because both readings carry the same distortion; one host's wall
/// clock steps forward by about 25 seconds every few seconds, and those steps reach file
/// modification times. The times it was last written and created are read with it, and compared
/// for equality alone: a watch that can be told of a write made before it began asks them whether a
/// file still stands as the work found it.
/// </remarks>
public sealed record FileFingerprint(string Path, long Length, string Content)
{
    /// <summary>
    /// When it was last written, as read with it; <see langword="null"/> where it was not there or
    /// the time could not be read.
    /// </summary>
    public DateTime? Written { get; init; }

    /// <summary>
    /// When it was created, as read with it; <see langword="null"/> where it was not there or the
    /// time could not be read.
    /// </summary>
    public DateTime? Created { get; init; }

    /// <summary>What the file holds, as everything that compares files compares it.</summary>
    public FileContent Identity => new(Length, Content);

    /// <summary>How it stood as it was read: what a file that still stands so is compared by.</summary>
    public FileStanding Standing => new(Length, Written, Created);
}

/// <summary>An input file that could not be fingerprinted, and why.</summary>
/// <param name="Path">The file, relative to the tree.</param>
/// <param name="Reason">What stopped the reading.</param>
public sealed record UnreadableInput(string Path, string Reason);

/// <summary>
/// Every input as it stood at one moment, together with whatever could not be read. The two are
/// kept apart so that an unreadable snapshot can never be compared as though it were complete.
/// </summary>
/// <param name="Files">Each input's content and size.</param>
/// <param name="Unreadable">Inputs whose bytes could not be read at all.</param>
public sealed record InputSnapshot(IReadOnlyList<FileFingerprint> Files, IReadOnlyList<UnreadableInput> Unreadable)
{
    /// <summary>Whether every declared input was measured. A snapshot that was not is never clean.</summary>
    public bool Complete => Unreadable.Count == 0;
}

/// <summary>What comparing two snapshots established.</summary>
public enum InputChange
{
    /// <summary>Every input held still for the whole phase.</summary>
    Unchanged,

    /// <summary>At least one input changed while the phase ran.</summary>
    Moved,

    /// <summary>Whether they held still could not be established.</summary>
    Unmeasured,
}

/// <summary>What the before and after snapshots, and the watch between them, said together.</summary>
/// <param name="Change">Whether the inputs held still, moved, or could not be measured.</param>
/// <param name="Changed">The inputs that moved, or the ones that could not be measured.</param>
/// <param name="Detail">The sentence the ledger shows.</param>
public sealed record InputComparison(InputChange Change, IReadOnlyList<string> Changed, string Detail)
{
    /// <summary>
    /// The verdict this forces on the leg, or <see langword="null"/> when the inputs held still.
    /// A leg whose inputs moved is not reported as failed even if its tests failed, because what
    /// failed was a tree that never existed.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">
    /// A change this build does not know how to weigh. Raised rather than absorbed by a default
    /// arm: this is the one type whose whole purpose is that an unestablished measurement never
    /// reads as clean, and a silent <see langword="null"/> for a case added later is exactly that.
    /// </exception>
    public ReachedVerdict? Verdict() => Change switch
    {
        InputChange.Unchanged => null,
        InputChange.Moved => ReachedVerdict.Of(LegVerdict.InputsMoved, Detail) with { Named = Changed },
        InputChange.Unmeasured => ReachedVerdict.Of(LegVerdict.Unmeasured, Detail) with { Named = Changed },
        _ => throw new ArgumentOutOfRangeException(nameof(Change), Change, "This build cannot weigh that input change."),
    };
}

/// <summary>
/// Fingerprints the files a leg's tests read, before they start and after they end, and watches
/// them while they run.
/// </summary>
/// <remarks>
/// Edit a file mid-run and some tests see the old one and some the new, and the report describes a
/// tree that never existed. This was measured: eight failures, all passing seconds later on the
/// unchanged tree, because a configuration file was rewritten while the suite ran. The watch exists
/// because two snapshots alone cannot see an edit that was reverted before the suite finished.
/// </remarks>
public sealed class InputFingerprint
{
    /// <summary>The size recorded for an input that was not there.</summary>
    public const long AbsentLength = -1;

    /// <summary>
    /// The content recorded for an input that was not there. Absence is a measurement, and it
    /// compares equal to absence: a file missing before and after did not move. It is unreadability,
    /// not absence, that leaves the question open.
    /// </summary>
    public const string AbsentContent = "absent";

    private readonly IFileSystem _fileSystem;
    private readonly IHostPlatform _platform;
    private readonly IWatchKind _watchKind;

    /// <summary>Fingerprints and watches as this machine does.</summary>
    /// <param name="fileSystem">Reads the files.</param>
    /// <param name="platform">The machine: how its paths compare, what watches there, and what its watches can be told of.</param>
    /// <param name="output">Where it is said, once, that a watch here takes more of the machine than it should.</param>
    public InputFingerprint(IFileSystem fileSystem, IHostPlatform platform, IHarnessOutput output)
        : this(fileSystem, platform, WatchKinds.For(platform, output))
    {
    }

    /// <summary>Fingerprints as this machine does, and watches through <paramref name="watchKind"/>.</summary>
    /// <param name="fileSystem">Reads the files.</param>
    /// <param name="platform">The machine: how its paths compare, and what its watches can be told of.</param>
    /// <param name="watchKind">What watches the directories a watch names.</param>
    internal InputFingerprint(IFileSystem fileSystem, IHostPlatform platform, IWatchKind watchKind)
    {
        _fileSystem = fileSystem;
        _platform = platform;
        _watchKind = watchKind;
    }

    /// <summary>
    /// Fingerprints <paramref name="inputs"/> under <paramref name="root"/> by content and size, on
    /// the host that runs them.
    /// </summary>
    /// <param name="root">The tree the paths are relative to.</param>
    /// <param name="inputs">The inputs, relative to the tree; the caller resolves whatever globbed them.</param>
    /// <param name="cancellationToken">Stops the reading.</param>
    /// <exception cref="UntoldPathException">
    /// An input, or a link it is, leads past a place the walk could not see past: raised, naming the place, never recorded
    /// as an input that could not be read nor read without its times.
    /// </exception>
    public async Task<InputSnapshot> TakeAsync(
        string root,
        IReadOnlyList<string> inputs,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        ArgumentNullException.ThrowIfNull(inputs);

        // Read beside each other, as many at once as this machine has processors - each is a wait for the disk and then one
        // processor's work - and told in the order of their names, whichever ended first.
        string[] ordered = [.. inputs.Distinct(Comparer).OrderBy(input => input, Comparer)];
        var read = new (FileFingerprint? File, UnreadableInput? Unread)[ordered.Length];

        await Parallel.ForEachAsync(
            Enumerable.Range(0, ordered.Length),
            new ParallelOptions { MaxDegreeOfParallelism = Environment.ProcessorCount, CancellationToken = cancellationToken },
            async (at, token) => read[at] = await ReadAsync(ordered[at], token).ConfigureAwait(false)).ConfigureAwait(false);

        return new InputSnapshot([.. read.Select(one => one.File).OfType<FileFingerprint>()], [.. read.Select(one => one.Unread).OfType<UnreadableInput>()]);

        async Task<(FileFingerprint? File, UnreadableInput? Unread)> ReadAsync(string input, CancellationToken token)
        {
            var relative = Normalize(input);
            var full = Path.Combine(root, input);

            try
            {
                return (await FingerprintAsync(relative, full, token).ConfigureAwait(false), null);
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex) || ex is NotSupportedException)
            {
                // Whether a file is there is asked only of what could not be read, so each that is there is looked up once.
                if (!_fileSystem.IsFileOrUnlooked(full))
                {
                    return (new FileFingerprint(relative, AbsentLength, AbsentContent), null);
                }

                // Recorded, never passed over. An input that could not be read is what makes the
                // whole snapshot unusable, and a snapshot short of one file would otherwise compare
                // equal to another snapshot short of the same file. One that leads past a place the
                // walk could not see past is no unread input: it is raised, naming the place.
                return (null, new UnreadableInput(relative, ex.Message));
            }
        }
    }

    /// <summary>
    /// Watches <paramref name="inputs"/> under <paramref name="root"/> for the life of the returned
    /// object, so that an edit made and undone while the suite ran is still caught.
    /// </summary>
    /// <param name="root">The tree the paths are relative to.</param>
    /// <param name="inputs">The inputs, relative to the tree.</param>
    /// <param name="found">The inputs as the work found them: the snapshot the work is compared against.</param>
    /// <remarks>
    /// A watch on macOS can be told of a write made before it began, and a file it is told of there
    /// counts only where it no longer stands as <paramref name="found"/> read it: see
    /// <see cref="InputWatch.ReportsEarlierWrites"/>.
    /// </remarks>
    /// <exception cref="InputsUnwatchedException">The watch could not start: it holds nothing, and the work it was for is not to begin.</exception>
    /// <exception cref="UntoldPathException">
    /// Where the tree, or a link on the way to an input, leads met a place the walk could not see past: it holds nothing,
    /// and the place is named, never left unwatched.
    /// </exception>
    public InputWatch Watch(string root, IReadOnlyList<string> inputs, InputSnapshot found) => Watch(root, inputs, found, heardElsewhere: null);

    /// <summary>
    /// Watches <paramref name="inputs"/> as <see cref="Watch(string, IReadOnlyList{string}, InputSnapshot)"/> does, telling
    /// <paramref name="heardElsewhere"/> of each path the watch hears of that no input is.
    /// </summary>
    /// <param name="root">The tree the paths are relative to.</param>
    /// <param name="inputs">The inputs, relative to the tree.</param>
    /// <param name="found">The inputs as the work found them.</param>
    /// <param name="heardElsewhere">Told of each path no input is, relative to the tree, as the watch hears of it.</param>
    /// <exception cref="InputsUnwatchedException">The watch could not start.</exception>
    /// <exception cref="UntoldPathException">Where the tree, or a link on the way to an input, leads cannot be told past a place.</exception>
    internal InputWatch Watch(string root, IReadOnlyList<string> inputs, InputSnapshot found, Action<string>? heardElsewhere)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        ArgumentNullException.ThrowIfNull(inputs);
        ArgumentNullException.ThrowIfNull(found);

        return new InputWatch(
            _fileSystem,
            root,
            inputs.Select(Normalize),
            Comparer,
            _watchKind,
            reportsEarlierWrites: _platform.Current == PlatformId.MacOs,
            found.Files,
            heardElsewhere);
    }

    /// <summary>
    /// What <paramref name="before"/>, <paramref name="after"/> and <paramref name="watch"/> say
    /// together. An incomplete snapshot, or a watch that lost events it could not read again from the
    /// inputs, or was itself lost, while the work ran, yields <c>unmeasured</c>: there is no escape hatch, because a command that rewrites
    /// its own inputs is a build step, not a test. A watch that could not start never reaches here:
    /// its work was not begun (<see cref="InputsUnwatchedException"/>).
    /// </summary>
    /// <param name="before">The snapshot taken before the phase.</param>
    /// <param name="after">The snapshot taken after it.</param>
    /// <param name="watch">The watch kept while it ran, when one was kept.</param>
    /// <exception cref="UntoldPathException">
    /// A look the watch took again at an input met a place the walk could not see past (<see cref="InputWatch.Untold"/>):
    /// raised, naming the place, never compared.
    /// </exception>
    public static InputComparison Compare(InputSnapshot before, InputSnapshot after, InputWatch? watch = null)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);

        watch?.Weigh();

        if (watch?.Untold is { } untold)
        {
            ExceptionDispatchInfo.Throw(untold);
        }

        var unmeasured = before.Unreadable
            .Concat(after.Unreadable)
            .Select(entry => entry.Path)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(path => path, StringComparer.Ordinal)
            .ToList();

        if (unmeasured.Count > 0)
        {
            return new InputComparison(
                InputChange.Unmeasured,
                unmeasured,
                $"{Describe(unmeasured.Count, "input")} could not be read: {Names.Line(unmeasured, WholeList)}");
        }

        if (watch?.Failure is { } failure)
        {
            return new InputComparison(
                InputChange.Unmeasured,
                [],
                $"{Unwatched}{failure}");
        }

        var moved = Differences(before, after)
            .Concat(watch?.Changed ?? [])
            .Distinct(StringComparer.Ordinal)
            .OrderBy(path => path, StringComparer.Ordinal)
            .ToList();

        // Only where nothing is known to have moved, which says more.
        if (moved.Count == 0 && watch?.Doubt is { } doubt)
        {
            return new InputComparison(InputChange.Unmeasured, [], $"{Unwatched}{doubt}");
        }

        return moved.Count == 0
            ? new InputComparison(InputChange.Unchanged, [], string.Empty)
            : new InputComparison(
                InputChange.Moved,
                moved,
                $"{Describe(moved.Count, "input")} changed: {Names.Line(moved, WholeList)}");
    }

    /// <summary>What a span whose watch cannot answer for it says before why.</summary>
    private const string Unwatched = "the inputs could not be watched while the phase ran: ";

    private static IEnumerable<string> Differences(InputSnapshot before, InputSnapshot after)
    {
        var start = before.Files.ToDictionary(file => file.Path, StringComparer.Ordinal);
        var end = after.Files.ToDictionary(file => file.Path, StringComparer.Ordinal);

        foreach (var (path, first) in start)
        {
            // A file the second snapshot never looked at is a change in what was measured, not
            // evidence that nothing happened to it.
            if (!end.TryGetValue(path, out var last) || last.Identity != first.Identity)
            {
                yield return path;
            }
        }

        foreach (var path in end.Keys.Where(path => !start.ContainsKey(path)))
        {
            yield return path;
        }
    }

    private async Task<FileFingerprint> FingerprintAsync(string relative, string full, CancellationToken cancellationToken)
    {
        // The same hash a sync compares trees by, so "the same file" means one thing throughout: a
        // second implementation would eventually answer differently about one file, and the two
        // places that ask — what to transfer, and whether the inputs held still — would disagree.
        var content = await FileContentHash.OfAsync(_fileSystem, full, cancellationToken).ConfigureAwait(false);
        FileStanding? standing;

        try
        {
            standing = StandingOf(_fileSystem, full);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            // A reading without its times confirms nothing, and is never taken for one that held still. Nor is a link
            // whose walk met a place it could not see past read without them: that is raised, naming the place.
            standing = null;
        }

        return new FileFingerprint(relative, content.Length, content.Content)
        {
            Written = standing?.Written,
            Created = standing?.Created,
        };
    }

    /// <summary>
    /// How the file that is read at <paramref name="path"/> stands now, where a link there leads; <see langword="null"/>
    /// where no file is, which is what a snapshot says is absent.
    /// </summary>
    /// <param name="fileSystem">Where the file is read.</param>
    /// <param name="path">The input, whole.</param>
    /// <exception cref="IOException">It could not be looked up.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not look it up.</exception>
    internal static FileStanding? StandingOf(IFileSystem fileSystem, string path)
    {
        var standing = fileSystem.StandingOf(path);

        return standing is { Link: true } ? fileSystem.StandingOf(fileSystem.ResolveLinks(path)) : standing;
    }

    private static string Describe(int count, string noun) => count == 1 ? $"1 {noun}" : $"{count} {noun}s";

    /// <summary>
    /// Where a comparison's whole list of inputs is, as its detail says after <c>all in</c>: the leg's line in the
    /// ledger, which keeps every one (<see cref="ReachedVerdict.Named"/>).
    /// </summary>
    internal const string WholeList = "the leg's named, in the ledger and --json";

    /// <summary>
    /// This system's separators written <c>/</c> (<see cref="PathContainment.Forward"/>), so one input is one name in the
    /// report on every platform - and on Linux and macOS a <c>\</c> is a character of a name, so <c>a\b/x.c</c> is never
    /// named as <c>a/b/x.c</c>, another file.
    /// </summary>
    private static string Normalize(string path) => PathContainment.Forward(path).TrimStart('/');

    /// <summary>How input paths compare: as this platform compares paths, since that is what decides whether two names are one file.</summary>
    private StringComparer Comparer => _platform.PathComparer();
}

/// <summary>
/// Watches the declared inputs for the life of this object and records every one that changed.
/// </summary>
/// <remarks>
/// Two snapshots cannot see an edit that was undone before the second one was taken, and that is
/// the shape the measured failure took: a configuration file rewritten while the suite ran and
/// restored before it ended. What the watch could not see is reported as <c>unmeasured</c> rather
/// than as nothing found, for the reason an unreadable snapshot is.
/// <para>
/// Which directories to watch is decided here, once; what watches them is an <see cref="IWatchKind"/>,
/// and this is what it tells. A watch that cannot start is never made: the failure leaves, with
/// nothing held, before the work it was for begins.
/// </para>
/// <para>
/// What is looked up for it - as it starts, and as it is told of something, on whichever thread it is - is what the
/// snapshots read, the same file system asked under the isolation the watch began with. So a hidden place is neither
/// watched nor followed into, and nothing that happens in one counts.
/// </para>
/// <para>
/// A link on the way to an input is followed as the watch starts, and where it leads in the tree is watched, never through
/// the link itself: what happens to the file there is heard by the name it has there, made and undone included, and the
/// link being put elsewhere by its own. Nothing is watched where a link leads out of the tree, nor a link that another
/// leads through. There only the snapshots tell, so a change that is undone between them is not seen. Where a link leads
/// past a place the walk could not see past, nothing is watched and the watch is not made, naming the place; met by a look
/// as the watch is told of something, it is kept, and raised by what reads what the watch saw (<see cref="Untold"/>).
/// </para>
/// </remarks>
public sealed class InputWatch : IDisposable, IWatchSink
{
    private readonly Lock _gate = new();
    private readonly IFileSystem _fileSystem;
    private readonly HeldIsolation? _isolation;

    // Each input by its own name, and each by every other name it has in the tree, where a link is on the way to it.
    private readonly Dictionary<string, string> _tracked;
    private readonly Dictionary<string, HashSet<string>> _led;

    // Each directory an input is in or below, by every name it has in the tree too, and each link on the way to one, with
    // the inputs below it: what it takes with it as it goes, arrives or changes its name.
    private readonly Dictionary<string, HashSet<string>> _below;
    private readonly Dictionary<string, FileFingerprint> _found;
    private readonly HashSet<string> _changed = new(StringComparer.Ordinal);
    private readonly string _root;
    private readonly StringComparison _paths;
    private readonly IReadOnlyList<WatchTarget> _targets;
    private readonly IDisposable _watching;
    private readonly Action<string>? _heardElsewhere;
    private readonly HashSet<string> _holding;

    // The entries the end of the span is weighed by, and how each stood as the watch began, before any of the work.
    private readonly EntryStandings _entries;
    private readonly IReadOnlyDictionary<string, EntryLook> _began;

    // Each entry the watch was told was written to, by its change time as that word was looked at, and each directory it was
    // told of something in: where it was not deaf, and until when.
    private readonly Dictionary<string, DateTime> _toldOf;
    private readonly HashSet<string> _toldIn;

    // Each entry any word was had of, its name's too, that did not stand then as the watch began: something but its mode or
    // its links can have moved its change time.
    private readonly HashSet<string> _toldSince;

    // The inputs word of a change was had of, not yet looked at; one look at a time.
    private readonly Lock _looking = new();
    private readonly HashSet<string> _heard = new(StringComparer.Ordinal);
    private readonly HashSet<string> _words = new(StringComparer.Ordinal);
    private readonly HashSet<string> _names = new(StringComparer.Ordinal);
    private bool _reading;
    private string? _dropped;
    private string? _doubt;
    private string? _failure;
    private UntoldPathException? _untold;

    /// <summary>Watches <paramref name="inputs"/> under <paramref name="root"/>.</summary>
    /// <param name="fileSystem">What the inputs are looked up in: what <paramref name="found"/> was read from.</param>
    /// <param name="root">The tree the paths are relative to.</param>
    /// <param name="inputs">The inputs, relative to the tree, as the configuration declared them.</param>
    /// <param name="comparer">How input paths compare on this platform.</param>
    /// <param name="kind">What watches the directories this names.</param>
    /// <param name="reportsEarlierWrites">Whether the watch can be told of a write made before it began.</param>
    /// <param name="found">The inputs as the work found them.</param>
    /// <param name="heardElsewhere">
    /// Told of each path the watch hears of that no input is, relative to the tree, under the watch's lock: what watching
    /// only where the inputs are keeps down. Never kept here, where a long build's every file would be.
    /// </param>
    /// <exception cref="InputsUnwatchedException">
    /// The tree is not there, or <paramref name="kind"/> could not watch a directory: nothing is held.
    /// </exception>
    /// <exception cref="UntoldPathException">
    /// Where the tree, or a link on the way to an input, leads met a place the walk could not see past: nothing is held.
    /// </exception>
    internal InputWatch(
        IFileSystem fileSystem,
        string root,
        IEnumerable<string> inputs,
        StringComparer comparer,
        IWatchKind kind,
        bool reportsEarlierWrites = false,
        IReadOnlyList<FileFingerprint>? found = null,
        Action<string>? heardElsewhere = null)
    {
        ReportsEarlierWrites = reportsEarlierWrites;
        _fileSystem = fileSystem;

        // The one it began under, which each look is asked under again, on whichever thread hears it.
        _isolation = PhaseIsolation.Held;
        _heardElsewhere = heardElsewhere;
        _found = (found ?? [])
            .GroupBy(file => file.Path, comparer)
            .ToDictionary(group => group.Key, group => group.First(), comparer);
        _root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        _paths = PathCase.ComparisonOf(comparer);
        _tracked = new Dictionary<string, string>(comparer);
        _led = new Dictionary<string, HashSet<string>>(comparer);
        _below = new Dictionary<string, HashSet<string>>(comparer);

        foreach (var input in inputs)
        {
            _tracked[input] = input;
        }

        foreach (var input in _tracked.Values)
        {
            foreach (var directory in Above(input))
            {
                AddTo(_below, directory, [input]);
            }
        }

        if (!Looked(() => _fileSystem.IsDirectoryOrRaise(_root)))
        {
            // Nothing to watch and nothing watched. Left unsaid this would answer every question
            // about the span with "nothing changed", which is the one answer it has not earned.
            throw InputsUnwatchedException.NoTree(_root);
        }

        var (directories, entries) = Looked(Directories);
        _entries = entries;
        _toldOf = new Dictionary<string, DateTime>(comparer);
        _toldIn = new HashSet<string>(comparer);
        _toldSince = new HashSet<string>(comparer);
        _began = Looked(() => entries.Look(ListedAsFound));

        // The root at least, wherever an input is: a directory of inputs that is not there yet is heard arriving.
        _targets = kind.WatchesTheRootWhole ? [WatchTarget.AllTheWayDown(_root)] : directories;

        // The directories an input lies in or above, as the watch watches them: each directory that holds an input
        // of its own for its entries, and each directory above one for the names in it alone, short of the tree's root
        // unless an input is in it. What a write below a directory no input lies in or above is - a build's, a copy's -
        // that watch never hears, and is never told of.
        _holding = new HashSet<string>(_tracked.Keys.Concat(_led.Keys).SelectMany(name => Above(name).Append(Holder(name))), comparer);

        // Last, with everything it tells of in place: a kind may tell of something before it returns.
        _watching = kind.Start(_targets, this);
    }

    /// <summary>
    /// The directories to watch through a kind of a watch for each directory, and how: each directory that holds a tracked
    /// input, or a link on the way to one, for its own entries only; and each directory above one - the root among them -
    /// for the names of the directories in it alone, so that one of those going, arriving or changing its name is heard
    /// wherever the inputs lie. However many there are, and none all the way down. A kind that watches a tree through one
    /// watch of its root takes that alone, and keeps of what it hears what names an input or a directory above one
    /// (<see cref="IWatchKind.WatchesTheRootWhole"/>). Finding them adds every name that each input has in the tree.
    /// </summary>
    /// <remarks>
    /// Not one watch over the whole tree where each directory can be watched for itself. A build writes its objects into
    /// <c>build/&lt;variant&gt;</c>, and other trees build below the worktrees root - a directory init keeps in git by a
    /// placeholder, so it holds a tracked input. Each is inside the tree and not tracked, so a watch reaching down into one
    /// receives every object file, dependency file and generated header those builds emit, and its queue overflows: each
    /// overflow then has every input read again (<see cref="IWatchSink.Overflowed"/>), work a watch of where the inputs lie
    /// never has to do.
    /// <para>
    /// Watching only the directories the inputs are in, and the names in those above them, excludes the build directory,
    /// <c>.git</c>, the worktrees root's trees and every other untracked directory by construction, rather than by a list
    /// of names that would have to be kept correct.
    /// </para>
    /// <para>
    /// Which directories lie above an input is what <see cref="_below"/> keeps, told apart as input paths are on this
    /// platform: where names fold case, a directory two inputs spell two ways is one directory, and one watch.
    /// </para>
    /// <para>
    /// A directory is watched by where it is, with no link on the way, which is how the kind reaches it too
    /// (<see cref="WatchTarget.Root"/>). One that is not there, or is hidden, cannot be watched, nor can what is below it:
    /// its inputs are absent, which the fingerprints on either side of the work report on their own.
    /// </para>
    /// </remarks>
    private (List<WatchTarget> Targets, EntryStandings Entries) Directories()
    {
        var comparer = _tracked.Comparer;
        var tree = Asked(() => _fileSystem.ResolveLinks(_root));
        var holding = new HashSet<string>(comparer);
        var above = new HashSet<string>(comparer) { string.Empty };
        var others = new HashSet<string>(comparer);

        // Where each directory is, by its name in the tree, the tree's own the empty one. A directory is longer than the
        // one it is in, so that one's place is known first.
        var places = new Dictionary<string, string>(comparer) { [string.Empty] = string.Empty };

        foreach (var directory in (string[])[.. _below.Keys.OrderBy(name => name.Length)])
        {
            if (At(directory) is not { } at || KindOf(Full(at)) is not { } kind)
            {
                continue;
            }

            if (kind is not (PathKind.Directory or PathKind.Link))
            {
                // Not there, as far as is told: looked at for it arriving.
                AddTo(_below, at, _below[directory]);
                others.Add(at);
                continue;
            }

            var inputs = _below[directory];
            AddTo(_below, at, inputs);

            if (kind == PathKind.Directory)
            {
                above.Add(at);
                places[directory] = at;
                continue;
            }

            holding.Add(Holder(at));
            others.Add(at);

            if (LedFrom(at, PathKind.Directory) is { } led)
            {
                above.Add(led);
                places[directory] = led;
                AddTo(_below, led, inputs);
                AddAbove(led, inputs);
            }
        }

        foreach (var input in _tracked.Values)
        {
            if (At(input) is not { } at)
            {
                continue;
            }

            holding.Add(Holder(at));
            others.Add(at);

            if (!comparer.Equals(at, input))
            {
                AddTo(_led, at, [input]);
            }

            if (KindOf(Full(at)) == PathKind.Link && LedFrom(at, PathKind.File) is { } led)
            {
                holding.Add(Holder(led));
                others.Add(led);
                AddTo(_led, led, [input]);
                AddAbove(led, [input]);
            }
        }

        return (
            [
                .. holding.Select(directory => Target(directory, WatchTarget.Entries))
                    .Concat(above.Where(directory => !holding.Contains(directory)).Select(directory => Target(directory, WatchTarget.NamesOnly)))
                    .OrderBy(target => target.Directory, StringComparer.Ordinal),
            ],
            new EntryStandings(_fileSystem, Full, comparer, holding.Concat(above), others));

        // Where what has a name in the tree is, no link on the way to it: null where what it is in is not there.
        string? At(string name)
            => !places.TryGetValue(Holder(name), out var holder) ? null
                : comparer.Equals(holder, Holder(name)) ? name
                : holder.Length == 0 ? name[(name.LastIndexOf('/') + 1)..]
                : holder + name[name.LastIndexOf('/')..];

        PathKind? KindOf(string path) => Asked<PathKind?>(() => _fileSystem.KindOf(path));

        // Where a link leads, by its name in the tree: null where that is not in it, or nothing of the kind is there.
        string? LedFrom(string link, PathKind kind)
            => tree is not null && Asked(() => _fileSystem.ResolveLinks(Full(link))) is { } led && SpeltPath.Holds(tree, led, _paths) && KindOf(led) == kind
                ? NameIn(tree, led)
                : null;

        void AddAbove(string name, IReadOnlyCollection<string> inputs)
        {
            foreach (var directory in Above(name))
            {
                above.Add(directory);
                AddTo(_below, directory, inputs);
            }
        }

        // From the tree, or, for one that is outside it, from the directory above the tree that its name begins at.
        WatchTarget Target(string name, Func<string, string?, WatchTarget> made)
            => made(Full(name), Full(string.Join('/', name.Split('/').TakeWhile(part => part == ".."))));
    }

    /// <summary>
    /// What <paramref name="look"/> says; null where it cannot, so there is nothing there to watch - but never where its walk
    /// met a place it could not see past, which may lead to an input: that is raised, naming the place, and nothing is held.
    /// </summary>
    private static T? Asked<T>(Func<T?> look)
    {
        try
        {
            return look();
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex) || ex is ArgumentException)
        {
            return default;
        }
    }

    /// <summary>
    /// What <paramref name="look"/> says under the isolation the watch began with, on whichever thread it is asked, of what
    /// is there now.
    /// </summary>
    private T Looked<T>(Func<T> look)
    {
        using (PhaseIsolation.Enter(_isolation))
        {
            return look();
        }
    }

    /// <summary>The directory <paramref name="name"/> is in: the empty name for the tree.</summary>
    internal static string Holder(string name) => name.LastIndexOf('/') is var at and > 0 ? name[..at] : string.Empty;

    /// <summary>Each directory <paramref name="name"/> is below, short of the tree, the nearest first.</summary>
    private static IEnumerable<string> Above(string name)
    {
        for (var holder = Holder(name); holder.Length > 0; holder = Holder(holder))
        {
            yield return holder;
        }
    }

    /// <summary>Adds <paramref name="inputs"/> to those of <paramref name="name"/>, where that is not the tree, which holds each.</summary>
    private static void AddTo(Dictionary<string, HashSet<string>> named, string name, IReadOnlyCollection<string> inputs)
    {
        if (name.Length == 0)
        {
            return;
        }

        if (!named.TryGetValue(name, out var all))
        {
            named[name] = all = new HashSet<string>(StringComparer.Ordinal);
        }

        if (!ReferenceEquals(all, inputs))
        {
            all.UnionWith(inputs);
        }
    }

    /// <summary>Where what is called <paramref name="name"/> in the tree is.</summary>
    private string Full(string name) => name.Length == 0 ? _root : SpeltPath.ByName(name, _root);

    /// <summary>
    /// What <paramref name="full"/> is called in the tree at <paramref name="tree"/>, this system's separators written
    /// <c>/</c> (<see cref="PathContainment.Forward"/>): the empty name for that itself.
    /// </summary>
    private string NameIn(string tree, string full)
        => SpeltPath.Relative(tree, full, _paths) is var name and not "." ? PathContainment.Forward(name) : string.Empty;

    /// <summary>Whether this watch can be told of a write made before it began, as one on macOS can.</summary>
    /// <remarks>
    /// macOS delivers file events through a service that numbers each one as it reads it, and a watch
    /// takes the events numbered after the one current when it started, so a write made a moment before
    /// is sometimes delivered to a watch that did not exist when it was made. Counted, it read as an
    /// input moving under work that had not begun: on a CI run, a test leg whose fixture was written
    /// just before it ran. So each file such a watch is told of is looked at as it is told: one that
    /// stands as the work found it - there, the same size, and written and created when it was - is one
    /// it was told of late, and counts for nothing; any other counts. Looked at then, and not once the
    /// work is done: a file moved aside and put back reads the same at both ends, and was something else
    /// while the work ran. What goes uncounted is a change told of and undone before that look, by whatever
    /// leaves its time of last write as it was. A file the work found absent, or whose times could not be
    /// read, is never taken for one that stands as it was found. And what such a watch told nothing of is
    /// held, once the work has ended, to how it stood as the watch began (<see cref="Weigh"/>).
    /// </remarks>
    public bool ReportsEarlierWrites { get; }

    /// <summary>The inputs seen changing, in the spelling the configuration declared them in.</summary>
    public IReadOnlyList<string> Changed
    {
        get
        {
            Settle();

            lock (_gate)
            {
                return [.. _changed.OrderBy(path => path, StringComparer.Ordinal)];
            }
        }
    }

    /// <summary>
    /// Each directory watched, and how - for its files, for the names in it alone, or all the way down - in the order of
    /// their paths.
    /// </summary>
    internal IReadOnlyList<WatchTarget> Watched
        => [.. _targets.OrderBy(watched => watched.Directory, StringComparer.Ordinal)];

    /// <summary>
    /// Why the watch can no longer be trusted - events were lost that the inputs could not be read again for, or the watch
    /// itself was, while the work ran - or <see langword="null"/> when it can.
    /// </summary>
    public string? Failure
    {
        get
        {
            Settle();

            lock (_gate)
            {
                return _failure;
            }
        }
    }

    /// <summary>
    /// What was touched while the work ran, and stands as it did, so that what the work read meanwhile cannot be told - an
    /// input, or a directory above one, that events dropped or a watch that told nothing left unsaid - or
    /// <see langword="null"/> where nothing was. Said only where no input is known to have moved.
    /// </summary>
    internal string? Doubt
    {
        get
        {
            Settle();

            lock (_gate)
            {
                return _doubt;
            }
        }
    }

    /// <summary>
    /// Where a look the watch took again at an input, as it was told of something, met a place the walk could not see past
    /// - the first such, naming the place - or <see langword="null"/> where none did. Never read as a change, nor as a span
    /// the watch could not answer for: whatever reads what the watch saw raises it (<see cref="InputFingerprint.Compare"/>).
    /// </summary>
    public UntoldPathException? Untold
    {
        get
        {
            Settle();

            lock (_gate)
            {
                return _untold;
            }
        }
    }

    /// <summary>Stops watching. The changes already recorded stay readable.</summary>
    public void Dispose() => _watching.Dispose();

    /// <inheritdoc/>
    void IWatchSink.Written(string fullPath) => Record(fullPath, written: true);

    /// <inheritdoc/>
    void IWatchSink.Named(string fullPath) => Named(fullPath);

    /// <inheritdoc/>
    void IWatchSink.Lost(string why) => Fail(why);

    /// <summary>Keeps <paramref name="why"/> as why the watch can no longer be trusted, where nothing was kept before it: the first failure is the one said (<see cref="Failure"/>).</summary>
    /// <param name="why">Why.</param>
    private void Fail(string why)
    {
        lock (_gate)
        {
            _failure ??= why;
        }
    }

    /// <inheritdoc/>
    /// <remarks>
    /// Kept, for the end of the span to be weighed by (<see cref="ReadAgain"/>): looked at once however often events are
    /// dropped, and never on the thread they come on, which would drop more of them as it read.
    /// </remarks>
    void IWatchSink.Overflowed(string why)
    {
        lock (_gate)
        {
            _dropped ??= why;
        }
    }

    /// <summary>
    /// Counts each input that no longer stands as the work found it, once events were dropped: as it stands now, against
    /// how the work found it, as word of its change would have counted it. One that stands so was still only where its
    /// change time says so too, and that of each directory above it (<see cref="WeighEntries"/>). An input whose standing
    /// cannot be told - no record of how the work found it, its times unread, or no look at it allowed - leaves the span
    /// unanswered for, with why.
    /// </summary>
    /// <param name="why">What was dropped, as the span's failure says it.</param>
    private void ReadAgain(string why)
    {
        why = why.TrimEnd('.');

        foreach (var declared in _tracked.Values)
        {
            switch (StandsAsFound(declared))
            {
                case true:
                    continue;

                case false:
                    Count(declared);
                    continue;

                default:
                    Fail($"{why}, and the input '{ReportText.Printable(declared)}' cannot be looked at again against how the work found it");
                    return;
            }
        }

        WeighEntries(why);
    }

    /// <summary>
    /// Looks at each input word was had of and not yet looked at, and at every one again where events were dropped: what
    /// the watch says is asked for once this is done, and by nobody before the work has ended.
    /// </summary>
    private void Settle()
    {
        ReadHeard();

        lock (_looking)
        {
            string? dropped;

            lock (_gate)
            {
                (dropped, _dropped) = (_dropped, null);
            }

            if (dropped is not null)
            {
                ReadAgain(dropped);
            }
        }
    }

    /// <summary>
    /// Weighs the end of the span, once the work has ended: what was heard of is looked at, and - where the watch goes
    /// through a service that can fall silent or tell late, as macOS's does - each entry it told nothing of is held to how
    /// it stood as the watch began (<see cref="WeighEntries"/>). So a watch that heard nothing is not believed where
    /// something happened, whatever kept it from hearing.
    /// </summary>
    internal void Weigh()
    {
        Settle();

        if (ReportsEarlierWrites)
        {
            lock (_looking)
            {
                WeighEntries(dropped: null);
            }
        }
    }

    /// <summary>
    /// Holds each entry to how it stood as the watch began, its change time with it: an input written since counts, and one
    /// that was touched and stands as it did - or a directory above it, which takes its inputs with it as it is moved aside
    /// and back - leaves the span in doubt (<see cref="Doubt"/>), since what the work read meanwhile cannot be told.
    /// </summary>
    /// <param name="dropped">
    /// What the watch says was dropped, so that nothing it did not tell is believed; null where nothing was, and what it
    /// told of an entry is taken at its word.
    /// </param>
    private void WeighEntries(string? dropped)
    {
        var now = Looked(() => _entries.Look());
        string? doubt = null;

        foreach (var name in _entries.Names)
        {
            // One whose directory was not there as the watch began, or is not now, is said by that one.
            if (!_began.TryGetValue(name, out var began) || !now.TryGetValue(name, out var stands))
            {
                continue;
            }

            var touch = TouchOf(name, began, stands, now, dropped is not null);

            if (touch == EntryTouch.Written)
            {
                foreach (var input in InputsAt(name))
                {
                    Count(input);
                }
            }
            else if (touch != EntryTouch.None && doubt is null && InputsAt(name).FirstOrDefault(input => Hidden(input) == false) is not null)
            {
                doubt = Doubted(name, touch, dropped);
            }
        }

        if (doubt is not null)
        {
            lock (_gate)
            {
                _doubt ??= doubt;
            }
        }
    }

    /// <summary>
    /// Whether the entry <paramref name="name"/> is taken, as the watch begins, as the listing of its directory says it
    /// stands: only an input that stands there as the work found it, read a moment before. One a listing has otherwise - it
    /// lags behind a file a program still writes to - is asked itself, or it would read as written to meanwhile. Its change
    /// time can lag too, and is then older than the file's own: held to that, the end can only be doubted, never believed.
    /// </summary>
    /// <param name="name">The entry.</param>
    /// <param name="listed">How the listing says it stands.</param>
    private bool ListedAsFound(string name, HeldStanding listed)
        => _found.TryGetValue(name, out var found) && (found.Length, found.Written, found.Created) == (listed.Length, listed.Written, listed.Created);

    /// <summary>What the entry <paramref name="name"/> says was done to it since the watch began.</summary>
    /// <param name="name">The entry.</param>
    /// <param name="began">How it stood then.</param>
    /// <param name="stands">How it stands now.</param>
    /// <param name="now">How each entry stands now.</param>
    /// <param name="dropped">Whether events were dropped, so that nothing told says that no more happened.</param>
    private EntryTouch TouchOf(string name, EntryLook began, EntryLook stands, IReadOnlyDictionary<string, EntryLook> now, bool dropped)
    {
        if (!began.Told || !stands.Told)
        {
            return dropped ? EntryTouch.Untold : EntryTouch.None;
        }

        var root = EntryStandings.IsRoot(name);

        if (began.Standing is not { } then)
        {
            // Not there then: there meanwhile, as far as is told, only where its directory was written to.
            return dropped && (stands.Standing is not null || HolderWritten()) ? EntryTouch.Arrived : EntryTouch.None;
        }

        if (stands.Standing is not { } still || (still.Link, still.Directory) != (then.Link, then.Directory))
        {
            return then is { Regular: true } ? EntryTouch.Written : Untold(byName: true, EntryTouch.Moved);
        }

        if (then.Changed == NoTime || still.Changed == NoTime)
        {
            return dropped ? EntryTouch.Untold : EntryTouch.None;
        }

        if (then.Directory)
        {
            // Written to as well, it can have been moved before it was: only where the directory it is in was written to,
            // as each name put into it or taken out of it writes it.
            return still.Changed == then.Changed ? EntryTouch.None
                : still.Written == then.Written ? Untold(byName: true, EntryTouch.Moved)
                : !root && HolderWritten() ? Untold(byName: false, EntryTouch.Moved)
                : EntryTouch.None;
        }

        return (still.Length, still.Written, still.Created) != (then.Length, then.Written, then.Created) ? EntryTouch.Written
            : still.Changed == then.Changed || (!dropped && Marked()) ? EntryTouch.None
            : Untold(byName: true, EntryTouch.Touched);

        // Whether its mode or its number of links is another, which moves its change time and nothing it holds: a build made it
        // runnable or linked it into its output. macOS tells nothing of a file a link is made of, and late of a mode. Only
        // where the watch told nothing of it since it began: a write or a rename told of can have been what moved its change time too.
        bool Marked()
        {
            if (then.Marks is not { } before || still.Marks is not { } after || before == after)
            {
                return false;
            }

            lock (_gate)
            {
                return !_toldSince.Contains(name);
            }
        }

        // Whether the directory it is in was written to: said to have been where it cannot be told.
        bool HolderWritten()
            => root
                || !(_began.TryGetValue(Holder(name), out var held) && now.TryGetValue(Holder(name), out var holds))
                || held.Standing is not { } before
                || holds.Standing is not { } after
                || before.Written != after.Written;

        // What was told of it was weighed as it was told, where nothing was dropped: told by a write alone, and only where
        // nothing was done to it since that word was looked at.
        EntryTouch Untold(bool byName, EntryTouch touch)
        {
            lock (_gate)
            {
                return !dropped && ((_toldOf.TryGetValue(name, out var told) && told == stands.Standing?.Changed) || (!byName && _toldIn.Contains(name)))
                    ? EntryTouch.None
                    : touch;
            }
        }
    }

    /// <summary>The inputs an entry is, or holds: itself, those a link leads to it from, and those below it.</summary>
    private IEnumerable<string> InputsAt(string name)
    {
        if (name.Length == 0)
        {
            return _tracked.Values;
        }

        IEnumerable<string> itself = _tracked.TryGetValue(name, out var input) ? [input] : [];

        return itself.Concat(_led.GetValueOrDefault(name) ?? []).Concat(_below.GetValueOrDefault(name) ?? []);
    }

    /// <summary>Why the span is unanswered for where the entry <paramref name="name"/> was touched and what it was meanwhile cannot be told.</summary>
    private string Doubted(string name, EntryTouch touch, string? dropped)
    {
        var printable = ReportText.Printable(name);
        var directory = _entries.IsDirectory(name);
        var called = name.Length == 0 ? "the tree itself" : directory ? $"the directory '{printable}'" : $"'{printable}'";
        var what = touch switch
        {
            EntryTouch.Untold => $"whether {called} was changed cannot be told by its times",
            EntryTouch.Arrived => $"{called}, which was not there as the work began, can have been there meanwhile",
            EntryTouch.Moved => $"{called} was touched - moved aside and back, or its mode changed - and what was below it meanwhile cannot be told",
            _ => $"{called} was touched - its change time is another, its size and its other times are not - and what it held meanwhile cannot be told",
        };

        return dropped is null ? $"{what}: the watch told nothing that says what" : $"{dropped}, and {what}";
    }

    /// <summary>What the system gives for a change time where its file system keeps none.</summary>
    private static readonly DateTime NoTime = DateTime.FromFileTimeUtc(0);

    /// <summary>What an entry's times say was done to it.</summary>
    private enum EntryTouch
    {
        /// <summary>Nothing, or nothing that the watch did not tell of.</summary>
        None,

        /// <summary>It was written, replaced or removed.</summary>
        Written,

        /// <summary>It was touched, and stands as it did.</summary>
        Touched,

        /// <summary>It can have been moved aside and back, with all below it.</summary>
        Moved,

        /// <summary>It was not there, and can have been meanwhile.</summary>
        Arrived,

        /// <summary>Its times cannot be read, or its file system keeps none that tells.</summary>
        Untold,
    }

    /// <summary>
    /// Counts what the entry at <paramref name="fullPath"/> arriving, going or changing its name changed: the input
    /// it is, as <see cref="Record"/> counts one, and - where it is a directory that holds inputs or lies above
    /// some - every input in or below it, since each went or arrived with it.
    /// </summary>
    /// <remarks>
    /// Only for a name: a directory merely written to - as one is whenever a file is made in it - took none of its
    /// inputs anywhere, and a build writing beside sources would otherwise count every one of them.
    /// </remarks>
    /// <param name="fullPath">The entry the platform said arrived, went or was renamed.</param>
    internal void Named(string fullPath)
    {
        Record(fullPath);

        if (Relative(fullPath) is not { } relative)
        {
            return;
        }

        // The tree itself is above every input.
        IEnumerable<string> inputs = relative == "."
            ? _tracked.Values
            : _below.TryGetValue(relative, out var below) ? below : [];

        foreach (var input in inputs)
        {
            Hear(input);
        }
    }

    /// <summary>
    /// Counts the input at <paramref name="fullPath"/> as changed, as word of any change to it does: where
    /// the watch can be told of a write made before it began, only once the file no longer stands as the
    /// work found it.
    /// </summary>
    /// <param name="fullPath">The file the platform said changed.</param>
    /// <param name="written">
    /// Whether it said what the file holds or is allowed changed, rather than its name arriving or going: the one word a
    /// change time alone is told by, for a name that went and came back is another thing below it meanwhile.
    /// </param>
    internal void Record(string fullPath, bool written = false)
    {
        if (Relative(fullPath) is not { } relative)
        {
            return;
        }

        if (ReportsEarlierWrites)
        {
            var name = relative == "." ? string.Empty : relative;

            if (name.Length > 0 && _entries.IsDirectory(Holder(name)))
            {
                lock (_gate)
                {
                    _toldIn.Add(Holder(name));
                }
            }

            // Only of what the end is weighed by, never of a build's every file.
            if (_entries.Has(name) && (written || !_entries.IsDirectory(name)))
            {
                Take(written ? _words : _names, name);
            }
        }

        var input = _tracked.GetValueOrDefault(relative);
        var led = _led.GetValueOrDefault(relative);

        if (input is null && led is null)
        {
            lock (_gate)
            {
                // Told of it only where a watch of the inputs' own directories would hear it: in a directory the watch
                // watches - one that holds an input of its own, one above another for its names alone, or the tree's
                // root where an input lies in it. A write anywhere deeper - a build below a slot, an agent's below the
                // worktrees root - is what that watch never hears, and never told of here.
                if (_holding.Contains(Holder(relative)))
                {
                    _heardElsewhere?.Invoke(relative);
                }
            }

            return;
        }

        if (input is not null)
        {
            Hear(input);
        }

        foreach (var other in led ?? [])
        {
            Hear(other);
        }
    }

    /// <summary>
    /// Takes down that word of the input <paramref name="declared"/> was had, for a thread of the watch's own to look at it
    /// at once: the thread that tells of it is, on macOS, the one every watch of the process hears on, and reading a file
    /// on it would make each of them late, and have events dropped.
    /// </summary>
    private void Hear(string declared)
    {
        lock (_gate)
        {
            if (_changed.Contains(declared))
            {
                return;
            }
        }

        Take(_heard, declared);
    }

    /// <summary>Puts <paramref name="name"/> into <paramref name="taken"/>, and has it read where nobody reads yet.</summary>
    private void Take(HashSet<string> taken, string name)
    {
        lock (_gate)
        {
            if (!taken.Add(name) || _reading)
            {
                return;
            }

            _reading = true;
        }

        _ = Task.Run(ReadHeard);
    }

    /// <summary>
    /// Looks at each input word was had of, until none is left: on a thread of the watch's own as word comes, and on that of
    /// whoever asks what the watch saw, which then waits for the look under way. One a look raised at is left to be looked
    /// at again, so that it is raised to who asks.
    /// </summary>
    private void ReadHeard()
    {
        lock (_looking)
        {
            while (true)
            {
                string[] heard;
                string[] words;
                string[] names;

                lock (_gate)
                {
                    heard = [.. _heard];
                    words = [.. _words];
                    names = [.. _names];
                    _heard.Clear();
                    _words.Clear();
                    _names.Clear();
                    _reading = heard.Length + words.Length + names.Length > 0;
                }

                if (heard.Length + words.Length + names.Length == 0)
                {
                    return;
                }

                // Raises nothing: what cannot be told is not held as told.
                foreach (var (word, written) in words.Select(word => (word, true)).Concat(names.Select(name => (name, false))))
                {
                    var changed = Looked(() => _entries.ChangedAt(word));

                    lock (_gate)
                    {
                        if (written && changed is { } at)
                        {
                            _toldOf[word] = at;
                        }

                        if (changed is null || changed != _began.GetValueOrDefault(word).Standing?.Changed)
                        {
                            _toldSince.Add(word);
                        }
                    }
                }

                var looked = 0;

                try
                {
                    for (; looked < heard.Length; looked++)
                    {
                        Count(heard[looked]);
                    }
                }
                finally
                {
                    if (looked < heard.Length)
                    {
                        lock (_gate)
                        {
                            _heard.UnionWith(heard.Skip(looked));
                            _reading = false;
                        }
                    }
                }
            }
        }
    }

    /// <summary>
    /// <paramref name="fullPath"/> as the inputs are spelt, relative to the tree; <see langword="null"/> where it is no path.
    /// By what it says alone: it is whole, as the directory it was heard in is, and the work can have put a link on the way.
    /// </summary>
    private string? Relative(string fullPath) => string.IsNullOrEmpty(fullPath) ? null : PathContainment.Forward(SpeltPath.Relative(_root, fullPath, _paths));

    /// <summary>
    /// Counts the input <paramref name="declared"/> as changed: where the watch can be told of a write made before
    /// it began, only once the file no longer stands as the work found it.
    /// </summary>
    private void Count(string declared)
    {
        lock (_gate)
        {
            if (_changed.Contains(declared))
            {
                return;
            }
        }

        if (Hidden(declared) is not false || (ReportsEarlierWrites && AsFound(declared)))
        {
            return;
        }

        lock (_gate)
        {
            _changed.Add(declared);
        }
    }

    /// <summary>
    /// Whether the input <paramref name="declared"/> is kept from the work by the isolation: null where that cannot be told,
    /// which is kept, for what reads what the watch saw.
    /// </summary>
    /// <remarks>
    /// What is hidden is not there, whatever happens to it: told of, it would say that something is. Where that cannot be
    /// told, it is read as hidden - nothing of it looked at - and the span is left unanswered for, never up to date: no
    /// raise leaves the watch's own thread. Where the walk to it met a place it could not see past, that place is kept, for
    /// what reads what the watch saw to raise (<see cref="Keep"/>), as every look the watch takes keeps one.
    /// </remarks>
    private bool? Hidden(string declared)
    {
        try
        {
            return Looked(() => _fileSystem.IsHidden(Full(declared)));
        }
        catch (UntoldPathException ex)
        {
            Keep(ex);
            return null;
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            Fail(Unjudged(declared, ex));
            return null;
        }
    }

    /// <summary>
    /// Why the span is unanswered for where whether the input <paramref name="declared"/> is kept from the work cannot be
    /// told (<see cref="IFileSystem.IsHidden"/>): the input, and what the walk to it raised.
    /// </summary>
    internal static string Unjudged(string declared, Exception why)
        => $"whether the input '{ReportText.Printable(declared)}' is kept from the work cannot be told ({why.Message.TrimEnd('.')}), so nothing of it was read";

    /// <summary>
    /// Whether the input <paramref name="declared"/> stands now as the work found it, looked at again: absent then and
    /// absent now, or there then and there still, the same size, and written and created when it was; <see langword="null"/>
    /// where that cannot be told - no record of how the work found it, its times unread then, or no look at it allowed now.
    /// </summary>
    private bool? StandsAsFound(string declared)
    {
        if (!_found.TryGetValue(declared, out var found))
        {
            return null;
        }

        FileStanding? now;

        try
        {
            now = Standing(declared);
        }
        catch (UntoldPathException ex)
        {
            Keep(ex);
            return null;
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return null;
        }

        if (found.Length == InputFingerprint.AbsentLength)
        {
            return now is null;
        }

        return found.Written is null || found.Created is null ? null : found.Standing.StandsAs(now);
    }

    /// <summary>
    /// Whether the input <paramref name="declared"/> stands now as the work found it: there, the same
    /// size, and written and created when it was.
    /// </summary>
    private bool AsFound(string declared)
    {
        if (!_found.TryGetValue(declared, out var found) || found.Length == InputFingerprint.AbsentLength)
        {
            return false;
        }

        try
        {
            return found.Standing.StandsAs(Standing(declared));
        }
        catch (UntoldPathException ex)
        {
            Keep(ex);
            return false;
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return false;
        }
    }

    /// <summary>
    /// Keeps <paramref name="untold"/>, where none was kept before, for whatever reads what the watch saw to raise
    /// (<see cref="Untold"/>): a look taken as the watch is told of something is taken on whichever thread hears it, where
    /// nothing raised would reach the work.
    /// </summary>
    private void Keep(UntoldPathException untold)
    {
        lock (_gate)
        {
            _untold ??= untold;
        }
    }

    /// <summary>How the input <paramref name="declared"/> stands now, as a snapshot reads it.</summary>
    private FileStanding? Standing(string declared) => Looked(() => InputFingerprint.StandingOf(_fileSystem, Full(declared)));
}
