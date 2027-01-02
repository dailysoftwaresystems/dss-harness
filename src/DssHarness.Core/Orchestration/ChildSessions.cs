using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using DssHarness.Core.Agents.SideTasks;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Output;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;

namespace DssHarness.Core.Orchestration;

/// <summary>
/// The record of what a child of an orchestrator's step, or of a side-task's leg tools, leads while it runs, on Linux and
/// macOS - a contained child's session, or the process group of what a machine step's legs start bound, apart from the
/// terminal: <c>&lt;step&gt;/children/&lt;session&gt;.json</c> in the step's own directory, a step of the run's or of an
/// agent's alike, or in the side-task's own (<c>.side-tasks/&lt;task&gt;/children/</c>).
/// </summary>
/// <remarks>
/// Kept where the step's own records are, so a resume of the run reads what the step left running from the place it reads
/// the step from, and the next command over a side-task from the side-task's own records. The child leads its session or its group under its own process id, which is the session's or the
/// group's; the stamp beside it tells that process from a later one given the same id, and the owner is the process that
/// started it, whose end - killed before it ended the child, or any end once a group still holds what the child left - is
/// what makes what the record names one to end.
/// </remarks>
public sealed record ChildSessionRecord
{
    /// <summary>The id of the session or the group the child leads: the child's own process id.</summary>
    public required int Session { get; init; }

    /// <summary>
    /// Whether the child leads a process group within its starter's session - what a machine step's legs start, apart from
    /// the terminal - rather than a session of its own; written only where it does.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Group { get; init; }

    /// <summary>
    /// What tells the child from a later process given its id (<see cref="IProcessIdentity.StampOf"/>): as the step that
    /// placed it read its own start, which the program it became keeps.
    /// </summary>
    public required string Started { get; init; }

    /// <summary>The program the child runs, by its resolved path.</summary>
    public required string Program { get; init; }

    /// <summary>The process that started the child, whose end - however it ends - leaves what the child leads to the sweep.</summary>
    public required ChildSessionOwner Owner { get; init; }

    /// <summary>What is wrong with this record; null when nothing is.</summary>
    public string? Problem()
        => Session < 1 ? $"its session is {Session.ToString(CultureInfo.InvariantCulture)}, and a session is a process's id"
            : string.IsNullOrWhiteSpace(Started) ? "it says nothing of when its child started"
            : string.IsNullOrWhiteSpace(Program) ? "it names no program"
            : Owner.ProcessId < 1 || string.IsNullOrWhiteSpace(Owner.Machine) ? "it names no process as its owner"
            : null;
}

/// <summary>The process that started a child, as the record of its session or its group names it.</summary>
/// <param name="Machine">The machine it runs on.</param>
/// <param name="ProcessId">Its process id.</param>
/// <param name="Stamp">What tells it from a later process given its id; null where this machine would not say.</param>
public sealed record ChildSessionOwner(string Machine, int ProcessId, string? Stamp = null) : IRecordedProcess
{
    /// <summary>
    /// The system it runs on (<see cref="IProcessIdentity.CurrentSystem"/>), which tells whether this system's process table
    /// can say it still runs where Windows and its WSL - one name, two systems - both read the record. Kept beside the
    /// record, never in it (<see cref="RecordedSystems"/>), which a build before this one reads strictly; untold where the
    /// file beside it names none - an owner a build before systems were recorded wrote, told by its machine's name.
    /// </summary>
    [JsonIgnore]
    public string? System { get; init; }

    /// <inheritdoc/>
    string? IRecordedProcess.ProcessStamp => Stamp;
}

/// <summary>A session or a process group a sweep ended, as a command's document names it.</summary>
/// <param name="Orchestrator">The orchestrator whose step left it; null for a side-task's.</param>
/// <param name="Agent">The agent whose step left it; null for a step of the run that no agent owns, and for a side-task's.</param>
/// <param name="Step">
/// The step that left it, as its records name it - its spelling, spelt from the links of its record and each group's
/// (<see cref="FlowInstanceTree.SpeltUp"/>), never the key its directory is named by - its key where one does not read,
/// or, where no record of it reads, the path of the directory it is kept in; null for a side-task's.
/// </param>
/// <param name="Session">The id of the session or the group: its leader's process id.</param>
/// <param name="Program">The program its leader ran.</param>
/// <param name="Owner">The process id of the process that started it and had gone.</param>
/// <param name="Unreached">What of it could not be reached, and why; null where everything in it was.</param>
/// <param name="Group">Whether it was a process group - of what a machine step's legs start - rather than a contained child's session.</param>
/// <param name="SideTask">The side-task whose leg tools' work left it; null for an orchestrator's step's.</param>
public sealed record EndedChildSession(string? Orchestrator, string? Agent, string? Step, int Session, string Program, int Owner, string? Unreached, bool Group = false, string? SideTask = null);

/// <summary>
/// A session or a process group a sweep kept, with its record, because it holds the process sweeping - that process runs
/// in it, or descends from its leader: for a command run from outside it to end.
/// </summary>
/// <param name="Record">The record's path.</param>
/// <param name="Session">The id of the session or the group: its leader's process id.</param>
/// <param name="Group">Whether it is a process group rather than a contained child's session.</param>
/// <param name="Process">The process it holds: the one that swept.</param>
public sealed record HeldChildSession(string Record, int Session, bool Group, int Process);

