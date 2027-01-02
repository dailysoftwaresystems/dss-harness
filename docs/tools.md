# Agent tools

An agent in a flow, and an agent of a side-task, works through the tools on this page. Each is the harness's own: the
harness decides every call before it runs, runs it itself, and records it. `dssharness help agent-tools` says each in
a sentence, as an agent's model reads it with `harness_read`, and `dssharness help agent-clients` prints the
same list from the same registry (`AgentTools.Registry` in `src/DssHarness.Core/Agents/Runtime/AgentTools.cs`), and a test
holds this page to it: every tool, in the registry's order, its names, its capability, whether it is alone in its turn,
and every member of its input.

## How to read this page

- **Names.** The API clients (`claude-api`, `glm`) give the agent a tool by its plain name, such as `view_file`. The
  `claude-code` client gets the same tool from the engine's own MCP server, named `dssharness`, and Claude Code calls it
  `mcp__dssharness__<name>`, such as `mcp__dssharness__view_file`. It is the same tool, run by the same code.
- **Capability.** An agent definition says what the agent may do: `read`, `write`, `run`, `web`. A definition that
  names none gets all four. `run` gives the leg tools, `run_program` and
  `run_programs`: no tool runs a command line. A tool is offered only where its
  capability is given - six excepted: `read_result`, offered to every step, for it reads the step's own
  conversation's records alone; `graph`, offered wherever the run gives it, its operations chosen by the capabilities
  already; `search_issues`, offered wherever the run gives the step a look at its issues; `wait_call`, offered with any leg tool, `run_program` or `run_programs`; `keep_standing`, which touches nothing; and `request_test_tree`, an advisor's, with which it is given `measure` and `list_tests` too. The run's reporter and its report analyst get `read` alone, held to the run's records: never `git_history`
  or `harness_read`, which read past them.
- **The run's tools.** `graph`, `request_test_tree`, the leg tools - `measure`, `list_tests`, `build_leg` and `run_runner` - `run_program`, `run_programs`, `wait_call`, `search_issues`, `list_slices`, `note_slice`,
  `file_issue`, `amend_issue` and `close_issue`, and `keep_standing` are the run's: offered only where the run gives them - a step whose graph is `tools`; a repository that declares legs,
  and for `run_runner` runners; a reason step or a side-task, for `run_program` and `run_programs`; a reason step that reports issues, and a triage, for `search_issues`; a reason step that stands in a work item, for `list_slices`; one that writes its work item's code, for `note_slice`; a reason step that says `filesIssues`, where the
  repository keeps issues for later, for `file_issue`, `amend_issue`, `close_issue` and `search_issues`; a reason step or a side-task, for `keep_standing` - and never by a
  capability alone. A reason step and a side-task are given the leg tools alike.
- **Alone in its turn.** Calls that read run side by side. A tool that writes or runs waits for the calls before it,
  and the calls after it wait for it. Answers come back in the order the calls were made. `measure`, `list_tests` and
  `build_leg` hold back less: `view_file`, `find_files`, `search_files`, `read_result` and `git_history` asked after one run
  beside it, and wait only for a call before it that may write.
