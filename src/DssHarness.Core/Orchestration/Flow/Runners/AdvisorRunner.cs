using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using DssHarness.Core.Agents;
using DssHarness.Core.Agents.Policy;
using DssHarness.Core.Configuration;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Json;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Platform;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Secrets;
using DssHarness.Core.Waiting;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// The engine's advisor, the model behind every question the engine raises: one reason step that only reads, independent of every other conversation, worked wherever the run works - its records and its own
/// conversations under <c>advice/&lt;n&gt;/</c> of the asking step's own directory, numbered after the advices already
/// there, whatever agent the asking step names or none, and the run's own question's under the run's own name among the
/// steps' (<see cref="FlowQuestions.RunsOwn"/>) - and held to the engine's own schema for an advice, in the
/// subset every answer is held to, whose <c>answer</c> the schema itself refuses unless it is one of the question's and
/// whose <c>text</c> it asks for exactly where the answer takes one - and bounded by its own definition alone
/// (<c>maxTurns</c>, <c>maxBudgetUsd</c>, <c>maxMinutes</c>), never by the run's budget or its reserve.
/// </summary>
/// <param name="contextLoader">Finds the repository and its configuration.</param>
/// <param name="platform">This machine.</param>
/// <param name="store">Reads the asking agent's record, for the place the advice works in, and the run's records, for its own question.</param>
/// <param name="runner">Works the advice, whatever the client is.</param>
/// <param name="fileSystem">The file system the workflow's files are read on.</param>
/// <param name="keys">The slot the entry's keys are read from.</param>
/// <param name="harnessOutput">Writes output the copies of a continuation record name, and the warning of what a prompt is not told.</param>
/// <param name="isolation">Decides the operating system's isolation the advice's agent runs under.</param>
/// <param name="owner">Tells the run's engine, as the run's own question's record - the run's facts - says it.</param>
/// <param name="worktrees">Makes the copy of the main tree's HEAD the advice reads where the asking step works in no agent's tree.</param>
/// <param name="gitClient">Asks the main checkout for its HEAD, and for what it holds in no commit.</param>
/// <param name="updates">Finds the Claude Code the advice's order starts, where it holds the client that starts one; null where nothing does.</param>
/// <param name="clock">The moment the run's facts are read at; the system's where none is given.</param>
/// <param name="treeRooms">Claims the room on the disk that copy takes; null where none is asked for.</param>
/// <param name="legTools">Runs the tests it asks for in a tree of its own (<see cref="AdvisorTests"/>); null where it is given none.</param>
public sealed class AdvisorRunner(
    IHarnessContextLoader contextLoader,
    IHostPlatform platform,
    OrchestrationStore store,
    IAgentRunner runner,
    IFileSystem fileSystem,
    AgentKeyStore keys,
    Output.IHarnessOutput harnessOutput,
    Agents.Isolation.IAgentIsolation isolation,
    FlowRunOwner owner,
    Worktrees.IWorktreeService worktrees,
    Git.IGitClient gitClient,
    Agents.ClaudeCode.ClaudeCodeUpdateService? updates = null,
    TimeProvider? clock = null,
    Worktrees.AgentTreeRooms? treeRooms = null,
    FlowLegTools? legTools = null) : IFlowAdvisorRunner
{
    /// <summary>The directory under the asking step's own that holds its advices, one numbered directory for each.</summary>
    public const string AdviceDirectoryName = "advice";

    /// <summary>The copies of the main tree's HEAD the advices read (<see cref="AdvisorCopies"/>).</summary>
    private readonly AdvisorCopies _copies = new(worktrees, fileSystem, harnessOutput);

    /// <summary>Held while an advice's number is chosen and its directory made, so two askings at once never take one number.</summary>
    private static readonly Lock Numbering = new();

    /// <inheritdoc/>
    public async Task<FlowAdvice> AdviseAsync(FlowAdvisorCall call, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(call);

        // What the asking spends is counted from its turns as they come, so an asking a person's answer or a stop ends
        // part way still says what it had spent: that was spent, and the run's budget is charged with it.
        AgentRunSpend? spend = null;
        string? directory = null;

        try
        {
            return await AdviseAsync(call, made => spend = made, made => directory = made, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception stopped) when (cancellationToken.IsCancellationRequested && KnownCauses.StoppedWithoutDefect(stopped))
        {
            // A stop that is no defect (KnownCauses.StoppedWithoutDefect), read as what it began as - never by the type it was
            // raised together with more as - answered as every asking a stop ended is, by the advisor and by the engine alike
            // (FlowAdvice.OfStop), with what it had spent.
            return SpentBy(FlowAdvice.OfStop(stopped, directory), spend);
        }
        catch (Exception failed) when (directory is not null && FlowAdvice.OfFailure(failed, directory) is { } failing)
        {
            // Whatever it met once its directory was made - a record of the run that does not read, a prompt that does not
            // fill, the advisor's own run, a place it could not see past once it may have spent - is read as every failed asking
            // is, by the advisor and by the engine alike (FlowAdvice.OfFailure): no advice obtained, with where the asking's
            // records are and what it had spent, which the engine charges and records before it raises a place among it. A
            // defect of this tool's is none of it: raised as it is, for the session to end 70.
            return SpentBy(failing, spend);
        }
        finally
        {
            call.Left.Ended(directory);
        }
    }

    /// <summary>
    /// <paramref name="advice"/> with what the asking spent, as its count says it: the dollars counted, why the rest is not
    /// known where a turn's cost could not be counted, and the tokens - nothing where no turn was reported.
    /// </summary>
    /// <param name="advice">The advice.</param>
    /// <param name="spend">The asking's count; null where none was made.</param>
    private static FlowAdvice SpentBy(FlowAdvice advice, AgentRunSpend? spend)
        => spend?.Spent is { } spent
            ? advice with { Usd = spent.Dollars.Counted, Tokens = spent.Tokens, Uncounted = spent.Dollars.Uncounted, CutShort = spent.Dollars.Uncounted is not null && !spend.Unpriced }
            : advice;

    /// <summary>The asking itself, saying the count of its spend and its directory as each is made, for an ending part way to read them.</summary>
    /// <param name="call">The asking.</param>
    /// <param name="counting">Told the count of what the asking spends, once it is made.</param>
    /// <param name="made">Told the advice's own directory, once it is made.</param>
    /// <param name="cancellationToken">Ends the asking.</param>
    private async Task<FlowAdvice> AdviseAsync(FlowAdvisorCall call, Action<AgentRunSpend> counting, Action<string> made, CancellationToken cancellationToken)
    {
        var (place, context) = await FlowStepRunners.PlaceOf(call.Place, () => $"the advisor asked question '{call.QuestionId}' is", contextLoader, platform, cancellationToken).ConfigureAwait(false);
        var layout = OrchestratorLayout.Of(context.Layout, place.Run);
        var files = WorkflowNamedFiles.OfRun(fileSystem, platform.PathComparison, layout);

        // The advisor's own definition, read as the definition's check reads it - the file the orchestrator names, which
        // the check holds to be there; a remote workflow's from the run's own copy. Its
        // prompt was read where the question was raised, and is handed in the call (FlowAdvisorCall.Prompt).
        var (definition, problems) = AgentDefinitionParser.Parse(files.ReadText(context.Layout, call.Workflow, $"agents/{call.Advisor.Agent}.md", "an agent definition"), call.Advisor.Agent);

        if (problems.Count > 0 || definition is null)
        {
            throw new HarnessException(HarnessExit.ConfigInvalid, $"agents/{call.Advisor.Agent}.md does not read: {string.Join("; ", problems)}");
        }

        if (AgentProviders.Resolve(context.Config) is not { Providers: { } providers })
        {
            return Unasked("the configuration's agent providers do not resolve, so the advisor has no model to run on");
        }

        // An advisor an earlier session asked the same that answered is not asked again: looked for before anything a new
        // asking needs is.
        var advices = Path.Combine(layout.InstanceDirectory(fileSystem, call.Instance, call.Agent), AdviceDirectoryName);

        if (await AnsweredBeforeAsync(advices, call, providers, context, cancellationToken).ConfigureAwait(false) is { } answered)
        {
            return answered;
        }

        var resolution = AgentResolution.Of(providers, call.Advisor.Tier, call.Advisor.Model, call.Advisor.Effort, call.Advisor.EffortByModel, call.Advisor.Client, definition);

        if (resolution is null)
        {
            return Unasked("the advisor has no model to run on: name a tier or a model on it, or a tier under defaults.agentTier");
        }

        var launch = new ReasonLaunch(fileSystem, keys, updates, isolation);
        var refusedKeys = new FlowRefusedKeys(fileSystem, store, clock ?? TimeProvider.System);

        // An asking ended meanwhile - its session is making its way out - reads no more of the run: what it would meet of the
        // run's owner then is the letting go's to meet and to say, never one more place of the session's.
        cancellationToken.ThrowIfCancellationRequested();
        var session = owner.Live(layout);
        var order = launch.Order(providers, resolution, context.Layout, refusedKeys: refusedKeys.Of(layout, session));

        // The advisor only reads, so a Claude Code its order starts is only found: one that is not there, or is too old,
        // is why no advice was obtained where the entry that would serve first needs it - and only passed over where a
        // later entry does - and installing or updating it is a run's step's or a side-task's to do.
        var program = await launch.ProgramAsync(context.Layout, providers, order, Agents.ClaudeCode.ClaudeCodeAsker.Run(" (the run's advisor)"), change: false, cancellationToken).ConfigureAwait(false);

        if (program.Refusal is { } notFound)
        {
            return Unasked(notFound.Message);
        }

        order = program.Order;

        // The asking step's agent decides where the advice works: its tree - at the path its record resolves, as every
        // launch's is, an agent that only reads having one of its own as every agent has - else the advice's own work
        // directory; the advice only reads either way, its own work directory the one place it writes. In the tree of an
        // agent that only reads it reads of the main checkout what a step at a named commit does, the run's records and the
        // legs' logs: it holds nothing of the main tree, whose files a fold may write while it advises, and the commit that
        // tree stands at says the rest. The tree is never brought to the main checkout's HEAD here, and no step's start brings it elsewhere while
        // the advice runs: the engine holds read on it for the advice until the loop has read its end (Advising.Ended), or lets it go once it has read the bound's passing first (FlowClaims.OfAdvice). Its records sit under the asking step's own directory, whichever agent it names, in
        // the next number after the advices that directory holds already: a session before this one may have left some.
        var working = call.Agent;
        var agentRecord = working is null ? null : store.ReadAgent(layout, working);

        var directory = call.Left.Make(fileSystem, advices, new FlowAdviceAsked(1, call.QuestionId, call.Idea?.Place), made, cancellationToken);
        var workspace = launch.Workspace(agentRecord, context.Layout, Path.Combine(directory, OrchestratorLayout.WorkDirectoryName), layout, store.MadeAt(layout));

        // An agent whose step met what stops it before its first launch has no tree yet, though its record names the place: it is advised as a step that works in no tree is.
        if (workspace.Worktree is { } itsTree && !fileSystem.IsDirectoryOrUnlooked(itsTree))
        {
            agentRecord = null;
            workspace = launch.Workspace(null, context.Layout, Path.Combine(directory, OrchestratorLayout.WorkDirectoryName), layout, store.MadeAt(layout));
        }

        var at = agentRecord is { Reads: true } ? agentRecord.Base : null;
        string? reads = null;
        string? unread = null;
        IReadOnlyList<string> changed = [];

        // A step that works in no agent's tree is advised over a copy of the main tree's HEAD, which no fold writes; a commit
        // step's own question over the live main checkout, held for it (FlowClaims.OfAdvice).
        await using var copy = workspace.Worktree is null && !FlowClaims.AdvisedOnMain(TypeOf(layout, call))
            ? await CopyAsync().ConfigureAwait(false)
            : null;

        if (copy is not null)
        {
            workspace = workspace with { Worktree = copy.Path, WorkingDirectory = copy.Path, OnlyReads = true };
        }
        else if (workspace.Worktree is null)
        {
            reads ??= $"The main checkout, '{Output.ReportText.Printable(workspace.MainCheckout)}', as it stands, with its changes in no commit.";
        }

        async Task<AdvisorCopies.Held?> CopyAsync()
        {
            var main = context.Layout.MainCheckoutRoot;

            // What it is held to where no copy can be made: the run's records and the legs' logs, never the live main checkout.
            at = "HEAD";
            Worktrees.TreeRoomShort? lacks = null;

            try
            {
                if (await gitClient.GetStatusAtHeadAsync(main, [], cancellationToken).ConfigureAwait(false) is not (var entries, { } head))
                {
                    throw new HarnessException(HarnessExit.Refused, "the main checkout has no commit yet");
                }

                changed = [.. entries.SelectMany(change => change.Paths).Select(path => path.Quoted).Distinct(StringComparer.Ordinal)];
                var held = await _copies.TakeAsync(
                    layout,
                    main,
                    head,
                    treeRooms is null ? null : async (place, stop) =>
                    {
                        var asked = await treeRooms.ForACopyAsync(context, layout.Name, "advisor", place, head, "the copy the advisor reads", why => harnessOutput.Warn("advisor", why), stop).ConfigureAwait(false);
                        lacks = asked.Short;
                        return asked;
                    },
                    cancellationToken).ConfigureAwait(false);

                at = head;
                reads = $"The main tree at commit {Output.ReportText.Commit(head)}, in your working directory. ";
                return held;
            }
            catch (HarnessException ex) when (KnownCauses.Answerable(ex) && ex.Untold is null)
            {
                harnessOutput.Warn("advisor", $"question '{call.QuestionId}' of '{call.Spelling}' is advised without the repository's files: {Output.ReportText.Sentence(ex.Message)}");
                // Who holds the room is told to the person alone, above: the recommendation's words are given to an advisor too.
                unread = lacks is null ? ex.Message : $"there is no room for one on the disk, where {lacks.Unnamed}";
                reads = $"No file of the repository, as no copy of its HEAD could be made: {Output.ReportText.Sentence(unread)} Say in your answer that you could not look.";
                fileSystem.WriteAllTextAtomic(Path.Combine(directory, ReadingFileName), $"it read no file of the repository: {unread}", cancellationToken);
                return null;
            }
        }

        var ground = AgentStepGround.Of(
            context.Config,
            definition,
            new WorkflowStep { Name = "advisor", Type = "reason", Commit = at },
            workspace,
            webSearchGiven: false,
            await launch.HiddenAsync(context.Config, context.Layout, cancellationToken).ConfigureAwait(false),
            readsOnly: true);

        if (copy is not null)
        {
            // Named as its tools would name them: one it may not read is counted alone.
            var places = Agents.Runtime.DecidedPlaces.On(fileSystem, platform, ground);
            // An untracked directory is one path, ended by its separator: a rule of what lies beneath it never matches it, so a name in it is asked.
            var named = changed.Where(path => places.Read(Path.Combine(copy.Path, path.EndsWith('/') ? $"{path}any" : path)).Full is not null).ToList();
            var untold = changed.Count == named.Count ? string.Empty : $"{(named.Count == 0 ? string.Empty : ", and ")}{Output.ReportText.Counted(changed.Count - named.Count, "path")} you may not read";
            reads += changed.Count == 0
                ? "Every change in the main checkout is committed."
                : $"The main checkout holds changes in no commit, which you cannot read; where your answer rests on one, say so: {(named.Count == 0 ? string.Empty : Output.Names.All(named))}{untold}.";
        }

        // What it tests is what it reads: of a commit's copy the same commit, in a worktree of its own; of a tree that may hold changes in no commit, the
        // legs' own copy of that tree; and nothing where it reads no tree.
        var tests = await TestsAsync().ConfigureAwait(false);
        await using var tested = tests.Tests;

        if (tests.Legs is not null)
        {
            ground = tests.Ground;
        }

        async Task<(AdvisorTests? Tests, AgentLegs? Legs, AgentPolicyGround Ground, string? Told, HeldTime? Held)> TestsAsync()
        {
            if (legTools is null || context.Config.Legs.Count == 0 || unread is not null)
            {
                return (null, null, ground, null, null);
            }

            var aside = ground with { TestsAside = true };
            var held = new HeldTime(clock ?? TimeProvider.System);
            var tree = copy is null ? workspace.Worktree ?? workspace.MainCheckout : AdvisorTests.Place(layout);
            var code = copy is null ? $"'{Output.ReportText.Printable(tree)}' as it stands, with its changes in no commit" : $"commit {Output.ReportText.Commit(at!)}";
            var made = new AdvisorTests(
                legTools,
                worktrees,
                treeRooms,
                fileSystem,
                platform,
                harnessOutput,
                clock ?? TimeProvider.System,
                new AdvisorTestGround(
                    new FlowLegToolsGround(context, tree, LocalCopy: copy is null, aside, directory, layout.CommittedDirectory, $"the advisor asked question '{call.QuestionId}'", "advisor", RedLogs: true) { Scratch = copy is not null, Listings = layout.ListedDirectory },
                    copy is null ? null : at,
                    code,
                    layout.Name,
                    context.Layout.MainCheckoutRoot,
                    held,
                    call.Waits));

            AgentLegs? legs = null;

            try
            {
                legs = await made.LegsAsync(cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                if (legs is null)
                {
                    await made.DisposeAsync().ConfigureAwait(false);
                }
            }

            return legs is null ? (null, null, ground, null, null)
                : (made, legs, aside, $"## What you may test\n\nLook first at what the run's records and its legs' logs already show. Only where they do not answer, ask for a tree with {Agents.Runtime.AgentTools.RequestTestTree}, find the tests with {AgentLegCalls.ListTestsToolName} and run the few that answer with {AgentMeasureSupport.ToolName}. They test {code}. The run says itself which tests you ran and what each came to.", held);
        }

        // The advisor advises on any machine: a launch that starts Claude Code's process starts it inside the mechanism,
        // or with none where this machine has none, said as it starts; one on an API client starts none, and nothing is
        // probed. A repository's own definition that gives it run is given the leg tools, which refuse what they cannot
        // isolate under required.
        using var isolated = await launch.IsolationAsync(context.Config, ground, context.Layout, directory, order, cancellationToken).ConfigureAwait(false);

        // What the run stored of the asking step, rendered as a continuation record renders a step and within the
        // same bounds - the question's own record, read by {question.record}; for the run's own question, which no step
        // asked, the run's facts as its status gives them.
        call = call with
        {
            Record = call.Record ?? (call.Instance == FlowQuestions.RunsOwn
                ? FactsOf(layout)
                : await RecordOfAsync(layout, call, directory, ground, cancellationToken).ConfigureAwait(false)),
        };

        var prompt = PromptOf(files, context.Layout, call, new RedHands(fileSystem, platform, layout, directory, ground), (reads, tests.Told) switch
        {
            (null, null) => null,
            ({ } read, null) => $"## What you read of the repository\n\n{read}",
            (null, { } test) => test,
            ({ } read, { } test) => $"## What you read of the repository\n\n{read}\n\n{test}",
        });

        // The advice's records and its own conversations are its directory's, named on the request, so no path is
        // spelt of an agent the asking step does not name: the request's agent is the asking step's, or the advisor's
        // own definition where the step names none, and names no directory either way.
        var request = new AgentStepRequest(
            call.Run,
            working ?? call.Advisor.Agent,
            $"{call.Instance}/{AdviceDirectoryName}/{Path.GetFileName(directory)}",
            Attempt: 1,
            call.Advisor.Agent,
            Provider: null,
            resolution.Serving.Client,
            call.Advisor.Tier,
            resolution.Serving.Model,
            call.Advisor.Effort,
            Fallback: null,
            definition.Prompt,
            prompt,
            ResumeTemplate: null,
            workspace,
            OutputOf(call),
            Conversation: null,

            // The advice is held to its own definition's bounds alone, never to what is left of the run's budget:
            // whether one is begun past its reserve is the coordinator's to say, and what the advice spends is counted in
            // the run's spend all the same.
            new AgentLimits(
                definition.MaxTurns,
                definition.MaxBudgetUsd,
                definition.MaxMinutes is { } minutes ? TimeSpan.FromMinutes(minutes) : null,
                definition.StallSeconds,
                place.Definition.HandoffSeconds) { Held = tests.Held },
            Mask: launch.Mask(context.Layout, providers))
        {
            Ground = ground,
            Isolation = isolated,
            Legs = tests.Legs,
            Credential = order.FirstOrDefault(entry => entry.Usable)?.Credential,
            Withheld = [.. providers.Appointed().Select(appointed => appointed.Name)],
            Order = order,
            RefusedKeys = refusedKeys.RecordingIn(layout, session),
            Retries = call.Advisor.Retries,
            BackoffSeconds = call.Advisor.BackoffSeconds,
            Program = program.Program,
            ProgramVersion = program.Version,
            RecordDirectory = directory,
            SessionsDirectory = Path.Combine(directory, OrchestratorLayout.SessionsDirectoryName),
        };

        var spend = new AgentRunSpend(providers, resolution.Serving.Model);
        counting(spend);

        // A commit step's advisor reads the live main checkout, which a fold may change meanwhile: one at work as it began, or one let through while it waited for room.
        // Kept before it starts, so an advice a crash left is held to it too.
        if (workspace.Worktree is null && FlowClaims.AdvisedOnMain(TypeOf(layout, call)))
        {
            LegTreeStand.Keep(fileSystem, directory, await LegTreeStand.OfAsync(gitClient, workspace.MainCheckout, cancellationToken).ConfigureAwait(false));
        }

        var result = await runner.RunAsync(request, spend, cancellationToken).ConfigureAwait(false);

        var reading = await ReadingInAsync(directory, workspace.MainCheckout, cancellationToken).ConfigureAwait(false);

        if (result.Problem() is { } wrong)
        {
            return NotObtained($"the advisor answered a result that does not hold together: {wrong}");
        }

        var advice = AdviceOf(result, call);

        return advice is null
            ? NotObtained(result.Error ?? "the advisor's run ended without an answer")
            : SpentBy(advice with { Model = result.Model, Directory = directory, Tests = TestsIn(directory, context), Reading = reading }, spend);

        FlowAdvice NotObtained(string why)
            => SpentBy(new(Answer: null, Why: null, Text: null, Model: result.Model, Directory: directory, NotObtained: why), spend);

        // Before the advice has a directory or a model, nothing was made and nothing spent.
        static FlowAdvice Unasked(string why)
            => new(Answer: null, Why: null, Text: null, NotObtained: why);
    }

    /// <summary>The tests an advice ran, by the records its directory keeps of them; null where it is given none to run.</summary>
    private IReadOnlyList<FlowAdviceTest>? TestsIn(string directory, HarnessContext context)
        => legTools is null || context.Config.Legs.Count == 0 ? null : AdvisorTests.Ran(fileSystem, directory);

    /// <summary>What an advice's directory says it was asked for, written before its advisor is asked: <see cref="FlowAdviceAsked"/>.</summary>
    public const string AskedFileName = "asked.json";

    /// <summary>What an advice's directory says is to be known of what its advisor read (<see cref="FlowAdvice.Reading"/>); none where there is nothing.</summary>
    public const string ReadingFileName = "reading.txt";

    /// <summary>
    /// What is to be known of what the advisor of the advice in <paramref name="directory"/> read; null where there is nothing.
    /// Where it read the live main checkout, that is held once to how it stood before the advisor started
    /// (<see cref="LegTreeStand.Keep"/>): as the advisor ends, or as an advice a crash left is read back.
    /// </summary>
    /// <param name="directory">The advice's directory.</param>
    /// <param name="main">The main checkout.</param>
    /// <param name="cancellationToken">Stops the reading.</param>
    private async Task<string?> ReadingInAsync(string directory, string main, CancellationToken cancellationToken)
    {
        var reading = Path.Combine(directory, ReadingFileName);
        var stood = LegTreeStand.FileIn(directory);

        if (fileSystem.StandsAtNameOrUnlooked(stood))
        {
            if (!(await LegTreeStand.OfAsync(gitClient, main, cancellationToken).ConfigureAwait(false) is { } stands && stands.HoldsAs(LegTreeStand.Read(fileSystem, directory))))
            {
                fileSystem.WriteAllTextAtomic(reading, "the main checkout changed while it advised, or git could not say that it did not: it may have read files as they were before", cancellationToken);
            }

            // Said, or nothing to say: what changes from here on is no matter of this advice.
            fileSystem.DeleteFile(stood);
        }

        return fileSystem.IsFileOrUnlooked(reading) ? fileSystem.ReadAllText(reading) : null;
    }

    /// <summary>
    /// The advice of the newest asking for the very thing <paramref name="call"/> asks - its question's recommendation, or the
    /// weighing of one idea - whose advisor answered, whether the run was charged for it or not; null where none did. What it
    /// spent is said where its question does not say it yet. Whether one is charged is the engine's, whose measure says which
    /// are (<see cref="FlowStepAdvice.Charged"/>), and what the others spent is counted as the run is taken up (<see cref="IFlowAdvisorRunner.LeftAsync"/>).
    /// </summary>
    /// <param name="advices">The directory that holds the asking step's advices.</param>
    /// <param name="call">The asking.</param>
    /// <param name="providers">The providers whose prices the turns are counted at.</param>
    /// <param name="context">The repository, whose legs it may have tested.</param>
    /// <param name="cancellationToken">Stops the reading.</param>
    private async Task<FlowAdvice?> AnsweredBeforeAsync(string advices, FlowAdvisorCall call, AgentProviders providers, HarnessContext context, CancellationToken cancellationToken)
    {
        foreach (var directory in call.Left.Of(fileSystem, advices, call.QuestionId, call.Idea?.Place).Reverse())
        {
            try
            {
                if (ResultIn(directory) is { } result && result.Problem() is null && AdviceOf(result, call) is { } read)
                {
                    var advice = read with { Model = result.Model, Directory = directory, Tests = TestsIn(directory, context), Reading = await ReadingInAsync(directory, context.Layout.MainCheckoutRoot, cancellationToken).ConfigureAwait(false) };
                    return call.Charged.Contains(directory, StringComparer.Ordinal) ? advice : SpentBy(advice, SpendIn(directory, providers));
                }
            }
            catch (Exception failed) when (KnownCauses.Unplaced(failed) || failed is JsonException)
            {
                // It answers nothing that can be read: the advisor is asked.
            }
        }

        return null;
    }

    /// <inheritdoc/>
    async Task<IReadOnlyList<FlowAskingLeft>> IFlowAdvisorRunner.LeftAsync(FlowRunPlace? place, IReadOnlyList<(string Instance, string? Agent)> steps, IReadOnlySet<string> said, FlowAdvicesLeft left, CancellationToken cancellationToken)
    {
        List<FlowAskingLeft> found = [];

        try
        {
            var (run, context) = await FlowStepRunners.PlaceOf(place, () => "what the advisor spent is", contextLoader, platform, cancellationToken).ConfigureAwait(false);
            var layout = OrchestratorLayout.Of(context.Layout, run.Run);

            if (AgentProviders.Resolve(context.Config) is not { Providers: { } providers })
            {
                throw new HarnessException(HarnessExit.ConfigInvalid, "the configuration's agent providers do not resolve, so nothing prices them");
            }

            foreach (var (instance, agent) in steps)
            {
                var (asked, unread) = left.Every(fileSystem, Path.Combine(layout.InstanceDirectory(fileSystem, instance, agent), AdviceDirectoryName));
                found.AddRange(unread.Where(one => !said.Contains(one.Directory)).Select(one => new FlowAskingLeft(instance, null, Unread(one.Directory, null, agent, one.Why))));
                found.AddRange(asked.Where(one => !said.Contains(one.Directory)).Select(one => new FlowAskingLeft(instance, one.Asked.Question, SpentIn(one.Directory, one.Asked.Idea, agent, providers))));
            }
        }
        catch (Exception failed) when (KnownCauses.Unplaced(failed) || KnownCauses.Answerable(failed))
        {
            // What was read is counted; the rest is left on the disk as it was, for the next session that takes the run up.
            harnessOutput.Warn("advisor", $"what advices an earlier session left cost is not all counted yet: {HarnessException.CauseOf(failed)}");
        }

        return found;

        FlowAsking SpentIn(string directory, int? idea, string? agent, AgentProviders providers)
        {
            try
            {
                var spent = SpentBy(new FlowAdvice(null, null, null), SpendIn(directory, providers));
                return new(directory, idea, spent.Usd, spent.Tokens, spent.Uncounted, agent, ResultIn(directory)?.Model);
            }
            catch (Exception failed) when (KnownCauses.Unplaced(failed) || failed is JsonException)
            {
                return Unread(directory, idea, agent, HarnessException.CauseOf(failed));
            }
        }

        static FlowAsking Unread(string directory, int? idea, string? agent, string why) => new(directory, idea, Uncounted: $"its records do not read: {why}", Agent: agent);
    }

    /// <summary>How the advisor's run in <paramref name="directory"/> ended; null where it did not.</summary>
    /// <param name="directory">The advice's directory.</param>
    private AgentRunResult? ResultIn(string directory)
    {
        var file = Path.Combine(directory, AgentRunner.ResultFileName);
        return fileSystem.IsFileOrUnlooked(file) ? JsonStateFile.Read<AgentRunResult>(fileSystem, file) : null;
    }

    /// <summary>What the advisor's run in <paramref name="directory"/> spent, counted again from its stored stream as an attempt a crash cut off is.</summary>
    /// <param name="directory">The advice's directory.</param>
    /// <param name="providers">The providers whose prices the turns are counted at.</param>
    private AgentRunSpend SpendIn(string directory, AgentProviders providers)
    {
        var spend = new AgentRunSpend(providers, serving: null);

        foreach (var happened in store.ReadStepStream(directory))
        {
            _ = spend.EmitAsync(happened);
        }

        spend.LeftWithItsProcess();

        return spend;
    }

    /// <summary>
    /// The directory of a new advice, made: <c>advice/&lt;n&gt;/</c> under the asking step's own directory - where the one
    /// owner of where a step is kept finds it (<see cref="OrchestratorLayout.InstanceDirectory(IFileSystem, string, string?)"/>):
    /// under its key, or its dotted instance id in a run an earlier release began that kept it there - numbered one
    /// past the highest number already there, so an advice a session before this one left, or another step's question
    /// of the same step, is never written over.
    /// </summary>
    /// <param name="fileSystem">Lists those there, and makes it.</param>
    /// <param name="layout">The run's own paths.</param>
    /// <param name="instance">The asking step's instance.</param>
    /// <param name="agent">The agent it works as; null where it names none.</param>
    internal static string NextAdviceDirectory(IFileSystem fileSystem, OrchestratorLayout layout, string instance, string? agent)
    {
        var advices = Path.Combine(layout.InstanceDirectory(fileSystem, instance, agent), AdviceDirectoryName);

        return NextAdviceDirectory(
            fileSystem,
            advices,
            fileSystem.IsDirectoryOrUnlooked(advices)
                ? fileSystem.EnumerateDirectories(advices).Select(taken => FlowAdvicesLeft.NumberOf(taken) ?? 0).DefaultIfEmpty(0).Max()
                : 0);
    }

    /// <summary>
    /// The directory of a new advice in <paramref name="advices"/>, made: one past <paramref name="highest"/>, the highest
    /// number the asker knows there, and past any another asker made since.
    /// </summary>
    /// <param name="fileSystem">Looks at those there, and makes it.</param>
    /// <param name="advices">The directory that holds the step's advices.</param>
    /// <param name="highest">The highest number known there; 0 for none.</param>
    internal static string NextAdviceDirectory(IFileSystem fileSystem, string advices, int highest)
    {
        lock (Numbering)
        {
            string directory;

            do
            {
                highest++;
                directory = Path.Combine(advices, highest.ToString(CultureInfo.InvariantCulture));
            }
            while (fileSystem.IsDirectoryOrUnlooked(directory));

            fileSystem.CreateDirectory(directory);
            return directory;
        }
    }

    /// <summary>The asking step's type, as the run's record of it says; null for the run's own question, and where no record says it.</summary>
    /// <param name="layout">The run's own paths.</param>
    /// <param name="call">The asking.</param>
    private string? TypeOf(OrchestratorLayout layout, FlowAdvisorCall call)
        => call.Instance == FlowQuestions.RunsOwn ? null : store.ReadFlow(layout)?.Steps.FirstOrDefault(step => step.Instance == call.Instance)?.Type;

    /// <summary>
    /// What the run stored of the asking step, rendered as a continuation record renders a step - the question's own
    /// record, read by <c>{question.record}</c>: whole where it is one page, else its first page and how <c>read_result</c>
    /// gives the rest, from the advisor's own results - every advisor's alike, for every step is offered <c>read_result</c>.
    /// </summary>
    /// <param name="layout">The run's own paths.</param>
    /// <param name="call">The asking.</param>
    /// <param name="directory">The advice's own directory - the advisor's run's - whose work directory holds the record's copies and whose results hold it whole.</param>
    /// <param name="ground">The advisor's ground.</param>
    /// <param name="cancellationToken">Stops the laying of the record's pages.</param>
    private async Task<string?> RecordOfAsync(OrchestratorLayout layout, FlowAdvisorCall call, string directory, Agents.Policy.AgentPolicyGround ground, CancellationToken cancellationToken)
    {
        var work = new AgentContinuationWork(
            call.Spelling,
            [AgentContinuedStep.Read(fileSystem, call.Instance, call.Spelling, "done", layout.InstanceDirectory(fileSystem, call.Instance, call.Agent))],
            ChangedPaths: [],
            RedLegs: [],
            CutOff: false);

        return await new AgentContinuation(fileSystem, harnessOutput, clock ?? TimeProvider.System).RenderAsync(
            work,
            Path.Combine(directory, OrchestratorLayout.WorkDirectoryName),
            directory,
            ground,
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// The run's own question's record: the run's facts as <c>ask-orchestrator-status</c> gives them, from the records the
    /// engine wrote as it raised the question - how the run stands, what is running and waits, what is done and what is
    /// left, and when it may finish - for a question about the whole run's spending is weighed by what the run did and
    /// has still to do. Said plainly where the run's records hold no state yet.
    /// </summary>
    /// <param name="layout">The run's own paths.</param>
    private string FactsOf(OrchestratorLayout layout)
    {
        // The run's state is read with what its engine is doing, by the one path every reader of the two takes.
        if (OrchestratorService.EngineOf(store, owner, layout) is not { } read || store.ReadDefinition(layout) is not { } definition)
        {
            return $"(the run's records hold no state yet: '{layout.FlowFile}' or '{layout.DefinitionFile}' is not there)";
        }

        var facts = FlowStatus.Facts(
            FlowPlaced.Of(FlowPlaced.ForAModel(read.Flow), definition, layout),
            store.ReadFlowQuestions(layout),
            store.ReadFlowUpdates(layout),
            read.Engine,
            (clock ?? TimeProvider.System).GetUtcNow());

        return string.Join("\n", facts);
    }

    /// <summary>
    /// The advice the run's answer holds: its <c>answer</c> one of the question's - the schema refuses any other - with
    /// why and the text where the answer takes one.
    /// </summary>
    /// <param name="result">How the advisor's run ended.</param>
    /// <param name="call">The asking, whose answers the schema named.</param>
    private static FlowAdvice? AdviceOf(AgentRunResult result, FlowAdvisorCall call)
    {
        if (result.Status != AgentRunStatus.Completed || result.StructuredOutput is not { Length: > 0 } json || JsonDepth.ParseNode(json) is not JsonObject read)
        {
            return null;
        }

        string? Member(string name) => TextIn(read, name);

        if (call.Idea is not null)
        {
            return Member("outcome") is { } outcome && FlowAdviceWords.StateOf(outcome) is { } state
                ? new FlowAdvice(state == FlowIdea.Taken ? Member("answer") : null, Member("why"), Member("text"))
                {
                    Idea = new FlowIdeaWeighed(state, [.. (read["shown"] as JsonArray ?? []).Select(place => place is JsonValue value && value.TryGetValue<string>(out var text) ? text : null).OfType<string>()]),
                }
                : null;
        }

        var workaround = read["workaround"] is JsonObject quick
            ? new FlowWorkaround(TextIn(quick, "answer") ?? string.Empty, TextIn(quick, "does") ?? string.Empty, DaysIn(quick) ?? 0, TextIn(quick, "leaves") ?? string.Empty)
            : null;

        // A quick win that does not hold together - no days, nothing it leaves - is none, never the recommendation's to lose.
        return new FlowAdvice(
            Member("answer"),
            Member("why"),
            Member("text"),
            Days: DaysIn(read) is > 0 and var days ? days : null,
            Workaround: workaround?.Problem() is null ? workaround : null);

        static string? TextIn(JsonObject held, string name)
            => held[name] is JsonValue value && value.TryGetValue<string>(out var text) && !string.IsNullOrWhiteSpace(text) ? text : null;

        static decimal? DaysIn(JsonObject held)
            => held["days"] is JsonValue value && value.TryGetValue<decimal>(out var days) ? days : null;
    }

    /// <summary>The output the advice is held to: the engine's own schema (<see cref="FlowAdviceWords.SchemaOf"/>), and what that cannot say of it (<see cref="FlowAdviceWords.Problems"/>), sent back alike.</summary>
    /// <param name="call">The asking.</param>
    private static AgentOutput OutputOf(FlowAdvisorCall call)
        => new(call.QuestionId, FlowAdviceWords.SchemaOf(call).ToText(JsonStateFile.LineOptions)) { Holds = said => FlowAdviceWords.Problems(call, said) };

    /// <summary>
    /// The advisor's prompt, as the asking read it where the question was raised (<see cref="FlowAdvisorCall.Prompt"/>),
    /// filled with what it reads: the question - the step that asks, its kind, the problem as the engine states it, each
    /// answer with what it does, and what the run stored of the asking step - the inputs of the workflow it recommends for
    /// (the run's, or those the use that governs the asking step filled), the bar, the run's own values it reads, made
    /// where the question was raised (<see cref="FlowAdvisorPrompt.Values"/>), and each text the call names, read in the
    /// directory of the workflow that declares it. A text the call names none for is refused saying so, never read as
    /// nothing. Where what it reads of the run names a red entry's log, or was carried on from one, each is said as the advisor's own
    /// policy lets it be told, as a reason step's prompt says it (<see cref="RedHands.Told(FlowStepRun)"/>), the entries it hands kept
    /// where the advisor reads them; and why a value or an entry is not told is said after the prompt's words, and as a warning
    /// (<see cref="RedHands.Said"/>).
    /// </summary>
    /// <param name="files">Reads the files the workflow names.</param>
    /// <param name="layout">The repository's layout.</param>
    /// <param name="call">The asking.</param>
    /// <param name="hands">How the advisor's conversation is handed red entries.</param>
    /// <param name="reads">What of the repository it reads, where the asking step works in no agent's tree, and what it may test: said after the prompt's words; null where there is neither.</param>
    private string PromptOf(WorkflowNamedFiles files, HarnessLayout layout, FlowAdvisorCall call, RedHands hands, string? reads)
    {
        var template = call.Prompt.Text
            ?? throw new HarnessException(HarnessExit.ConfigInvalid, $"the advisor's prompt '{call.Advisor.Prompt}' was not read where question '{call.QuestionId}' was raised: the run reads no workflow files");

        const string Key = "prompt";

        // A text of a name the workflow around the question declares none of is refused for what it is, as the run's own with
        // no name is: before anything of the placeholder that reads it is read, and where it is read - the run looked at too.
        const string Beyond = ", and the run declares none either";

        string? Undeclared(string name)
            => call.Texts?.ContainsKey(name) is true ? null : call.Workflow;

        // A text the workflow declares, read live from its file, as the engine reads one.
        FlowExpression.PathRead Text(FlowExpression.Path path)
        {
            FlowRefusedReads.Refuse(path, Undeclared, Beyond);

            var name = path.Steps[0].Key!;
            var text = call.Texts![name];

            return new(FlowValue.Of(files.ReadText(layout, text.Workflow, text.File, $"the text '{name}'")), 1);
        }

        var fill = new FlowPromptFill(
            template,
            path => FlowPromptRoots.Advisor.Read(path, given => given.Root switch
            {
                "question" => QuestionOf(call),
                "input" => new(FlowValue.Of(call.Inputs), 0) { From = call.InputsFrom },
                "recommendations" => new(FlowValue.Of(call.Bar), 0),
                FlowRefusedReads.TextRoot => Text(given),
                FlowRunValues.Root => call.Prompt.Values.Read(given),
                _ => throw new UnreachableException($"the advisor's prompt is given '{given.Root}', and nothing reads it."),
            }),
            _ => null,
            expression => FlowRefusedReads.Checked(expression, Undeclared, Beyond));
        var values = new List<string>();
        var pieces = fill.Fill(values, out var problem) ?? throw new HarnessException(HarnessExit.ConfigInvalid, problem!);
        var fills = new Dictionary<string, FlowPromptFilled>(StringComparer.Ordinal);

        if (fill.Retold(new RedLogs(call.Reds)) is { } closed)
        {
            fills[Key] = closed;
        }

        var told = hands.Told(fills, new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal) { [Key] = values }, call.Reds);

        return RedHands.Said(
            $"{FlowTemplate.Joined(told.Prompts.GetValueOrDefault(Key) ?? pieces).TrimEnd()}{(reads is null ? string.Empty : $"\n\n{reads}")}\n\n{FlowAdviceWords.After(call)}",
            [.. hands.Keep(told.Reds), .. told.Untold.GetValueOrDefault(Key) ?? []],
            why => harnessOutput.Warn("advisor", $"question '{call.QuestionId}' of '{call.Spelling}': {why}"));
    }

    /// <summary>
    /// One of the question's texts, as the advisor's prompt reads it: the step that asks, its kind, the problem as the
    /// engine states it with what was tried and what the answer changes, each answer with what it does, and what the
    /// run stored of the asking step - the path's own walker reading each member, the problem with where it came from.
    /// </summary>
    /// <param name="call">The asking.</param>
    private static FlowExpression.PathRead QuestionOf(FlowAdvisorCall call)
    {
        var after = (call.Tried is { Length: > 0 } tried ? $"\nTried: {tried}" : string.Empty) + (call.Means is { Length: > 0 } means ? $"\nMeans: {means}" : string.Empty);
        var question = new JsonObject
        {
            ["step"] = call.Spelling,
            ["kind"] = call.Kind,
            ["problem"] = call.Problem + after,
            ["answers"] = string.Join("\n", FlowAdviceWords.Answers(call).Select(option => $"- {option.Said()}{(option.Text ? " (takes a text)" : option.TextOptional ? " (may take a text)" : string.Empty)}")),
            ["record"] = call.Record ?? string.Empty,
        };

        return new(FlowValue.Of(question), 0)
        {
            From = call.ProblemFrom is { } from ? new Dictionary<string, FlowOrigin>(StringComparer.Ordinal) { ["problem"] = FlowOrigin.Followed(from, after) } : null,
        };
    }
}
