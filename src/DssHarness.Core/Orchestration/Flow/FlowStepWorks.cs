using System.Globalization;
using DssHarness.Core.Agents;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>How long the steps of the repository's ended runs worked: the one record of <see cref="FlowStepWorks"/>.</summary>
/// <param name="Schema">The shape of the record (<see cref="CurrentSchema"/>).</param>
/// <param name="Steps">Each step with a model and an effort it worked at, once.</param>
public sealed record FlowStepWorksFile(int Schema, IReadOnlyList<FlowStepWorked> Steps)
{
    /// <summary>The shape written now; one of another is begun anew.</summary>
    public const int CurrentSchema = 1;

    /// <summary>What is wrong with this record; null when nothing is.</summary>
    public string? Problem()
        => Schema != CurrentSchema ? string.Create(CultureInfo.InvariantCulture, $"it is of schema {Schema}, and this build reads {CurrentSchema}")
            : Work.Each(Steps).Select(step => step.Problem()).FirstOrDefault(problem => problem is not null);
}

/// <summary>How long one declared step worked at one model and effort, in the newest runs that ended.</summary>
/// <param name="Workflow">The workflow the runs ran.</param>
/// <param name="At">Where the workflow declares the step, by the names of what holds it (<see cref="FlowStepWorks.Under"/>): the same however the steps around it are edited, and as long at any depth.</param>
/// <param name="Step">The step's own name, for a person.</param>
/// <param name="Type">The step's type.</param>
/// <param name="Model">The model it worked on; null for a step no model works.</param>
/// <param name="Effort">The effort the model was asked for; null for its own default.</param>
/// <param name="Runs">Its work in each of the newest <see cref="FlowStepWorks.Kept"/> runs, in the order the runs ended.</param>
public sealed record FlowStepWorked(string Workflow, string At, string Step, string Type, string? Model, string? Effort, IReadOnlyList<FlowRunWorked> Runs)
{
    /// <summary>What tells it from every other.</summary>
    internal (string Workflow, string At, string Type, string? Model, string? Effort) Key => (Workflow, At, Type, Model, Effort);

    /// <summary>More seconds than a run may say, so the middle of two is a length of time still.</summary>
    private static readonly double Longest = TimeSpan.MaxValue.TotalSeconds / 2;

    /// <summary>What is wrong with it; null when nothing is.</summary>
    public string? Problem()
        => !FileContentHash.Spells(At) ? $"it says of step '{Step}' no place it is declared at"
            : Runs.Any(run => !(run.Seconds >= 0 && run.Seconds < Longest)) ? $"it says step '{Step}' worked for no length of time"
            : null;
}

/// <summary>How long a step worked in one run.</summary>
/// <param name="Run">The run's name.</param>
/// <param name="StartedAt">When the run began: a name is free again once its run is deleted.</param>
/// <param name="EndedAt">When the run ended.</param>
/// <param name="Seconds">The median of what its instances' own attempts ran.</param>
public sealed record FlowRunWorked(string Run, DateTimeOffset StartedAt, DateTimeOffset EndedAt, double Seconds);

/// <summary>
/// How long each step of a workflow works, by the repository's own ended runs: kept in one record across runs as a run ends, and
/// read once as the next begins, which is given each step's median (<see cref="WorkflowStep.Took"/>) in the definition it freezes. Of steps that
/// may start together the one that takes longest then goes first (<see cref="FlowScope.Placed.Turn"/>).
/// </summary>
/// <remarks>
/// The record orders a run and decides nothing else: one that cannot be read or written is said, the workflow's own order holds, and
/// no run ends otherwise for it. A step is counted where it ended done on one model at one effort: what one failed, or began on another
/// model, took says nothing of the next.
/// </remarks>
/// <param name="fileSystem">Reads and writes the record.</param>
/// <param name="store">Holds the repository's section across runs, in which the record is changed, so two runs that end at once both count.</param>
/// <param name="warn">Says a record that could not be read or written.</param>
internal sealed class FlowStepWorks(IFileSystem fileSystem, OrchestrationStore store, Action<string> warn)
{
    /// <summary>The record's file, in the repository's orchestrators directory: a name no orchestrator has, for none begins with a dot.</summary>
    public const string FileName = ".step-work.json";

    /// <summary>How many of the newest runs a step's median is of: as many as a unit's cost in the dispatch queue is (<see cref="UnitDurations.Kept"/>).</summary>
    public const int Kept = UnitDurations.Kept;

    /// <summary>The record's file.</summary>
    /// <param name="layout">The repository.</param>
    public static string FileOf(HarnessLayout layout) => Path.Combine(layout.OrchestratorsDirectory, FileName);

