using System.Collections.Concurrent;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Text.Json.Serialization;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Worktrees;

namespace DssHarness.Core.Execution;

/// <summary>How much of a tree a run takes, because two kinds of work share one.</summary>
public enum LockScope
{
    /// <summary>
    /// The whole tree, taken by syncing it: a sync rewrites files every variant reads, so nothing
    /// may build or test while it runs.
    /// </summary>
    TreeExclusive,

    /// <summary>
    /// The tree shared with other variants, and this run's own variant exclusively: variants build
    /// side by side, each in its own build directory, but never while their sources are replaced.
    /// </summary>
    TreeShared,
}

/// <summary>Who holds a lock, in enough detail to name them and to tell whether they still exist.</summary>
/// <param name="Machine">The machine the holder runs on.</param>
/// <param name="ProcessId">The holder's process id.</param>
/// <param name="RunId">The holder's run id, which is also what a log path is scoped to.</param>
/// <param name="TakenUtc">When the lock was taken, for display; nothing is ordered by it.</param>
/// <param name="Command">What the holder is doing, so the reader knows what they are waiting for.</param>
/// <param name="ProcessStamp">
/// What tells that process from another that inherits its id, so a recycled id is not mistaken for a
/// live holder. Holds no clock, so a clock that steps cannot turn a live holder into a dead one. Left
/// out where the platform would not say. An entry holding instead the wall-clock start time a build
/// before stamps recorded (<c>processStartedUtc</c>) is a shape older than 0.7.2, never read: refused
/// as any member this build does not declare is.
/// </param>
public sealed record LockHolder(
    string Machine,
    int ProcessId,
    string RunId,
    DateTimeOffset TakenUtc,
    string Command,
    string? ProcessStamp = null) : IRecordedProcess
{
    /// <summary>
    /// The system the holder runs on, by what tells it from every other (<see cref="IProcessIdentity.CurrentSystem"/>): what
    /// tells whether this system's process table can say the holder still runs, where Windows and its WSL - one name, two
    /// systems - both read the record. Kept beside the lock file, never in it (<see cref="RecordedSystems"/>), which a build
    /// before this one reads strictly; untold where the file beside it names none - a holder a build before systems were
    /// recorded wrote, told by its machine's name.
    /// </summary>
    [JsonIgnore]
    public string? System { get; init; }

    /// <summary>
    /// Whether what this holder took still stands (<see cref="ProcessHolders.Stands(IProcessIdentity, IRecordedProcess)"/>): the one rule every reader of a
    /// lock judges a holder by. A method, never a property, as the record is written as its fields alone.
    /// </summary>
    /// <param name="identity">This process, and how the liveness of another is told.</param>
    public bool Stands(IProcessIdentity identity) => identity.Stands(this);

    /// <summary>
    /// The holder as a refusal names it (<see cref="ProcessHolders.Describe(IProcessIdentity, string, int, string, DateTimeOffset, string?)"/>),
    /// said to be another system's or another machine's where it is, never naming either.
    /// </summary>
    /// <param name="identity">This process.</param>
    public string Describe(IProcessIdentity identity) => identity.Describe(Machine, ProcessId, RunId, TakenUtc, System);

    /// <summary>What a refusal adds where this holder cannot be asked after from here (<see cref="ProcessHolders.ElsewhereNote(IProcessIdentity, IRecordedProcess, WayOut)"/>).</summary>
    /// <param name="identity">This process.</param>
    /// <param name="wayOut">The way out the asking command has.</param>
    public string ElsewhereNote(IProcessIdentity identity, WayOut wayOut) => identity.ElsewhereNote(this, wayOut);
}

/// <summary>One entry in the lock file: what is held, how much of it, and by whom.</summary>
/// <param name="Host">The host the work runs on, as the command line names it.</param>
/// <param name="Tree">
/// The tree on that host, as the run taking it spelled it: told from another by where it leads (<see cref="RunLock.Key"/>)
/// only when the lock is read, so a build before this one, which compares trees as spelled, meets what it spelled alike.
/// </param>
/// <param name="Scope">How much of the tree the entry takes.</param>
/// <param name="Holder">Who holds it.</param>
/// <param name="Variant">The build variant, when the entry takes one; absent for a whole tree.</param>
public sealed record LockEntry(string Host, string Tree, LockScope Scope, LockHolder Holder, string? Variant = null)
{
    /// <summary>The entry as a refusal names it, said to be another machine's where it is, never naming that machine.</summary>
    /// <param name="identity">This process, which tells this machine from another.</param>
    /// <param name="wayOut">The way out the asking command has, where a holder recorded with no stamp cannot be told from a reused id.</param>
    public string Describe(IProcessIdentity identity, WayOut wayOut)
        => Holder.Describe(identity)
            + $", running '{Holder.Command}'{ProcessHolders.UnstampedNote(Holder.ProcessStamp, wayOut)}";
}

/// <summary>
/// What a run asks to take, or asks who holds: never what the asking command's <c>--force-lock</c> comes to, which only a
/// take is given, beside its requests (<see cref="RunLock.TryAcquireAsync(HarnessLayout, LockRequest, LockForcing, CancellationToken)"/>,
/// <see cref="RunLock.TryAcquireEachAsync"/>) - so no question of who holds a lock, which takes nothing, can be asked forced.
/// </summary>
public sealed record LockRequest
{
    /// <summary>The host the work runs on.</summary>
    public required string Host { get; init; }

    /// <summary>The tree on that host.</summary>
    public required string Tree { get; init; }

    /// <summary>The build variant, required for <see cref="LockScope.TreeShared"/>.</summary>
    public string? Variant { get; init; }

    /// <summary>How much of the tree to take.</summary>
    public required LockScope Scope { get; init; }

    /// <summary>The run taking it.</summary>
    public required RunId RunId { get; init; }

    /// <summary>What this run is doing, recorded for whoever is refused.</summary>
    public required string Command { get; init; }

    /// <summary>
    /// The run this is asked within, whose own holds are never in its way: a deletion of an agent holds the agent's tree and
    /// has delete-worktree take it as the removal it is, and that removal, holding the tree with everything kept inside it,
    /// asks of each copy kept there. Nothing else is passed over, and nothing of it is recorded; <see langword="null"/> for
    /// what is asked within no run that holds anything it could meet.
    /// </summary>
    public RunId? Within { get; init; }
}

/// <summary>
/// A question of who holds a lock, as it was asked: <see cref="Request"/>, of the lock <see cref="Lock"/> names - a
/// repository's run lock, a copy's own, or the record the place of a host's copy is held in
/// (<see cref="RunLock.PlaceAsked"/>). What a line naming a held copy carries, so whoever names its holder asks the same lock
/// the same thing (<see cref="RunLock.Holders(HarnessLayout, IReadOnlyList{LockRequest})"/>).
/// </summary>
/// <param name="Lock">The lock asked, by the layout whose lock file it is.</param>
/// <param name="Request">What was asked of it.</param>
public sealed record LockAsked(HarnessLayout Lock, LockRequest Request);

/// <summary>What holds the place of a copy a host keeps on this machine, with the question that answered it (<see cref="RunLock.PlacesHeldBy"/>).</summary>
/// <param name="Said">What holds it, as the record says it.</param>
/// <param name="Asked">The question it answered: what a line naming the holder carries, so nothing is asked again to say it.</param>
public readonly record struct PlaceHeld(string Said, LockAsked Asked);

/// <summary>
/// Where the holds on the place of a copy a host keeps on this machine are recorded, and how the system that keeps that
/// record spells the places it holds (<see cref="Hosts.TreeMachines.PlaceOf"/>): what is written there is spelt as that
/// system spells it, so a process of either system of the machine holding the place meets the other's.
/// </summary>
/// <param name="Record">The record, as this system reaches it.</param>
/// <param name="There">
/// A place of this system, as the record's system spells it: where it leads, every link on its way followed, since that
/// system cannot follow this one's. Raises what <see cref="Hosts.TreeMachines.PlaceOf"/> does.
/// </param>
/// <param name="Here">A place the record names, as this system spells it.</param>
public sealed record PlaceRecord(string Record, Func<string, string> There, Func<string, string> Here)
{
    /// <summary>A record of this system's own that no other system reads, which spells every place as it is asked.</summary>
    /// <param name="record">The record.</param>
    public static PlaceRecord Own(string record) => new(record, static place => place, static place => place);
}

/// <summary>
/// What a change of a lock file may do to a holder this process cannot ask after: what the asking command's
/// <c>--force-lock</c> says, where it has one, of the holds that stood as that command began (<see cref="LockForcing"/>). Never anything to the claim a change of it is made under
/// (<see cref="SystemsClaim"/>), which no command takes.
/// </summary>
public enum LockForce
{
    /// <summary>The asking command has no <c>--force-lock</c>: such a holder is waited on or refused, naming every lock file it is kept in, each of which must be removed to free it.</summary>
    Unoffered,

    /// <summary>The asking command has <c>--force-lock</c>, not given: such a holder is waited on or refused, naming the option.</summary>
    Offered,

    /// <summary><c>--force-lock</c> was given: such a holder, where it stood as the command began, is taken, said so.</summary>
    Given,
}

/// <summary>
/// The run lock, <c>.harness-config/lock.json</c>, always in the main checkout.
/// </summary>
/// <remarks>
/// In the main checkout because a worktree has its own <c>.harness-config</c>, so a per-tree lock
/// would make two runs of the same leg invisible to each other. A held lock refuses immediately and
/// names its holder: silently blocking for hours is worse than a refusal somebody can act on - and a leg of an orchestrator
/// run, whose refusal nobody would act on, waits by asking again, saying so (<see cref="Runs.LegRunService"/>). An entry
/// keeps its tree as its run spelled it, and a tree on this machine is told from another by where it
/// leads (<see cref="Key"/>) whenever the lock is read, so a tree reached through a link and the same
/// tree named as git names it are one tree, whoever spells it - a build before this one included.
/// <para>
/// An entry for a tree on another machine - a host's copy, or what is kept inside one - is kept apart, in this machine's
/// own record of them for the user running it (<see cref="HostCopiesPathFor"/>): a host's copy is the
/// target of every tree on this machine that names it - a separate clone is its own main checkout, with its own lock file -
/// so its holds live where every tree that asks for it reads them, one target, one lock, whatever tree asks. Windows and
/// its WSL change that one record alike, so each change of it is taken under its claim as well (<see cref="SystemsClaim"/>),
/// which both systems honour, where a named mutex is each system's own. The holds on the places of the copies hosts keep on
/// this machine are kept in the record of the system whose files each copy lies on, spelt as that system spells it
/// (<see cref="TryHoldPlaceAsync"/>, <see cref="Hosts.TreeMachines.PlaceOf"/>): every lock is given the rule of it, so no
/// hold is ever kept anywhere a process of either system would not look for it.
/// </para>
/// <para>
/// Each such hold is written as well where a build before this one looks for it - the asking tree's own lock file, inside the
/// same change of the record of holds (<see cref="KeptFor"/>) - so a run of that build never takes a copy a run of this one
/// holds, and it is given back from both. The record of holds stays this build's one truth; a hold that build keeps on a
/// copy, in its tree's own file, is honoured as well, so neither build takes a copy the other holds.
/// </para>
/// </remarks>
/// <param name="fileSystem">Reads and writes the lock files.</param>
/// <param name="output">Says what could not be given back.</param>
/// <param name="identity">This process, and how another's liveness is told.</param>
/// <param name="hostCopies">
/// This machine's record of the holds on trees on other machines (<see cref="HostCopiesPathFor"/>), asked for the first
/// time one is taken or read.
/// </param>
/// <param name="places">
/// Where the hold on the place of a copy a host keeps on this machine, at a path of this system, is recorded, and how that
/// record spells it (<see cref="Hosts.TreeMachines.PlaceOf"/>): asked for each place held, read or asked after, raising a
/// <see cref="DirectoryNotFoundException"/> with why where it has nowhere to be kept.
/// </param>
/// <param name="led">Where a tree on this machine, whole, leads (<see cref="Hosts.TreeMachines.Led"/>): the spelling it is keyed by (<see cref="Key"/>).</param>
public sealed class RunLock(IFileSystem fileSystem, IHarnessOutput output, IProcessIdentity identity, Func<string> hostCopies, Func<string, PlaceRecord> places, Func<string, string> led)
{
    /// <summary>The run lock of a system none of whose drive letters stands for another place: each tree keyed by the links on its way alone.</summary>
    /// <param name="fileSystem">Reads and writes the lock files, and follows the links.</param>
    /// <param name="output">Says what could not be given back.</param>
    /// <param name="identity">This process, and how another's liveness is told.</param>
    /// <param name="hostCopies">As the record of holds on hosts' copies.</param>
    /// <param name="places">As where the hold on a copy's place is recorded.</param>
    internal RunLock(IFileSystem fileSystem, IHarnessOutput output, IProcessIdentity identity, Func<string> hostCopies, Func<string, PlaceRecord> places)
        : this(fileSystem, output, identity, hostCopies, places, tree => fileSystem.ResolveLinks(tree))
    {
    }

    /// <summary>
    /// The run lock of a system whose copies all lie on its own files: every place held in <paramref name="hostCopies"/>,
    /// spelt as this system spells it (<see cref="PlaceRecord.Own"/>).
    /// </summary>
    /// <param name="fileSystem">Reads and writes the lock files.</param>
    /// <param name="output">Says what could not be given back.</param>
    /// <param name="identity">This process, and how another's liveness is told.</param>
    /// <param name="hostCopies">As the record of holds on hosts' copies, and of every place.</param>
    internal RunLock(IFileSystem fileSystem, IHarnessOutput output, IProcessIdentity identity, Func<string> hostCopies)
        : this(fileSystem, output, identity, hostCopies, _ => PlaceRecord.Own(hostCopies()))
    {
    }

    /// <summary>
    /// This machine's record of the holds on trees on other machines, for the user running this process - beside the
    /// record of the heavy legs it admits.
    /// </summary>
    /// <param name="platform">Tells this machine from every other.</param>
    /// <param name="output">Says the record is named by the machine's name, where it is.</param>
    /// <exception cref="DirectoryNotFoundException">No directory of this user's own could be named.</exception>
    public static string HostCopiesPathFor(IHostPlatform platform, IHarnessOutput output)
        => UserState.MachineFile(platform, output, CommandName, HostCopiesPrefix, "holds on hosts' copies", "holds a host's copy apart from the holds recorded under the old", everyBuilds: true);

    /// <summary>What the file name of the record of the holds on hosts' copies begins with (<see cref="UserState.MachineFileName"/>).</summary>
    public const string HostCopiesPrefix = "host-copy-locks";

    /// <summary>
    /// Asks, with the attempt's token, what naming the record of a hold will ask of another system of this machine
    /// (<see cref="Hosts.TreeMachines.AskedAsync"/>): the place of a copy kept here, or null for the record of holds on hosts'
    /// copies. Nothing where null.
    /// </summary>
    public Func<string?, CancellationToken, Task>? Asks { get; init; }

    private readonly Lazy<string> _hostCopies = new(hostCopies ?? throw new ArgumentNullException(nameof(hostCopies)));

    private readonly Func<string, PlaceRecord> _places = places ?? throw new ArgumentNullException(nameof(places));
    private readonly Func<string, string> _led = led ?? throw new ArgumentNullException(nameof(led));

    /// <summary>
    /// How the record each layout of the places of hosts' copies this lock made names (<see cref="PlacesIn"/>) spells the places
    /// it holds, for what it holds to be said as this system spells it (<see cref="Said"/>). Which file such a layout is, any
    /// lock reads from the layout itself (<see cref="PlacesRecord"/>).
    /// </summary>
    private readonly ConcurrentDictionary<HarnessLayout, PlaceRecord> _placeRecords = new();

    /// <summary>
    /// How each place asked of a record of places was asked, by that record's layout and its spelling there, which follows every
    /// link on its way: what holds it is said by the name it was asked by, never by one its asker did not give (<see cref="Here"/>).
    /// </summary>
    private readonly ConcurrentDictionary<(HarnessLayout Layout, string There), string> _placesAsked = new();

    private readonly IProcessIdentity _identity = identity;

    /// <summary>The command name this reports under.</summary>
    public const string CommandName = "lock";

    /// <summary>
    /// The command a removal takes its tree under: a tree taken whole under it is to be removed with everything kept inside
    /// it, so asked for, it is held off by an entry on its host for anything inside it - a sweep's key in a host's copy,
    /// kept in its <c>.m</c> - and its entry standing holds off whatever is asked inside it, as an entry for the
    /// tree itself does. Told by the command every removal of a worktree's copies is recorded under, by this build and by
    /// the builds before it, never by a field of its own, which a build before this one would refuse the lock file over.
    /// </summary>
    public const string RemovalCommand = WorktreeService.DeleteCommand;

