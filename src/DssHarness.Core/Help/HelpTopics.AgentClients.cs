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
using DssHarness.Core.Tools;
using DssHarness.Core.Worktrees;

namespace DssHarness.Core.Help;

public static partial class HelpTopics
{
    /// <summary>
    /// The agent sections of config.json: the companies whose models the tool reaches, their keys in the git-ignored
    /// slot, the tiers a step runs on and the effort forms, the agents' policy and the claude-code client - said where a
    /// person reads them.
    /// </summary>
    private static string RenderAgentClients()
    {
        var builder = new StringBuilder();

        builder.AppendLine("Agent clients");
        builder.AppendLine();
        builder.AppendLine("The companies whose models this tool reaches are declared in config.json, under");
        builder.AppendLine("providers, and nothing of a model is in the tool's code: a model's entry says what it");
        builder.AppendLine("takes (its efforts), what it holds (its context and its output) and what it costs (its");
        builder.AppendLine("prices, with the date they were read); a model's code is listed once across every");
        builder.AppendLine("provider, so naming a model is enough - its code says its provider, its API's address,");
        builder.AppendLine("its keys' names and its client.");
        builder.AppendLine();
        AppendWrapped(
            builder,
            "A provider's keys are a list, apiKeyNames: the names of the variables that hold its keys in the git-ignored "
            + $"slot {HarnessLayout.WorkflowsDirectoryRelative}/.env/, at least one, in the order they are tried - a name and never a key, "
            + "and a second key of one company is a second name in the list. claude-code signs in by its entry's auth "
            + $"(agentClients.claude-code.auth, one of {string.Join(", ", Agents.AgentAuth.All)}): {Agents.AgentAuth.Login}, the machine's "
            + $"login, where nothing is said, reading no key at all; {Agents.AgentAuth.ApiKey}, its provider's keys in their order; "
            + $"{Agents.AgentAuth.OAuthToken} or {Agents.AgentAuth.AuthToken}, the token the slot holds under the entry's token "
            + $"({Agents.AgentAuth.TokenVariable(Agents.AgentAuth.OAuthToken)} or {Agents.AgentAuth.TokenVariable(Agents.AgentAuth.AuthToken)} "
            + "where it names none) - a name and never a token, appointed once beside every provider's keys. Its "
            + $"{Agents.AgentClientSetting.ConfigDirKey} and {Agents.AgentClientSetting.ExecutableKey} name the variables of the slot that hold a specific login's Claude Code directory and "
            + $"a program to start in place of npm's ({Orchestration.ClaudeTranscripts.ConfigDirectoryVariable} and {Agents.ClaudeCode.ClaudeCodeUpdateService.ExecutableVariable} where they name none), appointed once "
            + "the same way and never a key; a launch is to sign in from that directory where the slot holds it, else from the "
            + $"tool's own {Orchestration.ClaudeTranscripts.ConfigDirectoryVariable}, else from Claude Code's own. A launch is "
            + "given that credential and no other, whatever the tool's own environment holds; claude-api and glm sign each "
            + "request with their provider's keys. Choosing a key is the engine's, where it runs a run's steps: a step "
            + "starts on the first key of its model's provider the slot holds and no remembered limit covers, or - where "
            + "balanceKeyUsage is on (off unless turned on) - on the one that has spent least in the last seven days, "
            + "counted back from the moment it starts, keys that spent alike in the list's order, whatever tier, model, "
            + "step, run or side-task spent it; the key is kept for the step, its conversation staying with one account, "
            + "and a limit or a rejected key moves it to the next in the same order. What a key spent is what the engine "
            + $"counts for each request served with it, at the configuration's prices - or, for a Claude Code launch, what the launch reports - recorded by the key's name (never its value) in {HarnessLayout.OrchestratorsDirectoryName}/{DssHarness.Core.Agents.AgentKeySpend.DirectoryName}/<week>{DssHarness.Core.Agents.AgentKeySpend.FileExtension}, "
            + "a file for each week named by its first day, one line for each key and model of each entry of a step's order "
            + "that ran - one that was stopped or refused on its way among them - appended to the file of its week, so a run "
            + "that moved keys while it worked books what each key spent to that key, a key's week read of this week's file "
            + "and the last's, and a week's file dropped whole, after an entry's line, once its week ended seven days before "
            + "that entry, a file another program holds waited for and what cannot be dropped said apart from the line, which stands; "
            + "what the same key spends elsewhere - another repository, another "
            + "machine, another tool - is not seen. Each request an API client sends, and each Claude Code launch, goes "
            + "through the gate of its provider and key (below), beside the orchestrator's maxReasoningAgents.");
        builder.AppendLine();
        builder.AppendLine("The slot itself is a directory of dotenv files, " + HarnessLayout.WorkflowsEnvSlotRelative + "/:");
        builder.AppendLine("every file in it is read and merged, a name declared in two of them is refused, a line whose");
        builder.AppendLine($"name is no variable's name ({Secrets.AgentKeyStore.VariableNameShape}) is refused by its line number alone, for it");
        builder.AppendLine("may be part of a key, and no key is ever read from the process environment - a CI machine");
        builder.AppendLine("writes the file. A sample for the providers init declares, none filled in:");
        builder.AppendLine();

        foreach (var line in SlotSample())
        {
            builder.AppendLine(line);
        }

        builder.AppendLine();
        builder.AppendLine($"'{ToolPackage.Command} list-agent-providers' says what your configuration appoints and");
        builder.AppendLine("whether the slot holds it - each key and token present or missing, each setting a client");
        builder.AppendLine("reads and each web-search source's key present or absent, for none is needed - never a");
        builder.AppendLine("value; 'list-agent-providers --template' prints the agent sections as init writes them");
        builder.AppendLine("into a new config, to paste into an existing one. A name the slot holds in a file other");
        builder.AppendLine("users can change, or can read while it holds a key, is present, not usable: a run refuses");
        builder.AppendLine("it by the same rule, and both say the file, who can reach it and the command that makes");
        builder.AppendLine("it private. --json says it as unusable beside each held: null where the name can be used");
        builder.AppendLine("or is not held, and else that reason.");
        builder.AppendLine();
        builder.AppendLine("A provider's name and each tier's are held to the orchestration name rule - lower-case");
        builder.AppendLine("letters and digits, single hyphens - and a tier is one name in one case everywhere; a");
        builder.AppendLine("model's code, what is sent to the API, is one word, and its name is the one a person reads.");
        builder.AppendLine();
        builder.AppendLine("The tiers a step runs on are tierConfig's: each tier its models in the order they are");
        builder.AppendLine("tried, the first serving a step on the tier and the rest its fallback - a step's order as");
        builder.AppendLine("entries of a model and one of its provider's keys, each model's keys before the next");
        builder.AppendLine("model, and a model named outright, on the step or in its agent definition, running on that");
        builder.AppendLine("model with none after it ('help agent-definitions'). The engine's fallback walks that order:");
        builder.AppendLine("an entry that cannot be used on this machine is said and passed over when its turn comes");
        builder.AppendLine("and never refuses a run, a declined request, an account at its limit and a key the provider");
        builder.AppendLine("refused move the step to its next entry by the cause's rule - inside the one conversation");
        builder.AppendLine("where the provider and client are the same (the loop's own walk, below), a new conversation");
        builder.AppendLine("with the step's prompt, told where the work stood as the one before it last kept it");
        builder.AppendLine("(keep_standing), as a failed agent's retry is, everywhere else - a limit the run met is remembered until its end, an");
        builder.AppendLine("entry a move reaches that cannot be started, and a failed agent's retry that cannot, is said");
        builder.AppendLine("and passed over as one the machine cannot use is - the next entry asked, and where none is");
        builder.AppendLine("left the ending it went on from standing, each entry passed over said there too - and where");
        builder.AppendLine("none of the keys of the step's first model can be used, each said with why, the step's agent is never started and the step fails refused");
        builder.AppendLine($"(exit {HarnessExit.Refused}); a later model's key that is missing or cannot be used is");
        builder.AppendLine("only said and passed over. A step's effort is its own - one");
        builder.AppendLine("level for every model of its tier, or a map giving each its own: all for the rest, a");
        builder.AppendLine("model's code for one - and where the step gives a model none, its agent definition's map");
        builder.AppendLine("or level is read the same way, and a model neither names runs at its own default. Each");
        builder.AppendLine("model's level is checked against what that model takes when the definition is checked,");
        builder.AppendLine("a level it does not take refused naming the level to give it instead; validate-workflow");
        builder.AppendLine("says, under the line that says a definition holds, every step's models and levels, each");
        builder.AppendLine("provider's prices for the models its steps may run on and the date they were read, and");
        builder.AppendLine("each key a step's model would read that the slot lacks, or holds and cannot be used, with");
        builder.AppendLine("the steps that would read it.");
        builder.AppendLine();
        AppendWrapped(
            builder,
            $"One tier is read by name rather than by a step: 'reporting', the tier {Orchestration.Flow.FlowService.AnalyzeReportCommand} "
            + $"runs its analyst on ('help orchestrators'). init seeds it as it seeds every other tier ({Agents.AgentProviderTemplates.TierSaid("reporting")}), "
            + "so a configuration init wrote analyses a run as it stands; which model a paid analysis runs "
            + "on stays the person's to change there, and a configuration whose tierConfig names no such tier has the "
            + "command refused (12), saying which key to set.");
        builder.AppendLine();
        AppendWrapped(
            builder,
            "A step that goes on with another step's work is given each thing of that work once, in its first message: "
            + "what that step was asked, by an id; its notes and its answer whole, but the lists it left empty and what the"
            + " task already holds word for word, which are named; its handoff; what it ran that none of these tells, each "
            + "call by its number with what it came to, those the files may have changed under since apart, to be asked "
            + "anew; the last red build or test; what a person decided; and every file changed. The work is the agent's whole one: "
            + "that step is the one that answered last, whatever step wrote in its tree since is named, and every step that "
            + "ended is in one file the message names, each appended there once, and a step that still waits is said by where its notes "
            + $"are. {Agents.Runtime.AgentTools.ReadResult} gives each answer named there by the call's "
            + $"number, and the work's conversation, which is not sent, by '{Agents.Runtime.KeptResults.ContinuationId}', "
            + "the newest iteration first. The next attempt of a step that was cut off is told its calls in the same way, "
            + "in the engine's handoff, those of every attempt before it that the last handoff its agent wrote does not name among them, with "
            + "the conversation of each since by an id. "
            + "A step whose own work an answer goes on with, on a launch that begins a conversation of its own, is given the engine's record of that work: the continuation record, "
            + "text put "
            + "together from the step directories of the agent - what it is, the last iterations of the newest attempt word "
            + "for word from its stored stream, the newest first and every one of them, every run of the attempt numbered as "
            + "one, each message the engine sent the agent in its place, then the handoff, the last red build or test, the "
            + "steps so far, the oldest first, with each one's notes and output whole - a work's earlier visits named by the file "
            + "the run keeps them in as it goes, each written there once - and every file changed - where the run keeps the "
            + "visits, and in the record of a step's own work an answer goes on with, named by the log of the changes of the "
            + $"files, {Agents.AgentChangedPaths.FileName}, each change a line written there once and the record saying only "
            + "the lines it added - nothing in it "
            + "written or shortened by a model, and nothing of it cut. It is kept whole among the results of the conversation "
            + "it begins and laid in pages as every long answer is: the step's first message holds its first page, an index "
            + $"of the pages each part of it is on, and how {Agents.Runtime.AgentTools.ReadResult} with id "
            + $"'{Agents.Runtime.KeptResults.ContinuationId}' gives every page of it, every step's alike; what it reads is copied to the step's own "
            + $"{Orchestration.OrchestratorLayout.HandedDirectoryName}/{Agents.AgentContinuation.CopiesFolder}/ - the earlier "
            + $"visits' file, their notes and outputs and the log of the files changed, once each, to the first visit's own "
            + $"{Orchestration.OrchestratorLayout.HandedDirectoryName}/{Agents.AgentContinuedVisits.FolderName}/ (the log of a "
            + "step's own work that goes on with no visits to the step's own) - "
            + "which the tool alone writes and the agent reads, never where it writes; the record names each copy, the visits' "
            + $"file and the log by its path to a step that reads files, to any other by the id {Agents.Runtime.AgentTools.ReadResult} "
            + "reads it by. The record of a step's own work an "
            + "answer goes on with, on a launch that begins a conversation of its own (a client no conversation can be handed to, or a fallback to another client or provider), is written whole at the first answer, and "
            + "each answer after it appends its own part alone - the iterations since the part before, the newest first, and "
            + "what changed since - which the step's first message holds in place of the record's first page; the step's "
            + "stream is copied from where the copy before ended, and each result it names once - each answer reads of the "
            + "stream what it gained since the answer before alone within a session - a session's first answer reads it once - "
            + "never the stream whole again, and the record's pages are laid "
            + "on from its last page over the part alone, the marks of its new pages appended to a log beside it, so "
            + $"{Agents.Runtime.AgentTools.ReadResult} finds them with that page read alone, never laying the record whole "
            + "again. The "
            + "first user message holds the parts in their order: the run context, the plan updates, the continuation record "
            + "and the step's prompt as the task. The run context says what an agent would otherwise open the configuration for: "
            + "whether it may ask the person and how often it still may, each leg with what tells it from the others, the anchor "
            + "registry's files and the mutation arms' registry where the repository keeps them, or that it keeps none, and that its messages hold whole what binds the step. The record is made and sent only where the conversation is a new one - every "
            + "launch on claude-code, and on the API clients a conversation that cannot be gone on with - for a handed "
            + "conversation goes on with one more user message alone, and an answer that goes on in one writes no record; "
            + "where the attempt's first launch sends it, it is made before the attempt begins, so a record it reads that does "
            + "not read refuses the step with no attempt begun, and an attempt whose first launch cannot begin - none of its "
            + "first model's keys held, its client or price refusing it - makes none; the message as sent is kept in the step's "
            + $"{OrchestratorLayout.StepUserFileName}, masked. "
            + "Reason steps of one group given one prompt and one schema, each with an agent of its own, and the visits of a step "
            + $"whose prompt holds the heading '{Agents.AgentPromptParts.OwnPart}', share their task: the run context and the prompt as far as "
            + "that heading are sent as the system prompt, alike for each, and the agent's definition and the rest in its first message, "
            + "so a provider's cache gives the task to each after the first; the heading counts where the prompt's file holds it, "
            + "never where a value does; and of those on one model the others start once the "
            + "first's answer has begun, its request failed or is to be sent again, or 20 seconds passed.");
        builder.AppendLine();
        AppendWrapped(
            builder,
            "An agent is asked for a handoff before its conversation is full. After each answer the runner tells, "
            + "in the step's stream (ContextFill), what the conversation holds by the provider's own count; and as each "
            + "call is answered it weighs what was put in since, by the tokens a byte took in this conversation so far. Once one more "
            + "answer as large as the largest would leave no room for the question and its answer - what the client "
            + $"keeps back of the context counted off, {Agents.ClaudeCode.ClaudeCodeClient.Descriptor.ContextKeptBack.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)} tokens on claude-code, and on the API clients what a request lets its answer take - the question goes to the agent "
            + "with its last calls' answers. Where a schema holds the agent's answers, every asking of a handoff, a pause's too, says where it stands in one: in notes, with output null. A call's answer there is no room for is held back unseen, and the agent told how to have it in the next conversation - a view is made again, any other answer is kept whole for read_result - and the question goes with it. Nothing is cut: the answer after the question may still run calls, to finish what it is in; each "
            + "call after it is refused, and where three more answers give no handoff the run ends without one, on every client alike. The step ends ContextHandedOff on what the agent left, which asks its "
            + "limit's question as a full context does. A conversation its first request fills, and one that fills before the "
            + "handoff is given, end ContextExhausted. A side-task's one shot is handed off the same way: it prints what its "
            + "agent left, and says that a message with --resume goes on with it. A chat is not, for its person waits for the answer.");
        builder.AppendLine();
        AppendWrapped(
            builder,
            "A step whose conversation has filled its model's context ends ContextExhausted, and where its limit's question "
            + "is answered compact the engine compacts the conversation - a side-task compacts its own by itself - "
            + "and no model does: a reduction worked out from the stored stream of the attempt, every run of it, the same "
            + "input always the same record - the run context and the task whole as they were first sent, the "
            + "handoff the agent left as the conversation ended, where its work stands as the agent last kept it (keep_standing) and the files the tree of one that writes says it changed, the last "
            + $"{Agents.AgentCompactionBounds.LastIterations} iterations word for word, every earlier message of the agent its text whole "
            + "with its thinking left out, every earlier call one line (the tool, its input cut at callInputChars, how it "
            + "ended and, to a step that reads files, the path where its input names one), every earlier result left out, and every message the engine sent "
            + "since the first whole. Of an attempt whose agent handed itself off before, that is what came since the handoff the "
            + $"newest covers: what it covers is kept word for word, a conversation at a time by {Agents.Runtime.AgentTools.ReadResult}, from the one id the "
            + "record names, and only what a person or a plan update said then is told still. Where a handoff ended the conversation "
            + "its last iterations are kept so too, none of them word for word in the record, for it was written with them in view. The reduced part is at most agentContext.compaction.reducedChars "
            + $"({Agents.AgentCompactionBounds.DefaultReducedChars}); of a call's input past callInputChars "
            + $"({Agents.AgentCompactionBounds.DefaultCallInputChars}) its head stands there, and the whole is named by the id {Agents.Runtime.AgentTools.ReadResult} gives it by; where the reduced part is more, the oldest messages of "
            + "the agent are given by reference instead, oldest first, until it fits - each kept whole among the step's results "
            + $"by the compaction, once, by the id {Agents.Runtime.AgentTools.ReadResult} gives it by, every step's alike - and the record says how many were; nothing of one is cut. "
            + "It begins a new conversation, on every client - the "
            + "record is the first message of one and the old is kept whole, never edited or sent again - said in the step's "
            + "stream as Compacted and counted in its result once, as the first launch given it begins the conversation - an "
            + "API client's first answer begun, a claude-code call run or turn ended, or the launch ending any way but "
            + "NotStarted - so a run never started (its client missing, its model unpriced, the client refusing it, a model the "
            + "plan does not serve) or held at the gate compacted nothing, and a retry or a move is "
            + "given the same record and counts no other; a side-task's compaction is said and counted the same way, its "
            + "record carried before the person's next message; an attempt compacted again is reduced whole again, its earlier "
            + "records never copied into the next, and a later launch's first message is read as its task alone, never the "
            + "record it carried; a claude-code child is started "
            + "with DISABLE_COMPACT=1, so it never compacts by itself and a full context ends the step ContextExhausted, and "
            + $"with {ReportText.Listed(Agents.Policy.ClaudeSettings.CacheTtlVariables, "and")} at agentClients.claude-code.cacheTtl "
            + $"({ReportText.Listed(Agents.ClaudeApi.ClaudeApiRequest.CacheTtls, "or")}, {Agents.ClaudeApi.ClaudeApiRequest.FiveMinutes} where nothing is said), "
            + "the one say on its caching - every other name Claude Code caches by set off, as below - "
            + "so a login's own hour - a Claude subscription's main conversation caches an hour by default, each write priced "
            + "at the hour's rate - is never paid for requests that come seconds apart.");
        builder.AppendLine();
        AppendWrapped(
            builder,
            "The requests of one provider and one key go through one lane of the gate: at most "
            + "agentClients.<client>.maxParallel of them under way at once (no bound of the lane's own "
            + "where the entry says none, so that a run's maxReasoningAgents alone says how many work; a client that signs in with a login is one lane by its client, and two keys of one "
            + "provider two lanes, keyed by a hash of the key). The API clients enter the lane for each request they send, "
            + $"its input counted as it enters (estimated, its bytes over {Codebase.EstimatedTokens.BytesPerToken}); claude-code, "
            + "whose requests the engine cannot see one by one, is held in the lane for each launch. Beside it the API "
            + "clients' optional buckets pace a lane's minute - requestsPerMinute, inputTokensPerMinute (a request more "
            + "than the bucket holds goes in alone once the bucket is empty) and outputTokensPerMinute (an answer's counted "
            + "once it is had), each waited out until the oldest of the minute is a minute old - and a 429's cool-down, set "
            + "by every rate limit and account limit a request or a launch meets from when the provider says it lifts, "
            + "holding what its failure covers: a model's rate limit holds that model's requests on the lane, an account's "
            + "limit every request of it, a later or longer one holding past a sooner one. The claude-api client's own web "
            + "search enters the lane too. A wait at the gate is said as it is waited, and the run's pause ends it; a "
            + "cool-down past the client's maxRetryWaitSeconds is waited by no client - an API client meets it as the limit "
            + "it is, which moves the step as a 429 naming that wait does, and a claude-code launch it holds is not begun, "
            + "the step moved to an entry the cool-down does not hold. Left out, the provider's answers pace the "
            + "client; the orchestrator's maxReasoningAgents bounds agents beside the gate, and where both are said both apply.");
        builder.AppendLine();
        builder.AppendLine("This build checks configurations and definitions against these sections and writes them with");
        builder.AppendLine($"init (and '{ToolPackage.Command} init' writes the prices it holds, as read on their date).");
        builder.AppendLine();
        builder.AppendLine("The Claude Code this tool uses is the one npm installs, and no other: npm's is the one");
        builder.AppendLine("that is installed, brought up to date and driven from a command line, and a native");
        builder.AppendLine("launcher, a Homebrew or WinGet package and any other claude on the PATH is never started,");
        builder.AppendLine("updated or fallen back to. The tool asks npm where its global packages are and starts the");
        builder.AppendLine("program the package names, by its full path and never a launcher; on Windows npm.cmd is a");
        builder.AppendLine("batch file, so the tool does what that file does and starts npm's own npm-cli.js with node.");
        builder.AppendLine("A run that needs a Claude model through the claude-code client needs npm, and no other run");
        builder.AppendLine("does: where npm has no Claude Code, or one older than the tool needs, a run that needs it");
        builder.AppendLine("will install or update it first, with");
        builder.AppendLine($"'npm install -g @anthropic-ai/claude-code@{Agents.ClaudeCode.ClaudeCodeUpdateService.Needed}' -");
        builder.AppendLine("never with sudo, never 'npm update -g', never past the version needed, never beside a");
        builder.AppendLine("session of that installation that is running (its program, node running its script, a");
        builder.AppendLine("claude node runs, or a claude whose program the machine will not say, such as another");
        builder.AppendLine("user's on Linux; a claude installed any other way whose program it names does not count,");
        builder.AppendLine("and a process table read by names alone refuses the change), and never a program the slot");
        builder.AppendLine($"names ({Agents.ClaudeCode.ClaudeCodeUpdateService.ExecutableVariable}, or the name agentClients.claude-code.{Agents.AgentClientSetting.ExecutableKey} gives: a");
        builder.AppendLine("person's own choice, started as named; a slot that cannot give it is refused, never passed");
        builder.AppendLine("over for npm's).");
        builder.AppendLine("After a change, whether it ran or failed, what npm holds since is said. A client's update");
        builder.AppendLine("key (agentClients.<client>.update, true where nothing is said) and DISABLE_UPDATES in the");
        builder.AppendLine("tool's own environment (a setting of the person's, never a key) turn installing and");
        builder.AppendLine("updating off, and a run that then needs one that is missing or too old is refused with the");
        builder.AppendLine("command to run by hand. A run readies Claude Code so before a reasoning step that reaches it");
        builder.AppendLine("starts its agent, and run-side-task before its chat. The run's advisor and its reporter only");
        builder.AppendLine("read, so they only find Claude Code and never install or update it: where it is missing or");
        builder.AppendLine("too old, no advice is obtained - the question says why - and no model words the reporter's");
        builder.AppendLine("answer, the status answering with the facts alone and ask-orchestrator refused.");
        builder.AppendLine();
        AppendWrapped(builder, Repository.GlobPattern.Grammar);
        builder.AppendLine();
        builder.AppendLine("What an agent may do is one policy, the same on every client: everything is allowed except");
        builder.AppendLine("the places no agent reaches and the restrictions - which only ever refuse, from every");
        builder.AppendLine("source at once, and never remove one another's. A restriction is one");
        builder.AppendLine("string, Write(.github/**), Read(secrets/**) or Web(pastebin.com): Write and Read path");
        builder.AppendLine("patterns as gitignore reads them, matched against the path as it stands under each of the");
        builder.AppendLine("agent's roots; Web one domain, the domain and every name under it, or Web(*) the web");
        builder.AppendLine("whole. No rule is of commands: no agent runs a command line, and none narrows which program");
        builder.AppendLine("its run capability runs.");
        builder.AppendLine("Declared under agentPolicy.restrictions in config.json, and a workflow's");
        builder.AppendLine("definitions and steps add their own to them, all applied together - each read where its");
        builder.AppendLine("file is, a rule that does not read refused there. agentPolicy.webDomains");
        builder.AppendLine("is the allow list beside them: left out, any address, the machine's own and its network's");
        builder.AppendLine("among them; given, only those domains and what is under them, for the pages an agent reads");
        builder.AppendLine("and the results a search gives - a search source's own requests are held to the Web(...)");
        builder.AppendLine("rules alone. An address whose slashes after its scheme readers read apart - any scheme but");
        builder.AppendLine("its two slashes and a host after them");
        // The schemes said once, as every list is (ReportText.Listed), across the two lines: the last on the second.
        var slashed = ReportText.Listed(Agents.Policy.AgentPolicy.SlashedSchemes, "or");
        var lastScheme = slashed.LastIndexOf(' ') + 1;
        builder.AppendLine($"(http:/\\host, gopher:/host, http:///host), or no slash after an {slashed[..lastScheme].TrimEnd()}");
        builder.AppendLine($"{slashed[lastScheme..]} scheme (https:host) - or whose host is spelled beyond ASCII (its xn-- form is read");
        builder.AppendLine("as written), names no host this can decide, and is denied. Refused always, not");
        builder.AppendLine("configurable: writes in a submodule its work names no path of, which no fold takes a change of,");
        builder.AppendLine("writes outside an agent's writable roots, and every read and write of a");
        builder.AppendLine("credential slot or a Claude Code directory of the run's, or of a place the user keeps");
        builder.AppendLine("credentials in (the isolation's list, below), and every search over one.");
        builder.AppendLine("No agent starts while this tool itself runs elevated: its step is recorded never started,");
        builder.AppendLine("saying so, before any client is taken. A path is decided as asked and as resolved, a");
        builder.AppendLine("refusal holding it by both names macOS gives what is on its data volume as well; a");
        builder.AppendLine("refusal's places, and the names its patterns match, compare on every system by a key no file");
        builder.AppendLine("system's matching is finer than - either normalization, case folded in full, each unit");
        builder.AppendLine("upper-cased - a rule whose pattern that key cannot match soundly (text beside a wildcard that");
        builder.AppendLine("begins or ends with a mark of a canonical class other than 0 once decomposed (an accented");
        builder.AppendLine("letter's), an iota or half of a surrogate pair) refused where it");
        builder.AppendLine("is read; and a writable root lets a path through as each directory that looks up a name of");
        builder.AppendLine("the root, and the root itself, compares names - its own name by the one above it - exactly");
        builder.AppendLine("where one cannot say. A path's names are parted as its system parts them - on Windows by");
        builder.AppendLine("either slash, elsewhere by / alone, a backslash there a character of a name (a\\b in the");
        builder.AppendLine("root lies under no directory a) - by a rule's patterns, the step's writes and each place it");
        builder.AppendLine("is read beneath alike; a pattern itself is read with either slash on every system.");
        builder.AppendLine("On Windows each segment of a path is");
        builder.AppendLine("read as the name Windows reaches by it before any refusal compares it, in every path a");
        builder.AppendLine("file tool is given - a read's, a write's, a move's and a removal's alike: its trailing");
        builder.AppendLine("dots and spaces dropped (.git., k. .), an NTFS stream's or attribute's suffix dropped");
        builder.AppendLine("(.git::$INDEX_ALLOCATION, k::$DATA), and a short name (GIT~1, harnes~1, in any case) read as");
        builder.AppendLine("its long name where the path is there - the system's own answer, whatever short names the");
        builder.AppendLine("volume gives - and, where it is not, as each guarded name it could shorten as well, for the");
        builder.AppendLine("place may be made after the path is read, and the short name then reach it.");
        builder.AppendLine("On Windows a device prefix (\\\\?\\, \\\\.\\, \\??\\) is dropped from a path and from what");
        builder.AppendLine("the runtime makes of it - one naming no drive and no share, a volume by its id or a pipe, is");
        builder.AppendLine("a place it cannot tell, and denied - and a shell's spelling of a drive (/c/x, /cygdrive/c/x,");
        builder.AppendLine("/mnt/c/x) is read both as the drive (C:\\x) and as the directory it names on the current");
        builder.AppendLine("drive, an action allowed only where both are.");
        AppendWrapped(
            builder,
            "Git's own files - a .git, file or directory, at any depth beneath a root and by any spelling a file system takes for it, a "
            + $"nested repository's and a submodule's too ({Agents.Policy.AgentPolicy.GitsOwnRule}), beneath each tree the agent "
            + "touches, the main checkout a worktree was made from among them - are not written by any tool of an agent's, "
            + "whatever worktreeRules and protectedPaths say: a git of the tool's reads their configuration and runs their hooks "
            + "with the user's rights. The worktree rules (agentPolicy.worktreeRules, true where nothing is said) keep an agent from "
            + "editing its own policy or what the next launch loads: the rules refuse writing "
            + string.Join(", ", Agents.Policy.AgentPolicy.WorktreePolicyWrites)
            + " - a step whose writes names one skill's own directory by name (.harness-config/skills/<name>/...) opening "
            + "that skill alone. Whatever any switch says, the tool's own state, in any root and under each tree the agent "
            + "touches - a worktree's main checkout, its run records and its other worktrees among it - is written by its "
            + "verbs alone - a place of the agent's own within it, as its worktree and its work directory are, the one "
            + "exception.");
        AppendWrapped(
            builder,
            "The protected paths (agentPolicy.protectedPaths, true where nothing is said) are the writes Claude Code guards, "
            + "refused on every client so a role is not stopped on one where it passes on another, and this tool's own besides, "
            + "the same for every version of Claude Code it takes. Those Claude Code guards - what its own list names, and what "
            + "it was seen to guard besides - each a name in any letter case, at "
            + "any depth, with everything beneath it: "
            + string.Join(", ", Agents.Policy.AgentPolicy.ClaudeCodeGuardedPaths.Select(path => $"Write({path})"))
            + " - a .claude refused whole, the worktrees Claude Code lets through beneath it too. This tool's own, a person's ssh keys, a shell's start and the package managers' files: "
            + string.Join(", ", Agents.Policy.AgentPolicy.OwnProtectedPaths.Select(path => $"Write({path})"))
            + ". Turning them off takes this tool's refusal away; Claude Code's own guard stays Claude Code's. A step's writes is "
            + "the one source that narrows: where a step has them, a write under its");
        builder.AppendLine("worktree that matches none of their patterns is denied, and so is a delete - but of what");
        builder.AppendLine("the step made itself, a path of its worktree git does not track that was not there when");
        builder.AppendLine("the step's run began, as its first start records the worktree's untracked paths");
        builder.AppendLine($"({OrchestratorLayout.StepUntrackedFileName} in its directory, which every later attempt, answer and");
        builder.AppendLine("resume reads): what it made itself anywhere in its worktree it may take back - by");
        builder.AppendLine("delete_file, by delete_directory where all a directory holds is that, and from a move's");
        builder.AppendLine("source - while a path git tracks or ignores, or one that was there, stays narrowed, and so");
        builder.AppendLine("does a write over the step's own making, which leaves a path standing outside them; and");
        builder.AppendLine("the reporter's reads are narrowed to the run's directory alone, with no leg tool, no");
        builder.AppendLine("write and no web at all. A step with writes writes its scratch besides, .temp/ of its worktree,");
        builder.AppendLine("made with a .gitignore of its own, so git ignores all it holds and no fold takes any.");
        builder.AppendLine("What the repository tracks there stays the repository's, narrowed as every other path is.");
        builder.AppendLine("A step's writes are read from its worktree's root, as a work item's");
        builder.AppendLine("ownedPaths are ('help workflows'): a name with no separator is the root's own, and a path");
        builder.AppendLine("names what is beneath it only where it names a directory, one the run's start tree holds -");
        builder.AppendLine("the tree of the commit the run started from, which no fold changes - or one ending in a");
        builder.AppendLine("separator; a write refused beneath an entry that names a file says a directory to be made");
        builder.AppendLine("is written with a trailing separator, and one at a depth an entry of one name no longer");
        builder.AppendLine("reaches says '**/' reaches any depth; where the entry names a file because the start tree");
        builder.AppendLine("could not be read, the refusal says why. For Claude Code the same policy is rendered, never re-decided, into");
        builder.AppendLine("the launch's settings: an");
        builder.AppendLine("ask rule for every tool the launch has, and the restriction rules as deny rules, absolute");
        builder.AppendLine("once for each root in the POSIX form Claude Code matches (//c/x for C:\\x), each name the");
        builder.AppendLine("name it is in Claude Code's gitignore patterns - a \\, *, ?, [, ], ! or # and the white");
        builder.AppendLine("space a name ends with written after a backslash, and a line break, which no such pattern");
        builder.AppendLine("holds, as ? (any one character), a broader deny on the safe side - and a rule's pattern");
        builder.AppendLine("meaning there what it means to the engine (*.env as **/*.env, build/ as **/build/**), a");
        builder.AppendLine("Write rule as the Edit rule Claude Code holds its file tools' writes to, a read of each");
        builder.AppendLine("credential slot");
        builder.AppendLine("and Claude Code directory beside them -");
        builder.AppendLine("a second layer, for the engine is asked about every other call");
        builder.AppendLine("and answers from this policy in its own process, and a call those rules refuse first is");
        builder.AppendLine("counted and recorded as Claude Code's own denial. This is policy, not a sandbox: it");
        builder.AppendLine("decides what a call names - a file tool's path, a search's place, a page's address -");
        builder.AppendLine("never what a program reads by itself: the builds, tests and runners the leg tools run");
        builder.AppendLine("are the repository's own code, which opens files as the user it runs as, held beneath");
        builder.AppendLine("this by the operating system's isolation alone (below); what no file tool reads or writes");
        builder.AppendLine("is the slot itself, in any root.");
        builder.AppendLine("Where this tool cannot decide a");
        builder.AppendLine("call it denies it, never allows: nothing runs while the host that would answer is");
        builder.AppendLine("silent or gone. The policy is built and holds every action behind it; the claude-code");
        builder.AppendLine("client below asks it of every call, the tool runtime below decides by it each call it");
        builder.AppendLine("runs - every call of the claude-code client's tools, served through the engine's tool server, and");
        builder.AppendLine("every call of the API clients, the claude-api and glm clients below - for every agent a");
        builder.AppendLine("command of this tool runs: a run's reasoning steps, its advisor and its reporter, and a");
        builder.AppendLine("side-task.");
        builder.AppendLine();
        AppendWrapped(builder, IsolationProse());
        builder.AppendLine();
        AppendWrapped(builder, ExecutionIsolationProse());
        builder.AppendLine();
        AppendWrapped(builder, ClaudeCodeClientProse());
        builder.AppendLine();
        AppendWrapped(builder, ToolRuntimeProse());
        builder.AppendLine();
        AppendWrapped(builder, ToolLoopProse());
        builder.AppendLine();
        AppendWrapped(builder, ClaudeApiClientProse());
        builder.AppendLine();
        AppendWrapped(builder, ZaiApiClientProse());
        builder.AppendLine();
        AppendWrapped(builder, StructuredOutputProse());

        return builder.ToString();
    }

    /// <summary>
    /// The sample file for the slot, from the names the providers the configuration init writes appoint: one comment
    /// naming the file, then each appointed name with nothing after its <c>=</c> but a comment saying what its value
    /// is - the shape a person copies, holding no value.
    /// </summary>
    private static IReadOnlyList<string> SlotSample()
    {
        return
        [
            "  # " + HarnessLayout.WorkflowsEnvSlotRelative + "/keys.env",
            .. Agents.AgentProviderTemplates.Read().Providers.SelectMany(provider =>
                provider.ApiKeyNames.Select(name => $"  {name}= # {DssHarness.Core.Secrets.AgentKeyStore.WhatHolds(provider)}")),
        ];
    }
}
