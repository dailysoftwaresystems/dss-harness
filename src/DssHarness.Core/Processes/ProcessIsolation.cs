namespace DssHarness.Core.Processes;

/// <summary>A place the operating system's isolation of a contained child guards, and whether it is a directory or a file.</summary>
/// <param name="Path">The place, absolute, as the file system names it - every link along it followed.</param>
/// <param name="Directory">Whether it is a directory; a file where false.</param>
public sealed record IsolatedPath(string Path, bool Directory);

/// <summary>A place whose writes the isolation decides: written, or written by nobody inside a place that is written.</summary>
/// <param name="Path">The place, absolute, as the file system names it - every link along it followed.</param>
/// <param name="Directory">Whether it is a directory; a file where false.</param>
/// <param name="Writable">Whether a write is allowed there; denied where false.</param>
public sealed record IsolatedWrite(string Path, bool Directory, bool Writable);

/// <summary>
/// A mount the child is given made anew, name by name, without the places hidden on it: how a mechanism whose rule holds the
/// one spelling it is made at (<see cref="IIsolationMechanism.HoldsEveryCase"/> false) hides a place on a file system that
/// finds a name in any case. Nothing of it is written.
/// </summary>
/// <param name="Point">Where it is mounted.</param>
/// <param name="Entries">What it holds inside, each directory on the way to a hidden place before what is in it; a hidden place is none of them.</param>
public sealed record HollowedMount(string Point, IReadOnlyList<HollowedEntry> Entries)
{
    /// <summary>The paths that are not there inside: a rule at one, or below it, is laid nowhere. Every other hidden place on the mount keeps its own.</summary>
    public IReadOnlyList<string> LeftOut { get; init; } = [];

    /// <summary>What stands in its place where a command line cannot hold it (<see cref="ProcessIsolation.Command"/>); null where it may not be given up, for it alone holds a place.</summary>
    public HollowedLess? Less { get; init; }
}

/// <summary>What stands in the place of a mount made anew that a command line cannot hold (<see cref="HollowedMount.Less"/>).</summary>
/// <param name="Mount">The mount made anew for fewer places; null where it is left as it is.</param>
/// <param name="Unhidden">The paths of <see cref="IsolationProfile.Hidden"/> that are then read, whose rules go with it.</param>
/// <param name="Said">What is said of each.</param>
public sealed record HollowedLess(HollowedMount? Mount, IReadOnlyList<string> Unhidden, IReadOnlyList<string> Said);

/// <summary>One name of a mount made anew (<see cref="HollowedMount"/>).</summary>
/// <param name="Path">Its path, absolute.</param>
/// <param name="As">How it is made there.</param>
/// <param name="Target">Where it leads, as it names it, where it is a link; null otherwise.</param>
public sealed record HollowedEntry(string Path, HollowedAs As, string? Target);

/// <summary>How a name of a mount made anew is made.</summary>
public enum HollowedAs
{
    /// <summary>A directory made anew, on the way to a hidden place.</summary>
    Way,

    /// <summary>A directory or a file read as it stands.</summary>
    Read,

    /// <summary>A link, made again.</summary>
    Link,
}

/// <summary>
/// What the operating system lets a contained child do beyond reading the machine, which it reads whole and writes
/// nowhere: every place in <see cref="Hidden"/> neither read nor written, the writes <see cref="Writes"/> decides - each
/// place's rule standing over the rule of any place above it, so a place written by nobody inside a writable root stays
/// so - the child's own <see cref="Temp"/> written, and every directory of <see cref="Anchors"/> neither renamed nor
/// removed. The network is the user's.
/// </summary>
/// <param name="Hidden">The places neither read nor written - each seen empty, or refused, as the mechanism hides it.</param>
/// <param name="Writes">The places whose writes are decided, a place above another always before it: the order the rules are laid in.</param>
public sealed record IsolationProfile(IReadOnlyList<IsolatedPath> Hidden, IReadOnlyList<IsolatedWrite> Writes)
{
    /// <summary>The profile that writes nowhere and hides nothing: the machine read whole.</summary>
    public static IsolationProfile Nothing { get; } = new([], []);

    /// <summary>
    /// The places the child reads as they stand wherever the mechanism gives it a place of its own in their stead - on
    /// Linux the system's temporary directory, which the child sees as its own: the trees and roots the agent
    /// works over, which may stand under it.
    /// </summary>
    public IReadOnlyList<string> Reads { get; init; } = [];

