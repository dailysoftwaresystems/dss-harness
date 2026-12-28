using System.ComponentModel;
using System.Globalization;
using System.IO.Pipes;
using System.Text;
using DssHarness.Core.Execution;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Results;
using DssHarness.Core.Waiting;

namespace DssHarness.Core.Processes;

/// <summary>
/// The step in starting a process that puts it where it is contained first: the tool runs itself as
/// <c>contain-exec</c>, which joins the container asked for and then becomes, or starts, the program -
/// so no child is ever outside its container for an instant, which a child put in after its start
/// would be.
/// </summary>
/// <remarks>
/// <para>
/// Not a command anyone uses: nobody types it, help does not list it, and no host is ever asked to
/// run it. The process runner starts it, as the one way it has of placing a contained child, and
/// reads the child through it as through any other: on Linux and macOS the process becomes the
/// program under the same id; on Windows it hands the streams it was given on to the program, waits,
/// and ends with the program's own code.
/// </para>
/// <para>
/// On Linux and macOS full containment is a session and group of one's own (<c>setsid</c>); on
/// Windows it is the job object the engine made and named. The group alone - apart from the
/// terminal, within the session - is the lesser level, asked for by name. A program that is to ignore an interruption and
/// stay at the terminal (<see cref="IgnoringOption"/>) is put in neither.
/// </para>
/// <para>
/// Whether the program started is said on a channel of the process runner's own, never on the
/// program's streams or in an exit code a program could end with too: the step connects to it, waits for the process
/// runner to say it has taken the connection (<see cref="Taken"/>) - so whatever the step says comes after its connection
/// was taken, and a step that ended with its connection not taken said nothing, however late the system hands the
/// process runner a connection made just before that end -
/// says what failed where anything did, and says the program is placed just before it is become or
/// once it is started - on Linux and macOS with its own start, which the program it becomes keeps, so the process
/// runner records what tells the child from a later process however soon the program ends. The channel closes with the
/// step's own end - or, on Linux and macOS, as the
/// program is become, the connection being one no program inherits - so a channel that said the
/// program was placed and closed with nothing more is a program that runs.
/// </para>
/// <para>
/// Asked for a UTF-8 console alone (<see cref="Utf8Option"/>, and no other of its options), on Windows, it stands inside
/// what isolates the program, which was placed already and may have a console of its own there, that nothing outside can
/// change: measured, MXC's container gives it one, in the system's own code page. Nothing listens there, so what fails is
/// said on the error stream.
/// </para>
/// </remarks>
public static class ContainExec
{
    /// <summary>The step's name, as the process runner starts it by.</summary>
    public const string CommandName = "contain-exec";

    /// <summary>The option naming the Windows job object to join.</summary>
    public const string JobOption = "--job";

    /// <summary>
    /// The option naming the Windows job object the program is counted in, joined after <see cref="JobOption"/>'s, whose it
    /// becomes a part of: what one operation's children take together (<see cref="ChildrenMemory"/>). It ends nothing, and
    /// a program that cannot join it runs uncounted.
    /// </summary>
    public const string CountedOption = "--counted";

    /// <summary>The option asking for a process group of one's own, apart from the terminal.</summary>
    public const string GroupOption = "--group";

    /// <summary>
    /// The option asking that the program ignore an interruption, on Linux and macOS, and stay where its starter is - in its
    /// session, its group and at its terminal: no container at all (<see cref="ProcessRequest.IgnoresInterruption"/>).
    /// </summary>
    public const string IgnoringOption = "--ignore-interruption";

    /// <summary>The option asking the program become inside Landlock's scope of abstract sockets and signals, on Linux (<see cref="Landlock.Scope"/>).</summary>
    public const string ScopeOption = "--scope";

    /// <summary>
    /// The option asking that the console the program is started in be UTF-8, on Windows: the step's own too, which the
    /// process runner gave it for the program alone (<see cref="ProcessRequest.Utf8Console"/>).
    /// </summary>
    public const string Utf8Option = "--utf8";

