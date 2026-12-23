using System.Text.Json.Nodes;
using DssHarness.Core.Json;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Schemas;

namespace DssHarness.Tests;

/// <summary>
/// One expression as a tree: every form the grammar spells, joined and compared as it says, <c>any</c> binding
/// <c>it</c> to the member it tests, and the tree's reads the reads the scanner finds.
/// </summary>
public sealed class FlowExpressionTests
{
    /// <summary>Every form of the grammar parses to the node that says it, a literal holding the value it writes - a string's without its quotes.</summary>
    [Fact]
    public void EveryFormOfTheGrammar_ParsesToItsNode()
    {
        Assert.IsType<FlowExpression.Path>(FlowExpression.Parse("plan.ok"));
        Assert.Equal(new FlowExpression.Literal(true), FlowExpression.Parse("true"));
        Assert.Equal(new FlowExpression.Literal(false), FlowExpression.Parse("false"));
        Assert.Equal(new FlowExpression.Literal(42L), FlowExpression.Parse("42"));
        Assert.Equal(new FlowExpression.Literal(0.5), FlowExpression.Parse("0.5"));
        Assert.Equal(new FlowExpression.Literal("approved"), FlowExpression.Parse("'approved'"));
        Assert.Equal(new FlowExpression.Literal("approved"), FlowExpression.Parse("\"approved\""));
        Assert.Equal(new FlowExpression.Literal(null), FlowExpression.Parse("null"));
        Assert.IsType<FlowExpression.Not>(FlowExpression.Parse("!plan.ok"));
        Assert.IsType<FlowExpression.Empty>(FlowExpression.Parse("empty(plan.findings)"));
        Assert.Equal(new FlowExpression.Placeholder("plan.title"), FlowExpression.Parse("{plan.title}"));
        Assert.IsType<FlowExpression.And>(FlowExpression.Parse("(plan.ok || plan.late) && !empty(plan.findings)"));
    }

    /// <summary>A path carries its keys and its indexes, and the root says where it starts.</summary>
    [Fact]
    public void APathCarriesItsKeysAndItsIndexes()
    {
        var path = (FlowExpression.Path)FlowExpression.Parse("previous.fix.findings[2].severity");

        Assert.Equal("previous", path.Root);
        Assert.Equal("previous.fix.findings[2].severity", path.Whole);
        Assert.Equal(["fix", "findings", "severity"], path.Steps.Where(step => step.IsKey).Select(step => step.Key));
        Assert.Equal([2], path.Steps.Where(step => !step.IsKey).Select(step => step.Index));
    }

    /// <summary>Precedence as the grammar spells it: <c>||</c> loosest, then <c>&amp;&amp;</c>, then comparisons over <c>!</c> over <c>??</c>.</summary>
    [Fact]
    public void OperatorsBindAsTheGrammarSays()
    {
        var either = (FlowExpression.Or)FlowExpression.Parse("a || b && c");

        Assert.Equal("a", ((FlowExpression.Path)either.Terms[0]).Root);
        Assert.IsType<FlowExpression.And>(either.Terms[1]);

        var compared = (FlowExpression.Compare)FlowExpression.Parse("!a == b");

        Assert.IsType<FlowExpression.Not>(compared.Left);
        Assert.IsType<FlowExpression.Path>(compared.Right);
        Assert.Equal("==", compared.Operator);

        var coalesced = (FlowExpression.Compare)FlowExpression.Parse("a ?? b != c");

        Assert.IsType<FlowExpression.Coalesce>(coalesced.Left);
        Assert.Equal("!=", coalesced.Operator);
    }

    /// <summary>
    /// <c>any(list, test)</c> holds both of its sides, and a read inside its test alone is told so, where <c>it</c> is the
    /// member: its list is read where the call stands.
    /// </summary>
    [Fact]
    public void AnyHoldsItsListAndItsTest_BindingItToTheMember()
    {
        var any = (FlowExpression.Any)FlowExpression.Parse("any(review.findings, it.production && it.severity != 'nit')");

        Assert.Equal("review", ((FlowExpression.Path)any.List).Root);

        var reads = any.Reads();

        Assert.Contains(reads, read => read.Root == "review" && !read.InsideAny);
        Assert.Contains(reads, read => read.Root == "it" && read.InsideAny);
    }

    /// <summary>
    /// Where an expression parses, its reads here are the reads the scanner finds: the two cannot drift - a name read inside an
    /// any(...) test and outside every one among them, which both keep as two reads.
    /// </summary>
    [Fact]
    public void TheTreesReads_AreTheReadsTheScannerFinds()
    {
        string[] expressions =
        [
            "plan.ok",
            "plan.ok && build.passed",
            "plan.ok || build.passed || test.passed",
            "!empty(plan.findings) && plan.ok",
            "previous.fix.ok",
            "input.request",
            "run.status == 'late'",
            "review.severity != 'low'",
            "plan.title ?? 'untitled'",
            "{plan.title} == 'x'",
            "any(review.findings, it.severity != 'low')",
            "empty(input.request) || run.leftover",
            "source.code == 0",
            "findings[0].severity == 'high'",
            "any(review.findings[2].notes, it.ok) && plan.items[0][1]",

            // One name inside an any(...) test and outside every one is two reads, in both accounts alike.
            "any(plan.items, it.ok) && it.ok",

            // An any's list is read outside its test - unless the call sits in another's - in both accounts alike.
            "any(it.items, it.ok)",
            "any(plan.items, any(it.notes, it.ok) && it.ok) || it.ok",
            "any(union(plan.items, plan.more), {it.ok} == 'x' && empty(it.notes))",
        ];

        foreach (var expression in expressions)
        {
            Assert.Equal(
                [.. WorkflowExpressions.ReadsOf(expression).Select(read => (read.Root, read.Whole, read.Template, read.InsideAny))],
                [.. FlowExpression.Parse(expression).Reads().Select(read => (read.Root, read.Whole, read.Template, read.InsideAny))]);
        }
    }