    /// <summary>
    /// The places - directories or files - read again inside a hidden place, each beneath one: what a program reads there by
    /// itself, ssh's <c>known_hosts</c> and <c>config</c> among them.
    /// </summary>
    public IReadOnlyList<string> Reopened { get; init; } = [];

    /// <summary>
    /// The mounts made anew without the hidden places on them, each such place among <see cref="Hidden"/> all the same: none
    /// but under a mechanism whose rules hold one spelling, for places on a drive of the Windows machine in a WSL distribution.
    /// A hidden place on such a mount that was not left out of it is held by its own rule, laid after it.
    /// </summary>
    public IReadOnlyList<HollowedMount> Hollowed { get; init; } = [];

    /// <summary>
    /// This profile with the largest of <see cref="Hollowed"/> that may be given up so (<see cref="HollowedMount.Less"/>), and what
    /// is said of it; null where none may be.
    /// </summary>
    public (IsolationProfile Profile, IReadOnlyList<string> Said)? Lesser()
        => Hollowed.Where(mount => mount.Less is not null).MaxBy(mount => mount.Entries.Count) is { Less: { } less } given
            ? (this with
            {
                Hollowed = [.. Hollowed.Select(mount => ReferenceEquals(mount, given) ? less.Mount : mount).OfType<HollowedMount>()],
                Hidden = [.. Hidden.Where(place => !less.Unhidden.Contains(place.Path))],
            }, less.Said)
            : null;

    /// <summary>
    /// The child's own temporary directory, written and handed it as <c>TMPDIR</c> - on Linux also the system's
    /// temporary directory inside, so nothing another process keeps there is reached; null where it has none.
    /// </summary>
    public string? Temp { get; init; }

    /// <summary>The variables set in the child, in order: its temporary directory and each declared tool cache's.</summary>
    public IReadOnlyList<KeyValuePair<string, string>> Environment { get; init; } = [];

    /// <summary>
    /// The Unix sockets outside the child reaches, each alone wherever it stands - inside a hidden place or the system's
    /// temporary directory among them: a push's SSH agent's. None for an agent's launch.
    /// </summary>
    public IReadOnlyList<string> Sockets { get; init; } = [];

    /// <summary>
    /// The directories no child may rename or remove, parent first: of <see cref="AnchorsOf"/>, each whose holder a child
    /// writes - a directory whose own holder no child writes is moved by none, and is no anchor.
    /// </summary>
    public IReadOnlyList<string> Anchors
        => [.. AnchorsOf(Hidden.Select(place => place.Path).Concat(Writes.Select(write => write.Path)), Writes.Where(write => write.Writable).Select(write => write.Path))
            .Where(directory => Parent(directory) is { } holder && Writable(holder))];

    /// <summary>
    /// Every directory that would carry a rule away were it moved, parent first: every directory above a place a rule
    /// stands at, and each writable root itself. A rule stands at a place, so a directory above it moved away would take
    /// the guarded place out from under its rule and leave its name free for a child to make again, written as it likes -
    /// the tool reading it outside later; and a writable root moved away and put back as a link would lead the next
    /// launch's rules to wherever the link points. The root of the file system, and a drive's, is never one: no user
    /// renames it. Which of them a mechanism holds, and what holding one costs there, is the mechanism's
    /// (<see cref="IIsolationMechanism.AnchorCost"/>).
    /// </summary>
    /// <param name="places">Every place a rule stands at.</param>
    /// <param name="roots">The writable roots.</param>
    public static IReadOnlyList<string> AnchorsOf(IEnumerable<string> places, IEnumerable<string> roots)
    {
        ArgumentNullException.ThrowIfNull(places);
        ArgumentNullException.ThrowIfNull(roots);

        return [.. places
            .SelectMany(Above)
            .Concat(roots.Select(Trimmed))
            .Distinct(StringComparer.Ordinal)
            .Select((path, at) => (path, at))
            .OrderBy(pair => Depth(pair.path))
            .ThenBy(pair => pair.at)
            .Select(pair => pair.path)];
    }

    /// <summary>
    /// Whether a child writes at <paramref name="path"/>: as the nearest rule at it or above it says - the launch's
    /// <see cref="Temp"/> one that writes - and nowhere that no rule reaches, for the machine is read-only.
    /// </summary>
    /// <param name="path">The place, absolute, as the file system names it.</param>
    public bool Writable(string path)
    {
        ArgumentNullException.ThrowIfNull(path);

        var rules = Temp is null ? Writes : [.. Writes, new IsolatedWrite(Temp, Directory: true, Writable: true)];

        return rules
            .Where(rule => Covers(rule.Path, path))
            .MaxBy(rule => Trimmed(rule.Path).Length)?.Writable ?? false;
    }

