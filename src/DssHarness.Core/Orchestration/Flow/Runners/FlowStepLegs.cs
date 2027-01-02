using System.Text.Json.Nodes;
using DssHarness.Core.Agents.Isolation;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Output;
using DssHarness.Core.Processes;
using DssHarness.Core.Platform;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Runs;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>What a step of the engine asks of the one way it runs legs (<see cref="FlowStepLegs"/>).</summary>
/// <param name="Config">The repository's configuration, as the main checkout reads it.</param>
/// <param name="MainCheckout">The main checkout's root.</param>
/// <param name="Tree">The tree the legs work in: the worktree of the agent the step works in, or the main checkout.</param>
/// <param name="StepDirectory">The step's own directory, where the group of what its legs start bound is recorded while anything is in it.</param>
/// <param name="Records">
/// Where the ledger is kept, as the legs' run begins and whole as it ends, with each red leg's failing log where
/// <paramref name="RedLogs"/> says so: the step's own directory for a leg step, a leg tool's call's own folder in it
/// (<see cref="Agents.AgentLegCalls.RecordsOf"/>) for an agent's call.
/// </param>
/// <param name="RedLogs">
/// Whether the log of each red leg's phase that did not pass is kept beside the ledger, whole - a leg a host ran among
/// them, whose log its run brought back to this machine: where the step works in an agent's worktree, which goes, with
/// the run directory in it, when the agent does.
/// </param>
/// <param name="Refused">What an isolation's refusal names: <c>'step'</c>, or a leg tool's call and its step or side-task.</param>
/// <param name="Command">
/// What a line the step says of its legs' work is said as: the step's type - a leg step's, or <c>reason</c> for a leg
/// tool's call its agent makes - or <c>side-task</c> for a side-task's agent's.
/// </param>
public sealed record FlowStepLegsRequest(HarnessConfig Config, string MainCheckout, string Tree, string StepDirectory, string Records, bool RedLogs, string Refused, string Command)
{
    /// <summary>
    /// The step's attempt the legs are run for, which the ledger names, so what an attempt before left in the step's
    /// directory is never read as this one's (<see cref="FlowStepLedgers"/>); null for a leg tool's call, whose ledger stands
    /// in a folder of the call's own.
    /// </summary>
    public int? Attempt { get; init; }

    /// <summary>
    /// Whether what the tree held as the legs ran is kept beside their ledger (<see cref="LegTreeStand"/>): legs that test an
    /// agent's worktree, whose green run shows a cell of its closing record while the tree is as it was, and an agent's own
    /// builds, whose leavings are no edit of it.
    /// </summary>
    public bool KeepsTree { get; init; }

    /// <summary>
    /// The commit whose configuration the legs are read from in place of the tree's file (<see cref="LegRunRequest.Committed"/>), so what is asked of it
    /// before they start is asked of what they run; null where they read the tree's.
    /// </summary>
    public CommittedHarness? Committed { get; init; }

    /// <summary>
    /// What a leg's work writes inside the tool's state beside its tree and its records, by the tree the leg works in -
    /// the workers a sweep makes its arms in; nothing for every other step.
    /// </summary>
    public Func<string, IReadOnlyList<string>> WritesBeside { get; init; } = _ => [];

    /// <summary>
    /// The declarations of the run's graph each red leg's digest is joined with before the step's records are kept
    /// (<see cref="ResultDigest.Declared"/>), asked by the files of the tree its places name and answering null where
    /// there are none to give (<see cref="FlowGraphSyncs.DeclarationsAsync"/>) - each place joined only where its file
    /// holds what the leg built (<see cref="WorkedTree.Built"/>): a leg step's whose legs run in the tree the step works
    /// in; none for every other - a sweep on a copy of a commit, which no graph of the run is of, and a leg tool's call -
    /// whose digests' places stay with no declaration. The step disposes what it answers once every place was asked: it holds
    /// the graph until then.
    /// </summary>
    public Func<IReadOnlyList<string>, CancellationToken, Task<GraphDeclarations?>>? Declarations { get; init; }
}

