using System.Text.Json.Nodes;
using DssHarness.Core.Orchestration.Flow;

namespace DssHarness.Tests;

/// <summary>
/// The one reader of which text each template key of a step holds: the definition's check reads them, and the engine
/// fills them where a step starts - every key a type marks, a pause's question left to its asking.
/// </summary>
public sealed class FlowStepTemplatesTests
{
    private static WorkflowStep Step(string text)
        => WorkflowFileParser.Parse("workflows/flow/flow.yml", $"""
            name: flow
            steps:
            {text}
            """).Steps.Single();

    private static string? Upper(string template, out string? problem)
    {
        problem = null;
        return template.ToUpperInvariant();
    }

    /// <summary>Every key a step type marks a template is read by its texts, whatever type marks it: none is left unread.</summary>
    [Fact]
    public void EveryKeyATypeMarks_IsReadByItsTexts()
    {
        foreach (var type in WorkflowStepTypes.All)
        {
            foreach (var key in type.TemplateKeys)
            {
                Assert.Empty(FlowStepTemplates.Texts(new WorkflowStep { Name = "x", Type = type.Type }, key));
            }
        }
    }

    /// <summary>
    /// Each template key is filled where the step starts - a scalar whole, a list member by member, a map value by value,
    /// in the order the definition gives them - and a pause's question is left as written, for the pause fills it as it
    /// asks; the keys that are no templates are left as written too.
    /// </summary>
    [Fact]
    public void EachTemplateKey_IsFilled_AndAPausesQuestionIsLeftToItsAsking()
    {
        var commit = FlowStepTemplates.Fill(Step("""
              - name: save
                type: commit
                message: 'the {input.what}'
                variables: { scope: '{input.scope}', kind: fix }
            """), Upper, out _, out _)!;
        var pullRequest = FlowStepTemplates.Fill(Step("""
              - name: open
                type: pull-request
                title: 'add {input.what}'
                body: body.md
                base: '{input.base}'
            """), Upper, out _, out _)!;
        var anchors = FlowStepTemplates.Fill(Step("""
              - name: balance
                type: anchor-balance
                base: '{input.base}'
            """), Upper, out _, out _)!;
        var ci = FlowStepTemplates.Fill(Step("""
              - name: ci
                type: ci-read
                branch: '{input.branch}'
            """), Upper, out _, out _)!;
        var wait = FlowStepTemplates.Fill(Step("""
              - name: wait
                type: ci-wait
                commit: '{input.sha}'
            """), Upper, out _, out _)!;
        var reader = FlowStepTemplates.Fill(Step("""
              - name: triage
                type: reason
                agent: triage
                commit: '{orient.startCommit}'
                prompt: prompts/triage.md
                outputs: schemas/triage.schema.json
            """), Upper, out _, out _)!;
        var pause = FlowStepTemplates.Fill(Step("""
              - name: ask
                type: pause
                question: 'go on with {input.what}?'
            """), Upper, out _, out _)!;
        var run = FlowStepTemplates.Fill(Step("""
              - name: shape
                type: run
                runner: tidy
                inputs: { first: '{input.a}', second: '{input.b}' }
            """), Upper, out _, out _)!;

        Assert.Equal("THE {INPUT.WHAT}", commit.Message);
        Assert.Equal(["scope", "kind"], commit.Variables.Keys);
        Assert.Equal(["{INPUT.SCOPE}", "FIX"], commit.Variables.Values);
        Assert.Equal(("ADD {INPUT.WHAT}", "{INPUT.BASE}", "body.md"), (pullRequest.Title, pullRequest.Base, pullRequest.Body));
        Assert.Equal("{INPUT.BASE}", anchors.Base);
        Assert.Equal("{INPUT.BRANCH}", ci.Branch);
        Assert.Equal("{INPUT.SHA}", wait.Commit);

        // A reason step's commit - the one its tree starts at - is filled as a CI wait's is; its files are not templates.
        Assert.Equal(("{ORIENT.STARTCOMMIT}", "triage", "prompts/triage.md"), (reader.Commit, reader.Agent, reader.Prompt));
        Assert.Equal("go on with {input.what}?", pause.Question);
        Assert.Equal(("tidy", "{INPUT.A}", "{INPUT.B}"), (run.Runner, run.Inputs["first"], run.Inputs["second"]));
    }

