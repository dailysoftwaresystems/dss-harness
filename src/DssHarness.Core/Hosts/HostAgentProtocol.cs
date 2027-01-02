using System.Buffers;
using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Json;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;
using System.Diagnostics.CodeAnalysis;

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
    /// The hidden command a host's agent starts to keep a held run going once the connection it was asked over has ended
    /// (<see cref="HostAgentRequest.HoldSeconds"/>): it serves the run as the agent would, its streams and its input kept
    /// in the run's journal there (<see cref="HostRunJournal"/>), which every later agent for the run relays.
    /// </summary>
    public const string KeeperCommandName = "host-keeper";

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
    public const int Version = 43;

    /// <summary>
    /// How often, in seconds, the machine that asked writes <see cref="BeatLine"/> on the input it holds open while a run
    /// request is served: what a run request, or one taking a held run up, says of itself unless it says otherwise; no
    /// other request beats, and one that says a beat is refused (<see cref="HostAgentRequest.BeatSeconds"/>).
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
    /// Whether <paramref name="line"/>, read on an input after its first request, is a further request
    /// (<see cref="HostAgentRequest.Further"/>): one line of JSON, an object, as no beat and no answer begins.
    /// </summary>
    /// <param name="line">A line of the input.</param>
    public static bool IsRequestLine(string line)
    {
        ArgumentNullException.ThrowIfNull(line);

        return line.StartsWith('{');
    }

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
    /// How requests and answers are written. Dictionaries are held as configuration holds them
    /// (<see cref="CaseInsensitiveDictionaries.Apply"/>), a key written twice refused as there,
    /// and lists as it holds them (<see cref="NonNullLists"/>), so an emulator arrives on a host as config.json declared
    /// it: its names compared ignoring case, and no list or map holding a null.
    /// </summary>
    public static JsonSerializerOptions JsonOptions { get; } = CaseInsensitiveDictionaries.Apply(new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        RespectNullableAnnotations = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties = false,

        // At any depth (JsonDepth): a request is refused for what its own shape cannot hold, never for how deep it nests.
        MaxDepth = JsonDepth.Unbounded,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
        TypeInfoResolver = new DefaultJsonTypeInfoResolver { Modifiers = { IgnoredMembers.Remove, NonNullLists.Refuse, RequireWritten } },
    });

    /// <summary>
    /// The protocol's reading of a member left out, as its nullable annotations are its reading of one answered as none: a
    /// record's member its constructor takes - neither nullable nor given a default there - is one every build writes, so
    /// required, and one left out is refused as it is read, naming it and where it stands; one a build leaves out where it
    /// is none (<see cref="JsonIgnoreCondition.WhenWritingNull"/>), or that an earlier build did not send, is nullable or
    /// has its default there, and reads as that. The one owner of a member's absence in what the protocol reads: a record
    /// only the protocol reads marks none of its own (<see cref="ProgramLocation"/>), and one another reader reads back too
    /// marks its own for that reader (<see cref="FileSystem.DiskSpace"/>), the same members this rule holds here. One member
    /// it leaves to its record: one the record makes read-only to check what it holds as it is made - a measure's disk
    /// (<see cref="RoomReading.Measured"/>) - which the serializer cannot hold required, so that record's own check reads it
    /// left out as answered as none.
    /// </summary>
    /// <param name="typeInfo">What the serializer knows of one type.</param>
    private static void RequireWritten(JsonTypeInfo typeInfo)
    {
        if (typeInfo.Kind != JsonTypeInfoKind.Object)
        {
            return;
        }

        foreach (var property in typeInfo.Properties)
        {
            if (property.Set is not null && property.AssociatedParameter is { HasDefaultValue: false, IsNullable: false, IsMemberInitializer: false })
            {
                property.IsRequired = true;
            }
        }
    }

    /// <summary>
    /// Commands a host is never asked to run. A host that passed the work on to another host would leave
    /// the machine that asked unable to say where anything ran; and the step that places a contained child,
    /// and the one that starts it inside Windows' container, are the process runner's own, which run inside
    /// the agent would become the program in its place.
    ///
    /// The run verbs are no host's either: a flow runs where it was typed, and
    /// its machine steps reach hosts as legs do - never the session that drives them. Nor is the stop of a run of legs:
    /// it is asked of the run's dispatcher where that runs, and the dispatcher's stop is what stops its legs on every host.
    /// A run's codebase graph is read where the run's records are, so its read verb is no host's either. Nor is a
    /// side-task: its chat is the person's, on the machine the person typed on.
    /// </summary>
    public static IReadOnlyList<string> NotForwardable { get; } =
        [
            CommandName,
            KeeperCommandName,
            HostExecService.CommandName,
            Execution.HoldAwakeService.CommandName,
            Processes.ContainExec.CommandName,
            Processes.MxcProcessContainer.CommandName,
            Codebase.CodeGraphReadingChildren.CommandName,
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

    /// <summary>What an <see cref="UnrecordedStopLine"/> says before why.</summary>
    private const string UnrecordedStop = "the run's stop could not be recorded, so it is no result of the run's: ";

    /// <summary>
    /// The line a request's stop that the run's journal could not record ends the request with, on the run's error stream,
    /// in place of its completion line: the stop is no result of the run's. A relay attached hands it on as it does the
    /// run's lines, and an agent that later finds the run gone, with no end recorded, reads it back
    /// (<see cref="TryReadUnrecordedStopLine"/>) and names it.
    /// </summary>
    /// <param name="why">Why the record could not be made: what the journal said.</param>
    public static string UnrecordedStopLine(string why) => FailureLine.For(CommandName, UnrecordedStop + why);

    /// <summary>Reads <paramref name="line"/> as an <see cref="UnrecordedStopLine"/>.</summary>
    /// <param name="line">A line of the run's error stream.</param>
    /// <param name="why">Why the record could not be made, where the line is one.</param>
    public static bool TryReadUnrecordedStopLine(string line, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out string? why)
    {
        why = FailureLine.TryRead(line, CommandName, out var said) && said.StartsWith(UnrecordedStop, StringComparison.Ordinal)
            ? said[UnrecordedStop.Length..]
            : null;
        return why is not null;
    }

    /// <summary>
    /// What the host said on standard error to the request that carried <paramref name="nonce"/>, as a refusal quotes it: the
    /// stream from the agent's started line on (<see cref="SinceServing"/>), without the lines of that request's that are the
    /// protocol's own and no one's words - its completion line, which carries the exit code the refusal says already and the
    /// request's nonce, and each line of a note, which is read, never said (<see cref="HostAgentLines"/>).
    /// </summary>
    /// <param name="error">What the host wrote to standard error, as the result kept it.</param>
    /// <param name="nonce">The request's nonce.</param>
    public static string Said(string error, string nonce)
    {
        ArgumentNullException.ThrowIfNull(error);
        ArgumentException.ThrowIfNullOrWhiteSpace(nonce);

        return string.Join(
            '\n',
            LineSplitter.LinesOf(SinceServing(error, nonce)).Where(line =>
                !TryReadCompletionLine(line, nonce, out _)
                && !(TryReadNoteLine(line, out var noted, out _, out _, out _) && string.Equals(noted, nonce, StringComparison.Ordinal))));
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

    /// <summary>
    /// The line an agent relaying a held run writes on each stream before anything of the run's own: how it found the run
    /// (<see cref="HostRunState"/>). Every line after it on that stream is the run's journal, from the place the request
    /// asked for, so the machine that asked counts from it.
    /// </summary>
    /// <param name="nonce">The nonce of the run the request named.</param>
    /// <param name="state">How it found the run.</param>
    public static string ResumedLine(string nonce, HostRunState state)
        => $"{CommandName}: resumed {nonce} {StateWord(state)}";

    /// <summary>Reads <paramref name="line"/> as the resumed line of the run that carried <paramref name="nonce"/>.</summary>
    /// <remarks>
    /// Read from where it begins to the line's end, as the started line is (<see cref="IsStartedLine"/>): it is the first
    /// thing the agent writes on each stream, so whatever reached the stream ahead of the agent with no line end after it
    /// is glued onto it, and held to the whole line a relayed run would never be read at all.
    /// </remarks>
    /// <param name="line">A line the host wrote.</param>
    /// <param name="nonce">The nonce of the run asked about.</param>
    /// <param name="state">How the relaying agent found the run.</param>
    public static bool TryReadResumedLine(string line, string nonce, out HostRunState state)
    {
        ArgumentNullException.ThrowIfNull(line);
        ArgumentException.ThrowIfNullOrWhiteSpace(nonce);

        state = HostRunState.Started;

        var text = line.TrimEnd();
        var at = text.LastIndexOf(CommandName + ": resumed ", StringComparison.Ordinal);

        return at >= 0
            && text[at..].Split(' ') is [CommandName + ":", "resumed", var of, var word]
            && of == nonce
            && TryState(word, out state);
    }

    /// <summary>
    /// The line an agent relaying a held run writes on standard output once all the run wrote has been relayed on both
    /// streams, its completion line among it: the machine that asked acknowledges the run's end only once it has read both,
    /// since the two streams travel apart and a connection lost between them leaves the rest of one unread - and a journal
    /// removed for an end acknowledged early could not relay it again.
    /// </summary>
    /// <param name="nonce">The run's nonce.</param>
    public static string RelayedLine(string nonce)
        => $"{CommandName}: relayed {nonce}";

    /// <summary>Whether <paramref name="line"/>, from standard output, is the relayed line of <paramref name="nonce"/>'s run (<see cref="RelayedLine"/>).</summary>
    /// <param name="line">A line the host wrote.</param>
    /// <param name="nonce">The run's nonce.</param>
    public static bool IsRelayedLine(string line, string nonce)
    {
        ArgumentNullException.ThrowIfNull(line);
        ArgumentException.ThrowIfNullOrWhiteSpace(nonce);

        return string.Equals(line.TrimEnd(), RelayedLine(nonce), StringComparison.Ordinal);
    }

    /// <summary>
    /// What begins every line of a held run's journal an agent relays, on either stream (<see cref="Framed"/>): the agent's
    /// name, then the line's length; and <see cref="RelayFrameEnd"/> ends it - so a line is the run's only where it came
    /// whole. A lost connection may cut a line short on either stream, and ssh's own words as it ends travel on standard
    /// error beside the run's lines - glued onto a line cut short, as often as not, and never ending in the agent's name -
    /// so the machine that asked counts, and hands on as the run's, the lines
    /// it can unframe alone (<see cref="TryUnframe"/>), and a request to take the run up names how many it read of each
    /// stream: none passed over, none read twice.
    /// </summary>
    public const string RelayFrame = CommandName + "|";

    /// <summary>What ends every line of a held run's journal an agent relays (<see cref="RelayFrame"/>).</summary>
    public const string RelayFrameEnd = "|" + CommandName;

    /// <summary>
    /// A line of a held run's journal as the agent relaying it writes it: <c>host-agent|4| line|host-agent</c>
    /// (<see cref="RelayFrame"/>).
    /// </summary>
    /// <param name="line">The run's line.</param>
    public static string Framed(string line)
    {
        ArgumentNullException.ThrowIfNull(line);

        return $"{RelayFrame}{line.Length.ToString(CultureInfo.InvariantCulture)}| {line}{RelayFrameEnd}";
    }

    /// <summary>
    /// Reads <paramref name="line"/> as a line of a held run's journal its relaying agent framed (<see cref="Framed"/>), whole:
    /// a line whose frame names another length, or that does not end as a frame does, was cut short, or had something
    /// glued onto it or into it, and is no line of the run's.
    /// </summary>
    /// <param name="line">A line a relaying agent's connection carried.</param>
    /// <param name="run">The run's line, as its journal holds it.</param>
    public static bool TryUnframe(string line, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out string? run)
    {
        ArgumentNullException.ThrowIfNull(line);

        run = null;

        if (!line.StartsWith(RelayFrame, StringComparison.Ordinal) || !line.EndsWith(RelayFrameEnd, StringComparison.Ordinal))
        {
            return false;
        }

        var bar = line.IndexOf("| ", RelayFrame.Length, StringComparison.Ordinal);

        if (bar < 0
            || !int.TryParse(line.AsSpan(RelayFrame.Length, bar - RelayFrame.Length), NumberStyles.None, CultureInfo.InvariantCulture, out var length)
            || line.Length - (bar + 2) - RelayFrameEnd.Length != length)
        {
            return false;
        }

        run = line.Substring(bar + 2, length);
        return true;
    }

    /// <summary>
    /// What a relaying agent's connection carried on a stream that is no line of the run's: the lines of
    /// <paramref name="text"/>, cut by the one rule for a child's output (<see cref="LineSplitter.LinesOf"/>), each ended with
    /// a line feed, with each line that ends as a frame does left out (<see cref="RelayFrameEnd"/>) - whole, or cut short at
    /// its head where only the stream's end was kept (<paramref name="cut"/>), within the frame's own end too, of which its last
    /// letters alone are then left - so what the connection's end is said with quotes the agent's, ssh's
    /// and a login shell's words, never the run's lines, which the run's reader has; a line the loss cut short with ssh's
    /// words glued onto it stays, as the words it ends with.
    /// </summary>
    /// <param name="text">What the connection carried on the stream, or its end.</param>
    /// <param name="cut">Whether that may be the stream's end alone (<see cref="StreamTail.MayBeCut"/>), its first line cut wherever the end began.</param>
    public static string Unrelayed(string text, bool cut = false)
    {
        ArgumentNullException.ThrowIfNull(text);

        return string.Concat(LineSplitter.LinesOf(text)
            .Where((line, at) => !line.EndsWith(RelayFrameEnd, StringComparison.Ordinal) && !(cut && at == 0 && RelayFrameEnd.EndsWith(line, StringComparison.Ordinal)))
            .Select(line => line + "\n"));
    }

    /// <summary>
    /// The longest line of a held run's journal that, framed (<see cref="Framed"/>), is a line of at most
    /// <paramref name="longest"/> characters - what a line is handed on whole in on the machine that asked
    /// (<see cref="Processes.ProcessRunner.LongestLineHandedOn"/>) - so every line the run's journal holds reaches that machine
    /// as the one framed line it unframes; one at least.
    /// </summary>
    /// <param name="longest">The most characters a line is handed on whole in.</param>
    public static int LongestFramed(int longest)
    {
        // A frame grows by a digit at most between the two, so the longest that fits is this one or the next.
        var fits = Math.Max(1, longest - FrameLength(longest));

        return fits + 1 + FrameLength(fits + 1) <= longest ? fits + 1 : fits;
    }

    /// <summary>How many characters the frame of a line of <paramref name="length"/> characters takes (<see cref="Framed"/>).</summary>
    private static int FrameLength(int length) => RelayFrame.Length + length.ToString(CultureInfo.InvariantCulture).Length + 2 + RelayFrameEnd.Length;

    /// <summary>
    /// A line the machine that asked writes on the input it holds open for a held run, or the agent relaying it writes to
    /// the run's journal: <c>stop</c> - stopped where it is asked; <c>ack</c> - its end was read, and its journal may go;
    /// <c>away</c> - the connection it was relayed over ended; <c>back</c> - an agent relays it again.
    /// </summary>
    /// <param name="nonce">The run's nonce.</param>
    /// <param name="word">What the line says.</param>
    public static string ControlLine(string nonce, HostRunControl word)
        => $"{CommandName}: {ControlWord(word)} {nonce}";

    /// <summary>Reads <paramref name="line"/> as a control line of the run that carried <paramref name="nonce"/> (<see cref="ControlLine"/>).</summary>
    /// <param name="line">A line read on the input, or the journal's.</param>
    /// <param name="nonce">The run's nonce.</param>
    /// <param name="word">What it says.</param>
    public static bool TryReadControlLine(string line, string nonce, out HostRunControl word)
    {
        ArgumentNullException.ThrowIfNull(line);
        ArgumentException.ThrowIfNullOrWhiteSpace(nonce);

        word = HostRunControl.Stop;

        if (line.TrimEnd('\r').Split(' ') is not [CommandName + ":", var said, var of] || of != nonce)
        {
            return false;
        }

        foreach (var each in Enum.GetValues<HostRunControl>())
        {
            if (ControlWord(each) == said)
            {
                word = each;
                return true;
            }
        }

        return false;
    }

    /// <summary>A run's state as the resumed line writes it.</summary>
    private static string StateWord(HostRunState state) => state switch
    {
        HostRunState.Started => "started",
        HostRunState.Attached => "attached",
        HostRunState.Ended => "ended",
        HostRunState.Gone => "gone",
        HostRunState.GoneAfterRestart => "gone-after-restart",
        HostRunState.Crashed => "crashed",
        _ => throw new ArgumentOutOfRangeException(nameof(state), state, "no such state of a held run"),
    };

    /// <summary>Reads a state the resumed line wrote.</summary>
    private static bool TryState(string word, out HostRunState state)
    {
        foreach (var each in Enum.GetValues<HostRunState>())
        {
            if (StateWord(each) == word)
            {
                state = each;
                return true;
            }
        }

        state = HostRunState.Started;
        return false;
    }

    /// <summary>A control line's word.</summary>
    private static string ControlWord(HostRunControl word) => word switch
    {
        HostRunControl.Stop => "stop",
        HostRunControl.Ack => "ack",
        HostRunControl.Away => "away",
        HostRunControl.Back => "back",
        _ => throw new ArgumentOutOfRangeException(nameof(word), word, "no such control line"),
    };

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
    /// <param name="text">The answer, never empty: a line cut before its answer is read as damaged.</param>
    public static string AnswerLine(string nonce, string question, string text)
    {
        ArgumentException.ThrowIfNullOrEmpty(text);

        return $"{CommandName}: answer {nonce} {question} {Convert.ToBase64String(Encoding.UTF8.GetBytes(text))}";
    }

    /// <summary>
    /// Reads <paramref name="line"/> as the answer to a question of the request that carried <paramref name="nonce"/>. A line
    /// damaged on its way is none - one that lost any of its answer, or all of it, as a line whose write was cut right after
    /// its question is ended (<see cref="Processes.ProcessRunner"/>) - so its question is told again, and answered again.
    /// </summary>
    /// <param name="line">A line read on the input the machine that asked holds open.</param>
    /// <param name="nonce">The request's nonce.</param>
    /// <param name="question">The question it answers.</param>
    /// <param name="text">The answer.</param>
    public static bool TryReadAnswerLine(string line, string nonce, out string question, out string text)
    {
        ArgumentNullException.ThrowIfNull(line);
        ArgumentException.ThrowIfNullOrWhiteSpace(nonce);

        (question, text) = (string.Empty, string.Empty);

        if (line.TrimEnd('\r').Split(' ') is not [CommandName + ":", "answer", var to, var asked, var base64] || to != nonce || base64.Length == 0)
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

            using (var writer = new Utf8JsonWriter(gathered, JsonDepth.Writer with { Encoder = JsonOptions.Encoder }))
            {
                JsonSerializer.Serialize(writer, request, JsonOptions);
            }

            gathered.Line();
        });
    }

    /// <summary>
    /// The one request a host of any version serves: the end of the hold that keeps it awake between commands, asked
    /// before that host is updated - by a newer version, whose number the one there does not speak.
    /// </summary>
    /// <remarks>
    /// It names no protocol, and a host serves such a request as one of its own build, as every version that keeps holds
    /// does; so it carries the two members each of them reads, and nothing else ever. Written as
    /// <see cref="HostAgentRequest"/> it named this build's protocol, and every host behind refused it, unread: the hold
    /// stood, and kept the host from each update until its seconds ran out. A version that shapes a request otherwise
    /// still serves this line as it stands, since the version asking may be an older or a newer one than any it knows.
    /// </remarks>
    /// <param name="nonce">Marks the host's answer.</param>
    public static ChildInput EndOfHold(string nonce)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(nonce);

        return ChildInput.Of($"{{\"kind\":\"hold\",\"nonce\":\"{nonce}\"}}\n");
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

    /// <summary>
    /// Take up a held run again (<see cref="HostAgentRequest.ResumeOf"/>) once the connection it was relayed over ended:
    /// relayed from the lines the machine that asked has read of it where it goes on or has ended; or, where it is gone,
    /// answered so once nothing of it runs, for the machine that asked to start it again.
    /// </summary>
    Resume,
}

