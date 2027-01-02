using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.ExceptionServices;
using DssHarness.Core.Build;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Legs;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Runs;
using DssHarness.Core.Sync;
using DssHarness.Core.Testing;
using DssHarness.Core.Worktrees;
using DssHarness.Core.Processes;

namespace DssHarness.Core.Mutations;

/// <summary>
/// What one leg's sweep sweeps: the tree it reads, the project its workers build, its arms and its settings - the leg's
/// own, or for a self-test the fixture this tool carries, built the leg's way.
/// </summary>
internal sealed record MutationSubject
{
    /// <summary>The tree read once for every worker: the leg's own, or for a self-test the fixture's.</summary>
    public required string TreeRoot { get; init; }

    /// <summary>
    /// Where the workers are kept: the family of copies in the leg's own tree its variant's sweeps keep, or its
    /// self-test's.
    /// </summary>
    public required WorkerFamily Workers { get; init; }

    /// <summary>The project each worker builds, as the leg's variant builds it.</summary>
    public required ProjectConfig Project { get; init; }

    /// <summary>
    /// The dependency sources the leg's own build fetched, which each worker is given its own copy of and configured
    /// with; none for a self-test, whose fixture fetches nothing.
    /// </summary>
    public FetchedSet Fetched { get; init; } = FetchedSet.None;

    /// <summary>
    /// The test settings each binary's run starts by - in the directory the leg's tests start in, with their environment
    /// over its host's - or <see langword="null"/> where it starts in the worker with what the leg's host gives it.
    /// </summary>
    public TestConfig? Tests { get; init; }

    /// <summary>
    /// The longest path a build of the project makes below its build directory, which each worker's paths are reckoned
    /// with; <see langword="null"/> for what <see cref="Reserves"/> say of the leg's variant.
    /// </summary>
    public int? PathReserve { get; init; }

    /// <summary>How long a path below its build directory a build of the leg's own project is counted to make: none where this machine holds no path to a limit.</summary>
    public PathReserves Reserves { get; init; } = PathReserves.None;

    /// <summary>
    /// What a self-test makes of each arm's verdict as the judge reached it, given the arm's id: the arm held to the
    /// verdict it is designed to reach. <see langword="null"/> where each arm's verdict is the judge's own.
    /// </summary>
    public Func<string, ReachedVerdict, ReachedVerdict>? Hold { get; init; }

    /// <summary>The arms the leg drives, and those it does not, with why.</summary>
    public required LegArms Arms { get; init; }

    /// <summary>How the sweep runs: its workers, its report arguments, its bound.</summary>
    public required MutationSettings Settings { get; init; }

    /// <summary>What of the configuration the sweep rests on beyond what its builds record: part of what each arm is judged on.</summary>
    public required SweepSettings SweepSettings { get; init; }

    /// <summary>
    /// Whether every worker made reads what each arm is judged on from its own build, and the sweep compares them arm by
    /// arm: a self-test's, which so proves on the leg's own toolchain that two workers come to one key - and puts no key
    /// on any arm's line, since nothing of a self-test is kept.
    /// </summary>
    public bool ComparesKeys { get; init; }

    /// <summary>
    /// Where each arm's verdict is kept as the arm ends, with what it was judged on; <see langword="null"/> where nothing of
    /// the sweep is kept: a self-test's.
    /// </summary>
    public IArmRecordSink? Sink { get; init; }

    /// <summary>
    /// What the record of verdicts holds of the arms the leg drives, where the sweep is <c>--pending</c>: then its first
    /// worker is made alone, every arm whose key is a recorded <c>passed</c>'s is held and left out, and only the rest are
    /// swept. <see langword="null"/> where every arm is driven.
    /// </summary>
    public RecordedArms? Recorded { get; init; }

    /// <summary>What a line calls the tree swept, as each verdict kept says which tree's sweep reached it.</summary>
    public string SweptIn { get; init; } = string.Empty;

    /// <summary>What a worker's build is expected to come to, or <see langword="null"/> where nothing says.</summary>
    public long? ExpectedBuildBytes { get; init; }

    /// <summary>What said so, as a line says it.</summary>
    public string ExpectedBuildSource { get; init; } = string.Empty;
}