    /// <summary>
    /// A path with an index is one read, in the tree and in the scanner alike: its whole name keeps the index, its
    /// root is its first name, and its names - what a lookup walks - are those before the index, in both alike: what
    /// follows an index is inside the value they read.
    /// </summary>
    [Fact]
    public void AnIndexedPath_IsOneRead_WhoseRootIsAName()
    {
        var tree = Assert.Single(FlowExpression.Parse("findings[0].severity").Reads());
        var scanned = Assert.Single(WorkflowExpressions.ReadsOf("findings[0].severity"));

        Assert.Equal(new WorkflowExpressions.Read("findings", "findings[0].severity", Template: false, InsideAny: false), tree);
        Assert.Equal(tree, scanned);
        Assert.Equal(["findings"], scanned.Names);

        foreach (var written in new[] { "findings[0].severity", "plan.items[0].ok", "input[0].target", "plan.items.ok", "previous[1]", "plan" })
        {
            Assert.Equal(((FlowExpression.Path)FlowExpression.Parse(written)).Names, Assert.Single(WorkflowExpressions.ReadsOf(written)).Names);
        }

        Assert.Equal(["plan", "items"], ((FlowExpression.Path)FlowExpression.Parse("plan.items[0].ok")).Names);
    }

    /// <summary>
    /// A path is written whole: a space before its dot or its bracket ends it, so what follows is no part of an
    /// expression - in a folded scalar too - and the tree never reads as one name what the scanner reads as two.
    /// </summary>
    [Theory]
    [InlineData("review .findings", "column 8: '.' is not part of an expression")]
    [InlineData("review\n.findings", "column 8: '.' is not part of an expression")]
    [InlineData("findings [0]", "column 10: '[' is not part of an expression")]
    public void APathWithASpaceInIt_IsRefused(string text, string problem)
        => Assert.Equal(problem, FlowExpression.GrammarProblem(text));

    /// <summary>
    /// An index is a whole number from 0, written in digits alone: a sign, a space or a leading zero would let one
    /// place in a list be written two ways, and is refused naming the column of its bracket.
    /// </summary>
    [Theory]
    [InlineData("findings[+1]")]
    [InlineData("findings[ 1]")]
    [InlineData("findings[1 ]")]
    [InlineData("findings[01]")]
    [InlineData("findings[-1]")]
    [InlineData("findings[x]")]
    [InlineData("findings[1")]
    public void AnIndexWrittenAnyOtherWay_IsRefused(string text)
        => Assert.Equal("the index at column 9 is not a whole number from 0, written in digits alone with no leading zero", FlowExpression.GrammarProblem(text));

    /// <summary>What the grammar does not say is refused, naming where it stopped, every refusal said whole.</summary>
    [Theory]
    [InlineData("plan +", "column 6: '+' is not part of an expression")]
    [InlineData("(plan.ok", "the expression ends before its ')' at column 9")]
    [InlineData("'unclosed", "the quote at column 1 is never closed")]
    [InlineData("plan.ok)", "column 8: ')' is not part of an expression")]
    [InlineData("@broken", "column 1: '@' does not start a value")]
    [InlineData("previous", "column 1: 'previous' names a step's work; say which one")]
    [InlineData("plan &&", "the expression ends at column 8 where a value was to be read")]
    public void WhatTheGrammarDoesNotSay_IsRefusedNamingTheColumn(string text, string said)
    {
        var problem = Assert.Throws<ArgumentException>(() => FlowExpression.Parse(text));

        Assert.Equal("text", problem.ParamName);
        Assert.Equal(said, FlowExpression.GrammarProblem(text));
    }

    /// <summary>
    /// An expression nests as deep as it is written and is read whole: a condition of ten thousand terms nested ten
    /// thousand deep, a hundred thousand '!', a group, an empty(...) and an any(...) inside each other that deep, and a
    /// path of a hundred thousand names are each parsed, read for their names, written back, typed and evaluated. They
    /// are read in a child on a small stack, so a reader, a writer, a typing or an evaluation that recursed once a level
    /// would end that child, never this run - and a bound on the nesting would refuse them. The list an any(...) looks into is
    /// read once outside every one and once inside one's test, two reads (<see cref="FlowExpression.Reads"/>).
    /// </summary>
    [Fact]
    public async Task ATenThousandTermCondition_Parses()
    {
        var answer = await ChildRun.MethodAsync(typeof(FlowExpressionTests), nameof(ReadDeep), TestContext.Current.CancellationToken);

        Assert.Equal(
            new ChildRunAnswer(
                0,
                "condition: 10000 reads, written back as read, 0 misuses, yields true\n"
                + "not: 0 reads, written back as read, 0 misuses, yields true\n"
                + "group: 0 reads, written back as true, 0 misuses, yields true\n"
                + "empty: 1 reads, written back as read, 0 misuses, yields false\n"
                + "any: 3 reads, written back as read, 0 misuses, yields true\n"
                + "path: 1 reads, written back as read, 0 misuses, yields missing\n",
                string.Empty),
            answer);
    }

