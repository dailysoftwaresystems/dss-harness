using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using DssHarness.Core.Agents;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Results;
using DssHarness.Core.Platform;
using DssHarness.Core.Repository;
using DssHarness.Core.Schemas;
using AgentPolicyGround = DssHarness.Core.Agents.Policy.AgentPolicyGround;
using AgentStepGround = DssHarness.Core.Agents.Policy.AgentStepGround;
using AgentToolOffer = DssHarness.Core.Agents.Runtime.AgentToolOffer;
using AgentTools = DssHarness.Core.Agents.Runtime.AgentTools;
using CodebaseGraphTool = DssHarness.Core.Agents.Runtime.CodebaseGraphTool;
using HarnessConfig = DssHarness.Core.Configuration.HarnessConfig;
using NamedFiles = DssHarness.Core.Orchestration.Flow.WorkflowFiles;
using SideTaskService = DssHarness.Core.Agents.SideTasks.SideTaskService;

namespace DssHarness.Tests;

/// <summary>
/// The implementation workflow this build ships: embedded whole under the workflow's own layout, read back and held to every
/// rule a repository's is, and written by init file by file, keeping every file there.
/// </summary>
public sealed class WorkflowTemplatesTests
{
    /// <summary>How this machine compares paths, as init hands it to the write-back of the shipped files.</summary>
    private static StringComparison PathComparison => new HostPlatform().PathComparison;

