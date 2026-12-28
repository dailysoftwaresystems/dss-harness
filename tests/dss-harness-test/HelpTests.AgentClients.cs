using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using DssHarness.Core.Anchors;
using DssHarness.Core.Ci;
using DssHarness.Core.Agents.Policy;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Help;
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
using DssHarness.Core.Sync;

namespace DssHarness.Tests;

public sealed partial class HelpTests
{
    /// <summary>
    /// The agent-clients topic says the gate: one lane per provider and key, the client's parallel bound with the
    /// built-in's own beside it, each client entering it at its own seam - an API client for each request, its input
    /// estimated as the codebase's tokens are, claude-code for each launch - the API clients' optional buckets, the 429
    /// cool-down every limit sets, a wait said and ended by the pause - and the README says the same.
    /// </summary>
    [Fact]
    public async Task AgentClientsTopic_SaysTheGateOfOneLanePerProviderAndKey()
    {
        var prose = Prose.Words(HelpText.Of("agent-clients").StandardOutput);

        Assert.Contains(
            "The requests of one provider and one key go through one lane of the gate: at most "
                + $"agentClients.<client>.maxParallel of them under way at once ({string.Join(", ", DssHarness.Core.Agents.ClientGateSettings.BuiltIn.Select(bound => $"{bound.Key} {bound.Value}"))} "
                + "where the entry says none; a client that signs in with a login is one lane by its client, and two keys of one "
                + "provider two lanes, keyed by a hash of the key). The API clients enter the lane for each request they send, its "
                + $"input counted as it enters (estimated, its bytes over {DssHarness.Core.Codebase.EstimatedTokens.BytesPerToken}); "
                + "claude-code, whose requests the engine cannot see one by one, is held in the lane for each launch.",
            prose,
            StringComparison.Ordinal);
        Assert.Contains(
            "inputTokensPerMinute (a request more than the bucket holds goes in alone once the bucket is empty)",
            prose,
            StringComparison.Ordinal);
        Assert.Contains(
            "a 429's cool-down, set by every rate limit and account limit a request or a launch meets from when the provider "
                + "says it lifts, holding what its failure covers: a model's rate limit holds that model's requests on the lane, an "
                + "account's limit every request of it, a later or longer one holding past a sooner one. The claude-api client's own "
                + "web search enters the lane too. A wait at the gate is said as it is waited, and the run's pause ends it; a "
                + "cool-down past the client's maxRetryWaitSeconds is waited by no client - an API client meets it as the limit it "
                + "is, which moves the step as a 429 naming that wait does, and a claude-code launch it holds is not begun, the step "
                + "moved to an entry the cool-down does not hold.",
            prose,
            StringComparison.Ordinal);
        Assert.Contains(
            "Left out, the provider's answers pace the client; the orchestrator's maxReasoningAgents bounds agents beside the gate, and both apply",
            prose,
            StringComparison.Ordinal);

        var readme = Prose.Document("README.md");

        Assert.Contains(
            "The requests of one provider and one key go through one lane of the gate: at most "
                + "`agentClients.<client>.maxParallel` of them under way at once (3 for claude-code, 4 for claude-api and 2 for glm where",
            readme,
            StringComparison.Ordinal);
        Assert.Contains(
            "The API clients enter the lane for each request they send, its input counted as it enters (estimated, its bytes over "
                + $"{DssHarness.Core.Codebase.EstimatedTokens.BytesPerToken}); `claude-code`, whose requests the engine cannot see one by one, is held in the lane for each launch.",
            readme,
            StringComparison.Ordinal);
        Assert.Contains(
            "holding what its failure covers: a model's rate limit holds that model's requests on the lane, an account's limit "
                + "every request of it, a later or longer one holding past a sooner one. The `claude-api` client's own web search "
                + "enters the lane too. A wait at the gate is said as it is waited, and the run's pause ends it; a cool-down past "
                + "the client's `maxRetryWaitSeconds` is waited by no client - an API client meets it as the limit it is, which "
                + "moves the step as a 429 naming that wait does, and a `claude-code` launch it holds is not begun, the step moved "
                + "to an entry the cool-down does not hold.",
            readme,
            StringComparison.Ordinal);
    }