/// <summary>How the agent relaying a held run found it (<see cref="HostAgentProtocol.ResumedLine"/>).</summary>
public enum HostRunState
{
    /// <summary>Started now, by this request.</summary>
    Started,

    /// <summary>Going on: relayed from where the machine that asked had read it.</summary>
    Attached,

    /// <summary>Ended meanwhile, with its report: relayed from where the machine that asked had read it, to its end.</summary>
    Ended,

    /// <summary>Gone - ended with no report, or stopped once nobody came back for it - and nothing of it runs now.</summary>
    Gone,

    /// <summary>Gone as <see cref="Gone"/> is, the host having started again since the run began.</summary>
    GoneAfterRestart,

    /// <summary>Its DssHarness failed as a defect with no report, which said why: never started again.</summary>
    Crashed,
}

/// <summary>What a control line of a held run says (<see cref="HostAgentProtocol.ControlLine"/>).</summary>
public enum HostRunControl
{
    /// <summary>The machine that asked stops the run, at once.</summary>
    Stop,

    /// <summary>The machine that asked read the run's end: its journal may go.</summary>
    Ack,

    /// <summary>The connection the run was relayed over ended: the run is held for the machine that asked to come back.</summary>
    Away,

    /// <summary>An agent relays the run again: the hold ends.</summary>
    Back,
}

