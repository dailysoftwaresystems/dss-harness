using DssHarness.Core.Git;
using DssHarness.Core.Hosts;
using DssHarness.Core.Results;
using DssHarness.Core.Waiting;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// The steps a git of theirs was not run for, since the work of another process's launch may write there (<see cref="LaunchHold"/>):
/// that ends by itself, as that process does, so such a step does not fail and is not tried by a count of waits. It is paused on a question
/// that says whose launch it is and since when (<see cref="FlowQuestions.LaunchElsewhere"/>), which the run answers itself once that has
/// ended, and a person may answer before. The session stands for as long as one waits so: looked at every
/// <see cref="Waits.LooksAgainEvery"/>, for nothing of the run's tells it. Two runs that would wait for each other never do: the second is
/// told so and its step fails as any does (<see cref="LaunchHold.Wait"/>). The hold is no part of the run's records: a session that takes the run
/// up runs the step again, which asks anew where another launch still stands in its way.
/// <para>
/// So too a step that failed for what goes by itself and that nothing tells the run the end of - another run's lock, a log or a build directory
/// it uses, a machine with no room, a file another program holds (<see cref="EndMendedBy.ItsOwnTime"/>): its retries spent, the question of its failure stands open and
/// the run answers it <c>retry</c> itself after <see cref="FirstTry"/>, then after twice as long each time, up to <see cref="LongestTry"/>. No recovery is paid for it.
/// </para>
/// </summary>
public sealed partial class FlowCoordinator
{
    /// <summary>The open questions that wait for another process's launch, or for what goes by itself, by their ids: each with its hold or with when its step is tried again, neither for one a session before this one asked.</summary>
    private Dictionary<string, (FlowQuestion Asked, LaunchHold? Hold, DateTimeOffset? Due)>? _launchWaits;

    /// <summary>When they were last looked at; null before the session's first look.</summary>
    private DateTimeOffset? _launchesLooked;

    private Dictionary<string, (FlowQuestion Asked, LaunchHold? Hold, DateTimeOffset? Due)> LaunchWaits
        => _launchWaits ??= _openQuestions.Questions
            .Where(asked => asked.Kind == FlowQuestions.LaunchElsewhere
                || (asked is { Kind: "failure", State: "open" } && asked.Options.Contains("retry", StringComparer.Ordinal) && _answerable.GetValueOrDefault(asked.Id) is { } failed && MendedBy(failed) is EndMendedBy.ItsOwnTime))
            .ToDictionary(static asked => asked.Id, static asked => (asked, (LaunchHold?)null, (DateTimeOffset?)null), StringComparer.Ordinal);

    /// <summary>
    /// Pauses <paramref name="instance"/>, whose attempt ended with <paramref name="result"/>, where that is for another process's launch
    /// alone: whether it did. A reasoning step whose agent began is not run again for it, as for nothing else, nor is one with a red leg.
    /// </summary>
    /// <param name="instance">The step.</param>
    /// <param name="result">What its runner answered.</param>
    /// <param name="error">What it failed with; what keeps it from waiting is said after it.</param>
    private bool WaitsForALaunch(FlowInstance instance, FlowStepResult result, ref string? error)
    {
        if (result.HeldBy is not { } hold || (instance.Step.Type == "reason" && !result.NothingBegan)
            || FlowLegVerdicts.OfClass(result.Legs, FlowLegClass.Red).Count > 0)
        {
            return false;
        }

        if (StartsNothing)
        {
            // The session that takes the run up runs it again.
            Release(instance);
            End(instance, FlowInstanceState.Stopped, result.Exit, error);
            return true;
        }

        string? round;

        try
        {
            round = hold.Wait();
        }
        catch (HarnessException unwritten) when (KnownCauses.Answerable(unwritten))
        {
            round = unwritten.Message;
        }

        if (round is not null)
        {
            error = KnownCauses.Then(error ?? $"'{instance.Spelling}' was refused", $"it does not wait for that: {round}");
            return false;
        }

        var waits = LaunchWaits;
        Release(instance);
        _ = Ask(
            instance,
            FlowQuestions.LaunchElsewhere,
            $"'{instance.Spelling}' waits for {hold.Said}: {error ?? "its git was refused"}. The run goes on by itself once that has ended.",
            FlowQuestions.OptionsOf(FlowQuestions.LaunchElsewhere, instance.Step),
            made: asked => waits[asked.Id] = (asked, hold, null));

        return true;
    }

