using System.Buffers;
using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Json;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;

namespace DssHarness.Core.Hosts;

/// <summary>
/// What one DssHarness asks the DssHarness on a host, and what it answers. A request travels as one
/// line of JSON on the host's standard input, so no argument ever passes through a shell. The machine that
/// asked then holds that input open until the host has finished, and answers there what the command asks it
/// (<see cref="AnswerLine"/>): its end means the machine that asked has gone, and the host cancels whatever the
/// request started.
/// </summary>
public static class HostAgentProtocol
{
    /// <summary>The hidden command a host serves requests with.</summary>
    public const string CommandName = "host-agent";

    /// <summary>
    /// The option that has a host report a defect of its own with its stack trace, and that a leg's command run there
    /// takes to show its steps' output, as <c>-v</c> does here.
    /// </summary>
    public const string VerboseOption = "--verbose";

    /// <summary>
    /// The protocol version. Both ends are the same build by the time a run request is sent, so a
    /// difference is a defect rather than something to negotiate.
    /// </summary>
    /// <remarks>
    /// Raised whenever a request or an answer changes shape. A host reads the version before anything
    /// else, so one on another build refuses a request as coming from another protocol, naming both
    /// and its own version. With the number left as it was, the same host refuses the request over
    /// whichever field it happens not to know, which says nothing about why.
    /// </remarks>
    public const int Version = 18;

    /// <summary>
    /// How often, in seconds, the machine that asked writes <see cref="BeatLine"/> on the input it holds open while a run
    /// request is served: what every request says of itself, unless it says otherwise.
    /// </summary>
    public const int BeatSeconds = 15;

    /// <summary>
    /// How many beats in a row a host lets pass unheard before it takes the machine that asked to have gone, and cancels
    /// what the request started: enough that a connection stalled for a moment, or a machine busy for one, loses no run.
    /// </summary>
    public const int BeatsMissed = 8;

    /// <summary>
    /// How many times a host looks at the silence on a request's input in the time it lets pass: so a run is cancelled
    /// within that time and a quarter of it of the last beat heard, never sooner than the time itself.
    /// </summary>
    public const int SilenceLooks = 4;

    /// <summary>What a beat writes: anything read on the input counts as one, and this says what it is to whoever reads a capture.</summary>
    public const string BeatLine = CommandName + ": beat";

    /// <summary>
    /// The beat the machine that asked writes for <paramref name="request"/> while it holds its input open, as the request
    /// says it will; <see langword="null"/> where the request says it writes none.
    /// </summary>
    /// <param name="request">The request.</param>
    public static InputBeat? BeatOf(HostAgentRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        return request.BeatSeconds > 0 ? new InputBeat(TimeSpan.FromSeconds(request.BeatSeconds), BeatLine) : null;
    }

    /// <summary>
    /// How requests and answers are written. Dictionaries and lists are read with the converters
    /// configuration is read with, so an emulator arrives on a host as config.json declared it: its
    /// names compared ignoring case, and no list holding a null.
    /// </summary>
    public static JsonSerializerOptions JsonOptions { get; } = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        RespectNullableAnnotations = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,

