using System.Collections.Concurrent;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;

namespace DssHarness.Core.Agents.Isolation;

/// <summary>
/// The hidden places (<see cref="IsolationHidden.Places"/>), for many paths that something isolated work wrote names: each
/// place is told once, by every name a path in it can have (<see cref="PlaceSpellings"/>) and as it was given - one whose names cannot all be
/// told by those told and as it was given, which the isolation refused at its start (<see cref="AgentIsolation"/>). Where
/// a path leads is walked a name at a time by handles, and each step asked whether it is in one before the system is asked anything of what is
/// there (<see cref="Reach"/>); what the walk holds where it ends is what is then asked of.
/// </summary>
/// <param name="fileSystem">Resolves and names each place, and holds the root of each path walked.</param>
/// <param name="windows">
/// What Windows says of where a place is: which machine a path's root is, and what a place of this machine really opens
/// (<see cref="WindowsMountReach.Opened"/>).
/// </param>
/// <param name="hidden">The hidden places.</param>
/// <param name="own">
/// Places that are the isolation's own, as its trees are: a path on another machine, by a name that says which, leads
/// nowhere unless one of them is there too, as asking a machine for one hands it who asks.
/// </param>
public sealed class HiddenPlaces(IFileSystem fileSystem, IWindowsPlaces windows, IReadOnlyList<IsolatedPath> hidden, IReadOnlyList<string>? own = null)
{
    /// <summary>What macOS names any file by, with its volume's number and its own, which say nothing of where it is.</summary>
    private const string ByNumber = "/.vol/";

    /// <summary>
    /// Each place by each name it has, as the one reader of a hidden place's spellings tells them
    /// (<see cref="PlaceSpellings.Of"/>), and as it was given - which those name only where it is the place the system
    /// opens: a hidden place that is a link is hidden itself, as a walk asks of a link before it follows it, as well as
    /// where it leads -, each name on its way with a short form found by that too (<see cref="HiddenSpelt.Shortened"/>), so a
    /// path by any mixture of long and short names is in a place only where it is - weighed as a check that refuses weighs a path (<see cref="RefusingPlaces"/>) - in any letter case or
    /// Unicode form, and by both names macOS gives what is on its data volume, at every depth.
    /// </summary>
    private readonly Lazy<RefusingPlaces> _spelt = new(() =>
    {
        var spellings = new PlaceSpellings(fileSystem, windows);

        var spelt = hidden.Select(place => (place.Path, Spelt: spellings.Of(place))).ToList();

        return new RefusingPlaces(
            spelt.SelectMany(place => place.Spelt.Places.Select(name => name.Path).Prepend(place.Path).Select(name => KeyValuePair.Create(name, place.Path))),
            spelt.SelectMany(place => place.Spelt.Shortened));
    });

    /// <summary>The other machines' shares that the isolation's own places are on, by whichever name: a share's own, or a letter Windows mapped it to.</summary>
    private readonly IReadOnlySet<string> _shares = (own ?? []).Select(place => SpeltPath.Machine(place, windows)).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The hidden place <paramref name="opened"/> lies in, as the system names it or as it is spelt, the innermost where one
    /// is in another; null where none. Each is compared by its key, in any letter case or Unicode form, and by either name
    /// macOS gives what is on its data volume, as a link that leads into one is followed to it under any spelling the
    /// system takes: the path keyed once, and walked down the places' names along its own
    /// (<see cref="RefusingPlaces.Holding"/>) - a key of a path is the keys of its names, joined - in steps linear in it
    /// however many places there are and however deep.
    /// </summary>
    /// <param name="opened">A path with no link on the way.</param>
    public string? Holding(string opened)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(opened);

