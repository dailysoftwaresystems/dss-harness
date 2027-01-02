using System.Text.Json.Nodes;
using DssHarness.Core.Output;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// The issues that were there before a run and that it leaves unsolved because their fix was given up: by a person, or the
/// workflow, who answered <c>skip</c> where the recovery was at its bound, or where the triage itself had failed. The run tells
/// its agents of none (<c>{run.preExisting}</c>) and counts none; the person who reads what is left for them finds each here, by
/// name and with what the run learned of it.
/// </summary>
public static class FlowGivenUp
{
    /// <summary>
    /// Each such issue as a person reads it, in the order they were given up. Which issue is there still is the engine's word, kept
    /// in the record of the one triage that says so (<see cref="FlowStepRecord.LeavesItsIssue"/>): nothing of it is read here.
    /// Linear in the run's steps and questions.
    /// </summary>
    /// <param name="flow">The run's state.</param>
    /// <param name="questions">The run's questions, whose answers say who gave each up; null where they are not read.</param>
    /// <param name="ids">The run's instances.</param>
    public static IReadOnlyList<string> Said(FlowFile flow, FlowQuestionsFile? questions, FlowInstanceTree ids)
    {
        ArgumentNullException.ThrowIfNull(flow);
        ArgumentNullException.ThrowIfNull(ids);

        var given = flow.Steps.Where(step => step is { LeavesItsIssue: true, Issue: not null }).OrderBy(triage => triage.EndedIn).ToList();

        if (given.Count == 0)
        {
            return [];
        }

        // How often each one's own fix was tried.
        var tried = flow.Steps.Where(step => step is { Thread.Title: not null, RaisedBy: not null, State: nameof(FlowInstanceState.Failed) }).CountBy(visit => visit.RaisedBy!, StringComparer.Ordinal).ToDictionary(StringComparer.Ordinal);
        var by = (questions?.Questions ?? [])
            .Where(question => question.RaisedBy?.Step is not null)
            .SelectMany(question => question.Answers.Where(answer => answer is { Answer: "skip", ReplacedAt: null }).Select(answer => (Instance: question.RaisedBy!.Step!, answer.By)))
            .GroupBy(answer => answer.Instance, StringComparer.Ordinal)
            .ToDictionary(answers => answers.Key, answers => answers.Last().By, StringComparer.Ordinal);

        return
        [
            .. given
                .Select(triage => SaidOf(triage, ids, tried.GetValueOrDefault(triage.Instance), by.TryGetValue(triage.Instance, out var who) ? $" by {QuestionsText.Who(who)}" : string.Empty)),
        ];
    }

    /// <summary>Whether the triage itself held, and what it had fixed was given up: one skipped over its own failure keeps in its record why, and its refused answer beside it, which sent nothing.</summary>
    private static bool WasSent(FlowStepRecord triage) => triage.Error is null && TextOf(triage, "course") is "fix" or FlowCoordinator.JoinCourse;

    private static string SaidOf(FlowStepRecord triage, FlowInstanceTree ids, int tried, string by)
    {
        var issue = triage.Issue!;
        var solution = TextOf(triage, "best") ?? TextOf(triage, "solution");
        var days = triage.Output?["days"] is JsonValue value && value.TryGetValue<decimal>(out var estimated) && estimated > 0 ? estimated : (decimal?)null;

        return $"an older issue is still there, {(WasSent(triage) ? "its fix" : "its triage")} given up{by}{(tried > 0 ? $" after {ReportText.Counted(tried, "attempt")} that did not put it right" : string.Empty)}: "
            + $"'{issue.Title}' ({issue.Where}): {ReportText.Sentence(TextOf(triage, "description") ?? issue.Description)}"
            + (solution is null ? string.Empty : $" Its long-term solution: {ReportText.Sentence(solution)}")
            + (days is { } takes ? $" Estimate: {FlowDays.Said(takes)}." : string.Empty)
            + $" Its triage is '{ids.Said(triage.Instance)}'";
    }

    private static string? TextOf(FlowStepRecord triage, string member)
        => (triage.Output as JsonObject)?[member] is JsonValue value && value.TryGetValue<string>(out var text) && !string.IsNullOrWhiteSpace(text) ? text : null;
}