        // At any depth (JsonDepth): a request is refused for what its own shape cannot hold, never for how deep it nests.
        MaxDepth = JsonDepth.Unbounded,
        Converters =
        {
            new JsonStringEnumConverter(JsonNamingPolicy.CamelCase),
            new CaseInsensitiveDictionaryConverter(),
            new NonNullListConverter(),
        },
    };

    /// <summary>
    /// Commands a host is never asked to run. A host that passed the work on to another host would leave
    /// the machine that asked unable to say where anything ran; and the step that places a contained child,
    /// and the one that starts it inside Windows' container, are the process runner's own, which run inside
    /// the agent would become the program in its place.
    ///
    /// The run verbs are no host's either (part 04, "Commands and use cases"): a flow runs where it was typed, and
    /// its machine steps reach hosts as legs do - never the session that drives them. Nor is the stop of a run of legs:
    /// it is asked of the run's dispatcher where that runs, and the dispatcher's stop is what stops its legs on every host.
    /// A run's codebase graph is read where the run's records are, so its read verb is no host's either. Nor is a
    /// side-task: its chat is the person's, on the machine the person typed on.
    /// </summary>
    public static IReadOnlyList<string> NotForwardable { get; } =
        [
            CommandName,
            HostExecService.CommandName,
            Execution.HoldAwakeService.CommandName,
            Processes.ContainExec.CommandName,
            Processes.MxcProcessContainer.CommandName,
            Orchestration.Flow.FlowService.RunCommand,
            Orchestration.Flow.FlowService.ResumeCommand,
            Orchestration.Flow.FlowService.AnswerCommand,
            Orchestration.Flow.FlowService.PauseCommand,
            Orchestration.Flow.FlowService.StopCommand,
            Runs.RunStopService.CommandName,
            Codebase.CodebaseGraphQueryService.CommandName,
            Agents.SideTasks.SideTaskService.RunCommand,
            Agents.SideTasks.SideTaskService.ListCommand];

    /// <summary>Whether <paramref name="command"/> is one a host is never asked to run, in whatever case it is typed.</summary>
    public static bool IsNotForwardable(string command) => NotForwardable.Contains(command, StringComparer.OrdinalIgnoreCase);

    /// <summary>A new value for <see cref="HostAgentRequest.Nonce"/>: random, so no output of a command holds it by chance.</summary>
    public static string NewNonce() => MarkedText.NewMark();

    /// <summary>
    /// The line a host writes to standard error last, once the command a run request named has finished,
    /// carrying that command's exit code. The machine that asked takes the exit code from this line rather
    /// than from the transport: ssh and wsl.exe exit with codes of their own when a connection fails, and a
    /// line that never arrives is how such a failure is told apart from the command's own result.
    /// </summary>
    public static string CompletionLine(string nonce, int exitCode)
        => $"{CommandName}: finished {nonce} {exitCode.ToString(CultureInfo.InvariantCulture)}";

    /// <summary>
    /// The line a host writes on each stream first, before it serves a run request, so that the machine that
    /// asked can tell what the agent says from what the host's login shell said before it.
    /// </summary>
    /// <remarks>
    /// A login shell writes to the same streams the command does, and whatever it writes arrives first. One
    /// consumer's Mac sources emsdk's environment script on every session, which prints the account's home
    /// layout - the user's name among it - and a machine relaying a leg's output published it into a ledger,
    /// a CI log and a chat transcript. What a host's profile says is not this run's output and does not
    /// belong in it; the agent's own words, from here on, are. Over ssh, the shell's own mark (see
    /// <see cref="RemoteCommandLine.Marked"/>) drops what its startup files print before the agent is even
    /// started; this line still tells the agent's own words from whatever is said on its way there -
    /// by the .NET runtime, or the launcher the tool is installed with.
    /// </remarks>
    public static string StartedLine(string nonce)
        => $"{CommandName}: serving {nonce}";

    /// <summary>Whether <paramref name="line"/> carries the started line of the request that sent <paramref name="nonce"/>.</summary>
    /// <remarks>
    /// Matched as any mark line is (see <see cref="MarkedText.IsMarkLine"/>): held to the whole line, a host
    /// whose last write before it had no trailing newline would never open the gate at all, and every run on
    /// it would report as one that never said how it finished.
    /// </remarks>
    public static bool IsStartedLine(string line, string nonce)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(nonce);

        return MarkedText.IsMarkLine(line, StartedLine(nonce));
    }

    /// <summary>
    /// <paramref name="text"/> from the agent's started line on, or the whole of it where that line is not
    /// in it: what a message quotes from a whole captured stream, rather than the host's login shell too.
    /// </summary>
    /// <param name="text">Everything a stream carried.</param>
    /// <param name="nonce">The request's nonce.</param>
    /// <remarks>
    /// The capture is kept whole for the reader who asks for it, and trimmed wherever it is quoted into
    /// something the harness says: a host that never reached its agent has nothing else to show, so there
    /// the whole of it is the answer. One consumer's profile prints the account's home layout on every
    /// session, and an excerpt of a short stream is otherwise nothing but that.
    /// </remarks>
    public static string SinceServing(string text, string nonce)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(nonce);

        return MarkedText.Since(text, StartedLine(nonce));
    }

    /// <summary>
    /// Whether <paramref name="line"/> is one the agent itself wrote under its own name, which is relayed
    /// even before the started line: a request refused before it could be read carries no nonce to mark.
    /// </summary>
    /// <param name="line">A line the host wrote.</param>
    public static bool IsAgentsOwnLine(string line)
    {
        ArgumentNullException.ThrowIfNull(line);

        return line.TrimStart().StartsWith(CommandName + ": ", StringComparison.Ordinal);
    }

    /// <summary>Reads <paramref name="line"/> as the completion line of the request that carried <paramref name="nonce"/>.</summary>
    public static bool TryReadCompletionLine(string line, string nonce, out int exitCode)
    {
        ArgumentNullException.ThrowIfNull(line);
        ArgumentException.ThrowIfNullOrWhiteSpace(nonce);

        exitCode = 0;
        var prefix = $"{CommandName}: finished {nonce} ";

        return line.StartsWith(prefix, StringComparison.Ordinal)
            && int.TryParse(line.AsSpan(prefix.Length), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out exitCode);
    }

    /// <summary>
    /// One line of a note: what a command a host runs for the machine that asked tells it while it runs, which that
    /// machine reads and never relays. The note's text crosses as the base64 of pieces of at most
    /// <see cref="NotePiece"/> bytes - each small enough that its whole line fits <see cref="NoteLineLength"/>, which
    /// every build of the tool hands on whole, so no piece is cut in two on the way - each piece one line,
    /// <paramref name="last"/> marking the last of them.
    /// </summary>
    /// <param name="nonce">The nonce of the request whose command writes the note.</param>
    /// <param name="kind">The note's kind, which says what its text holds.</param>
    /// <param name="last">Whether this line carries the note's last piece.</param>
    /// <param name="base64">The piece, as base64 text.</param>
    public static string NoteLine(string nonce, string kind, bool last, string base64)
        => $"{CommandName}: note {nonce} {kind} {(last ? "last" : "more")} {base64}";

    /// <summary>
    /// Reads <paramref name="line"/> as one line of a note, of whatever request wrote it; <see langword="false"/> where it
    /// is none. Which request the note belongs to is the reader's to say, by the nonce.
    /// </summary>
    /// <param name="line">A line the host wrote to standard error.</param>
    /// <param name="nonce">The nonce of the request whose command wrote the note.</param>
    /// <param name="kind">The note's kind.</param>
    /// <param name="last">Whether the line carries the note's last piece.</param>
    /// <param name="base64">The piece, as base64 text.</param>
    public static bool TryReadNoteLine(string line, out string nonce, out string kind, out bool last, out string base64)
    {
        ArgumentNullException.ThrowIfNull(line);

        nonce = string.Empty;
        kind = string.Empty;
        base64 = string.Empty;
        last = false;

        var parts = line.TrimEnd('\r').Split(' ');

        if (parts.Length != 6 || parts[0] + " " + parts[1] != CommandName + ": note")
        {
            return false;
        }

        nonce = parts[2];
        kind = parts[3];

        if (parts[4] is not ("last" or "more"))
        {
            return false;
        }

        last = parts[4] == "last";
        base64 = parts[5];

        return true;
    }

    /// <summary>
    /// The line by which the machine that asked answers, on the input it holds open, a question the command it asked for
    /// told it in a note: the request's nonce and the question, so it is never taken for another's, and the answer as
    /// base64, so it is one line whatever it holds. It is a beat as well, as anything read on that input is.
    /// </summary>
    /// <param name="nonce">The nonce of the request whose command asked.</param>
    /// <param name="question">What tells the question from any other, as its note says: one word.</param>
    /// <param name="text">The answer.</param>
    public static string AnswerLine(string nonce, string question, string text)
        => $"{CommandName}: answer {nonce} {question} {Convert.ToBase64String(Encoding.UTF8.GetBytes(text))}";

    /// <summary>Reads <paramref name="line"/> as the answer to a question of the request that carried <paramref name="nonce"/>.</summary>
    /// <param name="line">A line read on the input the machine that asked holds open.</param>
    /// <param name="nonce">The request's nonce.</param>
    /// <param name="question">The question it answers.</param>
    /// <param name="text">The answer.</param>
    public static bool TryReadAnswerLine(string line, string nonce, out string question, out string text)
    {
        ArgumentNullException.ThrowIfNull(line);
        ArgumentException.ThrowIfNullOrWhiteSpace(nonce);

        (question, text) = (string.Empty, string.Empty);

        if (line.TrimEnd('\r').Split(' ') is not [CommandName + ":", "answer", var to, var asked, var base64] || to != nonce)
        {
            return false;
        }

        try
        {
            (question, text) = (asked, Encoding.UTF8.GetString(Convert.FromBase64String(base64)));

            return true;
        }
        catch (FormatException)
        {
            // Damaged on its way: the question is told again, and answered again.
            return false;
        }
    }

    /// <summary>
    /// How many bytes are encoded as base64 at a time, whichever way they cross: an argument carrying bytes to a host
    /// (<see cref="HostArgument.Carrying"/>), and each line a file read there follows its answer back with
    /// (<see cref="Sync.SyncServe.ContentLines"/>). A multiple of three, so each piece is whole base64, and small enough that
    /// its text is an object the runtime collects as soon as it is dropped, rather than one of the large ones it collects
    /// only with everything else.
    /// </summary>
    public const int CarriedPiece = 24 * 1024;

    /// <summary>
    /// The longest line of a note, its prefix and its base64 together: what every build of the tool hands a line of a
    /// stream kept as a tail on in whole, where the machine that asked reads the host's standard error - this build hands
    /// on far longer ones (<see cref="Processes.ProcessRunner.LongestLine"/>), and an older one cut a line at this length.
    /// The protocol's own, so a note's pieces never follow what one build reads: a host and the machine that asked may
    /// run different builds.
    /// </summary>
    public const int NoteLineLength = 32 * 1024;

    /// <summary>
    /// How many bytes one piece of a note of <paramref name="kind"/> carries: the most whose whole line - the prefix
    /// <see cref="NoteLine"/> writes and the base64 of the piece - never runs past <see cref="NoteLineLength"/>. A line
    /// cut on the way arrives as two, the first holding damaged base64, and the note it belongs to is lost; a multiple of
    /// three, so the base64 of a piece is whole. Smaller than <see cref="CarriedPiece"/>, whose pieces cross by other
    /// roads.
    /// </summary>
    /// <param name="kind">The note's kind, which says what its text holds.</param>
    public static int NotePiece(string kind)
        => (NoteLineLength - NoteLine(NewNonce(), kind, last: false, string.Empty).Length) / 4 * 3;

    /// <summary>How much of a request is gathered before it is written on: what a piece of what it carries encodes to, twice.</summary>
    private const int Gathered = CarriedPiece / 3 * 4 * 2;

    /// <summary>
    /// <paramref name="request"/> as a host reads it: one line of JSON on its standard input, written as it is encoded, so
    /// that nothing the size of what it carries - a batch of files a sync writes there - is ever held here as text. Written
    /// again, from the start, where a call over ssh that failed before any session began is made again.
    /// </summary>
    /// <param name="request">The request.</param>
    public static ChildInput Input(HostAgentRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        return ChildInput.WrittenBy(stream =>
        {
            var gathered = new GatheredWrites(stream);

            using (var writer = new Utf8JsonWriter(gathered, new JsonWriterOptions { Encoder = JsonOptions.Encoder }))
            {
                JsonSerializer.Serialize(writer, request, JsonOptions);
            }

            gathered.Line();
        });
    }

    /// <summary>
    /// What a request is written into: a buffer of its own, written on to the stream whenever the writer needs more room
    /// than is left, so the request is never held whole. Grown only for one value longer than the buffer, which an argument
    /// carrying bytes never is: it is written a piece at a time.
    /// </summary>
    private sealed class GatheredWrites(Stream stream) : IBufferWriter<byte>
    {
        private byte[] _buffer = new byte[Gathered];
        private int _written;

        public void Advance(int count) => _written += count;

        public Memory<byte> GetMemory(int sizeHint = 0)
        {
            MakeRoom(sizeHint);
            return _buffer.AsMemory(_written);
        }

        public Span<byte> GetSpan(int sizeHint = 0)
        {
            MakeRoom(sizeHint);
            return _buffer.AsSpan(_written);
        }

        /// <summary>Ends the request's line, and writes on whatever is gathered.</summary>
        public void Line()
        {
            GetSpan(1)[0] = (byte)'\n';
            Advance(1);
            WriteOn();
            stream.Flush();
        }

        /// <summary>Leaves at least <paramref name="sizeHint"/> bytes of room after what is gathered.</summary>
        private void MakeRoom(int sizeHint)
        {
            var needed = Math.Max(sizeHint, 1);

            if (_buffer.Length - _written >= needed)
            {
                return;
            }

            WriteOn();

            if (_buffer.Length < needed)
            {
                _buffer = new byte[needed];
            }
        }

        private void WriteOn()
        {
            stream.Write(_buffer, 0, _written);
            _written = 0;
        }
    }
}