        return _spelt.Value.Holding(opened);
    }

    /// <summary>
    /// Whether a hidden place is below <paramref name="directory"/>, by either name of each that macOS gives what is on its
    /// data volume (<see cref="RefusingPlaces.AnyBelow"/>): every place from <c>/</c> is below the volume's own name, and
    /// <c>/System/Volumes</c> and <c>/System</c>, with the place's own after it.
    /// </summary>
    /// <param name="directory">A directory, as the system names it.</param>
    public bool AnyBelow(string directory) => _spelt.Value.AnyBelow(directory);

    /// <summary>
    /// Where each place one walk reaches stands among the hidden places, by each name of each, found a name at a time from
    /// the nearest place above it already found (<see cref="RefusingPlaces.Walk"/>): what <see cref="Holding"/> tells of a
    /// path, told of each place of a walk in steps linear in the walk, however deep.
    /// </summary>
    internal RefusingPlaces.Walk Walked() => _spelt.Value.Walked();

    /// <summary>
    /// Where <paramref name="path"/> leads, held, and whether that is in a hidden place, or beyond one that the way leads
    /// through: then as it is spelt from there on, which is what is said of a path where nothing is, so nobody learns from it
    /// whether something is. Walked afresh each time it is asked, by handles, no answer kept from one time to the next - only which directory was judged, held and told again before a walk begins there (<see cref="FromJudged"/>) -: what
    /// isolated work leaves running, and the work of another leg, can put a link on the way at any moment, and no moment is
    /// told when none can. What is asked of what is there is asked of what the walk holds, never of the path again.
    /// </summary>
    /// <param name="path">A path.</param>
    /// <param name="itself">Whether what is at it is asked about, a link as itself, and not what that leads to.</param>
    /// <param name="telling">Told each link the walk follows, and where it leads (<see cref="HeldLinkWalk.To"/>); none where nobody asks.</param>
    /// <exception cref="UntoldPathException">
    /// A place the walk could not see past, named: a directory on the way this process may not pass through or look a name
    /// up in, or that could not be opened for a fault of the system's, a link whose target could not be read or that leads to
    /// no place that can be followed, a root or the directory a <c>..</c> leads to on the way that could not be
    /// held, or a root whose name the system gives could not be taken (<see cref="HeldDirectory.Named"/>), as on a volume
    /// that keeps no file's number.
    /// </exception>
    /// <exception cref="IOException">
    /// The links on the way lead round to each other; a text on the way is no path the system takes; what the system names a
    /// place on the way could not be asked; or
    /// a place the walk took moved while it was judged, or whether it did cannot be told.
    /// </exception>
    /// <exception cref="UnauthorizedAccessException">This process may not ask what the system names a place on the way.</exception>
    internal HeldReach Reach(string path, bool itself, Action<string, string>? telling = null)
        => (telling is null ? FromJudged(path, itself, reading: false) : null) ?? new Walk(this, fileSystem).To(path, itself, telling);

    /// <summary>
    /// Where <paramref name="path"/> leads, as <see cref="Reach"/> walks it, and the file there opened to read before the walk
    /// answers (<see cref="HeldLinkWalk.Read"/>): checked with every place the walk took, so what is read stood where the walk
    /// judged it as the walk answered. Nothing is opened where the path is hidden, or leads to what is no file.
    /// </summary>
    /// <param name="path">A path.</param>
    /// <exception cref="IOException">
    /// As <see cref="Reach"/> raises, or the file could not be opened, or is no regular file, or what tells it from every
    /// other cannot be read.
    /// </exception>
    /// <exception cref="UnauthorizedAccessException">As <see cref="Reach"/> raises, or this process may not read the file.</exception>
    internal HeldReach Read(string path) => FromJudged(path, itself: false, reading: true) ?? new Walk(this, fileSystem).Read(path);

    /// <summary>
    /// What tells each directory a walk judged from every other, by its path: one no link is on the way to, in no hidden place, and that the system names by that very path. Of these places alone, so for as
    /// long as the isolation is held. It answers nothing by itself: what stands at the path is held and told again at every look (<see cref="FromJudged"/>), and no handle is kept from one to the next.
    /// </summary>
    private readonly ConcurrentDictionary<string, byte[]> _judged = new(StringComparer.Ordinal);

    /// <summary>
    /// The look at <paramref name="path"/> walked from the nearest directory above the one it is in that a walk judged before and that is the very same now, with no link on the way to it, held by one open that
    /// follows none (<see cref="Standing"/>); null where there is none, and the path is walked from its root. What is on the way to it is what a walk of each name would judge as before: no link, and the same names, of the
    /// same places. Every name below it - the directory the path is in and the entry itself at least - is walked and judged as every step is, and all of it is checked again before the look answers.
    /// </summary>
    private HeldReach? FromJudged(string path, bool itself, bool reading)
    {
        if (_judged.IsEmpty || !Plain(path))
        {
            return null;
        }

        for (var above = Path.GetDirectoryName(Path.GetDirectoryName(path)); above is not null; above = Path.GetDirectoryName(above))
        {
            if (!_judged.TryGetValue(above, out var judged))
            {
                continue;
            }

            if (Standing(above) is { } held)
            {
                if (Told(held) is { } identity && identity.AsSpan().SequenceEqual(judged))
                {
                    return new Walk(this, fileSystem).From(held, above, Path.GetRelativePath(above, path), itself, reading);
                }

                held.Dispose();
            }

            // Another by now, or none: looked for no more, until a walk judges what is there.
            _judged.TryRemove(above, out _);
        }

        return null;

        static byte[]? Told(HeldDirectory held)
        {
            try
            {
                return held.Identity();
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
            {
                // Not told, so not the one judged.
                return null;
            }
        }
    }

    /// <summary>The directory at <paramref name="path"/>, a plain one, held by one open that follows no link on it; null where it cannot be.</summary>
    private HeldDirectory? Standing(string path)
    {
        try
        {
            using var root = fileSystem.Hold(path[..3], path[..3], make: false);

            return root.Straight(path[3..], path);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return null;
        }
    }

    /// <summary>Whether <paramref name="path"/> is a whole path below a drive's root of Windows, spelt as Windows spells it: on it alone a directory is found by one open that follows no link (<see cref="IHeldNative.OpenStraight"/>).</summary>
    private static bool Plain(string path)
        => OperatingSystem.IsWindows() && path is [(>= 'A' and <= 'Z') or (>= 'a' and <= 'z'), ':', '\\', _, ..] && path[^1] != '\\' && string.Equals(Path.GetFullPath(path), path, StringComparison.Ordinal);

    /// <summary>
    /// Where the system opens <paramref name="spelt"/>, handed it as it stands, read from <paramref name="from"/> where it is
    /// not whole, held (<see cref="HeldLinkWalk.Opened"/>): as <see cref="Reach"/> walks a path, its names taken as the
    /// system takes them.
    /// </summary>
    /// <param name="spelt">The path, as it is handed the system.</param>
    /// <param name="from">The directory a path that is not whole is read from, whole.</param>
    /// <param name="lookingIn">Told each directory the walk looks a name up in (<see cref="OpenedPath.LookedIn"/>).</param>
    /// <exception cref="UntoldPathException">
    /// A place the walk could not see past, named: a directory on the way this process may not pass through or look a name
    /// up in, or that could not be opened for a fault of the system's, a link whose target could not be read or that leads to
    /// no place that can be followed, a root or the directory a <c>..</c> leads to on the way that could not be
    /// held, or a root whose name the system gives could not be taken (<see cref="HeldDirectory.Named"/>), as on a volume
    /// that keeps no file's number.
    /// </exception>
    /// <exception cref="IOException">
    /// The links on the way lead round to each other; a text on the way is no path the system takes; what the system names a
    /// place on the way could not be asked; a
    /// place the walk took moved while it was judged, or whether it did cannot be told; or a <c>..</c> is still to be taken
    /// past a hidden place.
    /// </exception>
    /// <exception cref="UnauthorizedAccessException">This process may not ask what the system names a place on the way.</exception>
    internal HeldReach Opened(string spelt, string from, Action<WalkedPath> lookingIn) => new Walk(this, fileSystem).Opened(spelt, from, lookingIn);

    /// <summary>
    /// Where the entry <paramref name="name"/> of <paramref name="directory"/> leads, held - a directory already held and
    /// judged, as a list of it holds it, which this borrows.
    /// </summary>
    /// <param name="directory">The directory, held.</param>
    /// <param name="path">Its path, as it was reached.</param>
    /// <param name="named">Its path, as the system names it.</param>
    /// <param name="name">One name in it.</param>
    /// <exception cref="UntoldPathException">
    /// A place the walk could not see past, named: a directory on the way this process may not pass through or look a name
    /// up in, or that could not be opened for a fault of the system's, a link whose target could not be read or that leads to
    /// no place that can be followed, a root or the directory a <c>..</c> leads to on the way that could not be
    /// held, or a root whose name the system gives could not be taken (<see cref="HeldDirectory.Named"/>), as on a volume
    /// that keeps no file's number.
    /// </exception>
    /// <exception cref="IOException">
    /// The links on the way lead round to each other; a text on the way is no path the system takes; what the system names a
    /// place on the way could not be asked; or
    /// a place the walk took moved while it was judged, or whether it did cannot be told.
    /// </exception>
    /// <exception cref="UnauthorizedAccessException">This process may not ask what the system names a place on the way.</exception>
    internal HeldReach ReachFrom(HeldDirectory directory, string path, string named, string name) => new Walk(this, fileSystem).From(directory, path, named, name);

    /// <summary>Where <paramref name="path"/> leads, and whether that is hidden (<see cref="Reach"/>), nothing of it held.</summary>
    /// <param name="path">A path.</param>
    /// <param name="itself">Whether what is at it is asked about, a link as itself, and not what that leads to.</param>
    /// <exception cref="UntoldPathException">
    /// A place the walk could not see past, named: a directory on the way this process may not pass through or look a name
    /// up in, or that could not be opened for a fault of the system's, a link whose target could not be read or that leads to
    /// no place that can be followed, a root or the directory a <c>..</c> leads to on the way that could not be
    /// held, or a root whose name the system gives could not be taken (<see cref="HeldDirectory.Named"/>), as on a volume
    /// that keeps no file's number.
    /// </exception>
    /// <exception cref="IOException">
    /// The links on the way lead round to each other; a text on the way is no path the system takes; what the system names a
    /// place on the way could not be asked; or
    /// a place the walk took moved while it was judged, or whether it did cannot be told.
    /// </exception>
    /// <exception cref="UnauthorizedAccessException">This process may not ask what the system names a place on the way.</exception>
    internal (string Path, bool Hidden) Of(string path, bool itself)
    {
        using var reach = Reach(path, itself);

        return (reach.Path, reach.Hidden);
    }

    /// <summary>
    /// Whether <paramref name="spelt"/> says another machine, or a device, that none of the isolation's own places is on: by
    /// a share's name, by a device's, or by a drive letter Windows mapped to a share.
    /// </summary>
    private bool IsElsewhere(string spelt) => SpeltPath.Machine(spelt, windows) is { } machine && !_shares.Contains(machine);

    /// <summary>
    /// <paramref name="whole"/>, where its root is a share of this machine's - by its own name, or by a letter mapped to one -
    /// as the place of this machine it opens (<see cref="WindowsMountReach.Opened"/>), so a walk through it is judged by the
    /// names that place has here, as one through the folder the share serves is; as it is where its root is no share, one of
    /// another machine's, or one whose place cannot be told, which is hidden as another machine's (<see cref="IsElsewhere"/>).
    /// </summary>
    private string RootRead(string whole)
        => SpeltPath.Machine(whole, windows) is { } machine
            && machine.StartsWith(@"\", StringComparison.Ordinal)
            && WindowsMountReach.Opened(whole, fileSystem, windows).Place is { } opened
            && PlatformPaths.NamesADrive(opened)
            ? opened
            : whole;

    /// <summary>
    /// Whether <paramref name="step"/> names something by no place of its own: a stream of a file, a file by its number, or
    /// whatever is from a root its text cannot place (<see cref="PlatformPaths.Root"/>).
    /// </summary>
    private static bool IsByNoPlace(string step)
        => PlatformPaths.Root(step) is not { } root
            || (root != "/" && step.IndexOf(':', root.Length) >= 0)
            || step.StartsWith(ByNumber, StringComparison.Ordinal);

    /// <summary>
    /// The walk of the links along a path, by handles, as far as a hidden place - each step judged once the place above it
    /// was: by its name and where that place stands, so a walk of n names asks each judge n names' worth, however deep.
    /// </summary>
    /// <remarks>
    /// A place is judged whole where it begins, and a name or two below that - where the root, a share's names or a
    /// device's are read - by the very rules a path given whole is judged by; below them by its last name alone, which is
    /// the same answer: every name above it was judged as the last of a path when it was reached, and what the system takes
    /// off the end of a name before another it takes off the end of the last one too, so a name kept as the last is kept
    /// where another follows it, and the root and the machine are the ones of the place above. Where the system names it,
    /// the path is walked down the places' tree a name at a time from where the place above stood
    /// (<see cref="RefusingPlaces.Walk"/>) - whole where it begins and a name below that, as what the system names whole may
    /// hold a name it shortens - by both names macOS gives what is on its data volume, whichever the system told.
    /// </remarks>
    private sealed class Walk(HiddenPlaces places, IFileSystem fileSystem) : HeldLinkWalk
    {
        /// <summary>Where each place the walk named stands among the hidden places, found a name at a time; made where first asked.</summary>
        private RefusingPlaces.Walk? _stands;

        /// <summary>The root each place the walk begins at reads, by the place (<see cref="PlatformPaths.Root"/>); null where its text places none.</summary>
        private readonly Dictionary<WalkedPath, string?> _roots = [];

        /// <summary>A look at <paramref name="names"/> below <paramref name="held"/>, judged before (<see cref="_judged"/>).</summary>
        public HeldReach From(HeldDirectory held, string path, string names, bool itself, bool reading) => OnFrom(held, path, names, itself, reading);

        /// <remarks>Kept where one open that follows no link finds it again (<see cref="Plain"/>), and only where the system names it by its path: by a short name it could come to be in another place.</remarks>
        protected override void Judged(WalkedPath place, WalkedPath named, byte[] identity)
        {
            if (!OperatingSystem.IsWindows() || (places._judged.TryGetValue(place.Text, out var before) && before.AsSpan().SequenceEqual(identity)))
            {
                return;
            }

            if (Plain(place.Text) && string.Equals(place.Text, named.Text, StringComparison.OrdinalIgnoreCase))
            {
                places._judged[place.Text] = identity;
            }
        }

        /// <remarks>A directory judged before is held as it was, by one open that follows no link (<see cref="Standing"/>): none there now is one that moved.</remarks>
        protected override HeldDirectory HoldRoot(string root)
            => Plain(root) ? places.Standing(root) ?? throw new IOException($"'{root}' is not where it stood, or a link is on it") : fileSystem.Hold(root, root, make: false);

        protected override bool IsElsewhere(string spelt) => places.IsElsewhere(spelt);

        protected override string MadeWhole(string spelt, string? directory) => places.RootRead(SpeltPath.ByName(spelt, directory));

        /// <remarks>
        /// So is one whose name the system takes for another where it is the last of a path it is asked for, as Windows takes a
        /// space or every dot off the end of one, and a device's name for that device where it does so, before Windows 11 with
        /// any extension, though it keeps a space and more than one dot on a name before another, as a whole path has them:
        /// the step would be judged by one entry and asked of by another, which can be a link that nothing judged - to another
        /// machine, or a device. Told by the one rule of such a name (<see cref="SpeltPath.TakesForAnother(string)"/>), which
        /// makes it whole and keeps each name as it is spelt. And so is a step on another machine or a device by its own whole
        /// path (<see cref="IsElsewhere"/>): on Linux a link that leads by <c>..</c> or by a whole path into <c>/proc</c> -
        /// another process's environment, this tool's own - is followed nowhere, step by step. Below the names that place a
        /// root, a share or a device, a step is judged by its last name and the root it is below. A step lies in a hidden place
        /// by the names the walk asked it by as well as by the place above as the system told it: so what the system tells
        /// for a name on the way - the root of a volume mounted there, as macOS's data volume is - never decides alone whether
        /// a path is hidden.
        /// </remarks>
        protected override bool Hides(WalkedPath step, WalkedPath named)
        {
            // Whole where it begins and a name or two below that; below them by its last name from the root it is below.
            var below = step.Depth > 2 ? RootOf(step.Top) : null;
            var weighed = below is { } root ? Path.Join(root, step.Name) : step.Text;

            return SpeltPath.TakesForAnother(weighed)
                || IsByNoPlace(weighed)
                || (below is null && places.IsElsewhere(step.Text))
                || Holds(named)
                || Holds(step);
        }

        /// <summary>Where each place the walk named stands among the hidden places (<see cref="RefusingPlaces.Walked"/>).</summary>
        private RefusingPlaces.Walk Stands => _stands ??= places.Walked();

        protected override bool Holds(WalkedPath named) => Stands.Holding(named) is not null;

        protected override bool NamedBeside(WalkedPath directory) => Stands.AnyIn(directory);

        /// <summary>The root <paramref name="top"/> reads, asked once.</summary>
        private string? RootOf(WalkedPath top)
        {
            if (!_roots.TryGetValue(top, out var root))
            {
                _roots[top] = root = PlatformPaths.Root(top.Text);
            }

            return root;
        }
    }
}