    /// <summary>How long the run waits before it first tries a step again that failed, its retries spent, for what goes by itself.</summary>
    internal static readonly TimeSpan FirstTry = TimeSpan.FromMinutes(2);

    /// <summary>The longest it waits between two such tries: each may run a whole build, and what stood in the way may have gone at any moment.</summary>
    internal static readonly TimeSpan LongestTry = TimeSpan.FromMinutes(15);

    /// <summary>How long each step waited last before such a try, by its declaration in its scope; forgotten once it ends done.</summary>
    private readonly Dictionary<(string Scope, FlowScope.Placed Step), TimeSpan> _triedAfter = [];

    private (string Scope, FlowScope.Placed Step) TriedAs(FlowInstance instance) => ((instance.DeclaredScope ?? _top).Id, instance.Place);

    /// <summary>
    /// Who can mend what <paramref name="failed"/> failed for (<see cref="EndMends"/>); of a group, what the member failed for that failed it. What an
    /// agent's own work ended in is the code's, as its answer that does not read back is, save where a mark says otherwise; and so is a step a person
    /// answered <c>fail</c>: they were asked already, and its policy goes on. What would pay an agent's work again is never waited for - a reasoning step whose agent began, and a
    /// group that holds one, which runs again whole: a person says whether it is done.
    /// </summary>
    /// <param name="failed">The step that failed.</param>
    private EndMendedBy MendedBy(FlowInstance failed)
    {
        var ended = failed;

        while (ended is { Step.IsGroup: true, Failing: { } failing } && ended.TookFailuresOf.FirstOrDefault(member => ReferenceEquals(member.Place, failing.Member)) is { } member)
        {
            Core.Work.Step();
            ended = member;
        }

        var by = ended.EndedByQuestion is not null || (ended.Step.Type == "reason" && ended.Cause is OutcomeCause.None) ? EndMendedBy.Code
            : EndMends.Of(ended.Exit ?? HarnessExit.InternalError, ended.Cause) ?? EndMendedBy.Code;

        return by is EndMendedBy.ItsOwnTime && (failed.Step.IsGroup ? StepsUnder(failed) : [failed]).Any(WasPaidFor) ? EndMendedBy.Person : by;
    }

    /// <summary>Whether an agent of <paramref name="step"/>'s attempt began, so that another attempt of it is paid for again: seen as it began, or held by its records.</summary>
    /// <param name="step">A step that ran.</param>
    private static bool WasPaidFor(FlowInstance step)
        => step.Step.Type == "reason" && (step.Launch is { Began: true } || NewestConversationOf(step) is not null);

