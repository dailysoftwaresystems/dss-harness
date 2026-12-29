using System.Text.Json;
using DssHarness.Core.Hosts;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;

namespace DssHarness.Tests;

/// <summary>
/// What a request to a host's agent over ssh came to, by the two lines the agent writes: a report is a result whatever
/// followed it - a build or a test that failed, crashed or aborted on its own is one - and only a host lost with no report
/// is tried again; and how long the host keeps the work for the machine that asked to come back.
/// </summary>
public sealed class HostOutagesTests
{
    private static readonly HostConnection Mac = new() { Host = HostId.Ssh("mac"), Address = "mac", User = "user" };

    /// <summary>The nonce of the request the rows below make, which its agent's started line carries.</summary>
    private const string Nonce = "n-1";

    /// <summary>What lost the host under a stage's request in the rows below.</summary>
    private const string Cause = "the connection to ssh mac ended while the work ran (exit 255): Connection to 192.0.2.10 closed by remote host";

    /// <summary>What ended a stage's request in the rows below some way no waiting changes: the host's key refused.</summary>
    private const string Final = "the key ssh mac showed is not the one known for it, so ssh refused it (exit 255): Host key verification failed";

    /// <summary>The stage the rows below make: a copy's sync.</summary>
    private const string Subject = "the sync of '/home/dev/repo' to ssh mac";

    private static ProcessResult Ended(int exitCode, string error, bool timedOut = false, string? beatLost = null, bool inputEnded = true)
        => new(exitCode, string.Empty, error, TimeSpan.Zero, timedOut) { BeatLost = beatLost is null ? null : new BeatLoss(beatLost, inputEnded) };

    /// <summary>
    /// What the reader of the request's lines makes of the agent's start, <paramref name="error"/>'s lines handed to it one by
    /// one as they arrive - a sync request's reader, or a held run's relay where <paramref name="relayed"/> - with its started
    /// line come on standard output where <paramref name="started"/> says so and the text holds none: the one place the
    /// agent's own words after its started line are read, so each row below reads its end as the transports do.
    /// </summary>
    private static HostAgentStart Heard(bool started, string error, bool relayed = false)
    {
        var lines = new HostAgentLines(Nonce, ownWordsAlone: true);
        var relay = new HostRelayOpening(Nonce);

        foreach (var line in LineSplitter.LinesOf(error))
        {
            if (relayed)
            {
                _ = relay.Error(line);
            }
            else
            {
                _ = lines.Error(line);
            }
        }

        var heard = relayed ? relay.Start : lines.Start;

        return started && heard == HostAgentStart.Unheard ? HostAgentStart.Heard : heard;
    }