    /// <summary>
    /// The child's side of <see cref="ATenThousandTermCondition_Parses"/>: each deep expression read on a small stack, and
    /// what came of it said a line each - its reads, whether it is written back as it was read, its misuses and what it
    /// yields, every path a boolean true and 'items' a list of one true.
    /// </summary>
    private static string ReadDeep() => SmallStack.Run(() =>
    {
        var condition = "t9998 && t9999";

        for (var term = 9997; term >= 0; term--)
        {
            condition = $"t{term} && ({condition})";
        }

        var any = "it";

        for (var level = 0; level < 10_000; level++)
        {
            any = $"any(items, {any})";
        }

        var deep = new (string Name, string Text)[]
        {
            ("condition", condition),
            ("not", new string('!', 100_000) + "true"),
            ("group", new string('(', 100_000) + "true" + new string(')', 100_000)),
            ("empty", string.Concat(Enumerable.Repeat("empty(", 100_000)) + "true" + new string(')', 100_000)),
            ("any", any),
            ("path", "plan" + string.Concat(Enumerable.Repeat(".ok", 99_999))),
        };

        var said = new System.Text.StringBuilder();

        foreach (var (name, text) in deep)
        {
            var expression = FlowExpression.Parse(text);
            var written = expression.Written;
            var misuses = new List<string>();

            _ = expression.TypeOf(
                path => path.Root switch
                {
                    "items" => JsonSchemaSubset.Reading.ListOf(JsonSchemaSubset.Reading.Of("boolean")),
                    "plan" => JsonSchemaSubset.Reading.Anything,
                    _ => JsonSchemaSubset.Reading.Of("boolean"),
                },
                misuses.Add);

            var value = expression.Evaluate(path => path.Root switch
            {
                "items" => FlowValue.Of(new JsonArray(true)),
                "plan" => FlowValue.Missing,
                _ => FlowValue.Of(true),
            });

            said.Append(System.Globalization.CultureInfo.InvariantCulture, $"{name}: {expression.Reads().Count} reads, written back {(written == text ? "as read" : $"as {written}")}, {misuses.Count} misuses, yields {(value.IsMissing ? "missing" : value.ToNode()!.ToJsonString())}\n");
        }

        return said.ToString();
    });

    /// <summary>A plan's output as the operator tests read it: a text, a text or null, a boolean, a whole number, a list of objects, an object.</summary>
    private static readonly IReadOnlyDictionary<string, JsonSchemaSubset.Reading> Plan = new Dictionary<string, JsonSchemaSubset.Reading>(StringComparer.Ordinal)
    {
        ["plan.title"] = JsonSchemaSubset.Reading.Of("string"),
        ["plan.maybe"] = JsonSchemaSubset.Reading.Of("string", "null"),
        ["plan.ok"] = JsonSchemaSubset.Reading.Of("boolean"),
        ["plan.flag"] = JsonSchemaSubset.Reading.Of("boolean", "null"),
        ["plan.count"] = JsonSchemaSubset.Reading.Of("integer"),
        ["plan.items"] = JsonSchemaSubset.Read(JsonNode.Parse("""
            {"type":"array","items":{"type":"object","additionalProperties":false,"properties":{"title":{"type":"string"},"ok":{"type":"boolean"}}}}
            """)!),
        ["plan.meta"] = JsonSchemaSubset.Reading.Of("object"),
    };

    /// <summary>Every misuse <paramref name="expression"/> makes, its paths read as <see cref="Plan"/> says and any other as anything.</summary>
    private static IReadOnlyList<string> Misuses(string expression)
    {
        var problems = new List<string>();

        _ = FlowExpression.Parse(expression).TypeOf(path => Plan.GetValueOrDefault(path.Whole) ?? JsonSchemaSubset.Reading.Anything, problems.Add);
        return problems;
    }