    /// <summary>
    /// The repair prompts start from the digest: mend's first instruction names the digest's first - the first error
    /// in the order the tool met it, the lines its log range names one read away by what the entry's log names, as
    /// that log numbers them - and says what a red entry holds of it, and diagnose and rediagnose say the same, so no
    /// model is told to search a log for what a file already holds, nor a directory for the file. The architecture says
    /// what the prompt says, in its own words, never a sentence no prompt holds.
    /// </summary>
    [Fact]
    public void TheRepairPrompts_StartFromTheDigestsFirst_NeverALogToSearch()
    {
        var mend = Prose.Words(WorkflowTemplates.TextOf("item-pipeline/prompts/mend.md")!);
        var diagnose = Prose.Words(WorkflowTemplates.TextOf("prompts/diagnose.md")!);
        var rediagnose = Prose.Words(WorkflowTemplates.TextOf("prompts/rediagnose.md")!);

        Assert.Contains("1. Start from the digest's `first`: it is the first thing that went wrong, in the order the tool met it. The lines its `log` names are one read away where the cause needs more than the digest says: in the file the entry's `log` names, or with the item, by the entry's id.", mend, StringComparison.Ordinal);
        Assert.Contains("Each line reaches you once: where the digest holds an error or a failure and the entry names its `log`, which opens and reads, `items` holds a row for every line no parser held and the `tail` is empty; otherwise - or where the log it names does not open or read - the `tail` holds the phase's last lines and `items` rows for those lines no parser held that the `tail` does not; and where the whole log says all the digest does and costs less, the `tail` holds the whole log and there is no `digest`. The entry's `log` names the log that phase wrote, on this machine - a leg another machine ran has its log brought back here: its path, where you can open it; else an id, which `read_result` gives the log by, a page at a time; and null where it could not be brought back, or your policy keeps you from it, the `tail` holding the phase's last lines beside the `digest` then, as it does where the log it names does not open or read. `read_result` gives each item of a `digest` too, by the id in `read` - or by the one in `log` where that is an id, the entry holding no `read` then: asked with it and an item's id - the first's `item`, or a row's `id` - it answers the item whole, every frame and every level of its error, then the lines of the log it was read from, where the log is yours to read.", mend, StringComparison.Ordinal);
        Assert.Contains(
            "`mend.md` starts from the digest's `first`, the first thing that went wrong in the order the tool met it, the lines its `log` names one read away, in the file the entry's `log` names or with the item, by the entry's id - each prompt saying that the id is the one in `read`, or the one in `log` where that is an id; `diagnose.md` and `rediagnose.md` say the same,",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
        Assert.Contains("1. Start from the digest's `first` - the first thing that went wrong, in the order the tool met it - and read the", diagnose, StringComparison.Ordinal);
        Assert.Contains("the lines a digest's `log` names are those of the log the entry names, numbered as that log numbers them.", diagnose, StringComparison.Ordinal);
        Assert.Contains("each red entry's digest, its `first` the first thing that went wrong in the order the tool met it, the lines its `log` names those of the log the entry names - by its path, or by an id `read_result` gives it by; null where it is not here or your policy keeps you from it.", rediagnose, StringComparison.Ordinal);

        // What gives an item, in every prompt that hands red entries.
        Assert.All(
            new[] { diagnose, rediagnose, Prose.Words(WorkflowTemplates.TextOf("shard-tests/prompts/again.md")!) },
            prompt => Assert.Contains("the id in `read`, or the one in `log` where that is an id", prompt, StringComparison.Ordinal));
        Assert.DoesNotContain("Read the output and find the first thing that went wrong", mend + diagnose, StringComparison.Ordinal);
    }

    /// <summary>
    /// The mend prompt says what the engine proved of each red test before the builder was asked, and what each verdict
    /// asks - its own to repair, a changing result to make stable, an untold one to look at as its own, one red before its
    /// changes not its to repair - each by the word the proof writes, every verdict a work item's step can give; and the
    /// self-audit is told what the gate's proof says of a red test, and that a red without its item's changes, or one the
    /// gate found, went to no item's repair, so it is the self-audit's to judge.
    /// </summary>
    [Fact]
    public void TheMendPrompt_SaysWhatEachVerdictOfTheProofAsks()
    {
        var mend = Prose.Words(WorkflowTemplates.TextOf("item-pipeline/prompts/mend.md")!);

        Assert.Contains("Before you were asked, the engine ran each red test again, with no model: once more in your tree, then twice in a copy of it with your item's own changes taken out. A test that was red without your changes too, twice, and is not in your item's way is not yours to repair: it is in none of what follows, and the entry's `olderTests`, like the `older` of its `digest`, only says how many there are. Each entry's `tests` says, test by test - or the leg itself, where its run named no test - its `verdict` and `why`:", mend, StringComparison.Ordinal);
        Assert.Contains("- `own`: it passed without your changes, twice. Your changes broke it: repair it.", mend, StringComparison.Ordinal);
        Assert.Contains("- `changing`: its result changed from run to run, in your tree or without your changes. Make it stable.", mend, StringComparison.Ordinal);
        Assert.Contains("- `untold`: it could not be told, and `why` says what stopped it. Look at it as yours; it is never \"not mine\".", mend, StringComparison.Ordinal);
        Assert.Contains("- `before`: it was red without your changes too, twice. It is listed only where `blocks` is true: your item waits for it, as said below.", mend, StringComparison.Ordinal);
        Assert.Contains("- `load`: it passed its time limit beside other tests, and passed with less beside it. It is no finding of your code.", mend, StringComparison.Ordinal);
        Assert.Contains(
            "An entry's `beyond`, where it is not null, says why its leg's run may have failed beyond the tests it names: its runner does not say that failure is theirs alone. That leg is yours to look at even where it names no test of yours, for what else failed it may be your changes'.",
            mend,
            StringComparison.Ordinal);

        // An older failure in the item's way is no work to pass over nor to work around: a test the item names is its builder's first, a build the engine reports.
        foreach (var says in new[]
        {
            "A `before` whose `blocks` is true is an older failure your item cannot be proved past.",
            "A test your item names is yours: your work is to turn it green, and it is not green yet. Mend it at its root. Only where its cause is not your task's - what is wrong lies outside the paths your task allows - report it in `preExisting`, with `where` the test as the entry names it and `blocks` true: the run then fixes it, once for every item that meets it, and tests your work again.",
            "A leg that did not build without your changes either is not yours: the engine has reported it, the run fixes it first, once for every item that meets it, and then tests your work again. Report it nowhere, and mend only what is yours",
            "Work around none of them: leave no leg out, switch no setting off, skip no test, take none off your answer's tests, and change nothing outside your task to have it pass.",
            "where your item was set to fix that very failure, it is yours all the same: your change does not fix it yet.",
            "What it left out so, both sides of each path shown - empty where it left nothing: {source.leftOut}",
        })
        {
            Assert.Contains(says, mend, StringComparison.Ordinal);
        }

        Assert.Contains("Where what the step saw says that the engine's own runs proved it, the issue is there, whatever your tree shows, and its course is never `unproven`", Prose.Words(WorkflowTemplates.TextOf("prompts/pre-existing.md")!), StringComparison.Ordinal);

        Assert.All(
            new[] { "diagnose", "rediagnose", "redirect" },
            prompt => Assert.Contains("Never weaken what found the failure to make it pass: leave no leg out, switch no setting off, skip no test.", Prose.Words(WorkflowTemplates.TextOf($"prompts/{prompt}.md")!), StringComparison.Ordinal));
        Assert.All(FlowProofVerdicts.All.Where(verdict => verdict != FlowProofVerdicts.Red), verdict => Assert.Contains($"- `{verdict}`: ", mend, StringComparison.Ordinal));
        Assert.DoesNotContain($"`{FlowProofVerdicts.Red}`", mend, StringComparison.Ordinal);

        var audit = Prose.Words(WorkflowTemplates.TextOf("prompts/self-audit.md")!);

        Assert.Contains(
            "at the gate, which work items selected it and how it came out in each one's own run, the one item whose changes alone broke it where one is proved, red only in the combined code where each item passed it alone, or selected by no item.",
            audit,
            StringComparison.Ordinal);
        Assert.Contains(
            "One red without its item's changes too went to no item's repair, nor did any the gate found: they are yours to judge, and one that was there before the run goes to the triage:",
            audit,
            StringComparison.Ordinal);
    }

    /// <summary>
    /// This build's own implementation workflow holds: parsed and validated against every rule a repository's is held to -
    /// a build whose own workflow does not hold is a build that says so, never one that writes a definition it refuses.
    /// </summary>
    [Fact]
    public void ThisBuildsOwnImplementationWorkflow_HoldsAgainstEveryRule()
    {
        var definition = WorkflowTemplates.ShippedDefinition();

        Assert.Equal(WorkflowTemplates.ShippedWorkflowName, definition.Name);
        Assert.Equal(288, Count(definition.Steps));
        Assert.Equal(160, Count(definition.Recover!.Steps));
        Assert.Equal(167, Count([.. definition.Steps, .. definition.Recover.Steps], "reason"));
        Assert.Equal(7, definition.Inputs.Count);
        Assert.Contains(definition.Inputs, input => input.Name == "finalTests" && input.Default == "affected");
        Assert.Equal(["affected", "all"], definition.Inputs.Single(input => input.Name == "finalTests").Options);
        Assert.DoesNotContain(definition.Inputs, input => input.Name == "affectedTests");

        // An item's tests come from its own changes unless the run says otherwise.
        Assert.Contains(definition.Inputs, input => input.Name == "affectedFrom" && input.Default == WorkflowStep.FilterFromChanges);
        Assert.Equal([WorkflowStep.FilterFromChanges, WorkflowStep.FilterFromNamed, WorkflowStep.FilterFromBoth], definition.Inputs.Single(input => input.Name == "affectedFrom").Options);
    }

    /// <summary>
    /// The shipped flow tests each work item as its use's affectedFrom says - the approved plan's items as the run's input
    /// says, a later round's items, a remedy's and a way to split tests' always both, for no baseline ran their tests - on
    /// each of the pipeline's three test steps, and its gate runs what the items kept, leg by leg, with no filter of its own:
    /// a filter of run.affectedTests, names alone, would run fewer on a leg an item ran whole.
    /// </summary>
    [Fact]
    public void TheShippedFlow_TestsEachItemAsItsAffectedFromSays_AndItsGateRunsWhatTheItemsKept()
    {
        var definition = WorkflowTemplates.ShippedDefinition();
        var items = StepAt(definition.Steps, "rounds", "items");
        var remedies = StepAt(definition.Recover!.Steps, "remedies");
        var ways = StepAt(definition.Steps, "shard-ways", "ways", "items");
        var gate = StepAt(definition.Steps, "rounds", "gate");

        Assert.Equal("run.laterFilterFrom ?? input.affectedFrom", items.With["affectedFrom"]);
        Assert.Equal("'both'", remedies.With["affectedFrom"]);
        Assert.Equal("'both'", ways.With["affectedFrom"]);
        Assert.True(items.Use!.Inputs.Single(input => input.Name == "affectedFrom").Required);

        foreach (var path in new[] { new[] { "verify" }, ["rearm", "rearm-verify"], ["fix", "revise", "reverify"] })
        {
            var test = StepAt(items.Steps, path);

            Assert.Equal(("test", "{input.affectedFrom}", "union(input.item.tests, implement.latest.tests)"), (test.Type, test.FilterFrom, test.Filter!.Expression));
        }

        Assert.Equal((WorkflowStep.FilterFromItems, "input.finalTests == 'affected'"), (gate.FilterFrom, gate.FilterWhen));
        Assert.Null(gate.Filter);
        Assert.Equal("no work item built in this run kept a test its change affects", gate.NoTests);
    }

    /// <summary>
    /// The item pipeline is written once: the three places that build a work item - the rounds, the recovery and a way to
    /// split tests - all use the one workflow, and no other file holds a copy of its steps. Its <c>redo</c> and
    /// <c>undo</c> are held off everywhere but in the rounds, by the pipeline's <c>alternatives</c> input.
    /// </summary>
    [Fact]
    public void TheItemPipeline_IsOneWorkflow_UsedWhereverAnItemIsBuilt()
    {
        var definition = WorkflowTemplates.ShippedDefinition();
        var items = StepAt(definition.Steps, "rounds", "items");
        var remedies = StepAt(definition.Recover!.Steps, "remedies");
        var ways = StepAt(definition.Steps, "shard-ways", "ways", "items");

        Assert.NotNull(items.Use);
        Assert.NotNull(remedies.Use);
        Assert.Equal("./item-pipeline/item-pipeline.yml", items.Use.Source);
        Assert.Equal("./item-pipeline/item-pipeline.yml", remedies.Use.Source);
        Assert.Equal("implementation/item-pipeline", items.Use.Name);
        Assert.Equal("implementation/item-pipeline", remedies.Use.Name);

        // An item's reviewers are given one task, what each reads of it last, so each after the first on its model reads the
        // task from the provider's cache; no other step shares one.
        Assert.Equal(
            ["closure", "comments", "correctness", "errors", "simplicity", "tests", "types"],
            FlowScope.Of(definition).OfType("reason").Where(SharedTasks.Shares).Select(place => place.Name).Distinct().Order(StringComparer.Ordinal));
        var review = WorkflowTemplates.TextOf("item-pipeline/prompts/review.md")!;

        Assert.Contains($"\n{DssHarness.Core.Agents.AgentPromptParts.OwnPart}\n\nWhat of the change you read:\n\n{{run.toReview}}\n", review.ReplaceLineEndings("\n"), StringComparison.Ordinal);

        // What its builder wrote stands in none of what is sent as the system prompt, above a reviewer's own rules.
        Assert.DoesNotContain("{implement.", review[..DssHarness.Core.Agents.AgentPromptParts.OwnPartIn(review, atTheTop: true)!.Value], StringComparison.Ordinal);

        // The triages of the issues a step met are given one task too: all of the issue is in each one's own part.
        foreach (var workflow in new[] { WorkflowTemplates.ShippedWorkflowName, DssHarness.Core.Testing.Shards.UnshardedLegs.Workflow })
        {
            var text = WorkflowTemplates.TextOf("prompts/pre-existing.md", workflow)!;
            var from = DssHarness.Core.Agents.AgentPromptParts.OwnPartIn(text, atTheTop: true)!.Value;

            Assert.DoesNotContain("{issue.", text[..from], StringComparison.Ordinal);
            Assert.DoesNotContain("{source.", text[..from], StringComparison.Ordinal);
            Assert.Contains("{issue.title}", text[from..], StringComparison.Ordinal);
        }

        // Each use fills the pipeline's inputs as the place it builds at reads them: the rounds with the implement
        // prompt, its alternatives held ready and failures given to the run's recovery; the recovery with the remedy
        // prompt, reading its own diagnosis, its alternatives held off and its failures asked, for it cannot call
        // itself.
        Assert.Equal("prompts/implement.md", items.With["implementPrompt"]);
        Assert.Equal("prompts/remedy.md", remedies.With["implementPrompt"]);
        Assert.Equal("recover", items.With["failTo"]);
        Assert.Equal("pause", remedies.With["failTo"]);
        Assert.Equal("true", items.With["alternatives"]);
        Assert.Equal("false", remedies.With["alternatives"]);
        Assert.DoesNotContain("diagnose", items.With.Keys);
        Assert.Equal("diagnose.latest", remedies.With["diagnose"]);

        // The rounds hand the pipeline the plan's summary their builder reads; the recovery hands it none, for its
        // remedy reads the diagnosis and a failure it puts right may come before anything is planned - a red build,
        // an issue the request's triage met that was there before the run - so the pipeline requires no plan of a use.
        Assert.Equal("planning.plan.latest.summary", items.With["planSummary"]);
        Assert.DoesNotContain("planSummary", remedies.With.Keys);
        Assert.False(items.Use.Inputs.Single(input => input.Name == "planSummary").Required);

        // Each hands the pipeline what the baseline came to, or null where it has not run: the builder's repair reads
        // both wherever it is asked, so the pipeline requires both of a use.
        foreach (var (input, read) in new[] { ("baselinePassed", "baseline.passed ?? null"), ("baselineRed", "baseline.red ?? null") })
        {
            Assert.Equal(read, items.With[input]);
            Assert.Equal(read, remedies.With[input]);
            Assert.True(items.Use.Inputs.Single(declared => declared.Name == input).Required);
        }

        // A way to split tests is built before anything is planned: its items are built as a round's are, their failures
        // given to the run's recovery, with what the way does as what they are part of, no baseline and no plan update.
        Assert.NotNull(ways.Use);
        Assert.Equal(("../item-pipeline/item-pipeline.yml", "implementation/item-pipeline"), (ways.Use.Source, ways.Use.Name));
        Assert.Equal(
            ("prompts/implement.md", "recover", "false", "find.latest.summary", "null", "null", "input.orient"),
            (ways.With["implementPrompt"], ways.With["failTo"], ways.With["alternatives"], ways.With["planSummary"], ways.With["baselinePassed"], ways.With["baselineRed"], ways.With["orient"]));
        Assert.DoesNotContain("diagnose", ways.With.Keys);

        // Their units are kept apart from every other item's: those of another leg's way, and of an earlier answer.
        Assert.Equal("shards of {input.leg}, attempt {iteration}, {item.name}", ways.With["testsKey"]);

        // The key says what the engine does with it: a redo's and an undo's units join the item's entry, for an undo is still
        // its change, and no item's join another's.
        Assert.Equal(
            "What the item's entry in the run's record of affected tests is called - the item's name where a round builds it, one of its own everywhere else. Under affectedFrom named it is the key the item's units are kept under, so a redo's and an undo's units join its entry - an undo is still the item's change - and no item's units ever join another's; otherwise the entry is kept under the item itself, merged and never smaller, and this names it for a reader.",
            items.Use.Inputs.Single(input => input.Name == "testsKey").Description);

        // The uses name the one file: its fingerprint is one, and the steps the flow holds are the pipeline's, placed at
        // each use.
        Assert.Equal(items.Use.Fingerprint, remedies.Use.Fingerprint);
        Assert.Equal(items.Use.Fingerprint, ways.Use.Fingerprint);
        Assert.Equal([.. items.Steps.Select(step => step.Name)], [.. remedies.Steps.Select(step => step.Name)]);
        Assert.Equal([.. items.Steps.Select(step => step.Name)], [.. ways.Steps.Select(step => step.Name)]);

        // The recovery's redo and undo never run there: the pipeline's own gate holds them off.
        Assert.Equal("input.alternatives", StepAt(remedies.Steps, "redo").When);
        Assert.Null(StepAt(definition.Steps, "rounds", "items", "redo").DependsOn.SingleOrDefault());
    }

    /// <summary>
    /// The shipped flow makes its graph of a tree the repository's own compiler just built green:
    /// <c>build</c>, a build step, fails red and is taken by the recovery, and <c>codebase</c> makes the
    /// graph after it, passed over where it cannot be made; every later step has it upstream, through <c>intake</c>.
    /// Its <c>baseline</c> runs once the plan is approved and before any round. Which type is served what the twenty-run measurement of 2026-11-11 set:
    /// the graph stays where it costs equal or less, and where what it bought - correction
    /// rounds avoided, each worth more than the step's own overhead - outweighs its cost. The steps that work on code
    /// keep the tool - the implementer and everything that resumes it, the six reviewers, the self-audit, the
    /// diagnosis, and the pre-existing-issue triage (which that measurement never served: raised outside every step's
    /// waits, it is given the run's graph as the recovery is) - the reviewers, the self-audit, the
    /// diagnosis and the steps that verify and fix starting their packs from their changes (<c>graphFrom: changes</c>);
    /// the request triage and the plan of a fix, which read the code to answer, are given it by default too (the triage was
    /// measured costlier with it while a map and a pack were pushed at the head of each step, which none is any more);
    /// the plan audit and the item audit - the plan audit's agent on a later round's items - are given the tool
    /// (<c>graph: tools</c>): measured with none before the graph's <c>sites</c> was built, they search a class's sites,
    /// which <c>sites</c> answers, beside their own text search (spec 02, "Who may call it"); no step says
    /// <c>graphPromptTokens</c>, for a step with the tool is pushed no pack and no map by default - the measurement of the
    /// graph arm against <c>graph: off</c> found what was pushed all but unused - and a step at <c>map</c> is pushed both at
    /// their default sizes; the prioritiser and a review's scope keep the map (the scope's whole overhead
    /// is a fifth of a cent beside the review rounds it steers; the prioritiser is unmeasured, serving only a run with
    /// no request); the scribes ask none as before. The planner, which resumes itself and so may say a graph key of its
    /// own, keeps its default, the tool, as it was: the measurement found it costlier with the graph and did not move
    /// it. The round's mutation sweep drives only the arms with no recorded pass that still holds (the user's
    /// <c>--pending</c>).
    /// </summary>
    [Fact]
    public void TheShippedFlow_MakesItsGraphAfterItsBuild_RunsItsBaselineOnceThePlanIsApproved_AndServesEachStepTypeAsTheTableGivesIt()
    {
        var definition = WorkflowTemplates.ShippedDefinition();

        // The head: build, then the graph, reading the main tree only.
        var build = StepAt(definition.Steps, "build");

        Assert.Equal("build", build.Type);
        Assert.Equal(["orient"], build.DependsOn);
        Assert.Equal("orient.hasLegs", build.When);
        Assert.True(build.Alone);
        Assert.Equal(WorkflowStep.Recover, build.OnFailure);

        var codebase = StepAt(definition.Steps, "codebase");

        Assert.Equal("graphify-codebase", codebase.Type);
        Assert.Equal(["build"], codebase.DependsOn);
        Assert.Equal("continue", codebase.OnFailure);
        Assert.Null(codebase.When);

        var baseline = StepAt(definition.Steps, "baseline");

        Assert.Equal("test", baseline.Type);
        Assert.Equal(["planning"], baseline.DependsOn);
        Assert.Equal("orient.hasLegs && empty(small.written)", baseline.When);
        Assert.Equal("never", baseline.FailOn);
        Assert.True(baseline.Skippable);
        Assert.True(baseline.Alone);
        Assert.Equal("continue", baseline.OnFailure);

        // Nothing is planned on the baseline: it waits for the approved plan, whose tests it runs, and the rounds wait for
        // both, for a change made while it runs reopens the planning. Each way to split tests that is missing is built
        // once the graph its items' steps go by is there, and before anything is triaged.
        Assert.Equal(["codebase"], StepAt(definition.Steps, "shard-ways").DependsOn);
        Assert.Equal(["shard-ways", "ci"], StepAt(definition.Steps, "intake").DependsOn);
        Assert.Equal(["planning", "baseline"], StepAt(definition.Steps, "rounds").DependsOn);

        // The round's sweep drives only what no recorded pass still holds.
        Assert.True(StepAt(definition.Steps, "rounds", "mutations").Pending);

        // Each type of reason step, in the flow and in the recovery alike, as the table gives it.
        var expected = new (string Name, string? Graph, string? From)[]
        {
            ("priority", "map", null),
            ("triage", null, null),
            ("plan", null, null),
            ("plan-update", null, null),
            ("plan-audit", "tools", null),
            ("item-audit", "tools", null),
            ("implement", null, null),
            ("unblock", null, null),
            ("redo", null, null),
            ("undo", null, null),
            ("mend", null, "changes"),
            ("settle", null, "changes"),
            ("cite", null, "changes"),
            ("close-class", null, "changes"),
            ("home-audit", null, "changes"),
            ("rearm-work", null, "changes"),
            ("rearm-mend", null, "changes"),
            ("rearm-close-class", null, "changes"),
            ("rearm-home-audit", null, "changes"),
            ("rearm-cite", null, "changes"),
            ("rearm-settle", null, "changes"),
            ("release-settle", null, "changes"),
            ("review-scope", "map", "changes"),
            ("correctness", null, "changes"),
            ("errors", null, "changes"),
            ("tests", null, "changes"),
            ("types", null, "changes"),
            ("comments", null, "changes"),
            ("simplicity", null, "changes"),
            ("closure", "tools", "changes"),
            ("rework", null, "changes"),
            ("remend", null, "changes"),
            ("reclose-class", null, "changes"),
            ("rehome-audit", null, "changes"),
            ("resettle", null, "changes"),
            ("recite", null, "changes"),
            ("self-audit", null, "changes"),
            ("way-on", null, "changes"),
            ("deferrals", "off", null),
            ("handoff", "off", null),
            ("fix-plan", null, null),
            ("notes-cite", null, null),
            ("past-owner", "tools", null),
            ("diagnose", null, "changes"),
            ("redirect", null, "changes"),
            ("triage-pre-existing-issue", null, null),
            ("find", null, null),
        };

        var seen = new List<(string Path, string? Graph, string? From, int? Tokens)>();

        Walk(definition.Steps, parent: null);
        Walk(definition.Recover!.Steps, parent: "recover");

        // Every reason step of the flow is one the table names, and every site of a name is served the same.
        Assert.Equal(
            [.. expected.Select(row => (row.Name, row.Graph, row.From)).OrderBy(row => row.Item1, StringComparer.Ordinal)],
            [.. seen.GroupBy(row => row.Path.Split('.')[^1], StringComparer.Ordinal)
                .Select(group => group.First() with { })
                .Select(row => (row.Path.Split('.')[^1], row.Graph, row.From))
                .OrderBy(row => row.Item1, StringComparer.Ordinal)]);

        // A name the table gives that the flow no longer holds, or one it holds the table does not, is told by the
        // group assertion above only where both sides hold it; this holds the counts: the reviewers appear five
        // times, in the rounds, for a request judged small, twice in the recovery - its small mends and its remedies - and where a way to split tests is built.
        Assert.Equal(5, seen.Count(row => row.Path.EndsWith(".correctness", StringComparison.Ordinal)));
        Assert.Equal(5, seen.Count(row => row.Path.EndsWith(".review-scope", StringComparison.Ordinal)));

        // No step of the flow says graphPromptTokens: a step with the tool is pushed no pack by default and asks the tool
        // for one where it needs it - the audits among them, whose sites searches are what it answers - and a step at map
        // is pushed its pack at the default size.
        Assert.DoesNotContain(seen, row => row.Tokens is not null);
        Assert.Equal(0, WorkflowStep.GraphPromptTokensOf("tools", StepAt(definition.Steps, "planning", "plan-audit").GraphPromptTokens));
        Assert.Equal(0, WorkflowStep.GraphPromptTokensOf("tools", StepAt(definition.Steps, "rounds", "item-audit").GraphPromptTokens));

        return;

        void Walk(IReadOnlyList<WorkflowStep> steps, string? parent)
        {
            foreach (var step in steps)
            {
                if (step.Type == "reason")
                {
                    seen.Add((parent is null ? step.Name : $"{parent}.{step.Name}", step.Graph, step.GraphFrom, step.GraphPromptTokens));
                }

                Walk(step.Steps, parent is null ? step.Name : $"{parent}.{step.Name}");
            }
        }
    }

    /// <summary>
    /// The shipped flow is held to its own files, not only parsed beside them: where its diagnosis schema holds no
    /// <c>choices</c>, the question that shows them to a person is refused, and where the diagnosis prompt reads the
    /// iteration before, that prompt is - each named as the definition writes it.
    /// </summary>
    [Fact]
    public void TheShippedFlow_IsTypedByItsOwnSchemas_AndItsPromptsAreRead()
    {
        var definition = WorkflowTemplates.ShippedDefinition();
        var diagnosis = JsonNode.Parse(WorkflowTemplates.TextOf("schemas/diagnosis.schema.json")!)!.AsObject();
        var required = diagnosis["required"]!.AsArray();
        var prompt = WorkflowTemplates.TextOf("prompts/diagnose.md")!;
        var added = prompt.Count(character => character == '\n') + 1; // The line the read is added on, below the last.

        diagnosis["properties"]!.AsObject().Remove("choices");
        required.RemoveAt(required.Select(name => name!.GetValue<string>()).ToList().IndexOf("choices"));

        var problems = WorkflowValidator.Validate(definition, hasCommitTemplate: false, (file, owner) => owner is null
            ? file switch
            {
                "schemas/diagnosis.schema.json" => diagnosis.ToJsonString(),
                "prompts/diagnose.md" => prompt + "{previous.course}\n",
                _ => WorkflowTemplates.TextOf(file),
            }
            : null);

        Assert.Equal(
            [
                $"step 'recover.diagnose' prompt 'prompts/diagnose.md' line {added} reads 'previous.course': a prompt is what the first iteration is asked with too, which has none before it; the iteration before is read in a resumePrompt",
                "'recover.direction.question' reads 'diagnose.choices', and the schema 'schemas/diagnosis.schema.json' of step 'recover.diagnose' has no property 'choices'",
            ],
            problems);
    }

    /// <summary>
    /// The embedded set is whole, and holds nothing more: every file of each shipped workflow, once - what two of them
    /// have, or one has at two paths, is embedded where it was written - and the tool's own analyst's, read from the
    /// build alone, never written into a repository, exported or given back.
    /// </summary>
    [Fact]
    public void TheEmbeddedSet_IsWholeAndNoMore()
    {
        // The names this assembly carries, each by its workflow and its path there, with '/' whatever separator the
        // building machine used.
        const string Root = ".WorkflowTemplates/";
        var carried = typeof(WorkflowTemplates).Assembly.GetManifestResourceNames()
            .Select(name => name.Replace('\\', '/'))
            .Where(name => name.Contains(Root, StringComparison.Ordinal))
            .Select(name => name[(name.IndexOf(Root, StringComparison.Ordinal) + Root.Length)..]);

        Assert.Equal<IEnumerable<string>>(
            [
                .. WorkflowTemplates.Files
                    .Where(file => file != "shard-tests/schemas/plan.schema.json")
                    .Concat(WorkflowTemplates.ToolOwnFiles)
                    .Select(file => $"implementation/{file}")
                    .Append("shard-tests/prompts/pre-existing.md")
                    .Append("shard-tests/shard-tests.yml")
                    .Order(StringComparer.Ordinal),
            ],
            [.. carried.Order(StringComparer.Ordinal)]);
        Assert.Equal(WorkflowTemplates.Files.Count, WorkflowTemplates.Files.Distinct(StringComparer.Ordinal).Count());
        Assert.Equal([.. WorkflowTemplates.Files], WorkflowTemplates.FilesOf("implementation"));
    }

    /// <summary>
    /// The implementation workflow is written file by file: where none of it is there, every file, in order; where some is, only
    /// what is missing, and every file there is kept as it is - an edited one too - and counted.
    /// </summary>
    [Fact]
    public void TheImplementationWorkflow_IsWrittenFileByFile_KeepingEveryFileThere()
    {
        using var temp = new TempDirectory();
        var fileSystem = new PhysicalFileSystem(FilePermissionsFactory.Create());
        var name = WorkflowTemplates.ShippedWorkflowName;
        var workflows = temp.Combine("tree", ".harness-config", "workflows");

        var written = WorkflowTemplates.EnsureShipped(workflows, fileSystem, PathComparison);

        Assert.Equal([.. WorkflowTemplates.Files.Select(file => $".harness-config/workflows/{name}/{file}")], written.Created);
        Assert.Equal(0, written.Kept);
        Assert.Equal(WorkflowTemplates.Files.Count, Directory.GetFiles(workflows, "*", SearchOption.AllDirectories).Length);

        File.Delete(Path.Combine(workflows, name, "recommendations.md"));
        File.Delete(Path.Combine(workflows, name, "closure.md"));
        File.WriteAllText(Path.Combine(workflows, name, "agents", "advisor.md"), "edited\n");

        var finished = WorkflowTemplates.EnsureShipped(workflows, fileSystem, PathComparison);

        Assert.Equal([$".harness-config/workflows/{name}/recommendations.md", $".harness-config/workflows/{name}/closure.md"], finished.Created);
        Assert.Equal(WorkflowTemplates.Files.Count - 2, finished.Kept);
        Assert.Equal(WorkflowTemplates.TextOf("recommendations.md"), File.ReadAllText(Path.Combine(workflows, name, "recommendations.md")));
        Assert.Equal(WorkflowTemplates.TextOf("closure.md"), File.ReadAllText(Path.Combine(workflows, name, "closure.md")));
        Assert.Equal("edited\n", File.ReadAllText(Path.Combine(workflows, name, "agents", "advisor.md")));
    }

    /// <summary>
    /// Where the repository has its own definition of the workflow, init writes back only the missing shipped files that
    /// definition names: a file the repository took out with its step stays out, and a definition that does
    /// not read writes nothing more, since only its check can say what it names.
    /// </summary>
    [Fact]
    public void ARepositorysOwnDefinition_GetsBackOnlyTheShippedFilesItNames()
    {
        using var temp = new TempDirectory();
        var fileSystem = new PhysicalFileSystem(FilePermissionsFactory.Create());
        var name = WorkflowTemplates.ShippedWorkflowName;
        var workflows = temp.Combine("tree", ".harness-config", "workflows");
        var directory = Path.Combine(workflows, name);

        WorkflowTemplates.EnsureShipped(workflows, fileSystem, PathComparison);

        // The repository keeps one step of the shipped flow, and its files; every other file is gone.
        foreach (var file in Directory.GetFiles(directory, "*", SearchOption.AllDirectories))
        {
            File.Delete(file);
        }

        File.WriteAllText(
            Path.Combine(directory, $"{name}.yml"),
            $"""
            name: {name}
            steps:
              - name: triage
                type: reason
                agent: triage
                prompt: prompts/triage.md
                outputs: schemas/triage.schema.json
            """);

        var written = WorkflowTemplates.EnsureShipped(workflows, fileSystem, PathComparison);

        Assert.Equal(
            [
                $".harness-config/workflows/{name}/agents/triage.md",
                $".harness-config/workflows/{name}/prompts/triage.md",
                $".harness-config/workflows/{name}/schemas/triage.schema.json",
                $".harness-config/workflows/{name}/schemas/plan.schema.json",
            ],
            written.Created);
        Assert.Equal(1, written.Kept);

        // A definition that does not read says nothing of what it names: nothing is written in its place, and the refusal
        // says why, as configuration that does not hold.
        File.WriteAllText(Path.Combine(directory, $"{name}.yml"), "name: [unclosed\n");
        File.Delete(Path.Combine(directory, "prompts", "triage.md"));

        var refusal = Assert.Throws<HarnessException>(() => WorkflowTemplates.EnsureShipped(workflows, fileSystem, PathComparison));

        Assert.Equal(HarnessExit.ConfigInvalid, refusal.ExitCode);
        Assert.False(File.Exists(Path.Combine(directory, "prompts", "triage.md")));
    }

    /// <summary>
    /// Where the repository took the item pipeline out whole, its definition still using it, init writes it back whole
    /// in one run: the pipeline's yml, missing, is read from the copy init is about to write, so every file it names is
    /// known before anything is written.
    /// </summary>
    [Fact]
    public void AUsedPipelineTakenOutWhole_IsWrittenBackWholeInOneRun()
    {
        using var temp = new TempDirectory();
        var fileSystem = new PhysicalFileSystem(FilePermissionsFactory.Create());
        var name = WorkflowTemplates.ShippedWorkflowName;
        var workflows = temp.Combine("tree", ".harness-config", "workflows");
        var pipeline = WorkflowTemplates.Files.Where(file => file.StartsWith("item-pipeline/", StringComparison.Ordinal)).ToList();

        WorkflowTemplates.EnsureShipped(workflows, fileSystem, PathComparison);
        Directory.Delete(Path.Combine(workflows, name, "item-pipeline"), recursive: true);

        var written = WorkflowTemplates.EnsureShipped(workflows, fileSystem, PathComparison);

        Assert.Equal([.. pipeline.Select(file => $".harness-config/workflows/{name}/{file}")], written.Created);
        Assert.Equal(WorkflowTemplates.Files.Count - pipeline.Count, written.Kept);
    }

    /// <summary>
    /// A repository's own definition that uses a workflow that does not resolve - one of its own that is not there, and
    /// no shipped one stands in for it - refuses as configuration that does not hold, naming every problem: which
    /// shipped files the tree names cannot be told, and none is written. A remote use names no file of the
    /// repository's, and is no problem of init's.
    /// </summary>
    [Fact]
    public void ARepositorysOwnDefinitionUsingWhatDoesNotResolve_IsRefused_AndARemoteUseIsNone()
    {
        using var temp = new TempDirectory();
        var fileSystem = new PhysicalFileSystem(FilePermissionsFactory.Create());
        var name = WorkflowTemplates.ShippedWorkflowName;
        var workflows = temp.Combine("tree", ".harness-config", "workflows");
        var directory = Path.Combine(workflows, name);

        WorkflowTemplates.EnsureShipped(workflows, fileSystem, PathComparison);
        File.Delete(Path.Combine(directory, "prompts", "triage.md"));
        File.WriteAllText(
            Path.Combine(directory, $"{name}.yml"),
            $"""
            name: {name}
            steps:
              - name: triage
                type: reason
                agent: triage
                prompt: prompts/triage.md
                outputs: schemas/triage.schema.json
              - name: mine
                use: ./mine/mine.yml
            """);

        var refusal = Assert.Throws<HarnessException>(() => WorkflowTemplates.EnsureShipped(workflows, fileSystem, PathComparison));

        Assert.Equal(HarnessExit.ConfigInvalid, refusal.ExitCode);
        Assert.Equal(
            $".harness-config/workflows/{name}/{name}.yml is the repository's own definition of the {name} workflow, and uses what does not resolve, so which shipped files it names cannot be told, "
                + $"and none was written; run 'dssharness init' again once it does ('dssharness validate-workflow {name}' says the same):{Environment.NewLine}"
                + $"  - step 'mine' uses './mine/mine.yml', and no workflow file is at '{name}/mine/mine.yml' under the repository's workflows directory.",
            refusal.Message);
        Assert.False(File.Exists(Path.Combine(directory, "prompts", "triage.md")));

        File.WriteAllText(
            Path.Combine(directory, $"{name}.yml"),
            $"""
            name: {name}
            steps:
              - name: triage
                type: reason
                agent: triage
                prompt: prompts/triage.md
                outputs: schemas/triage.schema.json
              - name: review
                use: acme/shared/workflows/review/review.yml@v1
            """);

        Assert.Equal([$".harness-config/workflows/{name}/prompts/triage.md"], WorkflowTemplates.EnsureShipped(workflows, fileSystem, PathComparison).Created);
    }

    /// <summary>
    /// A repository's own definition that could not be read, where a shipped file is missing, refuses (13) saying why:
    /// which files it names cannot be told, and none is written in its place.
    /// </summary>
    [Fact]
    public void ARepositorysOwnDefinitionThatCouldNotBeRead_EndsInTheCodeOfAFileFailure_AndNothingIsWritten()
    {
        using var temp = new TempDirectory();
        var real = new PhysicalFileSystem(FilePermissionsFactory.Create());
        var name = WorkflowTemplates.ShippedWorkflowName;
        var workflows = temp.Combine("tree", ".harness-config", "workflows");
        var directory = Path.Combine(workflows, name);

        WorkflowTemplates.EnsureShipped(workflows, real, PathComparison);
        File.Delete(Path.Combine(directory, "prompts", "plan.md"));

        var refusal = Assert.Throws<HarnessException>(() => WorkflowTemplates.EnsureShipped(workflows, new UnreadDefinition(real, $"{name}.yml"), PathComparison));

        Assert.Equal(HarnessExit.FileFailed, refusal.ExitCode);
        Assert.Equal(
            $".harness-config/workflows/{name}/{name}.yml is the repository's own definition of the {name} workflow, and could not be read "
                + "(it is held), so which shipped files it names cannot be told, and none was written; run 'dssharness init' again once it reads.",
            refusal.Message);
        Assert.False(File.Exists(Path.Combine(directory, "prompts", "plan.md")));
    }

    /// <summary>
    /// Every reasoning step of the shipped flow but the triage answers with a schema that holds preExisting - required, a
    /// list of what it met that was there before the run - and the triage's own schema holds what it decides.
    /// </summary>
    [Fact]
    public void EveryShippedReasoningSchema_HoldsPreExisting_AndTheTriagesHoldsWhatItDecides()
    {
        var definition = WorkflowTemplates.ShippedDefinition();
        var schemas = NamedFiles.Steps(definition)
            .Where(entry => entry.Step.Type == "reason" && entry.Step.Raised is null)
            .Select(entry => entry.Step.WorkflowOf is { } owner
                ? $"{owner[(WorkflowTemplates.ShippedWorkflowName.Length + 1)..]}/{entry.Step.Outputs!}"
                : entry.Step.Outputs!)
            .Distinct(StringComparer.Ordinal)
            .ToList();

        Assert.Equal(
            [
                "item-pipeline/schemas/implement.schema.json",
                "item-pipeline/schemas/review-scope.schema.json",
                "item-pipeline/schemas/review.schema.json",
                "schemas/diagnosis.schema.json",
                "schemas/past-owner.schema.json",
                "schemas/plan-audit.schema.json",
                "schemas/plan.schema.json",
                "schemas/priority.schema.json",
                "schemas/self-audit.schema.json",
                "schemas/summary.schema.json",
                "schemas/triage.schema.json",
                "shard-tests/schemas/find.schema.json",
            ],
            [.. schemas.Order(StringComparer.Ordinal)]);

        foreach (var schema in schemas)
        {
            var root = JsonNode.Parse(WorkflowTemplates.TextOf(schema)!)!.AsObject();
            var reported = root["properties"]!["preExisting"]!;

            Assert.Contains("preExisting", root["required"]!.AsArray().Select(member => member!.GetValue<string>()));
            Assert.Equal("array", reported["type"]!.GetValue<string>());
            Assert.Equal(["nothing", "rare", "more"], reported["items"]!["properties"]!["reaches"]!["enum"]!.AsArray().Select(value => value!.GetValue<string>()));
            Assert.Equal(["title", "description", "where", "evidence", "blocks", "reaches", "belongsTo"], reported["items"]!["required"]!.AsArray().Select(member => member!.GetValue<string>()));
        }

        var triage = JsonNode.Parse(WorkflowTemplates.TextOf("schemas/pre-existing.schema.json")!)!.AsObject();

        Assert.Equal(
            ["course", "title", "description", "where", "proof", "kind", "solution", "other", "days", "size", "workaround", "priority", "blocks", "critical", "why", "duplicates", "joins"],
            triage["required"]!.AsArray().Select(member => member!.GetValue<string>()));
        Assert.Equal(["fix", "ask", "list", "duplicate", "unproven", "join"], triage["properties"]!["course"]!["enum"]!.AsArray().Select(value => value!.GetValue<string>()));
    }

    /// <summary>
    /// The shipped triage agent says every course its schema lets it answer, each where it is chosen - read from the
    /// schema's own list, so a course added there is never one the agent was not told of - and what becomes of each: a
    /// fix built by the recovery, a join with the fix it joins, an ask as a person answers it, with its best solution. An issue
    /// the run holds already is a duplicate whatever became of it, never only one listed, being fixed or fixed - what
    /// becomes of that one settles it, as the engine settles it - save one whose fix was done before it was met, which did
    /// not hold and is fixed again: the agent and the triage's prompt say both, as the engine tells the triage.
    /// </summary>
    [Fact]
    public void TheTriageAgent_SaysEveryCourseItsSchemaHas()
    {
        var courses = Courses();
        var agent = Prose.Words(WorkflowTemplates.TextOf("agents/pre-existing-triage.md")!);
        var work = agent[agent.IndexOf("## How you work", StringComparison.Ordinal)..agent.IndexOf("## What you do not do", StringComparison.Ordinal)];

        // Each course is said where the agent works out which to answer; the one a run that mends nothing by itself has, by that run's own task.
        Assert.Contains("and `list` everywhere else. Never `ask`: this run fixes no issue by itself", Prose.Words(WorkflowTemplates.TextOf("prompts/pre-existing.md", "shard-tests")!), StringComparison.Ordinal);
        Assert.Equal(["list"], courses.Where(course => !work.Contains($"course `{course}`", StringComparison.Ordinal) && !work.Contains($"course is `{course}`", StringComparison.Ordinal)));
        Assert.Contains("description: Checks an issue a step met that was there before the run, finds its cause and its best long-term solution, and judges how large the mend is - a small one it then makes, any other a person is asked about", agent, StringComparison.Ordinal);
        // The one repeat that is none for the run is said first; and what a repeat gives no solution of, for the one it names has it.
        Assert.Contains("- **small**: minutes to two hours of a person's work, one cause, in one place; nothing users see changes, no file format and no dependency; nothing must be measured first. The course is `fix`: the run mends it at its root and asks nobody.", agent, StringComparison.Ordinal);
        Assert.Contains("- **medium**: any that is not small and not big, wherever you are not sure, and where what the step saw says that the agent that was to mend it as a small one left it. The course is `ask`.", agent, StringComparison.Ordinal);
        Assert.Contains("One that blocks is mended either way: where its mend is not small, the person is asked how, and never whether.", agent, StringComparison.Ordinal);
        Assert.Contains("and for fix, the id of the one it is whose line says [fixed before yours was met], so that the run counts how often it was fixed.", WorkflowTemplates.TextOf("schemas/pre-existing.schema.json")!, StringComparison.Ordinal);
        Assert.Contains("A `join`, and a `duplicate` of an issue of this run, gives no solution: the run goes by that of the issue it names.", agent, StringComparison.Ordinal);
        Assert.Contains("For `join` and for a `duplicate` of an issue of this run give no solution: the run goes by that of the issue yours names.", Prose.Words(WorkflowTemplates.TextOf("prompts/pre-existing.md")!), StringComparison.Ordinal);
        Assert.Contains("Where the issues taken before yours hold it - the same cause at the same place, whatever became of it: being triaged, being fixed, or fixed already - the course is `duplicate`, with that issue's id: what becomes of that one settles yours, and a step yours stops runs again once its fix is done, at once where it is done already. Only where you are told that its fix was done before yours was met did that fix not hold, and the course is `fix` or `ask`, by 4, with that one's id in `duplicates`", agent, StringComparison.Ordinal);
        Assert.Contains("`duplicate` where the issues `search_issues` finds hold it, whatever became of it - being triaged, being fixed, or fixed already: what becomes of that one settles yours, and the step yours stops runs again once its fix is done, at once where it is done already. Only where its line says `[fixed before yours was met]` did that fix not hold: yours is then mended or asked about by its size, with that one's id in `duplicates`", Prose.Words(WorkflowTemplates.TextOf("prompts/pre-existing.md")!), StringComparison.Ordinal);
        Assert.Contains("`duplicate` where the issues it finds hold it, whatever became of it - being triaged, being fixed, or fixed already -, and only where its line says `[fixed before yours was met]` did that fix not hold: yours is then `fix`, with that one's id in `duplicates`;", Prose.Words(WorkflowTemplates.TextOf("prompts/pre-existing.md", "shard-tests")!), StringComparison.Ordinal);
        Assert.Contains("A person who is asked reads your words and nothing else, so give them what they decide by, in plain words: - that solution, its days, and what makes it larger than small;", agent, StringComparison.Ordinal);
        Assert.Contains("find the best long-term solution, at the issue's root and never a workaround, with the working days it costs a person who builds, tests and reviews it", agent, StringComparison.Ordinal);
        Assert.Contains("{source.solution}", WorkflowTemplates.TextOf("prompts/diagnose.md")!, StringComparison.Ordinal);
        Assert.Contains("{source.solution}", WorkflowTemplates.TextOf("prompts/rediagnose.md")!, StringComparison.Ordinal);
        Assert.Contains("You mend nothing while you check. A small mend is asked of you after it, in a worktree of your own; a `join` is mended with the fix it joins, and an `ask` as the person answers: your solution, theirs or your workaround built by the run, a plan of the fix made by the planner, or nothing, where they ignore it.", agent, StringComparison.Ordinal);
    }

    /// <summary>
    /// What a step does with an issue that was there before the run is said once, the workflow's text
    /// <c>issuesBefore</c>: report it in <c>preExisting</c>, never fix it, and the course a triage gives it - every
    /// course the triage's schema has, read from its own list, so a course added there is one every reporting step is
    /// told of. The prompt of every step that names a triage reads it, a step that goes on with earlier work among them -
    /// a client handed no conversation is told it again - and no agent's file says it any more, so no copy is left to
    /// drift from the courses a triage answers.
    /// </summary>
    [Fact]
    public void WhatAStepDoesWithAnIssueThereBefore_IsOneText_ReadByEveryStepThatReportsOne()
    {
        var definition = WorkflowTemplates.ShippedDefinition();
        var text = Prose.Words(Read("issues-before.md"));

        Assert.Equal("issues-before.md", definition.Texts!["issuesBefore"]);
        Assert.Equal(["list"], Courses().Where(course => !text.Contains($"`{course}` - ", StringComparison.Ordinal)));
        Assert.Contains("you report in `preExisting` and never fix yourself, even in a path you may write, unless your task is to fix that issue, which you then do and do not report", text, StringComparison.Ordinal);
        Assert.Contains("A defect that breaks what the code itself promises is one though nothing reaches it today: its `reaches` is `nothing`; grade it lowest where a grade is asked, and spend no more thought on it.", text, StringComparison.Ordinal);
        Assert.Contains("A red test you take to have been red before your work you do not report: the engine runs what an item's changes reach, proves with no model which of it was red without them, and reports each cause once itself. Report one only where it stops your own work.", text, StringComparison.Ordinal);
        Assert.Contains("The planner is given each of these with your assumptions, so say a thing once, where it belongs.", Prose.Words(Read("prompts/triage.md")), StringComparison.Ordinal);

        var reporting = NamedFiles.Steps(definition)
            .Where(entry => entry.Step.Type == "reason" && entry.Step.OnPreExisting is not null)
            .SelectMany(entry => new[] { entry.Step.Prompt, entry.Step.ResumePrompt }.OfType<string>().Select(prompt => (entry, prompt)))
            // The builder's prompt is the one its use hands it, each of them one of the pipeline's four.
            .SelectMany(pair => pair.prompt == "{input.implementPrompt}" ? new[] { "prompts/implement.md", "prompts/remedy.md", "prompts/small-mend.md", "prompts/small-request.md" } : new[] { pair.prompt }, (pair, prompt) => pair.entry.Step.WorkflowOf is { } owner ? $"{owner[(WorkflowTemplates.ShippedWorkflowName.Length + 1)..]}/{prompt}" : prompt)
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToList();

        Assert.Equal(35, reporting.Count);
        Assert.Equal<IEnumerable<string>>(
            reporting,
            [.. WorkflowTemplates.Files.Where(file => WorkflowTemplates.TextOf(file)!.Contains("{text.issuesBefore}", StringComparison.Ordinal)).Order(StringComparer.Ordinal)]);

        foreach (var prompt in reporting)
        {
            // The last of what the prompt gives every agent alike.
            var whole = WorkflowTemplates.TextOf(prompt)!;

            Assert.EndsWith("## Issues that were there before {text.issuesBefore}", Prose.Words(whole[..(DssHarness.Core.Agents.AgentPromptParts.OwnPartIn(whole, atTheTop: true) ?? whole.Length)]).TrimEnd(), StringComparison.Ordinal);
        }

        Assert.Equal(["issues-before.md"], WorkflowTemplates.Files.Where(file => Prose.Words(WorkflowTemplates.TextOf(file)!).Contains("never fix yourself", StringComparison.Ordinal)));
    }

    /// <summary>
    /// What the baseline can say of a red test, and what it cannot, is said once, the workflow's text <c>baseline</c>,
    /// read by each who judges a red test and handed its results: where to look for a cause, never a reason to leave a
    /// test red. So the auditor's file and its prompt agree that a red gate is a finding whatever the baseline shows, and
    /// a baseline that could not run is none.
    /// </summary>
    [Fact]
    public void WhatTheBaselineSaysOfARedTest_IsOneText_AndNeverExcusesOne()
    {
        var text = Prose.Words(Read("baseline.md"));

        Assert.Contains("That says where to look for the cause, and is never a reason to leave a test red: whether a failure was there before the run is proven on the run's base commit alone.", text, StringComparison.Ordinal);
        Assert.Contains("a fix the run made while it planned may be in that code", text, StringComparison.Ordinal);
        Assert.Contains("Where it left no output, or its result is null, it did not run or did not finish: what it would say is unknown, and never a pass.", text, StringComparison.Ordinal);

        string[] judging = ["item-pipeline/prompts/mend.md", "prompts/diagnose.md", "prompts/self-audit.md"];

        Assert.Equal<IEnumerable<string>>(
            judging,
            [.. WorkflowTemplates.Files.Where(file => WorkflowTemplates.TextOf(file)!.Contains("{text.baseline}", StringComparison.Ordinal)).Order(StringComparer.Ordinal)]);
        Assert.Equal<IEnumerable<string>>(
            judging,
            [.. WorkflowTemplates.Files
                .Where(file => file.EndsWith(".md", StringComparison.Ordinal))
                .Where(file => WorkflowTemplates.TextOf(file)! is var said && (said.Contains("{baseline.red}", StringComparison.Ordinal) || said.Contains("{input.baselineRed}", StringComparison.Ordinal)))
                .Order(StringComparer.Ordinal)]);

        // A builder may claim that a red result was there before the run, and the triage alone proves it: the baseline
        // never does, and what the triage could not prove is the builder's, who is told of it.
        var mend = Prose.Words(Read("item-pipeline/prompts/mend.md"));

        Assert.Contains("the triage proves it on the run's base commit: a red baseline is a reason to make it, and never the proof.", mend, StringComparison.Ordinal);
        Assert.Contains("With nothing to quote the red result is yours. So is one marked `unproven` among the issues `search_issues` finds: do not report that one again, even where it stops your work.", mend, StringComparison.Ordinal);

        // Once a plan is updated its newTests may name tests written since, and the update leaves them word for word.
        Assert.Contains("Where a plan update is under way, below, newTests is no finding:", Prose.Words(Read("prompts/plan-audit.md")), StringComparison.Ordinal);

        var audit = Prose.Words(Read("prompts/self-audit.md"));

        Assert.Contains("A red test of the gate is a finding even where the baseline shows the same failure:", audit, StringComparison.Ordinal);
        Assert.Contains("and never of the baseline, whose failing to run is no part of what was asked: it is unverified alone.", audit, StringComparison.Ordinal);
        Assert.Contains("A red gate, a surviving mutation arm and a finding of the registry's checks are findings, whatever else is true.", Prose.Words(Read("agents/auditor.md")), StringComparison.Ordinal);
        Assert.Contains("It is yours to put right all the same, for the step has to pass, and it is not reported in `preExisting` too.", Prose.Words(Read("prompts/diagnose.md")), StringComparison.Ordinal);
    }

    /// <summary>
    /// Every prompt that reads the issues the run has taken (<c>{run.preExisting}</c>) - the handoff and the pull request's
    /// body, each saying them once, at the run's end - or looks them up (<c>search_issues</c>) - the planner's prompts and
    /// the self-audit - says each comes with what became of it, never a part of the states the engine writes - listed,
    /// being fixed, fixed, fixed with another, next round, fixed in a later round, duplicate, unproven, joined to another,
    /// being fixed with or after it - so no prompt reads as though an issue in another state were none of those; and the
    /// pull request's body, which a person reads, says what each mark means, every one of them.
    /// </summary>
    [Fact]
    public void ThePromptsThatReadTheIssuesTaken_SayWhatBecameOfEach_NeverAPartOfItsStates()
    {
        string[] readers = ["prompts/handoff.md", "prompts/pr-body.md"];
        string[] lookers = ["prompts/plan-update.md", "prompts/plan.md", "prompts/replan.md", "prompts/self-audit.md"];

        Assert.Equal<IEnumerable<string>>(
            readers,
            [.. WorkflowTemplates.Files.Where(file => WorkflowTemplates.TextOf(file)!.Contains("{run.preExisting}", StringComparison.Ordinal)).Order(StringComparer.Ordinal)]);
        Assert.Contains("each with its id, what became of it, its title and where", Prose.Words(Read("prompts/handoff.md")), StringComparison.Ordinal);

        foreach (var prompt in lookers)
        {
            Assert.Contains("is looked up with search_issues, each with its id, what became of it, its title and where.", Prose.Words(Read(prompt)), StringComparison.Ordinal);
        }

        Assert.Contains("One said to be fixed, and closed when its fix's last steps end, is fixed: say so, by its commit.", Prose.Words(Read("prompts/handoff.md")), StringComparison.Ordinal);

        var body = Prose.Words(Read("prompts/pr-body.md"));

        foreach (var mark in new[] { "One marked fixed", "fixed with another", "one marked fixed by a workaround is not solved", "one marked ignored a person chose to leave", "one marked planned has the plan", "one marked listed", "one marked duplicate of another", "one marked unproven", "One marked being fixed, or joined to another" })
        {
            Assert.Contains(mark, body, StringComparison.Ordinal);
        }

        Assert.Equal([], WorkflowTemplates.Files.Where(file => Prose.Words(WorkflowTemplates.TextOf(file)!).Contains("listed, being fixed or fixed", StringComparison.Ordinal)));
    }

    /// <summary>
    /// A class's pin is a test table over the axes a test can range over - its kinds, formats, entry points, tiers, forms
    /// and directions, and each further axis a test can - never over the targets and the configurations, which no table
    /// can hold: the pin covers those by running on each leg and in each configuration. The implementer, both builders'
    /// prompts and the closure review say so alike, and the record's tableDriven means that.
    /// </summary>
    [Fact]
    public void APinsTable_RangesOverTheAxesATestCanRangeOver_AndRunsOnEachLegAndConfiguration()
    {
        const string Table = "every value of each axis it says applies that a test can range over: its kinds, formats, entry points, tiers, forms and directions, and each further axis a test can - not over the reported case";
        const string Runs = "The targets and the configurations it says apply are no rows of a table: the pin covers them by running on each leg and in each configuration, as the gate runs it on the legs and `measure` on a leg built as it declares.";

        foreach (var builder in new[] { "item-pipeline/agents/implementer.md", "item-pipeline/prompts/implement.md", "item-pipeline/prompts/remedy.md" })
        {
            var words = Prose.Words(Read(builder));

            Assert.Contains(Table, words, StringComparison.Ordinal);
            Assert.Contains(Runs, words, StringComparison.Ordinal);
        }

        Assert.Contains(
            "The pin's table ranges over every axis a test can range over; the targets and the configurations it covers by running on each leg and in each configuration, never as rows.",
            Prose.Words(Read("item-pipeline/agents/reviewer-closure.md")),
            StringComparison.Ordinal);
        Assert.Contains(
            "the targets and the configurations covered by the pin run on each leg and in each configuration",
            JsonNode.Parse(Read("item-pipeline/schemas/implement.schema.json"))!["properties"]!["closure"]!["items"]!["properties"]!["pin"]!["properties"]!["tableDriven"]!["description"]!.GetValue<string>(),
            StringComparison.Ordinal);
    }

    /// <summary>The courses the shipped triage's schema lets it answer, in its order.</summary>
    private static List<string> Courses()
        => [.. JsonNode.Parse(WorkflowTemplates.TextOf("schemas/pre-existing.schema.json")!)!["properties"]!["course"]!["enum"]!.AsArray().Select(value => value!.GetValue<string>())];

    /// <summary>
    /// Each prompt that sends an agent to the run's records says how they name a step - a step's own record by its link, or
    /// in a run an earlier release began by its name - and where each step's directory is given with its own name - the
    /// facts' keys row, the keys beside the report - the directory its records are in whatever release began the run
    /// (FlowStatus.Keys), so the prompt says it plainly, with no hedge on where an earlier release kept a step: so what the
    /// agent answers a person names a step as the person knows it. Red where a prompt says a step's record never holds its
    /// name, or its directory is always a key, or hedges on where an earlier release kept a step.
    /// </summary>
    /// <param name="file">The shipped file.</param>
    [Theory]
    [InlineData("prompts/ask.md")]
    [InlineData("prompts/status.md")]
    [InlineData("prompts/analyze.md")]
    [InlineData("agents/report-analyst.md")]
    public void APromptThatSendsToTheRunsRecords_SaysWhereAStepsNameStands(string file)
    {
        var words = Prose.Words(WorkflowTemplates.TextOf(file)!);

        const string Directories = "the path, from the run's own directory, of the directory each step's records are kept in, with the step's own name after it";
        var given = file switch
        {
            "prompts/analyze.md" => $"the steps' keys above give {Directories}, the one the report's rows have.",
            "agents/report-analyst.md" => $"the steps' keys given beside the report give {Directories}, the one the report's rows have.",
            _ => $"the facts' `keys` row gives {Directories}.",
        };

        Assert.Contains(
            "These records keep each step in a directory of its own, and the `step.json` in it names the step by its link - the key of what it stands in (`parent`) and its own mark (`mark`) - or, in a run an earlier release began, by its name: "
                + $"{given} Name a step by its own name, never by its key.",
            words,
            StringComparison.Ordinal);
        Assert.DoesNotContain("spelling", words, StringComparison.Ordinal);
        Assert.DoesNotContain("never its name", words, StringComparison.Ordinal);
        Assert.DoesNotContain("hexadecimal", words, StringComparison.Ordinal);
        Assert.DoesNotContain("may have kept", words, StringComparison.Ordinal);
        Assert.DoesNotContain("this build keeps", words, StringComparison.Ordinal);
    }

    /// <summary>
    /// Each prompt that names a record kept as a log of its changes says which line of an entry stands.
    /// </summary>
    /// <param name="file">The shipped file.</param>
    /// <param name="log">The record's log.</param>
    /// <param name="entry">What the prompt calls an entry of it.</param>
    [Theory]
    [InlineData("prompts/status.md", OrchestratorLayout.PreExistingIssuesFileName, "an issue")]
    [InlineData("prompts/analyze.md", OrchestratorLayout.QuestionsFileName, "a question")]
    [InlineData("agents/report-analyst.md", OrchestratorLayout.QuestionsFileName, "a question")]
    public void APromptThatNamesALog_SaysWhichLineStands(string file, string log, string entry)
    {
        var words = Prose.Words(WorkflowTemplates.TextOf(file)!);

        Assert.Contains($"`{log}` -", words, StringComparison.Ordinal);
        Assert.Contains("line after its first is one change, its `put` the ", words, StringComparison.Ordinal);
        Assert.Contains($"and the newest line that holds {entry} is the one that stands.", words, StringComparison.Ordinal);
    }

    /// <summary>
    /// No shipped agent file names a model, a tier or an effort: which model a step runs on is the step's to say, in the
    /// workflow's yml, so an agent file a repository reuses in a workflow of its own brings no choice of model with it.
    /// </summary>
    [Fact]
    public void NoShippedAgentFile_NamesAModelATierOrAnEffort()
    {
        string[] chosen = ["model", "tier", "effort"];
        var agents = WorkflowTemplates.Files.Where(file =>
            file.StartsWith("agents/", StringComparison.Ordinal) || file.Contains("/agents/", StringComparison.Ordinal)).ToList();

        Assert.Equal(21, agents.Count);

        foreach (var agent in agents)
        {
            var lines = WorkflowTemplates.TextOf(agent)!.Split('\n');
            var close = Array.IndexOf(lines, "---", 1);

            Assert.True(lines[0] == "---" && close > 0, $"{agent} opens with no front matter");

            var keys = lines[1..close].Select(line => line.Split(':')[0].Trim());

            Assert.Empty(keys.Intersect(chosen, StringComparer.Ordinal));
        }
    }

    /// <summary>
    /// What a person reads is said in its own words: no shipped prompt, agent or schema asks for a point by where it stands in
    /// a text only the agent was given, and each that asks a recommendation's reason of an agent says why it may not cite one -
    /// the engine too, after whatever prompt a repository gives its advisor. A live run told a person "Bar points 1 and 2
    /// decide it". Red where one asks which point decides again, or where one of them drops the reason.
    /// </summary>
    [Fact]
    public void NoShippedText_AsksForAPointByItsNumber_AndEachThatAsksAReason_SaysThePersonDoesNotHaveTheBar()
    {
        string[] asking = ["point of the bar", "which point", "points above", "bar decides", "which test held"];

        foreach (var file in WorkflowTemplates.Files)
        {
            var text = Prose.Words(WorkflowTemplates.TextOf(file)!);

            Assert.DoesNotContain(asking, words => text.Contains(words, StringComparison.OrdinalIgnoreCase));
        }

        foreach (var (file, said) in ((string, string)[])
        [
            ("recommendations.md", "never by its number here, for whoever reads it does not have this file beside them"),
            ("agents/advisor.md", "They read it without the bar beside them, so say what decides in its own words, never as \"the bar\" or by a number."),
            ("prompts/recommend.md", "The person does not see the section above, so never write \"the bar\" or a number of it."),
            ("agents/prioritizer.md", "they do not have the bar, so never name it or a number of it."),
            ("agents/triage.md", "The person does not have it, so say what decides in its own words, and never name the bar or a number of it."),
            ("agents/planner.md", "The person does not have it, so say what decides in its own words, and never name the bar or a number of it."),
            ("schemas/priority.schema.json", "in its own words for a person who does not have the bar, never by its name or a number"),
            ("schemas/triage.schema.json", "in its own words for a person who does not have the bar, never by its name or a number"),
        ])
        {
            Assert.Contains(said, Prose.Words(WorkflowTemplates.TextOf(file)!), StringComparison.Ordinal);
        }

        Assert.Contains("never by a number of what you were told, which the person does not see", DssHarness.Core.Agents.AgentEnvelope.Question()["properties"]!["why"]!["description"]!.GetValue<string>(), StringComparison.Ordinal);
    }

    /// <summary>
    /// What a person reads names nothing that only this run knows: the plan's summary is written for whoever approves it by
    /// that alone, and the handoff names an older issue by its title, for the next run gives its id to another. And the
    /// request's word on how to work reaches the plan of a fix as a limit, not as background: one was told what the run is
    /// for, that no web search is needed in it, and read five pages. Red where one of them is dropped.
    /// </summary>
    [Fact]
    public void WhatAPersonReads_NamesNothingOfTheRunsOwn_AndAFixPlanHoldsToHowTheRequestSaysToWork()
    {
        Assert.All(
            ((string, string)[])
            [
                ("schemas/plan.schema.json", "The plan in a few sentences, for a person who approves it by them alone and was not there:"),
                ("prompts/handoff.md", "Those ids are this run's alone, and another run gives them to other issues: write each issue by its title and where it is."),
                ("prompts/fix-plan.md", "{input.request} What it says of how to work holds for this plan too: where it says that no web search is needed, make none."),
            ],
            entry => Assert.Contains(entry.Item2, Prose.Words(WorkflowTemplates.TextOf(entry.Item1)!), StringComparison.Ordinal));
    }

    /// <summary>
    /// Every agent of the implementation workflow runs at high effort, whichever model of its tier serves it, and the two of
    /// the fast tier - the reporter, and the step that says what a review reads - at medium: its
    /// advisor, its reporter and each reasoning step, the workflows it uses among them.
    /// </summary>
    [Fact]
    public void AnAgentOfTheImplementationWorkflow_RunsAtHighEffort_AndOneOfTheFastTierAtMedium()
    {
        var workflows = WorkflowTemplates.Files.Where(file => file.EndsWith(".yml", StringComparison.Ordinal)).ToList();

        Assert.Contains("implementation.yml", workflows);
        Assert.Contains("item-pipeline/item-pipeline.yml", workflows);

        var fast = 0;

        foreach (var workflow in workflows)
        {
            var lines = WorkflowTemplates.TextOf(workflow)!.Split('\n').Select(line => line.Trim()).ToList();

            for (var line = 0; line < lines.Count; line++)
            {
                if (lines[line].StartsWith("tier:", StringComparison.Ordinal))
                {
                    // Each names the tier it runs on and, on the line after it, its effort.
                    var onFast = lines[line] == "tier: fast";
                    fast += onFast ? 1 : 0;

                    Assert.Equal(onFast ? "effort: medium" : "effort: high", lines[line + 1]);
                }
            }

            Assert.Equal(
                lines.Count(line => line.StartsWith("tier:", StringComparison.Ordinal)),
                lines.Count(line => line.StartsWith("effort:", StringComparison.Ordinal)));
        }

        Assert.Equal(2, fast);
    }

    /// <summary>
    /// The method this build ships plans and reviews by: a plan's items are sized to one builder's
    /// cycle each, every item - a further round's and a recovery's too - and the plan itself carry a definition of
    /// done, an item's said in statements that hold whatever the run's other work does beside it, and the review loop
    /// stands while a critical, high or medium finding does: three rounds, three more while
    /// one stands, and what is left then is carried to the end of the run, written down for the person who reads the
    /// pull request, rather than stopping the run. Held on the shipped files that say it, so a change of method is a
    /// change of those files and of this test together.
    /// </summary>
    [Fact]
    public void TheShippedMethod_PlansByDefinitionsOfDone_AndStandsWhileAMediumFindingDoes()
    {
        var schema = JsonDocument.Parse(Read("schemas/plan.schema.json")).RootElement;

        Assert.Contains(schema.GetProperty("required").EnumerateArray(), required => required.GetString() == "done");
        Assert.Contains("one builder's cycle", schema.GetProperty("properties").GetProperty("items").GetProperty("description").GetString(), StringComparison.Ordinal);

        // The work item is one definition, shared by every list that holds one: the plan's items and a scope piece's
        // item both refer to it, and it alone says what a work item is - its definition of done among that, and now
        // its classes and its noClass.
        var item = schema.GetProperty("$defs").GetProperty("workItem");

        Assert.Equal("#/$defs/workItem", schema.GetProperty("properties").GetProperty("items").GetProperty("items").GetProperty("$ref").GetString());
        Assert.Contains(item.GetProperty("required").EnumerateArray(), required => required.GetString() == "done");
        Assert.Contains(item.GetProperty("required").EnumerateArray(), required => required.GetString() == "classes");
        Assert.Contains(item.GetProperty("required").EnumerateArray(), required => required.GetString() == "noClass");
        Assert.Equal("string", item.GetProperty("properties").GetProperty("done").GetProperty("type").GetString());
        Assert.Equal("#/$defs/closureClass", item.GetProperty("properties").GetProperty("classes").GetProperty("items").GetProperty("$ref").GetString());

        // The one description of an item's done every writer of one reads - the planner's, the self-audit's and the
        // diagnostician's, whose items refer to it - holds its statements to the one rule for a definition of done, which
        // each of their prompts gives (the text done): a remedy pinned to a count of lines its round's own item changed
        // could never be met (live, 2026-11-26).
        Assert.Equal(
            "The item's definition of done: what must hold for the item to be finished, as statements a person or a check can answer one by one - "
                + "the behaviours built, the test that pins each, and what is true of the tree when the builder reports - each statement written by "
                + "the rule for a definition of done your task gives. The builder works to it, the review weighs it and the run's final audit checks it.",
            item.GetProperty("properties").GetProperty("done").GetProperty("description").GetString());

        var piece = schema.GetProperty("properties").GetProperty("scope").GetProperty("items").GetProperty("properties").GetProperty("item");

        Assert.Contains(piece.GetProperty("anyOf").EnumerateArray(), shape => shape.TryGetProperty("$ref", out var reference) && reference.GetString() == "#/$defs/workItem");

        // The items of a further round, of a recovery and of a way to split tests hold no shape of their own: each names
        // the plan's one definition, which carries its definition of done and its classes with it wherever it is shared.
        foreach (var further in new[] { "schemas/self-audit.schema.json", "schemas/diagnosis.schema.json", "shard-tests/schemas/find.schema.json" })
        {
            var items = JsonDocument.Parse(Read(further)).RootElement.GetProperty("properties").GetProperty("items").GetProperty("items");

            Assert.Equal("plan.schema.json#/$defs/workItem", items.GetProperty("$ref").GetString());
        }

        var pipeline = Read("item-pipeline/item-pipeline.yml");

        Assert.Contains("rounds: 3", pipeline, StringComparison.Ordinal);
        Assert.Contains(
            "blocking: \"any(union(route.rework, route.homeAudit), it.severity != 'low' && it.severity != 'nit')\"",
            pipeline,
            StringComparison.Ordinal);
        Assert.DoesNotContain("it.production && it.severity", pipeline, StringComparison.Ordinal);

        var fix = StepAt(WorkflowTemplates.ShippedDefinition().Steps, "rounds", "items", "fix");

        Assert.Equal(3, fix.Repeat!.BlockersLimitRounds);
        Assert.Equal("union(route.rework, route.homeAudit)", fix.Repeat.Leftover);
        Assert.Equal("route", fix.Repeat.DecideAfter);
        Assert.Equal(new FlowAnswer("accept", null, null), fix.Answers["loopBound"]);
    }

    /// <summary>
    /// A plan holds as many work items as its work needs, and no shipped file sets a count of them: the plan's prompt, the
    /// planner's instructions, the self-audit's and the schemas the items are asked under say each item is one builder's
    /// cycle, and none says a plan or a round holds at most so many - a round runs its items in waves of the run's open
    /// agents, and the plan check refuses no count.
    /// </summary>
    [Fact]
    public void TheShippedPrompts_SetNoCountOfWorkItems()
    {
        var assembly = typeof(WorkflowTemplates).Assembly;
        var shipped = assembly.GetManifestResourceNames()
            .Where(resource => resource.Replace('\\', '/').Contains(".WorkflowTemplates/", StringComparison.Ordinal))
            .ToList();

        Assert.NotEmpty(shipped);
        Assert.DoesNotContain(shipped, resource =>
        {
            using var reader = new StreamReader(assembly.GetManifestResourceStream(resource)!);
            var text = reader.ReadToEnd();

            return text.Contains("at most 8", StringComparison.OrdinalIgnoreCase) || text.Contains("8 items", StringComparison.OrdinalIgnoreCase);
        });

        Assert.Contains("split it into items by sets of files, as many as it needs,", Read("prompts/plan.md"), StringComparison.Ordinal);
        Assert.Contains("A plan holds as many items as\n   the work needs", Read("agents/planner.md").ReplaceLineEndings("\n"), StringComparison.Ordinal);
        Assert.Contains("shaped as the plan's items are, as many as the findings need:", Read("prompts/self-audit.md"), StringComparison.Ordinal);

        // One rule of when small parts stay apart, wherever items are sized or their size is judged.
        foreach (var sizes in new[] { "prompts/plan.md", "agents/planner.md" })
        {
            Assert.Contains(
                "An item too small to fill a builder is merged only with work it shares a file or a class with, or needs the result of: "
                + "parts that share no file and no class, and need nothing of each other, are items of their own, however small. "
                + "One change made alike at many places is one part, wherever it is made.",
                Prose.Words(Read(sizes)),
                StringComparison.Ordinal);
        }

        foreach (var judges in new[] { "prompts/plan-audit.md", "agents/plan-auditor.md" })
        {
            Assert.Contains("parts that do not are items of their own, however small, but one change made alike at many places is one part", Prose.Words(Read(judges)), StringComparison.Ordinal);
        }

        // The planner and its audit are given the legs; the last audit is given each work item once.
        Assert.All(["prompts/plan.md", "prompts/plan-audit.md"], prompt => Assert.Contains("\n{orient.legs}\n", Read(prompt).ReplaceLineEndings("\n"), StringComparison.Ordinal));
        Assert.DoesNotContain("{planning.plan.latest.items}", Read("prompts/self-audit.md"), StringComparison.Ordinal);
        Assert.Contains("\n{run.earlierItems}\n", Read("prompts/self-audit.md").ReplaceLineEndings("\n"), StringComparison.Ordinal);
        Assert.StartsWith(
            "The work items, as many as the work needs. Each is sized to one builder's cycle",
            JsonDocument.Parse(Read("schemas/plan.schema.json")).RootElement.GetProperty("properties").GetProperty("items").GetProperty("description").GetString(),
            StringComparison.Ordinal);
        Assert.Contains(
            "As many as the findings need, shaped as a plan's",
            JsonDocument.Parse(Read("schemas/self-audit.schema.json")).RootElement.GetProperty("properties").GetProperty("items").GetProperty("description").GetString(),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// Every repair of the item pipeline that goes on with the implementation - and so may change its code - goes back
    /// through the item's tests before anything is folded: one the item's own steps raise goes on to the item's block,
    /// whose verify runs again (a blocked answer asked first) - the release's settle among them, which sends the settled
    /// work through the whole item again - one the review loop's revise raises goes on to reverify, and one an arm's
    /// repair raises goes on to rearm-verify. The class-closure check's own repairs are among them - close-class
    /// consolidates sites and arms the class, home-audit refactors the home and its callers - for a repair that went on to
    /// the check alone would fold code no test ran on, under a checkpoint naming the tests run before it; and the rearm's
    /// are its siblings' in the review loop, one for one - read from revise's, so a repair revise has and the rearm lacks
    /// is red - and so are the steps from its fold to its checkpoint, the anchors' check among them: an arm's repair goes
    /// the way a rework's does.
    /// </summary>
    [Fact]
    public void EveryRepairThatGoesOnWithTheImplementation_GoesBackThroughTheItemsTests()
    {
        var items = StepAt(WorkflowTemplates.ShippedDefinition().Steps, "rounds", "items");
        var revise = StepAt(items.Steps, "fix", "revise");
        var rearm = StepAt(items.Steps, "rearm");

        static bool GoesOn(WorkflowStep step) => step.Resume == "implement" || step.Steps.Any(GoesOn);

        Assert.Equal(
            [("unblock", "item-blocked"), ("mend", "item-blocked"), ("close-class", "item-blocked"), ("home-audit", "item-blocked"), ("reconcile", "item-blocked"), ("cite", "item-blocked"), ("rearm", "item-arms"), ("release-reconcile", "item-blocked")],
            [.. items.Steps.Where(step => step.On is not null && GoesOn(step)).Select(step => (step.Name, step.Then ?? string.Empty))]);
        // A step of the review loop, as the rearm names its own: re-mend is rearm-mend, re-fold rearm-fold.
        static string Own(string sibling) => $"rearm-{sibling[2..]}";

        var repairs = revise.Steps.Where(step => step.On is not null && GoesOn(step)).ToList();

        Assert.Equal(
            [("remend", "reverify"), ("reclose-class", "reverify"), ("rehome-audit", "reverify"), ("rereconcile", "reverify"), ("recite", "reverify")],
            [.. repairs.Select(step => (step.Name, step.Then ?? string.Empty))]);
        Assert.Equal(
            [.. repairs.Select(step => (Own(step.Name), Own(step.Then!)))],
            [.. rearm.Steps.Where(step => step.On is not null && GoesOn(step)).Select(step => (step.Name, step.Then ?? string.Empty))]);

        // Each of the rearm's repairs is raised as its sibling in the review loop is, by the same check's same codes, on
        // the same prompt: only the names of the steps it reads and goes back to are the rearm's own.
        foreach (var theirs in repairs)
        {
            var mine = StepAt(rearm.Steps, Own(theirs.Name));

            Assert.Equal(
                (theirs.On!.Outcome, theirs.MaxVisits, theirs.Prompt, theirs.When?.Replace("refold", "rearm-fold", StringComparison.Ordinal)),
                (mine.On!.Outcome, mine.MaxVisits, mine.Prompt, mine.When));
            Assert.Equal(theirs.On.Codes, mine.On.Codes);
        }

        // From the fold to the checkpoint, the rearm's steps are revise's, one for one, and its anchors' check reads what
        // its own fold folded as revise's reads its fold's.
        static IEnumerable<string> FoldToCheckpoint(IReadOnlyList<WorkflowStep> steps, string fold, string checkpoint)
            => steps.SkipWhile(step => step.Name != fold).TakeWhile(step => step.Name != checkpoint).Select(step => step.Name).Append(checkpoint);

        Assert.Equal(
            [.. FoldToCheckpoint(revise.Steps, "refold", "recheckpoint").Select(Own)],
            FoldToCheckpoint(rearm.Steps, "rearm-fold", "rearm-checkpoint"));

        static (string? When, string Gather, string Checks, string? Depends) Check(WorkflowStep check, string fold)
            => (check.When, string.Join(",", check.Gather), string.Join(";", check.Steps.Select(step => $"{step.Name} {step.Type} {step.Base} {step.Rows?.Expression?.Replace(fold, "FOLD", StringComparison.Ordinal)} {step.AnchorPaths?.Expression?.Replace(fold, "FOLD", StringComparison.Ordinal)}")), string.Join(",", check.DependsOn).Replace(fold, "FOLD", StringComparison.Ordinal));

        Assert.Equal(Check(StepAt(revise.Steps, "recheck"), "refold"), Check(StepAt(rearm.Steps, "rearm-check"), "rearm-fold"));
        Assert.Equal(
            ("input.orient.anchors", "findings", "balance anchor-balance {input.orient.startCommit} FOLD.rows ;citations anchor-citations   FOLD.written", "FOLD"),
            Check(StepAt(rearm.Steps, "rearm-check"), "rearm-fold"));
        Assert.Equal(["rearm-check"], StepAt(rearm.Steps, "rearm-checkpoint").DependsOn);
    }

    /// <summary>
    /// Every fold of an item - a step of the item pipeline, in a group or a handler alike, that folds by the one rule
    /// (<see cref="WorkflowStepTypes.Folds"/>, so a deletion that folds is held too) - is settled by its builder: it answers
    /// a conflict and a path outside the item's own with fail, so a handler of its scope is raised, never a person first;
    /// that handler is raised by its code (13) for both questions, catches the item's agent up with the main tree - a
    /// refresh of the fold's own agent, passed over where it fails on what it left - and has the item's builder settle the
    /// rest on the reconcile prompt; and it sends the run back to a test of that agent which the fold waits for, so the
    /// settled work is tested before it folds again. The rule the ruling gives (a fold of an item lacking one is red), held
    /// over every use of the pipeline in the shipped flow.
    /// </summary>
    [Fact]
    public void EveryFoldOfAnItem_IsSettledByItsBuilder_AndTestedAgainBeforeItFoldsAgain()
    {
        var definition = WorkflowTemplates.ShippedDefinition();
        var uses = new[] { StepAt(definition.Steps, "rounds", "items"), StepAt(definition.Recover!.Steps, "remedies"), StepAt(definition.Steps, "shard-ways", "ways", "items") };
        var folds = new List<string>();

        foreach (var use in uses)
        {
            Walk(use.Steps, use.Name);
        }

        // The folds the walk held, so one a later change adds is held as it comes, and none is missed for its type.
        Assert.Equal(
            [.. uses.SelectMany(use => new[] { $"{use.Name}.fold", $"{use.Name}.rearm.rearm-fold", $"{use.Name}.fix.revise.refold", $"{use.Name}.release" })],
            folds);

        // The prompts and the documents say the same: the settle tells a builder repairing an arm what to do with what
        // cannot stay, for no step of the rearm asks a person what a builder cannot do; the rearm tells it what comes back
        // to it; and the architecture and the README say the rule.
        Assert.Contains(
            "Repairing an arm, keep the main tree's and say in your summary which arm's repair cannot stay: the sweep runs again on what lands and finds it.",
            Prose.Words(WorkflowTemplates.TextOf("item-pipeline/prompts/reconcile.md")!),
            StringComparison.Ordinal);
        Assert.Contains(
            "where the fold conflicts with what the main tree moved, or writes outside the paths this item owns, you settle it - each in this conversation, and your work is tested again after each before it is folded.",
            Prose.Words(WorkflowTemplates.TextOf("item-pipeline/prompts/rearm.md")!),
            StringComparison.Ordinal);
        Assert.Contains(
            "Every fold of an item - `fold`, `refold`, `rearm-fold` and `release`, the deletion that folds what no fold took - answers `foldConflicts` and `foldOutside` with `fail` and is settled by the item's own builder",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
        Assert.Contains(
            "Every fold of an item, its release among them, is settled so: a conflict with what the main tree moved, or a path outside the item's own, goes back to its builder, the agent first caught up with the main tree, and the settled work is tested again before the fold runs again.",
            Prose.Document("README.md"),
            StringComparison.Ordinal);

        return;

        void Walk(IReadOnlyList<WorkflowStep> scope, string path)
        {
            foreach (var step in scope)
            {
                var at = $"{path}.{step.Name}";

                if (WorkflowStepTypes.Folds(step))
                {
                    folds.Add(at);
                    Assert.True(step.Answers.TryGetValue(FlowQuestions.FoldOutside, out var outside) && outside.Answer == "fail", $"'{at}' does not answer foldOutside fail");
                    Assert.True(step.Answers.TryGetValue("foldConflicts", out var conflicts) && conflicts.Answer == "fail", $"'{at}' does not answer foldConflicts fail");

                    var handler = Assert.Single(scope, candidate => candidate.On?.Step == step.Name && candidate.On.Outcome == "failure" && candidate.On.Codes.Contains(HarnessExit.Refused));

                    Assert.Equal($"{step.Name}.question == 'foldOutside' || {step.Name}.question == 'foldConflicts'", handler.When);
                    Assert.Equal(2, handler.Steps.Count);

                    var (catchUp, settle) = (handler.Steps[0], handler.Steps[1]);

                    Assert.Equal(("refresh", step.Of, (bool?)true, "continue"), (catchUp.Type, catchUp.Of, catchUp.All, catchUp.OnFailure));
                    Assert.Equal(("reason", "implement", "prompts/reconcile.md"), (settle.Type, settle.Resume, settle.Prompt));
                    Assert.Equal([catchUp.Name], settle.DependsOn);

                    // The settled work is tested again before the fold runs: the handler's then is a test of the fold's own
                    // agent, or a step such a test waits for, and the fold waits for that test.
                    Assert.Contains(
                        scope.Where(test => test.Type == "test" && test.In == step.Of),
                        test => (test.Name == handler.Then || Waits(scope, test, handler.Then!)) && Waits(scope, step, test.Name));
                }

                Walk(step.Steps, at);
            }
        }
    }

    /// <summary>
    /// Every test of an item that its red fails - a test step in the item's agent, at any depth of the pipeline - has a
    /// mender of its own: a handler raised by its red (20) that resumes the builder on the mend prompt and sends the run
    /// back to that test, or to a step it waits for, so a red test of an item goes to its own builder and never straight to
    /// the run's recovery. Held over every use of the pipeline in the shipped flow.
    /// </summary>
    [Fact]
    public void EveryTestOfAnItem_HasItsMend()
    {
        var definition = WorkflowTemplates.ShippedDefinition();
        var uses = new[] { StepAt(definition.Steps, "rounds", "items"), StepAt(definition.Recover!.Steps, "remedies"), StepAt(definition.Steps, "shard-ways", "ways", "items") };
        var tests = new List<string>();

        foreach (var use in uses)
        {
            Walk(use.Steps, use.Name);
        }

        Assert.Equal(
            [.. uses.SelectMany(use => new[] { $"{use.Name}.verify", $"{use.Name}.rearm.rearm-verify", $"{use.Name}.fix.revise.reverify" })],
            tests);

        return;

        void Walk(IReadOnlyList<WorkflowStep> scope, string path)
        {
            foreach (var step in scope)
            {
                var at = $"{path}.{step.Name}";

                if (step.Type == "test" && step.In == "item-agent" && (step.FailOn ?? WorkflowStepTypes.Find("test")!.FailOnDefault) == "red")
                {
                    tests.Add(at);

                    var mend = Assert.Single(scope, candidate => candidate.On?.Step == step.Name && candidate.On.Outcome == "failure" && candidate.On.Codes.Contains(HarnessExit.CommandFailed));

                    Assert.Equal(("reason", "implement", "prompts/mend.md"), (mend.Type, mend.Resume, mend.Prompt));
                    Assert.True(mend.Then == step.Name || Waits(scope, step, mend.Then!), $"'{at}''s mender sends the run to '{mend.Then}', which '{step.Name}' does not run again after");
                }

                Walk(step.Steps, at);
            }
        }
    }

    /// <summary>
    /// Every recovery a shipped workflow declares sends the run back to the step it took (failed-step), and takes what was
    /// put right into the tree of each step it sends the run back to, as it sends it: its last step a refresh of the
    /// recovery's source, of every path the main tree moved, raised by each step sent back and never scheduled - no
    /// dependsOn, no when - takes a clean merge of two changes of one path, fails a conflict rather than asking a person,
    /// and is passed over where it fails, the step running again all the same; no other step of the recovery waits for it.
    /// So a step run again in an agent's worktree never runs on the tree that failed. Held over each workflow this build ships.
    /// </summary>
    [Fact]
    public void EveryShippedRecovery_TakesWhatItPutRightIntoTheTreeOfTheStepItRunsAgain()
    {
        foreach (var workflow in WorkflowTemplates.ShippedWorkflows)
        {
            var recover = WorkflowTemplates.ShippedDefinition(workflow).Recover!;
            var takeIn = recover.Steps[^1];

            Assert.Equal(FlowRecover.FailedStep, recover.OnSuccess);
            Assert.Equal(
                ("take-in", "refresh", WorkflowStep.OfSource, (bool?)true, "continue", "merge", "fail"),
                (takeIn.Name, takeIn.Type, takeIn.Of, takeIn.All, takeIn.OnFailure, takeIn.Answers["foldTwoChanges"].Answer, takeIn.Answers["foldConflicts"].Answer));
            Assert.True(takeIn.WorksOnTargets);
            Assert.True(takeIn.IsRaised);
            Assert.Null(takeIn.When);
            Assert.Empty(takeIn.DependsOn);
            Assert.All(recover.Steps.SkipLast(1), step => Assert.False(Waits(recover.Steps, step, takeIn.Name), $"{workflow}'s '{step.Name}' waits for its take-in"));
        }
    }

    /// <summary>Whether <paramref name="step"/> waits for the step named <paramref name="on"/> of its own scope, by what it depends on, at any remove.</summary>
    private static bool Waits(IReadOnlyList<WorkflowStep> scope, WorkflowStep step, string on)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var next = new Queue<string>(step.DependsOn);

        while (next.TryDequeue(out var name))
        {
            if (name == on)
            {
                return true;
            }

            if (seen.Add(name) && scope.FirstOrDefault(candidate => candidate.Name == name) is { } waited)
            {
                foreach (var further in waited.DependsOn)
                {
                    next.Enqueue(further);
                }
            }
        }

        return false;
    }

    /// <summary>
    /// The review loop reads both lists its routing makes alike - the rework and the home audits: a class reopened twice
    /// or more, graded by the worst of its findings, keeps the loop going past its rounds as a rework of that grade does,
    /// and what the loop leaves at its bound holds it, so an audit still owed is written to the backlog and named in the
    /// pull request; a loop whose routing left nothing blocks nothing and leaves nothing. The pipeline's own leftover
    /// output reads the same lists of the loop's last routing, and is empty for an item a person answered skip, whose
    /// loop never ran - never a failure of the use that built nothing.
    /// </summary>
    [Fact]
    public void TheReviewLoop_ReadsTheHomeAuditsItsRoutingLeaves_AsItReadsTheRework()
    {
        var items = StepAt(WorkflowTemplates.ShippedDefinition().Steps, "rounds", "items");
        var repeat = StepAt(items.Steps, "fix").Repeat!;
        var audit = new JsonObject { ["reopenedClass"] = "c-rate", ["rounds"] = 2, ["severity"] = "high", ["findings"] = new JsonArray() };
        var nit = new JsonObject { ["title"] = "a name", ["severity"] = "nit", ["class"] = "introduced" };

        (bool Blocking, string Leftover) Decided(JsonArray rework, JsonArray homeAudit)
        {
            // What the route answered, as the loop reads the step: its root, the tree walking the member read.
            FlowValue Read(FlowExpression.Path path) => path.Root == "route"
                ? FlowValue.Of(new JsonObject { ["rework"] = rework.DeepClone(), ["homeAudit"] = homeAudit.DeepClone(), ["reopened"] = new JsonArray() })
                : throw new InvalidOperationException($"the loop reads '{path.Whole}'");

            return (
                FlowExpression.Parse(repeat.Blocking!).Evaluate(Read).AsBoolean(() => repeat.Blocking!),
                FlowExpression.Parse(repeat.Leftover!).Evaluate(Read).ToNode()!.ToJsonString());
        }

        // The pipeline's output, read as the use ends: the loop's last routing, through the loop - and, for an item a person
        // answered skip, whose loop never ran, a routing that reads nothing, which leaves nothing rather than failing the use.
        var left = Assert.Single(items.Use!.Outputs, output => output.Name == "leftover").From;

        string Left(JsonArray? rework, JsonArray? homeAudit)
            => FlowExpression.Parse(left).Evaluate(path => path.Root == "fix"
                ? rework is null || homeAudit is null
                    ? FlowValue.Missing
                    : FlowValue.Of(new JsonObject { ["route"] = new JsonObject { ["rework"] = rework.DeepClone(), ["homeAudit"] = homeAudit.DeepClone(), ["reopened"] = new JsonArray() } })
                : throw new InvalidOperationException($"the output reads '{path.Whole}'")).ToNode()!.ToJsonString();

        Assert.Equal((true, new JsonArray(audit.DeepClone()).ToJsonString()), Decided([], [audit.DeepClone()]));
        Assert.Equal((false, new JsonArray(nit.DeepClone()).ToJsonString()), Decided([nit.DeepClone()], []));
        Assert.Equal((false, "[]"), Decided([], []));
        Assert.Equal(new JsonArray(nit.DeepClone(), audit.DeepClone()).ToJsonString(), Left([nit.DeepClone()], [audit.DeepClone()]));
        Assert.Equal("[]", Left([], []));
        Assert.Equal("[]", Left(null, null));
        Assert.Equal("empty(route.rework) && empty(route.homeAudit)", repeat.Until);
        Assert.Equal("union(route.rework, route.homeAudit)", repeat.Leftover);
    }

    /// <summary>
    /// The item's own sweep runs the arms the record its newest closure check judged names, pending, on the item's own commit; an arm that is
    /// not as it should be - violated, survived or unattributed, the verdicts only an arm reaches - goes back to the
    /// builder by the rearm, and every other failure of the sweep is the machine's. No class-closure check of the item
    /// - the first, the rearm's, the review fix's - is given a list beside the record, for the builder writes none.
    /// </summary>
    [Fact]
    public void TheItemsSweep_RunsTheArmsItsBuilderLists_AndOnlyAnArmsOwnVerdictsGoBackToTheBuilder()
    {
        var items = StepAt(WorkflowTemplates.ShippedDefinition().Steps, "rounds", "items");
        var sweep = StepAt(items.Steps, "item-arms");
        var rearm = StepAt(items.Steps, "rearm");

        Assert.Equal(
            ("check-mutations", true, "run.itemArms", SweepStepRunner.ItemBase),
            (sweep.Type, sweep.Pending, sweep.Arms?.Expression, sweep.Base));
        Assert.Equal(("item-arms", "failure", "item-arms"), (rearm.On!.Step, rearm.On.Outcome, rearm.Then));
        Assert.Equal([LegExit.Violated, LegExit.Survived, LegExit.Unattributed], rearm.On.Codes);
        Assert.Equal(
            [("class-closure", null), ("rearm-closure", null), ("reclass-closure", (string?)null)],
            [
                .. new[] { StepAt(items.Steps, "class-closure"), StepAt(items.Steps, "rearm", "rearm-closure"), StepAt(items.Steps, "fix", "revise", "reclass-closure") }
                    .Select(step => (step.Name, step.Arms?.Expression)),
            ]);
    }

    /// <summary>
    /// The shipped flow declares its texts - the bar for recommendations, the one saying of what an issue being fixed is
    /// to the work items, its closure, the universe a repository's decisions range over, its rule for a definition of
    /// done, what a step does with an issue that was there before the run and how the engine chooses a work item's tests -
    /// and <c>init</c> writes <c>closure.md</c>
    /// once and never over a repository's own, exactly
    /// as it keeps <c>recommendations.md</c>: the file is the repository's from the day it is written.
    /// </summary>
    [Fact]
    public void TheShippedFlow_DeclaresItsTexts_AndShipsClosureMdAsTheRepositorysOwn()
    {
        var definition = WorkflowTemplates.ShippedDefinition();

        Assert.Equal(
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["recommendations"] = "recommendations.md",
                ["affected"] = "affected.md",
                ["closure"] = "closure.md",
                ["done"] = "done.md",
                ["issuesBefore"] = "issues-before.md",
                ["fixes"] = "fixes.md",
                ["baseline"] = "baseline.md",
                ["kind"] = "kind.md",
                ["testsKept"] = "tests-kept.md",
            },
            definition.Texts);
        Assert.Null(definition.Recommendations);

        using var temp = new TempDirectory();
        var fileSystem = new PhysicalFileSystem(FilePermissionsFactory.Create());
        var name = WorkflowTemplates.ShippedWorkflowName;
        var workflows = temp.Combine("tree", ".harness-config", "workflows");

        WorkflowTemplates.EnsureShipped(workflows, fileSystem, PathComparison);
        File.WriteAllText(Path.Combine(workflows, name, "closure.md"), "# The repository's own universe\n");
        File.Delete(Path.Combine(workflows, name, "recommendations.md"));

        var finished = WorkflowTemplates.EnsureShipped(workflows, fileSystem, PathComparison);

        Assert.Equal([$".harness-config/workflows/{name}/recommendations.md"], finished.Created);
        Assert.Equal("# The repository's own universe\n", File.ReadAllText(Path.Combine(workflows, name, "closure.md")));
    }

    /// <summary>
    /// <c>closure.md</c> says what reads it, as what ships does: an agent is given it only where its step's prompt
    /// reads <c>{text.closure}</c> - the planner's, the plan audit's, the item audit's and the builders', the prompts
    /// that plan, check and close the classes of the work items - and the file tells a repository its words weigh on
    /// what those prompts decide; the README says the same.
    /// </summary>
    [Fact]
    public void ClosureMd_IsReadByThePromptsThatPlanCheckAndCloseTheClasses()
    {
        Assert.Equal(
            ["item-pipeline/prompts/implement.md", "item-pipeline/prompts/remedy.md", "prompts/item-audit.md", "prompts/past-owner.md", "prompts/plan-audit.md", "prompts/plan.md", "prompts/triage.md"],
            [.. WorkflowTemplates.Files
                .Where(file => file != "closure.md" && WorkflowTemplates.TextOf(file)!.Contains("{text.closure}", StringComparison.Ordinal))
                .Order(StringComparer.Ordinal)]);
        Assert.Contains(
            "an agent is given it where its step's prompt reads `{text.closure}`, as the file stands when the prompt is given. The "
                + "prompts shipped beside it that read it are the triage's, the plan's, the plan audit's, the item audit's, the second look's at a request judged small and the builders' - the "
                + "implement prompt and the recovery's remedy - which plan, check and close the classes of the work items: what is "
                + "written here weighs on what they decide a class covers, so keep it true of the repository.",
            Prose.Words(WorkflowTemplates.TextOf("closure.md")!),
            StringComparison.Ordinal);
        Assert.Contains(
            "The triage's, the planner's, the plan audit's, the item audit's, the builders' prompts and that of the second look at a small request read `{text.closure}`, and the file says so: what a repository writes there weighs on what they decide a class covers.",
            Prose.Document("README.md"),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// The handoff is told where the run's commits stand by the run's own records, and that a worktree shows nothing of it:
    /// an agent that read it of its own tree, which is on no branch, told a person that no branch held the work. Red where
    /// the prompt gives no such fact, or the agent's definition does not say what its worktree is.
    /// </summary>
    [Fact]
    public void TheHandoff_IsToldWhereTheCommitsStand_NeverLeftToReadItOfItsWorktree()
    {
        var prompt = Prose.Words(WorkflowTemplates.TextOf("prompts/handoff.md")!);
        var scribe = Prose.Words(WorkflowTemplates.TextOf("agents/scribe.md")!);

        Assert.Contains("Where the commits stand: {run.commits}", prompt, StringComparison.Ordinal);
        Assert.Contains("Of branches, commits and what was pushed, write only what the line above on the commits says.", prompt, StringComparison.Ordinal);
        Assert.Contains("never what git shows in your worktree", scribe, StringComparison.Ordinal);
    }

    /// <summary>
    /// The pull request's body carries the counts by which a repository sees whether its rounds converge, as the report
    /// does: each class's claim, each item's counts, the classes reopened, the hotspots and what became of each issue
    /// carried to a later round - and of the closure's run texts it reads every one but the records whole, which are the
    /// self-audit's.
    /// </summary>
    [Fact]
    public void ThePullRequestsBody_CarriesEveryCountOfTheClosure()
    {
        var body = WorkflowTemplates.TextOf("prompts/pr-body.md")!;

        Assert.Equal(
            [WorkflowExpressions.RunClaims, WorkflowExpressions.RunCounts, WorkflowExpressions.RunHotspots, "preExisting", WorkflowExpressions.RunReopened],
            [.. WorkflowExpressions.RunTexts.Where(text => body.Contains($"{{run.{text}}}", StringComparison.Ordinal)).Except(["ran", "notRun", "red", "leftover", "assumptions"]).Order(StringComparer.Ordinal)]);
    }

    /// <summary>
    /// The prompts that search for a class's sites name the graph's <c>sites</c> operation first and text search after
    /// it - the plan's, the plan audit's and the item audit's, and the plan's searches - so a class's site list is
    /// never searched by text alone where the graph joins the data, and what the graph lists only is said by the
    /// answer's coverage lines rather than assumed covered: the planner's text search for what the graph does not see,
    /// and each audit's own text search over the whole tree beside the
    /// graph's, never the plan's searches (spec 01, the plan audit's step 11), so the audit stays the independent check.
    /// </summary>
    [Fact]
    public void ThePromptsThatSearchForAClassSites_NameTheGraphsSitesFirst_AndTextSearchAfterIt()
    {
        Assert.Equal(
            ["prompts/item-audit.md", "prompts/plan-audit.md"],
            [.. WorkflowTemplates.Files
                .Where(file => file.StartsWith("prompts/", StringComparison.Ordinal) && Prose.Words(WorkflowTemplates.TextOf(file)!).Contains("graph's sites first", StringComparison.Ordinal))
                .Order(StringComparer.Ordinal)]);
        Assert.Contains(
            "graph's sites first: it joins every place that decides the data - what defines, calls, uses, makes, references, inherits, implements or overrides it, every literal that holds it and every key it names - and its coverage lines say what it searched by text alone, for nothing is assumed of a language with no extractor. "
                + "Its find, node and related beside it for the names and for what reads and calls them, its impact for everything a change of a node reaches, its around and its outline - of a file or a directory - to know where a node stands before reading any file whole, and text search for what the graph does not see.",
            Prose.Words(WorkflowTemplates.TextOf("kind.md")!),
            StringComparison.Ordinal);
        Assert.Contains(
            "the graph's sites first, which joins every place that decides the data and says by its coverage lines what it searched by text alone - its find, node and related beside it for the names and for what reads and calls them, its impact for everything a change of a node reaches, its around and its outline to know where a node stands before reading a file whole - and text search for what it does not see.",
            WorkflowTemplates.TextOf("schemas/plan.schema.json")!,
            StringComparison.Ordinal);
        Assert.Contains(
            "Search the data yourself - the kind, the key, the diagnostic, the verb, the literal - the graph's sites first - it joins every place that decides the data, and its coverage lines say what it searched by text alone - and your own text search beside it over the whole tree, across every tier, format, target and file kind and not only what the graph does not answer, never the plan's searches;",
            Prose.Words(WorkflowTemplates.TextOf("prompts/plan-audit.md")!),
            StringComparison.Ordinal);
        Assert.Contains(
            "Search the data yourself - the kind, the key, the diagnostic, the verb, the literal - the graph's sites first - it joins every place that decides the data, and its coverage lines say what it searched by text alone - and your own text search beside it over the whole tree, not only what the graph does not answer, never the plan's searches, and never the file the defect was seen in alone: across every tier, format, target and file kind.",
            Prose.Words(WorkflowTemplates.TextOf("prompts/item-audit.md")!),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// Every shipped prompt that sends its agent to the graph - its words name the graph - belongs only to steps offered
    /// the graph's tool: each step that reads it, its graph resolved as the run resolves it (<see cref="WorkflowStep.GraphOf"/>
    /// by the step its conversation began with, <see cref="ResumeChain.Root"/>, and that step's agent as its own workflow's
    /// <c>agents/</c> file reads it, the shipped flow's graphify step upstream of every step that reads a prompt), is
    /// <c>tools</c>. A prompt that names an operation no tool of its step answers sends the agent to a tool it does not have.
    /// </summary>
    [Fact]
    public void EveryPromptThatNamesTheGraph_BelongsToAStepOfferedTheGraphsTool()
    {
        var definition = WorkflowTemplates.ShippedDefinition();
        var naming = new List<string>();

        foreach (var (path, step) in NamedFiles.Steps(definition).Where(entry => entry.Step.Type == "reason"))
        {
            // A prompt the definition gives by an expression is read where the step starts, from text another step wrote.
            foreach (var prompt in new[] { step.Prompt, step.ResumePrompt }.OfType<string>().Where(prompt => !prompt.StartsWith('{')))
            {
                var file = Below(step.WorkflowOf, prompt);

                if (!System.Text.RegularExpressions.Regex.IsMatch(WorkflowTemplates.TextOf(file)!, @"\bgraph\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
                {
                    continue;
                }

                naming.Add(file);

                // The graph a step is given is its conversation's: the step its chain of work began with, by that step's agent.
                var root = ResumeChain.Root(definition, definition.PlaceOf(path), step);
                var agent = root.Agent is { } named
                    ? AgentDefinitionParser.Parse(WorkflowTemplates.TextOf(Below(root.WorkflowOf, $"agents/{named}.md"))!, named).Definition
                    : null;
                var mode = WorkflowStep.GraphOf(root, agent, graphUpstream: true);

                Assert.True(mode == "tools", $"'{file}' names the graph, and step '{path}' is given the graph '{mode}'");
            }
        }

        // The prompts that name the graph today, so a new one is held as it comes.
        Assert.Equal(
            ["item-pipeline/prompts/home-audit.md", "item-pipeline/prompts/rework.md", "prompts/fix-plan.md", "prompts/item-audit.md", "prompts/plan-audit.md", "prompts/plan.md", "prompts/pre-existing.md"],
            [.. naming.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)]);

        // A file of a workflow the shipped one uses is named under that workflow's place, as the embedded set holds it.
        static string Below(string? owner, string named)
            => NamedFiles.PlaceOf(WorkflowTemplates.ShippedWorkflowName, owner) is { Length: > 0 } place ? $"{place}/{named}" : named;
    }

    /// <summary>
    /// The shipped workflow's builders and its deferrals step file issues, and no other step says so; each balance of its
    /// anchors lets through an issue that says what is in its way and what would lift it; and no shipped prompt sends an
    /// agent to a rows directory, which none may write. Red where a step is given the tools its prompt never names, or a
    /// balance fails the run for an honest deferral.
    /// </summary>
    [Fact]
    public void TheShippedWorkflow_FilesIssuesInItsBuildersAndItsDeferrals_AndLetsThroughTheOnesThatWait()
    {
        var steps = NamedFiles.Steps(WorkflowTemplates.ShippedDefinition()).ToList();

        Assert.Equal(["deferrals", "implement", "redo", "undo"], steps.Where(entry => entry.Step.FilesIssues is true).Select(entry => entry.Step.Name).Distinct().Order(StringComparer.Ordinal));
        Assert.All(steps.Where(entry => entry.Step.Type == "anchor-balance"), entry => Assert.True(entry.Step.LetWaiting, entry.Path));
        Assert.All(
            WorkflowTemplates.ShippedWorkflows.SelectMany(workflow => WorkflowTemplates.FilesOf(workflow).Select(file => (workflow, file))).Where(entry => entry.file.EndsWith(".md", StringComparison.Ordinal)),
            entry => Assert.DoesNotContain("rows directory", WorkflowTemplates.TextOf(entry.file, entry.workflow)!, StringComparison.Ordinal));
    }

    /// <summary>
    /// Every tool a shipped text names is one the registry offers the agent that reads it (<see cref="AgentTools.Offered"/>,
    /// the one place a step's tools are chosen), so no text sends its agent to a tool it does not have. A text names a tool
    /// by a code span that is the tool's name, or - as a schema's description says one - by a name of the registry's that
    /// holds an underscore, standing as a word. Read by each reason step of both shipped workflows - its prompts, each file
    /// a use fills an input that gives one with, the texts they read, its answer's schema and the agent its conversation
    /// began with (<see cref="ResumeChain.Root"/>) - on that agent's ground (<see cref="AgentStepGround.Of"/>), with its
    /// graph as the run resolves it and every leg tool a repository can give, so only a tool the agent is never given
    /// fails; by the advisor, which reads where the asking step works and is given no leg, no graph and no web, as its
    /// runner asks it; and by the reporter and the report analyst, whose tools read alone. And each reader's definition
    /// asks only for what its runner gives it - every capability it names is one a tool it is offered needs - so the
    /// advisor's asks to read alone.
    /// </summary>
    [Fact]
    public void EveryToolAShippedTextNames_IsOneTheRegistryOffersTheAgentThatReadsIt()
    {
        var workspace = new AgentWorkspace("C:/trees/w1", "C:/runs/r1/agents/a1/work", "C:/source/repo", [], "C:/trees/w1", "C:/source/repo/.orchestrators/r1");
        var legs = new AgentToolOffer { Measure = true, ListTests = true, BuildLeg = true, Runners = ["units"], Programs = true };
        var named = new SortedSet<string>(StringComparer.Ordinal);

        foreach (var workflow in WorkflowTemplates.ShippedWorkflows)
        {
            var definition = WorkflowTemplates.ShippedDefinition(workflow);

            foreach (var (path, step) in NamedFiles.Steps(definition).Where(entry => entry.Step.Type == "reason"))
            {
                // The agent a step runs as is its conversation's: the step its chain of work began with, by that step's agent.
                var root = ResumeChain.Root(definition, definition.PlaceOf(path), step);
                var agent = root.Agent is { } name ? AgentOf(workflow, Below(workflow, root.WorkflowOf, $"agents/{name}.md"), name) : null;
                var ground = AgentStepGround.Of(new HarnessConfig(), agent, root, workspace, webSearchGiven: true, DssHarness.Core.Agents.Isolation.HiddenGround.None);
                var offer = legs with
                {
                    Graph = WorkflowStep.GraphOf(root, agent, graphUpstream: true) == "tools" ? CodebaseGraphTool.Operations(write: true, narrow: true) : null,
                    Issues = step.LooksUpIssues,
                    KeptIssues = root.FilesIssues is true,
                };
                List<string> files = [.. new[] { step.Prompt, step.ResumePrompt }.OfType<string>().SelectMany(prompt => PromptsOf(workflow, definition, step, prompt))];

                if (root.Agent is { } own)
                {
                    files.Add(Below(workflow, root.WorkflowOf, $"agents/{own}.md"));
                }

                if (step.Outputs is { } outputs)
                {
                    files.Add(Below(workflow, step.WorkflowOf, outputs));
                }

                Holds($"step '{path}' of {workflow}", workflow, definition, files, agent, ground, offer, named);
            }

            // The advisor reads where the asking step works and is given no leg, no graph and no web; the reporter reads
            // the run's records alone - each on the ground its runner builds.
            var advisor = definition.Advisor!;
            var advisorAgent = AgentOf(workflow, $"agents/{advisor.Agent}.md", advisor.Agent);
            var advises = AgentStepGround.Of(
                new HarnessConfig(),
                advisorAgent,
                new WorkflowStep { Name = "advisor", Type = "reason" },
                workspace,
                webSearchGiven: false,
                DssHarness.Core.Agents.Isolation.HiddenGround.None,
                readsOnly: true);

            Holds($"the advisor of {workflow}", workflow, definition, [advisor.Prompt, $"agents/{advisor.Agent}.md"], advisorAgent, advises, new AgentToolOffer(), named);

            var reporter = definition.Reporter!;
            var reporterAgent = AgentOf(workflow, $"agents/{reporter.Agent}.md", reporter.Agent);

            Holds(
                $"the reporter of {workflow}",
                workflow,
                definition,
                [reporter.StatusPrompt, reporter.AskPrompt, $"agents/{reporter.Agent}.md"],
                reporterAgent,
                RecordsReader(reporterAgent, workspace),
                new AgentToolOffer(),
                named);
        }

        var analyst = AgentOf(WorkflowTemplates.ShippedWorkflowName, $"agents/{WorkflowTemplates.AnalystAgent}.md", WorkflowTemplates.AnalystAgent);
        string[] outputsOwn = [$"agents/{WorkflowTemplates.OutputsAgent}.md", $"prompts/{WorkflowTemplates.OutputsPrompt}.md"];

        Holds(
            "the report analyst",
            WorkflowTemplates.ShippedWorkflowName,
            WorkflowTemplates.ShippedDefinition(),
            [.. WorkflowTemplates.ToolOwnFiles.Except(outputsOwn)],
            analyst,
            RecordsReader(analyst, workspace),
            new AgentToolOffer(),
            named);

        var outputsReader = AgentOf(WorkflowTemplates.ShippedWorkflowName, outputsOwn[0], WorkflowTemplates.OutputsAgent);

        Holds(
            "the reader of a project's build outputs",
            WorkflowTemplates.ShippedWorkflowName,
            WorkflowTemplates.ShippedDefinition(),
            outputsOwn,
            outputsReader,
            AgentStepGround.Of(new HarnessConfig(), outputsReader, new WorkflowStep { Name = WorkflowTemplates.OutputsAgent, Type = "reason" }, workspace, webSearchGiven: false, DssHarness.Core.Agents.Isolation.HiddenGround.None, readsOnly: true),
            new AgentToolOffer(),
            named);

        // The tools the shipped texts name today, so a text that names one is held as it comes and none is lost unseen.
        Assert.Equal(["amend_issue", "build_leg", "close_issue", "file_issue", "git_history", "harness_read", "list_tests", "measure", "read_result", "run_program", "run_runner", "search_files", "search_issues", "view_file", "web_fetch"], [.. named]);

        // The run's reporter and its report analyst, on the ground their runner builds: reads alone, narrowed to the run's records.
        static AgentPolicyGround RecordsReader(AgentDefinition? agent, AgentWorkspace workspace)
            => AgentStepGround.Of(new HarnessConfig(), agent, new WorkflowStep { Name = "reporter", Type = "reason" }, workspace, webSearchGiven: false, DssHarness.Core.Agents.Isolation.HiddenGround.None, readsOnly: true) with
            {
                ReporterRoot = workspace.RunDirectory,
            };
    }

    /// <summary>
    /// Holds each tool <paramref name="files"/> name - and each text they read, <c>{text.&lt;name&gt;}</c> and
    /// <c>{recommendations}</c> - to those the registry offers on <paramref name="ground"/> with <paramref name="offer"/>,
    /// adding each tool named to <paramref name="named"/>; and <paramref name="agent"/>'s definition, where the reader has
    /// one, to what its runner gives it: each capability it asks for is one a tool it is offered needs, for a definition
    /// never asks for what its reader cannot get.
    /// </summary>
    private static void Holds(string reader, string workflow, WorkflowDefinition definition, IReadOnlyList<string> files, AgentDefinition? agent, AgentPolicyGround ground, AgentToolOffer offer, ISet<string> named)
    {
        var tools = AgentTools.Offered(ground, offer);
        var offered = tools.Select(tool => tool.Name).ToHashSet(StringComparer.Ordinal);
        var read = files.ToList();

        if (agent is not null)
        {
            Assert.Equal(
                [],
                agent.May.Where(capability => !tools.Any(tool => tool.Needs == Enum.Parse<AgentCapability>(capability, ignoreCase: true)))
                    .Select(capability => $"{reader}'s definition asks for {capability}, which gives it no tool"));
        }

        foreach (var file in files)
        {
            foreach (Match placeholder in Regex.Matches(Shipped(file), @"\{text\.(\w+)\}|\{(recommendations)\}"))
            {
                read.Add(definition.Texts![placeholder.Groups[1].Success ? placeholder.Groups[1].Value : placeholder.Groups[2].Value]);
            }
        }

        foreach (var file in read.Distinct(StringComparer.Ordinal))
        {
            foreach (var tool in ToolsNamed(Shipped(file)))
            {
                named.Add(tool);
                Assert.True(
                    offered.Contains(tool),
                    $"'{file}' names the tool '{tool}', which {reader} is not offered; it is offered {string.Join(", ", offered.Order(StringComparer.Ordinal))}");
            }
        }

        string Shipped(string file)
            => WorkflowTemplates.TextOf(file, workflow) ?? throw new InvalidOperationException($"{reader} reads '{file}', which the {workflow} workflow does not ship");
    }

    /// <summary>
    /// The code spans of <paramref name="text"/> that begin with a program the policy knows, each a command line its reader
    /// would be asked to run: one the heavy-command recognitions tell (<see cref="HeavyCommands.Of"/>, the one owner of which
    /// programs those are), and git, dotnet, npm and the shells, which they leave to the policy's own reading.
    /// </summary>
    /// <param name="text">A shipped text.</param>
    /// <param name="place">Where a recognition reads what tells how a program starts: nowhere that tells it anything.</param>
    private static IReadOnlyList<string> CommandLines(string text, CommandPlace place)
        => [.. Regex.Matches(text, "`([^`\n]+)`")
            .Select(span => span.Groups[1].Value)
            .Where(span => span.Split(' ', StringSplitOptions.RemoveEmptyEntries) is [var program, ..] words
                && (Programs.Contains(program) || HeavyCommands.Of(words, place) is not null))];

    /// <summary>The programs beside the heavy ones no shipped text names at the start of a code span.</summary>
    private static readonly HashSet<string> Programs = new(StringComparer.Ordinal) { "git", "dotnet", "npm", "bash", "sh", "pwsh" };

    /// <summary>
    /// The tools of the registry <paramref name="text"/> names: each whose name stands in a code span by itself, or - as a
    /// schema's description says one - whose name holds an underscore and stands as a word.
    /// </summary>
    private static IReadOnlyList<string> ToolsNamed(string text)
        => [.. AgentTools.Registry.Select(tool => tool.Name).Where(name =>
            text.Contains($"`{name}`", StringComparison.Ordinal)
            || (name.Contains('_', StringComparison.Ordinal) && Regex.IsMatch(text, $@"(?<!\w){Regex.Escape(name)}(?!\w)")))];

    /// <summary>A shipped agent file of <paramref name="workflow"/>, read by the agent definition's own reader.</summary>
    private static AgentDefinition AgentOf(string workflow, string file, string name)
        => AgentDefinitionParser.Parse(WorkflowTemplates.TextOf(file, workflow)!, name).Definition
            ?? throw new InvalidOperationException($"the {workflow} workflow's '{file}' does not read as an agent definition");

    /// <summary>A file of a workflow <paramref name="workflow"/> uses, under that workflow's place, as the embedded set holds it.</summary>
    private static string Below(string workflow, string? owner, string file)
        => NamedFiles.PlaceOf(workflow, owner) is { } place
            ? place.Length > 0 ? $"{place}/{file}" : file
            : throw new InvalidOperationException($"the workflow '{owner}' is outside the {workflow} workflow's directory");

    /// <summary>
    /// The prompt files <paramref name="prompt"/> of <paramref name="step"/> stands for: the file it names, or, for a prompt
    /// an input gives, each file a use of the step's workflow fills that input with - its with value, else the input's
    /// default.
    /// </summary>
    private static IEnumerable<string> PromptsOf(string workflow, WorkflowDefinition definition, WorkflowStep step, string prompt)
    {
        if (!prompt.StartsWith('{'))
        {
            return [Below(workflow, step.WorkflowOf, prompt)];
        }

        var input = prompt["{input.".Length..^1];

        return [.. NamedFiles.Steps(definition)
            .Select(entry => entry.Step)
            .Where(use => use.Use is { } used && used.Name == step.WorkflowOf)
            .Select(use => use.With.TryGetValue(input, out var with) ? with : use.Use!.Inputs.Single(declared => declared.Name == input).Default!)
            .Select(file => Below(workflow, step.WorkflowOf, file))];
    }

    /// <summary>
    /// No issue is pushed into the prompt of a shipped step that looks the issues up (<see cref="WorkflowStep.LooksUpIssues"/>)
    /// as it works: none of its prompts reads <c>{run.preExisting}</c> - every issue the run holds, said again at each
    /// visit of the step and growing with the run - for it looks them up with <c>search_issues</c>, as a triage does. Only
    /// the handoff reads it, saying the issues once, at the run's end, as the pull request's body does.
    /// </summary>
    [Fact]
    public void NoShippedStepThatLooksUpIssues_IsToldEveryIssueInItsPromptButTheHandoff()
    {
        var told = new SortedSet<string>(StringComparer.Ordinal);

        foreach (var workflow in WorkflowTemplates.ShippedWorkflows)
        {
            var definition = WorkflowTemplates.ShippedDefinition(workflow);

            foreach (var (_, step) in NamedFiles.Steps(definition).Where(entry => entry.Step.LooksUpIssues))
            {
                foreach (var file in new[] { step.Prompt, step.ResumePrompt }.OfType<string>().SelectMany(prompt => PromptsOf(workflow, definition, step, prompt)))
                {
                    if (WorkflowTemplates.TextOf(file)!.Contains("{run.preExisting}", StringComparison.Ordinal))
                    {
                        _ = told.Add(file);
                    }
                }
            }
        }

        Assert.Equal(["prompts/handoff.md"], told);
        Assert.Contains(
            "no issue is pushed into its prompt, and no shipped prompt of such a step but the handoff's, which says the issues once at the run's end, reads them.",
            Prose.Words(DssHarness.Core.Help.HelpTopics.Render("workflows")),
            StringComparison.Ordinal);
        Assert.Contains(
            "no issue is pushed into its prompt, and no shipped prompt of such a step but the handoff's, which says the issues once at the run's end, reads them.",
            Prose.Document("README.md"),
            StringComparison.Ordinal);
        Assert.Contains(
            "the engine pushes none into their prompts, which grow with no issue the run took, and no shipped prompt of such a step reads `{run.preExisting}` but the handoff's, which says the issues once, at the run's end, as the pull request's body does.",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// No shipped text asks its agent for a command line: a flow agent acts through this tool's own tools alone - the
    /// history read with <c>git_history</c>, the legs built, measured and run with <c>build_leg</c>, <c>measure</c> and
    /// <c>run_runner</c> - so no file of either shipped workflow, none of the report analyst's own, no tool's description
    /// and not the side-task's system prompt holds a code span that begins with a program the policy knows
    /// (<see cref="CommandLines"/>), whatever the words around it - but the texts the reporter reads, written for the person
    /// it answers, which name this tool's commands for them - nor the words an agent was once asked to run a command in;
    /// the side-task's says its agent runs none, and the files that read the history name its tool.
    /// </summary>
    [Fact]
    public void NoShippedText_AsksItsAgentForACommandLine()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var place = new CommandPlace(temp.Path, temp.Path, harness.Platform.PlatformKey, harness.FileSystem, _ => null, () => []);

        // The words each way an agent was asked to run a command was said in, before the tool's own took its place.
        string[] asks =
        [
            "run_command", "Bash", "command you ran", "you ran a command", "a command that reads", "tools let you", "run what shows it",
            "run what you may run", "show what you ran instead", "the measure tool", "its program exited",
        ];
        List<(string Name, string Text)> texts =
        [
            .. WorkflowTemplates.ShippedWorkflows.SelectMany(workflow => WorkflowTemplates.FilesOf(workflow).Select(file => ($"{workflow}: {file}", WorkflowTemplates.TextOf(file, workflow)!))),
            .. WorkflowTemplates.ToolOwnFiles.Select(file => ($"the tool's own {file}", WorkflowTemplates.TextOf(file)!)),
            ("the side-task's system prompt", SideTaskService.AgentSystemPrompt),
        ];

        // The texts the reporter reads are written for the person it answers, and name this tool's commands for them.
        var forAPerson = WorkflowTemplates.ShippedWorkflows
            .Select(workflow => (Workflow: workflow, Reporter: WorkflowTemplates.ShippedDefinition(workflow).Reporter!))
            .SelectMany(each => new[] { each.Reporter.StatusPrompt, each.Reporter.AskPrompt, $"agents/{each.Reporter.Agent}.md" }.Select(file => $"{each.Workflow}: {file}"))
            .ToHashSet(StringComparer.Ordinal);

        foreach (var (name, text) in texts)
        {
            var words = Prose.Words(text);

            Assert.Equal([], asks.Where(ask => words.Contains(ask, StringComparison.Ordinal)).Select(ask => $"{name}: {ask}"));
        }

        foreach (var (name, text) in texts.Where(shipped => !forAPerson.Contains(shipped.Name)).Concat(AgentTools.Registry.Select(tool => ($"the description of {tool.Name}", tool.Description))))
        {
            Assert.Equal([], CommandLines(text, place).Select(span => $"{name}: `{span}`"));
        }

        // The rule holds of what it is for: a command line is caught whatever words lead to it, and a tool's own name is none.
        Assert.Equal(["dotnet test", "git log -3", "ctest --test-dir build"], CommandLines("run `dotnet test`, then `git log -3` and `ctest --test-dir build`", place));
        Assert.Empty(CommandLines("call `measure`, `git_history` with `log`, and `build_leg`", place));

        Assert.Contains("with the DssHarness tools you are given - never a shell or a program of your own.", SideTaskService.AgentSystemPrompt, StringComparison.Ordinal);

        // The files that read the history name its tool, so none goes back to a command for it.
        Assert.Equal(
            [
                "agents/advisor.md", "agents/auditor.md", "agents/pre-existing-triage.md", "agents/prioritizer.md",
                "item-pipeline/prompts/review-scope.md", "item-pipeline/prompts/review.md", "item-pipeline/prompts/undo.md",
                "prompts/pre-existing.md", "prompts/priority.md", "prompts/self-audit.md",
            ],
            [.. WorkflowTemplates.Files.Where(file => ToolsNamed(WorkflowTemplates.TextOf(file)!).Contains(AgentTools.GitHistory)).Order(StringComparer.Ordinal)]);
        Assert.Contains(AgentTools.GitHistory, ToolsNamed(WorkflowTemplates.TextOf("prompts/pre-existing.md", DssHarness.Core.Testing.Shards.UnshardedLegs.Workflow)!));
    }

    /// <summary>
    /// Every prompt of the item pipeline that builds or goes on with an item reads the item's classes: the builders'
    /// prompts hold the class-closure paragraph beside the item's classes, its noClass reason and the repository's
    /// universe, the implementer's definition holds the paragraph, and every prompt that goes on with an item - mend
    /// (which serves remend and rearm-mend too), rework, reconcile (resettle, rearm-settle and release-settle), anchors
    /// (recite), unblock, redo and undo - reads them
    /// with the record so far under "The class you are closing", so a fresh agent is given the class, never trusted to
    /// remember it. The recovery's remedy builds fresh, so it holds the builders' part alone: its record starts empty,
    /// and a step's prompt reads no step that is not before it. Of the prompts that build nothing, the
    /// review's alone reads the classes, for its reviewers to judge the work by. The record is what the implement step's answer schema
    /// requires, closure among its members.
    /// </summary>
    [Fact]
    public void EveryPromptThatBuildsOrGoesOnWithAnItem_IsGivenTheClassItCloses_AndTheRecordSoFar()
    {
        string[] goesOn =
        [
            "item-pipeline/prompts/anchors.md",
            "item-pipeline/prompts/closure-record.md",
            "item-pipeline/prompts/home-audit.md",
            "item-pipeline/prompts/mend.md",
            "item-pipeline/prompts/rearm.md",
            "item-pipeline/prompts/redo.md",
            "item-pipeline/prompts/reconcile.md",
            "item-pipeline/prompts/rework.md",
            "item-pipeline/prompts/undo.md",
            "item-pipeline/prompts/unblock.md",
        ];

        foreach (var prompt in goesOn)
        {
            var text = WorkflowTemplates.TextOf(prompt)!;

            Assert.Contains("## The class you are closing", text, StringComparison.Ordinal);
            Assert.Contains("{input.item.classes}", text, StringComparison.Ordinal);
            Assert.Contains("{implement.latest.closure}", text, StringComparison.Ordinal);
        }

        foreach (var builds in new[] { "item-pipeline/prompts/implement.md", "item-pipeline/prompts/remedy.md" })
        {
            var text = Prose.Words(WorkflowTemplates.TextOf(builds)!);

            Assert.Contains(
                "For every class of your item, before you edit: read its invariant, its one home and its site list below, and check them in the code; a site the list missed is yours to add",
                text,
                StringComparison.Ordinal);
            Assert.Contains("Nothing is folded without the record.", text, StringComparison.Ordinal);
            Assert.Contains(
                "That check reads your answer as you give it, over your tree as it then stands: what it finds wrong with the record is told you here, in this conversation, to put right in the answer you give again.",
                text,
                StringComparison.Ordinal);
            Assert.Contains("{input.item.classes}", text, StringComparison.Ordinal);
            Assert.Contains("{input.item.noClass}", text, StringComparison.Ordinal);
            Assert.Contains("{text.closure}", text, StringComparison.Ordinal);
        }

        Assert.Contains(
            "For every class of your item, before you edit: read its invariant, its one home and its site list below, and check them in the code",
            Prose.Words(WorkflowTemplates.TextOf("item-pipeline/agents/implementer.md")!),
            StringComparison.Ordinal);

        // What the review may find of the choice of tests: one that comes to the change, by what is named, never a wider choice.
        Assert.Contains("The choice follows the rule above, and that it could have been wider is no finding", Prose.Words(WorkflowTemplates.TextOf("item-pipeline/prompts/review.md")!), StringComparison.Ordinal);
        Assert.Contains("in its text what brings such a test to the change. That more tests could have been run is no finding.", Prose.Words(WorkflowTemplates.TextOf("item-pipeline/agents/reviewer-tests.md")!), StringComparison.Ordinal);

        // The builders, the goings-on and the review alone read the classes; no other shipped file does.
        Assert.Equal(
            [.. goesOn.Append("item-pipeline/prompts/implement.md").Append("item-pipeline/prompts/remedy.md").Append("item-pipeline/prompts/review.md").Append("item-pipeline/prompts/small-request.md").Order(StringComparer.Ordinal)],
            [.. WorkflowTemplates.Files
                .Where(file => WorkflowTemplates.TextOf(file)!.Contains("{input.item.classes}", StringComparison.Ordinal))
                .Order(StringComparer.Ordinal)]);

        var schema = JsonDocument.Parse(Read("item-pipeline/schemas/implement.schema.json")).RootElement;

        Assert.Contains(schema.GetProperty("required").EnumerateArray(), member => member.GetString() == "closure");

        // Each class's arm is its own entry's, which the item's sweep runs by the record; and the builder writes nothing
        // the engine or the plan already holds: no list of the arms, no account of its calls, no invariant, home or sites
        // that are as planned.
        Assert.Equal(["summary", "done", "closure", "tests", "reuse", "blocked", "declined", "testsChanged", "preExisting"], schema.GetProperty("properties").EnumerateObject().Select(member => member.Name));
        Assert.Equal(
            ["class", "searches", "universe", "pin", "arm", "neighbours", "claim"],
            schema.GetProperty("properties").GetProperty("closure").GetProperty("items").GetProperty("required").EnumerateArray().Select(member => member.GetString()));

        // The builders measure on declared legs alone, and name any other reference unmeasured; a neighbour
        // names its leg and its tests and no call, for the check finds their newest run itself, one showing every cell whose
        // tests it ran. And each says itself how the work is judged.
        foreach (var builds in new[] { "item-pipeline/prompts/implement.md", "item-pipeline/prompts/remedy.md" })
        {
            Assert.Contains(
                "`list_tests` lists a leg's tests on its build, running none. `measure` takes the leg, the tests - each exactly as `list_tests` gives it, none for every test of the leg - and the cell you are measuring, runs those tests of that leg, and answers what they showed",
                Prose.Words(WorkflowTemplates.TextOf(builds)!),
                StringComparison.Ordinal);
            Assert.Contains(
                "Only a leg this run's configuration declares is measured; a reference that is no declared leg - a tool, a service, another implementation - is named unmeasured, with the reason, and so is a cell the tool answers unmeasured.",
                Prose.Words(WorkflowTemplates.TextOf(builds)!),
                StringComparison.Ordinal);
            Assert.Contains(
                "Every answer you may have to cite gives its call a number - `call 7` in its first line, or its `call` member - and your record cites a search by that number alone: the engine keeps what each asked and answered. "
                    + "A cell it cites by no call: name the cell, the leg and the tests that show it, each by its whole name, and the check finds itself what ran them; a skipped test shows nothing. "
                    + "Your work's own tests, which the engine runs after you answer, count as your `measure` calls do: they run what your change reaches, so a cell shown there needs no run of yours and may wait on them. "
                    + "A run made before a later edit shows nothing. So measure what you need to know while you work, and the tests of a cell your change does not reach once, after your last edit, never again for another cell. "
                    + "A fix is shown, never said: the newest run of those tests in the tree as it is must have passed.",
                Prose.Words(WorkflowTemplates.TextOf(builds)!),
                StringComparison.Ordinal);
            Assert.Contains("## How your work is judged These lines are all of it: a reviewer's own instructions ask nothing more of your work.", Prose.Words(WorkflowTemplates.TextOf(builds)!), StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// The shipped flow never stops for no reason: a run of it ends done, or asks a person only what
    /// a person must settle. Every step says what its failure does, in the file: onFailure: recover on each step that
    /// builds, tests, folds, checks, commits, pushes or waits - the check steps of a block whose handler takes the
    /// block's failure first say it through the block - and the reads told on and never judged - the codebase's graph,
    /// the CI read, the baseline and the catch-ups - say continue;
    /// a reasoning step is never recovered: its agent is tried again and on its fallback, quota or a
    /// failing provider pauses the run, and what still fails is asked (onFailure: pause). The recovery says, in the
    /// file too, that the step that gave it its failure runs again once it is done (onSuccess: failed-step), and that a
    /// failure of its own work is asked (onFailure: pause) - no step calls itself; none of its steps gives it a failure. What is left to a person is the list below: what blocks the request, the plan's
    /// approval, what a builder says only a person can give, tests no safe way was found to split, and what a diagnosis
    /// says only a person can lift - each with the advisor's recommendation and the choices.
    /// </summary>
    [Fact]
    public void TheShippedFlow_GivesEveryFailureToItsRecovery_AndAsksAPersonOnlyWhereOneMust()
    {
        var definition = WorkflowTemplates.ShippedDefinition();
        var recover = Assert.IsType<FlowRecover>(definition.Recover);

        Assert.Equal(FlowRecover.FailedStep, recover.OnSuccess);
        Assert.Equal(FlowRecover.PauseOnFailure, recover.OnFailure);
        Assert.Equal(5, recover.MaxVisits);
        Assert.Equal("diagnose", recover.Steps[1].Resume);
        Assert.Equal(["small-mends", "diagnose", "direction", "redirect", "remedy-check", "remedies", "publish", "take-in"], [.. recover.Steps.Select(step => step.Name)]);

        var passedOver = new List<string>();
        var untried = new List<string>();
        var untriaged = new List<string>();
        var otherwise = new List<string>();
        var asking = new List<string>();

        Walk(definition.Steps, parent: null, inherited: null, recovering: false, failTo: null);
        Walk(recover.Steps, parent: "recover", inherited: null, recovering: true, failTo: null);

        // Only the reads that are told on, never judged - the baseline among them - pass a failure over; every reasoning step asks, every other
        // step of the flow gives its failure to the recovery - through the pipeline's failTo input, filled 'recover'
        // by the rounds' use - and no step of the recovery does: the pipeline's machine steps are filled 'pause'
        // there, so each that fails asks a person on its own, the remedies beside it going on, rather than ending
        // the remedies with nothing more started.
        Assert.Equal(
            [
                "codebase",
                "shard-ways.ways.items.mend-taken-in", "shard-ways.ways.items.reconcile.catch-up", "shard-ways.ways.items.rearm.rearm-mend-taken-in", "shard-ways.ways.items.rearm.rearm-reconcile.rearm-catch-up",
                "shard-ways.ways.items.fix.revise.remend-taken-in", "shard-ways.ways.items.fix.revise.rereconcile.recatch-up", "shard-ways.ways.items.release-reconcile.release-catch-up",
                "ci",
                "small.make.mend-taken-in", "small.make.reconcile.catch-up", "small.make.rearm.rearm-mend-taken-in", "small.make.rearm.rearm-reconcile.rearm-catch-up",
                "small.make.fix.revise.remend-taken-in", "small.make.fix.revise.rereconcile.recatch-up", "small.make.release-reconcile.release-catch-up",
                "baseline",
                "rounds.items.mend-taken-in", "rounds.items.reconcile.catch-up", "rounds.items.rearm.rearm-mend-taken-in", "rounds.items.rearm.rearm-reconcile.rearm-catch-up",
                "rounds.items.fix.revise.remend-taken-in", "rounds.items.fix.revise.rereconcile.recatch-up", "rounds.items.release-reconcile.release-catch-up",
                "recover.small-mends.mend-taken-in", "recover.small-mends.reconcile.catch-up", "recover.small-mends.rearm.rearm-mend-taken-in", "recover.small-mends.rearm.rearm-reconcile.rearm-catch-up",
                "recover.small-mends.fix.revise.remend-taken-in", "recover.small-mends.fix.revise.rereconcile.recatch-up", "recover.small-mends.release-reconcile.release-catch-up",
                "recover.remedies.mend-taken-in", "recover.remedies.reconcile.catch-up", "recover.remedies.rearm.rearm-mend-taken-in", "recover.remedies.rearm.rearm-reconcile.rearm-catch-up",
                "recover.remedies.fix.revise.remend-taken-in", "recover.remedies.fix.revise.rereconcile.recatch-up", "recover.remedies.release-reconcile.release-catch-up",
                "recover.take-in",
            ],
            passedOver);
        Assert.Empty(otherwise);

        // The file's own header, which init writes into a repository, says the same of its steps.
        var header = Prose.Words(string.Join(' ', Read("implementation.yml").Split('\n').TakeWhile(line => line.StartsWith('#')).Select(line => line.TrimStart('#'))));
        Assert.Contains(
            "A reasoning step asks ('onFailure: pause'); the graph of the codebase, the CI read, the baseline and the catch-ups pass a failure over ('onFailure: continue'); "
                + "every other step says 'onFailure: recover', which gives a failure no handler takes to 'recover'",
            header,
            StringComparison.Ordinal);

        // A limit of a reasoning step is answered a counted number of times and then asked, never failed into a recovery.
        foreach (var limit in new[] { "turnLimit", "truncated", "contextLimit" })
        {
            Assert.Null(definition.Answers[limit].Then);
        }

        // A full context is compacted as long as the work moves, and asked once it does not: by no count.
        Assert.Equal(new FlowAnswer("compact", null, null) { While = "progress" }, definition.Answers["contextLimit"]);

        // Every agent the flow runs says on itself how it is tried again before it asks: each reasoning step, the
        // advisor and the reporter, three times on each model, waiting 30 seconds and twice as long each time.
        Assert.Empty(untried);
        Assert.Equal((3, 30), (definition.Advisor!.Retries, definition.Advisor.BackoffSeconds));
        Assert.Equal((3, 30), (definition.Reporter!.Retries, definition.Reporter.BackoffSeconds));
        Assert.Equal((3, 30), (definition.MaxRetries, definition.BackoffSeconds));

        Assert.Equal(
            ["shard-ways.ways.no-way", "shard-ways.ways.items.item-blocked", "blocked", "small.make.item-blocked", "planning.approval", "rounds.items.item-blocked", "rounds.unsettled", "recover.small-mends.item-blocked", "recover.direction", "recover.remedies.item-blocked"],
            asking);

        // Every reasoning step - the recovery's among them - sends what it met that was there before the run to the one
        // triage step, which is raised by such an issue, never scheduled, and gives one it decides to fix to the recovery.
        // It reproduces the issue on the commit the run began on, which its tree is, and only reads.
        Assert.Empty(untriaged);
        var plans = Assert.Single(definition.Steps, step => step.Raised == WorkflowStep.RaisedByPlan);
        Assert.Equal(("fix-plan", "reason", "planner", "HEAD", "triage-pre-existing-issue"), (plans.Name, plans.Type, plans.Agent, plans.Commit, plans.OnPreExisting));
        var triage = Assert.Single(definition.Steps, step => step.Raised == WorkflowStep.RaisedByPreExisting);
        Assert.Equal(
            ("triage-pre-existing-issue", "reason", WorkflowStep.RaisedByPreExisting, WorkflowStep.Recover, (string?)null, "{orient.startCommit}", (string?)null, (string?)null),
            (triage.Name, triage.Type, triage.Raised, triage.OnAddress, triage.OnPreExisting, triage.Commit, triage.Access, triage.In));

        return;

        void Walk(IReadOnlyList<WorkflowStep> steps, string? parent, string? inherited, bool recovering, string? failTo)
        {
            foreach (var step in steps)
            {
                var path = parent is null ? step.Name : $"{parent}.{step.Name}";

                // The pipeline's steps read their failure policy from its failTo input, filled by each use: 'pause' where
                // the recovery uses it, 'recover' everywhere else.
                var written = step.OnFailure == "{input.failTo}" ? failTo : step.OnFailure;
                var effective = written ?? inherited;
                var expected = step.Type == "reason" ? "pause" : recovering ? "pause" : WorkflowStep.Recover;

                if (step.OnFailure == "continue")
                {
                    passedOver.Add(path);
                }
                else if (!step.IsGroup && effective != expected && !(recovering && step.Type != "reason" && effective is null or "pause"))
                {
                    otherwise.Add($"{path}: {effective ?? "nothing"}");
                }

                if (step.Type == "reason" && (step.Retries, step.BackoffSeconds) != (3, 30))
                {
                    untried.Add(path);
                }

                if (step.Type == "reason" && step.Raised is null && step.OnPreExisting != "triage-pre-existing-issue")
                {
                    untriaged.Add(path);
                }

                if (step.Type == "pause" && !step.Answers.ContainsKey("pause"))
                {
                    asking.Add(path);
                }

                Walk(step.Steps, path, effective, recovering, step.With.TryGetValue("failTo", out var filled) ? filled : failTo);
            }
        }
    }

    /// <summary>
    /// What the shipped flow builds is what a plan check read, after the last word on it, and a later round is audited
    /// before it is built. The rounds' items wait for the item audit as well as for the check, so the audit reads the
    /// tree they are built on and the self-audit after the build reads what it found; the round is judged by that
    /// self-audit, so the item audit's go - said before the build that may settle it - is no term of the rounds' until.
    /// The recovery checks the diagnosis's items once the person's answer, where one was given, made its last word
    /// (redirect) - the diagnostician told what the check finds within its own step, as it answers, so no step after the
    /// check sends its problems back again - and builds the items that check read, never the diagnosis's own list.
    /// </summary>
    [Fact]
    public void WhatTheShippedFlowBuilds_IsWhatAPlanCheckRead_AfterTheLastWordOnIt()
    {
        var definition = WorkflowTemplates.ShippedDefinition();
        var recover = definition.Recover!.Steps;

        Assert.Equal(["item-problems", "item-audit"], StepAt(definition.Steps, "rounds", "items").DependsOn);
        Assert.Equal("item-check.items", StepAt(definition.Steps, "rounds", "items").ForEach);
        Assert.Equal(
            "empty(self-audit.items) && (gate.passed ?? true) && (mutations.passed ?? true) && empty(round-checks.findings)",
            StepAt(definition.Steps, "rounds").Repeat!.Until);

        // A later round builds what the audit's conversation said last: its own items, or those a person's answer led to.
        Assert.Equal("previous.self-audit.latest.items ?? planning.plan.latest.items", StepAt(definition.Steps, "rounds", "item-check").Items);
        Assert.Equal("self-audit", StepAt(definition.Steps, "rounds", "way-on").Resume);
        Assert.Equal((true, "continue, again"), (StepAt(definition.Steps, "rounds", "unsettled").Person, string.Join(", ", StepAt(definition.Steps, "rounds", "unsettled").AnotherRound)));
        Assert.Equal(["accept"], StepAt(definition.Steps, "rounds", "unsettled").EndsTheLoop);

        Assert.Equal(["direction"], StepAt(recover, "redirect").DependsOn);
        Assert.Equal("(direction.answer ?? '') == 'continue'", StepAt(recover, "redirect").When);
        Assert.Equal(["redirect"], StepAt(recover, "remedy-check").DependsOn);
        Assert.Equal("diagnose.latest.items", StepAt(recover, "remedy-check").Items);
        Assert.Equal(["remedy-check"], StepAt(recover, "remedies").DependsOn);
        Assert.Equal("remedy-check.items", StepAt(recover, "remedies").ForEach);
        Assert.Equal(["remedy-check"], [.. recover.Where(step => step.Type == "validate-plan").Select(step => step.Name)]);

        // The diagnostician is told the check's problems within its own step, for the check reads the newest answer of
        // the conversation the redirect goes on with - what it said first, or on the person's answer - and no other step
        // goes on with it to say them again.
        Assert.Equal(["diagnose", "redirect"], [.. recover.Where(step => step.Resume == "diagnose").Select(step => step.Name)]);
        Assert.DoesNotContain("prompts/remedy-revise.md", WorkflowTemplates.Files);
    }

    /// <summary>
    /// The help, the README and the architecture say how a pre-existing issue is reported, triaged, fixed at its root or
    /// listed, as the grammar has it.
    /// </summary>
    [Fact]
    public void TheHelpTheReadmeAndTheArchitecture_SayWhereAPreExistingIssueGoes()
    {
        var help = Prose.Words(DssHarness.Core.Help.HelpTopics.Render("workflows"));
        var readme = Prose.Document("README.md");
        var architecture = Prose.Document("docs", "architecture.md");

        Assert.Contains(
            $"That step says raised: {WorkflowStep.RaisedByPreExisting} - it is raised once per issue: a repeat of the same title at the same place raises nothing while a triage of it holds the issue, the run's records saying so, unless it stops the work of a step that triage will not run again, and one whose triage failed, or met again after its fix was done, is raised anew; and it is never scheduled, as the recovery is not - and "
                + "onAddress: recover. The red tests that the measurements an issue cites as its evidence showed, the engine runs on the run's base commit, twice (reported-reds.json), before any model is asked: none red there, and the issue ends unproven with nothing paid. Else the triage reproduces the issue on the run's base commit, gives the recovery one whose mend is small, or in a step's way, "
                + "to fix at its root (a step it was in the way of runs again from where it stopped, and nothing goes on past that step before: what depends on it waits, and the work item or loop it is of stays open, its agent with it - paused: it keeps its worktree and its conversation and holds no seat of maxOpenAgents, which the fix's agent takes first, till the issue is settled and its step runs on by itself; a handler stopped so runs again for the ending it answers, its then waiting for that, and the two count once against its maxVisits); has a person asked about any other worth a decision (olderIssue), one question an issue, in the triage's own words",
            help,
            StringComparison.Ordinal);
        Assert.Contains(
            "What stays open is listed, proven, with a title and a description, in the run's `pre-existing-issues.jsonl`, shown in the pull request's body and the handoff",
            readme,
            StringComparison.Ordinal);
        Assert.Contains(
            "The validator holds the wiring (V51): the triage is at the top level, waits for nothing, nothing waits for it and no handler sends the run to it",
            architecture,
            StringComparison.Ordinal);
    }

    /// <summary>
    /// The help, the README and the architecture say when the recovery takes an issue sent to fix - at once, beside any
    /// other fix at work, save one a step of a visit reported or one a visit at work fixes already, which waits through
    /// that visit's failure until it is answered, one defect one fix at a time - that a step two issues stop runs again
    /// once, and what an issue being fixed holds: its triage's paths and its remedies', which a work item that has not
    /// begun waits on, every other going on; and the orchestrators topic says such a wait among what a run waits for.
    /// </summary>
    [Fact]
    public void TheHelpTheReadmeAndTheArchitecture_SayWhenTheRecoveryTakesAnIssue_AndWhatItsFixHolds()
    {
        var help = Prose.Words(DssHarness.Core.Help.HelpTopics.Render("workflows"));
        var readme = Prose.Document("README.md");
        var architecture = Prose.Document("docs", "architecture.md");

        Assert.Contains(
            "An issue sent to fix is the recovery's at once, its visit beside any other at work - save one a step of a visit of the recovery reported and that stops no step of a visit at work, which waits for that visit to end, for the recovery never calls itself, and one a visit at work fixes already for another step it stopped, which waits for that visit, or for the one it joined to - so one defect has one fix at a time: a visit that ended failed is at work until what its failure does is answered; the next it is retried as, or one more a person gives the issue at its bound, waits where another fixes the issue already, with the text of its answer, and the fixes of one issue are taken in the order their triages ended, whatever asked for each; one a plan update ended, in a work item it brought to rest, is over, and the fix that waited for it is taken; a step two issues stop runs again once, after both are settled. "
                + "A fix that would mend another issue beside its own - one joined to it, or that repeats it - waits for a visit at work on that issue too, and takes its turn among the fixes of that issue by where its triage ended, whichever was asked for first. "
                + "A visit of the recovery stays open while an issue stops a step of it: that issue is fixed beside it, and the step then goes on in its agent, so nothing of the stopped work is folded, committed or pushed before, and the issue it fixes is not told as fixed. Where two fixes wait for each other so, the step that closes the circle fails, and its onFailure decides: under pause a person is asked, and goOn stands in the place of retry: the step runs again, told so, and waits no more for that fix, which is made after it - nor does a later visit of the step while that fix is still to come. "
                + "From the moment it is sent to fix until its visit ends, the issue holds the files its triage's where names - each a path from the repository's root, never a command - and, once a check of its visit has read the remedy items its diagnosis gives, the paths those items own: an instance of the work-item group that has not begun and owns one of them, or whose item names the issue's id in its needs - the fix it builds on - starts once that visit has ended, building on the tree the fix leaves,",
            help,
            StringComparison.Ordinal);
        Assert.Contains(
            "an instance waiting on another, on the resume, on room - a claim, the run to be quiet, a counter of its limits, not yet weighed by the admission walk - or on the fix of an issue that holds a file its work item owns or that the item needs,",
            Prose.Words(DssHarness.Core.Help.HelpTopics.Render("orchestrators")),
            StringComparison.Ordinal);
        Assert.Contains(
            "An issue sent to fix is the recovery's at once, its fix beside any other at work - save one that a step of the recovery itself reported and that stops no step of a fix at work, which waits for that visit to end, and one a fix at work already mends for another step, which waits for that fix, as one joined to that fix's issue does: one defect has one fix at a time, and a fix whose failure is put to a person is at work until it is answered; a retry, or one more visit given at the recovery's bound, waits the same way where another visit mends the issue already, and the fixes of one issue are taken in the order their triages ended, whatever asked for each - and a visit a plan update ended, in a work item it brought to rest, is over, so the fix that waited for it is taken; a step two issues stop runs again once, after both are settled. A fix that would mend another issue beside its own - one joined to it, or that repeats it - waits for a fix at work on that issue too, and takes its turn among the fixes of that issue by where its triage ended, whichever was asked for first. Where an issue stops a step of a fix, that fix stays open until the issue is settled, and the step then goes on in its agent: nothing of the stopped work is folded, committed or pushed before, and the issue it fixes is not told as fixed. Where two fixes wait for each other so, the step that closes the circle fails, and its `onFailure` decides - in the shipped workflow a person is asked. Their question offers `goOn` in the place of `retry`: the step runs again without waiting for that fix, which is made after its work, and its agent is told so. No later visit of the step waits for that fix while it is still to come, in whatever words its agent tells the issue, where the triage of it names the same fix.",
            readme,
            StringComparison.Ordinal);
        Assert.Contains(
            "a work item that has not begun and owns one of them, or names the issue under `needs` - the fix it builds on - starts once that fix is done, building on the tree it leaves, and `ask-orchestrator-status` says what it waits for; every other item goes on at once.",
            readme,
            StringComparison.Ordinal);
        Assert.Contains(
            "only one that a step of a visit reported and that stops no step of a visit at work waits, for that visit to end - the recovery never calls itself (V50) - and one a visit at work fixes already, for another step it stopped, waits for that visit,",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            "a waiting fix is taken in the pass that frees it - a step of every pass, read from the run's state and never from the event that ended a visit (`DrainPendingFixes`), held while the run pauses or stops - so it waits through a failure's question, is taken once that is answered: never two visits of one issue side by side.",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            $"the issue holds the files its triage's `where` names, each entry a path from the repository's root and never the command it may name instead (`{nameof(FlowIssueHold)}.{nameof(FlowIssueHold.IsPath)}`), and, once a check of its visit has read the remedy items its diagnosis gives, every path those items own - of each check that stands in the visit: ended done, and neither it nor a group around it in the visit left by a redirect that sent the visit back past it (`FlowInstance.LeftBy`, the check told as the redirect leaves it or its group) -: `{nameof(FlowIssueHold)}`, the one owner of what an issue holds and which of it a work item owns,",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            $"its record's `waitsOn` names the fix, `{FlowWaits.Fix("<title>", "<visit>", ["<paths>"])}` (`{nameof(FlowWaits)}.{nameof(FlowWaits.Fix)}`), `{FlowWaits.Fix("<title>", "<visit>", [], needed: true)["the fix of '<title>' (<visit>), ".Length..]}` where the item names it, and `ask-orchestrator-status` says it among what the run waits for.",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            $"its `needs`, read by `{nameof(FlowWorkItems)}.{nameof(FlowWorkItems.NeedsOf)}` alone and met by `{nameof(FlowIssueHold)}.{nameof(FlowIssueHold.NeededBy)}`, the issue's id (`{nameof(FlowIssueHold)}.{nameof(FlowIssueHold.Issue)}`) its triage's,",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            $"and `{nameof(PlanCheckRunner)}` refuses an item whose `needs` names another,",
            architecture,
            StringComparison.Ordinal);
    }

    /// <summary>
    /// The plan's schema and the planner, the help, the README and the architecture say how a list of a tree's own paths
    /// is read - a work item's owned and forbidden paths, what an issue being fixed holds, a step's writes, a fold's
    /// within: from the root, a path naming what is beneath it only where it names a directory, a pattern anchored there
    /// too - and the architecture names its one owner and every reader of it.
    /// </summary>
    [Fact]
    public void TheDocuments_SayAListOfATreesOwnPaths_IsReadFromItsRoot()
    {
        var item = JsonDocument.Parse(Read("schemas/plan.schema.json")).RootElement.GetProperty("$defs").GetProperty("workItem").GetProperty("properties");
        var workflows = Prose.Words(DssHarness.Core.Help.HelpTopics.Render("workflows"));
        var readme = Prose.Document("README.md");

        Assert.StartsWith(
            "The paths this item may write, each from the repository's root - a name with no slash is the root's own file, never one at any depth:",
            item.GetProperty("ownedPaths").GetProperty("description").GetString(),
            StringComparison.Ordinal);
        Assert.Contains("A path names what is beneath it only where it names a directory, so the root's Makefile and calc.c meet nothing but themselves.", item.GetProperty("ownedPaths").GetProperty("description").GetString(), StringComparison.Ordinal);
        Assert.StartsWith("Paths, written and read as ownedPaths are,", item.GetProperty("forbiddenPaths").GetProperty("description").GetString(), StringComparison.Ordinal);
        Assert.Contains("each from the repository's root: a name with no slash is the root's own file and no other,", Prose.Words(Read("agents/planner.md")), StringComparison.Ordinal);
        Assert.Contains(
            "none an item owns that it must not touch - each entry read from the repository's root, as the item's agent's writes and its fold's within read it: a path names that one path, and what is beneath it only where it names a directory, one the tree holds or one ending in a separator, and a pattern is anchored there too, ** for any depth, so two entries meet only where some path a tree can hold matches both",
            workflows,
            StringComparison.Ordinal);
        Assert.Contains(
            "What it holds and what an item owns are read from the repository's root, as the plan's check reads an item's paths: a root-level file the fix holds keeps only the item owning that file waiting.",
            workflows,
            StringComparison.Ordinal);
        Assert.Contains(
            "A step's writes are read from its worktree's root, as a work item's ownedPaths are ('help workflows'): a name with no separator is the root's own, and a path names what is beneath it only where it names a directory, one the run's start tree holds - the tree of the commit the run started from, which no fold changes - or one ending in a separator; a write refused beneath an entry that names a file says a directory to be made is written with a trailing separator, and one at a depth an entry of one name no longer reaches says '**/' reaches any depth; where the entry names a file because the start tree could not be read, the refusal says why.",
            Prose.Words(DssHarness.Core.Help.HelpTopics.Render("agent-clients")),
            StringComparison.Ordinal);
        Assert.Contains(
            "Both are read from the repository's root, as the plan's check reads every path a work item owns or must not touch, its agent's writes and its fold's within:",
            readme,
            StringComparison.Ordinal);
        Assert.Contains("Its entries are read from the worktree's root, as a work item's owned paths are:", readme, StringComparison.Ordinal);
        Assert.Contains(
            $"A list of a tree's own paths has one reading, `{nameof(GlobPattern)}.{nameof(GlobPattern.FromRoot)}`: a work item's `ownedPaths` and `forbiddenPaths` (`{nameof(PlanValidator)}`), "
                + $"the files an issue being fixed holds (`{nameof(FlowIssueHold)}`), a reason step's `writes` (`{nameof(DssHarness.Core.Agents.Policy.AgentPolicy)}`, in its worktree) "
                + $"and a fold's `within` (`{nameof(FoldWithin)}`, in the main tree)",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
        Assert.Contains(
            "That tree is asked by every reader alike for the whole run - the tree of the commit the run started from (`orient`'s `startCommit`), its directories listed once a session through git "
                + $"(`{nameof(TreeDirectories)}`, `{nameof(DssHarness.Core.Git.IGitClient)}.{nameof(DssHarness.Core.Git.IGitClient.ListDirectoriesAtCommitAsync)}`: every tree and every submodule's entry, never a link, which git keeps as a file) "
                + $"and handed to every step in the run's place (`{nameof(FlowRunPlace)}.{nameof(FlowRunPlace.Directories)}`) - never a working tree the run's own folds rewrite",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
        Assert.Contains(
            $"where it is whether two entries meet (the check's overlaps, the holds; `{nameof(TreeDirectories)}.{nameof(TreeDirectories.Meeting)}`) every path counts as a directory, the wide reading; "
                + $"where it is what a step may write or a fold carry (`{nameof(TreeDirectories)}.{nameof(TreeDirectories.Writing)}`), and what an item owns, none does, the narrow one. "
                + $"An entry whose meaning the reading changed - one name that once matched at any depth, a path that once named a directory still to be made - is told how to write what it meant at every refusal the reading causes, by its one owner (`{nameof(GlobPattern)}.{nameof(GlobPattern.WrittenFor)}`)",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// The workflows help, the README and the architecture say how issues of one root cause take one fix: the ids every
    /// step that looks the issues up reads, a triage looking up only those taken before its own, the join a triage answers - to one being
    /// triaged, being fixed or fixed - refused where it names an issue taken after its own; the joined issue going with the
    /// fix it joined, read by its visit, settled by its end and said fixed with it; one that joined while a visit was
    /// diagnosing, or to one fixed already, taking its own; and one whose joined fix ended without it triaged again.
    /// </summary>
    [Fact]
    public void TheHelpTheReadmeAndTheArchitecture_SayHowIssuesOfOneRootCauseTakeOneFix()
    {
        var help = Prose.Words(DssHarness.Core.Help.HelpTopics.Render("workflows"));
        var readme = Prose.Document("README.md");
        var architecture = Prose.Document("docs", "architecture.md");

        Assert.Contains(
            "The triage looks up those taken before its own, each marked where it may join it - being triaged, being fixed or fixed - and names by its id the one its issue repeats (duplicate, in duplicates) or whose root cause it shares (join, in joins) - only one taken before its own, or the step fails, so no two issues ever name each other, and of two raised together the later names the earlier.",
            help,
            StringComparison.Ordinal);
        Assert.Contains(
            "An issue joined to another, being triaged or being fixed, takes no visit of its own: it goes with that issue's fix - waiting for its triage, where it is still triaged - and a visit whose diagnosis began after the join reads every issue joined to it as source.joined, each with its id, its end settling all of them, run.preExisting saying each 'fixed with <id>' and a step one of them stopped running again. "
                + "One that joined while a visit of that fix was diagnosing takes a visit of its own once that visit has fixed it, and one joined to an issue fixed already takes one at once, each reading what that fix did as source.joinedTo; and where the issue it joined ends without a fix, it is triaged again on its own - as a duplicate is where the triage of the issue it repeats ends without a decision, its failure passed over, so neither is lost.",
            help,
            StringComparison.Ordinal);
        Assert.Contains(
            "Issues of one root cause take one fix: a triage that finds its issue's cause is that of an issue taken before it, being triaged, being fixed or fixed, answers `join` with that issue's id. Joined to one being triaged or being fixed, its issue takes no visit of its own:",
            readme,
            StringComparison.Ordinal);
        Assert.Contains(
            "The triage looks up those taken before its own, and names by its id the issue its own repeats or whose root cause it shares - never one taken after it, which is triaged after it and names it where it repeats it, so of two raised together the later names the earlier, and neither is lost.",
            readme,
            StringComparison.Ordinal);
        Assert.Contains(
            "One that joins while a visit of that fix is already diagnosing takes a visit of its own once that visit has fixed it, told what it fixed, and one that joins an issue fixed already takes one at once, told the same; and where the issue it joined ends without a fix, it is triaged again on its own - as a duplicate is where the triage of the issue it repeats ends without a decision, failed with its failure passed over, so neither is lost.",
            readme,
            StringComparison.Ordinal);
        Assert.Contains(
            "each `<id>: <what became of it> - <title> (<where>)`, the id a listed issue's `pe-<n>`, one owed the next round's `nx-<n>`, and every other's its triage instance's (`FlowCoordinator.Said`)",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            "An issue whose triage answers `join` takes no visit of its own: it goes with the fix of the issue it joined, read from the run's state alone (`FlowCoordinator.JoiningOf`,",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            "over the joins the run's records hold, in the order they ended: `Joins`, each triage ended done with the course `join` by its `endedIn`, kept in no list of its own, so a resume reads every join before it counts a visit of the recovery - whose key reads what each visit fixed - and no rebuild has an order to keep),",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            "A triage looks up only those it may name - each taken before its own (`TakenBefore`), the tally's whose triage was and those being triaged - each marked `[may join]` where its answer joining the line's own id is taken (`TakenIssues.MayJoin`, the door's one rule of the ids a triage names, `TakenIssues.Naming`: a triage instance's id, taken before its own, whose issue had not ended without a fix as it began - being triaged, being fixed or fixed; never a listed issue's `pe-<n>` or the next round's `nx-<n>`, which no triage holds) and `[fixed before yours was met]` where that issue's fix did not hold for its report, or `[worked around before yours was met]` where it was a workaround (`FixDidNotHold`), all read from the rules its answer is refused by,",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            "A duplicate is settled by what becomes of the issue it repeats - a step it stops runs again once that issue is settled, as a join's does - save where that issue's fix was done before the duplicate's issue was met: it did not hold, the triage's look marks it so, and an answer naming it a duplicate fails the step, for the issue is fixed again.",
            help,
            StringComparison.Ordinal);
        Assert.Contains(
            "the joined issue is triaged again on its own: `SettleNamedIssues` raises a triage of the same step for it, as its reporter's report raised the first, the records saying why,",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            "A duplicate is treated so too where the issue it repeats ends without a decision - its triage failed, its failure passed over, was skipped or never ran - for no issue is lost with the one it named: one owner, `NamedEnd`, says what a name of another's issue leads to and where that issue ended without what the name needs - a fix for a join (`NotFixedIn`), a decision for a duplicate (`UndecidedIn`),",
            architecture,
            StringComparison.Ordinal);
    }

    /// <summary>
    /// The planner's prompts, the plan audit's and the self-audit's leave an issue the recovery is fixing to the recovery: each says it looks
    /// the issues the run has taken up with <c>search_issues</c> and, right after it, reads the workflow's text <c>fixes</c>
    /// - the one file that says that no work item fixes an issue search_issues says is being fixed or rewrites its lines, and that an item needing its fix names it
    /// under <c>needs</c> and is held until that fix has ended - a plan that folded the fix into an item of its own would
    /// build the fix's lines beside the recovery's remedy. No other shipped file says it, so the promise of a wait is made
    /// once, where the engine keeps it (<see cref="FlowIssueHold.NeededBy"/>).
    /// </summary>
    [Fact]
    public void ThePlannersPromptsAndTheSelfAudit_LeaveAnIssueBeingFixedToTheRecovery()
    {
        const string Rule = "An issue search_issues says is being fixed is the recovery's: no work item fixes it or rewrites its lines. One it says is fixed, and closed when its fix's last steps end, is fixed: the run closes it itself, so it is no finding and nothing left to do. An item that needs its fix names the issue under needs, by its id as search_issues gives it, and the run holds the item until that fix has ended, so it builds on the tree the fix leaves; an item that owns a file the fix holds waits for it alike.";
        string[] told = ["prompts/plan-audit.md", "prompts/plan-update.md", "prompts/plan.md", "prompts/replan.md", "prompts/self-audit.md"];

        Assert.Equal("fixes.md", WorkflowTemplates.ShippedDefinition().Texts!["fixes"]);
        Assert.Equal<IEnumerable<string>>(
            ["fixes.md"],
            [.. WorkflowTemplates.Files.Where(file => Prose.Words(WorkflowTemplates.TextOf(file)!).Contains("is the recovery's: no work item fixes it", StringComparison.Ordinal))]);
        Assert.StartsWith(Rule, Prose.Words(WorkflowTemplates.TextOf("fixes.md")!), StringComparison.Ordinal);
        Assert.Equal<IEnumerable<string>>(
            told,
            [.. WorkflowTemplates.Files.Where(file => WorkflowTemplates.TextOf(file)!.Contains("{text.fixes}", StringComparison.Ordinal)).Order(StringComparer.Ordinal)]);

        foreach (var prompt in told)
        {
            var words = Prose.Words(WorkflowTemplates.TextOf(prompt)!);

            // The look the text names is the one the prompt sends its agent to, right before it, and the text is read once.
            Assert.Contains("is looked up with search_issues, each with its id, what became of it, its title and where. {text.fixes}", words, StringComparison.Ordinal);
            Assert.Equal(words.IndexOf("{text.fixes}", StringComparison.Ordinal), words.LastIndexOf("{text.fixes}", StringComparison.Ordinal));
        }

        // The member the text names is the work item's, and its description says what it holds, not the rule again.
        var needs = JsonNode.Parse(WorkflowTemplates.TextOf("schemas/plan.schema.json")!)!["$defs"]!["workItem"]!["properties"]!["needs"]!;

        Assert.Equal("array", needs["type"]!.GetValue<string>());
        Assert.DoesNotContain("waits", needs["description"]!.GetValue<string>(), StringComparison.Ordinal);
    }

    /// <summary>
    /// The recovery's reasoning prompts give the issues joined to the one a visit fixes, which its fix settles too - the
    /// diagnosis, its second word after a failure and the redirect on a person's answer, each reading
    /// <c>{source.joined}</c> once - and the diagnosis, beside it, what the fix an issue waited for
    /// did (<c>{source.joinedTo}</c>); the triage's prompt reads no list of its own and is given
    /// none: it looks up with <c>search_issues</c> the issues it may name, and is asked for the id it joins.
    /// </summary>
    [Fact]
    public void TheRecoverysPrompts_GiveTheIssuesJoinedToTheOneItFixes_AndTheTriagesAsksWhichItJoins()
    {
        string[] told = ["prompts/diagnose.md", "prompts/rediagnose.md", "prompts/redirect.md"];

        Assert.Equal<IEnumerable<string>>(
            told,
            [.. WorkflowTemplates.Files.Where(file => WorkflowTemplates.TextOf(file)!.Contains("{source.joined}", StringComparison.Ordinal)).Order(StringComparer.Ordinal)]);

        foreach (var prompt in told)
        {
            var text = WorkflowTemplates.TextOf(prompt)!;
            Assert.Equal(text.IndexOf("{source.joined}", StringComparison.Ordinal), text.LastIndexOf("{source.joined}", StringComparison.Ordinal));
        }

        var diagnose = Prose.Words(WorkflowTemplates.TextOf("prompts/diagnose.md")!);
        Assert.Contains("which this visit's fix settles too - each with its id, title, description, where and proof; empty where none is: {source.joined}", diagnose, StringComparison.Ordinal);
        Assert.Contains("Where its own triage joined it to another issue whose fix was already being diagnosed, or was done, that fix is done:", diagnose, StringComparison.Ordinal);
        Assert.Contains("start from the tree they left; empty otherwise: {source.joinedTo}", diagnose, StringComparison.Ordinal);
        Assert.Contains("that the proof no longer shows the issue. Each issue joined to it has a statement of its own there, by its id - its own proof no longer shows it -,", diagnose, StringComparison.Ordinal);

        // The fix a person said yes to is the one built: its solution, its size and their yes are the diagnosis's to read.
        Assert.Contains("The best solution its triage gave: {source.solution}", diagnose, StringComparison.Ordinal);
        Assert.Contains("Whether a person was shown that solution and said yes to it: {source.approved}", diagnose, StringComparison.Ordinal);
        Assert.Contains("Where a person said yes, that solution is what your items build, at that size. Only where the evidence shows that it cannot work,", diagnose, StringComparison.Ordinal);
        Assert.Contains("do not build another in its place: the course is person, and the summary says to them what they approved, what shows it does not hold,", diagnose, StringComparison.Ordinal);
        Assert.Contains("One a person said yes to stands, save where one a person chose since says otherwise:", Prose.Words(WorkflowTemplates.TextOf("prompts/rediagnose.md")!), StringComparison.Ordinal);

        var triage = Prose.Words(WorkflowTemplates.TextOf("prompts/pre-existing.md")!);
        Assert.DoesNotContain("{run.preExisting}", triage, StringComparison.Ordinal);
        Assert.Contains("The issues the run took before yours - those still being triaged among them - you look up with `search_issues`, each with its id, what became of it, its title and where, marked where yours may join it, and where its fix was done, or a workaround of it built, before yours was met; it finds none where the run took none.", triage, StringComparison.Ordinal);
        Assert.Contains("`duplicate` where the issues `search_issues` finds hold it,", triage, StringComparison.Ordinal);
        Assert.Contains("An issue taken after yours is not among them: it is triaged after yours, and names yours where it repeats it.", triage, StringComparison.Ordinal);
        Assert.Contains("is that of an issue taken before yours that is being triaged, being fixed or fixed, so that one fix settles both: its fix is that issue's, and the run fixes it there - or, where that fix is done already, gives yours a fix of its own, told what that one did.", triage, StringComparison.Ordinal);
        Assert.Contains("the id it duplicates, where it does; and the id it joins, where it does.", triage, StringComparison.Ordinal);
    }

    /// <summary>
    /// The README and the architecture say how a failure reaches the recovery and where the run goes after it, as the
    /// grammar has it: a step says onFailure: recover, the recovery says onSuccess and onFailure, and a reasoning step is
    /// never recovered.
    /// </summary>
    [Fact]
    public void TheReadmeAndTheArchitecture_SayHowAFailureReachesTheRecovery_AndWhereTheRunGoesAfter()
    {
        var readme = Prose.Document("README.md");
        var architecture = Prose.Document("docs", "architecture.md");

        Assert.Contains("A step gives a failure nothing handles to the workflow's `recover` by saying `onFailure: recover`, itself or through a group around it", readme, StringComparison.Ordinal);
        Assert.Contains($"`onSuccess` says - `{FlowRecover.FailedStep}`, the step that gave it its failure, which runs again from where it stopped", readme, StringComparison.Ordinal);
        Assert.Contains("A reasoning step is never recovered: a failed agent is tried again (`retries`, waiting `backoffSeconds`, twice as long each time)", readme, StringComparison.Ordinal);
        Assert.Contains($"`onSuccess` says - `{FlowRecover.FailedStep}`, the step that gave the recovery its failure, which runs again from where it stopped", architecture, StringComparison.Ordinal);
        Assert.Contains($"`onFailure` says once its steps' retries are spent: `{FlowRecover.PauseOnFailure}` or `{FlowRecover.StopOnFailure}` - never the recovery again", architecture, StringComparison.Ordinal);
        Assert.Contains("A reasoning step is never recovered, by its own word or a group's", architecture, StringComparison.Ordinal);
    }

    /// <summary>
    /// The shipped triage sends no issue to a next round, and no shipped file says one is owed there: a person is asked about
    /// such an issue (<c>ask</c>), and what the planner, its update and the self-audit were told of owed ones was told for
    /// nothing. Red where a prompt reads <c>run.nextRound</c>, or a schema takes <c>settles</c>.
    /// </summary>
    [Fact]
    public void NoShippedFile_OwesAnIssueToANextRound()
        => Assert.Equal([], WorkflowTemplates.Files.Where(file => WorkflowTemplates.TextOf(file) is { } text
            && (text.Contains("run.nextRound", StringComparison.Ordinal) || text.Contains("\"settles\"", StringComparison.Ordinal) || text.Contains("`settles`", StringComparison.Ordinal))));

    /// <summary>
    /// The run's end waits for what a person decides of each older issue: the step that makes the scribe takes them
    /// (<c>takesIssues</c>), and the deferrals, the handoff, the last push and the pull request all come after it. Red where
    /// one of them would be written while an issue is undecided.
    /// </summary>
    [Fact]
    public void TheShippedRunsEnd_WaitsForEachOlderIssueToBeDecided()
    {
        var steps = WorkflowTemplates.ShippedDefinition().Steps;
        var takes = Assert.Single(steps, step => step.TakesIssues is true);
        var after = new HashSet<string>(StringComparer.Ordinal) { takes.Name };

        foreach (var step in steps)
        {
            if (step.DependsOn.Any(after.Contains))
            {
                _ = after.Add(step.Name);
            }
        }

        Assert.Equal(("notes", "create-agent"), (takes.Name, takes.Type));
        Assert.Equal([], new[] { "deferrals", "handoff", "notes-fold", "final-commit", "final-push", "pr", "checks" }.Where(name => !after.Contains(name)));
    }

    /// <summary>
    /// The <c>texts</c> key's help names every text the shipped flow declares, each with its file, in the order of their
    /// names - read from the shipped definition itself, so a text added there is one help names and none it no longer
    /// declares is named - and <c>help workflows</c> says it so.
    /// </summary>
    [Fact]
    public void TheTextsKeysHelp_NamesEveryTextTheShippedFlowDeclares()
    {
        var texts = WorkflowTemplates.ShippedDefinition().Texts!;
        var meaning = Assert.Single(WorkflowKeys.File, key => key.Name == "texts").Meaning;
        const string Said = "the workflow's texts: each name a markdown file in this directory, read in a prompt as {text.<name>}; the shipped flow declares affected (affected.md), baseline (baseline.md), closure (closure.md), done (done.md), fixes (fixes.md), issuesBefore (issues-before.md), kind (kind.md), recommendations (recommendations.md) and testsKept (tests-kept.md) here";

        Assert.Equal(9, texts.Count);
        Assert.Equal([], texts.Where(text => !meaning.Contains($" {text.Key} ({text.Value})", StringComparison.Ordinal)));
        Assert.Equal<IEnumerable<(string, string)>>([.. texts.OrderBy(text => text.Key, StringComparer.Ordinal).Select(text => (text.Key, text.Value))], WorkflowTemplates.ShippedTexts);
        Assert.Equal(Said, meaning);
        Assert.Contains(Said, Prose.Words(DssHarness.Core.Help.HelpTopics.Render("workflows")), StringComparison.Ordinal);
    }

    /// <summary>
    /// The rule a definition of done is written by is said once, the workflow's text <c>done</c>: each statement holds
    /// whatever the run's other work - the items built beside it, the recovery's fixes - does to the same files, so it is
    /// never a count of lines, a line number, a whole output or a whole file or tree compared with the base, and a
    /// comparison of the work's own lines names the base commit, never a branch, which names nothing in a builder's
    /// repository. Every prompt that writes a definition of done reads it - the prompt and the resume prompt of each
    /// reasoning step whose answer's schema holds a <c>done</c> written by the rule a task gives, read from the schemas
    /// themselves through every <c>$ref</c>, so a continuation, which begins a new conversation that never saw the first
    /// prompt, is told the rule again - and so does the plan audit, which judges one; each gives the base commit; the
    /// plan's and a work item's <c>done</c> point to it; and no other shipped file says the rule, nor invites what it
    /// refuses.
    /// </summary>
    [Fact]
    public void TheRuleForADefinitionOfDone_IsSaidOnce_AndReadWhereOneIsWrittenOrJudged()
    {
        const string Refused = "never a count of lines, a line number, a whole output, a count over a whole file or the tree, or a comparison of a whole file or the whole tree with the base";
        const string NoBranch = "A statement that compares the work's own lines with the tree before the work names the run's base commit, never a branch: a builder works in a repository of its own that holds no branch, so `main` names nothing there.";
        var definition = WorkflowTemplates.ShippedDefinition();

        // A file of a used workflow is read under that workflow's place in the shipped set.
        string Shipped(WorkflowStep step, string file)
            => step.WorkflowOf is { } owner ? $"{owner[(WorkflowTemplates.ShippedWorkflowName.Length + 1)..]}/{file}" : file;

        var writers = NamedFiles.Steps(definition)
            .Where(entry => entry.Step.Type == "reason" && entry.Step.Outputs is { } outputs && WritesADefinitionOfDone(Shipped(entry.Step, outputs)))
            .SelectMany(entry => new[] { entry.Step.Prompt, entry.Step.ResumePrompt }.OfType<string>().Select(prompt => Shipped(entry.Step, prompt)))
            .Distinct(StringComparer.Ordinal)
            .ToList();

        // The plan audit judges the plan's definitions of done by the rule, and writes none.
        string[] readers = [.. writers.Append("prompts/plan-audit.md").Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];

        Assert.Equal(11, writers.Count);
        Assert.Equal("done.md", definition.Texts!["done"]);
        Assert.Contains(Refused, Prose.Words(Read("done.md")), StringComparison.Ordinal);
        Assert.Contains(NoBranch, Prose.Words(Read("done.md")), StringComparison.Ordinal);
        Assert.Equal<IEnumerable<string>>(
            readers,
            [.. WorkflowTemplates.Files.Where(file => WorkflowTemplates.TextOf(file)!.Contains("{text.done}", StringComparison.Ordinal)).Order(StringComparer.Ordinal)]);

        foreach (var reader in readers)
        {
            var words = Prose.Words(Read(reader));

            // A workflow used as a step reads the run's orientation as it is handed it.
            var commit = reader.StartsWith("prompts/", StringComparison.Ordinal) ? "orient.startCommit" : "input.orient.startCommit";

            Assert.Contains("## A definition of done {text.done}", words, StringComparison.Ordinal);
            Assert.Contains("the rule for a definition of done below", words, StringComparison.Ordinal);
            Assert.Contains($"the run's base commit being `{{{commit}}}`", words, StringComparison.Ordinal);
            Assert.Equal(words.IndexOf("{text.done}", StringComparison.Ordinal), words.LastIndexOf("{text.done}", StringComparison.Ordinal));
        }

        var plan = JsonNode.Parse(Read("schemas/plan.schema.json"))!;

        Assert.Contains("each by the rule for a definition of done your task gives", plan["properties"]!["done"]!["description"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.Contains("each statement written by the rule for a definition of done your task gives", plan["$defs"]!["workItem"]!["properties"]!["done"]!["description"]!.GetValue<string>(), StringComparison.Ordinal);

        // The rule's words are the text's alone, and what it refuses no prompt invites.
        foreach (var said in new[] { "a line number, a whole output", "so `main` names nothing there", "a count over a whole file or the tree - checked there first", "a statement that compares with the tree before the work naming" })
        {
            Assert.Equal(
                said is "a line number, a whole output" or "so `main` names nothing there" ? ["done.md"] : [],
                WorkflowTemplates.Files.Where(file => Prose.Words(WorkflowTemplates.TextOf(file)!).Contains(said, StringComparison.Ordinal)));
        }
    }

    /// <summary>
    /// The planner writes each axis of a universe whole, from a search of the tree for every cell of its kind - the
    /// targets' from every service that builds or checks the repository, the references and the optimised forms read as
    /// no axes, as the closure text says; the auditor names every cell an axis leaves out in one finding, and the replan
    /// closes the axis whole - so a plan converges, never held back round after round for the next cell of the same axis
    /// - and rewrites a statement of a definition of done that breaks its rule by the rule it reads.
    /// </summary>
    [Fact]
    public void ThePlannerAndItsAuditor_CloseAnAxisWhole_AndTheReplanRewritesADefinitionOfDoneByItsRule()
    {
        var plan = Prose.Words(Read("prompts/plan.md"));

        Assert.Contains(
            "The references and the optimised forms it names are no axes: the universe answers neither, for every cell is measured on each of them. An axis the decision ranges over gives its values whole, from a search of the tree for every cell of its kind - for the targets, every file of every service that builds, tests, lints or checks the repository, never only the CI it names first - recorded as a class's searches are,",
            plan,
            StringComparison.Ordinal);
        Assert.Contains("the references and the optimised forms below are no axes", Prose.Words(Read("closure.md")), StringComparison.Ordinal);
        Assert.DoesNotContain("the legs and the references", plan, StringComparison.Ordinal);
        Assert.Contains(
            "Where it names a statement of a definition of done that breaks the rule for a definition of done below - one the run's other work would change, or one the base commit already fails for what the work does not touch - write it again by that rule, held to what the work makes true; and write every statement you add or change by it, the run's base commit being `{orient.startCommit}`.",
            Prose.Words(Read("prompts/replan.md")),
            StringComparison.Ordinal);
        Assert.Contains(
            "an axis\n    that leaves out a cell searched whole by you too, every cell of it the universe leaves out named in the one\n    finding,",
            Read("prompts/plan-audit.md").ReplaceLineEndings("\n"),
            StringComparison.Ordinal);
        Assert.Contains(
            "the axis was not searched whole: search the tree for every cell of that\naxis, as a class's searches are made, and hold every one you find, never only the one it named",
            Read("prompts/replan.md").ReplaceLineEndings("\n"),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// A class's universe answers every axis the repository's closure text lists by its structure, so an omission is the
    /// plan step's own to correct and never costs an audit or another planning iteration: the plan's schema holds a
    /// member for each, in the one shape of an axis - its values, where they are declared and why it does not apply, all
    /// three required - and the further axes beside them, and the gate every client's answer passes sends back, within
    /// the step, a universe that leaves an axis unanswered, an answer short of a member of the shape and a further axis
    /// with no name; a universe that answers each reads. Which way an answer goes - values, or why - is no shape's to
    /// choose: an answer of the shape that is neither way passes the gate, and the plan's check, held within the same step,
    /// sends it back (P-C7, <see cref="PlanValidatorTests"/>).
    /// </summary>
    [Fact]
    public void APlanWhoseUniverseLeavesAnAxisUnanswered_IsSentBackWithinThePlanStep()
    {
        var gate = new StructuredOutputGate(new AgentOutput("plan", Read("schemas/plan.schema.json")), new Masking());
        const string At = "$.output.items[0].classes[0].universe";

        Assert.Empty(gate.Problems(Envelopes.Of(PlanAnswer(Universes.Of(("formats", ["cs", "md"]), ("region", ["eu", "us"]))))));

        var unanswered = Universes.Of(("formats", ["cs", "md"]));
        unanswered.Remove("configurations");
        var shapeless = Universes.Of(("formats", ["cs", "md"]));
        shapeless["forms"] = new JsonObject { ["why"] = "the decision has one form" };
        var unnamed = Universes.Of(("formats", ["cs", "md"]));
        unnamed["further"] = new JsonArray(new JsonObject { ["name"] = "", ["answer"] = Universes.Applies("eu") });
        var neither = Universes.Of(("formats", ["cs", "md"]));
        neither["tiers"] = Universes.Answer([], string.Empty, string.Empty);

        Assert.Equal([$"{At}: 'configurations' is required and missing"], gate.Problems(Envelopes.Of(PlanAnswer(unanswered))));
        Assert.Equal(
            [$"{At}.forms: 'values' is required and missing", $"{At}.forms: 'declaredIn' is required and missing"],
            gate.Problems(Envelopes.Of(PlanAnswer(shapeless))));
        Assert.Equal([$"{At}.further[0].name: \"\" does not match its pattern"], gate.Problems(Envelopes.Of(PlanAnswer(unnamed))));
        Assert.Empty(gate.Problems(Envelopes.Of(PlanAnswer(neither))));
    }

    /// <summary>
    /// A class's universe holds no count of its cells: its size is what its axes that apply say, the counts of their values
    /// as factors - kinds 2 x tiers 3 - which nothing multiplies into a count, a second owner of what the axes say whose
    /// check would take work beyond what the plan writes. The plan's schema names no <c>cells</c>, so a universe that still
    /// writes one - an earlier release's answer - is sent back within the step as any member the schema does not name is,
    /// and the planner's prompt says the size by its factors and asks for no count. Red where the schema takes a count.
    /// </summary>
    [Fact]
    public void APlanWhoseUniverseCountsItsCells_IsSentBackWithinThePlanStep_ItsSizeSaidByItsAxes()
    {
        var gate = new StructuredOutputGate(new AgentOutput("plan", Read("schemas/plan.schema.json")), new Masking());
        var counted = Universes.Of(("kinds", ["weekly", "monthly"]), ("tiers", ["parse", "check", "emit"]));
        counted["cells"] = 6;

        Assert.Equal(["$.output.items[0].classes[0].universe.cells: is said by no property of the schema"], gate.Problems(Envelopes.Of(PlanAnswer(counted))));
        Assert.Contains(
            "Its cells are each value of an axis that applies with each value of every other; the universe counts none of them - its size is the counts of those axes' values, said as factors, kinds 2 x tiers 3.",
            Prose.Words(Read("prompts/plan.md")),
            StringComparison.Ordinal);
        Assert.DoesNotContain("counting the cells", Prose.Words(Read("prompts/plan.md")), StringComparison.Ordinal);
    }

    /// <summary>
    /// The universe is defined once: the items of a self-audit, of a diagnosis and of a way to split tests take the plan's
    /// work item whole, the class, its universe and the one shape of an axis among it, never a second definition; every axis - each of the eight the
    /// closure text lists, and each further one - is answered in that shape, so the schema holds no union but the scope's
    /// item, a person's disagreement and an evidence's call or words, none of an axis: a planner chooses no shape for an axis, and no API counts eight unions for every class. The axes it answers
    /// are the eight the closure text lists, and the closure text names each by its member, and no other.
    /// </summary>
    [Fact]
    public void TheUniverse_IsDefinedOnce_AndTheClosureTextNamesEachOfItsAxes()
    {
        var plan = JsonNode.Parse(Read("schemas/plan.schema.json"))!;

        foreach (var sharing in new[] { "schemas/self-audit.schema.json", "schemas/diagnosis.schema.json", "shard-tests/schemas/find.schema.json" })
        {
            var whole = JsonSchemaSubset.Whole(Read(sharing), beside => NamedFiles.RootOf(WorkflowTemplates.TextOf(NamedFiles.Beside(sharing, beside))));

            Assert.Empty(whole.Problems);

            foreach (var definition in new[] { "closureClass", "axis" })
            {
                Assert.True(JsonNode.DeepEquals(plan["$defs"]![definition], whole.Schema!["$defs"]![definition]), $"{sharing} holds the plan's {definition}");
            }
        }

        var universe = Universes.Schema();

        Assert.Equal(["values", "declaredIn", "why"], plan["$defs"]!["axis"]!["required"]!.AsArray().Select(member => member!.GetValue<string>()));
        Assert.Equal(Universes.Axis, universe["properties"]!["further"]!["items"]!["properties"]!["answer"]!["$ref"]!.GetValue<string>());
        Assert.Equal(3, Regex.Count(Read("schemas/plan.schema.json"), "\"anyOf\""));
        Assert.All(["closureClass", "axis"], definition => Assert.DoesNotContain("\"anyOf\"", plan["$defs"]![definition]!.ToJsonString(), StringComparison.Ordinal));
        Assert.DoesNotContain("\"anyOf\"", universe.ToJsonString(), StringComparison.Ordinal);
        Assert.Equal(["kinds", "targets", "configurations", "formats", "entryPoints", "tiers", "forms", "directions"], Universes.Shipped);

        var closure = Read("closure.md").ReplaceLineEndings("\n");
        var axes = closure[closure.IndexOf("## The axes", StringComparison.Ordinal)..closure.IndexOf("## The references", StringComparison.Ordinal)];

        Assert.Equal(Universes.Shipped, [.. Regex.Matches(axes, @"\(`([A-Za-z]+)`\)").Select(match => match.Groups[1].Value)]);
    }

    /// <summary>
    /// A further axis is one the closure text's heading "This repository" names, and no other heading: its references and
    /// its optimised forms are no axes - every cell is measured on each of them - so neither a planner nor an auditor makes
    /// one of them an axis, which no claim then names. The closure text and the plan's schema say so, the schema's universe
    /// and its further axes naming that heading; and the heading's placeholder names the axes by the members a universe
    /// answers them by, and nothing that is none.
    /// </summary>
    [Fact]
    public void AFurtherAxis_IsOneTheHeadingThisRepositoryNames_AndNeitherTheReferencesNorTheOptimisedForms()
    {
        var closure = Prose.Words(Read("closure.md"));
        var universe = Universes.Schema();

        Assert.Contains(
            "and answers each further axis the heading \"This repository\" names among its further axes, by the name it has there. No other heading names an axis: the references and the optimised forms below are no axes, for every cell is measured on each of them, and a universe never answers one.",
            closure,
            StringComparison.Ordinal);
        Assert.Contains("for each further axis it names under its heading \"This repository\"", universe["description"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.Contains(
            "Each further axis the repository's closure text names under its heading \"This repository\", answered as the axes above are. The references and the optimised forms the text names are no axes - every cell is measured on each of them - and are answered neither here nor above.",
            universe["properties"]!["further"]!["description"]!.GetValue<string>(),
            StringComparison.Ordinal);

        var placeholder = closure[closure.IndexOf("## This repository", StringComparison.Ordinal)..];

        Assert.Contains($"the values of its {string.Join(", ", Universes.Shipped.SkipLast(1))} and {Universes.Shipped[^1]}, with its references and its optimised forms named", placeholder, StringComparison.Ordinal);
        Assert.DoesNotContain("pipelines", placeholder, StringComparison.Ordinal);
    }

    /// <summary>
    /// The audits judge each answer of a universe - an axis said not to apply that the code shows the decision ranges
    /// over, an axis whose values leave out a cell - and never look for an axis left out, which the plan's schema holds:
    /// an audit that holds a plan back for an omission a machine sees costs a whole planning iteration.
    /// </summary>
    [Fact]
    public void TheAudits_JudgeEachAnswerOfAUniverse_NeverAnAxisLeftOut()
    {
        var planAudit = Prose.Words(Read("prompts/plan-audit.md"));
        var itemAudit = Prose.Words(Read("prompts/item-audit.md"));

        Assert.Contains(
            "its schema has it answer every axis the text lists, so what you judge is each answer: an axis said not to apply that the code shows the decision ranges over, with what shows it, and an axis that leaves out a cell",
            planAudit,
            StringComparison.Ordinal);
        Assert.Contains(
            "its schema has it answer every axis the text lists: an axis it says does not apply that the code shows the decision ranges over is a finding, with what shows it, and so is an axis whose values leave out a cell",
            itemAudit,
            StringComparison.Ordinal);

        foreach (var audit in new[] { planAudit, itemAudit, Prose.Words(Read("schemas/plan-audit.schema.json")) })
        {
            Assert.DoesNotContain("without a reason", audit, StringComparison.Ordinal);
        }
    }

    /// <summary>A plan as the planner answers it: one work item, deciding one class over <paramref name="universe"/>.</summary>
    private static JsonObject PlanAnswer(JsonObject universe)
        => new()
        {
            ["summary"] = "One item closes the rate.",
            ["done"] = "the rate is decided in one place",
            ["source"] = "made",
            ["departures"] = new JsonArray(),
            ["disagreement"] = null,
            ["items"] = new JsonArray(new JsonObject
            {
                ["name"] = "one",
                ["title"] = "The rate is decided in one place",
                ["instructions"] = "Decide the rate at its home.",
                ["done"] = "the rate is decided at its home",
                ["ownedPaths"] = new JsonArray("src/**"),
                ["forbiddenPaths"] = new JsonArray(),
                ["reuses"] = new JsonArray(new JsonObject { ["path"] = "src/Home.cs", ["what"] = "the rate's home" }),
                ["creates"] = new JsonArray(),
                ["replaces"] = new JsonArray(),
                ["tests"] = new JsonArray("HomeTests"),
                ["noTests"] = "",
                ["classes"] = new JsonArray(new JsonObject
                {
                    ["id"] = "C1",
                    ["invariant"] = "The rate is decided by the home for every format",
                    ["home"] = new JsonObject { ["path"] = "src/Home.cs", ["symbol"] = "Home", ["exists"] = true },
                    ["sites"] = new JsonArray(new JsonObject { ["path"] = "src/Home.cs", ["symbol"] = "Home", ["decides"] = "the rate", ["then"] = "home" }),
                    ["searches"] = new JsonArray(1),
                    ["universe"] = universe.DeepClone(),
                    ["action"] = "fix-at-home",
                }),
                ["noClass"] = "",
            }),
            ["scope"] = new JsonArray(),
            ["preExisting"] = new JsonArray(),
        };

    /// <summary>
    /// Whether the shipped schema <paramref name="schema"/> holds a <c>done</c> written by the rule for a definition of
    /// done its task gives - anywhere its answer reaches, a <c>$ref</c> followed into its own <c>$defs</c> or another of
    /// the shipped schemas, each place a reference leads to walked once, so references that lead round end.
    /// </summary>
    /// <param name="schema">The schema's path in the shipped set.</param>
    private static bool WritesADefinitionOfDone(string schema)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal) { $"{schema}#" };

        return Holds(schema, JsonNode.Parse(WorkflowTemplates.TextOf(schema)!));

        bool Holds(string file, JsonNode? node)
        {
            switch (node)
            {
                case JsonArray list:
                    return list.Any(item => Holds(file, item));
                case JsonObject held:
                    if (held["properties"]?["done"]?["description"] is JsonValue said
                        && said.GetValue<string>().Contains("by the rule for a definition of done your task gives", StringComparison.Ordinal))
                    {
                        return true;
                    }

                    if (held["$ref"] is JsonValue reference && reference.GetValue<string>() is var to)
                    {
                        var hash = to.IndexOf('#', StringComparison.Ordinal);
                        var target = hash == 0 ? file : $"{file[..(file.LastIndexOf('/') + 1)]}{(hash < 0 ? to : to[..hash])}";
                        var pointer = hash < 0 ? string.Empty : to[(hash + 1)..];

                        if (seen.Add($"{target}#{pointer}"))
                        {
                            JsonNode? at = JsonNode.Parse(WorkflowTemplates.TextOf(target)!);

                            foreach (var key in pointer.Split('/', StringSplitOptions.RemoveEmptyEntries))
                            {
                                at = at?[key];
                            }

                            if (Holds(target, at))
                            {
                                return true;
                            }
                        }
                    }

                    // A definition is reached through a reference, never by being declared.
                    return held.Where(member => member.Key != "$defs").Any(member => Holds(file, member.Value));
                default:
                    return false;
            }
        }
    }

    /// <summary>
    /// What the triage answers is given to the planner, each member of it: what it read among them, which the planner else looks for again. Red where the triage is asked for something its reader never sees.
    /// </summary>
    [Fact]
    public void WhatTheTriageAnswers_IsGivenToThePlanner_EachMemberOfIt()
    {
        // The approval is the flow's to read, the blockers and the stops come gathered with the prioritiser's, and the older issues are the engine's.
        string[] others = ["preapproval", "blockers", "stops", "preExisting"];
        var members = JsonNode.Parse(WorkflowTemplates.TextOf("schemas/triage.schema.json")!)!["properties"]!.AsObject().Select(member => member.Key).Except(others, StringComparer.Ordinal);
        var plan = WorkflowTemplates.TextOf("prompts/plan.md")!;

        Assert.Equal([], members.Where(member => !plan.Contains($"{{intake.triage.{member}}}", StringComparison.Ordinal)));
    }

    private static string Read(string below)
    {
        var assembly = typeof(WorkflowTemplates).Assembly;

        // The name's tail is spelt with the machine's separator; the match is made on the '/' form.
        var name = assembly.GetManifestResourceNames()
            .Single(resource => resource.Replace('\\', '/').Contains(".WorkflowTemplates/", StringComparison.Ordinal)
                && resource.Replace('\\', '/').EndsWith("/" + below, StringComparison.Ordinal));

        using var reader = new StreamReader(assembly.GetManifestResourceStream(name)!);

        return reader.ReadToEnd();
    }

    private static WorkflowStep StepAt(IReadOnlyList<WorkflowStep> steps, params string[] path)
    {
        var step = steps.Single(candidate => candidate.Name == path[0]);

        return path.Length == 1 ? step : StepAt(step.Steps, path[1..]);
    }

    private static int Count(IReadOnlyList<WorkflowStep> steps, string? type = null)
        => steps.Count(step => type is null || step.Type == type)
            + steps.Where(step => step.Steps.Count > 0).Sum(step => Count(step.Steps, type));

    /// <summary>The real file system, but one file by its name cannot be read, as one another process holds.</summary>
    private sealed class UnreadDefinition(IFileSystem inner, string name) : PassThroughFileSystem(inner)
    {
        public override Stream OpenRead(string path)
            => Path.GetFileName(path) == name ? throw new IOException("it is held.") : base.OpenRead(path);
    }
}
