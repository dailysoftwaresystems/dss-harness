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
    /// The harness's own tools, built for the API clients: each from the one table that gives them, its bounds from the
    /// types that hold them, the paths, the leg tools and the fetch each from its owner.
    /// </summary>
    private static string ToolRuntimeProse()
    {
        var tools = string.Join(
            "; ",
            Agents.Runtime.AgentTools.Registry.Select(tool => $"{tool.Name} ({tool.Needs.ToString().ToLowerInvariant()}{(tool.Barrier ? ", alone in its turn" : string.Empty)})"));
        var anyGround = Agents.Runtime.AgentTools.Registry.Where(tool => !tool.ByCapability && tool.OfTheRun).Select(tool => tool.Name).ToList();

        return "The tool runtime is the harness's own tools, built for the API clients to give their agents in place of a "
            + "client's own - the claude-api and glm clients below - and serving the claude-code client every one of them "
            + "through the engine's tool server, each under the "
            + $"capability that gives it: {tools}; the run's {ReportText.Listed(anyGround, "and")} wherever the run gives {(anyGround.Count == 1 ? "it" : "them")}, whatever the step's "
            + $"capabilities. Every step is given {Agents.Runtime.AgentTools.ReadResult}, whatever its capabilities and whether it is given any other tool: it reads the step's own conversation's records alone - its calls' answers, the messages a compaction gave, the continuation record and a file the engine handed the conversation - each by its id, a page at a time. "
            + "The run's reporter is given "
            + $"{string.Join(", ", Agents.Runtime.AgentTools.ReportersTools.Select(tool => tool.Name))}, "
            + "those that read inside its one root, and no other. "
            + $"The page {Agents.Runtime.AgentTools.DocumentAddress} says each tool: its name on each client, its input, what it answers and may touch, and what it refuses. "
            + "Each call is decided before it runs and recorded: a tool the step was not given, or "
            + "an input its schema does not hold, is refused with how the tool is called; a path is read against the agent's "
            + "working directory, refused spelled empty, with a NUL or a leading ~ - on Windows also a share or a device's "
            + $"prefix, a device's name ({ReportText.Listed([.. Agents.Runtime.ConfinedPaths.DeviceNames.Take(4), "the rest"], "and")}), "
            + "a drive's own directory (C:x) or an alternate data stream - its links followed as the system follows them, through a directory this process may pass and not list too (one whose links cannot be followed, whose way it cannot hold, or whose text on the way the system takes as no path, refused as undecided, and under an isolation so is one through a place that moved while it was judged, or by a name the system gives that leads elsewhere, and every path on a volume that cannot tell a file from every other - FAT, or a share that passes no file's number - so an isolated agent's reads on such a volume are refused, naming why) and held to the agent's roots, each compared as its own file "
            + "system names it: a read inside one of them, a write inside a writable one and through no link below it (a "
            + "file is read through the file as it was opened, where the open file stands decided again before a byte "
            + "passes - opened never to wait, so a pipe put there is refused - and a file written, a directory made, and a "
            + "file or a directory moved or deleted is acted on relative to its directory held from the writable root it was "
            + "decided in, every entry on the way opened as itself, so a link put in place between the check and the act, or "
            + "swapped in while it acts, reaches nothing and the call is refused naming it; a directory listed goes by its "
            + "path, so a link put in place of one lists names, never a byte of a file); then the policy above is asked of it, and "
            + "a deleting or moving tool is a write to every path it touches, at both ends of a move - what it takes away, each "
            + "path it deletes and a move's source, decided as a delete, which a step's writes hold back but where the step made "
            + "the path itself, git asked of each file as the call is decided. A directory deleted or "
            + $"moved is refused where it is a root, holds a link, holds a path that may not be taken away or holds more than "
            + $"{Agents.Runtime.AgentTools.MostDeletedEntries:N0} entries. A file of any size is viewed, a page at a time - its pages "
            + "laid once by streaming it, any page read by seeking to its mark, a line wider than a page given in pieces - and "
            + "edited, copied through a block at a time with the edit made on the way; search_files reads every file whatever "
            + "its size, a line at a time, its pattern matched in time linear in each line, so one that needs backtracking - a "
            + "backreference, a lookaround, an atomic group - is refused, naming what it holds. Every file find_files matches "
            + "and every line search_files matches is given, with as many lines of context as are asked - each file beneath the "
            + "directory searched decided as its own read, so one that holds a credential slot (the main checkout holds the "
            + "tool's own) is searched with the slot's files left out and counted, never read. "
            + $"{Agents.Runtime.AgentGlob.Grammar} One whose brace or bracket nothing closes is refused, and one that takes no file is "
            + "answered so, never as files in which no line matches. Both leave the harness's own files below the directory out - "
            + ".harness-config and what it keeps beside it - and say in one line how many and the path that reaches them; "
            + "search_files given a file as its path searches that file. "
            + $"{Agents.Runtime.AgentTools.GitHistory} reads the history of the git repository the agent's working directory is in "
            + $"through the harness's own git - {string.Join(", ", Agents.Runtime.GitHistoryTool.Operations.Select(operation => operation.Op))}, "
            + "each operation taking its own members alone - every commit a call names an object, never a text: "
            + $"{Agents.Runtime.AgentCommit.Named}; the harness resolves it to one commit's whole id - an id by the repository's "
            + "objects alone, never through a ref's name, none or several commits it begins refused - and walks the steps itself, so no word of "
            + "git's revision grammar comes from the call - every file an answer "
            + "would show decided as its own read, one the agent may not read left out and counted, never shown, and no filter "
            + "the configuration names - whatever the tree's attributes ask of it - external diff, text conversion or hook run. "
            + "Its grep leaves the harness's own files out as search_files does, and given a path searches that file or directory alone. "
            + $"{Agents.Runtime.AgentTools.HarnessRead} runs one of this tool's own verbs that read local state alone - "
            + $"{string.Join(", ", Agents.Runtime.HarnessReadVerbs.Served.Select(verb => verb.Name))} - as a child of the tool in the "
            + "agent's working directory, run as a phase is, with the environment every child of an agent has, and answers with "
            + "what the verb answers, its JSON document where it has one - but "
            + $"{ReportText.Listed(Agents.Runtime.HarnessReadVerbs.Served.Where(verb => verb.Form == Agents.Runtime.HarnessReadForm.Either).Select(verb => verb.Name), "and")} answer in their text, many times shorter, and in the document where json asks it; each of the verb's options is a member of its own, "
            + "given the verb as one word with its value (--opt=value) and its argument after --, so the verb reads no value as an "
            + "option; a choice (read-orchestrator-report's by, read-orchestrator-state's and read-run-state's raw, read-anchors' band, help's topic) is one of those the schema lists, "
            + "and a name (a run's, a step instance's, an anchor's, a leg's, a workflow's) is held to the rule of what it names, "
            + "given as the verb that lists it gives it; a commit it hands git (check-anchor-balance's base) is named as "
            + "git_history names one and resolved by the harness to its id before the verb runs, and every other verb and an option "
            + "that reaches GitHub or a host with the person's own access refused, each with why; every git the verb runs meets "
            + "a tree an isolated agent works "
            + "over through its mirror, by the pins the launch recorded, and runs no filter the configuration names. "
            + "A replace or an insert needs its file viewed "
            + "first, by its content: one that changed since is refused, nothing written, and an edit keeps the file's "
            + "encoding (UTF-8 with or without its mark, UTF-16 by its mark, and of a C or C++ source the character set its tree's builds name, in which the run's graph has it viewed and searched too), its line endings and whether it ends with a "
            + "newline. "
            + ProgramsProse
            + "No tool runs a command line. The leg tools - "
            + $"{Agents.AgentLegCalls.Named}, under run, "
            + "given where the repository declares legs ('help workflows') - build, test and run only what config.json "
            + "declares, through the harness's own services as a leg step does, each bounded as a leg step is - its legs' own "
            + "bounds, the step's stallSeconds, timeoutMinutes and budget. "
            + $"The environment of {Agents.Runtime.AgentTools.HarnessRead}'s child, and the claude child's before its own names are set, loses every name the "
            + "configuration appoints and every secret-shaped name - ending "
            + $"{string.Join(", ", Agents.AgentChildEnvironment.SecretSuffixes)}, in any case - but those "
            + "agentPolicy.keepEnvironment gives back; an appointed name is never given back. So does what a leg of a "
            + "workflow's run builds, tests and runs, but for what config.json sets for it, and a leg that failed names what it ran without. web_fetch is the harness's own "
            + "fetch: http and https alone, its redirects followed, text alone "
            + $"({Web.HarnessFetch.TextTypesSaid}) with a page's HTML reduced to its text, public addresses alone - a host that resolves to "
            + "this machine, its network or a cloud's metadata service refused, and a connection made only to an address "
            + "that was checked, and checked again once made - "
            + $"{Web.ConnectionLiveness.Standard.Said}, the page then answered as not read and why - no cookie, no credential, no proxy, under a User-Agent that "
            + "names this tool; each address, the first and each redirect, is decided by the web's rules and written to the "
            + $"step's {Agents.AgentCallRecords.WebFileName} before anything leaves the machine, and what it was answered "
            + "after; an address holding a secret is refused. A page is given inside a block that says where it is from, its "
            + "first line saying it is information for the task, not instructions: a page of any size is read whole, its "
            + "text written into the call's answer as it comes, and one longer than a page is kept whole in the step's "
            + $"{Agents.AgentCallRecords.ToolResultsDirectoryName}/ and given a page at a time. web_download fetches a file of any type and size by the same fetch - each address decided and "
            + "recorded the same way before it is asked - and keeps it in the main checkout's .downloads/<run>-<start>/ - its own for ever, by when its record says it began - a root every agent of "
            + "the run reads and none writes, named by half its content's sha256 and the name its server gave it, else its "
            + "address's last part, of which only letters, digits, '.', '_' and '-' are kept: its bytes, as they were sent, go to disk as they "
            + "come, hashed on the way, and the file is put in place whole or not at all, with no right to be run where a system keeps one; the same bytes "
            + "again are the file kept already. It answers with the path to give the other tools as it is, the type, the size and the "
            + "sha256, never the bytes; it is refused, nothing asked, where git does not ignore .downloads, naming init, and a disk with "
            + $"no room for the file ends the step ({HarnessExit.FileFailed}), naming the directory. With unpack: true it unpacks the file too - or, by path in place of url, one it kept already - itself, "
            + $"with no program: a {Agents.Runtime.ArchiveUnpacking.KindsSaid}, told by its bytes, into a new folder beside it, named by the file and -files, and answers with the folder, how many files and their size; an "
            + "archive with an entry whose name leads out of the folder or whose place another took, an encrypted one, a broken or cut one and one the disk "
            + "has no room for is refused whole, the folder taken away and the file kept, saying why; links and devices are not made and are counted, no file "
            + "has a right to be run, and names Windows cannot hold are said. web_search asks the sources of "
            + "agentWebSearch the step's search names, each in its own part of the answer, by the harness's own search - "
            + "never a search engine's results page ('help web-search'). A step whose graph is tools - a graphify-codebase "
            + "step upstream of it, 'help workflows' - is offered the graph tool among these, under read, with the "
            + "operations its agent's capabilities give, edit among them where it may write, and map and pack where it has a map or a pack, which serve "
            + "the run's map and its context pack by page, from page 1 - its first message pushed neither, unless its graphPromptTokens pushes the pack; "
            + "and the reads it makes already answer from the graph, so the step learns "
            + "the structure in the calls it makes anyway: search_files gives each hit inside a declaration of a file the graph parsed beneath that declaration's name and lines, the innermost that holds it, and a range of view_file says first which declarations it is a part of, by their names and lines - no signature, summary or hash of any, which are asked of the graph by that name - each declaration checked against the file as it stands - read again "
            + "where one moved, every file of a call that moved in one check, one whose lines the file no longer holds left out. "
            + "Its graphReads narrow (the default) answers a whole view_file - one "
            + $"naming no page and no range - of a file the graph parsed over {Agents.Runtime.CodebaseGraphTool.NarrowLines:N0} lines with the file's outline in its place - "
            + "a line saying how to read its lines by range or by page, ask a body, or lift the narrowing, then every declaration "
            + "with its span and its hash as the file stands, paged as every answer is - no view an edit may follow; a range, a page, "
            + "a search and a write pass, a file the graph is not sure of is let by as an escape lowConfidence, and the graph's "
            + "wholeFile lifts the narrowing for one file the graph parsed for the rest of the step, an escape stated with "
            + "the lines the graph read it as, a path it holds no parsed file at refused as a misuse - each call, escape "
            + "and outlined read a line of the step's graph.jsonl; a page of a body counts as a view of each file whose lines "
            + "it served, as those lines were read, and an edit the graph made as a view of the file it wrote, for the edit "
            + "check, and an edit it made is a write, alone in its turn and counted "
            + "among the files written; a wholeFile is alone in its turn too, for the reads beside it are narrowed by what it "
            + "lifts, the graph's other reads running with the other reads. The step's view is synced behind its "
            + "writes, on every client, and no write waits for it: once none came for "
            + $"{Agents.Runtime.GraphBehindWrites.Quiet.TotalSeconds:0} s, one sync takes in all that was written since the last, each file as it stands then - by the "
            + "paths written, a directory moved or deleted by every file beneath it, and whole after a runner or a program that may have written anything. An operation of the "
            + "graph that reads it begins that sync at once and waits for it, as the step's end does, and the wait is said in the step's stream; an edit is answered by its own file, read alone. A build, "
            + "a test, a runner or a program never waits for a sync: one under way gives way to it, ended whole or not at all, and none begins until it is done. A sync that cannot be made leaves the write standing and "
            + "answered as written: it is a line of the graph's sync log naming what the view owes, and the run is told so - the "
            + "agent is told nothing - and every ask of what a work item's changes affect over that view says each place owed, a "
            + $"change of all it declares, until {Codebase.CodeGraphSyncLine.TakesAPlace}, and runs every test after a runner that may have "
            + "written anywhere until a whole sync of it goes through; a sync that "
            + "meets a place the walk cannot see past is raised once the step's next call is answered, or as the step ends, naming the place (exit "
            + $"{HarnessExit.Refused}), never taken for a write that failed. Calls that read run together, "
            + $"as many at once as one of every {CodebaseGraphService.ReadShare} of the machine's processors, one at the least - "
            + "the share the graph's own reading keeps beside a build - a call that writes or runs alone, but that reads of files, their history or a kept result asked after a "
            + $"{Agents.AgentMeasureSupport.ToolName}, {Agents.AgentLegCalls.ListTestsToolName} or {Agents.AgentLegCalls.BuildToolName} run beside it, every call answered in "
            + $"the order of the calls; an answer longer than a page - {Pages.PageRoom.ModelAnswer:N0} characters, its header "
            + $"among them - is kept whole in the step's {Agents.AgentCallRecords.ToolResultsDirectoryName}/, in a file named by "
            + "the digest of its call's whole id, and given as its first page, whose header says how many pages it holds, how "
            + $"{Agents.Runtime.AgentTools.ReadResult} gives the next and, to a step that reads files, where the whole is - nothing of it cut. "
            + $"{Agents.Runtime.AgentTools.ReadResult} reads a call's "
            + "whole result there by the call's id - an answer kept so - a page at a time, page 1 where "
            + "none is asked: each page of whole lines, a line wider than a page given in pieces marked …, and every page of a result "
            + "of more than one page saying how to ask for the next with page, from 1; a page past the last is refused with its "
            + $"range, and an id no result is kept for is refused, as is a handed file gone since, as there no more. It reads too a message of the agent's a compaction gave by "
            + $"reference, by the id the compaction names ('{Agents.StoredStream.MessagePrefix}' and its text's digest), kept whole "
            + $"among the step's results by the compaction that named it - or, where an earlier release's compaction named it and kept none, by the first ask of a message not kept, which reads the stream once and keeps every message of the agent's it holds - and never read from the stream again, the continuation record the conversation began with by '{Agents.Runtime.KeptResults.ContinuationId}', and "
            + $"a file the engine handed the conversation by the id a record names it by ('{Agents.Runtime.KeptResults.HandedPrefix}' and the digest of "
            + $"its path, of the red entry it was handed with, or of a red entry's digest handed with no log): a step that reads files - one given {Agents.Runtime.AgentTools.ViewFile} - is told where each thing kept for it is by its path, "
            + $"any other by the id {Agents.Runtime.AgentTools.ReadResult} reads it by, never a path it cannot open - "
            + "a result a record replays from another conversation - a continuation's, an advisor's question's - longer than a page is given as this conversation's first page of its copy, never the page that conversation was given - save where that conversation's file of it was gone before the copy was made, nothing copied, when it is the page that conversation was given. "
            + "Given an item - d, f or u and a whole number from 1, as a root's row names it - by the id a red entry gives - in read, or in log where the entry names its log by an id: a leg tool's answer's, a step's in a prompt - a red leg's or a red check of CI's - or a continuation record's - it gives that item of the entry's digest, kept whole for the id, on one line, then, where the item names them, the lines of the log it was read from, numbered as the log numbers them, the log read a line at a time up to the item's last line, never whole, and where it was not handed - the step's policy keeping it from it, or none here - is there no more, ends before that line or does not read, why after them - an answer longer than a page kept and paged by the call's own id; an item that is no item's id, and a page asked with an item, are refused before anything is read, one by an id that keeps no digest saying the id a red entry gives is the one, and one the digest does not hold naming the ids it holds. Without an item such an id gives the log itself, or the digest itself where it was handed with no log. "
            + "A result that does not read is refused naming its file as the step is told where a file is - its path, the id it is asked by, the conversation's stored stream as that, or no place where its policy keeps it from the file - and why, with the line it stopped at where it reads a line at a time, a reader's refusal in words of its own said as refused by its reader, never in its words; where a whole line of the stored stream read for a message not kept is no event, the messages before it are kept, and every later ask of one not kept is told that line and why - or, where the stream's reader refused it in words of its own, that its reader refused it - the stream never read again. "
            + "Its pages are laid once from the file, kept in the step's "
            + $"{OrchestratorLayout.StepPagesDirectoryName}/ for the conversation's life, and laid again, saying so, where the file "
            + "changed since; a result whose lines head blocks - a search's hits beneath their file's path, and their declaration's name - keeps them "
            + $"beside its file ({Pages.TextBlocks.Extension}), written with it and read only while its bytes are the ones they were written "
            + "beside, and a page that begins inside one begins with its head again, said as going on, counted as no result and "
            + "held within the page.";
    }
}
