using System.Runtime.ExceptionServices;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Results;

namespace DssHarness.Tests;

/// <summary>
/// The step runner of a test that ends each session of a run by what the run did, never by a clock: it answers as the
/// runner it wraps does, and counts every step the engine asks for. The engine asks a step on its loop's thread, one at
/// a time, so the count is the loop's own tally of the work it started. A session runs under <see cref="Token"/>. The
/// engine asking for one step past the work the test declared for the session is a run that would never end, and the
/// session is ended there by that token - the test fails as soon as the step is asked, and the failure names it
/// (<see cref="Ended"/>). A session the engine ends by its own word is held to the count: one that asked for fewer steps
/// fails on it. A loop stuck on nothing asks for no step, so it is past no count: the run is then quiet, and the wait for its
/// session's end fails saying so (<see cref="StepStarts.Ended{T}(Task{T}, string)"/>).
/// </summary>
/// <param name="runner">The runner that answers the steps as the test scripted them.</param>
/// <param name="testToken">The test's own token.</param>
internal sealed class SessionSteps(IFlowStepRunner runner, CancellationToken testToken) : IFlowStepRunner, IHoldsStepStarts, IDisposable
{
    private readonly CancellationTokenSource _end = CancellationTokenSource.CreateLinkedTokenSource(testToken);
    private readonly List<string> _asked = [];
    private int _from;
    private int? _until;

    /// <summary>
    /// The token a session of the run runs under: the test's own, ended besides where the engine asks for a step past the
    /// work declared for the session (<see cref="WorkIs"/>).
    /// </summary>
    public CancellationToken Token => _end.Token;

    /// <summary>The first step the engine asked for past the work declared for the session it was declared for; null where it asked for none.</summary>
    public string? Past { get; private set; }

    /// <summary>
    /// Declares the work of the session to come: the <paramref name="steps"/> the engine is to ask this runner for before
    /// the session ends. A test that starts its session itself calls this before it starts it, and ends it by
    /// <see cref="Ended"/>; the <see cref="EndedAsync(FlowCoordinator, int)"/> of a test that does not calls it for it.
    /// </summary>
    /// <param name="steps">How many steps the session asks for, in whatever order they start: steps ready together start together.</param>
    public void WorkIs(int steps)
    {
        _from = _asked.Count;
        _until = _from + steps;
        Past = null;
    }

    /// <summary>
    /// The session of <paramref name="coordinator"/> to its end, held to the <paramref name="steps"/> the run asks for
    /// in it (<see cref="Ended"/>).
    /// </summary>
    /// <param name="coordinator">The coordinator whose session runs.</param>
    /// <param name="steps">How many steps the session asks for.</param>
    /// <returns>How the engine ended the session.</returns>
    public async Task<FlowSessionEnd> EndedAsync(FlowCoordinator coordinator, int steps)
    {
        WorkIs(steps);
        var session = coordinator.Said(coordinator.RunAsync(Token));
        return await Ended(session);
    }

    /// <summary>
    /// The session of <paramref name="coordinator"/> to its end, held to the steps the run asks for in it, each named:
    /// as <see cref="EndedAsync(FlowCoordinator, int)"/>, and these steps whatever order they started in.
    /// </summary>
    /// <param name="coordinator">The coordinator whose session runs.</param>
    /// <param name="steps">The steps the session asks for, by instance.</param>
    /// <returns>How the engine ended the session.</returns>
    public async Task<FlowSessionEnd> EndedAsync(FlowCoordinator coordinator, params string[] steps)
    {
        WorkIs(steps.Length);
        var session = coordinator.Said(coordinator.RunAsync(Token));
        var end = await Ended(session);

        string[] expected = [.. steps.Order(StringComparer.Ordinal)];
        string[] asked = [.. _asked.Skip(_from).Order(StringComparer.Ordinal)];
        Assert.True(expected.SequenceEqual(asked), $"the session asked, in order: {string.Join(", ", asked)}; declared: {string.Join(", ", expected)}");
        return end;
    }

    /// <summary>
    /// The end of a session started under <see cref="Token"/> once <see cref="WorkIs"/> declared its work: the engine's
    /// own end where the session asked for exactly that work; a failure naming the step where it asked for one more,
    /// saying every step the session asked for; a failure on the count where it asked for fewer. A session the test's own
    /// token ended is that token's to answer: its cancellation is raised again as it was.
    /// </summary>
    /// <param name="session">The session's task, as <see cref="FlowCoordinator.RunAsync"/> gave it.</param>
    /// <returns>How the engine ended the session.</returns>
    public async Task<FlowSessionEnd> Ended(Task<FlowSessionEnd> session)
    {
        FlowSessionEnd end = null!;
        Exception? cancelled = null;

        try
        {
            end = await Starts.Ended(session, "the session never ended");
        }
        catch (OperationCanceledException ex)
        {
            cancelled = ex;
        }

        // The declaration stayed armed until the session was over, for the engine starts asking as soon as the session is
        // started; it covered that session alone: a session a test drives by other means afterwards is asked nothing of it.
        var until = _until;
        _until = null;

        Assert.True(until is not null, "no work was declared for the session before it started: WorkIs names it.");

        var declared = until!.Value - _from;
        var asked = _asked.Skip(_from).ToList();

        if (Past is { } past)
        {
            Assert.Fail($"the run asked for '{past}', a step past the {declared} declared for the session; it asked, in order: {string.Join(", ", asked)}");
        }

        if (cancelled is not null)
        {
            ExceptionDispatchInfo.Capture(cancelled).Throw();
        }

        Assert.True(asked.Count == declared, $"the session asked for {asked.Count} step(s) where {declared} were declared; it asked, in order: {string.Join(", ", asked)}");
        return end;
    }

    /// <inheritdoc/>
    public Task<FlowStepResult> RunAsync(FlowStepRun run, CancellationToken cancellationToken)
    {
        _asked.Add(run.Spelling);

        if (_until is { } until && _asked.Count > until)
        {
            // Past the work declared: the session is ended by its token from here, and the step is answered nothing of the scene's.
            Past ??= run.Spelling;
            _end.Cancel();
            return Task.FromResult(FlowStepResult.Ended(passed: false, HarnessExit.InternalError, error: $"the run asked for '{run.Spelling}', a step past the {until - _from} declared for the session"));
        }

        return runner.RunAsync(run, cancellationToken);
    }

    /// <inheritdoc/>
    public Task<string?> HandoffAsync(FlowStepRun run, CancellationToken cancellationToken) => runner.HandoffAsync(run, cancellationToken);

    /// <inheritdoc/>
    public StepStarts Starts { get; } = StepStarts.Of(runner);

    /// <summary>Lets go of the session's token. A session still running under it goes on; the test's own token still ends it.</summary>
    public void Dispose() => _end.Dispose();
}