/// <summary>A request to the DssHarness on a host.</summary>
public sealed class HostAgentRequest
{
    private readonly int? _beatSeconds;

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
    public EnvironmentVariables KeepAwakeEnvironment { get; init; } = new();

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
    /// runner's step, a set-up's command, a sweep's build or run - starts only once the machine that asked holds one of its
    /// process slots for it, which the command asks it for as the program is about to start (<see cref="HostAsks"/>): the
    /// leg is of a WSL distribution, which runs on that machine and asks nothing of its own. Run only.
    /// </summary>
    /// <remarks>Carried beside the command, as its run is, for the same reason.</remarks>
    public bool AsksForSlots { get; init; }

    /// <summary>
    /// For a leg of a WSL distribution, after how many seconds without growth the memory it takes there is at rest: the command then counts that memory, which is the memory of the
    /// machine that asked, and tells that machine of it as it runs (<see cref="Execution.MemoryNote"/>). Run only; <see langword="null"/> where nothing is to be told.
    /// </summary>
    /// <remarks>Carried beside the command, as its run is, for the same reason.</remarks>
    public int? MemoryRestSeconds { get; init; }

    /// <summary>
    /// Whether the leg waits there for a lock another run on the host holds, saying so, instead of ending refused-locked: it
    /// is a leg of an orchestrator run, which has nobody to run it again (<see cref="Runs.LegRunRequest.WaitsForLocks"/>).
    /// Run only.
    /// </summary>
    /// <remarks>Carried beside the command, as its run is, for the same reason.</remarks>
    public bool WaitsForLocks { get; init; }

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
    /// served; zero where it writes none. A run request and one to take a held run up again only - by default
    /// <see cref="HostAgentProtocol.BeatSeconds"/> on those, and none on any other: a host that hears nothing for
    /// <see cref="HostAgentProtocol.BeatsMissed"/> beats takes that machine to have gone, as it does when the input ends,
    /// and cancels what the request started.
    /// </summary>
    /// <remarks>
    /// The end of the input is how a host learns the machine that asked has gone, and it is only as good as whatever
    /// carries the input: a consumer's leg ran on to its end on a host reached over ssh, with nobody reading it, after its
    /// dispatcher was killed, where the same leg on a host reached through WSL was cancelled at once. A beat that stops
    /// says so on every carriage.
    /// </remarks>
    public int BeatSeconds
    {
        get => _beatSeconds ?? (Kind is HostAgentRequestKind.Run or HostAgentRequestKind.Resume ? HostAgentProtocol.BeatSeconds : 0);
        init => _beatSeconds = value;
    }

