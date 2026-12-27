using System.Text.Json.Nodes;
using DssHarness.Core.Json;

namespace DssHarness.Core.Orchestration.Flow;

/// <content>
/// The plan put back as it was before an update that ends with nothing changed: a person's way turned down, or settled by
/// another answer, and an update given up after a plan of it was made. Every reader of the plan reads the newest answer of the
/// work that plans, so what such an update planned would be read as the run's plan. The one owner of that.
/// </content>
public sealed partial class FlowCoordinator
{
    /// <summary>
    /// The plan as it was before an update: the newest answer of the work that plans made before the first visit the update
    /// raised, found once however many visits planned the update.
    /// </summary>
    /// <param name="First">The first visit of the step that plans an update that the update raised.</param>
    /// <param name="Scope">The scope the planning stands in.</param>
    /// <param name="Steps">The declared steps whose answers are the plan: the one the planning step goes on with and every one that goes on with that one's work; itself alone where it goes on with none.</param>
    /// <param name="Plan">The plan; null where none was made before.</param>
    private sealed record PlanBefore(FlowInstance First, Scope Scope, IReadOnlyList<FlowScope.Placed> Steps, JsonObject? Plan);

    /// <summary>The plan as it was before <paramref name="first"/>, the first visit of the planning step an update raised.</summary>
    private PlanBefore PlanBeforeOf(FlowInstance first)
    {
        var work = ResumedOf(first) ?? first;
        var scope = work.DeclaredScope ?? _top;
        FlowScope.Placed[] steps = [.. ResumersOf(work.Place).Append(work.Place).Append(first.Place).Distinct<FlowScope.Placed>(ReferenceEqualityComparer.Instance)];
        var made = _kept.MadeAt(first);
        var newest = steps
            .Select(step => _kept.DoneWithin(scope, step).FirstOrDefault(visit => _kept.MadeAt(visit) < made))
            .OfType<FlowInstance>()
            .MaxBy(visit => (visit.FinishedAt!.Value, _kept.MadeAt(visit)));

        return new PlanBefore(first, scope, steps, newest?.Output as JsonObject);
    }

    /// <summary>
    /// <paramref name="answer"/> with the plan as it was in the place of its own: beside it stay only what it judged of a
    /// disagreement and the issues it met. Where no plan was made before, it holds none, so a reader that falls back to another
    /// step's plan reads that one.
    /// </summary>
    /// <param name="answer">What a visit answered.</param>
    /// <param name="before">The plan as it was.</param>
    private JsonObject With(JsonNode answer, PlanBefore before)
    {
        var plan = before.Plan?.Copy() as JsonObject ?? [];

        foreach (var name in new[] { _definition.Amend?.Judged, "preExisting" }.OfType<string>())
        {
            if ((answer as JsonObject)?.TryGetPropertyValue(name, out var own) == true)
            {
                plan[name] = own?.Copy();
            }
        }

        return plan;
    }

    /// <summary>The first visit of its planning step <paramref name="update"/> raised in the scope of the newest one; null where it raised none.</summary>
    private FlowInstance? FirstPlannerOf(FlowUpdateEntry update)
        => _kept.RaisedByUpdate(update.Id).Newest.FirstOrDefault() is { } newest
            ? _kept.RaisedByUpdate(update.Id).Newest.Last(visit => ReferenceEquals(visit.DeclaredScope, newest.DeclaredScope))
            : null;

    /// <summary>
    /// Every visit that planned <paramref name="update"/> and ended done: of the work that plans, made since the update raised
    /// its planning step, where that step stands or in a later iteration of a loop around it - the run is held for the update
    /// alone meanwhile, and a loop that judges the plan plans it again in its next iteration. None where nothing of it was
    /// planned, nor of another step's where no plan was made before the update: that step's is then the run's first.
    /// </summary>
    /// <param name="update">The update.</param>
    /// <param name="before">The plan as it was; null where the update raised no planning step.</param>
    private List<FlowInstance> PlannedFor(FlowUpdateEntry update, out PlanBefore? before)
    {
        before = FirstPlannerOf(update) is { } first ? PlanBeforeOf(first) : null;

        if (before is not { } was)
        {
            return [];
        }

        var made = _kept.MadeAt(was.First);

        return
        [
            .. (was.Plan is null ? [was.First.Place] : was.Steps)
                .SelectMany(step => _kept.VisitsOf(step).Newest.TakeWhile(visit => _kept.MadeAt(visit) >= made))
                .Where(visit => visit is { State: FlowInstanceState.Done, Output: not null } && OfOnePlanning(visit.DeclaredScope, was.Scope)),
        ];
    }

    /// <summary>Whether <paramref name="scope"/> is <paramref name="planning"/>, is within it, or stands so to the same place of another iteration of a loop around it.</summary>
    private static bool OfOnePlanning(Scope? scope, Scope planning)
    {
        while (scope is not null && !ReferenceEquals(scope.Place, planning.Place))
        {
            scope = scope.Parent;
        }

        for (var at = planning; scope is not null && at is not null; (scope, at) = (scope.Parent, at.Parent))
        {
            if (ReferenceEquals(scope, at) || (scope.LoopOf is { Step.Repeat: not null } loop && ReferenceEquals(loop, at.LoopOf)))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Puts the plan as it was in the place of what each of <paramref name="planned"/> answered, and has each loop around them
    /// that has ended read its outputs anew, in its last iteration, as it read them ending - whether or not a visit still held
    /// another plan, for a session that was cut off may have written the visits and not the loop. A block around them is held
    /// open for the update, and gathers and reads its own as it ends, after this. Made again it changes nothing.
    /// </summary>
    /// <param name="planned">The visits that planned the update (<see cref="PlannedFor"/>).</param>
    /// <param name="before">The plan as it was.</param>
    private void PutThePlanBack(List<FlowInstance> planned, PlanBefore before)
    {
        foreach (var visit in Core.Work.Each(planned))
        {
            var answer = With(visit.Output!, before);

            if (!JsonWalk.Same(visit.Output, answer))
            {
                visit.Output = answer;
                WriteStepRecordOf(visit);
            }
        }

        // Every iteration the update was planned in is of the loops around where it was raised.
        for (var at = before.Scope; at is not null; at = at.Parent)
        {
            if (at.LoopOf is not { State: FlowInstanceState.Done, Step.Repeat: not null, Output: { } read } loop)
            {
                continue;
            }

            if (UseOutputs(loop, loop.Children[^1]) is null && !JsonWalk.Same(read, loop.Output))
            {
                WriteStepRecordOf(loop);
            }
        }
    }
}
