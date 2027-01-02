using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Json;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;
using DssHarness.Core.Waiting;

namespace DssHarness.Tests;

/// <summary>
/// A host's side of a held run: started by its keeper, relayed from its journal, taken up again as it stands - attached,
/// ended, gone, gone after the host restarted, or crashed - an earlier run of the same leg in the same copy stopped, the
/// keeper holding the run for its hold once its machine is away, a run its machine left in the room a new run is asked into
/// stopped, and the journals nothing serves swept. Every wait passes
/// on a clock of the test's own, or by a step of its own: none on the machine's.
/// </summary>
public sealed class HostHeldRunsTests
{
    private const int Agent = 100;
    private const int Keeper = 4242;
    private const string Boot = "boot-1";
    private const string Copy = "/copies/repo";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>
    /// A run request with a hold is relayed, never served in the agent: the agent says it serves it, its keeper is started
    /// detached, what it writes is relayed after the resumed line on each stream, the relayed line said once all of it is,
    /// and its journal is removed once its end is acknowledged.
    /// </summary>
    [Fact]
    public async Task AHeldRun_IsStartedByItsKeeperRelayedAndForgottenOnceItsEndIsAcknowledged()
    {
        const string nonce = "n-1";
        Rig rig = null!;
        rig = new Rig(onStart: _ =>
        {
            rig.Write(nonce, HostRunJournal.OutputFile, HostAgentProtocol.StartedLine(nonce), "built");
            rig.Write(nonce, HostRunJournal.ErrorFile, HostAgentProtocol.StartedLine(nonce), HostAgentProtocol.CompletionLine(nonce, HarnessExit.Success));
        });
        using var owned = rig;
        var (output, error) = (new StringWriter(), new StringWriter());

        var code = await rig.Service().ServeAsync(
            Input(Request(Held(nonce)), HostAgentProtocol.ControlLine(nonce, HostRunControl.Ack)),
            output,
            error,
            NeverRun,
            Token);

        Assert.Equal(HarnessExit.Success, code);
        Assert.Equal([HostAgentProtocol.KeeperCommandName, nonce], Assert.Single(rig.Launcher.Started));
        Assert.Equal(
            [HostAgentProtocol.StartedLine(nonce), HostAgentProtocol.ResumedLine(nonce, HostRunState.Started), HostAgentProtocol.Framed(HostAgentProtocol.StartedLine(nonce)), HostAgentProtocol.Framed("built"), HostAgentProtocol.RelayedLine(nonce)],
            Lines(output));
        Assert.Equal(
            [HostAgentProtocol.StartedLine(nonce), HostAgentProtocol.ResumedLine(nonce, HostRunState.Started), HostAgentProtocol.Framed(HostAgentProtocol.StartedLine(nonce)), HostAgentProtocol.Framed(HostAgentProtocol.CompletionLine(nonce, HarnessExit.Success))],
            Lines(error));
        Assert.False(rig.Journal.Holds(nonce));
    }

    /// <summary>A run is started once: a second request with the nonce of one kept is refused, and nothing is started.</summary>
    [Fact]
    public async Task AHeldRunKeptAlready_IsNotStartedAgain()
    {
        const string nonce = "n-1b";
        using var rig = new Rig();
        rig.Journal.Begin(nonce, Held(nonce), Preparing(6000), Token);
        var (output, error) = (new StringWriter(), new StringWriter());

        var code = await rig.Held.RelayAsync(Held(nonce), Input(), output, error, Token);

        Assert.Equal(HarnessExit.UsageError, code);
        Assert.Empty(rig.Launcher.Started);
        Assert.Equal([HostAgentProtocol.StartedLine(nonce)], Lines(output));
        Assert.Equal(
            [HostAgentProtocol.StartedLine(nonce), FailureLine.For(HostAgentProtocol.CommandName, "a held run 'n-1b' is kept here already, and a run is started once")],
            Lines(error));
    }

    /// <summary>
    /// A run taken up while its keeper runs is attached: relayed from the lines its machine had read on each stream, and
    /// told the machine is back - then, once its keeper reports the run's end, relayed to that end.
    /// </summary>
    [Fact]
    public async Task ARunTakenUpWhileItsKeeperRuns_IsAttachedFromWhereItsMachineHadRead()
    {
        const string nonce = "n-2";
        using var rig = new Rig();
        rig.Kept(nonce, Held(nonce), new HostRunProcess(Keeper, Processes.Stamp(Keeper), Boot));
        rig.Write(nonce, HostRunJournal.OutputFile, HostAgentProtocol.StartedLine(nonce), "one", "two");
        rig.Write(nonce, HostRunJournal.ErrorFile, HostAgentProtocol.StartedLine(nonce));
        string? input = null;

        // Ends once the relay has told the run its machine is back, its run's end written as a keeper writes it: a keeper that
        // ends with no report ends the relay with no result (AKeeperEndingWithNoReport_EndsTheConnectionRelayingIt_AndTheRunIsGone).
        rig.Identity.Runs(
            Keeper,
            until: () => rig.Shared(nonce, HostRunJournal.InputFile).Length > 0,
            ended: () =>
            {
                input = string.Concat(rig.Shared(nonce, HostRunJournal.InputFile).Select(line => line + "\n"));
                rig.Write(nonce, HostRunJournal.ErrorFile, HostAgentProtocol.CompletionLine(nonce, HarnessExit.Success));
            });
        var (output, error) = (new StringWriter(), new StringWriter());

        var code = await rig.Held.RelayAsync(Resume(nonce, outputRead: 2, errorRead: 1), Input(HostAgentProtocol.ControlLine(nonce, HostRunControl.Ack)), output, error, Token);

        Assert.Equal(HarnessExit.Success, code);
        Assert.Equal([HostAgentProtocol.StartedLine(nonce), HostAgentProtocol.ResumedLine(nonce, HostRunState.Attached), HostAgentProtocol.Framed("two"), HostAgentProtocol.RelayedLine(nonce)], Lines(output));
        Assert.Equal(
            [HostAgentProtocol.StartedLine(nonce), HostAgentProtocol.ResumedLine(nonce, HostRunState.Attached), HostAgentProtocol.Framed(HostAgentProtocol.CompletionLine(nonce, HarnessExit.Success))],
            Lines(error));
        Assert.Equal(HostAgentProtocol.ControlLine(nonce, HostRunControl.Back) + "\n", input);
        Assert.Empty(rig.Launcher.Started);
        Assert.False(rig.Journal.Holds(nonce));
    }

    /// <summary>A run taken up once it ended is relayed from where its machine had read: its end with it.</summary>
    [Fact]
    public async Task ARunTakenUpOnceItEnded_IsRelayedToItsEnd()
    {
        const string nonce = "n-3";
        using var rig = new Rig();
        rig.Kept(nonce, Held(nonce), new HostRunProcess(Keeper, Processes.Stamp(Keeper), Boot));
        rig.Write(nonce, HostRunJournal.OutputFile, HostAgentProtocol.StartedLine(nonce), "one");
        rig.Write(nonce, HostRunJournal.ErrorFile, HostAgentProtocol.StartedLine(nonce), HostAgentProtocol.CompletionLine(nonce, 3));
        var (output, error) = (new StringWriter(), new StringWriter());

        var code = await rig.Held.RelayAsync(Resume(nonce, outputRead: 1, errorRead: 1), Input(HostAgentProtocol.ControlLine(nonce, HostRunControl.Ack)), output, error, Token);

        Assert.Equal(HarnessExit.Success, code);
        Assert.Equal([HostAgentProtocol.StartedLine(nonce), HostAgentProtocol.ResumedLine(nonce, HostRunState.Ended), HostAgentProtocol.Framed("one"), HostAgentProtocol.RelayedLine(nonce)], Lines(output));
        Assert.Equal([HostAgentProtocol.StartedLine(nonce), HostAgentProtocol.ResumedLine(nonce, HostRunState.Ended), HostAgentProtocol.Framed(HostAgentProtocol.CompletionLine(nonce, 3))], Lines(error));
        Assert.False(rig.Journal.Holds(nonce));
    }

    /// <summary>
    /// A run whose end cannot be said to its machine - the line saying all was relayed refused, the machine gone as it was
    /// written - ends the relay there, waiting for no acknowledgement nobody can send: the run kept for the next relay, told
    /// its machine is away. The relay's own stop comes in the same write, so a relay that waited ends through it, never
    /// hangs.
    /// </summary>
    [Fact]
    public async Task ARunWhoseEndCannotBeSaidToItsMachine_EndsTheRelay_WaitingForNoAcknowledgement()
    {
        const string nonce = "n-36";
        using var rig = new Rig();
        rig.Kept(nonce, Held(nonce), new HostRunProcess(Keeper, Processes.Stamp(Keeper), Boot));
        rig.Write(nonce, HostRunJournal.OutputFile, HostAgentProtocol.StartedLine(nonce), "one");
        rig.Write(nonce, HostRunJournal.ErrorFile, HostAgentProtocol.StartedLine(nonce), HostAgentProtocol.CompletionLine(nonce, 3));
        rig.Touch(nonce);
        using var stopped = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var output = new GoneAtTheEnd(HostAgentProtocol.RelayedLine(nonce), stopped);
        var error = new StringWriter();

        var code = await rig.Held.RelayAsync(Resume(nonce, outputRead: 1, errorRead: 1), new Open(), output, error, stopped.Token);

        Assert.Equal(HarnessExit.Success, code);
        Assert.Equal([HostAgentProtocol.StartedLine(nonce), HostAgentProtocol.ResumedLine(nonce, HostRunState.Ended), HostAgentProtocol.Framed("one")], Lines(output));
        Assert.Equal([HostAgentProtocol.StartedLine(nonce), HostAgentProtocol.ResumedLine(nonce, HostRunState.Ended), HostAgentProtocol.Framed(HostAgentProtocol.CompletionLine(nonce, 3))], Lines(error));
        Assert.True(rig.Journal.Holds(nonce));
        Assert.Equal([HostAgentProtocol.ControlLine(nonce, HostRunControl.Away)], rig.Read(nonce, HostRunJournal.InputFile));
    }

    /// <summary>
    /// A run whose end was relayed and never acknowledged - the connection ended first - is kept for the next relay, told
    /// its machine is away: never removed until its end is read.
    /// </summary>
    [Fact]
    public async Task ARunWhoseEndWasNotAcknowledged_IsKeptForTheNextRelay()
    {
        const string nonce = "n-3b";
        using var rig = new Rig();
        rig.Kept(nonce, Held(nonce), new HostRunProcess(Keeper, Processes.Stamp(Keeper), Boot));
        rig.Write(nonce, HostRunJournal.ErrorFile, HostAgentProtocol.StartedLine(nonce), HostAgentProtocol.CompletionLine(nonce, HarnessExit.Success));
        rig.Touch(nonce);
        var output = new StringWriter();
        var error = new Relayed(HostAgentProtocol.Framed(HostAgentProtocol.CompletionLine(nonce, HarnessExit.Success)));

        var code = await rig.Held.RelayAsync(Resume(nonce, outputRead: 0, errorRead: 1), new EndingOnce(error.Seen), output, error, Token);

        Assert.Equal(HarnessExit.Success, code);
        Assert.Equal([HostAgentProtocol.StartedLine(nonce), HostAgentProtocol.ResumedLine(nonce, HostRunState.Ended), HostAgentProtocol.RelayedLine(nonce)], Lines(output));
        Assert.Equal([HostAgentProtocol.StartedLine(nonce), HostAgentProtocol.ResumedLine(nonce, HostRunState.Ended), HostAgentProtocol.Framed(HostAgentProtocol.CompletionLine(nonce, HarnessExit.Success))], Lines(error));
        Assert.True(rig.Journal.Holds(nonce));
        Assert.Equal([HostAgentProtocol.ControlLine(nonce, HostRunControl.Away)], rig.Read(nonce, HostRunJournal.InputFile));
    }

    /// <summary>
    /// A keeper that ends with no report while a relay is attached - killed outright, no end recorded - ends that relay's
    /// connection at once with no report, said, rather than wait for an end nobody can acknowledge: the run ended whole and
    /// its journal removed, so the machine's next try finds it gone and starts it again.
    /// </summary>
    [Fact]
    public async Task AKeeperEndingWithNoReport_EndsTheConnectionRelayingIt_AndTheRunIsGone()
    {
        const string nonce = "n-20";
        using var rig = new Rig();
        rig.Kept(nonce, Held(nonce), new HostRunProcess(Keeper, Processes.Stamp(Keeper), Boot));
        rig.Write(nonce, HostRunJournal.OutputFile, HostAgentProtocol.StartedLine(nonce), "built half");
        rig.Write(nonce, HostRunJournal.ErrorFile, HostAgentProtocol.StartedLine(nonce));
        rig.Touch(nonce);
        var output = new Relayed(HostAgentProtocol.RelayedLine(nonce));
        var error = new StringWriter();

        // Killed once its machine is back.
        rig.Identity.Runs(Keeper, until: () => rig.Shared(nonce, HostRunJournal.InputFile).Length > 0);

        var code = await rig.Held.RelayAsync(Resume(nonce, outputRead: 1, errorRead: 1), new EndingOnce(output.Seen), output, error, Token);

        Assert.Equal(HarnessExit.HostUnavailable, code);
        Assert.Equal([HostAgentProtocol.StartedLine(nonce), HostAgentProtocol.ResumedLine(nonce, HostRunState.Attached), HostAgentProtocol.Framed("built half")], Lines(output));
        Assert.Equal(
            [
                HostAgentProtocol.StartedLine(nonce),
                HostAgentProtocol.ResumedLine(nonce, HostRunState.Attached),
                $"{HostAgentProtocol.CommandName}: the run's keeper (pid 4242) ended with no report to read as the run's result, so this connection ends, and the next finds the run gone",
            ],
            Lines(error));
        Assert.False(rig.Journal.Holds(nonce));
    }

    /// <summary>
    /// A keeper this host stopped while a relay is attached - its run recorded abandoned, then its completion line written -
    /// hands that line to nobody: what it reports answers nobody, so the relay ends with no report, as it does where the
    /// connection was down, and the run is started again; never read as the run's result.
    /// </summary>
    [Fact]
    public async Task AKeeperStoppedByItsHostWhileRelayed_HandsOnNoResult_AndTheRunIsGone()
    {
        const string nonce = "n-21";
        using var rig = new Rig();
        rig.Kept(nonce, Held(nonce), new HostRunProcess(Keeper, Processes.Stamp(Keeper), Boot));
        rig.Write(nonce, HostRunJournal.ErrorFile, HostAgentProtocol.StartedLine(nonce));
        rig.Touch(nonce);
        var output = new Relayed(HostAgentProtocol.RelayedLine(nonce));
        var error = new StringWriter();

        // Stopped by its host once its machine is back: recorded abandoned, then its run's end written, as a keeper does.
        rig.Identity.Runs(
            Keeper,
            until: () => rig.Shared(nonce, HostRunJournal.InputFile).Length > 0,
            ended: () =>
            {
                rig.Journal.RecordEnd(nonce, HostRunEnd.Abandonment);
                rig.Write(nonce, HostRunJournal.ErrorFile, HostAgentProtocol.CompletionLine(nonce, HarnessExit.Cancelled));
            });

        var code = await rig.Held.RelayAsync(Resume(nonce, outputRead: 0, errorRead: 1), new EndingOnce(output.Seen), output, error, Token);

        Assert.Equal(HarnessExit.HostUnavailable, code);
        Assert.Equal([HostAgentProtocol.StartedLine(nonce), HostAgentProtocol.ResumedLine(nonce, HostRunState.Attached)], Lines(output));
        Assert.Equal(
            [
                HostAgentProtocol.StartedLine(nonce),
                HostAgentProtocol.ResumedLine(nonce, HostRunState.Attached),
                $"{HostAgentProtocol.CommandName}: the run's keeper (pid 4242) ended with no report to read as the run's result, so this connection ends, and the next finds the run gone",
            ],
            Lines(error));
        Assert.False(rig.Journal.Holds(nonce));
    }

    /// <summary>
    /// A keeper that fails as a defect while a relay is attached has the relay say the defect's first line, as an agent asked
    /// to take the run up says it, and end: its journal kept, so a machine that asks again meets the same defect.
    /// </summary>
    [Fact]
    public async Task AKeeperFailingAsADefectWhileRelayed_IsSaidByTheRelay_AndItsJournalKept()
    {
        const string nonce = "n-22";
        using var rig = new Rig();
        rig.Kept(nonce, Held(nonce), new HostRunProcess(Keeper, Processes.Stamp(Keeper), Boot));
        rig.Write(nonce, HostRunJournal.ErrorFile, HostAgentProtocol.StartedLine(nonce));
        rig.Touch(nonce);
        var output = new Relayed(HostAgentProtocol.RelayedLine(nonce));
        var error = new StringWriter();

        rig.Identity.Runs(
            Keeper,
            until: () => rig.Shared(nonce, HostRunJournal.InputFile).Length > 0,
            ended: () => rig.Journal.RecordEnd(nonce, HostRunEnd.Crashed("System.InvalidOperationException: the defect.\n   at Somewhere()")));

        var code = await rig.Held.RelayAsync(Resume(nonce, outputRead: 0, errorRead: 1), new EndingOnce(output.Seen), output, error, Token);

        Assert.Equal(HarnessExit.InternalError, code);
        Assert.Equal([HostAgentProtocol.StartedLine(nonce), HostAgentProtocol.ResumedLine(nonce, HostRunState.Attached)], Lines(output));
        Assert.Equal(
            [
                HostAgentProtocol.StartedLine(nonce),
                HostAgentProtocol.ResumedLine(nonce, HostRunState.Attached),
                FailureLine.For(HostAgentProtocol.KeeperCommandName, "the run's keeper failed as a defect: System.InvalidOperationException: the defect"),
            ],
            Lines(error));
        Assert.True(rig.Journal.Holds(nonce));
    }

    /// <summary>
    /// A keeper that fails as a defect once its run reported, while a relay is attached, has the relay hand on the run's
    /// completion line - read before the defect was recorded or after it alike - and then say the defect, ending as it: never
    /// the report dropped as that of a run whose defect came before it. Red where the line is held back once the defect is
    /// recorded (HostHeldRuns.Reportable).
    /// </summary>
    [Fact]
    public async Task AKeeperFailingAsADefectOnceItsRunReported_WhileRelayed_HandsOnTheReport_ThenSaysTheDefect()
    {
        const string nonce = "n-22r";
        using var rig = new Rig();
        rig.Kept(nonce, Held(nonce), new HostRunProcess(Keeper, Processes.Stamp(Keeper), Boot));
        rig.Write(nonce, HostRunJournal.ErrorFile, HostAgentProtocol.StartedLine(nonce));
        rig.Touch(nonce);
        var output = new Relayed(HostAgentProtocol.RelayedLine(nonce));
        var error = new StringWriter();

        // Its completion line written, then its defect recorded once it stood, before the relay reads either.
        rig.Identity.Runs(
            Keeper,
            until: () => rig.Shared(nonce, HostRunJournal.InputFile).Length > 0,
            ended: () =>
            {
                rig.Write(nonce, HostRunJournal.ErrorFile, HostAgentProtocol.CompletionLine(nonce, HarnessExit.Success));
                rig.Journal.RecordEnd(nonce, HostRunEnd.Crashed("System.InvalidOperationException: the defect.\n   at Somewhere()", afterItsReport: true));
            });

        var code = await rig.Held.RelayAsync(Resume(nonce, outputRead: 0, errorRead: 1), new EndingOnce(output.Seen), output, error, Token);

        Assert.Equal(HarnessExit.InternalError, code);
        Assert.Equal([HostAgentProtocol.StartedLine(nonce), HostAgentProtocol.ResumedLine(nonce, HostRunState.Attached)], Lines(output));
        Assert.Equal(
            [
                HostAgentProtocol.StartedLine(nonce),
                HostAgentProtocol.ResumedLine(nonce, HostRunState.Attached),
                HostAgentProtocol.Framed(HostAgentProtocol.CompletionLine(nonce, HarnessExit.Success)),
                FailureLine.For(HostAgentProtocol.KeeperCommandName, "the run's keeper failed as a defect: System.InvalidOperationException: the defect"),
            ],
            Lines(error));
        Assert.True(rig.Journal.Holds(nonce));
    }

    /// <summary>
    /// A keeper this host stopped while a relay is attached, whose end - recorded abandoned, then its completion line
    /// written - cannot be read, hands that line to nobody, nor is the run read as gone: the relay says the end it cannot
    /// read as the run's defect, with why, and ends, its journal kept.
    /// </summary>
    [Fact]
    public async Task AKeeperEndingWhileRelayed_WhoseEndCannotBeRead_HandsOnNoResult_AndIsItsDefect()
    {
        const string nonce = "n-34";
        using var rig = new Rig(journalFiles: inner => new HeldFromReading(inner, "end.json"));
        rig.Kept(nonce, Held(nonce), new HostRunProcess(Keeper, Processes.Stamp(Keeper), Boot));
        rig.Write(nonce, HostRunJournal.ErrorFile, HostAgentProtocol.StartedLine(nonce));
        rig.Touch(nonce);
        var output = new Relayed(HostAgentProtocol.RelayedLine(nonce));
        var error = new StringWriter();

        rig.Identity.Runs(
            Keeper,
            until: () => rig.Shared(nonce, HostRunJournal.InputFile).Length > 0,
            ended: () =>
            {
                rig.Journal.RecordEnd(nonce, HostRunEnd.Abandonment);
                rig.Write(nonce, HostRunJournal.ErrorFile, HostAgentProtocol.CompletionLine(nonce, HarnessExit.Cancelled));
            });

        var code = await rig.Held.RelayAsync(Resume(nonce, outputRead: 0, errorRead: 1), new EndingOnce(output.Seen), output, error, Token);

        Assert.Equal(HarnessExit.InternalError, code);
        Assert.Equal([HostAgentProtocol.StartedLine(nonce), HostAgentProtocol.ResumedLine(nonce, HostRunState.Attached)], Lines(output));
        Assert.Equal(
            [
                HostAgentProtocol.StartedLine(nonce),
                HostAgentProtocol.ResumedLine(nonce, HostRunState.Attached),
                FailureLine.For(
                    HostAgentProtocol.KeeperCommandName,
                    $"the run's end, as its keeper recorded it, could not be read: {HeldFromReading.Why(rig.Journal.PathOf(nonce, "end.json"))}"),
            ],
            Lines(error));
        Assert.True(rig.Journal.Holds(nonce));
    }

    /// <summary>
    /// A run that wrote its completion line before its host restarted is ended, on the boot after as on its own: its result
    /// relayed from where its machine had read, and never run again.
    /// </summary>
    [Fact]
    public async Task ARunThatReportedBeforeItsHostRestarted_IsEnded_NeverRunAgain()
    {
        const string nonce = "n-23";
        using var rig = new Rig(boot: "boot-2");
        rig.Kept(nonce, Held(nonce), new HostRunProcess(Keeper, Processes.Stamp(Keeper), Boot));
        rig.Write(nonce, HostRunJournal.OutputFile, HostAgentProtocol.StartedLine(nonce), "one", "two");
        rig.Write(nonce, HostRunJournal.ErrorFile, HostAgentProtocol.StartedLine(nonce), HostAgentProtocol.CompletionLine(nonce, 3));
        rig.Touch(nonce);
        var (output, error) = (new StringWriter(), new StringWriter());

        var code = await rig.Held.RelayAsync(Resume(nonce, outputRead: 2, errorRead: 1), Input(HostAgentProtocol.ControlLine(nonce, HostRunControl.Ack)), output, error, Token);

        Assert.Equal(HarnessExit.Success, code);
        Assert.Equal([HostAgentProtocol.StartedLine(nonce), HostAgentProtocol.ResumedLine(nonce, HostRunState.Ended), HostAgentProtocol.Framed("two"), HostAgentProtocol.RelayedLine(nonce)], Lines(output));
        Assert.Equal([HostAgentProtocol.StartedLine(nonce), HostAgentProtocol.ResumedLine(nonce, HostRunState.Ended), HostAgentProtocol.Framed(HostAgentProtocol.CompletionLine(nonce, 3))], Lines(error));
        Assert.Empty(rig.Launcher.Started);
        Assert.False(rig.Journal.Holds(nonce));
    }

    /// <summary>
    /// A request to take up a held run whose first agent still prepares it - its journal begun and that agent recorded, its
    /// keeper not yet started - waits for that agent to start the keeper, and then takes the run up: never answered gone
    /// while the run may yet start, so a leg is never run by two keepers in one copy.
    /// </summary>
    [Fact]
    public async Task ARunTakenUpWhileItsFirstAgentPreparesIt_WaitsForItsKeeper_AndIsAttached()
    {
        const string nonce = "n-24";
        using var rig = new Rig();
        rig.Journal.Begin(nonce, Held(nonce), Preparing(6002), Token);
        rig.Write(nonce, HostRunJournal.ErrorFile, HostAgentProtocol.StartedLine(nonce), HostAgentProtocol.CompletionLine(nonce, HarnessExit.Success));
        rig.Touch(nonce);
        var (output, error) = (new StringWriter(), new StringWriter());
        const string subject = "the agent preparing the run to start its keeper";

        // The keeper the first agent starts records itself once the wait for it is said, that agent relaying it on - or, where
        // the wait never ends at the keeper, that agent ends an hour on the rig's clock later; the keeper ends once the machine
        // is back.
        var from = rig.Clock.GetTimestamp();
        rig.Identity.Runs(Keeper, until: () => rig.Shared(nonce, HostRunJournal.InputFile).Length > 0);
        rig.Identity.Runs(
            6002,
            until: () => (error.ToString().Contains(subject, StringComparison.Ordinal) && rig.Journal.Keeper(nonce) is HostRunRecord<HostRunProcess>.Absent && Started())
                || rig.Clock.GetElapsedTime(from) >= TimeSpan.FromHours(1));

        bool Started()
        {
            rig.Journal.RecordKeeper(nonce, new HostRunProcess(Keeper, Processes.Stamp(Keeper), Boot));
            return false;
        }

        var code = await rig.Held.RelayAsync(Resume(nonce, outputRead: 0, errorRead: 1), Input(HostAgentProtocol.ControlLine(nonce, HostRunControl.Ack)), output, error, Token);

        Assert.Equal(HarnessExit.Success, code);
        Assert.Equal([HostAgentProtocol.StartedLine(nonce), HostAgentProtocol.ResumedLine(nonce, HostRunState.Attached), HostAgentProtocol.RelayedLine(nonce)], Lines(output));
        Assert.Equal(
            [
                HostAgentProtocol.StartedLine(nonce),
                $"{HostAgentProtocol.CommandName}: {new WaitTold(subject, TimeSpan.Zero, "pid 6002", null).Line()}",
                HostAgentProtocol.ResumedLine(nonce, HostRunState.Attached),
                HostAgentProtocol.Framed(HostAgentProtocol.CompletionLine(nonce, HarnessExit.Success)),
            ],
            Lines(error));
        Assert.Empty(rig.Launcher.Started);
        Assert.False(rig.Journal.Holds(nonce));
    }

    /// <summary>
    /// A request to take up a held run whose first agent still prepares it, whose machine stops the run - or leaves - while
    /// it waits for that agent, takes nothing up, and says so; what the machine wrote reaches the run's input all the same -
    /// its stop above all, which the keeper that agent starts reads - and then its away; the run's journal is kept, for that
    /// agent and its keeper; and this agent starts no keeper.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ARunTakenUpWhileItsFirstAgentPreparesIt_WhoseMachineStopsOrLeavesMeanwhile_TakesNothingUp(bool stops)
    {
        var nonce = stops ? "n-31" : "n-32";
        using var rig = new Rig();
        rig.Journal.Begin(nonce, Held(nonce), Preparing(6003), Token);
        rig.Touch(nonce);
        var input = new Withheld();
        var (output, error) = (new StringWriter(), new StringWriter());
        const string subject = "the agent preparing the run to start its keeper";
        var stop = HostAgentProtocol.ControlLine(nonce, HostRunControl.Stop);
        var away = HostAgentProtocol.ControlLine(nonce, HostRunControl.Away);

        // The machine stops the run, or leaves, once the wait for the first agent is said, the wait going on. That agent runs on for as
        // long as the row does: the machine is heard beside the wait, whose looks pass the rig's clock's time.
        rig.Identity.Runs(
            6003,
            until: () =>
            {
                if (error.ToString().Contains(subject, StringComparison.Ordinal))
                {
                    if (stops)
                    {
                        input.Write(stop);
                    }
                    else
                    {
                        input.End();
                    }
                }

                return false;
            });

        var code = await WithinTheBoundAsync(stopped => rig.Held.RelayAsync(Resume(nonce, outputRead: 0, errorRead: 0), input, output, error, stopped));

        Assert.Equal(HarnessExit.Cancelled, code);
        Assert.Equal([HostAgentProtocol.StartedLine(nonce)], Lines(output));
        Assert.Equal(
            [
                HostAgentProtocol.StartedLine(nonce),
                $"{HostAgentProtocol.CommandName}: {new WaitTold(subject, TimeSpan.Zero, "pid 6003", null).Line()}",
                $"{HostAgentProtocol.CommandName}: the machine that asked {(stops ? "stopped the run" : "left")} before it was taken up here, so nothing of it was",
            ],
            Lines(error));
        Assert.Equal(stops ? [stop, away] : [away], rig.Read(nonce, HostRunJournal.InputFile));
        Assert.True(rig.Journal.Holds(nonce));
        Assert.Empty(rig.Launcher.Started);
    }

    /// <summary>
    /// A held run request begins its journal, and records the agent preparing it, before it waits for an earlier run to
    /// stop - the journal held so as the wait is said, whatever order the sweep before it found the runs in; and a stop its
    /// machine writes meanwhile ends that wait at once: no keeper is started, the journal begun is removed, and it is said.
    /// </summary>
    [Fact]
    public async Task AStopWrittenWhileAnEarlierRunStops_StartsNoKeeper()
    {
        const string nonce = "n-25";
        using var rig = new Rig();
        rig.Kept("e-9", Held("e-9"), new HostRunProcess(5009, Processes.Stamp(5009), Boot));
        rig.Touch("e-9");
        HostRunProcess? preparing = null;
        var input = new Withheld();
        var (output, error) = (new StringWriter(), new StringWriter());
        const string subject = "the earlier run of the leg to stop";

        // The machine writes its stop once the wait is said, the wait going on. The earlier run runs on for as long as the row does:
        // the stop is heard beside the wait, whose looks pass the rig's clock's time.
        rig.Identity.Runs(
            5009,
            until: () =>
            {
                if (error.ToString().Contains(subject, StringComparison.Ordinal))
                {
                    preparing ??= Recorded(rig.Journal.Served(nonce))?.Agent;
                    input.Write(HostAgentProtocol.ControlLine(nonce, HostRunControl.Stop));
                }

                return false;
            });

        var code = await WithinTheBoundAsync(stop => rig.Held.RelayAsync(Held(nonce), input, output, error, stop));

        Assert.Equal(HarnessExit.Cancelled, code);
        Assert.Equal(new HostRunProcess(Agent, Processes.Stamp(Agent), Boot), preparing);
        Assert.Equal([HostAgentProtocol.StartedLine(nonce)], Lines(output));
        Assert.Equal(
            [
                HostAgentProtocol.StartedLine(nonce),
                $"{HostAgentProtocol.CommandName}: stops the earlier run of leg 'linux-a' in this copy (pid 5009), held for the machine that asked it, which now begins the leg again",
                $"{HostAgentProtocol.CommandName}: {new WaitTold(subject, TimeSpan.Zero, "pid 5009", null).Line()}",
                $"{HostAgentProtocol.CommandName}: the machine that asked stopped the run before it was started here, so nothing of it was",
            ],
            Lines(error));
        Assert.Empty(rig.Launcher.Started);
        Assert.False(rig.Journal.Holds(nonce));
        Assert.Equal([HostAgentProtocol.ControlLine("e-9", HostRunControl.Stop)], rig.Read("e-9", HostRunJournal.InputFile));
    }

    /// <summary>
    /// A relay whose machine's beat falls silent - its connection never seen to end - takes that machine to have gone, as
    /// an agent serving any request does: it ends, and tells the run its machine is away, so the run's hold counts from
    /// then.
    /// </summary>
    [Fact]
    public async Task ARelayWhoseMachinesBeatFallsSilent_EndsAndTellsTheRunItsMachineIsAway()
    {
        const string nonce = "n-26";
        using var rig = new Rig();
        rig.Kept(nonce, Held(nonce), new HostRunProcess(Keeper, Processes.Stamp(Keeper), Boot));
        rig.Write(nonce, HostRunJournal.ErrorFile, HostAgentProtocol.StartedLine(nonce));
        rig.Touch(nonce);
        var output = new Relayed(HostAgentProtocol.RelayedLine(nonce));
        var error = new StringWriter();

        // Runs on for as long as the row does: the relay's looks pass its clock's time beside the watch of the beat, so an end
        // by that clock may come before the watch was run at all. A relay that never hears the silence is stopped by the bound.
        rig.Identity.Runs(Keeper);
        var code = await WithinTheBoundAsync(stop => rig.Held.RelayAsync(Resume(nonce, outputRead: 0, errorRead: 1, beat: 1), new EndingOnce(output.Seen), output, error, stop));

        Assert.Equal(HarnessExit.Success, code);
        Assert.Equal([HostAgentProtocol.StartedLine(nonce), HostAgentProtocol.ResumedLine(nonce, HostRunState.Attached)], Lines(output));
        Assert.Equal(
            [HostAgentProtocol.ControlLine(nonce, HostRunControl.Back), HostAgentProtocol.ControlLine(nonce, HostRunControl.Away)],
            rig.Read(nonce, HostRunJournal.InputFile));
    }

    /// <summary>
    /// What the machine that asked writes on its input reaches the run's own: its beat and its answers appended to the
    /// run's input, in order, after the line saying it is back - its acknowledgement never, which the relay takes.
    /// </summary>
    [Fact]
    public async Task ABeatAndAnAnswer_ReachTheRunsInput_AndTheAcknowledgementDoesNot()
    {
        const string nonce = "n-27";
        using var rig = new Rig();
        rig.Kept(nonce, Held(nonce), new HostRunProcess(Keeper, Processes.Stamp(Keeper), Boot));
        rig.Write(nonce, HostRunJournal.ErrorFile, HostAgentProtocol.StartedLine(nonce), HostAgentProtocol.CompletionLine(nonce, HarnessExit.Success));
        rig.Touch(nonce);
        var answer = HostAgentProtocol.AnswerLine(nonce, "shards", "3");
        string[]? input = null;

        // Ends once the answer has reached the run's input, and not before: the answer is passed on beside the relay's looks, which pass the rig's clock's time.
        rig.Identity.Runs(
            Keeper,
            until: () => rig.Shared(nonce, HostRunJournal.InputFile).Contains(answer),
            ended: () => input = rig.Shared(nonce, HostRunJournal.InputFile));

        var code = await WithinTheBoundAsync(stop => rig.Held.RelayAsync(
            Resume(nonce, outputRead: 0, errorRead: 1),
            Input(HostAgentProtocol.BeatLine, answer, HostAgentProtocol.ControlLine(nonce, HostRunControl.Ack)),
            new StringWriter(),
            new StringWriter(),
            stop));

        Assert.Equal(HarnessExit.Success, code);
        Assert.Equal([HostAgentProtocol.ControlLine(nonce, HostRunControl.Back), HostAgentProtocol.BeatLine, answer], input!);
    }

    /// <summary>
    /// Runs <paramref name="relay"/>, whose row waits for what another thread of it does while a process it watches runs on: one that
    /// never hears it is stopped by the row's own bound, by no time of the rig's clock, which the relay's looks pass.
    /// </summary>
    /// <param name="relay">The relay, given the stop it ends at.</param>
    private static async Task<int> WithinTheBoundAsync(Func<CancellationToken, Task<int>> relay)
    {
        using var over = CancellationTokenSource.CreateLinkedTokenSource(Token);

        try
        {
            return await relay(over.Token).WaitAsync(TestBound.Hang, Token);
        }
        finally
        {
            await over.CancelAsync();
        }
    }

    /// <summary>
    /// A held run whose keeper this host cannot start is refused, said, with the host unavailable: its journal removed, so
    /// the machine's next try starts it again.
    /// </summary>
    [Fact]
    public async Task AHeldRunWhoseKeeperWillNotStart_IsRefused_AndForgotten()
    {
        const string nonce = "n-28";
        using var rig = new Rig(startRaises: new ProgramStartException("dssharness", "'dssharness' could not be started: The file cannot be accessed by the system."));
        var (output, error) = (new StringWriter(), new StringWriter());

        var code = await rig.Held.RelayAsync(Held(nonce), new Open(), output, error, Token);

        Assert.Equal(HarnessExit.HostUnavailable, code);
        Assert.Equal([HostAgentProtocol.StartedLine(nonce)], Lines(output));
        Assert.Equal(
            [
                HostAgentProtocol.StartedLine(nonce),
                FailureLine.For(HostAgentProtocol.CommandName, "the run's keeper could not be started here: 'dssharness' could not be started: The file cannot be accessed by the system"),
            ],
            Lines(error));
        Assert.False(rig.Journal.Holds(nonce));
    }

    /// <summary>
    /// A held run whose machine leaves before its keeper is started - its input ended as the request was read - starts no
    /// keeper: the journal begun is removed, and it is said, so the machine's next try finds the run gone and starts it.
    /// </summary>
    [Fact]
    public async Task AHeldRunWhoseMachineLeftBeforeItsKeeperStarted_StartsNone()
    {
        const string nonce = "n-29";
        using var rig = new Rig();
        var (output, error) = (new StringWriter(), new StringWriter());

        var code = await rig.Held.RelayAsync(Held(nonce), Input(), output, error, Token);

        Assert.Equal(HarnessExit.Cancelled, code);
        Assert.Equal([HostAgentProtocol.StartedLine(nonce)], Lines(output));
        Assert.Equal(
            [
                HostAgentProtocol.StartedLine(nonce),
                $"{HostAgentProtocol.CommandName}: the machine that asked left before it was started here, so nothing of it was",
            ],
            Lines(error));
        Assert.Empty(rig.Launcher.Started);
        Assert.False(rig.Journal.Holds(nonce));
    }

