using DssHarness.Core.Results;
using DssHarness.Core.Walks;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// A run's state beside the definition its run froze as it began, each step's record held to that definition
/// (<see cref="FlowStepRecord.PlaceProblem"/>): the one form in which a reader that holds the two takes them - a resume, the
/// gates an amendment passes, a status's facts and what may still come of the run, the facts an advisor is given, the
/// report's critical path. This type alone makes one, so no reader guesses which step a record is of, or leaves one out for
/// naming none; and none is made of a run whose records hold one in a shape only a release older than 0.7.0 wrote, which
/// every such reader refuses alike (<see cref="RefuseWhatOnlyOlderReleasesWrote"/>).
/// </summary>
public sealed class FlowPlaced
{
    private FlowPlaced(FlowFile flow, WorkflowDefinition definition, FlowScope.Tree tree, OrchestratorLayout layout)
    {
        Layout = layout;
        Flow = flow;
        Definition = definition;
        Tree = tree;
    }

    /// <summary>The run's own places, by which its files are named.</summary>
    public OrchestratorLayout Layout { get; }

    /// <summary>The run's state whole.</summary>
    public FlowFile Flow { get; }

    /// <summary>The definition the run froze as it began.</summary>
    public WorkflowDefinition Definition { get; }

    /// <summary>The definition's placed steps, which every record of <see cref="Flow"/> names one of.</summary>
    public FlowScope.Tree Tree { get; }

    /// <summary>The run's state held to its definition, for a reader with nothing to do where the two do not agree.</summary>
    /// <param name="flow">The run's state whole.</param>
    /// <param name="definition">The run's frozen definition.</param>
    /// <param name="layout">The run, whose file the refusal names (<see cref="FlowState.StepsIn"/>).</param>
    /// <exception cref="HarnessException">
    /// A record names a step the definition does not hold, or holds under another name; or a record is in a shape only a
    /// release older than 0.7.0 wrote (<see cref="RefuseWhatOnlyOlderReleasesWrote"/>) (<see cref="HarnessExit.Refused"/>).
    /// </exception>
    public static FlowPlaced Of(FlowFile flow, WorkflowDefinition definition, OrchestratorLayout layout)
    {
        var (placed, why) = OrWhy(flow, definition, layout);

        return placed ?? throw FlowStepRecord.Misplaced(why!);
    }

    /// <summary>
    /// The run's state held to its definition, or which record of it names no step of the definition, for a reader that says
    /// so and goes on with the rest. A record in a shape only a release older than 0.7.0 wrote is refused all the same, as
    /// every reader of the two refuses it (<see cref="RefuseWhatOnlyOlderReleasesWrote"/>).
    /// </summary>
    /// <param name="flow">The run's state whole.</param>
    /// <param name="definition">The run's frozen definition.</param>
    /// <param name="layout">The run, whose file the words name.</param>
    /// <returns>The two held together, or, where they do not agree, the file, the record and what it names.</returns>
    /// <exception cref="HarnessException">A record is in a shape only a release older than 0.7.0 wrote (<see cref="HarnessExit.Refused"/>).</exception>
    public static (FlowPlaced? Placed, string? Why) OrWhy(FlowFile flow, WorkflowDefinition definition, OrchestratorLayout layout)
    {
        ArgumentNullException.ThrowIfNull(flow);
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(layout);

        var tree = FlowScope.Of(definition);

        RefuseWhatOnlyOlderReleasesWrote(flow.Steps, tree, layout.Name, flow.Definition, instance => FlowInstanceTree.Of(flow).Said(instance));

        foreach (var step in Work.Each(flow.Steps))
        {
            if (step.PlaceProblem(tree) is { } why)
            {
                return (null, FlowStepRecord.MisplacedIn(FlowState.StepsIn(layout, flow), FlowInstanceTree.Of(flow).Said(step.Instance), why));
            }
        }

        return (new FlowPlaced(flow, definition, tree, layout), null);
    }

