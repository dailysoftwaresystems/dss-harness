using System.Text;
using System.Text.Json;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Output;
using DssHarness.Core.Results;
using DssHarness.Core.Waiting;

using DssHarness.Core.Execution;

namespace DssHarness.Core.Agents.SideTasks;

/// <summary>
/// One side-task's turns: the chat in the terminal and the one shot, over what the service set up. Each turn is one
/// <see cref="AgentStepRequest"/> handed to <see cref="IAgentRunner"/> as the engine hands a step's; what differs by
/// client is only how the chat goes on between the person's messages - a client that renders its conversations (Claude
/// Code) holds one launch open, the person's later messages reaching the agent through the channel a message to an agent
/// at work uses, and a new launch going on from the conversation so far wherever one ends; a client that stores
/// conversations runs one request per message, each going on with the stored one.
/// </summary>
internal sealed class Working
{
    private readonly IAgentRunner _runner;
    private readonly IReadOnlyList<IAgentClient> _clients;
    private readonly IFileSystem _fileSystem;
    private readonly IHarnessOutput _output;
    private readonly TimeProvider _clock;
    private readonly SideTaskCall _call;
    private readonly SideTaskCommon _common;
    private readonly SideTaskLayout _layout;
    private readonly SideTaskOwner _owner;
    private readonly Func<SideTaskRunsOn, string, CancellationToken, Task<(SideTaskSetUp? SetUp, CommandOutcome? Refused)>> _setUpAgain;
    private readonly IAgentSpendSink _spend;

    /// <summary>The side-task's own graph, where it was given one: its tool, its map and its pack, its records synced.</summary>
    private readonly SideTaskGraph? _graph;

    /// <summary>Why the side-task runs without the graph it was to have, said once - in its chat, or its one shot's answer; null where nothing is missing.</summary>
    private readonly string? _withoutGraph;

    /// <summary>The leg tools a turn on a ground is given, as a reason step's are (<see cref="Runtime.AgentTools.GivenOn(Policy.AgentPolicyGround, string)"/>); none where not given.</summary>
    private readonly Func<Policy.AgentPolicyGround, AgentLegs?>? _legs;
    private readonly StreamTail _stream;
    private readonly List<SideTaskTurn> _turns = [];

    private SideTaskSetUp _now;
    private SideTaskRecord _record;
    private AgentSessionRef? _conversation;

    // The move that brought the chat to its order's first entry, where a run's walk handed one back; null where the order
    // is the person's own.
    private AgentMove? _moved;
    private AgentUsageReport? _inAll;
    private int _attempts;

    // The command's own stop, which a launch held open for the chat runs under: the person leaving - a second interrupt
    // among the ways - ends a launch as /exit does, its turn cut and its messages ended, never by stopping it hard, so
    // what it used, cost and answered is its result's.
    private CancellationToken _launching;

    /// <summary>Initializes the turn engine over the record the side-task goes on from.</summary>
    public Working(
        IAgentRunner runner,
        IReadOnlyList<IAgentClient> clients,
        IFileSystem fileSystem,
        Output.IHarnessOutput output,
        TimeProvider clock,
        SideTaskCall call,
        SideTaskCommon common,
        SideTaskLayout layout,
        SideTaskOwner owner,
        SideTaskRecord record,
        SideTaskSetUp setUp,
        Func<SideTaskRunsOn, string, CancellationToken, Task<(SideTaskSetUp? SetUp, CommandOutcome? Refused)>> setUpAgain,
        IAgentSpendSink spend,
        SideTaskGraph? graph = null,
        string? withoutGraph = null,
        Func<Policy.AgentPolicyGround, AgentLegs?>? legs = null)
    {
        _runner = runner ?? throw new ArgumentNullException(nameof(runner));
        _clients = clients ?? throw new ArgumentNullException(nameof(clients));
        _fileSystem = fileSystem ?? throw new ArgumentNullException(nameof(fileSystem));
        _output = output ?? throw new ArgumentNullException(nameof(output));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _call = call ?? throw new ArgumentNullException(nameof(call));
        _common = common ?? throw new ArgumentNullException(nameof(common));
        _layout = layout ?? throw new ArgumentNullException(nameof(layout));
        _owner = owner ?? throw new ArgumentNullException(nameof(owner));
        _record = record ?? throw new ArgumentNullException(nameof(record));
        _now = setUp ?? throw new ArgumentNullException(nameof(setUp));
        _setUpAgain = setUpAgain ?? throw new ArgumentNullException(nameof(setUpAgain));
        _spend = spend;
        _graph = graph;
        _withoutGraph = withoutGraph;
        _legs = legs;
        _stream = new StreamTail(fileSystem, Path.Combine(layout.Directory, StoredStream.FileName));

        _conversation = record.Conversation;
        _inAll = record.InAll;
        _turns.AddRange(record.Turns);
    }

    /// <summary>The side-task's interrupts.</summary>
    private SideTaskInterrupts Interrupts => _call.Interrupts;

    /// <summary>What a one shot's answer says beside its records of a graph it was to have and runs without: nothing where it has it.</summary>
    private IReadOnlyList<string> Missing => _withoutGraph is { } why ? [why] : [];

    /// <summary>
    /// The entry the side-task's turns are served by first: its order's first - the resolution's serving entry, or the
    /// one the walk moved a chat to (<see cref="AgentRunResult.GoesOnBy"/>).
    /// </summary>
    private AgentRunEntry Serving => _now.Order[0];

    /// <summary>Whether the client the side-task runs on holds one launch open between the person's messages.</summary>
    private bool LaunchStaysOpen => HoldsALaunch(Serving.Client);

    /// <summary>
    /// Whether <paramref name="client"/> holds a launch open - one that renders its conversations, Claude Code: a chat's
    /// launch is held open between the person's messages, an interrupt cutting the turn under way and leaving the launch
    /// open.
    /// </summary>
    private bool HoldsALaunch(string client)
        => _clients.FirstOrDefault(one => string.Equals(one.Name, client, StringComparison.Ordinal))?.Capabilities.GoesOnWith == AgentConversationHandling.Rendered;

    /// <summary>
    /// The one shot: the message is sent, the agent works until its turn ends - or the first interrupt cuts it - its
    /// final text is printed (or its one document, where <c>--json</c> asked for it), and the command ends with the code
    /// the turn's ending gives (<see cref="AgentRunResult.ToOutcome"/>).
    /// </summary>
    /// <param name="prompt">The one message.</param>
    /// <param name="json">Whether the answer is a document.</param>
    /// <param name="cancellationToken">Stops the command.</param>
    public async Task<CommandOutcome> OneShotAsync(string prompt, bool json, CancellationToken cancellationToken)
    {
        using var front = new TurnFront(_layout, _fileSystem, _clock, say: null);
        Tried tried;

        try
        {
            tried = await TriedAsync(prompt, front, line => _output.Info(SideTaskService.RunCommand, line), cancellationToken).ConfigureAwait(false);
        }
        catch (HarnessException ex)
        {
            // The turn itself refused - a key the provider rejects, a request the client cannot make - and its refusal
            // is the command's, with the records named.
            Kept(SideTaskStatus.Ended);
            var refused = new CommandOutcome(ex.ExitCode, ex.Message, [.. Missing, $"Records: {_layout.Directory}"]);

            return json ? refused with { Data = [SideTaskReports.Stopped(ex.ExitCode, ex.Message, _layout.Name, _layout.Directory)] } : refused;
        }

        var result = tried.Result;
        var seen = front.Seen.Take();
        Kept(SideTaskStatus.Ended);

        var exit = result.ToOutcome().ExitCode;
        var line = result.Status == AgentRunStatus.Completed
            ? $"side-task '{_layout.Name}' answered on {(result.Served is [_, ..] served ? served[0].Model : Serving.Model)}"
            : $"side-task '{_layout.Name}' ended {result.Status}{(result.Error is null ? string.Empty : ": " + result.Error)}{(tried.Repeated ? $", {FailedTheSameWay}" : string.Empty)}";
        var outcome = new CommandOutcome(exit, line, [.. Missing, $"Records: {_layout.Directory}"]);

        if (json)
        {
            return outcome with { Data = [SideTaskReports.One(exit, line, _layout.Name, _layout.Directory, result, seen.Denials, tried.Turn ?? TurnOf(result, _clock.GetUtcNow()))] };
        }

        return result.Status == AgentRunStatus.Completed && result.FinalText is { Length: > 0 } text
            ? outcome with { Data = [text] }
            : outcome;
    }