    /// <summary>
    /// A key whose text cannot be filled is named with why, and nothing of the step is handed on; a test's exclusion or
    /// label that fills to nothing is not given; its affected and noTests are filled as they read; and its filter, a
    /// list the engine reads where the step starts, is handed on as written, never filled.
    /// </summary>
    [Fact]
    public void AKeyThatCannotBeFilled_IsNamed_AndOneFilledToNothingIsNotGiven()
    {
        var step = Step("""
              - name: verify
                type: test
                filter: 'union(input.units, run.affectedTests)'
                exclude: ['{input.skip}', slow]
                labels: ['{input.label}']
                affected: '{input.key}'
                noTests: 'none: {input.reason}'
            """);

        Assert.Null(FlowStepTemplates.Fill(step, Unreadable, out var key, out var problem));
        Assert.Equal(("exclude", "'{input.skip}' reads nothing"), (key, problem));

        var empty = FlowStepTemplates.Fill(step, Empty, out key, out problem)!;

        Assert.Equal((null, null), (key, problem));
        Assert.Equal("union(input.units, run.affectedTests)", empty.Filter!.Expression);
        Assert.Equal(["slow"], empty.Exclude);
        Assert.Empty(empty.Labels);
        Assert.Equal((string.Empty, "none: {input.reason}"), (empty.Affected, empty.NoTests));

        static string? Unreadable(string template, out string? problem)
        {
            problem = template == "{input.skip}" ? $"'{template}' reads nothing" : null;
            return problem is null ? template : null;
        }

        static string? Empty(string template, out string? problem)
        {
            problem = null;
            return template.StartsWith('{') ? string.Empty : template;
        }
    }

    /// <summary>
    /// The classes of the work item a reason step's prompt reads (<see cref="FlowStepTemplates.ClassesOf"/>), read by the
    /// reader the template's fill reads by: a prompt that reads <c>{input.item.classes}</c> - or <c>{item.classes}</c>, as
    /// a step of the flow's own names the <c>forEach</c> variable - is handed what that read yields, taken apart from what
    /// the reader holds, and one that reads one class (<c>{input.item.classes[1]}</c>) that class alone; one that reads no
    /// classes, or whose read yields none - nothing in scope, an item that declares none - is handed nothing.
    /// </summary>
    [Fact]
    public void APromptThatReadsTheItemsClasses_IsHandedThemAsItsReaderReadsThem_AndOneThatReadsNoneIsHandedNothing()
    {
        var item = JsonNode.Parse("""{"title": "one", "classes": [{"id": "C1"}, {"id": "C2"}]}""")!;
        var input = new JsonObject { ["item"] = item.DeepClone() };

        var throughInput = FlowStepTemplates.ClassesOf("The classes you are closing:\n\n{input.item.classes}", Reader(("input", input)));
        var throughItem = FlowStepTemplates.ClassesOf("The classes you are closing:\n\n{item.classes}", Reader(("item", item)));
        var one = FlowStepTemplates.ClassesOf("The class you are closing:\n\n{input.item.classes[1]}", Reader(("input", input)));

        Assert.Equal("""[{"id":"C1"},{"id":"C2"}]""", throughInput!.ToJsonString());
        Assert.Equal(throughInput!.ToJsonString(), throughItem!.ToJsonString());
        Assert.Equal("""[{"id":"C2"}]""", one!.ToJsonString());

        // Every placeholder that shows a class hands it, each class once, in the order the prompt shows them: one that shows
        // the first alone hides none of those a later one shows.
        Assert.Equal("""[{"id":"C1"},{"id":"C2"}]""", FlowStepTemplates.ClassesOf("First: {input.item.classes[0]}. All:\n{input.item.classes}", Reader(("input", input)))!.ToJsonString());
        Assert.Equal("""[{"id":"C2"},{"id":"C1"}]""", FlowStepTemplates.ClassesOf("{input.item.classes[1]} {input.item.classes[0]}", Reader(("input", input)))!.ToJsonString());

        // Taken apart from what the reader holds: what the step does of its classes does not touch the item the run holds.
        Assert.Equal(2, item["classes"]!.AsArray().Count);
        throughItem.Add(JsonNode.Parse("""{"id":"C3"}"""));
        Assert.Equal(2, item["classes"]!.AsArray().Count);

        Assert.Null(FlowStepTemplates.ClassesOf("Build this work item: {input.item.title}.", Reader(("input", input))));
        Assert.Null(FlowStepTemplates.ClassesOf("The classes you are closing:\n\n{input.item.classes}", Reader()));
        Assert.Null(FlowStepTemplates.ClassesOf("The classes you are closing:\n\n{input.item.classes}", Reader(("input", JsonNode.Parse("""{"item": {"title": "one", "noClass": "nothing to decide"}}""")))));
    }

