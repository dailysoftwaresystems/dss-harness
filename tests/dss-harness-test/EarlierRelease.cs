using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;

namespace DssHarness.Tests;

/// <summary>
/// A run's records as an earlier release wrote them, for the tests that hold this build to taking such a run up: its
/// frozen definition - the forms that release's serializer gave what this build writes its own way, and the digest of its
/// own form that release recorded in <c>flow.json</c> as the run began - its state in one document (<see cref="Flow"/>), and
/// each record this build keeps a line for each change of, whole (<see cref="KeepWhole"/>).
/// </summary>
internal static partial class EarlierRelease
{
    /// <summary>
    /// Leaves <paramref name="record"/> as every release up to 0.7.2 kept it: one document of JSON, whole, beside where this
    /// build keeps the log of its changes, and no log.
    /// </summary>
    /// <typeparam name="T">The record.</typeparam>
    /// <param name="log">Where this build keeps the record's log.</param>
    /// <param name="record">The record.</param>
    /// <param name="edited">What that release wrote otherwise than this build's serializer does; null for nothing.</param>
    /// <returns>The document.</returns>
    public static string KeepWhole<T>(string log, T record, Action<JsonObject>? edited = null)
    {
        var document = JsonSerializer.SerializeToNode(record, JsonStateFile.Options)!.AsObject();

        edited?.Invoke(document);
        return KeepWhole(log, document.ToJsonString(JsonStateFile.Options) + "\n");
    }

    /// <summary>Leaves <paramref name="document"/>, a record as a release up to 0.7.2 wrote it, beside where this build keeps the log of its changes, and no log.</summary>
    /// <param name="log">Where this build keeps the record's log.</param>
    /// <param name="document">The document's text.</param>
    /// <returns>The document.</returns>
    public static string KeepWhole(string log, string document)
    {
        var path = OrchestratorLayout.EarlierFileOf(log) ?? throw new ArgumentException($"No release kept '{log}' whole.", nameof(log));

        File.WriteAllText(path, document);
        File.Delete(log);

        return path;
    }

    /// <summary>
    /// Leaves the run's questions as every release up to 0.7.2 kept them: whole, in that release's words - a budget asked
    /// <c>more</c> or <c>abort</c>, open agents <c>retry</c> or <c>stay</c>, an agent's question an <c>answer</c> with a text -
    /// with no type, and no idea of the person's own among the answers.
    /// </summary>
    /// <param name="log">Where this build keeps the questions' log.</param>
    /// <param name="questions">The questions, as this build says them.</param>
    /// <returns>The document.</returns>
    public static string QuestionsOf072(string log, FlowQuestionsFile questions)
        => KeepWhole(log, questions, document =>
        {
            foreach (var question in document["questions"]!.AsArray().Select(question => question!.AsObject()))
            {
                var kind = question["kind"]!.GetValue<string>();
                string Then(string answer) => (kind, answer) switch
                {
                    ("runBudget", "yes") => "more",
                    ("runBudget", "no") => "abort",
                    ("openAgents", "yes") => "retry",
                    ("openAgents", "no") => "stay",
                    _ => answer,
                };

                foreach (var added in new[] { "type", "ideas", "askings" })
                {
                    _ = question.Remove(added);
                }

                var options = question["options"]!.AsArray();
                _ = options.RemoveAll(option => option!["answer"]!.GetValue<string>() == "idea");

                if (kind == "ask")
                {
                    options.Insert(0, new JsonObject { ["answer"] = "answer", ["does"] = "the agent reads the text", ["text"] = true });
                }

                foreach (var said in options.Concat(question["answers"]!.AsArray()).Append(question["recommendation"]).OfType<JsonObject>().Where(said => said["answer"] is not null))
                {
                    said["answer"] = Then(said["answer"]!.GetValue<string>());
                }
            }
        });

    /// <summary>
    /// Leaves <paramref name="document"/>, the record of affected tests a release from 0.6.21 to 0.7.2 wrote, in
    /// <paramref name="run"/>, its instances named as that release named them (<see cref="NamesOf072"/>): such a record names
    /// each step that kept an entry by its spelling, so it stands in a run that names them so and in no other.
    /// </summary>
    /// <param name="run">The run, no session of it at work.</param>
    /// <param name="document">The record's text.</param>
    public static void AffectedTestsOf072(OrchestratorLayout run, string document)
    {
        _ = NamesOf072(run);
        _ = KeepWhole(run.AffectedTestsFile, document);
    }

    /// <summary>
    /// Leaves the state of <paramref name="run"/> as every release up to 0.7.2 wrote it: one document, which holds the run's
    /// inputs, its steps and what starts next beside its facts, and no log of its steps. A run whose state is so already stays
    /// as it is, and so does one that keeps none that reads.
    /// </summary>
    /// <param name="run">The run, no session of it at work.</param>
    public static void Flow(OrchestratorLayout run)
    {
        if (SpeltRun.StateOf(run) is { Schema: FlowState.CurrentSchema } state)
        {
            File.WriteAllText(run.FlowFile, JsonSerializer.Serialize(state with { Schema = FlowState.WholeSchema, Log = null, Redirects = state.Redirects is { } owed ? [.. owed.Select(redirect => redirect with { N = null })] : null }, JsonStateFile.Options) + "\n");
            File.Delete(run.StepsFile);
        }
    }