    /// <summary>
    /// A value the machine that asked chose for this request, repeated in the host's completion line so
    /// that nothing the command prints can be taken for that line, and in the line that marks where the
    /// host's own answer begins.
    /// </summary>
    /// <remarks>
    /// A run request is refused without one, because how its command finished could not then be reported.
    /// An info request answers without one, from a build that sent none: only the marker is lost, and with
    /// it the trimming of whatever reached the streams ahead of the agent (see <see cref="HostAgentProtocol.StartedLine"/>).
    /// A request to take a held run up again carries none: it names its run by the run's own (<see cref="ResumeOf"/>).
    /// </remarks>
    public string? Nonce { get; init; }

    /// <summary>
    /// How many seconds a run request's work is held for the machine that asked to come back, once the connection it was
    /// asked over has ended (<see cref="HostOutages.HoldSeconds"/>): run by a keeper of its own, its streams kept,
    /// and every later agent for it relaying them. None - 0 - for a run as it always was, which ends with its connection.
    /// </summary>
    public int HoldSeconds { get; init; }

    /// <summary>
    /// Whether the machine that asked may ask further requests on the input it holds open, once this one is answered: each one
    /// line of JSON between the beats, run in this same agent and marked by its own nonce, until one says no more follows or
    /// the input ends. A login and a start of the tool then serve all a sync asks of its host, however many pieces and files
    /// it carries. The first carries the beat and what keeps the host awake for all of them. Run requests that are not held only.
    /// </summary>
    public bool Further { get; init; }

