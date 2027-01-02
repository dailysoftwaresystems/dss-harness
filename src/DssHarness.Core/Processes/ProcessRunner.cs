using System.ComponentModel;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.IO.Pipes;
using System.Runtime.ExceptionServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using DssHarness.Core.Git;
using DssHarness.Core.Hosts;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Results;
using DssHarness.Core.Waiting;
using Microsoft.Win32.SafeHandles;

namespace DssHarness.Core.Processes;

/// <inheritdoc cref="IProcessRunner"/>
public sealed class ProcessRunner(IHostPlatform platform, IFilePermissions filePermissions, string? containThrough = null)
    : IProcessRunner
{
    /// <summary>
    /// ERROR_FILE_NOT_FOUND on Windows, and ENOENT on Linux and macOS (<see cref="UnixErrors.NoSuchEntry"/>, the one table's),
    /// which number it alike: the one number a start that found no program answers on all three.
    /// </summary>
    private const int ErrorFileNotFound = UnixErrors.NoSuchEntry;

    /// <summary>
    /// How often the end of what a child wrote is looked for once the child has ended and its output has not - each look
    /// ending the read that waits on it (<see cref="StreamCapture.Look"/>): a look's pace, never a bound.
    /// </summary>
    private static readonly TimeSpan DrainLook = TimeSpan.FromMilliseconds(20);

    /// <summary>
    /// The program that puts a child where it is contained: this tool, run as
    /// <c>contain-exec</c> - or a program a test gives in its place, standing in for the tool the
    /// way the test assembly stands in for the commands it drives.
    /// </summary>
    private readonly string? _containThrough = containThrough;

    /// <summary>The variables git reads a repository from, asked of it once a start beneath a worktrees root needs them (<see cref="SteeringGitAsync"/>).</summary>
    private GitLocalVariables? _gitVariables;

    /// <summary>ERROR_PATH_NOT_FOUND on Windows. On Linux and macOS the same number means something else.</summary>
    private const int WindowsErrorPathNotFound = 3;

    private const int ReadBufferSize = 4096;

    /// <summary>
    /// How many characters of a stream kept as a <see cref="StreamKept.Tail"/> the result's text holds: its end, which is
    /// where a program says what went wrong - an excerpt for the line that quotes it, as a list's room is, never all there
    /// is. The stream is had whole where the request names its log (<see cref="ProcessRequest.OutputLog"/>), every character
    /// written there as it arrives and the result naming it, so the excerpt is quoted by reference to the whole.
    /// </summary>
    public const int TailLength = 64 * 1024;

    /// <summary>
    /// The most characters a line of a stream kept as a <see cref="StreamKept.Tail"/> is handed on in: the longest string
    /// .NET makes - a fact of the runtime, no number of this tool's - so every line a program prints is handed on whole, a
    /// 30 MB line of JSON a test prints among them. One longer still, which no string can hold, arrives in pieces of this
    /// many, each a line of its own, and the request is told so (<see cref="ProcessRequest.OnLineInPieces"/>).
    /// </summary>
    public const int LongestLine = 0x3FFFFFDF;

    /// <summary>A smaller longest line set for what flows from a test, so its cuts are seen without a billion characters.</summary>
    private static readonly AsyncLocal<int?> LongestLineSet = new();

    /// <summary>
    /// The most characters a line is handed on in where this is asked: <see cref="LongestLine"/>, or the smaller one a test
    /// set for what flows from it (<see cref="LinesHandedOnIn"/>) - every reader of a child's lines and of a phase's log asks
    /// this one place.
    /// </summary>
    internal static int LongestLineHandedOn => LongestLineSet.Value ?? LongestLine;

    /// <summary>Hands lines on in pieces of at most <paramref name="longest"/> characters in what flows from here until disposed: a test's.</summary>
    /// <param name="longest">The most characters a line is handed on in.</param>
    internal static IDisposable LinesHandedOnIn(int longest)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(longest, 1);

        var before = LongestLineSet.Value;
        LongestLineSet.Value = longest;
        return new LongestLineRestored(before);
    }

    /// <summary>Puts back the longest line set before.</summary>
    private sealed class LongestLineRestored(int? before) : IDisposable
    {
        public void Dispose() => LongestLineSet.Value = before;
    }

    /// <summary>
    /// What a child's time limit and its own waits - what a stop ended going, its leftovers' ending, its output held - are
    /// measured and told by: the system's clock, or a test's.
    /// </summary>
    internal TimeProvider Clock { get; init; } = TimeProvider.System;

    /// <summary>
    /// How what a stop ends - and what a contained child's container ends at its own end - is ended and seen to have gone:
    /// the machine's own, or a test's standing in for a process whose end is slow.
    /// </summary>
    internal ProcessEnds Ends { get; init; } = ProcessEnds.Machine;

    /// <summary>
    /// Whether a child whose input takes no more is ended or in its exit: the system's own word of it, or a test's that hears
    /// when it is asked.
    /// </summary>
    internal Func<Process, bool> Going { get; init; } = ProcessGoing.IsGoing;

    /// <summary>What a child's output, then its error output, is read through: the stream the process gives, or a test's in its place, whose reads the system ends.</summary>
    internal Func<Stream, Stream> Reads { get; init; } = stream => stream;

    /// <summary>
    /// Where a child given no working directory starts - this process's own directory, which it inherits: the process's
    /// own reader, or a test's standing in for a directory removed under it.
    /// </summary>
    internal IProcessContext Context { get; init; } = new ProcessContext();

    /// <summary>
    /// How child output is decoded, and child input encoded, on every platform. Left unset,
    /// Windows decodes redirected output with the console code page while Linux and macOS use
    /// UTF-8, so a path such as <c>C:\Users\João</c> printed by git, which always writes UTF-8,
    /// would reach the harness garbled on Windows alone.
    /// </summary>
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    /// <summary>How many bytes of a child's output are read at a time: what .NET's own reader of a child's output reads.</summary>
    private const int OutputBuffer = 4096;

    private readonly IHostPlatform _platform = platform;
    private readonly IFilePermissions _filePermissions = filePermissions;

    /// <summary>
    /// What a contained child's session is read from on Linux and macOS: the machine's own, read through this runner where
    /// the system is asked through a program - or a table a test gives in its place.
    /// </summary>
    private IProcessTable? _processTable;

    /// <summary>
    /// Makes the job object a contained child on Windows is held in, by the name the runner gave it: the system's own - or
    /// a maker a test gives in its place, which learns the name only here and can arrange, before it asks the system,
    /// what makes the system refuse the job.
    /// </summary>
    private readonly Func<string, SafeWaitHandle> _makeJob = Containment.CreateJob;

    /// <summary>
    /// The job this runner's bound children are held in on Windows: the process's own, held for its whole life whichever
    /// runner made it - every operation is given a runner of its own, and a job held by each would be one more job and one
    /// more handle for every operation, closed, ending what its children left running, whenever that runner was
    /// collected - or one of a test's runner's own, made by its maker.
    /// </summary>
    private readonly LifetimeJob _lifetime = LifetimeJob.Process;

    /// <summary>The variable that names where the compiler's program-database server listens.</summary>
    internal const string ProgramDatabaseEndpoint = "_MSPDBSRV_ENDPOINT_";

    /// <summary>The variable that keeps the build engine from leaving nodes for a later build to reuse.</summary>
    internal const string NodeReuseOff = "MSBUILDDISABLENODEREUSE";

    /// <summary>
    /// A runner reading <paramref name="processTable"/> in place of the machine's own table, or making its jobs with
    /// <paramref name="makeJob"/>: a test's. Not the public constructor's, because the container builds this runner from
    /// that one, and the machine's table is itself built over this runner - a table asked of the container there would be
    /// a runner waiting on itself.
    /// </summary>
    /// <param name="platform">The system this runs on.</param>
    /// <param name="filePermissions">How the system says a file may be run.</param>
    /// <param name="containThrough">The tool that starts a contained child, as the public constructor takes it.</param>
    /// <param name="processTable">The table a contained child's session is read from; <see langword="null"/> for the machine's own.</param>
    /// <param name="makeJob">
    /// What makes a contained child's job on Windows, by its name, and the job this runner's bound children are held in -
    /// the runner's own, then, never the process's; <see langword="null"/> for the system's own, and the process's job.
    /// </param>
    internal ProcessRunner(
        IHostPlatform platform,
        IFilePermissions filePermissions,
        string? containThrough,
        IProcessTable? processTable,
        Func<string, SafeWaitHandle>? makeJob = null)
        : this(platform, filePermissions, containThrough)
    {
        _processTable = processTable;
        _makeJob = makeJob ?? Containment.CreateJob;
        _lifetime = makeJob is null ? LifetimeJob.Process : new LifetimeJob();
    }

    /// <summary>
    /// The variable a program is looked up on. Spelled once: on Windows the environment a child is
    /// given compares names without case, so this also finds the 'Path' Windows itself writes.
    /// </summary>
    internal const string PathVariable = "PATH";

    /// <summary>
    /// The variable Windows' OpenSSH tells a child of its own by which of the streams it hands over is what. A session of its server leaves it to every program
    /// started there, and the next ssh.exe takes it for its own: it reads its streams as what they are not, and never ends. So no child of this process is
    /// given it, whichever it is - git and the forge's tool start ssh themselves.
    /// </summary>
    internal const string HandedStreamsVariable = "c28fc6f98a2c44abbbd89d6a3037d0d9_POSIX_FD_STATE";

    public async Task<ProcessResult> RunAsync(
        ProcessRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        // A reader drops an encoding's own byte order mark from the start of what it reads, told to look
        // for none or not, so output read under such an encoding would lose bytes the caller counts.
        if (request.StandardOutputEncoding is { Preamble.Length: > 0 } marked)
        {
            throw new ArgumentException(
                $"A child's output is read under the encoding named byte for byte, and {marked.WebName} as named has a byte order mark of "
                + "its own, which a reader drops from the start: name it without one.",
                nameof(request));
        }

        // Output written on as bytes is read as no text: a handler, a log or an encoding named beside it would be handed
        // nothing, and its caller would read that as a child that said nothing.
        if (request.StandardOutputTo is not null && (request.OnOutputLine is not null || request.OutputLog is not null || request.StandardOutputEncoding is not null))
        {
            throw new ArgumentException(
                "A child's output written on as bytes is read as no text: no line handler, log or encoding is named beside it.",
                nameof(request));
        }

        // The system hands a program its name and its arguments cut at a NUL, so a child started with one would run
        // another command than the one asked - and decided, where a policy decides it.
        if (request.FileName.Contains('\0', StringComparison.Ordinal) || request.Arguments.Any(argument => argument.Contains('\0', StringComparison.Ordinal)))
        {
            throw new ArgumentException("A program or an argument holds a NUL, where the system would cut it: no child is started with one.", nameof(request));
        }

        // Checked before starting. On Linux and macOS a missing working directory fails with
        // the same error number as a missing executable, so it would otherwise be reported
        // as "git is not installed" when git is installed and it is the directory that is gone.
        // Raised as the program not starting, which it did not, so every reader names the cause:
        // a leg already running has failed, and a command ends as one whose program never ran.
        // One taken away between this look and the start is said so by the start's failure.
        if (!string.IsNullOrEmpty(request.WorkingDirectory) && !Directory.Exists(request.WorkingDirectory))
        {
            throw WorkingDirectoryGone(request.FileName, request.WorkingDirectory);
        }

        var over = request.AskedBeforeAStart ? null : GitCeilings.Over(string.IsNullOrEmpty(request.WorkingDirectory) ? ThisDirectory : () => request.WorkingDirectory);
        var steering = over is null ? [] : await SteeringGitAsync(cancellationToken).ConfigureAwait(false);

        if (over is { Sayable: false } unsayable && !request.MakesItsRepository && await GoesAboveAsync(request.WorkingDirectory, unsayable.Beneath, steering, cancellationToken).ConfigureAwait(false))
        {
            throw new HarnessException(HarnessExit.Refused, $"'{request.FileName}' was not started: {Repository.WorktreeStart.Said(request.WorkingDirectory ?? ThisDirectory()!, mainCheckoutRoot: null)}") { NoTreeOfItsOwn = true };
        }

        var startInfo = new ProcessStartInfo
        {
            WorkingDirectory = request.WorkingDirectory ?? string.Empty,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = OutputDecoding(request).Encoding,
            StandardErrorEncoding = AsDotNetReadsIt.Encoding,

            // Every child gets an input of its own, never this process's. A tool that reads its input would
            // otherwise consume what was meant for the harness. And on Windows a child that inherits an input
            // this process is reading at that moment can hang as it starts: the pending read holds the pipe,
            // and one of the first things a runtime such as git's does is ask that pipe what it is.
            RedirectStandardInput = true,
            StandardInputEncoding = Utf8NoBom,
            UseShellExecute = false,
            CreateNoWindow = true,
        };

        // What this process was handed goes first, and what the request gives on purpose stands.
        Give(startInfo.Environment, steering.Append(HandedStreamsVariable).Select(name => new KeyValuePair<string, string?>(name, null)));
        Give(startInfo.Environment, request.Withheld.Select(name => new KeyValuePair<string, string?>(name, null)));
        Give(startInfo.Environment, request.Environment);

        if (ChildrenTold.Current is { } told)
        {
            Give(startInfo.Environment, [new KeyValuePair<string, string?>(told.Key, told.Value)]);
        }

        // Of every program, not of git alone: a build, a test, a step or an agent's client runs git itself.
        if (over is { Sayable: true } ceiling)
        {
            GitCeilings.Give(startInfo.Environment, ceiling.Root);
        }

        if (request.InTree is { } tree && GitCeilings.AboveATree(tree) is { } above)
        {
            GitCeilings.Give(startInfo.Environment, above);
        }

        NodeCompiledCode.Give(startInfo.Environment, over is not null, request.WorkingDirectory);

        PutAround(startInfo.Environment, request.ProgramDirectories);

        // Looked up on the PATH the child is given, not on this process's own. The two used to differ
        // whenever a request changed PATH, and then the program started was one the child's own
        // lookups could not see: cmake resolved from one PATH and the ninja it starts from another.
        // An entry that is no whole path is read where the child starts: its working directory, or
        // this process's own, read only where such an entry is met.
        var resolved = ResolveProgram(
            request.FileName,
            startInfo.Environment.TryGetValue(PathVariable, out var effective) ? effective : null,
            string.IsNullOrEmpty(request.WorkingDirectory) ? ThisDirectory : () => request.WorkingDirectory);

        // A batch file is started through cmd.exe, which reads the line it is handed as its own - the file it starts found
        // first, however it is named. One whose own path no line carries as it is is said as a program that could not be
        // started, which it was not; one given an argument no line carries to it as it is would run or change another command
        // than the one asked, and is refused, naming the argument.
        if (OperatingSystem.IsWindows() && BatchFiles.Is(resolved))
        {
            if (BatchFiles.Unsaid([resolved]) is not null)
            {
                throw new ProgramStartException(
                    request.FileName,
                    $"'{request.FileName}' could not be started: it is the batch file '{resolved}', whose path holds {BatchFiles.UnsaidSaid}, "
                    + "which no line cmd.exe is handed carries as it is: move it where its path holds none.");
            }

            if (BatchFiles.Unsaid(request.Arguments) is { } unsaid)
            {
                throw new HarnessException(
                    HarnessExit.Refused,
                    $"'{request.FileName}' is the batch file '{resolved}', which cmd.exe starts, reading the line it is handed as its own, and "
                    + $"the argument '{unsaid}' holds {BatchFiles.UnsaidSaid}, which no line carries to it as it is: no batch file is started with one.");
            }
        }

        var windows = _platform.Current == PlatformId.Windows;

        // What an operation under a process scope starts - a run's machine step's legs - is apart from the terminal, and a
        // bound child of it recorded while it runs, as the scope says. A contained child has a session of its own already.
        var scoped = request.Contained ? null : ProcessScope.Current;
        var counted = ChildrenTake.Current;
        var apart = request.ApartFromTerminal || scoped is not null;

        // Through this tool's own step where a container is asked for: every contained child, on Windows
        // a bound one, and on Linux and macOS a child apart from the terminal, or one that ignores what is typed there. On Windows a child apart
        // from the terminal starts as any other: started with no window, it has a console of its own,
        // which an interruption typed at this process's console never reaches. On Linux and macOS a
        // bound child under no scope starts as any other: nothing there ends a child with the process
        // that started it. An isolated child always does, contained or not: the step becomes the mechanism in
        // its place, so the child never runs outside it for an instant. On Windows a child whose output is to be UTF-8 does
        // too: the step shares the child's console, and makes it so before the child starts.
        var bound = request.Bound && !request.Contained && windows;
        var utf8 = request.Utf8Console && windows;
        var ignoring = request.IgnoresInterruption && !windows && !request.Contained && !apart && request.Isolation is null;
        var throughStep = request.Contained || (apart && !windows) || ignoring || bound || utf8 || request.Isolation is not null;
        var self = throughStep ? Self() : default;

        // A child that leads a group of the step's making, on Linux and macOS: stopped by its group as well as its tree,
        // and its record kept while anything is left in the group.
        var grouped = apart && !windows && !request.Contained;

        if (throughStep && !File.Exists(resolved) && !Directory.Exists(resolved))
        {
            // Looked for before the step is started for it, as a start would look for it: what the
            // step starts first is this tool, which is there. Anything that is there, and still
            // cannot be started, the step says why of.
            throw StartFailure(request.FileName, resolved, new Win32Exception(ErrorFileNotFound), request.WorkingDirectory);
        }

        var given = request.Isolation?.Mechanism.ArgumentsOf(resolved, request.Arguments) ?? request.Arguments;

        // What isolates a child may give it a console of its own, which nothing outside can change: the step that makes it
        // UTF-8 stands inside, and starts the program there.
        (string Program, IReadOnlyList<string> Arguments) inside = utf8 && request.Isolation is not null
            ? (self.Program, [.. self.Leading, ContainExec.CommandName, ContainExec.Utf8Option, ContainExec.Separator, resolved, .. given])
            : (resolved, given);

        // An isolated child is started by the mechanism the step becomes in its place, the program and its arguments handed
        // to it whole: the step's own placing stands as for any child it starts, and the program starts inside.
        var (startedProgram, startedArguments) = request.Isolation is { } isolation
            ? isolation.Command(inside.Program, inside.Arguments)
            : inside;

        // A session with no runtime directory - ssh with no session manager, a container - names none, and the child has one all the same.
        if (request.Isolation?.Mechanism.SessionPlace is { } session
            && (!startInfo.Environment.TryGetValue(Bubblewrap.RuntimeVariable, out var named) || string.IsNullOrEmpty(named)))
        {
            startInfo.Environment[Bubblewrap.RuntimeVariable] = session;
        }

        // The job a contained run on Windows is held in, kept for as long as the run: terminated as
        // the child ends, it ends whatever the child left behind, and closed by this process's own
        // end it ends the child with it.
        var jobName = request.Contained && windows ? JobName() : null;
        using var job = jobName is null ? null : MadeJob(jobName, request.FileName, resolved);

        // The job a bound child joins: the process's own, made at its first bound child and held for as long as the
        // process lives, never terminated and never closed by a child's end.
        var joined = jobName ?? (bound ? _lifetime.Name(name => MadeJob(name, request.FileName, resolved)) : null);

        if (joined is not null)
        {
            OwnServers(startInfo.Environment, joined);
        }

        // The channel the step says whether the program started on, listened on before the step can
        // reach it.
        (string Name, NamedPipeServerStream Status)? channel = throughStep ? OpenedStatus(windows, request.FileName, resolved) : null;
        var statusName = channel?.Name;
        using var status = channel?.Status;

        // The program the step created, on Windows, by a copy of the handle the step created it with, held for as long as
        // the run: a stop ends and waits for it by that, whatever its own security refuses another.
        using var program = new CreatedProgram();

        if (throughStep)
        {
            // Placed before it runs a line of its own, through this tool's own step: the container
            // is joined and the program started from inside it, so no child is ever outside for an
            // instant, which a child put in after its start would be.
            startInfo.FileName = self.Program;

            foreach (var argument in self.Leading)
            {
                startInfo.ArgumentList.Add(argument);
            }

            startInfo.ArgumentList.Add(ContainExec.CommandName);

            if (joined is not null)
            {
                startInfo.ArgumentList.Add(ContainExec.JobOption);
                startInfo.ArgumentList.Add(joined);
            }

            // Counted beside it, where the operation counts what its children take: a job of its own, which ends nothing.
            if (windows && (bound || request.Contained) && counted?.Job() is { } counting)
            {
                startInfo.ArgumentList.Add(ContainExec.CountedOption);
                startInfo.ArgumentList.Add(counting);
            }

            if (ignoring)
            {
                startInfo.ArgumentList.Add(ContainExec.IgnoringOption);
            }
            else if (!request.Contained && !bound)
            {
                startInfo.ArgumentList.Add(ContainExec.GroupOption);
            }

            // The mechanism's own scope where the kernel has it, entered by the step before it becomes the mechanism.
            if (request.Isolation?.Mechanism.Scoped == true)
            {
                startInfo.ArgumentList.Add(ContainExec.ScopeOption);
            }

            if (utf8 && request.Isolation is null)
            {
                startInfo.ArgumentList.Add(ContainExec.Utf8Option);
            }

            // The step becomes the program on Linux and macOS, and .NET's own end never runs in it: it listens for no debugger,
            // which would leave files in the program's temporary folder, and hands the program what it was to have.
            if (!windows)
            {
                if (startInfo.Environment.TryGetValue(ContainExec.DiagnosticsVariable, out var diagnostics) && diagnostics is not null)
                {
                    startInfo.ArgumentList.Add(ContainExec.DiagnosticsOption);
                    startInfo.ArgumentList.Add(diagnostics);
                }

                startInfo.Environment[ContainExec.DiagnosticsVariable] = ContainExec.NoDiagnostics;
            }

            startInfo.ArgumentList.Add(ContainExec.StatusOption);
            startInfo.ArgumentList.Add(statusName!);
            startInfo.ArgumentList.Add(ContainExec.StarterOption);
            startInfo.ArgumentList.Add(Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture));
            startInfo.ArgumentList.Add(ContainExec.Separator);
            startInfo.ArgumentList.Add(startedProgram);

            foreach (var argument in startedArguments)
            {
                startInfo.ArgumentList.Add(argument);
            }
        }
        else if (OperatingSystem.IsWindows() && BatchFiles.Is(resolved))
        {
            // The system's own cmd.exe, given the line the one owner of it writes: left to the start, cmd would take a path
            // holding a '(' and a space apart, and read an argument's '&' as its own.
            startInfo.FileName = BatchFiles.Cmd;
            startInfo.Arguments = BatchFiles.Line(resolved, request.Arguments);
        }
        else
        {
            startInfo.FileName = resolved;

            foreach (var argument in request.Arguments)
            {
                startInfo.ArgumentList.Add(argument);
            }
        }

        // A caller that has given up already starts nothing. Started only to be stopped at once, a short program can
        // finish first - a set-up's down script did, on Linux - and be reported as having run after its time had passed.
        cancellationToken.ThrowIfCancellationRequested();

        using var process = new Process { StartInfo = startInfo, EnableRaisingEvents = true };
        var stopwatch = Stopwatch.StartNew();

        // The child's time limit, on the runner's clock - its timer the clock's - cancelled too as the caller gives up, as a
        // source linked to the caller's would be; a source cancelled lets go of its timer.
        using var timeoutSource = new CancellationTokenSource(Timeout.InfiniteTimeSpan, Clock);
        using var callerGaveUp = cancellationToken.Register(static source => ((CancellationTokenSource)source!).Cancel(), timeoutSource);
        using var reaching = CancellationTokenSource.CreateLinkedTokenSource(timeoutSource.Token);

        // Waited for before the step starts, so a step however quick to say how its start went is
        // heard saying it.
        var reached = status?.WaitForConnectionAsync(reaching.Token);

        try
        {
            await StartAsync(process, cancellationToken).ConfigureAwait(false);

            // Before the readers below, so nothing the child says can arrive ahead of the fact that
            // it started. A child started through the step has started once the step says so.
            if (status is null)
            {
                request.OnStarted?.Invoke();
            }
        }
        catch (Exception ex) when (ex is Win32Exception || KnownCauses.Stop(ex) || KnownCauses.FileFailure(ex))
        {
            await GivenUpAsync(reaching, reached).ConfigureAwait(false);

            if (ex is Win32Exception failed)
            {
                throw StartFailure(request.FileName, startInfo.FileName, failed, request.WorkingDirectory);
            }

            throw;
        }

        // On Linux and macOS what a child takes is what its tree does, read while it stands: counted by its id until it has ended.
        using var counts = windows ? null : counted?.Counts(process.Id);

        var limitFrom = Clock.GetTimestamp();
        var heldBefore = request.Held?.SoFar ?? TimeSpan.Zero;

        if (request.Timeout is { } budget)
        {
            timeoutSource.CancelAfter(budget);
        }

        // What is left of the child's time limit, at which what it left asked to end and still standing is made to: none
        // where it was given none.
        TimeSpan? Left() => request.Timeout is { } limit && Clock.GetElapsedTime(limitFrom) - ((request.Held?.SoFar ?? TimeSpan.Zero) - heldBefore) is var spent
            ? (limit > spent ? limit - spent : TimeSpan.Zero)
            : null;

        using var standsStill = request is { Timeout: not null, Held: { } standing } ? standing.Holds(timeoutSource, () => Left()!.Value) : null;

        var stopped = false;
        var placed = false;
        string? started = null;
        string? uncontained = null;
        IReadOnlyList<int> unendedIds = [];

        if (status is not null)
        {
            try
            {
                var heard = await HeardAsync(status, reached!, reaching, process.WaitForExitAsync(timeoutSource.Token), timeoutSource.Token).ConfigureAwait(false);

                if (heard is not { Placed: true, Failure: null })
                {
                    throw await NotStartedAsync(request.FileName, resolved, request.WorkingDirectory, heard, process).ConfigureAwait(false);
                }

                placed = true;
                started = heard.Started;

                // Copied out of the step while it stands, waiting on the program: a step that has gone holds no handle.
                if (windows && heard.Program is { } value)
                {
                    program.Handle = Containment.CopiedFrom(process.SafeHandle, value);
                }
            }
            catch (OperationCanceledException) when (timeoutSource.IsCancellationRequested)
            {
                stopped = true;
                (uncontained, unendedIds) = await StopAsync(request, resolved, grouped, job, process, Left(), program.Handle).ConfigureAwait(false);
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
            {
                // Nothing the step says can be read, so nothing it starts is run blind: it goes, with its tree - none of it
                // waited for, since its output is never read - and what of it could not be ended is said with it.
                string? unended;

                using (var ended = new EndedProcesses(Ends))
                {
                    EndTree(process, grouped: false, ended, program: null);
                    unended = Unended(process, ended);
                }

                throw new ProgramStartException(
                    request.FileName,
                    $"'{resolved}' could not be started: what contain-exec said of its start could not be read: {(unended is null ? ex.Message : ReportText.Apart(ex.Message, unended))}",
                    ex);
            }
        }

        var recorded = placed && !windows
            ? await RecordedAsync(request, request.SessionRecord ?? (request.Bound ? scoped?.Record() : null), grouped, resolved, started, job, process).ConfigureAwait(false)
            : null;

        // What the program's start raised above, once it was placed, is a file's failure and never a start with no room
        // (ProgramStartException.NoRoom): so whoever runs again what found none - a push - never runs one that ran.
        if (placed)
        {
            request.OnStarted?.Invoke();
        }

        // Both streams are read from the moment the child runs: a child that fills a pipe nobody is
        // reading blocks forever. Until the step has said the program started, nothing but the step
        // writes them, and it writes nothing there. Each read of either is kept and handed on under
        // the one gate the two share, so what one read of a stream returned is never parted by a line
        // of the other's.
        var streams = new Lock();
        var standardOutput = new StreamCapture(Reads(process.StandardOutput.BaseStream), OutputDecoding(request), streams, request.OnOutputLine, request.OutputKept, request.CutLine, request.OnLineInPieces, request.OutputLog, request.DropsUnendedLastLine, request.StandardOutputTo);
        var standardError = new StreamCapture(Reads(process.StandardError.BaseStream), AsDotNetReadsIt, streams, request.OnErrorLine, request.ErrorKept, request.CutLine, request.OnLineInPieces, request.ErrorLog, request.DropsUnendedLastLine);

        // Written while both output streams are being read, so a child that answers as it reads
        // can never block this on a full output pipe, nor this block it on a full input pipe.
        using var exited = new CancellationTokenSource();
        var standardInput = WriteInputAsync(
            process.StandardInput,
            request.StandardInput,
            close: !request.HoldStandardInputOpen,
            request.HoldStandardInputOpen ? request.StandardInputBeat : null,
            request.HoldStandardInputOpen ? request.StandardInputLines : null,
            () => Going(process),
            exited.Token);

        var unread = false;

        if (!stopped)
        {
            try
            {
                unread = !await EndsReadAsync(process.WaitForExitAsync(timeoutSource.Token), standardOutput.Reading, standardError.Reading).ConfigureAwait(false);
                stopped = unread;
            }
            catch (OperationCanceledException) when (timeoutSource.IsCancellationRequested)
            {
                stopped = true;
            }

            if (stopped)
            {
                // Whether for the budget, because the caller gave up or because nobody can read what it writes, the whole of
                // it goes: a descendant left running keeps the pipes, and whatever it was building, busy - and a
                // contained child is ended through its container, which reaches what detached itself
                // from its parent as surely as what did not.
                (uncontained, unendedIds) = await StopAsync(request, resolved, grouped, job, process, Left(), program.Handle).ConfigureAwait(false);
            }
        }

        if (stopped)
        {
            await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
        }
        else if (request.Contained)
        {
            // What a contained child starts is ended with it, at its own end as at a stop: a
            // leftover holding the output - a server started in the background, a build's node -
            // would otherwise keep the reading below from ever ending. Ended, it has gone before
            // the reading's end is looked for, so it is never taken for a process left running.
            uncontained = await EndContainerAsync(job, process, Left(), resolved).ConfigureAwait(false);
        }

        if (!stopped && grouped && request.Isolation?.Mechanism.EndsAfter is { } own)
        {
            await OwnEndedAsync(process.Id, own, Task.WhenAll(standardOutput.Reading, standardError.Reading), cancellationToken).ConfigureAwait(false);
        }

        // The child has ended, and a contained child's session with it, at its own end or at a stop: its record has nothing
        // left to name - save a group that still holds what the child left running at its own end, which lives on as a
        // bound child's leftovers do until the process that started it ends, and is ended by the sweep that follows. A
        // stop ended the group.
        if (recorded is not null && !(grouped && !stopped && Containment.GroupHolds(process.Id)))
        {
            Cleared(recorded);
        }

        // No beat is written to a child that has gone.
        await exited.CancelAsync().ConfigureAwait(false);

        // The process has exited, but what it wrote just before exiting can still be in the pipes: both streams are read
        // until every character the child wrote is - to their end, which comes as the child and all it left go, or, where
        // something it left running still holds them, until a look finds the pipe holding nothing with no read waiting on
        // it. What that process writes from then on is its own - a server its build started, kept for the next phase by
        // design - and is said not read; the child's own output is never cut at a number of seconds, nor a run held for as
        // long as such a process lives. Told every five minutes while a busy leftover keeps the pipe from ever going quiet,
        // and ended where the caller gives up.
        // A stopped child's rest is read whatever the caller does: the stop has been made, and what it said as it went is the
        // run's to keep. Whatever the stop, or a contained child's container, ended has gone by now, so what still holds a
        // pipe is only ever what the child left running - or what the stop, or the container, could not reach or end, which
        // the result says.
        string? held;

        try
        {
            held = await DrainedAsync(resolved, standardOutput, standardError, unreached: uncontained is not null, stopped ? CancellationToken.None : cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (unread && KnownCauses.FileFailure(ex))
        {
            // No result: what was read of its output is a part of it. What the stop could not reach or end is said with why. A
            // failure of the machine, which the same run again reads whole: the work is unmeasured, never poisoned.
            throw new ChildOutputUnreadException(resolved, ex, uncontained);
        }

        var capturedOutput = standardOutput.Taken();
        var capturedError = standardError.Taken();
        var beatLost = await standardInput.ConfigureAwait(false);

        if (request.HoldStandardInputOpen)
        {
            // Held open while the child ran, so that its end could tell the child this process had
            // gone; closed now that the child has exited.
            CloseQuietly(process.StandardInput);
        }

        // What a line handler raised, now that the child has gone and every line it wrote has been read.
        var handlersFailed = HandlerFailures(capturedOutput.Failed, capturedError.Failed);

        stopwatch.Stop();

        // A run its caller stopped is the stop first, whatever a handler met: the caller gave up, so the run ends as a stop
        // does, and what the handlers raised is said after it, raised together with it (KnownCauses.Together), never in
        // its place.
        if (stopped && cancellationToken.IsCancellationRequested)
        {
            // What the stop could not reach is carried by the stop: a caller that gave up is handed
            // no result to read it from.
            StopBeside(
                uncontained is null
                    ? new ProcessStoppedException(cancellationToken)
                    : new ProcessStoppedException(uncontained, cancellationToken) { Unended = unendedIds },
                handlersFailed);
        }

        if (!stopped && cancellationToken.IsCancellationRequested && held is null && !Task.WhenAll(standardOutput.Reading, standardError.Reading).IsCompleted)
        {
            // Given up while what the child left running still held its output: a caller that gave up is handed no result.
            StopBeside(new ProcessStoppedException(cancellationToken), handlersFailed);
        }

        RaiseHandlerFailures(handlersFailed);

        return new ProcessResult(
            ExitCode: stopped ? -1 : process.ExitCode,
            StandardOutput: capturedOutput.Text,
            StandardError: capturedError.Text,
            Duration: stopwatch.Elapsed,
            TimedOut: stopped)
        {
            BeatLost = beatLost,
            Uncontained = uncontained,
            Unended = unendedIds,
            ProcessId = process.Id,
            OutputLog = request.OutputLog,
            ErrorLog = request.ErrorLog,
            OutputHeld = held,
        };
    }

    /// <summary>
    /// Waits, once an isolated child has ended, while all that is left of its group is the mechanism's own process on its way out
    /// (<see cref="IIsolationMechanism.EndsAfter"/>), or until both streams ended: it holds the output a moment longer, and a look
    /// taken then would call it one the child left running. What the child did leave ends the wait at once, and is said.
    /// </summary>
    /// <param name="leader">The child, which led the group.</param>
    /// <param name="name">The name of the mechanism's process.</param>
    /// <param name="read">The end of both streams.</param>
    /// <param name="cancellationToken">Gives the wait up.</param>
    private static async Task OwnEndedAsync(int leader, string name, Task read, CancellationToken cancellationToken)
    {
        for (var pause = 1; !read.IsCompleted && !cancellationToken.IsCancellationRequested && Containment.HoldsOnly(leader, name); pause = Math.Min(2 * pause, 20))
        {
            await Task.WhenAny(read, Task.Delay(pause, CancellationToken.None)).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Waits for <paramref name="ended"/>, a child's end, with both of its streams being read: whether it came, or
    /// <see langword="false"/> as soon as either can be read no more - the system ended its read - for a child whose pipe
    /// nobody reads waits on it once it is full, and its end, waited for then, might never come.
    /// </summary>
    /// <param name="ended">The child's end, or the stop that ends the wait, raised as it came.</param>
    /// <param name="output">The reading of its output.</param>
    /// <param name="error">The reading of its error output.</param>
    private static async Task<bool> EndsReadAsync(Task ended, Task output, Task error)
    {
        List<Task> waited = [ended, output, error];

        while (true)
        {
            var first = await Task.WhenAny(waited).ConfigureAwait(false);

            if (first == ended)
            {
                await ended.ConfigureAwait(false);
                return true;
            }

            if (!first.IsCompletedSuccessfully)
            {
                return false;
            }

            // Read to its end, which a child closes whenever it likes: its own end is still waited for.
            waited.Remove(first);
        }
    }

    /// <summary>
    /// Waits, once the child has ended - and whatever its stop or its container's end ended has gone
    /// (<see cref="EndedProcesses"/>) - until every character it wrote has been read from both of its streams: to their
    /// end, or - where something it left running holds one - until a look at it finds its pipe holding nothing, no read
    /// waiting on it (<see cref="StreamCapture.Look"/>), which ends its reading there. A look settles at once, so a
    /// process still ending would be taken for one left running: nothing a stop ended is, by then.
    /// </summary>
    /// <param name="resolved">The program the child runs.</param>
    /// <param name="output">The child's output.</param>
    /// <param name="error">The child's error output.</param>
    /// <param name="unreached">
    /// Whether the stop, or the child's container, could not reach or end a process it was to (<see cref="ProcessResult.Uncontained"/>):
    /// what holds the output is then said to be that process or one the child left running - in the wait told every five
    /// minutes and in what is said once it is over alike - never the child's leftover alone.
    /// </param>
    /// <param name="cancellationToken">Gives the wait up.</param>
    /// <returns>
    /// What says a process the child left - or one its end could not reach or end - holds its output, where one does;
    /// <see langword="null"/> where both streams ended, or the caller gave up first.
    /// </returns>
    internal async Task<string?> DrainedAsync(string resolved, StreamCapture output, StreamCapture error, bool unreached, CancellationToken cancellationToken)
    {
        var ended = Task.WhenAll(output.Reading, error.Reading);

        // What holds the output, as the wait is told and as its end says it: never the child's leftover alone where its end
        // could not reach or end a process.
        var holding = unreached ? "a process its end could not reach or end, or one it left running" : "what it left running";

        if (!ended.IsCompleted)
        {
            var drained = await Waits.ForAsync(
                async stop =>
                {
                    while (!ended.IsCompleted)
                    {
                        // Each look ends the read a stream waits on, which reads on where its pipe holds anything or every
                        // writer has let it go, and ends where its pipe holds nothing while something the child left still
                        // holds it - one that cannot be asked is read to its end.
                        output.Look();
                        error.Look();

                        await Task.WhenAny(ended, Task.Delay(DrainLook, stop)).ConfigureAwait(false);
                        stop.ThrowIfCancellationRequested();
                    }

                    return true;
                },
                new WaitWatch($"the output of '{resolved}' to end, held open by {holding}", Waits.Told, null, Clock),
                cancellationToken).ConfigureAwait(false);

            if (drained.Kind != WaitEndKind.Done)
            {
                return null;
            }
        }

        await ended.ConfigureAwait(false);

        if (!output.HeldOpen && !error.HeldOpen)
        {
            return null;
        }

        var holder = unreached
            ? $"the output of '{resolved}' is held by {holding}"
            : $"'{resolved}' left a process running that holds its output";

        return $"{holder}: every character it wrote was read, and what that process writes from now on is its own, and is not read";
    }

    /// <summary>
    /// Stops a child as its request says: a contained one through its container - and any other,
    /// and a contained one whose container was asked for in the moment before it was joined, by its
    /// tree; a child that leads a group of its own, apart from the terminal on Linux and macOS, by its
    /// group as well, at once, which reaches what its tree handed on - and waits until every process
    /// the stop ended has gone, told every five minutes, so none of them is still holding the child's
    /// output when its end is looked for, and none is taken for a process the child left running. What it could not reach
    /// or end it says.
    /// </summary>
    /// <param name="request">The child's request, saying whether it was contained.</param>
    /// <param name="resolved">The program the child runs.</param>
    /// <param name="grouped">Whether the child leads a group of its own on Linux and macOS.</param>
    /// <param name="job">The job holding a contained child on Windows, or <see langword="null"/>.</param>
    /// <param name="process">The child.</param>
    /// <param name="bound">What is left of the child's time limit, at which what it left asked to end is made to; none where it has none.</param>
    /// <param name="program">
    /// The program the tool's own step created for the child, on Windows, by a copy of the handle it was created with;
    /// <see langword="null"/> where the child runs no such step, or the step had not said it yet.
    /// </param>
    /// <returns>
    /// What the container could not reach, and what of the child's tree the stop could not end; <see langword="null"/>
    /// where it reached and ended all it was to; with the id of each process of the tree that could not be ended.
    /// </returns>
    private async Task<(string? Unreached, IReadOnlyList<int> Unended)> StopAsync(ProcessRequest request, string resolved, bool grouped, SafeWaitHandle? job, Process process, TimeSpan? bound, SafeProcessHandle? program)
    {
        using var ended = new EndedProcesses(Ends);
        string? unreached = null;

        try
        {
            unreached = request.Contained ? await EndContainerAsync(job, process, bound, resolved).ConfigureAwait(false) : null;
        }
        finally
        {
            // The tree as well, whatever ending the container met: a stop that lands in the moment
            // before the child joined its container reaches nothing through the container, and the
            // child itself must still go, or the wait that follows would never end. Then the group,
            // for what the tree handed on: walked first, while the child stands, the tree still
            // reaches what moved to a group of its own - a test under timeout - which the child's end
            // would have handed on, out of the tree's reach.
            EndTree(process, grouped, ended, program);

            await ended.GoneAsync($"what the stop of '{resolved}' ended to go", Waits.Told, Clock).ConfigureAwait(false);
        }

        // Read once the wait is over, which looked at the tree again: what a look again passed over is the stop's too.
        var unended = Unended(process, ended);

        return (
            unreached is null ? unended : unended is null ? unreached : $"{unreached}, and {unended}",
            [.. ended.Refused.OfType<ProcessUnendedException>().Select(refusal => refusal.Id)]);
    }

    /// <summary>
    /// Ends <paramref name="process"/>'s tree, and the group it leads where <paramref name="grouped"/>, keeping what it
    /// ends in <paramref name="ended"/> (<see cref="Containment.EndTree"/>) - the child by a copy of the handle the runtime
    /// got as this process created it, and the program the tool's own step created for it by a copy of the handle the step
    /// created it with, each ended so whatever its own security refuses another, so the wait for it ends. A process of the
    /// tree running as another user, or one whose own security refuses another its end, is passed over, every other ended,
    /// and said in what <paramref name="ended"/> could not end (<see cref="EndedProcesses.Refused"/>), as every look again
    /// at the tree says what it passes over (<see cref="Unended"/>).
    /// </summary>
    /// <param name="process">The child.</param>
    /// <param name="grouped">Whether the child leads a group of its own on Linux and macOS.</param>
    /// <param name="ended">What keeps each process ended.</param>
    /// <param name="program">The program the tool's own step created for the child, on Windows; <see langword="null"/> where there is none to hand on.</param>
    private static void EndTree(Process process, bool grouped, EndedProcesses ended, SafeProcessHandle? program)
    {
        try
        {
            Containment.EndTree(process, grouped, ended, program is null ? [process.SafeHandle] : [process.SafeHandle, program]);
        }
        catch (AggregateException)
        {
            // Said in what the end could not end, with what every look again at the tree passes over.
        }
    }

    /// <summary>
    /// What of <paramref name="process"/>'s tree could not be ended, and why, as a stop says it: every refusal the walk met
    /// (<see cref="EndedProcesses.Refused"/>) - its first reading's and every look again's, read once the wait for what it
    /// ended is over - each said once; <see langword="null"/> where every process of it was ended.
    /// </summary>
    /// <param name="process">The child.</param>
    /// <param name="ended">What the stop ended, and could not.</param>
    private static string? Unended(Process process, EndedProcesses ended)
        => ended.Refused.Count == 0
            ? null
            : string.Create(
                System.Globalization.CultureInfo.InvariantCulture,
                $"not every process of the tree of pid {process.Id} could be ended: {string.Join("; ", ended.Refused.Select(failure => failure.Message.TrimEnd('.')))}");

    /// <summary>
    /// The program the tool's own step created for a child, on Windows: a copy of the handle the step created it with, held
    /// for as long as the child's run, and let go of with it.
    /// </summary>
    private sealed class CreatedProgram : IDisposable
    {
        /// <summary>The handle, once it was copied out of the step; <see langword="null"/> before, or where it could not be.</summary>
        public SafeProcessHandle? Handle { get; set; }

        /// <inheritdoc/>
        public void Dispose() => Handle?.Dispose();
    }

    /// <summary>
    /// Ends everything a contained child's container holds, and waits until it has gone, told every five minutes: on
    /// Windows the job, all at once, each member kept by a handle first; on Linux and macOS the session the child leads,
    /// asked to end, waited for while any of it stands - a zombie standing for none - told every five minutes - and made to at <paramref name="bound"/>,
    /// what is left of the child's time limit.
    /// </summary>
    /// <param name="job">The job holding the child on Windows, or <see langword="null"/> elsewhere.</param>
    /// <param name="process">The child, which leads its session on Linux and macOS under its own id.</param>
    /// <param name="bound">What is left of the child's time limit; none where it has none.</param>
    /// <param name="resolved">The program the child runs.</param>
    /// <returns>What could not be reached, or <see langword="null"/> where all the container holds was.</returns>
    private async Task<string?> EndContainerAsync(SafeWaitHandle? job, Process process, TimeSpan? bound, string resolved)
    {
        if (job is not null)
        {
            using var ended = new EndedProcesses(Ends);

            Containment.EndJob(job, ended);
            await ended.GoneAsync($"what the job of '{resolved}' held to go once ended", Waits.Told, Clock).ConfigureAwait(false);

            return null;
        }

        _processTable ??= ProcessTableFactory.Create(_platform, this);

        return (await Containment.EndSessionAsync(process.Id, _processTable.ReadAsync, bound, Waits.Told, Clock, Ends).ConfigureAwait(false)).Unreached;
    }

    /// <summary>
    /// Records a placed child's session or group, on Linux and macOS - where nothing ends either when the process that
    /// started it is killed - where its request or its operation's scope names a record, before the child is said to have
    /// started, so the next run of the tool over the same records ends what a killed one left: a contained child's session,
    /// and the group of a child apart from the terminal. A job ends with its last handle, so on Windows nothing is recorded,
    /// and this is never asked there.
    /// </summary>
    /// <param name="request">The child's request.</param>
    /// <param name="record">Its record: its request's, or its operation's scope's; <see langword="null"/> where it has none.</param>
    /// <param name="grouped">Whether the child leads a group of its own, apart from the terminal.</param>
    /// <param name="resolved">The program the child runs.</param>
    /// <param name="started">The child's start, as the step that placed it said it; <see langword="null"/> where it said none.</param>
    /// <param name="job">The job holding the child, or <see langword="null"/>.</param>
    /// <param name="process">The child, which leads its session or its group under its own id.</param>
    /// <returns>The record written, to be taken back once the child has ended; <see langword="null"/> where none was.</returns>
    /// <exception cref="ProgramStartException">
    /// The record could not be written: the child was ended, and never said to have started - what its stop could not end
    /// said with it. Anything else that kept the record from being written - a place the harness cannot look into, a defect -
    /// is raised as it came, once the child was ended; with what its stop could not end beside it, where that left any
    /// (<see cref="KnownCauses.BesideFailure"/>).
    /// </exception>
    private async Task<IContainedSessionRecord?> RecordedAsync(
        ProcessRequest request,
        IContainedSessionRecord? record,
        bool grouped,
        string resolved,
        string? started,
        SafeWaitHandle? job,
        Process process)
    {
        if (!(request.Contained || grouped) || record is null)
        {
            return null;
        }

        try
        {
            record.Placed(process.Id, started, resolved, group: grouped);
            return record;
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            var unended = await UnrecordedStoppedAsync().ConfigureAwait(false);

            throw new ProgramStartException(
                request.FileName,
                $"'{resolved}' could not be started: its {LeftSessions.Noun(grouped)} could not be recorded: {ex.Message.TrimEnd().TrimEnd('.')}{(unended is null ? string.Empty : $"; {unended}")}",
                ex);
        }
        catch (Exception ex)
        {
            // A place the harness cannot look into, or a defect: raised as it came, once the child is stopped - and beside
            // it, where the stop could not end all it was to, what that left running.
            if (await UnrecordedStoppedAsync().ConfigureAwait(false) is { } unended)
            {
                throw KnownCauses.BesideFailure(ex, new HarnessException(HarnessExit.FileFailed, ReportText.Sentence(unended)));
            }

            throw;
        }

        // A child no record names is one a killed tool would leave running unseen: it is not run, stopped as a stop stops
        // it, whatever kept the record from being written, and what the stop could not end is said with what did.
        async Task<string?> UnrecordedStoppedAsync()
        {
            var (unended, _) = await StopAsync(request, resolved, grouped, job, process, request.Timeout, program: null).ConfigureAwait(false);
            await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);

            return unended;
        }
    }

    /// <summary>
    /// Takes back the record of a child that has ended. One that cannot be taken back names a child that has ended, which
    /// the next sweep of the records removes without ending anything once this process has gone.
    /// </summary>
    /// <param name="record">The record written when the child was placed.</param>
    private static void Cleared(IContainedSessionRecord record)
    {
        try
        {
            record.Ended();
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            // Left for the sweep, as above.
        }
    }

    /// <summary>
    /// What the step said on its channel once it ended or closed it, or <see langword="null"/> where it
    /// ended having said nothing.
    /// </summary>
    /// <remarks>
    /// The channel closes as the step ends, or on Linux and macOS as the program is become; a step
    /// that ended before it reached the channel never closes it, so its end is watched for as well. The step says nothing
    /// until it is told its connection was taken (<see cref="ContainExec.Taken"/>), which it is only once the wait for it
    /// has ended here: so a step seen to end with its connection not taken said nothing - however late the system would
    /// have handed over a connection it made just before its end - and is given up at once, with no time allowed for a
    /// connection to come, and nothing it said lost to one that came late.
    /// </remarks>
    /// <param name="status">The channel.</param>
    /// <param name="reached">The wait for the step to reach the channel, begun before it started.</param>
    /// <param name="reaching">Gives that wait up.</param>
    /// <param name="ended">The step's end, raising the stop where that came first.</param>
    /// <param name="cancellationToken">Stops the waiting: the run's bound, or its caller giving up.</param>
    internal static async Task<ContainExec.StartHeard?> HeardAsync(
        NamedPipeServerStream status,
        Task reached,
        CancellationTokenSource reaching,
        Task ended,
        CancellationToken cancellationToken)
    {
        if (await Task.WhenAny(reached, ended).ConfigureAwait(false) == ended && !reached.IsCompleted)
        {
            // Raises the stop, where that is what ended the wait.
            await ended.ConfigureAwait(false);

            // Never told its connection was taken, the step said nothing.
            await GivenUpAsync(reaching, reached).ConfigureAwait(false);
            return null;
        }

        await reached.ConfigureAwait(false);

        try
        {
            await status.WriteAsync(new[] { ContainExec.Taken }, cancellationToken).ConfigureAwait(false);
            await status.FlushAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (IOException)
        {
            // The step went with its connection made and before it heard it taken: it said nothing, and its end says why.
            // That alone: a write the system aborted leaves a step that still waits to hear, so nothing of its end would
            // come to say why - it passes, and the step is ended by whoever started it.
            return null;
        }

        using var reader = new StreamReader(status, Utf8NoBom, detectEncodingFromByteOrderMarks: false, OutputBuffer, leaveOpen: true);

        return ContainExec.Heard(await reader.ReadToEndAsync(cancellationToken).ConfigureAwait(false));
    }

    /// <summary>Gives up the wait for the step to reach its channel, where there is one, and lets it end.</summary>
    private static async Task GivenUpAsync(CancellationTokenSource reaching, Task? reached)
    {
        if (reached is null)
        {
            return;
        }

        await reaching.CancelAsync().ConfigureAwait(false);

        try
        {
            await reached.ConfigureAwait(false);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex) || KnownCauses.Stop(ex) || ex is ObjectDisposedException)
        {
            // The wait for a connection that never came, given up.
        }
    }

    /// <summary>
    /// Why a program started through the step did not start, once the step has ended: what the step
    /// said failed, worded as a start that fails is, or the step's own end where it said nothing.
    /// </summary>
    /// <param name="requested">The program as the request names it.</param>
    /// <param name="resolved">The file the step was asked to start.</param>
    /// <param name="workingDirectory">The directory it was to start in; null or empty for this process's own.</param>
    /// <param name="heard">What the step said, or <see langword="null"/> where it reached no channel.</param>
    /// <param name="process">The step.</param>
    private async Task<ProgramStartException> NotStartedAsync(string requested, string resolved, string? workingDirectory, ContainExec.StartHeard? heard, Process process)
    {
        // The step ends once it has said what failed: waited for until it does, told every five minutes.
        await Waits.ForAsync(
            async _ =>
            {
                await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
                return true;
            },
            new WaitWatch($"contain-exec to end, which did not start '{resolved}'", Waits.Told, null, Clock),
            CancellationToken.None).ConfigureAwait(false);

        switch (heard)
        {
            case { Failure: ContainExec.Stage.Start }:
                return StartFailure(requested, resolved, new Win32Exception(heard.Code), workingDirectory);

            case { Failure: { } stage }:
                return new ProgramStartException(
                    requested,
                    $"'{resolved}' could not be started: contain-exec could not {ContainExec.Doing(stage)}: {heard.Reason}",
                    new Win32Exception(heard.Code));
        }

        // Its refusal of its own command line, or the failure of this tool's own start, is on its
        // error stream, which nothing but the step has written.
        // Read to its end, which comes with the step's: it started nothing that could hold it.
        var read = await Waits.ForAsync(
            stop => process.StandardError.ReadToEndAsync(stop),
            new WaitWatch($"what contain-exec said of '{resolved}' to end", Waits.Told, null, Clock),
            CancellationToken.None).ConfigureAwait(false);
        var said = LineSplitter.LinesOf(read.Value ?? string.Empty)
            .Select(line => line.Trim())
            .FirstOrDefault(line => line.Length > 0) ?? string.Empty;

        return new ProgramStartException(
            requested,
            $"'{resolved}' could not be started: contain-exec ended with {process.ExitCode} before it started it{(said.Length == 0 ? "." : $": {said}")}",
            ContainExec.NoMemory(process.ExitCode, said));
    }

    /// <summary>The job a contained child on Windows is held in, or the reason it could not be made as the start's failure.</summary>
    private SafeWaitHandle MadeJob(string name, string requested, string resolved)
    {
        try
        {
            return _makeJob(name);
        }
        catch (Win32Exception ex)
        {
            throw new ProgramStartException(requested, $"'{resolved}' could not be started: the job object that would contain it could not be made: {ReportText.Sentence(ex.Message)}", ex);
        }
    }

    /// <summary>The channel a child started through the step is said started on and its name, or the reason it could not be opened as the start's failure.</summary>
    private static (string Name, NamedPipeServerStream Status) OpenedStatus(bool windows, string requested, string resolved)
    {
        if (!windows)
        {
            return InTheFirstThatTakesIt(StatusPlaces, StatusName, StatusListener, resolved);
        }

        var name = StatusName();

        try
        {
            return (name, StatusListener(name));
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex) || ex is PlatformNotSupportedException)
        {
            throw new ProgramStartException(requested, $"'{resolved}' could not be started: the channel contain-exec says its start on could not be opened: {ReportText.Sentence(ex.Message)}", ex);
        }
    }

    /// <summary>
    /// The listening end of the channel a child started through the step is said started on, by <paramref name="name"/>,
    /// open to whom this process's place asks: the one opening of it (<see cref="StatusListener(string, string?)"/>), given
    /// the Windows container this process runs in, which the step it starts runs in too.
    /// </summary>
    /// <param name="name">The channel's name: on Linux and macOS its socket's path.</param>
    internal static NamedPipeServerStream StatusListener(string name)
        => StatusListener(name, OperatingSystem.IsWindows() ? new ProcessView().Own : null);

    /// <summary>
    /// What a program of the container may do with the start channel: read it, write it, and read whose it is, which the
    /// step asks before it trusts it. Not make another of its name, nor change who may open it.
    /// </summary>
    internal const PipeAccessRights InContainer = PipeAccessRights.ReadWrite | PipeAccessRights.Synchronize;

    /// <summary>
    /// The listening end of the start channel by <paramref name="name"/>, open to this user alone - and on Windows, where
    /// <paramref name="container"/> names one, to that container too. Windows admits a process inside a container only where
    /// the access list names the container, or a group it is in, beside its user: a list of the user alone refuses the step
    /// there. No group is named, so no other container is admitted, and it is given no more than the step needs (<see cref="InContainer"/>).
    /// </summary>
    /// <param name="name">The channel's name.</param>
    /// <param name="container">The identifier of the Windows container it is opened to; <see langword="null"/> for none. Read on Windows alone.</param>
    internal static NamedPipeServerStream StatusListener(string name, string? container)
    {
        if (!OperatingSystem.IsWindows() || container is null)
        {
            return new(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        }

        // The list CurrentUserOnly gives - this user's owner identifier, in full control, and the pipe's owner, which the
        // step checks - with the container beside it: that option is refused beside a list, so it is left out.
        using var identity = WindowsIdentity.GetCurrent();
        var owner = identity.Owner!;
        var security = new PipeSecurity();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        security.SetOwner(owner);
        security.AddAccessRule(new PipeAccessRule(owner, PipeAccessRights.FullControl, AccessControlType.Allow));
        security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(container), InContainer, AccessControlType.Allow));

        return NamedPipeServerStreamAcl.Create(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous, inBufferSize: 0, outBufferSize: 0, security);
    }

    /// <summary>
    /// The directories a channel's socket may be made in on Linux and macOS, in order: the temporary directory, then the
    /// system's own. A temporary directory can be on a file system that holds no socket - a Windows drive as WSL mounts it, a
    /// share - or be so deep that no socket's address holds its path; nothing but the socket's name is told to the step, so
    /// where it is made changes nothing else.
    /// </summary>
    private static IReadOnlyList<string> StatusPlaces
        => [.. new[] { Path.TrimEndingDirectorySeparator(Path.GetTempPath()), SystemTemp }.Distinct(StringComparer.Ordinal)];

    /// <summary>The temporary directory every Linux and macOS has.</summary>
    private const string SystemTemp = "/tmp";

    /// <summary>
    /// What <paramref name="open"/> opens by the name <paramref name="named"/> gives in the first of <paramref name="places"/>
    /// whose file system takes it, and that name.
    /// </summary>
    /// <param name="places">The directories, in the order tried.</param>
    /// <param name="named">Names a socket in a directory.</param>
    /// <param name="open">Opens the socket of a name, raising what the system refused it with.</param>
    /// <param name="resolved">The program whose start it is for, as a refusal names it.</param>
    /// <exception cref="HarnessException">
    /// None of them takes one: the place's, which another folder mends, so a refusal of the run
    /// (<see cref="HarnessExit.Refused"/>) naming each, with why, and the variable that says the first.
    /// </exception>
    internal static (string Name, TChannel Status) InTheFirstThatTakesIt<TChannel>(IReadOnlyList<string> places, Func<string, string> named, Func<string, TChannel> open, string resolved)
    {
        var refused = new List<string>();
        Exception? first = null;

        foreach (var place in places)
        {
            var name = named(place);

            try
            {
                return (name, open(name));
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex) || ex is System.Net.Sockets.SocketException or PlatformNotSupportedException or ArgumentOutOfRangeException)
            {
                // The system's refusal of a socket there, as the runtime raises each: a file system that holds none, a
                // directory denied or gone, a path longer than a socket's address holds.
                first ??= ex;
                refused.Add($"'{place}' ({ex.Message.ReplaceLineEndings(" ").TrimEnd('.')})");
            }
        }

        throw new HarnessException(
            HarnessExit.Refused,
            $"'{resolved}' could not be started: the socket its start is said on can be made in no temporary directory: {string.Join(", ", refused)}. "
            + "Set TMPDIR to a directory on a disk of this system's own, with a short path.",
            first);
    }

    /// <summary>A channel's name, unique to this child of this process: on Windows, where a pipe is in no directory, the whole of it.</summary>
    private static string StatusName() => $"dssharness-{Guid.NewGuid():N}"[..27];

    /// <summary>
    /// The whole path of the socket a channel is on Linux and macOS, in <paramref name="directory"/> - the step
    /// reads its own temporary directory from the environment the child is given, which a request may change.
    /// </summary>
    private static string StatusName(string directory) => Path.Combine(directory, StatusName());

    /// <summary>A channel's name on this system, in this process's temporary directory where it is a socket.</summary>
    internal static string StatusName(bool windows) => windows ? StatusName() : StatusName(Path.GetTempPath());

    /// <summary>How long the first wait before a program that is busy is tried again lasts: the pace the waits double from.</summary>
    /// <remarks>
    /// Linux starts no program a descriptor still holds open for writing, and a process forked while the program was
    /// being written - by any thread of the process writing it, for a child of its own - holds that descriptor until it
    /// becomes the program it was forked for: a moment, in which a program written and closed a line earlier is "busy".
    /// Seen in this tool's own suite, which writes a script and starts it beside tests starting children of their own:
    /// one start failed so in a run of some five thousand tests.
    /// </remarks>
    private static readonly TimeSpan BusyPause = TimeSpan.FromMilliseconds(20);

    /// <summary>"Text file busy", as Linux and macOS number it.</summary>
    internal const int TextFileBusy = 26;

    /// <summary>Starts <paramref name="process"/>, again for as long as the system says it is being written.</summary>
    private static Task StartAsync(Process process, CancellationToken cancellationToken)
        => StartAsync(() => process.Start(), !OperatingSystem.IsWindows(), cancellationToken);

    /// <summary>
    /// Runs <paramref name="start"/> as a start is run here, again for as long as the system says the program is being
    /// written: what <c>contain-exec</c> does to become the program it was started for, so a program started through it is
    /// tried as one started directly is.
    /// </summary>
    /// <param name="start">Starts the program, raising as <see cref="Process.Start()"/> does where it cannot.</param>
    internal static void StartWhileBusy(Action start)
        => StartAsync(start, !OperatingSystem.IsWindows(), CancellationToken.None).GetAwaiter().GetResult();

    /// <summary>
    /// Runs <paramref name="start"/>, and again - the waits doubling from <see cref="BusyPause"/>, told as every wait
    /// for what is held here is (<see cref="RetryWatch.Held"/>) - for as long as it fails as a program being written does and <paramref name="busyPasses"/> says that passes on this
    /// system: a cause that passes by nature, never counted against a number of tries or seconds (<see cref="Retrying"/>).
    /// Any other failure is the start's own, at once.
    /// </summary>
    /// <param name="start">Starts the program, raising as <see cref="Process.Start()"/> does where it cannot.</param>
    /// <param name="busyPasses">Whether a program held open for writing is refused here, and so worth trying again: not on Windows, where the number means something else.</param>
    /// <param name="cancellationToken">
    /// Stops the waiting between two tries; the first start is the caller's to make or not, as it asks the stop just before.
    /// </param>
    internal static async Task StartAsync(Action start, bool busyPasses, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(start);

        var ended = await Retrying.RunAsync<bool>(
            (_, _) =>
            {
                try
                {
                    start();
                    return Task.FromResult<RetryTry<bool>>(new RetryTry<bool>.Done(true));
                }
                catch (Win32Exception ex) when (busyPasses && ex.NativeErrorCode == TextFileBusy)
                {
                    return Task.FromResult<RetryTry<bool>>(new RetryTry<bool>.Passing($"the program is being written ({ex.Message})", After: null));
                }
            },
            new RetryWatch("a program being written to start", Waits.Told, BusyPause, null, TimeProvider.System) { Held = true },
            cancellationToken).ConfigureAwait(false);

        if (ended.Kind != RetryEndKind.Done)
        {
            cancellationToken.ThrowIfCancellationRequested();
            throw new OperationCanceledException(cancellationToken);
        }
    }

    /// <inheritdoc/>
    public ProgramLocation Locate(string command)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(command);

        var windows = _platform.Current == PlatformId.Windows;

        if (!IsPath(command))
        {
            return Located(command, [command], Environment.GetEnvironmentVariable(PathVariable), windows, _filePermissions.IsExecutable, standsIn: _filePermissions.StandsIn);
        }

        return LocatedAt(command, ProgramAtPath(command, windows), _filePermissions);
    }

    /// <inheritdoc/>
    public ProgramLocation Locate(string command, string startsIn)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(command);
        ArgumentException.ThrowIfNullOrWhiteSpace(startsIn);

        // A path walks no PATH: where it names, as the look reads it.
        return IsPath(command)
            ? Locate(command)
            : Located(command, [command], Environment.GetEnvironmentVariable(PathVariable), _platform.Current == PlatformId.Windows, _filePermissions.IsExecutable, () => startsIn, _filePermissions.StandsIn);
    }

    /// <summary>Where <paramref name="program"/>, named by its path, is: at <paramref name="path"/>, or nowhere - saying what stands there in its place, where that is no program (<see cref="IFilePermissions.StandsIn"/>).</summary>
    /// <param name="program">The program, as it was asked for.</param>
    /// <param name="path">The file its path names, whole.</param>
    /// <param name="permissions">Says whether that file is a program.</param>
    internal static ProgramLocation LocatedAt(string program, string path, IFilePermissions permissions)
    {
        ArgumentNullException.ThrowIfNull(permissions);

        return permissions.IsExecutable(path) ? new ProgramLocation(program, ProgramFound.OnPath, path)
            : new ProgramLocation(program, ProgramFound.Nowhere, Reason: permissions.StandsIn(path) ? IFilePermissions.StandIn(path) : null);
    }

    /// <summary>
    /// The program that puts a child where it is contained: this tool, as it is run - or the
    /// program a test gave in this one's place.
    /// </summary>
    private (string Program, IReadOnlyList<string> Leading) Self()
        => _containThrough is { } given
            ? (given, [])
            : DetachedProcessLauncher.Self();

    /// <summary>What every job object this tool makes is named with, before what makes the name its own.</summary>
    internal const string JobPrefix = "dssharness-contain-";

    /// <summary>A job object's name, unique to this contained child of this process.</summary>
    private static string JobName()
        => $"{JobPrefix}{Guid.NewGuid():N}";

    /// <summary>
    /// Gives a child held in a job on Windows build servers of its own, where its environment names none: the compiler's
    /// program-database server listens at an endpoint named for the job, and the build engine keeps no node for a later
    /// build. A server a member starts is the job's, and ends with it; shared with another process's builds - the
    /// compiler's server is one for all of a user's builds unless told otherwise, and the build engine's nodes wait to be
    /// reused by whichever build comes next - it would be taken from them mid-build as this job ended. An endpoint named
    /// for a job of this tool's own is not the user's: it is one this tool, started by a bound phase of another run of it,
    /// inherited from that run's job, and a server started there under this child's job would end with this job while
    /// that run's builds still used it - so the child is given its own in its place. Any other endpoint, as anything else
    /// its environment names, is kept as the user set it.
    /// </summary>
    /// <param name="environment">The child's environment, as its request left it.</param>
    /// <param name="job">The job the child is held in.</param>
    internal static void OwnServers(IDictionary<string, string?> environment, string job)
    {
        foreach (var (name, value) in new[] { (ProgramDatabaseEndpoint, job), (NodeReuseOff, "1") })
        {
            var named = environment.Keys.FirstOrDefault(existing => EnvironmentVariables.ConfiguredNames.Equals(existing, name));

            if (named is null)
            {
                environment[name] = value;
            }
            else if (name == ProgramDatabaseEndpoint && environment[named] is { } inherited && OfAJob(inherited))
            {
                environment[named] = value;
            }
        }
    }

    /// <summary>Whether <paramref name="endpoint"/> is one named for a job of this tool's own, in any case, as Windows names one.</summary>
    /// <param name="endpoint">The compiler server's endpoint a child would inherit.</param>
    private static bool OfAJob(string endpoint) => endpoint.StartsWith(JobPrefix, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The job bound children are held in on Windows, made at the first of them, by its name and its one handle: never
    /// terminated and never closed but by the end of what holds it - the process's own, which <see cref="Process"/> holds
    /// for the process's whole life, so its members end then, whatever ends it. A job that could not be made is the
    /// start's failure, and the next bound child asks for it again.
    /// </summary>
    private sealed class LifetimeJob
    {
        private readonly Lock _gate = new();

        private (string Name, SafeWaitHandle Job)? _held;

        /// <summary>The process's own: every runner the container builds, for whichever operation, holds its bound children in it.</summary>
        public static LifetimeJob Process { get; } = new();

        /// <summary>The job's name, made first by <paramref name="make"/> where none has been.</summary>
        /// <param name="make">Makes the job by the name given it, raising as a start's failure where it cannot.</param>
        public string Name(Func<string, SafeWaitHandle> make)
        {
            lock (_gate)
            {
                if (_held is { } held)
                {
                    return held.Name;
                }

                var name = JobName();
                _held = (name, make(name));

                return name;
            }
        }
    }

    /// <summary>
    /// Whether <paramref name="program"/> names a file by its path rather than a program to look up by
    /// name.
    /// </summary>
    /// <remarks>
    /// The one rule, read by everything that has to tell the two apart: the run that starts a program,
    /// the survey that looks for one first, the validator, and the policy that decides whether an
    /// action may name it. Read from the text alone, so a configuration means the same thing on every
    /// machine that reads it: either separator counts on every platform, and so does a drive, such as
    /// <c>C:tool</c>, which is no name a program is installed under.
    /// </remarks>
    /// <param name="program">The program as a configuration or a request names it.</param>
    internal static bool IsPath(string program)
        => program.Contains('/', StringComparison.Ordinal)
            || program.Contains('\\', StringComparison.Ordinal)
            || PlatformPaths.NamesADrive(program);

    /// <summary>
    /// The environment a process started with <paramref name="environment"/> over this one's own has, its names found as
    /// the system finds them, PATH among them as it is before the directories a program is also looked for in join it.
    /// </summary>
    /// <param name="environment">What the process is started with; a variable without a value is one it is started without.</param>
    internal static IDictionary<string, string?> Sees(IReadOnlyDictionary<string, string?> environment)
    {
        ArgumentNullException.ThrowIfNull(environment);

        var sees = new ProcessStartInfo().Environment;

        // As the start takes it away, before what is given on purpose.
        _ = sees.Remove(HandedStreamsVariable);
        Give(sees, environment);

        return sees;
    }

    /// <summary>
    /// The variables that name git a repository (<see cref="GitLocalVariables.OfARepositoryAsync"/>), asked of it once, which a process started beneath a worktrees root is not handed: each
    /// outranks where it starts, and any ceiling. None where no git is here to read them.
    /// </summary>
    /// <exception cref="HarnessException">git could not name them (<see cref="GitFailure.Exit"/>).</exception>
    private async Task<IReadOnlyList<string>> SteeringGitAsync(CancellationToken cancellationToken)
    {
        try
        {
            return await (_gitVariables ??= new GitLocalVariables(this)).OfARepositoryAsync(static _ => { }, cancellationToken).ConfigureAwait(false);
        }
        catch (ProgramStartException)
        {
            return [];
        }
    }

    /// <summary>
    /// Whether git, started in <paramref name="directory"/>, <paramref name="beneath"/> names beneath a worktrees root it cannot be told of, finds a repository at that root or
    /// above it: the top it finds is that many names up, or more, by its own count. No repository, one it refuses, or no git here goes nowhere above.
    /// </summary>
    private async Task<bool> GoesAboveAsync(string? directory, int beneath, IReadOnlyList<string> steering, CancellationToken cancellationToken)
    {
        try
        {
            var told = await RunAsync(
                    new ProcessRequest
                    {
                        FileName = GitClient.GitExecutable,
                        Arguments = ["rev-parse", "--show-prefix"],
                        WorkingDirectory = directory,
                        Environment = steering.ToDictionary(name => name, _ => (string?)null, StringComparer.Ordinal),
                        AskedBeforeAStart = true,
                    },
                    cancellationToken)
                .ConfigureAwait(false);

            return told is { ExitCode: 0, TimedOut: false } && told.StandardOutput.Count(letter => letter == '/') >= beneath;
        }
        catch (ProgramStartException)
        {
            return false;
        }
    }

    /// <summary>Puts <paramref name="environment"/> over <paramref name="inherited"/>, what a process has of this one's own.</summary>
    /// <remarks>
    /// A name is one variable whatever case the configuration spelled it in, as on Windows, where that rule comes from. On
    /// Linux and macOS the system tells spellings apart, and programs differ in which they read - curl reads http_proxy,
    /// others HTTP_PROXY, all of them PATH - so the value reaches every spelling this machine has, and the one written; and
    /// a name removed is removed in every spelling. Written under only one, 'Path' set beside 'PATH' changed nothing, and
    /// 'http_proxy' folded into 'HTTP_PROXY' hid the proxy from curl.
    /// </remarks>
    private static void Give(IDictionary<string, string?> inherited, IEnumerable<KeyValuePair<string, string?>> environment)
    {
        foreach (var (key, value) in environment)
        {
            foreach (var name in Spellings(inherited, key))
            {
                if (value is null)
                {
                    inherited.Remove(name);
                }
                else
                {
                    inherited[name] = value;
                }
            }
        }
    }

    /// <summary>
    /// Puts <paramref name="directories"/> around the PATH <paramref name="environment"/> holds
    /// (<see cref="ProgramDirectories.Around"/>), in every spelling it holds it in (<see cref="Spellings"/>); nothing where
    /// none is added. The one putting of them there: a process's as it starts, and the environment a reader is told one
    /// starts with (<see cref="Around(IReadOnlyDictionary{string, string?}, ProgramDirectories)"/>).
    /// </summary>
    private static void PutAround(IDictionary<string, string?> environment, ProgramDirectories directories)
    {
        if (directories.IsEmpty)
        {
            return;
        }

        var around = directories.Around(environment.TryGetValue(PathVariable, out var current) ? current : null, Path.PathSeparator);

        foreach (var name in Spellings(environment, PathVariable))
        {
            environment[name] = around;
        }
    }

    /// <summary>
    /// The environment a process that sees <paramref name="sees"/> (<see cref="IProcessRunner.Sees"/>) is started with, given
    /// <paramref name="directories"/>: that environment, its names found as the system finds them, the directories around its
    /// PATH as the start puts them there (<see cref="PutAround"/>) - so whoever reads which program such a process finds by a
    /// name, a set-up's confinement, reads the PATH the start walks and hands on.
    /// </summary>
    /// <param name="sees">The environment the process sees, as the runner that starts it reads it.</param>
    /// <param name="directories">What its PATH is given around its own.</param>
    internal static IReadOnlyDictionary<string, string?> Around(IReadOnlyDictionary<string, string?> sees, ProgramDirectories directories)
    {
        ArgumentNullException.ThrowIfNull(sees);
        ArgumentNullException.ThrowIfNull(directories);

        var started = new ProcessStartInfo().Environment;

        started.Clear();

        foreach (var (name, value) in sees)
        {
            started[name] = value;
        }

        PutAround(started, directories);

        return started.AsReadOnly();
    }

    /// <summary>
    /// Whether <paramref name="environment"/> sets the PATH a program is looked for on.
    /// </summary>
    /// <remarks>
    /// Compared without case, as a configuration's environment names are: a PATH set in any spelling
    /// is one the harness does not choose.
    /// </remarks>
    /// <param name="environment">An environment a configuration declares.</param>
    internal static bool SetsPath(IEnumerable<string> environment)
        => environment.Any(NamesPath);

    /// <summary>
    /// Whether <paramref name="name"/>, a variable a configuration's environment or a command's own env sets, is the PATH a
    /// program is looked for on: compared without case, as a configuration's names are
    /// (<see cref="EnvironmentVariables.ConfiguredNames"/>), for the start gives its value to PATH as every program spells it
    /// (<see cref="Spellings"/>). The one test of it: what sets a PATH, the spellings a value is given under, and what reads a
    /// PATH by the walk alone, never as a value (<see cref="SetUps.SetUpConfinement"/>).
    /// </summary>
    /// <param name="name">The variable's name, as spelt.</param>
    internal static bool NamesPath(string name) => EnvironmentVariables.ConfiguredNames.Equals(name, PathVariable);

    /// <summary>
    /// The file a program named by its path is: made absolute, with the one extension Windows adds.
    /// </summary>
    /// <remarks>
    /// One spelling for the run that starts it and for every question asked about it beforehand, so a
    /// path a survey found is the file the run starts rather than a sibling without its extension.
    /// </remarks>
    /// <param name="program">A program named by its path.</param>
    /// <param name="windows">Whether the file is started on Windows.</param>
    /// <exception cref="ArgumentException">The path is not one this machine can express.</exception>
    internal static string ProgramAtPath(string program, bool windows)
        => Path.GetFullPath(windows ? WithWindowsExtension(program) : program);

    /// <summary>
    /// <paramref name="program"/> with a relative path read against <paramref name="directory"/>; a
    /// name, or a path that is already full, as given.
    /// </summary>
    /// <remarks>
    /// Left to the start, a relative path is read against whatever directory this process happens to
    /// be in, never the one the child is started in: the main checkout for a leg that works in a
    /// worktree, a subdirectory when the command was typed in one. Either way the file started is some
    /// other directory's, under the same name.
    /// </remarks>
    /// <param name="program">The program as a configuration names it.</param>
    /// <param name="directory">The directory the program starts in, which a relative path is written from.</param>
    internal static string Anchored(string program, string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(program);
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);

        return IsPath(program) && !Path.IsPathFullyQualified(program)
            ? Path.GetFullPath(program, directory)
            : program;
    }

    /// <summary>
    /// Every spelling a value named <paramref name="name"/> is written under: each one
    /// <paramref name="environment"/> already has, ignoring case, the name as written, and PATH as
    /// every program spells it where the name is that one.
    /// </summary>
    private static List<string> Spellings(IDictionary<string, string?> environment, string name)
    {
        var spellings = environment.Keys
            .Where(existing => EnvironmentVariables.ConfiguredNames.Equals(existing, name))
            .Append(name);

        if (NamesPath(name))
        {
            spellings = spellings.Append(PathVariable);
        }

        return [.. spellings.Distinct(StringComparer.Ordinal)];
    }

    /// <summary>
    /// The first file that would start as one of <paramref name="names"/> in the directories
    /// <paramref name="pathVariable"/> lists - the earliest directory holding any of them, and of those it holds the first
    /// asked - or <see langword="null"/> when there is none. Nowhere else is looked in. A directory it lists that is no
    /// whole path is read from where the program found starts, <paramref name="startsIn"/>, and passed by where that is not
    /// known (<see cref="WholeDirectories"/>).
    /// </summary>
    /// <param name="names">The names, in the order a directory is asked for them.</param>
    /// <param name="pathVariable">The PATH whose directories are walked; none where it is <see langword="null"/>, unset.</param>
    /// <param name="windows">Whether the files are started on Windows.</param>
    /// <param name="isExecutable">Whether a candidate file is one this machine would start.</param>
    /// <param name="startsIn">Reads the directory the program found starts in (<see cref="WholeDirectories"/>); <see langword="null"/> where that is not known here.</param>
    internal static string? ProgramOnPath(IReadOnlyList<string> names, string? pathVariable, bool windows, Func<string, bool> isExecutable, Func<string?>? startsIn)
        => ProgramsOnPath(names, pathVariable, windows, isExecutable, startsIn).FirstOrDefault();

    /// <summary>
    /// Every file that would start as one of <paramref name="names"/> in the directories <paramref name="pathVariable"/>
    /// lists: directory by directory in the order it lists them, and within one directory in the order of
    /// <paramref name="names"/> - so the first is the file of the earliest directory that holds any of them, and of the
    /// names it holds, the first asked.
    /// </summary>
    /// <remarks>
    /// The one walk of a PATH: how it is split and how a quoted entry is read (<see cref="Entries"/>), where an
    /// entry that is no whole path is read (<see cref="WholeDirectories"/>), and how a name becomes a file in each entry
    /// (<see cref="ProgramInDirectory"/>), are decided there and nowhere else, for a caller asking one name and for one that
    /// tells a program from the batch file beside it, as npm's finder does. Every caller says where the program it finds
    /// starts: the started child's directory, as the runner starts it; the directory a command starts in, as a program's
    /// long name is read (<c>ProgramFiles</c>), and as the program a child ran is named (<see cref="Locate(string, string)"/>);
    /// none where that is not known here - the survey's walk, whose directories
    /// every leg's PATH is given, npm's finder and the look for whether a program is there at all, each of whose finds is
    /// started later from elsewhere - so an entry that is no whole path is never read from where this process stands for a
    /// program that starts elsewhere.
    /// </remarks>
    /// <param name="names">The names, in the order a directory is asked for them.</param>
    /// <param name="pathVariable">The PATH whose directories are walked; none where it is <see langword="null"/>, unset.</param>
    /// <param name="windows">Whether the files are started on Windows.</param>
    /// <param name="isExecutable">Whether a candidate file is one this machine would start.</param>
    /// <param name="startsIn">
    /// Reads the directory the program found starts in, which a directory the PATH lists that is no whole path is read from
    /// (<see cref="WholeDirectories"/>); <see langword="null"/> where that is not known here, which passes such a directory by.
    /// </param>
    internal static IEnumerable<string> ProgramsOnPath(IReadOnlyList<string> names, string? pathVariable, bool windows, Func<string, bool> isExecutable, Func<string?>? startsIn)
    {
        ArgumentNullException.ThrowIfNull(names);
        ArgumentNullException.ThrowIfNull(isExecutable);

        if (names.Count == 0 || names.Any(string.IsNullOrWhiteSpace))
        {
            throw new ArgumentException("A PATH is walked for at least one name, and every name is one.", nameof(names));
        }

        return Found(pathVariable);

        IEnumerable<string> Found(string? path)
        {
            foreach (var directory in WholeDirectories(path, startsIn))
            {
                if (directory.Whole is not { } whole)
                {
                    continue;
                }

                foreach (var name in names)
                {
                    if (ProgramInDirectory(name, whole, windows, isExecutable) is { } found)
                    {
                        yield return found;
                    }
                }
            }
        }
    }

    /// <summary>
    /// The directories <paramref name="path"/>, a PATH, lists (<see cref="Entries"/>), in its order, each as a walk
    /// for a program that starts where <paramref name="startsIn"/> reads reads it: one that is a whole path, itself; one
    /// that is not, read from the directory the program found starts in, exactly as a shell there treats a PATH entry -
    /// <paramref name="startsIn"/> asked the first time such an entry is met and never before, so a walk that meets none
    /// reads no directory - and passed by where that is not known or cannot be read (a directory removed under the process
    /// standing in it), never read from where this process stands, which is another place than where a program found to
    /// start later starts; one that is no path at all holds nothing. The one reading of where a PATH's entry leads, the
    /// walk's (<see cref="ProgramsOnPath"/>) and every reader's that orders or names its directories. Each entry read once.
    /// </summary>
    /// <param name="path">The PATH; none where it is <see langword="null"/>.</param>
    /// <param name="startsIn">
    /// Reads the directory the program found starts in, none where it cannot be read; <see langword="null"/> where that is
    /// not known here.
    /// </param>
    internal static IEnumerable<PathEntry> WholeDirectories(string? path, Func<string?>? startsIn)
    {
        string? start = null;
        var asked = false;

        foreach (var (held, entry) in Entries(path))
        {
            if (Path.IsPathFullyQualified(entry))
            {
                yield return new PathEntry(held, Full(entry, null), PassedBy: false);
                continue;
            }

            if (!asked)
            {
                asked = true;
                start = startsIn?.Invoke();
            }

            yield return string.IsNullOrEmpty(start) ? new PathEntry(held, null, PassedBy: true) : new PathEntry(held, Full(entry, start), PassedBy: false);
        }

        // The entry whole, from the directory given where it is no whole path; none where it is no path at all.
        static string? Full(string entry, string? from)
        {
            try
            {
                return from is null ? Path.GetFullPath(entry) : Path.GetFullPath(entry, Path.GetFullPath(from));
            }
            catch (ArgumentException)
            {
                return null;
            }
        }
    }

    /// <summary>
    /// Each entry <paramref name="path"/>, a PATH, lists that names a directory, in its order, as the PATH holds it - the text
    /// between its separators, quotes and all, an empty one empty: what a reason names an entry by
    /// (<see cref="EntrySaid"/>), so the person reading it finds it in the PATH as it is there - beside the directory it
    /// means: split at this system's separator, on Windows a quoted entry's quotes taken off, as cmd reads one there - on
    /// Linux and macOS a quote is part of the directory's name, as <c>execvp</c> reads it - an entry that names nothing read
    /// as the directory it means - on Linux and macOS the current one, <c>.</c>, as every program that walks a PATH there
    /// reads a zero-length one (POSIX, Shell Command Language, Command Search and Execution: "a zero-length prefix ...
    /// indicates the current working directory"; <c>execvp</c>) - the one the program found starts in, which a walk reads it
    /// from, and passes by where that is not known (<see cref="WholeDirectories"/>) - and none on Windows, which passes it
    /// by; an unset PATH lists none. The one reading of how a PATH is split, read only through where each entry leads
    /// (<see cref="WholeDirectories"/>), which every reader of a PATH's directories takes - the walk, the survey, a set-up's
    /// confinement - so none reads a directory another does not, or reads one another way.
    /// </summary>
    /// <param name="path">The PATH; none where it is <see langword="null"/>.</param>
    private static IEnumerable<(string Held, string Directory)> Entries(string? path)
    {
        if (path is null)
        {
            yield break;
        }

        foreach (var held in path.Split(Path.PathSeparator))
        {
            if ((OperatingSystem.IsWindows() ? held.Trim('"') : held) is { Length: > 0 } directory)
            {
                yield return (held, directory);
            }
            else if (!OperatingSystem.IsWindows())
            {
                yield return (held, ".");
            }
        }
    }

    /// <summary>
    /// The file that would start as <paramref name="name"/> in <paramref name="directory"/>, a whole path, or
    /// <see langword="null"/> when there is none.
    /// </summary>
    /// <remarks>
    /// The one rule for turning a name into a candidate file, used for every PATH entry and for every
    /// directory searched beyond the PATH, so a program found in one place is found the same way in
    /// the other. Joined rather than combined, so a name Windows reads as rooted, such as C:tool, cannot step out of the
    /// directory. A directory that is no whole path is the walk's to read (<see cref="WholeDirectories"/>), never asked here.
    /// </remarks>
    /// <param name="name">The name asked.</param>
    /// <param name="directory">The directory, whole.</param>
    /// <param name="windows">Whether the file is started on Windows.</param>
    /// <param name="isExecutable">Whether a candidate file is one this machine would start.</param>
    internal static string? ProgramInDirectory(string name, string directory, bool windows, Func<string, bool> isExecutable)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(isExecutable);

        if (!Path.IsPathFullyQualified(directory))
        {
            throw new ArgumentException($"A program is looked for in a whole directory, and '{directory}' is none: the walk of a PATH reads such an entry.", nameof(directory));
        }

        string candidate;

        try
        {
            candidate = Path.Join(Path.GetFullPath(directory), windows ? WithWindowsExtension(name) : name);
        }
        catch (ArgumentException)
        {
            return null;
        }

        return isExecutable(candidate) ? candidate : null;
    }

    /// <summary>
    /// The file to start for <paramref name="fileName"/>: a path is the file it names, and a name is looked
    /// up in the PATH directories and nowhere else.
    /// </summary>
    /// <remarks>
    /// Left to the runtime, a name is looked for beside the running executable and in the current directory
    /// before PATH: .NET does so on Linux and macOS, and CreateProcess does on Windows. The current directory
    /// is usually the repository the harness was pointed at, so a file named git or dotnet committed at its
    /// root would run in place of the real tool. A relative path is made absolute for the same reason: .NET
    /// would otherwise look for it beside its own executable first.
    /// </remarks>
    /// <param name="fileName">The program as the request names it.</param>
    /// <param name="pathVariable">The PATH the child is given; none where it is unset.</param>
    /// <param name="startsIn">Reads the directory the child starts in, which a PATH entry that is no whole path is read from.</param>
    /// <exception cref="ExecutableNotFoundException">A name is in none of the PATH directories.</exception>
    private string ResolveProgram(string fileName, string? pathVariable, Func<string?> startsIn)
        => IsPath(fileName)
            ? Program(ProgramAtPath(fileName, _platform.Current == PlatformId.Windows))
            : ProgramOnPath([fileName], pathVariable, _platform.Current == PlatformId.Windows, _filePermissions.IsExecutable, startsIn)
                ?? throw new ExecutableNotFoundException(fileName, standIn: StandIn([fileName], pathVariable, _platform.Current == PlatformId.Windows, startsIn, _filePermissions.StandsIn));

    /// <summary><paramref name="path"/>, a file named to be started, unless it only stands in a program's place (<see cref="IFilePermissions.StandsIn"/>).</summary>
    /// <exception cref="ProgramStartException">It does: no program is there to start.</exception>
    private string Program(string path)
        => _filePermissions.StandsIn(path) ? throw new ProgramStartException(path, $"{IFilePermissions.StandIn(path)}.") : path;

    /// <summary>
    /// This process's directory, where a child given no working directory starts (<see cref="Context"/>): none where it
    /// cannot be read - removed under the process standing in it, or closed to it - where an entry of the PATH that is no
    /// whole path leads nowhere for that child either, and is passed by (<see cref="WholeDirectories"/>).
    /// </summary>
    private string? ThisDirectory() => CurrentDirectory.OrNone(() => Context.CurrentDirectory);

    /// <summary>
    /// Where <paramref name="program"/>, by the first of <paramref name="names"/> a directory holds, is on
    /// <paramref name="path"/>, for whether a program is there at all: an entry that is no whole path read from where what
    /// is found will start, <paramref name="startsIn"/>, and passed by where that is not known here
    /// (<see cref="WholeDirectories"/>) - there, in the first directory that holds it; not established, saying why
    /// (<see cref="PassedBy"/>), where none does and an entry was passed by; else nowhere. The one verdict of a look for a
    /// program on a PATH, which every reader of one takes - the runner's look (<see cref="Locate(string)"/>, and given where
    /// the child starts, <see cref="Locate(string, string)"/>), npm's finder, the survey.
    /// </summary>
    /// <param name="program">The program asked for, as the verdict names it.</param>
    /// <param name="names">The names it is started by, in the order a directory is asked for them; no path.</param>
    /// <param name="path">The PATH walked; none where it is <see langword="null"/>, unset.</param>
    /// <param name="windows">Whether the files are started on Windows.</param>
    /// <param name="isExecutable">Whether a candidate file is one this machine would start.</param>
    /// <param name="startsIn">
    /// Reads the directory what is found will start in (<see cref="WholeDirectories"/>); <see langword="null"/> where that
    /// is not known here.
    /// </param>
    /// <param name="standsIn">Whether a file only stands in a program's place (<see cref="IFilePermissions.StandsIn"/>), which a verdict of nowhere then says; <see langword="null"/> asks of none.</param>
    internal static ProgramLocation Located(string program, IReadOnlyList<string> names, string? path, bool windows, Func<string, bool> isExecutable, Func<string?>? startsIn = null, Func<string, bool>? standsIn = null)
        => ProgramOnPath(names, path, windows, isExecutable, startsIn) is { } found ? new ProgramLocation(program, ProgramFound.OnPath, found)
            : PassedBy(path, startsIn) is { } why ? new ProgramLocation(program, ProgramFound.Unreadable, Reason: why)
            : new ProgramLocation(program, ProgramFound.Nowhere, Reason: StandIn(names, path, windows, startsIn, standsIn));

    /// <summary>What the first entry of <paramref name="path"/> that <paramref name="standsIn"/> takes for one in a program's place is said to be (<see cref="IFilePermissions.StandIn"/>), of a walk that found no program; null where none is.</summary>
    private static string? StandIn(IReadOnlyList<string> names, string? path, bool windows, Func<string?>? startsIn, Func<string, bool>? standsIn)
        => standsIn is not null && ProgramOnPath(names, path, windows, standsIn, startsIn) is { } at ? IFilePermissions.StandIn(at) : null;

    /// <summary>
    /// Every copy of a program started by <paramref name="names"/> on <paramref name="path"/>, in the order a walk finds
    /// them (<see cref="ProgramsOnPath"/>), whose starts are not known here - and why a place a copy could be was not looked
    /// in (<see cref="PassedBy"/>), said even where copies were found: a copy there may be the one a reader is after.
    /// </summary>
    /// <param name="names">The names, in the order a directory is asked for them; no path.</param>
    /// <param name="path">The PATH walked; none where it is <see langword="null"/>, unset.</param>
    /// <param name="windows">Whether the files are started on Windows.</param>
    /// <param name="isExecutable">Whether a candidate file is one this machine would start.</param>
    internal static ProgramCopies CopiesOnPath(IReadOnlyList<string> names, string? path, bool windows, Func<string, bool> isExecutable)
        => new([.. ProgramsOnPath(names, path, windows, isExecutable, startsIn: null)], PassedBy(path, startsIn: null));

    /// <summary>
    /// Why a walk of <paramref name="path"/> for a program whose start is not known here, finding it in none of its whole
    /// directories, does not show it missing: the entries it lists that are no whole path, each read from where a command
    /// that finds a program there starts, passed by (<see cref="WholeDirectories"/>) - each named once, as the PATH holds
    /// it (an empty one as empty, never as the directory it means), in the PATH's order - and what to do: make it a whole
    /// path or remove it; <see langword="null"/> where it lists none. Said only through <see cref="Located"/> and
    /// <see cref="CopiesOnPath"/>, whose readers carry it as it is: a refusal, npm's finder, the survey and
    /// <c>install-missing-tools</c>'s stop.
    /// </summary>
    /// <param name="path">The PATH walked; none where it is <see langword="null"/>, unset.</param>
    /// <param name="startsIn">Reads the directory the walk's find starts in, as the walk was given it; <see langword="null"/> where that is not known here.</param>
    private static string? PassedBy(string? path, Func<string?>? startsIn)
    {
        var passed = WholeDirectories(path, startsIn)
            .Where(entry => entry.PassedBy)
            .Select(entry => entry.Entry)
            .Distinct(StringComparer.Ordinal)
            .Select(EntrySaid)
            .ToList();

        return passed.Count switch
        {
            0 => null,
            1 => $"the PATH's entry {passed[0]} is no whole path, which a command reads from the directory it starts in, not known here: "
                + "make it a whole path or remove it from the PATH",
            _ => $"the PATH's entries {string.Join(", ", passed)} are no whole path, which a command reads from the directory it starts in, not "
                + "known here: make each a whole path or remove it from the PATH",
        };
    }

    /// <summary>
    /// A PATH's entry as a reason names it: as the PATH holds it (<see cref="PathEntry.Entry"/>), quotes and all, so the person
    /// reading finds it there - an empty one as <c>'' (empty)</c>, never as the directory it means. The one naming of an
    /// entry, every reason's that names one: a look's (<see cref="PassedBy"/>) and a set-up's confinement's.
    /// </summary>
    /// <param name="entry">The entry, as the PATH holds it.</param>
    internal static string EntrySaid(string entry) => entry.Length == 0 ? "'' (empty)" : $"'{entry}'";

    /// <inheritdoc cref="StartFailure(string, string, Win32Exception, string?, bool)"/>
    private ProgramStartException StartFailure(string requested, string resolved, Win32Exception exception, string? workingDirectory)
        => StartFailure(requested, resolved, exception, workingDirectory, _platform.Current == PlatformId.Windows);

    /// <summary>
    /// What a failure to start <paramref name="resolved"/> in <paramref name="workingDirectory"/> means. A working
    /// directory that is not there by then is what failed it, said as the look before the start says it
    /// (<see cref="WorkingDirectoryGone"/>): one a deletion took away after that look - Linux and macOS fail the
    /// start with the error a missing program gives - is never said as the program's fault. Otherwise it is
    /// reported as not found only when the file really is missing: the operating system gives the same error for a
    /// script whose interpreter, or a program whose loader, is missing, and "not found" would send the reader after
    /// a file that is there. Anything else, such as a file that is not a program for this machine or may not be run,
    /// is reported with the reason the operating system gave.
    /// </summary>
    /// <param name="requested">The program as the request names it.</param>
    /// <param name="resolved">The file that was started.</param>
    /// <param name="exception">What the operating system said.</param>
    /// <param name="workingDirectory">The directory it was started in; null or empty for this process's own.</param>
    /// <param name="windows">Whether this machine runs Windows, which names a missing path with an error of its own.</param>
    internal static ProgramStartException StartFailure(string requested, string resolved, Win32Exception exception, string? workingDirectory, bool windows)
    {
        ArgumentNullException.ThrowIfNull(exception);

        if (!string.IsNullOrEmpty(workingDirectory) && !Directory.Exists(workingDirectory))
        {
            return WorkingDirectoryGone(requested, workingDirectory, exception);
        }

        var missing = exception.NativeErrorCode == ErrorFileNotFound
            || (exception.NativeErrorCode == WindowsErrorPathNotFound && windows);

        if (!missing)
        {
            return new ProgramStartException(requested, $"'{resolved}' could not be started: {ReportText.Sentence(exception.Message)}", exception);
        }

        return File.Exists(resolved)
            ? new ProgramStartException(
                requested,
                $"'{resolved}' exists but could not be started: the system reports a file missing, which happens when the interpreter or loader it needs is missing.",
                exception)
            : new ExecutableNotFoundException(requested, exception);
    }

    /// <summary>
    /// The program named <paramref name="fileName"/> could not be started because its working directory is not there:
    /// the one wording of it, before the start and after one that failed.
    /// </summary>
    /// <param name="fileName">The program as the request names it.</param>
    /// <param name="workingDirectory">The directory it was to start in.</param>
    /// <param name="innerException">What the operating system said, where a start was tried.</param>
    private static ProgramStartException WorkingDirectoryGone(string fileName, string workingDirectory, Exception? innerException = null)
        => new(fileName, $"'{fileName}' could not be started: the working directory '{workingDirectory}' does not exist.", innerException);

    /// <summary>
    /// The file Windows starts for <paramref name="name"/>, a name or a path, read as Windows reaches a file by it: the
    /// program's own name - its last segment - with its trailing dots and spaces and an NTFS stream's suffix gone
    /// (<see cref="Agents.Policy.WindowsNames.Trimmed"/>: <c>cmake.exe.</c> is <c>cmake.exe</c>, as the allow-list reads the
    /// step that names it, <c>ProgramTable.Starts</c>), each directory before it as written (<c>C:\tools \cmake.exe</c>),
    /// left to the path's own reading (<see cref="ProgramAtPath"/>'s <see cref="Path.GetFullPath(string)"/>), never the
    /// name's trim, which Windows gives a path's last segment alone; and a path behind the prefix that turns Windows' reading of it off
    /// (<see cref="PlatformPaths.IsWindowsVerbatim"/>: <c>\\?\</c>, <c>\??\</c>) as written, whole - then itself when its
    /// name has an extension, and otherwise with <c>.exe</c>, the one extension CreateProcess adds. A batch file is never
    /// found for a bare name: cmd.exe would parse its arguments a second time, so they would not arrive as they were passed.
    /// </summary>
    /// <param name="name">The program, by its name or its path.</param>
    internal static string WithWindowsExtension(string name)
    {
        ArgumentNullException.ThrowIfNull(name);

        var named = name.LastIndexOfAny(['\\', '/']) + 1;
        var reached = PlatformPaths.IsWindowsVerbatim(name) ? name : name[..named] + Agents.Policy.WindowsNames.Trimmed(name[named..]);

        return Path.HasExtension(reached.AsSpan(named)) ? reached : reached + ".exe";
    }

    /// <summary>
    /// One stream of a child, read to its end from the moment this is made, keeping the text exactly as the child wrote
    /// it - all of it, or its end where its <see cref="StreamKept"/> says so - and handing each complete line to its handler
    /// as soon as it arrives.
    /// </summary>
    /// <remarks>
    /// Text rebuilt from lines loses what separated them. git's NUL-separated output would
    /// gain a line break git never wrote, and every line ending would become the host's own,
    /// so one command would capture different text on Windows than on Linux.
    /// <para>
    /// A stream kept whole is held whole, and its lines are handed on whole: the caller asked for it as text. One kept as a
    /// tail is the caller's to keep line by line, and held in memory nowhere else: a test that started an interactive
    /// interpreter with no console printed two gigabytes of the same traceback, ctest printed all of it, and the harness
    /// that had kept every character - in four copies - died out of memory with 34 GB of it free, because no string holds
    /// more than about a billion characters. So the result's text is its last <see cref="TailLength"/> characters, the
    /// whole written to the log the request names as it arrives; and a line of it is handed on whole up to the longest
    /// string .NET makes (<see cref="LongestLine"/>), in pieces past it, the request told.
    /// </para>
    /// <para>
    /// What one read returned is kept, written and handed on line by line under a gate the child's other stream shares:
    /// the lines a child wrote to one stream at once - as much as a pipe hands back in one read - reach whoever takes both
    /// streams' lines, a phase's log among them, together, never parted by a line of the other stream, which each stream's
    /// own reading would put wherever its thread happened to run. Which stream's read is handed on first is whichever took
    /// the gate first: two pipes say nothing of the order their writes were made in. A .NET program's error heading and its
    /// first frame, written in one write, are read as a thrown error only where nothing comes between them.
    /// </para>
    /// <para>
    /// A handler that fails is handed no more lines, and the stream is still read to its end: a child writing more than a
    /// pipe holds would otherwise block on a pipe nobody reads, and one whose input is held open - a host's agent, reading a
    /// file back - would never end. What it raised is kept for the caller to raise once the child has gone.
    /// </para>
    /// <para>
    /// What was read is taken when the caller takes it - once the stream has ended, or once every character the child
    /// wrote has been read and what a process it left running still holds is all that is left (<see cref="Look"/>).
    /// From then on nothing more is kept or handed on: what that process writes is its own.
    /// </para>
    /// <para>
    /// Every character the child wrote has been read, while something it left holds the pipe open, only where the pipe holds
    /// nothing and no read waits on it to take what it holds: so a look, once the child has ended, ends the read that waits
    /// and asks the pipe (<see cref="PipeBytes.HeldEmpty"/>). A read's task says nothing of it: on Windows a read of a
    /// child's pipe waits for a pool thread to make it, its task unanswered while what the child wrote sits in the pipe, and
    /// a busy machine holds that back for as long as it likes - a look that took a waiting task for a quiet pipe would read
    /// it as a leftover's hold and give git's whole answer up with it, and a command asking git to name its repository
    /// would fail.
    /// </para>
    /// </remarks>
    /// <summary>
    /// Reads a child's output from its first character: what the child wrote is kept, whole or as a tail, handed on
    /// line by line, and written to a log; a look at it, once the child has ended, ends its reading where a process the
    /// child left running holds its pipe with nothing in it, which is how a runner tells a child's own whole output from
    /// one such a process holds open.
    /// </summary>
    internal sealed class StreamCapture
    {
        /// <summary>The gate a child's two streams share: what one read returned is kept and handed on whole under it.</summary>
        private readonly Lock _gate;
        private readonly Action<string>? _onLine;
        private readonly StringBuilder? _whole;
        private readonly StreamTail? _end;
        private readonly LineSplitter? _lines;

        /// <summary>The pipe the stream is read through, each read of it one a look can end.</summary>
        private readonly LookedPipe _pipe;

        private ExceptionDispatchInfo? _failed;
        private StreamWriter? _log;
        private bool _taken;
        private bool _linesEnded;

        /// <summary>Whether a last line with no line feed after it is dropped rather than handed on.</summary>
        private readonly bool _dropsUnended;

        /// <summary>Starts reading <paramref name="stream"/>.</summary>
        /// <param name="stream">The child's stream, as the process gives it.</param>
        /// <param name="decoding">How its bytes are read as text.</param>
        /// <param name="gate">The gate the child's other stream is read under too.</param>
        /// <param name="onLine">Handed each line as it arrives, or <see langword="null"/>.</param>
        /// <param name="kept">How much of the text is kept.</param>
        /// <param name="cut">Where a line past the longest string is cut, or <see langword="null"/>.</param>
        /// <param name="pieced">Told of each line handed on in pieces, or <see langword="null"/>.</param>
        /// <param name="log">Where every character is written as it arrives, or <see langword="null"/>.</param>
        /// <param name="dropsUnended">Whether a last line with no line feed after it is dropped (<see cref="ProcessRequest.DropsUnendedLastLine"/>).</param>
        /// <param name="bytesTo">Where its bytes are written on as they arrive, none read as text (<see cref="ProcessRequest.StandardOutputTo"/>), or <see langword="null"/>.</param>
        public StreamCapture(Stream stream, StreamDecoding decoding, Lock gate, Action<string>? onLine, StreamKept kept, Func<string, int>? cut, Action? pieced, string? log, bool dropsUnended = false, Stream? bytesTo = null)
            : this(PipeBytes.Unbuffered(stream ?? throw new ArgumentNullException(nameof(stream))), PipeBytes.Handle(stream), decoding, gate, onLine, kept, cut, pieced, log, dropsUnended, bytesTo)
        {
        }

        /// <summary>Starts reading <paramref name="read"/>, a look asking <paramref name="pipe"/>: a test's, where it stands in for the read.</summary>
        /// <param name="read">What the stream's bytes are read through, holding none of its own between reads.</param>
        /// <param name="pipe">The pipe under it, which a look asks; <see langword="null"/> where there is none, and the stream is read to its end.</param>
        /// <param name="decoding">How its bytes are read as text.</param>
        /// <param name="gate">The gate the child's other stream is read under too.</param>
        /// <param name="onLine">Handed each line as it arrives, or <see langword="null"/>.</param>
        /// <param name="kept">How much of the text is kept.</param>
        /// <param name="cut">Where a line past the longest string is cut, or <see langword="null"/>.</param>
        /// <param name="pieced">Told of each line handed on in pieces, or <see langword="null"/>.</param>
        /// <param name="log">Where every character is written as it arrives, or <see langword="null"/>.</param>
        /// <param name="dropsUnended">Whether a last line with no line feed after it is dropped (<see cref="ProcessRequest.DropsUnendedLastLine"/>).</param>
        /// <param name="bytesTo">Where its bytes are written on as they arrive, none read as text (<see cref="ProcessRequest.StandardOutputTo"/>), or <see langword="null"/>.</param>
        internal StreamCapture(Stream read, System.Runtime.InteropServices.SafeHandle? pipe, StreamDecoding decoding, Lock gate, Action<string>? onLine, StreamKept kept, Func<string, int>? cut, Action? pieced, string? log, bool dropsUnended = false, Stream? bytesTo = null)
        {
            ArgumentNullException.ThrowIfNull(read);
            ArgumentNullException.ThrowIfNull(decoding);

            var tail = kept != StreamKept.Whole;
            var cutting = kept == StreamKept.Tail;

            _gate = gate;
            _onLine = onLine;
            _whole = tail ? null : new StringBuilder();
            _end = tail ? new StreamTail(TailLength) : null;
            _lines = onLine is null ? null : new LineSplitter(Hand, cutting ? LongestLineHandedOn : null, cutting ? cut : null, pieced: cutting ? pieced : null);
            _dropsUnended = dropsUnended;
            _pipe = new LookedPipe(read, pipe);

            if (log is not null)
            {
                try
                {
                    _log = new StreamWriter(log, append: false, Utf8NoBom);
                }
                catch (Exception ex) when (KnownCauses.FileFailure(ex))
                {
                    // Raised once the child has gone, as a handler's failure is: the stream is still read to its end.
                    _failed = ExceptionDispatchInfo.Capture(ex);
                }
            }

            Reading = bytesTo is null
                ? ReadAsync(new StreamReader(_pipe, decoding.Encoding, decoding.Marks, OutputBuffer, leaveOpen: true))
                : CarryAsync(bytesTo);
        }

        /// <summary>
        /// Looks at the stream once the child has ended: ends the read that waits on its pipe, which reads on where the pipe
        /// holds anything or every writer has let it go, and ends the reading where the pipe holds nothing while something
        /// still holds it open - every character the child wrote read, what a process it left running holds all that is
        /// left (<see cref="HeldOpen"/>). A read the look ends has taken nothing: the runtime ends a read that waits only
        /// before it takes a byte, and one that took any returns them. Nothing where the stream is no pipe of a child's,
        /// which is read to its end.
        /// </summary>
        public void Look() => _pipe.Look();

        /// <summary>
        /// Whether the reading ended at a look that found the pipe holding nothing while something the child left running
        /// still held it open: every character the child wrote was read, and what that process writes is not.
        /// </summary>
        public bool HeldOpen => _pipe.Settled;

        /// <summary>Ends when the stream does, or when a look finds what a process the child left running holds all that is left.</summary>
        public Task Reading { get; }

        /// <summary>
        /// What has been read, and what the handler raised; nothing is kept or handed on after this. A last line with no
        /// line break after it is handed on first, as the stream's end would hand it.
        /// </summary>
        public Captured Taken()
        {
            lock (_gate)
            {
                if (!_taken)
                {
                    EndLines();
                    EndLog();
                    _taken = true;
                }

                return new Captured(_whole?.ToString() ?? _end!.ToString(), _failed);
            }
        }

        private async Task ReadAsync(StreamReader reader)
        {
            var buffer = new char[ReadBufferSize];
            int read;

            while ((read = await reader.ReadAsync(buffer.AsMemory()).ConfigureAwait(false)) > 0)
            {
                lock (_gate)
                {
                    if (_taken)
                    {
                        return;
                    }

                    var arrived = buffer.AsSpan(0, read);

                    _whole?.Append(arrived);
                    _end?.Add(arrived);
                    _lines?.Add(arrived);
                    Logged(arrived);
                }
            }

            lock (_gate)
            {
                // A last line with no line break after it is still a line.
                if (!_taken)
                {
                    EndLines();
                    EndLog();
                }
            }
        }

        /// <summary>
        /// Writes each read of the stream on to <paramref name="bytesTo"/> as it arrives, byte for byte, keeping nothing: a
        /// write it refuses - a full disk - is written to no more and raised once the child has gone, the stream still read to
        /// its end, so the child is never held on a full pipe.
        /// </summary>
        private async Task CarryAsync(Stream bytesTo)
        {
            var buffer = new byte[ReadBufferSize];
            int read;

            while ((read = await _pipe.ReadAsync(buffer.AsMemory()).ConfigureAwait(false)) > 0)
            {
                lock (_gate)
                {
                    if (_taken)
                    {
                        return;
                    }

                    if (_failed is null)
                    {
                        try
                        {
                            bytesTo.Write(buffer, 0, read);
                        }
                        catch (Exception ex) when (KnownCauses.FileFailure(ex))
                        {
                            _failed = ExceptionDispatchInfo.Capture(ex);
                        }
                    }
                }
            }
        }

        /// <summary>Writes what arrived to the log, where there is one; a log that cannot be written is raised once the child has gone.</summary>
        private void Logged(ReadOnlySpan<char> arrived)
        {
            if (_log is null)
            {
                return;
            }

            try
            {
                _log.Write(arrived);
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
            {
                _failed ??= ExceptionDispatchInfo.Capture(ex);
                CloseLog();
            }
        }

        /// <summary>Flushes and closes the log, once nothing more is written to it.</summary>
        private void EndLog()
        {
            try
            {
                _log?.Flush();
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
            {
                _failed ??= ExceptionDispatchInfo.Capture(ex);
            }

            CloseLog();
        }

        private void CloseLog()
        {
            try
            {
                _log?.Dispose();
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
            {
                _failed ??= ExceptionDispatchInfo.Capture(ex);
            }

            _log = null;
        }

        /// <summary>
        /// Hands on the last line, once, whichever of the stream's end and the taking comes first - or drops it, where a last
        /// line with no line feed after it is one cut short (<see cref="ProcessRequest.DropsUnendedLastLine"/>).
        /// </summary>
        private void EndLines()
        {
            if (!_linesEnded)
            {
                _linesEnded = true;

                if (_dropsUnended)
                {
                    _lines?.Drop();
                }
                else
                {
                    _lines?.End();
                }
            }
        }

        private void Hand(string line)
        {
            if (_failed is not null)
            {
                return;
            }

            try
            {
                _onLine!(line);
            }
            catch (Exception ex)
            {
                _failed = ExceptionDispatchInfo.Capture(ex);
            }
        }
    }

    /// <summary>
    /// How a child's stream is read as text: under <paramref name="Encoding"/>, its byte order marks read where
    /// <paramref name="Marks"/> says so - a stream that begins as a mark does is then decoded as the mark says, the mark
    /// dropped - as .NET's own reader of a child's output reads it.
    /// </summary>
    /// <param name="Encoding">What its bytes are decoded as.</param>
    /// <param name="Marks">Whether a byte order mark at its start is read as one.</param>
    internal sealed record StreamDecoding(Encoding Encoding, bool Marks);

    /// <summary>A child's stream read as .NET reads a child's output: as UTF-8, a byte order mark at its start read as one.</summary>
    internal static readonly StreamDecoding AsDotNetReadsIt = new(Utf8NoBom, Marks: true);

    /// <summary>
    /// How the child's standard output is read: under the encoding the caller named, exactly, from its first byte - a reader
    /// .NET makes for a child takes bytes that begin as a byte order mark does for the mark, drops them and decodes the rest
    /// as the mark says, which turns the output of a caller that reads bytes through Latin-1 into other bytes. The encoding
    /// named has no mark of its own, refused otherwise, so none is dropped. Text read as UTF-8, the caller naming none, is
    /// read as .NET reads it (<see cref="AsDotNetReadsIt"/>).
    /// </summary>
    private static StreamDecoding OutputDecoding(ProcessRequest request)
        => request.StandardOutputEncoding is { } exact ? new(exact, Marks: false) : AsDotNetReadsIt;

    /// <summary>
    /// The pipe a <see cref="StreamCapture"/> reads, each read of it given a token a look ends: a read a look ended has taken
    /// nothing - the runtime ends a read that waits only before it takes a byte, on Windows the system's read of a synchronous
    /// pipe and on Linux and macOS its own - and the pipe is asked, no read waiting on it, what it holds
    /// (<see cref="PipeBytes.HeldEmpty"/>). Holding nothing while something still holds it open, it is settled: every read
    /// from then on answers the stream's end, so a reader drains what it already decoded and stops. Holding anything, or let
    /// go of by every writer, it is read again.
    /// </summary>
    /// <param name="pipe">The child's stream, as the process gives it; never closed here, the process owns it.</param>
    /// <param name="handle">The pipe under it, which a look asks; <see langword="null"/> where it is no pipe, and no look ends its reads.</param>
    private sealed class LookedPipe(Stream pipe, System.Runtime.InteropServices.SafeHandle? handle) : Stream
    {
        /// <summary>
        /// What the read that waits was given: ended by a look, and replaced once the pipe has been asked. Never disposed: it
        /// holds no timer and no wait handle, and a look may still be ending one replaced - a look that ends a replaced one
        /// is lost, and the next look ends the read it missed.
        /// </summary>
        private volatile CancellationTokenSource _look = new();

        private volatile bool _settled;

        /// <summary>Whether a look found the pipe holding nothing while something still held it open.</summary>
        public bool Settled => _settled;

        /// <summary>
        /// Ends the read that waits, where the pipe can be asked; a look between two reads ends the next. Its reader is told
        /// on a pool thread, never on the looker's: the read it ends goes on reading from there.
        /// </summary>
        public void Look()
        {
            if (handle is not null)
            {
                _ = _look.CancelAsync();
            }
        }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            while (!_settled)
            {
                var looked = _look.Token;

                try
                {
                    return await pipe.ReadAsync(buffer, looked).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (looked.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
                {
                    // Ended by a look before it took a byte: no read waits on the pipe, so what it holds is asked.
                    _settled = PipeBytes.HeldEmpty(handle!);
                    _look = new();
                }
            }

            return 0;
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
            => ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        /// <summary>Refused: a look ends only a read made through <see cref="ReadAsync(Memory{byte}, CancellationToken)"/>, the one a capture makes.</summary>
        public override int Read(byte[] buffer, int offset, int count)
            => throw new NotSupportedException("a child's pipe is read only through a read a look can end");

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException("a pipe has no length");

        public override long Position
        {
            get => throw new NotSupportedException("a pipe has no position");
            set => throw new NotSupportedException("a pipe has no position");
        }

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException("a pipe has no position");

        public override void SetLength(long value) => throw new NotSupportedException("a pipe has no length");

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException("a child's output is only read");
    }

    /// <summary>A stream as it was read: what is kept of it, and what its line handler raised, where it raised anything.</summary>
    internal sealed record Captured(string Text, ExceptionDispatchInfo? Failed);

    /// <summary>
    /// What the line handlers raised, each to be said: none where neither failed; the failure where one did, or where both
    /// raised the same - of one type, saying one thing, as one reason met on each stream does; and both where they differ,
    /// since one said and the other lost would send whoever reads it after half the trouble.
    /// </summary>
    /// <param name="output">What the output's handler raised, or <see langword="null"/>.</param>
    /// <param name="error">What the error output's handler raised, or <see langword="null"/>.</param>
    private static ExceptionDispatchInfo[] HandlerFailures(ExceptionDispatchInfo? output, ExceptionDispatchInfo? error)
    {
        if (output is { SourceException: var first } && error is { SourceException: var second }
            && (first.GetType() != second.GetType() || !string.Equals(first.Message, second.Message, StringComparison.Ordinal)))
        {
            return [output, error];
        }

        return (output ?? error) is { } one ? [one] : [];
    }

    /// <summary>
    /// Raises what the line handlers raised (<see cref="HandlerFailures"/>), where the run ended otherwise than at its
    /// caller's stop: one as it was raised, and two together by the one maker of several raised together
    /// (<see cref="KnownCauses.Together"/>), so what they come to is read as every other end met beside another is: a
    /// failure of a file on each - a full disk, a pipe that closed - ends in a file failure's code, both said, and a defect
    /// among them is raised together with the other, read as the defect it is.
    /// </summary>
    /// <param name="failed">What the handlers raised.</param>
    private static void RaiseHandlerFailures(ExceptionDispatchInfo[] failed)
    {
        if (failed.Length > 1)
        {
            throw KnownCauses.Together([.. failed.Select(each => each.SourceException)]);
        }

        failed.FirstOrDefault()?.Throw();
    }

    /// <summary>
    /// Raises <paramref name="stop"/>, the stop of a run its caller gave up on, with what the line handlers raised
    /// (<paramref name="failed"/>) said after it: the stop alone where none failed, else the stop first and each failure
    /// beside it, raised together by the one maker of several raised together (<see cref="KnownCauses.Together"/>) - so the
    /// run ends as a stop does, every failure said, the stop read back by whoever reads the end it began as
    /// (<see cref="KnownCauses.FirstEnd"/>), what it could not reach or end with it.
    /// </summary>
    /// <param name="stop">The caller's stop.</param>
    /// <param name="failed">What the handlers raised.</param>
    [DoesNotReturn]
    private static void StopBeside(ProcessStoppedException stop, ExceptionDispatchInfo[] failed)
        => throw (failed.Length == 0 ? stop : KnownCauses.Together([stop, .. failed.Select(each => each.SourceException)]));

    /// <summary>
    /// Writes a child's whole input, then closes it when <paramref name="close"/> is set, which is how the
    /// child learns there is no more to read.
    /// </summary>
    /// <remarks>
    /// Written on a thread of its own: a writer writes as it makes what it writes, for as long as the child takes to read
    /// it. An input that could not be written whole is closed whatever <paramref name="close"/> says - a child holding its
    /// input open waits for the rest of it, which would never come - and what stopped it, where that was not the child
    /// ceasing to read, is raised once the child has gone: the system's abort of a write among it
    /// (<see cref="KnownCauses.FileFailure"/>), which says nothing of the child - unless the child is already ended or in its
    /// exit, whose result is kept as that of one that ceased to read. An input held open is then written
    /// <paramref name="beat"/> and <paramref name="lines"/>, where they are given, until <paramref name="exited"/> says the
    /// child has gone - or the lines end (<see cref="ChildLines.End"/>), when it is closed after the last of them, so the
    /// child reads its end.
    /// </remarks>
    /// <param name="writer">The child's input.</param>
    /// <param name="input">What is written to it, or <see langword="null"/> where nothing is.</param>
    /// <param name="close">Whether it is closed once written.</param>
    /// <param name="beat">What is written again and again on an input held open, or <see langword="null"/>.</param>
    /// <param name="lines">What else is written on an input held open, as it comes, or <see langword="null"/>.</param>
    /// <param name="going">Whether the child is ended or in its exit, as the system says it the moment it is asked (<see cref="ProcessGoing"/>).</param>
    /// <param name="exited">Cancelled once the child has been seen to exit.</param>
    /// <returns>
    /// Why the beat, or a line, could not be written while the child was still running - the first that could not - or
    /// <see langword="null"/> where each could. Where the child no longer takes its input, nothing more is written to it and
    /// it is closed, which is said beside why (<see cref="BeatLoss.Ended"/>); where the system aborted or denied the one
    /// write, the next go on after it. The reason is handed back,
    /// because a beat that fails without a word leaves whoever started the child with nothing to say why its far end gave
    /// this process up.
    /// </returns>
    internal static async Task<BeatLoss?> WriteInputAsync(
        StreamWriter writer,
        ChildInput? input,
        bool close,
        InputBeat? beat,
        ChildLines? lines,
        Func<bool> going,
        CancellationToken exited)
    {
        var whole = false;
        BeatLoss? beatLost = null;
        var linesEnded = false;

        try
        {
            if (input is not null)
            {
                await Task.Run(() => input.WriteTo(writer.BaseStream, exited)).ConfigureAwait(false);
            }

            await writer.BaseStream.FlushAsync().ConfigureAwait(false);
            whole = true;

            if (!close && (beat is not null || lines is not null))
            {
                (beatLost, linesEnded) = await GoOnAsync(writer.BaseStream, beat, lines, going, exited).ConfigureAwait(false);
            }
        }
        catch (IOException)
        {
            // The child stopped reading, typically by exiting without needing all of it. What it
            // did is reported by its exit code and its output, not by the pipe it left behind.
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            // The system aborted or denied a write, which says nothing of the child, so it is asked of the system. One
            // ended, or in its exit, is reported as one that stopped reading is; one still running was given less than it
            // was to be, and what it makes of that is no result.
            if (!going())
            {
                throw;
            }
        }
        finally
        {
            if (close || !whole || beatLost is not null || linesEnded)
            {
                CloseQuietly(writer);
            }
        }

        return beatLost;
    }

    /// <summary>
    /// Writes to <paramref name="input"/>, until <paramref name="exited"/> or <paramref name="lines"/> end, <paramref name="beat"/>
    /// each time its interval passes and each of <paramref name="lines"/> as it comes, a whole line at a time.
    /// </summary>
    /// <returns>
    /// Why the first that could not be written to a child that was still running could not, and whether the child took no
    /// more, or <see langword="null"/> where every one was written; and whether the lines ended, after the last of them was
    /// written, so the input is to be closed.
    /// </returns>
    private static async Task<(BeatLoss? Lost, bool LinesEnded)> GoOnAsync(Stream input, InputBeat? beat, ChildLines? lines, Func<bool> going, CancellationToken exited)
    {
        BeatLoss? lost = null;
        var cut = false;

        try
        {
            var due = beat is null ? null : Task.Delay(beat.Every, exited);
            var next = lines?.NextAsync(exited);

            while (true)
            {
                ChildLine line;

                if (next is not null && (due is null || await Task.WhenAny(next, due).ConfigureAwait(false) == next))
                {
                    if (await next.ConfigureAwait(false) is not { } written)
                    {
                        // The lines have ended: nothing more is written, its beat neither, and the child reads its input's end.
                        return (lost, true);
                    }

                    line = written;
                    next = lines!.NextAsync(exited);
                }
                else
                {
                    await due!.ConfigureAwait(false);
                    line = new ChildLine(beat!.Line, null);
                    due = Task.Delay(beat.Every, exited);
                }

                try
                {
                    // What the input took of a line whose write was cut short is ended first, by a space and the line's end:
                    // a line of its own, which no reader of whole lines takes for the one lost, or runs into the next.
                    await input.WriteAsync(Utf8NoBom.GetBytes((cut ? " \n" : string.Empty) + (line.Text is { } text ? text + "\n" : string.Empty)), exited).ConfigureAwait(false);

                    // Written as it is made, on a thread of its own, as the child's first input is: for as long as the child takes
                    // to read it, which is what holds back whoever writes the next.
                    if (line.Input is { } made)
                    {
                        await Task.Run(() => made.WriteTo(input, exited), CancellationToken.None).ConfigureAwait(false);
                    }

                    await input.FlushAsync(exited).ConfigureAwait(false);
                    cut = false;
                }
                catch (IOException ex)
                {
                    // Its input no longer takes anything: whatever held it has closed it. Asked of the system now, and never
                    // waited on: a child whose input closed with its exit is already marked as exiting, and lost no beat;
                    // one that closed its input and runs on has stopped hearing this process.
                    return (going() ? lost : new BeatLoss(lost?.Why ?? ex.Message, Ended: true), false);
                }
                catch (Exception ex) when (KnownCauses.FileFailure(ex))
                {
                    // The system aborted or denied this one write, which says nothing of the child: asked of the system as
                    // above. A child still running lost this line, which is said, and is written the next ones as they come.
                    if (going())
                    {
                        return (lost, false);
                    }

                    lost ??= new BeatLoss(ex.Message, Ended: false);
                    cut = true;
                }
            }
        }
        catch (Exception ex) when (KnownCauses.Stop(ex) || ex is ObjectDisposedException)
        {
            // The child has gone, and its input with it.
            return (lost, false);
        }
    }

    private static void CloseQuietly(StreamWriter writer)
    {
        try
        {
            writer.Close();
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            // Closing flushes, and the pipe can already be gone because the child exited; it is closed whatever the flush met.
        }
    }
}

/// <summary>
/// A directory a PATH lists, as the walk of a PATH reads it (<see cref="ProcessRunner.WholeDirectories"/>).
/// </summary>
/// <param name="Entry">The entry, as the PATH holds it - quotes and all, an empty one empty - not the directory it means, which a reason names it by (<see cref="ProcessRunner.EntrySaid"/>).</param>
/// <param name="Whole">The directory it leads to, whole; none where it is passed by or is no path at all.</param>
/// <param name="PassedBy">Whether it is no whole path and where the program found starts is not known or cannot be read, so it is passed by.</param>
internal readonly record struct PathEntry(string Entry, string? Whole, bool PassedBy);
