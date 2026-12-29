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
}

/// <summary>What of the mounts made anew a shorter command line holds (<see cref="IsolationProfile.Shorter"/>).</summary>
/// <param name="Hollowed">The mounts made anew still: each hidden place left out of none of them keeps its own rule.</param>
/// <param name="Said">What is said of the places another spelling then reads.</param>
/// <param name="Shorter">What of these a shorter one still holds; null where nothing may be given up.</param>
public sealed record HollowedShorter(IReadOnlyList<HollowedMount> Hollowed, IReadOnlyList<string> Said, Func<int, HollowedShorter?>? Shorter);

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
    /// What of <see cref="Hollowed"/> is held on a command line of so many arguments fewer; null where none of it may be given up,
    /// for it alone holds a place.
    /// </summary>
    public Func<int, HollowedShorter?>? Shorter { get; init; }

    /// <summary>
    /// Every other name of a hidden place, whoever's, walked for each command line as <see cref="Hidden"/> is: where it leads by
    /// then is hidden, whatever stood there as the profile was made.
    /// </summary>
    public IReadOnlyList<IsolatedPath> Watched { get; init; } = [];

    /// <summary>
    /// Asked once for each command line: what answers what holds a hidden place, or one of <see cref="Watched"/>, on it; null where
    /// each is held as it was found.
    /// </summary>
    public Func<Func<IsolatedPath, HiddenNow>>? Standing { get; init; }

    /// <summary>
    /// Asked for each command line: why no child is started with this profile now, a link having come to stand where a root it
    /// writes is spelt, beneath a tree the child's kind writes; null where each stands as it was given.
    /// </summary>
    public Func<string?>? LedAway { get; init; }

    /// <summary>Where hidden places have come to be, as the last command line of this profile was made with them.</summary>
    public HiddenSince Since { get; init; } = new();

    /// <summary>This user's own among <see cref="Hidden"/> and <see cref="Watched"/>, every other being the Windows machine's user's.</summary>
    public IReadOnlySet<string> Own { get; init; } = new HashSet<string>(StringComparer.Ordinal);

    /// <summary>Whether no child starts with one of <see cref="Own"/> not held under every spelling: the mode requires them held.</summary>
    public bool Required { get; init; }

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
    /// The directories no child may rename or remove, parent first: of <see cref="AnchorsOf"/>, each writable root - the
    /// child's <see cref="Temp"/> among them - whatever holds it, and each other whose holder a child writes, for any other whose holder no
    /// child writes is moved by none. A file written alone is no directory, and none of them: its own rule says what is done to it.
    /// </summary>
    public IReadOnlyList<string> Anchors
    {
        get
        {
            IReadOnlyList<string> roots = [.. Writes.Where(write => write is { Writable: true, Directory: true }).Select(write => write.Path), .. Temp is { } own ? [own] : Array.Empty<string>()];
            var written = roots.Select(Trimmed).ToHashSet(StringComparer.Ordinal);

            return [.. AnchorsOf(Hidden.Select(place => place.Path).Concat(Writes.Select(write => write.Path)).Concat(roots), roots)
                .Where(directory => Parent(directory) is { } holder && (written.Contains(directory) || Writable(holder)))];
        }
    }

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
/// The paths hidden on the last command line made that none of the profile's names is: where a place leads by then, for the tool's
/// own reads for that work to find nothing there either (<see cref="Agents.Isolation.IsolatedFiles"/>).
/// </summary>
public sealed class HiddenSince
{
    private IReadOnlyList<IsolatedPath> _places = [];

    /// <summary>The paths: the same list as long as they are the same.</summary>
    public IReadOnlyList<IsolatedPath> Places => Volatile.Read(ref _places);

    /// <summary>Takes what a command line was made with.</summary>
    /// <param name="places">The paths.</param>
    internal void Put(IReadOnlyList<IsolatedPath> places)
    {
        if (!Places.SequenceEqual(places))
        {
            Volatile.Write(ref _places, places);
        }
    }
}

/// <summary>
/// What holds a hidden place on a command line made now: the rules laid for it, or none and why. Each way there is to answer names
/// what it leaves, so a rule is never dropped with nothing said.
/// </summary>
public sealed record HiddenNow
{
    private HiddenNow(IReadOnlyList<HiddenRule> rules, string? said, bool gone = false) => (Rules, Said, Gone) = (rules, said, gone);

    /// <summary>The rules that hold it.</summary>
    public IReadOnlyList<HiddenRule> Rules { get; }

    /// <summary>What is said of it beside what each rule leaves open; null where nothing.</summary>
    public string? Said { get; }

    /// <summary>Whether nothing is there, so nothing is held.</summary>
    public bool Gone { get; }

