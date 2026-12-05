using System.Globalization;
using System.Text;
using DssHarness.Core.Ci;
using DssHarness.Core.Anchors;
using DssHarness.Core.Agents.Runtime;
using DssHarness.Core.Codebase;
using DssHarness.Core.Build;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Hosts;
using DssHarness.Core.Legs;
using DssHarness.Core.Mutations;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Runners;
using DssHarness.Core.Runs;
using DssHarness.Core.Secrets;
using DssHarness.Core.SetUps;
using DssHarness.Core.Sync;
using DssHarness.Core.Testing.Shards;
using DssHarness.Core.Tools;
using DssHarness.Core.Worktrees;

namespace DssHarness.Core.Help;

public static partial class HelpTopics
{
    private static string RenderWorkflows()
    {
        var builder = new StringBuilder();

        builder.AppendLine("Workflows");
        builder.AppendLine();
        builder.AppendLine($"A workflow is a flow of typed steps that depend on one another by name, declared by");
        builder.AppendLine($"name under workflows in config.json and defined by a yml file of its own:");
        builder.AppendLine($"{HarnessLayout.WorkflowsDirectoryRelative}/<name>/<name>{HarnessLayout.WorkflowFileExtension}. This build checks a");
        builder.AppendLine($"workflow's definition, with '{ToolPackage.Command} validate-workflow <name>', and starts and drives a run");
        builder.AppendLine($"of one with '{ToolPackage.Command} {FlowService.RunCommand} <name>' (see 'help orchestrators'). The steps");
        builder.AppendLine($"served so far are {string.Join(", ", FlowStepRunners.Served)}, each below; a step of any other type");
        builder.AppendLine("fails, saying no runner serves its type.");
        builder.AppendLine();
        builder.AppendLine("The workflow's directory is the workflow's own - its agent files (agents/<name>.md),");
        builder.AppendLine("its prompts, its schemas, the bar it recommends by (recommendations.md), its texts");
        builder.AppendLine("(texts:, each name a markdown file a prompt reads as {text.<name>}) - and every path");
        builder.AppendLine("the yml names is relative to that directory and stays inside it, as an action's files");
        builder.AppendLine("are relative to its own directory (see 'help runners'). So two workflows never read");
        builder.AppendLine("each other's files, and a repository can hold as many as it has ways of working. This tool");
        builder.AppendLine($"ships two. {UnshardedLegs.Workflow} builds a way to run a leg's tests in shards, where nothing says how");
        builder.AppendLine("they are split ('help shards'), and does nothing else. The other, which the config init creates");
        builder.AppendLine("declares, is the implementation workflow, from a request to a pull request whose checks are");
        builder.AppendLine("green. It builds first - a build step, which fails red and");
        builder.AppendLine("is taken by the recovery and built again - and makes its codebase graph after that build, beside the");
        builder.AppendLine("CI read, passed over where it cannot be made. Where a test step of it has shards - none does until a");
        builder.AppendLine("repository adds them - and nothing says how to split what it tests (orient.unsharded), it then builds");
        builder.AppendLine("the way, before it reads its request, by the same steps as the other workflow: an agent finds it and");
        builder.AppendLine("writes the work items it needs, which the item pipeline builds - the CI job of those tests made a");
        builder.AppendLine("matrix among them - and its shard form is kept, in a commit of its own, only where every leg that");
        builder.AppendLine("would use it was shown to run in its shards what its whole command runs. Its pull request says so,");
        builder.AppendLine("and no later run builds it again. The way follows the graph, which its agents read, so the build");
        builder.AppendLine("before it holds none of its changes: each leg a later step runs is built again with them. A failure");
        builder.AppendLine("of its steps goes to the nearest recover - this workflow's, or the other's, which asks a person. Where");
        builder.AppendLine("the agent finds no way, or three of its forms were not shown to hold, a person is asked. Its baseline");
        builder.AppendLine("waits for the approved plan: before any");
        builder.AppendLine("item is built, it runs the tests the plan names that are there already (planning.check.existingTests)");
        builder.AppendLine("on the code as it is, and is told to each who judges a red test after it - a builder's repair, the");
        builder.AppendLine("recovery's diagnosis and the self-audit - to say where to look: a test red there too has a cause older");
        builder.AppendLine("than the items, and is never left red for it. Its red is no failure, and where it could not run it is passed over,");
        builder.AppendLine("and what it would say is unknown. Every reason step after the graph is served from");
        builder.AppendLine("the graph as the twenty-run measurement of 2026-11-11 set each type's value: the steps that work on");
        builder.AppendLine("code keep the tool - the implementer and the pre-existing-issue triage say nothing and are given it");
        builder.AppendLine("and their task's seeds by default, as the planner is, which the measurement left as it was, and the");
        builder.AppendLine("reviewers, the self-audit, the diagnosis and the steps that verify and fix say graphFrom: changes -");
        builder.AppendLine("the request triage, whose work is text the map does not light, asks none, the plan audit and the");
        builder.AppendLine("item audit, the plan audit's agent on a later round's items, say graph: tools - the tool, for a");
        builder.AppendLine("class's sites they search are what its sites answers, beside their own text search - the");
        builder.AppendLine("prioritiser and a review's scope are given the map alone, and the scribe's steps, which write the");
        builder.AppendLine("run's records, ask none of it; no step says graphPromptTokens, for a step with the tool is pushed no");
        builder.AppendLine("map and no pack and asks the tool for them where it needs them. Where");
        builder.AppendLine($"config.json declares {WorkflowTemplates.ShippedWorkflowName},");
        builder.AppendLine("init writes each of its files that is missing - the whole set where the repository has no");
        builder.AppendLine("definition of it yet, and where it has one only the shipped files that definition names,");
        builder.AppendLine("the workflows it uses among them - a shipped one taken out whole read from the copy init");
        builder.AppendLine("writes, so it comes back whole in one run - so a file taken out with its step stays out -");
        builder.AppendLine("and keeps each one that is there,");
        builder.AppendLine("whatever it holds, so an init that stopped part way is finished by the next - where a");
        builder.AppendLine("file is missing and the definition there does not read, or uses a workflow of the");
        builder.AppendLine("repository's that does not resolve, init refuses (12, naming each problem; 13 where it");
        builder.AppendLine("cannot be read), since which files it names cannot be told; nothing that exists is ever");
        builder.AppendLine("overwritten, and a config that does not declare it gets none of it; and so it does for");
        builder.AppendLine($"{UnshardedLegs.Workflow}, where config.json declares that. A file such a definition");
        builder.AppendLine("names that this tool ships elsewhere now - one of the item pipeline's, moved into its own");
        builder.AppendLine("folder - is not brought back, and init says so.");
        builder.AppendLine("The name is the folder's, the file's and the name: key's alike, one word, and a");
        builder.AppendLine("disagreement among the three is refused when the file is read.");
        builder.AppendLine();
        builder.AppendLine($"'{ToolPackage.Command} {WorkflowExportService.CommandName} <name> --to <dir>' copies a workflow - its yml, every");
        builder.AppendLine("file it names and each a schema of it takes definitions from, and no other - into");
        builder.AppendLine("<dir>/<name>/, a folder of its own that must not be");
        builder.AppendLine("there (13 where it is): a declared one once it holds (12 where it does not), byte for");
        builder.AppendLine($"byte, or, with --shipped, one this tool ships ({string.Join(" or ", WorkflowTemplates.ShippedWorkflows)}) as it ships it, to make a");
        builder.AppendLine("version of your own. A file that cannot be written takes back what was written before it, or");
        builder.AppendLine("says why it could not. A used workflow's files go where it sits under the folder, and a");
        builder.AppendLine("workflow that uses one outside its folder, or a remote one, is refused (13), nothing written,");
        builder.AppendLine("for the folder alone would name a workflow it has not got; --from vendors a remote one.");
        builder.AppendLine();
        builder.AppendLine("A workflow declares inputs - the values a run is started with, each with a kind, a");
        builder.AppendLine("default and the options it takes, two whose names differ by case alone refused on every");
        builder.AppendLine($"system, since a file system that folds case holds one {HarnessLayout.OrchestratorInputsDirectoryName}/<input>/ for both, and an");
        builder.AppendLine("input of the kind file naming a file inside the repository by its path from the root or an");
        builder.AppendLine($"absolute one inside it, committed or not, which the run copies into its own {HarnessLayout.OrchestratorInputsDirectoryName}/<input>/");
        builder.AppendLine("as it starts, decided as an agent's read of it is (one that names none, or that leads out");
        builder.AppendLine("of the repository, into a credential slot, a place the user keeps credentials in -");
        builder.AppendLine("agentPolicy.hiddenPlaces among them - or a Claude Code directory, by its own path or a link");
        builder.AppendLine($"on its way, or whose read agentPolicy.restrictions refuse, is refused, {HarnessExit.Refused}, no run");
        builder.AppendLine("started) and read through the file as it was opened, so a link");
        builder.AppendLine("put on its way since reaches nothing: every step of every session reads that copy for it");
        builder.AppendLine("- {input.<name>} the copy's path - whatever became of the file since, and every agent of");
        builder.AppendLine("the run reads it, wherever its own tree was cut from; params - its own knobs, defaulted in");
        builder.AppendLine("the file and read as param.<name>; and outputs - what the whole workflow produces, each");
        builder.AppendLine("from a step of the flow. Its steps are of the types below, or groups holding steps of their own: a");
        builder.AppendLine("group runs its steps once for each work item a forEach yields, again and again until a");
        builder.AppendLine("repeat's bound is met, or once as a block that gathers its members' findings. Every");
        builder.AppendLine("step's name is a lower-case word with dashes within, unique among its siblings; steps");
        builder.AppendLine($"nest at most {WorkflowFileParser.MaxDepth} deep. A step raised by another step's ending says on - by the outcome");
        builder.AppendLine("(failure, success or end, a failure by exit code) - and sends the run back with then;");
        builder.AppendLine("the schedule never starts it. What depends on a step that failed waits for each handler its");
        builder.AppendLine("failure raised to end - one that failed once its failure is decided, never while it asks,");
        builder.AppendLine("the recovery works on it or the run it stopped is still to resume - while what depends on a");
        builder.AppendLine("step that ended done starts beside the handlers its success raised. A handler made again, a");
        builder.AppendLine("group answered retry or one the recovery put right, is a new visit raised by the same ending,");
        builder.AppendLine("which waits on it; and a step run again as a new attempt raises its handlers anew, for that");
        builder.AppendLine("attempt's own ending. A fail answer at a handler's bound after a failure gives that ending up:");
        builder.AppendLine("the failure stands, and the ending waits on none of its handlers any more.");
        builder.AppendLine("A step gives a failure nothing handles to the workflow's");
        builder.AppendLine("recover by saying onFailure: recover, itself or through a group around it - never a");
        builder.AppendLine("reasoning step, whose agent is tried again (retries, waiting backoffSeconds, twice as long");
        builder.AppendLine("each time) and on each model of its fallback, and which asks where it still fails; where");
        builder.AppendLine("every account it could use is at its limit, or its provider's service fails past the");
        builder.AppendLine("client's own tries, the run pauses safely instead and resumes that very step. The recovery's steps,");
        builder.AppendLine("written once, read the step that failed as source and see every step of the flow, find");
        builder.AppendLine("what went wrong and put it right; then the run goes where its onSuccess says - failed-step,");
        builder.AppendLine("the step that gave it its failure, which runs again from where it stopped, once: the visit's");
        builder.AppendLine("own record says what it sent the run back to, whatever became of that since, and nothing is");
        builder.AppendLine("sent back into a work item a plan update is bringing to rest - and a failure");
        builder.AppendLine("of its own work, past its steps' retries, does what its onFailure says: pause or stop; the");
        builder.AppendLine("recovery never calls itself. A step that fails again goes to the recovery again by its own");
        builder.AppendLine("onFailure, until it");
        builder.AppendLine($"passes, a person is asked, or maxVisits is met (absent, {FlowRecover.MostVisits} visits of one step's");
        builder.AppendLine("failures, or of one issue's, each counted on its own); past it the run asks (recoveryBound),");
        builder.AppendLine("with the advisor's recommendation of a fix:");
        builder.AppendLine("more, one more recovery; direct, with the fix in words, for the next one; skip, where the");
        builder.AppendLine("step is skippable; or abort. A refresh or a rebase among the recovery's steps may say");
        builder.AppendLine("of: source, and nowhere else: never scheduled, it is raised for each step the run is sent");
        builder.AppendLine("back to, at the moment it is sent back - the failed step as the visit ends, or a reporter");
        builder.AppendLine("once its last stopping issue is settled, however late - and works on that step's agent,");
        builder.AppendLine("where it is open; the step runs again once it has ended, on what was put right in the main");
        builder.AppendLine("tree. It names no dependsOn and no when, and nothing depends on it.");
        builder.AppendLine();
        builder.AppendLine("A step may be a whole workflow of its own: it says use - a path to the workflow's yml in a");
        builder.AppendLine("folder of its own, relative to the calling workflow's directory, written with forward");
        builder.AppendLine("slashes and no part that starts or ends with a space, and held inside the workflows folder");
        builder.AppendLine("once links are followed, as the run's own workflow is -");
        builder.AppendLine("and the workflow it names is read as a definition of its own and runs inside the run, its");
        builder.AppendLine("steps the step's own, its files read in its own directory and its declared outputs the");
        builder.AppendLine("step's once it ends - one that reads nothing, from a step its item skipped, absent, and one");
        builder.AppendLine("that cannot be read failing the use. Its with fills the workflow's inputs, each value read");
        builder.AppendLine("as the input it fills declares: an expression for a value, a template for a text, a path of");
        builder.AppendLine("the used workflow's directory for a file, and a name for a step - what a step of the used");
        builder.AppendLine("workflow reads as {input.<name>} whole in its onFailure or a handler's then, filled in the");
        builder.AppendLine("scope that declares it, however deep the failing step; the file a step is asked with may be");
        builder.AppendLine("read the same way, one whole input of the kind file naming its prompt, so one pipeline is");
        builder.AppendLine("asked with a different prompt by each workflow that uses it. An input the use leaves to its");
        builder.AppendLine("default is read the same way, where the use sits; a step input it fills with no name is");
        builder.AppendLine("refused where it is read, and a policy filled with recover is held to what recover written");
        builder.AppendLine("out is - a reasoning step is never recovered, and a recovery never calls itself. A step of");
        builder.AppendLine("the used workflow may also say a when that reads one input of it alone: its own gate, held");
        builder.AppendLine("off where a use fills that input so - the way the shipped flow's item pipeline holds its");
        builder.AppendLine("redo and undo off where its recovery uses it; only where the use's with value, or the");
        builder.AppendLine("input's default, closes the gate as written is the step free of waiting for the agent it");
        builder.AppendLine("works in, and one the use opens is held to it as any step is. The with values are read once");
        builder.AppendLine("for each scope its steps run in - the block, each item of a forEach, each iteration of a");
        builder.AppendLine("repeat, each raising of a handler - and kept in the use's record, so a resume takes them");
        builder.AppendLine("back and never reads them again; every item's are read before any item opens, and one that");
        builder.AppendLine("cannot be read fails the use, saying which input and for which item, with nothing of it");
        builder.AppendLine("opened - a step of it that runs all the same, an always step, is refused where it reads an");
        builder.AppendLine("input. A failure policy that reads nothing, or fills with no policy, is said in the step's");
        builder.AppendLine("error and record, and the failure goes where the top level sends what nothing else decides;");
        builder.AppendLine("a handler whose then cannot be read ends failed saying why. The steps of a used workflow");
        builder.AppendLine("read only its inputs, its params and its own steps, never the calling run's - nor the");
        builder.AppendLine("caller's work item, its iteration before, or what raised a handler of the caller, and a");
        builder.AppendLine("pull request's base inside it reads no input - every fact of the caller they need comes");
        builder.AppendLine("through an input; a recovery's steps read those of the workflow that declares the recovery,");
        builder.AppendLine("and {text.<name>} is the used workflow's own where it declares the name, else the next one");
        builder.AppendLine("out's, else the run's. A failure inside it that is given to a recovery is taken by the");
        builder.AppendLine("nearest recovery declared around the failing step, however many uses out, before the run's;");
        builder.AppendLine("that recovery's onFailure is pause or stop, as the run's own is. Its budget, reporter,");
        builder.AppendLine("pushCheckpoints and recommendations are never applied, nor - unless the use says");
        builder.AppendLine("useParentLimits: false - its advisor, amend, answers, limits and codebaseGraph, nor its");
        builder.AppendLine("codebaseGraph where the run's own workflow declares one: the calling run's own hold, and");
        builder.AppendLine("validate-workflow says so beside the fingerprint of what it read. With");
        builder.AppendLine("useParentLimits: false the workflow's own settings govern its steps key by key: a key is");
        builder.AppendLine("governed by the nearest such use around a step that declares it, in a recovery as anywhere,");
        builder.AppendLine("and a key no such use declares stays the run's, for a use cannot widen a run's limits by");
        builder.AppendLine("declaring nothing. Its maxReasoningAgents, maxParallelProcesses - of which a test step with");
        builder.AppendLine("shards, as a shard-form step, takes one for each, of those free as it starts and at least");
        builder.AppendLine("one, and any other step that runs legs one - and maxOpenAgents gate its");
        builder.AppendLine("steps as pools of their own in the place of the run's, counted across every instance of the");
        builder.AppendLine("use; its maxInstances caps the instances its steps open, across every instance of the use");
        builder.AppendLine("and in the place of the run's own cap for them; its maxRetries and backoffSeconds are what");
        builder.AppendLine("its steps fall back to; its handoffSeconds bounds the handoff of its paused reasoning steps;");
        builder.AppendLine("its priority is what its steps' legs ask the machine's dispatch queue at, in the place of");
        builder.AppendLine("the run's; and its advisor recommends for its steps' questions in the place of the run's - its files");
        builder.AppendLine("read in its own directory, its prompt handed the inputs the use filled and the texts its");
        builder.AppendLine("steps see, its bar the workflow's own texts.recommendations where it declares one, and each");
        builder.AppendLine("recommendation credited to it. A question of its steps is answered nearest first: the");
        builder.AppendLine("step's own answers, the groups around it within the workflow, the workflow's own answers,");
        builder.AppendLine("and then the use step's own, the caller's groups and the run's. The run's one codebase");
        builder.AppendLine("graph has one shape - the run's own workflow's, else the one its governing uses declare - and");
        builder.AppendLine("every sync, serving and graphify step is made under it. Each key such a use applies is held");
        builder.AppendLine("to every rule the run's own key of that name is - its limits, its maxInstances, its");
        builder.AppendLine("advisor, its answers, its graph's shape - for a use cannot declare what a run could not, and");
        builder.AppendLine("two such uses that shape the graph differently are refused where the run's own workflow");
        builder.AppendLine("declares no shape, for a run has one graph. Its budget and its reporter are carried and not");
        builder.AppendLine("applied: the run's budget counts its steps' spend, and the run's reporter words the run as a");
        builder.AppendLine("whole. An amend is refused there, said at validation, for an amend is a run's own, and");
        builder.AppendLine("preapproved is a run's input alone, whatever the key says. A workflow file that uses itself,");
        builder.AppendLine($"directly or through others, is refused with the circle of the files that close it, and steps nest at most {WorkflowFileParser.MaxDepth}");
        builder.AppendLine("deep in all, a used workflow's own counted below the step that uses it; a run records each");
        builder.AppendLine("use's resolution, and a resume is refused where what the called workflow brings the run");
        builder.AppendLine("changed since it began - its steps and every part of it the run carries, compared with the");
        builder.AppendLine("rest of the run's definition, so a comment or line endings change nothing - as its own");
        builder.AppendLine("definition's would; the fingerprint the run records of it is no part of that, for another");
        builder.AppendLine("build makes its own of the same words.");
        builder.AppendLine();
        AppendWrapped(builder, RemoteWorkflowsHelp);
        builder.AppendLine();
        builder.AppendLine($"{ToolPackage.Command} {WorkflowExportService.CommandName} --from <use> --to <dir> vendors a remote workflow into the");
        builder.AppendLine("repository at its resolved commit - no workflow named beside it, nor --shipped: every file");
        builder.AppendLine("of its directory, byte for byte, and source.md, a note of where it came from and how the");
        builder.AppendLine("commit came about where that is worth a word, a directory holding a source.md of its own");
        builder.AppendLine("refused - so a team can review what is written and use it as ./. A workflow named beside");
        builder.AppendLine($"it, --shipped, or a --from that names no remote workflow is a usage error ({HarnessExit.UsageError}), and the");
        builder.AppendLine($"folder is looked at before anything is fetched, one that is there refused ({HarnessExit.Refused}) with");
        builder.AppendLine("nothing written anywhere; a refusal after the fetch says what it fetched is kept in the");
        builder.AppendLine("workflow cache.");
        builder.AppendLine();
        AppendWrapped(builder, WorkflowCacheHelp);
        builder.AppendLine();
        AppendWrapped(
            builder,
            $"A step that runs may bound each of its attempts with timeoutMinutes, from 1 to {WorkflowStep.MostTimeoutMinutes.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)}: the engine counts "
            + "it from each start of the step - an attempt, or its run after a question of its own was answered - and never while it "
            + "waits on a question. Past it the step is stopped as a stop stops one and ends incomplete "
            + $"({HarnessExit.Incomplete}), saying it passed its timeoutMinutes: a reasoning step goes to what handles its failure, any "
            + $"other runs again as an incomplete step does; one whose runner does not end within {PointOfNoReturn.SafePauseDrain.TotalSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture)} s "
            + "of that stop fails all the same, goes to what handles its failure and is not retried - a step of others or of source fails the target "
            + "whose turn it was and goes on with the next - and what it claimed stays held until that runner ends. A reasoning step's "
            + "handoff turn at a pause is bounded by handoffSeconds, not by this. A ci-wait's is always more than its waitMinutes (absent, "
            + $"{WorkflowStep.DefaultWaitMinutes}); a group and a pause step take none, running nothing of their own; a type whose step "
            + "has a limit of its own where it says none says so beside its name below.");
        builder.AppendLine();
        builder.AppendLine("An issue a reasoning step meets that was there before the run, it reports in its answer");
        builder.AppendLine($"(preExisting) and never fixes itself; onPreExisting names the step of the flow's top level");
        builder.AppendLine($"that triages each one. That step says raised: {WorkflowStep.RaisedByPreExisting} - it is raised once per issue: a");
        builder.AppendLine("repeat of the same title at the same place raises nothing while a triage of it holds the issue, the");
        builder.AppendLine("run's records saying so, unless it stops the work of a step that triage will not run again, and one");
        builder.AppendLine("whose triage failed, or met again after its fix was done, is raised anew; and it is never scheduled, as the");
        builder.AppendLine("recovery is not - and onAddress: recover: it reproduces the issue on the");
        builder.AppendLine("run's base commit, gives the recovery one that is in a step's way, related to the work or");
        builder.AppendLine("critical, to fix at its root (a step it was in the way of runs again from where it stopped);");
        builder.AppendLine("sends a defect in code the run's change does not touch, that blocks nothing, to the run's next");
        builder.AppendLine("round - sized, by its files, what must be built and what measured first, in next-round.json,");
        builder.AppendLine("which run.nextRound reads as the issues no work item has settled, and every check whose list the");
        builder.AppendLine("next round opens with holds that list to: the check that opens a round - a validate-plan the forEach");
        builder.AppendLine("beside it expands from, where that group runs in rounds, in an iteration of a repeat or as the group");
        builder.AppendLine("plan updates add a round to with no loop around it - and the plan's while that round is the first,");
        builder.AppendLine("or the plan update under way, raised by the check that opens it, joins it: each issue named in an");
        builder.AppendLine("item's settles, none left unsettled, the settling items listed and started first, built beside the");
        builder.AppendLine("rest, and the rounds going on while one is left - never holding the round the issue came from. Each");
        builder.AppendLine("holds the answer of the reason step whose items it reads to it within that step, so the planner and");
        builder.AppendLine("the self-audit settle an owed issue in their own conversation. Every check whose items a round opens");
        builder.AppendLine("with - that one, and each whose items read what that one's items read: the plan's, so the one a plan");
        builder.AppendLine("update sends the run back to - takes an item that settles one of those issues, and refuses one whose");
        builder.AppendLine("settles names an issue the run does not owe; any other check - a recovery's - refuses every settles.");
        builder.AppendLine("A forEach item that names an issue in settles settles it once it ends done with a commit of its own");
        builder.AppendLine("made, whatever the run takes plan updates by, and next-round.json says which item did; one that ends");
        builder.AppendLine("done with nothing committed - an item a person skipped - settles nothing, and the issue stays owed.");
        builder.AppendLine("It lists the rest, proven, with a title and a description, in the run's pre-existing-issues.json,");
        builder.AppendLine("shown in the pull request's body and the handoff. Where a workflow has such a step, every other");
        builder.AppendLine("reasoning step");
        builder.AppendLine("names it, so no issue is lost; and each is told, at the end of its prompt, every issue the run");
        builder.AppendLine("holds where it starts - each one's id, what became of it, its title and where it is - and reports");
        builder.AppendLine("one again only where it stops its own work. The triage is told those taken before its own, with");
        builder.AppendLine("the ids of those it may join - being triaged, being fixed or fixed - and names by its id the one");
        builder.AppendLine("its issue repeats (duplicate, in duplicates) or whose root cause it shares (join, in joins) - only");
        builder.AppendLine("one taken before its own, or the step fails, so no two issues ever name each other, and of two");
        builder.AppendLine("raised together the later names the earlier. A duplicate is settled by what becomes of the issue");
        builder.AppendLine("it repeats - a step it stops runs again once that issue is settled, as a join's does - save where");
        builder.AppendLine("that issue's fix was done before the duplicate's issue was met: it did not hold, the triage is");
        builder.AppendLine("told so, and an answer naming it a duplicate fails the step, for the issue is fixed again.");
        builder.AppendLine();
        builder.AppendLine("An issue sent to fix is the recovery's at once, its visit beside any other at work - save one a");
        builder.AppendLine("step of a visit of the recovery reported, which waits for that visit to end, for the recovery");
        builder.AppendLine("never calls itself, and one a visit at work fixes already for another step it stopped, which");
        builder.AppendLine("waits for that visit, or for the one it joined to - so one defect has one fix at a time: a visit");
        builder.AppendLine("that ended failed is at work until what its failure does is answered, and answered retry, the");
        builder.AppendLine("fix waits for its next visit; one a plan update ended, in a work item it brought to rest, is");
        builder.AppendLine("over, and the fix that waited for it is taken; a step two issues stop runs again once, after");
        builder.AppendLine("both are settled.");
        builder.AppendLine("From the moment it is sent to fix until its visit ends, the issue holds the files its triage's where");
        builder.AppendLine("names - each a path from the repository's root, never a command - and, once a check of its");
        builder.AppendLine("visit has read the remedy items its diagnosis gives, the paths those items own: an instance of");
        builder.AppendLine("the work-item group that has not begun and owns one of them, or whose item names the issue's id in");
        builder.AppendLine("its needs - the fix it builds on - starts once that visit has ended, building on the tree the fix");
        builder.AppendLine("leaves, its record naming the fix it waits for - the issue's title and its visit - and the files");
        builder.AppendLine("it holds, or that the item needs it; every other item goes on at once. An issue joined to one");
        builder.AppendLine("still being triaged holds no file yet, but an item that needs it waits for that triage, and then");
        builder.AppendLine("for the fix it goes with - or, where that triage ends without a fix and the joined issue is triaged");
        builder.AppendLine("again on its own, for that new triage, and then for the fix it sends or goes with, the item's needs");
        builder.AppendLine("followed from the id it names. What it holds and what an item owns are read from the repository's");
        builder.AppendLine("root, as the plan's check reads an item's paths: a root-level file the fix holds keeps only the");
        builder.AppendLine("item owning that file waiting. The plan's check refuses a needs that names no issue the recovery");
        builder.AppendLine("is fixing or fixed, nor one joined to an issue still being triaged; a recovery's check refuses");
        builder.AppendLine("every needs and every settles, saying why - its remedies are never held for a fix and settle no");
        builder.AppendLine("issue; and the planner's prompts and the self-audit read the rule once, the workflow's text fixes");
        builder.AppendLine("(fixes.md), beside the issues the run has taken.");
        builder.AppendLine("run.preExisting says");
        builder.AppendLine("each issue in the order it was taken - the order its triage ended, a resume's as before it -");
        builder.AppendLine("and an always step starts once no issue's triage or fix is at work beside it, one the always");
        builder.AppendLine("phase raised among them, so what it is told of the issues is true when it is told; one that");
        builder.AppendLine("waits on a person is said as it stands.");
        builder.AppendLine();
        builder.AppendLine("An issue joined to another, being triaged or being fixed, takes no visit of its own: it goes");
        builder.AppendLine("with that issue's fix - waiting for its triage, where it is still triaged - and a visit whose");
        builder.AppendLine("diagnosis began after the join reads every issue joined to it as source.joined, each with its");
        builder.AppendLine("id, its end settling all of them, run.preExisting saying each 'fixed with <id>' and a step one");
        builder.AppendLine("of them stopped running again. One that joined while a visit of that fix was diagnosing takes a");
        builder.AppendLine("visit of its own once that visit has fixed it, and one joined to an issue fixed already takes");
        builder.AppendLine("one at once, each reading what that fix did as source.joinedTo; and where the issue it joined");
        builder.AppendLine("ends without a fix, it is triaged again on its own - as a duplicate is where the triage of the");
        builder.AppendLine("issue it repeats ends without a decision, its failure passed over, so neither is lost. Each");
        builder.AppendLine("visit counts against the run's limits as every step does, and a visit's diagnosis goes on with");
        builder.AppendLine("the last one of what it puts right - the same failure, or the same issue whichever step met it,");
        builder.AppendLine("in whatever words a duplicate or a join of it gave, and however often after a fix that did not");
        builder.AppendLine("hold - apart from where its bound counts it. That thread is decided as the visit is made, from");
        builder.AppendLine("what had ended then, and kept in the visit's record: a resume goes on in the same one, whatever");
        builder.AppendLine("a duplicate or a join that ended since says of what an earlier visit fixed.");
        builder.AppendLine();
        builder.AppendLine("A reasoning step names its tier or its model and its effort: one level for every model it");
        builder.AppendLine("may run on, or a map giving each its own - all for the rest, a model's code for one, so a");
        builder.AppendLine("step can run one model at xhigh and another at max, where that is the highest it takes. Each");
        builder.AppendLine("model's level is checked against what that model takes when the definition is checked");
        builder.AppendLine("against the configuration's providers ('help agent-clients'), and validate-workflow says");
        builder.AppendLine("every step's models and levels under the line that says it holds, and each test step that");
        builder.AppendLine("asks for more shards than the maxParallelProcesses it counts against. A test step's filter names");
        builder.AppendLine("the tests it runs as units - a list, or an expression read where it starts - each given after");
        builder.AppendLine("the invocation's filterArg, all joined into one value by its filterJoin - by '|' for ctest,");
        builder.AppendLine("dotnet test, dart test and each other runner 'help config' names, and ':' for GoogleTest,");
        builder.AppendLine("where it declares none; a filter that");
        builder.AppendLine("reads no unit runs no test, and the step ends skipped, saying its noTests. Its filterWhen switches the filter: where it");
        builder.AppendLine("reads false every test of its legs runs, as the shipped gate does where the run's input");
        builder.AppendLine("finalTests is all. Its affected keeps the units it runs in the run's affected-tests.json");
        builder.AppendLine("under the key it fills, before the step runs: a later step under that key joins its units to");
        builder.AppendLine("them - a redo's and an undo's too, for an undo is still its work item's change - and one its");
        builder.AppendLine("when skips removes them. A work item's test step runs, beside its filter's units, each unit a");
        builder.AppendLine("check named for the item. run.affectedTests reads every unit kept, each once. The shipped verify steps take their");
        builder.AppendLine("filterFrom from the implementation workflow's input affectedFrom - changes, its default, named");
        builder.AppendLine("or both; a later round's items, a remedy's and a way to split tests' always both - and its");
        builder.AppendLine("gate says filterFrom items.");
        builder.AppendLine();
        AppendWrapped(
            builder,
            $"A test step's filterFrom says where its units come from - {string.Join(", ", WorkflowStep.FilterFromWords)}, or a "
            + "template that fills to one: named, the default, its filter; changes, what its work item's own changes affect, "
            + "found from the run's codebase graph and chosen by each leg's runner after its own build - with each unit no test the "
            + "graph knows is held by, for a doubt that names it - more tests and never "
            + "fewer; both, those and its filter's units together, named for the item; items, what the run's work items kept, "
            + "leg by leg. changes and both work in an agent some step of the flow writes the tree of, in a flow that graphs "
            + "the codebase, and changes gives no filter. Such a step asks before any of its legs runs, keeping the ask in its "
            + $"directory ({OrchestratorLayout.AffectedAskFileName}); it ends skipped, saying its noTests, without building or "
            + "listing, where its item's changes reach no test, leave none in doubt and no unit is named for it - a unit no "
            + "test the graph knows is held by is caught wherever a leg is listed anyway: an item step that runs, the gate, "
            + "and CI, and where every item's step was skipped the gate holds nothing and only CI catches it; and what each "
            + "leg chose is kept under "
            + $"its item in {OrchestratorLayout.AffectedTestsFileName}, never smaller - a unit once chosen stays, a leg once run "
            + "whole stays whole, and a leg the newest visit did not choose on owed again until a later one does - and a step "
            + "of no work item runs every test, saying why. The test service runs nothing of a leg given an ask that selects "
            + "nothing, wherever it is asked: a step, the test command, the proof of affected tests. items gives no filter and "
            + "no affected: each leg runs the units the items kept on it, found by their names in what its runner lists after "
            + "its build, and the units given every leg - those of a step's filter, those named for an item - listed as an item "
            + "step lists the units named for it, all of them given as a shard of them is and never as the runner's filter, "
            + "which reads a unit's name in another language; every test where an item ran it whole, kept no choice on it, or "
            + "owes it one for its newest changes - its line says which and why - and none where nothing was kept for it; a "
            + "unit kept that its runner lists no more ran nowhere, which its line says. run.affectedTests is names "
            + "alone, so a filter that reads it is refused in a flow with a step that may choose by changes. "
            + $"run.{WorkflowExpressions.LaterFilterFrom} is {WorkflowStep.FilterFromBoth} past the first iteration of the "
            + "nearest loop it is read in, and absent elsewhere, so a later round's work, given by a check of the round "
            + $"before, is given both by 'run.{WorkflowExpressions.LaterFilterFrom} ?? input.affectedFrom'.");
        builder.AppendLine();
        AppendWrapped(
            builder,
            "A test step of a work item proves each red leg before it answers, with no model and no key to turn it off: each "
            + "test its run reported red - or the leg itself, where its run named none, run again as that run ran it, its build "
            + "where it failed at its build - runs again in the same tree on the build its run made, then twice in a copy of that "
            + "tree with the item's own changes taken out ('help space'), built there, then on that build; a build is built "
            + "there once. Each red test gets one verdict - own, passed without them twice, or built without them; before, red "
            + "without them too, twice, or its build failed there with the same first error, its code in its file; changing, a "
            + "result that changes from run to run; untold, saying why it could not be told, as where nothing of the item's "
            + "changes is in the tree, or the copy's build fails with another first error - and an owner only where it is proved: "
            + "the item, where all that was taken out is known to be its own; or, for a test red before its changes, the one other "
            + "work item whose own record selected it, whose folded changes alone, taken out, made it pass twice, and whose "
            + "changes alone - every other work item's folded changes taken out, the item's own too - make it red. Where they do "
            + "not, the test needs another's changes as well: each other work item whose folded changes the tree may hold is "
            + "tried, and every item it needs is named with it; where two or more are needed, none is named alone, for it is red "
            + "only with their changes together. Each red entry's tests says each verdict, the step keeps the proof in its "
            + $"directory ({OrchestratorLayout.ProofFileName}, each run's ledger under {OrchestratorLayout.ProofDirectoryName}/), "
            + "and run.red says each after its leg. A leg whose every red test is before fails nothing, as failOn never holds "
            + "one: the step ends done, its output's passed false, its red said - unless its run may have failed beyond them, "
            + "as its entry's beyond says why ('help legs'), and then it fails as any red leg does. It costs one more run of what is red in the "
            + "tree, a build of the copy - incremental after the first - and two runs there, for each other item tried a view, a "
            + "build and two runs, and where items are needed one more of each for their changes alone, and for each other item "
            + "tried for a test they alone do not make red; the step holds its tree until it is done.");
        builder.AppendLine();
        AppendWrapped(
            builder,
            "A test step of no work item - the gate - proves its red legs too: each red test runs again in the same tree, and one "
            + "red again there is red, never before, so its leg fails as it would. It names every work item whose own record "
            + "selected it, with how the test came out in that item's own run - each item's test step keeps, under its item in "
            + "the run's affected tests, how each unit it ran came out, each red test with its verdict, the newest kept - and "
            + "says it is red only in the combined code where each of them passed it in its own run, or that no work item "
            + "selected it; a test no run's listing named the unit of says whose choices of its leg's units could not be matched "
            + "to it. Each of them whose folded changes the tree holds is tried as at an item's step, without them in the copy of "
            + "that tree ('help space'), and named only where it alone is needed and its changes alone - every other work "
            + "item's folded changes taken out - make the test red; where they do not, each other item it needs is found and "
            + "named with it, and where two or more are needed none is named, for the test is red only with their changes "
            + "together. Each red entry's tests says each, with selectedBy and combinedOnly. It costs one more run of what is "
            + "red, for each item tried a view, a build and two runs, and as at an item's step for the needed items' changes "
            + "alone.");
        builder.AppendLine();
        AppendWrapped(
            builder,
            "validate-workflow holds a definition to the config.json it is checked under too: a run step whose runner, or a runner "
            + "its run checks name, writes the tree (writesTree) names with in the create-agent step whose worktree it works in, since "
            + "the run reads its definition in the main tree and folds into it; a workflow with a test step whose shards nothing "
            + "says how to split ('help shards') has a shard-form step, which keeps a way once it is built - the problem names the "
            + "legs, and the step to add, as the shipped workflow has it; the agents a run makes, named "
            + $"'{OrchestrationRules.GeneratedAgentPrefix}' and a number that grows to the workflow's maxInstances, fit "
            + "worktrees.maxNameLength; and a commit step gives a value for every variable commit.template requires and none for one "
            + "it does not declare - or, where none is declared, a message and no variables.");
        builder.AppendLine();
        builder.AppendLine("The keys of the file and of every step are listed below, generated from the tables the");
        builder.AppendLine("reader itself reads, so what is listed is what is read.");
        builder.AppendLine();
        builder.AppendLine("The file's own keys:");
        builder.AppendLine();
        AppendKeys(builder, WorkflowKeys.File);
        builder.AppendLine();
        builder.AppendLine("What one declared input takes, and one declared param, and one declared output:");
        builder.AppendLine();
        AppendKeys(builder, WorkflowKeys.Input);
        AppendKeys(builder, WorkflowKeys.Param);
        AppendKeys(builder, WorkflowKeys.Output);
        builder.AppendLine();
        builder.AppendLine("What every step takes, group or typed step alike:");
        builder.AppendLine();
        AppendKeys(builder, WorkflowStepTypes.Common);
        builder.AppendLine();
        builder.AppendLine("What a group takes, beyond those:");
        builder.AppendLine();
        AppendKeys(builder, WorkflowStepTypes.Group);
        builder.AppendLine();
        builder.AppendLine($"What every step that runs takes, beyond the common keys - every typed step but {string.Join(" and ", WorkflowStepTypes.All.Where(type => type.Asks).Select(type => type.Type))},");
        builder.AppendLine("which only asks:");
        builder.AppendLine();
        AppendKeys(builder, WorkflowStepTypes.Running);
        builder.AppendLine();
        builder.AppendLine("The step types, and what each takes beyond those (a check's failOn says what a red");
        builder.AppendLine("verdict does to the step: red fails it, never records it; each type's default is in its");
        builder.AppendLine("list):");
        builder.AppendLine();

        foreach (var type in WorkflowStepTypes.All)
        {
            // orient takes nothing beyond the common keys: its line stands alone.
            var said = new[]
            {
                type.IsCheck ? $"a check; failOn {type.FailOnDefault} by default"
                    : type.ChecksAsOutput ? "a check, which answers in its output and never fails" : null,
                type.DefaultTimeoutMinutes is { } minutes ? $"timeoutMinutes {minutes.ToString(CultureInfo.InvariantCulture)} by default" : null,
            }.OfType<string>().ToList();

            builder.AppendLine($"  {type.Type}{(said.Count > 0 ? $" ({string.Join("; ", said)})" : string.Empty)}");
            builder.AppendLine();

            if (type.Keys.Count > 0)
            {
                AppendKeys(builder, type.Keys);
                builder.AppendLine();
            }
        }

        AppendWrapped(
            builder,
            "What the steps served so far do. orient reads the main checkout and the repository once, and answers: the branch "
            + "(failed, refused, where HEAD is detached), baseBranch - the pull-request step's base, filled from the run's inputs "
            + "and its name, else the default branch of the remote the run's branch goes to (the push step's remote, else the one "
            + "the branch tracks, else origin, else the only one), null where there is none - startCommit, the commit the run "
            + "started from; hasRemote; onForge, whether that remote's address names a repository on a forge - where a pull "
            + "request is opened and CI is read - and not a path on this machine, a file:// address or a path on an ssh server; "
            + "hasLegs and legCount, every declared leg; anchors, a citation root that names something once read, as "
            + "check-anchor-citations reads them; "
            + "ciConfigured, ci.legJobPattern, ci.buildStep and ci.testStep each set and a base branch on a forge to read CI on; hasMutations, "
            + "mutations.registry naming a file in the tree; tests, for each leg that tests, its name, the program, the filter's "
            + "option and the exclusions its test invocation applies on the leg's operating system (exclude, remoteExcludes; where "
            + "ctest is given -LE more than once, a test is left out only where it matches every one); "
            + "unsharded, each way to split tests ('help shards') that a test step of the run's workflow needs for its shards and "
            + "nothing gives, as {leg, legs, program, shards}: the first leg asked for that needs it, every leg that would use it, "
            + "what runs their tests and the most shards any step asks of them; "
            + "dirtyPaths, every path git status names; openAgents, each agent that counts against its run's open-agent limit, of every orchestrator of the "
            + "repository, as {run, agent}; and inFlight, who holds the main tree now, each as a held-now line says it. "
            + "graphify-codebase syncs the run's one codebase graph with the main checkout, reading only what changed, and answers "
            + "what it kept, read, reused and removed and what it could not read ('help codebase-graph'). "
            + "validate-plan checks the work items its items yields and answers ok, problems, the items and existingTests - the test units the items name that are there before any is built, every one but those an item lists in newTests - never a failure: at "
            + "least one item, and as many as the work needs - no count is refused, for a round runs its items in waves of the "
            + "run's maxOpenAgents; each with a name in lowercase letters, digits and single "
            + "hyphens, used once - and, where the list opens a round, no item the round builds but an owed one under the name "
            + "of a work item of an earlier round, for an update finds a work item by its name, and its tests are kept under it; a round added to a group "
            + "with no loop around it builds the owed work alone, its own items being those the round before built - "
            + "ownedPaths, forbiddenPaths and the lists reuses, creates and replaces - an item without them is of "
            + "the wrong shape; no path owned by two items, and none an item owns that it must not touch - each entry read from "
            + "the repository's root, as the item's agent's writes and its fold's within read it: a path names that one path, and "
            + "what is beneath it only where it names a directory, one the tree holds or one ending in a separator, and a pattern "
            + "is anchored there too, ** for any depth, so two entries meet only where some path a tree can hold matches both - "
            + "a path the tree does not hold meeting one beneath it, which is real only where it is a directory; the tree asked "
            + "is the run's start tree, the commit it started from, for the check, the holds, every step's writes and every "
            + "fold's within alike, whatever the run's folds make of the trees, and a path it cannot answer for counts as a "
            + "directory where two entries are weighed for meeting, as none where it is what an item may write; a class's home "
            + "or site refused beneath an entry that names a file says a directory to be made is written with a trailing "
            + "separator, and one at a depth an entry of one name no longer reaches says '**/' reaches any depth; an entry an item "
            + "owns with no trailing separator that names a directory the main tree holds and the start tree does not - one an "
            + "earlier round made - is refused, for its builder's every write beneath it would be, saying to write it ending in "
            + "one, while one it must not touch never is, for no write is refused by a forbidden path; a start tree "
            + "that cannot be read is warned of once a session, and each refusal its reading causes says why - two items' entries "
            + "named as meeting whatever the tree holds before any the wide reading alone makes meet; the path budget of the "
            + "worktree each would get, with the copies and workers its legs keep inside it and the deepest file it owns; every "
            + "path it reuses or replaces there in the main tree, something under one of the three, and a why and a search for "
            + "each thing it creates; and each item declaring the classes of the decisions it changes or saying in noClass why it "
            + "decides none, the classes held to what the tree and the item's own paths say of them: a class id used once in the "
            + "plan, each home and each site a path inside the tree as a path an item reuses is, the home among the item's own "
            + "paths and there in the tree where it exists, a site marked home exactly where it is the home by its path and "
            + "symbol, every other site - which changes, reading the home or deleted - the item's too - patching some of a "
            + "class's sites is never done - more than one site consolidated at the home, as one site that is not the home is, "
            + "each class searched by data its queries name again, its universe answering each axis in one of the two ways an axis "
            + "is answered - values with where they are declared and no why, or no value with why and nothing declared - and "
            + "counting the cells its axes that apply make - the "
            + "product of the counts of their values, 1 where none applies, the plan's schema holding in the step that answers it "
            + "that it answers every axis, in the one shape of an axis - and "
            + "one home belonging to one item, two classes of one item sharing one as they may; and each item naming the tests its change affects in "
            + "tests, one unit to an entry and none blank, or saying in noTests why it affects none - exactly one of the two - and naming in newTests, where it has any, those of its tests it has still to write, each among its tests. A step given the pieces of a plan update (a scope that yields a list not empty) checks them "
            + "with the items, each problem among the rest: each piece of one of the four kinds (added, changed, removed, told) "
            + "and its texts; an added or a changed piece's item an item of the list, a removed piece's of a work item's shape; "
            + "no two pieces naming one work item; a changed or a removed piece naming a work item the plan had before the "
            + "update, and an added one naming none a round of the run carries - one that does such an item again is changed; "
            + "and the items the update places checked with those of the round it joins, as one list - among themselves "
            + "where the run has no round - the rules that read the main tree as it now is (an owned entry naming one of its "
            + "directories, a path reused or replaced, a class's home and sites being there) holding every item still to be "
            + "built and passing over, in that list and in the plan's own, every item an opened round of the run holds that no "
            + "added or changed piece places and no owed piece does again, a step whose scope yields an empty list alike, for "
            + "each was checked when its round opened, against the tree of that moment, and what a fold has made of the tree "
            + "since is no breach of it - and every removed piece's item, whatever round holds it or none, for an item taken "
            + "back builds nothing; an item of a round that has not opened - of the list the check that opens it was opening it "
            + "with, where that check raised the update - is held to the tree as it is, and so is every item of a plan's first "
            + "check, before any round. The check that opens a round passes over the same: an owed removed piece's item, and "
            + "the own items of a round that carries the owed work alone, which the round before built; and it drops each item "
            + "an update took out of its list. Where the check that opens a round raised the update, the round it joins is the list "
            + "that check was opening it with, which no instance carries yet, and the update's check holds that list whether or "
            + "not the update answers a piece - the names an earlier round carries refused among its items as the check that "
            + "opens it refuses them, but those the updates owe or the pieces place - so the planner is told within its own "
            + "step what the round still wants: a changed or a removed piece may name any item of "
            + "it, a removed one taking it out of that list, and the planner is shown each among the run's work, not begun. One whose items yield no list, or whose scope yields neither a list nor nothing, "
            + "fails, as a definition that does not hold does. Where its items read the output of a reason step of its own "
            + "scope - by the step's name, through latest of the work that step goes on with, or through previous in the "
            + "iteration after - the same rules, with what it would be handed then, hold that step's answer as it is given, and "
            + "what they find goes back to the agent in its own conversation until it answers clean or gives again what it was "
            + "sent back with: a problem the planner can put right costs no planning iteration, and the check, run after it as "
            + "before, records and gates what is still wrong. "
            + "create-agent makes the agent the engine named for it - a<N>, one past the "
            + "highest the run's agent directories and step records hold, never given twice - for the model of the first reason "
            + "step that works in it, or the default tier's first model where none does, or, where there is none, that of the first "
            + "reason step of its workflow that names the same definition, both written to the step's record before "
            + "the agent is made. Run again, it reads the agent first: none, it is made; whole, it is done; made part way with its "
            + "worktree's commit recorded, its seeding is finished; made part way without it, it is deleted, and closed - its "
            + "removal begun - its removal is finished; that, or deleted, the name is spent and the step fails, its next attempt "
            + "named anew. reason works the step's agent: the one its in names or the work it goes on with (resume), or - where it "
            + "names neither - the engine's own read-only agent, made before the step runs and deleted once no step can go on with "
            + "its work, its tree removed and nothing folded: a tree of its own, made as every agent's is, which the start of every "
            + "step that works as it - each attempt of its first, and of each that goes on with its work - brings to the main "
            + "checkout's HEAD then, or to the commit the step's commit names - a template filled as the step starts, whose value "
            + "names a commit of the repository or fails the step with nothing changed, and a step that writes or works in an "
            + "agent's worktree is refused one - whatever it wrote there before discarded, so the step reads exactly what that "
            + "commit holds, starts in it, and may write it and its work directory, never folded, and is served the graph's view "
            + "of that tree; an answer that goes on with an "
            + "attempt finds the tree as the attempt left it, unless another step working as the agent brought it elsewhere while "
            + "the attempt waited, or nothing tells who it was last brought for: it is then brought there again as the attempt goes "
            + "on, and its agent told that what it wrote there is gone; no two steps work in one agent's tree at once, for a reason "
            + "step holds write on the tree of the agent it works in whatever its access, and an advice of the run's advisor holds "
            + "the tree it works in while it runs - of two that go on with one step's work, two visits of one that goes on with its "
            + "own among them, the second starts once the first has ended, or waits on a question with no advice on it still "
            + "running, for a step that waits holds nothing; the step's model resolved with its agent definition below its own and its order built "
            + "as entries of a model and one of its provider's keys, each entry's credential read from the slot "
            + "('help agent-clients'); its prompt file read and filled where the step starts, its writes given as an "
            + "expression read there too - the names it yielded narrowing what it may write as a written-out list does - "
            + "and each skill it names looked up again and "
            + "the folder handed over in the agent's work directory; the work it goes on with rendered as its continuation record, "
            + "and its going on by the client's kind - the stored conversation handed where the client goes on with one, a new "
            + "launch rendered where it does not; and its answer, held to the schema its outputs names - one the engine reads, "
            + "refused otherwise where the workflow is checked and again before any client is asked - the step's output. Where the "
            + "repository declares legs, a step whose agent runs (its capabilities hold run) is given the leg tools on every "
            + "client - a side-task's agent alike, over the main tree - among them the measure tool: one call takes a leg, its "
            + "variant - the build configuration the leg's own configuration declares - a test filter and the cell of a universe "
            + "being measured, runs those tests of that leg through the test service as a test step's legs are run, in the agent's worktree "
            + "where it has one - an agent that only reads measures its own tree, at the main checkout's HEAD or the commit its step "
            + "names - and in a local copy "
            + "of the main tree where it does not, under the agents' isolation and the step's "
            + "own record of what its legs start, and answers what they showed - passed where the leg passed, failed where its "
            + "build or its tests failed, and unmeasured with why for anything else: a leg refused by another run's lock, "
            + "skipped, stopped, a filter that matched no test, a leg not declared - the verdict as the ledger spells it, a failed "
            + "leg's red entry as a leg step hands it - the phase, the digest of what it printed with the lines it does not hold, "
            + "its log only where the agent may read it - and the same entry of a leg that neither passed nor failed, as unpassed - "
            + "with the run's directory and the call's own records (measures/<call id>/ "
            + "of the step's directory: the ledger, and what the call answered, which is what class-closure reads of what it "
            + "measured); the call is a tool call of the step's stored stream, its id what a closure record's measuredBy cites. "
            + "Beside it, build_leg builds the legs a call names through the build service as a build step builds them, and - "
            + "where the repository declares runners - run_runner runs one through the runner service as a run step runs it, "
            + "on the legs and with the values of its action's inputs the call gives, never a command of the agent's; a runner "
            + "that writes the tree runs in the agent's tree itself, and is refused where the agent writes no file, where its "
            + "step's writes narrow what it writes, and where it has no tree of its own. Each answers what a leg step of the same "
            + "work answers, with the run's own summary and the isolation it ran under, and keeps its records in builds/<call id>/ "
            + "or runner-runs/<call id>/ of the step's directory; each leg tool's call asks the machine's queue at the run's "
            + "priority - a side-task's at the least, for it belongs to no run, its legs holding the main tree's write lock once "
            + "each that works in it is admitted, for its work, never while it waits for its slot - runs nothing where "
            + "agentPolicy.isolation is "
            + "required and this machine has none, and refuses a call "
            + "holding a secret of the run. A failed "
            + "agent is tried again on its model - the step's retries, absent the workflow's maxRetries, waiting its backoffSeconds, "
            + "absent the workflow's, twice as long before each later try - and then on each model of its order; a run that ended "
            + "on a key the provider refused moves to the next key at once, with no wait, and the run's pause ends the wait "
            + "before a try and begins no launch after one ended, the step handed off with no handoff, saying so; what its agents "
            + "assumed without asking is kept, read as the step's own assumptions fact and named in the run's. Where the step may "
            + "ask (ask) its agent's questions pause it - askRounds times in one attempt, the answer or decide going on in the same "
            + "attempt as the agent's next message; a limit of its own (turns, budget, a truncated answer, a full context) asks, "
            + "more offered only where a stored conversation of the attempt can be handed, and compact for a full context goes on "
            + "from the engine's reduction of it, the attempt's bounds counting still; every account at a limit, and a provider's "
            + "service failing past the client's own tries, pause the run safely, and the resume runs that very step. What a "
            + "step spends is charged to the run's budget turn by turn as its agent works - every token of every kind, and its "
            + "cost at the configuration's prices for the model serving it - and each launch is held to what is left of the "
            + "run's dollars before its reserve where that is less than its agent's own maxBudgetUsd, or where it names none: a "
            + "launch that bound ended has reached the run's reserve, not the step's own budget, so the workflow's answers may "
            + "allow more and the step runs again given its handoff, or else the run pauses for its budget - and a launch whose "
            + "share was reckoned before more was granted runs again given its handoff, its share reckoned anew. A turn whose cost "
            + "could not be counted leaves the run's dollars known only as at least what was counted: status, the report, "
            + "flow.json and every --json say so, uncounted beside usd naming why; in a run budgeted in dollars such a turn "
            + "reaches the run's reserve for the grant that stands, so the run asks, and a grant of more lets it go on, each "
            + "launch held to what is left as far as the dollars were counted. A safe pause asks each reason step in "
            + "flight for its handoff in its own conversation, all at once, and waits for the agent's answer within the "
            + "workflow's handoffSeconds; an agent that has not answered by then is ended. Where an "
            + "agent gave no handoff of its own - a limit ended its run, a crash cut the attempt off, its handoff turn passed its "
            + "bound or failed - the engine writes one from the stored stream of the step, its first line saying why: the files the "
            + "attempt wrote, every command and leg tool call it ran and how each ended, its last messages word for word, and the steps before it "
            + "that left notes, named by step. A pause "
            + "step asks and asks only: the engine fills its question as a template is filled, the questions an upstream step "
            + "wrote (questions) shown under it - each in the shape of a question, one that recommends outside its own choices "
            + "shown as it is with a line under it saying so - and the step's answer answers them together. What the person "
            + "gave the run answers first, where they gave it: the first preAnswer whose when holds answers at once, as a "
            + "configured answer would, and an entry that quotes words holds only where they are not empty and stand in the "
            + "input they are said to be of, every run of white space compared as one space - reported words the input does "
            + "not hold answer nothing, the record says so, and the person is asked. Every question the engine raises is "
            + "recommended before a person is asked it, so every workflow a run is started of names an advisor - validate-workflow "
            + "and a run's start refuse one that names none, naming the block init writes as the fix, and its retired kinds is "
            + "refused, for every kind of question is recommended. The orchestrator's advisor is one reason step that only reads, run in "
            + "the place the asking step works in with its records and its own conversations under advice/<n>/ of the asking "
            + "step's own directory, numbered after those already there, its answer held to the engine's own schema - one of "
            + "the question's answers, with a text where that answer takes one - bounded by its own definition alone (maxTurns, "
            + "maxBudgetUsd, maxMinutes), never by the run's budget or its reserve, so a question raised once the run is past "
            + "its reserve is recommended as any other is, and retried as every agent; the question is open while the advice runs - an answer ends "
            + "the asking, the question saying so, and the step that asked starts again only once the advice's runner has "
            + "ended; a pause never ends it - it finishes as a machine step the pause leaves running does, the session waiting "
            + "for it, and its recommendation is kept, so a resume that comes back to a pause pays for it once - and a stop "
            + "ends it, one once the pause is complete among them, which starts no advice after it either, the question saying "
            + "the recommendation is sought at the resume, which seeks it, unless the advice it ended still returns its "
            + "recommendation, which the question keeps so the resume never pays for it again - the "
            + "recommendation written to the question with who gave it and where its records are, and none obtained said "
            + "so, a bar that could not be read among the reasons; what every advice spent, an ended one's among them, is "
            + "counted against the run's budget as it is taken, an advice that spends the run to its reserve pausing it at "
            + "once, and one taken while the run pauses already asking no second pause; and an advisor that obtains none - it failed past its retries among the "
            + "reasons - leaves the question saying why, and the person is asked all the same. A question raised while the run "
            + "is pausing says its recommendation is deferred, and once the pause is complete - whatever asked for it - every "
            + "open question still owing its recommendation is advised before the session ends. The budget's own question is "
            + "recommended too, raised once the budget's pause is complete and advised before the session ends: the advisor is asked of the "
            + "run as a whole - its records under steps/run/advice/<n>/, {question.step} reading run, {question.record} the "
            + "run's facts as ask-orchestrator-status gives them - held, as every advice is, to its own definition's bounds "
            + "alone, and what it spends is the run's own, kept in flow.json's "
            + "spent.advice and counted in the run's spend. Only an agent's own questions carry their recommendation within "
            + "them and are not advised - a step's own agent's, and a pause step's that shows an upstream step's questions - "
            + "nor is one the run's input or its configuration answers, which no person is asked. A person answers a question "
            + "recommended: an answer to one still owing its recommendation that no advisor seeks now - between sessions, or "
            + "while a pause defers it - is refused (13), nothing answered, and abort is taken; resume-orchestrator seeks it "
            + "first, and a pause once it is complete, unless a stop came after it. The run's report, ask-orchestrator-status and every refusal "
            + "of an answer name each open question's next step by one rule, over what the run's engine is doing: for one still owing its "
            + "recommendation, resume-orchestrator, which seeks it first, where no engine runs the run; its answer, taken now and ending the "
            + "asking, where a live engine's advisor seeks it or a live engine is starting, which seeks every recommendation the run owes; the "
            + "pause's advice, then its answer, where a live engine's pause defers it; and "
            + "resume-orchestrator once the engine has gone where it is stopping - abort taken now wherever one is owed - and answer-orchestrator "
            + "for every other. An answer handed over as a session starts, to a question owing the recommendation that start seeks, waits for "
            + "it and is taken once it is sought, ending the asking; only a start that seeks none for it, a stop or a pause asked as it began, refuses it - "
            + "answer-orchestrator's own answer so refused its refusal (13) with the run's why on every exit of the session, whatever the session "
            + "went on to do or met, the session's own end said after it and kept in --json's session (its summary and exitCode), and every other "
            + "said with what became of it - and a live engine's state says it is starting only while its start takes such an answer, a stop or a "
            + "pause asked of the start writing over the mark at once what the start stands on - the stop applied, or the pause asked, and the "
            + "questions the past session left sought deferred - which every write of the session says after it, until the start's own end is written. "
            + "build, test, run and check-mutations run their legs as the commands of those names do, in the worktree "
            + "of the agent their in names, else the main checkout: test with its filter, exclude and labels and run with its "
            + "inputs - a filter, an exclusion or a label that fills to nothing is not given - and check-mutations with its arms, "
            + "every arm the registry declares where it names none, or those its arms expression yielded - the item's own, "
            + "from the record its builder answered - and none where it yielded none, the step done and its swept saying so, "
            + "no leg asked; and pending. A sweep whose base names a commit - a template naming one, or 'item', the newest "
            + "commit the run's ledger gives the item the step is one of that a commit made - runs on a copy of that commit, "
            + "made and taken away under the main tree's lock by the one owner of such copies: a copy an earlier attempt left "
            + "at its path - a stop, a pause, a crash - is taken away before it is made again, one a stop cut off is taken away "
            + "all the same, and its copy says the copy's path and what could not be taken away (left); it holds no tree while "
            + "it sweeps, so other items folding into the main tree never move the bytes under it nor wait for it; an item "
            + "whose ledger holds no commit that was made, and a base that named nothing as the step started, are refused, "
            + "nothing swept; and 'item' is refused where the file is read in a step no forEach holds, a forEach that uses its "
            + $"file among them. {WorkflowStepTypes.ShardForm} runs tests as 'test {ShardSplit.ProveOption}' does, to keep a shard form "
            + "('help shards') that holds. Its leg, its shards and its form are expressions: the leg a way is for, a whole number "
            + $"from {ShardDealer.Fewest + 1} to {ShardDealer.Most}, and the form, with the keys config.json gives one, but its env as a list of "
            + "{name, value}. It writes the form, and nothing else, into the config.json of its agent's worktree, for that leg and "
            + "every other that would use it, builds and tests them all in as many shards as any of them is asked for, and then runs "
            + "each one's whole command. Where each was shown to run the same tests both ways, the form stays, for a fold to bring; "
            + "where one was not, or the step ended any other way, the file is put back as it was. What a leg came to decides the "
            + "step, as of the others. Where each that ran passed and one was not shown to hold, as on a machine whose "
            + $"{ToolPackage.Command} is an older one, it fails, refused ({HarnessExit.Refused}). So it does where the form is null, or the worktree has no config.json of its own; and where what its keys "
            + $"yield is no leg that runs tests, no such number, or a form that could not be used, it fails ({HarnessExit.ConfigInvalid}): "
            + "with nothing written or run. Where its form reads the output of a reason step of its own scope, as a plan check's items "
            + "may, what it would find wrong with the form goes back to that step's agent, in its own conversation. "
            + "Each answers passed, true where every leg passed; "
            + "exitCode, the command's; verdicts, each leg's own; red, the red legs alone - a leg that failed, with the phase that "
            + "did not pass, the ledger's line and, in tail, what it printed that its digest does not say, and of a sweep each arm that violated, survived or "
            + "was unattributed, with its arm and its line; runDirectory, null where the run made none; and isolation, what the "
            + "work of its legs ran under. Each red leg's entry also carries, in digest, what the phase that did not pass printed, "
            + "typed: the first error whole - its stack rendered to the frames inside the tree, its log's line range one read away - "
            + "the next distinct errors to four as one line each, every test failure of the four with its stack, and the rest "
            + "- what the four do not say - counted by code and by file, a count of none and an empty list left out; every line "
            + "reaching a model once and none out of its reach: where the digest holds an error or a failure and the phase's log "
            + "is one read away, it says the lines no parser held - the last "
            + $"{Results.ResultDigest.Bound}, the nearest the failure, with how many it left out - and the entry's tail holds none, "
            + "and otherwise - it holds neither, or no log of the phase is on this machine - the tail holds the phase's last lines "
            + "whole and the digest says those lines no parser held that the tail does not; and in log, the "
            + "log that phase wrote, whose lines the digest's ranges number as the file numbers them - the copy kept in the "
            + "step's directory in an agent's worktree, else the run's own, a leg's a host ran brought back by its run as the leg "
            + "ended - null only where a host's could not be brought back; the digest of a leg a host ran, made there, travels on "
            + "its line. A red leg whose tests ran in shards ('help shards') also carries, in shards, each of them that did not "
            + "pass: which it is (s2of4), its verdict, why, the units it was dealt and did not report (unreported), the tests "
            + "it reported and was not dealt (undealt), and its own log. Where each of them passed, and the whole command they were "
            + "held to ran other tests, it carries that instead, in whole: its verdict, why, each test the shards missed (missed) "
            + "and each they added (added), and its log. The "
            + "ledger's --json keeps the digest typed for a reader "
            + $"that asks, its bounds said - the first {Results.ResultDigest.Bound} diagnostics of each severity, the first "
            + $"{Results.ResultDigest.Bound} failures and the last {Results.ResultDigest.Bound} lines no parser held, the rest "
            + $"counted, a stack held to its first {Results.StackTrace.FirstKept} "
            + $"and last {Results.StackTrace.LastKept} frames with the cut counted - the text ledger says each red leg's first "
            + "error in a block below its table, and {run.red} says it on its line. Where the run keeps a codebase graph of the "
            + "tree the step's legs ran in, each red leg's digest is joined to it before the step's ledger is kept: each place "
            + "inside the tree carries the declaration the graph holds enclosing it - its kind, its qualified name, its handle - "
            + "the first error's as its symbol and each frame of a stack inside the tree with it in brackets after its line, where "
            + "its file holds what its leg built, as the graph is asked and once it has answered: a leg in a copy built the tree as "
            + "the copy was made of it, a leg in the tree itself the tree as it held it when the leg ended, and a place whose file "
            + "was written since - a fold landing while the legs worked - carries none; a "
            + "plain build, test or run command asks no graph, and its digest's symbols are null. What its legs build, test and run is what the "
            + "run's agents wrote, so the work of each "
            + "leg this machine runs - every phase it starts, a set-up's lines apart - runs inside the operating system's "
            + "isolation of the agents' work ('help agent-clients'); where this machine has none, agentPolicy.isolation "
            + $"required fails the step ({HarnessExit.ToolMissing}) with nothing run, and preferred runs its legs outside, each "
            + "leg's line saying so. A leg that works in a "
            + "copy - its own under .legs, or a host's - lets the step's hold on its tree go once its copy is made, or once it ends "
            + "without one, and a leg in the tree itself once it ends: the step's record then says copied - but a test step's, "
            + "which holds its tree until its attempt ends, for it proves who broke each red test on that tree. A run whose runner, or "
            + "a runner its run checks name, writes the tree holds write on it, and its legs work in the tree itself. A leg run "
            + "refused part way, cut off, or ended with a leg it placed left with no line ends the step with the run's own code; "
            + "one its legs ended - none could run, another run owns its records - is read by their verdicts. The step keeps the "
            + $"ledger in its directory ({OrchestratorLayout.StepLedgerFileName}) - written as its legs' run begins, naming the run "
            + "and its records, and again as each leg ends, so a crash while they work is read where their work stopped (a write of it "
            + "the file system refuses while they work is said once, and they work on: the write as their run ends is the one that "
            + "must succeed) - and, in an "
            + "agent's worktree, the log of each red "
            + "leg's phase that did not pass, and of each of its shards that did not, whole, as it is on this machine "
            + $"({OrchestratorLayout.StepLogsDirectoryName}/<leg>.<phase>{PhaseLogs.Extension}, "
            + "the phase named as its log is), each attempt's own.");
        builder.AppendLine();
        AppendWrapped(
            builder,
            "anchor-balance and anchor-citations run the checks of those names in the main checkout - the balance from its "
            + "base, the citations of its subject "
            + $"({string.Join(", ", AnchorCitationSubjects.Names)}; {AnchorCitationSubjects.Default} where it names none) - each held "
            + "to its rows or its paths where it names them: the anchors among those rows the change opened, closed and lost, a "
            + "problem at a line of one of them and every problem of a registry as a whole, or the citations in those files; a rows "
            + "or paths expression that reads nothing names nothing. Each answers passed and findings, each a line as the check "
            + "prints it. class-closure runs before every fold of an item, judging the work of the agent its in names: it "
            + "judges the classes the item's plan declares against the closing record its builder answered - every planned "
            + "site accounted for and the planned home kept or its move said (homeMoved), a deleted site no longer declaring "
            + "its symbol in the worktree (the graph's view of it, synced where the step starts, or its text), a site that "
            + "reads its home among the paths the agent changed (what its fold would write and what its earlier folds of the "
            + "run changed), every search a tool call of the item's stored streams that ran, whatever it found - a search that "
            + "found nothing was made all the same - and never one refused or whose input did not read, one of whose input's "
            + "texts holds its query, every neighbour measured by a measure call of the same streams - whichever client called it, whatever it "
            + "answered - whose own record "
            + $"({Agents.AgentMeasureSupport.RecordsDirectoryName}/<call id>/{Agents.AgentMeasureSupport.RecordFileName} of the "
            + "directory of the step whose stream holds it) can be read, names the neighbour's cell and answered its result, "
            + "failed for failed-fixed - the newest call of that measurement, the same leg, variant, filter and cell, to measure "
            + "anything answering passed: the call cited or a later one for passed, one whose record was written after the "
            + "failing call's for failed-fixed - or reasoned why not, every test of the pin declared, the arm one of the registry its "
            + "worktree holds and mutating "
            + "the home's own file or a reason the class has nothing to mutate, the universe holding every axis the planned "
            + "class's universe says applies and "
            + "the claim naming each, the arms the builder's answer lists for the item's own sweep (the step's arms) the arms "
            + "the record names and no other, an id one arm however its case is written - and each home's touches since its "
            + "base, the item's own commits left out, a record "
            + "without a home audit refused where the home was touched by other work; a class's paths - the plan's and the "
            + "record's, the paths changed, an arm's site and the touches - are read as the plan check reads them, either "
            + "separator, and compared as this machine compares paths; a fold it cannot weigh fails it with "
            + "the weighing's own code. Its problems are the record's (1, which close-class repairs) apart from a missing "
            + "home audit (2, which home-audit makes - a home touched by other work, or a class the item's ledger says a "
            + "review reopened a second time), and it answers passed, problems, hotspots - the homes touched hotspot "
            + "times or more - and touches. The record's problems reach the builder sooner: where the record reads the "
            + "output of a reason step of the check's own scope - the builder's, or one that goes on with its work, through "
            + "latest, close-class among them - the same rules hold that step's answer as it is given, over the agent's work "
            + "as it then stands, and what they find goes back to the agent in its own conversation until it answers clean "
            + "or gives again what it was sent back with, no close-class drawn for it; a missing home audit, and whatever "
            + "only a later step's work shows - its tests, a fold - stay the check's, run after it as before, the record and "
            + "the gate. route-findings routes the review's findings by the class of each, keeping "
            + "the item's ledger (closure-ledger.json in its agent's directory) of the rounds that reopened each class, a "
            + "round counted once by the routing that made it however often that routing runs: every introduced finding - a "
            + "defect the diff made - goes back in rework as itself, the reopened findings of one class go back as one "
            + "send-back naming the class (reopenedClass) and the rounds that reopened it (rounds), carrying them all and "
            + "graded by the worst of them, and a class reopened twice or more goes to homeAudit instead, for the next "
            + "action is the home audit; it answers rework, homeAudit and reopened, the rounds per class. A reopened "
            + "finding names a class of the item's - its classes' or its record's, exactly - and every finding is graded "
            + $"{string.Join(", ", FindingRoutes.Severities)}: each reviewer whose answer it routes is held to that at its own "
            + "answer and asked again where it does not hold, and an answer that still does not hold after its repairs fails "
            + $"the reviewer's step ({HarnessExit.CommandFailed}), as one its schema refuses does, nothing routed; findings that "
            + $"reach the route unheld fail it ({HarnessExit.ConfigInvalid}), nothing routed. ci-read reads the legs check-ci-legs reads, of its branch - the one checked out in the main checkout where "
            + "it names none - and its newest limit runs, answering passed, branch, matrixRan, legs and red, each leg as check-ci-legs --json "
            + "gives it. ci-wait waits for every check run and commit status the forge lists for its commit - the commit the run last "
            + $"pushed where it names none, refused ({HarnessExit.Refused}) where it pushed none - less those its ignore names - a job "
            + "by its own name, as its workflow names it, a status by its context - written out or with * for any run of characters, "
            + "reading them every pollSeconds "
            + $"({CiChecksRequest.DefaultPollSeconds}): a red one - one that concluded failure, a status of failure or error - ends it "
            + "at once, answered with its name, url and, of a job of a workflow run, the job, its workflow, the step that failed, "
            + "its leg as check-ci-legs classifies it, whether it overran its budget, and its whole log kept in the step's directory "
            + $"({OrchestratorLayout.StepLogsDirectoryName}/<job>.<id>{PhaseLogs.Extension}, the job's id telling two of one name apart) "
            + "given by reference in log, with how many lines it holds in lines and, in failing, the page of it where the job "
            + "failed - the one holding its last line GitHub marks an error (##[error]), else its last page - each line by its number, "
            + "both masked by the repository's runner secrets; in digest, what the check digested to, said for a model as a leg's "
            + "is: its annotations, read from the forge's check-runs API, each naming a file in its place, and its job's log, every "
            + "line numbered as the kept log numbers it and read by every form a CI log holds - each finding said once, a problem "
            + "matcher's line and its annotation one, a line the forge marked that no form read said among the lines no parser "
            + "held - every file a tool on the runner named placed against the job's workspace there, "
            + "<work>/<repository>/<repository>, read as the runner wrote it and named relative to it, a Go test's place - "
            + "printed relative to its package's directory, which no file of the job's tells - left as printed; every line "
            + "reaching a model once, as a leg's entry says them: where the digest holds an error or a failure, it says the lines "
            + "no parser held and failing holds none, and where it holds neither, failing is the page whole and the digest says "
            + "those lines no parser held that the page does not; and in unread why any of that could not be "
            + "read; every check ended green - success, neutral or skipped - on two reads running that found the same checks, at "
            + "its wait's end on the last alone, passes it; and no check within "
            + $"appearSeconds ({CiChecksRequest.DefaultAppearSeconds}) - or waitMinutes where that is shorter - checks still running at waitMinutes "
            + $"({CiChecksRequest.DefaultWaitMinutes}) or one ended neither green nor red asks (noChecks, checksPending, "
            + "checksUnsettled), never failing it; answered accept, it reads once more, waiting for nothing, and is done with the "
            + "checks as they are, its passed true only where they are green. A check that finds red is red: under failOn red - every check's default but "
            + "ci-read's, never - it fails with its check's code "
            + $"(an anchor finding {AnchorExit.Findings}, a red CI leg {CiExit.LegRed} and no matrix run {CiExit.MatrixDidNotRun}, a red "
            + $"check {CiExit.LegRed}), and under never it is done, its passed false. Every read of the forge is given the "
            + $"step's timeoutMinutes where it says one, else {ReportText.Limit(GhProcess.Limit)}, and never outlasts the step's attempt, "
            + $"which ends a read in flight with it: a ci-read's read past its limit ends the step incomplete ({HarnessExit.Incomplete}), "
            + "which runs it again; a ci-wait reads again where a read failed or passed its limit, saying each, for as long as "
            + "its failure can change - a dropped network, a server error and a rate limit however often they come, another "
            + "failure while it is new - and ends with that read's code where the same failure comes again, at once where no "
            + "read changes it (the forge refusing the credential, or saying what was asked is not there), or where its wait "
            + "is spent.");
        builder.AppendLine();
        AppendWrapped(
            builder,
            "fold, delete-agent, refresh and rebase make their verb's dry run first and read what it stood, typed, never its "
            + "code: sound, they apply; a run holding the tree the apply takes is waited out, as a held "
            + $"lock is ({HarnessExit.Refused} after the retries), and one holding only a copy a deletion removes is run again, as an "
            + $"incomplete step is ({HarnessExit.Incomplete} after them); a consent it lacks asks the question of its kind - "
            + "foldNewRows, foldLostRows, foldOverCells, foldTwoChanges - one at a time, a person's first, with the rows, the cells "
            + "or the paths it is about; refused for paths both trees changed whose merges conflict, and nothing else, it asks "
            + $"foldConflicts with them; refused for anything else, it fails ({HarnessExit.Refused}). A fold's paths are held to its "
            + "within, patterns of the paths it may write or delete in the main tree - never the registry files its rows change, "
            + "nor a path it hands the agent - and one outside them asks foldOutside with the paths. Answered allow or merge, the "
            + "dry run is made again and the consent given by name only where it names exactly what the question showed - "
            + "otherwise the question is asked again with what it names now, and a consent given before the trees moved is never "
            + "passed; answered retry, the step runs again, a new attempt. A fold's apply, and a deletion's, is held to exactly "
            + "what its dry run named: measured again under its hold and found to write anything else - the trees moved between "
            + "the two - it writes nothing; an apply of any of the four refused under its hold so is weighed again, pass after "
            + "pass, until it applies, or fails with what it said once its trees come back to what a pass weighed before. A "
            + "fold, and a deletion that folds, write each "
            + $"path they mean to write, with what the main tree holds there, to the run's ledger ({OrchestratorLayout.FoldsFileName}) "
            + "before the verb is called, and what they left after, written by the verb under the main tree's lock it wrote "
            + "under, before it lets that lock go, so a side-task's write made once it let go is never taken for the fold's, "
            + "whatever comes after - the verb's answer, a throw, a crash; a stop before the write leaves each path as it was "
            + "found. The one limit is a fold that dies inside its own hold, part way through its write: the next attempt reads "
            + "what it left from the tree, under that lock, and marks it readFromTree, for a side-task's write made since cannot "
            + "be told from the fold's; an intent an earlier release left unsettled, which does not say recordsWrite - its verb "
            + "recorded nothing of its write - is read so too. Both answer written, deleted, registries and rows; a run stopped with a fold in its ledger whose "
            + "change no commit took yet - a path it changed that no commit step of the run took, that git does not ignore and "
            + "that the main tree still holds otherwise than its HEAD, whoever commits it - is unfinished, as one with an agent "
            + "open is. A deletion run again once its agent is deleted - its "
            + "ending cut off before it was recorded - is done, with what its directory kept of its apply. A refresh refused for conflicting merges alone hands every "
            + "other path first, then asks foldConflicts of those it left; its paths expression yielding none, it is done, having "
            + "weighed nothing. A rebase moves the base whole or not at all. What the agent changed itself, with "
            + "both sides of each file of it and nothing it was handed, is kept before any of the four takes it - with each fold, and with each refresh or rebase "
            + $"that takes in what both trees changed ({OrchestratorLayout.OwnChangesDirectoryName}/<id>.json) - so what a work item changed is told the same "
            + "after it, whatever a crash cut off; what cannot be told, what an earlier release or a command "
            + "run by hand took among it, is a doubt and never nothing. A fold's write writes down each path as it writes it "
            + $"({OrchestratorLayout.OwnChangesDirectoryName}/<id>.jsonl), so what one cut off wrote is known from what another did. "
            + "A refresh or a rebase of others works on every "
            + "other open agent of the run, in the order of their names - a2 before a10 - one at a time, each admitted on its own "
            + "against its own tree, retried on its own and recorded in the step's directory "
            + $"({OrchestratorLayout.StepTargetsDirectoryName}/<agent>/), one closed before its turn passed over; a target that "
            + "fails ends its own turn, and the step ends done, or failed with the code of the first that failed, once each has "
            + "had its turn. One of source - a step of the recovery's alone, raised for each step the run is sent back to - "
            + "takes its turn so on that step's agent. Each step keeps "
            + $"what its dry run named and how its apply ended in its directory ({OrchestratorLayout.StepFoldFileName}).");
        builder.AppendLine();
        AppendWrapped(
            builder,
            "commit commits the folds upstream of it in the flow - every visit and iteration of them, never another work item's - "
            + "and no other work: each path one of them changed that no commit of the run took yet, holding what the newest fold "
            + "that names it left there, so a registry two items' folds wrote is taken whole. A fold upstream whose intent "
            + "nobody settled - a crash cut it off, and its step has not run again - leaves what it wrote untold, and fails the "
            + $"step ({HarnessExit.Refused}) naming it, nothing staged. With none owed it is done, "
            + "committed false, and runs no git at all. Otherwise it works on the branch the run started on alone: the main "
            + "checkout on another - a person checked one out while the run was paused - or its HEAD detached fails it "
            + $"({HarnessExit.Refused}) naming both, nothing staged, as it does push and pull-request. The index must be empty and "
            + "each path hold what its fold left there, and where either does not - a path edited and not committed, or its "
            + $"fold's change undone - the step fails ({HarnessExit.Refused}) naming each, nothing staged, for a commit of the rest "
            + "would be half a fold. A path git ignores is left out and marked so in the ledger, git asked again each time, and "
            + "one HEAD holds as the tree does - what its fold left, or a person's later change of it, told by the blob git would "
            + "store against HEAD's and never by git's status, which does not look at a path marked assume-unchanged or "
            + "skip-worktree - was committed by hand, and is marked taken by HEAD; one left to stage that the index marks so fails "
            + $"it ({HarnessExit.Refused}) naming each with its mark, since git add would not stage it. With anything left, its message is the "
            + "configuration's commit.template, read by the one brace grammar, each {variable} filled with the step's value for "
            + "it, else its default, where one is declared, and else the step's own message - none, or a blank one, fails it "
            + $"({HarnessExit.ConfigInvalid}) - and the rest is written to the ledger "
            + "as one staged set before the first git add, staged by explicit path, never with -A, committed once - the message "
            + $"written to the step's directory ({OrchestratorLayout.StepCommitMessageFileName}), with -s where commit.signOff - "
            + "and marked committed with each fold path it took; git refusing, a hook among the reasons, unstages it and fails "
            + $"the step ({HarnessExit.CommandFailed}). The commit is held to the set over the commit the branch named before "
            + "it: one that stands on anything but that commit alone - a hook moved the branch to a commit of its own, its "
            + "parent carrying anything - took more against it - a hook staged another file - or left a path of the set out "
            + $"fails the step ({HarnessExit.CommandFailed}) naming each, and is left as it is for a person to keep or undo, the "
            + "set staged in the ledger beside it. A set an attempt before left staged is settled first: committed where HEAD moved and holds each "
            + "of its paths as the set staged it, else unstaged and staged again whole. It answers committed, sha, paths and "
            + "ignored - each path its folds changed that git ignores, folded and never committed, which what the run's end "
            + "leaves for a person names too - run again once it has committed, the commit it made - and, where it ran git's "
            + "commit, isolation: git's commit and the repository's commit hooks run inside the operating system's isolation "
            + "of the agents' work ('help agent-clients'), in the person's own locale, as every git command git runs hooks for "
            + $"does ({string.Join(", ", DssHarness.Core.Git.GitHooks.Runners)}) while every other git of the tool's runs under "
            + $"{DssHarness.Core.Git.GitOwnSettings.LocaleVariable}={DssHarness.Core.Git.GitOwnSettings.Locale}, so a hook behaves "
            + "as in their shell; and where this machine has none agentPolicy.isolation required fails "
            + $"it ({HarnessExit.ToolMissing}) before anything is staged, preferred runs them outside. What a run checked "
            + "is text any template reads: {run.ran}, every check that ended so far, a line each with where it ran and its "
            + "verdict, each leg's for a step that runs legs; {run.notRun}, each check not run yet, by its step's name, and each "
            + "skipped or never reached, with why; and {run.red}, each red result not seen green since by a later visit of the "
            + "same step checking the same - in the recovery, a visit for the same failure or issue - a red leg, with what its line said of the units its build failed where its own tool failed it, a "
            + "red check of CI, an anchor check's findings, a plan's problems, a failure - each 'none' "
            + "where it names nothing. The checks are the steps of type "
            + $"{string.Join(", ", WorkflowStepTypes.All.Where(type => type.Checks).Select(type => type.Type))} and a reason step "
            + "marked independent, whatever each is named. A commit's message and variables read {carried.ran}, "
            + "{carried.notRun} and {carried.red} besides: the same three of the checks upstream of it that ended since the "
            + "newest commit upstream of it was done, a check whose failure was passed over among those that did not check. "
            + "{run.leftover}, {run.assumptions} and {run.preExisting} - what the run's loops left, what its agents assumed (each "
            + "'<step>' assumed about <what>: <assumption> (<why>), joined by '; ') and the issues it found there before - say 'none' alike where they name nothing, "
            + "as do {run.closure}, {run.claims}, {run.hotspots}, {run.reopened} and {run.counts}: of each item, the class record "
            + "its newest class-closure check that ended done judged, whole, and each class's claim alone, the hotspots that check "
            + "named, the classes its reviews reopened with how many rounds, as its newest routing counted them, and its counts - "
            + "the rounds of review that routed it, each routing that ended done one round, its home audits, and of each class of "
            + "that record the sites consolidated into its home (reads-home) and those deleted, the cells its pin covers "
            + "(cellsPinned), the neighbours measured and those not, and how many rounds a review sent it back - a step known by "
            + "its type, so no other step's closure member is read as an item's record, and an item no check judged has none. "
            + "{run.affected} says every entry of the run's record of affected tests, one to a line, 'none' where it holds none, "
            + "and {run.itemAffected} the entries of the work item the template is filled in - what each leg chose, each doubt "
            + "that added tests, each change the graph read in full that reaches no test with what it reached, the units named "
            + "for the item by whom, and those that ran nowhere - or says it is read in no work item.");
        builder.AppendLine();
        AppendWrapped(
            builder,
            "push pushes the commit the run's commit steps recorded last, else the one the run started on - never what the "
            + "branch names by then, which a hook or a build working in the main checkout could have moved - to the branch of "
            + "the name the main checkout is on, on a remote - the step's remote, "
            + "else the one the run's branch goes to (the push step's, else the one the branch tracks, else origin, else the only "
            + "one) - as a fast-forward and never forced, and answers pushed - false where the remote's branch named that commit "
            + "already, so a push run again is done - remote, branch and sha, the commit a ci-wait that names none waits for - "
            + "and isolation: git's push and the repository's push hooks run inside the operating system's isolation of the "
            + "agents' work ('help agent-clients'), and where this machine has none agentPolicy.isolation required fails it "
            + $"({HarnessExit.ToolMissing}) with nothing pushed, preferred runs them outside. Every "
            + "push step that names a remote names the same one, the remote the run's branch goes to: a definition whose push "
            + "steps name two is refused. HEAD detached, the main checkout on another branch than the run started on, a run "
            + "that made no commit and started on none, no remote it can name and one the repository does not have each refuse it "
            + $"({HarnessExit.Refused}), nothing pushed; the remote refusing the push - its branch moved on since - fails it "
            + $"({HarnessExit.CommandFailed}) in git's words. A checkpoint push runs only where the workflow says pushCheckpoints, "
            + "and is skipped otherwise. pull-request opens the pull request of the branch the main checkout is on, on the "
            + "repository the address of the remote the run's branch goes to names - its host, owner and name, the host of one "
            + "over ssh as ssh's configuration names it (ssh -G, an alias for one account among several), one ssh cannot name "
            + "as the address names it, as gh takes it then; gh is given that repository by name and started in the step's own "
            + "directory, never the main checkout, with git told to find no repository there, so no git of its reads one a work "
            + "may have written - against its base, filled from the run's inputs "
            + "and its name, else "
            + "the remote's default branch, with its title filled and its body the file it names in the workflow's directory, "
            + "read and filled where the step starts as a template is and written to the step's directory "
            + $"({OrchestratorLayout.StepPullRequestBodyFileName}) for gh to read. One already open from that branch to that base "
            + "is answered as it is, created false, and never edited: a step run again opens no second. One open from a fork's "
            + "branch of the same name is none of the run's, as gh says of each (isCrossRepository). It answers number, url "
            + $"and created. A title blank once filled fails it ({HarnessExit.ConfigInvalid}), as a body that cannot be read or reads "
            + "nothing does; HEAD detached, the main checkout on another branch than the run started on, no remote, a remote "
            + "whose address names no repository on a forge, no base it "
            + $"can tell and a base that is its own branch each refuse it ({HarnessExit.Refused}), nothing opened; gh not there fails "
            + $"it {HarnessExit.ToolMissing}, and gh saying no {HarnessExit.CommandFailed}. The run never merges a pull request: "
            + "each one it opened or found is left for a person, by its address, in what the run's end says (leftForAPerson), "
            + "as is each path its folds changed that git ignores, never committed. The commands commit, push and pull-request run are a "
            + $"closed list - {string.Join("; ", PublisherCommands.All.Select(command => $"{command.Shown} ({ReportText.Limit(command.Limit)})"))} - "
            + "each given the step's timeoutMinutes where it says one, else its own; one past it is not done "
            + $"({HarnessExit.Incomplete}), and the step runs again, a commit's set left staged settled by its next attempt.");
        builder.AppendLine();
        AppendWrapped(
            builder,
            $"An expression reads names joined by &&, ||, !, ==, != and ?? with ( ) to group, 'empty(x)' for whether a read holds nothing, "
            + "'any(list, test)' for whether any member meets a test written with 'it' for the member and 'union(list, list, ...)' for the "
            + "lists joined, each value once in the order first read and a null read as none: every step, input and param it "
            + "names must be declared before it, every path it reads is typed by what holds it - a reason step's schema, the output a "
            + "built-in type answers, the engine's facts of a step, the run's own names - and every operator takes what it says: !, && and "
            + "|| a boolean, == and != no list and no object, any a list and a test that yields a boolean, union lists. A when, an until and a blocking "
            + "yield a boolean, and a forEach and a key that takes a list a list; how the run stands without its always steps "
            + $"({string.Join(", ", WorkflowExpressions.RunStatuses.Select(status => $"run.{status}"))}) is read by an always step alone. A placeholder in braces - "
            + "'{step.member}' - in a template key reads the same names, typed the same way, as one in a prompt does; one in any other key "
            + "is refused, and a pull request's base reads nothing but the run's inputs and run.name, the same for every pull request. "
            + "A brace meant literally is written twice, {{ and }} alike, another expander's ${...} is left as written, and a "
            + "placeholder that names nothing is refused. "
            + "Every template key of a step is filled where the step starts, and one that reads nothing fails it (12) before its runner "
            + "is asked. A prompt alone is filled further: a placeholder in it that names a step this run left no output - it was "
            + "skipped, or failed and was passed over - is filled with a sentence that says so and why, as (step 'ci' left no output: "
            + "it failed and was passed over: no run of the matrix was found), so the agent is told what it does not have; a member "
            + "of a step that did leave an output is not that case, and reads nothing as any other name does. "
            + "What only a prompt reads stands where its agent is asked it: {recommendations} in a reason step's prompt and the "
            + "advisor's - the bar the repository wrote, the orchestrator's recommendations file or its folder's own "
            + "recommendations.md, read live each time it is given so a change holds from the next question on, and a "
            + "sentence saying none was written where the folder has no one - and {text.<name>} beside it, a workflow's "
            + "texts (texts:): each name a markdown file of its own directory, read live as the bar is, the used "
            + "workflow's own first where the reading step is one of its and the run's where none between them "
            + "declares the name - {question.<name>} in the advisor's alone, {status.<name>} in the reporter's two - {status.question} in its "
            + "askPrompt alone - {update.<name>} in the prompts of the step that plans an update and of the steps of its scope, and "
            + "{piece.<name>} in a step of the work-item group; the advisor's and the reporter's prompts read no step by name, and a pull "
            + "request's body, which the engine fills and no agent reads, reads what a template key reads and no skill. "
            + $"A question gives only the texts the engine names ({Under("question", WorkflowExpressions.QuestionTexts)}), and so do the "
            + $"status ({Under("status", WorkflowExpressions.StatusTexts)}), a plan update ({Under("update", WorkflowExpressions.UpdateTexts)}) "
            + $"and a piece ({Under("piece", WorkflowExpressions.PieceTexts)}); the bar is one text, and so is each run fact "
            + $"({string.Join(", ", WorkflowExpressions.RunFacts)}), which a template reads and an expression does not. "
            + $"'{ToolPackage.Command} validate-workflow' checks the definition - the shape of every key, every name an expression, a "
            + "template key or a prompt reads, every file the definition names, each step's schema one the engine reads (each "
            + "problem naming the file, the step and the place in the schema; a step's start holds it there again) - and "
            + $"refuses ({HarnessExit.ConfigInvalid}) naming each problem, without running anything, as a "
            + "config.json that does not hold is refused. A schema may share a definition with the schema files beside it: a "
            + "$ref of the form plan.schema.json#/$defs/workItem names one, and where the schema is read - the check, a run, "
            + "a path typed by it - the definition is taken into the schema's own $defs, so the work-item shape the shipped "
            + "plan, self-audit, diagnosis and shard builder's schemas hold is one definition among them; a reference nothing beside the schema "
            + "answers is refused where the schema is checked, naming the file. Where config.json declares no workflow there is nothing to check, and it is "
            + $"refused ({HarnessExit.Refused}), saying that \"workflows\": [\"{WorkflowTemplates.ShippedWorkflowName}\"] declares the implementation workflow, whose files init writes.");
        builder.AppendLine();
        builder.AppendLine("Worked examples, each a whole workflow as a file holds it: the two ways a step is raised");
        builder.AppendLine("by another step's ending - a repair that goes back to what failed, and a check that runs");
        builder.AppendLine("whenever a builder ends - and two loops a repository can build its own work around. Each");
        builder.AppendLine("holds as it is printed, read by the same reader that reads a workflow's own file. Each");
        builder.AppendLine("names the advisor init writes beside each shipped workflow, as every workflow a run is");
        builder.AppendLine("started of names one: every question its steps raise is recommended before it is asked.");

        AppendExample(
            builder,
            """
            # example: repair
            name: example-repair
            advisor:
              agent: advisor
              prompt: prompts/recommend.md
            steps:
              - name: builder
                type: create-agent
                agent: implementer
              - name: implement
                type: reason
                agent: implementer
                access: write
                in: builder
                dependsOn: [builder]
                prompt: prompts/implement.md
                outputs: schemas/implement.schema.json
              - name: build
                type: build
                in: builder
                dependsOn: [implement]
                onFailure: stop
              - name: fix
                type: reason
                resume: implement
                on:
                  step: build
                  outcome: failure
                  codes: [20]
                then: build
                maxVisits: 3
                answers:
                  visitBound: fail
                prompt: prompts/fix.md
                outputs: schemas/implement.schema.json
            """,
            "When the build fails because a leg is red (20), fix goes on with the implementer's work and the run goes",
            "back to build. After three such visits the configuration answers for the run: the build's failure stands,",
            "and its onFailure decides - stop ends the run. Without the answers line the run asks a person there.");

        AppendExample(
            builder,
            """
            # example: smoke
            name: example-smoke
            advisor:
              agent: advisor
              prompt: prompts/recommend.md
            steps:
              - name: builder
                type: create-agent
                agent: implementer
              - name: implement
                type: reason
                agent: implementer
                access: write
                in: builder
                dependsOn: [builder]
                prompt: prompts/implement.md
                outputs: schemas/implement.schema.json
              - name: smoke
                type: test
                in: builder
                on:
                  step: implement
                  outcome: end
            """,
            "Whenever implement ends, done or failed, its tests are run in its worktree - a check on the work whatever",
            "became of it.");

        AppendExample(
            builder,
            """
            # example: issues
            name: example-issues
            advisor:
              agent: advisor
              prompt: prompts/recommend.md
            maxOpenAgents: 1
            steps:
              - name: issues
                steps:
                  - name: find
                    type: reason
                    agent: prioritizer
                    tier: high
                    effort: high
                    prompt: prompts/find-issues.md
                    outputs: schemas/issues.schema.json
                  - name: each
                    dependsOn: [find]
                    forEach: find.issues
                    steps:
                      - name: builder
                        type: create-agent
                        agent: implementer
                      - name: fix
                        type: reason
                        agent: implementer
                        tier: balanced
                        effort: high
                        access: write
                        in: builder
                        dependsOn: [builder]
                        prompt: prompts/fix-issue.md
                        outputs: schemas/implement.schema.json
                      - name: test
                        type: test
                        in: builder
                        dependsOn: [fix]
                        onFailure: continue
                      - name: fold
                        type: fold
                        of: builder
                        dependsOn: [test]
                        when: test.outcome == 'done'
                      - name: commit
                        type: commit
                        dependsOn: [fold]
                        message: '{item.title}'
                      - name: done
                        type: delete-agent
                        of: builder
                        discardUncommitted: true
                        dependsOn: [commit]
            """,
            "find answers a list of issues, the most pressing first, from wherever its prompt sends it: a backlog",
            "file, the repository's tracker read with the forge's own command line, what is red. each runs its steps",
            "once for every one. The workflow's maxOpenAgents: 1 lets one worktree be open at a time, so the issues",
            "are taken one after another, in the order of the list; it is a limit of the whole run, and no group",
            "takes it. The agent's step is named builder, since work is a name the engine keeps for a run fact. An",
            "issue whose test stays red is not folded, its worktree discarded, and the next is taken: the run ends",
            "done and lists the one it passed over.");

        AppendExample(
            builder,
            """
            # example: review
            name: example-review
            advisor:
              agent: advisor
              prompt: prompts/recommend.md
            steps:
              - name: builder
                type: create-agent
                agent: implementer
              - name: implement
                type: reason
                agent: implementer
                access: write
                in: builder
                dependsOn: [builder]
                prompt: prompts/implement.md
                outputs: schemas/implement.schema.json
              - name: polish
                dependsOn: [implement]
                repeat:
                  until: empty(review.findings)
                  maxIterations: 3
                  decideAfter: review
                  leftover: review.findings
                answers:
                  loopBound: accept
                steps:
                  - name: review
                    type: reason
                    agent: reviewer-correctness
                    tier: high
                    effort: high
                    independent: true
                    prompt: prompts/review.md
                    outputs: schemas/review.schema.json
                  - name: rework
                    type: reason
                    resume: implement
                    dependsOn: [review]
                    when: '!empty(review.findings)'
                    prompt: prompts/rework.md
                    outputs: schemas/implement.schema.json
                  - name: retest
                    type: test
                    in: builder
                    dependsOn: [rework]
                    when: '!empty(review.findings)'
                  - name: refold
                    type: fold
                    of: builder
                    dependsOn: [retest]
                    when: '!empty(review.findings)'
                  - name: recommit
                    type: commit
                    dependsOn: [refold]
                    when: '!empty(review.findings)'
                    message: 'review fixes'
            """,
            "Each iteration reviews what is in the tree; where the review found something, the author's agent",
            "reworks it, it is tested, folded and committed, and the next iteration reviews it again. The loop ends",
            "when a review finds nothing, and it decides where its review ended (decideAfter): the until and the",
            "bound are read on what that review found, before the rework acts on it, so the last rework of a loop",
            "that ends at its bound is reviewed by the round after it, and what such a loop leaves is what its last",
            "review found, none of it acted on. A loop that decides at a step reads, in its until, its blocking and its",
            "leftover, only that step and the steps it waits for, which have ended there, and every other step of the",
            "iteration runs before it or after it - here each step after the review waits for it - so none is left",
            "running when the loop ends at its decision. At three iterations the configuration ends it as it stands",
            "and what is left is the loop's leftover.");

        return builder.ToString();

        static string Under(string root, IReadOnlyList<string> texts) => string.Join(", ", texts.Select(text => $"{root}.{text}"));
    }

    /// <summary>
    /// One worked example of the workflows topic: its yml printed whole, indented as the topic's examples are and
    /// opened by a comment line naming it, and the sentences that say what it does - the example readable where it
    /// is printed and holdable by a test that reads it back.
    /// </summary>
    /// <param name="builder">The topic's text.</param>
    /// <param name="yaml">The example, as a workflow's own file holds it.</param>
    /// <param name="says">What it does, one sentence each.</param>
    private static void AppendExample(StringBuilder builder, string yaml, params string[] says)
    {
        builder.AppendLine();

        foreach (var line in yaml.ReplaceLineEndings("\n").TrimEnd('\n').Split('\n'))
        {
            builder.AppendLine($"  {line}");
        }

        builder.AppendLine();

        foreach (var said in says)
        {
            builder.AppendLine(said);
        }
    }
}
