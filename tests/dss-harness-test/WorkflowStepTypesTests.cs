using System.Text.Json.Nodes;
using DssHarness.Core.Anchors;
using DssHarness.Core.Configuration;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Results;
using DssHarness.Core.Schemas;

namespace DssHarness.Tests;

/// <summary>
/// The table of step types: each type mapped to the service it calls, what a step of it holds while it runs, and
/// the limit it counts against - the one table the engine's switch reads, so that no other code says what a type
/// does.
/// </summary>
public sealed class WorkflowStepTypesTests
{
    /// <summary>Every type maps to the service the plan's table names it, one for one, in the order the help lists them.</summary>
    [Fact]
    public void EveryTypeMapsToTheServiceItCalls()
    {
        var calls = WorkflowStepTypes.All.Select(type => (type.Type, type.Calls)).ToList();

        Assert.Equal(
            [
                ("orient", "OrientRunner: FlowCheckout over IGitClient and GitRemotes, LegSelection.Resolve, TestInvocationResolver, UnshardedLegs, AnchorCitationService.RootsOf, CiSettings.Unset, MutationService.Declares, OrchestrationRules.OpenAgents, TreeHolders"),
                ("graphify-codebase", "GraphifyCodebaseRunner: ICodebaseGraphService.SyncAsync over IGitClient, CodeGraphExtractors and CodeGraphLinker, through OrchestrationStore"),
                ("reason", "IAgentClient; a read-only one that begins work first makes its agent (IAgentService.CreateAsync, a tree of its own), and each brings that tree to the main checkout's HEAD, or to the commit it names (IAgentService.ReadyAsync)"),
                ("build", "BuildStepRunner: IBuildLegs over LegRunService, IAgentIsolation.ForExecutionAsync"),
                ("test", "TestStepRunner: ITestLegs over LegRunService, IAgentIsolation.ForExecutionAsync, RedProof over ItemChanges, RerunTree and IBuildLegs"),
                ("run", "RunStepRunner: IRunnerLegs over LegRunService, HarnessConfig.WritingRunners, IAgentIsolation.ForExecutionAsync"),
                ("check-mutations", "SweepStepRunner: IMutationLegs through MutationService, over LegRunService, IAgentIsolation.ForExecutionAsync"),
                ("shard-form", "ShardFormStepRunner: ITestLegs over LegRunService, FlowShards, ShardForms, IConfigStore, IAgentIsolation.ForExecutionAsync"),
                ("create-agent", "CreateAgentRunner: IAgentService.CreateAsync, SeedAsync and DeleteAsync, FlowIssues"),
                ("fold", "FoldStepRunner: IAgentService.FoldAsync held to its dry run, FoldLedger, FoldWithin, ItemChanges"),
                ("delete-agent", "DeleteAgentStepRunner: IAgentService.DeleteAsync held to its dry run, FoldLedger, FoldWithin, ItemChanges, RerunTree.TakeAwayAsync"),
                ("refresh", "RefreshStepRunner: IAgentService.RefreshAsync, ItemChanges"),
                ("rebase", "RebaseStepRunner: IAgentService.RebaseAsync, ItemChanges"),
                ("validate-plan", "PlanCheckRunner: PlanValidator with FlowRunPaths over IPathBudget.Check and CopyPathBudget, PlanSubmodules"),
                ("anchor-balance", "AnchorBalanceStepRunner: IAnchorBalanceService.CheckAsync, AnchorBalanceReport.HeldTo, AnchorBalanceReport.LettingWaiting, AnchorReports.BalanceFindings"),
                ("anchor-citations", "AnchorCitationsStepRunner: IAnchorCitationService.CheckAsync, AnchorCitationReport.HeldTo, AnchorCitationReports.Line"),
                ("class-closure", "ClassClosureStepRunner: ClassClosureRules over IAgentService.FoldAsync (dry), FoldLedger, AgentStreamCalls, AgentMeasureSupport.RecordOf, CodebaseGraphService.ReadOnlyAsync, ArmListingReader.DeclaredArmsAsync, IGitClient.CountTouchesAsync, AgentValuePlaces.In"),
                ("route-findings", "RouteFindingsStepRunner: FlowClosureLedgerFile over OrchestrationStore"),
                ("review-delta", "ReviewDeltaStepRunner: IGitClient.ListNamesChangedBetweenAsync, ICodebaseGraphService.CompareAsync, OrchestrationStore.ReadAgent"),
                ("ci-read", "CiReadStepRunner: ICiLegsService.CheckAsync over GhCiJobSource and GhProcess"),
                ("ci-wait", "CiWaitStepRunner: ICiChecksService over GhCiJobSource and GhProcess, ICiLegsService.ClassifyRunAsync"),
                ("commit", "CommitStepRunner: FoldLedger.Owed, CommitTemplate, IGitPublisher over IGitClient.RunWithinAsync and RunWithHooksAsync, IAgentIsolation.ForExecutionAsync"),
                ("push", "PushStepRunner: FlowCheckout, OrchestrationStore.ReadFolds, IGitPublisher.PushAsync over IGitClient.RunWithHooksAsync, IAgentIsolation.ForExecutionAsync"),
                ("pull-request", "PullRequestStepRunner: FlowCheckout, IGitPublisher over GhProcess"),
                ("pause", "the engine itself"),
            ],
            calls);
    }

