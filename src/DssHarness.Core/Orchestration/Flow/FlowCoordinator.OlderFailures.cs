using System.Text.Json.Nodes;
using DssHarness.Core.Json;
using DssHarness.Core.Output;
using DssHarness.Core.Results;
using DssHarness.Core.Testing.Affected;

namespace DssHarness.Core.Orchestration.Flow;

/// <content>
/// Older failures that block a work item, reported by the engine from its own proof of a test step's red
/// (<see cref="FlowOlderFailure"/>), never left to an agent to notice: as the step that mends that red ends, each is owed its triage
/// beside what its agent reports, and where they are all that is red no agent is asked at all. Each stops the step, so the item waits,
/// and is verified again once the failure is fixed. The first work item that meets a failure has it triaged; every other that meets
/// it while that stands is answered a repeat of it (<see cref="RepeatedNow"/>), with no agent and no seat, and the one fix serves them all.
/// What is kept is the reports alone: every answer the engine gives here is made again of the run's records by a session that takes it up.
/// </content>
public sealed partial class FlowCoordinator
{
    /// <summary>What a triage that calls an issue the engine proved unproven is told.</summary>
    private const string ProvedAlready = "its answer's course is unproven, and the engine's own runs proved the issue: where the base commit does not show it, a change since broke it or the cause is outside the repository, and its course is fix";

    /// <summary>What the red a step answers asks of it, weighed of the engine's proof of that red and of the run as it stands (<see cref="WeighTheRed"/>).</summary>
    /// <param name="Asks">Whether something of it is the step's agent's to mend.</param>
    /// <param name="Reported">The older failures the engine reports as the step ends: each stops the step, till the run has fixed it.</param>
    /// <param name="ToItsAgent">The red tests its work item names and that were red before it: its own agent's work till that one reports one as not its own.</param>
    /// <param name="WaitsFor">Where nothing else is left: the work item, by its scope, that mends what is red for both, which the step waits for; null for none.</param>
    /// <param name="Waited">What that one mends.</param>
    /// <param name="MendedBy">Where nothing else is left: the work item whose folded work mended it, which the step's tree has not taken in; null for none.</param>
    private sealed record WeighedRed(bool Asks, IReadOnlyList<FlowOlderFailure.Met> Reported, IReadOnlyList<FlowOlderFailure.Met> ToItsAgent, Scope? WaitsFor = null, string? Waited = null, Scope? MendedBy = null);

    /// <summary>
    /// What <paramref name="step"/>, a reason step that answers a test step's red and names a triage, has to do of that red; null for every
    /// other step. The one place that says whose each older failure is:
    /// <list type="bullet">
    /// <item>within a visit of the recovery, what the visit was taken to fix and each test the remedy names are the remedy's own
    /// (<see cref="IsItsOwnToMend"/>): its agent is asked;</item>
    /// <item>one a triage of the engine's holds already is reported, whoever met it: it is fixed there, once;</item>
    /// <item>a test a work item of the plan names is that item's own work first: its agent is asked, and it is an older failure once
    /// that one reports it as not its own (<see cref="WithTheOlderFailuresMet"/>). Of two items that name it the one that met it first
    /// mends it for both (<see cref="MenderBefore"/>);</item>
    /// <item>every other is reported.</item>
    /// </list>
    /// Where the last take-in of the step's tree left a path out for its conflict (<see cref="LeftOutOf"/>), a failure whose fix is done is
    /// the agent's too: the fix is in the main tree, and only that agent's work keeps it out of its own.
    /// </summary>
    /// <param name="step">A step.</param>
    private WeighedRed? WeighTheRed(FlowInstance step)
    {
        if (MendsTheRedOf(step) is not { DeclaredScope: not null } tested || step.DeclaredScope is not { } scope)
        {
            return null;
        }

        if (SentBackIn(step) is { State: FlowInstanceState.Done } before)
        {
            return new(Asks: !WasStoppedByOlderFailuresAlone(before), [], []);
        }

        return Weighed(tested, scope, step.HeldAs, step);
    }

    /// <summary>
    /// Whether only what the engine reported stopped <paramref name="before"/>, a step that mended a red and ended done: sent back once that is
    /// fixed it is asked nothing, for it mended what was its own, and the tests say what is left.
    /// </summary>
    private bool WasStoppedByOlderFailuresAlone(FlowInstance before) => Work.Each(_kept.Stopping(before)).All(triage => triage.Issue is { IsProved: true });

    /// <summary>
    /// Whether the engine has the answer of <paramref name="handler"/>'s next visit itself, raised in <paramref name="scope"/> for the red
    /// <paramref name="tested"/> ended with: then its bound, which counts what an agent tried, holds it back from nothing.
    /// </summary>
    private bool NeedsNoAgentFor(FlowInstance tested, Scope scope, WorkflowStep handler)
        => handler is { Type: "reason", OnPreExisting: not null } && tested is { Step.Type: "test", State: FlowInstanceState.Failed } && !Weighed(tested, scope, handler.Name, visit: null).Asks;

    /// <summary>As <see cref="WeighTheRed"/>, of the red of <paramref name="tested"/> for a visit of the step named <paramref name="handler"/> in <paramref name="scope"/>: <paramref name="visit"/>, or one still to be made.</summary>
    private WeighedRed Weighed(FlowInstance tested, Scope scope, string handler, FlowInstance? visit)
    {
        var around = scope.RecoveryAround?.OwnGroupInstance;
        var item = around is null ? scope.ItemAround : null;
        var metIn = TreeTookIn(tested);

        // A leg whose run may have failed beyond the tests it names - on some runners each red one - tells whether it did once they are
        // fixed and it has run again: no agent is asked to look for it before that. With nothing to wait for, one is (alone, below).
        var all = FlowOlderFailure.AllIn(tested.Output, metIn, IsHeldFor(tested, around), orMayBe: true);
        var asks = all is null;
        var left = LeftOutOf(tested) is not null;
        List<FlowOlderFailure.Met> reported = [];
        List<FlowOlderFailure.Met> toItsAgent = [];
        (Scope Item, string Test)? waits = null;
        Scope? mendedBy = null;

        foreach (var met in Work.Each(all ?? FlowOlderFailure.MetIn(tested.Output, metIn)))
        {
            if (IsItsOwnToMend(around, met, scope))
            {
                asks = true;
            }
            else if (HeldAlready(met.Report, tested) is { } holder)
            {
                if (FateOfItsFix(holder) == IssueFate.Fixed && (left || WasSentBackForIt(tested, scope, handler, holder)))
                {
                    asks = true;
                }
                else
                {
                    reported.Add(met);
                }
            }
            else if (item is null || met.Test is null)
            {
                reported.Add(met);
            }
            else if (MenderBefore(item, met.Report, tested) is { } mender)
            {
                if (!mender.Folded)
                {
                    waits ??= (mender.Item, met.Test);
                }
                else if (left || AnsweredBefore(scope, handler, visit, mender.Item))
                {
                    // Its tree was brought up to date with that work once already, and it is red still: it is its own to look at.
                    asks = true;
                    toItsAgent.Add(met);
                }
                else
                {
                    mendedBy ??= mender.Item;
                }
            }
            else
            {
                asks = true;
                toItsAgent.Add(met);
            }
        }

        var alone = !asks && reported.Count == 0;
        asks |= alone && waits is null && mendedBy is null;
        return new(asks, reported, toItsAgent, alone ? waits?.Item : null, waits?.Test, alone && waits is null ? mendedBy : null);
    }