    /// <summary>
    /// Each operator is held to what it takes when the definition is loaded: '!', '&amp;&amp;'
    /// and '||' a boolean, '==' and '!=' no list and no object - two scalars of different kinds are unequal, never an
    /// error - and any a list and a test that yields a boolean for each item, whose 'it' is an item of that list. '??'
    /// and empty(...) take anything. A value that may be what the operator takes - one that may be null, or whose kind
    /// nothing says - is the run's to read.
    /// </summary>
    [Fact]
    public void EachOperator_IsHeldToWhatItTakes()
    {
        Assert.Equal(
            ["applies ! to 'plan.title', which is a text; ! takes a boolean, and nothing is read as true or as false but true and false"],
            Misuses("!plan.title"));
        Assert.Equal(
            ["applies ! to 'null', which is null; ! takes a boolean, and nothing is read as true or as false but true and false"],
            Misuses("!null"));
        Assert.Equal(
            [
                "joins 'plan.title', which is a text, with &&; && joins booleans, and nothing is read as true or as false but true and false",
                "joins 'plan.items', which is a list, with ||; || joins booleans, and nothing is read as true or as false but true and false",
            ],
            Misuses("plan.title && plan.ok || plan.items"));
        Assert.Equal(
            [
                "compares 'plan.items', which is a list, with ==; == compares two scalars, or null, and a list or an object is never one",
                "compares 'plan.meta', which is an object, with ==; == compares two scalars, or null, and a list or an object is never one",
            ],
            Misuses("plan.items == plan.meta"));
        Assert.Equal(
            ["looks into 'plan.title' with any, and it is a text; any looks into a list"],
            Misuses("any(plan.title, plan.ok)"));
        Assert.Equal(
            ["tests each item of 'plan.items' with 'it.title', which is a text; the test of any yields a boolean for each item"],
            Misuses("any(plan.items, it.title)"));
        Assert.Equal(
            ["reads 'it.titel', and each item of 'plan.items' has no property 'titel'"],
            Misuses("any(plan.items, it.titel == 'x')"));

        // What is never refused when the definition is loaded: scalars of different kinds, null, a value that may be
        // null or anything, '??' and empty(...) of anything, and an item's own boolean.
        Assert.Empty(Misuses("plan.count != 'three' && plan.maybe == null && !plan.flag && !unknown.anything"));
        Assert.Empty(Misuses("!(plan.title ?? true) && !empty(plan.items) && empty(plan.meta) && any(plan.items, it.ok)"));
    }

    /// <summary>
    /// What an expression yields is typed by its operators: every comparison, test and join a boolean, a literal its own
    /// kind, a placeholder a text, and '??' any side but the last where that side is not null, and the last as it is.
    /// </summary>
    [Fact]
    public void WhatAnExpressionYields_IsTypedByItsOperators()
    {
        static IReadOnlyList<string>? Kinds(string expression)
            => FlowExpression.Parse(expression).TypeOf(path => Plan.GetValueOrDefault(path.Whole) ?? JsonSchemaSubset.Reading.Anything, _ => { }).Kinds;

        Assert.Equal(["boolean"], Kinds("plan.title == 'x' || any(plan.items, it.ok)"));
        Assert.Equal(["boolean"], Kinds("!empty(plan.title)"));
        Assert.Equal(["string"], Kinds("plan.maybe ?? 'none'"));
        Assert.Equal(["string", "boolean", "null"], Kinds("plan.maybe ?? plan.flag ?? null"));
        Assert.Equal(["string"], Kinds("{plan.count}"));
        Assert.Equal(["integer"], Kinds("7"));
        Assert.Equal(["number"], Kinds("0.5"));
        Assert.Equal(["null"], Kinds("null"));
        Assert.Equal(["object", "array", "string", "integer", "number", "boolean"], Kinds("unknown.anything ?? 'x'"));
    }

    /// <summary>
    /// An expression is written back from its tree as one would write it - spaced, and parenthesized only where the
    /// grammar needs it - so a refusal quotes a part of it readably, and what it writes reads back as the same tree.
    /// </summary>
    [Theory]
    [InlineData("a||b&&c", "a || b && c")]
    [InlineData("(a || b) && c", "(a || b) && c")]
    [InlineData("!(a == b)", "!(a == b)")]
    [InlineData("!a ?? b", "!a ?? b")]
    [InlineData("(!a) ?? b", "(!a) ?? b")]
    [InlineData("(a ?? b) == 'x'", "a ?? b == 'x'")]
    [InlineData("any(review.findings,it.severity!='low')", "any(review.findings, it.severity != 'low')")]
    [InlineData("union(item.tests,implement.latest.tests , null)", "union(item.tests, implement.latest.tests, null)")]
    [InlineData("empty( x ) && {plan.title} == \"it's\"", "empty(x) && {plan.title} == \"it's\"")]
    [InlineData("a.b[2].c != 0.5 && d == null && e != true", "a.b[2].c != 0.5 && d == null && e != true")]
    public void AnExpression_IsWrittenBackAsItReads(string text, string written)
    {
        Assert.Equal(written, FlowExpression.Parse(text).Written);
        Assert.Equal(written, FlowExpression.Parse(written).Written);
    }