    /// <summary>
    /// The chat: the person's messages one at a time, the agent's text streamed as it comes and each action one line as
    /// it is decided, until the person leaves - <c>/exit</c>, an end of input, or a second interrupt - which ends it 0; a
    /// stop of the command's own, from outside it, ends it 130. Every way it ends writes its record ended and names its
    /// records.
    /// </summary>
    /// <param name="cancellationToken">The side-task's stop: the command's, and its second interrupt.</param>
    /// <param name="command">The command's own stop, which a launch held open for the chat runs under.</param>
    public async Task<CommandOutcome> ChatAsync(CancellationToken cancellationToken, CancellationToken command)
    {
        var chat = _call.Chat ?? throw new InvalidOperationException("a chat was asked for and no front end was given");
        using var front = new TurnFront(_layout, _fileSystem, _clock, chat.Say);
        Launch? open = null;
        Task<string?>? reading = null;

        _launching = command;
        _output.Info(SideTaskService.RunCommand, $"side-task '{_layout.Name}' on {Serving.Model} through {Serving.Client}; /help lists what the chat takes");

        if (_withoutGraph is { } why)
        {
            chat.Say(why);
        }

        try
        {
            while (!Interrupts.Ended.IsCompleted && !cancellationToken.IsCancellationRequested)
            {
                reading ??= ReadMessageAsync(chat, cancellationToken);
                Task[] waits = open is null ? [reading, Interrupts.Ended] : [reading, Interrupts.Ended, open.Run, front.Seen.TurnEnded];
                await Task.WhenAny(waits).ConfigureAwait(false);

                // Each turn of the open launch is recorded as it ends, whatever the person types meanwhile.
                if (open is not null)
                {
                    RecordEnded(open, front);
                }

                // A launch that ended by itself - a failed turn, a context outgrown, the program gone - is recorded first,
                // and the lines it never answered are sent again to a new one.
                if (open is { Run.IsCompleted: true } ended)
                {
                    open = await GoneOnAsync(ended, front, chat, cancellationToken).ConfigureAwait(false);
                }

                if (Interrupts.Ended.IsCompleted || !reading.IsCompleted)
                {
                    continue;
                }

                string? line;

                try
                {
                    line = await reading.ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }

                reading = null;

                if (line is null)
                {
                    break;
                }

                if (line.Trim().Length == 0)
                {
                    continue;
                }

                if (line.StartsWith('/'))
                {
                    Commanded asked;

                    try
                    {
                        asked = await CommandAsync(line, chat, cancellationToken).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                    {
                        // Stopped while another model was made ready: the chat ends where it stands.
                        break;
                    }

                    if (asked == Commanded.Left)
                    {
                        break;
                    }

                    if (asked == Commanded.NewLaunch && open is not null)
                    {
                        // A new model or effort: the open launch gives way - its turn cut and read, as the person leaving
                        // does - and the lines it never answered go on to a new launch on what the person chose, from the
                        // conversation so far; with none, the next message begins one.
                        open = await GoneOnAsync(open, front, chat, cancellationToken, chosen: true).ConfigureAwait(false);
                    }

                    continue;
                }

                if (!LaunchStaysOpen)
                {
                    await ChatTurnAsync(line, front, chat, cancellationToken).ConfigureAwait(false);
                }
                else if (open is null)
                {
                    open = Begin([line], front);
                }
                else
                {
                    if (!Post(open, line))
                    {
                        // The launch's messages were ended under it: the line is never dropped, but sent with a new one.
                        open = await GoneOnAsync(open, front, chat, cancellationToken, [line]).ConfigureAwait(false);
                    }
                }
            }
        }
        finally
        {
            if (open is not null)
            {
                await EndAsync(open, front, chat, leaving: true).ConfigureAwait(false);
            }

            Kept(SideTaskStatus.Ended);
        }

        // The person's second interrupt is the person leaving, as /exit is; a stop the person did not give is the command's.
        var exit = cancellationToken.IsCancellationRequested && !Interrupts.Ended.IsCompleted ? HarnessExit.Cancelled : HarnessExit.Success;
        var summary = $"side-task '{_layout.Name}' ended, {ReportText.Counted(_turns.Count, "turn")} in all";

        return new CommandOutcome(exit, summary, [$"Records: {_layout.Directory}"]);
    }

    /// <summary>
    /// One turn of a client that stores its conversations, or of the one shot: one request, the first interrupt cutting
    /// it where it stands and the turn ending Cancelled - the run's turn interrupted on every client, never the run
    /// cancelled, so what it used, cost and spent is the turn's: a launch's turn cut and its result read, the loop's
    /// request left with what its provider said it used.
    /// </summary>
    private async Task<AgentRunResult> TurnAsync(string message, TurnFront front, CancellationToken cancellationToken)
    {
        using var turn = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var cut = new AgentTurnInterrupt();
        front.Seen.Take();

        // Told inside the interrupts' lock, and unwired before the source is let go: no press reaches it after. Whichever
        // client serves the turn now - the walk may have moved it - the press reaches it as the run's interrupt.
        Interrupts.WhileTurning(count =>
        {
            cut.Interrupt();
            return true;
        });

        try
        {
            return await _runner.RunAsync(Request(message, messages: null, interrupt: cut), front, turn.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (turn.IsCancellationRequested)
        {
            return new AgentRunResult(
                AgentRunStatus.Cancelled,
                Model: Serving.Model,
                Error: Interrupts.Presses > 0 ? "the person interrupted the turn" : "the command was stopped");
        }
        finally
        {
            Interrupts.WhileTurning(null);
        }
    }

    /// <summary>One message of a chat whose client stores its conversations: its turn, its record, and what its ending asks of the chat.</summary>
    private async Task ChatTurnAsync(string line, TurnFront front, SideTaskChat chat, CancellationToken cancellationToken)
    {
        Tried tried;

        try
        {
            tried = await TriedAsync(line, front, chat.Say, cancellationToken).ConfigureAwait(false);
        }
        catch (HarnessException refused)
        {
            // The turn itself refused - the run's records say why; the chat says it and stays open.
            chat.Say($"the turn was refused: {refused.Message}");
            return;
        }

        var result = tried.Result;

        // A turn that outgrew its model's context is said as its ending alone: the compaction the next message begins
        // from is said once, as it is given (the Compacted event).
        if (result.Status == AgentRunStatus.Cancelled && !cancellationToken.IsCancellationRequested && !Interrupts.Ended.IsCompleted)
        {
            chat.Say($"the turn was interrupted; {KeptWhole} - ask again, or /exit to leave");
        }
        else if (result.Status is not (AgentRunStatus.Completed or AgentRunStatus.Cancelled))
        {
            chat.Say($"the turn ended {result.Status}{(result.Error is null ? string.Empty : ": " + result.Error)}"
                + (tried.Repeated ? $", {FailedTheSameWay}" : string.Empty)
                + "; "
                + (result.Status == AgentRunStatus.ContextExhausted
                    ? "the next message begins a new conversation, going on from the conversation so far"
                    : KeptWhole));
        }
    }

    /// <summary>What a turn whose agent failed as an earlier try of it did is said with: another try would only meet it again.</summary>
    internal const string FailedTheSameWay = "as an earlier try did, on the same model, so it is not tried again";

    /// <summary>How a message's turn ended: its last try's result and record, and whether that try failed as the one before it did.</summary>
    /// <param name="Result">The last try's result.</param>
    /// <param name="Turn">The last try's record; null where the side-task was stopped before its first try.</param>
    /// <param name="Repeated">Whether the last try failed as the one before it did, which ended the turn.</param>
    private sealed record Tried(AgentRunResult Result, SideTaskTurn? Turn, bool Repeated);

    /// <summary>
    /// One message's turn, tried again where its agent failed, by the one retry owner (<see cref="Retrying"/>): each try is a
    /// turn of the side-task's own, recorded as it ends. A try whose agent failed in a way the turn has not met yet
    /// (<see cref="Failing"/>) is tried again - after a wait of <see cref="SideTaskService.RetryFirstWait"/>, doubled each
    /// time up to the cadence every wait is told at, each wait told through <paramref name="say"/> - for as long as it fails
    /// in a new way; one that fails as an earlier try did, on the same model, ends the turn, for a try again would only meet
    /// it once more. A side-task has no limit of a run's, so no count of tries ends it: only a failure met twice, an ending
    /// of any other kind, or the person. A wait before a try is the turn's still, so the person's interrupt ends it as it
    /// cuts a try under way, and a try the person interrupted is never tried again: the turn ends interrupted, its next
    /// launch never begun (<see cref="AgentRunner.CutBeforeItBegan"/>).
    /// </summary>
    /// <param name="message">The person's message.</param>
    /// <param name="front">The turn's front.</param>
    /// <param name="say">Tells the person each wait before a try again.</param>
    /// <param name="cancellationToken">The side-task's stop, which ends a wait as it ends a turn.</param>
    private async Task<Tried> TriedAsync(string message, TurnFront front, Action<string> say, CancellationToken cancellationToken)
    {
        AgentRunResult? last = null;
        SideTaskTurn? recorded = null;
        var interrupted = false;
        using var retry = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        RetryEnd<AgentRunResult> ended;

        try
        {
            ended = await Retrying.RunAsync<AgentRunResult>(
                async (tries, token) =>
                {
                    var pressed = Interrupts.Presses;
                    var began = _clock.GetUtcNow();
                    var result = await TurnAsync(message, front, token).ConfigureAwait(false);

                    // Each try is a turn of the record, written as it ends: what it used, cost and answered is its own.
                    recorded = TurnOf(result, began);
                    _turns.Add(recorded);
                    _inAll = AgentUsageReport.Sum(_inAll, result.Usage);
                    Kept(SideTaskStatus.Open);
                    last = result;

                    if (Interrupts.Presses > pressed)
                    {
                        interrupted = true;
                        return new RetryTry<AgentRunResult>.Done(result);
                    }

                    if (Failing(result) is not { } failing)
                    {
                        return new RetryTry<AgentRunResult>.Done(result);
                    }

                    // The wait before the next try is the turn's: a press while it lasts ends it, as one cuts a turn.
                    Interrupts.WhileTurning(count =>
                    {
                        interrupted = true;
                        _ = retry.CancelAsync();
                        return true;
                    });

                    return new RetryTry<AgentRunResult>.Failed(failing.Failure, failing.Digest);
                },
                new RetryWatch($"the turn of side-task '{_layout.Name}'", told => say(told.Line()), SideTaskService.RetryFirstWait, Bound: null, _clock),
                retry.Token).ConfigureAwait(false);
        }
        finally
        {
            Interrupts.WhileTurning(null);
        }

        // A turn the person interrupted as it failed, or as it waited to be tried again, ends interrupted, its next launch
        // never begun; a stop between two tries ends it with the try that last ended, as it was recorded, and one before
        // the first try with none run.
        var result = interrupted && last is { } cut && Failing(cut) is not null
            ? new AgentRunResult(AgentRunStatus.Cancelled, Model: cut.Model, Error: AgentRunner.CutBeforeItBegan)
            : ended.Value ?? last ?? new AgentRunResult(AgentRunStatus.Cancelled, Model: Serving.Model, Error: "the command was stopped");

        return new Tried(result, recorded, ended.Kind == RetryEndKind.Repeated);
    }

    /// <summary>
    /// What a try's ending is where its agent failed in a way another try may mend - it ended failed, with an answer that
    /// did not read, on a model it was not asked for, stalled or past its time, as the walk of an order reads a failed
    /// agent - said as the person reads it, with the digest a repeat is told by: the model it ended on, how and why. Null
    /// for every other ending, and for a failure no try of the turn's mends: the provider's service failing past its client's
    /// own tries, which every model of the order is reached through, and a key the provider refused.
    /// </summary>
    /// <param name="result">The try's result.</param>
    private static (string Failure, string Digest)? Failing(AgentRunResult result)
        => result.Status is AgentRunStatus.Failed or AgentRunStatus.InvalidOutput or AgentRunStatus.WrongModel or AgentRunStatus.Stalled or AgentRunStatus.TimedOut
            && !result.ServiceFailed
            && result.KeysRefused.Count == 0
                ? ($"the turn ended {result.Status}{(result.Error is null ? string.Empty : ": " + result.Error)}", $"{result.Model}\n{result.Status}\n{result.Error}")
                : null;

    /// <summary>
    /// Begins a launch held open for the chat, with the first of <paramref name="lines"/> as its prompt and the rest
    /// posted to it; each interrupt cuts its current turn alone, and only the command's own stop ends it hard.
    /// </summary>
    /// <param name="lines">The lines it is given, in order.</param>
    /// <param name="front">The chat's front.</param>
    /// <param name="alreadyWritten">How many of the first lines the transcript holds already: given to the launch before, which never answered them.</param>
    private Launch Begin(IReadOnlyList<string> lines, TurnFront front, int alreadyWritten = 0)
    {
        var launch = new Launch { Entry = Serving };

        front.Seen.LaunchBegins(alreadyWritten);

        // Every press reaches the launch, whose client cuts the turn under way and leaves it be between turns; what is
        // said of it is whether a turn was under way. Wired before the launch is begun: its first turn may begin, and a
        // press come, before the call that begins it has returned here.
        Interrupts.WhileTurning(_ =>
        {
            launch.Interrupt.Interrupt();
            return front.Seen.TurnUnderWay;
        });

        launch.Run = _runner.RunAsync(Request(lines[0], launch.Messages, launch.Interrupt), front, _launching);
        launch.Given.Add(lines[0]);

        foreach (var line in lines.Skip(1))
        {
            Post(launch, line);
        }

        return launch;
    }

    /// <summary>
    /// A launch that ended by itself, recorded - compacted where it outgrew its context - and gone on from: the lines it
    /// never answered, and <paramref name="more"/>, sent on from the conversation so far - on the entry the walk moved the
    /// chat to where it handed a move back (<see cref="AgentRunResult.GoesOnBy"/>), as a new launch where that entry's
    /// client holds one open and as a request each where it stores its conversations, else to a new launch on the same
    /// entry. A new launch on the same entry that also ends before answering any of them gives them back to the person, so
    /// none is lost unsaid; a move goes on down the order, which ends.
    /// </summary>
    /// <param name="ended">The launch that ended, or is to give way.</param>
    /// <param name="front">The chat's front.</param>
    /// <param name="chat">The chat.</param>
    /// <param name="cancellationToken">The side-task's stop.</param>
    /// <param name="more">Lines to send after those it never answered.</param>
    /// <param name="chosen">
    /// Whether the person chose what the chat goes on with - <c>/model</c> or <c>/effort</c> - so the launch gives way to
    /// it: the order the person chose stands over one the walk handed back.
    /// </param>
    /// <returns>The new launch; null where none was begun.</returns>
    private async Task<Launch?> GoneOnAsync(Launch ended, TurnFront front, SideTaskChat chat, CancellationToken cancellationToken, IReadOnlyList<string>? more = null, bool chosen = false)
    {
        var (result, unsaid) = await EndAsync(ended, front, chat, leaving: false).ConfigureAwait(false);
        IReadOnlyList<string> lines = [.. unsaid, .. more ?? []];

        // The lines the transcript holds already: written to the launch that ended, which never answered them.
        var alreadyWritten = Math.Max(0, front.Seen.Given - (result?.MessagesAnswered ?? 0));

        // The walk's move, handed back: the chat goes on by the order the walk would have moved to, from that move.
        var moved = !chosen && result?.GoesOnBy is not null;

        if (moved)
        {
            _now = _now with { Order = result!.GoesOnBy!.Order };
            _moved = result.GoesOnBy.Moved;
        }

        if (result is { } done && done.Status is not AgentRunStatus.Completed)
        {
            chat.Say($"the agent's launch ended {done.Status}{(done.Error is null ? string.Empty : ": " + done.Error)}; the next message begins a new launch, going on from the conversation so far");
        }

        if (lines.Count == 0 || cancellationToken.IsCancellationRequested || Interrupts.Ended.IsCompleted)
        {
            return null;
        }

        if (ended.Retried && unsaid.Count == ended.Given.Count && !moved && !chosen)
        {
            chat.Say($"the new launch ended too before it answered {ReportText.Counted(lines.Count, "message")}; send again what still stands: {string.Join(" / ", lines)}");
            return null;
        }

        if (!LaunchStaysOpen)
        {
            // Moved to a client that stores its conversations: each line is a request of its own, as such a chat's are.
            front.Seen.LaunchBegins(alreadyWritten);

            foreach (var line in lines)
            {
                if (cancellationToken.IsCancellationRequested || Interrupts.Ended.IsCompleted)
                {
                    break;
                }

                await ChatTurnAsync(line, front, chat, cancellationToken).ConfigureAwait(false);
            }

            return null;
        }

        var again = Begin(lines, front, alreadyWritten);
        again.Retried = true;

        return again;
    }

    /// <summary>
    /// Ends a launch - its messages closed where it is still open - and records what it did: the turns it ended, what it
    /// used, and its ending, its last turn's, compacting the conversation where it outgrew its context.
    /// </summary>
    /// <param name="launch">The launch.</param>
    /// <param name="front">The chat's front.</param>
    /// <param name="chat">The chat.</param>
    /// <param name="leaving">Whether the chat is ending, so nothing more is said of how the launch ended.</param>
    /// <returns>
    /// How it ended, where it said; and the lines given to it that no turn of it answered, in order - by its client's
    /// own count of the messages it answered (<see cref="AgentRunResult.MessagesAnswered"/>): a line written to it and
    /// never taken, or taken by a turn that ended without answering, is one.
    /// </returns>
    private async Task<(AgentRunResult? Result, IReadOnlyList<string> Unsaid)> EndAsync(Launch launch, TurnFront front, SideTaskChat chat, bool leaving)
    {
        launch.Messages.Complete();
        Interrupts.WhileTurning(null);

        AgentRunResult? result = null;

        try
        {
            result = await launch.Run.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // The command was stopped; what the launch had said is in its stream.
        }
        catch (HarnessException refused)
        {
            if (!leaving)
            {
                chat.Say($"the launch was refused: {refused.Message}");
            }
        }

        IReadOnlyList<string> unsaid = [.. launch.Given.Skip(result?.MessagesAnswered ?? 0)];

        RecordEnded(launch, front);

        // The launch's ending is its last turn's where the launch ended at that turn's own end, as its client says it - the
        // turns before it ended inside the launch, which went on; where it ended anywhere else - its program gone between
        // two turns or in one, a bound passed - the turns recorded keep their own endings.
        if (result is { EndedWithItsLastTurn: true } && launch.Recorded > 0)
        {
            _turns[^1] = _turns[^1] with { Status = result.Status };
        }

        _inAll = AgentUsageReport.Sum(_inAll, result?.Usage);
        Kept(SideTaskStatus.Open);

        return (result, unsaid);
    }

    /// <summary>
    /// Records each turn of the open launch that ended since the last were recorded - one record each, from when it began,
    /// the agent taking the message it answers, with the model that served it and what it used - and keeps the side-task's record
    /// with them, so each turn reaches its record as it ends, whatever the person types meanwhile.
    /// </summary>
    private void RecordEnded(Launch launch, TurnFront front)
    {
        var ended = front.Seen.TakeEnded();

        if (ended.Count == 0)
        {
            return;
        }

        foreach (var turn in ended)
        {
            _turns.Add(new SideTaskTurn(
                turn.Began,
                launch.Entry.Client,
                launch.Entry.Provider,
                launch.Entry.Model,
                launch.Entry.Effort,
                turn.Served,
                turn.Usage,
                turn.Answers,
                Status: null,
                SideTaskPolicy.Said)
            {
                Isolation = _now.Isolation.Record,
            });
        }

        launch.Recorded += ended.Count;
        Kept(SideTaskStatus.Open);
    }

    /// <summary>The request of one turn of the side-task, or of one launch held open for the chat.</summary>
    /// <param name="message">The person's message, whole.</param>
    /// <param name="messages">The channel a launch held open reads the later messages from; null where each message is its own run.</param>
    /// <param name="interrupt">The signal that cuts the launch's current turn alone; null where the run is one turn's.</param>
    private AgentStepRequest Request(string message, AgentMessages? messages, AgentTurnInterrupt? interrupt)
    {
        _attempts++;

        var (conversation, compacted, continuation) = GoingOn();

        // The message goes as typed: the side-task's graph, where it was given one, pushes nothing, and makes the message's
        // context pack for its tool - a launch held open's later lines make theirs as they are posted (Post).
        _graph?.MakePack(message);

        return new AgentStepRequest(
            _layout.Name,
            "side-task",
            $"turn-{_turns.Count + 1}",
            Attempt: _attempts,
            AgentDefinition: null,
            Provider: null,
            Serving.Client,
            _now.RunsOn.Model is null ? _now.RunsOn.Tier : null,
            Serving.Model,
            Serving.Effort,
            Fallback: null,
            SideTaskService.AgentSystemPrompt,
            message,
            ResumeTemplate: null,
            new AgentWorkspace(
                Worktree: null,
                _common.Context.Layout.MainCheckoutRoot,
                _common.Context.Layout.MainCheckoutRoot,
                [],
                _common.Context.Layout.MainCheckoutRoot,
                _layout.Directory),
            Output: null,
            conversation,
            new AgentLimits(MaxTurns: null, MaxBudgetUsd: null, MaxDuration: null, StallSeconds: null),
            _common.Mask ?? NoMask.One)
        {
            Ground = _now.Ground,
            Isolation = _now.Isolation,
            Credential = _now.Order.FirstOrDefault(entry => entry.Usable)?.Credential,
            Withheld = _common.Withheld,
            Order = _now.Order,
            WebSearch = _common.Search,
            Spend = _spend,
            // No turn of a side-task is tried again by the runner, whose count of tries is a workflow step's: its walk moves
            // a failed agent to the order's next model at once, and a turn every model of it failed is tried again by the
            // side-task itself for as long as it fails in a new way (TriedAsync). A launch held open for a chat is never
            // tried again at all - a try would begin again from its first message, losing every turn after it and every
            // line it had taken - and the chat goes on from the conversation so far with the lines no turn answered
            // (GoneOnAsync).
            Retries = 0,
            RecordDirectory = _layout.Directory,
            SessionsDirectory = _layout.SessionsDirectory,
            Continuation = continuation,
            Compaction = compacted,
            Program = _now.Program,
            ProgramVersion = _now.ProgramVersion,
            Messages = messages,
            Interrupt = interrupt,
            Chat = messages is not null,
            Moved = _moved,
            Graph = _graph?.Support(_now.Ground),

            // The leg tools by the ground the turn runs on now: a /model or /effort that set the side-task up again keeps them
            // to the ground it set.
            Legs = _legs?.Invoke(_now.Ground),
        };
    }

    /// <summary>
    /// Posts a later line of the person's to a launch held open, as typed - its context pack made first, where the
    /// side-task has a graph, so the tool follows it from the moment the agent can read it, as every message of the
    /// person's makes one whichever shape its client takes it in; false where the launch's messages were ended, and the
    /// line was not posted.
    /// </summary>
    /// <param name="launch">The launch held open.</param>
    /// <param name="line">The person's line, as typed.</param>
    private bool Post(Launch launch, string line)
    {
        _graph?.MakePack(line);
        return launch.Post(line);
    }

    /// <summary>
    /// The turn's record, from the run's result: when it began, what it ran on, how it ended and the isolation the runner
    /// recorded of it - the mechanism where an attempt started a process of the agent's, else that none was needed; none
    /// where the turn was stopped before the runner gave its result, which says it beside the run.
    /// </summary>
    private SideTaskTurn TurnOf(AgentRunResult result, DateTimeOffset began)
        => new(
            began,
            Serving.Client,
            Serving.Provider,
            Serving.Model,
            Serving.Effort,
            result.Served,
            result.Usage,
            result.Turns,
            result.Status,
            SideTaskPolicy.Said)
        {
            Isolation = result.Isolation,
        };

    /// <summary>
    /// Keeps the side-task's record whole, as it stands: what it runs on as the person last set it, the conversation its
    /// turns go on with, what it used in all and each turn - written under the claims' lock where this process still
    /// holds the side-task.
    /// </summary>
    /// <param name="status">How the side-task stands.</param>
    private void Kept(SideTaskStatus status)
    {
        _conversation = ConversationIn(Whole());

        var record = _record with
        {
            LastSpoke = _turns.Count > _record.Turns.Count ? _clock.GetUtcNow() : _record.LastSpoke,
            Status = status,
            RunsOn = _now.RunsOn,
            Conversation = _conversation,
            InAll = _inAll,
            Turns = [.. _turns],
        };

        if (_owner.Keep(_layout, record))
        {
            _record = record;
        }
        else
        {
            _output.Warn(SideTaskService.RunCommand, $"side-task '{_layout.Name}' is held by another process now; its record was left as that process keeps it");
        }
    }

    /// <summary>
    /// The stored conversation the side-task's stream names last, where it holds one it can go on with: the session's
    /// id with the client and provider that began it, and only where its <c>conversation.jsonl</c> is there - a client
    /// that renders its conversations, Claude Code among them, names a session of its own that no conversation can be
    /// handed to. Null where none is, and where the last run that worked outgrew its model's context
    /// (<see cref="Outgrown"/>): handed again, it would meet the same wall.
    /// </summary>
    private AgentSessionRef? ConversationIn(IReadOnlyList<AgentEvent> stream)
    {
        if (Outgrown(stream))
        {
            return null;
        }

        var last = stream.OfType<SessionStarted>().LastOrDefault(started => started.SessionId is { Length: > 0 });

        return last?.SessionId is { } id
            && _fileSystem.FileExists(Path.Combine(OrchestratorLayout.SessionDirectoryIn(_layout.SessionsDirectory, id), "conversation.jsonl"))
            ? new AgentSessionRef(last.Client, last.Provider ?? string.Empty, id)
            : null;
    }

    /// <summary>
    /// How the side-task's next turn goes on, read from its stream - the one owner of it for a chat's every turn and
    /// launch and for a side-task opened again, in this process or a later one. Where the last run that worked outgrew
    /// its model's context (<see cref="Outgrown"/>), no stored conversation is handed and the engine's compaction of the
    /// conversation is carried in the next conversation's first message, before the person's next message as its task
    /// (<see cref="AgentCompacted.BeforeItsTask"/>), said by the runner as a <see cref="DssHarness.Core.Agents.Compacted"/>
    /// event and counted as a launch given it begins the conversation - as a step's answer <c>compact</c> is, and said once,
    /// never by a launch that never started, which leaves the conversation outgrown for the next. Otherwise the
    /// stored conversation goes on where there is one, and where the next turn begins a conversation of its own - a new
    /// launch, another provider's model, a fallback - the conversation so far is carried in its first message, reduced
    /// as the engine's compaction reduces it; where the stored conversation is handed, the client sends none of it.
    /// </summary>
    private (AgentSessionRef? Conversation, AgentCompacted? Compaction, string? Continuation) GoingOn()
    {
        var stream = Whole();

        if (Outgrown(stream))
        {
            return (null, Reduced(stream) is { } record ? record with { Why = AgentCompaction.OutgrewItsContext, BeforeItsTask = true } : null, null);
        }

        return (_conversation, null, _turns.Count > 0 ? Reduced(stream)?.Record : null);
    }

    /// <summary>
    /// Whether the conversation outgrew its model's context: the last run of the stream that worked - one that began a
    /// session and ended any way but <see cref="AgentRunStatus.NotStarted"/> - ended
    /// <see cref="AgentRunStatus.ContextExhausted"/>. A run given the compaction of it begins a session of its own, so once
    /// one has worked the conversation goes on as any does; a run that never began one, or never started all the same,
    /// leaves it as it stood.
    /// </summary>
    /// <param name="stream">The side-task's stream, read as one conversation.</param>
    private static bool Outgrown(IReadOnlyList<AgentEvent> stream)
    {
        var outgrown = false;
        var worked = false;

        foreach (var one in stream)
        {
            switch (one)
            {
                case SessionStarted:
                    worked = true;
                    break;

                case RunFinished finished when worked:
                    // A run that began a session and still never started - its provider not serving the model before
                    // any answer - leaves it as it stood, as one that began none does.
                    if (finished.Status != AgentRunStatus.NotStarted)
                    {
                        outgrown = finished.Status == AgentRunStatus.ContextExhausted;
                    }

                    worked = false;
                    break;
            }
        }

        return outgrown;
    }

    /// <summary>
    /// The conversation so far, reduced as the engine's compaction reduces a stream (<see cref="AgentCompaction"/>): the
    /// first message whole, every later message of the person's whole, the last iterations word for word and every
    /// earlier one shortened - null where nothing streamed yet.
    /// </summary>
    /// <param name="stream">The side-task's stream, read as one conversation.</param>
    private AgentCompacted? Reduced(IReadOnlyList<AgentEvent> stream)
    {
        return stream.Count == 0
            ? null
            : AgentCompaction.Reduce(
                stream,
                AgentCompactionBounds.Of(_common.Context.Config.AgentContext?.Compaction));
    }

    /// <summary>
    /// The side-task's stored stream as one conversation: every event of every turn, the run start of each turn after
    /// the first left out, so what reads the newest attempt of a step reads the whole side-task - its turns numbered on
    /// across its runs, each run's own count going on from the last turn of the run before it, as an attempt's are - and
    /// each later turn's first message the person's alone, as a chat's later message is, never the conversation it
    /// carried before it. A message a chat's launch was given and never answered is read where the launch after it was
    /// given it again, never twice: its run's end says how many it settled (<see cref="RunFinished.MessagesAnswered"/>),
    /// the conversation's first message kept whatever it says.
    /// </summary>
    private IReadOnlyList<AgentEvent> Whole()
    {
        var whole = new List<AgentEvent>();
        var started = false;
        var asked = false;
        var before = 0;
        var last = 0;

        // Where each of the person's messages of the run read so far stands in the conversation, in the order the run was
        // given them; null for the conversation's first message, which stays.
        var given = new List<int?>();

        foreach (var one in _stream.Events())
        {
            switch (one)
            {
                case RunStarted when started:
                    before = last;
                    given.Clear();
                    continue;

                case RunStarted:
                    started = true;
                    break;

                case RunFinished { MessagesAnswered: { } answered }:
                    foreach (var at in given.Skip(answered).OfType<int>().Reverse())
                    {
                        whole.RemoveAt(at);
                    }

                    given.Clear();
                    break;

                case MessageSent { Which: AgentMessageKind.ChatMessage }:
                    given.Add(whole.Count);
                    break;

                case TurnStarted turn:
                    last = before + turn.Turn;
                    whole.Add(turn with { Turn = last });
                    continue;

                case TurnFinished finished:
                    whole.Add(finished with { Turn = before + finished.Turn });
                    continue;

                // Each later turn's first message is the person's: what it carried of the conversation before it is
                // that conversation's, which the stream holds itself, so it stands as the person's message alone.
                case MessageSent { Which: AgentMessageKind.FirstPrompt } sent when asked:
                    given.Add(whole.Count);
                    whole.Add(sent with { Text = AgentPromptParts.TaskOf(sent.Text), Which = AgentMessageKind.ChatMessage });
                    continue;

                case MessageSent { Which: AgentMessageKind.FirstPrompt }:
                    given.Add(null);
                    asked = true;
                    break;
            }

            whole.Add(one);
        }

        return whole;
    }

    /// <summary>
    /// Reads one message of the person's: a line, and where it ends with a backslash, the lines after it joined to it
    /// until one does not.
    /// </summary>
    private static async Task<string?> ReadMessageAsync(SideTaskChat chat, CancellationToken cancellationToken)
    {
        var line = await chat.ReadLineAsync(cancellationToken).ConfigureAwait(false);

        while (line is not null && line.EndsWith('\\'))
        {
            var more = await chat.ReadLineAsync(cancellationToken).ConfigureAwait(false);
            line = line[..^1].TrimEnd() + (more is null ? string.Empty : "\n" + more);

            if (more is null)
            {
                break;
            }
        }

        return line;
    }

    /// <summary>What the person's <c>/</c> command asked, done; whether it ends the chat or begins a new launch.</summary>
    /// <param name="line">The line, beginning with <c>/</c>.</param>
    /// <param name="chat">The chat's front end.</param>
    /// <param name="cancellationToken">Stops the setting up of another model.</param>
    private async Task<Commanded> CommandAsync(string line, SideTaskChat chat, CancellationToken cancellationToken)
    {
        var command = line.Split(' ', 2);
        var argument = command.Length > 1 ? command[1].Trim() : string.Empty;

        switch (command[0].ToLowerInvariant())
        {
            case "/exit":
                return Commanded.Left;

            case "/help":
                chat.Say(HelpLine);
                return Commanded.None;

            case "/records":
                chat.Say($"Records: {_layout.Directory}");
                return Commanded.None;

            case "/model":
                if (argument.Length == 0)
                {
                    chat.Say($"the chat runs on {Serving.Model} through {Serving.Client}; /model <model> names another");
                    return Commanded.None;
                }

                // A new model starts from the efforts that name it - its own entry, and the one for the rest - never from
                // an entry for a model it replaces, which it does not run on.
                var kept = _now.RunsOn.EffortByModel?
                    .Where(entry => string.Equals(entry.Key, argument, StringComparison.Ordinal) || string.Equals(entry.Key, SideTaskEffort.Every, StringComparison.Ordinal))
                    .ToDictionary(entry => entry.Key, entry => entry.Value, StringComparer.Ordinal);

                return await SetAsync(_now.RunsOn with { Model = argument, Tier = null, Client = null, EffortByModel = kept is { Count: > 0 } ? kept : null }, chat, cancellationToken).ConfigureAwait(false);

            case "/effort":
                if (argument.Length == 0)
                {
                    chat.Say(Serving.Effort is { Length: > 0 } running
                        ? $"the chat runs {Serving.Model} at effort {running}; /effort <level> or /effort <code>=<level> ... names another, /effort default the model's own"
                        : $"the chat runs {Serving.Model} at its own default effort; /effort <level> or /effort <code>=<level> ... names one");
                    return Commanded.None;
                }

                if (string.Equals(argument, DefaultEffort, StringComparison.OrdinalIgnoreCase))
                {
                    return await SetAsync(_now.RunsOn with { Effort = null, EffortByModel = null }, chat, cancellationToken).ConfigureAwait(false);
                }

                var (level, byModel, problem) = SideTaskEffort.Parse(argument.Split(' ', StringSplitOptions.RemoveEmptyEntries));

                if (problem is not null)
                {
                    chat.Say(problem.Replace("'--effort ", "'/effort ", StringComparison.Ordinal));
                    return Commanded.None;
                }

                return await SetAsync(_now.RunsOn with { Effort = level, EffortByModel = byModel }, chat, cancellationToken).ConfigureAwait(false);

            default:
                chat.Say($"'{command[0]}' is no command of this chat; /help lists them");
                return Commanded.None;
        }
    }

    /// <summary>What <c>/effort</c> takes to give each model its own default effort again.</summary>
    public const string DefaultEffort = "default";

    /// <summary>
    /// What a chat on a client that stores its conversations keeps of a turn that did not end as answered: every turn it
    /// stored whole, and nothing of the request left part way - the message cut there is asked again.
    /// </summary>
    public const string KeptWhole = "the conversation keeps what was said up to its last whole turn";

    /// <summary>What <c>/help</c> says the chat takes.</summary>
    public const string HelpLine = "/exit leaves the chat; /model <model> and /effort <level>, <code>=<level> ... or default change what the next message is sent with; /records says where this side-task's records are; a line ending in \\ goes on to the next; Ctrl+C interrupts the agent's turn, and a second ends the chat";

    /// <summary>
    /// Sets the side-task up again on what <paramref name="runsOn"/> asks, by the one builder of it - the order, the
    /// ground and the readiness with the model - the chat saying what the next message goes with, or why it goes with
    /// what it went with.
    /// </summary>
    private async Task<Commanded> SetAsync(SideTaskRunsOn runsOn, SideTaskChat chat, CancellationToken cancellationToken)
    {
        var (setUp, refused) = await _setUpAgain(runsOn, "/effort", cancellationToken).ConfigureAwait(false);

        if (setUp is null)
        {
            chat.Say($"{refused!.Message}; the next message goes to {Serving.Model} as before");
            return Commanded.None;
        }

        _now = setUp;
        _moved = null;
        Kept(SideTaskStatus.Open);

        chat.Say(Serving.Effort is { Length: > 0 } effort
            ? $"the next message goes to {Serving.Model} through {Serving.Client}, at effort {effort}"
            : $"the next message goes to {Serving.Model} through {Serving.Client}, at its own default effort");

        return Commanded.NewLaunch;
    }

    /// <summary>What the person's <c>/</c> command asked of the chat.</summary>
    private enum Commanded
    {
        /// <summary>Nothing that changes the chat's run.</summary>
        None,

        /// <summary>The chat leaves: <c>/exit</c>.</summary>
        Left,

        /// <summary>The chat's next message begins a new launch: the model or the effort changed.</summary>
        NewLaunch,
    }

    /// <summary>
    /// One launch held open for a chat: its own messages and interrupt - a launch that ended keeps them ended, so the
    /// next has its own - the lines given to it in order, the first its prompt, and how many of its turns are recorded.
    /// </summary>
    private sealed class Launch
    {
        /// <summary>The entry it was begun on, which its turns' records name.</summary>
        public required AgentRunEntry Entry { get; init; }

        /// <summary>The channel the person's later lines reach it through.</summary>
        public AgentMessages Messages { get; } = new();

        /// <summary>The signal that cuts its current turn alone.</summary>
        public AgentTurnInterrupt Interrupt { get; } = new();

        /// <summary>The launch's run.</summary>
        public Task<AgentRunResult> Run { get; set; } = Task.FromResult(new AgentRunResult(AgentRunStatus.Failed));

        /// <summary>Every line given to it, in order, the first its prompt: each as the person typed it, for a new launch to be given again.</summary>
        public List<string> Given { get; } = [];

        /// <summary>How many of its turns the side-task's record holds.</summary>
        public int Recorded { get; set; }

        /// <summary>Whether it was begun to send again the lines an ended launch never took.</summary>
        public bool Retried { get; set; }

        /// <summary>Posts one more line to it, as typed; false where its messages were ended, and the line was not posted.</summary>
        /// <param name="line">The person's line, as typed: what its agent is given, and what it is recorded as given.</param>
        public bool Post(string line)
        {
            if (!Messages.Post(line))
            {
                return false;
            }

            Given.Add(line);
            return true;
        }
    }

    /// <summary>
    /// What the turns said to the person and wrote to the side-task's transcript: the agent's text as it streams, each
    /// person's message and each action one line as it is decided, each denial with its rule - and what each turn used,
    /// for its own record. Every text it is given is masked by the keeper that hands it the event, as the stored stream
    /// is. Its events come on the run's own drain, apart from the chat's: what they leave is handed across whole
    /// (<see cref="Seen"/>). The transcript is one file a whole side-task appends to, so its log is held until the
    /// side-task ends.
    /// </summary>
    private sealed class TurnFront(SideTaskLayout layout, IFileSystem fileSystem, TimeProvider clock, Action<string>? say) : IAgentEventSink, IDisposable
    {
        private readonly SideTaskLayout _layout = layout;
        private readonly IFileSystem _fileSystem = fileSystem;
        private readonly Action<string>? _say = say;
        private AppendLog? _transcript;

        /// <summary>What the turns were seen to do.</summary>
        public SeenTurns Seen { get; } = new(clock);

        /// <summary>Closes the transcript's log, whole on the disk.</summary>
        public void Dispose() => _transcript?.Dispose();

        /// <inheritdoc/>
        public ValueTask EmitAsync(AgentEvent @event)
        {
            switch (@event)
            {
                case TextDelta delta:
                    Said(delta.Text);
                    break;

                case AssistantMessage message:
                    Write(string.Empty);
                    Write("agent:");
                    foreach (var line in Lines(message.Text))
                    {
                        Write($"    {line}");
                    }

                    break;

                case MessageSent sent when sent.Which is AgentMessageKind.FirstPrompt or AgentMessageKind.ChatMessage:
                    // A line given again, which the launch before never answered, is in the transcript once already.
                    if (!Seen.OneGiven())
                    {
                        break;
                    }

                    Write(string.Empty);
                    Write("person:");
                    foreach (var line in Lines(AgentPromptParts.TaskOf(sent.Text)))
                    {
                        Write($"    {line}");
                    }

                    break;

                case TurnStarted:
                    Seen.TurnBegan();
                    break;

                case SessionStarted started:
                    Seen.Began(started.Client);
                    break;

                case WaitingToRetry waiting:
                    // A wait before the run is given to its client - the gate's, a retry's - is said as it begins, so the
                    // chat is never silent while it waits; a second interrupt ends it.
                    Said($"{waiting.Cause}: waiting {Math.Ceiling(waiting.Delay.TotalSeconds).ToString(System.Globalization.CultureInfo.InvariantCulture)} s");
                    Write($"    waiting: {waiting.Cause}");
                    break;

                case MessagesDropped dropped:
                    Said($"the interrupt dropped {ReportText.Counted(dropped.Count, "message")} the agent had not taken yet; send again what still stands");
                    Write($"    dropped: {ReportText.Counted(dropped.Count, "message")} not taken");
                    break;

                case ToolCallStarted:
                    Seen.Called();
                    break;

                case ToolCallFinished finished:
                    var of = finished.Input.Length > 96 ? finished.Input[..96] + "..." : finished.Input.Replace("\n", " ", StringComparison.Ordinal);
                    Said($"> {finished.Id} {of}".TrimEnd());
                    Write($"    > {of}");
                    break;

                case PermissionDenied denied:
                    Seen.Denied($"{denied.Tool} {denied.Subject}: {denied.Reason}");
                    Said($"denied: {denied.Reason}");
                    Write($"    denied: {denied.Reason}");
                    break;

                case FallbackStarted moved:
                    Said($"{moved.FromModel} -> {moved.ToModel} ({moved.Why})");
                    Write($"    moved to {moved.ToModel}: {moved.Why}");
                    break;

                case Compacted compacted:
                    // The one place a compaction is said: as the run given it begins.
                    Said($"compacted: {compacted.Why}; this turn begins a new conversation from what it holds");
                    Write($"    compacted: {compacted.Why}");
                    break;

                case Notice notice:
                    Said(notice.Text);
                    Write($"    {notice.Text}");
                    break;

                case TurnFinished finished:
                    Seen.OneServed(finished.Model, finished.Usage, finished.AnswersHeld);
                    break;
            }

            return ValueTask.CompletedTask;
        }

        /// <summary>Says one line of text to the person, where a chat is listening.</summary>
        private void Said(string line)
        {
            if (line.Length > 0 && _say is not null)
            {
                _say(line);
            }
        }

        /// <summary>Writes one line of the transcript.</summary>
        private void Write(string line)
        {
            try
            {
                _transcript ??= AppendLog.Open(_fileSystem, _layout.TranscriptFile);
                _transcript.Append(line);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // The transcript is the person's copy of the conversation; the stored stream is the record. A
                // transcript that cannot be written stops nothing.
            }
        }

        /// <summary>The text's lines, each without its ending.</summary>
        private static IEnumerable<string> Lines(string text)
            => text.Split('\n').Select(one => one.TrimEnd('\r'));
    }

    /// <summary>
    /// What the turns were seen to do, filled from the run's drain and taken whole by the chat: each turn's denials, the
    /// models that served it with what each used and its calls - for a run that is one turn of the side-task's - and,
    /// for a launch held open for a chat, each turn of the agent's as it ended, from when it began, how many of the
    /// person's messages the launch was given and how many of them wait, written and not taken, by its client's own
    /// count - every touch under one lock, and what is taken handed across as copies.
    /// </summary>
    /// <param name="clock">Tells when a turn began and ended.</param>
    internal sealed class SeenTurns(TimeProvider clock)
    {
        private readonly Lock _gate = new();
        private readonly List<string> _denials = [];
        private readonly List<AgentServedModel> _served = [];
        private readonly List<AgentModelUsage> _used = [];
        private readonly List<EndedTurn> _ended = [];
        private TaskCompletionSource _turnEnded = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private DateTimeOffset? _began;
        private int _calls;
        private int _given;
        private int _alreadyWritten;
        private string? _client;

        /// <summary>Completes when a turn ended that is not taken yet (<see cref="TakeEnded"/>).</summary>
        public Task TurnEnded
        {
            get
            {
                lock (_gate)
                {
                    return _turnEnded.Task;
                }
            }
        }

        /// <summary>The client the run's latest session began on - the walk may move a run to another; null before one began.</summary>
        public string? Client
        {
            get
            {
                lock (_gate)
                {
                    return _client;
                }
            }
        }

        /// <summary>Whether a turn of the agent's is under way: one began and has not ended.</summary>
        public bool TurnUnderWay
        {
            get
            {
                lock (_gate)
                {
                    return _began is not null;
                }
            }
        }

        /// <summary>How many of the person's messages the launch begun last was given, each as it was written to it.</summary>
        public int Given
        {
            get
            {
                lock (_gate)
                {
                    return _given;
                }
            }
        }

        /// <summary>What the turn so far was seen to do, taken: the next begins with none of it.</summary>
        public SeenTurn Take()
        {
            lock (_gate)
            {
                var taken = new SeenTurn(
                    [.. _denials],
                    [.. _served],
                    _used.Count == 0 ? null : new AgentUsageReport(_used.Aggregate(AgentUsage.None, (sum, one) => sum.Plus(one.Usage)), [.. _used]),
                    _calls);

                _denials.Clear();
                _served.Clear();
                _used.Clear();
                _calls = 0;
                TakeEndedLocked();

                return taken;
            }
        }

        /// <summary>Each turn that ended since the last were taken, in order: the next take begins with none of them.</summary>
        public IReadOnlyList<EndedTurn> TakeEnded()
        {
            lock (_gate)
            {
                return TakeEndedLocked();
            }
        }

        /// <summary>
        /// A launch - or a run of requests going on from one - begins: no turn is under way, nothing an earlier launch left
        /// is its, and the first <paramref name="alreadyWritten"/> of the person's messages it is given are ones the
        /// transcript holds already, given again after the launch before it never answered them.
        /// </summary>
        /// <param name="alreadyWritten">How many of its first messages the transcript holds already.</param>
        public void LaunchBegins(int alreadyWritten)
        {
            lock (_gate)
            {
                _began = null;
                _given = 0;
                _alreadyWritten = alreadyWritten;
                TakeEndedLocked();
            }
        }

        /// <summary>
        /// One more of the person's messages was given to the agent - written to it, waiting to be taken: whether the
        /// transcript is to write it - not one it holds already.
        /// </summary>
        public bool OneGiven()
        {
            lock (_gate)
            {
                _given++;

                if (_alreadyWritten > 0)
                {
                    _alreadyWritten--;
                    return false;
                }

                return true;
            }
        }

        /// <summary>A session of the run's began, on <paramref name="client"/>.</summary>
        /// <param name="client">The client it began on.</param>
        public void Began(string client)
        {
            lock (_gate)
            {
                _client = client;
            }
        }

        /// <summary>A turn of the agent's began: it took the message it answers.</summary>
        public void TurnBegan()
        {
            lock (_gate)
            {
                _began = clock.GetUtcNow();
            }
        }

        /// <summary>One more call was made.</summary>
        public void Called()
        {
            lock (_gate)
            {
                _calls++;
            }
        }

        /// <summary>One more denial was said.</summary>
        public void Denied(string denial)
        {
            lock (_gate)
            {
                _denials.Add(denial);
            }
        }

        /// <summary>One model served one turn, and used what it used.</summary>
        /// <param name="model">The model that served it.</param>
        /// <param name="usage">What it used.</param>
        /// <param name="answers">How many answers of the model's it held, one response each (<see cref="TurnFinished.AnswersHeld"/>).</param>
        public void OneServed(string model, AgentUsage usage, int answers)
        {
            lock (_gate)
            {
                _served.Add(new AgentServedModel(model, _served.Count + 1));
                _used.Add(new AgentModelUsage(model, usage));

                _ended.Add(new EndedTurn(_began ?? clock.GetUtcNow(), [new AgentServedModel(model, 1)], new AgentUsageReport(usage, [new AgentModelUsage(model, usage)]), answers));
                _began = null;
                _turnEnded.TrySetResult();
            }
        }

        /// <summary>The turns ended, taken, and the signal of one made ready for the next.</summary>
        private List<EndedTurn> TakeEndedLocked()
        {
            var taken = new List<EndedTurn>(_ended);

            _ended.Clear();

            if (_turnEnded.Task.IsCompleted)
            {
                _turnEnded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            }

            return taken;
        }
    }

    /// <summary>One turn of the agent's that ended inside a launch held open for a chat.</summary>
    /// <param name="Began">When it began: when the agent took the message it answers.</param>
    /// <param name="Served">The model that served it.</param>
    /// <param name="Usage">What it used, with no cost: a launch's cost is the launch's.</param>
    /// <param name="Answers">How many answers of the model's it held, one response each: the agent's turns it took.</param>
    internal sealed record EndedTurn(DateTimeOffset Began, IReadOnlyList<AgentServedModel> Served, AgentUsageReport Usage, int Answers);

    /// <summary>What one turn was seen to do, as a copy the chat holds.</summary>
    /// <param name="Denials">Its denials, as they were said.</param>
    /// <param name="Served">The models that served it, each from its own turn.</param>
    /// <param name="Usage">What its turns used, with no cost: a launch's cost is the launch's; null where nothing was used.</param>
    /// <param name="Calls">How many tool calls it made.</param>
    internal sealed record SeenTurn(IReadOnlyList<string> Denials, IReadOnlyList<AgentServedModel> Served, AgentUsageReport? Usage, int Calls);

    /// <summary>
    /// The side-task's stored stream, read as it grows: each read takes only the whole lines written since the last, so
    /// a long chat never reads its stream again from the start.
    /// </summary>
    /// <param name="fileSystem">Reads the stream.</param>
    /// <param name="file">The stored stream.</param>
    private sealed class StreamTail(IFileSystem fileSystem, string file)
    {
        private readonly List<AgentEvent> _events = [];
        private long _read;

        /// <summary>Every event the stream holds so far, in order; empty where nothing streamed yet.</summary>
        public IReadOnlyList<AgentEvent> Events()
        {
            if (!fileSystem.FileExists(file))
            {
                return [];
            }

            byte[] fresh;

            using (var stream = fileSystem.OpenRead(file))
            {
                if (stream.CanSeek && stream.Length < _read)
                {
                    // The stream was written anew: read from its start.
                    _events.Clear();
                    _read = 0;
                }

                using var rest = new MemoryStream();

                if (stream.CanSeek)
                {
                    stream.Seek(_read, SeekOrigin.Begin);
                    stream.CopyTo(rest);
                    fresh = rest.ToArray();
                }
                else
                {
                    stream.CopyTo(rest);
                    fresh = [.. rest.ToArray().Skip((int)Math.Min(_read, int.MaxValue))];
                }
            }

            // Only whole lines: a line still being written is read once it ends.
            var end = Array.LastIndexOf(fresh, (byte)'\n');

            if (end < 0)
            {
                return [.. _events];
            }

            _read += end + 1;

            foreach (var line in Encoding.UTF8.GetString(fresh, 0, end + 1).Split('\n'))
            {
                if (string.IsNullOrWhiteSpace(line))
                {
                    continue;
                }

                try
                {
                    if (JsonSerializer.Deserialize<AgentEvent>(line.TrimEnd('\r'), JsonStateFile.LineOptions) is { } read)
                    {
                        _events.Add(read);
                    }
                }
                catch (JsonException)
                {
                    // A torn line a killed writer left takes itself back; the whole ones around it stand.
                }
            }

            return [.. _events];
        }
    }

    /// <summary>A mask that masks nothing, where the side-task's search carries no secret.</summary>
    private sealed class NoMask : ILineMask
    {
        /// <summary>The one that masks nothing.</summary>
        public static readonly NoMask One = new();

        public string Redact(string? text) => text ?? string.Empty;

        public int Cut(string text) => text.Length;
    }
}
