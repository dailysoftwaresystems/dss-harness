using System.Text.Json.Nodes;

namespace DssHarness.Core.Agents.Runtime;

/// <content><c>search_issues</c>: the issues the run holds, looked up by what the run gave the step.</content>
public sealed partial class AgentToolRuntime
{
    /// <summary>
    /// <c>search_issues</c>: the issues the run holds that the step may look up, as the run gave it to look them up
    /// (<see cref="AgentRun.Issues"/>) - those whose line holds the call's text, where it gives one - a line each, every
    /// one written into the call's answer: a page of it given, every page of it by <c>read_result</c>.
    /// </summary>
    /// <param name="callId">The call's id, as the run's stored stream records it.</param>
    /// <param name="input">The call's input, held to the schema.</param>
    /// <param name="cancellationToken">The hard stop.</param>
    private async Task<Answer> SearchIssuesAsync(string callId, JsonObject input, CancellationToken cancellationToken)
    {
        var text = Text(input, "text");
        var found = await _run.Issues!(text, cancellationToken).ConfigureAwait(false);
        await using var lines = _records.Lines(callId);

        foreach (var line in found)
        {
            // An issue's words are an agent's: masked as every answer of the runtime is, a secret of the run said as its mark.
            await lines.LineAsync(_run.Mask.Redact(line), cancellationToken).ConfigureAwait(false);
        }

        if (lines.Count == 0)
        {
            await lines.LineAsync(text is null ? "the run holds no issue you may look up" : _run.Mask.Redact($"no issue you may look up holds '{text}'"), cancellationToken).ConfigureAwait(false);
        }

        return await EndedAsync(callId, lines, ok: true, cancellationToken).ConfigureAwait(false);
    }
}