    /// <summary>It is on a mount that is not there inside, a directory of the child's own standing over it: held by that, with no rule.</summary>
    public static HiddenNow Unseen { get; } = new([], null);

    /// <summary>It is held by <paramref name="rules"/>.</summary>
    /// <param name="rules">The rules, one at the least.</param>
    /// <param name="said">What is said beside.</param>
    public static HiddenNow Held(IReadOnlyList<HiddenRule> rules, string? said = null)
        => rules is { Count: > 0 } ? new HiddenNow(rules, said) : throw new ArgumentException("A place that is held has a rule.", nameof(rules));

    /// <summary>Nothing is there to hold.</summary>
    /// <param name="said">What is said of it; null where nothing was there as the profile was made either.</param>
    public static HiddenNow NothingThere(string? said) => new([], said, gone: true);

    /// <summary>What is there cannot be told, which is said.</summary>
    /// <param name="said">What is said.</param>
    /// <param name="rules">What is held all the same.</param>
    public static HiddenNow Untold(string said, IReadOnlyList<HiddenRule>? rules = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(said);

        return new HiddenNow(rules ?? [], said);
    }
}

/// <summary>One rule that holds a hidden place on a command line.</summary>
/// <param name="Place">The path it stands at.</param>
public sealed record HiddenRule(IsolatedPath Place)
{
    /// <summary>What is said of how the place is read all the same; null where the rule holds it whole, or it was said as the profile was made.</summary>
    public string? Open { get; init; }

    /// <summary>Whether what is <see cref="Open"/> is one a place that must be held may not have: read under another case of its name, or with no rule.</summary>
    public bool Folds { get; init; }

    /// <summary>Whether a rule is laid; not where none can lie there, which <see cref="Open"/> says.</summary>
    public bool Laid { get; init; } = true;

    /// <summary>The files in it that are read again.</summary>
    public IReadOnlyList<string> Reopened { get; init; } = [];
}

/// <summary>A mechanism's command line, with the hidden places it holds.</summary>
/// <param name="Program">The program the contained step becomes in its place.</param>
/// <param name="Arguments">Its arguments.</param>
/// <param name="Hidden">Every hidden place the line holds, named where its rule was laid on it.</param>
public sealed record IsolatedCommand(string Program, IReadOnlyList<string> Arguments, IReadOnlyList<string> Hidden);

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
    /// The name of a process of the mechanism's own that ends a moment after the program it ran, once nothing the program started
    /// is left, holding the program's output till then: waited for, and never taken for one the program left running. None where null.
    /// </summary>
    string? EndsAfter => null;

    /// <summary>
    /// The directory the child keeps what lives as long as a session in, writable and its own, told it by
    /// <c>XDG_RUNTIME_DIR</c> where its environment names none (<see cref="Bubblewrap.RuntimeVariable"/>); null where the mechanism gives none.
    /// </summary>
    string? SessionPlace => null;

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

    /// <summary>Whether it holds one where the directory it would be in is not there either, or is a file; it starts nothing with such a rule else.</summary>
    bool HoldsBelowNothing => HoldsAnAbsentFile;

    /// <summary>
    /// Whether the mechanism gives the child a temporary directory of its own, removed with it - so an execution's profile
    /// names none (<see cref="IsolationProfile.Temp"/>) and sets no variable for one. A Claude Code launch's names its own
    /// all the same - in the run's temp for a step's of a run, in the launch's own records else - for Claude Code to keep
    /// what it leaves there with its records.
    /// </summary>
    bool OwnTemp { get; }

    /// <summary>The variables a child inside the mechanism is started with beside every profile's own, for a program the mechanism would keep from its work; none where it keeps none.</summary>
    IReadOnlyDictionary<string, string> Settings => System.Collections.Immutable.ImmutableDictionary<string, string>.Empty;

    /// <summary>What <paramref name="program"/> is started with inside: <paramref name="arguments"/>, but where the mechanism would keep the program from its work as they are.</summary>
    /// <param name="program">The program, by its resolved path.</param>
    /// <param name="arguments">Its arguments, as they were asked.</param>
    IReadOnlyList<string> ArgumentsOf(string program, IReadOnlyList<string> arguments) => arguments;

    /// <summary>
    /// Why work that failed inside failed for the mechanism itself, a program it does not let start, and what lets it run, as a
    /// clause; null where nothing the work said or ended with tells so.
    /// </summary>
    /// <param name="exitCode">What the work's own program ended with.</param>
    /// <param name="lines">What it printed, read no further than told.</param>
    string? Unstarted(int exitCode, IEnumerable<string> lines) => null;

    /// <summary>
    /// The command line that runs <paramref name="program"/> with <paramref name="arguments"/> inside
    /// <paramref name="profile"/>: the program the contained step becomes in its place, and its arguments - the profile's
    /// own variables set in the child - with every hidden place it holds, each named where its rule is laid.
    /// </summary>
    /// <param name="profile">What the child is denied.</param>
    /// <param name="program">The program, by its resolved path.</param>
    /// <param name="arguments">The program's own arguments.</param>
    IsolatedCommand Command(IsolationProfile profile, string program, IReadOnlyList<string> arguments);
}