    /// <summary>
    /// A try's stage and what it came to are written as their words, every one, and read back from them alone: a word the
    /// table does not hold - another letter case among them - is refused, as is a value that is no word, naming those it holds.
    /// </summary>
    [Fact]
    public void ATrysStageAndEnd_AreWrittenAsTheirWords_AndReadBackFromThemAlone()
    {
        const string Stages = """["ask","sync","holder-sync","run","check","bring-back"]""";
        const string Ends = """["lost","started","reattached","ended-meanwhile","started-again","started-again-after-restart","gone-again","lost-again","final","spent","stopped"]""";

        Assert.Equal((Stages, Ends), (JsonSerializer.Serialize(Enum.GetValues<HostOutageStage>()), JsonSerializer.Serialize(Enum.GetValues<HostOutageCame>())));
        Assert.Equal(Enum.GetValues<HostOutageStage>(), JsonSerializer.Deserialize<HostOutageStage[]>(Stages));
        Assert.Equal(Enum.GetValues<HostOutageCame>(), JsonSerializer.Deserialize<HostOutageCame[]>(Ends));

        var stage = Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<HostOutage>("""{"stage":"Run","try":1,"cause":"lost","came":"lost"}""", JsonSerializerOptions.Web));
        var came = Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<HostOutage>("""{"stage":"run","try":1,"cause":"lost","came":2}""", JsonSerializerOptions.Web));

        Assert.Equal(("'Run' is no stage of a try of a lost host: one of ask, sync, holder-sync, run, check, bring-back", "$.stage"), (stage.Message, stage.Path));
        Assert.Equal(
            ("a Number is no end of a try of a lost host: one of lost, started, reattached, ended-meanwhile, started-again, started-again-after-restart, gone-again, lost-again, final, spent, stopped", "$.came"),
            (came.Message, came.Path));
    }

    /// <summary>
    /// A try is held to the kinds of try a stage makes: numbered from 1; one that came to <c>lost</c> or <c>lost-again</c>
    /// lost the host, and one that came to <c>final</c> met an end no waiting changes, so each has a cause; one that came to
    /// <c>gone-again</c> lost nothing, and one that came to <c>spent</c> or <c>stopped</c> is the stage's last record, so
    /// none of them has one - and a try that took the work up may have lost the host after it, or not.
    /// </summary>
    [Theory]
    [InlineData(1, Cause, HostOutageCame.Lost, null)]
    [InlineData(2, Cause, HostOutageCame.LostAgain, null)]
    [InlineData(2, Cause, HostOutageCame.Final, null)]
    [InlineData(2, Cause, HostOutageCame.Reattached, null)]
    [InlineData(2, null, HostOutageCame.Reattached, null)]
    [InlineData(8, null, HostOutageCame.GoneAgain, null)]
    [InlineData(4, null, HostOutageCame.Spent, null)]
    [InlineData(2, null, HostOutageCame.Stopped, null)]
    [InlineData(0, Cause, HostOutageCame.Lost, "try 0 of its run is numbered below 1")]
    [InlineData(1, null, HostOutageCame.Lost, "try 1 of its run came to 'lost' with no cause")]
    [InlineData(3, null, HostOutageCame.LostAgain, "try 3 of its run came to 'lost-again' with no cause")]
    [InlineData(2, null, HostOutageCame.Final, "try 2 of its run came to 'final' with no cause")]
    [InlineData(8, Cause, HostOutageCame.GoneAgain, "try 8 of its run came to 'gone-again', which loses no host, with a cause")]
    [InlineData(4, Cause, HostOutageCame.Spent, "try 4 of its run came to 'spent', which loses no host, with a cause")]
    [InlineData(2, Cause, HostOutageCame.Stopped, "try 2 of its run came to 'stopped', which loses no host, with a cause")]
    public void ATry_IsHeldToTheKindsOfTryAStageMakes(int tried, string? cause, HostOutageCame came, string? problem)
        => Assert.Equal(problem, new HostOutage(HostOutageStage.Run, tried, tried == 1 ? null : 5, cause, came).Problem());

    /// <summary>
    /// A try lost the host where it has a cause, whatever it came to first - but a final try, whose cause is what ended the
    /// work, which is never counted as a time the host was lost, nor said among the losses of spent tries.
    /// </summary>
    [Fact]
    public void AFinalTry_IsNeverCountedAsAHostLost()
    {
        HostOutage[] tries =
        [
            new(HostOutageStage.Run, 1, null, Cause, HostOutageCame.Lost),
            new(HostOutageStage.Run, 2, 5, "the key ssh mac showed is not the one known for it, so ssh refused it (exit 255)", HostOutageCame.Final),
        ];

        Assert.Equal((true, false), (tries[0].LostTheHost, tries[1].LostTheHost));
        Assert.Equal("lost the host once (run final)", HostOutages.Describe(tries, record: null));
        Assert.Equal($"the host was lost once - {Cause}", HostOutages.Spent(tries));
    }

    /// <summary>The schedule is the user's: 5 s, 10 s, 30 s - three more tries, and no more.</summary>
    [Fact]
    public void TheSchedule_IsFiveTenThirtySeconds()
        => Assert.Equal([TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(30)], HostOutages.Schedule);

    /// <summary>
    /// The schedule's tries are said as they come: each wait after the try before it, so they chain, never all read from the
    /// loss.
    /// </summary>
    [Fact]
    public void TheSchedulesTries_AreSaidAsTheyChain()
        => Assert.Equal(
            "5s after the try that lost it, and again 10s after that one, and again 30s after that",
            HostOutages.Chained(DssHarness.Core.Execution.LedgerReport.FormatDuration));

    /// <summary>
    /// A report is a result, whatever came after it or what code it carried: a test that aborted on its own (134) is the
    /// work's own end, and ssh ending 255 after the report changes nothing.
    /// </summary>
    [Theory]
    [InlineData(0, "")]
    [InlineData(255, "Connection to mac closed by remote host.\n")]
    [InlineData(134, "Aborted (core dumped)\n")]
    public void AReport_IsAResult_WhateverFollowedIt(int exitCode, string error)
    {
        var end = HostOutages.Classify(Ended(exitCode, error, beatLost: exitCode == 255 ? "the pipe is broken" : null), HostAgentStart.Heard, reported: true, Mac);

        Assert.Equal(new HostCallEnd.Reported(), end);
    }

    /// <summary>
    /// The agent served and the session ended with no report - ssh's 255, this machine unable to write to the connection,
    /// or the agent ended under it - so the host was lost while the work ran, said with ssh's own words: a clause, which a
    /// wait and the spent tries go on after, so the full stop those words end with is left off. One beat the system
    /// aborted, the next ones written, is no connection that ended: the agent's end under it is said as the agent's. Over ssh
    /// a code above 128 with no line of the agent's own, after its started line, that an exception ended it is no defect of
    /// the agent's to read - the <c>ssh</c> here a signal ended has such a code too - so it is a host lost, said with what
    /// came, a startup file's own such line before the started line among it. Red where that line was read as the agent's.
    /// </summary>
    [Theory]
    [InlineData(255, "client_loop: send disconnect: Connection reset\n", null, "the connection to ssh mac ended while the work ran (exit 255): client_loop: send disconnect: Connection reset")]
    [InlineData(255, "Connection to mac closed by remote host.\n", null, "the connection to ssh mac ended while the work ran (exit 255): Connection to mac closed by remote host")]
    [InlineData(1, "", "the pipe is broken", "the connection to ssh mac ended while the work ran (exit 1)")]
    [InlineData(137, "", null, "the agent serving the work on ssh mac ended with no report (exit 137)")]
    [InlineData(137, "", "the system ended the call", "the agent serving the work on ssh mac ended with no report (exit 137)", false)]
    [InlineData(134, "host-agent: serving n-1\n", null, "the agent serving the work on ssh mac ended with no report (exit 134): host-agent: serving n-1")]
    [InlineData(
        134,
        "Unhandled exception. System.Exception: a profile's own\nhost-agent: serving n-1\n",
        null,
        "the agent serving the work on ssh mac ended with no report (exit 134): Unhandled exception. System.Exception: a profile's own / "
            + "host-agent: serving n-1")]
    public void AServedRequestWithNoReport_IsAHostLost(int exitCode, string error, string? beatLost, string cause, bool inputEnded = true)
        => Assert.Equal(
            new HostCallEnd.Lost(cause, Unreached: false),
            HostOutages.Classify(Ended(exitCode, error, beatLost: beatLost, inputEnded: inputEnded), Heard(started: true, error), reported: false, Mac));

    /// <summary>
    /// The session ended with no report because the host's own DssHarness failed as a defect - as the agent served, or before
    /// it said a word: the runtime saying an exception ended it after the agent's own started line, with a carriage return or
    /// without, whatever the code, since only the agent's own words follow that line; or, where the program there gave a code
    /// of its own, such a line anywhere in what the connection carried, or the code a defect has, with its failure line or
    /// none. Running it again meets the same defect, so it is as it was, never a host lost, said as the defect it is with
    /// what the connection carried. Red where the line after the started line was read only beside a code of the program's
    /// own: a crash a signal's code came with was tried again.
    /// </summary>
    [Theory]
    [InlineData(true, 134, "host-agent: serving n-1\nUnhandled exception. System.InvalidOperationException: the defect.\n   at Somewhere()\n", " (exit 134): host-agent: serving n-1 / Unhandled exception. System.InvalidOperationException: the defect. / at Somewhere()")]
    [InlineData(true, 134, "host-agent: serving n-1\r\nUnhandled exception. System.InvalidOperationException: the defect.\r\n   at Somewhere()\r\n", " (exit 134): host-agent: serving n-1 / Unhandled exception. System.InvalidOperationException: the defect. / at Somewhere()")]
    [InlineData(true, 255, "host-agent: serving n-1\nUnhandled exception. System.InvalidOperationException: the defect.\nConnection to mac closed by remote host.\n", " (exit 255): host-agent: serving n-1 / Unhandled exception. System.InvalidOperationException: the defect. / Connection to mac closed by remote host")]
    [InlineData(true, 82, "Unhandled exception. System.InvalidOperationException: the defect.\n   at Somewhere()\n", " (exit 82): Unhandled exception. System.InvalidOperationException: the defect. / at Somewhere()")]
    [InlineData(false, 128, "Unhandled exception. System.InvalidOperationException: the defect.\n", " (exit 128): Unhandled exception. System.InvalidOperationException: the defect")]
    [InlineData(true, HarnessExit.InternalError, "", " (exit 70)")]
    [InlineData(true, HarnessExit.InternalError, "host-agent: FAIL - the defect\n", " (exit 70): host-agent: FAIL - the defect")]
    [InlineData(false, HarnessExit.InternalError, "host-agent: FAIL - the defect\n", " (exit 70): host-agent: FAIL - the defect")]
    [InlineData(false, 82, "Unhandled exception. System.InvalidOperationException: the defect.\n", " (exit 82): Unhandled exception. System.InvalidOperationException: the defect")]
    public void ARequestWhoseDssHarnessFailedAsADefect_IsAsItWas_SaidAsTheDefect(bool started, int exitCode, string error, string said)
        => Assert.Equal(
            new HostCallEnd.Ended($"the host's DssHarness on ssh mac failed as a defect{said}"),
            HostOutages.Classify(Ended(exitCode, error), Heard(started, error), reported: false, Mac));

    /// <summary>
    /// A test's crash its run relayed is a line of the run's, never a defect of the host's: framed whole, or cut short by the
    /// loss with ssh's words glued onto it, a connection that ended with it is a host lost, said with it.
    /// </summary>
    [Theory]
    [InlineData(
        "host-agent: serving n-1\nhost-agent|51| Unhandled exception. System.Exception: a test's own|host-agent\nConnection to mac closed by remote host.\n",
        "host-agent: serving n-1 / host-agent|51| Unhandled exception. System.Exception: a test's own|host-agent / Connection to mac closed by remote host")]
    [InlineData(
        "host-agent|51| Unhandled exception. System.Exception: a teclient_loop: send disconnect: Broken pipe\n",
        "host-agent|51| Unhandled exception. System.Exception: a teclient_loop: send disconnect: Broken pipe")]
    public void ATestsCrashARunRelayed_IsNoDefectOfTheHosts(string error, string said)
        => Assert.Equal(
            new HostCallEnd.Lost($"the connection to ssh mac ended while the work ran (exit 255): {said}", Unreached: false),
            HostOutages.Classify(Ended(HostProbes.SshFailed, error), Heard(started: true, error, relayed: true), reported: false, Mac));

    /// <summary>
    /// A host that stopped answering - ssh never connected - ran nothing, and is a host lost that may be waking, said in
    /// ssh's words with their full stop left off.
    /// </summary>
    [Theory]
    [InlineData("ssh: connect to host mac port 22: Connection timed out\n", "ssh: connect to host mac port 22: Connection timed out")]
    [InlineData("ssh: Could not resolve hostname mac: No such host is known.\n", "ssh: Could not resolve hostname mac: No such host is known")]
    public void ANeverConnectedRequest_IsAHostLost_ThatMayBeWaking(string error, string said)
        => Assert.Equal(
            new HostCallEnd.Lost($"ssh mac did not answer: the host could not be reached: ssh said {said}", Unreached: true),
            HostOutages.Classify(Ended(255, error), HostAgentStart.Unheard, reported: false, Mac));

    /// <summary>
    /// Every other end with no report and no session stays as it was, never tried again, said as what it is with ssh's or
    /// the host's own words: a key that is not the one known, a login refused, a configuration ssh could not read, a program
    /// missing - and a connection that ended for none of these, never said to have ended before a session began, which its end
    /// does not tell: an <c>ssh</c> a signal ended, one that took no more of its input, one that broke under a startup file
    /// whose own ssh was refused or whose own program failed as a defect, and one a signal ended after a startup file's
    /// program said an exception ended it, its code above 128 no code of the agent's own. Red where every end of ssh's own
    /// was said so, where one of ssh's two other words for a configuration it cannot read was not read, where a line of the
    /// host's was, and where the startup file's line was read as the agent's defect beside a signal's code.
    /// </summary>
    [Theory]
    [InlineData(255, "Host key verification failed.\n", "the key ssh mac showed is not the one known for it, so ssh refused it (exit 255): Host key verification failed")]
    [InlineData(255, "user@mac: Permission denied (publickey).\n", "ssh mac refused ssh's login (exit 255): user@mac: Permission denied (publickey)")]
    [InlineData(255, "Bad configuration option: hostt\n", "ssh could not read its own configuration, so it never connected to ssh mac (exit 255): Bad configuration option: hostt")]
    [InlineData(
        255,
        "/home/dev/.ssh/config line 3: Bad port 'abc'.\n/home/dev/.ssh/config: terminating, 1 bad configuration options\n",
        "ssh could not read its own configuration, so it never connected to ssh mac (exit 255): /home/dev/.ssh/config line 3: Bad port 'abc'. / "
            + "/home/dev/.ssh/config: terminating, 1 bad configuration options")]
    [InlineData(
        255,
        "Bad owner or permissions on /home/dev/.ssh/config\n",
        "ssh could not read its own configuration, so it never connected to ssh mac (exit 255): Bad owner or permissions on /home/dev/.ssh/config")]
    [InlineData(
        255,
        "user@mac: Permission denied (publickey).\nConnection closed by remote host.\n",
        "the connection to ssh mac ended before the host's agent said it serves the work (exit 255): user@mac: Permission denied (publickey). / Connection closed by remote host")]
    [InlineData(
        255,
        "Unhandled exception. System.Exception: a profile's own\nConnection closed by remote host.\n",
        "the connection to ssh mac ended before the host's agent said it serves the work (exit 255): Unhandled exception. System.Exception: a profile's own / "
            + "Connection closed by remote host")]
    [InlineData(137, "", "the connection to ssh mac ended before the host's agent said it serves the work (exit 137)")]
    [InlineData(
        137,
        "Unhandled exception. System.Exception: a profile's own\n",
        "the connection to ssh mac ended before the host's agent said it serves the work (exit 137): Unhandled exception. System.Exception: a profile's own")]
    [InlineData(
        134,
        "Unhandled exception. System.InvalidOperationException: the defect.\n",
        "the connection to ssh mac ended before the host's agent said it serves the work (exit 134): Unhandled exception. System.InvalidOperationException: the defect")]
    [InlineData(1, "", "the connection to ssh mac ended before the host's agent said it serves the work (exit 1)", true)]
    [InlineData(255, "Connection closed by remote host.\n", "the connection to ssh mac ended before the host's agent said it serves the work (exit 255): Connection closed by remote host")]
    [InlineData(-1, "ssh ended\n", "the connection to ssh mac ended before the host's agent said it serves the work (exit -1): ssh ended")]
    [InlineData(127, "sh: dssharness: not found\n", "the host's agent on ssh mac ended before it served the work (exit 127): sh: dssharness: not found")]
    public void AnyOtherEndWithNoSession_IsAsItWas_SaidAsWhatItIs(int exitCode, string error, string cause, bool inputEnded = false)
        => Assert.Equal(
            new HostCallEnd.Ended(cause),
            HostOutages.Classify(Ended(exitCode, error, beatLost: inputEnded ? "the pipe is broken" : null), Heard(started: false, error), reported: false, Mac));

    /// <summary>
    /// A call made again once its pinned one reached nothing is read by its own end alone, whatever the first one said -
    /// unreached, or the key refused - which is shown ahead of it: a second that broke before a word is a connection that
    /// ended, and one the host was never reached by again is lost for its own cause. Red where the two's words were read as
    /// one: a call that had reached the host was said never to have.
    /// </summary>
    [Theory]
    [InlineData("ssh: connect to host mac port 22: Connection timed out")]
    [InlineData("Host key verification failed.")]
    public void ACallMadeAgain_IsReadByItsOwnEnd_ShownAfterTheFirstsWords(string first)
    {
        var broken = Ended(255, "Connection closed by remote host.\n") with { EarlierError = first + "\n" };
        var unreached = Ended(255, "ssh: connect to host mac port 22: No route to host\n") with { EarlierError = first + "\n" };

        Assert.Equal(
            new HostCallEnd.Ended(
                $"the connection to ssh mac ended before the host's agent said it serves the work (exit 255): {first} / Connection closed by remote host"),
            HostOutages.Classify(broken, HostAgentStart.Unheard, reported: false, Mac));
        Assert.Equal(
            new HostCallEnd.Lost("ssh mac did not answer: the host could not be reached: ssh said ssh: connect to host mac port 22: No route to host", Unreached: true),
            HostOutages.Classify(unreached, HostAgentStart.Unheard, reported: false, Mac));
    }

    /// <summary>
    /// A request that reached a bound the person set is as it was, never a host lost, whatever ended with it - ssh's words as
    /// the work was cut, this machine unable to write to the connection, ssh still connecting: trying it again only reaches
    /// the bound again.
    /// </summary>
    [Theory]
    [InlineData(true, 255, "Connection to mac closed by remote host.\n", null)]
    [InlineData(true, 1, "", "the pipe is broken")]
    [InlineData(false, 255, "ssh: connect to host mac port 22: Connection timed out\n", null)]
    public void ARequestThatReachedItsBound_IsAsItWas(bool started, int exitCode, string error, string? beatLost)
        => Assert.Equal(
            new HostCallEnd.Ended("no report came within the bound set for the work, 0 s"),
            HostOutages.Classify(Ended(exitCode, error, timedOut: true, beatLost: beatLost), Heard(started, error), reported: false, Mac));

    /// <summary>A WSL distribution's request that ended with no report is no host lost over ssh: as it was, said so.</summary>
    [Fact]
    public void AWslRequestWithNoReport_IsAsItWas()
    {
        var wsl = new HostConnection { Host = HostId.Wsl("Example-Linux"), Distribution = "Example-Linux" };

        Assert.Equal(
            new HostCallEnd.Ended("the work on wsl Example-Linux ended with no report (exit 255): Connection reset"),
            HostOutages.Classify(Ended(255, "Connection reset\n"), HostAgentStart.Heard, reported: false, wsl));
    }

    /// <summary>
    /// The hold span is built from the connection's own settings and the schedule: two keep-alives, the schedule's 45 s,
    /// and for each of its three tries the wake window and three connect timeouts - 330 s by default.
    /// </summary>
    [Fact]
    public void TheHoldSpan_IsBuiltFromTheConnectionsSettings()
    {
        Assert.Equal(TimeSpan.FromSeconds(60 + 45 + (3 * 75)), HostOutages.HoldSpan(Mac));
        Assert.Equal(330, HostOutages.HoldSeconds(Mac));

        var sleepy = Mac with { KeepAliveSeconds = 10, ConnectTimeoutSeconds = 5, WakeWaitSeconds = 60 };

        Assert.Equal(TimeSpan.FromSeconds(20 + 45 + (3 * (60 + 15))), HostOutages.HoldSpan(sleepy));
    }

    /// <summary>
    /// Spent tries are said in order: the first loss, then each later try's wait and what it met - one that took the work
    /// up and lost it again among them, after which the schedule started over - and the spent record that ends the stage
    /// says nothing of its own.
    /// </summary>
    [Fact]
    public void SpentTries_AreSaidInOrder()
    {
        HostOutage[] tries =
        [
            new(HostOutageStage.Run, 1, null, "reset", HostOutageCame.Lost),
            new(HostOutageStage.Run, 2, 5, "timed out", HostOutageCame.Reattached),
            new(HostOutageStage.Run, 3, 5, "refused", HostOutageCame.LostAgain),
            new(HostOutageStage.Run, 4, 10, "timed out", HostOutageCame.LostAgain),
            new(HostOutageStage.Run, 5, 30, "timed out", HostOutageCame.LostAgain),
            new(HostOutageStage.Run, 5, null, null, HostOutageCame.Spent),
        ];

        Assert.Equal(
            "the host was lost 5 times - reset; tried again after 5s: timed out; tried again after 5s: refused; "
            + "tried again after 10s: timed out; tried again after 30s: timed out",
            HostOutages.Spent(tries));
    }

    /// <summary>
    /// How a try that reached the host says what it found, what a try after the first came to in the records, and whether
    /// the leg's build directory is cleared before the work starts again: only a run's, after the host restarted under it -
    /// never a check's, which builds nothing. A run the try started itself - no try before it reached the host with it -
    /// says nothing more than the run does.
    /// </summary>
    [Theory]
    [InlineData(HostOutageStage.Run, HostRunState.Started, null, HostOutageCame.Started, false)]
    [InlineData(HostOutageStage.Run, HostRunState.Attached, "reattached to its run on ssh mac: the work went on meanwhile", HostOutageCame.Reattached, false)]
    [InlineData(HostOutageStage.Run, HostRunState.Ended, "its run on ssh mac had ended meanwhile: its result is read", HostOutageCame.EndedMeanwhile, false)]
    [InlineData(HostOutageStage.Run, HostRunState.Crashed, "its run on ssh mac had ended meanwhile, its DssHarness failing as a defect: what it said is read", HostOutageCame.EndedMeanwhile, false)]
    [InlineData(HostOutageStage.Run, HostRunState.Gone, "its run on ssh mac was gone, and nothing of it runs: started again from its start", HostOutageCame.StartedAgain, false)]
    [InlineData(
        HostOutageStage.Run,
        HostRunState.GoneAfterRestart,
        "its run on ssh mac was gone, the host having restarted: its build directory is cleared, and it is started again from its start",
        HostOutageCame.StartedAfterRestart,
        true)]
    [InlineData(
        HostOutageStage.Check,
        HostRunState.GoneAfterRestart,
        "its run on ssh mac was gone, the host having restarted: started again from its start",
        HostOutageCame.StartedAfterRestart,
        false)]
    public void WhatATryFound_IsSaid_Recorded_AndClearsTheBuildOnlyAfterARestart(HostOutageStage stage, HostRunState found, string? said, HostOutageCame? came, bool clears)
        => Assert.Equal(
            (said, came, clears),
            (HostOutages.Found(found, new HostWork("its run on ssh mac"), stage), HostOutages.Came(found), HostOutages.ClearsTheBuild(stage, found)));

    /// <summary>
    /// A stage whose request lost its ssh host - carried as the request's end (<see cref="HostOutages.Unreported"/>) - is made
    /// again whole on the schedule: each wait said as it begins, the try after it said as it starts, and each try recorded
    /// as it ends - the loss, then the try that made the stage again from its start.
    /// </summary>
    [Fact]
    public async Task AStageThatLostItsHost_IsMadeAgainWhole_EachTrySaidAndRecorded()
    {
        var clock = new JumpingClock();
        var (said, outages, tries) = (new List<string>(), new List<HostOutage>(), 0);

        var made = await HostOutages.StageAsync(
            new HostStage(HostOutageStage.Sync, HostId.Ssh("mac"), new HostWork(Subject), said.Add, outages.Add),
            _ => ++tries == 1 ? Task.FromException<string>(LostRequest()) : Task.FromResult("synced"),
            clock,
            TestContext.Current.CancellationToken);

        Assert.Equal("synced", made);
        Assert.Equal([TimeSpan.FromSeconds(5)], clock.Waits);
        Assert.Equal(
            [
                new HostOutage(HostOutageStage.Sync, 1, null, Cause, HostOutageCame.Lost),
                new HostOutage(HostOutageStage.Sync, 2, 5, null, HostOutageCame.StartedAgain),
            ],
            outages);
        Assert.Equal(
            [
                $"waits for {Subject}: {Cause}; tries again in 5s",
                $"{Subject} is made again from its start, once the request lost before has ended on the host",
            ],
            said);
    }

    /// <summary>
    /// A stage whose ssh host is lost on every try the schedule gives ends unavailable, naming the host and every try, each
    /// recorded, and the spent record last.
    /// </summary>
    [Fact]
    public async Task AStageThatLostItsHostOnEveryTry_EndsUnavailable_EveryTrySaidAndRecorded()
    {
        var clock = new JumpingClock();
        var outages = new List<HostOutage>();

        var spent = await Assert.ThrowsAsync<HarnessException>(() => HostOutages.StageAsync(
            new HostStage(HostOutageStage.Sync, HostId.Ssh("mac"), new HostWork(Subject), _ => { }, outages.Add),
            _ => Task.FromException<string>(LostRequest()),
            clock,
            TestContext.Current.CancellationToken));

        Assert.Equal(
            (HarnessExit.HostUnavailable,
                $"ssh mac: the host was lost 4 times - {Cause}; tried again after 5s: {Cause}; tried again after 10s: {Cause}; "
                + $"tried again after 30s: {Cause}"),
            (spent.ExitCode, spent.Message));
        Assert.Equal([TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(30)], clock.Waits);
        Assert.Equal(
            [
                new HostOutage(HostOutageStage.Sync, 1, null, Cause, HostOutageCame.Lost),
                new HostOutage(HostOutageStage.Sync, 2, 5, Cause, HostOutageCame.LostAgain),
                new HostOutage(HostOutageStage.Sync, 3, 10, Cause, HostOutageCame.LostAgain),
                new HostOutage(HostOutageStage.Sync, 4, 30, Cause, HostOutageCame.LostAgain),
                new HostOutage(HostOutageStage.Sync, 4, null, null, HostOutageCame.Spent),
            ],
            outages);
    }

    /// <summary>
    /// A stage stopped while it waits to be made again ends at once - the wait never waited out, no try made after it - and
    /// the stop is said and recorded last, as the try it ended, its wait as far as it went.
    /// </summary>
    [Fact]
    public async Task AStageStoppedWhileItWaits_EndsAtOnce_TheStopSaidAndRecorded()
    {
        var clock = new JumpingClock();
        var (said, outages, tries) = (new List<string>(), new List<HostOutage>(), 0);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => HostOutages.StageAsync(
            new HostStage(
                HostOutageStage.Sync,
                HostId.Ssh("mac"),
                new HostWork(Subject),
                line =>
                {
                    said.Add(line);

                    // Stopped as the wait is told, before it waits at all.
                    if (line.StartsWith("waits for ", StringComparison.Ordinal))
                    {
                        stop.Cancel();
                    }
                },
                outages.Add),
            _ =>
            {
                tries++;
                return Task.FromException<string>(LostRequest());
            },
            clock,
            stop.Token));

        Assert.Equal(1, tries);
        Assert.Empty(clock.Waits);
        Assert.Equal(
            [
                new HostOutage(HostOutageStage.Sync, 1, null, Cause, HostOutageCame.Lost),
                new HostOutage(HostOutageStage.Sync, 2, 0, null, HostOutageCame.Stopped),
            ],
            outages);
        Assert.Equal(
            [
                $"waits for {Subject}: {Cause}; tries again in 5s",
                $"stopped while waiting to try {Subject} again, so no try is made after it",
            ],
            said);
    }

    /// <summary>
    /// A stage stopped in a try after a wait - not in the wait - ends as a stop in any try ends: nothing is said or recorded
    /// of the stop, which is no try of its own, beyond the tries made before it.
    /// </summary>
    [Fact]
    public async Task AStageStoppedInATryAfterAWait_RecordsNoStopOfItsOwn()
    {
        var clock = new JumpingClock();
        var (said, outages, tries) = (new List<string>(), new List<HostOutage>(), 0);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => HostOutages.StageAsync(
            new HostStage(HostOutageStage.Sync, HostId.Ssh("mac"), new HostWork(Subject), said.Add, outages.Add),
            _ =>
            {
                if (++tries == 1)
                {
                    return Task.FromException<string>(LostRequest());
                }

                stop.Cancel();
                return Task.FromCanceled<string>(stop.Token);
            },
            clock,
            stop.Token));

        Assert.Equal(2, tries);
        Assert.Equal([TimeSpan.FromSeconds(5)], clock.Waits);
        Assert.Equal([new HostOutage(HostOutageStage.Sync, 1, null, Cause, HostOutageCame.Lost)], outages);
        Assert.Equal(
            [
                $"waits for {Subject}: {Cause}; tries again in 5s",
                $"{Subject} is made again from its start, once the request lost before has ended on the host",
            ],
            said);
    }

    /// <summary>
    /// A stage whose request ended any other way - a refusal the host answered, the host unavailable carrying no end of a
    /// request that came to no report - ends as that request did, as it always has: never tried again, and the first try
    /// nothing to record. A try after the first that ended so is recorded as the try that made the stage again, and ends it
    /// as it ended.
    /// </summary>
    [Theory]
    [InlineData(false, HarnessExit.CommandFailed)]
    [InlineData(false, HarnessExit.HostUnavailable)]
    [InlineData(true, HarnessExit.CommandFailed)]
    public async Task AStageWhoseRequestEndedAnyOtherWay_EndsAsItDid(bool lostFirst, int exitCode)
    {
        var clock = new JumpingClock();
        var outages = new List<HostOutage>();
        var tries = 0;
        var ended = new HarnessException(exitCode, "ssh mac: the host's disk is full");

        var raised = await Assert.ThrowsAsync<HarnessException>(() => HostOutages.StageAsync(
            new HostStage(HostOutageStage.Sync, HostId.Ssh("mac"), new HostWork(Subject), _ => { }, outages.Add),
            _ => Task.FromException<string>(++tries == 1 && lostFirst ? LostRequest() : ended),
            clock,
            TestContext.Current.CancellationToken));

        HostOutage[] recorded = lostFirst
            ? [new HostOutage(HostOutageStage.Sync, 1, null, Cause, HostOutageCame.Lost), new HostOutage(HostOutageStage.Sync, 2, 5, null, HostOutageCame.StartedAgain)]
            : [];
        TimeSpan[] waited = lostFirst ? [TimeSpan.FromSeconds(5)] : [];

        Assert.Same(ended, raised);
        Assert.Equal(recorded, outages);
        Assert.Equal(waited, clock.Waits);
    }

    /// <summary>
    /// What a request of a stage ends with where no report came, and only that, is read as how it ended, with the request's
    /// nonce and what ended it - its host lost, or an end no waiting changes: the host unavailable with no end carried, or an
    /// end carried by another code, is none.
    /// </summary>
    [Fact]
    public void AnEndWithNoReportIsReadOnlyOffWhatARequestThatCameToNoneEndedWith()
    {
        var lost = HostOutages.UnreportedIn(LostRequest());
        var ended = HostOutages.UnreportedIn(EndedRequest());

        Assert.Equal<(string?, HostCallEnd.Unreported?)>(("n-1", new HostCallEnd.Lost(Cause, Unreached: false)), (lost?.Nonce, lost?.End));
        Assert.Equal<(string?, HostCallEnd.Unreported?)>(("n-2", new HostCallEnd.Ended(Final)), (ended?.Nonce, ended?.End));
        Assert.Null(HostOutages.UnreportedIn(new HarnessException(HarnessExit.HostUnavailable, "ssh mac: the host could not be reached")));
        Assert.Null(HostOutages.UnreportedIn(new HarnessException(HarnessExit.CommandFailed, "said", new HostWorkUnreportedException("n-1", new HostCallEnd.Lost(Cause, Unreached: false)))));
    }

    /// <summary>
    /// A stage whose later try's request met an end no waiting changes - the host's key refused, its DssHarness failing as a
    /// defect - ends as that request did, its try recorded final with what ended it, as a held run's is: never as the try
    /// that made the stage again, nor counted as a time the host was lost. On the first try it is the stage's end alone,
    /// nothing recorded.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AStageWhoseLaterTryMetAnEndNoWaitingChanges_IsRecordedFinal_WithWhatEndedIt(bool lostFirst)
    {
        var clock = new JumpingClock();
        var outages = new List<HostOutage>();
        var tries = 0;
        var ended = EndedRequest();

        var raised = await Assert.ThrowsAsync<HarnessException>(() => HostOutages.StageAsync(
            new HostStage(HostOutageStage.Sync, HostId.Ssh("mac"), new HostWork(Subject), _ => { }, outages.Add),
            _ => Task.FromException<string>(++tries == 1 && lostFirst ? LostRequest() : ended),
            clock,
            TestContext.Current.CancellationToken));

        HostOutage[] recorded = lostFirst
            ? [new HostOutage(HostOutageStage.Sync, 1, null, Cause, HostOutageCame.Lost), new HostOutage(HostOutageStage.Sync, 2, 5, Final, HostOutageCame.Final)]
            : [];

        Assert.Same(ended, raised);
        Assert.Equal(recorded, outages);
        Assert.Equal(lostFirst ? 2 : 1, tries);
    }

    /// <summary>
    /// A leg's line says its tries as how many times its work lost the host, each stage once - in the order the stages were
    /// first lost - with what its last try came to, and where every try is kept where they were kept; a leg whose work lost
    /// no host says nothing of it.
    /// </summary>
    [Fact]
    public void ALegsTries_AreSaidAsTheTimesItsWorkLostTheHost_AndWhatEachStageCameTo()
    {
        HostOutage[] spent =
        [
            new(HostOutageStage.Sync, 1, null, Cause, HostOutageCame.Lost),
            new(HostOutageStage.Sync, 2, 5, Cause, HostOutageCame.LostAgain),
            new(HostOutageStage.Sync, 2, null, null, HostOutageCame.Spent),
        ];
        HostOutage[] takenUp =
        [
            new(HostOutageStage.Run, 1, null, Cause, HostOutageCame.Lost),
            new(HostOutageStage.Run, 2, 5, null, HostOutageCame.Reattached),
            new(HostOutageStage.BringBack, 1, null, Cause, HostOutageCame.Lost),
            new(HostOutageStage.BringBack, 2, 5, Cause, HostOutageCame.LostAgain),
            new(HostOutageStage.BringBack, 3, 10, null, HostOutageCame.StartedAgain),
        ];

        Assert.Null(HostOutages.Describe([], "/runs/r1/arm/outages.jsonl"));
        Assert.Equal("lost the host twice (sync spent)", HostOutages.Describe(spent, null));
        Assert.Equal(
            "lost the host 3 times (run reattached, bring-back started-again), its tries in '/runs/r1/arm/outages.jsonl'",
            HostOutages.Describe(takenUp, "/runs/r1/arm/outages.jsonl"));
    }

    /// <summary>What a stage's request lost with its host, after the host's agent said it serves it, ends with.</summary>
    private static HarnessException LostRequest() => HostOutages.Unreported(
        "ssh mac: 'write-many' never reported how it finished, so it may not have run, or run only in part; the connection ended with "
            + "exit 255: Connection to 192.0.2.10 closed by remote host.",
        "n-1",
        new HostCallEnd.Lost(Cause, Unreached: false));

    /// <summary>What a stage's request whose host's key ssh refused - an end no waiting changes - ends with.</summary>
    private static HarnessException EndedRequest() => HostOutages.Unreported(
        "ssh mac: 'write-many' never reported how it finished, so it may not have run, or run only in part; the connection ended with exit 255: "
            + "Host key verification failed.",
        "n-2",
        new HostCallEnd.Ended(Final));
}