    /// <summary>
    /// A run's state as release 0.7.2 (9cf3f8e3) read it: the members of its one document, each by the name and the form that
    /// release gave it, read by the options it read every state by - so one of any other member is refused, as it refused one.
    /// </summary>
    internal sealed record FlowOf072(
        int Schema,
        string Run,
        string Definition,
        string DefinitionDigest,
        IReadOnlyDictionary<string, string> Inputs,
        string Status,
        FlowBudgetRecord Spent,
        int BudgetGranted,
        IReadOnlyList<FlowStepRecord> Steps,
        IReadOnlyList<string> Next,
        [property: JsonConverter(typeof(FlowTimeConverter))] DateTimeOffset StartedAt,
        string? StartCommit = null,
        string? Branch = null,
        FlowPauseRecord? Pause = null,
        IReadOnlyList<FlowRedirectRecord>? Redirects = null,
        FlowHoldRecord? Hold = null,
        bool? InputCopies = null,
        [property: JsonConverter(typeof(FlowTimeConverter))] DateTimeOffset? StoppingSince = null,
        bool? Starting = null);

    /// <summary>The state of <paramref name="run"/>, as release 0.7.2 read it (<see cref="FlowOf072"/>).</summary>
    /// <param name="run">The run.</param>
    /// <exception cref="JsonException">It holds what that release did not know, or lacks what it needs.</exception>
    public static FlowOf072 ReadBy072(OrchestratorLayout run) => JsonSerializer.Deserialize<FlowOf072>(File.ReadAllText(run.FlowFile), JsonStateFile.Options)!;

    /// <summary>The members an advisor's record held before its <c>kinds</c>, in the order each release wrote them.</summary>
    private static readonly string[] BeforeKinds = ["agent", "prompt", "tier", "model", "effort", "client"];

    /// <summary>
    /// The run's <c>definition.json</c> as this build froze it, read as a tree to write again as an earlier release would have:
    /// each step inside its parent, as every release up to 0.7.2 wrote a definition (<see cref="Nested"/>).
    /// </summary>
    /// <param name="run">The run.</param>
    public static JsonObject Frozen(OrchestratorLayout run)
        => Nested(JsonNode.Parse(File.ReadAllText(run.DefinitionFile))!.AsObject());

    /// <summary>
    /// <paramref name="stepByStep"/> - a definition as this build writes it, every step an entry of its own beside where its
    /// parent stands (<see cref="DssHarness.Core.Orchestration.Flow.FrozenSteps"/>) - with each step inside its parent: a
    /// step's own steps in its <c>steps</c>, its use's recovery's in that recovery's, and the flow's in the definition's own
    /// and its recovery's, as every release up to 0.7.2 wrote a definition. Each entry stands after its parent, so each is put
    /// in place in the order written. And with the inputs and the params by name that every such release wrote beside its
    /// backoffSeconds - each input, and each param, under its name - which this build makes of them and never writes.
    /// </summary>
    /// <param name="stepByStep">The definition as this build wrote it.</param>
    public static JsonObject Nested(JsonObject stepByStep)
    {
        var definition = stepByStep["definition"]!.DeepClone().AsObject();
        var steps = new List<JsonObject>();

        // After every member the definition's record is made with, then its backoffSeconds where it has one: a member that
        // holds null is left out.
        var byName = Positional.Max(definition.IndexOf) + 1;
        definition.Insert(byName, "inputsByName", ByName(definition["inputs"]!.AsArray()));
        definition.Insert(definition.IndexOf("backoffSeconds") is var backoff and >= 0 ? backoff + 1 : byName + 1, "paramsByName", ByName(definition["params"]!.AsArray()));

        foreach (var entry in stepByStep["steps"]!.AsArray().Select(entry => entry!.AsObject()))
        {
            var step = entry["step"]!.DeepClone().AsObject();
            var holder = entry["parent"] is { } back ? steps[steps.Count - back.GetValue<int>()] : definition;
            var owner = entry["in"]!.GetValue<string>() == "steps" ? holder : (holder == definition ? holder : holder["use"]!.AsObject())["recover"]!.AsObject();

            owner["steps"]!.AsArray().Add(step);
            steps.Add(step);
        }

        return definition;
    }

    /// <summary>The members a definition's record is made with, in their order: those an earlier release wrote before its inputs by name.</summary>
    private static readonly string[] Positional =
    [
        "name", "answers", "inputs", "params", "outputs", "steps", "path", "description", "maxReasoningAgents", "maxParallelProcesses",
        "maxOpenAgents", "maxRetries", "maxInstances", "pushCheckpoints", "handoffSeconds", "priority", "budget", "recommendations",
        "advisor", "reporter", "amend", "texts",
    ];

