using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Orchestration;

namespace DssHarness.Tests;

/// <summary>
/// A run's frozen definition as an earlier release wrote it, for the tests that hold this build to taking such a run up:
/// the forms that release's serializer gave what this build writes its own way, and the digest of its own form that
/// release recorded in <c>flow.json</c> as the run began.
/// </summary>
internal static class EarlierRelease
{
    /// <summary>The members an advisor's record held before its <c>kinds</c>, in the order each release wrote them.</summary>
    private static readonly string[] BeforeKinds = ["agent", "prompt", "tier", "model", "effort", "client"];

    /// <summary>The run's <c>definition.json</c> as this build froze it, read as a tree to write again as an earlier release would have.</summary>
    /// <param name="run">The run.</param>
    public static JsonObject Frozen(OrchestratorLayout run)
        => JsonNode.Parse(File.ReadAllText(run.DefinitionFile))!.AsObject();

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
    /// whose work item an item carries on, nor whose place a visit took, nor which instance it visits again, nor which
    /// attempt of its source a raise answered. Everything else stays as this build wrote it.
    /// </summary>
    /// <param name="run">The run, whose steps this build recorded.</param>
    /// <returns>How many members it took out, for a test to hold that the records held any.</returns>
    public static int Steps(OrchestratorLayout run) => Steps(run, UnwrittenEarlier);

    /// <summary>
    /// Rewrites the run's steps as release 0.7.2 wrote them, as <see cref="Steps(OrchestratorLayout)"/> does: saying neither
    /// whose work item an item carries on nor whose place a visit took, which that release never wrote - and keeping
    /// which instance a visit visits again and which attempt of its source a raise answered, which it wrote.
    /// </summary>
    /// <param name="run">The run, whose steps this build recorded.</param>
    /// <returns>How many members it took out, each record's own and the index's alike, for a test to hold what it took.</returns>
    public static int StepsOf072(OrchestratorLayout run) => Steps(run, UnwrittenBy072);

    /// <summary>What an earlier release wrote no record of: whose work item an item carries on, whose place a visit took, which instance it visits again, and which attempt of its source a raise answered.</summary>
    private static readonly string[] UnwrittenEarlier = ["carriesOn", "inPlaceOf", "againOf", "raisedByAttempt"];

    /// <summary>What release 0.7.2 wrote no record of: whose work item an item carries on, and whose place a visit took.</summary>
    private static readonly string[] UnwrittenBy072 = ["carriesOn", "inPlaceOf"];

    /// <summary>Takes <paramref name="unwritten"/> out of every record of the run's steps, the index's and each step's own.</summary>
    /// <param name="run">The run, whose steps this build recorded.</param>
    /// <param name="unwritten">The members the release never wrote.</param>
    /// <returns>How many members it took out.</returns>
    private static int Steps(OrchestratorLayout run, string[] unwritten)
    {
        var taken = 0;
        var index = JsonNode.Parse(File.ReadAllText(run.FlowFile))!.AsObject();

        foreach (var step in index["steps"]!.AsArray().OfType<JsonObject>())
        {
            taken += AsEarlier(step, unwritten);
        }

        File.WriteAllText(run.FlowFile, index.ToJsonString(JsonStateFile.Options) + "\n");

        var roots = new List<string> { run.StepsDirectory };

        if (Directory.Exists(run.AgentsDirectory))
        {
            roots.AddRange(Directory.EnumerateDirectories(run.AgentsDirectory).Select(agent => Path.Combine(agent, OrchestratorLayout.StepsDirectoryName)));
        }

        foreach (var file in roots.Where(Directory.Exists).SelectMany(root => Directory.EnumerateFiles(root, OrchestratorLayout.StepRecordFileName, SearchOption.AllDirectories)))
        {
            var own = JsonNode.Parse(File.ReadAllText(file))!.AsObject();
            var removed = AsEarlier(own, unwritten);
            File.WriteAllText(file, own.ToJsonString(JsonStateFile.Options) + "\n");
            taken += removed;
        }

        return taken;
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
