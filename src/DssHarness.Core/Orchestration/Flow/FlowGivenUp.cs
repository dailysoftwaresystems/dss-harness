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
    /// Each such issue as a person reads it, in the order they were given up; of one given up more than once, the last. None of
    /// an issue whose solution was built since, for whichever triage of it. Linear in the run's steps and questions.
    /// </summary>
    /// <param name="flow">The run's state.</param>
    /// <param name="questions">The run's questions, whose answers say who gave each up; null where they are not read.</param>
    /// <param name="ids">The run's instances.</param>
    public static IReadOnlyList<string> Said(FlowFile flow, FlowQuestionsFile? questions, FlowInstanceTree ids)
    {
        ArgumentNullException.ThrowIfNull(flow);
        ArgumentNullException.ThrowIfNull(ids);

        var triages = flow.Steps.Where(step => step.Issue is not null).ToDictionary(step => step.Instance, StringComparer.Ordinal);
        var given = triages.Values.Where(GaveUp).OrderBy(triage => triage.EndedIn).ToList();

        if (given.Count == 0)
        {
            return [];
        }

        var issues = new Issues();

        foreach (var triage in triages.Values)
        {
            foreach (var named in new[] { TextOf(triage, "duplicates"), TextOf(triage, "saidToBe") })
            {
                if (named is not null && ids.Find(named) is { } id && triages.TryGetValue(id, out var other))
                {
                    issues.AreOne(triage.Issue!.Key(), other.Issue!.Key());
                }
            }
        }

        // What built a solution of each issue last, a workaround aside: that leaves the issue where it was.
        var solved = new Dictionary<(string, string), long>();
        var tried = new Dictionary<string, int>(StringComparer.Ordinal);

        foreach (var visit in flow.Steps.Where(step => step is { Thread.Title: not null, RaisedBy: not null }))
        {
            if (visit.State == nameof(FlowInstanceState.Failed))
            {
                tried[visit.RaisedBy!] = tried.GetValueOrDefault(visit.RaisedBy!) + 1;
            }
            else if (visit is { State: nameof(FlowInstanceState.Done), EndedIn: { } ended }
                && triages.TryGetValue(visit.RaisedBy!, out var source)
                && TextOf(source, "chosen") != FlowQuestions.Workaround
                && TextOf(source, "workaroundVisit") != visit.Instance)
            {
                var issue = issues.Of(source.Issue!.Key());
                solved[issue] = Math.Max(solved.GetValueOrDefault(issue), ended);
            }
        }

        var last = given.GroupBy(triage => issues.Of(triage.Issue!.Key())).Select(same => same.Last()).ToHashSet<FlowStepRecord>(ReferenceEqualityComparer.Instance);
        var by = (questions?.Questions ?? [])
            .Where(question => question.RaisedBy?.Step is not null)
            .SelectMany(question => question.Answers.Where(answer => answer is { Answer: "skip", ReplacedAt: null }).Select(answer => (Instance: question.RaisedBy!.Step!, answer.By)))
            .GroupBy(answer => answer.Instance, StringComparer.Ordinal)
            .ToDictionary(answers => answers.Key, answers => answers.Last().By, StringComparer.Ordinal);

        return
        [
            .. given
                .Where(triage => last.Contains(triage) && !(solved.GetValueOrDefault(issues.Of(triage.Issue!.Key())) is > 0 and var since && since > (triage.EndedIn ?? 0)))
                .Select(triage => SaidOf(triage, ids, tried.GetValueOrDefault(triage.Instance), by.TryGetValue(triage.Instance, out var who) ? $" by {QuestionsText.Who(who)}" : string.Empty)),
        ];
    }

    /// <summary>Whether <paramref name="triage"/> ended skipped over its fix, which its answer had sent, or over its own failure.</summary>
    private static bool GaveUp(FlowStepRecord triage)
        => triage.State == nameof(FlowInstanceState.Skipped) && (triage.SkippedOverItsFailure == true || WasSent(triage));

    private static bool WasSent(FlowStepRecord triage) => TextOf(triage, "course") is "fix" or FlowCoordinator.JoinCourse;

    private static string SaidOf(FlowStepRecord triage, FlowInstanceTree ids, int tried, string by)
    {
        var issue = triage.Issue!;
        var solution = TextOf(triage, "best") ?? TextOf(triage, "solution");
        var days = triage.Output?["days"] is JsonValue value && value.TryGetValue<decimal>(out var estimated) ? estimated : (decimal?)null;

        return $"an older issue is still there, {(WasSent(triage) ? "its fix" : "its triage")} given up{by}{(tried > 0 ? $" after {ReportText.Counted(tried, "attempt")} that did not put it right" : string.Empty)}: "
            + $"'{issue.Title}' ({issue.Where}): {ReportText.Sentence(TextOf(triage, "description") ?? issue.Description)}"
            + (solution is null ? string.Empty : $" Its long-term solution: {ReportText.Sentence(solution)}")
            + (days is { } takes ? $" Estimate: {FlowDays.Said(takes)}." : string.Empty)
            + $" Its triage is '{ids.Said(triage.Instance)}'";
    }

    private static string? TextOf(FlowStepRecord triage, string member)
        => (triage.Output as JsonObject)?[member] is JsonValue value && value.TryGetValue<string>(out var text) && !string.IsNullOrWhiteSpace(text) ? text : null;

    /// <summary>Which titles at their places are one issue, by what the triages said.</summary>
    private sealed class Issues
    {
        private readonly Dictionary<(string Title, string Where), (string Title, string Where)> _of = [];

        public (string Title, string Where) Of((string Title, string Where) issue)
        {
            var at = issue;

            while (_of.TryGetValue(at, out var next))
            {
                at = next;
            }

            // Each title on the way leads there at once from here on.
            while (_of.TryGetValue(issue, out var next) && next != at)
            {
                _of[issue] = at;
                issue = next;
            }

            return at;
        }

        public void AreOne((string Title, string Where) one, (string Title, string Where) other)
        {
            var (from, into) = (Of(one), Of(other));

            if (from != into)
            {
                _of[from] = into;
            }
        }
    }
}
