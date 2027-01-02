using System.Globalization;
using DssHarness.Core.Agents.ClaudeCode;
using DssHarness.Core.Agents.Policy;
using DssHarness.Core.Configuration;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Secrets;
using DssHarness.Core.Web.Search;

using DssHarness.Core.Execution;

namespace DssHarness.Core.Agents.SideTasks;

/// <summary>Runs and lists the side-tasks of a repository: the two commands' use case.</summary>
public interface ISideTaskService : DssHarness.Core.Application.IUseCase
{
    /// <summary>Begins a side-task - a chat in the terminal, or one message with <c>--prompt</c> - or opens one again.</summary>
    /// <param name="call">What the command line said and how its chat is driven.</param>
    /// <param name="cancellationToken">Stops the command.</param>
    /// <returns>How the side-task ended, its records named on every exit.</returns>
    Task<CommandOutcome> RunAsync(SideTaskCall call, CancellationToken cancellationToken);

    /// <summary>Lists the repository's side-tasks, newest first.</summary>
    /// <param name="startDirectory">The directory the command was typed in.</param>
    /// <param name="json">Whether the answer is a document.</param>
    /// <param name="cancellationToken">Stops the command.</param>
    Task<CommandOutcome> ListAsync(string startDirectory, bool json, CancellationToken cancellationToken);
}

/// <summary>
/// One side-task asked of the tool: what the command line said, how its chat is driven, and the count of its interrupts.
/// A chat is driven by a front end that reads the person's lines; a one-shot names none.
/// </summary>
/// <param name="StartDirectory">The directory the command was typed in.</param>
/// <param name="Prompt">The one message of a one-shot side-task; null for a chat.</param>
/// <param name="PromptFile">A file holding the one message of a one-shot side-task, read relative to the start directory, in the place of the prompt.</param>
/// <param name="Resume">The side-task to open again; null to begin one.</param>
/// <param name="Name">The side-task's own name, where the person gives one.</param>
/// <param name="Model">The model to run on, by its code.</param>
/// <param name="Tier">The tier whose first model runs.</param>
/// <param name="Client">The client to reach the model through.</param>
/// <param name="Efforts">The effort levels asked: one level, or <c>code=level</c> entries with <c>all=level</c> for the rest.</param>
/// <param name="Json">Whether the one-shot answers with a document.</param>
/// <param name="Chat">The chat's front end; null for a one-shot.</param>
public sealed record SideTaskCall(
    string StartDirectory,
    string? Prompt = null,
    string? PromptFile = null,
    string? Resume = null,
    string? Name = null,
    string? Model = null,
    string? Tier = null,
    string? Client = null,
    IReadOnlyList<string>? Efforts = null,
    bool Json = false,
    SideTaskChat? Chat = null)
{
    /// <summary>
    /// The side-task's interrupts, whoever sends them: the terminal's (<see cref="SideTaskTerminal"/>), or a front end's
    /// own. The first cuts the agent's turn, a second ends a chat.
    /// </summary>
    public SideTaskInterrupts Interrupts { get; init; } = new();

    /// <summary>
    /// Whether the side-task is given no codebase graph - no tool, no repository map, no context pack, nothing synced -
    /// for one side-task, where the person turned it off with <c>--no-graph</c>.
    /// </summary>
    public bool NoGraph { get; init; }

    /// <summary>
    /// The checkouts in the main tree the person lets the side-task's agent edit (<c>--edit-checkout</c>), each as typed,
    /// relative to <see cref="StartDirectory"/> or whole.
    /// </summary>
    public IReadOnlyList<string> EditCheckouts { get; init; } = [];
}

/// <summary>
/// What a side-task runs on, as the service set it up from what the person asked: the model resolved, the running order
/// and the key it starts on, the Claude Code made ready where the order holds it, and the ground its agent works under.
/// Set up at the start, and again by the chat's <c>/model</c> and <c>/effort</c>.
/// </summary>
/// <param name="Resolution">The model resolved, as a step's is.</param>
/// <param name="Order">The running order the turns walk, as a step's.</param>
/// <param name="Program">The Claude Code made ready, where the order holds that client.</param>
/// <param name="ProgramVersion">Its version, where it was made ready.</param>
/// <param name="Ground">What the agent works under.</param>
/// <param name="RunsOn">What the person asked, which a <c>--resume</c> goes on with.</param>
/// <param name="Isolation">The operating system's isolation the agent's launch runs under, or why none.</param>
internal sealed record SideTaskSetUp(
    AgentResolution Resolution,
    IReadOnlyList<AgentRunEntry> Order,
    string? Program,
    string? ProgramVersion,
    AgentPolicyGround Ground,
    SideTaskRunsOn RunsOn,
    Isolation.LaunchIsolation Isolation);

