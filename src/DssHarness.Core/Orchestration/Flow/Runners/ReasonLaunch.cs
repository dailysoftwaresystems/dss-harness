using DssHarness.Core.Agents;
using DssHarness.Core.Agents.ClaudeCode;
using DssHarness.Core.Agents.Isolation;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Platform;
using DssHarness.Core.Repository;
using DssHarness.Core.Runners;
using DssHarness.Core.Secrets;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// What an agent's run is launched with beyond its model - a reason step's, the advisor's, the reporter's and a
/// side-task's alike: where a run of the engine's works, the order its model is reached by with each entry's credential,
/// the Claude Code directories and the places the user keeps credentials in, which no action of the agent's reaches, the mask its records and its answer are held to, the
/// program a client that starts one starts, and the operating system's isolation the launch runs under. The one builder of each for every launch of an agent, so a rule of where an
/// agent works or what it may not reach is written once.
/// </summary>
/// <param name="fileSystem">Makes a run's work directory and finds the tool's own Claude Code directory.</param>
/// <param name="platform">This machine, whose home holds that directory.</param>
/// <param name="keys">The slot every key and secret is read from.</param>
/// <param name="updates">Makes ready, or only finds, the Claude Code a run starts; null where nothing starts one.</param>
/// <param name="isolation">Decides the operating system's isolation each launch runs under.</param>
public sealed class ReasonLaunch(IFileSystem fileSystem, IHostPlatform platform, AgentKeyStore keys, ClaudeCodeUpdateService? updates, IAgentIsolation isolation)
{
    /// <summary>
    /// Where an agent's run works: its agent's worktree - at the path its record resolves under the worktrees root it was
    /// made under, never the record's address - which is also where it starts, so every path relative to where it starts,
    /// its tools' and those its prompts write from the repository's root, names what the repository
    /// holds. An agent that only reads has a tree of its own as every agent has, brought to the main checkout's HEAD - or to
    /// the commit its step names - as each of its steps starts, and starts there too; the workspace says it only reads
    /// (<see cref="AgentWorkspace.OnlyReads"/>),
    /// for it reads the main checkout as well. Else, for a run of no agent's - the reporter, which reads the run's records
    /// alone - or an agent whose record an older tool wrote with no tree, its own work directory. Its work directory and the
    /// run's directory either way. The work directory is made here, before any client is handed the workspace: a run that
    /// starts in it starts nowhere else, and a program is never started in a directory that is not there.
    /// </summary>
    /// <param name="record">The agent's record; null where the run works as no agent of the run's.</param>
    /// <param name="repository">The repository's layout, the main checkout's.</param>
    /// <param name="workDirectory">The run's own work directory.</param>
    /// <param name="runDirectory">The run's directory.</param>
    public AgentWorkspace Workspace(AgentRecord? record, HarnessLayout repository, string workDirectory, string runDirectory)
    {
        ArgumentNullException.ThrowIfNull(repository);
        ArgumentException.ThrowIfNullOrWhiteSpace(workDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(runDirectory);

        var worktree = record?.WorktreePath(repository);
        fileSystem.CreateDirectory(workDirectory);

        return new AgentWorkspace(worktree, workDirectory, repository.MainCheckoutRoot, [], worktree ?? workDirectory, runDirectory)
        {
            OnlyReads = record is { Reads: true },
        };
    }

    private readonly ClaudeCodeDirectories _claudeCode = new(fileSystem, platform, keys);

    /// <summary>The tool's own Claude Code directory on this machine: <c>CLAUDE_CONFIG_DIR</c> of its process where set, else <c>~/.claude</c>.</summary>
    public string ToolClaudeDirectory => _claudeCode.Own;

    /// <summary>The running order of <paramref name="resolution"/>'s entries, each with its credential read from the slot (<see cref="AgentStepOrder.Of"/>).</summary>
    /// <param name="providers">The configuration's providers and tiers, resolved.</param>
    /// <param name="resolution">The run's resolution.</param>
    /// <param name="layout">The repository, whose slot holds the keys.</param>
    /// <param name="spent">What each key spent this week, where the configuration balances them; null where it does not.</param>
    public IReadOnlyList<AgentRunEntry> Order(
        AgentProviders providers,
        AgentResolution resolution,
        HarnessLayout layout,
        IReadOnlyDictionary<(string Provider, string Key), decimal>? spent = null)
        => AgentStepOrder.Of(providers, resolution, layout, keys, ToolClaudeDirectory, spent);

    /// <summary>
    /// Every Claude Code directory the agent's ground keeps each of its actions from (<see cref="Agents.Policy.AgentStepGround"/>):
    /// every one on this machine the tool knows of, whatever client the run is on (<see cref="ClaudeCodeDirectories"/>) -
    /// each one a client of the run's order reads among them - the same the tool's own executions of its work are kept
    /// from: their credentials and their settings are this machine's, and no agent reads them.
    /// </summary>
    /// <param name="config">The configuration, whose providers name the claude-code client's setting.</param>
    /// <param name="layout">The repository, whose slot holds it.</param>
    public IReadOnlyList<string> ClaudeDirectories(Configuration.HarnessConfig config, HarnessLayout layout)
    {
        ArgumentNullException.ThrowIfNull(layout);

        return _claudeCode.Of(config, layout.MainCheckoutRoot);
    }

    /// <summary>
    /// Every place the user keeps credentials in on this machine (<see cref="UserCredentials.Of"/>), which the agent's
    /// ground keeps each of its actions from - the same the tool's own executions of its work are kept from.
    /// </summary>
    /// <param name="config">The configuration, whose <c>agentPolicy.hiddenPlaces</c> adds places.</param>
    public IReadOnlyList<HiddenPlace> CredentialPlaces(Configuration.HarnessConfig config)
        => UserCredentials.Of(config, platform.HomeDirectory, platform.Current, Environment.GetEnvironmentVariable);

    /// <summary>
    /// The mask the run's records and its answer are held to: the value of every secret the configuration appoints that
    /// the slot answers - each provider's keys, each client's token, each web-search source's key - whatever of them the
    /// run itself is given, and <paramref name="with"/>'s beside them. Null where nothing is masked. Built inside an engine
    /// session, it is held by the session's masks (<see cref="Execution.SessionMasks"/>), which the command's output logs
    /// are masked by: no record the session kept through it is left in them unmasked.
    /// </summary>
    /// <param name="layout">The repository, whose slot holds the secrets.</param>
    /// <param name="providers">The configuration's providers, clients and sources, resolved: what they appoint.</param>
    /// <param name="with">What the run masks beyond the slot's values - every form a web-search key is sent in; null where nothing.</param>
    public ActionValues? Mask(HarnessLayout layout, AgentProviders providers, ActionValues? with = null)
    {
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(providers);

        var appointed = providers.Appointed();
        var secrets = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var name in appointed.Where(key => key.Secret).Select(key => key.Name).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (keys.Value(layout, appointed, name) is { Value: { Length: > 0 } value })
            {
                secrets[name] = value;
            }
        }

        var slot = secrets.Count > 0 ? new ActionValues(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase), secrets) : null;

