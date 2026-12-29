using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using DssHarness.Core.Output;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;
using DssHarness.Core.Waiting;

namespace DssHarness.Core.Hosts;

/// <summary>
/// The one owner of a host lost while a leg's work ran on it over ssh: what is read as lost - the connection, ssh or the
/// machine, never the work's own end - the tries it is given, 5 s after the try that lost it, and again 10 s after that
/// one, and again 30 s after that - and how long the host keeps the
/// work for the machine that asked to come back.
/// </summary>
/// <remarks>
/// <para>
/// Two lines the host's agent writes decide it. Its completion line says how the work finished, however it finished - a
/// build or a test that failed, crashed or aborted on its own among them - so a request that carried it has a result,
/// which is never tried again: what a flow does next is decided by it. Without it, the agent's started line says whether
/// a session ran: one that ran and ended with no report lost the connection or the machine under it, and a host that
/// stopped answering after it answered once in this command - ssh never connected - ran nothing. Every other end with no
/// report stays as it was: a key the host showed that is not the one known, a login refused, a program missing there -
/// and so does a session whose own DssHarness failed as a defect with no report - the runtime saying an exception ended it,
/// after the agent's own started line whatever the code, or, where the program there gave a code of its own (over ssh none
/// above 128), anywhere, or that code the one a defect has (<see cref="EndedAsADefect"/>): running it again meets the same
/// defect, so it is said, never tried again.
/// Each such end carries what ended it, classified and said in its own words (<see cref="HostCallEnd.Unreported.Cause"/>), for
/// a later try that meets it to be recorded by (<see cref="HostOutageCame.Final"/>), never counted as a host lost.
/// </para>
/// <para>
/// What cannot be told is read as the machine's: a process of the host's ended with no word - the system short of
/// memory, a person, a test that ends DssHarness on purpose, a restart - reads the same, so the work is tried again.
/// </para>
/// </remarks>
public static class HostOutages
{
    /// <summary>
    /// The waits between the tries a lost host is given, each taken after the try before it - three more tries, 5 s after
    /// the one that lost it, again 10 s after that one, and again 30 s after that, so 5, 15 and 45 s after the loss: each
    /// longer than the one before, since a dropped connection is back at once and a machine that starts again is not. They
    /// are the bound of the trying, with no setting of its own.
    /// </summary>
    public static IReadOnlyList<TimeSpan> Schedule { get; } = [TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(30)];

    /// <summary>
    /// The tries <see cref="Schedule"/> gives, as a sentence says them: each wait is taken after the try before it, so the
    /// tries chain - <c>5s after the try that lost it, and again 10s after that one, and again 30s after that</c>, clauses one after another (<see cref="Output.ReportText.Clauses(IEnumerable{string}, string)"/>) - and are never
    /// read as all measured from the loss. The one wording of them, for every help topic that says them.
    /// </summary>
    /// <param name="said">How a wait is written.</param>
    public static string Chained(Func<TimeSpan, string> said)
    {
        ArgumentNullException.ThrowIfNull(said);

        return Output.ReportText.Clauses(
            Schedule.Select((wait, at) => at switch
            {
                0 => $"{said(wait)} after the try that lost it",
                _ when at == Schedule.Count - 1 => $"again {said(wait)} after that",
                _ => $"again {said(wait)} after that one",
            }),
            "and");
    }

    /// <summary>
    /// How many connect timeouts one try may spend reaching the host: a pinned address, the name once the pin is dropped,
    /// and the name's own lookup, which no setting bounds and is given one more.
    /// </summary>
    public const int ConnectsPerTry = 3;

    /// <summary>
    /// How long a host keeps a leg's work for the machine that asked to come back once their connection has ended, built
    /// from <paramref name="connection"/>'s own settings and <see cref="Schedule"/>: the machine that asked may notice the
    /// end two keep-alives after the host did, then waits each of the schedule's waits, and each try may spend the wake
    /// window and <see cref="ConnectsPerTry"/> connect timeouts before it reaches the host.
    /// </summary>
    /// <param name="connection">The connection the work was asked over.</param>
    public static TimeSpan HoldSpan(HostConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);

        var waits = Schedule.Aggregate(TimeSpan.Zero, (sum, wait) => sum + wait);
        var perTry = TimeSpan.FromSeconds(connection.WakeWaitSeconds + ((long)ConnectsPerTry * connection.ConnectTimeoutSeconds));

