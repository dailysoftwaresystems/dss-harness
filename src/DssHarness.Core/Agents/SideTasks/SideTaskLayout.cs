using DssHarness.Core.Orchestration;
using DssHarness.Core.Repository;

using DssHarness.Core.Execution;

namespace DssHarness.Core.Agents.SideTasks;

/// <summary>
/// Where one side-task's records are, derived from the repository's layout: a directory of its own under the
/// repository's <c>.side-tasks/</c>, its owner file beside it, as a run's is beside its own directory
/// (<see cref="OrchestratorLayout.OwnerFile"/>). The one owner of the paths a side-task's records are kept at.
/// </summary>
/// <param name="Root">The repository's <c>.side-tasks/</c> directory.</param>
/// <param name="Name">The side-task's name, which names its directory under it.</param>
public sealed record SideTaskLayout(string Root, string Name)
{
    /// <summary>The file holding the side-task's own record, in its directory: all of it but its turns, which <see cref="TurnsFileName"/> holds.</summary>
    public const string TaskFileName = "task.json";

    /// <summary>The log of the side-task's turns, in its directory: a line for each turn as it is written, the record naming how far it reads.</summary>
    public const string TurnsFileName = "turns.jsonl";

    /// <summary>The suffix of the owner file beside a side-task's directory, as a run's is beside its own.</summary>
    public const string OwnerSuffix = ".owner.json";

    /// <summary>
    /// The layout of the side-task named <paramref name="name"/> under <paramref name="layout"/>'s repository.
    /// </summary>
    /// <param name="layout">The repository's layout.</param>
    /// <param name="name">The side-task's name.</param>
    public static SideTaskLayout Of(HarnessLayout layout, string name)
    {
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        return new(layout.SideTasksDirectory, name);
    }

    /// <summary>The side-task's own directory, named by its name.</summary>
    public string Directory => System.IO.Path.Combine(Root, Name);

    /// <summary>
    /// The side-task's owner file, beside its directory: the process whose chat holds the side-task open, as a run's
    /// engine is beside the run's own directory.
    /// </summary>
    public string OwnerFile => System.IO.Path.Combine(Root, Name + OwnerSuffix);

    /// <summary>The side-task's own record: what it ran on, what it used and cost, how it stands, and how far its turns' log reads.</summary>
    public string TaskFile => System.IO.Path.Combine(Directory, TaskFileName);

    /// <summary>The log of the side-task's turns (<see cref="TurnsFileName"/>).</summary>
    public string TurnsFile => System.IO.Path.Combine(Directory, TurnsFileName);

    /// <summary>The side-task's transcript, the conversation as a person reads it: each message, each action, each denial.</summary>
    public string TranscriptFile => System.IO.Path.Combine(Directory, "transcript.md");

    /// <summary>
    /// Where a client handed a conversation stores the side-task's: under its own records, in the same
    /// <c>sessions/&lt;id&gt;/</c> shape every stored conversation is kept in, so the one writer of conversations keeps
    /// its one shape.
    /// </summary>
    public string SessionsDirectory => System.IO.Path.Combine(Directory, "sessions");

    /// <summary>
    /// The side-task's own codebase graph, under its records as a run's is under its own - seeded from the newest graph
    /// of the repository's runs, side-tasks or main checkout, then incremental, synced when the side-task opens and after each of its
    /// writes. Kept in the shape every graph is (<see cref="Orchestration.OrchestratorLayout.GraphDirectory"/>), for the
    /// one graph service reads and writes them all.
    /// </summary>
    public string GraphDirectory => AsGraph.GraphDirectory;

    /// <summary>
    /// Where the side-task keeps each commit's .harness-config its leg tools read, as a run keeps its own
    /// (<see cref="Orchestration.OrchestratorLayout.CommittedDirectory"/>): one copy for each address of it - a digest of what
    /// it holds and of the build of the tool that writes it (<see cref="Repository.CommittedHarness.AddressOf"/>) - shared by
    /// every call whose commit holds it.
    /// </summary>
    public string CommittedDirectory => AsGraph.CommittedDirectory;

    /// <summary>The side-task's layout as the graph service holds it: the one shape every graph's records take.</summary>
    public Orchestration.OrchestratorLayout AsGraph => Orchestration.OrchestratorLayout.RecordLessGraph(Name, Directory);
}