    /// <summary>
    /// A placeholder that reads the classes on a side of an operator is read as the fill parses it (<see cref="WorkflowExpressions.PlaceholderReads"/>),
    /// and hands what the fill shows of it, whole: <c>{item.classes ?? input.item.classes}</c> hands the item's classes
    /// where it has them and the input's where it has none, as the prompt shows them. Red where the prompt's placeholders
    /// are read whole as one dotted name, which reads no classes.
    /// </summary>
    /// <remarks>What each placeholder yields decides, not what it reads: <see cref="APlaceholderIsToldByWhatItYields_SoATestOfTheClassesHidesNoneOfThem"/>.</remarks>
    [Fact]
    public void APlaceholderReadingTheClassesOnASideOfAnOperator_HandsWhatTheFillShows()
    {
        var input = new JsonObject { ["item"] = JsonNode.Parse("""{"title": "one", "classes": [{"id": "C1"}]}""") };
        var item = JsonNode.Parse("""{"title": "one", "classes": [{"id": "C2"}]}""");
        const string Prompt = "The classes you are closing:\n\n{item.classes ?? input.item.classes}";

        Assert.Equal("""[{"id":"C2"}]""", FlowStepTemplates.ClassesOf(Prompt, Reader(("input", input), ("item", item)))!.ToJsonString());
        Assert.Equal("""[{"id":"C1"}]""", FlowStepTemplates.ClassesOf(Prompt, Reader(("input", input)))!.ToJsonString());
        Assert.Null(FlowStepTemplates.ClassesOf("Build: {item.title ?? input.item.title}.", Reader(("input", input), ("item", item))));
    }

    /// <summary>
    /// The placeholder that hands the classes is told by what it yields, not by what it reads: one that only tests them - an
    /// <c>empty(...)</c>, an <c>any(...)</c>, a comparison - or that takes another value on its other side is passed over for
    /// the next that shows them; one that shows another value alone hands none; and a join hands the members it took from the
    /// classes. Red where the first placeholder that reads the classes decides.
    /// </summary>
    [Theory]
    [InlineData("Any: {!empty(input.item.classes)}. The classes:\n{input.item.classes}", """[{"id":"C1"}]""")]
    [InlineData("Any: {any(input.item.classes, it.id == 'C1')}. The classes:\n{input.item.classes}", """[{"id":"C1"}]""")]
    [InlineData("First: {input.item.classes[0].id != null}. The class:\n{input.item.classes[0]}", """[{"id":"C1"}]""")]
    [InlineData("Sites: {input.item.sites ?? input.item.classes}. The classes:\n{input.item.classes}", """[{"id":"C1"}]""")]
    [InlineData("{item.classes} {input.item.classes}", """[{"id":"C1"}]""")]
    [InlineData("Both: {union(input.item.sites, input.item.classes)}", """[{"id":"C1"}]""")]
    [InlineData("Sites: {input.item.sites ?? input.item.classes}", null)]
    [InlineData("Any: {!empty(input.item.classes)}", null)]
    public void APlaceholderIsToldByWhatItYields_SoATestOfTheClassesHidesNoneOfThem(string prompt, string? classes)
    {
        var input = new JsonObject { ["item"] = JsonNode.Parse("""{"title": "one", "sites": [{"id": "S1"}], "classes": [{"id": "C1"}]}""") };
        var item = JsonNode.Parse("""{"title": "one", "classes": null}""");

        Assert.Equal(classes, FlowStepTemplates.ClassesOf(prompt, Reader(("input", input), ("item", item)))?.ToJsonString());
    }

    /// <summary>A reader of the values given, each by its root; any other root reads nothing.</summary>
    private static Func<FlowExpression.Path, FlowExpression.PathRead> Reader(params (string Root, JsonNode? Value)[] roots)
        => path => roots.FirstOrDefault(root => string.Equals(root.Root, path.Root, StringComparison.Ordinal)) is { Root: not null } found
            ? new(FlowValue.Of(found.Value), 0)
            : new(FlowValue.Missing, 0);
}