        return (TimeSpan.FromSeconds(connection.KeepAliveSeconds) * 2) + waits + (perTry * Schedule.Count);
    }

    /// <summary>
    /// The hold span (<see cref="HoldSpan"/>) as a request carries it to the host: whole seconds, the part of one rounded up.
    /// </summary>
    /// <param name="connection">The connection the work is asked over.</param>
    public static int HoldSeconds(HostConnection connection) => (int)Math.Ceiling(HoldSpan(connection).TotalSeconds);

    /// <summary>
    /// What one request to a host's agent over ssh came to, by what it carried: its report, a host lost, or an end that is
    /// neither, left as it was - for every request alike, a held run's, a sync's, a log's read, a wait for one lost.
    /// </summary>
    /// <param name="result">
    /// What running the request through the connection produced: for a held run, its standard error what the connection
    /// carried but the run's own lines (<see cref="HostAgentProtocol.Unrelayed"/>).
    /// </param>
    /// <param name="started">
    /// What the agent said of its own start, as the reader of the connection's lines read it while they arrived
    /// (<see cref="HostAgentStart"/>).
    /// </param>
    /// <param name="reported">Whether its completion line arrived (<see cref="HostAgentLines.Finished"/>).</param>
    /// <param name="through">The connection it ran over: an ssh connection's ends alone are ever read as a host lost.</param>
    public static HostCallEnd Classify(ProcessResult result, HostAgentStart started, bool reported, HostConnection through)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(through);

        // The report says how the work finished, whatever came after it: a result, never a host lost.
        return reported ? new HostCallEnd.Reported() : NoReport(result, started, through);
    }

    /// <summary>
    /// What one request to a host's agent over ssh came to where no report came (<see cref="Classify"/>): a host lost, or an
    /// end no waiting changes - each with what ended it, so a request's end is told one way wherever it is read.
    /// </summary>
    /// <param name="result">What running the request through the connection produced.</param>
    /// <param name="started">
    /// What the agent said of its own start, as the reader of the connection's lines read it while they arrived
    /// (<see cref="HostAgentStart"/>).
    /// </param>
    /// <param name="through">The connection it ran over: an ssh connection's ends alone are ever read as a host lost.</param>
    public static HostCallEnd.Unreported NoReport(ProcessResult result, HostAgentStart started, HostConnection through)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(through);

        // A bound the person configured, reached: as it was. Never a host lost.
        if (result.TimedOut)
        {
            return new HostCallEnd.Ended(string.Create(
                CultureInfo.InvariantCulture,
                $"no report came within the bound set for the work, {result.Duration.TotalSeconds:0} s"));
        }

        // A cause is a clause - a wait goes on after it with "; tries again in 5s", and the tries once spent are joined by
        // "; " - so the full stop ssh's own words end with is left off.
        var said = HostProbes.Detail(HostProbes.AsConfigured(result.SaidOnError, through)).TrimEnd('.');

        // Every end but the bound reached and a host that never answered is said one way: what ended the work, its exit
        // code, then what ssh said.
        string Because(string what) => string.Create(CultureInfo.InvariantCulture, $"{what} (exit {result.ExitCode}){said}");

        // A WSL distribution is no ssh host: as it was.
        if (through.Host.Kind != HostKind.Ssh)
        {
            return new HostCallEnd.Ended(Because($"the work on {through.Host} ended with no report"));
        }

        // The host's own DssHarness failed as a defect with no report - after its started line by its own line that says
        // so, whatever the code, which is not read there; before it, or with no such line, only where the program there gave
        // a code of its own (GaveItsOwnCode): running it again meets the same defect, so it ends as it always did - said with
        // its words by the caller - and is never tried again.
        if (EndedAsADefect(result, started, through))
        {
            return new HostCallEnd.Ended(Because($"the host's DssHarness on {through.Host} failed as a defect"));
        }

        if (started != HostAgentStart.Unheard)
        {
            var cause = result.ExitCode == HostProbes.SshFailed || result.BeatLost is { Ended: true }
                ? Because($"the connection to {through.Host} ended while the work ran")
                : Because($"the agent serving the work on {through.Host} ended with no report");

            return new HostCallEnd.Lost(cause, Unreached: false);
        }

        // The host answered earlier in this command - a connection is made only once it has - and now ssh never reached it:
        // nothing ran. Every other end before the agent's first line is as before, which waiting changes nothing of, each said
        // as what it is. A key not the one known, a login refused, a configuration ssh could not read, a program there that
        // gave its own code: no agent served it. A connection that ended for none of these leaves untold whether one began,
        // and is said so far as it is known - told apart here by what tells them apart there (NeverServed).
        if (HostProbes.Unreached(result, through) is { } unreached)
        {
            return new HostCallEnd.Lost($"{through.Host} did not answer: {unreached.TrimEnd('.')}", Unreached: true);
        }

        var ended = SshEnd.Of(result, through)?.Cause switch
        {
            SshCause.KeyRefused => $"the key {through.Host} showed is not the one known for it, so ssh refused it",
            SshCause.LoginRefused => $"{through.Host} refused ssh's login",
            SshCause.NotAgreed => $"ssh and {through.Host} agreed on no way to speak, so no session began",
            SshCause.ConfigurationUnread => $"ssh could not read its own configuration, so it never connected to {through.Host}",
            _ when ProgramEnded(result, through) => $"the host's agent on {through.Host} ended before it served the work",
            _ => $"the connection to {through.Host} ended before the host's agent said it serves the work",
        };

        return new HostCallEnd.Ended(Because(ended));
    }

    /// <summary>
    /// How the host was lost under a question asked of it before any leg's work there - which shell answers, where a program
    /// is, what its DssHarness says of it - or <see langword="null"/> where it answered, or met an end no waiting changes:
    /// a key refused, a login refused, a configuration ssh could not read. Lost is what ssh itself says it lost, as its last
    /// word (<see cref="SshEnd.SaysItLost"/>). Its code beside any other word, or none, is the end of the program there -
    /// a DssHarness the runtime aborted, one a signal ended - which is told at once as what it is.
    /// </summary>
    /// <param name="result">What asking it produced.</param>
    /// <param name="through">The connection it was asked over: an ssh connection's ends alone are ever read as a host lost.</param>
    public static HostCallEnd.Lost? LostUnder(ProcessResult result, HostConnection through)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(through);

        if (through.Host.Kind != HostKind.Ssh || result.TimedOut || result.ExitCode != HostProbes.SshFailed)
        {
            return null;
        }

        return SshEnd.Of(result, through)?.Cause switch
        {
            null when SshEnd.SaysItLost(result, through) => new HostCallEnd.Lost(
                $"the connection to {through.Host} ended before it answered (exit {result.ExitCode}){HostProbes.Detail(HostProbes.AsConfigured(result.SaidOnError, through)).TrimEnd('.')}",
                Unreached: false),
            SshCause.NeverConnected => new HostCallEnd.Lost($"{through.Host} did not answer: {HostProbes.Unreached(result, through)!.TrimEnd('.')}", Unreached: true),
            _ => null,
        };
    }

    /// <summary>
    /// What <paramref name="asked"/> answered, raised as the host lost (<see cref="LostUnder"/>, <see cref="UnreportedIn"/>)
    /// where it was, for the stage that asks to ask again (<see cref="StageAsync{T}"/>).
    /// </summary>
    /// <param name="asked">The question, asked.</param>
    /// <param name="through">The connection it was asked over.</param>
    /// <param name="changing">
    /// What it changes there, as 'as ... was being updated there' says it, where it does: said with the loss, which it may go on past,
    /// and never done again (<see cref="HostCallEnd.Lost.Repeats"/>). <see langword="null"/> for a question, which changes nothing.
    /// </param>
    /// <exception cref="HarnessException">The host was lost under it.</exception>
    public static async Task<ProcessResult> AnsweredAsync(Task<ProcessResult> asked, HostConnection through, string? changing = null)
    {
        ArgumentNullException.ThrowIfNull(asked);

        var result = await asked.ConfigureAwait(false);

        return LostUnder(result, through) switch
        {
            null => result,
            { } lost when changing is null => throw LostAsking(lost),
            { } lost => throw LostAsking(new HostCallEnd.Lost($"{changing}, which may go on, {lost.Cause}", lost.Unreached) { Repeats = false }),
        };
    }

    /// <summary>The refusal a question asked of a host before any leg's work there ends with, where the host was lost under it.</summary>
    /// <param name="lost">How it was lost.</param>
    public static HarnessException LostAsking(HostCallEnd.Lost lost)
    {
        ArgumentNullException.ThrowIfNull(lost);

        return Unreported(lost.Cause, string.Empty, lost);
    }

    /// <summary>
    /// Whether <paramref name="tries"/> left a host lost: a stage of them ended as its last try lost it - every try spent, or
    /// one that is not made again (<see cref="HostCallEnd.Lost.Repeats"/>) - and not as a try after it answered, met an end no
    /// waiting changes, or was stopped.
    /// </summary>
    /// <param name="tries">The tries, each stage's in order.</param>
    public static bool LeftLost(IReadOnlyList<HostOutage> tries)
    {
        ArgumentNullException.ThrowIfNull(tries);

        return tries.Where((tried, at) => tried.Came is HostOutageCame.Lost or HostOutageCame.LostAgain
            && (at + 1 == tries.Count || tries[at + 1] is { Came: HostOutageCame.Spent } or { Try: 1 })).Any();
    }

    /// <summary>
    /// Whether <paramref name="result"/> is the end of a host's DssHarness that failed as a defect: a line on its standard
    /// error, cut by the one rule for a child's output (<see cref="LineSplitter.LinesOf"/>), where the runtime says an
    /// exception ended the process (<see cref="DotNetStackParser.EndedTheProcess"/>), after the agent's own started line -
    /// whatever the code, since only the agent's own words follow that line, and read by the reader of the connection's lines
    /// as they arrived (<see cref="HostAgentStart.HeardThenEndedAsADefect"/>), however much came between the two - or, where
    /// the program there ended by a code of
    /// its own (<see cref="GaveItsOwnCode"/>), that code the one a defect has (<see cref="HarnessExit.InternalError"/>) or
    /// such a line anywhere. Before the started line, beside any other end - the connection's, or over ssh a code above 128,
    /// which an <c>ssh</c> here a signal ended has as well - the line may be any program's of the host's shell, a startup
    /// file's among them, and says nothing of the agent: such an end is untold, and settled before the next request. A held
    /// run's own lines are framed, so a test's crash it relays is never read as one. An end read so is the agent's own, over
    /// ssh or WSL alike: the agent that served the request has ended there, so it is never waited for to end - a held run's
    /// keeper, a process of its own the agent started, may run on after it, its run kept in its journal as any held run's is.
    /// </summary>
    /// <param name="result">What running the request through the connection produced.</param>
    /// <param name="started">
    /// What the agent said of its own start, as the reader of the connection's lines read it while they arrived
    /// (<see cref="HostAgentStart"/>): a line of its own after its started line that says an exception ended it is read
    /// there, as it came, never searched for again in what was kept of the stream, its end alone.
    /// </param>
    /// <param name="through">The connection it ran over.</param>
    internal static bool EndedAsADefect(ProcessResult result, HostAgentStart started, HostConnection through)
        => started == HostAgentStart.HeardThenEndedAsADefect
            || (GaveItsOwnCode(result, through)
                && (result.ExitCode == HarnessExit.InternalError || SaysItsProcessEnded(result.StandardError)));

    /// <summary>Whether a line of <paramref name="text"/> is the runtime saying an exception ended the process.</summary>
    private static bool SaysItsProcessEnded(string text) => LineSplitter.LinesOf(text).Any(DotNetStackParser.EndedTheProcess);

    /// <summary>
    /// Makes <paramref name="attempt"/>'s tries for a lost host, by the one rule of it: the first at once, each later one
    /// after the schedule's next wait (<see cref="Schedule"/>), until one is not lost, the schedule is spent, or
    /// <paramref name="cancellationToken"/> ends it. A try that moved the work on starts the schedule over.
    /// </summary>
    /// <typeparam name="T">What a try answers.</typeparam>
    /// <param name="subject">What the tries are for, as a line names it after <c>waits for</c>: <c>its run on mac-mini</c>.</param>
    /// <param name="attempt">One try: <see cref="RetryTry{T}.Done"/>, or <see cref="RetryTry{T}.Passing"/> with no wait of its own for a host lost.</param>
    /// <param name="tell">Told each wait, as it begins.</param>
    /// <param name="clock">Times the waits.</param>
    /// <param name="cancellationToken">
    /// Ends the tries in a wait between two; handed to each try, whose own work ends on it as that work does - the first
    /// try is made whatever stop came before it (<see cref="Retrying"/>).
    /// </param>
    public static Task<RetryEnd<T>> TryAsync<T>(
        HostWork subject,
        Func<int, CancellationToken, Task<RetryTry<T>>> attempt,
        Action<WaitTold> tell,
        TimeProvider clock,
        CancellationToken cancellationToken)
        => Retrying.RunAsync(attempt, new RetryWatch(subject.Said, tell, Schedule[0], Bound: null, clock, Schedule), cancellationToken);

    /// <summary>
    /// Makes a stage of a leg's work on a host that its requests' many short answers make - a sync of a copy, the holder's
    /// sync, a log brought back - whole, and whole again on the schedule each time one of its requests lost the host
    /// (<see cref="UnreportedIn"/>): the first try at once, each later one after the schedule's next wait, until a try is not
    /// lost or the schedule is spent; one lost under what is not to be done twice (<see cref="HostCallEnd.Lost.Repeats"/>) ends the
    /// stage as it was lost, with no try after it. Each later try begins once the request lost before it has ended on the host - the
    /// transport that asked it settles it before its next request - so nothing of the stage runs there beside it, and each is
    /// recorded as it is made (<see cref="HostStage.Outage"/>). A try that ends any other way ends the stage as it always did:
    /// its answer, or what it raised - a later one recorded <see cref="HostOutageCame.Final"/>, with what ended it, where its
    /// request met an end no waiting changes (<see cref="HostCallEnd.Ended"/>), and as started again otherwise.
    /// </summary>
    /// <typeparam name="T">What the stage answers.</typeparam>
    /// <param name="stage">The stage, what it is said as, and where its tries are told and recorded.</param>
    /// <param name="work">The stage, made whole from its start: given each try's token.</param>
    /// <param name="clock">Times the waits between tries, and measures them.</param>
    /// <param name="cancellationToken">
    /// Ends the tries in a wait between two; handed to each try, whose own work ends on it as that work does - the first
    /// try is made whatever stop came before it (<see cref="Retrying"/>).
    /// </param>
    /// <returns>What the try that was not lost answered.</returns>
    /// <exception cref="HarnessException">
    /// The host was lost on every try the schedule gives: unavailable, each try said. Or what a try raised that was no host
    /// lost, as it raised it.
    /// </exception>
    /// <exception cref="OperationCanceledException">The tries were stopped.</exception>
    public static async Task<T> StageAsync<T>(HostStage stage, Func<CancellationToken, Task<T>> work, TimeProvider clock, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(stage);
        ArgumentNullException.ThrowIfNull(work);
        ArgumentNullException.ThrowIfNull(clock);

        var tries = HostOutageTries.Of(stage, clock);

        var ended = await TryAsync<T>(
                stage.Subject,
                async (tried, token) =>
                {
                    var waited = tries.Begin();

                    if (tried > 1)
                    {
                        stage.Say($"{stage.Subject.Said} {stage.MadeAgain}");
                    }

                    T done;

                    try
                    {
                        done = await work(token).ConfigureAwait(false);
                    }
                    catch (Exception ex) when (UnreportedIn(ex)?.End is HostCallEnd.Lost lost)
                    {
                        tries.Lost(tried, waited, lost.Cause, came: null);

                        if (!lost.Repeats)
                        {
                            throw;
                        }

                        return new RetryTry<T>.Passing(lost.Cause, null);
                    }
                    catch (Exception ex) when (tried > 1 && !KnownCauses.Stop(ex))
                    {
                        // Made again from its start, and ended there as the stage ends: what it raised says how. A request
                        // that met an end no waiting changes is the stage's last try, recorded with what ended it, as a held
                        // run's is - never counted as a time the host was lost.
                        if (UnreportedIn(ex)?.End is HostCallEnd.Ended final)
                        {
                            tries.Final(tried, waited, final.Cause);
                        }
                        else
                        {
                            tries.Came(tried, waited, HostOutageCame.StartedAgain);
                        }

                        throw;
                    }

                    if (tried > 1)
                    {
                        tries.Came(tried, waited, HostOutageCame.StartedAgain);
                    }

                    return new RetryTry<T>.Done(done);
                },
                told => stage.Say(told.Line()),
                clock,
                cancellationToken)
            .ConfigureAwait(false);

        return ended.Kind == RetryEndKind.Done
            ? ended.Value!
            : throw tries.Unanswered(ended, cancellationToken);
    }

    /// <summary>
    /// How a request a stage makes again whole (<see cref="StageAsync{T}"/>) ended where no report came, read off what ended
    /// the request: the refusal <see cref="Unreported"/> made; <see langword="null"/> for every other end.
    /// </summary>
    /// <param name="ex">What ended the request.</param>
    public static HostWorkUnreportedException? UnreportedIn(Exception ex)
        => ex is HarnessException { ExitCode: HarnessExit.HostUnavailable, InnerException: HostWorkUnreportedException unreported } ? unreported : null;

    /// <summary>
    /// The refusal a request that came to no report ends with - its connection, ssh or machine lost, or an end no waiting
    /// changes (<see cref="NoReport"/>): the host unavailable, <paramref name="said"/>, as it always was for a caller that
    /// does not make its stage again - carrying, for one that does, the request and how it ended (<see cref="UnreportedIn"/>).
    /// </summary>
    /// <param name="said">What ended the request, as its refusal says it.</param>
    /// <param name="nonce">The request's nonce, which its host knows it by.</param>
    /// <param name="end">How it ended, and what ended it.</param>
    /// <param name="arrivedOtherwise">
    /// Whether the host answered, or this machine found, that what was carried arrived otherwise than it was sent
    /// (<see cref="ArrivedOtherwise"/>), marked so (<see cref="HarnessException.ArrivedOtherwise"/>): the file that did was not
    /// put in its place, while those before it in a batch were.
    /// </param>
    /// <remarks>
    /// It says nothing of whether the host served the request, whatever <paramref name="end"/> is called: whoever asked it
    /// decides that by one rule (<see cref="NeverServed(ProcessResult, HostAgentStart, HostConnection)"/>) and marks it
    /// (<see cref="MarkNeverServed"/>).
    /// </remarks>
    public static HarnessException Unreported(string said, string nonce, HostCallEnd.Unreported end, bool arrivedOtherwise = false)
        => new(HarnessExit.HostUnavailable, said, new HostWorkUnreportedException(nonce, end)) { ArrivedOtherwise = arrivedOtherwise };

    /// <summary>The ends of requests no host served, each marked as it was raised (<see cref="MarkNeverServed"/>).</summary>
    private static readonly ConditionalWeakTable<Exception, object> Unserved = new();

    /// <summary>
    /// Marks <paramref name="raised"/> as the end of a request its host never served, whatever it is called - a host lost, an
    /// end no waiting changes, a stop, a pipe read no more: the one that knows is the one that asked, which sent nothing yet,
    /// or whose request started no agent (<see cref="NeverServed(ProcessResult, HostAgentStart, HostConnection)"/>).
    /// </summary>
    /// <param name="raised">What ended the request, raised as it is.</param>
    public static void MarkNeverServed(Exception raised)
    {
        ArgumentNullException.ThrowIfNull(raised);

        Unserved.AddOrUpdate(raised, raised);
    }

    /// <summary>
    /// Whether <paramref name="raised"/> ended a request its host is known never to have served (<see cref="MarkNeverServed"/>):
    /// told by the request, never by what the end is called.
    /// </summary>
    /// <param name="raised">What ended the request.</param>
    public static bool NeverServed(Exception raised)
    {
        ArgumentNullException.ThrowIfNull(raised);

        return Unserved.TryGetValue(raised, out _);
    }

    /// <summary>
    /// Whether a request that came to no report is known never to have been served: its agent never said it started, and the
    /// connection's end says no line of its was lost on the way - ssh could not read its own configuration, never connected,
    /// refused the host's key or was refused its login, whatever became of what this machine wrote to it, or the program it
    /// ran there ended and gave its own code. Any other end before the line came - an ssh
    /// connection that broke, an <c>ssh</c> or a <c>wsl.exe</c> that failed itself, an <c>ssh</c> a signal ended, one this
    /// machine could write to no more, a bound reached - leaves that untold: the host may serve it, its line never relayed.
    /// Read of the last call made for it alone, never of one made before it (<see cref="ProcessResult.EarlierError"/>). The
    /// one rule of it, for every end of a request alike.
    /// </summary>
    /// <param name="result">What running the request through the connection produced.</param>
    /// <param name="started">What the agent said of its own start (<see cref="HostAgentStart"/>): whether its started line arrived.</param>
    /// <param name="through">The connection it ran over.</param>
    public static bool NeverServed(ProcessResult result, HostAgentStart started, HostConnection through)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(through);

        // An ssh that opened no session gave its input to nothing, so a line it took no more of says nothing of the host.
        return started == HostAgentStart.Unheard && (SshEnd.Of(result, through) is not null || ProgramEnded(result, through));
    }

    /// <summary>
    /// Whether <paramref name="result"/> is the end of the program the host ran, by a code of its own
    /// (<see cref="GaveItsOwnCode"/>), with all this machine wrote to it written while it ran: one that took no more of its
    /// input may have ended for that alone.
    /// </summary>
    private static bool ProgramEnded(ProcessResult result, HostConnection through)
        => result.BeatLost is not { Ended: true } && GaveItsOwnCode(result, through);

    /// <summary>
    /// Whether <paramref name="result"/> ended by a code the program the host ran gave of its own, and no other's: a code a
    /// program there gives (<see cref="HostProbes.Answered"/>) - and over ssh none above 128, which Linux and macOS give, 128
    /// and the signal, to the <c>ssh</c> here a signal ended as to a program there, and nothing tells which. The one rule of
    /// it, for an end that says no agent served the request (<see cref="ProgramEnded"/>) and one that says the agent failed
    /// as a defect (<see cref="EndedAsADefect"/>) alike - the agent's own words after its started line aside, which say so
    /// whatever the code.
    /// </summary>
    private static bool GaveItsOwnCode(ProcessResult result, HostConnection through)
        => HostProbes.Answered(result) && (through.Host.Kind != HostKind.Ssh || result.ExitCode <= SignalFrom);

    /// <summary>What a shell, and .NET on Linux and macOS, add a signal's number to for the code of a process it ended.</summary>
    private const int SignalFrom = 128;

    /// <summary>
    /// The refusal a request to a host ends with where what it carried, or its answer, arrived otherwise than it was sent - a
    /// piece of a file whose bytes hash otherwise than the side that read them said, one cut short or out of its turn, pieces
    /// that do not make the whole they were sent as (<see cref="Sync.SyncServe.ArrivedOtherwise"/>): the connection's, never
    /// the work's, so over ssh a host lost under the request (<see cref="HostCallEnd.Lost"/>), which a stage made again whole
    /// tries again on the schedule (<see cref="StageAsync{T}"/>) and ends unavailable once it is spent; over a WSL
    /// distribution, which is no ssh host, an end no waiting changes (<see cref="HostCallEnd.Ended"/>), as every other is
    /// there. Either the host unavailable (<see cref="HarnessExit.HostUnavailable"/>), never the wrapped command failing.
    /// </summary>
    /// <param name="said">What arrived otherwise, and how, as sentences of their own.</param>
    /// <param name="nonce">The request's nonce, which its host knows it by.</param>
    /// <param name="through">The connection it was asked over.</param>
    public static HarnessException ArrivedOtherwise(string said, string nonce, HostConnection through)
    {
        ArgumentNullException.ThrowIfNull(said);
        ArgumentNullException.ThrowIfNull(through);

        // A cause is a clause - a wait goes on after it with "; tries again in 5s" - so the full stop is left off.
        var cause = said.TrimEnd('.');

        return Unreported(
            said,
            nonce,
            through.Host.Kind == HostKind.Ssh ? new HostCallEnd.Lost(cause, Unreached: false) : new HostCallEnd.Ended(cause),
            arrivedOtherwise: true);
    }

    /// <summary>
    /// How a stage's tries are said once no try is left - the schedule's waits spent with the host lost again, or the run
    /// found gone once more after as many restarts as the schedule waits - every try in order: what lost it first, then
    /// each later try's wait and what it met.
    /// </summary>
    /// <param name="tries">The stage's outages, in order (<see cref="HostOutage"/>).</param>
    public static string Spent(IReadOnlyList<HostOutage> tries)
    {
        ArgumentNullException.ThrowIfNull(tries);

        var said = tries
            .Where(tried => tried.LostTheHost)
            .Select(tried => tried.WaitedSeconds is { } waited
                ? $"tried again after {Execution.LedgerReport.FormatDuration(TimeSpan.FromSeconds(waited))}: {tried.Cause}"
                : tried.Cause!)
            .ToList();

        return $"the host was lost {Output.ReportText.Times(said.Count)} - {ReportText.Apart(said)}";
    }

    /// <summary>
    /// How a leg's line says the tries its work made of an ssh host lost under it: how many times the host was lost, what
    /// each stage's last try came to, in the order the stages were first lost - <c>lost the host twice (sync started-again,
    /// run reattached)</c> - and where every try is kept, where it was kept. <see langword="null"/> where none was lost.
    /// </summary>
    /// <param name="tries">The leg's tries, in order (<see cref="HostOutage"/>).</param>
    /// <param name="record">Where this machine kept them (<see cref="Execution.LegRecords.Outages"/>); <see langword="null"/> where it kept none.</param>
    public static string? Describe(IReadOnlyList<HostOutage> tries, string? record)
    {
        ArgumentNullException.ThrowIfNull(tries);

        var lost = tries.Count(tried => tried.LostTheHost);

        if (lost == 0)
        {
            return null;
        }

        // Each stage once, where it was first lost, with what its last try came to.
        var stages = new List<HostOutageStage>();
        var cameTo = new Dictionary<HostOutageStage, HostOutageCame>();

        foreach (var tried in tries)
        {
            if (cameTo.TryAdd(tried.Stage, tried.Came))
            {
                stages.Add(tried.Stage);
            }
            else
            {
                cameTo[tried.Stage] = tried.Came;
            }
        }

        return $"lost the host {Output.ReportText.Times(lost)} ({string.Join(", ", stages.Select(stage => $"{stage.Word()} {cameTo[stage].Word()}"))})"
            + (record is null ? string.Empty : $", its tries in '{record}'");
    }

    /// <summary>
    /// Whether a run found gone is started again with the leg's build directory cleared first: only a leg's run - never its
    /// check before this machine's slot, which builds nothing - and only where the host restarted under it - another boot -
    /// since an object its build was cut short writing may then look newer than its source. A keeper ended
    /// on the same boot leaves the directory as a stopped build leaves it, for the build tool to read as it reads one. A
    /// restart is told on every system alike, by its boot (<see cref="Platform.IMachineBoot"/>).
    /// </summary>
    /// <param name="stage">The stage the run is.</param>
    /// <param name="found">How the try found the run.</param>
    public static bool ClearsTheBuild(HostOutageStage stage, HostRunState found)
        => stage == HostOutageStage.Run && found == HostRunState.GoneAfterRestart;

    /// <summary>
    /// What a try after the first that reached the host came to, by how it found the work there: one ended by its keeper's
    /// defect ended meanwhile, and one it started itself - no try before it had reached the host with the work - started.
    /// </summary>
    /// <param name="found">How it found the work.</param>
    public static HostOutageCame? Came(HostRunState found) => found switch
    {
        HostRunState.Started => HostOutageCame.Started,
        HostRunState.Attached => HostOutageCame.Reattached,
        HostRunState.Ended or HostRunState.Crashed => HostOutageCame.EndedMeanwhile,
        HostRunState.Gone => HostOutageCame.StartedAgain,
        HostRunState.GoneAfterRestart => HostOutageCame.StartedAfterRestart,
        _ => null,
    };

    /// <summary>
    /// How a try that reached the host says what it found, after the leg's name: <paramref name="subject"/> names the work,
    /// <c>its run on mac-mini</c>. <see langword="null"/> for a run it started, which says nothing more than the run does.
    /// </summary>
    /// <param name="found">How it found the work.</param>
    /// <param name="subject">The work, as a line names it.</param>
    /// <param name="stage">The stage the work is, which says whether a restart clears the build directory (<see cref="ClearsTheBuild"/>).</param>
    public static string? Found(HostRunState found, HostWork subject, HostOutageStage stage) => found switch
    {
        HostRunState.Attached => $"reattached to {subject.Said}: the work went on meanwhile",
        HostRunState.Ended => $"{subject.Said} had ended meanwhile: its result is read",
        HostRunState.Crashed => $"{subject.Said} had ended meanwhile, its DssHarness failing as a defect: what it said is read",
        HostRunState.Gone => $"{subject.Said} was gone, and nothing of it runs: started again from its start",
        HostRunState.GoneAfterRestart when ClearsTheBuild(stage, found)
            => $"{subject.Said} was gone, the host having restarted: its build directory is cleared, and it is started again from its start",
        HostRunState.GoneAfterRestart => $"{subject.Said} was gone, the host having restarted: started again from its start",
        _ => null,
    };

    /// <summary>
    /// That the host keeps the work for <paramref name="connection"/>'s hold span and then stops it, as a sentence says it
    /// after the tries are spent.
    /// </summary>
    /// <param name="connection">The connection the work was asked over.</param>
    public static string Stops(HostConnection connection)
        => string.Create(
            CultureInfo.InvariantCulture,
            $"the host stops the work once no machine has come back for it within {HoldSeconds(connection)} s");

    /// <summary>
    /// What a stop that came while the tries waited says, after the leg's name: the wait ended at once, and no try is made
    /// after it (<see cref="HostOutageCame.Stopped"/>).
    /// </summary>
    /// <param name="subject">The work, as a line names it after <c>waits for</c>: <c>its run on mac-mini</c>.</param>
    public static string StoppedWaiting(HostWork subject) => $"stopped while waiting to try {subject.Said} again, so no try is made after it";

    /// <summary>
    /// How long a host keeps a held run nobody can tell to stop, as a sentence says it once a stop here met no connection to
    /// say it on: until its hold has passed with no machine back for it (<see cref="Stops"/>), or until this machine next
    /// asks that host a run of the same leg in the same copy, or one into the same room (<see cref="HostHeldRuns"/>).
    /// </summary>
    /// <param name="connection">The connection the run was asked over.</param>
    public static string LeftHeld(HostConnection connection)
        => $"{Stops(connection)}, or at once when this machine next asks it a run of the same leg in the same copy, or one into the same room";
}