    /// <summary>
    /// Asks a person what becomes of the failure of <paramref name="instance"/>. One no change of the code mends says so, with what the person can do;
    /// and where it goes by itself the run tries again beside the open question.
    /// </summary>
    /// <param name="instance">The step that failed.</param>
    private void AskOfTheFailure(FlowInstance instance)
    {
        var options = FlowQuestions.OptionsOf("failure", instance.Step);
        var circle = FailedForACircle(instance);
        var by = circle ? EndMendedBy.Code : MendedBy(instance);
        var after = by is EndMendedBy.ItsOwnTime ? _triedAfter.TryGetValue(TriedAs(instance), out var last) ? Shorter(last * 2, LongestTry) : FirstTry : (TimeSpan?)null;
        var waits = LaunchWaits;
        var due = _clock.GetUtcNow() + after;

        if (after is { } wait)
        {
            _triedAfter[TriedAs(instance)] = wait;
        }

        _ = Ask(
            instance,
            "failure",
            $"'{instance.Spelling}' failed ({instance.Exit}): {instance.Error ?? "its work ended failed"}{(instance.Error?.Contains('\n', StringComparison.Ordinal) == true ? "\n" : ". ")}{WhatMends()}What does the run do?",
            circle ? [.. options.Select(option => option == "retry" ? FlowQuestions.GoOn : option)] : options,
            made: due is null ? null : asked => waits[asked.Id] = (asked, null, due));

        static TimeSpan Shorter(TimeSpan one, TimeSpan other) => one < other ? one : other;

        string WhatMends() => by switch
        {
            _ when instance.Cause == OutcomeCause.Configuration => string.Empty,
            EndMendedBy.ItsOwnTime => $"No change of the code mends that, and it goes by itself: the run tries the step again in {after!.Value.TotalMinutes.ToString("0", System.Globalization.CultureInfo.InvariantCulture)} minutes, as often as it takes, and an answer before then is taken at once. ",
            EndMendedBy.Person when instance.Exit == HarnessExit.InternalError => $"That is a defect of {ToolPackage.Command}, and no fault of the code: send the step's record, the directory of '{instance.Id}' among the run's steps, with it. ",
            EndMendedBy.Person => "No change of the code mends that, so no agent was set to it: put right what it names, then answer retry. ",
            _ => string.Empty,
        };
    }

    /// <summary>Whether a step waits for another process's launch, or for what goes by itself, so the session stands though nothing of it runs: never one whose question is answered, which the next look forgets.</summary>
    private bool AnyWaitsForALaunch() => !_hardStop && !_pausing && !EndsHere && LaunchWaits.Values.Any(static wait => wait.Asked.State == "open");

    /// <summary>Has each step whose launch has ended run again, and forgets those a person answered; looked at no more often than <see cref="Waits.LooksAgainEvery"/>, however often the loop goes round.</summary>
    /// <returns>Whether any step goes on: what the answers changed is to be drawn then, before the run is asked whether anything of it is left, for a group runs again as a visit the schedule draws.</returns>
    private bool GoOnWhereTheLaunchEnded()
    {
        if (LaunchWaits.Count == 0 || _hardStop || _pausing || EndsHere
            || (_launchesLooked is { } looked && _clock.GetUtcNow() - looked is var since && since >= TimeSpan.Zero && since < Waits.LooksAgainEvery))
        {
            return false;
        }

        _launchesLooked = _clock.GetUtcNow();

        var goesOn = false;

        foreach (var (id, (asked, hold, due)) in Work.Each(LaunchWaits.ToList()))
        {
            if (asked.State == "open" && (hold is { Lives: true } || due > _launchesLooked))
            {
                continue;
            }

            _ = LaunchWaits.Remove(id);
            WaitsNoMore(hold);

            if (asked.State == "open")
            {
                TakeAnswer(asked, "retry", null, FlowQuestions.ByTheRun, where: null, through: null);
                goesOn = true;
            }
        }

        return goesOn;
    }

    /// <summary>Takes back what says that this process waits for what <paramref name="hold"/> names; one that cannot be is written over by the next record.</summary>
    private static void WaitsNoMore(LaunchHold? hold)
    {
        try
        {
            hold?.WaitsNoMore();
        }
        catch (HarnessException unwritten) when (KnownCauses.Answerable(unwritten))
        {
            // It stands no longer than this process does, and says no more than that this one waited for the other.
        }
    }

    /// <summary>Lets go of every wait as the session ends: another run waits for this process no longer than it runs.</summary>
    private void LetGoOfTheLaunches()
    {
        foreach (var (_, hold, _) in LaunchWaits.Values)
        {
            WaitsNoMore(hold);
        }

        _launchWaits = null;
    }
}