    private readonly IFileSystem _fileSystem = fileSystem;
    private readonly IHarnessOutput _output = output;
    private readonly ConcurrentDictionary<string, MachineWideList<LockEntry>> _files = new(StringComparer.Ordinal);

    /// <summary>
    /// The claim every change of a lock file is taken under as well: this machine's record of holds on hosts' copies, which
    /// Windows and its WSL both change, and a repository's own lock file, which both change where both reach its checkout.
    /// </summary>
    private readonly SystemsClaim _claim = new(fileSystem, identity);

    /// <summary>
    /// This process, and how the liveness of another is told: what a removal that keeps a run out by this lock's mutex
    /// names its asides by, and tells another's by, as this lock tells its holders.
    /// </summary>
    internal IProcessIdentity Identity => _identity;

    /// <summary>
    /// The lock file of <paramref name="layout"/>, read and changed by the rules every such list keeps, each change under the
    /// claim both systems honour (<see cref="SystemsClaim"/>): Windows and its WSL both reach a checkout on a drive of the
    /// machine, and two changes of the one file from both at once would each write over the other's. A shape this build
    /// does not recognise is refused, naming the file. A lock already held is refused at once: only
    /// a change of the file waits, and only for another process's change of it. One for each lock file for as long as
    /// this process runs, so a lock it gave back but could not take out of the file is left out of every later reading.
    /// </summary>
    private MachineWideList<LockEntry> File(HarnessLayout layout)
        => PlacesRecord(layout) is { } places ? RecordFile(places) : _files.GetOrAdd(
            Path.GetFullPath(layout.LockFile),
            lockFile => new(_fileSystem, lockFile, "The run lock", "Until it can be, one run cannot be told from another.", "Remove it once no run is using it.", _claim, HoldersBeside));

    /// <summary>
    /// The lock file <paramref name="entry"/> is kept in: this machine's record of the holds on hosts' copies for a tree on
    /// another machine, and <paramref name="layout"/>'s own otherwise - the one rule every taking, reading and giving back of
    /// an entry finds its file by.
    /// </summary>
    private MachineWideList<LockEntry> File(HarnessLayout layout, LockEntry entry)
        => OnAnotherMachine(entry) ? HostCopiesFile() : File(layout);

    /// <summary>Every lock file an entry of <paramref name="layout"/> may be kept in: its own, and this machine's record of the holds on hosts' copies.</summary>
    private IReadOnlyList<MachineWideList<LockEntry>> Files(HarnessLayout layout)
        => [File(layout), HostCopiesFile()];

    /// <summary>
    /// Every hold recorded now in a lock file a take of <paramref name="layout"/>'s lock may change: what a
    /// <c>--force-lock</c> given to a command that begins now takes (<see cref="LockForcing"/>). Of a file that cannot be read
    /// nothing is told, so nothing in it is taken, and the take that needs it says why it cannot be.
    /// </summary>
    /// <param name="layout">The repository whose main checkout holds the lock file.</param>
    internal IReadOnlyList<LockEntry> Stood(HarnessLayout layout)
    {
        return [.. In(() => File(layout)).Concat(In(HostCopiesFile)).Distinct()];

        static IReadOnlyList<LockEntry> In(Func<MachineWideList<LockEntry>> file)
        {
            try
            {
                return file().Read();
            }
            catch (HarnessException ex) when (KnownCauses.Answerable(ex))
            {
                return [];
            }
        }
    }

    /// <summary>
    /// Every lock file <paramref name="entry"/> is written in and read from, in the order each change takes them: the one it
    /// is kept in (<see cref="File(HarnessLayout, LockEntry)"/>), and - for a hold on a host's copy kept apart in this
    /// machine's record - <paramref name="layout"/>'s own after it, where a build before this one keeps and looks for every
    /// hold. The one rule of which files a hold is taken, read and given back in, so the two can never be told apart.
    /// </summary>
    private IReadOnlyList<MachineWideList<LockEntry>> KeptFor(HarnessLayout layout, LockEntry entry)
    {
        var kept = File(layout, entry);
        var own = File(layout);

        return ReferenceEquals(kept, own) ? [own] : [kept, own];
    }

    /// <summary>
    /// This machine's record of the holds on hosts' copies, which every lock is given - on a system other than a WSL
    /// distribution, the record of the places of the copies hosts keep on its own files too (<see cref="PlaceOf"/>).
    /// </summary>
    /// <exception cref="HarnessException">
    /// No directory of this user's own could be named for it: refused (<see cref="HarnessExit.Refused"/>), as a lock file that
    /// does not read as this build's JSON is.
    /// </exception>
    private MachineWideList<LockEntry> HostCopiesFile()
    {
        string path;

        try
        {
            path = _hostCopies.Value;
        }
        catch (DirectoryNotFoundException ex)
        {
            throw new HarnessException(
                HarnessExit.Refused,
                $"This machine's record of the holds on hosts' copies has nowhere to be kept: {ReportText.Sentence(ex.Message)} Until it can be, one run cannot be told from another.",
                ex);
        }

        return RecordFile(path);
    }

    /// <summary>
    /// The record of holds at <paramref name="path"/> - this machine's of the holds on hosts' copies, or the one a place of a
    /// copy is held in (<see cref="PlaceRecord"/>) - read and changed by the rules every such list keeps, under the claim both
    /// systems honour: one for each file for as long as this process runs. Said of either by the one name, true of both, as one
    /// file may be both and another may be the other system's, never this machine's own.
    /// </summary>
    private MachineWideList<LockEntry> RecordFile(string path)
        => _files.GetOrAdd(
            Path.GetFullPath(path),
            lockFile => new(
                _fileSystem,
                lockFile,
                "The record of the holds on hosts' copies",
                "Until it can be, one run cannot be told from another.",
                "Remove it once no run is using it.",
                _claim,
                HoldersBeside));

    /// <summary>
    /// How an entry of a lock file names its holder and takes the system the holder runs on: kept beside the file, never in
    /// it (<see cref="RecordedSystems"/>), as a build before this one reads the run lock strictly.
    /// </summary>
    private static readonly SystemsBeside<LockEntry> HoldersBeside = new(
        entry => entry.Holder,
        (entry, system) => entry with { Holder = entry.Holder with { System = system } });