/// <summary>
/// One try of a stage's work on a host lost under it, as the leg's line, <c>--json</c> (<c>outages</c>) and its records
/// (<c>outages.jsonl</c>) keep it. Its stage, number and end are its own, so a record read back without one of them is
/// refused (<see cref="Execution.LedgerDocument.Read"/>), never read as the first stage or end there is.
/// </summary>
/// <param name="Stage">The stage.</param>
/// <param name="Try">The try, numbered from 1 in its stage: the first is the one that lost the host.</param>
/// <param name="WaitedSeconds">The wait before it, from <see cref="HostOutages.Schedule"/>; <see langword="null"/> for the first.</param>
/// <param name="Cause">
/// How it lost the host, where it did (<see cref="LostTheHost"/>); what ended the work, where it came to <c>final</c>;
/// <see langword="null"/> where it took the work up.
/// </param>
/// <param name="Came">What it came to.</param>
public sealed record HostOutage(
    [property: JsonRequired] HostOutageStage Stage,
    [property: JsonRequired] int Try,
    int? WaitedSeconds,
    string? Cause,
    [property: JsonRequired] HostOutageCame Came)
{
    /// <summary>
    /// Whether this try lost the host - it has a cause, and came to anything but <c>final</c>, whose cause is what ended the
    /// work - whatever it came to first: the one rule a leg's count of the times its work lost the host is made by
    /// (<see cref="HostOutages.Describe"/>, <see cref="HostOutages.Spent"/>).
    /// </summary>
    [JsonIgnore]
    public bool LostTheHost => Cause is not null && Came != HostOutageCame.Final;

    /// <summary>
    /// What makes this record no kind of try a stage makes, where something does: a try is numbered from 1; one that came to
    /// <c>lost</c> or <c>lost-again</c> lost the host, and one that came to <c>final</c> met an end no waiting changes, so
    /// each has a cause; one that came to <c>gone-again</c> lost nothing, and one that came to <c>spent</c> or <c>stopped</c>
    /// is the stage's last record and no try's own, so none of them has one. Every record made here is one (<see cref="HostOutageTries"/>); one read back from a ledger is held to them
    /// before anything counts it (<see cref="Execution.LedgerDocumentLeg.Entry"/>).
    /// </summary>
    /// <returns>What is wrong, said of the try; <see langword="null"/> where nothing is.</returns>
    public string? Problem() => (Try, Came, Cause is not null) switch
    {
        ( < 1, _, _) => $"try {Try} of its {Stage.Word()} is numbered below 1",
        (_, HostOutageCame.Lost or HostOutageCame.LostAgain or HostOutageCame.Final, false)
            => $"try {Try} of its {Stage.Word()} came to '{Came.Word()}' with no cause",
        (_, HostOutageCame.GoneAgain or HostOutageCame.Spent or HostOutageCame.Stopped, true)
            => $"try {Try} of its {Stage.Word()} came to '{Came.Word()}', which loses no host, with a cause",
        _ => null,
    };
}