    /// <summary>Whether <paramref name="place"/> is <paramref name="path"/> or a directory above it.</summary>
    /// <param name="place">The place a rule stands at.</param>
    /// <param name="path">The path asked of.</param>
    public static bool Covers(string place, string path)
    {
        ArgumentNullException.ThrowIfNull(place);
        ArgumentNullException.ThrowIfNull(path);

        var at = Trimmed(place);
        var asked = Trimmed(path);

        return asked == at || asked.StartsWith(at.EndsWith('/') || at.EndsWith('\\') ? at : at + Separator(at), StringComparison.Ordinal);
    }

    /// <summary>How deep a path stands: its separators, so a place above another is laid before it.</summary>
    /// <param name="path">The path.</param>
    public static int Depth(string path) => Trimmed(path ?? throw new ArgumentNullException(nameof(path))).Count(letter => letter is '/' or '\\');

    /// <summary><paramref name="path"/> and every directory above it, nearest first, short of the file system's root.</summary>
    /// <param name="path">The path.</param>
    public static IEnumerable<string> AtAndAbove(string path) => Above(path).Prepend(Trimmed(path));

    /// <summary>Every directory above <paramref name="path"/>, nearest first, short of the file system's root.</summary>
    private static IEnumerable<string> Above(string path)
    {
        var at = Trimmed(path);

        while (Parent(at) is { } parent)
        {
            yield return parent;
            at = parent;
        }
    }

    /// <summary>The directory that holds <paramref name="path"/>, short of the file system's root; null for one the root holds.</summary>
    private static string? Parent(string path)
        => path.LastIndexOfAny(['/', '\\']) is var cut and > 0 && path[..cut] is var parent && !parent.EndsWith(':') ? parent : null;

    /// <summary>The separator <paramref name="path"/> is spelled with.</summary>
    private static char Separator(string path) => path.Contains('\\', StringComparison.Ordinal) && !path.Contains('/', StringComparison.Ordinal) ? '\\' : '/';

    /// <summary><paramref name="path"/> without a separator at its end, the root's own kept.</summary>
    private static string Trimmed(string path) => path.Length > 1 ? path.TrimEnd('/', '\\') : path;
}

/// <summary>
/// The operating system's mechanism that runs a contained child inside an <see cref="IsolationProfile"/>: on Linux the
/// system's bubblewrap (<see cref="Bubblewrap"/>), on macOS the system's own sandbox (<see cref="SandboxExec"/>), on
/// Windows MXC's process container, which this tool starts again to make (<see cref="MxcProcessContainer"/>) - each a
/// program the child's own command line is handed to. Behind the platform seam that finds and proves it
/// (<see cref="Platform.IIsolationPlatform"/>).
/// </summary>
public interface IIsolationMechanism
{
    /// <summary>The mechanism's name, as a record and a notice say it.</summary>
    string Name { get; }

    /// <summary>The version the mechanism answered when it was found.</summary>
    string Version { get; }

    /// <summary>
    /// Whether a rule holds a place under every spelling a file system that ignores letter case reaches it by - the
    /// mechanism judging the place the file system names, never the spelling asked - so a guarded place on such a file
    /// system is held.
    /// </summary>
    bool HoldsEveryCase { get; }

    /// <summary>The directory of the machine in whose place the child sees a temporary directory of its own, so nothing else below it is there inside; null where none is replaced.</summary>
    string? Replaced => null;

    /// <summary>How many arguments a command line of the mechanism may hold after its own name, what it is given to start among them, above which it starts nothing; null where it says none.</summary>
    int? MostArguments => null;

    /// <summary>
    /// Whether the contained step closes the child to what lies outside every path before it becomes the mechanism - on
    /// Linux, Landlock's scope of abstract Unix sockets and signals, where the kernel has it.
    /// </summary>
    bool Scoped { get; }

    /// <summary>What the mechanism on this machine leaves the child reaching outside, as a record says it; null where nothing.</summary>
    string? Leaves { get; }

    /// <summary>
    /// What holding an anchor (<see cref="IsolationProfile.AnchorsOf"/>) costs a child under the mechanism beyond the
    /// anchor's own rename and removal, as a record says it; null where nothing - bubblewrap makes each a mount point,
    /// macOS's sandbox refuses a directory's removal alone, and what each holds is written as its rule says.
    /// </summary>
    string? AnchorCost { get; }

