# Agent tools

An agent in a flow, and an agent of a side-task, works through the tools on this page. Each is the harness's own: the
harness decides every call before it runs, runs it itself, and records it. `dssharness help agent-clients` prints the
same list from the same registry (`AgentTools.Registry` in `src/DssHarness.Core/Agents/Runtime/AgentTools.cs`), and a test
holds this page to it: every tool, in the registry's order, its names, its capability, whether it is alone in its turn,
and every member of its input.

## How to read this page

- **Names.** The API clients (`claude-api`, `glm`) give the agent a tool by its plain name, such as `view_file`. The
  `claude-code` client gets the same tool from the engine's own MCP server, named `dssharness`, and Claude Code calls it
  `mcp__dssharness__<name>`, such as `mcp__dssharness__view_file`. It is the same tool, run by the same code.
- **Capability.** An agent definition says what the agent may do: `read`, `write`, `run`, `web`. A definition that
  names none gets all four. `run` gives the leg tools: no tool runs a command. A tool is offered only where its
  capability is given - `graph` excepted, offered wherever the run gives it, its operations chosen by the capabilities
  already. The run's reporter and its report analyst get `read` alone, held to the run's records: never `git_history`
  or `harness_read`, which read past them.
- **The run's tools.** `graph` and the leg tools - `measure`, `build_leg` and `run_runner` - are the run's: offered
  only where the run gives them - a step whose graph is `tools`; a repository that declares legs, and for `run_runner`
  runners - and never by a capability alone. A reason step and a side-task are given the leg tools alike.
- **Alone in its turn.** Calls that read run side by side. A tool that writes or runs waits for the calls before it,
  and the calls after it wait for it. Answers come back in the order the calls were made.

## The tools

### `view_file`

- **Names:** `view_file`; Claude Code: `mcp__dssharness__view_file`. **Capability:** read.
- **For:** reading a file's lines, or listing a directory.
- **Input:** `path` (required); `page`, or `start_line` and `end_line` (from 1, inclusive).
- **Answers:** the lines, each as `<line>\t<text>`, a page at a time; a file of more than one page begins each page with
  `page k of n`; a line wider than a page comes in pieces marked `…`. A directory's entries, whole.
- **Touches:** reads one file or directory inside the agent's read roots; writes nothing.
- **Refuses:** a path outside the roots; a pipe, or anything else a read would wait on; a place a `Read(...)`
  restriction refuses.
- Viewing a file is what lets the agent edit it. In a step whose graph was built, a range is headed by the declarations
  it meets, and where the step's reads are narrowed a whole read of a long parsed file is answered with its outline.

### `find_files`

- **Names:** `find_files`; Claude Code: `mcp__dssharness__find_files`. **Capability:** read.
- **For:** listing the files under a directory whose paths match a pattern in gitignore's grammar (`*.cs`,
  `src/**/*.ts`).
- **Input:** `pattern` (required); `path` (the working directory where it is left out).
- **Answers:** every matching path, a page at a time. In a git work tree, what git lists, its ignore rules applied.
- **Touches:** reads the names under the directory; writes nothing.
- **Refuses:** a directory outside the roots. A credential slot below it is left out and counted, never read.

### `search_files`

- **Names:** `search_files`; Claude Code: `mcp__dssharness__search_files`. **Capability:** read.
- **For:** searching the text of files for a .NET regular expression, a line at a time.
- **Input:** `pattern` (required); `path`; `glob`; `case_insensitive`; `context` (lines given around each hit).
- **Answers:** each matching line as `path:line: text`, context as `path-line- text`, every hit, a page at a time.
  Binary files and files that are no text are passed over; a file that could not be read is counted with why.
- **Touches:** reads every file under the directory, each decided as its own read; writes nothing.
- **Refuses:** a pattern that needs backtracking (a backreference, a lookaround, an atomic group), naming what it
  holds, for the match takes time linear in each line; `max_results`, which is retired (every hit is given).

### `read_result`