/// <summary>The stages of a leg's work on a host that are tried again when the host is lost, each written as its word (<see cref="HostOutageWords"/>).</summary>
[JsonConverter(typeof(HostOutageWords.StageConverter))]
public enum HostOutageStage
{
    /// <summary>What a host is asked before any leg's work there - its shell, its programs, its DssHarness: <c>ask</c>.</summary>
    Ask,

    /// <summary>A copy of the leg's tree synced to the host: <c>sync</c>.</summary>
    Sync,

    /// <summary>The copy that holds the host's own records, synced to it: <c>holder-sync</c>.</summary>
    HolderSync,

    /// <summary>The leg's run there - its build and its tests, or its clean, or its check of mutations: <c>run</c>.</summary>
    Run,

    /// <summary>What the host checks of the leg there before this machine takes its slot for it: <c>check</c>.</summary>
    Check,

    /// <summary>What the leg's run left on the host, read back: <c>bring-back</c>.</summary>
    BringBack,
}

/// <summary>What one try for a lost host came to, each written as its word (<see cref="HostOutageWords"/>).</summary>
[JsonConverter(typeof(HostOutageWords.CameConverter))]
public enum HostOutageCame
{
    /// <summary>It lost the host: the first try of the stage. <c>lost</c>.</summary>
    Lost,