    /// <summary>
    /// <c>union(list, ...)</c> joins lists: typed, each part must be a list or null - a list whose members are what any
    /// part's may hold - and read, it yields each value once in the order first read, a null part read as none and any
    /// other value unreadable, saying which part and what it was.
    /// </summary>
    [Fact]
    public void UnionJoinsLists_EachValueOnce_AndRefusesWhatIsNoList()
    {
        static IReadOnlyList<string>? Kinds(string expression)
            => FlowExpression.Parse(expression).TypeOf(path => Plan.GetValueOrDefault(path.Whole) ?? JsonSchemaSubset.Reading.Anything, _ => { }).Kinds;

        Assert.IsType<FlowExpression.Union>(FlowExpression.Parse("union(plan.items, plan.items)"));
        Assert.Equal(["union", "plan", "plan"], FlowExpression.Parse("union(plan.items, plan.meta)").Reads().Select(read => read.Root));
        Assert.Equal(["array"], Kinds("union(plan.items, null)"));
        Assert.Equal(
            ["joins 'plan.title', which is a text, with union; union joins lists", "joins 'plan.count', which is a whole number, with union; union joins lists"],
            Misuses("union(plan.items, plan.title, plan.count)"));
        Assert.Empty(Misuses("union(plan.items, plan.maybe ?? null, unknown.anything)"));

        var values = new Dictionary<string, JsonNode?>(StringComparer.Ordinal)
        {
            ["planned"] = JsonNode.Parse("""["Alpha", "Beta"]"""),
            ["added"] = JsonNode.Parse("""["Beta", "Gamma", "Alpha"]"""),
            ["none"] = null,
            ["text"] = "Alpha",
        };

        Assert.Equal("""["Alpha","Beta","Gamma"]""", Evaluate("union(planned, none, added)", values).ToNode()!.ToJsonString());
        Assert.Equal("[]", Evaluate("union(none)", values).ToNode()!.ToJsonString());
        Assert.Equal(
            "'text' is a text, and union joins lists",
            Assert.Throws<UnresolvedReadException>(() => _ = Evaluate("union(planned, text)", values)).Message);
    }

    /// <summary>
    /// <c>union</c> keeps each value once at work linear in what it joins, values alike whatever the order of their members:
    /// each is found among those it holds in one step (<see cref="JsonWalk.BySaid"/>), every node it hashes or compares
    /// counted. Red where a value is looked for among every value joined so far, compared through the same likeness. Counted
    /// at 20, 40 and 60 values a list, where two of them hashed alike would be one chance in some millions: past that a set's
    /// look meets values hashed alike that are not, whose comparing grows faster than the count.
    /// </summary>
    [Fact]
    public void AUnion_KeepsEachValueOnce_AtWorkLinearInWhatItJoins()
        => LinearWork.Holds(
            size =>
            {
                var values = new Dictionary<string, JsonNode?>(StringComparer.Ordinal)
                {
                    ["planned"] = new JsonArray([.. Enumerable.Range(0, size).Select(at => (JsonNode?)new JsonObject { ["name"] = $"n{at}", ["at"] = at })]),
                    ["added"] = new JsonArray([.. Enumerable.Range(0, size).Select(at => (JsonNode?)new JsonObject { ["at"] = at, ["name"] = $"n{at}" })]),
                };

                return () => Assert.Equal(size, Evaluate("union(planned, added)", values).ToNode()!.AsArray().Count);
            },
            20,
            "what union joins");

    /// <summary>
    /// Two values are compared by the one likeness of values (<see cref="JsonWalk.Same"/>, which <see cref="JsonWalk.BySaid"/>
    /// and so <c>union</c> compare by) a counted step a pair of nodes, however deep, an object's members alike whatever their
    /// order and a value that differs in its deepest member told apart: a value of 2n + 2 nodes compared with one alike and
    /// with one apart at the bottom, 4n + 4 steps - so a look through values by their likeness is counted as their hashing is,
    /// and on a stack of its own at any depth. Red where comparing counts nothing, or a comparison a step (JsonWalk.Same), which
    /// a union that looks through every value joined so far would then hide, or where it recurses.
    /// </summary>
    [Fact]
    public void TwoValues_AreComparedAlike_ACountedStepANode()
    {
        static Func<int, Action> Compared() => size =>
        {
            JsonNode Deep(bool reversed, int deepest)
            {
                JsonNode node = new JsonArray(JsonValue.Create(deepest));

                for (var level = 0; level < size; level++)
                {
                    node = reversed ? new JsonObject { ["at"] = level, ["down"] = node } : new JsonObject { ["down"] = node, ["at"] = level };
                }

                return node;
            }

            var (one, alike, apart) = (Deep(reversed: false, 0), Deep(reversed: true, 0), Deep(reversed: true, 1));

            return () =>
            {
                Assert.True(JsonWalk.BySaid.Equals(one, alike));
                Assert.False(JsonWalk.BySaid.Equals(one, apart));
            };
        };

        Assert.Equal([84L, 164L, 244L], LinearWork.Holds(Compared(), 20));

        // At any depth, on lists one inside the next: a comparison that recursed would spend the stack.
        LinearWork.HoldsAtAnySize(
            size =>
            {
                JsonNode Deep(int deepest)
                {
                    JsonNode node = JsonValue.Create(deepest);

                    for (var level = 0; level < size; level++)
                    {
                        node = new JsonArray(node);
                    }

                    return node;
                }

                var (one, alike, apart) = (Deep(0), Deep(0), Deep(1));

                return () =>
                {
                    Assert.True(JsonWalk.BySaid.Equals(one, alike));
                    Assert.False(JsonWalk.BySaid.Equals(one, apart));
                };
            },
            "a comparison of values at any depth");
    }

