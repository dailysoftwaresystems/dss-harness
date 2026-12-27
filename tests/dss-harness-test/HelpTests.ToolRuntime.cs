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
    /// The agent-clients topic says what the tool runtime is: each tool from the one table, the paths' refusals, that no
    /// tool runs a command and what a retired tool's call is answered, a child's environment, the fetch and its records, the calls of a turn, the answer's first page and the
    /// pages read_result reads the whole in - each name and bound read from the type that holds it.
    /// </summary>
    [Fact]
    public void AgentClientsTopic_SaysWhatTheToolRuntimeIs()
    {
        var prose = Prose.Words(HelpText.Of("agent-clients").StandardOutput);

        Assert.Contains(
            "each under the capability that gives it: view_file (read); find_files (read); search_files (read); read_result (read); git_history (read); harness_read (read); create_file (write, alone "
                + "in its turn); replace_in_file (write, alone in its turn); insert_in_file (write, alone in its turn); create_directory (write, "
                + "alone in its turn); delete_file (write, alone in its turn); delete_directory (write, alone in its turn); move_path (write, "
                + "alone in its turn); web_fetch (web); web_download (web); web_search (web); graph (read); measure (run, alone in its turn); "
                + "list_tests (run, alone in its turn); build_leg (run, alone in its turn); run_runner (run, alone in its turn); run_program (run, alone in its turn); run_programs (run, alone in its turn); search_issues (read); list_slices (read); note_slice (write); file_issue (write); amend_issue (write); close_issue (write); the run's graph and search_issues wherever the run gives them,",
            prose,
            StringComparison.Ordinal);

        // Help names the page that says each tool by the address it is read at, for the package holds no docs/ to link.
        Assert.Contains(
            "those that read inside its one root, and no other. The page https://github.com/dailysoftwaresystems/dss-harness/blob/main/docs/tools.md says each tool: its name on each client, its input, what it answers and may touch, and what it refuses.",
            prose,
            StringComparison.Ordinal);
        Assert.Contains("built for the API clients to give their agents in place of a client's own - the claude-api and glm clients below - and serving the claude-code client every one of them through the engine's tool server, each under the capability that gives it:", prose, StringComparison.Ordinal);
        Assert.Contains("; the run's graph and search_issues wherever the run gives them, whatever the step's capabilities. Every step is given read_result, whatever its capabilities and whether it is given any other tool: it reads the step's own conversation's records alone - its calls' answers, the messages a compaction gave, the continuation record and a file the engine handed the conversation - each by its id, a page at a time. The run's reporter is given view_file, find_files, search_files, read_result, those that read inside its one root, and no other.", prose, StringComparison.Ordinal);
        Assert.Contains("A replace or an insert needs its file viewed first, by its content: one that changed since is refused, nothing written, and an edit keeps the file's encoding (UTF-8 with or without its mark, UTF-16 by its mark), its line endings and whether it ends with a newline.", prose, StringComparison.Ordinal);
        Assert.Contains(
            "a write inside a writable one and through no link below it (a file is read through the file as it was opened, where the open file stands decided again before a byte "
                + "passes - opened never to wait, so a pipe put there is refused - and a file written, a directory made, and a "
                + "file or a directory moved or deleted is acted on relative to its directory held from the writable root it was "
                + "decided in, every entry on the way opened as itself, so a link put in place between the check and the act, or "
                + "swapped in while it acts, reaches nothing and the call is refused naming it; a directory listed goes by its "
                + "path, so a link put in place of one lists names, never a byte of a file)",
            prose,
            StringComparison.Ordinal);
        Assert.Contains("its links followed as the system follows them, through a directory this process may pass and not list too (one whose links cannot be followed, whose way it cannot hold, or whose text on the way the system takes as no path, refused as undecided, and under an isolation so is one through a place that moved while it was judged, or by a name the system gives that leads elsewhere, and every path on a volume that cannot tell a file from every other - FAT, or a share that passes no file's number - so an isolated agent's reads on such a volume are refused, naming why) and held to the agent's roots", prose, StringComparison.Ordinal);
        Assert.Contains(
            "web_download fetches a file of any type and size by the same fetch - each address decided and recorded the same way before "
                + "it is asked - and keeps it in the main checkout's .downloads/<run>-<start>/ - its own for ever, by when its record says it began - a root every agent of the run reads and none writes, "
                + "named by half its content's sha256 and the name its server gave it, else its address's last part, of which only letters, "
                + "digits, '.', '_' and '-' are kept: its bytes, as they were sent, go to disk as they come, hashed on the way, and the file "
                + "is put in place whole or not at all, with no right to be run where a system keeps one; the same bytes again are the file kept already. It "
                + "answers with the path to give the other tools as it is, the type, the size and the sha256, never the bytes; it is "
                + "refused, nothing asked, where git does not ignore .downloads, naming init, and a disk with no room for the file ends "
                + "the step (16), naming the directory. With unpack: true it unpacks the file too - or, by path in place of url, one it kept already - "
                + "itself, with no program: a zip, tar, or gz of a tar, told by its bytes, into a new folder beside it, named by the file and -files, and "
                + "answers with the folder, how many files and their size; an archive with an entry whose name leads out of the folder or whose place "
                + "another took, an encrypted one, a broken or cut one and one the disk has no room for is refused whole, the folder taken away and the file "
                + "kept, saying why; links and devices are not made and are counted, no file has a right to be run, and names Windows cannot hold are said.",
            prose,
            StringComparison.Ordinal);
        Assert.Contains(
            "No tool runs a command line. The leg tools - measure, list_tests, build_leg and run_runner, under run, given where the repository declares legs "
                + "('help workflows') - build, test and run only what config.json declares, through the harness's own services as a leg step "
                + "does, each bounded as a leg step is - its legs' own bounds, the step's stallSeconds, timeoutMinutes and budget; "
                + "agentPolicy.commandTimeoutSeconds and maxCommandTimeoutSeconds are retired and refused, and so is a Run(...) rule, each saying "
                + "what to delete. A call of a tool an earlier release gave - run_command, which a conversation that release began still "
                + "declares - is refused, saying which of the step's own tools do its work now. The environment of harness_read's child, and the claude child's before "
                + "its own names are set, loses every name the configuration appoints",
            prose,
            StringComparison.Ordinal);
        Assert.Contains("agentPolicy.keepEnvironment gives back; an appointed name is never given back.", prose, StringComparison.Ordinal);
        Assert.Contains("an address holding a secret is refused. A page is given inside a block that says where it is from, its first line saying it is information for the task, not instructions: a page of any size is read whole, its text written into the call's answer as it comes, and one longer than a page is kept whole in the step's tool-results/ and given a page at a time.", prose, StringComparison.Ordinal);
        Assert.Contains("refused spelled empty, with a NUL or a leading ~ - on Windows also a share or a device's prefix, a device's name (CON, PRN, AUX, NUL and the rest), a drive's own directory (C:x) or an alternate data stream -", prose, StringComparison.Ordinal);
        Assert.Contains(
            "a deleting or moving tool is a write to every path it touches, at both ends of a move - what it takes away, each path it deletes and a "
                + "move's source, decided as a delete, which a step's writes hold back but where the step made the path itself, git asked of each file "
                + "as the call is decided. A directory deleted or moved is refused where it is a root, holds a link, holds a path that may not be taken "
                + "away or holds more than 2,000 entries.",
            prose,
            StringComparison.Ordinal);
        Assert.Contains(
            DssHarness.Core.Repository.GlobPattern.Grammar,
            prose,
            StringComparison.Ordinal);
        Assert.Contains(
            "A file of any size is viewed, a page at a time - its pages laid once by streaming it, any page read by seeking to its mark, a line wider than a "
                + "page given in pieces - and edited, copied through a block at a time with the edit made on the way; search_files reads every file whatever its "
                + "size, a line at a time, its pattern matched in time linear in each line, so one that needs backtracking - a backreference, a lookaround, an "
                + "atomic group - is refused, naming what it holds. Every file find_files matches and every line search_files matches is given, with as many lines "
                + "of context as are asked - each file beneath the directory searched decided as its own read, so one that holds a credential slot (the main "
                + "checkout holds the tool's own) is searched with the slot's files left out and counted, never read; its "
                + $"max_results is refused, naming page. {DssHarness.Core.Agents.Runtime.AgentGlob.Grammar} One whose brace or bracket nothing closes is refused, "
                + "and one that takes no file is answered so, never as files in which no line matches. Both leave the harness's own files below the "
                + "directory out - .harness-config and what it keeps beside it - and say in one line how many and the path that reaches them; "
                + "search_files given a file as its path searches that file.",
            prose,
            StringComparison.Ordinal);
        Assert.Contains(
            "git_history reads the history of the git repository the agent's working directory is in through the harness's own git - log, diff, show, "
                + "file, grep, blame, status, refs, each operation taking its own members alone - every commit a call names an object, never a text: "
                + $"{DssHarness.Core.Agents.Runtime.AgentCommit.Named}; the harness resolves it to one commit's whole id - an id by the repository's "
                + "objects alone, never through a ref's name, none or several commits it begins refused - and walks the steps itself, so no word of "
                + "git's revision grammar comes from the call - every file an answer would show decided "
                + "as its own read, one the agent may not read left out and "
                + "counted, never shown, and no filter the configuration names - whatever the tree's attributes ask of it - external diff, text "
                + "conversion or hook run. Its grep leaves the harness's own files out as search_files does, and given a path searches that file or directory alone.",
            prose,
            StringComparison.Ordinal);
        Assert.Contains(
            "harness_read runs one of this tool's own verbs that read local state alone - queue, read-orchestrator-report, read-orchestrator-state, read-run-state, read-anchor, read-anchors, "
                + "check-anchor-balance, check-anchor-arms, check-anchor-citations, validate-workflow, check-root-litter, list-worktree, list-orchestrator, "
                + "list-side-tasks, verify-git, help - as a child of the tool in the agent's working directory, run as a phase is, with the environment every "
                + "child of an agent has, and answers with what the verb answers, its JSON document where it has one - but read-orchestrator-state, read-run-state and list-orchestrator answer in their text, many times shorter, and in the document where json asks it; each of the verb's options is a member "
                + "of its own, given the verb as one word with its value (--opt=value) and its argument after --, so the verb reads no value as an option; "
                + "a choice (read-orchestrator-report's by, read-orchestrator-state's and read-run-state's raw, read-anchors' band, help's topic) is one of those the schema lists, and a name (a run's, a step "
                + "instance's, an anchor's, a leg's, a workflow's) is held to the rule of what it names, given as the verb that lists it gives it; "
                + "a commit it hands git (check-anchor-balance's base) is named as git_history names "
                + "one and resolved by the harness to its id before the verb runs, and every other verb and an option that reaches GitHub or a host "
                + "with the person's own access refused, each with why; every git the verb runs meets a tree an isolated agent works over through its mirror, by the "
                + "pins the launch recorded, and runs no filter the configuration names.",
            prose,
            StringComparison.Ordinal);
        Assert.Contains("every secret-shaped name - ending _API_KEY, _SECRET, _SECRET_KEY, _ACCESS_KEY, _PRIVATE_KEY, _PASSWORD, _TOKEN, in any case - but those agentPolicy.keepEnvironment gives back", prose, StringComparison.Ordinal);
        Assert.Contains("web_fetch is the harness's own fetch: http and https alone, its redirects followed, text alone (text/*, application/json, application/xml, application/xhtml+xml, application/javascript, application/ecmascript and every +json and +xml type)", prose, StringComparison.Ordinal);
        Assert.Contains("written to the step's web.jsonl before anything leaves the machine", prose, StringComparison.Ordinal);
        Assert.Contains(
            $"Calls that read run together, as many at once as one of every {DssHarness.Core.Codebase.CodebaseGraphService.ReadShare} of the machine's processors, one at the least - the share the graph's own "
                + "reading keeps beside a build - a call that writes or runs alone, every call answered in the order of the calls; an answer longer than a page - "
                + "32,768 characters, its header among them - is kept whole in the step's tool-results/, in a file named by the digest of its call's whole id, "
                + "and given as its first page, whose header says how many pages it holds, how read_result gives the next and, to a step that reads files, where the whole is - nothing of it cut.",
            prose,
            StringComparison.Ordinal);
        Assert.Contains(
            "read_result reads a call's whole result there by the call's id - an answer kept so - a page at a time, "
                + "page 1 where none is asked: each page of whole lines, a line wider than a page given in pieces marked …, and every page of a "
                + "result of more than one page saying how to ask for the next with page, from 1; a page past the last is refused with its range, "
                + "and an id no result is kept for is refused, as is a handed file gone since, as there no more. It reads too a message of the agent's a compaction gave by reference, by the id the "
                + "compaction names ('message-' and its text's digest), kept whole among the step's results by the compaction that named it "
                + "- or, where an earlier release's compaction named it and kept none, by the first ask of a message not kept, which reads the stream once and keeps every message of the agent's it holds - and never read from the stream again, the continuation record the conversation "
                + "began with by 'continuation-record', and a file the engine handed the conversation by the id a record names it by ('handed-' and "
                + "the digest of its path, of the red entry it was handed with, or of a red entry's digest handed with no log): a step that reads files - one given view_file - is told where each thing kept for it is by its path, any other "
                + "by the id read_result reads it by, never a path it cannot open - a result a record replays from another conversation - a continuation's, an advisor's question's - longer than a page is given as this conversation's first page of its copy, never the page that conversation was given - save where that conversation's file of it was gone before the copy was made, nothing copied, when it is the page that conversation was given. Given an item - d, f or u and a whole number from 1, as a root's row names it - by the id a red entry gives - in read, or in log where the entry names its log by an id: a leg tool's answer's, a step's in a prompt - a red leg's or a red check of CI's - or a continuation record's - it gives that item of the entry's digest, kept whole for the id, on one line, then, where the item names them, the lines of the log it was read from, numbered as the log numbers them, the log read a line at a time up to the item's last line, never whole, and where it was not handed - the step's policy keeping it from it, or none here - is there no more, ends before that line or does not read, why after them - an answer longer than a page kept and paged by the call's own id; an item that is no item's id, and a page asked with an item, are refused before anything is read, one by an id that keeps no digest saying the id a red entry gives is the one, and one the digest does not hold naming the ids it holds. Without an item such an id gives the log itself, or the digest itself where it was handed with no log. A result that does not read is refused naming its file as the step is told where a file is - its path, the id it is asked by, the conversation's stored stream as that, or no place where its policy keeps it from the file - and why, with the line it stopped at where it reads a line at a time, a reader's refusal in words of its own said as refused by its reader, never in its words; where a whole line of the stored stream read for a message not kept is no event, the messages before it are kept, and every later ask of one not kept is told that line and why - or, where the stream's reader refused it in words of its own, that its reader refused it - the stream never read again. Its pages are laid once from the file, kept in the step's graph-pages/ for the "
                + "conversation's life, and laid again, saying so, where the file changed since; a result whose lines head blocks - a search's "
                + $"hits beneath their declaration's line - keeps them beside its file ({DssHarness.Core.Pages.TextBlocks.Extension}), written with it and read only "
                + "while its bytes are the ones they were written beside, and a page that begins inside one begins with its head again, said as "
                + "going on, counted as no result and held within the page.",
            prose,
            StringComparison.Ordinal);
        Assert.Contains("A step whose graph is tools - a graphify-codebase step upstream of it, 'help workflows' - is offered the graph tool among these, under read, with the operations its agent's capabilities give, edit among them where it may write, and map and pack where it has a map or a pack, which serve the run's map and its context pack by page, from page 1 - its first message pushed neither, unless its graphPromptTokens pushes the pack;", prose, StringComparison.Ordinal);
        Assert.Contains("and the reads it makes already answer from the graph, so the step learns the structure in the calls it makes anyway: search_files gives each hit inside a declaration of a file the graph parsed under that declaration's line - handle, kind, signature and path:start-end #hash, as the graph names a node, the innermost that holds the hit - its hits and their context indented beneath it, a page of the answer that begins among them beginning with the declaration's line again, said as going on and counted as no result, a hit outside every declaration as it is, and a range of view_file is headed by the declarations its lines meet, the head held within the page with the lines - a head that passes it with the range's first line kept whole with that line and given a page at a time by read_result, never over a page - each declaration checked against the file as it stands - read again where one moved, every file of a call that moved in one check, one whose lines the file no longer holds left out.", prose, StringComparison.Ordinal);
        Assert.Contains($"Its graphReads narrow (the default) answers a whole view_file - one naming no page and no range - of a file the graph parsed over {DssHarness.Core.Agents.Runtime.CodebaseGraphTool.NarrowLines} lines with the file's outline in its place - a line saying how to read its lines by range or by page, ask a body, or lift the narrowing, then every declaration with its span and its hash as the file stands, paged as every answer is - no view an edit may follow; a range, a page, a search and a write pass, a file the graph is not sure of is let by as an escape lowConfidence, and the graph's wholeFile lifts the narrowing for one file the graph parsed for the rest of the step, an escape stated with the lines the graph read it as, a path it holds no parsed file at refused as a misuse - each call, escape and outlined read a line of the step's graph.jsonl", prose, StringComparison.Ordinal);
        Assert.Contains("an edit it made is a write, alone in its turn and counted among the files written; a wholeFile is alone in its turn too, for the reads beside it are narrowed by what it lifts, the graph's other reads running with the other reads. The step's view is synced after each write - by the paths it wrote, a directory moved or deleted by every file beneath it - and whole after each runner that writes the tree, read as its last leg in the tree ends, still inside what its legs hold of the tree, on every client, and the graph tool answers from what each sync leaves.", prose, StringComparison.Ordinal);
        Assert.Contains(
            "A sync that cannot be made leaves the write standing and answered as written: it is a line of the graph's sync log naming what the view "
                + "owes, and the run is told so - the agent is told nothing - and every ask of what a work item's changes affect over that view says "
                + "each place owed, a change of all it declares, until a sync of it takes that place - by its path, or whole - or a check of it looks at the file "
                + "there, and runs every test after a runner that may "
                + "have written anywhere until a whole sync of it goes through; a sync "
                + "that meets a place the walk cannot see past is raised once the write's call is answered, naming the place (exit "
                + $"{HarnessExit.Refused}), never taken for a write that failed.",
            prose,
            StringComparison.Ordinal);
    }

    /// <summary>
    /// The README says the tool runtime as the help does - each tool, each bound and default read from the type that holds
    /// it, read_result's pages among them - and the architecture names its owners by the types that are them, the pages a
    /// kept result is read in by the owners that lay and keep them.
    /// </summary>
    [Fact]
    public void TheDocumentsSayTheToolRuntime()
    {
        var readme = Prose.Document("README.md");
        var suffixes = DssHarness.Core.Agents.AgentChildEnvironment.SecretSuffixes.Select(suffix => $"`{suffix}`").ToList();

        Assert.All(DssHarness.Core.Agents.Runtime.AgentTools.Registry, tool => Assert.Contains($"`{tool.Name}`", readme, StringComparison.Ordinal));
        var schemes = DssHarness.Core.Agents.Policy.AgentPolicy.SlashedSchemes.Select(scheme => $"`{scheme}`").ToList();
        Assert.Contains(
            $"An address whose slashes after its scheme readers read apart - any scheme but its two slashes and a host after them (`http:/\\host`, `gopher:/host`, `http:///host`), or no slash after an {schemes[0]}, {string.Join(", ", schemes.Skip(1).SkipLast(1))} or {schemes[^1]} scheme (`https:host`) - or whose host is spelled beyond ASCII (its `xn--` form is read as written), names no host the policy can decide, and is denied.",
            readme,
            StringComparison.Ordinal);
        Assert.Contains("the run's reporter is given those that read inside its one root and no other.", readme, StringComparison.Ordinal);
        Assert.Contains(
            "built for the API clients to give their agents in place of a client's own - the `claude-api` and `glm` clients below - and serving the `claude-code` client every one of them through the engine's tool server:",
            readme,
            StringComparison.Ordinal);
        Assert.Contains($"its links followed as the system follows them, through a directory this process may pass and not list too (one whose links cannot be followed, whose way it cannot hold, or whose text on the way the system takes as no path, refused as {DssHarness.Core.Agents.Policy.AgentPolicy.UndecidedRule}, and under an isolation so is one through a place that moved while it was judged, or by a name the system gives that leads elsewhere, and every path on a volume that cannot tell a file from every other - FAT, or a share that passes no file's number - so an isolated agent's reads on such a volume are refused, naming why) and held to the agent's roots", readme, StringComparison.Ordinal);
        Assert.Contains($"holds more than {DssHarness.Core.Agents.Runtime.AgentTools.MostDeletedEntries:N0} entries.", readme, StringComparison.Ordinal);
        Assert.Contains(
            "A file of any size is viewed, a page at a time - its pages laid once by streaming it, any page read by seeking to its mark, a line wider "
                + "than a page given in pieces - and edited, copied through a block at a time with the edit made on the way; `search_files` reads every "
                + "file whatever its size, a line at a time, its pattern matched in time linear in each line, so one that needs backtracking - a "
                + "backreference, a lookaround, an atomic group - is refused, naming what it holds. Every file `find_files` matches and every line "
                + "`search_files` matches is given, with as many lines of context as are asked - each file beneath the directory searched decided as its own "
                + "read, so one that holds a credential slot (the main checkout holds the tool's own) is searched with the slot's files left out and "
                + $"counted, never read; its `max_results` is refused, naming `page`. {DssHarness.Core.Agents.Runtime.AgentGlob.Grammar} One whose brace or bracket "
                + "nothing closes is refused, and one that takes no file is answered so, never as files in which no line matches. Both leave "
                + "the harness's own files below the directory out - `.harness-config` and what it keeps beside it - and say in one line how many "
                + "and the `path` that reaches them; `search_files` given a file as its `path` searches that file.",
            readme,
            StringComparison.Ordinal);
        Assert.Contains(
            "Its `grep` leaves the harness's own files out as `search_files` does, and given a `path` searches that file or directory alone.",
            readme,
            StringComparison.Ordinal);
        Assert.Contains(
            "In a step that has a codebase graph the reads answer from it, so the step learns the structure in the calls it makes anyway: each hit "
                + "`search_files` finds inside a declaration of a file the graph parsed is given under that declaration's line - its handle, kind, "
                + "signature and `path:start-end #hash`, the innermost that holds the hit - with its hits and their context indented beneath it, a page "
                + "of the answer that begins among them beginning with the declaration's line again, marked `… goes on` and counted as no result, a range "
                + "`view_file` gives is headed by the declarations its lines meet - a head that passes a page with the range's first line given with "
                + "it a page at a time by `read_result`, never over a page - each checked against the file as it stands, and where the step's "
                + $"reads are narrowed (`graphReads: narrow`, the default) a whole `view_file` of a file the graph parsed over {DssHarness.Core.Agents.Runtime.CodebaseGraphTool.NarrowLines} "
                + "lines is answered with the file's outline in its place, with how to read its lines - no wasted turn (`help codebase-graph`).",
            readme,
            StringComparison.Ordinal);
        Assert.Contains(
            "No tool runs a command line. The leg tools - `measure`, `list_tests`, `build_leg` and `run_runner`, under `run`, given where the repository declares "
                + "legs - build, test and run only what `config.json` declares, through the harness's own services as a leg step does, each bounded "
                + "as a leg step is - its legs' own bounds, the step's `stallSeconds`, `timeoutMinutes` and budget; `agentPolicy.commandTimeoutSeconds` "
                + "and `maxCommandTimeoutSeconds` are retired and refused, and so is a `Run(...)` rule, each saying what to delete. A call of a tool an "
                + "earlier release gave - `run_command`, which a conversation that release began still declares - is refused, saying which of the "
                + "step's own tools do its work now ([Agent tools](docs/tools.md#retired-tools)). The environment of `harness_read`'s child, and the `claude` child's, loses "
                + "every name the configuration appoints",
            readme,
            StringComparison.Ordinal);
        Assert.Contains($"(ending {string.Join(", ", suffixes[..^1])} or {suffixes[^1]}) but those `agentPolicy.keepEnvironment` gives back.", readme, StringComparison.Ordinal);
        Assert.Contains(
            "`http` and `https` alone, its redirects followed to their end or their first revisit, read for as long as it moves - the step's `stallSeconds` a silence, never a time an answer takes - and whole, text alone (`text/*`, "
                + $"{string.Join(", ", DssHarness.Core.Web.HarnessFetch.TextTypes.Select(type => $"`{type}`"))} and every `+json` and `+xml` type)",
            readme,
            StringComparison.Ordinal);
        Assert.Contains($"written to the step's `{DssHarness.Core.Agents.AgentCallRecords.WebFileName}` before anything leaves the machine", readme, StringComparison.Ordinal);
        Assert.Contains(
            $"Calls that read run together, as many at once as one of every {DssHarness.Core.Codebase.CodebaseGraphService.ReadShare} of the machine's processors, one at the least",
            readme,
            StringComparison.Ordinal);
        Assert.Contains(
            $"an answer longer than a page - {DssHarness.Core.Pages.PageRoom.ModelAnswer:N0} characters, its header among them - is kept whole in the step's "
                + $"`{DssHarness.Core.Agents.AgentCallRecords.ToolResultsDirectoryName}/`, in a file named by the digest of its call's whole id, and given as its "
                + $"first page, whose header says how many pages it holds, how `{DssHarness.Core.Agents.Runtime.AgentTools.ReadResult}` gives the next and, to a step that reads files, where the whole is - nothing of it cut.",
            readme,
            StringComparison.Ordinal);
        Assert.Contains(
            $"`{DssHarness.Core.Agents.Runtime.AgentTools.ReadResult}` reads a call's whole result there by the call's id - an answer kept so - "
                + "a page at a time, page 1 where none is asked: each page of whole lines, a line wider than a page given in pieces "
                + "marked `…`, and every page of a result of more than one page saying how to ask for the next with `page`, from 1; a page past the last "
                + "is refused with its range, and an id no result is kept for is refused, as is a handed file gone since, as there no more. It reads too a message of the agent's a compaction gave by "
                + $"reference, by the id the compaction names (`{DssHarness.Core.Agents.StoredStream.MessagePrefix}` and its text's digest), kept whole among the "
                + $"step's results by the compaction that named it - or, where an earlier release's compaction named it and kept none, by the first ask of a message not kept, which reads the stream once and keeps every message of the agent's it holds - and never read from the stream again, the continuation record the conversation began with by `{DssHarness.Core.Agents.Runtime.KeptResults.ContinuationId}`, and a file the engine "
                + $"handed the conversation by the id a record names it by (`{DssHarness.Core.Agents.Runtime.KeptResults.HandedPrefix}` and the digest of its path, of the red entry it was handed with, or of a red entry's digest handed with no log): a step that "
                + $"reads files - one given `{DssHarness.Core.Agents.Runtime.AgentTools.ViewFile}` - is told where each thing kept for it is by its path, any other by the id "
                + $"`{DssHarness.Core.Agents.Runtime.AgentTools.ReadResult}` reads it by, never a path it cannot open - a result a record replays from another conversation - a continuation's, an advisor's question's - longer than a page is given as this conversation's first page of its copy, never the page that conversation was given - save where that conversation's file of it was gone before the copy was made, nothing copied, when it is the page that conversation was given. Given an item - `d`, `f` or `u` and a whole number from 1, as a root's row names it - by the id a red entry gives - in `read`, or in `log` where the entry names its log by an id: a leg tool's answer's, a step's in a prompt - a red leg's or a red check of CI's - or a continuation record's - it gives that item of the entry's digest, kept whole for the id, on one line, then, where the item names them, the lines of the log it was read from, numbered as the log numbers them, the log read a line at a time up to the item's last line, never whole, and where it was not handed - the step's policy keeping it from it, or none here - is there no more, ends before that line or does not read, why after them - an answer longer than a page kept and paged by the call's own id; an item that is no item's id, and a page asked with an item, are refused before anything is read, one by an id that keeps no digest saying the id a red entry gives is the one, and one the digest does not hold naming the ids it holds. Without an item such an id gives the log itself, or the digest itself where it was handed with no log. A result that does not read is refused naming its file as the step is told where a file is - its path, the id it is asked by, the conversation's stored stream as that, or no place where its policy keeps it from the file - and why, with the line it stopped at where it reads a line at a time, a reader's refusal in words of its own said as refused by its reader, never in its words; where a whole line of the stored stream read for a message not kept is no event, the messages before it are kept, and every later ask of one not kept is told that line and why - or, where the stream's reader refused it in words of its own, that its reader refused it - the stream never read again. Its pages are laid "
                + $"once from the file, kept in the step's `{OrchestratorLayout.StepPagesDirectoryName}/` for the conversation's life, and laid again, saying so, where the file changed since; "
                + "a result whose lines head blocks - a search's hits beneath their declaration's line - keeps them beside its file "
                + $"(`{DssHarness.Core.Pages.TextBlocks.Extension}`), written with it and read only while its bytes are the ones they were written beside, and a page that "
                + "begins inside one begins with its head again, said as going on, counted as no result and held within the page.",
            readme,
            StringComparison.Ordinal);

        var architecture = Prose.Document("docs", "architecture.md");

        Assert.Contains(DssHarness.Core.Agents.Runtime.AgentGlob.Grammar, Prose.Document("docs", "tools.md"), StringComparison.Ordinal);
        Assert.Contains(DssHarness.Core.Repository.GlobPattern.Grammar, readme, StringComparison.Ordinal);
        Assert.Contains("A pattern written for this tool has one grammar, `GlobPattern.Grammar`: gitignore's, with a choice (`{a,b}`) and a class (`[ch]`) beside.", architecture, StringComparison.Ordinal);
        Assert.Contains($"every tool's read by the one reader of an agent's, `{nameof(DssHarness.Core.Agents.Runtime.AgentGlob)}`", architecture, StringComparison.Ordinal);
        Assert.Contains($"`Agents\\Runtime\\{nameof(DssHarness.Core.Agents.Runtime.AgentToolRuntime)}`", architecture, StringComparison.Ordinal);
        Assert.Contains($"`Agents\\Runtime\\{nameof(DssHarness.Core.Agents.Runtime.AgentToolServer)}`", architecture, StringComparison.Ordinal);
        Assert.Contains($"`Web\\{nameof(DssHarness.Core.Web.HarnessFetch)}`", architecture, StringComparison.Ordinal);
        Assert.Contains(
            $"recorded by the one `{nameof(DssHarness.Core.Agents.AgentCallRecords)}` (`{DssHarness.Core.Agents.AgentCallRecords.DenialsFileName}`, "
                + $"`{DssHarness.Core.Agents.AgentCallRecords.WebFileName}`, `{DssHarness.Core.Agents.AgentCallRecords.ToolResultsDirectoryName}/`)",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains($"A turn runs its reads together, as many at once as `{nameof(DssHarness.Core.Agents.Runtime.AgentToolRuntime)}.{nameof(DssHarness.Core.Agents.Runtime.AgentToolRuntime.MostTogether)}` says - one of every `{nameof(DssHarness.Core.Codebase.CodebaseGraphService)}.{nameof(DssHarness.Core.Codebase.CodebaseGraphService.ReadShare)}` of the machine's processors", architecture, StringComparison.Ordinal);
        Assert.Contains(
            $"A call's whole result kept in `{DssHarness.Core.Agents.AgentCallRecords.ToolResultsDirectoryName}/` "
                + $"(`{nameof(DssHarness.Core.Agents.AgentCallRecords)}.{nameof(DssHarness.Core.Agents.AgentCallRecords.ResultFile)}`) is read back by "
                + $"`{DssHarness.Core.Agents.Runtime.AgentTools.ReadResult}` through `Agents\\Runtime\\{nameof(DssHarness.Core.Agents.Runtime.KeptResults)}`, a page at a time: "
                + $"its pages laid by `Pages\\{nameof(DssHarness.Core.Pages.TextPages)}`",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            $"by `Pages\\{nameof(DssHarness.Core.Pages.KeptAnswers)}` in the step's `{OrchestratorLayout.StepPagesDirectoryName}/` beside the graph's pages "
                + $"(`{nameof(DssHarness.Core.Pages.PageKey)}.{nameof(DssHarness.Core.Pages.PageKey.OfCall)}`, a key the graph's never is), for the conversation's "
                + $"life; a file that changed since its pages were laid is laid again, the page saying so (`{nameof(DssHarness.Core.Pages.TextPages)}.{nameof(DssHarness.Core.Pages.TextPages.Relaid)}`).",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            $"A writer of an answer says which of its lines head a block and which belong to one (`{nameof(DssHarness.Core.Agents.ResultLines)}.{nameof(DssHarness.Core.Agents.ResultLines.HeadAsync)}`, "
                + $"`{nameof(DssHarness.Core.Agents.ResultLines)}.{nameof(DssHarness.Core.Agents.ResultLines.BlockLineAsync)}`), and an answer past a page keeps its blocks beside its file in "
                + $"the same pass (`{nameof(DssHarness.Core.Pages.TextBlocks)}.{nameof(DssHarness.Core.Pages.TextBlocks.FileOf)}`, ended by the digest of the file's bytes), so every page of a "
                + $"result - its first in the call's own answer and each `{DssHarness.Core.Agents.Runtime.AgentTools.ReadResult}` gives - is laid with them by the one path a result's pages "
                + $"are laid by (`{nameof(DssHarness.Core.Agents.Runtime.KeptResults)}.{nameof(DssHarness.Core.Agents.Runtime.KeptResults.ResultLaidAsync)}`, over the file the id resolves to - a call's, a compacted message's, the continuation "
                + $"record's, a handed file's), so the page `{DssHarness.Core.Agents.Runtime.AgentTools.ReadResult}` gives after a call's first page goes on where it ended, and a page that begins inside a "
                + "block gives its head again; a file viewed is never laid with blocks, whatever is beside it.",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            $"A text laid with the blocks its writer kept beside it (`{nameof(DssHarness.Core.Pages.TextBlocks)}`: each block's head, the lines after it and its end by the bytes the "
                + "file holds them at, read a line at a time in the same pass, then the digest of the bytes they were written beside) gives a page that begins inside a block the "
                + $"block's head again first, its mark naming where the file holds the head (`{nameof(DssHarness.Core.Pages.TextPageMark)}.{nameof(DssHarness.Core.Pages.TextPageMark.Head)}`), "
                + $"said as going on and counting nothing, by the one rule a page laid in memory gives a result's block's head again by (`{nameof(DssHarness.Core.Pages.Paging)}.{nameof(DssHarness.Core.Pages.Paging.HoldsAgain)}`: "
                + $"only where the room left beside it holds the least piece of what follows, `{nameof(DssHarness.Core.Pages.Pieces)}.{nameof(DssHarness.Core.Pages.Pieces.Least)}`, so no page passes its room)",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains($"the names `{nameof(DssHarness.Core.Agents.Policy.ClaudeSettings)}.{nameof(DssHarness.Core.Agents.Policy.ClaudeSettings.Launched)}` sets", architecture, StringComparison.Ordinal);
        Assert.Contains(
            $"the two cache lifetimes (`{nameof(DssHarness.Core.Agents.Policy.ClaudeSettings)}.{nameof(DssHarness.Core.Agents.Policy.ClaudeSettings.CacheTtlVariables)}`) at "
                + $"`agentClients.claude-code.cacheTtl` (`{nameof(DssHarness.Core.Agents.Policy.ClaudeSettings)}.{nameof(DssHarness.Core.Agents.Policy.ClaudeSettings.CacheTtlOf)}`), "
                + $"and every other name Claude Code caches by (`{nameof(DssHarness.Core.Agents.Policy.ClaudeSettings)}.{nameof(DssHarness.Core.Agents.Policy.ClaudeSettings.CacheOverrideVariables)}`) off, "
                + "so the configured lifetime is the one say on a launch's caching whatever the person's environment or settings hold",
            architecture,
            StringComparison.Ordinal);

        // The orchestrators topic lists where a result's blocks are kept, beside its file.
        Assert.Matches(
            "(?m)^  "
                + System.Text.RegularExpressions.Regex.Escape($"<step>/{DssHarness.Core.Agents.AgentCallRecords.ToolResultsDirectoryName}/{DssHarness.Core.Pages.PageKey.CallPrefix}<digest>.txt{DssHarness.Core.Pages.TextBlocks.Extension}")
                + " +beside an answer whose lines head blocks",
            HelpText.Of("orchestrators").StandardOutput);

        // And where a harness_read call's verb's run is kept, beside its answer.
        Assert.Matches(
            "(?m)^  "
                + System.Text.RegularExpressions.Regex.Escape($"<step>/{DssHarness.Core.Agents.AgentCallRecords.ToolResultsDirectoryName}/{DssHarness.Core.Pages.PageKey.CallPrefix}<digest>.log")
                + " +a step whose agent ran one of this tool's verbs with harness_read",
            HelpText.Of("orchestrators").StandardOutput);

        // And where the path of a file handed a step is kept, under the id read_result reads it by.
        Assert.Matches(
            "(?m)^  "
                + System.Text.RegularExpressions.Regex.Escape($"<step>/{DssHarness.Core.Agents.AgentCallRecords.ToolResultsDirectoryName}/{DssHarness.Core.Pages.PageKey.CallPrefix}<digest>{DssHarness.Core.Agents.Runtime.KeptResults.HandedExtension}")
                + " +a step handed a file it reads by an id - ",
            HelpText.Of("orchestrators").StandardOutput);

        // And the digest of a red entry handed the step, whole beside it.
        Assert.Matches(
            "(?m)^  "
                + System.Text.RegularExpressions.Regex.Escape($"<step>/{DssHarness.Core.Agents.AgentCallRecords.ToolResultsDirectoryName}/{DssHarness.Core.Pages.PageKey.CallPrefix}<digest>{DssHarness.Core.Agents.Runtime.KeptResults.HandedExtension}{DssHarness.Core.Results.DigestKept.Extension}")
                + " +beside it, the digest of a red entry handed the step, whole",
            HelpText.Of("orchestrators").StandardOutput);

        // And what a step's call-<digest>.txt holds: each of the three things read_result reads by an id, whole.
        Assert.Contains(
            Prose.Words(
                "a step whose agent's calls the engine decides, on every client: an answer longer than a page, a message of the agent's a compaction gave by reference, "
                    + "or the continuation record the conversation began with, whole, named by the digest of the id read_result reads it by - the call's id, "
                    + $"the message's ({DssHarness.Core.Agents.StoredStream.MessagePrefix}<digest>), {DssHarness.Core.Agents.Runtime.KeptResults.ContinuationId} - "
                    + $"which {DssHarness.Core.Agents.Runtime.AgentTools.ReadResult} gives a page at a time"),
            Prose.Words(HelpText.Of("orchestrators").StandardOutput),
            StringComparison.Ordinal);

        // A leg tool's red log a step is told by its id, a file a refusal names and every red entry handed with a digest are
        // files handed so, the file the log, or the digest's own where no log is handed.
        Assert.Contains(
            Prose.Words($"a red leg's log a leg tool's answer names by id - to a step that reads no file, or one its roots do not hold - and a file a {DssHarness.Core.Agents.Runtime.AgentTools.ReadResult} refusal names "
                + "- and every red entry it is handed with a digest, a leg tool's, its prompt's or its continuation record's: the file's path from the step's directory - "
                + $"the log the digest was read from, or, handed with none, the digest's own file - under the digest of the id ({DssHarness.Core.Agents.Runtime.KeptResults.HandedPrefix}<digest>) {DssHarness.Core.Agents.Runtime.AgentTools.ReadResult} reads it by"),
            Prose.Words(HelpText.Of("orchestrators").StandardOutput),
            StringComparison.Ordinal);

        // And what says a stored stream was read once for the messages an earlier release's compaction named and kept none of.
        Assert.Matches(
            "(?m)^  "
                + System.Text.RegularExpressions.Regex.Escape($"<step>/{DssHarness.Core.Agents.AgentCallRecords.ToolResultsDirectoryName}/{DssHarness.Core.Agents.Runtime.KeptResults.StreamKeptFileName}")
                + " +a step whose stored stream was read, at the first ask of a well-formed message id not kept \\(message-<digest>\\), for the messages an earlier release's compaction named and kept none of: ",
            HelpText.Of("orchestrators").StandardOutput);

        foreach (var owner in new[]
        {
            $"{nameof(DssHarness.Core.Agents.Runtime.AgentToolHost)}.{nameof(DssHarness.Core.Agents.Runtime.AgentToolHost.Serve)}",
            $"{nameof(DssHarness.Core.Agents.Runtime.AgentToolHost)}.{nameof(DssHarness.Core.Agents.Runtime.AgentToolHost.Open)}",
            $"{nameof(DssHarness.Core.Agents.Runtime.AgentToolServer)}.{nameof(DssHarness.Core.Agents.Runtime.AgentToolServer.Read)}",
            $"{nameof(DssHarness.Core.Agents.Runtime.AgentToolServer)}.{nameof(DssHarness.Core.Agents.Runtime.AgentToolServer.CallAsync)}",
            $"{nameof(DssHarness.Core.Agents.Runtime.AgentToolRuntime)}.{nameof(DssHarness.Core.Agents.Runtime.AgentToolRuntime.ServeAsync)}",
            nameof(DssHarness.Core.Agents.Runtime.AgentTools),
            nameof(DssHarness.Core.Schemas.JsonSchemaSubset),
            nameof(DssHarness.Core.Agents.Runtime.ConfinedPaths),
            nameof(DssHarness.Core.Agents.Runtime.AgentFiles),
            nameof(EditedText),
            nameof(EncodedText),
            $"{nameof(DssHarness.Core.Codebase.CodeFileText)}.{nameof(DssHarness.Core.Codebase.CodeFileText.Spans)}",
            nameof(PhaseRunner),
            nameof(DssHarness.Core.Agents.AgentChildSettings),
            $"{nameof(DssHarness.Core.Agents.Runtime.AgentTools)}.{nameof(DssHarness.Core.Agents.Runtime.AgentTools.RetiredTools)}",
            nameof(DssHarness.Core.Web.WebAddresses),
            nameof(DssHarness.Core.Web.WebPageText),
            nameof(DssHarness.Core.Agents.AgentCallRecords),
            $"{nameof(DssHarness.Core.Agents.AgentChildEnvironment)}.{nameof(DssHarness.Core.Agents.AgentChildEnvironment.Own)}",
            nameof(DssHarness.Core.Web.SystemWebNames),
            $"{nameof(DssHarness.Core.Web.HarnessFetch)}.{nameof(DssHarness.Core.Web.HarnessFetch.Connecting)}",
            nameof(DssHarness.Core.Web.ConnectionLiveness),
            $"{nameof(IFilePermissions)}.{nameof(IFilePermissions.CopyMode)}",
        })
        {
            Assert.Contains($"`{owner}`", architecture, StringComparison.Ordinal);
        }
    }
}