    /// <summary>It reached the host, which no try before it had reached with the work, and started the work there: <c>started</c>.</summary>
    Started,

    /// <summary>It found the work going on, and took it up where it was: <c>reattached</c>.</summary>
    Reattached,

    /// <summary>It found the work ended meanwhile, and read how it ended: <c>ended-meanwhile</c>.</summary>
    EndedMeanwhile,

    /// <summary>It found the work gone, made sure it had stopped, and started it again from its start: <c>started-again</c>.</summary>
    StartedAgain,

    /// <summary>
    /// It found the work gone, the host having restarted under it, and started it again from its start: a run with the leg's
    /// build directory cleared first (<see cref="HostOutages.ClearsTheBuild"/>). <c>started-again-after-restart</c>.
    /// </summary>
    StartedAfterRestart,

    /// <summary>
    /// It found the work gone once more, the stage having started it again from its start as many times as the schedule
    /// waits (<see cref="HostOutageTries.TryStartAgain"/>), and did not start it again: the stage's last try, with no cause - it
    /// lost nothing - which the stage's spent record follows. <c>gone-again</c>.
    /// </summary>
    GoneAgain,

    /// <summary>It lost the host again: <c>lost-again</c>.</summary>
    LostAgain,

    /// <summary>
    /// It met an end no waiting changes, with no report and no host lost - ssh refused the key the host showed, or the host
    /// refused the login; the host's DssHarness failed as a defect; its agent ended before it served the work - so the work
    /// ends as that end always ended it, never tried again: the stage's last try, its cause what ended the work, never
    /// counted as a time the host was lost (<see cref="HostOutage.LostTheHost"/>). <c>final</c>.
    /// </summary>
    Final,

