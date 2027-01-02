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
    /// The side-tasks topic: what a side-task is - an agent outside every workflow, a conversation between a person and
    /// one agent over the repository's main tree - the two commands, what the side-task's agent may do and may not, its
    /// model and effort, and where its records live.
    /// </summary>
    private static string RenderSideTasks()
    {
        var builder = new StringBuilder();
        var command = ToolPackage.Command;

        builder.AppendLine("SIDE-TASKS");
        builder.AppendLine();
        AppendWrapped(
            builder,
            "A side-task is an agent outside every workflow: a conversation between a person and one agent over the "
            + "repository's main tree, asked directly, with no step, no run and no limit of a run's. Every action the agent "
            + "asks for is still decided by the engine before it runs and recorded, as a step's is, and the user's hooks "
            + "stay off in its launches. No host serves either verb: a chat is the person's, on the machine the person "
            + "typed on.");
        builder.AppendLine();
        builder.AppendLine("Commands");
        builder.AppendLine($"  {command} {Agents.SideTasks.SideTaskService.RunCommand} [--prompt <text> | --prompt-file <path>] [--resume <task>] [--name <task>]");
        builder.AppendLine($"             [--model <code> | --tier <tier>] [--client <client>] [--effort <level> | --effort <code>=<level>...] [--json]");
        builder.AppendLine($"  {command} {Agents.SideTasks.SideTaskService.ListCommand} [--json]");
        builder.AppendLine();
        AppendWrapped(
            builder,
            $"In the terminal, by default, {Agents.SideTasks.SideTaskService.RunCommand} holds a chat: the person types a message "
            + "(a line ending in \\ goes on to the next); the agent's text streams as it comes and each action it takes is one "
            + "line as it is decided, a denial with its rule. Ctrl+C interrupts the agent's turn where it stands and leaves "
            + "the chat open, what was said kept - on a client that stores its conversations up to its last whole turn, what the "
            + "cut request used kept as the turn's; a second, /exit or the end of input ends it: a turn under way is cut and its result "
            + $"read - within {Agents.ClaudeCode.ClaudeCodeClient.InterruptBound.TotalSeconds:0} s - and the lines the agent had not taken are "
            + "dropped, so what the turn used, cost and spent is kept - a launch that ended on its own as the person left says "
            + "how, its error in a line, and what the end of a cut one left is a line of the chat as it ends; what was met "
            + "beside a stop on its way out - a launch's result that could not be written - then what a cut turn left, on a "
            + "client that stores its conversations, and what a stop of the command left are in the chat's last words, as a "
            + "one shot's answer says them after the stop's; a launch still waiting its turn at the gate - a limit "
            + "not lifted, its wait said in the chat - is never begun. Each interrupt says whether a turn of the agent's was "
            + "under way to cut, or none was and nothing is cut - the first while a launch waits at the gate among them, the "
            + "launch begun once the wait passes. /model <model> and /effort <level> - or "
            + "<code>=<level> for each model, or default for the model's own - change what the next message is sent with, "
            + "each checked as the command line's are, a new model keeping only the levels that name it and the one for "
            + "the rest; a launch at work gives way as the person leaving does, and the lines it never took - or took only "
            + "once the person had left, its turn cut at once - go on to the new one; /records prints where this side-task's records are; /help lists "
            + "these. With --prompt or --prompt-file it answers one message once, prints the agent's final text and exits - "
            + "what its launches left and could not take away, where no line of a wait told it, said once in the line it ends "
            + "on; "
            + "Ctrl+C there cuts its turn - a Claude Code launch's at that turn's result, an API client's request left where it "
            + "stands, what the provider had said it used counted and a cost it had said nothing of unknown - what it used "
            + "kept, and it ends "
            + $"interrupted ({HarnessExit.Cancelled}), a launch still waiting its turn at the gate or to be tried again never "
            + "begun; "
            + "--json answers with one document instead - its summary that line, what it used, cost and did every try's "
            + "together however it ended, its left everything the launches left, null "
            + "where they left nothing - and --json without a prompt is a usage error "
            + $"({HarnessExit.UsageError}), for a chat is no document; a --prompt-file that names no file, or names it by "
            + $"what the system takes no file by, is a usage error ({HarnessExit.UsageError}) too, and one the disk would not "
            + "let be looked at or give ends before anything is "
            + $"written, a file failure the harness met ({HarnessExit.FileFailed}). Where no turn runs - the side-task being set up, its "
            + "Claude Code made ready, another model made ready by /model - an interrupt stops what is under way: in one "
            + "shot the first, in a chat the second, and SIGTERM is one like any other. A side-task the person does not "
            + "name is named by the date and time it began - with the first words of its message in one shot; a chat is "
            + "named before its first message is typed, by the date and time alone. --name gives it one, refused "
            + $"({HarnessExit.Refused}) where another side-task holds that name, whose records are named as that one's, and where the file system takes no file of that name. "
            + $"An owner file that cannot be written for anything else - a full disk - ends the command, for a new side-task and one opened again alike, in that failure's code ({HarnessExit.FileFailed}). --resume opens a side-task again, going on "
            + "with its stored conversation - or, where the model it now runs on is reached by a client that is handed none, "
            + "from the conversation so far - on what the person last set it to run on: its tier with the tier's later "
            + "models, or the model named outright, unless --model or --tier names another; an --effort or a --client given "
            + $"stands over what it last ran with. --resume is refused ({HarnessExit.Refused}) where the name names no "
            + "side-task and where another process holds it open, and --name beside it is a usage error, for a side-task "
            + "opened again keeps its name. list-side-tasks lists them, newest first: each by its name, when it began and "
            + "last spoke, its model, its turns and cost (so far, while a turn of it runs: in --json costUsd is what its ended launches cost - a chat's launch stays open over many turns -, and costSoFar - usd, atLeast, uncounted - "
            + "that with what the launch under way has, or null where none has said any), whether it is open now; one that does not read is named with why and the way on beside "
            + "the others (unreadable in --json), the listing then ending in its code - one that could not be read just now to be looked at again, and none another process may hold open offered to be removed. The records' directory is named on every "
            + "exit, in text and in --json - or said to be none where the command stopped before any were written. Exit "
            + "codes: 0 ended as asked, and a chat 0 however the person leaves it once it has begun, but for a file of it "
            + "that could not be written as it ended; "
            + $"{HarnessExit.Cancelled} where the command itself is stopped from outside it once it has begun, and where interrupts "
            + "stop it before it began - while it is set up or opened again; "
            + $"{HarnessExit.UsageError} usage, among them an effort a model does not take; {HarnessExit.ConfigInvalid} "
            + "the configuration - a model no provider serves, no model to run on, a web search that does not resolve, a "
            + "program the slot names that does not read, and in one shot an agent the configuration keeps from starting; "
            + $"{HarnessExit.Refused} refused - a name taken or no "
            + "name a directory takes, a --resume naming no side-task or one open in another process, a record of what an "
            + "earlier process of it left running that holds the command itself, a .side-tasks "
            + "git does not ignore, a side-task started under an agent or whose starting processes could not be read, an "
            + "update of Claude Code refused - a session of "
            + "it running, or the machine's processes unread - and in one shot a key missing or the tool running "
            + $"elevated; {HarnessExit.ToolMissing} a client that cannot start where the entry that would serve first is on it - no claude, no npm; "
            + $"{HarnessExit.FileFailed} an owner file that cannot be written, which refuses it before anything is written, and a "
            + "file of it that could not be read or written - a full disk, a file another program holds - "
            + "which a chat says in a line of the chat where a turn or a launch met it, going on; one met before the chat "
            + "began ends it, its records named, and one met as it ended is said after the chat's own ending, which it makes "
            + $"{HarnessExit.FileFailed} where that was 0; "
            + $"{HarnessExit.Incomplete} the install of Claude Code could not reach the registry - an install is waited for to its end, told every "
            + $"{Waiting.Waits.SaidEvery.TotalMinutes:0} minutes; and in one "
            + $"shot besides, {HarnessExit.CommandFailed} the model failed past its retries and fallback, "
            + $"{HarnessExit.Incomplete} cut short by the account's limit, a stall or the clock, {HarnessExit.Cancelled} "
            + $"interrupted. {StoppedDocument}");
        builder.AppendLine();
        AppendWrapped(
            builder,
            "Its model is resolved as a step's: --model names one outright by its code, --tier a tier of tierConfig, "
            + "neither the configuration's defaults.agentTier; the provider, the keys and the client follow from the model, "
            + "and --client picks among the clients that reach it. On a tier the later models of its order are followed, and "
            + "said in the chat: a turn moves on at its first failure, a decline, a limit, a refused key or a model that "
            + "cannot be started. A one shot's turn, and each message of a chat whose client stores its conversations, whose "
            + "agent failed on every model it moved through is tried again - after "
            + $"{Agents.SideTasks.SideTaskService.RetryFirstWait.TotalSeconds:0} s, the wait doubled each time up to {Waiting.Waits.SaidEvery.TotalMinutes:0} "
            + "minutes, each wait said - for as long as it fails in a new way, and ends, said, once a try fails as an "
            + "earlier one did on the same model: a side-task has no limit of a run's, so no count of tries ends it, and an "
            + "interrupt ends a wait as it cuts a turn; a failure of the provider's service past its client's own tries, and "
            + "a refused key, are never tried again. A chat's launch held open is never tried again: it goes on from the "
            + "conversation so far, never from its first message, with the messages no turn answered sent on there. --effort is a step's effort on the "
            + "command line: one level for every "
            + "model, or code=level given again for each model that is to have its own, with all=<level> for the rest - "
            + "each checked against what the model takes. Its key is chosen as a step's is - the order of the list, or "
            + "least spent where balanceKeyUsage is on - and what it spends is counted against that key.");
        builder.AppendLine();
        AppendWrapped(
            builder,
            "What the side-task's agent may do is the person's own session's, over the main tree: every limit of a run's is "
            + "dropped - no restriction list (Web(...), Write(...), Read(...)), no allow list of pages, the web search over "
            + "every configured source turned on with no maxPerStep, no cap on money, turns or time, all four capabilities, "
            + "the main tree its writable root, the worktree rules and the protected paths off - so it can edit "
            + ".harness-config/config.json to add a search source as the person could. It runs no command line: it "
            + $"reads the history through {Agents.Runtime.AgentTools.GitHistory} and this tool's own state through "
            + $"{Agents.Runtime.AgentTools.HarnessRead}, as a step's agent does; and it runs one program over the main tree through "
            + $"{Agents.AgentProgramCalls.ToolName}, holding the main tree's lock while the program runs. Where the repository declares legs it is "
            + "given the leg tools a reason step's agent is - measure, list_tests, build_leg and, where it declares runners, run_runner - "
            + "run over the main tree as the person's own build there would be, by the ground each turn runs on - each "
            + "reading .harness-config as the main tree's HEAD holds it, so while the side-task's agent, or anyone, leaves a "
            + "file there changed - an action file written, config.json edited - every call runs nothing, naming each file to "
            + "commit or revert. One write "
            + "at a time: every write tool of the side-task's agent - the graph tool's edit among them, never its reads - "
            + "holds the main tree's lock for its duration, as the engine's folds and commits do - each side waits the other "
            + "out - and a leg tool's legs hold it in their run's order: each that works in the main tree once its machine "
            + "admits it, for its work, never while it waits for its slot, a long leg holding the folds back for as long as "
            + "it runs; the chat says when its write or its legs waited; and a lock that cannot be taken refuses the write "
            + "or the legs it was taken for, saying why, the chat going on. An edit of "
            + "config.json - a search source added, a provider changed - reaches the run's steps that start after it and "
            + "never one under way, for the agents' configuration is read when each step starts, as its prompts are; the "
            + "chat says so where a run is live and a file tool of the runtime's wrote it. Its web_search asks one more source beside the configured ones: native, the provider's "
            + "own search - on the Claude API a request of the harness's own whose only tool is the provider's search, asked "
            + "with the model and key serving the side-task when the agent asks and through that key's gate as every request "
            + "is, asking for a quarter of the most a reply of that model holds - twice as much, up to the most, where its "
            + "answer was cut off before the search returned anything - and naming no number of searches, the model "
            + "searching as often as the query needs, what it costs - each search among it - counted then to that model and key, a failure of it - a gate held past the longest wait "
            + "among them - one failed part of the search saying why; on Claude "
            + "Code its own WebSearch kept in the side-task's tools; on Z.AI none - and web_fetch and web_download take any address. What "
            + "stays, and why: the built-in refusals - no agent while the tool runs elevated, no file tool's read or write of "
            + "a credential slot, a Claude Code directory or a place the user keeps credentials in, no verb of this tool's "
            + "that reads a credential slot or writes its state ('help agent-clients' names them) - each refused to the agent "
            + "and said in the chat for the person to do by hand; git's own files (Write(.git/**)), written by git's verbs "
            + "and this tool's, never by an agent's file tool; a folder of the main tree that holds a .git of its own - another "
            + "repository, or another worktree - whose files are none of the main tree's, refused by its name with nothing "
            + "written, while a submodule the main tree records is edited as the tree is: "
            + $"{Agents.SideTasks.SideTaskService.EditCheckoutOption} <folder> lets the agent edit that one, kept for the side-task, a --resume adding to them; the tool's own state, written only by its verbs; each search "
            + "source's own pace and rate limits; and run-side-task itself, which refuses itself where it is started under "
            + "an agent: where its mark (DSSHARNESS_UNDER_AGENT) is set, or where a process of this tool's is among the "
            + "ones that started it - the process tree, walked parent by "
            + "parent, a process that took a freed id never read as a parent, the tool's own runtime told by the file it runs "
            + "where the table gives one (the installed tool, a build's program, the runtime running the tool's assembly) and "
            + "by its name only where it gives none, so a launcher of the tool's name - a script, another program's shim - is "
            + "none; one detached from the agent's tree (at, a tmux server, a double fork) is told by the mark alone, and a "
            + "tree that could not be read is refused saying why; each refusal says which made the command an agent's (the "
            + "mark, the process of this tool's by its name and id, so a side-task any process of this tool's starts is "
            + "refused, or why the tree could not be read) and that a person starts one from "
            + $"{Agents.AgentAncestryAnswer.APersonsShell} - a side-task is a person's own conversation, and no agent starts "
            + "another. The main tree is the side-task's working directory and holds the credential slots: a build, test or "
            + "runner the leg tools run over it is the repository's own code, and reads what it opens, for the policy "
            + "decides what a call names, not what a program reads; what the operating system's isolation holds beneath the "
            + "policy, 'help agent-clients' says.");
        builder.AppendLine();
        AppendWrapped(
            builder,
            "It may use the codebase graph, unlimited: a graph of its own under its records (graph/), seeded from the "
            + "newest the repository holds - a run's, another side-task's or the main checkout's own - when it opens, then incremental, synced behind "
            + "its agent's writes, none of which waits for it - by the paths a file tool of the runtime's wrote - and whole "
            + "after a runner that writes the tree, the graph tool answering from what was written before it was asked; a sync that cannot be "
            + "made is a line of its graph's sync log naming what the graph owes, said in the chat, the write standing. The graph tool is offered "
            + "among its agent's own with every operation, edit among them, on every client - what it reads and what an edit writes asked of the side-task's own "
            + "policy, and no narrowing of its reads. Pull, not push, as for a step with the tool: nothing of the graph is pushed "
            + "into its messages - each reaches the agent as the person typed it, on every client, a line posted to a Claude Code "
            + "launch held open for a chat among them - and the repository map, made once from the base as it stands when it "
            + $"is first asked for, and the context pack of each message the person types, made as its first page is asked, are asked of the tool's {CodebaseGraphTool.NameOf(GraphOp.Map)} "
            + $"and {CodebaseGraphTool.NameOf(GraphOp.Pack)}, from page 1, {CodebaseGraphTool.NameOf(GraphOp.Find)} breaking its ties by how near each node is to the last message's work. --no-graph turns all "
            + "of it off for one side-task; a graph that cannot be made takes nothing away from the conversation, and the "
            + "side-task says once that it runs without its graph, and why - as the chat's first line, or beside a one "
            + "shot's records - its graph.jsonl naming why no pack is given.");
        builder.AppendLine();
        AppendWrapped(
            builder,
            "Its records live in .side-tasks/<task>/ at the repository's root, written by the tool alone and kept until a "
            + "person removes the directory: turns.jsonl (its turns, each a line written as it ends - never every turn again - "
            + "with its client, provider, model and effort, what it used and cost, and what the agent ran under, a turn its "
            + "launch's ending is said of written over by a later line), task.json (how it stands, what it runs on, what it used "
            + "and cost in all, and how far turns.jsonl reads - one an earlier release wrote holds its turns itself, and reads as "
            + "it was written), the stored stream (stream.jsonl, its id beside it in stream.id, a new one each time the stream is made) and the transcript as a "
            + "person reads it (transcript.md), each action decided (tools.json holds the offered table), each denial "
            + "(denials.jsonl) and each search, fetch and download (web.jsonl), each leg tool call's records ("
            + $"{ReportText.Listed(Agents.AgentLegCalls.Directories.Select(each => $"{each.Directory}/"), "and")}, a folder for each call), committed/ (each commit's .harness-config those calls read, one copy for each address of it - a digest of what it holds and of the build of the tool that writes it - written once and read by every call whose commit holds it, its files read-only and handed to no step - read by the tool, and by a build it hands a CMake toolchain's file or a value of its host's env there, a step whose program, start, word or env value lies in it started at, in and handed a copy of the call's own in the call's folder), the stored conversation under sessions/ where "
            + $"its client stores one, where it has its graph, graph/, and {OrchestratorLayout.StepPagesDirectoryName}/ - the whole result of each ask of more than one page its graph tool answered, and where each page of a call's whole result read_result reads begins, which the chat's later pages read. On Linux and macOS, {OrchestratorLayout.ChildrenDirectoryName}/ records the session or process group what a leg tool call starts leads while anything is in it; once the process that started it has gone, the next run-side-task of the side-task - opened again, or begun by --name - ends it before anything of it runs, once every refusal of the command, of the claim and - opened again - of its set-up has passed (begun by --name at its claim, opened again once its set-up has passed, under its claim), refused (13), nothing changed, where it holds the command itself, and list-side-tasks ends it over every side-task it lists, as every command over an orchestrator ends what its steps left, each said in a line and in --json's ended. Beside the directory, <task>.owner.json names the process that holds the side-task "
            + "open, claimed before anything is written and task.json written inside the claim, so two commands never "
            + "take one name; a dead one is reclaimed and said, and one that does not read refuses every claim while it stays so, "
            + "saying so - removed once the process that wrote it has ended, the side-task is claimed again. A side-task whose turn "
            + "outgrew the model's context - a "
            + "chat's, or a one shot's, which is asked for a handoff before it does and prints it ('help agent-clients') - keeps no stored conversation to go on with, for handed again it would meet the "
            + "same wall: its next message, in the chat or in a --resume, begins a new conversation from the engine's "
            + "compaction of it, made as a step's conversation is - the whole conversation since the last compaction, the "
            + "person's messages as they were said - and said once, as the turn given it begins. The directory is on the "
            + "tree's floor: sync never carries it to a host's copy "
            + "and no agent's worktree is seeded with it.");

        return builder.ToString();
    }
}
