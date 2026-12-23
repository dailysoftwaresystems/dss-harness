using System.Text.Json.Nodes;
using DssHarness.Core.Agents.Policy;
using DssHarness.Core.Execution;
using DssHarness.Core.Json;

namespace DssHarness.Core.Agents.Runtime;

/// <content><c>file_issue</c>, <c>amend_issue</c> and <c>close_issue</c>: the issues the repository keeps for later.</content>
public sealed partial class AgentToolRuntime
{
    /// <summary><c>file_issue</c>: an issue filed through the run's (<see cref="AgentRun.KeptIssues"/>), or every reason it is not.</summary>
    private Task<Answer> FileIssueAsync(JsonObject input, CancellationToken cancellationToken)
        => IssueAnsweredAsync(input, () => _run.KeptIssues!.FileAsync(IssueFieldsOf(input), cancellationToken));

    /// <summary><c>amend_issue</c>: what is known of an issue changed.</summary>
    private Task<Answer> AmendIssueAsync(JsonObject input, CancellationToken cancellationToken)
        => IssueAnsweredAsync(input, () => _run.KeptIssues!.AmendAsync(Text(input, "id")!, IssueFieldsOf(input), cancellationToken));

    /// <summary><c>close_issue</c>: an issue the step's work finishes closed, with what shows it.</summary>
    private Task<Answer> CloseIssueAsync(JsonObject input, CancellationToken cancellationToken)
        => IssueAnsweredAsync(input, () => _run.KeptIssues!.CloseAsync(Text(input, "id")!, Text(input, "done")!, Text(input, "shown_by")!, cancellationToken));

    /// <summary>What <paramref name="call"/> came to - never made where its input holds a secret of the run's, for what it writes is folded into the repository.</summary>
    private async Task<Answer> IssueAnsweredAsync(JsonObject input, Func<Task<AgentIssueAnswer>> call)
    {
        if (JsonWalk.Descendants(input).Any(each => each.Node is JsonValue value && value.TryGetValue<string>(out var text) && _run.Mask.Holds(text)))
        {
            return Answer.Refused(_run.Mask.Redact(input.ToJsonString(AgentEnvelope.Written)), new AgentPolicyAnswer.Denied(
                MaskRule,
                AgentPolicySource.Builtin,
                "the call holds a secret of this run's, which no issue the repository keeps carries"));
        }

        var answer = await call().ConfigureAwait(false);

        // What it says of issues others filed is theirs: masked as every answer of the runtime is.
        return answer.Ok ? Answer.Done(_run.Mask.Redact(answer.Text)) : Answer.Failed(_run.Mask.Redact(answer.Text));
    }

    /// <summary>The fields an issue's call gives, held to the schema.</summary>
    private static AgentIssueFields IssueFieldsOf(JsonObject input)
        => new()
        {
            Title = Text(input, "title"),
            Problem = Text(input, "problem"),
            Remaining = Text(input, "remaining"),
            Priority = Text(input, "priority"),
            InTheWay = Text(input, "in_the_way"),
            LiftedBy = Text(input, "lifted_by"),
            OpenAgain = Text(input, "open_again"),
            WasThereBefore = input["was_there_before"]?.GetValue<bool>(),
            Places = Texts(input, "places"),
            RelatesTo = Texts(input, "relates_to"),
        };
}