/// <summary>A contained child's isolation: the mechanism it runs inside, and what that mechanism denies it.</summary>
/// <param name="Mechanism">The mechanism, found and proved on this machine.</param>
/// <param name="Profile">What the child is denied.</param>
public sealed record ProcessIsolation(IIsolationMechanism Mechanism, IsolationProfile Profile)
{
    /// <summary>Told what a child can read, or could once something is there, for want of a rule on its own command line.</summary>
    public Action<string>? Says { get; init; }

    /// <summary>
    /// The command that runs <paramref name="program"/> inside: the mechanism's (<see cref="IIsolationMechanism.Command"/>), whole
    /// with the program's own arguments, held to what the mechanism takes on one (<see cref="IIsolationMechanism.MostArguments"/>)
    /// - the one owner of that count. Over it, directories of the mounts made anew are given up, and what is then read said, until it fits.
    /// Every hidden place is accounted for: the line holds it, or it is said why no rule is at it - nothing is there now
    /// (<see cref="IsolationProfile.Standing"/>), or the mechanism laid none, which starts nothing where the place must be held
    /// (<see cref="IsolationProfile.Required"/>).
    /// </summary>
    /// <param name="program">The program, by its resolved path.</param>
    /// <param name="arguments">The program's own arguments.</param>
    /// <exception cref="ProgramStartException">It does not fit with none left that may be given up, a place that must be held is not, or a link leads a root it writes away: nothing is started.</exception>
    public (string Program, IReadOnlyList<string> Arguments) Command(string program, IReadOnlyList<string> arguments)
    {
        if (Profile.LedAway?.Invoke() is { } led)
        {
            throw new ProgramStartException(program, led);
        }

        // Each place looked at once; what holds it told again wherever a mount is given up, whose places have rules of their own then.
        var now = new Dictionary<string, HiddenNow>(StringComparer.Ordinal);
        var said = new List<string>();
        var look = Profile.Standing?.Invoke();
        var standing = Standing(Profile, look, now);

        while (true)
        {
            var fitting = Fitting(program, arguments, [standing.Profile]);

            if (!fitting.Fits)
            {
                throw new ProgramStartException(
                    program,
                    $"its command line inside {Mechanism.Name}, {arguments.Count} arguments of its own among it, holds more than the {Mechanism.MostArguments} {Mechanism.Name} takes on one");
            }

            said.AddRange(fitting.Said);

            if (ReferenceEquals(fitting.Profiles[0].Hollowed, standing.Profile.Hollowed))
            {
                break;
            }

            standing = Standing(Profile with { Hollowed = fitting.Profiles[0].Hollowed, Shorter = fitting.Profiles[0].Shorter }, look, now);
        }

        var line = Mechanism.Command(standing.Profile, program, arguments);
        var ruled = line.Hidden.ToHashSet(StringComparer.Ordinal);

        // None falls between: the line names each rule it holds, itself or by a place it is in.
        foreach (var (place, rule) in standing.Rules)
        {
            var unruled = rule.Laid && !IsolationProfile.AtAndAbove(rule.Place.Path).Any(ruled.Contains);

            if ((unruled ? Unruled(rule.Place.Path) : rule.Open) is not { } open)
            {
                continue;
            }

            if (Profile.Required && (unruled || rule.Folds) && Profile.Own.Contains(place))
            {
                throw new ProgramStartException(program, open);
            }

            said.Add(open);
        }

        Profile.Since.Put(standing.Since);

        foreach (var one in said.Concat(standing.Said).Distinct(StringComparer.Ordinal))
        {
            Says?.Invoke(one);
        }

        return (line.Program, line.Arguments);
    }

    /// <summary>
    /// The hidden places the mechanism lays no rule at, each with what is said of it: none, unless a rule was lost on the way to the
    /// line. Asked as the profile is made, so one that must be held is refused before anything starts; each line is asked again.
    /// </summary>
    public IReadOnlyList<(string Place, string Said)> Unruled()
    {
        var ruled = Mechanism.Command(Profile, "program", []).Hidden.ToHashSet(StringComparer.Ordinal);

        return [.. Profile.Hidden.Where(place => !IsolationProfile.AtAndAbove(place.Path).Any(ruled.Contains)).Select(place => (place.Path, Unruled(place.Path)))];
    }

