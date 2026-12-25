using System.Text.Json.Nodes;
using DssHarness.Core.Json;
using DssHarness.Core.Output;

namespace DssHarness.Core.Orchestration.Flow;

/// <content>
/// What a person is told of an issue the run fixes at once, for it stops a step or is critical: the one reader of it, which
/// the notice as its fix begins, the question it takes back, the run's words of its issues and - through what is written with
/// its triage - the status, the report and every document all say.
/// </content>
public sealed partial class FlowCoordinator
{
    /// <summary>The triages that turned, each for itself or for a visit of its fix, since what is fixed at once was last said (<see cref="SayWhatIsFixedNow"/>).</summary>
    private readonly HashSet<FlowInstance> _fixedNowTurned = new(ReferenceEqualityComparer.Instance);

    /// <summary>
    /// What <paramref name="triage"/>'s issue, which its answer says stops a step or is critical, is told as: the step and the
    /// reason of the triage that says so, and the solution and the days of the one whose fix settles it - its own, or the one it
    /// repeats or joins. A critical one whose step the run went past is told as critical alone. Null for an issue that is neither.
    /// </summary>
    /// <param name="triage">A triage that answered.</param>
    private FlowBlocker? BlockerOf(FlowInstance triage)
    {
        var holds = HoldsItsReporter(triage);

        if (triage.RaisedBy is not { } reporter || !(holds || IsCritical(triage.Output)))
        {
            return null;
        }

        var (solution, days) = LongTermOf(triage, ToFixFor(triage) ?? FixSourceOf(triage).Source ?? triage);
        return new FlowBlocker(holds ? reporter.Spelling : null, TextOf(triage.Output?["why"]) ?? string.Empty, TitleOf(triage), solution, DaysOf(days));
    }

    /// <summary>
    /// Why an issue a person was asked about was fixed without their answer, for <paramref name="named"/>, a repeat or a join of
    /// it: what is kept with the question withdrawn, read long after, so it says what was found and never how the run stands.
    /// </summary>
    private string WhyItIsFixed(FlowInstance named, FlowInstance taken)
    {
        var (solution, days) = LongTermOf(named, taken);
        var why = TextOf(named.Output?["why"]) is { } said && !string.IsNullOrWhiteSpace(said) ? $": {ReportText.Sentence(said)}" : ".";

        return (Blocks(named) ? $"what it asks about was found to stop '{named.RaisedBy!.Spelling}'{why}" : $"what it asks about was found to be critical{why}")
            + " It was sent to be fixed at once"
            + (string.IsNullOrWhiteSpace(solution) ? "." : $", by its long-term solution: {ReportText.Sentence(solution)}")
            + (DaysOf(days) is { } size ? $" Estimate: {FlowDays.Said(size)}." : string.Empty);
    }

    /// <summary>
    /// The long-term solution of the issue <paramref name="taken"/> holds, and its days, as its fix for <paramref name="named"/>
    /// builds it: its own triage's, where that gave one, or the repeat's - never the text a person gave for a plan of it, nor a
    /// workaround, which only a person's answer takes.
    /// </summary>
    /// <param name="named">The triage whose issue has to be fixed.</param>
    /// <param name="taken">The triage whose fix settles it.</param>
    private static (string? Solution, JsonNode? Days) LongTermOf(FlowInstance named, FlowInstance taken)
    {
        var own = OwnSolutionOf(taken);
        var of = string.IsNullOrWhiteSpace(own) ? named : taken;
        return (string.IsNullOrWhiteSpace(own) ? TextOf(named.Output?["solution"]) is { Length: > 0 } repeats ? repeats : null : own, of.Output?["days"]);
    }

    /// <summary>The long-term solution <paramref name="triage"/> gave of its issue, or a person in its place where that is what the run builds; null where it gave none.</summary>
    private static string? OwnSolutionOf(FlowInstance triage)
        => CourseOf(triage) == "fix" && !IsWorkaround(triage)
            ? TextOf(triage.Output?["solution"])
            : TextOf(triage.Output?[Best]) ?? TextOf(triage.Output?["solution"]);