    /// <summary>The option naming the channel the step says whether the program started on.</summary>
    public const string StatusOption = "--status";

    /// <summary>
    /// The option naming the process that started the step, by its id: the process runner, which listens on the channel
    /// for as long as it lives, so the step waits to reach the channel for as long as its starter does.
    /// </summary>
    public const string StarterOption = "--starter";

    /// <summary>
    /// The variable that says whether a .NET process listens for a debugger and for tools. On Linux and macOS it listens on
    /// files in its temporary folder, which its own end takes away; a step that becomes its program has no such end, and
    /// would leave them. So the process runner starts the step with it off (<see cref="NoDiagnostics"/>), and none is made.
    /// </summary>
    internal const string DiagnosticsVariable = "DOTNET_EnableDiagnostics";

    /// <summary>The value of <see cref="DiagnosticsVariable"/> that makes a .NET process listen on nothing.</summary>
    internal const string NoDiagnostics = "0";

    /// <summary>
    /// The option that gives the value <see cref="DiagnosticsVariable"/> has for the program, on Linux and macOS, which the step
    /// puts back before it becomes it; not given where the program has none.
    /// </summary>
    public const string DiagnosticsOption = "--diagnostics";

    /// <summary>What separates the step's own options from the program and its arguments.</summary>
    public const string Separator = "--";

    /// <summary>
    /// The code the step ends with where it did not start the program. Never read as the program's: the
    /// channel says why the program did not start, and a refusal of the step's own command line is said
    /// on the error stream.
    /// </summary>
    public const int Failed = HarnessExit.InternalError;

    /// <summary>
    /// The byte the process runner writes on the channel once it has taken the step's connection, and the step waits for
    /// before it says anything: what makes "ended with its connection not taken" mean "said nothing".
    /// </summary>
    internal const byte Taken = 0x06;

    /// <summary>The line that says the program is placed and about to be become, or started.</summary>
    private const string PlacedLine = "placed";

    /// <summary>The word a line that says what failed begins with.</summary>
    private const string FailedWord = "failed";

    /// <summary>
    /// The word the line that says the handle the step created the program with begins with, on Windows, before the
    /// placed line: the value the process runner copies it out of the step by.
    /// </summary>
    private const string ProgramWord = "program";

    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    /// <summary>What the step was doing when it failed.</summary>
    internal enum Stage
    {
        /// <summary>Making a session and group of its own.</summary>
        Session,

        /// <summary>Joining a group of its own.</summary>
        Group,

        /// <summary>Ignoring an interruption.</summary>
        Ignoring,

        /// <summary>Joining the job object named.</summary>
        Job,

        /// <summary>Entering Landlock's scope of abstract sockets and signals.</summary>
        Scope,

        /// <summary>Making the program's console UTF-8.</summary>
        Console,

        /// <summary>Starting, or becoming, the program.</summary>
        Start,
    }

