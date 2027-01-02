namespace DssHarness.Core.Agents.Policy;

/// <summary>Where a rule that refused an action comes from, as its denial is said.</summary>
public enum AgentPolicySource
{
    /// <summary>A rule this tool itself holds, no configuration's and no agent's: no agent while it runs elevated, the
    /// credential slots, an agent's writable roots.</summary>
    Builtin,

    /// <summary><c>agentPolicy.restrictions</c> in config.json.</summary>
    Config,

    /// <summary>An agent's own list: a definition's <c>restrictions</c> or a step's.</summary>
    Agent,

    /// <summary>A refusal Claude Code itself made, not this tool: read later, by the client.</summary>
    ClaudeCode,
}

/// <summary>
/// What <see cref="AgentPolicy"/> answers of one action an agent asked for: allow, with the input as
/// asked, or deny, with the rule that refused it and the reason, which the model reads.
/// </summary>
/// <remarks>
/// <para>
/// There is no third answer, and no answer but deny where the evaluator cannot decide: a call the
/// engine cannot decide never runs, so the client that waits for this answer - Claude Code's host
/// ask, the tool runtime before a tool runs - holds every action behind it.
/// </para>
/// <para>
/// The two kinds are the only ones: no constructor but a private one makes an answer, and the copy a
/// record's <c>with</c> makes - which C# keeps open to a record derived anywhere - refuses to make one
/// of any other kind. Every reader asks what an answer allows the one way, <see cref="Refusal"/> or
/// <c>is Allowed</c>, so an answer of any other kind would still refuse.
/// </para>
/// </remarks>
public abstract record AgentPolicyAnswer
{
    private AgentPolicyAnswer()
    {
    }

    /// <summary>The copy a <c>with</c> makes of <paramref name="original"/>: of an allowed or a denied answer alone.</summary>
    /// <param name="original">The answer copied.</param>
    /// <exception cref="InvalidOperationException">The copy is of a kind of answer this tool does not have.</exception>
    protected AgentPolicyAnswer(AgentPolicyAnswer original)
    {
        ArgumentNullException.ThrowIfNull(original);

        if (this is not (Allowed or Denied))
        {
            throw new InvalidOperationException($"'{GetType().Name}' is no answer of the policy's: an answer allows or denies, and there is no third");
        }
    }

    /// <summary>
    /// The denial a reader of this answer acts on: none where it is <see cref="Allowed"/>, the answer itself where it is
    /// <see cref="Denied"/>, and an undecided one for any other kind - so a reader that asks this, as every reader does,
    /// refuses whatever is not allowed. A method, not a property, so a record's printing of its members never prints it.
    /// </summary>
    public Denied? Refusal() => this switch
    {
        Allowed => null,
        Denied denied => denied,
        _ => new Denied(
            AgentPolicy.UndecidedRule,
            AgentPolicySource.Builtin,
            $"this tool answered '{GetType().Name}', which neither allows nor denies: it denies what it cannot read"),
    };

    /// <summary>The action runs, with the input as asked.</summary>
    public sealed record Allowed : AgentPolicyAnswer;

    /// <summary>The action does not run, refused by <see cref="Rule"/> of <see cref="Source"/>, for <see cref="Reason"/>.</summary>
    /// <param name="Rule">The rule as it is written: a restriction's whole string, or a built-in's own name.</param>
    /// <param name="Source">Where <paramref name="Rule"/> comes from.</param>
    /// <param name="Reason">The sentence the model reads: what was refused, and by what.</param>
    public sealed record Denied(string Rule, AgentPolicySource Source, string Reason) : AgentPolicyAnswer;

    /// <summary>The one allowed answer, shared: it carries nothing to say.</summary>
    public static readonly AgentPolicyAnswer Allow = new Allowed();
}

/// <summary>One restriction, as the policy holds it: the rule's whole string, and where it comes from.</summary>
/// <param name="Text">The rule, one string: <c>Write(.github/**)</c>, <c>Read(secrets/**)</c>, <c>Web(pastebin.com)</c>.</param>
/// <param name="Source">Where <paramref name="Text"/> is declared.</param>
public sealed record AgentRestriction(string Text, AgentPolicySource Source);