    /// <summary>
    /// A held run's journal is begun, with this agent recorded as preparing it, before any wait - the sweep's the first - and
    /// the sweep leaves it, the agent preparing it running: so a request to take the run up that comes meanwhile waits for
    /// this agent, and never finds the run gone; and a machine that left before its run was started stops no earlier run:
    /// nothing is written to that run's input, nor said of stopping it.
    /// </summary>
    [Fact]
    public async Task AHeldRunsJournal_IsBegunBeforeTheSweep_AndAMachineThatLeftStopsNoEarlierRun()
    {
        const string nonce = "p-1";
        var listings = new List<(bool Begun, HostRunProcess? Preparing)>();
        Rig rig = null!;
        rig = new Rig(journalFiles: inner => new Listing(inner, () => listings.Add((rig.Journal.Request(nonce) is HostRunRecord<HostAgentRequest>.Read, Recorded(rig.Journal.Served(nonce))?.Agent))));
        using var owned = rig;
        rig.Kept("e-1", Held("e-1"), new HostRunProcess(5001, Processes.Stamp(5001), Boot));
        rig.Touch("e-1");
        rig.Identity.Runs(5001);
        var (output, error) = (new StringWriter(), new StringWriter());

        var code = await rig.Held.RelayAsync(Held(nonce), Input(), output, error, Token);

        // Listed three times - by the sweep, for the journals being begun and then the runs, then as the earlier runs to stop
        // are looked for - and held by this agent every time: begun before the sweep, and left by it.
        (bool, HostRunProcess?) preparing = (true, new HostRunProcess(Agent, Processes.Stamp(Agent), Boot));
        Assert.Equal(HarnessExit.Cancelled, code);
        Assert.Equal([preparing, preparing, preparing], listings);
        Assert.Equal(
            [
                HostAgentProtocol.StartedLine(nonce),
                $"{HostAgentProtocol.CommandName}: the machine that asked left before it was started here, so nothing of it was",
            ],
            Lines(error));
        Assert.Equal(string.Empty, File.ReadAllText(rig.Journal.PathOf("e-1", HostRunJournal.InputFile)));
        Assert.Empty(rig.Launcher.Started);
        Assert.False(rig.Journal.Holds(nonce));
    }

    /// <summary>
    /// A relay that cannot read its run's journal ends its connection there and then, saying why, with the host unavailable:
    /// the run's journal kept and its keeper running, so the machine's next try finds how the run stands.
    /// </summary>
    [Fact]
    public async Task AJournalThatCannotBeReadWhileRelayed_EndsTheConnection_SayingWhy()
    {
        const string nonce = "n-30";
        using var rig = new Rig(journalFiles: inner => new HeldFromReading(inner, HostRunJournal.OutputFile));
        rig.Kept(nonce, Held(nonce), new HostRunProcess(Keeper, Processes.Stamp(Keeper), Boot));
        rig.Write(nonce, HostRunJournal.ErrorFile, HostAgentProtocol.StartedLine(nonce));
        rig.Touch(nonce);
        rig.Identity.Runs(Keeper);
        var (output, error) = (new StringWriter(), new StringWriter());

        var code = await rig.Held.RelayAsync(Resume(nonce, outputRead: 0, errorRead: 1), new Open(), output, error, Token);

        Assert.Equal(HarnessExit.HostUnavailable, code);
        Assert.Equal([HostAgentProtocol.StartedLine(nonce), HostAgentProtocol.ResumedLine(nonce, HostRunState.Attached)], Lines(output));
        Assert.Equal(
            [
                HostAgentProtocol.StartedLine(nonce),
                HostAgentProtocol.ResumedLine(nonce, HostRunState.Attached),
                $"{HostAgentProtocol.CommandName}: the run's journal could not be read here - {HeldFromReading.Why(rig.Journal.PathOf(nonce, HostRunJournal.OutputFile))} "
                    + "- so this connection ends, and the next finds how the run stands",
            ],
            Lines(error));
        Assert.True(rig.Journal.Holds(nonce));
    }

    /// <summary>
    /// A run whose keeper has ended, taken up while its error stream cannot be read, is never answered gone - its report
    /// there unseen, the run started a second time: the connection ends, saying why, with the host unavailable, and its
    /// journal is kept, so the next try, the stream read again, takes it up and relays its end.
    /// </summary>
    [Fact]
    public async Task ARunWhoseErrorStreamCannotBeReadAsItIsTakenUp_EndsTheConnection_TheNextTryRelayingItsEnd()
    {
        const string nonce = "n-40";
        using var rig = new Rig(journalFiles: inner => new HeldFromReading(inner, HostRunJournal.ErrorFile, times: 1));
        rig.Kept(nonce, Held(nonce), new HostRunProcess(Keeper, Processes.Stamp(Keeper), Boot));
        rig.Write(nonce, HostRunJournal.OutputFile, HostAgentProtocol.StartedLine(nonce), "one");
        rig.Write(nonce, HostRunJournal.ErrorFile, HostAgentProtocol.StartedLine(nonce), HostAgentProtocol.CompletionLine(nonce, 3));
        rig.Touch(nonce);
        var (output, error) = (new StringWriter(), new StringWriter());

        var code = await rig.Held.RelayAsync(Resume(nonce, outputRead: 1, errorRead: 1), Input(), output, error, Token);

        Assert.Equal(HarnessExit.HostUnavailable, code);
        Assert.Equal([HostAgentProtocol.StartedLine(nonce)], Lines(output));
        Assert.Equal(
            [
                HostAgentProtocol.StartedLine(nonce),
                $"{HostAgentProtocol.CommandName}: the run's journal could not be read here - {HeldFromReading.Why(rig.Journal.PathOf(nonce, HostRunJournal.ErrorFile))} "
                    + "- so this connection ends, and the next finds how the run stands",
            ],
            Lines(error));
        Assert.True(rig.Journal.Holds(nonce));
        var (again, againError) = (new StringWriter(), new StringWriter());

        var next = await rig.Held.RelayAsync(Resume(nonce, outputRead: 1, errorRead: 1), Input(HostAgentProtocol.ControlLine(nonce, HostRunControl.Ack)), again, againError, Token);

        Assert.Equal(HarnessExit.Success, next);
        Assert.Equal([HostAgentProtocol.StartedLine(nonce), HostAgentProtocol.ResumedLine(nonce, HostRunState.Ended), HostAgentProtocol.Framed("one"), HostAgentProtocol.RelayedLine(nonce)], Lines(again));
        Assert.Equal([HostAgentProtocol.StartedLine(nonce), HostAgentProtocol.ResumedLine(nonce, HostRunState.Ended), HostAgentProtocol.Framed(HostAgentProtocol.CompletionLine(nonce, 3))], Lines(againError));
        Assert.Empty(rig.Launcher.Started);
        Assert.False(rig.Journal.Holds(nonce));
    }

    /// <summary>
    /// A relay whose run's keeper ends while its error stream, relayed so far, then cannot be read as the run is settled is
    /// never answered gone - with no report seen, the run started a second time: the connection ends there and then, saying
    /// why, with the host unavailable, and the journal is kept, so the machine's next try takes the run up.
    /// </summary>
    [Fact]
    public async Task ARunWhoseErrorStreamCannotBeReadAsItsEndedKeeperIsSettled_EndsTheRelay_NeverTheRun()
    {
        const string nonce = "n-41";
        using var rig = new Rig(journalFiles: inner => new HeldFromReading(inner, HostRunJournal.ErrorFile, passing: 1));
        rig.Kept(nonce, Held(nonce), new HostRunProcess(Keeper, Processes.Stamp(Keeper), Boot));
        rig.Write(nonce, HostRunJournal.OutputFile, HostAgentProtocol.StartedLine(nonce), "built half");
        rig.Write(nonce, HostRunJournal.ErrorFile, HostAgentProtocol.StartedLine(nonce));
        rig.Touch(nonce);
        var (output, error) = (new StringWriter(), new StringWriter());

        // Ended once its machine is back: the relay's first read of its error stream passes, and the settling read is held.
        rig.Identity.Runs(Keeper, until: () => rig.Shared(nonce, HostRunJournal.InputFile).Length > 0);

        var code = await rig.Held.RelayAsync(Resume(nonce, outputRead: 1, errorRead: 1), new Open(), output, error, Token);

        Assert.Equal(HarnessExit.HostUnavailable, code);
        Assert.Equal([HostAgentProtocol.StartedLine(nonce), HostAgentProtocol.ResumedLine(nonce, HostRunState.Attached), HostAgentProtocol.Framed("built half")], Lines(output));
        Assert.Equal(
            [
                HostAgentProtocol.StartedLine(nonce),
                HostAgentProtocol.ResumedLine(nonce, HostRunState.Attached),
                $"{HostAgentProtocol.CommandName}: the run's journal could not be read here - {HeldFromReading.Why(rig.Journal.PathOf(nonce, HostRunJournal.ErrorFile))} "
                    + "- so this connection ends, and the next finds how the run stands",
            ],
            Lines(error));
        Assert.True(rig.Journal.Holds(nonce));
    }

    /// <summary>
    /// A run whose keeper went on the boot it began on, before its end, is gone: what its children were recorded under is
    /// swept first - here a record that names nothing, said and left - and its journal removed. On another boot it is gone
    /// after the restart, and nothing is swept: an id recorded before names some other process now.
    /// </summary>
    [Theory]
    [InlineData(Boot, HostRunState.Gone)]
    [InlineData("boot-2", HostRunState.GoneAfterRestart)]
    public async Task ARunWhoseKeeperWent_IsGone_SweptOnTheSameBootAlone(string bootNow, HostRunState found)
    {
        const string nonce = "n-4";
        using var rig = new Rig(boot: bootNow);
        rig.Kept(nonce, Held(nonce), new HostRunProcess(Keeper, Processes.Stamp(Keeper), Boot));
        rig.Write(nonce, HostRunJournal.ErrorFile, HostAgentProtocol.StartedLine(nonce));
        var record = Path.Combine(rig.Journal.DirectoryOf(nonce), OrchestratorLayout.ChildrenDirectoryName, "7" + OrchestratorLayout.ChildExtension);
        Directory.CreateDirectory(Path.GetDirectoryName(record)!);
        File.WriteAllText(record, """{ "session": 0, "started": "1", "program": "p", "owner": { "machine": "m", "processId": 1 } }""");
        rig.Touch(nonce);
        var (output, error) = (new StringWriter(), new StringWriter());

        var code = await rig.Held.RelayAsync(Resume(nonce, outputRead: 0, errorRead: 0), Input(), output, error, Token);

        string[] swept = found == HostRunState.Gone
            ? [$"{HostAgentProtocol.CommandName}: WARN - '{record}' is {ChildSessions.RecordKind}, and does not read as one: its session is 0, and a session is a process's id. "
                + "It was left as it is, and nothing it names was ended."]
            : [];
        Assert.Equal(HarnessExit.Success, code);
        Assert.Equal([HostAgentProtocol.StartedLine(nonce), HostAgentProtocol.ResumedLine(nonce, found)], Lines(output));
        Assert.Equal([HostAgentProtocol.StartedLine(nonce), HostAgentProtocol.ResumedLine(nonce, found)], Lines(error));
        Assert.Equal(swept, Lines(rig.Said));
        Assert.False(rig.Journal.Holds(nonce));
    }

    /// <summary>
    /// A run found gone on the boot its keeper began on is forgotten: what its children were recorded under swept right
    /// before its journal goes, and a record the sweep cannot remove - one whose leader's id another process has been given
    /// since, so nothing is ended on any system - said to go with the journal when the host's agent removes it, never left
    /// for a next command over a run forgotten; and it does go with it. Red where the forgetting sweeps by the plain sweep
    /// of a directory (HostHeldRuns.ForgetAsync, ChildSessions.SweepRemovingAsync).
    /// </summary>
    [Fact]
    public async Task ARecordTheForgettingsSweepCannotRemove_IsSaidToGoWithTheJournal_AndGoesWithIt()
    {
        const string nonce = "n-4r";
        using var rig = new Rig(childFiles: files => new ChildSessionsTests.Unremovable(files));
        rig.Kept(nonce, Held(nonce), new HostRunProcess(Keeper, Processes.Stamp(Keeper), Boot));
        rig.Write(nonce, HostRunJournal.ErrorFile, HostAgentProtocol.StartedLine(nonce));
        var record = Path.Combine(rig.Journal.DirectoryOf(nonce), OrchestratorLayout.ChildrenDirectoryName, Agent.ToString(CultureInfo.InvariantCulture) + OrchestratorLayout.ChildExtension);
        Directory.CreateDirectory(Path.GetDirectoryName(record)!);

        // Its leader's id is this agent's, under a start the agent never had: given to another since its leader ended.
        File.WriteAllText(record, $$"""{ "session": {{Agent}}, "started": "a start", "program": "p", "owner": { "machine": "{{rig.Identity.CurrentMachine}}", "processId": 4343 } }""");
        rig.Touch(nonce);
        var (output, error) = (new StringWriter(), new StringWriter());

        var code = await rig.Held.RelayAsync(Resume(nonce, outputRead: 0, errorRead: 0), Input(), output, error, Token);

        Assert.Equal(HarnessExit.Success, code);
        Assert.Equal([HostAgentProtocol.StartedLine(nonce), HostAgentProtocol.ResumedLine(nonce, HostRunState.Gone)], Lines(output));
        Assert.Equal(
            [
                $"{HostAgentProtocol.CommandName}: WARN - '{record}', {ChildSessions.RecordKind}, could not be removed: {ChildSessionsTests.Unremovable.Why}. "
                    + $"It goes with the journal of the held run '{nonce}' when {HostAgentProtocol.CommandName} removes it.",
            ],
            Lines(rig.Said));
        Assert.False(rig.Journal.Holds(nonce));
        Assert.False(File.Exists(record), $"the record is still at '{record}'");
    }

    /// <summary>
    /// A run whose keeper failed as a defect, settled crashed on the boot its keeper began on, sweeps what its children were
    /// recorded under through the same gate a forgotten run does: a record the sweep cannot remove is said to go with the
    /// journal when the host's agent removes it - the journal kept to be read, which the sweep that forgets the run removes
    /// later - never left for a next command over the run. Red where the crashed run sweeps by the plain sweep of a directory
    /// (HostHeldRuns.EndChildrenAsync, ChildSessions.SweepRemovingAsync).
    /// </summary>
    [Fact]
    public async Task ARecordACrashedRunsSweepCannotRemove_IsSaidToGoWithTheJournal_TheJournalKept()
    {
        const string nonce = "n-6r";
        using var rig = new Rig(childFiles: files => new ChildSessionsTests.Unremovable(files));
        rig.Kept(nonce, Held(nonce), new HostRunProcess(Keeper, Processes.Stamp(Keeper), Boot));
        rig.Journal.RecordEnd(nonce, HostRunEnd.Crashed("System.InvalidOperationException: a defect"));
        var record = Path.Combine(rig.Journal.DirectoryOf(nonce), OrchestratorLayout.ChildrenDirectoryName, Agent.ToString(CultureInfo.InvariantCulture) + OrchestratorLayout.ChildExtension);
        Directory.CreateDirectory(Path.GetDirectoryName(record)!);

        // Its leader's id is this agent's, under a start the agent never had: given to another since its leader ended.
        File.WriteAllText(record, $$"""{ "session": {{Agent}}, "started": "a start", "program": "p", "owner": { "machine": "{{rig.Identity.CurrentMachine}}", "processId": 4343 } }""");
        rig.Touch(nonce);
        var (output, error) = (new StringWriter(), new StringWriter());

        var code = await rig.Held.RelayAsync(Resume(nonce, outputRead: 0, errorRead: 0), Input(), output, error, Token);

        Assert.Equal(HarnessExit.Success, code);
        Assert.Equal([HostAgentProtocol.StartedLine(nonce), HostAgentProtocol.ResumedLine(nonce, HostRunState.Crashed)], Lines(output));
        Assert.Equal(
            [
                $"{HostAgentProtocol.CommandName}: WARN - '{record}', {ChildSessions.RecordKind}, could not be removed: {ChildSessionsTests.Unremovable.Why}. "
                    + $"It goes with the journal of the held run '{nonce}' when {HostAgentProtocol.CommandName} removes it.",
            ],
            Lines(rig.Said));
        Assert.True(rig.Journal.Holds(nonce));
        Assert.True(File.Exists(record), $"the record is gone from '{record}'");
    }

    /// <summary>
    /// An end that says its report stood beside no defect - which no build writes - is read as the abandonment it stands beside,
    /// never as a report left standing: one reading of whether an end leaves the run's report its result
    /// (HostRunEnd.AfterItsReport), which never holds for a run abandoned. Red where the flag is read alone, the completion line
    /// of a run abandoned - answering nobody - then relayed as its result.
    /// </summary>
    [Fact]
    public void AnEndSayingItsReportStoodBesideNoDefect_IsReadAsTheAbandonment()
    {
        const string nonce = "n-6b";
        using var rig = new Rig();
        rig.Kept(nonce, Held(nonce), new HostRunProcess(Keeper, Processes.Stamp(Keeper), Boot));
        rig.Journal.RecordEnd(nonce, HostRunEnd.Abandonment);
        rig.Rewrite(nonce, "end.json", record => record["afterItsReport"] = true);

        Assert.Equal((HostRunEnd.Abandonment, false), (Recorded(rig.Journal.End(nonce)), Recorded(rig.Journal.End(nonce))!.AfterItsReport));
    }

    /// <summary>
    /// A run whose keeper failed as a defect is crashed, and the first line of what the defect said is said: its journal kept
    /// until the sweep, so a machine that asks again - the connection lost before it read this - meets the same defect,
    /// never a run gone to start again. An end another build recorded - a member beside the one this build reads - is read
    /// as any other.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ARunWhoseKeeperFailedAsADefect_IsCrashedAndSaid(bool anotherBuild)
    {
        const string nonce = "n-6";
        using var rig = new Rig();
        rig.Kept(nonce, Held(nonce), new HostRunProcess(Keeper, Processes.Stamp(Keeper), Boot));
        rig.Journal.RecordEnd(nonce, HostRunEnd.Crashed("System.NullReferenceException: Object reference not set to an instance of an object.\n   at Somewhere()"));

        if (anotherBuild)
        {
            rig.Rewrite(nonce, "end.json", record => record["retired"] = true);
        }

        rig.Touch(nonce);
        var (output, error) = (new StringWriter(), new StringWriter());

        var code = await rig.Held.RelayAsync(Resume(nonce, outputRead: 0, errorRead: 0), Input(), output, error, Token);

        Assert.Equal(HarnessExit.Success, code);
        Assert.Equal([HostAgentProtocol.StartedLine(nonce), HostAgentProtocol.ResumedLine(nonce, HostRunState.Crashed)], Lines(output));
        Assert.Equal(
            [
                HostAgentProtocol.StartedLine(nonce),
                FailureLine.For(HostAgentProtocol.KeeperCommandName, "the run's keeper failed as a defect: System.NullReferenceException: Object reference not set to an instance of an object"),
                HostAgentProtocol.ResumedLine(nonce, HostRunState.Crashed),
            ],
            Lines(error));
        Assert.True(rig.Journal.Holds(nonce));
    }

    /// <summary>
    /// A run whose keeper has ended and whose end, as the keeper recorded it, cannot be read is the run's defect, said with
    /// why, its journal kept: never no end - an abandoned run's report, written as it was stopped, handed out as its result -
    /// nor gone, a crashed keeper's run started again into the same defect.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ARunWhoseEndCannotBeRead_IsCrashedAndSaidWhy_NeverItsReportNorGone(bool abandoned)
    {
        const string nonce = "n-31";
        using var rig = new Rig(journalFiles: inner => new HeldFromReading(inner, "end.json"));
        rig.Kept(nonce, Held(nonce), new HostRunProcess(Keeper, Processes.Stamp(Keeper), Boot));
        rig.Write(nonce, HostRunJournal.ErrorFile, HostAgentProtocol.StartedLine(nonce));

        if (abandoned)
        {
            rig.Journal.RecordEnd(nonce, HostRunEnd.Abandonment);
            rig.Write(nonce, HostRunJournal.ErrorFile, HostAgentProtocol.CompletionLine(nonce, HarnessExit.Cancelled));
        }
        else
        {
            rig.Journal.RecordEnd(nonce, HostRunEnd.Crashed("System.NullReferenceException: Object reference not set to an instance of an object."));
        }

        rig.Touch(nonce);
        var (output, error) = (new StringWriter(), new StringWriter());

        var code = await rig.Held.RelayAsync(Resume(nonce, outputRead: 0, errorRead: 0), Input(), output, error, Token);

        Assert.Equal(HarnessExit.Success, code);
        Assert.Equal([HostAgentProtocol.StartedLine(nonce), HostAgentProtocol.ResumedLine(nonce, HostRunState.Crashed)], Lines(output));
        Assert.Equal(
            [
                HostAgentProtocol.StartedLine(nonce),
                FailureLine.For(
                    HostAgentProtocol.KeeperCommandName,
                    $"the run's end, as its keeper recorded it, could not be read: {HeldFromReading.Why(rig.Journal.PathOf(nonce, "end.json"))}"),
                HostAgentProtocol.ResumedLine(nonce, HostRunState.Crashed),
            ],
            Lines(error));
        Assert.True(rig.Journal.Holds(nonce));
    }

    /// <summary>
    /// A run taken up whose keeper still runs, ending, with an end recorded that is its defect - or one that cannot be read -
    /// is never attached to: the keeper is waited for, the wait said, and the run is then its defect, said with what the
    /// defect said or why its end cannot be read, its journal kept - never relayed as running, nor answered gone.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ARunTakenUpWhoseKeeperStillRunsPastAnEndThatIsItsDefect_IsWaitedFor_ThenCrashed(bool unreadable)
    {
        const string nonce = "n-42";
        using var rig = new Rig(journalFiles: inner => unreadable ? new HeldFromReading(inner, "end.json") : inner);
        rig.Kept(nonce, Held(nonce), new HostRunProcess(Keeper, Processes.Stamp(Keeper), Boot));
        rig.Write(nonce, HostRunJournal.ErrorFile, HostAgentProtocol.StartedLine(nonce));
        rig.Journal.RecordEnd(nonce, HostRunEnd.Crashed("System.NullReferenceException: Object reference not set to an instance of an object."));
        rig.Touch(nonce);
        var (output, error) = (new StringWriter(), new StringWriter());
        var subject = unreadable
            ? "the earlier run's keeper, whose recorded end cannot be read, to end"
            : "the earlier run's keeper, which failed as a defect, to end";
        var defect = unreadable
            ? $"the run's end, as its keeper recorded it, could not be read: {HeldFromReading.Why(rig.Journal.PathOf(nonce, "end.json"))}"
            : "the run's keeper failed as a defect: System.NullReferenceException: Object reference not set to an instance of an object";

        // Ends once the agent says anything past its first line: the wait for it - or, were the run attached to, how it was
        // found, so a relay that never waits ends too.
        rig.Identity.Runs(Keeper, until: () => Lines(error).Length > 1);

        var code = await rig.Held.RelayAsync(Resume(nonce, outputRead: 0, errorRead: 0), new Open(), output, error, Token);

        Assert.Equal(HarnessExit.Success, code);
        Assert.Equal([HostAgentProtocol.StartedLine(nonce), HostAgentProtocol.ResumedLine(nonce, HostRunState.Crashed)], Lines(output));
        Assert.Equal(
            [
                HostAgentProtocol.StartedLine(nonce),
                $"{HostAgentProtocol.CommandName}: {new WaitTold(subject, TimeSpan.Zero, "pid 4242", null).Line()}",
                $"{HostAgentProtocol.CommandName}: {new WaitTold(subject, Waits.LooksAgainEvery, "pid 4242", "the holder has ended").Line()}",
                FailureLine.For(HostAgentProtocol.KeeperCommandName, defect),
                HostAgentProtocol.ResumedLine(nonce, HostRunState.Crashed),
            ],
            Lines(error));
        Assert.True(rig.Journal.Holds(nonce));
    }

    /// <summary>
    /// A run whose keeper's record - or, with none, the record of the agent preparing it - cannot be read is never answered
    /// gone, which would start it a second time beside a keeper that may run: the connection ends there and then, saying
    /// why, with the host unavailable, and the journal is kept, so the machine's next try finds how the run stands.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ARunWhoseKeeperCannotBeTold_IsNeverAnsweredGone_TheConnectionEndingSayingWhy(bool preparing)
    {
        const string nonce = "n-32";
        var unread = preparing ? "served.json" : "keeper.json";
        using var rig = new Rig(journalFiles: inner => new HeldFromReading(inner, unread));

        if (preparing)
        {
            rig.Journal.Begin(nonce, Held(nonce), Preparing(5301), Token);
        }
        else
        {
            rig.Kept(nonce, Held(nonce), new HostRunProcess(Keeper, Processes.Stamp(Keeper), Boot));
        }

        rig.Touch(nonce);
        var (output, error) = (new StringWriter(), new StringWriter());

        var code = await rig.Held.RelayAsync(Resume(nonce, outputRead: 0, errorRead: 0), Input(), output, error, Token);

        Assert.Equal(HarnessExit.HostUnavailable, code);
        Assert.Equal([HostAgentProtocol.StartedLine(nonce)], Lines(output));
        Assert.Equal(
            [
                HostAgentProtocol.StartedLine(nonce),
                $"{HostAgentProtocol.CommandName}: the run's journal could not be read here - {HeldFromReading.Why(rig.Journal.PathOf(nonce, unread))} "
                    + "- so this connection ends, and the next finds how the run stands",
            ],
            Lines(error));
        Assert.True(rig.Journal.Holds(nonce));
        Assert.Empty(rig.Launcher.Started);
    }

    /// <summary>
    /// A held run started here whose keeper's record then cannot be read is relayed no further: the connection ends there
    /// and then, saying why, with the host unavailable - never read as a keeper that ended, the run then answered gone and
    /// started a second time - and its journal is kept, its keeper running.
    /// </summary>
    [Fact]
    public async Task AHeldRunWhoseKeeperCannotBeReadOnceStarted_EndsTheConnection_NeverTheRun()
    {
        const string nonce = "n-33";
        using var rig = new Rig(journalFiles: inner => new HeldFromReading(inner, "keeper.json"));
        rig.Identity.Runs(Keeper);
        var (output, error) = (new StringWriter(), new StringWriter());

        var code = await rig.Held.RelayAsync(Held(nonce), new Open(), output, error, Token);

        Assert.Equal(HarnessExit.HostUnavailable, code);
        Assert.Equal([HostAgentProtocol.StartedLine(nonce), HostAgentProtocol.ResumedLine(nonce, HostRunState.Started)], Lines(output));
        Assert.Equal(
            [
                HostAgentProtocol.StartedLine(nonce),
                HostAgentProtocol.ResumedLine(nonce, HostRunState.Started),
                $"{HostAgentProtocol.CommandName}: the run's journal could not be read here - {HeldFromReading.Why(rig.Journal.PathOf(nonce, "keeper.json"))} "
                    + "- so this connection ends, and the next finds how the run stands",
            ],
            Lines(error));
        Assert.Single(rig.Launcher.Started);
        Assert.True(rig.Journal.Holds(nonce));
    }

    /// <summary>
    /// A held run whose keeper has not recorded itself yet is relayed as the keeper its agent started - its process, stamp
    /// and boot as that agent knows them - never taken for a keeper that ended, the run then answered gone: relayed while it
    /// runs, the keeper recording itself meanwhile, and to its end once it has ended.
    /// </summary>
    [Fact]
    public async Task AHeldRunWhoseKeeperHasNotRecordedItself_IsRelayedAsTheKeeperItsAgentStarted()
    {
        const string nonce = "q-1";
        Rig rig = null!;
        rig = new Rig(onStart: _ => rig.Write(nonce, HostRunJournal.OutputFile, HostAgentProtocol.StartedLine(nonce)), keeperRecords: false);
        using var owned = rig;
        var (output, error) = (new StringWriter(), new StringWriter());
        var recorded = false;

        // The keeper records itself once its first line was relayed, and ends at the next look, its run reported.
        rig.Identity.Runs(
            Keeper,
            until: () =>
            {
                if (recorded)
                {
                    rig.Write(nonce, HostRunJournal.ErrorFile, HostAgentProtocol.CompletionLine(nonce, HarnessExit.Success));
                    return true;
                }

                if (Lines(output).Contains(HostAgentProtocol.Framed(HostAgentProtocol.StartedLine(nonce))))
                {
                    rig.Journal.RecordKeeper(nonce, new HostRunProcess(Keeper, Processes.Stamp(Keeper), Boot));
                    recorded = true;
                }

                return false;
            });

        var code = await rig.Held.RelayAsync(Held(nonce), Input(HostAgentProtocol.ControlLine(nonce, HostRunControl.Ack)), output, error, Token);

        Assert.Equal(HarnessExit.Success, code);
        Assert.Equal(
            [HostAgentProtocol.StartedLine(nonce), HostAgentProtocol.ResumedLine(nonce, HostRunState.Started), HostAgentProtocol.Framed(HostAgentProtocol.StartedLine(nonce)), HostAgentProtocol.RelayedLine(nonce)],
            Lines(output));
        Assert.Equal(
            [HostAgentProtocol.StartedLine(nonce), HostAgentProtocol.ResumedLine(nonce, HostRunState.Started), HostAgentProtocol.Framed(HostAgentProtocol.CompletionLine(nonce, HarnessExit.Success))],
            Lines(error));
        Assert.False(rig.Journal.Holds(nonce));
    }

    /// <summary>
    /// An agent whose machine left before the keeper it started recorded itself ends at once, waiting for nothing: its own
    /// record, kept for as long as the journal is, names the keeper it started - written once that keeper's process was - so
    /// a request to take the run up that comes before the keeper records itself finds that keeper, never a run gone while
    /// its keeper starts, and takes the run up.
    /// </summary>
    [Fact]
    public async Task AnAgentWhoseMachineLeftBeforeItsKeeperRecordedItself_EndsAtOnce_ItsRecordNamingTheKeeper()
    {
        const string nonce = "q-2";
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var rig = new Rig(onStart: _ => started.TrySetResult(), keeperRecords: false);
        var (output, error) = (new StringWriter(), new StringWriter());
        rig.Identity.Runs(Keeper);
        var keeper = new HostRunProcess(Keeper, Processes.Stamp(Keeper), Boot);

        var code = await rig.Held.RelayAsync(Held(nonce), new EndingOnce(started.Task), output, error, Token);

        Assert.Equal(HarnessExit.Success, code);
        Assert.Equal([HostAgentProtocol.StartedLine(nonce), HostAgentProtocol.ResumedLine(nonce, HostRunState.Started)], Lines(output));
        Assert.Equal([HostAgentProtocol.StartedLine(nonce), HostAgentProtocol.ResumedLine(nonce, HostRunState.Started)], Lines(error));
        Assert.IsType<HostRunRecord<HostRunProcess>.Absent>(rig.Journal.Keeper(nonce));
        Assert.Equal(
            new HostRunServed(new HostRunProcess(Agent, Processes.Stamp(Agent), Boot), new HostRunRecord<HostRunKeeperStart>.Read(new HostRunKeeperStart(keeper))),
            Recorded(rig.Journal.Served(nonce)));
        Assert.Equal([HostAgentProtocol.ControlLine(nonce, HostRunControl.Away)], rig.Read(nonce, HostRunJournal.InputFile));

        var (resumedOutput, resumedError) = (new StringWriter(), new StringWriter());

        var resumed = await rig.Held.RelayAsync(Resume(nonce, outputRead: 0, errorRead: 0), Input(), resumedOutput, resumedError, Token);

        Assert.Equal(HarnessExit.Success, resumed);
        Assert.Equal([HostAgentProtocol.StartedLine(nonce), HostAgentProtocol.ResumedLine(nonce, HostRunState.Attached)], Lines(resumedOutput));
        Assert.Equal([HostAgentProtocol.StartedLine(nonce), HostAgentProtocol.ResumedLine(nonce, HostRunState.Attached)], Lines(resumedError));
        Assert.Single(rig.Launcher.Started);
    }

    /// <summary>
    /// A held run whose keeper ended before it recorded itself - the keeper its agent started, as that agent recorded it - is
    /// settled as any run whose keeper no longer runs: the defect its keeper recorded as it ended is read and said, the run
    /// its keeper's defect, never answered gone and started again - its journal kept, so a machine that asks again meets the
    /// same defect.
    /// </summary>
    [Fact]
    public async Task ARunWhoseKeeperEndedBeforeItRecordedItself_IsSettledByWhatItRecorded_NeverGone()
    {
        const string nonce = "q-3";
        using var rig = new Rig();
        rig.Journal.Begin(nonce, Held(nonce), Preparing(6007), Token);
        rig.Journal.RecordStart(nonce, Preparing(6007), new HostRunProcess(6008, Processes.Stamp(6008), Boot));
        new HostRunRecorder(rig.Journal, nonce).Crash("the keeper's session could not be begun\n   at Somewhere()");
        rig.Touch(nonce);
        var (output, error) = (new StringWriter(), new StringWriter());

        var code = await rig.Held.RelayAsync(Resume(nonce, outputRead: 0, errorRead: 0), new Open(), output, error, Token);

        Assert.Equal(HarnessExit.Success, code);
        Assert.Equal([HostAgentProtocol.StartedLine(nonce), HostAgentProtocol.ResumedLine(nonce, HostRunState.Crashed)], Lines(output));
        Assert.Equal(
            [
                HostAgentProtocol.StartedLine(nonce),
                FailureLine.For(HostAgentProtocol.KeeperCommandName, "the run's keeper failed as a defect: the keeper's session could not be begun"),
                HostAgentProtocol.ResumedLine(nonce, HostRunState.Crashed),
            ],
            Lines(error));
        Assert.True(rig.Journal.Holds(nonce));
        Assert.Empty(rig.Launcher.Started);
    }

    /// <summary>
    /// A held run whose agent ended as it prepared it, no keeper recorded in that agent's record, is settled once the wait
    /// for that agent ends as any run whose keeper no longer runs, by what its journal holds of how it ended: the defect
    /// recorded there is said, the run its keeper's defect - never answered gone and started again, and its journal kept.
    /// </summary>
    [Fact]
    public async Task ARunWhoseAgentEndedWithNoKeeperRecorded_IsSettledByWhatItsJournalHolds_NeverGone()
    {
        const string nonce = "q-3b";
        using var rig = new Rig();
        rig.Journal.Begin(nonce, Held(nonce), Preparing(6009), Token);
        new HostRunRecorder(rig.Journal, nonce).Crash("the keeper's session could not be begun\n   at Somewhere()");
        rig.Touch(nonce);
        var (output, error) = (new StringWriter(), new StringWriter());
        const string subject = "the agent preparing the run to start its keeper";

        // Ends once the wait for it has been said: the sweep before it meets an agent that runs, and keeps its journal.
        rig.Identity.Runs(6009, until: () => error.ToString().Contains(subject, StringComparison.Ordinal));

        var code = await rig.Held.RelayAsync(Resume(nonce, outputRead: 0, errorRead: 0), new Open(), output, error, Token);

        Assert.Equal(HarnessExit.Success, code);
        Assert.Equal([HostAgentProtocol.StartedLine(nonce), HostAgentProtocol.ResumedLine(nonce, HostRunState.Crashed)], Lines(output));
        Assert.Equal(
            [
                HostAgentProtocol.StartedLine(nonce),
                $"{HostAgentProtocol.CommandName}: {new WaitTold(subject, TimeSpan.Zero, "pid 6009", null).Line()}",
                $"{HostAgentProtocol.CommandName}: {new WaitTold(subject, Waits.LooksAgainEvery, "pid 6009", "the holder has ended").Line()}",
                FailureLine.For(HostAgentProtocol.KeeperCommandName, "the run's keeper failed as a defect: the keeper's session could not be begun"),
                HostAgentProtocol.ResumedLine(nonce, HostRunState.Crashed),
            ],
            Lines(error));
        Assert.True(rig.Journal.Holds(nonce));
        Assert.Empty(rig.Launcher.Started);
    }

    /// <summary>
    /// A held run whose keeper this agent started and that ended with no report - unable to take its run up, its journal
    /// refusing it - is said ended with how it ended, as this agent read it off the keeper's own standard error: its exit
    /// code and the last line it said, so the try the machine makes is recorded with why the host lost the run; the run is
    /// gone, its journal removed, for the next try to start it again. A keeper this agent did not start is said ended alone
    /// (<see cref="AKeeperEndingWithNoReport_EndsTheConnectionRelayingIt_AndTheRunIsGone"/>).
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AKeeperThisAgentStartedThatEndedWithNoReport_IsSaidWithHowItEnded(bool said)
    {
        var nonce = said ? "q-9" : "q-9b";
        var last = $"dssharness: ERROR - the held run '{nonce}' could not be taken up here - its journal could not take its keeper: There is not enough space on the disk - so it is not run, and the next try finds it gone";
        using var rig = new Rig(keeperRecords: false, keeperEnds: new DetachedEnd(HarnessExit.HostUnavailable, said ? last : null));
        var (output, error) = (new StringWriter(), new StringWriter());

        var code = await rig.Held.RelayAsync(Held(nonce), new Open(), output, error, Token);

        Assert.Equal(HarnessExit.HostUnavailable, code);
        Assert.Equal([HostAgentProtocol.StartedLine(nonce), HostAgentProtocol.ResumedLine(nonce, HostRunState.Started)], Lines(output));
        Assert.Equal(
            [
                HostAgentProtocol.StartedLine(nonce),
                HostAgentProtocol.ResumedLine(nonce, HostRunState.Started),
                $"{HostAgentProtocol.CommandName}: the run's keeper (pid 4242) ended (exit {HarnessExit.HostUnavailable}), having said {(said ? $"last '{last}'" : "nothing")}, with no report to read as the run's result, so this connection ends, and the next finds the run gone",
            ],
            Lines(error));
        Assert.False(rig.Journal.Holds(nonce));
        Assert.Equal(1, rig.Launcher.LetGo);
    }