    /// <summary>
    /// Whether the fix <paramref name="holder"/> holds sent a visit of the step named <paramref name="handler"/> in <paramref name="scope"/> back once already, <paramref name="tested"/> being red
    /// of the failure still, for its tree took nothing in since: the recovery declares no take-in, or it ended otherwise than done. A fix pays once for the
    /// tests of a step to run again without its agent; what it could not bring there it brings no other time, so the agent is asked, whose visits its bound counts.
    /// </summary>
    private bool WasSentBackForIt(FlowInstance tested, Scope scope, string handler, FlowInstance holder)
        => LastDoneFixOf([holder]) is { EndedIn: > 0 } fix
            && TreeTookIn(tested) < fix.EndedIn
            && SentBackByFixes.Contains((fix, scope, handler));

    /// <summary>Which steps each visit of the recovery sent back, by the scope they are in and the name they are held by there: read once of the records as it is first asked for, and kept as each is decided.</summary>
    private HashSet<(FlowInstance Fix, Scope Scope, string Step)> SentBackByFixes
    {
        get
        {
            if (_sentBackByFixes is null)
            {
                _sentBackByFixes = [];

                foreach (var fix in Work.Each(_created).Where(static made => made.IsRecoveryVisit))
                {
                    foreach (var id in Work.Each(fix.Reruns ?? []))
                    {
                        if (_instances.GetValueOrDefault(id) is { } sentBack)
                        {
                            KeepThatItWasSentBack(fix, sentBack);
                        }
                    }
                }
            }

            return _sentBackByFixes;
        }
    }

    private HashSet<(FlowInstance Fix, Scope Scope, string Step)>? _sentBackByFixes;

    /// <summary>Keeps that <paramref name="fix"/> sent <paramref name="sentBack"/> back (<see cref="SentBackByFixes"/>), where that is kept already.</summary>
    private void KeepThatItWasSentBack(FlowInstance fix, FlowInstance sentBack)
    {
        if (sentBack.DeclaredScope is { } scope)
        {
            _ = _sentBackByFixes?.Add((fix, scope, sentBack.HeldAs));
        }
    }

    /// <summary>
    /// The issues <paramref name="step"/>, ended done, is owed the triage of: the older failures the engine reports of the red it answers
    /// (<see cref="WeighTheRed"/>), then what its agent reported, <paramref name="told"/> - but where that names one of those, or a red test
    /// its work item was asked to mend first, as the place of its issue (<see cref="FlowOlderFailure.PlacesIn"/>), the two are one issue, by
    /// the engine's title and place, so every item that meets it means one issue. One that only speaks of the test is an issue of its own.
    /// </summary>
    /// <param name="step">A step that ended done.</param>
    /// <param name="told">What its agent reported.</param>
    private IReadOnlyList<FlowPreExistingReport> WithTheOlderFailuresMet(FlowInstance step, IReadOnlyList<FlowPreExistingReport> told)
    {
        if (WeighTheRed(step) is not { } weighed)
        {
            return told;
        }

        List<FlowPreExistingReport> met = [];
        List<FlowPreExistingReport> others = [.. told];

        foreach (var (failure, reported) in Work.Each(weighed.Reported.Select(each => (each, true)).Concat(weighed.ToItsAgent.Select(each => (each, false)))))
        {
            // An agent tells of what the engine reports too: one failure, one issue - but only where its report is of that failure. One that
            // does not block is not, nor one at a broken build's file that never names its error: that may be another fault there, and
            // its own triage says whether it is.
            var said = others.FindAll(report => (!reported || (report.Blocks && (failure.Test is not null || Names(report, FlowOlderFailure.ErrorOf(failure.Report)))))
                && FlowOlderFailure.PlacesIn(report.Where).Contains(failure.Report.Where, StringComparer.Ordinal));

            if (said.Count == 0)
            {
                met.AddRange(reported ? [failure.Report] : []);
            }
            else
            {
                // The engine's title and place, by which it is one issue for all; all that the agent told of it stays with it.
                _ = others.RemoveAll(said.Contains);
                met.Add(failure.Report with
                {
                    Description = string.Join(' ', said.Select(report => ReportText.Sentence($"An agent told it as '{report.Title}' at {report.Where}: {report.Description}")).Prepend(failure.Report.Description)),
                    Evidence = string.Join(' ', said.Select(report => ReportText.Sentence(report.Evidence)).Prepend(failure.Report.Evidence)),
                });
            }
        }

        return [.. met, .. others];

        static bool Names(FlowPreExistingReport report, string error)
            => new[] { report.Title, report.Description, report.Evidence }.Any(text => text.Contains(error, StringComparison.Ordinal));
    }

    /// <summary>
    /// Whether <paramref name="met"/> is what a step that mends in <paramref name="around"/>, a visit of the recovery, is there to mend, whatever that visit was
    /// taken for - a failed step, an issue an agent told in its own words, or one the engine reported: a red test, which its remedy's own
    /// names chose; or a build that is red by what the visit's source holds - the same failure of a test step, the issue a triage holds,
    /// or one that names the file the error is in. False in no visit of the recovery.
    /// </summary>
    /// <param name="around">The visit of the recovery the step that mends is in; null for none.</param>
    /// <param name="met">The older failure.</param>
    /// <param name="scope">The scope of the step that mends, which says whose remedy it is of several: what another's is to mend is not its own (<see cref="IsAskedOf"/>).</param>
    private bool IsItsOwnToMend(FlowInstance? around, FlowOlderFailure.Met met, Scope? scope)
    {
        if (around is not { RaisedBy: { } taken } || IsAnotherRemedys(around, met, scope))
        {
            return false;
        }

        if (met.Test is not null)
        {
            return true;
        }

        if (!IsTriage(taken))
        {
            return FlowOlderFailure.FailuresIn(taken.Output).Any(failure => failure.Title == met.Report.Title && failure.Where == met.Report.Where);
        }

        return taken.Issue is { IsProved: false } told && FlowOlderFailure.PlacesIn(told.Where).Contains(met.Report.Where, StringComparer.Ordinal)
            || Work.Each(_kept.HoldingIssue(met.Report)).Any(triage => ReferenceEquals(triage, taken) || ReferenceEquals(FixSourceOf(triage).Source, taken));
    }

    /// <summary>
    /// Whether the run holds a failure as an older one already, for a step that ran <paramref name="tested"/>'s tests: another tree, without
    /// the changes of the step's own, showed it. So a build that shows it in the place of the error it showed before those changes is
    /// red by that failure, which stood behind, and no agent of the step is asked of it.
    /// </summary>
    private Func<FlowPreExistingReport, bool> IsHeldFor(FlowInstance tested, FlowInstance? around)
        => report => !IsItsOwnToMend(around, new FlowOlderFailure.Met(report, null, []), tested.DeclaredScope) && HeldAlready(report, tested) is not null;

    /// <summary>
    /// Whether the remedy <paramref name="step"/> tests may be folded though its tests are red, <paramref name="output"/> being what they showed:
    /// what the visit of the recovery was taken for is seen gone on every leg that showed it - the very test ran there and passed, or the leg built, or its build
    /// shows another error in its place, for behind a build that fails nothing else is seen -, and every red left was red before the remedy and is reported. How the
    /// fixes of those stand is not asked, so a fix waits for another only where that one's failure hides whether its own is gone. The legs stay red in
    /// the step's output, and are named with what the remedy folds; every work item is tested on them itself. What an agent told and no test showed is
    /// gone where every leg built and none is red at its place; a leg none of whose tests the remedy's changes chose hides nothing then, for no other fix has them
    /// run. Of several remedies each is held to what its own item is to mend (<see cref="IsAskedOf"/>). False for a step in no visit of the recovery, and where a leg may have failed beyond what it names.
    /// </summary>
    /// <param name="step">A test step whose attempt ended.</param>
    /// <param name="output">What it answered.</param>
    private bool IsRedByOlderFailuresAlone(FlowInstance step, JsonNode? output)
    {
        if (RecoveryAround(step) is not { RaisedBy: { } taken } visit)
        {
            return false;
        }

        var own = FailuresToMendIn(visit, output);

        if (FlowOlderFailure.AllIn(output, TreeTookIn(step), IsHeldFor(step, visit)) is not { } red)
        {
            return false;
        }

        var replaced = FlowOlderFailure.FailuresIn(output).Where(failure => failure.InsteadOf is not null).Select(failure => (failure.Leg, failure.InsteadOf!)).ToHashSet();

        var came = FlowOlderFailure.MendedIn(output);

        return (own.Count > 0 || (FlowOlderFailure.LegsSeen(output).Values.ToHashSet() is var seen && seen.Contains(true) && !seen.Contains(false)))
            && own.Where(failure => IsToBeSeen(step, visit, failure)).All(failure => came.GetValueOrDefault((failure.Leg, failure.Test)) == AgainOutcomes.Passed || replaced.Contains((failure.Leg, failure.Title)))
            && red.All(met => !IsItsOwnToMend(visit, met, step.DeclaredScope) && (HeldAlready(met.Report, step) is not null || _mendedFor.ContainsKey(met.Report.Key())));
    }