    /// <summary>Whether <paramref name="entry"/> holds a tree on a machine other than this one.</summary>
    private static bool OnAnotherMachine(LockEntry entry)
        => !string.Equals(entry.Host, HostId.Local.ToString(), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Takes what <paramref name="request"/> asks for, or says which run holds it, for a command that has no
    /// <c>--force-lock</c> (<see cref="LockForce.Unoffered"/>): a holder this process cannot ask after is waited on or
    /// refused, naming every lock file it is kept in.
    /// </summary>
    /// <param name="layout">The repository, whose main checkout holds the lock file.</param>
    /// <param name="request">What to take.</param>
    /// <param name="cancellationToken">Stops the attempt.</param>
    /// <exception cref="HarnessException">As <see cref="TryAcquireAsync(HarnessLayout, LockRequest, LockForcing, CancellationToken)"/> says.</exception>
    public Task<LoneLockAttempt> TryAcquireAsync(HarnessLayout layout, LockRequest request, CancellationToken cancellationToken = default)
        => TryAcquireAsync(layout, request, LockForcing.Unoffered, cancellationToken);

    /// <summary>
    /// Takes what <paramref name="request"/> asks for, or says which run holds it.
    /// </summary>
    /// <param name="layout">The repository, whose main checkout holds the lock file.</param>
    /// <param name="request">What to take.</param>
    /// <param name="force">
    /// What the asking command's <c>--force-lock</c> takes (<see cref="LockForcing"/>): a holder this process cannot ask
    /// after taken where it was given and it stood as the command began - always a human decision, since liveness cannot be
    /// checked from here - and otherwise
    /// waited on or refused, naming that option as the way out only to a command that has it - build, test, run,
    /// check-mutations, prove-affected-tests - and to every other each lock file the hold is kept in, every one of which must
    /// be removed to free it (<see cref="WayOut"/>).
    /// </param>
    /// <param name="cancellationToken">Stops the attempt.</param>
    /// <remarks>
    /// A lock another run holds is an answer, about one tree at one moment, and is returned as one: a
    /// caller that turns it into a verdict for the legs on that tree must not also turn into one a
    /// lock file nobody can use, which stops every run on every tree alike.
    /// </remarks>
    /// <exception cref="HarnessException">
    /// The lock file could not be read or updated, the request names no variant for a shared hold,
    /// or where a tree on this machine leads cannot be told (<see cref="Key"/>); or nothing was in the way and the claim a lock
    /// file was updated under could not be removed (<see cref="ClaimLeftException"/>), raised as that alone once what was taken
    /// is given back - met where a run is in the way, it is answered beside that (<see cref="LoneLockAttempt.Met"/>), never in
    /// its place. A held lock is never waited for: a run
    /// blocked for hours on a lock cannot be told from one that hung. Only the change of a lock file waits - for another
    /// process's change of it, and for the claim the other system holds on it (<see cref="SystemsClaim.Take"/>), told every
    /// five minutes naming that claim's file, never taken, and ended by the work's stop.
    /// </exception>
    public async Task<LoneLockAttempt> TryAcquireAsync(
        HarnessLayout layout,
        LockRequest request,
        LockForcing force,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var took = await TryAcquireEachAsync(layout, [request], force, cancellationToken).ConfigureAwait(false);

        return new LoneLockAttempt(took.Each[0], took.Met);
    }

    /// <summary>
    /// Takes what each of <paramref name="requests"/> asks for that nothing holds, or says which run holds it: every one in
    /// one change of each lock file any of them is kept in (<see cref="KeptFor"/>), read once and written once however many
    /// are asked, so a removal of many copies changes each file once, never once for each copy. Each is decided in order,
    /// as one asked alone would be: held where an entry that stands - or one taken before it here - is in the way, taken
    /// otherwise.
    /// </summary>
    /// <param name="layout">The repository, whose main checkout holds the lock file.</param>
    /// <param name="requests">What to take.</param>
    /// <param name="force">What the asking command's <c>--force-lock</c> comes to, once for every one of them.</param>
    /// <param name="cancellationToken">Stops the attempt.</param>
    /// <returns>
    /// What asking for each came to, in the order asked; where a run is in the way of any and letting the lock files go then
    /// met something, that beside them (<see cref="LockAttempts.Met"/>), and none taken: what was is given back.
    /// </returns>
    /// <exception cref="HarnessException">As <see cref="TryAcquireAsync(HarnessLayout, LockRequest, LockForcing, CancellationToken)"/> says; nothing is taken.</exception>
    public Task<LockAttempts> TryAcquireEachAsync(
        HarnessLayout layout,
        IReadOnlyList<LockRequest> requests,
        LockForcing force,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(requests);
        cancellationToken.ThrowIfCancellationRequested();

        if (requests.Count == 0)
        {
            return Task.FromResult(new LockAttempts([], Met: null));
        }

        if (requests.Any(request => request.Scope == LockScope.TreeShared && string.IsNullOrWhiteSpace(request.Variant)))
        {
            throw new HarnessException(
                HarnessExit.Refused,
                "A shared lock takes the tree and one variant, and no variant was named; a whole tree is taken exclusively.");
        }

        return Asks is { } asks && requests.Any(request => !IsHere(request.Host)) ? AskedAsync() : Task.FromResult(TakeEach(layout, requests, force));

        async Task<LockAttempts> AskedAsync()
        {
            await asks(null, cancellationToken).ConfigureAwait(false);

            return TakeEach(layout, requests, force);
        }
    }

    /// <summary>The take of <see cref="TryAcquireEachAsync"/>, once what names its record was asked.</summary>
    private LockAttempts TakeEach(HarnessLayout layout, IReadOnlyList<LockRequest> requests, LockForcing force)
    {
        var asking = AskingOf([(layout, requests)]);

        if (asking.Untold[0] is { } untold)
        {
            ExceptionDispatchInfo.Throw(untold);
        }

        if (asking.Files.Select(file => asking.Unplaced.GetValueOrDefault(file)).FirstOrDefault(why => why is not null) is { } unplaced)
        {
            ExceptionDispatchInfo.Throw(unplaced);
        }

        var wanted = asking.Wanted;
        var took = Take(asking, 0, force, layout, [], []);

        return new LockAttempts(
            [
                .. wanted.Select((one, at) => took.Holders[at] is { } holder
                    ? new LockAttempt(null, HeldSaid(layout, one.Entry, holder.Entry, WayOutOf(layout, holder, force.Asked)), Named(layout, holder.Entry, holder.Placed?.Places)) { PlacedIn = holder.PlacedIn }
                    : new LockAttempt(took.Met is null ? new RunLockHandle(this, layout, one.Entry) : null, null)),
            ],
            took.Met);
    }

    /// <summary>
    /// What a reading of the locks <paramref name="locks"/> name reads, for what each is asked, and how: the one owner of it, for a
    /// take (<see cref="TryAcquireEachAsync"/>) and every question of who holds - of one lock or of several at once
    /// (<see cref="AskEach"/>, <see cref="Holders(IReadOnlyList{ValueTuple{HarnessLayout, IReadOnlyList{LockRequest}}})"/>) - so no
    /// question ever answers other than the take would. Each file a wanted entry is kept in (<see cref="KeptFor"/>), and, where a
    /// lock's main checkout is a copy a host keeps on this machine, the record its place is held in, read for its removals alone
    /// (<see cref="RemovalsRead"/>), so a removal standing there of the copy's place, or of a tree it lies in, holds it off - each
    /// wanted asked as that record spells it, within the run it is asked within, so the system keeping the record and this one
    /// meet. Every tree asked is told before any file is read, so one that cannot be told is refused before anything is changed.
    /// Each file once, however many locks read it, in the one order every change and every question takes them in
    /// (<see cref="InOrder"/>), so no two processes ever wait on each other's, and no question is asked inside another's window.
    /// </summary>
    /// <param name="locks">Each lock asked, by the layout whose lock file it is, with what is asked of it; one asked nothing is not read.</param>
    /// <returns>
    /// The reading, with what kept each lock from being asked before any file is read - naming its place's record
    /// (<see cref="RemovalsRead"/>) or telling a tree asked of it (<see cref="Key"/>) - where that is a failure no place made or a
    /// place (<see cref="KnownCauses.UnplacedOrPlace"/>): a take raises it, a question answers it as that lock's.
    /// </returns>
    private Asking AskingOf(IReadOnlyList<(HarnessLayout Layout, IReadOnlyList<LockRequest> Requests)> locks)
    {
        var untold = new Exception?[locks.Count];
        var wanted = new List<Wanted>();
        var reading = new Reading(this);
        var records = new Dictionary<HarnessLayout, (MachineWideList<LockEntry> File, PlaceRecord Places)?>();
        var spelt = new Dictionary<(PlaceRecord Places, string Tree), string>();

        // Each tree told once in a record of places however many ask for it, as Placing says what stops it.
        string There(PlaceRecord places, string tree)
        {
            if (!spelt.TryGetValue((places, tree), out var there))
            {
                spelt.Add((places, tree), there = Placing(tree, places.There));
            }

            return there;
        }

        for (var at = 0; at < locks.Count; at++)
        {
            var (layout, requests) = locks[at];
            var first = wanted.Count;

            if (requests.Count == 0)
            {
                continue;
            }

            try
            {
                if (!records.TryGetValue(layout, out var record))
                {
                    records[layout] = record = RemovalsRead(layout);
                }

                foreach (var request in requests)
                {
                    var one = Wanted.Of(this, layout, request, at, record, There);

                    wanted.Add(one);
                    reading.Asked(one.Entry, one.Within);

                    if (one.Placed is { } placed)
                    {
                        reading.Asked(placed.As, one.Within);
                    }
                }
            }
            catch (Exception ex) when (KnownCauses.UnplacedOrPlace(ex))
            {
                untold[at] = ex;
                wanted.RemoveRange(first, wanted.Count - first);
            }
        }

        var own = locks.Where(one => PlacesRecord(one.Layout) is null).Select(one => File(one.Layout)).ToHashSet();

        var (files, unplaced) = InOrder(wanted.SelectMany(one => one.Reads).Distinct(), own);

        return new Asking([.. locks.Select(one => one.Layout)], wanted, files, unplaced, reading, untold);
    }

    /// <summary>
    /// <paramref name="files"/> in the one order every take, change and question opens them, each inside the window of the one
    /// before it: this machine's record of holds (<see cref="HostCopiesFile"/>), then any other record of holds - the other
    /// system's, of the places of copies on its files - then the locks' own files, those of one kind by the place their mutex
    /// is named by (<see cref="RecordMutex.PlaceOf"/>), never as they are spelt: a worktree under a worktrees root that is a link is
    /// spelt through it from the main checkout and as it leads to from inside, one mutex either way. Told by
    /// the files alone, never by what is asked of them nor which is asked first: a clone on a WSL distribution's own files that a
    /// host's copy is made of is read with two records, the Windows machine's and the distribution's, and a question reading one
    /// first inside which a take reads the other would wait on that take, and it on the question, for ever.
    /// </summary>
    /// <param name="files">Each file, once.</param>
    /// <param name="own">Which of them are locks' own files; every other is a record of holds.</param>
    /// <returns>
    /// The files in that order, and what kept the place of any from being told, its own failure: such a file is never opened, as
    /// its mutex could not be named, nor could where it comes be.
    /// </returns>
    private (IReadOnlyList<MachineWideList<LockEntry>> Files, IReadOnlyDictionary<MachineWideList<LockEntry>, Exception> Unplaced) InOrder(IEnumerable<MachineWideList<LockEntry>> files, IReadOnlySet<MachineWideList<LockEntry>> own)
    {
        IReadOnlyList<MachineWideList<LockEntry>> each = [.. files];
        IReadOnlyList<MachineWideList<LockEntry>> records = [.. each.Where(file => !own.Contains(file))];
        MachineWideList<LockEntry>? machines = null;
        var places = new Dictionary<MachineWideList<LockEntry>, string>();
        var unplaced = new Dictionary<MachineWideList<LockEntry>, Exception>();

        // Which record is this machine's matters only between two, and naming it may ask the other system. Where it cannot be
        // named, which of them goes first cannot be told, so none of them is opened.
        if (records.Count > 1)
        {
            try
            {
                machines = HostCopiesFile();
            }
            catch (Exception ex) when (KnownCauses.UnplacedOrPlace(ex))
            {
                foreach (var record in records)
                {
                    unplaced[record] = ex;
                }
            }
        }

        // Where a file is matters only beside another of its kind: a take opens one lock's own, whose way its mutex alone walks.
        foreach (var kind in each.GroupBy(KindOf).Where(kind => kind.Skip(1).Any()))
        {
            foreach (var file in kind)
            {
                try
                {
                    places[file] = RecordMutex.PlaceOf(_fileSystem, file.Path);
                }
                catch (Exception ex) when (KnownCauses.UnplacedOrPlace(ex))
                {
                    unplaced[file] = ex;
                }
            }
        }

        // Letter case last: two files told apart by it alone share one mutex, so stand side by side.
        return (
            [
                .. each
                    .OrderBy(KindOf)
                    .ThenBy(PlaceOf, StringComparer.OrdinalIgnoreCase)
                    .ThenBy(PlaceOf, StringComparer.Ordinal),
            ],
            unplaced);

        int KindOf(MachineWideList<LockEntry> file) => own.Contains(file) ? 2 : ReferenceEquals(file, machines) ? 0 : 1;

        string PlaceOf(MachineWideList<LockEntry> file) => places.GetValueOrDefault(file, file.Path);
    }

    /// <summary>What a reading of the locks reads, and how (<see cref="AskingOf"/>).</summary>
    /// <param name="Locks">Each lock asked, by its layout, in the order asked.</param>
    /// <param name="Wanted">What is asked of them, in order, each naming its lock.</param>
    /// <param name="Files">Every file read, in the order each is read inside the change of the one before it.</param>
    /// <param name="Unplaced">What kept the place of a file from being told, which is then never opened (<see cref="InOrder"/>).</param>
    /// <param name="Reading">The reading every entry of them is weighed by.</param>
    /// <param name="Untold">For each lock, what kept it from being asked before any file was read; null where nothing did.</param>
    private sealed record Asking(
        IReadOnlyList<HarnessLayout> Locks,
        IReadOnlyList<Wanted> Wanted,
        IReadOnlyList<MachineWideList<LockEntry>> Files,
        IReadOnlyDictionary<MachineWideList<LockEntry>, Exception> Unplaced,
        Reading Reading,
        IReadOnlyList<Exception?> Untold)
    {
        private readonly ILookup<int, Wanted> _byLock = Wanted.ToLookup(one => one.Lock);

        private readonly Dictionary<MachineWideList<LockEntry>, int> _fileAt = Files.Select((file, at) => (file, at)).ToDictionary(one => one.file, one => one.at);

        /// <summary>What is asked of the lock at <paramref name="lockAt"/>, in order; none where it was untold before any file was read.</summary>
        public IReadOnlyList<Wanted> Of(int lockAt) => [.. _byLock[lockAt]];

        /// <summary>
        /// Where <paramref name="holding"/> stands in the reading: an entry of a file a wanted is kept in before a removal standing
        /// in the record of a place, then by the order the files are read in and each file's own.
        /// </summary>
        public (int Placed, int File, int At) Order(Holding holding)
            => (holding.Placed is null ? 0 : 1, holding.In is { } file ? _fileAt[file] : -1, holding.At);
    }

    /// <summary>
    /// The record of the places of hosts' copies a wanted entry is read with for its removals alone (<see cref="RemovalsRead"/>),
    /// how it spells the places it holds, and the entry as it spells it.
    /// </summary>
    /// <param name="File">The record.</param>
    /// <param name="Places">How it spells the places it holds.</param>
    /// <param name="As">The wanted entry, its tree as the record spells it.</param>
    private sealed record PlacedAs(MachineWideList<LockEntry> File, PlaceRecord Places, LockEntry As);

    /// <summary>
    /// An entry in the way of one asked (<see cref="Weighing"/>): the entry, the file it was met in and where it stands there,
    /// and - where it is a removal standing in the record of the place of the copy asked, read for its removals alone - that record.
    /// </summary>
    /// <param name="Entry">The entry, its tree as its run spelled it.</param>
    /// <param name="In">The file it was met in; null for one taken before it in the same take (<see cref="Decide"/>).</param>
    /// <param name="At">Where it stands in that file's reading.</param>
    /// <param name="Placed">The record of the place it stands in as a removal; null for an entry of a file the wanted is kept in.</param>
    private sealed record Holding(LockEntry Entry, MachineWideList<LockEntry>? In, int At, PlacedAs? Placed)
    {
        /// <summary>The record of the place it stands in as a removal; null for an entry of a file the wanted is kept in.</summary>
        public MachineWideList<LockEntry>? PlacedIn => Placed?.File;
    }

    /// <summary>
    /// The record of the places of hosts' copies a take of <paramref name="layout"/>'s lock reads as well, or null: where
    /// <paramref name="layout"/>'s main checkout is a copy a host keeps on this machine - its marker there, or a look at it that
    /// failed, so a copy is never taken for none - the record its place is held in (<see cref="PlaceOf"/>), with how that
    /// record spells its places. Read for its
    /// removals alone, never written by the take, and never forced: a removal standing there of the copy's place, or of a tree
    /// it lies in - a worktree's deletion holds the worktree itself (<see cref="TryHoldPlaceAsync"/>) - holds off a run's take
    /// of the copy's own lock as an entry in that lock would, so a run another machine sends never starts in a copy that goes
    /// with what is being removed. The one rule of it, for every take of such a lock.
    /// </summary>
    /// <exception cref="HarnessException">As <see cref="PlaceOf"/> says.</exception>
    /// <exception cref="UntoldPathException">Where a link on the way to the copy's marker cannot be told past a place.</exception>
    private (MachineWideList<LockEntry> File, PlaceRecord Places)? RemovalsRead(HarnessLayout layout)
        => PlacesRecord(layout) is null && _fileSystem.IsFileOrUnlooked(layout.SyncedCopyMarkerFile) && PlaceOf(layout.MainCheckoutRoot) is var places
            ? (RecordFile(places.Record), places)
            : null;

    /// <summary>
    /// What a take of the lock files came to: for each wanted, in order, the entry in its way, or <see langword="null"/> where
    /// it was taken in every file it is kept in - and what letting the files go then met (<see cref="LockAttempts.Met"/>), where
    /// it met something, with what was taken given back.
    /// </summary>
    private sealed record Took(IReadOnlyList<Holding?> Holders, Exception? Met = null)
    {
        /// <summary>
        /// This take with what was met once it stood: said beside the runs in the way, which it would hide were it raised; where
        /// none is in the way it is raised, as the take then has nothing to say but why it holds nothing - and so is a defect or
        /// a stop, whatever the take came to.
        /// </summary>
        public Took Beside(Exception met)
        {
            if (Holders.All(holder => holder is null) || !KnownCauses.UnplacedOrPlace(met))
            {
                ExceptionDispatchInfo.Throw(met);
            }

            return this with { Met = met };
        }
    }

    /// <summary>
    /// An entry asked for: as it was asked, every lock file it is kept in (<see cref="KeptFor"/>), the run it is asked within
    /// (<see cref="LockRequest.Within"/>), which of the locks read it is asked of, and the record of its place it is read with for
    /// its removals alone, where one is.
    /// </summary>
    private sealed record Wanted(LockRequest Request, LockEntry Entry, IReadOnlyList<MachineWideList<LockEntry>> Files, RunId? Within, int Lock, PlacedAs? Placed)
    {
        /// <summary>
        /// What <paramref name="request"/> asks of <paramref name="layout"/>'s lock, the lock at <paramref name="lockAt"/> of those
        /// read: its entry, where that is kept, the run it is asked within, and the record of its place (<paramref name="record"/>),
        /// its entry as that record spells its tree (<paramref name="there"/>) - one on another host as it is, whose place no
        /// record here holds.
        /// </summary>
        /// <exception cref="HarnessException">As <see cref="Placing"/> says.</exception>
        public static Wanted Of(
            RunLock runLock,
            HarnessLayout layout,
            LockRequest request,
            int lockAt,
            (MachineWideList<LockEntry> File, PlaceRecord Places)? record,
            Func<PlaceRecord, string, string> there)
        {
            var entry = runLock.Entry(request);

            return new(
                request,
                entry,
                runLock.KeptFor(layout, entry),
                request.Within,
                lockAt,
                record is { } placing
                    ? new PlacedAs(placing.File, placing.Places, IsHere(entry.Host) ? entry with { Tree = there(placing.Places, entry.Tree) } : entry)
                    : null);
        }

        /// <summary>Every file it is read from: each it is kept in, then the record of its place.</summary>
        public IEnumerable<MachineWideList<LockEntry>> Reads => Placed is { } placed ? [.. Files, placed.File] : Files;
    }

    /// <summary>
    /// Takes each wanted of <paramref name="asking"/> that nothing holds in its files from the one at <paramref name="at"/> on,
    /// each changed inside the change of the one before it, so what each holds is decided whole with no other process in
    /// between - decided inside the last, from what stands in every one (<see cref="Decide"/>) - and written in each it is kept
    /// in, the last first; a file nothing was taken in is left as it was found. What each change takes in its file is kept as it
    /// is written (<paramref name="takenIn"/>), the one account of it: what is given back of a file - a line of the change that
    /// could not be said, the claim of one left, or a file outside it that could not be written - is that alone, and so is what
    /// is said could not be released, never an entry another run holds or one kept in another file.
    /// </summary>
    /// <returns>
    /// For each wanted, in order, what is in its way, or <see langword="null"/> where it was taken in every file it is kept in;
    /// and what was met once every file was let go, where an entry is in the way of any (<see cref="Took.Beside"/>).
    /// </returns>
    private Took Take(
        Asking asking,
        int at,
        LockForcing force,
        HarnessLayout layout,
        Dictionary<MachineWideList<LockEntry>, IReadOnlyList<LockEntry>> standing,
        Dictionary<MachineWideList<LockEntry>, IReadOnlyList<LockEntry>> takenIn)
    {
        var files = asking.Files;
        var wanted = asking.Wanted;
        var file = files[at];
        var takenFurther = false;
        var forced = force.Asked == LockForce.Given ? new Standing(asking.Reading, wanted.Select(one => one.Entry)) : null;
        var placesRecord = wanted.Any(one => ReferenceEquals(one.Placed?.File, file));

        // A place the record of the copy's place holds is never forced away by a take of another lock: --force-lock frees a lock its
        // holder left, never a removal under way.
        bool Forced(LockEntry existing)
            => force.Takes(existing) && !(placesRecord && !OnAnotherMachine(existing)) && forced!.FirstInTheWay(existing) is not null;

        try
        {
            return file.Update<Took>((entries, afterwards) =>
            {
                standing[file] = Live(entries, entry => WayOutOf(force.Asked, KeptFor(layout, entry)), forced is null ? null : Forced, afterwards);

                IReadOnlyList<Holding?> holders;

                if (at + 1 < files.Count)
                {
                    holders = Take(asking, at + 1, force, layout, standing, takenIn).Holders;
                    takenFurther = holders.Any(holder => holder is null);
                }
                else
                {
                    holders = Decide(wanted, new Weighing(asking.Reading, standing));
                }

                IReadOnlyList<LockEntry> taken = [.. wanted.Where((one, index) => holders[index] is null && one.Files.Contains(file)).Select(one => one.Entry)];

                takenIn[file] = taken;

                return (taken.Count == 0 ? null : [.. standing[file], .. taken], new Took(holders));
            },
            giveBack: _ => GiveBackTaken(files.Skip(at), takenIn),
            beside: static (took, met) => took.Beside(met));
        }
        catch (HarnessException ex) when (takenFurther)
        {
            // This file could not be written after the ones inside its change took entries: they give them back, so no file
            // is left holding what this run was never told it took - a claim that leaves said beside why the take failed, never
            // in its place.
            ExceptionDispatchInfo.Throw(EachPart.Met(ex, () => GiveBackTaken(files.Skip(at + 1), takenIn))!);
            throw;
        }
    }

    /// <summary>
    /// Gives back, from each of <paramref name="files"/>, what a change of it took (<paramref name="takenIn"/>), and only that;
    /// where one cannot be changed just then, that is said of each entry it took there, and of no other. Each file once,
    /// however many changes ask: its account is taken out of <paramref name="takenIn"/> as it is given back, so a change
    /// inside another's that gave its file back already, and the outermost change giving back every file after it - a
    /// line of the inner one that could not be said, a write of the outer that failed - never give it back, nor say it
    /// could not be released, twice. A claim one of the changes left is raised once every file is given back.
    /// </summary>
    private void GiveBackTaken(IEnumerable<MachineWideList<LockEntry>> files, Dictionary<MachineWideList<LockEntry>, IReadOnlyList<LockEntry>> takenIn)
        => EachPart.Done(files.Select(file => (Action)(() =>
        {
            if (takenIn.Remove(file, out var taken) && taken.Count > 0)
            {
                var ours = taken.ToHashSet(OwnEntries.Instance);

                file.GiveBack(ours.Contains, Unreleased(file, taken));
            }
        })));

    /// <summary>
    /// What holds each of <paramref name="wanted"/>, decided in order by the lock's one rule of what is in the way of an entry
    /// asked (<see cref="Weighing"/>), then from what was taken before it here: the first in its way, or <see langword="null"/>
    /// where none is and it is taken. Every tree the weighing of any of them compares is told before any is weighed, so one that
    /// cannot be told is met wherever it is in the way, never passed over for a holder found before it.
    /// </summary>
    private static Holding?[] Decide(IReadOnlyList<Wanted> wanted, Weighing weighing)
    {
        foreach (var one in wanted)
        {
            weighing.Told(one);
        }

        var taken = new Standing(weighing.Reading, []);
        var holders = new Holding?[wanted.Count];

        for (var at = 0; at < wanted.Count; at++)
        {
            var entry = wanted[at].Entry;

            holders[at] = weighing.InTheWayOf(wanted[at]).FirstOrDefault()
                ?? (taken.FirstInTheWay(entry) is { } before ? new Holding(before, In: null, At: 0, Placed: null) : null);

            if (holders[at] is null)
            {
                taken.Add(entry);
            }
        }

        return holders;
    }

    /// <summary>
    /// Every live entry in the way of any of <paramref name="requests"/>, without taking anything: all of them, each
    /// once, in the file's order, each with the requests it is in the way of - so whoever asks for several things at once
    /// tells what each entry holds by the lock's own rule, from the one reading. The lock file is only read, and nothing
    /// is reclaimed and nothing written: a holder whose process has ended is passed over and stays. Each read of the answer
    /// is a step of the work (<see cref="Work.Looked"/>).
    /// </summary>
    /// <param name="layout">The repository, whose main checkout holds the lock file.</param>
    /// <param name="requests">What would be taken: nothing is, so nothing is forced, and a holder is said as to a command with no <c>--force-lock</c>.</param>
    /// <exception cref="HarnessException">
    /// The lock file could not be read, a file failure the harness met (<see cref="HarnessExit.FileFailed"/>), or does not
    /// read as this build's, a damaged lock refused (<see cref="HarnessExit.Refused"/>) - another process's update of it is
    /// waited for as long as that process holds it (<see cref="MachineWideFile.Window"/>); where a tree on this machine
    /// leads cannot be told (<see cref="Key"/>); or where the lock is a copy's whose place's record cannot be named - it has
    /// nowhere to be kept, or the copy's way cannot be told - refused (<see cref="HarnessExit.Refused"/>) or in the code of
    /// what the walk met, as <see cref="PlaceOf"/> says it (<see cref="RemovalsRead"/>) - each raised as it came, as
    /// <see cref="Holders(IReadOnlyList{ValueTuple{HarnessLayout, IReadOnlyList{LockRequest}}})"/> answers it.
    /// </exception>
    /// <exception cref="UntoldPathException">
    /// Where a link on the way to a copy's marker (<see cref="RemovalsRead"/>), or to a tree (<see cref="Key"/>), cannot be told
    /// past a place.
    /// </exception>
    public IReadOnlyList<LockInTheWay> Holders(HarnessLayout layout, IReadOnlyList<LockRequest> requests)
    {
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(requests);

        var held = Holders([(layout, requests)])[0];

        if (held.Untold is { } untold)
        {
            ExceptionDispatchInfo.Throw(untold);
        }

        return held.InTheWay;
    }

    /// <summary>
    /// Every live entry in the way of any of the requests of each of <paramref name="locks"/>, as
    /// <see cref="Holders(HarnessLayout, IReadOnlyList{LockRequest})"/> says them, all from one reading of every file they read
    /// (<see cref="ReadEach"/>) - a record several of them share read once, never once for each - each lock answered by the take's
    /// own rule (<see cref="Weighing"/>): an entry is judged only against the requests kept in the file it stands in, on its own
    /// host, so an entry of a shared record is never keyed for a request that never reads that record, and a removal standing in
    /// the record of a copy's place is said with its tree as this system spells it. What kept a lock from being told - a lock
    /// file that does not read, a tree of its entries that cannot be keyed, the record of its place that has nowhere to be kept -
    /// is that lock's answer alone; the others are told all the same. A lock asked nothing is answered with nothing, unread.
    /// </summary>
    /// <param name="locks">Each lock, by the layout whose lock file it is, with what would be taken of it.</param>
    /// <returns>What each came to, in the order asked.</returns>
    internal IReadOnlyList<LockHolders> Holders(IReadOnlyList<(HarnessLayout Layout, IReadOnlyList<LockRequest> Requests)> locks)
    {
        ArgumentNullException.ThrowIfNull(locks);

        var asking = AskingOf(locks);

        return ReadEach(asking, read =>
        {
            var weighing = new Weighing(asking.Reading, read.Standing);

            return (IReadOnlyList<LockHolders>)[.. locks.Select((_, at) => HoldersOf(asking, read, weighing, at))];
        });
    }

    /// <summary>
    /// Every entry in the way of any wanted of the lock at <paramref name="lockAt"/>, each once, the entries of the files they are
    /// kept in first, in the order those are read and each file's own, then the removals standing in the record of their place -
    /// each with the requests it is in the way of, in the order asked; or what kept that lock from being told.
    /// </summary>
    private LockHolders HoldersOf(Asking asking, FilesRead read, Weighing weighing, int lockAt)
    {
        if (read.Untold(lockAt) is { } untold)
        {
            return new LockHolders([], untold);
        }

        var wanted = asking.Of(lockAt);

        try
        {
            foreach (var one in wanted)
            {
                weighing.Told(one);
            }

            // Each entry met once, at the first place it stands in the order of the reading, with every wanted it is in the way
            // of: one written in two files is one.
            var met = new Dictionary<LockEntry, (Holding First, List<int> Of)>();

            for (var at = 0; at < wanted.Count; at++)
            {
                foreach (var holding in weighing.InTheWayOf(wanted[at]))
                {
                    if (!met.TryGetValue(holding.Entry, out var seen))
                    {
                        met[holding.Entry] = seen = (holding, []);
                    }
                    else if (asking.Order(holding).CompareTo(asking.Order(seen.First)) < 0)
                    {
                        met[holding.Entry] = seen = (holding, seen.Of);
                    }

                    if (seen.Of.Count == 0 || seen.Of[^1] != at)
                    {
                        seen.Of.Add(at);
                    }
                }
            }

            // Answered as a list each read of which is a step of the work (Work.Looked), so whoever searches it for each of
            // something else counts that search as the work it is.
            return new LockHolders(
                Work.Looked(
                [
                    .. met.Values
                        .OrderBy(one => asking.Order(one.First))
                        .Select(one => new LockInTheWay(
                            Named(asking.Locks[lockAt], one.First.Entry, one.First.Placed?.Places),
                            [.. one.Of.Select(at => wanted[at].Request)])
                        {
                            PlacedIn = one.First.Placed?.File,
                        }),
                ]),
                null);
        }
        catch (Exception ex) when (KnownCauses.UnplacedOrPlace(ex))
        {
            return new LockHolders([], ex);
        }
    }

    /// <summary>
    /// The removals standing in a record of the places of hosts' copies that hold off a take of a copy's own lock: each of this
    /// machine's that takes its tree to remove it (<see cref="Removes"/>), and nothing else - a sync's write there holds nothing
    /// such a take asks. The one rule of it, for the take and every question of who holds, through their one weighing (<see cref="Weighing"/>).
    /// </summary>
    /// <param name="entries">What stands in that record.</param>
    private static IEnumerable<LockEntry> RemovalsStanding(IEnumerable<LockEntry> entries)
        => entries.Where(existing => !OnAnotherMachine(existing) && Removes(existing));

    /// <summary>
    /// Whether what a take of the lock (<see cref="TryAcquireEachAsync"/>), or a question of who holds it (<see cref="Holders(HarnessLayout, IReadOnlyList{LockRequest})"/>),
    /// raised is a lock file this lock could not read, or not as this build's JSON - each part of it where several were raised
    /// together (<see cref="KnownCauses.EachIs"/>), the file kept beside one that tells the systems of its holders among them:
    /// told by the one reader of such a file (<see cref="MachineWideFile.Unread"/>), never by the code or the words, which a lock
    /// file that could not be written, a claim on it that could not be made or was left, and a tree of its entries that could
    /// not be keyed (<see cref="Key"/>) share. The one rule by which whoever reads who holds tells a lock that does not read
    /// from every other failure: a take raises every other as it came, in its own words, while a reader of who holds - a dry
    /// run's (<see cref="TreeHolders.Read"/>), a worktree's deletion asking its own lock - answers it as what kept who holds from
    /// being told (<see cref="TreeHeld.Failed"/>), never raises it, as it answers a lock that does not read. A test of the
    /// exception alone, nothing on the disk.
    /// </summary>
    /// <param name="raised">What the take or the question raised.</param>
    public static bool Unread(Exception raised)
    {
        ArgumentNullException.ThrowIfNull(raised);

        return KnownCauses.EachIs(raised, MachineWideFile.Unread);
    }

    /// <summary>
    /// Which run holds each of <paramref name="requests"/>, said as <see cref="HeldBy"/> says it, or <see langword="null"/>
    /// where none does - all of them from the one reading of every lock file they are kept in (<see cref="AskEach"/>),
    /// however many are asked: the first entry standing in the way of each. Nothing is taken, reclaimed or written.
    /// </summary>
    /// <param name="layout">The repository, whose main checkout holds the lock file.</param>
    /// <param name="requests">What would be taken: nothing is, so nothing is forced, and a holder is said as to a command with no <c>--force-lock</c>.</param>
    /// <returns>Which run holds each, in the order asked.</returns>
    /// <exception cref="HarnessException">
    /// What kept the first of them that could not be told from being told, raised as it came (<see cref="LockHeldBy.SaidOrRaised"/>):
    /// a lock file that could not be read (<see cref="HarnessExit.FileFailed"/>) or does not read as this build's
    /// (<see cref="HarnessExit.Refused"/>); a tree on this machine whose way cannot be told (<see cref="Key"/>); or the record of
    /// a copy's place that cannot be named, as <see cref="PlaceOf"/> says it (<see cref="RemovalsRead"/>).
    /// </exception>
    /// <exception cref="UntoldPathException">
    /// Where a link on the way to a copy's marker (<see cref="RemovalsRead"/>), or to a tree (<see cref="Key"/>), cannot be told
    /// past a place.
    /// </exception>
    public IReadOnlyList<string?> HeldByEach(HarnessLayout layout, IReadOnlyList<LockRequest> requests)
    {
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(requests);

        return [.. AskEach([.. requests.Select(request => new LockAsked(layout, request))]).Select(answer => answer.SaidOrRaised())];
    }

    /// <summary>
    /// Which run holds what each of <paramref name="asked"/> asks of the lock it names - several locks at once: a repository's,
    /// and the own lock of each copy kept in one, say - without taking any. Every file any of them reads is read once, each inside
    /// the change of the one before it, in the one order every change and every question takes them in (<see cref="InOrder"/>):
    /// the records of holds first, then each lock's own - so no question is ever asked inside the window of
    /// another, which a take, taking records first, would wait on for ever, and a record many copies are read with is read once,
    /// never once for each. Where none is held and every one was told, <paramref name="whileFree"/> is done inside them all, so no
    /// run of this system can take any of them in between: each asked while those asked with it are held off every run. Each is
    /// answered by the take's own rule (<see cref="Weighing"/>), said as <see cref="HeldBy"/> says it; what kept one from being
    /// told - a lock file that does not read, a tree of its entries that cannot be keyed, the record of its place that has nowhere
    /// to be kept, a place the walk could not see past - is that one's answer alone, the others asked all the same. Nothing is
    /// taken, reclaimed or written.
    /// </summary>
    /// <param name="asked">Each question, of the lock its layout names: nothing is taken, so nothing is forced, and a holder is said as to a command with no <c>--force-lock</c>.</param>
    /// <param name="whileFree">
    /// Done where none is held and every one was told, under every file read, as <see cref="HeldBy"/> does it; what it raises is
    /// raised as it came, never any question's answer.
    /// </param>
    /// <returns>What each came to, in the order asked.</returns>
    public IReadOnlyList<LockHeldBy> AskEach(IReadOnlyList<LockAsked> asked, Action? whileFree = null)
        => AskEachInside(asked, answers =>
        {
            if (answers.All(answer => answer is { Holder: null, Untold: null }))
            {
                whileFree?.Invoke();
            }
        });

    /// <summary>
    /// <see cref="AskEach"/>, with <paramref name="inside"/> done inside every file read, whatever each question came to: for
    /// whoever does something for each that is free - moves each copy no run holds out of a run's way - in one window over them
    /// all, so what they are read with is read once however many they are, never in a window of its own for each.
    /// </summary>
    /// <param name="asked">Each question, as <see cref="AskEach"/> takes it.</param>
    /// <param name="inside">Handed what each came to, in the order asked, while no run of this system can take any of them; what it raises is raised as it came.</param>
    /// <returns>What each came to, in the order asked.</returns>
    public IReadOnlyList<LockHeldBy> AskEachInside(IReadOnlyList<LockAsked> asked, Action<IReadOnlyList<LockHeldBy>> inside)
    {
        ArgumentNullException.ThrowIfNull(asked);
        ArgumentNullException.ThrowIfNull(inside);

        var asking = AskingOf([.. asked.Select(one => (one.Lock, (IReadOnlyList<LockRequest>)[one.Request]))]);

        return ReadEach(asking, read =>
        {
            var weighing = new Weighing(asking.Reading, read.Standing);
            IReadOnlyList<LockHeldBy> answers = [.. asked.Select((_, at) => HeldOf(asking, read, weighing, at))];

            inside(answers);
            return answers;
        });
    }

    /// <summary>What the one wanted of the lock at <paramref name="lockAt"/> came to: the first in its way, said, or nothing, or what kept it from being told.</summary>
    private LockHeldBy HeldOf(Asking asking, FilesRead read, Weighing weighing, int lockAt)
    {
        if (read.Untold(lockAt) is { } untold)
        {
            return new LockHeldBy(null, null, untold);
        }

        var layout = asking.Locks[lockAt];
        var wanted = asking.Of(lockAt)[0];

        try
        {
            weighing.Told(wanted);

            return weighing.InTheWayOf(wanted).FirstOrDefault() is { } holder
                ? new LockHeldBy(HeldSaid(layout, wanted.Entry, holder.Entry, AskedWayOutOf(layout, holder.Entry, holder.PlacedIn)), Named(layout, holder.Entry, holder.Placed?.Places), null)
                : new LockHeldBy(null, null, null);
        }
        catch (Exception ex) when (KnownCauses.UnplacedOrPlace(ex))
        {
            return new LockHeldBy(null, null, ex);
        }
    }

    /// <summary>
    /// Reads every file of <paramref name="asking"/>, each inside the change of the one before it in the reading's one order, and
    /// answers <paramref name="inside"/> inside the last, from what stands in each - the one window every question of who holds is
    /// asked in. A file that could not be read - its own failure, met before its window opened - is what kept each lock reading it
    /// from being told, and the files after it are read all the same; a file only locks already untold read is not read at all.
    /// What the work inside raises is raised as it came.
    /// </summary>
    private T ReadEach<T>(Asking asking, Func<FilesRead, T> inside)
    {
        var read = new FilesRead(asking);

        return From(0);

        T From(int at)
        {
            if (at == asking.Files.Count)
            {
                return inside(read);
            }

            var file = asking.Files[at];

            if (!read.Asks(file))
            {
                return From(at + 1);
            }

            if (asking.Unplaced.TryGetValue(file, out var why))
            {
                read.Unread(file, why);

                return From(at + 1);
            }

            var entered = false;

            try
            {
                return file.Ask(entries =>
                {
                    entered = true;
                    read.Standing[file] = Live(entries, _ => WayOut.ForceLock, forced: null, afterwards: null);

                    return From(at + 1);
                });
            }
            catch (Exception ex) when (!entered && KnownCauses.UnplacedOrPlace(ex))
            {
                // This file's own failure: what kept every lock reading it from being told. What was raised inside its window -
                // a later file's question, the work done while free - is raised as it came.
                read.Unread(file, ex);

                return From(at + 1);
            }
        }
    }

    /// <summary>
    /// What one reading of the files of an asking (<see cref="ReadEach"/>) has read so far: what stands in each file read, and,
    /// for each lock, what kept it from being told - before any file was read, or a file it reads that could not be.
    /// </summary>
    private sealed class FilesRead
    {
        private readonly Exception?[] _untold;

        /// <summary>The locks that read each file, each once, in the order asked.</summary>
        private readonly Dictionary<MachineWideList<LockEntry>, List<int>> _locksOf = [];

        public FilesRead(Asking asking)
        {
            _untold = [.. asking.Untold];

            foreach (var one in asking.Wanted)
            {
                foreach (var file in one.Reads)
                {
                    if (!_locksOf.TryGetValue(file, out var locks))
                    {
                        _locksOf[file] = locks = [];
                    }

                    if (locks.Count == 0 || locks[^1] != one.Lock)
                    {
                        locks.Add(one.Lock);
                    }
                }
            }
        }

        /// <summary>What stands in each file read, live.</summary>
        public Dictionary<MachineWideList<LockEntry>, IReadOnlyList<LockEntry>> Standing { get; } = [];

        /// <summary>Whether a lock not yet untold reads <paramref name="file"/>.</summary>
        public bool Asks(MachineWideList<LockEntry> file) => _locksOf[file].Any(lockAt => _untold[lockAt] is null);

        /// <summary><paramref name="file"/> could not be read, for <paramref name="why"/>: the first thing that keeps each lock reading it from being told.</summary>
        public void Unread(MachineWideList<LockEntry> file, Exception why)
        {
            foreach (var lockAt in _locksOf[file])
            {
                _untold[lockAt] ??= why;
            }
        }

        /// <summary>What kept the lock at <paramref name="lockAt"/> from being told; null where nothing did.</summary>
        public Exception? Untold(int lockAt) => _untold[lockAt];
    }

    /// <summary>
    /// The one rule of what is in the way of an entry asked, from one reading of the lock files (<paramref name="standing"/>), for
    /// the take (<see cref="Decide"/>) and every question of who holds - the first in the way of each (<see cref="AskEach"/>) and
    /// every one in the way of any (<see cref="Holders(IReadOnlyList{ValueTuple{HarnessLayout, IReadOnlyList{LockRequest}}})"/>) -
    /// so no question answers other than the take: every live entry standing in each file the entry is kept in, in the order it
    /// is kept in, each judged only where it is on the asked entry's own host - an entry on another, or one of a file the asked is
    /// not kept in, is in the way of nothing asked, and its tree is never told; then each removal standing in the record of its
    /// place, read for its removals alone (<see cref="RemovalsStanding"/>) - a sync's write standing there holds nothing a take
    /// of a copy's own lock asks, so a tree of one that cannot be walked is never met. Each file indexed once, however many ask of
    /// it, through an index of what stands (<see cref="Standing"/>), so the work is linear in the entries and what is asked.
    /// </summary>
    private sealed class Weighing(Reading reading, IReadOnlyDictionary<MachineWideList<LockEntry>, IReadOnlyList<LockEntry>> standing)
    {
        private readonly Dictionary<MachineWideList<LockEntry>, Standing> _kept = [];
        private readonly Dictionary<MachineWideList<LockEntry>, Standing> _removals = [];

        /// <summary>The reading every tree is told by.</summary>
        public Reading Reading { get; } = reading;

        /// <summary>
        /// Tells every tree the weighing of <paramref name="wanted"/> compares - each entry on its host of each file it is kept
        /// in, and each removal standing in the record of its place - before any is weighed.
        /// </summary>
        public void Told(Wanted wanted)
        {
            foreach (var file in wanted.Files)
            {
                Kept(file).Told(wanted.Entry.Host);
            }

            if (wanted.Placed is { } placed)
            {
                Removals(placed.File).Told(placed.As.Host);
            }
        }

        /// <summary>Every entry in the way of <paramref name="wanted"/>, in the order the rule weighs them.</summary>
        public IEnumerable<Holding> InTheWayOf(Wanted wanted)
        {
            foreach (var file in wanted.Files)
            {
                foreach (var (at, entry) in Kept(file).InTheWay(wanted.Entry))
                {
                    yield return new Holding(entry, file, at, Placed: null);
                }
            }

            if (wanted.Placed is { } placed)
            {
                foreach (var (at, entry) in Removals(placed.File).InTheWay(placed.As))
                {
                    yield return new Holding(entry, placed.File, at, placed);
                }
            }
        }

        private Standing Kept(MachineWideList<LockEntry> file)
        {
            if (!_kept.TryGetValue(file, out var index))
            {
                _kept[file] = index = new Standing(Reading, standing[file]);
            }

            return index;
        }

        private Standing Removals(MachineWideList<LockEntry> file)
        {
            if (!_removals.TryGetValue(file, out var index))
            {
                _removals[file] = index = new Standing(Reading, RemovalsStanding(standing[file]));
            }

            return index;
        }
    }

    /// <summary>
    /// Which run holds what <paramref name="request"/> asks for, without taking it; and, where no run does,
    /// <paramref name="whileFree"/>, done before any run can take it. The lock file is only read.
    /// </summary>
    /// <param name="layout">The repository, whose main checkout holds the lock file.</param>
    /// <param name="request">What would be taken: nothing is, so nothing is forced, and a holder is said as to a command with no <c>--force-lock</c>.</param>
    /// <param name="whileFree">
    /// What to do while nothing holds it - rename a build directory out of a build's way, say - under the
    /// same machine-wide mutex a run of this system takes the lock under, so no run of this system can take it in
    /// between. Synchronous, as everything under that mutex is.
    /// </param>
    /// <returns>Which run holds it, said as a refusal says it, or <see langword="null"/> where none does.</returns>
    /// <remarks>
    /// For work that must write nothing before it can free anything: removing a build directory from a disk
    /// that is full. A lock taken writes the lock file, so such work is kept from a run's way by holding the
    /// mutex a run needs to take the lock, for as long as a rename takes; never the claim both systems take a change
    /// under, which is a file made (<see cref="MachineWideList{TEntry}.Ask"/>). An entry of a run that has ended is
    /// passed over and left: taking it back would write the file.
    /// </remarks>
    /// <exception cref="HarnessException">
    /// The lock file could not be read, a file failure the harness met (<see cref="HarnessExit.FileFailed"/>), or does not
    /// read as this build's, a damaged lock refused (<see cref="HarnessExit.Refused"/>) - another process's update of it is
    /// waited for as long as that process holds it (<see cref="MachineWideFile.Window"/>) - or where a tree on this machine
    /// leads cannot be told (<see cref="Key"/>): the one asked, or that of any live entry on its host, each keyed before any is
    /// weighed, as its take keys them, whichever entry holds it; or where the lock is a copy's whose place's record cannot be
    /// named, as <see cref="PlaceOf"/> says it (<see cref="RemovalsRead"/>).
    /// </exception>
    /// <exception cref="UntoldPathException">
    /// Where a link on the way to a copy's marker (<see cref="RemovalsRead"/>), or to a tree (<see cref="Key"/>), cannot be told
    /// past a place.
    /// </exception>
    public string? HeldBy(HarnessLayout layout, LockRequest request, Action? whileFree = null) => HolderOf(layout, request, whileFree)?.Said;

    /// <summary>
    /// Which run holds what <paramref name="request"/> asks for, said as <see cref="HeldBy"/> says it, with its entry; or
    /// <see langword="null"/> where none does - <paramref name="whileFree"/> done then, as <see cref="HeldBy"/> does it.
    /// </summary>
    /// <exception cref="HarnessException">As <see cref="HeldBy"/> says.</exception>
    private (string Said, LockEntry Holder)? HolderOf(HarnessLayout layout, LockRequest request, Action? whileFree = null)
    {
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(request);

        var answer = AskEach([new LockAsked(layout, request)], whileFree)[0];

        return answer.SaidOrRaised() is { } said ? (said, answer.Holder!) : null;
    }

    /// <summary>
    /// Which run holds what <paramref name="request"/> asks for, said as <see cref="HeldBy"/> says it, with its entry; or why
    /// that cannot be told; or neither, where none does. Only read. Why is what the one reader of who holds tells it by
    /// (<see cref="TreeHolders.Read"/>): a lock file that does not read (<see cref="Unread"/>), or anything else the reading met
    /// that a place or a failure no place made comes to (<see cref="KnownCauses.UnplacedOrPlace"/>); a stop or a defect is
    /// raised. The one rule of what "cannot be told" is when who holds a tree is asked alone - by a take the disk had no
    /// room to record (<see cref="TakenOrAskedAsync"/>) and by a worktree's deletion of its own lock - each saying it in its
    /// own words.
    /// </summary>
    /// <param name="layout">The repository, whose main checkout holds the lock file.</param>
    /// <param name="request">What is asked of.</param>
    internal HolderAsked AskHolder(HarnessLayout layout, LockRequest request) => AskHolder(layout, () => request);

    /// <summary>
    /// <see cref="AskHolder(HarnessLayout, LockRequest)"/> of a request still to be made: one whose tree cannot be keyed
    /// (<see cref="LocalTreesWhole"/>) is a holder that cannot be told, answered as any other, never raised.
    /// </summary>
    /// <param name="layout">The repository whose lock is asked.</param>
    /// <param name="request">Makes the request.</param>
    internal HolderAsked AskHolder(HarnessLayout layout, Func<LockRequest> request)
    {
        try
        {
            return HolderOf(layout, request()) is { } held ? new(held.Said, held.Holder, null) : default;
        }
        catch (Exception untold) when (untold is HarnessException unread && KnownCauses.Answerable(unread) && Unread(unread) || KnownCauses.UnplacedOrPlace(untold))
        {
            return new HolderAsked(null, null, untold);
        }
    }

    /// <summary>
    /// Takes what <paramref name="request"/> asks for, as a command with no <c>--force-lock</c> takes it
    /// (<see cref="TryAcquireAsync(HarnessLayout, LockRequest, CancellationToken)"/>); or, where the disk had no room to record
    /// the hold (<see cref="FileHolds.NoRoom"/>), asks who holds it instead, writing nothing (<see cref="HeldBy"/>): held, it is
    /// answered as held, as ever; held by nothing, the asking command is warned in <paramref name="unheld"/>'s words and it is
    /// answered unrecorded (<see cref="LoneLockAttempt.Unrecorded"/>) - no hold and no holder - for the work to go on unheld,
    /// as a full disk is no reason to keep what frees it, nor what writes nothing a hold keeps; and where who holds it cannot
    /// be told then, that is answered (<see cref="LoneLockAttempt.Untold"/>). The one owner of the rule, for a worktree's
    /// deletion's take of its own lock, a removal's hold of the places in its tree and a sync's write's hold of a copy's place.
    /// </summary>
    /// <param name="layout">The repository, whose main checkout holds the lock file.</param>
    /// <param name="request">What to take.</param>
    /// <param name="unheld">The warning, given what the disk said as a sentence.</param>
    /// <param name="cancellationToken">Stops the attempt.</param>
    /// <exception cref="HarnessException">As <see cref="TryAcquireAsync(HarnessLayout, LockRequest, CancellationToken)"/> says, but for want of room.</exception>
    public async Task<LoneLockAttempt> TakenOrAskedAsync(HarnessLayout layout, LockRequest request, Func<string, string> unheld, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(unheld);

        try
        {
            return await TryAcquireAsync(layout, request, cancellationToken).ConfigureAwait(false);
        }
        catch (HarnessException unwritten) when (KnownCauses.Answerable(unwritten) && FileHolds.NoRoom(unwritten))
        {
            var holder = AskHolder(layout, request);

            if (holder.Untold is { } untold)
            {
                return new LoneLockAttempt(new LockAttempt(null, null), null) { Untold = untold };
            }

            if (holder.Said is { } said)
            {
                return new LoneLockAttempt(new LockAttempt(null, said, holder.Holder), null);
            }

            SayUnheld(request.Command, unheld(ReportText.Sentence(unwritten.Message)));
            return new LoneLockAttempt(new LockAttempt(null, null), null) { Unrecorded = unwritten };
        }
    }

    /// <summary>
    /// Warns <paramref name="command"/> that what it takes goes on without its hold, in <paramref name="said"/>'s words: the one
    /// voice of a hold gone without - where the disk has no room to record it (<see cref="TakenOrAskedAsync"/>), and where a
    /// removal's hold of its tree could not be taken and nothing keeps the tree - no host copy found in it, or forced.
    /// </summary>
    /// <param name="command">The command that goes on unheld.</param>
    /// <param name="said">What is said of it, whole.</param>
    internal void SayUnheld(string command, string said) => _output.Warn(command, said);

    /// <summary>
    /// Takes what <paramref name="request"/> asks for of the place of a copy a host keeps on this machine - a sync's write into
    /// it, or a removal of it - or says which holds it: kept in the record of the system whose files the copy lies on, spelt as
    /// that system spells it (<see cref="PlaceOf"/>), under that record's mutex and the claim both systems honour, never in a
    /// lock file inside the copy, so taking it writes nothing in the copy and follows no link in it. A run in the copy holds it
    /// in the copy's own lock still (<see cref="HeldBy"/>). Where the disk has no room to record the hold, who holds the place is
    /// asked instead, and held by nothing, what takes it goes on unheld, warned in <paramref name="unheld"/>'s words
    /// (<see cref="TakenOrAskedAsync"/>). What holds it is answered with its tree as this system spells it.
    /// </summary>
    /// <param name="request">What to take: the copy taken whole, under the command of what takes it, as this system spells it.</param>
    /// <param name="unheld">The warning where it goes on unheld, given what the disk said as a sentence.</param>
    /// <param name="cancellationToken">Stops the attempt.</param>
    /// <exception cref="HarnessException">As <see cref="TakenOrAskedAsync"/> and <see cref="PlaceOf"/> say.</exception>
    public async Task<LoneLockAttempt> TryHoldPlaceAsync(LockRequest request, Func<string, string> unheld, CancellationToken cancellationToken = default)
    {
        if (Asks is { } asks)
        {
            await asks(request.Tree, cancellationToken).ConfigureAwait(false);
        }

        var question = PlaceAsked(request);
        var layout = question.Lock;
        var took = await TakenOrAskedAsync(layout, question.Request, unheld, cancellationToken).ConfigureAwait(false);

        return took.Asked.Holder is { } holder
            ? new LoneLockAttempt(took.Asked with { Holder = Named(layout, holder, _placeRecords[layout]) }, took.Met)
            {
                Untold = took.Untold,
                Unrecorded = took.Unrecorded,
                Question = question,
            }
            : took;
    }

    /// <summary>
    /// Which holds the place of a copy a host keeps on this machine that <paramref name="request"/> asks for
    /// (<see cref="TryHoldPlaceAsync"/>) - a sync's write into it, or a removal of it; or <see langword="null"/> where none
    /// does. Only read.
    /// </summary>
    /// <param name="request">What would be taken, as this system spells it: nothing is.</param>
    /// <exception cref="HarnessException">As <see cref="HeldBy"/> and <see cref="PlaceOf"/> say.</exception>
    public string? PlaceHeldBy(LockRequest request)
    {
        var asked = PlaceAsked(request);

        return HeldBy(asked.Lock, asked.Request);
    }

    /// <summary>
    /// Which holds the place of each copy a host keeps on this machine that <paramref name="requests"/> ask for, said as
    /// <see cref="PlaceHeldBy"/> says it, or <see langword="null"/> where none does - all of them from one reading of each record
    /// they are held in (<see cref="HeldByEach"/>), however many are asked - each with the question it answered. Only read.
    /// </summary>
    /// <param name="requests">What would be taken, as this system spells it: nothing is.</param>
    /// <exception cref="HarnessException">As <see cref="HeldBy"/> and <see cref="PlaceOf"/> say.</exception>
    public IReadOnlyList<PlaceHeld?> PlacesHeldBy(IReadOnlyList<LockRequest> requests)
    {
        ArgumentNullException.ThrowIfNull(requests);

        var said = new PlaceHeld?[requests.Count];

        foreach (var record in requests.Select((request, at) => (Asked: PlaceAsked(request), At: at)).GroupBy(one => one.Asked.Lock))
        {
            var each = HeldByEach(record.Key, [.. record.Select(one => one.Asked.Request)]);
            var index = 0;

            foreach (var one in record)
            {
                said[one.At] = each[index++] is { } holder ? new PlaceHeld(holder, one.Asked) : null;
            }
        }

        return said;
    }

    /// <summary>
    /// What a hold on the place <paramref name="request"/> asks for is taken, read and given back by, and asked after: the
    /// layout of the record it is held in (<see cref="PlacesIn"/>), and the request as that record spells it. What a line
    /// naming a copy whose place is held carries, so its holder is named from the same
    /// record (<see cref="Holders(HarnessLayout, IReadOnlyList{LockRequest})"/>).
    /// </summary>
    /// <param name="request">What is asked, as this system spells it.</param>
    /// <exception cref="HarnessException">As <see cref="PlaceOf"/> says.</exception>
    public LockAsked PlaceAsked(LockRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var places = PlaceOf(request.Tree);
        var there = Placing(request.Tree, places.There);
        var layout = PlacesIn(places);

        _placesAsked[(layout, there)] = request.Tree;
        return new(layout, request with { Tree = there });
    }

    /// <summary>
    /// The record the place of a copy a host keeps on this machine at <paramref name="tree"/> is held in, and how it spells
    /// it (<see cref="PlaceRecord"/>).
    /// </summary>
    /// <exception cref="HarnessException">As <see cref="Placing"/> says.</exception>
    private PlaceRecord PlaceOf(string tree) => Placing(tree, _places);

    /// <summary>
    /// What <paramref name="told"/> tells of the place of a copy at <paramref name="tree"/> - the record it is held in, or how that
    /// record spells it - the one saying of what stops either, since telling both follows the copy's way.
    /// </summary>
    /// <exception cref="HarnessException">
    /// The record has nowhere to be kept, said with why: refused (<see cref="HarnessExit.Refused"/>), naming the copy, with nothing
    /// changed - a hold kept anywhere else would not hold off the other system's. Or which system's files the copy lies on
    /// could not be told, its way not walked: said naming the copy, with nothing changed, in the code of what the walk met -
    /// a file failure the harness met (<see cref="HarnessExit.FileFailed"/>); a way that leads nowhere, refused; or a place it
    /// could not see past, refused and carried (<see cref="KnownCauses.InOtherWords"/>) - never held as it is spelt, which the
    /// other system's hold would not meet, nor let out as the bare failure, which no caller of a hold says.
    /// </exception>
    private static T Placing<T>(string tree, Func<string, T> told)
    {
        const string Unchanged = "Nothing was changed; it can be held, and asked of, once that record can be named.";

        try
        {
            return told(tree);
        }
        catch (DirectoryNotFoundException ex)
        {
            throw new HarnessException(
                HarnessExit.Refused,
                $"The place of '{tree}' is held in the record of the system whose files it lies on, and that record has nowhere to be kept: "
                + $"{ReportText.Sentence(ex.Message)} {Unchanged}",
                ex);
        }
        catch (Exception ex) when (ex is not HarnessException && KnownCauses.UnplacedOrPlace(ex))
        {
            string Words(string said)
                => $"The place of '{tree}' is held in the record of the system whose files it lies on, and which that is cannot be told: {said} {Unchanged}";

            throw KnownCauses.FileFailure(ex) ? KnownCauses.Unwalked(ex, HarnessExit.Refused, Words) : KnownCauses.InOtherWords(ex, Words);
        }
    }

    /// <summary>
    /// What every take, reading and giving back of a place held in <paramref name="places"/> names as its layout: no tree's, so
    /// its one file is that record (<see cref="File(HarnessLayout)"/>), and what it holds is said as this system spells it
    /// (<see cref="Said"/>).
    /// </summary>
    private HarnessLayout PlacesIn(PlaceRecord places)
    {
        var layout = new HarnessLayout(PlacesMark + places.Record, PlacesMark + places.Record);

        _placeRecords[layout] = places;
        return layout;
    }

    /// <summary>What the layout of a record of places begins with (<see cref="PlacesIn"/>), which no path does.</summary>
    private const string PlacesMark = "|places|";

    /// <summary>
    /// The record <paramref name="layout"/> names, where it is the layout of a record of places (<see cref="PlacesIn"/>): told
    /// by the layout alone, so every lock finds that record by a layout another made - a line's question asked after
    /// (<see cref="LockAsked"/>); null for a repository's.
    /// </summary>
    private static string? PlacesRecord(HarnessLayout layout)
        => layout.RepositoryRoot.StartsWith(PlacesMark, StringComparison.Ordinal) ? layout.RepositoryRoot[PlacesMark.Length..] : null;

    /// <summary>
    /// The requests <paramref name="command"/> makes to take each of <paramref name="trees"/> whole, on this machine:
    /// the one spelling of them, asked by every hold that takes a tree whole and by every reading of who holds one, so
    /// the two can never ask differently - each tree where it leads (<see cref="Key"/>), as git names a tree and as the
    /// builds before this one recorded an agent's trees, so a run of one of them asking for the tree as it spells it
    /// meets the hold.
    /// </summary>
    /// <param name="command">The command taking them.</param>
    /// <param name="runId">The run taking them.</param>
    /// <param name="trees">The trees, on this machine.</param>
    /// <exception cref="HarnessException">Where one of them leads cannot be told: refused (<see cref="Key"/>).</exception>
    public IReadOnlyList<LockRequest> LocalTreesWhole(string command, RunId runId, params string[] trees)
        => [.. trees.Select(tree => new LockRequest
        {
            Host = HostId.Local.ToString(),
            Tree = Key(HostId.Local.ToString(), tree),
            Scope = LockScope.TreeExclusive,
            RunId = runId,
            Command = command,
        })];

    /// <summary>
    /// The one spelling the lock tells <paramref name="tree"/> on <paramref name="host"/> from another by, whenever it is
    /// read - an entry's tree, kept as its run spelled it, and a request's alike: on this machine, the full path with every
    /// link and junction along it, and a drive letter that stands for another place, followed, as git spells a tree - so a worktree reached through a worktrees root that is a
    /// link to another disk, a copy reached through a slot that is one, and either as git names it, are one key, whichever
    /// build spelled which - and as spelled on any other host, whose links this machine cannot follow, and for a path that
    /// is not fully qualified.
    /// </summary>
    /// <param name="host">The host the tree is on, as the command line names it.</param>
    /// <param name="tree">The tree on that host.</param>
    /// <exception cref="HarnessException">
    /// Where a tree on this machine leads cannot be told - its links lead round to themselves, or it is no path the system
    /// takes: refused (<see cref="HarnessExit.Refused"/>), never keyed as spelled, which would miss a run holding it by another
    /// spelling; any other failure of the walk, in the code of a file failure the harness met (<see cref="HarnessExit.FileFailed"/>),
    /// the end of every run (<see cref="KnownCauses.InAFileEveryRunDecidesBy"/>): the lock keys every entry it reads so.
    /// A request is keyed before anything is written, so this build never records a tree that cannot be.
    /// </exception>
    /// <exception cref="UntoldPathException">
    /// Where the walk could not see past a place on the way - a link it could not read or follow among them, or a drive letter
    /// standing for a place it could not tell: let
    /// through as itself, naming the tree and the place, for its one owner to end the command refused - and nothing written,
    /// as above.
    /// </exception>
    public string Key(string host, string tree)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(host);
        ArgumentException.ThrowIfNullOrWhiteSpace(tree);

        if (!IsHere(host) || !Path.IsPathFullyQualified(tree))
        {
            return tree;
        }

        try
        {
            return _led(tree);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            // A tree that leads nowhere is what was asked, refused; any other failure of the walk is a file failure the
            // harness met, in that failure's code.
            string Words(string why) => $"The run lock keys '{tree}' by where it leads, and that cannot be told: {why} Until it can be, a run "
                + "holding it by another spelling cannot be told from none.";

            throw KnownCauses.Unwalked(ex, HarnessExit.Refused, Words, KnownCauses.InAFileEveryRunDecidesBy);
        }
    }