    /// <summary>
    /// Runs the step in this process: puts it where it is asked to be contained, then becomes, or
    /// starts and waits for, <paramref name="program"/>.
    /// </summary>
    /// <param name="job">The name of the Windows job object to join, for full containment there.</param>
    /// <param name="counted">The name of the Windows job object the program is counted in, joined after <paramref name="job"/>; none for none.</param>
    /// <param name="group">Whether a process group of one's own is the containment asked for, apart from the terminal alone.</param>
    /// <param name="ignoring">Whether the program ignores an interruption and is contained by nothing, on Linux and macOS.</param>
    /// <param name="scope">Whether the program is become inside Landlock's scope of abstract sockets and signals, on Linux.</param>
    /// <param name="utf8">Whether the program's console is made UTF-8, on Windows.</param>
    /// <param name="diagnostics">The value <see cref="DiagnosticsVariable"/> has for the program, on Linux and macOS; <see langword="null"/> for none.</param>
    /// <param name="status">The name of the channel the process runner reads the start from.</param>
    /// <param name="starter">The process that started the step, by its id: the process runner, which listens on the channel.</param>
    /// <param name="program">The program, by its resolved path.</param>
    /// <param name="arguments">The program's arguments.</param>
    /// <param name="error">
    /// Where a refusal of the step's own command line is said, and its wait for the channel told every five minutes
    /// (<see cref="Waits.SaidEvery"/>): before the program starts, the step's streams are its own.
    /// </param>
    /// <returns>The program's own exit code, or <see cref="Failed"/> where the step did not start it.</returns>
    public static int Run(string? job, string? counted, bool group, bool ignoring, bool scope, bool utf8, string? diagnostics, string? status, int? starter, string program, IReadOnlyList<string> arguments, TextWriter error)
    {
        ArgumentNullException.ThrowIfNull(program);
        ArgumentNullException.ThrowIfNull(arguments);
        ArgumentNullException.ThrowIfNull(error);

        if (job is not null && group)
        {
            error.WriteLine($"contain-exec was asked for both '{JobOption}' and '{GroupOption}'; it takes one.");
            return Failed;
        }

        if (ignoring && (job is not null || group))
        {
            error.WriteLine($"contain-exec was asked for '{IgnoringOption}' and a container, which keeps an interruption from the program already; it takes one.");
            return Failed;
        }

        if (job is { Length: 0 })
        {
            error.WriteLine($"contain-exec was asked for a job with no name; '{JobOption}' takes the name the process runner gave it.");
            return Failed;
        }

        // The console alone: there is no channel inside what isolates the program, and nothing to place.
        if (utf8 && !group && !ignoring && !scope && (job, status, starter) is (null, null, null))
        {
            return IsWhole(program, error) ? Containment.InUtf8Console(program, arguments, error) : Failed;
        }

        if (string.IsNullOrEmpty(status))
        {
            error.WriteLine($"contain-exec was given no '{StatusOption}'; it takes the channel the process runner reads the start from.");
            return Failed;
        }

        if (Containment.Refusal(job, group, ignoring) is { } refused)
        {
            error.WriteLine(refused);
            return Failed;
        }

        if (!IsWhole(program, error))
        {
            return Failed;
        }

        if (starter is not > 0)
        {
            error.WriteLine($"contain-exec was given no '{StarterOption}'; it takes the id of the process runner that started it.");
            return Failed;
        }

        StartStatus? channel;

        try
        {
            channel = StartStatus.Reach(status, StarterLives(starter.Value), told => error.WriteLine($"{CommandName}: {told.Line()}"), TimeProvider.System);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            error.WriteLine($"contain-exec could not reach the channel '{status}' it says the start on: {ReportText.Sentence(ex.Message)}");
            return Failed;
        }

        if (channel is null)
        {
            error.WriteLine(StarterEndedLine(status, starter.Value));
            return Failed;
        }

        return PlacedOn(channel, program, said => Containment.Place(job, counted, group, ignoring, scope, utf8, diagnostics, program, arguments, said, error), error);
    }

    /// <summary>
    /// Places and starts <paramref name="program"/> as <paramref name="place"/> does, saying how far it got on
    /// <paramref name="channel"/>, which is closed as it ends; a start given up for a line that could not be said there is
    /// the step's own failure, said on <paramref name="error"/>, since the process runner did not hear it.
    /// </summary>
    /// <param name="channel">The channel, reached and taken.</param>
    /// <param name="program">The program, as it is named where its start is given up.</param>
    /// <param name="place">Places and starts it, and answers the code the step ends with.</param>
    /// <param name="error">Where a start given up is said.</param>
    /// <returns>What <paramref name="place"/> answers, or <see cref="Failed"/> where the start was given up.</returns>
    internal static int PlacedOn(StartStatus channel, string program, Func<StartStatus, int> place, TextWriter error)
    {
        using (channel)
        {
            try
            {
                return place(channel);
            }
            catch (StartUnsaidException ex)
            {
                error.WriteLine($"contain-exec gave up the start of '{program}': {ReportText.Sentence(ex.Message)}");
                return Failed;
            }
        }
    }