    /// <summary>What a step of each kind holds while it runs: the claims of the plan's table, one for one.</summary>
    [Fact]
    public void WhatAStepOfEachKindHolds_IsTheTablesWithClaims()
    {
        var claims = WorkflowStepTypes.All.Select(type => (type.Type, string.Join(", ", type.ClaimsOf))).ToList();

        Assert.Equal(
            [
                ("orient", "read main"),
                ("graphify-codebase", "read main, read the agent's tree where in names one"),
                ("reason", "read main where it only reads and names no commit, write the tree of the agent it works in"),
                ("build", "run(tree)"),
                ("test", "run(tree)"),
                ("run", "run(tree), write(tree) where its runner says writesTree"),
                ("check-mutations", "run(tree) where base names no commit"),
                ("shard-form", "write the agent's tree"),
                ("create-agent", "write main"),
                ("fold", "write main, write the agent's tree"),
                ("delete-agent", "write main, write the agent's tree"),
                ("refresh", "read main, write its target"),
                ("rebase", "write its target"),
                ("validate-plan", "read main"),
                ("anchor-balance", "read main"),
                ("anchor-citations", "read main"),
                ("class-closure", "read main, read the agent's tree where in names one"),
                ("route-findings", "read main"),
                ("review-delta", "read main"),
                ("ci-read", ""),
                ("ci-wait", ""),
                ("commit", "write main"),
                ("push", "the remote resource"),
                ("pull-request", "the remote resource"),
                ("pause", ""),
            ],
            claims);
    }

