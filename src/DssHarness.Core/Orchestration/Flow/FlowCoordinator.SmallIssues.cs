using DssHarness.Core.Json;
using DssHarness.Core.Output;
using DssHarness.Core.Results;
using System.Text.Json.Nodes;

namespace DssHarness.Core.Orchestration.Flow;

/// <content>
/// Small issues checked together: as the triage of one starts, those of others that may start at that moment wait on its visit,
/// up to <see cref="FlowIssueGroup.Most"/> in all. Its answer is kept whole in its own record, a verdict for each, and each of
/// the others then starts and ends as any triage does, with its verdict in the place of an agent: so each issue is raised,
/// joined, asked about and settled by itself, and the visit's cost is its own alone. One the visit found larger, and one whose
/// visit ended without an answer (<see cref="LetTheOthersGo"/>), starts as a triage of its own.
/// </content>
public sealed partial class FlowCoordinator
{
    /// <summary>What a triage that waits on another's visit is filed under (<see cref="HoldOf(FlowInstance, PassHolds, out object?)"/>): asked again as that triage turns.</summary>
    /// <param name="Visit">The id of the triage whose visit checks its issue.</param>
    private readonly record struct CheckedBy(string Visit);

    /// <summary>What names the others a visit checks, in a triage's prompt: a step whose prompt does not read it is never given more than one.</summary>
    private const string BesideRead = "issue." + FlowPreExistingReport.Beside;

    /// <summary>The triages of small issues that nothing but room holds, in the order they were made.</summary>
    private readonly Ranked<FlowInstance> _smallReady = new(Comparer<FlowInstance>.Create(static (one, other) => one.MadeAt.CompareTo(other.MadeAt)));

    /// <summary>Which of <see cref="_smallReady"/> stand there.</summary>
    private readonly HashSet<FlowInstance> _smallHeld = new(ReferenceEqualityComparer.Instance);

    /// <summary>Whether the prompt of each triage step reads the others a visit checks (<see cref="BesideRead"/>), read once of its file.</summary>
    private readonly Dictionary<WorkflowStep, bool> _checksSeveral = new(ReferenceEqualityComparer.Instance);

    /// <summary>Whether <paramref name="triage"/> may be checked in another's visit, or have others in its own: its issue is small, no visit was given it yet, and nothing said it is to have its own.</summary>
    private static bool MayGoTogether(FlowInstance triage)
        => IsTriage(triage) && triage is { Issue: { IsSmall: true, BelongsTo: null }, CheckedAlone: false, CheckedIn: null, ChecksToo.Count: 0, FirstAttemptBegan: 0 };

    /// <summary>Keeps whether <paramref name="triage"/>, just asked what holds it, is a small issue's that may start.</summary>
    /// <param name="triage">A step.</param>
    /// <param name="ready">Whether nothing of its own, nor its class's word, holds it.</param>
    private void KeepAsSmall(FlowInstance triage, bool ready)
    {
        if (ready && MayGoTogether(triage))
        {
            if (_smallHeld.Add(triage))
            {
                _smallReady.Add(triage);
            }
        }
        else if (_smallHeld.Remove(triage))
        {
            _ = _smallReady.Remove(triage);
        }
    }

    /// <summary>
    /// The issues <paramref name="triage"/>, which starts now, checks in its visit beside its own: those it was given before, where
    /// it was - the attempt a pause or a crash ended is asked again with them -, less any that has gone on by itself since; else, for
    /// a small one, the first that may start now. One that waited on a visit that ended without an answer starts by itself.
    /// </summary>
    /// <param name="triage">A triage about to start.</param>
    private void GoTogether(FlowInstance triage)
    {
        if (triage.Verdict is not null)
        {
            return;
        }

        if (triage.CheckedIn is not null)
        {
            HasItsOwnVisit(triage);
        }

        if (BesideOf(triage) is { Count: > 0 } before)
        {
            triage.ChecksToo = [.. before.Select(other => other.Id)];
            return;
        }

        if (!MayGoTogether(triage) || !ChecksSeveral(triage.Step))
        {
            return;
        }

        var beside = new List<FlowInstance>(FlowIssueGroup.Most - 1);

        for (var other = _smallReady.First; other is not null && beside.Count < FlowIssueGroup.Most - 1; other = _smallReady.After(other))
        {
            Core.Work.Step();

            // Of the one step, so of one tree: the commit the run began at, as that step's agent is given it.
            if (!ReferenceEquals(other, triage) && ReferenceEquals(other.Step, triage.Step) && !IsParked(other))
            {
                beside.Add(other);
            }
        }

        foreach (var other in beside)
        {
            other.CheckedIn = triage.Id;
            KeepAsSmall(other, ready: false);
            _holds.Track(other, kept: true);
        }

        triage.ChecksToo = [.. beside.Select(other => other.Id)];
    }