    /// <summary>Whether <paramref name="host"/>, as the command line names one, is this machine.</summary>
    private static bool IsHere(string host) => HostId.TryParse(host, out var on) && on.Kind == HostKind.Local;

    /// <summary>The entry <paramref name="request"/> would record, naming this process, its tree as the request spells it.</summary>
    private LockEntry Entry(LockRequest request)
        => new(
            request.Host,
            request.Tree,
            request.Scope,
            new LockHolder(
                _identity.CurrentMachine,
                _identity.CurrentId,
                request.RunId.Value,
                DateTimeOffset.UtcNow,
                request.Command,
                _identity.Current)
            {
                System = _identity.CurrentSystem,
            },
            request.Variant);

    /// <summary>Every entry currently recorded, live or not, each once: a hold written in two files (<see cref="KeptFor"/>) is one.</summary>
    /// <param name="layout">The repository whose main checkout holds the lock file.</param>
    public IReadOnlyList<LockEntry> Read(HarnessLayout layout)
    {
        ArgumentNullException.ThrowIfNull(layout);

        return [.. Files(layout).SelectMany(file => file.Read()).Distinct()];
    }

    /// <summary>
    /// Gives up this run's <paramref name="entries"/>, and only those - a lock is released by the run that took it: one that
    /// removed another's would hand two runs the same tree - out of every lock file each is written in (<see cref="KeptFor"/>),
    /// in one change of each file however many there are; where one cannot be changed just then, that is said of each it keeps.
    /// </summary>
    /// <param name="layout">The repository whose main checkout holds the lock file.</param>
    /// <param name="entries">The entries this run took.</param>
    /// <remarks>
    /// A lock that could not be given up is said, and never stands in for what the work it guarded came to, which is done.
    /// This run no longer counts it, so its own later legs are never refused by it; the entry names this process, and leaves
    /// the file with the next change this run makes to it, or is reclaimed as a dead holder's is once this run has ended. One
    /// given up whose change left the claim it was made under is released, and the claim left is raised.
    /// </remarks>
    /// <exception cref="HarnessException">
    /// The entries left every file, and the claim one was changed under could not be removed: raised, naming it, once every
    /// file is given back (<see cref="HarnessExit.FileFailed"/>).
    /// </exception>
    internal void GiveBack(HarnessLayout layout, IReadOnlyList<LockEntry> entries)
    {
        var kept = entries.SelectMany(entry => KeptFor(layout, entry).Select(file => (File: file, Entry: entry))).GroupBy(one => one.File);

        EachPart.Done(kept.Select(file => (Action)(() =>
        {
            var ours = file.Select(one => one.Entry).ToHashSet(OwnEntries.Instance);

            file.Key.GiveBack(ours.Contains, Unreleased(file.Key, [.. ours]));
        })));
    }