    /// <summary>The nonce of the held run a <see cref="HostAgentRequestKind.Resume"/> request takes up again.</summary>
    public string? ResumeOf { get; init; }

    /// <summary>How many whole lines of the held run's standard output the machine that asked has read: relayed from the next.</summary>
    public long OutputLinesRead { get; init; }

    /// <summary>How many whole lines of the held run's standard error the machine that asked has read: relayed from the next.</summary>
    public long ErrorLinesRead { get; init; }

    /// <summary>
    /// Whether the leg's build directory is cleared before its work begins: asked of a run started again once the host
    /// restarted under the run before it (<see cref="HostOutages.ClearsTheBuild"/>), where an object that run's build was
    /// cut short writing may look newer than its source.
    /// </summary>
    public bool ClearBuildDirectory { get; init; }

    /// <summary>
    /// The process of the machine that asks a held run, which its journal keeps: what tells, on that machine, whether the run
    /// is still its asker's or was left by one that has ended (<see cref="HostAgentInfo.Held"/>). Held run requests only;
    /// <see langword="null"/> for any other.
    /// </summary>
    public HostRunAsker? Asker { get; init; }

    /// <summary>
    /// Where the run's build fills on the host - the leg's build directory there, absolute or from the home directory - whose
    /// filesystem is the room the run is asked into (<see cref="HostPlaces.RoomOf"/>). Held run requests only; <see langword="null"/>
    /// for any other.
    /// </summary>
    public string? Room { get; init; }

    /// <summary>
    /// The held runs on the host the machine that asks found left by a process of its own that has ended - orphans of a
    /// dispatcher killed outright - by their nonces: each of them still running in the room this run is asked into is stopped
    /// at once before it starts, and said, as an earlier run of the same leg in the same copy is. Held run requests only.
    /// </summary>
    public List<string> Left { get; init; } = [];