    /// <summary>What is said of a hidden place the mechanism laid no rule at.</summary>
    private string Unruled(string place) => $"the agents' work can read '{place}', which is to be hidden from it: no rule of {Mechanism.Name}'s is at it";

    /// <summary>
    /// <paramref name="profile"/> with the rules of each hidden place and each watched name as it stands now, each looked at once,
    /// into <paramref name="now"/>. A path that has no name inside a mount made anew is held by that mount: no rule is laid at it,
    /// which would find nothing to lie on, until the mount is given up.
    /// </summary>
    /// <param name="profile">The profile.</param>
    /// <param name="look">What answers for this command line; null where each is held as it was found.</param>
    /// <param name="now">What was found of each looked at so far.</param>
    private static (IsolationProfile Profile, IReadOnlyList<(string Place, HiddenRule Rule)> Rules, IReadOnlyList<string> Said, IReadOnlyList<IsolatedPath> Since) Standing(IsolationProfile profile, Func<IsolatedPath, HiddenNow>? look, Dictionary<string, HiddenNow> now)
    {
        if (look is null)
        {
            return (profile, [.. profile.Hidden.Select(place => (place.Path, new HiddenRule(place)))], [], []);
        }

        var nameless = Nameless(profile.Hollowed);
        var rules = new List<(string Place, HiddenRule Rule)>();
        var said = new List<string>();
        var laid = new List<HiddenRule>();

        foreach (var place in profile.Hidden.Concat(profile.Watched))
        {
            var found = now.TryGetValue(place.Path, out var known) ? known : now[place.Path] = look(place);

            laid.AddRange(found.Rules.Where(rule => rule.Laid));
            rules.AddRange(found.Rules.Where(rule => !nameless(rule.Place.Path)).Select(rule => (place.Path, rule)));

            if (found.Said is { } what && !(found.Gone && nameless(place.Path)))
            {
                said.Add(what);
            }
        }

        var named = profile.Hidden.Concat(profile.Watched).Select(place => place.Path).ToHashSet(StringComparer.Ordinal);

        // The files read again are those of what stands now, in a mount made anew without their directory too.
        return (
            profile with
            {
                Hidden = [.. rules.Where(one => one.Rule.Laid).Select(one => one.Rule.Place).DistinctBy(place => place.Path, StringComparer.Ordinal)],
                Reopened = [.. laid.SelectMany(rule => rule.Reopened).Distinct(StringComparer.Ordinal)],
            },
            rules,
            said,
            [.. laid.Select(rule => rule.Place).Where(place => !named.Contains(place.Path)).DistinctBy(place => place.Path, StringComparer.Ordinal)]);
    }

    /// <summary>Whether a path below one of <paramref name="mounts"/> has no name inside: none of what the mount is given is it, nor a directory it is in that is read whole.</summary>
    /// <param name="mounts">The mounts made anew.</param>
    private static Func<string, bool> Nameless(IReadOnlyList<HollowedMount> mounts)
    {
        var points = mounts.Select(mount => mount.Point).ToHashSet(StringComparer.Ordinal);
        var given = mounts.SelectMany(mount => mount.Entries).GroupBy(entry => entry.Path, StringComparer.Ordinal).ToDictionary(entry => entry.Key, entry => entry.First().As, StringComparer.Ordinal);

        return path =>
        {
            foreach (var at in IsolationProfile.AtAndAbove(path))
            {
                if (given.TryGetValue(at, out var way))
                {
                    return way != HollowedAs.Read && at != path;
                }

                if (points.Contains(at))
                {
                    return at != path;
                }
            }

            return false;
        };
    }

    /// <summary>
    /// <paramref name="profiles"/>, which hold the same mounts made anew, each fitting one command line of the mechanism with
    /// <paramref name="program"/> and <paramref name="arguments"/> on it, what is said of what is given up for it, and
    /// whether they do fit: not where one does not with all given up that may be.
    /// </summary>
    /// <param name="program">The program.</param>
    /// <param name="arguments">The program's own arguments.</param>
    /// <param name="profiles">The profiles.</param>
    public (IReadOnlyList<IsolationProfile> Profiles, IReadOnlyList<string> Said, bool Fits) Fitting(string program, IReadOnlyList<string> arguments, IReadOnlyList<IsolationProfile> profiles)
    {
        var said = new List<string>();

        while (Mechanism.MostArguments is { } most && profiles.Max(profile => Mechanism.Command(profile, program, arguments).Arguments.Count) - most is > 0 and var over)
        {
            if (profiles[0].Shorter?.Invoke(over) is not { } shorter)
            {
                return (profiles, said, false);
            }

            said.AddRange(shorter.Said);
            profiles = [.. profiles.Select(profile => profile with { Hollowed = shorter.Hollowed, Shorter = shorter.Shorter })];
        }

        return (profiles, said, true);
    }
}
