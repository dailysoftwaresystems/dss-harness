using System.Text.Json;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Json;
using DssHarness.Core.Output;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;
using DssHarness.Core.Runners;
using DssHarness.Core.SetUps;
using DssHarness.Core.Waiting;

namespace DssHarness.Tests;

public sealed partial class SetUpServiceTests
{
    /// <summary>
    /// A typed up whose line builds or runs tests waits for one of the machine's process slots while every one is held, runs
    /// holding it - queued as the set-up and its direction, told the slot's record - and gives it back as the line ends; a
    /// typed down whose line does neither takes none, and is told none.
    /// </summary>
    [Fact]
    public async Task ATypedHeavyLine_WaitsForAProcessSlot_AndHoldsItForItsRun_ALightOneNone()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var (queue, record, other, clock) = HeldByAnother(harness, temp);
        var waits = 0;
        var lines = new LinesSeen(() => string.Join(',', AdmissionKit.Read(MachineDispatchQueue.ProcessPathFor(record)).Select(entry => entry.Leg)));
        var admission = AdmissionKit.Admission(queue, new ScriptedGauge(10), clock, onWait: () =>
        {
            waits++;
            other.Dispose();
        });
        var service = Typed(harness, temp, SetUpLine.Of("dotnet", "build"), lines, admission);

        var up = await service.RunAsync(temp.Path, SetUpDirection.Up, "a", NoInputs, Token);
        var down = await service.RunAsync(temp.Path, SetUpDirection.Down, "a", NoInputs, Token);