    /// <summary>
    /// What the visit of the recovery <paramref name="step"/> is a test step of was taken for, and the remedy it tests is to mend, as it is known now: each test and each
    /// leg's build its tests run whatever its changes choose, so whether it is gone is always seen. Empty outside a recovery, and where it is not known.
    /// </summary>
    /// <param name="step">A test step.</param>
    private IReadOnlyList<FlowRedToMend> RedToMendOf(FlowInstance step)
        => step.Step.Type == "test" && RecoveryAround(step) is { RaisedBy: not null } visit
            ? FlowRedToMend.Of(FailuresToMendIn(visit, null).Where(failure => IsToBeSeen(step, visit, failure)))
            : [];

    /// <summary>Whether the tests of <paramref name="step"/>, in <paramref name="visit"/>, are to show <paramref name="failure"/> gone: its remedy is the one to mend it, and no person took the fix without it (<see cref="TakenUnseen"/>).</summary>
    private bool IsToBeSeen(FlowInstance step, FlowInstance visit, FlowOlderFailure.Failure failure)
        => IsAskedOf(step.DeclaredScope, visit, failure) && !TakenUnseen.Contains((visit, failure.Leg, failure.Test));

    /// <summary>What a person took a fix without having seen gone, by the visit of the recovery that made the fix: read once of what its test steps' records tell (<see cref="FlowRedToMend.Accepted"/>), and kept as each is taken.</summary>
    private HashSet<(FlowInstance Visit, string Leg, string? Test)> TakenUnseen
    {
        get
        {
            if (_takenUnseen is null)
            {
                _takenUnseen = [];

                foreach (var tested in Work.Each(_created).Where(static made => made.Step.Type == "test"))
                {
                    KeepWhatWasTaken(tested);
                }
            }

            return _takenUnseen;
        }
    }

    private HashSet<(FlowInstance Visit, string Leg, string? Test)>? _takenUnseen;

    /// <summary>Keeps what <paramref name="tested"/>'s output tells was taken unseen (<see cref="TakenUnseen"/>), where that is kept already.</summary>
    private void KeepWhatWasTaken(FlowInstance tested)
    {
        if (_takenUnseen is not null && RecoveryAround(tested) is { } visit)
        {
            _takenUnseen.UnionWith(FlowOlderFailure.MendedIn(tested.Output).Where(each => each.Value == FlowRedToMend.Accepted).Select(each => (visit, each.Key.Leg, each.Key.Test)));
        }
    }

    /// <summary>
    /// A person takes the ending of <paramref name="tested"/> as it stands: where a remedy's tests failed for what they did not see (<see cref="UnseenSaid"/>), its output, which the
    /// answer's records hold, says that it was taken so, and no later test step of that visit of the recovery - after a review's rework, say - asks for it, and the person, again.
    /// </summary>
    private void TakeAsUnseen(FlowInstance tested)
    {
        if (UnseenSaid(tested).Length > 0)
        {
            tested.Output = FlowRedToMend.Accepting(tested.Output);
            KeepWhatWasTaken(tested);
        }
    }

    /// <summary>What the diagnosis of <paramref name="visit"/>, a visit of the recovery, must say which of its items mends (<see cref="FlowWorkItems.MendsOf"/>), as its check is handed it.</summary>
    /// <param name="visit">The visit.</param>
    private JsonArray RedToMendIn(FlowInstance visit)
        => [.. FlowRedToMend.Of(FailuresToMendIn(visit, null)).Select(red => (JsonNode)red.Value())];

    /// <summary>
    /// Whether the remedy <paramref name="scope"/> is in is the one to mend <paramref name="failure"/>, of those <paramref name="visit"/> was taken for: the item it builds names it in its
    /// <c>mends</c> - or no item of the diagnosis does, and then each is held to it. True where the recovery builds no items.
    /// </summary>
    private bool IsAskedOf(Scope? scope, FlowInstance visit, FlowOlderFailure.Failure failure)
    {
        for (var at = scope; at is not null && at.Place is not { IsRecovery: true }; at = at.Parent)
        {
            if (at.Index is not null && at.Item.ToNode() is JsonObject item && FlowWorkItems.NameOf(item) is not null)
            {
                return Names(item) || !CheckedItemsOf(visit).Any(Names);
            }
        }

        return true;

        bool Names(JsonNode? item) => new FlowRedToMend(failure.Leg, failure.Test, failure.Unit).IsNamedBy(FlowWorkItems.MendsOf(item));
    }

    /// <summary>Whether <paramref name="met"/> is what <paramref name="around"/> is there to mend, of what it was taken for and of each issue joined to that (<see cref="FailuresToMendIn"/>), and another remedy of it than the one <paramref name="scope"/> is in is to mend it, on every leg it is red on.</summary>
    private bool IsAnotherRemedys(FlowInstance around, FlowOlderFailure.Met met, Scope? scope)
    {
        var same = FailuresToMendIn(around, null).Where(failure => failure.Title == met.Report.Title && failure.Where == met.Report.Where && (met.Legs.Count == 0 || met.Legs.Contains(failure.Leg, StringComparer.Ordinal))).ToList();
        return same.Count > 0 && same.TrueForAll(failure => !IsAskedOf(scope, around, failure));
    }

    /// <summary>
    /// Whether <paramref name="tested"/>'s tests were not asked to show again something its remedy is to mend that is known by now: what an agent told, and another
    /// step's tests showed since. Running them again asks them of it, which only what other steps show makes true again.
    /// </summary>
    private bool AsksMoreNow(FlowInstance tested)
    {
        var asked = FlowOlderFailure.MendedIn(tested.Output);
        return RedToMendOf(tested).Any(red => !asked.ContainsKey((red.Leg, red.Test)));
    }

    /// <summary>
    /// Whether the run goes back to the tests <paramref name="fold"/>, a remedy's fold about to begin, depends on, for they were not asked to show again something the remedy is to
    /// mend that another step showed red since: nobody saw it pass, so nobody knows whether it is gone. The run is sent back to them as a handler's <c>then</c> sends it, and the
    /// fold is drawn again after them. Each such going back asks the tests for more than all before it, and what is asked for once is told of whatever they answer
    /// (<see cref="FlowRedToMend.Telling"/>), so it never goes round. A step its <c>when</c> skipped never ran, and is never gone back to.
    /// </summary>
    /// <param name="fold">A step the walk starts.</param>
    private bool HasItsTestsRunFirst(FlowInstance fold)
    {
        if (fold is not { Step.Type: "fold", DeclaredScope: { } scope } || RecoveryAround(fold) is null)
        {
            return false;
        }

        var unseen = Work.Each(scope.Members.Values).FirstOrDefault(tested =>
            tested is { Step.Type: "test", StartedAt: not null, LeftBy: null, State: FlowInstanceState.Done or FlowInstanceState.Skipped }
            && AsksMoreNow(tested)
            && ResetBy(scope, tested.Step).Any(reset => reset.Name == fold.Step.Name));

        if (unseen is null)
        {
            return false;
        }

        DecideRedirectOf(unseen, scope, unseen.Step);
        return true;
    }