    /// <summary>
    /// What the request carries that no request of its kind does, where it carries any, as the host that reads it refuses
    /// it - never ignored, which would serve a request other than the one its machine meant: a count of lines read below
    /// none; or a member on a kind it is not of, every member belonging to the kinds named for it - what to look for and
    /// where to measure the room to an info request; a hold of the host awake to a hold request; the command that keeps the
    /// host awake, with its environment and directories, to a run or hold request; the directory, the command, its run and
    /// that run's priority, its shards and slots, a WSL leg's drive, admission and distributions, a hold, and a build
    /// directory cleared first, to a run request; further requests, to a run request that is not held; a held run's asker, room and runs left to a held run request; the run
    /// taken up, and the lines read of it, to a request to take a held run up again; a beat to a run request or one to take
    /// a held run up again; and a nonce to any but a request to take a held run up again, which names its run by the run's
    /// own.
    /// </summary>
    /// <returns>Why the request is refused; <see langword="null"/> where it carries nothing that is not its kind's.</returns>
    public string? Problem()
    {
        if (OutputLinesRead < 0 || ErrorLinesRead < 0)
        {
            return string.Create(
                CultureInfo.InvariantCulture,
                $"the request says the machine that asked read {OutputLinesRead} lines of the run's output and {ErrorLinesRead} of its errors, and a count of lines read is 0 or more");
        }

        var info = Kind == HostAgentRequestKind.Info;
        var hold = Kind == HostAgentRequestKind.Hold;
        var run = Kind == HostAgentRequestKind.Run;
        var held = run && HoldSeconds > 0;
        var resume = Kind == HostAgentRequestKind.Resume;

        // Each group of kinds a member belongs to, one value: whether this request is of them, and how they are named - so a
        // member names its group once, and the words never part from the kinds they name.
        (bool Belongs, string Whose) infoOnly = (info, "an info request");
        (bool Belongs, string Whose) holdOnly = (hold, "a hold request");
        (bool Belongs, string Whose) runOrHold = (run || hold, "a run or hold request");
        (bool Belongs, string Whose) runOnly = (run, "a run request");
        (bool Belongs, string Whose) heldOnly = (held, "a held run request");
        (bool Belongs, string Whose) unheldOnly = (run && !held, "a run request that is not held");
        (bool Belongs, string Whose) resumeOnly = (resume, "a request to take a held run up again");
        (bool Belongs, string Whose) beating = (run || resume, "a run request or one to take a held run up again");
        (bool Belongs, string Whose) named = (!resume, "an info, run or hold request");

        (string Member, bool Carried, (bool Belongs, string Whose) Group)[] members =
        [
            ("emulators", Emulators.Count > 0, infoOnly),
            ("developerEnvironments", DeveloperEnvironments.Count > 0, infoOnly),
            ("programs", Programs.Count > 0, infoOnly),
            ("toolSearchDirectories", ToolSearchDirectories.Count > 0, infoOnly),
            ("floors", Floors.Count > 0, infoOnly),
            ("inDeveloperEnvironments", InDeveloperEnvironments.Count > 0, infoOnly),
            ("spaceAt", SpaceAt is not null, infoOnly),
            ("builds", Builds.Count > 0, infoOnly),
            ("holdAwakeSeconds", HoldAwakeSeconds != 0, holdOnly),
            ("keepAwake", KeepAwake.Count > 0, runOrHold),
            ("keepAwakeEnvironment", KeepAwakeEnvironment.Count > 0, runOrHold),
            ("keepAwakeDirectories", KeepAwakeDirectories.Count > 0, runOrHold),
            ("directory", Directory is not null, runOnly),
            ("arguments", Arguments.Count > 0, runOnly),
            ("runId", RunId is not null, runOnly),
            ("priority", Priority is not null, runOnly),
            ("shardsAtOnce", ShardsAtOnce is not null, runOnly),
            ("asksForShards", AsksForShards, runOnly),
            ("asksForSlots", AsksForSlots, runOnly),
            ("memoryRestSeconds", MemoryRestSeconds is not null, runOnly),
            ("waitsForLocks", WaitsForLocks, runOnly),
            ("diskImageDrive", DiskImageDrive is not null, runOnly),
            ("machineAdmission", MachineAdmission is not null, runOnly),
            ("distributions", Distributions.Count > 0, runOnly),
            ("beatSeconds", BeatSeconds != 0, beating),
            ("nonce", Nonce is not null, named),
            ("holdSeconds", HoldSeconds > 0, runOnly),
            ("clearBuildDirectory", ClearBuildDirectory, runOnly),
            ("further", Further, unheldOnly),
            ("asker", Asker is not null, heldOnly),
            ("room", Room is not null, heldOnly),
            ("left", Left.Count > 0, heldOnly),
            ("resumeOf", ResumeOf is not null, resumeOnly),
            ("outputLinesRead", OutputLinesRead > 0, resumeOnly),
            ("errorLinesRead", ErrorLinesRead > 0, resumeOnly),
        ];

        var strays = members.Where(member => member.Carried && !member.Group.Belongs).Select(member => $"'{member.Member}', which only {member.Group.Whose} carries").ToList();

        return strays.Count == 0 ? null : $"the {JsonNamingPolicy.CamelCase.ConvertName(Kind.ToString())} request carries {ReportText.Clauses(strays)}";
    }
}

/// <summary>The process of the machine that asked a held run (<see cref="HostAgentRequest.Asker"/>).</summary>
/// <param name="Machine">The machine, as its own records name it (<see cref="Execution.IProcessIdentity.CurrentMachine"/>).</param>
/// <param name="ProcessId">The process there.</param>
/// <param name="Stamp">What tells it from a later process given its id; <see langword="null"/> where it could not be read.</param>
/// <param name="System">
/// The system it runs on (<see cref="Execution.IProcessIdentity.CurrentSystem"/>), which tells whether this system's process table can say it still runs
/// where Windows and its WSL - one name, two systems - both read the record; left out by a build before systems were
/// recorded, whose process is told by its machine's name.
/// </param>
public sealed record HostRunAsker(string Machine, int ProcessId, string? Stamp, string? System = null) : Execution.IRecordedProcess
{
    /// <inheritdoc/>
    string? Execution.IRecordedProcess.ProcessStamp => Stamp;
}