    /// <summary>Where a step named <paramref name="name"/> is declared inside what stands at <paramref name="at"/>, a workflow's name for its own steps: a digest of the two, so as long however deep it nests.</summary>
    internal static string Under(string at, string name) => FileContentHash.OfText($"{at}\n{name}");

    /// <summary>
    /// <paramref name="definition"/> with the median of each step the record holds one of at the model and effort the step would begin with; as it is where the record holds none, or could not be read, which is said.
    /// </summary>
    /// <param name="layout">The repository.</param>
    /// <param name="definition">The definition a run begins with.</param>
    /// <param name="providers">The models the configuration gives; null where they do not resolve.</param>
    /// <param name="agentOf">Reads the definition of the agent a step of a workflow works as, by the workflow's name and the agent's.</param>
    public WorkflowDefinition Given(HarnessLayout layout, WorkflowDefinition definition, AgentProviders? providers, Func<string, string?, AgentDefinition?> agentOf)
    {
        if (Read(layout, "the steps of this run start in the workflow's own order") is not { } record)
        {
            return definition;
        }

        var kept = Work.Each(record.Steps).Where(step => step.Workflow == definition.Name && step.Runs.Count > 0).GroupBy(step => step.Key).ToDictionary(step => step.Key, step => step.First());

        if (kept.Count == 0)
        {
            return definition;
        }

        var tree = FlowScope.Of(definition);
        var agents = new Dictionary<(string Workflow, string Agent), AgentDefinition?>();
        var took = new Dictionary<string, double>(StringComparer.Ordinal);

        foreach (var (placed, at) in Declared(definition.Name, tree))
        {
            if (Asked(placed) is { } asked && kept.TryGetValue((definition.Name, at, placed.Step.Type!, asked.Model, asked.Effort), out var worked))
            {
                took[at] = LedgerReport.Median(worked.Runs.Select(run => TimeSpan.FromSeconds(run.Seconds))).TotalSeconds;
            }
        }

        if (took.Count == 0)
        {
            return definition;
        }

        // Every step an entry of its own, each after what it stands in, so no nesting is recursed through however deep.
        var frozen = FrozenSteps.Of(definition);
        var places = new string[frozen.Steps.Count];

        return (frozen with { Steps = [.. frozen.Steps.Select(Told)] }).Whole();

        FrozenStep Told(FrozenStep entry, int number)
        {
            Work.Step();
            var holder = entry.Parent is { } back ? places[number - back] : definition.Name;
            var at = places[number] = Under(entry.In == FrozenSteps.RecoverList ? Under(holder, FlowScope.Recovery) : holder, entry.Step.Name);
            return took.TryGetValue(at, out var seconds) ? entry with { Step = entry.Step with { Took = seconds } } : entry;
        }

        // The model and effort a step would begin with: none for a step no model works, and null where that is not known before it starts.
        (string? Model, string? Effort)? Asked(FlowScope.Placed placed)
        {
            if (placed.Step.Type != "reason")
            {
                return (null, null);
            }

            var root = ResumeChain.RootOf(tree, placed);

            return providers is not null && AgentResolution.Of(providers, root.Tier, root.Model, placed.Step.Effort, placed.Step.EffortByModel, root.Client, Agent(root)) is { Serving: var serving }
                ? (serving.Model, serving.Effort)
                : null;
        }

        AgentDefinition? Agent(WorkflowStep root)
        {
            if (root.Agent is not { } agent)
            {
                return null;
            }

            var named = (root.WorkflowOf ?? definition.Name, agent);
            return agents.TryGetValue(named, out var read) ? read : agents[named] = agentOf(named.Item1, agent);
        }
    }