/// <summary>
/// What one agent's policy is decided against: where it works, what it may write, and the places no
/// action of any agent reaches. The engine is to hand each step's own once the agent step lands;
/// until then nothing builds one but a test.
/// </summary>
/// <param name="WorkingDirectory">
/// Where the agent's relative paths resolve: its worktree - an agent that only reads
/// has one of its own too - or its own work directory for the reporter.
/// </param>
/// <param name="ReadRoots">
/// Every root the agent reads from, its working directory among them: a <c>Read</c> rule's pattern is
/// matched against the path as it stands relative to each.
/// </param>
/// <param name="WritableRoots">
/// The roots a write may fall in, the agent's worktree and its own work directory among them: a write
/// under none of them is refused, whatever any rule says.
/// </param>
/// <param name="SlotDirectories">
/// The credential slots, as absolute directories of the main checkout: no file tool reads or writes
/// one. <c>HarnessLayout.SecretSlots</c> names them.
/// </param>
/// <param name="Hidden">
/// Every Claude Code directory on this machine - each a client of this run reads among them, and the tool's own
/// process's - and every place the user keeps credentials in on this machine, as their one owner reads them once for the
/// launch (<c>Isolation.HiddenGroundReader</c>): no file tool of an agent reads or writes one, and no isolated command
/// reads one but the files each leaves read; one of either no reader can tell refuses all
/// (<c>Isolation.HiddenGround.Refusing</c>).
/// </param>
/// <param name="Restrictions">
/// Every restriction that applies to this agent, all applied together: the configuration's, the
/// definition's and the step's. A restriction only ever refuses.
/// </param>
/// <param name="Capabilities">
/// What the agent may do: its definition's <c>capabilities</c>, less what its client cannot - the
/// web where the client has no key of its own for it. The one source both of the tools a launch
/// offers and of whether the agent has the web at all: without <c>web</c> every web request is
/// refused.
/// </param>
/// <param name="WebDomains">
/// <c>agentPolicy.webDomains</c>: the allow list the host of every page an agent reads, and of every
/// result a search gives, must stand under - a search source's own requests are held to the
/// <c>Web(...)</c> rules alone. Null where every address is allowed, the machine's own and its
/// network's among them; never empty, for an empty list would read as no list - the configuration
/// refuses one, and so does the ground.
/// </param>
/// <param name="Writes">
/// The step's <c>writes</c>, its entries read from its worktree's root (<see cref="Repository.GlobPattern.FromRoot"/>):
/// the one source that narrows, for where a step has it, a write under its worktree to the paths its entries name. Null where
/// the step narrows nothing; never empty, for an empty list would read as no narrowing - a flow
/// refuses one, and so does the ground.
/// </param>
/// <param name="ReporterRoot">
/// The one root the run's reporter may read, where this agent is one: reads outside it are denied,
/// and with it no write and no web runs at all. Null for every other agent.
/// </param>
/// <param name="WorktreeRules">
/// Whether the worktree rules are on (<c>agentPolicy.worktreeRules</c>, which the configuration
/// holds on where nothing is said).
/// </param>
/// <param name="ProtectedPaths">
/// Whether the protected paths - those Claude Code guards, and this tool's own besides - are refused on every client
/// (<c>agentPolicy.protectedPaths</c>, which the configuration holds on where nothing is said).
/// </param>
/// <param name="StateDirectories">
/// The tool's own state, as absolute paths under each tree this agent touches, from
/// <c>HarnessLayout.StatePaths</c>: written by the tool's verbs alone, never by an agent's - the
/// agent's own work directory excepted, for it is a writable root.
/// </param>
/// <param name="SideTask">
/// Whether this agent is a side-task's, outside every workflow: the main checkout is its writable root, and every limit
/// of a run's is dropped but the built-in refusals. False for every step of every run.
/// </param>
public sealed record AgentPolicyGround(
    string WorkingDirectory,
    IReadOnlyList<string> ReadRoots,
    IReadOnlyList<string> WritableRoots,
    IReadOnlyList<string> SlotDirectories,
    Isolation.HiddenGround Hidden,
    IReadOnlyList<AgentRestriction> Restrictions,
    IReadOnlyList<AgentCapability> Capabilities,
    IReadOnlyList<string>? WebDomains,
    IReadOnlyList<string>? Writes,
    string? ReporterRoot,
    bool WorktreeRules,
    bool ProtectedPaths,
    IReadOnlyList<string> StateDirectories,
    bool SideTask = false)
{
    /// <summary>
    /// The name of the run whose owner is live over the tree a side-task works on, asked where a file tool of its agent's
    /// wrote the configuration the run's steps read (<see cref="Runtime.AfterWrites.ConfigurationNotice"/>) - or null where
    /// none is; null on every step's ground, whose agent does not work beside a run over the main tree. Asked at each
    /// write, so a run that starts while the chat is open is told of from its first step and one that ends no more.
    /// </summary>
    public Func<string?>? LiveRun { get; init; }

    /// <inheritdoc cref="AgentPolicyGround" path="/param[@name='WebDomains']"/>
    public IReadOnlyList<string>? WebDomains { get; init => field = Listed(value, nameof(WebDomains)); } = Listed(WebDomains, nameof(WebDomains));

    /// <inheritdoc cref="AgentPolicyGround" path="/param[@name='Writes']"/>
    public IReadOnlyList<string>? Writes { get; init => field = Listed(value, nameof(Writes)); } = Listed(Writes, nameof(Writes));

    /// <summary>
    /// Whether the agent, which only reads, may run the repository's tests in a tree aside from every one that is folded: <c>measure</c> and
    /// <c>list_tests</c> are given to it without <c>run</c>, and nothing else that capability gives. An advisor's alone.
    /// </summary>
    public bool TestsAside { get; init; }

    /// <summary>
    /// Every tree the agent touches - its worktree and the main checkout it was made from, or the main checkout alone -
    /// whose git's own files no write of an agent's reaches, whatever any switch says, wherever the agent's own roots stand:
    /// a worktree's own <c>.git</c> is a file, and the hooks every worktree runs are the main checkout's. Null where they
    /// are the agent's roots alone.
    /// </summary>
    public IReadOnlyList<string>? Trees { get; init; }

    /// <summary>
    /// Directories the agent reads places beneath and is given no root of, which a <c>Read</c> rule's pattern is matched relative to
    /// besides: a rule written of the main checkout refuses what stands there though the agent reads the run's records in it alone.
    /// </summary>
    public IReadOnlyList<string> RuleRoots { get; init; } = [];

    /// <summary>
    /// The directories of the submodules of the agent's worktree, whole: read and built with, and written by no file tool, as each
    /// is a repository of its own that no fold takes a change of. None of an agent that only reads, and none of <see cref="MendedSubmodules"/>.
    /// </summary>
    public IReadOnlyList<string> Submodules { get; init; } = [];

    /// <summary>
    /// The directories of the submodules, whole, whose files the agent's work changes, as its plan named them: written as the worktree is, within the
    /// step's <c>writes</c>, for a fold takes a change there. One of <see cref="Submodules"/> inside one of these stays refused, and so the other way.
    /// </summary>
    public IReadOnlyList<string> MendedSubmodules { get; init; } = [];

    /// <summary>
    /// The person's own tree the agent writes, where it writes one: a side-task's main checkout. A directory in it that holds a
    /// <c>.git</c> of its own is written only where the person lets it. Null for an agent that works in a tree made for it.
    /// </summary>
    public AgentPersonsTree? PersonsTree { get; init; }

    /// <summary>
    /// The credential slots of the trees the agent touches beside the main checkout's (<see cref="SlotDirectories"/>), its
    /// worktree's: no file tool reads or writes one, for what an agent put there would be taken for a key. Apart from the
    /// main checkout's, which are the ones the keys are read from and an isolation hides: a worktree's hold git's own
    /// placeholders alone, and a command of the tree finds them as git left them.
    /// </summary>
    public IReadOnlyList<string> TreeSlots { get; init; } = [];

    /// <summary>
    /// The run's directory the launch works for, whose temp (<c>.orchestrators/&lt;run&gt;/temp/</c>, named by
    /// <see cref="Repository.HarnessLayout.OrchestratorTempDirectoryName"/>) keeps every temporary directory the run's
    /// launches and their children use, held for the run's life: null for a side-task's ground, which belongs to no run,
    /// and for a reporter's or an analyst's (<see cref="Orchestration.Flow.RecordsAgentRunner"/>), whose launch keeps
    /// its temporary directory in its own call's directory, the place held made while it works - never in the run's temp,
    /// which a write of the launch would make again over a run deleted.
    /// </summary>
    public string? RunDirectory { get; init; }

    /// <summary>
    /// What the step's worktree held untracked as the step's run began (<see cref="AgentStepStart"/>), where its
    /// <see cref="Writes"/> narrow what it may write there: a delete outside them takes back what the step made itself - a
    /// path of the worktree git does not track that this record does not hold - and nothing else
    /// (<see cref="AgentPolicy.Delete"/>). Null for every other ground, and for a step whose start was not recorded: the
    /// step's writes, where it has them, narrow its deletes as they narrow its writes.
    /// </summary>
    public AgentStepStart? StepStart { get; init; }

    /// <summary>
    /// The directories of the tree the step's <see cref="Writes"/> are read against: the run's start tree, the one every
    /// reader of the run's lists of paths asks (<see cref="Orchestration.Flow.FlowRunPlace.Directories"/>), asked what the
    /// step may write beneath an entry (<see cref="Repository.TreeDirectories.Writing"/>) - never the worktree, which the
    /// run's own folds rewrite. Null for a ground that names no writes; a ground that names some names it too.
    /// </summary>
    public Repository.TreeDirectories? WritesTree { get; init; }

    /// <summary>
    /// What <c>agentPolicy</c> says of the agent's children - the names a child is given back
    /// (<see cref="AgentChildSettings.Of"/>) - read by the one builder of each kind of ground, a step's
    /// (<see cref="AgentStepGround"/>) and a side-task's (<see cref="SideTasks.SideTaskPolicy"/>), and carried to the run
    /// (<see cref="AgentStepRequest.Child"/>); the defaults for a ground built by hand.
    /// </summary>
    public AgentChildSettings Child { get; init; } = AgentChildSettings.Default;

    /// <summary>Every capability, in the order a definition names them.</summary>
    public static IReadOnlyList<AgentCapability> EveryCapability { get; } = [AgentCapability.Read, AgentCapability.Write, AgentCapability.Run, AgentCapability.Web];

    /// <summary>The capabilities the run's reporter acts by, whose reads are narrowed to its one root: reading, and no other.</summary>
    public static IReadOnlyList<AgentCapability> ReporterCapabilities { get; } = [AgentCapability.Read];

    /// <summary>
    /// The capabilities the agent's tools are given by, on every client: its own, or <see cref="ReporterCapabilities"/>
    /// where it is the run's reporter. The one rule of what the reporter is given.
    /// </summary>
    public IReadOnlyList<AgentCapability> Given => ReporterRoot is null ? Capabilities : ReporterCapabilities;

    /// <summary>Whether the agent has the web at all: the capability <c>web</c> among its <see cref="Capabilities"/>.</summary>
    public bool Web => Capabilities.Contains(AgentCapability.Web);

    /// <summary>
    /// Every root of the agent's, each once as <paramref name="comparison"/> compares names: its working
    /// directory, then each root it reads, then each it writes. The one list the policy decides over,
    /// the launch's settings write their rules for, and a client hands its program.
    /// </summary>
    /// <param name="comparison">How the platform compares names.</param>
    public IReadOnlyList<string> Roots(StringComparison comparison)
        => [.. new[] { WorkingDirectory }.Concat(ReadRoots).Concat(WritableRoots).Distinct(StringComparer.FromComparison(comparison))];

    /// <summary>A list that narrows, as given: null where it narrows nothing, and refused empty, which would read as no list.</summary>
    private static IReadOnlyList<string>? Listed(IReadOnlyList<string>? list, string name)
        => list is { Count: 0 }
            ? throw new ArgumentException($"{name} is given empty, which would read as no list: null where it narrows nothing, else the entries it allows", name)
            : list;
}

/// <summary>A person's own tree an agent writes, and the checkouts in it that are the agent's to edit too.</summary>
/// <param name="Root">The tree, whole.</param>
/// <param name="Editable">
/// The directories of the submodules it records, and of each checkout the person named for the agent, from the root with
/// forward separators. Any other directory that holds a <c>.git</c> of its own - another repository, another worktree - is
/// not the tree's, and nothing below it is written.
/// </param>
public sealed record AgentPersonsTree(string Root, IReadOnlyList<string> Editable);