    /// <summary>Each of <paramref name="declared"/>, a list of inputs or of params, under its name, as an earlier release wrote them by name.</summary>
    /// <param name="declared">The list, as the definition holds it.</param>
    private static JsonObject ByName(JsonArray declared)
    {
        var named = new JsonObject();

        foreach (var each in declared.Select(each => each!.AsObject()))
        {
            named[each["name"]!.GetValue<string>()] = each.DeepClone();
        }

        return named;
    }

    /// <summary>
    /// <paramref name="frozen"/> with every advisor - the run's own and each one a use carries - holding the <c>kinds</c>
    /// an earlier release wrote of it, after the members that release wrote before it: <paramref name="kinds"/>, none for
    /// an advisor whose file named no kinds, as every release that read an advisor wrote it.
    /// </summary>
    /// <param name="frozen">The definition as this build froze it.</param>
    /// <param name="kinds">The kinds the advisor's file named.</param>
    public static JsonObject WithKinds(JsonObject frozen, params string[] kinds)
    {
        var earlier = frozen.DeepClone().AsObject();
        var advisors = 0;

        foreach (var advisor in Objects(earlier).SelectMany(owner => owner.Where(member => member.Key == "advisor" && member.Value is JsonObject).Select(member => member.Value!.AsObject())).ToList())
        {
            var after = BeforeKinds.Select(advisor.IndexOf).Max();
            advisor.Insert(after + 1, "kinds", new JsonArray([.. kinds.Select(kind => (JsonNode?)JsonValue.Create(kind))]));
            advisors++;
        }

        // A form that changed nothing would let a test pass over the definition it meant to change.
        Assert.NotEqual(0, advisors);
        return earlier;
    }

    /// <summary>
    /// <paramref name="frozen"/> with every null left out, as each release wrote a definition before this build wrote
    /// such members null or not: an advisor's tier, model, effort and client, a recovery's maxVisits, an input's and a
    /// param's description and default among them.
    /// </summary>
    /// <param name="frozen">The definition as this build froze it.</param>
    public static JsonObject WithoutNulls(JsonObject frozen)
    {
        var earlier = frozen.DeepClone().AsObject();
        var left = 0;

        foreach (var owner in Objects(earlier).ToList())
        {
            foreach (var name in owner.Where(member => member.Value is null).Select(member => member.Key).ToList())
            {
                _ = owner.Remove(name);
                left++;
            }
        }

        // A form that changed nothing would let a test pass over the definition it meant to change.
        Assert.NotEqual(0, left);
        return earlier;
    }

    /// <summary>
    /// <paramref name="frozen"/> with every step's <c>arms</c> in the shape an earlier release wrote it in: a list of the
    /// arm ids, written on every step after its <c>inputs</c> - empty on each that named none - where this build writes the
    /// list a step names as a list key's value and leaves out the arms of one that names none.
    /// </summary>
    /// <param name="frozen">The definition as this build froze it.</param>
    public static JsonObject WithArmsListed(JsonObject frozen)
    {
        var earlier = frozen.DeepClone().AsObject();
        var listed = 0;

        foreach (var step in Steps(earlier).ToList())
        {
            if (step["arms"] is JsonObject arms)
            {
                // That release wrote the ids out; an expression yielding them is this build's alone.
                Assert.Null(arms["expression"]);
                step["arms"] = arms["written"]!.DeepClone();
                listed++;
            }
            else
            {
                step.Insert(step.IndexOf("inputs") + 1, "arms", new JsonArray());
            }
        }

        // A form that changed nothing would let a test pass over the definition it meant to change.
        Assert.NotEqual(0, listed);
        return earlier;
    }

    /// <summary>
    /// <paramref name="frozen"/> with every test step's <c>filter</c> in the shape an earlier release wrote it in: the one
    /// text the file gave, where this build writes the expression a scalar filter is as a list key's value.
    /// </summary>
    /// <param name="frozen">The definition as this build froze it.</param>
    public static JsonObject WithFilterText(JsonObject frozen)
    {
        var earlier = frozen.DeepClone().AsObject();
        var texts = 0;

        foreach (var step in Steps(earlier).Where(step => step["filter"] is not null).ToList())
        {
            var filter = step["filter"]!.AsObject();

            // That release's filter was one text; a list written out is this build's alone.
            Assert.Empty(filter["written"]!.AsArray());
            step["filter"] = filter["expression"]!.DeepClone();
            texts++;
        }

        // A form that changed nothing would let a test pass over the definition it meant to change.
        Assert.NotEqual(0, texts);
        return earlier;
    }