/// <summary>
/// A record a sweep would leave as it is, nothing it names ever ended (<see cref="ChildSessions.Leaving"/>): what
/// delete-orchestrator keeps unless --delete-evidence lets it go with the run.
/// </summary>
/// <param name="File">The record's path.</param>
/// <param name="Why">What it does that leaves it, said after its path: <c>does not read as one: ...</c>.</param>
public sealed record LeftChildRecord(string File, string Why)
{
    /// <summary>Each of <paramref name="left"/>, its path quoted and what leaves it after: the one wording of them.</summary>
    /// <param name="left">The records.</param>
    public static string Named(IEnumerable<LeftChildRecord> left)
    {
        ArgumentNullException.ThrowIfNull(left);
        return ReportText.Apart(left.Select(record => $"'{record.File}' {record.Why}"));
    }
}

/// <summary>
/// What a sweep did (<see cref="ChildSessions.SweepAsync(OrchestratorLayout, string)"/>): each session or group it ended with anything still in it,
/// and each it kept because it holds this very process - which a command that would lose its record, or take the run
/// inside it, refuses over (<see cref="Refusal"/>).
/// </summary>
/// <param name="Ended">Each session or group ended with anything still in it, in the order its record was found.</param>
/// <param name="HeldHere">Each kept because it holds this very process, in the order its record was found.</param>
/// <param name="Operation">What every sweep of the operation this one is of ended and removed, its own among them: what a refusal after it says was changed.</param>
public sealed record ChildSweep(IReadOnlyList<EndedChildSession> Ended, IReadOnlyList<HeldChildSession> HeldHere, EndedChildSessions Operation)
{
    /// <summary>A sweep that found nothing to end and kept nothing, of an operation whose sweeps changed nothing.</summary>
    public static ChildSweep None => new([], [], new EndedChildSessions());

    /// <summary>
    /// The refusal of a command that would lose a record kept here, or take the run inside what it records: what was not
    /// done, each record named with what it holds, why the command would undo the keep, and that it is to be run from
    /// outside - then that nothing was changed where no sweep of the operation ended anything or removed a record, and
    /// otherwise what they did, each session or group they ended and each record they removed - an earlier sweep's of the
    /// same command as this one's: an answer handed to a live engine sweeps, and the claim after it again - the refusal
    /// changing nothing past that; <see langword="null"/> where the sweep kept none.
    /// </summary>
    /// <param name="refused">What was not done, as the refusal begins.</param>
    /// <param name="because">What doing it would leave, as the refusal says it.</param>
    /// <param name="command">The command refused, to be run from outside.</param>
    public string? Refusal(string refused, string because, string command)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(refused);
        ArgumentException.ThrowIfNullOrWhiteSpace(because);
        ArgumentException.ThrowIfNullOrWhiteSpace(command);

        if (HeldHere.Count == 0)
        {
            return null;
        }

        var held = string.Join(
            "; ",
            HeldHere.Select(kept => string.Create(
                CultureInfo.InvariantCulture,
                $"'{kept.Record}' records {LeftSessions.Noun(kept.Group)} {kept.Session}, which holds this very process (pid {kept.Process})")));

        return $"{refused}: {held}, and {because}. Run {command} from outside {(HeldHere.Count == 1 ? "it" : "each")}. {Changed()}";
    }

    /// <summary>What the operation's sweeps changed, as a refusal after one ends: nothing, or each session or group ended and each record removed.</summary>
    private string Changed()
    {
        var all = Operation.All;
        var gone = Operation.Removed;
        var ended = all.Count == 0
            ? null
            : "it ended " + string.Join(", ", all.Select(session => string.Create(CultureInfo.InvariantCulture, $"{LeftSessions.Noun(session.Group)} {session.Session}")));
        var removed = gone.Count == 0
            ? null
            : $"{(ended is null ? "it " : " and ")}removed the record{(gone.Count == 1 ? string.Empty : "s")} {string.Join(", ", gone.Select(file => $"'{file}'"))}";

        return ended is null && removed is null ? "Nothing was changed." : $"Nothing was changed but what its sweep did first: {ended}{removed}.";
    }
}