    /// <summary>
    /// Where a person says that the run does not go back to <paramref name="tested"/>, a remedy's tests, before its fold (<see cref="HasItsTestsRunFirst"/>), for an agent made since is still
    /// open: what they were not asked for is told as not run, in their record, so the fold begins and no session asks again. What another step shows after that is asked of them anew.
    /// </summary>
    /// <param name="tested">What the run was to be sent back by.</param>
    /// <param name="target">The step it was to go back to.</param>
    private void AskNoMoreOf(FlowInstance tested, string target)
    {
        if (tested.Step.Type != "test" || !string.Equals(tested.Step.Name, target, StringComparison.Ordinal) || !AsksMoreNow(tested))
        {
            return;
        }

        tested.Output = FlowRedToMend.Telling(tested.Output, RedToMendOf(tested));
        WriteStepRecordOf(tested);
    }

    /// <summary>What the question of a remedy's tests at the bound of what mends them says where its failure was not seen gone: a test may be renamed or removed rightly, which a person alone can say, and says by one answer.</summary>
    private static string UnseenSaid(FlowInstance tested)
        => tested is { State: FlowInstanceState.Failed, Step.Type: "test" } && FlowRedToMend.Unseen(tested.Output) is { } unseen && tested.Error == unseen
            ? $": {unseen}. The fix may have renamed or removed it: accept takes the fix as it is"
            : string.Empty;

    /// <summary>
    /// Has <paramref name="step"/>, of a visit of the recovery, go on without the fixes of the older failures the engine reported as it ended, where nothing
    /// else stops it and its tests are worth running again at once: its agent mended something since they ran, they are to show more than they were asked for (<see cref="AsksMoreNow"/>), or all they show red was red before
    /// the remedy (<see cref="IsRedByOlderFailuresAlone"/>), which is folded beside it now that each is reported. Each going on follows a visit of its agent, which the step's
    /// own bound counts, or folds the remedy, so this never goes round. The triages hold their issues still, for whoever else waits.
    /// </summary>
    /// <param name="step">A step its issues may stop.</param>
    private void GoOnBesideOlderFailures(FlowInstance step)
    {
        if (step is not { State: FlowInstanceState.Done, LeftBy: null }
            || RecoveryAround(step) is null
            || _kept.Stopping(step) is not { Count: > 0 } stopping
            || MendsTheRedOf(step) is not { State: FlowInstanceState.Failed } tested
            || !Work.Each(stopping).All(triage => triage.Issue is { IsProved: true })
            || !((step.AnsweredFor is null && SentBackIn(step) is not { State: FlowInstanceState.Done }) || AsksMoreNow(tested) || IsRedByOlderFailuresAlone(tested, tested.Output)))
        {
            return;
        }

        LetGoOf(step, Work.Each(stopping).ToList());
    }

    /// <summary>
    /// <paramref name="told"/> without the problems all of whose evidence is calls this tool refused or the machine did not let run (<see cref="FlowPreExistingReport.RestsOnARefusal"/>):
    /// no change of the code mends those, so no triage is paid for one. Each is said in the run's events; the step of the run that meets the same refusal asks for what puts it right.
    /// </summary>
    private IReadOnlyList<FlowPreExistingReport> WithoutTheRefused(FlowInstance step, IReadOnlyList<FlowPreExistingReport> told)
    {
        foreach (var issue in told.Where(issue => issue.RestsOnARefusal))
        {
            Record(FlowChangeKind.Step, step, detail: $"'{issue.Title}' begins no triage: every call it rests on was refused, or its machine did not let it run, which shows nothing of the code");
        }

        return [.. told.Where(issue => !issue.RestsOnARefusal)];
    }

    /// <summary>
    /// The issues <paramref name="step"/>, ended, is owed the triage of: those its agent reports and the older failures that block it (<see cref="WithTheOlderFailuresMet"/>); and, of a
    /// test step, each cause of the red it met that blocks nothing (<see cref="OlderReds"/>), said to be met where its tree took the main tree in last - but, within a visit of the
    /// recovery, none all of whose tests are what the visit is there to mend, and none all of whose tests a failure that blocks another item is held for already (<see cref="HeldAlready"/>).
    /// </summary>
    /// <param name="step">A step that ended.</param>
    /// <param name="passed">Whether it ended done.</param>
    /// <param name="told">What its attempt reported.</param>
    private IReadOnlyList<FlowPreExistingReport> IssuesMetBy(FlowInstance step, bool passed, IReadOnlyList<FlowPreExistingReport> told)
    {
        if (step.Step.Type != "test")
        {
            if (!passed)
            {
                return told;
            }

            HandBackWhatWasLeft(step);
            return WithTheOlderFailuresMet(step, told);
        }

        if (told.Count == 0)
        {
            return told;
        }

        var mends = RedToMendOf(step).Select(red => (red.Leg, red.Test)).ToHashSet();
        var tookIn = TreeTookIn(step);

        return [.. told.Where(issue => !(issue.Shown ?? []).All(red => mends.Contains((red.Leg, red.Test)) || IsHeld(red))).Select(issue => issue.IsProved ? issue with { MetIn = tookIn } : issue)];

        bool IsHeld(FlowRedTest red)
            => FlowOlderFailure.Of(red) is var failure
                && HeldAlready(new FlowPreExistingReport(failure.Title, string.Empty, failure.Where, string.Empty, Blocks: true) { MetIn = tookIn }, step) is not null;
    }

    /// <summary>
    /// What a visit of the recovery was taken for, <paramref name="taken"/>, by its title on each leg that showed it: of a cause of several red tests, each that any step of the run showed of it, also since it was reported; of an issue the engine
    /// reported, those its report was made of; of a test step, all that was red there; of an issue an agent told in its own words, what
    /// any test step of the run showed at the place it names, and what <paramref name="output"/>, its remedy's own tests', says they showed there without that remedy. None where that is not known.
    /// </summary>
    private IReadOnlyList<FlowOlderFailure.Failure> FailureOf(FlowInstance taken, JsonNode? output)
        => taken.Issue is { Shown: { Count: > 0 } shown } cause ? [.. shown.Select(FlowOlderFailure.Of).Concat(Seen.ByCause.GetValueOrDefault(cause.Key()) ?? []).Distinct()]
            : !IsTriage(taken) ? [.. FlowOlderFailure.FailuresIn(taken.Output).Select(failure => failure with { InsteadOf = null }).Distinct()]
            : taken is { Issue: { IsProved: true } issue, RaisedBy: { } reporter } && MendsTheRedOf(reporter, ended: true) is { } tested
                ? [.. FlowOlderFailure.FailuresIn(tested.Output).Where(failure => failure.Title == issue.Title && failure.Where == issue.Where).Select(failure => failure with { InsteadOf = null }).Distinct()]
            : taken.Issue is { IsProved: false } told
                ? [.. FlowOlderFailure.PlacesIn(told.Where).SelectMany(place => (Seen.Shown.GetValueOrDefault(place) ?? []).AsEnumerable()
                    .Concat(FlowOlderFailure.FailuresIn(output).Where(failure => failure.InsteadOf is { } without && FlowOlderFailure.IsOfFile(without, place)).Select(failure => new FlowOlderFailure.Failure(failure.Leg, failure.InsteadOf!, place, null, null)))).Distinct()]
            : [];

