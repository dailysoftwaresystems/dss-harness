using DssHarness.Core.FileSystem;
using DssHarness.Core.Output;

namespace DssHarness.Core.Orchestration;

/// <summary>
/// The files one agent kept that delete-orchestrator deletes only with --delete-evidence, by what they are - and that
/// delete-agent never takes away with an agent's folder no record names (<see cref="AgentEntry.Unrecorded"/>). The one count of them.
/// </summary>
/// <param name="Name">The agent.</param>
/// <param name="Evidence">Its kept evidence's files.</param>
/// <param name="Transcripts">Its kept Claude transcripts' files.</param>
/// <param name="Steps">The files of the steps that ran as it.</param>
/// <param name="Sessions">The files of its conversations with an API client.</param>
internal sealed record AgentKept(string Name, int Evidence, int Transcripts, int Steps, int Sessions)
{
    /// <summary>Whether any is kept.</summary>
    public bool Any => Evidence + Transcripts + Steps + Sessions > 0;

    /// <summary>What the agent at <paramref name="place"/> kept.</summary>
    /// <param name="fileSystem">Lists the files.</param>
    /// <param name="orchestrator">Its orchestrator, which keeps its transcripts.</param>
    /// <param name="place">The agent's place.</param>
    public static AgentKept Of(IFileSystem fileSystem, OrchestratorLayout orchestrator, AgentPlace place)
        => new(
            place.Name,
            Files(fileSystem, place.EvidenceDirectory),
            Files(fileSystem, orchestrator.TranscriptsDirectory(place.Name)),
            StepFiles(fileSystem, place.StepsDirectory),
            Files(fileSystem, place.SessionsDirectory));

    /// <summary>How many files <paramref name="directory"/> holds, at any depth; none where it is not there.</summary>
    /// <param name="fileSystem">Lists the files.</param>
    /// <param name="directory">The directory.</param>
    public static int Files(IFileSystem fileSystem, string directory)
        => fileSystem.IsDirectoryOrUnlooked(directory) ? fileSystem.EnumerateFiles(directory, recursive: true).Count() : 0;

    /// <summary>
    /// The files a run keeps of the steps kept at <paramref name="root"/> (<see cref="OrchestratorLayout.StepRoots"/>), which
    /// <c>--delete-evidence</c> guards: every file under it but those in each step's
    /// <see cref="OrchestratorLayout.ChildrenDirectory"/> - the records of the sessions and groups its children lead, which
    /// the sweep reads, ends and removes, never a step's evidence - so a run whose steps hold only those keeps none; those
    /// the sweep would leave as they are are asked apart (<see cref="ChildSessions.Leaving"/>).
    /// </summary>
    /// <param name="fileSystem">Lists the files.</param>
    /// <param name="root">A place the run keeps steps in.</param>
    public static int StepFiles(IFileSystem fileSystem, string root)
        => Files(fileSystem, root) - OrchestratorLayout.StepDirectoriesIn(fileSystem, root).Sum(step => Files(fileSystem, OrchestratorLayout.ChildrenDirectory(step)));

    /// <summary>
    /// What <paramref name="agents"/> kept, counted together: evidence and transcripts always named, steps and sessions only
    /// where there are any, so one whose agents kept none of those says what it always said.
    /// </summary>
    /// <param name="agents">The agents that kept any.</param>
    public static string Said(IReadOnlyList<AgentKept> agents)
    {
        var steps = agents.Sum(agent => agent.Steps);
        var sessions = agents.Sum(agent => agent.Sessions);

        return ReportText.Listed(
            [
                ReportText.Counted(agents.Sum(agent => agent.Evidence), "evidence file"),
                ReportText.Counted(agents.Sum(agent => agent.Transcripts), "transcript file"),
                .. steps == 0 ? [] : new[] { ReportText.Counted(steps, "step file") },
                .. sessions == 0 ? [] : new[] { ReportText.Counted(sessions, "session file") },
            ],
            "and");
    }
}