    /// <summary>
    /// <paramref name="frozen"/> with <paramref name="rule"/>, a <c>Run(...)</c> rule, second among the restrictions of every
    /// step that holds any, as release 0.7.2 wrote a step's rules in the order its file gave them - where this build refuses
    /// a file that declares one.
    /// </summary>
    /// <param name="frozen">The definition as this build froze it.</param>
    /// <param name="rule">The rule.</param>
    public static JsonObject WithRunRule(JsonObject frozen, string rule)
    {
        var earlier = frozen.DeepClone().AsObject();
        var ruled = 0;

        foreach (var restrictions in Steps(earlier).Select(step => step["restrictions"]).OfType<JsonArray>().Where(rules => rules.Count > 0).ToList())
        {
            restrictions.Insert(1, JsonValue.Create(rule));
            ruled++;
        }

        // A form that changed nothing would let a test pass over the definition it meant to change.
        Assert.NotEqual(0, ruled);
        return earlier;
    }

    /// <summary>
    /// Writes <paramref name="earlier"/> as the run's <c>definition.json</c>, and in its <c>flow.json</c> the digest the
    /// earlier release recorded of it - the SHA-256 of the definition as that release wrote it, its path left empty.
    /// </summary>
    /// <param name="run">The run.</param>
    /// <param name="earlier">The definition as the earlier release wrote it.</param>
    /// <returns>The digest written.</returns>
    public static string Freeze(OrchestratorLayout run, JsonObject earlier)
    {
        var digested = earlier.DeepClone().AsObject();
        digested["path"] = string.Empty;

        var digest = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(digested.ToJsonString(JsonStateFile.Options))));
        var flow = JsonNode.Parse(File.ReadAllText(run.FlowFile))!.AsObject();

        flow["definitionDigest"] = digest;
        File.WriteAllText(run.DefinitionFile, earlier.ToJsonString(JsonStateFile.Options) + "\n");
        File.WriteAllText(run.FlowFile, flow.ToJsonString(JsonStateFile.Options) + "\n");

        return digest;
    }

    /// <summary>
    /// Rewrites the run's steps as an earlier release wrote them - the index (<c>flow.json</c>) and each step's own record
    /// under the run's <c>steps</c> and each agent's, which a resume reads as the truth over the index: saying neither
    /// whose work item an item carries on or may carry on, nor whose place a visit took, nor which instance it visits again,
    /// nor which attempt of its source a raise answered. Everything else stays as this build wrote it.
    /// </summary>
    /// <param name="run">The run, whose steps this build recorded.</param>
    /// <returns>How many members it took out, for a test to hold that the records held any.</returns>
    public static int Steps(OrchestratorLayout run) => Steps(run, UnwrittenEarlier);

    /// <summary>
    /// Rewrites the run's steps as release 0.7.2 wrote them, as <see cref="Steps(OrchestratorLayout)"/> does: saying neither
    /// whose work item an item carries on or may carry on nor whose place a visit took, which that release never wrote - and keeping
    /// which instance a visit visits again and which attempt of its source a raise answered, which it wrote.
    /// </summary>
    /// <param name="run">The run, whose steps this build recorded.</param>
    /// <returns>How many members it took out, each record's own and the index's alike, for a test to hold what it took.</returns>
    public static int StepsOf072(OrchestratorLayout run) => Steps(run, UnwrittenBy072);

    /// <summary>
    /// Rewrites what the records of <paramref name="instance"/> - the instance a use's scope is - say its use filled
    /// <paramref name="input"/> with, the index's and its own alike, as releases 0.6.21 to 0.7.2 wrote it from run.affectedTests:
    /// <paramref name="filled"/>, a flat list of the units that release's record kept, or a value that holds one - a use's
    /// output read whole.
    /// </summary>
    /// <param name="run">The run, whose steps this build recorded.</param>
    /// <param name="instance">The instance's id.</param>
    /// <param name="input">The input, which its records hold.</param>
    /// <param name="filled">What a release from 0.6.21 to 0.7.2 filled it with.</param>
    /// <returns>How many records it rewrote, the index's and the instance's own, for a test to hold that both held it.</returns>
    public static int InputOf072(OrchestratorLayout run, string instance, string input, JsonNode filled) => KeptOf072(run, instance, "inputs", input, filled);

    /// <summary>
    /// Rewrites what the records of <paramref name="instance"/> - a group that ended - say its output holds under
    /// <paramref name="name"/> - an output its use declares, a list it gathers - the index's and its own alike, as releases
    /// 0.6.21 to 0.7.2 wrote it from run.affectedTests: <paramref name="filled"/>, a flat list of the units that release's record kept,
    /// or a value that holds one - a use's output read whole.
    /// </summary>
    /// <param name="run">The run, whose steps this build recorded.</param>
    /// <param name="instance">The instance's id.</param>
    /// <param name="name">The member of its output, which its records hold.</param>
    /// <param name="filled">What a release from 0.6.21 to 0.7.2 made it.</param>
    /// <returns>How many records it rewrote, for a test to hold that its records held it.</returns>
    public static int OutputOf072(OrchestratorLayout run, string instance, string name, JsonNode filled) => KeptOf072(run, instance, "output", name, filled);

    /// <summary>
    /// Takes <paramref name="member"/> out of the records of <paramref name="instance"/>, the index's and its own alike, as a
    /// release that never wrote it left them - <c>endedIn</c>, which no release wrote before the run's order of endings was
    /// kept, among them. Its instances are named as release 0.7.2 named them first (<see cref="NamesOf072"/>).
    /// </summary>
    /// <param name="run">The run, whose steps this build recorded.</param>
    /// <param name="instance">The instance's whole dotted id.</param>
    /// <param name="member">The member of its records.</param>
    /// <returns>How many records it took it out of, the index's and the instance's own, for a test to hold that both held it.</returns>
    public static int Unwritten(OrchestratorLayout run, string instance, string member) => RecordsOf(run, instance, record => record.Remove(member));

    /// <summary>
    /// Sets <paramref name="member"/> of the records of <paramref name="instance"/>, the index's and its own alike, to
    /// <paramref name="value"/>: a record edited by hand, as no release wrote it. Its instances are named as release 0.7.2
    /// named them first (<see cref="NamesOf072"/>).
    /// </summary>
    /// <param name="run">The run, whose steps this build recorded.</param>
    /// <param name="instance">The instance's whole dotted id.</param>
    /// <param name="member">The member of its records.</param>
    /// <param name="value">What it is set to.</param>
    /// <returns>How many records it set it in, the index's and the instance's own, for a test to hold that both were.</returns>
    public static int Edited(OrchestratorLayout run, string instance, string member, JsonNode value)
        => RecordsOf(run, instance, record =>
        {
            record[member] = value.DeepClone();
            return true;
        });

    /// <summary>Makes <paramref name="change"/> to each record of <paramref name="instance"/>, the index's and its own alike, once the run is named as release 0.7.2 named it (<see cref="NamesOf072"/>); how many it changed.</summary>
    private static int RecordsOf(OrchestratorLayout run, string instance, Func<JsonObject, bool> change)
    {
        _ = NamesOf072(run);
        var changed = 0;
        var index = JsonNode.Parse(File.ReadAllText(run.FlowFile))!.AsObject();

        foreach (var step in index["steps"]!.AsArray().OfType<JsonObject>().Where(step => step["instance"]?.GetValue<string>() == instance))
        {
            changed += change(step) ? 1 : 0;
        }

        File.WriteAllText(run.FlowFile, index.ToJsonString(JsonStateFile.Options) + "\n");

        foreach (var file in StepRoots(run).SelectMany(root => Directory.EnumerateFiles(root, OrchestratorLayout.StepRecordFileName, SearchOption.AllDirectories)).ToList())
        {
            var own = JsonNode.Parse(File.ReadAllText(file))!.AsObject();

            if (own["instance"]?.GetValue<string>() == instance && change(own))
            {
                File.WriteAllText(file, own.ToJsonString(JsonStateFile.Options) + "\n");
                changed++;
            }
        }

        return changed;
    }

    /// <summary>Rewrites <paramref name="name"/> of what <paramref name="instance"/>'s records keep under <paramref name="kept"/>, the index's and its own alike; how many it rewrote.</summary>
    private static int KeptOf072(OrchestratorLayout run, string instance, string kept, string name, JsonNode filled)
    {
        _ = NamesOf072(run);
        var rewritten = 0;
        var index = JsonNode.Parse(File.ReadAllText(run.FlowFile))!.AsObject();

        foreach (var step in index["steps"]!.AsArray().OfType<JsonObject>())
        {
            rewritten += Filled(step, instance, kept, name, filled);
        }

        File.WriteAllText(run.FlowFile, index.ToJsonString(JsonStateFile.Options) + "\n");

        foreach (var file in Directory.EnumerateFiles(run.StepsDirectory, OrchestratorLayout.StepRecordFileName, SearchOption.AllDirectories))
        {
            var own = JsonNode.Parse(File.ReadAllText(file))!.AsObject();

            if (Filled(own, instance, kept, name, filled) is var held and > 0)
            {
                File.WriteAllText(file, own.ToJsonString(JsonStateFile.Options) + "\n");
                rewritten += held;
            }
        }

        return rewritten;
    }

    /// <summary>Sets <paramref name="name"/> of what <paramref name="step"/> keeps under <paramref name="kept"/> to <paramref name="filled"/>, where it is <paramref name="instance"/>'s record and holds it; how many it set.</summary>
    private static int Filled(JsonObject step, string instance, string kept, string name, JsonNode filled)
    {
        if (step["instance"]?.GetValue<string>() != instance || step[kept] is not JsonObject values || !values.ContainsKey(name))
        {
            return 0;
        }

        values[name] = filled.DeepClone();
        return 1;
    }

    /// <summary>What an earlier release wrote no record of: whose work item an item carries on or may, whose place a visit took, which instance it visits again, which attempt of its source a raise answered, what failed a group by itself, whose making passed a cap, which new attempt owes its admission, which skip a person's answer to a failure made, which triage given up leaves its issue there, whose issue was solved though a workaround or a plan of it was chosen, which agent counts in a use's own pool, and what owed work a check was handed.</summary>
    private static readonly string[] UnwrittenEarlier = ["carriesOn", "mayCarryOn", "mayCarryOnAlone", "inPlaceOf", "againOf", "raisedByAttempt", "failing", "pastTheCap", "admissionOwed", "skippedOverItsFailure", "leavesItsIssue", "solvedSince", "ownPool", "joined", "tookOut"];

    /// <summary>What release 0.7.2 (9cf3f8e3) wrote no record of: whose work item an item carries on or may, whose place a visit took, what failed a group by itself, whose making passed a cap, which new attempt owes its admission, which skip a person's answer to a failure made, which triage given up leaves its issue there, whose issue was solved though a workaround or a plan of it was chosen, which agent counts in a use's own pool, and what owed work a check was handed.</summary>
    private static readonly string[] UnwrittenBy072 = ["carriesOn", "mayCarryOn", "mayCarryOnAlone", "inPlaceOf", "failing", "pastTheCap", "admissionOwed", "skippedOverItsFailure", "leavesItsIssue", "solvedSince", "ownPool", "joined", "tookOut"];

    /// <summary>Takes <paramref name="unwritten"/> out of every record of the run's steps, the index's and each step's own.</summary>
    /// <param name="run">The run, whose steps this build recorded.</param>
    /// <param name="unwritten">The members the release never wrote.</param>
    /// <returns>How many members it took out.</returns>
    private static int Steps(OrchestratorLayout run, string[] unwritten)
    {
        _ = NamesOf072(run);
        var taken = 0;
        var index = JsonNode.Parse(File.ReadAllText(run.FlowFile))!.AsObject();

        foreach (var step in index["steps"]!.AsArray().OfType<JsonObject>())
        {
            taken += AsEarlier(step, unwritten);
        }

        File.WriteAllText(run.FlowFile, index.ToJsonString(JsonStateFile.Options) + "\n");

        foreach (var file in StepRoots(run).SelectMany(root => Directory.EnumerateFiles(root, OrchestratorLayout.StepRecordFileName, SearchOption.AllDirectories)))
        {
            var own = JsonNode.Parse(File.ReadAllText(file))!.AsObject();
            var removed = AsEarlier(own, unwritten);
            File.WriteAllText(file, own.ToJsonString(JsonStateFile.Options) + "\n");
            taken += removed;
        }

        return taken;
    }

    /// <summary>
    /// Names the instances and the declared steps of <paramref name="run"/> as a release up to 0.7.2 named them, in every
    /// record the run keeps, its state one document as that release wrote it (<see cref="Flow"/>): each instance by its whole dotted id, where this build names it by its key - in the run's state
    /// and beside it, and in each step's own record, none saying what it stands in, its own mark or its spelling, which no
    /// such release wrote; each declared step by its dotted path, where this build names it by its name and its place
    /// (<see cref="Pathed(DssHarness.Core.Orchestration.Flow.FlowStepRecord, DssHarness.Core.Orchestration.Flow.FlowScope.Tree, DssHarness.Core.Orchestration.Flow.FlowInstanceTree)"/>); and each step's
    /// directory by that id, an item's brackets written <c>@</c>
    /// (<see cref="DssHarness.Core.Orchestration.Flow.FlowInstanceId.DirectoryOf"/>), in every path a record names it by too.
    /// Every other rewriting of a run here begins by it, so a row writes each step by the one name that release gave it. A
    /// run named so already stays as it is, but for a directory this build's own name of a spelling still names.
    /// </summary>
    /// <param name="run">The run, whose steps this build recorded, no session of it at work.</param>
    /// <returns>How many directories it named so.</returns>
    public static int NamesOf072(OrchestratorLayout run)
    {
        Flow(run);

        var ids = SpeltRun.IdsOf(run);

        if (ids.Keyed)
        {
            foreach (var file in Directory.EnumerateFiles(run.Directory, "*.json*", SearchOption.AllDirectories).Where(file => Path.GetExtension(file) is ".json" or ".jsonl").ToList())
            {
                var text = File.ReadAllText(file);
                var named = Key().Replace(text, found => !ids.Reads(found.Value)
                    ? found.Value
                    : found.Index > 0 && text[found.Index - 1] is '/' or '\\'
                        ? DssHarness.Core.Orchestration.Flow.FlowInstanceId.DirectoryOf(ids.Spelt(found.Value))
                        : ids.Spelt(found.Value));

                if (named != text)
                {
                    WrittenAgain(file, named);
                }
            }

            var index = JsonNode.Parse(File.ReadAllText(run.FlowFile))!.AsObject();

            foreach (var step in index["steps"]!.AsArray().OfType<JsonObject>())
            {
                _ = AsEarlier(step, Linked);
            }

            foreach (var redirect in (index["redirects"] as JsonArray ?? []).OfType<JsonObject>())
            {
                _ = redirect.Remove("links");
            }

            File.WriteAllText(run.FlowFile, index.ToJsonString(JsonStateFile.Options) + "\n");

            if (File.Exists(run.UpdatesFile))
            {
                var lines = File.ReadAllLines(run.UpdatesFile).Select(line => JsonNode.Parse(line)!.AsObject()).ToList();
                lines.ForEach(line => line.Remove("links"));
                WrittenAgain(run.UpdatesFile, string.Concat(lines.Select(line => line.ToJsonString(JsonStateFile.LineOptions) + "\n")));
            }
        }

        PathsOf072(run);

        var moved = 0;

        foreach (var directory in StepRoots(run).SelectMany(Directory.EnumerateDirectories).ToList())
        {
            var record = Path.Combine(directory, OrchestratorLayout.StepRecordFileName);
            var own = File.Exists(record) ? JsonNode.Parse(File.ReadAllText(record))!.AsObject() : null;

            if (own is not null && AsEarlier(own, Linked) > 0)
            {
                File.WriteAllText(record, own.ToJsonString(JsonStateFile.Options) + "\n");
            }

            // A step that wrote no record of its own has its directory named by its key alone.
            var name = Path.GetFileName(directory);
            var instance = own?["instance"]!.GetValue<string>() ?? (ids.Keyed && ids.Reads(name) ? ids.Spelt(name) : null);

            if (instance is not null && DssHarness.Core.Orchestration.Flow.FlowInstanceId.DirectoryOf(instance) is var dotted && dotted != name)
            {
                Directory.Move(directory, Path.Combine(Path.GetDirectoryName(directory)!, dotted));
                moved++;
            }
        }

        return moved;
    }

    /// <summary>
    /// Writes <paramref name="text"/> as the file at <paramref name="path"/> holds it now, as the release whose names it
    /// carries would have written it before any reader of this build read it: a log is a new one - made whole beside its
    /// place and moved there, never written in place, as the harness makes a log again - so a store that read it before tells
    /// it by its id and reads it from its start: an entry log's first line names an id of its own
    /// (<see cref="EntryLogHead.NewLog"/>), and a step's stream stands with no id beside it, as that release kept none
    /// (<see cref="DssHarness.Core.Agents.StoredStream.LogIdFileName"/>). Any other file is written as it is given.
    /// </summary>
    /// <param name="path">The file.</param>
    /// <param name="text">What it holds now.</param>
    internal static void WrittenAgain(string path, string text)
    {
        if (Path.GetExtension(path) != ".jsonl")
        {
            File.WriteAllText(path, text);
            return;
        }

        var ends = text.IndexOf('\n', StringComparison.Ordinal);

        if (ends > 0 && JsonNode.Parse(text[..ends]) is JsonObject { } head && head.ContainsKey("schema") && head.ContainsKey("run") && head.ContainsKey("log"))
        {
            head["log"] = EntryLogHead.NewLog();
            text = head.ToJsonString(JsonStateFile.LineOptions) + text[ends..];
        }

        if (Path.GetFileName(path) == DssHarness.Core.Agents.StoredStream.FileName)
        {
            File.Delete(Path.Combine(Path.GetDirectoryName(path)!, DssHarness.Core.Agents.StoredStream.LogIdFileName));
        }

        var made = path + ".made";
        File.WriteAllText(made, text);
        File.Move(made, path, overwrite: true);
    }

    /// <summary>Names the declared step of every record of <paramref name="run"/> that names one by its place by its dotted path, its instances named already; a run that keeps no definition stays as it is.</summary>
    private static void PathsOf072(OrchestratorLayout run)
    {
        if (SpeltRun.TreeOf(run) is not { } tree)
        {
            return;
        }

        var ids = SpeltRun.IdsOf(run);
        var files = StepRoots(run).SelectMany(root => Directory.EnumerateFiles(root, OrchestratorLayout.StepRecordFileName, SearchOption.AllDirectories)).Prepend(run.FlowFile);

        foreach (var file in files.ToList())
        {
            var document = JsonNode.Parse(File.ReadAllText(file))!.AsObject();

            foreach (var step in file == run.FlowFile ? document["steps"]!.AsArray().OfType<JsonObject>() : [document])
            {
                Pathed(step);
            }

            File.WriteAllText(file, document.ToJsonString(JsonStateFile.Options) + "\n");
        }

        if (File.Exists(run.EventsFile))
        {
            var lines = File.ReadAllText(run.EventsFile).Split('\n');

            for (var at = 0; at < lines.Length; at++)
            {
                if (lines[at].Contains("\"place\":", StringComparison.Ordinal) && JsonNode.Parse(lines[at]) is JsonObject happened)
                {
                    Pathed(happened);
                    lines[at] = happened.ToJsonString(JsonStateFile.LineOptions);
                }
            }

            WrittenAgain(run.EventsFile, string.Join('\n', lines));
        }

        void Pathed(JsonObject record)
        {
            if (record["place"] is { } place)
            {
                record["step"] = PathOf(record["instance"]!.GetValue<string>(), tree.All[place.GetValue<int>()], ids);
                _ = record.Remove("place");
            }

            if (record["thread"] is JsonObject thread && thread["place"] is { } failed)
            {
                thread["step"] = PathOf(record["raisedBy"]?.GetValue<string>(), tree.All[failed.GetValue<int>()], ids);
                _ = thread.Remove("place");
            }
        }
    }

    /// <summary>
    /// <paramref name="record"/> with each declared step it names - its own, and the failed one a visit of a recovery puts
    /// right - named by its dotted path, as a release up to 0.7.2 named it; itself where it names them so already.
    /// </summary>
    /// <param name="record">A step's record.</param>
    /// <param name="tree">The run's placed steps.</param>
    /// <param name="ids">The run's instances, which read every id the record names.</param>
    public static DssHarness.Core.Orchestration.Flow.FlowStepRecord Pathed(
        DssHarness.Core.Orchestration.Flow.FlowStepRecord record,
        DssHarness.Core.Orchestration.Flow.FlowScope.Tree tree,
        DssHarness.Core.Orchestration.Flow.FlowInstanceTree ids)
        => record with
        {
            Step = record.Place is { } place ? PathOf(record.Instance, tree.All[place], ids) : record.Step,
            Place = null,
            Thread = record.Thread is { Place: { } failed } thread ? thread with { Step = PathOf(record.RaisedBy, tree.All[failed], ids), Place = null } : record.Thread,
        };

    /// <summary>
    /// The dotted path a release up to 0.7.2 named the declared step of an instance by: its path - save where the instance is
    /// one item's or one iteration's, whose path held the loop's name twice, and where it is a visit of a recovery, named in
    /// the scope of the failure it took and not where the recovery is declared.
    /// </summary>
    /// <param name="instance">The instance's id; null where no record names one. One the run's state holds no more is named by its declared step's path.</param>
    /// <param name="step">The declared step.</param>
    /// <param name="ids">The run's instances.</param>
    public static string PathOf(string? instance, DssHarness.Core.Orchestration.Flow.FlowScope.Placed step, DssHarness.Core.Orchestration.Flow.FlowInstanceTree ids)
        => instance is null || !ids.Reads(instance) ? step.Path
            : ids.LoopOf(instance) is not null ? $"{step.Path}.{step.Name}"
            : step.IsRecovery ? ids.PathOf(instance)
            : step.Path;

    /// <summary>What a run this build began links each of its instances by, which no earlier release wrote.</summary>
    private static readonly string[] Linked = ["parent", "mark", "spelling"];

    /// <summary>An instance's key, whole.</summary>
    [System.Text.RegularExpressions.GeneratedRegex("_[0-9a-f]{32}(?![0-9a-zA-Z_])")]
    private static partial System.Text.RegularExpressions.Regex Key();

    /// <summary>The directories that hold the run's steps: the run's own and each agent's, those that are there.</summary>
    /// <param name="run">The run.</param>
    private static IEnumerable<string> StepRoots(OrchestratorLayout run)
    {
        var roots = new List<string> { run.StepsDirectory };

        if (Directory.Exists(run.AgentsDirectory))
        {
            roots.AddRange(Directory.EnumerateDirectories(run.AgentsDirectory).Select(agent => Path.Combine(agent, OrchestratorLayout.StepsDirectoryName)));
        }

        return roots.Where(Directory.Exists);
    }

    /// <summary>Takes out of <paramref name="step"/> what an earlier release wrote no record of.</summary>
    /// <param name="step">A step's record, as this build wrote it.</param>
    /// <param name="unwritten">The members that release never wrote.</param>
    /// <returns>How many members it took out.</returns>
    private static int AsEarlier(JsonObject step, string[] unwritten)
    {
        var taken = 0;

        foreach (var member in unwritten)
        {
            if (step.Remove(member))
            {
                taken++;
            }
        }

        return taken;
    }

    /// <summary>
    /// Every step in <paramref name="frozen"/>, at any depth: each item of a <c>steps</c> list - the flow's, a group's, a
    /// recovery's, a use's recovery's.
    /// </summary>
    private static IEnumerable<JsonObject> Steps(JsonObject frozen)
        => Objects(frozen).SelectMany(owner => owner["steps"] is JsonArray steps ? steps.OfType<JsonObject>() : []);

    /// <summary>Every object in <paramref name="node"/>, itself first, at any depth.</summary>
    private static IEnumerable<JsonObject> Objects(JsonNode? node)
    {
        switch (node)
        {
            case JsonObject owner:
                yield return owner;

                foreach (var inner in owner.SelectMany(member => Objects(member.Value)))
                {
                    yield return inner;
                }

                break;

            case JsonArray items:
                foreach (var inner in items.SelectMany(Objects))
                {
                    yield return inner;
                }

                break;
        }
    }
}
