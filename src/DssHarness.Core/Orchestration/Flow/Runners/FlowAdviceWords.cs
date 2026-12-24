using System.Text.Json.Nodes;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>What an advice's directory was made for (<see cref="AdvisorRunner.AskedFileName"/>).</summary>
/// <param name="Schema">The file's schema, 1.</param>
/// <param name="Question">The question asked of.</param>
/// <param name="Idea">The place of the person's idea it weighs, from 1; null where it is asked for the recommendation.</param>
public sealed record FlowAdviceAsked(int Schema, string Question, int? Idea = null);

/// <summary>
/// What the engine asks of an advisor itself, whatever the repository's own prompt says: the shape of its answer, and after
/// the prompt how an estimate and a quick win are given, or the person's idea it weighs and how one is weighed.
/// </summary>
internal static class FlowAdviceWords
{
    private const string Holds = "holds";
    private const string DoesNotHold = "doesNotHold";
    private const string Unclear = "unclear";

    /// <summary>How the advisor writes a reason: said by the engine, for a repository's own prompt may be of any words.</summary>
    internal const string ToThePerson = "the person reads it with this question alone before them, not what you were given. Say what decides it in its own words, never as \"the bar\" and never by a number.";

    /// <summary>What an idea typed to an agent's own question may become beside the question's answers: the person's words, handed to the agent.</summary>
    internal static readonly FlowQuestionOption HandedToTheAgent = new(FlowQuestions.Answer, "the agent that asked is handed the person's answer, which the text gives in full, and goes on", Text: true);

    /// <summary>The state the advisor's <paramref name="outcome"/> of an idea leaves it in; null where it is none.</summary>
    /// <param name="outcome">The outcome, as the schema spells it.</param>
    public static string? StateOf(string outcome)
        => outcome switch
        {
            Holds => FlowIdea.Taken,
            DoesNotHold => FlowIdea.DoesNotHold,
            Unclear => FlowIdea.Unclear,
            _ => null,
        };

    /// <summary>
    /// The answers the advisor chooses among: for a recommendation never the person's own idea, a workaround nor a plan of the
    /// solution in the place of the solution; for an idea
    /// never the idea itself, and for one typed to an agent's own question the person's words handed to it.
    /// </summary>
    /// <param name="call">The asking.</param>
    public static IReadOnlyList<FlowQuestionOption> Answers(FlowAdvisorCall call)
        => [
            .. call.Answers.Where(option => option.Answer != FlowQuestions.Idea && (call.Idea is not null || (option.Leaves is null && option.Answer != FlowQuestions.Plan))),
            .. call is { Idea: not null, Kind: "ask" }
                ? [HandedToTheAgent]
                : Array.Empty<FlowQuestionOption>(),
        ];

    /// <summary>
    /// The schema of the advisor's answer, in the subset every answer is held to. A recommendation: one of the answers with
    /// why, one closed shape for the answers alike in what they take - a text, an estimate - and the quick win or null where
    /// one can be carried out. An idea: that it holds, with the answer and the text that carry it out; that it does not, with
    /// where that is shown; or that it is not clear - each with why.
    /// </summary>
    /// <param name="call">The asking.</param>
    public static JsonObject SchemaOf(FlowAdvisorCall call)
    {
        var shapes = Answers(call)
            .GroupBy(option => (option.Text, option.TextOptional, Days: call.Idea is null ? FlowQuestions.EstimateOf(call.Kind, option) : FlowEstimate.None))
            .OrderByDescending(group => group.Key.Text)
            .ThenByDescending(group => group.Key.TextOptional)
            .ThenByDescending(group => group.Key.Days)
            .Select(group =>
            {
                List<(string, JsonObject)> members = [];

                if (call.Idea is not null)
                {
                    members.Add(("outcome", OneOf([Holds])));
                }

                members.Add(("answer", OneOf([.. group.Select(option => option.Answer)])));
                members.Add(("why", Text()));

                if (group.Key.Text || group.Key.TextOptional)
                {
                    members.Add(("text", group.Key.Text ? Text() : OrNull(Text())));
                }

                if (group.Key.Days != FlowEstimate.None)
                {
                    members.Add(("days", group.Key.Days == FlowEstimate.Given ? Number() : OrNull(Number())));
                }

                if (call.Idea is null && call.Workarounds.Count > 0)
                {
                    members.Add(("workaround", OrNull(Closed(("answer", OneOf(call.Workarounds)), ("does", Text()), ("days", Number()), ("leaves", Text())))));
                }

                return Closed([.. members]);
            })
            .ToList();

        if (call.Idea is not null)
        {
            shapes.Add(Closed(("outcome", OneOf([DoesNotHold])), ("why", Text()), ("shown", new JsonObject { ["type"] = "array", ["minItems"] = 1, ["items"] = Text() })));
            shapes.Add(Closed(("outcome", OneOf([Unclear])), ("why", Text())));
        }

        return shapes.Count == 1 ? shapes[0] : new JsonObject { ["anyOf"] = new JsonArray([.. shapes]) };

        static JsonObject Text() => new() { ["type"] = "string" };

        static JsonObject Number() => new() { ["type"] = "number" };

        static JsonObject OneOf(IReadOnlyList<string> words) => new() { ["type"] = "string", ["enum"] = new JsonArray([.. words.Select(word => (JsonNode?)word)]) };

        static JsonObject OrNull(JsonObject shape) => new() { ["anyOf"] = new JsonArray(shape, new JsonObject { ["type"] = "null" }) };

        static JsonObject Closed(params (string Name, JsonObject Shape)[] members)
        {
            var properties = new JsonObject();

            foreach (var (name, shape) in members)
            {
                properties[name] = shape;
            }

            return new JsonObject
            {
                ["type"] = "object",
                ["properties"] = properties,
                ["required"] = new JsonArray([.. members.Select(member => (JsonNode?)member.Name)]),
                ["additionalProperties"] = false,
            };
        }
    }