    /// <summary>
    /// What the notice says first as the fix <paramref name="source"/> sent begins: each step it holds, by every triage whose
    /// issue it settles that says so; or, where it holds none, that it is critical. Empty where it is neither.
    /// </summary>
    /// <param name="source">The triage whose issue is given to the recovery.</param>
    private string SaidAsItsFixBegins(FlowInstance source)
    {
        var said = NamingAmong(NamedAround([source]))
            .Where(naming => !ReferenceEquals(naming, source) && naming.State == FlowInstanceState.Done && ReferenceEquals(FixSourceOf(naming).Source, source))
            .Prepend(source)
            .Select(BlockerOf)
            .OfType<FlowBlocker>()
            .ToList();
        var blocks = said.Where(blocker => blocker.Step is not null).ToList();
        return string.Concat((blocks.Count > 0 ? blocks : said.Take(1)).Select(blocker => $"{blocker.Whole()} "));
    }

    /// <summary>The step <paramref name="triage"/>'s issue stopped, as the run's words of it say: by its own answer, or by the repeat it is fixed for; null where it stopped none.</summary>
    private string? BlockedBy(FlowInstance triage)
        => Blocks(triage) ? triage.RaisedBy?.Spelling
            : TextOf(triage.Output?[FixedFor]) is { } named && HeldBySpelling(named) is { } repeat && Blocks(repeat) ? repeat.RaisedBy?.Spelling
            : null;

    /// <summary>Whether <paramref name="triage"/>'s issue stops a step the run has not gone past: neither it nor a group around it was left by a redirect, nor ended for a plan update.</summary>
    private static bool HoldsItsReporter(FlowInstance triage)
        => Blocks(triage) && triage.RaisedBy is { } reporter && !LeftByARedirectAround(reporter) && !EndedForAnUpdateAround(reporter);

    /// <summary>
    /// Has the record of each triage whose issue the run fixes at once say so while that is so, and no longer: from its answer
    /// until its fix is over (<see cref="MayStillFix"/>), and, of one that stops a step, only while the run has not gone past
    /// that step - left by a redirect, itself or a group around it, or ended for a plan update. Each is judged again only where
    /// what it reads turned (<see cref="NamedAround"/>). What <see cref="FlowBlocker.Holding"/> and <see cref="FlowBlocker.Critical"/> read.
    /// </summary>
    private void SayWhatIsFixedNow()
    {
        if (_fixedNowTurned.Count == 0 || EndsHere)
        {
            return;
        }

        var turned = NamedAround(_fixedNowTurned);
        _fixedNowTurned.Clear();

        foreach (var triage in Work.Each(turned))
        {
            if (EndsHere)
            {
                break;
            }

            if (!ReferenceEquals(_instances.GetValueOrDefault(triage.Id), triage) || triage.Output is null)
            {
                continue;
            }

            var now = IsFixedNow(triage) ? BlockerOf(triage)?.ToJson() : null;

            if (!JsonWalk.Same(now, triage.Output[FlowBlocker.Member]))
            {
                triage.Output = With(triage.Output, (FlowBlocker.Member, now));
                _saidAnewAtStart |= _starting;
                WriteStepRecordOf(triage);
            }
        }
    }

    /// <summary>
    /// Has what is said of the issues <paramref name="passed"/> reported judged again: steps the run goes past - a redirect left
    /// them, or a group around them, or a plan update ends them - which turns nothing of their triages. Each step is gone past
    /// once, so this costs what is left behind.
    /// </summary>
    /// <param name="passed">The steps, at every depth.</param>
    private void GonePast(IEnumerable<FlowInstance> passed)
        => _fixedNowTurned.UnionWith(Work.Each(passed).SelectMany(step => _kept.RaisedBy(step)).Where(IsTriage));

    /// <summary>Whether <paramref name="triage"/>'s issue stops a step the run has not gone past, or is critical, and its fix is not over.</summary>
    private bool IsFixedNow(FlowInstance triage)
        => (IsCritical(triage.Output) || HoldsItsReporter(triage))
            && (triage.State == FlowInstanceState.Done || triage.WaitingQuestion is not null)
            && MayStillFix(triage);
}