/// <summary>A held run a host keeps for the process that asked it, still running there (<see cref="HostAgentInfo.Held"/>).</summary>
/// <param name="Nonce">The run's nonce.</param>
/// <param name="Asker">The process that asked it.</param>
public sealed record HostHeldRunAsked(string Nonce, HostRunAsker Asker);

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
    /// The room on the filesystem the request's <see cref="HostAgentRequest.SpaceAt"/> is on, as it was read - measured, not
    /// measured and why, or past a place the walk of its path could not see past, carried to the machine that asked, which
    /// raises it, naming the place, as the host's own raise would reach it as no answer at all - one of the three, never two
    /// that could disagree; <see langword="null"/> where none was asked about.
    /// </summary>
    public RoomReading? Space { get; init; }

    /// <summary>
    /// Each build directory the request asked about, as it asked: a list rather than a map, because a path
    /// compares exactly on Linux, and a map in this protocol is read back ignoring case.
    /// </summary>
    public List<BuildDirectoryRoom> Builds { get; init; } = [];

    /// <summary>
    /// Each held run the host keeps whose keeper still runs on this boot, with the process that asked it: what a machine
    /// that asks the host for work reads its own left runs out of, by whether that process still runs there
    /// (<see cref="HostAgentRequest.Left"/>). Empty on a host that keeps no held runs.
    /// </summary>
    public List<HostHeldRunAsked> Held { get; init; } = [];

    /// <summary>
    /// What the host's own settings file says (<see cref="Configuration.MachineSettingsFile"/>): where it is, its admission,
    /// or why it could not be read - answered by the host, which is the one that reads it as it admits its legs.
    /// </summary>
    public Configuration.MachineSettingsAnswer? MachineSettings { get; init; }

    /// <summary>The heavy legs that stand on the host, as its own dispatch queue holds them; <see langword="null"/> where it keeps none.</summary>
    public HeavyLine? HeavyLine { get; init; }

    /// <summary>
    /// Why the host cannot tell what a leg's processes there take of the memory, as it read its own just now (<see cref="Processes.ChildrenTake.Unread"/>);
    /// <see langword="null"/> where it can.
    /// </summary>
    public string? MemoryUnread { get; init; }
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
        TimeSpan? memoryRests,
        bool waitsForLocks,
        string? diskImageDrive,
        string? nonce,
        HostAnswers answers,
        Configuration.AdmissionSettings? machineAdmission,
        IReadOnlyDictionary<string, string> distributions,
        bool clearsBuildDirectory)
    {
        RunId = runId;
        Priority = priority;
        ShardsAtOnce = shardsAtOnce;
        AsksForShards = asksForShards;
        AsksForSlots = asksForSlots;
        MemoryRests = memoryRests;
        WaitsForLocks = waitsForLocks;
        Answers = answers;
        DiskImageDrive = diskImageDrive;
        Nonce = nonce;
        MachineAdmission = machineAdmission;
        Distributions = distributions;
        ClearsBuildDirectory = clearsBuildDirectory;
    }

    /// <summary>
    /// Whether the leg's build directory is cleared before its work begins, the host having restarted under the run of it
    /// before this one (<see cref="HostAgentRequest.ClearBuildDirectory"/>).
    /// </summary>
    public bool ClearsBuildDirectory { get; }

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

    /// <summary>After how long without growth the memory the leg takes here is at rest, where that machine is told of it - see <see cref="HostAgentRequest.MemoryRestSeconds"/>.</summary>
    public TimeSpan? MemoryRests { get; }

    /// <summary>Whether the leg waits here for a lock another run holds - see <see cref="HostAgentRequest.WaitsForLocks"/>.</summary>
    public bool WaitsForLocks { get; }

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
    /// below one, its memory's rest below no seconds, or a blank drive: refused, and nothing it asks for runs.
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

        if (request.MemoryRestSeconds is < 0)
        {
            throw new HarnessException(
                HarnessExit.UsageError,
                string.Create(CultureInfo.InvariantCulture, $"the request names the seconds its leg's memory rests after as {request.MemoryRestSeconds}, and they are 0 or more"));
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
            request.MemoryRestSeconds is { } rests ? TimeSpan.FromSeconds(rests) : null,
            request.WaitsForLocks,
            request.DiskImageDrive,
            request.Nonce,
            answers ?? new HostAnswers(),
            request.MachineAdmission,
            new Dictionary<string, string>(request.Distributions, StringComparer.OrdinalIgnoreCase),
            request.ClearBuildDirectory);
    }
}

/// <summary>
/// What a build directory on a host holds, as its record says, and the room where it is. Every build sends its path, whether
/// it is there and its room: one answered as none, or left out, is refused as the description is read, by the protocol's
/// one reading of a member (<see cref="HostAgentProtocol.JsonOptions"/>) - an answer this build cannot read, which leaves
/// the host unavailable.
/// </summary>
/// <param name="Path">The directory, as it was asked about.</param>
/// <param name="Exists">Whether it is there; said not to be where <paramref name="Room"/> carries a place the walk of its path could not see past.</param>
/// <param name="RecordedBytes">
/// What its files held together when a build last finished there, as that build recorded it; <see langword="null"/>
/// where no build recorded it - one that never finished, or an earlier version.
/// </param>
/// <param name="Room">The room on its filesystem - where it will be, where it is not there - as it was read: one of its three readings.</param>
public sealed record BuildDirectoryRoom(string Path, bool Exists, long? RecordedBytes, RoomReading Room)
{
    /// <summary>
    /// What its files held together when a build last finished there, as that build recorded it: none or more, or
    /// <see langword="null"/> where no build recorded it. A count below none is one no build records - this build's reader
    /// of the record (<see cref="Build.BuildRecord.Parse"/>) reads no sign - so a host's is refused as it is read
    /// (<see cref="Sync.SyncServe.ByteCount"/>), an answer this build cannot read, which leaves the host unavailable - never
    /// weighed as room a build gives back.
    /// </summary>
    /// <exception cref="ArgumentException">It is below none.</exception>
    public long? RecordedBytes { get; } = RecordedBytes is { } recorded ? Sync.SyncServe.ByteCount(recorded, "build directory") : null;
}

/// <summary>
/// The room at a place, as it was read: measured, not measured and why, or past a place the walk of its path could not see
/// past - one of the three, never two, never none. The first two are what a reading tells (<see cref="Told"/>), which a
/// measure answers (<see cref="DiskSpace.Measure"/>); the third is what a host carries to the machine that asked in place
/// of raising it there.
/// </summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "kind")]
[JsonDerivedType(typeof(Measured), "measured")]
[JsonDerivedType(typeof(Unmeasured), "unmeasured")]
[JsonDerivedType(typeof(Untold), "untold")]
public abstract record RoomReading
{
    private RoomReading()
    {
    }