    /// <summary>
    /// A run taken up whose keeper is starting - the agent that started it killed before it recorded the keeper's process,
    /// and the keeper not recorded by itself yet - is never answered gone, which would start it a second time beside a keeper
    /// that may run, nor waited on: the connection ends there and then as the host's file failure, saying why, and its
    /// journal is kept. Once the keeper has recorded itself, the machine's next try finds it, and takes the run up.
    /// </summary>
    [Fact]
    public async Task ARunTakenUpWhoseKeeperIsStarting_IsUntold_ThenTakenUpOnceTheKeeperHasRecordedItself()
    {
        const string nonce = "q-6";
        using var rig = new Rig();
        rig.Journal.Begin(nonce, Held(nonce), Preparing(6302), Token);
        rig.Journal.RecordStart(nonce, Preparing(6302), keeper: null);
        rig.Touch(nonce);
        var (output, error) = (new StringWriter(), new StringWriter());

        var untold = await rig.Held.RelayAsync(Resume(nonce, outputRead: 0, errorRead: 0), new Open(), output, error, Token);

        Assert.Equal(HarnessExit.HostUnavailable, untold);
        Assert.Equal([HostAgentProtocol.StartedLine(nonce)], Lines(output));
        Assert.Equal(
            [
                HostAgentProtocol.StartedLine(nonce),
                $"{HostAgentProtocol.CommandName}: the run's keeper may be starting here, and has not recorded itself yet, so how the run stands cannot be "
                    + "told - this connection ends, and the next finds how the run stands",
            ],
            Lines(error));
        Assert.True(rig.Journal.Holds(nonce));
        Assert.Empty(rig.Read(nonce, HostRunJournal.InputFile));

        rig.Journal.RecordKeeper(nonce, new HostRunProcess(Keeper, Processes.Stamp(Keeper), Boot));
        rig.Identity.Runs(Keeper);
        var (again, againError) = (new StringWriter(), new StringWriter());

        var taken = await rig.Held.RelayAsync(Resume(nonce, outputRead: 0, errorRead: 0), Input(), again, againError, Token);

        Assert.Equal(HarnessExit.Success, taken);
        Assert.Equal([HostAgentProtocol.StartedLine(nonce), HostAgentProtocol.ResumedLine(nonce, HostRunState.Attached)], Lines(again));
        Assert.Equal(
            [HostAgentProtocol.ControlLine(nonce, HostRunControl.Back), HostAgentProtocol.ControlLine(nonce, HostRunControl.Away)],
            rig.Read(nonce, HostRunJournal.InputFile));
        Assert.Empty(rig.Launcher.Started);
    }

    /// <summary>
    /// A leg started again beside an earlier held run of it in the same copy whose keeper may be starting - the dispatcher
    /// that asked that run killed as the agent relaying it started its keeper, that agent ending before it recorded the
    /// keeper's process; or that agent preparing the run still, about to start one - is not started while no keeper of it
    /// has recorded itself: whether it runs cannot be told, so the connection ends as the host's file failure, naming the
    /// earlier run and where its journal is, nothing stopped and the new run's journal removed - never a wait on the agent
    /// that started it. Once the keeper has recorded itself, the machine's next try finds it, stops it, and starts.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ALegStartedBesideAnEarlierRunWhoseKeeperIsStarting_IsRefused_ThenStopsItOnceItHasRecordedItself(bool starting)
    {
        var nonce = starting ? "q-5" : "q-5b";
        Rig rig = null!;
        rig = new Rig(onStart: _ => rig.Write(nonce, HostRunJournal.ErrorFile, HostAgentProtocol.CompletionLine(nonce, HarnessExit.Success)));
        using var owned = rig;
        rig.Journal.Begin("e-1", Held("e-1"), Preparing(6301), Token);

        if (starting)
        {
            rig.Journal.RecordStart("e-1", Preparing(6301), keeper: null);
        }
        else
        {
            rig.Identity.Runs(6301);
        }

        rig.Touch("e-1");

        // The machine's input ends once a run's end is relayed to it: a relay that started this run beside the earlier one,
        // its keeper ending at once, would end there, never wait for an acknowledgement.
        var (output, error) = (new Relayed(HostAgentProtocol.RelayedLine(nonce)), new StringWriter());

        var refused = await rig.Held.RelayAsync(Held(nonce), new EndingOnce(output.Seen), output, error, Token);

        Assert.Equal(HarnessExit.HostUnavailable, refused);
        Assert.Equal([HostAgentProtocol.StartedLine(nonce)], Lines(output));
        Assert.Equal(
            [
                HostAgentProtocol.StartedLine(nonce),
                $"{HostAgentProtocol.CommandName}: whether the earlier run 'e-1' held here must stop before this one starts cannot be told - its keeper may be "
                    + "starting, and has not recorded itself yet - so this run is not started beside it, and the next try asks again; its journal, "
                    + $"'{rig.Journal.DirectoryOf("e-1")}', may be removed once nothing of that run runs",
            ],
            Lines(error));
        Assert.Empty(rig.Launcher.Started);
        Assert.False(rig.Journal.Holds(nonce));
        Assert.Empty(rig.Read("e-1", HostRunJournal.InputFile));

        // The keeper records itself, and ends once its stop is written.
        rig.Journal.RecordKeeper("e-1", new HostRunProcess(5301, Processes.Stamp(5301), Boot));
        rig.Identity.Runs(5301, until: () => rig.Shared("e-1", HostRunJournal.InputFile).Length > 0);
        var (again, againError) = (new StringWriter(), new StringWriter());

        var started = await rig.Held.RelayAsync(Held(nonce), Input(HostAgentProtocol.ControlLine(nonce, HostRunControl.Ack)), again, againError, Token);

        Assert.Equal(HarnessExit.Success, started);
        Assert.Equal(
            [
                HostAgentProtocol.StartedLine(nonce),
                $"{HostAgentProtocol.CommandName}: stops the earlier run of leg 'linux-a' in this copy (pid 5301), held for the machine that asked it, which now begins the leg again",
                HostAgentProtocol.ResumedLine(nonce, HostRunState.Started),
                HostAgentProtocol.Framed(HostAgentProtocol.CompletionLine(nonce, HarnessExit.Success)),
            ],
            Lines(againError));
        Assert.False(rig.Journal.Holds("e-1"));
        Assert.Single(rig.Launcher.Started);
    }

    /// <summary>
    /// The agent starting a held run's keeper records that it starts one before the keeper's process is started, and the
    /// keeper it started once it is: where the first cannot be written - the disk full - no keeper is started, the run's
    /// journal is removed, and the connection ends as the host's file failure, tried again; where the second cannot, the
    /// keeper runs - it records itself as it takes the run up - so the journal is kept, its record saying a keeper starts,
    /// and the connection ends as the host's file failure too, naming the keeper: never a run forgotten, nor started again,
    /// while its keeper may run it.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AKeeperWhoseStartCannotBeRecorded_EndsTheConnection_KeepingTheJournalWhereItRuns(bool started)
    {
        const string nonce = "q-8";
        using var rig = new Rig(journalFiles: inner => new RefusingWrites(inner, "served.json", times: 1, passing: started ? 2 : 1));

        // The keeper started ends as soon as it is looked at, having said nothing, as the launcher reads its end: an agent
        // that went on to relay it, its start recorded, would find it ended and end the connection, never wait on it.
        rig.Identity.Runs(Keeper, until: static () => true);
        var (output, error) = (new StringWriter(), new StringWriter());

        var code = await rig.Held.RelayAsync(Held(nonce), new Open(), output, error, Token);

        Assert.Equal(HarnessExit.HostUnavailable, code);
        Assert.Equal([HostAgentProtocol.StartedLine(nonce)], Lines(output));
        Assert.Equal(
            [
                HostAgentProtocol.StartedLine(nonce),
                started
                    ? $"{HostAgentProtocol.CommandName}: the run's keeper (pid {Keeper}) was started here, and could not be recorded as such - There is not "
                        + "enough space on the disk - so this connection ends, and the next finds how the run stands"
                    : $"{HostAgentProtocol.CommandName}: the run's keeper could not be recorded as starting here - There is not enough space on the disk - so "
                        + "it is not started, and the next try asks again",
            ],
            Lines(error));
        Assert.Equal(started ? 1 : 0, rig.Launcher.Started.Count);
        Assert.Equal(started, rig.Journal.Holds(nonce));

        if (started)
        {
            Assert.Equal(new HostRunRecord<HostRunKeeperStart>.Read(new HostRunKeeperStart(null)), Recorded(rig.Journal.Served(nonce))?.Keeper);
        }
    }

    /// <summary>
    /// A keeper whose run's journal was removed before it took the run up - the run forgotten meanwhile - finds it gone and
    /// runs nothing: its record is written into the journal as it stands, never making it again, so the keeper ends as the
    /// host's file failure, never its defect, and nothing of the run is left under its name.
    /// </summary>
    [Fact]
    public async Task AKeeperWhoseJournalWentBeforeItTookItsRunUp_RunsNothing_NeverMakingTheJournalAgain()
    {
        const string nonce = "q-7";
        Rig rig = null!;
        rig = new Rig(journalFiles: inner => new Writing(inner, path =>
        {
            if (string.Equals(Path.GetFileName(path), "keeper.json", StringComparison.Ordinal))
            {
                rig.Journal.Remove(nonce);
            }
        }));
        using var owned = rig;
        _ = Kept(rig, nonce, beat: 0);
        var script = Script.Still(rig, nonce);

        var thrown = await Assert.ThrowsAsync<HarnessException>(
            () => rig.Service(script.Patience).KeepAsync(nonce, (_, _) => { }, NeverRun, script.Signal.Token));

        Assert.Equal(HarnessExit.HostUnavailable, thrown.ExitCode);
        Assert.StartsWith($"the held run '{nonce}' could not be taken up here - its journal could not take its keeper: ", thrown.Message, StringComparison.Ordinal);
        Assert.EndsWith(" - so it is not run, and the next try finds it gone", thrown.Message, StringComparison.Ordinal);
        Assert.False(rig.Journal.Holds(nonce));
        Assert.Empty(rig.Journal.Nonces());
    }

    /// <summary>
    /// A run taken up while its keeper runs whose input cannot take the machine's back - the disk full - is never relayed as
    /// taken up while its keeper may count its machine away: the connection ends there and then, saying why, with the host
    /// unavailable, and the run's journal is kept, so the next try finds how the run stands.
    /// </summary>
    [Fact]
    public async Task ARunTakenUpWhoseInputCannotTakeItsMachinesBack_EndsTheConnection_SayingWhy()
    {
        const string nonce = "q-4";
        using var rig = new Rig(journalFiles: inner => new RefusingAppends(inner, HostRunJournal.InputFile, of: nonce, passing: 0));
        rig.Kept(nonce, Held(nonce), new HostRunProcess(Keeper, Processes.Stamp(Keeper), Boot));
        rig.Identity.Runs(Keeper);
        var (output, error) = (new StringWriter(), new StringWriter());

        var code = await rig.Held.RelayAsync(Resume(nonce, outputRead: 0, errorRead: 0), new Open(), output, error, Token);

        Assert.Equal(HarnessExit.HostUnavailable, code);
        Assert.Equal([HostAgentProtocol.StartedLine(nonce)], Lines(output));
        Assert.Equal(
            [
                HostAgentProtocol.StartedLine(nonce),
                $"{HostAgentProtocol.CommandName}: the run's input could not be written here - There is not enough space on the disk - so this connection ends, and "
                    + "the next finds how the run stands",
            ],
            Lines(error));
        Assert.True(rig.Journal.Holds(nonce));
    }

    /// <summary>
    /// A leg started again beside an earlier held run of it in the same copy whose keeper's record or whose request cannot be
    /// read is not started: whether that run - its keeper running - must stop first cannot be told, and it is never taken
    /// for one that is not there. The connection ends there and then, naming the earlier run, why, and where its journal is,
    /// which may be removed once nothing of that run runs, with the host unavailable; nothing is stopped - an earlier run
    /// told one to stop, listed first, neither, each decided before any is stopped - each earlier run kept as it was, and the
    /// new run's journal removed, so the machine's next try asks again.
    /// </summary>
    [Theory]
    [InlineData("keeper.json", "its keeper's record")]
    [InlineData("request.json", "its request")]
    public async Task ALegStartedBesideAnEarlierRunWhoseRecordCannotBeRead_IsNotStarted_TheConnectionEndingNamingIt(string unread, string record)
    {
        const string nonce = "n-37";
        using var rig = new Rig(journalFiles: inner => new HeldFromReading(new InOrder(inner, reversed: false), unread, of: "e-1"));
        rig.Kept("e-0", Held("e-0"), new HostRunProcess(5000, Processes.Stamp(5000), Boot));
        rig.Kept("e-1", Held("e-1"), new HostRunProcess(5001, Processes.Stamp(5001), Boot));
        rig.Touch("e-0");
        rig.Touch("e-1");
        var (output, error) = (new StringWriter(), new StringWriter());

        // Never waited for without end: each ends once anything names it.
        rig.Identity.Runs(5000, until: () => error.ToString().Contains("pid 5000", StringComparison.Ordinal));
        rig.Identity.Runs(5001, until: () => error.ToString().Contains("pid 5001", StringComparison.Ordinal));

        var code = await rig.Held.RelayAsync(Held(nonce), new Open(), output, error, Token);

        Assert.Equal(HarnessExit.HostUnavailable, code);
        Assert.Equal([HostAgentProtocol.StartedLine(nonce)], Lines(output));
        Assert.Equal(
            [
                HostAgentProtocol.StartedLine(nonce),
                $"{HostAgentProtocol.CommandName}: whether the earlier run 'e-1' held here must stop before this one starts cannot be told - {record} "
                    + $"could not be read: {HeldFromReading.Why(rig.Journal.PathOf("e-1", unread))} - so this run is not started beside it, and the next "
                    + $"try asks again; its journal, '{rig.Journal.DirectoryOf("e-1")}', may be removed once nothing of that run runs",
            ],
            Lines(error));
        Assert.Empty(rig.Launcher.Started);
        Assert.False(rig.Journal.Holds(nonce));

        foreach (var earlier in (string[])["e-0", "e-1"])
        {
            Assert.True(rig.Journal.Holds(earlier));
            Assert.Equal(string.Empty, File.ReadAllText(rig.Journal.PathOf(earlier, HostRunJournal.InputFile)));
        }
    }

    /// <summary>
    /// An earlier held run one of whose records cannot be read is still told for what it is where the other record tells it
    /// is none to stop - a run of another leg, or one whose keeper has ended - and the new run starts beside it: only where
    /// the answer turns on a record that cannot be read is nothing answered.
    /// </summary>
    [Theory]
    [InlineData("keeper.json", "linux-b")]
    [InlineData("request.json", "linux-a")]
    public async Task ALegStartedBesideAnEarlierRunToldNoneToStop_ByTheRecordThatCanBeRead_Starts(string unread, string leg)
    {
        const string nonce = "n-38";
        Rig rig = null!;
        rig = new Rig(
            onStart: _ => rig.Write(nonce, HostRunJournal.ErrorFile, HostAgentProtocol.CompletionLine(nonce, HarnessExit.Success)),
            journalFiles: inner => new HeldFromReading(inner, unread, of: "e-1"));
        using var owned = rig;

        // Its keeper, never said to run, has ended.
        rig.Kept("e-1", Held("e-1", leg: leg), new HostRunProcess(5001, Processes.Stamp(5001), Boot));
        rig.Touch("e-1");
        var (output, error) = (new StringWriter(), new StringWriter());

        var code = await rig.Held.RelayAsync(Held(nonce), Input(HostAgentProtocol.ControlLine(nonce, HostRunControl.Ack)), output, error, Token);

        Assert.Equal(HarnessExit.Success, code);
        Assert.Equal(
            [HostAgentProtocol.StartedLine(nonce), HostAgentProtocol.ResumedLine(nonce, HostRunState.Started), HostAgentProtocol.RelayedLine(nonce)],
            Lines(output));
        Assert.Equal(
            [
                HostAgentProtocol.StartedLine(nonce),
                HostAgentProtocol.ResumedLine(nonce, HostRunState.Started),
                HostAgentProtocol.Framed(HostAgentProtocol.CompletionLine(nonce, HarnessExit.Success)),
            ],
            Lines(error));
        Assert.Single(rig.Launcher.Started);
        Assert.True(rig.Journal.Holds("e-1"));
    }

    /// <summary>
    /// An earlier held run of the leg in the same copy whose request, or keeper's record, another build wrote - a member
    /// beside those this build reads, so neither is read whole - is judged as any other, each field that decides it read
    /// alone: stopped, and said, before the new run starts, never a refusal of the new run.
    /// </summary>
    [Theory]
    [InlineData("request.json")]
    [InlineData("keeper.json")]
    public async Task ALegStartedBesideAnEarlierRunOfItAnotherBuildRecorded_StopsItAsAnyOther(string written)
    {
        const string nonce = "n-60";
        Rig rig = null!;
        rig = new Rig(onStart: _ => rig.Write(nonce, HostRunJournal.ErrorFile, HostAgentProtocol.CompletionLine(nonce, HarnessExit.Success)));
        using var owned = rig;
        rig.Kept("e-1", Held("e-1"), new HostRunProcess(5001, Processes.Stamp(5001), Boot));
        rig.Rewrite("e-1", written, record => record["retired"] = true);
        rig.Touch("e-1");
        string? stopped = null;
        var (output, error) = (new StringWriter(), new StringWriter());
        const string subject = "the earlier run of the leg to stop";

        // Ends once the wait for it has been said.
        rig.Identity.Runs(
            5001,
            until: () => error.ToString().Contains(subject, StringComparison.Ordinal),
            ended: () => stopped = File.ReadAllText(rig.Journal.PathOf("e-1", HostRunJournal.InputFile)));

        var code = await rig.Held.RelayAsync(Held(nonce), Input(HostAgentProtocol.ControlLine(nonce, HostRunControl.Ack)), output, error, Token);

        Assert.Equal(HarnessExit.Success, code);
        Assert.Equal(HostAgentProtocol.ControlLine("e-1", HostRunControl.Stop) + "\n", stopped);
        Assert.Equal(
            [
                HostAgentProtocol.StartedLine(nonce),
                $"{HostAgentProtocol.CommandName}: stops the earlier run of leg 'linux-a' in this copy (pid 5001), held for the machine that asked it, which now begins the leg again",
                $"{HostAgentProtocol.CommandName}: {new WaitTold(subject, TimeSpan.Zero, "pid 5001", null).Line()}",
                $"{HostAgentProtocol.CommandName}: {new WaitTold(subject, Waits.LooksAgainEvery, "pid 5001", "the holder has ended").Line()}",
                HostAgentProtocol.ResumedLine(nonce, HostRunState.Started),
                HostAgentProtocol.Framed(HostAgentProtocol.CompletionLine(nonce, HarnessExit.Success)),
            ],
            Lines(error));
        Assert.Single(rig.Launcher.Started);
        Assert.False(rig.Journal.Holds("e-1"));
    }

    /// <summary>
    /// An earlier held run whose request holds a field that cannot be read even alone - its copy written as a number, its
    /// arguments as an object - or a member this build does not read, is still told none to stop where another field tells
    /// it is of another leg or another copy, and the new run starts beside it, the earlier run left running: a field that
    /// cannot be read refuses only the runs it may concern.
    /// </summary>
    [Theory]
    [InlineData("retired", "true", "linux-b", Copy)]
    [InlineData("directory", "5", "linux-b", Copy)]
    [InlineData("arguments", "{\"legs\":\"linux-a\"}", "linux-a", "/copies/other")]
    public async Task ALegStartedBesideAnEarlierRunWhoseRequestFieldCannotBeRead_StartsWhereAnotherFieldToldItNone(
        string member,
        string written,
        string leg,
        string directory)
    {
        const string nonce = "n-61";
        Rig rig = null!;
        rig = new Rig(onStart: _ => rig.Write(nonce, HostRunJournal.ErrorFile, HostAgentProtocol.CompletionLine(nonce, HarnessExit.Success)));
        using var owned = rig;
        rig.Kept("e-1", Held("e-1", leg: leg, directory: directory), new HostRunProcess(5001, Processes.Stamp(5001), Boot));
        rig.Rewrite("e-1", "request.json", record => record[member] = JsonDepth.ParseNode(written));
        rig.Touch("e-1");
        var (output, error) = (new StringWriter(), new StringWriter());

        // Never waited for without end: it ends once anything names it.
        rig.Identity.Runs(5001, until: () => error.ToString().Contains("pid 5001", StringComparison.Ordinal));

        var code = await rig.Held.RelayAsync(Held(nonce), Input(HostAgentProtocol.ControlLine(nonce, HostRunControl.Ack)), output, error, Token);

        Assert.Equal(HarnessExit.Success, code);
        Assert.Equal(
            [
                HostAgentProtocol.StartedLine(nonce),
                HostAgentProtocol.ResumedLine(nonce, HostRunState.Started),
                HostAgentProtocol.Framed(HostAgentProtocol.CompletionLine(nonce, HarnessExit.Success)),
            ],
            Lines(error));
        Assert.Single(rig.Launcher.Started);
        Assert.True(rig.Journal.Holds("e-1"));
        Assert.Equal(string.Empty, File.ReadAllText(rig.Journal.PathOf("e-1", HostRunJournal.InputFile)));
    }

    /// <summary>
    /// An earlier held run of the leg's copy whose request's copy or arguments cannot be read even alone - and nothing else
    /// read tells it is none to stop - refuses the new run: the connection ends naming the earlier run, the field and why,
    /// and where its journal is - the host's home written as <c>~</c> - which may be removed once nothing of that run runs,
    /// nothing stopped, the earlier run kept as it was and the new run's journal removed.
    /// </summary>
    [Theory]
    [InlineData("directory", "5", "'directory' as the number 5, where text is read")]
    [InlineData("arguments", "{\"legs\":\"linux-a\"}", "'arguments' as an object, where a list of text is read")]
    public async Task ALegStartedBesideAnEarlierRunWhoseRequestFieldCannotBeRead_IsNotStartedWhereThatFieldMayConcernIt(
        string member,
        string written,
        string held)
    {
        const string nonce = "n-62";
        using var rig = new Rig(home: true);
        rig.Kept("e-1", Held("e-1"), new HostRunProcess(5001, Processes.Stamp(5001), Boot));
        rig.Rewrite("e-1", "request.json", record => record[member] = JsonDepth.ParseNode(written));
        rig.Touch("e-1");
        var (output, error) = (new StringWriter(), new StringWriter());

        // Never waited for without end: it ends once anything names it.
        rig.Identity.Runs(5001, until: () => error.ToString().Contains("pid 5001", StringComparison.Ordinal));

        var code = await rig.Held.RelayAsync(Held(nonce), new Open(), output, error, Token);

        var journal = "~" + rig.Journal.DirectoryOf("e-1")[rig.Root.Path.Length..];
        var request = "~" + rig.Journal.PathOf("e-1", "request.json")[rig.Root.Path.Length..];

        Assert.Equal(HarnessExit.HostUnavailable, code);
        Assert.Equal([HostAgentProtocol.StartedLine(nonce)], Lines(output));
        Assert.Equal(
            [
                HostAgentProtocol.StartedLine(nonce),
                $"{HostAgentProtocol.CommandName}: whether the earlier run 'e-1' held here must stop before this one starts cannot be told - its request "
                    + $"could not be read: '{request}' holds {held} - so this run is not started beside it, and the next try asks again; its journal, "
                    + $"'{journal}', may be removed once nothing of that run runs",
            ],
            Lines(error));
        Assert.Empty(rig.Launcher.Started);
        Assert.False(rig.Journal.Holds(nonce));
        Assert.True(rig.Journal.Holds("e-1"));
        Assert.Equal(string.Empty, File.ReadAllText(rig.Journal.PathOf("e-1", HostRunJournal.InputFile)));
    }

    /// <summary>
    /// An earlier held run decided to stop whose journal has gone by its turn - its run ended meanwhile, and the agent that
    /// saw it end removed it, as another earlier run was stopped - is passed over, never a defect: nothing of it is said, and
    /// the new run starts.
    /// </summary>
    [Fact]
    public async Task ALegStartedBesideAnEarlierRunWhoseJournalWentBeforeItsStop_PassesItOver_AndStarts()
    {
        const string nonce = "n-63";
        Rig rig = null!;
        rig = new Rig(
            onStart: _ => rig.Write(nonce, HostRunJournal.ErrorFile, HostAgentProtocol.CompletionLine(nonce, HarnessExit.Success)),
            journalFiles: inner => new InOrder(inner, reversed: false));
        using var owned = rig;
        rig.Kept("e-0", Held("e-0"), new HostRunProcess(5000, Processes.Stamp(5000), Boot));
        rig.Kept("e-1", Held("e-1"), new HostRunProcess(5001, Processes.Stamp(5001), Boot));
        rig.Touch("e-0");
        rig.Touch("e-1");
        var (output, error) = (new StringWriter(), new StringWriter());
        const string subject = "the earlier run of the leg to stop";

        // e-0 ends once the wait for it has been said, and e-1's journal goes as it does - both decided by then, e-1's stop not
        // yet written - as another agent that saw e-1's run end removes it.
        rig.Identity.Runs(5000, until: () => error.ToString().Contains(subject, StringComparison.Ordinal), ended: () => rig.Journal.Remove("e-1"));

        // Never waited for without end: it ends once anything names it.
        rig.Identity.Runs(5001, until: () => error.ToString().Contains("pid 5001", StringComparison.Ordinal));

        var code = await rig.Held.RelayAsync(Held(nonce), Input(HostAgentProtocol.ControlLine(nonce, HostRunControl.Ack)), output, error, Token);

        Assert.Equal(HarnessExit.Success, code);
        Assert.Equal(
            [
                HostAgentProtocol.StartedLine(nonce),
                $"{HostAgentProtocol.CommandName}: stops the earlier run of leg 'linux-a' in this copy (pid 5000), held for the machine that asked it, which now begins the leg again",
                $"{HostAgentProtocol.CommandName}: {new WaitTold(subject, TimeSpan.Zero, "pid 5000", null).Line()}",
                $"{HostAgentProtocol.CommandName}: {new WaitTold(subject, Waits.LooksAgainEvery, "pid 5000", "the holder has ended").Line()}",
                HostAgentProtocol.ResumedLine(nonce, HostRunState.Started),
                HostAgentProtocol.Framed(HostAgentProtocol.CompletionLine(nonce, HarnessExit.Success)),
            ],
            Lines(error));
        Assert.Single(rig.Launcher.Started);
        Assert.False(rig.Journal.Holds("e-0"));
        Assert.False(rig.Journal.Holds("e-1"));
    }

    /// <summary>
    /// An earlier held run decided to stop whose stop cannot be written into its input - the disk full - is the host's file
    /// failure, never a defect: the connection ends saying which run and why, with the host unavailable, so the machine
    /// tries again as it does a lost connection; nothing of the earlier run is said stopped, it is kept, and the new run is
    /// not started, its journal removed.
    /// </summary>
    [Fact]
    public async Task ALegStartedBesideAnEarlierRunWhoseStopCannotBeWritten_IsNotStarted_TheConnectionEndingAsTheHostsFileFailure()
    {
        const string nonce = "n-64";

        // Every open of e-1's input is refused, its stop's the first: its journal was begun under the name it is made in
        // (HostRunJournal.BegunBy) and moved into place, so nothing of it was opened under e-1's own name before.
        using var rig = new Rig(journalFiles: inner => new RefusingAppends(inner, HostRunJournal.InputFile, of: "e-1", passing: 0));
        rig.Kept("e-1", Held("e-1"), new HostRunProcess(5001, Processes.Stamp(5001), Boot));
        rig.Touch("e-1");
        var (output, error) = (new StringWriter(), new StringWriter());

        // Never waited for without end: it ends once anything names it.
        rig.Identity.Runs(5001, until: () => error.ToString().Contains("pid 5001", StringComparison.Ordinal));

        var code = await rig.Held.RelayAsync(Held(nonce), new Open(), output, error, Token);

        Assert.Equal(HarnessExit.HostUnavailable, code);
        Assert.Equal([HostAgentProtocol.StartedLine(nonce)], Lines(output));
        Assert.Equal(
            [
                HostAgentProtocol.StartedLine(nonce),
                $"{HostAgentProtocol.CommandName}: the earlier run 'e-1' held here could not be told to stop - its input could not be written: "
                    + "There is not enough space on the disk - so this run is not started beside it, and the next try asks again",
            ],
            Lines(error));
        Assert.Empty(rig.Launcher.Started);
        Assert.False(rig.Journal.Holds(nonce));
        Assert.True(rig.Journal.Holds("e-1"));
    }

    /// <summary>
    /// A journal record that cannot be read is told to the machine that asked with the host's home written as <c>~</c>, as
    /// every line a host tells another machine is: the agent's own line, so the cause of the host lost the machine reads
    /// from it, the leg's reason once its tries are spent and the try in <c>--json</c> name no path under the host's home.
    /// </summary>
    [Fact]
    public async Task AJournalRecordThatCannotBeRead_IsToldToTheMachineThatAsked_WithTheHostsHomeAsTilde()
    {
        const string nonce = "n-39";
        using var rig = new Rig(journalFiles: inner => new HeldFromReading(inner, "keeper.json"), home: true);
        rig.Kept(nonce, Held(nonce), new HostRunProcess(Keeper, Processes.Stamp(Keeper), Boot));
        rig.Touch(nonce);
        var (output, error) = (new StringWriter(), new StringWriter());

        var code = await rig.Held.RelayAsync(Resume(nonce, outputRead: 0, errorRead: 0), Input(), output, error, Token);

        var path = rig.Journal.PathOf(nonce, "keeper.json");
        var cause = HostOutages.NoReport(
                new ProcessResult(code, output.ToString(), HostAgentProtocol.Unrelayed(error.ToString()), TimeSpan.Zero, TimedOut: false),
                HostAgentStart.Heard,
                new HostConnection { Host = HostId.Ssh("mac") })
            .Cause;
        var outage = new HostOutage(HostOutageStage.Run, 1, null, cause, HostOutageCame.Lost);
        var spent = HostOutages.Spent([outage]);
        var json = JsonDepth.ParseDocument(
            LedgerReport.From([new LegEntry { Leg = "linux-a", Verdict = LegVerdict.SkippedUnavailable, Detail = spent, Outages = [outage] }], durationWarningFactor: 0)
                .ToJson(cancelled: false, unfinished: []));
        var leg = json.RootElement.GetProperty("legs")[0];

        Assert.Equal(HarnessExit.HostUnavailable, code);
        Assert.Equal(
            $"the agent serving the work on ssh mac ended with no report (exit {HarnessExit.HostUnavailable}): {HostAgentProtocol.StartedLine(nonce)} / "
                + $"{HostAgentProtocol.CommandName}: the run's journal could not be read here - {HeldFromReading.Why("~" + path[rig.Root.Path.Length..])} - so "
                + "this connection ends, and the next finds how the run stands",
            cause);
        Assert.Equal($"the host was lost once - {cause}", spent);
        Assert.Equal((spent, cause), (leg.GetProperty("detail").GetString(), leg.GetProperty("outages")[0].GetProperty("cause").GetString()));
        Assert.DoesNotContain(rig.Root.Path, error.ToString(), StringComparison.Ordinal);
    }

    /// <summary>
    /// A run nobody came back for is gone, once its keeper - stopping it - has stopped: waited for, the wait said, never
    /// answered while the keeper still runs.
    /// </summary>
    [Fact]
    public async Task ARunNobodyCameBackFor_IsGoneOnceItsKeeperStopped()
    {
        const string nonce = "n-7";
        using var rig = new Rig();
        rig.Kept(nonce, Held(nonce), new HostRunProcess(Keeper, Processes.Stamp(Keeper), Boot));
        rig.Journal.RecordEnd(nonce, HostRunEnd.Abandonment);
        rig.Touch(nonce);
        var (output, error) = (new StringWriter(), new StringWriter());
        const string subject = "the earlier run, which nobody came back for, to stop";

        // Ends once the wait for it has been said.
        rig.Identity.Runs(Keeper, until: () => error.ToString().Contains(subject, StringComparison.Ordinal));

        var code = await rig.Held.RelayAsync(Resume(nonce, outputRead: 0, errorRead: 0), new Open(), output, error, Token);

        Assert.Equal(HarnessExit.Success, code);
        Assert.Equal([HostAgentProtocol.StartedLine(nonce), HostAgentProtocol.ResumedLine(nonce, HostRunState.Gone)], Lines(output));
        Assert.Equal(
            [
                HostAgentProtocol.StartedLine(nonce),
                $"{HostAgentProtocol.CommandName}: {new WaitTold(subject, TimeSpan.Zero, "pid 4242", null).Line()}",
                $"{HostAgentProtocol.CommandName}: {new WaitTold(subject, Waits.LooksAgainEvery, "pid 4242", "the holder has ended").Line()}",
                HostAgentProtocol.ResumedLine(nonce, HostRunState.Gone),
            ],
            Lines(error));
        Assert.False(rig.Journal.Holds(nonce));
    }

    /// <summary>
    /// A run that was not held, taken up once its connection was lost, is gone once the agent that served it has ended:
    /// waited for, the wait said - its agent's record read as any other where another build wrote it, with a member beside
    /// those this build reads.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ARunNotHeld_IsGoneOnceItsAgentEnded(bool anotherBuild)
    {
        const string nonce = "n-8";
        using var rig = new Rig();
        rig.Journal.BeginServed(nonce, new HostRunProcess(6001, Processes.Stamp(6001), Boot), Token);

        if (anotherBuild)
        {
            rig.Rewrite(nonce, "served.json", record => record["retired"] = true);
        }

        rig.Touch(nonce);
        var (output, error) = (new StringWriter(), new StringWriter());
        const string subject = "the agent of the earlier request to end";

        // Ends once the wait for it has been said.
        rig.Identity.Runs(6001, until: () => error.ToString().Contains(subject, StringComparison.Ordinal));

        var code = await rig.Held.RelayAsync(Resume(nonce, outputRead: 0, errorRead: 0), new Open(), output, error, Token);

        Assert.Equal(HarnessExit.Success, code);
        Assert.Equal([HostAgentProtocol.StartedLine(nonce), HostAgentProtocol.ResumedLine(nonce, HostRunState.Gone)], Lines(output));
        Assert.Equal(
            [
                HostAgentProtocol.StartedLine(nonce),
                $"{HostAgentProtocol.CommandName}: {new WaitTold(subject, TimeSpan.Zero, "pid 6001", null).Line()}",
                $"{HostAgentProtocol.CommandName}: {new WaitTold(subject, Waits.LooksAgainEvery, "pid 6001", "the holder has ended").Line()}",
                HostAgentProtocol.ResumedLine(nonce, HostRunState.Gone),
            ],
            Lines(error));
        Assert.False(rig.Journal.Holds(nonce));
    }

    /// <summary>
    /// A run that is not held is recorded as served while its agent serves it, and the record removed once it is: what a
    /// request to take it up waits on.
    /// </summary>
    [Fact]
    public async Task ARunNotHeld_IsRecordedServedWhileItIsServed()
    {
        const string nonce = "n-9";
        using var rig = new Rig();
        HostRunProcess? whileServed = null;
        var (output, error) = (new StringWriter(), new StringWriter());

        var code = await rig.Service().ServeAsync(
            new BeatingReader(Request(new HostAgentRequest { Kind = HostAgentRequestKind.Run, Nonce = nonce, Directory = rig.Root.Path, Arguments = ["build"], BeatSeconds = 0 })),
            output,
            error,
            (_, _, _, _) =>
            {
                whileServed = Recorded(rig.Journal.Served(nonce))?.Agent;
                return Task.FromResult(HarnessExit.Success);
            },
            Token);

        Assert.Equal(HarnessExit.Success, code);
        Assert.Equal(new HostRunProcess(Agent, Processes.Stamp(Agent), Boot), whileServed);
        Assert.False(rig.Journal.Holds(nonce));
        Assert.Equal([HostAgentProtocol.StartedLine(nonce)], Lines(output));
        Assert.Equal([HostAgentProtocol.StartedLine(nonce), HostAgentProtocol.CompletionLine(nonce, HarnessExit.Success)], Lines(error));
    }

    /// <summary>
    /// A run that is not held sweeps once it is said served, as a relay does: the record of a run whose agent was killed
    /// outright - nobody left to remove it, however long ago - is gone before the command runs, on a host that holds no run,
    /// while the record of an agent that still serves is left, and the run's own stands while it is served.
    /// </summary>
    [Fact]
    public async Task ARunNotHeld_SweepsAwayTheRecordAnAgentKilledOutrightLeft_BeforeItsCommandRuns()
    {
        const string nonce = "n-10";
        using var rig = new Rig();
        rig.Journal.BeginServed("served-killed", new HostRunProcess(6101, Processes.Stamp(6101), Boot), Token);
        rig.Journal.BeginServed("served-live", new HostRunProcess(6102, Processes.Stamp(6102), Boot), Token);
        rig.Identity.Runs(6102);
        string[]? whileServed = null;
        var (output, error) = (new StringWriter(), new StringWriter());

        var code = await rig.Service().ServeAsync(
            new BeatingReader(Request(new HostAgentRequest { Kind = HostAgentRequestKind.Run, Nonce = nonce, Directory = rig.Root.Path, Arguments = ["build"], BeatSeconds = 0 })),
            output,
            error,
            (_, _, _, _) =>
            {
                whileServed = [.. rig.Journal.Nonces().Order(StringComparer.Ordinal)];
                return Task.FromResult(HarnessExit.Success);
            },
            Token);

        Assert.Equal(HarnessExit.Success, code);
        Assert.NotNull(whileServed);
        Assert.Equal([nonce, "served-live"], whileServed);
        Assert.Equal(["served-live"], rig.Journal.Nonces());
        Assert.Empty(Lines(rig.Said));
    }