/// <summary>
/// Keeps the records of the sessions contained children of an orchestrator's steps lead, and of the process groups of
/// what its machine steps' legs - and a side-task's leg tools - start, and ends the ones the process that started them
/// left once it has gone: the one writer and the one reader of <see cref="ChildSessionRecord"/>, wherever it is kept.
/// </summary>
/// <remarks>
/// <para>
/// A record is written by the process runner, through the recorder <see cref="For"/> hands a request or a process scope,
/// once the child is placed in its session or its group and before it is said to have started; and taken back once the
/// child has ended, at its own end or at a stop, and nothing is left in it - a group that still holds what the child left
/// keeps its record. A record is never written by hand.
/// </para>
/// <para>
/// Every command that works an orchestrator sweeps its records (<see cref="SweepAsync(OrchestratorLayout, string)"/>) by one
/// entry order: its record read, whether it is gone or its name taken asked (<see cref="OrchestrationStore.Gone"/>,
/// <see cref="OrchestrationStore.NameTaken"/>) - which reads the mark of its deletion begun beside it - and every refusal
/// the command gives returned, and only then the sweep, right before its first write, so a refusal, or a failure of a read
/// made before the sweep, ends nothing and removes no record, as its "Nothing was changed." says - a write failing after
/// the sweep is said as it is: each agent command right before its first write (<see cref="AgentService"/>; a dry run,
/// or one that finds nothing to do, writes nothing and sweeps nothing; delete-agent of an agent that only reads inside
/// delete-worktree, once every check of the removal has passed - a copy a run or a sweep takes in its tree between the
/// check and the removal still keeps the tree, after the sweep), <c>answer-</c>, <c>amend-</c>, <c>pause-</c> and
/// <c>stop-orchestrator</c> inside the section of the store's door that writes what each hands or asks the run, once that
/// door has read what it writes over (<see cref="OrchestrationStore.AskStopFile"/>), <c>stop-orchestrator --now</c> once
/// the engine is ended, a resume and an answer that goes on with the run at the session's claim (below),
/// <c>create-orchestrator</c> right before it writes, <c>list-orchestrator</c> over the runs it lists once every one is read
/// whole - its record, its state and owner, its agents, their worktrees, its questions and its updates - a start once every refusal of the start has passed, and <c>delete-orchestrator</c> right before the removal,
/// once what the sweep would leave as it is has been read without acting (<see cref="Leaving"/>) and let go by
/// <c>--delete-evidence</c> alone.
/// A session or a group whose owner still runs is its owner's to end and is left as it is; one whose owner has
/// gone was left running by it - killed before it could end it, or a group holding what its child left at its own end -
/// and is ended as a contained child's session is ended at its end -
/// where its leader is still the process recorded, or where no process carries its id, since none is given an id a
/// session or a group still carries, and never where another process has been given it - and its record removed. One
/// that holds the command sweeping - it runs in it, or descends from its leader - is never ended from inside: it is said
/// and left with its record, for a command run from outside it to end, and the sweep answers it kept so
/// (<see cref="ChildSweep.HeldHere"/>): a command that would lose that record - the orchestrator's deletion - or make this
/// process a run's engine inside it - a new run's start, or a session of a run already made, claiming its owner once what
/// <c>stop.json</c> asks and the run's state have read, each sweeping every run of the repository at the act itself, inside
/// the section that decides the owner - refuses over it,
/// changing nothing. An
/// owner on another machine is never taken to have gone, since nothing here can ask that machine. Windows records
/// nothing: a child there is held in a job that ends with the process holding it.
/// </para>
/// <para>
/// A side-task's records are swept by the same sweep (<see cref="SweepAsync(SideTaskLayout, string)"/>), over its own
/// directory: by <c>run-side-task</c> of a side-task it names, once every refusal of the command and of the claim has
/// passed - begun by <c>--name</c> at its claim, before its owner is written; opened again once its set-up has passed too,
/// under the claim, right before its work's first write - one that holds this very process refusing it, for its work would run
/// inside what the next command from outside ends - and by <c>list-side-tasks</c> over every side-task it lists, once each
/// is read.
/// </para>
/// <para>
/// Each session or group a sweep ends with anything still in it is said as it is ended, and kept in the operation's
/// <see cref="EndedChildSessions"/>, which every document the operation answers with says, however it goes on to end.
/// A command may sweep more than once - an answer handed to a live engine, and again at the claim of the session it
/// becomes where that engine left the answer untaken - and says each thing its sweeps say of a record once: a line said of a record before, and an end kept before, are neither said
/// nor kept again by a later sweep of the operation that finds the record as before (<see cref="SaidFirst"/>).
/// </para>
/// </remarks>
/// <param name="fileSystem">Reads, writes and removes the records.</param>
/// <param name="identity">This process, the owner of what it records, and how another process's liveness and start are told.</param>
/// <param name="left">Ends a session or a group its owner left running.</param>
/// <param name="output">Says what a sweep ended, and a record it could not read or remove.</param>
/// <param name="ended">What this operation's sweeps ended, for its documents.</param>
public sealed class ChildSessions(IFileSystem fileSystem, IProcessIdentity identity, LeftSessions left, IHarnessOutput output, EndedChildSessions ended)
{
    /// <summary>What a record is, as a line that cannot read one names it.</summary>
    public const string RecordKind = "the record of a step's child's session or process group";

    private readonly IFileSystem _fileSystem = fileSystem ?? throw new ArgumentNullException(nameof(fileSystem));

    private readonly IProcessIdentity _identity = identity ?? throw new ArgumentNullException(nameof(identity));

    private readonly LeftSessions _left = left ?? throw new ArgumentNullException(nameof(left));

    private readonly IHarnessOutput _output = output ?? throw new ArgumentNullException(nameof(output));

    private readonly EndedChildSessions _ended = ended ?? throw new ArgumentNullException(nameof(ended));

    /// <summary>Reads each step's own record, which says the step a sweep names (<see cref="StepOf"/>).</summary>
    private readonly OrchestrationStore _store = new(fileSystem, output);

    private readonly Lock _gate = new();

    /// <summary>
    /// Each line this operation's sweeps said of a record, by the record's path: a sweep made again - at a claim, a start,
    /// a deletion - that finds the record as before says nothing more of it, and keeps no end of it again.
    /// </summary>
    private readonly HashSet<(string Record, string Line)> _said = [];

    /// <summary>
    /// Where a child of the step kept at <paramref name="stepDirectory"/> records its session or its group, as its request
    /// or its operation's process scope names it.
    /// </summary>
    /// <param name="stepDirectory">The step's own directory.</param>
    public IContainedSessionRecord For(string stepDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(stepDirectory);
        return new Recorder(this, stepDirectory);
    }