    /// <summary>
    /// Whether the mechanism holds a rule at a file that is not there, denying its creation while nothing stands at the
    /// path for a child to read, as it holds one at a file that is. A mechanism whose every rule is a mount cannot: a
    /// mount at a path that is not there either holds nothing or puts a file of its own there.
    /// </summary>
    bool HoldsAnAbsentFile { get; }

    /// <summary>
    /// Whether the mechanism gives the child a temporary directory of its own, removed with it - so an execution's profile
    /// names none (<see cref="IsolationProfile.Temp"/>) and sets no variable for one. A Claude Code launch's names its own
    /// all the same - in the run's temp for a step's of a run, in the launch's own records else - for Claude Code to keep
    /// what it leaves there with its records.
    /// </summary>
    bool OwnTemp { get; }

    /// <summary>
    /// The command line that runs <paramref name="program"/> with <paramref name="arguments"/> inside
    /// <paramref name="profile"/>: the program the contained step becomes in its place, and its arguments - the profile's
    /// own variables set in the child.
    /// </summary>
    /// <param name="profile">What the child is denied.</param>
    /// <param name="program">The program, by its resolved path.</param>
    /// <param name="arguments">The program's own arguments.</param>
    (string Program, IReadOnlyList<string> Arguments) Command(IsolationProfile profile, string program, IReadOnlyList<string> arguments);
}

/// <summary>A contained child's isolation: the mechanism it runs inside, and what that mechanism denies it.</summary>
/// <param name="Mechanism">The mechanism, found and proved on this machine.</param>
/// <param name="Profile">What the child is denied.</param>
public sealed record ProcessIsolation(IIsolationMechanism Mechanism, IsolationProfile Profile)
{
    /// <summary>Told what a child can read because its own command line could not hold every mount made anew; null where no mount is.</summary>
    public Action<string>? Says { get; init; }

    /// <summary>
    /// The command that runs <paramref name="program"/> inside: the mechanism's (<see cref="IIsolationMechanism.Command"/>), whole
    /// with the program's own arguments, held to what the mechanism takes on one (<see cref="IIsolationMechanism.MostArguments"/>)
    /// - the one owner of that count. Over it, the largest mount made anew that may be is given up, and said, until it fits.
    /// </summary>
    /// <param name="program">The program, by its resolved path.</param>
    /// <param name="arguments">The program's own arguments.</param>
    /// <exception cref="ProgramStartException">It does not fit with none left that may be given up: nothing is started.</exception>
    public (string Program, IReadOnlyList<string> Arguments) Command(string program, IReadOnlyList<string> arguments)
    {
        var fitting = Fitting(program, arguments, [Profile]);

        if (!fitting.Fits)
        {
            throw new ProgramStartException(
                program,
                $"its command line inside {Mechanism.Name}, {arguments.Count} arguments of its own among it, holds more than the {Mechanism.MostArguments} {Mechanism.Name} takes on one");
        }

        foreach (var said in fitting.Said)
        {
            Says?.Invoke(said);
        }

        return Mechanism.Command(fitting.Profiles[0], program, arguments);
    }

    /// <summary>
    /// <paramref name="profiles"/>, which hold the same mounts made anew, each fitting one command line of the mechanism with
    /// <paramref name="program"/> and <paramref name="arguments"/> on it, what is said of the mounts given up for it, and
    /// whether they do fit: not where one does not with every mount given up that may be.
    /// </summary>
    /// <param name="program">The program.</param>
    /// <param name="arguments">The program's own arguments.</param>
    /// <param name="profiles">The profiles.</param>
    public (IReadOnlyList<IsolationProfile> Profiles, IReadOnlyList<string> Said, bool Fits) Fitting(string program, IReadOnlyList<string> arguments, IReadOnlyList<IsolationProfile> profiles)
    {
        var said = new List<string>();

        while (Mechanism.MostArguments is { } most && profiles.Any(profile => Mechanism.Command(profile, program, arguments).Arguments.Count > most))
        {
            var lesser = profiles.Select(profile => profile.Lesser()).OfType<(IsolationProfile Profile, IReadOnlyList<string> Said)>().ToList();

            if (lesser.Count < profiles.Count || lesser.Count == 0)
            {
                return (profiles, said, false);
            }

            said.AddRange(lesser[0].Said);
            profiles = [.. lesser.Select(one => one.Profile)];
        }

        return (profiles, said, true);
    }
}