    /// <summary>
    /// Says that each of <paramref name="entries"/> could not be taken out of a lock file just then, and what becomes of it:
    /// on this system it leaves with this run's next change, or as a dead holder's once this run has ended; the other system
    /// of the machine, which cannot ask after this run, holds it standing until a run there given <c>--force-lock</c> takes
    /// it, or <paramref name="file"/> is removed once this run has ended - each way out a command there has (<see cref="WayOut"/>).
    /// </summary>
    private Action<HarnessException> Unreleased(MachineWideList<LockEntry> file, IReadOnlyList<LockEntry> entries)
        => ex =>
        {
            foreach (var entry in entries)
            {
                _output.Warn(
                    CommandName,
                    $"{Describe(entry)} could not be released: {ex.Message} This run no longer counts it; it leaves the lock file "
                    + "with the next change this run makes to it, or once this run has ended, as the next change any run of this system "
                    + "makes to it tells; a run of the other system of this machine, which cannot ask after this one, sees it held until "
                    + $"a run there given --force-lock takes it; for a command there without that option, {WayOutOf(LockForce.Unoffered, [file]).Said}.");
            }
        };

    /// <summary>
    /// What a run lock is held by, as a refusal and a question say it: <paramref name="holder"/> in the way of
    /// <paramref name="wanted"/>, and - where this process cannot ask after it - <paramref name="wayOut"/>, the way out the
    /// asking command has (<see cref="WayOutOf(HarnessLayout, LockEntry, MachineWideList{LockEntry}, LockForce)"/>).
    /// </summary>
    private string HeldSaid(HarnessLayout layout, LockEntry wanted, LockEntry holder, WayOut wayOut)
        => $"{Said(layout, wanted)} is held by {holder.Describe(_identity, wayOut)}{holder.Holder.ElsewhereNote(_identity, wayOut)}.";

