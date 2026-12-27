using System.Runtime.ExceptionServices;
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
internal sealed class Working : IDisposable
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
    private readonly Func<Policy.AgentPolicyGround, CancellationToken, Task<AgentLegs?>>? _legs;
    private readonly StreamTail _stream;
    /// <summary>Each turn of the side-task, oldest first: one added at each turn's end, the last written over as its launch's ending is said of it - never another - each in a step.</summary>
    private SideTaskTurnList _turns;

    private SideTaskSetUp _now;
    private SideTaskRecord _record;

    /// <summary>
    /// The side-task's log of turns as this process last left it whole: the turns it holds, as each stood when it was
    /// appended, and where its last line ends - moved by every append that lands, whether or not the record naming it was
    /// written after it, so the next keeping appends only the turns added or written over since, after what a keeping whose
    /// record could not be written appended; the record's own place in it (<see cref="SideTaskRecord.TurnsKept"/>) is moved
    /// only by a keeping that lands. Null where its turns were never kept in one.
    /// </summary>
    private (IReadOnlyList<SideTaskTurn> Turns, SideTaskTurnsKept? Ends) _logged;

    /// <summary>
    /// The side-task's turns as the last keeping looked at them - each holding together - moved by every keeping whose look
    /// passed, whatever its writes met after it, so the next keeping looks only at the turns added or written over since
    /// (<see cref="SideTaskStore.Write"/>'s <c>lookedFrom</c>): each turn looked at once however many keepings fail. The
    /// record's own as it was read, which its strict read looked at.
    /// </summary>
    private IReadOnlyList<SideTaskTurn> _looked;
    private AgentSessionRef? _conversation;

    // The move that brought the chat to its order's first entry, where a run's walk handed one back; null where the order
    // is the person's own.
    private AgentMove? _moved;
    private AgentUsageReport? _inAll;
    private int _attempts;

    // What stops left of the turns' and the launches' making and could not take away, where nothing said it before - each
    // as the stop said it (StoppedLeavingException.Said), gathered in the order they came: the chat's ending says it after
    // its own words, joined once; nothing where no stop left anything.
    private readonly StoppedLeavingException.Leftovers _stopLeft = new();

    // What was met beside the side-task's stop on its way out - a record of a launch's run that could not be written, a
    // refusal - each in its own words (KnownCauses.ApartFromTheStop), in the order met: the chat's ending says each after its
    // own words, before what the stops left, so nothing met beside a stop is dropped with it. A one shot says it in its
    // answer's line, the turn's own words (KnownCauses.StopWords).
    private readonly List<string> _metBesideTheStop = [];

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
        Func<Policy.AgentPolicyGround, CancellationToken, Task<AgentLegs?>>? legs = null)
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
        _turns = SideTaskTurnList.Of(record.Turns);
        _logged = (record.Turns, record.TurnsKept);
        _looked = record.Turns;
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
    /// the turn's ending gives (<see cref="AgentRunResult.ToOutcome"/>). What its launches left and could not take away,
    /// where no line told the person - a move past a launch and a notice of its end reach the transcript alone here, for no
    /// chat is there to be told them - is said after the answer's own words, once, with what the ending's own stop left
    /// (<see cref="SeenTurn.Untold"/>), however the turn ended, refused among the ways.
    /// </summary>
    /// <param name="prompt">The one message.</param>
    /// <param name="json">Whether the answer is a document.</param>
    /// <param name="cancellationToken">Stops the command.</param>
    public async Task<SideTaskAnswer> OneShotAsync(string prompt, bool json, CancellationToken cancellationToken)
    {
        using var front = new TurnFront(_layout, _fileSystem, _clock, say: null);
        var totals = new AgentRunTotals();
        Tried tried;
        AgentRunResult? result = null;
        SeenTurn seen;
        CommandOutcome answered;

        // What keeping the side-task's record met as each try was recorded - a full disk, a file another program holds, a
        // place - held in the order met for the one shot's answer to say beside the turn's own ending, never in its place:
        // the try still tried again, its answer kept. Raised together once the turn has ended (EndedBeside), never each
        // beside all before it as it comes, which would read them all again at every try.
        var held = new List<Exception>();

        try
        {
            tried = await TriedAsync(
                prompt,
                front,
                totals,
                line => _output.Info(SideTaskService.RunCommand, line),
                held.Add,
                cancellationToken).ConfigureAwait(false);
            result = tried.Result;

            // What the ending's own stop left comes last of what no line told: said with it after the ending's own words.
            front.Seen.Left(result.StopLeft, told: false);
            seen = front.Seen.Take();
            var line = StoppedLeavingException.Told(
                result.Status == AgentRunStatus.Completed
                    ? $"side-task '{_layout.Name}' answered on {result.EndedOn ?? Serving.Model}"
                    : $"side-task '{_layout.Name}' {EndedAs(result.LeftSaid(), tried.Repeated)}"
                        + (result.Status is AgentRunStatus.ContextExhausted or AgentRunStatus.ContextHandedOff ? $"; --resume {_layout.Name} --prompt \"...\" goes on with it in a new conversation" : string.Empty),
                seen.Untold);

            // The answer is built from what the turn did before its record is ended, inside the turn's own way out: whatever
            // building it raises ends the record as anything else the turn raised does, never leaving it open.
            answered = new CommandOutcome(result.ToOutcome().ExitCode, line, [.. Missing, $"Records: {_layout.Directory}"]);
        }
        catch (Exception raised) when (result is null && KnownCauses.UnplacedOrPlace(raised))
        {
            // The turn itself refused - a key the provider rejects, a request the client cannot make, a place a write's
            // graph sync cannot see past, a record of its run that could not be written - and its refusal is the
            // command's, with the records named, and what the turn's tries did and used, the refused one's launches among
            // them.
            front.Seen.Left(StoppedLeavingException.SaidOf(raised), told: true);
            var met = front.Seen.Take();

            // What the turn did and used is taken before its record is ended: a record that could not be written - a full
            // disk fails it as it fails the run's result - is said beside the refusal, never in its place, and the answer
            // keeps what the turn's tries did.
            var stopped = KnownCauses.PartWay(EndedBeside([raised, .. held])!);
            var refused = stopped.Outcome(StoppedLeavingException.Told(stopped.Why, met.Untold), [.. Missing, $"Records: {_layout.Directory}"]);

            var did = totals.Launched ? totals.Finished(Serving.Model) : null;

            return new SideTaskAnswer(refused, json ? (code, summary) => SideTaskReports.Refused(code, summary, _layout.Name, _layout.Directory, did, met) : null);
        }
        catch (Exception raised)
        {
            // Anything else the turn raised - a defect, a stop on a token that is not the command's - or the building of its
            // answer once it ended raised, goes on as it came, its record kept ended first: what keeping its tries met, and
            // what keeping it ended meets, raised beside it, never dropped and never in its place.
            var raising = EndedBeside([raised, .. held])!;

            if (ReferenceEquals(raising, raised))
            {
                throw;
            }

            throw raising;
        }

        // What keeping the record met - as each try was recorded, or now - is said beside the turn's ending, never in its
        // place (KnownCauses.MetOnTheWayOut): a stop keeps 130 and a failure its code, an answer ends in the failure's own,
        // its text and its document kept.
        var outcome = EndedBeside(held) is { } unkept ? KnownCauses.MetOnTheWayOut(answered, unkept) : answered;

        if (json)
        {
            var turn = tried.Turn;

            return new SideTaskAnswer(outcome, (code, summary) => SideTaskReports.One(code, summary, _layout.Name, _layout.Directory, result, seen, turn));
        }

        return new SideTaskAnswer(
            (result.Status == AgentRunStatus.Completed ? result.FinalText : result.Handoff?.Answer) is { Length: > 0 } text
                ? outcome with { Data = [ReportText.Visible(text)] }
                : outcome);
    }

    /// <summary>
    /// The chat: the person's messages one at a time, the agent's text streamed as it comes and each action one line as
    /// it is decided, until the person leaves - <c>/exit</c>, an end of input, or a second interrupt - which ends it 0; a
    /// stop of the command's own, from outside it, ends it 130, what the stop left of a turn's or a launch's making said
    /// after its ending's words (<see cref="StoppedLeavingException.Told(string, string?)"/>). Every way it ends writes its
    /// record ended and names its records: a record that cannot be written as it ends is said beside the chat's own ending,
    /// never in its place (<see cref="KnownCauses.MetOnTheWayOut"/>) - a stop keeping 130, a chat left by the person ending
    /// in the failure's own code - and beside what the chat raised, where it raised (<see cref="LeftAsync"/>,
    /// <see cref="LeftRaisingAsync"/>).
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
            await TalkAsync().ConfigureAwait(false);
        }
        catch (Exception raised)
        {
            // What the chat raised goes on as it came, its launch ended and its record kept first: what either meets is raised
            // beside it, never in its place - and raised as itself where nothing was, its trace kept from where it came.
            ExceptionDispatchInfo.Throw(await LeftRaisingAsync(open, front, chat, raised).ConfigureAwait(false));
        }

        var unkept = await LeftAsync(open, front, chat).ConfigureAwait(false);

        // The person's second interrupt is the person leaving, as /exit is; a stop the person did not give is the command's.
        var exit = cancellationToken.IsCancellationRequested && !Interrupts.Ended.IsCompleted ? HarnessExit.Cancelled : HarnessExit.Success;
        var summary = StoppedLeavingException.Told(
            KnownCauses.ThenEach($"side-task '{_layout.Name}' ended, {ReportText.Counted(_turns.Count, "turn")} in all", _metBesideTheStop),
            _stopLeft.Said);
        var answer = new CommandOutcome(exit, summary, [$"Records: {_layout.Directory}"]);

        return unkept is null ? answer : KnownCauses.MetOnTheWayOut(answer, unkept);

        // The person's messages, one at a time, until the chat ends: its launch held open, where its client holds one, in
        // open as it goes.
        async Task TalkAsync()
        {
            while (!Interrupts.Ended.IsCompleted && !cancellationToken.IsCancellationRequested)
            {
                reading ??= ReadMessageAsync(chat, cancellationToken);
                Task[] waits = open is null ? [reading, Interrupts.Ended] : [reading, Interrupts.Ended, open.Run, front.Seen.TurnEnded];
                await Task.WhenAny(waits).ConfigureAwait(false);

                // Each turn of the open launch is recorded as it ends, whatever the person types meanwhile.
                if (open is not null && RecordEnded(open, front))
                {
                    KeptGoingOn(chat);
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
                catch (Exception ex) when (KnownCauses.StoppedWithoutDefect(ex))
                {
                    StopMet(ex);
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
                    catch (Exception stopped) when (cancellationToken.IsCancellationRequested && KnownCauses.StoppedWithoutDefect(stopped))
                    {
                        // Stopped while another model was made ready: the chat ends where it stands, what the stop left
                        // of the making, and what was met beside it, said as it ends.
                        StopMet(stopped);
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
                    open = Begin([line], front, cancellationToken);
                }
                else
                {
                    if (!Post(open, line, cancellationToken))
                    {
                        // The launch's messages were ended under it: the line is never dropped, but sent with a new one.
                        open = await GoneOnAsync(open, front, chat, cancellationToken, [line]).ConfigureAwait(false);
                    }
                }
            }
        }
    }

    /// <summary>
    /// What a chat that raised meets on its way out: its open launch ended, where one is, and its record kept ended, however
    /// that went - what either meets kept after <paramref name="raised"/> and raised together with it, never in its place
    /// (<see cref="EndedBeside"/>).
    /// </summary>
    /// <param name="open">The launch held open, where one is.</param>
    /// <param name="front">The chat's front.</param>
    /// <param name="chat">The chat.</param>
    /// <param name="raised">What the chat raised.</param>
    /// <returns>What is to be raised: <paramref name="raised"/> as it came where nothing was met beside it, else it with what was.</returns>
    private async Task<Exception> LeftRaisingAsync(Launch? open, TurnFront front, SideTaskChat chat, Exception raised)
    {
        List<Exception> met = [raised];

        if (open is not null)
        {
            try
            {
                await EndAsync(open, front, chat, leaving: true).ConfigureAwait(false);
            }
            catch (Exception failed)
            {
                met.Add(failed);
            }
        }

        return EndedBeside(met)!;
    }

    /// <summary>
    /// What a chat that ended in order meets on its way out: its open launch ended, where one is - what that raises goes on,
    /// its record kept ended first and what that meets raised together with it (<see cref="EndedBeside"/>), as itself where
    /// nothing was, its trace kept from where it came - and its record kept ended: a record that could not be written - a
    /// full disk, a file another program holds, a place - handed back for the chat's answer to say beside its own ending,
    /// never in its place.
    /// </summary>
    /// <param name="open">The launch held open, where one is.</param>
    /// <param name="front">The chat's front.</param>
    /// <param name="chat">The chat.</param>
    /// <returns>What keeping the record met, where it could not be written; none where it was kept.</returns>
    private async Task<Exception?> LeftAsync(Launch? open, TurnFront front, SideTaskChat chat)
    {
        if (open is not null)
        {
            try
            {
                await EndAsync(open, front, chat, leaving: true).ConfigureAwait(false);
            }
            catch (Exception failed)
            {
                ExceptionDispatchInfo.Throw(EndedBeside([failed])!);
            }
        }

        return Unkept(SideTaskStatus.Ended);
    }

    /// <summary>
    /// The side-task's record kept ended, and what that meets kept after <paramref name="met"/> - what was ending the work
    /// first where something was, then what its keepings met, in the order met - all raised together once, never in each
    /// other's place (<see cref="KnownCauses.Together"/>): a failure no place made or a place handed back, for whoever
    /// answers to say or raise; a defect raised together with them, by itself where nothing was met. None where nothing was
    /// ending and nothing met. Work linear in what was met: each part kept once, read together once.
    /// </summary>
    /// <param name="met">What was ending the work, then what was met on its way so far, in order; empty where nothing was.</param>
    private Exception? EndedBeside(List<Exception> met)
    {
        try
        {
            if (Unkept(SideTaskStatus.Ended) is { } unkept)
            {
                met.Add(unkept);
            }
        }
        catch (Exception broke) when (met.Count > 0)
        {
            throw KnownCauses.Together([.. met, broke]);
        }

        return met.Count == 0 ? null : KnownCauses.Together(met);
    }

    /// <summary>
    /// One turn of a client that stores its conversations, or of the one shot: one request, the first interrupt cutting
    /// it where it stands and the turn ending Cancelled - the run's turn interrupted on every client, never the run
    /// cancelled, so what it used, cost and spent is the turn's: a launch's turn cut and its result read, the loop's
    /// request left with what its provider said it used. A turn the side-task's stop ended is answered Cancelled, what the
    /// stop left said in its error and kept apart in it (<see cref="Stopped"/>), with what its launches did and used; one
    /// that raises otherwise tells <paramref name="raising"/> what they did before the raise goes on.
    /// </summary>
    /// <param name="message">The person's message.</param>
    /// <param name="front">The turn's front.</param>
    /// <param name="raising">Told what the turn's launches did and used, where it raises once its run began.</param>
    /// <param name="cancellationToken">The side-task's stop, or the retry's.</param>
    private async Task<AgentRunResult> TurnAsync(string message, TurnFront front, Action<AgentRunResult> raising, CancellationToken cancellationToken)
    {
        using var turn = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var cut = new AgentTurnInterrupt();
        AgentRunResult? did = null;

        // Told inside the interrupts' lock, and unwired before the source is let go: no press reaches it after. Whichever
        // client serves the turn now - the walk may have moved it - the press reaches it as the run's interrupt.
        Interrupts.WhileTurning(count =>
        {
            cut.Interrupt();
            return true;
        });

        try
        {
            return await RunWithLegsAsync(Request(message, messages: null, interrupt: cut, turn.Token) with { Raised = ended => did = ended, HandsOffFull = front.OneShot }, front, turn.Token).ConfigureAwait(false);
        }
        catch (Exception stopped) when (turn.IsCancellationRequested && KnownCauses.StoppedWithoutDefect(stopped))
        {
            // A stop is read as what it began as, never by the type it was raised together with more as: a record of the
            // run that could not be written as the stop ended it is said beside the stop - in the turn's words, and, for a
            // chat, which says no stopped turn's words, as the chat ends. A stop raised together with a defect is no stop here
            // (KnownCauses.StoppedWithoutDefect): told on below and raised as the defect it is.
            if (KnownCauses.ApartFromTheStop(stopped) is { } met)
            {
                _metBesideTheStop.Add(met);
            }

            return Stopped(KnownCauses.StopWords(Interrupts.Presses > 0 ? "the person interrupted the turn" : CommandStopped, stopped), StoppedLeavingException.SaidOf(stopped), did);
        }
        catch (Exception raised) when (did is not null && !KnownCauses.StoppedWithoutDefect(raised))
        {
            // What the run did is told on as it raises: its record kept, what keeping it meets handed on to be said beside
            // the turn's ending, never in its place (TriedAsync).
            raising(did);
            throw;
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
            tried = await TriedAsync(line, front, new AgentRunTotals(), chat.Say, failed => chat.Say(Unwritten(failed)), cancellationToken).ConfigureAwait(false);
        }
        catch (Exception raised) when (KnownCauses.UnplacedOrPlace(raised))
        {
            // The turn itself refused, or a record of its run could not be written - the run's records say what they
            // hold; the chat says it and stays open.
            chat.Say($"the turn was refused: {KnownCauses.PartWay(raised).Why}");
            return;
        }

        var result = tried.Result;
        KeptUnsaid(result);

        // A turn that outgrew its model's context is said as its ending alone: the compaction the next message begins
        // from is said once, as it is given (the Compacted event).
        if (result.Status == AgentRunStatus.Cancelled && !cancellationToken.IsCancellationRequested && !Interrupts.Ended.IsCompleted)
        {
            chat.Say($"the turn was interrupted; {KeptWhole} - ask again, or /exit to leave");
        }
        else if (result.Status is not (AgentRunStatus.Completed or AgentRunStatus.Cancelled))
        {
            chat.Say($"the turn {ReportText.Clause(EndedAs(result, tried.Repeated))}; "
                + (result.Status is AgentRunStatus.ContextExhausted or AgentRunStatus.ContextHandedOff
                    ? "the next message begins a new conversation, going on from the conversation so far"
                    : KeptWhole));
        }
    }

    /// <summary>What a turn whose agent failed as an earlier try of it did is said with: another try would only meet it again.</summary>
    internal const string FailedTheSameWay = "as an earlier try did, on the same model, so it is not tried again";

    /// <summary>
    /// How a turn, a launch or the side-task ended other than answered, said after its name: its status, whether it failed as
    /// an earlier try did, then its error whole - that word before the error, which may end as a sentence of its own with what
    /// its stop left, so the leftover is never read as the earlier try's too. The line that says it may go on after it: the
    /// wait's with when the next try is, the chat's and a launch's with what the next message does.
    /// </summary>
    /// <param name="result">How it ended.</param>
    /// <param name="repeated">Whether its last try failed as an earlier one did.</param>
    private static string EndedAs(AgentRunResult result, bool repeated = false)
        => $"ended {result.Status}{(repeated ? $", {FailedTheSameWay}" : string.Empty)}{(result.Error is null ? string.Empty : ": " + result.Error)}";

    /// <summary>
    /// Keeps what a stop of <paramref name="ended"/>'s work left - a turn's, on a client that stores its conversations - to
    /// be said as the chat ends, where nothing says it before: the line of a cut or stopped turn says no error, so its
    /// leftover (<see cref="AgentRunResult.StopLeft"/>) waits for the chat's end; every other turn's line says its error,
    /// which says it (<see cref="StoppedLeavingException.Told(string, string?)"/>), and a completed one holds none. A launch
    /// held open needs none of it: its client says what its end left in its stream, a line of the chat, or in its error.
    /// </summary>
    /// <param name="ended">The turn's result.</param>
    private void KeptUnsaid(AgentRunResult ended)
    {
        if (ended.Status == AgentRunStatus.Cancelled)
        {
            _stopLeft.Add(ended.StopLeft);
        }
    }

    /// <summary>
    /// How a message's turn ended: as its last try did - or, where the person interrupted the turn as that try failed or
    /// as it waited to be tried again, interrupted in its place - holding what every try of it did and used
    /// (<see cref="AgentRunTotals"/>), with the last try's record, and whether that try failed as an
    /// earlier one did. What a stop of the last try left is kept in the result either way
    /// (<see cref="AgentRunResult.StopLeft"/>), and said in its error, but where the line of the wait after that try said it
    /// already (<see cref="AgentRunResult.LeftSaid"/>).
    /// </summary>
    /// <param name="Result">The turn's ending.</param>
    /// <param name="Turn">The last try's record: every try is recorded, a stopped one too, so a message's turn always has one.</param>
    /// <param name="Repeated">Whether the last try failed as an earlier one did, which ended the turn.</param>
    private sealed record Tried(AgentRunResult Result, SideTaskTurn Turn, bool Repeated);

    /// <summary>What a turn's line says of a stop of the command's: the side-task's stop came from outside the turn.</summary>
    private const string CommandStopped = "the command was stopped";

    /// <summary>
    /// A try the side-task's stop ended, as its record and the turn's line say it: Cancelled, in <paramref name="words"/>,
    /// what the stop left after them (<see cref="StoppedLeavingException.Told(string, string?)"/>) and kept apart
    /// (<see cref="AgentRunResult.StopLeft"/>), as every result that says a stop's leftover keeps it.
    /// </summary>
    /// <param name="words">How the stop came.</param>
    /// <param name="left">What the stop left; null where it left nothing.</param>
    /// <param name="did">What the try's launches did and used until the stop, as its run said it; null where no run of it began.</param>
    private AgentRunResult Stopped(string words, string? left, AgentRunResult? did = null)
        => (did ?? new AgentRunResult(AgentRunStatus.Cancelled)) with { Status = AgentRunStatus.Cancelled, FinalText = null, Model = Serving.Model, Error = StoppedLeavingException.Told(words, left), StopLeft = left };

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
    /// <param name="totals">Where each try's ending is summed as it is recorded, one that raised among them: what the turn did and used, every try of it, for the turn's result and for a refusal that ends it with none.</param>
    /// <param name="say">Tells the person each wait before a try again.</param>
    /// <param name="unkept">
    /// Handed what keeping the record met as a try was recorded - a full disk, a file another program holds, a place - never
    /// raised in the try's place: a chat says it in a line and goes on, a one shot says it beside its turn's ending; the try
    /// is tried again, or its answer kept, as it would have been.
    /// </param>
    /// <param name="cancellationToken">The side-task's stop, which ends a wait as it ends a turn.</param>
    private async Task<Tried> TriedAsync(string message, TurnFront front, AgentRunTotals totals, Action<string> say, Action<Exception> unkept, CancellationToken cancellationToken)
    {
        (AgentRunResult Result, SideTaskTurn Turn)? last = null;
        var began = _clock.GetUtcNow();
        var open = false;
        var interrupted = false;

        // Whether a line of the wait after the last try told its failure, what its stop left with it.
        var told = false;

        // What the front saw before this message - another turn's, a launch's - is none of its tries': what they do, every
        // one of them, is the message's.
        front.Seen.Take();
        using var retry = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        RetryEnd<AgentRunResult>? ended = null;

        // Each try is a turn of the record, written as it ends: what it used, cost and answered is its own there, and every
        // try's together in what the turn ends with.
        (AgentRunResult Result, SideTaskTurn Turn) Recorded(AgentRunResult result)
        {
            var turn = TurnOf(result, began);

            _turns = _turns.Add(turn);
            _inAll = AgentUsageReport.Sum(_inAll, result.Usage);
            totals.Add(result);

            if (Unkept(SideTaskStatus.Open) is { } failed)
            {
                unkept(failed);
            }

            last = (result, turn);
            open = false;
            return (result, turn);
        }

        try
        {
            ended = await Retrying.RunAsync<AgentRunResult>(
                async (tries, token) =>
                {
                    var pressed = Interrupts.Presses;
                    began = _clock.GetUtcNow();
                    open = true;
                    told = false;
                    var (result, _) = Recorded(await TurnAsync(message, front, raising: did => Recorded(did), token).ConfigureAwait(false));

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
                new RetryWatch(
                    $"the turn of side-task '{_layout.Name}'",
                    waits =>
                    {
                        say(waits.Line());

                        // The wait's first line tells what the try's stop left; each after it is the same wait's.
                        if (!told)
                        {
                            told = true;
                            totals.WentOnPast();
                            front.Seen.Left(last?.Result.StopLeft, told: true);
                        }
                    },
                    SideTaskService.RetryFirstWait,
                    Bound: null,
                    _clock),
                retry.Token).ConfigureAwait(false);
        }
        finally
        {
            Interrupts.WhileTurning(null);
        }

        // The first try is always made (Retrying): a stop asked before it, or as a try runs, ends that try's launch, which
        // the turn answers Cancelled (TurnAsync) - the one catch of the side-task's stop in a try, what the stop left said in
        // its error - and the try records as every try is; a stop between two tries ends the turn with the try that last
        // ended, as it was recorded. Every token a try's work is handed descends from the turn's, so a stop that ends that
        // work finds the turn stopped: a cancellation a try raises with the turn not stopped is the try's own failure,
        // raised through as it came. Where the retry still takes a try that raised one for the stop - a stop asked once the
        // turn had let it through - that try is recorded too, as the stop ended it, so a message's turn always has one: a
        // bare stop, which left nothing, for the retry takes no stop that says what it left (Retrying.RunAsync).
        var (final, turn) = open || last is not { } recorded
            ? Recorded(Stopped(CommandStopped, left: null))
            : recorded;

        // The turn ends as its last try did, with what every try did and used. What the last try's stop left is said once: by
        // the wait's line where one told that failure, which the turn's ending then never says again
        // (AgentRunTotals.WentOnPast) - and by the ending where a press or a stop came before any line did.
        var stands = totals.Finished(final.Model);

        // A turn the person interrupted as it failed, or as it waited to be tried again, ends interrupted, its next launch
        // never begun - and holds what its tries did and used, as every other ending does.
        var result = interrupted && Failing(final) is not null
            ? stands with { Status = AgentRunStatus.Cancelled, Error = StoppedLeavingException.Told(AgentRunner.CutBeforeItBegan, stands.StopLeft) }
            : stands;

        return new Tried(result, turn, ended?.Kind == RetryEndKind.Repeated);
    }

    /// <summary>
    /// What a try's ending is where its agent failed in a way another try may mend - it ended failed, with an answer that
    /// did not read, on a model it was not asked for, stalled or past its time, as the walk of an order reads a failed
    /// agent - said as the person reads it, with the digest a repeat is told by: the model it ended on, how and why - the
    /// why apart from what the try's stop left (<see cref="AgentRunResult.ErrorApart"/>), and as the sentence it is either
    /// way, for what is left is named anew each try and one failure is never two for it. Null
    /// for every other ending, and for a failure no try of the turn's mends: the provider's service failing past its client's
    /// own tries, which every model of the order is reached through, and a key the provider refused.
    /// </summary>
    /// <param name="result">The try's result.</param>
    private static (string Failure, string Digest)? Failing(AgentRunResult result)
        => result.Status is AgentRunStatus.Failed or AgentRunStatus.InvalidOutput or AgentRunStatus.WrongModel or AgentRunStatus.Stalled or AgentRunStatus.TimedOut
            && !result.ServiceFailed
            && result.KeysRefused.Count == 0
                ? ($"the turn {EndedAs(result)}", $"{result.EndedOn}\n{result.Status}\n{(result.ErrorApart is { } why ? ReportText.Sentence(why) : null)}")
                : null;

    /// <summary>
    /// Begins a launch held open for the chat, with the first of <paramref name="lines"/> as its prompt and the rest
    /// posted to it; each interrupt cuts its current turn alone, and only the command's own stop ends it hard.
    /// </summary>
    /// <param name="lines">The lines it is given, in order.</param>
    /// <param name="front">The chat's front.</param>
    /// <param name="stop">The side-task's stop, which each line's context pack waits on joined with the launch's interrupt (<see cref="MakePack"/>).</param>
    /// <param name="alreadyWritten">How many of the first lines the transcript holds already: given to the launch before, which never answered them.</param>
    private Launch Begin(IReadOnlyList<string> lines, TurnFront front, CancellationToken stop, int alreadyWritten = 0)
    {
        var launch = new Launch { Entry = Serving, Isolated = _now.Isolation.Record };

        front.Seen.LaunchBegins(alreadyWritten);

        // Every press reaches the launch, whose client cuts the turn under way and leaves it be between turns; what is
        // said of it is whether a turn was under way. Wired before the launch is begun: its first turn may begin, and a
        // press come, before the call that begins it has returned here.
        Interrupts.WhileTurning(_ =>
        {
            launch.Interrupt.Interrupt();
            return front.Seen.TurnUnderWay;
        });

        launch.Run = RunWithLegsAsync(Request(lines[0], launch.Messages, launch.Interrupt, stop) with { Raised = ended => launch.Raised = ended }, front, _launching);
        launch.Given.Add(lines[0]);

        foreach (var line in lines.Skip(1))
        {
            Post(launch, line, stop);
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
        var alreadyWritten = Math.Max(0, front.Seen.Given - (ended.Given.Count - unsaid.Count));

        // The walk's move, handed back: the chat goes on by the order the walk would have moved to, from that move.
        var moved = !chosen && result?.GoesOnBy is not null;

        if (moved)
        {
            _now = _now with { Order = result!.GoesOnBy!.Order };
            _moved = result.GoesOnBy.Moved;
        }

        if (result is { } done && done.Status is not AgentRunStatus.Completed)
        {
            chat.Say($"{LaunchEnded(done)}; the next message begins a new launch, going on from the conversation so far");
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

        var again = Begin(lines, front, cancellationToken, alreadyWritten);
        again.Retried = true;

        return again;
    }

    /// <summary>
    /// How a launch that ended other than completing is said to the person: its status, and its error - which says what a
    /// stop of its work left (<see cref="StoppedLeavingException.Told(string, string?)"/>) - where it has one.
    /// </summary>
    /// <param name="done">The launch's result.</param>
    private static string LaunchEnded(AgentRunResult done)
        => $"the agent's launch {EndedAs(done)}";

    /// <summary>
    /// Ends a launch - its messages closed where it is still open - and records what it did: the turns it ended, what it
    /// used, and its ending, its last turn's, compacting the conversation where it outgrew its context.
    /// </summary>
    /// <param name="launch">The launch.</param>
    /// <param name="front">The chat's front.</param>
    /// <param name="chat">The chat.</param>
    /// <param name="leaving">
    /// Whether the chat is ending, so how the launch ended is said here, nothing going on from it to say it: an ending of
    /// its own, with its error.
    /// </param>
    /// <returns>
    /// How it ended, where it said; and the lines given to it that no turn of it answered, in order - by its client's
    /// own count of the messages it answered (<see cref="AgentRunResult.MessagesAnswered"/>): a line written to it and
    /// never taken, or taken by a turn that ended without answering, is one.
    /// </returns>
    private async Task<(AgentRunResult? Result, IReadOnlyList<string> Unsaid)> EndAsync(Launch launch, TurnFront front, SideTaskChat chat, bool leaving)
    {
        // A launch is ended once: asked again - the chat's end, where going on from it raised - it answers what it came to,
        // counting and saying nothing again.
        if (launch.Ending is { } ending)
        {
            return ending;
        }

        launch.Messages.Complete();
        Interrupts.WhileTurning(null);

        AgentRunResult? result = null;

        try
        {
            result = await launch.Run.ConfigureAwait(false);
        }
        catch (Exception stopped) when (KnownCauses.StoppedWithoutDefect(stopped))
        {
            // The command was stopped; what the launch had said is in its stream, and what the stop left of its making,
            // and what was met beside it - its result that could not be written - is said as the chat ends.
            StopMet(stopped);
        }
        catch (Exception raised) when (KnownCauses.UnplacedOrPlace(raised))
        {
            chat.Say($"the launch was refused: {KnownCauses.PartWay(raised).Why}");
        }

        // What the launch did and used, however it ended: its result, or what its run said of one that raised.
        var did = result ?? launch.Raised;
        IReadOnlyList<string> unsaid = [.. launch.Given.Skip(did?.MessagesAnswered ?? 0)];

        // The chat ends with the launch, so nothing goes on from it to say how it ended: an ending of its own is said here,
        // its error saying what a stop of its work left. One the person's leaving ended completed, or never began, has none
        // to say: what its end left is a line of the chat already, said in its stream as it ended.
        if (leaving && result is { Status: not (AgentRunStatus.Completed or AgentRunStatus.Cancelled) } done)
        {
            chat.Say(LaunchEnded(done));
        }

        RecordEnded(launch, front);

        // The launch's ending is its last turn's where the launch ended at that turn's own end, as its client says it - the
        // turns before it ended inside the launch, which went on; where it ended anywhere else - its program gone between
        // two turns or in one, a bound passed - the turns recorded keep their own endings.
        if (result is { EndedWithItsLastTurn: true } && launch.Recorded > 0)
        {
            _turns = _turns.WithLast(_turns[^1] with { Status = result.Status });
        }

        _inAll = AgentUsageReport.Sum(_inAll, did?.Usage);
        launch.Ending = (result, unsaid);
        KeptGoingOn(chat);

        return (result, unsaid);
    }

    /// <summary>
    /// Keeps what the side-task's stop, caught as <paramref name="stopped"/>, brings for the chat's ending to say: what it
    /// left of the work's making (<see cref="StoppedLeavingException.SaidOf"/>), and what was met beside it on the way out
    /// (<see cref="KnownCauses.ApartFromTheStop"/>) - a record of a launch's run that could not be written among the ways -
    /// so neither is dropped with the stop.
    /// </summary>
    /// <param name="stopped">The stop, as it was caught.</param>
    private void StopMet(Exception stopped)
    {
        _stopLeft.Add(StoppedLeavingException.SaidOf(stopped));

        if (KnownCauses.ApartFromTheStop(stopped) is { } met)
        {
            _metBesideTheStop.Add(met);
        }
    }

    /// <summary>
    /// Records each turn of the open launch that ended since the last were recorded - one record each, from when it began,
    /// the agent taking the message it answers, with the model that served it, what it used and the isolation the launch's
    /// process was started under, however the chat was set up again since - among the side-task's turns, for its record to
    /// keep (<see cref="KeptGoingOn"/>), so each turn reaches its record as it ends, whatever the person types meanwhile.
    /// </summary>
    /// <returns>Whether any turn ended since the last were recorded.</returns>
    private bool RecordEnded(Launch launch, TurnFront front)
    {
        var ended = front.Seen.TakeEnded();

        if (ended.Count == 0)
        {
            return false;
        }

        foreach (var turn in ended)
        {
            _turns = _turns.Add(new SideTaskTurn(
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
                Isolation = launch.Isolated,
            });
        }

        launch.Recorded += ended.Count;
        return true;
    }

    /// <summary>
    /// Keeps the side-task's record as a chat goes on (<see cref="Kept"/>): one that cannot be written - a full disk, a file
    /// another program holds, a place the walk could not see past - is said in a line of the chat, in the words of the one
    /// answer of a side-task's refusal (<see cref="KnownCauses.PartWay(Exception)"/>), and the chat goes on, what it left unwritten
    /// written at its next keeping.
    /// </summary>
    /// <param name="chat">Where the person is told.</param>
    private void KeptGoingOn(SideTaskChat chat)
    {
        if (Unkept(SideTaskStatus.Open) is { } failed)
        {
            chat.Say(Unwritten(failed));
        }
    }

    /// <summary>
    /// The chat's line for a record that could not be written as it went on, in the words of the one answer of a side-task's
    /// refusal (<see cref="KnownCauses.PartWay(Exception)"/>).
    /// </summary>
    /// <param name="unkept">What keeping the record met.</param>
    private static string Unwritten(Exception unkept) => $"the side-task's record could not be written: {KnownCauses.PartWay(unkept).Why}";

    /// <summary>
    /// Keeps the side-task's record (<see cref="Kept"/>), answering rather than raising what a record that cannot be written
    /// meets - a full disk, a file another program holds, a place the walk could not see past (<see cref="KnownCauses.UnplacedOrPlace"/>):
    /// handed back for whoever keeps it to say beside what it is doing, never in its place - a chat's line, a one shot's
    /// answer, the chat's ending. Null where the record was kept; anything else it meets, a defect, is raised as it came.
    /// </summary>
    /// <param name="status">How the side-task stands.</param>
    private Exception? Unkept(SideTaskStatus status)
    {
        try
        {
            Kept(status);
            return null;
        }
        catch (Exception unkept) when (KnownCauses.UnplacedOrPlace(unkept))
        {
            return unkept;
        }
    }

    /// <summary>
    /// <paramref name="request"/> run once the leg tools by the ground the turn runs on now are given it
    /// (<see cref="WithLegsAsync"/>): what a launch held open runs, and each turn after it.
    /// </summary>
    /// <param name="request">The launch's request.</param>
    /// <param name="front">What the launch's turns are told through.</param>
    /// <param name="cancellationToken">Stops the launch.</param>
    private async Task<AgentRunResult> RunWithLegsAsync(AgentStepRequest request, TurnFront front, CancellationToken cancellationToken)
        => await _runner.RunAsync(await WithLegsAsync(request, cancellationToken).ConfigureAwait(false), front, cancellationToken).ConfigureAwait(false);

    /// <summary>
    /// <paramref name="request"/> with the leg tools by the ground the turn runs on now - a /model or /effort that set the
    /// side-task up again keeps them to the ground it set - read as the turn begins, what <c>run_runner</c> offers among
    /// them read from the commit the tree's HEAD names; none where the side-task has none.
    /// </summary>
    private async Task<AgentStepRequest> WithLegsAsync(AgentStepRequest request, CancellationToken cancellationToken)
        => _legs is null ? request : request with { Legs = await _legs(_now.Ground, cancellationToken).ConfigureAwait(false) };

    /// <summary>The request of one turn of the side-task, or of one launch held open for the chat.</summary>
    /// <param name="message">The person's message, whole.</param>
    /// <param name="messages">The channel a launch held open reads the later messages from; null where each message is its own run.</param>
    /// <param name="interrupt">The signal that cuts the turn the message is for: the one turn's, or the launch's current turn alone.</param>
    /// <param name="stop">The side-task's stop the message is sent under, which its context pack waits on joined with <paramref name="interrupt"/> (<see cref="MakePack"/>).</param>
    private AgentStepRequest Request(string message, AgentMessages? messages, AgentTurnInterrupt interrupt, CancellationToken stop)
    {
        _attempts++;

        var (conversation, compacted, continuation) = GoingOn();

        // The message goes as typed: the side-task's graph, where it was given one, pushes nothing, and makes the message's
        // context pack for its tool - a launch held open's later lines make theirs as they are posted (Post).
        MakePack(message, interrupt, stop);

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
                _layout.Directory)
            {
                Downloads = Repository.RunDownloads.OfSideTask(_common.Context.Layout.MainCheckoutRoot, _layout.Name, _record.Began),
            },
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
            KeepsStanding = true,
            Graph = _graph?.Support(_now.Ground),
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
    /// <param name="stop">The side-task's stop, which the line's context pack waits on joined with the launch's interrupt (<see cref="MakePack"/>).</param>
    private bool Post(Launch launch, string line, CancellationToken stop)
    {
        MakePack(line, launch.Interrupt, stop);
        return launch.Post(line);
    }

    /// <summary>
    /// Makes the context pack of the person's message where the side-task has a graph (<see cref="SideTaskGraph.MakePack"/>),
    /// its reads of the graph's view waiting on the stop the person's presses reach while it is made - the one owner of that
    /// stop: <paramref name="stop"/>, the side-task's - a chat's second press, a one shot's first where no turn runs to cut -
    /// joined with <paramref name="cut"/>, the interrupt of the turn the message is for, which the press that cuts that
    /// turn raises (<see cref="AgentTurnInterrupt.Joined"/>). Never the stop the command or a launch runs under, which no
    /// press reaches.
    /// </summary>
    /// <param name="message">The person's message, whole, as typed.</param>
    /// <param name="cut">The interrupt of the turn the message is for: the one turn's, or the launch's.</param>
    /// <param name="stop">The side-task's stop.</param>
    private void MakePack(string message, AgentTurnInterrupt cut, CancellationToken stop)
    {
        if (_graph is null)
        {
            return;
        }

        using var packing = cut.Joined(stop);
        _graph.MakePack(message, packing.Token);
    }

    /// <summary>
    /// The turn's record, from the run's result: when it began, what it ran on, how it ended and the isolation the runner
    /// recorded of it - the mechanism where an attempt started a process of the agent's, else that none was needed; none
    /// where the turn was stopped before its run began.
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
    /// holds the side-task. Of the turns, those added since its log was last appended to are written, and the last it
    /// appended where that one was written over since - a turn is never otherwise changed once added
    /// (<see cref="SideTaskStore.Write"/>) - after where this process last left the log (<see cref="_logged"/>), whatever the
    /// record's own write met then: so each turn is written once however many keepings fail, and the record naming them is
    /// written by the keeping that lands. Of the turns, only those added or written over since the last keeping looked at
    /// them are looked at (<see cref="_looked"/>), whatever that keeping's writes met: each turn looked at once too.
    /// </summary>
    /// <param name="status">How the side-task stands.</param>
    private void Kept(SideTaskStatus status)
    {
        _conversation = ConversationIn(_stream.Fold());

        var turns = _turns;
        var record = _record with
        {
            LastSpoke = turns.Count > _record.Turns.Count ? _clock.GetUtcNow() : _record.LastSpoke,
            Status = status,
            RunsOn = _now.RunsOn,
            Conversation = _conversation,
            InAll = _inAll,
            Turns = turns,
            TurnsKept = _logged.Ends,
        };

        var kept = _owner.Keep(
            _layout,
            record,
            Since(_logged.Turns, turns),
            logged: ends => _logged = (turns, ends),
            lookedFrom: Since(_looked, turns),
            looked: () => _looked = turns);

        if (kept is not null)
        {
            _record = kept;
        }
        else
        {
            _output.Warn(SideTaskService.RunCommand, $"side-task '{_layout.Name}' is held by another process now; its record was left as that process keeps it");
        }
    }

    /// <summary>
    /// The index of the first of <paramref name="now"/> added or written over since <paramref name="was"/>: the count
    /// <paramref name="was"/> held, less one where its last turn was written over since - a turn is never otherwise changed
    /// once added, and only the last is written over - asked of that one turn alone, never every turn again.
    /// </summary>
    /// <param name="was">The turns as they stood then.</param>
    /// <param name="now">The turns as they stand now: <paramref name="was"/>, its last perhaps written over, and those added.</param>
    private static int Since(IReadOnlyList<SideTaskTurn> was, IReadOnlyList<SideTaskTurn> now)
        => was.Count > 0 && !ReferenceEquals(now[was.Count - 1], was[^1]) ? was.Count - 1 : was.Count;

    /// <summary>
    /// The stored conversation the side-task's stream names last, where it holds one it can go on with: the session's
    /// id with the client and provider that began it, and only where its <c>conversation.jsonl</c> is there - a client
    /// that renders its conversations, Claude Code among them, names a session of its own that no conversation can be
    /// handed to. Null where none is, and where the last run that worked outgrew its model's context
    /// (<see cref="ConversationFold.Outgrown"/>): handed again, it would meet the same wall.
    /// </summary>
    /// <param name="fold">The side-task's stream, folded as one conversation as it grows.</param>
    private AgentSessionRef? ConversationIn(ConversationFold fold)
    {
        if (fold.Outgrown)
        {
            return null;
        }

        var last = fold.LastSession;

        return last?.SessionId is { } id
            && _fileSystem.IsFileOrUnlooked(Path.Combine(OrchestratorLayout.SessionDirectoryIn(_layout.SessionsDirectory, id), "conversation.jsonl"))
            ? new AgentSessionRef(last.Client, last.Provider ?? string.Empty, id)
            : null;
    }

    /// <summary>
    /// How the side-task's next turn goes on, read from its stream - the one owner of it for a chat's every turn and
    /// launch and for a side-task opened again, in this process or a later one. Where the last run that worked outgrew
    /// its model's context (<see cref="ConversationFold.Outgrown"/>), no stored conversation is handed and the engine's compaction of the
    /// conversation is carried in the next conversation's first message, before the person's next message as its task
    /// (<see cref="AgentCompacted.BeforeItsTask"/>), said by the runner as a <see cref="DssHarness.Core.Agents.Compacted"/>
    /// event and counted as a launch given it begins the conversation - as a step's answer <c>compact</c> is, and said once,
    /// never by a launch that never started, which leaves the conversation outgrown for the next. Otherwise the
    /// stored conversation goes on where there is one, and where the next turn begins a conversation of its own - a new
    /// launch, another provider's model, a fallback - the conversation so far is carried in its first message, reduced
    /// as the engine's compaction reduces it; where the stored conversation is handed, the client sends none of it, and it
    /// is never reduced (<see cref="AgentContinuationText.WhenRead"/>): a chat that goes on in its stored conversation
    /// reduces it at no turn, so going on is linear in its turns. What is reduced is the conversation as it stood when the
    /// turn was asked (<see cref="ConversationSoFar"/>, taken in a step), never as the stream grows after - its events
    /// made into a list only where it is reduced.
    /// </summary>
    private (AgentSessionRef? Conversation, AgentCompacted? Compaction, AgentContinuationText? Continuation) GoingOn()
    {
        var fold = _stream.Fold();

        if (fold.Outgrown)
        {
            return (null, Reduced(fold.Whole) is { } record ? record with { Why = AgentCompaction.OutgrewItsContext, BeforeItsTask = true } : null, null);
        }

        var asked = fold.Whole;

        return (_conversation, null, _turns.Count > 0 ? AgentContinuationText.WhenRead(_ => Task.FromResult(Reduced(asked)?.Record)) : null);
    }

    /// <summary>
    /// The conversation so far, reduced as the engine's compaction reduces a stream (<see cref="AgentCompaction"/>): the
    /// first message whole, every later message of the person's whole, the last iterations word for word and every
    /// earlier one shortened - null where nothing streamed yet.
    /// </summary>
    /// <param name="asked">The side-task's stream as one conversation, as it stood when the turn was asked.</param>
    private AgentCompacted? Reduced(ConversationSoFar asked)
        => asked.Empty
            ? null
            : AgentCompaction.Reduce(
                asked.Items(),
                asked.Left,
                AgentCompactionBounds.Of(_common.Context.Config.AgentContext?.Compaction),
                _now.Ground,
                Runtime.KeptResults.Of(_fileSystem, _layout.Directory));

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
            chat.Say($"{ReportText.Clause(refused!.Message)}; the next message goes to {Serving.Model} as before");
            return Commanded.None;
        }

        _now = setUp;
        _moved = null;
        KeptGoingOn(chat);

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

        /// <summary>
        /// The isolation its process was started under, which each of its turns' records names: every turn of it runs in that
        /// process, whatever the chat is set up on by the time one is recorded.
        /// </summary>
        public required Isolation.AgentIsolationRecord Isolated { get; init; }

        /// <summary>The channel the person's later lines reach it through.</summary>
        public AgentMessages Messages { get; } = new();

        /// <summary>The signal that cuts its current turn alone.</summary>
        public AgentTurnInterrupt Interrupt { get; } = new();

        /// <summary>The launch's run.</summary>
        public Task<AgentRunResult> Run { get; set; } = Task.FromResult(new AgentRunResult(AgentRunStatus.Failed));

        /// <summary>What its run came to, where it raised and answered no result (<see cref="AgentStepRequest.Raised"/>); null otherwise.</summary>
        public AgentRunResult? Raised { get; set; }

        /// <summary>Every line given to it, in order, the first its prompt: each as the person typed it, for a new launch to be given again.</summary>
        public List<string> Given { get; } = [];

        /// <summary>How many of its turns the side-task's record holds.</summary>
        public int Recorded { get; set; }

        /// <summary>Whether it was begun to send again the lines an ended launch never took.</summary>
        public bool Retried { get; set; }

        /// <summary>
        /// What ending it came to (<see cref="EndAsync"/>), once it was ended: how it ended, where it said, and the lines no turn
        /// of it answered; null until then. A launch is ended once - what it used counted once, its ending said once -
        /// however many ways out ask it again: the chat going on from it, and the chat's end where that going on raised.
        /// </summary>
        public (AgentRunResult? Result, IReadOnlyList<string> Unsaid)? Ending { get; set; }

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

        /// <summary>
        /// Whether nobody talks with the agent: its one shot's agent is asked for a handoff before its conversation is full,
        /// for the message that goes on with it, where a chat's goes on to the answer its person waits for.
        /// </summary>
        public bool OneShot => _say is null;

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
                    Write(message.Text, Indent);

                    break;

                case MessageSent sent when sent.Which is AgentMessageKind.FirstPrompt or AgentMessageKind.ChatMessage:
                    // A line given again, which the launch before never answered, is in the transcript once already.
                    if (!Seen.OneGiven())
                    {
                        break;
                    }

                    Write(string.Empty);
                    Write("person:");
                    Write(AgentPromptParts.TaskOf(sent), Indent);

                    break;

                case TurnStarted:
                    Seen.TurnBegan();
                    break;

                case WaitingToRetry waiting:
                    // A wait before the run is given to its client - the gate's, a retry's - is said as it begins, so the
                    // chat is never silent while it waits; a second interrupt ends it.
                    Said($"{waiting.Cause}: waiting {Math.Ceiling(waiting.Delay.TotalSeconds).ToString(System.Globalization.CultureInfo.InvariantCulture)} s");
                    Write($"waiting: {waiting.Cause}", Indent);
                    break;

                case MessagesDropped dropped:
                    Said($"the interrupt dropped {ReportText.Counted(dropped.Count, "message")} the agent had not taken yet; send again what still stands");
                    Write($"dropped: {ReportText.Counted(dropped.Count, "message")} not taken", Indent);
                    break;

                case ToolCallFinished finished:
                    var of = finished.Input.Length > 96 ? finished.Input[..96] + "..." : finished.Input.Replace("\n", " ", StringComparison.Ordinal);
                    Said($"> {finished.Id} {of}".TrimEnd());
                    Write($"> {of}", Indent);
                    break;

                case PermissionDenied denied:
                    Seen.Denied($"{denied.Tool} {denied.Subject}: {denied.Reason}");
                    Said($"denied: {denied.Reason}");
                    Write($"denied: {denied.Reason}", Indent);
                    break;

                case FallbackStarted moved:
                    // What the launch moved from left is said with the move - and, where no chat is there to be told the
                    // move, kept for the turn's answer to say.
                    Said(StoppedLeavingException.Told($"{moved.FromModel} -> {moved.ToModel} ({moved.Why})", moved.Left));
                    Write(StoppedLeavingException.Told($"moved to {moved.ToModel}: {moved.Why}", moved.Left), Indent);
                    Seen.Left(moved.Left, told: _say is not null);
                    break;

                case Compacted compacted:
                    // The one place a compaction is said: as the run given it begins.
                    Said($"compacted: {compacted.Why}; this turn begins a new conversation from what it holds");
                    Write($"compacted: {compacted.Why}", Indent);
                    break;

                case Notice notice:
                    Said(notice.Text);
                    Write(notice.Text, Indent);

                    if (notice.SaysLeft)
                    {
                        Seen.Left(notice.Text, told: _say is not null);
                    }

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

        /// <summary>
        /// Writes <paramref name="text"/> in the transcript, each of its lines (<see cref="AppendLog.LinesOf"/>) after
        /// <paramref name="indent"/> - what a model, a person or a program said kept a line to a line, whatever it holds.
        /// </summary>
        private void Write(string text, string indent = "")
        {
            try
            {
                _transcript ??= AppendLog.Open(_fileSystem, _layout.TranscriptFile);

                foreach (var line in AppendLog.LinesOf(text))
                {
                    _transcript.Append(indent + line);
                }
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
            {
                // The transcript is the person's copy of the conversation; the stored stream is the record. A
                // transcript that cannot be written stops nothing.
            }
        }

        /// <summary>What a line said within a turn's part of the transcript begins with.</summary>
        private const string Indent = "    ";
    }

    /// <summary>
    /// What the turns were seen to do, filled from the run's drain and taken whole by the chat: the denials of a message's
    /// tries and what their launches left, with what of it no line told the person - for runs that are each one turn of the
    /// side-task's - and, for a launch held open for a chat, each turn of the agent's as it ended, from when it began, how
    /// many of the person's messages the launch was given and how many of them wait, written and not taken, by its
    /// client's own count - every touch under one lock, and what is taken handed across as copies.
    /// </summary>
    /// <param name="clock">Tells when a turn began and ended.</param>
    internal sealed class SeenTurns(TimeProvider clock)
    {
        private readonly Lock _gate = new();
        private readonly List<string> _denials = [];
        private readonly List<EndedTurn> _ended = [];
        private StoppedLeavingException.Leftovers _left = new();
        private StoppedLeavingException.Leftovers _untold = new();
        private TaskCompletionSource _turnEnded = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private DateTimeOffset? _began;
        private int _given;
        private int _alreadyWritten;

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

        /// <summary>What the tries of a message so far were seen to do, taken: the next message begins with none of it.</summary>
        public SeenTurn Take()
        {
            lock (_gate)
            {
                var taken = new SeenTurn([.. _denials], _left.Said, _untold.Said);

                _denials.Clear();
                _left = new();
                _untold = new();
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

        /// <summary>A turn of the agent's began: it took the message it answers.</summary>
        public void TurnBegan()
        {
            lock (_gate)
            {
                _began = clock.GetUtcNow();
            }
        }

        /// <summary>
        /// What a stop of one of the launches' work left of its making was said: kept with what the message's launches left
        /// and, where no line told the person, with what its answer is to say (<see cref="SeenTurn.Untold"/>).
        /// </summary>
        /// <param name="left">What was left, as a clause; null where nothing was.</param>
        /// <param name="told">Whether a line told it to the person.</param>
        public void Left(string? left, bool told)
        {
            lock (_gate)
            {
                _left.Add(left);

                if (!told)
                {
                    _untold.Add(left);
                }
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

    /// <summary>What the tries of one message were seen to do, as a copy the side-task holds.</summary>
    /// <param name="Denials">Their denials, as they were said.</param>
    /// <param name="Left">What their launches left and could not take away, as one clause, in the order each was said; null where they left nothing.</param>
    /// <param name="Untold">What of it no line told the person, as one clause, for the answer to say; null where nothing is left to say.</param>
    internal sealed record SeenTurn(IReadOnlyList<string> Denials, string? Left, string? Untold);

    /// <summary>
    /// The side-task's stored stream, read as it grows: each read takes only what was written since the last and folds each
    /// whole line into the one conversation once (<see cref="ConversationFold"/>), so a long chat never reads its stream,
    /// nor walks or copies its events, again from the start - keeping its record and going on are linear in its turns. A
    /// stream that can seek is read on from the fold's place only where it is still the stream folded, told as every
    /// reading of a log from a kept place tells it: its id asked before the lines and again after them
    /// (<see cref="LogId.Steady{T}"/>), held to the one the place's mark names, and the line that ends at the place held to
    /// the one folded there (<see cref="LogLineMark"/>) - never by its length alone; else it is folded from its start.
    /// </summary>
    /// <param name="fileSystem">Reads the stream.</param>
    /// <param name="file">The stored stream.</param>
    internal sealed class StreamTail(IFileSystem fileSystem, string file) : IDisposable
    {
        private ConversationFold _fold = new();

        /// <summary>How many bytes of the stream the fold holds: the whole lines folded, where a stream that can seek is read from.</summary>
        private long _read;

        /// <summary>The mark of the line that ends at <see cref="_read"/>, naming the stream's id as the fold asked it; null where nothing is folded.</summary>
        private LogLineMark? _last;

        /// <summary>Whether the stream can seek, as its first open said: then each fold opens it under its id, never before.</summary>
        private bool _seeks;

        /// <summary>
        /// The stream, where it cannot seek: held open from its first read to the work's end and read on from where it stands
        /// - never read again, nor any byte of it twice - for it stands where the fold does and the bytes it gave past the
        /// fold's last whole line (<see cref="_tail"/>) end. A stream that can seek is opened at each fold and read from the
        /// fold's place, so a torn tail that whoever opens it next to write cuts and writes past
        /// (<see cref="AppendLog.Open(IFileSystem, string, bool)"/>) is followed; one held gives what it gives, each byte once.
        /// </summary>
        private Stream? _held;

        /// <summary>
        /// What the stream gave past the fold's last whole line, carried to the next fold, which reads only what follows it:
        /// half a line still being written, or what a read that failed part way took before it failed. Of a stream that can
        /// seek, read from the fold's place again at each fold, nothing is carried.
        /// </summary>
        private readonly MemoryStream _tail = new();

        /// <summary>How many of <see cref="_tail"/>'s bytes were looked through for a line's end, and hold none.</summary>
        private int _looked;

        /// <summary>
        /// How many bytes the folds have looked through for a line's end, in all: of a stream that cannot seek, each byte once
        /// however many folds a line is written across - the measure a row holds that work to.
        /// </summary>
        internal long LookedThrough { get; private set; }

        /// <summary>The most bytes carried at once (<see cref="_tail"/>): a line and a piece at the most, the measure a row holds the folds to.</summary>
        internal long CarriedAtMost { get; private set; }

        /// <summary>
        /// The stream so far, folded as one conversation: every event it holds, each folded once, in order; empty where nothing
        /// streamed yet.
        /// </summary>
        /// <remarks>
        /// Of a stream that cannot seek, each byte is read once, looked through for a line's end once and moved at most once,
        /// however many folds meet half a line or fail part way: work linear in its bytes. One that can seek is read from the
        /// fold's place at each fold - the half line a fold met read again by the next.
        /// </remarks>
        /// <exception cref="IOException">The stream could not be opened or read: the whole lines of the pieces read before the failure are folded, the fold's place past them, and only what follows the last of them is carried, of a stream that cannot seek, or read again from the fold's place, of one that can.</exception>
        public ConversationFold Fold()
        {
            if (_held is null)
            {
                if (!fileSystem.IsFileOrUnlooked(file))
                {
                    return _fold;
                }

                if (!_seeks)
                {
                    var stream = fileSystem.OpenRead(file);

                    if (stream.CanSeek)
                    {
                        // Opened before its id was asked: let go, and opened again under it.
                        stream.Dispose();
                        _seeks = true;
                    }
                    else
                    {
                        try
                        {
                            Past(stream, _read);
                        }
                        catch
                        {
                            stream.Dispose();
                            throw;
                        }

                        CarryNothing();
                        _held = stream;
                    }
                }

                if (_seeks)
                {
                    return LogId.Steady(() => StoredStream.LogOf(fileSystem, Path.GetDirectoryName(file) ?? string.Empty), FoldedUnder).Read;
                }
            }

            // Read on from where it stands: what a read that fails part way took is folded or carried, the stream standing
            // past it.
            ReadOn(_held!, LogId.None);
            return _fold;
        }

        /// <summary>
        /// The stream, which can seek, folded on from the fold's place where it is the stream folded - the line that ends at
        /// the place the one folded there, and <paramref name="log"/>, the id it says, asked before its lines, the one the
        /// place's mark names (<see cref="LogLineMark.Check"/>, <see cref="LogLineMark.Same"/>) - else from its start.
        /// </summary>
        private ConversationFold FoldedUnder(LogId log)
        {
            if (_last is { } last)
            {
                var at = new LogPlace(_read, 0);

                try
                {
                    last.Check(fileSystem, file, at);
                    last.Same(file, at, log, () => fileSystem.StandingOf(file)?.Length ?? 0);
                }
                catch (LogCutException)
                {
                    // Another stream than the one folded, or one that holds less or other lines: folded from its start.
                    _fold = new ConversationFold();
                    _read = 0;
                    _last = null;
                }
            }

            using var stream = fileSystem.OpenRead(file);
            stream.Seek(_read, SeekOrigin.Begin);
            CarryNothing();
            ReadOn(stream, log);
            return _fold;
        }

        /// <summary>Lets the stream held open go, where one is.</summary>
        public void Dispose()
        {
            var held = _held;
            _held = null;
            held?.Dispose();
        }

        /// <summary>
        /// Folds each whole line the carried bytes hold, and carries what follows the last of them - moved to the start, the
        /// only bytes moved, and looked through no more.
        /// </summary>
        private ConversationFold Folded(LogId log)
        {
            var bytes = _tail.GetBuffer();
            var length = (int)_tail.Length;

            // Only whole lines: a line still being written is folded once it ends. What was looked through holds no end.
            LookedThrough += length - _looked;
            var end = bytes.AsSpan(_looked, length - _looked).LastIndexOf((byte)'\n');

            if (end < 0)
            {
                _looked = length;
                return _fold;
            }

            end += _looked;

            // The mark of the last whole line, taken of the bytes read: the carried bytes begin where a line does.
            var begins = bytes.AsSpan(0, end).LastIndexOf((byte)'\n') + 1;
            _last = LogLineMark.Of(bytes.AsSpan(begins, end + 1 - begins), _read + begins, log);
            _read += end + 1;
            var lines = Encoding.UTF8.GetString(bytes, 0, end + 1);
            Buffer.BlockCopy(bytes, end + 1, bytes, 0, length - end - 1);
            _tail.SetLength(length - end - 1);
            _looked = length - end - 1;

            foreach (var line in lines.Split('\n'))
            {
                if (string.IsNullOrWhiteSpace(line))
                {
                    continue;
                }

                try
                {
                    if (JsonSerializer.Deserialize<AgentEvent>(line.TrimEnd('\r'), JsonStateFile.LineOptions) is { } read)
                    {
                        _fold.Add(read);
                    }
                }
                catch (JsonException)
                {
                    // A torn line a killed writer left takes itself back; the whole ones around it stand.
                }
            }

            return _fold;
        }

        /// <summary>Carries nothing: the stream is read from the fold's place.</summary>
        private void CarryNothing()
        {
            _tail.SetLength(0);
            _looked = 0;
        }

        /// <summary>
        /// Folds what <paramref name="stream"/> holds from where it stands to its end, each piece as it is read - its whole
        /// lines folded at once, what follows the last of them carried - so no more than a line and a piece is ever held,
        /// however long the stream: a read that fails part way leaves what it took folded or carried, the stream standing
        /// past it.
        /// </summary>
        /// <param name="stream">The stream, standing where the fold reads on from.</param>
        /// <param name="log">The id the stream says, asked before its lines; none for a stream held open.</param>
        private void ReadOn(Stream stream, LogId log)
        {
            var buffer = new byte[LogLines.Piece];

            while (stream.Read(buffer, 0, buffer.Length) is var read and > 0)
            {
                _tail.Write(buffer, 0, read);
                CarriedAtMost = Math.Max(CarriedAtMost, _tail.Length);
                _ = Folded(log);
            }
        }

        /// <summary>Reads <paramref name="stream"/>, which cannot seek, past its first <paramref name="count"/> bytes, keeping none of them.</summary>
        private static void Past(Stream stream, long count)
        {
            var buffer = new byte[LogLines.Piece];

            while (count > 0 && stream.Read(buffer, 0, (int)Math.Min(buffer.Length, count)) is var read and > 0)
            {
                count -= read;
            }
        }
    }

    /// <summary>
    /// The side-task's stored stream as one conversation, folded an event at a time as the stream grows, each once - a step
    /// each (<see cref="Work.Step"/>): every event of every turn, the run start of each turn after the first left out, so
    /// what reads the newest attempt of a step reads the whole side-task - its turns numbered on across its runs, each run's
    /// own count going on from the last turn of the run before it, as an attempt's are - and each later turn's first message
    /// the person's alone, as a chat's later message is, never the conversation it carried before it. A message a chat's
    /// launch was given and never answered is read where the launch after it was given it again, never twice: its run's end
    /// says how many it settled (<see cref="RunFinished.MessagesAnswered"/>), the conversation's first message kept whatever
    /// it says. What keeping the record and going on read of it - whether it outgrew its model's context, the last session
    /// it names - is folded with it, so neither walks the conversation again; and so is what a turn that begins a
    /// conversation carries of it: each event is read as an attempt's items as it is appended (<see cref="AgentAttemptReader"/>),
    /// once, so a continuation is made of the items and answers it carries, never of the events read again.
    /// </summary>
    internal sealed class ConversationFold
    {
        /// <summary>
        /// For each event appended to the conversation, in order, the fold's step at which it was taken out of it - a
        /// message a launch never answered, read where the launch after it was given it again - and
        /// <see cref="int.MaxValue"/> where it stands: a mark, never a removal, so nothing is moved and a snapshot reads what
        /// stood at its own step. Its first <see cref="_count"/> are the conversation's: an array of its own, so a snapshot
        /// holds it as it was taken while the fold appends past it - a fuller one is a new array, the one held left as it was.
        /// </summary>
        private int[] _takenOutAt = new int[16];

        /// <summary>How many events were appended to the conversation.</summary>
        private int _count;

        /// <summary>
        /// The conversation's items (<see cref="AgentAttempt.Items"/>), each read once as its event is appended, in order,
        /// each appended once and never moved - its first <see cref="_itemCount"/> the conversation's, held by a snapshot as
        /// <see cref="_takenOutAt"/> is - with the index of the event it came from, so an item whose event was taken out is
        /// out with it.
        /// </summary>
        private (AgentAttemptItem Item, int Event)[] _items = new (AgentAttemptItem, int)[16];

        private int _itemCount;

        /// <summary>Each call's answer the conversation's events gave, in order - a later answer of a call standing for it - appended and held as <see cref="_items"/> are.</summary>
        private ToolCallFinished[] _answers = new ToolCallFinished[16];

        private int _answerCount;

        /// <summary>The one reading of the conversation's events as an attempt's items, an event at a time as each is appended.</summary>
        private readonly AgentAttemptReader _reader = new(AgentAttemptReading.None, anew: false);

        /// <summary>The fold's steps so far, one for each event folded.</summary>
        private int _step;

        /// <summary>Where each of the person's messages of the run read so far stands among the events appended (<see cref="_takenOutAt"/>), in the order the run was given them; null for the conversation's first message, which stays.</summary>
        private readonly List<int?> _given = [];

        private bool _started;
        private bool _asked;
        private int _before;
        private int _last;

        /// <summary>Whether a run that began a session has not ended yet, as the fold stands.</summary>
        private bool _worked;

        /// <summary>
        /// The conversation as folded so far, as it stands now, taken in a step (<see cref="ConversationSoFar"/>): how many
        /// events were folded and at which step, read as it stood however the fold goes on after - never a copy, its events
        /// made into a list only by whoever reduces it.
        /// </summary>
        public ConversationSoFar Whole
            => new(_takenOutAt, _count, _step, _items, _itemCount, _answers, _answerCount, _reader.First, LastSession?.SessionId, _reader.Handoff);

        /// <summary>
        /// Whether the conversation outgrew its model's context: the last run of the stream that worked - one that began a
        /// session and ended any way but <see cref="AgentRunStatus.NotStarted"/> - ended
        /// <see cref="AgentRunStatus.ContextExhausted"/>, or handed off just before (<see cref="AgentRunStatus.ContextHandedOff"/>). A run given the compaction of it begins a session of its own, so
        /// once one has worked the conversation goes on as any does; a run that never began one, or never started all the
        /// same, leaves it as it stood.
        /// </summary>
        public bool Outgrown { get; private set; }

        /// <summary>The last session the conversation names a stored conversation by; null where none does.</summary>
        public SessionStarted? LastSession { get; private set; }

        /// <summary>Folds <paramref name="one"/>, the stream's next event, into the conversation: a step.</summary>
        /// <param name="one">The event.</param>
        public void Add(AgentEvent one)
        {
            Work.Step();
            _step++;
            Read(one);

            switch (one)
            {
                case RunStarted when _started:
                    _before = _last;
                    _given.Clear();
                    _reader.NextRun();
                    return;

                case RunStarted:
                    _started = true;
                    break;

                case RunFinished { MessagesAnswered: { } answered }:
                    foreach (var at in _given.Skip(answered).OfType<int>())
                    {
                        _takenOutAt[at] = _step;
                    }

                    _given.Clear();
                    break;

                case MessageSent { Which: AgentMessageKind.ChatMessage }:
                    _given.Add(_count);
                    break;

                case TurnStarted turn:
                    _last = _before + turn.Turn;
                    Append(turn with { Turn = _last });
                    return;

                case TurnFinished finished:
                    Append(finished with { Turn = _before + finished.Turn });
                    return;

                // Each later turn's first message is the person's: what it carried of the conversation before it is
                // that conversation's, which the stream holds itself, so it stands as the person's message alone.
                case MessageSent { Which: AgentMessageKind.FirstPrompt } sent when _asked:
                    _given.Add(_count);
                    Append(sent with { Text = AgentPromptParts.TaskOf(sent), Which = AgentMessageKind.ChatMessage });
                    return;

                case MessageSent { Which: AgentMessageKind.FirstPrompt }:
                    _given.Add(null);
                    _asked = true;
                    break;
            }

            Append(one);
        }

        /// <summary>
        /// Appends <paramref name="one"/> to the conversation, standing, and reads it as the attempt's next event - the item
        /// and the answer it gives appended with it: each past the last, into a new array of twice the room where the one
        /// held is full - each entry copied a number of times bounded by a constant on the whole, so the fold stays linear in
        /// its events - no entry written below a snapshot's count again, and a mark below it written only at a step later
        /// than the snapshot's (<see cref="ConversationSoFar"/>), which reads it as standing.
        /// </summary>
        private void Append(AgentEvent one)
        {
            Grown(ref _takenOutAt, _count);
            _takenOutAt[_count] = int.MaxValue;

            var (item, answer, _) = _reader.Read(one);

            if (item is not null)
            {
                Grown(ref _items, _itemCount);
                _items[_itemCount++] = (item, _count);
            }

            if (answer is not null)
            {
                Grown(ref _answers, _answerCount);
                _answers[_answerCount++] = answer;
            }

            _count++;
        }

        /// <summary><paramref name="held"/>, or a new array of twice its room holding its first <paramref name="count"/>, where it is full.</summary>
        private static void Grown<T>(ref T[] held, int count)
        {
            if (count == held.Length)
            {
                var grown = new T[held.Length * 2];
                Array.Copy(held, grown, count);
                held = grown;
            }
        }

        /// <summary>What <paramref name="one"/> says of whether the conversation outgrew its context, and of its last session.</summary>
        /// <param name="one">The event.</param>
        private void Read(AgentEvent one)
        {
            switch (one)
            {
                case SessionStarted started:
                    _worked = true;

                    if (started.SessionId is { Length: > 0 })
                    {
                        LastSession = started;
                    }

                    break;

                case RunFinished finished when _worked:
                    // A run that began a session and still never started - its provider not serving the model before
                    // any answer - leaves it as it stood, as one that began none does.
                    if (finished.Status != AgentRunStatus.NotStarted)
                    {
                        Outgrown = finished.Status is AgentRunStatus.ContextExhausted or AgentRunStatus.ContextHandedOff;
                    }

                    _worked = false;
                    break;
            }
        }
    }

    /// <summary>
    /// The side-task's conversation as it stood at one step of its fold (<see cref="ConversationFold.Whole"/>): the fold's
    /// arrays as they were, how many events, items and answers it held and the step it stood at - taken in a step, whatever
    /// the conversation's length - its items those below the count whose event was not taken out by that step. The fold
    /// only appends past the counts and marks an event taken out at a later step, so what this reads never changes however
    /// the fold goes on, whichever thread reads it: a turn's continuation, made where a run that begins a conversation first
    /// reads it, reads the conversation as it stood when the turn was asked - its items and answers alone, which it carries,
    /// never the events they were read from.
    /// </summary>
    /// <param name="takenOutAt">The step at which each event was taken out, as the array held when it was taken.</param>
    /// <param name="count">How many events the fold held.</param>
    /// <param name="step">The fold's step.</param>
    /// <param name="items">The fold's items with the event each came from, as the array held when it was taken.</param>
    /// <param name="itemCount">How many items the fold held.</param>
    /// <param name="answers">The calls' answers, as the array held when it was taken.</param>
    /// <param name="answerCount">How many answers the fold held.</param>
    /// <param name="first">The conversation's first message as it was sent; null where none was.</param>
    /// <param name="left">The last session the conversation names a stored conversation by; null where it names none.</param>
    /// <param name="handoff">The handoff its agent left as its newest run ended; null where it left none.</param>
    internal sealed class ConversationSoFar(
        int[] takenOutAt,
        int count,
        int step,
        (AgentAttemptItem Item, int Event)[] items,
        int itemCount,
        ToolCallFinished[] answers,
        int answerCount,
        string? first,
        string? left,
        string? handoff)
    {
        /// <summary>Whether nothing streamed yet.</summary>
        public bool Empty => count == 0;

        /// <summary>The last session the conversation names a stored conversation by; null where it names none.</summary>
        public string? Left => left;

        /// <summary>
        /// The conversation read as an attempt's items (<see cref="AgentAttempt.Items"/>), as it stood: its items in order,
        /// each call's answer by the call's id - made once by whoever reduces it, a step each (<see cref="Work.Step"/>).
        /// </summary>
        public AgentAttemptItems Items()
        {
            var standing = new List<AgentAttemptItem>(itemCount);
            var answered = new Dictionary<string, ToolCallFinished>(answerCount, StringComparer.Ordinal);

            for (var at = 0; at < itemCount; at++)
            {
                Work.Step();

                if (takenOutAt[items[at].Event] > step)
                {
                    standing.Add(items[at].Item);
                }
            }

            for (var at = 0; at < answerCount; at++)
            {
                Work.Step();
                answered[answers[at].Id] = answers[at];
            }

            return new AgentAttemptItems(first ?? string.Empty, standing, answered) { Handoff = handoff };
        }
    }

    /// <summary>Lets go what the side-task's work holds open: its stored stream, where it is held (<see cref="StreamTail"/>).</summary>
    public void Dispose() => _stream.Dispose();

    /// <summary>A mask that masks nothing, where the side-task's search carries no secret.</summary>
    private sealed class NoMask : ILineMask
    {
        /// <summary>The one that masks nothing.</summary>
        public static readonly NoMask One = new();

        public string Redact(string? text) => text ?? string.Empty;

        public int Cut(string text) => text.Length;
    }
}