    /// <summary>
    /// Values that hold the same objects in another order are hashed apart by their structure (<see cref="JsonWalk.BySaid"/>),
    /// so values of a list grouped by their likeness - a union's, a flow's places' - are each found in one look: a list's
    /// orderings of six objects, [{"x":0},{"x":1},..] and on, kept once each at work linear in how many there are. Red where a
    /// value's hash adds up what stands at each place whatever holds it (JsonWalk.HashOf), which hashes every ordering alike
    /// and makes each look compare it with every one kept before.
    /// </summary>
    [Fact]
    public void ValuesHoldingTheSameObjectsInAnotherOrder_AreHashedApart_AndGroupedAtLinearWork()
        => LinearWork.Holds(
            size =>
            {
                var orders = new List<JsonNode?>();
                int[] order = [0, 1, 2, 3, 4, 5];

                while (orders.Count < size)
                {
                    orders.Add(new JsonArray([.. order.Select(value => (JsonNode?)new JsonObject { ["x"] = value })]));
                    var turn = order.Length - 2;

                    while (order[turn] > order[turn + 1])
                    {
                        turn--;
                    }

                    var swap = order.Length - 1;

                    while (order[swap] < order[turn])
                    {
                        swap--;
                    }

                    (order[turn], order[swap]) = (order[swap], order[turn]);
                    Array.Reverse(order, turn + 1, order.Length - turn - 1);
                }

                return () => Assert.Equal(size, orders.Distinct(JsonWalk.BySaid).Count());
            },
            20,
            "values grouped by their likeness");

    /// <summary>
    /// The scanner reads a path of a hundred thousand names in one pass, as one read: it never recurses once for each
    /// name, so no text can spend the stack of the process that reads it.
    /// </summary>
    [Fact]
    public void TheScanner_ReadsAPathOfAnyLength_InOnePass()
    {
        var path = "plan" + string.Concat(Enumerable.Repeat(".ok", 99_999));

        var read = Assert.Single(WorkflowExpressions.ReadsOf(path));

        Assert.Equal("plan", read.Root);
        Assert.Equal(100_000, read.Names.Count);
    }

    /// <summary>
    /// What the run's own reads yield, as one object keyed by the read's root: the tree walks the names after the root,
    /// so the delegate answers the root alone.
    /// </summary>
    private static FlowValue Evaluate(string expression, IReadOnlyDictionary<string, JsonNode?> values)
        => FlowExpression.Parse(expression).Evaluate(path => values.TryGetValue(path.Root, out var value) ? FlowValue.Of(value) : FlowValue.Missing);

    /// <summary>
    /// The join, the comparison and the test evaluate as the grammar says: short-circuiting left to right, so a term
    /// after one that settles the join is never read.
    /// </summary>
    [Fact]
    public void JoinsEvaluateLeftToRight_ShortCircuiting()
    {
        var read = new List<string>();

        FlowValue EvaluateOf(string expression)
            => FlowExpression.Parse(expression).Evaluate(path =>
            {
                read.Add(path.Whole);
                return FlowValue.Of(path.Root switch
                {
                    "a" => true,
                    "b" => false,
                    "c" => false,
                    _ => false,
                });
            });

        Assert.True(EvaluateOf("a || b").AsBoolean("x"));
        Assert.Equal(["a"], read);

        read.Clear();
        Assert.False(EvaluateOf("b && a").AsBoolean("x"));
        Assert.Equal(["b"], read);

        read.Clear();
        Assert.False(EvaluateOf("(a || b) && c && a").AsBoolean("x"));
        Assert.Equal(["a", "c"], read);
    }

    /// <summary>
    /// <c>??</c> yields the first side that is there and not null - Missing and null both fall through - and the last
    /// side as it is; <c>empty(...)</c> is true of Missing, null, an empty text, an empty list and an empty object.
    /// </summary>
    [Fact]
    public void CoalesceFallsThroughMissingAndNull_EmptyTakesEverythingEmpty()
    {
        var values = new Dictionary<string, JsonNode?>(StringComparer.Ordinal)
        {
            ["gone"] = null,
            ["text"] = "",
            ["list"] = new JsonArray(),
            ["map"] = new JsonObject(),
            ["full"] = "x",
        };

        Assert.True(Evaluate("gone.missing ?? gone ?? 'none' == 'none'", values).AsBoolean("x"));
        Assert.True(Evaluate("empty(gone.nothere) && empty(gone) && empty(text) && empty(list) && empty(map)", values).AsBoolean("x"));
        Assert.False(Evaluate("empty(full)", values).AsBoolean("x"));
        Assert.True(Evaluate("gone ?? full == 'x'", values).AsBoolean("x"));
    }

    /// <summary>
    /// A comparison compares two scalars, or null: null equals only null, numbers compare as numbers however each is
    /// written, texts compare Ordinal, and values of different kinds are unequal - never an error.
    /// </summary>
    [Fact]
    public void AComparison_ComparesScalarsOrNull_AndUnlikeKindsAreUnequal()
    {
        var values = new Dictionary<string, JsonNode?>(StringComparer.Ordinal)
        {
            ["n"] = JsonValue.Create(1),
            ["m"] = JsonValue.Create(1.0),
            ["s"] = "one",
            ["z"] = null,
        };

        Assert.True(Evaluate("n == m && n == 1 && m != 2", values).AsBoolean("x"));
        Assert.True(Evaluate("z == null && null == z", values).AsBoolean("x"));
        Assert.True(Evaluate("z != s && s != n && s == 'one'", values).AsBoolean("x"));
        Assert.True(Evaluate("n != '1' && s != null", values).AsBoolean("x"));
    }

