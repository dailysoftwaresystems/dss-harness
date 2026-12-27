using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using DssHarness.Core;
using DssHarness.Core.Codebase;
using DssHarness.Core.Codebase.Languages;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Repository;

namespace DssHarness.Tests;

/// <summary>
/// The shape of every record a run and its codebase graph keep, held to the options each is written and read with
/// (<see cref="JsonStateFile.Options"/>): a member that is null is left out as it is written, so a member that may be null
/// is one the read does without where it is left out - read as null - whatever the record says of it. A record that
/// broke it would be written once and never read again: every command over the run refusing it as one that cannot be read,
/// and the graph making it again at every sync.
/// </summary>
public sealed class RunRecordShapeTests
{
    /// <summary>
    /// Every member a record the stores keep may leave null reads back where it is left out, as the state files' options
    /// read it: none that may be null is one the read needs - a constructor's parameter with no default, a required member -
    /// the one rule of the options (<see cref="JsonStateFile.Options"/>), never each record's own, held over every type the
    /// run's store reads and every type the graph keeps, whatever reaches them: the frozen definition, an extract's stored
    /// records, each resolver's record and the preparation it holds, a page kept.
    /// </summary>
    [Fact]
    public void EveryMemberAStoredRecordMayLeaveNull_ReadsBackWhereItIsLeftOut()
    {
        var unreadable = Reachable(RecordsTheStoresRead()).SelectMany(Unreadable).Order(StringComparer.Ordinal).ToList();

        // Named whole, every one at once, so a failure says each member to put right.
        Assert.True(unreadable.Count == 0, $"members a stored record cannot read back where they are left out: {string.Join(", ", unreadable)}");
    }

    /// <summary>
    /// The walk the rule above takes reaches every nested record of both stores: a frozen definition's recovery and its
    /// codebase graph; an extract's records as its converter keeps them; a C# project's record, its reading, its references and its preparation; a page kept - so no nested
    /// record, and none written through a converter of its own, can slip past it.
    /// </summary>
    [Fact]
    public void TheWalk_ReachesTheNestedRecordsOfTheRunsStoreAndTheGraphs()
    {
        var reached = Reachable(RecordsTheStoresRead());

        Assert.Contains(typeof(WorkflowDefinition), reached);
        Assert.Contains(typeof(FlowRecover), reached);
        Assert.Contains(typeof(FlowCodebaseGraph), reached);
        Assert.Contains(typeof(WorkflowStep), reached);
        Assert.Contains(typeof(FlowQuestionsFile), reached);
        Assert.Contains(typeof(FlowRefusedAnswer), reached);
        Assert.Contains(typeof(CSharpTreeIndexChange), reached);
        Assert.Contains(typeof(CSharpProjectRecord), reached);
        Assert.Contains(typeof(CSharpProjectRead), reached);
        Assert.Contains(typeof(CSharpReference), reached);
        Assert.Contains(typeof(CSharpGenerated), reached);
        Assert.Contains(typeof(ResolverPrepared), reached);
        Assert.Contains(typeof(GraphPageKept), reached);
    }

    /// <summary>
    /// A definition that leaves out every key it may - a recovery that names no maxVisits, a codebase graph that names
    /// only what it excludes - is frozen and read back as it ran: the run's store writes it and reads it whole, its
    /// digest the same, so every command over the run can go on with it.
    /// </summary>
    [Fact]
    public void ADefinitionLeavingOutEveryKeyItMay_IsReadBackAsItWasFrozen()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        var definition = WorkflowFileParser.Parse("workflows/flow/flow.yml", """
            name: flow
            codebaseGraph:
              exclude: ['vendor/**']
            recover:
              onSuccess: failed-step
              onFailure: pause
              steps:
                - name: mend
                  type: orient
            steps:
              - name: one
                type: orient
                onFailure: recover
            """);

        Assert.Null(definition.Recover!.MaxVisits);
        Assert.Null(definition.CodebaseGraph!.Include);

        harness.FileSystem.CreateDirectory(layout.Directory);
        harness.OrchestrationStore.WriteDefinition(layout, definition with { Path = string.Empty });

        var frozen = harness.OrchestrationStore.ReadDefinition(layout);