        var mask = (slot, with) switch
        {
            ({ } held, { } more) => held.With(more),
            ({ } held, null) => held,
            (null, var more) => more,
        };

        Execution.SessionMasks.OfSession()?.Hold(mask);
        return mask;
    }

    /// <summary>
    /// The operating system's isolation the launch over <paramref name="ground"/> runs under: where its
    /// <paramref name="order"/> starts a process of the agent's - Claude Code's (<see cref="StartsAProcess"/>) - whatever the
    /// agent is given, the mechanism and Claude Code's profile, or why there is none, which the launch says as it starts
    /// under either mode and is never refused for (<see cref="AgentIsolation.ForLaunchAsync"/>); where it starts none - an
    /// API client's, which reaches the model from the tool's own process - none needed, and nothing probed.
    /// </summary>
    /// <param name="config">The configuration, whose <c>agentPolicy.isolation</c> is the mode.</param>
    /// <param name="ground">The agent's ground.</param>
    /// <param name="layout">The repository, whose main checkout no program the mechanism is found as is inside.</param>
    /// <param name="launchDirectory">The launch's own directory, which holds its settings and records.</param>
    /// <param name="order">The order the launch runs by (<see cref="ProgramAsync"/>'s).</param>
    /// <param name="cancellationToken">Stops the probe and git.</param>
    public Task<LaunchIsolation> IsolationAsync(
        Configuration.HarnessConfig config,
        Agents.Policy.AgentPolicyGround ground,
        HarnessLayout layout,
        string launchDirectory,
        IReadOnlyList<AgentRunEntry> order,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(layout);

        return StartsAProcess(order)
            ? isolation.ForLaunchAsync(config, ground, layout.MainCheckoutRoot, launchDirectory, cancellationToken)
            : Task.FromResult(LaunchIsolation.Unneeded(AgentIsolationMode.Of(config)));
    }

    /// <summary>
    /// Whether a launch by <paramref name="order"/> starts a process of the agent's: an entry it may serve from is on the
    /// client that starts one (<c>claude-code</c>), every other client reaching the model from the tool's own process.
    /// </summary>
    /// <param name="order">The order the launch runs by.</param>
    public static bool StartsAProcess(IReadOnlyList<AgentRunEntry> order)
    {
        ArgumentNullException.ThrowIfNull(order);

        return order.Any(entry => entry.Usable && StartsTheProgram(entry));
    }

    /// <summary>Whether <paramref name="entry"/> is on the client that starts a program of its own (<c>claude-code</c>).</summary>
    private static bool StartsTheProgram(AgentRunEntry entry) => string.Equals(entry.Client, ClaudeCodeClient.ClientName, StringComparison.Ordinal);

    /// <summary>
    /// The program the run's client starts, where its order holds the client that starts one (<c>claude-code</c>): made
    /// ready - installed and brought up to date where it must be - for a step of a run and for a side-task, and only
    /// found, never changed, for the advisor and the reporter, which only read. The one owner of what a program that is
    /// not ready does to a launch, for every asker alike: it refuses the asker - with the finder's own words and code,
    /// saying what to start again in the asker's own noun - only where the entry that would serve first is on that
    /// client; where only a later entry is, each entry on it is passed over when its turn comes, the finder's words as
    /// why, and the launch goes on with the order's first entry.
    /// </summary>
    /// <param name="layout">The repository, whose slot may name the program.</param>
    /// <param name="providers">The configuration's providers and clients, resolved.</param>
    /// <param name="order">The run's order.</param>
    /// <param name="asker">What needs the program - a run's step, advisor or reporter, or a side-task - as a refusal names it.</param>
    /// <param name="change">Whether a change may run: true for a step of a run and a side-task, false for the advisor and the reporter, which only read.</param>
    /// <param name="cancellationToken">Stops the asking.</param>
    public async Task<LaunchProgram> ProgramAsync(
        HarnessLayout layout,
        AgentProviders providers,
        IReadOnlyList<AgentRunEntry> order,
        ClaudeCodeAsker asker,
        bool change,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(providers);
        ArgumentNullException.ThrowIfNull(order);
        ArgumentNullException.ThrowIfNull(asker);

        if (updates is null || !order.Any(StartsTheProgram))
        {
            return new LaunchProgram(order, null, null, null);
        }

        var client = providers.ClientOf(ClaudeCodeClient.ClientName);
        var answer = change
            ? await updates.ReadyAsync(layout, providers.Appointed(), client, asker, cancellationToken).ConfigureAwait(false)
            : await updates.FoundAsync(layout, providers.Appointed(), client, asker, cancellationToken).ConfigureAwait(false);

        if (answer.Ready)
        {
            return new LaunchProgram(order, answer.Program, answer.Version, null);
        }

        // The entry that would serve first needs the program: the launch cannot start as it is asked to.
        if (order.FirstOrDefault(entry => entry.Usable) is { } serving && StartsTheProgram(serving))
        {
            return new LaunchProgram(order, null, null, answer);
        }

        return new LaunchProgram(
            [.. order.Select(entry => entry.Usable && StartsTheProgram(entry) ? entry with { Usable = false, WhyNot = answer.Message } : entry)],
            null,
            null,
            null);
    }
}

/// <summary>
/// What a launch runs by once the program its client starts was asked for (<see cref="ReasonLaunch.ProgramAsync"/>): the
/// order - each entry on the client that starts a program passed over with the finder's own words where that program is
/// not ready and an earlier entry serves first - the program found ready with the version it answered, and the
/// finder's answer that refuses the asker where the entry that would serve first needs a program that is not ready.
/// </summary>
/// <param name="Order">The order the launch runs by.</param>
/// <param name="Program">The program the client starts, where one is ready; null where none is, or nothing here starts one.</param>
/// <param name="Version">The version that program answered; null where none is ready.</param>
/// <param name="Refusal">The finder's answer that refuses the asker - its own words, details and code; null where the launch goes on.</param>
public sealed record LaunchProgram(IReadOnlyList<AgentRunEntry> Order, string? Program, string? Version, ClaudeCodeAnswer? Refusal);