    /// <summary>
    /// Ends each session or group a child of the orchestrator's steps leads whose owner has gone, as that owner would have
    /// ended it, and removes its record: said, each, as a line of <paramref name="command"/>, and kept for the documents
    /// the operation answers with (<see cref="EndedChildSessions"/>). One that holds this very process is said and left,
    /// its record with it, and answered as kept so: a command that would lose that record, or take the run inside it,
    /// refuses over it (<see cref="ChildSweep.Refusal"/>).
    /// </summary>
    /// <param name="orchestrator">The orchestrator.</param>
    /// <param name="command">The command sweeping, which its lines name.</param>
    /// <returns>Each session or group ended with anything still in it, and each kept because it holds this very process.</returns>
    public async Task<ChildSweep> SweepAsync(OrchestratorLayout orchestrator, string command)
    {
        ArgumentNullException.ThrowIfNull(orchestrator);
        ArgumentException.ThrowIfNullOrWhiteSpace(command);

        return await SweepAsync(FoundOf(orchestrator), new Unremoved(NextOver($"'{orchestrator.Name}'")), command).ConfigureAwait(false);
    }

    /// <summary>
    /// The sweep of the orchestrator's steps (<see cref="SweepAsync(OrchestratorLayout, string)"/>) that its deletion makes
    /// right before it removes the orchestrator's directory: a record that cannot be removed is said to go with that
    /// directory when the deletion removes it - true whether or not the removal then gets that far, where a mark or a
    /// removal that stops leaves the run for the deletion run again, whose own sweep finds the record - never left for "the
    /// next command over" a run the deletion takes away. Where the sweep keeps a record because it holds this very process
    /// and no deletion of the run has begun, the deletion is refused over it and the run stands, so a record that cannot be
    /// removed is said to wait for the next command over the run, as every other sweep says it; where one has begun - its
    /// mark down (<paramref name="markDown"/>) - every other command refuses the run as being deleted before it sweeps, and
    /// only the deletion run again, from outside it, removes the directory: the record is said to go with it then.
    /// </summary>
    /// <param name="orchestrator">The orchestrator being deleted.</param>
    /// <param name="command">The deletion sweeping, which its lines name.</param>
    /// <param name="markDown">Whether a deletion of the run began before and put its mark down, readable or not.</param>
    /// <returns>Each session or group ended with anything still in it, and each kept because it holds this very process.</returns>
    public async Task<ChildSweep> SweepDeletingAsync(OrchestratorLayout orchestrator, string command, bool markDown)
    {
        ArgumentNullException.ThrowIfNull(orchestrator);
        ArgumentException.ThrowIfNullOrWhiteSpace(command);

        var goesWith = GoesWith($"the directory of '{orchestrator.Name}'", command);

        return await SweepAsync(FoundOf(orchestrator), new Unremoved(goesWith, markDown ? null : NextOver($"'{orchestrator.Name}'")), command).ConfigureAwait(false);
    }


    /// <summary>Each record of the orchestrator's steps, with the end it answers: what a sweep of it finds.</summary>
    private List<Found> FoundOf(OrchestratorLayout orchestrator)
        =>
        [
            .. RecordFiles(orchestrator).Select(one => new Found(
                one.File,
                (record, unreached) => new EndedChildSession(orchestrator.Name, one.Agent, one.Step, record.Session, record.Program, record.Owner.ProcessId, unreached, record.Group))),
        ];

    /// <summary>What a record that cannot be removed is said to wait for: the next command over <paramref name="over"/>, whose sweep removes it.</summary>
    private static string NextOver(string over) => $"The next command over {over} removes it.";

    /// <summary>
    /// What a record that cannot be removed is said to go with: <paramref name="removed"/>, which holds it, when
    /// <paramref name="command"/> removes it - said as what holds whether or not that removal then gets that far.
    /// </summary>
    private static string GoesWith(string removed, string command) => $"It goes with {removed} when {command} removes it.";

    /// <summary>
    /// What a sweep says becomes of a record it could not remove, as the line that says so ends: <paramref name="Said"/>,
    /// or, where the sweep keeps a record because it holds this very process and that keeps what holds the records standing -
    /// its command refusing over it - <paramref name="WhereHeld"/>. The one reading of it is <see cref="Of"/>.
    /// </summary>
    /// <param name="Said">What becomes of it.</param>
    /// <param name="WhereHeld">What becomes of it where a record kept here stands in the way; null where none does.</param>
    private sealed record Unremoved(string Said, string? WhereHeld = null)
    {
        /// <summary>What is said, once the sweep knows whether it kept a record because it holds this very process.</summary>
        /// <param name="held">Whether it kept one.</param>
        public string Of(bool held) => held && WhereHeld is { } where ? where : Said;
    }

    /// <summary>
    /// Ends each session or group the leg tools of <paramref name="sideTask"/> started whose owner has gone - an earlier
    /// process of the side-task, killed before it ended them - and removes its record, by the one sweep an orchestrator's
    /// steps are swept by (<see cref="SweepAsync(OrchestratorLayout, string)"/>), over the side-task's own records: said,
    /// kept for the documents and answered as that one's are, one that holds this very process said and left with its
    /// record.
    /// </summary>
    /// <param name="sideTask">The side-task.</param>
    /// <param name="command">The command sweeping, which its lines name.</param>
    /// <returns>Each session or group ended with anything still in it, and each kept because it holds this very process.</returns>
    public async Task<ChildSweep> SweepAsync(SideTaskLayout sideTask, string command)
    {
        ArgumentNullException.ThrowIfNull(sideTask);
        ArgumentException.ThrowIfNullOrWhiteSpace(command);

        List<Found> found =
        [
            .. Files(sideTask.Directory).Select(file => new Found(
                file,
                (record, unreached) => new EndedChildSession(null, null, null, record.Session, record.Program, record.Owner.ProcessId, unreached, record.Group, sideTask.Name))),
        ];

        return await SweepAsync(found, new Unremoved(NextOver($"the side-task '{sideTask.Name}'")), command).ConfigureAwait(false);
    }

