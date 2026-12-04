using System.Text.Json.Nodes;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Platform;
using DssHarness.Core.Testing.Shards;

namespace DssHarness.Tests;

/// <summary>
/// The workflow that builds a way to run a leg's tests in shards: the one the implementation workflow uses, and the one
/// this tool ships beside it, which runs that on its own.
/// </summary>
public sealed class ShardTestsWorkflowTests
{
    private const string Name = UnshardedLegs.Workflow;

    private const string Nested = $"{Name}/{Name}.yml";

    /// <summary>
    /// The workflow run on its own holds to every rule a repository's does. It asks for the leg and the count, as the
    /// refusal that names it gives them, and its steps are the run's facts and graph, the one workflow both use, and the
    /// triage an issue a step meets is raised to.
    /// </summary>
    [Fact]
    public void The_workflow_run_on_its_own_holds_to_every_rule()
    {
        var definition = WorkflowTemplates.ShippedDefinition(Name);

        Assert.Equal(["orient", "codebase", "split", "triage-pre-existing-issue"], definition.Steps.Select(step => step.Name));
        Assert.Equal((84, 3, 31), (Count(definition.Steps), Count(definition.Recover!.Steps), Count(definition.Steps, "reason")));
        Assert.Equal(
            [(UnshardedLegs.LegInput, true), (UnshardedLegs.ShardsInput, true), ("request", false)],
            definition.Inputs.Select(input => (input.Name, input.Required)));
        Assert.Contains(
            $"run-orchestrator {Name} --input {UnshardedLegs.LegInput}=<leg> --input {UnshardedLegs.ShardsInput}=<n>",
            WorkflowTemplates.TextOf($"{Name}.yml", Name)!,
            StringComparison.Ordinal);
        Assert.Equal("input.leg, orient, input.shards", string.Join(", ", At(definition.Steps, "split").With.OrderBy(with => with.Key, StringComparer.Ordinal).Select(with => with.Value)));
    }