    /// <summary>
    /// Whether <paramref name="program"/> is a whole path, said on <paramref name="error"/> where it is not. Nothing is
    /// looked up here: a name would be found on a PATH the process runner never chose, and started by rules no other start
    /// follows.
    /// </summary>
    private static bool IsWhole(string program, TextWriter error)
    {
        if (Path.IsPathFullyQualified(program))
        {
            return true;
        }

        error.WriteLine($"contain-exec was given '{program}', which is no whole path; the process runner names every program by its whole path.");
        return false;
    }

    /// <summary>What the step says where its starter ended before the step reached the channel it listened on.</summary>
    /// <param name="status">The channel.</param>
    /// <param name="starter">The starter's id.</param>
    internal static string StarterEndedLine(string status, int starter)
        => string.Create(CultureInfo.InvariantCulture, $"contain-exec could not reach the channel '{status}' it says the start on: the process {starter} that started it, and listened on it, has ended.");

    /// <summary>
    /// Whether the process <paramref name="starter"/> - the step's starter, alive as the step begins - still lives: the
    /// process it is, told from a later holder of its id by its start, read now.
    /// </summary>
    private static Func<bool> StarterLives(int starter)
    {
        var identity = new ProcessIdentity(new HostPlatform());
        var stamp = identity.StampOf(starter);

        return () => identity.IsAlive(starter, stamp);
    }

    /// <summary>What the step said on its channel, as the process runner reads it.</summary>
    /// <param name="text">Everything the channel carried, to its end.</param>
    internal static StartHeard Heard(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        var placed = false;
        string? started = null;
        long? program = null;

        foreach (var line in LineSplitter.LinesOf(text).Select(line => line.Trim()).Where(line => line.Length > 0))
        {
            var words = line.Split(' ');

            if (words is [PlacedLine] or [PlacedLine, _])
            {
                placed = true;
                started = words is [_, var stamp] ? stamp : null;
                continue;
            }

            if (words is [ProgramWord, var value] && long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var handle))
            {
                program = handle;
                continue;
            }

            if (words is [FailedWord, var stage, var code]
                && Enum.TryParse<Stage>(stage, ignoreCase: true, out var failed)
                && int.TryParse(code, CultureInfo.InvariantCulture, out var number))
            {
                return new StartHeard(placed, failed, number, started) { Program = program };
            }
        }

