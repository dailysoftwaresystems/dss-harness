using System.Text.Json.Nodes;

namespace DssHarness.Core.Orchestration.Flow;

/// <content>The small mends of older problems the run made and asked nobody about (<see cref="OlderIssueSize"/>).</content>
public static partial class FlowRunReport
{
    /// <summary>
    /// What the triage of the request judged small: why, the one owner that decides it, whether the agent that judged it built it, and, where it proved larger, what made it so - by the look of another agent before it was
    /// begun, or by its builder. Null where no triage judged one small.
    /// </summary>
    /// <param name="steps">The run's steps.</param>
    /// <param name="ids">The run's instances.</param>
    private static JsonObject? SmallRequestOf(IReadOnlyList<FlowStepRecord> steps, FlowInstanceTree ids)
    {
        if (steps.LastOrDefault(step => step is { Issue: null, State: nameof(FlowInstanceState.Done) } && FlowCoordinator.IsSmallRequest(step.Output)) is not { } triage)
        {
            return null;
        }

        var beyond = steps.Where(step => step.State == nameof(FlowInstanceState.Done)).Select(step => step.Output?["beyond"]).OfType<JsonArray>().LastOrDefault();
        var uses = steps.Where(step => step.Group && step.State == nameof(FlowInstanceState.Done) && step.Output is JsonObject { } given && given.ContainsKey("left") && given.ContainsKey("written")).Select(step => (JsonObject)step.Output!).ToList();
        var left = uses.Select(given => given["left"]).OfType<JsonArray>().FirstOrDefault(each => each.Count > 0);

        return new()
        {
            ["triage"] = ids.Spelt(triage.Instance),
            ["why"] = FlowCoordinator.TextOf(triage.Output!["size"]!["why"]) ?? string.Empty,
            ["owner"] = FlowCoordinator.TextOf(triage.Output["size"]!["owner"]) ?? string.Empty,
            ["built"] = left is null && uses.Any(given => given["written"] is JsonArray { Count: > 0 }),
            ["larger"] = new JsonArray([.. (beyond is { Count: > 0 } ? beyond : left ?? []).Select(why => (JsonNode?)(why is JsonObject told ? $"{FlowCoordinator.TextOf(told["what"])}: {FlowCoordinator.TextOf(told["why"])}" : FlowCoordinator.TextOf(why)))]),
        };
    }

    /// <summary>
    /// Each mend, in the order its triage was made: the problems it is of, by their titles, whether a visit of the recovery that made it ended done and its agent left not every one, and the dollars of those visits, all that is in them, and of the
    /// visit that found the problems. Each step is looked at once, and each scope around one.
    /// </summary>
    /// <param name="steps">The run's steps.</param>
    /// <param name="ids">The run's instances.</param>
    private static IEnumerable<JsonObject> SmallMendsOf(IReadOnlyList<FlowStepRecord> steps, FlowInstanceTree ids)
    {
        var small = steps.Where(step => step.Issue is not null && step.State == nameof(FlowInstanceState.Done) && OlderIssueSize.Of(step.Output) == OlderIssueSize.Small && step.Output!["decidedBy"] is null).ToList();
        static string TitleOf(FlowStepRecord step) => (FlowCoordinator.TextOf(step.Output!["title"]) ?? step.Issue!.Title) + (step.Output![FlowCoordinator.HandedBack] is null ? string.Empty : " (left, and triaged again)");
        var mends = small.Where(step => FlowCoordinator.TextOf(step.Output!["course"]) == "fix").ToList();

        if (mends.Count == 0)
        {
            yield break;
        }

        var joined = small.Where(step => FlowCoordinator.TextOf(step.Output!["course"]) == "join").ToLookup(step => FlowCoordinator.TextOf(step.Output!["joins"]), StringComparer.Ordinal);
        var triages = mends.Select(step => step.Instance).ToHashSet(StringComparer.Ordinal);
        var visits = steps.Where(step => step.Group && step.RaisedBy is { } by && triages.Contains(by)).ToDictionary(step => step.Instance, step => step.RaisedBy!, StringComparer.Ordinal);
        var around = new Dictionary<string, string?>(StringComparer.Ordinal);
        var usd = steps.GroupBy(step => MendOf(step.Instance) ?? string.Empty, StringComparer.Ordinal).ToDictionary(group => group.Key, group => group.Sum(Spent), StringComparer.Ordinal);
        var byId = steps.ToDictionary(step => step.Instance, StringComparer.Ordinal);

        foreach (var mend in mends)
        {
            yield return new()
            {
                ["triage"] = ids.Spelt(mend.Instance),
                ["issues"] = new JsonArray([.. joined[ids.Spelt(mend.Instance)].Prepend(mend).Select(step => (JsonNode?)TitleOf(step))]),
                ["mended"] = joined[ids.Spelt(mend.Instance)].Prepend(mend).Any(step => step.Output![FlowCoordinator.HandedBack] is null) && steps.Any(step => visits.GetValueOrDefault(step.Instance) == mend.Instance && step.State == nameof(FlowInstanceState.Done)),
                ["usd"] = Math.Round(usd.GetValueOrDefault(mend.Instance) + Spent(mend.CheckedIn is { } found && byId.TryGetValue(found, out var visit) ? visit : mend), 4, MidpointRounding.AwayFromZero),
            };
        }

        static double Spent(FlowStepRecord step) => step.Measure?.Spent.Dollars.Counted ?? 0;

        // The triage whose mend the instance is in, at whatever depth; null for one in none.
        string? MendOf(string instance)
        {
            var walked = new List<string>();
            string? found = null;

            for (var at = instance; ;)
            {
                if (around.TryGetValue(at, out found))
                {
                    break;
                }

                walked.Add(at);

                if (visits.TryGetValue(at, out found) || !ids.Reads(at) || ids.LinkOf(at).Parent is not { } scope)
                {
                    break;
                }

                at = scope;
            }

            foreach (var at in walked)
            {
                around[at] = found;
            }

            return found;
        }
    }
}
