using System.Text.Json;
using System.Text.Json.Nodes;
using DssHarness.Core.Json;
using DssHarness.Core.Schemas;

namespace DssHarness.Core.Agents;

/// <summary>
/// What an answer cites, filled in from the harness's own record: each integer its schema marks <c>cites</c> is the number
/// of a call (<see cref="AgentCallLog"/>), and stands in the output kept as <c>{call, tool, asked, found}</c> - so whoever
/// reads the output reads what the call asked and found, and the agent that answered wrote the number alone. The one owner
/// of it, for every step's schema: the gate every client's answer passes asks it (<see cref="StructuredOutputGate"/>).
/// </summary>
public static class AgentCitations
{
    /// <summary>
    /// <paramref name="output"/>, which reads against <paramref name="schema"/>, with every citation filled in, and what is
    /// wrong with those that name no call that answers them - said with the calls that do, each kind's once, so the next answer
    /// can be right. A citation that names none is filled in saying so, never left out. Linear in the output and the calls.
    /// </summary>
    /// <param name="schema">The output's schema.</param>
    /// <param name="output">The output; it is filled in place.</param>
    /// <param name="calls">The calls the agent's work made.</param>
    /// <param name="at">Where the output stands in the answer.</param>
    public static IReadOnlyList<string> Fill(JsonObject schema, JsonNode output, AgentCallLog calls, JsonPlace at)
    {
        ArgumentNullException.ThrowIfNull(schema);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(calls);

        var problems = new List<string>();
        var kinds = new List<string>();
        var left = new Stack<(JsonObject Schema, JsonNode? Node, JsonPlace Place)>([(schema, output, at)]);

        while (left.TryPop(out var each))
        {
            Work.Step();

            if (each.Schema["$ref"] is JsonValue reference)
            {
                left.Push((JsonSchemaSubset.DefinitionOf(schema, reference.GetValue<string>()), each.Node, each.Place));
                continue;
            }

            // A citation is one whichever of the shapes a place may take says it: each closed shape names its own members, so
            // one that does not hold the place says nothing of it.
            foreach (var shape in (each.Schema["anyOf"] as JsonArray ?? []).OfType<JsonObject>().Reverse())
            {
                left.Push((shape, each.Node, each.Place));
            }

            switch (each.Node)
            {
                case JsonObject members when each.Schema["properties"] is JsonObject said:
                    foreach (var (name, member) in members.Reverse())
                    {
                        if (said[name] is JsonObject inner)
                        {
                            left.Push((inner, member, each.Place.Member(name)));
                        }
                    }

                    break;

                case JsonArray items when each.Schema["items"] is JsonObject inner:
                    for (var index = items.Count - 1; index >= 0; index--)
                    {
                        left.Push((inner, items[index], each.Place.Item(index)));
                    }

                    break;

                case JsonValue value when each.Schema[JsonSchemaSubset.Cites] is JsonValue cites && value.GetValueKind() == JsonValueKind.Number:
                    value.ReplaceWith(Cited(value, cites.GetValue<string>(), each.Place));
                    break;
            }
        }

        foreach (var kind in kinds)
        {
            var may = calls.OfKind(kind);

            problems.Add(may.Count == 0
                ? $"this work made no {Named(kind)} a record can cite"
                : $"the {Named(kind)}{(kind == AgentCallLog.Search ? "es" : "s")} of this work, each cited by its number alone:\n{string.Join('\n', may.Select(call => $"  {call.Said}"))}");
        }

        return problems;

        JsonObject Cited(JsonValue number, string kind, JsonPlace place)
        {
            var call = JsonSchemaSubset.Integer(number) is { } whole ? calls.Of(whole) : null;

            if (call is not null && AgentCallLog.Answers(kind, call.Tool))
            {
                return Said(call.Call, call.Tool, call.Asked, call.Found);
            }

            if (!kinds.Contains(kind))
            {
                kinds.Add(kind);
            }

            var why = call is null ? $"{number.ToJsonString()} is the number of no call of this work" : $"call {AgentCallLog.Number(call.Call)} is a call of {call.Tool}, no {Named(kind)}";
            problems.Add($"{place.Path()}: {why}");

            return Said(JsonSchemaSubset.Integer(number) ?? 0, string.Empty, string.Empty, why);
        }
    }

    /// <summary>
    /// A citation as a reader is told it - its number, its tool, what it asked and what it found (<see cref="AgentCitedCall.Said"/>)
    /// - whether filled in or a number no log filled; null where <paramref name="node"/> is none.
    /// </summary>
    /// <param name="node">What an output kept holds.</param>
    public static string? SaidOf(JsonNode? node)
    {
        if (node is not JsonObject cited)
        {
            return JsonSchemaSubset.Integer(node) is { } alone ? $"call {AgentCallLog.Number(alone)}" : null;
        }

        return JsonSchemaSubset.Integer(cited[JsonSchemaSubset.CitedMembers.Call]) is { } call
            ? new AgentCitedCall(call, string.Empty, string.Empty, Text(JsonSchemaSubset.CitedMembers.Tool), Text(JsonSchemaSubset.CitedMembers.Asked), Text(JsonSchemaSubset.CitedMembers.Found)).Said
            : null;

        string Text(string member) => cited[member] is JsonValue value && value.TryGetValue<string>(out var text) ? text : string.Empty;
    }

    /// <summary>
    /// Why the citation <paramref name="node"/> is of no call, in the words it was answered by, where no log filled it in - its
    /// number names no call of the work, or one that is no evidence of its kind; null where one did, or it is no citation filled.
    /// </summary>
    /// <param name="node">What an output kept holds.</param>
    public static string? Unfilled(JsonNode? node)
        => node is JsonObject cited
            && JsonSchemaSubset.Integer(cited[JsonSchemaSubset.CitedMembers.Call]) is not null
            && cited[JsonSchemaSubset.CitedMembers.Tool] is JsonValue tool && tool.TryGetValue<string>(out var by) && by.Length == 0
                ? cited[JsonSchemaSubset.CitedMembers.Found] is JsonValue found && found.TryGetValue<string>(out var why) ? why : string.Empty
                : null;

    /// <summary>Takes from <paramref name="schema"/> what it says of citations, which a client's own reading of a schema knows nothing of.</summary>
    /// <param name="schema">The schema; it is changed in place.</param>
    internal static void Without(JsonObject schema)
    {
        foreach (var each in JsonSchemaSubset.SchemasIn(schema))
        {
            each.Remove(JsonSchemaSubset.Cites);
        }
    }

    private static string Named(string kind) => kind == AgentCallLog.AnyCall ? "call" : kind;

    private static JsonObject Said(int call, string tool, string asked, string found)
        => new()
        {
            [JsonSchemaSubset.CitedMembers.Call] = call,
            [JsonSchemaSubset.CitedMembers.Tool] = tool,
            [JsonSchemaSubset.CitedMembers.Asked] = asked,
            [JsonSchemaSubset.CitedMembers.Found] = found,
        };
}
