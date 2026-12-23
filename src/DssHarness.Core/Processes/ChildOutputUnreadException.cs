using DssHarness.Core.Output;

namespace DssHarness.Core.Processes;

/// <summary>
/// What a child wrote could be read no more while it ran - the system failed, denied or ended a read of either of its
/// streams - so the process runner stopped it: what was read is a part of what it wrote, and no result. A failure of the
/// machine, never a finding about the work: whatever runs the child takes it as unmeasured, to be run again
/// (<see cref="Execution.Verdicts.ForFailure"/>), and a command it ends exits <see cref="Execution.LegExit.InputsMoved"/>,
/// no defect (<see cref="Results.KnownCauses.Meaning"/>) - so a host's agent answers it by the code its asker reads as
/// unmeasured - said with why and with what the stop could not reach or end. An
/// <see cref="IOException"/>, so every catch of a file's failure holds; made by the process runner alone.
/// </summary>
public sealed class ChildOutputUnreadException : IOException
{
    /// <summary>The refusal of the run of <paramref name="program"/>, whose output the system read no more as <paramref name="raised"/> says.</summary>
    /// <param name="program">The program the child runs, as it was resolved.</param>
    /// <param name="raised">What the read raised.</param>
    /// <param name="uncontained">What the stop could not reach or end, said; <see langword="null"/> where it reached all.</param>
    internal ChildOutputUnreadException(string program, Exception raised, string? uncontained)
        : base($"what '{program}' wrote could be read no more, so it was stopped: {(uncontained is null ? raised.Message : ReportText.Apart(raised.Message, uncontained))}", raised)
    {
    }
}
