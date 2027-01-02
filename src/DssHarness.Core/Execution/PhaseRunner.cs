using System.Diagnostics;
using System.Globalization;
using System.Runtime.ExceptionServices;
using System.Text;
using System.Text.RegularExpressions;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Output;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;
using DssHarness.Core.Text;

namespace DssHarness.Core.Execution;

/// <summary>One phase to run: a program, its arguments, and the evidence it must produce.</summary>
public sealed record PhaseRequest
{
    /// <summary>The leg this phase belongs to, which the ledger and the log path are keyed by.</summary>
    public required string Leg { get; init; }

    /// <summary>The phase's name, which also names its log file.</summary>
    public required string Phase { get; init; }

    /// <summary>
    /// The program: a name looked up on PATH, or a path. Never a shell string, so no shell's process
    /// emulation sits between the harness and the runner — MSYS's was measured losing tests from a
    /// parallel test run with no failure reported.
    /// </summary>
    public required string FileName { get; init; }

    /// <summary>Arguments, one element per argument, never pre-quoted.</summary>
    public IReadOnlyList<string> Arguments { get; init; } = [];

    /// <summary>Where the log of this phase's output is written; its directory is created if missing.</summary>
    public required string LogFile { get; init; }

    /// <summary>Working directory for the command, or <see langword="null"/> to inherit this one.</summary>
    public string? WorkingDirectory { get; init; }

    /// <summary>Environment overrides; a <see langword="null"/> value removes the variable.</summary>
    public IReadOnlyDictionary<string, string?> Environment { get; init; }
        = new Dictionary<string, string?>(StringComparer.Ordinal);

    /// <summary>
    /// The parsers the phase's log is read by (<see cref="PhaseParsers"/>), as its caller chose them: kept with the record of
    /// the phase, for whoever reads its log while it runs or after. <see langword="null"/> where its caller chose none, and
    /// what its log says of its tests is then untold.
    /// </summary>
    public IReadOnlyList<IResultParser>? Reads { get; init; }

    /// <summary>
    /// Which of its leg's tests the phase runs, and the result files it leaves, for whoever counts them from the record of
    /// the phase; <see langword="null"/> where it runs none as the leg's.
    /// </summary>
    public PhaseTests? Tests { get; init; }

    /// <summary>Directories put around the PATH the command runs with, and looks its program up on: raised ahead of it, or appended.</summary>
    public ProgramDirectories ProgramDirectories { get; init; } = ProgramDirectories.None;

    /// <summary>
    /// Whether what the command writes to its console's encoding is UTF-8, as its output is read
    /// (<see cref="ProcessRequest.Utf8Console"/>): for one whose output is read as data, whatever characters it holds. Any
    /// other command writes as it does wherever it is started.
    /// </summary>
    public bool Utf8Console { get; init; }

    /// <summary>
    /// The pattern proving the command ran, matched against each line of its output as it arrives, or
    /// <see langword="null"/> where the phase declares none. An empty or blank pattern matches anything,
    /// so it is refused rather than honoured.
    /// </summary>
    public string? SuccessPattern { get; init; }

    /// <summary>Seconds without output after which the phase is hung; zero disables the bound.</summary>
    public int StallSeconds { get; init; }

    /// <summary>
    /// Patterns whose every match is pulled out of each line of the command's output as it arrives, each written to the
    /// phase's timing record as it is found (<see cref="PhaseTimings"/>).
    /// </summary>
    public IReadOnlyList<string> TimingPatterns { get; init; } = [];

    /// <summary>
    /// Milliseconds wall-clock time may drift from monotonic time across the phase before it is
    /// recorded as having spanned a clock step; zero or less disables the check, since drift below a
    /// millisecond is ordinary and flagging it would mark every phase suspect.
    /// </summary>
    public int ClockStepToleranceMilliseconds { get; init; }

    /// <summary>
    /// Masks each line of the child's output before anything keeps or shows it, or <see langword="null"/>
    /// when the phase carries nothing to mask.
    /// </summary>
    /// <remarks>
    /// Applied here rather than by the caller afterwards, because for the verbose echo there is no
    /// afterwards: a line reaches the terminal as the child writes it, and masking only the finished
    /// log would leave the value in front of whoever asked to watch. The caller that supplied the
    /// secret is the only one that knows what to look for, so it supplies the mask too - and says where
    /// a line too long to keep whole may be cut, since a secret cut in two is masked in neither piece.
    /// </remarks>
    public ILineMask? Mask { get; init; }

    /// <summary>
    /// What is written to the child's standard input, which is then closed so the child sees its end;
    /// <see langword="null"/> gives it an input that ends at once, as a phase's child always had.
    /// </summary>
    public ChildInput? StandardInput { get; init; }

    /// <summary>
    /// Asks for the child's end while it runs, the phase then a stopped one with every line it wrote until then
    /// (<see cref="PhaseStop.Asked"/>) - where the caller's own stop gives the phase up, and gives no result.
    /// </summary>
    public CancellationToken EndAsked { get; init; }

    /// <summary>
    /// Invoked for each line of either stream once it is kept - masked, written to the log and read
    /// by the witness - for a reader that takes each line as one answer and keeps what it needs of
    /// them itself. Each stream's lines arrive in the order the child wrote them, but nothing orders
    /// one stream's against the other's: each stream is read on a thread of its own, and a line of
    /// one may arrive before, after or at the same time as a line of the other, so implementations
    /// must be thread safe.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Unless <see cref="WholeLines"/> is declared, a line longer than
    /// <see cref="ProcessRunner.LongestLine"/> characters arrives in pieces of at most that many,
    /// never held whole.
    /// </para>
    /// <para>
    /// A callback that throws is handed no more lines, and the phase goes on without it: every line
    /// is still logged, read by the witness and counted against the silence bound, and the log ends
    /// with its exit line. What the callback raised first is raised once the phase has ended.
    /// </para>
    /// </remarks>
    public Action<string>? OnLine { get; init; }

    /// <summary>
    /// Invoked, as <see cref="OnLine"/> is and in its place, for each line of the error output, by a reader that tells the
    /// two streams apart; <see langword="null"/> where <see cref="OnLine"/> is handed both.
    /// </summary>
    public Action<string>? OnErrorLine { get; init; }

