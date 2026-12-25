using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.Output;
using DssHarness.Core.Results;
using DssHarness.Core.Runners;

namespace DssHarness.Tests;

/// <summary>What has to be confirmed before an expected exception excuses anything.</summary>
public sealed class RunCheckGateTests
{
    [Fact]
    public async Task ConfirmAsync_ExcusesNothing_WhenACheckFails()
    {
        // The whole point of the gate. Unconfirmed, the failure stays genuine: an unconditional
        // excusal hides the regression it was written to explain.
        var entry = ExpectedExceptionMatcherTests.Entry(
            messages: ["busy"],
            runChecks: [Check("probe", new RunCheckExpectation { Success = true })]);

        var result = await ConfirmAsync(entry, _ => RunOutcome.Failed(20, "the probe failed too"));

        Assert.False(result.Confirmed);
        Assert.False(result.Unconditional);
        Assert.Contains("expected success True but reported False", Assert.Single(result.Reasons), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ConfirmAsync_Confirms_WhenEveryCheckAgrees()
    {
        var entry = ExpectedExceptionMatcherTests.Entry(
            messages: ["busy"],
            runChecks:
            [
                Check("probe", new RunCheckExpectation { Success = true }),
                Check("probe-two", new RunCheckExpectation { ResultCode = 0, Message = "quiet" }),
            ]);

        var result = await ConfirmAsync(entry, _ => RunOutcome.Ok("the device was quiet"));

        Assert.True(result.Confirmed);
        Assert.Equal(2, result.Checks.Count);
        Assert.All(result.Checks, check => Assert.True(check.Passed));
    }

    [Fact]
    public async Task ConfirmAsync_RequiresTheSameFourFields_WhenSameExceptionIsAsked()
    {
        var entry = ExpectedExceptionMatcherTests.Entry(
            messages: ["busy"],
            message: "excused: the device was busy",
            runChecks: [Check("probe", new RunCheckExpectation { SameException = true })]);

        var same = await ConfirmAsync(
            entry,
            _ => new RunOutcome(false, true, 0, "excused: the device was busy"));

        Assert.True(same.Confirmed);

        // One field differing is a different failure, and a check that passed on it would confirm
        // an entry measured on something else.
        var different = await ConfirmAsync(
            entry,
            _ => new RunOutcome(false, true, 0, "excused: the device was missing"));

        Assert.False(different.Confirmed);
        Assert.Contains("expected the same exception as the entry", Assert.Single(different.Reasons), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ConfirmAsync_CountsStepsInsideTheFailingUnitsOwnWindow_AndNowhereElse()
    {
        var entry = ExpectedExceptionMatcherTests.Entry(
            messages: ["busy"],
            runChecks: [Check("probe", new RunCheckExpectation(), minSteps: 2, minStepSeconds: 5)]);

        var window = FailureWindow.Extract(FailureWindowTests.Output(), "corpus/case-7");

        Assert.NotNull(window);

        RunStep[] inside =
        [
            new(FailureWindowTests.At(15), TimeSpan.FromSeconds(30), "inside"),
            new(FailureWindowTests.At(35), TimeSpan.FromSeconds(30), "inside"),
        ];

        Assert.True((await ConfirmAsync(entry, _ => RunOutcome.Ok("quiet"), window, inside)).Confirmed);

        // Two steps of the same length, recorded during the same run, but outside the window of the
        // unit that failed. They excuse nothing: that is exactly the once-per-run sample this gate
        // refuses to be.
        RunStep[] outside =
        [
            new(FailureWindowTests.At(5), TimeSpan.FromSeconds(30), "before the unit started"),
            new(FailureWindowTests.At(60), TimeSpan.FromSeconds(30), "after the verdict"),
        ];

        var result = await ConfirmAsync(entry, _ => RunOutcome.Ok("quiet"), window, outside);

        Assert.False(result.Confirmed);
        Assert.Contains("but counted 0", Assert.Single(result.Reasons), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ConfirmAsync_ExcusesNothing_WhenNoWindowCouldBeEstablished()
    {
        // An unfinished window is not evidence of a quiet machine; it is the absence of evidence.
        var entry = ExpectedExceptionMatcherTests.Entry(
            messages: ["busy"],
            runChecks: [Check("probe", new RunCheckExpectation(), minSteps: 1, minStepSeconds: 1)]);

        var result = await ConfirmAsync(
            entry,
            _ => RunOutcome.Ok("quiet"),
            window: null,
            steps: [new RunStep(FailureWindowTests.At(15), TimeSpan.FromSeconds(30), "somewhere")]);

        Assert.False(result.Confirmed);
        Assert.Contains("could not be established", Assert.Single(result.Reasons), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ConfirmAsync_ExcusesNothing_WhenTheCheckedRunnerCouldNotBeRun()
    {
        var entry = ExpectedExceptionMatcherTests.Entry(
            messages: ["busy"],
            runChecks: [Check("probe", new RunCheckExpectation { Success = true })]);

        var result = await new RunCheckGate(Output()).ConfirmAsync(
            Scope(),
            entry,
            window: null,
            steps: [],
            (_, _) => throw new HarnessException(HarnessExit.HostUnavailable, "the host was unreachable"),
            TestContext.Current.CancellationToken);

        Assert.False(result.Confirmed);
        Assert.Contains("could not be run", Assert.Single(result.Reasons), StringComparison.Ordinal);
    }

    /// <summary>
    /// A check whose own run could not watch its inputs was not run, as one refused was not: it confirms nothing, and
    /// says why in the refusal's words - never leaving the run that carries it to be called unmeasured.
    /// </summary>
    [Fact]
    public async Task ConfirmAsync_ExcusesNothing_WhenTheCheckedRunnersInputsCouldNotBeWatched()
    {
        var entry = ExpectedExceptionMatcherTests.Entry(
            messages: ["busy"],
            runChecks: [Check("probe", new RunCheckExpectation { Success = true })]);
        var unwatched = InputsUnwatchedException.BySystem(new IOException(ScriptedWatchKind.SystemsWords));

        var result = await new RunCheckGate(Output()).ConfirmAsync(
            Scope(),
            entry,
            window: null,
            steps: [],
            (_, _) => throw unwatched,
            TestContext.Current.CancellationToken);

        Assert.False(result.Confirmed);
        Assert.Equal($"probe: could not be run ({unwatched.Message}), so nothing confirms the entry", Assert.Single(result.Reasons));
    }

    [Fact]
    public async Task ConfirmAsync_Refuses_ACheckThatNamesItsOwnRunner()
    {
        var entry = ExpectedExceptionMatcherTests.Entry(
            messages: ["busy"],
            runChecks: [Check("corpus", new RunCheckExpectation { Success = true })]);

        var exception = await Assert.ThrowsAsync<HarnessException>(
            () => ConfirmAsync(entry, _ => RunOutcome.Ok("quiet")));

        Assert.Equal(HarnessExit.Refused, exception.ExitCode);
        Assert.Contains("would either recurse or confirm itself", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ConfirmAsync_ReportsAnEntryWithNoChecksAsUnconditional()
    {
        var result = await ConfirmAsync(
            ExpectedExceptionMatcherTests.Entry(messages: ["busy"]),
            _ => RunOutcome.Ok("quiet"));

        Assert.True(result.Confirmed);
        Assert.True(result.Unconditional);
        Assert.Empty(result.Checks);
    }

    [Fact]
    public async Task ConfirmAsync_InvokesEveryCheckedRunnerByName()
    {
        var invoked = new List<string>();
        var entry = ExpectedExceptionMatcherTests.Entry(
            messages: ["busy"],
            runChecks:
            [
                Check("probe", new RunCheckExpectation()),
                Check("probe-two", new RunCheckExpectation()),
            ]);

        await new RunCheckGate(Output()).ConfirmAsync(
            Scope(),
            entry,
            window: null,
            steps: [],
            (check, _) =>
            {
                invoked.Add(check.Runner);
                return Task.FromResult(RunOutcome.Ok("quiet"));
            },
            TestContext.Current.CancellationToken);

        Assert.Equal(["probe", "probe-two"], invoked);
    }

    /// <summary>
    /// A check's records go by the runner it names, and where another check of the entry names it too - in any case, or by a
    /// name kept as the same directory - by its own place in the entry as well, so the second never writes over what the first
    /// measured.
    /// </summary>
    [Fact]
    public async Task ConfirmAsync_GivesEachCheckAPlaceOfItsOwn_NumberedOnlyWhereTwoNameOneRunner()
    {
        var asked = new List<RunCheckCall>();
        var entry = ExpectedExceptionMatcherTests.Entry(
            messages: ["busy"],
            runChecks: [.. new[] { "quiet", "alone", "Quiet", "a:b", "a/b" }.Select(runner => Check(runner, new RunCheckExpectation()))]);

        await new RunCheckGate(Output()).ConfirmAsync(
            Scope(),
            entry,
            window: null,
            steps: [],
            (check, _) =>
            {
                asked.Add(check);
                return Task.FromResult(RunOutcome.Ok("quiet"));
            },
            TestContext.Current.CancellationToken);

        Assert.Equal(
            [new RunCheckCall("quiet", "quiet (1/5)"), new("alone", "alone"), new("Quiet", "Quiet (3/5)"), new("a:b", "a:b (4/5)"), new("a/b", "a/b (5/5)")],
            asked);
    }

    /// <summary>
    /// A check asking for a marker a step prints means the run reported it, not that the harness's
    /// own summary sentence happened to contain it. The documented example expects exactly that,
    /// and could not match before: a step's output never reached the outcome.
    /// </summary>
    [Fact]
    public async Task ConfirmAsync_MatchesAMessage_AgainstWhatTheStepsPrinted()
    {
        var entry = ExpectedExceptionMatcherTests.Entry(
            messages: ["busy"],
            runChecks: [Check("probe", new RunCheckExpectation { Message = "steps=" })]);

        var result = await ConfirmAsync(
            entry,
            _ => RunOutcome.Ok("2 step(s) passed", PhaseOutput.Of("measuring\nsteps=41\ndone")));

        Assert.True(result.Confirmed);
    }

    /// <summary>
    /// A message is looked for in what the steps printed a line at a time, and no further than the line that carries it:
    /// what a run's steps print together can be larger than any text the harness could hold.
    /// </summary>
    [Fact]
    public async Task ConfirmAsync_LooksForAMessage_ALineAtATime_NoFurtherThanTheLineThatCarriesIt()
    {
        var entry = ExpectedExceptionMatcherTests.Entry(
            messages: ["busy"],
            runChecks: [Check("probe", new RunCheckExpectation { Message = "steps=" })]);

        var result = await ConfirmAsync(
            entry,
            _ => RunOutcome.Ok(
                "2 step(s) passed",
                new PhaseOutputTests.ReadUpTo(line => line.Contains("steps=", StringComparison.Ordinal), "measuring", "steps=41", "done")));

        Assert.True(result.Confirmed);
    }

    /// <summary>
    /// What a checked run's steps printed, where it cannot be read back from their logs, is never read as steps that
    /// printed nothing - which would say no step printed the message, and excuse nothing for a reason nobody measured:
    /// it is said as unread.
    /// </summary>
    [Fact]
    public async Task ConfirmAsync_SaysOutputThatCouldNotBeReadBack_NeverThatNoStepPrintedTheMessage()
    {
        var entry = ExpectedExceptionMatcherTests.Entry(
            messages: ["busy"],
            runChecks: [Check("probe", new RunCheckExpectation { Message = "steps=" })]);

        var unread = await Assert.ThrowsAsync<PhaseOutputUnreadException>(
            () => ConfirmAsync(entry, _ => RunOutcome.Ok("2 step(s) passed", new PhaseOutputTests.Unread())));

        Assert.Equal(PhaseOutputTests.Unread.Said, unread.Message);
    }

    [Fact]
    public async Task ConfirmAsync_StillMatchesAMessage_AgainstTheOutcomesOwnSentence()
    {
        var entry = ExpectedExceptionMatcherTests.Entry(
            messages: ["busy"],
            runChecks: [Check("probe", new RunCheckExpectation { Message = "quiet" })]);

        var result = await ConfirmAsync(entry, _ => RunOutcome.Ok("the device was quiet"));

        Assert.True(result.Confirmed);
    }

    [Fact]
    public async Task ConfirmAsync_Refuses_WhenNeitherTheMessageNorAnyStepCarriesIt()
    {
        var entry = ExpectedExceptionMatcherTests.Entry(
            messages: ["busy"],
            runChecks: [Check("probe", new RunCheckExpectation { Message = "steps=" })]);

        var result = await ConfirmAsync(
            entry,
            _ => RunOutcome.Ok("2 step(s) passed", PhaseOutput.Of("measuring\ndone")));

        Assert.False(result.Confirmed);
        Assert.Contains("no step printed it", Assert.Single(result.Reasons), StringComparison.Ordinal);
    }

    private static Task<RunCheckGateResult> ConfirmAsync(
        ExpectedException entry,
        Func<string, RunOutcome> respond,
        FailureWindow? window = null,
        IReadOnlyList<RunStep>? steps = null)
        => new RunCheckGate(Output()).ConfirmAsync(
            Scope(),
            entry,
            window,
            steps ?? [],
            (check, _) => Task.FromResult(respond(check.Runner)),
            TestContext.Current.CancellationToken);

    private static RunCheck Check(
        string runner,
        RunCheckExpectation expects,
        int minSteps = 0,
        double minStepSeconds = 0)
        => new()
        {
            PredefinedRunner = runner,
            Expects = expects,
            MinStepsInFailureWindow = minSteps,
            MinStepSeconds = minStepSeconds,
        };

    private static RunnerScope Scope() => new("corpus", ["linux-arm64-qemu"], []);

    private static IHarnessOutput Output()
        => new ConsoleHarnessOutput(new StringWriter(), new StringWriter(), verbose: false);
}