    /// <summary>
    /// The reading as the machine that asked holds it: what it tells, measured or not and why; or, past a place the walk
    /// of its path could not see past, that place raised, naming it - the one way a host's answer becomes its report.
    /// </summary>
    /// <exception cref="UntoldPathException">The room could not be told past a place, which is named.</exception>
    public abstract Told ToldOrRaised();

    /// <summary>
    /// A reading that tells the room: measured, or not measured and why - one of the two, never the place a walk could not
    /// see past, which is raised where it is met, or carried as <see cref="Untold"/>.
    /// </summary>
    public abstract record Told : RoomReading
    {
        /// <summary>Made only as one of its two cases.</summary>
        private protected Told()
        {
        }

        /// <inheritdoc/>
        public sealed override Told ToldOrRaised() => this;

        /// <summary>
        /// The room, where it was measured; <see langword="null"/> where it was not - a room nothing is known of, and
        /// <see cref="Unread"/> says why (<see cref="IsMeasured"/>). Never written: what a reading says on the wire is its
        /// case's own.
        /// </summary>
        [JsonIgnore]
        public DiskSpace? Space => IsMeasured(out var disk, out _) ? disk : null;

        /// <summary>
        /// Why the room could not be measured, where it was not; <see langword="null"/> where it was, and <see cref="Space"/>
        /// is the room (<see cref="IsMeasured"/>). Never written: what a reading says on the wire is its case's own.
        /// </summary>
        [JsonIgnore]
        public string? Unread => IsMeasured(out _, out var why) ? null : why;

        /// <summary>
        /// Whether the room was measured - <paramref name="disk"/> the room where it was, <paramref name="why"/> why not
        /// where it was not: the one reading of its two cases, each case answering it of its own, so no reader casts to
        /// one, and a case added says which it is.
        /// </summary>
        /// <param name="disk">The room, where it was measured.</param>
        /// <param name="why">Why it could not be, where it was not.</param>
        public abstract bool IsMeasured([NotNullWhen(true)] out DiskSpace? disk, [NotNullWhen(false)] out string? why);
    }

    /// <summary>The room, measured.</summary>
    /// <param name="Disk">The room on the filesystem.</param>
    public sealed record Measured(DiskSpace Disk) : Told
    {
        /// <summary>
        /// The room on the filesystem, its free and whole bytes each none or more: a host's reading answering either below
        /// none, or none at all, is one no build of this tool gives, refused as it is read by the one rule of a count of
        /// bytes answered (<see cref="Sync.SyncServe.ByteCount"/>) and of a member answered as none
        /// (<see cref="Sync.SyncServe.Answered{T}"/>) - an answer this build cannot read, which leaves the host unavailable
        /// (<see cref="HostInspector"/>), never a room read as negative and weighed.
        /// </summary>
        /// <exception cref="ArgumentException">It is none, or a count of it is below none.</exception>
        public DiskSpace Disk { get; } = Counted(Disk);

        /// <inheritdoc/>
        public override bool IsMeasured([NotNullWhen(true)] out DiskSpace? disk, [NotNullWhen(false)] out string? why)
        {
            (disk, why) = (Disk, null);
            return true;
        }

        /// <summary><paramref name="disk"/>, there, its counts each none or more (<see cref="Disk"/>).</summary>
        private static DiskSpace Counted(DiskSpace? disk)
        {
            var counted = Sync.SyncServe.Answered(disk, "A measure of a filesystem's room", "disk");

            _ = Sync.SyncServe.ByteCount(counted.FreeBytes, "filesystem's free room");
            _ = Sync.SyncServe.ByteCount(counted.TotalBytes, "filesystem");

            return counted;
        }
    }

    /// <summary>The room could not be measured.</summary>
    /// <param name="Why">Why it could not.</param>
    public sealed record Unmeasured(string Why) : Told
    {
        /// <inheritdoc/>
        public override bool IsMeasured([NotNullWhen(true)] out DiskSpace? disk, [NotNullWhen(false)] out string? why)
        {
            (disk, why) = (null, Why);
            return false;
        }
    }

    /// <summary>
    /// The walk of the path could not see past a place: carried to the machine that asked, which raises it, naming the place.
    /// </summary>
    /// <param name="Place">The place, and why it could not be seen past.</param>
    public sealed record Untold(UntoldPlace Place) : RoomReading
    {
        /// <inheritdoc/>
        public override Told ToldOrRaised() => throw Place.Raised();
    }
}

/// <summary>
/// A place the walk of a path could not see past (<see cref="UntoldPathException"/>), carried in an answer to what asked,
/// which raises it again there, naming the place, as its own walk would: one a host met measuring the room at a path, in
/// its answer to the machine that asked (<see cref="RoomReading.Untold"/>); and one the machine that dispatched a leg met
/// in its slot records holding what the leg's process there asked for - a heavy program's slot, or how many of its shards
/// may run at once - in its answer to that process (<see cref="Runs.ShardsLet.Untold"/>).
/// </summary>
/// <param name="Path">The path walked, as the side that walked it says it.</param>
/// <param name="Place">The place the walk could not see past, as it reached it.</param>
/// <param name="Why">What the place is that the walk could not see past it, as a clause after "which".</param>
public sealed record UntoldPlace(string Path, string Place, string Why)
{
    /// <summary>The place <paramref name="untold"/> names, as an answer carries it.</summary>
    /// <param name="untold">What the walk raised.</param>
    public static UntoldPlace Of(UntoldPathException untold)
    {
        ArgumentNullException.ThrowIfNull(untold);

        return new(untold.Path, untold.Place, untold.Why);
    }

    /// <summary>The refusal raised again where the answer is read: the same words, naming the same place.</summary>
    public UntoldPathException Raised() => new(Path, Place, Why);
}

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
    public EnvironmentVariables Environment { get; init; } = new();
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
