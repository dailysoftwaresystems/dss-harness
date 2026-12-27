using System.Text.Json.Nodes;
using DssHarness.Core.Agents;
using DssHarness.Core.Json;
using DssHarness.Core.Output;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// One visit of a triage that checks several small issues (<see cref="FlowPreExistingReport.IsSmall"/>): the one owner of what
/// its answer is - an object with one member for each issue, held each by the triage's own schema - of what of it is sent back,
/// and of the words the visit is told them in. A member the agent leaves out of a next answer keeps its last value
/// (<see cref="StructuredOutputGate"/>), so a verdict that is missing or does not read is asked for again alone.
/// </summary>
internal static class FlowIssueGroup
{
    /// <summary>The most issues one visit checks.</summary>
    public const int Most = 5;

    /// <summary>The member of the answer that names the issues found larger than they were told.</summary>
    public const string Larger = "larger";

    private const string Verdict = "verdict";

    /// <summary>The member of the answer that holds the verdict of the issue visit <paramref name="visit"/> of the triage was raised for: a name every provider takes as a member's.</summary>
    /// <param name="visit">The visit's number, which no other visit of the step has.</param>
    public static string MemberOf(int visit) => $"issue-{visit.ToString(System.Globalization.CultureInfo.InvariantCulture)}";

    /// <summary>
    /// The schema the answer about several issues is held to: a member for each of <paramref name="members"/>, each by
    /// <paramref name="schema"/>, which is said once, and which of them are larger. That each is answered is
    /// <see cref="Problems"/>' to say, for one named larger has no verdict.
    /// </summary>
    /// <param name="schema">The schema of one verdict, whole.</param>
    /// <param name="members">The issues' members, the visit's own first.</param>
    public static string SchemaOf(string schema, IReadOnlyList<string> members)
    {
        var one = (JsonObject)JsonDepth.ParseNode(schema)!;
        var definitions = one["$defs"] is JsonObject held ? (JsonObject)held.Copy() : [];
        one.Remove("$defs");

        var name = Verdict;

        while (definitions.ContainsKey(name))
        {
            name += "_";
        }

        definitions[name] = one;

        return new JsonObject
        {
            ["type"] = "object",
            ["additionalProperties"] = false,
            ["properties"] = new JsonObject(
            [
                .. members.Select(member => KeyValuePair.Create(member, (JsonNode?)new JsonObject { ["$ref"] = $"#/$defs/{name}" })),
                KeyValuePair.Create(Larger, (JsonNode?)new JsonObject
                {
                    ["type"] = "array",
                    ["description"] = "The issues found larger than they were told, each by its member, which is then left out: a visit of its own checks each.",
                    ["items"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray([.. members.Skip(1).Select(member => (JsonNode?)member)]) },
                }),
            ]),
            ["$defs"] = definitions,
        }.ToText(AgentEnvelope.Written);
    }

    /// <summary>
    /// What an answer that reads against <see cref="SchemaOf"/> still lacks: a verdict for each issue that is not named larger,
    /// and none for one that is; and, of each verdict, what the step's own rules refuse of it. Each a path in the answer, so what
    /// is sent back is that issue's alone.
    /// </summary>
    /// <param name="answer">The answer.</param>
    /// <param name="members">The issues' members, the visit's own first.</param>
    /// <param name="holds">What the step's own rules refuse of one verdict; null for none.</param>
    public static IReadOnlyList<string> Problems(JsonNode answer, IReadOnlyList<string> members, Func<JsonNode, IReadOnlyList<string>>? holds)
    {
        var given = (JsonObject)answer;
        var larger = LargerIn(given);
        var problems = new List<string>();

        foreach (var member in members)
        {
            if (larger.Contains(member))
            {
                if (given.ContainsKey(member))
                {
                    problems.Add($"{member}: is named in {Larger} too; give its verdict, or name it there, not both");
                }
            }
            else if (given[member] is { } verdict)
            {
                problems.AddRange((holds?.Invoke(verdict) ?? []).Select(problem => $"{member}.{problem}"));
            }
            else
            {
                problems.Add($"{member}: has no verdict; give it{(member == members[0] ? string.Empty : $", or name it in {Larger}")}");
            }
        }

        return problems;
    }

    /// <summary>The verdict of each issue that has one, by its member, in the order asked.</summary>
    /// <param name="answer">The answer.</param>
    /// <param name="members">The issues' members.</param>
    public static IEnumerable<(string Member, JsonNode Verdict)> VerdictsIn(JsonNode? answer, IEnumerable<string> members)
        => members.Where(member => (answer as JsonObject)?[member] is not null).Select(member => (member, answer![member]!));

    /// <summary>What a visit that checks several issues is told of them, after its own: how each is checked and answered, and each of the others.</summary>
    /// <param name="own">The visit's own issue: its member and its id.</param>
    /// <param name="others">Each of the others: its member, its id, the step that reported it, and the issue.</param>
    public static string Said((string Member, string Id) own, IReadOnlyList<(string Member, string Id, string Reporter, FlowPreExistingReport Issue)> others)
        => $"This visit checks {ReportText.Counted(others.Count + 1, "issue")}, each told as small. Check each as if it were the only one: search and read for it by itself, and prove it by a call of its own that shows that very issue, its file and its lines. That there are several is no reason for a thinner look at any.\n\n"
            + $"Answer with one member for each, holding all that 'What to return' asks of one issue: `{own.Member}` for the issue above, whose id is `{own.Id}`, and for each below the member it is given under. "
            + $"Where you find one below larger than it was told - it is met today, it stops a step, it is critical, or it needs more than a short look - leave its member out and name it in `{Larger}`: a visit of its own checks it.\n"
            + string.Concat(others.Select(other =>
                $"\n`{other.Member}`, whose id is `{other.Id}`, reported by `{other.Reporter}`:\n\n"
                + $"- Title: {other.Issue.Title}\n- What is wrong: {other.Issue.Description}\n- Where: {other.Issue.Where}\n- What the step saw: {other.Issue.Evidence}\n"));

    private static HashSet<string> LargerIn(JsonObject answer)
        => (answer[Larger] as JsonArray ?? []).Select(FlowCoordinator.TextOf).OfType<string>().ToHashSet(StringComparer.Ordinal);
}