    /// <summary>
    /// Whether what the child writes to stderr is kept apart as well, beside the log (<see cref="PhaseLogs.ErrorsOf"/>), for a
    /// reader of its output that tells the two streams apart (<see cref="PhaseOutput.Errors"/>): the log weaves them as their
    /// lines came, which is no order to trust of two pipes read apart.
    /// </summary>
    public bool ErrorsApart { get; init; }

    /// <summary>
    /// Wall-clock bound on the whole phase, or <see langword="null"/> for none. The silence bound
    /// (<see cref="StallSeconds"/>) is the one in force for a phase that declares none of its own:
    /// a wall-clock budget is a guess about workload size, and an honest run that exceeds it gets
    /// stopped - which is what a phase is allowed to ask for where the run is bounded outside, by
    /// what asked for it.
    /// </summary>
    public TimeSpan? Timeout { get; init; }

    /// <summary>
    /// Whether each line the child prints is handed on whole to <see cref="OnLine"/>, however long,
    /// rather than in pieces of at most <see cref="ProcessRunner.LongestLine"/> characters. For a
    /// reader that takes each line as one answer, where a line is one answer entire and a piece of
    /// one is not: the log keeps the line either way, and what is read of the output is read back
    /// from there.
    /// </summary>
    public bool WholeLines { get; init; }

    /// <summary>
    /// Whether what the phase starts is to outlive it and the process that ran it: a set-up's <c>up</c> line, whose
    /// services legs of other runs share and its <c>down</c> line ends. Every other phase is bound to the process that
    /// runs it (<see cref="ProcessRequest.Bound"/>): on Windows that process ending in any way ends what the phase started,
    /// and elsewhere as that property says.
    /// </summary>
    public bool LeftRunning { get; init; }

    /// <summary>
    /// Whether what the phase starts is contained (<see cref="ProcessRequest.Contained"/>): ended whole with it, at its own
    /// end as at a stop, what detached itself among it - a verb of this tool's <c>harness_read</c> runs for an agent. A phase that is not is ended by its
    /// process tree, as a leg's always is.
    /// </summary>
    public bool Contained { get; init; }

    /// <summary>
    /// Where a <see cref="Contained"/> phase's session is recorded while it runs, so a later run of the tool ends it where
    /// this process was killed and left it (<see cref="ProcessRequest.SessionRecord"/>); null where it is recorded nowhere.
    /// </summary>
    public IContainedSessionRecord? SessionRecord { get; init; }

    /// <summary>
    /// The operating system's isolation the phase runs inside (<see cref="ProcessRequest.Isolation"/>); null for the one
    /// its leg's work holds (<see cref="PhaseIsolation"/>), and none where that holds none or the phase is
    /// <see cref="LeftRunning"/>.
    /// </summary>
    public ProcessIsolation? Isolation { get; init; }

    /// <summary>
    /// Takes one of the machine's process slots for the phase's program (<see cref="DispatchClassName.Process"/>), asked as the
    /// phase is about to start and held for exactly its run: taken before anything of the phase is written, given back
    /// however the phase ends - its program's end, a start that failed, a stop - and its record told to the program in
    /// <see cref="LegAdmission.ProcessSlotVariable"/>, so a command of this tool it starts runs under it. A refusal is raised
    /// (<see cref="ProcessSlotRefusedException"/>), nothing started; <see langword="null"/>, or an answer of none, where the
    /// phase takes no slot.
    /// </summary>
    public Func<CancellationToken, Task<Admission?>>? ProcessSlot { get; init; }

    /// <summary>
    /// Told as the phase's program is about to be asked to start - its process slot held, where it takes one (given here, or
    /// <see langword="null"/>), its log open - and not before: what waits for a slot has not started, and what is told here
    /// may say so, or say how long it waited. Whatever it throws ends the phase there, nothing started, its slot given back
    /// as on every other way out. <see langword="null"/> where nothing is told.
    /// </summary>
    public Func<Admission?, CancellationToken, Task>? Starting { get; init; }

    /// <summary>
    /// Told what the phase says beside its log that could not be told - a line of its child's output echoed where verbose, a
    /// warning, what giving its process slot back says - and why, each in the order it was said, once the phase has ended
    /// however it ended: for work that goes on whatever telling a line raises, as the bringing down of a set-up does.
    /// <see langword="null"/> raises them together once the phase has ended, a place above the others, beside what ended it where something did. Either way
    /// no such line ends the phase part way: its child runs on, its log is kept whole, and its slot is given back. Given, it
    /// is told as well what the phase's own files could not hold - its log above all: its directory, its making, its header,
    /// a line of the child's or how it ended - once each file, with why, from the first that could not be written: the child
    /// runs all the same, and the phase's result is what its exit and its output say. <see langword="null"/> has such a
    /// failure be the phase's own, raised where it is met, for a phase nobody could read is no evidence.
    /// </summary>
    public Action<string, Exception>? Unsaid { get; init; }

    /// <summary>
    /// Told the phase's result as soon as it has one, before its process slot is given back and what could not be told is
    /// answered - either of which may raise in its place, where nothing takes what it says (<see cref="Unsaid"/>): for a
    /// caller that says how its program ended whatever was met after it. <see langword="null"/> where nothing is told.
    /// </summary>
    public Action<PhaseResult>? Ended { get; init; }
}

