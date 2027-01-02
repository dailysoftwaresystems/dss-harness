using System.Text.Json.Nodes;
using DssHarness.Core.Agents;
using DssHarness.Core.Json;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// What the agent that makes the small mends of older problems answers of each (<see cref="FlowStepRun.SmallMends"/>): by the id the engine gave the problem, mended, or left with why, what would mend it and its days.
/// The one owner of that member of its answer, of what of it is sent back and of what it says; no problem is ever told by its title.
/// </summary>
internal static class FlowMendAnswers
{
    /// <summary>The member of the answer that holds one entry for each problem; a workflow's own schema names none by it.</summary>
    public const string Member = "mends";

    private const string Mended = "mended";
    private const string Left = "left";

    /// <summary>What the agent said of one problem it left.</summary>
    /// <param name="Why">What makes its mend larger than small, or stops it.</param>
    /// <param name="Solution">The best long-term solution.</param>
    /// <param name="Days">Its working days, as the answer writes them.</param>
    public sealed record LeftMend(string Why, string Solution, string Days);

    /// <summary><paramref name="schema"/>, whole, with the member the problems are answered in: each entry of one of <paramref name="ids"/>, mended or left.</summary>
    /// <param name="schema">The step's own schema, whole.</param>
    /// <param name="ids">The problems' ids, as the engine gave them.</param>
    public static string SchemaOf(string schema, IReadOnlyList<string> ids)
    {
        var whole = (JsonObject)JsonDepth.ParseNode(schema)!;

        if (whole["properties"] is not JsonObject members)
        {
            whole["properties"] = members = [];
        }

        if (whole["required"] is not JsonArray required)
        {
            whole["required"] = required = [];
        }

        members[Member] = new JsonObject
        {
            ["type"] = "array",
            ["description"] = "What became of each problem your work item gives, one entry each, by the id it stands under there. One the first report gives no entry counts as left; a later report may give again only what changed.",
            ["items"] = new JsonObject
            {
                ["anyOf"] = new JsonArray(
                    Entry(ids, Mended, "You mended it, at its root.", []),
                    Entry(ids, Left, "You left it, and changed nothing for it.",
                    [
                        ("why", new JsonObject { ["type"] = "string", ["pattern"] = "\\S", ["description"] = "What makes its mend larger than small, or stops it." }),
                        ("solution", new JsonObject { ["type"] = "string", ["pattern"] = "\\S", ["description"] = "The best long-term solution, at its root, as one work item could build it." }),
                        ("days", new JsonObject { ["type"] = "number", ["minimum"] = 0, ["description"] = "The working days that solution costs a person." }),
                    ])),
            },
        };

        if (!required.Any(name => FlowCoordinator.TextOf(name) == Member))
        {
            required.Add((JsonNode)Member);
        }

        return whole.ToText(AgentEnvelope.Written);
    }

    /// <summary>What an answer that reads against <see cref="SchemaOf"/> says twice: a problem has one entry. One with none is not asked for again: it counts as left (<see cref="LeftIn"/>).</summary>
    /// <param name="answer">The answer.</param>
    public static IReadOnlyList<string> Problems(JsonNode answer)
        => [.. EntriesIn(answer).GroupBy(entry => entry.Id, StringComparer.Ordinal).Where(same => same.Count() > 1).Select(same => $"{Member}: '{same.Key}' stands in more than one entry: give it one")];

    /// <summary>Whether <paramref name="answer"/> says <paramref name="id"/>'s problem is mended.</summary>
    /// <param name="answer">The answer.</param>
    /// <param name="id">The problem's id.</param>
    public static bool SaysMended(JsonNode? answer, string id) => EntriesIn(answer).Any(entry => entry.Id == id && entry.Outcome == Mended);

    /// <summary>What <paramref name="answer"/> says of a problem it left; null where it says nothing of it, or that it is mended.</summary>
    /// <param name="answer">The answer.</param>
    /// <param name="id">The problem's id.</param>
    public static LeftMend? LeftIn(JsonNode? answer, string id)
        => EntriesIn(answer).FirstOrDefault(entry => entry.Id == id && entry.Outcome == Left) is { Id: not null } left
            ? new(FlowCoordinator.TextOf(left.Entry["why"]) ?? string.Empty, FlowCoordinator.TextOf(left.Entry["solution"]) ?? string.Empty, left.Entry["days"]?.ToText() ?? "0")
            : null;

    private static IEnumerable<(string Id, string? Outcome, JsonObject Entry)> EntriesIn(JsonNode? answer)
        => ((answer as JsonObject)?[Member] as JsonArray ?? []).OfType<JsonObject>()
            .Where(entry => FlowCoordinator.TextOf(entry["id"]) is not null)
            .Select(entry => (FlowCoordinator.TextOf(entry["id"])!, FlowCoordinator.TextOf(entry["outcome"]), entry));

    private static JsonObject Entry(IReadOnlyList<string> ids, string outcome, string says, IReadOnlyList<(string Name, JsonObject Schema)> beside) => new()
    {
        ["type"] = "object",
        ["additionalProperties"] = false,
        ["required"] = new JsonArray([(JsonNode)"id", (JsonNode)"outcome", .. beside.Select(member => (JsonNode)member.Name)]),
        ["properties"] = new JsonObject(
        [
            KeyValuePair.Create("id", (JsonNode?)new JsonObject { ["type"] = "string", ["enum"] = new JsonArray([.. ids.Select(id => (JsonNode)id)]), ["description"] = "The problem's id, as your work item gives it." }),
            KeyValuePair.Create("outcome", (JsonNode?)new JsonObject { ["type"] = "string", ["enum"] = new JsonArray((JsonNode)outcome), ["description"] = says }),
            .. beside.Select(member => KeyValuePair.Create(member.Name, (JsonNode?)member.Schema)),
        ]),
    };
}
