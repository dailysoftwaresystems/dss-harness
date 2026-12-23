using DssHarness.Core.Results;

namespace DssHarness.Core.Agents.SideTasks;

/// <summary>
/// A side-task's answer and, where <c>--json</c> asked for one, how its document is written for the end it comes to: the
/// document made from its typed parts once the end stands - after what its way out met changed it
/// (<see cref="KnownCauses.MetOnTheWayOut"/>) - as a run's document is made from its typed result after its end changes,
/// never a document written before and read back to say the end again.
/// </summary>
/// <param name="Outcome">What the side-task answered.</param>
/// <param name="Document">Writes its document for an end, given that end's code and line; null where it answers in no document.</param>
internal sealed record SideTaskAnswer(CommandOutcome Outcome, Func<int, string, string>? Document = null)
{
    /// <summary>The answer as the command gives it: its document, where it has one, written for the end as it stands.</summary>
    public CommandOutcome Written => Document is null ? Outcome : Outcome with { Data = [Document(Outcome.ExitCode, Outcome.Message)] };
}