    /// <summary>
    /// What <paramref name="visit"/> of the recovery is there to mend (<see cref="FailureOf"/>): of what it was taken for, and of each issue joined to that whose red tests the engine told, for its fix settles those
    /// too - none of one its agent handed back (<see cref="IsHandedBack"/>).
    /// </summary>
    /// <param name="visit">The visit.</param>
    /// <param name="output">What its remedy's own tests answered; null where none is asked of.</param>
    private IReadOnlyList<FlowOlderFailure.Failure> FailuresToMendIn(FlowInstance visit, JsonNode? output)
        => visit.RaisedBy is not { } taken ? []
            : [.. (IsHandedBack(taken) ? [] : FailureOf(taken, output)).Concat(JoinedWith(visit).Where(joined => joined.Issue?.Shown is not null && !IsHandedBack(joined)).SelectMany(joined => FailureOf(joined, null))).Distinct()];

    /// <summary>Each visit of the recovery taken for a failed test step, by each failure that step showed: the newest that was. Read as each is made (<see cref="MendersTurned"/>).</summary>
    private readonly Dictionary<(string Title, string Where), FlowInstance> _mendedFor = [];

    /// <summary>How <paramref name="result"/> ends <paramref name="instance"/> (<see cref="Ends"/>), as the run stands.</summary>
    private (bool Passed, int Exit, string? Error, OutcomeCause Cause) EndsOf(FlowInstance instance, FlowStepResult result)
        => Ends(instance.Step, result, besideOthers: result.Proof is not null && IsRedByOlderFailuresAlone(instance, result.Output));

    /// <summary>
    /// Where in the run's order the tree <paramref name="tested"/>'s tests ran in took the main tree in last, before they began: a fix that
    /// ended after that is not in it, whenever the tests ran, and what they show is met before it. Of an agent's tree, as its
    /// create-agent step or the last refresh of it that ended done began; of the main tree, as the tests began.
    /// </summary>
    private long TreeTookIn(FlowInstance tested)
    {
        if (tested.WorksIn is not { } agent)
        {
            return tested.AttemptBegan;
        }

        return Math.Min(tested.AttemptBegan, Seen.TookIn.GetValueOrDefault(agent, long.MaxValue));
    }

    /// <summary>
    /// Where <paramref name="reporter"/> met <paramref name="issue"/> in the run's order: where the tree that showed it took the main tree in last, whoever
    /// tells of it - the tests' tree, as the engine reports with it, or the tree the step works in (<see cref="TreeTookIn"/>). A tree made before a fix
    /// excuses a step's report once: one a visit of the recovery sent back met what it tells again after that fix, for it was told of the fix and what
    /// its tree left out of it (<see cref="SentBackSaid"/>) - so a step that tells of it at each visit has it counted against the recovery's own bound.
    /// </summary>
    private long MetInFor(FlowPreExistingReport issue, FlowInstance reporter)
        => issue.MetIn ?? Math.Min(reporter.AttemptBegan, Math.Max(TreeTookIn(reporter), ToldOfFixesTill(reporter)));

    /// <summary>
    /// The visit of the recovery that sent <paramref name="visit"/> back to run again (<see cref="WasSentBack"/>): the one it was left by, or, of a visit nothing left - a
    /// handler's, which is raised again -, the last that fixed what stopped it. Null where none did.
    /// </summary>
    private FlowInstance? FixThatSentBack(FlowInstance visit)
        => !WasSentBack(visit) ? null
            : visit.LeftBy is { } by && _instances.GetValueOrDefault(by) is { IsRecoveryVisit: true } left ? left
            : LastDoneFixOf(_kept.Stopping(visit));

    /// <summary>What <see cref="ToldOfFixesTill"/> read of each visit, so a step sent back many times costs a look a visit.</summary>
    private readonly Dictionary<FlowInstance, long> _toldTill = new(ReferenceEqualityComparer.Instance);

    /// <summary>
    /// Just after the last end, in the run's order, of every fix that sent a visit of its step before <paramref name="visit"/> back to run again
    /// (<see cref="WasSentBack"/>): what those fixed the step was told of, whatever sent the run to this visit. 0 where none did.
    /// </summary>
    private long ToldOfFixesTill(FlowInstance visit)
    {
        var unread = new Stack<(FlowInstance Visit, FlowInstance? Before)>();
        var till = 0L;

        for (var at = visit; at is not null && !_toldTill.TryGetValue(at, out till); at = unread.Peek().Before)
        {
            Work.Step();
            till = 0;
            unread.Push((at, VisitBefore(at)));
        }

        while (unread.TryPop(out var next))
        {
            if (next.Before is { } before && FixThatSentBack(before) is { EndedIn: > 0 } fix)
            {
                till = Math.Max(till, fix.EndedIn + 1);
            }

            _toldTill[next.Visit] = till;
        }

        return till;
    }

    /// <summary>
    /// Whether the agent's tree <paramref name="instance"/> works in, which the run made, took nothing in since the fix that sent <paramref name="before"/>, its
    /// visit before, back: the recovery declares no take-in, or it did not end done.
    /// </summary>
    private bool TookNothingInSince(FlowInstance instance, FlowInstance before)
        => instance.WorksIn is { } agent && FixThatSentBack(before) is { } fix && Seen.TookIn.TryGetValue(agent, out var took) && took < fix.EndedIn;

    /// <summary>What the run's ended steps say of its trees and of what they showed: read once of them, as it is first asked for, and kept as each ends.</summary>
    private SeenOfTheTrees Seen
    {
        get
        {
            if (_seen is null)
            {
                _seen = new();

                foreach (var ended in Work.Each(_created))
                {
                    KeepWhatItSaysOfTheTrees(ended);
                }
            }

            return _seen;
        }
    }

    private SeenOfTheTrees? _seen;

    /// <summary>What is kept of the run's trees (<see cref="Seen"/>).</summary>
    private sealed class SeenOfTheTrees
    {
        /// <summary>Where each agent's tree took the main tree in last (<see cref="TreeTookIn"/>).</summary>
        public Dictionary<string, long> TookIn { get; } = new(StringComparer.Ordinal);

        /// <summary>What the last take-in of each agent's tree left out, with where it began; null where it left nothing.</summary>
        public Dictionary<string, (long At, string? Said)> LeftOut { get; } = new(StringComparer.Ordinal);

        /// <summary>Why the last take-in of each agent's tree failed by something other than a conflict, and where in the run's order it began; nothing said where that one was done.</summary>
        public Dictionary<string, (long At, string? Said)> TakeInFailed { get; } = new(StringComparer.Ordinal);

        /// <summary>Where each work item folded its work last, by its scope.</summary>
        public Dictionary<Scope, long> FoldedIn { get; } = new(ReferenceEqualityComparer.Instance);

        /// <summary>Where the run last folded work or ended a visit of the recovery done; 0 where it did neither.</summary>
        public long MovedIn { get; set; }

        /// <summary>Each failure a leg showed, by the place it names: a build's file, or a test.</summary>
        public Dictionary<string, HashSet<FlowOlderFailure.Failure>> Shown { get; } = new(StringComparer.Ordinal);

        /// <summary>Each red test any step showed of an older problem, by that problem's title and place (<see cref="OlderReds"/>).</summary>
        public Dictionary<(string Title, string Where), HashSet<FlowOlderFailure.Failure>> ByCause { get; } = [];

        /// <summary>The triages that sent to fix what an agent told in its own words, by each place it names, in the order they ended.</summary>
        public Dictionary<string, List<FlowInstance>> Told { get; } = new(StringComparer.Ordinal);
    }

