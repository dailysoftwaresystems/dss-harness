using System.Text.Json.Nodes;
using DssHarness.Core.Agents;
using DssHarness.Core.Agents.Runtime;
using DssHarness.Core.Runners;
using DssHarness.Core.Schemas;

namespace DssHarness.Tests;

/// <summary>
/// run_runner's schema: one closed object - no anyOf at its top, which the Claude API refuses - its runner one of the run's,
/// its legs each a leg or a leg set the run declares, and its inputs a closed object of every runner's agent-givable inputs
/// by name, each typed by its kind and naming the runners that take it, a nested anyOf at a name runners declare differently.
/// </summary>
public sealed class AgentRunnerInputsTests
{
    /// <summary>
    /// The inputs of two runners: bench and lint declare <c>size</c> differently - an integer bench bounds, a path lint reads
    /// - and <c>mode</c> alike; <c>ids</c> is bench's alone, <c>strict</c> lint's.
    /// </summary>
    internal static IReadOnlyDictionary<string, IReadOnlyList<ActionInput>> Clashing { get; } = new Dictionary<string, IReadOnlyList<ActionInput>>
    {
        ["bench"] =
        [
            new("size", Default: null, Required: false, "The board's size") { Kind = InputKind.Integer, Minimum = "1", Maximum = "9" },
            new("mode", Default: null, Required: false, Description: null) { Kind = InputKind.Choice, Values = ["quick", "full"] },
            new("ids", Default: null, Required: false, Description: null) { Kind = InputKind.List, ItemKind = InputKind.Commit, MinItems = 1, MaxItems = 2 },
            new("count", Default: null, Required: false, Description: null) { Kind = InputKind.Integer },
        ],
        ["lint"] =
        [
            new("size", Default: null, Required: false, Description: null) { Kind = InputKind.Path, Exists = true },
            new("mode", Default: null, Required: false, "How deep") { Kind = InputKind.Choice, Values = ["quick", "full"] },
            new("strict", Default: null, Required: false, Description: null) { Kind = InputKind.Boolean },
        ],
    };

    /// <summary>run_runner as a run whose runners are bench and lint (<see cref="Clashing"/>), on the leg windows and the leg set all, offers it.</summary>
    internal static AgentToolDefinition ClashingTool { get; } = new(
        AgentLegCalls.RunRunnerToolName,
        AgentCapability.Run,
        Barrier: true,
        AgentLegCalls.RunRunnerTold,
        AgentLegCalls.RunRunnerAsked(["bench", "lint"], ["windows"], ["all"], Clashing));

    /// <summary>
    /// Two runners declaring one name differently make a nested anyOf at that name alone, each form saying the runners that
    /// take it with their inputs' own descriptions; a name declared alike is one form; an integer that declares no bound is
    /// offered with a least of 0, its kind taking no sign, and the most a long holds, as every whole number a tool takes
    /// has a most; the schema's top is one closed object the subset reads.
    /// </summary>
    [Fact]
    public void TwoRunnersDeclaringANameDifferently_AreANestedAnyOfAtThatNameAlone()
    {
        Assert.Equal(
            """
            {"type":"object","additionalProperties":false,"required":["runner"],"properties":{"runner":{"type":"string","description":"The runner, as this run's configuration names it under predefinedRunners.","enum":["bench","lint"]},"legs":{"type":"array","items":{"type":"string","enum":["windows","all"]},"minItems":1,"description":"The legs it runs on, each a leg or a leg set this run's configuration declares - among the runner's own where it names them; the runner's own where it is left out."},"inputs":{"type":"object","additionalProperties":false,"properties":{"count":{"type":"integer","minimum":0,"maximum":9223372036854775807,"description":"Taken by 'bench'."},"ids":{"type":"array","items":{"type":"string","pattern":"^[0-9a-f]{4,64}$","description":"A commit's id or the start of one, 4 to 64 lowercase hexadecimal digits, which begins the id of one commit of the tree alone."},"minItems":1,"maxItems":2,"description":"Taken by 'bench'."},"mode":{"type":"string","enum":["quick","full"],"description":"Taken by 'bench', 'lint' (How deep)."},"size":{"anyOf":[{"type":"integer","minimum":1,"maximum":9,"description":"Taken by 'bench' (The board's size)."},{"type":"string","pattern":"^[A-Za-z0-9_][A-Za-z0-9_-]*(?:\\.[A-Za-z0-9_-]+)*(?:/[A-Za-z0-9_][A-Za-z0-9_-]*(?:\\.[A-Za-z0-9_-]+)*)*$","description":"A path in the tree from its root, its names parted by '/', none one Windows gives a device: a place you read that the tree holds. Taken by 'lint'."}],"description":"Its form is the runner's: each says the runners that take it."},"strict":{"type":"boolean","description":"Taken by 'lint'."}},"description":"A value for each input of the runner's action you give, by the input's name, of the input's kind - each says the runners that take it, and one the runner you name does not declare is refused; the rest take what the runner's .env supplies, else their defaults. Never a secret, never one the runner's .env or its secrets supply."}}}
            """,
            ClashingTool.Schema);
        Assert.Empty(JsonSchemaSubset.SubsetProblems(JsonNode.Parse(ClashingTool.Schema)!));
    }