    /// <summary>
    /// A run that is not held is served though the journals kept here cannot be listed: its sweep says so where the machine
    /// that asked reads, after the line that says the run is served, with why, and removes none - the host's upkeep, never
    /// a failure of the run - and the next sweep, once they can be listed, removes what nothing serves.
    /// </summary>
    [Fact]
    public async Task ARunNotHeld_IsServed_ThoughTheJournalsKeptHereCannotBeListed_WhichItsSweepSays()
    {
        const string nonce = "n-11";
        Unlisted? unlisted = null;
        using var rig = new Rig(journalFiles: inner => unlisted = new Unlisted(inner));
        rig.Journal.BeginServed("served-killed", new HostRunProcess(6101, Processes.Stamp(6101), Boot), Token);
        unlisted!.Refuses = true;
        var ran = false;

        var code = await rig.Service().ServeAsync(
            new BeatingReader(Request(new HostAgentRequest { Kind = HostAgentRequestKind.Run, Nonce = nonce, Directory = rig.Root.Path, Arguments = ["build"], BeatSeconds = 0 })),
            new StringWriter(),
            rig.Said,
            (_, _, _, _) =>
            {
                ran = true;
                return Task.FromResult(HarnessExit.Success);
            },
            Token);
        unlisted.Refuses = false;

        Assert.Equal((HarnessExit.Success, true), (code, ran));
        Assert.Equal(
            [
                HostAgentProtocol.StartedLine(nonce),
                $"{HostAgentProtocol.CommandName}: WARN - the journals of the runs kept here could not be listed, so none was removed: {Unlisted.Why}; the next sweep looks again",
                HostAgentProtocol.CompletionLine(nonce, HarnessExit.Success),
            ],
            Lines(rig.Said));
        Assert.Equal(["served-killed"], rig.Journal.Nonces());

        await rig.Held.SweepAsync();

        Assert.Empty(rig.Journal.Nonces());
    }

    /// <summary>
    /// A run that is not held, whose sweep finds the way to the journals kept here - or to one it removes, whose agent was
    /// killed outright - leads past a place the walk could not see past, ends refused, naming the place (13): never served
    /// as though the journals merely could not be listed, as a listing that fails is
    /// (<see cref="ARunNotHeld_IsServed_ThoughTheJournalsKeptHereCannotBeListed_WhichItsSweepSays"/>), nor as though one
    /// could not be removed. Red where the sweep takes it for journals it cannot list, or for one it cannot remove.
    /// </summary>
    /// <param name="removed">The journal whose removal meets the place; none where the listing does.</param>
    [Theory]
    [InlineData(null)]
    [InlineData("served-killed")]
    public async Task ARunNotHeld_WhoseSweepMeetsAnUntoldPlace_EndsRefused_NamingIt(string? removed)
    {
        const string nonce = "n-12";
        Unlisted? unlisted = null;
        using var rig = new Rig(journalFiles: inner => unlisted = new Unlisted(inner));
        var untold = new UntoldPathException(rig.Root.Combine("journals"), rig.Root.Path, UntoldPast.Why);
        rig.Journal.BeginServed("served-killed", new HostRunProcess(6101, Processes.Stamp(6101), Boot), Token);
        unlisted!.Removed = removed;
        unlisted.Untold = untold;
        var ran = false;

        var raised = await Assert.ThrowsAsync<UntoldPathException>(() => rig.Service().ServeAsync(
            new BeatingReader(Request(new HostAgentRequest { Kind = HostAgentRequestKind.Run, Nonce = nonce, Directory = rig.Root.Path, Arguments = ["build"], BeatSeconds = 0 })),
            new StringWriter(),
            rig.Said,
            (_, _, _, _) =>
            {
                ran = true;
                return Task.FromResult(HarnessExit.Success);
            },
            Token));
        unlisted.Untold = null;
        var meaning = KnownCauses.Meaning(raised);

        Assert.Same(untold, raised);
        Assert.False(ran);
        Assert.Equal((HarnessExit.Refused, KnownCauses.Refusal(untold).Message, false), (meaning.ExitCode, meaning.Message, meaning.Defect));
        Assert.Equal([HostAgentProtocol.StartedLine(nonce)], Lines(rig.Said));
    }

    /// <summary>
    /// A machine starting a leg again in a copy is the one that left the earlier run of that leg there: that run is stopped
    /// at once, and said, before the new one starts. A run of another leg in the copy, and one of the leg in another copy,
    /// are left running.
    /// </summary>
    [Fact]
    public async Task ALegStartedAgain_StopsItsEarlierRunInTheSameCopyAlone()
    {
        const string nonce = "n-10";
        Rig rig = null!;
        rig = new Rig(onStart: _ => rig.Write(nonce, HostRunJournal.ErrorFile, HostAgentProtocol.CompletionLine(nonce, HarnessExit.Success)));
        using var owned = rig;
        rig.Kept("e-1", Held("e-1"), new HostRunProcess(5001, Processes.Stamp(5001), Boot));
        rig.Kept("e-2", Held("e-2", leg: "linux-b"), new HostRunProcess(5002, Processes.Stamp(5002), Boot));
        rig.Kept("e-3", Held("e-3", directory: "/copies/other"), new HostRunProcess(5003, Processes.Stamp(5003), Boot));

        foreach (var nonceOf in (string[])["e-1", "e-2", "e-3"])
        {
            rig.Touch(nonceOf);
        }

        string? stopped = null;
        var (output, error) = (new StringWriter(), new StringWriter());
        const string subject = "the earlier run of the leg to stop";

        // Ends once the wait for it has been said.
        rig.Identity.Runs(
            5001,
            until: () => error.ToString().Contains(subject, StringComparison.Ordinal),
            ended: () => stopped = File.ReadAllText(rig.Journal.PathOf("e-1", HostRunJournal.InputFile)));

        // Never waited for without end: each ends once anything names it.
        rig.Identity.Runs(5002, until: () => error.ToString().Contains("pid 5002", StringComparison.Ordinal));
        rig.Identity.Runs(5003, until: () => error.ToString().Contains("pid 5003", StringComparison.Ordinal));

        var code = await rig.Held.RelayAsync(Held(nonce), Input(HostAgentProtocol.ControlLine(nonce, HostRunControl.Ack)), output, error, Token);

        Assert.Equal(HarnessExit.Success, code);
        Assert.Equal(HostAgentProtocol.ControlLine("e-1", HostRunControl.Stop) + "\n", stopped);
        Assert.Equal(
            [HostAgentProtocol.StartedLine(nonce), HostAgentProtocol.ResumedLine(nonce, HostRunState.Started), HostAgentProtocol.RelayedLine(nonce)],
            Lines(output));
        Assert.Equal(
            [
                HostAgentProtocol.StartedLine(nonce),
                $"{HostAgentProtocol.CommandName}: stops the earlier run of leg 'linux-a' in this copy (pid 5001), held for the machine that asked it, which now begins the leg again",
                $"{HostAgentProtocol.CommandName}: {new WaitTold(subject, TimeSpan.Zero, "pid 5001", null).Line()}",
                $"{HostAgentProtocol.CommandName}: {new WaitTold(subject, Waits.LooksAgainEvery, "pid 5001", "the holder has ended").Line()}",
                HostAgentProtocol.ResumedLine(nonce, HostRunState.Started),
                HostAgentProtocol.Framed(HostAgentProtocol.CompletionLine(nonce, HarnessExit.Success)),
            ],
            Lines(error));
        Assert.False(rig.Journal.Holds("e-1"));
        Assert.Equal(string.Empty, File.ReadAllText(rig.Journal.PathOf("e-2", HostRunJournal.InputFile)));
        Assert.Equal(string.Empty, File.ReadAllText(rig.Journal.PathOf("e-3", HostRunJournal.InputFile)));
    }

    /// <summary>
    /// A machine asking a run into a room stops at once, and says, each run there it names as left by a process of its own
    /// that has ended - a dispatcher killed outright - which was asked into the same room, before the new run starts: the
    /// same stop as an earlier run of the same leg's, the machine's name read whatever its case, as every record of a
    /// machine's is. One so named in another room is left running; so is one in the room the machine does not name, one
    /// asked by another machine, whatever the request names, and one asked by another system of the machine under its name -
    /// Windows' asked from its WSL, or the other way round - told by the systems both record.
    /// </summary>
    [Fact]
    public async Task ARunAskedIntoARoom_StopsTheRunsItsMachineLeftThere_AndNoOther()
    {
        const string nonce = "n-12";
        Rig rig = null!;
        rig = new Rig(onStart: _ => rig.Write(nonce, HostRunJournal.ErrorFile, HostAgentProtocol.CompletionLine(nonce, HarnessExit.Success)));
        using var owned = rig;
        rig.Rooms.Mounts["/disk-a/"] = "/disk-a";
        rig.Rooms.Mounts["/disk-b/"] = "/disk-b";

        var mine = new HostRunAsker("this-machine", 7001, Processes.Stamp(7001));
        rig.Kept("o-1", Held("o-1", leg: "linux-b", asker: mine, room: "/disk-a/copies/b/build/x"), new HostRunProcess(5011, Processes.Stamp(5011), Boot));
        rig.Kept("o-2", Held("o-2", leg: "linux-c", asker: mine, room: "/disk-b/copies/c/build/x"), new HostRunProcess(5012, Processes.Stamp(5012), Boot));
        rig.Kept("o-3", Held("o-3", leg: "linux-d", asker: mine, room: "/disk-a/copies/d/build/x"), new HostRunProcess(5013, Processes.Stamp(5013), Boot));
        rig.Kept(
            "o-4",
            Held("o-4", leg: "linux-e", asker: new HostRunAsker("another-machine", 7001, Processes.Stamp(7001)), room: "/disk-a/copies/e/build/x"),
            new HostRunProcess(5014, Processes.Stamp(5014), Boot));
        rig.Kept(
            "o-5",
            Held("o-5", leg: "linux-f", asker: new HostRunAsker("this-machine", 7001, Processes.Stamp(7001), "another-system"), room: "/disk-a/copies/f/build/x"),
            new HostRunProcess(5015, Processes.Stamp(5015), Boot));

        foreach (var nonceOf in (string[])["o-1", "o-2", "o-3", "o-4", "o-5"])
        {
            rig.Touch(nonceOf);
        }

        string? stopped = null;
        var (output, error) = (new StringWriter(), new StringWriter());

        // Ends once the wait for it has been said.
        rig.Identity.Runs(
            5011,
            until: () => error.ToString().Contains("the earlier run in the room to stop", StringComparison.Ordinal),
            ended: () => stopped = File.ReadAllText(rig.Journal.PathOf("o-1", HostRunJournal.InputFile)));

        // Never waited for without end: each ends once anything names it.
        foreach (var pid in (int[])[5012, 5013, 5014, 5015])
        {
            rig.Identity.Runs(pid, until: () => error.ToString().Contains($"pid {pid}", StringComparison.Ordinal));
        }

        var code = await rig.Held.RelayAsync(
            Held(nonce, asker: new HostRunAsker("This-Machine", Agent, Processes.Stamp(Agent), "this-system"), room: "/disk-a/copies/a/build/x", left: ["o-1", "o-2", "o-4", "o-5"]),
            Input(HostAgentProtocol.ControlLine(nonce, HostRunControl.Ack)),
            output,
            error,
            Token);

        const string subject = "the earlier run in the room to stop";
        Assert.Equal(HarnessExit.Success, code);
        Assert.Equal(HostAgentProtocol.ControlLine("o-1", HostRunControl.Stop) + "\n", stopped);
        Assert.Equal(
            [
                HostAgentProtocol.StartedLine(nonce),
                $"{HostAgentProtocol.CommandName}: stops the earlier run of leg 'linux-b' in the same room (pid 5011), left by a process of the machine that asked it which has ended, as that machine now asks a run into that room",
                $"{HostAgentProtocol.CommandName}: {new WaitTold(subject, TimeSpan.Zero, "pid 5011", null).Line()}",
                $"{HostAgentProtocol.CommandName}: {new WaitTold(subject, Waits.LooksAgainEvery, "pid 5011", "the holder has ended").Line()}",
                HostAgentProtocol.ResumedLine(nonce, HostRunState.Started),
                HostAgentProtocol.Framed(HostAgentProtocol.CompletionLine(nonce, HarnessExit.Success)),
            ],
            Lines(error));
        Assert.False(rig.Journal.Holds("o-1"));
        Assert.All(
            (string[])["o-2", "o-3", "o-4", "o-5"],
            left => Assert.Equal(string.Empty, File.ReadAllText(rig.Journal.PathOf(left, HostRunJournal.InputFile))));
    }

    /// <summary>
    /// A host's answer to a survey names each held run it keeps whose keeper still runs on this boot, with the process of
    /// the machine that asked it - what that machine reads its own left runs out of. A run whose keeper ended, one kept
    /// from before the host restarted, and one whose request names no such process are not among them.
    /// </summary>
    [Fact]
    public async Task ASurveysAnswer_NamesTheHeldRunsStillKept_WithWhoAskedThem()
    {
        using var rig = new Rig();
        var asker = new HostRunAsker("this-machine", 7001, Processes.Stamp(7001));
        rig.Kept("runs", Held("runs", asker: asker), new HostRunProcess(5021, Processes.Stamp(5021), Boot));
        rig.Kept("ended", Held("ended", asker: asker), new HostRunProcess(5022, Processes.Stamp(5022), Boot));
        rig.Kept("before", Held("before", asker: asker), new HostRunProcess(5023, Processes.Stamp(5023), "boot-0"));
        rig.Kept("unnamed", Held("unnamed"), new HostRunProcess(5024, Processes.Stamp(5024), Boot));
        rig.Identity.Runs(5021);
        rig.Identity.Runs(5023);
        rig.Identity.Runs(5024);
        using var output = new StringWriter();

        var code = await rig.Service().ServeAsync(Input(Request(new HostAgentRequest { Kind = HostAgentRequestKind.Info })), output, new StringWriter(), NeverRun, Token);

        Assert.Equal(HarnessExit.Success, code);
        Assert.Equal(
            [new HostHeldRunAsked("runs", asker)],
            JsonSerializer.Deserialize<HostAgentInfo>(output.ToString(), HostAgentProtocol.JsonOptions)!.Held);
    }

    /// <summary>
    /// A host's answer to a survey names, beside each held run whose keeper runs, each whose keeper may be starting - recorded
    /// as starting by the agent that began the run, which may have ended since; recorded by that agent as started, and not by
    /// itself yet; or about to be started by that agent, which prepares the run still - since the machine that asked it may
    /// have left it, and must be able to name it so. One whose agent ended before it started any keeper is not among them;
    /// and an agent found ended as it is looked at is judged by all it recorded before it ended.
    /// </summary>
    [Fact]
    public async Task ASurveysAnswer_NamesTheHeldRunsWhoseKeeperMayBeStarting()
    {
        using var rig = new Rig();
        var asker = new HostRunAsker("this-machine", 7001, Processes.Stamp(7001));
        Begun("starting", agent: 6401, starts: true);
        Begun("started", agent: 6402, starts: true);
        Begun("preparing", agent: 6403, starts: false);
        Begun("prepared", agent: 6404, starts: false);
        Begun("recording", agent: 6405, starts: false);
        rig.Journal.RecordStart("started", Preparing(6402), Preparing(5031));
        rig.Identity.Runs(5031);
        rig.Identity.Runs(5032);
        rig.Identity.Runs(6403);

        // The agent of "recording" records the keeper it started, and ends, as it is first looked at.
        rig.Identity.Runs(
            6405,
            until: () =>
            {
                rig.Journal.RecordStart("recording", Preparing(6405), Preparing(5032));
                return true;
            });
        using var output = new StringWriter();

        var code = await rig.Service().ServeAsync(Input(Request(new HostAgentRequest { Kind = HostAgentRequestKind.Info })), output, new StringWriter(), NeverRun, Token);

        Assert.Equal(HarnessExit.Success, code);
        Assert.Equal(
            [new HostHeldRunAsked("preparing", asker), new HostHeldRunAsked("recording", asker), new HostHeldRunAsked("started", asker), new HostHeldRunAsked("starting", asker)],
            JsonSerializer.Deserialize<HostAgentInfo>(output.ToString(), HostAgentProtocol.JsonOptions)!.Held.OrderBy(run => run.Nonce, StringComparer.Ordinal));

        // A run asked by this machine, begun by the agent given - which recorded it starts a keeper, where it starts one.
        void Begun(string nonce, int agent, bool starts)
        {
            rig.Journal.Begin(nonce, Held(nonce, asker: asker), Preparing(agent), Token);

            if (starts)
            {
                rig.Journal.RecordStart(nonce, Preparing(agent), keeper: null);
            }
        }
    }

    /// <summary>
    /// A host's answer to a survey names a held run whose request and keeper's record another build wrote - a member beside
    /// those this build reads - as any other, who asked it read alone from its request; one whose asker cannot be read even
    /// alone is not among them.
    /// </summary>
    [Fact]
    public async Task ASurveysAnswer_NamesAHeldRunAnotherBuildRecorded_AsAnyOther()
    {
        using var rig = new Rig();
        var asker = new HostRunAsker("this-machine", 7001, Processes.Stamp(7001));
        rig.Kept("another", Held("another", asker: asker), new HostRunProcess(5031, Processes.Stamp(5031), Boot));
        rig.Kept("unread", Held("unread", asker: asker), new HostRunProcess(5032, Processes.Stamp(5032), Boot));
        rig.Rewrite("another", "request.json", record => record["retired"] = true);
        rig.Rewrite("another", "keeper.json", record => record["retired"] = true);
        rig.Rewrite("unread", "request.json", record => record["asker"]!["processId"] = "7001");
        rig.Identity.Runs(5031);
        rig.Identity.Runs(5032);
        using var output = new StringWriter();

        var code = await rig.Service().ServeAsync(Input(Request(new HostAgentRequest { Kind = HostAgentRequestKind.Info })), output, new StringWriter(), NeverRun, Token);

        Assert.Equal(HarnessExit.Success, code);
        Assert.Equal(
            [new HostHeldRunAsked("another", asker)],
            JsonSerializer.Deserialize<HostAgentInfo>(output.ToString(), HostAgentProtocol.JsonOptions)!.Held);
    }

    /// <summary>
    /// The sweep removes the journal of every run nothing serves any longer: once nobody has written to it for its hold, a
    /// keeper that ended, or ran on another boot - recorded by itself, or by the agent that started it - and a keeper its
    /// agent recorded as starting, that agent ended; and, at once, an agent that ended before it started any keeper -
    /// preparing a held run, or serving one not held - or that served one on another boot. A keeper that runs - recorded by
    /// itself, or by its agent - one written to within its hold, a keeper recorded as starting within its hold, or whose
    /// agent starts it still, an agent that serves, and this agent preparing a run, are left - one answer, whatever order the
    /// system lists the runs in.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheSweep_RemovesTheJournalsNothingServes_WhateverOrderTheyAreListedIn(bool reversed)
    {
        using var rig = new Rig(journalFiles: inner => new InOrder(inner, reversed));
        var longAgo = rig.Clock.GetUtcNow().UtcDateTime - TimeSpan.FromHours(1);

        rig.Kept("ended", Held("ended"), new HostRunProcess(5101, Processes.Stamp(5101), Boot));
        rig.Kept("runs", Held("runs"), new HostRunProcess(5102, Processes.Stamp(5102), Boot));
        rig.Kept("written", Held("written"), new HostRunProcess(5103, Processes.Stamp(5103), Boot));
        rig.Kept("before", Held("before"), new HostRunProcess(5106, Processes.Stamp(5106), "boot-0"));
        rig.Journal.Begin("begun", Held("begun"), Preparing(5107), Token);
        rig.Journal.Begin("prepared", Held("prepared"), Preparing(5108), Token);
        rig.Journal.Begin("preparing", Held("preparing"), Preparing(Agent), Token);
        rig.Journal.BeginServed("served-gone", new HostRunProcess(5104, Processes.Stamp(5104), Boot), Token);
        rig.Journal.BeginServed("served", new HostRunProcess(5105, Processes.Stamp(5105), Boot), Token);
        rig.Journal.BeginServed("served-before", new HostRunProcess(5109, Processes.Stamp(5109), "boot-0"), Token);
        Starting("starting", agent: 5110, keeper: null);
        Starting("starting-long", agent: 5111, keeper: null);
        Starting("starting-agent", agent: 5112, keeper: null);
        Starting("started", agent: 5113, keeper: 5114);
        Starting("started-ended", agent: 5115, keeper: 5116);
        rig.Identity.Runs(5102);
        rig.Identity.Runs(5105);
        rig.Identity.Runs(5106);
        rig.Identity.Runs(5109);
        rig.Identity.Runs(5112);
        rig.Identity.Runs(5114);

        foreach (var nonce in (string[])["ended", "runs", "before", "begun", "preparing", "served", "starting-long", "starting-agent", "started", "started-ended"])
        {
            rig.Touch(nonce, longAgo);
        }

        foreach (var nonce in (string[])["written", "prepared", "served-gone", "served-before", "starting"])
        {
            rig.Touch(nonce);
        }

        await rig.Held.SweepAsync();

        Assert.Equal(["preparing", "runs", "served", "started", "starting", "starting-agent", "written"], rig.Journal.Nonces().Order(StringComparer.Ordinal));

        // A run begun by the agent given, which recorded it starts a keeper - and the keeper given, once it was started.
        void Starting(string nonce, int agent, int? keeper)
        {
            rig.Journal.Begin(nonce, Held(nonce), Preparing(agent), Token);
            rig.Journal.RecordStart(nonce, Preparing(agent), keeper is { } started ? Preparing(started) : null);
        }
    }

    /// <summary>
    /// The sweep removes, at once, a journal that names no run - no request, no keeper, no agent - whether it holds a run's
    /// end, left where it was removed as its end was recorded, or the run's streams alone, left where a removal of it ended
    /// part way; and a journal begun whose agent has ended before it was in place - that agent named whole by the journal's
    /// name, so a later process given its id, or one of another boot, keeps nothing. It leaves one whose records cannot be
    /// read, and one an agent that runs - this one among them - is beginning.
    /// </summary>
    [Fact]
    public async Task TheSweep_RemovesAJournalNamingNoRun_AndOneBegunWhoseAgentEnded()
    {
        using var rig = new Rig();
        Directory.CreateDirectory(rig.Journal.DirectoryOf("left"));
        rig.Journal.RecordEnd("left", HostRunEnd.Abandonment);
        Directory.CreateDirectory(rig.Journal.DirectoryOf("emptied"));
        File.WriteAllText(rig.Journal.PathOf("emptied", HostRunJournal.OutputFile), "built\n");
        _ = Kept(rig, "unreadable", beat: 0);
        rig.Journal.RecordEnd("unreadable", HostRunEnd.Crashed("the defect"));

        foreach (var record in Directory.GetFiles(rig.Journal.DirectoryOf("unreadable"), "*.json"))
        {
            File.WriteAllText(record, "{");
        }

        // Ended; running; this agent; one whose id a later process carries now; and one of another boot, its id running now.
        HostRunProcess[] makers = [Preparing(6101), Preparing(6102), Preparing(Agent), new(6103, "stamp-of-an-earlier-6103", Boot), Preparing(6104) with { Boot = "boot-0" }];

        foreach (var maker in makers)
        {
            Directory.CreateDirectory(rig.Journal.BegunBy("begun", maker).Directory);
        }

        rig.Identity.Runs(6102);
        rig.Identity.Runs(6103);
        rig.Identity.Runs(6104);

        await rig.Held.SweepAsync();

        Assert.Equal(["unreadable"], rig.Journal.Nonces());
        Assert.Equal([rig.Journal.BegunBy("begun", Preparing(Agent)), rig.Journal.BegunBy("begun", Preparing(6102))], rig.Journal.Begun().OrderBy(begun => begun.Maker.ProcessId));
    }

    /// <summary>
    /// A journal being begun is named after its maker whole - its process id, stamp and boot - in a name every system's
    /// directories may carry, whatever its stamp and boot hold: each byte but an ASCII letter, digit or <c>-</c> written as
    /// <c>_</c> and two hex digits, none written as nothing. It is read back as the same maker, and never as a run's.
    /// </summary>
    [Theory]
    [InlineData("0f9e-boot:1234567", "0f9e-boot", "p-5.6301.0f9e-boot_3A1234567.0f9e-boot.begun")]
    [InlineData("a.b_c/d e", "\u00fc", "p-5.6301.a_2Eb_5Fc_2Fd_20e._C3_BC.begun")]
    [InlineData(null, null, "p-5.6301...begun")]
    public void AJournalBegun_IsNamedAfterItsMakerWhole_WhateverItsStampHolds(string? stamp, string? boot, string name)
    {
        using var rig = new Rig();
        var begun = rig.Journal.BegunBy("p-5", new HostRunProcess(6301, stamp, boot));
        Directory.CreateDirectory(begun.Directory);

        Assert.Equal(name, Path.GetFileName(begun.Directory));
        Assert.Equal([begun], rig.Journal.Begun());
        Assert.Empty(rig.Journal.Nonces());
    }

    /// <summary>
    /// A run's journal is seen under its name whole or not at all: made under a name no reader takes for a run's, the agent
    /// preparing it, its request and its streams written there, then moved into place - so nothing lists it, nor finds it
    /// kept, while any of it is being written; and once in place it holds them all, and nothing is left where it was made.
    /// What this agent left under that name, making it before and failing, is removed first, never carried into the journal.
    /// </summary>
    [Fact]
    public void AJournal_IsSeenUnderItsNameWholeOrNotAtAll()
    {
        const string nonce = "p-2";
        var seen = new List<(string File, bool Kept, int Listed)>();
        Rig rig = null!;
        rig = new Rig(journalFiles: inner => new Writing(inner, path => seen.Add((Path.GetFileName(path), rig.Journal.Holds(nonce), rig.Journal.Nonces().Count))));
        using var owned = rig;
        var left = rig.Journal.BegunBy(nonce, Preparing(Agent)).Directory;
        Directory.CreateDirectory(left);
        File.WriteAllText(Path.Combine(left, HostRunJournal.OutputFile), "left by an earlier making\n");

        rig.Journal.Begin(nonce, Held(nonce), Preparing(Agent), Token);

        Assert.Equal(
            [
                ("served.json", false, 0),
                ("request.json", false, 0),
                (HostRunJournal.OutputFile, false, 0),
                (HostRunJournal.ErrorFile, false, 0),
                (HostRunJournal.InputFile, false, 0),
            ],
            seen);
        Assert.Equal([nonce], rig.Journal.Nonces());
        Assert.Equal(Preparing(Agent), Recorded(rig.Journal.Served(nonce))?.Agent);
        Assert.Equal(Held(nonce).HoldSeconds, Recorded(rig.Journal.Request(nonce))!.HoldSeconds);
        // Each stream made by its one writer's open, whose claim beside it stays when the writer closes (PhysicalAppendFile).
        Assert.Equal(
            [
                "err.log",
                "err.log" + PhysicalAppendFile.ClaimSuffix,
                "input.log",
                "input.log" + PhysicalAppendFile.ClaimSuffix,
                "out.log",
                "out.log" + PhysicalAppendFile.ClaimSuffix,
                "request.json",
                "served.json",
            ],
            Directory.GetFiles(rig.Journal.DirectoryOf(nonce)).Select(path => Path.GetFileName(path)).Order(StringComparer.Ordinal));
        Assert.Equal(string.Empty, File.ReadAllText(rig.Journal.PathOf(nonce, HostRunJournal.OutputFile)));
        Assert.Empty(rig.Journal.Begun());
    }

    /// <summary>
    /// A held run's streams whose last lines, left unended, cannot be ended as the keeper ends - a full disk - are both closed,
    /// each once, what each met raised, the output's first; disposed again, nothing is written nor closed again. Red where the
    /// ending of a line that fails keeps its file open (HostRunJournal.LineWriter), or the second stream's (HostRunKept.Dispose),
    /// for as long as this process runs, and where either's failure is said by nothing.
    /// </summary>
    [Fact]
    public void AKeptRunsStreams_WhoseLastLinesCannotBeEnded_AreBothClosedOnce()
    {
        const string nonce = "p-full";
        using var temp = new TempDirectory();
        var files = new FullDisk(new PhysicalFileSystem(FilePermissionsFactory.Create()));
        var journal = new HostRunJournal(files, () => temp.Combine(HostRunJournal.DirectoryName));
        Directory.CreateDirectory(journal.DirectoryOf(nonce));
        var kept = new HostRunKept(
            new HostAgentRequest { Kind = HostAgentRequestKind.Run, Nonce = nonce },
            journal.Writer(nonce, HostRunJournal.OutputFile),
            journal.Writer(nonce, HostRunJournal.ErrorFile),
            journal.Lines(nonce, HostRunJournal.InputFile, 0),
            new ProcessScope(() => throw new InvalidOperationException("No child is started here.")));
        kept.Output.Write("an output line");
        kept.Error.Write("an error line");

        var met = Record.Exception(kept.Dispose);

        // Each stream's own, the output's first: neither hidden, and no other.
        Assert.Equal(
            [FullDisk.Refused(journal.PathOf(nonce, HostRunJournal.OutputFile)), FullDisk.Refused(journal.PathOf(nonce, HostRunJournal.ErrorFile))],
            KnownCauses.EachKept(met!).Select(each => Assert.IsType<IOException>(each).Message));
        Assert.Equal((2, 2), (files.Appends, files.Closed));
        Assert.Null(Record.Exception(kept.Dispose));
        Assert.Equal((2, 2), (files.Appends, files.Closed));
    }

    /// <summary>
    /// The machine's file system, where no append is taken - to a file named <paramref name="name"/> alone, where one is given -
    /// as on a full disk, and each append file closed is counted.
    /// </summary>
    private sealed class FullDisk(IFileSystem inner, string? name = null) : PassThroughFileSystem(inner)
    {
        /// <summary>How many appends were asked.</summary>
        public int Appends { get; private set; }

        /// <summary>How many times an append file was closed.</summary>
        public int Closed { get; private set; }

        /// <summary>What an append to <paramref name="path"/> is refused with.</summary>
        public static string Refused(string path) => $"There is not enough space on the disk for '{path}'.";

        public override IAppendFile OpenForAppend(string path)
            => name is null || string.Equals(Path.GetFileName(path), name, StringComparison.Ordinal)
                ? new Full(base.OpenForAppend(path), path, this)
                : base.OpenForAppend(path);

        private sealed class Full(IAppendFile file, string path, FullDisk disk) : IAppendFile
        {
            public long Length => file.Length;

            public void ReadExactlyAt(long position, Span<byte> buffer) => file.ReadExactlyAt(position, buffer);

            public void TruncateTo(long length) => file.TruncateTo(length);

            public void AppendFlushed(ReadOnlySpan<byte> bytes)
            {
                disk.Appends++;
                throw new IOException(Refused(path));
            }

            public void Dispose()
            {
                disk.Closed++;
                file.Dispose();
            }
        }
    }