    /// <summary>Each failure the tests of <paramref name="step"/>, a test step, showed, in whichever of its attempts.</summary>
    private static IReadOnlyList<FlowShownFailure> ShownBy(FlowInstance step)
        => [.. step.ShownBefore.Concat(FlowOlderFailure.FailuresIn(step.Output).Select(failure => new FlowShownFailure(failure.Leg, failure.Title, failure.Where, failure.Unit))).Concat(FlowOlderFailure.CausesIn(step.Output)).Distinct()];

    /// <summary>
    /// Keeps what <paramref name="step"/>, where it ended, says of the run's trees (<see cref="SeenOfTheTrees"/>): that it took the main tree
    /// in, for each agent whose tree it made or refreshed whole, or left a path out; that its work item folded; what its tests showed, and
    /// where; and what an agent told that it sent to fix.
    /// </summary>
    /// <param name="step">A step that ended, or the target of one.</param>
    private void KeepWhatItSaysOfTheTrees(FlowInstance step)
    {
        if (_seen is not { } seen)
        {
            return;
        }

        if (step.State == FlowInstanceState.Done && (step.IsRecoveryVisit || step.Step.Type == "fold"))
        {
            seen.MovedIn = Math.Max(seen.MovedIn, step.EndedIn);
        }

        switch (step.Step.Type)
        {
            case "test":
                // What it answered last, though it is at its tests again: so every session of the run knows the same.
                foreach (var failure in Work.Each(ShownBy(step)))
                {
                    _ = (seen.Shown.TryGetValue(failure.Where, out var on) ? on : seen.Shown[failure.Where] = []).Add(new(failure.Leg, failure.Title, failure.Where, null, failure.Unit));

                    if (failure.Cause is { } cause)
                    {
                        _ = (seen.ByCause.TryGetValue((cause.Title, cause.Where), out var of) ? of : seen.ByCause[(cause.Title, cause.Where)] = []).Add(new(failure.Leg, failure.Title, failure.Where, null, failure.Unit));
                    }
                }

                return;
            case "fold" when step is { State: FlowInstanceState.Done, DeclaredScope.ItemAround: { } item }:
                seen.FoldedIn[item] = Math.Max(seen.FoldedIn.GetValueOrDefault(item), step.EndedIn);
                return;
            case "reason" when step is { State: FlowInstanceState.Done, Issue: { IsProved: false } told } && IsTriage(step) && CourseOf(step) == "fix":
                foreach (var place in Work.Each(FlowOlderFailure.PlacesIn(told.Where)))
                {
                    var held = seen.Told.TryGetValue(place, out var triages) ? triages : seen.Told[place] = [];

                    if (held.Count == 0 || !ReferenceEquals(held[^1], step))
                    {
                        held.Add(step);
                    }
                }

                return;
            case "create-agent" or "refresh" or "rebase":
                break;
            default:
                return;
        }

        foreach (var (agent, state, asked, said) in step.Step.WorksOnTargets
            ? Work.Each(step.Targets ?? []).Select(target => (target.Agent, target.State, target.EndedByQuestion, target.Error))
            : (step.Step.Type == "create-agent" ? step.Made : step.WorksIn) is { } one && Ended(step)
                ? [(one, step.State == FlowInstanceState.Done ? FlowTargetRecord.Done : FlowTargetRecord.Failed, step.EndedByQuestion, step.Error)]
                : Enumerable.Empty<(string, string, string?, string?)>())
        {
            var done = state == FlowTargetRecord.Done;

            if (done)
            {
                seen.TookIn[agent] = Math.Max(seen.TookIn.GetValueOrDefault(agent), step.FirstAttemptBegan);
            }

            if ((done || (state == FlowTargetRecord.Failed && asked != "foldConflicts")) && step.FirstAttemptBegan >= seen.TakeInFailed.GetValueOrDefault(agent).At)
            {
                seen.TakeInFailed[agent] = (step.FirstAttemptBegan, done ? null : said ?? "its take-in failed");
            }

            if ((done || asked == "foldConflicts") && step.FirstAttemptBegan >= seen.LeftOut.GetValueOrDefault(agent).At)
            {
                seen.LeftOut[agent] = (step.FirstAttemptBegan, done ? null : said ?? "a path of it conflicts with the main tree");
            }
        }
    }

    /// <summary>The test step whose red <paramref name="step"/>, a reason step that names a triage, answers - its attempt still the one it answers; null for every other.</summary>
    /// <param name="step">A step.</param>
    /// <param name="ended">Whether it ended, its red answered: what it answered is asked for then, whatever became of the test step since.</param>
    private static FlowInstance? MendsTheRedOf(FlowInstance step, bool ended = false)
        => step is { Step: { Type: "reason", OnPreExisting: not null, On: not null }, RaisedBy: { Step.Type: "test" } tested } && (ended || step.RaisedByAttempt == tested.Attempt) ? tested : null;

    /// <summary>
    /// Which work items of the plan met the red tests they name that were red before them, read of the steps that mend them, as each is
    /// made or taken up of its record, ended or not (<see cref="MendersTurned"/>); none of it is kept in the records.
    /// </summary>
    private sealed class RedMeeters
    {
        /// <summary>The items that met each such test, by the words it is known by, each under where in the run it first met any, the first first.</summary>
        private readonly Dictionary<(string Title, string Where), SortedDictionary<long, Scope>> _meet = [];

        /// <summary>Where in the run each item first met such a test: the one that did first mends one for the others, so two never wait for each other.</summary>
        private readonly Dictionary<Scope, long> _metFirst = new(ReferenceEqualityComparer.Instance);

        /// <summary>The steps read already.</summary>
        private readonly HashSet<FlowInstance> _read = new(ReferenceEqualityComparer.Instance);

        /// <summary>Reads <paramref name="step"/> where it mends a red in a work item of the plan, once.</summary>
        public void Read(FlowInstance step)
        {
            if (step is not { DeclaredScope: { RecoveryAround: null, ItemAround: { } item } } || MendsTheRedOf(step) is not { } tested || !_read.Add(step))
            {
                return;
            }

            foreach (var met in Work.Each(FlowOlderFailure.MetIn(tested.Output, 0)).Where(met => met.Test is not null))
            {
                var items = _meet.TryGetValue((met.Report.Title, met.Report.Where), out var held) ? held : _meet[(met.Report.Title, met.Report.Where)] = [];
                _ = _metFirst.TryAdd(item, step.MadeAt);
                items[_metFirst[item]] = item;
            }
        }

        /// <summary>Whether <paramref name="item"/> met any.</summary>
        public bool Holds(Scope item) => _metFirst.ContainsKey(item);

        /// <summary>The items that met <paramref name="met"/> and that met such a test before <paramref name="item"/> did, the first first.</summary>
        public IEnumerable<Scope> Before(Scope item, FlowPreExistingReport met)
        {
            var own = _metFirst.GetValueOrDefault(item, long.MaxValue);
            return Work.Each(_meet.GetValueOrDefault((met.Title, met.Where)) ?? []).TakeWhile(other => other.Key < own).Select(other => other.Value);
        }
    }

    private RedMeeters _meeters = new();

    /// <summary>
    /// As <see cref="WeighTheRed"/>, what <paramref name="step"/> waits for another work item to mend, with who met what read again of every
    /// step the run made: what is kept of it says the same, or a step turned and nothing told it. Null for none.
    /// </summary>
    private string? MenderWaitedForAnew(FlowInstance step)
    {
        if (MendsTheRedOf(step) is null)
        {
            return null;
        }

        var kept = _meeters;
        _meeters = new();

        try
        {
            foreach (var made in _created)
            {
                _meeters.Read(made);
            }

            return WeighTheRed(step) is { WaitsFor: { } mender, Waited: { } red } ? FlowWaits.MendedBy($"'{_ids.Spelt(mender.Id)}'", red) : null;
        }
        finally
        {
            _meeters = kept;
        }
    }