    /// <summary>
    /// Each value is held to its name's form by the schema, an anyOf answered by either form; which form the chosen runner
    /// takes is the runner service's to hold.
    /// </summary>
    [Fact]
    public void AValue_IsHeldToItsNamesForms_ByTheSchema()
    {
        var schema = JsonNode.Parse(ClashingTool.Schema)!;

        Assert.Empty(JsonSchemaSubset.Problems(schema, JsonNode.Parse("""{"runner":"bench","inputs":{"size":3,"ids":["abcd"],"mode":"full"}}""")));
        Assert.Empty(JsonSchemaSubset.Problems(schema, JsonNode.Parse("""{"runner":"lint","legs":["all"],"inputs":{"size":"src/a.c","strict":true}}""")));
        Assert.Equal(
            ["$.inputs.mode: \"slow\" is not one of \"quick\", \"full\"", "$.inputs.other: is said by no property of the schema", "$.legs[0]: \"linux\" is not one of \"windows\", \"all\""],
            JsonSchemaSubset.Problems(schema, JsonNode.Parse("""{"runner":"bench","legs":["linux"],"inputs":{"mode":"slow","other":"x"}}""")).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// A name's, a path's and a commit's form is typed in run_runner's schema as the pattern its kind's rule writes
    /// (ActionInput.FormPattern, which AgentRunnerInputs.Shape puts there) - which the runtime holds a call to - and it takes
    /// what that rule takes (ActionInput.Refusal, every giver's): each text both take or both refuse, but a name Windows gives
    /// a device, which no pattern matched in linear time can leave out, and the rule alone refuses.
    /// </summary>
    [Fact]
    public void ANamesAPathsAndACommitsPattern_TakesWhatItsKindsRuleTakes_ButADevicesName()
    {
        ActionInput[] declared =
        [
            new("name", Default: null, Required: false, Description: null) { Kind = InputKind.Name },
            new("path", Default: null, Required: false, Description: null) { Kind = InputKind.Path },
            new("commit", Default: null, Required: false, Description: null) { Kind = InputKind.Commit },
        ];
        var schema = JsonNode.Parse(AgentLegCalls.RunRunnerAsked(
            ["probe"],
            ["windows"],
            [],
            new Dictionary<string, IReadOnlyList<ActionInput>> { ["probe"] = declared }))!;
        (ActionInput Input, string Text)[] samples =
        [
            .. new[] { "a", "_x", "9z", "a.b", "a-b", "a.-b", "x_y.c-d.e", "-a", ".a", "a..b", "a.", "a/b", "a b", "", "é", "nul", "CON.txt" }
                .Select(text => (declared[0], text)),
            .. new[] { "a", "a/b.c", "_/x-y/z", "/a", "a//b", "a/", "a/../b", "a/./b", "./a", "a\\b", "src/nul.c" }
                .Select(text => (declared[1], text)),
            .. new[] { "abcd", new string('f', 64), "abc", new string('0', 65), "ABCD", "abcg", "12 34" }
                .Select(text => (declared[2], text)),
        ];
        var matched = new List<string>();
        var disagreeing = new List<string>();

        foreach (var (input, text) in samples)
        {
            var call = new JsonObject { ["runner"] = "probe", ["inputs"] = new JsonObject { [input.Name] = text } };
            var said = $"{input.Name} '{text}'";
            var takes = JsonSchemaSubset.Problems(schema, call) is [];

            if (takes)
            {
                matched.Add(said);
            }

            if (takes != (input.Refusal(text) is null))
            {
                disagreeing.Add(said);
            }
        }

        Assert.Equal(
            [
                "name 'a'", "name '_x'", "name '9z'", "name 'a.b'", "name 'a-b'", "name 'a.-b'", "name 'x_y.c-d.e'", "name 'nul'",
                "name 'CON.txt'", "path 'a'", "path 'a/b.c'", "path '_/x-y/z'", "path 'src/nul.c'", "commit 'abcd'",
                $"commit '{new string('f', 64)}'",
            ],
            matched);
        Assert.Equal(["name 'nul'", "name 'CON.txt'", "path 'src/nul.c'"], disagreeing);
    }

    /// <summary>
    /// build_leg's legs are each a leg or a leg set the run declares, where it declares any; the registry's row, which names
    /// none, takes any text, which the build service holds to the configuration.
    /// </summary>
    [Fact]
    public void BuildLegsLegs_AreEachALegOrALegSetTheRunDeclares()
    {
        Assert.Equal(
            """{"type":"object","additionalProperties":false,"required":["legs"],"properties":{"legs":{"type":"array","items":{"type":"string","enum":["windows","linux","all"]},"minItems":1,"description":"The legs to build, each a leg or a leg set this run's configuration declares."},"keep_going":{"type":"boolean","description":"Whether each leg's build goes on past the units that fail to build, so every one is named."}}}""",
            AgentLegCalls.BuildAsked(["windows", "linux"], ["all"]));
        Assert.Equal(
            """{"type":"string"}""",
            JsonNode.Parse(AgentTools.Registry.Single(tool => tool.Name == AgentLegCalls.BuildToolName).Schema)!["properties"]!["legs"]!["items"]!.ToJsonString());
    }

    /// <summary>
    /// The bounds run_runner's schema holds a whole number of a call's inputs to are, by name, of every runner the run
    /// declares that declares the name an integer or a list of them: the least of their leasts and the most of their mosts,
    /// 0 and the most a long holds where one declares none - so a value the schema took for any runner's form has its
    /// digits asked within them - and a name no such runner declares so has none. Red where a runner's form is left out of
    /// the widest, a list of integers is not read as its items' kind, or a runner the run does not declare is read.
    /// </summary>
    [Fact]
    public void TheBoundsOfARunsWholeNumbers_AreTheWidestItsRunnersDeclare()
    {
        var inputs = new Dictionary<string, IReadOnlyList<ActionInput>>(StringComparer.Ordinal)
        {
            ["a"] = [new("count", Default: null, Required: false, Description: null) { Kind = InputKind.Integer, Minimum = "3", Maximum = "9" }, new("name", Default: null, Required: false, Description: null) { Kind = InputKind.Name }],
            ["b"] = [new("count", Default: null, Required: false, Description: null) { Kind = InputKind.Integer, Minimum = "5", Maximum = "99999999999999999999" }, new("sizes", Default: null, Required: false, Description: null) { Kind = InputKind.List, ItemKind = InputKind.Integer }],
            ["c"] = [new("count", Default: null, Required: false, Description: null) { Kind = InputKind.Integer, Minimum = "1", Maximum = "2" }],
        };

        var bounds = AgentRunnerInputs.WholeBounds(["a", "b"], inputs);

        Assert.Equal(
            new[] { ("count", "3", "99999999999999999999"), ("sizes", "0", "9223372036854775807") },
            bounds.OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => (pair.Key, pair.Value.Least, pair.Value.Most)));
    }

    /// <summary>
    /// The bounds of a run's whole numbers are found in work linear in the integer inputs every runner declares, a name
    /// every runner shares among them: each declaration is met once and widens what is held of its name, never by going
    /// through the runners or their declarations again (red where it rescans them). Each runner bounds the shared name
    /// alike, so each widening asks the same comparison and the count is the declarations' alone.
    /// </summary>
    [Fact]
    public void TheBoundsOfARunsWholeNumbers_AreFoundInWorkLinearInTheIntegersDeclared()
    {
        LinearWork.Holds(
            size =>
            {
                var runners = Enumerable.Range(0, size).Select(index => $"r{index:D6}").ToList();
                var inputs = Enumerable.Range(0, size).ToDictionary(
                    index => runners[index],
                    IReadOnlyList<ActionInput> (index) =>
                    [
                        new("shared", Default: null, Required: false, Description: null) { Kind = InputKind.Integer, Minimum = "3", Maximum = "99999999999999999999" },
                        new($"own{index}", Default: null, Required: false, Description: null) { Kind = InputKind.List, ItemKind = InputKind.Integer },
                    ]);

                return () =>
                {
                    var bounds = AgentRunnerInputs.WholeBounds(runners, inputs);

                    Assert.Equal((size + 1, "3", "99999999999999999999", "0", "9223372036854775807"), (bounds.Count, bounds["shared"].Least, bounds["shared"].Most, bounds["own0"].Least, bounds[$"own{size - 1}"].Most));
                };
            },
            50);
    }

    /// <summary>The inputs member is made in work linear in the inputs every runner declares, a name many runners share among them.</summary>
    [Fact]
    public void TheInputsMember_IsMadeInWorkLinearInTheInputsDeclared()
    {
        LinearWork.Holds(
            size =>
            {
                var runners = Enumerable.Range(0, size).Select(index => $"r{index:D4}").ToList();
                var inputs = runners.ToDictionary(
                    runner => runner,
                    IReadOnlyList<ActionInput> (runner) =>
                    [
                        new("shared", Default: null, Required: false, Description: null) { Kind = InputKind.Name },
                        new($"own{runner}", Default: null, Required: false, Description: null) { Kind = InputKind.Integer },
                    ]);

                return () => Assert.Equal(size + 1, AgentRunnerInputs.Member(runners, inputs)["properties"]!.AsObject().Count);
            },
            50);
    }
}
