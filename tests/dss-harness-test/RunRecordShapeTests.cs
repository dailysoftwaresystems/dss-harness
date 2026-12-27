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