    /// <summary>
    /// The agent-clients topic says what this build does with keys and what the engine does with them: claude-code reads
    /// none, choosing one is the engine's where it runs a run's steps - the first the slot holds, or the least spent
    /// under balanceKeyUsage - what each key spent recorded by its name, and each request through the gate - and
    /// validate-workflow says the prices and the missing keys of a definition's steps; the workflows topic that a
    /// step's tier is one of tierConfig's.
    /// </summary>
    [Fact]
    public async Task AgentClientsTopic_SaysChoosingAKeyIsTheEngines_AndWhatValidateWorkflowSays_AndAStepsTierIsTierConfigs()
    {
        var prose = Prose.Words(HelpText.Of("agent-clients").StandardOutput);

        Assert.Contains(
            "claude-code signs in by its entry's auth (agentClients.claude-code.auth, one of login, apiKey, oauthToken, authToken): login, "
                + "the machine's login, where nothing is said, reading no key at all; apiKey, its provider's keys in their order; oauthToken or "
                + "authToken, the token the slot holds under the entry's token (CLAUDE_CODE_OAUTH_TOKEN or ANTHROPIC_AUTH_TOKEN where it names "
                + "none) - a name and never a token, appointed once beside every provider's keys. Its configDir and executable name the "
                + "variables of the slot that hold a specific login's Claude Code directory and a program to start in place of npm's "
                + "(CLAUDE_CONFIG_DIR and CLAUDE_EXECUTABLE where they name none), appointed once the same way and never a key; a launch is "
                + "to sign in from that directory where the slot holds it, else from the tool's own CLAUDE_CONFIG_DIR, else from Claude "
                + "Code's own. A launch is given that credential and no "
                + "other, whatever the tool's own environment holds; claude-api and glm sign each request with their provider's keys. "
                + "Choosing a key is the engine's, where it runs a run's steps: a step starts on the first key of its model's provider the "
                + "slot holds and no remembered limit covers, or - where balanceKeyUsage is on (off unless turned on) - on the one that has "
                + "spent least in the last seven days, counted back from the moment it starts, keys that spent alike in the list's order, "
                + "whatever tier, model, step, run or side-task spent it; the key is kept for the step, its conversation staying with one "
                + "account, and a limit or a rejected key moves it to the next in the same order. What a key spent is what the engine "
                + $"counts for each request served with it, at the configuration's prices - or, for a Claude Code launch, what the launch reports - recorded by the key's name (never its value) in {HarnessLayout.OrchestratorsDirectoryName}/.key-spend/<week>.jsonl, "
                + "a file for each week named by its first day, one line for each key and model of each entry of a step's order that ran - "
                + "one that was stopped or refused on its way among them - appended to the file of its week, so a run that moved keys while "
                + "it worked books what each key spent to that key, a key's week read of this week's file and the last's, and a week's file "
                + "dropped whole, after an entry's line, once its week ended seven days before that entry, a file another program holds "
                + $"waited for and what cannot be dropped said apart from the line, which stands; "
                + "what the same key spends elsewhere - another repository, another machine, another tool - is not "
                + "seen. Each request an API client sends, and each Claude Code launch, goes through the gate of its provider and key "
                + "(below), beside the orchestrator's maxReasoningAgents.",
            prose,
            StringComparison.Ordinal);
        Assert.Contains(
            "validate-workflow says, under the line that says a definition holds, every step's models and levels, each provider's "
                + "prices for the models its steps may run on and the date they were read, and each key a step's model would read that "
                + "the slot lacks, or holds and cannot be used, with the steps that would read it.",
            prose,
            StringComparison.Ordinal);

        // A step's tier is one of tierConfig's, the section the configuration holds tiers under.
        Assert.Contains(
            "reason.tier a name for a class of model: one of the configuration's tierConfig, its models in the order they are tried",
            Prose.Words(HelpText.Of("workflows").StandardOutput),
            StringComparison.Ordinal);

        // A step's order is entries of a model and one of its provider's keys, each model's keys before the next model,
        // and a model named outright has none after its own keys.
        Assert.Contains(
            "The tiers a step runs on are tierConfig's: each tier its models in the order they are tried, the first serving "
                + "a step on the tier and the rest its fallback - a step's order as entries of a model and one of its "
                + "provider's keys, each model's keys before the next model, and a model named outright, on the step or in "
                + "its agent definition, running on that model with none after it ('help agent-definitions')",
            prose,
            StringComparison.Ordinal);

        // A step that goes on with another's work is given each thing of it once, one an answer goes on with the continuation
        // record, nothing of it cut, its pages by read_result - and the first user message's parts - the record only of a new
        // conversation - with the message kept as user.md.
        Assert.Contains(
            "A step that goes on with another step's work is given each thing of that work once, in its first message: "
                + "what that step was asked, by an id; its notes and its answer whole, but the lists it left empty and what the"
                + " task already holds word for word, which are named; its handoff; what it ran that none of these tells, each "
                + "call by its number with what it came to, those the files may have changed under since apart, to be asked "
                + "anew; the last red build or test; what a person decided; and every file changed. The work is the agent's whole one: "
                + "that step is the one that answered last, whatever step wrote in its tree since is named, and every step that "
                + "ended is in one file the message names, each appended there once, and a step that still waits is said by where its notes "
                + "are. read_result gives each answer named there by the call's number, and the work's "
                + $"conversation, which is not sent, by '{DssHarness.Core.Agents.Runtime.KeptResults.ContinuationId}', the "
                + "newest iteration first. The next attempt of a step that was cut off is told its calls in the same way, in "
                + "the engine's handoff, those of every attempt before it that the last handoff its agent wrote does not name among them, with the conversation of each since by an id. "
                + "A step whose own work an answer goes on with, on a launch that begins a conversation of its own, is given the engine's record of that work: the continuation record, "
                + "text put "
                + "together from the step directories of the agent - what it is, the last iterations of the newest attempt word "
                + "for word from its stored stream, the newest first and every one of them, every run of the attempt numbered as "
                + "one, each message the engine sent the agent in its place, then the handoff, the last red build or test, the "
                + "steps so far, the oldest first, with each one's notes and output whole - a work's earlier visits named by the file "
                + "the run keeps them in as it goes, each written there once - and every file changed - where the run keeps the "
                + "visits, and in the record of a step's own work an answer goes on with, named by the log of the changes of the "
                + $"files, {DssHarness.Core.Agents.AgentChangedPaths.FileName}, each change a line written there once and the record saying only "
                + "the lines it added - nothing in it "
                + "written or shortened by a model, and nothing of it cut. It is kept whole among the results of the conversation "
                + "it begins and laid in pages as every long answer is: the step's first message holds its first page, an index "
                + $"of the pages each part of it is on, and how read_result with id '{DssHarness.Core.Agents.Runtime.KeptResults.ContinuationId}' gives every page of it, "
                + "every step's alike; "
                + $"what it reads is copied to the step's own {DssHarness.Core.Orchestration.OrchestratorLayout.HandedDirectoryName}/{DssHarness.Core.Agents.AgentContinuation.CopiesFolder}/ - "
                + $"the earlier visits' file, their notes and outputs and the log of the files changed, once each, to the first visit's own "
                + $"{DssHarness.Core.Orchestration.OrchestratorLayout.HandedDirectoryName}/{DssHarness.Core.Agents.AgentContinuedVisits.FolderName}/ (the log of a "
                + "step's own work that goes on with no visits to the step's own) - "
                + "which the tool alone writes and the agent reads, never where it writes; the record names each copy, the visits' "
                + "file and the log by its path to a step that reads files, to any other by the id read_result reads it by. "
                + "The record of a step's own work an "
                + "answer goes on with, on a launch that begins a conversation of its own (a client no conversation can be handed to, or a fallback to another client or provider), is written whole at the first answer, and "
                + "each answer after it appends its own part alone - the iterations since the part before, the newest first, and "
                + "what changed since - which the step's first message holds in place of the record's first page; the step's "
                + "stream is copied from where the copy before ended, and each result it names once - each answer reads of the "
                + "stream what it gained since the answer before alone within a session - a session's first answer reads it once - "
                + "never the stream whole again, and the record's pages are laid "
                + "on from its last page over the part alone, the marks of its new pages appended to a log beside it, so "
                + "read_result finds them with that page read alone, never laying the record whole "
                + "again.",
            prose,
            StringComparison.Ordinal);
        Assert.Contains(
            "The record is made and sent only where the conversation is a new one - every launch on claude-code, and on the "
                + "API clients a conversation that cannot be gone on with - for a handed conversation goes on with one more "
                + "user message alone, and an answer that goes on in one writes no record; where the attempt's first launch "
                + "sends it, it is made before the attempt begins, so a record it reads that does not read refuses the step "
                + "with no attempt begun, and an attempt whose first launch cannot begin - none of its first model's keys held, its "
                + "client or price refusing it - makes none; "
                + $"the message as sent is kept in the step's {OrchestratorLayout.StepUserFileName}, masked.",
            prose,
            StringComparison.Ordinal);

        // The handoff asked before the context is full, on every client alike.
        const string Handed = "An agent is asked for a handoff before its conversation is full. After each answer the runner tells, "
                + "in the step's stream (ContextFill), what the conversation holds by the provider's own count; and as each "
                + "call is answered it weighs what was put in since, by the tokens a byte took in this conversation so far. Once one more "
                + "answer as large as the largest would leave no room for the question and its answer - what the client "
                + "keeps back of the context counted off, 28,000 tokens on claude-code, and on the API clients what a request lets its answer take - the question goes to the agent "
                + "with its last calls' answers. Where a schema holds the agent's answers, every asking of a handoff, a pause's too, says where it stands in one: in notes, with output null. A call's answer there is no room for is held back unseen, and the agent told how to have it in the next conversation - a view is made again, any other answer is kept whole for read_result - and the question goes with it. Nothing is cut: the answer after the question may still run calls, to finish what it is in; each "
                + "call after it is refused, and where three more answers give no handoff the run ends without one, on every client alike. The step ends ContextHandedOff on what the agent left, which asks its "
                + "limit's question as a full context does. A conversation its first request fills, and one that fills before the "
                + "handoff is given, end ContextExhausted. A side-task's one shot is handed off the same way: it prints what its "
                + "agent left, and says that a message with --resume goes on with it. A chat is not, for its person waits for the answer.";
        Assert.Contains(Handed, prose, StringComparison.Ordinal);
        Assert.Contains(Handed, Prose.Document("README.md").Replace("`", string.Empty, StringComparison.Ordinal), StringComparison.Ordinal);

        // The compaction: made where a full context is answered compact - a side-task its own by itself - the
        // engine's own reduction of the attempt's every run, its bounds said, a new conversation on every client.
        Assert.Contains(
            "A step whose conversation has filled its model's context ends ContextExhausted, and where its limit's question "
                + "is answered compact the engine compacts the conversation - a side-task compacts its own by itself - "
                + "and no model does: a reduction worked out from the stored stream of the attempt, every run of it, the same "
                + "input always the same record - the run context and the task whole as they were first sent, the "
                + "handoff the agent left as the conversation ended, where its work stands as the agent last kept it (keep_standing) and the files the tree of one that writes says it changed, the last "
                + $"{DssHarness.Core.Agents.AgentCompactionBounds.LastIterations} iterations word for word, every earlier message of the agent its text whole "
                + "with its thinking left out, every earlier call one line (the tool, its input cut at callInputChars, how it "
                + "ended and, to a step that reads files, the path where its input names one), every earlier result left out, and every message the engine sent "
                + "since the first whole. Of an attempt whose agent handed itself off before, that is what came since the handoff the "
                + "newest covers: what it covers is kept word for word, a conversation at a time by read_result, from the one id the "
                + "record names, and only what a person or a plan update said then is told still. Where a handoff ended the conversation "
                + "its last iterations are kept so too, none of them word for word in the record, for it was written with them in view. The reduced part is at most agentContext.compaction.reducedChars "
                + $"({DssHarness.Core.Agents.AgentCompactionBounds.DefaultReducedChars}); of a call's input past callInputChars "
                + $"({DssHarness.Core.Agents.AgentCompactionBounds.DefaultCallInputChars}) its head stands there, and the whole is named by the id read_result gives it by; where the reduced part is more, the "
                + "oldest messages of the agent are given by reference instead, oldest first, until it fits - each kept whole among "
                + "the step's results by the compaction, once, by the id read_result gives it by, every step's alike - and the record says how many were; nothing of one is cut.",
            prose,
            StringComparison.Ordinal);
        Assert.Contains(
            "It begins a new conversation, on every client - the record is the first message of one and the old is kept "
                + "whole, never edited or sent again - said in the step's stream as Compacted and counted in its result once, "
                + "as the first launch given it begins the conversation - an API client's first answer begun, a claude-code "
                + "call run or turn ended, or the launch ending any way but NotStarted - so a run never started (its client "
                + "missing, its model unpriced, the client refusing it, a model the plan does not serve) or held at the gate "
                + "compacted nothing, and a retry or a move is given the same record and counts no other; a "
                + "side-task's compaction is said and counted the same way, its record carried before the person's next "
                + "message; an attempt compacted again is reduced whole again, its earlier records never copied into the next, and a later "
                + "launch's first message is read as its task alone, never the record it carried; a claude-code child is "
                + "started with DISABLE_COMPACT=1, so it never compacts by itself and a full context ends the step ContextExhausted, "
                + "and with CLAUDE_CODE_PROMPT_CACHE_TTL and CLAUDE_CODE_SUBAGENT_PROMPT_CACHE_TTL at agentClients.claude-code.cacheTtl "
                + "(5m or 1h, 5m where nothing is said), the one say on its caching - every other name Claude Code caches by set "
                + "off, as below - so a login's own hour - a Claude subscription's main conversation caches an "
                + "hour by default, each write priced at the hour's rate - is never paid for requests that come seconds apart.",
            prose,
            StringComparison.Ordinal);

        // The envelope said in words where the wire holds no schema: a message of its own after the first, so the first
        // message is the parts alone.
        Assert.Contains(
            $"the {DssHarness.Core.Agents.ZaiApi.ZaiApiClient.ClientName} client, whose wire holds no answer to a schema, says it "
                + "in words in a message of its own after the step's first, in every conversation the step begins, and asks an "
                + "answer that read as no JSON again in JSON alone",
            prose,
            StringComparison.Ordinal);

        // A side-task's own search on the Claude API, asked as the side-task stands when the agent asks it.
        Assert.Contains(
            "on the Claude API a request of the harness's own whose only tool is the provider's search, asked "
                + "with the model and key serving the side-task when the agent asks and through that key's gate as every request "
                + "is, asking for a quarter of the most a reply of that model holds - twice as much, up to the most, where its "
                + "answer was cut off before the search returned anything - and naming no number of searches, the model "
                + "searching as often as the query needs, what it costs - each search among it - counted then to that model and key, a failure of it - a gate held past the longest wait "
                + "among them - one failed part of the search saying why;",
            Prose.Words(HelpText.Of("side-tasks").StandardOutput),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// The agent-clients topic says which Claude Code the tool uses and why - npm's, and never a native launcher -,
    /// that a run which needs it needs npm, what the tool runs to install it and bring it up to date, what it never
    /// runs - beside a session of that installation, each kind of process that counts as one said, a claude installed
    /// otherwise whose program is read not counting, and a table read by names alone refusing -, that a slot
    /// that cannot give a named program is refused rather than passed over, that what npm holds is said after every
    /// change, the two ways to turn it off, and that no key is read from the process environment.
    /// </summary>
    [Fact]
    public async Task AgentClientsTopic_SaysWhichClaudeCodeItUses()
    {
        var prose = Prose.Words(HelpText.Of("agent-clients").StandardOutput);

        Assert.Contains("The Claude Code this tool uses is the one npm installs, and no other", prose, StringComparison.Ordinal);
        Assert.Contains($"'npm install -g @anthropic-ai/claude-code@{DssHarness.Core.Agents.ClaudeCode.ClaudeCodeUpdateService.Needed}'", prose, StringComparison.Ordinal);
        Assert.Contains($"`{DssHarness.Core.Agents.ClaudeCode.ClaudeCodeUpdateService.InstallCommand()}` - never with sudo, never past the version needed", Prose.Document("README.md"), StringComparison.Ordinal);
        Assert.Contains("never with sudo, never 'npm update -g', never past the version needed", prose, StringComparison.Ordinal);
        Assert.Contains(
            "never beside a session of that installation that is running (its program, node running its script, a claude node runs, or a "
                + "claude whose program the machine will not say, such as another user's on Linux; a claude installed any other way whose "
                + "program it names does not count, and a process table read by names alone refuses the change)",
            prose,
            StringComparison.Ordinal);
        Assert.Contains("a slot that cannot give it is refused, never passed over for npm's", prose, StringComparison.Ordinal);
        Assert.Contains("After a change, whether it ran or failed, what npm holds since is said.", prose, StringComparison.Ordinal);
        Assert.Contains("and no key is ever read from the process environment", prose, StringComparison.Ordinal);
        Assert.Contains("A run that needs a Claude model through the claude-code client needs npm, and no other run", prose, StringComparison.Ordinal);
        Assert.Contains("CLAUDE_EXECUTABLE", prose, StringComparison.Ordinal);
        Assert.Contains("agentClients.<client>.update", prose, StringComparison.Ordinal);
        Assert.Contains("DISABLE_UPDATES", prose, StringComparison.Ordinal);
    }
}