/// <summary>What a step's legs came to: their run, or the isolation's refusal and nothing run, and the isolation the work was decided under.</summary>
/// <param name="Result">What the legs reached; null where the isolation refused them and nothing ran.</param>
/// <param name="Refusal">The isolation's refusal, as a sentence that says nothing was run; null where the legs ran.</param>
/// <param name="Isolation">The isolation the legs' work was decided under, as a step's output says it.</param>
public sealed record FlowStepLegsRan(LegRunResult? Result, string? Refusal, JsonObject Isolation);

/// <summary>
/// The one way a step of the engine runs legs - a leg step's (<see cref="LegStepRunner"/>) and a leg tool's call an agent
/// makes (<see cref="FlowLegTools"/>) alike: the operating system's isolation of the agents' work decided
/// for the tree before anything starts, and where <c>agentPolicy.isolation</c> is <c>required</c> and this machine has
/// none, nothing run; each leg this machine runs held inside the isolation of its own ground
/// (<see cref="ExecutionGrounds.OfLeg"/>); the legs run under a process scope whose records are kept in the step's own
/// directory (<see cref="ChildSessions.For"/>) - a side-task's own, for its leg tools' calls - so what they start bound is
/// apart from the engine's terminal and a killed engine or side-task leaves none of it running unrecorded: the next
/// command over the run, a resume's first among them, ends it, and for a side-task the next run-side-task of it or
/// list-side-tasks (<see cref="ChildSessions.SweepAsync(Agents.SideTasks.SideTaskLayout, string)"/>); and
/// the ledger, as <c>--json</c> gives it, kept where the step keeps the run's records - written as the legs' run begins,
/// naming the run and its directory of records, whose own record holds each leg's line as it ends (<see cref="RunLog"/>),
/// and whole as it ends, so a crash while the legs work leaves the step where their run stands
/// (<see cref="LegStepRunner.CutAccountOf"/>) - with each red leg's failing log where the step works in an agent's
/// worktree. The write as the run begins is never a reason to lose it: one the file system refuses is said and the legs
/// work on; the write at the run's end is the one that must succeed.
/// </summary>
/// <param name="fileSystem">Keeps the ledger and the red logs.</param>
/// <param name="output">Says a write of the ledger the file system refused as the legs' run began.</param>
/// <param name="children">Records in the step's directory the group of what its legs start bound, while anything is in it.</param>
/// <param name="isolation">Decides the isolation the work of the step's legs is held inside.</param>
/// <param name="git">Reads what the tree holds, where a request keeps it; null where none is asked to.</param>
/// <param name="configs">Reads the tree's own configuration, whose legs are to leave out no test the main checkout's does not; null where the two are not compared.</param>
public sealed class FlowStepLegs(
    IFileSystem fileSystem,
    IHarnessOutput output,
    ChildSessions children,
    IAgentIsolation isolation,
    Git.IGitClient? git = null,
    IConfigStore? configs = null)
{
    /// <summary>
    /// Why no leg of <paramref name="request"/> is run: the configuration its legs are read from has a leg inside an isolation leave out a test
    /// (<see cref="TestInvocation.OwnIsolation"/>) that the main checkout's has it run. A leg left without its red test passes, so what the run's own work
    /// changed of that list is a person's to take: in the main checkout, where they see it. <see langword="null"/> where it leaves out no more, and where the tree has no
    /// configuration of its own, whose legs are read from the main checkout's. One that cannot be read is raised as its legs would raise it, and none of them starts.
    /// </summary>
    private string? LeavesOutMore(FlowStepLegsRequest request)
    {
        if (configs is null)
        {
            return null;
        }

        var tree = request.Tree;
        var file = Path.Combine(tree, HarnessLayout.ConfigFileRelative.Replace('/', Path.DirectorySeparatorChar));

        if ((request.Committed?.Config ?? (fileSystem.IsFileOrUnlooked(file) ? configs.Load(file) : null)) is not { } read)
        {
            return null;
        }

        var more = Testing.TestInvocationResolver.LeftOutMore(request.Config, read);

        return more.Count > 0
            ? $"the {HarnessLayout.ConfigFileRelative} of '{tree}' has a leg inside an isolation leave out {string.Join(", ", more.Select(left => $"'{left.Test}' (leg '{left.Leg}')"))} (ownIsolation), and the main checkout's does not: "
                + "a run's own work takes no test out of what its legs run. Where those tests do start an isolation of their own, a person adds them to the main checkout's; else take them out of the list"
            : null;
    }

    /// <summary>
    /// Runs a step's legs by <paramref name="legs"/>, handed the isolation each leg this machine runs is held inside and the
    /// watch its use case tells of the legs: the isolation decided first, the legs under the step's process scope, the
    /// ledger kept as <paramref name="request"/> says - as their run begins, and whole as it ends.
    /// </summary>
    /// <param name="request">The step's tree, its directories and how its isolation's refusal names it.</param>
    /// <param name="watch">Told all the legs' use case says of them, as it says it; none where the step hears nothing of them.</param>
    /// <param name="legs">
    /// Runs the legs through the step's use case, handed the isolation of each leg's work and the watch the use case is to
    /// tell - which writes the ledger as the run begins, and tells <paramref name="watch"/> all it is told.
    /// </param>
    /// <param name="cancellationToken">Stops the decision of the isolation; the legs are stopped by what <paramref name="legs"/> was given.</param>
    public async Task<FlowStepLegsRan> RunAsync(FlowStepLegsRequest request, ILegRunWatch? watch, Func<ILegIsolation, ILegRunWatch, Task<LegRunResult>> legs, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(legs);

        using var held = await isolation.ForExecutionAsync(request.Config, ExecutionGrounds.OfLegs(request.Config, request.MainCheckout, request.Tree), request.MainCheckout, cancellationToken).ConfigureAwait(false);

        if (held.Refusal(request.Refused) is { } refused)
        {
            return new FlowStepLegsRan(null, $"{refused}. Nothing was run.", held.Record.ToOutput());
        }

        if (LeavesOutMore(request) is { } more)
        {
            return new FlowStepLegsRan(null, $"{more}. Nothing was run.", held.Record.ToOutput());
        }

        LegRunResult result;
        LegTreeStand? stood = null;

        if (request.KeepsTree && git is not null)
        {
            // What an attempt before kept of its tree is never read as this one's.
            FileHolds.RemoveRecord(fileSystem, LegTreeStand.FileIn(request.Records));
            stood = await LegTreeStand.OfAsync(git, request.Tree, cancellationToken).ConfigureAwait(false);
        }

        // What its legs start here is apart from the engine's terminal, so a first interruption typed there leaves it
        // running for the pause to wait out; and the group of each phase - a set-up's up command apart - a leg's keep-awake and
        // what carries a leg to a host is recorded in the step's directory while anything is in it - a side-task's own, for
        // its leg tools' calls - so what a killed engine left is ended by the next command over the run, a resume's first
        // among them, and what a killed side-task left by the next run-side-task of it or list-side-tasks.
        using (ProcessScope.Enter(new ProcessScope(() => children.For(request.StepDirectory))))
        {
            var kept = new LedgerBegun(fileSystem, output, request, watch);

            result = await legs(new StepLegIsolation(isolation, request.Config, request.MainCheckout, request.Tree, request.WritesBeside), kept).ConfigureAwait(false);
        }

        result = await DeclaredAsync(result, request.Declarations, cancellationToken).ConfigureAwait(false);

        // What the legs reached is kept before anything more is asked: no end met after takes it away.
        Keep(result, request);

        if (request.KeepsTree && git is not null && !result.Cancelled)
        {
            await LegTreeStand.KeepAsync(fileSystem, git, request.Tree, request.Records, stood, await LegTreeStand.OfAsync(git, request.Tree, cancellationToken).ConfigureAwait(false), cancellationToken).ConfigureAwait(false);
        }

        return new FlowStepLegsRan(result, null, held.Record.ToOutput());
    }

    /// <summary>
    /// Whether something other than the legs ended <paramref name="result"/>: it was cut off, it reached no leg's line, or
    /// it was stopped by an end raised (<see cref="LegRunResult.EndedBy"/>) - a file every run decides by that the disk would
    /// not give (16) among them - by a refusal of the run or with a leg it placed left with no line. Its ledger then holds only what
    /// its legs reached, which says nothing of what ended it; a run its legs ended - none could run, another run owns its
    /// records - is read by its legs' verdicts like any other.
    /// </summary>
    /// <param name="result">What the legs reached.</param>
    /// <param name="placed">Every leg the run placed, by name.</param>
    public static bool EndedOutsideItsLegs(LegRunResult result, IReadOnlyList<string> placed)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(placed);

        var lines = result.Report.Lines;

        return result.Cancelled
            || lines.Count == 0
            || result.Stopped && (result.EndedBy is not null || HarnessExit.RefusesTheRun(result.ExitCode) || placed.Any(leg => !lines.Any(line => line.Leg == leg)));
    }

    /// <summary>
    /// <paramref name="result"/> with each red leg's digest joined to the declarations <paramref name="declarations"/>
    /// gives for the files of the tree its places name (<see cref="ResultDigest.Declared"/>), so the ledger the step keeps
    /// and the entries it answers hold the same - each place only where its file holds what the leg built
    /// (<see cref="WorkedTree.Built"/>): the graph reads the tree as it is when it is asked, and the step let its tree go
    /// once its legs' copies were made and its legs in the tree ended, so a fold, or anything else, may have written a file
    /// since. A file is asked only where its content as the tree holds it just before the graph is asked is what the leg
    /// built, and joined only where it still is once the graph answered; any other - written since, or one nothing proves
    /// the leg built - says no declaration at its places, never one of code the leg did not build. As it was where nothing
    /// is asked - no declarations given, a run cut off, no red leg with a place in the tree whose file holds what it built,
    /// an ask that answers none - and where a stop comes while the files are read or the graph is asked, for what the legs
    /// reached is kept whatever stops the step after they ended.
    /// </summary>
    private async Task<LegRunResult> DeclaredAsync(
        LegRunResult result,
        Func<IReadOnlyList<string>, CancellationToken, Task<GraphDeclarations?>>? declarations,
        CancellationToken cancellationToken)
    {
        if (declarations is null || result.Cancelled)
        {
            return result;
        }

        // Each red leg's places' files in the tree, by the tree its leg built from: the tree itself, or the one its copy is of.
        var named = result.Report.Lines
            .Where(Joined)
            .Select(line => (Line: line, Tree: line.Tree?.CopyOf ?? line.Tree?.Path, Files: line.Digest!.FilesInTree()))
            .Where(red => red.Files.Count > 0)
            .ToList();

        try
        {
            var before = await HeldAsync(named.SelectMany(red => Proven(red.Line, red.Tree, red.Files, held: null)), cancellationToken).ConfigureAwait(false);
            var asked = named.Select(red => (red.Line, Places: Proven(red.Line, red.Tree, red.Files, before).ToList())).ToList();
            var files = asked.SelectMany(red => red.Places.Select(place => place.File)).Distinct(StringComparer.Ordinal).ToList();

            if (files.Count == 0)
            {
                return result;
            }

            // What the graph answers holds it until every place was asked of it.
            using var declared = await declarations(files, cancellationToken).ConfigureAwait(false);

            if (declared is null)
            {
                return result;
            }

            // Once the graph has answered: a file written while it was asked may have been read as written, and is joined to none.
            var after = await HeldAsync(asked.SelectMany(red => red.Places), cancellationToken).ConfigureAwait(false);
            var joined = asked.ToDictionary<(LedgerLine Line, List<(string Tree, string File)> Places), LedgerLine, HashSet<string>>(
                red => red.Line,
                red => red.Places.Where(place => after[place] == before[place]).Select(place => place.File).ToHashSet(StringComparer.Ordinal),
                ReferenceEqualityComparer.Instance);

            return result with
            {
                Report = result.Report.WithDigests(line => joined.TryGetValue(line, out var held)
                    ? line.Digest!.Declared((file, at) => held.Contains(file) ? declared.At(file, at) : null)
                    : line.Digest),
            };
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return result;
        }

        // A red leg's digest is what a model is handed, and what the step's ledger keeps of it.
        static bool Joined(LedgerLine line) => line.Digest is not null && FlowLegVerdicts.ClassOf(line.Verdict) == FlowLegClass.Red;

        // The places of a red leg's files whose content as the leg built them is known: every one where what the tree holds
        // is not read yet, else those the tree holds as the leg built them.
        static IEnumerable<(string Tree, string File)> Proven(LedgerLine line, string? tree, IReadOnlyList<string> files, IReadOnlyDictionary<(string Tree, string File), FileContent?>? held)
            => tree is null || line.Tree?.Built is not { } built
                ? []
                : files
                    .Where(file => built.TryGetValue(file, out var content) && (held is null || held.GetValueOrDefault((tree, file)) == content))
                    .Select(file => (tree, file));
    }

    /// <summary>
    /// What each of <paramref name="places"/> - a file by the tree it is in and its path below it with forward separators -
    /// holds now, each read once; null for one that is gone or cannot be read.
    /// </summary>
    private async Task<IReadOnlyDictionary<(string Tree, string File), FileContent?>> HeldAsync(IEnumerable<(string Tree, string File)> places, CancellationToken cancellationToken)
    {
        var held = new Dictionary<(string Tree, string File), FileContent?>();

        foreach (var place in places)
        {
            if (held.ContainsKey(place))
            {
                continue;
            }

            try
            {
                held[place] = await FileContentHash.OfAsync(fileSystem, Path.Combine(place.Tree, place.File), cancellationToken).ConfigureAwait(false);
            }
            catch (Exception unread) when (KnownCauses.FileFailure(unread))
            {
                held[place] = null;
            }
        }

        return held;
    }

    /// <summary>
    /// Keeps what the legs reached where <paramref name="request"/> says: the ledger, as <c>--json</c> gives it, with the attempt it
    /// is of; and, where it keeps the red logs (<see cref="FlowStepLegsRequest.RedLogs"/>), for each red leg, the log of its phase that did not pass - and of each shard of its tests
    /// that did not - whole, as it is on this machine (<see cref="LedgerLine.FailingLogs"/>), a host's brought back by its
    /// run, with the stamps of its lines where it has them (<see cref="PhaseLogs.ClockOf"/>).
    /// </summary>
    private void Keep(LegRunResult result, FlowStepLegsRequest request)
    {
        var records = request.Records;

        fileSystem.CreateDirectory(records);
        fileSystem.WriteAllTextAtomic(Path.Combine(records, OrchestratorLayout.StepLedgerFileName), result.ToDocument(path => path, request.Attempt) + "\n", CancellationToken.None);

        if (!request.RedLogs)
        {
            return;
        }

        // The logs of this run's red legs alone: a run before it kept its own, of legs that may be green now.
        var logs = Path.Combine(records, OrchestratorLayout.StepLogsDirectoryName);

        fileSystem.DeleteDirectory(logs);

        foreach (var line in result.Report.Lines.Where(line => FlowLegVerdicts.ClassOf(line.Verdict) == FlowLegClass.Red))
        {
            foreach (var failing in line.FailingLogs.Where(failing => fileSystem.IsFileOrUnlooked(failing.File)))
            {
                fileSystem.CreateDirectory(logs);

                var kept = PhaseLogs.OfLeg(logs, line.Leg, failing.Phase);

                fileSystem.CopyFile(failing.File, kept, overwrite: true);

                // When each line was written goes with the lines; a log an earlier release's host ran, or whose stamps could
                // not be kept, has none.
                if (PhaseLogs.ClockOf(failing.File) is var clock && fileSystem.IsFileOrUnlooked(clock))
                {
                    fileSystem.CopyFile(clock, PhaseLogs.ClockOf(kept), overwrite: true);
                }
            }
        }
    }

    /// <summary>
    /// Where a red leg's log of a phase it did not pass is for a reader of the step, as <paramref name="request"/> kept the
    /// step's records: the copy kept beside the step's ledger where the step keeps one - each attempt's own, which outlives
    /// the agent's worktree - else the log its run's records hold, a host's brought back among them; null where neither is
    /// on this machine (<see cref="LedgerLine.FailingLogs"/>): a host's whose log could not be brought back.
    /// </summary>
    /// <param name="line">The red leg's line.</param>
    /// <param name="phase">The phase it did not pass: the one that stands for the leg, or a shard's of its tests.</param>
    /// <param name="request">Where the step keeps its records, and whether it keeps the red legs' logs beside them.</param>
    public string? LogOf(LedgerLine line, string? phase, FlowStepLegsRequest request)
    {
        ArgumentNullException.ThrowIfNull(line);
        ArgumentNullException.ThrowIfNull(request);

        if (line.FailingLogs.FirstOrDefault(failing => failing.Phase == phase) is not { } log)
        {
            return null;
        }

        var kept = PhaseLogs.OfLeg(Path.Combine(request.Records, OrchestratorLayout.StepLogsDirectoryName), line.Leg, log.Phase);

        return request.RedLogs && fileSystem.IsFileOrUnlooked(kept) ? kept
            : fileSystem.IsFileOrUnlooked(log.File) ? log.File
            : null;
    }

    /// <summary>
    /// A red leg's log of a phase it did not pass as its entry says it (<see cref="RedLog"/>): the log <see cref="LogOf"/>
    /// finds, named for its reader by <paramref name="named"/>, with its whole as it is on this machine - none where it is not
    /// here, or its reader names it by nothing - and the id the root's items are read by, where its reader gives one: a leg
    /// tool's answer, which keeps the digest whole as the entry is made, by the log's id where the answer names one, else the
    /// digest's own (<see cref="Agents.Runtime.KeptResults.HandDigest"/>); a leg step's output by the entry's own name
    /// (<see cref="Agents.Runtime.KeptResults.EntryId"/>), each conversation it is handed to keeping the digest then. Null where
    /// the reader gives no id and no log is named.
    /// </summary>
    /// <param name="line">The red leg's line.</param>
    /// <param name="phase">The phase it did not pass.</param>
    /// <param name="request">Where the step keeps its records.</param>
    /// <param name="named">What the log is named by for its reader, given its path; null where it is named by nothing.</param>
    /// <param name="read">
    /// The id its reader's <c>read_result</c> reads the digest whose root is handed by, given the log's path - null where no
    /// log is named - and the digest (<see cref="RedLog.Read"/>); none where the reader gives none.
    /// </param>
    public RedLog? RedLogOf(LedgerLine line, string? phase, FlowStepLegsRequest request, Func<string, string?> named, Func<string?, ResultDigest, string?>? read = null)
    {
        ArgumentNullException.ThrowIfNull(named);

        var log = LogOf(line, phase, request);
        var red = log is null ? null : RedLog.Of(named(log), WholeLog.Of(fileSystem, log));

        return read is null ? red
            : (red ?? RedLog.None) with { Read = digest => read(red is null ? null : log, digest) };
    }

    /// <summary>
    /// Writes the ledger a step keeps as its legs' run claims its directory of records: the run, that directory and the step's attempt named, no
    /// leg, as <c>--json</c> gives a run something other than its legs ended
    /// (<see cref="LedgerReport.ToJson(int, string, string?, Func{string, string}?, RunId?, string?, IReadOnlyList{string}?, HarnessException?, int?, IReadOnlyList{System.Text.Json.Nodes.JsonObject}?, Results.EndMend?)"/>) -
    /// what it is where a crash leaves it, and enough: what each leg reached is the run's own record's
    /// (<see cref="RunLog"/>), a line as each ends, so nothing here is written again until the run's end writes the ledger
    /// whole over it. Everything it is told goes on to the step's own watch, as it was told.
    /// </summary>
    /// <param name="fileSystem">Writes the ledger.</param>
    /// <param name="output">Says that the file system refused the write.</param>
    /// <param name="request">Where the step keeps the ledger, and what the step's lines are said as.</param>
    /// <param name="watch">The step's own watch, told all this is told; none where nothing else is.</param>
    private sealed class LedgerBegun(IFileSystem fileSystem, IHarnessOutput output, FlowStepLegsRequest request, ILegRunWatch? watch) : ILegRunWatch
    {
        /// <inheritdoc/>
        /// <remarks>
        /// A write the file system refuses - the disk full, access to the step's directory refused - is an account a crash
        /// would leave that is not kept, never a reason to lose the run, whose end writes the ledger whole: said, and the legs
        /// work on. Another program's hold on the file is no refusal: the write waits it out (<see cref="IFileSystem.WriteAtomic"/>).
        /// </remarks>
        public void Began(RunId run, string runDirectory)
        {
            var ledger = Path.Combine(request.Records, OrchestratorLayout.StepLedgerFileName);

            try
            {
                fileSystem.CreateDirectory(request.Records);
                fileSystem.WriteAllTextAtomic(
                    ledger,
                    LedgerReport.From([], durationWarningFactor: 0)
                        .ToJson(HarnessExit.Incomplete, $"its legs were still running: what each reached is in its run's own record, {RunLog.FileName}", runDirectory, run: run, attempt: request.Attempt)
                    + "\n",
                    CancellationToken.None);
            }
            catch (Exception refused) when (KnownCauses.FileFailure(refused))
            {
                output.Warn(
                    request.Command,
                    $"the ledger '{ledger}' was not written as the legs' run began: {ReportText.Sentence(refused.Message)} The legs work on; a crash "
                    + "before their run ends leaves no account of them, and their run's end writes it whole.");
            }

            watch?.Began(run, runDirectory);
        }

        /// <inheritdoc/>
        public void Placed(IReadOnlyList<LegPlace> legs) => watch?.Placed(legs);

        /// <inheritdoc/>
        public void CopyMade(string leg) => watch?.CopyMade(leg);

        /// <inheritdoc/>
        public void HostRunNamed(string leg, HostId host, RunId run, string tree) => watch?.HostRunNamed(leg, host, run, tree);

        /// <inheritdoc/>
        public void Ended(LegEntry line) => watch?.Ended(line);

        /// <inheritdoc/>
        public void OutagesKept(string leg, string record) => watch?.OutagesKept(leg, record);

        /// <inheritdoc/>
        public void Admitting(string leg, string asking, AdmissionTold told) => watch?.Admitting(leg, asking, told);
    }

    /// <summary>The isolation of the work of one leg of the step, from the leg's own ground (<see cref="ExecutionGrounds.OfLeg"/>).</summary>
    private sealed class StepLegIsolation(IAgentIsolation isolation, HarnessConfig config, string mainCheckout, string tree, Func<string, IReadOnlyList<string>> besides) : ILegIsolation
    {
        /// <inheritdoc/>
        public Task<ExecutionIsolation> ForLegAsync(string legTree, IReadOnlyList<string> writes, IReadOnlyList<IsolatedStart> starts, CancellationToken cancellationToken)
            => isolation.ForExecutionAsync(config, ExecutionGrounds.OfLeg(config, mainCheckout, tree, legTree, [.. besides(legTree), .. writes], starts), mainCheckout, cancellationToken);

        /// <inheritdoc/>
        public ExecutionIsolation ForDistribution(string distribution) => ExecutionIsolation.InDistribution(AgentIsolationMode.Of(config), distribution);
    }
}