    /// <summary>
    /// No try is left - the last lost the host again with the schedule's waits spent, or found the run gone once more after
    /// as many restarts as the schedule waits (<see cref="GoneAgain"/>) - so the work is unavailable: the stage's last
    /// record, after that try's own, numbered as it is, with no wait and no cause of its own. <c>spent</c>.
    /// </summary>
    Spent,

    /// <summary>
    /// The command was stopped while it waited to make this try, which the stop ended at once: no try is made after it,
    /// and the work ends as a stop ends it - the stage's last record, numbered as the try it stopped, its wait as far as it
    /// went, with no cause of its own. <c>stopped</c>.
    /// </summary>
    Stopped,
}

/// <summary>
/// The words a try's stage and what it came to are written as - on the leg's line, in <c>--json</c>, in <c>outages.jsonl</c>
/// and in a ledger - read back from, and listed by the help: the one table of them, so neither is ever written as a word no
/// reader knows, nor read from one, nor listed as one no record holds.
/// </summary>
public static class HostOutageWords
{
    private static readonly Dictionary<HostOutageStage, string> Stages = new()
    {
        [HostOutageStage.Ask] = "ask",
        [HostOutageStage.Sync] = "sync",
        [HostOutageStage.HolderSync] = "holder-sync",
        [HostOutageStage.Run] = "run",
        [HostOutageStage.Check] = "check",
        [HostOutageStage.BringBack] = "bring-back",
    };

    private static readonly Dictionary<HostOutageCame, string> Cames = new()
    {
        [HostOutageCame.Lost] = "lost",
        [HostOutageCame.Started] = "started",
        [HostOutageCame.Reattached] = "reattached",
        [HostOutageCame.EndedMeanwhile] = "ended-meanwhile",
        [HostOutageCame.StartedAgain] = "started-again",
        [HostOutageCame.StartedAfterRestart] = "started-again-after-restart",
        [HostOutageCame.GoneAgain] = "gone-again",
        [HostOutageCame.LostAgain] = "lost-again",
        [HostOutageCame.Final] = "final",
        [HostOutageCame.Spent] = "spent",
        [HostOutageCame.Stopped] = "stopped",
    };

    /// <summary>Every stage's word, in the stages' order: as the help lists them.</summary>
    public static IReadOnlyList<string> StageWords { get; } = [.. Enum.GetValues<HostOutageStage>().Select(Word)];

    /// <summary>Every word of what a try came to, in the order of its values: as the help lists them.</summary>
    public static IReadOnlyList<string> CameWords { get; } = [.. Enum.GetValues<HostOutageCame>().Select(Word)];

    /// <summary>The word <paramref name="stage"/> is written as.</summary>
    /// <param name="stage">The stage.</param>
    public static string Word(this HostOutageStage stage) => Stages[stage];

    /// <summary>The word <paramref name="came"/> is written as.</summary>
    /// <param name="came">What a try came to.</param>
    public static string Word(this HostOutageCame came) => Cames[came];

    /// <summary>Writes and reads a stage as its word.</summary>
    public sealed class StageConverter() : WordConverter<HostOutageStage>(Stages, "stage of a try of a lost host");

    /// <summary>Writes and reads what a try came to as its word.</summary>
    public sealed class CameConverter() : WordConverter<HostOutageCame>(Cames, "end of a try of a lost host");

    /// <summary>Writes a value as its word, and reads a word back, refusing one the table does not hold, naming those it does.</summary>
    public abstract class WordConverter<T>(IReadOnlyDictionary<T, string> words, string what) : JsonConverter<T>
        where T : struct, Enum
    {
        public override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            var word = reader.TokenType == JsonTokenType.String ? reader.GetString() : null;

            foreach (var (value, its) in words)
            {
                if (string.Equals(its, word, StringComparison.Ordinal))
                {
                    return value;
                }
            }

            throw new JsonException($"{(word is null ? $"a {reader.TokenType}" : $"'{word}'")} is no {what}: one of {string.Join(", ", words.Values)}");
        }