- **Four minutes at most.** A call of a leg tool, `run_program` or `run_programs` whose program still runs after four
  minutes is answered then with how far it is, and its own answer comes by [`wait_call`](#wait_call): a provider keeps what a
  conversation sent it for five minutes, so an answer later than that has all of it written to its cache again. The program runs on, alone as
  before: until it ends a call that reads runs, and one that writes or runs is answered at once that it did not.
- **Whole numbers.** Every whole number a tool takes says its bounds in its schema - its `minimum`, and its `maximum`:
  the most an int holds where what the value goes on to reach holds no more (a page of `web_search`, `harness_read`'s `top` and `lines`, a commit's
  `ancestor` and `parent`, the graph's `page` and `depth`), the one its action declares for a `run_runner` integer
  input that declares one, the most a long holds, 9223372036854775807, for every other
  - and a call past one is refused by the schema, naming the number as the call gave it and the bound, before the tool
  does any of its work. A whole number is read exactly as it is written, never rounded, so a refusal names the number
  the call gave, and `2.0` is the `2` the schema took wherever it is read - a `run_runner` integer input reaching the
  runner as `2`. A bound one member holds against another, or against a file, is the tool's own, said in its refusal:
  an `end_line` before its `start_line`, a `line` past one after a file's last.

## The tools

### `view_file`

- **Names:** `view_file`; Claude Code: `mcp__dssharness__view_file`. **Capability:** read.
- **For:** reading a file's lines, or listing a directory.
- **Input:** `path` (required); `page`, or `start_line` and `end_line` (from 1, inclusive).
- **Answers:** the lines, each as `<line>\t<text>`, a page at a time; a file of more than one page begins each page with
  `page k of n`; a line wider than a page comes in pieces marked `…`. A directory's entries, whole.
- **Touches:** reads one file or directory inside the agent's read roots; writes nothing.
- **Refuses:** a path outside the roots; a pipe, or anything else a read would wait on; a place a `Read(...)`
  restriction refuses; a file that does not read as text, naming it as its path is said and why, a reader's refusal in
  words of its own said as refused by its reader, never in its words.
- Viewing a file is what lets the agent edit it. In a step whose graph was built, a range says first which
  declarations it is a part of (`[part of Cart 4-60, Cart.Add 12-20]`), and where the step's reads are narrowed a whole read of a long parsed file is answered with its outline.

### `find_files`

- **Names:** `find_files`; Claude Code: `mcp__dssharness__find_files`. **Capability:** read.
- **For:** listing the files under a directory whose paths match a glob (`*.{c,h}`, `src/**/*.ts`), in the grammar
  every tool's glob is read by ([below](#how-tools-are-decided)).
- **Input:** `pattern` (required); `path` (the working directory where it is left out).
- **Answers:** every matching path, a page at a time; where there is none, that no file's path matches the glob. In a
  git work tree, what git lists, its ignore rules applied; a repository of its own in it, a submodule or a clone, is not looked in, and a last line names each: one given as `path` is. The harness's own files below the directory - `.harness-config`
  and what it keeps beside it - are left out, and a last line says how many and the `path` that reaches them.
- **Touches:** reads the names under the directory; writes nothing.
- **Refuses:** a directory outside the roots; a glob that cannot be read. A credential slot below it is left out and
  counted, never read.

### `search_files`

- **Names:** `search_files`; Claude Code: `mcp__dssharness__search_files`. **Capability:** read.
- **For:** searching the text of files for a .NET regular expression, a line at a time.
- **Input:** `pattern` (required); `path` (a directory or one file; the working directory where it is left out); `glob`; `case_insensitive`; `context` (lines given around each hit).
- **Answers:** each file's path once and beneath it its matching lines as `line: text`, context as `line- text`, each line once, every hit, a page at a time.
  In a step whose graph was built, a hit inside a declaration stands beneath that one's name and lines (`Cart.Add 12-20`).
  Binary files and files that are no text are passed over; a file that could not be read is counted with why. With no
  hit, that no file's path matches the `glob`, where it takes none; else that no line matches, in how many files read. A repository of its own in the directory is named as `find_files` names it. The harness's own files below the directory are left out
  and said as `find_files` says them; a `path` inside `.harness-config` searches them. A file given as `path` is searched
  though git ignores it. In a step with the codebase graph its description sends who uses a declared name to `graph`'s `uses`
  and a declaration's text to its `body`: measured on recorded runs they took a quarter of a search's characters.
- **Touches:** reads every file under the directory, each decided as its own read; writes nothing.
- **Refuses:** a pattern that needs backtracking (a backreference, a lookaround, an atomic group), naming what it
  holds, for the match takes time linear in each line.

### `read_result`

- **Names:** `read_result`; Claude Code: `mcp__dssharness__read_result`. **Capability:** read; given to every step,
  whatever its capabilities and whether it is given any other tool - any answer may be longer than a page, and any step
  may be given a compaction's record or a continuation record by their ids - and reads the step's own conversation's
  records alone, every step's alike: an id of another conversation's finds nothing kept in this one. A step not given
  `view_file` is told where each thing kept for it is by the id this tool reads it by, never a path it cannot open; a
  result a record replays from another conversation, longer than a page, is given as this conversation's first page of
  its copy, never the page that conversation was given - save where that conversation's file of it was gone before
  the copy was made, nothing copied, when it is the page that conversation was given.
- **For:** reading the rest of an answer that was longer than a page, and what a record names by an id.
- **Input:** `id` (required: a call's number or its id, a compacted message's id, the continuation record's id, or a handed file's id,
  `handed-` and the digest of its path, of the red entry it was handed with, or of a red entry's digest handed with no log); `page`, never with `item`; `item` (an item of the digest the id keeps, as a root's row names it: `d`,
  `f` or `u` and a whole number from 1).
- **Answers:** one page of whole lines; a line wider than a page comes in pieces marked `…`. With `item`, by the id a
  red entry gives - in `read`, or in `log` where the entry names its log by an id: a leg tool's answer's, a step's in a prompt - a red leg's or a red check of CI's - or a continuation record's - its digest
  kept whole for it: the item whole on one line (every
  member, every frame of its stack, its error's every level row), then, where the item names them, the lines of the log it
  was read from, each numbered as the log numbers them - the log read as a page of it is, a line at a time up to the
  item's last line, never whole, and where it was not handed - the step's policy keeping it from it, or none here - is
  there no more, ends before that line or does not read, why after them,
  the log named as the step is told where a file is - an answer longer than a page kept and paged by this call's own id as any other's. Without `item` the id gives the log itself, or the digest itself where it was handed with no log.
- **Touches:** reads the step's own `tool-results/` - a compacted message among them, kept there by the compaction that
  named it - and a file handed the step by the path kept
  for its id there, and the digest kept beside that path (`.digest.json`) where it is asked for an item; writes its page index in the step's directory. A message an earlier release's compaction named and
  kept none of is kept there by the first ask of a message not kept, which reads the step's stored stream once, keeps
  every message of the agent's it holds and writes `tool-results/stream-messages.kept`.
- **Refuses:** an id nothing is kept for; an `item` that is no item's id, before anything is read; `page` with `item`, for each page after an item's first is read by this
  call's own id; an `item` by an
  id that keeps no digest, saying the id a red entry gives is the one; an item the digest does not hold, naming
  the ids it holds (`d1 to d12, f1 to f3 and u1`); a digest kept for the id that does not read, saying why; a page past the last, with the range; a result that does not read - a handed file gone since among them, as there no more - naming its
  file as the step is told where a file is - its path, the id it is asked by, the conversation's stored stream as that, or
  no place where its policy keeps it from the file - and why, with the line it stopped at where it reads a line at a time, a reader's refusal in words of its
  own said as refused by its reader, never in its words, which may name any path. Where a whole line of the stored
  stream read for a message not kept is
  no event, the messages before it are kept and `stream-messages.kept` holds that line and why - where the stream's
  reader refuses it in words of its own, that its reader refused it, at no line: every later ask of one not kept is told
  them, the stream never read again.

### `git_history`

- **Names:** `git_history`; Claude Code: `mcp__dssharness__git_history`. **Capability:** read; never offered to a step
  whose reads are held to one root - the run's reporter and its report analyst - for a commit's message is no path.
- **For:** reading the history of the git repository the working directory is in, through the harness's own git: never
  a shell, never an option the agent writes. A step that reads the main tree from a tree of its own reads its history as
  that tree holds it: the main tree's `HEAD` as the step started, never a commit the main tree moved on to since.
- **Input:** `op` (required), one of:
  - `log`: `from`, `to` (HEAD where it is left out), `paths`, `format` (`subject` or `full`);
  - `diff`: `from` (HEAD where both ends are left out; needed beside `to`), `to` (the tree's tracked files as they stand where it is left out), `paths`, `names_only`;
  - `show`: `commit` (required), `paths`;
  - `file`: `commit` and `path` (both required), `start_line`, `end_line`;
  - `grep`: `commit` and `pattern` (both required), `path` (a file or a directory; the whole commit where it is left out), `glob`, `case_insensitive`, `context`;
  - `blame`: `path` (required), `commit` (HEAD where it is left out), `start_line`, `end_line`;
  - `status`: nothing more;
  - `refs`: nothing more.

  `from`, `to` and `commit` each name a commit as an object, never a text: an object of `id` - a commit's id or its start, 4 to 64 of the hex digits 0-9 and a-f, as `log`, `blame` and `refs` give it - or `ref` - a ref's full name exactly as `git_history`'s `refs` lists it (`refs/heads/main`), or `HEAD`; with `ancestor` N to step N first parents back, then `parent` N to take that commit's Nth parent, the first 1. The
  harness resolves an `id` by the repository's objects alone, never through a ref's name: the one commit whose id begins
  with it is taken, by its whole id, and an id that begins no commit's id, or several, is refused naming how many; a `ref`
  among the refs the repository lists, by its name exactly; then it walks the steps itself, `ancestor` first parents
  back and the `parent`-th parent of the commit stepped to, each step read from the commit's own object (`cat-file
  commit`). An `id` of `HEAD`, which no commit's id can be, is read as the `ref` `HEAD`. git is handed a commit's id alone, never a word of its revision grammar.
- **Answers:** `log` - each commit's short hash, date, author and subject, or its whole message; `diff` - the unified
  diff, or each changed path and how (`A`, `D`, `M`, `T`); `show` - a commit's message and its change against its first
  parent; `file` - a file's lines as a commit holds them, each as `<line>\t<text>`; `grep` - each hit as `search_files`
  gives it, with no hit the same two answers, and the harness's own files left out and said the same way; `blame` - each line with the commit that last changed it, then each of those commits' subject; `status` -
  the tree's staged, changed and untracked paths; `refs` - `HEAD`, then every ref by its full name, each with the
  short id of the commit it names (a tag's own object peeled to what it names). Every path an answer gives is from the
  repository's root. A path in a submodule, or its own, is read in that submodule's repository: a commit of the tree's stands
  there for the one it records of the submodule, and an `id` of the submodule's own, as its `log` gives one, is taken too. A
  `diff`, `show` or `log` there begins with a line that names the submodule, and its paths are from the submodule's root. With no path, or
  one above a submodule, `diff` and `show` tell what changed in it too, after the tree's own change; `log` tells the tree's own commits
  alone, and `grep` names each submodule it did not search. A submodule that cannot be read - never fetched, not
  answered of, or lacking a commit the tree records, as a shallow one does - is named with why at the answer's top (`not whole - submodule 'lib' was not read (...)`)
  and in its place, beside all that can be read; where nothing else was asked for, the call fails. It is never answered from the tree's own repository. Every answer
  is given a page at a time.
- **Paths of `log`, `diff` and `show`:** each of `paths` is a file, a directory with all beneath it, or a pattern, read as a
  work item's `ownedPaths` are (`GlobPattern.FromRoot`), so a review may give them as the plan does: from the directory the
  path is written from, `*.md` that directory's own and `**/*.md` any depth, either slash parting the names of a pattern, names
  compared as the file system compares them. git is handed the names a path begins with before its first wildcard, never a pattern, and the harness
  matches each file git names. A pattern whose names before its first wildcard lie in a submodule is read there: `libs/inner/**`; one that begins above it,
  as `libs/**`, takes the files changed in the submodule too in a `diff` and a `show`. A
  path that takes no changed file is said at the answer's end - `[no changed file matches 'docs/**']` - with why
  where that can be told: a brace or a bracket nothing closes, or that closes nothing, which makes it the path it spells, or a name of the
  root's own where one lies deeper. A `log` lists a merge where it changes what the paths take against each of its
  parents. A pattern is decided as a read by the directory it begins with, and each file it takes on its own.
- **Touches:** reads the repository's objects, and for `diff` without `to` and `status` the work tree; every file an
  answer would show is decided as its own read, and one the agent may not read is left out and counted, never shown;
  writes nothing. No program the configuration names is run: no filter, to clean or smudge a file, whatever the tree's
  attributes ask of it - so `status` and `diff` without `to` compare a file one would convert as its bytes stand - no
  external diff, no text conversion, and no hook.
- **Refuses:** an operation's member it does not take, or a required one left out, naming what it takes; a `diff` given `to` without `from`, saying both ways to ask; a commit
  given as a text - any word of git's revision grammar, `HEAD~1`, `:/text`, `@{...}`, a range - and an `ancestor`
  below 0 or a `parent` below 1, or either past the most an int holds, by the schema; one that
  gives neither or both of `id` and `ref`, an `id` that is neither `HEAD` nor a run of 4 to 64 hex digits in lower case, or a `ref` that is
  empty or holds a control character - each saying why before git is
  asked; one of `paths` that holds `**` inside a name; an `id` that begins the id of no commit, or the ids of several commits, naming how many - an `id` is read by
  the objects' ids alone, never as a ref's name; a `ref` the repository does not list by that name, or one that names no commit; an `ancestor` past the commit's
  first one, or a `parent` past the commit's parents, and a step to a commit the repository does not hold - past a
  shallow clone's first; a path outside the repository; a pattern that needs
  backtracking, as `search_files` refuses it.

### `harness_read`

- **Names:** `harness_read`; Claude Code: `mcp__dssharness__harness_read`. **Capability:** read; never offered to a step
  whose reads are held to one root - the run's reporter and its report analyst - for a verb reads past it.
- **For:** running one of this tool's own verbs that read local state alone, and reading what it answers.
- **Input:** `verb` (required), one of the verbs below; every other member is one of the verb's options, named without
  its dashes in snake_case, or its argument. Each value reaches the verb as one word with its option (`--opt=value`),
  its argument after `--`, so the verb reads no value as an option, whatever it begins with. A choice is one of those
  the schema lists, read from its owner; a name is held to the rule of what it names (`HarnessReadMember.Rule`), given
  as the verb that lists those names gives it. Each verb's item quotes the verb and its members alone, in the table's
  order; what else it names is said plain:
  - `queue`: nothing more;
  - `read-orchestrator-report`: `orchestrator` (required), a run's name as list-orchestrator lists it; `steps`, a
    list of step instances by their spellings as list-orchestrator's steps lists them; `by`, one of model, provider, step, agent,
    type (FlowRunReport.Groupings); `top`;
  - `read-orchestrator-state`: `orchestrator` (required), a run's name; `steps`, a list of step instances by their
    spellings, ended ones among them; `all` (a flag); `raw`, one of OrchestratorStateService.RawNames, a record as
    written in place of the state; `from`, with raw of a log, the next an earlier reading of it answered (LogCursor);
    `lines`, with raw of a log, 1 or more; `json` (a flag);
  - `read-run-state`: `run` (required), a build's, test's, run's or sweep's id as its first line names it (RunId);
    `legs`, each one leg's name; `raw`, one of run, log, affected (RunStateService.RawChoices), in place of the
    state a record as written, or with affected the tests each leg chose for its changes; `phase`, with raw log, as leg/phase; `from`, with raw, the next an earlier reading of the same file
    answered (LogCursor); `lines`, with raw, 1 or more; `json` (a flag);
  - `read-anchor`: `ids` (required), anchor ids as read-anchors lists them; `pending`, `done`;
  - `read-anchors`: `pending`, `done`, `band` (each one of P0 to P5, AnchorPriority.Bands), `open`, `closed`, `lint`;
  - `check-anchor-balance`: `base`, a commit named as the git_history tool names one (AgentCommit), never a text; the
    harness resolves it to its id in the repository of the working directory before the verb runs, and the verb's
    command line holds that id alone - a working directory in no work tree, and every refusal git_history gives of a
    commit, refuse the call before anything starts;
  - `check-anchor-arms`: `legs`, each one leg's or leg set's name as config.json declares it - no comma and no space
    (LegSelection.NameProblem);
  - `check-anchor-citations`: `current_commit`, `current_tree`;
  - `validate-workflow`: `workflow`, a workflow's name (WorkflowName);
  - `check-root-litter`: nothing more;
  - `list-worktree`: nothing more;
  - `list-orchestrator`: `orchestrator`, a run's name; `steps` (a flag), `questions`, `json`;
  - `list-side-tasks`: nothing more;
  - `verify-git`: nothing more;
  - `help`: `topic`, one of the help topics' names.
- **Answers:** what the verb answers: its JSON document, the one its `--json` gives on every exit, or what it writes on
  its standard output; these answer in text, on both their streams: `check-root-litter`, `verify-git`, `help`; and
  these in text, as small as it is, and in their document where `json` asks it: `read-orchestrator-state`, `read-run-state`,
  `list-orchestrator`. Their text leaves out what `json` says the document holds beyond it: the plan step by step, paths and times of
  records, a plan update's own words. A control character in a text answer is said as its escape;
  a log read raw says where to read on, which `from` takes. A page at a time. A verb that exits other than 0 is a failed call, its exit said before its document.
- **How:** run as a child of this tool, started as the tool starts itself, in the agent's working directory, as a phase
  is: contained and ended whole, stopped where it prints nothing for as long as the step's stall bound, where the step
  sets one. Its environment loses every secret-shaped name but those `agentPolicy.keepEnvironment` gives back, and
  carries the agent's mark, under which `validate-workflow` reads the workflow cache alone and fetches nothing, and no
  git it runs runs a filter the configuration names, whatever the tree's attributes ask of it. Every git it runs meets
  a tree an isolated agent works over as the launching process's gits do - through the tree's mirror, by the pins the
  launch recorded where every process of this tool's reads them - so nothing the work planted there, a pipe or a
  configuration, is opened or run. A file it reads is opened never waiting on a pipe, and one is refused.
- **Touches:** whatever the verb reads; writes the verb's log - its command line, both its streams and how it ended -
  beside the answer in the step's `tool-results/`.
- **Refuses:** a verb it does not serve, saying why:
  - `write-anchor`: it writes the tree, which the file tools do;
  - `set-anchor`: it writes the tree, which the file tools do;
  - `fix-line-endings`: it writes the tree, which the file tools do;
  - `export-workflow`: it writes a file;
  - `query-codebase-graph`: the graph tool answers it;
  - `check`: it asks a remote and GitHub with the person's own credential, for a run a person starts;
  - `follow-submodules`: it commits and pushes, with the person's own credential;
  - `check-ci-legs`: it reaches GitHub with the person's own credential, and a run's ci-read and ci-wait steps read CI;
  - `read-ci-failures`: it reaches GitHub with the person's own credential, and a run's ci-read and ci-wait steps read CI;
  - `run-side-task`: a side-task is a person's own conversation in the person's terminal, with no limit of a run's, and
    no agent starts one;
  - every other verb the tool has: it reads a credential slot or writes this tool's own state or install, which a
    person runs.

  An option that is not given, saying why:
  - `--markdown` of `read-orchestrator-report`: it is a person's form of the report, and the verb answers in its JSON
    document;
  - `--item` of `read-orchestrator-state`: it is a person's look at one work item, and reads the worktree of the agent
    that builds it; steps and raw tell what each of its steps did;
  - `--transcript` of `read-orchestrator-state`: it is a person's form of the streams raw stream gives, a step at a time;
  - `--follow` of `read-orchestrator-state`: it goes on until the work item ends, for a person who watches;
  - `--diff` of `read-orchestrator-state`: it reads another agent's worktree, and the credential slot whose secrets it
    masks;
  - `--hosts` of `read-run-state`: it asks each declared host over ssh, with the person's own access;
  - `--current-pr` of `check-anchor-citations`: it reaches GitHub with the person's own credential;
  - `--hosts` of `list-worktree`: it asks each declared host over ssh, with the person's own access.

  A member the verb does not take - said so before the schema, which holds every verb's members in one, reads it - or a
  required one left out, naming what it takes; a choice none of those listed,
  by the schema; a name its rule refuses, saying why; a command line holding a secret. A value that begins with `-` or
  `@` is that value: the verb is given it where it reads no option, and the tool reads no file of words.

### `create_file`

- **Names:** `create_file`; Claude Code: `mcp__dssharness__create_file`. **Capability:** write. **Alone in its turn.**
- **For:** writing a new file, in UTF-8 with no byte order mark, the directories on the way made.
- **Input:** `path`, `content` (both required); `overwrite`.
- **Answers:** what was written.
- **Touches:** writes one file inside the writable roots; a step with `writes` writes only the paths those name, and
  `.temp/`, the scratch of the tree it works in: made with a `.gitignore` of its own as it is first written, so git ignores all it
  holds and no fold takes any.
- **How:** written relative to its directory, held from the writable root it was decided in, so a link put in the way
  between the check and the write reaches nothing. The codebase graph is synced behind it: the write waits for no sync. A side-task's call holds the
  main tree's write lock.
- **Refuses:** a file that is there, unless `overwrite` is true; a path outside the writable roots or through a link; a
  place a `Write(...)` restriction refuses; git's own files; the protected paths, those Claude Code
  guards and this tool's own (where `agentPolicy.protectedPaths` is on).

### `replace_in_file`

- **Names:** `replace_in_file`; Claude Code: `mcp__dssharness__replace_in_file`. **Capability:** write. **Alone in its
  turn.**
- **For:** replacing an exact string in a file the agent viewed since it last changed.
- **Input:** `path`, `old_string`, `new_string` (all required); `replace_all`.
- **Answers:** what changed. The file keeps its encoding, its line endings and whether it ends with a newline.
- **Touches:** writes that file, as `create_file` writes.
- **Refuses:** a file never viewed; a file that changed since it was viewed; an `old_string` that is not there exactly
  once (unless `replace_all`); every refusal of `create_file`.

### `insert_in_file`

- **Names:** `insert_in_file`; Claude Code: `mcp__dssharness__insert_in_file`. **Capability:** write. **Alone in its
  turn.**
- **For:** inserting lines before a line of a viewed file; one past its last line appends.
- **Input:** `path`, `line`, `text` (all required).
- **Answers, touches, refuses:** as `replace_in_file`.

### `create_directory`

- **Names:** `create_directory`; Claude Code: `mcp__dssharness__create_directory`. **Capability:** write. **Alone in its
  turn.**
- **For:** making a directory and every directory on its way; one that is there already is no error.
- **Input:** `path` (required).
- **Touches and refuses:** as `create_file`.

### `delete_file`

- **Names:** `delete_file`; Claude Code: `mcp__dssharness__delete_file`. **Capability:** write. **Alone in its turn.**
- **For:** deleting one file.
- **Input:** `path` (required).
- **Refuses:** a file that is not there, so a wrong path is never taken for done; a path a delete may not take. In a
  step with `writes`, a delete outside them is allowed only for a file the step made itself (git is asked whether it is
  untracked and new since the step began). Otherwise as `create_file`.

### `delete_directory`

- **Names:** `delete_directory`; Claude Code: `mcp__dssharness__delete_directory`. **Capability:** write. **Alone in its
  turn.**
- **For:** deleting an empty directory, or everything in it with `recursive`.
- **Input:** `path` (required); `recursive`.
- **Refuses:** one of the agent's roots; a directory that is or holds a link; one that holds a path that may not be
  taken away; one that holds more than 2,000 entries. Otherwise as `create_file`.

### `move_path`

- **Names:** `move_path`; Claude Code: `mcp__dssharness__move_path`. **Capability:** write. **Alone in its turn.**
- **For:** moving or renaming a file or a directory inside the writable roots, the directories on the way made.
- **Input:** `from`, `to` (both required); `overwrite` (a file at the destination only).
- **Touches:** both ends are writes; the source is taken away as a delete takes it. A viewed file is edited at its new
  place without a new view.
- **Refuses:** as `delete_directory` for a directory; a directory at the destination; a file there without
  `overwrite`. Otherwise as `create_file`.

### `web_fetch`

- **Names:** `web_fetch`; Claude Code: `mcp__dssharness__web_fetch`. **Capability:** web.
- **For:** reading one public web page as text.
- **Input:** `url` (required).
- **Answers:** the page's text inside a block that says where it is from and that it is information, not instructions.
- **Touches:** the web, through the harness's own fetch: `http` and `https`, redirects followed, text types alone, HTML
  reduced to its text, no cookie, no credential, no proxy. Writes its record and, for a long page, `tool-results/`.
- **How:** each address, the first and each redirect, is decided and written to `web.jsonl` before anything leaves the
  machine, and its answer after.
- **Refuses:** an address holding a secret of the run; an address that is not public (this machine, its network, a
  cloud's metadata service); a host outside `agentPolicy.webDomains` where that list is set; a `Web(...)` restriction.

### `web_download`

- **Names:** `web_download`; Claude Code: `mcp__dssharness__web_download`. **Capability:** web.
- **For:** keeping one public file of any type and size: an archive, an image, a specification; and unpacking an archive.
- **Input:** `url` (required unless `path` is given), `unpack` (whether the file is unpacked too), `path` (with
  `unpack: true`, in place of `url`: a file it kept already in this run, unpacked with no address asked).
- **Answers:** `path`, which the agent's other tools take as it is; `type`, as the server said it; `size`, in bytes;
  `sha256`. Never the bytes. Unpacked, `unpacked`, the folder; `files`, how many and their bytes together; and, where there
  are any, `not made`, the links, the files only a hard link holds, the devices and the kinds of entry not read, by count, and `names Windows cannot hold`.
  With `path`, these alone.
- **Touches:** the web, as `web_fetch` does, and the main checkout's `.downloads/<run>-<start>/` (`.downloads/side-task-<task>-<start>/` for a
  side-task), `<start>` being when its record says it began, in UTC: a folder of its own for ever, which git ignores and every agent of the run reads. The file's name is half its content's sha256, a dash
  and the name the server gave it, else its address's last part, only letters, digits, `.`, `_` and `-` kept.
- **How:** each address, the first and each redirect, is decided and written to `web.jsonl` before anything leaves the
  machine. The bytes are kept as they were sent, written as they come and hashed on the way; the file is put in place
  whole, or nothing of it is left - save where the harness is killed as it writes: the file it had begun,
  `download.tmp-` and eight digits, is taken away by the run's next download or by its deletion. A file kept has no right to
  be run where a system keeps one, and `run_program` refuses what lies there. The same bytes again are the same path.
- **How it unpacks:** itself, with no program: a zip, a tar, or a gz of a tar, told by its bytes and
  not by its name, into a new folder beside it, the file's name and `-files` (`-files-2`, and so on, where one is there). Each
  name is read part by part and made below that folder alone. No link and no device is made, no entry's right to be run is
  kept, and a name Windows can hold none by is said on every system and made where the system holds it. The whole is
  refused, and the folder taken away, where an entry's name leads out of the folder, where one would go where another
  stands or has a name this system takes for another's (`Docs` and `docs` on Windows and macOS) or holds no entry by (one too long), where an entry is encrypted, and
  where the archive is broken, cut short or of another kind. An entry is told by its number and its name's last part, of which only what a kept file's name
  may hold stays. It has no limit of its own on size, count or depth: it is refused where the disk has no room for it, and the step goes
  on. Whatever comes of it the file stays kept, and the answer says why it was not unpacked. A folder a killed harness left
  half filled, told by its mark (`unpack-` and the folder's name), is taken away as a file it had begun is.
- **Refuses:** what `web_fetch` refuses of an address; an answer that is no file (any status but 200 and 203); a file
  the step's `Read(...)` restrictions keep from the agent; every download where git does not ignore `.downloads`, naming
  `init`; and every one where the run's folder is there and is another's. A disk with no room for the file ends the step (16).

### `web_search`

- **Names:** `web_search`; Claude Code: `mcp__dssharness__web_search`. **Capability:** web. Offered only where the step
  has a source to search.
- **For:** searching the web through the sources `agentWebSearch` declares - search APIs, feeds, the harness's own index
  of a site - never a search engine's results page.
- **Input:** `query` (required); `sources` (by name; every one of the step's where it is left out); `page`.
- **Answers:** each source's results - titles, addresses, snippets - in its own part, inside a block that says they are
  from the web; or what the source came to (no results, a limit, a failure, a refusal).
- **How:** each request decided and recorded in `web.jsonl`; a step's requests bounded by `maxPerStep`. A side-task on an
  API client also asks the provider's own search, as one more part.
- **Refuses:** a source the step does not have; a search past the step's bound; what the web's rules refuse.

### `graph`

- **Names:** `graph`; Claude Code: `mcp__dssharness__graph`. **Capability:** read; its `edit` needs write. The run's:
  offered where the step's graph is `tools`, whatever the step's capabilities.
- **For:** asking the codebase graph instead of reading files whole.
- **Input:** `op` (required) and the operation's members: `query`, `kind`, `path`, `symbol`, `symbols`, `also`, `relation`,
  `depth`, `full`, `data`, `hash`, `text`, `reason`, `page`. Operations: `uses`, `find`, `node`, `related`, `outline`,
  `around`, `impact`, `body`, `sites`; `edit` where the agent writes; `wholeFile` where the step's reads are narrowed;
  `pack`, `changes` and `map` where the step has them.
- **Answers:** `uses` every use of all the names given - declarations, a type with its members and its extension methods, what
  stands for one through an interface or an override, what stands outside the repository, quoted texts -: each file once, each
  declaration in it that uses one with its own lines, and each line that does, with its text and what it does there (makes, inherits, implements, overrides, calls, reads,
  includes, names, tests); then how many lines hold a name in a comment or a text, and which code bound to nothing writes it.
  With `also`, only the members that use one of `symbols` and each name of `also`, a line each with its uses in the order of its lines; then those that reach some of them only through the members they call, however far, each with
  the nearest way after `>`, the nearest first; how many calls of an interface's member one of these answers were not gone through; and how many use some of them alone.
  `related`, `outline` and `sites` list places in the same form, with no code, no
  signature and no summary. `find`, `node`, `around`, `impact` and `body` name a node by its handle, kind, signature and
  `path:start-end #hash`. All a page at a time. What names a node, by `node` and by `related` one hop off, is its references:
  how many, by project, then its lines by
  file and by the declaration that makes them, of a declaration outside the repository too, and of `path` alone where it
  is given; a declaration only
  generated code declares - a C# type or member a generator wrote - that something names, or that runs code of the
  repository's, is a node of the kind `generated`, in no file, named by its assembly and its compiler's
  id of it: between each reference to it and what its own code names, said once by its own project, and between each call of
  one and each member that answers or overrides it. What calls, reads or
  writes, names or tests a member it overrides, or an interface's member it answers for its type, is listed with the
  member's own callers, users, references and tests, its lines after `through` and that member, by the edges the
  graph holds, never by a name; `node`'s answer says what the node's resolver could not bind of it, with why -
  of a declaration only generated code declares too, by the file it is in.
- **Touches:** reads the step's view of the graph and the files it parsed; `edit` replaces one node's lines where its
  hash is unchanged.
- **How:** reads run with other reads; `edit` and `wholeFile` stand alone in their turns by their operation, and an
  `edit` holds a side-task's lock, answers from its own file read alone and is synced behind, as every write is; an operation
  that reads the graph first takes in what was written before it. Each call, escape and outlined read is a line of the step's
  `graph.jsonl`.
- **Refuses:** an operation the step was not given; an edit whose hash moved; a path the policy refuses.
- **Outside a run:** a person asks the read operations of a checkout's own graph by `query-codebase-graph`, and gives them
  to their own agent, the same tool with no `edit`, by `query-codebase-graph --serve`.

### `request_test_tree`

- **Names:** `request_test_tree`; Claude Code: `mcp__dssharness__request_test_tree`. **Capability:** read. **Alone in its turn.** The run's:
  offered to a run's advisor where the repository declares legs, whatever its capabilities, and to no other agent. With it an advisor, which
  only reads, is given `list_tests` and `measure`, and nothing else that builds, runs or writes.
- **For:** asking for a tree to run tests in, where what the run's records and its legs' logs show does not answer. `list_tests` and `measure`
  run nothing until it is asked for.
- **Input:** nothing.
- **Answers:** `ready`, and `code`, the code tested by name: the commit, or a tree as it stands with its changes in no commit; `reason`
  where there is no tree; `waitedForRoomSeconds` where it waited.
- **Touches:** where the advisor reads a commit, a worktree of it in the run's temp, which is the advisor's alone and is taken away as it ends;
  where it reads an agent's tree, or the main checkout for a `commit` step, nothing: its legs then work in their own local copy of that tree.
  Nothing of either reaches the repository.
- **Waits** where the disk has no room for the tree, or for a leg's copy as `measure` or `list_tests` first needs it, until it has: the
  question says why, it stays open to an answer, which ends the wait, and neither the advisor's time limit nor its stall counts it.

### `measure`

- **Names:** `measure`; Claude Code: `mcp__dssharness__measure`. **Capability:** run. **Alone in its turn.** The run's:
  offered where the repository declares legs.
- **For:** building and testing the agent's work on one leg the configuration declares, through the same test service
  the engine's own test steps use.
- **Input:** `leg` (required: one of the legs the configuration declares, the schema listing them; built as its own
  configuration declares), `tests` (each exactly as `list_tests` gives it - a unit's name runs the unit, a test's
  that test alone where the leg's runner can be given one, else the unit that holds it - never a runner's filter; absent or empty for every test of the leg), `cell` (required: what is
  measured, as the agent's record names it).
- **Answers:** JSON: `leg`, `tests`, `cell`, `result` (`passed`, `failed` or `unmeasured`), and where they
  apply `verdict`, `detail`, `reason`, `red`, `unpassed`, `waited`, `runDirectory`, `records`. `waited` is how long the leg was
  held back by its machine before its work was let start, read from the run's own record: `leg`, `for` (`queue`, `memory` or
  `room`) and `seconds` of each cause - time of the call no build or test took - left out where it did not wait; `waitedUntold`
  says why where that record does not read. `mend` says who puts right what ended the leg where that is nothing the code is at
  fault for: `person` - the harness refused, or the machine or the configuration did not let it run, `file` naming the one
  refused where one was - or `time`, another run or process being in the way; left out for every other end. A failed leg's `red` is the entry a
  leg step hands of it: the phase that did not pass, the digest of what it printed with the lines the digest does not
  hold, and its log by its path where the agent may open it, else by the id `read_result` gives it by - a log its roots
  do not hold among them - or by nothing where its policy keeps it from the log, its last lines told beside the digest
  all the same - as where the log, named, does not read - all the lines of a log no longer than they are;
  `read_result` with an `item` of the root's rows gives that item whole and, where it names them, the log's lines it was
  read from, or why not, the digest kept whole for it, by the id the entry gives once: its `log`, where that is an id, else its
  `read`, beside a digest whose log is a path or is not named - the same entry wherever a leg tool hands one.
  A leg that neither passed nor failed - refused, skipped, stopped, a
  name its listing does not hold, no verdict reached - holds the same entry as `unpassed`. One run
  shows every cell whose tests its reports name as run, until the tree is edited: a closure record names the cell, the leg and the tests, and its check finds the run, the workflow's own test steps among them.
- **Touches:** the agent's tree, as a build and a test run do; its records in `measures/<call id>/` of the step's
  directory, `measure.json` holding the answer; and, for each red entry with a digest, in the step's `tool-results/` the
  path kept for the id the entry gives and the digest whole beside it (`.digest.json`), which `read_result` reads.
- **How:** run as every leg step's legs are: admitted onto the machine's slots at the run's priority (a side-task's at
  the least, for it belongs to no run), under the isolation of the executions agents' work runs in, its ledger kept. An
  agent that only reads and has no tree of its own measures in a local copy of the main tree; a side-task's agent works
  over the main tree itself, and its call's legs hold the main tree's write lock in the leg run's order: each leg that
  works in the main tree once it is admitted, for its work, and the reading a copy is made of before any leg waits -
  never while a leg waits for its slot, so the run's folds are not held back by its wait.
- **Answers unmeasured, with why:** a leg not declared; a test named by nothing; a name the leg's listing does not
  hold, or one whose tests its runner runs none of (skipped or disabled, or run only where that is asked for), each such
  name said once, in `detail` as the leg's line says it, the `reason` naming `list_tests`; a leg that passed where a test named did not run - its reports say it was skipped or
  disabled - or where no report of its run names it, each such name said, for its verdict is that of every unit that
  ran; a leg that failed where its reports name none of the tests named red (a unit's name is red where a test of
  it is) - each that passed, did not run or no report names said, with the tests they name red and its `red` entry: a
  leg is `failed` only where its build failed or a test named came out red (any test of it where the call names none);
  a leg whose runner no shard strategy of the harness lists, or whose
  runner cannot be given a choice of its tests, given tests by name - refused before the build where its test command
  is known then, nothing run, with the `reason` alone (no `verdict`, no `red` entry), and failed, for it ran none of what
  it was asked, with its `red` entry, where it is met only after the build - and one that could not list its tests to
  find those named, failed so with its `red` entry; a leg refused, skipped or stopped; a machine with
  no isolation where `agentPolicy.isolation` is `required`; a tree whose `.harness-config` differs from its HEAD - every
  leg tool reads that directory as HEAD holds it, so an action file the agent wrote there, or a configuration it
  changed, runs only once committed - each file named, to commit or revert (the tool's own state there, and the
  credential slots, which no commit holds, never). A call's run reads `.harness-config` - the configuration, a
  `run_runner` call's each action with the scripts beside it, and what a test leg's runner is, starts in or is handed
  there, whether a line starts one, runs beside it or names it among its words - whole, from a directory's name inside
  a word to its end, or relative to where a step that starts in the tree starts (one that starts in that directory reads
  it there by itself) - and what a runner's or its step's `env` value, a test leg's `env` value, a value of the leg's
  host's `env` still as configured (handed to its build, its test leg's runner and its runner's steps alike) or a CMake
  toolchain's `CMAKE_TOOLCHAIN_FILE` names there; an
  input's value as it is given; a place the tool writes or keeps there, as `{stepBuild}` and a test leg's results
  directory, the tree's - and one a link of the commit leads a path to, the place that link leads to in the tree; every
  other word - an address, an option, a path anywhere else - exactly as written, a separator it ends in kept, as a path
  read at the commit's place keeps one; a build's other words, which take no name in braces, as they name the tree - as the commit the tree's HEAD named as the call began,
  before its check, holds it - as its copy holds it, one for each address of that directory - a digest of what it holds
  and of the build of the tool that writes it (`CommittedHarness.AddressOf`) - kept in the run's own place
  (`committed/<digest>` of the run's or the side-task's directory), written once by the first call whose
  commit holds it and read by every call after it, never rewritten, so a build is handed one path while the
  directory is unchanged,
  its files read-only, so no one edits it, and handed to no step - read by the tool, and by a build it hands a CMake
  toolchain's file or a value of its host's `env` there (a step or a test leg's runner whose program, start,
  word or env value lies in that directory is started at, in and handed a copy of its own for the call, made from what the commit
  wrote, in the call's records, so no call's writes there reach another's) - and never into the tree,
  so nothing written there after the check is what runs - a
  commit whose `config.json` the reader refuses, that holds none, or that holds it as a link, refusing the call, naming
  the commit's file (a link in its own words), and
  every refusal of what was read from the commit naming the commit's file as `<commit>:<path>`, never the run's
  copy; a
  copy a leg runs in is given that commit's `.harness-config`, and is carried what that commit's sync keys
  (`sync.exclude`, `sync.neverTransfer`) leave of the tree. A link the commit holds there - each link on its way
  followed as the tree follows it, a link to a directory read through where it leads, and a `..` after one taken as
  this machine's system takes it, one after what is no directory the commit holds refused, as that system's reader
  fails it, in a link's way and a run's path alike - is followed only inside the
  actions directory, to a file or a directory the commit holds there, and refused otherwise, naming it a link: the
  refusal of the runner whose action it reaches or whose action's directory holds it alone, and of the runner, the
  test leg or the build a step, a runner, a toolchain's file or a value of a host's `env` of which starts in, starts
  or names a place reached through it, before anything of it starts - the build named by the CMake value it sets, by
  that value's name, or by its host's variable's name, never by a value.
- **Refuses:** a call holding a secret of the run; a call selecting a leg the commit's configuration has act on another worktree
  (`worktree`), whose tree holds what was written there since, which no check looked at - before any host is measured,
  every such leg it selects named in the one refusal, each with its worktree.

### `list_tests`

- **Names:** `list_tests`; Claude Code: `mcp__dssharness__list_tests`. **Capability:** run. **Alone in its turn.** The
  run's: offered where the repository declares legs.
- **For:** listing the tests of one leg the configuration declares, on the leg's own build, running none of them.
- **Input:** `leg` (required: one of the legs the configuration declares, the schema listing them); `name` (a unit's or a
  test's name, or part of one, in any case: only the units and tests that hold it are answered).
- **Answers:** JSON, a member and a name to a line: `leg`, `listed`, `name` and `holding` where the call gave a name - how many of the leg's units hold it -, and where the leg listed its tests `units` - each
  unit its runner lists, `unit` its own name and `tests` the names its tests are listed by, each exactly as the listing
  names it, and `off`, where any, those its runner runs none of - skipped or disabled, or run only where that is asked
  for - which a `measure` naming one runs nothing of; a unit's own name runs the unit whole. Where it listed none: `verdict`, `detail`, `reason` and the leg's
  `red` entry where its build or its listing failed, as `measure` gives it, or `unpassed` for any other verdict. Then `waited`, as `measure` gives it, `runDirectory` and
  `records`. A listing longer than a page is given a page at a time, each page of whole lines: `read_result` with the
  call's id gives the rest.
- **Touches:** the agent's tree, as a build does; its records in `listings/<call id>/` of the step's directory,
  `call.json` holding the answer; and what a red entry keeps in `tool-results/`, as `measure`.
- **How:** as `measure`: the leg built and its runner asked for its listing through the test service (a host's leg by
  the host), by the one shard strategy that serves its runner. A leg the run listed on a tree that held the same - the
  same commit, with the same changes - is answered from that listing, kept in the run's `listed/`, and nothing is built, as `detail` says;
  two calls at once make it once.
- **Lists nothing, with why:** a leg whose runner no shard strategy of the harness lists, or whose runner cannot be
  given a choice of its tests - refused before the build where its test command is known then, nothing run, with the
  `reason` alone (no `verdict`, no `red` entry), and failed with its `red` entry where it is met only after the build -
  and one whose build or listing failed, failed with its `red` entry; a leg refused, skipped or stopped; a machine with
  no isolation
  where `agentPolicy.isolation` is `required`.
- **Refuses:** a leg the configuration does not declare; a call holding a secret of the run; a call selecting a leg
  that acts on another worktree, as `measure` refuses it; a tree whose `.harness-config` differs from its HEAD, as
  `measure` answers it.

### `build_leg`

- **Names:** `build_leg`; Claude Code: `mcp__dssharness__build_leg`. **Capability:** run. **Alone in its turn.** The
  run's: offered where the repository declares legs.
- **For:** building legs the configuration declares, through the same build service the engine's own build steps use,
  testing nothing: a proof that what is written builds.
- **Input:** `legs` (required: at least one, each a leg or a leg set the configuration declares, which the schema
  lists); `keep_going` (each leg's build goes on past its first failing units, so every one is named).
- **Answers:** JSON: `legs` and `keepGoing` said back, then what a build step answers - `passed`, `exitCode`, each leg's
  verdict, `red` (each failed leg's entry, as `measure` gives it, with the units that failed to build), `runDirectory`
  - with `summary` (the run's own line), `isolation`, `waited` (each leg's, as `measure` gives it), `mend` (as `measure` gives it) and `records`; or `passed`
  false and `refused` with why nothing ran.
- **Touches:** the agent's tree, as a build does; its records in `builds/<call id>/` of the step's directory,
  `call.json` holding the answer; and what a red entry keeps in `tool-results/`, as `measure`.
- **How:** as `measure`.
- **Refuses:** a leg not declared; a machine with no isolation where `agentPolicy.isolation` is `required`; a call
  holding a secret of the run; a call selecting a leg that acts on another worktree, as `measure` refuses it; a tree
  whose `.harness-config` differs from its HEAD, as `measure` answers it.

### `run_runner`

- **Names:** `run_runner`; Claude Code: `mcp__dssharness__run_runner`. **Capability:** run. **Alone in its turn.** The
  run's: offered where the repository declares runners (`predefinedRunners`) - every runner it declares, each one named
  in its schema; no key narrows which, so a runner declared is one an agent may run, reaching what it reaches (below).
- **For:** running a runner the configuration declares on its legs, through the same runner service the engine's own run
  steps use: the runner's own phases or action steps, never a command the agent writes.
- **Input:** `runner` (required); `legs` (each a leg or a leg set the configuration declares, which the schema lists -
  among the runner's own where its declaration names them; the runner's own where it is left out); `inputs` (an
  object of typed values by the input's name, the rest taking what the runner's `.env` supplies, else their defaults).
  The schema is one closed object, never an `anyOf` at its top, which the Claude API refuses: `inputs` holds a
  property for every name an input of a kind takes among the runners, as the commit the agent's tree's HEAD names
  declares them and their actions - the commit a call's run reads, so a file written there since is offered only once
  committed - typed by its kind (a choice's values, a whole
  number, `true` or `false`, a list's items, a name's, a path's and a commit's form as a `pattern` the call is held to -
  a name Windows gives a device said in words, which no such pattern can leave out - an integer's bounds as `minimum`
  and `maximum`, the most a long holds its `maximum` where the action declares none, the call held to them too),
  saying the runners that take it, and a nested `anyOf` of the forms where
  runners declare one name differently. Each value reaches the run as the text `--input` gives - a whole number as the
  plain digits of the one exact reading of it (`7.0`, `1e2` and `-0` as `7`, `100` and `0`, the digits the runner's
  declaration reads), a boolean as JSON writes it, a list's items joined by one space and an empty list as no text -
  which a host running
  one of the call's legs reads as given - an item that is not one word refused - and the
  chosen runner's own declaration holds it: a name it does not declare is refused, naming its inputs. A runner whose
  action file cannot be read as the tools are offered - one the parser refuses, or a file that cannot be opened - takes
  no input of the schema, and a call naming it is answered with that refusal, whatever inputs it gives; every other
  runner, and every other tool, is offered as ever. An agent's value goes only to an input that
  declares a `kind` (`help runners`), held to that kind - a path, and each item of a list of paths, asked of the
  agent's own policy as the input's `access` says, and filled as the whole absolute path in the leg's tree; a commit,
  its id or the start of one, resolved by the object's id alone - once for the whole call, in the tree the run is
  started in, before any leg is placed - and every leg handed the one commit's full id where every declaration of
  its name takes a commit (one another declaration takes as something else is handed as given, each leg resolving
  it). A value of a
  kind but `choice` stands only as a word of its own, whole, after the name of a plain program - never a batch file,
  which cmd runs reading its words again as code - which the action file
  is held to when it is read (`help runners`), so no line is read again for an agent's value: as the schema is made,
  each runner's file is read on its lines' words as a run here fills them - the runner's env, and this machine's `.env`
  as it stands then making a program word the program it names - and a runner whose lines so read place a value where
  it runs as code, or every runner while this machine's runner values cannot be read, gives `inputs` no property. An agent's value never
  stands in for one the runner's `.env` or its secrets supply. Each is refused naming the input; a person's own
  `run --input` is held to none of these. A step's
  `workingDirectory` filled in to an absolute path or one climbing out with `..` is refused whoever gave the value,
  before anything runs. A refusal of an input with no value, or of a name no step reads, speaks of the call's `inputs`,
  never `--input`.
- **Answers:** JSON: `runner`, `legs` and `inputs` said back, then what a run step answers, as `build_leg` gives it; or
  `passed` false and `refused` with why nothing ran.
- **Reaches:** what a person's `run` of the runner reaches: the runner's own `.env` values and its secrets on the
  machine each leg runs on - handed to its steps as their lines name them, never in the answer - and the network, as
  the isolation leaves it: the isolation holds where the runner's work writes, not where it connects.
- **Touches:** the agent's tree, as a run does; a runner that writes the tree (`writesTree`, its own or a run check's, as
  the configuration the legs run with declares it - the one reading the runner service decides by) runs in the tree
  itself, and the codebase graph is told as its last leg in the tree ends, however it ended, that anything may have been
  written: its next sync, which no run waits for, compares the whole tree - a side-task's under the main tree's write lock, so never once a fold that
  waited for the lock has begun to write it. Its records in
  `runner-runs/<call id>/` of the step's directory,
  `call.json` holding the answer; and what a red entry keeps in `tool-results/`, as `measure`.
- **How:** as `measure`, a side-task's call's legs holding the main tree's write lock as every leg tool's do.
- **Refuses:** a runner not declared; a leg not declared, one outside the runner's own where its declaration names
  them, or one none of the runner's steps runs on; an input its action does not declare, or one given twice; a value
  for an input the runner's `.env` or secrets supply; a value for an input that declares no `kind`, one its kind
  refuses, or a path the agent's own policy does not let it reach as its input's `access` says; a step whose
  `workingDirectory` its values fill in to an absolute path or one climbing out with `..`; a
  runner that writes the tree where the agent writes no file, where its step's `writes` narrow what it writes (a
  runner's writes cannot be held to them), or where the agent has no tree of its own; a machine with no isolation where
  `agentPolicy.isolation` is `required`; a call holding a secret of the run; a call selecting a leg that acts on
  another worktree, as `measure` refuses it; a tree whose `.harness-config` differs from its HEAD, as `measure` answers
  it.

### `run_program`

- **Names:** `run_program`; Claude Code: `mcp__dssharness__run_program`. **Capability:** run. **Alone in its turn.** The
  run's: offered to a reason step and a side-task, whatever the repository declares - but one that only reads and
  has no tree of its own, where the machine has no isolation to hold a program to that.
- **For:** running one program with its arguments - a script the agent wrote, one test, a refactor - and never a shell:
  no pipe, condition, variable or wildcard, each argument handed to the program as given. Code written out as an argument (`python -c`, `node -e`, `deno eval`) runs as a script's file does: what it names is not read as a path, and it is refused where it names what was fetched. It is known by the option alone, with none but a few plain ones before it
  (`python -u -c`, `perl -i -pe`); written otherwise, awk's and sed's program among it, it is read as a path where it looks like one, and a script under `.temp/`, named by its path, is the way.
- **Input:** `program` (required; a name found on the PATH, or a path); `args` (a list, each one word); `out` (a file the
  agent may write, such as `.temp/found.txt`); `directory` (the folder of the agent's own tree the program starts in, such as `tools/web`,
  which relative paths in `program` and `args` are read from, never `out`; the working directory where it is left out).
- **Answers:** `exit <code>` and what the program printed, a page at a time; with `out`, the code and the file it was
  written to. A program that exits other than 0 fails the call.
- **Touches:** what the program does, inside the isolation, environment and masking the builds of agents' work have, all
  it started ended with it; the tree is read-only to it where the agent only reads and has no tree of its own, or writes named paths of it
  alone. A program that builds or runs tests takes one of the machine's process slots; a side-task's holds the main
  tree's lock from its start to its end. **The `web` capability and the `Web(...)` rules do not hold what a program does:**
  it has the network those builds have.
- **What it writes is said beforehand,** in the tool's own description: the tree, or `.temp/` of it alone, and that temporary
  files go there or where the program's language puts them by itself. On Windows a program that takes a refused write for a
  name already taken - Python's `tempfile`, given another folder of the tree - tries the next name without end.
- **One that does not end** is ended by what bounds its step alone: [`wait_call`](#wait_call) says how long it runs, when it last wrote a line
  and the processor's time it used, and ends it where it is asked. The answer of a program that did not end by itself - ended as the agent
  asked, stopped for its silence where `stallSeconds` bounds that, or ended by something outside - says which, how long it ran and the
  processor's time it used.
- **Refuses:**
  - a shell, by its name and by the file a link leads to; a script a shell runs that lies where an agent's work can write
    (`gradlew`), naming `run_runner`; on Windows every `.cmd` and `.bat`, wherever it lies, for `cmd.exe` reads their
    words by its own grammar - but one npm or pnpm wrote for a program of a package (`node_modules/.bin/eslint`, `pnpm`) and `npm` itself:
    the script it names is started with Node.js, as the link of that name is elsewhere, and the batch file is not, nor is one
    another program would start (`uv run`, `cmake -E env`) let by - on Linux and macOS an installed script a shell runs (pyenv's `python`, `mvn`) is run, for
    its words reach it one by one;
  - a program that only starts another or hands its words to a shell (`env`, `xargs`, `sudo`, `busybox`, `docker`,
    `watch`, `ssh`, `arch`): the call names that program itself;
  - a verb or an option that may start a program its words do not tell (`npm run` and every verb of npm, pnpm and yarn but
    those that keep packages or start a package's program, `go generate`, `sort --compress-program`, `gcc -fplugin`,
    `find -exec`);
  - a word that is itself a command, or names a program a build tool starts: an event or a tool's path given `dotnet` or
    `msbuild` by `-p` (`-p:PostBuildEvent=...`), a value of `make`'s that holds a letter a shell reads, a quote and a
    backslash among them, or names a program refused here (`CC=clang` and `CFLAGS=-O2 -g` are given), the same after
    `cmake --build . --`, a launcher of `cmake`'s with words of its own or a launcher or checker that is such a program, `ninja -t msvc`, npm's `--script-shell`, `--git` and `--browser`, a linker given `cargo` or `go`.
    What the project's own files say is the project's. A program that a verb or an option does tell is judged as the one the call names is: `uv run pytest` and
    `cmake -E env python x.py` run, `uv run git` does not. On Windows `npx`, `poetry run`, `pipenv run` and `conda run` are
    refused, for cmd.exe reads their words;
  - on Windows, a program on a share, a device, a file's stream or relative to a drive's own directory;
  - a file under `.downloads`, which holds what was fetched from the web, as the program, and in any word of one that would
    run, build, load, install or copy it. It is data for a program that only reads (`cat`, `grep`, `jq`, `sort` without
    `-o`; `sed` and `awk` under isolation), and for a script or a program of the agent's own, named by its path, as its
    arguments. No program lists or unpacks an archive fetched:
    `web_download` does it itself, with `unpack: true`;
  - where the machine has no isolation, a program the agent's tree does not hold and this tool does not know to do its own
    work; a language's program, a compiler, a build, test or package tool, a linter, a formatter, `rg`, `find`, `tar`,
    `cat` and `jq` are known. A runner of `config.json` starts any other;
    there a package manager installs only where no script of a package runs, whether it comes from a registry, a git
    repository, a directory, a tarball or a workspace: `npm` from npm 11 on, told by its own `package.json` beside
    the file started, by its environment; and `composer` from 2.2.0 on, told by its own file, given `--no-scripts --no-plugins`, so it runs no script
    of the project's and loads no plugin. The answer says so. Either installs in the folder `directory` names;
    an option of theirs that names one (`--prefix`, `-C`, `--working-dir`, `-d`) is refused with isolation too, for `npm` on Windows then installs there the folder it was started in.
    An `npm` started in a folder with no `package.json` works in the nearest above that has one, and is refused, with isolation too, but for a verb that only asks, as `npm view`: make a `package.json` there first. One in a folder that a pattern of the `workspaces` of a
    `package.json` above the tree reaches, and none of the tree's own does, is given `--no-workspaces`, which the answer says; a `composer.json` whose `vendor-dir`, `bin-dir` or other directory lies outside the tree is refused, and
    `composer` reads that file whatever `COMPOSER` names. `npm` keeps its cache and its logs where your own settings put them, or, where an `.npmrc` of the tree names either, where it does by itself, and what it packs where it works; `-w`, `--workspaces` and an `.npmrc` that
    names a `workspace` or another file of settings are refused: install in the workspace's own folder, named in `directory`. An older one, one whose version cannot be read there (a
    version manager's), npm's `-g`, an option not known to leave the scripts off, and every other package manager - `pnpm`,
    `yarn`, `bun`, `pip`, `uv`, `poetry`, `pipenv`, `pdm`, `hatch`, `conda`, `pixi`, `gem`, `bundle` - are refused by name, but
    for their verbs that only read - `pnpm`'s and `yarn`'s too, for either may first run another version of itself the project names, as an `npm`
    whose version cannot be read may. What is installed already runs: `python`, `pytest`, `bundle exec`, and `uv run`, which
    runs what is installed and installs nothing. `bun <script>`, `bun test`, `deno run` and `deno test` fetch nothing a
    script imports there: the tool gives `bun` `--no-install` and `deno` `--cached-only`, what is there runs, the runtime
    says what is missing, and the answer names the word given. One started by a script's first line or by another
    program, which is given no word, is refused, as are `deno`'s verbs that may run code they fetch (`bundle`,
    `approve-scripts`), what sets packages up or reads imports (`deno install`, `check`) where a
    `deno.json` above the start or the file named holds `allowScripts`, and a `--config` that names another file. A word
    of `bun`'s that is no file is a script of `package.json`, and is refused with isolation too: `bun ./a.ts`;
  - there too, what fetches a package or an address and runs it (`npx`, `npm exec`, `pnpm dlx`, `uvx`, `pipx run`,
    `uv run --with`, `go run x@version`, `dnx`, `deno run` of an address, a goal of `mvn` by its coordinates): name the program
    itself, `node_modules/.bin/<program>`, once it is installed; what installs for the whole machine (`cargo install`,
    `go install`, `dotnet tool install -g`, `uv tool install`); what writes settings of the user's (`go env -w`, `dotnet nuget add source`,
    `dotnet dev-certs`, `flutter config`); and a package manager's own script given to `node`, `php` or
    `python`. `cargo foo` and `dotnet foo` are judged as `cargo-foo` and `dotnet-foo`. **A build runs as ever, and the build
    code of what the project depends on - a `build.rs`, a NuGet package's targets, a plugin of `mvn` or `gradle` - runs with
    it**, held by no isolation, as in the project's own legs;
  - `git` and `dssharness`, naming the tools that do their work;
  - an argument that is a path, or holds one after its first `=`, a one-letter option, an `@` or a `file:`, leading where the agent
    may not read - a whole `http` or `https` address is no path; a path inside code or a list is not told;
  - an `out` that is a directory, a place the agent may not write, or a file git tracks. One git does not track is
    written over;
  - any program, where the machine has no isolation and `agentPolicy.isolation` is `required`, or the agent only reads and has
    no tree of its own, which is not given the tool there. One that writes named paths alone of a worktree of its own runs its
    programs under `preferred`, and the answer names what one changed outside those paths, each file put back as it was - one
    another program holds as soon as it lets go, named until then; what the program made there stays, no fold takes it, and `delete_file` and
    `delete_directory` take it back. Only that worktree is looked at, and what git ignores in it is not: with no isolation nothing holds a
    program from writing elsewhere on the machine, as nothing holds a build.
- No list of names is complete: a shell copied under another name, or one a program starts by itself, is not told, and
  what holds it is the isolation. The program is found once, and that file is started; the directories of the PATH that
  an agent's work can write are passed over, and the program is given the PATH without them.

### `run_programs`

- **Names:** `run_programs`; Claude Code: `mcp__dssharness__run_programs`. **Capability:** run. **Alone in its turn.** The
  run's: offered where `run_program` is.
- **For:** running a list of programs in turn, each as `run_program` runs one.
- **Input:** `programs` (required; at least one, each with the members `run_program` takes).
- **Answers:** how each came out - its exit code, or why it was refused - and which were not run, for the first that exits
  other than 0 or is refused stops the list; then what each that ran printed, under its number, a page at a time.
- **Touches** and **refuses** what `run_program` does, each program judged as its turn comes.

### `wait_call`

- **Names:** `wait_call`; Claude Code: `mcp__dssharness__wait_call`. **Capability:** run; offered whatever the
  capabilities. The run's: offered beside a leg tool, `run_program` or `run_programs`.
- **For:** the answer of a call that was answered that its program still runs.
- **Input:** `id` (required: the call's id, as its answer gave it), `end` (optional: `true` ends the program now).
- **Answers:** what that call answers, as its program ends, in the call's own records and under its own number; or, after four
  minutes, how far the program is, to be asked again: for `run_program` and `run_programs` when it last wrote a line, and how
  much of the processor it and all it started used since the agent was told last, so one that waits for something is told from
  one that works. With `end`, what the program wrote until it was ended; any other call is said to have been ended.
- **Touches:** nothing.
- **Refuses:** nothing. An id no such call has is answered with those that go on.
- The agent's work over - its answer given, a handoff, a stop -, a program that goes on still is stopped.

### `search_issues`

- **Names:** `search_issues`; Claude Code: `mcp__dssharness__search_issues`. **Capability:** read. The run's: offered to
  a reason step whose `onPreExisting` names a triage, and to a triage, whatever the step's capabilities: it reads the
  run's state, never a file.
- **For:** looking up the issues that were there before the run which the run holds now, in place of being told every
  one in the prompt - for a triage, only those taken before its own, which are all its answer may name.
- **Input:** `text` (optional: what an issue's line holds, its marks among it - a word of its title, a path where it
  is, its id, a mark - case folded; every issue the step may look up where it is left out).
- **Answers:** a line an issue, as `{run.preExisting}` words it - `<id>: <what became of it> - <title> (<where>)`, in the
  order the run took them, a duplicate left out for its issue is there under its own - then each still being triaged,
  with its triage's id. One is said fixed, with the commit and the agent, from the moment the main tree holds its fix,
  and closed when that fix's last steps end while they still run. A triage's line ends `[may join]` where its issue may join that one - being triaged, being
  fixed or fixed - and `[fixed before yours was met]` where that one's fix was done before its issue was met: that fix
  did not hold, and the course is fix, never duplicate - or `[worked around before yours was met]` where what was built
  is a workaround a person chose: that one is still open, and the course is duplicate. An answer longer than a page is given a page at a time:
  `read_result` with the call's id gives the rest.
- **Touches:** nothing: the run's state as the engine holds it when it takes the call, read between its other changes.
- **Of a step that files issues:** after the run's own, each issue the repository keeps for later, and each this run's
  agents filed that no fold took yet, as `<id>: kept for later, <open, waiting, there before or closed> - <title>
  (<where>)`; with `text`, each that holds it anywhere, not in its line alone.
- **How:** the engine's one reader of the issues taken before a triage's own answers it - the same that refuses a
  triage's answer naming an issue it may not - so the step is never offered an id its answer would be refused for.

### `list_slices`

- **Names:** `list_slices`; Claude Code: `mcp__dssharness__list_slices`. **Capability:** read. The run's: offered to a
  reason step that stands in a work item.
- **For:** learning what the agents beside it are building where its work meets theirs - before it changes a file it does
  not own or a declaration others use, or where something it builds on is not as its task says.
- **Input:** none.
- **Answers:** each other work item at work or paused, in the order the run made them, never its own, one planned and not
  begun, or one that ended: `<name> (<at work or paused>): <what it is to deliver>`, then each of its steps that runs or
  waits, with for how long or for what, and the first line of what its agent said last there -
  `the run last recorded` before the run's own words of a step no agent talks in -, with how many lines more
  `harness_read`'s `read-orchestrator-state` gives; the paths its plan lets it write; and each file it changed so far,
  folded or not, `added`, `changed` or `removed`. What of its changes could not be told is said, with why. `no other slice
  is at work` where none is. An answer longer than a page is given a page at a time: `read_result` with the call's id
  gives the rest.
- **Touches:** nothing: the run's records and a weighing of each item's worktree, as a dry fold weighs it.
- **Refuses:** a run whose records do not read, or that is gone, as a failed call that says why.

### `note_slice`

- **Names:** `note_slice`; Claude Code: `mcp__dssharness__note_slice`. **Capability:** write. The run's: offered to a
  reason step that writes its work item's code, never to a reviewer.
- **For:** telling the agent at work on another work item something that affects what it is doing: a place it uses or owns that was renamed, moved,
  changed or removed, a fault found in its code, something needed of it. Not for progress, thanks or questions of taste.
- **Input:** `slice`, the work item as `list_slices` names it; `kind`, one of `renamed`, `moved`, `changed`, `removed`, `fault`,
  `needs`; `path`, the file, and `name`, the declaration in it, as the other work item knows them; `note`, one or two sentences.
- **Answers:** the note's id and when it is given; that the same note was sent before, and nothing again; or, where the
  codebase graph could not tell whether the other work item uses the place, that too, which the note says as well.
- **Touches:** the run's `notes.jsonl`. The engine gives the note between the other agent's turns, or as its next step that writes begins.
- **Refuses:** as a failed call, nothing sent: a blank `note` or `name`; its own work item, one that is not there, not begun or over; a file that is in neither
  worktree, but one the other work item's paths name, which it has yet to make; a declaration the file does not hold as the other has it; a place the other neither owns nor changed, and does not use.

### `file_issue`

- **Names:** `file_issue`; Claude Code: `mcp__dssharness__file_issue`. **Capability:** write. The run's: offered to a
  reason step that says `filesIssues`, or goes on with one that does, where the repository keeps an anchor registry its
  files cite (`anchors.citationRoots`).
- **For:** filing something the step's work puts off, or finds and leaves, among the issues the repository keeps for
  later. Every field is named for what it means; nothing the agent gives or reads says how the repository keeps it.
- **Input:** `title` (one short sentence in any script, which the issue's id is made of), `problem`, `remaining` (what is left to do),
  `priority` (`P0` to `P5`), `in_the_way` and `lifted_by` (optional, both or neither: what is in the way of doing it
  now, and what would lift it), `was_there_before` (optional: it was there before this run's work), `places` and
  `relates_to` (optional lists: where it is, and the ids of the issues it has to do with).
- **Answers:** `filed <id> (<open, waiting or there before>): ...`, with the open issues that name the same place, for
  the agent to tell whether one is the same; and, for one that counts against the run's check, that it does.
- **Refuses:** an issue whose id is there already, naming it; one the agent filed already; one another agent of the run
  filed first, naming that agent - what the call gave is kept beside the caller's own work and is filed with it where
  that agent's is not in by then, so none is lost; a title of too few words; a field that says nothing; `in_the_way`
  without `lifted_by`, or the other way round; an id no issue has; an id or a path cut in two; a call holding a secret
  of the run. Every problem of a call is said at once. The same call again files nothing twice, and says so.
- **Touches:** the agent's own records, never the worktree: it goes into the registries as the agent's work is folded.

### `amend_issue`

- **Names:** `amend_issue`; Claude Code: `mcp__dssharness__amend_issue`. **Capability:** write. The run's: offered where
  `file_issue` is.
- **For:** saying more of an issue: one the agent filed that no fold took yet is said anew in the fields given; to any
  other they are added, and nothing it says is taken away.
- **Input:** `id`, and what changes of `file_issue`'s fields but the title: `problem`, `remaining`, `priority`, `in_the_way`
  with `lifted_by`, `was_there_before`, `places`, `relates_to`; and `open_again` (optional: why an issue that is closed is
  open again).
- **Answers:** `changed <id> (<what it is now>): ...`, or `opened again <id> (<what it is now>): ...`. A close of the
  agent's own that no fold took is taken back whole; one that is in is opened again with the reason added.
- **Refuses:** an id no issue has; one that is closed, with no `open_again`, and `open_again` for one that is open; one another agent of the run filed or changed whose work is not
  folded yet, naming it; and what `file_issue` refuses of a field.
- **Touches:** what `file_issue` does.

### `close_issue`

- **Names:** `close_issue`; Claude Code: `mcp__dssharness__close_issue`. **Capability:** write. The run's: offered where
  `file_issue` is.
- **For:** closing an issue the step's work finishes.
- **Input:** `id`, `done` (what was done), `shown_by` (what shows it: a test, a measurement, by name).
- **Answers:** `closed <id> (closed): ...`: it counts once the agent's work passes the run's checks and is folded, and
  the issue stays open where it is not.
- **Refuses:** what `amend_issue` refuses, and a `done` or a `shown_by` that says nothing.
- **Touches:** what `file_issue` does.

### `keep_standing`

- **Names:** `keep_standing`; Claude Code: `mcp__dssharness__keep_standing`. **Capability:** read; offered to every reason
  step and side-task, whatever its capabilities.
- **For:** saying where the work stands, for the conversation that takes this one's place where it fills its model's
  context: that one is told what the agent wrote and called, and no result of a call but the last iterations'. Called as a
  unit of a long task is finished, beside the next call; a task done in a few calls needs none.
- **Input:** `done`, `left` and `next`, and `decided` (optional), each in the agent's own words. The whole each time: it
  replaces what was kept before.
- **Answers:** `kept; it stands until you keep it anew`.
- **Touches:** nothing: the call in the step's stream is the record, and the compaction of the conversation gives the last
  one after the task. An attempt after one that ended with no handoff is told it in the engine's account of that one, and
  a launch the run begins anew - a retry, a move to another client or provider - in its first message. It is the agent's claim, and the harness reads nothing of it as a fact.
- **Refuses:** as a failed call, what was kept before standing: a field that is blank.

## Claude Code's own tools

A Claude Code launch is given none of Claude Code's own file or shell tools: every file goes through the tools above.
A side-task's launch alone keeps Claude Code's own `WebFetch` and `WebSearch`, each call decided by the same web rules.
Never offered to any launch: `Agent`, `Task`, `Skill`, `AskUserQuestion`, `EnterPlanMode` and `ExitPlanMode`.

## How tools are decided

- **Globs.** Every tool's glob - `find_files`' `pattern`, `search_files`' and `git_history`'s `glob` - is read alike
  (`AgentGlob`). A glob takes '*' and '?' within a name, '**' for any directories, '{a,b}', '[a-z]' and '[!x]', and '!'
  first for all but what the rest matches; one with no '/' matches at any depth, and a name that holds brackets or
  braces matches itself. `!vendor/**` takes every file but those beneath `vendor`, one whose own name begins with '!'
  among them. A choice's alternatives may hold
  separators, wildcards and choices; one that leaves the first name empty or `.`, a '/' after it, names
  the root's own (`{.,src}/*.cs`), one that leaves the last name empty takes all beneath the directory before it
  (`src/{,a.c}` takes `src/` whole), and one that leaves any other name so, or makes one `..`, is refused; `{}` is its two
  characters; `[^x]` is `[!x]`. Each class, and each choice in no other, is met by its own
  letters too: `app/[id]/*.{ts,tsx}` finds `app/[id]/page.tsx`. One whose brace or bracket nothing closes is refused,
  naming the form, and one that takes no file is answered so, never as files in which no line matches. The patterns of
  `config.json`, a workflow, a plan and a rule are read by the same grammar (`GlobPattern`), but for a '!' first, which
  those refuse: each is one of a list.
- **Refusals every tool shares.** A tool the step was not given is refused, naming the tools it has; a retired tool,
  saying what does its work now. An input its
  schema does not hold is refused, saying how the tool is called.
- **Paths.** A path is refused where it is empty, holds a NUL or starts with `~`; on Windows also a share, a device's
  name, a drive's own directory or an alternate data stream. A path is held to the agent's roots, its links followed. No
  tool reads or writes a credential slot; none writes the harness's own state, which only its verbs write (an agent's
  own place inside it excepted).
- **Records.** Every call and its end are in the step's stored stream (`stream.jsonl`), every refusal in
  `denials.jsonl`, every request of the web in `web.jsonl` - in the step's own directory, under the run's
  `.orchestrators/` place for a step and under `.side-tasks/` for a side-task.
- **Call numbers.** Where a step answers a schema, the answer of `view_file`, `find_files`, `search_files`, the graph's
  reads, `git_history`, `list_tests`, `build_leg`, `measure` and `run_runner` says the call's number first: `call 7` on a
  line of its own, or `"call":7` inside a JSON answer. A later page says its first page's. The numbers go on over every step
  and attempt of one agent's work; a record cites a call by its number alone, and `read_result` takes it for the id. The
  agent's `calls.jsonl` keeps what each asked and found: a build's or a runner's legs by verdict, how many units and tests
  a listing holds. A step that goes on with the agent's work, and the next attempt of one that was cut off, is told such
  calls on a line each, and reads the answer of each by its number; one is told as current only where nothing wrote in
  the agent's tree after it, whatever step or runner wrote.
- **Pages.** An answer longer than a page is kept whole in the step's `tool-results/` folder; the agent gets its first
  page and reads the rest with `read_result`. Nothing is cut. One that could not be kept fails its call, saying why and,
  where the tool ran, that it did and whether it did what it was asked, or was cut before its end.
- **Side-tasks.** A side-task works on the main tree. Each of its calls that writes or runs holds the main tree's write
  lock while it runs, so a run's folds and commits never interleave with it.
