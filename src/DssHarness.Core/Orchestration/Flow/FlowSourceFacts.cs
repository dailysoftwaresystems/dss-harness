using System.Text.Json.Nodes;
using DssHarness.Core.Json;
using DssHarness.Core.Schemas;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// What <c>source</c> holds beside the members of the source's own output: the engine's facts of the step whose ending
/// raised a handler, or whose failure or issue the recovery takes. The one table of them, asked by the run as it makes what
/// <c>source</c> reads (<see cref="Of"/>) and by the definition's check as it types a read of it (<see cref="Find"/>) - so the
/// check refuses no fact the run gives, and passes none it gives nothing of. A source is what its step itself yielded and
/// these: never a step inside it, nor what the engine keeps of a step read by its name alone, its <c>latest</c> and its
/// <c>assumptions</c>.
/// </summary>
internal static class FlowSourceFacts
{
    /// <summary>How a fact stands beside a member of the same name of the source's output.</summary>
    public enum Standing
    {
        /// <summary>The engine's, whatever the output holds.</summary>
        Always,

        /// <summary>The issue's where the source holds one, whatever the output holds; else as <see cref="WhereNone"/>.</summary>
        OfTheIssue,

        /// <summary>The output's where it holds one, and the engine's where it holds none.</summary>
        WhereNone,
    }

    /// <summary>One fact of a source.</summary>
    /// <param name="Name">The fact's name, read after <c>source</c>.</param>
    /// <param name="Reading">What it is, as a path into it is typed.</param>
    /// <param name="Stands">How it stands beside the output's member of its name.</param>
    public sealed record Fact(string Name, JsonSchemaSubset.Reading Reading, Standing Stands);

    private static readonly JsonSchemaSubset.Reading Text = JsonSchemaSubset.Reading.Of("string");

    /// <summary>The fact that holds the work item of the small mends a visit of the recovery makes.</summary>
    public const string SmallMends = "smallMends";

    /// <summary>Every fact, in the order a source holds them.</summary>
    public static IReadOnlyList<Fact> All { get; } =
    [
        new("title", Text, Standing.OfTheIssue),
        new("description", Text, Standing.OfTheIssue),
        new("where", Text, Standing.OfTheIssue),
        new("proof", Text, Standing.OfTheIssue),
        new("joined", JsonSchemaSubset.Reading.ListOf(JsonSchemaSubset.Read(Texts("id", "title", "description", "where", "proof"))), Standing.Always),

        // What the fix an issue joined did, or an empty text where the source waited for none.
        new("joinedTo", JsonSchemaSubset.Reading.Of("string", "object"), Standing.Always),

        // What was built of the issue before this visit - by the fix it waited for, or as the workaround its solution follows -
        // or an empty text where nothing was.
        new("builtBefore", JsonSchemaSubset.Reading.Of("string", "object"), Standing.Always),

        // The best solution a triage gave of its issue, its size and the kind the issue is one place of, whether a person's answer - or the configuration's -
        // approved that fix, and, where what was approved is a workaround, what it leaves; and, where the
        // solution is built after a workaround was, the id what that one left was filed under: empty, and false, where the
        // source gives none.
        new("solution", Text, Standing.WhereNone),
        new("size", JsonSchemaSubset.Reading.Of("string", "object"), Standing.WhereNone),
        new("kind", JsonSchemaSubset.Reading.Of("string", "object"), Standing.WhereNone),
        new("approved", JsonSchemaSubset.Reading.Of("boolean"), Standing.WhereNone),
        new("leaves", Text, Standing.WhereNone),
        new("filedAs", Text, Standing.WhereNone),

        // The one work item made of the older issues whose triage judged their mend small, for the visit that mends them; empty for every other.
        new(SmallMends, JsonSchemaSubset.Reading.Of("array"), Standing.Always),
        new("red", JsonSchemaSubset.Reading.Of("array"), Standing.WhereNone),
        new("findings", JsonSchemaSubset.Reading.Of("array"), Standing.WhereNone),
        new("runDirectory", Text, Standing.WhereNone),
        new("text", Text, Standing.WhereNone),
        .. new[] { "outcome", "code", "error", "question" }.Select(name => new Fact(name, WorkflowExpressions.StepFactReadings[name], Standing.Always)),
        new("step", Text, Standing.Always),
        new("direction", Text, Standing.Always),

        // What the last take-in of the source's tree left out of it, both sides of each path shown; or that the tree was not brought up to date at all, and why; empty where it took all in.
        new("leftOut", Text, Standing.Always),

        // The work item whose folded work mended what the source was raised to mend; empty where none did.
        new("mendedBy", Text, Standing.Always),

        // The question a step that makes a plan was raised for, as the person read it; empty for every other.
        new("problem", Text, Standing.Always),
    ];

    private static readonly Dictionary<string, Fact> ByName = All.ToDictionary(fact => fact.Name, StringComparer.Ordinal);

    /// <summary>The fact named <paramref name="name"/>; null where the engine holds none of that name.</summary>
    /// <param name="name">The name read after <c>source</c>.</param>
    public static Fact? Find(string name) => ByName.GetValueOrDefault(name);

    /// <summary>
    /// What <c>source</c> reads: <paramref name="output"/>'s members, and beside them each fact, standing over the output's
    /// member of its name as the table says.
    /// </summary>
    /// <param name="output">The source's output; null where it holds none.</param>
    /// <param name="issue">Whether the source holds an issue.</param>
    /// <param name="value">What the fact of a name is of the source.</param>
    public static JsonObject Of(JsonObject? output, bool issue, Func<string, JsonNode?> value)
    {
        ArgumentNullException.ThrowIfNull(value);

        var facts = new JsonObject();

        foreach (var (name, held) in output ?? [])
        {
            facts[name] = held?.Copy();
        }

        foreach (var fact in All)
        {
            if (fact.Stands == Standing.Always || (issue && fact.Stands == Standing.OfTheIssue) || !facts.ContainsKey(fact.Name))
            {
                facts[fact.Name] = value(fact.Name);
            }
        }

        return facts;
    }

    /// <summary>The schema of an object holding exactly the texts <paramref name="names"/> name.</summary>
    private static JsonObject Texts(params string[] names) => new()
    {
        ["type"] = "object",
        ["additionalProperties"] = false,
        ["properties"] = new JsonObject(names.Select(name => KeyValuePair.Create(name, (JsonNode?)new JsonObject { ["type"] = "string" }))),
    };
}