- **Names:** `read_result`; Claude Code: `mcp__dssharness__read_result`. **Capability:** read.
- **For:** reading the rest of an answer that was longer than a page.
- **Input:** `id` (required: a call's id, a compacted message's id, or the continuation record's id); `page`.
- **Answers:** one page of whole lines; a line wider than a page comes in pieces marked `…`.
- **Touches:** reads the step's own `tool-results/` and stored stream; writes its page index in the step's directory.
- **Refuses:** an id nothing is kept for; a page past the last, with the range.

### `git_history`

- **Names:** `git_history`; Claude Code: `mcp__dssharness__git_history`. **Capability:** read; never offered to a step
  whose reads are held to one root - the run's reporter and its report analyst - for a commit's message is no path.
- **For:** reading the history of the git repository the working directory is in, through the harness's own git: never
  a shell, never an option the agent writes. A step that reads the main tree from a tree of its own reads its history as
  that tree holds it: the main tree's `HEAD` as the step started, never a commit the main tree moved on to since.
- **Input:** `op` (required), one of:
  - `log`: `from`, `to` (HEAD where it is left out), `paths`, `format` (`subject` or `full`);
  - `diff`: `from` (required), `to` (the tree's tracked files as they stand where it is left out), `paths`, `names_only`;
  - `show`: `commit` (required), `paths`;
  - `file`: `commit` and `path` (both required), `start_line`, `end_line`;
  - `grep`: `commit` and `pattern` (both required), `glob`, `case_insensitive`, `context`;
  - `blame`: `path` (required), `commit` (HEAD where it is left out), `start_line`, `end_line`;
  - `status`: nothing more.
- **Answers:** `log` - each commit's short hash, date, author and subject, or its whole message; `diff` - the unified
  diff, or each changed path and how (`A`, `D`, `M`, `T`); `show` - a commit's message and its change against its first
  parent; `file` - a file's lines as a commit holds them, each as `<line>\t<text>`; `grep` - each hit as `search_files`
  gives it; `blame` - each line with the commit that last changed it, then each of those commits' subject; `status` -
  the tree's staged, changed and untracked paths. Every path an answer gives is from the repository's root. Every answer
  is given a page at a time.
- **Touches:** reads the repository's objects, and for `diff` without `to` and `status` the work tree; every file an
  answer would show is decided as its own read, and one the agent may not read is left out and counted, never shown;
  writes nothing. No program the configuration names is run: no filter, to clean or smudge a file, whatever the tree's
  attributes ask of it - so `status` and `diff` without `to` compare a file one would convert as its bytes stand - no
  external diff, no text conversion, and no hook.
- **Refuses:** an operation's member it does not take, or a required one left out, naming what it takes; a commit named
  otherwise than by a hash, a branch, a tag or `HEAD`, each with `~N` or `^N` steps to an ancestor - a search of the
  messages (`:/text`, `^{/text}`), a reflog's entry (`@{...}`), a range, a path in a tree, a word that begins with `-` -
  saying why before git is asked, or one that names no commit; a path outside the repository; a pattern that needs
  backtracking, as `search_files` refuses it.

### `harness_read`

- **Names:** `harness_read`; Claude Code: `mcp__dssharness__harness_read`. **Capability:** read; never offered to a step
  whose reads are held to one root - the run's reporter and its report analyst - for a verb reads past it.
- **For:** running one of this tool's own verbs that read local state alone, and reading what it answers.
- **Input:** `verb` (required), one of the verbs below; every other member is one of the verb's options, named without
  its dashes in snake_case, or its argument:
  - `queue`: nothing more;
  - `read-orchestrator-report`: `orchestrator` (required), `steps` (a list of step instance ids), `by`, `top`;
  - `read-anchor`: `ids` (required), `pending`, `done`;
  - `read-anchors`: `pending`, `done`, `band`, `open`, `closed`, `lint`;
  - `check-anchor-balance`: `base`, a commit's name - a hash, a branch, a tag or HEAD, each with ~N or ^N to step to
    an ancestor - and refused, before anything starts, where it asks more of git's revision grammar: a search of the
    commits' messages, which git matches in time no bound holds, a reflog's entry, a range or a path, as git_history
    refuses a commit's name, by the one check of every name a tool hands git;
  - `check-anchor-arms`: `legs`;
  - `check-anchor-citations`: `current_commit`, `current_tree`;
  - `validate-workflow`: `workflow`;
  - `check-root-litter`: nothing more;
  - `list-worktree`: nothing more;
  - `list-orchestrator`: `orchestrator`, `steps` (a flag), `questions`;
  - `list-side-tasks`: nothing more;
  - `verify-git`: nothing more;
  - `help`: `topic`.
- **Answers:** what the verb answers: its JSON document, the one its `--json` gives on every exit, or what it writes on
  its standard output; these answer in text, on both their streams: `check-root-litter`, `verify-git`, `help`. A page at
  a time. A verb that exits other than 0 is a failed call, its exit said before its document.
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
  - `check-ci-legs`: it reaches GitHub with the person's own credential, and a run's ci-read and ci-wait steps read CI;
  - `run-side-task`: a side-task is a person's own conversation in the person's terminal, with no limit of a run's, and
    no agent starts one;
  - every other verb the tool has: it reads a credential slot or writes this tool's own state or install, which a
    person runs.

  An option that is not given, saying why:
  - `--markdown` of `read-orchestrator-report`: it is a person's form of the report, and the verb answers in its JSON
    document;
  - `--current-pr` of `check-anchor-citations`: it reaches GitHub with the person's own credential;
  - `--hosts` of `list-worktree`: it asks each declared host over ssh, with the person's own access.

  A member the verb does not take, or a required one left out, naming what it takes; a text that begins with `-` or
  `@`, which the verb would read as an option or as a file of words to read; a command line holding a secret.

### `create_file`

- **Names:** `create_file`; Claude Code: `mcp__dssharness__create_file`. **Capability:** write. **Alone in its turn.**
- **For:** writing a new file, in UTF-8 with no byte order mark, the directories on the way made.
- **Input:** `path`, `content` (both required); `overwrite`.
- **Answers:** what was written.
- **Touches:** writes one file inside the writable roots; a step with `writes` writes only the paths those name.
- **How:** written relative to its directory, held from the writable root it was decided in, so a link put in the way
  between the check and the write reaches nothing. The codebase graph is synced after it. A side-task's call holds the
  main tree's write lock.
- **Refuses:** a file that is there, unless `overwrite` is true; a path outside the writable roots or through a link; a
  place a `Write(...)` restriction refuses; git's own files; Claude Code's protected paths (where
  `agentPolicy.protectedPaths` is on).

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
- **Input:** `op` (required) and the operation's members: `query`, `kind`, `path`, `symbol`, `symbols`, `relation`,
  `depth`, `full`, `data`, `hash`, `text`, `reason`, `page`. Operations: `find`, `node`, `related`, `outline`,
  `around`, `impact`, `body`, `sites`; `edit` where the agent writes; `wholeFile` where the step's reads are narrowed;
  `pack`, `changes` and `map` where the step has them.
- **Answers:** nodes as handle, kind, signature and `path:start-end #hash`, a page at a time.
- **Touches:** reads the step's view of the graph and the files it parsed; `edit` replaces one node's lines where its
  hash is unchanged.
- **How:** reads run with other reads; `edit` and `wholeFile` stand alone in their turns by their operation, and an
  `edit` holds a side-task's lock and is synced after. Each call, escape and outlined read is a line of the step's
  `graph.jsonl`.
- **Refuses:** an operation the step was not given; an edit whose hash moved; a path the policy refuses.

### `measure`

- **Names:** `measure`; Claude Code: `mcp__dssharness__measure`. **Capability:** run. **Alone in its turn.** The run's:
  offered where the repository declares legs.
- **For:** building and testing the agent's work on one leg the configuration declares, through the same test service
  the engine's own test steps use.
- **Input:** `leg`, `variant` (the build configuration the leg declares), `filter` (the tests, as the leg's runner takes
  a filter; empty for all), `cell` (what is measured, as the agent's record names it). All required.
- **Answers:** JSON: `leg`, `variant`, `filter`, `cell`, `result` (`passed`, `failed` or `unmeasured`), and where they
  apply `verdict`, `detail`, `reason`, `red`, `unpassed`, `runDirectory`, `records`. A failed leg's `red` is the entry a
  leg step hands of it: the phase that did not pass, the digest of what it printed with the lines the digest does not
  hold, and its log where the agent may read it. A leg that neither passed nor failed - refused, skipped, stopped, a
  filter that matched no test, no verdict reached - holds the same entry as `unpassed`. The call's id is what a closure
  record's `measuredBy` cites.
- **Touches:** the agent's tree, as a build and a test run do; its records in `measures/<call id>/` of the step's
  directory, `measure.json` holding the answer.
- **How:** run as every leg step's legs are: admitted onto the machine's slots at the run's priority (a side-task's at
  the least, for it belongs to no run), under the isolation of the executions agents' work runs in, its ledger kept. An
  agent that only reads and has no tree of its own measures in a local copy of the main tree; a side-task's agent works
  over the main tree itself, and its call's legs hold the main tree's write lock in the leg run's order: each leg that
  works in the main tree once it is admitted, for its work, and the reading a copy is made of before any leg waits -
  never while a leg waits for its slot, so the run's folds are not held back by its wait.
- **Answers unmeasured, with why:** a leg not declared; a variant the leg does not build; a leg refused, skipped or
  stopped; a filter that matched no test; a machine with no isolation where `agentPolicy.isolation` is `required`.
- **Refuses:** a call holding a secret of the run.

### `build_leg`

- **Names:** `build_leg`; Claude Code: `mcp__dssharness__build_leg`. **Capability:** run. **Alone in its turn.** The
  run's: offered where the repository declares legs.
- **For:** building legs the configuration declares, through the same build service the engine's own build steps use,
  testing nothing: a proof that what is written builds.
- **Input:** `legs` (required: at least one leg or leg set); `keep_going` (each leg's build goes on past its first
  failing units, so every one is named).
- **Answers:** JSON: `legs` and `keepGoing` said back, then what a build step answers - `passed`, `exitCode`, each leg's
  verdict, `red` (each failed leg's entry, as `measure` gives it, with the units that failed to build), `runDirectory`
  - with `summary` (the run's own line), `isolation` and `records`; or `passed` false and `refused` with why nothing ran.
- **Touches:** the agent's tree, as a build does; its records in `builds/<call id>/` of the step's directory,
  `call.json` holding the answer.
- **How:** as `measure`.
- **Refuses:** a leg not declared; a machine with no isolation where `agentPolicy.isolation` is `required`; a call
  holding a secret of the run.

### `run_runner`

- **Names:** `run_runner`; Claude Code: `mcp__dssharness__run_runner`. **Capability:** run. **Alone in its turn.** The
  run's: offered where the repository declares runners (`predefinedRunners`) - every runner it declares, each one named
  in its schema; no key narrows which, so a runner declared is one an agent may run, reaching what it reaches (below).
- **For:** running a runner the configuration declares on its legs, through the same runner service the engine's own run
  steps use: the runner's own phases or action steps, never a command the agent writes.
- **Input:** `runner` (required); `legs` (among the runner's own where its declaration names them; the runner's own
  where it is left out); `inputs` (a list of `name` and `value`, one for each of the runner's action inputs given; the
  rest take what the runner's `.env` supplies, else their defaults). An agent's value never stands in for one the
  runner's `.env` or its secrets supply; never stands where a shell reads it as commands, an interpreter runs it as
  code or it chooses what runs - spliced by a step's line into the script it hands a shell (`sh -c`'s and the words
  after it, which the script may run, `cmd /c`'s, `pwsh -Command`'s, the command line `ssh` hands the remote shell:
  each script the reader of heavy commands reads; `fish -c`'s and `csh -c`'s, whose grammar it does not read), or into
  the code it hands an interpreter on its command line (`python -c`'s, `node -e`'s, `perl -e`'s, `ruby -e`'s,
  `php -r`'s, `Rscript -e`'s, `deno eval`'s, `bun -e`'s), or standing where the line names what runs: the program a
  command runs, a shell's script file (`bash x.sh`, `setsid bash x.sh`, `fish x.fish`), a variable's name and the value
  of each variable that chooses what runs - by the shell's own table and a cited table of them, in any case
  (`LD_LIBRARY_PATH`, `PYTHONPATH`, `NODE_OPTIONS`, `GOFLAGS`), one of a family a program reads as its own the table
  does not name (`NODE_FOO`) refused as unread - and the script, module, package or loaded file an interpreter or a
  package runner is given (`node x.js`, `python -m x`, `node -r x`, `deno run x`, `npx x`, `npm run x`), each package
  an install takes (`npm install x`, `pip install x`, `cargo install x`, `go install x`, `dotnet tool install x`), each
  file a test runner runs (`deno test x`, `node --test x`, `bun test x`) and where it takes the code it runs from
  (`php -c x`, `php -d x`, `node --env-file=x`, `deno --config x`, `python -W x`), each place the one table of
  interpreters and package runners holds, which `help runners` lists, and what a program a package runner runs by its
  name runs in turn (`npx env FOO=x node y`); or after a program another input's value names, which reads it by a
  grammar of its own; or named anywhere in a line that reader cannot read whole, an option of a wrapper's, a runner's
  or an interpreter's that it does not name, or a command it does not name of one whose commands it reads whole, among
  what leaves one unread - unless the input declares a `pattern`, the
  person's own word on what its value may be; and never begins with `-` - which the program it reaches would read as
  an option - unless the input's declared `pattern` takes it. Each is refused naming the input, and a line that
  splices it with its step; a person's own `run --input` is held to none of these. A refusal of an input with no
  value, or of a name no step reads, speaks of the call's `inputs`, never `--input`.
- **Answers:** JSON: `runner`, `legs` and `inputs` said back, then what a run step answers, as `build_leg` gives it; or
  `passed` false and `refused` with why nothing ran.
- **Reaches:** what a person's `run` of the runner reaches: the runner's own `.env` values and its secrets on the
  machine each leg runs on - handed to its steps as their lines name them, never in the answer - and the network, as
  the isolation leaves it: the isolation holds where the runner's work writes, not where it connects.
- **Touches:** the agent's tree, as a run does; a runner that writes the tree (`writesTree`, its own or a run check's, as
  the configuration the legs run with declares it - the one reading the runner service decides by) runs in the tree
  itself, and the codebase graph is synced by what it wrote as its last leg in the tree ends, however it ended, still
  inside what the legs hold of the tree - a side-task's call the main tree's write lock - so the sync reads the tree as
  the runner left it, never once a fold that waited for the lock has begun to write it. Its records in
  `runner-runs/<call id>/` of the step's directory,
  `call.json` holding the answer.
- **How:** as `measure`, a side-task's call's legs holding the main tree's write lock as every leg tool's do.
- **Refuses:** a runner not declared; a leg not declared, one outside the runner's own where its declaration names
  them, or one none of the runner's steps runs on; an input its action does not declare, or one given twice; a value
  for an input the runner's `.env` or secrets supply; a value beginning with `-` its input's pattern does not take; a
  runner that writes the tree where the agent writes no file, where its step's `writes` narrow what it writes (a
  runner's writes cannot be held to them), or where the agent has no tree of its own; a machine with no isolation where
  `agentPolicy.isolation` is `required`; a call holding a secret of the run.

## Claude Code's own tools

A Claude Code launch is given none of Claude Code's own file or shell tools: every file goes through the tools above.
A side-task's launch alone keeps Claude Code's own `WebFetch` and `WebSearch`, each call decided by the same web rules.
Never offered to any launch: `Agent`, `Task`, `Skill`, `AskUserQuestion`, `EnterPlanMode` and `ExitPlanMode`.

## Retired tools

An earlier release gave these tools, and this one gives none of them (`AgentTools.RetiredTools`). A conversation that
release began still declares them in its stored tools, and the model may call one: each call is refused with the
sentence below, recorded as every refusal is. A stream that release stored still reads, its calls of them told in a
continuation record's account.

### `run_command`

- **Was:** a program run with its arguments (`program`, `args`, `cwd`, `stdin`, `timeout_seconds`), under `run`.
- **Refused with:** run_command is retired: no agent runs a command; then each part of its work whose tool the step is
  given - build with build_leg, test with measure, run a runner config.json declares with run_runner, read history with
  git_history, read this tool's own state with harness_read - and where the step is given none of them, the tools it is
  given. A tool it is not given is never named, for a call of it would only be refused again.

## How tools are decided

- **Refusals every tool shares.** A tool the step was not given is refused, naming the tools it has; a retired tool,
  saying what does its work now. An input its
  schema does not hold is refused, saying how the tool is called.
- **Paths.** A path is refused where it is empty, holds a NUL or starts with `~`; on Windows also a share, a device's
  name, a drive's own directory or an alternate data stream. A path is held to the agent's roots, its links followed. No
  tool reads or writes a credential slot or the harness's own state.
- **Records.** Every call and its end are in the step's stored stream (`stream.jsonl`), every refusal in
  `denials.jsonl`, every request of the web in `web.jsonl` - in the step's own directory, under the run's
  `.orchestrators/` place for a step and under `.side-tasks/` for a side-task.
- **Pages.** An answer longer than a page is kept whole in the step's `tool-results/` folder; the agent gets its first
  page and reads the rest with `read_result`. Nothing is cut.
- **Side-tasks.** A side-task works on the main tree. Each of its calls that writes or runs holds the main tree's write
  lock while it runs, so a run's folds and commits never interleave with it.