    /// <summary>
    /// <c>any(list, test)</c> looks into a list with <c>it</c> bound to each member: an empty list yields false, a
    /// member that meets the test true, and a list that is Missing or null refuses the read.
    /// </summary>
    [Fact]
    public void AnyLooksIntoAList_BindingItToEachMember()
    {
        var findings = new JsonArray(
            new JsonObject { ["severity"] = "low" },
            new JsonObject { ["severity"] = "high", ["production"] = true });

        var values = new Dictionary<string, JsonNode?>(StringComparer.Ordinal)
        {
            ["findings"] = findings,
            ["none"] = new JsonArray(),
        };

        Assert.True(Evaluate("any(findings, it.severity == 'high')", values).AsBoolean("x"));
        Assert.True(Evaluate("any(findings, (it.production ?? false) && it.severity != 'low')", values).AsBoolean("x"));
        Assert.False(Evaluate("any(none, it == 'x')", values).AsBoolean("x"));
        Assert.True(Evaluate("!any(findings, it.severity == 'nonsense')", values).AsBoolean("x"));
    }

    /// <summary>
    /// An operator that needs something definite - a boolean, a scalar to compare, a list to look into - refuses
    /// Missing and values of the wrong kind: the step that read it failed with 12, and the refusal names the part.
    /// </summary>
    [Fact]
    public void AnOperatorThatNeedsSomethingDefinite_RefusesMissingAndWrongKinds()
    {
        var values = new Dictionary<string, JsonNode?>(StringComparer.Ordinal)
        {
            ["text"] = "x",
            ["list"] = new JsonArray(),
        };

        Assert.Throws<UnresolvedReadException>(() => _ = Evaluate("!nowhere.atall", values).AsBoolean("x"));
        Assert.Throws<UnresolvedReadException>(() => _ = Evaluate("nowhere.atall == 'x'", values));
        Assert.Throws<UnresolvedReadException>(() => _ = Evaluate("nowhere.atall != 'x'", values));
        Assert.Throws<UnresolvedReadException>(() => _ = Evaluate("!text", values).AsBoolean("x"));
        Assert.Throws<UnresolvedReadException>(() => _ = Evaluate("any(nowhere.list, it == 'x')", values).AsBoolean("x"));
        Assert.Throws<UnresolvedReadException>(() => _ = Evaluate("list == 'x'", values));
    }

    /// <summary>A path walks keys and indexes into what its root yields, and a step that finds nothing leaves it Missing.</summary>
    [Fact]
    public void APathWalksKeysAndIndexes_AndAStepThatFindsNothingLeavesItMissing()
    {
        var values = new Dictionary<string, JsonNode?>(StringComparer.Ordinal)
        {
            ["plan"] = new JsonObject
            {
                ["items"] = new JsonArray(JsonValue.Create("first"), JsonValue.Create("second")),
                ["title"] = "the plan",
            },
        };

        Assert.True(Evaluate("plan.items[1] == 'second' && plan.title == 'the plan'", values).AsBoolean("x"));
        Assert.True(Evaluate("plan.items[9] ?? 'none' == 'none'", values).AsBoolean("x"));
        Assert.True(Evaluate("plan.nothere ?? 'none' == 'none'", values).AsBoolean("x"));
    }

    /// <summary>
    /// A path is read in work linear in its steps however deep it goes - a <c>when</c> over a value 1,000 deep, and 2,000 and
    /// 3,000 - each step looking down the value as the run holds it (<see cref="FlowDown.Through"/>), and only the end made the
    /// run's own; a step that finds nothing ends it Missing. Red where each step copies all that stands below it (each step
    /// through FlowValue.Member or FlowValue.At, the value taken whole as each is reached), so a path's work grows as the
    /// square of its depth.
    /// </summary>
    [Fact]
    public void ADeepPath_IsReadAtWorkLinearInItsSteps()
        => LinearWork.Holds(
            size =>
            {
                JsonNode deep = JsonValue.Create(1);

                for (var level = 0; level < size; level++)
                {
                    deep = new JsonObject { ["k"] = deep };
                }

                var values = new Dictionary<string, JsonNode?>(StringComparer.Ordinal) { ["a"] = deep };
                var found = FlowExpression.Parse("a" + string.Concat(Enumerable.Repeat(".k", size)) + " == 1");
                var missed = FlowExpression.Parse("a" + string.Concat(Enumerable.Repeat(".k", size)) + ".k ?? 'none' == 'none'");

                return () =>
                {
                    Assert.True(found.Evaluate(path => values.TryGetValue(path.Root, out var value) ? FlowValue.Of(value) : FlowValue.Missing).AsBoolean("when"));
                    Assert.True(missed.Evaluate(path => values.TryGetValue(path.Root, out var value) ? FlowValue.Of(value) : FlowValue.Missing).AsBoolean("when"));
                };
            },
            1000,
            "the steps of a path",
            copies: true);