    /// <summary>
    /// What is wrong with an answer that reads against <see cref="SchemaOf"/>, each problem by its member: an estimate that must
    /// be given is over 0, for the answer recommended makes work.
    /// </summary>
    /// <param name="call">The asking.</param>
    /// <param name="said">The advisor's answer.</param>
    public static IReadOnlyList<string> Problems(FlowAdvisorCall call, JsonNode said)
        => call.Idea is null
            && said is JsonObject read
            && read["answer"] is JsonValue named && named.TryGetValue<string>(out var answer)
            && call.Answers.FirstOrDefault(option => option.Answer == answer) is { } option
            && FlowQuestions.EstimateOf(call.Kind, option) == FlowEstimate.Given
            && read["days"] is JsonValue value && value.TryGetValue<decimal>(out var days)
            && FlowDays.Problem(days) is { } problem
                ? [$"days: {problem}; '{answer}' makes work, so say how many of a person's working days it takes"]
                : [];

    /// <summary>What the engine says after the advisor's prompt.</summary>
    /// <param name="call">The asking.</param>
    public static string After(FlowAdvisorCall call)
        => call.Idea is { } idea ? Weigh(call, idea) : Recommend(call);

    private static string Recommend(FlowAdvisorCall call)
    {
        List<string> lines =
        [
            "## What the run asks of every recommendation",
            string.Empty,
            "- Recommend the best solution for the long term, never a workaround.",
            $"- `why`: {ToThePerson}",
        ];

        if (Answers(call).Any(option => FlowQuestions.EstimateOf(call.Kind, option) != FlowEstimate.None))
        {
            lines.Add("- `days`: how many of a person's working days the answer you recommend takes, a fraction where it is less than one, from what you read; null where the answer makes no work, or already says its days and you recommend no other solution.");
        }

        if (call.Workarounds.Count > 0)
        {
            lines.Add("- `workaround`: one quick win beside it, only where a sensible one exists: what it does, its days, and what it leaves unsolved, with the answer that carries it out. The person is shown it as a workaround, never as what you recommend. Null where none is sensible: make none up.");
        }

        return string.Join('\n', lines);
    }

    private static string Weigh(FlowAdvisorCall call, FlowIdeaAsked idea)
    {
        List<string> lines =
        [
            "## What you do now: weigh the person's own idea",
            string.Empty,
            "The person answered this question in their own words instead of by one of its answers. In place of a recommendation, say whether their idea holds.",
            string.Empty,
            "Their idea:",
            string.Empty,
            idea.Words,
            string.Empty,
            $"As the question stands: {idea.Recommendation.Said()}",
        ];

        if (idea.Changes is { } answered)
        {
            lines.Add($"The person answered it '{answered}' before, and the run goes on by that: their idea is to change that answer, to another.");
        }

        if (call.AgentQuestions.Count > 0)
        {
            // What the person read and answers: said here, for a repository's own prompt gives only the engine's question over them.
            lines.AddRange(["", "What the person was asked, which their idea answers:", "", .. call.AgentQuestions.SelectMany(asked => asked.Said())]);
        }

        if (idea.Before.Count > 0)
        {
            lines.AddRange(["", "What they typed before, and what was said of it:", "", .. idea.Before.Select(before => $"- {before.Said()}")]);
        }

        lines.AddRange(
        [
            string.Empty,
            "Check it against what the run recorded and the code it is about, which you read. Then answer with one `outcome`:",
            string.Empty,
            $"- `{Holds}`: nothing you read contradicts it, and one of the answers above carries it out. Give that `answer`, and its `text` where it takes one: what the person wants done, whole, in their meaning. Never add to it what they did not say.",
            $"- `{DoesNotHold}`: something you read contradicts it. `why` says what, and `shown` where: each a path with its line, or the record that shows it.",
            $"- `{Unclear}`: it fits none of the answers, or could mean two of them. `why` says what is not clear, so that the person can say it.",
            string.Empty,
            $"`why`: {ToThePerson}",
            string.Empty,
            "An idea does not fail for want of proof. A fact only the person knows - a name, a number, a choice of taste - is theirs to say, and holds. That you would recommend something else is no reason either. Weigh this idea by itself, whatever was said of one before it.",
        ]);

        return string.Join('\n', lines);
    }
}