    /// <summary>
    /// Its recovery puts nothing right by itself: a failure, and an issue that has to be fixed first, are each asked of a
    /// person, whose answer runs the step again - its agent's tree first given what the main tree holds by then (take-in). So its triage never sends an issue to a later round, which it has not.
    /// </summary>
    [Fact]
    public void The_workflow_run_on_its_own_asks_a_person_where_the_other_would_put_a_failure_right()
    {
        var recover = WorkflowTemplates.ShippedDefinition(Name).Recover!;

        Assert.Equal(("failed-step", "pause"), (recover.OnSuccess, recover.OnFailure));
        Assert.Equal(
            [
                ("put-right", "pause", (bool?)true, "empty(source.title)", "retry"),
                ("fix-issue", "pause", true, "!empty(source.title)", "retry"),
                ("take-in", "refresh", null, null, string.Empty),
            ],
            recover.Steps.Select(step => (step.Name, step.Type, step.Person, step.When, string.Join(", ", step.Options))));
        Assert.Contains(
            "Never `next`: this run has no round after this one, and an issue given that course would be fixed by nobody.",
            Prose.Words(WorkflowTemplates.TextOf("prompts/pre-existing.md", Name)!),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// What the two workflows both have is one file, read for each: of those the one run on its own names, only its
    /// definition, written last, and the prompt of its triage are its own. The plan's schema, whose work item both take, is
    /// beside the schema that takes it.
    /// </summary>
    [Fact]
    public void What_the_two_workflows_both_have_is_one_file()
    {
        var files = WorkflowTemplates.FilesOf(Name);

        Assert.Equal($"{Name}.yml", files[^1]);
        Assert.Equal(files.Count, files.Distinct(StringComparer.Ordinal).Count());
        Assert.Contains(Nested, files);
        Assert.Contains($"{Name}/schemas/plan.schema.json", files);
        Assert.Equal(
            ["prompts/pre-existing.md", $"{Name}.yml"],
            files.Where(file => WorkflowTemplates.TextOf(file, Name) != WorkflowTemplates.TextOf(file)));
        Assert.Equal(WorkflowTemplates.TextOf("schemas/plan.schema.json"), WorkflowTemplates.TextOf($"{Name}/schemas/plan.schema.json"));
    }

    /// <summary>
    /// Init writes it whole where it is missing. Where a repository has its own definition of it, only the files that
    /// definition names are given back, those of the workflows it uses among them, and none is said to have moved: it was
    /// never shipped in another layout.
    /// </summary>
    [Fact]
    public void Init_writes_it_whole_and_gives_back_only_what_a_definition_there_names()
    {
        using var whole = new TempDirectory();
        using var own = new TempDirectory();
        own.WriteFile(Path.Combine(Name, $"{Name}.yml"), $$"""
            name: {{Name}}
            steps:
              - name: split
                use: ./{{Nested}}
                with: {leg: 'input.leg', shards: 'input.shards', orient: 'orient'}
            """);

        var first = Ensure(whole);
        var again = Ensure(whole);
        var back = Ensure(own);

        Assert.Equal((Written(WorkflowTemplates.FilesOf(Name)), 0), (string.Join('\n', first.Created), first.Kept));
        Assert.Equal((string.Empty, first.Created.Count), (string.Join('\n', again.Created), again.Kept));
        Assert.Equal(
            (Written(WorkflowTemplates.FilesOf(Name).Where(file => file.StartsWith($"{Name}/", StringComparison.Ordinal) || file.StartsWith("item-pipeline/", StringComparison.Ordinal))), 1),
            (string.Join('\n', back.Created), back.Kept));
        Assert.Equal((0, 0), (back.Moved.Count, back.Left.Count));

        static ShippedWorkflowFiles Ensure(TempDirectory workflows)
            => WorkflowTemplates.EnsureShipped(workflows.Path, new PhysicalFileSystem(FilePermissionsFactory.Create()), new HostPlatform().PathComparison, Name);

        static string Written(IEnumerable<string> files) => string.Join('\n', files.Select(file => $".harness-config/workflows/{Name}/{file}"));
    }

    /// <summary>
    /// A form is the engine's to write, in a copy of the tree that no agent works in; it is shown to hold there, and only
    /// where it held is it folded, as the very file that was tried: what changed beside it is never merged with it. Where
    /// something did, the copy is made again, and the form is shown to hold there too.
    /// </summary>
    [Fact]
    public void A_form_is_folded_only_as_the_file_it_was_shown_to_hold_in()
    {
        var steps = At(WorkflowTemplates.ShippedDefinition().Steps, "shard-ways", "ways").Steps;
        var form = At(steps, "form");
        var fold = At(steps, "form-fold");
        var again = At(steps, "form-again");

        Assert.Equal((WorkflowStepTypes.ShardForm, "form-agent", "find.latest.form", "never"), (form.Type, form.In, form.Form, form.FailOn));
        Assert.DoesNotContain(steps, step => step.Type == "reason" && step.In is not null);
        Assert.Equal("fold of form-agent when form.passed ?? false", $"{fold.Type} of {fold.Of} when {fold.When}");
        Assert.Equal([".harness-config/config.json"], fold.Within!.Written);
        Assert.Equal(
            ["foldConflicts: fail", "foldOutside: fail", "foldTwoChanges: fail"],
            fold.Answers.OrderBy(answer => answer.Key, StringComparer.Ordinal).Select(answer => $"{answer.Key}: {answer.Value.Answer}"));
        Assert.Equal(
            ("delete-agent", "form-agent", "form-fold", "failure", "form-agent", "form-fold.question == 'foldTwoChanges' || form-fold.question == 'foldConflicts'"),
            (again.Type, again.Of, again.On!.Step, again.On.Outcome, again.Then, again.When));
        Assert.Equal([13], again.On.Codes);
        Assert.Equal(["form.passed ?? false", "input.orient.hasRemote && (form.passed ?? false)"], new[] { "form-commit", "form-push" }.Select(step => At(steps, step).When));
    }

    /// <summary>
    /// Nothing is built, and no form is tried, over items the plan check found a problem in, or where no way was found,
    /// which a person is asked about. Where the form was not kept the agent is asked again, three times at most, and no
    /// run goes on as if it were: the last is asked of a person, with what it said as what is left.
    /// </summary>
    [Fact]
    public void Nothing_is_built_or_tried_over_an_answer_that_does_not_hold()
    {
        var ways = At(WorkflowTemplates.ShippedDefinition().Steps, "shard-ways", "ways");

        Assert.Equal(("form.passed ?? false", 3, "find.latest.summary"), (ways.Repeat!.Until, ways.Repeat.MaxIterations, ways.Repeat.Leftover));
        Assert.Equal(
            [
                "find: ",
                "no-way: empty(find.latest.form)",
                "check: !empty(find.latest.form) && !empty(find.latest.items)",
                "items: !empty(find.latest.form) && (check.ok ?? false)",
                "form-agent: !empty(find.latest.form) && (check.ok ?? true)",
                "form: !empty(find.latest.form) && (check.ok ?? true)",
            ],
            ways.Steps.Take(6).Select(step => $"{step.Name}: {step.When}"));

        Assert.Equal("find.latest.items", At(ways.Steps, "items").ForEach);

        var find = At(ways.Steps, "find");
        var asked = At(ways.Steps, "no-way");

        Assert.Equal(("shard-builder", "find", "triage-pre-existing-issue", (bool?)null), (find.Agent, find.Resume, find.OnPreExisting, find.Ask));
        Assert.Equal(("pause", true, "continue", "continue"), (asked.Type, asked.Person, string.Join(", ", asked.Options), string.Join(", ", asked.Text)));
    }

    /// <summary>
    /// The agent answers a form by the keys a configuration writes one by, its variables as a list, or none; and what it is
    /// asked with says each of them, and each name that is filled in there.
    /// </summary>
    [Fact]
    public void The_agent_answers_every_key_a_form_has()
    {
        var answers = JsonNode.Parse(WorkflowTemplates.TextOf($"{Name}/schemas/find.schema.json")!)!["properties"]!["form"]!["anyOf"]!;
        string[] keys = [.. typeof(ShardForm).GetProperties().Select(key => JsonConfigOptions.Default.PropertyNamingPolicy!.ConvertName(key.Name)).Order(StringComparer.Ordinal)];
        var asked = Prose.Words(WorkflowTemplates.TextOf($"{Name}/prompts/find.md")!);

        Assert.Equal(keys, answers[0]!["properties"]!.AsObject().Select(key => key.Key).Order(StringComparer.Ordinal));
        Assert.Equal(keys, answers[0]!["required"]!.AsArray().Select(key => key!.GetValue<string>()).Order(StringComparer.Ordinal));
        Assert.Equal(["name", "value"], answers[0]!["properties"]!["env"]!["items"]!["properties"]!.AsObject().Select(key => key.Key));
        Assert.Equal("null", answers[1]!["type"]!.GetValue<string>());

        foreach (var said in keys.Select(key => $"- `{key}`")
            .Concat(new[] { ConfiguredShardStrategy.UnitsName, ConfiguredShardStrategy.ShardName, ConfiguredShardStrategy.ShardsName, LegPathNames.ResultsDirectory }.Select(name => $"{{{{{name}}}}}")))
        {
            Assert.Contains(said, asked, StringComparison.Ordinal);
        }

        Assert.Contains(
            "where `{input.leg}` is no leg `.harness-config/config.json` declares, or is one that runs no tests, and where `{input.shards}` is no whole number from 2 to 64",
            asked,
            StringComparison.Ordinal);
    }

    /// <summary>The pull request of a run says which legs' tests nothing said how to split when it began.</summary>
    [Fact]
    public void A_runs_pull_request_says_which_tests_nothing_said_how_to_split()
        => Assert.Contains("{orient.unsharded}", WorkflowTemplates.TextOf("prompts/pr-body.md")!, StringComparison.Ordinal);

    private static WorkflowStep At(IReadOnlyList<WorkflowStep> steps, params string[] path)
    {
        var step = steps.Single(candidate => candidate.Name == path[0]);

        return path.Length == 1 ? step : At(step.Steps, path[1..]);
    }

    private static int Count(IReadOnlyList<WorkflowStep> steps, string? type = null)
        => steps.Sum(step => (type is null || step.Type == type ? 1 : 0) + Count(step.Steps, type));
}