    /// <summary>Keeps how long each step of <paramref name="placed"/>, a run that ended, worked: in the place of what an earlier end of the same run kept. A record that cannot be written is said, and nothing else comes of it.</summary>
    /// <param name="layout">The repository.</param>
    /// <param name="placed">The run's records, held to its definition.</param>
    /// <param name="endedAt">When it ended.</param>
    public void Record(HarnessLayout layout, FlowPlaced placed, DateTimeOffset endedAt)
    {
        var workflow = placed.Definition.Name;
        var declared = Declared(workflow, placed.Tree).ToDictionary(step => step.Placed.Index, step => step.At);
        var worked = Work.Each(placed.Flow.Steps)
            .Where(step => step is { Group: false, State: nameof(FlowInstanceState.Done), Measure.Ran: not null })
            .Select(step => (Step: step, Placed: placed.PlaceOf(step), On: WorkedOn(step.Measure!)))
            .Where(step => step.Placed.Step.Type is not null && step.On is not null && (step.Placed.Step.Type != "reason" || step.On.Value.Model is not null))
            .GroupBy(step => (Workflow: workflow, At: declared[step.Placed.Index], Type: step.Placed.Step.Type!, step.On!.Value.Model, step.On.Value.Effort))
            .ToDictionary(
                step => step.Key,
                step => (step.First().Placed.Name, Run: new FlowRunWorked(placed.Flow.Run, placed.Flow.StartedAt, endedAt, LedgerReport.Median(step.Select(one => TimeSpan.FromSeconds(one.Step.Measure!.Ran!.Value))).TotalSeconds)));

        if (worked.Count == 0)
        {
            return;
        }

        var at = declared.Values.ToHashSet(StringComparer.Ordinal);

        try
        {
            store.AcrossRuns(
                layout,
                () =>
                {
                    if (!Reads(layout, out var record, out var unread) && unread is not System.Text.Json.JsonException)
                    {
                        // Whatever it holds may be read again, so it is not written over; one that is no record of these is begun anew.
                        Unkept(unread!);
                        return 0;
                    }

                    // A step the workflow declares no more is let go, by the newest run that says so.
                    var steps = Work.Each(record?.Steps ?? []).Where(step => step.Workflow != workflow || at.Contains(step.At))
                        .Select(step => worked.Remove(step.Key, out var now) ? step with { Runs = [.. step.Runs.Where(run => run.Run != now.Run.Run || run.StartedAt != now.Run.StartedAt).Append(now.Run).OrderBy(run => run.EndedAt).TakeLast(Kept)] } : step)
                        .ToList();

                    steps.AddRange(worked.Select(step => new FlowStepWorked(step.Key.Workflow, step.Key.At, step.Value.Name, step.Key.Type, step.Key.Model, step.Key.Effort, [step.Value.Run])));
                    JsonStateFile.Write(fileSystem, FileOf(layout), new FlowStepWorksFile(FlowStepWorksFile.CurrentSchema, steps), CancellationToken.None);
                    return 0;
                },
                givenNone: GivenNone.Stands);
        }
        catch (Exception unwritten) when (KnownCauses.UnplacedOrPlace(unwritten))
        {
            Unkept(unwritten);
        }

        void Unkept(Exception why)
            => warn($"how long the steps of run '{placed.Flow.Run}' worked could not be kept in '{FileOf(layout)}', so the next run orders its steps without it: {HarnessException.CauseOf(why).TrimEnd('.')}");
    }

    /// <summary>The one model and effort <paramref name="measure"/>'s attempts all worked at, none for a step no model worked; null where they worked at several.</summary>
    private static (string? Model, string? Effort)? WorkedOn(FlowStepMeasure measure)
        => (measure.Attempts ?? []).Select(attempt => (attempt.Model, attempt.Effort)).Distinct().ToList() is [var one] ? one : null;

    /// <summary>Each step of <paramref name="tree"/>, with where the workflow named <paramref name="workflow"/> declares it (<see cref="Under"/>), each after what it stands in.</summary>
    private static IEnumerable<(FlowScope.Placed Placed, string At)> Declared(string workflow, FlowScope.Tree tree)
    {
        var places = new string[tree.All.Count];

        foreach (var placed in tree.All)
        {
            places[placed.Index] = Under(placed.Parent is { } holder ? places[holder.Index] : workflow, placed.Name);
            yield return (placed, places[placed.Index]);
        }
    }

    /// <summary>The record, null where there is none, or where it could not be read, which is said with what <paramref name="then"/> comes of it.</summary>
    private FlowStepWorksFile? Read(HarnessLayout layout, string then)
    {
        if (!Reads(layout, out var record, out var unread))
        {
            warn($"the record of how long steps worked, '{FileOf(layout)}', could not be read, so {then}: {HarnessException.CauseOf(unread!).TrimEnd('.')}");
        }

        return record;
    }

    /// <summary>Whether the record was read, or none stands; else why not.</summary>
    private bool Reads(HarnessLayout layout, out FlowStepWorksFile? record, out Exception? unread)
    {
        try
        {
            (record, unread) = MachineWideFile.ReadOnceFree<FlowStepWorksFile>(fileSystem, FileOf(layout));
        }
        catch (Exception unseen) when (KnownCauses.UnplacedOrPlace(unseen))
        {
            record = null;
            unread = unseen;
        }

        if (record?.Problem() is { } problem)
        {
            (record, unread) = (null, new System.Text.Json.JsonException(problem));
        }

        return unread is null;
    }
}