/// <summary>
/// Runs one phase of a leg and reports what it established.
/// </summary>
/// <remarks>
/// The rules here are the ones a green result stops meaning anything without: the exit code is read
/// from the process, a declared pattern must match the command's own output, a phase is bounded by
/// its silence rather than by a guess at how long it should take unless it declares a wall-clock
/// bound of its own, and every duration comes from the monotonic clock while the wall clock is
/// watched for the steps one host makes every few seconds.
/// <para>
/// The child's output goes to the phase's log and nowhere else whole. Each line is read once, as it
/// arrives - for the witness, the timing marks and the last lines - and what is kept of it is bounded
/// whatever the child prints; whatever reads more reads it back from the log (see
/// <see cref="PhaseOutput"/>). A consumer's test once printed two gigabytes of one traceback, and a
/// runner that kept every line as text died out of memory with most of the machine's free: no string
/// holds more than about a billion characters.
/// </para>
/// </remarks>
public sealed class PhaseRunner(
    IProcessRunner processRunner,
    IFileSystem fileSystem,
    IHarnessOutput output,
    TimeProvider? wallClock = null)
{
    /// <summary>
    /// How each line of a log ends: this machine's own line ending, as it always has. Spelled once, for the runner that
    /// writes a log and for <see cref="PhaseOutput"/>, which reads it back.
    /// </summary>
    internal static readonly string LogLineEnding = Environment.NewLine;

    /// <summary>Written without a byte order mark, so a regex reading the log sees the first line.</summary>
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    private readonly IProcessRunner _processRunner = processRunner;

    /// <summary>What runs each phase's program, for a question of a program that is no phase.</summary>
    internal IProcessRunner Processes => _processRunner;
    private readonly IFileSystem _fileSystem = fileSystem;
    private readonly IHarnessOutput _output = output;

    /// <summary>
    /// The wall clock, read as a phase starts and ends so a step in it can be told from the phase's
    /// own duration: the system's, unless a test needs one that steps. Its timestamps are the monotonic
    /// clock's, which each write to a phase's log is stamped with (<see cref="PhaseClock"/>).
    /// </summary>
    private readonly TimeProvider _wallClock = wallClock ?? TimeProvider.System;

    /// <summary>
    /// What a phase's silence and its own length are counted by, and its stall bound's looks wait on: the system's
    /// monotonic clock, unless a test needs one it moves itself.
    /// </summary>
    internal TimeProvider Monotonic { get; init; } = TimeProvider.System;

    /// <summary>
    /// The variables a phase started with <paramref name="environment"/> has, all of them: what the process runner gives
    /// every program it starts beneath it (<see cref="IProcessRunner.Sees"/>).
    /// </summary>
    /// <param name="environment">What the phase is started with; a variable without a value is one it is started without.</param>
    public IReadOnlyDictionary<string, string?> Sees(IReadOnlyDictionary<string, string?> environment) => _processRunner.Sees(environment);

    /// <summary>Runs <paramref name="request"/> to completion, or until it stalls.</summary>
    /// <param name="request">The phase.</param>
    /// <param name="cancellationToken">Stops the child and its descendants.</param>
    /// <exception cref="HarnessException">
    /// The success pattern is empty, or a declared pattern is not a regular expression. Refused
    /// rather than treated as "no pattern": a phase whose witness cannot be evaluated would pass on
    /// its exit code alone, which is exactly what the witness exists to stop.
    /// </exception>
    /// <exception cref="OperationCanceledException">The caller cancelled; the child tree was stopped.</exception>
    /// <exception cref="ProcessSlotRefusedException">The phase's process slot was not given it; nothing was started or written.</exception>
    public async Task<PhaseResult> RunAsync(PhaseRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var patterns = Patterns(request.Leg, request.Phase, request.SuccessPattern, request.TimingPatterns);

        // The phase's process slot, where it takes one: before anything of it is written, so a phase its machine does not let
        // start leaves no log, and given back on every way out of here.
        var slot = request.ProcessSlot is { } take ? await take(cancellationToken).ConfigureAwait(false) : null;
        var said = new LinesSaid(request);

        // What ended the phase, where something did: what a line of it that could not be told raised is raised beside it.
        Exception? ending = null;

        // Who is told of it beside its log, while the work it is part of holds one; and whether it was told that it began.
        var watch = PhaseWatch.Current;
        var watched = false;

        try
        {
            var result = await RunAsync(
                    request,
                    patterns,
                    slot,
                    said,
                    (logged, stamped, from) =>
                    {
                        watched = watch is not null;
                        watch?.Began(request, logged, stamped, from);
                    },
                    cancellationToken)
                .ConfigureAwait(false);

            watched = false;
            watch?.Ended(request, result.Stopped == PhaseStop.None ? result.ExitCode : null, result.Stopped, result.Duration);

            request.Ended?.Invoke(result);
            return result;
        }
        catch (Exception ex)
        {
            ending = ex;

            if (watched)
            {
                watch!.Cut(request);
            }

            throw;
        }
        finally
        {
            if (slot is not null)
            {
                said.Say(() => "what giving its process slot back said", slot.Dispose, slot: true);
            }

            said.Ended(ending);
        }
    }

    /// <summary>
    /// Runs <paramref name="request"/> as <see cref="RunAsync(PhaseRequest, CancellationToken)"/> does, by its compiled
    /// <paramref name="patterns"/>, <paramref name="slot"/> held: each line it says beside its log told through
    /// <paramref name="said"/>, which raises none of them while it runs; <paramref name="began"/> is told once its log is open,
    /// its header written, whether that log and its stamp record took what they were given, and where in the log the child's lines begin.
    /// </summary>
    private async Task<PhaseResult> RunAsync(
        PhaseRequest request,
        (Regex? Success, IReadOnlyList<(string Pattern, Regex Regex)> Timings) patterns,
        Admission? slot,
        LinesSaid said,
        Action<bool, bool, long> began,
        CancellationToken cancellationToken)
    {
        var (success, timings) = patterns;

        if (slot?.Refusal is { } refusal)
        {
            throw new ProcessSlotRefusedException(request.Leg, request.Phase, refusal);
        }

        // Its files, each made and written through one hand (KeptFile): its log; what the child writes to stderr, kept apart
        // beside the log where the phase asks, as the log is kept and closed by the same exit line, for the log weaves the two
        // streams in an order two pipes read apart give no ground to trust; and its timing record.
        using var log = new KeptFile(request, "its log", request.LogFile, said);

        string Printed() => $"what '{request.Phase}' printed";

        log.Open(
            Printed,
            () =>
            {
                var directory = Path.GetDirectoryName(Path.GetFullPath(request.LogFile));

                if (!string.IsNullOrEmpty(directory))
                {
                    _fileSystem.CreateDirectory(directory);
                }

                return _fileSystem.OpenToWrite(request.LogFile);
            });

        var errorsFile = request.ErrorsApart ? PhaseLogs.ErrorsOf(request.LogFile) : null;
        using var errorsApart = errorsFile is null ? null : new KeptFile(request, "the log of its error output", errorsFile, said);

        errorsApart?.Open(Printed, () => _fileSystem.OpenToWrite(errorsFile!));

        // When each write to the log was made, for whatever asks how long a line of it has stood. No evidence of the phase:
        // where it cannot be written the phase goes on and says so, and what reads it says the times untold.
        var clockFile = PhaseLogs.ClockOf(request.LogFile);
        using var stamps = new KeptFile(request, "its stamp record", clockFile, said, StampsUnwritten);

        string Stamped() => $"when '{request.Phase}' printed its lines";

        void StampsUnwritten(string what, Exception why) => Warn($"{request.Leg}: {what}: {ReportText.Sentence(why.Message)}");

        stamps.Open(Stamped, () => _fileSystem.OpenToWrite(clockFile));

        // Said under the gate, once the log took a write whole: one that ended the log's writing has no place in it to stamp.
        void Stamp()
        {
            if (log.Whole)
            {
                stamps.Write(Stamped, record => PhaseClock.Write(record.BaseStream, log.At, PhaseClock.Now(_wallClock)));
            }
        }

        var gate = new Lock();
        // Silence is the child's, so the clock is told when the child starts. Everything before that
        // — reading the request, opening the log, resolving the program, a machine under load taking
        // its time over any of it — is this tool's own, and counting it as the child being quiet is
        // how a slow launch reads as a hung command.
        var clock = new StallClock(Monotonic);

        // Every timing mark goes to the record beside the log as it is found, and nothing of them is held: a pattern that
        // matches every line of a flood costs the record its lines and the phase nothing.
        var timingRecord = timings.Count == 0 ? null : PhaseTimings.RecordOf(request.LogFile);
        using var marks = timingRecord is null ? null : new KeptFile(request, "its timing record", timingRecord, said);

        string Marked() => $"what the timing patterns of '{request.Phase}' matched";

        marks?.Open(Marked, () => _fileSystem.OpenToWrite(timingRecord!));

        var reading = new Reading(success, timings, marks is null ? null : mark => marks.Write(Marked, record => new JsonLineWriter(record.BaseStream).Write(mark)));
        var callback = new LineCallback(request.OnLine);
        var errorCallback = request.OnErrorLine is { } errors ? new LineCallback(errors) : callback;

        // Where the child's own lines begin: what is above is the header this run wrote, and a header
        // that echoes the command line contains the pattern whenever the command does.
        var start = WriteHeader(log, Printed, gate, request, _wallClock.GetUtcNow(), Stamp);

        began(log.Whole, stamps.Whole, start);

        // How far the phase is, for a person who watches the tool call it is of; none for any other phase.
        using var progress = PhaseProgress.Of(request);
        var progressCallback = new LineCallback(progress is null ? null : progress.Read);

        // How many lines it has printed: what names the one its echo could not tell, or its log does not hold.
        var printed = 0L;

        void Line(string raw, bool error)
        {
            long at;

            clock.Saw();

            // Redacted before the line reaches anything that keeps or shows it, not after. A phase
            // whose environment carries a secret can print it, and the log file, what is read of the
            // line and the verbose echo all read from here: masking only the finished log would leave
            // the value on the terminal of whoever asked for --verbose, which is the one place a reader
            // is certain to be looking. The witness and the timings are matched against the masked
            // line too, deliberately: a success pattern that only matches a password is a pattern
            // nobody should be able to write.
            var line = request.Mask is { } mask ? mask.Redact(raw) : raw;

            lock (gate)
            {
                at = ++printed;
                log.Write(From, writer => writer.WriteLine(line));
                Stamp();

                if (error)
                {
                    errorsApart?.Write(From, writer => writer.WriteLine(line));
                }

                // Read as it is kept, and now: a phase stopped for stalling, or one whose child printed
                // more than any string holds, has nothing else to be read from but its log.
                reading.Read(line);
                progressCallback.Hand(line);
            }

            // The line is kept, and this is where a reader that takes each line as one answer sees it:
            // masked, as the log holds it, and after it is kept. What the reader raises is kept for
            // the end of the phase, never let through to the runner, which would hand this handler -
            // the log, the witness and the silence clock with it - no more lines of the stream.
            (error ? errorCallback : callback).Hand(line);

            // Progress is one line per leg transition, not a stream of child output; the child's own
            // output is echoed only when it was asked for. Echoed, it says which leg and phase wrote
            // it: legs run at the same time, so without that the terminal carries several children's
            // output woven together with nothing to tell one from another. The log files keep the
            // line as the child wrote it — this prefix is for the terminal alone, so nothing that
            // reads a log has to know about it.
            if (_output.IsVerbose)
            {
                said.Echo(at, log, error, () => _output.Publish(new PhaseLine(request.Leg, request.Phase, line, error)));
            }

            string From() => string.Create(CultureInfo.InvariantCulture, $"what '{request.Phase}' printed from its line {at} on");
        }

        var processRequest = new ProcessRequest
        {
            FileName = request.FileName,
            Arguments = request.Arguments,
            WorkingDirectory = request.WorkingDirectory,
            Environment = slot?.Fact.Record is { } record ? LegAdmission.UnderSlot(request.Environment, record) : request.Environment,
            ProgramDirectories = request.ProgramDirectories,
            Utf8Console = request.Utf8Console,
            StandardInput = request.StandardInput,
            OnStarted = clock.Saw,
            OnOutputLine = line => Line(line, error: false),
            OnErrorLine = line => Line(line, error: true),

            // Taken line by line, and kept above as each line is read: the runner keeps the end of
            // each stream and nothing more, and hands on a line whole - or, where the phase's reader
            // takes each line as one answer entire, hands it on whole however long - never a line in
            // pieces save where a piece is all a line too long to keep can be.
            OutputKept = request.WholeLines ? StreamKept.TailOfWholeLines : StreamKept.Tail,
            ErrorKept = request.WholeLines ? StreamKept.TailOfWholeLines : StreamKept.Tail,
            CutLine = request.Mask is { } cutting ? cutting.Cut : null,

            // A line past the longest string .NET makes is read in pieces, and said: never matched in pieces unseen.
            OnLineInPieces = () => Warn(string.Create(
                CultureInfo.InvariantCulture,
                $"{request.Leg}: a line of its output ran past the longest text .NET holds ({ProcessRunner.LongestLine:N0} characters), and was kept and matched in pieces")),

            // A wall-clock bound only where the phase declares one of its own; the stall bound below
            // is the one in force otherwise, for the reason the class remarks give.
            Timeout = request.Timeout,

            // On Windows ended with the process that runs it, however that process ends (ProcessRequest.Bound says how it
            // goes elsewhere): a dispatcher killed where it stood left its legs' test runners running for minutes, each
            // holding a heavy leg's room. A set-up's up command is left out: what it brings up is shared, and outlives the run
            // on purpose.
            Bound = !request.LeftRunning,
            Contained = request.Contained,
            SessionRecord = request.SessionRecord,

            // Its own where it names one; else the one its leg's work holds - but never for what is left running, which
            // outlives the isolation's own end of everything inside it.
            Isolation = request.Isolation ?? (request.LeftRunning ? null : PhaseIsolation.Current),
            Withheld = request.LeftRunning ? [] : PhaseIsolation.Withheld,
        };

        // Its program is about to start, its slot held: told now, and never while it waited.
        if (request.Starting is { } starting)
        {
            await starting(slot, cancellationToken).ConfigureAwait(false);
        }

        var startedUtc = _wallClock.GetUtcNow();

        // What the child's end could not reach or end - a contained child's container, a process of its tree that refuses
        // its end at a stop - is said as the run is read, for it may still run: from its result, and from the stop its
        // caller's own (an interrupt, a stop of the run, the engine's end) throws in place of one, which then goes on.
        var (result, stopped) = await RunBoundedAsync(
                processRequest,
                request.StallSeconds,
                clock,
                request.Leg,
                Warn,
                request.EndAsked,
                cancellationToken)
            .ConfigureAwait(false);

        var wall = _wallClock.GetUtcNow() - startedUtc;

        // Every character the child wrote is in the log; what a process it left running - a server its build started,
        // kept for the next phase - writes from now on is that process's own, and is not read. Said, so a log that ends
        // where the child's output did is never taken for all that process went on to write.
        if (result.OutputHeld is { } held)
        {
            Warn($"{request.Leg}: {held}");
        }

        // Both readings cover the same window, so what they disagree by is the clock's own movement:
        // a step forward, a step back, or a host that slept in the middle of the phase.
        var drift = ClockStep.Drift(wall, clock.Elapsed);
        var stepped = ClockStep.IsPast(drift, request.ClockStepToleranceMilliseconds);

        long end;
        long? errorsEnd;

        // What closes the child's own lines in the log, which the log is held to wherever they are read back: it says
        // how the phase ended and, to the tick, how long it ran, so a log another phase wrote since does not hold it.
        var exit = PhaseExitLine.Of(result.TimedOut ? null : result.ExitCode, clock.Elapsed);

        lock (gate)
        {
            // Where the child's own lines end: what follows is the exit line this run writes - in what it wrote to stderr
            // kept apart, too.
            end = log.At;
            log.Write(Ended, writer => writer.WriteLine(exit));
            Stamp();
            errorsEnd = errorsApart?.At;
            errorsApart?.Write(Ended, writer => writer.WriteLine(exit));

            // Every mark found is in the record, for whatever reads them back.
            marks?.Write(Marked, record => record.BaseStream.Flush());
        }

        string Ended() => $"how '{request.Phase}' ended";

        // Now that the log is whole, its exit line included: a reader's failure is its own, and the
        // record of the phase it was reading is kept all the same.
        callback.RaiseFailure();
        errorCallback.RaiseFailure();
        progressCallback.RaiseFailure();

        return new PhaseResult(
            Leg: request.Leg,
            Phase: request.Phase,
            ExitCode: result.ExitCode,
            Stopped: stopped,
            StallSeconds: request.StallSeconds,
            Witnessed: success is null ? null : reading.Witnessed(request.SuccessPattern!),
            Duration: result.Duration,
            ClockDrift: drift,
            ClockStepped: stepped,
            Timings: timingRecord is null ? PhaseTimings.None : PhaseTimings.InRecord(_fileSystem, timingRecord, [.. timings.Select(timing => timing.Pattern)], reading.Marks),
            LogFile: request.LogFile,

            // The child's lines as the log keeps them, already masked: read back from there by whatever
            // needs more of them than was read above, never held as text. A redaction every reader of
            // the output had to remember is one a new reader would not.
            Output: PhaseOutput.InLog(
                _fileSystem,
                request.LogFile,
                start,
                end,
                Utf8NoBom.GetBytes(exit + LogLineEnding),
                errorsFile is null ? null : PhaseOutput.InLog(_fileSystem, errorsFile, 0, errorsEnd!.Value, Utf8NoBom.GetBytes(exit + LogLineEnding))))
        {
            Inside = (request.Isolation ?? (request.LeftRunning ? null : PhaseIsolation.Current))?.Mechanism,

            // In the order the lines came, masked as each came, whichever stream carried each.
            LastLines = reading.LastLines,
            LastLinesEnd = reading.LastLinesEnd,
            Uncontained = result.Uncontained,
            Unended = result.Unended,
            WorkingDirectory = request.WorkingDirectory,
        };

        void Warn(string line) => said.Say(() => $"'{line}'", () => _output.Warn(request.Phase, line));
    }

    /// <summary>
    /// Runs the child, stopping it when it goes <paramref name="stallSeconds"/> without a line on
    /// either stream, and says which bound stopped it, if one did. The bound is enforced through a
    /// source of this method's own, so a hung phase and a run the operator interrupted stay
    /// distinguishable: the first comes back as a stopped phase to be reported, the second is raised
    /// and ends the leg.
    /// </summary>
    /// <remarks>
    /// Which bound stopped the child is read from the bounds themselves, never from how the runner
    /// reported the stop: the silence bound where this method's own source fired - it fires only once
    /// the child has been quiet that long - and otherwise the wall-clock bound the request carries,
    /// which is the only other bound that stops a child the caller did not give up on. Where both pass
    /// in one moment the silence bound is named, and that is true too. What the child's end could not reach or end is
    /// said through <paramref name="say"/>, under <paramref name="leg"/>, as each run is read (<see cref="UnreachedSaying"/>)
    /// - at the phase's end, at either bound, at the end it was asked for, at the caller's stop - once.
    /// </remarks>
    private async Task<(ProcessResult Result, PhaseStop Stopped)> RunBoundedAsync(
        ProcessRequest request,
        int stallSeconds,
        StallClock clock,
        string leg,
        Action<string> say,
        CancellationToken asked,
        CancellationToken cancellationToken)
    {
        if (stallSeconds <= 0 && !asked.CanBeCanceled)
        {
            var unbounded = await _processRunner.RunAsync(request, cancellationToken).SayingUnreached(leg, say).ConfigureAwait(false);

            return (unbounded, unbounded.TimedOut ? PhaseStop.WallClock : PhaseStop.None);
        }

        using var stall = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        using var ending = CancellationTokenSource.CreateLinkedTokenSource(stall.Token, asked);
        using var finished = new CancellationTokenSource();
        var bound = TimeSpan.FromSeconds(stallSeconds);
        var watching = stallSeconds <= 0 ? Task.CompletedTask : WatchAsync(clock, bound, stall, finished.Token);

        try
        {
            var result = await _processRunner.RunAsync(request, ending.Token).SayingUnreached(leg, say).ConfigureAwait(false);

            return (
                result,
                !result.TimedOut ? PhaseStop.None
                : stall.IsCancellationRequested ? PhaseStop.Silence
                : asked.IsCancellationRequested ? PhaseStop.Asked
                : PhaseStop.WallClock);
        }
        catch (Exception ex) when (ending.IsCancellationRequested && !cancellationToken.IsCancellationRequested && KnownCauses.StoppedWithoutDefect(ex))
        {
            // The bound fired, and the runner stopped the child and its descendants. The exit code
            // is meaningless, which is what a stopped phase reports; the lines the child wrote
            // before it went quiet were kept as they arrived, and what the stop could not reach or end,
            // said as the run was read, is kept in the phase's result. What a line handler raised beside the stop - the
            // runner says it after the stop of a run its caller stopped - is this phase's own failure, never the caller's
            // stop: raised alone, as it is where the bound never fired. A defect beside the bound's stop is no stop here
            // (KnownCauses.StoppedWithoutDefect): raised as it came, the defect it is, the stop said beside it.
            if (KnownCauses.KeptBeside(ex) is not null)
            {
                var met = KnownCauses.EachKept(ex).Skip(1).ToList();

                ExceptionDispatchInfo.Throw(met.Count == 1 ? met[0] : KnownCauses.Together(met));
            }

            var stop = KnownCauses.FirstEnd(ex) as ProcessStoppedException;

            return (
                new ProcessResult(-1, string.Empty, string.Empty, clock.Elapsed, TimedOut: true) { Uncontained = stop?.Uncontained, Unended = stop?.Unended ?? [] },
                stall.IsCancellationRequested ? PhaseStop.Silence : PhaseStop.Asked);
        }
        finally
        {
            await finished.CancelAsync().ConfigureAwait(false);
            await watching.ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Watches the silence - from the launch, a start counting as silence - and cancels <paramref name="stall"/> when it
    /// passes <paramref name="bound"/>, the user's own stall bound. The poll
    /// is a quarter of the bound so the phase is stopped near the moment it is due, and never more
    /// often than every 50 milliseconds, which would cost more than it measures.
    /// </summary>
    private async Task WatchAsync(StallClock clock, TimeSpan bound, CancellationTokenSource stall, CancellationToken finished)
    {
        var poll = TimeSpan.FromMilliseconds(Math.Clamp(bound.TotalMilliseconds / 4, 50, 1000));

        try
        {
            while (!finished.IsCancellationRequested)
            {
                await Task.Delay(poll, Monotonic, finished).ConfigureAwait(false);

                if (clock.Overdue(bound))
                {
                    await stall.CancelAsync().ConfigureAwait(false);
                    return;
                }
            }
        }
        catch (OperationCanceledException) when (finished.IsCancellationRequested)
        {
            // The phase finished, so there is nothing left to bound.
        }
    }

    /// <summary>Writes the log's header, stamped by <paramref name="stamp"/>, and says where in the log the line after it begins; what the log then does not hold is what <paramref name="printed"/> names.</summary>
    private static long WriteHeader(KeptFile log, Func<string> printed, Lock gate, PhaseRequest request, DateTimeOffset started, Action stamp)
    {
        // Written for whoever reads the log, and deliberately never matched against: this is the
        // text a success pattern would otherwise witness itself in.
        lock (gate)
        {
            log.Write(
                printed,
                writer =>
                {
                    writer.WriteLine($"# leg {request.Leg}, phase {request.Phase}");
                    writer.WriteLine($"# command {request.FileName} {string.Join(' ', request.Arguments)}");
                    writer.WriteLine($"# started {started:u}");
                });
            stamp();

            return log.At;
        }
    }

    /// <summary>
    /// The success pattern and the timing patterns a phase is read by, compiled, or refused where one cannot
    /// be: what starting a phase refuses before anything of it starts, for a caller to refuse as well before
    /// the work the phase would follow.
    /// </summary>
    /// <param name="leg">The leg the phase belongs to, named in a refusal.</param>
    /// <param name="phase">The phase, named in a refusal.</param>
    /// <param name="successPattern">The success pattern, or <see langword="null"/> where the phase declares none.</param>
    /// <param name="timingPatterns">The timing patterns.</param>
    /// <exception cref="HarnessException">The success pattern is empty, or a pattern is not a regular expression.</exception>
    internal static (Regex? Success, IReadOnlyList<(string Pattern, Regex Regex)> Timings) Patterns(
        string leg,
        string phase,
        string? successPattern,
        IReadOnlyList<string> timingPatterns)
    {
        ArgumentNullException.ThrowIfNull(timingPatterns);

        if (successPattern is not null && string.IsNullOrWhiteSpace(successPattern))
        {
            throw new HarnessException(
                HarnessExit.ConfigInvalid,
                $"Phase '{phase}' of leg '{leg}' declares an empty success pattern, which matches anything; "
                + "declare the line the command prints when it succeeds, or declare no pattern.");
        }

        return (
            successPattern is null ? null : Compile(successPattern, "a success pattern"),
            [.. timingPatterns.Select(pattern => (pattern, Compile(pattern, "a timing pattern")))]);
    }

    private static Regex Compile(string pattern, string what)
    {
        // Multiline, so a pattern anchored with ^ or $ means the start or end of a line of output, which is how such a
        // pattern is written and what it is matched against; and linear, so no line of a phase's output, however long,
        // holds a match up - a construct the linear engine lacks is refused by name.
        return LinearRegex.TryCompile(pattern, RegexOptions.Multiline, out var regex, out var refusal)
            ? regex
            : throw new HarnessException(HarnessExit.ConfigInvalid, $"'{pattern}' is not {what}: {refusal}");
    }

    /// <summary>
    /// A file a phase writes as its child runs - its log, what the child wrote to stderr kept apart beside it, its timing
    /// record, its stamps - made and written through one hand (<see cref="Write"/>): the first of its writes that fails, its making among
    /// them, ends the writing of it. Where the phase's request takes what could not be told
    /// (<see cref="PhaseRequest.Unsaid"/>) what the file does not hold is kept for it, once, with why (<see cref="LinesSaid"/>),
    /// and the phase goes on as though the file held it; else the failure is raised where it is met, as the phase's own -
    /// save of a file that is no evidence of the phase, whose failure is told <paramref name="aside"/> and ends nothing.
    /// Used by one thread at a time: each write the child's lines make, under the phase's gate.
    /// </summary>
    /// <param name="request">The phase.</param>
    /// <param name="called">What the file is to the phase, as what it does not hold names it.</param>
    /// <param name="path">The file.</param>
    /// <param name="said">Keeps what it does not hold, where the request takes it.</param>
    /// <param name="aside">Told what it does not hold, and why, where the request does not take it; <see langword="null"/> where that is the phase's own failure.</param>
    private sealed class KeptFile(PhaseRequest request, string called, string path, LinesSaid said, Action<string, Exception>? aside = null) : IDisposable
    {
        private StreamWriter? _writer;
        private bool _ended;

        /// <summary>The file's name.</summary>
        public string Name { get; } = Path.GetFileName(path);

        /// <summary>Whether it holds everything it was given.</summary>
        public bool Whole => !_ended;

        /// <summary>
        /// Where its next write goes, 0 where it was never made: what reads one that is not whole back holds it to what closes
        /// the child's lines (<see cref="PhaseOutput.InLog"/>), which it does not hold, so it is said unread, never read short.
        /// </summary>
        public long At => _writer?.BaseStream.Position ?? 0;

        /// <summary>Makes it by <paramref name="open"/>; what it then does not hold, where that fails, is what <paramref name="what"/> names.</summary>
        public void Open(Func<string> what, Func<Stream> open)
            => Did(
                what,

                // Read as it grows, and flushed per line: a phase that hangs must have a readable log
                // while it is hanging, which is the only evidence of what it was doing.
                () => _writer = new StreamWriter(open(), Utf8NoBom)
                {
                    AutoFlush = true,
                    NewLine = LogLineEnding,
                });

        /// <summary>
        /// Writes it by <paramref name="write"/>; nothing is written to one whose writing ended. What it does not hold from a
        /// write that fails on is what <paramref name="what"/> names.
        /// </summary>
        public void Write(Func<string> what, Action<StreamWriter> write) => Did(what, () => write(_writer!));

        private void Did(Func<string> what, Action act)
        {
            if (_ended)
            {
                return;
            }

            // Ended until it is done, so whatever it raises, kept or let through, ends the writing of the file.
            _ended = true;

            string Unheld() => $"{what()}, which {called} '{Name}' does not hold";

            if (request.Unsaid is not null)
            {
                if (!said.Say(Unheld, act))
                {
                    return;
                }
            }
            else
            {
                try
                {
                    act();
                }
                catch (Exception ex) when (aside is not null && KnownCauses.FileFailure(ex))
                {
                    aside(Unheld(), ex);

                    return;
                }
            }

            _ended = false;
        }

        /// <summary>
        /// Closes it: one whose closing fails does not hold how its phase ended. One whose writing ended already is closed, and
        /// what its closing raises says nothing more than what ended its writing, which is said or raised: a stream that could
        /// not be written cannot be flushed as it closes either.
        /// </summary>
        public void Dispose()
        {
            if (_writer is not { } writer)
            {
                return;
            }

            if (!_ended)
            {
                Did(() => $"how '{request.Phase}' ended", writer.Dispose);

                return;
            }

            try
            {
                writer.Dispose();
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
            {
                // Said, or raised, by what ended its writing.
            }
        }
    }

    /// <summary>
    /// Tells each line a phase says beside its log - its child's output echoed, its warnings - raising none of them while the
    /// phase runs: one that cannot be told is kept with what it was by the one keeper of it (<see cref="UntoldLines"/>), and
    /// answered once the phase has ended (<see cref="Ended"/>). What one of the phase's files does not hold is kept so too,
    /// where its request takes what could not be told (<see cref="KeptFile"/>).
    /// </summary>
    /// <remarks>
    /// Let through, the echo's failure made the runner hand the phase no more lines of that stream, its log, its witness and
    /// its silence clock among what read none, as a line callback's did (<see cref="LineCallback"/>); and a warning's, said
    /// as the phase ends, kept the log from its exit line and the phase's result from its caller.
    /// </remarks>
    private sealed class LinesSaid(PhaseRequest request)
    {
        private readonly UntoldLines _untold = new();

        /// <summary>
        /// Says what <paramref name="said"/> names by <paramref name="say"/>, keeping what that raises - where
        /// <paramref name="slot"/>, as what giving the phase's process slot back met; whether it was said.
        /// </summary>
        public bool Say(Func<string> said, Action say, bool slot = false) => _untold.Say(said, say, slot);

        /// <summary>
        /// Echoes line <paramref name="at"/> of the child's output - of its error output where <paramref name="error"/> - by
        /// <paramref name="echo"/>, called from both streams' threads: one that cannot be ends that stream's echo
        /// (<see cref="Echoes"/>), each line of the output in <paramref name="log"/> whatever became of it - said so only of
        /// a log that held every one (<see cref="KeptFile.Whole"/>), as it stands once the phase has ended.
        /// </summary>
        public void Echo(long at, KeptFile log, bool error, Action echo)
            => _untold.Echo(
                error,
                () => string.Create(CultureInfo.InvariantCulture, $"line {at} of what '{request.Phase}' printed{(error ? " to its error output" : string.Empty)}, echoed no further{(log.Whole ? $", each line in its log '{log.Name}'" : string.Empty)}"),
                echo);

        /// <summary>
        /// Answers each line that could not be told, once the phase has ended: told its request's (<see cref="PhaseRequest.Unsaid"/>),
        /// where it takes them, else every one raised together beside <paramref name="ending"/> where that ended the phase, each
        /// place first and each carried with what it was (<see cref="UntoldLines.Met"/>), so none is said as another.
        /// </summary>
        public void Ended(Exception? ending)
        {
            if (request.Unsaid is { } told)
            {
                foreach (var (said, why) in _untold.Taken())
                {
                    told(said, why);
                }

                return;
            }

            if (_untold.Met(ending) is { } met)
            {
                ExceptionDispatchInfo.Throw(met);
            }
        }
    }

    /// <summary>
    /// Hands each kept line to a phase's line callback, and keeps what the callback raised: one that fails is handed no
    /// more lines, and the first thing it raised is raised once the phase has ended.
    /// </summary>
    /// <remarks>
    /// Caught here, inside the handler the process runner calls, because that handler is also what keeps the log, reads
    /// the witness and tells the silence clock the child spoke. Let through, a failure made the runner hand the handler
    /// no more lines of that stream: the log stopped where the callback did and never got its exit line, the witness
    /// read nothing more, and a child still talking was timed as silent.
    /// </remarks>
    /// <param name="onLine">The phase's line callback, or <see langword="null"/> where it declares none.</param>
    private sealed class LineCallback(Action<string>? onLine)
    {
        private ExceptionDispatchInfo? _failed;

        /// <summary>Hands <paramref name="line"/> on, unless the callback has already failed; called from both streams' threads.</summary>
        public void Hand(string line)
        {
            if (onLine is null || Volatile.Read(ref _failed) is not null)
            {
                return;
            }

            try
            {
                onLine(line);
            }
            catch (Exception ex)
            {
                // The first failure is the one raised: the two streams' threads may both fail, and the
                // later says nothing the first did not.
                Interlocked.CompareExchange(ref _failed, ExceptionDispatchInfo.Capture(ex), null);
            }
        }

        /// <summary>Raises what the callback raised first, where it raised anything.</summary>
        public void RaiseFailure() => Volatile.Read(ref _failed)?.Throw();
    }

    /// <summary>
    /// What a phase establishes from its child's output, read a line at a time as each line is kept: whether the success
    /// pattern matched, the timing marks - each written to the phase's timing record as it is found - and the last lines.
    /// Nothing else of the output is held, so what this holds is the same whatever the child prints.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Each line is read as the log keeps it, whatever ended it - a Windows program's carriage return otherwise stands
    /// between a line's text and the $ a pattern ends with, and the pattern never matches there - and as reading the log
    /// back reads it, so that what was read as the phase ran is what any later reader of its output finds: a line longer
    /// than <see cref="ProcessRunner.LongestLine"/> characters, which only masking a secret shorter than its mask can make,
    /// is read as its pieces.
    /// </para>
    /// <para>
    /// Every pattern is linear (<see cref="LinearRegex"/>), so each is decided against every line, however long: none is
    /// ever left unknown for the time a match took.
    /// </para>
    /// </remarks>
    /// <param name="success">The success pattern, or <see langword="null"/> where the phase declares none.</param>
    /// <param name="timings">The timing patterns.</param>
    /// <param name="record">Writes each timing mark to the record as it is found; <see langword="null"/> where the phase declares no timing pattern.</param>
    private sealed class Reading(Regex? success, IReadOnlyList<(string Pattern, Regex Regex)> timings, Action<PhaseTimings.Mark>? record)
    {
        private readonly LastLinesRing _last = new(PhaseResult.TailRoom);
        private bool _witnessed;

        /// <summary>How many timing marks were found, every pattern's together: a record that does not hold each is said unread (<see cref="PhaseTimings"/>), never read short.</summary>
        public long Marks { get; private set; }

        /// <summary>The last lines read, in the order they came.</summary>
        public IReadOnlyList<string> LastLines => _last.ToList();

        /// <summary>Which line of all it read the last of them is.</summary>
        public long LastLinesEnd => _last.Ends;

        /// <summary>Reads the next line the child printed, as the log keeps it.</summary>
        public void Read(string line)
        {
            foreach (var piece in LineSplitter.PiecesOf(line, ProcessRunner.LongestLineHandedOn))
            {
                Witness(piece);
                Time(piece);
                _last.Add(piece);
            }
        }

        /// <summary>Whether the success pattern matched a line.</summary>
        /// <param name="pattern">The pattern as declared.</param>
        public bool Witnessed(string pattern)
        {
            ArgumentNullException.ThrowIfNull(pattern);
            return _witnessed;
        }

        private void Witness(string line)
        {
            // Once matched, matched: a pattern is evidence the command ran the moment one line shows it.
            if (success is null || _witnessed)
            {
                return;
            }

            _witnessed = success.IsMatch(line);
        }

        private void Time(string line)
        {
            for (var index = 0; index < timings.Count; index++)
            {
                foreach (var match in timings[index].Regex.Matches(line).Cast<Match>())
                {
                    var value = match.Groups.Count > 1 && match.Groups[1].Success ? match.Groups[1].Value : match.Value;
                    record!(new PhaseTimings.Mark(index, match.Value, value));
                    Marks++;
                }
            }
        }
    }
}