/// <summary>What a request asks for.</summary>
public enum HostAgentRequestKind
{
    /// <summary>Which build answers, what the host is, and which emulators work there.</summary>
    Info,

    /// <summary>Run one DssHarness command in a directory on the host.</summary>
    Run,

    /// <summary>
    /// Hold the host awake until the next command's own keepAwake takes over, or the hold's seconds are up:
    /// started, detached, and answered at once.
    /// </summary>
    Hold,
}

/// <summary>A request to the DssHarness on a host.</summary>
public sealed class HostAgentRequest
{
    /// <summary>The protocol the request is written in.</summary>
    public int Protocol { get; init; } = HostAgentProtocol.Version;

    /// <summary>What is asked.</summary>
    public required HostAgentRequestKind Kind { get; init; }

    /// <summary>The emulators to check, by name. Info only.</summary>
    public Dictionary<string, EmulatorConfig> Emulators { get; init; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The developer environments to look for, by name. Info only.</summary>
    public Dictionary<string, DeveloperEnvironmentConfig> DeveloperEnvironments { get; init; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The programs to find there, the way a leg on that host will start them. Info only.
    /// </summary>
    public List<string> Programs { get; init; } = [];

    /// <summary>
    /// The repository's <c>toolSearchDirectories</c>, of which the host takes its own platform's.
    /// Info only.
    /// </summary>
    /// <remarks>
    /// Sent whole rather than chosen here, because only the host knows which platform it is until it
    /// has answered, and asking twice would be a second round trip for one question.
    /// </remarks>
    public Dictionary<string, List<string>> ToolSearchDirectories { get; init; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The declared tools' minimum versions, of which the host holds the copies it finds of each tool among
    /// <see cref="Programs"/> to the ones its own platform's are. Info only.
    /// </summary>
    /// <remarks>Sent whole, as <see cref="ToolSearchDirectories"/> is, because only the host knows its platform.</remarks>
    public List<Tools.ToolFloor> Floors { get; init; } = [];

    /// <summary>
    /// The developer environments to set up there, each with the programs to find on the PATH it sets up, as a leg in
    /// it would start them. Info only; asked by <c>install-missing-tools</c>, which judges a tool where its legs find it.
    /// </summary>
    public List<DeveloperEnvironmentLook> InDeveloperEnvironments { get; init; } = [];

    /// <summary>
    /// Where to measure the room on the host's filesystem - where its copies of the repository are kept -
    /// absolute or from the home directory; <see langword="null"/> to measure none. Info only.
    /// </summary>
    public string? SpaceAt { get; init; }

    /// <summary>
    /// The build directories there, absolute or from the home directory, whose room to measure and whose
    /// record to read: each selected leg's own, and every other copy's there of the same variant - the main checkout's and
    /// each worktree's. Info only.
    /// </summary>
    public List<string> Builds { get; init; } = [];

    /// <summary>
    /// How long a hold keeps the host awake, at most, in seconds; zero ends the hold that stands there, with
    /// nothing held after it. Hold only.
    /// </summary>
    public int HoldAwakeSeconds { get; init; }

    /// <summary>
    /// The command that keeps the host awake while this request is served, as the configuration declares it
    /// for that host, or empty where it declares none: for a <see cref="HostAgentRequestKind.Run"/>, and the
    /// command a <see cref="HostAgentRequestKind.Hold"/> holds the host with.
    /// </summary>
    /// <remarks>
    /// Carried rather than read there, because the host's copy has no configuration until a first sync has
    /// put one in it - and a first sync is the longest one, the one that most needs the host to stay awake.
    /// Measured by a consumer: a first sync of a worktree's copy to a Mac ran past the host's wake and the
    /// legs were left unavailable. The command's <c>{pid}</c> becomes the agent's own process there, so it
    /// ends with the request whatever happens to this end of the connection.
    /// </remarks>
    public List<string> KeepAwake { get; init; } = [];

    /// <summary>
    /// What the host declares under <c>env</c> for itself, which the <see cref="KeepAwake"/> command starts
    /// under, as a leg's own work does. Empty where the host declares none.
    /// </summary>
    /// <remarks>
    /// Carried with the command, for the same reason the command is: the host's copy has no configuration to
    /// read until a first sync has put one there. Without it a command that starts for a leg - because a leg
    /// supplies the host's environment - would not start here.
    /// </remarks>
    public Dictionary<string, string> KeepAwakeEnvironment { get; init; } = new(StringComparer.Ordinal);

    /// <summary>
    /// Where the survey found this host's programs, which the <see cref="KeepAwake"/> command is looked for
    /// in, as a leg's own programs are. Empty where nothing was surveyed.
    /// </summary>
    public List<string> KeepAwakeDirectories { get; init; } = [];

    /// <summary>
    /// The directory the command starts in on the host, absolute or from the home directory: the host's copy of the
    /// tree it runs in, or, for a sync's own operations, the directory that copy is kept in, which is there before the
    /// copy is. Run only.
    /// </summary>
    public string? Directory { get; init; }

    /// <summary>
    /// The command and its arguments, exactly as they would be typed after <c>DssHarness</c>, an argument carrying bytes
    /// as their base64 text. Run only.
    /// </summary>
    public List<HostArgument> Arguments { get; init; } = [];

    /// <summary>
    /// The run of the machine that asked, where the command runs a leg of it: what a leg there asking the host's heavy-leg
    /// slots is recorded under, so the legs of one command wait for each other's slots without that wait counting against
    /// the host's limit. Run only; <see langword="null"/> where the command runs no leg of a run, as a sync's operations.
    /// </summary>
    /// <remarks>
    /// Carried beside the command rather than in its arguments: nothing on a command line a host runs may say who asked
    /// for it, or the command would answer to an argument its own user never typed.
    /// </remarks>
    public string? RunId { get; init; }

    /// <summary>
    /// The priority of <see cref="RunId"/>'s run, as its workflow declared it: what each unit a leg there asks the host's
    /// dispatch queue for is charged at - its tenant's share multiplied by it - as the run's legs on the machine that asked
    /// are, so a run's priority reaches every unit it runs, wherever it runs. Run only; <see langword="null"/> where the
    /// command runs no leg of a run.
    /// </summary>
    /// <remarks>Carried beside the command, as its run is, for the same reason.</remarks>
    public int? Priority { get; init; }

    /// <summary>
    /// The most shards of the leg's tests that may run beside each other there, at least one: its share of what the run
    /// lets run at once. Run only; <see langword="null"/> where the run lets any number.
    /// </summary>
    /// <remarks>Carried beside the command, as its run is, for the same reason.</remarks>
    public int? ShardsAtOnce { get; init; }

    /// <summary>
    /// Whether the leg's shards start there only once the machine that asked says how many of them may run at once, which
    /// the command asks it for as they are ready to (<see cref="HostAsks"/>): the run lets only so many run wherever
    /// they do, or the leg is of a WSL distribution, whose shards run under process slots of that machine. Run only.
    /// </summary>
    /// <remarks>Carried beside the command, as its run is, for the same reason.</remarks>
    public bool AsksForShards { get; init; }

    /// <summary>
    /// Whether each heavy program the leg's work runs there - a phase of its build, its tests where they are not split, a
    /// runner's step, a set-up's line, a sweep's build or run - starts only once the machine that asked holds one of its
    /// process slots for it, which the command asks it for as the program is about to start (<see cref="HostAsks"/>): the
    /// leg is of a WSL distribution, which runs on that machine and asks nothing of its own. Run only.
    /// </summary>
    /// <remarks>Carried beside the command, as its run is, for the same reason.</remarks>
    public bool AsksForSlots { get; init; }

    /// <summary>
    /// For a leg of a WSL distribution, the drive of the machine that asked where WSL keeps the distribution's disk, as that
    /// machine names it - <c>C:\</c> - which the leg's build fills as the disk grows, and which the distribution's own room
    /// does not show: the leg holds its build to the floor on it through the drive's mount there. Run only;
    /// <see langword="null"/> for any other leg, or where that machine could not measure the drive.
    /// </summary>
    public string? DiskImageDrive { get; init; }

    /// <summary>
    /// For a leg of a WSL distribution, the <c>admission</c> the settings file of the machine that asked declares - the
    /// machine the distribution runs on, which admits its legs - which the leg's build is held to the floor by, as that
    /// machine's legs are: the distribution's own settings file is another machine's to it. Run only;
    /// <see langword="null"/> for any other leg, or where that machine's file declares none.
    /// </summary>
    public Configuration.AdmissionSettings? MachineAdmission { get; init; }

    /// <summary>
    /// The distribution each WSL item the machine that asked declares and could read names, by the item's name: what a run
    /// line of the leg there fills <c>{distribution}</c> and <c>{distribution.&lt;item&gt;}</c> with, which a host's copy
    /// holds no item to read for itself. Never the item's credential. Run only; empty where that machine read none.
    /// </summary>
    public Dictionary<string, string> Distributions { get; init; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// How often, in seconds, the machine that asked writes a beat on the input it holds open while the request is
    /// served; zero where it writes none. Run only: a host that hears nothing for
    /// <see cref="HostAgentProtocol.BeatsMissed"/> beats takes that machine to have gone, as it does when the input ends,
    /// and cancels what the request started.
    /// </summary>
    /// <remarks>
    /// The end of the input is how a host learns the machine that asked has gone, and it is only as good as whatever
    /// carries the input: a consumer's leg ran on to its end on a host reached over ssh, with nobody reading it, after its
    /// dispatcher was killed, where the same leg on a host reached through WSL was cancelled at once. A beat that stops
    /// says so on every carriage.
    /// </remarks>
    public int BeatSeconds { get; init; } = HostAgentProtocol.BeatSeconds;

    /// <summary>
    /// A value the machine that asked chose for this request, repeated in the host's completion line so
    /// that nothing the command prints can be taken for that line, and in the line that marks where the
    /// host's own answer begins.
    /// </summary>
    /// <remarks>
    /// A run request is refused without one, because how its command finished could not then be reported.
    /// An info request answers without one, from a build that sent none: only the marker is lost, and with
    /// it the trimming of whatever reached the streams ahead of the agent (see <see cref="HostAgentProtocol.StartedLine"/>).
    /// </remarks>
    public string? Nonce { get; init; }
}

/// <summary>A host's answer to an info request.</summary>
/// <remarks>
/// A record, so the answer the machine that asked is told can be this one with the fields it tells otherwise,
/// and every other field kept as it is.
/// </remarks>
public sealed record HostAgentInfo
{
    /// <summary>The version of DssHarness that answered.</summary>
    public required string Version { get; init; }

    /// <summary>The SHA-256 of the assembly that answered.</summary>
    public required string AssemblySha256 { get; init; }

    /// <summary>The host's operating system, in configuration's words.</summary>
    public required string Os { get; init; }

    /// <summary>The host's processor, in configuration's words.</summary>
    public required string Processor { get; init; }

    /// <summary>What checking each requested emulator found.</summary>
    public Dictionary<string, EmulatorCheck> Emulators { get; init; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>What looking for each requested developer environment found.</summary>
    public Dictionary<string, DeveloperEnvironmentCheck> DeveloperEnvironments { get; init; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Where each requested program is there, each carrying the name it was asked for.</summary>
    /// <remarks>
    /// A list rather than a map keyed by name. A name compares exactly - cmake and CMake are two files
    /// on Linux, and a repository can ask about both - while a map in this protocol is read back
    /// ignoring case, as configuration's names are, and refuses an answer holding both.
    /// </remarks>
    public List<ProgramLocation> Programs { get; init; } = [];

    /// <summary>
    /// The directories a program asked for by name was found in there, on the PATH or off it, in the
    /// order the search looked, but the raised ones: what a leg there appends to the PATH of every process
    /// it starts.
    /// </summary>
    public List<string> AppendedDirectories { get; init; } = [];

    /// <summary>
    /// The directories a tool's minimum version raised there, in order: what a leg there puts ahead of the
    /// PATH of every process it starts (see <see cref="Processes.ProgramDirectories"/>).
    /// </summary>
    public List<string> RaisedDirectories { get; init; } = [];

    /// <summary>What looking in each developer environment the request named found, in the order it named them.</summary>
    public List<DeveloperEnvironmentPrograms> InDeveloperEnvironments { get; init; } = [];

    /// <summary>
    /// The room on the filesystem the request's <see cref="HostAgentRequest.SpaceAt"/> is on; <see langword="null"/>
    /// where none was asked about, or it could not be measured.
    /// </summary>
    public DiskSpace? Space { get; init; }

    /// <summary>Why the room at <see cref="HostAgentRequest.SpaceAt"/> could not be measured, where it could not.</summary>
    public string? SpaceUnmeasured { get; init; }

    /// <summary>
    /// Each build directory the request asked about, as it asked: a list rather than a map, because a path
    /// compares exactly on Linux, and a map in this protocol is read back ignoring case.
    /// </summary>
    public List<BuildDirectoryRoom> Builds { get; init; } = [];

    /// <summary>
    /// What the host's own settings file says (<see cref="Configuration.MachineSettingsFile"/>): where it is, its admission,
    /// or why it could not be read - answered by the host, which is the one that reads it as it admits its legs.
    /// </summary>
    public Configuration.MachineSettingsAnswer? MachineSettings { get; init; }
}

/// <summary>
/// What the machine that asked a host to run a command says of it beside the command line - never on it, since nothing on
/// a command line a host runs may say who asked for it.
/// </summary>
public sealed record Dispatch
{
    private Dispatch(
        RunId? runId,
        int? priority,
        int? shardsAtOnce,
        bool asksForShards,
        bool asksForSlots,
        string? diskImageDrive,
        string? nonce,
        HostAnswers answers,
        Configuration.AdmissionSettings? machineAdmission,
        IReadOnlyDictionary<string, string> distributions)
    {
        RunId = runId;
        Priority = priority;
        ShardsAtOnce = shardsAtOnce;
        AsksForShards = asksForShards;
        AsksForSlots = asksForSlots;
        Answers = answers;
        DiskImageDrive = diskImageDrive;
        Nonce = nonce;
        MachineAdmission = machineAdmission;
        Distributions = distributions;
    }

    /// <summary>
    /// The distribution each WSL item that machine read names, by the item's name - see
    /// <see cref="HostAgentRequest.Distributions"/>; empty where it told none.
    /// </summary>
    public IReadOnlyDictionary<string, string> Distributions { get; }

    /// <summary>The run of that machine the command runs a leg of; <see langword="null"/> where it runs none.</summary>
    public RunId? RunId { get; }

    /// <summary>
    /// The priority of that run, which every unit a leg here asks this machine's dispatch queue for is charged at - see
    /// <see cref="HostAgentRequest.Priority"/>; <see langword="null"/> where none was carried, and the command's own is.
    /// </summary>
    public int? Priority { get; }

    /// <summary>
    /// The most shards of the leg's tests that may run beside each other here - see
    /// <see cref="HostAgentRequest.ShardsAtOnce"/>; <see langword="null"/> where nothing was carried.
    /// </summary>
    public int? ShardsAtOnce { get; }

    /// <summary>Whether the leg's shards start here only once that machine says how many may - see <see cref="HostAgentRequest.AsksForShards"/>.</summary>
    public bool AsksForShards { get; }

    /// <summary>Whether each heavy program of the leg's starts here only once that machine holds a slot for it - see <see cref="HostAgentRequest.AsksForSlots"/>.</summary>
    public bool AsksForSlots { get; }

    /// <summary>What that machine answers the command as it runs (<see cref="HostAsks"/>).</summary>
    public HostAnswers Answers { get; }

    /// <summary>
    /// For a leg of a WSL distribution, the drive of that machine where WSL keeps the distribution's disk - see
    /// <see cref="HostAgentRequest.DiskImageDrive"/> - and never a blank one; <see langword="null"/> where none was named.
    /// </summary>
    public string? DiskImageDrive { get; }

    /// <summary>
    /// For a leg of a WSL distribution, the admission the settings file of that machine declares - see
    /// <see cref="HostAgentRequest.MachineAdmission"/>; <see langword="null"/> where none was carried.
    /// </summary>
    public Configuration.AdmissionSettings? MachineAdmission { get; }

    /// <summary>
    /// The request's nonce, which the command it asked for needs to write a note that machine reads while it runs: what
    /// one leg of its run judged, told as each arm ends there. <see langword="null"/> where the request carried none.
    /// </summary>
    public string? Nonce { get; }

    /// <summary>
    /// What <paramref name="request"/> says of the command it asks for, read as strictly as anywhere else: its run as a run
    /// id, which a leg here records its heavy-leg slot under, its run's priority as one a run may have, which a leg here
    /// asks the dispatch queue at, its shards at once as a count of at least one, and its drive as one named, which a leg
    /// here holds its build to the floor on.
    /// </summary>
    /// <param name="request">A run request.</param>
    /// <param name="answers">What the machine that asked answers on its input; none, where none is read.</param>
    /// <exception cref="HarnessException">
    /// The request names its run by what is no run id, its run's priority below the least a run has, its shards at once
    /// below one, or a blank drive: refused, and nothing it asks for runs.
    /// </exception>
    public static Dispatch Of(HostAgentRequest request, HostAnswers? answers = null)
    {
        ArgumentNullException.ThrowIfNull(request);

        RunId? run = null;

        if (request.RunId is { } named)
        {
            run = Execution.RunId.TryParse(named, out var parsed)
                ? parsed
                : throw new HarnessException(HarnessExit.UsageError, $"the request names its run as '{named}', which is not a run id");
        }

        if (request.Priority is { } priority && priority < DispatchOrder.LeastPriority)
        {
            throw new HarnessException(
                HarnessExit.UsageError,
                string.Create(CultureInfo.InvariantCulture, $"the request names its run's priority as {priority}, below the least a run has, {DispatchOrder.LeastPriority}"));
        }

        if (request.ShardsAtOnce is { } shards && shards < 1)
        {
            throw new HarnessException(
                HarnessExit.UsageError,
                string.Create(CultureInfo.InvariantCulture, $"the request names its leg's shards at once as {shards}, and at least one always may run"));
        }

        if (request.DiskImageDrive is { } drive && string.IsNullOrWhiteSpace(drive))
        {
            throw new HarnessException(HarnessExit.UsageError, "the request names a blank drive as where WSL keeps the distribution's disk");
        }

        // A distribution told blank would fill a run line with nothing, which the line's program reads as no argument at all.
        if (request.Distributions.FirstOrDefault(told => string.IsNullOrWhiteSpace(told.Key) || string.IsNullOrWhiteSpace(told.Value)) is { Key: { } item })
        {
            throw new HarnessException(HarnessExit.UsageError, $"the request tells a blank distribution, or one of a blank item: '{item}'");
        }

        return new Dispatch(
            run,
            request.Priority,
            request.ShardsAtOnce,
            request.AsksForShards,
            request.AsksForSlots,
            request.DiskImageDrive,
            request.Nonce,
            answers ?? new HostAnswers(),
            request.MachineAdmission,
            new Dictionary<string, string>(request.Distributions, StringComparer.OrdinalIgnoreCase));
    }
}

/// <summary>What a build directory on a host holds, as its record says, and the room where it is.</summary>
/// <param name="Path">The directory, as it was asked about.</param>
/// <param name="Exists">Whether it is there.</param>
/// <param name="RecordedBytes">
/// What its files held together when a build last finished there, as that build recorded it; <see langword="null"/>
/// where no build recorded it - one that never finished, or an earlier version.
/// </param>
/// <param name="Disk">The room on its filesystem - where it will be, where it is not there - or <see langword="null"/>.</param>
/// <param name="Unmeasured">Why the room could not be measured, where it could not.</param>
public sealed record BuildDirectoryRoom(string Path, bool Exists, long? RecordedBytes, DiskSpace? Disk, string? Unmeasured);

/// <summary>Whether an emulator works on a host.</summary>
/// <param name="Available">Whether legs can run through it there.</param>
/// <param name="Reason">Why they cannot, when they cannot.</param>
/// <param name="Witnessed">What its witness printed, when it worked.</param>
public sealed record EmulatorCheck(bool Available, string? Reason, string? Witnessed)
{
    /// <summary>An emulator legs cannot run through, and why.</summary>
    public static EmulatorCheck Unavailable(string reason) => new(false, reason, null);
}

/// <summary>
/// A developer environment to set up on a host, for a leg of one processor, and the programs to find on the PATH it
/// sets up there: what a leg in it starts, which no survey sees until it is set up.
/// </summary>
public sealed record DeveloperEnvironmentLook
{
    /// <summary>The developer environment, as the configuration names it.</summary>
    public required string Name { get; init; }

    /// <summary>The processor of the legs it is set up for.</summary>
    public required string Processor { get; init; }

    /// <summary>The programs to find on the PATH it sets up.</summary>
    public List<string> Programs { get; init; } = [];

    /// <summary>
    /// What the host declares under <c>env</c> for itself, which the environment is set up over, as a leg's is: filled
    /// in by the machine that asks, which reads the configuration.
    /// </summary>
    public Dictionary<string, string> Environment { get; init; } = new(StringComparer.OrdinalIgnoreCase);
}

/// <summary>What looking in one developer environment on a host found.</summary>
public sealed record DeveloperEnvironmentPrograms
{
    /// <summary>The developer environment, as the configuration names it.</summary>
    public required string Name { get; init; }

    /// <summary>The processor of the legs it was set up for.</summary>
    public required string Processor { get; init; }

    /// <summary>
    /// Each program the look named, as a leg in the environment starts it: held to a declared tool's minimum version
    /// as the survey holds one. Where the host has no instance of the environment, as its own PATH has it, which is
    /// all there is.
    /// </summary>
    public List<ProgramLocation> Programs { get; init; } = [];

    /// <summary>Why the PATH it sets up could not be looked at, or <see langword="null"/> where it was.</summary>
    public string? Unestablished { get; init; }
}