    /// <summary>The visits of the recovery already read into <see cref="_mendedFor"/>.</summary>
    private readonly HashSet<FlowInstance> _mendedForRead = new(ReferenceEqualityComparer.Instance);

    /// <summary>What a step that waits for another work item to mend what is red is filed under: asked again as that item folds or ends, or a triage takes the failure (<see cref="MendersTurned"/>).</summary>
    /// <param name="Item">The item, by its scope.</param>
    private readonly record struct MendedIn(Scope Item);

    /// <summary>
    /// Told as anything of <paramref name="instance"/> turned: a step that mends a red in a work item of the plan is read into
    /// <see cref="_meeters"/>; and where a work item in it folds, ends, or has the engine report what it met, what waits for it is asked again.
    /// </summary>
    private void MendersTurned(FlowInstance instance)
    {
        _meeters.Read(instance);

        if (instance is { IsRecoveryVisit: true, RaisedBy: { Step.Type: "test" } failed } && _mendedForRead.Add(instance))
        {
            foreach (var (_, title, where, _, _) in Work.Each(FlowOlderFailure.FailuresIn(failed.Output)))
            {
                _mendedFor[(title, where)] = instance;
            }
        }

        if ((IsTriage(instance) ? instance.RaisedBy : instance) is { DeclaredScope.ItemAround: { } turned }
            && _meeters.Holds(turned)
            && (IsTriage(instance) || (Ended(instance) && (instance.Step.Type == "fold" || !MayStillFold(turned)))))
        {
            _holds.Release(new MendedIn(turned));
        }

        // The item itself, ended: a last step drawn skipped tells no turn of its own once it is the item's.
        if (instance.ScopeOf is { } over && Ended(instance) && _meeters.Holds(over))
        {
            _holds.Release(new MendedIn(over));
        }
    }

    /// <summary>Whether the work item <paramref name="item"/> is still to do some of its work, and no plan update takes it back.</summary>
    private bool MayStillFold(Scope item) => item.EndingFor is null && !WorkOfScopeOver(item);

    /// <summary>
    /// The work item that mends <paramref name="met"/> for <paramref name="item"/> too, which names the same red test: of those that met
    /// it, the one that met such a test before every other, where that is before <paramref name="item"/> did, and it has folded its work
    /// since <paramref name="tested"/>'s tree took the main tree in, or still may. Null where <paramref name="item"/> mends it itself.
    /// </summary>
    private (Scope Item, bool Folded)? MenderBefore(Scope item, FlowPreExistingReport met, FlowInstance tested)
    {
        var took = TreeTookIn(tested);

        foreach (var other in _meeters.Before(item, met))
        {
            var folded = Seen.FoldedIn.GetValueOrDefault(other);

            if (folded > took)
            {
                return (other, true);
            }

            if (folded == 0 && MayStillFold(other))
            {
                return (other, false);
            }
        }

        return null;
    }

    /// <summary>Whether a visit of the step named <paramref name="handler"/> in <paramref name="scope"/>, before <paramref name="visit"/> where there is one, was answered for <paramref name="mender"/>'s folded work already.</summary>
    private bool AnsweredBefore(Scope scope, string handler, FlowInstance? visit, Scope mender)
        => _kept.AnsweredFor(scope, handler, mender.Id) is var visits && (visit is null ? visits.Newest : visits.NewestBefore(visit)).Any();

    /// <summary>
    /// What <c>source.mendedBy</c> reads for <paramref name="step"/>, ended: the work item whose folded work mended a test of the red it answers, which the step's tree has not
    /// taken in - the one the engine gave its answer for; or, of a step whose agent mended what is its own, one that folded such work by the time it ended.
    /// So its tree takes that in before its tests run, which would only meet that red again. A fix of the recovery is none: the step is sent back for it, with a
    /// take-in of its own. Empty where there is none, and where the last take-in left a path out: that agent carries the main tree's side of it itself.
    /// </summary>
    private string MendedInTheMainTree(FlowInstance step)
    {
        if (step.AnsweredFor is { } mender and not FlowStepRecord.ForOlderFailures && _instances.ContainsKey(mender))
        {
            return _ids.Spelt(mender);
        }

        if (MendsTheRedOf(step, ended: true) is not { DeclaredScope: { RecoveryAround: null, ItemAround: { } item }, WorksIn: { } agent } tested || LeftOutOf(tested) is not null)
        {
            return string.Empty;
        }

        var took = Seen.TookIn.GetValueOrDefault(agent, long.MaxValue);

        foreach (var met in Work.Each(FlowOlderFailure.MetIn(tested.Output, TreeTookIn(tested)) ?? []))
        {
            if (met.Test is not null && HeldAlready(met.Report, tested) is null && MenderBefore(item, met.Report, tested) is { Folded: true } folded && Seen.FoldedIn[folded.Item] > took)
            {
                return _ids.Spelt(folded.Item.Id);
            }
        }

        return string.Empty;
    }

    /// <summary>
    /// What the last take-in of the tree <paramref name="tested"/>'s tests ran in left out of it for a conflict with the work done there, as
    /// it says it, both sides of each path shown; null where it took everything in, or none was made.
    /// </summary>
    private string? LeftOutOf(FlowInstance tested)
    {
        return tested.WorksIn is { } agent ? Seen.LeftOut.GetValueOrDefault(agent).Said : null;
    }

    /// <summary>What <c>source.leftOut</c> reads for the step of <paramref name="instance"/>, by its id.</summary>
    internal string LeftOutFor(string instance) => _instances[instance].RaisedBy is { } source ? LeftOutSaid(source) : string.Empty;

    /// <summary>
    /// What <c>source.leftOut</c> says of the tree <paramref name="tested"/>'s tests ran in: what its last take-in left out for a conflict (<see cref="LeftOutOf"/>); or, where that
    /// failed by something else, or none is declared and a failure it is red by is fixed in the main tree, that it was not brought up to date, and why. Empty otherwise.
    /// </summary>
    private string LeftOutSaid(FlowInstance tested)
    {
        if (LeftOutOf(tested) is { } left)
        {
            return left;
        }

        if (tested.WorksIn is not { } agent)
        {
            return string.Empty;
        }

        var why = Seen.TakeInFailed.GetValueOrDefault(agent).Said;

        return why is not null || Work.Each(FlowOlderFailure.MetIn(tested.Output, TreeTookIn(tested)) ?? []).Any(met => HeldAlready(met.Report, tested) is { } holder && FateOfItsFix(holder) == IssueFate.Fixed)
            ? $"all that the main tree gained since, for the worktree was not brought up to date{(why is null ? string.Empty : $": {ReportText.Clause(why)}")}"
            : string.Empty;
    }

    /// <summary>
    /// Gives <paramref name="instance"/>, which nothing of its own holds, the answer the engine has for it, where it has one
    /// (<see cref="FlowInstance.Verdict"/>): then it takes no seat and asks no agent. A step that mends a red older failures alone made
    /// ends with its work as it stood; a triage of a failure another holds already, as its repeat; one of an issue reported as part of a problem at the same place, as joined to it (<see cref="JoinedUnasked"/>).
    /// </summary>
    /// <param name="instance">A step not started.</param>
    private void AnswerWhatNeedsNoAgent(FlowInstance instance)
    {
        if (instance.Verdict is not null)
        {
            return;
        }

        if (IsTriage(instance))
        {
            instance.Verdict = RepeatedNow(instance) is { } first ? RepeatOf(instance.Issue!, first)
                : JoinedUnasked(instance) is { } problem ? JoinOf(instance.Issue!, problem)
                : null;
        }
        else if (WeighTheRed(instance) is { Asks: false } weighed
            && ResumedOf(instance) is { } worked
            && EndedDoneLastOf(worked).Output is JsonObject stood)
        {
            var answer = (JsonObject)stood.Copy()!;

            if (answer.ContainsKey("preExisting"))
            {
                // Those were reported as that work ended.
                answer["preExisting"] = new JsonArray();
            }

            instance.Verdict = answer;

            // One that goes on where its agent was asked before is that visit still, in another sitting: it counts.
            instance.AnsweredFor = SentBackIn(instance) is { State: FlowInstanceState.Done, AnsweredFor: null } ? null : weighed.MendedBy?.Id ?? FlowStepRecord.ForOlderFailures;
        }
    }

