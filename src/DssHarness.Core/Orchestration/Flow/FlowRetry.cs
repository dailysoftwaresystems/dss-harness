using DssHarness.Core.Execution;
using DssHarness.Core.Results;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// When a step that ended incomplete is run again, and how long it waits first: the plan's retry table, a pure
/// function of the ending and the attempt - one owner, beside the coordinator that waits by it. Each row's own waits
/// are the most a step is given: <c>retries</c> and the workflow's <c>maxRetries</c> can shorten a row and never
/// lengthen it, and a reasoning step is never retried at step level at all, for its client owns its transient errors - save
/// one nothing of which began (<see cref="FlowStepResult.NothingBegan"/>), its client never asked. One that goes on with an
/// answer waits by the same row within its attempt, the wait the engine's (<see cref="FlowStepAttempt.GoesOn"/>).
/// </summary>
/// <remarks>
/// <para>
/// An incomplete step is one thing; a failed one is another. The table names the endings whose remedy is to try again
/// the same step - an incomplete run (21, once more where its work was stopped part way), a leg's inputs that moved (3, once more where they moved while its tests read them) or could not be measured (3), a build directory
/// another process used (4), a leg not admitted (7), and a refusal whose typed cause ends by itself (13 with a cause
/// <see cref="OutcomeCauses.IsWaited"/> names: a held lock, a dry run that met a run holding a tree the step takes among
/// them, or files of a worktree another program holds open). Every
/// other code - any other 13, and 1, 2, 5, 6, 8, 10, 11, 12, 14, 15, 16, 20, 70 - is a failure or a refusal running again
/// does not change, and no retry is given it.
/// </para>
/// </remarks>
public static class FlowRetry
{
    /// <summary>
    /// The error a step ends in once the table's retries for its ending are spent: how often it ran, then
    /// <paramref name="error"/>, the last attempt's own ending, whole - <c>after 2 attempts: &lt;error&gt;</c>. The one rule of
    /// where how often it ran stands against an ending: before all of it, the same for every ending - one that passed its
    /// time limit, and one with what was met beside it (<see cref="KnownCauses.Then"/>), a stop's leftover among them, which
    /// the last attempt alone met - so it never parts an end's own words from what was met beside them, nor follows a
    /// sentence's full stop.
    /// </summary>
    /// <param name="attempts">How many attempts ran, more than one.</param>
    /// <param name="error">The last attempt's ending, in its words.</param>
    public static string Spent(int attempts, string error)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(attempts, 2);
        ArgumentException.ThrowIfNullOrWhiteSpace(error);

        return $"after {attempts.ToString(System.Globalization.CultureInfo.InvariantCulture)} attempts: {error}";
    }

    /// <summary>Whether an ending with <paramref name="exit"/> and <paramref name="cause"/> is run again: the table's own rows, and nothing else.</summary>
    /// <param name="exit">The code the step's own work ended with.</param>
    /// <param name="cause">The typed cause, where the code alone cannot say which kind of refusal it was.</param>
    public static bool RunsAgain(int exit, OutcomeCause cause) => Wait(exit, cause, attempt: 0) is not null;

    /// <summary>
    /// How long the <paramref name="attempt"/>-th retry of an ending waits before it runs - <see cref="TimeSpan.Zero"/>
    /// for one that runs at once - or <see langword="null"/> where the table gives that ending no retry, or no wait past
    /// the ones it already gave.
    /// </summary>
    /// <param name="exit">The code the step's own work ended with.</param>
    /// <param name="cause">The typed cause, where the code alone cannot say which kind of refusal it was.</param>
    /// <param name="attempt">Which retry: 0 for the first, 1 for the second, and so on.</param>
    public static TimeSpan? Wait(int exit, OutcomeCause cause, int attempt)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(attempt);

        var waits = exit switch
        {
            // A leg's work stopped part way, by something outside or for the room it left: once more, for the whole of it is done again, and then a person is asked.
            HarnessExit.Incomplete when cause == OutcomeCause.APersons => [TimeSpan.FromSeconds(30)],

            // Incomplete otherwise: again at once, then after 5 s, 10 s.
            HarnessExit.Incomplete => [TimeSpan.Zero, TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(10)],

            // Files moved while the tests read them: once more, and where they move again what runs there writes them, which the code mends.
            LegExit.InputsMoved when cause == OutcomeCause.OfTheWork => [TimeSpan.FromSeconds(10)],

            // A leg's inputs moved or could not be measured, or the machine did not answer (Unanswered): after 10 s, 30 s, 60 s - the tree settles.
            LegExit.InputsMoved => [TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(60)],

            // A build directory another process used, or a leg not admitted: after 30 s, 60 s, 120 s.
            LegExit.Contended or LegExit.NotAdmitted => [TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(60), TimeSpan.FromSeconds(120)],

            // A refusal whose only obstacle ends by itself - a held lock, files held open, half a fold: after 5 s and up to 60 s, doubling.
            HarnessExit.Refused when cause.IsWaited()
                => [TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(20), TimeSpan.FromSeconds(40), TimeSpan.FromSeconds(60)],

            // Every other code: no retry.
            _ => Array.Empty<TimeSpan>(),
        };

        return attempt < waits.Length ? waits[attempt] : null;
    }
}