    /// <summary>
    /// The limits: reasoning counts against the reasoning agents, the five leg runners against the parallel
    /// processes, an agent's making takes a slot and its deletion gives the slot back, and every other kind counts
    /// against nothing. The leg runners are those the one list of them says.
    /// </summary>
    [Fact]
    public void WhatEachKindCountsAgainst()
    {
        var against = WorkflowStepTypes.All.Select(type => (type.Type, type.CountsAgainst)).ToList();

        Assert.Equal(
            [
                ("orient", null),
                ("graphify-codebase", null),
                ("reason", "maxReasoningAgents"),
                ("build", "maxParallelProcesses"),
                ("test", "maxParallelProcesses"),
                ("run", "maxParallelProcesses"),
                ("check-mutations", "maxParallelProcesses"),
                ("shard-form", "maxParallelProcesses"),
                ("create-agent", "an open-agent slot"),
                ("fold", null),
                ("delete-agent", "releases the open-agent slot"),
                ("refresh", null),
                ("rebase", null),
                ("validate-plan", null),
                ("anchor-balance", null),
                ("anchor-citations", null),
        ("class-closure", null),
        ("route-findings", null),
                ("review-delta", null),
                ("ci-read", null),
                ("ci-wait", null),
                ("commit", null),
                ("push", null),
                ("pull-request", null),
                ("pause", null),
            ],
            against);
        Assert.Equal(
            against.Where(type => type.CountsAgainst == "maxParallelProcesses").Select(type => type.Type).Order(StringComparer.Ordinal),
            WorkflowStepTypes.LegSteps.Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// A fold family request's refusal names its options in a step's words where a workflow wrote it: each option the
    /// command line takes, spelt as a key, is the key the step's table lists for it - every one of a fold's allow, and
    /// those a refresh and a rebase take - so one sentence of a rule reads right on either side.
    /// </summary>
    [Fact]
    public void TheFoldFamilysOptions_SpeltAsKeys_AreTheKeysItsStepsTake()
    {
        static IReadOnlyList<string> Keys(params string[] options) => [.. options.Select(option => OptionSpelling.Key.Spell(option)).Order(StringComparer.Ordinal)];

        Assert.Equal(
            [.. KeyDescription.Names(WorkflowStepTypes.AllowKeys).Order(StringComparer.Ordinal)],
            Keys(FoldAllowances.MergeOption, FoldAllowances.SettledOption, AnchorBatchRequest.NewOption, AnchorBatchRequest.AcceptLostOption, AnchorBatchRequest.AcceptOverOption));

        Assert.Equal(["all", "except", "merge", "stale"], Keys(RefreshRequest.AllOption, RefreshRequest.ExceptOption, RefreshRequest.StaleOption, FoldAllowances.MergeOption));
        Assert.Subset(WorkflowStepTypes.KeysOf(WorkflowStepTypes.Find("refresh")!).ToHashSet(StringComparer.Ordinal), Keys(RefreshRequest.AllOption, RefreshRequest.ExceptOption, RefreshRequest.StaleOption, FoldAllowances.MergeOption).ToHashSet(StringComparer.Ordinal));

        Assert.Equal(["merge", "settled"], Keys(FoldAllowances.MergeOption, FoldAllowances.SettledOption));
        Assert.Subset(WorkflowStepTypes.KeysOf(WorkflowStepTypes.Find("rebase")!).ToHashSet(StringComparer.Ordinal), Keys(FoldAllowances.MergeOption, FoldAllowances.SettledOption).ToHashSet(StringComparer.Ordinal));

        // On the command line, an option is its flag.
        Assert.Equal("--accept-lost", OptionSpelling.Flag.Spell(AnchorBatchRequest.AcceptLostOption));
    }

    /// <summary>
    /// Every type the plan lists an output for has a built-in schema the subset reads, holding the members the plan
    /// names and no other, so a path into a step of it is typed when the definition is loaded; a reason step's output is
    /// the schema file it names, and a type the plan lists none for - a create-agent, a refresh, a rebase - has none.
    /// </summary>
    [Fact]
    public void EveryBuiltInOutput_IsASchemaTheSubsetReads_HoldingTheMembersThePlanNames()
    {
        var outputs = WorkflowStepTypes.All
            .Select(type => (type.Type, Members: type.Output is { } output
                ? string.Join(", ", ((JsonObject)JsonNode.Parse(output)!["properties"]!).Select(member => member.Key))
                : null))
            .ToList();

        Assert.Equal(
            [
                ("orient", "branch, baseBranch, startCommit, hasRemote, onForge, hasLegs, legCount, anchors, issueTools, ciConfigured, hasMutations, legs, tests, unsharded, dirtyPaths, openAgents, inFlight, itemSizes"),
                ("graphify-codebase", "graph, view, commit, dirty, files, extracted, reused, removed, nodes, edges, edgeKinds, languages, skipped, notes, seconds"),
                ("reason", null),
                ("build", "passed, exitCode, verdicts, red, runDirectory, isolation"),
                ("test", "passed, exitCode, verdicts, red, runDirectory, isolation, older, onlyOlder, proof"),
                ("run", "passed, exitCode, verdicts, red, runDirectory, isolation"),
                ("check-mutations", "passed, exitCode, verdicts, red, runDirectory, isolation, swept, copy"),
                ("shard-form", "passed, exitCode, verdicts, red, runDirectory, isolation"),
                ("create-agent", null),
                ("fold", "written, deleted, registries, rows, lines"),
                ("delete-agent", "written, deleted, registries, rows, lines"),
                ("refresh", null),
                ("rebase", null),
                ("validate-plan", "ok, problems, items, existingTests, submodules"),
                ("anchor-balance", "passed, findings"),
                ("anchor-citations", "passed, findings"),
                ("class-closure", "passed, problems, hotspots, touches, untold, testsChanged, record"),
                ("route-findings", "rework, homeAudit, reopened"),
                ("review-delta", "first, commit, aspects, asks, left, untold, read"),
                ("ci-read", "passed, branch, matrixRan, legs, red"),
                ("ci-wait", "passed, commit, checks, red, pending, unsettled"),
                ("commit", "committed, sha, paths, ignored, submodules, isolation"),
                ("push", "pushed, remote, branch, sha, submodules, isolation"),
                ("pull-request", "number, url, created, submodules"),
                ("pause", "answer, text"),
            ],
            outputs);

        foreach (var type in WorkflowStepTypes.All.Where(type => type.Output is not null))
        {
            Assert.Empty(JsonSchemaSubset.SubsetProblems(JsonNode.Parse(type.Output!)!));
        }

        // A sweep's red legs each name the arm - none where the leg failed outside every arm - beside what every leg
        // step's say; a red leg's phase is none where no phase of it failed, and a run that placed no leg has no directory.
        var sweep = JsonSchemaSubset.Read(JsonNode.Parse(WorkflowStepTypes.Find("check-mutations")!.Output!)!);
        var test = JsonSchemaSubset.Read(JsonNode.Parse(WorkflowStepTypes.Find("test")!.Output!)!);
        var arm = sweep.Member("red")!.Items!;
        var leg = test.Member("red")!.Items!;

        Assert.Equal(["string", "null"], arm.Member("arm")!.Kinds);
        Assert.Null(leg.Member("arm"));
        Assert.Equal(["string", "null"], leg.Member("phase")!.Kinds);
        Assert.Equal(["string", "null"], test.Member("runDirectory")!.Kinds);
    }

    /// <summary>
    /// The keys of a step that hold an expression, and those that take a list or an expression yielding one, are each
    /// one list - read by the grammar, never filled as a template - drawn from what each key's declaration says, in the
    /// order help lists them, and every one is a key a step takes.
    /// </summary>
    [Fact]
    public void TheKeysHoldingAnExpression_AreOneListEach_AndEachIsAStepsKey()
    {
        Assert.Equal(
            ["when", "forEach", "repeat.until", "repeat.blocking", "repeat.leftover", "filterWhen", "shards", "leg", "form", "items", "scope", "classes", "record", "testsChanged", "findings", "submodules", "questions", "preAnswer.when", "preAnswer.quote.text"],
            WorkflowStepTypes.ExpressionKeys);
        Assert.Equal(
            ["writes", "filter", "arms", "allow.new", "allow.merge", "within", "paths", "except", "stale", "merge", "rows"],
            WorkflowStepTypes.ListOrExpressionKeys);

        var keys = new HashSet<string>(
            [
                .. KeyDescription.Names(WorkflowStepTypes.Common),
                .. KeyDescription.Names(WorkflowStepTypes.Group),
                .. WorkflowStepTypes.AllKeys,
                .. KeyDescription.Names(WorkflowStepTypes.RepeatKeys).Select(key => $"repeat.{key}"),
                .. KeyDescription.Names(WorkflowStepTypes.PreAnswerKeys).Select(key => $"preAnswer.{key}"),
                .. KeyDescription.Names(WorkflowStepTypes.QuoteKeys).Select(key => $"preAnswer.quote.{key}"),
                .. KeyDescription.Names(WorkflowStepTypes.AllowKeys).Select(key => $"allow.{key}"),
            ],
            StringComparer.Ordinal);

        Assert.All(WorkflowStepTypes.ExpressionKeys.Concat(WorkflowStepTypes.ListOrExpressionKeys), key => Assert.Contains(key, keys));
    }

    /// <summary>
    /// Every expression a step's runner reads where it starts stands under a key its type declares read so - a value
    /// under one read as an expression, names under one read as a list or an expression - so the file's reader reads the
    /// key as the engine does, never as text it refuses a placeholder in; and a key is read one way wherever a type
    /// declares it, as the file's reader, which reads a key by its path alone, takes it.
    /// </summary>
    [Fact]
    public void EveryKeyAStepReadsAsItStarts_IsDeclaredReadSoByItsType_AndAKeyIsReadOneWayEverywhere()
    {
        var everywhere = new Dictionary<string, KeyReading>(StringComparer.Ordinal);

        foreach (var type in WorkflowStepTypes.All)
        {
            var declared = Readings(type.Keys);

            foreach (var (key, _, _, yields) in FlowCoordinator.StartReadsOf(new WorkflowStep { Name = "step", Type = type.Type }))
            {
                var expected = yields is FlowCoordinator.StartRead.Names or FlowCoordinator.StartRead.Paths ? KeyReading.ListOrExpression : KeyReading.Expression;

                Assert.Equal((type.Type, key, expected), (type.Type, key, declared.GetValueOrDefault(key)));
            }

            foreach (var (path, reading) in declared)
            {
                Assert.Equal((path, reading), (path, everywhere.TryAdd(path, reading) ? reading : everywhere[path]));
            }
        }

        // Every key under a type's, by its path in the step, with how it is read.
        static Dictionary<string, KeyReading> Readings(IReadOnlyList<KeyDescription> keys)
        {
            var readings = new Dictionary<string, KeyReading>(StringComparer.Ordinal);
            var waiting = new Stack<(string Path, KeyDescription Key)>(keys.Select(key => (key.Name, key)));

            while (waiting.TryPop(out var next))
            {
                readings[next.Path] = next.Key.Reading;

                foreach (var nested in next.Key.Keys)
                {
                    waiting.Push(($"{next.Path}.{nested.Name}", nested));
                }
            }

            return readings;
        }
    }

    /// <summary>
    /// Each key a type of step takes is read by the file's reader: given a value of a shape no key takes, it is refused by its name. Red where a type declares a key the reader passes over, which a workflow then says for nothing.
    /// </summary>
    [Fact]
    public void EveryKeyATypeTakes_IsReadByTheFilesReader()
    {
        var unread = WorkflowStepTypes.All
            .SelectMany(type => WorkflowStepTypes.KeysOf(type).Select(key => (type.Type, Key: key)))
            .Where(pair =>
            {
                var text = $"name: flow\nsteps:\n  - name: one\n    type: {pair.Type}\n    {pair.Key}:\n      zz: [q, {{ r: s }}]\n";
                return !Assert.Throws<HarnessException>(() => WorkflowFileParser.Parse("workflows/flow/flow.yml", text)).Message
                    .Split($".{pair.Key}").Skip(1).Any(after => after.Length == 0 || !char.IsLetterOrDigit(after[0]));
            })
            .Select(pair => $"{pair.Type}.{pair.Key}");

        Assert.Equal([], unread);
    }

    /// <summary>
    /// A pause step alone only asks: every other type takes the keys of every step that runs - a time limit among them -
    /// and the flattened list a step's unknown keys are refused against names each key once.
    /// </summary>
    [Fact]
    public void APauseStepAloneOnlyAsks_AndEveryOtherTypeTakesTheKeysOfAStepThatRuns()
    {
        Assert.Equal(["pause"], WorkflowStepTypes.All.Where(type => type.Asks).Select(type => type.Type));
        Assert.Equal(["timeoutMinutes"], KeyDescription.Names(WorkflowStepTypes.Running));
        Assert.All(
            WorkflowStepTypes.All,
            type => Assert.Equal(!type.Asks, WorkflowStepTypes.KeysOf(type).Contains("timeoutMinutes", StringComparer.Ordinal)));
        Assert.Equal(WorkflowStepTypes.AllKeys.Count, WorkflowStepTypes.AllKeys.Distinct(StringComparer.Ordinal).Count());
    }

    /// <summary>
    /// The keys <c>help workflows</c> lists for a step are every key the reader takes on one: the common keys, a group's,
    /// those of every step that runs, and each type's own under its name - none read without being listed.
    /// </summary>
    [Fact]
    public void TheStepKeysHelpLists_AreEveryKeyTheReaderTakesOnAStep()
    {
        var listed = KeyDescription.Names(WorkflowKeys.Step).ToHashSet(StringComparer.Ordinal);
        var typed = WorkflowStepTypes.All.SelectMany(type => WorkflowStepTypes.KeysOf(type).Select(key => (Type: type.Type, Key: key)));

        Assert.All(KeyDescription.Names(WorkflowStepTypes.Common), key => Assert.Contains(key, listed));
        Assert.All(KeyDescription.Names(WorkflowStepTypes.Group), key => Assert.Contains(key, listed));
        Assert.Contains("timeoutMinutes", listed);
        Assert.All(
            typed.Where(pair => !KeyDescription.Names(WorkflowStepTypes.Running).Contains(pair.Key, StringComparer.Ordinal)),
            pair => Assert.Contains($"{pair.Type}.{pair.Key}", listed));
    }

    /// <summary>A step's time limit is its own timeoutMinutes, else its type's where the type has one, else none.</summary>
    [Fact]
    public void AStepsTimeLimit_IsItsOwn_ElseItsTypes_ElseNone()
    {
        Assert.Equal(30, WorkflowStepTypes.TimeLimitOf(new WorkflowStep { Name = "map", Type = "graphify-codebase" }));
        Assert.Equal(5, WorkflowStepTypes.TimeLimitOf(new WorkflowStep { Name = "map", Type = "graphify-codebase", TimeoutMinutes = 5 }));
        Assert.Null(WorkflowStepTypes.TimeLimitOf(new WorkflowStep { Name = "compile", Type = "build" }));
        Assert.Equal(7, WorkflowStepTypes.TimeLimitOf(new WorkflowStep { Name = "compile", Type = "build", TimeoutMinutes = 7 }));
        Assert.Null(WorkflowStepTypes.TimeLimitOf(new WorkflowStep { Name = "group" }));
        Assert.Equal(["graphify-codebase"], WorkflowStepTypes.All.Where(type => type.DefaultTimeoutMinutes is not null).Select(type => type.Type));
    }

    /// <summary>
    /// The isolation a step answers is what the record of it holds: every member of the record is a key of what it gives as an
    /// output, and every type whose output has one takes each of them, its shape being closed - a member the record gains is
    /// held here without being named. Red where the shape left out what the mechanism leaves reached, what its anchors cost
    /// and what could be read all the same, which the steps answered.
    /// </summary>
    [Fact]
    public void TheIsolationAStepAnswers_IsEveryMemberOfItsRecord_InEachTypesShape()
    {
        var members = typeof(DssHarness.Core.Agents.Isolation.AgentIsolationRecord).GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance);
        var record = new JsonObject(members.Select(member => KeyValuePair.Create(
            System.Text.Json.JsonNamingPolicy.CamelCase.ConvertName(member.Name),
            member.PropertyType == typeof(string) ? (JsonNode?)"said" : new JsonArray("said"))));
        var output = System.Text.Json.JsonSerializer.Deserialize<DssHarness.Core.Agents.Isolation.AgentIsolationRecord>(record, DssHarness.Core.FileSystem.JsonStateFile.Options)!.ToOutput();
        var answering = WorkflowStepTypes.All.Where(type => type.Output is { } shape && JsonNode.Parse(shape)?["properties"]?["isolation"] is not null).ToList();

        Assert.Equal(record.Select(member => member.Key).Order(StringComparer.Ordinal), output.Select(member => member.Key).Order(StringComparer.Ordinal));
        Assert.Contains("commit", answering.Select(type => type.Type));
        Assert.All(answering, type => Assert.Empty(JsonSchemaSubset.Problems(JsonNode.Parse(type.Output!)!["properties"]!["isolation"]!, output)));
    }

    /// <summary>
    /// Which steps fold an agent's work into the main tree, by the one rule the definition's check and the step's runner
    /// both read: a fold, and a deletion that does not discard it.
    /// </summary>
    [Fact]
    public void WhichStepsFold_AreAFold_AndADeletionThatKeepsTheWork()
    {
        WorkflowStep[] steps =
        [
            new() { Name = "fold", Type = "fold" },
            new() { Name = "delete", Type = "delete-agent" },
            new() { Name = "discard", Type = "delete-agent", DiscardUncommitted = true },
            new() { Name = "refresh", Type = "refresh" },
            new() { Name = "rebase", Type = "rebase" },
            new() { Name = "group" },
        ];

        Assert.Equal(["fold", "delete"], steps.Where(WorkflowStepTypes.Folds).Select(step => step.Name));
    }
}