    /// <summary>
    /// The triage that holds the failure <paramref name="triage"/> was raised for already, by the engine's proof of both: one made
    /// before it, of the same failure, that stops its reporter too and may still have it fixed, or has, for the tests that showed it
    /// here - never one whose fix was done before they ran, which did not hold. Null where there is none, for one no proof is behind,
    /// and for one sent back to a visit of its own. A repeat of a repeat is of the first, so each names the one the fix is taken for.
    /// </summary>
    /// <param name="triage">A triage not ended.</param>
    private FlowInstance? RepeatedNow(FlowInstance triage)
    {
        if (triage is not { Issue: { IsProved: true } issue, RaisedBy: { } reporter, CheckedAlone: false })
        {
            return null;
        }

        // What one asked again answered before is no answer: only one that ended done names another's issue.
        return HeldAlready(issue, reporter, before: triage) is not { } held ? null
            : held.State == FlowInstanceState.Done && NamedIdOf(held) is { } id && HeldBySpelling(id) is { } first && first.MadeAt < triage.MadeAt ? first
            : held;
    }

    /// <summary>
    /// The newest triage that holds <paramref name="issue"/>, one the engine proved, and may still have it fixed, or has, for the tests
    /// that showed it to <paramref name="reporter"/>: never one whose fix was done before their tree took the main tree in, which did not
    /// hold - nor one given the answer that it repeats such a one, whose fix is that one's: for one given such an answer the triage it
    /// repeats is asked, and is what is answered. So of all who meet a failure whose fix did not hold the first has it triaged anew, and
    /// the others wait for that. Where none does, one that an agent told in words of its own, naming the same place, and that was sent to fix.
    /// Null where there is none either. Of several, one whose fix is done goes before one whose fix is still to come: the step's tree lacks
    /// only what the main tree has, and waits for no second fix of it.
    /// </summary>
    /// <param name="issue">The issue.</param>
    /// <param name="reporter">The step that meets it.</param>
    /// <param name="before">The triage to look before, itself one of it; null to look among all.</param>
    private FlowInstance? HeldAlready(FlowPreExistingReport issue, FlowInstance reporter, FlowInstance? before = null)
    {
        var met = IssuesTaken.FixesMetFor(reporter, MetInFor(issue, reporter));
        var held = _kept.HoldingIssue(issue);

        // A fix of it that is done and not in its tree, the last first: every one before the first that is in the tree is in it too.
        foreach (var last in Work.Each(_kept.FixedIssue(issue).Newest).Select(static fix => fix.RaisedBy!).TakeWhile(last => !met(last)))
        {
            if ((before is null || (ReferenceEquals(last.Step, before.Step) && last.MadeAt < before.MadeAt)) && Holds(last))
            {
                return last;
            }
        }

        foreach (var raised in Work.Each(before is null ? held.Newest : held.NewestBefore(before)))
        {
            // One whose answer is a repeat of what ended without a fix has a visit of its own as it starts (RepeatsNoMore), and holds the issue itself.
            var triage = raised.State != FlowInstanceState.Done && TextOf(raised.Verdict?["duplicates"]) is { } repeats && HeldBySpelling(repeats) is { } first && FateOfItsFix(first) != IssueFate.NotFixed ? first : raised;

            if ((before is null || ReferenceEquals(raised.Step, before.Step))
                && raised.Issue is { IsProved: true, Blocks: true }
                && !WaitIsCut(raised)
                && HoldsIssue(raised)
                && !WorkedAround(triage)
                && FateOfItsFix(triage) != IssueFate.NotFixed
                && !met(triage))
            {
                return triage;
            }
        }

        // An agent told it, in its own words, and it is being fixed for that, or was.
        FlowInstance? toCome = null;

        foreach (var told in Work.Each((Seen.Told.GetValueOrDefault(issue.Where) ?? []).AsEnumerable().Reverse()))
        {
            if ((before is null || (ReferenceEquals(told.Step, before.Step) && told.MadeAt < before.MadeAt))
                && !WaitIsCut(told)
                && HoldsIssue(told)
                && !WorkedAround(told)
                && FateOf(told) is var fate and not IssueFate.NotFixed
                && !met(told))
            {
                if (fate == IssueFate.Fixed)
                {
                    return told;
                }

                toCome ??= told;
            }
        }

        return toCome;

        static bool Holds(FlowInstance triage) => triage.Issue is { IsProved: true, Blocks: true } && !WaitIsCut(triage);
    }

    /// <summary>Where the fix of the issue <paramref name="triage"/> holds stands (<see cref="FateOf"/>): of a repeat or a join, the fix of the one it names.</summary>
    private IssueFate FateOfItsFix(FlowInstance triage) => FixSourceOf(triage).Source is { } source ? FateOf(source) : IssueFate.NotFixed;

    /// <summary>Whether <paramref name="instance"/>, given a repeat's answer, repeats nothing any more: what it was to repeat ended without a fix since.</summary>
    /// <param name="instance">A step about to start.</param>
    private bool RepeatsNoMore(FlowInstance instance)
    {
        if (!IsTriage(instance) || instance is not { Verdict: not null, CheckedIn: null } || RepeatedNow(instance) is not null || JoinedUnasked(instance) is not null)
        {
            return false;
        }

        instance.Verdict = null;
        return true;
    }

    /// <summary>
    /// Whether the engine has the answer of <paramref name="instance"/> now, a triage of what it proved or a step that mends a red, which it had not as the step became
    /// ready: an agent's own issue at the same place was sent to fix while this one waited for its seat.
    /// </summary>
    /// <param name="instance">A step about to start.</param>
    private bool IsAnsweredSince(FlowInstance instance)
    {
        if (instance.Verdict is not null)
        {
            return false;
        }

        AnswerWhatNeedsNoAgent(instance);
        return instance.Verdict is not null;
    }

    /// <summary>The answer of a triage of <paramref name="issue"/> that is a repeat of the one <paramref name="first"/> holds: it says no solution, for that one's is built.</summary>
    private static JsonObject RepeatOf(FlowPreExistingReport issue, FlowInstance first) => new()
    {
        ["course"] = "duplicate",
        ["title"] = issue.Title,
        ["description"] = issue.Description,
        ["where"] = new JsonArray(issue.Where),
        ["proof"] = new JsonObject { ["shows"] = issue.Evidence },
        ["blocks"] = true,
        ["critical"] = false,
        ["why"] = first.Issue is { IsProved: false }
            ? $"The issue '{first.Spelling}' holds was told at the same place, and is fixed already or being fixed: the tests, run again after that fix, say whether this failure was that issue."
            : $"The engine's own runs met the failure '{first.Spelling}' holds: its fix serves this work item too.",
        ["duplicates"] = first.Spelling,
        ["joins"] = string.Empty,
    };

    /// <summary>
    /// Whose fix a step stopped by the issue <paramref name="triage"/> holds waits for, where that is another's: the step that met it
    /// first, with its triage. Null for its own, and for an issue no proof of the engine's is behind.
    /// </summary>
    private string? FixedByWhom(FlowInstance triage)
        => triage.Issue is { IsProved: true } && FixSourceOf(triage).Source is { RaisedBy: { } reporter } source && !ReferenceEquals(source, triage)
            ? $"'{reporter.Spelling}' met first ({source.Spelling})"
            : null;
}
