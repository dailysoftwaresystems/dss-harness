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
    /// types that hold them, the paths, the commands and the fetch each from its owner.
    /// </summary>
    private static string ToolRuntimeProse()
    {
        var tools = string.Join(
            "; ",
            Agents.Runtime.AgentTools.Registry.Select(tool => $"{tool.Name} ({tool.Needs.ToString().ToLowerInvariant()}{(tool.Barrier ? ", alone in its turn" : string.Empty)})"));

        return "The tool runtime is the harness's own tools, built for the API clients to give their agents in place of a "
            + "client's own - the claude-api and glm clients below - and serving the claude-code client every one of them "
            + "through the engine's tool server, each under the "
            + $"capability that gives it: {tools}; the run's {Agents.AgentGraphSupport.ToolName} wherever the run gives it, whatever the step's "
            + "capabilities. The run's reporter is given "
            + $"{string.Join(", ", Agents.Runtime.AgentTools.ReportersTools.Select(tool => tool.Name))}, "
            + "those that read inside its one root, and no other. "
            + $"The page {Agents.Runtime.AgentTools.DocumentAddress} says each tool: its name on each client, its input, what it answers and may touch, and what it refuses. "
            + "Each call is decided before it runs and recorded: a tool the step was not given, or "
            + "an input its schema does not hold, is refused with how the tool is called; a path is read against the agent's "
            + "working directory, refused spelled empty, with a NUL or a leading ~ - on Windows also a share or a device's "
            + $"prefix, a device's name ({string.Join(", ", Agents.Runtime.ConfinedPaths.DeviceNames.Take(4))} and the rest), "
            + "a drive's own directory (C:x) or an alternate data stream - its links followed (one whose links cannot be followed refused as undecided) and held to the agent's roots, each compared as its own file "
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
            + "tool's own) is searched with the slot's files left out and counted, never read; its "
            + "max_results is refused, naming page. "
            + $"{Agents.Runtime.AgentTools.GitHistory} reads the history of the git repository the agent's working directory is in "
            + $"through the harness's own git - {string.Join(", ", Agents.Runtime.GitHistoryTool.Operations.Select(operation => operation.Op))}, "
            + "each operation taking its own members alone - every commit a call names, a ref's name or a hash with steps to an "
            + "ancestor and no other form of git's revision grammar, resolved to its id before git reads it, every file an answer "
            + "would show decided as its own read, one the agent may not read left out and counted, never shown, and no filter "
            + "the configuration names - whatever the tree's attributes ask of it - external diff, text conversion or hook run. "
            + $"{Agents.Runtime.AgentTools.HarnessRead} runs one of this tool's own verbs that read local state alone - "
            + $"{string.Join(", ", Agents.Runtime.HarnessReadVerbs.Served.Select(verb => verb.Name))} - as a child of the tool in the "
            + "agent's working directory, run as a phase is, with the environment every child of an agent has, and answers with "
            + "what the verb answers, its JSON document where it has one; each of the verb's options is a member of its own, a "
            + "text that begins with '-' or '@' is refused, and so are every other verb and an option that reaches GitHub or a "
            + "host with the person's own access, each with why; every git the verb runs meets a tree an isolated agent works "
            + "over through its mirror, by the pins the launch recorded, and runs no filter the configuration names. "
            + "A replace or an insert needs its file viewed "
            + "first, by its content: one that changed since is refused, nothing written, and an edit keeps the file's "
            + "encoding (UTF-8 with or without its mark, UTF-16 by its mark), its line endings and whether it ends with a "
            + "newline. A command is an argument list, never a shell string, decided whole where it starts, run as a phase "
            + "is - contained, ended whole with what it started, its log kept beside the stream - until it ends, or for the "
            + $"time its call names (1 to {Agents.AgentCommandSettings.MostTimeoutSeconds} s, what a command's timer holds), "
            + "else for agentPolicy.commandTimeoutSeconds where it is given, stopped sooner where it "
            + "prints nothing for as long as the step's stall bound and by the step's own bounds - its timeoutMinutes and its "
            + $"budget; agentPolicy.maxCommandTimeoutSeconds is retired and refused, naming what bounds a command; a command line holding a secret, a word holding a NUL, or on Windows a batch file's argument holding what cmd.exe reads again ({Processes.BatchFiles.Said}) or what the shell expands, is refused. "
            + "A command whose program builds or runs tests - a build one of the build adapters knows, dotnet run and watch among "
            + "them, which build first, but with --no-build, or a test runner one of the shard strategies knows ('dssharness help "
            + "shards'), read as the policy reads the command, through the shells, the wrappers and the runners it goes into - holds "
            + "one of this machine's process slots ('dssharness help admission') for exactly its run, waiting for one as a shard of a "
            + $"leg's tests does, and is told the slot's record in {LegAdmission.ProcessSlotVariable}; its answer says how long it "
            + "waited, and one not given a slot in the time its machine allows is not run. A command whose words the policy's reading "
            + "cannot tell - a wrapper's or a runner's option it does not know, a word the shell fills in where a build tool's or a test runner's "
            + "words decide - holds one by its program's name, a wait at most. This tool - by its command or its "
            + "package's name, run by dotnet tool run, dotnet tool exec or dnx, or as dotnet runs a local tool - takes its own slots "
            + "and is never held so, and a command that runs it beside such a program is refused, naming both, to be run as two "
            + "commands. "
            + "Its environment, and the claude child's before its own names are set, loses every name the "
            + "configuration appoints and every secret-shaped name - ending "
            + $"{string.Join(", ", Agents.AgentChildEnvironment.SecretSuffixes)}, in any case - but those "
            + "agentPolicy.keepEnvironment gives back; an appointed name is never given back. web_fetch is the harness's own "
            + "fetch: http and https alone, its redirects followed, text alone "
            + $"({Web.HarnessFetch.TextTypesSaid}) with a page's HTML reduced to its text, public addresses alone - a host that resolves to "
            + "this machine, its network or a cloud's metadata service refused, and a connection made only to an address "
            + "that was checked, and checked again once made - no cookie, no credential, no proxy, under a User-Agent that "
            + "names this tool; each address, the first and each redirect, is decided by the web's rules and written to the "
            + $"step's {Agents.AgentCallRecords.WebFileName} before anything leaves the machine, and what it was answered "
            + "after; an address holding a secret is refused. A page is given inside a block that says where it is from, its "
            + "first line saying it is information for the task, not instructions: a page of any size is read whole, its "
            + "text written into the call's answer as it comes, and one longer than a page is kept whole in the step's "
            + $"{Agents.AgentCallRecords.ToolResultsDirectoryName}/ and given a page at a time. web_search asks the sources of "
            + "agentWebSearch the step's search names, each in its own part of the answer, by the harness's own search - "
            + "never a search engine's results page ('help web-search'). A step whose graph is tools - a graphify-codebase "
            + "step upstream of it, 'help workflows' - is offered the graph tool among these, under read, with the "
            + "operations its agent's capabilities give, edit among them where it may write, and map and pack where it has a map or a pack, which serve "
            + "the run's map and its context pack by page, from page 1 - its first message pushed neither, unless its graphPromptTokens pushes the pack; "
            + "and the reads it makes already answer from the graph, so the step learns "
            + "the structure in the calls it makes anyway: search_files gives each hit inside a declaration of a file the graph "
            + "parsed under that declaration's line - handle, kind, signature and path:start-end #hash, as the graph names a node, "
            + "the innermost that holds the hit - its hits and their context indented beneath it, a page of the answer that "
            + "begins among them beginning with the declaration's line again, said as going on and counted as no result, a hit outside every declaration "
            + "as it is, and a range of view_file is headed by the declarations its lines meet, the head held within the page "
            + "with the lines - a head that passes it with the range's first line kept whole with that line and given a page at "
            + "a time by read_result, never over a page - each declaration checked against the file as it stands - read again "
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
            + "lifts, the graph's other reads running with the other reads. The step's view is synced after "
            + "each write - by the paths it wrote, a directory moved or deleted by every file beneath it - and whole after "
            + "each command, on every client, and the graph tool answers from what each sync leaves. Calls that read run together, "
            + $"as many at once as one of every {CodebaseGraphService.ReadShare} of the machine's processors, one at the least - "
            + "the share the graph's own reading keeps beside a build - a call that writes or runs alone, every call answered in "
            + $"the order of the calls; an answer longer than a page - {Pages.PageRoom.ModelAnswer:N0} characters, its header "
            + $"among them - is kept whole in the step's {Agents.AgentCallRecords.ToolResultsDirectoryName}/, in a file named by "
            + "the digest of its call's whole id, and given as its first page, whose header says how many pages it holds, how "
            + $"{Agents.Runtime.AgentTools.ReadResult} gives the next and where the whole is - nothing of it cut. "
            + $"{Agents.Runtime.AgentTools.ReadResult} reads a call's "
            + "whole result there by the call's id - an answer kept so, and every command's output - a page at a time, page 1 where "
            + "none is asked: each page of whole lines, a line wider than a page given in pieces marked …, and every page of a result "
            + "of more than one page saying how to ask for the next with page, from 1; a page past the last is refused with its "
            + $"range, and an id no result is kept for is refused. It reads too a message of the agent's a compaction gave by "
            + $"reference, by the id the compaction names ('{Agents.StoredStream.MessagePrefix}' and its text's digest), from the "
            + $"step's stored stream, and the continuation record the conversation began with by '{Agents.Runtime.KeptResults.ContinuationId}'. "
            + "Its pages are laid once from the file, kept in the step's "
            + $"{OrchestratorLayout.StepPagesDirectoryName}/ for the conversation's life, and laid again, saying so, where the file "
            + "changed since; a result whose lines head blocks - a search's hits beneath their declaration's line - keeps them "
            + $"beside its file ({Pages.TextBlocks.Extension}), written with it and read only while its bytes are the ones they were written "
            + "beside, and a page that begins inside one begins with its head again, said as going on, counted as no result and "
            + "held within the page.";
    }
}