    /// <summary>
    /// Refuses a run one of whose records, <paramref name="steps"/>, is in a shape only a release older than 0.7.0 wrote
    /// (<see cref="FlowStepRecord.OnlyOlderReleasesWrote"/>), naming the run and the record, before anything is written: this
    /// build reads no such record by a path of its own, and never guesses at what such a release left out - not to take the
    /// run up (<see cref="FlowResume.Load"/>), nor to weigh an amendment, tell a status, give an advisor its facts or report
    /// on it (<see cref="Of"/>, <see cref="OrWhy"/>). The one owner of that refusal and its words. A record that names no step
    /// of the definition is left to the refusal of that (<see cref="FlowStepRecord.PlaceProblem"/>). The take-up, which holds
    /// the run's questions beside its redirects, hands both, so a redirect owed beside the question its step asked for it
    /// unnamed (<see cref="FlowRedirectRecord.AskedUnnamed"/>), or naming a question withdrawn
    /// (<see cref="FlowRedirectRecord.AskedWithdrawn"/>), is refused too: no other reader waits on a redirect's question. So
    /// is a triage or a group whose record says not where in the run's order what the take-up alone reads of it stands.
    /// </summary>
    /// <param name="steps">The run's records.</param>
    /// <param name="tree">The run's definition's placed steps.</param>
    /// <param name="run">The run's name.</param>
    /// <param name="workflow">The workflow the run runs, as its records name it.</param>
    /// <param name="said">An instance's id as a person reads it; asked of the one record refused alone.</param>
    /// <param name="redirects">The redirects the run owes, with <paramref name="questions"/>; null for a reader that holds no questions.</param>
    /// <param name="questions">The run's questions, as the take-up holds them; null for a reader that holds none.</param>
    /// <param name="ids">The run's instances, for the take-up alone; null for every other reader.</param>
    /// <exception cref="HarnessException">A record is in such a shape (<see cref="HarnessExit.Refused"/>).</exception>
    internal static void RefuseWhatOnlyOlderReleasesWrote(
        IReadOnlyList<FlowStepRecord> steps,
        FlowScope.Tree tree,
        string run,
        string workflow,
        Func<string, string> said,
        IReadOnlyList<FlowRedirectRecord>? redirects = null,
        IReadOnlyList<FlowQuestionEntry>? questions = null,
        FlowInstanceTree? ids = null)
    {
        var asked = redirects is not null && questions is not null ? FlowRedirectRecord.AskedUnnamed(redirects, questions, steps) : null;
        var withdrawn = redirects is not null && questions is not null ? FlowRedirectRecord.AskedWithdrawn(redirects, questions) : null;

        // The instances that hold one of the run's records, for the take-up.
        var holding = ids is null ? null : Work.Each(steps).Select(step => ids.LinkOf(step.Instance).Parent).OfType<string>().ToHashSet(StringComparer.Ordinal);

        foreach (var step in Work.Each(steps))
        {
            if (step.OnlyOlderReleasesWrote(tree.PlaceOf(step), asked?.GetValueOrDefault(step.Instance), withdrawn?.GetValueOrDefault(step.Instance), takingUp: holding is not null, holdsSteps: holding?.Contains(step.Instance) == true) is { } what)
            {
                throw OnlyOlder(run, workflow, $"'{said(step.Instance)}', {what},");
            }
        }
    }

    /// <summary>The refusal of a run whose records hold what only a release older than 0.7.2 wrote (<see cref="RefuseWhatOnlyOlderReleasesWrote"/>, <see cref="FlowInputs.OnlyOlderReleasesWrote"/>): its one wording.</summary>
    /// <param name="run">The run's name.</param>
    /// <param name="workflow">The workflow the run runs, as its records name it.</param>
    /// <param name="what">What of its records such a release wrote, as the sentence's subject.</param>
    internal static HarnessException OnlyOlder(string run, string workflow, string what)
        => new(
            HarnessExit.Refused,
            $"run '{run}' cannot be read: {what} was written by a release older than 0.7.2, and this build reads no record in a shape only such a release wrote; "
                + $"{FlowService.RunCommand} {workflow} starts a new run of it. Nothing of run '{run}' was changed.");

    /// <summary>The declared step <paramref name="record"/> is an instance of: every record of <see cref="Flow"/> names one.</summary>
    /// <param name="record">A record of <see cref="Flow"/>.</param>
    public FlowScope.Placed PlaceOf(FlowStepRecord record)
        => Tree.PlaceOf(record) ?? throw new ArgumentException($"'{record.Instance}' names no step of the run's definition, and no record of its state does that", nameof(record));
}