        Assert.Equal((0, 0, 1), (Assert.Single(up.Ran).ExitCode, Assert.Single(down.Ran).ExitCode, waits));
        Assert.Equal(
            [("dotnet build", "set-up a up", queue.LocationOf(DispatchClassName.Process)), ("dotnet --info", string.Empty, (string?)null)],
            lines.Seen);
        Assert.Empty(AdmissionKit.Read(MachineDispatchQueue.ProcessPathFor(record)));
    }

    /// <summary>
    /// A typed up whose line builds or runs tests and is given no process slot in the time its rule allows never starts the
    /// line: the command is not-admitted, 7, saying which line and why, and what ran before it - nothing, or a light line
    /// that ran - and what was not run, in its report; the slot it waited for stays its holder's. Red where a refusal after a
    /// line ran drops what ran (SetUpService.RunAsync's Stopped).
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ATypedHeavyLineGivenNoSlot_IsNotAdmitted_SayingWhatRanBeforeIt(bool afterALightOne)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var (queue, record, _, clock) = HeldByAnother(harness, temp);
        var lines = new LinesSeen(() => string.Empty);
        var up = afterALightOne
            ? SetUpLine.Everywhere(SetUpSequence.InOrder([SetUpCommand.Of("dotnet", "--info"), SetUpCommand.Of("dotnet", "build"), SetUpCommand.Of("dotnet", "test")]))
            : SetUpLine.Of("dotnet", "build");
        var service = Typed(harness, temp, up, lines, AdmissionKit.Admission(queue, new ScriptedGauge(10), clock), AdmissionKit.Rule(maxWaitMinutes: 1));

        var report = await service.RunAsync(temp.Path, SetUpDirection.Up, "a", NoInputs, Token);
        var stop = Assert.IsType<SetUpStop>(report.Stop);

        Assert.Equal(LegExit.NotAdmitted, stop.ExitCode);
        Assert.StartsWith("set-up 'a' up command [\"dotnet\", \"build\"] was not let start: not admitted after ", stop.Summary, StringComparison.Ordinal);
        Assert.Contains("waiting for one of this machine's 1 process slot(s), held by ", stop.Summary, StringComparison.Ordinal);
        Assert.EndsWith(
            afterALightOne ? ". [\"dotnet\", \"--info\"] exited 0 ran before it; [\"dotnet\", \"test\"] was not run." : ". Nothing was run.",
            stop.Summary,
            StringComparison.Ordinal);
        Assert.Equal(afterALightOne ? ["dotnet --info"] : Array.Empty<string>(), report.Ran.Select(ran => string.Join(' ', ran.Command)));
        Assert.Equal(afterALightOne ? ["dotnet build", "dotnet test"] : new[] { "dotnet build" }, report.NotRun.Select(words => string.Join(' ', words)));
        Assert.Equal(afterALightOne ? [("dotnet --info", string.Empty, (string?)null)] : Array.Empty<(string, string, string?)>(), lines.Seen);

        var text = SetUpReports.Render(report, json: false);

        Assert.Equal((LegExit.NotAdmitted, stop.Summary), (text.ExitCode, text.Message));
        Assert.Equal(["other/s1of1"], AdmissionKit.Read(MachineDispatchQueue.ProcessPathFor(record)).Select(entry => entry.Leg));
    }

    /// <summary>
    /// A typed up stopped while its heavy command waits for one of the machine's process slots ends the commands as a stop
    /// before that command started - 130, in the one spelling of a set-up's stop (SetUpCauses.Stopped, its program not
    /// started): the light command before it ran, and is said to have; it and the one after it were not run, and it is not
    /// among what ran; text and --json say the same; the slot it waited for stays its holder's. Red where the typed up says
    /// such a stop in the words of one whose program had started (SetUpService.RunAsync's stop).
    /// </summary>
    [Fact]
    public async Task ATypedUpStoppedWhileItsHeavyCommandWaitsForItsSlot_IsStoppedBeforeThatCommandStarted()
    {
        using var temp = new TempDirectory();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var harness = new HarnessFactory();
        var (queue, record, _, clock) = HeldByAnother(harness, temp);
        var lines = new LinesSeen(() => string.Empty);
        var up = SetUpLine.Everywhere(SetUpSequence.InOrder([SetUpCommand.Of("dotnet", "--info"), SetUpCommand.Of("dotnet", "build"), SetUpCommand.Of("dotnet", "test")]));
        var service = Typed(harness, temp, up, lines, AdmissionKit.Admission(queue, new ScriptedGauge(10), clock, onWait: stop.Cancel));

        var report = await service.RunAsync(temp.Path, SetUpDirection.Up, "a", NoInputs, stop.Token);
        var summary = "set-up 'a' up command [\"dotnet\", \"build\"] was stopped before it started. [\"dotnet\", \"--info\"] exited 0 ran "
            + "before it; [\"dotnet\", \"test\"] was not run.";

        Assert.Equal(new SetUpStop(HarnessExit.Cancelled, summary), report.Stop);
        Assert.Equal([("dotnet --info", (int?)0)], report.Ran.Select(ran => (string.Join(' ', ran.Command), ran.ExitCode)));
        Assert.Equal(["dotnet build", "dotnet test"], report.NotRun.Select(words => string.Join(' ', words)));
        Assert.Equal([("dotnet --info", string.Empty, (string?)null)], lines.Seen);

        var text = SetUpReports.Render(report, json: false);
        var json = SetUpReports.Render(report, json: true);

        Assert.Equal((HarnessExit.Cancelled, summary), (text.ExitCode, text.Message));
        Assert.Equal((HarnessExit.Cancelled, summary, true), (json.ExitCode, json.Message, json.Quiet));

        using var document = JsonDocument.Parse(Assert.Single(json.Data));
        var root = document.RootElement;

        Assert.Equal((HarnessExit.Cancelled, summary), (root.GetProperty("exitCode").GetInt32(), root.GetProperty("summary").GetString()));
        Assert.Equal(
            ["dotnet --info|0"],
            root.GetProperty("ran").EnumerateArray().Select(each =>
                $"{string.Join(' ', each.GetProperty("command").EnumerateArray().Select(word => word.GetString()))}|{each.GetProperty("exitCode").GetRawText()}"));
        Assert.Equal(
            ["dotnet build", "dotnet test"],
            root.GetProperty("notRun").EnumerateArray().Select(words => string.Join(' ', words.EnumerateArray().Select(word => word.GetString()))));
        Assert.Equal(["other/s1of1"], AdmissionKit.Read(MachineDispatchQueue.ProcessPathFor(record)).Select(entry => entry.Leg));
    }

    /// <summary>
    /// A typed up whose line is heavy by its package manager's name, for its project's package.json is there but does not
    /// read, says why after its slot's wait, and its refusal - the command's report, text and --json - ends with it: the
    /// file, and what its parse said. Red where why is not carried from the line's reading to its slot (SetUpService,
    /// CommandSlots.TakeAsync) or not said (LegAdmission).
    /// </summary>
    [Fact]
    public async Task ATypedLineHeavyForAProjectFileThatDoesNotRead_SaysWhyAsItWaits_AndAsItIsRefused()
    {
        const string Text = """{ "scripts": """;
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var (queue, _, _, clock) = HeldByAnother(harness, temp);
        var lines = new LinesSeen(() => string.Empty);
        var parse = Assert.ThrowsAny<JsonException>(() => JsonDepth.ParseNode(Text)).Message.TrimEnd('.');
        var why = $"'npm' is heavy by its name, for '{Path.Combine(temp.Path, "package.json")}' is there but does not read: {parse}";

        temp.WriteFile("package.json", Text);

        var service = Typed(harness, temp, SetUpLine.Of("npm", "test"), lines, AdmissionKit.Admission(queue, new ScriptedGauge(10), clock), AdmissionKit.Rule(maxWaitMinutes: 1));
        var report = await service.RunAsync(temp.Path, SetUpDirection.Up, "a", NoInputs, Token);
        var stop = Assert.IsType<SetUpStop>(report.Stop);
        var said = harness.StandardOutput.ToString() + harness.StandardError.ToString();

        Assert.Equal(LegExit.NotAdmitted, stop.ExitCode);
        Assert.StartsWith("set-up 'a' up command [\"npm\", \"test\"] was not let start: not admitted after ", stop.Summary, StringComparison.Ordinal);
        Assert.EndsWith($"; {why}. Nothing was run.", stop.Summary, StringComparison.Ordinal);
        Assert.Contains(
            said.Split('\n'),
            line => line.Contains("waits for one of this machine's 1 process slot(s)", StringComparison.Ordinal)
                && line.TrimEnd('\r').EndsWith($"; {why}", StringComparison.Ordinal));
        Assert.Empty(lines.Seen);
    }

    /// <summary>
    /// A typed down whose line builds or runs tests never waits for one of the machine's process slots, nor is refused one: it
    /// takes one free at once and runs holding it, or - every one held - runs without one, saying so.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ATypedHeavyDownLine_NeverWaits_TakingAFreeSlotOrNone(bool held)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var (queue, record, other, clock) = HeldByAnother(harness, temp);
        var processes = MachineDispatchQueue.ProcessPathFor(record);
        var waits = 0;
        var lines = new LinesSeen(() => string.Join(',', AdmissionKit.Read(processes).Select(entry => entry.Leg)));
        var service = Typed(harness, temp, SetUpLine.Of("dotnet", "--info"), lines, AdmissionKit.Admission(queue, new ScriptedGauge(10), clock, onWait: () => waits++), down: SetUpLine.Of("dotnet", "build"));

        if (!held)
        {
            other.Dispose();
        }

        var down = await service.RunAsync(temp.Path, SetUpDirection.Down, "a", NoInputs, Token);
        var said = harness.StandardOutput.ToString() + harness.StandardError.ToString();

        Assert.Equal((0, 0), (Assert.Single(down.Ran).ExitCode, waits));
        Assert.Equal(
            [held ? ("dotnet build", "other/s1of1", (string?)null) : ("dotnet build", "set-up a down", queue.LocationOf(DispatchClassName.Process))],
            lines.Seen);
        Assert.Equal(
            held,
            said.Contains(
                "[\"dotnet\", \"build\"] runs without one of this machine's process slots: not admitted without a wait for one of this machine's 1 process slot(s), held by ",
                StringComparison.Ordinal));
        Assert.Equal(held ? new[] { "other/s1of1" } : Array.Empty<string>(), AdmissionKit.Read(processes).Select(entry => entry.Leg));
    }

    /// <summary>
    /// A typed down whose line is heavy by its package manager's name, for its project's package.json is there but does not
    /// read, every slot held, runs without one saying why it would hold one: the file, and what its parse said. Red where
    /// why is not carried from the line's reading to the down's slot (SetUpService.RunAsync, UnansweredSlots.FreeSlotAsync).
    /// </summary>
    [Fact]
    public async Task ATypedDownLineHeavyForAProjectFileThatDoesNotRead_SaysWhyAsItRunsWithoutASlot()
    {
        const string Text = """{ "scripts": """;
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var (queue, _, _, clock) = HeldByAnother(harness, temp);
        var lines = new LinesSeen(() => string.Empty);
        var parse = Assert.ThrowsAny<JsonException>(() => JsonDepth.ParseNode(Text)).Message.TrimEnd('.');
        var why = $"'npm' is heavy by its name, for '{Path.Combine(temp.Path, "package.json")}' is there but does not read: {parse}";

        temp.WriteFile("package.json", Text);

        var service = Typed(harness, temp, SetUpLine.Of("dotnet", "--info"), lines, AdmissionKit.Admission(queue, new ScriptedGauge(10), clock), down: SetUpLine.Of("npm", "test"));
        var down = await service.RunAsync(temp.Path, SetUpDirection.Down, "a", NoInputs, Token);
        var said = harness.StandardOutput.ToString() + harness.StandardError.ToString();

        Assert.Equal(0, Assert.Single(down.Ran).ExitCode);
        Assert.Equal(["npm test"], lines.Seen.Select(seen => seen.Line));
        Assert.Contains(
            said.Split('\n'),
            line => line.Contains(
                    "[\"npm\", \"test\"] runs without one of this machine's process slots: not admitted without a wait for one of this machine's 1 process slot(s), held by ",
                    StringComparison.Ordinal)
                && line.TrimEnd('\r').EndsWith($"; {why}", StringComparison.Ordinal));
    }

    /// <summary>
    /// A typed up whose line runs this tool beside a program that builds or runs tests - a project's scripts its package
    /// manager runs, one each - is refused before anything runs, naming both: the one takes its own slots and is never run in
    /// one, the other runs only in one.
    /// </summary>
    [Fact]
    public async Task ATypedLineRunningThisToolBesideAHeavyProgram_IsRefused_NothingRun()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var lines = new LinesSeen(() => string.Empty);
        temp.WriteFile("package.json", """{ "scripts": { "prebuild": "dssharness help", "build": "dotnet build" } }""");
        var service = Typed(
            harness,
            temp,
            SetUpLine.Of("npm", "run", "build"),
            lines,
            AdmissionKit.Admission(harness, temp.Combine(".state", "admission.json"), new ScriptedGauge(10), new ManualClock()));

        var refused = await Assert.ThrowsAsync<HarnessException>(() => service.RunAsync(temp.Path, SetUpDirection.Up, "a", NoInputs, Token));

        Assert.Equal(
            (HarnessExit.Refused, "set-up 'a' up command [\"npm\", \"run\", \"build\"] runs 'dssharness', which takes its own slots and is "
                + "never run in one, beside 'dotnet', which runs in one of this machine's process slots: run each as a command of its own. Nothing was run."),
            (refused.ExitCode, refused.Message));
        Assert.Empty(lines.Seen);
    }

    /// <summary>
    /// A typed up whose line runs this tool by a project's script past a wrapper whose place or environment nobody can tell -
    /// sudo, time, pkexec - runs, in no process slot: what is heavy for that alone is no program beside this tool. Red where
    /// it is read as one (CommandRead.Heaviest), the command refused.
    /// </summary>
    [Theory]
    [InlineData("sudo")]
    [InlineData("time")]
    [InlineData("pkexec")]
    public async Task ATypedLineRunningThisToolPastAWrapperNobodyCanTell_RunsWithoutAProcessSlot(string wrapper)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var lines = new LinesSeen(() => string.Empty);
        temp.WriteFile("package.json", """{ "scripts": { "legs": "dssharness test" } }""");
        var service = Typed(
            harness,
            temp,
            SetUpLine.Of(wrapper, "npm", "run", "legs"),
            lines,
            AdmissionKit.Admission(harness, temp.Combine(".state", "admission.json"), new ScriptedGauge(10), new ManualClock()),
            tool: wrapper);

        var report = await service.RunAsync(temp.Path, SetUpDirection.Up, "a", NoInputs, Token);

        Assert.Null(report.Stop);
        Assert.Equal([($"{wrapper} npm run legs", string.Empty, (string?)null)], lines.Seen);
    }

    /// <summary>
    /// A typed line's own env is what its command is assigned: a variable of it that chooses what runs and hands code
    /// (GIT_SSH_COMMAND naming ssh) makes the line's program heavy by its name, so it waits for a process slot and runs
    /// holding it, told its record; one that hands none (naming plink) leaves a light program light, told none. Red where
    /// the line's env is passed over (CommandSlots.Read, CommandPlace.Assigned).
    /// </summary>
    [Fact]
    public async Task ATypedLineGivenAVariableThatHandsCode_HoldsAProcessSlot_ALightOneNone()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var (queue, _, other, clock) = HeldByAnother(harness, temp);
        var waits = 0;
        var lines = new LinesSeen(() => string.Empty);
        var admission = AdmissionKit.Admission(queue, new ScriptedGauge(10), clock, onWait: () =>
        {
            waits++;
            other.Dispose();
        });

        static SetUpLine Line(string verb, string ssh) => SetUpLine.Everywhere(SetUpSequence.InOrder(
            [new SetUpCommand { Command = ["git", verb], Env = { ["GIT_SSH_COMMAND"] = ssh } }]));

        var service = Typed(harness, temp, Line("fetch", "ssh -i key"), lines, admission, down: Line("status", "plink"));

        var up = await service.RunAsync(temp.Path, SetUpDirection.Up, "a", NoInputs, Token);
        var down = await service.RunAsync(temp.Path, SetUpDirection.Down, "a", NoInputs, Token);

        Assert.Equal((0, 0, 1), (Assert.Single(up.Ran).ExitCode, Assert.Single(down.Ran).ExitCode, waits));
        Assert.Equal(
            [("git fetch", string.Empty, queue.LocationOf(DispatchClassName.Process)), ("git status", string.Empty, (string?)null)],
            lines.Seen);
    }

    /// <summary>
    /// This machine's one process slot, kept in a record of the test's own and held by another command, and the queue's clock:
    /// one the test's admission moves, each wait passing at once.
    /// </summary>
    /// <summary>
    /// A typed up's or down's command whose slot is asked where this machine's slot records lead past a place the walk could
    /// not see past does not run, and the command ends refused naming it and the place, the command before it that ran and
    /// the one after it not run, the place carried on its answer - never let through, which would lose what ran. Red where
    /// the place is let through (SetUpService.RunAsync), or where the answer does not carry it (SetUpReports.Render).
    /// </summary>
    [Theory]
    [InlineData(SetUpDirection.Up)]
    [InlineData(SetUpDirection.Down)]
    public async Task ATypedLineWhoseSlotRecordsLeadPastAnUntoldPlace_EndsRefused_SayingWhatRan(SetUpDirection direction)
    {
        using var temp = new TempDirectory();
        using var state = new TempDirectory();
        var harness = new HarnessFactory();
        var lines = new LinesSeen(() => string.Empty);
        var untold = new UntoldPathException(state.Combine("slots.json"), state.Path, UntoldPast.Why);
        var line = SetUpLine.Everywhere(SetUpSequence.InOrder([SetUpCommand.Of("dotnet", "--version"), SetUpCommand.Of("dotnet", "build"), SetUpCommand.Of("dotnet", "--list-sdks")]));
        var admission = AdmissionKit.Admission(harness, temp.Combine(".state", "admission.json"), new ScriptedGauge(10), new ManualClock());
        var service = Typed(harness, temp, line, lines, admission, down: line, rules: (_, _) => throw untold);

        var report = await service.RunAsync(temp.Path, direction, "a", NoInputs, Token);
        var outcome = SetUpReports.Render(report, json: false);

        Assert.Equal(
            (HarnessExit.Refused, $"set-up 'a' {SetUpService.CommandName(direction)} command [\"dotnet\", \"build\"] could not run: where {untold.Leads}. "
                + "[\"dotnet\", \"--version\"] exited 0 ran before it; [\"dotnet\", \"--list-sdks\"] was not run."),
            (outcome.ExitCode, outcome.Message));
        Assert.Same(untold, outcome.Untold);
        Assert.Equal(["dotnet --version"], lines.Seen.Select(seen => seen.Line));
        Assert.Equal(["dotnet build", "dotnet --list-sdks"], report.NotRun.Select(words => string.Join(' ', words)));
    }

    /// <summary>
    /// A typed up's or down's command whose slot's ask ended of two things is said by what each is, the first first, in the
    /// report of the commands: a place beside a second, refused and carried on the answer; a line that could not be told
    /// beside a place, refused and the place carried, never failed as the type the two were raised as says; and the run's
    /// stop beside a line that could not be told, stopped. Red where any is read by the type the two were raised as, and
    /// what ran or the place is lost with it (SetUpService.RunAsync, SetUpCauses.Of, KnownCauses.MeaningAmong).
    /// </summary>
    [Theory]
    [InlineData(SetUpDirection.Up, "place, place")]
    [InlineData(SetUpDirection.Down, "place, place")]
    [InlineData(SetUpDirection.Up, "line, place")]
    [InlineData(SetUpDirection.Down, "line, place")]
    [InlineData(SetUpDirection.Up, "stop, line")]
    public async Task ATypedLineWhoseSlotsAskEndedOfTwoThings_IsReadByWhatEachIs(SetUpDirection direction, string met)
    {
        using var temp = new TempDirectory();
        using var state = new TempDirectory();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var harness = new HarnessFactory();
        var lines = new LinesSeen(() => string.Empty);
        var untold = new UntoldPathException(state.Combine("slots.json"), state.Path, UntoldPast.Why);
        var second = new UntoldPathException(state.Combine("room.json"), state.Path, UntoldPast.Why);
        var line = SetUpLine.Everywhere(SetUpSequence.InOrder([SetUpCommand.Of("dotnet", "--version"), SetUpCommand.Of("dotnet", "build")]));
        var admission = AdmissionKit.Admission(harness, temp.Combine(".state", "admission.json"), new ScriptedGauge(10), new ManualClock());
        var service = Typed(harness, temp, line, lines, admission, down: line, rules: (_, _) =>
        {
            switch (met)
            {
                case "place, place":
                    throw KnownCauses.BesideFailure(untold, second);
                case "line, place":
                    throw KnownCauses.BesideFailure(new IOException("There is not enough space on the disk."), untold);
            }

            stop.Cancel();
            throw KnownCauses.BesideFailure(new OperationCanceledException(stop.Token), new IOException("There is not enough space on the disk."));
        });

        var report = await service.RunAsync(temp.Path, direction, "a", NoInputs, stop.Token);
        var outcome = SetUpReports.Render(report, json: false);
        var (code, why) = met switch
        {
            "place, place" => (HarnessExit.Refused, $"could not run: where {untold.Leads}. Then, met beside it: where {second.Leads}."),
            "line, place" => (HarnessExit.Refused, $"could not run: There is not enough space on the disk. Then, met beside it: where {untold.Leads}."),
            _ => (HarnessExit.Cancelled, "was stopped before it started. Then, met beside it: There is not enough space on the disk."),
        };

        Assert.Equal(
            (code, $"set-up 'a' {SetUpService.CommandName(direction)} command [\"dotnet\", \"build\"] {why} "
                + "[\"dotnet\", \"--version\"] exited 0 ran before it."),
            (outcome.ExitCode, outcome.Message));
        Assert.Same(met == "stop, line" ? null : untold, outcome.Untold);
        Assert.Equal(["dotnet --version"], lines.Seen.Select(seen => seen.Line));
        Assert.Equal(["dotnet build"], report.NotRun.Select(words => string.Join(' ', words)));
    }

    /// <summary>
    /// A typed up's command whose slot's ask ended in the run's stop raised together with a defect of this tool's raises the
    /// defect as it is - 70, the stop beside it, as a defect alone is raised - never answered as a set-up the stop ended,
    /// the defect folded into its words (KnownCauses.StoppedWithoutDefect). Red where the command's stop catch reads a stop
    /// beside a defect as a stop (SetUpService.RunAsync).
    /// </summary>
    [Fact]
    public async Task ATypedUpWhoseSlotsAskMeetsAStopBesideADefect_RaisesTheDefect()
    {
        using var temp = new TempDirectory();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var harness = new HarnessFactory();
        var lines = new LinesSeen(() => string.Empty);
        var line = SetUpLine.Everywhere(SetUpSequence.InOrder([SetUpCommand.Of("dotnet", "--version"), SetUpCommand.Of("dotnet", "build")]));
        var admission = AdmissionKit.Admission(harness, temp.Combine(".state", "admission.json"), new ScriptedGauge(10), new ManualClock());
        var defect = new InvalidOperationException("the slots' table is broken.");
        var service = Typed(harness, temp, line, lines, admission, down: line, rules: (_, _) =>
        {
            stop.Cancel();
            throw KnownCauses.BesideFailure(new OperationCanceledException(stop.Token), defect);
        });

        var raised = await Assert.ThrowsAnyAsync<Exception>(() => service.RunAsync(temp.Path, SetUpDirection.Up, "a", NoInputs, stop.Token));
        var meaning = KnownCauses.MeaningAmong(raised);

        Assert.Equal((HarnessExit.InternalError, true, (UntoldPathException?)null), (meaning.ExitCode, meaning.Defect, meaning.Untold));
        Assert.Equal(["dotnet --version"], lines.Seen.Select(seen => seen.Line));
    }

    /// <summary>
    /// A typed up's command a line of which could not be told, whose run then ended in the run's stop raised together with a
    /// defect of this tool's, raises the defect with the stop beside it and what the command could not tell after them - and,
    /// where it held a process slot that then could not be given back, what that met after those - none dropped, 70: a stop
    /// beside a defect is no stop (KnownCauses.StoppedWithoutDefect), so what the command kept is raised beside it as beside
    /// any end but a stop. Red where the command's end (SetUpService.RunAsync) or the giving back of its slot (GiveBack)
    /// reads a stop beside a defect as a stop.
    /// </summary>
    /// <param name="slot">Whether the command holds a process slot whose giving back meets a defect of its own.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ATypedUpWhoseRunMeetsAStopBesideADefectAfterALineOfItCouldNotBeTold_RaisesEachTogether(bool slot)
    {
        using var temp = new TempDirectory();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var harness = new HarnessFactory();
        var record = temp.Combine(".state", "admission.json");
        var givingBack = new InvalidOperationException("the slots' table is broken");
        var files = new LegRunServiceTests.RecordUntold(harness.FileSystem, MachineDispatchQueue.ProcessPathFor(record), givingBack);
        var why = new IOException("the console has gone");
        var defect = new InvalidOperationException("the run's table is broken");
        var said = slot ? "dotnet build" : "dotnet --info";
        ProcessStoppedException? stopped = null;
        var output = new UntellableOutput(harness.Output, line => line == $"printed by {said}", why);
        var lines = new LinesSeen(() => string.Empty)
        {
            Prints = true,
            Raises = line =>
            {
                if (line != said)
                {
                    return null;
                }

                if (slot)
                {
                    files.Arm();
                }

                stop.Cancel();
                stopped = new ProcessStoppedException(stop.Token);

                return KnownCauses.BesideFailure(stopped, defect);
            },
        };
        var up = SetUpLine.Everywhere(SetUpSequence.InOrder([slot ? SetUpCommand.Of("dotnet", "build") : SetUpCommand.Of("dotnet", "--info"), SetUpCommand.Of("dotnet", "--version")]));
        var admission = AdmissionKit.Admission(harness, record, new ScriptedGauge(10), new ManualClock(), fileSystem: files);
        var service = Typed(harness, temp, up, lines, admission, output: output);

        var raised = await Assert.ThrowsAnyAsync<Exception>(() => service.RunAsync(temp.Path, SetUpDirection.Up, "a", NoInputs, stop.Token));
        var meaning = KnownCauses.MeaningAmong(raised);
        Exception[] each = slot ? [stopped!, defect, why, givingBack] : [stopped!, defect, why];

        Assert.Equal(each, KnownCauses.EachKept(raised));
        Assert.Equal((HarnessExit.InternalError, true, (UntoldPathException?)null), (meaning.ExitCode, meaning.Defect, meaning.Untold));
        Assert.Equal([$"printed by {said}"], output.Untold);
        Assert.Equal([said], lines.Seen.Select(seen => seen.Line));
    }

    /// <summary>
    /// What giving back the process slot a typed command held meets - this machine's slot records leading past a place the
    /// walk could not see past, met only then - loses nothing: a down's command after it still runs, the place answered after
    /// what ran; an up's commands end there, the command said to have exited 0 and the place after it; one that exited other
    /// than 0 ends as its failure, its exit said and the place after it, carried; and one that could not start is said so,
    /// the place beside it. Red where giving it back ends a down, where it takes the place of what ended the command - a
    /// failure answered as a refusal among them - or where a command that ran is said not to have, or its exit unsaid
    /// (SetUpService.RunAsync, EachPart.Met, SetUpCauses.AfterItEnded).
    /// </summary>
    [Theory]
    [InlineData(SetUpDirection.Down, false, 0)]
    [InlineData(SetUpDirection.Up, false, 0)]
    [InlineData(SetUpDirection.Up, false, 3)]
    [InlineData(SetUpDirection.Up, true, 0)]
    public async Task ATypedLineWhoseSlotCannotBeGivenBack_LosesNothing(SetUpDirection direction, bool missing, int exit)
    {
        using var temp = new TempDirectory();
        using var state = new TempDirectory();
        var harness = new HarnessFactory();
        var record = temp.Combine(".state", "admission.json");
        var untold = new UntoldPathException(MachineDispatchQueue.ProcessPathFor(record), state.Path, UntoldPast.Why);
        var files = new LegRunServiceTests.RecordUntold(harness.FileSystem, MachineDispatchQueue.ProcessPathFor(record), untold);
        var lines = new LinesSeen(() => string.Empty)
        {
            Ends = line =>
            {
                if (line == "dotnet build")
                {
                    files.Arm();

                    if (missing)
                    {
                        throw new ExecutableNotFoundException("dotnet");
                    }

                    return exit;
                }

                return 0;
            },
        };
        var line = SetUpLine.Everywhere(SetUpSequence.InOrder([SetUpCommand.Of("dotnet", "build"), SetUpCommand.Of("dotnet", "--info")]));
        var admission = AdmissionKit.Admission(harness, record, new ScriptedGauge(10), new ManualClock(), fileSystem: files);

        var report = await Typed(harness, temp, line, lines, admission, down: line).RunAsync(temp.Path, direction, "a", NoInputs, Token);
        var outcome = SetUpReports.Render(report, json: false);
        var refusal = KnownCauses.Refusal(untold).Message;

        Assert.Equal(
            (direction, missing, exit) switch
            {
                (SetUpDirection.Down, _, _) => (HarnessExit.Refused, $"'a' down: [\"dotnet\", \"build\"] exited 0, then [\"dotnet\", \"--info\"] exited 0. Then, met beside it: {refusal}"),
                (_, false, 0) => (HarnessExit.Refused, $"set-up 'a' up command [\"dotnet\", \"build\"] exited 0, and giving its process slot back met: where {untold.Leads}. "
                    + "Nothing ran before it; [\"dotnet\", \"--info\"] was not run."),
                (_, false, _) => (HarnessExit.CommandFailed, $"'a' up: [\"dotnet\", \"build\"] exited 3; [\"dotnet\", \"--info\"] was not run. Then, met beside it: {refusal}"),
                _ => (HarnessExit.ToolMissing, "set-up 'a' up command [\"dotnet\", \"build\"] could not start: Executable 'dotnet' was not found on PATH. "
                    + $"Then, met beside it: where {untold.Leads}. Nothing was run."),
            },
            (outcome.ExitCode, outcome.Message));
        Assert.Same(untold, direction == SetUpDirection.Down || exit != 0 ? report.Unsaid : outcome.Untold);

        string[] started = direction == SetUpDirection.Down ? ["dotnet build", "dotnet --info"] : ["dotnet build"];

        Assert.Equal(started, lines.Seen.Select(seen => seen.Line));
        Assert.Equal(direction == SetUpDirection.Down ? 2 : missing ? 0 : 1, report.Ran.Count);
        Assert.Equal(direction == SetUpDirection.Down ? 0 : missing ? 2 : 1, report.NotRun.Count);
    }

    /// <summary>
    /// A failure of a file met alone giving back the process slot a typed up's command held, once that command had exited -
    /// the slots' record unreadable, and the line saying so untellable - loses nothing, as a place met so does not: the
    /// commands end there, what ran said - one that exited 0 said so and the failure after it, 16; one that exited 3 ends as
    /// its failure, the failure said after it - never raised past what ran (SetUpService.RunAsync). Red where it escapes the
    /// up as a line of up's that could not be told does.
    /// </summary>
    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    public async Task ATypedUpWhoseSlotsGivingBackMeetsAFileFailure_EndsSayingWhatRan(int exit)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var record = temp.Combine(".state", "admission.json");
        var gone = new IOException("the console has gone");
        var armed = false;
        var files = new LegRunServiceTests.RecordUntold(harness.FileSystem, MachineDispatchQueue.ProcessPathFor(record), gone);
        var output = new UntellableOutput(harness.Output, _ => Volatile.Read(ref armed), gone);
        var lines = new LinesSeen(() => string.Empty)
        {
            Ends = line =>
            {
                if (line == "dotnet build")
                {
                    files.Arm();
                    Volatile.Write(ref armed, true);

                    return exit;
                }

                return 0;
            },
        };
        var up = SetUpLine.Everywhere(SetUpSequence.InOrder([SetUpCommand.Of("dotnet", "build"), SetUpCommand.Of("dotnet", "--info")]));
        var admission = AdmissionKit.Admission(new MachineDispatchQueue(files, output, harness.Identity, record), new ScriptedGauge(10), new ManualClock());

        var report = await Typed(harness, temp, up, lines, admission).RunAsync(temp.Path, SetUpDirection.Up, "a", NoInputs, Token);
        var outcome = SetUpReports.Render(report, json: false);

        Assert.Equal(
            exit == 0
                ? (HarnessExit.FileFailed, "set-up 'a' up command [\"dotnet\", \"build\"] exited 0, and giving its process slot back met: the console has gone. "
                    + "Nothing ran before it; [\"dotnet\", \"--info\"] was not run.")
                : (HarnessExit.CommandFailed, "'a' up: [\"dotnet\", \"build\"] exited 3; [\"dotnet\", \"--info\"] was not run. Then, met beside it: a line of it "
                    + "could not be told, or a process slot of it given back: the console has gone."),
            (outcome.ExitCode, outcome.Message));
        Assert.Equal((exit == 0, exit == 0 ? null : gone), (report.Stop is not null, report.Unsaid));
        Assert.Equal(["dotnet build"], lines.Seen.Select(seen => seen.Line));
        Assert.Equal((1, 1), (report.Ran.Count, report.NotRun.Count));
    }

    /// <summary>
    /// A defect of this tool met alone giving back the process slot a typed up's command held, once that command had exited,
    /// is taken as the commands' end as anything else it met there is - never let through, which would lose what ran - and
    /// read as the defect it is: one that exited 0 said so and the defect after it, one that exited 3 as its failure and the
    /// defect after it, each 70 (SetUpService.RunAsync, KnownCauses.MeaningAmong). Red where it is raised past what ran, or
    /// answered in another code.
    /// </summary>
    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    public async Task ATypedUpWhoseSlotsGivingBackMeetsADefect_EndsSayingWhatRan_AsTheDefectItIs(int exit)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var record = temp.Combine(".state", "admission.json");
        var defect = new InvalidOperationException("the slots' table is broken");
        var files = new LegRunServiceTests.RecordUntold(harness.FileSystem, MachineDispatchQueue.ProcessPathFor(record), defect);
        var lines = new LinesSeen(() => string.Empty)
        {
            Ends = line =>
            {
                if (line == "dotnet build")
                {
                    files.Arm();

                    return exit;
                }

                return 0;
            },
        };
        var up = SetUpLine.Everywhere(SetUpSequence.InOrder([SetUpCommand.Of("dotnet", "build"), SetUpCommand.Of("dotnet", "--info")]));
        var admission = AdmissionKit.Admission(harness, record, new ScriptedGauge(10), new ManualClock(), fileSystem: files);

        var report = await Typed(harness, temp, up, lines, admission).RunAsync(temp.Path, SetUpDirection.Up, "a", NoInputs, Token);
        var outcome = SetUpReports.Render(report, json: false);

        Assert.Equal(
            exit == 0
                ? (HarnessExit.InternalError, "set-up 'a' up command [\"dotnet\", \"build\"] exited 0, and giving its process slot back met: Unexpected "
                    + "InvalidOperationException: the slots' table is broken. Nothing ran before it; [\"dotnet\", \"--info\"] was not run.")
                : (HarnessExit.InternalError, "'a' up: [\"dotnet\", \"build\"] exited 3; [\"dotnet\", \"--info\"] was not run. Then, met beside it: a line of it "
                    + "could not be told, or a process slot of it given back: Unexpected InvalidOperationException: the slots' table is broken."),
            (outcome.ExitCode, outcome.Message));
        Assert.Equal((exit == 0, exit == 0 ? null : defect), (report.Stop is not null, report.Unsaid));
        Assert.Equal(["dotnet build"], lines.Seen.Select(seen => seen.Line));
        Assert.Equal((1, 1), (report.Ran.Count, report.NotRun.Count));
    }

    /// <summary>
    /// What a typed up's command said that met a place the walk could not see past, once that command exited 0 - a line it
    /// printed to either stream, its warning of what its end could not reach - is said as what it was, never as what giving
    /// back its process slot met, whether or not it held one, after how the command exited; and the commands end refused
    /// there, the place carried (UntoldLines, SetUpCauses.AfterItEnded). Red where it is said as the slot's, or each as
    /// another.
    /// </summary>
    [Theory]
    [InlineData("build", "printed by dotnet build", "a line it printed, echoed no further")]
    [InlineData("--info", "printed by dotnet --info", "a line it printed, echoed no further")]
    [InlineData("build", "complained by dotnet build", "a line it printed to its error output, echoed no further")]
    [InlineData("--info", "'a': process 4242 could not be ended", "the warning 'a': process 4242 could not be ended")]
    public async Task ATypedUpWhoseLineMeetsAPlaceOnceItExited_SaysThatLine_NeverItsSlot(string verb, string untellable, string said)
    {
        using var temp = new TempDirectory();
        using var state = new TempDirectory();
        var harness = new HarnessFactory();
        var place = new UntoldPathException(state.Combine("console"), state.Path, UntoldPast.Why);
        var output = new UntellableOutput(harness.Output, line => line == untellable, place);
        var lines = new LinesSeen(() => string.Empty) { Prints = true, Leaves = line => line == $"dotnet {verb}" ? "process 4242 could not be ended" : null };
        var up = SetUpLine.Everywhere(SetUpSequence.InOrder([SetUpCommand.Of("dotnet", verb), SetUpCommand.Of("dotnet", "--version")]));
        var admission = AdmissionKit.Admission(harness, temp.Combine(".state", "admission.json"), new ScriptedGauge(10), new ManualClock());

        var report = await Typed(harness, temp, up, lines, admission, output: output).RunAsync(temp.Path, SetUpDirection.Up, "a", NoInputs, Token);
        var outcome = SetUpReports.Render(report, json: false);

        Assert.Equal(
            (HarnessExit.Refused, $"set-up 'a' up command [\"dotnet\", \"{verb}\"] exited 0, and {said} could not be told: where {place.Leads}. "
                + "Nothing ran before it; [\"dotnet\", \"--version\"] was not run."),
            (outcome.ExitCode, outcome.Message));
        Assert.Same(place, outcome.Untold);
        Assert.Equal([untellable], output.Untold);
        Assert.Equal([$"dotnet {verb}"], lines.Seen.Select(seen => seen.Line));
        Assert.Equal((1, 1), (report.Ran.Count, report.NotRun.Count));
    }

    /// <summary>
    /// What a typed up's command said that met a place the walk could not see past, once that command exited otherwise than 0,
    /// ends the commands as its failure, 20, how it exited said first and the place after it - never refused as the place
    /// alone would make it, which would hide what the command came to (SetUpReport.Unsaid, KnownCauses.AfterTheEnd). The
    /// rule the README's up row and the set-ups topic say. Red where the place's 13 replaces the command's failure.
    /// </summary>
    [Fact]
    public async Task ATypedUpWhoseLineMeetsAPlaceOnceItExitedNonZero_EndsAsItsFailure_ThePlaceSaidAfter()
    {
        using var temp = new TempDirectory();
        using var state = new TempDirectory();
        var harness = new HarnessFactory();
        var place = new UntoldPathException(state.Combine("console"), state.Path, UntoldPast.Why);
        var output = new UntellableOutput(harness.Output, line => line == "printed by dotnet build", place);
        var lines = new LinesSeen(() => string.Empty) { Prints = true, Ends = _ => 3 };
        var up = SetUpLine.Everywhere(SetUpSequence.InOrder([SetUpCommand.Of("dotnet", "build"), SetUpCommand.Of("dotnet", "--version")]));
        var admission = AdmissionKit.Admission(harness, temp.Combine(".state", "admission.json"), new ScriptedGauge(10), new ManualClock());

        var report = await Typed(harness, temp, up, lines, admission, output: output).RunAsync(temp.Path, SetUpDirection.Up, "a", NoInputs, Token);
        var outcome = SetUpReports.Render(report, json: false);

        Assert.Equal(HarnessExit.CommandFailed, outcome.ExitCode);
        Assert.StartsWith("'a' up: [\"dotnet\", \"build\"] exited 3; [\"dotnet\", \"--version\"] was not run", outcome.Message, StringComparison.Ordinal);
        Assert.Contains(place.Leads, outcome.Message[outcome.Message.IndexOf("was not run", StringComparison.Ordinal)..], StringComparison.Ordinal);
        Assert.Equal(["printed by dotnet build"], output.Untold);
        Assert.Equal((1, 1), (report.Ran.Count, report.NotRun.Count));
    }

    /// <summary>
    /// A typed up's command that exited 0, a line it printed failing and giving its process slot back meeting a place the
    /// walk could not see past, says each by what it was, the place first - what giving its slot back met, then the line -
    /// and the commands end refused there, the place carried (UntoldLines, SetUpCauses.AfterItEnded). Red where the line is
    /// said as the slot's, or the slot's place as a line.
    /// </summary>
    [Fact]
    public async Task ATypedUpWhoseLineFailsBesideItsSlotsPlace_SaysEachByWhatItWas()
    {
        using var temp = new TempDirectory();
        using var state = new TempDirectory();
        var harness = new HarnessFactory();
        var record = temp.Combine(".state", "admission.json");
        var untold = new UntoldPathException(MachineDispatchQueue.ProcessPathFor(record), state.Path, UntoldPast.Why);
        var gone = new IOException("the console has gone");
        var files = new LegRunServiceTests.RecordUntold(harness.FileSystem, MachineDispatchQueue.ProcessPathFor(record), untold);
        var output = new UntellableOutput(harness.Output, line => line == "printed by dotnet build", gone);
        var lines = new LinesSeen(() => string.Empty)
        {
            Prints = true,
            Ends = line =>
            {
                if (line == "dotnet build")
                {
                    files.Arm();
                }

                return 0;
            },
        };
        var up = SetUpLine.Everywhere(SetUpSequence.InOrder([SetUpCommand.Of("dotnet", "build"), SetUpCommand.Of("dotnet", "--info")]));
        var admission = AdmissionKit.Admission(harness, record, new ScriptedGauge(10), new ManualClock(), fileSystem: files);

        var report = await Typed(harness, temp, up, lines, admission, output: output).RunAsync(temp.Path, SetUpDirection.Up, "a", NoInputs, Token);
        var outcome = SetUpReports.Render(report, json: false);

        Assert.Equal(
            (HarnessExit.Refused, $"set-up 'a' up command [\"dotnet\", \"build\"] exited 0, and giving its process slot back met: where {untold.Leads}; "
                + "and a line it printed, echoed no further could not be told: the console has gone. Nothing ran before it; [\"dotnet\", \"--info\"] was not run."),
            (outcome.ExitCode, outcome.Message));
        Assert.Same(untold, outcome.Untold);
        Assert.Equal(["printed by dotnet build"], output.Untold);
        Assert.Equal(["dotnet build"], lines.Seen.Select(seen => seen.Line));
        Assert.Equal((1, 1), (report.Ran.Count, report.NotRun.Count));
    }

    /// <summary>
    /// A place the walk could not see past met giving back the process slot a typed down's command held - this machine's
    /// slot records leading past one from then on - is kept by the keeper of the down's slot asks as an ask's is: the next
    /// heavy command asks for none and runs, told where the place is, and the answer says the place once, after what ran
    /// (UnansweredSlots, Admission.Telling). Red where giving the slot back tells that keeper nothing: the next command asks,
    /// meets the place, and is not run, the place said twice.
    /// </summary>
    [Fact]
    public async Task APlaceMetGivingATypedDownsSlotBack_KeepsTheNextHeavyCommandFromAsking_AndItRuns()
    {
        using var temp = new TempDirectory();
        using var state = new TempDirectory();
        var harness = new HarnessFactory();
        var record = temp.Combine(".state", "admission.json");
        var untold = new UntoldPathException(MachineDispatchQueue.ProcessPathFor(record), state.Path, UntoldPast.Why);
        var files = new LegRunServiceTests.RecordUntold(harness.FileSystem, MachineDispatchQueue.ProcessPathFor(record), untold);
        var lines = new LinesSeen(() => string.Empty)
        {
            Ends = line =>
            {
                if (line == "dotnet build")
                {
                    files.Arm(stays: true);
                }

                return 0;
            },
        };
        var line = SetUpLine.Everywhere(SetUpSequence.InOrder([SetUpCommand.Of("dotnet", "build"), SetUpCommand.Of("dotnet", "test")]));
        var admission = AdmissionKit.Admission(harness, record, new ScriptedGauge(10), new ManualClock(), fileSystem: files);

        var report = await Typed(harness, temp, SetUpLine.Of("dotnet", "--info"), lines, admission, down: line).RunAsync(temp.Path, SetUpDirection.Down, "a", NoInputs, Token);
        var outcome = SetUpReports.Render(report, json: false);
        var said = harness.StandardOutput.ToString() + harness.StandardError.ToString();

        Assert.Equal(["dotnet build", "dotnet test"], lines.Seen.Select(seen => seen.Line));
        Assert.Same(untold, report.Unsaid);
        Assert.Equal(
            (HarnessExit.Refused, $"'a' down: [\"dotnet\", \"build\"] exited 0, then [\"dotnet\", \"test\"] exited 0. Then, met beside it: {KnownCauses.Refusal(untold).Message}"),
            (outcome.ExitCode, outcome.Message));
        Assert.Contains($"[\"dotnet\", \"test\"] runs without one of this machine's process slots: {UnansweredSlots.Said(untold)}", said, StringComparison.Ordinal);
    }

    /// <summary>
    /// What giving a typed down's process slot back met together - two failures of a file, the slot's record and the record
    /// of how long it was held both unwritten, or a place beside such a failure - is answered after what ran by what each is,
    /// never as the defect the type they were raised together as says: failed, each failure in its own words, where they
    /// alone were met; refused, naming the place after the failure, where one was among them. Red where the answer reads the
    /// type (SetUpReports.Unsaid, KnownCauses.MeaningAmong).
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WhatGivingADownsSlotBackMetTogether_IsAnsweredByWhatEachIs(bool place)
    {
        var untold = new UntoldPathException("/state/slots.json", "/state", UntoldPast.Why);
        Exception beside = place ? untold : new IOException("the console has gone");
        var report = new SetUpReport(SetUpDirection.Down, "a", NoInputs, "linux-x64", "/src/mine", [new SetUpRan(["dotnet", "build"], 0, TimeSpan.Zero)], [])
        {
            Unsaid = KnownCauses.BesideFailure(new IOException("There is not enough space on the disk."), beside),
        };

        var outcome = SetUpReports.Render(report, json: false);

        Assert.Equal(
            place
                ? (HarnessExit.Refused, "'a' down: [\"dotnet\", \"build\"] exited 0. Then, met beside it: There is not enough space on the disk. "
                    + $"Then, met beside it: {KnownCauses.Refusal(untold).Message}")
                : (HarnessExit.FileFailed, "'a' down: [\"dotnet\", \"build\"] exited 0. Then, met beside it: a line of it could not be told, or a "
                    + "process slot of it given back: There is not enough space on the disk. Then, met beside it: the console has gone."),
            (outcome.ExitCode, outcome.Message));
    }

    /// <summary>
    /// A typed down whose line cannot be told - its own, the one saying it runs without a slot, or one a command of it prints
    /// to either stream - runs every down command all the same, and answers each such, with why, after what ran - its own
    /// line, said before each command, failing twice with the same failure, said once (BringingDown.Met, KnownCauses.EachKept):
    /// a file's failure (16) where each exited 0, refused naming the place where one the walk could not see past kept it from being told,
    /// the code the commands came to where they failed, or a later one stopped them; its document saying the code and that
    /// line first. Red where a line's failure ends the commands - a set-up left up - or is answered before they have run, or is
    /// said nowhere (SetUpService.RunAsync, BringingDown.Tell, SetUpReports.Render).
    /// </summary>
    [Theory]
    [InlineData("'a' in '", false, 0, HarnessExit.FileFailed)]
    [InlineData("runs without one of this machine's process slots", false, 0, HarnessExit.FileFailed)]
    [InlineData("printed by dotnet build", false, 0, HarnessExit.FileFailed)]
    [InlineData("complained by dotnet build", false, 0, HarnessExit.FileFailed)]
    [InlineData("'a' in '", true, 0, HarnessExit.Refused)]
    [InlineData("'a' in '", false, 3, HarnessExit.CommandFailed)]
    [InlineData("printed by dotnet build", true, 3, HarnessExit.CommandFailed)]
    [InlineData("printed by dotnet build", false, null, HarnessExit.ToolMissing)]
    public async Task ATypedDownWhoseLineCannotBeTold_RunsEveryCommand_AndSaysItAfterWhatRan(string untellable, bool place, int? lastExit, int code)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var (queue, _, _, clock) = HeldByAnother(harness, temp);
        Exception why = place
            ? new UntoldPathException(temp.Combine("console"), temp.Path, UntoldPast.Why)
            : new IOException("the console has gone.");
        var output = new UntellableOutput(harness.Output, line => line.Contains(untellable, StringComparison.Ordinal), why);
        var lines = new LinesSeen(() => string.Empty)
        {
            Prints = true,
            Ends = line => line != "dotnet --info" ? 0 : lastExit ?? throw new ExecutableNotFoundException("dotnet"),
        };
        var down = SetUpLine.Everywhere(SetUpSequence.InOrder([SetUpCommand.Of("dotnet", "build"), SetUpCommand.Of("dotnet", "--info")]));
        var service = Typed(harness, temp, SetUpLine.Of("dotnet", "--info"), lines, AdmissionKit.Admission(queue, new ScriptedGauge(10), clock), down: down, output: output);

        var report = await service.RunAsync(temp.Path, SetUpDirection.Down, "a", NoInputs, Token);
        var text = SetUpReports.Render(report, json: false);
        var json = SetUpReports.Render(report, json: true);
        var ran = lastExit is { } last
            ? $"'a' down: [\"dotnet\", \"build\"] exited 0, then [\"dotnet\", \"--info\"] exited {last}."
            : "set-up 'a' down command [\"dotnet\", \"--info\"] could not start: Executable 'dotnet' was not found on PATH. [\"dotnet\", \"build\"] exited 0 ran before it.";
        var twice = untellable == "'a' in '";
        var once = why is UntoldPathException untold ? KnownCauses.Refusal(untold).Message : "the console has gone.";
        var met = why is UntoldPathException ? once : $"a line of it could not be told, or a process slot of it given back: {once}";

        Assert.Equal(twice ? 2 : 1, output.Untold.Count);
        Assert.Equal(["dotnet build", "dotnet --info"], lines.Seen.Select(seen => seen.Line));
        Assert.Equal([why], KnownCauses.EachKept(report.Unsaid!));
        Assert.Equal((code, $"{ran} Then, met beside it: {met}"), (text.ExitCode, text.Message));
        Assert.Equal((code, text.Message, true), (json.ExitCode, json.Message, json.Quiet));

        using var document = JsonDocument.Parse(Assert.Single(json.Data));
        var root = document.RootElement;

        Assert.Equal(["exitCode", "summary", "direction", "name", "inputs", "platform", "directory", "ran", "notRun"], root.EnumerateObject().Select(member => member.Name));
        Assert.Equal((code, text.Message), (root.GetProperty("exitCode").GetInt32(), root.GetProperty("summary").GetString()));
        Assert.Equal(lastExit is null ? 1 : 2, root.GetProperty("ran").GetArrayLength());
    }

    /// <summary>
    /// A defect of this tool's among what a typed up's or down's commands met after they ran - a place beside it - is never
    /// hidden behind the code the commands came to: an up whose command exited 3, or a down whose last command did, ends 70,
    /// each thing met said by what it is after what ran (SetUpReports.Unsaid, KnownCauses.MeaningAmong). Red where the
    /// commands' own 20 is kept.
    /// </summary>
    [Theory]
    [InlineData(SetUpDirection.Up)]
    [InlineData(SetUpDirection.Down)]
    public void ADefectBesideAPlace_MetAfterCommandsThatFailed_Ends70(SetUpDirection direction)
    {
        var untold = new UntoldPathException("/state/slots.json", "/state", UntoldPast.Why);
        var defect = new InvalidOperationException("the slot's record was disposed.");
        var unsaid = KnownCauses.BesideFailure(untold, defect);
        var report = new SetUpReport(direction, "a", NoInputs, "linux-x64", "/src/mine", [new SetUpRan(["dotnet", "build"], 3, TimeSpan.Zero)], [])
        {
            Unsaid = unsaid,
        };

        var outcome = SetUpReports.Render(report, json: false);

        Assert.Equal(
            (
                HarnessExit.InternalError,
                $"'a' {SetUpService.CommandName(direction)}: [\"dotnet\", \"build\"] exited 3. Then, met beside it: a line of it could not be told, or a process "
                    + $"slot of it given back: {KnownCauses.Refusal(untold).Message} Then, met beside it: {KnownCauses.MeaningAmong(defect).Message}"),
            (outcome.ExitCode, outcome.Message));
    }

    /// <summary>
    /// A typed down that meets a defect of this tool's telling one line and a place the walk could not see past telling a later
    /// one, its last command exiting 3, runs every command and ends 70 - never the commands' 20 - each said after what ran, the
    /// place first (BringingDown.Met, SetUpReports.Unsaid). Red where the defect is hidden behind the commands' code.
    /// </summary>
    [Fact]
    public async Task ATypedDownMeetingADefectThenAPlace_AfterACommandFailed_Ends70_BothSaid()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var (queue, _, _, clock) = HeldByAnother(harness, temp);
        var defect = new InvalidOperationException("the console was disposed.");
        var place = new UntoldPathException(temp.Combine("console"), temp.Path, UntoldPast.Why);
        var failing = new UntellableOutput(harness.Output, line => line == "printed by dotnet build", defect);
        var output = new UntellableOutput(failing, line => line == "complained by dotnet --info", place);
        var lines = new LinesSeen(() => string.Empty) { Prints = true, Ends = line => line == "dotnet --info" ? 3 : 0 };
        var down = SetUpLine.Everywhere(SetUpSequence.InOrder([SetUpCommand.Of("dotnet", "build"), SetUpCommand.Of("dotnet", "--info")]));
        var service = Typed(harness, temp, SetUpLine.Of("dotnet", "--info"), lines, AdmissionKit.Admission(queue, new ScriptedGauge(10), clock), down: down, output: output);

        var report = await service.RunAsync(temp.Path, SetUpDirection.Down, "a", NoInputs, Token);
        var text = SetUpReports.Render(report, json: false);

        Assert.Equal(["dotnet build", "dotnet --info"], lines.Seen.Select(seen => seen.Line));
        Assert.Equal([place, defect], KnownCauses.EachKept(report.Unsaid!));
        Assert.Equal(
            (
                HarnessExit.InternalError,
                "'a' down: [\"dotnet\", \"build\"] exited 0, then [\"dotnet\", \"--info\"] exited 3. Then, met beside it: a line of it could not be told, "
                    + $"or a process slot of it given back: {KnownCauses.Refusal(place).Message} Then, met beside it: {KnownCauses.MeaningAmong(defect).Message}"),
            (text.ExitCode, text.Message));
    }

    /// <summary>
    /// A typed down that meets a failure and then a place the walk could not see past, each a line that could not be told,
    /// answers both after what ran, the place first - read as the end it is, refused naming it - and the failure beside it,
    /// neither dropped for the other (BringingDown.Met, SetUpReports.Render). Red where only the place, or only the first met,
    /// is kept.
    /// </summary>
    [Fact]
    public async Task ATypedDownMeetingAFailureThenAPlace_SaysBoth_ThePlaceFirst()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var (queue, _, _, clock) = HeldByAnother(harness, temp);
        var gone = new IOException("the console has gone.");
        var place = new UntoldPathException(temp.Combine("console"), temp.Path, UntoldPast.Why);
        var failing = new UntellableOutput(harness.Output, line => line == "printed by dotnet build", gone);
        var output = new UntellableOutput(failing, line => line == "complained by dotnet --info", place);
        var lines = new LinesSeen(() => string.Empty) { Prints = true, Ends = _ => 0 };
        var down = SetUpLine.Everywhere(SetUpSequence.InOrder([SetUpCommand.Of("dotnet", "build"), SetUpCommand.Of("dotnet", "--info")]));
        var service = Typed(harness, temp, SetUpLine.Of("dotnet", "--info"), lines, AdmissionKit.Admission(queue, new ScriptedGauge(10), clock), down: down, output: output);

        var report = await service.RunAsync(temp.Path, SetUpDirection.Down, "a", NoInputs, Token);
        var text = SetUpReports.Render(report, json: false);
        var refused = KnownCauses.Refusal(place).Message;

        Assert.Equal(["dotnet build", "dotnet --info"], lines.Seen.Select(seen => seen.Line));
        Assert.Equal([place, gone], KnownCauses.EachKept(report.Unsaid!));
        Assert.Equal(
            (HarnessExit.Refused, $"'a' down: [\"dotnet\", \"build\"] exited 0, then [\"dotnet\", \"--info\"] exited 0. Then, met beside it: {refused} Then, met beside it: the console has gone."),
            (text.ExitCode, text.Message));
    }

    /// <summary>
    /// A wait deep below a typed down's command - for a child's output to end, for another process's change of a machine-wide
    /// record - is told, while the set-up comes down, through the one keeper of what bringing it down meets, never through
    /// the session's own teller: where the output fails, the wait goes on to its end, the command and the one after it run,
    /// and the answer says the line that could not be told after what ran (BringingDown.TellingWaits). Red where the
    /// session's teller is the one told: what it raises ends the down, the command after it unrun and what ran lost.
    /// </summary>
    [Fact]
    public async Task AWaitBelowATypedDownCommandThatCannotBeTold_KeepsNoDownCommandFromRunning_AndIsSaidAfterWhatRan()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var unwritable = new IOException("There is not enough space on the disk.");
        var waits = new WaitTold("the output of 'dotnet' to end", TimeSpan.Zero, null, null);
        var output = new UntellableOutput(harness.Output, line => line == waits.Line(), unwritable);
        var lines = new LinesSeen(() => string.Empty)
        {
            Ends = line =>
            {
                if (line == "dotnet --version")
                {
                    Waits.Told(waits);
                }

                return 0;
            },
        };
        var down = SetUpLine.Everywhere(SetUpSequence.InOrder([SetUpCommand.Of("dotnet", "--version"), SetUpCommand.Of("dotnet", "--list-sdks")]));
        var admission = AdmissionKit.Admission(harness, temp.Combine(".state", "admission.json"), new ScriptedGauge(10), new ManualClock());
        var service = Typed(harness, temp, SetUpLine.Of("dotnet", "--info"), lines, admission, down: down, output: output);
        SetUpReport report;

        using (Waits.TellingTo(_ => throw unwritable))
        {
            report = await service.RunAsync(temp.Path, SetUpDirection.Down, "a", NoInputs, Token);
        }

        var outcome = SetUpReports.Render(report, json: false);

        Assert.Equal(["dotnet --version", "dotnet --list-sdks"], lines.Seen.Select(seen => seen.Line));
        Assert.Equal([waits.Line()], output.Untold);
        Assert.Same(unwritable, report.Unsaid);
        Assert.Equal(
            (HarnessExit.FileFailed, "'a' down: [\"dotnet\", \"--version\"] exited 0, then [\"dotnet\", \"--list-sdks\"] exited 0. Then, met beside it: "
                + "a line of it could not be told, or a process slot of it given back: There is not enough space on the disk."),
            (outcome.ExitCode, outcome.Message));
    }

    /// <summary>
    /// A typed up whose line cannot be told - the one naming its next command, one its command prints to either stream, or
    /// the one saying what its command's end could not reach or end - ends there, the line's failure raised and no command
    /// after it run: what it would bring up is not brought up untold. The failure of a file, by itself, is raised in its own
    /// code and words, 16, as several raised together are - never read as a defect, 70 - the failure carried as what it
    /// began as. One its command prints is raised once that command has ended, so what ran says how it exited; and what is
    /// raised carries up's document, saying each command that ran and each not run, which the command answers with under
    /// --json in place of one saying nothing ran. Red where up's lines are kept as down's are, or where a printed line's
    /// failure is read as a cause the commands end of (SetUpService.RunAsync), where a printed line's failure loses how its
    /// command exited (UntoldLines), where one is read as a defect (KnownCauses.UnplacedInOtherWords), or where what is raised
    /// carries no document of up's (RaisedDocuments.Carry).
    /// </summary>
    [Theory]
    [InlineData("[\"dotnet\", \"--version\"]")]
    [InlineData("printed by dotnet --info")]
    [InlineData("complained by dotnet --info")]
    [InlineData("'a': process 4242 could not be ended")]
    public async Task ATypedUpWhoseLineCannotBeTold_EndsThere_TheFailureRaised_CarryingWhatRan(string untellable)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var why = new IOException("the console has gone");
        var output = new UntellableOutput(harness.Output, line => line.Contains(untellable, StringComparison.Ordinal), why);
        var lines = new LinesSeen(() => string.Empty) { Prints = true, Leaves = line => line == "dotnet --info" ? "process 4242 could not be ended" : null };
        var up = SetUpLine.Everywhere(SetUpSequence.InOrder([SetUpCommand.Of("dotnet", "--info"), SetUpCommand.Of("dotnet", "--version")]));
        var admission = AdmissionKit.Admission(harness, temp.Combine(".state", "admission.json"), new ScriptedGauge(10), new ManualClock());
        var service = Typed(harness, temp, up, lines, admission, output: output);

        var raised = await Assert.ThrowsAsync<HarnessException>(() => service.RunAsync(temp.Path, SetUpDirection.Up, "a", NoInputs, Token));
        var meaning = KnownCauses.Meaning(raised);
        var carried = RaisedDocuments.Of(raised, SetUpService.UpCommand, meaning.ExitCode, meaning.Message);

        Assert.Same(why, KnownCauses.FirstEnd(raised));
        Assert.Equal((HarnessExit.FileFailed, "the console has gone.", false), (meaning.ExitCode, meaning.Message, meaning.Defect));
        Assert.Equal(["dotnet --info"], lines.Seen.Select(seen => seen.Line));
        Assert.Null(RaisedDocuments.Of(raised, SetUpService.DownCommand, meaning.ExitCode, meaning.Message));
        Assert.NotNull(carried);

        using var document = JsonDocument.Parse(carried);
        var root = document.RootElement;
        var ran = Assert.Single(root.GetProperty("ran").EnumerateArray());

        Assert.Equal(["exitCode", "summary", "direction", "name", "inputs", "platform", "directory", "ran", "notRun"], root.EnumerateObject().Select(member => member.Name));
        Assert.Equal(
            (meaning.ExitCode, meaning.Message, SetUpService.UpCommand, "a"),
            (root.GetProperty("exitCode").GetInt32(), root.GetProperty("summary").GetString(), root.GetProperty("direction").GetString(), root.GetProperty("name").GetString()));
        Assert.Equal(["dotnet", "--info"], ran.GetProperty("command").EnumerateArray().Select(word => word.GetString()));
        Assert.Equal(0, ran.GetProperty("exitCode").GetInt32());
        Assert.Equal(["dotnet --version"], root.GetProperty("notRun").EnumerateArray().Select(words => string.Join(' ', words.EnumerateArray().Select(word => word.GetString()))));
    }

    /// <summary>
    /// A typed up whose command's two output streams both fail once that command has ended raises both together, neither
    /// dropped for the other, in the code one alone is raised in, 16 - never a defect's - carrying up's document as one
    /// failure does (UntoldLines.Met, RaisedDocuments). Red where only the first stream's failure is raised.
    /// </summary>
    [Fact]
    public async Task ATypedUpWhoseStreamsBothFail_RaisesBothTogether()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var why = new IOException("the console has gone");
        var closed = new IOException("the pipe is being closed");
        var failing = new UntellableOutput(harness.Output, line => line == "printed by dotnet --info", why);
        var output = new UntellableOutput(failing, line => line == "complained by dotnet --info", closed);
        var lines = new LinesSeen(() => string.Empty) { Prints = true };
        var up = SetUpLine.Everywhere(SetUpSequence.InOrder([SetUpCommand.Of("dotnet", "--info"), SetUpCommand.Of("dotnet", "--version")]));
        var admission = AdmissionKit.Admission(harness, temp.Combine(".state", "admission.json"), new ScriptedGauge(10), new ManualClock());
        var service = Typed(harness, temp, up, lines, admission, output: output);

        var raised = await Assert.ThrowsAnyAsync<Exception>(() => service.RunAsync(temp.Path, SetUpDirection.Up, "a", NoInputs, Token));
        var meaning = KnownCauses.MeaningAmong(raised);

        Assert.Equal(["printed by dotnet --info"], failing.Untold);
        Assert.Equal(["complained by dotnet --info"], output.Untold);
        Assert.Equal([why, closed], KnownCauses.EachKept(raised));
        Assert.Equal("the console has gone. Then, met beside it: the pipe is being closed.", meaning.Message);
        Assert.Equal((HarnessExit.FileFailed, meaning.Message, false), (KnownCauses.Meaning(raised).ExitCode, KnownCauses.Meaning(raised).Message, KnownCauses.Meaning(raised).Defect));
        Assert.Equal(["dotnet --info"], lines.Seen.Select(seen => seen.Line));
        Assert.NotNull(RaisedDocuments.Of(raised, SetUpService.UpCommand, meaning.ExitCode, meaning.Message));
    }

    /// <summary>
    /// A typed down whose command's end could not reach or end every process it left, and whose line saying so cannot be told,
    /// runs every down command all the same and says that line's failure after what ran, as it says any other line of it that
    /// could not be told. Red where that line is told past the keeper of bringing the set-up down, so its failure ends the
    /// down there with the set-up left up (SetUpService.RunAsync, BringingDown.Tell).
    /// </summary>
    [Fact]
    public async Task ATypedDownWhoseLineOfWhatItsEndCouldNotReachCannotBeTold_RunsEveryCommand_AndSaysItAfterWhatRan()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var unwritable = new IOException("There is not enough space on the disk.");
        var output = new UntellableOutput(harness.Output, line => line == "'a': process 4242 could not be ended", unwritable);
        var lines = new LinesSeen(() => string.Empty) { Leaves = line => line == "dotnet --version" ? "process 4242 could not be ended" : null };
        var down = SetUpLine.Everywhere(SetUpSequence.InOrder([SetUpCommand.Of("dotnet", "--version"), SetUpCommand.Of("dotnet", "--list-sdks")]));
        var admission = AdmissionKit.Admission(harness, temp.Combine(".state", "admission.json"), new ScriptedGauge(10), new ManualClock());
        var service = Typed(harness, temp, SetUpLine.Of("dotnet", "--info"), lines, admission, down: down, output: output);

        var report = await service.RunAsync(temp.Path, SetUpDirection.Down, "a", NoInputs, Token);
        var outcome = SetUpReports.Render(report, json: false);

        Assert.Equal(["dotnet --version", "dotnet --list-sdks"], lines.Seen.Select(seen => seen.Line));
        Assert.Equal(["'a': process 4242 could not be ended"], output.Untold);
        Assert.Same(unwritable, report.Unsaid);
        Assert.Equal(
            (HarnessExit.FileFailed, "'a' down: [\"dotnet\", \"--version\"] exited 0, then [\"dotnet\", \"--list-sdks\"] exited 0. Then, met beside it: "
                + "a line of it could not be told, or a process slot of it given back: There is not enough space on the disk."),
            (outcome.ExitCode, outcome.Message));
    }

    /// <summary>
    /// A typed down that raises past its commands' causes - a defect of this tool's, or a failure of a file, once an earlier
    /// command's line met a place the walk could not see past - keeps what bringing it down had met: what it raised is
    /// raised with that beside it, the end it began as first, read by what each is (KnownCauses.BesideFailure,
    /// KnownCauses.MeaningAmong) - 70 for the defect, 13 for the failure of a file, as the place makes it, the place said
    /// after either - carrying down's document of what ran and what did not (RaisedDocuments). Red where what bringing it
    /// down met is dropped, or said in place of what ended it, or a failure of a file is raised as it came.
    /// </summary>
    /// <param name="file">Whether what the run raised is a failure of a file, rather than a defect.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ATypedDownThatRaisesPastItsCauses_RaisesWhatItMetBesideIt(bool file)
    {
        using var temp = new TempDirectory();
        using var state = new TempDirectory();
        var harness = new HarnessFactory();
        var place = new UntoldPathException(state.Combine("console"), state.Path, UntoldPast.Why);
        Exception defect = file ? new IOException("There is not enough space on the disk.") : new InvalidOperationException("the table is broken");
        var output = new UntellableOutput(harness.Output, line => line == "printed by dotnet --version", place);
        var lines = new LinesSeen(() => string.Empty) { Prints = true, Raises = line => line == "dotnet --info" ? defect : null };
        var down = SetUpLine.Everywhere(SetUpSequence.InOrder([SetUpCommand.Of("dotnet", "--version"), SetUpCommand.Of("dotnet", "--info")]));
        var admission = AdmissionKit.Admission(harness, temp.Combine(".state", "admission.json"), new ScriptedGauge(10), new ManualClock());
        var service = Typed(harness, temp, down, lines, admission, down: down, output: output);

        var raised = await Assert.ThrowsAnyAsync<Exception>(() => service.RunAsync(temp.Path, SetUpDirection.Down, "a", NoInputs, Token));
        var meaning = KnownCauses.MeaningAmong(raised);
        var carried = RaisedDocuments.Of(raised, SetUpService.DownCommand, meaning.ExitCode, meaning.Message);

        Assert.Equal([defect, place], KnownCauses.EachKept(raised));
        Assert.Equal(
            file
                ? (HarnessExit.Refused, $"There is not enough space on the disk. Then, met beside it: {KnownCauses.Refusal(place).Message}", false)
                : (HarnessExit.InternalError, $"Unexpected InvalidOperationException: the table is broken. Then, met beside it: {KnownCauses.Refusal(place).Message}", true),
            (meaning.ExitCode, meaning.Message, meaning.Defect));
        Assert.Equal(["printed by dotnet --version"], output.Untold);
        Assert.NotNull(carried);

        using var document = JsonDocument.Parse(carried);
        var root = document.RootElement;

        Assert.Equal(["dotnet --version"], root.GetProperty("ran").EnumerateArray().Select(ran => string.Join(' ', ran.GetProperty("command").EnumerateArray().Select(word => word.GetString()))));
        Assert.Equal(["dotnet --info"], root.GetProperty("notRun").EnumerateArray().Select(words => string.Join(' ', words.EnumerateArray().Select(word => word.GetString()))));
    }

    /// <summary>
    /// A typed up's command whose slot's ask ended of a defect of this tool beside a file's failure is raised as it came: a
    /// defect is never said as a cause the commands end of, alone or beside another, for its words would pass for one this
    /// tool knows; what ran before it is still said under --json, carried with it - whichever of the two was met first. Red
    /// where a defect beside a failure is read as a cause the commands end of (SetUpCauses.Reads).
    /// </summary>
    /// <param name="defectFirst">Whether the defect was met first, the failure beside it.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ATypedUpWhoseSlotsAskEndedOfADefectBesideAFailure_RaisesItAsItCame_SayingWhatRan(bool defectFirst)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var lines = new LinesSeen(() => string.Empty);
        var full = new IOException("There is not enough space on the disk.");
        var broken = new InvalidOperationException("the slots' table is broken");
        var defect = defectFirst ? KnownCauses.BesideFailure(broken, full) : KnownCauses.BesideFailure(full, broken);
        var up = SetUpLine.Everywhere(SetUpSequence.InOrder([SetUpCommand.Of("dotnet", "--version"), SetUpCommand.Of("dotnet", "build")]));
        var admission = AdmissionKit.Admission(harness, temp.Combine(".state", "admission.json"), new ScriptedGauge(10), new ManualClock());
        var service = Typed(harness, temp, up, lines, admission, rules: (_, _) => throw defect);
        var meaning = KnownCauses.Meaning(defect);

        var raised = await Assert.ThrowsAsync<AggregateException>(() => service.RunAsync(temp.Path, SetUpDirection.Up, "a", NoInputs, Token));
        var carried = RaisedDocuments.Of(raised, SetUpService.UpCommand, meaning.ExitCode, meaning.Message);

        Assert.Same(defect, raised);
        Exception[] met = defectFirst ? [broken, full] : [full, broken];

        Assert.Equal(met, KnownCauses.EachKept(raised));
        Assert.True(meaning.Defect);
        Assert.Equal(["dotnet --version"], lines.Seen.Select(seen => seen.Line));
        Assert.NotNull(carried);

        using var document = JsonDocument.Parse(carried);
        var root = document.RootElement;

        Assert.Equal(["dotnet --version"], root.GetProperty("ran").EnumerateArray().Select(ran => string.Join(' ', ran.GetProperty("command").EnumerateArray().Select(word => word.GetString()))));
        Assert.Equal(["dotnet build"], root.GetProperty("notRun").EnumerateArray().Select(words => string.Join(' ', words.EnumerateArray().Select(word => word.GetString()))));
    }

    /// <summary>
    /// A typed up's command whose line could not be told before its run raised - its output read no more - raises what ended
    /// it with the line's failure beside it, neither dropped for the other, read by what each is (KnownCauses.MeaningAmong),
    /// in the code of the end they began as - 3, unmeasured, as that end alone ends (KnownCauses.UnplacedCode), never a file
    /// failure's 16 - carrying up's document (SetUpService.RunAsync, UntoldLines.Met). Red where what the command could not
    /// tell is dropped once anything but a stop ends it, or where the child's unread output is read as any file failure.
    /// </summary>
    [Fact]
    public async Task ATypedUpWhoseRunRaisesAfterALineOfItCouldNotBeTold_RaisesBothTogether()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var why = new IOException("the console has gone");
        var unread = new ChildOutputUnreadException("dotnet", new IOException("the pipe is broken"), uncontained: null);
        var output = new UntellableOutput(harness.Output, line => line == "printed by dotnet --info", why);
        var lines = new LinesSeen(() => string.Empty) { Prints = true, Raises = line => line == "dotnet --info" ? unread : null };
        var up = SetUpLine.Everywhere(SetUpSequence.InOrder([SetUpCommand.Of("dotnet", "--info"), SetUpCommand.Of("dotnet", "--version")]));
        var admission = AdmissionKit.Admission(harness, temp.Combine(".state", "admission.json"), new ScriptedGauge(10), new ManualClock());
        var service = Typed(harness, temp, up, lines, admission, output: output);

        var raised = await Assert.ThrowsAnyAsync<Exception>(() => service.RunAsync(temp.Path, SetUpDirection.Up, "a", NoInputs, Token));
        var meaning = KnownCauses.Meaning(raised);

        Assert.Equal([unread, why], KnownCauses.EachKept(raised));
        Assert.Equal(
            (LegExit.InputsMoved, "what 'dotnet' wrote could be read no more, so it was stopped: the pipe is broken. Then, met beside it: the console has gone.", false),
            (meaning.ExitCode, meaning.Message, meaning.Defect));
        Assert.Equal(["printed by dotnet --info"], output.Untold);
        Assert.Equal(["dotnet --info"], lines.Seen.Select(seen => seen.Line));
        Assert.NotNull(RaisedDocuments.Of(raised, SetUpService.UpCommand, meaning.ExitCode, meaning.Message));
    }

    /// <summary>
    /// A typed up's command that holds a process slot, whose line could not be told before its run raised - its output read
    /// no more - and whose slot then could not be given back, a place the walk could not see past met in this machine's slot
    /// records, raises what ended it with each of what it could not tell beside it, the slot's place before the line, none
    /// dropped - refused, 13, as the place among them makes it (SetUpService.GiveBack, UntoldLines.Met). Red where giving a
    /// slot back beside an end that is no stop raises what it met in place of the command's kept lines.
    /// </summary>
    [Fact]
    public async Task ATypedUpHoldingASlotWhoseRunRaisesAfterALineOfItCouldNotBeTold_RaisesItsSlotsPlaceAndTheLineTogether()
    {
        using var temp = new TempDirectory();
        using var state = new TempDirectory();
        var harness = new HarnessFactory();
        var record = temp.Combine(".state", "admission.json");
        var untold = new UntoldPathException(MachineDispatchQueue.ProcessPathFor(record), state.Path, UntoldPast.Why);
        var files = new LegRunServiceTests.RecordUntold(harness.FileSystem, MachineDispatchQueue.ProcessPathFor(record), untold);
        var why = new IOException("the console has gone");
        var unread = new ChildOutputUnreadException("dotnet", new IOException("the pipe is broken"), uncontained: null);
        var output = new UntellableOutput(harness.Output, line => line == "printed by dotnet build", why);
        var lines = new LinesSeen(() => string.Empty)
        {
            Prints = true,
            Raises = line =>
            {
                if (line != "dotnet build")
                {
                    return null;
                }

                files.Arm();
                return unread;
            },
        };
        var up = SetUpLine.Everywhere(SetUpSequence.InOrder([SetUpCommand.Of("dotnet", "build"), SetUpCommand.Of("dotnet", "--version")]));
        var admission = AdmissionKit.Admission(harness, record, new ScriptedGauge(10), new ManualClock(), fileSystem: files);
        var service = Typed(harness, temp, up, lines, admission, output: output);

        var raised = await Assert.ThrowsAnyAsync<Exception>(() => service.RunAsync(temp.Path, SetUpDirection.Up, "a", NoInputs, Token));
        var each = KnownCauses.EachKept(raised).ToList();

        Assert.Equal(3, each.Count);
        Assert.Same(unread, each[0]);
        Assert.Same(untold, KnownCauses.PlaceAmong(each[1]));
        Assert.Same(why, each[2]);
        Assert.Equal(HarnessExit.Refused, KnownCauses.MeaningAmong(raised).ExitCode);
        Assert.Equal(["printed by dotnet build"], output.Untold);
        Assert.Equal(["dotnet build"], lines.Seen.Select(seen => seen.Line));
    }

    /// <summary>
    /// A typed down whose command could not tell a line before the next command's run raised - its output read no more -
    /// raises what ended it with what bringing the set-up down had met beside it, that end first (KnownCauses.BesideFailure),
    /// in the code of the end they began as: 3, unmeasured, as that end alone ends (KnownCauses.UnplacedCode), never a file
    /// failure's 16. Red where the child's unread output is read as any file failure once something is met beside it.
    /// </summary>
    [Fact]
    public async Task ATypedDownWhoseRunRaisesAfterALineOfItCouldNotBeTold_EndsInTheCodeOfWhatEndedIt()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var why = new IOException("the console has gone");
        var unread = new ChildOutputUnreadException("dotnet", new IOException("the pipe is broken"), uncontained: null);
        var output = new UntellableOutput(harness.Output, line => line == "printed by dotnet --version", why);
        var lines = new LinesSeen(() => string.Empty) { Prints = true, Raises = line => line == "dotnet --info" ? unread : null };
        var down = SetUpLine.Everywhere(SetUpSequence.InOrder([SetUpCommand.Of("dotnet", "--version"), SetUpCommand.Of("dotnet", "--info")]));
        var admission = AdmissionKit.Admission(harness, temp.Combine(".state", "admission.json"), new ScriptedGauge(10), new ManualClock());
        var service = Typed(harness, temp, down, lines, admission, down: down, output: output);

        var raised = await Assert.ThrowsAnyAsync<Exception>(() => service.RunAsync(temp.Path, SetUpDirection.Down, "a", NoInputs, Token));
        var meaning = KnownCauses.Meaning(raised);

        Assert.Equal([unread, why], KnownCauses.EachKept(raised));
        Assert.Equal(
            (LegExit.InputsMoved, "what 'dotnet' wrote could be read no more, so it was stopped: the pipe is broken. Then, met beside it: the console has gone.", false),
            (meaning.ExitCode, meaning.Message, meaning.Defect));
        Assert.Equal(["printed by dotnet --version"], output.Untold);
        Assert.Equal(["dotnet --version", "dotnet --info"], lines.Seen.Select(seen => seen.Line));
    }

    /// <summary>
    /// A typed up's command that prints a line which cannot be told and is then stopped ends as the stop does - 130, the
    /// command among those that ran with no exit code, those after it not run - and says that line's failure after it, as a
    /// down's is said: never lost behind the stop. Red where what could not be told is dropped once a stop ends the commands
    /// (SetUpService.RunAsync).
    /// </summary>
    [Fact]
    public async Task ATypedUpCommandStoppedAfterALineOfItCouldNotBeTold_SaysThatLineAfterTheStop()
    {
        using var temp = new TempDirectory();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var harness = new HarnessFactory();
        var why = new IOException("the console has gone");
        var output = new UntellableOutput(harness.Output, line => line == "printed by dotnet --info", why);
        var up = SetUpLine.Everywhere(SetUpSequence.InOrder([SetUpCommand.Of("dotnet", "--info"), SetUpCommand.Of("dotnet", "--version")]));
        var admission = AdmissionKit.Admission(harness, temp.Combine(".state", "admission.json"), new ScriptedGauge(10), new ManualClock());
        var service = Typed(harness, temp, up, new PrintsThenStopped(stop), admission, output: output);

        var report = await service.RunAsync(temp.Path, SetUpDirection.Up, "a", NoInputs, stop.Token);
        var outcome = SetUpReports.Render(report, json: false);

        Assert.Equal(["printed by dotnet --info"], output.Untold);
        Assert.Same(why, report.Unsaid);
        Assert.Equal([("dotnet --info", (int?)null)], report.Ran.Select(ran => (string.Join(' ', ran.Command), ran.ExitCode)));
        Assert.Equal(["dotnet --version"], report.NotRun.Select(words => string.Join(' ', words)));
        Assert.Equal(
            (HarnessExit.Cancelled, "set-up 'a' up command [\"dotnet\", \"--info\"] was stopped before it exited. Nothing ran before it; "
                + "[\"dotnet\", \"--version\"] was not run. Then, met beside it: a line of it could not be told, or a process slot of it "
                + "given back: the console has gone."),
            (outcome.ExitCode, outcome.Message));
    }

    /// <summary>
    /// A typed up's command that prints on and on once its output has gone tries its echo once on each stream: the first line
    /// of each that cannot be told ends that stream's echo, each line after it passed by, never tried (Echoes) - so the
    /// command raises those two failures, in work that grows with what it printed no faster than the lines do. Red where
    /// every line is tried and its failure kept.
    /// </summary>
    [Fact]
    public async Task ATypedUpWhoseOutputHasGone_TriesItsEchoOnceAStream_InWorkLinearInWhatItPrints()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var why = new IOException("the console has gone");
        var up = SetUpLine.Everywhere(SetUpSequence.InOrder([SetUpCommand.Of("dotnet", "--info"), SetUpCommand.Of("dotnet", "--version")]));
        var admission = AdmissionKit.Admission(harness, temp.Combine(".state", "admission.json"), new ScriptedGauge(10), new ManualClock());
        UntellableOutput? output = null;

        async Task Prints(int times)
        {
            output = new UntellableOutput(harness.Output, line => line.EndsWith("by dotnet --info", StringComparison.Ordinal), why);
            await Assert.ThrowsAnyAsync<Exception>(() => Typed(harness, temp, up, new LinesSeen(() => string.Empty) { Prints = true, Times = times }, admission, output: output)
                .RunAsync(temp.Path, SetUpDirection.Up, "a", NoInputs, Token));
        }

        // Once before it is counted, so what the first run alone makes is no part of what grows.
        await Prints(1);
        await LinearWork.HoldsAsync(times => () => Prints(times), 100);

        Assert.Equal(["printed by dotnet --info", "complained by dotnet --info"], output!.Untold);
    }

    /// <summary>
    /// A typed down whose output has gone runs each of its commands, each trying its echo once on each stream (Echoes), and
    /// says every failure it kept after what ran, raised together in one step (BringingDown.Met, KnownCauses.Together): in work
    /// linear in its commands, never in the square of them. Red where each failure kept is raised beside every one before
    /// it, read again at each, or where every line is tried.
    /// </summary>
    [Fact]
    public async Task ATypedDownWhoseOutputHasGone_SaysWhatEachCommandCouldNotTell_InWorkLinearInItsCommands()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var why = new IOException("the console has gone");
        var admission = AdmissionKit.Admission(harness, temp.Combine(".state", "admission.json"), new ScriptedGauge(10), new ManualClock());
        var lines = new LinesSeen(() => string.Empty) { Prints = true, Times = 2 };
        UntellableOutput? output = null;
        CommandOutcome? outcome = null;

        async Task Down(int commands)
        {
            output = new UntellableOutput(harness.Output, line => line.StartsWith("printed by ", StringComparison.Ordinal) || line.StartsWith("complained by ", StringComparison.Ordinal), why);

            var down = SetUpLine.Everywhere(SetUpSequence.InOrder([.. Enumerable.Repeat(SetUpCommand.Of("dotnet", "--info"), commands)]));
            var report = await Typed(harness, temp, SetUpLine.Of("dotnet", "--info"), lines, admission, down: down, output: output)
                .RunAsync(temp.Path, SetUpDirection.Down, "a", NoInputs, Token);

            outcome = SetUpReports.Render(report, json: false);
        }

        await Down(1);
        await LinearWork.HoldsAsync(commands => () => Down(commands), 50);

        Assert.Equal(2 * 150, output!.Untold.Count);
        Assert.Equal(HarnessExit.FileFailed, outcome!.ExitCode);
        Assert.EndsWith(" exited 0. Then, met beside it: a line of it could not be told, or a process slot of it given back: the console has gone.", outcome.Message, StringComparison.Ordinal);
    }

    internal static (MachineDispatchQueue Queue, string Record, SlotPlace Other, ManualClock Clock) HeldByAnother(HarnessFactory harness, TempDirectory temp)
    {
        var record = temp.Combine(".state", "admission.json");
        var clock = new ManualClock(new DateTimeOffset(2026, 12, 2, 12, 0, 0, TimeSpan.Zero));
        var queue = new MachineDispatchQueue(harness.FileSystem, harness.Output, harness.Identity, record, () => 1, clock: clock, machineProcesses: () => 1);
        var other = queue.Ask("run-other", "test", "other/s1of1", "local", "/src/other", null, 1, null, "/src/other", @class: DispatchClassName.Process);

        queue.Look(other);
        return (queue, record, other, clock);
    }

    /// <summary>
    /// The service a person's up and down run by, for the set-up <c>a</c> - brought up by <paramref name="up"/>, down by
    /// <paramref name="down"/>, dotnet, npm, git and <paramref name="tool"/>, where given, declared - its lines started by <paramref name="lines"/>, its slots taken
    /// through <paramref name="admission"/> by <paramref name="rule"/>, or the built-in values - or by what
    /// <paramref name="rules"/> answers, where it is given; its lines told to <paramref name="output"/>, or the factory's.
    /// </summary>
    private static SetUpService Typed(
        HarnessFactory harness,
        TempDirectory temp,
        SetUpLine up,
        IProcessRunner lines,
        LegAdmission admission,
        AdmissionRule? rule = null,
        SetUpLine? down = null,
        Func<string, CancellationToken, Task<(AdmissionRule Rule, string? Repository)>>? rules = null,
        string? tool = null,
        IHarnessOutput? output = null)
    {
        var config = new HarnessConfig
        {
            Tools = { new ToolConfig { Name = "dotnet" }, new ToolConfig { Name = "npm" }, new ToolConfig { Name = "git" } },
            SetUp = { ["a"] = new SetUpConfig { Up = up, Down = down ?? SetUpLine.Of("dotnet", "--info") } },
        };

        if (tool is not null)
        {
            config.Tools.Add(new ToolConfig { Name = tool });
        }

        return new SetUpService(
            HostDoubles.Loader(config, temp.Path, temp.Path),
            lines,
            harness.Platform,
            new ActionToolPolicy(harness.Platform),
            HostDoubles.Floors(harness.Platform, harness.ProcessRunner),
            Holds(harness, temp),
            output ?? harness.Output,
            new CommandSlots(admission, rules ?? ((_, _) => Task.FromResult((rule ?? AdmissionKit.Rule(), (string?)"/src/mine"))), harness.FileSystem, harness.Platform));
    }

    /// <summary>
    /// A process runner that starts nothing: <c>dotnet --info</c> prints <c>printed by dotnet --info</c> to its output and is
    /// then stopped by <paramref name="stop"/>, as an interrupt stops a command while it runs; any other line passes.
    /// </summary>
    private sealed class PrintsThenStopped(CancellationTokenSource stop) : IProcessRunner
    {
        public Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default)
        {
            if (request.Arguments is not ["--info"])
            {
                return Task.FromResult(new ProcessResult(0, string.Empty, string.Empty, TimeSpan.Zero, TimedOut: false));
            }

            request.OnOutputLine?.Invoke("printed by dotnet --info");
            stop.Cancel();
            return Task.FromException<ProcessResult>(new ProcessStoppedException(stop.Token));
        }

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command) => new(command, DssHarness.Core.Hosts.ProgramFound.OnPath, command);

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command, string startsIn) => Locate(command);
    }

    /// <summary>
    /// A process runner that starts nothing: each line it is asked to start is seen - its words as one line, who held the
    /// machine's process slots as it would have started, and the slot's record it is told - and passes, or ends as
    /// <see cref="Ends"/> says, printing a line to each stream first where it <see cref="Prints"/>, and leaving what
    /// <see cref="Leaves"/> says its end could not reach.
    /// </summary>
    private sealed class LinesSeen(Func<string> holders) : IProcessRunner
    {
        private readonly List<(string Line, string Holders, string? Slot)> _seen = [];

        /// <summary>Whether each line prints <c>printed by</c> itself to its output and <c>complained by</c> itself to its error, told its request as they come.</summary>
        public bool Prints { get; init; }

        /// <summary>How many times a line that <see cref="Prints"/> prints each of its two lines, in turn.</summary>
        public int Times { get; init; } = 1;

        /// <summary>What each line exits with, or raises as it starts.</summary>
        public Func<string, int> Ends { get; init; } = _ => 0;

        /// <summary>What each line's run raises once it has printed, in place of its result; none where it ends.</summary>
        public Func<string, Exception?> Raises { get; init; } = _ => null;

        /// <summary>What each line's end could not reach or end, said on its result; none where it reached everything.</summary>
        public Func<string, string?> Leaves { get; init; } = _ => null;

        /// <summary>Each line asked to start, in order.</summary>
        public IReadOnlyList<(string Line, string Holders, string? Slot)> Seen
        {
            get
            {
                lock (_seen)
                {
                    return [.. _seen];
                }
            }
        }

        public Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default)
        {
            var line = $"{ProgramTable.Name(request.FileName)} {string.Join(' ', request.Arguments)}";

            lock (_seen)
            {
                _seen.Add((
                    line,
                    holders(),
                    request.Environment.GetValueOrDefault(LegAdmission.ProcessSlotVariable)));
            }

            var ended = Ends(line);

            for (var time = 0; Prints && time < Times; time++)
            {
                request.OnOutputLine?.Invoke($"printed by {line}");
                request.OnErrorLine?.Invoke($"complained by {line}");
            }

            return Raises(line) is { } raised
                ? Task.FromException<ProcessResult>(raised)
                : Task.FromResult(new ProcessResult(ended, string.Empty, string.Empty, TimeSpan.Zero, TimedOut: false) { Uncontained = Leaves(line) });
        }

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command) => new(command, DssHarness.Core.Hosts.ProgramFound.OnPath, command);

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command, string startsIn) => Locate(command);
    }
}