    /// <summary>
    /// The way out of <paramref name="holder"/> every question of who holds a lock names - <see cref="HeldBy"/>,
    /// <see cref="HeldByEach"/>, and the holders a command's <c>--apply</c> would meet (<see cref="TreeHolders"/>): a
    /// question takes nothing, so nothing is forced, and it is said as to a command with no <c>--force-lock</c>
    /// (<see cref="LockForce.Unoffered"/>) - every lock file the holder is kept in, removed once it has ended. The one owner
    /// of that rule, so no question names an option its command would refuse.
    /// </summary>
    /// <param name="layout">The repository whose main checkout holds the lock file.</param>
    /// <param name="holder">The entry in the way.</param>
    internal WayOut AskedWayOutOf(HarnessLayout layout, LockEntry holder) => AskedWayOutOf(layout, holder, placedIn: null);

    /// <summary>
    /// The way out of <paramref name="holding"/> a question of who holds names, by the one derivation of it
    /// (<see cref="WayOutOf(HarnessLayout, LockEntry, MachineWideList{LockEntry}, LockForce)"/>), never forced.
    /// </summary>
    /// <param name="layout">The repository whose main checkout holds the lock file.</param>
    /// <param name="holding">The entry in the way, as the question met it.</param>
    internal WayOut AskedWayOutOf(HarnessLayout layout, LockInTheWay holding)
    {
        ArgumentNullException.ThrowIfNull(holding);

        return AskedWayOutOf(layout, holding.Entry, holding.PlacedIn);
    }

    /// <summary>
    /// The way out of <paramref name="holder"/> a question of who holds names, never forced, by the one derivation of it
    /// (<see cref="WayOutOf(HarnessLayout, LockEntry, MachineWideList{LockEntry}, LockForce)"/>): the one owner of a question's way out.
    /// </summary>
    /// <param name="layout">The repository whose main checkout holds the lock file.</param>
    /// <param name="holder">The entry in the way.</param>
    /// <param name="placedIn">The record of the place of a copy it stands in as a removal; null for an entry of a lock file asked.</param>
    internal WayOut AskedWayOutOf(HarnessLayout layout, LockEntry holder, MachineWideList<LockEntry>? placedIn)
        => WayOutOf(layout, holder, placedIn, LockForce.Unoffered);

    /// <summary>The way out of <paramref name="holding"/>, met by a take asking with <paramref name="force"/> (<see cref="WayOutOf(HarnessLayout, LockEntry, MachineWideList{LockEntry}, LockForce)"/>).</summary>
    private WayOut WayOutOf(HarnessLayout layout, Holding holding, LockForce force) => WayOutOf(layout, holding.Entry, holding.PlacedIn, force);

    /// <summary>
    /// The way out of <paramref name="holder"/> that a command asking with <paramref name="force"/> has, where this process cannot ask
    /// after it (<see cref="WayOut"/>) - the one derivation of it, for the take, every question of who holds and the holders an
    /// <c>--apply</c> would meet: a removal standing in the record of the place of a copy (<paramref name="placedIn"/>), which
    /// holds off a take of the copy's own lock, has that record's alone, never forced - <c>--force-lock</c> frees a lock its
    /// holder left, never a removal under way; every other has <c>--force-lock</c> where that command has it, else every lock
    /// file <paramref name="holder"/> is kept in - for a host's copy this machine's record of the holds and the tree's own - each
    /// removed once that holder has ended, as removing it does (<see cref="Removing"/>).
    /// </summary>
    /// <param name="layout">The repository whose main checkout holds the lock file.</param>
    /// <param name="holder">The entry in the way.</param>
    /// <param name="placedIn">The record of the place of a copy it stands in as a removal; null for an entry of a lock file asked.</param>
    /// <param name="force">What the asking command's <c>--force-lock</c> comes to.</param>
    internal WayOut WayOutOf(HarnessLayout layout, LockEntry holder, MachineWideList<LockEntry>? placedIn, LockForce force)
        => placedIn is { } record ? WayOutOf(LockForce.Unoffered, [record]) : WayOutOf(force, KeptFor(layout, holder));

    /// <summary>
    /// The way out a command asking with <paramref name="force"/> has of a holder kept in <paramref name="files"/>:
    /// <c>--force-lock</c> where it has that option, else every one of them removed - a hold on a host's copy is kept in
    /// this machine's record of holds and the tree's own lock file alike, and removing one alone leaves it held by the other.
    /// </summary>
    private static WayOut WayOutOf(LockForce force, IReadOnlyList<MachineWideList<LockEntry>> files)
        => WayOut.Of(force, [.. files.Select(file => file.Path)], Removing);

    /// <summary>What removing a lock file does, as a way out of a holder this process cannot ask after says it (<see cref="WayOut"/>).</summary>
    internal const string Removing = "Removing it forgets every hold it records, so remove it only once no run of either system is using it.";

    /// <summary>
    /// Whether <paramref name="entry"/> takes its tree to remove it (<see cref="RemovalCommand"/>): the tree taken whole
    /// under that command, as a removal's entry, and a removal asked, are alike. The one rule of it, for a take of the lock and
    /// for whoever tells a removal holding a place from what else holds it by the take's own holder
    /// (<see cref="LockAttempt.Holder"/>), never by reading again.
    /// </summary>
    /// <param name="entry">The entry.</param>
    internal static bool Removes(LockEntry entry)
        => entry.Scope == LockScope.TreeExclusive && string.Equals(entry.Holder.Command, RemovalCommand, StringComparison.Ordinal);

    /// <summary>
    /// Whether <paramref name="path"/> is kept inside <paramref name="tree"/>, each as the lock compares trees
    /// (<see cref="Reading.KeyOf"/>): below it, past a separator of either kind, as a host spells it -
    /// <paramref name="tree"/> among the trees <paramref name="path"/> lies inside (<see cref="Outer"/>): the one
    /// decomposition the index of what stands (<see cref="Standing"/>) finds candidates by as well, so the two never part.
    /// </summary>
    private static bool Inside(string tree, string path)
        => Outer(path).Any(length => length == tree.Length && path.AsSpan(0, length).Equals(tree, StringComparison.OrdinalIgnoreCase));

    /// <summary>A tree as the lock compares it (<see cref="Reading.KeyOf"/>): with no separator of either kind after it.</summary>
    private static string Trimmed(string tree) => tree.TrimEnd('/', '\\');

    /// <summary>
    /// Every tree <paramref name="tree"/> lies inside, as the lock tells one inside another - each part of it before a
    /// separator with more after it, with no separator after it - by its length in <paramref name="tree"/>, each once, in
    /// order: told in one pass of the tree, linear in its length however deep it is, and never made - the index of what
    /// stands steps from each to the next by the text between them (<see cref="TreePart"/>), so no tree a deep tree lies
    /// inside is copied, hashed or compared whole.
    /// </summary>
    private static IEnumerable<int> Outer(string tree)
    {
        var end = 0;

        for (var at = 0; at < tree.Length - 1; at++)
        {
            if (tree[at] is not ('/' or '\\'))
            {
                end = at + 1;
            }
            else if (at == 0 || tree[at - 1] is not ('/' or '\\'))
            {
                yield return end;
            }
        }
    }

    /// <summary>
    /// The one rule of which entry of a lock file is the one a run took: its tree and variant on its host, and its holder -
    /// process, run and machine - so a give-back of many is one set looked into, never each compared with each.
    /// </summary>
    private sealed class OwnEntries : IEqualityComparer<LockEntry>
    {
        public static OwnEntries Instance { get; } = new();

