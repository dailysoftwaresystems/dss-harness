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
        builder.AppendLine("the request triage and the plan of a fix are given it by default too, the plan audit and the");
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
        builder.AppendLine("repository's that does not resolve, init refuses (12, naming each problem; 16 where it");
        builder.AppendLine("cannot be read), since which files it names cannot be told; nothing that exists is");
        builder.AppendLine("overwritten unless --update-workflows asks for it, and a config that does not declare it gets none of it; and so it does for");
        builder.AppendLine($"{UnshardedLegs.Workflow}, where config.json declares that. A file such a definition");
        builder.AppendLine("names that this tool ships elsewhere now - one of the item pipeline's, moved into its own");
        builder.AppendLine("folder - is not brought back, and init says so.");
        builder.AppendLine();
        AppendWrapped(
            builder,
            $"init and {WorkflowValidationService.CommandName} say where a shipped workflow's files are behind what this version ships: how many are as an earlier release shipped them, "
                + $"and how many are edited. '{ToolPackage.Command} init --{ShippedCopiesUpdate.UpdateOption}' brings the first to this version's; an edited file is never written over: this version's is put beside it, "
                + "as <file>.shipped-<version>, to compare with, once for each version. A file nobody edited is told by its digest, line endings aside: whatever writes a shipped file notes it in the "
                + $"workflow's {ShippedCopies.RecordName}, which is committed with it; a line lost there only makes its file count as edited. The workflow, and each other the configuration declares that uses it, is held as it would stand before anything is written: where one "
                + $"would not hold, or could not be checked to its end, none is written over, and the problems are said ({HarnessExit.Refused}). Files a newer version wrote are left to it. A run reads its prompts, agents and schemas from the main checkout as it goes, and goes on only under "
                + $"the definition it began with, so there a run that is not done, a failed or stopped one too, refuses the update ({HarnessExit.Refused}): resume it to its end or delete it, or update in a worktree, whose merge changes the "
                + $"files the same. A run started in the moment between that look and the writes is not seen. --{ShippedCopiesUpdate.DryRunOption} says what the update would do, writes nothing and fetches nothing: of one that uses a remote workflow, whether it would hold is told as the update is made; --{ShippedCopiesUpdate.RemoveRetiredOption} also takes out what is shipped no more, where nobody edited it and no declared workflow names it.");
        builder.AppendLine("The name is the folder's, the file's and the name: key's alike, one word, and a");
        builder.AppendLine("disagreement among the three is refused when the file is read.");
        builder.AppendLine();
        builder.AppendLine($"'{ToolPackage.Command} {WorkflowExportService.CommandName} <name> --to <dir>' copies a workflow - its yml, every");
        builder.AppendLine("file it names and each a schema of it takes definitions from, and no other - into");
        builder.AppendLine("<dir>/<name>/, a folder of its own that must not be");
        builder.AppendLine("there (13 where it is): a declared one once it holds (12 where it does not), byte for");
        builder.AppendLine($"byte, or, with --shipped, one this tool ships ({ReportText.Listed(WorkflowTemplates.ShippedWorkflows, "or")}) as it ships it, to make a");
        builder.AppendLine("version of your own. A file that cannot be written ends the export in the code of a file");
        builder.AppendLine("failure the harness met (16) and takes back what was written before it, or says why it");
        builder.AppendLine("could not. A relative <dir> is taken from the current directory, and where that cannot be");
        builder.AppendLine("read the export ends 16, a whole path asked for, nothing written; a whole one, with a whole");
        builder.AppendLine("--directory, never reads it. A used workflow's files go where it sits under the folder, and a");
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
        builder.AppendLine("started, as is every file input while one of those places is one no reader can tell, in");
        builder.AppendLine("that place's words and remedy) and read through the file as it was opened, so a link");
        builder.AppendLine("put on its way since reaches nothing: every step of every session reads that copy for it");
        builder.AppendLine("- {input.<name>} the copy's path - whatever became of the file since, and every agent of");
        builder.AppendLine("the run reads it, wherever its own tree was cut from; params - its own knobs, defaulted in");
        builder.AppendLine("the file and read as param.<name>; and outputs - what the whole workflow produces, each");
        builder.AppendLine("from a step of the flow. Its steps are of the types below, or groups holding steps of their own: a");
        builder.AppendLine("group runs its steps once for each work item a forEach yields, again and again until a");
        builder.AppendLine("repeat's bound is met, or once as a block that gathers its members' findings - a repeat in a");
        builder.AppendLine("visit of a group around it whose failure is still to be decided, or that a redirect is to take");
        builder.AppendLine("out, takes no next iteration: where its until reads false it ends as it stands, asking nothing,");
        builder.AppendLine("and the run says why. Every");
        builder.AppendLine("step's name is a lower-case word with dashes within, unique among its siblings; steps");
        builder.AppendLine("nest as deep as they are written, with no bound. A step raised by another step's ending says on - by the outcome");
        builder.AppendLine("(failure, success or end, a failure by exit code) - and sends the run back with then;");
        builder.AppendLine("the schedule never starts it. What depends on a step that failed waits for each handler its");
        builder.AppendLine("failure raised to end - one that failed once its failure is decided, never while it asks,");
        builder.AppendLine("the recovery works on it or the run it stopped is still to resume - while what depends on a");
        builder.AppendLine("step that ended done starts beside the handlers its success raised. A handler with handlers of its");
        builder.AppendLine("own has ended once those have, so its then sends the run back only after them. A handler that is a group");
        builder.AppendLine("runs as any group does - with forEach once for each item, with repeat round after round until");
        builder.AppendLine("its until holds or its bound is met - and has ended once all of it has; in each of its steps");
        builder.AppendLine("no other ending raised, visit is the handler's own visit and source the step whose ending");
        builder.AppendLine("raised it. A handler made again, a");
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
        builder.AppendLine("with the advisor's recommendation of a fix. So it does of a new failure or issue met where");
        builder.AppendLine("maxVisits fixes stand one behind the other, each brought about by the one before it, whatever each");
        builder.AppendLine("was for: the question names them in order, and more or fix gives one more fix. Neither a round");
        builder.AppendLine("nor a plan update begins that count again; fixes beside each other are any number. The answers:");
        builder.AppendLine("fix, one more recovery told the solution; more, one more; skip, where the");
        builder.AppendLine("step is skippable - an older issue is then told as being fixed no more, and what is left for");
        builder.AppendLine("a person at the run's end names it, with its solution; or abort.");
        builder.AppendLine("A refresh or a rebase among the recovery's steps may say");
        builder.AppendLine("of: source, and nowhere else: never scheduled, it is raised for each step the run is sent");
        builder.AppendLine("back to, at the moment it is sent back - the failed step as the visit ends, or a reporter");
        builder.AppendLine("once its last stopping issue is settled, however late - and works on that step's agent,");
        builder.AppendLine("where it is open; the step runs again once it has ended, on what was put right in the main");
        builder.AppendLine("tree. It names no dependsOn and no when, and nothing depends on it.");
        builder.AppendLine();
        AppendWrapped(
            builder,
            "A recovery is paid for what a change of the code can mend, and for nothing else. What this tool refused, a file or a disk that refused, a tool "
            + "that is not installed, a configuration that does not read and a defect of this tool are a person's: the step asks at once (failure), no agent "
            + "set to it, answered retry, abort, or fix to have an agent mend it after all. What goes by itself - a lock or a place another run holds, a file "
            + "another program has open - the run waits for and tries again, after 2 minutes at first and 15 at most, its question open beside the waiting. Work stopped part way is run once more, and then it is a person's. A file of the repository "
            + "that was refused, config.json or an action, is the code's only where the step's own work item changed it. Files that moved while the tests ran are tried "
            + "once more, and are the recovery's where they move again. A red leg beside a refused one goes to the recovery, which is told of the other. A problem an agent "
            + "reports that only its own refused calls show begins no triage.");
        builder.AppendLine();
        AppendWrapped(
            builder,
            "What config.json lacks no recovery is paid for either. Where a build, test or run step in the main checkout, none of its legs red, has "
            + "one whose project declares no buildOutputs and nothing told what its build makes, a model of the fast tier is asked once in the run which file "
            + "that is, out of the files the build left and by what the repository's build files say. Each file it names is checked: it is in the "
            + "list of every leg of that system, as one the build tool says the build makes and that build wrote - never an object, a cache or another "
            + "file the tool keeps for itself - and the committed line it cites is there, says what it wrote and names the file; for a system no leg ran "
            + "on, that line shows the directory too, or it is the one the file stands in elsewhere. Once each system a leg builds the project on has its file, they are written into config.json, "
            + "that file alone is committed on the run's branch - its message says each file, the line that shows it and who named it - and the "
            + "step runs again, whatever its retries. What the repository does not show, a person is asked, whatever the step's onFailure: buildOutputs, "
            + "answered choose with the file's number in the list or its path, one system at a time; retry; or abort. Nothing is written "
            + "over changes of config.json nobody committed, nor while the index holds anything: the question says so, answered retry or "
            + "abort. The attempt that writes waits until no other step reads the main checkout. Two steps that lack one file ask one question. A run stopped "
            + "between the write and the commit commits it as it goes on, or asks where the file was changed since. No line of a workflow answers "
            + "either question. A step in an agent's worktree fills in nothing, for that tree has the configuration it was made with. It ends failed over what only the "
            + "configuration can say, as any step does whose toolchain names a compiler CMake did not identify, and where its onFailure is recover a "
            + "person is asked in its place (failure).");
        builder.AppendLine();
        AppendWrapped(
            builder,
            "Nor is one paid for where CMake configured a build with another compiler than its toolchain's compilerId declares: the leg is red "
            + "and built nothing, and no work on the code mends it. A step in the main checkout whose red legs are all red for that asks a person, "
            + "showing what CMake found and whether to take it (compilerId): yes, which writes it into config.json as the declaration and commits that file alone, "
            + "as above, and the step runs again; no, once the toolchain names the compiler it means; or abort. Where legs of one toolchain "
            + "found different ones there is none to take: retry, once each has a toolchain of its own, or abort.");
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
        builder.AppendLine("caller's work item or its index, its iteration or the iteration before, or what raised a");
        builder.AppendLine("handler of the caller, and a");
        builder.AppendLine("pull request's base inside it reads no input - every fact of the caller they need comes");
        builder.AppendLine("through an input, while the use's own keys - its with, when and forEach, and a repeat's");
        builder.AppendLine("until, blocking and leftover - are the caller's, reading its inputs, params and work item;");
        builder.AppendLine("its with, read in each item, iteration or block of it as that opens, and its until,");
        builder.AppendLine("blocking and leftover, read in an iteration once it has ended, bind its own loop and find");
        builder.AppendLine("the steps they name from the use's own place, its steps first - so a repeat that uses a");
        builder.AppendLine("workflow reads previous.<step> of the used workflow's step in its with - while its when");
        builder.AppendLine("and forEach, read before it opens an item or an iteration, bind the loop around it and");
        builder.AppendLine("find their steps where the use is declared;");
        builder.AppendLine("a recovery's steps read those of the workflow that declares the recovery,");
        builder.AppendLine("so the work item, its index, the iteration and the iteration before are read only in");
        builder.AppendLine("the world of the loop that runs them: the check refuses each where the reader's own");
        builder.AppendLine("workflow runs no such loop around it - past a use, naming the caller's loop it would");
        builder.AppendLine("reach, in a group's own when or forEach, saying the group reads it before it opens an");
        builder.AppendLine("item or an iteration of its own and a step of the group reads it, and in a recovery's");
        builder.AppendLine("step or at the top level, saying no group holding it runs one -");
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
        builder.AppendLine("use; its maxInstances caps the instances its steps may have, across every instance of the use");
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
        builder.AppendLine("directly or through others, is refused with the circle of the files that close it, and steps nest");
        builder.AppendLine("as deep as they are written, a used workflow's own below the step that uses it; a run records each");
        builder.AppendLine("use's resolution, and a resume is refused where what the called workflow brings the run");
        builder.AppendLine("changed since it began - its steps and every part of it the run carries, compared with the");
        builder.AppendLine("rest of the run's definition, so a comment or line endings change nothing - as its own");
        builder.AppendLine("definition's would; the fingerprint the run records of it is no part of that, for another");
        builder.AppendLine("build makes its own of the same words.");
        builder.AppendLine();
        AppendWrapped(
            builder,
            "Of steps of one group that wait on the same steps, the one that took longest in the repository's earlier runs starts first, where limits leave no room "
            + $"for them all: a run keeps how long each of its steps worked as it ends, in {HarnessLayout.OrchestratorsDirectoryName}/{FlowStepWorks.FileName}, by its model and effort, "
            + $"and the next run reads the median of the newest {FlowStepWorks.Kept} runs once, as it begins. A step counts where it ended Done on one model at one effort. Where no run says "
            + "how long one of them takes, they start in the workflow's order, as they do where that file cannot be read, which is said and changes nothing else of the run. "
            + "So do steps two of which cannot run at once, for the second works on what the first left: they hold one tree against each other - a build and a test in one "
            + "tree, two folds, two agents' steps in one worktree - or the remote, as a push and a pull request do, or one of them says alone: true.");
        builder.AppendLine();
        AppendWrapped(
            builder,
            $"A workflow's maxInstances ({WorkflowDefinition.DefaultMaxInstances} where it says none) is the most step instances a run of it may have: one for each run of a "
            + "step - each work item, each iteration and each visit - and one that was skipped, or that the run never ran, counts too. It is "
            + "asked wherever the run is to make one: a step drawn, a loop's items or its next iteration, the visits an ending's handlers make, "
            + "the steps a then or the recovery sends the run back over, a visit of the recovery, a triage, the step that plans an amended "
            + "request and each work item its plan adds - what is opened anew with every step declared in it, and what one ending makes "
            + "together, a handler that is a forEach or a repeat for its visit alone, its items and iterations as each opens. Where it "
            + "would pass the cap none of it is made: the step or the group fails "
            + $"({HarnessExit.Refused}), saying how many it would bring the run to, and its handlers and its onFailure decide as they do any failure. A step "
            + "that is passed by is never refused, so a run at its cap still ends, and a retry or a resume takes no run past it. A step or "
            + $"a handler whose when cannot be read is recorded failed for that ({HarnessExit.ConfigInvalid}) and counts, and is never refused: its "
            + "when is read before the cap is asked, and it fails for its when alone - where its making passed the cap, a new "
            + "attempt of it, a retry or a resume, is refused again while the run holds more than the cap allows.");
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
        builder.AppendLine("Before a run makes a worktree for an agent it reads the free disk: where what git would write of the");
        builder.AppendLine("main checkout's commit (what a sparse checkout keeps, a Git LFS file by its own size) does not fit, beside");
        builder.AppendLine("the room other runs and builds of the machine claimed and the minFreeGiB a build leaves free where");
        builder.AppendLine("admission is declared, the step waits in no seat of maxOpenAgents, its wait saying what is needed,");
        builder.AppendLine($"what is free, who holds the rest and what frees it. It is asked again as anything of the run ends and every {Execution.RoomFloorWatch.Every.TotalSeconds:0} seconds,");
        builder.AppendLine("while anything of the run is at work or another run or build of the machine holds the room; where none is");
        builder.AppendLine("left that could free it, the step fails saying so, its onFailure deciding.");
        builder.AppendLine();
        builder.AppendLine("What a step reports of an issue says what it reaches today (reaches: nothing, rare or more). Where it");
        builder.AppendLine($"is nothing or rare and stops no step, the issue is small, and one visit of its triage checks up to {FlowIssueGroup.Most}");
        builder.AppendLine("of them: those that could start as it does go with it, and nothing waits for more. Each has a verdict");
        builder.AppendLine("and a proof of its own and is settled by itself; one found larger than told, and each that waited on");
        builder.AppendLine("a visit that failed, has a visit of its own. The visit's cost is counted once, and the run's events,");
        builder.AppendLine("the status while one waits and the report's steps (checkedIn) say which visit checked it. A triage is");
        builder.AppendLine("asked so where its prompt reads {issue.beside}, which names the others; else each has its own visit.");
        builder.AppendLine("A report says in belongsTo which open problem of the run its issue is part of, by its id, or none: the");
        builder.AppendLine("step is shown the open ones as it answers, once an attempt. At the same place as that problem the issue");
        builder.AppendLine("joins it and no agent is asked; at another, the agent that triaged that problem takes it or gives it");
        builder.AppendLine("back with its reason, its prompt told so by {issue.partOf}. A triage whose schema has kind says every");
        builder.AppendLine("place of the kind its issue is one place of, with the searches that found them: one mend settles them");
        builder.AppendLine("all ({source.kind}), and an issue met later at one of them joins.");
        builder.AppendLine();
        builder.AppendLine("How large the mend of an issue is, its triage judges as it finds the cause (size.judged): small is");
        builder.AppendLine("minutes to two hours, one cause in one place, with nothing users see, no file format and no");
        builder.AppendLine("dependency changed and nothing to measure first; big is a piece of work of its own; medium is any");
        builder.AppendLine("other, and one not sure of. Small ones are mended at once and nobody is asked: the recovery makes one");
        builder.AppendLine("work item of those one visit judged small (source.smallMends), and the step that says fromTriage: true");
        builder.AppendLine("builds it with that visit's conversation. It answers for each by the id the run gave it, in a member");
        builder.AppendLine($"the run adds to its schema ({FlowMendAnswers.Member}): mended, or left with why; one it says nothing of counts as left,");
        builder.AppendLine("is triaged again and asked about. A person is asked about every other (olderIssue) - of one");
        builder.AppendLine("that stops a step how it is mended, not whether. A workflow with no such step goes by the course its");
        builder.AppendLine("triage names.");
        builder.AppendLine();
        builder.AppendLine("A request its triage judged small (size.judged) is built the same way, by a step that says");
        builder.AppendLine("fromTriage: true outside the recovery: it goes on with the conversation of the run's triage.");
        builder.AppendLine();
        builder.AppendLine("A work item's test step that names an onPreExisting reports the red tests that were red without the");
        builder.AppendLine("item's changes, stop nothing of it and are no other item's, one issue for each cause; a fix of one is");
        builder.AppendLine("done once each of its tests was seen to pass.");
        builder.AppendLine();
        builder.AppendLine("An issue a reasoning step meets that was there before the run, it reports in its answer");
        builder.AppendLine($"(preExisting) and never fixes itself; onPreExisting names the step of the flow's top level");
        builder.AppendLine($"that triages each one. That step says raised: {WorkflowStep.RaisedByPreExisting} - it is raised once per issue: a");
        builder.AppendLine("repeat of the same title at the same place raises nothing while a triage of it holds the issue, the");
        builder.AppendLine("run's records saying so, unless it stops the work of a step that triage will not run again, and one");
        builder.AppendLine("whose triage failed, or met again after its fix was done, is raised anew; and it is never scheduled, as the");
        builder.AppendLine("recovery is not - and onAddress: recover. The red tests that the measurements an issue cites as its evidence showed,");
        builder.AppendLine($"the engine runs on the run's base commit, twice ({ReportedReds.FileName}), before any model is asked: none red");
        builder.AppendLine("there, and the issue ends unproven with nothing paid. Else the triage reproduces the issue on the");
        builder.AppendLine("run's base commit, gives the recovery one whose mend is small, or in a step's way, to fix at its");
        builder.AppendLine("root (a step it was in the way of runs again from where it stopped, and nothing goes on past that");
        builder.AppendLine("step before: what depends on it waits, and the work item or loop it is of stays open, its agent with");
        builder.AppendLine("it - paused: it keeps its worktree and its conversation and holds no seat of maxOpenAgents, which");
        builder.AppendLine("the fix's agent takes first, till the issue is settled and its step runs on by itself; a handler");
        builder.AppendLine("stopped so runs again for the ending it answers, its then waiting for that, and the two count once");
        builder.AppendLine("against its maxVisits);");
        builder.AppendLine("has a person asked about any");
        builder.AppendLine("other worth a decision (olderIssue), one question an issue, in the triage's own words: what is");
        builder.AppendLine("wrong, the best long-term solution and what it costs a person in working days, and a workaround");
        builder.AppendLine("where one is sensible, said to be one, with its days and what it leaves unsolved. Its answers: fix,");
        builder.AppendLine("and the recovery builds the solution, or the one the answer gives; workaround, and it builds that,");
        builder.AppendLine("the run's records saying what is still open; plan, and no code is changed: the step that says raised:");
        builder.AppendLine("plan, one of the flow's top level, makes a plan of the fix, a file of the run that its status, its");
        builder.AppendLine("report and their --json name by its path; ignore, and nothing is done, the run's list saying who");
        builder.AppendLine("ignored it. No workaround is ever recommended, nor taken by the run itself. A repeat of an issue");
        builder.AppendLine("answered so asks nobody again, in the run or - of one ignored - in a later one, whose triage finds");
        builder.AppendLine("it by its lookup of the issues that were there before, which names each earlier run whose list could");
        builder.AppendLine("not be read, whatever was looked for. A small one that stops a step or is critical is");
        builder.AppendLine("fixed at once, asking nobody, by its long-term solution, which its triage must give: where the fix");
        builder.AppendLine("begins, in the status, the report and their --json (blocking) the run says that it blocks the work,");
        builder.AppendLine("which step it holds and why, and the solution with its days, for as long as the run cannot go past");
        builder.AppendLine("that step; of a critical one that holds none, that it is critical and why (critical). So is one");
        builder.AppendLine("answered or listed before - by its solution, too, where a workaround was built, which then closes");
        builder.AppendLine("what that left - where a step then stops on it or one finds it critical; a question open about it says so and is");
        builder.AppendLine("withdrawn. The question says which step stands still for its answer: one whose own report said it");
        builder.AppendLine("cannot go on past the issue waits with what comes after it, whatever the triage found. Else it");
        builder.AppendLine("holds nothing but a create-agent step that says takesIssues, which waits");
        builder.AppendLine("until every issue is decided and its fix has ended or its plan is made, and files, as the work of");
        builder.AppendLine("the agent it makes, what each workaround built leaves open, where the repository keeps an anchor");
        builder.AppendLine("registry its files cite. An issue reported after it started, by a step that runs again or a handler");
        builder.AppendLine("beside it, is not in what it took; the run's records tell that one all the same, its triage's own");
        builder.AppendLine("what became of it and pre-existing-issues.jsonl what of it is still open, and a step whose issues are");
        builder.AppendLine("to be in it is named in its dependsOn. A run nobody watches stops paused on the question; answers, on");
        builder.AppendLine("the triage step or the workflow, gives one beforehand. Each commit, push and pull request after the");
        builder.AppendLine("step that says takesIssues waits as it does, for an issue met since. The recovery reads the triage's");
        builder.AppendLine("source.solution and source.size, source.approved (whether that solution was said yes to) and");
        builder.AppendLine("source.leaves (what a workaround chosen leaves unsolved) and source.filedAs (the id what one built");
        builder.AppendLine("before left was filed under), and source.builtBefore: what the fix it waited for, of the same");
        builder.AppendLine("issue for another step, or a workaround of it built already. A triage may also send");
        builder.AppendLine("a defect in code the run's change does not touch, that blocks nothing, to the run's next");
        builder.AppendLine("round - sized, by its files, what must be built and what measured first, in next-round.jsonl,");
        builder.AppendLine("which run.nextRound reads as the issues no work item has settled - as run.itemArms reads the arms the");
        builder.AppendLine("record of the work item it is read in names, as its newest closure check judged it - and every check whose list the");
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
        builder.AppendLine("made, whatever the run takes plan updates by, and next-round.jsonl says which item did; one that ends");
        builder.AppendLine("done with nothing committed - an item a person skipped - settles nothing, and the issue stays owed.");
        builder.AppendLine("It lists the rest, proven, with a title and a description, in the run's pre-existing-issues.jsonl,");
        builder.AppendLine("shown in the pull request's body and the handoff. Where a workflow has such a step, every other");
        builder.AppendLine("reasoning step");
        builder.AppendLine("names it, so no issue is lost; and each looks up, with search_issues, the issues the run holds -");
        builder.AppendLine("each one's id, what became of it, its title and where it is - and reports one again only where");
        builder.AppendLine("it stops its own work: no issue is pushed into its prompt, and no shipped prompt of such a step but the handoff's,");
        builder.AppendLine("which says the issues once at the run's end, reads them. The triage looks up those taken before");
        builder.AppendLine("its own, each marked where it may join it - being triaged, being fixed or fixed - and names by its");
        builder.AppendLine("id the one its issue repeats (duplicate, in duplicates) or whose root cause it shares (join, in");
        builder.AppendLine("joins) - only one taken before its own, or the step fails, so no two issues ever name each other,");
        builder.AppendLine("and of two raised together the later names the earlier. A duplicate is settled by what becomes of");
        builder.AppendLine("the issue it repeats - a step it stops runs again once that issue is settled, as a join's does -");
        builder.AppendLine("save where that issue's fix was done before the duplicate's issue was met: it did not hold, the");
        builder.AppendLine("triage's look marks it so, and an answer naming it a duplicate fails the step, for the issue is");
        builder.AppendLine("fixed again. A workaround a person chose is no such fix: a repeat of its issue is a duplicate.");
        builder.AppendLine("A step whose issue a person ignored or had planned was told to go on: it does not run again where");
        builder.AppendLine("that issue is fixed later all the same, under another title.");
        builder.AppendLine();
        builder.AppendLine("An issue sent to fix is the recovery's at once, its visit beside any other at work - save one a");
        builder.AppendLine("step of a visit of the recovery reported and that stops no step of a visit at work, which waits for that");
        builder.AppendLine("visit to end, for the recovery never calls itself, and one a visit at work fixes already for");
        builder.AppendLine("another step it stopped, which waits for that visit, or for the one it joined to - so one defect");
        builder.AppendLine("has one fix at a time: a visit");
        builder.AppendLine("that ended failed is at work until what its failure does is answered; the next it is retried as,");
        builder.AppendLine("or one more a person gives the issue at its bound, waits where another fixes the issue already,");
        builder.AppendLine("with the text of its answer, and the fixes of one issue are taken in the order their triages");
        builder.AppendLine("ended, whatever asked for each; one a plan update ended,");
        builder.AppendLine("in a work item it brought to rest, is over, and the fix that waited for it is taken; a step two");
        builder.AppendLine("issues stop runs again once, after both are settled. A fix that would mend another issue beside");
        builder.AppendLine("its own - one joined to it, or that repeats it - waits for a visit at work on that issue too,");
        builder.AppendLine("and takes its turn among the fixes of that issue by where its triage ended, whichever was asked");
        builder.AppendLine("for first.");
        builder.AppendLine("A visit of the recovery stays open while an issue stops a step of it: that issue is fixed beside");
        builder.AppendLine("it, and the step then goes on in its agent, so nothing of the stopped work is folded, committed");
        builder.AppendLine("or pushed before, and the issue it fixes is not told as fixed. Where two fixes wait for each other so, the step that closes the circle fails, and its");
        builder.AppendLine("onFailure decides: under pause a person is asked, and goOn stands in the place of retry: the");
        builder.AppendLine("step runs again, told so, and waits no more for that fix, which is made after it - nor does a later");
        builder.AppendLine("visit of the step while that fix is still to come.");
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
        builder.AppendLine("issue; the planner's prompts, the plan audit's and the self-audit's read the rule once, the workflow's text fixes");
        builder.AppendLine("(fixes.md), beside where they look up, with search_issues, the issues the run has taken -");
        builder.AppendLine("none of them is told them in its prompt; the handoff and the pull request's body, which say the");
        builder.AppendLine("issues once, at the run's end, read run.preExisting.");
        builder.AppendLine("run.preExisting says");
        builder.AppendLine("each issue in the order it was taken - the order its triage ended, a resume's as before it -");
        builder.AppendLine("and an always step starts once no issue's triage or fix is at work beside it, one the always");
        builder.AppendLine("phase raised among them, so what it is told of the issues is true when it is told; one that");
        builder.AppendLine("waits on a person is said as it stands. Once the main tree holds an issue's fix it is said");
        builder.AppendLine("'fixed in <commit> by agent <agent>, closed when the fix's last steps end', and without that");
        builder.AppendLine("last part once they have ended.");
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
        builder.AppendLine("the tests it runs as units, read by who wrote them. A list written out in the flow configuration");
        builder.AppendLine("is a person's: each unit is given as written after the invocation's filterArg, all joined into");
        builder.AppendLine("one value by its filterJoin - by '|' for ctest, dotnet test, dart test and each other runner");
        builder.AppendLine("'help config' names, and ':' for GoogleTest, where it declares none. An expression, read where");
        builder.AppendLine("the step starts, yields names - an agent's, a plan's or a check's: each is found as written in");
        builder.AppendLine("what each leg's runner lists after its own build, a unit's name or a test's, never read as a");
        builder.AppendLine("pattern and never given to the runner as text, so a name its listing does not hold runs");
        builder.AppendLine("nowhere, which the leg's line says, and a leg whose runner gives no exact choice runs whole,");
        builder.AppendLine("saying why. A filter that reads no unit runs no test, and the step ends skipped, saying its");
        builder.AppendLine("noTests. Its filterWhen switches the filter: where it");
        builder.AppendLine("reads false every test of its legs runs, as the shipped gate does where the run's input");
        builder.AppendLine("finalTests is all. Its affected keeps the units it runs in the run's affected-tests.jsonl");
        builder.AppendLine("under the key it fills, before the step runs - where its filterWhen reads false, that it runs");
        builder.AppendLine("every test of its legs, so the gate runs every leg whole for it, as a step under changes or");
        builder.AppendLine("both whose filterWhen reads false says under its work item, each leg it ran kept as that leg's");
        builder.AppendLine("whole choice: a later step under that key");
        builder.AppendLine("joins its units to them - a redo's and an undo's too, for an undo is still its work item's");
        builder.AppendLine("change - and one its when skips removes them, its own entry alone. An entry holds one owner's units,");
        builder.AppendLine("whichever step came first: a key another work item's entry holds - or one a step of no work item kept,");
        builder.AppendLine("where the step is of a work item, or the reverse - fails the step 12, naming both; so does a step under");
        builder.AppendLine("changes or both whose work item's own key another owner's step filled - a key spelled like a work item,");
        builder.AppendLine("items[0], is that item's own, whether the run has made the item yet or not - and a step whose check named units");
        builder.AppendLine("for its work item, or for itself where it is of none, under a key another owner's entry holds, none kept -");
        builder.AppendLine("where a plan update, a stop's drain or its time limit ends it in their own words, the refusal is said");
        builder.AppendLine("beside them, never in their place. That, and a result a step answered that is kept nowhere - its entry");
        builder.AppendLine("taken out while it ran, or its key another owner's since - is said with why beside the step's output, never");
        builder.AppendLine("in it, whatever ends the step once its runner has answered; and where its runner does not end within");
        builder.AppendLine($"{PointOfNoReturn.SafePauseDrain.TotalSeconds.ToString(CultureInfo.InvariantCulture)} s of a stop or of its time limit, what its answer would keep - a work item's choice, how a");
        builder.AppendLine("step's units came out, whatever a route-findings step's check names - is said kept nowhere, for no answer");
        builder.AppendLine("came, and one that comes later is not read: each on the attempt's own entry of the step's record");
        builder.AppendLine("(keptNowhere), each attempt's its own, and in the run's report. An entry is of the work item it was kept");
        builder.AppendLine("for as the run's steps read it now:");
        builder.AppendLine("where a later visit's work item could not be told from earlier ones, they are one item, the first the run");
        builder.AppendLine("made standing for them, and an entry any of them kept is that item's.");
        builder.AppendLine("The units a check named for a work item never join a filter: its");
        builder.AppendLine("steps under changes or both and the gate find them by name. A check is a review's finding, or an");
        builder.AppendLine("audit that says namesTests: the plan's, whose names join an item as its first test step starts, or");
        builder.AppendLine("run at the next gate where the item is built already,");
        builder.AppendLine("or the self-audit, whose names run at the next gate. run.affectedTests reads every unit");
        builder.AppendLine("kept, each once, with who gave it: a name as its text, a filter a person wrote as");
        builder.AppendLine("{\"filter\": text}, and a step under a key that ran every test of its legs as {\"unknown\": text},");
        builder.AppendLine("saying why, for which a step's filter that reads it runs every leg whole too, though the entry is");
        builder.AppendLine("removed since: the record keeps every why it said for the run's whole life, and an object saying one");
        builder.AppendLine("it never said fails the step 12. A step's filter");
        builder.AppendLine("that reads one back gives its runner the filter as written,");
        builder.AppendLine("never looked up as a name, and finds each name in the listing; an object holding a filter no");
        builder.AppendLine("person wrote fails the step 12, so an agent's text never becomes a runner's filter. The shipped verify steps take their");
        builder.AppendLine("filterFrom from the implementation workflow's input affectedFrom - changes, its default, named");
        builder.AppendLine("or both; a later round's items, a remedy's and a way to split tests' always both - and its");
        builder.AppendLine("gate says filterFrom items.");
        builder.AppendLine();
        AppendWrapped(
            builder,
            $"A test step's filterFrom says where its units come from - {ReportText.Listed([.. WorkflowStep.FilterFromWords, "a template that fills to one"], "or")}: named, the default, its filter; changes, what its work item's own changes affect, "
            + "found from the run's codebase graph and chosen by each leg's runner after its own build: each test whose code comes, by references its language binds, to what "
            + "changed - a change being one of the code itself, told declaration by declaration by its own tokens and by what its references bind to, "
            + "so a comment, layout, a using nothing binds by and code moved as it was change nothing -; what the graph could not read or bind is said and chooses none, but where the file changed or its project is bound to nothing, when every test of its projects runs, and a test that comes to the change another way - it starts the program, reads a file by its path, finds it by reflection - is to be named; both, those and its filter together - a list as written given each leg's runner in a listing of its own, "
            + "whose units run beside what the changes chose, and an expression's names named for the item; items, what the "
            + "run's work items kept, "
            + "leg by leg. changes and both work in an agent some step of the flow writes the tree of, in a flow that graphs "
            + "the codebase, and changes gives no filter. Such a step asks before any of its legs runs, keeping the ask in its "
            + $"directory ({OrchestratorLayout.AffectedAskFileName}); it ends skipped, saying its noTests, without building or "
            + "listing, where its item's changes reach no test, no unit is named for it and each leg's runner can choose - a leg "
            + "whose runner no shard way serves runs whole, and one of ctest's is built and asked which of its tests runs what changed - a unit no "
            + "test the graph knows is held by runs where every test does: a leg run whole, and CI; and what each "
            + "leg chose is kept under "
            + $"its item in {OrchestratorLayout.AffectedTestsFileName}, never smaller - a unit once chosen stays, a leg once run "
            + "whole stays whole, and a leg the newest visit did not choose on owed again until a later one does - and a step "
            + "of no work item runs every test, saying why. The test service runs nothing of a leg given an ask that selects "
            + "nothing, wherever it is asked: a step, the test command, the proof of affected tests. items gives no filter and "
            + "no affected: each leg runs the units the items kept on it, found by their names in what its runner lists after "
            + "its build, the names given every leg - those an expression of a step's filter read, those named for an item - "
            + "found in it as an item step finds the units named for it: as written, a unit's name or a test's, never read as a "
            + "pattern - and the units its runner lists under every filter a step's list wrote out, given it as written in a "
            + "listing of its own; all of them given as a shard of them is and never as the runner's filter; every test where "
            + "an item ran it whole, kept no choice on it, or "
            + "owes it one for its newest changes, or where an "
            + "item's step ran every test of its legs - its filter read that which tests it reads is not known, its filterWhen "
            + "read false, whatever its filterFrom, or it gave no filter - its line says which and why - and none "
            + "where nothing was kept for it; a "
            + "unit kept that its runner lists no more ran nowhere, which its line says. run.affectedTests holds no leg an "
            + "item ran whole, so a filter that reads it - itself, through an input of a used workflow that its use's with "
            + "fills with it, or through an output a used workflow declares from it, or a list a block gathers of such an "
            + "output - is refused in a flow with a step that may choose by changes; and "
            + "for an entry whose step ran every test of its legs it holds an object that says under unknown why which tests it "
            + "selects is not known, and a "
            + "step whose filter yields one runs every leg whole, whatever its filterFrom, its line saying which and why, never "
            + "skipped as naming no test - one that keeps its units under affected keeps each such why with them, so items runs "
            + "every leg whole for it too and run.affectedTests says it again, though the entry whose units it read is removed "
            + "later; any other "
            + "expression that decides what runs - "
            + "a forEach, a when, a filterWhen, a "
            + "repeat's until or blocking, a preAnswer's when - and reads run.affectedTests, itself or through such an input "
            + "or output, is refused, for none can run "
            + "whole where it is not known. "
            + $"run.{WorkflowExpressions.LaterFilterFrom} is {WorkflowStep.FilterFromBoth} past the first iteration of the "
            + "nearest loop it is read in, and absent elsewhere, so a later round's work, given by a check of the round "
            + $"before, is given both by 'run.{WorkflowExpressions.LaterFilterFrom} ?? input.affectedFrom'.");
        builder.AppendLine();
        AppendWrapped(
            builder,
            "A test step of a work item proves each red leg before it answers, with no model and no key to turn it off: each "
            + "test its run reported red - or the leg itself, where its run named none, run again as that run ran it, its build "
            + "where it failed at its build - runs again in the same tree on the build its run made, then once in a copy of that "
            + "tree with every change still in it, which holds no file git ignores: a test not red there as it was in its tree is "
            + "told nothing by the copy, nobody is blamed for it, and its why says so. It then runs twice in "
            + "that copy with the item's own changes taken out ('help space'), built there, then on that build; a build is built "
            + "there once. Each red test gets one verdict - own, passed without them twice, or built without them; before, red "
            + "without them too, twice, or its build failed there with the same first error, its code in its file or, where it has none, its message; changing, a "
            + "result that changes from run to run; untold, saying why it could not be told, as where nothing of the item's "
            + "changes is in the tree, or the copy's build fails with another first error - and an owner only where it is proved: "
            + "the item, where all that was taken out is known to be its own; or, for a test red before its changes, the one other "
            + "work item whose own record selected it, whose folded changes alone, taken out, made it pass twice, and whose "
            + "changes alone - every other work item's folded changes taken out, the item's own too - make it red. Where they do "
            + "not, the test needs another's changes as well: each other work item whose folded changes the tree may hold is "
            + "tried, and every item it needs is named with it; where two or more are needed, none is named alone, for it is red "
            + "only with their changes together. A test red by its time limit alone counts only once it was red with less beside it: "
            + "it is run with the red tests alone and then, red by its limit again, with none but those that were too; passed there, its "
            + "verdict is load, no finding of the code. Each red entry's tests says each verdict but a before that is not in the item's way, whose tests are counted (olderTests) "
            + "and in no row, digest or first problem of the entry, so a mend is handed the item's own reds alone; the step keeps the proof in its "
            + $"directory ({OrchestratorLayout.ProofFileName}, each run's ledger under {OrchestratorLayout.ProofDirectoryName}/), "
            + "which names every one, and run.red says each after its leg, the older ones by their number. A leg whose every red test is before or load fails nothing, as failOn never holds "
            + "one: the step ends done, its output's passed false, its red said - unless its run may have failed beyond them, "
            + "as its entry's beyond says why ('help legs'), and then it fails as any red leg does. So does a leg that holds "
            + "an older failure that blocks the item: its build, whoever broke it, for no test ran there, or a test the step's own filter "
            + "names. older lists each, with the work items whose folded changes broke it, and onlyOlder says whether they are all that "
            + "fails the step: a reason step that answers it and names an onPreExisting has each reported by the engine as an issue that "
            + "stops it, asks no agent where they are all, and runs again once they are fixed, each once however many items meet it. A test the "
            + "step's own names chose is asked of the item's own agent first, and is reported once that agent says its cause is not the item's; "
            + "another item that names the same test waits for that one's work to be folded. A visit the engine answers itself counts for none "
            + "of the handler's maxVisits. A fix has a step's tests run again without its agent once: red of the same failure still, the worktree "
            + "having taken nothing in since, the agent is asked, and source.leftOut says that it was not brought up to date, and why. It costs one more run of what is red in the "
            + "tree, one in the copy with every change still in it, a build of the copy - incremental after the first - and two runs there, for each other item tried a view, a "
            + "build and two runs, and where items are needed one more of each for their changes alone, and for each other item "
            + "tried for a test they alone do not make red; the step holds its tree until it is done.");
        builder.AppendLine();
        AppendWrapped(
            builder,
            "A test step of no work item - the gate - proves its red legs too: each red test runs again in the same tree, and one "
            + "red again there is red, never before, so its leg fails as it would. It names every work item whose own record "
            + "selected it, with how the test came out in that item's own run - each item's test step keeps, under its item in "
            + "the run's affected tests, how each unit it ran came out, each red test with its verdict - one no unit it ran holds "
            + "kept once for the run, red in every result of it - the newest kept - and "
            + "says it is red only in the combined code where each of them passed it in its own run - a test of a unit, or of a leg "
            + "run whole, that passed there, or was red there by other tests alone, told by how the test itself came out, as that run's "
            + "reports said it, which an item's own "
            + "run keeps whatever it chose: skipped where they said it did not run, "
            + "and not known where they do not say it ran, selectedBy's why saying why, never passed from its unit's pass nor red from its unit's red - or that no work item "
            + "selected it; a name an item gives every leg selects what a listing of the leg found it to be, a unit's name or a "
            + "test's - the item's own listing of the leg where it kept one, else the gate's own, where the red test's unit's own "
            + "name is that unit - and a test no listing ties to it says whose choices of its leg's units could not be matched to "
            + "it - each item whose own listing of the leg chose units of it, where no run's listing named the test's unit, or "
            + "that kept no listing of the leg and gives names every leg the gate's listing did not find or, for such a test, "
            + "found units for, which may hold it - never that no work item selected it, and a leg whose one red test is itself "
            + "says so of each item of the second kind; a test only a filter given its runner as written, listing nothing, could have selected is selected by it "
            + "where that run reported the test - skipped in its own run where its reports said it did not run, never passed, and as "
            + "that run came out where it came out neither passed nor red - by no "
            + "work item where its reports name every test it ran and not this one, and "
            + "only where they may not is whether it did said not to be known, saying why. Who may have selected a red test, though whether they did is not known - "
            + "a choice no listing ties "
            + "it to, a filter whose reports may not name every test - is said of it by one rule: in place of who broke it where no item "
            + "selected it, after them where items did, and it is red only in the combined code only where each of them kept runs of its "
            + "leg that each passed, or were red by other tests alone, the test passing in each that ran it - its reports naming it as one "
            + "that ran - and some run naming "
            + "it - the leg itself, where it is the one red test, passing in each - for not known is no pass. Each of them whose folded changes the tree holds is tried as at an item's step, without them in the copy of "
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
            + $"'{OrchestrationRules.GeneratedAgentPrefix}' and a number that grows to the maxInstances that govern the "
            + "steps making one - the workflow's own, and that of a use that declares one for its steps, together - and one past it, "
            + "for a run whose own name is one of those passes over it, fit "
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
        builder.AppendLine($"What every step that runs takes, beyond the common keys - every typed step but {ReportText.Listed(WorkflowStepTypes.All.Where(type => type.Asks).Select(type => type.Type), "and")},");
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
            + "hasLegs and legCount, every declared leg; legs, each of them with its system, processor, config, sanitizer, project and toolchain; anchors, a citation root that names something once read, as "
            + "check-anchor-citations reads them; issueTools, in words a prompt gives, how the run's agents change the issues kept for "
            + "later: the steps that say filesIssues, and each of their tools with what it takes; "
            + "ciConfigured, ci.legJobPattern, ci.buildStep and ci.testStep each set and a base branch on a forge to read CI on; hasMutations, "
            + "mutations.registry naming a file in the tree; tests, for each leg that tests, its name, the program, the filter's "
            + "option and the exclusions its test invocation applies on the leg's operating system (exclude, remoteExcludes; where "
            + "ctest is given -LE more than once, a test is left out only where it matches every one); "
            + "unsharded, each way to split tests ('help shards') that a test step of the run's workflow needs for its shards and "
            + "nothing gives, as {leg, legs, program, shards}: the first leg asked for that needs it, every leg that would use it, "
            + "what runs their tests and the most shards any step asks of them; "
            + "dirtyPaths, every path git status names; openAgents, each agent that counts against its run's open-agent limit, of every orchestrator of the "
            + "repository, as {run, agent}, a run whose agents cannot be read as {run, unreadable} with why; inFlight, who holds the main tree now, each as a held-now line says it; and itemSizes, what each "
            + "work item of the newest earlier run that built any really took, a line each: the files and lines its folds changed, the "
            + "tests its plan named, and the conversations of each step of it that took more than one, or filled most of its model's "
            + "context - what the shipped planner sizes its items by, as a plan update does by {update.work}, which says the same of this run's own. "
            + "graphify-codebase syncs the run's one codebase graph with the main checkout, reading only what changed, and answers "
            + "what it kept, read, reused and removed and what it could not read ('help codebase-graph'). "
            + "validate-plan checks the work items its items yields and answers ok, problems, the items and existingTests - the test units the items name that are there before any is built, every one but those an item lists in newTests - with submodules, each the items change, the repository its branch is pushed to and where ssh takes that push where the address does not say it (path, repository, ssh), which the plan's approval shows - never a failure. Where something you alone can put right keeps the run from changing one - it is not here, stands at another commit, has no remote or one of more than one repository, or its remote cannot be reached, takes no push from you or names no default branch - the check asks you (submoduleKept): retry, once it is put right, without, which makes it a problem of the plan, or abort ('help orchestrator'); at "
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
            + "each class giving the searches that found its sites, its universe answering each axis in one of the two ways an axis "
            + "is answered - values with where they are declared and no why, or no value with why and nothing declared - and "
            + "holding no count of its cells, its size the counts of the values of its axes that apply as factors (kinds 2 x tiers "
            + "3), the plan's schema holding in the step that answers it "
            + "that it answers every axis, in the one shape of an axis, and refusing a cells it does not name - and "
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
            + "opens it refuses them, but those the updates owe or the pieces place and, of a round that opens again, its own "
            + "items, which it makes anew - so the planner is told within its own "
            + "step what the round still wants: a changed or a removed piece may name any item of "
            + "it, a removed one taking it out of that list, and the planner is shown each among the run's work, not begun. One whose items yield no list, or whose scope yields neither a list nor nothing, "
            + "fails, as a definition that does not hold does. Where its items read the output of a reason step of its own "
            + "scope - by the step's name, through latest of the work that step goes on with, or through previous in the "
            + "iteration after - the same rules, with what it would be handed then, hold that step's answer as it is given, and "
            + "what they find goes back to the agent in its own conversation until it answers clean or gives again what it was "
            + "sent back with: a problem the planner can put right costs no planning iteration, and the check, run after it as "
            + "before, records and gates what is still wrong. "
            + "create-agent makes the agent the engine named for it - a<N>, one past the "
            + "highest the run's agent directories and step records hold, never given twice, the run's own name passed over - for the model of the first reason "
            + "step that works in it, or the default tier's first model where none does, or, where there is none, that of the first "
            + "reason step of its workflow that names the same definition, both written to the step's record before "
            + "the agent is made. Run again, it reads the agent first: none, it is made; whole, it is done; made part way with its "
            + "worktree's commit recorded, its seeding is finished; made part way without it, it is deleted, and closed - its "
            + "removal begun - its removal is finished; that, or deleted, the name is spent and the step fails, its next attempt "
            + "named anew. reason works the step's agent: the one its in names or the work it goes on with (resume), or - where it "
            + "names neither - the engine's own read-only agent, made before the step runs and deleted once no step can go on with "
            + "its work, and at the latest as the run ends done, but for one whose tree then holds a commit or an uncommitted file, which is kept and named among what is left for a person, the run's exit code its own - a run that failed, paused or was stopped keeps it - its tree removed and nothing folded: a tree of its own, made as every agent's is, which the start of every "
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
            + "client - a side-task's agent alike, over the main tree - among them the measure tool: one call takes a leg, the "
            + "tests to run - each exactly as list_tests gives it, a unit's name or a test's, never a runner's filter: a test's "
            + "runs that test alone where the leg's runner can be given one, else the unit that holds it; and every test of the leg where it names none - and the cell of a universe being "
            + "measured, runs those tests of that leg, built as its own configuration declares, through the test service as a "
            + "test step's legs are run, in the agent's worktree "
            + "where it has one - an agent that only reads measures its own tree, at the main checkout's HEAD or the commit its step "
            + "names - and in a local copy "
            + "of the main tree where it does not, under the agents' isolation and the step's "
            + "own record of what its legs start, and answers what they showed, each test named judged by how it came out itself, "
            + "as its reports say - passed where the leg passed and each test named ran, failed where its build failed or a test "
            + "named came out red (a unit's name red where a test of it is; any test of the leg where it names none), and "
            + "unmeasured with why for anything else: a "
            + "leg refused by another run's lock, skipped, stopped, a name the leg's listing does not hold or one whose tests its "
            + "runner runs none of - each such name said once, in detail as the leg's line says it, the reason naming list_tests - "
            + "a leg that passed where a test named did not run, its "
            + "reports saying it skipped or disabled, or where no report names it, each such name said, a leg that failed where its "
            + "reports name none of the tests named red - each that passed, did not run or no report names said, with the tests "
            + "they name red and its red entry - a leg whose runner takes no tests by name - refused before the build where its "
            + "test command is known then, nothing run, with the reason alone (no verdict, no red entry), and failed with its red "
            + "entry, for it ran none of what it was asked, only where that is met after the build - a leg that failed because it "
            + "could not list its tests to find those named, with its red entry, "
            + "a leg not declared - the verdict as the ledger spells it, a failed "
            + "leg's red entry as a leg step hands it - the phase, the digest of what it printed with the lines it does not hold, "
            + "its log by its path where the agent may open it, else by the id read_result gives it by - a log its roots do not hold among them - or by nothing where its policy keeps it from the log, its last lines told beside the digest all the same - as where the log, named, does not read - all the lines of a log no longer than they are - and an item of the root's rows given whole, with the log's lines it was read from where it names them, or why not, by read_result with the item and the id the entry gives once: its log, where that is an id, else its read, beside a digest whose log is a path or is not named - and the same entry of a leg that neither passed nor failed, as unpassed - "
            + "with the run's directory and the call's own records (measures/<call id>/ "
            + "of the step's directory: the ledger, and what the call answered, which is what class-closure reads of what it "
            + "measured); the call is a tool call of the step's stored stream, and the number its answer gives as call is what a closure record cites it by. "
            + "Beside it, list_tests lists a leg's tests: the leg built as a measure call builds it and its runner asked for what it "
            + "lists of that build through the test service, none of its tests run - on a host's leg, by the host - each unit "
            + "answered with the names its tests are listed by and, as off, those its runner runs none of (skipped or disabled, or "
            + "run only where that is asked for), a member and a name to a line so a page of a long listing holds "
            + "each name whole, and a leg whose runner no shard strategy lists, or whose build or listing failed, answered why, a "
            + "failed build's or listing's red entry as measure gives it, its records in listings/<call id>/ of the step's "
            + "directory. A leg the run listed on a tree that held the same - the same commit, with the same changes - is answered from that listing and nothing is built, two calls at once making it once; and a call that gives a name, or part of one, is answered the units and tests that hold it alone. Beside them, "
            + "build_leg builds the legs a call names through the build service as a build step builds them, and - "
            + "where the repository declares runners - run_runner runs one through the runner service as a run step runs it, "
            + "on the legs and with the values of its action's inputs the call gives, never a command of the agent's; a runner "
            + "that writes the tree runs in the agent's tree itself, and is refused where the agent writes no file, where its "
            + "step's writes narrow what it writes, and where it has no tree of its own. Each answers what a leg step of the same "
            + "work answers, with the run's own summary and the isolation it ran under, and keeps its records in builds/<call id>/ "
            + "or runner-runs/<call id>/ of the step's directory; each leg tool's call asks the machine's queue at the run's "
            + "priority - a side-task's at the least, for it belongs to no run, its legs holding the main tree's write lock once "
            + "each that works in it is admitted, for its work, never while it waits for its slot - runs nothing where "
            + "agentPolicy.isolation is "
            + "required and this machine has none, refuses a call "
            + "holding a secret of the run or selecting a leg that acts on another worktree, which no check looked at, and runs "
            + "nothing while the agent's tree's .harness-config differs from its HEAD - "
            + "an action file the agent wrote there, a configuration it changed - answering with each file to commit or revert, "
            + "for each reads that directory as HEAD holds it: each path of it a run_runner call's step or a test leg's runner "
            + "starts, starts in or names - whole, begun by a directory's name inside a word, or relative to where a step that "
            + "starts in the tree starts, as one that starts in that directory reads it there by itself - and each a runner's or "
            + "its step's env value, a test leg's env value, a value of the leg's host's env still as configured (handed to its build, "
            + "its test leg's runner and its runner's steps alike) or a CMake toolchain's file names, is read as that commit holds it, an input's value as it is given, "
            + "every other word - an address, an option, a path anywhere else - exactly as written, a place the tool writes or "
            + "keeps there ({stepBuild} and its siblings, a run's records, a test leg's results) as the tree's - and one a link of "
            + "the commit leads a path to, as the place that link leads to in the tree - and a build's other words, which take no "
            + "name in braces, as they name the tree; a commit whose config.json "
            + "the reader refuses, that holds none, or that holds it as a link, refuses the call, naming the "
            + "commit's file (a link in its own words), and at the offer every runner with an action; and a refusal of what "
            + "was read from the commit "
            + "names the commit's file as <commit>:<path>, never the run's copy of it - one for each address of that directory - a digest of what it holds and of the build of the tool that writes it - kept in the run's own place, written once and read by every call whose commit holds it, so a build is handed one path while the directory is unchanged, its files read-only, so no one edits it, and handed to no step - read by the tool, and by a build it hands a CMake toolchain's file or a value of its host's env there; a step or a test leg's runner whose program, start, word or env value lies in that directory started at, in and handed a copy of its own for the call, made from what the commit wrote, in the call's records, so no call's writes there reach another's. A failed "
            + "agent is tried again on its model - the step's retries, absent the workflow's maxRetries, waiting its backoffSeconds, "
            + "absent the workflow's, twice as long before each later try - and then on each model of its order; a run that ended "
            + "on a key the provider refused moves to the next key at once, with no wait, and the run's pause ends the wait "
            + "before a try and begins no launch after a try ended, whether that try began one or not, the step handed off with no "
            + "handoff, saying so; what its agents "
            + "assumed without asking is kept, read as the step's own assumptions fact and named in the run's. Where the step may "
            + "ask (ask) its agent's questions pause it - askRounds times in one attempt, the answer or decide going on in the same "
            + "attempt as the agent's next message; a limit of its own (turns, budget, a truncated answer, a full context) asks, "
            + "more offered only where a stored conversation of the attempt can be handed, and compact for a full context goes on "
            + "from the engine's reduction of it, the attempt's bounds counting still - answered beforehand with while: progress, "
            + "in the place of times, as long as the last conversation came further than those before it: its tree is one none of them began on, "
            + "or it read lines of a file or a symbol none before it had, as the engine measures it, never by the agent's own word; the first that did "
            + "not is asked, saying so -; every account at a limit, and a provider's "
            + "service failing past the client's own tries, pause the run safely, and the resume runs that very step. What a "
            + "step spends is charged to the run's budget turn by turn as its agent works - every token of every kind, and its "
            + "cost at the configuration's prices for the model serving it. No reason step under way is cut for the budget: a step is bounded by its own agent's maxBudgetUsd alone, and the run asks before it starts one more. It asks where the reserve is reached, and where what is left cannot carry the step that starts next - by what the dearest instance of that very step came to in this run, what those under way may still come to taken off -; nothing starts beside the reason steps under way then, and the question is asked as the last of them ends. It names the step, what the dearest like it came to and what is left, or says that no like step was measured in this run, so that what it will come to is not known. A yes allows each amount once again and starts that step. A turn whose cost "
            + "could not be counted leaves the run's dollars known only as at least what was counted: status, the report, "
            + "flow.json and every --json say so, uncounted beside usd naming why. So does an answer that a stop, a time limit or "
            + "a crash cut before its provider had said all it used: what was said of it is counted, and nobody is asked for the "
            + "rest, which is that one answer's at most. What Claude Code asks of another model beside its agent is counted at "
            + "that model's price, and nobody is asked for one it has none of. In a run budgeted in dollars a turn no price counts "
            + "reaches the run's reserve for the grant that stands, so the run asks, and a grant of more lets it go "
            + "on. A safe pause asks each reason step still at "
            + "work for its handoff in its own conversation, all at once - one whose runner has answered already is left to that "
            + "answer - and waits for the agent's answer within the "
            + "workflow's handoffSeconds; an agent that has not answered by then is ended, and its step is recorded stopped, "
            + $"saying so, where its runner does not end within {PointOfNoReturn.SafePauseDrain.TotalSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture)} s of that. Where an "
            + "agent gave no handoff of its own - a limit ended its run, a crash cut the attempt off, its handoff turn passed its "
            + "bound or failed - the engine writes one from the stored stream of the step, its first line saying why: where the work "
            + "stood as the agent last kept it (keep_standing), the files the attempt wrote, every command and leg tool call it ran and how each ended, its last messages word for word, and the steps before it "
            + "that left notes, named by step. A pause "
            + "step asks and asks only: the engine fills its question as a template is filled, the questions an upstream step "
            + "wrote (questions) shown under it - each in the shape of a question, one that recommends outside its own choices "
            + "shown as it is with a line under it saying so - and the step's answer answers them together. What the person "
            + "gave the run answers first, where they gave it: the first preAnswer whose when holds answers at once, as a "
            + "configured answer would, and an entry that quotes words holds only where they are not empty and stand in the "
            + "input they are said to be of, every run of white space compared as one space - reported words the input does "
            + "not hold answer nothing, the record says so, and the person is asked. A resume gives it to a question that "
            + "stands open with no answer. Every question the engine raises is "
            + "recommended before a person is asked it, but the budget's own, so every workflow a run is started of names an advisor - validate-workflow "
            + "and a run's start refuse one that names none, naming the block init writes as the fix. "
            + "What an advisor sees: the run's records and its legs' logs, always, and one tree of the repository - the asking step's "
            + "agent's; for a step that works in none, and for the run's own question, a copy of the main tree's HEAD, with no "
            + "uncommitted work in it, a person's or folded and not committed yet, the advisor told the commit it reads and the names of the files that "
            + "hold such work and that it may read, the others counted; and for a commit step alone, whose question is about that very change, the live main checkout, a fold "
            + "that is to begin waiting for that one advice, one already at work not waited for. Where the copy cannot be made, or the disk has no room for "
            + "it beside what admission.minFreeGiB leaves free, nothing waits: it has the records and the logs, is told to say so, and a warning says why. "
            + $"What an advisor tests: where the repository declares legs, it can ask for a tree to test in ({Agents.Runtime.AgentTools.RequestTestTree}) and then list a leg's tests and run them, "
            + "and nothing else - of the commit it reads, in a worktree of its own that is gone once it ends, or, of an agent's tree or a commit step's main checkout, of that tree "
            + "with its changes in no commit, in the leg's own copy. Where the disk has no room yet it waits, in no seat and outside its time, the question saying why; an answer ends it. "
            + "The recommendation says which tests it ran, on which code and what each came to, by the harness's records, or that it ran none. "
            + "The orchestrator's advisor is one reason step that only reads, run in "
            + "the place the asking step works in with its records and its own conversations under advice/<n>/ of the asking "
            + "step's own directory, numbered after those already there, a red step's entry, or a part of one, that its prompt "
            + "says by the question, an input or {run.leftover} told it as its own policy lets it read the entry's log, as a "
            + "reason step's prompt says one, its answer held to the engine's own schema - one of "
            + "the question's answers, with a text where that answer takes one - bounded by its own definition alone (maxTurns, "
            + "maxBudgetUsd, maxMinutes), never by what is left of the run's budget, and retried as every agent; past the budget's reserve no question is advised until a person allows more - it says so, may be answered as it is, and is advised once more is allowed; the advisor of a pause step's question is asked once the question has stood a minute with no answer - a person is awaited there, and one who is there answers within seconds, before a recommendation is worth paying for - and at once where the run pauses, or a person types an idea or asks for a plan; the question is open while the advice runs - an answer ends "
            + "the asking, the question saying so, and the step that asked starts again only once the engine has read that "
            + "the advice's runner ended, or has let the advice go where that runner outlived the wait a stop's drain gives a "
            + "runner, its end not read yet - what it spent still counted where its end reaches the engine, its session's way out among it; a pause never ends it - it finishes as a machine step the pause leaves running does, the session waiting "
            + "for it, and its recommendation is kept, so a resume that comes back to a pause pays for it once - and a stop "
            + "ends it, one once the pause is complete among them, which starts no advice after it either, the question saying "
            + "the recommendation is sought at the resume, which seeks it, unless the advice it ended still returns its "
            + "recommendation, which the question keeps so the resume never pays for it again - the "
            + "recommendation written to the question with who gave it and where its records are, and none obtained said "
            + "so, a bar or an advisor's prompt that could not be read where the question was raised among the reasons; what every advice spent, an ended one's among them, is "
            + "counted against the run's budget as it is taken, an advice that spends the run to its reserve pausing it at "
            + "once, and one taken while the run pauses already asking no second pause; and an advisor that obtains none - it failed past its retries among the "
            + "reasons - leaves the question saying why, and the person is asked all the same. A question raised while the run "
            + "is pausing says its recommendation is deferred, and once the pause is complete - whatever asked for it - every "
            + "open question still owing its recommendation is advised before the session ends. The budget's own question asks "
            + "whether to spend more, so no advisor is asked about it: it says so, and is put to the person as it is; an idea a person types meanwhile, to it or to another, is weighed, the answer saying first that this costs beyond the budget. "
            + "The advisor is not asked where the recommendation is there "
            + "already: an agent's own questions carry theirs within them - a step's own agent's, and a pause step's that shows an upstream step's questions - "
            + $"the engine gives its own to {FlowQuestions.BuildOutputs}, {FlowQuestions.CompilerId}, {FlowQuestions.Submodule}, {FlowQuestions.SubmoduleKept}, {FlowQuestions.PathTooLong}, {FlowQuestions.LaunchElsewhere} and the failure of a step the configuration is to put right, "
            + $"a {FlowQuestions.Disagreement} has that of the step that judged it, and an {FlowQuestions.OlderIssue} that of its triage, its best solution with its days; "
            + "nor is it asked where the run's input or its configuration answers, which no person is asked. "
            + "A question has a type. yesNo asks whether one thing is done, and is answered yes or no, each saying what it does: "
            + "the run's budget (runBudget), a redirect that would leave agents open (openAgents), a compiler CMake found "
            + "(compilerId), a submodule no person approved (submodule), a pause step that says questionType: yesNo, whose options are then yes and no, and an agent's "
            + "one question of that type. how asks how to go on, and is answered by one of its ways: every other. "
            + "A pause step's question says a list or an object a name in it reads in plain words, never as JSON: numbered lines where the name ends its line, and the items one after the other within a sentence; {run.leftover} is each loop there, with what it left. "
            + "A pause step's options that anotherRound names have the loop around it go round once more, past its bound too, with no "
            + "question of the bound: one round for the question, whatever its answer is changed to. Only a person's word does that, so "
            + "the step says person: true, and no pre-answer gives one of them; an answer that ended the loop is not changed to one. "
            + "Those endsTheLoop names end the loop the step is directly in as it stands, its until false: what its leftover names is what it left. The shipped flow asks so where a round's last check is red "
            + "and its audit names nothing that would mend it: what is red, its logs and what was tried are shown, no agent works on "
            + "meanwhile, and the person's words become the work of a further round. "
            + "A pause step's options that approves names let the run change each submodule its submodules yields - a plan check's - and its question ends with each, the repository it is and where ssh takes its push. "
            + "Only a person's answer does that: one the run's input or its configuration gives approves none. "
            + "What is recommended is the best solution for the long term, never a workaround, and an answer that makes work says "
            + "how many of a person's working days it takes (days). A question about something to put right - a step's failure, a "
            + "bound a loop, a handler or the recovery met, what kept a fold from applying - offers fix, which carries the solution out: "
            + "fix alone the one recommended, with --text your own. An agent's step starts over told it at its prompt's end - save a triage's, whose issue is fixed by it, no agent asked of it again; a loop goes round once more "
            + "and a handler runs once more, their agents told it; any other step's failure goes to the recovery with it, whatever "
            + "the step's onFailure, past maxVisits too where a visit of the recovery itself failed, and the step runs again. Where "
            + "nothing could carry one out - no agent works there, no recovery reaches the step, it is one of the recovery's own or runs at the run's "
            + "end, or what is missing is config.json's to say - fix is not offered, and the question says why. No workflow's answers give fix, save to an older issue, whose solution is there already. "
            + "One quick win may stand beside it where a sensible one "
            + "exists, as an answer of its own, workaround: said to be a workaround, with its days and what it leaves "
            + "unsolved, never what is recommended; chosen, the run goes on by it as by the solution, and its report says "
            + "what it left unsolved. Where the workflow has a step that says raised: plan, plan is an answer of every question "
            + "that asks how something is put right or decided - a failure, a bound of a loop, a mending step or the recovery, what "
            + "a fold met, an agent's own question, a pause step: a fix plan is made of the solution recommended, or of the one "
            + "the text gives, no code changed, and the question stays open, names the plan's file, and is decided by any of its "
            + "other answers, fix alone carrying out what was planned, its agents given the plan. An older issue that stops the "
            + "step that makes it stops the plan too: once fixed the step runs again, and the plan of that run is given, never "
            + "the half made before. Asked for while the advisor still looks, the plan waits for what it recommends. A question of a "
            + "limit, of the checks or of what a build makes takes none, nor does a yesNo one. answers that say plan in a "
            + "workflow with no such step are refused, and so is such a step whose schema does not require "
            + $"{ReportText.Listed(WorkflowStep.PlanMembers, "and")} as text, which the plan is made of. "
            + "The last answer of every question is idea, the person's own words: answer-orchestrator "
            + "<run> --text \"...\" with no answer gives it. The advisor weighs it - of a person's disagreement with a work item, "
            + "the step that plans an update - over the code and the run's record: one "
            + "that holds and that an answer carries out is that answer, with the text it takes, and the run goes on by it; "
            + "one something read contradicts, and one that is not clear, is said so, with why and where that is shown, and "
            + "the question is asked again with the recommendation, the answers and the estimates it had. A fact only the "
            + "person knows is theirs to say. Every idea stays on the question with what was said of it, for the person and for "
            + "the advisor weighing the next. The question stays open while an idea is weighed, and any other answer to it is "
            + "taken; one typed while its recommendation is sought is weighed after that, and one typed while the run "
            + "pauses, once the pause is complete - but one typed to a person's disagreement with a work item waits for "
            + "resume-orchestrator, for a paused run plans nothing; one a stop left waiting, by the next session, resume-orchestrator the "
            + "question's next step then. An agent's own question is handed what the idea became, and the person's "
            + "words as they stand where they could not be weighed. A session a stop or a crash cut off is taken up again: an advisor "
            + "that had answered is not asked twice, and one cut off before it answered is asked again, each asking's cost "
            + "said on the question (askings). A pause step's options are never spelled idea, workaround or plan. "
            + "A person answers a question "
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
            + "typed - its root: the counts, the first error whole by its id - its stack rendered to the frames inside the tree, its log's "
            + "line range one read away - and one short row for every other item the digest holds, none left out: each diagnostic, each "
            + "test failure and each line no parser held, with its id (d1, f1, u1), its kind, its one line and its log range, each "
            + "fact once - a row's line saying no kind again, the first's facts each a member of its own and its message alone its "
            + "line - a count of none and an empty list left out, the entry whole in the prompt that reads it; every line "
            + "reaching a model once and none out of its reach: where the digest holds an error or a failure and the phase's log "
            + "is one read away, every line no parser held is a row of it and the entry's tail holds none, "
            + "and otherwise - it holds neither, no log of the phase is on this machine, or the log, named, does not open or read - the tail holds the phase's last lines "
            + "whole and the digest's rows of lines no parser held are those the tail does not say - and where the digest was read from that log "
            + "alone, what an entry hands never costs more than the log: where the root, alone or beside the tail, would cost "
            + "more than the whole log, the whole log goes alone in tail, every line once, and no digest - never in the place of a "
            + "digest that holds what the log does not, an item of a results file, of another shard or of the forge's own; beside a digest, in read, where a conversation is "
            + "handed the entry - a reason step whose prompt is filled with it, by whatever route: the step's own name, source, "
            + "previous, a use's input or output, a list a group gathers - or a continuation record - the id its read_result gives each "
            + "item of the root by, whole, the digest kept among its records as the step's ledger holds it, with the phase's log beside it, "
            + "read by the same id, unless the step's policy keeps it from the log; where the step's records no longer give the digest, or a CI check's page its entry does not hold, why is said once after the prompt's words, in the record and as the step's warning, and an attempt that goes on with an "
            + "answer in its own conversation, or from its compaction's record, sent no prompt, is handed nothing again and keeps what it was handed, "
            + "the record of its own work, sent where a new conversation begins, handing the red legs again, only a digest that was read replacing one kept, the last lines its ledger gives no more said not given - and a prompt and a record say "
            + "each log of an entry, a shard's and a CI check's too, as the step that reads them reaches it, as a leg tool's answer does: by its "
            + "path, by an id where its roots do not hold it - the entry's own, said once, as its log - or by nothing where its policy keeps it "
            + "from the log, the phase's last lines, or of a CI check the page where its job failed, told with the root all the same, all the lines of a log no longer than they are, and never the whole log in their place; and in log, the "
            + "log that phase wrote, whose lines the digest's ranges number as the file numbers them - the copy kept in the "
            + "step's directory in an agent's worktree, else the run's own, a leg's a host ran brought back by its run as the leg "
            + "ended - null only where a host's could not be brought back; the digest of a leg a host ran, made there, travels on "
            + "its line. A red leg whose tests ran in shards ('help shards') also carries, in shards, each of them that did not "
            + "pass: which it is (s2of4), its verdict, why, the units it was dealt and did not report (unreported), the tests "
            + "it reported and was not dealt (undealt), and its own log. Where each of them passed, and the whole command they were "
            + "held to ran other tests, it carries that instead, in whole: its verdict, why, each test the shards missed (missed) "
            + "and each they added (added), and its log. The "
            + "ledger's --json keeps the digest typed and whole for a reader "
            + "that asks - every diagnostic, every failure and every line no parser held, none left out, "
            + "every frame of each stack kept, and each cause chain kept whole as rows, one a cause, each with its "
            + "level (0 the error itself, 1 its cause, and so on) - the text "
            + "ledger says every item of each red "
            + "leg's digest, the first error first, one line each by its id with its place and its code, none left "
            + "out, and {run.red} says the first on its line. Where the run keeps a codebase graph of the "
            + "tree the step's legs ran in, each red leg's digest is joined to it before the step's ledger is kept: each place "
            + "inside the tree carries the declaration the graph holds enclosing it - its kind, its qualified name, its handle - "
            + "the first error's as its symbol and each frame of a stack inside the tree with it in brackets after its line, where "
            + "its file holds what its leg built, as the graph is asked and once it has answered: a leg in a copy built the tree as "
            + "the copy was made of it, a leg in the tree itself the tree as it held it when the leg ended, and a place whose file "
            + "was written since - a fold landing while the legs worked - carries none; a "
            + "plain build, test or run command asks no graph, and its digest's symbols are null. What its legs build, test and run is what the "
            + "run's agents wrote, so the work of each "
            + "leg this machine runs - every phase it starts, a set-up's commands apart - runs inside the operating system's "
            + "isolation of the agents' work ('help agent-clients'); where this machine has none, agentPolicy.isolation "
            + $"required fails the step ({HarnessExit.ToolMissing}) with nothing run, and preferred runs its legs outside, each "
            + "leg's line saying so. A leg that works in a "
            + "copy - its own under .legs, or a host's - lets the step's hold on its tree go once its copy is made, or once it ends "
            + "without one, and a leg in the tree itself once it ends: the step's record then says copied - but a test step's, "
            + "which holds its tree until its attempt ends, for it proves who broke each red test on that tree. A leg another machine "
            + "runs is proved there, in a copy of the run's own on its host; one whose host is lost under the proof leaves its red "
            + "tests untold, saying so. A run whose runner, or "
            + "a runner its run checks name, writes the tree holds write on it, and its legs work in the tree itself. A leg run "
            + "refused part way, cut off, or ended with a leg it placed left with no line ends the step with the run's own code; "
            + "one its legs ended - none could run, another run owns its records - is read by their verdicts. The step keeps the "
            + $"ledger in its directory ({OrchestratorLayout.StepLedgerFileName}) - written as its legs' run begins, naming the run "
            + $"and its records, whose {RunLog.FileName} holds each leg's line as it ends, and whole as their run ends, so a crash "
            + "while they work is read where their work stopped (a first write the file system refuses is said, and they work on: "
            + "the write as their run ends is the one that must succeed) - and, in an "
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
            + "or paths expression that reads nothing names nothing; a path written or yielded rooted, holding a '..' segment, "
            + "naming nothing ('./', '.') or with a '.' segment or a doubled separator is refused, naming the spelling to write "
            + "where there is one. Each answers passed and findings, each a line as the check "
            + "prints it. class-closure runs before every fold of an item, judging the work of the agent its in names: it "
            + "judges the classes the item's plan declares against the closing record its builder answered - every planned "
            + "site accounted for and the planned home kept or its move said (homeMoved), every site and home named by its path inside the tree - one "
            + "absolute or climbing out with '..', or one the agent's own file tools may not read (through a link out of the tree, "
            + "or a read agentPolicy refuses), is refused, and nothing of it is read, nor anything a link put on a read file's way "
            + "after its judgement leads to where they may not read it, whether a file stands there or none does, each file looked "
            + "at and opened as those tools reach one, and a link that leads to a directory or to nothing holds no file - a deleted site no longer declaring "
            + "its symbol in the worktree (the graph's view of it, synced where the step starts, and once more where it no "
            + "longer holds the file's extract; where the graph does not answer what the file declares - the run has none, or "
            + "its view does not hold the file, holds it read by no implementation of a language, still holds no extract of "
            + "it, or is not sure of it - a file whose text holds what a source writes of the symbol's last name, whose text "
            + "does not read, or whose extract is still not held, is never passed as deleted, and neither, whatever the graph "
            + "answers, is a whole file that still stands - its site naming no symbol, or the file by its path, its node's id "
            + "or its handle - a symbol that holds no name, a file's line among them - its path parted by a separator, the site's own "
            + "file, by its path or its file's name, or one the graph's view holds, else a key path (Servers:0), or, with no view, one "
            + "that may be either - "
            + "whose file stands, or a literal - in its "
            + "quotes, or a number, read whole and never a key path a separator parts (2FA:Enabled), read first, so a quoted value that holds a colon and digits is never a file's line - whose file's text still holds it: that it cannot be told is a problem, saying why; a "
            + "symbol is read without its parameters, so one overload of several is named by its id in the graph, and a "
            + "configuration entry by its key path, a setter's own name - current= - naming the setter alone and its bare name naming it beside its getter, and a name its file's language compares without regard to case - SQL's, "
            + "and PHP's of a class, a function or a method, the letters A to Z alone of those - in any case, MSBuild's property keys (a project's own and a .props or .targets's, never an assembly's metadata key) and AppleScript's names in any case too, Nim's as Nim compares an identifier (its first character as written, the rest in any case and an underscore within it left out), and a file its name says no language of (no extension, or one that says none) as the one its first line says runs it - never a snapshot's (" + string.Join(", ", CodeGraphExtractors.OfThisBuild.Snapshots) + "), which is data - each part of it by the declaration that part names, so payments.RATE names the constant RATE of PHP's class Payments), a site that "
            + "reads its home among the paths the agent changed (what its fold would write and what its earlier folds of the "
            + "run changed), every search a tool call of the item's stored streams that ran, whatever it found - a search that "
            + "found nothing was made all the same - and never one refused or whose input did not read, one of a class's "
            + "searches having looked for a name of the class, whole, or found a place in one of its files, whatever it was asked by - refused where each found something and none did, said in untold, for the review, where that cannot be told - every neighbour measured by a measure call of the same streams - whichever client called it, whatever it "
            + "answered - whose own record "
            + $"({Agents.AgentMeasureSupport.RecordsDirectoryName}/<call id>/{Agents.AgentMeasureSupport.RecordFileName} of the "
            + "directory of the step whose stream holds it) can be read and answered its result, "
            + "failed for failed-fixed - the newest call of the same tests on the same leg - which the check finds itself, whatever cell it was given, one showing every cell whose tests its reports name as run - to measure "
            + "anything answering passed: the call cited or a later one for passed, one whose record was written after the "
            + "failing call's for failed-fixed, the run's own test steps in the worktree counting as its calls do, a run of a tree edited since "
            + $"({OrchestratorLayout.StepTreeFileName} beside its ledger holds what it ran on) counting for nothing, "
            + "a test or a unit shown only by its whole name, as the leg's reports or its listing give it (a test told by its file and its title by both, by the title alone where one file of a whole run gives it), where the run says it ran and passed - one written in part refused with the whole names of the newest run that end so, a unit never by a run under a filter as written, which may have left tests of it, nor by one that ran some tests of it alone - never one skipped, nor any of a run that does not say which ran - and a pass taken back by a later failed run that does not say what is red, and a cell nothing ran yet waiting, at the answer, on the tests to come - or reasoned why not, every test of the pin declared (one a run of the tree as it is told is there, by the name the run gave it, passed, red or skipped, and at the answer any other waits on the tests to come; the refusal of one nothing told says what its runs leave to do: run it once more where only a run of a tree edited since told it, name it as its source writes it where a run does not say which tests it ran, else write it whole and run it once with measure; one no file read writes is "
            + "untold where a file its name was sought in was not read - refused, as it is looked at or as it is opened, changed "
            + "while it was read, or no text the graph reads - or the agent changed one its own file tools may not read, naming each such file and why), the arm one of the registry its "
            + "worktree holds and mutating "
            + "the home's own file or a reason the class has nothing to mutate, the universe holding every axis the planned "
            + "class's universe says applies and "
            + "the claim naming each, the arms the step is given, where it is given any (its arms), the arms "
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
            + $"{string.Join(", ", FindingRoutes.Severities)}: each reviewer whose answer it routes "
            + "is held to that at its own answer, and asked again where it does not hold, where the route comes straight after it: "
            + "its findings name, beside it, the reviewer's step or the group that gathers its reviewers' findings, each reviewer nothing in the group follows, and none the run goes back to by a handler's then or amend's; the route waits "
            + "for that step, and for nothing the step does not wait for too, and nothing else waits for the step or is raised by "
            + "its ending; and the route's when, which holds as the reviewer starts, its classes and its record read only input, "
            + "item, index, iteration, previous and steps outside the review - none a plan update, a changed answer, a triage, a "
            + "recovery or another work item may give anew, nor the input amend names. What a step beside the review may give anew is read as it stands: the reviewer is held to "
            + "what it was shown as it started, the same record its prompt is filled with. Every other answer is left to the "
            + $"route, which refuses it ({HarnessExit.ConfigInvalid}). An answer that still does not hold after its repairs fails "
            + $"the reviewer's step ({HarnessExit.CommandFailed}), as one its schema refuses does, nothing routed; findings that "
            + $"reach the route unheld fail it ({HarnessExit.ConfigInvalid}), nothing routed. "
            + "review-delta tells each round of a review what it reads, with no model. Its review names the "
            + "group beside it whose steps are the aspects, which waits for it. The first round asks every "
            + "aspect that runs for the whole - closure runs only where the work declares a class "
            + "(classes). A later one asks an aspect that reported something in the round before "
            + "(findings), and one that what changed since is of, among the paths within names: changed code "
            + "correctness, a test file's tests, a type or a header types, a comment or a document comments, a "
            + "home or a site of a class (classes, record) or a class reopened closure - told by the codebase "
            + "graph from the two commits, never by a file's name; a change nothing tells of goes to "
            + "correctness, and is said, as a finding of an aspect that does not run goes to correctness. Each reads from the commit its aspect last read, and the whole where "
            + "it read none or that commit is gone. It answers first, commit, aspects, asks (each aspect with "
            + "why, since and its findings), left (each it did not ask, and why), untold and read. "
            + "{run.toReview} gives a reviewer its own part of it. "
            + "ci-read reads the legs check-ci-legs reads, of its branch - the one checked out in the main checkout where "
            + "it names none - and its newest limit runs, answering passed, branch, matrixRan, legs and red, each leg as check-ci-legs --json "
            + "gives it: passed only where every leg is green, so never while one is still to end. ci-wait waits for every check run and commit status the forge lists for its commit - the commit the run last "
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
            + "those lines no parser held that the page does not - and where the digest was read from that log alone and would cost a model "
            + "more than the whole log, failing holds the whole log, every line by its number, and there is no digest; beside a "
            + "digest, in read, the id a conversation handed the entry reads each item of it by, as a red leg's has, the digest kept "
            + "whole in the step's directory, with what the entry hands a conversation its log is kept from; and in unread why any of that could not be "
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
            + $"lock is ({HarnessExit.Refused} after the retries), and one holding only a copy a deletion removes, or another program its "
            + $"files, is run again as an incomplete step is ({HarnessExit.Incomplete} after them) where the deletion writes of its "
            + $"own before its removal, and waited out as a held lock is ({HarnessExit.Refused} after the retries) where it does not; a consent it lacks asks the question of its kind - "
            + "foldNewRows, foldLostRows, foldOverCells, foldTwoChanges - one at a time, a person's first, with the rows, the cells "
            + "or the paths it is about; refused for paths both trees changed whose merges conflict, and nothing else, it asks "
            + $"foldConflicts with them; refused for anything else, it fails ({HarnessExit.Refused}). A fold's paths are held to its "
            + "within, patterns of the paths it may write or delete in the main tree - never the registry files its rows change, "
            + "nor a path it hands the agent - and one outside them, one by a name of white space alone among them, which no pattern "
            + "reads, asks foldOutside with the paths. Answered allow or merge, the "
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
            + "recorded nothing of its write - is read so too. Both answer written, deleted, registries, rows and lines - the lines the agent's own change added and took out, a line only moved counting for none, null where a side of it could not be read; a run stopped with a fold in its ledger whose "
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
            + "leaves for a person names too - and, where the run changed any, submodules: a submodule's paths are committed in it first, on a branch of the run's own there, by the "
            + "rules above, and the tree's commit records it ('help orchestrator') - run again once it has committed, the commit it made - and, where it ran git's "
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
            + "red check of CI, an anchor check's findings, a plan's problems, a failure - with, in a prompt, the id the items "
            + "of a red leg's or a red check's digest are read by - each 'none' "
            + "where it names nothing. The checks are the steps of type "
            + $"{ReportText.Listed([.. WorkflowStepTypes.All.Where(type => type.Checks).Select(type => type.Type), "a reason step"], "and")} "
            + "marked independent, whatever each is named. A commit's message and variables read {carried.ran}, "
            + "{carried.notRun} and {carried.red} besides: the same three of the checks upstream of it that ended since the "
            + "newest commit upstream of it was done, a check whose failure was passed over among those that did not check. "
            + "{run.leftover}, {run.assumptions} and {run.preExisting} - what the run's loops left, what its agents assumed (each "
            + "'<step>' assumed about <what>: <assumption> (<why>), joined by '; ') and the issues it found there before - say 'none' alike where they name nothing, "
            + "as do {run.redLogs}, the log of each red result {run.red} says, by its path, for a person to open, and {run.tried}, "
            + "each work item every round so far was given, its round, its name and its title, and as do {run.closure}, {run.claims}, {run.hotspots}, {run.reopened} and {run.counts}: of each item, the class record "
            + "its newest class-closure check that ended done judged, whole, and each class's claim alone, as its text (a claim that "
            + "is no text said empty, alike in the report) - an entry naming no class left out, as the counts leave it - the "
            + "hotspots that check "
            + "named, the classes its reviews reopened with how many rounds, as its newest routing counted them, and its counts - "
            + "the rounds of review that routed it, each routing that ended done one round, its home audits, and of each class of "
            + "that record the sites consolidated into its home (reads-home) and those deleted, the cells its pin covers "
            + "(cellsPinned), the neighbours measured and those not, and how many rounds a review sent it back - a step known by "
            + "its type, so no other step's closure member is read as an item's record, and an item no check judged, or whose record "
            + "names no class, has none. {run.commits} says where the run's commits stand, from the run's own records: the "
            + "commit it started at, the branch it commits to, its newest commit there, whichever step made it, and what of it a step of the run pushed, "
            + "and where - for an agent's worktree is on no branch, and shows none. "
            + "A count such an output holds - a hotspot's touches, a class's rounds reopened - that is no whole "
            + "number, or below none (below one for a hotspot's touches), is "
            + "refused, naming the step's output, where the count stands and what is not made of it - the run's report, or the "
            + "value being read - never read as none; a class's cells pinned that a check's output holds as no count - one an "
            + "earlier release stored, or one changed by hand - are always said uncounted, left out of the item's counts with a "
            + "note naming the step's output and where the count stands, never refused, for records an earlier release wrote read "
            + "forever; the implement step's schema "
            + "gives cellsPinned and cellsArmed a least of 0 and a most of 2147483647, so an answer past either is sent back, and a "
            + "whole number written with a point or an exponent (7.0) is the count it writes. "
            + "{run.affected} says every entry of the run's record of affected tests, one to a line, 'none' where it holds none, "
            + "and {run.itemAffected} the entries of the work item the template is filled in - what each leg chose, each doubt "
            + "of what could not be told, each change the graph read in full that reaches no test with what it reached, the units named "
            + "for the item by whom, and those that ran nowhere - or says it is read in no work item. {run.itemUntold} says each class "
            + "of that item whose searches its newest class-closure check could not tell had looked for it, 'none' where there is none. "
            + "{run.earlierItems} says each work item the rounds before this one were given, its name with its definition of done alone, one to a "
            + "line, 'none' in a first round. "
            + "{run.toReview} says what the step it fills the prompt of reads of the change it reviews, as the review-delta step beside its review told it. "
            + "{run.toAudit} says the work items the step it fills the prompt of audits, as the plan check beside it passed them: whole, or, where the step ended in an earlier iteration of its loop, what it found the last time and what the items changed since.");
        builder.AppendLine();
        AppendWrapped(
            builder,
            "push pushes the newest commit the run made, by its own records - a commit step's, or one of config.json alone - else the one the run started on - never what the "
            + "branch names by then, which a hook or a build working in the main checkout could have moved - to the branch of "
            + "the name the main checkout is on, on a remote - the step's remote, "
            + "else the one the run's branch goes to (the push step's, else the one the branch tracks, else origin, else the only "
            + "one) - as a fast-forward and never forced, and answers pushed - false where the remote's branch named that commit "
            + "already, so a push run again is done - remote, branch and sha, and the same of each submodule the run changed, pushed before it, the commit a ci-wait that names none waits for - "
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
            + $"({OrchestratorLayout.StepPullRequestBodyFileName}) for gh to read. A title or a body longer than GitHub takes "
            + "is cut, the body saying so and holding the title whole at its head. One already open from that branch to that base "
            + "is answered as it is, created false, and never edited: a step run again opens no second. One open from a fork's "
            + "branch of the same name is none of the run's, as gh says of each (isCrossRepository). It answers number, url "
            + "and created, and submodules, the pull request of each submodule the run changed, opened before it. "
            + $"A title blank once filled fails it ({HarnessExit.ConfigInvalid}), as a body that cannot be read or reads "
            + "nothing does; HEAD detached, the main checkout on another branch than the run started on, no remote, a remote "
            + "whose address names no repository on a forge, no base it "
            + $"can tell and a base that is its own branch each refuse it ({HarnessExit.Refused}), nothing opened; gh not there fails "
            + $"it {HarnessExit.ToolMissing}, and gh saying no {HarnessExit.CommandFailed}. The run never merges a pull request: "
            + "each one it opened or found is left for a person, by its address, in what the run's end says (leftForAPerson), "
            + "as is each path its folds changed that git ignores, never committed, and each read-only agent whose tree a done end could not delete, with why. The commands commit, push and pull-request run are a "
            + $"closed list - {string.Join("; ", PublisherCommands.All.Select(command => $"{command.Shown} ({ReportText.Limit(command.Limit)})"))} - "
            + "each given the step's timeoutMinutes where it says one, else its own; one past it is not done "
            + $"({HarnessExit.Incomplete}), and the step runs again, a commit's set left staged settled by its next attempt.");
        builder.AppendLine();
        AppendWrapped(
            builder,
            $"An expression reads names joined by &&, ||, !, ==, != and ?? with ( ) to group, 'empty(x)' for whether a read holds nothing, "
            + "'any(list, test)' for whether any member meets a test written with 'it' for the member - which nothing outside a test names, the list among it - and 'union(list, list, ...)' for the "
            + "lists joined, each value once in the order first read and a null read as none: every step, input and param it "
            + "names must be declared before it, every path it reads is typed by what holds it - a reason step's schema, the output a "
            + "built-in type answers, the engine's facts of a step, what a source holds in a handler - the output of the step whose ending raised it and how it ended, never a step inside it - the five members of a pre-existing issue, the run's own names, a used workflow's declared output by what its "
            + "from yields, a block's gathered list by what each member's output holds of that name, a use among them by the output it "
            + "declares, and uses of a loop that are each given back what another held the iteration before by what any of them takes "
            + "from elsewhere, so a forEach only ever given a text through them is refused, and by nothing, which may be anything, "
            + "where none takes something - and every operator takes what it says: !, && and "
            + "|| a boolean, == and != no list and no object, any a list and a test that yields a boolean, union lists. A when, an until and a blocking "
            + "yield a boolean, and a forEach and a key that takes a list a list; how the run stands without its always steps "
            + $"({string.Join(", ", WorkflowExpressions.RunStatuses.Select(status => $"run.{status}"))}) is read by an always step alone. A placeholder in braces - "
            + "'{step.member}' - in a template key reads the same names, typed the same way, as one in a prompt does; in a key read as "
            + "an expression - a when, for one - it names one path and is read as its text; in an onFailure, a handler's then and the file a reason step "
            + "is asked with it is one whole input of the used workflow, {input.<name>}, and in a use's with it is read as the input it "
            + "fills declares; one in any other key is refused, and a pull request's base reads nothing but the run's inputs and run.name, the same for every pull request. "
            + "A brace meant literally is written twice, {{ and }} alike, another expander's ${...} is left as written, a "
            + "placeholder that names nothing is refused, and one whose name the expression grammar does not parse - the fill "
            + "parses it - is refused in the grammar's words; each path one that parses reads, on either side of an operator, is "
            + "checked as a read of its own, and the placeholder is typed whole as the fill reads it - each path walked by its keys and "
            + "its indexes alike, a step, an input or a group's member found by the names before its first index alone, each operator held to what it takes - so '{!input.target}' over a text is refused where the "
            + "definition is checked, never left for the fill to refuse. All its braces hold is the expression, || among its "
            + "operators as any other; a single | is none, and is refused as the grammar refuses it. "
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
            + "{piece.<name>} in a step of the work-item group; the advisor's and the reporter's prompts read no step by name - "
            + "the advisor's is given the question, the inputs, the bar, the texts and the run's own (run.<name>) alone, and the "
            + "reporter's two the status alone, so a param, a run fact or any other name in them is refused - and a pull "
            + "request's body, which the engine fills and no agent reads, reads what a template key reads and no skill, "
            + "whose text a prompt is given only where its name is all the braces hold, never on a side of an operator. "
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
        AppendWrapped(
            builder,
            $"'{ToolPackage.Command} {CheckService.CommandName} [<workflow>]' says whether this repository is ready to start a run, and everything that is "
            + "missing where it is not: the configuration and the workflow, what init makes, another run, the branch checked out and what is "
            + "staged, a key for each agent's first model, Claude Code, and - where the workflow pushes or opens a pull request - whether the remote "
            + "would take the branch and gh is signed in to its forge. It pays, installs and changes nothing, and asks of a key only whether it is "
            + "there, never whether it works. Each finding is a fault, which a run would not start with or would stop at; not known, where it could not "
            + "be asked; due, which the start does or asks for itself; or a warning. It exits 0 where the repository is ready, with the first fault's "
            + $"code where it is not, and {HarnessExit.Incomplete} where nothing is a fault and something is not known. A run's start refuses by the same faults, "
            + "in the same words, before anything is made or paid, and a resume or an answer by those of the steps still to come. "
            + "It does not look at the legs' machines, their programs, the isolation or the room there.");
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
            "once for every one. The workflow's maxOpenAgents: 1 lets one agent be at work at a time, so the issues",
            "are taken one after another, in the order of the list, as long as none is paused: a limit orders nothing",
            "of itself, and work that has to follow other work says dependsOn. It is a limit of the whole run, and no group",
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
