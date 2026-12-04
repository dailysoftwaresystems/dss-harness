using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using DssHarness.Core.Agents.SideTasks;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Output;
using DssHarness.Core.Processes;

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
public sealed record ChildSessionOwner(string Machine, int ProcessId, string? Stamp = null);

/// <summary>A session or a process group a sweep ended, as a command's document names it.</summary>
/// <param name="Orchestrator">The orchestrator whose step left it; null for a side-task's.</param>
/// <param name="Agent">The agent whose step left it; null for a step of the run that no agent owns, and for a side-task's.</param>
/// <param name="Step">The step instance that left it; null for a side-task's.</param>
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
/// What a sweep did (<see cref="ChildSessions.SweepAsync(OrchestratorLayout, string)"/>): each session or group it ended with anything still in it,
/// and each it kept because it holds this very process - which a command that would lose its record, or take the run
/// inside it, refuses over (<see cref="Refusal"/>).
/// </summary>
/// <param name="Ended">Each session or group ended with anything still in it, in the order its record was found.</param>
/// <param name="HeldHere">Each kept because it holds this very process, in the order its record was found.</param>
public sealed record ChildSweep(IReadOnlyList<EndedChildSession> Ended, IReadOnlyList<HeldChildSession> HeldHere)
{
    /// <summary>A sweep that found nothing to end and kept nothing.</summary>
    public static ChildSweep None { get; } = new([], []);

    /// <summary>
    /// The refusal of a command that would lose a record kept here, or take the run inside what it records: what was not
    /// done, each record named with what it holds, why the command would undo the keep, and that it is to be run from
    /// outside - nothing changed; <see langword="null"/> where the sweep kept none.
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

        return $"{refused}: {held}, and {because}. Run {command} from outside {(HeldHere.Count == 1 ? "it" : "each")}. Nothing was changed.";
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
/// Every command that works an orchestrator sweeps its records first (<see cref="SweepAsync(OrchestratorLayout, string)"/>), before it reads anything
/// else of it: a session or a group whose owner still runs is its owner's to end and is left as it is; one whose owner has
/// gone was left running by it - killed before it could end it, or a group holding what its child left at its own end -
/// and is ended as a contained child's session is ended at its end -
/// where its leader is still the process recorded, or where no process carries its id, since none is given an id a
/// session or a group still carries, and never where another process has been given it - and its record removed. One
/// that holds the command sweeping - it runs in it, or descends from its leader - is never ended from inside: it is said
/// and left with its record, for a command run from outside it to end, and the sweep answers it kept so
/// (<see cref="ChildSweep.HeldHere"/>): a command that would lose that record - the orchestrator's deletion - or make this
/// process a run's engine inside it - a new run's start, or a session of a run already made, claiming its owner, each
/// sweeping every run of the repository at the act itself, inside the section that decides the owner - refuses over it,
/// changing nothing. An
/// owner on another machine is never taken to have gone, since nothing here can ask that machine. Windows records
/// nothing: a child there is held in a job that ends with the process holding it.
/// </para>
/// <para>
/// A side-task's records are swept by the same sweep (<see cref="SweepAsync(SideTaskLayout, string)"/>), over its own
/// directory: by <c>run-side-task</c> of a side-task it names, before anything of it runs or it is claimed - one that
/// holds this very process refusing it, for its work would run inside what the next command from outside ends - and by
/// <c>list-side-tasks</c> over every side-task it lists.
/// </para>
/// <para>
/// Each session or group a sweep ends with anything still in it is said as it is ended, and kept in the operation's
/// <see cref="EndedChildSessions"/>, which every document the operation answers with says, however it goes on to end.
/// A command sweeps more than once - as it begins, and again at the act that decides on what a sweep keeps - and says
/// each thing its sweeps say of a record once: a line said of a record before, and an end kept before, are neither said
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

        List<Found> found =
        [
            .. RecordFiles(orchestrator).Select(one => new Found(
                one.File,
                (record, unreached) => new EndedChildSession(orchestrator.Name, one.Agent, one.Step, record.Session, record.Program, record.Owner.ProcessId, unreached, record.Group))),
        ];

        return await SweepAsync(found, $"'{orchestrator.Name}'", command).ConfigureAwait(false);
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