    /// <summary>A placeholder is filled as a template fills it: the value it names, written as text.</summary>
    [Fact]
    public void APlaceholder_IsFilledAsATemplateFillsIt()
    {
        var values = new Dictionary<string, JsonNode?>(StringComparer.Ordinal)
        {
            ["os"] = "linux",
        };

        Assert.True(Evaluate("{os} == 'linux'", values).AsBoolean("x"));
        Assert.Throws<UnresolvedReadException>(() => _ = Evaluate("{nowhere}", values).AsBoolean("x"));
    }

    /// <summary>
    /// A placeholder inside an expression is read as the one path it names (<see cref="FlowExpression.Placeholder.PathIn"/>):
    /// one that parses as no single path - a ?? of two - is refused where the run reads it, saying so, never read as either
    /// side; and one that names a path is among the paths the expression reads. Red where the run reads such a placeholder
    /// as an expression of its own, or the paths an expression reads take what the placeholder holds another way.
    /// </summary>
    [Fact]
    public void APlaceholderNamingNoSinglePath_IsRefusedWhereTheRunReadsIt()
    {
        var values = new Dictionary<string, JsonNode?>(StringComparer.Ordinal)
        {
            ["run"] = new JsonObject { ["name"] = "a", ["failed"] = false },
        };

        var refused = Assert.Throws<UnresolvedReadException>(() => Evaluate("{run.name ?? run.failed} == 'a'", values));

        Assert.Equal("{run.name ?? run.failed} names no path", refused.Message);
        Assert.True(Evaluate("{run.name} == 'a'", values).AsBoolean("x"));
        Assert.Equal(["run.failed", "run.name"], FlowExpression.Parse("{run.name} == 'a' || run.failed").Paths().Select(path => path.Whole).Order(StringComparer.Ordinal));
        Assert.Empty(FlowExpression.Parse("{run.name ?? run.failed} == 'a'").Paths());
    }

    /// <summary>
    /// A list or an object fills a template as JSON escaped only where JSON must: a text inside it reaches the prompt as
    /// it was written - an apostrophe, angle brackets, an ampersand, a word in another script - and a quote or a
    /// backslash as JSON escapes them - at whatever depth it nests.
    /// </summary>
    [Fact]
    public void AListFillsATemplate_AsJsonWithItsTextsAsWritten()
    {
        var value = FlowValue.Of(new JsonArray("item 'one''s class <b> & ação", "a \"quote\" and a \\ back"));

        Assert.Equal("""["item 'one''s class <b> & ação","a \"quote\" and a \\ back"]""", value.AsTemplateText());

        JsonNode deep = new JsonArray("x");

        for (var level = 1; level < 2000; level++)
        {
            deep = new JsonArray(deep);
        }

        Assert.Equal(new string('[', 2000) + "\"x\"" + new string(']', 2000), FlowValue.Of(deep).AsTemplateText());
    }

    /// <summary>
    /// A value is the run's own copy: the JSON it was made of can change after and the value does not, and the list it
    /// hands out is a copy, so nothing that holds one - a step's runner given its work item among them - changes what
    /// another reads.
    /// </summary>
    [Fact]
    public void AValueIsItsOwnCopy_NothingOutsideItChangesIt()
    {
        var made = new JsonObject { ["tags"] = new JsonArray(JsonValue.Create("a")) };
        var value = FlowValue.Of(made);

        ((JsonArray)made["tags"]!).Add("from outside");
        value.Member("tags").AsList("tags").Add("from a holder");

        Assert.Equal("""{"tags":["a"]}""", value.ToNode()!.ToJsonString());
    }

    /// <summary>A dotted placeholder is a path like any other: its first name is the root the reader is asked for, and the names after it are walked.</summary>
    [Fact]
    public void ADottedPlaceholder_ReadsItsRootAndWalksTheRest()
    {
        var values = new Dictionary<string, JsonNode?>(StringComparer.Ordinal)
        {
            ["orient"] = new JsonObject { ["branch"] = "main" },
        };

        Assert.True(Evaluate("{orient.branch} == 'main'", values).AsBoolean("x"));
        Assert.Throws<UnresolvedReadException>(() => _ = Evaluate("{orient.nothere} == 'main'", values));
    }

    /// <summary>
    /// A reader may walk the first keys of a path itself - a group's member, which only it can find - and says how many:
    /// the tree walks only the steps after them, never the ones the reader consumed again, an index as well as a name. One
    /// that says it walked more than the path holds is a defect.
    /// </summary>
    [Fact]
    public void AReaderThatWalkedAPathsFirstKeys_LeavesTheTreeTheRest()
    {
        var member = FlowValue.Of(new JsonObject { ["verdict"] = "ok" });

        var read = FlowExpression.Parse("review.correctness.verdict == 'ok'")
            .Evaluate(path => new FlowExpression.PathRead(member, path.Root == "review" ? 1 : 0));

        Assert.True(read.AsBoolean("x"));
        Assert.True(FlowExpression.Parse("plan[0].verdict == 'ok'").Evaluate(path => new FlowExpression.PathRead(member, path.Root == "plan" ? 1 : 0)).AsBoolean("x"));
        Assert.Equal(
            "The reader of 'plan[0].x' says it walked 3 of its 2 steps.",
            Assert.Throws<InvalidOperationException>(() => FlowExpression.Parse("plan[0].x").Evaluate(path => new FlowExpression.PathRead(member, 3))).Message);
    }
}
