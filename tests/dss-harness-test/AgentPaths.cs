using DssHarness.Core.Orchestration;

namespace DssHarness.Tests;

/// <summary>
/// Where a test finds one agent's own files, spelt from the layout's names with no look at the disk. The tool reaches them
/// only through the ask of the agent's place (<see cref="OrchestratorLayout.AgentPlaceAt"/>, <see cref="AgentPlace"/>),
/// which refuses a link there; a test also puts files and links at those places, and reads them after the tool refused,
/// so it spells them itself. Spelt again here rather than read from the tool, a change of where an agent's files are kept
/// turns the tests that read them red.
/// </summary>
internal static class AgentPaths
{
    /// <summary>Where <paramref name="agent"/> is kept.</summary>
    public static string AgentDirectory(this OrchestratorLayout layout, string agent) => Path.Combine(layout.AgentsDirectory, agent);

    /// <summary>The record of <paramref name="agent"/>.</summary>
    public static string AgentRecordFile(this OrchestratorLayout layout, string agent) => Path.Combine(layout.AgentDirectory(agent), OrchestratorLayout.RecordFileName);

    /// <summary>The seed of <paramref name="agent"/>.</summary>
    public static string SeedFile(this OrchestratorLayout layout, string agent) => Path.Combine(layout.AgentDirectory(agent), OrchestratorLayout.SeedFileName);

    /// <summary>Where the bytes of the files <paramref name="agent"/> shares with the main tree are kept.</summary>
    public static string SharedDirectory(this OrchestratorLayout layout, string agent) => Path.Combine(layout.AgentDirectory(agent), OrchestratorLayout.SharedDirectoryName);

    /// <summary>The kept bytes of a file <paramref name="agent"/> shares, named by <paramref name="digest"/>.</summary>
    public static string SharedFile(this OrchestratorLayout layout, string agent, string digest) => Path.Combine(layout.SharedDirectory(agent), digest);

    /// <summary>Where <paramref name="agent"/> files its anchor rows.</summary>
    public static string RowsDirectory(this OrchestratorLayout layout, string agent) => Path.Combine(layout.AgentDirectory(agent), OrchestratorLayout.RowsDirectoryName);

    /// <summary>The rows the folds of <paramref name="agent"/> applied.</summary>
    public static string AppliedRowsFile(this OrchestratorLayout layout, string agent) => Path.Combine(layout.AgentDirectory(agent), OrchestratorLayout.AppliedRowsFileName);

    public static string IssuesFile(this OrchestratorLayout layout, string agent) => Path.Combine(layout.AgentDirectory(agent), OrchestratorLayout.IssuesFileName);

    /// <summary>The closure ledger of the item of <paramref name="agent"/>.</summary>
    public static string ClosureLedgerFile(this OrchestratorLayout layout, string agent) => Path.Combine(layout.AgentDirectory(agent), OrchestratorLayout.ClosureLedgerFileName);

    /// <summary>Where the steps <paramref name="agent"/> runs are kept.</summary>
    public static string AgentStepsDirectory(this OrchestratorLayout layout, string agent) => Path.Combine(layout.AgentDirectory(agent), OrchestratorLayout.StepsDirectoryName);

    /// <summary>Where the conversations <paramref name="agent"/> holds with an API client are kept.</summary>
    public static string AgentSessionsDirectory(this OrchestratorLayout layout, string agent) => Path.Combine(layout.AgentDirectory(agent), OrchestratorLayout.SessionsDirectoryName);

    /// <summary>Where one conversation <paramref name="agent"/> holds with an API client is kept.</summary>
    public static string AgentSessionDirectory(this OrchestratorLayout layout, string agent, string id) => OrchestratorLayout.SessionDirectoryIn(layout.AgentSessionsDirectory(agent), id);

    /// <summary>Where the evidence of <paramref name="agent"/> is kept when it is deleted.</summary>
    public static string EvidenceDirectory(this OrchestratorLayout layout, string agent) => Path.Combine(layout.AgentDirectory(agent), OrchestratorLayout.EvidenceDirectoryName);

    /// <summary>One keeping of the evidence of <paramref name="agent"/>, named <paramref name="keeping"/>.</summary>
    public static string KeptEvidence(this OrchestratorLayout layout, string agent, string keeping) => Path.Combine(layout.AgentDirectory(agent), keeping.Replace('/', Path.DirectorySeparatorChar));

    /// <summary>Where <paramref name="agent"/> keeps its scratch and task files.</summary>
    public static string WorkDirectory(this OrchestratorLayout layout, string agent) => Path.Combine(layout.WorkRoot, agent);

    /// <summary>Where the plans of <paramref name="subject"/> are kept: the orchestrator's, or one of its agents'.</summary>
    public static string PlansDirectory(this OrchestratorLayout layout, string subject) => Path.Combine(layout.Directory, OrchestratorLayout.PlansDirectoryName, subject);
}