        public bool Equals(LockEntry? x, LockEntry? y)
            => ReferenceEquals(x, y)
                || (x is not null && y is not null
                    && Same(x.Host, y.Host)
                    && Same(x.Tree, y.Tree)
                    && Same(x.Variant, y.Variant)
                    && x.Holder.ProcessId == y.Holder.ProcessId
                    && string.Equals(x.Holder.RunId, y.Holder.RunId, StringComparison.Ordinal)
                    && string.Equals(x.Holder.Machine, y.Holder.Machine, StringComparison.OrdinalIgnoreCase));

        public int GetHashCode(LockEntry obj)
            => HashCode.Combine(
                StringComparer.OrdinalIgnoreCase.GetHashCode(obj.Host),
                StringComparer.OrdinalIgnoreCase.GetHashCode(obj.Tree),
                obj.Variant is null ? 0 : StringComparer.OrdinalIgnoreCase.GetHashCode(obj.Variant),
                obj.Holder.ProcessId,
                StringComparer.Ordinal.GetHashCode(obj.Holder.RunId),
                StringComparer.OrdinalIgnoreCase.GetHashCode(obj.Holder.Machine));
    }

    private static bool Same(string? first, string? second) => string.Equals(first, second, StringComparison.OrdinalIgnoreCase);

    /// <summary>A tree as a refusal, or a leg waiting for a slot, names it: <c>'/src/repo' variant 'debug' on local</c>.</summary>
    /// <param name="host">The host it is on, as the command line names it.</param>
    /// <param name="tree">The tree on that host.</param>
    /// <param name="variant">The variant of it taken, where one is.</param>
    public static string TreeNamed(string host, string tree, string? variant)
        => variant is { Length: > 0 } ? $"'{tree}' variant '{variant}' on {host}" : $"'{tree}' on {host}";

    private static string Describe(LockEntry entry) => TreeNamed(entry.Host, entry.Tree, entry.Variant);

    /// <summary>
    /// <paramref name="entry"/> of <paramref name="layout"/>'s lock as a refusal or a question names it: a place a record of
    /// places holds as this system spells it (<see cref="Here"/>), whichever system's spelling the record keeps.
    /// </summary>
    private string Said(HarnessLayout layout, LockEntry entry)
        => _placeRecords.TryGetValue(layout, out var places) ? TreeNamed(entry.Host, Here(layout, places, entry.Tree), entry.Variant) : Describe(entry);

    /// <summary>
    /// <paramref name="holder"/>, in the way of what was asked of <paramref name="layout"/>'s lock, as every answer hands it: one
    /// standing in a record of places (<paramref name="places"/>) with its tree as this system names it (<see cref="Here"/>), whichever
    /// system's spelling the record keeps - so a take, a question and a dry run name one tree by one name - and any other as its
    /// run spelled it. The one owner of it.
    /// </summary>
    private LockEntry Named(HarnessLayout layout, LockEntry holder, PlaceRecord? places)
        => places is null ? holder : holder with { Tree = Here(layout, places, holder.Tree) };

    /// <summary>
    /// <paramref name="tree"/>, a place <paramref name="places"/>' record holds as it spells it, as this system names it: as it was
    /// asked of this lock (<see cref="_placesAsked"/>), else as this system reaches it (<see cref="PlaceRecord.Here"/>).
    /// </summary>
    private string Here(HarnessLayout layout, PlaceRecord places, string tree)
        => _placesAsked.TryGetValue((layout, tree), out var asked) ? asked : places.Here(tree);

    /// <summary>
    /// The entries still standing: a dead holder on this machine is reclaimed and the reclaim is
    /// reported, and a holder on another machine stands until <c>--force-lock</c> says otherwise,
    /// because nothing here can ask that machine whether it is still running.
    /// </summary>
    /// <param name="entries">What the lock file records.</param>
    /// <param name="forced">
    /// Which entries are in the way of what is asked for, where they are to be dropped, as <c>--force-lock</c> says to;
    /// <see langword="null"/> where nothing is forced.
    /// </param>
    /// <param name="wayOut">The way out the asking command has of an entry, which a line about a holder recorded with no stamp taken out names.</param>
    /// <param name="afterwards">
    /// Where what is left is written back: takes what is said of each entry taken out, a dead holder's reclaimed or one
    /// forced, to be said once the file is let go. <see langword="null"/> where nothing is written: a dead holder's entry
    /// is then passed over without a word, and stays until a run takes a lock.
    /// </param>
    private IReadOnlyList<LockEntry> Live(IReadOnlyList<LockEntry> entries, Func<LockEntry, WayOut> wayOut, Func<LockEntry, bool>? forced, Action<Action>? afterwards)
    {
        var kept = new List<LockEntry>();

        foreach (var entry in entries)
        {
            // Only the entry actually in the way. --force-lock says "this lock is stale, take it";
            // taking every other lock as well would drop holds on trees and variants this run never
            // asked for, including one another run is mid-sync on.
            //
            // Asked before the holder's machine is, so that a lock this machine will not reclaim on
            // its own can still be given up. Otherwise an entry whose process id has come back around
            // to something live is held for ever, and only editing the file by hand recovers it.
            if (forced?.Invoke(entry) == true)
            {
                afterwards?.Invoke(() => _output.Warn(CommandName, ProcessHolders.TakenByForce(Describe(entry), entry.Describe(_identity, wayOut(entry)))));
                continue;
            }

            if (entry.Holder.Stands(_identity))
            {
                kept.Add(entry);
                continue;
            }

            // Reported rather than done quietly: a lock that disappears without a word is
            // indistinguishable from one that was never taken.
            afterwards?.Invoke(() => _output.Info(CommandName, ProcessHolders.Reclaimed(Describe(entry), entry.Describe(_identity, wayOut(entry)))));
        }

        return kept;
    }

    /// <summary>
    /// One reading of the lock files: where each tree it compares leads (<see cref="Key"/>), told once however many entries
    /// and requests name it, and whether one entry is in the way of another by it. Every request's tree is told as it is asked
    /// (<see cref="Asked"/>), before anything is compared, so one that cannot be told is refused before a file is changed; and
    /// an entry on a host no request of a file is on is never told at all, as nothing on another host is in the way
    /// (<see cref="Standing"/>).
    /// </summary>
    private sealed class Reading(RunLock runLock)
    {
        private readonly RunLock _lock = runLock;
        private readonly Dictionary<(string Host, string Tree), string> _keys = [];

        /// <summary>The run each entry asked for is asked within, by the entry itself: no entry carries it (<see cref="LockRequest.Within"/>).</summary>
        private readonly Dictionary<LockEntry, string> _within = new(ReferenceEqualityComparer.Instance);

        /// <summary><paramref name="entry"/> is asked, within <paramref name="within"/> where that is given: its tree told now.</summary>
        /// <exception cref="HarnessException">As <see cref="Key"/> says.</exception>
        /// <exception cref="UntoldPathException">As <see cref="Key"/> says.</exception>
        public void Asked(LockEntry entry, RunId? within)
        {
            _ = KeyOf(entry);

            if (within is not null)
            {
                _within.Add(entry, within.Value);
            }
        }

        /// <summary>
        /// Whether <paramref name="wanted"/> cannot be taken while <paramref name="existing"/> stands, each tree as the lock
        /// compares it (<see cref="KeyOf"/>). A tree taken exclusively excludes everything on it; a tree taken shared excludes only the same variant,
        /// which is what lets variants build side by side; and a removal (<see cref="Removes"/>) excludes as well everything
        /// on its host kept inside its tree - asked for, whatever holds anything inside it, and standing, whatever asks for
        /// anything inside it. A hold of the run either is asked within is in the way of nothing that run asks
        /// (<see cref="LockRequest.Within"/>).
        /// </summary>
        public bool InTheWay(LockEntry existing, LockEntry wanted)
        {
            Work.Step();

            if (!Same(existing.Host, wanted.Host) || Within(wanted, existing) || Within(existing, wanted))
            {
                return false;
            }

            var held = KeyOf(existing);
            var asked = KeyOf(wanted);

            if (!Same(held, asked))
            {
                return (Removes(wanted) && Inside(asked, held)) || (Removes(existing) && Inside(held, asked));
            }

            return existing.Scope == LockScope.TreeExclusive
                || wanted.Scope == LockScope.TreeExclusive
                || Same(existing.Variant, wanted.Variant);
        }

        /// <summary>Whether <paramref name="asked"/> is asked within the run that holds <paramref name="hold"/>.</summary>
        private bool Within(LockEntry asked, LockEntry hold)
            => _within.TryGetValue(asked, out var run) && string.Equals(run, hold.Holder.RunId, StringComparison.Ordinal);

        /// <summary>
        /// The tree of <paramref name="entry"/> as the lock compares it, told once a reading: where it leads (<see cref="Key"/>),
        /// with no separator after it (<see cref="Trimmed"/>) - the one key the rule of what is in the way (<see cref="InTheWay"/>)
        /// and the index of what stands (<see cref="Standing"/>) both compare, so a tree spelled with a separator after it and
        /// the same tree spelled without are one tree to both, and a run holding one holds off a run asking for the other.
        /// </summary>
        public string KeyOf(LockEntry entry)
        {
            if (!_keys.TryGetValue((entry.Host, entry.Tree), out var key))
            {
                key = Trimmed(_lock.Key(entry.Host, entry.Tree));
                _keys.Add((entry.Host, entry.Tree), key);
            }

            return key;
        }
    }

    /// <summary>
    /// What stands in a lock file, or was taken in one change of it, indexed by where each tree leads on its host
    /// (<see cref="Key"/>), so what is in the way of an entry is found by the trees it could meet alone - its own, each
    /// tree it lies inside, there the removals alone, as nothing else on it holds what lies inside, and, for a removal, each
    /// tree inside it - and only those are asked of the lock's one rule of what is in the way (<see cref="Reading.InTheWay"/>):
    /// linear in the entries and the requests, never one times the other. In the way runs both ways alike, so
    /// one index answers what holds an entry asked and what an entry asked holds. A host's entries are told only once an entry
    /// on that host is looked up (<see cref="Told"/>): one on any other is in the way of nothing asked, and its tree is never
    /// told - so an index of a file a request is kept in keys none of its entries on a host no such request is on.
    /// </summary>
    /// <remarks>
    /// Each host's trees are kept as a tree of their parts (<see cref="TreePart"/>), each part a step from the trees it lies
    /// inside to the next: an entry is listed at the part its tree ends at - a removal in a list of their own there as well -
    /// and once in the list of what lies inside each part before it; so adding an entry and finding what it could meet each walk its tree once, every part compared once
    /// (<see cref="TreeParts"/>), linear in the tree's length however deep - never each tree it lies inside compared whole,
    /// its length for each of its separators.
    /// </remarks>
    private sealed class Standing
    {
        private readonly Reading _reading;

        /// <summary>Each host's entries, and its trees by their parts once told, as the lock compares trees: with no separator after them.</summary>
        private readonly Dictionary<string, HostTrees> _hosts = new(StringComparer.OrdinalIgnoreCase);

        private int _count;

        public Standing(Reading reading, IEnumerable<LockEntry> entries)
        {
            _reading = reading;

            foreach (var entry in entries)
            {
                Add(entry);
            }
        }

        /// <summary>Adds <paramref name="entry"/>, after every entry added before it: told now where its host's trees are.</summary>
        public void Add(LockEntry entry)
        {
            if (!_hosts.TryGetValue(entry.Host, out var host))
            {
                _hosts[entry.Host] = host = new HostTrees();
            }

            var at = _count++;

            host.Entries.Add((at, entry));

            if (host.Trees is { } trees)
            {
                Index(trees, at, entry);
            }
        }

        /// <summary>
        /// Tells every tree standing on <paramref name="host"/>, once, before anything on it is weighed: one that cannot be told
        /// is raised, and again for whatever asks of that host after, never passed over.
        /// </summary>
        /// <exception cref="HarnessException">As <see cref="Key"/> says.</exception>
        /// <exception cref="UntoldPathException">As <see cref="Key"/> says.</exception>
        public void Told(string host)
        {
            if (_hosts.TryGetValue(host, out var trees))
            {
                _ = TreesOf(trees);
            }
        }

        /// <summary>The first entry added that is in the way of <paramref name="wanted"/>, or <see langword="null"/> where none is.</summary>
        public LockEntry? FirstInTheWay(LockEntry wanted) => InTheWay(wanted).Select(one => one.Entry).FirstOrDefault();

        /// <summary>Every entry added that is in the way of <paramref name="wanted"/>, with where it was added, in that order.</summary>
        public IEnumerable<(int At, LockEntry Entry)> InTheWay(LockEntry wanted)
            => Met(wanted).Where(one => _reading.InTheWay(one.Entry, wanted)).OrderBy(one => one.At);

        /// <summary>The trees of <paramref name="host"/>, told the first time they are asked for: a failure to tell one kept and raised again.</summary>
        private TreePart TreesOf(HostTrees host)
        {
            host.Untold?.Throw();

            if (host.Trees is null)
            {
                var trees = new TreePart();

                try
                {
                    foreach (var (at, entry) in host.Entries)
                    {
                        Index(trees, at, entry);
                    }
                }
                catch (Exception ex)
                {
                    host.Untold = ExceptionDispatchInfo.Capture(ex);
                    throw;
                }

                host.Trees = trees;
            }

            return host.Trees;
        }

        /// <summary>Indexes <paramref name="entry"/>, added at <paramref name="at"/>, in <paramref name="trees"/>: listed at the part its tree ends at, and inside each before it.</summary>
        private void Index(TreePart trees, int at, LockEntry entry)
        {
            var key = _reading.KeyOf(entry);
            var part = trees;
            var from = 0;

            foreach (var length in Outer(key))
            {
                part = part.Made(key.AsMemory(from, length - from));
                part.Inside.Add((at, entry));
                from = length;
            }

            var own = part.Made(key.AsMemory(from));

            own.At.Add((at, entry));

            if (Removes(entry))
            {
                own.Removals.Add((at, entry));
            }
        }

        /// <summary>
        /// The entries added that <paramref name="entry"/> could meet, whichever of the two stands: the removals of a tree it lies
        /// inside - every other entry there, a build's of each variant of it, say, is in the way of nothing inside it, and is
        /// never looked at for each asked there - those on its own tree, and, where it is a removal, those inside its
        /// own. None on a host nothing was added on, whose trees are never told. Its tree walked once, part by part.
        /// </summary>
        private IEnumerable<(int At, LockEntry Entry)> Met(LockEntry entry)
        {
            if (!_hosts.TryGetValue(entry.Host, out var host))
            {
                yield break;
            }

            var part = TreesOf(host);
            var tree = _reading.KeyOf(entry);
            var from = 0;

            foreach (var length in Outer(tree))
            {
                if (part.Found(tree.AsMemory(from, length - from)) is not { } outer)
                {
                    yield break;
                }

                part = outer;
                from = length;

                foreach (var one in part.Removals)
                {
                    yield return one;
                }
            }

            if (part.Found(tree.AsMemory(from)) is not { } own)
            {
                yield break;
            }

            foreach (var one in own.At)
            {
                yield return one;
            }

            if (Removes(entry))
            {
                foreach (var one in own.Inside)
                {
                    yield return one;
                }
            }
        }

        /// <summary>One host's entries, in the order added, and its trees once told - or why they could not be.</summary>
        private sealed class HostTrees
        {
            public List<(int At, LockEntry Entry)> Entries { get; } = [];

            public TreePart? Trees { get; set; }

            public ExceptionDispatchInfo? Untold { get; set; }
        }
    }

    /// <summary>
    /// One part of the trees of a host the index of what stands keeps (<see cref="Standing"/>): reached from the part before
    /// it by its text - each separator before a part's name, as the tree spells it, and the name - and listing the entries
    /// whose tree ends here, and those whose tree lies inside it. The parts of a tree are where <see cref="Outer"/> tells
    /// the trees it lies inside end, and its own end, so a tree's parts up to one of those are the parts of that tree.
    /// </summary>
    private sealed class TreePart
    {
        private Dictionary<ReadOnlyMemory<char>, TreePart>? _next;

        /// <summary>The entries whose tree ends at this part, each with where it was added.</summary>
        public List<(int At, LockEntry Entry)> At { get; } = [];

        /// <summary>Those of <see cref="At"/> that take their tree to remove it (<see cref="Removes"/>): all here that holds anything inside it.</summary>
        public List<(int At, LockEntry Entry)> Removals { get; } = [];

        /// <summary>The entries whose tree lies inside the tree that ends at this part, each with where it was added.</summary>
        public List<(int At, LockEntry Entry)> Inside { get; } = [];

