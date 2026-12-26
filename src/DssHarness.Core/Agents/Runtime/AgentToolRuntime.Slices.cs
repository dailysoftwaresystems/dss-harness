using DssHarness.Core.Execution;
using DssHarness.Core.Results;

namespace DssHarness.Core.Agents.Runtime;

/// <content><c>list_slices</c>: the other slices of the run at work, looked at by what the run gave the step.</content>
public sealed partial class AgentToolRuntime
{
    /// <summary>
    /// <c>list_slices</c>: the other slices at work as the run tells them (<see cref="AgentRun.Slices"/>), every line written
    /// into the call's answer, a page of it given; a run whose records do not read is a failed call that says why.
    /// </summary>
    /// <param name="callId">The call's id, as the run's stored stream records it.</param>
    /// <param name="cancellationToken">The hard stop.</param>
    private async Task<Answer> ListSlicesAsync(string callId, CancellationToken cancellationToken)
    {
        IReadOnlyList<string> found;

        try
        {
            found = await _run.Slices!(cancellationToken).ConfigureAwait(false);
        }
        catch (HarnessException unread) when (KnownCauses.Answerable(unread))
        {
            return Answer.Failed(_run.Mask.Redact(unread.Message));
        }

        await using var lines = _records.Lines(callId);

        foreach (var line in found)
        {
            // Another agent's words are among them: masked as every answer of the runtime is.
            await lines.LineAsync(_run.Mask.Redact(line), cancellationToken).ConfigureAwait(false);
        }

        return await EndedAsync(callId, lines, ok: true, cancellationToken).ConfigureAwait(false);
    }
}