        public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options)
        {
            ArgumentNullException.ThrowIfNull(writer);
            writer.WriteStringValue(words[value]);
        }
    }
}

/// <summary>
/// A stage of a leg's work on a host made whole again when the host is lost under it (<see cref="HostOutages.StageAsync{T}"/>).
/// </summary>
/// <param name="Name">The stage, as its records name it.</param>
/// <param name="Host">The host, as the configuration names it.</param>
/// <param name="Subject">The stage as a line names it after <c>waits for</c>: <c>the sync of '/home/dev/repo' to ssh mac</c>.</param>
/// <param name="Say">Says a line of its tries, as a warning of the command's that names the legs it is for.</param>
/// <param name="Outage">Records each try made of a host lost, as it is made.</param>
public sealed record HostStage(HostOutageStage Name, HostId Host, HostWork Subject, Action<string> Say, Action<HostOutage> Outage)
{
    /// <summary>How a line says, after <see cref="Subject"/>, that a later try begins.</summary>
    public string MadeAgain { get; init; } = "is made again from its start, once the request lost before has ended on the host";
}

/// <summary>
/// A leg's work on a host, as each line of its tries names it after <c>waits for</c>, and as a try that reached the host
/// says what it found of it: <c>its run on ssh mac</c>, <c>the sync of '/home/dev/repo' to ssh mac</c>. Its own type, so
/// whose work it is (<see cref="HostWorkOwner"/>), which begins each such line, cannot be given in its place.
/// </summary>
/// <param name="Said">The work, as said.</param>
public sealed record HostWork(string Said);

/// <summary>
/// Whose work on a host a line of its tries is said for, as each such line begins: the leg, <c>mac-debug</c>. Its own type,
/// so the work as said (<see cref="HostWork"/>) cannot be given in its place.
/// </summary>
/// <param name="Name">The leg's name.</param>
public sealed record HostWorkOwner(string Name);

/// <summary>
/// How a request to a host's agent ended where no report came - the host lost, or an end no waiting changes, each with
/// what ended it - carried inside the refusal it ends with (<see cref="HostOutages.Unreported"/>), so a stage that makes
/// its work again whole reads it there (<see cref="HostOutages.StageAsync{T}"/>) and every other caller meets the host
/// unavailable, as it always did.
/// </summary>
/// <param name="nonce">The request's nonce, which its host knows it by.</param>
/// <param name="end">How it ended, and what ended it.</param>
public sealed class HostWorkUnreportedException(string nonce, HostCallEnd.Unreported end) : Exception(end.Cause)
{
    /// <summary>The request's nonce, which its host knows it by.</summary>
    public string Nonce { get; } = nonce;

    /// <summary>How it ended, and what ended it.</summary>
    public HostCallEnd.Unreported End { get; } = end;
}

/// <summary>
/// The tries one stage made of a host lost under it, as each is recorded (<see cref="HostOutage"/>): the one place a try's
/// wait is measured - from the clock, since the try before it lost the host - and its record made, for the leg's run
/// (<see cref="HostAgentCall"/>) and the stages made whole again (<see cref="HostOutages.StageAsync{T}"/>) alike. Made for
/// the work it tries (<see cref="Of(HostStage, TimeProvider)"/>, <see cref="Of(HeldRunPlan, TimeProvider)"/>), so the host
/// its ends name, the work and a held run's hold are that work's, given once.
/// </summary>
internal sealed class HostOutageTries
{
    private readonly HostOutageStage _stage;
    private readonly Action<HostOutage> _outage;
    private readonly HostId _host;
    private readonly HostWork _subject;
    private readonly Action<string> _say;
    private readonly HostConnection? _held;
    private readonly TimeProvider _clock;
    private readonly List<HostOutage> _made = [];
    private long? _lostAt;

    /// <summary>
    /// How many times the stage has started its work again from its start, found gone: counted for the whole stage and never
    /// started over, whatever a try that brought the work on did to the waits (<see cref="TryStartAgain"/>).
    /// </summary>
    private int _startedAgain;

    /// <summary>Whether a wait for the next try is under way: from a try that lost the host until the next try begins.</summary>
    private bool _waiting;

    /// <summary>The tries of the work given, none made yet.</summary>
    /// <param name="stage">The stage, as its records name it.</param>
    /// <param name="outage">Records each try as it is made.</param>
    /// <param name="host">The host, as the configuration names it.</param>
    /// <param name="subject">The work, as a line names it after <c>waits for</c>: <c>its run on mac-mini</c>.</param>
    /// <param name="say">Says a line of the tries, as a warning of the command's that names whose work it is.</param>
    /// <param name="held">
    /// The connection a held run was asked over, which the host keeps the run for once nothing here can tell it to stop - so
    /// how long is said after the spent tries and after a stop in a wait (<see cref="HostOutages.Stops"/>,
    /// <see cref="HostOutages.LeftHeld"/>); <see langword="null"/> for a stage made whole again, which the host keeps nothing of.
    /// </param>
    /// <param name="clock">Measures each wait.</param>
    private HostOutageTries(HostOutageStage stage, Action<HostOutage> outage, HostId host, HostWork subject, Action<string> say, HostConnection? held, TimeProvider clock)
    {
        _stage = stage;
        _outage = outage;
        _host = host;
        _subject = subject;
        _say = say;
        _held = held;
        _clock = clock;
    }

    /// <summary>Every try recorded, in order.</summary>
    public IReadOnlyList<HostOutage> Made => _made;

    /// <summary>
    /// The wait since the last try lost the host, in whole seconds as the clock measured it - the schedule's wait, and
    /// whatever the clock ran on beyond it, a machine that slept meanwhile among it; <see langword="null"/> before any did.
    /// </summary>
    public int? Waited => _lostAt is { } at ? (int)Math.Round(_clock.GetElapsedTime(at).TotalSeconds, MidpointRounding.AwayFromZero) : null;

    /// <summary>The tries of a stage made whole again (<see cref="HostOutages.StageAsync{T}"/>), which the host keeps nothing of.</summary>
    /// <param name="stage">The stage: its records, its host, its work and its lines.</param>
    /// <param name="clock">Measures each wait.</param>
    /// <returns>The tries, none made yet.</returns>
    public static HostOutageTries Of(HostStage stage, TimeProvider clock)
    {
        ArgumentNullException.ThrowIfNull(stage);
        ArgumentNullException.ThrowIfNull(clock);

        return new(stage.Name, stage.Outage, stage.Host, stage.Subject, stage.Say, held: null, clock);
    }

    /// <summary>
    /// The tries of a held run (<see cref="HostAgentCall"/>), which the host keeps for its hold once nothing here can tell it
    /// to stop: its host is the connection's it was asked over.
    /// </summary>
    /// <param name="plan">The run: its stage, its records, its connection, its work and its lines.</param>
    /// <param name="clock">Measures each wait.</param>
    /// <returns>The tries, none made yet.</returns>
    public static HostOutageTries Of(HeldRunPlan plan, TimeProvider clock)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(clock);