    /// <summary>Whether <paramref name="step"/>, a triage, is asked of several issues in one visit: its answer has a schema, it asks nobody as it works, and its prompt names the others.</summary>
    private bool ChecksSeveral(WorkflowStep step)
    {
        if (!_checksSeveral.TryGetValue(step, out var several))
        {
            _checksSeveral[step] = several = step is { Outputs: not null, Ask: not true, Prompt: { } prompt }
                && !prompt.Contains('{', StringComparison.Ordinal)
                && Reads(prompt);
        }

        return several;

        bool Reads(string prompt)
        {
            try
            {
                return _workflowFile?.Invoke(step.WorkflowOf, prompt).Contains(BesideRead, StringComparison.Ordinal) == true;
            }
            catch (HarnessException unread) when (KnownCauses.Answerable(unread))
            {
                // The step's own start says why its prompt cannot be read.
                return false;
            }
        }
    }

    /// <summary>The triages whose issues <paramref name="triage"/>'s visit is still to answer beside its own, in the order asked; none once it answered.</summary>
    private List<FlowInstance> BesideOf(FlowInstance triage)
        => triage.Verdicts is not null ? [] : [.. triage.ChecksToo.Select(id => _instances.GetValueOrDefault(id)).OfType<FlowInstance>().Where(other => other.CheckedIn == triage.Id && other.Verdict is null)];

    /// <summary>The members of the answer <paramref name="triage"/> gives, its own first; none where it checks its own issue alone.</summary>
    private IReadOnlyList<string> MembersAskedOf(FlowInstance triage)
        => BesideOf(triage) is { Count: > 0 } beside ? [MemberOf(triage), .. beside.Select(MemberOf)] : [];

    private static string MemberOf(FlowInstance triage) => FlowIssueGroup.MemberOf(triage.Visit);

    /// <summary>What <paramref name="triage"/>'s prompt says of the others its visit checks; empty where there is none.</summary>
    private string BesideSaid(FlowInstance triage)
        => BesideOf(triage) is { Count: > 0 } beside
            ? FlowIssueGroup.Said((MemberOf(triage), triage.Spelling), [.. beside.Select(other => (MemberOf(other), other.Spelling, other.RaisedBy?.Spelling ?? "a step of the run", other.Issue!))])
            : string.Empty;

    /// <summary>What the event of <paramref name="triage"/>'s start says of the visit it shares: the others it checks, or the visit that checked it; null where it shares none.</summary>
    private string? TogetherSaid(FlowInstance triage)
        => triage is { Verdict: not null, CheckedIn: { } visit } ? $"checked in the visit of '{_ids.Said(visit)}'"
            : triage.Verdict is { } repeat && TextOf(repeat["duplicates"]) is { } first ? $"the failure '{first}' holds already, by the engine's own proof: one fix serves both"
            : triage.Verdict is { } joined && JoinsIn(joined) is { } problem ? $"it was reported as part of '{problem}', which stands at the same place: one mend serves both"
            : BesideOf(triage) is { Count: > 0 } beside ? $"its visit checks the {ReportText.Counted(beside.Count, "issue")} of {ReportText.Listed([.. beside.Select(other => $"'{other.Spelling}'")], "and")} too"
            : null;

    /// <summary>The triage whose visit <paramref name="triage"/> waits on: it checks its issue, and may still answer. Null where there is none.</summary>
    private FlowInstance? VisitWaitedFor(FlowInstance triage)
        => triage is { Verdict: null, CheckedIn: { } id }
            && _instances.TryGetValue(id, out var visit)
            && visit is { Left: true, Verdicts: null }
            && visit.ChecksToo.Contains(triage.Id, StringComparer.Ordinal)
                ? visit
                : null;

    /// <summary>
    /// Parts the answer of <paramref name="triage"/>'s visit, where it checked several issues: each verdict is kept in its own
    /// record, whole, before it ends - so a session that takes the run up parts the same answer again
    /// (<see cref="TakeUpWhatWasCheckedTogether"/>) - and given the triage it is of. Its own is its output.
    /// </summary>
    /// <param name="triage">A triage whose runner answered, done.</param>
    /// <param name="answer">The answer.</param>
    /// <returns>The triage's own output.</returns>
    private JsonNode? PartedOf(FlowInstance triage, JsonNode? answer)
    {
        if (BesideOf(triage) is not { Count: > 0 } beside)
        {
            return answer;
        }

        var own = answer?[MemberOf(triage)].Copy();
        var others = beside.Select(other => (Triage: other, Verdict: answer?[MemberOf(other)].Copy())).ToList();
        JoinTheSmall([(triage, own), .. others]);

        triage.Verdicts = new JsonObject(others.Select(other => KeyValuePair.Create(other.Triage.Id, other.Verdict)));
        GiveTheVerdicts(triage);
        return own;
    }