/// <summary>
/// Runs and lists the side-tasks of a repository: an agent outside every workflow, a conversation between a person and one
/// agent over the main tree, with no step and no limit of a run's - every action still decided by the engine before it
/// runs and recorded, the built-in refusals kept. No second loop: each turn is an <see cref="AgentStepRequest"/> handed to
/// <see cref="IAgentRunner"/> as the engine hands it one, so the clients, the tool runtime, the stored stream, compaction
/// and the fallback are the ones every step uses.
/// </summary>
/// <param name="contextLoader">Finds the repository and its configuration.</param>
/// <param name="runner">Works each turn, whatever the client is.</param>
/// <param name="clients">The clients registered, whose kind tells the chat how it goes on between messages.</param>
/// <param name="platform">This machine.</param>
/// <param name="identity">This process, and how another's liveness is told.</param>
/// <param name="store">Reads and writes the side-tasks' owners, strictly, and guards the repository's key-spend record.</param>
/// <param name="keys">The slot the entry's keys are read from.</param>
/// <param name="webKeys">Each web-search source's key, read as a step's is.</param>
/// <param name="updates">Makes the Claude Code a side-task needs ready, where its order holds the client that starts one.</param>
/// <param name="fileSystem">The file system the side-task's records are kept on.</param>
/// <param name="output">Says what each side-task's turns and refusals say.</param>
/// <param name="git">Asks git whether the side-tasks' directory is ignored before anything is written there.</param>
/// <param name="ancestry">Tells, by the process tree, whether a process of this tool's started this one - the engine an agent's child runs under.</param>
/// <param name="isolation">Decides the operating system's isolation the side-task's agent runs under.</param>
/// <param name="graph">The one graph service every codebase graph is read and written by, the side-task's own among them.</param>
/// <param name="legTools">Builds the leg tools the side-task's agent is given where the repository declares legs and the agent runs, as a reason step's are.</param>
/// <param name="children">
/// Ends what an earlier process of a side-task left running - the groups its leg tools' work leads, recorded in its own
/// directory - once that process has gone, as every command over an orchestrator ends what its steps left.
/// </param>
/// <param name="clock">Tells when each turn began and what the balancing of keys reads.</param>
/// <param name="environment">Reads this process's environment, where the mark of an agent's child is looked for.</param>
public sealed class SideTaskService(
    IHarnessContextLoader contextLoader,
    IAgentRunner runner,
    IEnumerable<IAgentClient> clients,
    IHostPlatform platform,
    IProcessIdentity identity,
    OrchestrationStore store,
    AgentKeyStore keys,
    WebSearchKeys webKeys,
    ClaudeCodeUpdateService? updates,
    IFileSystem fileSystem,
    Output.IHarnessOutput output,
    IGitClient git,
    AgentAncestry ancestry,
    Isolation.IAgentIsolation isolation,
    Codebase.ICodebaseGraphService graph,
    FlowLegTools legTools,
    ChildSessions children,
    TimeProvider? clock = null,
    Func<string, string?>? environment = null) : ISideTaskService
{
    /// <summary>The option by which the person lets a side-task's agent edit another checkout in the main tree.</summary>
    public const string EditCheckoutOption = "--edit-checkout";

    /// <summary>The command that begins a side-task.</summary>
    public const string RunCommand = "run-side-task";

    /// <summary>The command that lists them.</summary>
    public const string ListCommand = "list-side-tasks";

    /// <summary>
    /// Why no agent starts a side-task, as every refusal of it says: the agent's policy, and the command itself where it
    /// is started under an agent - told by the agent's mark (<see cref="AgentChildEnvironment.AgentMarker"/>) and by the
    /// process tree (<see cref="AgentAncestry"/>).
    /// </summary>
    public const string NoAgentStartsOne = "a side-task is a person's own conversation in the person's terminal, with no limit of a run's, and no agent starts one";

    /// <summary>
    /// How many words of the first message name a side-task the person did not name: a label, which says what the
    /// side-task was about at a glance - the message itself is kept whole, and the person gives any name with --name.
    /// </summary>
    public const int NameWords = 5;

    /// <summary>The longest a derived name's words take: what a label shows at a glance, never a cut of anything kept.</summary>
    public const int MostNameCharacters = 40;

    /// <summary>
    /// The first wait before a turn whose agent failed is tried again, doubled each try up to the cadence a wait is told at
    /// (<see cref="Waiting.RetryWatch.FirstWait"/>): a workflow's own pace (<see cref="WorkflowStep.DefaultBackoffSeconds"/>),
    /// a cadence and never a bound, for a side-task's turn is tried again for as long as it fails in a new way.
    /// </summary>
    public static readonly TimeSpan RetryFirstWait = TimeSpan.FromSeconds(WorkflowStep.DefaultBackoffSeconds);

    /// <summary>
    /// The system prompt every side-task's agent runs under: no workflow, no step, no output envelope - a conversation
    /// with a person over the tree.
    /// </summary>
    public const string AgentSystemPrompt =
        "You are the agent of a DssHarness side-task: a conversation with one person over this repository's main tree. "
        + "Answer the person directly, and read, change, build and test what the task needs with the DssHarness tools you are given - "
        + "never a shell or a program of your own. Nothing you change is committed by you: the person commits it. "
        + "There is no workflow, no step and no output shape: your answer is text for the person. "
        + "Every action you ask for is decided and recorded by DssHarness.";

    /// <summary>
    /// The rule a side-task's name follows, as a refusal says it. Its length is the file system's own to bound: a name is
    /// refused for it only where the file system refuses it (<see cref="SideTaskOwner.ClaimNew"/>).
    /// </summary>
    public const string NameRule = "letters, digits, '-' and '_' only, beginning with a letter or a digit";

    /// <summary>The line every exit before the side-task was claimed says of its records: none were written.</summary>
    public const string NoRecords = "Records: none were written";

    private readonly IHarnessContextLoader _contextLoader = contextLoader ?? throw new ArgumentNullException(nameof(contextLoader));
    private readonly IAgentRunner _runner = runner ?? throw new ArgumentNullException(nameof(runner));
    private readonly AgentsWork _work = new(fileSystem, git, store, identity);
    private readonly IReadOnlyList<IAgentClient> _clients = [.. (clients ?? throw new ArgumentNullException(nameof(clients)))];
    private readonly IProcessIdentity _identity = identity ?? throw new ArgumentNullException(nameof(identity));
    private readonly OrchestrationStore _store = store ?? throw new ArgumentNullException(nameof(store));
    private readonly WebSearchKeys _webKeys = webKeys ?? throw new ArgumentNullException(nameof(webKeys));
    private readonly IFileSystem _fileSystem = fileSystem ?? throw new ArgumentNullException(nameof(fileSystem));
    private readonly FlowLegTools _legTools = legTools ?? throw new ArgumentNullException(nameof(legTools));
    private readonly ChildSessions _children = children ?? throw new ArgumentNullException(nameof(children));

    // What a side-task is launched with beyond its model - its order, the Claude Code directories its ground keeps it
    // from, the mask, the program - built as a step's launch builds them, by the one builder of each.
    private readonly ReasonLaunch _launch = new(
        fileSystem ?? throw new ArgumentNullException(nameof(fileSystem)),
        keys ?? throw new ArgumentNullException(nameof(keys)),
        updates,
        isolation ?? throw new ArgumentNullException(nameof(isolation)));
    private readonly Output.IHarnessOutput _output = output ?? throw new ArgumentNullException(nameof(output));
    private readonly IGitClient _git = git ?? throw new ArgumentNullException(nameof(git));
    private readonly AgentAncestry _ancestry = ancestry ?? throw new ArgumentNullException(nameof(ancestry));
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly Func<string, string?> _environment = environment ?? Environment.GetEnvironmentVariable;

    /// <inheritdoc/>
    public async Task<CommandOutcome> RunAsync(SideTaskCall call, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(call);

        // The rule every agent's policy holds as well: a side-task started under an agent - by this verb or by any other
        // name of the program - refuses itself, told by the one rule the fetch of a remote workflow is told by too: the
        // mark, by its presence whatever it holds, and the process tree, which no form of taking the mark away reaches. A
        // tree that could not be read is said and refused, never read as one with no agent in it; a process detached from
        // the agent's tree is told by the mark alone. The refusal says which of them made the command an agent's, and
        // where a person starts one instead, in the words the fetch's refusal says them in.
        var origin = await _ancestry.UnderAnAgentAsync(_environment, cancellationToken).ConfigureAwait(false);

        if (origin.Why is { } why)
        {
            return Unwritten(CommandOutcome.Refused(
                $"'{RunCommand}' is refused: {NoAgentStartsOne}, and this command is taken for an agent's: {why}. A person starts one from {AgentAncestryAnswer.APersonsShell}. Nothing was started."));
        }

        // The side-task's own stop: the command's, and the person's interrupts where no turn takes them - a one shot's
        // first, a chat's second - wherever it stands: being set up or opened again, its Claude Code made ready.
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        using var stopping = call.Interrupts.StopsOn(stop, chat: call.Prompt is null && call.PromptFile is null);

        try
        {
            return await StartAsync(call, stop.Token, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception stopped) when (stop.IsCancellationRequested && KnownCauses.StoppedWithoutDefect(stopped))
        {
            // What was met beside the stop, and what the stop left, on its way out are said after the side-task's own words,
            // never dropped with the stop; a stop raised together with a defect goes on as the defect it is.
            return Unwritten(CommandOutcome.Failed(HarnessExit.Cancelled, StoppedLeavingException.Told(KnownCauses.StopWords($"'{RunCommand}' was stopped before the side-task began. Nothing was started.", stopped), stopped)));
        }
    }

    /// <summary>Begins the side-task <paramref name="call"/> asks for, or opens it again, until <paramref name="cancellationToken"/> stops it.</summary>
    /// <param name="call">What the command line said and how its chat is driven.</param>
    /// <param name="cancellationToken">The side-task's stop: the command's, and the interrupts where no turn takes them.</param>
    /// <param name="command">The command's own stop, which a launch held open for a chat runs under.</param>
    private async Task<CommandOutcome> StartAsync(SideTaskCall call, CancellationToken cancellationToken, CancellationToken command)
    {
        if (call.Resume is not null && call.Name is not null)
        {
            return Unwritten(CommandOutcome.Usage("--name with --resume is a usage error: a side-task opened again keeps the name it has. Give --resume alone to open it, or --name alone to begin a new one."));
        }

        PromptRead? prompt;

        try
        {
            prompt = ReadPrompt(call);
        }
        catch (HarnessException unread) when (KnownCauses.UnplacedOrPlace(unread))
        {
            // The file the command line names is one the system takes no file by (10), or one the disk would not give, a file
            // failure the harness met (16): nothing written.
            return Unwritten(Refused(unread));
        }

        if (prompt is { Problem: { } problem })
        {
            return Unwritten(CommandOutcome.Usage(problem));
        }

        if (call.Json && prompt is null)
        {
            return Unwritten(CommandOutcome.Usage("--json without a prompt is a usage error: a chat is no document. Give --prompt or --prompt-file for one message."));
        }

        if (prompt is null && call.Chat is null)
        {
            return Unwritten(CommandOutcome.Usage("a side-task is a chat in the terminal or one message with --prompt; neither was given."));
        }

        var (effort, effortByModel, effortProblem) = SideTaskEffort.Parse(call.Efforts ?? []);

        if (effortProblem is { } refused)
        {
            return Unwritten(CommandOutcome.Usage(refused));
        }

        HarnessContext context;

        try
        {
            context = await _contextLoader.LoadAsync(call.StartDirectory, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (KnownCauses.UnplacedOrPlace(ex))
        {
            // Refused before the side-task is claimed - a file failure or a place among the ways: nothing of it was written.
            return Unwritten(Refused(ex));
        }

        if (AgentProviders.Resolve(context.Config) is not { Providers: { } providers })
        {
            return Unwritten(CommandOutcome.Failed(HarnessExit.ConfigInvalid, "the configuration's agent providers do not resolve; list-agent-providers --template prints what init writes into a new config"));
        }

        // The side-task's name: the one opened again, the person's, or the date and time it began - with the first words
        // of its one message in one shot; a chat is claimed before its first message is typed - a suffix freeing it
        // inside the claim where another began in the same second.
        var name = call.Resume ?? call.Name ?? Named(prompt?.Text, _clock.GetUtcNow().LocalDateTime);

        if (!IsName(name))
        {
            return Unwritten(CommandOutcome.Refused($"the side-task's name '{name}' is no name a side-task's directory takes: {NameRule}. Nothing was started."));
        }

        IReadOnlyList<string> named;

        try
        {
            // Everything a side-task keeps is machine-local: a record, a stream, a transcript committed by `git add -A`
            // would travel to every clone. init keeps the directory in git and everything made in it out.
            if (await SlotIgnored.RefusalAsync(_git, context.Layout.MainCheckoutRoot, $"{HarnessLayout.SideTasksDirectoryName}/{name}/{SideTaskLayout.TaskFileName}", $"what side-task '{name}' keeps", cancellationToken).ConfigureAwait(false) is { } unignored)
            {
                return Unwritten(CommandOutcome.Refused($"{unignored} Nothing was started."));
            }

            (named, var unnamed) = CheckoutsNamed(call, context.Layout.MainCheckoutRoot);

            if (unnamed is not null)
            {
                return Unwritten(unnamed);
            }
        }
        catch (Exception ex) when (KnownCauses.UnplacedOrPlace(ex))
        {
            return Unwritten(Refused(ex));
        }

        // What the side-task keeps going on its web search: every source turned on, each key read as a step's is; the mask
        // its records and its answers are held to, a step's - every secret the configuration appoints that the slot
        // answers, and every form each search key is sent in (ReasonLaunch.Mask); and the names the configuration
        // appoints withheld from the agent's children.
        var sources = WebSearchSources.Of(context.Config, WebSearchKinds.OfThisBuild);

        if (sources.Problems is [var wrong, ..])
        {
            return Unwritten(CommandOutcome.Failed(HarnessExit.ConfigInvalid, $"the configuration's web search does not resolve: {wrong}"));
        }

        var appointed = providers.Appointed();
        var logins = _webKeys.Logins();
        var read = await _webKeys.ReadAsync(context.Layout, appointed, [.. sources.On], cancellationToken, logins).ConfigureAwait(false);
        var began = _launch.Mask(context.Layout, providers, WebSearchKeys.Mask(sources.On, read));

        // Its search renews the machine's gh login as a step's does, over a mask open to the login read again.
        var (search, mask) = sources.On is [_, ..] ? SideTaskPolicy.WebSearch(sources, read).Renewing(began, logins, context.Layout) : (null, began);
        var common = new SideTaskCommon(
            context,
            providers,
            search,
            mask,
            [.. appointed.Select(one => one.Name)]);
        var owner = new SideTaskOwner(_fileSystem, _store, _identity, _clock);
        var asked = new SideTaskRunsOn(call.Tier, call.Model, effort, effortByModel, call.Client) { EditCheckouts = named is [] ? null : named };

        return call.Resume is { } again
            ? await AgainAsync(call, common, owner, SideTaskLayout.Of(context.Layout, again), asked, prompt?.Text, cancellationToken, command).ConfigureAwait(false)
            : await NewAsync(call, common, owner, name, derived: call.Name is null, asked, prompt?.Text, cancellationToken, command).ConfigureAwait(false);
    }

    /// <summary>
    /// What the run under way of each open side-task of <paramref name="tasks"/> has spent, by its name, counted from its
    /// stream at the configuration's prices as a run's steps are (<see cref="AgentRunSpend"/>): the events since its last run
    /// began, where that run has not ended - what an ended run used is in the record. None of one whose agent has said nothing
    /// it used, or whose stream does not read or cannot be counted; and none at all where the configuration's providers do not
    /// resolve: a listing is refused for none of these.
    /// </summary>
    private Dictionary<string, FlowDollars> UnderWay(HarnessContext context, IReadOnlyList<(SideTaskLayout Layout, SideTaskRecord Record, bool Open)> tasks)
    {
        var spent = new Dictionary<string, FlowDollars>(StringComparer.Ordinal);

        if (AgentProviders.Resolve(context.Config).Providers is not { } providers)
        {
            return spent;
        }

        foreach (var (layout, record, _) in tasks.Where(task => task.Open))
        {
            var run = new AgentRunSpend(providers, serving: null);

            try
            {
                foreach (var happened in StoredStream.Read(_fileSystem, layout.Directory))
                {
                    run = happened is RunStarted or RunFinished ? new AgentRunSpend(providers, serving: null) : run;
                    _ = run.EmitAsync(happened);
                }
            }
            catch (Exception ex) when (KnownCauses.Unplaced(ex) || ex is InvalidDataException)
            {
                continue;
            }

            if (run.Spent is { } so)
            {
                spent[record.Name] = so.Dollars;
            }
        }

        return spent;
    }

    /// <inheritdoc/>
    public async Task<CommandOutcome> ListAsync(string startDirectory, bool json, CancellationToken cancellationToken)
    {
        HarnessContext context;

        try
        {
            context = await _contextLoader.LoadAsync(startDirectory, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (KnownCauses.UnplacedOrPlace(ex))
        {
            // Refused before anything is listed - a file failure or a place among the ways - by the one rule a side-task's
            // own start answers it by.
            return Refused(ex);
        }

        var root = context.Layout.SideTasksDirectory;
        var owner = new SideTaskOwner(_fileSystem, _store, _identity, _clock);

        try
        {
            var unread = new List<ListedUnread>();
            var tasks = new List<(SideTaskLayout Layout, SideTaskRecord Record, bool Open)>();

            foreach (var (layout, record) in new SideTaskStore(_fileSystem).List(root, Untold))
            {
                try
                {
                    tasks.Add((layout, record, owner.Open(layout)));
                }
                catch (Exception met) when (KnownCauses.UnplacedOrPlace(met))
                {
                    Untold(layout, met);
                }
            }

            // What an earlier process of each side-task left running once it had gone is ended once every side-task listed is
            // read - its owner among it - as list-orchestrator ends what the runs it lists left: one that does not read is
            // named with why beside the others, and nothing of it is ended.
            foreach (var (layout, _, _) in tasks)
            {
                await _children.SweepAsync(layout, ListCommand).ConfigureAwait(false);
            }

            return SideTaskReports.List(root, tasks, json, unread, UnderWay(context, tasks));

            void Untold(SideTaskLayout layout, Exception met)
                => unread.Add(ListedUnread.Of(layout.Name, layout.Directory, met, OrchestrationReports.Line(ListCommand), MayBeOpen(layout) ? null : $"remove '{layout.Directory}'"));

            // One another process holds, or that cannot be told of, is never offered to be removed.
            bool MayBeOpen(SideTaskLayout layout)
            {
                try
                {
                    return owner.Open(layout);
                }
                catch (Exception met) when (KnownCauses.Unplaced(met))
                {
                    return true;
                }
            }
        }
        catch (Exception ex) when (KnownCauses.UnplacedOrPlace(ex))
        {
            return Refused(ex) with { Details = [$"Records: {root}"] };
        }
    }

    /// <summary>
    /// Ends what an earlier process of the side-task left running once it had gone - the groups its leg tools' work leads,
    /// recorded in its own directory - as every command over an orchestrator ends what its steps left, by the same one entry
    /// order, once every refusal it gives has passed and right before its first write, so a refused one ends nothing: a new
    /// side-task, set up before its claim, at the claim, before its owner is written (<see cref="SideTaskOwner.ClaimNew"/>);
    /// one opened again, whose set-up comes once its record is read under the claim, once that set-up has passed, under the
    /// owner the claim holds and right before its work's first write - a refusal there giving the owner back.
    /// A name derived for a new side-task is one no entry holds, so it holds no records, and is not swept. One that holds
    /// this very process refuses the side-task, nothing changed: its work would run inside what the next command run from
    /// outside ends.
    /// </summary>
    /// <param name="layout">The side-task claimed.</param>
    /// <exception cref="HarnessException">The sweep keeps a record whose session holds this very process (<see cref="HarnessExit.Refused"/>).</exception>
    private void Swept(SideTaskLayout layout)
    {
        if (_children.SweepAsync(layout, RunCommand).GetAwaiter().GetResult().Refusal($"side-task '{layout.Name}' was not opened", "its work inside it would be ended with it by the next command run from outside", RunCommand) is { } holding)
        {
            throw new HarnessException(HarnessExit.Refused, holding);
        }
    }

    /// <summary>
    /// A new side-task: set up from what the person asked, then claimed with its first record written inside the claim,
    /// and worked; released however it ends.
    /// </summary>
    private async Task<CommandOutcome> NewAsync(SideTaskCall call, SideTaskCommon common, SideTaskOwner owner, string name, bool derived, SideTaskRunsOn asked, string? prompt, CancellationToken cancellationToken, CancellationToken command)
    {
        var (setUp, refused) = await SetUpAsync(common, asked, name, "--effort", cancellationToken).ConfigureAwait(false);

        if (setUp is null)
        {
            return Unwritten(refused!);
        }

        SideTaskLayout layout;
        SideTaskRecord record;

        try
        {
            string? reclaimed;
            (layout, record, reclaimed) = owner.ClaimNew(common.Context.Layout.SideTasksDirectory, name, derived, taken => new SideTaskRecord(taken, _clock.GetUtcNow(), RunsOn: asked), derived ? null : Swept);
            Said(reclaimed);
        }
        catch (Exception ex) when (KnownCauses.UnplacedOrPlace(ex))
        {
            // The claim's refusal, a failure of a file's or a place met at it, answered by the one rule, its records told by
            // what the claim came to (SideTaskOwner.CameTo): where it made the side-task's directory - its first record
            // unmade, the owner given back - that directory, the name it chose, a derived name's suffix and all, named
            // where it stands (Told); where it chose a name but made nothing - the name taken, held by another process,
            // its record unread - nothing of this command's was written, and a directory the name holds is the other
            // side-task's, named as its; where it raised before it chose one, no records said written.
            // The isolation its set-up made is let go however the claim was refused (Left).
            var claim = Refused(ex);
            var came = SideTaskOwner.CameTo(ex);

            if (came is { Made: true })
            {
                return Left(Told(claim, call.Json, came.Layout), setUp.Isolation.Dispose);
            }

            var unwritten = Unwritten(claim);

            return Left(
                new SideTaskAnswer(came is not null && Stands(came.Layout.Directory)
                    ? unwritten with { Details = [.. unwritten.Details ?? [], $"Side-task '{came.Layout.Name}' keeps its own records in {came.Layout.Directory}"] }
                    : unwritten),
                setUp.Isolation.Dispose);
        }
        catch (Exception raised)
        {
            // A defect at the claim: raised as it came, the isolation its set-up made let go first (Raising).
            throw Raising(raised, setUp.Isolation.Dispose);
        }

        return await WorkAsync(call, common, owner, layout, record, setUp, prompt, cancellationToken, command).ConfigureAwait(false);
    }

    /// <summary>
    /// A side-task opened again: claimed with its record read inside the claim, then set up from what it ran on as the
    /// person last set it - where the command line names no model and no tier - and worked; released however it ends, what
    /// giving it back meets said beside what it answered (<see cref="Left"/>) or raised beside what it raised.
    /// </summary>
    private async Task<CommandOutcome> AgainAsync(SideTaskCall call, SideTaskCommon common, SideTaskOwner owner, SideTaskLayout layout, SideTaskRunsOn asked, string? prompt, CancellationToken cancellationToken, CancellationToken command)
    {
        SideTaskRecord record;

        try
        {
            string? reclaimed;
            (record, reclaimed) = owner.ClaimAgain(layout);
            Said(reclaimed);
        }
        catch (Exception ex) when (KnownCauses.UnplacedOrPlace(ex))
        {
            // The claim refused, or its record could not be read: nothing of it was changed, and its records are named.
            return Told(Refused(ex), call.Json, layout).Written;
        }

        (SideTaskSetUp? SetUp, CommandOutcome? Refused) setting;

        try
        {
            setting = await SetUpAsync(common, GoesOnWith(record.RunsOn, asked, call), layout.Name, "--effort", cancellationToken).ConfigureAwait(false);
        }
        catch (Exception stopped) when (cancellationToken.IsCancellationRequested && KnownCauses.StoppedWithoutDefect(stopped))
        {
            return Left(Told(CommandOutcome.Failed(HarnessExit.Cancelled, StoppedLeavingException.Told(KnownCauses.StopWords($"side-task '{layout.Name}' was stopped before it was opened again. Nothing of it was changed; --resume {layout.Name} opens it again.", stopped), stopped)), call.Json, layout), () => owner.Release(layout));
        }
        catch (Exception raised)
        {
            throw Raising(raised, () => owner.Release(layout));
        }

        if (setting.SetUp is not { } setUp)
        {
            return Left(Told(setting.Refused!, call.Json, layout), () => owner.Release(layout));
        }

        // Every refusal of the command, of the claim and of the set-up has passed: what an earlier process of it left running
        // is swept under the owner the claim holds, right before the work's first write - and whatever ends the command there,
        // a refusal answered or anything else raised, lets go of the isolation the set-up made and gives the owner back, the
        // way out of its work (Swept, Raising).
        Action[] unbegun = [setUp.Isolation.Dispose, () => owner.Release(layout)];

        try
        {
            Swept(layout);
        }
        catch (Exception ex) when (KnownCauses.UnplacedOrPlace(ex))
        {
            return Left(Told(Refused(ex), call.Json, layout), unbegun);
        }
        catch (Exception raised)
        {
            throw Raising(raised, unbegun);
        }

        return await WorkAsync(call, common, owner, layout, record, setUp, prompt, cancellationToken, command).ConfigureAwait(false);
    }

    /// <summary>
    /// The checkouts the person named for the agent to edit, each from the main tree's root with forward separators; or why one
    /// is none: it is not below the main tree, a usage error (10), or it holds no <c>.git</c> of its own (13), so the agent
    /// edits it as the main tree or not at all, and naming it says nothing.
    /// </summary>
    private (IReadOnlyList<string> Named, CommandOutcome? Refused) CheckoutsNamed(SideTaskCall call, string mainTree)
    {
        var named = new List<string>();
        var tree = PathContainment.PlaceOf(_fileSystem, mainTree);

        foreach (var one in call.EditCheckouts)
        {
            if (string.IsNullOrWhiteSpace(one))
            {
                return ([], CommandOutcome.Usage($"{EditCheckoutOption} names no folder. Nothing was started."));
            }

            var place = PathContainment.PlaceOf(_fileSystem, Path.GetFullPath(one, Path.GetFullPath(call.StartDirectory)));

            if (!PathContainment.IsStrictlyInside(tree, place, PathCase.Compared))
            {
                return ([], CommandOutcome.Usage($"{EditCheckoutOption} names '{one}', which is no folder below the main tree '{mainTree}'. Nothing was started."));
            }

            if (!_fileSystem.StandsAtNameOrUnlooked(Path.Combine(place, Git.GitFile.Name)))
            {
                return ([], CommandOutcome.Refused($"{EditCheckoutOption} names '{one}', which holds no .git of its own: only another checkout in the main tree is named so. Nothing was started."));
            }

            named.Add(PathContainment.Forward(Path.GetRelativePath(tree, place)));
        }

        return ([.. named.Distinct(StringComparer.Ordinal)], null);
    }

    /// <summary>
    /// What a side-task opened again runs on: what the command line names where it names a model or a tier - the tier's
    /// later models its order, as a step's - and what the side-task ran on as the person last set it where it names
    /// neither, the tier the record holds keeping its later models. An effort or a client the command line names stands
    /// over the record's; the record's is kept only with the record's own model or tier. The checkouts the person let its agent
    /// edit are kept whatever the command line names, those it names added.
    /// </summary>
    private static SideTaskRunsOn GoesOnWith(SideTaskRunsOn? last, SideTaskRunsOn asked, SideTaskCall call)
    {
        IReadOnlyList<string>? checkouts = (last?.EditCheckouts, asked.EditCheckouts) is ({ } kept, { } added)
            ? [.. kept.Concat(added).Distinct(StringComparer.Ordinal)]
            : last?.EditCheckouts ?? asked.EditCheckouts;

        if (last is null || call.Model is not null || call.Tier is not null)
        {
            return asked with { EditCheckouts = checkouts };
        }

        var effortAsked = call.Efforts is { Count: > 0 };

        return last with
        {
            Effort = effortAsked ? asked.Effort : last.Effort,
            EffortByModel = effortAsked ? asked.EffortByModel : last.EffortByModel,
            Client = asked.Client ?? last.Client,
            EditCheckouts = checkouts,
        };
    }

    /// <summary>
    /// One side-task's work, and its way out however it ends (<see cref="Left"/>): what letting it go meets said beside what
    /// the work answered, or raised beside what it raised - never in its place.
    /// </summary>
    private async Task<CommandOutcome> WorkAsync(SideTaskCall call, SideTaskCommon common, SideTaskOwner owner, SideTaskLayout layout, SideTaskRecord record, SideTaskSetUp setUp, string? prompt, CancellationToken cancellationToken, CancellationToken command)
    {
        SideTaskGraph? own = null;
        Working? working = null;
        SideTaskAnswer ended;

        // Its way out, once its work is over: what its work holds open let go, its graph's read let go, the one temporary
        // directory every launch of it shares - its records' directory names it - taken away, and its owner given back, each
        // done whatever another raises.
        Action[] leaving = [() => working?.Dispose(), () => own?.Dispose(), setUp.Isolation.Dispose, () => owner.Release(layout)];

        try
        {
            try
            {
                var spend = new AgentKeySpend(_fileSystem, _store, _clock);

                // The side-task's own graph, opened unless the person turned it off: synced whole - seeded from the newest
                // graph of the repository - before the first message is sent, its map made once from the base as it stands.
                // A graph that cannot be made - a failure no place made (KnownCauses.Unplaced), or a stop on a token that is not
                // the command's - takes nothing away from the conversation: the side-task goes on without one, and says so once,
                // with why - in its chat or its one shot's answer, and in its graph's record. A place met there, bare or carried
                // by a refusal, passes by, to refuse the side-task in the place's own words (13).
                string? withoutGraph = null;
                // From here on the checkout may hold the agent's work: said before its toolchain is asked anything for it.
                await _work.BeginAsync(common.Context.Layout, layout.Name, cancellationToken).ConfigureAwait(false);
                own = new SideTaskGraph(
                    graph,
                    _fileSystem,
                    platform,
                    git,
                    _store,
                    _clock,
                    common.Context.Layout,
                    layout,
                    common.Context.Config,
                    common.Mask);

                if (!call.NoGraph)
                {
                    try
                    {
                        await own.OpenAsync(cancellationToken).ConfigureAwait(false);
                    }
                    catch (Exception ex) when ((!KnownCauses.Stopped(ex) && KnownCauses.Unplaced(ex))
                        || (KnownCauses.StoppedWithoutDefect(ex) && !cancellationToken.IsCancellationRequested))
                    {
                        own.Dispose();
                        own = null;
                        withoutGraph = WithoutGraph(layout, ex);
                    }
                }
                else
                {
                    own = null;
                }

                working = new Working(
                    _runner,
                    _clients,
                    _fileSystem,
                    _output,
                    _clock,
                    call,
                    common,
                    layout,
                    owner,
                    record,
                    setUp,
                    (runsOn, form, token) => SetUpAsync(common, runsOn, layout.Name, form, token),
                    spend.RecordingIn(common.Context.Layout),
                    own,
                    withoutGraph,

                    // The leg tools, by the ground each turn runs on, as a reason step's: run in the main tree the side-task works
                    // over, as the person's own build there would - its legs holding the lock on the main tree once each that
                    // works in it is admitted, as the call's runtime hands it - each call's records kept in the side-task's own.
                    (ground, token) => _legTools.OfAsync(new FlowLegToolsGround(
                        common.Context,
                        common.Context.Layout.MainCheckoutRoot,
                        LocalCopy: false,
                        ground,
                        layout.Directory,
                        layout.CommittedDirectory,
                        $"the side-task '{layout.Name}'",
                        "side-task",
                        RedLogs: false) { Listings = layout.AsGraph.ListedDirectory }, token));

                ended = prompt is null
                    ? new SideTaskAnswer(await working.ChatAsync(cancellationToken, command).ConfigureAwait(false))
                    : await working.OneShotAsync(prompt, call.Json, cancellationToken).ConfigureAwait(false);

                await LeftAsync(common.Context.Layout, layout).ConfigureAwait(false);
            }
            catch (Exception raised) when (KnownCauses.UnplacedOrPlace(raised))
            {
                // Refused before its work began, or as it ended - a record that could not be written among the ways. A record of
                // work that never began is ended here, what that meets said beside the refusal.
                raised = Unbegun(working, owner, layout, record, raised);
                ended = Told(Refused(raised), call.Json, layout);
            }
            catch (Exception stopped) when (cancellationToken.IsCancellationRequested && KnownCauses.StoppedWithoutDefect(stopped))
            {
                // Stopped before its work began - while its graph was opened - or as it ended, what was met beside the stop said
                // after its words: a record of work that never began ended here, what that meets among them. A stop raised
                // together with a defect is no stop here (KnownCauses.StoppedWithoutDefect): raised as the defect it is.
                stopped = Unbegun(working, owner, layout, record, stopped);
                ended = Told(CommandOutcome.Failed(HarnessExit.Cancelled, StoppedLeavingException.Told(KnownCauses.StopWords($"side-task '{layout.Name}' was stopped where it stood; its records hold what it did, and --resume {layout.Name} opens it again.", stopped), stopped)), call.Json, layout);
            }
            catch (Exception broke) when (working is null)
            {
                // A defect while its graph was opened: raised as the defect it is, the record of work that never began ended
                // first, what that meets raised beside it.
                var raising = Unbegun(working, owner, layout, record, broke);

                if (ReferenceEquals(raising, broke))
                {
                    throw;
                }

                throw raising;
            }
        }
        catch (Exception raised)
        {
            // What its work raised goes on as it came, what its way out meets raised beside it.
            throw Raising(raised, leaving);
        }

        return Left(ended, leaving);
    }

    /// <summary>
    /// Records what the side-task left in the checkout, once nothing of it writes there any more. One that cannot be told now, or that ends another way, stays recorded as open, and is
    /// ended by the next that asks, its process gone (<see cref="AgentsWork.StandsAsync"/>).
    /// </summary>
    private async Task LeftAsync(Repository.HarnessLayout repository, SideTaskLayout layout)
    {
        try
        {
            await _work.EndAsync(repository, layout.Name, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex) || KnownCauses.Answerable(ex))
        {
        }
    }

    /// <summary>
    /// What a side-task's command raises where <paramref name="raised"/> ended it - its set-up, the claim of a new one, the
    /// sweep of one opened again, its work: its way out done, each of <paramref name="leaving"/> whatever another raises
    /// (<see cref="EachPart.Met"/>), then <paramref name="raised"/> raised as it came, where it was first raised kept, where
    /// none of them raised - or together with what they raised, never in its place. The one way out of every raise, as
    /// <see cref="Left"/> is of every answer. It raises itself and never returns: it is declared to give what its caller
    /// throws, so the caller's flow ends there.
    /// </summary>
    /// <param name="raised">What ended the command.</param>
    /// <param name="leaving">The parts of its way out.</param>
    private static Exception Raising(Exception raised, params IEnumerable<Action> leaving)
    {
        System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(EachPart.Met(raised, leaving)!);
        return raised;
    }

    /// <summary>
    /// What a side-task ends with where its work - or its opening again, refused or stopped before its work began, or the
    /// claim of a new one, refused - answered
    /// <paramref name="ended"/>: its way out done, each of <paramref name="leaving"/> whatever another raises
    /// (<see cref="EachPart.Met"/>), and what that meets said beside the answer, never in its place
    /// (<see cref="KnownCauses.MetOnTheWayOut"/>) - an answer then ending in the failure's own code (16), a stop keeping 130
    /// and any other end its own, its lines and its records named kept, and its document, where <c>--json</c> asked for one,
    /// made from its typed parts once that end stands (<see cref="SideTaskAnswer.Written"/>). A defect met there is raised as
    /// the defect it is, what else was met beside it.
    /// </summary>
    /// <param name="ended">What the work answered.</param>
    /// <param name="leaving">The parts of its way out.</param>
    private static CommandOutcome Left(SideTaskAnswer ended, params IEnumerable<Action> leaving)
    {
        if (EachPart.Met(null, leaving) is not { } met)
        {
            return ended.Written;
        }

        if (!KnownCauses.UnplacedOrPlace(met))
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(met);
        }

        return (ended with { Outcome = KnownCauses.MetOnTheWayOut(ended.Outcome, met) }).Written;
    }

    /// <summary>
    /// What a side-task's work ends with where <paramref name="ending"/> ended it: where its work never began
    /// (<paramref name="working"/> null) - refused, stopped, or a defect while its graph was opened - its record is ended
    /// here, never left open as it was claimed, and what that meets is raised beside <paramref name="ending"/>, never in its
    /// place (<see cref="KnownCauses.BesideFailure"/>): a failure no place made, or a place, handed back with it for the
    /// end's own answer - a stop keeping 130 - and anything else, a defect, raised with it. Work that began keeps its
    /// record ended itself, and <paramref name="ending"/> comes back as it came.
    /// </summary>
    /// <param name="working">The side-task's turns, where its work began.</param>
    /// <param name="owner">Its claim's keeper.</param>
    /// <param name="layout">Its layout.</param>
    /// <param name="record">The record it was claimed with.</param>
    /// <param name="ending">What ended its work.</param>
    private static Exception Unbegun(Working? working, SideTaskOwner owner, SideTaskLayout layout, SideTaskRecord record, Exception ending)
    {
        if (working is not null)
        {
            return ending;
        }

        try
        {
            owner.Keep(layout, record with { Status = SideTaskStatus.Ended }, record.Turns.Count);
            return ending;
        }
        catch (Exception unkept) when (KnownCauses.UnplacedOrPlace(unkept))
        {
            return KnownCauses.BesideFailure(ending, unkept);
        }
        catch (Exception broke)
        {
            throw KnownCauses.BesideFailure(ending, broke);
        }
    }

    /// <summary>
    /// Sets a side-task up to run on what <paramref name="runsOn"/> asks: the model resolved as a step's, each model's
    /// effort checked by the one check of it (<see cref="AgentEffortRules"/>), the running order and the key it starts on,
    /// the Claude Code made ready where the order holds it, and the ground with every Claude Code directory the order uses.
    /// The one builder of all of it, at the start and for the chat's <c>/model</c> and <c>/effort</c>.
    /// </summary>
    /// <param name="common">What every set-up of the side-task shares.</param>
    /// <param name="runsOn">What the person asked.</param>
    /// <param name="task">The side-task's name, as Claude Code's readiness names what needs it.</param>
    /// <param name="form">How the person gives a level of a model's own, as a refusal's remedy says it: <c>--effort</c>, or the chat's <c>/effort</c>.</param>
    /// <param name="cancellationToken">Stops the setting up.</param>
    /// <returns>The set-up, or why there is none: a usage error (10), the configuration (12), an update of the program refused or a place (13), the program missing (14), a file failure (16).</returns>
    private async Task<(SideTaskSetUp? SetUp, CommandOutcome? Refused)> SetUpAsync(SideTaskCommon common, SideTaskRunsOn runsOn, string task, string form, CancellationToken cancellationToken)
    {
        try
        {
            return await SetUpOrThrowAsync(common, runsOn, task, form, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception raised) when (KnownCauses.UnplacedOrPlace(raised))
        {
            return (null, Refused(raised));
        }
    }

    /// <summary>
    /// The answer of a side-task <paramref name="raised"/> refused, by the one answer of it (<see cref="KnownCauses.PartWay(Exception)"/>):
    /// a refusal's own code and words, a file failure's words failed (16), and for a place the walk could not see past that
    /// place's refusal (13), the place carried on the answer.
    /// </summary>
    /// <param name="raised">The refusal, the file failure or the untold place.</param>
    private static CommandOutcome Refused(Exception raised)
    {
        var stopped = KnownCauses.PartWay(raised);

        return stopped.Outcome(stopped.Why);
    }

    /// <inheritdoc cref="SetUpAsync"/>
    private async Task<(SideTaskSetUp? SetUp, CommandOutcome? Refused)> SetUpOrThrowAsync(SideTaskCommon common, SideTaskRunsOn runsOn, string task, string form, CancellationToken cancellationToken)
    {
        var providers = common.Providers;
        var layout = common.Context.Layout;

        if (runsOn.Model is { } named && providers.Of(named) is null)
        {
            return (null, CommandOutcome.Failed(HarnessExit.ConfigInvalid, $"the side-task names model '{named}', which no provider of the configuration serves; list-agent-providers lists them"));
        }

        if (AgentResolution.Of(providers, runsOn.Tier, runsOn.Model, runsOn.Effort, runsOn.EffortByModel, runsOn.Client, definition: null) is not { } resolution)
        {
            return (null, CommandOutcome.Failed(HarnessExit.ConfigInvalid, "the side-task has no model to run on: name a tier or a model on it, or a tier under defaults.agentTier"));
        }

        // Each model the side-task may run on must take the level it is given, and every model an effort names must be
        // one it runs on, as a step's are checked.
        var tier = runsOn.Model is null ? runsOn.Tier ?? providers.DefaultTier : null;
        IReadOnlyList<(AgentProviderConfig Provider, AgentModelConfig Model)> models = runsOn.Model is { } model
            ? [providers.Of(model)!.Value]
            : tier is not null ? providers.ModelsOf(tier) : [];

        if (AgentEffortRules.Problems(
                models,
                tier,
                runsOn.Effort,
                runsOn.EffortByModel,
                definition: null,
                Output.Said.Of("the side-task"),
                (code, nearest, _) => $"Give it a level of its own: {form} {code}={nearest}, with all=<level> for the rest") is [_, ..] problems)
        {
            return (null, CommandOutcome.Usage(string.Join("; ", problems)));
        }

        // The running order and the key it starts on, as a step's is; what it spends is counted against that key.
        var spent = common.Context.Config.BalanceKeyUsage == true ? new AgentKeySpend(_fileSystem, _store, _clock).Spent(layout) : null;
        var order = _launch.Order(providers, resolution, layout, spent);

        // Where the order holds the client that starts a program, it is made ready here - installed and brought up to
        // date where it must be - as a step's is: one not ready refuses the side-task with the finder's own words and
        // code - the configuration (12), an update refused (13), a program missing (14) - where the entry that would
        // serve first needs it, and where only a later entry does, the side-task runs by an order that passes it over.
        var program = await _launch.ProgramAsync(layout, providers, order, ClaudeCodeAsker.SideTask(task), change: true, cancellationToken).ConfigureAwait(false);

        if (program.Refusal is { } notReady)
        {
            return (null, new CommandOutcome(notReady.ExitCode, notReady.Message, notReady.Details));
        }

        order = program.Order;

        var ground = SideTaskPolicy.Ground(
            layout,
            common.Context.Config,
            await _launch.HiddenAsync(common.Context.Config, layout, cancellationToken).ConfigureAwait(false),
            liveRun: () => LiveRunOf(layout),
            editable: [.. await SubmodulesAsync(layout.MainCheckoutRoot, cancellationToken).ConfigureAwait(false), .. runsOn.EditCheckouts ?? []]);

        // The operating system's isolation the agent's launch runs under: a launch that starts Claude Code's process starts
        // it inside the mechanism, or with none where this machine has none - said as it starts, under either mode, for
        // its leg tools build, test and run nothing without one under required; one on an API client starts none, and
        // nothing is probed.
        var isolated = await _launch.IsolationAsync(common.Context.Config, ground, layout, SideTaskLayout.Of(layout, task).Directory, order, cancellationToken).ConfigureAwait(false);

        return (new SideTaskSetUp(resolution, order, program.Program, program.Version, ground, runsOn, isolated), null);
    }

    /// <summary>
    /// The submodules the main tree records, at any depth, each from its root with forward separators. One whose repository
    /// cannot be read is one by the main tree's record of it, so a side-task starts that is to put it right.
    /// </summary>
    private async Task<IReadOnlyList<string>> SubmodulesAsync(string tree, CancellationToken cancellationToken)
        => [.. (await Git.RecordedSubmodules.ReadAsync(_git, _fileSystem, tree, _ => { }, passes: null, cancellationToken, byRecordAlone: true).ConfigureAwait(false)).Submodules.Select(submodule => submodule.Path)];

    /// <summary>
    /// The name of the run whose owner is live over <paramref name="layout"/>'s main tree, or null where none is: what a
    /// side-task's chat names where a file tool of its agent's wrote the configuration the run's steps read
    /// (<see cref="Agents.Runtime.AfterWrites.ConfigurationNotice"/>), asked at each such write. An owner on another
    /// machine stands until somebody takes it over, as every owner does. One whose owner does not read is passed over: it
    /// ends neither the look at the others nor the turn that wrote.
    /// </summary>
    /// <param name="layout">The repository's layout.</param>
    internal string? LiveRunOf(Repository.HarnessLayout layout)
    {
        var owner = new FlowRunOwner(_store, _identity, _clock);

        foreach (var other in _store.Orchestrators(layout))
        {
            try
            {
                if (owner.Live(other) is not null)
                {
                    return other.Name;
                }
            }
            catch (Exception met) when (KnownCauses.Unplaced(met))
            {
                // Whether a run is live there cannot be told: the commands on it by its name say why.
            }
        }

        return null;
    }

    /// <summary>
    /// What a side-task whose graph could not be opened says of it, once: that it runs without one, and why. Its graph's
    /// record says the same, as a prompt line that names why no pack is given; where even that cannot be written, the
    /// sentence it returns still says it. A stop is read as what it began as (<see cref="KnownCauses.Stopped"/>), never by
    /// the type it was raised together with more as, and said with what was met beside it after it
    /// (<see cref="KnownCauses.StopWords"/>).
    /// </summary>
    /// <param name="layout">The side-task's layout.</param>
    /// <param name="failure">What opening the graph met.</param>
    private string WithoutGraph(SideTaskLayout layout, Exception failure)
    {
        var why = (KnownCauses.Stopped(failure) ? KnownCauses.StopWords("its opening was stopped", failure) : failure.Message).TrimEnd('.');

        try
        {
            _store.AppendGraphStepLine(layout.Directory, new Runtime.GraphPromptLine(0, 0, 0, 0, 0, $"the side-task's graph could not be opened: {why}"));
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex) || KnownCauses.Answerable(ex))
        {
            // The sentence returned says it all the same.
        }

        return $"side-task '{layout.Name}' runs without its codebase graph, which could not be opened: {why}";
    }

    /// <summary>Says what a claim said of a dead owner's record reclaimed, where it said anything.</summary>
    private void Said(string? reclaimed)
    {
        if (reclaimed is { Length: > 0 })
        {
            _output.Warn(RunCommand, reclaimed);
        }
    }

    /// <summary>An exit before the side-task was claimed: nothing was written, which it says.</summary>
    private static CommandOutcome Unwritten(CommandOutcome outcome)
        => outcome with { Details = [.. outcome.Details ?? [], NoRecords] };

    /// <summary>
    /// An exit once the side-task is known: its records named where its directory holds them - in text, and in its
    /// document where <c>--json</c> asked for one - and said to be none where it holds none.
    /// </summary>
    private SideTaskAnswer Told(CommandOutcome outcome, bool json, SideTaskLayout layout)
    {
        var written = Stands(layout.Directory);
        var told = outcome with { Details = [.. outcome.Details ?? [], written ? $"Records: {layout.Directory}" : NoRecords] };

        return new SideTaskAnswer(told, json && written ? (code, summary) => SideTaskReports.Stopped(code, summary, layout.Name, layout.Directory) : null);
    }

    /// <summary>
    /// Whether <paramref name="directory"/> - a side-task's - stands as one: a look that meets a failure of a file's - a
    /// directory this user may not look in, a disk that cannot be read - says it does not, so no records are named written
    /// where none can be seen, and the failure that ended the work is said as it came, never replaced by the look's.
    /// </summary>
    /// <param name="directory">The side-task's directory.</param>
    private bool Stands(string directory)
    {
        try
        {
            return _fileSystem.KindOf(directory) == PathKind.Directory;
        }
        catch (Exception unseen) when (KnownCauses.FileFailure(unseen))
        {
            return false;
        }
    }

    /// <summary>The one message read, or why it could not be.</summary>
    private sealed record PromptRead(string? Text, string? Problem);

    /// <summary>
    /// Reads the one message of a one-shot side-task, where its command line names one: a path no system takes, or one
    /// where no file is - nothing, a directory, one gone by the read - is the command line's problem (10), told by the one look
    /// and read of a file a person names (<see cref="LookedFiles.ReadNamedFile"/>), and so is a name the system takes no file by, as the one owner of a look
    /// that failed tells it (<see cref="KnownCauses.Unwalked(Exception, int, Func{string, string})"/>); and a file the disk
    /// would not let be looked at or give is raised, a file failure the harness met (16), never said not to be there.
    /// </summary>
    /// <exception cref="HarnessException">
    /// The path is text no path of this platform holds, or names what the system takes no file by
    /// (<see cref="HarnessExit.UsageError"/>, through <see cref="KnownCauses.Unwalked(Exception, int, Func{string, string})"/>),
    /// or the file could not be looked at or read (<see cref="HarnessExit.FileFailed"/>).
    /// </exception>
    /// <exception cref="UntoldPathException">
    /// Where the file's way, or where a link at it leads, cannot be told past a place: refused naming it
    /// (<see cref="HarnessExit.Refused"/>), never said not to be a file.
    /// </exception>
    private PromptRead? ReadPrompt(SideTaskCall call)
    {
        if (call.Prompt is { Length: > 0 } prompt)
        {
            return new PromptRead(prompt, null);
        }

        if (call.PromptFile is not { Length: > 0 } file)
        {
            return null;
        }

        string path;

        try
        {
            path = Path.GetFullPath(file, Path.GetFullPath(call.StartDirectory));
        }
        catch (ArgumentException ex)
        {
            // Text no path of this platform can hold: the command line's, as the one owner of a path given says it.
            throw KnownCauses.Unwalked(ex, HarnessExit.UsageError, why => $"--prompt-file '{file}' could not be read: {why}");
        }

        return _fileSystem.ReadNamedFile(
            path,
            static (files, at) => files.ReadAllText(at),
            why => $"--prompt-file '{file}' could not be looked at: {why}",
            why => $"--prompt-file '{file}' could not be read: {why}") switch
        {
            null => new PromptRead(null, NoPromptFile(file)),
            var text => new PromptRead(text, text.Length == 0 ? "--prompt-file is empty: one message is asked" : null),
        };
    }

    /// <summary>The command line's problem where its --prompt-file names no file: nothing there, or a directory.</summary>
    /// <param name="file">The path as given.</param>
    private static string NoPromptFile(string file) => $"--prompt-file names '{file}', which is not a file: one message is asked";

    /// <summary>Whether <paramref name="name"/> is a name a side-task's directory may take (<see cref="NameRule"/>).</summary>
    /// <param name="name">The name.</param>
    public static bool IsName(string name)
        => name is { Length: > 0 }
            && char.IsAsciiLetterOrDigit(name[0])
            && name.All(character => char.IsAsciiLetterOrDigit(character) || character is '-' or '_');

    /// <summary>
    /// The name a side-task takes where the person gave none: the date and time it began, to the second, with the first
    /// words of its message kebabed where it began with one - a one shot's. A chat is claimed, and named, before its first
    /// message is typed, so its name is the date and time alone.
    /// </summary>
    /// <param name="message">The one message of a one shot; null for a chat.</param>
    /// <param name="began">When the side-task began, locally.</param>
    public static string Named(string? message, DateTime began)
    {
        var words = (message ?? string.Empty)
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Take(NameWords)
            .Select(word => new string([.. word.Select(char.ToLowerInvariant).Where(char.IsAsciiLetterOrDigit)]))
            .Where(word => word.Length > 0)
            .ToList();

        var stem = string.Join("-", words);

        if (stem.Length > MostNameCharacters)
        {
            stem = stem[..MostNameCharacters].TrimEnd('-');
        }

        return began.ToString("yyyy-MM-dd-HHmmss", CultureInfo.InvariantCulture) + (stem.Length == 0 ? string.Empty : "-" + stem);
    }
}

/// <summary>
/// What every set-up of one side-task shares: the repository and its providers, the web search, the mask its records and
/// answers are held to, and the names the configuration appoints, withheld from the agent's children.
/// </summary>
/// <param name="Context">The repository and its configuration.</param>
/// <param name="Providers">The configuration's providers, resolved.</param>
/// <param name="Search">The web search of every source turned on; null where none is.</param>
/// <param name="Mask">
/// The mask the side-task's records and answers are held to, a step's (<see cref="ReasonLaunch.Mask"/>): every secret the
/// configuration appoints that the slot answers - each provider's keys, each client's token - and every form of each
/// search source's key; null where nothing is masked.
/// </param>
/// <param name="Withheld">Every name the configuration appoints a value of the slot for.</param>
internal sealed record SideTaskCommon(
    HarnessContext Context,
    AgentProviders Providers,
    AgentWebSearch? Search,
    ILineMask? Mask,
    IReadOnlyList<string> Withheld);
