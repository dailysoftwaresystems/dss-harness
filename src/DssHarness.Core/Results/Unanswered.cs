using DssHarness.Core.Execution;
using DssHarness.Core.Output;
using DssHarness.Core.Processes;

namespace DssHarness.Core.Results;

/// <summary>
/// What the harness asked the machine for itself and was not given: an answer of git's (<see cref="HarnessException.GitFailed"/>),
/// or the start of a program the system had no room for then (<see cref="ProgramStartException.NoRoom"/>). Neither says
/// anything of the work, and either passes by itself, so the work it stops is unmeasured, to be run again
/// (<see cref="LegExit.InputsMoved"/>) - save a git this tool would not run where it was asked
/// (<see cref="HarnessException.GitNotAsked"/>), whose refusal stands however often it is asked and is said at once: never a red test, which a person or an agent is set to mend, nor a program missing.
/// The one reading of the two, for a leg's verdict (<see cref="Verdicts.ForFailure"/>) and for a step of a run.
/// </summary>
public static class Unanswered
{
    /// <summary>Whether <paramref name="end"/> is one of the two itself.</summary>
    /// <param name="end">An end, as it was raised.</param>
    public static bool Is(Exception end) => end is HarnessException { GitFailed: true, GitNotAsked: false } or ProgramStartException { NoRoom: true };

    /// <summary>
    /// <paramref name="raised"/> as the end of work it stopped before that told anything, where it is one of the two or a refusal
    /// one of them caused - a copy not made since git did not answer in it: unmeasured, its own words kept, itself the cause.
    /// Null where it is neither, and where it carries a place the walk could not see past or a stop, which are said as they are.
    /// </summary>
    /// <param name="raised">What the work raised.</param>
    public static HarnessException? Ending(Exception raised)
    {
        ArgumentNullException.ThrowIfNull(raised);

        if (raised is HarnessException { NotAnswered: true } said)
        {
            return said;
        }

        if (KnownCauses.Stopped(raised) || KnownCauses.MeaningAmong(raised) is not { Defect: false, Untold: null } meaning)
        {
            return null;
        }

        for (var end = KnownCauses.FirstEnd(raised); end is not null; end = end.InnerException)
        {
            if (Is(end))
            {
                return new HarnessException(LegExit.InputsMoved, $"{ReportText.Sentence(meaning.Message)} It says nothing of the work.", raised)
                {
                    Unmeasured = true,
                    NotAnswered = true,
                };
            }
        }

        return null;
    }
}