        return new StartHeard(placed, null, 0, started) { Program = program };
    }

    /// <summary>
    /// The system's error of a step that died for want of memory before it could say anything on its channel, or
    /// <see langword="null"/> where it ended of anything else: read from the code Windows ends such a process with - no memory
    /// (0xC0000017), the commit limit (0xC000012D), no quota (0xC0000044) - and, on every system, from what the runtime
    /// writes as it cannot begin or go on without memory: its own error for that, 0x8007000E, or "Out of memory".
    /// </summary>
    /// <param name="exitCode">The code the step ended with.</param>
    /// <param name="said">The first line of its error stream.</param>
    internal static Win32Exception? NoMemory(int exitCode, string said)
    {
        ArgumentNullException.ThrowIfNull(said);

        return (OperatingSystem.IsWindows() && unchecked((uint)exitCode) is 0xC0000017 or 0xC000012D or 0xC0000044 or 0x8007000E)
            || said.Contains("0x8007000E", StringComparison.OrdinalIgnoreCase)
            || said.StartsWith("Out of memory", StringComparison.OrdinalIgnoreCase)
            ? new Win32Exception(OperatingSystem.IsWindows() ? 14 : 12)
            : null;
    }

    /// <summary>What the step was doing at <paramref name="stage"/>, as a sentence that says it could not names it.</summary>
    internal static string Doing(Stage stage) => stage switch
    {
        Stage.Session => "start a session of its own",
        Stage.Group => "join a group of its own",
        Stage.Ignoring => "ignore an interruption",
        Stage.Job => "join the job object that contains it",
        Stage.Scope => "enter Landlock's scope of abstract sockets and signals",
        Stage.Console => "make its console UTF-8",
        _ => "start it",
    };

    /// <summary>What a step said of a start: whether the program was placed, and what failed, where anything did.</summary>
    /// <param name="Placed">Whether the step said the program was placed.</param>
    /// <param name="Failure">What the step was doing when it failed, or <see langword="null"/> where it said no failure.</param>
    /// <param name="Code">The failure's number, as the system gave it to the step: an error number on Linux and macOS, a system error code on Windows.</param>
    /// <param name="Started">The leader's start, as the step that placed it read its own; <see langword="null"/> where it said none.</param>
    internal sealed record StartHeard(bool Placed, Stage? Failure, int Code, string? Started = null)
    {
        /// <summary>The failure as the system words its number, where there was one.</summary>
        public string Reason => new Win32Exception(Code).Message;

        /// <summary>
        /// The value of the handle the step created the program with, in the step, on Windows: what the process runner
        /// copies it out of the step by (<see cref="Containment.CopiedFrom"/>); <see langword="null"/> where it said none.
        /// </summary>
        public long? Program { get; init; }
    }

    /// <summary>
    /// A line of the step's could not be said on its channel though the process runner still reads it: the system aborted or
    /// denied the write (<see cref="StartStatus"/>). The process runner, which did not hear it, takes the program for one
    /// not started, so the step starts none, and ends the one it started.
    /// </summary>
    /// <param name="line">The line.</param>
    /// <param name="innerException">What the write raised.</param>
    internal sealed class StartUnsaidException(string line, Exception innerException)
        : Exception($"'{line}' could not be said to the process runner: {innerException.Message}", innerException);

    /// <summary>The step's end of the channel: one line said for each thing it has to say, and closed as it ends.</summary>
    internal sealed class StartStatus : IDisposable
    {
        private readonly Stream _pipe;
        private bool _closed;

        /// <summary>The step's end of a channel reached and taken (<see cref="Reach"/>); or a test's.</summary>
        /// <param name="pipe">The channel.</param>
        internal StartStatus(Stream pipe)
        {
            _pipe = pipe;
        }

        /// <summary>
        /// Reaches the channel <paramref name="name"/> names, which only this user's processes can open, for as long as
        /// its starter lives: the process runner listens on it before it starts the step, so a step not yet through - a
        /// machine too busy to schedule it, a disk that stalls - waits, looking again every second
        /// (<see cref="Waits.LooksAgainEvery"/>) and told every five minutes, and gives up only once the starter has
        /// ended and nobody can listen on it any more. Reached, it waits for the process runner to say it has taken the
        /// connection (<see cref="Taken"/>) - for as long as that takes, the channel closing ending the wait where the
        /// process runner gave the start up or has gone - and only then is anything said on it.
        /// </summary>
        /// <param name="name">The channel.</param>
        /// <param name="starterLives">Whether the process that started the step, and listens on the channel, still lives.</param>
        /// <param name="tell">Told of the wait every five minutes.</param>
        /// <param name="clock">What the wait is told by: the system's, or a test's.</param>
        /// <returns>The channel reached and its connection taken; <see langword="null"/> where the starter ended first.</returns>
        /// <exception cref="IOException">The channel closed before its connection was said taken, or said something else.</exception>
        public static StartStatus? Reach(string name, Func<bool> starterLives, Action<WaitTold> tell, TimeProvider clock)
        {
            ArgumentNullException.ThrowIfNull(starterLives);

            var reached = Waits.ForAsync(
                cancellationToken => ReachingAsync(name, starterLives, cancellationToken),
                new WaitWatch($"the channel '{name}' it says the start on", tell, null, clock),
                CancellationToken.None).GetAwaiter().GetResult();

            return reached.Value;
        }

        /// <summary>Reaches the channel in slices of a second, while the starter lives, and waits for its connection to be said taken.</summary>
        private static async Task<StartStatus?> ReachingAsync(string name, Func<bool> starterLives, CancellationToken cancellationToken)
        {
            var slice = (int)Waits.LooksAgainEvery.TotalMilliseconds;

            while (true)
            {
                var pipe = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.CurrentUserOnly);

                try
                {
                    await pipe.ConnectAsync(slice, cancellationToken).ConfigureAwait(false);
                }
                catch (TimeoutException)
                {
                    await pipe.DisposeAsync().ConfigureAwait(false);

                    if (!starterLives())
                    {
                        return null;
                    }

                    continue;
                }
                catch
                {
                    await pipe.DisposeAsync().ConfigureAwait(false);
                    throw;
                }

                try
                {
                    var taken = new byte[1];

                    // The channel's own end is what ends this wait where no word comes: the process runner gave the start
                    // up, or has gone.
                    return await pipe.ReadAsync(taken, cancellationToken).ConfigureAwait(false) switch
                    {
                        0 => throw new IOException("the process runner closed it before it took the connection"),
                        _ when taken[0] != Taken => throw new IOException($"the process runner said {taken[0]} where it says it took the connection"),
                        _ => new StartStatus(pipe),
                    };
                }
                catch
                {
                    await pipe.DisposeAsync().ConfigureAwait(false);
                    throw;
                }
            }
        }

        /// <summary>
        /// Says the program is placed: about to be become, or started - with <paramref name="started"/>, the start of the
        /// process that becomes it, where it is read.
        /// </summary>
        /// <param name="started">This process's start, as a stamp holds it, or <see langword="null"/> where none is said.</param>
        public void Placed(string? started = null)
            => Say(started is { Length: > 0 } stamp && !stamp.Any(char.IsWhiteSpace) ? $"{PlacedLine} {stamp}" : PlacedLine);

        /// <summary>
        /// Says the handle this process created the program with, on Windows, by its value here - held for as long as the
        /// step stands - so the process runner copies it out of this process, holding every right the program was created
        /// with, before the program can refuse it any (<see cref="Containment.CopiedFrom"/>). Said before the program is
        /// said placed.
        /// </summary>
        /// <param name="handle">The handle's value in this process.</param>
        public void Program(IntPtr handle)
            => Say(string.Create(CultureInfo.InvariantCulture, $"{ProgramWord} {handle.ToInt64()}"));

        /// <summary>Says what failed, by the stage and the number the system gave.</summary>
        public void Failed(Stage stage, int code)
            => Say(string.Create(CultureInfo.InvariantCulture, $"{FailedWord} {stage.ToString().ToLowerInvariant()} {code}"));

        /// <summary>Closes the channel; closing it again changes nothing.</summary>
        public void Dispose()
        {
            if (_closed)
            {
                return;
            }

            _closed = true;
            _pipe.Dispose();
        }

        /// <summary>
        /// Writes one line and flushes it. A channel the process runner has stopped reading takes
        /// nothing: the step's own end is how it learns the rest.
        /// </summary>
        /// <exception cref="StartUnsaidException">The system aborted or denied the write, the process runner still reading.</exception>
        private void Say(string line)
        {
            if (_closed)
            {
                return;
            }

            try
            {
                var bytes = Utf8NoBom.GetBytes(line + "\n");
                _pipe.Write(bytes);
                _pipe.Flush();
            }
            catch (IOException)
            {
                // Read by nobody now: the process runner gave up on this start.
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
            {
                // The process runner still reads, and did not hear it: passed over, the program would run as one that the
                // process runner says never started.
                throw new StartUnsaidException(line, ex);
            }
        }
    }
}