    /// <summary>
    /// A journal the file system would not look at - its directory one this process may list but not search - is never
    /// reported removed, the run's and one being begun alike: its removal raises what kept it, so whoever clears it says it
    /// is kept, and it stays. Red where the removal takes a look that failed for a journal already gone.
    /// </summary>
    [Fact]
    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    public void AJournalThatCannotBeLookedAt_IsNeverReportedRemoved()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "A directory's mode keeps this user out on Linux and macOS alone.");

        const string nonce = "p-closed";
        using var temp = new TempDirectory();
        var root = temp.Combine(HostRunJournal.DirectoryName);
        var journal = new HostRunJournal(new PhysicalFileSystem(FilePermissionsFactory.Create()), () => root);
        var begun = journal.BegunBy(nonce, new HostRunProcess(Agent, "stamp", Boot));
        Directory.CreateDirectory(journal.DirectoryOf(nonce));
        Directory.CreateDirectory(begun.Directory);
        File.SetUnixFileMode(root, UnixFileMode.UserRead);

        try
        {
            Assert.SkipWhen(Directory.Exists(begun.Directory), "This user reads past a directory's permissions.");

            Assert.Throws<UnauthorizedAccessException>(() => journal.Remove(nonce));
            Assert.Throws<UnauthorizedAccessException>(() => journal.RemoveBegun(begun));
        }
        finally
        {
            File.SetUnixFileMode(root, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        Assert.Equal((true, true), (Directory.Exists(journal.DirectoryOf(nonce)), Directory.Exists(begun.Directory)));
    }

    /// <summary>
    /// A run whose journal cannot be begun - the disk full as its request, or the record of the agent serving a run not held,
    /// is written - is not started: the connection ends as the host's file failure, which the machine tries again as a lost
    /// one, never a defect; nothing of it is kept under its name, and what was made of it is removed - or, where that cannot
    /// be removed either, kept and said, with where it is and why, for the sweep to remove once this agent has ended.
    /// </summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task ARunWhoseJournalCannotBeBegun_IsNotStarted_TheConnectionEndingAsTheHostsFileFailure(bool served, bool kept)
    {
        const string nonce = "p-3";
        using var rig = new Rig(journalFiles: inner => new RefusingWrites(kept ? new RefusingRemoval(inner) : inner, served ? "served.json" : "request.json"), home: true);
        var (output, error) = (new StringWriter(), new StringWriter());

        var code = served
            ? await rig.Service().ServeAsync(
                new BeatingReader(Request(new HostAgentRequest { Kind = HostAgentRequestKind.Run, Nonce = nonce, Directory = rig.Root.Path, Arguments = ["build"], BeatSeconds = 0 })),
                output,
                error,
                NeverRun,
                Token)
            : await rig.Held.RelayAsync(Held(nonce), new Open(), output, error, Token);

        string Shown(string path) => "~" + path[rig.Root.Path.Length..];
        var begun = rig.Journal.BegunBy(nonce, Preparing(Agent));

        Assert.Equal(HarnessExit.HostUnavailable, code);
        Assert.Equal(
            served
                ? [FailureLine.For(HostAgentProtocol.CommandName, "this host could not record the run it serves: There is not enough space on the disk")]
                : [
                    HostAgentProtocol.StartedLine(nonce),
                    $"{HostAgentProtocol.CommandName}: the run's journal could not be begun here - There is not enough space on the disk - so the run is not started, and the next try asks again",
                ],
            Lines(error));
        Assert.False(rig.Journal.Holds(nonce));
        Assert.Empty(rig.Launcher.Started);
        Assert.Equal(kept ? [begun] : [], rig.Journal.Begun());
        Assert.Equal(
            kept
                ? [
                    $"{HostAgentProtocol.CommandName}: WARN - the journal of the run '{nonce}', '{Shown(begun.Directory)}', is kept: it could not be removed: "
                        + $"{HeldFromReading.Why(Shown(Path.Combine(begun.Directory, HostRunJournal.OutputFile)))}; the host's sweep removes it once the agent that began it has ended",
                ]
                : [],
            Lines(rig.Said));
    }

    /// <summary>
    /// A held run another agent began meanwhile - its journal moved into place between this agent's look and its own - is a
    /// run kept already: refused, nothing started, the other's journal left whole and nothing of this agent's left.
    /// </summary>
    [Fact]
    public async Task AHeldRunBegunMeanwhileByAnotherAgent_IsNotStartedAgain()
    {
        const string nonce = "p-4";
        Rig rig = null!;
        rig = new Rig(journalFiles: inner => new Moving(inner, () => rig.Journal.BeginServed(nonce, Preparing(6201), Token)));
        using var owned = rig;
        var (output, error) = (new StringWriter(), new StringWriter());

        var code = await rig.Held.RelayAsync(Held(nonce), new Open(), output, error, Token);

        Assert.Equal(HarnessExit.UsageError, code);
        Assert.Equal(
            [
                HostAgentProtocol.StartedLine(nonce),
                FailureLine.For(HostAgentProtocol.CommandName, $"a held run '{nonce}' is kept here already, and a run is started once"),
            ],
            Lines(error));
        Assert.Empty(rig.Launcher.Started);
        Assert.Equal(Preparing(6201), Recorded(rig.Journal.Served(nonce))?.Agent);
        Assert.IsType<HostRunRecord<HostAgentRequest>.Absent>(rig.Journal.Request(nonce));
        Assert.Empty(rig.Journal.Begun());
    }

    /// <summary>
    /// The sweep removes a journal on a definite answer alone: one whose keeper's record, or whose agent's record, cannot be
    /// read even field by field - its keeper, or its agent, may run - and one whose keeper ended but whose request, naming
    /// the hold its machine may come back within, cannot be read, are left, however long nobody wrote to them; a keeper that
    /// ended, readable, is removed. Each left is said, where the host's upkeep is told, with why, where it is - the host's
    /// home written as <c>~</c> - and that it may be removed once nothing of that run runs; one whose keeper's record cannot
    /// be read within its hold, kept for its hold whatever its keeper, is not.
    /// </summary>
    [Fact]
    public async Task TheSweep_LeavesAJournalWhoseRecordsCannotBeRead_RemovingOnADefiniteAnswerAlone()
    {
        using var rig = new Rig(journalFiles: inner => new InOrder(inner, reversed: false), home: true);
        var longAgo = rig.Clock.GetUtcNow().UtcDateTime - TimeSpan.FromHours(1);

        rig.Kept("keeper-unread", Held("keeper-unread"), new HostRunProcess(5201, Processes.Stamp(5201), Boot));
        rig.Kept("keeper-within", Held("keeper-within"), new HostRunProcess(5205, Processes.Stamp(5205), Boot));
        rig.Kept("request-unread", Held("request-unread"), new HostRunProcess(5202, Processes.Stamp(5202), Boot));
        rig.Journal.BeginServed("served-unread", new HostRunProcess(5203, Processes.Stamp(5203), Boot), Token);
        rig.Kept("ended", Held("ended"), new HostRunProcess(5204, Processes.Stamp(5204), Boot));
        rig.Rewrite("keeper-unread", "keeper.json", record => record["processId"] = "5201");
        rig.Rewrite("keeper-within", "keeper.json", record => record["processId"] = "5205");
        rig.Rewrite("request-unread", "request.json", record => record["holdSeconds"] = "30");
        rig.Rewrite("served-unread", "served.json", record => record["processId"] = "5203");

        foreach (var nonce in (string[])["keeper-unread", "request-unread", "served-unread", "ended"])
        {
            rig.Touch(nonce, longAgo);
        }

        rig.Touch("keeper-within");

        await rig.Held.SweepAsync();

        string Shown(string path) => "~" + path[rig.Root.Path.Length..];
        string KeptLine(string nonce, string untold, string record, string file, string member)
            => $"{HostAgentProtocol.CommandName}: WARN - the journal of the run '{nonce}', '{Shown(rig.Journal.DirectoryOf(nonce))}', is kept: {untold} "
                + $"cannot be told - {record} could not be read: '{Shown(rig.Journal.PathOf(nonce, file))}' holds '{member}' as text, where a whole number, 0 or "
                + "more, is read; it may be removed once nothing of that run runs";

        Assert.Equal(["keeper-unread", "keeper-within", "request-unread", "served-unread"], rig.Journal.Nonces().Order(StringComparer.Ordinal));
        Assert.Equal(
            [
                KeptLine("keeper-unread", "whether its keeper runs", "its keeper's record", "keeper.json", "processId"),
                KeptLine("request-unread", "how long its machine may come back for it", "its request's hold", "request.json", "holdSeconds"),
                KeptLine("served-unread", "whether the agent serving or preparing it runs", "its agent's record", "served.json", "processId"),
            ],
            Lines(rig.Said));
    }

    /// <summary>
    /// A journal that cannot be removed - a file of it held elsewhere - is kept, by whichever removal meets it: of a run whose
    /// keeper would not start, of one whose machine left before it started, of one taken up whose keeper never started, of
    /// one acknowledged, of one not held once served, and the sweep's. Each is said once, where the host's upkeep is told,
    /// with where it is and why - the host's home written as <c>~</c> - and that the sweep removes it later; and what the
    /// agent was doing ends as it would have, never as a defect.
    /// </summary>
    [Theory]
    [InlineData("refused", HarnessExit.HostUnavailable)]
    [InlineData("left", HarnessExit.Cancelled)]
    [InlineData("never started", HarnessExit.Success)]
    [InlineData("acknowledged", HarnessExit.Success)]
    [InlineData("served", HarnessExit.Success)]
    [InlineData("swept", HarnessExit.Success)]
    public async Task AJournalThatCannotBeRemoved_IsKeptForTheSweep_AndSaid_NeverADefect(string where, int expected)
    {
        const string nonce = "n-65";
        Rig rig = null!;
        rig = new Rig(
            onStart: _ =>
            {
                rig.Write(nonce, HostRunJournal.OutputFile, HostAgentProtocol.StartedLine(nonce));
                rig.Write(nonce, HostRunJournal.ErrorFile, HostAgentProtocol.StartedLine(nonce), HostAgentProtocol.CompletionLine(nonce, HarnessExit.Success));
            },
            startRaises: where == "refused" ? new ProgramStartException("dssharness", "'dssharness' could not be started: The file cannot be accessed by the system.") : null,
            journalFiles: inner => new RefusingRemoval(inner),
            home: true);
        using var owned = rig;
        var (output, error) = (new StringWriter(), new StringWriter());

        var code = where switch
        {
            "refused" => await rig.Held.RelayAsync(Held(nonce), new Open(), output, error, Token),
            "left" => await rig.Held.RelayAsync(Held(nonce), Input(), output, error, Token),
            "never started" => await NeverStartedAsync(),
            "acknowledged" => await rig.Service().ServeAsync(
                Input(Request(Held(nonce)), HostAgentProtocol.ControlLine(nonce, HostRunControl.Ack)),
                output,
                error,
                NeverRun,
                Token),
            "served" => await rig.Service().ServeAsync(
                new BeatingReader(Request(new HostAgentRequest { Kind = HostAgentRequestKind.Run, Nonce = nonce, Directory = rig.Root.Path, Arguments = ["build"], BeatSeconds = 0 })),
                output,
                error,
                (_, _, _, _) => Task.FromResult(HarnessExit.Success),
                Token),
            _ => await SweptAsync(),
        };

        string Shown(string path) => "~" + path[rig.Root.Path.Length..];
        var directory = rig.Journal.DirectoryOf(nonce);

        Assert.Equal(expected, code);
        Assert.True(rig.Journal.Holds(nonce));
        Assert.Equal(
            [
                $"{HostAgentProtocol.CommandName}: WARN - the journal of the run '{nonce}', '{Shown(directory)}', is kept: it could not be removed: "
                    + $"{HeldFromReading.Why(Shown(Path.Combine(directory, HostRunJournal.OutputFile)))}; the host's sweep removes it once nothing of that run runs",
            ],
            Lines(rig.Said));

        // A run not held, whose agent ended, taken up: no keeper of it was ever started.
        async Task<int> NeverStartedAsync()
        {
            rig.Journal.BeginServed(nonce, new HostRunProcess(6001, Processes.Stamp(6001), Boot), Token);
            rig.Identity.Runs(6001, until: () => error.ToString().Contains("the agent of the earlier request to end", StringComparison.Ordinal));

            return await rig.Held.RelayAsync(Resume(nonce, outputRead: 0, errorRead: 0), new Open(), output, error, Token);
        }

        // A run whose keeper ended, nobody having written to its journal for its hold.
        async Task<int> SweptAsync()
        {
            rig.Kept(nonce, Held(nonce), new HostRunProcess(5401, Processes.Stamp(5401), Boot));
            rig.Touch(nonce, rig.Clock.GetUtcNow().UtcDateTime - TimeSpan.FromHours(1));
            await rig.Held.SweepAsync();

            return HarnessExit.Success;
        }
    }

    /// <summary>
    /// A record of a run the journal cannot read is said with where it stands in it, as a file's refusal is
    /// (<see cref="DssHarness.Core.Json.JsonRefusal.Said"/>): a request whose list holds none names the item and the list,
    /// read from the record's stream as it is. Red where it was said by the reading's words alone.
    /// </summary>
    [Fact]
    public void ARecordOfARunTheJournalCannotRead_IsSaidWithWhereItStands()
    {
        using var rig = new Rig();

        rig.Journal.Begin("broken", Held("broken"), Preparing(5304), Token);

        var request = rig.Journal.PathOf("broken", "request.json");

        File.WriteAllText(request, """{"kind":"run","nonce":"broken","directory":"/r","arguments":[null]}""");

        var unreadable = Assert.IsType<HostRunRecord<HostAgentRequest>.Unreadable>(rig.Journal.Request("broken"));

        Assert.Equal(
            $"'{request}' is no record this build reads: Item 0 of a list is null; a list in this file cannot contain null. (at $.arguments, line 1)",
            unreadable.Why);
    }

    /// <summary>
    /// The sweep reads a run's hold alone from its request, so a journal another build began - its request carrying a member
    /// this build does not read, and so unreadable whole - is judged as any other: removed once nobody has written to it for
    /// its hold, its keeper ended, or recorded as starting by an agent that has ended, and kept within its hold - never taken
    /// for one of no hold - nothing said of it.
    /// </summary>
    [Fact]
    public async Task TheSweep_ReadsAJournalsHoldAlone_SoOneAnotherBuildBegan_IsRemovedOnceItsHoldHasPassed()
    {
        using var rig = new Rig();
        var now = rig.Clock.GetUtcNow().UtcDateTime;

        rig.Kept("passed", Held("passed", hold: 30), new HostRunProcess(5301, Processes.Stamp(5301), Boot));
        rig.Kept("within", Held("within", hold: 30), new HostRunProcess(5302, Processes.Stamp(5302), Boot));
        rig.Journal.Begin("starting", Held("starting", hold: 30), Preparing(5303), Token);
        rig.Journal.RecordStart("starting", Preparing(5303), keeper: null);

        foreach (var nonce in (string[])["passed", "within", "starting"])
        {
            // As a build that writes a member this one does not read began it.
            var request = rig.Journal.PathOf(nonce, "request.json");
            File.WriteAllText(request, "{\"retired\":true," + File.ReadAllText(request)[1..]);
        }

        rig.Touch("passed", now - TimeSpan.FromSeconds(30));
        rig.Touch("within", now - TimeSpan.FromSeconds(29));
        rig.Touch("starting", now - TimeSpan.FromSeconds(30));

        await rig.Held.SweepAsync();

        Assert.Equal(["within"], rig.Journal.Nonces());
        Assert.IsType<HostRunRecord<HostAgentRequest>.Unreadable>(rig.Journal.Request("within"));
        Assert.DoesNotContain("is kept", rig.Said.ToString(), StringComparison.Ordinal);
    }

    /// <summary>
    /// A journal whose run's hold cannot be read - its request held by another process, or naming no hold of whole seconds -
    /// is kept however long nobody wrote to it, its keeper ended: a hold taken for none would remove an ended run's result
    /// inside its hold, and the run would be started again. It is said, with why, where the journal is - the host's home
    /// written as <c>~</c> - and that it may be removed once nothing of that run runs, where the host's upkeep is told.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheSweep_KeepsAJournalWhoseHoldCannotBeRead_SayingWhy(bool held)
    {
        using var rig = new Rig(journalFiles: inner => held ? new HeldFromReading(inner, "request.json", of: "unread") : inner, home: true);
        rig.Kept("unread", Held("unread", hold: 30), new HostRunProcess(5401, Processes.Stamp(5401), Boot));

        if (!held)
        {
            rig.Rewrite("unread", "request.json", record => record["holdSeconds"] = "30");
        }

        rig.Touch("unread", rig.Clock.GetUtcNow().UtcDateTime - TimeSpan.FromHours(1));

        await rig.Held.SweepAsync();

        var request = "~" + rig.Journal.PathOf("unread", "request.json")[rig.Root.Path.Length..];
        var why = held ? HeldFromReading.Why(request) : $"'{request}' holds 'holdSeconds' as text, where a whole number, 0 or more, is read";

        Assert.Equal(["unread"], rig.Journal.Nonces());
        Assert.Equal(
            [
                $"{HostAgentProtocol.CommandName}: WARN - the journal of the run 'unread', '~{rig.Journal.DirectoryOf("unread")[rig.Root.Path.Length..]}', is "
                    + $"kept: how long its machine may come back for it cannot be told - its request's hold could not be read: {why}; it may be removed once "
                    + "nothing of that run runs",
            ],
            Lines(rig.Said));
    }

    /// <summary>A request to take up a run that names none, and a held run request whose nonce names no one directory, are refused.</summary>
    [Fact]
    public async Task ARequestNamingNoRunByItsNonce_IsRefused()
    {
        using var rig = new Rig();
        var (output, error) = (new StringWriter(), new StringWriter());

        var resumed = await rig.Held.RelayAsync(new HostAgentRequest { Kind = HostAgentRequestKind.Resume, ResumeOf = "../n" }, Input(), output, error, Token);
        var held = await rig.Held.RelayAsync(Held("n 1"), Input(), output, error, Token);

        Assert.Equal(HarnessExit.UsageError, resumed);
        Assert.Equal(HarnessExit.UsageError, held);
        Assert.Empty(Lines(output));
        Assert.Equal(
            [
                FailureLine.For(HostAgentProtocol.CommandName, "the request to take up a held run names no run by its nonce"),
                FailureLine.For(HostAgentProtocol.CommandName, "the held run request carries no nonce of letters, digits, '-' and '_', so it could not be kept"),
            ],
            Lines(error));
        Assert.Empty(rig.Journal.Nonces());
    }

    /// <summary>A hold below none is refused, as a beat below none is; and a host keeping no held runs refuses one.</summary>
    [Fact]
    public async Task AHoldBelowNone_AndAHeldRunWhereNoneIsKept_AreRefused()
    {
        using var rig = new Rig();
        var (output, error) = (new StringWriter(), new StringWriter());

        var below = await rig.Service().ServeAsync(Input(Request(Held("n-11", hold: -1))), output, error, NeverRun, Token);
        var none = await HostAgentServiceTests.Service().ServeAsync(
            Input(Request(new HostAgentRequest { Kind = HostAgentRequestKind.Resume, ResumeOf = "n-11" })),
            output,
            error,
            NeverRun,
            Token);

        Assert.Equal(HarnessExit.UsageError, below);
        Assert.Equal(HarnessExit.UsageError, none);
        Assert.Empty(Lines(output));
        Assert.Equal(
            [
                FailureLine.For(HostAgentProtocol.CommandName, "the request asks for its run to be held -1 s once its connection ends, and a host holds one 0 s, for not held, or a second or more"),
                FailureLine.For(HostAgentProtocol.CommandName, "this host keeps no held runs"),
            ],
            Lines(error));
        Assert.Empty(rig.Launcher.Started);
    }

    /// <summary>
    /// A request carrying what no request of its kind does - a hold or a cleared build directory on any but a run, a held
    /// run's asker, room or runs left on any but a held run, further requests on any but a run that is not held, the run taken up or the lines read of it on any but a request
    /// to take one up again - or a count of lines read below none, is refused where it is read, each stray named, and
    /// nothing is started; every request a machine that asks as this build does sends carries none.
    /// </summary>
    [Theory]
    [InlineData("resume-held", "the resume request carries 'holdSeconds', which only a run request carries")]
    [InlineData("run-resumes", "the run request carries 'resumeOf', which only a request to take a held run up again carries; and 'outputLinesRead', which only a request to take a held run up again carries")]
    [InlineData("run-unheld", "the run request carries 'asker', which only a held run request carries; and 'room', which only a held run request carries; and 'left', which only a held run request carries")]
    [InlineData("held-further", "the run request carries 'further', which only a run request that is not held carries")]
    [InlineData("info-clears", "the info request carries 'clearBuildDirectory', which only a run request carries")]
    [InlineData("resume-below", "the request says the machine that asked read -1 lines of the run's output and 0 of its errors, and a count of lines read is 0 or more")]
    public async Task ARequestCarryingWhatIsNoRequestsOfItsKind_IsRefused_NamingEachStray(string carried, string why)
    {
        using var rig = new Rig();
        var (output, error) = (new StringWriter(), new StringWriter());
        var request = carried switch
        {
            "resume-held" => new HostAgentRequest { Kind = HostAgentRequestKind.Resume, ResumeOf = "n-12", HoldSeconds = 330 },
            "run-resumes" => new HostAgentRequest { Kind = HostAgentRequestKind.Run, Nonce = "n-12", Directory = Copy, Arguments = ["build"], ResumeOf = "n-11", OutputLinesRead = 4 },
            "run-unheld" => Held("n-12", hold: 0, asker: new HostRunAsker("desk", 4242, "s1"), room: "build", left: ["n-11"]),
            "held-further" => new HostAgentRequest { Kind = HostAgentRequestKind.Run, Nonce = "n-12", Directory = Copy, Arguments = ["build"], HoldSeconds = 330, Further = true },
            "info-clears" => new HostAgentRequest { Kind = HostAgentRequestKind.Info, Nonce = "n-12", ClearBuildDirectory = true },
            "resume-below" => new HostAgentRequest { Kind = HostAgentRequestKind.Resume, ResumeOf = "n-12", OutputLinesRead = -1 },
            _ => throw new ArgumentOutOfRangeException(nameof(carried), carried, "no such request"),
        };

        var exitCode = await rig.Service().ServeAsync(Input(Request(request)), output, error, NeverRun, Token);

        Assert.Equal(HarnessExit.UsageError, exitCode);
        Assert.Empty(Lines(output));
        Assert.Equal([FailureLine.For(HostAgentProtocol.CommandName, why)], Lines(error));
        Assert.Empty(rig.Launcher.Started);
        Assert.Empty(rig.Journal.Nonces());
    }

    /// <summary>
    /// Every request of each kind carries nothing that is not its kind's: those this row builds, and - checked as every row
    /// asking through the scripted host hands one over (<see cref="ScriptedHostCommands"/>) - every request this build's own
    /// builders make.
    /// </summary>
    [Fact]
    public void EveryRequestOfItsKind_CarriesNothingElse()
        => Assert.All(
            [
                Held("n-12", asker: new HostRunAsker("desk", 4242, "s1"), room: "build", left: ["n-11"]),
                Resume("n-12", outputRead: 4, errorRead: 2),
                new HostAgentRequest { Kind = HostAgentRequestKind.Run, Nonce = "n-12", Directory = Copy, Arguments = ["build"], ClearBuildDirectory = true },
                new HostAgentRequest { Kind = HostAgentRequestKind.Run, Nonce = "n-12", Directory = Copy, Arguments = ["build"], Further = true },
                new HostAgentRequest { Kind = HostAgentRequestKind.Info, Nonce = "n-12" },
                new HostAgentRequest { Kind = HostAgentRequestKind.Hold, Nonce = "n-12", HoldAwakeSeconds = 0 },
            ],
            request => Assert.Null(request.Problem()));

    /// <summary>
    /// Every member of a request belongs to the kinds named for it and is refused on every other: a request carrying every
    /// member is refused on each kind, naming exactly the members that are not that kind's, in order; every member a request
    /// is written with is named on some kind; and a beat is, by default, a run's and a take-up's alone.
    /// </summary>
    [Fact]
    public void EveryMemberOfARequest_BelongsToTheKindsNamedForIt_AndIsRefusedOnEveryOther()
    {
        const string InfoOnly = "an info request";
        const string HoldOnly = "a hold request";
        const string RunOrHoldOnly = "a run or hold request";
        const string RunOnly = "a run request";
        const string HeldOnly = "a held run request";
        const string UnheldOnly = "a run request that is not held";
        const string ResumeOnly = "a request to take a held run up again";
        const string BeatingOnly = "a run request or one to take a held run up again";

        string[] looks = ["emulators", "developerEnvironments", "programs", "toolSearchDirectories", "floors", "inDeveloperEnvironments", "spaceAt", "builds"];
        string[] keepsAwake = ["keepAwake", "keepAwakeEnvironment", "keepAwakeDirectories"];
        string[] runs = ["directory", "arguments", "runId", "priority", "shardsAtOnce", "asksForShards", "asksForSlots", "memoryRestSeconds", "waitsForLocks", "diskImageDrive", "machineAdmission", "distributions"];
        string[] helds = ["asker", "room", "left"];
        string[] resumes = ["resumeOf", "outputLinesRead", "errorLinesRead"];

        var strays = new Dictionary<HostAgentRequestKind, (string Member, string Whose)[]>
        {
            [HostAgentRequestKind.Info] =
            [
                ("holdAwakeSeconds", HoldOnly), .. Of(RunOrHoldOnly, keepsAwake), .. Of(RunOnly, runs), ("beatSeconds", BeatingOnly), ("holdSeconds", RunOnly),
                ("clearBuildDirectory", RunOnly), ("further", UnheldOnly), .. Of(HeldOnly, helds), .. Of(ResumeOnly, resumes),
            ],
            [HostAgentRequestKind.Run] = [.. Of(InfoOnly, looks), ("holdAwakeSeconds", HoldOnly), ("further", UnheldOnly), .. Of(ResumeOnly, resumes)],
            [HostAgentRequestKind.Hold] =
            [
                .. Of(InfoOnly, looks), .. Of(RunOnly, runs), ("beatSeconds", BeatingOnly), ("holdSeconds", RunOnly), ("clearBuildDirectory", RunOnly), ("further", UnheldOnly),
                .. Of(HeldOnly, helds), .. Of(ResumeOnly, resumes),
            ],
            [HostAgentRequestKind.Resume] =
            [
                .. Of(InfoOnly, looks), ("holdAwakeSeconds", HoldOnly), .. Of(RunOrHoldOnly, keepsAwake), .. Of(RunOnly, runs),
                ("nonce", "an info, run or hold request"), ("holdSeconds", RunOnly), ("clearBuildDirectory", RunOnly), ("further", UnheldOnly), .. Of(HeldOnly, helds),
            ],
        };

        Assert.All(
            Enum.GetValues<HostAgentRequestKind>(),
            kind => Assert.Equal(
                $"the {JsonNamingPolicy.CamelCase.ConvertName(kind.ToString())} request carries "
                    + string.Join("; and ", strays[kind].Select(stray => $"'{stray.Member}', which only {stray.Whose} carries")),
                Everything(kind).Problem()));

        Assert.Equal(
            typeof(HostAgentRequest).GetProperties()
                .Where(property => property.SetMethod is not null && property.Name is not (nameof(HostAgentRequest.Protocol) or nameof(HostAgentRequest.Kind)))
                .Select(property => JsonNamingPolicy.CamelCase.ConvertName(property.Name))
                .Order(StringComparer.Ordinal),
            strays.Values.SelectMany(kind => kind.Select(stray => stray.Member)).Distinct().Order(StringComparer.Ordinal));

        Assert.Equal(
            [0, HostAgentProtocol.BeatSeconds, 0, HostAgentProtocol.BeatSeconds],
            new[] { HostAgentRequestKind.Info, HostAgentRequestKind.Run, HostAgentRequestKind.Hold, HostAgentRequestKind.Resume }
                .Select(kind => new HostAgentRequest { Kind = kind }.BeatSeconds));

        static IEnumerable<(string Member, string Whose)> Of(string whose, string[] members) => members.Select(member => (member, whose));

        static HostAgentRequest Everything(HostAgentRequestKind kind) => new()
        {
            Kind = kind,
            Emulators = new(StringComparer.OrdinalIgnoreCase)
            {
                ["qemu"] = new DssHarness.Core.Configuration.EmulatorConfig
                {
                    HostOs = "linux",
                    HostProcessor = "x86_64",
                    Processor = "arm64",
                    Witness = new DssHarness.Core.Configuration.EmulatorWitness { Command = ["uname", "-m"], Pattern = "^aarch64$" },
                },
            },
            DeveloperEnvironments = new(StringComparer.OrdinalIgnoreCase) { ["vs"] = new DssHarness.Core.Configuration.DeveloperEnvironmentConfig { Kind = "visualStudio" } },
            Programs = ["cmake"],
            ToolSearchDirectories = new(StringComparer.OrdinalIgnoreCase) { ["linux"] = ["~/bin"] },
            Floors = [new DssHarness.Core.Tools.ToolFloor { Name = "cmake", MinVersion = "3.28.0" }],
            InDeveloperEnvironments = [new DeveloperEnvironmentLook { Name = "vs", Processor = "x64" }],
            SpaceAt = "~/repo",
            Builds = ["~/repo/build/linux-debug"],
            HoldAwakeSeconds = 60,
            KeepAwake = ["caffeinate", "-w", "{pid}"],
            KeepAwakeEnvironment = new() { ["HOST"] = "mac" },
            KeepAwakeDirectories = ["/opt/homebrew/bin"],
            Directory = Copy,
            Arguments = ["build"],
            RunId = "20261205-101500-deadbeef",
            Priority = 2,
            ShardsAtOnce = 3,
            AsksForShards = true,
            AsksForSlots = true,
            MemoryRestSeconds = 15,
            WaitsForLocks = true,
            DiskImageDrive = "C:\\",
            MachineAdmission = new DssHarness.Core.Configuration.AdmissionSettings(),
            Distributions = new(StringComparer.OrdinalIgnoreCase) { ["ubuntu"] = "Ubuntu-24.04" },
            BeatSeconds = 15,
            Nonce = "n-12",
            HoldSeconds = 330,
            ResumeOf = "n-11",
            OutputLinesRead = 4,
            ErrorLinesRead = 2,
            ClearBuildDirectory = true,
            Further = true,
            Asker = new HostRunAsker("desk", 4242, "s1"),
            Room = "build",
            Left = ["n-10"],
        };
    }

    /// <summary>
    /// How long a held run's machine has been away, counted toward its hold: from its away where one was read since
    /// anything else; else from the end of the silence its beat lets pass; nothing before, nor ever without a beat.
    /// </summary>
    [Theory]
    [InlineData(10, 3, 8, 3)]
    [InlineData(10, null, 8, 2)]
    [InlineData(8, null, 8, 0)]
    [InlineData(5, null, 8, 0)]
    [InlineData(100, null, null, 0)]
    [InlineData(100, 0, null, 0)]
    public void HeldFor_CountsFromTheAwayOrTheEndOfTheSilence(int sinceHeard, int? sinceAway, int? silence, int held)
        => Assert.Equal(
            TimeSpan.FromSeconds(held),
            HostAgentService.HeldFor(
                TimeSpan.FromSeconds(sinceHeard),
                sinceAway is { } away ? TimeSpan.FromSeconds(away) : null,
                silence is { } beat ? TimeSpan.FromSeconds(beat) : null));

    /// <summary>
    /// A keeper whose machine went away stops the run once the run's hold has passed from the away - said, and recorded
    /// abandoned - and points the console back at nothing once it is over.
    /// </summary>
    [Fact]
    public async Task AKeeper_StopsTheRunItsMachineLeftForTheHold()
    {
        const string nonce = "k-1";
        using var rig = new Rig();
        var request = Kept(rig, nonce, beat: 0);
        var script = new Script(rig, nonce, [Step.Away, Step.None, Step.None]);
        var consoles = new List<(TextWriter Output, TextWriter Error)>();

        var code = await rig.Service(script.Patience).KeepAsync(nonce, (output, error) => consoles.Add((output, error)), script.RunUntilStopped, script.Signal.Token);

        Assert.Equal(HarnessExit.Cancelled, code);
        Assert.Equal(3, script.Taken);
        Assert.False(script.Overran);
        Assert.Equal([HostAgentProtocol.StartedLine(nonce)], rig.Read(nonce, HostRunJournal.OutputFile));
        Assert.Equal(
            [
                HostAgentProtocol.StartedLine(nonce),
                FailureLine.For(
                    HostAgentProtocol.CommandName,
                    "the machine that asked has gone - its connection to the run ended, and it did not come back for the run within the run's hold of 2 s - so what it started here is stopped"),
                HostAgentProtocol.CompletionLine(nonce, HarnessExit.Cancelled),
            ],
            rig.Read(nonce, HostRunJournal.ErrorFile));
        Assert.Equal(HostRunEnd.Abandonment, Recorded(rig.Journal.End(nonce)));
        Assert.Equal(2, consoles.Count);
        Assert.Same(TextWriter.Null, consoles[^1].Output);
        Assert.Same(TextWriter.Null, consoles[^1].Error);
        Assert.Equal(request.Directory, script.RanIn);
    }

    /// <summary>
    /// A keeper whose machine came back keeps the run past the hold - its back heard as the away's end - and stops it at
    /// once when the machine asks it to, recording nothing abandoned.
    /// </summary>
    [Fact]
    public async Task AKeeper_KeepsTheRunItsMachineCameBackTo_AndStopsItWhenAsked()
    {
        const string nonce = "k-2";
        using var rig = new Rig();
        _ = Kept(rig, nonce, beat: 0);
        var script = new Script(rig, nonce, [Step.Away, Step.Back, Step.None, Step.None, Step.None, Step.Stop]);

        var code = await rig.Service(script.Patience).KeepAsync(nonce, (_, _) => { }, script.RunUntilStopped, script.Signal.Token);

        Assert.Equal(HarnessExit.Cancelled, code);
        Assert.Equal(6, script.Taken);
        Assert.False(script.Overran);
        Assert.Equal(
            [
                HostAgentProtocol.StartedLine(nonce),
                FailureLine.For(HostAgentProtocol.CommandName, "the machine that asked has gone - it asked for this run to stop - so what it started here is stopped"),
                HostAgentProtocol.CompletionLine(nonce, HarnessExit.Cancelled),
            ],
            rig.Read(nonce, HostRunJournal.ErrorFile));
        Assert.IsType<HostRunRecord<HostRunEnd>.Absent>(rig.Journal.End(nonce));
    }

    /// <summary>
    /// A keeper whose run's journal cannot take the record of its stop - the disk full - never writes the stop's completion
    /// line, which a later agent would read as the run's end: it records its defect, told with the record's failure, in the
    /// stop's place once the journal takes it, says that failure in place of the completion line, and ends on the run's own
    /// path in that failure's own code (16), raised as it came. The run here also ends of itself once the keeper has dealt
    /// with the sign (Script.RunUntilStoppedOrUnwatched), so a keeper that lost the record's failure ends too - its completion
    /// line written, red - and never waits for ever on a run nobody stops. Red as well where a stop whose record failed never
    /// reaches the run (Script.StopAsked).
    /// </summary>
    [Fact]
    public async Task AKeeperWhoseJournalRefusesItsAbandonment_RecordsItsDefect_AndEndsInTheRecordsFailure_NeverWithTheStopAsItsResult()
    {
        const string nonce = "k-20";
        using var rig = new Rig(journalFiles: inner => new RefusingWrites(inner, "end.json", times: 1));
        _ = Kept(rig, nonce, beat: 0);
        var script = new Script(rig, nonce, [Step.Away, Step.None, Step.None]);

        var thrown = await Assert.ThrowsAsync<IOException>(
            () => rig.Service(script.Patience).KeepAsync(nonce, (_, _) => { }, script.RunUntilStoppedOrUnwatched, script.Signal.Token));
        var recorded = Recorded(rig.Journal.End(nonce))!.Crash!;

        Assert.Equal("There is not enough space on the disk.", thrown.Message);
        Assert.Equal(3, script.Taken);
        Assert.False(script.Overran);
        Assert.True(script.StopAsked);
        Assert.Equal(
            [
                HostAgentProtocol.StartedLine(nonce),
                FailureLine.For(
                    HostAgentProtocol.CommandName,
                    "the machine that asked has gone - its connection to the run ended, and it did not come back for the run within the run's hold of 2 s - so what it started here is stopped"),
                HostAgentProtocol.UnrecordedStopLine("There is not enough space on the disk"),
            ],
            rig.Read(nonce, HostRunJournal.ErrorFile));
        Assert.Equal("System.IO.IOException: There is not enough space on the disk.", Opening(recorded).Said);
        Assert.StartsWith(recorded, thrown.ToString(), StringComparison.Ordinal);
    }

    /// <summary>
    /// A keeper whose run's journal is past a place the walk cannot see past as it records its stop - no file failure, yet a
    /// record of the stop that failed all the same - still stops the run, records the failure as its defect where the journal
    /// takes that, says it in place of the completion line - in its refusal's words, as the one reader of an end says a place
    /// (KnownCauses.Words) - and raises the place as it came: never the run left running with the place lost, nor the stop as
    /// its result. The run here also ends of itself once the keeper has dealt with the sign
    /// (Script.RunUntilStoppedOrUnwatched), so a keeper that lost the place ends too - its completion line written, red - and
    /// never waits for ever on a run nobody stops. Red as well where a stop whose record failed never reaches the run
    /// (Script.StopAsked).
    /// </summary>
    [Fact]
    public async Task AKeeperWhoseJournalIsUntoldAsItRecordsItsAbandonment_StopsTheRun_AndEndsWithThePlace()
    {
        const string nonce = "k-30";
        var untold = new UntoldPathException("/journals/k-30/end.json", "/journals", UntoldPast.Why);
        using var rig = new Rig(journalFiles: inner => new RefusingWrites(inner, "end.json", times: 1, untold: untold));
        _ = Kept(rig, nonce, beat: 0);
        var script = new Script(rig, nonce, [Step.Away, Step.None, Step.None]);

        var thrown = await Assert.ThrowsAsync<UntoldPathException>(
            () => rig.Service(script.Patience).KeepAsync(nonce, (_, _) => { }, script.RunUntilStoppedOrUnwatched, script.Signal.Token));
        var recorded = Recorded(rig.Journal.End(nonce))!.Crash!;

        Assert.Same(untold, thrown);
        Assert.Equal(3, script.Taken);
        Assert.False(script.Overran);
        Assert.True(script.StopAsked);
        Assert.Equal(
            [
                HostAgentProtocol.StartedLine(nonce),
                FailureLine.For(
                    HostAgentProtocol.CommandName,
                    "the machine that asked has gone - its connection to the run ended, and it did not come back for the run within the run's hold of 2 s - so what it started here is stopped"),
                HostAgentProtocol.UnrecordedStopLine(KnownCauses.Refusal(untold).Message.TrimEnd('.')),
            ],
            rig.Read(nonce, HostRunJournal.ErrorFile));
        Assert.Equal($"{typeof(UntoldPathException).FullName}: {untold.Message}", Opening(recorded).Said);
    }

    /// <summary>
    /// A keeper whose run's journal refuses the record of its stop - past a place the walk cannot see past, or the disk full -
    /// and whose defect, recorded in the stop's place, meets that place too, still stops the run, says in place of the
    /// completion line what the two records met - the record's failure with the place beside it, or the one place both met
    /// said once, as every reader of what was raised together reads a part met again - and ends refused (13) with it, nothing
    /// recorded: never the run left running with the failure lost in a watch nobody awaits, nor the stop's completion line
    /// read as its result. The run here also ends of itself once the keeper has dealt with the sign
    /// (Script.RunUntilStoppedOrUnwatched), so a keeper that lost what was raised ends too and never waits for ever on a run
    /// nobody stops. Red where the stop's one catch takes a file failure or a bare place alone (Gone.BecauseAsync): what the
    /// recorder raises with the place beside it passes that catch, and the keeper ends with the run's completion line. Red as
    /// well where a stop whose record failed never reaches the run (Script.StopAsked).
    /// </summary>
    /// <param name="untoldPast">How many writes of the record the disk refuses before the place is met: none, the place met on every one.</param>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task AKeeperWhoseStopAndItsDefectsRecordBothFail_PastAPlace_StopsTheRun_AndEndsRefusedWithBoth(int untoldPast)
    {
        const string nonce = "k-39";
        var untold = new UntoldPathException("/journals/k-39/end.json", "/journals", UntoldPast.Why);
        using var rig = new Rig(journalFiles: inner => new RefusingWrites(inner, "end.json", untold: untold, untoldPast: untoldPast));
        _ = Kept(rig, nonce, beat: 0);
        var script = new Script(rig, nonce, [Step.Away, Step.None, Step.None]);
        const string full = "There is not enough space on the disk.";
        var said = untoldPast == 0 ? KnownCauses.Refusal(untold).Message : KnownCauses.Then(full, KnownCauses.Refusal(untold).Message);

        var thrown = await Assert.ThrowsAsync<HarnessException>(
            () => rig.Service(script.Patience).KeepAsync(nonce, (_, _) => { }, script.RunUntilStoppedOrUnwatched, script.Signal.Token));

        Assert.Equal((HarnessExit.Refused, said), (thrown.ExitCode, thrown.Message));

        // The place both records met is one part, read once; a full disk and the place are two.
        if (untoldPast == 0)
        {
            Assert.Same(untold, Assert.Single(KnownCauses.EachKept(thrown)));
        }
        else
        {
            Assert.Collection(
                KnownCauses.EachKept(thrown),
                each => Assert.Equal(full, KnownCauses.Meaning(each).Message),
                each => Assert.Same(untold, each));
        }

        Assert.Equal(3, script.Taken);
        Assert.False(script.Overran);
        Assert.True(script.StopAsked);
        Assert.Equal(
            [
                HostAgentProtocol.StartedLine(nonce),
                FailureLine.For(
                    HostAgentProtocol.CommandName,
                    "the machine that asked has gone - its connection to the run ended, and it did not come back for the run within the run's hold of 2 s - so what it started here is stopped"),
                HostAgentProtocol.UnrecordedStopLine(said.TrimEnd('.')),
            ],
            rig.Read(nonce, HostRunJournal.ErrorFile));
        Assert.IsType<HostRunRecord<HostRunEnd>.Absent>(rig.Journal.End(nonce));
    }

    /// <summary>
    /// A keeper whose run is stopped once nobody came back for it, and whose record of that stop meets a defect as it is made,
    /// ends raising that defect as it came, recorded as its defect where the journal takes that, and says it in place of the
    /// completion line, as the one reader of an end says a defect (KnownCauses.Words): never the defect lost in a watch nobody
    /// awaits, nor the stop's completion line read as the run's result. The run here also ends of itself once the keeper has
    /// dealt with the sign (Script.RunUntilStoppedOrUnwatched), so a keeper that lost the defect ends too - its completion
    /// line written, red - and never waits for ever on a run nobody stops. Red where the stop's one catch lets a defect pass
    /// (Gone.BecauseAsync). Red as well where a stop whose record failed never reaches the run (Script.StopAsked).
    /// </summary>
    [Fact]
    public async Task AKeeperWhoseStopsRecordMeetsADefect_EndsRaisingIt_RecordedAndSaid_NeverWithTheStopAsItsResult()
    {
        const string nonce = "k-41";
        var defect = new InvalidOperationException("the record's defect");
        using var rig = new Rig(journalFiles: inner => new RefusingWrites(inner, "end.json", times: 1, defect: defect));
        _ = Kept(rig, nonce, beat: 0);
        var script = new Script(rig, nonce, [Step.Away, Step.None, Step.None]);

        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(
            () => rig.Service(script.Patience).KeepAsync(nonce, (_, _) => { }, script.RunUntilStoppedOrUnwatched, script.Signal.Token));

        Assert.Same(defect, thrown);
        Assert.Equal(3, script.Taken);
        Assert.False(script.Overran);
        Assert.True(script.StopAsked);
        Assert.Equal(
            [
                HostAgentProtocol.StartedLine(nonce),
                FailureLine.For(
                    HostAgentProtocol.CommandName,
                    "the machine that asked has gone - its connection to the run ended, and it did not come back for the run within the run's hold of 2 s - so what it started here is stopped"),
                HostAgentProtocol.UnrecordedStopLine("Unexpected InvalidOperationException: the record's defect"),
            ],
            rig.Read(nonce, HostRunJournal.ErrorFile));
        Assert.Equal("System.InvalidOperationException: the record's defect", Opening(Recorded(rig.Journal.End(nonce))!.Crash!).Said);
    }

    /// <summary>
    /// A keeper this host stops, whose record of that stop meets a defect as it is made, ends by its last resort as that
    /// defect (70) - the defect said in place of the completion line, as the one reader of an end says it, and recorded as the keeper's defect by the time the
    /// agent asks to end, as the process then ends - and raises it as it came: never the defect lost in a task nobody awaits
    /// while the stop's completion line is said as the run's result, nor left unrecorded. Red where the stop's one catch
    /// lets a defect pass (Gone.BecauseAsync), and where the stop's record records nothing for a defect (HostRunRecorder.Abandon).
    /// </summary>
    [Fact]
    public async Task AKeeperStoppedByItsHost_WhoseStopsRecordMeetsADefect_EndsAsThatDefect_RecordedAndSaid()
    {
        const string nonce = "k-42";
        var defect = new InvalidOperationException("the record's defect");
        using var rig = new Rig(journalFiles: inner => new RefusingWrites(inner, "end.json", times: 1, defect: defect));
        _ = Kept(rig, nonce, beat: 0);
        HostRunRecord<HostRunEnd>? atTheEnd = null;
        var lastResort = new RecordingLastResort { OnEnd = _ => atTheEnd = rig.Journal.End(nonce) };
        var script = new Script(rig, nonce, [Step.Signalled]);
        var release = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);

        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(
            () => rig.Service(script.Patience, lastResort).KeepAsync(nonce, (_, _) => { }, (_, _, _, _) => release.Task, script.Signal.Token));

        Assert.Same(defect, thrown);
        Assert.Equal(HarnessExit.InternalError, await lastResort.Ended);
        Assert.Equal(
            [
                HostAgentProtocol.StartedLine(nonce),
                FailureLine.For(
                    HostAgentProtocol.CommandName,
                    $"what the request started here was cancelled - this host stopped the run's keeper - and this agent was stopped before it had stopped: {lastResort.Found}, "
                    + "and this process ends"),
                HostAgentProtocol.UnrecordedStopLine("Unexpected InvalidOperationException: the record's defect"),
            ],
            rig.Read(nonce, HostRunJournal.ErrorFile));
        Assert.Equal("System.InvalidOperationException: the record's defect", Opening(Recorded(atTheEnd!)!.Crash!).Said);

        // The run, which never heard its stop, answers once the row is done with it.
        release.SetResult(HarnessExit.Success);
    }

    /// <summary>
    /// A keeper whose record of its stop meets a defect as it is made, and whose defect's record in its place then meets a
    /// place the walk cannot see past, ends raising the two together as the defect they are (70), and says them in place of
    /// the completion line in the words the one reader of an end gives them - the defect as the session says one, the place in
    /// its refusal's words after it (KnownCauses.Words) - never .NET's words for the type they were raised together as, which
    /// a later agent would carry into its report; the two recorded together as the keeper's defect where the journal then
    /// takes that. The run here ends of itself once the keeper has dealt with the sign (Script.RunUntilStoppedOrUnwatched).
    /// Red where the stop's line takes the words of what was raised as it was raised (Gone.LineOf). Red as well where a stop
    /// whose record failed never reaches the run (Script.StopAsked).
    /// </summary>
    [Fact]
    public async Task AKeeperWhoseStopsRecordMeetsADefect_AndItsDefectsRecordAPlace_SaysBothInTheOneReadersWords()
    {
        const string nonce = "k-43";
        var defect = new InvalidOperationException("the record's defect");
        var untold = new UntoldPathException("/journals/k-43/end.json", "/journals", UntoldPast.Why);
        using var rig = new Rig(journalFiles: inner => new RefusingWrites(
            inner, "end.json", times: 2, untold: untold, untoldPast: 1, defect: defect));
        _ = Kept(rig, nonce, beat: 0);
        var script = new Script(rig, nonce, [Step.Away, Step.None, Step.None]);

        var thrown = await Assert.ThrowsAsync<AggregateException>(
            () => rig.Service(script.Patience).KeepAsync(nonce, (_, _) => { }, script.RunUntilStoppedOrUnwatched, script.Signal.Token));

        Assert.Collection(KnownCauses.EachKept(thrown), each => Assert.Same(defect, each), each => Assert.Same(untold, each));
        Assert.Equal((HarnessExit.InternalError, true), (KnownCauses.MeaningAmong(thrown).ExitCode, KnownCauses.MeaningAmong(thrown).Defect));
        Assert.Equal(3, script.Taken);
        Assert.False(script.Overran);
        Assert.True(script.StopAsked);
        Assert.Equal(
            [
                HostAgentProtocol.StartedLine(nonce),
                FailureLine.For(
                    HostAgentProtocol.CommandName,
                    "the machine that asked has gone - its connection to the run ended, and it did not come back for the run within the run's hold of 2 s - so what it started here is stopped"),
                HostAgentProtocol.UnrecordedStopLine(
                    KnownCauses.Then("Unexpected InvalidOperationException: the record's defect", KnownCauses.Refusal(untold).Message).TrimEnd('.')),
            ],
            rig.Read(nonce, HostRunJournal.ErrorFile));
        Assert.StartsWith($"{typeof(AggregateException).FullName}: {thrown.Message}", Opening(Recorded(rig.Journal.End(nonce))!.Crash!).Said, StringComparison.Ordinal);
    }

    /// <summary>
    /// A keeper whose journal refuses the record of its stop - the disk full - and whose defect's record in its place then
    /// meets a defect as it is made, ends raising the two together as the defect they are (70), the record's failure first and
    /// the defect beside it, and says both in place of the completion line: never the record's failure lost behind the defect
    /// its record met, nor that defect behind it. The two are recorded together as the keeper's defect where the journal then
    /// takes that. The run here ends of itself once the keeper has dealt with the sign (Script.RunUntilStoppedOrUnwatched).
    /// Red where only a place met as an end is recorded is raised beside that end (HostRunRecorder.RecordedBeside). Red as
    /// well where a stop whose record failed never reaches the run (Script.StopAsked).
    /// </summary>
    [Fact]
    public async Task AKeeperWhoseStopsRecordFails_AndItsDefectsRecordMeetsADefect_EndsWithBoth_NeitherLostBehindTheOther()
    {
        const string nonce = "k-44";
        var defect = new InvalidOperationException("the defect record's defect");
        using var rig = new Rig(journalFiles: inner => new RefusingWrites(
            inner, "end.json", times: 2, defect: defect, defectPast: 1));
        _ = Kept(rig, nonce, beat: 0);
        var script = new Script(rig, nonce, [Step.Away, Step.None, Step.None]);
        const string full = "There is not enough space on the disk.";

        var thrown = await Assert.ThrowsAsync<AggregateException>(
            () => rig.Service(script.Patience).KeepAsync(nonce, (_, _) => { }, script.RunUntilStoppedOrUnwatched, script.Signal.Token));

        Assert.Collection(
            KnownCauses.EachKept(thrown),
            each => Assert.Equal(full, Assert.IsType<IOException>(each).Message),
            each => Assert.Same(defect, each));
        Assert.Equal((HarnessExit.InternalError, true), (KnownCauses.MeaningAmong(thrown).ExitCode, KnownCauses.MeaningAmong(thrown).Defect));
        Assert.Equal(3, script.Taken);
        Assert.False(script.Overran);
        Assert.True(script.StopAsked);
        Assert.Equal(
            [
                HostAgentProtocol.StartedLine(nonce),
                FailureLine.For(
                    HostAgentProtocol.CommandName,
                    "the machine that asked has gone - its connection to the run ended, and it did not come back for the run within the run's hold of 2 s - so what it started here is stopped"),
                HostAgentProtocol.UnrecordedStopLine(KnownCauses.Then(full, "Unexpected InvalidOperationException: the defect record's defect").TrimEnd('.')),
            ],
            rig.Read(nonce, HostRunJournal.ErrorFile));
        Assert.StartsWith($"{typeof(AggregateException).FullName}: {thrown.Message}", Opening(Recorded(rig.Journal.End(nonce))!.Crash!).Said, StringComparison.Ordinal);
    }

    /// <summary>
    /// A held run whose abandonment its journal cannot record, its path past a place the walk cannot see past, is recorded
    /// as its keeper's defect where the journal takes that - as one the disk refused is - so the stop never stands as the
    /// run's end; and the place is raised as it came.
    /// </summary>
    [Fact]
    public void AnAbandonmentPastAnUntoldPlace_IsRecordedAsTheKeepersDefect_AndRaisesThePlace()
    {
        const string nonce = "k-31";
        var untold = new UntoldPathException("/journals/k-31/end.json", "/journals", UntoldPast.Why);
        using var rig = new Rig(journalFiles: inner => new RefusingWrites(inner, "end.json", times: 1, untold: untold));
        _ = Kept(rig, nonce, beat: 0);

        Assert.Same(untold, Assert.Throws<UntoldPathException>(() => rig.Held.Recorder(nonce).Abandon()));
        Assert.Equal($"{typeof(UntoldPathException).FullName}: {untold.Message}", Opening(Recorded(rig.Journal.End(nonce))!.Crash!).Said);
    }

    /// <summary>
    /// A held run whose abandonment the disk refused, and whose keeper's defect, recorded in its place, meets a place the walk
    /// cannot see past, raises the record's failure with the place beside it, never the place alone in its place: read by the
    /// one reader of an end as refused (13), as the place decides, which the stop's one catch takes so - the service then
    /// stopping the run, saying both on the stop's line and ending refused with both (k-39). Red where the defect is recorded
    /// by its words alone, the place raised in the failure's place (HostRunRecorder.Abandon).
    /// </summary>
    [Fact]
    public void AnAbandonmentTheDiskRefused_WhoseDefectsRecordMeetsAnUntoldPlace_RaisesTheRecordsFailureWithThePlaceBesideIt()
    {
        const string nonce = "k-38";
        var untold = new UntoldPathException("/journals/k-38/end.json", "/journals", UntoldPast.Why);
        using var rig = new Rig(journalFiles: inner => new RefusingWrites(inner, "end.json", untold: untold, untoldPast: 1));
        _ = Kept(rig, nonce, beat: 0);

        var thrown = Record.Exception(() => rig.Held.Recorder(nonce).Abandon());

        Assert.NotNull(thrown);
        Assert.Collection(
            KnownCauses.EachKept(thrown),
            each => Assert.Equal("There is not enough space on the disk.", Assert.IsType<IOException>(each).Message),
            each => Assert.Same(untold, each));
        Assert.Equal((false, HarnessExit.Refused), (KnownCauses.MeaningAmong(thrown).Defect, KnownCauses.MeaningAmong(thrown).ExitCode));
        Assert.IsType<HostRunRecord<HostRunEnd>.Absent>(rig.Journal.End(nonce));
    }

    /// <summary>
    /// A run's journal begun by the agent that serves it, whose record of the agent is past a place the walk cannot see
    /// past, is removed as one whose record could not be written is: nothing of it is left being begun, and the place is
    /// raised as it came.
    /// </summary>
    [Fact]
    public void AServedRunWhoseRecordIsUntold_LeavesNothingBegun_AndRaisesThePlace()
    {
        const string nonce = "q-30";
        var untold = new UntoldPathException("/journals/q-30/served.json", "/journals", UntoldPast.Why);
        using var rig = new Rig(journalFiles: inner => new RefusingWrites(inner, "served.json", untold: untold));

        Assert.Same(untold, Assert.Throws<UntoldPathException>(() => rig.Held.Serving(nonce, Token)));
        Assert.Empty(rig.Journal.Begun());
        Assert.False(rig.Journal.Holds(nonce));
    }

    /// <summary>
    /// A run's journal - the record of an agent serving a run not held, or a held run's as its relay begins it - whose move
    /// into place, or whose first record's put in place as it is made, waits on a holder when the agent is asked to stop ends
    /// as asked: the wait is handed the agent's stop, which ends it, the stop raised, and what was begun removed - nothing of
    /// it under the run's name nor being begun, and nothing started. Red where the journal's move, or its record's put in
    /// place, is handed a wait no stop of the agent's ends (HostRunJournal.Made and HostRunJournal.Write, by
    /// HostAgentService.ServeAsync through HostHeldRuns.Serving, and by HostHeldRuns.RelayAsync), or where a stop leaves
    /// what was begun (HostHeldRuns.Begin).
    /// </summary>
    /// <param name="relayed">Whether the journal is a held run's, begun by its relay, rather than a served run's record.</param>
    /// <param name="held">The wait the stop comes in: the journal's move into place, or its first record's put in place.</param>
    [Theory]
    [InlineData(false, nameof(IFileSystem.MoveDirectoryAsync))]
    [InlineData(true, nameof(IFileSystem.MoveDirectoryAsync))]
    [InlineData(false, nameof(IFileSystem.WriteAtomicIntoExisting))]
    [InlineData(true, nameof(IFileSystem.WriteAtomicIntoExisting))]
    public async Task AJournalWhoseMoveIntoPlaceWaitsOnAHolder_EndsWhenItsAgentIsAskedToStop_NothingOfItLeft(bool relayed, string held)
    {
        const string nonce = "q-31";
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Token);
        StoppedWhileHeld? files = null;
        using var rig = new Rig(journalFiles: inner => files = new StoppedWhileHeld(inner, held, stop));
        var moved = held == nameof(IFileSystem.MoveDirectoryAsync);

        var ended = relayed
            ? await Record.ExceptionAsync(() => rig.Held.RelayAsync(Held(nonce), new Open(), new StringWriter(), new StringWriter(), stop.Token))
            : await Record.ExceptionAsync(() => rig.Service().ServeAsync(
                new BeatingReader(Request(new HostAgentRequest { Kind = HostAgentRequestKind.Run, Nonce = nonce, Directory = rig.Root.Path, Arguments = ["build"], BeatSeconds = 0 })),
                new StringWriter(),
                new StringWriter(),
                NeverRun,
                stop.Token));

        Assert.IsAssignableFrom<OperationCanceledException>(ended);
        Assert.Equal(
            (moved ? rig.Journal.DirectoryOf(nonce) : "served.json", true),
            (moved ? files!.Held : Path.GetFileName(files!.Held), files.Stopped));
        Assert.Empty(rig.Journal.Begun());
        Assert.False(rig.Journal.Holds(nonce));
        Assert.Empty(rig.Launcher.Started);
    }

    /// <summary>
    /// A held run's journal whose move into place waits on a holder when the machine that asked has stopped the run, or
    /// left, ends as every later wait of its relay does: the move's wait is handed the relay's own end - the machine's stop
    /// or leaving, beside the agent's stop - which ends it, what was begun removed, and the relay ends said as a run that
    /// machine stopped or left before it was started - nothing of it under the run's name nor being begun, and nothing
    /// started. Red where the journal's begin is handed the agent's stop alone, which the machine's never reaches
    /// (HostHeldRuns.RelayAsync).
    /// </summary>
    /// <param name="stops">Whether the machine that asked wrote the run's stop, rather than leaving.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AHeldRunsJournalWhoseMoveWaitsOnAHolder_EndsWhenItsMachineStopsOrLeaves_NothingOfItLeft(bool stops)
    {
        const string nonce = "q-32";

        // The machine's stop, or its input's end, is read as the relay begins, before the journal is: the double's own stop
        // is nobody's, so only a wait handed the machine's end is ended at the hold.
        using var nobodys = new CancellationTokenSource();
        StoppedWhileHeld? files = null;
        using var rig = new Rig(journalFiles: inner => files = new StoppedWhileHeld(inner, nameof(IFileSystem.MoveDirectoryAsync), nobodys));
        var (output, error) = (new StringWriter(), new StringWriter());

        var code = await rig.Held.RelayAsync(
            Held(nonce),
            stops ? Input(HostAgentProtocol.ControlLine(nonce, HostRunControl.Stop)) : Input(),
            output,
            error,
            Token);

        Assert.Equal(HarnessExit.Cancelled, code);
        Assert.Equal((rig.Journal.DirectoryOf(nonce), true), (files!.Held, files.Stopped));
        Assert.Equal([HostAgentProtocol.StartedLine(nonce)], Lines(output));
        Assert.Equal(
            [
                HostAgentProtocol.StartedLine(nonce),
                $"{HostAgentProtocol.CommandName}: the machine that asked {(stops ? "stopped the run" : "left")} before it was started here, so nothing of it was",
            ],
            Lines(error));
        Assert.Empty(rig.Journal.Begun());
        Assert.False(rig.Journal.Holds(nonce));
        Assert.Empty(rig.Launcher.Started);
    }

    /// <summary>
    /// A keeper whose run's journal refuses every record of its end - the stop's, then the defect's - while the run answers
    /// its stop, tells why on the run's error stream all the same, in place of the completion line, where a relay attached
    /// hands it on - a path under the host's home in it written as <c>~</c>, as every line the host tells another machine is;
    /// and records no end, never the stop as the run's result. The run here also ends of itself once the keeper has dealt with
    /// the sign (Script.RunUntilStoppedOrUnwatched), so a keeper that lost the record's failure ends too - its completion line
    /// written, red - and never waits for ever on a run nobody stops. Red as well where a stop whose record failed never
    /// reaches the run (Script.StopAsked).
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AKeeperWhoseJournalRefusesEveryRecordOfItsEnd_SaysWhyOnTheRunsErrorStream(bool held)
    {
        const string nonce = "k-22";
        using var rig = new Rig(journalFiles: inner => new RefusingWrites(inner, "end.json", held: held));
        _ = Kept(rig, nonce, beat: 0);
        var script = new Script(rig, nonce, [Step.Away, Step.None, Step.None]);
        var end = rig.Journal.PathOf(nonce, "end.json");

        var thrown = await Assert.ThrowsAsync<IOException>(
            () => rig.Service(script.Patience, home: true).KeepAsync(nonce, (_, _) => { }, script.RunUntilStoppedOrUnwatched, script.Signal.Token));

        Assert.Equal(held ? HeldFromReading.Why(end) + "." : "There is not enough space on the disk.", thrown.Message);
        Assert.False(script.Overran);
        Assert.True(script.StopAsked);
        Assert.Equal(
            [
                HostAgentProtocol.StartedLine(nonce),
                FailureLine.For(
                    HostAgentProtocol.CommandName,
                    "the machine that asked has gone - its connection to the run ended, and it did not come back for the run within the run's hold of 2 s - so what it started here is stopped"),
                HostAgentProtocol.UnrecordedStopLine(held ? HeldFromReading.Why("~" + end[rig.Root.Path.Length..]) : "There is not enough space on the disk"),
            ],
            rig.Read(nonce, HostRunJournal.ErrorFile));
        Assert.IsType<HostRunRecord<HostRunEnd>.Absent>(rig.Journal.End(nonce));
    }

    /// <summary>
    /// A run whose keeper stopped it and could not record the stop - nor its own defect - is gone, to start again: the agent
    /// asked for it says why before it answers so, from what the keeper said on the run's error stream, and removes the
    /// journal.
    /// </summary>
    [Fact]
    public async Task ARunWhoseKeeperStoppedItUnrecorded_IsGone_TheTakeUpNamingWhy()
    {
        const string nonce = "n-35";
        using var rig = new Rig();
        rig.Kept(nonce, Held(nonce), new HostRunProcess(Keeper, Processes.Stamp(Keeper), Boot));
        rig.Write(nonce, HostRunJournal.ErrorFile, HostAgentProtocol.StartedLine(nonce));
        rig.Write(nonce, HostRunJournal.ErrorFile, HostAgentProtocol.UnrecordedStopLine("There is not enough space on the disk"));
        rig.Touch(nonce);
        var (output, error) = (new StringWriter(), new StringWriter());

        var code = await rig.Held.RelayAsync(Resume(nonce, outputRead: 0, errorRead: 1), Input(), output, error, Token);

        Assert.Equal(HarnessExit.Success, code);
        Assert.Equal([HostAgentProtocol.StartedLine(nonce), HostAgentProtocol.ResumedLine(nonce, HostRunState.Gone)], Lines(output));
        Assert.Equal(
            [
                HostAgentProtocol.StartedLine(nonce),
                $"{HostAgentProtocol.CommandName}: the run's keeper stopped it, and its stop could not be recorded, so it is gone: There is not enough space on the disk",
                HostAgentProtocol.ResumedLine(nonce, HostRunState.Gone),
            ],
            Lines(error));
        Assert.False(rig.Journal.Holds(nonce));
    }

    /// <summary>
    /// A keeper this host stops, whose run's journal cannot take the record of the stop, ends by its last resort as a defect:
    /// the record's failure said in place of the completion line - a path under the host's home in it written as <c>~</c>,
    /// as every line the host tells another machine is - and the keeper's defect recorded with it - recorded by the time the
    /// agent asks to end, as the process then ends, never by what would catch the failure after.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AKeeperStoppedByItsHost_WhoseJournalRefusesTheRecord_EndsAsADefect_SayingWhy(bool held)
    {
        const string nonce = "k-21";
        using var rig = new Rig(journalFiles: inner => new RefusingWrites(inner, "end.json", times: 1, held: held));
        _ = Kept(rig, nonce, beat: 0);
        HostRunRecord<HostRunEnd>? atTheEnd = null;
        var lastResort = new RecordingLastResort { OnEnd = _ => atTheEnd = rig.Journal.End(nonce) };
        var script = new Script(rig, nonce, [Step.Signalled]);
        var release = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var end = rig.Journal.PathOf(nonce, "end.json");

        var thrown = await Assert.ThrowsAsync<IOException>(
            () => rig.Service(script.Patience, lastResort, home: true).KeepAsync(nonce, (_, _) => { }, (_, _, _, _) => release.Task, script.Signal.Token));

        Assert.Equal(held ? HeldFromReading.Why(end) + "." : "There is not enough space on the disk.", thrown.Message);
        Assert.Equal(HarnessExit.InternalError, await lastResort.Ended);
        Assert.Equal(
            [
                HostAgentProtocol.StartedLine(nonce),
                FailureLine.For(
                    HostAgentProtocol.CommandName,
                    $"what the request started here was cancelled - this host stopped the run's keeper - and this agent was stopped before it had stopped: {lastResort.Found}, "
                    + "and this process ends"),
                FailureLine.For(
                    HostAgentProtocol.CommandName,
                    "the run's stop could not be recorded, so it is no result of the run's: "
                    + (held ? HeldFromReading.Why("~" + end[rig.Root.Path.Length..]) : "There is not enough space on the disk")),
            ],
            rig.Read(nonce, HostRunJournal.ErrorFile));
        Assert.Equal($"System.IO.IOException: {thrown.Message}", Opening(Recorded(atTheEnd!)!.Crash!).Said);

        // The run, which never heard its stop, answers once the row is done with it.
        release.SetResult(HarnessExit.Success);
    }

    /// <summary>
    /// A keeper hears each beat as its machine still there, and once the beat falls silent - no relay having said the
    /// machine away - counts the hold from the end of the silence the beat lets pass.
    /// </summary>
    [Fact]
    public async Task AKeeper_CountsTheHoldFromTheEndOfItsBeatsSilence()
    {
        const string nonce = "k-3";
        using var rig = new Rig();
        _ = Kept(rig, nonce, beat: 1);
        var script = new Script(rig, nonce, [Step.Beat, Step.Beat, Step.Beat, .. Enumerable.Repeat(Step.None, 10)]);

        var code = await rig.Service(script.Patience).KeepAsync(nonce, (_, _) => { }, script.RunUntilStopped, script.Signal.Token);

        Assert.Equal(HarnessExit.Cancelled, code);
        Assert.Equal(13, script.Taken);
        Assert.False(script.Overran);
        Assert.Equal(
            [
                HostAgentProtocol.StartedLine(nonce),
                FailureLine.For(
                    HostAgentProtocol.CommandName,
                    "the machine that asked has gone - it wrote nothing on the input it holds open for 8 s, where it writes a beat while it is there, nor came back for "
                    + "the run within the run's hold of 2 s after - so what it started here is stopped"),
                HostAgentProtocol.CompletionLine(nonce, HarnessExit.Cancelled),
            ],
            rig.Read(nonce, HostRunJournal.ErrorFile));
        Assert.Equal(HostRunEnd.Abandonment, Recorded(rig.Journal.End(nonce)));
    }

    /// <summary>
    /// A keeper hands each answer its run's input carries to the run, as an agent serving the run does: what a sharded leg
    /// learns how many of its shards it may run by. The answer is read before the stop that follows it, so the run was told
    /// by the time the keeper ends - looked at then, never waited for.
    /// </summary>
    [Fact]
    public async Task AKeeper_HandsEachAnswerToItsRun()
    {
        const string nonce = "k-7";
        using var rig = new Rig();
        _ = Kept(rig, nonce, beat: 0);
        var script = new Script(rig, nonce, [Step.Asked, Step.Answer, Step.Stop]);

        var code = await rig.Service(script.Patience).KeepAsync(nonce, (_, _) => { }, script.RunAsking, script.Signal.Token);

        Assert.Equal(HarnessExit.Cancelled, code);
        Assert.Equal(3, script.Taken);
        Assert.False(script.Overran);
        Assert.True(script.Told!.IsCompletedSuccessfully);
        Assert.Equal("3", await script.Told);
    }

    /// <summary>
    /// A keeper this host stops records the run abandoned - what it reports answers nobody - and ends it as an agent
    /// stopped ends a run that does not stop: by its last resort, said.
    /// </summary>
    [Fact]
    public async Task AKeeperStoppedByItsHost_RecordsTheRunAbandoned()
    {
        const string nonce = "k-4";
        using var rig = new Rig();
        _ = Kept(rig, nonce, beat: 0);
        var lastResort = new RecordingLastResort();
        var script = new Script(rig, nonce, [Step.Signalled]);
        var release = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);

        var code = await rig.Service(script.Patience, lastResort).KeepAsync(nonce, (_, _) => { }, (_, _, _, _) => release.Task, script.Signal.Token);

        Assert.Equal(HarnessExit.Cancelled, code);
        Assert.Equal(1, script.Taken);
        Assert.False(script.Overran);
        Assert.Equal(HarnessExit.Cancelled, await lastResort.Ended);
        Assert.Equal(
            [
                HostAgentProtocol.StartedLine(nonce),
                FailureLine.For(
                    HostAgentProtocol.CommandName,
                    $"what the request started here was cancelled - this host stopped the run's keeper - and this agent was stopped before it had stopped: {lastResort.Found}, "
                    + "and this process ends"),
                HostAgentProtocol.CompletionLine(nonce, HarnessExit.Cancelled),
            ],
            rig.Read(nonce, HostRunJournal.ErrorFile));
        Assert.Equal(HostRunEnd.Abandonment, Recorded(rig.Journal.End(nonce)));

        // The run, which never heard its stop, answers once the row is done with it.
        release.SetResult(HarnessExit.Success);
    }

    /// <summary>
    /// A keeper whose serving fails as a defect records it crashed, with all it said as the keeper caught it - its type and
    /// message, then the frame it was thrown in and every frame up to the keeper's - and lets it go on: the defect, rethrown,
    /// only goes on from what was recorded.
    /// </summary>
    [Fact]
    public async Task AKeeperFailingAsADefect_RecordsTheRunCrashed()
    {
        const string nonce = "k-5";
        using var rig = new Rig();
        _ = Kept(rig, nonce, beat: 0);
        var script = Script.Still(rig, nonce);

        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(
            () => rig.Service(script.Patience).KeepAsync(nonce, (_, _) => { }, FailAsADefect, script.Signal.Token));
        var recorded = Recorded(rig.Journal.End(nonce))!.Crash!;

        Assert.Equal("the defect", thrown.Message);
        Assert.Equal(
            ("System.InvalidOperationException: the defect",
                "   at DssHarness.Tests.HostHeldRunsTests.FailAsADefect(String command, String[] arguments, Dispatch dispatch, CancellationToken cancellationToken)"),
            Opening(recorded));
        Assert.StartsWith(recorded, thrown.ToString(), StringComparison.Ordinal);
    }

    /// <summary>
    /// A keeper whose console cannot be put back as it ends still lets go of the run's streams, and says so beside what ended it -
    /// its own defect, or the run's own end, in its own code where it did not succeed, else in the failure's (16). Red where the
    /// two are done one after the other in a finally (HostAgentService.KeepAsync): the console's failure hid what ended the
    /// keeper, and the streams stayed held for as long as its process ran; where a run that succeeded is not said to have; and
    /// where what the way out met is recorded as the keeper's defect, which a run that passed would then be read as.
    /// </summary>
    /// <param name="answers">What the run answers; none where its serving fails as a defect.</param>
    [Theory]
    [InlineData(null)]
    [InlineData(3)]
    [InlineData(HarnessExit.Success)]
    public async Task AKeeperWhoseConsoleCannotBePutBack_LetsTheStreamsGo_AndSaysBothEnds(int? answers)
    {
        const string nonce = "k-20";
        const string met = "The console could not be put back.";
        using var rig = new Rig();
        _ = Kept(rig, nonce, beat: 0);
        var script = Script.Still(rig, nonce);

        var thrown = await Record.ExceptionAsync(() => rig.Service(script.Patience).KeepAsync(
            nonce,
            (output, error) =>
            {
                if (ReferenceEquals(output, TextWriter.Null))
                {
                    throw new IOException(met);
                }
            },
            answers is { } code ? (_, _, _, _) => Task.FromResult(code) : FailAsADefect,
            script.Signal.Token));

        string[] said = answers switch
        {
            null => ["the defect", met],
            _ => [$"The held run '{nonce}' ended with {answers}. Then, met beside it: {met}"],
        };

        Assert.Equal(said, KnownCauses.EachKept(thrown!).Select(each => each.Message));

        if (answers is { } ended)
        {
            Assert.Equal(ended == HarnessExit.Success ? HarnessExit.FileFailed : ended, Assert.IsType<HarnessException>(thrown).ExitCode);
            Assert.IsType<HostRunRecord<HostRunEnd>.Absent>(rig.Journal.End(nonce));
        }

        // Let go of: each stream is opened again at once, its one writer's claim on it free.
        foreach (var stream in new[] { HostRunJournal.OutputFile, HostRunJournal.ErrorFile })
        {
            new PhysicalFileSystem(FilePermissionsFactory.Create()).OpenForAppend(rig.Journal.PathOf(nonce, stream)).Dispose();
        }
    }

    /// <summary>
    /// A defect a keeper meets as it puts its console back, its run answered, is the very one raised, and is recorded crashed,
    /// whole, where the agent relaying the run reads it: the machine that asked keeps the run's verdict and says the defect
    /// beside it. Red where it is raised and recorded nowhere, for nobody reads what the keeper then says; and where it is
    /// handed to the one answer of a failure met on the way out, which refuses a defect with one of its own
    /// (HostAgentService.KeepAsync).
    /// </summary>
    /// <param name="answers">What the run answers.</param>
    [Theory]
    [InlineData(3)]
    [InlineData(HarnessExit.Success)]
    public async Task AKeeperWhoseWayOutMeetsADefect_RecordsItCrashed_AndRaisesItAsItIs(int answers)
    {
        const string nonce = "k-21";
        using var rig = new Rig();
        _ = Kept(rig, nonce, beat: 0);
        var script = Script.Still(rig, nonce);
        var defect = new InvalidOperationException("the console broke");

        var thrown = await Record.ExceptionAsync(() => rig.Service(script.Patience).KeepAsync(
            nonce,
            (output, _) =>
            {
                if (ReferenceEquals(output, TextWriter.Null))
                {
                    throw defect;
                }
            },
            (_, _, _, _) => Task.FromResult(answers),
            script.Signal.Token));

        Assert.Same(defect, thrown);
        Assert.Equal("System.InvalidOperationException: the console broke", Opening(Recorded(rig.Journal.End(nonce))!.Crash!).Item1);

        // Met once the run had reported: its report stands, read as the run's result with the defect after it.
        Assert.True(Recorded(rig.Journal.End(nonce))!.AfterItsReport);
    }

    /// <summary>
    /// A run whose keeper met a defect on its way out once the run had reported - its completion line in its journal - keeps
    /// that report: taken up after its keeper ended, as a machine whose connection was lost takes it up, it is ended and
    /// relayed from where the machine had read, its completion line among it, and the defect is said after it, the relay
    /// ending as the defect (70), so the leg keeps its verdict with the defect beside it - its error stream held from reading
    /// as the defect is recorded among it, for the keeper knows its run reported and reads nothing back. Red where the run is
    /// read crashed, nothing of its report relayed, or its completion line dropped as a crashed run's is
    /// (HostHeldRuns.SettledAsync, Reportable), and where a stream that cannot be read as the defect is recorded is taken for
    /// no report (HostRunRecorder.Crash).
    /// </summary>
    /// <param name="answers">What the run answers.</param>
    /// <param name="errorHeld">Whether the run's error stream is held from reading while its keeper runs.</param>
    [Theory]
    [InlineData(3, false)]
    [InlineData(HarnessExit.Success, false)]
    [InlineData(HarnessExit.Success, true)]
    public async Task ARunTakenUpOnceItsKeepersWayOutMetADefectAfterItsReport_IsRelayedToItsEnd_TheDefectSaidAfterIt(int answers, bool errorHeld)
    {
        const string nonce = "k-22";
        var holding = errorHeld;
        using var rig = new Rig(journalFiles: inner => new HeldFromReading(inner, HostRunJournal.ErrorFile, holding: () => holding));
        _ = Kept(rig, nonce, beat: 0);
        var script = Script.Still(rig, nonce);

        var thrown = await Record.ExceptionAsync(() => rig.Service(script.Patience).KeepAsync(
            nonce,
            (output, _) =>
            {
                if (ReferenceEquals(output, TextWriter.Null))
                {
                    throw new InvalidOperationException("the console broke");
                }
            },
            (_, _, _, _) => Task.FromResult(answers),
            script.Signal.Token));

        // The keeper has ended since, letting go of its stream, and a later agent takes the run up, the machine having read none of it.
        holding = false;
        rig.Journal.RecordKeeper(nonce, new HostRunProcess(Keeper, Processes.Stamp(Keeper), Boot));
        rig.Touch(nonce);
        var (journalOutput, journalError) = (rig.Read(nonce, HostRunJournal.OutputFile), rig.Read(nonce, HostRunJournal.ErrorFile));
        var (output, error) = (new StringWriter(), new StringWriter());

        var code = await rig.Held.RelayAsync(Resume(nonce, outputRead: 0, errorRead: 0), new Open(), output, error, Token);

        Assert.IsType<InvalidOperationException>(thrown);
        Assert.Equal(HostAgentProtocol.CompletionLine(nonce, answers), journalError[^1]);
        Assert.Equal(HarnessExit.InternalError, code);
        Assert.Equal(
            [HostAgentProtocol.StartedLine(nonce), HostAgentProtocol.ResumedLine(nonce, HostRunState.Ended), .. journalOutput.Select(HostAgentProtocol.Framed)],
            Lines(output));
        Assert.Equal(
            [
                HostAgentProtocol.StartedLine(nonce),
                HostAgentProtocol.ResumedLine(nonce, HostRunState.Ended),
                .. journalError.Select(HostAgentProtocol.Framed),
                FailureLine.For(HostAgentProtocol.KeeperCommandName, "the run's keeper failed as a defect: System.InvalidOperationException: the console broke"),
            ],
            Lines(error));
        Assert.True(rig.Journal.Holds(nonce));
    }

    /// <summary>
    /// A run that reported, whose keeper's way out then met a failure that is no defect - a file failure as its console is put
    /// back - is its report: taken up, it is found ended and relayed to its end, every line of it, with no line of a defect,
    /// and never started again - the failure ends the keeper in its own code and records nothing, so nothing is read as the
    /// run's end but its completion line. Red where the way out records whatever it meets as the keeper's defect
    /// (HostRunRecorder.RecordsAsItsDefect): the run that passed is then read as crashed.
    /// </summary>
    /// <param name="answers">What the run answers.</param>
    [Theory]
    [InlineData(3)]
    [InlineData(HarnessExit.Success)]
    public async Task ARunThatReported_WhoseKeepersWayOutMetAFileFailure_IsFoundEnded_NeverStartedAgain(int answers)
    {
        const string nonce = "k-30";
        using var rig = new Rig();
        _ = Kept(rig, nonce, beat: 0);
        var script = Script.Still(rig, nonce);

        var thrown = await Record.ExceptionAsync(() => rig.Service(script.Patience).KeepAsync(
            nonce,
            (output, _) =>
            {
                if (ReferenceEquals(output, TextWriter.Null))
                {
                    throw new IOException("The console could not be put back.");
                }
            },
            (_, _, _, _) => Task.FromResult(answers),
            script.Signal.Token));

        // The keeper has ended since, and a later agent takes the run up, the machine having read none of it.
        rig.Journal.RecordKeeper(nonce, new HostRunProcess(Keeper, Processes.Stamp(Keeper), Boot));
        rig.Touch(nonce);
        var (journalOutput, journalError) = (rig.Read(nonce, HostRunJournal.OutputFile), rig.Read(nonce, HostRunJournal.ErrorFile));
        var (output, error) = (new StringWriter(), new StringWriter());

        var code = await rig.Held.RelayAsync(Resume(nonce, outputRead: 0, errorRead: 0), Input(HostAgentProtocol.ControlLine(nonce, HostRunControl.Ack)), output, error, Token);

        Assert.False(KnownCauses.MeaningAmong(thrown!).Defect);
        Assert.Equal(HostAgentProtocol.CompletionLine(nonce, answers), journalError[^1]);
        Assert.Equal(HarnessExit.Success, code);
        Assert.Equal(
            [HostAgentProtocol.StartedLine(nonce), HostAgentProtocol.ResumedLine(nonce, HostRunState.Ended), .. journalOutput.Select(HostAgentProtocol.Framed), HostAgentProtocol.RelayedLine(nonce)],
            Lines(output));
        Assert.Equal(
            [HostAgentProtocol.StartedLine(nonce), HostAgentProtocol.ResumedLine(nonce, HostRunState.Ended), .. journalError.Select(HostAgentProtocol.Framed)],
            Lines(error));
        Assert.Empty(rig.Launcher.Started);
        Assert.False(rig.Journal.Holds(nonce));
    }

    /// <summary>
    /// A keeper's defect whose record meets a place the walk cannot see past - met in its serving, or on its way out once its
    /// run answered - is raised with that place beside it, never the place in its place: the keeper ends as the defect, the
    /// place carried with it. Red where the place is raised alone, ending the keeper 13 with its defect neither recorded nor
    /// raised (HostRunRecorder.Crash).
    /// </summary>
    /// <param name="wayOut">Whether the defect is met on the keeper's way out, rather than in its serving.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AKeepersDefectWhoseRecordMeetsAnUntoldPlace_IsRaisedWithThePlaceBesideIt(bool wayOut)
    {
        const string nonce = "k-24";
        var untold = new UntoldPathException("/journals/k-24/end.json", "/journals", UntoldPast.Why);
        using var rig = new Rig(journalFiles: inner => new RefusingWrites(inner, "end.json", untold: untold));
        _ = Kept(rig, nonce, beat: 0);
        var script = Script.Still(rig, nonce);
        var defect = new InvalidOperationException("the defect");
        Func<string, string[], Dispatch, CancellationToken, Task<int>> run = wayOut
            ? (_, _, _, _) => Task.FromResult(HarnessExit.Success)
            : (_, _, _, _) => throw defect;

        var thrown = await Record.ExceptionAsync(() => rig.Service(script.Patience).KeepAsync(
            nonce,
            (output, _) =>
            {
                if (wayOut && ReferenceEquals(output, TextWriter.Null))
                {
                    throw defect;
                }
            },
            run,
            script.Signal.Token));

        Assert.NotNull(thrown);
        Assert.Collection(KnownCauses.EachKept(thrown), each => Assert.Same(defect, each), each => Assert.Same(untold, each));
        Assert.Equal((true, HarnessExit.InternalError), (KnownCauses.MeaningAmong(thrown).Defect, KnownCauses.MeaningAmong(thrown).ExitCode));
        Assert.IsType<HostRunRecord<HostRunEnd>.Absent>(rig.Journal.End(nonce));
    }

    /// <summary>
    /// A keeper's defect is recorded with whether its run had reported by then, as the keeper knows it: its completion line
    /// written (HostRunRecorder.Reported), and no abandonment recorded - the completion line of a run abandoned answers nobody,
    /// and a defect met before the line leaves no report to read. Never read back from the journal: a completion line the keeper
    /// never told of is no report, and a stream nobody can read, as the defect is recorded, never decides it. Red where a
    /// report is judged by anything else, the journal's error stream above all (HostRunRecorder.Crash).
    /// </summary>
    /// <param name="reported">Whether the keeper told the recorder its run's completion line was written.</param>
    /// <param name="abandoned">Whether an abandonment was recorded before the defect.</param>
    /// <param name="written">Whether a completion line stands in the run's journal.</param>
    /// <param name="afterItsReport">Whether the defect is recorded as met once the run had reported.</param>
    [Theory]
    [InlineData(false, false, false, false)]
    [InlineData(true, false, true, true)]
    [InlineData(true, true, true, false)]
    [InlineData(false, false, true, false)]
    public void AKeepersDefect_IsRecordedWithWhetherItsRunHadReported(bool reported, bool abandoned, bool written, bool afterItsReport)
    {
        const string nonce = "k-23";
        const string what = "System.InvalidOperationException: the defect";
        using var rig = new Rig(journalFiles: inner => new HeldFromReading(inner, HostRunJournal.ErrorFile));
        rig.Kept(nonce, Held(nonce), new HostRunProcess(Keeper, Processes.Stamp(Keeper), Boot));
        rig.Write(nonce, HostRunJournal.ErrorFile, HostAgentProtocol.StartedLine(nonce));
        var recorder = rig.Held.Recorder(nonce);

        if (abandoned)
        {
            recorder.Abandon();
        }

        if (written)
        {
            rig.Write(nonce, HostRunJournal.ErrorFile, HostAgentProtocol.CompletionLine(nonce, abandoned ? HarnessExit.Cancelled : HarnessExit.Success));
        }

        if (reported)
        {
            recorder.Reported();
        }

        recorder.Crash(what);

        Assert.Equal(HostRunEnd.Crashed(what, afterItsReport), Recorded(rig.Journal.End(nonce)));
    }

    /// <summary>
    /// The first defect a keeper records is its run's end, and stands: a later defect, or a stop, records nothing over it - and
    /// a defect whose record the journal refused is no record, so the next one is recorded. Red where a later record writes
    /// over the first, or where a record that failed is taken for one made (HostRunRecorder).
    /// </summary>
    [Fact]
    public void AKeepersFirstRecordedDefect_Stands_ARecordThatFailedNeverTakenForOne()
    {
        const string nonce = "k-27";
        using var rig = new Rig(journalFiles: inner => new RefusingWrites(inner, "end.json", times: 1));
        rig.Kept(nonce, Held(nonce), new HostRunProcess(Keeper, Processes.Stamp(Keeper), Boot));
        var recorder = rig.Held.Recorder(nonce);

        recorder.Crash("System.InvalidOperationException: refused by the journal");
        Assert.IsType<HostRunRecord<HostRunEnd>.Absent>(rig.Journal.End(nonce));

        recorder.Crash("System.InvalidOperationException: the first recorded");
        recorder.Crash("System.InvalidOperationException: a later one");
        recorder.Abandon();

        Assert.Equal(HostRunEnd.Crashed("System.InvalidOperationException: the first recorded"), Recorded(rig.Journal.End(nonce)));
    }

    /// <summary>
    /// A keeper whose process fails where no catch takes it - on a thread of its own, which ends the process past every
    /// catch - records the defect whole first, where the next agent asked for the run reads it.
    /// </summary>
    [Fact]
    public async Task AKeeperFailingWhereNoCatchTakesIt_RecordsTheDefectWhole()
    {
        const string nonce = "k-8";
        const string what = "System.InvalidOperationException: on a thread of its own\n   at Somewhere()";
        using var rig = new Rig();
        _ = Kept(rig, nonce, beat: 0);
        var script = Script.Still(rig, nonce);

        var code = await rig.Service(script.Patience).KeepAsync(
            nonce,
            (_, _) => { },
            (_, _, _, _) =>
            {
                rig.Failures.Fire(what);
                return Task.FromResult(HarnessExit.Success);
            },
            script.Signal.Token);

        Assert.Equal(HarnessExit.Success, code);
        Assert.Equal(HostRunEnd.Crashed(what), Recorded(rig.Journal.End(nonce)));
    }

    /// <summary>
    /// A failure no catch takes, fired as a keeper's way out runs, is recorded by the keeper's one recorder - the one its
    /// serving and its way out record by (HostHeldRuns.RecordsDefects) - so it is judged by all that recorder knows: after a
    /// run that answered, the run's report stands, the defect said after it; after a serving that failed as a defect, recorded
    /// already, that defect stands, never written over. Red where the watch records through a recorder of its own, which
    /// knows of no report and of no defect recorded (HostAgentService.KeepAsync).
    /// </summary>
    /// <param name="servingFailed">Whether the keeper's serving failed as a defect before its way out ran.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AFailureNoCatchTakesOnAKeepersWayOut_IsJudgedByItsOneRecorder(bool servingFailed)
    {
        const string nonce = "k-33";
        const string what = "System.InvalidOperationException: on a thread of its own\n   at Somewhere()";
        using var rig = new Rig();
        _ = Kept(rig, nonce, beat: 0);
        var script = Script.Still(rig, nonce);
        Func<string, string[], Dispatch, CancellationToken, Task<int>> run = servingFailed
            ? FailAsADefect
            : (_, _, _, _) => Task.FromResult(HarnessExit.Success);

        var thrown = await Record.ExceptionAsync(() => rig.Service(script.Patience).KeepAsync(
            nonce,
            (output, _) =>
            {
                if (ReferenceEquals(output, TextWriter.Null))
                {
                    rig.Failures.Fire(what);
                }
            },
            run,
            script.Signal.Token));

        if (servingFailed)
        {
            Assert.Equal("the defect", Assert.IsType<InvalidOperationException>(thrown).Message);
            Assert.Equal(
                ("System.InvalidOperationException: the defect", false),
                (Opening(Recorded(rig.Journal.End(nonce))!.Crash!).Said, Recorded(rig.Journal.End(nonce))!.AfterItsReport));
        }
        else
        {
            Assert.Null(thrown);
            Assert.Equal(HostRunEnd.Crashed(what, afterItsReport: true), Recorded(rig.Journal.End(nonce)));
        }
    }

    /// <summary>
    /// A keeper that cannot take up its run's journal - its request there and unreadable - records that as its defect,
    /// whole, saying why, where the next agent asked for the run reads it: the run is its keeper's defect, never a run gone
    /// to start again, nor one this host keeps none of.
    /// </summary>
    [Fact]
    public async Task AKeeperThatCannotReadItsRunsRequest_RecordsTheDefect_SayingWhy()
    {
        const string nonce = "k-9";
        using var rig = new Rig(journalFiles: inner => new HeldFromReading(inner, "request.json"));
        _ = Kept(rig, nonce, beat: 0);
        var script = Script.Still(rig, nonce);

        var thrown = await Assert.ThrowsAsync<HarnessException>(
            () => rig.Service(script.Patience).KeepAsync(nonce, (_, _) => { }, NeverRun, script.Signal.Token));
        var recorded = Recorded(rig.Journal.End(nonce))!.Crash!;
        var said = $"the request of the held run '{nonce}' kept on this host cannot be read: {HeldFromReading.Why(rig.Journal.PathOf(nonce, "request.json"))}.";

        Assert.Equal((HarnessExit.InternalError, said), (thrown.ExitCode, thrown.Message));
        Assert.Equal(
            ($"DssHarness.Core.Results.HarnessException: {said}", "   at DssHarness.Core.Hosts.HostHeldRuns.Keep(String nonce)"),
            Opening(recorded));
        Assert.StartsWith(recorded, thrown.ToString(), StringComparison.Ordinal);
    }

    /// <summary>
    /// A keeper whose run's journal cannot take its own record, or open the run's streams - the disk full - ends as the host's
    /// file failure, with the host unavailable: never its defect, nothing recorded of it, so the next agent asked for the run
    /// finds its keeper ended with no end, and the run gone, to start again; the run itself is never run. A stream it opened
    /// before the one refused it lets go of, so nothing of the journal is held by it.
    /// </summary>
    [Theory]
    [InlineData("keeper.json")]
    [InlineData("out.log")]
    [InlineData("err.log")]
    public async Task AKeeperWhoseJournalCannotTakeItsRunUp_EndsAsTheHostsFileFailure_NeverADefect(string refused)
    {
        const string nonce = "k-11";
        using var rig = new Rig(journalFiles: inner => refused == "keeper.json" ? new RefusingWrites(inner, refused) : new RefusingAppends(inner, refused, of: nonce, passing: 0));
        _ = Kept(rig, nonce, beat: 0);
        var script = Script.Still(rig, nonce);

        var thrown = await Assert.ThrowsAsync<HarnessException>(
            () => rig.Service(script.Patience).KeepAsync(nonce, (_, _) => { }, NeverRun, script.Signal.Token));

        Assert.Equal(
            (HarnessExit.HostUnavailable, $"the held run '{nonce}' could not be taken up here - its journal could not take its keeper: There is not enough space on the disk - so it is not run, and the next try finds it gone"),
            (thrown.ExitCode, thrown.Message));
        Assert.IsType<HostRunRecord<HostRunEnd>.Absent>(rig.Journal.End(nonce));
        Assert.Equal(refused != "keeper.json", rig.Journal.Keeper(nonce) is HostRunRecord<HostRunProcess>.Read);

        // Let go of: the run's output is opened again at once, its one writer's claim on it free.
        new PhysicalFileSystem(FilePermissionsFactory.Create()).OpenForAppend(rig.Journal.PathOf(nonce, HostRunJournal.OutputFile)).Dispose();
    }

    /// <summary>
    /// A keeper whose journal cannot take its run up, and whose way out then meets a defect, records that defect crashed: the
    /// journal's failure records nothing a later agent reads as its end, so the defect beside it would be recorded nowhere,
    /// and the run found gone and started again into it. Both are raised, the journal's failure first; the defect makes them
    /// one (70). Red where a way out's defect is recorded only after a run that answered (HostAgentService.KeepAsync).
    /// </summary>
    [Fact]
    public async Task AKeeperWhoseJournalFailedAndWhoseWayOutMeetsADefect_RecordsTheDefectCrashed()
    {
        const string nonce = "k-25";
        using var rig = new Rig(journalFiles: inner => new RefusingWrites(inner, "keeper.json"));
        _ = Kept(rig, nonce, beat: 0);
        var script = Script.Still(rig, nonce);
        var defect = new InvalidOperationException("the console broke");

        var thrown = await Record.ExceptionAsync(() => rig.Service(script.Patience).KeepAsync(
            nonce,
            (output, _) =>
            {
                if (ReferenceEquals(output, TextWriter.Null))
                {
                    throw defect;
                }
            },
            NeverRun,
            script.Signal.Token));

        Assert.NotNull(thrown);
        Assert.Collection(
            KnownCauses.EachKept(thrown),
            each => Assert.Equal(HarnessExit.HostUnavailable, Assert.IsType<HarnessException>(each).ExitCode),
            each => Assert.Same(defect, each));
        Assert.Equal((true, HarnessExit.InternalError), (KnownCauses.MeaningAmong(thrown).Defect, KnownCauses.MeaningAmong(thrown).ExitCode));
        Assert.Equal(
            ("System.InvalidOperationException: the console broke", false),
            (Opening(Recorded(rig.Journal.End(nonce))!.Crash!).Said, Recorded(rig.Journal.End(nonce))!.AfterItsReport));
    }

    /// <summary>
    /// A keeper whose journal could not take its run up, and whose way out then meets a defect, records that defect only where
    /// its journal can still take it: a journal removed before the keeper took the run up is never made again, and one that
    /// refuses the end too takes nothing - either way nothing is recorded, and the run is found gone, to be started again,
    /// as the words of the legs say. The defect is raised all the same, beside the journal's failure.
    /// </summary>
    /// <param name="removed">Whether the journal was removed before the keeper took the run up; else it refuses the end.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AKeepersWayOutDefectItsJournalCannotTake_RecordsNothing_TheRunFoundGone(bool removed)
    {
        const string nonce = "k-36";
        Rig rig = null!;
        rig = new Rig(journalFiles: inner => removed
            ? new Writing(inner, path =>
            {
                if (string.Equals(Path.GetFileName(path), "keeper.json", StringComparison.Ordinal))
                {
                    rig.Journal.Remove(nonce);
                }
            })
            : new RefusingWrites(new RefusingWrites(inner, "keeper.json", times: 1), "end.json"));
        using var owned = rig;
        _ = Kept(rig, nonce, beat: 0);
        var script = Script.Still(rig, nonce);
        var defect = new InvalidOperationException("the console broke");

        var thrown = await Record.ExceptionAsync(() => rig.Service(script.Patience).KeepAsync(
            nonce,
            (output, _) =>
            {
                if (ReferenceEquals(output, TextWriter.Null))
                {
                    throw defect;
                }
            },
            NeverRun,
            script.Signal.Token));

        Assert.NotNull(thrown);
        Assert.Collection(
            KnownCauses.EachKept(thrown),
            each => Assert.Equal(HarnessExit.HostUnavailable, Assert.IsType<HarnessException>(each).ExitCode),
            each => Assert.Same(defect, each));
        Assert.IsType<HostRunRecord<HostRunEnd>.Absent>(rig.Journal.End(nonce));

        if (removed)
        {
            // Nothing of the run is left under its name: the next try finds it gone.
            Assert.False(rig.Journal.Holds(nonce));
            Assert.Empty(rig.Journal.Nonces());
            return;
        }

        // The keeper has ended since, and a later agent takes the run up: no end recorded, no report - gone, to start again.
        rig.Journal.RecordKeeper(nonce, new HostRunProcess(Keeper, Processes.Stamp(Keeper), Boot));
        rig.Touch(nonce);
        var (output, error) = (new StringWriter(), new StringWriter());

        var code = await rig.Held.RelayAsync(Resume(nonce, outputRead: 0, errorRead: 0), Input(), output, error, Token);

        Assert.Equal(HarnessExit.Success, code);
        Assert.Equal([HostAgentProtocol.StartedLine(nonce), HostAgentProtocol.ResumedLine(nonce, HostRunState.Gone)], Lines(output));
        Assert.False(rig.Journal.Holds(nonce));
    }

    /// <summary>
    /// A keeper whose serving fails as a defect, and whose way out then meets another, keeps the serving's recorded: the first
    /// defect is the run's end a later agent reads, and the way out's is raised beside it, never written over it. Red where
    /// the way out records its own over the serving's (HostRunRecorder.Crash).
    /// </summary>
    [Fact]
    public async Task AKeeperWhoseServingAndWayOutEachMeetADefect_KeepsTheServingsRecorded()
    {
        const string nonce = "k-26";
        using var rig = new Rig();
        _ = Kept(rig, nonce, beat: 0);
        var script = Script.Still(rig, nonce);
        var wayOut = new InvalidOperationException("the console broke");

        var thrown = await Record.ExceptionAsync(() => rig.Service(script.Patience).KeepAsync(
            nonce,
            (output, _) =>
            {
                if (ReferenceEquals(output, TextWriter.Null))
                {
                    throw wayOut;
                }
            },
            FailAsADefect,
            script.Signal.Token));

        Assert.NotNull(thrown);
        Assert.Collection(
            KnownCauses.EachKept(thrown),
            each => Assert.Equal("the defect", Assert.IsType<InvalidOperationException>(each).Message),
            each => Assert.Same(wayOut, each));
        Assert.Equal("System.InvalidOperationException: the defect", Opening(Recorded(rig.Journal.End(nonce))!.Crash!).Said);
    }

    /// <summary>
    /// A keeper whose serving fails as a defect the journal cannot take the record of - the disk full, then freed - and whose
    /// way out then meets another, records that one: no defect stands recorded, so the run is the way out's defect, never
    /// found gone with no end and started again into it. Both are raised, the serving's first. Red where the serving's defect
    /// is taken for recorded once it was met, its record's failure swallowed (HostRunRecorder.Crash).
    /// </summary>
    [Fact]
    public async Task AKeeperWhoseServingsDefectTheJournalRefused_RecordsTheDefectItsWayOutMeets()
    {
        const string nonce = "k-28";
        using var rig = new Rig(journalFiles: inner => new RefusingWrites(inner, "end.json", times: 1));
        _ = Kept(rig, nonce, beat: 0);
        var script = Script.Still(rig, nonce);
        var wayOut = new InvalidOperationException("the console broke");

        var thrown = await Record.ExceptionAsync(() => rig.Service(script.Patience).KeepAsync(
            nonce,
            (output, _) =>
            {
                if (ReferenceEquals(output, TextWriter.Null))
                {
                    throw wayOut;
                }
            },
            FailAsADefect,
            script.Signal.Token));

        Assert.NotNull(thrown);
        Assert.Collection(
            KnownCauses.EachKept(thrown),
            each => Assert.Equal("the defect", Assert.IsType<InvalidOperationException>(each).Message),
            each => Assert.Same(wayOut, each));
        Assert.Equal(
            ("System.InvalidOperationException: the console broke", false),
            (Opening(Recorded(rig.Journal.End(nonce))!.Crash!).Said, Recorded(rig.Journal.End(nonce))!.AfterItsReport));
    }

    /// <summary>
    /// A failure is recorded as a keeper's defect exactly where it ends the keeper as one (70), its serving's and its way out's
    /// by one rule (HostRunRecorder.RecordsAsItsDefect): a file failure its serving meets - the disk full as the run's error
    /// stream is written - records nothing and is raised as what it is, so the run is found gone and started again, as one whose
    /// journal could not take its keeper up; and a failure of the keeper's own raised in a defect's code on its way out, after a
    /// run that succeeded, is the defect that code says it is: recorded as it is met, after the run's report, and raised as it
    /// came. Red where the serving records whatever is no stop, or a defect's code is read as none.
    /// </summary>
    /// <param name="wayOut">Whether the failure is met on the keeper's way out, rather than in its serving.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AFailureIsRecordedAsAKeepersDefect_ExactlyWhereItEndsTheKeeperAsOne(bool wayOut)
    {
        const string nonce = "k-29";
        using var rig = new Rig(journalFiles: inner => wayOut ? inner : new FullDisk(inner, HostRunJournal.ErrorFile));
        _ = Kept(rig, nonce, beat: 0);
        var script = Script.Still(rig, nonce);
        var met = new HarnessException(HarnessExit.InternalError, "the console could not be put back");

        var thrown = await Record.ExceptionAsync(() => rig.Service(script.Patience).KeepAsync(
            nonce,
            (output, _) =>
            {
                if (wayOut && ReferenceEquals(output, TextWriter.Null))
                {
                    throw met;
                }
            },
            (_, _, _, _) => Task.FromResult(HarnessExit.Success),
            script.Signal.Token));

        Assert.NotNull(thrown);

        if (wayOut)
        {
            Assert.Same(met, thrown);
            Assert.Equal(
                ("DssHarness.Core.Results.HarnessException: the console could not be put back", true),
                (Opening(Recorded(rig.Journal.End(nonce))!.Crash!).Said, Recorded(rig.Journal.End(nonce))!.AfterItsReport));
        }
        else
        {
            // The stream's failure, and its failing again as the stream is let go of: each a file failure, none a defect.
            Assert.All(KnownCauses.EachKept(thrown), each => Assert.Equal(FullDisk.Refused(rig.Journal.PathOf(nonce, HostRunJournal.ErrorFile)), Assert.IsType<IOException>(each).Message));
            Assert.False(KnownCauses.MeaningAmong(thrown).Defect);
            Assert.IsType<HostRunRecord<HostRunEnd>.Absent>(rig.Journal.End(nonce));
        }
    }

    /// <summary>
    /// A failure of the keeper's own raised in a defect's code (70) is the defect that code says it is, wherever it is raised,
    /// as the one reader of an end reads it (KnownCauses.Meaning): met on its way out after a run that did not succeed, it is
    /// recorded as it is met, after the run's report, and ends the keeper as itself (70), never in the run's code; met in its
    /// serving - a request it cannot read - beside a place its way out meets, it is recorded as it is met and ends the keeper
    /// as the defect (70), both said - never refused (13) with the defect hidden behind the place and recorded nowhere. Red
    /// where an end of this tool's in a defect's code is read as no defect.
    /// </summary>
    /// <param name="beside">Whether the failure is the serving's, a place met beside it on the way out; else the way out's.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AFailureInADefectsCode_IsADefectWhereverItIsRaised_RecordedAsItIsMet_AndBesideAPlaceEndsAsItWithBothSaid(bool beside)
    {
        const string nonce = "k-32";
        using var rig = new Rig(journalFiles: inner => beside ? new HeldFromReading(inner, "request.json") : inner);
        _ = Kept(rig, nonce, beat: 0);
        var script = Script.Still(rig, nonce);
        var met = new HarnessException(HarnessExit.InternalError, "the console could not be put back");
        var untold = new UntoldPathException("/journals/k-32/out.log", "/journals", UntoldPast.Why);

        var thrown = await Record.ExceptionAsync(() => rig.Service(script.Patience).KeepAsync(
            nonce,
            (output, _) =>
            {
                if (ReferenceEquals(output, TextWriter.Null))
                {
                    throw beside ? untold : met;
                }
            },
            (_, _, _, _) => Task.FromResult(3),
            script.Signal.Token));

        var unread = $"the request of the held run '{nonce}' kept on this host cannot be read: {HeldFromReading.Why(rig.Journal.PathOf(nonce, "request.json"))}.";
        var said = beside ? KnownCauses.Then(unread, KnownCauses.Refusal(untold).Message) : met.Message;

        Assert.NotNull(thrown);
        Assert.Equal(
            (HarnessExit.InternalError, true, said),
            (KnownCauses.MeaningAmong(thrown).ExitCode, KnownCauses.MeaningAmong(thrown).Defect, KnownCauses.MeaningAmong(thrown).Message));
        int[] each = beside ? [HarnessExit.InternalError, HarnessExit.Refused] : [HarnessExit.InternalError];

        Assert.Equal(each, KnownCauses.EachKept(thrown).Select(part => KnownCauses.Meaning(part).ExitCode));
        Assert.Equal(
            ($"DssHarness.Core.Results.HarnessException: {(beside ? unread : met.Message)}", !beside),
            (Opening(Recorded(rig.Journal.End(nonce))!.Crash!).Said, Recorded(rig.Journal.End(nonce))!.AfterItsReport));
    }

    /// <summary>
    /// A keeper whose serving fails as a defect the journal cannot take the record of as it is met - the disk full, then
    /// freed - records it as its end whole, once its way out is done: the end means a defect's code and no defect stands
    /// recorded, so the run is that defect, never found gone with no end and started again into it. Red where the end whole
    /// is recorded only where no defect is among it (HostAgentService.KeepAsync's catch of its end whole).
    /// </summary>
    [Fact]
    public async Task AKeeperWhoseServingsDefectTheJournalRefusedAsItWasMet_RecordsItAsItsWholeEnd()
    {
        const string nonce = "k-35";
        using var rig = new Rig(journalFiles: inner => new RefusingWrites(inner, "end.json", times: 1));
        _ = Kept(rig, nonce, beat: 0);
        var script = Script.Still(rig, nonce);

        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(
            () => rig.Service(script.Patience).KeepAsync(nonce, (_, _) => { }, FailAsADefect, script.Signal.Token));

        Assert.Equal("the defect", thrown.Message);
        Assert.Equal(
            ("System.InvalidOperationException: the defect", false),
            (Opening(Recorded(rig.Journal.End(nonce))!.Crash!).Said, Recorded(rig.Journal.End(nonce))!.AfterItsReport));
    }

    /// <summary>
    /// A keeper asked for a run this host does not keep - or for what names no run's journal at all - is refused, and
    /// records nothing.
    /// </summary>
    [Theory]
    [InlineData("k-6")]
    [InlineData("k 6")]
    public async Task AKeeperOfNoRunKeptHere_IsRefused(string nonce)
    {
        using var rig = new Rig();
        var script = Script.Still(rig, nonce);

        var thrown = await Assert.ThrowsAsync<HarnessException>(
            () => rig.Service(script.Patience).KeepAsync(nonce, (_, _) => { }, NeverRun, script.Signal.Token));

        Assert.Equal(HarnessExit.UsageError, thrown.ExitCode);
        Assert.Equal($"no held run '{nonce}' is kept on this host", thrown.Message);
        Assert.Empty(rig.Journal.Nonces());
    }

    /// <summary>
    /// A keeper failing as a defect whose run's journal refuses its end - the disk full - goes on failing as its own defect:
    /// the refusal is never what it raises, and no end is recorded.
    /// </summary>
    [Fact]
    public async Task AKeeperWhoseJournalRefusesItsEnd_FailsAsItsOwnDefect_WithNoEndRecorded()
    {
        const string nonce = "k-10";
        using var rig = new Rig(journalFiles: inner => new RefusingWrites(inner, "end.json"));
        _ = Kept(rig, nonce, beat: 0);
        var script = Script.Still(rig, nonce);

        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(
            () => rig.Service(script.Patience).KeepAsync(nonce, (_, _) => { }, FailAsADefect, script.Signal.Token));

        Assert.Equal("the defect", thrown.Message);
        Assert.IsType<HostRunRecord<HostRunEnd>.Absent>(rig.Journal.End(nonce));
    }

    /// <summary>
    /// A keeper whose process fails before it takes its run up - its session not begun, its services not built - records the
    /// failure whole as its defect, where the machine that asked reads it; one ending first with no failure raised records
    /// what it said of it, or, where it said nothing, its exit code; and a failure no catch took is recorded the same.
    /// </summary>
    [Fact]
    public async Task AKeeperEndedBeforeItTakesItsRunUp_RecordsWhatEndedIt_WhereTheMachineThatAskedReadsIt()
    {
        using var rig = new Rig();
        string[] nonces = ["k-12", "k-13", "k-14", "k-15"];

        foreach (var nonce in nonces)
        {
            _ = Kept(rig, nonce, beat: 0);
        }

        using (var start = new HostKeeperStart(rig.Journal, "k-12", rig.Failures, TextWriter.Null, Token))
        {
            Assert.Equal(HarnessExit.InternalError, await start.RunAsync(FailToBegin));
        }

        using (var start = new HostKeeperStart(rig.Journal, "k-13", rig.Failures, TextWriter.Null, Token))
        {
            Assert.Equal(
                HarnessExit.UsageError,
                await start.RunAsync(() =>
                {
                    start.Said.WriteLine("host-keeper: the user's settings could not be read");
                    return Task.FromResult(HarnessExit.UsageError);
                }));
        }

        using (var start = new HostKeeperStart(rig.Journal, "k-14", rig.Failures, TextWriter.Null, Token))
        {
            Assert.Equal(HarnessExit.InternalError, await start.RunAsync(() => Task.FromResult(HarnessExit.InternalError)));
        }

        using (var start = new HostKeeperStart(rig.Journal, "k-15", rig.Failures, TextWriter.Null, Token))
        {
            rig.Failures.Fire("System.InvalidOperationException: no catch took it");
        }

        var recorded = nonces.Select(nonce => Recorded(rig.Journal.End(nonce))?.Crash).ToList();

        Assert.Equal(
            ("System.InvalidOperationException: the session could not begin", "   at DssHarness.Tests.HostHeldRunsTests.FailToBegin()"),
            Opening(recorded[0]!));
        Assert.Equal(
            [
                "host-keeper: the user's settings could not be read",
                $"it ended (exit {HarnessExit.InternalError}) before it took the run up, and said nothing",
                "System.InvalidOperationException: no catch took it",
            ],
            recorded.Skip(1));
    }

    /// <summary>
    /// A keeper whose failure ends it before it took its run up, and whose journal cannot be told past a place as that
    /// failure is recorded, ends the process as that defect (70) with the place beside it, said last on its own standard
    /// error as its failure line: the defect is never lost behind the place, which alone would end the keeper refused (13)
    /// with its defect neither recorded nor said, nor left to the command line's own handler, which ends it 1 with a stack
    /// frame for its last line. Red where the failure is recorded by its words alone, the place raised in its place, and
    /// where what the work raised leaves the process's work (HostKeeperStart.RunAsync).
    /// </summary>
    [Fact]
    public async Task AKeeperEndedBeforeItTakesItsRunUp_WhoseRecordMeetsAnUntoldPlace_EndsAsItsDefect_ThePlaceSaidBesideIt()
    {
        const string nonce = "k-34";
        var untold = new UntoldPathException("/journals/k-34/end.json", "/journals", UntoldPast.Why);
        using var rig = new Rig(journalFiles: inner => new RefusingWrites(inner, "end.json", untold: untold));
        _ = Kept(rig, nonce, beat: 0);
        using var own = new StringWriter();

        using (var start = new HostKeeperStart(rig.Journal, nonce, rig.Failures, own, Token))
        {
            Assert.Equal(HarnessExit.InternalError, await start.RunAsync(FailToBegin));
        }

        Assert.Equal(
            [
                FailureLine.For(
                    HostAgentProtocol.KeeperCommandName,
                    KnownCauses.Then("Unexpected InvalidOperationException: the session could not begin.", KnownCauses.Refusal(untold).Message)),
            ],
            Lines(own));
        Assert.IsType<HostRunRecord<HostRunEnd>.Absent>(rig.Journal.End(nonce));
    }

    /// <summary>
    /// A keeper whose failure ends it before it took its run up, and whose own standard error refuses its failure line - the
    /// pipe to the agent that started it closed - still ends in the code the one reader of an end gives that failure, a
    /// defect's (70), its defect recorded where the machine that asked reads it: the code says how it ended where nobody reads
    /// that stream any more. Red where the refused line leaves the process's work, which the command line's own handler then
    /// ends 1.
    /// </summary>
    [Fact]
    public async Task AKeeperEndedBeforeItTakesItsRunUp_WhoseOwnStandardErrorRefusesItsLine_EndsAsItsDefect_ItsDefectRecorded()
    {
        const string nonce = "k-40";
        using var rig = new Rig();
        _ = Kept(rig, nonce, beat: 0);
        using var own = new ClosedPipe();

        using (var start = new HostKeeperStart(rig.Journal, nonce, rig.Failures, own, Token))
        {
            Assert.Equal(HarnessExit.InternalError, await start.RunAsync(FailToBegin));
        }

        // The failure line was asked of the stream, which refused it.
        Assert.Equal(1, own.Refused);
        Assert.Equal(
            ("System.InvalidOperationException: the session could not begin", "   at DssHarness.Tests.HostHeldRunsTests.FailToBegin()"),
            Opening(Recorded(rig.Journal.End(nonce))!.Crash!));
    }

    /// <summary>
    /// A keeper that ends in an exit code before it took its run up - its services not built, the session refusing it in its
    /// own words, a defect's, or a code with nothing said - and whose journal cannot be told past a place as that end is
    /// recorded, ends the process in the code the one reader of an end gives that end with the place beside it, said last on
    /// its own standard error as its failure line: what ended it is never lost behind the place - a refusal of the run's code
    /// standing beside it, and a defect's (70) the defect it is - nor left to the command line's own handler, which ends the
    /// process 1 with a stack frame for its last line. Red where the end is recorded by its words alone, the place raised in
    /// its place; where a defect's code is read as none (KnownCauses.Meaning), which the place's refusal (13) hides; and
    /// where what recording the end raised leaves the process's work (HostKeeperStart.RunAsync).
    /// </summary>
    /// <param name="code">The exit code the keeper's session ended in.</param>
    /// <param name="said">What the keeper said of it; nothing, where it said nothing.</param>
    [Theory]
    [InlineData(HarnessExit.ConfigInvalid, "host-keeper: the keeper's services could not be built")]
    [InlineData(HarnessExit.UsageError, "")]
    [InlineData(HarnessExit.InternalError, "host-keeper: the keeper's services failed as a defect")]
    [InlineData(HarnessExit.InternalError, "")]
    public async Task AKeeperEndedInAnExitCodeBeforeItTakesItsRunUp_WhoseRecordMeetsAnUntoldPlace_EndsInThatCode_ItsWordsAndThePlaceSaidLast(int code, string said)
    {
        const string nonce = "k-37";
        var untold = new UntoldPathException("/journals/k-37/end.json", "/journals", UntoldPast.Why);
        using var rig = new Rig(journalFiles: inner => new RefusingWrites(inner, "end.json", untold: untold));
        _ = Kept(rig, nonce, beat: 0);
        var words = said.Length > 0 ? said : $"it ended (exit {code}) before it took the run up, and said nothing";
        string[] before = said.Length > 0 ? [said] : [];
        using var own = new StringWriter();

        using (var start = new HostKeeperStart(rig.Journal, nonce, rig.Failures, own, Token))
        {
            Assert.Equal(
                code,
                await start.RunAsync(() =>
                {
                    if (said.Length > 0)
                    {
                        start.Said.WriteLine(said);
                    }

                    return Task.FromResult(code);
                }));
        }

        Assert.Equal(
            [
                .. before,
                FailureLine.For(HostAgentProtocol.KeeperCommandName, KnownCauses.Then(words, KnownCauses.Refusal(untold).Message)),
            ],
            Lines(own));
        Assert.IsType<HostRunRecord<HostRunEnd>.Absent>(rig.Journal.End(nonce));
    }

    /// <summary>
    /// A keeper that took its run up leaves what ends it after that to its service, which records it, and keeps nothing more
    /// of what it says; what this host's stop of a keeper ends before then is no defect, nor is a stop or an end that went
    /// well: nothing is recorded, so the run is found gone and started again, or ended.
    /// </summary>
    [Fact]
    public async Task AKeeperThatTookItsRunUp_OrWasStoppedFirst_RecordsNothingOfItsStart()
    {
        using var rig = new Rig();
        string[] nonces = ["k-16", "k-17", "k-18", "k-19"];

        foreach (var nonce in nonces)
        {
            _ = Kept(rig, nonce, beat: 0);
        }

        using var stopped = new CancellationTokenSource();
        await stopped.CancelAsync();

        using (var start = new HostKeeperStart(rig.Journal, "k-16", rig.Failures, TextWriter.Null, Token))
        {
            start.Said.WriteLine("said before the run was taken up");

            Assert.Equal(
                HarnessExit.InternalError,
                await start.RunAsync(() =>
                {
                    start.TakeUp();
                    rig.Failures.Fire("System.InvalidOperationException: no catch took it");
                    return Task.FromResult(HarnessExit.InternalError);
                }));
            Assert.Equal(HarnessExit.InternalError, await start.RunAsync(() => throw new InvalidOperationException("the defect")));
        }

        using (var start = new HostKeeperStart(rig.Journal, "k-17", rig.Failures, TextWriter.Null, stopped.Token))
        {
            Assert.Equal(HarnessExit.Cancelled, await start.RunAsync(() => Task.FromResult(HarnessExit.Cancelled)));
            rig.Failures.Fire("System.InvalidOperationException: no catch took it");
        }

        using (var start = new HostKeeperStart(rig.Journal, "k-18", rig.Failures, TextWriter.Null, Token))
        {
            Assert.Equal(HarnessExit.Cancelled, await start.RunAsync(() => throw new OperationCanceledException(new CancellationToken(canceled: true))));
        }

        using (var start = new HostKeeperStart(rig.Journal, "k-19", rig.Failures, TextWriter.Null, Token))
        {
            Assert.Equal(HarnessExit.Success, await start.RunAsync(() => Task.FromResult(HarnessExit.Success)));
        }

        Assert.All(nonces, nonce => Assert.IsType<HostRunRecord<HostRunEnd>.Absent>(rig.Journal.End(nonce)));
    }

    /// <summary>
    /// A keeper says all it says while its console is not the run's on its own standard error - before it takes its run up,
    /// which it keeps too, and after, which it keeps none of - so the agent that started it, reading that stream, can tell
    /// what it said last as it ended.
    /// </summary>
    [Fact]
    public async Task AKeeper_SaysAllItSaysOnItsOwnStandardError_BeforeAndAfterItTookItsRunUp()
    {
        using var rig = new Rig();
        _ = Kept(rig, "k-23", beat: 0);
        using var own = new StringWriter();

        using (var start = new HostKeeperStart(rig.Journal, "k-23", rig.Failures, own, Token))
        {
            Assert.Equal(
                HarnessExit.HostUnavailable,
                await start.RunAsync(() =>
                {
                    start.Said.WriteLine("said before the run was taken up");
                    start.TakeUp();
                    start.Said.WriteLine("said once the run could not be taken up");
                    return Task.FromResult(HarnessExit.HostUnavailable);
                }));
        }

        Assert.Equal(["said before the run was taken up", "said once the run could not be taken up"], Lines(own));
        Assert.IsType<HostRunRecord<HostRunEnd>.Absent>(rig.Journal.End("k-23"));
    }

    private static readonly Func<string, string[], Dispatch, CancellationToken, Task<int>> NeverRun =
        (_, _, _, _) => throw new InvalidOperationException("Nothing is run here.");

    /// <summary>A keeper's session that fails as it begins: the frame a recorded failure names as where it was thrown, never inlined away.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Task<int> FailToBegin() => throw new InvalidOperationException("the session could not begin");

    /// <summary>A run that fails as a defect where it is asked: the frame a recorded defect names as where it was thrown, never inlined away.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Task<int> FailAsADefect(string command, string[] arguments, Dispatch dispatch, CancellationToken cancellationToken)
        => throw new InvalidOperationException("the defect");

    /// <summary>
    /// What a recorded defect opens with: its first line - its type and message - and the frame it was thrown in, without
    /// where in the source that frame stands, which a build without symbols does not say.
    /// </summary>
    /// <param name="defect">The defect, as recorded.</param>
    private static (string Said, string Thrown) Opening(string defect)
    {
        var lines = defect.Split('\n');
        var frame = lines[1].TrimEnd('\r');
        var source = frame.IndexOf(" in ", StringComparison.Ordinal);

        return (lines[0].TrimEnd('\r'), source < 0 ? frame : frame[..source]);
    }

    /// <summary>
    /// A held run request of leg <paramref name="leg"/> in <paramref name="directory"/>: asked by <paramref name="asker"/>
    /// into <paramref name="room"/>, naming <paramref name="left"/> as left by its machine, where they are given.
    /// </summary>
    private static HostAgentRequest Held(
        string nonce,
        string leg = "linux-a",
        string directory = Copy,
        int hold = 30,
        HostRunAsker? asker = null,
        string? room = null,
        List<string>? left = null)
        => new()
        {
            Kind = HostAgentRequestKind.Run,
            Nonce = nonce,
            Directory = directory,
            Arguments = ["build", "--legs", leg],
            HoldSeconds = hold,
            Asker = asker,
            Room = room,
            Left = left ?? [],
            BeatSeconds = 0,
        };

    /// <summary>
    /// A request to take <paramref name="nonce"/>'s run up again, from the lines read of each stream: writing a beat every
    /// <paramref name="beat"/> seconds, and none by default - a relay's watch of it passes on the rig's jumping clock.
    /// </summary>
    private static HostAgentRequest Resume(string nonce, long outputRead, long errorRead, int beat = 0)
        => new() { Kind = HostAgentRequestKind.Resume, ResumeOf = nonce, OutputLinesRead = outputRead, ErrorLinesRead = errorRead, BeatSeconds = beat };

    /// <summary>Keeps a run of <paramref name="rig"/>'s for a keeper, held for 2 s, in the rig's own directory.</summary>
    private static HostAgentRequest Kept(Rig rig, string nonce, int beat)
    {
        var request = new HostAgentRequest
        {
            Kind = HostAgentRequestKind.Run,
            Nonce = nonce,
            Directory = rig.Root.Path,
            Arguments = ["build"],
            HoldSeconds = 2,
            BeatSeconds = beat,
        };

        rig.Journal.Begin(nonce, request, Preparing(Agent), Token);
        return request;
    }

    private static string Request(HostAgentRequest request) => JsonSerializer.Serialize(request, HostAgentProtocol.JsonOptions);

    /// <summary>The agent <paramref name="processId"/> preparing a held run, or serving one that is not, as its journal records it.</summary>
    private static HostRunProcess Preparing(int processId) => new(processId, Processes.Stamp(processId), Boot);

    /// <summary>An input that holds <paramref name="lines"/>, then ends.</summary>
    private static StringReader Input(params string[] lines) => new(string.Concat(lines.Select(line => line + "\n")));

    /// <summary>
    /// An input that holds <paramref name="lines"/>, then stays open, silent, until its reading is stopped: a machine still
    /// there, which the relay reading it stops reading as it ends.
    /// </summary>
    private sealed class Open(params string[] lines) : TextReader
    {
        private int _next;

        public override async ValueTask<string?> ReadLineAsync(CancellationToken cancellationToken)
        {
            if (_next < lines.Length)
            {
                return lines[_next++];
            }

            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            return null;
        }
    }

    /// <summary>
    /// An input that stays open, silent, until the row writes a line on it (<see cref="Write"/>) or ends it (<see cref="End"/>):
    /// the relay reading it hears either before the call returns, its reading going on in line, so a row steps it from inside
    /// a wait and never races it. Past its line, it stays open and silent until its reading is stopped.
    /// </summary>
    private sealed class Withheld : TextReader
    {
        private readonly TaskCompletionSource<string?> _first = new();
        private int _reads;

        /// <summary>The machine writes <paramref name="line"/>, once: a later line or end is not heard.</summary>
        public void Write(string line) => _first.TrySetResult(line);

        /// <summary>The machine's input ends, where it wrote nothing before.</summary>
        public void End() => _first.TrySetResult(null);

        public override ValueTask<string?> ReadLineAsync(CancellationToken cancellationToken)
            => Interlocked.Increment(ref _reads) == 1 ? new(_first.Task) : SilentAsync(cancellationToken);

        private static async ValueTask<string?> SilentAsync(CancellationToken cancellationToken)
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            return null;
        }
    }

    /// <summary>Failures no catch took, as a row fires them: each told to every watch not yet ended.</summary>
    private sealed class FiredFailures : IUnhandledFailures
    {
        private readonly List<Action<string>> _watches = [];

        public IDisposable Watch(Action<string> failed)
        {
            lock (_watches)
            {
                _watches.Add(failed);
            }

            return new Unwatched(this, failed);
        }

        /// <summary>Tells every watch of a failure saying <paramref name="what"/>.</summary>
        public void Fire(string what)
        {
            Action<string>[] watching;

            lock (_watches)
            {
                watching = [.. _watches];
            }

            foreach (var failed in watching)
            {
                failed(what);
            }
        }

        private sealed class Unwatched(FiredFailures failures, Action<string> failed) : IDisposable
        {
            public void Dispose()
            {
                lock (failures._watches)
                {
                    failures._watches.Remove(failed);
                }
            }
        }
    }

    /// <summary>
    /// The real file system, but that no file named <paramref name="name"/> can be opened to read: another process holds it -
    /// in the directory named <paramref name="of"/> alone, where one is given, so one run's journal is held and no other's.
    /// </summary>
    /// <remarks>
    /// The first <paramref name="passing"/> opens of it are let through, and the <paramref name="times"/> after them refused -
    /// every one by default - so a read that comes later than others of the same file is the one held; and, where
    /// <paramref name="holding"/> is given, only while it says the file is held, so a read made once the holder let go is let
    /// through, counted or not.
    /// </remarks>
    private sealed class HeldFromReading(IFileSystem inner, string name, string? of = null, int passing = 0, int times = int.MaxValue, Func<bool>? holding = null) : PassThroughFileSystem(inner)
    {
        private int _opened;

        /// <summary>What the refusal to read <paramref name="path"/> says, but its full stop, which a line quoting it drops.</summary>
        public static string Why(string path) => $"The process cannot access the file '{path}' because it is being used by another process";

        public override Stream OpenRead(string path)
            => Held(path) ? throw new IOException(Why(path) + ".") : base.OpenRead(path);

        /// <summary>Whether this open of <paramref name="path"/> is refused: the file's, and among the opens refused.</summary>
        private bool Held(string path)
        {
            if (!string.Equals(Path.GetFileName(path), name, StringComparison.Ordinal)
                || (of is not null && !string.Equals(Path.GetFileName(Path.GetDirectoryName(path)), of, StringComparison.Ordinal))
                || holding?.Invoke() == false)
            {
                return false;
            }

            var opened = Interlocked.Increment(ref _opened);

            return opened > passing && opened - passing <= times;
        }
    }

    /// <summary>The real file system, but that <paramref name="listed"/> is called as each directory's directories are listed: the journals, as the sweep lists them first.</summary>
    private sealed class Listing(IFileSystem inner, Action listed) : PassThroughFileSystem(inner)
    {
        public override IEnumerable<string> EnumerateDirectories(string path)
        {
            listed();
            return base.EnumerateDirectories(path);
        }
    }

    /// <summary>
    /// The real file system, but that <paramref name="first"/> runs once, before the first directory is moved: another agent
    /// doing its work between this one's look and its move - once alone, so what it does through the same journal is not
    /// itself held up.
    /// </summary>
    private sealed class Moving(IFileSystem inner, Action first) : PassThroughFileSystem(inner)
    {
        private int _moved;

        public override Task MoveDirectoryAsync(string source, string destination, CancellationToken cancellationToken)
        {
            if (Interlocked.Increment(ref _moved) == 1)
            {
                first();
            }

            return base.MoveDirectoryAsync(source, destination, cancellationToken);
        }
    }

    /// <summary>
    /// The real file system, but that, while <see cref="Refuses"/>, no directory can be listed: out of this account's reach;
    /// and, while <see cref="Untold"/> is set, the way to every directory listed - or, where <see cref="Removed"/> names one,
    /// to the directory of that name removed - leads past a place the walk could not see past.
    /// </summary>
    private sealed class Unlisted(IFileSystem inner) : PassThroughFileSystem(inner)
    {
        /// <summary>Why a listing is refused, as the refusal says it, its stop dropped.</summary>
        public const string Why = "the directory is out of this account's reach";

        /// <summary>Whether a listing is refused.</summary>
        public bool Refuses { get; set; }

        /// <summary>What a listing, or the removal <see cref="Removed"/> names, raises where the way to it is untold; none where null.</summary>
        public UntoldPathException? Untold { get; set; }

        /// <summary>The name of the one directory whose removal raises <see cref="Untold"/>; every listing raises it where null.</summary>
        public string? Removed { get; set; }

        public override IEnumerable<string> EnumerateDirectories(string path)
            => Untold is { } untold && Removed is null ? throw untold : Refuses ? throw new UnauthorizedAccessException(Why + ".") : base.EnumerateDirectories(path);

        public override void DeleteDirectory(string path)
        {
            if (Untold is { } untold && Removed is { } name && string.Equals(Path.GetFileName(path), name, StringComparison.Ordinal))
            {
                throw untold;
            }

            base.DeleteDirectory(path);
        }
    }

    /// <summary>
    /// The real file system, but that each directory's directories are listed in the order of their names - backwards,
    /// where <paramref name="reversed"/> - whatever order the system lists them in.
    /// </summary>
    private sealed class InOrder(IFileSystem inner, bool reversed) : PassThroughFileSystem(inner)
    {
        public override IEnumerable<string> EnumerateDirectories(string path)
        {
            var listed = base.EnumerateDirectories(path).Order(StringComparer.Ordinal);

            return reversed ? listed.Reverse() : listed;
        }
    }

    /// <summary>
    /// The real file system, but that no file named <paramref name="name"/> can be written: the disk is full - or, where
    /// <paramref name="held"/>, another process holds the file, which the refusal names; or, where <paramref name="untold"/> is
    /// given, where the file leads cannot be told past a place, which is raised - past the first <paramref name="untoldPast"/>
    /// refusals, which the disk refuses; or, where <paramref name="defect"/> is given and no place is raised, that defect, met
    /// as the write is made - past the first <paramref name="defectPast"/> refusals, which the disk refuses.
    /// </summary>
    /// <remarks>
    /// Past its first <paramref name="passing"/> writes, which are let through, the next <paramref name="times"/> are refused,
    /// and every one by default.
    /// </remarks>
    private sealed class RefusingWrites(
        IFileSystem inner,
        string name,
        int times = int.MaxValue,
        bool held = false,
        int passing = 0,
        UntoldPathException? untold = null,
        int untoldPast = 0,
        Exception? defect = null,
        int defectPast = 0) : PassThroughFileSystem(inner)
    {
        private int _written;

        public override void WriteAtomic(string path, Action<Stream> write, CancellationToken cancellationToken)
        {
            Refuse(path);
            base.WriteAtomic(path, write, cancellationToken);
        }

        public override void WriteAtomicIntoExisting(string path, Action<Stream> write, CancellationToken cancellationToken)
        {
            Refuse(path);
            base.WriteAtomicIntoExisting(path, write, cancellationToken);
        }

        private void Refuse(string path)
        {
            if (string.Equals(Path.GetFileName(path), name, StringComparison.Ordinal)
                && Interlocked.Increment(ref _written) - passing is var refused
                && refused > 0
                && refused <= times)
            {
                throw untold is not null && refused > untoldPast
                    ? untold
                    : defect is not null && refused > defectPast
                        ? defect
                        : new IOException(held ? HeldFromReading.Why(path) + "." : "There is not enough space on the disk.");
            }
        }
    }

    /// <summary>
    /// The real file system, but that no directory can be removed: a file of it, its output, held by another process, as
    /// Windows refuses the removal of a file another has open - nothing of it removed.
    /// </summary>
    private sealed class RefusingRemoval(IFileSystem inner) : PassThroughFileSystem(inner)
    {
        public override void DeleteDirectory(string path)
            => throw new IOException(HeldFromReading.Why(Path.Combine(path, HostRunJournal.OutputFile)) + ".");
    }

    /// <summary>
    /// The real file system, but that no file named <paramref name="name"/> in the directory named <paramref name="of"/> can be
    /// opened to append to - the disk is full - past its first <paramref name="passing"/> opens, which are let through.
    /// </summary>
    private sealed class RefusingAppends(IFileSystem inner, string name, string of, int passing) : PassThroughFileSystem(inner)
    {
        private int _opened;

        public override IAppendFile OpenForAppend(string path)
            => string.Equals(Path.GetFileName(path), name, StringComparison.Ordinal)
                && string.Equals(Path.GetFileName(Path.GetDirectoryName(path)), of, StringComparison.Ordinal)
                && Interlocked.Increment(ref _opened) > passing
                    ? throw new IOException("There is not enough space on the disk.")
                    : base.OpenForAppend(path);
    }

    /// <summary>
    /// What <paramref name="record"/> holds where it was read; <see langword="null"/> where it is not there - and a record
    /// there that cannot be read fails the row, saying why.
    /// </summary>
    private static T? Recorded<T>(HostRunRecord<T> record)
        where T : class
        => record switch
        {
            HostRunRecord<T>.Read { Value: var value } => value,
            HostRunRecord<T>.Unreadable { Why: var why } => throw new InvalidOperationException($"a record of the run's journal could not be read: {why}"),
            _ => null,
        };

    private static string[] Lines(StringWriter writer) => Lines(writer.ToString());

    /// <summary>The lines of <paramref name="text"/>, each without its end, however it was ended.</summary>
    private static string[] Lines(string text)
    {
        var lines = text.Split('\n').Select(line => line.TrimEnd('\r')).ToList();

        if (lines[^1].Length == 0)
        {
            lines.RemoveAt(lines.Count - 1);
        }

        return [.. lines];
    }

    /// <summary>What a test's step does to a held run's input, in the time a look of its keeper's waits out.</summary>
    private enum Step
    {
        None,
        Away,
        Back,
        Beat,
        Stop,
        Signalled,

        /// <summary>Waits for the run to have asked its question (<see cref="Script.RunAsking"/>).</summary>
        Asked,

        /// <summary>Writes the answer to the run's question.</summary>
        Answer,
    }

    /// <summary>
    /// The looks of a keeper, stepped by the test: each wait of the keeper's moves the clock by its span and does the step
    /// given for it. A look past the steps before the run is asked to stop is the keeper looking again where the row says it
    /// had stopped the run: its host stops it then (<see cref="Overran"/>), so the row fails on what it finds rather than
    /// waiting without end. The ask is read as the look is made - the run's token cancelled - never by the run's hearing of
    /// it: a cancel's callbacks run on another thread, the keeper's unwind among them, whose first look may come before the
    /// run's is run. Past the steps, once the run is asked to stop, a wait passes only as it is cancelled: the unwind waits
    /// for the run to answer. A script that steps nothing never looks again on its own.
    /// </summary>
    private sealed class Script(Rig rig, string nonce, IReadOnlyList<Step>? steps)
    {
        private readonly TaskCompletionSource _asked = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>Cancelled once the keeper watches the run's input no more (<see cref="HostAgentPatience.Unwatched"/>).</summary>
        private readonly CancellationTokenSource _unwatched = new();
        private int _stepped;
        private int _looks;
        private volatile bool _runStopped;
        private volatile StrongBox<CancellationToken>? _runToken;

        /// <summary>The question a run that asks asks (<see cref="RunAsking"/>).</summary>
        public const string Question = "shards";

        /// <summary>The answer the run that asked was given, once it was.</summary>
        public Task<string>? Told { get; private set; }

        /// <summary>The keeper's host's own stop.</summary>
        public CancellationTokenSource Signal { get; } = new();

        /// <summary>How many of the steps the keeper's waits have taken.</summary>
        public int Taken => Volatile.Read(ref _stepped);

        /// <summary>Whether the keeper looked again past the steps while the run still ran.</summary>
        public bool Overran { get; private set; }

        /// <summary>Where the run was run.</summary>
        public string? RanIn { get; private set; }

        /// <summary>Whether the keeper had cancelled the token it gave the run by the time the run ended: read as it ends.</summary>
        public bool StopAsked { get; private set; }

        public HostAgentPatience Patience => new() { Clock = rig.KeeperClock, Pause = PauseAsync, Unwatched = () => _unwatched.Cancel() };

        /// <summary>A script for a row about no look of the keeper's: its waits pass only as they are cancelled.</summary>
        public static Script Still(Rig rig, string nonce) => new(rig, nonce, null);

        /// <summary>A run that goes on until it is stopped, and answers cancelled then.</summary>
        public Task<int> RunUntilStopped(string directory, string[] arguments, Dispatch dispatch, CancellationToken cancellationToken)
            => RunUntilAsync(directory, stopped: cancellationToken, ended: cancellationToken);

        /// <summary>
        /// A run that goes on until it is stopped (<see cref="RunUntilStopped"/>), or until its keeper watches its input no more
        /// (<see cref="HostAgentPatience.Unwatched"/>) - the sign that stops it dealt with, whatever came of that - and answers
        /// cancelled either way. So a keeper that lost what the record of the stop raised ends, its completion line written,
        /// and one that never stopped the run ends too, <see cref="StopAsked"/> saying so: a row about a record that fails
        /// goes red either way rather than waiting for ever on a run nobody stops. The one such run, for every row whose
        /// keeper stops its run and must fail making the stop's record; each asserts <see cref="StopAsked"/>.
        /// </summary>
        public async Task<int> RunUntilStoppedOrUnwatched(string directory, string[] arguments, Dispatch dispatch, CancellationToken cancellationToken)
        {
            using var either = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _unwatched.Token);

            return await RunUntilAsync(directory, stopped: cancellationToken, ended: either.Token);
        }

        /// <summary>
        /// A run that goes on until <paramref name="ended"/>, and answers cancelled then. What it is asked to stop by is
        /// <paramref name="stopped"/> alone, the token its keeper gave it, which the keeper's looks read
        /// (<see cref="PauseAsync"/>): never one linked to it, cancelled only once a callback has run.
        /// </summary>
        private async Task<int> RunUntilAsync(string directory, CancellationToken stopped, CancellationToken ended)
        {
            RanIn = directory;
            _runToken = new StrongBox<CancellationToken>(stopped);
            using var noted = stopped.Register(() => _runStopped = true);

            try
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, ended);
                return HarnessExit.Success;
            }
            catch (OperationCanceledException)
            {
                StopAsked = stopped.IsCancellationRequested;
                return HarnessExit.Cancelled;
            }
        }

        /// <summary>A run that asks its machine <see cref="Question"/>, then goes on until it is stopped.</summary>
        public Task<int> RunAsking(string directory, string[] arguments, Dispatch dispatch, CancellationToken cancellationToken)
        {
            Told = dispatch.Answers.To(Question);
            _asked.TrySetResult();
            return RunUntilStopped(directory, arguments, dispatch, cancellationToken);
        }

        private Task PauseAsync(TimeSpan span, CancellationToken cancellationToken)
        {
            if (steps is null)
            {
                return Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            }

            var at = Interlocked.Increment(ref _looks) - 1;

            if (at < steps.Count)
            {
                rig.KeeperClock.Advance(span);
                Interlocked.Increment(ref _stepped);

                if (steps[at] == Step.Asked)
                {
                    return _asked.Task.WaitAsync(cancellationToken);
                }

                Take(steps[at]);
                return Task.CompletedTask;
            }

            // Asked to stop is read here, as the look is made: the run's own hearing of it may come later.
            if (!_runStopped && _runToken?.Value.IsCancellationRequested != true)
            {
                Overran = true;
                _runStopped = true;
                Signal.Cancel();
            }

            return Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
        }

        private void Take(Step step)
        {
            switch (step)
            {
                case Step.Away:
                    rig.Write(nonce, HostRunJournal.InputFile, HostAgentProtocol.ControlLine(nonce, HostRunControl.Away));
                    break;
                case Step.Back:
                    rig.Write(nonce, HostRunJournal.InputFile, HostAgentProtocol.ControlLine(nonce, HostRunControl.Back));
                    break;
                case Step.Beat:
                    rig.Write(nonce, HostRunJournal.InputFile, HostAgentProtocol.BeatLine);
                    break;
                case Step.Stop:
                    rig.Write(nonce, HostRunJournal.InputFile, HostAgentProtocol.ControlLine(nonce, HostRunControl.Stop));
                    break;
                case Step.Signalled:
                    _runStopped = true;
                    Signal.Cancel();
                    break;
                case Step.Answer:
                    rig.Write(nonce, HostRunJournal.InputFile, HostAgentProtocol.AnswerLine(nonce, Question, "3"));
                    break;
                case Step.None:
                case Step.Asked:
                    break;
            }
        }
    }

    /// <summary>
    /// A line the keeper writes that, framed as it is relayed, runs longer than the machine that asked is handed a line in is
    /// journalled as lines that framed are at most that many characters - here 29, which leaves 4 for the run's - a
    /// surrogate pair never split between two, and a carriage return before a line feed dropped: what that machine counts is
    /// then the journal's own lines, each reaching it as the one framed line it unframes, so a run taken up from its counts
    /// relays nothing twice and passes nothing over.
    /// </summary>
    [Fact]
    public void ALineLongerThanTheMachineThatAskedIsHandedALineIn_IsJournalledInLinesOfThatLength()
    {
        const string nonce = "n-cut";
        using var rig = new Rig();
        rig.Journal.Begin(nonce, new HostAgentRequest { Kind = HostAgentRequestKind.Run, Nonce = nonce, HoldSeconds = 330 }, Preparing(Agent), Token);

        using (ProcessRunner.LinesHandedOnIn(29))
        using (var writer = rig.Journal.Writer(nonce, HostRunJournal.OutputFile))
        {
            writer.Write("abcdefghij\r\nab\uD83D\uDE00cd\nabc\uD83D\uDE00\nlast");
        }

        Assert.Equal(
            ["abcd", "efgh", "ij", "ab\uD83D\uDE00", "cd", "abc", "\uD83D\uDE00", "last"],
            rig.Read(nonce, HostRunJournal.OutputFile));
    }

    /// <summary>
    /// A reader of a journal's file hands on whole lines only, past those it was told to pass over: a line its writer has not
    /// ended yet waits for its end and is then handed on as the one line it is - never its start as one line and the rest as
    /// another, which the machine that asked would count as two, and so pass a line over when it takes the run up.
    /// </summary>
    [Fact]
    public void AJournalsLines_AreReadWholeOnly()
    {
        const string nonce = "n-whole";
        using var rig = new Rig();
        rig.Journal.Begin(nonce, Held(nonce), Preparing(Agent), Token);
        var path = rig.Journal.PathOf(nonce, HostRunJournal.OutputFile);
        var lines = rig.Journal.Lines(nonce, HostRunJournal.OutputFile, skip: 1);

        File.AppendAllText(path, "passed over\na\nb");

        Assert.Equal(["a"], lines.Next());
        Assert.Empty(lines.Next());

        File.AppendAllText(path, "c\n");

        Assert.Equal(["bc"], lines.Next());
        Assert.Empty(lines.Next());
    }

    /// <summary>
    /// A line appended to a journal's file while another writer holds it - one relay's line, written as another's is - waits
    /// for that writer to let the file go, a look at a time, and is then appended whole after the other's line: the two never
    /// mix, and the line is never dropped as if the input had ended.
    /// </summary>
    [Fact]
    public async Task AnAppendWhileAnotherWriterHoldsTheFile_WaitsForIt_AndIsAppendedWhole()
    {
        const string nonce = "n-append";
        using var rig = new Rig();
        rig.Journal.Begin(nonce, Held(nonce), Preparing(Agent), Token);
        var away = HostAgentProtocol.ControlLine(nonce, HostRunControl.Away);
        var pauses = new List<TimeSpan>();
        var other = new PhysicalFileSystem(FilePermissionsFactory.Create()).OpenForAppend(rig.Journal.PathOf(nonce, HostRunJournal.InputFile));
        var letGo = false;

        try
        {
            // The other writer has written half its line.
            other.AppendFlushed(System.Text.Encoding.UTF8.GetBytes(away[..5]));

            await rig.Journal.AppendAsync(
                nonce,
                HostRunJournal.InputFile,
                HostAgentProtocol.BeatLine,
                (pause, _) =>
                {
                    pauses.Add(pause);
                    Assert.True(pauses.Count <= 2, "the append waited on after the other writer let the file go");

                    // The other writer ends its line and lets the file go while this one waits.
                    if (pauses.Count == 2)
                    {
                        other.AppendFlushed(System.Text.Encoding.UTF8.GetBytes(away[5..] + "\n"));
                        other.Dispose();
                        letGo = true;
                    }

                    return Task.CompletedTask;
                },
                Token);
        }
        finally
        {
            if (!letGo)
            {
                other.Dispose();
            }
        }

        Assert.Equal([Waits.LooksAgainEvery, Waits.LooksAgainEvery], pauses);
        Assert.Equal([away, HostAgentProtocol.BeatLine], rig.Read(nonce, HostRunJournal.InputFile));
    }

    /// <summary>
    /// A host's held runs over a journal in a directory of the test's own: its processes the test's, its boot named, its
    /// keeper started by a launcher that records it - the keeper recording itself as it starts, unless the row says it does
    /// not - and every wait of its own passing at once on a clock that jumps - its
    /// own lines written as they are, or, where <c>home</c> is asked, as a host answering another machine writes them, the
    /// test's own directory as its home.
    /// </summary>
    private sealed class Rig : IDisposable
    {
        public Rig(Action<IReadOnlyList<string>>? onStart = null, string boot = Boot, Exception? startRaises = null, Func<IFileSystem, IFileSystem>? journalFiles = null, bool home = false, bool keeperRecords = true, DetachedEnd? keeperEnds = null, Func<IFileSystem, IFileSystem>? childFiles = null)
        {
            var files = new PhysicalFileSystem(FilePermissionsFactory.Create());
            Rooms = new RoomsOf(files);
            Journal = new HostRunJournal(journalFiles?.Invoke(files) ?? files, () => System.IO.Path.Combine(Root.Path, HostRunJournal.DirectoryName));
            Launcher = new RecordingLauncher
            {
                ProcessId = Keeper,
                OnStart = arguments =>
                {
                    // The keeper records itself first, as its process does as it takes its run up; then what the row has it do.
                    if (keeperRecords)
                    {
                        Journal.RecordKeeper(arguments[^1], new HostRunProcess(Keeper, Identity.StampOf(Keeper), boot));
                    }

                    onStart?.Invoke(arguments);
                },
                Raises = startRaises,
                Ends = keeperEnds,
            };
            var output = new ConsoleHarnessOutput(Said, Said, verbose: false, home ? HostDoubles.HomeAt(Root.Path) : null);
            Held = new HostHeldRuns(
                Journal,
                Launcher,
                Identity,
                new NamedBoot(boot),
                new ChildSessions(childFiles?.Invoke(files) ?? files, Identity, new LeftSessions(new HostPlatform(), new ChildSessionsTests.WithheldTable()), output, new EndedChildSessions()),
                new HostPlaces(Rooms, new HostPlatform()),
                output,
                new HostAgentPatience { Clock = Clock, Pause = (span, cancellationToken) => Task.Delay(span, Clock, cancellationToken) },
                Failures);
        }

        public TempDirectory Root { get; } = new();

        /// <summary>The failures no catch of the keeper's process took, as the row fires them.</summary>
        public FiredFailures Failures { get; } = new();

        public JumpingClock Clock { get; } = new();

        /// <summary>The clock a keeper's own looks are stepped on.</summary>
        public ManualClock KeeperClock { get; } = new();

        public Processes Identity { get; } = new(Agent);

        public StringWriter Said { get; } = new();

        public RecordingLauncher Launcher { get; }

        public HostRunJournal Journal { get; }

        public HostHeldRuns Held { get; }

        /// <summary>The rooms the host's places are in, as the test names them.</summary>
        public RoomsOf Rooms { get; }

        /// <summary>
        /// An agent of this host's, its held runs these - a host of this machine's system whose home is the test's own
        /// directory, where <paramref name="home"/> is asked.
        /// </summary>
        public HostAgentService Service(HostAgentPatience? patience = null, IHostAgentLastResort? lastResort = null, bool home = false)
            => HostAgentServiceTests.Service(
                home: home ? Root.Path : null,
                current: home ? new HostPlatform().Current : PlatformId.Linux,
                patience: patience,
                held: Held,
                lastResort: lastResort ?? new RecordingLastResort { RunningLooks = int.MaxValue });

        /// <summary>
        /// Keeps <paramref name="nonce"/>'s run as the agent that began it, and the keeper it started, leave it: that agent's
        /// record and the keeper's own.
        /// </summary>
        public void Kept(string nonce, HostAgentRequest request, HostRunProcess keeper)
        {
            Journal.Begin(nonce, request, Preparing(Agent), Token);
            Journal.RecordKeeper(nonce, keeper);
        }

        /// <summary>
        /// Writes <paramref name="file"/> of <paramref name="nonce"/>'s journal again, its record as <paramref name="rewrite"/>
        /// changes it: as another build, or a broken one, would have written it.
        /// </summary>
        public void Rewrite(string nonce, string file, Action<JsonObject> rewrite)
        {
            var path = Journal.PathOf(nonce, file);
            var record = JsonDepth.ParseNode(File.ReadAllText(path))!.AsObject();
            rewrite(record);
            File.WriteAllText(path, record.ToJsonString());
        }

        /// <summary>Appends <paramref name="lines"/> to <paramref name="file"/> of <paramref name="nonce"/>'s journal.</summary>
        public void Write(string nonce, string file, params string[] lines)
            => File.AppendAllText(Journal.PathOf(nonce, file), string.Concat(lines.Select(line => line + "\n")));

        /// <summary>The lines of <paramref name="file"/> of <paramref name="nonce"/>'s journal.</summary>
        public string[] Read(string nonce, string file) => Lines(File.ReadAllText(Journal.PathOf(nonce, file)));

        /// <summary>
        /// The whole lines of <paramref name="file"/> of <paramref name="nonce"/>'s journal as a row looks at them while the
        /// relay may write it: read beside its writer, and none where it is gone or held from reading.
        /// </summary>
        public string[] Shared(string nonce, string file)
        {
            var text = TestFiles.Written(Journal.PathOf(nonce, file)) ?? string.Empty;
            var whole = text.LastIndexOf('\n');

            return whole < 0 ? [] : Lines(text[..(whole + 1)]);
        }

        /// <summary>Marks everything of <paramref name="nonce"/>'s journal written at <paramref name="when"/>: now, by the rig's clock, by default.</summary>
        public void Touch(string nonce, DateTime? when = null)
        {
            var at = when ?? Clock.GetUtcNow().UtcDateTime;
            var directory = Journal.DirectoryOf(nonce);

            foreach (var file in Directory.EnumerateFiles(directory))
            {
                File.SetLastWriteTimeUtc(file, at);
            }

            Directory.SetLastWriteTimeUtc(directory, at);
        }

        public void Dispose() => Root.Dispose();
    }

    /// <summary>A writer that tells when the line it waits for has been written to it.</summary>
    private sealed class Relayed(string awaited) : StringWriter(CultureInfo.InvariantCulture)
    {
        private readonly TaskCompletionSource _seen = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>Once the line has been written.</summary>
        public Task Seen => _seen.Task;

        public override async Task WriteLineAsync(string? value)
        {
            await base.WriteLineAsync(value);

            if (string.Equals(value, awaited, StringComparison.Ordinal))
            {
                _seen.TrySetResult();
            }
        }
    }

    /// <summary>
    /// A machine that went as the run's end was said to it: <paramref name="refused"/> cannot be written, and
    /// <paramref name="stopped"/> - the relay's own stop - is cancelled in the same write, so a relay that went on to wait
    /// for an acknowledgement ends through it rather than wait for ever.
    /// </summary>
    private sealed class GoneAtTheEnd(string refused, CancellationTokenSource stopped) : StringWriter(CultureInfo.InvariantCulture)
    {
        public override async Task WriteLineAsync(string? value)
        {
            if (string.Equals(value, refused, StringComparison.Ordinal))
            {
                await stopped.CancelAsync();
                throw new IOException("The pipe is being closed.");
            }

            await base.WriteLineAsync(value);
        }
    }

    /// <summary>
    /// A process's own standard error whose pipe has closed: every write is refused as the system refuses it, each counted
    /// once however the writer splits it.
    /// </summary>
    private sealed class ClosedPipe : TextWriter
    {
        /// <summary>How many writes were refused.</summary>
        public int Refused { get; private set; }

        public override System.Text.Encoding Encoding => System.Text.Encoding.UTF8;

        public override void Write(char value) => Refuse();

        public override void Write(string? value) => Refuse();

        public override void Write(char[] buffer, int index, int count) => Refuse();

        public override void WriteLine(string? value) => Refuse();

        private void Refuse()
        {
            Refused++;
            throw new IOException("The pipe is being closed.");
        }
    }

    /// <summary>An input that ends once <paramref name="ends"/> has: a connection that ends after the run's end was relayed over it.</summary>
    private sealed class EndingOnce(Task ends) : TextReader
    {
        public override async ValueTask<string?> ReadLineAsync(CancellationToken cancellationToken)
        {
            await ends.WaitAsync(cancellationToken);
            return null;
        }
    }

    /// <summary>
    /// The real file system, except that each place's room is the filesystem the test names for the start of its path - and
    /// '/' for any other - measured without asking the machine.
    /// </summary>
    private sealed class RoomsOf(IFileSystem inner) : PassThroughFileSystem(inner)
    {
        /// <summary>Each start of a path, and the filesystem a place under it is on.</summary>
        public Dictionary<string, string> Mounts { get; } = new(StringComparer.Ordinal);

        public override DiskSpace SpaceAt(string path)
            => new(1L << 30, 8L << 30, Mounts.Where(mount => path.StartsWith(mount.Key, StringComparison.Ordinal)).Select(mount => mount.Value).FirstOrDefault() ?? "/");
    }

    /// <summary>A host on the boot named.</summary>
    private sealed class NamedBoot(string? current) : IMachineBoot
    {
        public string? Current => current;
    }

    /// <summary>
    /// The processes of a test's own: the one asking - the agent's own, <paramref name="current"/> - running for good, as the
    /// system says of the process that asks; each other said to run until what the row gives holds as it is looked at - an
    /// event of the row's, never a count of looks - then ended, and what was given told as it ends; none said to run never
    /// running. None is a process of the machine's.
    /// </summary>
    internal sealed class Processes(int current) : IProcessIdentity
    {
        private readonly Lock _gate = new();
        private readonly Dictionary<int, Func<bool>> _until = new() { [current] = static () => false };
        private readonly Dictionary<int, Action> _ended = [];

        public int CurrentId => current;

        public string CurrentMachine => "this-machine";

        public string CurrentSystem => CurrentMachine;

        public string? Current => Stamp(current);

        /// <summary>
        /// Says <paramref name="processId"/> runs until <paramref name="until"/> holds as it is looked at - for good, where none
        /// is given - then ends, telling <paramref name="ended"/>.
        /// </summary>
        public void Runs(int processId, Func<bool>? until = null, Action? ended = null)
        {
            lock (_gate)
            {
                _until[processId] = until ?? (() => false);

                if (ended is not null)
                {
                    _ended[processId] = ended;
                }
            }
        }

        public bool IsAlive(int processId, string? stamp) => (stamp is null || string.Equals(stamp, Stamp(processId), StringComparison.Ordinal)) && Looked(processId);

        public string? StampOf(int processId)
        {
            lock (_gate)
            {
                return _until.ContainsKey(processId) ? Stamp(processId) : null;
            }
        }

        public bool SeesInside(string system, int processId, out IReadOnlyList<int> ids)
        {
            ids = [];

            return false;
        }

        public bool IsSame(int processId, string stamp) => IsAlive(processId, stamp);

        public static string Stamp(int processId) => "stamp-" + processId.ToString(CultureInfo.InvariantCulture);

        private bool Looked(int processId)
        {
            Func<bool>? until;

            lock (_gate)
            {
                if (!_until.TryGetValue(processId, out until))
                {
                    return false;
                }
            }

            // Asked outside the gate: what it reads - a stream, the journal - is the row's, and may look again itself.
            if (!until())
            {
                return true;
            }

            Action? ended;

            lock (_gate)
            {
                if (!_until.Remove(processId))
                {
                    return false;
                }

                _ended.Remove(processId, out ended);
            }

            ended?.Invoke();
            return false;
        }
    }
}