        return await SweepAsync(found, $"the side-task '{sideTask.Name}'", command).ConfigureAwait(false);
    }

    /// <summary>
    /// The one sweep: each record of <paramref name="found"/> whose owner has gone ended as that owner would have ended
    /// it, and removed - what it ended said and kept once in the operation - and one that holds this very process said
    /// and left with its record.
    /// </summary>
    /// <param name="found">The records, in the order each is swept, each with the end it answers.</param>
    /// <param name="over">What the records are kept over, as a record that could not be removed names the next command over it.</param>
    /// <param name="command">The command sweeping, which its lines name.</param>
    private async Task<ChildSweep> SweepAsync(List<Found> found, string over, string command)
    {
        var ended = new List<EndedChildSession>();
        var heldHere = new List<HeldChildSession>();

        foreach (var (file, end) in found)
        {
            if (Read(file, command) is not { } record)
            {
                continue;
            }

            // A session or a group whose owner runs is its owner's to end.
            if (_identity.Stands(record.Owner.Machine, record.Owner.ProcessId, record.Owner.Stamp))
            {
                continue;
            }

            // Led by the process recorded, it is ended. Led by none - its leader gone, as the hard stop that ended the
            // engine's tree took it - what it led may still hold what was handed on, and no later process is given the id
            // a session or a group still carries, so that is ended too. Led by another process given its id, it had ended.
            HeldEnding ending = default;

            if (_identity.IsSame(record.Session, record.Started) || !_identity.IsAlive(record.Session, stamp: null))
            {
                try
                {
                    ending = await _left.EndAsync(record.Session, record.Group).ConfigureAwait(false);
                }
                catch (PlatformNotSupportedException ex)
                {
                    Warn(command, file, $"'{file}' is {RecordKind}, which this system never writes: {ex.Message.TrimEnd('.')}. It was left as it is.");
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
            Remove(file, command, over);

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

        return new ChildSweep(ended, heldHere);
    }

    /// <summary>
    /// Sweeps each of <paramref name="orchestrators"/> in turn (<see cref="SweepAsync(OrchestratorLayout, string)"/>) as one
    /// sweep: what <c>list-orchestrator</c> makes over every orchestrator of the repository, and what every command that
    /// makes this process a run's engine reads first - a record of any run kept because its session holds this process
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

        return new ChildSweep(ended, heldHere);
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

    /// <summary>Warns, as a line of <paramref name="command"/>, what a sweep says of the record at <paramref name="record"/> - once in the operation (<see cref="SaidFirst"/>).</summary>
    /// <param name="command">The command sweeping.</param>
    /// <param name="record">The record's path.</param>
    /// <param name="line">What is said of it.</param>
    private void Warn(string command, string record, string line)
    {
        if (SaidFirst(record, line))
        {
            _output.Warn(command, line);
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
            Owner = new ChildSessionOwner(_identity.CurrentMachine, _identity.CurrentId, _identity.Current),
        };

        if (record.Problem() is { } problem)
        {
            throw new InvalidOperationException($"Refusing to write '{file}', which would not read back: {problem}.");
        }

        _fileSystem.CreateDirectory(OrchestratorLayout.ChildrenDirectory(stepDirectory));
        JsonStateFile.Write(_fileSystem, file, record);

        return file;
    }

    /// <summary>
    /// Every record of the orchestrator's steps, the run's and each agent's, with the agent and the step it was found
    /// under, in the order of their paths.
    /// </summary>
    private List<(string File, string? Agent, string Step)> RecordFiles(OrchestratorLayout orchestrator)
    {
        var found = new List<(string File, string? Agent, string Step)>();

        foreach (var step in Directories(orchestrator.StepsDirectory))
        {
            found.AddRange(Files(step).Select(file => (file, (string?)null, Name(step))));
        }

        foreach (var agent in Directories(orchestrator.AgentsDirectory))
        {
            foreach (var step in Directories(orchestrator.AgentStepsDirectory(Name(agent))))
            {
                found.AddRange(Files(step).Select(file => (file, (string?)Name(agent), Name(step))));
            }
        }

        return found;
    }

    /// <summary>The directories within <paramref name="directory"/>, in order; none where it is not there.</summary>
    private List<string> Directories(string directory)
        => _fileSystem.DirectoryExists(directory) ? [.. _fileSystem.EnumerateDirectories(directory).Order(StringComparer.Ordinal)] : [];

    /// <summary>The records of the step kept at <paramref name="stepDirectory"/>, in order.</summary>
    private List<string> Files(string stepDirectory)
    {
        var children = OrchestratorLayout.ChildrenDirectory(stepDirectory);

        return _fileSystem.DirectoryExists(children)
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
        string why;

        try
        {
            var record = JsonStateFile.Read<ChildSessionRecord>(_fileSystem, file);

            if (record?.Problem() is null && record is not null)
            {
                return record;
            }

            why = record?.Problem() ?? "it holds null";
        }
        catch (JsonException ex)
        {
            why = ex.Message.TrimEnd('.');
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            why = $"it could not be read: {ex.Message.TrimEnd('.')}";
        }

        Warn(command, file, $"'{file}' is {RecordKind}, and does not read as one: {why}. It was left as it is, and nothing it names was ended.");
        return null;
    }

    /// <summary>Removes a record; one that cannot be removed is said, and left for the next command's sweep over <paramref name="over"/>.</summary>
    private void Remove(string file, string command, string over)
    {
        try
        {
            _fileSystem.DeleteFile(file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Warn(command, file, $"'{file}', {RecordKind}, could not be removed: {ex.Message.TrimEnd('.')}. The next command over {over} removes it.");
        }
    }

    /// <summary>A record a sweep found, with the end it answers once what the record names is ended.</summary>
    /// <param name="File">The record's path.</param>
    /// <param name="Ended">What it answers ended, from the record and what of it could not be reached.</param>
    private sealed record Found(string File, Func<ChildSessionRecord, string?, EndedChildSession> Ended);

    /// <summary>A directory's own name.</summary>
    private static string Name(string directory) => Path.GetFileName(Path.TrimEndingDirectorySeparator(directory));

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
                sessions._fileSystem.DeleteFile(file);
                _file = null;
            }
        }
    }
}