    /// <summary>
    /// Ends each session or group the children of one directory's operation started whose owner has gone - a held run's
    /// keeper on a host, ended before it ended them - and removes its record, by the one sweep an orchestrator's steps are
    /// swept by (<see cref="SweepAsync(OrchestratorLayout, string)"/>), over the records kept in
    /// <paramref name="directory"/> (<see cref="For"/>), which its command removes - a held run's journal, which its
    /// keeper's host agent removes once the run is forgotten: a record that cannot be removed is said to go with <paramref name="removed"/> when
    /// <paramref name="command"/> removes it - true whether or not that removal then gets that far, where one kept is
    /// removed by a later sweep that finds it - never left for "the next command over" what the command takes away. The
    /// removal goes on whatever the sweep kept, so a record kept because it holds this very process is said so too.
    /// </summary>
    /// <param name="directory">The directory its children were recorded in.</param>
    /// <param name="removed">What holds the records and goes next, as a record that could not be removed is said to go with it.</param>
    /// <param name="command">The command sweeping, which its lines name.</param>
    /// <returns>Each session or group ended with anything still in it, and each kept because it holds this very process.</returns>
    public async Task<ChildSweep> SweepRemovingAsync(string directory, string removed, string command)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        ArgumentException.ThrowIfNullOrWhiteSpace(removed);
        ArgumentException.ThrowIfNullOrWhiteSpace(command);

