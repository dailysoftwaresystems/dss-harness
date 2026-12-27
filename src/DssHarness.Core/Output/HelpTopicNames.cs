namespace DssHarness.Core.Output;

/// <summary>
/// The names the tool's reference topics are asked for by - <c>help &lt;topic&gt;</c> - in the order its overview lists them:
/// the one list of them, which the help gives each its text by (its topics held to it as the help starts) and which
/// whatever offers a topic below the help reads - <c>harness_read</c>'s <c>help</c> verb its topic's choices, an answer
/// naming the topic that says more - so nothing below the help reaches into it for a name.
/// </summary>
public static class HelpTopicNames
{
    /// <summary>The topic <c>exit-codes</c>.</summary>
    public const string ExitCodes = "exit-codes";

    /// <summary>The topic <c>config</c>.</summary>
    public const string Config = "config";

    /// <summary>The topic <c>legs</c>.</summary>
    public const string Legs = "legs";

    /// <summary>The topic <c>space</c>.</summary>
    public const string Space = "space";

    /// <summary>The topic <c>admission</c>.</summary>
    public const string Admission = "admission";

    /// <summary>The topic <c>shards</c>.</summary>
    public const string Shards = "shards";

    /// <summary>The topic <c>affected</c>.</summary>
    public const string Affected = "affected";

    /// <summary>The topic <c>worktrees</c>.</summary>
    public const string Worktrees = "worktrees";

    /// <summary>The topic <c>orchestrators</c>.</summary>
    public const string Orchestrators = "orchestrators";

    /// <summary>The topic <c>workflows</c>.</summary>
    public const string Workflows = "workflows";

    /// <summary>The topic <c>codebase-graph</c>.</summary>
    public const string CodebaseGraph = "codebase-graph";

    /// <summary>
    /// The topic <c>codebase-graph-languages</c>, which says each language the codebase graph reads in full: what a
    /// <c>sites</c> answer names a limit by points to it, and finds each limit under its short name.
    /// </summary>
    public const string CodebaseGraphLanguages = "codebase-graph-languages";

    /// <summary>The topic <c>web-search</c>.</summary>
    public const string WebSearch = "web-search";

    /// <summary>The topic <c>agent-clients</c>.</summary>
    public const string AgentClients = "agent-clients";

    /// <summary>The topic <c>agent-tools</c>.</summary>
    public const string AgentTools = "agent-tools";

    /// <summary>The topic <c>side-tasks</c>.</summary>
    public const string SideTasks = "side-tasks";

    /// <summary>The topic <c>agent-definitions</c>.</summary>
    public const string AgentDefinitions = "agent-definitions";

    /// <summary>The topic <c>skills</c>.</summary>
    public const string Skills = "skills";

    /// <summary>The topic <c>anchors</c>.</summary>
    public const string Anchors = "anchors";

    /// <summary>The topic <c>layout</c>.</summary>
    public const string Layout = "layout";

    /// <summary>The topic <c>secrets</c>.</summary>
    public const string Secrets = "secrets";

    /// <summary>The topic <c>host-tools</c>: named so that an agent's model, which is offered these names, does not open it to learn its own tools (<see cref="AgentTools"/>).</summary>
    public const string Tools = "host-tools";

    /// <summary>The topic <c>runners</c>.</summary>
    public const string Runners = "runners";

    /// <summary>The topic <c>setups</c>.</summary>
    public const string SetUps = "setups";

    /// <summary>The topic <c>verdicts</c>.</summary>
    public const string Verdicts = "verdicts";

    /// <summary>The topic <c>mutations</c>.</summary>
    public const string Mutations = "mutations";

    /// <summary>The topic <c>ci</c>.</summary>
    public const string Ci = "ci";

    /// <summary>Every topic's name, in the order the overview lists them.</summary>
    public static IReadOnlyList<string> All { get; } =
    [
        ExitCodes,
        Config,
        Legs,
        Space,
        Admission,
        Shards,
        Affected,
        Worktrees,
        Orchestrators,
        Workflows,
        CodebaseGraph,
        CodebaseGraphLanguages,
        WebSearch,
        AgentClients,
        AgentTools,
        SideTasks,
        AgentDefinitions,
        Skills,
        Anchors,
        Layout,
        Secrets,
        Tools,
        Runners,
        SetUps,
        Verdicts,
        Mutations,
        Ci,
    ];
}