/// <summary>
/// Sweeps one leg's arms: reads its tree once, makes the workers that fit in it, controls each test binary unmutated,
/// and drives every arm through its mutation, its build, the rebuild's witness and its run or its paired control, putting
/// each site back as it was - and returns the leg's line, its arms beneath it.
/// </summary>
/// <remarks>
/// <para>
/// The work a <c>check-mutations</c> leg does once its lock is taken. Every worker is synced from the one reading of the
/// tree, so every arm measures the same tree however long the sweep takes; a worker kept from an earlier sweep is synced
/// again by content, which puts back a site a sweep killed part way left mutated, and its build directory stays warm.
/// Each worker is claimed while the sweep uses it, made under a unit of admission claiming the room it still needs, and
/// built whole as the leg builds before it drives an arm.
/// </para>
/// <para>
/// Each test binary's arms wait for its pristine control, built and run once on the leg in whichever worker first needs
/// it: one that does not pass stops them, and decides the leg's own verdict. Workers drain one queue of arms, each arm
/// admitted as a unit of its own; its records are written as it ends, in <c>&lt;run&gt;/&lt;leg&gt;/arms/&lt;arm&gt;</c>.
/// A site that cannot be put back as it was makes the arm <c>poisoned</c> and retires its worker; the others go on, and
/// what no worker drove is <c>stopped</c>, saying why.
/// </para>
/// <para>
/// Whatever fails is kept to what it failed in: a worker that cannot be made is retired alone, an arm whose driving ends
/// in a failure is given the verdict that failure comes to, and a binary whose control cannot be had stops its own arms.
/// Once its machine refuses one arm, the sweep asks it for no other: each arm left is <c>not-admitted</c> at once. A
/// sweep stopped part way, or ended by a refusal of the run, still answers with the leg's line - each arm judged by then,
/// and every other <c>stopped</c> - once every site is back.
/// </para>
/// <para>
/// What it timed that its clock makes suspect is said on the leg's line, beside the verdict and never in it: what each
/// of its builds says of its own timings, and each run - an arm's, or the unmutated one that bounds it - whose clocks
/// disagreed past <c>defaults.clockStepToleranceMilliseconds</c>.
/// </para>
/// </remarks>
internal sealed class MutationLegRunner(
    IMutationSource source,
    IWorkerCopies copies,
    IWorkerSite site,
    IArmBuilder builder,
    IArmTestRunner tests,
    ICtestDescription ctests,
    IPathBudget pathBudget,
    IFileSystem fileSystem,
    IHostPlatform platform,
    IHarnessOutput output,
    TimeProvider clock,
    string commandName)
{
    private readonly IMutationSource _source = source;
    private readonly IWorkerCopies _copies = copies;
    private readonly IWorkerSite _site = site;
    private readonly IArmBuilder _builder = builder;
    private readonly IArmTestRunner _tests = tests;
    private readonly ICtestDescription _ctests = ctests;
    private readonly IPathBudget _pathBudget = pathBudget;
    private readonly IFileSystem _fileSystem = fileSystem;
    private readonly IHarnessOutput _output = output;

    /// <summary>Says when each verdict kept was reached.</summary>
    private readonly TimeProvider _clock = clock;
    private readonly string _commandName = commandName;

    /// <summary>Reads which compilers a worker's build identified, for a test invocation that names one.</summary>
    private readonly CMakeToolchainReader _toolchains = new(fileSystem, platform);

    /// <summary>Sweeps <paramref name="subject"/> on <paramref name="work"/>'s leg, and returns the leg's line.</summary>
    /// <param name="subject">What the leg sweeps.</param>
    /// <param name="work">The leg, its run and its context, and how it asks its machine to take each unit.</param>
    /// <param name="cancellationToken">
    /// Stops the sweep: each site is put back, and the leg's line says each arm judged by then, and every other as
    /// <c>stopped</c>. Stopped before any worker was planned, it reports nothing of the leg, as nothing of it was measured.
    /// </param>
    /// <returns>
    /// The leg's line. Where a refusal of the run ended the sweep, the line names it as what
    /// <see cref="LegEntry.EndsTheRun">ends the run</see>, with each arm judged before it.
    /// </returns>
    public async Task<LegEntry> RunAsync(MutationSubject subject, LegWork work, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(subject);
        ArgumentNullException.ThrowIfNull(work);

        var started = Stopwatch.GetTimestamp();
        var entry = await new Sweep(this, subject, work).RunAsync(cancellationToken).ConfigureAwait(false);

        return entry with { Duration = Stopwatch.GetElapsedTime(started) };
    }

    /// <summary>One site of an arm in a worker's copy: where it is, what it held, and what the mutation makes it.</summary>
    /// <param name="Declared">The site as the registry declares it.</param>
    /// <param name="Worker">The worker's copy, below which nothing of the site is read or written through a link.</param>
    /// <param name="Path">Where it is in the worker's copy.</param>
    /// <param name="Pristine">What it holds unmutated, or <see langword="null"/> where it is no file.</param>
    /// <param name="Read">
    /// The file as the sweep's reading of the tree holds it, under the very spelling the registry names it by, which its
    /// putting back is checked against; <see langword="null"/> where the reading holds none so spelt.
    /// </param>
    private sealed record SiteState(MutationSite Declared, string Worker, string Path, byte[]? Pristine, SyncEntry? Read)
    {
        /// <summary>What the mutation makes it, where its before-text occurs exactly once.</summary>
        public byte[]? Mutated { get; set; }

        /// <summary>Whether anything was written to it, so it must be put back.</summary>
        public bool Touched { get; set; }
    }

    /// <summary>The arm a sweep's machine did not admit, after which the sweep asks it for nothing more.</summary>
    /// <param name="Arm">The arm.</param>
    /// <param name="Refusal">Why it was not admitted, as its line says it.</param>
    private sealed record RefusedArm(string Arm, string Refusal);

    /// <summary>What driving one arm in a worker came to.</summary>
    /// <param name="Entry">The arm's line.</param>
    /// <param name="Retired">Why its worker drives no other arm, or <see langword="null"/> where it goes on.</param>
    /// <param name="Refusal">The refusal of the run that ended the arm, raised once its line is kept; otherwise <see langword="null"/>.</param>
    private sealed record Driven(ArmEntry Entry, string? Retired = null, HarnessException? Refusal = null);

    /// <summary>What observing one arm came to, its sites put back or said not to be.</summary>
    /// <param name="Verdict">The arm's verdict.</param>
    /// <param name="Report">The report its run wrote, where it ran and wrote one.</param>
    /// <param name="Retired">Why its worker drives no other arm, or <see langword="null"/> where it goes on.</param>
    /// <param name="Refusal">The refusal of the run that ended the arm; otherwise <see langword="null"/>.</param>
    /// <param name="Ended">
    /// Whether the sweep's own stop, or a refusal of the run, ended the arm while it was driven: then nothing of it was
    /// observed, and nothing of it is kept.
    /// </param>
    private sealed record Observed(ReachedVerdict Verdict, JUnitReport? Report = null, string? Retired = null, HarnessException? Refusal = null, bool Ended = false);

    /// <summary>What an arm was judged on, as its line and its record are given it.</summary>
    /// <param name="Key">What it was judged on as a worker's build read it, or <see langword="null"/> where it was never read.</param>
    /// <param name="Unread">Why it has no key; <see langword="null"/> where it has one, and where nothing is kept of the sweep.</param>
    private sealed record Judging(ArmKey? Key, string? Unread);

    /// <summary>One leg's sweep, while it runs.</summary>
    private sealed class Sweep(MutationLegRunner runner, MutationSubject subject, LegWork work)
    {
        private readonly MutationLegRunner _runner = runner;
        private readonly MutationSubject _subject = subject;
        private readonly LegWork _work = work;
        private readonly PlacedLeg _leg = work.Leg;

        /// <summary>Where the run keeps this leg's records: each arm's and each control's are below them.</summary>
        private readonly LegRecords _records = new(work.RunDirectory, work.Leg.Name);
        private readonly HarnessConfig _config = work.Context.Config;
        private readonly ConcurrentDictionary<string, ArmEntry> _entries = new(StringComparer.OrdinalIgnoreCase);
        private readonly ConcurrentDictionary<string, Lazy<Task<PristineOutcome>>> _controls = new(StringComparer.Ordinal);

        /// <summary>Each control that did not pass, by the runner it controlled: said beneath the leg's line.</summary>
        private readonly ConcurrentDictionary<string, ControlEntry> _controlEntries = new(StringComparer.Ordinal);
        private readonly ConcurrentDictionary<int, ReachedVerdict> _unmade = new();
        private readonly ConcurrentQueue<ReachedVerdict> _own = new();

        /// <summary>Why what the sweep timed is suspect, each kept for the leg's line by whichever worker met it.</summary>
        private readonly ConcurrentQueue<string> _timing = new();
        private SyncSource _reading = null!;

        /// <summary>The dependencies each worker is configured with the sources of: what the leg's build fetched, but for what its project points at itself.</summary>
        private FetchedSet _given = FetchedSet.None;

        /// <summary>The sources each worker is given its own copy of, as the sweep read them, once.</summary>
        private IReadOnlyList<FetchedReading> _fetched = [];

        /// <summary>Where each worker has the sources its own copy of the tree holds, by their dependency's name, relative to the worker.</summary>
        private IReadOnlyDictionary<string, string> _inTree = new Dictionary<string, string>(StringComparer.Ordinal);

        /// <summary>
        /// What each driven arm is judged on, by its id, read from the build of the first worker made before it drove an
        /// arm: a worker between two arms holds what the last mutation's configure made.
        /// </summary>
        private readonly TaskCompletionSource<IReadOnlyDictionary<string, ArmKey>> _keys = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>Whether a worker has taken the reading of <see cref="_keys"/> on itself: 0 until one has.</summary>
        private int _keyed;

        /// <summary>Why <c>--pending</c> found each arm it sweeps pending - the first reason that applies - by the arm's id.</summary>
        private readonly ConcurrentDictionary<string, PendingReason> _why = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>What each arm is judged on as each worker made read it, by the worker's number: kept where the subject compares them.</summary>
        private readonly ConcurrentDictionary<int, IReadOnlyDictionary<string, ArmKey>> _workerKeys = new();

        private ArmQueue _queue = null!;
        private CancellationTokenSource _unasked = null!;
        private RefusedArm? _refused;
        private Exception? _escaped;
        private int _asked;

        public async Task<LegEntry> RunAsync(CancellationToken cancellationToken)
        {
            try
            {
                return await SweepAsync(cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                // What was packed of the tree's history for the workers goes with the sweep's reading of it.
                _reading?.Dispose();
            }
        }

        private async Task<LegEntry> SweepAsync(CancellationToken cancellationToken)
        {
            var unselected = _subject.Arms.Unselected
                .Select(arm => (arm.Arm, Entry: Undriven(arm.Arm, ReachedVerdict.Of(LegVerdict.SkippedNotSelected, arm.Reason))))
                .ToList();
            var driven = _subject.Arms.Driven;

            if (driven.Count == 0)
            {
                return Line([ReachedVerdict.Of(LegVerdict.SkippedNotSelected, "the sweep drives no arm on this leg")], unselected, []);
            }

            _work.Progress($"reading '{_subject.TreeRoot}', once for every worker");
            _reading = await _runner._source.ReadAsync(_subject.TreeRoot, cancellationToken).ConfigureAwait(false);

            var unlinked = await ReadFetchedAsync(cancellationToken).ConfigureAwait(false);

            await RemoveBeyondCapAsync(cancellationToken).ConfigureAwait(false);

            // Under --pending the first worker is made alone, to read what each arm is judged on before any is driven.
            var (plan, needs) = await PlanAsync(_subject.Recorded is null ? driven.Count : 1, cancellationToken).ConfigureAwait(false);

            if (plan.RunsNone)
            {
                // No room for even one worker, which turns the leg away as a leg whose build does not fit is turned away.
                var turned = ReachedVerdict.Of(LegVerdict.SkippedUnavailable, plan.Fewer) with { PathTooLong = plan.PathTooLong };

                return Line([turned], [.. driven.Select(arm => (arm, Undriven(arm, turned))), .. unselected], []);
            }

            var notes = new List<string>(unlinked);

            foreach (var note in unlinked)
            {
                _runner._output.Warn(_runner._commandName, $"{_leg.Name}: {note}");
            }

            Planned(plan, notes);

            var ran = plan;
            var own = new List<ReachedVerdict>();
            PendingSweep? pending = null;

            using (var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            using (_unasked = new CancellationTokenSource())
            {
                _queue = new ArmQueue(driven, plan.Count);

                if (_subject.Recorded is not { } recorded)
                {
                    await WorkersAsync(plan, needs, first: null, stop).ConfigureAwait(false);
                }
                else if (await FirstAsync(needs[0], stop).ConfigureAwait(false) is { } first)
                {
                    try
                    {
                        var swept = await HoldAsync(recorded, driven, stop).ConfigureAwait(false);

                        // What is still to be driven is what was found pending: an arm held has its line already.
                        pending = new PendingSweep(driven.Count - swept.Count, swept.Count);
                        _queue = new ArmQueue(swept, 1);

                        if (swept.Count == 0)
                        {
                            // Every arm verified here holds its passed, and the leg asks nothing more: its verdict is its own.
                            own.Add(ReachedVerdict.Of(LegVerdict.Passed));
                        }
                        else
                        {
                            ran = await SweepPendingAsync(swept, first, notes, own, stop).ConfigureAwait(false) ?? ran;
                        }
                    }
                    finally
                    {
                        _runner._copies.Release(Worker(1), _work.RunId);
                    }
                }
                else
                {
                    notes.Add("nothing of it was verified, since its first worker was not made");
                }

                // Every worker has put its sites back and stopped asking, whatever ended the sweep: what none of them drove
                // is said, never passed over - by a sweep stopped part way, or ended by a refusal, as by one that ran out
                // of workers.
                foreach (var undriven in _queue.Undriven(stop.Token))
                {
                    _entries[undriven.Arm.Id] = Undriven(undriven.Arm, undriven.Verdict);
                }
            }

            // A worker that could not be made is the leg's own failure only where no worker was made: another made drove
            // the arms, and the leg says the sweep ran with fewer.
            own.AddRange(_own);

            // What ended the sweep from outside any arm's or worker's own handling, read by the end it began as, as a leg's
            // executor reads a leg's (KnownCauses.RefusalBegun): a refusal of the run, which the line carries to be raised
            // once it is recorded; or a failure, named or not, which is the leg's own - a refusal of the run met beside it
            // ending the run once the line is recorded (KnownCauses.RefusalAfterTheLine), never lost with it.
            var refusal = _escaped is { } raised ? KnownCauses.RefusalBegun(raised) : null;

            if (_escaped is { } escaped && refusal is null)
            {
                own.Add(Failure(escaped, "the sweep ended in a failure nobody named"));
                refusal = KnownCauses.RefusalAfterTheLine(null, escaped);
            }

            if (_unmade.Count == ran.Count)
            {
                own.AddRange(_unmade.OrderBy(pair => pair.Key).Select(pair => pair.Value));
            }
            else
            {
                notes.AddRange(_unmade.OrderBy(pair => pair.Key).Select(pair => $"{pair.Value.Detail.TrimEnd('.')}, so it drove no arm"));
            }

            if (_subject.Sink?.Unrecorded is { } unrecorded)
            {
                notes.Add(unrecorded);
            }

            if (_subject.ComparesKeys && _workerKeys.Count > 0)
            {
                var (differ, alone) = Compared(driven);

                if (differ is not null)
                {
                    own.Add(differ);
                }

                if (alone is not null)
                {
                    notes.Add(alone);
                }
            }

            return Line(own, [.. driven.Select(arm => (arm, Swept(arm, _entries[arm.Id]))), .. unselected], notes, pending) with { EndsTheRun = refusal };
        }

        /// <summary>Adds what <paramref name="plan"/> says of the workers it runs to the leg's <paramref name="notes"/>, warning where the room went unmeasured.</summary>
        private void Planned(WorkerPlan plan, List<string> notes)
        {
            if (plan.Fewer is { } fewer)
            {
                notes.Add(fewer);
            }

            if (plan.Unchecked is { } unchecked_ && !notes.Contains(unchecked_, StringComparer.Ordinal))
            {
                _runner._output.Warn(_runner._commandName, $"{_leg.Name}: {unchecked_}");
                notes.Add(unchecked_);
            }
        }

        /// <summary>
        /// Runs the workers <paramref name="plan"/> runs, each draining the queue: <paramref name="first"/>, where given,
        /// is worker 1 made already and claimed by the sweep, which drives with the graph it read; every other is claimed,
        /// made and released by itself.
        /// </summary>
        private Task WorkersAsync(WorkerPlan plan, IReadOnlyList<long> needs, IWorkerGraph? first, CancellationTokenSource stop)
            => Task.WhenAll(Enumerable.Range(1, plan.Count).Select(number => Task.Run(
                () => GuardedAsync(
                    token => first is not null && number == 1 ? DrainAsync(number, first, token) : DriveWorkerAsync(number, needs[number - 1], token),
                    stop),
                CancellationToken.None)));

        /// <summary>
        /// Makes worker 1 alone, under <c>--pending</c>, and reads what each arm is judged on from its build: the worker's
        /// graph, with the worker claimed until the sweep releases it; <see langword="null"/> where it was not made, saying
        /// why, or the sweep was stopped or ended meanwhile.
        /// </summary>
        private async Task<IWorkerGraph?> FirstAsync(long need, CancellationTokenSource stop)
        {
            IWorkerGraph? first = null;

            await GuardedAsync(async token => first = await ClaimAndMakeAsync(1, need, token).ConfigureAwait(false), stop).ConfigureAwait(false);

            return first;
        }

        /// <summary>
        /// Holds each of <paramref name="driven"/> whose key, as worker 1 read it, is a recorded <c>passed</c>'s - its line
        /// said, and the record told it was verified - and returns the rest, each pending for the reasons kept for its line.
        /// </summary>
        private async Task<IReadOnlyList<MutationArm>> HoldAsync(RecordedArms recorded, IReadOnlyList<MutationArm> driven, CancellationTokenSource stop)
        {
            var keys = await _keys.Task.WaitAsync(stop.Token).ConfigureAwait(false);
            var passed = driven.Count(arm => recorded.Arms.GetValueOrDefault(arm.Id)?.Any(entry => entry.Key is not null && entry.Verdict == Verdicts.Display(LegVerdict.Passed)) == true);

            _work.Progress($"verifying {ReportText.Counted(passed, "arm")} with a recorded passed against the tree as read and worker 1's build");

            var swept = new List<MutationArm>();
            var verified = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            foreach (var arm in driven)
            {
                var key = keys[arm.Id];
                var standing = ArmHolding.Of(recorded, arm.Id, key);

                if (standing.Held is { } held)
                {
                    _entries[arm.Id] = Undriven(arm, ReachedVerdict.Of(LegVerdict.SkippedNotSelected, standing.Said)) with
                    {
                        Key = key.Key,
                        Held = new ArmHeld(held.Run, held.At),
                    };
                    verified[arm.Id] = key.Key!;
                }
                else
                {
                    _why[arm.Id] = standing.Why[0];
                    swept.Add(arm);
                }
            }

            if (verified.Count > 0)
            {
                _subject.Sink?.Verified(verified, new RecordedRun(_work.RunId.Value, Now()));
            }

            _work.Progress(swept.Count == 0
                ? $"nothing is pending: {ReportText.Counted(verified.Count, "arm")} hold a passed, each verified here"
                : $"{ReportText.Counted(swept.Count, "arm")} pending: {PendingReason.Grouped(swept.Select(arm => _why[arm.Id]))}; "
                    + $"{verified.Count.ToString(CultureInfo.InvariantCulture)} hold a passed");

            return swept;
        }

        /// <summary>
        /// Sweeps the arms <paramref name="swept"/> holds - those <c>--pending</c> found pending - in as many workers as they
        /// need: worker 1, made already, and those made beside it that fit. What it ran, or <see langword="null"/> where no
        /// worker could be run for them, which turns each away; or where the sweep was stopped or ended while it planned.
        /// </summary>
        private async Task<WorkerPlan?> SweepPendingAsync(
            IReadOnlyList<MutationArm> swept,
            IWorkerGraph first,
            List<string> notes,
            List<ReachedVerdict> own,
            CancellationTokenSource stop)
        {
            (WorkerPlan Plan, IReadOnlyList<long> Needs)? planned = null;

            await GuardedAsync(async token => planned = await PlanAsync(swept.Count, token).ConfigureAwait(false), stop).ConfigureAwait(false);

            if (planned is not var (plan, needs))
            {
                return null;
            }

            if (plan.RunsNone)
            {
                var turned = ReachedVerdict.Of(LegVerdict.SkippedUnavailable, plan.Fewer) with { PathTooLong = plan.PathTooLong };

                own.Add(turned);

                foreach (var arm in swept)
                {
                    _entries[arm.Id] = Undriven(arm, turned);
                }

                _queue = new ArmQueue([], 1);

                return null;
            }

            Planned(plan, notes);
            _queue = new ArmQueue(swept, plan.Count);
            await WorkersAsync(plan, needs, first, stop).ConfigureAwait(false);

            return plan;
        }

        /// <summary><paramref name="entry"/>, <paramref name="arm"/>'s line, saying why <c>--pending</c> swept it where it did.</summary>
        private ArmEntry Swept(MutationArm arm, ArmEntry entry)
            => _why.TryGetValue(arm.Id, out var why) ? entry with { Pending = new ArmPending(why.Code, why.Said) { Paths = why.Paths.Count > 0 ? why.Paths : null } } : entry;

        /// <summary>What the sweep's clock says now, to the second, as a verdict kept says when.</summary>
        private DateTimeOffset Now()
        {
            var now = _runner._clock.GetUtcNow();

            return new DateTimeOffset(now.Ticks - (now.Ticks % TimeSpan.TicksPerSecond), TimeSpan.Zero);
        }

        /// <summary>
        /// What comparing every worker's reading of what each arm is judged on says: the first arm a worker read
        /// otherwise than the first worker did, or could not read at all - which fails the leg as an arm that missed its
        /// design does, naming the arm, the workers and the part - and that a worker alone had nothing to compare with.
        /// </summary>
        private (ReachedVerdict? Differ, string? Alone) Compared(IReadOnlyList<MutationArm> driven)
        {
            var workers = _workerKeys.OrderBy(pair => pair.Key).ToList();
            var (first, keys) = workers[0];

            foreach (var (number, read) in workers)
            {
                if (driven.FirstOrDefault(arm => read[arm.Id].Unread is not null) is { } unread)
                {
                    return (
                        ReachedVerdict.Of(
                            LegVerdict.Violated,
                            $"the self-test could not read what arm '{unread.Id}' is judged on in worker {number}: {read[unread.Id].Unread}"),
                        null);
                }
            }

            foreach (var (number, read) in workers.Skip(1))
            {
                var differing = driven
                    .Select(arm => (Arm: arm, Reasons: KeyDifference.Between(keys[arm.Id], read[arm.Id])))
                    .Where(pair => pair.Reasons.Count > 0)
                    .ToList();

                if (differing.Count > 0)
                {
                    var others = differing.Count > 1 ? $"; so do those of {ReportText.Counted(differing.Count - 1, "other arm")}" : string.Empty;

                    return (
                        ReachedVerdict.Of(
                            LegVerdict.Violated,
                            $"the self-test's keys differ between workers: arm '{differing[0].Arm.Id}' on worker {number} against worker {first} - "
                            + $"{differing[0].Reasons[0].Said}{others}"),
                        null);
                }
            }

            return (null, workers.Count == 1 ? "one worker here, so its keys were compared with no other's" : null);
        }

        /// <summary>
        /// Reads what each driven arm is judged on from worker <paramref name="number"/>'s build, as the worker is made and
        /// before it drives an arm: where it is the first worker made, for every arm's line; and where the subject compares
        /// every worker's reading, for that comparison.
        /// </summary>
        private async Task ReadKeysAsync(int number, IWorkerGraph graph, CancellationToken cancellationToken)
        {
            var first = Interlocked.CompareExchange(ref _keyed, 1, 0) == 0;

            if (!first && !_subject.ComparesKeys)
            {
                return;
            }

            IReadOnlyDictionary<string, ArmKey> keys;

            try
            {
                keys = await KeysAsync(number, graph, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (first)
            {
                // Every other worker's lines wait on what the first reads: they are told it was never read.
                _keys.TrySetException(ex);
                throw;
            }

            if (first)
            {
                _keys.TrySetResult(keys);
            }

            if (_subject.ComparesKeys)
            {
                _workerKeys[number] = keys;
            }
        }

        /// <summary>
        /// What each driven arm is judged on, as worker <paramref name="number"/>'s build reads it: the table of each target
        /// an arm builds, once however many arms build it; the compilers CMake identified there; and of each arm, its rows,
        /// the texts and sites it names as the sweep's reading of the tree holds them, the leg's developer environment, the
        /// sweep's settings and the leg's host.
        /// </summary>
        private async Task<IReadOnlyDictionary<string, ArmKey>> KeysAsync(int number, IWorkerGraph graph, CancellationToken cancellationToken)
        {
            var worker = Worker(number);
            var buildDirectory = WorkerBuild(number);
            var driven = _subject.Arms.Driven;

            _work.Progress($"worker {number}: reading what each arm is judged on from its build");

            // One reading of the tree, found as its file system compares names: the files a build reads, and the texts and
            // sites the rows spell, each found as the build and the sweep find them.
            var tree = new TreeFiles(_reading.Files, PathCase.In(_runner._fileSystem, _subject.TreeRoot));
            var reader = new BuiltFromReader(_runner._fileSystem, tree, _fetched, worker, buildDirectory);
            var tables = new Dictionary<string, BuiltFromReading>(StringComparer.Ordinal);

            foreach (var target in driven.SelectMany(ArmJudge.Builds).Distinct(StringComparer.Ordinal))
            {
                tables[target] = await reader.ReadAsync(graph.ReadBy(target), cancellationToken).ConfigureAwait(false);
            }

            var (identified, unidentified) = _runner._toolchains.Identified(buildDirectory);
            // A compiler the tree holds is in each worker's own copy of it: its path told, as a build line's is.
            IReadOnlyList<JudgedCompiler> compilers =
            [
                .. identified.Select(compiler => new JudgedCompiler(
                    compiler.Language,
                    compiler.Id,
                    compiler.Version,
                    WorkerPath.Told(compiler.Program, worker),
                    [.. compiler.Arguments.Select(word => WorkerPath.Told(word, worker))])),
            ];
            var compilersUnread = unidentified.Count == 0 ? null : $"the compilers its build identified: {ReportText.Apart(unidentified)}";

            var causes = new JudgedCauses(reader.OfTheTree(graph.GeneratedFrom), JudgedCauses.GenerationOf(_config, _leg.Variant, _subject.Project));
            var runReads = new RunReadsOf(_subject.Settings, tree);

            return driven.ToDictionary(
                arm => arm.Id,
                arm =>
                {
                    var texts = JudgedOn.TextsOf(arm).ToDictionary(path => path, tree.HashOf, StringComparer.Ordinal);

                    // A text it cites that the reading does not hold - which the registry's check found - was not read
                    // whole: what the arm was judged on is not what the key would say.
                    var lacking = texts.Where(text => text.Value is null).Select(text => $"'{text.Key}'").ToList();

                    // So is an entry of runReads that covers no file of the reading: a key that silently read none of
                    // what the runner reads at run time would hold for ever.
                    var reads = runReads.Of(arm);

                    return ArmKey.Of(
                        new JudgedOn
                        {
                            Judge = ArmJudge.Revision,
                            Rows = JudgedOn.RowsOf(arm),
                            Texts = texts,
                            Sites = arm.Sites.ToDictionary(site => site.Site, site => tree.HashOf(site.Site), StringComparer.Ordinal),
                            Built = new Dictionary<string, string>(StringComparer.Ordinal),
                            Compilers = compilers,
                            DeveloperEnvironment = _work.DeveloperEnvironment,
                            Settings = _subject.SweepSettings,
                            RunReads = reads.Files,
                            Host = _leg.Named.ToString(),
                        },
                        [.. ArmJudge.Builds(arm).Select(target => tables[target])],
                        lacking.Count > 0
                            ? $"the tree's reading holds no {Names.All(lacking)}, which it cites"
                            : reads.Uncovered.Count > 0
                                ? $"runReads names {Names.All(reads.Uncovered)}, which covers no file of the tree"
                                : compilersUnread,
                        causes);
                },
                StringComparer.OrdinalIgnoreCase);
        }

        /// <summary>
        /// What <paramref name="arm"/> is judged on, for its line and its record: as the first worker made read it, once it
        /// has, with why it has no key where a part of it could not be read; nothing, and why, where it was never read; and
        /// nothing in a sweep whose subject compares its workers' readings, which keeps none.
        /// </summary>
        private async Task<Judging> JudgingAsync(MutationArm arm)
        {
            if (_subject.ComparesKeys)
            {
                return new Judging(null, null);
            }

            try
            {
                return (await _keys.Task.ConfigureAwait(false)).GetValueOrDefault(arm.Id) is { } key
                    ? new Judging(key, key.Unread)
                    : new Judging(null, "it was read of no worker's build");
            }
            catch (Exception ex) when (_keys.Task.IsFaulted || _keys.Task.IsCanceled)
            {
                // Never read, which the worker that was to read it says as its own failure: the arm's line has no key.
                return new Judging(null, $"it was never read: {ex.Message.TrimEnd('.')}");
            }
        }

        /// <summary>
        /// Reads, once for every worker, the dependency sources the leg's own build fetched: each the tree's reading does
        /// not carry, which every worker is given its own copy of. Those it does carry are each worker's already, in its
        /// copy of the tree, and what the project points at itself is the project's to say, in a worker as in the leg.
        /// What is to be said of them on the leg's line: the links among them, which no copy carries.
        /// </summary>
        private async Task<IReadOnlyList<string>> ReadFetchedAsync(CancellationToken cancellationToken)
        {
            var given = _subject.Fetched.Found
                .Where(source => !_subject.Project.CacheVars.ContainsKey(BuildDirectoryGuard.FetchContentSource + source.Name))
                .ToList();

            // A name of the configuration compares ignoring case, and the build system reads a cache variable by its
            // exact spelling: a dependency the project names in another case is left to it all the same, and that name
            // points the dependency nowhere - the worker fetches it as the leg's build did. Fetching is turned off only
            // where every dependency is one the worker has the sources of by a name that is read.
            var pointed = _subject.Fetched.Found.Count(source => _subject.Project.CacheVars.Keys.Contains(BuildDirectoryGuard.FetchContentSource + source.Name, StringComparer.Ordinal));

            _given = new FetchedSet(given, _subject.Fetched.Every && given.Count + pointed == _subject.Fetched.Found.Count);

            var names = PathCase.In(_runner._fileSystem, _subject.TreeRoot);
            var inTree = new Dictionary<string, string>(StringComparer.Ordinal);
            var fetched = new List<FetchedReading>();
            var unlinked = new List<string>();

            foreach (var source in given)
            {
                if (FetchedSources.CarriedAt(source, _subject.TreeRoot, _reading.Files, names) is { } within)
                {
                    inTree[source.Name] = within;
                    continue;
                }

                _work.Progress($"reading the sources of '{source.Name}' the leg's build fetched, '{source.Directory}', once for every worker");

                var read = new FetchedReading(source, await _runner._copies.ReadFetchedAsync(source.Directory, cancellationToken).ConfigureAwait(false));

                fetched.Add(read);

                if (read.Files.Links.Count > 0)
                {
                    unlinked.Add(
                        $"the sources of '{source.Name}' the leg's build fetched hold {ReportText.Counted(read.Files.Links.Count, "link")}, which no worker is given: "
                        + Names.All(read.Files.Links));
                }
            }

            _inTree = inTree;
            _fetched = fetched;

            return unlinked;
        }

        /// <summary>Where <paramref name="worker"/> has the sources of <paramref name="source"/>: in its own copy of the tree, or among what it is given.</summary>
        private string Kept(string worker, FetchedSource source)
            => _inTree.TryGetValue(source.Name, out var within)
                ? Path.Combine(worker, within.Replace('/', Path.DirectorySeparatorChar))
                : FetchedSources.KeptIn(worker, source.Name);

        /// <summary>
        /// Finishes each removal of a worker that stopped part way (<see cref="FinishRemovalsAsync"/>), then removes each
        /// worker an earlier sweep left beyond <c>mutations.workers</c>, before the sweep plans its own, so
        /// lowering it frees the room they held. Each removal done, the sweep looks at its stop, the one owner of whether it
        /// was stopped: a stop met beside a failure a removal said as a worker left ends the sweep there, before another
        /// worker is removed or any planned.
        /// </summary>
        private async Task RemoveBeyondCapAsync(CancellationToken cancellationToken)
        {
            var cap = WorkerRoom.Wanted(_subject.Settings.Workers, int.MaxValue);

            await FinishRemovalsAsync(cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();

            foreach (var beyond in (await _runner._copies.ListAsync(_subject.Workers, cancellationToken).ConfigureAwait(false))
                .Where(copy => copy.Number > cap))
            {
                await RemoveBeyondAsync(beyond, cap, cancellationToken).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
            }
        }

        /// <summary>
        /// Removes what a removal of one of the family's workers that stopped part way left aside - a sweep's, or a clean's:
        /// no listing of workers finds it, so nothing else a sweep does would free its room. Each gone is said, and each that
        /// could not be removed is said and left, the sweep going on; a place the walk could not see past refuses the run,
        /// once what went is said.
        /// </summary>
        private async Task FinishRemovalsAsync(CancellationToken cancellationToken)
        {
            WorkersRemoval finished;

            try
            {
                finished = await _runner._copies.FinishRemovalsAsync(_subject.Workers, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (LeavesAWorker(ex))
            {
                SayLeft($"{_leg.Name}: what removals of its workers left aside", ex);
                return;
            }

            foreach (var gone in finished.Removed)
            {
                _runner._output.Info(_runner._commandName, $"{_leg.Name}: removed '{gone.Path}', {DiskSpace.Size(gone.Bytes)}, which a removal of a worker left aside");
            }

            foreach (var left in finished.Left)
            {
                _runner._output.Warn(_runner._commandName, $"{_leg.Name}: '{left.Path}' was left: {ReportText.Sentence(left.Why)}");
            }

            if (finished.Untold is { } place)
            {
                throw KnownCauses.Refusal(place.Raised());
            }
        }

        /// <summary>
        /// Whether what a removal of a worker raised leaves that worker, said, and the sweep goes on: a failure of a file, or a
        /// refusal that is neither a defect nor a stop - read by the one reader of an end
        /// (<see cref="KnownCauses.MeaningAmong"/>), so a stop the removal began as, or a defect among what it raised (130, 70),
        /// passes by to end the sweep as it ends any, never said as a worker left. A stop met beside a failure the removal
        /// began as is said with that failure, and ends the sweep at its look at the stop once the removal is done
        /// (<see cref="RemoveBeyondCapAsync"/>).
        /// </summary>
        private static bool LeavesAWorker(Exception ex)
            => (KnownCauses.FileFailure(ex) || KnownCauses.Answerable(ex))
                && KnownCauses.RefusalBegun(ex) is null
                && KnownCauses.MeaningAmong(ex) is { Defect: false, ExitCode: not HarnessExit.Cancelled };

        /// <summary>Says what could not be removed, and why; a refusal of the run met beside the failure is then raised.</summary>
        /// <param name="named">What was not removed, as the line begins.</param>
        /// <param name="ex">What its removal raised.</param>
        private void SayLeft(string named, Exception ex)
        {
            _runner._output.Warn(_runner._commandName, $"{named}, and could not be removed: {ReportText.Sentence(ex.Message)}");

            if (KnownCauses.RefusalAfterTheLine(null, ex) is { } refusal)
            {
                throw refusal;
            }
        }

        /// <summary>
        /// How many workers the sweep runs for <paramref name="arms"/> arms, and what each still needs of the room: running
        /// none whose build would pass this machine's path limit.
        /// </summary>
        private async Task<(WorkerPlan Plan, IReadOnlyList<long> Needs)> PlanAsync(int arms, CancellationToken cancellationToken)
        {
            var wanted = WorkerRoom.Wanted(_subject.Settings.Workers, arms);

            // Within this machine's path limit, as a worktree is kept: a worker whose build passes it fails as compile errors
            // in files nobody touched. A worker's path grows only with its number, so the workers that fit come first.
            var fit = Enumerable.Range(1, wanted).TakeWhile(number => Budget(number).IsWithinBudget).Count();
            var tooLong = fit < wanted ? TooLong(fit + 1) : null;

            if (fit == 0)
            {
                return (WorkerRoom.Plan([], wanted, tooLong, room: null, source: null), []);
            }

            // A worker's copy is the tree and the dependency sources it is given, as the sweep's readings count them, and
            // what git keeps there of the tree's history: asked only where a worker is yet to be made, since it is packed
            // to be counted - once, for every worker this reading makes, and before the room is measured, so the pack
            // itself is within what is measured.
            var history = Enumerable.Range(1, fit).All(number => _runner._fileSystem.DirectoryExists(Worker(number)))
                ? 0
                : await _runner._copies.HistoryBytesAsync(_reading, cancellationToken).ConfigureAwait(false);
            var copy = _reading.Files.Entries.Values.Sum(entry => entry.Size) + _fetched.Sum(read => read.Bytes) + history;
            var needs = Enumerable.Range(1, fit)
                .Select(number =>
                {
                    var worker = Worker(number);
                    var build = WorkerBuild(number);

                    return WorkerRoom.Need(
                        copy,
                        _runner._fileSystem.DirectoryExists(worker),
                        _subject.ExpectedBuildBytes,
                        _runner._fileSystem.DirectoryExists(build),
                        BuildRecord.BytesIn(_runner._fileSystem, build));
                })
                .ToList();
            var room = DiskSpace.Measure(_runner._fileSystem, Worker(1));

            // Worded by the one owner of the plan, against the workers the sweep wanted: the room and the path limit both.
            return (WorkerRoom.Plan(needs, wanted, tooLong, room, _subject.ExpectedBuildBytes is null ? null : _subject.ExpectedBuildSource), needs);
        }

        /// <summary>
        /// Whether worker <paramref name="number"/>'s build stays within this machine's path limit, reckoned as a worktree's
        /// is: the worker, its build directory below it, and below that the longest path a build of the project makes -
        /// as <see cref="PathReserves"/> count it, or the subject's own - with <c>worktrees.pathBudgetMargin</c> to spare. The
        /// dependency sources it is given are within the limit too, and reckon it where the longest path among them is the
        /// longer.
        /// </summary>
        private PathBudgetResult Budget(int number) => Budget(number, Reserve);

        /// <summary><see cref="Budget(int)"/>, were the longest path a build makes below its build directory <paramref name="reserve"/>.</summary>
        private PathBudgetResult Budget(int number, int reserve)
        {
            var worker = Worker(number);

            return CopyPathBudget.Check(_runner._pathBudget, _config.Worktrees, worker, WorkerBuild(number), reserve, GivenBelow(worker));
        }

        /// <summary>The longest path a build of the subject's project makes below its build directory: the subject's own, or what <see cref="Counted"/> says.</summary>
        private int Reserve => _subject.PathReserve is { } own ? Math.Max(own, _subject.Reserves.Removed(_leg.Variant)) : Counted?.Length ?? 0;

        /// <summary>What a build of the leg's variant is counted to make.</summary>
        private CountedReserve? Counted => _subject.Reserves.For(_leg.Variant);

        /// <summary>
        /// The longest path worker <paramref name="number"/>'s build makes below it: its build directory, the separator
        /// before it counted - what a worktree's check counts for the longest variant this machine builds - and below that
        /// the longest path a build of the project makes.
        /// </summary>
        private int BuildBelow(int number) => CopyPathBudget.BuildBelow(Worker(number), WorkerBuild(number), Reserve);

        /// <summary>
        /// The longest path below <paramref name="worker"/> among the dependency sources it is given, the separator
        /// before it counted; nothing where it is given none.
        /// </summary>
        /// <remarks>
        /// Sources FetchContent fetched into the leg's build directory are kept in a worker under no longer a path than
        /// its own build directory would keep them under, so the build's longest covers them; sources the leg was pointed
        /// at elsewhere are as deep as whoever keeps them made them.
        /// </remarks>
        private int GivenBelow(string worker)
            => _fetched
                .Select(read => FetchedSources.KeptIn(worker, read.Source.Name).Length - Path.TrimEndingDirectorySeparator(worker).Length
                    + 1 + read.Files.Entries.Keys.Select(path => path.Length).DefaultIfEmpty(0).Max())
                .DefaultIfEmpty(0)
                .Max();

        /// <summary>Why worker <paramref name="number"/> is not run: its build would pass this machine's path limit.</summary>
        private string TooLong(int number)
        {
            var budget = Budget(number);
            var reckoned = GivenBelow(Worker(number)) > BuildBelow(number) ? "as the longest path among the dependency sources it is given and worktrees.pathBudgetMargin reckon them"
                : _subject.PathReserve is not null ? $"as the {Reserve} its project's build makes below its build directory and worktrees.pathBudgetMargin reckon them"
                : Counted?.Source switch
                {
                    ReserveSource.Measured => $"as the {Counted.Length} the last build of '{Counted.Variant}' in {Counted.Said} made below its build directory and worktrees.pathBudgetMargin reckon them",
                    ReserveSource.Guessed => $"as worktrees.pathBudgetMargin and {Counted.Length} below its build directory, a guess for no build of it was made on this machine yet - {Counted.Said} - reckon them",
                    ReserveSource.Removed => $"as the {Counted.Length} {Counted.Said} itself makes below a build directory and removes again and worktrees.pathBudgetMargin reckon them",
                    ReserveSource.Declared => "as worktrees.pathBudgetReserve and pathBudgetMargin reckon them",
                    _ => "as worktrees.pathBudgetMargin reckons them",
                };

            return $"worker {number} would be kept at '{Worker(number)}', in the tree's {HarnessLayout.MutationsDirectoryName}, "
                + $"and build {_leg.Variant.DirectoryName} in '{WorkerBuild(number)}', where its build needs paths of {budget.RequiredLength} "
                + $"characters, {reckoned}, and every path must stay under {budget.Limit}: keep the tree at a shorter path, or set "
                + "worktrees.pathLimit where every tool its build runs takes longer ones"
                + (_subject.PathReserve is null && Counted is { Source: not ReserveSource.Measured } counted
                    && PathReserves.Fits(budget, counted, reserve => Budget(number, _subject.Reserves.With(reserve).For(_leg.Variant)?.Length ?? 0)) is { } fits
                    ? $", or worktrees.pathBudgetReserve{(counted.Source is ReserveSource.Declared ? $", {counted.Length} now," : string.Empty)} to {fits} where no build of yours makes a "
                        + "longer path below its build directory"
                    : string.Empty);
        }

        /// <summary>
        /// Removes a worker an earlier sweep left beyond the cap, where a sync made it and neither a live sweep nor a run
        /// working in it holds it; one held, or that cannot be told held or not - by its claim or by its own run lock - and one
        /// that cannot be removed - a failure of a file, or a refusal of this tool's that refuses nothing more - is said and
        /// left, and the sweep goes on without it. What the removal raised is read by the end it began as, as every unit of the
        /// sweep is (<see cref="EndsTheRun"/>, <see cref="KnownCauses.RefusalBegun"/>): one that began as a refusal of the run -
        /// a place held made once that was removed among them - ends the sweep and the run, never said as a worker left; and a
        /// refusal of the run met beside a failure of the removal ends them once the failure is said
        /// (<see cref="KnownCauses.RefusalAfterTheLine"/>), never lost in a warning.
        /// </summary>
        private async Task RemoveBeyondAsync(WorkerCopy beyond, int cap, CancellationToken cancellationToken)
        {
            var named = $"{_leg.Name}: worker {beyond.Number}, '{beyond.Path}', is beyond the {ReportText.Counted(cap, "worker")} a sweep runs";

            if (!beyond.Made)
            {
                _runner._output.Warn(_runner._commandName, $"{named}, and was left where it is: {WorktreeReports.Origin(beyond.Found)}");
                return;
            }

            _runner._copies.ReleaseAbandoned(beyond.Path);

            if (_runner._copies.Keeping(beyond) is { } keeping)
            {
                // A sweep holds it, whether one does cannot be told, or its files could not be counted: left, as every removal
                // of copies kept in a tree leaves one (WorkerLeft.Keeping), said, and the sweep goes on without it.
                _runner._output.Warn(_runner._commandName, $"{named}, and was left: {ReportText.Sentence(keeping.Why)}");
                return;
            }

            CopyRemoval removal;

            try
            {
                removal = await _runner._copies.RemoveAsync(beyond.Path, cancellationToken).ConfigureAwait(false);
            }
            catch (HarnessException ex) when (KnownCauses.Answerable(ex) && ex.KeptBy is { } kept)
            {
                // A run works in it, or in a leg copy of it, or that lock does not say, or somebody's directory is where it
                // would be moved first: this worker's own fact, whatever its code, so it is left as one a sweep's claim keeps
                // is, and the sweep goes on without it.
                var why = string.Equals(kept.Path, beyond.Path, StringComparison.Ordinal) ? kept.Why : kept.Told();

                _runner._output.Warn(_runner._commandName, $"{named}, and was left: {ReportText.Sentence(why)}");
                return;
            }
            catch (Exception ex) when (LeavesAWorker(ex))
            {
                SayLeft(named, ex);
                return;
            }

            if (removal == CopyRemoval.Removed)
            {
                _runner._output.Info(
                    _runner._commandName,
                    $"{_leg.Name}: removed worker {beyond.Number}, '{beyond.Path}', {WorktreeReports.Held(beyond.Found)}, beyond the {ReportText.Counted(cap, "worker")} a sweep runs");
            }
            else if (removal != CopyRemoval.Absent)
            {
                _runner._output.Warn(
                    _runner._commandName,
                    $"{_leg.Name}: '{beyond.Path}' is named as worker {beyond.Number} but is no copy a sweep made, so it was left where it is");
            }
        }

        /// <summary>
        /// Runs <paramref name="work"/> - a worker's, or what the sweep does between its workers - as one part of the sweep:
        /// a stop ends it quietly, and anything else escaping it ends the sweep, kept for the leg's line.
        /// </summary>
        private async Task GuardedAsync(Func<CancellationToken, Task> work, CancellationTokenSource stop)
        {
            try
            {
                await work(stop.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested)
            {
                // Stopped: by the run, or because another worker ended the sweep. Its arms are said by the leg's line.
            }
            catch (Exception ex)
            {
                // Ends the sweep, whose other workers put their sites back and stop: a refusal of the run, or a failure
                // nothing nearer to it could name. Kept for the leg's line, which says it once every worker has stopped.
                Interlocked.CompareExchange(ref _escaped, ex, null);
                await stop.CancelAsync().ConfigureAwait(false);
            }
        }

        /// <summary>One worker: claimed, made, and draining the queue until no arm is left for it; released as it ends.</summary>
        private async Task DriveWorkerAsync(int number, long need, CancellationToken cancellationToken)
        {
            if (await ClaimAndMakeAsync(number, need, cancellationToken).ConfigureAwait(false) is not { } graph)
            {
                return;
            }

            try
            {
                await DrainAsync(number, graph, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                _runner._copies.Release(Worker(number), _work.RunId);
            }
        }

        /// <summary>
        /// Claims worker <paramref name="number"/>, makes it and reads what each arm is judged on from its build: its graph,
        /// the worker held until whoever asked releases it; or <see langword="null"/> where it was not made - another sweep
        /// holds it, or making it failed - which retires it saying why, and leaves it released.
        /// </summary>
        private async Task<IWorkerGraph?> ClaimAndMakeAsync(int number, long need, CancellationToken cancellationToken)
        {
            var worker = Worker(number);

            _runner._copies.ReleaseAbandoned(worker);

            var claim = _runner._copies.Claim(worker, _work.RunId);

            if (!claim.Taken)
            {
                Unmade(number, LegVerdict.RefusedLocked, $"'{worker}' is held by another sweep: {claim.HeldBy}");
                return null;
            }

            var made = false;

            try
            {
                if (await MakeAsync(number, need, worker, cancellationToken).ConfigureAwait(false) is not { } graph)
                {
                    return null;
                }

                await ReadKeysAsync(number, graph, cancellationToken).ConfigureAwait(false);
                made = true;

                return graph;
            }
            finally
            {
                if (!made)
                {
                    _runner._copies.Release(worker, _work.RunId);
                }
            }
        }

        /// <summary>Worker <paramref name="number"/>, made, draining the queue until no arm is left for it.</summary>
        private async Task DrainAsync(int number, IWorkerGraph graph, CancellationToken cancellationToken)
        {
            while (await _queue.TakeAsync(number, cancellationToken).ConfigureAwait(false) is { } arm)
            {
                Driven driven;

                try
                {
                    driven = await DriveArmAsync(number, arm, graph, cancellationToken).ConfigureAwait(false);
                }
                catch
                {
                    // Taken and not driven: the sweep was stopped, or a refusal of the run ended it, while the arm
                    // waited for its machine or for its binary's control. Given back, so it is said stopped with the
                    // arms no worker drove.
                    _queue.GiveBack(number);
                    throw;
                }

                _entries[arm.Id] = driven.Entry;

                // A worker retired is dealt no other arm, and so ends here.
                if (driven.Retired is { } retired)
                {
                    _queue.Retire(number, retired, requeue: false);
                }
                else
                {
                    _queue.Done(number);
                }

                if (driven.Refusal is { } refusal)
                {
                    // Raised once the arm's line is kept and its sites are back: it ends the sweep, as it ends the run.
                    ExceptionDispatchInfo.Throw(refusal);
                }
            }
        }

        /// <summary>
        /// Makes worker <paramref name="number"/> under a unit of admission claiming the room it still needs: its copy synced
        /// from the sweep's reading, and built whole as the leg builds. The worker's build graph, or <see langword="null"/>
        /// where it could not be made, and it is retired saying why - whatever kept it from being made, short of a stop or a
        /// refusal of the run.
        /// </summary>
        private async Task<IWorkerGraph?> MakeAsync(int number, long need, string worker, CancellationToken cancellationToken)
        {
            Admission? admitted = null;

            try
            {
                var copied = _fetched.Count == 0 ? "its copy of the tree" : "its copy of the tree, and of the dependency sources the leg's build fetched";
                var room = need > 0
                    ? new RoomNeed(
                        need,
                        _subject.ExpectedBuildBytes is null ? copied : $"{copied}, and its build {_subject.ExpectedBuildSource}",
                        worker,
                        string.Empty)
                    : null;

                (admitted, var refusal) = await AskAsync(new UnitAdmission($"worker-{number}", room, First()) { CountedAs = "workers" }, arm: null, cancellationToken).ConfigureAwait(false);

                if (refusal is not null)
                {
                    Unmade(number, LegVerdict.NotAdmitted, refusal);
                    return null;
                }

                using var told = admitted?.Tells();
                using var counted = admitted?.Counted();

                _work.Progress($"worker {number}: making '{worker}' the tree as it was read, for {_leg.Variant.DirectoryName}");
                await _runner._copies.SyncAsync(_reading, worker, cancellationToken).ConfigureAwait(false);

                // What it keeps of dependency sources is made what this sweep read, as its copy of the tree was: each given
                // again by content, and what an earlier sweep left of one no longer given removed.
                if (_fetched.Count > 0)
                {
                    _work.Progress($"worker {number}: giving it the dependency sources the leg's build fetched");
                }

                await _runner._copies.SyncFetchedAsync(_fetched, worker, cancellationToken).ConfigureAwait(false);

                _work.Progress($"worker {number}: building {_leg.Variant.DirectoryName} whole, in '{WorkerBuild(number)}'");
                var request = Request(number, worker, _records.Named(MutationRecords.WorkersDirectory, $"{number}"), _subject.Project, arm: null);
                var baseline = Noted($"worker {number}'s build of the unmutated tree", await _runner._builder.BuildAsync(_config, request, cancellationToken).ConfigureAwait(false));

                // A phase of it not let start leaves the worker unmade, not admitted, as its own unit's refusal does; a place met
                // beside the floor's stop of it refuses the run once the worker's line is kept (BuildResult.EndsTheRun).
                if (baseline.Verdict.Verdict != LegVerdict.Passed)
                {
                    Unmade(number, baseline.Verdict.Verdict, $"its build of the unmutated tree: {baseline.Verdict.Detail}");

                    if (baseline.EndsTheRun is { } place)
                    {
                        throw place;
                    }

                    return null;
                }

                counted?.Whole = true;

                return await _runner._builder.ReadGraphAsync(_config, request, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (!Stops(ex, cancellationToken) && !EndsTheRun(ex))
            {
                // This worker's alone, whatever it is: the disk full as its copy is written or its build recorded is no
                // reason to lose what the other workers judge.
                var failure = Failure(ex, "it could not be made");

                Unmade(number, failure.Verdict, failure.Detail);

                // A refusal of the run met beside what kept it ends the sweep once the worker's line is kept, as a place met
                // beside the floor's stop of its build does.
                if (KnownCauses.RefusalAfterTheLine(null, ex) is { } refusal)
                {
                    throw refusal;
                }

                return null;
            }
            finally
            {
                // The room a worker's making claims is given back once it is made: its copy and its build are then on disk,
                // and what each arm rebuilds in it takes no more.
                admitted?.Dispose();
            }
        }

        /// <summary>
        /// Asks this machine to take <paramref name="unit"/>, unless it has refused an arm of this sweep: then nothing is
        /// asked, and a unit still waiting stops waiting, each refused as that arm was. What was taken, held until
        /// disposed, or why the unit was not.
        /// </summary>
        /// <remarks>
        /// A refusal comes once the machine has kept a unit waiting as long as it allows. Each arm after one refused would
        /// wait as long again to be told the same: a sweep of a hundred arms would take days to say what its first refusal
        /// said. A worker's own unit refused ends nothing but that worker - it claims room, which no arm does.
        /// </remarks>
        /// <param name="unit">The unit asking.</param>
        /// <param name="arm">The arm the unit is, or <see langword="null"/> for a worker's.</param>
        /// <param name="cancellationToken">Stops the wait.</param>
        private async Task<(Admission? Taken, string? Refusal)> AskAsync(UnitAdmission unit, MutationArm? arm, CancellationToken cancellationToken)
        {
            if (_refused is { } before)
            {
                return (null, Unasked(before));
            }

            using var asking = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _unasked.Token);
            Admission? admitted;

            try
            {
                admitted = await _work.AdmitUnit(unit, asking.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (_unasked.IsCancellationRequested && _refused is { } meanwhile)
            {
                return (null, Unasked(meanwhile));
            }

            if (admitted is not { Refusal: { } refusal })
            {
                return (admitted, null);
            }

            if (arm is not null && Interlocked.CompareExchange(ref _refused, new RefusedArm(arm.Id, refusal), null) is null)
            {
                await _unasked.CancelAsync().ConfigureAwait(false);
            }

            return (null, refusal);
        }

        /// <summary>Why a unit is not admitted once the sweep's machine has refused <paramref name="refused"/>.</summary>
        private static string Unasked(RefusedArm refused)
            => $"the sweep stopped asking its machine once arm '{refused.Arm}' was not admitted: {refused.Refusal}";

        /// <summary>
        /// Takes one of the sweep's machine's process slots for <paramref name="unit"/>, a phase of a worker's build or a run of
        /// its binary - asked as every unit of the sweep is (<see cref="AskAsync"/>), so a refusal of one of
        /// <paramref name="arm"/>'s stops the sweep asking - or the refusal, as the phase runner raises it
        /// (<see cref="PhaseRequest.ProcessSlot"/>).
        /// </summary>
        private async Task<Admission?> SlotAsync(MutationArm? arm, string unit, CancellationToken cancellationToken)
        {
            var (taken, refusal) = await AskAsync(UnitAdmission.HeavyProgram(unit), arm, cancellationToken).ConfigureAwait(false);

            return refusal is null ? taken : Admission.Refused(new AdmissionFact(false, 0), refusal);
        }

        /// <summary>The unit <paramref name="phase"/> of what goes by <paramref name="named"/> (<see cref="LegRecords.Named"/>) asks under: its name below the leg's.</summary>
        private string UnitOf(string named, string phase) => $"{named[(_work.Leg.Name.Length + 1)..]}/{phase}";

        /// <summary>
        /// <paramref name="build"/>, unless a phase of it was not let start (<see cref="BuildResult.NotLetStart"/>): raised then,
        /// so the arm, or the binary, it was built for ends not admitted rather than judged on a build that never ran.
        /// </summary>
        private static BuildResult LetStart(BuildResult build) => build.NotLetStart is { } refused ? throw refused : build;

        /// <summary>
        /// Drives <paramref name="arm"/> in worker <paramref name="number"/>, under a unit of admission of its own: its
        /// line, why the worker is retired where it drives no other, and the refusal of the run that ended the arm where
        /// one did. A failure outside the arm's own build and run - in its machine's answer, its binary's control, its
        /// record - is its verdict as one inside is, and never the sweep's end.
        /// </summary>
        /// <exception cref="OperationCanceledException">The sweep was stopped before the arm was observed: nothing of it was written.</exception>
        /// <exception cref="HarnessException">A refusal of the run was raised before the arm was observed: nothing of it was written.</exception>
        private async Task<Driven> DriveArmAsync(int number, MutationArm arm, IWorkerGraph graph, CancellationToken cancellationToken)
        {
            var started = Stopwatch.GetTimestamp();
            var records = _records.Under(MutationRecords.ArmsDirectory, arm.Id);

            try
            {
                var (admitted, refusal) = await AskAsync(new UnitAdmission(arm.Id, null, First()) { CountedAs = "arms" }, arm, cancellationToken).ConfigureAwait(false);

                using (admitted)
                {
                    if (refusal is not null)
                    {
                        // Nothing of it was observed: what the record holds of it stands.
                        return new Driven(Record(arm, ReachedVerdict.Of(LegVerdict.NotAdmitted, refusal), number, started, null, records, await JudgingAsync(arm).ConfigureAwait(false), observed: false));
                    }

                    using var told = admitted?.Tells();
                    using var counted = admitted?.Counted();

                    _work.Progress($"arm {arm.Id}, on worker {number}" + (_why.TryGetValue(arm.Id, out var why) ? $": pending, {why.Said}" : string.Empty));

                    RunBound? bound = null;

                    if (arm.Kind == RedKind.TestRed)
                    {
                        var control = await ControlAsync(number, arm.Runner, graph, cancellationToken).ConfigureAwait(false);

                        if (control.Stops is { } stops)
                        {
                            // Kept: the newest evidence on what it is judged on is that its binary is not green unmutated.
                            var stopped = ReachedVerdict.Of(LegVerdict.Stopped, stops);
                            var judging = await JudgingAsync(arm).ConfigureAwait(false);

                            Kept(arm, stopped, judging);

                            return new Driven(Undriven(arm, stopped) with { Key = judging.Key?.Key });
                        }

                        bound = control.Bound;
                    }

                    var observed = await ObserveAsync(number, arm, graph, records, bound, cancellationToken).ConfigureAwait(false);

                    // One that was judged did all an arm does; any other may have taken less.
                    counted?.Whole = !observed.Ended && observed.Verdict.Verdict is LegVerdict.Passed or LegVerdict.Failed;

                    return new Driven(
                        Record(arm, observed.Verdict, number, started, observed.Report, records, await JudgingAsync(arm).ConfigureAwait(false), observed: !observed.Ended),
                        observed.Retired,
                        observed.Refusal);
                }
            }
            catch (Exception ex) when (!Stops(ex, cancellationToken) && !EndsTheRun(ex))
            {
                var failure = Failure(ex, "the sweep could not drive this arm");

                // A refusal of the run met beside it ends the sweep once the arm's line is kept.
                return new Driven(
                    Record(arm, failure, number, started, null, records, await JudgingAsync(arm).ConfigureAwait(false), observed: true),
                    Defect(arm, failure),
                    KnownCauses.RefusalAfterTheLine(null, ex));
            }
        }

        /// <summary>
        /// Everything an arm's verdict is decided from: its pre-flight, its mutation and the build of it, and its run or its
        /// paired control - every site put back as it was, whatever happens, and checked against the reading of the tree.
        /// </summary>
        private async Task<Observed> ObserveAsync(
            int number,
            MutationArm arm,
            IWorkerGraph graph,
            string records,
            RunBound? bound,
            CancellationToken cancellationToken)
        {
            var worker = Worker(number);
            var buildDirectory = WorkerBuild(number);
            var named = _records.Named(MutationRecords.ArmsDirectory, arm.Id);
            List<SiteState> sites;
            (ArmPreflight Preflight, byte[]? Control, string? Diagnostic, IReadOnlyList<string> Builds, IReadOnlyList<string> Outputs) flight;

            try
            {
                sites =
                [
                    .. arm.Sites.Select(declared => new SiteState(
                        declared,
                        worker,
                        InWorker(worker, declared.Site),
                        _runner._site.Read(worker, InWorker(worker, declared.Site)),
                        _reading.Files.Entries.GetValueOrDefault(declared.Site))),
                ];
                flight = Preflight(arm, worker, sites, graph);
            }
            catch (Exception ex) when (KnownCauses.Unplaced(ex))
            {
                // Before anything was built or written: the arm alone is lost, and its worker's copy is as it was - the verdict
                // what its sites raised comes to, read as a leg's is (the worker's copy a leg's place: a link the arm failed,
                // 20, any other file-failed, 16, through KnownCauses.InALegsPlace), never poisoned, so the worker, which only
                // a defect retires, drives the next arm.
                return new Observed(Failure(
                    KnownCauses.InOtherWords(ex, why => $"a file its pre-flight reads could not be read, so nothing of the arm was built or written: {why.TrimEnd('.')}"),
                    "a file its pre-flight reads could not be read"));
            }

            var (preflight, control, diagnostic, builds, outputs) = flight;
            var observation = new ArmObservation(preflight);

            if (ArmJudge.Judge(arm, observation) is { } refused)
            {
                return new Observed(Held(arm, refused));
            }

            ReachedVerdict? failure = null;
            HarnessException? refusal = null;
            JUnitReport? report = null;
            var ended = false;
            string? restored;

            try
            {
                var project = _subject.Project.Retargeted(builds, outputs);
                var before = _runner._builder.ReadLog(buildDirectory);

                await WriteAsync([.. sites.Select(state => (state, state.Mutated!))], buildDirectory, cancellationToken).ConfigureAwait(false);

                var build = LetStart(Noted(
                    $"the build of arm '{arm.Id}'",
                    await _runner._builder
                        .BuildAsync(_config, Request(number, worker, named, project, arm), cancellationToken)
                        .ConfigureAwait(false)));

                observation = observation with { Build = Observe(build, before, buildDirectory, preflight.Dependents, graph) };

                // A place met beside the floor's stop of the build ends the sweep once the arm's line is kept (BuildResult.EndsTheRun).
                refusal = build.EndsTheRun;

                if (ArmJudge.Judge(arm, observation) is null && ArmJudge.Next(arm, observation) == ArmStep.Control)
                {
                    // The paired control replaces a text of the site as it was, never as the mutation left it.
                    var controlBefore = _runner._builder.ReadLog(buildDirectory);

                    await WriteAsync([(sites[0], control!)], buildDirectory, cancellationToken).ConfigureAwait(false);

                    var controlBuild = LetStart(Noted(
                        $"the build of the paired control of arm '{arm.Id}'",
                        await _runner._builder
                            .BuildAsync(_config, Request(number, worker, _records.Named(MutationRecords.ArmsDirectory, arm.Id, MutationRecords.PairedControlDirectory), project, arm), cancellationToken)
                            .ConfigureAwait(false)));

                    observation = observation with { Control = Observe(controlBuild, controlBefore, buildDirectory, preflight.Dependents, graph) };
                    refusal ??= controlBuild.EndsTheRun;
                }
                else if (ArmJudge.Judge(arm, observation) is null)
                {
                    // An arm whose runner builds no program is refused by its pre-flight, so one that reaches its run has
                    // the unmutated run that bounds it. Were the two ever to disagree, the arm says so, as a defect:
                    // never a run with no bound, nor one stopped the moment it starts.
                    var within = bound
                        ?? throw new InvalidOperationException($"no unmutated run of '{arm.Runner}' bounds the run of arm '{arm.Id}'");

                    var run = Noted(
                        $"the run of arm '{arm.Id}'",
                        "which its bound is held against",
                        await _runner._tests
                            .RunAsync(RunRequest(named, worker, buildDirectory, graph.ProgramOf(arm.Runner).Path!, records, within, diagnostic, arm), cancellationToken)
                            .ConfigureAwait(false));

                    report = run.Run.Report.Read;
                    observation = observation with { Run = run.Run };

                    // A refusal of the run met beside the stop at its bound ends the sweep once the arm's line is kept.
                    refusal ??= run.EndsTheRun;
                }
            }
            catch (Exception ex) when (Stops(ex, cancellationToken))
            {
                ended = true;
                failure = ReachedVerdict.Of(LegVerdict.Stopped, "the sweep was stopped while it was driven, and each site was put back as it was");
            }
            catch (Exception ex) when (KnownCauses.RefusalBegun(ex) is { } ending)
            {
                // Ends the sweep, as it ends the run, once the arm's sites are back and its line is kept: decided by the end
                // the arm raised (KnownCauses.RefusalBegun), never by the type it was raised together as with what was met -
                // a failure, a not-admitted or an unmeasured kept beside a place is that end's line, read below, the place
                // ending the sweep after it.
                ended = true;
                refusal = ending;
                failure = ReachedVerdict.Of(
                    LegVerdict.Stopped,
                    $"a refusal of the run ended the sweep while it was driven, and each site was put back as it was: {ending.Message.TrimEnd('.')}");
            }
            catch (Exception ex) when (KnownCauses.FirstEnd(ex) is ProcessSlotRefusedException)
            {
                // A build or the run of it its machine did not let start in the time its rule allows - by itself, or kept
                // beside what was met on the way out of it: not admitted, nothing of it judged, and its record stands; a
                // refusal of the run met beside it ends the sweep once the arm's line is kept.
                ended = true;
                failure = Failure(ex, "the sweep could not judge this arm");
                refusal = KnownCauses.RefusalAfterTheLine(refusal, ex);
            }
            catch (Exception ex)
            {
                // The arm's own: the verdict that failure comes to (Failure, Verdicts.ForFailure) - a refusal's, file-failed
                // for a file met, failed where its cause can be named, and otherwise poisoned - with its worker, whose copy nothing then vouches for, driving no other. A refusal of
                // the run met beside it ends the sweep once the arm's line is kept, after any its build or run carried.
                failure = Failure(ex, "the sweep could not judge this arm");
                refusal = KnownCauses.RefusalAfterTheLine(refusal, ex);
            }
            finally
            {
                restored = await RestoreAsync(sites, buildDirectory).ConfigureAwait(false);
            }

            // Before anything else the arm came to: stopping a sweep, or ending it, never hides a copy it left mutated.
            if (restored is not null)
            {
                return new Observed(
                    ReachedVerdict.Of(LegVerdict.Poisoned, $"a site could not be put back as it was, so its worker drives no other arm: {restored}"),
                    report,
                    $"a site of arm '{arm.Id}' could not be put back as it was: {restored}",
                    refusal,
                    ended);
            }

            if (failure is not null)
            {
                return new Observed(failure, report, Defect(arm, failure), refusal, ended);
            }

            return new Observed(
                ArmJudge.Judge(arm, observation) is { } judged ? Held(arm, judged) : ReachedVerdict.OrPoisoned(null, $"{_leg.Name}/{arm.Id}"),
                report,
                Refusal: refusal);
        }

        /// <summary>
        /// Why the worker that drove <paramref name="arm"/> drives no other, where the arm ended <c>poisoned</c> by a
        /// failure nobody named: nothing then vouches for its copy. <see langword="null"/> for any other end.
        /// </summary>
        private static string? Defect(MutationArm arm, ReachedVerdict failure)
            => failure.Verdict == LegVerdict.Poisoned ? $"arm '{arm.Id}' ended in a defect: {failure.Detail}" : null;

        /// <summary>
        /// <paramref name="judged"/>, the verdict the judge reached for <paramref name="arm"/>, as the sweep reports it: held
        /// to the arm's designed verdict in a self-test, and as reached otherwise. Only the judge's own verdict is held: one
        /// a sweep ended the arm with - stopped, not admitted, a defect - says nothing of how the judge read it.
        /// </summary>
        private ReachedVerdict Held(MutationArm arm, ReachedVerdict judged)
            => _subject.Hold is { } hold ? hold(arm.Id, judged) : judged;

        /// <summary>
        /// What an arm's pre-flight reads of the worker's copy and its build, with what the arm writes once it passes: the
        /// paired control's site, the diagnostic, and the targets and files its build builds.
        /// </summary>
        private (ArmPreflight Preflight, byte[]? Control, string? Diagnostic, IReadOnlyList<string> Builds, IReadOnlyList<string> Outputs) Preflight(
            MutationArm arm,
            string worker,
            IReadOnlyList<SiteState> sites,
            IWorkerGraph graph)
        {
            var problems = new List<string>();
            var counts = new List<TextCount>();
            var unchanged = new List<UnchangedSite>();

            byte[]? Text(string cited, bool before)
            {
                var bytes = _runner._site.Read(worker, InWorker(worker, cited));

                if (bytes is null)
                {
                    problems.Add($"text '{cited}' is not a file in the worker's copy of the tree");
                    return null;
                }

                var text = SiteEdit.Text(bytes);

                if (before && text.Length == 0)
                {
                    problems.Add($"the text in '{cited}' holds nothing, and a text holding nothing occurs everywhere");
                    return null;
                }

                return text;
            }

            foreach (var state in sites)
            {
                // Every text of the site, replaced together as one edit of it: each read, and looked for in the site as
                // the worker's copy holds it, whichever of them another would move.
                var declared = state.Declared.Texts;
                var texts = declared.Select(text => (Before: Text(text.Before, before: true), After: Text(text.After, before: false))).ToList();

                if (state.Pristine is not { } pristine || texts.Any(text => text.Before is null || text.After is null))
                {
                    continue;
                }

                var edits = SiteEdit.ApplyAll(pristine, [.. texts.Select(text => (text.Before!, text.After!))]);

                state.Mutated = edits.Edited;

                for (var index = 0; index < declared.Count; index++)
                {
                    counts.Add(new TextCount(declared[index].Before, state.Declared.Site, edits.Texts[index].Occurrences));

                    if (edits.Texts[index].ChangesNothing)
                    {
                        unchanged.Add(new UnchangedSite(declared[index].Before, declared[index].After, state.Declared.Site));
                    }
                }

                problems.AddRange(edits.Overlapping.Select(pair =>
                    $"the text in '{declared[pair.Later].Before}' overlaps the text in '{declared[pair.Earlier].Before}' in '{state.Declared.Site}', "
                    + "where the texts of one file are replaced together and no two share a byte of it"));
            }

            byte[]? control = null;

            if (arm.Control is { } paired && sites[0].Pristine is { } own)
            {
                var before = Text(paired.Before, before: true);
                var after = Text(paired.After, before: false);

                if (before is not null && after is not null)
                {
                    var edit = SiteEdit.Apply(own, before, after);

                    control = edit.Edited;
                    counts.Add(new TextCount(paired.Before, arm.Own.Site, edit.Occurrences));

                    if (edit.ChangesNothing)
                    {
                        unchanged.Add(new UnchangedSite(paired.Before, paired.After, arm.Own.Site));
                    }
                }
            }

            string? diagnostic = null;

            if (arm.Kind == RedKind.TestRed && Text(arm.Diagnostic, before: true) is { } said)
            {
                diagnostic = System.Text.Encoding.UTF8.GetString(said);
            }

            var builds = ArmJudge.Builds(arm);
            var outputs = builds.SelectMany(graph.OutputsOf).Distinct(StringComparer.Ordinal).ToList();

            // A site the reading does not hold as the row spells it, by how the reading does spell it where only the case
            // of its letters differs: found there by a file system that folds case, and by no other.
            var unread = sites
                .Where(state => state.Read is null)
                .Select(state => (State: state, Tree: _reading.Files.Paths.FirstOrDefault(path => string.Equals(path, state.Declared.Site, StringComparison.OrdinalIgnoreCase))))
                .ToList();

            return (
                new ArmPreflight
                {
                    MisspeltSites = [.. unread.Where(site => site.Tree is not null).Select(site => new SiteSpelling(site.State.Declared.Site, site.Tree!))],
                    MissingSites = [.. sites.Where(state => state.Pristine is null).Select(state => state.Declared.Site)],
                    UnreadSites = [.. unread.Select(site => site.State.Declared.Site)],
                    TextProblems = problems,
                    Counts = counts,
                    Unchanged = unchanged,
                    TargetBuilt = graph.OutputsOf(arm.Target).Count > 0,
                    RunnerProblem = arm.Kind == RedKind.TestRed ? graph.ProgramOf(arm.Runner).Problem : null,
                    Dependents = graph.DependentObjects(builds, [.. sites.Select(state => state.Path)]),
                },
                control,
                diagnostic,
                builds,
                outputs);
        }

        /// <summary>
        /// The pristine control of <paramref name="runner"/> on this leg: built and run in worker <paramref name="number"/>
        /// the first time any worker needs it, and shared by every arm of the binary.
        /// </summary>
        private Task<PristineOutcome> ControlAsync(int number, string runner, IWorkerGraph graph, CancellationToken cancellationToken)
            => _controls
                .GetOrAdd(runner, _ => new Lazy<Task<PristineOutcome>>(() => RunControlAsync(number, runner, graph, cancellationToken)))
                .Value;

        private async Task<PristineOutcome> RunControlAsync(int number, string runner, IWorkerGraph graph, CancellationToken cancellationToken)
        {
            var worker = Worker(number);
            var buildDirectory = WorkerBuild(number);
            var records = _records.Under(MutationRecords.ControlsDirectory, runner);
            var named = _records.Named(MutationRecords.ControlsDirectory, runner);
            var program = graph.ProgramOf(runner);

            // A runner that builds no program is each of its arms' pre-flight to say, as violated: there is nothing to control.
            if (program.Path is not { } path)
            {
                return PristineOutcome.NothingToControl;
            }

            _work.Progress($"the unmutated {runner}, on worker {number}");

            try
            {
                var build = LetStart(Noted(
                    $"the build of the unmutated {runner}",
                    await _runner._builder
                        .BuildAsync(_config, Request(number, worker, named, _subject.Project.Retargeted([runner], graph.OutputsOf(runner)), arm: null), cancellationToken)
                        .ConfigureAwait(false)));
                var observed = new ArmBuild(build.Verdict, [], []);

                if (build.Verdict.Verdict != LegVerdict.Passed)
                {
                    var unbuilt = Decided(PristineJudge.Judge(runner, observed, null, TimeSpan.Zero, _subject.Settings.RunTimeFactor));

                    Control(unbuilt, records, asked: null);

                    // A place met beside the floor's stop of the build refuses the run once the control is kept (BuildResult.EndsTheRun).
                    if (build.EndsTheRun is { } place)
                    {
                        throw place;
                    }

                    return unbuilt;
                }

                var run = Noted(
                    $"the run of the unmutated {runner}",
                    "which bounds the run of each of its arms",
                    await _runner._tests
                        .RunAsync(RunRequest(named, worker, buildDirectory, path, records, null, null, arm: null), cancellationToken)
                        .ConfigureAwait(false));

                var judged = PristineJudge.Judge(runner, observed, run.Run, run.Duration, _subject.Settings.RunTimeFactor);

                // What ctest registers for the red cases that a sweep does not apply, read in the worker that ran the
                // control, once per runner per sweep - as the control itself is - and only where it reddened cases: the
                // build has just run, so the tests a build discovers are there to list.
                var asked = judged.Reds is { Count: > 0 }
                    ? await _runner._ctests.AskAsync(Question(worker, buildDirectory, Path.Combine(buildDirectory, path), judged.Reds, records), cancellationToken).ConfigureAwait(false)
                    : null;
                var said = judged.Said(
                    asked is null ? null : asked.Match is { } match ? match.Said : $"what ctest registers for it could not be read: {asked.Unread}",
                    PhaseLogs.In(records, ArmTestRunner.PhaseName));

                Control(said, records, asked);

                return Decided(said);
            }
            catch (Exception ex) when (!Stops(ex, cancellationToken) && !EndsTheRun(ex))
            {
                // The leg's own, as a build of the leg that could not run would be, whatever kept it: only this binary's
                // arms are stopped, and every other binary's are still driven.
                var could = $"the unmutated {runner} could not be built and run";
                var failure = Failure(ex, could);
                var outcome = Decided(PristineOutcome.Stopped(
                    failure.Verdict == LegVerdict.Poisoned ? failure : failure with { Detail = $"{could}: {failure.Detail}" },
                    $"{could}, so nothing could tell what a mutation of it changed"));

                Control(outcome, records, asked: null);

                // A refusal of the run met beside what kept it refuses the run once the control is kept, as a place met beside
                // the floor's stop of its build does.
                if (KnownCauses.RefusalAfterTheLine(null, ex) is { } refusal)
                {
                    throw refusal;
                }

                return outcome;
            }
        }

        /// <summary>
        /// What a red control asks about the binary it ran, in the worker whose build ran it: the pieces
        /// <see cref="RunRequest"/> starts the binary with, which the asking starts as the leg's tests start - its own
        /// results directory, which the invocation's args may name, made in the control's records.
        /// </summary>
        private CtestQuestion Question(string worker, string buildDirectory, string program, IReadOnlyList<string> redCases, string records)
        {
            var invocation = _subject.Tests is { } settings ? TestInvocationResolver.InvocationFor(settings, _leg.Os) : null;

            return new CtestQuestion(
                program,
                redCases,
                _subject.Tests,
                _leg.Os,
                new LegPaths(worker, buildDirectory)
                {
                    Identity = _leg.IdentityFor(_work.RunId.Value),
                    BuildType = BuildAdapters.Find(_subject.Project.Type)?.BuildTypeOf(_config, _leg.Variant.Config),
                    BuiltConfiguration = CMakeCache.BuiltIn(_runner._fileSystem, buildDirectory),
                    Compilers = _runner._toolchains.NamedFor(_subject.Project, buildDirectory),
                    ResultsDirectory = Path.Combine(records, Testing.TestResults.DirectoryName),
                },
                [.. _leg.InCopy ? invocation?.RemoteExcludes ?? [] : [], .. invocation is null ? [] : Testing.TestService.NotRunIsolated(invocation)],
                worker,
                _leg.Environment,
                _leg.Host.ProgramDirectories,
                _config.Defaults.TestCores);
        }

        /// <summary>
        /// Keeps <paramref name="outcome"/>'s control on the leg's line, where it did not pass: each control that stops a
        /// binary's arms is said beneath the leg, with its red cases, where its records are and what ctest registered for
        /// them.
        /// </summary>
        private void Control(PristineOutcome outcome, string records, CtestAsked? asked)
        {
            if (outcome.Leg is not { } leg)
            {
                return;
            }

            _controlEntries[Path.GetFileName(records)] = new ControlEntry(
                Path.GetFileName(records),
                Verdicts.Display(leg.Verdict),
                leg.Detail,
                [.. outcome.Reds ?? []],
                _runner._output.Shown(records),
                asked is null ? null : new CtestControl(asked.Match?.Wire, asked.Unread, [.. asked.Match?.Tests ?? []]));
        }

        /// <summary><paramref name="outcome"/>, its verdict for the leg counted among the leg's own.</summary>
        private PristineOutcome Decided(PristineOutcome outcome)
        {
            if (outcome.Leg is { } leg)
            {
                _own.Enqueue(leg);
            }

            return outcome;
        }

        /// <summary>
        /// One build of an arm as the judge reads it: the steps a failed build said failed, and the objects depending on a
        /// site that ninja's log shows no step run for where it passed.
        /// </summary>
        private ArmBuild Observe(BuildResult build, NinjaLog? before, string buildDirectory, IReadOnlyList<string> dependents, IWorkerGraph graph)
        {
            if (build.Verdict.Verdict == LegVerdict.Failed)
            {
                var failed = build.Phases.LastOrDefault(phase => !phase.Passed && string.Equals(phase.Phase, CMakeAdapter.BuildPhase, StringComparison.Ordinal));

                return new ArmBuild(build.Verdict, failed is null ? [] : graph.FailedOutputs(failed.Output.Lines()), []);
            }

            if (build.Verdict.Verdict != LegVerdict.Passed)
            {
                return new ArmBuild(build.Verdict, [], []);
            }

            if (before is null || _runner._builder.ReadLog(buildDirectory) is not { } after)
            {
                return new ArmBuild(
                    ReachedVerdict.Of(
                        LegVerdict.Unmeasured,
                        $"ninja's log in '{buildDirectory}', the worker's build of {_leg.Variant.DirectoryName}, could not be read "
                        + $"{(before is null ? "before" : "after")} the build, so nothing witnessed "
                        + "that each object depending on the site was rebuilt"),
                    [],
                    []);
            }

            var rebuilt = NinjaLog.Rebuilt(before, after, dependents);

            return new ArmBuild(build.Verdict, [], [.. dependents.Except(rebuilt, StringComparer.Ordinal)]);
        }

        /// <summary>
        /// Writes each site's new bytes dated forward of what the worker's last build left, then waits until the clock is
        /// past that, so the build that follows sees every one changed and dates nothing it writes before them.
        /// </summary>
        private async Task WriteAsync(IReadOnlyList<(SiteState Site, byte[] Bytes)> writes, string buildDirectory, CancellationToken cancellationToken)
        {
            var stamp = _runner._site.Stamp(buildDirectory);

            foreach (var (state, bytes) in writes)
            {
                state.Touched = true;
                await _runner._site.WriteAsync(state.Worker, state.Path, bytes, stamp, cancellationToken).ConfigureAwait(false);
            }

            await _runner._site.UntilPastAsync(stamp, told => _work.Progress(told.Line()), cancellationToken).ConfigureAwait(false);
        }

        /// <summary>
        /// Puts each site written back as the worker held it, dated forward so the next build rebuilds what the mutation
        /// built, and checks every site against the sweep's reading of the tree by its hash; what is wrong, or
        /// <see langword="null"/> where nothing is. Never stopped: a sweep stopped part way still puts its sites back. Each
        /// site is put back and checked on its own, so one that cannot be written or read keeps no other from it.
        /// </summary>
        /// <param name="sites">The sites of an arm past its pre-flight: each a file the worker held, as the reading spells it.</param>
        /// <param name="buildDirectory">The worker's build directory.</param>
        private async Task<string?> RestoreAsync(IReadOnlyList<SiteState> sites, string buildDirectory)
        {
            var problems = new List<string>();
            var touched = sites.Where(state => state.Touched).ToList();

            if (touched.Count > 0)
            {
                var stamp = _runner._site.Stamp(buildDirectory);

                foreach (var state in touched)
                {
                    try
                    {
                        await _runner._site.WriteAsync(state.Worker, state.Path, state.Pristine!, stamp, CancellationToken.None).ConfigureAwait(false);
                    }
                    catch (Exception ex) when (KnownCauses.FileFailure(ex) || KnownCauses.Answerable(ex))
                    {
                        problems.Add($"writing '{state.Declared.Site}' back failed: {ex.Message.TrimEnd('.')}");
                    }
                }
            }

            foreach (var state in sites)
            {
                byte[]? held;

                try
                {
                    held = _runner._site.Read(state.Worker, state.Path);
                }
                catch (Exception ex) when (KnownCauses.Unplaced(ex))
                {
                    problems.Add($"'{state.Declared.Site}' could not be read back: {ex.Message.TrimEnd('.')}");
                    continue;
                }

                if (held is null)
                {
                    problems.Add($"'{state.Declared.Site}' is gone");
                }
                else if (!string.Equals(FileContentHash.Of(held), state.Read!.ContentHash, StringComparison.Ordinal))
                {
                    problems.Add($"'{state.Declared.Site}' does not hold what the tree held when the sweep read it");
                }
            }

            return problems.Count == 0 ? null : ReportText.Apart(problems);
        }

        /// <summary>
        /// A build in worker <paramref name="number"/>, which goes by <paramref name="named"/> - the leg's name and where
        /// below the leg's records its logs are kept (<see cref="LegRecords.Named"/>) - each phase of which holds one of the
        /// machine's process slots for its run, asked as every unit of the sweep is: for <paramref name="arm"/>, where it is
        /// one's (<see cref="SlotAsync"/>).
        /// </summary>
        /// <remarks>
        /// Configured with the dependency sources the worker has, beneath what the project sets itself: never those in the
        /// leg's own build directory, which a clean of the leg removes and a build of it may fetch again meanwhile. What an
        /// earlier sweep's configure gave the worker's build directory is removed from its cache first, so it holds
        /// nothing a sweep no longer gives.
        /// </remarks>
        private BuildRequest Request(int number, string worker, string named, ProjectConfig project, MutationArm? arm)
            => _leg.BuildRequestFor(
                _config,
                _work.RunDirectory,
                project.WithCacheVarsBeneath(FetchedSources.CacheVarsFor(_given, source => Kept(worker, source))),
                _work.Time) with
            {
                Leg = named,
                TreeRoot = worker,
                BuildDirectory = WorkerBuild(number),
                UnsetFirst = FetchedSources.Unset,
                ProcessSlot = (phase, token) => SlotAsync(arm, UnitOf(named, phase), token),
            };

        /// <summary>
        /// A whole run of <paramref name="program"/>, built in <paramref name="buildDirectory"/>, as the subject's tests start:
        /// the leg's, or where the subject has none, in the worker with what the leg's host gives it - holding one of the
        /// machine's process slots for its run, asked as every unit of the sweep is: for <paramref name="arm"/>, where it is
        /// one's (<see cref="SlotAsync"/>).
        /// </summary>
        private ArmRunRequest RunRequest(string named, string worker, string buildDirectory, string program, string records, RunBound? bound, string? diagnostic, MutationArm? arm)
        {
            var invocation = _subject.Tests is { } settings ? TestInvocationResolver.InvocationFor(settings, _leg.Os) : null;

            // What the worker's own build identified, where the invocation names a compiler: the worker is what runs.
            var paths = new LegPaths(worker, buildDirectory)
            {
                Identity = _leg.IdentityFor(_work.RunId.Value),
                Compilers = _runner._toolchains.NamedFor(_subject.Project, buildDirectory),
            };

            return new ArmRunRequest
            {
                Leg = named,
                Program = Path.Combine(buildDirectory, program),
                ProcessSlot = token => SlotAsync(arm, UnitOf(named, ArmTestRunner.PhaseName), token),
                ReportArgs = _subject.Settings.ReportArgs ?? [],
                RecordDirectory = records,
                WorkingDirectory = TestInvocationResolver.StartDirectory(invocation is null ? null : TestInvocationResolver.WorkingDirectoryFor(invocation, paths), worker),
                Environment = TestInvocationResolver.EnvironmentFor(_leg.Environment, invocation?.Env ?? new EnvironmentVariables()),
                ProgramDirectories = _leg.Host.ProgramDirectories,
                StallSeconds = _config.Defaults.StallSeconds,
                ClockStepToleranceMilliseconds = _config.Defaults.ClockStepToleranceMilliseconds,
                Bound = bound,
                Diagnostic = diagnostic,
                Told = told => _work.Progress($"{named}: {told.Line()}"),
            };
        }

        /// <summary>Worker <paramref name="number"/>'s copy.</summary>
        private string Worker(int number) => _subject.Workers.PathOf(number);

        /// <summary>The directory worker <paramref name="number"/> builds the leg's variant in (<see cref="WorkerFamily.BuildDirectoryOf"/>).</summary>
        private string WorkerBuild(int number) => _subject.Workers.BuildDirectoryOf(number);

        /// <summary>Whether this is the sweep's first ask of its machine, the one ask that settles.</summary>
        private bool First() => Interlocked.Exchange(ref _asked, 1) == 0;

        /// <summary>Retires worker <paramref name="number"/>, which could not be made, saying why.</summary>
        private void Unmade(int number, LegVerdict verdict, string why)
        {
            _unmade[number] = ReachedVerdict.Of(verdict, $"worker {number}: {why}");
            _queue.Retire(number, why, requeue: false);
        }

        /// <summary>
        /// <paramref name="arm"/>'s line where it reached <paramref name="verdict"/> driven by worker <paramref name="number"/>,
        /// with the key of what it was judged on, its record written beside its logs - and, where the verdict was
        /// <paramref name="observed"/>, kept with what it was judged on.
        /// </summary>
        private ArmEntry Record(MutationArm arm, ReachedVerdict verdict, int number, long started, JUnitReport? report, string records, Judging judging, bool observed)
        {
            if (observed)
            {
                Kept(arm, verdict, judging);
            }

            var entry = Swept(arm, new ArmEntry
            {
                Arm = arm.Id,
                Verdict = verdict.Verdict,
                Detail = verdict.Detail,
                Duration = Stopwatch.GetElapsedTime(started),
                Worker = number,
                Cases = report?.Ran,
                DeclaredCases = arm.Cases,
                Reds = report?.Reds,
                DeclaredReds = arm.Reds,
                Records = records,
                Key = judging.Key?.Key,
            });

            try
            {
                _runner._fileSystem.CreateDirectory(records);
                _runner._fileSystem.WriteAllTextAtomic(Path.Combine(records, MutationRecords.ArmRecordFileName), LedgerReport.ArmJson(entry) + "\n", CancellationToken.None);
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
            {
                _runner._output.Warn(_runner._commandName, $"{_leg.Name}: the record of arm '{arm.Id}' could not be written to '{records}': {ReportText.Sentence(ex.Message)}");
            }

            return entry;
        }

        /// <summary>
        /// Hands <paramref name="verdict"/> of <paramref name="arm"/> to the subject's sink, where it has one, with what the arm
        /// was judged on: when it was reached, by which run and in which tree, and the tables its key names.
        /// </summary>
        private void Kept(MutationArm arm, ReachedVerdict verdict, Judging judging)
        {
            if (_subject.Sink is not { } sink)
            {
                return;
            }

            sink.Judged(
                arm.Id,
                new RecordedVerdict
                {
                    Verdict = Verdicts.Display(verdict.Verdict),
                    Detail = verdict.Detail,
                    Run = _work.RunId.Value,
                    At = Now(),
                    SweptIn = _subject.SweptIn,
                    Key = judging.Key?.Key,
                    KeyUnread = judging.Key?.Key is null ? judging.Unread : null,
                    JudgedOn = judging.Key?.JudgedOn,
                    Causes = judging.Key?.Causes,
                },
                [.. judging.Key?.Tables.Values ?? []]);
        }

        /// <summary>
        /// The leg's line: the worst of its own verdicts and its arms', with how many arms reached what - under
        /// <c>--pending</c>, how many it swept and reached what, how many held a passed, and how many were not selected.
        /// </summary>
        private LegEntry Line(IReadOnlyList<ReachedVerdict> own, IReadOnlyList<(MutationArm Arm, ArmEntry Entry)> arms, IReadOnlyList<string> notes, PendingSweep? pending = null)
        {
            static string Counts(IEnumerable<ArmEntry> entries) => string.Join(
                ", ",
                entries
                    .GroupBy(arm => arm.Verdict)
                    .OrderBy(group => Verdicts.Rank(group.Key))
                    .Select(group => $"{group.Count()} {Verdicts.Display(group.Key)}"));

            var ordered = arms.OrderBy(pair => pair.Arm.Line).Select(pair => pair.Entry).ToList();
            var verdict = Verdicts.Worst([.. own.Select(reached => reached.Verdict), .. ordered.Select(arm => arm.Verdict)]);
            var detail = new List<string>(own.Where(reached => reached.Detail.Length > 0).Select(reached => reached.Detail));

            if (pending is null)
            {
                detail.Add($"{ReportText.Counted(ordered.Count, "arm")}: {Counts(ordered)}");
            }
            else
            {
                var swept = ordered.Where(arm => arm.Pending is not null).ToList();
                var unselected = ordered.Count - pending.Held - pending.Swept;

                detail.Add(
                    (pending.Swept == 0
                        ? $"nothing is pending: {ReportText.Counted(pending.Held, "arm")} hold a passed, each verified here"
                        : $"{ReportText.Counted(pending.Swept, "arm")} swept: {Counts(swept)}; {pending.Held.ToString(CultureInfo.InvariantCulture)} hold a passed")
                    + (unselected > 0 ? $"; {unselected.ToString(CultureInfo.InvariantCulture)} not selected" : string.Empty));
            }

            detail.AddRange(notes);

            // Beside the verdict and never in it, as a build's and a test's are; in one order, whichever worker met each.
            return _leg.Entry(verdict, ReportText.Apart(detail)) with
            {
                // Every item the leg's own verdicts' details stand for, whole, in their order (ReachedVerdict.Named).
                Named = [.. own.SelectMany(reached => reached.Named)],
                Arms = ordered,
                TimingNotes = [.. _timing.Order(StringComparer.Ordinal)],
                PendingSweep = pending,
                PathTooLong = own.Any(reached => reached.PathTooLong),
                Mend = own.FirstOrDefault(reached => reached.Verdict == verdict)?.Mend,
                Controls = [.. _controlEntries.OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => pair.Value)],
            };
        }

        /// <summary>
        /// <paramref name="build"/>, what it says of its own timings kept for the leg's line as <paramref name="of"/>'s: the
        /// same notes whichever command built (<see cref="BuildResult.Notes"/>) - rebuilt from clean, a phase that spanned
        /// a clock step.
        /// </summary>
        private BuildResult Noted(string of, BuildResult build)
        {
            foreach (var note in build.Notes)
            {
                _timing.Enqueue($"{of}: {note}");
            }

            return build;
        }

        /// <summary>
        /// <paramref name="run"/>, kept for the leg's line as <paramref name="of"/> where its clocks disagreed past the
        /// tolerance: its duration is then suspect, and <paramref name="resting"/> says what rests on that duration.
        /// </summary>
        private ArmRunResult Noted(string of, string resting, ArmRunResult run)
        {
            if (run.SteppedBy is { } drift)
            {
                _timing.Enqueue($"{of} spanned a clock step or a host sleep (wall and monotonic time disagreed by {drift}), so its duration, {resting}, is suspect");
            }

            return run;
        }
    }

    /// <summary><paramref name="arm"/>'s line where no worker drove it, reaching <paramref name="verdict"/>.</summary>
    private static ArmEntry Undriven(MutationArm arm, ReachedVerdict verdict) => new()
    {
        Arm = arm.Id,
        Verdict = verdict.Verdict,
        Detail = verdict.Detail,
        DeclaredCases = arm.Cases,
        DeclaredReds = arm.Reds,
    };

    /// <summary>Whether <paramref name="exception"/> is the sweep being stopped: a cancellation, with <paramref name="cancellationToken"/> cancelled.</summary>
    private static bool Stops(Exception exception, CancellationToken cancellationToken)
        => exception is OperationCanceledException && cancellationToken.IsCancellationRequested;

    /// <summary>
    /// Whether <paramref name="exception"/> began as a refusal of the run, which ends the sweep as it ends any leg's work - a
    /// path whose destination could not be told among them - read as a leg's executor reads a leg's end, by the end it began
    /// as (<see cref="KnownCauses.RefusalBegun"/>): one that began as anything else is the unit's own, a refusal of the run
    /// met beside it ending the sweep once the unit's line is kept (<see cref="KnownCauses.RefusalAfterTheLine"/>).
    /// </summary>
    private static bool EndsTheRun(Exception exception) => KnownCauses.RefusalBegun(exception) is not null;

    /// <summary>
    /// The verdict a failure that neither stops the sweep nor refuses the run comes to, read where a leg whose own work
    /// ends in it reads it (<see cref="Verdicts.ForFailure"/>): the verdict its refusal names, <c>unmeasured</c> where a
    /// phase's output could not be read back, <c>file-failed</c> for a failure of a file the harness met - a full disk, a
    /// denied path, the system's abort of a call - <c>failed</c> where its cause is one this build can name; and otherwise
    /// <c>poisoned</c> - nobody named it - saying <paramref name="unnamed"/>, then its type and what it said, as a leg's line
    /// says it (<see cref="Verdicts.Unnamed"/>: an end kept beside what was met said by its own type).
    /// </summary>
    /// <param name="exception">What was raised.</param>
    /// <param name="unnamed">What the sweep could not do, as a line begins where nothing named why.</param>
    private static ReachedVerdict Failure(Exception exception, string unnamed)
        => Verdicts.ForFailure(exception)
            ?? ReachedVerdict.Of(LegVerdict.Poisoned, $"{unnamed}, {Verdicts.Unnamed(exception).TrimEnd('.')}");

    /// <summary>Where <paramref name="cited"/>, as a row spells it, is in <paramref name="worker"/>'s copy.</summary>
    private static string InWorker(string worker, string cited) => Path.Combine(worker, cited.Replace('/', Path.DirectorySeparatorChar));
}