        /// <summary>The part after this one whose text is <paramref name="text"/>, made where there is none yet: its text hashed once, found or made.</summary>
        public TreePart Made(ReadOnlyMemory<char> text)
        {
            _next ??= new Dictionary<ReadOnlyMemory<char>, TreePart>(TreeParts.Alike);

            ref var part = ref CollectionsMarshal.GetValueRefOrAddDefault(_next, text, out _);
            part ??= new TreePart();

            return part;
        }

        /// <summary>The part after this one whose text is <paramref name="text"/>; <see langword="null"/> where there is none.</summary>
        public TreePart? Found(ReadOnlyMemory<char> text) => _next is not null && _next.TryGetValue(text, out var part) ? part : null;
    }

    /// <summary>
    /// The parts of trees the index of what stands steps by (<see cref="TreePart"/>), compared where they lie as the lock
    /// compares trees - ordinally, whatever their case - so nothing is copied, and each character of a part is hashed and
    /// compared as a step of the work (<see cref="Work.Steps"/>), so a row pins the index linear in a tree's length by them.
    /// </summary>
    private sealed class TreeParts : IEqualityComparer<ReadOnlyMemory<char>>
    {
        /// <summary>The one comparer.</summary>
        public static readonly TreeParts Alike = new();

        public bool Equals(ReadOnlyMemory<char> x, ReadOnlyMemory<char> y)
        {
            Work.Steps(Math.Min(x.Length, y.Length));

            return x.Span.Equals(y.Span, StringComparison.OrdinalIgnoreCase);
        }

        public int GetHashCode(ReadOnlyMemory<char> obj)
        {
            Work.Steps(obj.Length);

            return string.GetHashCode(obj.Span, StringComparison.OrdinalIgnoreCase);
        }
    }
}

/// <summary>A live entry of the lock in the way of what was asked, and which of the requests asked it is in the way of.</summary>
/// <param name="Entry">
/// The entry, its tree as its run spelled it - one standing in the record of the place of a copy as this system spells it
/// (<see cref="PlacedIn"/>).
/// </param>
/// <param name="Of">Each request it is in the way of, among those asked, as it was asked.</param>
public sealed record LockInTheWay(LockEntry Entry, IReadOnlyList<LockRequest> Of)
{
    /// <summary>
    /// The record of the places of hosts' copies it stands in, where it is a removal standing there of the place of the copy whose
    /// own lock was asked, or of a tree that copy lies in (<see cref="RunLock.Removes"/>); null for an entry of a lock file asked.
    /// </summary>
    internal MachineWideList<LockEntry>? PlacedIn { get; init; }
}

/// <summary>
/// What a question of who holds one lock, asked with others in one reading (<see cref="RunLock.AskEach"/>), came to: the run
/// that holds it, said as a question says it, with its entry; nothing, where none does; or what kept it from being told.
/// </summary>
/// <param name="Said">The run that holds it, said as <see cref="RunLock.HeldBy"/> says it; <see langword="null"/> where none does or it could not be told.</param>
/// <param name="Holder">That run's entry, as <see cref="LockAttempt.Holder"/> is given; <see langword="null"/> where none holds it.</param>
/// <param name="Untold">
/// What kept it from being told - its lock file that does not read, a tree of its entries that cannot be keyed, the record of its
/// place that has nowhere to be kept, a place the walk could not see past: a failure no place made, or a place
/// (<see cref="KnownCauses.UnplacedOrPlace"/>); <see langword="null"/> where it was told.
/// </param>
public sealed record LockHeldBy(string? Said, LockEntry? Holder, Exception? Untold)
{
    /// <summary>The run that holds it, or <see langword="null"/>; what kept it from being told raised as it came, where something did.</summary>
    public string? SaidOrRaised()
    {
        if (Untold is { } untold)
        {
            ExceptionDispatchInfo.Throw(untold);
        }

        return Said;
    }
}

/// <summary>
/// What a question of who holds one lock among several came to (<see cref="RunLock.Holders(IReadOnlyList{ValueTuple{HarnessLayout, IReadOnlyList{LockRequest}}})"/>):
/// every entry in the way of what it was asked, or what kept it from being told.
/// </summary>
/// <param name="InTheWay">Every entry in the way, as <see cref="RunLock.Holders(HarnessLayout, IReadOnlyList{LockRequest})"/> says them; none where it was untold.</param>
/// <param name="Untold">What kept it from being told, as <see cref="LockHeldBy.Untold"/> says it; <see langword="null"/> where it was told.</param>
internal sealed record LockHolders(IReadOnlyList<LockInTheWay> InTheWay, Exception? Untold);

/// <summary>
/// What asking for a lock came to: the lock, or the run that holds it. Exactly one is set - but for one asked together with
/// another a run holds (<see cref="RunLock.TryAcquireEachAsync"/>), taken and given back as letting the lock files go met
/// something: neither is, and <see cref="LockAttempts.Met"/> says why it is not held.
/// </summary>
/// <param name="Handle">The lock, when it was taken.</param>
/// <param name="HeldBy">Which run holds it, said as a refusal says it, when it was not.</param>
/// <param name="Holder">
/// The entry of the run that holds it, with what it holds - one standing in the record of the place of a copy
/// (<see cref="PlacedIn"/>) with its tree as this system spells it; <see langword="null"/> where the lock was taken.
/// </param>
public record LockAttempt(RunLockHandle? Handle, string? HeldBy, LockEntry? Holder = null)
{
    /// <summary>Whether the lock was taken.</summary>
    public bool Taken => Handle is not null;

    /// <summary>
    /// The record of the place of a copy <see cref="Holder"/> stands in as a removal, where it does: the file the take named as
    /// its way out, so whoever says the refusal again (<see cref="TreeHolders.Refused"/>) names that record, never the lock file
    /// the bare entry would be kept in; <see langword="null"/> for an entry of a lock file asked.
    /// </summary>
    internal MachineWideList<LockEntry>? PlacedIn { get; init; }
}

/// <summary>What one take of several locks came to (<see cref="RunLock.TryAcquireEachAsync"/>).</summary>
/// <param name="Each">What asking for each came to, in the order asked.</param>
/// <param name="Met">
/// What was met once the lock files were let go, where a run holds any of them: a claim left (<see cref="ClaimLeftException"/>),
/// or a line that could not be told; <see langword="null"/> where nothing was. Said by whoever asked beside who holds it, which
/// keeps its own code, never in its place: a failure no place made, or a place the walk could not see past
/// (<see cref="KnownCauses.UnplacedOrPlace"/>).
/// </param>
public sealed record LockAttempts(IReadOnlyList<LockAttempt> Each, Exception? Met);

/// <summary>Who holds what was asked of, as <see cref="RunLock.AskHolder(HarnessLayout, LockRequest)"/> answers it; all null where none does.</summary>
/// <param name="Said">The holder, as the lock's refusal says it.</param>
/// <param name="Holder">The holder's entry.</param>
/// <param name="Untold">Why who holds it cannot be told.</param>
internal readonly record struct HolderAsked(string? Said, LockEntry? Holder, Exception? Untold);

/// <summary>What a take of one lock came to (<see cref="RunLock.TryAcquireAsync(HarnessLayout, LockRequest, LockForcing, CancellationToken)"/>): its one attempt, and what was met beside the run that holds it.</summary>
/// <param name="Asked">What asking for it came to.</param>
/// <param name="Met">As <see cref="LockAttempts"/> says it, of the one lock asked.</param>
public sealed record LoneLockAttempt(LockAttempt Asked, Exception? Met) : LockAttempt(Asked)
{
    /// <summary>
    /// Why it was neither taken nor found held, where the disk had no room to record it and nothing held it
    /// (<see cref="RunLock.TakenOrAskedAsync"/>): what the write met, warned already, for the work to go on unheld;
    /// <see langword="null"/> otherwise.
    /// </summary>
    public HarnessException? Unrecorded { get; init; }

    /// <summary>
    /// Why who holds it could not be told, where the disk had no room to record it and asking who holds it then failed
    /// (<see cref="RunLock.TakenOrAskedAsync"/>): a lock that does not read, a failure no place made or a place; <see langword="null"/> otherwise.
    /// </summary>
    public Exception? Untold { get; init; }

    /// <summary>
    /// The question another's hold of a place answered (<see cref="RunLock.TryHoldPlaceAsync"/>), for a line that names the
    /// holder to carry with nothing asked again; <see langword="null"/> where it was taken, or no place was asked for.
    /// </summary>
    public LockAsked? Question { get; init; }
}

/// <summary>
/// What a run holds, and the only thing that can give it up. Released by the run that took it, and
/// by nothing else: a release that matched on the tree alone would hand a second run a tree the
/// first was still building in. Given up by the one way out of the work done under it
/// (<see cref="WhileHeldAsync{T}"/>), and no disposal: one that met a claim left would raise it in the place of what that
/// work came to.
/// </summary>
public sealed class RunLockHandle
{
    private readonly RunLock _lock;
    private readonly HarnessLayout _layout;
    private bool _released;

    internal RunLockHandle(RunLock runLock, HarnessLayout layout, LockEntry entry)
    {
        _lock = runLock;
        _layout = layout;
        Entry = entry;
    }

    /// <summary>The entry this run took.</summary>
    public LockEntry Entry { get; }

    /// <summary>
    /// Gives up every lock of <paramref name="handles"/> not given up yet, in one change of each lock file they are kept in
    /// however many there are (<see cref="RunLock.GiveBack"/>), as a removal of many copies takes them
    /// (<see cref="RunLock.TryAcquireEachAsync"/>).
    /// </summary>
    /// <param name="handles">The locks, taken by this run.</param>
    /// <exception cref="HarnessException">A claim was left by a change that gave them back (<see cref="RunLock.GiveBack"/>).</exception>
    public static void ReleaseTogether(IReadOnlyList<RunLockHandle> handles)
    {
        ArgumentNullException.ThrowIfNull(handles);

        EachPart.Done(handles.Where(handle => !handle._released).GroupBy(handle => (handle._lock, handle._layout)).Select(taken => (Action)(() =>
        {
            foreach (var handle in taken)
            {
                handle._released = true;
            }

            taken.Key._lock.GiveBack(taken.Key._layout, [.. taken.Select(handle => handle.Entry)]);
        })));
    }

    /// <summary>
    /// Answers what <paramref name="wait"/> answers, a wait made holding none of <paramref name="handles"/>, each given up
    /// before it begins (<see cref="ReleaseTogether"/>): for work under a lock that has to wait for what another holder of
    /// that lock may be waiting for, and takes the lock again after. A claim giving them up leaves is raised before the wait
    /// begins, while nothing has answered, so it stands in no answer's place.
    /// </summary>
    /// <typeparam name="T">What the wait answers.</typeparam>
    /// <param name="handles">The locks, taken by this run.</param>
    /// <param name="wait">The wait.</param>
    /// <exception cref="HarnessException">A claim was left by a change that gave them back (<see cref="RunLock.GiveBack"/>).</exception>
    internal static async Task<T> HoldingNoneAsync<T>(IReadOnlyList<RunLockHandle> handles, Func<Task<T>> wait)
    {
        ArgumentNullException.ThrowIfNull(wait);

        ReleaseTogether(handles);

        return await wait().ConfigureAwait(false);
    }

    /// <summary>
    /// Answers what <paramref name="work"/> answers, made while <paramref name="handles"/> are held, each given up as it
    /// ends, whatever it came to (<see cref="ReleaseTogether"/>). The one way out of every work done under a lock: what
    /// giving them up meets - a claim left - is raised beside what the work raised, and said beside what it answered by
    /// <paramref name="beside"/>, never in the place of either (<see cref="EachPart.AfterAsync{T}"/>); a defect met so is
    /// raised as it is, for no answer hides one. Work that answers a command's outcome, a leg's line or nothing says both by
    /// the overload that takes it.
    /// </summary>
    /// <typeparam name="T">What the work answers.</typeparam>
    /// <param name="handles">The locks, read once the work ends, so the work may take some of them itself.</param>
    /// <param name="work">The work.</param>
    /// <param name="beside">
    /// The answer that says both: what the work answered, and what giving the locks up met - a failure no place made, or a
    /// place the walk could not see past (<see cref="KnownCauses.UnplacedOrPlace"/>).
    /// </param>
    /// <param name="metTaking">
    /// What letting the lock files go met as the locks were taken (<see cref="LockAttempts.Met"/>) - a claim left where a run
    /// was in the way and the work goes on all the same - said and raised with what giving them up meets, before it, alike.
    /// </param>
    internal static Task<T> WhileHeldAsync<T>(IReadOnlyList<RunLockHandle> handles, Func<Task<T>> work, Func<T, Exception, T> beside, Exception? metTaking = null)
        => GivenUpAfterAsync(handles, work, metTaking, (answer, met) =>
        {
            if (!KnownCauses.UnplacedOrPlace(met))
            {
                ExceptionDispatchInfo.Throw(met);
            }

            return beside(answer, met);
        });

    /// <summary>
    /// Answers the outcome <paramref name="work"/> answers, made while <paramref name="handles"/> are held
    /// (<see cref="WhileHeldAsync{T}"/>): where giving them up leaves a claim, the outcome's lines, facts and cause are kept,
    /// its words first and the claim's after them, in its own code where it did not succeed and in the claim's
    /// (<see cref="HarnessExit.FileFailed"/>) where it did (<see cref="KnownCauses.MetOnTheWayOut"/>).
    /// </summary>
    /// <param name="handles">The locks, read once the work ends, so the work may take some of them itself.</param>
    /// <param name="work">The work.</param>
    public static Task<CommandOutcome> WhileHeldAsync(IReadOnlyList<RunLockHandle> handles, Func<Task<CommandOutcome>> work)
        => WhileHeldAsync(handles, work, KnownCauses.MetOnTheWayOut);

    /// <summary>
    /// Answers the line <paramref name="work"/> came to, made while <paramref name="handles"/> are held
    /// (<see cref="WhileHeldAsync{T}"/>): where giving them up leaves a claim, the line is the leg's as it was, recorded
    /// first, and the claim ends the run after it (<see cref="LegEntry.AfterLettingGo"/>); a failure that ends no run - a
    /// line that could not be told - is said on it.
    /// </summary>
    /// <param name="handles">The locks, read once the work ends, so the work may take some of them itself.</param>
    /// <param name="work">The leg's work.</param>
    public static Task<LegEntry> WhileHeldAsync(IReadOnlyList<RunLockHandle> handles, Func<Task<LegEntry>> work)
        => GivenUpAfterAsync(handles, work, metTaking: null, Beside);

    /// <summary>
    /// The line <paramref name="entry"/> beside what letting the lock files go met: as a lock is given up after the leg's work,
    /// and as one another run holds is refused (<see cref="LoneLockAttempt.Met"/>).
    /// </summary>
    /// <param name="entry">The leg's line as it came to it.</param>
    /// <param name="met">What was met.</param>
    internal static LegEntry Beside(LegEntry entry, Exception met)
    {
        ArgumentNullException.ThrowIfNull(entry);

        var kept = entry.AfterLettingGo(met);

        return KnownCauses.RefusalAmong(met) is null ? kept with { Detail = KnownCauses.Then(kept.Detail, KnownCauses.Words(met)) } : kept;
    }

    /// <summary>
    /// Does <paramref name="work"/>, which answers nothing, while <paramref name="handles"/> are held
    /// (<see cref="WhileHeldAsync{T}"/>): what giving them up meets is raised, there being no answer it could hide.
    /// </summary>
    /// <param name="handles">The locks, read once the work ends, so the work may take some of them itself.</param>
    /// <param name="work">The work.</param>
    public static Task WhileHeldAsync(IReadOnlyList<RunLockHandle> handles, Func<Task> work)
    {
        ArgumentNullException.ThrowIfNull(work);

        return GivenUpAfterAsync(
            handles,
            async () =>
            {
                await work().ConfigureAwait(false);
                return true;
            },
            metTaking: null,
            (_, met) =>
            {
                ExceptionDispatchInfo.Throw(met);
                return false;
            });
    }

    /// <summary>
    /// The way out each of these is: <paramref name="work"/> done, then what the take met (<paramref name="metTaking"/>) and
    /// every lock given up, and <paramref name="beside"/> making the one answer of them.
    /// </summary>
    private static Task<T> GivenUpAfterAsync<T>(IReadOnlyList<RunLockHandle> handles, Func<Task<T>> work, Exception? metTaking, Func<T, Exception, T> beside)
    {
        ArgumentNullException.ThrowIfNull(handles);

        return EachPart.AfterAsync(work, beside, () => Raise(metTaking), () => ReleaseTogether(handles));

        static void Raise(Exception? met)
        {
            if (met is not null)
            {
                ExceptionDispatchInfo.Throw(met);
            }
        }
    }
}