        return new(plan.Stage, plan.Outage, plan.Connection.Host, plan.Subject, plan.Warn, plan.Connection, clock);
    }

    /// <summary>
    /// Records that try <paramref name="tried"/>, after <paramref name="waited"/>, lost the host to <paramref name="cause"/>,
    /// having come to <paramref name="came"/> first where it did - else lost, or lost again - and starts the next wait.
    /// </summary>
    public void Lost(int tried, int? waited, string cause, HostOutageCame? came)
    {
        Record(new HostOutage(_stage, tried, waited, cause, came ?? (tried == 1 ? HostOutageCame.Lost : HostOutageCame.LostAgain)));
        _lostAt = _clock.GetTimestamp();
        _waiting = true;
    }

    /// <summary>A try begins: the wait before it (<see cref="Waited"/>), which is over.</summary>
    public int? Begin()
    {
        _waiting = false;
        return Waited;
    }

    /// <summary>
    /// Records that a stop ended the wait for try <paramref name="next"/>, as far as it went, where a wait was under way:
    /// nothing where the stop came in a try, which ends as any stop ends it.
    /// </summary>
    /// <returns>Whether the stop came in a wait, and was recorded.</returns>
    public bool Stopped(int next)
    {
        if (!_waiting)
        {
            return false;
        }

        _waiting = false;
        Record(new HostOutage(_stage, next, Waited, null, HostOutageCame.Stopped));
        return true;
    }

    /// <summary>Records that try <paramref name="tried"/>, after <paramref name="waited"/>, came to <paramref name="came"/> and lost nothing.</summary>
    public void Came(int tried, int? waited, HostOutageCame came) => Record(new HostOutage(_stage, tried, waited, null, came));

    /// <summary>
    /// Counts a start of the stage's work again from its start, found gone, where the stage has started it again fewer times
    /// than the schedule waits (<see cref="HostOutages.Schedule"/>): the one bound of the starts again, apart from the waits,
    /// so a try that took the work up and brought it on - which starts the waits over - never lets the work be started again
    /// without end, as a host whose keeper is ended while its connections come and go would.
    /// </summary>
    /// <returns>Whether the work may be started again, counted; false once it has been started again as many times as the schedule waits.</returns>
    public bool TryStartAgain()
    {
        if (_startedAgain == HostOutages.Schedule.Count)
        {
            return false;
        }

        _startedAgain++;
        return true;
    }

    /// <summary>
    /// Records that try <paramref name="tried"/>, after <paramref name="waited"/>, found the work gone once the stage had
    /// started it again as many times as the schedule waits (<see cref="TryStartAgain"/>), so it is not started again, and the
    /// stage's spent record after it.
    /// </summary>
    /// <param name="tried">The try.</param>
    /// <param name="waited">The wait before it.</param>
    /// <returns>What the work ends with, for the caller to throw: the host unavailable, every try in order, and why no try is left.</returns>
    public HarnessException GoneAgain(int tried, int? waited)
    {
        Record(new HostOutage(_stage, tried, waited, null, HostOutageCame.GoneAgain));

        return SpentEnd(
            tried,
            $"{_subject.Said} was gone once more, started again {Output.ReportText.Times(HostOutages.Schedule.Count)} already - "
                + "as many times as the schedule waits - so it is not started again");
    }

    /// <summary>
    /// Records that try <paramref name="tried"/>, after <paramref name="waited"/>, met an end no waiting changes,
    /// <paramref name="cause"/> - neither a report nor a host lost (<see cref="HostCallEnd.Ended"/>) - which ends the work as
    /// that end always did: the stage's last try (<see cref="HostOutageCame.Final"/>).
    /// </summary>
    public void Final(int tried, int? waited, string cause) => Record(new HostOutage(_stage, tried, waited, cause, HostOutageCame.Final));

    /// <summary>
    /// How tries that came to no answer end, by the one rule of it, for the leg's run and the stages made whole again alike:
    /// the schedule spent - no try left after the last, the stage's last record - said as the host unavailable, every try in
    /// order; otherwise a stop, since no try fails, nor is final, and no bound is set: one that came in a wait ended it at
    /// once, no try made after it, said and recorded as the try it stopped.
    /// </summary>
    /// <typeparam name="T">What a try answers.</typeparam>
    /// <param name="ended">How the tries ended, short of an answer.</param>
    /// <param name="cancellationToken">What stopped the tries, where a stop did.</param>
    /// <returns>What the work ends with, for the caller to throw: the host unavailable, or the stop.</returns>
    public Exception Unanswered<T>(RetryEnd<T> ended, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ended);

        if (ended.Kind == RetryEndKind.Spent)
        {
            return SpentEnd(ended.Tries, _held is null ? null : HostOutages.Stops(_held));
        }

        if (!cancellationToken.IsCancellationRequested)
        {
            return new InvalidOperationException($"the tries of {_subject.Said} ended as '{ended.Kind}', which no try for a lost host comes to");
        }

        if (Stopped(ended.Tries + 1))
        {
            var stopped = HostOutages.StoppedWaiting(_subject);
            _say(_held is null ? stopped : $"{stopped}; {HostOutages.LeftHeld(_held)}");
        }

        return new OperationCanceledException(cancellationToken);
    }

    /// <summary>
    /// Ends the stage as spent, the one way it is: its spent record, numbered as its last try, and the host unavailable,
    /// every try said in order, then <paramref name="then"/> where there is more to say.
    /// </summary>
    private HarnessException SpentEnd(int tries, string? then)
    {
        Record(new HostOutage(_stage, tries, null, null, HostOutageCame.Spent));

        return new HarnessException(HarnessExit.HostUnavailable, $"{_host}: {HostOutages.Spent(Made)}{(then is null ? string.Empty : $"; {then}")}");
    }

    private void Record(HostOutage made)
    {
        _made.Add(made);
        _outage(made);
    }
}

/// <summary>
/// What one request to a host's agent came to (<see cref="HostOutages.Classify"/>): its report, or no report - a host lost,
/// tried again on the schedule, or an end no waiting changes. Each end carries only what is its own: one with no report
/// carries what ended it (<see cref="Unreported.Cause"/>) - a host lost, how it was lost; an end no waiting changes, what
/// ended it, which a later try that meets it records as the try's end (<see cref="HostOutageCame.Final"/>) - and only a host
/// lost may have met a host asleep (<see cref="Lost.Unreached"/>).
/// </summary>
public abstract record HostCallEnd
{
    private HostCallEnd()
    {
    }

    /// <summary>Its completion line came: a result, never tried again.</summary>
    public sealed record Reported : HostCallEnd;

    /// <summary>
    /// No completion line came (<see cref="HostOutages.NoReport"/>): the host lost, or an end no waiting changes - each with
    /// what ended it, as a line says it.
    /// </summary>
    public abstract record Unreported : HostCallEnd
    {
        private protected Unreported(string cause) => Cause = cause;

        /// <summary>What ended it, as a line says it.</summary>
        public string Cause { get; }
    }

    /// <summary>The connection, ssh or the machine was lost with no report: tried again on the schedule.</summary>
    /// <param name="Cause">How the host was lost, as a line says it.</param>
    /// <param name="Unreached">Whether ssh never reached the host, which a host that sleeps explains, so its wake window applies.</param>
    public sealed record Lost(string Cause, bool Unreached) : Unreported(Cause)
    {
        /// <summary>
        /// Whether what the host was lost under may be done again. Not so of a change made there whose end nothing here can
        /// ask about, as an install of the tool, which may be going on there still.
        /// </summary>
        public bool Repeats { get; init; } = true;
    }

    /// <summary>It ended with no report some other way, which no waiting changes: as it always was.</summary>
    /// <param name="Cause">
    /// What ended it, classified and said as a line says it - a key refused, a login refused, ssh's own failure, an agent
    /// that never served, the host's DssHarness failing as a defect, a bound reached - with what the connection carried:
    /// recorded for a later try that meets it (<see cref="HostOutageCame.Final"/>).
    /// </param>
    public sealed record Ended(string Cause) : Unreported(Cause);
}