        return await SweepAsync(FoundIn(directory), new Unremoved(GoesWith(removed, command)), command).ConfigureAwait(false);
    }

    /// <summary>Each record kept in <paramref name="directory"/> (<see cref="For"/>), with the end it answers: what a sweep of it finds.</summary>
    private List<Found> FoundIn(string directory)
        =>
        [
            .. Files(directory).Select(file => new Found(
                file,
                (record, unreached) => new EndedChildSession(null, null, null, record.Session, record.Program, record.Owner.ProcessId, unreached, record.Group))),
        ];

    /// <summary>
    /// The one sweep: each record of <paramref name="found"/> whose owner has gone ended as that owner would have ended
    /// it, and removed - what it ended said and kept once in the operation - and one that holds this very process said
    /// and left with its record. Each record that could not be removed is said once every record was swept, with what
    /// becomes of it as the sweep then knows it (<see cref="Unremoved.Of"/>).
    /// </summary>
    /// <param name="found">The records, in the order each is swept, each with the end it answers.</param>
    /// <param name="unremoved">What becomes of a record that could not be removed, as the line that says so ends.</param>
    /// <param name="command">The command sweeping, which its lines name.</param>
    private async Task<ChildSweep> SweepAsync(List<Found> found, Unremoved unremoved, string command)
    {
        var ended = new List<EndedChildSession>();
        var heldHere = new List<HeldChildSession>();
        var unremovable = new List<(string File, string Why)>();

        foreach (var (file, end) in found)
        {
            if (Read(file, command) is not { } recorded)
            {
                continue;
            }

            var (fate, record) = FateOf(recorded);

            // A session or a group whose owner runs is its owner's to end, and one whose owner nothing here can ask after
            // is left with it (FateOf).
            if (fate is Fate.Owners or Fate.Elsewhere)
            {
                continue;
            }

            HeldEnding ending = default;

            if (fate == Fate.Ended)
            {
                try
                {
                    ending = await _left.EndAsync(record.Session, record.Group).ConfigureAwait(false);
                }
                catch (PlatformNotSupportedException ex)
                {
                    Warn(command, file, $"'{file}' is {RecordKind}, which this system never writes: {ReportText.Sentence(ex.Message)} It was left as it is.");
                    continue;
                }
            }

            // One that holds this very process - the command runs in it, or descends from its leader - is never ended from
            // inside: it is said and left with its record, for a command run from outside it to end.
            if (ending.HoldsThisProcess)
            {
                Warn(command, file, $"'{file}' is {RecordKind}, and {ending.Unreached}. It was left as it is, for a command run from outside it to end.");
                heldHere.Add(new HeldChildSession(file, record.Session, record.Group, _identity.CurrentId));
                continue;
            }

            // Ended, or holding nothing any more - its id another process's, or nothing left in it - the record has nothing
            // left to name.
            if (Remove(file) is { } why)
            {
                unremovable.Add((file, why));
            }
            else
            {
                _ended.Removing(file);
            }

            if (ending.Found)
            {
                var session = end(record, ending.Unreached);
                var line = Line(session);

                // Said, and kept for the documents, once in the operation; each sweep answers what it ended itself.
                if (SaidFirst(file, line))
                {
                    _output.Info(command, line);
                    _ended.Add(session);
                }

                ended.Add(session);
            }
        }

        // What becomes of a record that could not be removed holds only once the sweep knows whether it kept one that holds
        // this very process - which may come after it - so each is said here, in the order found.
        var said = unremoved.Of(heldHere.Count > 0);

        foreach (var (file, why) in unremovable)
        {
            Warn(command, file, $"'{file}', {RecordKind}, could not be removed: {why} {said}");
        }

        return new ChildSweep(ended, heldHere, _ended);
    }

    /// <summary>
    /// Sweeps each of <paramref name="orchestrators"/> in turn (<see cref="SweepAsync(OrchestratorLayout, string)"/>) as one
    /// sweep: what <c>list-orchestrator</c> makes over the runs it lists - every one read whole first, one gone or being
    /// deleted passed over and never swept - and what every command that makes this process a run's engine reads over every
    /// run of the repository once its refusals have passed, a claim's reads of what <c>stop.json</c> asks and of the run's
    /// state among them - a record of any run kept because its session holds this process
    /// refuses the engine (<see cref="ChildSweep.Refusal"/>).
    /// </summary>
    /// <param name="orchestrators">The orchestrators, in the order each is swept.</param>
    /// <param name="command">The command sweeping, which its lines name.</param>
    /// <returns>What each sweep ended and kept, in the order of the orchestrators and of their records.</returns>
    public async Task<ChildSweep> SweepAsync(IEnumerable<OrchestratorLayout> orchestrators, string command)
    {
        ArgumentNullException.ThrowIfNull(orchestrators);
        ArgumentException.ThrowIfNullOrWhiteSpace(command);

        var ended = new List<EndedChildSession>();
        var heldHere = new List<HeldChildSession>();

        foreach (var orchestrator in orchestrators)
        {
            var swept = await SweepAsync(orchestrator, command).ConfigureAwait(false);

            ended.AddRange(swept.Ended);
            heldHere.AddRange(swept.HeldHere);
        }

        return new ChildSweep(ended, heldHere, _ended);
    }

    /// <summary>
    /// Whether <paramref name="line"/> is said of the record at <paramref name="record"/> for the first time in this
    /// operation: the one guard over what its sweeps say and keep, so a command that sweeps more than once says each line,
    /// and keeps each end, once.
    /// </summary>
    /// <param name="record">The record's path.</param>
    /// <param name="line">What is said of it.</param>
    private bool SaidFirst(string record, string line)
    {
        lock (_gate)
        {
            return _said.Add((record, line));
        }
    }

    /// <summary>Warns, as a line of <paramref name="command"/>, what a sweep says of the record at <paramref name="record"/> - once in the operation (<see cref="SaidFirst"/>), and once the record the sweep holds is let go.</summary>
    /// <param name="command">The command sweeping.</param>
    /// <param name="record">The record's path.</param>
    /// <param name="line">What is said of it.</param>
    private void Warn(string command, string record, string line)
    {
        if (SaidFirst(record, line))
        {
            MachineWideFile.Afterwards(() => _output.Warn(command, line));
        }
    }

    /// <summary>The line a command says a session or a group it ended with.</summary>
    /// <param name="session">The session or group ended.</param>
    public static string Line(EndedChildSession session)
    {
        ArgumentNullException.ThrowIfNull(session);

        var whose = session.SideTask is { } task ? $"the side-task '{task}'"
            : session.Agent is null ? $"step '{session.Step}' of '{session.Orchestrator}'"
            : $"step '{session.Step}' of agent '{session.Agent}' of '{session.Orchestrator}'";

        return string.Create(
            CultureInfo.InvariantCulture,
            $"{whose} left {LeftSessions.Noun(session.Group)} {session.Session} ('{session.Program}') running, and the process that started it (pid {session.Owner}) has gone; it was ended{(session.Unreached is { } unreached ? $", and {unreached}" : string.Empty)}");
    }

    /// <summary>
    /// Writes the record of a session or a group placed in the step at <paramref name="stepDirectory"/>, whole: under the
    /// start the step that placed its leader said, or where it said none, the leader's own as it is read now.
    /// </summary>
    /// <returns>The record's path.</returns>
    /// <exception cref="IOException">
    /// It could not be written - the leader's start among what could not be read, since a record that cannot tell its
    /// leader from a later process given its id could never be acted on, and a group left with no record is never swept.
    /// </exception>
    /// <exception cref="InvalidOperationException">The record would not read back: a defect of what wrote it.</exception>
    private string Write(string stepDirectory, int leader, string? started, string program, bool group)
    {
        var stamp = started is { Length: > 0 } said ? said : _identity.StampOf(leader);
        var file = OrchestratorLayout.ChildFile(stepDirectory, leader);

        if (stamp is not { Length: > 0 })
        {
            throw new IOException(
                string.Create(CultureInfo.InvariantCulture, $"the start of process {leader}, which leads it, could not be read, so nothing could tell it from a later process given its id"));
        }

        var record = new ChildSessionRecord
        {
            Session = leader,
            Group = group,
            Started = stamp,
            Program = program,
            Owner = new ChildSessionOwner(_identity.CurrentMachine, _identity.CurrentId, _identity.Current) { System = _identity.CurrentSystem },
        };

        if (record.Problem() is { } problem)
        {
            throw new InvalidOperationException($"Refusing to write '{file}', which would not read back: {problem}.");
        }

        _fileSystem.CreateDirectory(OrchestratorLayout.ChildrenDirectory(stepDirectory));

        // Its owner's system beside it first, never in it: a build before this one reads a record strictly.
        RecordedSystems.Write(_fileSystem, file, [record.Owner], () => JsonStateFile.Write(_fileSystem, file, record, CancellationToken.None), CancellationToken.None);

        return file;
    }

    /// <summary>
    /// Every record of the orchestrator's steps, the run's and each agent's, with the agent and the step it was found
    /// under (<see cref="StepOf"/>), in the order of their paths.
    /// </summary>
    private List<(string File, string? Agent, string Step)> RecordFiles(OrchestratorLayout orchestrator)
    {
        var found = new List<(string File, string? Agent, string Step)>();

        // A step's own record is read only where its directory keeps a child's record: once a step, whatever it keeps.
        foreach (var (step, agent, files) in StepsHoldingRecords(orchestrator))
        {
            var said = StepOf(orchestrator, step);
            found.AddRange(files.Select(file => (file, agent, said)));
        }

        return found;
    }

    /// <summary>
    /// Each step of the orchestrator, the run's and each agent's, whose directory keeps a child's record, with the agent it
    /// was found under and its records in order: where a sweep, and a reading of what one would leave, find them.
    /// </summary>
    private IEnumerable<(string Step, string? Agent, List<string> Files)> StepsHoldingRecords(OrchestratorLayout orchestrator)
    {
        foreach (var (agent, root) in orchestrator.StepRoots(_fileSystem))
        {
            foreach (var step in OrchestratorLayout.StepDirectoriesIn(_fileSystem, root))
            {
                if (Files(step) is { Count: > 0 } files)
                {
                    yield return (step, agent, files);
                }
            }
        }
    }

    /// <summary>
    /// The step kept at <paramref name="stepDirectory"/> as a person names it, by its own record
    /// (<see cref="OrchestratorLayout.StepRecordFileName"/>): in a run this build began, whose directory and id are its key
    /// (<see cref="OrchestratorLayout.StepDirectoryName"/>), spelt where it is said from the links its record and the
    /// records of each instance it stands in keep - each the key it stands in and its own mark - by the one climb up a
    /// run's links (<see cref="FlowInstanceTree.SpeltUp"/>); the key its record names where a record on the way does not
    /// read, or keeps a link that does not make its key - one that stands in itself, or in one that stands in it, as a
    /// damaged record could - which nothing can spell; and in a run an earlier release began, the instance its record
    /// names, which is its spelling. Where no record reads there, the step is named by where it is kept, its directory's
    /// path.
    /// </summary>
    /// <param name="orchestrator">The run, whose own steps' directories keep the records of the groups a step stands in.</param>
    /// <param name="stepDirectory">The step's own directory.</param>
    internal string StepOf(OrchestratorLayout orchestrator, string stepDirectory)
    {
        ArgumentNullException.ThrowIfNull(orchestrator);

        if (RecordIn(stepDirectory) is not { } record)
        {
            return stepDirectory;
        }

        if (record.Mark is not { } mark)
        {
            return record.Instance;
        }

        return FlowInstanceTree.SpeltUp(
                new(record.Instance, record.Parent, mark),
                parent => RecordIn(orchestrator.InstanceDirectory(_fileSystem, parent, agent: null)) is { Mark: { } held } above ? new(above.Instance, above.Parent, held) : null)
            ?? record.Instance;
    }

    /// <summary>The record kept in <paramref name="stepDirectory"/>, or null where none reads there.</summary>
    private FlowStepRecord? RecordIn(string stepDirectory)
        => _store.ReadStepRecordOrWhy(Path.Combine(stepDirectory, OrchestratorLayout.StepRecordFileName)).Record;

    /// <summary>The records of the step kept at <paramref name="stepDirectory"/>, in order.</summary>
    private List<string> Files(string stepDirectory)
    {
        var children = OrchestratorLayout.ChildrenDirectory(stepDirectory);

        return _fileSystem.IsDirectoryOrUnlooked(children)
            ? [.. _fileSystem.EnumerateFiles(children, recursive: false)
                .Where(file => file.EndsWith(OrchestratorLayout.ChildExtension, StringComparison.Ordinal))
                .Order(StringComparer.Ordinal)]
            : [];
    }

    /// <summary>
    /// The record at <paramref name="file"/>, strictly; null - and said - where it does not read as one, which is left as
    /// it is: a record is never guessed at, and no process is ended on one.
    /// </summary>
    private ChildSessionRecord? Read(string file, string command)
    {
        var (record, unread) = ReadOrWhy(file);

        if (unread is not null)
        {
            Warn(command, file, unread.Said);
        }

        return record;
    }

    /// <summary>
    /// The record at <paramref name="file"/>, strictly, its owner's system read beside it; or, where it does not read as
    /// one, why - as a sweep says it, and as a reading of what a sweep would leave names it (<see cref="Leaving"/>) - with
    /// nothing said here: the one reading of a record.
    /// </summary>
    private (ChildSessionRecord? Record, Unread? Why) ReadOrWhy(string file)
    {
        string why;

        try
        {
            var record = JsonStateFile.Read<ChildSessionRecord>(_fileSystem, file);

            if (record?.Problem() is null && record is not null)
            {
                return (RecordedSystems.Read(_fileSystem, file).Of(record.Owner) is { } system
                    ? record with { Owner = record.Owner with { System = system } }
                    : record, null);
            }

            why = record?.Problem() ?? "it holds null";
        }
        catch (BesideRecordUnreadException ex)
        {
            // The file beside it, named itself with what removing it does: never the record, which reads.
            return (null, new Unread(
                $"{ex.Message} The record was left as it is, and nothing it names was ended.",
                $"has '{ex.File}' beside it, which does not read as this build writes it: {ex.Why.TrimEnd('.')}"));
        }
        catch (JsonException ex)
        {
            why = ex.Message.TrimEnd('.');
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            why = $"it could not be read: {ex.Message.TrimEnd('.')}";
        }

        return (null, new Unread(
            $"'{file}' is {RecordKind}, and does not read as one: {why}. It was left as it is, and nothing it names was ended.",
            $"does not read as one: {why}"));
    }

    /// <summary>Why a record does not read: as a sweep says it, whole, and as a clause after the record's path names it.</summary>
    /// <param name="Said">The line a sweep warns.</param>
    /// <param name="Clause">What the record does, said after its path: <c>does not read as one: ...</c>.</param>
    private sealed record Unread(string Said, string Clause);

    /// <summary>
    /// What a sweep does with a record that reads, decided before it acts on anything (<see cref="FateOf"/>): the one rule of
    /// a sweep, and of a reading of what one would leave (<see cref="Leaving"/>).
    /// </summary>
    private enum Fate
    {
        /// <summary>Its owner runs on this system: its owner's to end, and left as it is.</summary>
        Owners,

        /// <summary>
        /// Its owner is another system's or another machine's, which nothing here can ask whether it still runs, so it is
        /// never taken to have gone: left as it is.
        /// </summary>
        Elsewhere,

        /// <summary>
        /// Its owner has gone, and the session or the group is led by the process recorded - or by none, its leader gone as
        /// the hard stop that ended the engine's tree took it, what it led perhaps still holding what was handed on, and no
        /// later process is given the id a session or a group still carries: ended, where this system ends one.
        /// </summary>
        Ended,

        /// <summary>Its owner has gone, and another process has been given its leader's id since: it had ended, and its record goes.</summary>
        Gone,
    }

    /// <summary>
    /// What a sweep does with <paramref name="record"/>, decided before it acts, and the record by the ids of this system. One made inside an isolation names its leader by the id it
    /// has there, so its session or group is ended by the leader's id here, never by that one, which is another's here; its leader gone, no id of it is left to end by, and what it led ends
    /// with the isolation.
    /// </summary>
    /// <param name="record">A record that reads.</param>
    private (Fate Fate, ChildSessionRecord Record) FateOf(ChildSessionRecord record)
    {
        var owner = _identity.Find(record.Owner);

        if (!owner.Known || owner.Id is not null)
        {
            return (owner.Known ? Fate.Owners : Fate.Elsewhere, record);
        }

        if (!_identity.IsHere(record.Owner))
        {
            return _identity.Find(record.Owner.Machine, record.Session, record.Started, record.Owner.System).Id is { } here
                ? (Fate.Ended, record with { Session = here })
                : (Fate.Gone, record);
        }

        return (_identity.IsSame(record.Session, record.Started) || !_identity.IsAlive(record.Session, stamp: null) ? Fate.Ended : Fate.Gone, record);
    }

    /// <summary>
    /// Each record of the orchestrator's steps a sweep of it (<see cref="SweepAsync(OrchestratorLayout, string)"/>) would
    /// leave as it is, nothing it names ever ended - one that does not read as one, one whose owner is another system's or
    /// another machine's, which nothing here can ask after, and one whose owner here has gone where this system ends no
    /// session or group (<see cref="LeftSessions.Unended"/>) - read by the sweep's own reading and decided by its own rule
    /// (<see cref="FateOf"/>), without acting: nothing is said, ended or removed. One whose owner runs here is its owner's to
    /// end, and not among them. What delete-orchestrator keeps unless --delete-evidence lets it go with the run, asked
    /// before any session is ended, so a refusal over one leaves everything as it was.
    /// </summary>
    /// <param name="orchestrator">The orchestrator.</param>
    /// <returns>Each such record, with what it does that leaves it, in the order a sweep finds them.</returns>
    public IReadOnlyList<LeftChildRecord> Leaving(OrchestratorLayout orchestrator)
    {
        ArgumentNullException.ThrowIfNull(orchestrator);

        var left = new List<LeftChildRecord>();

        foreach (var (_, _, files) in StepsHoldingRecords(orchestrator))
        {
            foreach (var file in files)
            {
                var (record, unread) = ReadOrWhy(file);

                if (unread is not null)
                {
                    left.Add(new LeftChildRecord(file, unread.Clause));
                    continue;
                }

                var (fate, here) = FateOf(record!);

                switch (fate)
                {
                    case Fate.Elsewhere:
                        left.Add(new LeftChildRecord(file, $"names its owner as {_identity.Name(record!.Owner)}, which cannot be asked from here whether it still runs"));
                        break;

                    case Fate.Ended when _left.Unended(here.Session, here.Group) is { } unended:
                        left.Add(new LeftChildRecord(file, $"names what its owner, gone since, left running, and {unended}"));
                        break;
                }
            }
        }

        return left;
    }

    /// <summary>Removes a record: null where it went; where it could not be removed, why, as a sentence for its sweep to say.</summary>
    private string? Remove(string file)
    {
        try
        {
            RecordedSystems.RemoveWithRecord(_fileSystem, file);
            return null;
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return ReportText.Sentence(ex.Message);
        }
    }

    /// <summary>A record a sweep found, with the end it answers once what the record names is ended.</summary>
    /// <param name="File">The record's path.</param>
    /// <param name="Ended">What it answers ended, from the record and what of it could not be reached.</param>
    private sealed record Found(string File, Func<ChildSessionRecord, string?, EndedChildSession> Ended);

    /// <summary>The recorder a child's request or its process scope hands the runner: the record written once it is placed, and taken back once it has ended.</summary>
    /// <param name="sessions">The records.</param>
    /// <param name="stepDirectory">The step's own directory.</param>
    private sealed class Recorder(ChildSessions sessions, string stepDirectory) : IContainedSessionRecord
    {
        private string? _file;

        public void Placed(int leader, string? started, string program, bool group)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(program);
            _file = sessions.Write(stepDirectory, leader, started, program, group);
        }

        public void Ended()
        {
            if (_file is { } file)
            {
                RecordedSystems.RemoveWithRecord(sessions._fileSystem, file);
                _file = null;
            }
        }
    }
}
