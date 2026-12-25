using DssHarness.Core.FileSystem;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Platform;

namespace DssHarness.Tests;

/// <summary>
/// Where a run keeps one of its steps, as a row names it: each asked of the one owner of where a step is kept
/// (<see cref="OrchestratorLayout.InstanceDirectory(IFileSystem, string, string?)"/>, over
/// <see cref="OrchestratorLayout.InstancePlace"/>) on the disk the row writes - under the name this build gives the step,
/// or the dotted one an earlier release gave it where that release made it. A row names the step by its spelling, and it is
/// asked of by the id the run on the disk names it by (<see cref="SpeltRun.IdOf"/>). The product holds no other answer.
/// </summary>
internal static class StepPlaces
{
    /// <summary>The disk every row writes its runs on.</summary>
    private static readonly IFileSystem Disk = new PhysicalFileSystem(FilePermissionsFactory.Create());

    /// <summary>The directory of a step of the run that no agent owns.</summary>
    /// <param name="layout">The run.</param>
    /// <param name="instance">The step instance, by its spelling or its id.</param>
    public static string StepDirectory(this OrchestratorLayout layout, string instance) => layout.InstanceDirectory(Disk, IdOf(layout, instance, null), null);

    /// <summary>The directory of a step <paramref name="agent"/> runs, or that runs in or for its worktree.</summary>
    /// <param name="layout">The run.</param>
    /// <param name="agent">The agent's name.</param>
    /// <param name="instance">The step instance, by its spelling or its id.</param>
    public static string AgentStepDirectory(this OrchestratorLayout layout, string agent, string instance) => layout.InstanceDirectory(Disk, IdOf(layout, instance, agent), agent);

    /// <summary>The directory of a step instance: inside the agent it names, and under the run for one that names none.</summary>
    /// <param name="layout">The run.</param>
    /// <param name="instance">The step instance, by its spelling or its id.</param>
    /// <param name="agent">The agent the step names; null where it names none.</param>
    public static string InstanceDirectory(this OrchestratorLayout layout, string instance, string? agent) => layout.InstanceDirectory(Disk, IdOf(layout, instance, agent), agent);

    /// <summary>The handoff of a step instance, in its own directory.</summary>
    /// <param name="layout">The run.</param>
    /// <param name="instance">The step instance, by its spelling or its id.</param>
    /// <param name="agent">The agent the step names; null where it names none.</param>
    public static string InstanceHandoffFile(this OrchestratorLayout layout, string instance, string? agent) => layout.InstanceHandoffFile(Disk, IdOf(layout, instance, agent), agent);

    /// <summary>The record of a step of the run that no agent owns, in its own directory.</summary>
    /// <param name="layout">The run.</param>
    /// <param name="instance">The step instance, by its spelling or its id.</param>
    public static string StepRecordFile(this OrchestratorLayout layout, string instance) => Path.Combine(layout.StepDirectory(instance), OrchestratorLayout.StepRecordFileName);

    /// <summary>The handoff of a step of the run that no agent owns, in its own directory.</summary>
    /// <param name="layout">The run.</param>
    /// <param name="instance">The step instance, by its spelling or its id.</param>
    public static string StepHandoffFile(this OrchestratorLayout layout, string instance) => Path.Combine(layout.StepDirectory(instance), OrchestratorLayout.HandoffFileName);

    /// <summary>
    /// The handoff of a step <paramref name="agent"/> ran, in its own directory: what its agent said when a pause or a limit
    /// stopped it while it reasoned, or what the engine wrote where it could not answer.
    /// </summary>
    /// <param name="layout">The run.</param>
    /// <param name="agent">The agent's name.</param>
    /// <param name="instance">The step instance, by its spelling or its id.</param>
    public static string HandoffFile(this OrchestratorLayout layout, string agent, string instance) => layout.InstanceHandoffFile(Disk, IdOf(layout, instance, agent), agent);

    /// <summary>The record of a step <paramref name="agent"/> runs, in its own directory.</summary>
    /// <param name="layout">The run.</param>
    /// <param name="agent">The agent's name.</param>
    /// <param name="instance">The step instance, by its spelling or its id.</param>
    public static string AgentStepRecordFile(this OrchestratorLayout layout, string agent, string instance) => Path.Combine(layout.AgentStepDirectory(agent, instance), OrchestratorLayout.StepRecordFileName);

    /// <summary>
    /// The record of a step in the directory its run's state gives it: its agent's where the state names one, whoever made
    /// that agent, and the run's own for a step no agent runs. A step whose agent was named only as it started keeps the
    /// first record it was made with under the run too, which nothing writes again: never what this answers.
    /// </summary>
    /// <param name="layout">The run.</param>
    /// <param name="instance">The step instance, by its spelling or its id.</param>
    public static string OwnStepRecordFile(this OrchestratorLayout layout, string instance)
        => SpeltRun.StateOf(layout)!.Steps.Single(step => step.Instance == instance || step.Is(instance)).Agent is { } agent
            ? layout.AgentStepRecordFile(agent, instance)
            : layout.StepRecordFile(instance);

    /// <summary>The copy a sweep of <paramref name="instance"/> runs on, under the run's temporary directory.</summary>
    /// <param name="layout">The run.</param>
    /// <param name="instance">The sweep's instance, by its spelling or its id.</param>
    public static string SweepCopy(this OrchestratorLayout layout, string instance) => OrchestratorLayout.InstancePlace(Disk, layout.TempDirectory, SweepStepRunner.CopyPrefix, SpeltRun.IdOf(layout, instance));

    /// <summary>
    /// The id the run names <paramref name="instance"/> by: its key where the run keeps the step under it already - before
    /// its state first says so, or where that does not read - else as its state names its instances.
    /// </summary>
    private static string IdOf(OrchestratorLayout layout, string instance, string? agent)
        => instance != FlowQuestions.RunsOwn
            && FlowInstanceId.IsWellFormed(instance)
            && SpeltRun.KeyOf(instance) is var key
            && Disk.DirectoryExists(layout.InstanceDirectory(Disk, key, agent))
                ? key
                : SpeltRun.IdOf(layout, instance);
}