    /// <summary>Gives each triage <paramref name="visit"/> answered for its verdict, or, where it was found larger, a visit of its own; never one that has ended.</summary>
    private void GiveTheVerdicts(FlowInstance visit)
    {
        foreach (var other in visit.ChecksToo.Select(id => _instances.GetValueOrDefault(id)).OfType<FlowInstance>().Where(other => other.CheckedIn == visit.Id && !HasEnded(other)))
        {
            if (visit.Verdicts![other.Id] is { } verdict)
            {
                other.Verdict = verdict.Copy();
            }
            else
            {
                HasItsOwnVisit(other);
            }

            if (other.State == FlowInstanceState.NotStarted)
            {
                _holds.Track(other, kept: true);
            }
        }
    }

    /// <summary>
    /// Has each triage whose issue <paramref name="visit"/> checks beside its own, and has not answered for, checked by a visit of
    /// its own from here on, and <paramref name="visit"/>'s issue alone by any attempt it is given again: once it failed, was
    /// skipped or will never run, or is asked anew by a person - never as a pause, a stop or the run's end leaves it to go on with
    /// them, and no plan update ends one: a triage is a step of the top level, never of a work item. Its own record says so, in the write of how it stands: a session that takes the run up reads it there
    /// (<see cref="TakeUpWhatWasCheckedTogether"/>), wherever a crash came.
    /// </summary>
    private void LetTheOthersGo(FlowInstance visit)
    {
        if (visit is not { ChecksToo.Count: > 0, Verdicts: null, CheckedAlone: false })
        {
            return;
        }

        foreach (var other in BesideOf(visit).Where(other => !HasEnded(other)))
        {
            HasItsOwnVisit(other);

            if (other.State == FlowInstanceState.NotStarted)
            {
                _holds.Track(other, kept: true);
            }
        }

        visit.CheckedAlone = true;
    }

    /// <summary>Has <paramref name="triage"/> checked by a visit of its own from here on.</summary>
    private static void HasItsOwnVisit(FlowInstance triage) => (triage.CheckedIn, triage.CheckedAlone, triage.Verdict) = (null, true, null);

    /// <summary>Whether <paramref name="triage"/> ended for good: what a session that takes the run up starts again is none.</summary>
    private static bool HasEnded(FlowInstance triage) => triage.State is FlowInstanceState.Done or FlowInstanceState.Failed or FlowInstanceState.Skipped;

    /// <summary>
    /// Reads back which visit checks which issues, of the records of the visits alone: a triage a visit names waits on it, or is
    /// given what it answered, or, where the visit ended without an answer, has its own; one that names a visit which does not name it - the write that would have said so was never made -
    /// waits on none.
    /// </summary>
    private void TakeUpWhatWasCheckedTogether()
    {
        foreach (var visit in _kept.Triages.Where(triage => triage.ChecksToo.Count > 0).ToList())
        {
            foreach (var other in visit.ChecksToo.Select(id => _instances.GetValueOrDefault(id)).OfType<FlowInstance>().Where(other => other is { CheckedIn: null, CheckedAlone: false } && !HasEnded(other)))
            {
                other.CheckedIn = visit.Id;
            }

            if (visit.Verdicts is not null)
            {
                GiveTheVerdicts(visit);
            }
            else if (visit.CheckedAlone)
            {
                foreach (var other in BesideOf(visit).Where(other => !HasEnded(other)))
                {
                    HasItsOwnVisit(other);
                }
            }
        }

        foreach (var triage in _kept.Triages.Where(triage => triage.CheckedIn is not null && !HasEnded(triage)).ToList())
        {
            if (_instances.GetValueOrDefault(triage.CheckedIn!)?.ChecksToo.Contains(triage.Id, StringComparer.Ordinal) != true)
            {
                triage.CheckedIn = null;
            }
        }
    }

    /// <summary>What <paramref name="asking"/> - the triages one visit checks - looks up: each line once, and, where its marks are not the same for all of them, for whom it is so.</summary>
    /// <param name="asking">The triages, the visit's own first; none for a step that reports issues.</param>
    /// <param name="text">What a line given holds; null for every line.</param>
    private List<string> IssuesFoundFor(IReadOnlyList<FlowInstance> asking, string? text)
    {
        if (asking.Count < 2)
        {
            return IssuesTaken.Lines(asking.FirstOrDefault(), text);
        }

        List<string> lines = [];
        var by = new Dictionary<string, List<string>>(StringComparer.Ordinal);

        foreach (var triage in asking)
        {
            foreach (var line in IssuesTaken.Lines(triage, text))
            {
                if (!by.TryGetValue(line, out var found))
                {
                    by[line] = found = [];
                    lines.Add(line);
                }

                found.Add(MemberOf(triage));
            }
        }

        return [.. lines.Select(line => by[line].Count == asking.Count ? line : $"{line} [for {string.Join(", ", by[line])}]")];
    }
}