        Assert.NotNull(frozen);
        Assert.Null(frozen.Recover!.MaxVisits);
        Assert.Equal(FlowRecover.MostVisits, frozen.Recover.VisitsAllowed);
        Assert.Equal(["vendor/**"], frozen.CodebaseGraph!.Exclude);
        Assert.Null(frozen.CodebaseGraph.Include);
        Assert.Equal(FlowRunContext.DigestOf(definition), FlowRunContext.DigestOf(frozen));
    }

    /// <summary>
    /// The definition of a file, as the run's store froze it and as an earlier release wrote it, for the tests of what an
    /// earlier release's frozen definition reads as: an advisor on the configuration's tier, a codebase graph, an input,
    /// a param and a recovery, each leaving out a member that may be null; a sweep listing its arms and one naming none;
    /// and a test step whose filter is one text.
    /// </summary>
    private static (HarnessFactory Harness, OrchestratorLayout Layout, WorkflowDefinition Definition, string Ours) FrozenByThisBuild(TempDirectory temp)
    {
        var harness = new HarnessFactory();
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        var definition = WorkflowFileParser.Parse("workflows/flow/flow.yml", """
            name: flow
            advisor:
              agent: advisor
              prompt: prompts/recommend.md
            codebaseGraph:
              exclude: ['vendor/**']
            inputs:
              - name: request
                kind: text
            params:
              - name: tone
                default: plain
            recover:
              onSuccess: failed-step
              onFailure: pause
              steps:
                - name: mend
                  type: orient
            steps:
              - name: one
                type: orient
                onFailure: recover
              - name: swept
                type: check-mutations
                arms: [arm-1, arm-2]
              - name: every-arm
                type: check-mutations
              - name: tested
                type: test
                filter: run.affectedTests
            """);

        harness.FileSystem.CreateDirectory(layout.Directory);
        harness.OrchestrationStore.WriteDefinition(layout, definition);

        return (harness, layout, definition, File.ReadAllText(layout.DefinitionFile));
    }

    /// <summary>
    /// A definition an earlier release froze reads as that release meant it: its advisor's retired kinds - written
    /// empty where the file named none, or naming kinds - its graph's retired maxFileBytes, and its inputs and params by
    /// name, which this build never writes, read and ignored, and
    /// every member that may be null and that it left out - an advisor's tier, model, effort and client, a recovery's
    /// maxVisits, an input's and a param's description and default - read as null. So it is the definition this build
    /// reads of the same file, digest for digest, and written again it is what this build writes of it, nothing retired
    /// in it.
    /// </summary>
    [Theory]
    [InlineData("")]
    [InlineData("failure")]
    public void ADefinitionAnEarlierReleaseFroze_ReadsAsTheOneThisBuildReadsOfTheSameFile(string kinds)
    {
        using var temp = new TempDirectory();
        var (harness, layout, definition, ours) = FrozenByThisBuild(temp);
        var earlier = EarlierRelease.WithoutNulls(EarlierRelease.WithKinds(EarlierRelease.Frozen(layout), kinds.Length == 0 ? [] : [kinds]));
        var graph = earlier["codebaseGraph"]!.AsObject();

        graph.Insert(graph.IndexOf("exclude") + 1, "maxFileBytes", 1_048_576);
        File.WriteAllText(layout.DefinitionFile, earlier.ToJsonString(JsonStateFile.Options) + "\n");

        var frozen = harness.OrchestrationStore.ReadDefinition(layout)!;

        Assert.All(new[] { frozen.Advisor!.Tier, frozen.Advisor.Model, frozen.Advisor.Effort, frozen.Advisor.Client, frozen.Inputs[0].Description, frozen.Inputs[0].Default, frozen.Params[0].Description }, Assert.Null);
        Assert.Null(frozen.Recover!.MaxVisits);
        Assert.Equal("plain", frozen.Params[0].Default);
        Assert.Equal(FlowRunContext.DigestOf(definition), FlowRunContext.DigestOf(frozen));

        harness.OrchestrationStore.WriteDefinition(layout, frozen);

        Assert.Equal(ours, File.ReadAllText(layout.DefinitionFile));
    }

    /// <summary>
    /// A definition's inputs and params by name - made of its inputs and its params, saying nothing they do not - are never
    /// written: not into the run's definition.json, and not into the digest, which is of what that file holds, its path left
    /// empty. Red where either map is written (WorkflowDefinition.InputsByName, WorkflowDefinition.ParamsByName).
    /// </summary>
    [Fact]
    public void ADefinitionsInputsAndParamsByName_AreNeverWritten_NorDigested()
    {
        using var temp = new TempDirectory();
        var (_, _, definition, ours) = FrozenByThisBuild(temp);
        var written = JsonNode.Parse(ours)!.AsObject();
        var frozen = written["definition"]!.AsObject();

        Assert.Equal(["request"], frozen["inputs"]!.AsArray().Select(input => input!["name"]!.GetValue<string>()));
        Assert.Equal(["tone"], frozen["params"]!.AsArray().Select(param => param!["name"]!.GetValue<string>()));
        Assert.DoesNotContain("inputsByName", frozen.Select(member => member.Key));
        Assert.DoesNotContain("paramsByName", frozen.Select(member => member.Key));

        frozen["path"] = string.Empty;

        Assert.Equal(
            Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(written.ToJsonString(JsonStateFile.Options)))),
            FlowRunContext.DigestOf(definition));
    }

    /// <summary>
    /// The inputs and params by name an earlier build wrote of a definition are read in the shape it wrote them in and
    /// ignored unsaid: a map of inputs, or of params, by name reads (ADefinitionAnEarlierReleaseFroze_ReadsAsTheOneThisBuildReadsOfTheSameFile),
    /// and one of another shape is no definition that build wrote, refused as any member of a shape it never held is. Red
    /// where they are skipped unread, or refused as a member no definition ever held (FrozenDefinition.Derived).
    /// </summary>
    [Theory]
    [InlineData("inputsByName")]
    [InlineData("paramsByName")]
    public void TheInputsOrParamsByNameAnEarlierBuildWrote_AreHeldToTheShapeItWroteThemIn(string member)
    {
        using var temp = new TempDirectory();
        var (harness, layout, _, _) = FrozenByThisBuild(temp);
        var earlier = EarlierRelease.Frozen(layout);

        earlier[member] = "request";
        File.WriteAllText(layout.DefinitionFile, earlier.ToJsonString(JsonStateFile.Options) + "\n");

        var refused = Assert.Throws<JsonException>(() => FrozenDefinition.Read(harness.FileSystem, layout.DefinitionFile));

        // Held to its shape, at its own place: never as a member the definition does not know.
        Assert.Equal($"$.{member}", refused.Path);
        Assert.DoesNotContain("a key nothing reads", refused.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A definition an earlier release froze holding a member in a shape since changed reads as that release meant it:
    /// a sweep's arms - a list written on every step, empty on each that named none - read as the list the parser makes of
    /// the ids the file lists, and as no arms, every arm swept, where it named none; a test step's filter - one text - read
    /// as the expression the parser makes of the same scalar. So it is the definition this build reads of the same file,
    /// digest for digest, and written again it is what this build writes of it, in this build's shape alone.
    /// </summary>
    [Theory]
    [InlineData("arms")]
    [InlineData("filter")]
    public void ADefinitionAnEarlierReleaseFrozeInAShapeSinceChanged_ReadsAsTheOneThisBuildReadsOfTheSameFile(string reshaped)
    {
        using var temp = new TempDirectory();
        var (harness, layout, definition, ours) = FrozenByThisBuild(temp);
        var listed = EarlierRelease.WithArmsListed(EarlierRelease.WithKinds(EarlierRelease.Frozen(layout)));
        var earlier = reshaped == "arms" ? listed : EarlierRelease.WithFilterText(listed);

        File.WriteAllText(layout.DefinitionFile, earlier.ToJsonString(JsonStateFile.Options) + "\n");

        var frozen = harness.OrchestrationStore.ReadDefinition(layout)!;
        var swept = frozen.Steps.Single(step => step.Name == "swept").Arms!;
        var filter = frozen.Steps.Single(step => step.Name == "tested").Filter!;

        Assert.Equal(["arm-1", "arm-2"], swept.Written);
        Assert.Null(swept.Expression);

        // The steps that named no arms - the recovery's among them, at its depth - hold none, as the file read now does.
        Assert.All(frozen.Steps.Where(step => step.Name != "swept").Concat(frozen.Recover!.Steps), step => Assert.Null(step.Arms));
        Assert.Empty(filter.Written);
        Assert.Equal("run.affectedTests", filter.Expression);
        Assert.Equal(FlowRunContext.DigestOf(definition), FlowRunContext.DigestOf(frozen));

        harness.OrchestrationStore.WriteDefinition(layout, frozen);

        Assert.Equal(ours, File.ReadAllText(layout.DefinitionFile));
    }

    /// <summary>
    /// A definition release 0.7.2 froze holding a step's Run(...) rule - retired, for no agent runs a command line - reads with
    /// the rule dropped and the step's other rules kept in their order: never applied, so the step's policy never reads it.
    /// So it is the definition this build reads of the same file without the rule, digest for digest, and written again it
    /// is what this build writes of it, the rule gone.
    /// </summary>
    [Fact]
    public void ARunRuleA0_7_2RunFroze_IsReadAndDropped()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        var definition = WorkflowFileParser.Parse("workflows/flow/flow.yml", """
            name: flow
            steps:
              - name: think
                type: reason
                prompt: prompts/plan.md
                outputs: schemas/plan.schema.json
                restrictions: [Read(secrets/**), Write(gen/**)]
            """);

        harness.FileSystem.CreateDirectory(layout.Directory);
        harness.OrchestrationStore.WriteDefinition(layout, definition);

        var ours = File.ReadAllText(layout.DefinitionFile);
        var earlier = EarlierRelease.WithRunRule(EarlierRelease.Frozen(layout), "Run(git push *)");

        File.WriteAllText(layout.DefinitionFile, earlier.ToJsonString(JsonStateFile.Options) + "\n");

        var frozen = harness.OrchestrationStore.ReadDefinition(layout)!;

        Assert.Equal(["Read(secrets/**)", "Write(gen/**)"], frozen.Steps.Single().Restrictions);
        Assert.Equal(FlowRunContext.DigestOf(definition), FlowRunContext.DigestOf(frozen));

        harness.OrchestrationStore.WriteDefinition(layout, frozen);

        Assert.Equal(ours, File.ReadAllText(layout.DefinitionFile));
    }

    /// <summary>
    /// What a session reads of a definition an earlier release froze says each thing this build retired that the read
    /// drops, one sentence apiece and never a refusal: a step's Run(...) rule under the step's own name - a group's step's
    /// under its own - an advisor's kinds where it named any, and the codebase graph's maxFileBytes. An advisor's kinds
    /// written empty - as every release that read an advisor wrote one that named none - says nothing, and a read given
    /// nothing to say to reads the same definition and says nothing.
    /// </summary>
    [Fact]
    public void WhatAnEarlierReleaseFrozeThatThisBuildRetired_IsSaidAsASessionReadsIt_EachUnderWhatHeldIt()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        var definition = WorkflowFileParser.Parse("workflows/flow/flow.yml", """
            name: flow
            advisor:
              agent: advisor
              prompt: prompts/recommend.md
            codebaseGraph:
              exclude: ['vendor/**']
            steps:
              - name: think
                type: reason
                prompt: prompts/plan.md
                outputs: schemas/plan.schema.json
                restrictions: [Read(secrets/**)]
              - name: round
                steps:
                  - name: fix
                    type: reason
                    prompt: prompts/plan.md
                    outputs: schemas/plan.schema.json
                    restrictions: [Write(gen/**)]
            """);

        harness.FileSystem.CreateDirectory(layout.Directory);
        harness.OrchestrationStore.WriteDefinition(layout, definition);

        var frozen = EarlierRelease.Frozen(layout);
        var earlier = EarlierRelease.WithRunRule(EarlierRelease.WithKinds(frozen, "failure"), "Run(git push *)");
        var graph = earlier["codebaseGraph"]!.AsObject();

        graph.Insert(graph.IndexOf("exclude") + 1, "maxFileBytes", 1_048_576);
        File.WriteAllText(layout.DefinitionFile, earlier.ToJsonString(JsonStateFile.Options) + "\n");

        var said = new List<string>();
        var read = harness.OrchestrationStore.ReadDefinition(layout, said.Add)!;
        const string Tail = ", which this build no longer reads: ";
        const string Dropped = "; it is dropped, and the run goes on without it";

        Assert.Equal(
            new[]
            {
                $"an advisor of the run's definition holds the key 'kinds'{Tail}every kind of question the engine raises is recommended by the advisor before a person is asked it, so an advisor names no kinds{Dropped}",
                $"step 'fix' of the run's definition holds the restriction 'Run(git push *)'{Tail}no agent runs a command line, and no rule narrows which program its run capability runs{Dropped}",
                $"step 'think' of the run's definition holds the restriction 'Run(git push *)'{Tail}no agent runs a command line, and no rule narrows which program its run capability runs{Dropped}",
                $"the codebase graph of the run's definition holds the key 'maxFileBytes'{Tail}every file the graph claims is read whole, streamed, whatever its size, so no size is set{Dropped}",
            },
            said.Order(StringComparer.Ordinal));
        Assert.Equal(FlowRunContext.DigestOf(definition), FlowRunContext.DigestOf(read));
        Assert.Equal(FlowRunContext.DigestOf(read), FlowRunContext.DigestOf(harness.OrchestrationStore.ReadDefinition(layout)!));

        File.WriteAllText(layout.DefinitionFile, EarlierRelease.WithKinds(frozen).ToJsonString(JsonStateFile.Options) + "\n");
        said.Clear();

        Assert.Equal(FlowRunContext.DigestOf(definition), FlowRunContext.DigestOf(harness.OrchestrationStore.ReadDefinition(layout, said.Add)!));
        Assert.Empty(said);
    }

    /// <summary>
    /// A reshaped member is read in the shapes a release wrote it in and in no other: a sweep's arms given as one text and
    /// a test step's filter given as a list - a list written out is this build's record of one - are each refused where
    /// they stand, the step among the steps and the line, and never read as nothing.
    /// </summary>
    /// <param name="step">The step whose member is written in a shape no release wrote it in.</param>
    /// <param name="member">The member.</param>
    /// <param name="value">What it is written as.</param>
    /// <param name="token">The value's first token, as written.</param>
    /// <param name="why">
    /// The refusal, its line and the byte after the value's first token in it - each from 0 - and the step's place among the
    /// steps, as {0}, {1} and {2}.
    /// </param>
    [Theory]
    [InlineData("swept", "arms", "\"arm-1\"", "\"arm-1\"", "what stands there is not what is wanted: a list, each item a text, at $.steps[{2}].arms")]
    [InlineData("tested", "filter", "[\"run.affectedTests\"]", "[", "what stands there is not what is wanted: an object, at $.steps[{2}].filter")]
    public void AReshapedMemberInAShapeNoReleaseWroteItIn_IsRefused(string step, string member, string value, string token, string why)
    {
        using var temp = new TempDirectory();
        var (harness, layout, _, _) = FrozenByThisBuild(temp);
        var frozen = EarlierRelease.WithArmsListed(EarlierRelease.Frozen(layout));
        var steps = frozen["steps"]!.AsArray();
        var reshaped = steps.Single(written => (string?)written!["name"] == step)!;

        reshaped[member] = JsonNode.Parse(value);

        var text = frozen.ToJsonString(JsonStateFile.Options) + "\n";
        var lines = text.Split('\n');
        var line = Array.FindIndex(lines, written => written.TrimStart().StartsWith($"\"{member}\": {value[0]}", StringComparison.Ordinal));

        File.WriteAllText(layout.DefinitionFile, text);

        var (read, refused) = harness.OrchestrationStore.ReadDefinitionOrWhy(layout);

        Assert.Null(read);
        Assert.Equal(
            new StoreUnread(string.Format(CultureInfo.InvariantCulture, why, line, lines[line].IndexOf($": {value[0]}", StringComparison.Ordinal) + 2 + token.Length, steps.IndexOf(reshaped)), AsOne: true),
            refused);
    }

    /// <summary>
    /// Each reshaped member's two shapes are told apart by how its JSON opens: this build's is a record, written as an
    /// object, and the earlier one never is - so neither shape of any member can be read as the other.
    /// </summary>
    [Fact]
    public void EveryReshapedMember_IsARecordNow_AndWasNeverOneBefore()
    {
        var options = FrozenDefinition.ReadOptions;

        Assert.Equal(new[] { (typeof(WorkflowStep), "arms"), (typeof(WorkflowStep), "filter") }, FrozenDefinition.Reshaped.Select(reshaped => (reshaped.Record, reshaped.Member)));

        foreach (var (record, member, shape, _) in FrozenDefinition.Reshaped)
        {
            var now = options.GetTypeInfo(record).Properties.Single(property => property.Name == member).PropertyType;

            Assert.Equal(JsonTypeInfoKind.Object, options.GetTypeInfo(now).Kind);
            Assert.NotEqual(JsonTypeInfoKind.Object, options.GetTypeInfo(shape).Kind);
        }
    }

    /// <summary>
    /// A frozen definition is read as strictly as every state file otherwise: a retired member in a shape no release wrote
    /// it in, a member no release wrote, and a member that needs a value left out are each refused, saying where it stands,
    /// and never read as nothing - only what an earlier release meant by its own form is taken as it meant it.
    /// </summary>
    /// <param name="member">The advisor's member written as 5, or left out where it needs a value.</param>
    /// <param name="why">The refusal, the line the member is written on and the byte after its value - each from 0 - as {0} and {1}.</param>
    [Theory]
    [InlineData("kinds", "what stands there is not what is wanted: a list, each item a text, at $.advisor.kinds")]
    [InlineData("unknown", "'unknown' is a key nothing reads there, at $.advisor.unknown")]
    [InlineData("agent", "what must be given is missing: 'agent', at $.advisor")]
    public void AFrozenDefinitionsMemberNoReleaseWroteSo_IsRefused(string member, string why)
    {
        using var temp = new TempDirectory();
        var (harness, layout, _, _) = FrozenByThisBuild(temp);
        var frozen = EarlierRelease.Frozen(layout);
        var advisor = frozen["advisor"]!.AsObject();

        if (member == "agent")
        {
            _ = advisor.Remove(member);
        }
        else
        {
            advisor[member] = 5;
        }

        var text = frozen.ToJsonString(JsonStateFile.Options) + "\n";
        var lines = text.Split('\n');
        var line = Array.FindIndex(lines, written => written.TrimStart().StartsWith($"\"{member}\": 5", StringComparison.Ordinal));

        File.WriteAllText(layout.DefinitionFile, text);

        var (read, refused) = harness.OrchestrationStore.ReadDefinitionOrWhy(layout);

        Assert.Null(read);
        Assert.Equal(new StoreUnread(line < 0 ? why : string.Format(CultureInfo.InvariantCulture, why, line, lines[line].IndexOf(": 5", StringComparison.Ordinal) + 3), AsOne: true), refused);
    }

    /// <summary>
    /// A definition written step by step is read as strictly as every state file: an entry that names its parent where no
    /// entry before it stands, stands in a list no step has, stands in a recovery its parent's use or the flow has not, or
    /// holds steps of its own - each of which stands after it as an entry of its own - is refused, naming the entry by its
    /// place and its step, and never read as another tree; so is a definition, or its recovery, that holds steps of its own.
    /// </summary>
    /// <param name="wrong">What is written wrong.</param>
    /// <param name="why">The refusal.</param>
    [Theory]
    [InlineData("parent", "step 1 of the definition's steps ('swept') names its parent 2 entries before it, where no step stands")]
    [InlineData("in", "step 1 of the definition's steps ('swept') stands in 'use', and a step stands in 'steps' or 'recover'")]
    [InlineData("use", "step 1 of the definition's steps ('swept') stands in the recovery of the workflow step 0 uses, and it uses none with one")]
    [InlineData("flow", "step 4 of the definition's steps ('mend') stands in the flow's recovery, and the definition has none")]
    [InlineData("steps", "step 0 of the definition's steps ('one') holds steps of its own, which stand after it as entries of their own")]
    [InlineData("definition", "the definition holds steps of its own, which stand in the definition's steps as entries of their own")]
    [InlineData("recovery", "the definition's recovery holds steps of its own, which stand in the definition's steps as entries of their own")]
    public void ADefinitionWrittenStepByStep_WhoseEntryStandsNowhere_IsRefused(string wrong, string why)
    {
        using var temp = new TempDirectory();
        var (harness, layout, _, _) = FrozenByThisBuild(temp);
        var written = JsonNode.Parse(File.ReadAllText(layout.DefinitionFile))!.AsObject();
        var entries = written["steps"]!.AsArray();

        switch (wrong)
        {
            case "parent":
                entries[1]!["parent"] = 2;
                break;
            case "in":
                entries[1]!["in"] = "use";
                break;
            case "use":
                entries[1]!["parent"] = 1;
                entries[1]!["in"] = "recover";
                break;
            case "flow":
                _ = written["definition"]!.AsObject().Remove("recover");
                break;
            case "definition":
                written["definition"]!["steps"] = new JsonArray(entries[0]!["step"]!.DeepClone());
                break;
            case "recovery":
                written["definition"]!["recover"]!["steps"] = new JsonArray(entries[4]!["step"]!.DeepClone());
                break;
            default:
                entries[0]!["step"]!["steps"]!.AsArray().Add(entries[1]!["step"]!.DeepClone());
                break;
        }

        File.WriteAllText(layout.DefinitionFile, written.ToJsonString(JsonStateFile.Options) + "\n");

        var (read, refused) = harness.OrchestrationStore.ReadDefinitionOrWhy(layout);

        Assert.Null(read);
        Assert.Equal(new StoreUnread(why, AsOne: true), refused);
    }

    /// <summary>
    /// An entry that holds its use's recovery's steps inline - each of which stands after it as an entry of its own - is
    /// refused as one that holds its own steps is, naming the entry by its place and its step, and never read as another tree.
    /// </summary>
    [Fact]
    public void ADefinitionWrittenStepByStep_WhoseEntryHoldsItsUsesRecovery_IsRefused()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        var definition = WorkflowValidatorTests.Resolved(
            "name: flow\nsteps:\n  - name: fix\n    use: ./fix/fix.yml\n",
            ("flow/fix/fix.yml", "name: fix\nsteps:\n  - name: work\n    type: orient\n    onFailure: recover\nrecover:\n  onSuccess: failed-step\n  onFailure: pause\n  steps:\n    - name: heal\n      type: orient\n"));

        harness.FileSystem.CreateDirectory(layout.Directory);
        harness.OrchestrationStore.WriteDefinition(layout, definition);

        var written = JsonNode.Parse(File.ReadAllText(layout.DefinitionFile))!.AsObject();
        var entries = written["steps"]!.AsArray();

        // The use stands first, its workflow's step after it, then its recovery's.
        Assert.Equal(["fix", "work", "heal"], entries.Select(entry => (string?)entry!["step"]!["name"]));
        entries[0]!["step"]!["use"]!["recover"]!["steps"] = new JsonArray(entries[2]!["step"]!.DeepClone());
        File.WriteAllText(layout.DefinitionFile, written.ToJsonString(JsonStateFile.Options) + "\n");

        var (read, refused) = harness.OrchestrationStore.ReadDefinitionOrWhy(layout);

        Assert.Null(read);
        Assert.Equal(new StoreUnread("step 0 of the definition's steps ('fix') holds steps of its own, which stand after it as entries of their own", AsOne: true), refused);
    }

    /// <summary>
    /// The types the stores read, each its record whole: what every <c>Read</c> of <see cref="OrchestrationStore"/> answers,
    /// each resolver's record it reads by the resolver's own type (<see cref="RecordsResolversKeep"/>), and a page of the
    /// graph's kept (<see cref="GraphPageKept"/>).
    /// </summary>
    private static IEnumerable<Type> RecordsTheStoresRead()
        => typeof(OrchestrationStore).GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Where(method => method.Name.StartsWith("Read", StringComparison.Ordinal) && method.ReturnType != typeof(void))
            .Select(method => method.ReturnType)
            .Concat(RecordsResolversKeep())
            .Append(typeof(GraphPageKept));

    /// <summary>
    /// The records a resolver keeps, found by what they implement in every part of the core, so one added is held to every rule
    /// of them by being written: each <see cref="ICodeGraphResolvedRecord"/>, and each line of a change one is written by
    /// (<see cref="IJournaledRecord{TSelf, TLine}"/>).
    /// </summary>
    internal static IEnumerable<Type> RecordsResolversKeep()
        => ArchitectureTests.CoreTypes
            .Where(type => typeof(ICodeGraphResolvedRecord).IsAssignableFrom(type) && type is { IsInterface: false, IsAbstract: false })
            .SelectMany(type => type.GetInterfaces()
                .Where(held => held.IsGenericType && held.GetGenericTypeDefinition() == typeof(IJournaledRecord<,>))
                .SelectMany(held => held.GetGenericArguments())
                .Prepend(type))
            .Distinct();

    /// <summary>Every type of this tool's own that <paramref name="roots"/> reach through the members they serialize.</summary>
    private static HashSet<Type> Reachable(IEnumerable<Type> roots)
    {
        var reached = new HashSet<Type>();
        var waiting = new Queue<Type>(roots);

        while (waiting.TryDequeue(out var type))
        {
            foreach (var own in OwnTypesIn(type))
            {
                if (!reached.Add(own) || own.IsEnum)
                {
                    continue;
                }

                // A type written through a converter of its own is kept as the records the converter writes it as.
                if (own.GetCustomAttribute<JsonConverterAttribute>() is { } converter)
                {
                    foreach (var kept in converter.ConverterType?.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic).Where(IsRecord) ?? [])
                    {
                        waiting.Enqueue(kept);
                    }

                    continue;
                }

                foreach (var property in Serialized(own))
                {
                    waiting.Enqueue(property.PropertyType);
                }

                foreach (var derived in own.GetCustomAttributes<JsonDerivedTypeAttribute>())
                {
                    waiting.Enqueue(derived.DerivedType);
                }
            }
        }

        return reached;
    }

    /// <summary>The types of this tool's own that <paramref name="type"/> is or holds: itself, a nullable's value, an array's items, a generic's arguments.</summary>
    private static IEnumerable<Type> OwnTypesIn(Type type)
    {
        if (Nullable.GetUnderlyingType(type) is { } value)
        {
            return OwnTypesIn(value);
        }

        if (type.IsArray)
        {
            return OwnTypesIn(type.GetElementType()!);
        }

        if (type.IsGenericType && !CoreParts.All.Contains(type.Assembly))
        {
            return type.GetGenericArguments().SelectMany(OwnTypesIn);
        }

        return CoreParts.All.Contains(type.Assembly) ? [type] : [];
    }

    /// <summary>The members of <paramref name="type"/> its record holds: each public property read, that no <see cref="JsonIgnoreAttribute"/> leaves out always.</summary>
    private static IEnumerable<PropertyInfo> Serialized(Type type)
        => type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(property => property.GetMethod is { IsPublic: true } && property.GetIndexParameters().Length == 0)
            .Where(property => property.GetCustomAttribute<JsonIgnoreAttribute>() is not { Condition: JsonIgnoreCondition.Always });

    /// <summary>Whether <paramref name="type"/> is a record: what a converter of a type of the tool's own keeps it as.</summary>
    private static bool IsRecord(Type type) => type.GetMethod("<Clone>$", BindingFlags.Public | BindingFlags.Instance) is not null;

    /// <summary>
    /// The members of <paramref name="type"/> that cannot be read back where they were null, as the state files' options read
    /// it, by name: each that may be null by its annotations - a constructor's parameter's, a property's - that the read
    /// needs all the same. A type the options cannot read is named with why.
    /// </summary>
    private static IEnumerable<string> Unreadable(Type type)
    {
        if (type.IsInterface || type.IsAbstract || type.ContainsGenericParameters)
        {
            return [];
        }

        JsonTypeInfo record;

        try
        {
            record = JsonStateFile.Options.GetTypeInfo(type);
        }
        catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException)
        {
            return [$"{type.Name}: {ex.Message}"];
        }

        if (record.Kind != JsonTypeInfoKind.Object)
        {
            return [];
        }

        var nullability = new NullabilityInfoContext();
        var parameters = (record.ConstructorAttributeProvider as ConstructorInfo)?.GetParameters()
            .Where(parameter => MayBeNull(parameter.ParameterType, nullability.Create(parameter)))
            .Select(parameter => parameter.Name!)
            .ToHashSet(StringComparer.OrdinalIgnoreCase) ?? [];

        return record.Properties
            .Where(member => member.IsRequired && member.AttributeProvider is PropertyInfo property
                && (parameters.Contains(property.Name) || MayBeNull(property.PropertyType, nullability.Create(property))))
            .Select(member => $"{type.Name}.{member.Name}");
    }

    /// <summary>Whether a member of <paramref name="type"/>, as its annotations say, may be null.</summary>
    private static bool MayBeNull(Type type, NullabilityInfo nullability)
        => Nullable.GetUnderlyingType(type) is not null || (!type.IsValueType && nullability.WriteState == NullabilityState.Nullable);
}
