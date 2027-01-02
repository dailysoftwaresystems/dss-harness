# DssHarness

One cross-platform CLI for a repository's worktrees, builds, tests and cross-host
work — configured entirely from a file in the repository, not compiled into the tool.

```bash
dotnet tool install --global dssharness
dssharness --help
```

To update it later, on a machine anything else may be running it on:

```bash
dotnet tool exec DssHarness --yes --no-http-cache --source https://api.nuget.org/v3/index.json -- update-tool --wait
```

That runs the newest release beside the installed one and updates it only once no `dssharness`
process is running on the machine, naming each it waits for. Leave `--no-http-cache` in: it has
`dotnet` ask nuget.org which release is the newest, where the .NET 11 SDK otherwise runs the newest
it downloaded before. The process that only keeps the machine awake between commands
(`holdAwakeSeconds`) it ends itself. A bare `dotnet tool update` typed beside a running command
takes the tool away from every command typed meanwhile, and on Windows fails. `dssharness
update-tool` is the same door typed short, where the system lets a running program be replaced; on
Windows it changes nothing and says the line above, with the options it was typed with. Once the
update has begun the command does not stop it, and says it done only once the tool is listed as
the new release.

`DssHarness` runs on .NET 11: install the .NET 11 SDK with the system's own installer before you
install or update it. With the .NET 10 SDK alone, `dotnet tool install`, `update` and `exec` refuse
it, saying that `DotnetToolSettings.xml` was not found in the package; an installed older version
stays and still runs. `dotnet` takes its SDK from the nearest `global.json`, so type them in a
directory where none names an SDK 10. From this version on `update-tool` finds an SDK new enough by
itself, and starts the new release beside the installed one before it replaces it.

**The least for your C# projects is the .NET 10 SDK.** An older one is not served: DssHarness reads no
code of a project whose `global.json` pins it, says so, and runs every test of it. What a project
targets is its own: `net8.0` built by the .NET 10 SDK or a later one is served. So is an app of one
file, `dotnet run app.cs`: a `.cs` with a `#:` line (`#:project`, `#:package`, `#:property`, `#:sdk`), or
one that begins with `#!`, is a project of its own to the graph, bound as its own build compiles it.

## Why

A repository's build and test work usually accumulates as a pile of paired
`.sh`/`.ps1` scripts. They drift apart, they encode one repository's facts, and they
fail differently on every platform — a Windows path limit here, a frozen macOS bash
there, a missing `rsync` somewhere else.

`DssHarness` replaces that with a single tool whose behaviour is declared in
`.harness-config/config.json`. **Nothing about a specific repository, language or
toolchain is built into the tool.** If a behaviour cannot be expressed in
configuration, that is a defect.

## Getting started

```bash
dssharness verify-git     # is git installed, and is this a repository?
dssharness init           # create .harness-config in this tree and seed config.json
dssharness legs           # where each leg can run, or why it cannot
dssharness help           # reference material: exit codes, config, legs, layout
```

CMake is 3.28 or later: a build an older one configured fails, saying so. Every configure is asked which compilers it resolved, and each leg's line names them —
`compiler: MSVC 19.51.36231 (C, CXX)` — so every verdict says which compiler produced it; a
toolchain's `compilerId` fails a leg CMake configured with another. A language only a dependency's
`project()` enables — C, where a C++ project fetches googletest — is identified from CMake's own
record of it, because CMake's answer gives it no id.

`init`'s `msvc` toolchain names the `visualStudio` developer environment, so an MSVC leg builds from
a plain shell: the host that runs it runs Visual Studio's own `vcvarsall.bat` for the leg's processor
and starts every process of the leg in what it set, and the leg's line names the instance and tools
it used. A host without Visual Studio's C++ build tools turns the leg away as a tool missing.

`init` inspects the repository and seeds a configuration that already matches it —
a CMake project gets toolchains and `ctest`, a .NET solution gets `dotnet test`, each run
on the build its leg made, a Dart package gets `dart test`, and one whose `pubspec.yaml` takes the Flutter SDK
(`sdk: flutter` of a dependency, or a `flutter` under `environment`) `flutter test` — with legs for the operating system and processor of the machine it ran on. With no project
detected it seeds no legs, and `legs` fails until some are declared. A .NET project whose file is a solution's only in
another letter case (`App.SLN`) is refused when `config.json` is read, for each leg that builds it on Linux: MSBuild there
compares a path's letters exactly and reads the file as a project's, so the refusal names the leg and the name to give
it. `init` seeds such a file only where MSBuild on its legs' system takes it for a solution, and says it where not.

## Commands

| Command | Does |
|---|---|
| `init [--install-tools]`<br>`init --update-workflows [--dry-run] [--remove-retired]` | Create `.harness-config` in the tree it runs in, a worktree's included, seed `config.json`, add ignore rules; installs tools only when asked. It names what is not installed here, or is too old, that binds a language of the tree for the codebase graph, and what to do about it: until then a change that comes to a project of that code runs every test of it and of each project built on it, and a change of a file of it no project builds the legs that may. It says where the shipped workflows' files are behind what this version ships; `--update-workflows` brings those nobody edited to it and puts this version's beside each edited one, never over it ([Workflows](#workflows)); `--dry-run` says what it would do and writes nothing, `--remove-retired` also takes out what is shipped no more |
| `verify-git` | Check git is installed and this is a repository - never the main checkout for a worktree in it that lost its `.git`, where every command is refused (13) rather than run on the main checkout |
| `create-worktree <name>` | Create a worktree (`--random` generates a name no worktree or orchestrator has) |
| `delete-worktree <name> [--force]` | Remove a worktree and everything under it, its copies on hosts, and the copies kept in each - the mutation workers in `.m`, and on this machine the leg copies in `.legs` and the copies hosts keep that lie in it, where a host's repositoryPath names a directory of the worktree, ignored by git or not none of it counted as the worktree's uncommitted work, each removed under its own run lock as a host removes one, with what a removal of one left aside, the worktree itself held outside every copy from before they are looked for until it has gone - a run that took one since the checks, or a sync writing into one, keeps the worktree (13) - a sync's write `--force` or not, with no copy in it removed, whatever of them could not be looked for, while `--force` past a record of those places that does not read cannot rule out a sync writing there - and once the deletion holds it, each write a sync makes anywhere in it, and each run's take of a copy there, is refused (13); refuses one holding work that would be lost, a locked one, one whose evidence directories hold measurements, one a run is at work in, named - its run lock is held while it goes, or, where a full disk has no room to write it, only asked, with a warning, as is its hold of the worktree in the record of the places of hosts' copies and a sync's hold of a copy's place there - one with a copy in it that a sweep or a run still holds or that cannot be removed, or an orchestrator's live agent's, which `delete-agent` deletes with the agent, without `--force`; a link at its name is refused, saying where it leads, and `--force` removes the link alone, never the worktree it leads to; one at the directory of an orchestrator refuses each agent's worktree in it, forced or not; no step of a run works in or reads an agent's worktree where a link stands there or at its orchestrator's directory: a step whose own work is in it is refused (13), naming the link, and a sync of the run's graph of its view, what an item changed, the graph served to a reason step and the class-closure check's sync again each say why it was not read and go on; an agent's repository of its own is weighed the same way, the commits made in it that no ref of the main checkout's reaches counted as work that would be lost, whatever its HEAD is - one HEAD went away from, by a checkout or a branch begun with no commit, is found by HEAD's log, unless a ref of the main checkout's reaches it, or the same change was committed there since they parted or stands in its work tree, and told apart with how to keep it, and one an amend, a reset or a rebase replaced is not counted; once the checks pass, git is asked once more what changed - and, in an agent's repository, what was committed - and anything come since refuses it with nothing removed; a linked worktree's removal is then reversible until its files are gone - everything but its `.git` file is deleted by a deletion that reaches any path however long, and only then does git clear its record; an interruption once the checks pass is said and the deletion goes on to its end, told while it lasts, and one the hard stop - a second interruption - ends part way is still a worktree, `git checkout -- .` putting back what its index holds, `git submodule update --init --recursive` its submodules', and `--force` finishing it - and an agent's repository goes with its own `.git` directory last, so one stopped part way still holds its commits; a volume mounted on a directory in either, or in a copy on a host - the directories on the way to its marker among them, and the slot the mutation workers are kept in, its workers included - is never gone into, on any system, the refusal naming it as the mounted volume it is |
| `list-worktree [--hosts] [--json]` | List existing worktrees with the commit each was made from, the copies hosts keep of them, and the copies left by worktrees that are gone, with the `clean --gone-copies` that removes them by their tree - and, where a worktree here bears a gone one's name now, that worktree; a tree that cannot be looked at here - a drive or a share not mounted, a path spelt for another system - is said with why, never as gone, and nothing here removes its copies; `--hosts` also asks each host what it keeps, and how large each copy is - or why that could not be measured, the others still weighed - each recorded copy looked for where it was kept, beside an earlier repositoryPath too, a copy no record here holds said with the tree its marker says it was made from; what a removal that stopped part way left aside of one is said with its size, and a copy nothing marks that holds nothing at all is listed as one the clean removes; an agent's repository a deletion takes away while it is listed - the engine deletes an agent that only read once its work is over, beside the run's next steps - is not listed, never a failure of the listing; a directory under the worktrees root that cannot be looked in is said with why, nothing below it listed, and the rest is listed; `--json` says of each whether it is one of git's linked worktrees (`"kind": "worktree"`) or an agent's repository of its own (`"kind": "repository"`) |
| `create-orchestrator <o> --model <id> [--parallel N]` | Create an orchestrator under `.orchestrators`; `--parallel` (4 unless given) is the most agents with a worktree at once, those a run paused and those a use counts itself aside |
| `create-agent <o> <a> --model <id> [--empty \| --reads-only]` | Create an agent: its record, its worktree at `<worktrees.root>/<o>/<a>` - a git repository of its own that borrows the main checkout's objects, not one of git's linked worktrees, so `git worktree list` in the main checkout does not show it and nothing done in it reaches the main checkout's refs or objects, made - and taken back where its making fails - through the directories held from the main checkout's root, never by their names, so a link on the way to it inside the main checkout, which would lead it into the main checkout's git directory or out of it, refuses it (13), naming the link, nothing made; each submodule its commit records placed in it at the commit recorded, a repository of its own that borrows the main checkout's, and one the main checkout never fetched left empty and said, with the git command that brings it - and its seed, the main tree's uncommitted state handed to it, less what lies under a copy a host keeps in the main checkout, which is no work of the main tree's, ignored by git or not, and what lies on a volume mounted in it; it is handed one moment of the main tree, so it waits for a write of the main tree that is under way, and is refused (13) while the main tree holds part of a run's fold that was cut off as it wrote; `--reads-only` makes the engine's own kind, an agent that only reads: its record, two directories and a tree made the same way at the main checkout's HEAD, brought there again - or to the commit its step names - as each of its steps starts, never folded, recording no session - a person has no use for one by hand |
| `seed-agent <o> <a> [--empty] [--force]` | Seed a live agent again, with every path the main tree holds otherwise than the agent shares it, committed or not, waiting and refused as `create-agent` is; refused over changes of its own without `--force`, each named with what keeps it - never one to be handed that both trees already hold alike; a file written after it was weighed stops it, exit 21, never written over, and the plain command run again goes on from there |
| `refresh-agent <o> <a> [<path>... \| --all] [--except <path>]... [--stale <path>]... [--merge <path>]... [--apply] [--json]` | Copy into a live agent every path under the paths - the anchor registries' directory by default, anywhere in the tree with `--all` - that the main tree holds otherwise than the agent shares it, committed or not, recorded as handed to it; a path the agent already holds as the main tree does is recorded as shared; refused over a path the agent changed, naming each, unless `--except` leaves it as the agent changed it, `--stale` hands it the main tree's copy where the main tree's history holds the agent's very bytes at that path, or `--merge` writes a clean three-way merge of the two into its worktree as its change, the path recorded as handed the main tree's copy; the arm registry both changed is merged by arm, unasked, and taken where the result reads as a registry; a file the agent's session wrote after it was weighed stops it, exit 21, never written over |
| `rebase-agent <o> <a> [--apply] [--json] [--merge <path>] [--settled <path>]` | Move a live agent's base to the main tree's HEAD: what the main tree committed since comes in as git holds it, its own changes and what it was handed stay; a path both changed is refused with what a three-way merge of it gives, unless `--merge` names it and its merge is clean - written into the worktree as the agent's own change on the new base - or `--settled` keeps the copy reconciled by hand; the arm registry is merged by arm, unasked, and taken where the result reads as a registry; refused over anything of its own what comes in would go over, a file renamed in case alone over the agent's copy at its old name, or its deletion of it, among it; a file the agent's session wrote after it was weighed stops it, exit 21, before git writes anything - a file it saves after its path was asked and before git reaches it is written over with no word, so move no base under an agent at work; run again after one that stopped part way - the command its last words name - it finishes it |
| `fold-agent <o> <a> [--apply] [--json] [--merge <path>] [--settled <path>] [--new <ID>] [--accept-lost <ID>:<cell>] [--accept-over <ID>:<cell>]` | Fold an agent's own work into the main tree and apply the rows it filed, every refusal named before anything is written and the rows all or nothing; a path both trees changed is refused with what a three-way merge of it gives, and a clean merge written into both trees only where `--merge` names it - the arm registry is merged by arm, unasked, and taken where the result reads as a registry; a path reconciled in the main tree by hand and named with `--settled` is handed to the agent as the main tree holds it and recorded as shared; a row is made only where `--new` names it, and a cell that does not keep its stored text written only where `--accept-lost` names it; a row an earlier fold applied is weighed cell by cell against what the registries took since - their change kept where the agent made none, and a cell both changed otherwise written only where `--accept-over` names it - and where `anchors.triggerCarriesVerdict` holds, the status and the trigger weighed as the one verdict they state, so a row the main tree reopened that the agent closes again (or closed that the agent keeps open), which taken one cell from each would state two verdicts, has both weighed as both changed and written, the agent's together, only where `--accept-over` names each; a rename of case alone the agent made is refused, saying to `git mv -f` it in the main tree, and once made there is weighed against the base's file under its old name; a copy a host keeps in its worktree, where a host's repositoryPath names a directory of it, is none of its work, ignored by git or not, and nothing of it is folded; its worktree is kept |
| `delete-agent <o> <a> [--apply] [--json] [--merge <path>] [--settled <path>] [--new <ID>] [--accept-lost <ID>:<cell>] [--accept-over <ID>:<cell>] [--discard-uncommitted]` | Fold what is left and apply its rows, keep its evidence and transcripts, then remove its worktree and its copies on hosts; with `--discard-uncommitted` nothing is folded, and the dry run lists what is lost but for the files git ignores that it was never handed, which go with the worktree too; an agent that only reads has its tree removed and is marked deleted, nothing folded and no transcript looked for. A folder at the name that holds no `agent.json` names no agent and is taken away as that - refused (13), nothing changed, while a live engine owns the run, where a tree stands at the agent's place, or where it keeps evidence, transcripts, steps or sessions, which `delete-orchestrator --delete-evidence` deletes |
| `list-orchestrator [<o>] [--steps] [--questions] [--json]` | List orchestrators, their agents and where each stands - what a run is doing now, `read-orchestrator-state` reads; for a run, its own lines from `flow.json` and `steps.jsonl` and what its engine is doing - none, starting, a session's claim taking the run up, running, pausing, recording what a complete pause left running, stopping, a stop it applied ending its session, or gone - with each older issue that blocks the work (`blocking`) and each critical one being fixed (`critical`), the path of each fix plan made (`plans`) and where each of its plan updates stands (`updates` in `--json`, as the report's document holds them), each step instance with its state, visit, attempt, agent and directory with `--steps` - a step behind a link at its agent's place or at the agents' directory named as behind it, in the link's refusal, nothing looked at through it, and each such link named among the run's agents, and each question and what became of it with `--questions`, by its id - the run's status, `workflow.json`, says how many are open; a run gone as it is listed - a record of it not there or not read over it - is passed over, and the listing of it by name is refused (13) as one not there, never in that run's words; a run made again by its name as it is listed is passed over by a listing of every run, and the listing of it by name is refused (13) as another made since; a run that does not read - a step log of an older shape, a record that is none - is named with why and the way on beside every run that reads (`unreadable` in `--json`), the listing then ending in its code (13), and the listing of it by name is refused with that why |
| `run-orchestrator <workflow> [--run <name>] [--input k=v]... [--json] [--output-logs <file>]` | Start a run of a declared workflow: validate it, make the run - `r<N>`, one more than the highest there, or `--run`'s name, refused where it is taken (as being deleted where that run's deletion has begun) - claim it for this process, and drive it until nothing more can run: done `0`, failed `20` (`21` where every failure that ended it was incomplete), paused on a question `1`, paused or stopped on request `130`, and otherwise as what ended it - `16` a file the harness met that failed, a full disk as it wrote the run's state, or its own memory that ran out, `13` a refusal or a place it could not see past, `70` a defect, `12` a declared workflow that does not hold, and a check of it that could not run in that check's own code (`14` where git is missing for a remote use's fetch, `20` where the forge was not reached with nothing standing in or git failed otherwise or answered what does not read, `16` where the scratch directory the fetch's clone is made in could not be made, `16` where the disk would not give or write a file of the workflow cache, `21` where the cache's own work could not be done); `k=@<file>` gives a text input a file's text, relative to `--directory`, and an input of the kind `file` names a file inside the repository by its path from the root, or an absolute one inside it - committed or not, decided as an agent's read of it is: refused (13) with nothing made where it names none, where it or a link on its way leads out of the repository, into a credential slot, a place the user keeps credentials in (`agentPolicy.hiddenPlaces` among them) or a Claude Code directory, or where `agentPolicy.restrictions` refuse its read - every file input refused so, before any is decided, while one of those places is one no reader can tell, in that place's words and remedy - and read through the file as it was opened - which the run copies into its own `inputs/<input>/` as it starts, a copy that cannot be made ending the start in the code of a file failure the harness met (16) as well, what the start had made of the run taken back - as a record, a first status or an owner of the run that cannot be written refuses it, by that failure's code and naming the file - (a workflow two of whose inputs differ by case alone is refused where it is read, on every system, since a file system that folds case holds one such directory for both): every step of every session reads that copy for the input, whatever became of the file since, and every agent of the run reads it. Refused (13) while another run of the repository is unfinished with work in the tree, and, nothing made, when run from inside a session or group a step of any run of the repository left running, which the next command from outside ends |
| `resume-orchestrator <run> [--json] [--output-logs <file>]` | Go on with a run from its records alone, where it stood - what a stop, a crash or an answer left - under the definition it began with: what was cut off, and a failure that ended the run, run again - a group's that a member handed it goes on in the visit that failed, where it stood, every step of it that finished kept and only what did not run again, and one that failed by itself opens again as a new visit (a failure answered `fail` stands and keeps the run stopped - a group's that took such a failure and ended the run with it too - and a step a plan update ended in order stays ended), a `forEach` whose items a crash kept out of the records opens them, what the run owed is made first, and every question and answer is kept; it goes on beside an open question, and is refused (13) only where nothing can run until one is answered, having written nothing but what it takes up from the records first, refused or not - the run's state reconciled with its steps' own records (a run an earlier release wrote last turned into this build's form, its steps into their log), a question a step's own record held that the run's questions did not, and the tellings an earlier build kept in a step's record made whole in its log (a question still owing its recommendation has it sought, a budget question open pauses it instead, and a stop asked between sessions ends it stopped, `130`); refused (13) too where what the repository's entry for it says changed since - the entry and the run's frozen definition compared each as this build reads it - or where a record the run is made with is missing, named, or a release up to 0.7.2 began the run, whatever release has gone on with it since - its state of schema 1, its definition with each step inside its parent, a record it kept whole in one document, each refused naming the file by every command that reads it: finish such a run with that release, or delete it with `delete-orchestrator` -, and, at its claim of the run, when run from inside a session or group a step of any run of the repository left running, which the next command from outside ends |
| `answer-orchestrator <run> [<answer>] [--question <id>] [--text <text> \| --text-file <file>] [--again] [--json] [--output-logs <file>]` | Answer a question of a run - with `--text` and no answer, in your own words, an idea the run's advisor - of a disagreement with a work item, the step that plans an update - weighs before the run goes on by it: handed to the engine running it through `inbox.json`, which takes it at the poll that first reads it, or else a session of its own - an answer to a question still owing its recommendation, which no advisor seeks between sessions, is refused (13) before anything is touched, `abort` taken, for `resume-orchestrator` seeks it first, and one its own session takes up waits for the recommendation that session's start seeks, refused (13) with the run's why where a stop or a pause asked as the start began seeks none, whatever the session then does or meets - on every exit of the session, its own end said after the refusal and kept in `--json`'s `session` (its `summary` and `exitCode`, null where the command's end is its session's); `--again` changes the last answer a person gave - the set the command shows - within the minutes the workflow's `amend.changedAnswerMinutes` names and once, both answers kept in `questions.jsonl` and a `pause` step whose answer changed visited again done at once with the new one; where the run has begun the scope its plan updates are planned in, the change raises the workflow's planning step and the run is held while it plans (or is queued behind an update under way); a session of its own is refused (13) at its claim of the run - after a wait on the engine it was handed to, too - when the command runs inside a session or group a step of any run of the repository left running, which the next command from outside ends |
| `amend-orchestrator-request <run> [<text> \| --file <path>] [--item <name>] [--json]` | Amend the request a run was started with, or - with `--item` - say how you would have one of its work items done instead, which is judged against the code before anything is planned (below): handed to the engine running it through `inbox.json` and taken at the poll that first reads it, weighed against the run as it then stands, or else recorded in `updates.jsonl` as a plan update `queued`, taken first when the run is next gone on with - by `resume-orchestrator` or an answer; where no plan holds it, every step that starts reads the input `amend.input` names with its amendments, in `{input.<name>}` and every expression alike (a `preAnswer`'s quote is looked for in the value as given), and where the plan's scope has begun the workflow's planning step is raised - a new visit of it in the newest instance of its scope, ahead of everything else - the run held while it plans (nothing started outside what the hold covers - that scope and every other iteration of the loop it is one of - what is in flight untouched), its prompts reading `{update.cause}`, `{update.since}` and `{update.work}`, and its `amend.then` running the check it names again until the scope rests and the plan stands (where the planning is a loop of its own, with none of the work in it, the plan stands only once that loop ends, so one its `until` does not pass - a person sent it back, an audit refused it - is planned again first, and a question the loop's bound asked of the plan as it was is withdrawn) - a `repeat` around that step counting its own bound from the iteration the update is planned in, so the update's planning is never refused by iterations the plan spent before it - or the step fails and its `onFailure` gives the update up, no plan holding the change, as does a plan the check `amend.then` names refuses where nothing around the planning plans it again (its loop accepted at its bound), one the planning's own loop failed over, and one a step `amend.then` set going is never run on, or failed on, with its group running again in no visit - a check whose failure ended the run, or that the run ended before, is run by the session that goes on before the plan stands, and an update whose planning step's group took another step's failure, or is reset by a redirect, waits for what becomes of that group - the next session, a retry, a handler or the recovery - and is planned in the visit it runs again in, given up where none comes or that visit is never run, and where a person's `fail` ended the run, which no session goes on past; once the plan stands the pieces its `amend.scope` reads are placed - an `added` piece one more work item of the work-item group, a `changed` or `removed` piece against the instance that carries its work item (given the piece's item where it waits, withdrawn before it began, or brought to rest and visited again in its place with its agent where it has begun - a step of a group nested in it, at any depth, ended with it, and each such group stopped with it, what an ending of a step of it still owes - a failure a safe pause left owed, a handler it would raise - given up with it and never raised into it at rest, and a placement a crash cut off made whole by the next session's start before a stop pending is applied - the instance it ends staying ended; a `removed` piece no instance carries withdrawing the work an earlier update owes a round under its name, so no round builds it, or taking an item out of the list the check that opens a round was opening it with), checked by `validate-plan` with the items of the round they join - an update the check that opens a round raised checked with that round's list whether or not it answers a piece, and an update done that changes the work owed to a round whose check has joined it, before the round's group expands, running that check again so the round opens with what is owed it now; a `told` piece tells - a reason step in flight that it names sent one message into the conversation it is in (landing when its calls finish, never cutting its turn), a step waiting on a question told with the answer, one that starts later in named work reading it in a part of its own prompt, who was not concerned and what was not delivered recorded; a reason step ended in order is told its piece first, as the lead of its handoff question; where the round a piece joins has ended the work is owed to the loop's next iteration, which runs whatever its `until` says - a loop that ended done, or whose failure was settled with its visit kept - passed over, handled, handed on to the group around it, or skipped by a person's answer - runs again for it - one iteration added only at the loop's bound for the update, none while the iteration under way has its round still to open, none of it running in a visit of a group around the loop whose failure is still to be decided, or that a redirect is to take out, until that visit stands again, the loop taking no next iteration of its own there either and ending as it stands (where a visit takes its place, the round that opens there is handed it) - and with no loop around the work-item group, a round of the group added for the work, run once more through the check that opens a round and every step between it and the group, and carrying the owed work alone, none added or drawn in a visit of a group around it that stands no more, as for a loop, until that visit stands again - then added though that group has ended failed, its failure settled, or skipped by a person's answer to its failure, and put in progress again around the round (an iteration or a round once per update, at most `amend.maxAddedIterations` over the run, one whose owed work is all withdrawn before it opens taken back and counted against no bound - a loop's bound asking again where work is owed past it, a round added with no loop around the group closed again - a change given while a round added waits to open, before the check that opens it has started, joining that round - after that, refused until the round has opened, which it then joins - carried at the next session's start where a crash came first, work owed to a loop at its bound with none left to add left to the question its bound asks, which the loop reaches whatever its `until` says - the update's entry saying so once that question is asked, so no later session runs again a loop its answer ended - and an update whose work only one more would carry given up with why where none is left or a group around the work-item group ended otherwise than done - never run, skipped otherwise than by a person's answer to its failure, or failed with its failure neither taken by a handler nor passed over or handed on by its policy, as the run's records say, a skip an earlier release recorded read as no such answer - what an update done owes such a round given up so too, each owed piece never carried out, with why) - and the report and `list-orchestrator` say every piece, where it was carried out and how that ended, the iteration or round added or taken back, a check drawn again, and a loop's bound asked for the work; one update at a time, one that arrives while another is under way queued behind it, and one the run can no longer take at its turn recorded `refused` with why; refused (13) where the run is done, stopped for good on a failure a person answered `fail`, past the step its `amend.before` names, past its work items (the last round it can run ended, of a loop at its bound with every iteration `amend.maxAddedIterations` allows, or of a group with no loop around it that runs no round more - every round allowed added and none waiting to open, or a round added waiting to open whose check has run, or a group around it ended never run, skipped otherwise than by a person's answer to its failure, or failed with its failure neither taken by a handler nor passed over or handed on by its policy), or the workflow's `amend` names no `input`; the command starts nothing |
| `note-agent <run> --item <name> "<text>" [--json]` | Send a hint to the agent at work on one work item of a run (below): kept in `notes.jsonl` and given to the agent between its turns, never by stopping it, or as the next step that writes the item's code begins. It changes nothing of the plan - `amend-orchestrator-request --item` does -, the same note is not sent twice, and a work item no agent works on yet, or that is over, takes none (13); the command starts nothing |
| `pause-orchestrator <run> [--all] [--json]` | Ask the engine running a run for the safe pause through `stop.json` - its agents still at work hand off, the machine steps finish unless `--all`, then the run is paused - and wait until it is complete; an advice under way finishes and is kept, and every question still owing its recommendation is advised before the engine's session ends - unless a stop comes once the pause is complete, which ends the advice under way and leaves each such question to the resume |
| `stop-orchestrator <run> [--now] [--json]` | Ask the engine running a run to stop where it stands, and wait while it runs, told every 5 minutes; `--now` ends the engine's process - only on this machine, and only the process its owner names by its start - and takes back a pause or a stop asked of it before, in `stop.json` or handed to a session whose engine never acted on it - recorded taken back in the run's state before `stop.json` loses it, so one who waits on it is told `--now` took it back, and where the state cannot record it - it does not read, its write fails, or the run holds none yet - nothing is taken back, said so, and it stays for the run's next session - or, where the run holds no state, which no session takes up, for each asker's wait on it to take its own part back, the answer saying no session goes on with the run, as it says a resume is refused while the state, `stop.json` or the run's owner, which its claim reads, cannot be read or taken, or the state, which its claim writes, cannot be written, until it is mended - or is said closed where the run ended done, which whoever takes it next closes - save where a session claimed the run between the kill and that taking back, whose it then is. A pause or a stop the engine left before taking it, which could not be taken back, stays asked where `stop.json` reads (over a run that holds no state it stays in the file and asks nothing of any session) - a take-back the run's state failed said once as the state's failure, never as `stop.json`'s, and one `stop.json` holds no more while the state does not read said not to be told, never taken by the engine - and the run's next session's claim takes it: written into the run's state as handed to that session, naming it, until its engine acts on it - never said acted on before, so one whose session's start never goes on stays asked, whatever file fails, save where the run's state itself is gone and `stop.json` cannot take it again, which is said lost - and applied as the session begins; one a session left handed on - its process died, it never began, or it ended before its engine acted on what its poll took - is taken up by the next claim, which says so, and a later request joined to one standing keeps the stronger, a stop over a pause, its asker told what became of the other; one the engine acted on is never taken a second time, the copy a failed removal left in `stop.json` named in the run's state, and a request asked over that copy is a request of its own, never joined with it - each request is told by the identity it is given as it is asked, which `stop.json` names with what each asker asked (`parts`), never by its kind or its time; and a run that ends done closes every one still asked of it, handed on or in `stop.json` - taken out of both and written closed into the run's state, the asker told it was asked after the run's last step, with nothing left to pause or stop, and told it again by every pause, stop or answer refused over the done run after it - so a done run is never paused or stopped by a request, and the claim, poll or take-back that finds one asked of it after its end closes it so; the run's state is the one record of what became of a request - decided by its identity in one place, which every reader asks - for no event of the run's log records one. One that does not read, or cannot be removed, refuses every claim of the run until it is mended or removed; a claim that cannot write the run's state or its owner is refused by that failure's code, naming the file, what lets the run be claimed again, and the request it had handed on in the state by then, which the next claim takes up; and a pause or a stop asked where it does not read, where the run's state does not read, or where the run's owner cannot be read, ends with nothing asked, saying why once. A wait of either command that cannot read how the run stands - its state, its `stop.json`, its engine's owner - or is cancelled (its own Ctrl+C) answers at once with what holds of the request, looked at and decided by its identity: taken by the engine, closed by the done run, taken back by `--now`, a copy of one it acted on, the done run closed or `--now` took back still in `stop.json` - which the next poll, claim or take-back removes, never taking it twice - staying asked, handed to a session - held by it, or left by one that ended for the next - or there and unread; what kept a wait from reading said: a failure in its own words and code, a place the walk could not see past 13. A file of the run another program holds that moment - a virus scanner, an indexer, a backup - ends no wait of either command: the wait says it, naming the file, and looks again until the file reads, as the command does before it asks anything |
| `ask-orchestrator-status <run> [--json]` | The tool's own question of a run - what is happening now, what is done, what is left, what it waits for, and when it may finish - answered with the engine's facts (computed from the run's records, stamped with the moment they were read, each step running said with what `read-orchestrator-state` says it is doing, and before all of it, where an older issue holds a step, that it blocks the work, and where one is critical, that; each fix plan made is named by its path) and, where the workflow's `reporter` names one, its words: the facts first, then the model's, then what the answer cost - the person's, never the run's. Reads only: nothing of the run is written but the command's own record under the run's `asks/`, and the only lock taken is the run's own section, held only for the writes of the command's own record - its facts, its reporter's place and its ask.json; where no model words the facts, they are still the answer, the command says why no model did, and it exits 0 (130 where an interrupt stopped its reporter, what it spent still said and kept; 13 where its reporter's call raised carrying a place the harness cannot look into, 130 still for an interrupt, the place named after the facts either way), save where the run was deleted, or made again by its name, before the call's facts were written, which refuses it (13), no facts said; deleted after that and before its model began, the removal is said as why no model worded them, and it still exits 0 with the facts. `--json` gives each issue that blocks the work (`blocking`), each critical one being fixed (`critical`), each fix plan made with its question and its path (`plans`), and the facts - as the text says them and as they are kept, with no step's key: the reporter alone is given a `keys` row after them, naming the directory each step's records are kept in - whatever release began the run, an earlier release's own step in the dotted directory that release made - with its name - and the answer apart, and why no model worded them as the call's `ask.json` keeps it; an orchestrator that holds no run is answered with `list-orchestrator`'s facts of it, said to be such |
| `ask-orchestrator <run> "<question>" [--json]` | A person's question about a run, answered from its records by the workflow's `reporter` over the engine's facts; reads only, as `ask-orchestrator-status` does. Refused where no model can answer: 12 where the workflow names no reporter or the reporter's own files do not read, 13 where the key is not there or the run was deleted, or made again by its name, before its model began, 14 where npm or Claude Code is missing or too old, 20 where the model failed, 16 where a file of the reporter's own set-up could not be written - a full disk - 21 where it could not be reached or its account is at its limit, 130 where an interrupt stopped it - what a reporter that was begun spent said and kept in its `ask.json` however it ended, at the model that served it, and a call whose reporter's call raised once its facts were written still keeping its `ask.json` where it can be written, saying why, and answered as one no model worded - the status its facts and 0 (130 for an interrupt; 13 where the raise carries a place the harness cannot look into, named after them), the question refused in the raise's own code, such a place named after it - its record named in the text and in `--json`, and one that could not be kept said beside it; only a defect, or the harness's own memory running out (16), is raised as it came, its record named beside it; neither command installs Claude Code or brings one up to date |
| `read-orchestrator-state <run> [--item <name> [--transcript [--follow] \| --diff [<file>]]] [--steps <instance>... \| --all] [--raw status\|plan\|steps\|events\|stream\|affected\|output\|handoff\|notes] [--from <cursor>] [--lines <n>] [--json]` | What a run is doing now, read from its records: its plan by status, and each step that runs or waits - or those named, or every one - with how long, by the clock, the last thing it said, whole (its agent's last message, or the newest event that tells of it in words), its agent's tool calls in flight with how far each is, how long legs its calls ran were held back by their machine, the legs it or a call runs with their tests and the ones running now, and which of its output, handoff and notes it keeps; what a step's own record does not tell is said untold, with why, and hides no other step; where the run's engine has gone without recording how it ended, how long the run and its running steps have run is untold, and no call is in flight. `--raw` gives one record as written instead: the run's own (`status`, `plan`, `steps`, `events` - of the steps named alone, where some are) or one step's (`stream`, `affected` - the tests it chose for its work item's changes, each with the change that brought it - `output`, `handoff`, `notes`), a log going on with `--from` from where the reading before ended (`next` in `--json`), refused (13) where the log was made again since. A control character in what an agent said or a file holds is shown as its escape, never handed to the terminal; `--json` holds it as it is. `--item` shows a person one work item instead, named whole: what it is to do, its steps in order and the files it changed; with `--transcript` what its agents said and thought, each tool call as one line and each edit with its file, a call under way by how far it is, `--follow` telling it as it is written until the item ends (0), its run is paused, stopped or left by its engine (21), or you interrupt it (130); with `--diff` its code so far, new files among it, secrets masked; an agent deleted with work it had not folded is said. A part of a name, or a name several items have, is refused (10) with the names. The run is required; no such run, or one made by hand that no workflow runs, is refused (13). Reads only: nothing of the run is written |
| `read-orchestrator-report <run> [--steps <instance>...] [--by step\|agent\|model\|provider\|type] [--top <n>] [--markdown] [--json]` | The run's report, built from its records alone - the same bytes for the same records and the same state of its engine, which names each open question's next step, never a model's words: what the run was and how it stands with its sessions, its active time (the union of its steps' runs), its pauses between sessions (each from a session's end - its last record, or where a crash ended it its last event - to the next session's own first event, whatever its kind, by the session each event names; what is written between two sessions ends none, and a log whose events name none, which only a release older than 0.7.2 wrote, does not read), its waits for a person and its budget; the totals of its tokens and dollars - its dollars the run's `spent`, by the one sum of it the resume makes, what a build that kept no measures recorded among them, and each step's its measure's spend, each written to four places - the dollars grouped by the model that served each part of each attempt (or as `--by` asks, in every form); one row per step in the run's order with its waits by cause, its run, its error, its handler and why it did not run; the critical path a faster run must shorten, read through each `forEach`, `repeat` and visit again; what ended each attempt of a step that ran more than one, and what it spent (an attempt an engine's death or a stop cut off among them, which failed nothing); each leg a step ran in shards, with each shard's time, verdict and units, the slowest and the fastest; every failed attempt with its cause, its exception, its digest's first error and the question its ending raised, each its own; every attempt's answer kept nowhere in the run's record of affected tests - or what it would keep, where its runner did not end within the 90 s a stop or its time limit waits - with why, each its own; every question a person answered; what its reviews converged to; the tests each work item affected, entry by entry, with what the graph missed - a unit a check named that no change chose and that failed - and what ran besides its choice, one that did not, the units named and run nowhere, and the totals, with what the choice saved: the units run of those listed - by the newest visit of a step visited again -, how long they worked and an estimate for all listed, a choice whose tests no step timed counted by itself; who broke each red test the run's test steps proved - its verdict, what `run.red` says of it, its owner or not known and how it came out in each run of its proof - with each proof's count of each verdict, its runs, the views of a copy it made and whether it ended, and the totals; and the deterministic signals a reader starts from (their thresholds keys of `defaults.report`, which every report of the run reads) - every row of a list with an id of its own, and notes for what the records could not give (a torn events line, a definition, a record of affected tests or a step's `proof.json` that does not read, or that this process could not read at all, a step's record that names no step of the definition; and where a link stands on the way to an agent's place, that agent's closure ledger, not read, and whether its test steps kept a proof, not looked at; steps whose codebase graph figures are partial, which make the run's graph totals so, as `totals.graph.partial` names them). A run still going is said so at the time of its last record, marked partial; the command only reads, and `report.json` the session's end writes is this same report with the session's line, code, end and handoffs beside it. `--steps` keeps the rows of the instances it names, refusing (10) one the run does not hold; `--markdown` answers for a pull request, a ticket or the clipboard; `--json` answers `exitCode`, `summary` and `report` on every exit, the report null where the read stopped early |
| `analyze-orchestrator-report <run> [--markdown] [--json]` | Have one agent read a run's report and bring its pain points - run only where a person calls for it, never by a run, a session's end or a view. The analyst is the tool's own (`report-analyst`, shipped beside the reporter and run by the same runner), given the report and, beside it, the path of the directory each step's records are kept in and a copy of the repository's `config.json` - whatever release began the run, an earlier release's own step in the dotted directory that release made - with its name: it only reads, narrowed to the run's records, is tried again where it fails as the run's reasoning steps are, and its answer is held by the structured-output gate in its own conversation, under one count of repairs, to the schema the tool ships and to the report's own values - each citation names a section, the row by its id, the member by its path and the value the report holds there, read for its value where it is a number; each step a point names is a row of the report's steps; and no member of the analysis but its recommendation states a number of its own: its impact - the time and dollars it cost - is a template whose every figure is a placeholder naming one of its citations by its place in the evidence (`{1}` the first), which the tool writes as the cited value with the unit the report holds that member in, as the report writes it (a time in seconds, `412.3 s`; the budget's reasoning in minutes, `90.0 minutes`; a cost in dollars, `0.0200 USD`; a cache share in percent, `28.0%`; tokens, `180000 tokens`; any other count with what it counts, `2 tries`; a number that is no amount after its label, `exit 20`); a placeholder a letter, a number, a currency's sign, `%` or another placeholder touches, or a sign before it (`${1}`, `{1}h`, `{1}%`, `{1}{2}`, `-{1}`), is refused, as are one past its evidence and one whose citation holds no number the report measures; a digit anywhere else - in the impact, the summary, a point's title or cause, or what was noted and why - is refused but inside an id: a word that starts with a letter, holds a digit and the report holds - a name of its rows, sections and members (`c@1`, a step named `build2`), or a word of its texts, whole between white space (`Sizes/ParserTest.ReadsItsForm/1`, `src/3rdparty/zlib/inflate.c`, `C++20`) or a piece of one between the characters no id is written with, a quote, a parenthesis, a colon, a slash, a plus or a comma among them (`CS0246` and `Parser2.cs` of `src/Parser2.cs(12,5): error CS0246`), each read from its first letter or digit to its last - or a path a citation writes (`c@1.exit`), any citation's in the summary and what was noted, its own point's in a title, a cause and an impact; a word of the analysis is read whole first, its ends read off the same way, and where no id is it whole, each id standing whole inside it is read as one; a word that starts with a digit - a time, a date, a version - is never one; the recommendation is not read: it states the values it proposes - a key's exact text - and is never a measurement; an answer the report does not hold is asked again for twice and then refused - so the summary, the titles, the causes, the impacts and what was noted cannot invent a measurement: their only figures are the citations, the report's own, and the impacts', written by the tool. Each point names its steps, evidence, impact, cause and the exact change to make, the best for the long term and never a workaround, with the days of a person's work it takes (`days`, 0 where nothing is to be changed) and, where a sensible one exists, one quick win said to be a workaround, with its days and what it leaves unsolved (`workaround`: `does`, `days`, `leaves`; else null); a run with nothing to change is analysed as such. What a run of the analyst leaves is kept under the run's `analysis/<stamp>/` whatever it answered - `report.json`, the very bytes it read, whose hash it names; `analysis.json`, the analysis - each impact as the tool wrote it, its template beside it as `impactTemplate` - or why it was refused, with what the analyst wrote before its run ended, and what it cost; `analysis.md` where an analysis was given; its stream - and named on every exit with what it cost and the model that served it - refused, failed or interrupted (130) - which is the person's, never the run's; an interrupt before a launch of it began spent nothing, and ends 130 all the same, no cost or model said, whatever record of the call stands named. Runs on the tier `reporting` names in tierConfig, which `init` seeds as it seeds every other tier, with Claude Sonnet 5.6, then GLM 5.3 Flash, the person's to change - refused (12), saying which key to set, where a configuration names none |
| `run-side-task [--prompt <text> \| --prompt-file <path>] [--resume <task>] [--name <task>] [--model <code> \| --tier <tier>] [--client <client>] [--effort <level> \| --effort <code>=<level>]... [--edit-checkout <folder>]... [--json]` | An agent outside every workflow: a conversation with a person over the repository's main tree, with no step and no limit of a run's - every action still decided by the engine before it runs and recorded, the built-in refusals kept (no agent while the tool runs elevated, no file tool's read or write of a credential slot, a Claude Code directory or a place the user keeps credentials in, git's own files, the tool's state, no verb of this tool's that reads a credential slot or writes its state, and `run-side-task` itself, which refuses itself started under any agent - told by its mark and by the process tree, a process of this tool's among the ones that started it, parent by parent, a process that took a freed id never read as a parent, the tool's own runtime told by the file it runs where the table gives one (the installed tool, a build's program, the runtime running the tool's assembly) and by its name only where it gives none, so a launcher of the tool's name - a script, another program's shim - is none; one detached from the agent's tree (`at`, a `tmux` server, a double fork) told by the mark alone, and a tree that could not be read refused saying why, each refusal naming what made it an agent's (the mark, the process of this tool's by its name and id - one any process of this tool's starts among them - or why the tree could not be read) and a shell of the person's own, which no process of this tool's started and which carries no mark, as where one starts) - a policy of what a call names, not a sandbox: a build, test or runner the leg tools run over the main tree is the repository's own code, and reads what it opens, held beneath the policy by the operating system's isolation alone (below); its `web_search` asks every configured source turned on and one more - `native`, the provider's own search: a request of the harness's own on the Claude API, asked with the model and key serving the side-task when the agent asks and through that key's gate as every request is, asking for a quarter of the most a reply of that model holds - twice as much, up to the most, where its answer was cut off before the search returned anything - and naming no number of searches, its cost - each search among it - counted then to that model and key and a failure of it - a gate held past the longest wait among them - one failed part saying why, Claude Code's own `WebSearch` kept in its tools, none on Z.AI. A chat in the terminal by default - the agent's text streamed, each action one line as it is decided, Ctrl+C interrupting a turn where it stands - on a client that stores its conversations what was said kept up to its last whole turn and what the cut request used kept as the turn's - and a second ending the chat as `/exit` does - a turn under way cut and its result read within 10 s, the lines the agent had not taken dropped, so what the turn used, cost and spent is kept, a launch that ended on its own as the person left saying how - its error in a line - and what the end of a cut one left a line of the chat as it ends, what a cut turn left, on a client that stores its conversations, and what a stop of the command left in the chat's last words - and a launch still waiting its turn at the gate, its wait said, never begun - each interrupt saying whether a turn of the agent's was under way to cut, or none was and nothing is cut - a first one while a launch waits at the gate among them, the launch begun once the wait passes - a move to a later model of its tier going on from the conversation so far - a turn moved at its first failure, decline, limit, refused key or model that cannot be started, and a one shot's turn and each message to a client that stores its conversations whose agent failed on every model it moved through tried again - after 30 s, the wait doubled each time up to 5 minutes, each wait said - for as long as it fails in a new way and ended, said, once a try fails as an earlier one did on the same model, no count of tries ending it, a failure of the provider's service past its client's own tries and a refused key never tried again, a chat's launch held open never tried again - and where no turn runs, while it is set up or a model made ready, an interrupt stopping it, a one shot's first and a chat's second - a line ending in `\` going on to the next, `/exit`, `/model`, `/effort` (a level, `<code>=<level>`, or `default`) - a new model keeping only the levels that name it and the one for the rest, a launch at work giving way as the person leaving does and the lines it never took, or took only once the person had left - its turn cut at once - going on to the new one - `/records`, `/help` - or one message with `--prompt`/`--prompt-file`, answered once with the agent's final text, what its launches left and could not take away said once in the line it ends on where no line of a wait told it (`--json` its one document, that line its `summary`, all they left its `left` and what it used, cost and did every try's together however it ended, and a usage error without a prompt), Ctrl+C there cutting its turn - a Claude Code launch's at that turn's result, an API client's request left where it stands, what the provider had said it used counted and a cost it had said nothing of unknown - what it used kept, and ending it interrupted (130), a launch still waiting its turn at the gate or to be tried again never begun. Named by when it began - with its first words in one shot; a chat, named before its first message is typed, by the time alone - unless `--name` names it, a name another side-task holds refused (13) and that one's records named as its; a derived name others hold from the same second freed by the smallest suffix none of them holds, however many do, and a name of any length taken, only one the file system itself refuses refused (13), another name advised only where the name is what is refused: an owner file that cannot be written for anything else, a full disk among them, ends the command in that failure's code, saying that no claim of the side-task is taken while it cannot be. `--resume` opens one again, going on with its stored conversation - or from the conversation so far where its model's client is handed none - on what the person last set it to run on, its tier with the tier's later models or the model named outright, unless `--model` or `--tier` names another; refused (13) where it names no side-task or another process holds it open, and `--name` beside it a usage error; what it spends is counted against its key. Exits 0 ended as asked - a chat 0 however the person leaves it once it has begun, but for a file of it that could not be written as it ended, 130 where the command itself is stopped from outside it once it has begun, and where interrupts stop it before it began, while it is set up or opened again - 10 usage (an effort a model does not take among them), 12 the configuration (in one shot an agent the configuration keeps from starting among it), 13 refused (a name taken, a record of what an earlier process of it left running that holds the command itself, an unignored `.side-tasks`, started under an agent or its starting processes unread, an update of Claude Code refused, and in one shot a key missing or the tool running elevated), 14 a client that cannot start where the entry that would serve first is on it - a later entry on it passed over, 16 an owner file that cannot be written, which refuses it before anything is written, and a file of it that could not be read or written - a full disk, a file another program holds - which a chat says in a line of the chat where a turn or a launch met it, going on; one met before the chat began ends it, its records named, and one met as it ended is said after the chat's own ending, which it makes 16 where that was 0 - 21 the install of Claude Code could not reach the registry - an install waited for to its end, told every 5 minutes; in one shot besides, 20 the model failed past its retries and fallback, 21 cut short by the account's limit, a stall or the clock, 130 interrupted; the records under `.side-tasks/<task>/` are named on every exit - or said to be none where it stopped before any were written - and kept until a person removes them (`help side-tasks`); on Linux and macOS what a leg tool call of a side-task it names - opened again, or begun by `--name` - left running once the process that started it had gone (`.side-tasks/<task>/children/`) is ended before anything of it runs, as every command over an orchestrator ends what its steps left, said in a line and in `--json`'s `ended` |
| `list-side-tasks [--json]` | The repository's side-tasks, newest first: each by its name, when it began and last spoke, its model, its turns and cost (so far, while a turn of it runs: in `--json`, `costUsd` is what its ended launches cost - a chat's launch stays open over many turns -, and `costSoFar` - `usd`, `atLeast` where part of it is not known, `uncounted` why - that with what the launch under way has, or null), and whether it is open now; on Linux and macOS what a leg tool call of each left running once the process that started it had gone is ended once each side-task's owner is read, said in a line and in `--json`'s `ended`; one that does not read is named with why and the way on beside the others (`unreadable` in `--json`), the listing then ending in its code (13) |
| `validate-workflow [<workflow>] [--json]` | Check the workflows `workflows` in config.json declares: that each yml definition reads, holds and names files that are there, each step's schema one the engine reads (`help workflows`). A remote use is resolved - its ref to a commit, read from the workflow cache where it holds that commit and fetched into it where not - and each resolution printed with its source; under the line saying a workflow holds, one names each `test` step that asks for more `shards` than the `maxParallelProcesses` it counts against; one whose `shards` nothing says how to split, in a workflow with no `shard-form` step to keep a way, does not hold, and the problem gives the step to add; wherever the check went to resolve a remote use, the line it ends on names the workflow cache's directory, whether the workflows hold or not, and `--json` names it as `cache` on every exit. Nothing is run |
| `check [<workflow>] [--json]` | Say whether this repository is ready to start a run - of one declared workflow, or of each - and everything that is missing where it is not, each with what mends it: the configuration, the workflow, git's state, `init`'s ignore rules, the keys of its models, Claude Code, whether the remote would take the branch and `gh` is signed in. It pays, installs and changes nothing. `0` ready, the first fault's own code where it is not, `21` where something could not be asked; `run-orchestrator` refuses by the same faults in the same words |
| `export-workflow <workflow> --to <dir> [--shipped] [--json]` | Copy a workflow - its yml, every file it names and each a schema of it takes definitions from, a used workflow's where it sits under the folder - into `<dir>/<workflow>/`: a declared one once it holds (12 where it does not), byte for byte, or with `--shipped` one this tool ships (`implementation`, `shard-tests`), to make a version of your own. Refused (13) where that folder is there, or where the workflow uses one outside its folder or a remote one; a file that cannot be written ends it 16 and takes back what was written |
| `export-workflow --from <use> --to <dir> [--json]` | Vendor a remote workflow, as a use names it (`owner/repo/path/workflow.yml@ref`), at its resolved commit: every file of its directory and a note of where it came from, for review, so a team can use it as `./`; a workflow name or `--shipped` beside it, or a `--from` that names no remote workflow, is a usage error (10), and the folder is looked at before anything is fetched. The workflow cache it was fetched into is named in text and in `--json` (`cache`) |
| `workflow-cache list [--json]` / `workflow-cache prune --unused-days N [--json]` | The hash cache of remote workflows, its directory named in text and `--json`: each entry it holds - where it came from, its commit, its files and bytes, the refs whose newest resolution it is - and every file of its own that does not read as it writes it, ending incomplete (21) where one does not; and the removal of the entries no run used for N days (required, 0 or more), the resolutions that named them and the blobs no entry left holds, ending incomplete (21) where a file of its own does not read or the cache could not be named, and in the code of a file failure the harness met (16) where a file could not be removed, whatever else went unread; a record of the cache's the disk would not give ends either 16 |
| `list-agent-providers [--template] [--json]` | List the agent sections config.json declares: each provider, its keys' names in the order they are tried with whether the slot holds each - `present`, `missing`, or `present, not usable` with why and the command that mends it, never a value - its models and whether each is priced, the tiers, the clients and each web-search source's key; exit 0 whatever is missing; `--template` prints the sections as `init` writes them into a new config, to paste into an existing one (`help agent-clients`) |
| `queue [--json]` | Show this machine's dispatch queue: each class of unit - heavy legs, the shards of their tests and the heavy programs legs run whole (`process`), reasoning agents - its capacity, who holds and who waits, by tenant, the waiting units in the order served, each with its cost, the share its tenant is credited each round and its tenant's deficit. Heavy legs and shards are each granted their class's slots by deficit round-robin over their tenants (a local command's repository, whichever worktree or copy the leg works in): each round a waiting tenant is credited its weight times its run's priority (`priority` on a workflow, 1 where none), doubled for each whole period of `ageAfterMinutes` its unit has waited, and a unit starts once its tenant owes nothing, charged its cost as it starts - the median of the newest 10 times a unit of its name held its slot on this machine, 1 minute where none is kept - so a tenant with a burst of short arms never holds the machine against another's single long build, and a long unit - a WSL sweep, sent whole - leaves its tenant owing what it cost, paid back by its share each round, the faster once its next unit has waited past `ageAfterMinutes`. A unit granted a slot holds it to its end, and the first unit of the order that does not fit holds back every unit behind it until it fits. The agent class is shown with its capacity, and asked by no unit yet. Nothing is changed by looking; a machine shared by several users is not seen whole - each user's queue is their own |
| `delete-orchestrator <o> [--delete-evidence]` | Delete an orchestrator once no agent of it stands in the way - a live one that only reads goes with it, its tree removed as `delete-agent` removes it - and nothing else is left below its directory under the worktrees root - no worktree, and no directory with a `.git` of its own, each named and refused (13) until then; a link at its agents' directory, or at an agent's in it, is no agent, wherever it leads - another orchestrator's agent among it - and nothing it leads to is listed, read, counted or swept: it goes as itself, named among what went - while every command on one agent by its name and `resume-orchestrator` refuse it (13), naming it and where it leads, nothing read, written or run through it, as a run naming its next agent does one at the agents' directory or at the name it would give (one at another agent's name keeps that name) - and a link at its own directory under `.orchestrators` refuses it (13), saying where it leads, before anything is read, marked or swept, nothing changed; its agents' evidence, transcripts, steps and sessions, and the run's own steps and report (`report.md`, `report.json`), go only with `--delete-evidence`; what its agents downloaded stays in `.downloads/<o>/`, named - an agent's folder that holds no `agent.json` names no agent and goes with the orchestrator, said - never each step's `children/`, the records of what its children lead, which the sweep reads, save one the sweep would leave as it is, nothing it names ended from here (one that does not read, one whose owner is another system's or machine's, one this system ends nothing of), read without acting before any session is ended, which goes only with `--delete-evidence`, refused (13) naming each until then and said among what went with it; once it passes every refusal it marks the run as being deleted before anything goes - its reading agents' trees included - in a file beside the record, `agent.json.deleting`, which it removes after the record and no released build reads, the record keeping its shape - so the run reads as gone to every command from then on - passed over by a listing, a read or a write of it refused (13) as being deleted - and a deletion stopped part way - each reading agent's tree asked whatever stopped another's, what each said printed - leaves it so until run again, which finishes it, the evidence going as that deletion decided - a mark there that does not read is a deletion begun all the same, said naming it, whose finish asks every refusal a first deletion asks, each naming the mark and that, where no deletion of the run began, removing it reopens the run, the evidence going as its own `--delete-evidence` decides, and one that could not be read at all fails every command on the run, a listing of it by its name among them (16), nothing changed, while a listing of every run names it beside the others and a first graph sync seeds nothing from it; a record there that does not read, or could not be read at all, beside a mark is never read as being deleted: every command fails in the record's own code (13, or 16), nothing changed, naming the mark - and why, where it does not read either - and the way on, the mark's own failure (16) said beside the record's where the mark could not be read at all, whose way on lets this process read the mark first - mend the record, or, where the folder holds nothing but the two, remove it, and `delete-orchestrator` then finishes; nothing is written of it again once it is gone - a pause, a stop, an answer or an amendment that comes too late is refused (13), and a command ending over it keeps its answer and its code - but a refusal in the words of the run's own records (its definition, state, updates or questions, what is asked of its engine in `stop.json` or handed to it in its inbox; not a write's failure or an owner's), which is said as the run gone - and reads and names nothing of the run - no record, no advice, no log line, never the status, questions or spend of another made by its name - save where the run goes as the end writes its line, which is then said not taken; refused (13), nothing changed, while another command reads its codebase graph, and when run from inside a session or group a step of it left running, whose record would go with it |
| `check-root-litter` | Report files left loose at the root of the checkout, ignored ones included |
| `follow-submodules` | Record, on the branch checked out, the commit each submodule's pull request was merged as where a squash or a rebase made it another one, and push the branch |
| `write-anchor <id> --priority P --trigger TEXT` | Add an anchor: to the pending registry, or to done when closed |
| `set-anchor <id>` | Change an anchor; changing its status moves it between registries |
| `read-anchor <id>...` | Show anchors in full |
| `read-anchors` | List anchors, or check the registries with `--lint` |
| `check-anchor-balance` | Fail a change that creates more anchors than its work closes |
| `check-anchor-arms` | Hold anchor rows' claims about mutation arms to the mutation record |
| `check-anchor-citations` | Check every anchor cited in the declared roots resolves to a row |
| `fix-line-endings [--all \| --changed]` | Apply the line-ending policy `.gitattributes` declares; `--check` refuses instead |
| `check-ci-legs` | Report each CI leg, separating a real failure from a budget overrun, by the job and step names `ci` declares (`help ci`) |
| `read-ci-failures [--commit c \| --run n] [--json]`<br>`read-ci-failures --item <job>/<item>` | Say what a commit's red CI checks failed by, as they stand: how the checks stand, then each cause once: a failed test with its message, its place, how many rows of it and the jobs it failed in, and a job no test of which failed by its errors, the signal that ended it, or what its failed step said; each red job's log is kept whole in the tree. `--item` reads one failure whole; the three cannot be combined (`help ci`) |
| `legs [--legs a,b]` | Measure the hosts and show where each leg can run, or why it cannot |
| `install-missing-tools [--legs a,b] [--dry-run]` | Install or update what each configured leg's host is missing; `--dry-run` names each command and runs none |
| `prebuild --dry-run [--json]` | Say of each project whether the packages it needs are installed here, due - and why, with the command - or cannot be installed and what is in the way; it changes nothing |
| `update-tool [--wait] [--tool-path <directory>]` | Update this machine's installed DssHarness to the newest release, only while no other `dssharness` process runs here: refused naming each (13), or waited for with `--wait`; refused while another update changes the same directory (13, with `--wait` or not); on Windows run it from beside the installed tool, as above (`help legs`) |
| `sync` | Put a host's copy of this tree in step with it, deletions included: each worktree has a copy of its own, and a copy whose marker names another tree - a separate clone's sync into the main checkout's - is refused, naming that tree, while one checkout synced from Windows and from its WSL is one tree of one machine, told by its MachineGuid and never by a name; a copy a run works in, or another sync writes, is refused (13), naming its holder, nothing changed, for the sync holds each copy it writes as a run's legs do, its place held in the record of the system whose files the copy lies on, as that system spells it - from Windows a copy under `\\wsl$` or `\\wsl.localhost` in the record its WSL distribution keeps, asked through `wsl.exe` where that user's records live and which machine-id names it, from WSL a copy in the mount of a Windows drive in the record its Windows machine keeps - so Windows and its WSL holding one copy meet, one reached through a junction, a link, a short name or a drive letter standing for a folder or a share being the copy it leads to, and refused (13) naming the copy and why, nothing changed, where that record cannot be named; each write into a copy holds its place as it writes, so a worktree's deletion holding it refuses the sync (13) part way, naming the deletion, what was written before staying and no dry run seeing it, and on a disk with no room to record the place, where nothing holds it, the write goes on unheld, warned; a copy that cannot be made for what stands in its way - git not answering in the tree or failing on the copy (making it a repository, taking its history, its index), a link or something of the other kind in the copy, a tree spelling one place two ways the copy's file system finds as one - in case alone where it finds names in any case, or the two Unicode forms of a name where it takes them for one, as macOS does -, a copy not holding what was read - is refused (13) naming it, a refusal of a run's legs on it too, never their failure (20, a wrapped command's alone), a run's artifacts carried (`--artifact`) whose names a host's machine takes for others - a Linux `a\b.txt` on Windows - are refused (13) naming the first, every host asked before anything is written on any, a tree that moved while `sync` read it is refused (13) naming where it moved, while a run's legs on it are `inputs-moved` (3), and a pack of the tree's history the disk cannot hold where the harness writes it ends in the code of a file failure the harness met (16), naming the file, never git's; one that ends at a host - lost, refused, interrupted - still says what it did for the hosts before it, a carry's and a pull's alike; `--dry-run` lists what it would write and delete, and each directory it would rename to the tree's spelling, and exits as the sync would - 13 with each refusal of a host whose directory the harness did not create or whose deletions are over the bound, also where a later host ended the dry run, said after them, any other refusal ending it at that host as it ends the sync - but a copy a run works in, or another sync writes, asked of every host first, which ends it before any host is listed, naming each holder; `--pull <path>` instead brings a file back from it, or every file below a directory named with a `/` at its end (on Windows a `\` too), each path spelt plainly below the copy's root, name by name - one holding a `.`, `..` or empty name (`out//x.bin`), or naming the whole copy, refused (10) before any host is asked; two files of a pull that would land on one place - two spellings of a name the file system they land on finds as one, two hosts' `out/x.bin`, or one host's file `out/a` where another's `out/a/b.bin` needs a directory, or a path `--pull` names as a file where a host lists files below it - are refused (13) before any crosses, a host's own two first, each by whoever spelt it, while different files below two spellings of a directory all land; `--pull-by-host` lifts two hosts' clashes alone, landing each host's under its kind and name in the tree (`<kind>/<name>/<path>`: `ssh/pi/out/x.bin`, `wsl/pi/out/x.bin`), while a host's own two spellings of a name the file system finds as one, or a path named in another such spelling than its host lists it, stay refused; a path the copy cannot give - nothing there, a directory where a file is named or a file where a directory is, a link on the way where none is followed, a directory holding no file, a place the isolation hides, a file that changed while it was read - is refused (13) naming what stood in the way, never a failure (20) |
| `build [--legs a,b] [--time] [--keep-going]` | Build every selected leg, in its own variant-keyed build directory; `--keep-going` has each build go on past the units that fail to build, so a red leg names every one (`help legs`) |
| `test [--legs a,b] [--affected [ref]] [--time] [--set-up] [--keep-going] [--shards n [--shard i]] [--prove-shards]` | Build and test every selected leg, with a witness for each verdict; `--affected` runs only the tests what the checkout changed affects, since its branch left `ref` or the default branch (`help affected`); `--set-up` brings up the set-ups its test invocation names around each leg's work, on the machine that runs it, and down after (`help setups`), refused (13) while the tree's `.harness-config` differs from its HEAD, naming each file to commit or revert; `--shards` runs each leg's tests in that many processes at once, 1 to 64, and `--shard` that one of them alone, as each job of a CI matrix runs its own; `--prove-shards`, where the leg's invocation has a `shard` form of its own, runs its whole command too once its shards passed, and fails it where they did not run the same tests (`help shards`) |
| `run <runner> [--legs a,b] [--time] [--input name=value] [--set-up] [--keep-going]` | Run a predefined runner across the legs it declares - `--legs` naming among them where it names its own, any other refused (10) - giving its action's inputs values for this run - an input may declare a `kind` (`choice`, `integer`, `boolean`, `name`, `path`, `commit` or `list`, which also says what a run line's word naming it alone is filled with: a path as the whole absolute path in the leg's tree, a commit - its id or the start of one, read by the object's id alone, never a ref's name - as the full id of the one commit it begins, one the run is given resolved once in the tree the run is started in and every leg handed that id where every declaration of its name takes a commit (one another declaration takes as something else handed as given, each leg resolving it), a list's items each a word; a value of any kind but `choice` stands only as a word of its own, whole, after the name of a program that runs none of its words as code or as a command (never a batch file, which cmd runs reading its words again as code), each line judged on its words as they will run - a boolean whose word may be empty, or a list, never where git reads a word that chooses what it does (its subcommand, the action of its `submodule`, `bisect` or `hook`, any word of its `config`, the value of its `merge`, `pull` or `rebase` `-s`, its `cherry-pick` or `revert` `--strategy`, its `difftool` or `mergetool` `--tool`, or its `web--browse` `--browser`, `--tool` or `--config`) or tar its letters, or before it, which would move the words after it there, and no value there at all but a `choice`'s or a `boolean`'s none of whose words, the person's own, runs code there, and a program word the runner's `.env` fills judged as the program its value names (`{PY}` naming python is python) - by this machine's `.env` as it stands when an agent's leg tools are offered, which offer no inputs of a runner so refused, and before a run places a leg this machine runs, and again as each leg's run starts by the `.env` of the machine that runs it - never the program, inside a longer word, in a `workingDirectory`, or in an action whose `harness/read-inputs` step hands it to a line running such a program - and a file placing one otherwise is refused when it is read; an agent's `run_runner` call gives a value only to an input that declares one, as a typed value by the input's name - a number, `true` or `false` and a list's items as JSON writes them, reaching the run as the text `--input` gives, a whole number as its plain digits (`7.0` and `1e2` as `7` and `100`), an integer's most the most a long holds where it declares none, a file whose integer takes at least more than that and declares no `maximum` refused when it is read (12) - its schema typing each name by the kinds the runners declaring it give it), a `pattern` its whole value must match and, for a list of no kind, a `separator` with `minItems`/`maxItems`, and a value that fails them, a commit the leg's tree does not hold, a path declared `exists` it does not hold, or a required input with none, is refused (10) before a heavy leg waits for its slot - before any leg is placed where this machine holds the values, by the WSL distribution or ssh host whose values they are where it does not - as is everything else the runner would refuse before its first step that does not wait on the leg's build (its steps, the names its lines hold, the programs they start, an action's working space git does not ignore) of a leg whose work would start - one whose isolation is refused, or whose developer environment will not set up, ends with its own line, never checked; `--set-up` brings up the set-ups the runner and its run checks' runners name around each leg's work, and down after (`help setups`), refused (13) while the tree's `.harness-config` differs from its HEAD, naming each file to commit or revert. A run check's runner writes over nothing it judges: its logs are kept in `<leg>/checks/<runner>/` of the run's directory and what its steps `persist` in `{runArtifacts}/<leg>/checks/<runner>/<step>/`, where up to 0.7.2 it was kept among the leg's own, in `{runArtifacts}/<leg>/<step>/`. A run line names what only the tool knows of a leg - its build directory, the file its build makes, and the compiler its build identified, `{compiler_C}` or `{compiler_CXX}`, which is gcc on one leg and cl on another - and a step naming one of those has its leg built first (`help runners`) |
| `check-mutations [--legs a,b] [--arms a,b] [--self-test] [--list] [--pending]` | Prove each selected leg's tests can fail: in worker copies of its tree, mutate each arm the registry declares, build it, witness every object depending on the site rebuilt, run its test binary whole and judge what reddened; `--self-test` sweeps the fixture the tool carries instead, through each leg's toolchain; `--list` says, without sweeping, each arm's last verdict on each leg and whether anything it was judged on has moved - of what a test binary reads at run time, only the files `mutations.runReads` names for its runner; `--pending` sweeps only the arms with no passed that still holds, and with nothing pending passes, sweeping nothing (`help mutations`) |
| `prove-affected-tests [--legs a,b] [--arms a,b] [--json]` | Prove that the tests a work item's changes select miss none its changes break: for each selected leg and each arm of the registry, make the arm's change in the leg's own copy, select its tests as a run's test step selects an item's - the codebase graph's view of the copy, the walk, the leg's runner choosing among what it lists - run them, then every test, and judge whether every test the arm reddened ran in the selection, each held to what ran by the names its runner lists it by - never its name alone, which two files may share. An arm whose selection ran the leg whole, or whose whole run's reds are not all seen - a report not read whole, a crash, a failure no test names, a hook's - is unjudged, saying why. A miss names each such test with where the graph knows it and what the change reached, with the walk's path; the leg's line carries each arm's proof, each note on the walk's paths that widened its selection (where a delegate went that the graph cannot follow) and the seconds of both runs, and its records keep the proof's own graph, each arm's sides, ask and runs. An arm only this command reads leaves out its target, runner, cases and diag, and runs nowhere else; a leg another machine runs is proved there, in a copy of the leg's own as `check-mutations` sweeps one, its arms' proofs on its line here and their records kept there; asked for `--json`, the leg ledger on every exit, each leg's line carrying its arms' proofs, holding no leg where it stops before one has a line (`help prove-affected-tests`) |
| `read-run-state <run> [--legs a,b] [--hosts] [--json]`<br>`read-run-state <run> --raw run\|log\|affected [--legs a,b] [--phase <leg>/<phase>] [--hosts] [--from <next>] [--lines n] [--json]` | Read what a `build`, `test`, `run` or `check-mutations` run is doing, or what it came to, while it runs and after, typed in the tree that ran it: each leg's state and verdict, and how long its machine held it back before it was let start, by what it waited on; its tests passed, failed, skipped and in all, those running now and for how long; each running or failed phase with the last line it printed and its log. A count or a time nothing tells is said untold, with why, and never 0; the tool adds nothing to a test command, and `help verdicts` says what makes a runner print each test. `--raw` answers the run's own record, `run.jsonl`, or a phase's log as written, or the tests each leg chose for its changes ([Only the tests you affected](#only-the-tests-you-affected)), and where to read on from. A control character a log holds is shown as its escape, never handed to the terminal; `--json` holds it as it is. A leg a host ran is told by its line here, and by what the host keeps with `--hosts`, which asks each such host; one that does not answer leaves the rest told, exit 15, and one that answers why it tells nothing leaves it told in its own words and code. It changes nothing, and exits 0 whatever the run came to |
| `stop-run <run> [--now] [--json]` | Stop a `build`, `test`, `run` or `check-mutations` run from another terminal, typed in the tree that ran it: asked of its dispatcher, which stops every leg where it stands as an interrupt does and writes its ledger, and waited for while it lives, said every five minutes. It then says how far each leg it left had come: how long its tests ran, how many had ended, which were red by then and where the log is - of a leg on a host too, whose log is brought back once it has ended there. That is no verdict: such a leg is left unfinished, and counts nowhere as passed. A run is said stopped only where its dispatcher took the stop, and said not known (16) where the record of that cannot be read; what it is doing, or what it came to, `read-run-state` reads; `--now` ends the dispatcher's process where it stands, with all it started - only on this machine, and only the process its owner file names by its start. On Windows a dispatcher that ends in any way, a kill among them, ends its local legs with it |
| `query-codebase-graph [<run>] (--uses <name>... [--also <name>...] \| --find <query> \| --node <symbol> \| --related <symbol> --relation <relation> [--depth <n>] \| --outline [<path, directory or symbol>] \| --around <symbol> \| --impact <symbol> \| --body <symbol>... \| --sites <data>) [--path <path>] [--page <n>] [--agent <agent>] [--json]` | Ask a codebase graph by hand: with no run the checkout's own, kept in its `.harness-config/graph/` and synced before it answers ([The codebase graph on any checkout](#the-codebase-graph-on-any-checkout)), or with one that run's, the base or an agent's view. It runs one of the `graph` tool's read operations, printing the answer an agent would be given - each node with its handle and `path:start-end #hash` (a declaration only generated code declares that something names or that runs code of the repository's, a C# type or member a generator wrote, a node of the kind `generated` in no file, named by its assembly and its compiler's id of it, which each reference to it leads to, a written override of it (`overrides`) among them, and which leads to each written member that answers it (`dispatches`), each only generated code declares (`calls`, to a node of that kind too) and what its own code names, said once by its own project), in pages of whole entries with any page asked by `--page`; `--outline` of a directory gives every file under it, a section for each directory, each file with the language that read it, its lines, whether it is a test and what it tests, and its top declarations; `--around` gives a node's place - what it is declared in (its file, namespace and type), its siblings, its members, the declarations just before and after it, its callers and callees; `--impact` gives what a change of a node reaches - what calls or makes it at every distance, what reads, writes or names it, what it overrides and what overrides it, its implementations, dispatchers and derived types, what reads, imports or takes in a file, and every test that reaches any of them, of a type with what reaches each member it declares, each with the path it reaches by, by the walk the change-first pack leads with; `--node` gives what names a node by its references - how many, by project, then each line with its code, by file and by the declaration that makes it - and what it names and is built on by kind; `--related` gives one relation of them so, one hop off, and follows any relation of `help codebase-graph`, `bases`, `overrides`, `overriddenBy`, `dispatchers`, `users`, `uses`, `readers`, `reads`, `parts` and `tested` among them, to any depth - what calls, uses, names or tests a member it overrides, an interface's member it answers or a member a type declares listed with its callers, users, references and tests, each line ending `| through` and that member; `--node` and `--related` take a declaration outside the repository too, by its name (`System.IO.Directory.EnumerateFiles`, `msvcrt.getwch`); `--sites` joins every place that decides a datum - a symbol by its handle, its id, a `path:line` or a name, a key path (dotted - a name holding a dot or a bracket quoted in brackets, `Logging.LogLevel["Microsoft.AspNetCore"]` or `Logging.LogLevel['Microsoft.AspNetCore']`, or with its names' own dots as they are, asking of every key it may mean - or as .NET's configuration writes one: `Payments:TimeoutSeconds`, `Payments__TimeoutSeconds`), a rule's selector or a quoted value asked by its value alone: what defines, calls, uses, makes, references, inherits, implements or overrides it, every literal that holds it and every key it names, each place one card saying every way it decides, its lines beneath it on the page it stands on, grouped by file kind and tier - with every file the graph does not answer of it searched by text (not held, held unread, its extract no longer held, unsure, outlined, holding a reference of its name bound to nothing, every file for a quoted value), the coverage lines that say so, and one line that names what the languages of its files do not see (`help codebase-graph-languages` says each), none of a language it shows nothing of - or with `--json` the same in one document holding the digest of the graph answered from, the directory it is kept in (`graphDirectory`), the page, the pages, the total and the page's entries. Each call counts its page on the graph as it stands and keeps nothing, so a script reading page after page compares the digest. A run's graph is read only: no sync - but of an agent's view left standing on a base that is gone, made again by the workflow as the run froze it and the agent's worktree, or refused (13) naming which of the two is not there or does not read -, no gate, nothing else written but an extract found that does not read, taken out and said, which the graph's next sync makes again - or said with why it could not be taken out, and marked for the graph's next sync to make again where the mark could be written (said why where it could not), as a stop (Ctrl+C) leaves it where its take-out waits while another program holds its file, each wait told - and its name among the graph's syncs under way while it reads, so no sync's sweep takes out what it reads; a view not made yet is said and the base answered; `--page` and `--depth` are whole numbers as JSON writes them (`2.0` is page 2), held as whole numbers and to the `graph` tool's bounds, `--relation` to its choices, `--path` to the operations that read one, and `--relation` and `--depth` to `--related`, which needs `--relation`, in the words an agent's call meets (`$.page: 3000000000 is more than 2147483647, the most it may be`, `$.page: "abc" is not an integer`, `$.relation: "siblings" is not one of "callers", ...`, `op 'related' needs relation: ...`, `op 'node' does not read depth: ...`), a usage error (10); 13 where the run has no graph |
| `query-codebase-graph --serve` | Serve the checkout's own codebase graph to your own agent as an MCP server over standard input and output: `graph`, with the read operations above, and beside it `free_disk_list` and `free_disk_delete` ([Freeing the disk](#freeing-the-disk); [The codebase graph on any checkout](#the-codebase-graph-on-any-checkout)) |
| `clean [--legs a,b] [--dry-run] [--gone-copies]` | Remove each selected leg's build directory, the mutation workers its sweeps and self-tests keep in its tree, and the copies of its tree it works in (`.legs`), wherever the leg runs, so a full disk can be freed; `--dry-run` says what each holds and exits as the clean would; `--gone-copies` removes only the copies hosts keep of worktrees gone from this machine, told by the tree this machine's record names and never by name - a worktree here bearing a gone one's name, a live agent's among them, keeps its own, and a tree that cannot be looked at is never taken for gone, its copies kept recorded and refused - each measured and removed at the path that record names, on every host that record names one on, whether or not a leg runs there, a line for each host (`--legs` narrows it to the hosts the selected legs can run on; a host that cannot be reached keeps its copies recorded for a later clean) (`help space`) |
| `free-disk [<folder>...] [--machines here\|all\|<host>,...] [--older-than <days>] [--keep <repository>] [--unkeep <repository>] [--listing <listing> --delete <id>,...] [--json]` | List what this machine's repositories hold that can go - records of runs that are over, builds, copies, worktrees, orchestrators whose run is done, graphs, what a build left that git ignores - each with its size, its last use and whether it is recommended, and at a terminal delete what you choose, after one `yes` to the total. What something holds, work not committed, and a run a resume goes on with cannot be chosen; a repository you `--keep` is listed and never recommended. With nobody at a terminal it lists alone, and `--delete` takes the ids `--json` gave ([Freeing the disk](#freeing-the-disk)) |
| `up <name> [--input name=value] [--json]` | Bring a set-up up on this machine: run the `up` commands `setUp` declares for it, in turn, each at the root of the tree or at its own `workingDirectory` - each a list of words, its program and then its arguments, with no shell (`["docker", "compose", "up", "-d"]`), or an object of `command`, `workingDirectory` and `env` (`{ "command": ["./seed.sh"], "workingDirectory": "e2e" }`), or a list of such commands, each run once the one before it exited 0; a command per platform where they differ; its declared inputs filled in with what `--input` gives over their defaults (`help setups`); a command that cannot start (14), is not let start (7) or is stopped (130) ends the commands with that code, naming it, each command that ran before it - what those brought up stays up - and each not run; a line of it that cannot be written - its own, or one a command of it prints, once that command has ended - ends it there, with that failure's code, `16` where the output failed, for one line or several; each such line of that command's said with it, a place first; a command whose own output could be read no more ends it there with `3`, unmeasured - the code every command shares (`help exit-codes`) - what ran said; a command whose process slot cannot be given back, or a line of which met a place this tool cannot see past once it ended, ends it there too, said by how it exited and then what was met - where it exited `0`, with the code of what was met, `13` for such a place, `70` for a defect of this tool's; where it exited otherwise, `20`, a place among what was met included - `70` where what was met holds a defect of this tool's - what was met said after it; with `--json`, on every exit, each command that ran - `command`, its words as a list, `exitCode` (`null` where it was stopped before it exited), `durationSeconds` - under `ran`, and the words of each not run under `notRun`, where the commands stopped, or a line could not be written or a slot given back, after the `exitCode` and `summary` that say why, and a refusal with every member there, holding nothing |
| `down <name> [--input name=value] [--json]` | Bring a set-up down: run its `down` commands there, with the values it was brought up with; refused (13) while a leg of a run on this machine still uses it in that tree - in any of the repository's, for one the machine shares - whose last leg brings it down; a line of it that cannot be written, or a process slot a command of it held that cannot be given back, leaves none of its commands unrun: each such is said, with why, after what ran, a place first, the code `16` where every command exited `0` - `13` where a place this tool cannot see past kept it from being written or given back, `70` where a defect of this tool's is among them whatever the commands came to - and `--json` with that `exitCode` and `summary` first; a command whose own output could be read no more ends it there with `3`, unmeasured - the code every command shares (`help exit-codes`) - what ran said, what bringing it down had met said after it, `13` where that holds a place this tool cannot see past |
| `host-exec --ssh <name> \| --wsl [<distro>] -- <command>` | Run a DssHarness command on an ssh host or in a WSL distribution |
| `help [topic]` | Explain exit codes, configuration, legs, disk space, heavy-leg admission, shards, affected tests, worktrees, orchestrators, workflows, the codebase graph and each language it reads, the web search, agent clients, anchors, layout, secrets, tools, runners, set-ups, verdicts, mutation testing and CI legs |

Every command takes `-C, --directory <dir>` and `-v, --verbose`; a `--directory` that is not there is a usage error (10), and one that could not be looked at - under a parent this user may not search - ends 16, never said not to exist; one whose way holds a link that cannot be told past a place is refused (13) naming it, and a current directory that cannot be read - a shell standing in a directory since removed - ends 16, each stopping the command as any problem with its directory does, the zip `--output-logs` asks for written; it is read only for a path relative to it: a whole `--directory` runs the command and a whole `--output-logs` is held wherever the shell stands. No command reads a file of words: a word that begins with `@` is that word.

Zero means every selected leg reached a verdict and none failed. A run where nothing failed but
some leg never reported, or left a set-up it brought up running, exits `21` and names those legs: a leg that did no work proves nothing
about the code, so it is never counted among the legs that passed. What a leg's work raised is read as a command's end
is: a configuration that does not load ends the run `12` in its own words, and a place made for the run that was
removed as it worked ends it `13` - never a leg `poisoned`, each other leg's line kept, and `70` where another leg's
line is poisoned and nothing stopped the run, the refusal said beside it - and a full disk, a denied
path or a closed pipe the harness met as it worked, which ends a command `16`, leaves the leg `file-failed` in its own
words, and a run it decides exits `16` - never `failed`, which is the wrapped command's. The harness's own memory running
out ends either so too: `16` says the harness could not do its work on this machine, and a program it ran that ran out of
memory failed (`20`). A command that changes an
orchestrator or an agent exits `21` too when it stops part way - an agent closed and its worktree
not yet removed, a fold or a hand-over half written, a move of an agent's base half made, an
orchestrator half deleted; run again, it finishes. Where what stopped an agent's verb or a deletion part way is a place the
harness cannot look into, it exits `13` instead, naming the place, beside the same lines: what was written and how to
finish it. Without `--apply`, `refresh-agent`,
`rebase-agent`, `fold-agent` and `delete-agent` are dry runs, and a dry run exits as its `--apply`
would: `0` only when that `--apply` would go through, `10` where its arguments are a usage error,
which that `--apply` answers before it takes anything, `13` where it would be refused - a consent
nobody gave, or a run holding what the `--apply` needs, included - and `21` where a deletion's
`--apply` would go as far as the removal and leave it unfinished, over a copy a run or a sweep
holds, files another program holds open, copies kept in the worktree it cannot remove as they stand,
or anything else known now that would stop that removal. Deleting an agent that only reads, or a live
one whose worktree is gone and of which no transcript is found to keep,
writes nothing before its tree's removal, so a removal that is refused or fails ends that deletion,
dry run and `--apply` alike, in the removal's own code - `13` for a commit nothing else holds, a lock on
git's record of a tree gone already or a file where the tree would be, and, where nothing of that is in
the way, for a copy a run holds or files another program holds open, whose request is still `sound`: wait,
for the holder `heldNow` names or the program its lines speak of. A run holding a tree the
`--apply` takes, or a host's copy of the worktree, is named on a `held now:` line, and one holding
a leg copy or a mutation worker kept in the worktree in that copy's own words; `--json` answers
with one document whose `request` member says what is wanted of you - `sound` (nothing; wait
where `heldNow` names a holder, or its lines a file held open), `needs-consent` or `refused`, null
where what it weighs, or what stops its removal, could not be read - a sound request over a lock file, or a
record of the copies hosts keep, that cannot be read standing as that failure has it, dry run and `--apply`
alike, and so does one whose weighing could not be read under its `--apply`'s hold over a lock file that cannot be
read: `refused` for `13`, null for `16` - and beside a run holding a tree that `--apply` takes a request is `sound`, a
wait, only where that run is the one thing in the way: one whose weighing could not be read, or whose removal would also
stop for what no waiting changes, is `refused`, and one that needs a consent or is refused keeps its own, while their
`--apply`, which weighs nothing at a hold it cannot take, answers `sound`, the wait; a request refused for itself
before the hold, as a closed agent's whose directory is no git worktree any more is, stays `refused`, its `--apply`
alike - and whose `heldNow` holds each
holder, those copies' among them - a deletion's `--apply` whose removal stopped too, whatever stopped it -
empty where all of it was asked and nobody holds, and null where nobody is named and a part of it could not be told -
the lock file, a tree an entry of it names whose way cannot be told, the record of the copies hosts keep, a copy kept in
the worktree - which `heldUnread` says, beside the
holders where some are named, or was asked of nobody, as by a deletion's `--apply` refused before its removal. The document of an `--apply` a host answered that a sweep or a run there
holds its copy, or one kept in it, names that holder in `heldNow` too. Beside them `needs` names each consent the request lacks
(`fold-new-rows`, `fold-lost-rows`, `fold-over-cells`, `fold-two-changes`), `refusals` each reason
it is refused for (`conflict` where a path both trees changed has a merge that conflicts, `other`
for anything else), `folded` what a fold's `--apply` wrote, merged, handed and applied, and `planned` what the
verb's plan names - what a rebase takes and keeps, a refresh or a fold hands, each merges, a fold writes and deletes,
the registry files its rows change and the rows it applies - and what each consent it lacks and each conflict it meets
is about. A refresh or a rebase over a path both trees changed whose merge is clean lacks `--merge` as a fold does. An
`--apply` refused at its hold answers the same document with the run it met in `heldNow`: `sound`, a wait,
save one refused for itself before the hold, `refused` in its own words beside that run, nothing to wait for. One whose lock file does not read answers it as a sound request's dry run does, since nothing it weighs
under its hold - a consent it lacks among them - was weighed: the lock's own code, `heldNow`
null, `heldUnread` the lock - a deletion's the record of the copies hosts keep too, where that does not read either,
but a closed agent's whose directory is no git worktree any more, which never reaches its removal -
`request` as that failure has it, but `refused` where the request was refused for itself before the hold, as that
closed agent's is; a lock file that reads but cannot be written, or a claim on it that cannot be made or
is left - alone or beside a lock that does not read - ends the `--apply` in its own code and words, and a tree an
entry of it names whose way cannot be told ends its dry run and its `--apply` alike in its own where that `--apply` meets
it, at its hold - one past a place this tool cannot see past refused in that place's words and remedy, named once - a dry
run whose `--apply` refuses before its hold keeping that refusal's code, a line naming it, an `--apply` whose take could
not read the lock answering it as that dry run does once the lock reads again, and a deletion whose removal stopped saying
it after what stopped it; one in a lock its `--apply` takes only as it removes a copy kept in the worktree - that copy's
own, or the record of the places of hosts' copies - or in this machine's record of the holds on hosts' copies, damaged or
not to be read alike, which its hold never opens, or in the repository's where the `--apply` takes no tree
there, as a reading agent's whose tree is gone, is said as met at that removal - the last two as who holds the copies
hosts keep of it - and stops it as anything else known now would, a held copy, or files another program holds, being no wait beside it; of the locks that met one, the one met at the hold
decides, said in the summary - or, where the `--apply` refuses before its hold, on a line, that refusal's code and summary
kept - each other on a line of its own, else the first met at the removal, each on a line of its own. What an `--apply` refuses before it takes anything - a usage error, an agent that is not whole
or cannot be folded, what a refresh or a rebase weighs before its hold, which git worktree a closed
agent's is - its dry run answers in that refusal's own code over a lock file that cannot be read,
naming it all the same. Either way a dry run still prints all it weighed.
`dssharness help orchestrators` explains seeding, rebasing, folding and deleting agents, and the five verbs of a run.

A run's session - `run-orchestrator`, `resume-orchestrator`, `answer-orchestrator` - takes its terminal's interrupts
itself: the first Ctrl+C (off Windows, SIGTERM or a hang-up as well) asks the safe pause - each agent still at work is asked for its
handoff in its own conversation and answers within the workflow's `handoffSeconds` (180 where it says none), one that has
answered already left to that answer and one that has not by then ended, its step recorded stopped whether its runner ends
or not, the machine steps finish, then the run is paused - and starts no clock of its own; the
second stops the run where it stands: a step whose runner has answered is recorded stopped whatever it answered, that
answer read - what it chose and named kept, or said kept nowhere - and runs again at the resume, a step whose runner
does not end within 90 s is recorded stopped all the same, and the command ends within 120 s whatever is left - the
engine's 90 s and 30 s to write the end - which `resume-orchestrator` goes on from; given `--output-logs`, it then writes
the zip before it ends, with no bound of its own, for as long as packing the run's records takes, the run in it as the
engine left it then. Every session names each record it wrote, in text and in `--json`, and one that ends in order
writes the run's report (`report.md`, `report.json`) - one that cannot be written is said after the end's words, an end
done then failed in that failure's own code (`16` where a file failed) or, where the write met a place, refused (`13`) - as
is an end a place brought about - and any other end keeping its own code; a refusal inside it leaves the last session's - save a session a
defect ends, raised unanswered (logged where the session's work met it), and one a cancellation ends where it stands,
raised unanswered and unlogged.

Given `--output-logs <file>` - and only then: no configuration key asks for it - each of the three writes one zip at
`<file>`, read from the directory the shell stands in, holding everything needed to understand the run and to put right
what it met: `run/`, the run's whole directory with its folders kept; `config.json`, the configuration the run was read
with; and `manifest.json`, the place to start reading - what was run and the command line, the build and the system, how
the command ended and why, the run's state and open questions, the command's own output, every entry with its size, and
what was left out and why. It is rewritten whole at every end - done, failed, paused, stopped, refused before a run was
reached or after, a failure the command caught - through a file beside it, so a resumed run's zip holds the whole run,
and it is named in the text (`outputLogs: <file>`) and in `--json` (`records.outputLogs`). Links and junctions, never
followed, key stores and dotenv files - each copy of one the run keeps by its digest among them - each such copy no
readable record names (one an agent was handed that no seed of it that reads names, a side of a change), the run's `temp/`, a reporter's and an analyst's Claude Code temp in its call's directory (`asks/*/claude-tmp/`, `analysis/*/claude-tmp/`), the codebase graph's caches and each agent's worktree are left
out, and every byte is held to the mask this command built as it read the configuration, and those its own sessions kept the run's records through - the configuration's
secrets the key slot answers, each web-search key a step was given in every form it is sent in, and each gh login token a
step came to hold - never built again at the end, each secret masked as itself, as JSON, an address, XML, Base64 and a shell's quotes write it, and as the UTF-8 and UTF-16 bytes of each. A
resumed run's zip is masked by this command's masks alone: an earlier session's records were masked as they were
written, but a file it kept as it came - an agent's transcript, say - may hold a secret since rotated out of the slot or
taken out of the configuration, for nothing derived from a secret is kept from one session to the next. Where no mask
could be built - the key slot does not read, the configuration's providers do not resolve - every place the run's
layout marks as holding what no mask was applied to is left out, each named, and so is the command's output in `manifest.json`: `logs/` (each agent's
transcripts, and what each command answered), `children/`, `work/`,
`plans/`, `inputs/`, `artifacts/`, `committed/` (each commit's `.harness-config` the leg tools read), `remote-workflows/`,
the `contents/` of `changes/` (both sides of what agents
changed), each agent's `shared/`, `rows/`, `evidence/` and `sessions/`, and in each step's directory, each advice's,
ask's and analysis's, the red legs' and CI jobs' `logs/`, a leg tool call's `logs/`, `handed/`, a side agent's `work/` and
`sessions/`, and the continuation record in `tool-results/` - and every record the values you gave with
`--input`, or your words, may stand in as given: `flow.json`, `steps.jsonl`, `events.jsonl`, `workflow.json`, `workflow-plan.jsonl`, `questions.jsonl`,
`updates.jsonl`, `notes.jsonl`, `inbox.json`, `pre-existing-issues.jsonl`, `report.md` and `report.json` (and the `steps.json`, `events.json`, `questions.json`, `updates.json` and `pre-existing-issues.json` a release up to 0.7.2 kept), and in each step's directory `step.json`, `output.json` (on one line), `ledger.json`, `told.jsonl`, `commit-message.txt`, `pull-request-body.md` and an ask's `ask.json`. This release masks what you type - an
amendment, an answer's text, an idea - before the run keeps it, and says so where no mask could be built. A path that
is a directory, inside `.orchestrators/`, inside the repository's main checkout or one of its agents'
trees where that tree does not ignore it - it would be
handed to the run's agents as uncommitted state - or below a file is refused (13) before anything runs; one no file can
be at - text the platform cannot express, a name the system takes no file by, a link on its way that leads round, found
by the harness's own walk of the links on every system - is a usage error (10), as for every option naming a file; one whose way
could not be looked at or whose directory could not be made ends in the code of a file failure the harness met (16), and
one git could not say a tree holds unignored in the code of what git met, nothing started either.

`--time` pulls each phase's own timing marks out of its output, using `buildTimingRegex`,
`testTimingRegex` or `runTimingRegex`, and prints them under the ledger as a `TIMINGS` block naming
the leg and phase that reported each one. `host-exec` needs no `--time` of its own: everything after
`--` is the command run on the host, so `host-exec --ssh vps -- test --legs a,b --time` asks for it
there.

A leg whose build failed names each unit it failed to build - by its source, as ninja's manifest names
the source a failed step compiles, or by the target make says failed - counts them on its line, lists
them under the ledger, and carries them in `--json` as `failedUnits`. Only the build's own steps are
units: a build nested in one of them, an external project's, is that step's unit, never its own lines;
a failing line ninja wrote that cannot be told the build's own or a nested build's - every one, where
`NINJA_STATUS` spells its status otherwise - is counted on the line as perhaps a unit of its own,
never read as clean, and `check-mutations` judges an arm's build by the same reading, a nested build's
lines alone left out; make's lines are read by their structure, in any language - French's space
before a colon and Simplified Chinese's full-width colon among them - and whatever signal ended a
step. Where which units failed is not read - MSBuild's, dotnet's and dart's output is not, nor one in
which no line of the build's own named a failed unit - the line says so, never that none failed.
ninja and make stop at their first failures, so a build of theirs says that every unit it never
reached was not built, and how many of the steps it had to run it ran where ninja's status says it -
not where a step in the console pool that did not fail, whose end ninja writes no status for, may
have ended after the last, nor where samurai's last status is a console step's start before the last
step it planned, for samurai counts each step as it starts and writes no status for one it starts
while that runs. `--keep-going`,
on `build`,
`test` and `run` - and `keepGoing` on a workflow's `build`, `test` and `run` steps - has each leg's
build go on past its failing units: ninja is given `-k 0` and make `-k`, MSBuild, dotnet and dart go
on by themselves and are given nothing, and a leg whose toolchain names no generator, or one no way is
known for - NMake's and Xcode's - is refused (13) before anything runs, as is the option on a run that
builds none of its legs (10); a leg built in a copy whose configuration gives its tool no way is
refused before its build starts (13). Whether a tool went on is read from what its build ran with, and
a ninja told to go on that never said it ended its build - a failed step, ninja's or samurai's, is no
such word - was stopped from outside. `dssharness help
legs` lists each generator's way.

A leg whose tests failed names every test its run reported red, however many - by its name, with the
unit of the leg's listing that holds it and the shard that ran it where its tests ran in shards or
were chosen - lists them under the ledger, but for those its digest has named there, which are counted, and carries them in `--json` as `red`, with `unknown`
saying why which tests are red is not known, or not all of it, where it is not: its tests write no
report of each test the harness reads, a report could not be read whole, a shard did not report
a unit it was dealt whole, a report names a failure by no test its runner can be given - as
Mocha's for a hook that threw - which is no red test, or a process, a shard or the whole command
failed though its reports name no red test, so its failure is none of their tests'. A test is red where its report says it failed, errored, timed out or
crashed, by the rule the digest reads that form's failures by where it reads them, so the digest's
first failures are among them; the digest keeps every failure for a reader, and this list cuts none either.

Where a process, a shard or the whole command failed and its reports name red tests, `red` carries
`beyond` - the part, and why, and `shown` where how it ended or what it reported shows it - where its run may have failed beyond them. Only the runner's own
strategy says that failure is theirs alone, by what the runner itself defines, read of that run
where the runner reads it, and anything unread leaves it untold, naming what: pytest, by its exit
code 1 where its header names a final release from 9.0.0 through 9.2,
it was started as pytest itself, its reports hold an outcome of each test it collected and nothing
stopped it early, and its run loads no plugin beyond pytest's own - its header names none, no `-p`
loads one on its command line, in `PYTEST_ADDOPTS` or in its configuration file's `addopts`, a file
of arguments (`@`) among them, `PYTEST_PLUGINS` is not set, no test module or package's
`__init__.py` it may import binds `pytest_plugins`, and no `conftest.py` it may load for its tests -
one in each directory up to its root directory from each path it is given, and each below a
directory it is given, ignored or not, but in a directory pytest passes by - binds `pytest_plugins`
or a hook at its top, by a statement that says it; Microsoft.Testing.Platform, by `dotnet test` ending 2, which
it ends with only where each application that failed ended 2, where each test it was dealt reported
an outcome - a leg run as one process lists none - nothing its applications read - their command
line, their configuration file, their variables, their project's own - asks for a least count of
tests, coverage or a deadline, and their builds register no extension but those shown unable to end
a session, read of the entry point a build generates and never of a project's own, as the build
said it before the tests started - a test failed ends it 2 before it asks of any of those;
VSTest, by `dotnet test` ending 1 where each test it was dealt reported an outcome - a leg run as one
process lists none -, each test project it started wrote a TRX, each of them that
says its run failed holds a red test, none names an error beside its tests - a clean-up that threw, a
host that died - and MSBuild printed none; `dart
test` and `flutter test`, by their exit code 1 where the JSON report their command has them write to
a file ends by saying that every test ended and one did not pass, of the releases whose code was
read, Flutter given nothing that collects coverage;
jasmine, by its exit code 3 where the reporter it is given named no failure outside a spec;
unittest, by its exit code 1 where the report of the program it is started as was written;
Catch2, by its exit code 42 where its own XML report was written by a release whose code was read;
Boost.Test, by its exit code 201 where its XML report counts no failed check outside a test;
mocha, by its exit code where that is as many failures as its JSON report counts;
Playwright, by its exit code 1 where its JSON report names no error outside a test and counts no
flaky one;
PHPUnit, by its exit codes 1 and 2 where it counts at its end nothing but tests, assertions, errors
and failures, as many as its report.
A red read back that names red tests and not `told`, which every line this release writes holds, is read
as one whose run may have failed beyond them.
Every other runner leaves it untold, naming why - jest's
and vitest's reports say one success, false wherever a test failed - and `dssharness help legs`
lists which runners say it and how. A leg whose run may have failed beyond its named tests is never
held as red before a work item's changes.

A leg's red tests can be run again, to tell who broke them: the leg lists its tests on its own build
and runs only the units that hold them, each found by the names its runner lists a test its report
named by - one no unit holds is absent, never given to the runner - or runs whole where no strategy
serves its runner. Where nothing names a red test of it, the leg itself is the one red test, and it
runs again as the run that found it red ran it, never more, so a red elsewhere in the leg never
stands for it: the units that run chose, by their names, and those it listed under a filter as a
person wrote it under that filter again - none of its tests where none of them is listed now - or
under the filter it was given, or whole where it ran whole. Its line says how each
came out - passed, red, skipped, absent or unreported - beneath the ledger and in `--json` as `again`.

A leg whose tests ran under a filter given their runner as written keeps, whatever it came to, every
test its reports named, each once by its name, and why they may not be every test it ran - a bound
stopped its run, naming the bound, for what it had still to run went unreported; its tests write no
report the harness reads, a report could not be read whole, a shard did not report what it was dealt
or ran elsewhere, its run failed though its reports name no red test or may have failed beyond its red
tests - a crash of its tests' process among them - or neither passed nor failed - in `--json` as
`reported`: what that filter selected, known from its own run, no listing run for it, with those every
report that named them says did not run - skipped, disabled, or left for a run that asks for them - in
`reported.skipped` where any is. A run stopped by
the harness or by you reaches no verdict, and its leg has no line to keep them. A work item's own run of
a leg keeps them the same way, whatever it chose of its tests - its changes' choice, units given by
name, or every test, the leg run whole - so the gate judges a test of a unit, or of a leg run whole,
that passed in a work item's own run, or was red there by other tests alone, by how the test itself
came out there: skipped where its reports
said it did not run, and not known, saying why, where they do not say it ran - its tests write no
report of each test among them - never passed from its unit's pass nor red from its unit's red. Such a
run is listed first, though it runs whole, and how each unit and each name of its listing came out is in
`reported.listed`; one under a filter as written says so in `reported.filtered`, and tells of a unit
only that a test of it is red, for the filter may have left others.

What a red leg's phase that did not pass printed is digested, typed: a build's log by the parsers its
toolchain chose, a test's structured results where its invocation names any and, beside them, its log
by its runner's parsers, a runner's failing step by every runtime's stack form, with
`results.matchers` everywhere. The text says every item of each red leg's
digest, the first error first, one line each by its id (`d1`, `f1`, `u1`) with its place and its code, none left out, with the rest of a message of several lines under it - and the last lines the phase printed only where the digest holds no error and no failure, or, after the last one it says, where the phase was cut short by a limit, a signal or a crash, or its test program ended with a code its runner does not end with for a failed test (`cutShort` in `--json`). A run of one leg has no table: it ends on one line with the leg's verdict, the host where another machine ran it, its time, why, and its log, whole unless the command was typed at the tree's top. That it starts, what it waits for and each step a runner goes through are shown at a terminal, with `--verbose`, or beside `--json`; elsewhere a wait is told once it has lasted a minute, and again only where what is waited for changes. How many tests are red stands on the leg's line, with `maybe more` where the run may have failed beyond them; `--json` carries the digest typed as `digest`, whole - every diagnostic, every failure and
every line no parser held kept, nothing left out, counted by code and by file over the whole output,
every frame of each stack kept, each cause chain kept whole
as flat rows - the error itself level 0, each cause a row of its own with its level, 1 for its cause
and one more below each - however deep it goes - every diagnostic and failure with its place, stack,
causes and counts, each file inside the tree named relative to it (a Go test's, which `go test` prints
relative to its package, read from the package's directory below the `go.mod` that owns its import
path; a Dart `package:` frame as Dart reads it, through the `.dart_tool/package_config.json` of the
package the tool ran in), each log range numbering the lines of that phase's log as the file numbers
them - and a leg a host ran carries the host's own digest, every text in it naming the host as
configured, and has the log of its phase that did not pass brought back into this run's records as it
ends, named on its line as `logBroughtBack`; whatever it reached, the line the host answered is kept
there as a ledger of the one leg (`<leg>/host-ledger.json`), naming where its records and logs are on
the host, named in the closing lines of a run of several legs and on its line as `hostLedger`. Each leg's line carries its phases with their times, as
`phases`. A plain `build`, `test` or `run` asks no graph, so its digest's symbols are null; a
workflow's leg step whose run keeps a codebase graph of the tree its legs ran in joins each red leg's
digest to it before it keeps the step's ledger: each place inside the tree carries the declaration
the graph holds enclosing it - its kind, its qualified name, its handle - which a model reads as the
first error's `symbol` and in brackets after each frame of a stack inside the tree, where its file
holds what its leg built, as the graph is asked and once it has answered. A leg in a copy built the
tree as the copy was made of it, a leg in the tree itself the tree as it held it when the leg ended;
a place whose file was written since - a fold landing while the legs worked - carries none, never
the declaration of code its leg did not build.

## Running legs at once

Every leg-running command dispatches its legs in parallel and waits for all of them, reporting each
one live rather than buffering until the end. Output is written a whole line at a time, and every
line says which leg it came from — a streamed child line under `-v` is tagged `<leg>/<phase>:`, so
three hosts building at once stay readable.

Legs are chunked by the **physical machine** they run on. A local leg and every WSL leg are one
machine, because WSL runs on it; each ssh host is its own. `defaults.maxParallelLegs` caps how many
run at once *on any one machine*, so a busy laptop is not asked for more than it has while the
remote hosts sit idle, and `defaults.maxParallelLegsTotal` caps the whole fleet for what it shares
even when its machines do not — a license server, a network share, a sync's bandwidth.

Both are counted by one command. Where a machine declares `admission` — in its own settings file
(below), under `defaults`, or its own under `hosts.local` or an ssh host — its heavy legs (a build, a
test, a runner that requires the build
or says `"heavy": true`, a run of an action step or a runner's own phase that names `{product}`,
`{buildDir}` or one of the leg's compilers — which builds its leg first — or of a step that says
`heavy: true`) share it across every
command this user runs there: each waits for one of its `heavyLegs` slots, in the dispatch queue's
fair order (`queue`, below), then for the memory in use to fall below `maxMemoryPercent`, then - where its build's need is known -
for room on the filesystem it fills beside what the other admitted legs claim, says who holds each slot
while it waits, and names on its line how long it waited, the memory it started at and the room it
claimed. A WSL distribution's legs take this machine's slots, and claim room on the drive where WSL
keeps its disk; an ssh host takes its own. One that waited `maxWaitMinutes` - a wait with only its own
command's legs ahead of it not counting - is `not-admitted`, exit 7, naming what held the slots and
where they are recorded, the memory it waited on, or the room and who claimed it, and nothing of it
ran. On Windows, a leg about to wait on the memory has WSL's page cache dropped first - as root, at
most once a minute - and reads the memory again once what was dropped has come back, a minute later
at the most; a WSL leg drops it as it ends, unless another leg this machine admitted still runs in
WSL, which its line names. A step that runs `dssharness` itself never waits for its own leg: the heavy
legs of that command run under the leg's slot, one at a time, and wait for nothing else of the machine.
While a heavy leg builds, each filesystem it fills - for a
WSL leg, the Windows drive its disk grows on too - is held to `minFreeGiB` (2 GiB): one that falls
under it, read every 15 seconds and again as a build or a write of its fails, stops the build,
`stopped`, what it built left for `clean`; a build under it as it starts writes nothing. With
`reclaimIdleBuilds` true, a leg short of room - waiting for it, or under `minFreeGiB` - first removes
the build directories the repository's other trees keep on that filesystem that no run or sweep
holds, the least recently built first and only as many as it is short of - as it is admitted, what
the disk itself lacks of its need, never the room the other legs claim - and none where all of them
would not cover it, as `clean --legs` removes one; one leg makes room on a filesystem at a time, the
next reading the room once it has. Its line says what it removed, whose tree it was and the room
before and after, and that tree's next build says its directory was removed as it starts from
nothing.

A leg's tests can be split into shards: `test --shards 4`, and `shards: 4` on a workflow's `test` step
(or `shards: auto`, as many as the `maxParallelProcesses` the step counts against), run them in four processes at once, over the leg's one build, its one tree and one instance of its
set-ups. The runner lists the tests the leg's command chooses, running none, and each unit it lists - a
test for ctest, GoogleTest, Catch2 3, doctest, Boost.Test, mocha, jasmine, pytest and unittest; a test
class for `dotnet test`, on VSTest or on Microsoft.Testing.Platform, for xUnit v3's own executable and
for PHPUnit; a source file for jest, vitest, Playwright, Pest, `node --test`, Cypress, `dart test` and
`flutter test` - is dealt to one shard, by how long each took when
a shard last reported it (`test-costs.json`, beside the tree's runs), and Boost.Test's by how many there
are, for no report of its says what a test took. `--shard 2` runs that one alone,
and deals by how many tests each unit names, so every job of a CI matrix deals the same tests alike;
each says a fingerprint of what it dealt, and they ran every test between them only where those are the
same. A runner started by `npx`, `npm`, `pnpm`, `yarn` or Composer, or by a script of the project's, or
`dart run test` or fvm, is known where what a shard is given is sure to reach it. Pest is known where
PHP is given its file or its own program is started, `node --test` where Node is given `--test` before
any file, pytest where it is started itself or by `python -m pytest`, and unittest by
`python -m unittest` - `python` or Windows' `py`, past the version `py` takes as its first word - and in no other
way. Dart's and Flutter's
shards run one at a time, and their leg's line says why. Any other is refused before the build, unless its
invocation says itself how it is split (its `shard` form, below), and the refusal says how a way is built; what
only the listing can tell fails that leg alone. A shard whose reports lack a test it was dealt, or hold
one it was not, is red, its units and tests named, whatever it exited. A shard of doctest, Boost.Test,
mocha or jasmine, whose report takes the place of the summary its runner prints, is held to that report
and its exit in place of `successPattern`, and a red one names its failed tests in the digest from it. The leg has
one verdict - a red shard's before that of one its machine did not take - one count and one digest, and
its ledger, `--json` and a step's measure say each shard. Each shard takes one of its machine's process
slots - `processes` of them, or as many as its logical processors where nothing says, whether or not it
declares `admission` - in the same fair order, shared by every command this user runs there, and only
while it works; a leg in a WSL distribution takes its shards' together, from before the first starts
until the last has ended, and one for each heavy program it runs whole, as each runs. A run's
`maxParallelProcesses` holds the shards of all its legs, wherever they run. Where the machine declares
`admission`, each shard that would run beside another of its leg's also starts only while the memory is
below `maxMemoryPercent`, which it waits for holding nothing; the leg keeps its one heavy slot
throughout. No shard that holds a slot waits for another command's, nor does a command its tests start,
so one slot of each is enough for every command to end. A heavy program a leg runs whole takes one of those
slots too, for exactly its run - each phase of its build, its tests where they are not split, a runner's step
and a set-up's command whose program builds or runs tests, and a mutation sweep's builds and runs; a leg in a WSL
distribution asks this machine for each. A program an agent runs by `run_program` that builds or runs tests
takes one too, and its leg tools build, test and run legs as these do. A step's or a set-up command's program is read by the one table of the programs that run an argument as code or
as a command: past each wrapper whose own options the table reads (`env`, `nice -n10`, `time -f`, `exec -a`,
`timeout`, `xargs`, `sudo`, `wsl -e`) to the program it runs, read in the directory their words move it to
(`env -C web npm test` reads web's scripts), npm's in each package of its workspace its `-w`, `--workspaces`,
`npm_config_workspace`, `npm_config_workspaces` or its project's `.npmrc` chooses, alone - beside its project, where none
of them does, in each npm reads its root's name of that project as too (from `p`, one its root names `p/p/*`; where that
root's packages cannot be told, that path is looked at whole where a directory on it cannot be listed, and holds one where it
cannot be looked at) - where the tree tells them, and
heavy by npm's name, no script read, where it does not - heavy by the wrapper's name where it runs it where none of its words names
(`pkexec`, `find -execdir`) and it reads light, by npm's, pnpm's or uv's where a variable of its environment runs it elsewhere
as an option of its would (`npm_config_global`, `PNPM_CONFIG_DIR`, `UV_WORKING_DIR`, `UV_WORKING_DIRECTORY`), or a wrapper hands it an environment no reading tells, which may
hold one (`sudo npm test`), by npm's or pnpm's where a settings file it reads of its
project does (`global=true` in `.npmrc`, `global: true` in `pnpm-workspace.yaml`), or may - one there that cannot
be read, a key or a value npm or pnpm fills from a variable, a key pnpm reads otherwise than written - saying why (a
`pnpm-workspace.yaml` pnpm cannot read ends pnpm itself; the account's own files and the machine's are not read), and by pnpm's where it runs its command in each package of a
workspace it finds above where it reads its words, none of them asking it to (`install`, `ci`, `dedupe`, `prune`,
`import`, `list`, `why` and `peers`, each by every name it takes, pnpm 11's `audit`, `sbom`, `approve-builds`,
`change` and `patch` commands, pnpm 12's `install-test`; never given `--ignore-workspace`, `list` only in the
workspace's own project), that workspace's own scripts read too where the tree tells it (the nearest
`pnpm-workspace.yaml` from where it reads its words up to the tree's root, or the directory
`PNPM_CONFIG_WORKSPACE_DIR` names in the tree) - and through the scripts of a project's `package.json` that npm,
pnpm or yarn runs - the project each walks up to from where it starts: npm to the nearest directory with a `package.json` or
a `node_modules`, yarn to one with a `package.json`, pnpm to one with either, a `package.json5`, a `package.yaml` or a
`pnpm-workspace.yaml` - where every word of a script is plain (letters, digits and `_@+=:,./-`), its program the word after
the `NAME=value` words it begins with, given them as `env` gives its command its own, a script it runs followed - read again where it is run in another project, with
other words, as another account, in an environment that differs in a variable read here, or, on Windows, by another
spelling of its directory, through another link. What the table cannot
tell is heavy by the program's name, a wait at most: a shell, an interpreter or any program that runs its words as
code (`sh -c`, `pwsh -c`, `cmd /c`, a batch file, `python3 app.py`, `node server.js`, ssh, `wsl` but after its `-e`,
`concurrently`, `cross-env`, which rewrites its words before it runs them), a wrapper whose own words the table does not read
(`chrt`, `docker`, `npx`, `cmake -E`), a tool that runs a project's own code and whose words it does not read either,
whichever of its commands it is given (`cargo`, `go`, `uv`, `composer`, `jest`, `vitest`, `pytest`, `mvn`, `gradle`,
`dart`, `flutter`: `dart format` too), a wrapper given an option the table does not name, a program or a
wrapper one of whose options hands it code or a command, or has it rewrite its command's words (`git -c`, `git rebase -x`,
`tar --to-command`, `rsync -e`, `rg --pre`, `env -S`, `flock -c`, `sudo -s`, `xargs -I`), a program given a variable
that chooses what runs and hands code by its runner's `env`, the variables its action's predefined steps fill over it,
or its step's or set-up's own `env`, or by a wrapper's or `make`'s words or a
script's `NAME=value` words (`GIT_SSH_COMMAND` naming ssh, `NODE_OPTIONS` importing a `data:` URL, `MAKEFLAGS` read as
make's options), a script with a word that is not plain, a `package.json` that is there but does not read, a pnpm project
whose manifest is another file, a project the way to which cannot be read, scripts that
run each other round, a script run again in any of these ways - other words, another account, another environment, on
Windows another spelling of its directory - that runs another again in any of them, saying why, and a package manager's command it does not read (`npm exec`,
`yarn why`, pnpm's `exec`, `dlx` and `create`, which run a program its words name, and `pnpx`, its `dlx`); a program
only asked its version or its help is not heavy, nor one asked only the questions of its own its row names, every word
it is given one (`dotnet --info`, `--list-sdks`, `--list-runtimes`; `dotnet run --info` builds); a question a word no
option is right after is the value's option of the program's own (`cargo install --version 14.0.0 ripgrep` builds, and
`dvm exec --version 1.40.0` runs that deno). One heavy for what its own words do not show says why after each line of its slot's wait
and after its refusal: a package manager for its `package.json` that does not read - the file, and what its read or its
parse said - for a pnpm project's manifest in another file, for a way to its project that cannot be read, for a variable or a settings file of its project that runs it elsewhere, for an option that may set pnpm's check below, for a
script run again in any of the ways above that runs another again in any, or for a workspace whose packages' scripts it runs unread; a program in the install that check may run first, for what may set it
and cannot be told; and a down command's, for the place its reading could not see past. One taken at once says nothing. `dotnet run`
and `dotnet watch` build first, and are heavy but with `--no-build`. This tool takes its own slots, however it is
spelt (`dotnet tool run`, `dotnet tool exec`, `dnx`, `dotnet dssharness`), and a step or a set-up's
command running both is refused - a program heavy only for a place or an environment nobody can tell is none beside it
(`sudo npm run legs`, whose script runs this tool, runs it alone). `up` holds one too for a set-up's up command whose program is heavy, as a
leg's does: given none in `maxWaitMinutes`, it is `not-admitted`, exit 7, and neither it nor the commands after
it ran. A down command -
a leg's, or `down`'s - never waits for one, nor is refused one: bringing a set-up down lowers the load, so it
takes one free at once, or runs without one, saying so. Where the machine's slot records lead past a place this tool
cannot see past, it does not run: a leg's says its set-up not brought down - the command, naming the place, and each
after it not run - brings down each other set-up the leg is the last to use, each down command after it run without a
slot, saying so, then ends the run refused, naming the place (exit 13): where something else was already ending the
leg, that end is kept - a stop or a refusal of the run ends the run so, the place said after it; a failure keeps the
verdict it comes to alone, and a line the leg came to (a set-up that did not come up, its work's own verdict) is kept
as it is, each recorded before the place ends the run refused. A defect met letting a leg's set-ups go beside a stop or a
refusal of the run leaves that leg `poisoned`, saying both, every other leg's line kept: a stopped run still ends so, and
any other ends 70 - a refusal, a place among it, never hides a defect, nor does another leg's refusal, said beside
it. A defect met letting them go with nothing else ending the leg - a down
command's slot ask meeting one among them - is raised once every set-up is let go, beside whatever else was met, a place
among it: that leg is `poisoned`, every other leg's line kept (exit 70 where nothing stopped the run). `down`'s, and `up`'s alike, ends the command refused, naming the command and the
place, each command that ran before it and each not run (exit 13). Once any slot ask of a leg - its work's own or one of
its set-ups' commands' - has met such a place, no down command of the leg asks: each runs without a slot, saying so. A
leg in a WSL distribution meets such a place in this machine's records as its own ask would: this machine answers its
ask - a program's slot, or its shards - with the place, never a refusal. The project's scripts a package manager runs are its
lifecycle's too: npm's and yarn's lifecycle commands (`install`, `ci`, `add`, `pack`, `publish`, `version` and their kind; a project of yarn 1's, as its `packageManager` or its `yarn.lock` says, is refused, 13, for yarn 4, npm and pnpm alone are served) run the lifecycle scripts each runs, in its order - an install in a workspace, a
`package.json` at or above the project whose `workspaces` name packages, heavy by its manager's name where those read
light, for it runs the packages' scripts too, which are not read - and every pnpm command but a
script's run and those that run a program is read as an install that runs every lifecycle script the project defines,
for which of them install is not read from pnpm's own code; one the project gives a script's name that is no lifecycle
script, which an older pnpm ran as that script, is read as that script's run too, the heavier of the two - its `clean`,
`purge`, `rebuild`, `rb`, `setup` and `deploy` not past its `pm` so given one as its run of it, which pnpm 11 takes them for. A word that is
none of pnpm's commands (as pnpm 11.29.0 names them) runs the project's script by that name - `t` and `tst` as `test` - and, where none, a program by that name: heavy
by pnpm's name; and so, by yarn's, is a name yarn's `run` is given that the project gives no script, by which yarn runs a program its
dependencies install or another workspace's script. pnpm's `restart` runs the project's stop, restart and start scripts, its `start` with no such script
`node server.js`, and its `run` given a name between slashes every script that expression matches. Before each script
pnpm's run runs - its `run` given a name or none, its `restart`, each word its fallback takes, each of these the project gives a script - pnpm checks the project's
dependencies and, by its default, installs them where they are out of sync: read as its `install` run there first,
unless its `verifyDepsBeforeRun` is a value but `install` and `prompt` - its `PNPM_CONFIG_VERIFY_DEPS_BEFORE_RUN` or
`pnpm_config_verify_deps_before_run` where set to a value pnpm takes (both set, read as installing where either does,
for which pnpm reads last cannot be told; one Windows holds in another letter case read only over a settings file pnpm applies, as pnpm reads it),
else the camelCase key in the `pnpm-workspace.yaml` of the workspace pnpm finds on this
machine, in the tree or above it - a value under which it installs nothing taken only for a project that workspace's
`packages` are told to name, its own directory or one with no manifest, or where a variable names the workspace, for pnpm finds
none for any other - none given `--ignore-workspace`, which runs it outside any - else in
pnpm's global `config.yaml`, below the account's home where no variable names one (one of these files that holds nothing is none to pnpm; one that is there but cannot be read or does
not parse, or gives a value pnpm fills from a variable, or holds anywhere a tag or a merge that fails pnpm's reading or a key it reads otherwise than written, read as
installing, saying why; a pnpmfile pnpm may load, whose hooks it applies after every place - `.pnpmfile.mjs` or `.pnpmfile.cjs` in the workspace's directory or in the project pnpm reads, a `pnpmfile`, `globalPnpmfile`, `lockfileDir` or `configDependencies` either file gives a value, a variable of one of the first three set, or a place that cannot be told, which may name one - read as installing whatever sets the check, saying why; a `.npmrc` sets no such setting; an option of
pnpm's that may set it leaves the command heavy by pnpm's name, saying so); the pnpm version a project pins is not read,
for a pin does not tell which pnpm runs. Past a wrapper, pnpm's check reads its variables in the environment the wrapper hands pnpm: `env`'s `NAME=value`, `-u`, `-i` and a lone `-` applied as `env` applies them - on Windows, a word naming a variable in another letter case than it is held in, `PATH` and its like aside, leaves them unread, for which of the two pnpm reads depends on the `env` that runs; a wrapper that hands on what it is given (`nohup`, `nice`, `time`, `timeout`, `chroot`, `setsid`, `ionice`, `taskset`, `flock`, `chrt`, `unshare`) keeps them; any other - `sudo`'s reset, `envdir`'s files, a package manager's own - leaves them unread, so the check reads as installing, saying so, and the workspace its variable may name is untold - and npm and pnpm are heavy by their name, for a variable there may run their command elsewhere. pnpm's `with` hands the pnpm it starts the words after its version alone, so an `--ignore-workspace` before `with` is not read as that pnpm's. A package manager is
known by every name its package installs it under, with its version after it (`pn`, `pnpm@9`) - a version holding a
path or an address too (`pnpm@file:../pnpm.tgz`) - and by a path's last segment, a directory's `@` no version
(`tools@2/pnpm`); a spec that names no program is read as any. corepack runs the
manager its first word names, read as that manager's command; its `use` runs the manager its one operand names with
that manager's `install`, read so, and nothing where corepack refuses its words (an option before a `--`, or an operand
more) or finds no operand, a `--` before its command passed over as its parser passes it; its `up` the install of a
manager none of its words names; rustup's `run`, pyenv's
`exec` and `do`, the `exec` of rbenv, nodenv, goenv, jenv, plenv, phpenv, luaenv, scalaenv, sbtenv, crenv, exenv and
swiftenv, nvs' `run` and `exec`, n's `run`, `use`, `as` and `exec`, nave's `use`, `auto`, `exit`, `named` and `cache ls`, vfox's
`exec` and `x`, zvm's `run` and `exec`, dvm's `exec`, hermit's `exec`, puro's `flutter`, `dart`, `pub`, `run`, `eval`,
`repl`, `build-shell` and `engine build-shell` by each of its names, and its `--git-executable`, nodebrew's `exec`, fvm's `flutter`,
`dart`, `exec` and `spawn`, elan's and swiftly's `run` and rye's `run` the program their words name, and rye's `test`,
`build`, `sync`, `add`, `remove`, `lock`, `install`, `init`, `self`, `tools install` and `toolchain register` the
project's code or a program a word names, as its `--env-file` the variables it loads, nave's
`test`, `install` and `usemain` and nodebrew's `compile` a build of Node from its source, nodebrew's `migrate-package` npm's
installs, hermit's `test` a package's tests and vfox's `plugin test` and `plugin run` a plugin's code; and volta, mise, fnm, asdf, proto,
pkgx, direnv, devbox, chruby-exec, rvm, ghcup, aqua and opam, whose commands this tool does not read: each heavy by its
name and refused where a set-up's confinement reads what a command runs. corepack's other commands run none, and neither
do those launchers' others: no program their words name, none of the project's code. A program named by a
Windows short name is read as its long name
where the command runs, on the `PATH` a wrapper before it hands it,
as a set-up's confinement reads it; one whose long name is not found there, or past a wrapper that hands an environment no
reading tells, is heavy by its spelling, where the confinement refuses it; one whose way cannot be told past a place this tool cannot see past ends the
command refused, naming it (exit 13). A leg's set-up's down command whose reading meets such a place only as the
set-up is brought down - every command was read before any came up - is heavy by its program's name instead, so its
set-up still comes down.
What an author marks never to run beside another test - an xUnit collection, a group of pytest-xdist's, NUnit's
`NonParallelizable`, MSTest's `DoNotParallelize`, TUnit's `NotInParallel`, ctest's `RESOURCE_LOCK` and `RUN_SERIAL` -
stays apart across shards too; the order a runner keeps with no such mark does not. Run `dssharness help shards` for the rules.

A test invocation's `ownIsolation` names, in the words its `excludeArg` takes, the tests that start an
isolation of the operating system's own. A leg that itself runs inside one, as every leg of an agent's
work does under `agentPolicy.isolation`, leaves them out, for the system makes none inside another. Its
line and its entry (`notRunIsolated`) name each of those tests, as its runner lists it, as not run, never as
passed: of a leg that runs what changes choose, those the changes reach. A run says how many in its last
line, and leaves them for a person and in its pull request: they are owed to a run outside every isolation,
as CI's is. Whoever runs them by hand runs the agents' code with rights of their own, so read it first. What
a run's own work adds to the list takes no test out: its legs are refused until a person adds it to the main
checkout's.

A test invocation's `shard` form says how its tests are split, in its runner's own terms: what has the
runner list its tests (`list`), what gives a shard the ones it runs (`run`, `env`), and what has it write
its report (`report`). The invocation is then split by that and by nothing else. Nobody needs to write one.
Where a `test` step of the implementation workflow has `shards`, and nothing says how to split what it
tests, the run builds a way before it reads its request: an agent finds it and writes the work items it
needs, which the item pipeline's own implementer builds - the CI job of those tests made a matrix among
them - and the engine writes the form, the one key of `config.json` a run writes. The step that does it,
`shard-ways`, follows the run's codebase graph, which its agents read, and so the run's first build: that
build holds none of the way's changes, and each leg a later step runs is built again with them, every step
that runs a test waiting for the way. A failure of its steps goes to the nearest `recover` - the run's, or
the `shard-tests` workflow's, which asks a person - for a workflow used as a step takes no failure policy
handed through it. The `shard-tests` workflow does that alone, for one leg:
`dssharness run-orchestrator shard-tests --input leg=<leg> --input shards=<n>`. Either keeps a form only
where every leg that would use it - each that takes the same test settings, with the same runner,
arguments and working directory, on a system of one it was built for - was shown to run in its shards what
its whole command runs. Nothing in an ordinary run shows that a form's list names every test: one it
leaves out runs in no shard, and none is red for it. So the list asks the runner each time, and
`test --shards n --prove-shards` shows the same again. Use it whenever the runner, or what lists its
tests, changes: once every shard passed it runs each leg's whole command as well, and a leg is red where
the two did not run the same tests, each as often and each as one that ran or did not, naming each.

What a machine can hold is the machine's, while `config.json` is tracked and each worktree holds the
copy of its last commit: so the machine's own settings file,
`<user data>/dssharness/settings-<machine id>.json` - the user data being `LOCALAPPDATA` on Windows,
`~/Library/Application Support` on macOS, and `$XDG_DATA_HOME` or `~/.local/share` on Linux, and
`<user data>/dssharness` the directory `DSSHARNESS_USER_STATE` names in its place, on every system,
where it names one: a fully qualified path, the tool's own, so moving it moves nothing another program
keeps in the home or the user data; set empty, it counts as unset on every system, as the XDG
variables' empty values do, and anything else is refused, never read as the default - holds
`{ "admission": { ... } }` in the same keys, read as strictly as `config.json`, and each field it
declares wins over what any tree's `config.json` says for that machine, `hosts.<machine>.admission`
and `defaults.admission` staying the rule for each field it leaves out. A count it declares is every
leg's in line, so a worktree committed before the count was raised no longer holds the machine to the
old one. Every command this user runs there reads it; an ssh host reads its own. A file that cannot
be read, or holds what `config.json` would refuse, is refused naming it - and where
`DSSHARNESS_USER_STATE` names no directory, the file is refused naming the variable - and no heavy
leg is admitted until it is put right; a leg's rule is read once, as its work begins, so a file put
wrong while a run goes on never fails a leg that has run - a unit of one whose work has begun, an arm
of a sweep, is weighed by the count the file declared as that work began, its refusal said once.
`dssharness legs` says, for each host it reaches, the rule in force and where each field came from. Run
`dssharness help admission` for the rules.

## Design

Three principles the implementation actually holds to:

**Fail loud.** Zero always means success, and "the thing you asked about failed"
never shares an exit code with "the harness could not run" — the remedies differ.
Run `dssharness help exit-codes` for the full table, which is generated from the
code rather than written by hand. A configuration file with an unknown key, a key
written twice, a list given empty where leaving it out means every one or a set the tool chooses, or a reference to
something undeclared is rejected when it is read, with every problem listed at once, several each on a line of its own - a map's
key written twice named in both spellings, and a problem met as the file is read ending
`(at <path>, line N)` where its own words do not say where it stands. A value of the wrong form is said
by what stands there and what is wanted, a text, a number or a list of what, never by a type of .NET's.

**One behaviour everywhere.** Windows, macOS and Linux run the same code path. The
operating system is learned in one platform layer, beside a few primitives that each ask
the runtime for one fact and are named in the [architecture](docs/architecture.md);
everything above that layer is platform agnostic but for a few older places that still ask which
system they run on, named there too. CI runs the whole suite on all three, on
both x86_64 and arm64.

**Witness the work, never the exit code.** A build passes only when every file the project's
`buildOutputs` names is there afterwards — a build tool exits 0 having produced nothing often
enough that the code alone is not evidence. A project that declares none is held to what its build
tool itself names - the files of CMake's targets, the assembly the .NET SDK says each project put in
place, the file `dart compile` is told to write, or, of a Dart project that names no `targets` and so has no
program to compile, nothing: its build is `dart pub get` alone, `flutter pub get` where its `pubspec.yaml` takes the
Flutter SDK, and a leg that passes says that its build compiled nothing - and stays unwitnessed, saying why, where nothing
tells which those are (`dssharness help config`). A leg left so says what it lacks in `--json`, as
`unwitnessed` (`undeclared`, `compiler` or `missing`), and one whose project declares nothing keeps
the list of what its build directory holds beside its logs, as `outputs.log`. An entry is a path, or a mapping of platform to path
where the platforms disagree about what the same target is called (`app` against `app.exe`), and
an entry naming no path for a platform some leg builds on is refused when `config.json` is read.
An entry may name `{configDir}`, the directory the project's build system names for the leg's
build configuration, filled as the leg is placed: a .NET build's configuration in lower case
(`bin/App/{configDir}/App.dll` is `bin/App/debug/App.dll` on a debug leg), the start of the
pivot its artifacts layout names each project's output by - a project that sets `TargetFrameworks`,
even to one, adds `_<framework>` after it. A CMake build whose toolchain names a generator that holds
several configurations in one directory - Ninja Multi-Config, Visual Studio, Xcode - has one too, the
leg's `cmakeBuildType` (`{configDir}/app` is `Release/app` on a release leg). One a build system names
no such directory for (CMake with any other generator, Dart), and any other placeholder, is refused when
the file is read. A test invocation and a runner's line may name it too, as in
`{buildDir}/bin/App/{configDir}/App.dll`. `init` seeds a .NET project's
outputs so: each C#, F# or Visual Basic project its solution names, at its assembly, read from the
project file and the `Directory.Build.props` MSBuild imports for it - one whose output only an
evaluation could place (a property set twice, under a condition or through another; an output path,
artifacts pivot or runtime of its own; an `Import` or a `Choose`; a .NET Framework program, which
leaves its `.exe` alone) is left out.
A test passes only where its runner printed its `successPattern`, and `countPattern` reads how
many tests ran - its group `total` from the first line it matches, or, where it has none, its group
`part` each time it matches, added up, for a runner such as VSTest that counts each project's apart. ctest from
CMake 4.4 on leaves the failed out of its summary where nothing failed, so a `countPattern` for it that an
earlier version's `init` wrote, `tests failed out of (?<total>\d+)`, reads no count there until it is changed to
`tests (?:passed|failed) out of (?<total>\d+)`, which `init` writes now - its leg warns of it once a run, naming
the pattern to write, and its verdict stands. `dart test` and `flutter test`, given no reporter, choose one by
where they run, and end in other words where `GITHUB_ACTIONS` is `true` or a coding agent runs them: name it in
`args`, as `init` does for both, `--reporter=expanded`, and one pattern reads them everywhere. A
leg that ran a different number than the other legs of its project and
`testSet` is marked on its own line, never as a timing and never changing its verdict. A set
that differs on purpose, such as a platform's own tests, is named with `testSet` on that
platform's test invocation. A test invocation that does not pass may name what it keeps as
evidence: `keepOnFailure`, paths under the leg's build directory — files, directories or
patterns — copied into `kept-on-failure/` beside the leg's log when the verdict is anything
but a pass, within `keepOnFailureCapBytes` kept in all (64 MiB by default; a cap where no
`keepOnFailure` applies is refused). A pass keeps nothing, and a later step reads nothing from
it: it is evidence beside the verdict, never an output. Only a file of its own is copied — a
link is never kept through, wherever on the way from the build directory it stands — measured
by what it holds as it is read, and never past the cap. A directory that cannot be read is
passed by and named where an entry could have named what it holds, and a stop names what it
left. The leg's line names the directory and the counts — files kept, refused over the cap,
unreadable, left as links, naming nothing, or left uncopied by a stop, directories that
could not be read, paths a pattern met that no pattern reads, with why, and files whose
part-copy could not be removed once their copy ended. An invocation may also name where its runner writes its structured results:
`results`, paths under the run's own results directory `{resultsDir}` — refused when
`config.json` is read where one names anything else. Each run of the invocation gets that
directory in the leg's records of the run, made empty before the runner starts, so a file read
there is that run's and never an earlier one's. Where the tests' failure is the leg's verdict,
each file is read where it is — never copied, never through a link, as a stream, a result or a
case at a time — and digested into the typed diagnostics and test failures the leg's entry
carries. A file is known by its shape, never its name: a TRX, the JUnit XML family, Dart's
`--reporter json` stream and a SARIF log (2.1 or 1.0) are read with their messages, places and
durations, masked as the phase's log is — a TRX's and Dart's failures with their stacks, and what
a JUnit case's own test printed (its failure's body, `system-out`, `system-err`) read by the
runner's parsers, a stack there by its runtime's own form; a case is said through one failure
its test printed — the crash its program died of where the case crashed or timed out, so that
test and the case are one failure, crashed where the case says only that its test failed, else
the first — and a case that says only how its test ended (CTest's `Failed`) takes its message
and place from it, or says all it printed where nothing is typed. A skipped test is no failure.
A path naming nothing, a file no form owns or one a crash cut short is said in the digest, not
refused. The phase's log is read by its runner's parsers all the same, beside the files, each
finding said once: what the files lack — a diagnostic, a crash, a host that died, a test that
hung — is added, and a test both name — the console's printing of the failure a case was said
through among them — is the file's, given its range in the log. Where the file kept none of a
case's output, or nothing typed in it, the console's lines under that test's CTest status line
are read as that output: the case is said through a failure printed there by the same rule,
its message, place and range that failure's, and every other failure there is said as its own,
so nothing the run printed of a failure is out of the digest's reach. A process that died of
the error a case's test threw is a crash the files lack, said beside it. `init` seeds the
arguments the shipped runners take for these files (`ctest --output-junit`,
`dotnet test --logger trx` with `--results-directory`, `dart test` or `flutter test` `--file-reporter`), each
writing into `{resultsDir}`, and names the files under `results` to match. Where the
`global.json` `dotnet` reads - the nearest at the root or above it, which `init` names - puts `dotnet test` on Microsoft.Testing.Platform (`test.runner`), which refuses
VSTest's `--logger` before a test runs, `dotnet test` is seeded `--results-directory` alone
and no file: a report there is each test framework's own option, and every test application
of the solution is given the same arguments, so a repository whose test projects share one
adds it with the files it writes. Where they write xUnit v3's own report (`--report-xunit-trx`,
or any option that begins `--report-xunit-`, by one dash or two and in any case, as the platform
reads an option) - asked by the args, by a response file they name (`@file`, read as `dotnet`
reads one until its own arguments end at a `--`, and after it as each application reads one: the
words of each line, a double quote holding white space in one; a file a file names read in turn,
once however many name it, where it is named last),
by a variable they start with (the leg's, its host's, or one the harness was itself started with),
which the platform reads as its configuration
(`commandLineOptions__` and the option's name), or by an application's configuration file (the
one `--config-file` names, or else its `<application>.testconfig.json`) - which xUnit v3 names by
the user, the machine and the
microsecond each application started in, in the one results directory they all write to,
`dotnet test` keeps each report, in a run as in each of its shards: on the .NET SDK 11 and later,
by the version `dotnet` names, it gives each application a folder of its own
(`--results-directory-layout per-module`) and runs as many beside each other as the leg, or the
shard, has cores, and a report the leg's results name by its file's name, or by a pattern of such
names, is read in each folder; on SDK 10, which has no such folders, it runs them one at a time (`--max-parallel-test-modules 1`),
so an SDK 11 is what makes them run beside each other. Another number than 1 the args give for that
option is refused. A report they are given one file's name for - an option that begins
`--report-` and ends `-filename`, in any spelling the platform reads, or a VSTest logger's `LogFileName` - each application writes
over the one before it, where they share a results directory: refused before the tests run where
the run's results are read from that file, and said on the leg's line where they are not. Where a
project names such a file in what MSBuild hands its applications -
`TestingPlatformCommandLineArguments`, `StartArguments` or `RunArguments`, or a file one of those
names - as MSBuild says it as the tests start, it is held to the same after they ran: the tests
prove nothing where the run's results are read from that file, naming each project, the property
and the file, and it is said on the leg's line where they are not. Where a
project asks for xUnit v3's own report in what MSBuild hands its application -
`TestingPlatformCommandLineArguments`, `StartArguments` or `RunArguments`, a file one of those
names, or a variable the project gives it - which nothing reads before the tests start, and its
applications run side by side, MSBuild refuses that project as its tests are about to start where
the run's results are read, so no test runs, and the leg fails naming it and the property - what a
file or a variable asks, which MSBuild does not read, leaves the tests unwitnessed, unless MSBuild
refused that project - and it is said on the leg's line where they are not. What the args give
before the build - one of those properties after `-p:`, or a variable after `-e` - is read with
them, and has each report kept first. A response file, a results directory, a
configuration file or run settings the args hand the applications, each reads from where `dotnet test`
starts it - its project's `RunWorkingDirectory`, as the build said it - and the harness reads it
there; where the projects of the leg's build said different ones, it is not read, and the tests prove
nothing. So too where the run's own records say they started elsewhere than the build said, as a
property only the tests are given can move them. The targets file says a value given at run time - an
option's, a results directory, a report's name, whatever the args, a variable or a response file give -
by a keyed digest alone, as it may hold a secret; a file such a value or a project names that is in the
tree is said by its path from the tree's root, and one below the NuGet package root as it is, as the
repository's or a package's own content, and the harness reads each there; one in neither is not read,
and the tests prove nothing where it counts, saying so. Where MSBuild's digest of the harness's calibration text is
not the harness's own, which the leg says, the run settings file a project gives VSTest, a response, configuration or run
settings file a project hands the applications, and a report's file name a property after `-p:` gives are not known, and
the tests prove nothing where they count. All that MSBuild says is heard where the
args name `{buildArgs}` and the leg built its project; elsewhere none of it is judged, before the
tests or after them - what a project hands its applications, the configuration file beside each
application, where `dotnet test` starts each application, and in a run whole a report the args name
one file for, of which nothing then says how many applications write it, as a listing does in
shards - and only the args are read, from where `dotnet test` starts: their
response files, a property after
`-p:`, the variables the applications start with and the configuration file `--config-file` names.

**A leg's tests run on the build that leg made.** Their settings point the runner there, and `init`
writes it: ctest at its directory, `--test-dir {buildDir}`, without which it starts at the tree's root
and finds no test. Where a generator holds several configurations - Ninja Multi-Config, Visual Studio,
Xcode - the leg builds its own, its `cmakeBuildType`, and ctest is told it, `-C`, where the arguments name
none; they may name it themselves, as `"-C", "{buildType}"`. A leg whose ctest arguments, or all of whose
`buildOutputs`, name another, as `Debug` on a release leg, is refused when `config.json` is read. Where only CMake can
say it - the toolchain names no generator, or one output of several is another configuration's - the leg is
`unwitnessed` once it is built. Each says what to write.
`dotnet test` is pointed there with `{buildProject} --no-build {buildArgs}`, and on
Microsoft.Testing.Platform `--no-launch-profile`, without which what a project's first launch profile
says to debug one test leaves the others out. Given nothing,
`dotnet test` builds again — in its default configuration, beside the leg's build — and tests that, so
a release leg's tests ran a debug build. `{buildProject}` is the file the leg builds, and `{buildArgs}`
becomes every argument that chooses its build — the directory, the configuration and the MSBuild
properties — and starts the tests in the environment the leg is built in. Only a `dotnet test`'s
`args` know either name. With `{buildArgs}` they must hold `--no-build` and `{buildProject}` too, or
`config.json` is refused. Whether the tests then ran that build is never guessed from the args:
MSBuild itself says which test projects the leg's build made and which ones `dotnet test` ran, and the
leg passes only where they are the same. Otherwise — an option, a variable or a response file that only
one of the two reads — it is `unwitnessed`, naming the files. A `dotnet test` that ended red before it
came to any test project - a `global.json` above that names another test platform - is `failed`, saying
its log's own reason: its first error, or else what the log opens with. Whatever would have `dotnet test`
compile or clean the leg's build fails it first. A leg is `unwitnessed` too where its build makes
something outside its own directory — where a build from clean leaves it, and another leg's makes it
again — or one thing there is made of two projects, as of two whose files have one name: the last one
built is there for both, or what was made of the first is taken for the second's. The build warns of
each, and where two builds made the one thing, the next starts from clean. A leg CMake builds is
`unwitnessed` too, and its build warns, where a program or a library of its targets, or what a CMake build
it runs makes, is outside its directory, through any link, as where `CMAKE_RUNTIME_OUTPUT_DIRECTORY` names
one of the tree; or where `ExternalProject` builds, installs or records a project there, as where its
`PREFIX` is, since another leg's build then finds that done. Its sources can be anywhere, unless it is
given `BUILD_IN_SOURCE`; but what its own build command makes somewhere else again, as `make -C` does, is
not told. A .NET leg is too where `dotnet test`
starts something other than what was built, as `RunCommand` can say, or could read a launch profile; or
where what its `args` do not give can leave tests out or pass tests that failed, as a project, a file it
imports, a variable or a response file can set `VSTestTestCaseFilter`, a setting of `VSTestCLIRunSettings`
that leaves tests out, `VSTestConsolePath`, `VSTestTaskAssemblyFile` or the `VSTestTargets` the SDK
imported, which have another program, task or targets run them, or a run settings file that holds a
filter, or on Microsoft.Testing.Platform an option of `StartArguments` that can leave tests out, or the
variable `TESTINGPLATFORM_EXITCODE_IGNORE`, and as the `testconfig.json` beside a test application can,
unless what it is started with names another: it names the property, the option, the variable or the
element of the file, and never what it says (`help config`). So is one where a target of a project's own,
named `VSTest` or `InvokeTestingPlatform`, runs its tests in place of the SDK's test task or the
platform's. Build logic of a project's own that does what the SDK's does is not told from the SDK's, as
nothing says which file a target or a task comes from: a target that calls
`ShowCallOfVSTestTaskWithParameter` or `_TestRunStart`, which the SDK's and the platform's call just
before their task starts the tests, and then runs something else; a `UsingTask` for `VSTestTask` that
comes ahead of the SDK's or says `Override`; or a test adapter of its own, as `VSTestTestAdapterPath` can
name, which runs and reports what it likes. A run settings file is read only as it was when the tests began, through no link,
or the leg is `unwitnessed`; the one `--settings` names in the `args` is theirs. So it tests every test
project of the file the leg builds: fewer tests by a filter, one framework's by `--framework`, or those
of a solution filter or a project the leg builds instead. MSBuild says it through
the variable `CustomAfterDirectoryBuildTargets`: a file it already names is imported too, and a
repository whose projects set that property themselves leaves the leg `unwitnessed`, as they say
nothing. Which test targets the SDK imports is noted through `CustomAfterMicrosoftCommonTargets`, and a
file it already names is imported too; where a project sets that property itself, they are told by what
`VSTestTargets` holds last. A `config.json` an earlier `init` wrote runs as it always did, and each run of such a leg warns
that nothing holds its tests to the leg's build and says what to write. A .NET test that finds a file by
the number of folders above where it runs finds another place in the leg's build (`help config`).
A .NET build, and `dotnet test`, starts with MSBuild's terminal logger off (`MSBUILDTERMINALLOGGER=off`), as MSBuild has it by
itself where its output is captured, whatever the shell sets: that logger leaves out the `Passed!` and
`Total:` of VSTest's that a leg's patterns read. The leg's own variables, or `-tl` among its arguments, go
over that.

**Tests run without building pass only where nothing says their build is of other tests.**
`test --no-build` runs them and says what fails, and a pass is `unwitnessed` where the last build of the
leg's project there did not finish or did not pass, or none is recorded and files are there; where
another project's build there since has removed something to make it again; where a build would now be
given otherwise, or asked for another file or other targets; and where a file that says which tests
there are — a CMake file, or any other that its last configure read, or the last one there; a .NET
project, its `.csproj.user`, a solution, `.props`, `.targets`, `.rsp`, `.ruleset`, `global.json` or
`packages.lock.json`, and any other that one of them imports or has a task's code in — was added, changed or removed since, or had been when another project was last
built there: a test added since is in no build, and ctest and `dotnet test` both pass it over.

**A build given otherwise starts from clean.** MSBuild keeps nothing of the properties, variables and
response files it was given; CMake never looks again for what it found or checked by a cache variable
or an environment one, and keeps a cache variable it is no longer given. So each build records by their
hashes what its arguments choose, the variables the configuration sets and its developer environment;
and wherever it is set, each variable the CMake or MSBuild files name, each one that CMake, a compiler
or a linker reads, such as `CFLAGS`, and .NET's `Configuration` and `Platform` — for .NET also the
response files MSBuild reads, those it reads unasked and each one the command line names, with
what they name. One that differs starts from clean, saying
what did. `PATH`, and where temporary files go, is one only where the configuration sets it. A .NET
project that reads every variable — `GetEnvironmentVariables()`, or one by a name made of a property whose
values are not all told, as `GetEnvironmentVariable('$(X)_HOME')` where neither the project's files, the .NET
SDK's, its packages' nor its solutions say what `X` is, or that imports a file, or has a task's code in one, that
cannot be told — has
every variable recorded by its hash, a secret-looking one too, so another value of any one starts its build from
clean, saying which read of which file has it count and never a value. So has one that reads by such a
name where those files cannot all be read, and then the line says why: no SDK is installed beside that `dotnet`, as
beside a script that starts another, a folder of them is a link, a file is refused, or no restore has yet
written what the project's packages give it. A CMake file that reads one by a
name it makes of its own variables — `$ENV{${X}_HOME}`, `find_package(${X})` — has each variable counted
that name can be, by every value the project's files, its presets and the configuration's cache variables
give what it is made of; where those do not tell it all, as of a variable CMake itself or a package sets
(`CMAKE_SYSTEM_PROCESSOR`, `OPENSSL_VERSION`), or of any variable where `project()` runs a file that is none of
the project's, such as a toolchain file installed elsewhere, each build says which read of which file it does not track,
and none starts from clean by it. **The first
CMake and .NET build of each leg after an update from a
version that recorded none starts from clean too**, once: nothing says what is there was built from. A
.NET build also starts from clean where a file that says what there is to build — a project or a
solution, a `.props`, a `.targets`, a `.rsp`, a `.ruleset`, a `.csproj.user`, `global.json` or
`packages.lock.json`, or one of any other name that one of them imports or has a task's code in, git tracking it or not — was
added, changed or removed, whatever its date, since
MSBuild keeps what it made by it, so what Visual Studio writes into a `.csproj.user` costs one; and where
the last one there was stopped or killed, or a node or a compiler of it was, since what it left can be half
written and newer than its sources; and a project is compiled again where a file its SDK gives the compiler, such as an
`.editorconfig` file, an analyzer or what one reads, comes or goes. Either build starts from clean where
a file of the tree is gone and its directory holds one with its name and a size it has had: a project's
own step can have copied it there for its tests, and no build need remove that. So it does where a link
leads elsewhere, or took a file's place or left it one. So does a CMake build where a link to a directory
came or is gone, or a source generated outside its directory is not as its last build left it.

**A file that comes or goes has what may include it made again.** A build tool compiles again for a file
that a compile read, never for one it would now find first, or asked for with `__has_include`. So where a
file came or is gone, or the build itself made one, each output whose compile that can change is removed,
for the build to make again: by the names its sources and headers hold, and the directories it looks in,
through any link and as Apple's frameworks are looked in. Ninja and make say what each compile read; with
any other build tool a CMake build starts from clean there. One made in a project `ExternalProject`
builds is made again by that project, and where this build would not make one again itself, it starts
from clean. After a build that failed or was stopped, each file of the tree written again since it began
counts as one that came and went.

**What `ExternalProject` builds is kept up with what it is made of.** Unless it is given `BUILD_ALWAYS`,
it builds a project once and sees no change of its sources, so its tests ran what those had been. So where
a file of the tree came, changed or is gone, a project's own build tool is asked again, and makes what
changed, where the file is among the project's sources, or nothing says where those are; and where the
project is a CMake build that reads the file, as ninja and make say, or that another tool builds. One whose
configure read it is configured without its cache first. CMake records nothing of a plain `file(GLOB)`,
which only a configure takes again, so where a file came or is gone below the sources of a project that
CMake configures, or beside a file its configure read, the project is configured again over its cache; and
so it is where its own cmake, run on the script CMake writes for a glob with `CONFIGURE_DEPENDS`, says
that one finds otherwise now, wherever it looks, or configured without its cache where that cannot be told.
So it is where a file that such a build reads in the build directory changes as the leg is built. What another kind of project reads outside its sources is not told, nor a
plain glob of a directory elsewhere, and a CMake build that something else runs is left to that.

**What a step changes unsaid is seen by the build that changed it.** ninja looks at a file that none of
its rules makes before it runs any, so a header that `ExternalProject` installs, or a script writes, was
what it had been until the next build, and the tests passed on that. So where the build changed one, what
is made of it is made again at once, unless it holds what it did; so too in a build below the leg's own
that ran, as a step of its own can write one after its tool looked. Where it changes once more, as a file
that is written otherwise each time can, and something made of it is as it was, the build starts from clean.
Nor does ninja, or make, see a file that comes dated before what was made of it, as one that CMake copies or
installs, or that is unpacked, can be, or one that comes with the date it had and another length or
content, as an archive whose entries keep theirs unpacks it: what is made of that is made again too.
Whatever decides this takes what stands at the name of what a build makes one way in one build: a file, or
a link - to nothing too, or on Windows a junction - which goes as itself and is dated as itself; a directory
there is none of it, left as it stands, and said once, where one is there still, as a build that went on from
what it found ends - never in one that starts from clean at any point, which makes all again. So does what says
a build's outputs are not its leg's alone.

**What an assembler's source takes in has its object made again.** No compiler records the file that a `.s` or a
`.S` takes in by `.include`, `.incbin` or a macro, so ninja leaves the old object standing once that file changes.
So where ninja builds the leg - what it builds itself, not a project `ExternalProject` builds there - the
assembler, gcc's or clang's, is asked which files it reads, for each source that may take one in; an object of a
file that holds something else since is removed ahead of the build, which makes it and all that is made of it
again. The build says so, with the line of CMake's that has ninja see to it by itself:
`set_source_files_properties(a.s PROPERTIES OBJECT_DEPENDS "${CMAKE_SOURCE_DIR}/a.inc")`. A leg fails for it only
where the assembler does not say what it reads, or the build writes such a file after each making of the object.

**A CMake build that finds it cannot go on starts again from clean, in the same run and once.** No build
tool removes what its rules no longer make, such as the old library after a target is renamed, and what
reads, runs or looks for it would take it. So where ninja or make built, what the rules made as this
build began, or as one that did not run all its phases did, and no rule makes any more after a phase,
starts this one from clean; an object no target has is only removed. So does a link to a directory in
the build directory that comes, goes or leads elsewhere as it builds. What a configure itself no longer
makes is in no rule, and stands; so does what a configure run outside this tool left no rule making,
which nothing tells from that: where ninja names it, the check of the path budget leaves it out and
notes it (`dssharness help worktrees`).

**A CMake build is configured without the cache the last one left**, which holds what its defaults, finds
and checks came to before, where a `CMakeLists.txt`, `.cmake` or preset file changed, or any other file
CMake says its last configure read or depends on, wherever it is; what was compiled is kept wherever
they come to the same. So is each project `ExternalProject` builds there, which is neither fetched again
nor built from clean. Where the build runs another CMake build by itself, it starts from clean, since
nothing makes that one's cache again; and so it does where neither ninja nor make builds it, as what its
rules no longer make is then not told. Some things stay the project's own to see to: a file its configure
makes only where there is none, or copies only where the dates differ, as `file(COPY)` does; what a check
or a find came to from a file CMake was not told of; what a step reads and its build tool is not told of,
or found only as nothing sets which step runs first; and what an MSBuild target of its own makes of a
list of files, where its `Inputs` hold no file that says the list.

A project at the repository's root takes no file from
what the legs built in `build`: a second leg compiled what the first had generated, and failed.

**Refuse early, with the arithmetic.** `create-worktree` will not create a worktree
whose files or build paths cannot fit inside Windows' path limit, because that failure
otherwise appears as compile errors in files the worktree never touched. It says how
long a name would fit instead. How deep a build goes is what this machine's last builds of it
left, or what `worktrees.pathBudgetReserve` declares where that is longer; before the first build it
is a guess, and a refusal says so. A name's length is the budget's to decide, measured against the
real path of each tree, unless `worktrees.maxNameLength` sets a longest name of the repository's
own; that and both sides of the budget are set
in `config.json`.

**One seam to the behaviour.** The command line parses arguments, owns the console and
reports the exit code; everything a command does lives in the Core library behind a use
case - one interface per operation, its request and its report the contract - so the same
behaviour is reachable from a terminal today and from a front end later, and the boundary
is enforced by tests that read the built command line itself. The
[architecture](docs/architecture.md) says the whole of it.

## Layout

```
.harness-config/config.json                  tracked; the whole contract
.harness-config/workflows/<name>/<name>.yml  tracked; one directory per workflow, holding its definition and every file that definition names - its agents, prompts and schemas ('dssharness help workflows'); each missing file of one this tool ships (implementation, shard-tests) written by init where config.json declares it
.harness-config/workflows/.env/              contents ignored, .gitkeep tracked; the agent clients' keys, NAME=value files, every file merged, no key read from anywhere else; no workflow may be named .env
.harness-config/skills/<name>/               tracked; the tool's own place a step's prompt names a skill from; init creates nothing there ('dssharness help skills')
.harness-config/runner/actions/<name>/<name>.yml tracked; one directory per action, holding its steps and whatever those steps run
.harness-config/runner/.env/                 contents ignored, .gitkeep tracked; values actions read
.harness-config/runner/.secrets/             contents ignored, .gitkeep tracked; secret values actions read
.harness-config/sshItems/<name>/             ignored, and written by you, not init: .env (address, user, port, copies' path), .key, known_hosts
.harness-config/wslDistros/<name>/           ignored; .env (distribution, credential, copies' path)
.worktrees/                                  contents ignored, .gitkeep tracked; the worktrees, at worktrees.root, which init writes as this
.orchestrators/                              contents ignored, .gitkeep tracked; what each orchestrator and its agents keep, in the main checkout, and never sent to a host by sync ('dssharness help orchestrators')
.orchestrators/<o>/agent.json                ignored; the orchestrator's record
.orchestrators/<o>/agent.json.deleting       ignored; the mark of its deletion begun, beside its record, which keeps its shape: from it on, the orchestrator reads as being deleted; removed after the record
.orchestrators/<o>/logs/<name>.jsonl         ignored; a line for each run that reached it or one of its agents, refusals included; a dry run writes none
.orchestrators/<o>/plans/<name>/             ignored; its plans, and each agent's
.orchestrators/<o>/work/<agent>/             ignored; an agent's scratch and task files
.orchestrators/<o>/agents/<agent>/           ignored; an agent's record, seed, the bytes it shares, rows, the rows applied, kept evidence
.orchestrators/<o>/agents/<agent>/steps/<step-key>/ ignored; one step the agent runs, or that runs in or for its worktree: everything of the step, its handoff.md where one stopped it, its told.jsonl where a plan update told it, or its agent was given a note (a line for each telling and each taking out of one, written once, its step.json naming how far it reads), and for a reason step the policy.json it started under - the agents' configuration read when each step starts, as its prompts are, so an edit of config.json reaches the steps that start after it and never one under way - and, where its writes narrow its worktree, the untracked-at-start.jsonl its first start took (the paths the worktree held untracked then, which tell what the step's own commands made, and may take back, from what was there) and, while a program of its agent's may have changed that worktree outside them, outside/, what was there before, and replaced/, what stood where a start after a kill put a file back - and, where the step has a codebase graph, its graph.jsonl (a line for each launch's first message, each call of the graph tool, each escape of its narrowed reads and each whole read they answered with the file's outline), its graph-pages/ (the whole result of each ask of more than one page its graph tool answered, and where each page of a call's whole result read_result reads begins, one file an ask, each kept packed for the conversation's life and put away when it ends, so a later page, a resumed conversation and a step that goes on with its work read pages of that one result) and its working-set.json, the seeds of the packs of the steps after it
.orchestrators/<o>/agents/<agent>/sessions/<id>/ ignored; API clients only: one conversation with the provider, in the provider's own form
.orchestrators/<o>/steps/<step-key>/         ignored; one step of a run that no agent owns, the create-agent that makes an agent included: everything of the step; under its step key - '_' and the first 32 hexadecimal digits of the SHA-256 of the key of the step instance it stands in and its own name, visit, iteration or item there, one length however deep the step nests, its step.json linking it - the key it stands in (`parent`) and its own mark (`mark`), one length at any depth, its whole dotted name spelt from those links where it is said, as an agent's steps are named, beside the declared step's own name (`step`) and its number among the steps of the run's definition (`place`, from 0: a group before its members, a used workflow's recovery after the members of the step that uses it, the workflow's own recovery last), as each event of events.jsonl names one too; a run an earlier release began names its steps by their dotted instance ids to its end: the steps that release made are read where it kept them, under those ids, and each made from now on is kept under '_' and as many digits of the SHA-256 of its dotted id; every step's own record holds what its work measured (`measure` in `step.json` and `steps.jsonl`: when it was ready, its waits by cause whole across sessions, its run time, its pause, how many times its machine held it back or let it start again (`holds`), and one entry per attempt - what served it, each price its turns were counted at, copied as they were, the tokens by kind, the dollars, the turns, the tools, the compactions, the pages past the first its graph calls asked for - with the advisor's spend beside them; the run's `spent` is the sum of its steps' and of what the advisor spent on the run's own question, its budget's - kept as `spent.advice`, its records under `steps/<step-key>/advice/<n>/` of the instance `run`; every dollar there - an attempt's, each part's of it, an advice's, a step's totals - the exact sum of what it adds, rounded once in each session that adds to it, `spent` the exact sum of the steps' spends, not of their `totals.usd`, and a record whose attempts' dollars sum past the largest number a record holds refused as it is read; a hold or let-go of the step's machine that is all that changed of it is said by a `holds` entry of a `steps.jsonl` line alone and rewrites no file of the step's own, so a running step's `step.json` is folded with the holds the log said since by every reader and by the resume), a step that has not started says what it waits on of its own there (`waitsOn`, its measure's open wait, as the last walk that admits steps said it: what a change frees is said at the first change after the walk that follows it) - or, ready and not looked at by the walk that admits steps, or held by its whole class's word or a plan update's hold alone, the number of the queue it waits in (`queue`), and in a queue of steps in agents' trees with a limit the tree of its own it claims there (`ownTree`: its `claim` and its `tree` - the agent's name, or, for an agent every visit of a step shares, `the agent of <place>`, and in the recovery `for <digest>` after it, of the failure or the issue the visit puts right), save one put there since the last walk, which says `not yet weighed` and no queue -, while the word that holds its whole class - the resume, the always phase, an issue's work, the stop - or a plan update's hold over every step outside what it covers, and each queue's word and the quiet such steps wait for, are said once for all of them in a `steps.jsonl` line's `waits` - with the place of each such tree past which its steps wait on a claim in the place of their queue's word (a step of a queue of steps in agents' trees closed on its limit whose own tree the walk holds against its claim at its turn waits on a claim, said once for every step past that place as it turns, by the tree and the claim; a log of the earlier form, which said that word by each step's id, is refused naming its schema), with the walk that weighed what such a word or hold had let out, each step of which is `not yet weighed` from the lift to that walk (`weighed`), and with each step the run takes back, once, where it stood, so a queue's word said up to it before reads as it stood -, which `list-orchestrator` and every reader of the run's state put back in each step it holds (where the run's frozen definition, which tells each step's class, does not read, each step says its own words alone, or the quiet, a claim past its tree's place, or its queue's word, and the reader says so once, naming the file and why), and an attempt a crash cut off has its measure completed at the resume from the step's stored stream
.orchestrators/<o>/temp/<launch>-claude-tmp/ ignored; the temporary directory of a claude-code launch's own process where a mechanism holds it - a reporter's or an analyst's apart, kept in its call's own directory - one directory a launch, named by a hash of the launch's own directory - made by its client, its TMPDIR and its CLAUDE_CODE_TMPDIR, its /tmp under bubblewrap - held for the run's life and never in the user's own places; taken away whole with the run's directory
.orchestrators/<o>/temp/advisor[-<n>]/       ignored; the copy of the main tree's HEAD the run's advisor reads for a step that works in no agent's tree: a repository of its own at that commit, borrowing this checkout's objects as an agent's tree does, moved to each new one in place, a numbered one for an asking that reads another commit beside it, taken away after unless it was stopped; all taken away with the run
.orchestrators/<o>/temp/advisor-tests[-<n>]/ ignored; the copy an advisor that asked for one runs tests in: gone once it ends, or with the run
.orchestrators/<o>/temp/rerun[-<agent>]/     ignored; the copy of the main tree, or of an agent's tree, that red tests are run again in without one work item's changes: a repository of its own at the commit the tree stands on, borrowing this checkout's objects as an agent's tree does, moved to it in place where that moves - made again only where it cannot be, saying why - holding what git ignores only as its own runs leave it; kept between runs and moves so its builds stay incremental, and taken away with its agent and with the run
.orchestrators/<o>/temp/sweep-<step-key>/    ignored; the copy a check-mutations step sweeps its arms on: a repository of its own at the commit its base names, borrowing this checkout's objects as an agent's tree does, the item's own newest where it names the item, made as the step starts and taken away as its legs end, however they end, both under the main tree's write lock; one an earlier attempt of the step left - a stop, a pause or a crash - taken away as it runs again, and made again where it was: under the step's dotted instance id where an earlier release left it there
.orchestrators/<o>/listed/<digest>.json      ignored; a leg's tests as a list_tests call of the run listed them, one file for each leg and each state of a tree - its commit and what differs from it -, which answers the next such call with nothing built; taken away with the run
.orchestrators/<o>/committed/<digest>/       ignored; each commit's .harness-config the run's leg tool calls read and run_runner offers from, one copy for each address of it - a digest of what it holds and of the build of the tool that writes it: written once, by the first call whose commit holds it, into a part beside it moved into place whole, and read by every call after it - so a build is handed one path while that directory is unchanged - never rewritten, its files read-only, so no one edits it, and handed to no step - read by the tool, and by a build it hands a CMake toolchain's file or a value of its host's env there; a step whose program, start, word or env value lies in it started at, in and handed a copy of the call's own in the call's records, made from what the commit wrote; kept for the run's life and taken away with the run's directory
.orchestrators/<o>/artifacts/                ignored; the run's artifacts, made with the run and kept for its life: read and copied wherever they are asked for while it runs, and taken away with the run's directory
.orchestrators/<o>/inputs/<input>/           ignored; the file one of the run's own file inputs named, copied as the run starts and kept for its life: what every step of every session reads for that input, whatever became of the file since, and every agent of the run reads; taken away with the run's directory
.orchestrators/<o>/changes/<id>.json         ignored; what one fold, refresh or rebase of a run took of its agent's own change - each declaration and file, both sides of each file by their digests, what led from what it changed before it, as the graph told it or why it could not, and each doubt - written before the entry of folds.jsonl that names it and kept for the run's life
.orchestrators/<o>/changes/<id>.jsonl        ignored; what the write of one fold of a run wrote into the main tree, written down as it goes: a line for each path with what it left there, one before each merge and each registry with what it is to leave, and one more before it records what both trees hold as shared - so, where it is cut off, what it wrote is told from what another did; kept for the run's life
.orchestrators/<o>/changes/contents/<sha256> ignored; the bytes of one side of a file an agent of a run changed itself, or of an anchor registry its rows change, each content once: what both trees held or the agent's own, never what a fold merged them to; written before the record that names it and kept for the run's life
.orchestrators/<o>/.../<step-key>/children/<session>.json ignored; in either kind of step, on Linux and macOS: a session a contained child of the step leads while it runs, or the process group a phase of its legs - a set-up's up command apart - its keepAwake command or what carries a leg to a host leads while anything is in it, ended by the next command over the orchestrator - and by stop-orchestrator --now - once its starter has gone, by one that runs outside it
.orchestrators/<o>/asks/                     ignored; one directory for each call of ask-orchestrator and ask-orchestrator-status: the facts it answered from, as a person reads them, the files of its reporter's attempt, the conversations its client stores (sessions/), its claude-code launch's own temporary directory (claude-tmp/) where a mechanism holds it, and ask.json; the engine never reads it
.orchestrators/<o>/analysis/                 ignored; one directory for each call of analyze-orchestrator-report whose analyst ran: the report it read (report.json, the bytes its hash names), the repository's configuration it was given beside it (config.json), the files of its analyst's attempt (its stream), the conversations its client stores (sessions/), its claude-code launch's own temporary directory (claude-tmp/) where a mechanism holds it, analysis.json - the analysis, each impact as the tool wrote it with its template beside it, or why it was refused, with the report's hash and what it cost - and analysis.md where an analysis was given; the engine never reads it
.orchestrators/<o>/web/searches.jsonl        ignored; a run's web search: what each source found once for the run, and each query it answered, which the same query again is answered from; written by every client whose step searches
.orchestrators/<o>/refused-keys.jsonl        ignored; each key a provider refused in the run, by its name and never its value, with the session of the run it was refused in: every step that starts later in that session passes it over, and a run resumed asks it again
.orchestrators/<o>/spend.jsonl               ignored; what each turn of an agent at work in a run spent, one to a line as it ends, so list-orchestrator says the spend up to its last turn
.orchestrators/.web-index/<source>/          ignored; the harness's own index of a sitemap search source's site: its state, its pages and the pages it could not read, and its fill's record of each address it asked
.orchestrators/.key-spend/<week>.jsonl       ignored; what each key spent, by its name and never its value: a file for each week, named by its first day, a line appended for each key and model of each entry of a step's order or of a side-task's turn that ran, however it ended, a week's file dropped whole once its week ended seven days before an entry is recorded, read where balanceKeyUsage chooses a key ('dssharness help agent-clients')
.orchestrators/.step-work.json               ignored; how long each step of the workflows worked in the newest 10 runs that ended, by its model and effort: written as a run ends, read as the next begins, which starts the longest of the steps it may start together first; removed, the workflow's order holds
.side-tasks/                                 contents ignored, .gitkeep tracked; the side-tasks' records, in the main checkout, and never sent to a host by sync ('dssharness help side-tasks')
.side-tasks/<task>/                          ignored; one side-task: its task.json and turns, stored stream, transcript, denials and web, its conversation where its client stores one, and its own codebase graph (graph/, its map and each call of the graph tool) where it was given one, and graph-pages/ (the whole result of each ask of more than one page its graph tool answered, and where each page of a call's whole result read_result reads begins, which their later pages read); <task>.owner.json beside it while a side-task holds it open
.side-tasks/<task>/listed/<digest>.json      ignored; a leg's tests as a list_tests call of the side-task listed them, one file for each leg and each state of a tree - its commit and what differs from it -, which answers the next such call with nothing built; taken away with the side-task
.side-tasks/<task>/committed/<digest>/       ignored; each commit's .harness-config the side-task's leg tool calls read, one copy for each address of it - a digest of what it holds and of the build of the tool that writes it - written once and read by every call whose commit holds it, never rewritten, its files read-only and handed to no step - read by the tool, and by a build it hands a CMake toolchain's file or a value of its host's env there; a step whose program, start, word or env value lies in it is started at, in and handed a copy of the call's own, in the call's records
.side-tasks/<task>/children/<session>.json   ignored; on Linux and macOS: a session or process group what one of the side-task's leg tool calls starts leads while anything is in it, ended by the next run-side-task of the side-task - before anything of it runs - and by list-side-tasks, once its starter has gone, by one that runs outside it
.downloads/                                  contents ignored, .gitkeep tracked; the files agents download with web_download, a directory for each run and each side-task, in the main checkout, never sent to a host by sync and left there when its run is deleted
.downloads/<run>-<start>/                    ignored; the files the agents of one run downloaded, or one side-task (side-task-<task>-<start>), its own for ever: <start> is when its record says it began, in UTC, and .run says whose it is; each file named by half its content's sha256 and the name its server gave it, or its address's last part, an archive's unpacked files in a folder named by it and -files: read by every agent of the run, written by the tool alone
.packages/                                   contents ignored, .gitkeep tracked; kept for the packages a project needs before it is built, one place for every worktree of the main checkout, which each machine has of its own: never sent to a host by sync, and written by no agent
.m/                                          contents ignored, .gitkeep tracked; the tree's mutation workers, in every tree, never sent to a host by sync ('dssharness help mutations')
.m/<key><mark>-<n>/                          ignored; a worker, a repository of its own, building in build/<key>, and its claim beside it
build/<variant>/                             ignored, by the processor its name begins with; where a leg of that variant builds in the tree itself, with what the tool keeps beside it under its name after a dot - any other file under build/ is the repository's own, and no rule of init's rules on it
.legs/                                       contents ignored, .gitkeep tracked; the copies of the tree its legs work in, in every tree, never sent to a host by sync
.harness-config/runs/                        ignored; one directory of records per run, in the tree that ran it: its own record as it goes (run.jsonl), and a directory a leg with each phase's log
.harness-config/lock.json                    ignored; records in-progress runs, but for their holds on a host's copy, kept in this machine's own record of them, so every tree naming one copy - a separate clone among them - meets one lock; Windows and its WSL keep one such record, the Windows user's, and a holder of the other system stands until '--force-lock' takes it (a command without that option names instead every lock file the hold is kept in - for a host's copy, this machine's record of the holds and the tree's own lock.json - each to be removed once that holder has ended, as removing fewer leaves it held), as a log directory's or a mutation worker's owner does, every other record of a process (a flow's owner, the claim on a record both systems change, which no command takes: its wait names its file, removed once its holder has ended or, where it can be read, is known to hold nothing) told by its system alike and never taken back from the other, each recording its system in a file beside it, '<record>.systems', which a release before this one never reads, so each record still reads as that release wrote it; each hold on a host's copy is written in this lock file as well, where a release before this one looks for it, so its runs on the same system never take a copy this one holds - one on the other system judges a hold by the machine's name, as it judges its own, and one in a separate clone reads only its own lock file - and a hold such a release keeps here is honoured too; each change of it is made under a claim both systems honour, since both reach a checkout on a drive of the machine; the file of its holders' systems, '.harness-config/sync-pieces/lock.json.systems', and that claim, '.harness-config/sync-pieces/lock.json.lock', lie in the sync pieces directory, which ignores itself as a run makes it - whatever .gitignore block a release wrote, one before 0.6.22's naming it nowhere - and nothing links elsewhere, so a run leaves no file git lists
.harness-config/sync-pieces/                 ignored; the pieces of a file a sync is bringing in, kept until the whole of it has arrived and removed once it is placed, and the files kept beside the run lock and a copy's marker and the run lock's claim, never sent by a sync nor deleted by one
.harness-config/deps/<name>/                 a mutation worker's alone, never sent by a sync nor deleted by one: its own copy of each dependency source its leg's build fetched ('dssharness help mutations')
.harness-config/synced-copy.json             a host's copy's alone: the mark the sync that made it leaves, which tells a synced copy from a tree of its own; the machine of the tree it was made from and its place on Windows in a file kept for it in the sync pieces directory, '.harness-config/sync-pieces/synced-copy.json.origin', which a release before this one never reads, kept out of the copy's git by the sync pieces directory's own ignore file whatever .gitignore block a release wrote; the marker is ignored by init's block from 0.6.22 on, and listed by the copy's own git under a block from before 0.6.22
.harness-config/host-copies/                 ignores itself; which hosts hold a copy of which worktree, in the main checkout
.harness-config/agents-work/                 ignores itself; what the agents of a side-task, or of a run deleted since, left in the main checkout and no commit took, a file each, and which runs' ledgers owe nothing
.harness-config/mutation-record/             ignores itself; each leg's verdicts of its mutation arms, with what each was judged on, in the main checkout ('help mutations')
.harness-config/builds-said/                 ignores itself; what each .NET build of a leg in the tree said of what it made as it ended, by its build directory and project, which its tests are held to and its own work cannot write - replaced as the next build of that directory begins - and which project each thing the builds of a directory made was made of, added to as each ends; gone with the directory, a build of it from clean, or the tree
.harness-config/graph/                       ignores itself; the checkout's own codebase graph, which 'dssharness query-codebase-graph' with no run and its --serve make and sync, in the tree they are typed in, never sent to a host by sync ('dssharness help codebase-graph'); gone with the tree, or when you delete it
**/<file>.tmp-<8 hexadecimal digits>         ignored by init's block, wherever in the tree; what a file is written to whole before it takes the file's name, there for a moment, or left by a process that was killed: remove such a one
.plans/_deferred-anchor-registry.md          tracked; live anchors (anchors.pendingAnchorsPath)
.plans/_deferred-anchor-registry-done.md     tracked; closed anchors (anchors.doneAnchorsPath)
```

An action step's `run` is a list of commands, each a list of words - its program, then its arguments,
handed to it with no shell between. A `run` written as text is refused (exit 12), naming the file and
showing the list to write in its place.

The worktrees root is `worktrees.root` in `config.json`, shown here as `init` writes it. A
configuration that names none keeps worktrees under `.harness-config/worktrees`, which spends
15 more characters of the path budget before a worktree's own name.

A sweep keeps its workers in the tree it sweeps, and a leg that works in a copy keeps it in its
tree's `.legs`; either is refused (exit 13), nothing made, in a tree whose git does not ignore
that slot: run `init` once in each repository and commit what it writes - each agent's branch
needs that commit before it can sweep or have a leg work in a copy. A worker is
`<tree>/.m/<key><mark>-<n>`, the key 7 hexadecimal digits of its variant's name, and builds in its
own `build/<key>`, never in the directory the variant's name gives the tree's own build, so a worker
adds the same few characters to the tree's path whatever the variant is called; its build records
which variant it built, and the lines of a sweep and of a `clean` name it. Each worker's build is made once again.

A build, a test, a step or an agent the harness starts in a worktree finds that worktree's repository or none: `GIT_CEILING_DIRECTORIES` tells git to
look no further than the worktrees root, and a `GIT_DIR`, `GIT_INDEX_FILE` or another variable of your shell that names a repository is not handed on, while
the settings you give git by `GIT_CONFIG_COUNT` - a trusted directory, a proxy, a credential - are. A tool that has Node keep its compiled code, as TypeScript's and npm do, keeps none there:
Node keeps it in the machine's temporary folder by each file's path, and a worktree's paths never come back. Set `NODE_COMPILE_CACHE` for the leg or the runner to have
it kept in a folder of yours. A command typed in a worktree that lost its `.git` is refused (13) wherever git
lists the worktree: under the root, under an earlier one, or where you put it with `git worktree add`.

Secrets and the run lock live only in the main checkout. A worktree receives the tracked
part of `.harness-config` through git but never the ignored part, so both resolve back to
the originating checkout. What a tree makes for itself - its runs' records, its mutation
workers in `.m`, its legs' copies in `.legs` - is ignored too, and kept in that tree.
The run lock knows a tree on this machine by where it leads, every link followed, so
worktrees kept on another disk through a worktrees root that is a link, and copies kept
through a `.legs` or `.m` that is one, are held, and asked about, as one tree however
a command spells them - a build before this one's too, since the lock keeps each tree as its
run spelled it. A tree is told with no separator after it, on this machine and on a host
alike: `/home/pi/repo/` and `/home/pi/repo` are one tree, and a run holding one holds off a
run asking for the other.

## Legs and hosts

A leg says what it needs, never where it runs: an operating system, a processor, and
optionally the emulator it runs through, which rules out running it natively. Hosts are
measured before anything starts: this machine first, then WSL distributions and ssh hosts
only for the legs this machine cannot take or would keep waiting, and a WSL distribution only for a Linux leg.
Each leg runs on the first host that can take it - its operating system, its processor and
its emulator - and is turned away there when that host lacks a program its command requires.

A leg that names no host and builds or tests leaves that first host only for one where it ends sooner: where it would wait
there for a slot, every host that can take it is weighed by the legs that hold and wait for its slots and by how long the leg took there
before, a build from nothing counted as such. Its line, and `placed` in `--json`, say which host was chosen and each one's estimate; a time
taken from another host is said as a guess, and the leg's next run there corrects it. A command that uses what an earlier one left -
`test --no-build`, `clean`, `--use-staged`, `sync --pull` - goes to the host that holds it, and is refused, naming that host, why, and
the command that builds it elsewhere (or, for `clean`, the host to wait for), where that host cannot take it: an older build is never tested in its place.

```json
{
  "defaults": { "localCopy": true },
  "hosts": {
    "wsl": { "Ubuntu": { "repositoryPath": "~/src/app" } },
    "ssh": { "mac-mini": { "repositoryPath": "~/src/app", "env": { "CCACHE_DIR": "/Users/dev/.cache/app-ccache" } } }
  },
  "emulators": {
    "rosetta": {
      "hostOs": "macos", "hostProcessor": "arm64", "processor": "x86_64",
      "launcher": ["arch", "-x86_64"],
      "witness": { "command": ["/usr/bin/uname", "-m"], "pattern": "^x86_64$" }
    }
  },
  "legs": {
    "linux-release": { "os": "linux", "processor": "x86_64", "config": "release" },
    "mac-x64-release": { "os": "macos", "processor": "x86_64", "emulator": "rosetta", "config": "release", "localCopy": false }
  }
}
```

```bash
dssharness legs                                       # every leg: where it runs, or why it cannot
dssharness legs --legs linux-release,mac-x64-release
dssharness host-exec --ssh mac-mini -- verify-git
```

Where this machine runs a leg itself, it works in its tree or in a copy of it kept in the tree's
`.legs`: said by `--local-copy` or `--in-place` on the command for one run, then by a runner's
`writesTree`, which works in place and is refused with `--local-copy` or on a leg a host would
run, then by the leg's own `localCopy` - `false` on a leg turns a
`true` default off for it - then by `defaults.localCopy`, and by none of them, its tree. The copy
is made from the run's one reading of the tree and kept
warm between runs, so a fold, a commit or an edit while the leg runs ends nothing of the leg's;
the first build in one starts cold, files git ignores are not in it, and `clean` removes it
(`help legs`).

No `host-exec`, sync, or leg's work in a WSL distribution that a host runs for this machine
outlives the command that asked for it. Stopping that command ends its legs on every host at once;
and a command killed where nothing closes its end of the connection leaves what it asked cancelled
within two and a half minutes, because the host stops hearing the beat this machine writes while
it is there (`help legs`). Only what holds a host awake between commands (`holdAwakeSeconds`) is
started to outlast the command that asked, and ends on its own seconds - and a leg's run on an ssh
host, which is held.

A leg's run on an ssh host is served there by a keeper of its own, apart from its connection, so
losing the connection, ssh or the machine ends nothing of it. The host holds it for 330 seconds
with the default settings - two keep-alives, the 45 seconds the waits between tries add up to,
and for each of the three tries the wake window and three connect timeouts - and this machine
tries the host again 5 s after the try that lost it, and again 10 s after that one, and again 30
s after that: it takes the run up where it
was, reads its result where it ended meanwhile, and starts it again where nothing of it runs, with
the leg's build directory cleared first where the host restarted under it. Each of the run's lines
comes framed by its length, so ssh's own words as a connection ends are never taken for one, and
the next try names the lines read whole. A run whose keeper wrote its result is read, after a
restart too, and never run again; one whose keeper ended with no result - killed, or stopped by
the host - is started again, the connection relaying it ended there and then; and a keeper's own
defect, recorded where its journal can still take it, or an end it recorded that the host cannot
read, is said as the run's end, never started again - one met once the run wrote its result is said
after that result, which is read, whether this machine relayed the run then or takes it up later; a
defect its journal cannot take is recorded nowhere, so a run that wrote its result is read as that
result, and any other is found gone and started again; a keeper whose record the host cannot read is never taken for one that ended, nor a run
whose output it cannot read for one that ended with no result, so the connection ends and the
next try finds how the run stands; nor is an earlier run whose keeper's
record or request the host cannot read taken for one that is not there: the host reads each field
that decides it alone, so one another build wrote is judged as any other, and only a new run that a
field it cannot read even so may concern is not started beside it, the connection ending with which
run, why and where its journal is - which may be removed once nothing of that run runs - and the
next try asks again. A run's journal the host cannot remove - a file of it held elsewhere - is kept
and said, with where it is and why, and the host removes it later, once nothing of that run runs: it
never fails what the host was doing. A run's journal is seen there whole or not at all: made under
another name and moved into place with what names its run, so a try that comes meanwhile never finds
the run gone while it may yet start; one the host cannot make ends the connection, the next try
asking again. A keeper the host's journal cannot take up - its record or its streams refused, or its
journal removed once it read the run's request, which nothing makes again - ends as the host's file
failure (exit 15); one whose journal was removed before it read that request finds no run kept there
and ends so (exit 10); and one whose streams fail as it serves the run ends in its own; none is its
own defect, nor recorded, so the next try finds the run gone and starts it again - unless it then
meets a defect as it ends,
recorded as the run's end where its journal can still take it, which is never started again - where
it cannot, nothing is recorded, and the run is found gone and started again. A keeper whose journal
refuses the record
of its run's stop records its own defect in that record's place, where the journal takes that, so
the run is said as that defect, never started again. A keeper that
ends with no report while the agent that started it relays it is said by that agent with how it
ended - its exit code and the last line it said, read off its own standard error, a failure its
work raised said there last, in the code that failure comes to - so the try is
recorded with that cause, in outages.jsonl and the ledger, and the leg's reason names it once the
tries are spent. A keeper the
host's agent started that has not recorded itself yet is untold: a new run of its leg in its copy is
not started beside it, nor is its run found gone - the try ends as the host's, and is tried again -
until it has recorded itself, or the agent that started it has ended and nobody has written to the
run's journal for its hold. A try that found the run going on and
handed on lines of it starts the waits over; one that handed on nothing, or started the run again,
waits the next wait, so a host that finds the run and cannot relay it spends the tries. A run is started
again at most three times in a stage, however the waits went: found gone once more, the leg is
unavailable. A sync and a log brought back are made again whole the same way. So is what a host is
asked before any leg's work there - which shell answers, where its programs are, what its DssHarness
says - with hosts lost at once waiting beside each other; but not a host that never answers at first,
which only its `wakeWaitSeconds` waits for, nor one lost while DssHarness was being installed or
updated there, which may go on there still. A build or a test that failed on its own is a
result and is never tried again; nor is the host's own DssHarness failing as a defect with no
report - the runtime saying an exception ended it after the agent's own started line, whatever
the code, or, where the program there gave a code of its own (over ssh none above 128), anywhere,
or exit 70 - which is said at once, in its
words; nor `host-exec`. A later try that meets an end no waiting changes - that defect, the
host's key or the login refused - ends the leg as that end always did, recorded `final` with what
ended it, never counted as a time the host was lost. Lost on every try, the leg is
`skipped-unavailable` and the run exits 21, though no other leg ran. Stopping the command still stops the run at once - the
stop is written to the run, then its input ended, so nothing waits on the host's answer and no try
follows - and a stop while the leg waits to try the host again ends that wait at once, leaving the
run held there; a run whose dispatcher was killed, or left so,
stays held until the hold ends, or until this machine next asks that host a run of the same leg in
the same copy, or one into the same room - the filesystem the leg's build fills there. A host's
restart is told on every system, a Windows host's by its boot count; a Windows host's ssh server
may end the keeper with the connection, so the work there may be started again rather than taken
up. Each try is said as it happens, on the leg's line, in `--json` (`outages` beneath the leg,
`outageRecords` beside the legs, and in the run's `run.jsonl` as its legs run) and in
`<run>/<leg>/outages.jsonl`, written as each try is made (`help legs`).

A host's section can also give its own `buildCores` and `testCores`, and an `env` that every
process a leg starts there sees - each build phase, the test runner, each step of a runner - as
the lowest layer, beneath the variant's, the test invocation's and the runner's own. A `PATH`
set there is where that host finds those programs, so none of them is required of it before a
leg starts: each is the run's to find - except in a developer environment, whose `PATH`, built
over the host's, is looked in before the leg starts. A directory a tool's `minVersion` raised
goes ahead of it all the same (see below).

A toolchain can name a developer environment that its legs start in, declared once and set up on
the host that runs each leg, over that host's `env` and beneath everything more specific:

```json
{
  "developerEnvironments": { "visualStudio": { "kind": "visualStudio" } },
  "toolchains": {
    "msvc": { "platforms": ["windows"], "generator": "Ninja", "env": { "CC": "cl", "CXX": "cl" }, "developerEnvironment": "visualStudio" }
  }
}
```

Every host a leg might land on is asked, through Visual Studio's installer, whether it has an
instance with `requiresComponent` - the C++ build tools unless another is named - and one without
turns the leg away as a tool missing; one that could not look leaves it unavailable. On the host
that runs the leg, the instance its survey found has its `vcvarsall.bat` run once for the leg's
processor, cross-compiling where the host's differs, and what it set is what the leg's build, tests
and runner steps start with. A `vcvarsall.bat` that fails, prints an `[ERROR`, or sets up another
processor fails the leg before anything of it starts. The programs the leg starts are then looked
for on the `PATH` it set up - Visual Studio carries `cl` and `link`, and CMake and Ninja with its
CMake component - and one missing there skips the leg as a tool missing, named, before anything of
it starts. The leg's line names the environment -
`developer environment: visualStudio (Visual Studio 18.0.11205.157, MSVC 14.50.35717, amd64)` - and
`--json` carries it as `developerEnvironment`.

A developer environment may also hold its legs to one MSVC toolset, with the optional
`toolsVersion`, named as `VC\Tools\MSVC` names its toolsets: by two numbers (`14.44`), for the
newest of that line, or by all three (`14.44.35207`), for that one - for a compiler that accepts
only some MSVC releases, such as a CUDA toolkit's `nvcc`, which refuses one newer than it knows.
Left out, `vcvarsall.bat` sets up the instance's default toolset. Only its form is checked when
`config.json` is read: no toolset is built into the tool. The survey then takes the newest instance
holding a toolset it names, with the newest of those, and a host with none turns the leg away as a
tool missing, naming what each instance holds. `vcvarsall.bat` is run with `-vcvars_ver=` and that
toolset, and one that sets up another fails the leg; the leg's line names the MSVC set up. Two
environments of one kind keep two toolsets apart on one machine:

```json
{
  "developerEnvironments": {
    "visualStudio": { "kind": "visualStudio" },
    "cuda": { "kind": "visualStudio", "toolsVersion": "14.44" }
  }
}
```

An ssh host's connection data lives in its own directory under `.harness-config/sshItems/`,
which git ignores: an `.env` naming the address, the user and the port, a `.key`, and a
`known_hosts`. `config.json` declares only the directory names, under `sshItems`, so the
tracked configuration never carries an address, a user, a key path or a credential. A WSL
distribution has the same shape under `.harness-config/wslDistros/`. ssh runs in batch mode,
so it never waits at a prompt, and at its own log level whatever your ssh configuration asks,
so a quieter one never hides how a session broke; a key other users can read is refused before anything
connects, with the command that fixes it; so is an `ADDRESS` or a `USER` that starts with `-`,
which ssh, or a command its configuration runs with it, would read as an option of its own, and
ssh is given `--` before where it connects. An item's `.env` may set `REPOSITORY_PATH`, where
that host keeps this machine's copies, over the `repositoryPath` the shared `config.json`
declares - so two machines reaching one host each keep their own - held to the same rules and
read by every command that touches a host's copies; a key the item is not read for is refused,
naming the ones it is. `legs` names each host's copy of the tree it was typed in and what set it,
and each WSL host's distribution, which a run line writes as `{distribution}` on a WSL leg or
`{distribution.<item>}` on any leg (`help secrets`, `help runners`).

Every WSL distribution and ssh host runs DssHarness itself, installed from nuget.org at
this machine's exact version: a host that is behind is updated, never downgraded. Betas are
released on GitHub rather than nuget.org, so a host is handed one as any build not from nuget.org:
a build you packed yourself and installed from the folder it is packed to is copied to the host over
the connection and kept there beside the installed release, which it leaves as it is (`help legs`).
It keeps its records there in its own folder, so the two do not count each other's heavy legs.
A leg whose host's DssHarness fails as a defect (exit 70) with no line for it is
`poisoned` - the harness failing, never a host that could not be reached - naming the host, the
code and what it said; where it failed so before anything ran there, the leg is started there once
more first, and the line says what the failed start said (`retried once: ...`), whatever the leg
then reached, as does what ends it with no line - as is a WSL distribution's check of a heavy leg
before this machine takes its slot, which fails so again as the leg's `poisoned` line, with no slot
waited for, and whose failed start the leg's line says too. A defect the host's command met in its
own end once the leg had its line leaves the leg its verdict - `poisoned` among them, whose exit 70
is the same - and is said on its line after its own words as `<host>: <defect>`, as the host's
`--json` document says each, in `metAtItsEnd`: every `--json` document whose command's own end met a
defect of the tool names each there, and is without it where none was met. A host lost under the leg's work, with
no word of how it finished, is no defect: it is tried again, and every try is on the leg's line and
in its `outages` (see above) - and so is a piece of a file its sync carries, or a file it carries whole, that arrives otherwise
than it was sent (its bytes hashing otherwise, cut short, out of its turn, or reading back otherwise where they landed), the connection's, never
the leg's failure (`20`). `install-missing-tools` installs the .NET 11 SDK where no `dotnet` of the host has one, and everything `tools` declares an
`install` for, on every configured leg's host; a `tools` entry with no `install` is an
allowlist entry, reported when missing and never installed. An install that needs a superuser
takes the password from that host's own `.env`, as `SUDO_PASSWORD`, and asks for it at the
terminal when none is declared — once per host, held in memory for that command alone and never
written anywhere. A run with no terminal, a run answering with `--json`, and a run given
`--no-prompt` all refuse instead, naming what would fix it; running the harness as root needs no
password at all, which is usually the answer in CI. An entry may name the platforms it
is needed on — `"platforms": ["windows"]` — and a host whose platform it does not name is never
asked about it, so a repository can declare both a Windows compiler and a POSIX one. It may
narrow that further, to `toolchains`, `legs`, `processors` and `emulators`, so `cl` scoped to
`msvc` is never reported missing on a MinGW leg of the same machine. A `minVersion`, written
`major.minor.patch` and read with the entry's `probe`, holds every copy a leg could start: the
first copy that meets it - on the `PATH`, then in the searched directories - is the one every leg
on that host starts, its directory put ahead of the `PATH` where an older copy comes first, and a
leg the tool is declared for is turned away where every copy is older, naming each and the
`install-missing-tools` command that installs one (`help host-tools`). Each leg is told about a tool
as it will find it, by the survey `legs` runs on its host: a leg whose toolchain names a developer
environment, on the `PATH` that environment sets up there for its processor, so `cl` is found
where Visual Studio keeps it - and every other leg on its host's own `PATH`. A tool is installed
exactly where a leg would be turned away over it: an install runs once on a host, whichever of its
legs asked first, and each leg is then told what it finds; a tool the survey could not establish
is unknown, and nothing is installed for it. `--dry-run` asks every host and installs no tool,
naming each command that would run; the survey it asks puts DssHarness on a host as `legs` does,
so a host with no .NET SDK yet has every tool unknown. `sync` creates the host's copy
of the tree it runs in and keeps it in step, deletions included: the main checkout's at the host's
`repositoryPath` (or its item's `REPOSITORY_PATH`), and each worktree's beside it, so worktrees do
not wait for each other on a host. A first sync makes the directories the path names that the host
does not have yet, so `~/src/app` needs no `~/src` made by hand.
A `run`, `test` or `build` whose legs reach a host says, before anything syncs and whether or not
`--legs` named them, each leg and where it works: a host's leg the tree here and the copy on that host
it syncs to, as `legs` says the copy's place; `--json` carries them as `copies` beside the legs.
The copy's git HEAD names the commit this tree is at, so a step that asks git about HEAD is answered
on a host as it is here: the commit alone by default, and every commit behind it with
`"sync": { "history": "full" }`. A clone the sync took over has its HEAD moved, detached, where it
names another commit, and no branch, tag or commit of it changed; given a commit without the one
before it, git reads it as a shallow repository from then on, which the sync says, with what undoes
it.
Each file lands in the copy as one that can be run, or one that cannot, as git has it here: by its
execute bit, or, where git goes by its index (Windows, or `core.filemode` false), as the index records it, a submodule's by its own - on
Windows `git add --chmod=+x <path>` records a script so. A script a step starts by its path then starts on
a host too, git shows no file changed for it there, and a file whose execute bit alone differs is written by
the next sync, a copy an earlier version made among them. A file system that keeps no execute bit is never
found changed for it. A submodule is a repository of its own in a host's copy, as it is here: its HEAD at the commit it
is at here, and `git status` there shows it changed only where it is. It is given as much of its history as the tree's
own is. One the tree no longer has goes with its repository, where a sync made that; one somebody else made there is
refused (13), naming it, and nothing is deleted. A linked worktree of the tree's own repository
kept in it is left behind, and named, and so is the checkout of a repository that stands elsewhere: a linked worktree
of another repository, or a clone made with `--separate-git-dir`. Neither counts among a build's inputs, and no agent is
handed one's files. While isolated work writes the tree, a clone of that second kind put there since is not believed:
its files cross as plain files, and the sync says so. Any other repository in the tree that no index records - a clone
with a `.git` directory of its own -
is carried with every commit behind its HEAD and every tag, whole the first time and what is new after that, and
`git status` there shows it untracked, as here; a shallow one crosses as shallow, and one cloned with a filter that
lacks objects of its history with its HEAD's commit alone, and the sync says either. One a sync did not make is left to stand once the tree has none there. With `"history": "full"` the tags
of the tree and of its submodules cross too, and a tag made in a copy a sync made is gone at the next sync. A submodule not checked out
here is an empty directory there, and `git submodule update --init` there clones it from its address in `.gitmodules`,
a relative one read from the copy's own place.
Deleting a worktree removes its copies from the hosts that hold one, and fails, naming it, while one
stays. A file of any size crosses, either way: one larger than 8 MiB a piece at a time, all of them over
one connection, each piece checked against the hash taken where it was read, and put in place only once
all of it has arrived as it was read. A connection that is lost is made again after 5, 10 and 30 seconds, and the
file goes on where it stood, each piece that arrived proved by its hash; so does the next command, where all three
tries failed or you stopped it. Small files share requests both ways. The files a sync deletes there go in as few requests as their paths fill, 8 MiB
each, and each is said as it is deleted; one that cannot be is named, with the others deleted all the same. An
emulator counts only once its witness proves it runs programs for its processor.

`legs` runs the witness of each emulator the selected legs use, and every command that reaches
a WSL distribution or an ssh host installs or updates DssHarness there, as `config.json` declares. That is the
trust building the repository already asks for. Run `dssharness help legs` for the rules.

## Freeing the disk

What nothing uses any more goes by itself: a slice's agent, with its worktree and builds, as it is folded in or given up; and as
a run ends, on this machine and on each host this repository's records name, the copies finished runs kept, the copies hosts keep
of worktrees that are gone, and the copies and workers of variants no leg names any more. Builds of such variants in a tree of yours
are left, for a file of yours may lie in one: one line says how many and how large, and `free-disk` removes those you choose. The run's end says what was freed, where and how
much, what stayed and why, and which older runs stand unfinished, with the command that gives one up. For all the rest:

`dssharness free-disk` lists what this machine's repositories hold that can go, and deletes what you choose of it:

```bash
dssharness free-disk                                  # list, ask, delete what you choose
dssharness free-disk ~/work --older-than 30           # also the repositories below ~/work
dssharness free-disk --machines all                   # this machine and every host configured
dssharness free-disk --keep ~/work/app                # never recommend anything of this one
dssharness free-disk --json                           # list alone, each item with its id
dssharness free-disk --listing <listing> --delete <id>,<id>
```

It looks in the repositories a command of the tool ran in on this machine and in those below the folders you name, and
nowhere else. The first time it meets a repository it asks whether you keep it; nothing of one you keep, or have not
decided on, is ever recommended. Then it lists the records of runs, builds, copies, worktrees, orchestrators, codebase
graphs and what a build left that git ignores (`bin`, `obj`, `target`, `node_modules`), each with its size, when it was last
written and why it is recommended or not. A whole repository is listed too, never recommended, and can be chosen only where nothing is
lost with it, or with a submodule of it: it says how many files are not committed, how many commits no remote has, or what else it alone holds. So are worktrees git
records that DssHarness did not make, and copies a sync left on this machine that no settings name any more.
It tells the largest as it meets them. The list then has the largest first, a line each, and one line for the smaller ones of
each kind together; `--json` has every one. You choose numbers and ranges, or `recommended`, and type one `yes` to the total.

What a run holds, a worktree with work not committed or on no branch, and an orchestrator a resume goes on with cannot be
chosen. Each item is looked at again right before it goes; one that was taken meanwhile is left and said. With nobody at a
terminal it lists and asks nothing, and a deletion takes only ids of a listing made on that machine less than a day before. An
agent may list, and neither deletes nor marks. `--machines` looks at your ssh hosts and WSL distributions too, side by side,
each by the DssHarness there: every item says its machine, a choice may span them, and one that does not answer is said. `dssharness help space` has the rules.

Your own Claude Code can do it with you: the server you give it the codebase graph by
([below](#the-codebase-graph-on-any-checkout)) also has `free_disk_list`, which only reads, and `free_disk_delete`, which takes
ids of a listing and deletes only what you tick in the form your client then shows you. A client that cannot ask you deletes
nothing and gives you the command to type. The agents of a run have neither tool.

## The codebase graph on any checkout

The graph the workflows' agents navigate by - who calls a member, what a change reaches, where a value is decided -
answers you too, with no run:

```bash
dssharness query-codebase-graph --uses OrderService IOrderStore.Save
dssharness query-codebase-graph --find OrderService
dssharness query-codebase-graph --impact OrderService.Place
```

`--uses` gives every use of all the names at once: each file, the declarations in it that use one with their own lines, and each
line that calls, makes, reads or names it, with its text. A type is asked with its members. A name in a comment or a text is counted, never taken for a use. With
`--also IOrderStore.Load` only the members that use that too are given, each with its uses in the order of its lines.

An answer begins with `this answer may be partial` where code that is not bound could add to it - its language's tool is not
installed here, or one project's is not, a build ran without what its generators write, a file in no build writes the name, a
file could not be read -, with why and what to do; a C# file that writes the name under an `#if` no build takes among them; `--json` lists the same as `notBound`, which is null where nothing was answered:
a symbol that is no one node, a page past the last. "None" stands alone only where all
the code that could name what you asked of was read and bound, and a line's `0 known caller(s)` is of what is bound.

The checkout needs `dssharness init` once. Its graph is kept in its own `.harness-config/graph/`, which ignores itself;
a linked worktree keeps one of its own. The first ask makes it, from the newest graph of the repository where there is
one and else reading every file, which takes minutes in a large tree. Every later ask syncs it first, reading again only
the files that changed, committed or not. The line `graph: <directory>` says where it is. Delete the directory to start again.

To give the same graph to your own Claude Code, type once in the checkout:

```bash
claude mcp add --transport stdio dssharness -- dssharness query-codebase-graph --serve
```

It then has `graph`, with the read operations alone: it edits nothing and needs no run. Beside it stand the two tools of
[`free-disk`](#freeing-the-disk). The server serves the
checkout it is started in, or the one `-C` names, loads the graph once, at the first call, and syncs it before each
answer. A client that asks for a call's progress (MCP's `progressToken`) is told how many files are read, of how many,
while the first call makes the graph. `dssharness help codebase-graph` says what each operation answers.

## Only the tests you affected

```bash
dssharness test --affected                 # since your branch left the default branch
dssharness test --affected HEAD            # what is not committed
dssharness test --affected v1.2 --legs a,b
```

The checkout, committed or not, is compared with the commit where its history left the one you name - a changed file
marked assume-unchanged or skip-worktree as any other - and the changes are
asked of the checkout's own graph (above), with no workflow and no run. Each leg then builds and runs, of the tests its
own runner lists, those the changes reach by references known to be of one declaration - in C# as the compiler bound
them, in any other language as its code's own names and imports lead to it: here, in WSL and on ssh hosts alike. C# is
bound by the compiler of the .NET SDK its build runs, from .NET SDK 10 on: that is the SDK that builds it, and a project
may still target `net8.0` or .NET Framework. Where `global.json` names an older SDK, nothing says what the code names,
and a change of a project runs every test of it and of each project built on it, the answer naming that SDK. So it is of
an F# or a Visual Basic project, whose code the graph does not read: a change of a library it uses, of its
code or of its project file runs every test of what is built on that project, and the answer says so. A test
of ctest's may be a program of its own, with a `main` and no framework: it runs where that `main` comes to what changed,
as CMake says which files each program is compiled from and links - its `main` may be a library's - and ctest which
program each test starts. Of several definitions of one function a program runs the one its linker takes, and it runs
what a shared library it links does as it loads. Where the changes come to what a test file runs as it is loaded, as a
`describe`'s body, and to none of its tests, the first of them that is not skipped runs, for a file that does not load
fails them all alike. A changed `CMakeLists.txt`, `.cmake`, preset or `.in` file,
or another CMake says it configured from, chooses by the build itself, configured as it was before the change beside the leg's own and held against it: a test
that is new or registered otherwise, and each whose program is compiled or linked otherwise; every test runs, saying
why, where neither ninja nor make builds the leg or the tree as it was cannot be configured. A changed schema or grammar that a custom
command takes in, or a changed program of your own that one runs, runs the tests of what is made by it, as the steps of ninja or make say it, or what MSBuild recorded where
Visual Studio's generator builds the leg, and every test, saying why, where that is not all there; any other generator's leg runs every test for each changed file that is no source. A file a link takes in, or a command after it copies, as `POST_BUILD` copies data,
runs the tests of that program; so does one an assembler's source takes in, where ninja builds the leg. A program that runs its own tests, as GoogleTest's, and is no test of ctest's, runs
all of them where a command or a CMake file changed makes it otherwise. A test of ctest's whose command names a changed file by its path runs
too. A leg whose changes reach no test is skipped and does not fail the command; one nothing can choose on - its runner
is one no shard way serves, as cargo's and go's, or could not list its tests - runs whole, its line saying why.
`--exclude`, `--label` and `--shards` work beside it; `--filter`, `--prove-shards` and `--use-staged` are refused.

Of a class of tests the .NET runners are given the tests a change reaches, and those the plan names, alone; the plan names a
whole class by its own name. A unit runs whole where its runner is given no less - a file for jest, vitest, Playwright, Cypress, Dart
and `node --test`, a class for PHPUnit and Pest - and the line says so.

Each leg's line says how many units were chosen of how many it listed, how many of its tests run and which units run whole for
some of their tests, or that it ran whole and why. The run's directory holds all of it: `affected-ask.json` each test reached, by what path, and each change that
reaches none; `<leg>/affected.json` each unit the leg chose and the changes that chose it (`<leg>/host-ledger.json` for a
leg another machine ran). `--json` gives each leg's choice as `affected`. `dssharness help affected` says the rest.

The list is read a page at a time - each test, the changed member that brought it and each step between - while the run
works and after:

```bash
dssharness read-run-state 20261022-035935-e6571255 --raw affected --lines 50
dssharness read-run-state 20261022-035935-e6571255 --raw affected --lines 50 --from <next>
```

## Submodules in an agent's worktree

An agent's worktree holds each submodule its commit records, one inside another too, at the commit recorded. So its
legs build a project that needs that code. Each is a repository of its own there that borrows the objects of the main
checkout's.

- **Fetch them first.** DssHarness fetches no submodule. Run this in the main checkout before a run:

  ```bash
  git submodule update --init --recursive
  ```

  One the main checkout lacks, or lacks that commit of, is an empty directory in the worktree. `create-agent` says so
  with the command that brings it, and the agent is told the same. Worktrees made after it hold it. A live agent's is
  given it when `rebase-agent` next moves its base to a new commit; until then, make the agent again.
- **The recorded commit counts,** never where a submodule stands in the main checkout. To give agents a newer one,
  commit it in the main tree; `rebase-agent` brings it to a live agent. `refresh-agent` and `seed-agent` hand over
  nothing of a submodule.
- **An agent changes one only where its work names it** - see below. In any other its file tools refuse a write and no
  fold takes one. What a program changed there `fold-agent` names, file by file, and leaves; `rebase-agent` names what
  it discards where a submodule moves or goes.
- **A find or a search over the worktree does not look into a submodule,** and its answer names each it left out. An
  agent searches one by giving its directory. The codebase graph holds none of a submodule's code.
- **A worktree of yours** (`create-worktree`) holds each as an empty directory, as git leaves it, until you run the
  command above in it.

A submodule in a host's copy is told in [Legs and hosts](#legs-and-hosts).

### A run that changes a submodule

A run may change the code of a submodule. Its work goes to a branch and a pull request of that submodule's own
repository, and the main repository's branch records the commit. You merge both.

1. **The plan names it.** A work item owns a path in the submodule, such as `libs/parser/src/**`. A pattern that does not
   spell the submodule's path, such as `**/*.c`, names none. The question that approves the plan shows each repository
   the run changes, by the address its remote is pushed to, and your answer approves those alone. Where that address is
   over ssh, the question also says what your ssh configuration makes of it: the server and port the push really goes to
   where that is another, and the host it goes by way of (`ProxyJump`). git's own ssh is asked (`ssh -G`), which connects
   to nothing. Where a `ProxyCommand` leads there, or ssh does not say, the question tells you that the server cannot be
   told. What a `ProxyCommand` reaches is not followed. Where work made later names another - a further round's, the recovery's, a plan update's - the run asks you before anything is written there: `yes`, `no`, which fails
   that step, or `abort`. An approval given beforehand - by `preapproved`, by the request's own words or by an answer in the
   configuration - approves no submodule, for nobody saw which repository it is: **an unattended run stops and asks at the first step that names one**.
2. **The plan's check finds what would stop it,** before an agent is started: the submodule must stand in the main
   checkout at the commit recorded, and have a remote this user may push to. The remote is asked by a push that sends
   nothing (`git push --dry-run`). A rule the remote has for a branch shows only in the push itself. What is in the way
   you are asked at once - a remote that is pushed to more than one repository, or fetched from another than it is pushed
   to, and one that names no default branch, among it: `retry`, once you put it right, `without`, which has the plan made anew without the submodule,
   or `abort`.
3. **The item's agent writes there,** and its fold brings the change to the main checkout's own checkout of the
   submodule, file by file, as it does for the main tree.
4. **The commit step commits in the submodule first,** then in the main tree, whose commit records it. In the submodule it
   commits on a branch named `dssharness-<run>`, numbered where the submodule has one of that name. No branch of yours is
   moved.
5. **The push step pushes the submodule's branch first.** Where that push is refused, nothing of the main repository is
   pushed and the step fails, as any refused push does; run again, it goes on with what is left. It never forces a push
   and never pushes to a branch somebody else made, nor to the one the remote says is its default. Where the remote says
   none, nothing is pushed. One whose work that default branch holds already, for you merged it meanwhile, gets no branch
   and no pull request again.
6. **The pull-request step opens the submodule's first.** The main one lists them in the order to merge them. A
   submodule whose remote is on no forge has its branch alone.

No step commits, pushes or opens a pull request in a submodule nobody approved, or whose remote, or the server ssh takes
its push to, has changed since. What the harness writes there names nothing of your main repository: no name, branch, path or address, for others may read it.
The pull request's title and the commit messages go there as they are written, so a workflow that names your repository in
them says it there too.

Merge the submodule's pull request before the main one. A merge commit keeps the commit the main branch records. A squash
or a rebase replaces it, so after one, run this in a checkout of the main branch's pull request:

```bash
dssharness follow-submodules
```

It asks the forge which commit each submodule's pull request was merged as, records that one in one commit, and pushes the
branch. It says so where nothing is to be done or a pull request is not merged yet, and it never writes a default branch.

A run may change any submodule its approved plan names. To allow only some, list them in `config.json`; an empty list
allows none:

```json
"submodules": { "mayChange": ["libs/parser"] }
```

The codebase graph holds none of a submodule's code, so the tests a change there affects are chosen as for any file the
graph does not hold. The submodule's own tests run only where one of your legs runs them.

## Workflows

A workflow is a flow of typed steps that depend on one another by name - triage, a plan, builds,
tests, reviews, a pull request - declared by name under `workflows` in `config.json` and defined by
a yml file of its own, `.harness-config/workflows/<name>/<name>.yml`, whose directory holds every
file the definition names: its agent files, its prompts, its schemas. This tool ships two: the
implementation workflow, which the config `init` creates declares, and `shard-tests`, which builds a
way to run a leg's tests in shards and does nothing else. Where `config.json` declares
`implementation`, `init` writes each of its files that is missing - the whole set where the
repository has no definition of it yet, and where it has one only the shipped files that definition
names, the workflows it uses among them - a shipped one taken out whole read from the copy `init`
writes, so it comes back whole in one run - so a file taken out with its step stays out - and keeps each one that is there, whatever it holds, so an `init` that stopped part way is finished by the next - where a file is
missing and the definition there does not read, or uses a workflow of the repository's that does not
resolve, init refuses (12, naming each problem; 16 where it cannot be read), since
which files it names cannot be told; nothing that exists is
overwritten unless `--update-workflows` asks for it, and a config that does not declare it gets none of it. A config written before
workflows declares none: add `"workflows": ["implementation"]` and run `init` to have it. `init` does the
same for `shard-tests`, where `config.json` declares that. A file a
repository's own definition names that this tool ships elsewhere now - one of the item pipeline's,
moved into its own folder, which an older release shipped beside the definition - is not brought
back, for this build's copy is written for the new layout, and `init` says so in a note, naming
where it ships it now. A file of that older layout still there that the definition reads no more -
a prompt the repository made its own before the move - is read by nothing, so a change made to it
reaches no step, and `init` says so in a note, naming the file read now.

A new version ships its workflows changed, and a repository's copies stay as they are until it asks.
`init` and `validate-workflow` say in one line how many files are as an earlier release shipped them
and how many are edited (`shipped` in `validate-workflow --json`), and `init --update-workflows`
brings the first to this version's. An edited file is never written over: this version's is put
beside it as `<file>.shipped-<version>`, once for each version, to compare with and delete. A file
nobody edited is told by its digest, line endings aside: whatever writes a shipped file - `init`, its
update, `export-workflow --shipped` - notes it in `shipped-files.txt` in the workflow's folder, one
line a file. Commit it; a line lost in a merge only makes its file count as edited, and so is every file of a workflow with
no such record. The workflow, and
each other `config.json` declares that uses it, is held as it would stand before anything is written:
where one would not hold, or could not be checked to its end, none is written over, the problems are
said, and the command ends 13. A dry run (`--dry-run`) fetches nothing: of one that uses a remote workflow it says
that whether it would hold is told as the update is made. A file that cannot be replaced ends the command 16 naming
it, and an end part way, a stop's included, names what was written by then. Files a newer version of this tool wrote are left to that version, and
said to need it. A run reads its prompts, agents and
schemas from the main checkout as it goes, and goes on only under the definition it began with; so
there a run that is not done, a failed or stopped one too, refuses the update (13), named with the
commands that resume or delete it. In a worktree the update is made, and its merge changes the files
for such a run the same. A run started in the moment between that look and the writes is not seen.

A step that says `on` is a handler, raised by another step's ending: what depends on a step that failed waits for every
handler of that ending to end - one that failed once its failure is decided, never while it asks, the recovery works on
it or a run it stopped is still to resume - while what depends on a step that ended done starts beside the handlers its
success raised. A handler with handlers of its own has ended once those have, so its `then` sends the run back only
after them. A handler that is a group runs as any group does - with `forEach` once for each item, with `repeat` round
after round until its `until` holds or its bound is met - and has ended once all of it has; in each of its steps no other
ending raised, `visit` is the handler's own visit and `source` the step whose ending raised it. One answered `retry` is a
new visit raised by the same ending, which waits on it, and a step run again as a new attempt raises its handlers anew,
for that attempt's own ending. A `fail` answer at a handler's bound after a failure gives that ending up: the failure
stands, and the ending waits on none of its handlers any more. Where the run is sent back over the step
itself - by another step's `then`, an amended request or an answer - what its ending raised is left with it, and what such a
handler asked is asked no more; one raised once that is decided is not begun.

A step gives a failure nothing handles to the workflow's `recover` by saying `onFailure: recover`,
itself or through a group around it: steps written once that find what went wrong and put it right.
When they are done the run goes where the recovery's `onSuccess` says - `failed-step`, the step that
gave it its failure, which runs again from where it stopped, a handler (a step that says `on`) as a new visit raised by
the ending it answers, which waits on it, once its agent has taken in what was put right - once: the visit's own record says what it sent the run back to, whatever
became of that since, and nothing is sent back into a work item a plan update is bringing to rest - and a failure of
the recovery's own
work does what its `onFailure` says once its steps' retries are spent: `pause` or `stop` - never the recovery again, which would be it calling itself. A
`refresh` or a `rebase` among the recovery's steps may say `of: source`, and no other step may: it is never scheduled,
but raised once for each step a visit sends the run back to, at the moment it is sent back - the failed step as the
visit ends, or a reporter once the last issue that stops it is settled, whatever settled it, a duplicate's triage that
ends later among them - and works on the agent that step works in, where that is open; the step runs again once it has
ended. So a step that runs again in an agent's worktree runs on what was put right in the main tree, its remedies'
folds or a person's own mending; one that works in the main tree raises none. It names no `dependsOn` and no `when`, and
nothing depends on it. The implementation workflow's recovery declares one (`take-in`), and so does the shard-tests
workflow's. A step
that fails again comes back by its own `onFailure`, until it passes or a person is asked; past
`maxVisits` the run asks, with the advisor's recommended fix - counted for each step's failures and
each issue on its own, so the recovery takes any number of them. What a fix brings about is counted
with that fix, too: a failure or an issue met where `maxVisits` fixes stand one behind the other, whatever each of
them was for, is asked about in the same way, the question naming what was fixed before it, in order. `more`, or `fix`, gives
one fix, and what is met behind that is asked about again; a configured `more` is counted along that line, never anew for each
issue. Fixes that stand beside each other, none brought about by another, are any number. Nothing begins the count again: not a new round, not a plan update. A loop stops at its own bound - a
repeat's, a handler's `maxVisits`, the recovery's - and those bounds, `amend.maxAddedIterations` (the
iterations and rounds plan updates add over the run, but for one a person's own answer to a `disagreement` opens) and `maxInstances` are the only ones: a step visited
again for what is no loop, a triage for each issue reported among them, is refused only where it would
pass that cap, never for how often. Where the answer that let one go past its bound is changed
(`answer-orchestrator --again`), the recovery's next visit is made on the answer as it stands when
that visit is made, while a repeat's, a handler's and the run's budget keep what the answer carried out
gave them; nothing that already ran is taken back. A reasoning step is never recovered: a
failed agent is tried again (`retries`, waiting `backoffSeconds`, twice as long each time) and on
each model of its fallback, quota or a provider that fails pauses the run where it can resume, and
what still fails is asked (`onFailure: pause`). The implementation workflow says all of it on its steps, so a run of it
ends done or asks only what it must. It builds first - a `build` step, which fails red and is taken by the recovery and
built again - and makes its codebase graph after that build, beside the CI read, passed over where it cannot be made.
Where one of its `test` steps has `shards`, as none does until a repository adds them, it next builds each way to split
tests that this needs and nothing gives, before it reads its request.
Its baseline waits for the approved plan: before any item is built, it runs the tests the plan names that are there
already (`planning.check.existingTests`) on the code as it is, and is told to each who judges a red test after it - a
builder's repair, the recovery's diagnosis and the self-audit - to say where to look: a test red there too, failing the
same way, has a cause older than the items, and is never left red for it. It says nothing of a test an item has still
to write (`newTests`) or of one named later, its red is no
failure, and where it could not run it is passed over and what it would say is unknown. Every reason
step after the graph is served from it as the twenty-run measurement of 2026-11-11
set each type's value (graph arm against `graph: off`, five requests on this repository and five on a
small C repository, the same models and efforts): the steps that work on code keep the tool - the
implementer and everything that resumes it, the six reviewers, the self-audit, the diagnosis, and the
pre-existing-issue triage - which that measurement never served: raised outside every step's waits, it was given a
graph only once a raised step was given the run's as the recovery is, where a graphify step of the run has ended done -
the reviewers, the self-audit, the diagnosis and
the steps that verify and fix starting their packs from their changes (`graphFrom: changes`); the
request triage and the plan of a fix, which read the code to answer, are given the tool by default too: the triage
measured costlier with the graph while a map and a pack were pushed at the head of each step, and neither is any
more; the plan audit and the item audit, the plan audit's agent on a later round's items,
say `graph: tools` - measured with no graph before the graph's `sites` was
built, they are given the tool, for a class's sites they search are what `sites` answers, beside their
own text search; the prioritiser and a review's scope are given the map alone
(the scope's whole overhead a fifth of a cent beside the review rounds it steers); and the scribe's
steps, which write the run's records, ask none of it (`dssharness help codebase-graph`). The planner
keeps the tool, its default, as it was: the measurement found it costlier with the graph and did not
move it. Pull, not push: a step with the tool is pushed nothing of the graph. A later measurement (the
graph arm against `graph: off`, the same requests) found the repository map and the context pack pushed
at the head of every graphed step's first message - some 4,000 tokens - all but unused: a step's work
touched 0 to 2% of its pack's nodes in the triages, the reviews and fixes and the diagnosis, 10% in the
planner and 35% only in the implementer, on three samples; no step asked the map for a page; and the
two only added to the input, 60% to 98% more of it in those steps. The graph is given only where it saves money and
time and raises quality, so the tool's `map` and `pack` serve their pages when asked, from page 1, and a
step that wants its pack pushed says `graphPromptTokens`; a step at `graph: map`, which has no tool, is
still pushed both, for push is its only way to see the graph. A side-task, whose agent has the tool wherever it has its graph, is
pushed none of it either, on every client: each message reaches the agent as the person typed it, its pack made from it for
the tool's `pack` and `find`'s ties, both made as they are first asked, and the map asked of `map`. What a graphed step is given never cuts: the repository map of its ground of reads is paged
whole under `codebaseGraph.mapTokens`, made once - as it is first pushed or asked for, never at the
start of a step pushed none - and read as it is by every step of the ground - page 1
the header and the whole lines that fit that size, and, where more pages follow, a last line naming
which page of how many and where the rest is, asked of the tool's `map` - and the pack is paged the same way, under
`graphPromptTokens` where a step pushes it and 3,000 tokens a page where a step with the tool pushes none,
the pack made and each page laid when it is first asked of the tool's `pack` - its last line says that more follows,
never how many pages, for a prompt's words match most of a large repository - and of the graph as the step
began with it, whatever was edited or synced since; and the changes a
conversation gone on with is told of its `changes`.

A recovery is paid for what a change of the code can mend, and for nothing else: a build or a test that
failed, a mutation arm that survived, an output the build should have made. What no change of the code
mends is a person's, and is asked of one at once (`failure`), with no agent set to it and no model asked for advice: what this tool
itself refused, a file or a disk that refused, a tool that is not installed, a configuration that does not
read, a defect of this tool. The question says what refused, and is answered `retry` once it is put
right, `fix` to have an agent mend it after all, where the workflow has a recovery that reads what you say, or `abort`. A recovery of your own that only asks - each step a
`pause` with `person: true` - takes it instead, in your words. What goes by itself - a lock or a place another run
holds, a file another program has open - the run waits for and tries again by itself, first after 2 minutes, then twice as long each
time up to 15, its question open beside the waiting, for you to answer sooner. A build or a test stopped part way, by something outside or for the room
it left on the disk, is run once more after 30 seconds, and where that is stopped too, you are asked. A file of the
repository that was refused - `config.json`, an action - is the code's only where the work item whose
step met it changed that file itself; broken before, it is asked of a person. Files that moved while the
tests ran are tried once more, and go to the recovery where they move again. Where one leg is red and another was refused, the red
goes to the recovery, which is told of the other. A leg's line in `--json` says it where its verdict does not (`mend`: `by` is `code`, `person` or `time`, and `file`
the file refused), and so does a run that ended before its legs did. An agent whose own call of a leg tool is refused
so is told it in the same words (`mend`), and a problem it reports that nothing but such calls shows begins no
triage; the run's events say which.

What `config.json` lacks, no recovery is paid for either. Where a step of a run builds a project that
declares no `buildOutputs`, and nothing told what its build makes, the run fills the entry in: a
model of the `fast` tier is asked once which file it is, out of the files the build left and by what
the repository's build files say; each file it names is checked against that list - one the build tool
says the build makes, never an object or a cache - and against the committed line it cites, which must
name it; the entry is written into `config.json`, committed alone on the run's branch
- the message says who named each file and what shows it - and the step runs again. Only what the
repository does not show is asked of a person (`buildOutputs`), who answers with a file of the list.
A build CMake configured with another compiler than its toolchain's `compilerId` declares is asked of
a person as well (`compilerId`), shown what CMake found and asked whether to take it: `yes` declares it, written and committed the
same way. Nothing is written over edits of `config.json` nobody committed (`dssharness help workflows`).

A test an audit names counts as well (`namesTests` on its step): the plan's audit names tests for an item before it is built, which
run with the item's own, or at the next gate where the item is built already, as after an update of the plan; and the self-audit names
those a built item's choice left out, which run at the next round's gate. The run's report says each that no run came after, and
which of them, and of those a review names, the code graph missed, by who named each: a review, the self-audit or the audit of the plan.

An issue a reasoning step meets that was there before the run, it reports in its answer
(`preExisting`) and never fixes itself; `onPreExisting` names the step that triages each one. That
step, at the flow's top level, says `raised: preExisting` - raised once per issue (a repeat of the
same title at the same place raises nothing while a triage of it holds the issue, the run's records
saying so, unless it stops the work of a step that triage will not run again; one whose triage
failed, or met again after its fix was done, is raised anew), never scheduled, as the recovery is not - and
`onAddress: recover`: the red tests that the measurements an issue cites as its evidence showed, the engine runs on the
run's base commit, twice, before any model is asked - none red there, and the issue ends `unproven` with nothing paid; its agent
is told what the runs showed otherwise, and an issue that cites none is asked about at once. It reproduces the issue on the run's base commit,
gives the recovery one whose mend is small, and has a person asked about any other (below). What stays open is listed, proven, with a
title and a description, in the run's `pre-existing-issues.jsonl`, shown in the pull request's body and the handoff. The question (`olderIssue`), one for each issue, is made of the triage's
answer alone - what is wrong and where, the best long-term solution and what it costs a person in working days, its size,
and, where one is sensible, a workaround, said to be one, with its days and what it leaves unsolved. It takes `fix`, on
which the recovery builds that solution, or the one the answer gives; `workaround`, on which it builds the workaround, the
run's records saying what is still open; `plan`, on which no code is changed: the step that says `raised: plan` (`fix-plan`
in the shipped workflow) makes a plan of the fix, a file of the run which its status, its report and their `--json` name by
its path; and `ignore`, on which nothing is done, the run's list saying who ignored it. A workaround is never recommended,
and never taken by the run itself. A later
run's triage finds an ignored one by its lookup, and asks only where it has grown worse; the lookup names each earlier run
whose list could not be read, whatever was looked for. A step
whose own report said it could not go on past the issue stands still for the answer, with what comes after it, whatever the
triage found, and the question names it. Else the question
holds nothing: the work goes on, is folded and reviewed, and only a `create-agent` step that says `takesIssues` waits, until
every issue is decided and its fix has ended or its plan is made. In the shipped workflow that step, `notes`, begins the
run's end, so the handoff and the pull request wait for the answer; the agent it makes holds what each workaround built
leaves open, folded with its work into the anchor registry, and one a registry holds already is added to, opened again where
it is closed; where the repository keeps no registry its files cite, the run's own list keeps it. A run nobody watches
stops paused on the question, as on any other; `answers: { olderIssue: fix }`, or another of its answers, on the triage step or
the workflow answers it beforehand.

How large the mend is decides whether you are asked. The triage judges it, in the answer that says the cause: `small` is minutes to
two hours of a person's work, one cause in one place, with nothing users see, no file format and no dependency changed and nothing
to measure first; `big` is a piece of work of its own; `medium` is any other, and one the triage is not sure of. A small one is
mended at its root and you are not asked: by the agent that found its cause, in the same conversation, with the others its visit
judged small, up to five, as one work item with one review. The run's report says each and what it cost. A medium or a big one you are
asked about (`olderIssue`), with the reason. Where such a one stops a step it has to be mended, so you are asked how, not whether: `fix` builds the
solution shown, and with a text the other one shown or your own. Where the agent finds a small mend larger as it makes it, it leaves
that one, makes the others, and says why by the problem's id; one it says nothing of counts as left too. You are asked about it as about any
medium one, a step it stops waits for that, and the report never tells it as mended. The check and the mend of a problem that stops a step go before every other step that waits for an agent's seat. One whose mend did not hold is diagnosed as a failure is. A
workflow does so where its step that mends says `fromTriage` and its recovery reads `source.smallMends`; in any other an issue goes the course its triage names.

The shipped workflow judges your request the same way. One that is a single mend at a single owner is written at once by the agent that read
it, after another agent has looked for places it missed; no plan is made and you are not asked, and the report says what was judged
small and why. Where either agent finds it larger, nothing of it is kept in your tree and you get a plan to approve. With
`preapproved=no` among the inputs there is always a plan.

No test is skipped, loosened or taken out in silence: each item's change is compared with the commit the run began at, a builder that
did such a thing without your request asking for it is sent back, and the reviewers and the report are told each one by name.

A small issue in a step's way, or critical, is fixed at once and nobody is asked, always by its long-term solution, which the
triage gives with its days. The run says so plainly where the fix begins, in its status, its report and their `--json`
(`blocking`): that it blocks the work and has to be fixed before the run can go on, which step it holds and why, and the
solution with its days - for as long as the run cannot go past that step. Of one that is critical and holds no step it says
that, with why, the solution and its days, while the fix is made (`critical`). One found so later is fixed as well - a question still open about it says that and is withdrawn, and
one ignored, planned or listed before, or met by a workaround, is fixed all the same: after a workaround its solution is
built too, and closes what that one left, where it was filed. An answer that comes after its question was withdrawn is
refused, saying why, which the question keeps (`withdrawn`). The run holds a step only where the step's own report said it could not go on. Nothing goes on past such a step till its
issue is settled: what depends on it waits, what its success raises is not raised, and its work item, its group and its loop's round stay open. Once the
issue is fixed it runs again by itself, in its own agent and conversation, told what became of the issue; settled without a fix, it is over as it
ended. A handler (a step that says `on`) runs again for the ending it answers, its `then` waiting for that, and the two count once against its `maxVisits`. A step whose issue a person ignored or had planned was told to go on, at once and never waiting for the plan: it does not run again where that issue is fixed later all the same, under another title. However an issue is met
again - by the id it is told by, by a repeat of it, or by the same title at the same place - it follows what stands for it in
the run: nobody is asked twice, and what a person decided stands before a new fix, save of what is in a step's way or critical. One a triage only listed was asked of nobody, so a later
triage that finds it worth asking about, or in a step's way, has it asked, or fixed, once, and the listed one follows that. An open question counts before a fix that is not
urgent: where one is asked of an issue, a repeat a triage would have fixed waits with its step for the answer. A repeat of an issue
whose fix was done before the step met it again is triaged anew, and so is one in a step's way whose issue the first triage could
not prove. A triage that says its issue repeats another names it, or is refused. Where two steps stop on one issue at once, or an
issue decided on is found to be another that is being fixed and stops a step, the second fix follows the first, told what that
one built (`source.builtBefore`), to check it and add what is left, never to build it again. An issue reported after the step that says
`takesIssues` started, by a step that runs again or a handler beside it, is not in what it took; the run's records tell that one all the
same, its triage's own what became of it and `pre-existing-issues.jsonl` what of it is still open, and a step whose issues are to be in
it is named in its `dependsOn`. A commit, a push and a pull request that come after the step
that says `takesIssues` wait as it does, for an issue met since. The fix a person said yes to is the one the recovery builds;
where the evidence shows it cannot work, they are asked again. What the registry would refuse of an issue is told to the triage before anybody is asked. A workflow
file whose triage never answers `ask` goes on as it did. Where a workflow has such a step, every other reasoning step names it, so no issue is lost. The
engine raises the triage for each issue a reasoning step's answer reports under `preExisting`, as the shipped schemas spell it, and keeps the list. A
reasoning step that names one looks up, with `search_issues`, the issues the run holds - each one's id, what became of
it, its title and where it is - and reports one again only where it stops its own work; no issue is pushed into its
prompt, and no shipped prompt of such a step but the handoff's, which says the issues once at the run's end, reads them.

What a step reports of an issue says what it reaches today (`reaches`: `nothing`, `rare` or `more`). Where it is `nothing` or
`rare` and stops no step, or the engine reports it of red tests that stop nothing, the issue is small, and one visit of the triage checks up to five of them: as the triage of one
starts, those that could start at that moment go with it, and nothing waits for a fifth. It gives each a verdict of its
own, with a proof of its own, and each issue is then listed, asked about, joined or fixed by itself; an issue the visit finds larger than
it was told, and each that waited on a visit that failed, has a visit of its own - at once, while the failure waits for your
answer; and a visit you let begin anew checks its own issue alone. What the visit cost is counted once, and
the run's events, its status while an issue waits and the report's steps (`checkedIn`) say which visit checked it. A
workflow's own triage is asked so where its prompt reads `{issue.beside}`, which names the others; else each issue has
its own visit.

A step that reports an issue also says which open problem of the run it is part of (`belongsTo`: its id, or `none`): the run
shows it the open ones, with their titles and places, as it answers, once an attempt. Where the two stand at one place, the issue
joins that problem and no agent is asked. Where it names another place, the agent that triaged that problem is asked, in its own
conversation: it takes the issue as part of the same mend, or gives it back with its reason and with the course it has by itself. What
joined a problem is listed with it (`{source.joined}`) and is mended and checked with it.

The first triage of a kind closes it: beside the cause its answer says the kind the issue is one place of, every place of it with the
searches that found them, and the places it judged not the same (`kind`). An answer without them is sent back. The question says the
places, one mend settles them all (`{source.kind}`), and an issue reported later at one of them joins.

The triage looks up those taken before its own, and names by its id the issue its own repeats or whose root
cause it shares - never one taken after it, which is triaged after it and names it where it repeats it, so of two
raised together the later names the earlier, and neither is lost. A duplicate is settled by what becomes of the issue
it repeats - a step it stops runs again once that issue is settled - save one met after its fix was done: the fix did
not hold, the triage's look marks it so, and its issue is fixed again.

A person may disagree with how one work item is being done: `amend-orchestrator-request <run> "<your way>" --item <name>`,
the item by its whole name, or by its instance as the status spells it where two have one name. Where the workflow's `amend`
names `judged`, as the shipped one does, the planning step first judges that way against the code and the item's work so far.
Where it holds, the plan is updated and the item is done again that way. Where it does not, or is not clear, nothing of the plan
changes and the item goes on as it is, and the run asks (`disagreement`), saying why, by which place in the code, and what
each way takes in days: `keep` leaves the item as it is, `mine` has the person's way carried out all the same, with the reason
against it kept in the report, and an idea in their own words is judged as the first was. No configuration answers it. Only
the step `amend.before` names waits for the answer, and so the run's end - the last commit, the push, the pull request. An
answer is taken as an amendment given at that moment, against the item as it then stands, folded or not, and a round it
needs is opened even where `amend.maxAddedIterations` is spent. A workflow that names no `judged` plans it at once, as any amendment.

An agent that works on one work item can look at the others at work with `list_slices`: what each is to deliver, the step it
is on and what its agent said last there, whether it is paused and what it waits for, the paths it owns and the files it changed so far. All of it is
read from the run's records and the agents' worktrees as the agent asks; nothing of it is pushed into a prompt, and no model
writes it.

An agent that writes a work item's code can send another's a note with `note_slice`: typed fields that say which work item it
is for, what it is about (`renamed`, `moved`, `changed`, `removed`, `fault`, `needs`), the file and the declaration, and what the other has to know. The harness
sends it only where the place is there, or is a file the other item names and has yet to make, and the other item owns or changed the file, or by the codebase graph uses the declaration; else
nothing is sent and the answer says why. Where the graph cannot tell, the note is sent, and it and the answer say so. A person sends one
with `note-agent <run> --item <name> "<text>"`. A note reaches the agent as a message at its next tool answer or turn, or as the item's next step that writes code
begins, and once, a stop and a resume between; only a crash in the moment it is sent can give it again, under the same id. No reviewer is given one.
It is marked with who sent it, as information and no instruction, whatever its text says, and the run's secrets in it are masked. The status and
the report (`agentNotes`) say each: `given` once it was written to the agent, `waiting`, or `not delivered` where the item was over first. Given is not acted on: an agent may be given a note while it is already answering.

A repository that keeps an anchor registry its files cite (`anchors.citationRoots`) keeps issues for later there, and a
reasoning step that says `filesIssues` - the shipped workflow's builders and its deferrals step - works with them through
tools of its own, which know nothing of rows: `file_issue` files one from typed fields, its id made of its title,
`amend_issue` says more of one or opens a closed one again, `close_issue` closes one the step's work finishes, with what was done and what shows it,
and `search_issues` finds them. The harness judges each call as the agent's fold would and names every problem at once;
it files no issue twice: one that is there is named, and one another agent of the run filed first is named and kept
beside the caller's work, filed by its fold where that agent's is not in by then, so none is lost. What an agent files
or closes goes in as its work is folded, and nowhere where its work is dropped. The `orient` step answers all this in words,
each tool with what it takes (`issueTools`), which the shipped planner and its auditor are given: they have none of the
tools. The flow's own `anchor-balance` steps say `letWaiting`: an open issue that says what is in the way of doing it now and what would lift it does not count
against the run, and one without does; `check-anchor-balance` counts every one.

Work items are sized by what items really took. A fold answers the `lines` its agent's own change added and took out (a line only moved counts for none), and of
that, the tests an item's plan names and the conversations its steps held, the run says what each item it built took: to a
plan update in `{update.work}`, and to the first plan of a later run in `orient`'s `itemSizes`. An item whose step took more
than one conversation did not fit its agent; the shipped planner sizes by it, and no size is a limit.

An issue sent to fix is the recovery's at once, its fix beside any other at work - save one that a step of the
recovery itself reported and that stops no step of a fix at work, which waits for that visit to end, and one a fix at work already mends for another step,
which waits for that fix, as one joined to that fix's issue does: one defect has one fix at a time, and a fix whose
failure is put to a person is at work until it is answered; a retry, or one more visit given at the recovery's bound,
waits the same way where another visit mends the issue already, and the fixes of one issue are taken in the order their
triages ended, whatever asked for each - and a
visit a plan update ended, in a work item it brought to rest, is over, so the fix that waited for it is taken; a
step two issues stop runs again once, after both are settled. A fix that would mend another issue beside its own - one
joined to it, or that repeats it - waits for a fix at work on that issue too, and takes its turn among the fixes of
that issue by where its triage ended, whichever was asked for first. Where an issue stops a step of a fix, that fix
stays open until the issue is settled, and the step then goes on in its agent: nothing of the stopped work is folded,
committed or pushed before, and the issue it fixes is not told as fixed. Where two fixes wait for each other so, the step that closes the circle fails, and its `onFailure`
decides - in the shipped workflow a person is asked. Their question offers `goOn` in the place of `retry`: the step runs again without
waiting for that fix, which is made after its work, and its agent is told so. No later visit of the step waits for that fix while it is still to come, in
whatever words its agent tells the issue, where the triage of it names the same fix. While it is being fixed, the
issue holds the files its triage names (never a command it names) and, once its diagnosis is checked, the files its
remedy items own: a work item that has not begun and owns one of them, or names the issue under `needs` - the fix it
builds on - starts once that fix is done, building on the tree it leaves, and `ask-orchestrator-status` says what it
waits for; every other item goes on at once. Both are read from the repository's root, as the plan's check reads every
path a work item owns or must not touch, its agent's writes and its fold's within: a path names that one path, and
what is beneath it only where it names a directory - one the run's start tree holds, the commit it started from,
which no fold of the run changes, or one ending in `/` - and a pattern is
anchored there too, `**` for any depth, so a root-level file such as `Makefile` or `pyproject.toml` meets no other
path and keeps only the item that owns it waiting. A directory an earlier round made is one the start tree does not
hold, so the plan's check refuses an item of a later round owning it with no trailing `/`, saying to write it with one,
before its builder's every write beneath it is refused - an item keeping off it so is never refused, for no write is
refused by what an item must not touch - and a check asks the main tree as it now is of every item still to be built,
never of one an opened round holds that nothing is to build again, checked as its round opened, nor of one a removed
piece takes back; and a start tree that cannot be read is
warned of once a session, each refusal its reading causes saying why. The planner, the plan audit and the self-audit are told the same, once, by the
workflow's text `fixes` (`fixes.md`): no work item fixes an issue being fixed, or rewrites its lines, and an item that
needs its fix names it; the plan's check refuses a `needs` that names no issue the recovery is fixing or fixed, nor
one joined to an issue still being triaged - an item that needs one of those waits for that triage, and then for the
fix it goes with, or, where that triage ends without a fix and the joined issue is triaged again on its own, for that
new triage and the fix it sends - and a recovery's check refuses every `needs`, for its remedies are never held for a
fix.

Issues of one root cause take one fix: a triage that finds its issue's cause is that of an issue taken before it,
being triaged, being fixed or fixed, answers `join` with that issue's id. Joined to one being triaged or being fixed,
its issue takes no visit of its own: it goes with that issue's fix - waiting for its triage where it is still triaged -
and the visit's diagnosis is told every issue joined to it, its remedies settling all of them, `{run.preExisting}`
saying each joined one `fixed with <id>`. Once the main tree holds a fix, its issue is told with the commit and the agent
of it, though the fix's last steps - its reviews, its agent's release - still run. One that joins while a visit of that fix is already diagnosing takes a visit
of its own once that visit has fixed it, told what it fixed, and one that joins an issue fixed already takes one at
once, told the same; and where the issue it joined ends without a fix, it is triaged again on its own - as a duplicate
is where the triage of the issue it repeats ends without a decision, failed with its failure passed over, so neither is
lost. A triage that names an issue taken after its own is refused, so no two issues ever name each other. A visit given to an issue that joined
too late for one fixes every other that did, until it begins.

A reasoning step's `effort` is one level for every model it may run on, or a map giving each its own -
`all` for the rest and a model's code for one; the implementation workflow runs its agents at
`high`, and those of the `fast` tier at `medium`, whichever model of the tier serves them. Where a
step gives a model none, its agent file's map or level is read the same way below it, and a model
neither names runs at its own default. Each model's level is checked against
what that model takes, and `validate-workflow` says, under the line that says a definition holds,
every step's models and levels, each provider's prices for the models its steps may run on and the
date they were read, and each key a step's model would read that the slot lacks. A step's order over
its tier's models is entries of a model and one of its provider's keys, each model's keys before the
next model, and a model named outright - on the step or in its agent file - runs on that model with
none after its own keys; `help agent-definitions` says what an agent file is and takes.

A reasoning step that says `ask: true` may put its questions to a person: the step pauses on them,
and the answer - a free text, or `decide`, which leaves them to the agent and what it recommended -
go on in the same attempt, `askRounds` times at most, on the two API clients as the next message of
the stored conversation and on Claude Code as a new launch whose continuation record ends with the
questions word for word. What an agent assumed without asking is kept either way - read as
`<step>.assumptions` and named in the run's own `run.assumptions`, so an unattended run stops for
nothing and hides nothing. A limit of a step's own - its turns, its budget, a truncated answer, a
full context - asks: `retry` begins a new attempt, `more` (offered only where a stored conversation
of the attempt can be handed) grants the bound once again in the same conversation, `compact` goes
on from the engine's reduction of it, and a configuration may answer any of it beforehand. A full
context answered `compact` with `while: progress`, in the place of `times`, is compacted as long as
the last conversation came further than those before it - its tree is one none of them began on, or it read lines of a file or a
symbol none before it had, as the engine measures it of what it did itself, never by the agent's own
word - and the first that did not is asked, the question saying so; both shipped flows answer it so. Every
account a step could use at its limit, and a provider's service failing past the client's own tries,
pause the run safely instead - never a failure - and the resume runs that very step. What a step
spends is charged to the run's `budget` turn by turn as its agent works - every token of every kind,
and its cost at the configuration's prices for the model serving it. No reason step under way is cut for the budget:
a step is bounded by its own agent's `maxBudgetUsd` alone, and the run asks before it starts one more -
where the reserve is reached, and where what is left cannot carry the step that starts next, by what
the dearest instance of that very step came to in this run, what those under way may still come to
taken off. Nothing starts beside the reason steps under way then, and the question is asked as the
last of them ends: it names the step, what the dearest like it came to and what is left, or says that
no like step was measured in this run, so that what it will come to is not known. A `yes` allows each
amount once again and starts that step. A turn whose cost could not be counted
leaves the run's dollars known only as at least what was counted: status, the report, `flow.json` and
every `--json` say so, `uncounted` beside `usd` naming why. So does an answer that a stop, a time
limit or a crash cut before its provider had said all it used: what was said of it is counted, and
nobody is asked for the rest, which is that one answer's at most. What Claude Code asks of another
model beside its agent is counted at that model's price, and nobody is asked for one it has none of.
In a run budgeted in dollars a turn no price counts
reaches the run's reserve for the grant that stands, so the run asks, and a grant of more lets it go
on. Where an agent
gave no handoff of its own - a limit ended its run, a crash cut the attempt off, its handoff turn
passed its bound or failed - the engine writes one from the stored stream of the step, its first
line saying why: where the work stood as the agent last kept it (`keep_standing`), the files the attempt wrote, every command and leg tool call it ran and how each ended, its last
messages word for word, and the steps before it that left notes, named by step - or, where that stream
could not be read at all, or the records of those steps could not be read or do not read, a line that says so; a step's `writes`
given as an expression is read where the step starts, the names it yielded narrowing what it may
write as a written-out list does.

A `pause` step asks and asks only: its question filled as a template is filled, and the questions an
upstream step wrote (`questions`) shown under its own - the shipped `blocked` shows what triage
found that only a person can lift - the step's answer answering them together. What the person gave
the run answers first, where they gave it: the first `preAnswer` entry whose `when` holds answers at
once, as a configured answer would, and an entry that quotes words holds only where they stand in the
input they are said to be of - the shipped approval is pre-answered by `preapproved = 'yes'` or
by the request's own words, quoted and looked for - and it answers at the resume a question that stands open
with no answer, where the run was cut off before its answer was written. The repository's bar for a recommendation -
`recommendations.md` in the workflow's folder, or the file its `recommendations` key names - is read
by `{recommendations}` in a reason step's prompt, live each time it is given, so a change holds from
the next question on; where the folder has none, a sentence says so and a recommendation says it
follows none. Beside it a workflow declares texts (`texts:`), each name a markdown file of its own
directory read in a prompt as `{text.<name>}` the same live way - the used workflow's own first
where the reading step is one of its, and the run's where none between them declares the name - and
the shipped flow declares its `recommendations`, its `closure`, its `done`, its `issuesBefore`, its `fixes` and its `baseline`
there, `closure.md` being the
repository's own from the day init writes it: the universe its decisions range over, and what else
judges them. The triage's, the planner's, the plan audit's, the item audit's, the builders' prompts and that of the second look at a small request read
`{text.closure}`, and the file says so: what a repository writes there weighs on what they
decide a class covers. A class's universe answers every axis the file lists by its structure -
the plan's schema holds a member for each (`kinds`, `targets`, `configurations`, `formats`,
`entryPoints`, `tiers`, `forms`, `directions`), each in the one shape of an axis - its values,
where they are declared and why it does not apply, the plan check holding that it applies exactly
where it names values, with where they are declared and no why, and otherwise says why and
declares nothing - and `further` for the axes the file's heading "This repository" names, never its
references or its optimised forms - so a universe that leaves an axis out, or answers one neither
way, is sent back within the step that answers it, and the plan audit judges each answer rather
than looking for an axis left out. `done.md` is the one rule a definition of done is written by -
each statement holding whatever the run's other work does to the same files, never a count of lines,
a line number, a whole output or a whole file or tree compared with the base - read by the
planner's, the plan audit's, the self-audit's and the diagnosis's prompts, and pointed to by the
plan's and each work item's `done`. `issues-before.md` is what a step does with an issue that was
there before the run - report it, never fix it, and the courses a triage gives it - read by the
prompt of every step that reports one, its agent's file saying it no more. `baseline.md` is what the
baseline can say of a red test - where to look for its cause, never a reason to leave it red - read by
the prompts of a builder's repair, the diagnosis and the self-audit. `affected.md` is how the engine
chooses the tests a work item runs - what its changes affect under `affectedFrom: changes`, the units
named for it under `named`, the two under `both`, and what the gate runs - read by every prompt that
names an item's tests or judges them. The builders' prompts hold the
class-closure paragraph - close the class, at its one home, over the universe it names, nothing
folded without the record of each class -
and every prompt that goes on with an item (mend, rework, reconcile, anchors, unblock, redo and
undo) is given the item's classes and the record so far under "The class you are closing", so a
fresh agent holds the class as text, never a memory of it; and a step whose prompt shows the
item's classes has its context pack seeded from every site and home of them. Before every fold of
an item, the `class-closure` check judges the record with no model - every planned site accounted
for and the planned home kept or its move said (`homeMoved`), every site and home named by its path inside the tree -
one absolute or climbing out with `..`, or one the agent's own file tools may not read (through a link out of the tree,
or a read `agentPolicy` refuses), is refused, and nothing of it is read, nor anything a link put on a read file's way
after its judgement leads to where they may not read it, whether a file stands there or none does, each file looked at and opened as those tools reach one, and a link that leads to
a directory or to nothing holds no file - a deleted site no longer declaring
its symbol in the worktree (the graph's view of it, synced where the check starts, and once more
where it no longer holds the file's extract; where the graph does not answer what the file declares -
the run has none, or its view does not hold the file, holds it read by no implementation of a
language, still holds no extract of it, or is not sure of it - a file whose text holds what a source
writes of the symbol's last name, whose text does not read, or whose extract is still not held, is
never passed as deleted, and neither, whatever the graph answers, is a whole file that still stands -
its site naming no symbol, or the file by its path, its node's id or its handle - a symbol that holds
no name, a file's line among them - its path parted by a separator, the site's own file, by its path or its file's
name, or one the graph's view holds, else a key path (`Servers:0`), or, with no view, one that may be either - whose
file stands, or a literal - in its quotes, or a number, read whole and never a key path a separator
parts (`2FA:Enabled`), read
first, so a quoted value that holds a colon and digits is never a file's line - whose
file's text still holds it: that it cannot be told is a problem, saying why; a symbol is read without
its parameters, so one overload of several is named by its id in the graph, and a configuration entry
by its key path, a setter's own name - `current=` - naming the setter alone and its bare name naming it
beside its getter, and a name its file's language compares without regard to case - SQL's, and PHP's of
a class, a function or a method, the letters A to Z alone of those - in any case, MSBuild's property keys (a project's own and a `.props` or `.targets`'s, never
an assembly's metadata key) and AppleScript's names in any case too, Nim's as Nim
compares an identifier (its first character as written, the rest in any case and an underscore within it left out), and
a file its name says no language of (no extension, or one that says none) as the one its first line says runs it - never a
snapshot's (`.snap`, `*.verified.txt`), which is data - each part of it by the declaration that part names, so
`payments.RATE` names the constant `RATE` of PHP's class `Payments`), a
site that reads its home among the paths the agent changed (what its fold would write and what its
earlier folds of the run changed), every search a tool call of the item's stored streams that
ran, whatever it found (a search that found nothing was made all the same), and never
one refused or whose input did not read, one of a class's searches having looked for a name of the
class, whole, or found a place in one of its files, whatever it was asked by (refused where each found something and none did; said to the review where that cannot be told), every
neighbour measured by a `measure` call - whichever client called it, whatever it answered - whose
own record (`measures/<call id>/measure.json` of the step whose stream holds it, never the
builder's word or the stream's capped text of the answer) can be read and
answered its result (`failed` for `failed-fixed`; and the newest call of that
measurement - the same tests on the same leg, a record naming the cell, the leg and the tests and no
call, for the check finds the run itself, the workflow's own tests in the worktree among them, one showing every cell whose tests its reports name as run while the tree is as it ran on it - to measure anything answered `passed`: the call cited or a later one for `passed`, one
whose record was written after the failing call's for `failed-fixed`), or reasoned why not,
every test of the pin declared (one a run of the tree as it is told is
there, by the name the run gave it, passed, red or skipped, and at the
answer any other waits on the tests to come; the refusal of one nothing told says what its runs
leave to do: run it once more where only a run of a tree edited since told it, name it as its source writes it where a
run does not say which tests it ran, else write it whole and run it once with `measure`; one no file read writes is untold where a file its name was
sought in was not read - refused, as it is looked at or as it is opened, changed while it was read, or
no text the graph reads - or the agent changed one its own file tools may not read, naming each such file and why), the arm one of the registry the worktree holds
and mutating the home's own file or a reason the class has nothing to mutate, the universe
holding every axis the planned class's universe says applies and the claim naming each - and
each home's touches since the run's
start commit, the item's own commits left out: a home touched by other work must carry a home
audit. A class's paths - the plan's and the record's, the paths changed, an arm's site and the
touches - are read as the plan check reads them, either separator, and compared as the machine
compares paths, so the plan's spelling of a file and git's are one. A fold it cannot weigh fails
the check. The record's problems are repaired by `close-class`, which goes on with the
implementation, and a missing audit by `home-audit`, which reads the whole home and makes its
invariants structural; each changes code, so each goes back through the item's tests - its
verify, reverify in the review loop, or rearm-verify in an arm's repair - before the check runs
again and anything is folded; the
record's problems reach the builder sooner: where the record reads the output of a reason step of
the check's own scope - the builder's, or one that goes on with its work, through `latest`,
`close-class` among them - the same rules hold that step's answer as it is given, over the agent's
work as it then stands, and what they find goes back to the agent in its own conversation until it
answers clean or gives again what it was sent back with, no `close-class` drawn for it; a missing
home audit, and whatever only a later step's work shows - its tests, a fold - stay the check's, run
after it as before, the record and the gate; a home touched often enough is named a hotspot in the
check's answer. A lane folded by hand joins
the same rule opt-in: `anchors.closure: "required"` has `fold-agent` refuse a row whose status
moves to closed unless its directory holds `closure.json` naming a class at least, judged by the
same rules, its searches and measurements read as given and its arms against the registry its
worktree holds - no consent lifts it. Every problem a record holds is said in one list, a count
of a class that is no whole number of none or more among them, said once, and the fold refuses
with the whole list. A run's own folds are held to no `closure.json`: the
builder's answer is its record, which the check judged. Nor is an issue an agent closed with `close_issue`,
whoever folds it: it brings its own proof, what was done and what shows it (`done`, `shown_by`). The review judges the record too: a seventh
reviewer, of aspect `closure`, runs wherever the item has classes - never gated by review-scope, and
after a rework only where a class was reopened or a home or a site of one changed -
searching the data itself for sites the record's list missed, measuring cells of the universe the
pin does not name and the optimised form, and reading the diff only for what the record claims; and
every reviewer reads the record first and names in `reopens` the class a finding is another instance
of, where the item closes one, every other finding being a defect the diff made. After the review's
gather the `route-findings` step routes the findings by that class: every introduced finding goes
back as itself, the reopened findings of one class go back as one send-back carrying them all -
never the one finding alone, for the class is swept whole - and a class reopened twice or more goes
to a home audit instead, the fix before it having been wrong at its root. Which rounds reopened each
class the engine keeps in the item's ledger, across the review loop's rounds and across a resume, a
round counted once by the routing that made it however often that routing runs - counts no reviewer
could carry, fresh each round as reviewers are - and the class-closure check asks the home audit of
a reopened-twice class, the one mechanism whichever cause asks. A reopened finding names a class of
the item's, exactly as its plan or its record spells it, and every finding is graded on the route's
scale: a reviewer whose finding does not is asked again in its own conversation, never sent to the
recovery, where the route comes straight after it - the route names that step, or the group that
gathers its reviewers, each one nothing in the group follows and the run never goes back to, by a
handler's `then` or `amend`'s, waits for nothing that step does not wait
for too, and nothing else waits for that step - and its `when`, its classes and its record read nothing
the review itself, an amended request, a changed answer, a plan update, a triage, a recovery or another
work item may give anew. What a step beside the review may give anew is
read as it stands: the reviewer is held to what it was shown as it started, the same record its prompt
is filled with. Every other answer is the route's own to refuse (12). Each item's
own arms are swept too, beside its review: `item-arms` runs the arms the item's record
names (`run.itemArms`, of its newest class-closure check), and none where it names none -
pending only, on a copy of the commit its fold landed as, made and taken away under the main tree's
lock, so other items folding at the same time never move the bytes under it nor wait for it; a copy
a stop, a pause or a crash left behind is taken away before the sweep runs again, and deleting the
orchestrator takes away any left still. Only the item's own release waits for its arms. An arm that
is violated, survived or unattributed goes back to the builder as `rearm`, whose fix goes the way a
rework's does - tested, its red tests mended, checked against the classes and repaired, folded,
its fold's conflicts settled by the builder, what it folded checked against the anchors and its
citations repaired, and committed, tested again after each repair -
before the sweep runs again on the bytes it landed as; any other failure of the sweep is the
machine's, and goes where the item's other failures go. Every fold of an item, its release among
them, is settled so: a conflict with what the main tree moved, or a path outside the item's own,
goes back to its builder, the agent first caught up with the main tree, and the settled work is
tested again before the fold runs again. The run's report and its
pull request's body carry the counts by which a repository sees whether its rounds converge: each
class's closing claim as its item's closure check judged the record - the universe, never a case;
its text, a claim that is no text said empty alike in both; an entry naming no class left out, as
the counts leave it -
and, of each item, its classes with the sites consolidated into the home and those deleted, the
cells pinned, the neighbours measured and those not, its rounds of review, how often a review sent
each class back and its home audits (`{run.counts}`); and of the run, the classes its reviews
reopened with how many rounds, the homes touched often enough to name, with their touches, and the
issues carried to a later round, fixed there or left (`{run.claims}`, `{run.reopened}`,
`{run.hotspots}`; the pull request's body and the handoff say the issues as `{run.preExisting}`
does; the handoff says where the run's commits stand - the branch, the newest commit, whichever step made it, and what was pushed - as
`{run.commits}` does, from the run's own records; `{run.itemUntold}` gives a review the classes of its item whose searches could not be told to have looked for
them). A hotspot's touches or a class's rounds reopened those records hold below none (touches below one), or of no
whole number, is refused, naming the step's output, where the
count stands and what is not made of it, never read as none - but a class's cells pinned that a check's output holds as
no count, one an earlier release stored or one changed by hand, are always said uncounted, left out of the item's counts
with a note naming the step's output and where the count stands, never refused, for records an earlier release wrote
read forever; the implement step's
schema gives `cellsPinned` and `cellsArmed`
a least of 0 and a most of 2147483647, so an answer past either is sent back, and a whole number written with a point or an
exponent (`7.0`) is the count it writes. The self-audit reads the same records whole
and the same hotspots as `{run.closure}` and `{run.hotspots}`, through the instance-closure lens: a diff that touches one site and names a case, a theme repeating in the run's
commit subjects, a hotspot's path, a pin that lists the case by hand - each disproved or made a work
item. A pre-existing
issue a triage answers `next` for - which the shipped workflow's no longer does, asking a person instead - a defect in code the run's change does not touch that blocks
nothing - is owed the run's next round, sized by its files, as a work item of that round listed and
started first, built beside the rest: the planner, where it plans or updates the plan while one is
owed, and the self-audit make it one, with its class or why it decides none in `noClass`, naming it
in `settles`; every check whose items a round opens with - the plan's, so the one a plan
update sends the run back to, and the round's own - takes that item and refuses one that names an
issue the run does not owe, and a recovery's check refuses every `settles`; every check whose list
the next round opens with - the round's own, and the plan's while that round is the first or the
plan update under way joins it - refuses a list that leaves one unsettled, and within the step that
gives the list too, so the planner and the self-audit settle it in their own conversation and no
round's check raises a plan update for it; and the rounds go on while one is left - never the round
the issue came from, which no fold waits for. The item that
names the issue settles it once it ends done with a
commit of its own made; one a person skipped lands nothing and settles nothing, and the issue stays
owed.

A question a person is asked has a type. `yesNo` asks whether one thing is done and is answered `yes`
or `no`, each saying what it does: the run's budget (`runBudget`), a redirect that would leave agents
open (`openAgents`), a compiler CMake found (`compilerId`), a submodule no person approved
(`submodule`), a `pause` step that says `questionType: yesNo` - its options are then `yes` and `no` - and an agent's one question of that
type. `how` asks how to go on and is answered by one of its ways: every other question.

A `pause` step's `question` is filled for a person: a list a name reads is said in plain words, never as JSON. Where the
name ends its line, each item stands on a line of its own, numbered, an item's members on lines of their own by their names;
within a sentence the items follow each other, a semicolon between them. One that holds nothing is `none`. `{run.leftover}` is
said so too: each loop by its name, with what it left.

Where the last check of a round is red and the round's audit names nothing that would mend it, the shipped flow makes no
further round on a guess: it stops and asks. The question shows what is red (`{run.red}`), where the logs are
(`{run.redLogs}`) and what each round tried (`{run.tried}`), with a recommendation as on every question, and no agent works
on while it waits. `continue` takes your words with `--text`: the audit makes work items of them and a further round
builds them. `again` gives a further round without them, for which the audit looks once more. `accept` goes on to the
handoff, which names what is red. A `pause` step of your own does the same with `anotherRound`: the options it names have
the loop around the step go round once more, past its bound too - one round for the question, whatever its answer is
changed to. Only a person's word does that, so the step says `person: true` and no `preAnswer` gives one of them; and an
answer that ended the loop is not changed to one of them, for nothing would make the round. The options `endsTheLoop`
names end the loop the step is directly in as it stands: its `until` is false still, so what its `leftover` names is said
as what it left, and the shipped flow's scribe reads it as it files what is put off.

A `pause` step that approves a plan says which submodules it approves: `submodules`, an expression that reads the plan
check's (`check.submodules`), and `approves`, the options that let the run change them. Its question ends with each and
the repository it is. Only a person's answer approves one. A workflow of yours that lacks the two still runs: the run then
asks of each submodule as the work first names it.

What is recommended is the best solution for the long term, never a workaround, and an answer that
makes work says how many of a person's working days it takes (`days`). A question about something to
put right - a step's failure, a bound a loop, a handler or the recovery met, what kept a fold from
applying - offers `fix`, which carries the solution out: `fix` alone the one recommended, with `--text`
your own. An agent's step starts over told it at its prompt's end - save a triage's, whose issue is fixed by it, no agent
asked of it again; a loop goes round once more and a
handler runs once more, their agents told it; any other step's failure goes to the recovery with it,
whatever the step's `onFailure`, past `maxVisits` too where a visit of the recovery itself failed, and
the step runs again. Where nothing could carry one out - no agent works there, no recovery reaches the
step, it is one of the recovery's own or runs at the run's end, or what is missing is `config.json`'s
to say - `fix` is not offered, and the question says why. No workflow's `answers` give `fix`,
save to an older issue, whose solution is there already. One quick
win may stand beside it, where a sensible one exists, as an answer of its own (`workaround`): said to be a workaround, with
its days and what it leaves unsolved, and never what is recommended. Chosen, the run goes on by it as
by the solution, and its report says what it left unsolved.

Where the workflow has a step that says `raised: plan`, `plan` is an answer of every question that asks how something is
put right or decided: a failure, a loop, a mending step or the recovery at its bound, what a fold met, an agent's own
question and a `pause` step. It has a fix plan made of the solution recommended, or of the one the text gives, with no code
changed, and the question stays open: it names the plan's file, as the run's status, its report and their `--json` do, and
you decide by it with any of its other answers: `fix` alone then carries out what was planned, its agents given the plan. An
older issue that stops the step that makes it stops the plan too: once that is fixed the step runs again, and you are given the
plan of that run, never the half made before. Asked for while the advisor still looks, the plan waits for what it
recommends. A question of a limit, of the checks or of what a build makes takes none, nor does one of type `yesNo`.
`answers` that say `plan` in a workflow with no such step are refused (12), and so is such a step whose schema does not
require `title` and `plan` as text: the plan is made of them.

The last answer of every question is `idea`, your own words: `answer-orchestrator <run> --text "..."`
with no answer gives it. The advisor weighs it - of a disagreement with a work item, the step that plans
an update - over the code and the run's record. One that holds, and
that one of the answers carries out, is that answer with the text it takes, and the run goes on by it;
the record, the status and the report hold your words, the answer they became and why. One something
read contradicts, and one that is not clear, is said so, with why and where that is shown, and the
question is asked again with the recommendation, the answers and the estimates it had. A fact only you
know is yours to say. Every idea stays on the question with what was said of it. The question stays
open while an idea is weighed, and takes any other answer; an idea typed while the recommendation is
sought is weighed after it, and one typed while the run pauses, once the pause is complete - but one typed to a
disagreement with a work item waits for `resume-orchestrator`, for a paused run plans nothing. One left
waiting by a stop is weighed by the next session: `resume-orchestrator` is then the question's next step. An agent's
own question is handed what the idea became - your words as they stand, where they could not be
weighed. After a stop or a crash an advisor that had answered is not asked twice; one cut off before it
answered is asked again where the question still wants it, each asking charged once and its cost said
on the question (`askings`). With `--again` your own words change the last answer you gave: weighed the
same way, the answer standing meanwhile, and for good, saying why, where they do not hold. A `pause`
step's options are never spelled `idea`, `workaround` or `plan`.

**What an advisor sees.** The run's records and its legs' logs, always, and one tree of the repository. Where the asking step
works in an agent's tree, it is that tree. For any other step, and for the run's own question, it is a copy of the main
tree's HEAD: no uncommitted work, whether yours or folded and not committed yet, is in it. The advisor is told which commit it reads and the names of the
files that hold such work and that it may read, the others counted, so it can say what it did not see. A `commit` step's question alone is advised over the live main
checkout, for it is about the very change that is not committed; a fold that is to begin waits for that one advice, and for no other; one
already at work as the advice begins is not waited for. Where the copy
cannot be made, or the disk has no room for it beside what `admission.minFreeGiB` leaves free, the run waits for nothing: the advisor has the records and the logs, is told to say so, and a warning says why. The warning names who holds the room; the advisor is told how many. The run keeps one copy, `temp/advisor`, moved to each new HEAD.

**What an advisor tests.** Where the repository declares legs, an advisor that finds no answer in the run's records and its legs' logs can ask
for a tree to test in (`request_test_tree`), and then lists a leg's tests and runs the ones it names, or all of them, and nothing else. It tests the code
it reads: the commit, in a worktree of its own that is gone once it ends, or, where it reads an agent's tree or a `commit` step's main checkout,
that tree with its changes in no commit, in the copy the leg keeps of it. Nothing it does there reaches the repository. Where the disk has no room yet,
it waits and the question says so: the wait holds no seat of the run's and takes none of the advisor's time, and your answer ends it, as it ends its tests.
The recommendation says which tests it ran, on which code and what each came to, by the harness's own records and not by the advisor's word, or
that it ran none, and why where it read no file of the repository. Where the main checkout changed while a `commit` step's advisor read it - a fold went through while it waited for the
disk - it says so.

Every question the engine raises but the budget's own is recommended before a person is asked it, so every workflow a
run is started of names an `advisor` - `validate-workflow` and a run's start refuse one that names
none, naming the block `init` writes as the fix. The advisor is one reason step that only reads, run wherever
the asking step works with its records and its own conversations under `advice/<n>/` of the asking
step's own directory, numbered after those already there, its prompt - read where the question is
raised, as the bar is, with the run's own values it reads (`{run.*}`) made there and no other -
reading the question (`{question.step}`, `{question.kind}`, `{question.problem}`, `{question.answers}`,
`{question.record}`), the run's inputs and `{recommendations}` - a red step's entry, or a part of one, that a question, an
input or `{run.leftover}` says told it as its own policy lets it read the entry's log, as a reason step's prompt says one -
its answer held to the engine's own
schema - one of the question's answers, with a text where that answer takes one. It is bounded by its
own definition alone - `maxTurns`, `maxBudgetUsd`, `maxMinutes`, none of which a shipped agent names -
never by what is left of the run's budget. Past the budget's reserve no question is advised until a person allows more: it says `no advice: the run's budget is reached`, may be answered as it is, and is advised once more is allowed. Unlike a run's
reasoning step, it only finds the Claude Code its model is reached through and never installs or
updates it: where that is missing or too old, the advice was not obtained, and the question says
why. The advisor of a `pause` step's question is asked once the question has stood a minute with no answer:
a person is awaited there, and one who is there answers within seconds, before a recommendation is worth
paying for. It is asked at once where the run pauses, or a person types an idea or asks for a plan. The question is open while the advice runs, so a person who is there answers without waiting,
and their answer ends the asking - the question says so, and the step that asked starts again only
once the engine has read that the advice's runner ended, or has let the advice go where that runner
outlived the wait a stop's drain gives a runner, its end not read yet - what it spent still counted
where its end reaches the engine, its session's way out among it. A pause never ends a running advice: it finishes as a machine step
the pause leaves running does, the session waiting for it, and its recommendation is kept, so a resume
that comes back to a pause - the budget's, whose question is still open - pays for each advice once. A
question raised while the run is pausing says its recommendation is deferred, and once the pause is
complete, whatever asked for it, every open question still owing its recommendation is advised before
the session ends. A stop ends a running advice - one once the pause is complete among them, which
starts no advice after it either, so the stop never waits on an advisor - its question saying the
recommendation is sought at the resume, which seeks it - as it does one a crash left sought - unless
the advice it ended still returns its recommendation, which the question keeps, so the resume never
pays for it again. A session its cancellation token ends - a front end driving the engine in process;
the run verbs' own interrupts and termination are the pause and the stop - ends where the engine meets
the token: in its loop's wait for what the run learns, at once, at the top of each pass of that loop,
and after every wait the token does not end itself - a pause's or a plan update's handoff turns, whose
answers it keeps - and the token of one session ends nothing of a later one. From there it draws,
decides, starts and waits for nothing more: a pause under way never completes, and a plan update
visits nothing again until the next session. It ends its advice as a stop does, the token ending none
itself, so a question it was advising is deferred to the resume, never left saying no recommendation
was obtained; it waits for each runner as a stop's drain does, and writes what it charged and holds
all the same: what each advice answered, and its last record with every spend among it, saying it was
cancelled and what it left running - with no end time while a step still runs, whatever a pause or a
stop makes the run's status, and never saying the run is running where no step runs: a group stands
open over its members, and one whose member waits on a question runs nothing. A file the session cannot
write once it goes on - a full disk - ends it the same way, its last record saying `ended by a failure`
and why, the command exiting `16`: the change it met it in is carried through all the same - save that nothing more is
decided on it: an answer given in it changes nothing, its step waiting on the question still - an `abort` alone still
asks for the stop, which leaves the question open anyway - and no step is drawn, no group ended and no loop
decided after it - what was not
written is written again first, where there is room by then, and what a step has answered by then, or answers
while the session ends, is recorded as one that comes while a pause is under way, so `resume-orchestrator` runs
no step again that ended and pays for no agent and no advice twice; a step whose start could not be written is
asked of no runner, and starts at the resume as it would have. A session that ends in
order records the standing it ends with - paused on a question asked inside a group as well - and a
run is never said done while a step of it is left to start or to run again - one a pause or a stop
stopped, which runs again at the resume - or a failure or a handler's raise is owed to its next
session: not by a session, and not by the engine that takes the run up before its session, so an
amendment queued, or an answer changed, between two sessions is never refused as given to a run
with nothing left to go back to; nor while an answer it was given is still to be carried out, or could not be written -
its budget's, which no step waits on, among them: it is said paused, and the resume carries the answer out, or
asks again, and finishes it. While such an answer is unwritten the run's status and its plan count the step it
is of as the disk holds it - paused, or as it ended where the question asks of an ending - and the question as
open. A person answers a question
recommended: `answer-orchestrator` to a question still owing its recommendation that no advisor seeks
now - between sessions, or while a pause defers it - is refused (13), nothing answered, and `abort` is
taken; `resume-orchestrator` seeks it first. The run's report, `ask-orchestrator-status` and every refusal of an
answer name an open question's next step by one rule, over what the run's engine is doing: where no engine runs the run, a
question still owing its recommendation waits on `resume-orchestrator`, which seeks it first; where a live engine's
advisor seeks it now, or a live engine is starting - it seeks every recommendation the run owes, whatever the session
before left the question saying - on its answer, taken at once and ending the asking; where a live engine's pause defers
it, on the pause's advice, then its answer; and where the live engine is stopping, on `resume-orchestrator` once the
engine has gone - `abort` taken now wherever one is owed - and every other question on `answer-orchestrator`. An answer
handed over as a session starts - `answer-orchestrator`'s own session, or an inbox entry a past engine left - to a
question owing the recommendation that start seeks waits for it, and is taken once it is sought, ending the asking; only
a start that seeks none for it - a stop or a pause asked as it began - refuses it, and what became of it is said once the
start has weighed it: `answer-orchestrator`'s own answer so refused is the command's refusal (13) with the run's why,
whatever the session went on to do, as an answer any session refused is - on every exit of the session, a refusal it
meets after its start among them, the session's own end said after it and kept in `--json`'s `session` - one taken is
said taken, one never settled is said to stay in `inbox.json`, and an inbox entry's line says it was taken or why not. A
live engine's state says `starting` only while its start takes such an answer - no stop or pause asked of it: one asked
of the start, or while the state may still say `starting`, writes over `flow.json` at once, outside the start's held
writes, what the start stands on then - the stop applied (`stoppingSince`, from the moment it was asked) or the pause
asked (`pause`, begun then and not complete) - and defers in `questions.jsonl` each recommendation the session before left
sought, as the start defers it, so the status and the report name the step the engine's refusal names, whatever the past
session left; every write of the session says that standing after it, a held one among them, the loop applying the stop
or beginning the pause at that moment - read from the standing it takes itself as it does, whether or not the asker has
taken it yet, so the stop never stands beside the pause it replaced - and a start that never goes on puts back what it
wrote over and, once it has ended, stands for nothing asked of its engine after it; the standing is its session's, let go
as the session ends, so what is asked between two sessions - a pause or a stop the session's last poll finds in
`stop.json` among it, handed to the engine as every poll hands one, so the session an answer that poll takes drives the
run on with takes what the engine then stands on as it begins: a stop asked of it, by an `abort` that poll took or
before it, in the place of the pause asked beside it, which the session's line says the stop replaces - is stood on only
by the next session's start - until the start's own end is written, once it has sought every recommendation the run owes; a reader
judges that state only beside an owner it found live before reading it and still after, and a session's release removes its owner before
it takes its start's mark back. The budget's own question asks whether to spend more, so no advisor is asked about it: it says so, and is put to the
person as it is, once the budget's pause is complete. An idea a person types meanwhile, to it or to another, is weighed: the answer says first that this costs beyond the budget. What every advice spent is counted against the run's budget, an ended
one's among them, as it is taken - a step's question's on that step's measure (`measure.advice`),
written to the step's own record as it is taken, for a resume sums the run's spend from the steps' own
records: an
advice that spends the run to its reserve pauses it at once, and one taken while the run pauses
already asks no second pause. Where none was obtained - an advisor
that failed past its retries, a bar or an advisor's prompt that could not be read where the question
was raised among the reasons - the question says
why, and the person is asked all the same. The advisor is not asked where the recommendation is
there already: an agent's own questions carry theirs within them - a step's own agent's, and a
`pause` step's that shows an upstream step's questions - the engine gives its own to
`buildOutputs`, `compilerId`, `submodule`, `submoduleKept`, `pathTooLong`, `launchElsewhere` and the `failure` of a step the configuration is to put right, a
`disagreement` has that of the step that judged it, and an `olderIssue` that of its triage: its best solution, with its days; nor is it asked where the run's input or its
configuration answers, which no person is asked. A `test` step's
`filter` names the tests it runs, as units, read by who wrote them. A list written out in the flow
configuration is a person's: each unit is given to every leg's runner as written, after the
invocation's `filterArg`, all joined into one value by its `filterJoin` and each after a `filterArg`
of its own where nothing joins them, as `test --filter`, given more than once, gives them. An
expression read where the step starts yields names - an agent's, a plan's or a check's: each is
found as it is written in what each leg's runner lists after its own build, a unit's name or a
test's, never read as a pattern and never given to the runner as text, so a name its listing does
not hold runs nowhere, which the leg's line says, and a leg whose runner gives no exact choice runs
whole, saying why. None of ctest, `dotnet test` and
`dart test` runs the tests any unit names given its filter option apart - ctest keeps the last `-R`,
`dotnet test` refuses a second `--filter`, `dart test` runs only a test every `--name` matches - so
where an invocation of one declares no `filterJoin` its units are joined by `|`, the join the harness
knows each reads as alternatives, and `init` writes none; each is refused, when `config.json` is
read, an empty `filterJoin` or a join but `|`. So are `flutter test`, `dart test` started by
`dart run` or `fvm`, jest, vitest, Playwright and PHPUnit, each known by how its command starts it -
or, read as a run starts, by the script of its project that starts it - none of which runs them given
apart either: package:test runs only a test every `--name` matches, jest reads every `-t` as one
expression joined by `,`, vitest refuses a second `-t`, and Playwright's `--grep` and PHPUnit's
`--filter` keep only the last. One of several units Playwright would read as an expression between
two `/` - one that begins with `/` - or PHPUnit as no expression whole - one that does not begin with
a letter or a digit, or holds `/`, `@` or `#` - is refused, to be given in a run of its own. A batch
file's run is refused where an argument holds a `%`, a `"` or a control character, which no line
`cmd.exe` is handed carries to it as it is, and on Windows `fvm`'s, which hands what it is given to
`cmd.exe` unquoted, where one holds what cmd reads as its own, a `|` joining units among it; no test
runs. GoogleTest keeps only the last `--gtest_filter=`, so its
units are joined by `:`, and one of several that holds a `-`, after which it leaves out what it reads, is
refused. An option whose runner reads its value only in the same argument, as GoogleTest's do, is
declared with the `=` that ends it, and refused without it. A filter that reads no unit runs
no test: the step ends skipped, saying why - its `noTests`, filled where it starts. Its
`filterWhen` is an expression that switches the filter: where it reads false the step gives none
and every test of its legs runs. Its `affected` keeps the units it runs in the run's record of
affected tests (`.orchestrators/<run>/affected-tests.jsonl`, a line for each change) under the key it fills, written
before anything of the step runs, so a pause, a stop or a crash keeps them for the resume - where
its `filterWhen` reads false, or it gives no filter, that it runs every test of its legs, so the gate
runs every leg whole for it, as a step under `changes` or `both` whose `filterWhen` reads false says
under its work item, each leg it ran kept as that leg's whole choice: a later
step under the same key joins its units to the entry - a redo's and an undo's too, for an undo is
still its work item's change - and one its `when` skips removes it, its own entry alone. An entry holds one owner's
units, whichever step came first: a key another work item's entry holds - or one a step of no work item kept, where the
step is of a work item, or the reverse - fails the step 12, naming both, so the gate never credits one item with
another's tests; so does a step under `changes` or `both` whose work item's own key another owner's step filled - a key
spelled like a work item, `items[0]`, is that item's own, whether the run has made the item yet or not - and a
step whose check named units for its work item, or for itself where it is of none, under a key another owner's entry
holds, none of them kept - where a plan update, a stop's drain or its time limit ends the step in their own words, the
refusal is said beside them, never in their place. That, and a result a test step answered that is kept nowhere - its
entry taken out while it ran, or its key another owner's since - is said with why beside the step's output, never in
it, whatever ends the step once its runner has answered; and where its runner does not end within 90 s of a stop or of
its time limit, what its answer would keep - a work item's choice, how a step's units came out, whatever a
`route-findings` step's check names - is said kept nowhere, for no answer came, and one that comes later is not read:
each on the attempt's own entry of `step.json` (`measure.attempts[].keptNowhere`), each attempt's its own, and in the
run's report. An entry is of the work item it was kept for as the run's steps read it
now: where a later visit's work item could not be told from earlier ones, they are one item, the first the run
made standing for them, and an entry any of them kept is that item's. The units a check
named for a work item never join a filter: its steps under `changes` or `both` and the gate find each by name.
`run.affectedTests` reads every unit the record
holds, each once, with who gave it: a name as its text, a filter a person wrote as `{"filter": text}`,
and a step under a key that ran every test of its legs as `{"unknown": text}`, saying why, for which a
step's filter that reads it runs every leg whole too, though the entry is removed since: the record keeps every why it
said for the run's whole life (`unknownsSaid`), and an object saying one it never said fails the step 12. A
step's filter that reads one back gives its runner the filter as written, never looked up as a name, and
finds each name in each leg's listing; an object holding a filter no person wrote fails the step 12, so an
agent's text never becomes a runner's filter. `union(a, b, ...)` joins lists, each value once and a null
read as none. The
shipped implementation workflow tests each work item as its input `affectedFrom` says: `changes`,
its default, what the item's own changes affect, found from the run's codebase graph, with every test
a review's finding names for it in its `tests`; `named`, the units its plan names (`tests`) and those
its builder's answer adds, `union(input.item.tests, implement.latest.tests)`, alone; `both`, the two
together - and a later round's items, a remedy's and a way to split tests' always `both`, for no
baseline ran their tests (`--input affectedFrom=named`). Each item names its tests or says in
`noTests` why its change affects none, which the plan check holds it to (P-C9); its review judges the
reason, and each change that reaches no test. Those of its tests an item has still to write it names
in `newTests` too, and the baseline runs every other. The gate of each round runs what every item
built in the run kept (`filterFrom: items`) where the run's input `finalTests` is `affected`, its
default, and every test where it is `all` (`--input finalTests=all`).

A test step's `filterFrom` says where its units come from: `named`, the default, its filter;
`changes`, what its work item's own changes affect, found from the run's codebase graph and chosen
by each leg's runner after its own build - a change is one of the code itself, told declaration by
declaration by its own tokens and by what its references bind to, so a comment, layout, a `using`
nothing binds by, and code moved as it was change nothing; a test is chosen where its code comes to the
change by references its language or its build binds, so one that starts the program, reads a file by its
path or finds the change by reflection is to be named; `both`, those and its filter
together - a list written out given each leg's runner as written in a listing of its own, whose units
run beside what the changes chose, and an expression's names named for the item; `items`, what the
run's work items kept, leg by leg. `changes` and `both` work `in`
an agent some step of the flow writes the tree of, in a flow that graphs the codebase. Such a step
asks before any of its legs runs and keeps the ask in its directory (`affected-ask.json`); it ends
skipped, saying its `noTests`, where its item's changes reach no test, no
unit is named for it and each leg's runner can choose; and what each leg chose is kept under its item in `affected-tests.jsonl`, never
smaller - a unit once chosen stays, a leg once run whole stays whole, and a leg a later visit did
not choose on is owed again, so the gate runs it whole until a visit does. With `items` each leg runs
the units the items kept on it and the names given every leg - each found as it is written in what
its runner lists after its build, a unit's name or a test's, and given as a shard of them is, never
as its filter, for a name is never read as a pattern; a name its listing holds neither way runs
nowhere, which its line says - and the units its runner lists under every filter a step wrote out as
a list, given it as written in a listing of its own; every test where an item ran it whole, kept no choice on it or owes it one, or where an item's step ran every test of its legs - its filter read that which tests it
reads is not known, its `filterWhen` read false, whatever its `filterFrom`, or it gave no filter -
its line says which and why - and none where nothing was kept for it; a unit kept that its runner
lists no more ran nowhere, which its line says. `run.affectedTests` holds no leg an item ran whole,
so a filter that reads it - itself, through an input of a used workflow that its use's `with`
fills with it, or through an output a used workflow declares from it, or a list a block gathers of
such an output - is refused in a flow with a step that may choose by changes; and for an entry whose step ran every test of its legs it
holds an object that says under `unknown` why which tests it selects
is not known, and a step whose filter yields one runs every leg whole, whatever its `filterFrom`, its
line saying which and why, never skipped as naming no test - one that keeps its units under `affected` keeps each such
why with them, so `items` runs every leg whole for it too and `run.affectedTests` says it again, though the entry whose
units it read is removed later; any other
expression that decides what runs
- a `forEach`, a `when`, a `filterWhen`, a `repeat`'s `until` or `blocking`, a `preAnswer`'s `when` - and
reads `run.affectedTests`, itself or through such an input or output, is refused, for none can run whole where it is
not known.
`run.laterFilterFrom` is `both` past the first iteration of the nearest loop it is read in and absent
elsewhere, so `run.laterFilterFrom ?? input.affectedFrom` gives a later round's work both.

Who broke a red test is proved, not guessed, by the engine and with no model, at every test step of a
work item with a red leg - no key turns it off. Each test the leg's run reported red, or the leg
itself where its run named none (run again as that run ran it; its build, where it failed at its
build), runs again in the same tree on the build its run made, then once in a copy of that tree
with every change still in it: the copy holds no file git ignores, so where the test is not red there
as it was in its tree nobody is blamed for it, and the proof says why. It then runs twice in that copy
with the item's own changes taken out (`.orchestrators/<o>/temp/rerun-<agent>`), built there, then
on that build - a build is built there once. Each red test gets one verdict: `own`, it passed
without the item's changes twice, or built without them; `before`, it was red without them too,
twice, or its build failed there with the same first error (its code in its file, or its message where the tool gives no code); `changing`, a
result that changes from run to run; `untold`, saying why it could not be told - as where nothing of
the item's changes is in the tree, or the copy's build fails with another first error, both named -
never "not mine". A leg another machine runs is proved there, in a copy of that copy on its host; where
the host is lost, or the copy cannot be made there, the test is `untold`, saying what stopped it. An owner is named only where it is proved: the item, where all that was taken out
is known to be its own; or, for a test red before its changes, the one other work item whose own
record selected it, whose folded changes alone, taken out, made it pass twice, and whose changes
alone - every other work item's folded changes taken out, the item's own too - make it red. Needing
an item is not being red with it alone: where its changes alone pass, each other work item whose
folded changes the tree may hold is tried, and every item the test needs is named with it; where two
or more are needed, none is named alone, for it is red only with their changes together. A test red by its
time limit alone counts only once it was red with less beside it: it runs with the red tests alone and then,
red by its limit again, with none but those that were too; passed there, its verdict is `load`, no finding of
the code. Each red entry's `tests`
in the step's output says each verdict but a `before` that is not in the item's way, the step keeps the proof in its directory (`proof.json`,
which names every one, each run's ledger under `proof/<n>/`), and `run.red` says each after its leg. `mend` is given only
what is `own`, `changing` or `untold`, or `before` and in the item's way, and how many others are `before` (the entry's
`olderTests`): neither its rows, nor its digest, nor the first problem it starts from is one of those. A leg whose every red test is such a `before` or `load` fails nothing, as
`failOn: never` holds a red leg - the step ends done, its output's `passed` false, its red said and
in the item's checkpoint's known red - and the round's gate runs it again on everyone's code
together, where the self-audit judges it. Where the step names an `onPreExisting`, as the shipped ones do, such red tests are not
left at that: those no other work item is found to need are reported as older problems, one for each cause - the tests that
fail with the same words, whatever paths and numbers are in them, at the same place - with all its tests, and each has its
triage. A cause met again by another item is the same problem, and its fix is done once every test any item met of it was seen to
pass. Where it is not known of one of them whether another item broke it, the report says so, and the triage looks at the commit the run began at. A leg whose run may have failed beyond the tests it named
is never held so: its entry's `beyond` says why, and it fails as any red leg does. Nor is a leg that holds an
older failure that blocks the item (its entry's `blocks`): one red at its build, whoever broke it, for no test ran there, or
one with a red test the item's own step names. The item does not fold on such a leg. A broken build the engine reports to the
run's triage as `mend` ends (the step's `older`), and asks no agent where such failures are all that is red; the run fixes it at
its root before it tests the item again. A red test the item itself names is that item's work first: its builder is asked, and
mends it, or says in `preExisting` that its cause is not the item's, and then it is an older failure as a build is. One failure
is fixed once, however many items meet it at the same time: the first mends it or has it triaged, the others wait for that fix -
or for that item's work to be folded - each saying whom it waits for in `read-orchestrator-state`, and each is tested again on
its own after it; a fix that did not hold is made again once, for them all. Where other items' folded changes are proved to have
broken it, the report names them; a cause outside the repository is put to a person, once, with the failure's own error. A visit
the engine answers so counts for none of `mend`'s `maxVisits`: each follows a fix, and the fixes have their own bound. A fix
sends a step back so once: red of the same failure still, its worktree having taken nothing in since, that step's agent is asked,
told that the worktree was not brought up to date, and why. Where one fix of a failure is done and another is still to come, an item whose
worktree lacks the one that is done is given that one, and waits for no other. A fix is
tested as an item is: what it is there to fix is its own builder's to mend, and it is folded beside a leg another failure keeps
red only where its own failure is gone on every leg that showed it - the very test ran there and passed, the leg whose build failed was built, or the leg
whose run failed and named no test ran whole, whatever the fix's changes choose; a diagnosis of several items names in their `mends` which of them turns what green, and is told where it leaves one out - and every other red there is one the engine proved older and
reported, however the fix of that one stands. No item is folded so. A fix an item's worktree cannot take in, for both changed the same path, is
put to the item's builder with the paths. It costs one more run of what is red in the tree, a build
of the copy (incremental after the first) and two runs there, for each other item tried a view, a
build and two runs, and where items are needed one more of each for their changes alone, and for
each other item tried for a test they alone do not make red; the step holds its tree until it is
done.

At the gate - a test step of no work item - a red test is proved too. It runs again in the same
tree; red again there, its verdict is `red`, never `before`, so its leg fails as it would. It names
every work item whose own record selected it, with how the test came out in that item's own run
(each item's test step keeps, under the item's entry in `affected-tests.jsonl`, how each unit it ran
came out - `ran` - each red test with its verdict, one no unit it ran holds kept once for the run -
`unplaced` - and red in every result of it, the newest kept), and says it is red only in the
combined code where each of them passed it in its own run - a test of a unit, or of a leg run whole,
that passed there, or was red there by other tests alone, told by how the test itself came out, as
that run's reports said it (`reported`),
which an item's own run keeps whatever it chose: skipped where they said it
did not run, and not known where they do not say it ran, `why` in `selectedBy` saying why, never passed
from its unit's pass nor red from its unit's red - or that no work item selected it; a name an
item gives every leg selects what a listing of the leg found it to be, a unit's name or a test's - the
item's own listing of the leg where it kept one, else the gate's own, where the red test's unit's own
name is that unit - and a test no listing ties to it says whose choices of its leg's units could not
be matched to it - each item whose own listing of the leg chose units of it, where no run's listing
named the test's unit, or that kept no listing of the leg and gives names every leg the gate's listing
did not find or, for such a test, found units for, which may hold it - never that no work item
selected it, and a leg whose one red test is itself says so of each item of the second kind. A filter a person wrote selects what its runner listed under it, never a unit whose name is its text:
a step given names beside it keeps each leg's listing of both, as a choosing step keeps its choice,
and what it selected is read from that listing. A filter given its runner as written, with no names
beside it, lists nothing: its leg's line keeps every test its run reported (`reported`), so a test
only it may have selected on a leg is selected by it where its run there reported the test - skipped
in the item's own run where its reports said it did not run, never passed there, and as that run came
out where it came out neither passed nor red - by no
work item where its reports name every test it ran and not this one, and only where they may not -
its tests write no report the harness reads, a report could not be read whole, its run may have
failed beyond its red tests - says whether that filter selected it is not known, saying why.
Who may have selected a red test, though whether they did is not known - a choice no listing ties it to, a filter whose reports may not name
every test - is said of it by one rule: in place of who broke it where no item selected it, after
them where items did, and it is red only in the combined code only where each of them kept runs of
its leg that each passed, or were red by other tests alone, the test passing in each that ran it -
its reports naming it as one that ran - and some run naming it - the leg itself, where it is the one red test, passing in each - for not
known is no pass.
Each of them whose folded changes the tree holds is tried as at an item's step, without them in the
copy of the main tree (`.orchestrators/<o>/temp/rerun`), and named only where it alone is needed and
its changes alone - every other work item's folded changes taken out - make the test red; where they
do not, each other item it needs is found and named with it, and where two or more are needed none
is named, for the test is red only with their changes together. The gate's red entries say it in
`tests` (`selectedBy`, `combinedOnly`), and `run.red` after each leg.

The models a step runs on are the configuration's, under `providers`: each provider is a company
whose models the tool will reach - its API's address, its keys' names, its client - and each model's
entry says what it takes, holds and costs, with the date its numbers were read - in what `init`
writes, GLM 5.4 costs what GLM 5.3 does, for Z.AI has published no price of its own for it yet. A provider's keys
are `apiKeyNames`, the names of the variables that hold them in the git-ignored slot
`.harness-config/workflows/.env/`, in the order they are tried; a second key of one company is a
second name in the list, and no key is read from the process environment - a CI machine writes the
file. `list-agent-providers` says it all without saying one key: each provider, client and tier, for
every appointed key and token `present` or `missing`, and for each setting a client reads from the
slot and each web-search source's key `present` or `absent` (none is needed), exit 0 whatever is
missing. A name the slot holds in a file other users can change, or can read while it holds a key, is
`present, not usable`: a run refuses it by the same rule, and both say the file, who can reach it and the
command that makes it private; `--json` says it as `unusable` beside each `held`, null where the name can
be used or is not held, and else that reason. `--template` prints the agent sections as `init` writes them into a new config, to paste
into an existing one - outside a repository too, and where the configuration it is to repair does
not load. A name
declared in two of the slot's files is refused as the runner's value directories refuse one, a line
whose name is no variable's name (`[A-Z][A-Z0-9_]*`) is refused by its line number alone - it may be
part of a key pasted on its own - and a file where the slot's directory should be is refused rather
than read as an empty slot. Where a value of the slot is read - a step's key as the run starts its
agent, a search source's, a setting such as the program a client starts - a file other users can
change, or can read while it holds a key, is refused with the command
that fixes it; a setting, such as `CLAUDE_EXECUTABLE`, is no key. `validate-workflow`
names every key a step's model would read that no file of the slot declares, with the steps that
would read it, and still passes - a machine that only checks a configuration needs no key. A model
reached through `claude-api` or `glm` reads its provider's keys; one reached through `claude-code`
signs in by the client's `auth` (`agentClients.claude-code.auth`): `login`, the machine's login,
where nothing is said, reading no key; `apiKey`, the provider's keys in their order; `oauthToken`
or `authToken`, the token the slot holds under the entry's `token` (`CLAUDE_CODE_OAUTH_TOKEN` or
`ANTHROPIC_AUTH_TOKEN` where it names none) - a name and never a token, appointed once beside
every provider's keys. Its `configDir` and `executable` name the variables of the slot that hold a
specific login's Claude Code directory and a program to start in place of npm's
(`CLAUDE_CONFIG_DIR` and `CLAUDE_EXECUTABLE` where they name none), appointed once the same way and
never a key. The credential slots - the runner's two
value directories and this one among them - are never handed to an agent, seeded from the main tree
or folded back into it, whatever git or the ignore block says.

Choosing a key is the engine's, where it runs a run's steps: a step starts on the first key of its
model's provider the slot holds and no remembered limit covers, or - `balanceKeyUsage` on (off by
default) - on the one that spent least in the last seven days, keys that spent alike in the list's
order, whatever tier, model, step, run or side-task spent it; the key is chosen when the step starts
and kept for it, and a limit or a rejected key moves it to the next in the same order. What a key
spent is what the engine counts for each request served with it, at the configuration's prices - or,
for a Claude Code launch, what the launch reports - recorded by the key's name, never its value, in
`.orchestrators/.key-spend/<week>.jsonl`, the repository's records across runs, a file for each week
named by its first day: one line for each key and model of each entry of a step's order that ran -
one that was stopped or refused on its way among them - appended to the file of its week, so a run
that moved keys while it worked books what each key spent to that key; a key's week is read of this
week's file and the last's, and a week's file is dropped whole, after an entry's line, once its week
ended seven days before that entry - a file another program holds waited for, and what cannot be
dropped said as a notice apart from the line, which stands. A line of
either file that does not read is refused, naming the file, the line and the remedy:
remove the line, or the file, and what it held is no longer counted. What the same key
spends elsewhere - another repository, another machine, another tool - is not seen. Each request an
API client sends, and each Claude Code launch, goes through the gate of its provider and key (the
client's parallel bound, its optional pacing buckets and a 429's cool-down, below), beside the
orchestrator's `maxReasoningAgents`.

The Claude Code this tool uses is the one npm installs, and no other: the tool asks npm where its
global packages are and starts the program the package names, by its full path - never a launcher,
never a batch file, and on Windows `npm.cmd` itself is never started: the tool does what that file
does and starts npm's own `npm-cli.js` with node. A run that needs a Claude model through the
`claude-code` client needs npm, and no other run does. Where npm has no Claude Code, or one older
than this tool needs, it is installed or updated with
`npm install -g @anthropic-ai/claude-code@2.1.352` - never with sudo, never past the version
needed, never beside a running session of that installation: a process that runs its program or
node running its script, a `claude` that node runs, or a `claude` whose program the machine will
not say (another user's, on Linux), each named in the refusal; a `claude` installed any other way
whose program the machine names does not count, and a process table that could be read by names
alone refuses the change, saying why. The change runs under the same machine-wide lock and the
same never-stopped, read-back sequence `update-tool` has, given no time of its own: it and every
question around it - npm's prefix and root, the program's version, the links of the paths running
processes start from - are waited for to their end, each told every 5 minutes as a line of the
command that asked, so an install through a slow proxy is waited for and ready; after a change that
failed, as after one that ran, it says what npm holds since.
A run takes that step before a reasoning step that reaches Claude Code starts its agent, and
`run-side-task` before its chat, each with its refusals. The run's advisor and its reporter only
read, so they only find Claude Code and never take that step: where it is missing or too old, no
advice is obtained - the question says why - and no model words the reporter's answer, the status
answering with the facts alone and `ask-orchestrator` refused. A program the slot names (`CLAUDE_EXECUTABLE`, or the name the client's
`executable` gives) is a person's own choice:
started as named and never installed or updated, and a slot that cannot give it is refused, never
passed over for npm's. A client's `update` key (`agentClients.<client>.update`, true by default)
and `DISABLE_UPDATES` in the tool's own environment turn installing and updating off, and a run
that then needs one that is missing or too old is refused with the command to run by hand.

A pattern written for this tool - a restriction, a step's writes, a fold's within, a plan's ownedPaths and
forbiddenPaths, codebaseGraph's include and exclude, a web source's, keepOnFailure, results, test.inputs - takes '*' and
'?' within a name, '**' for any directories (test.inputs matches the files of one directory by their names alone, in any
case), a choice '{a,b}' and a class '[ch]', '[a-z]' or '[!x]', and a name that holds brackets or braces matches itself.
One whose brace or bracket nothing closes is refused where its file is read, and so is one that begins with '!', which
would take everything but what follows it: a list names what it takes. A restriction refuses its own letters beside what
its choices and classes stand for, and takes no '[!x]', which could leave open another spelling of a name it means.
sync.neverTransfer, sync.exclude and lineEndings.exclude are lists of paths and no patterns: a choice is refused there
as '*' is, one entry each written in its place.

What an agent may do is one policy, the same on every client: everything is allowed except the
places no agent reaches and the restrictions - which only ever refuse, from every source at once,
and never remove one another's. A restriction is one string,
`Write(.github/**)`, `Read(secrets/**)` or `Web(pastebin.com)`: `Write` and `Read` path patterns as
gitignore reads them, matched against the path as it stands under each of the agent's roots, and
`Web` one domain, the domain and every name under it, or `Web(*)` the web whole. No rule is of commands: no agent runs a
command line, and none narrows which program its `run` capability runs. A
repository declares them under
`agentPolicy.restrictions`, and a workflow's definitions and steps add their own to them, all applied
together - each read where its file is, a rule that does not read refused there; `agentPolicy.webDomains` is the allow list beside them of the
pages an agent reads and the results a search gives, a search source's own requests held to the
`Web(...)` rules alone (left out, any address, the machine's own and its network's among them). An
address whose slashes after its scheme readers read apart - any scheme but its two slashes and a
host after them (`http:/\host`, `gopher:/host`, `http:///host`), or no slash after an `http`,
`https`, `ws`, `wss` or `ftp` scheme (`https:host`) - or whose host is spelled beyond ASCII (its
`xn--` form is read as written), names no host the policy can decide, and is denied. Refused always,
not configurable: writes outside an agent's writable roots or in a submodule its work does not name, and every read and write of a credential
slot or a Claude Code directory of the run's, or of a place the user keeps credentials in (the
isolation's list, below), and every search over one. No agent starts while this tool itself runs
elevated: its step is recorded never started, saying so, before any client is taken. A path is
decided as asked and as resolved, a refusal holding it by both names macOS gives what is on its data
volume as well; a refusal's places, and the names its patterns match, compare on
every system by a key no file system's matching is finer than - either normalization, case folded in
full, each unit upper-cased - a rule whose pattern that key cannot match soundly (text beside a
wildcard that begins or ends with a mark of a canonical class other than 0 once decomposed (an
accented letter's), an iota or half of a surrogate pair) refused
where it is read; and a writable root lets a path through as each directory that looks up a name of
the root, and the root itself, compares names - its own name by the one above it - exactly where one cannot say. A
path's names are parted as its system parts them - on Windows by either slash, elsewhere by `/` alone, a backslash
there a character of a name (`a\b` in the root lies under no directory `a`) - by a rule's patterns, the step's
writes and each place it is read beneath alike; a pattern itself is read with either slash on every system. On
Windows each segment of a path is read as the name Windows reaches by it before any refusal compares
it, in every path a file tool is given - a read's, a write's, a move's and a removal's alike: its
trailing dots and spaces dropped (`.git.`, `k. .`), an NTFS stream's or attribute's suffix dropped
(`.git::$INDEX_ALLOCATION`, `k::$DATA`), and a short name (`GIT~1`, `harnes~1`, in any case) read
as its long name where the path is there - the system's own answer, whatever short names the volume
gives - and, where it is not, as each guarded name it could shorten as well, for the place may be
made after the path is read, and the short name then reach it. However many short names a path
holds, it is decided by how its readings stand to each refusal, never one reading at a time: a path
of sixty short names, 3^60 readings, is decided as every reading would decide it. On Windows a device
prefix (`\\?\`, `\\.\`, `\??\`) is dropped from a path and from what the runtime makes of it - one
naming no drive and no share, a volume by its id or a pipe, is a place it cannot tell, and denied -
and a shell's spelling of a drive (`/c/x`, `/cygdrive/c/x`, `/mnt/c/x`) is read both as the drive
(`C:\x`) and as the directory it names on the current drive, an action allowed only where both are.
Git's own files - a `.git`, file or directory, at any depth beneath a
root and by any spelling a file system takes for it, a nested repository's and a submodule's too (`Write(**/.git/**)`), beneath the
worktree and the main checkout it was made from - are not written by any tool of an agent's, whatever
`worktreeRules` and `protectedPaths` say: a git of the tool's reads their configuration and runs their hooks
with the user's rights. The worktree rules
(`agentPolicy.worktreeRules`, on unless turned off) keep an agent from editing its own policy
or what the next launch loads (`.harness-config/config.json`, `.harness-config/orchestrators/**`,
`.harness-config/skills/**` - but for a step whose `writes` names one skill's own directory by
name, `.harness-config/skills/<name>/...`, which opens that skill alone -
`.harness-config/runner/**`, `.claude/settings*.json`, `.mcp.json`). Whatever any switch says, the
tool's own state is written by its verbs alone, a place of the agent's own within it, as its work
directory is, the one exception. The protected paths (`agentPolicy.protectedPaths`, on unless turned off) are the
writes Claude Code guards - `.vscode`, `.claude`, `.npmrc`, `.envrc`, `gradle-wrapper.properties` and the rest
of its list, with what it was seen to guard besides, each a name in any letter case, at any depth, with everything beneath it - and this tool's own
besides: `.ssh/**`, fish's configuration and the package managers' manifests and lock files, such as
`package.json`. `help agent-clients` prints both and a test pins them; they are refused on every client, so a role
is not stopped on one where it passes on another; turning them off takes this tool's refusal away, and Claude
Code's own guard stays Claude Code's. A step's `writes` is the one source that narrows: where a
step has them, a write under its worktree that matches none of their patterns is denied, and so is
a delete - but of what the step made itself, a path of its worktree git does not track that was
not there when the step's run began, as its first start records the worktree's untracked paths
(`untracked-at-start.jsonl` in its directory, which every later attempt, answer and resume reads):
what it made itself anywhere in its worktree - a build's outputs among it - it may take back, by
`delete_file`, by `delete_directory` where all a directory holds is that, and from a move's
source, while a path git tracks or ignores, or one that was there, stays narrowed, and so does a
write over the step's own making, which leaves a path standing outside them; a refusal of such a
delete says so. A step that has them writes `.temp/` of its worktree besides, its scratch: it is made with a
`.gitignore` of its own, so git ignores all it holds and no fold takes any; what the repository tracks there stays the repository's, and where
its own `.gitignore` there says otherwise, the worktree's `info/exclude` names the directory. Its entries are read from the worktree's root, as a work item's owned paths are: a
name with no `/` is the root's own, and a path names what is beneath it only where it names a
directory - one the run's start tree holds, or one ending in `/`. An entry whose meaning that
reading changed says so where it refuses: a write beneath `docs/generated`, which names a file,
is told a directory to be made is written `docs/generated/`, and one of `notes/a.md` under
`*.md`, which names the root's own, that `**/*.md` names any depth - and, where it names a file because the run's
start tree could not be read, why that tree could not be. The reporter's reads are narrowed to the
run's directory alone, with no leg tool, no write and no web at all. For Claude Code the same policy is rendered, never re-decided, into the launch's
settings: an ask rule for every tool, and the restrictions as deny rules, absolute once for each
root in the POSIX form Claude Code matches (`//c/x` for `C:\x`), each name the name it is in Claude Code's
gitignore patterns - a `\`, `*`, `?`, `[`, `]`, `!` or `#` and the white space a name ends with written after a
backslash, and a line break, which no such pattern holds, as `?` (any one character), a broader deny on the
safe side - and a rule's pattern meaning there what it means to the engine (`*.env` as `**/*.env`, `build/` as
`**/build/**`), a `Write` rule as the `Edit` rule
Claude Code holds its file tools' writes to, a read of each credential slot and Claude Code
directory beside them; a call those rules refuse before the engine is asked is counted and
recorded as Claude Code's own denial. This is policy, not a sandbox: it decides what a call names - a file tool's path, a search's
place, a page's address - never what a program reads by itself: the builds, tests and runners the leg
tools run are the repository's own code, which opens files as the user it runs as, held beneath this
by the operating system's isolation alone (below); what no file tool reads or writes is the slot
itself, in any root. Where this tool cannot decide a call it denies it, never allows: nothing
runs while the host that would answer is silent or gone. The policy is built and holds every
action behind it; the `claude-code` client asks it of every call, the tool runtime below decides
by it each call it runs - every call of the `claude-code` client's tools, served through the
engine's tool server, and every call of the API clients, the `claude-api` and `glm` clients below - for every agent
a command of this tool runs: a run's reasoning steps, its advisor and its reporter, and a
side-task.

Beneath the policy, the operating system isolates what runs the agents' work - a leg's build, tests
and runs, a program an agent runs, a commit's and a push's hooks, each said below - and a `claude-code` launch's own process,
but on Windows, so the repository's code, whatever an agent wrote into it, still reads no credential slot, and
writes none of git's code-running files, none of its pointers to another repository and none of the
tool's state; what it leaves that git outside would go on with as it lies - an operation's state, a
replacement - fails what ran once it has, and the rest it writes is the work itself, whose limits are
said below. No agent runs a command line. On Linux, WSL 2's included, the mechanism is the system's
bubblewrap 0.8 or newer -
the first `bwrap` in an absolute directory of the PATH outside the tree, none where the user could
write it or a directory above it, for the tool runs it outside - on macOS the system's own sandbox,
`/usr/bin/sandbox-exec`, and on Windows Microsoft's MXC process container, made through MXC's own
library (`Microsoft.Mxc.Sdk`, MIT, named in [THIRD-PARTY-NOTICES](THIRD-PARTY-NOTICES)); each is what
the contained step becomes in the child's place - on Windows this tool again, inside the step's job,
which starts the program inside a container of its own and hands back its streams and its exit code -
so no child runs outside it for an instant.

Inside it the machine is read-only. Written are the agent's writable roots - its worktree, its work
directory - and what git writes of a tree it writes: its own git directory alone. A main checkout's `.git`
is written whole, and an agent's worktree a repository of its own, for git makes its lock files directly
in it, but a main checkout's `commondir` - made naming the directory itself, which git takes as no
pointer, where a file made would lead every git to another repository's own files, and never made in a
repository that keeps its refs in a reftable, where any file there breaks every commit git makes on a
branch - and its `worktrees/`; a linked worktree's own git directory is its directory under the common directory's
`worktrees/`, and the common directory itself - its `objects/`, its `refs/` and `reftable/` wherever
the repository keeps them, its `logs/` and Git LFS's `lfs/` where there is one - is read-only to the
work: `git add`, `commit`, `fetch`, `rm` and `status` write the objects, the index and the refs in a
main checkout and in an agent's repository, while in a linked worktree - a leg
pinned to a plain worktree - `git add` and `git fetch` fail there, said at each launch
over one and on each leg's line over one; and in a main checkout what writes another worktree's git directory: `git worktree add`,
`move`, `remove` and `prune`, `git`
gc where there are linked worktrees. The refs written are those of a repository whose git directory
the work writes whole - the main checkout's over a side-task, a leg in place and a run's commit and
push hooks, an agent's own in its repository - every branch, tag,
stash and remote-tracking ref, and their reflogs - which the work run there can move; a run's push
sends the newest commit its records hold, never what the branch names later. Written too are a
temporary directory of the execution's own - under the isolation's own, taken away when it ends,
named by `TMPDIR` - on Linux the system's `/tmp` inside, so nothing another process keeps there is
reached, on Windows MXC's own; and the declared tool caches, each pointed by
its variable into the cache directory of the child's write scope - the places it writes and the Unix
sockets outside it reaches (`IsolationCaches.ScopeName`) - under the isolation's own
(`dssharness-isolation/caches` under the directory `DSSHARNESS_USER_STATE` names, where it names one,
else under `XDG_CACHE_HOME`, else `~/.cache` - `~/Library/Caches` on macOS - and
`~/.dssharness-isolation/caches` on Windows, whose container writes nothing below `AppData` - what an older
version kept there goes as its places do; each scope's directory beside a `.scope` file naming its places),
so a package one child plants is run only by a child that writes everything it writes - the next
launch of the agent, the next run of the leg - never by one that writes another tree or the main
checkout, a commit's or a push's hooks among them, or reaches the user's SSH agent, and a scope's
caches are taken away once none of its places is left (`IsolationCaches.Sweep`): `NUGET_PACKAGES`, `NUGET_HTTP_CACHE_PATH`, `NUGET_PLUGINS_CACHE_PATH`, `NUGET_SCRATCH` (its locks), `npm_config_cache`,
`YARN_CACHE_FOLDER`, `PIP_CACHE_DIR`, `UV_CACHE_DIR`, `CARGO_HOME`, `GOMODCACHE`, `GOCACHE`,
`GRADLE_USER_HOME`, `CCACHE_DIR`, `npm_config_store_dir` (pnpm's store), `YARN_GLOBAL_FOLDER` (Yarn 2
and later), `BUN_INSTALL_CACHE_DIR`, `PUB_CACHE` (Dart's and Flutter's) and `XDG_CACHE_HOME`
(`IsolationCaches.Declared`, listed by `help agent-clients`). The user's own caches stay read-only,
for a cache is code a later build runs as it lies; Cargo, Gradle and pub keep theirs in a home the
variable moves whole, so what the user keeps there - a registry, a property, a tool pub activated - is
not read inside, and Maven's local repository has none, so a Maven build names another with
`-Dmaven.repo.local`. Moving `XDG_CACHE_HOME` moves what the user installed under it too: on Linux
Playwright's browsers are read where they are (`PLAYWRIGHT_BROWSERS_PATH` at the user's `ms-playwright`, where it is there and the
variable names none already), so a browser installed inside fails; everything else there - Hugging
Face's models, pre-commit's environments - is fetched again into the scope's own. NuGet's packages are not:
before a scope's first work that starts `dotnet`, each package the user has and the main checkout names - what its
restores resolved, or what its projects write where one was not restored, with its tools, its SDKs that are packages and
what each needs - is copied into the scope's folder (`PersonsPackages`), from the folder `NUGET_PACKAGES`
names, else a `nuget.config`'s `globalPackagesFolder`, else `~/.nuget/packages`, where nothing is written. So a build
there fetches only what the user lacks, and one with no source it may ask restores from what they have. Where they cannot
be copied, as on a full disk, the work goes on and says why. Every child inside is
started with `DOTNET_ADD_GLOBAL_TOOLS_TO_PATH=false` and `DOTNET_GENERATE_ASPNET_CERTIFICATE=false`
(`DotnetFirstRun`), so `dotnet` does not try to change the user's PATH or make a certificate at the first
command of an SDK.
Inside Windows' container dotnet is started further with `DOTNET_CLI_TELEMETRY_OPTOUT=1`, for its telemetry
opens a key of the registry the container keeps from it and no command would start, and with
`DOTNET_CLI_USE_MSBUILD_SERVER=0` and `UseSharedCompilation=false`; and each build, clean, msbuild, pack,
publish, restore and test of it - but one of a file-based app (`dotnet build app.cs`), which dotnet builds in its
own process - is given `-m:1` last, whatever count it names and though a log's command line does not show it, for the build tool reaches its other processes through pipes no program there opens. So a
build there takes its projects one after another; a build that a script or a test starts by itself, and
`dotnet run` of a project that refers to another, gives `-m:1` or builds first. A package feed that asks for a
sign-in is given none inside, for the user's credentials are hidden from the agents' work, and the build's
failure says so (NU1301 with 401 or 403): a `nuget.config` in the tree that clears `packageSources` and names
only feeds that ask for none, or a folder of packages, lets it restore.
That command also writes a mark in the account (`~/.dotnet`), and NuGet its own
configuration where there is none, which no setting stops and which fails inside; so before a leg, a
program of an agent's or a commit's or a push's hooks start, the tool runs `dotnet nuget list source` once
outside (`DotnetFirstCommand`), for the SDK the tree's `global.json` chooses, where the account holds no
mark of it: from an empty folder of its own, with both settings, reaching no network and running nothing
of the tree. An SDK the tree brings itself (`sdk.paths` of that file) is never run outside; one that has run
no command is said. Only the `global.json` at the tree's root or above it is read, never one of a folder
below. Where a first command cannot be run, the work starts all the same, and the leg's line, the program's
answer or the refusal of a commit or a push whose hooks failed says why. A `claude-code`
launch's own process runs every git it starts with a bare repository used only where it is named
(`safe.bareRepository=explicit`, through `GIT_CONFIG_COUNT`, `AgentIsolation.GitVariablesOver`, counted after the
user's own pairs, which it keeps, so it stands over theirs; git reads `GIT_CONFIG_PARAMETERS` - a `git -c` above the
launch, inherited - after it, so a setting there stands over this one; a count git would refuse leaves the launch with no isolation) - a cheap default,
not a guard, as a process that runs git chooses where it reads the setting through its own environment. Hidden - an
empty place under bubblewrap, refused by macOS's sandbox, denied by MXC's container - are every
credential slot of the main checkout and every Claude Code directory - `~/.claude`, the tool's own
and the one the slot names for the `claude-code` client's logins (`HiddenGroundReader`, which reads
them with the places the user keeps credentials in, once, for a launch, the tool's executions, a pull
out of a host reaching this machine's files and a host serving its copy alike, each once - two
spellings of a place one on Windows alone, both kept elsewhere, where a volume may hold both - each
read as a place the user keeps credentials in is, below:
`CLAUDE_CONFIG_DIR=C:\x\claude..`, or the slot's, refuses every one of them, naming it,
`C:\x\claude.` is `C:\x\claude`, and one that is no whole path is refused too), this tool's own sign-ins outside that checkout (`KeptSignIns`: the
credential slots that hold anything in the person's other checkouts - each folder with a `.harness-config`, whether or not a command of this tool
ever ran in it, looked for at each start in every folder above the main checkout, in the home and on Windows in each drive's root, down to two folders below each, and wherever
the machine's record of repositories names one, the system's folder for temporary files not looked through; the Claude Code directories the person's checkouts sign in from are hidden too, each recorded for the account by the launches for its own checkout; a checkout kept elsewhere is yours to name in
`agentPolicy.hiddenPlaces`, though macOS's sandbox keeps every such slot outside the places the work writes from being read by how its path ends, and an agent's file tools do so on every system - and the folder `hosts` of this tool's directory for its user, both where `DSSHARNESS_USER_STATE` puts
it and where it is without) - with
`~/.claude.json` beside each, each tree's
place for its mirror,
`dssharness-mirror` in its git directory, made first where it is not there - which holds the mirror of
the tree, of its git directories and of every repository of its own below it - and the directory
`mirror-locks` in the account's isolation directory, below the account's home as the system keeps it,
that holds the lock every git of the tool's over a mirror holds, whatever tree the launch works over
and whichever process launched it, which a process that could open it could hold for ever - and on
Windows a `claude-code` launch's own read, below.
Hidden too, from every execution of the agents' work and a `claude-code` launch's own process alike where one holds it, are the places
the user keeps credentials in (`UserCredentials.Declared`, listed by `help agent-clients`): `~/.ssh`
but its `known_hosts` and `config`, which ssh reads itself to reach a host; `~/.aws`, `~/.azure`,
gh's `~/.config/gh`, `~/.kube`, `~/.docker/config.json`, `~/.netrc` (and `~/_netrc` on Windows),
`~/.git-credentials` and git's `~/.config/git/credentials`, GnuPG's `private-keys-v1.d` and
`secring.gpg`, `~/.config/gcloud`, `~/.npmrc`, `~/.pypirc`, Cargo's `credentials.toml`, Maven's
`settings-security.xml` and Gradle's `gradle.properties` - each also where its tool's own variable moves
it in this tool's environment (`GNUPGHOME`, `DOCKER_CONFIG`, `GH_CONFIG_DIR`, `KUBECONFIG`,
`AWS_SHARED_CREDENTIALS_FILE` and their kind), what is under `~/.config` where `XDG_CONFIG_HOME` names another place too, and on
Windows gh's, GnuPG's and Google Cloud's under `%APPDATA%`, and GnuPG's where the registry value
`HomeDir` names it - on Windows a variable's value by a device's prefix read as the place on the drive
or the share it names. On every system a value that is no whole path, which each program reading it
reads from wherever it starts - and on Windows one on a device that is no drive and no share, or one
Windows reads as another place wherever it is read whole (below) - refuses every launch, execution,
pull and serving host that would hide it, naming the variable and what to do as fits it and this system:
set it before this tool starts, or unset it - each entry of a list set, or removed - to a whole path,
on Windows on a drive or a share whose names Windows keeps as they are spelt; a Claude Code directory
the slot names is set in the slot, or removed from it, a home no reader can tell is `HOME` set or unset
off Windows and the account's profile folder moved on Windows, and the folder Windows keeps for
`APPDATA` is moved. A place in the home is hidden whatever a variable names, for a login of before it was set, or of a
shell without it, is there still. Two variables fall back to a place in the home where they name none
(`UserCredentials.FallingBack`), each with which readers take which place: `XDG_CONFIG_HOME` to
`~/.config`, the XDG Base Directory Specification's default, git and gh reading the place it names; and
`APPDATA` to `~/AppData/Roaming`, the folder Windows sets it to for every account, gh reading the place
it names and GnuPG perhaps the folder the system keeps for it whatever the variable names - so that
folder (`FOLDERID_RoamingAppData`, which `IHostPlatform.RoamingApplicationData` answers and no variable moves) is
hidden too, beside the variable's. A relative value of either refuses as any other's does, for git and gh
read a relative `XDG_CONFIG_HOME`, and gh a relative `APPDATA`, from wherever each starts, whatever the
specification says; so does an `APPDATA` that is a drive's letter and colon alone (`C:`), which gh and Google
Cloud's CLI join their folders to with no separator after the colon (`C:gcloud`, Go's `filepath.Join` and
Python's `ntpath.join`): the folder in whatever directory is current on that drive for the program reading it. GnuPG reads `HomeDir` where `GNUPGHOME`
names none, before that folder: in `HKEY_CURRENT_USER\Software\GNU\GnuPG`,
else in `HKEY_LOCAL_MACHINE\Software\GNU\GnuPG` and its 32-bit view's
`HKEY_LOCAL_MACHINE\Software\WOW6432Node\GNU\GnuPG`, both hidden, for either GnuPG may be installed
(`UserCredentials.RegistryHeld`, read through `IHostPlatform.RegistryValue`, the 32-bit view's key told from
the key by `RegistryViews.ThirtyTwoBitKey`; no variable moves it); one there
but empty names none. Its text is read as a variable's value is, and it is refused, naming it and what to
do, where it is no string, expandable string or 32-bit number or cannot be read - never taken for none, the
machine's read after one the user's hive holds that cannot be read. On Windows GnuPG reads `GNUPGHOME` and
`HomeDir` alike, by one owner (`GnuPGOnWindows`, the heads `UserCredentials.GnuPGReadsOnWindows`): its
runtime holds the value through the system's ANSI code page (`IHostPlatform.AnsiCodePage`, the system's own
conversion), GnuPG fixes those bytes up as its `homedir.c` does (`copy_dir_with_fixup`, and for `HomeDir`
its trailing backslashes stripped first) - a drive's letter and colon with no separator after them given a
backslash, so `C:x` is `C:\x` and not refused, trailing separators dropped but one after a colon, every run
of backslashes folded into one unless the value begins as a share (two backslashes, no third), which is left
as it is - and opens the place they name as UTF-8: another place than the
one spelt wherever the code page is not UTF-8 and the value is not ASCII. That place is hidden beside the
one spelt where that one is whole, and a value the code page cannot hold - a best fit or its default standing in for a character - is a
place no reader can tell, refused, naming it and what to do in characters the code page holds. A value
beginning `~/` is read in the home only for a variable whose every reader
reads it so, as the one table `UserCredentials.HomeShorthandReaders` says with which readers read it how,
each variable found by its name as the system compares names (`EnvironmentVariables.NamesOn`, in any
case on Windows): `GNUPGHOME`, read below this tool's home - `HOME`, else the account's, as GnuPG reads
it - off Windows, and refused on Windows, where GnuPG reads it so only where `HOME` names one. Any other
variable's is no whole path, refused: among them `AWS_SHARED_CREDENTIALS_FILE` and `AWS_CONFIG_FILE`,
which botocore reads in the home but the AWS SDK for Go as it is spelt, and `NPM_CONFIG_USERCONFIG`,
which npm reads in the home but pnpm as it is spelt. Under MXC's container, which grants nothing
beneath a denial, `~/.ssh` is hidden whole. `agentPolicy.hiddenPlaces` adds more and takes none away:
each a whole path or one under `~/`, a directory where it ends with a separator, else a file - refused
given empty, and where an entry is no whole path, climbs with `..`, holds a pattern, names a device
that is no drive and no share, whose place its text cannot tell (`\\.\pipe\...`, a volume by its
number), is a root or the home itself as each system that reads it makes it whole - its `.` parts
read as nothing, and a last part Windows trims away trimmed (`~/.`, `C:\.`, `~/...`, `C:\ `) - or
names a place Windows reads as another wherever it is read whole: a last name ending in a dot or a
space that only a separator after it keeps, which every reader handed the place drops (`~/.../` is
the home to them, `C:\ \` the drive, `/x /` `\x` on whichever drive Windows reads it), an entry
without that separator judged as a directory too, read with the one every program reading what it
holds adds, for its text cannot tell a directory from a file (`C:\secrets\vault..` is refused,
`C:\secrets\token.` is `C:\secrets\token` either way) - `config.json`
is one file read on every system, so an entry any system it may run on reads as another place is
refused, `/x /` as much as `~/.../`. A variable's
place is read so too - a directory's as every program reading it reads it, before the separator that
program adds, so `GH_CONFIG_DIR=C:\x\gh..` is such a place and `C:\x\gh.` is `C:\x\gh` - and also one by
`\\?\` whose name Windows reads otherwise without it (`\\?\C:\keys.` names `keys.`, `C:\keys.` names
`keys`).
On Windows
an entry by a device's prefix is the place on the drive or the share it names (`\\.\C:\keys` is
`C:\keys`), to the policy and the isolation alike. The policy refuses a file tool's read and write
in one, ssh's own files among them, and a search over one, as it refuses a slot. Left out, for builds read them: NuGet's
`~/.nuget/NuGet/NuGet.Config` (`%APPDATA%\NuGet\NuGet.Config` on Windows), whose package sources
every restore reads, and Maven's `~/.m2/settings.xml`, whose mirrors and repositories every Maven
build reads - each refuses a file it cannot read - so a password either holds is better given as a
value (NuGet's `NuGetPackageSourceCredentials_<source>`, Maven's `${env.NAME}`). A build that reads a
hidden place fails inside - a private registry's token in `~/.npmrc`, a cloud's key in `~/.aws`, a
git dependency fetched over ssh with the user's own key: hand it the secret as a value in the
runner's environment instead, which this tool reads and gives its steps. A place that is not there is
made, empty, only where a command could make it, inside a place written: every isolated child reads
the home alone, so nothing is made there and the user's home is left as it is. One that holds a tree,
or a place written, leaves the launch or the execution with no isolation, saying which.
In a WSL distribution the places of the same list, with what `agentPolicy.hiddenPlaces` adds, are
read in the Windows machine's user's profile too - an entry under `~/` below that profile, a whole
Windows path as it stands - and they and its `.claude` are kept from the agents' work under either
mode and from a file tool too, wherever a mount reaches that profile (`/mnt/c/Users/<user>`) - the
one that machine names, asked through WSL's interop, else every one under `Users` this user may
list; each is hidden by every mount that opens it, a letter `subst` put over it among them, and one
that cannot be, for its mount holds what the work writes or is inside it, is hidden at its own
spelling alone: the work is isolated so and says which it can read, by another spelling of a name on
its way, as it starts and in its records (`isolation.readable`). A directory on the way to one that holds more names than bubblewrap's command
line takes, some 3000, is read as it stands: a place in it is hidden at its own spelling, and it is
said that another spelling of a name on its way reads it. One of hundreds of names is laid name by
name, which makes each start slower: the line says how many it holds and for which place, and a start
is quick with no hidden place in it, or fewer names. A drive of some 200 names on the way to its hidden
places adds about a second to each leg: the price of a place that opens by no spelling of its name. The
Windows user's `AppData\Local\Temp`, and
`C:\Windows\Temp`, is empty to the agents' work where a hidden place is in it, unless a directory of
`PATH` or a root the work reads is there too, and that is said. Where a mount does not say what it mounts (`virtiofs`), it says that it may;
and with no other mount no place is known, so none is named and a file tool is kept from none. Not
covered: a place one of that user's own variables, or GnuPG's `HomeDir` in the registry, moves; a
hidden place that is made, or that a link at it or on its way leads elsewhere, while the work runs, to a
command that runs as it does. The next has it hidden where it is by then, that Windows user's among them, and
links that lead round are said and stop nothing; on a Windows drive at its
own spelling alone where no mount was made anew without it, which is said, and under `required` no
further command starts with one of this user's own read so. A drive mounted while the work runs is met by the next command as
well. One that leads by then to what holds the work's tree has no rule, for that would hide the tree: it is said, and under
`required` no further command starts. An agent's file tools refuse each where it leads as the call begins. The names a drive's mount
is made anew with stay those of the work's start, and open nothing: what came since is not there inside. Hidden with them are that user's sign-ins of this tool and the credential slots of their own checkouts that hold anything, looked for two folders down from the profile and each drive mounted whole, and wherever this tool's record there names one; one kept elsewhere is yours to name. Not covered either: what Windows' Credential Manager keeps.
Written by nobody, inside what is written, are git's code-running files and its pointers to its own
directories and to other content: the hooks git runs and the common directory's `hooks/` beside them,
which git runs again once `core.hooksPath` is gone; the common directory's `config`,
`config.worktree` and `info/`; its `refs/replace/` and `objects/info/`, whose replacements and
alternates would put other content in place of what every checkout reads; its own `commondir` -
made, where a main checkout's `.git` holds none, naming that directory itself (`.`), which git takes
as no pointer, and in a repository that keeps its refs in a reftable, where any commondir file in a
git directory the work writes breaks every commit git makes on a branch, never made and held absent
instead - macOS's sandbox and MXC's container denying its creation with nothing at the path, and
bubblewrap, whose every rule is a mount that holds no path that is not there, leaving the ground
with no isolation - and its `worktrees/`; each linked worktree's `config.worktree`, `commondir` and
`gitdir`; every linked worktree's `.git` file, the agent's own and every other git lists; and every
git directory's `modules/` whole - the common one's and each linked worktree's - which holds the
submodules' own git directories, so inside, a git in a submodule reads there and writes nothing. Each place git answers or lists
for them is read as git spells it, never trimmed, made whole as every program joining a name to it
reads it (`PlatformPaths.MadeWhole`); one no reader can tell - no whole path, or one Windows reads as
another wherever it is read whole, as `core.hooksPath` naming a directory whose last name ends in a
space, to which git joins each hook's name while every reader handed it whole reads it without the
space - keeps the launch from any isolation, naming what git answered and the setting that moves it
(`GitAnswer.All`, which asks for each and reads its line: `GIT_DIR` or the gitdir a `.git` file names, `GIT_COMMON_DIR` or the
commondir, `core.hooksPath`, `GIT_WORK_TREE` or `core.worktree`; `git worktree move` for a worktree).
git's list of worktrees carries each as git printed it (`GitWorktree.Spelled`), its place made whole by
that one reading, and hands one it cannot place out apart (`UnplacedWorktree`, which holds no path),
never trimmed into another; every other reader of the list says it or refuses it, naming it and the
remedy that fits - `git worktree move` to a directory every reader can tell - in one sentence: listing
the worktrees and looking below the worktrees root refuse, for it may be among those they
look for (`GitWorktreeList.EachPlaced`); finding one worktree by its path refuses only where that one is it, so another's
fault keeps no copy and no deletion of a worktree gone already (git's record of it read from git's records); taking away the copies in a directory - one outside it as spelt and as
Windows reads it whole no copy there - and the trees a compiler
is named by say it and still see every other (`GitWorktreeList.Said`). Every other place git answers the tool - the top of a
work tree, a git directory or a common directory, where git keeps a file (`info/exclude` among them), the excludes file
`core.excludesFile` names, the large-file store the main checkout's `lfs.storage` names for an agent's repository and
each configuration file `git config --show-origin` names - is read the same way and refused
where it is none, a setting's value told to be set to one in a directory every reader can tell; an alternate object
directory git prints that no reader can tell is never the one the tool asks about.
Written by nobody too are every configuration file git
says it reads there (`git config --show-origin`), every file one includes whether its condition holds
now or not - an `onbranch:` a later checkout makes true among them - each tree's `.harness-config`,
the tool's state and the launch's own directory. Each place not there inside a
written place and under no guarded one is made, empty, before the work starts, so no command makes
it and has it read or run outside later - but a state file, which the tool reads as meaning
something, is never made, and the agent policy alone guards it, refusing an agent's write of it. No directory above a guarded place whose own directory is written, and
no writable root itself, is renamed or removed - a place moved away would take its rule with it and
leave its name free to be made again, and a root put back as a link would lead the next launch's
rules elsewhere. A launch or an execution has no isolation - which a launch says as it starts and the
mode below turns into an execution's refusal or notice - where its places cannot be held: git cannot say where a tree keeps its files (git 2.31 or newer
answers) or list its repository's replacements, a main checkout's `.git` holds a `commondir`
leading anywhere but to itself - to another repository's own files, read as git reads it and made whole by the
one reading, so on Windows one naming that directory with a space at its end leads elsewhere - or holds one at all, or none
and the mechanism holds no path that is not there, in a repository that keeps its refs in a
reftable, where any commondir file in a git directory the work writes breaks every commit git
makes on a branch, a file git's configuration
includes is not there inside a place the agent writes, where a command could make it (an empty file
includes nothing), a link stands where the agent writes on the way to a guarded place, or, under
bubblewrap, a guarded place stands on a file system that finds a name in any case - a Windows drive
under `/mnt` - where a mount holds one spelling alone. A place a link leads
there - `~/.aws` or `~/.azure`, which Docker Desktop makes links to the Windows user's - is held under
`required` all the same in WSL: the agents' work reads that drive without it, under no name of it, and
the leg or the launch says so as it starts; everything else there that this user may read is read as
before, and nothing there is written, so a tree, a place the work writes or a `claude-code` launch's
own directory on that drive is still refused, as is a mount of it inside what the work writes that
opens the place; a mount that opens nothing hidden stays as it is, and one the Windows machine does
not tell - a share, a letter it says nothing of - is said, what stands there at the end of a
hidden place's path that is there hidden all the same, and named, as it may be a folder of your own. Under `preferred` such a home's work runs with no isolation, as it
says. Once a launch or one of the tool's executions
has run under a mechanism, however it ended, the tool looks at what no rule could hold before
anything of its own goes on over the trees: the state of an operation under way - `rebase-merge/`,
`rebase-apply/`, `sequencer/` - made or changed in a tree's own git directory it wrote, which git's
next continue outside, the user's or an editor's, goes on with as it lies, running each `exec` line
its todo holds; or a replacement made or moved in a repository whose refs it wrote, as git lists them
whatever keeps them - loose, `packed-refs` or a reftable - which every git started outside would read
in an object's place. Either fails the step, the leg, the commit or the push, naming it and the
remedy - remove the state, never continue or abort it, for an abort puts the branch where the state
says - as does a git that cannot list the replacements, which is waited for to its end however
many refs it lists, told every five minutes while it is waited for
(`IsolationDecision.AfterwardAsync`). Every git of this tool's own runs with no file-system monitor
(`core.fsmonitor=false`), no bare repository it was not named (`safe.bareRepository=explicit`), so a
directory with no `.git` whose files make one is no repository to it, no object replaced (`GIT_NO_REPLACE_OBJECTS=1`)
and, in a tree an isolated
agent or execution works over - a worktree or the main checkout - with the git directories git
named before it ran (`GIT_DIR`, `GIT_COMMON_DIR`), whatever the tree's own files say later
(`GitOwnSettings`). On Windows, where no open of the tool's waits on what is no regular file, a git of the
tool's meets such a tree as it stands - no verb classed or refused by what it opens, but a git that runs hooks, judged
as below, and below the tree's root given the repository it was judged to be in, never left to find one itself - but
where it would read what the work wrote or write through what it made: in a repository of its own, whose
configuration is the work's, it runs over a mirror of its git directories, made and classed as below, the tree itself
its work tree but for a command that writes the tree, which runs over the mirror's work tree too, what it wrote carried
back through held directories; in a tree whose git directories the isolation seals and whose work tree the work
writes - a person's linked worktree, a submodule's in it - a command that writes the tree or
what its command line names, or reads a file of the tree its command line names, runs over its mirror the same way,
the person's configuration kept whole, one of a verb the tool has not classed refused, and a question reads the tree
itself with the sealed git directories as they stand; at a `.git` the tool neither made nor pinned it is refused; and an init runs in the mirror,
made anew for it, and is carried into the tree, refused where a repository stands where it would make one. On Linux
and macOS no git of the tool's opens a name of such a tree or of its
git directories, which the work could have written: each runs over a mirror made in the tree's git
directory, which the isolation seals - the tree's files and its git directories' as hard links of
their regular files, each linked first beside the mirror and told regular there before it is renamed
in, the tree's links as links that lead no further
than the mirror, no pipe, socket or device and no link in a git directory - synced before every git,
so a pipe the work put where git reads, at a `HEAD`, a ref, the packed refs or the index among them,
holds nothing; a file git may write in place there - a reflog, `FETCH_HEAD`, `ORIG_HEAD`, every one
but the objects, the large-file store's and those git writes only through its lock and a rename - is
held as a copy, never the git directory's own, made again only once either side moved, and what git
writes in it is carried back by git's lock protocol as every other write is, weighed against how the
file stood and what it held when copied, no reflog carried where its own ref was not. A question - a status, a listing, a diff, a log - is asked with a copy of the tree's
index; a reading of the git directory alone - `rev-parse`, `for-each-ref`, `cat-file -p`, `ls-files
-s` and the like - over the mirror of the git directories alone; in a submodule's or a linked
worktree's directory over that one's own mirror. A git directory is sealed only where every launch
that runs seals it, of every process of the tool's on the machine: each records, before its work
starts, the git directories it seals and the places its work writes - every place, for work run
without the isolation, beside which no git directory counts as sealed, and which by itself refuses
no git of the tool's a place to start in, but Claude Code's own directories alone for a launch given
no tool of its own but the web's, until it says it runs a hook
(Claude Code says none of a session's end, a compaction or a notification) - in one file of the account's isolation directory (`git-directories.json`),
changed and read under the machine's lock, a record read no more once its process has ended; one
no running launch seals, or a file that cannot be read, is the work's, and a launch whose record
cannot be kept starts no work. The records and the places' locks are the account's: they are kept in
`dssharness-isolation` in the cache directory each system keeps below the account's home as the
system keeps it - the passwd entry's on Linux and macOS, the profile folder on Windows - which no
variable moves, `DSSHARNESS_USER_STATE`, `XDG_CACHE_HOME`, `LOCALAPPDATA` and `HOME` among them, so a
service and the user's shell given different state hold one lock for a place and read each other's
records. On Linux and macOS the file that goes with each machine-wide lock of the tool is kept with the places'
locks: .NET keeps a named mutex of the user's own where `XDG_RUNTIME_DIR` (`TMPDIR` on macOS) says, so a command over ssh and one
of the desktop's session would each hold a mutex of its own, and the file is one for both. It goes as the lock is let go. Where it cannot be held - no home, one that
cannot be written, a file system that keeps no locks, the isolation, which hides it - the mutex alone is the lock, and the command says so once. Two accounts hold two: a place two accounts work in at once - one repository each may write,
the tool of each run over it - is guarded by no one lock of the tool's, so a mirror's place is held
apart only among one account's processes; what guards the repository itself lives with it, so every
account meets it - git's own lock files in the git directory, which the way back from a mirror takes
as a git does, and the run lock in the main checkout's `.harness-config/lock.json`.
`DSSHARNESS_USER_STATE` still moves everything else the tool keeps for its user - the settings
file, the heavy legs' records, the set-ups' holds and the isolation's caches and temporary directories.
A process whose account the system keeps no home for - none, or one that is not there, or one the
runtime cannot ask the system for - launches no isolated work, and the tool makes no home, nor anything
above one. Each records the trees it pins too, so a git of every other process
of the tool's - one that launches nothing, the user's own in another terminal among them - meets a
tree a running launch works over as the launching process's gits do, over its mirror, never as it
stands. No git of the tool's starts in, or names, a place a running isolated launch's work writes
that no pinned tree covers - a repository there is the work's own, as a script it wrote is, its
configuration and hooks run only by its own commands inside the isolation - and one that would is
refused, said, before every other rule. A running launch whose work is not isolated refuses none:
under `preferred` its commands have the user's whole rights, and under `required` nothing its agent
writes is run, and no tool of an agent's writes a `.git`. Where the isolation seals the git directory, its
configuration is the user's own, kept whole - the very file, or, where it includes another or
includes one on a condition on the git directory (`gitdir:`, `gitdir/i:`), one the tool makes with
each such condition weighed as git weighs it against the git directory itself, an include it lets in
kept with no condition and one it keeps out left out, and each include naming the tool's copy of its
file, made the same way, at every depth git follows - one deeper than git follows (ten) left naming
the file, so git over the mirror refuses the configuration as git does, and one met through a
configuration the tool made refusing it, as git counts the depth where it stands; one of a file in a
place the work writes, or where whether it does cannot be told, left out and said, as it may be the
work's; one the tool cannot read as git does -
none git reads, or no UTF-8 and naming a file to include - left out and said, never handed to git as
it stands, as what it includes the tool could not weigh, though one no UTF-8 that names no file to
include is kept as it stands; a `~` in a condition the home's real path, as git weighs it, nothing
weighed and said where the tool cannot tell that - and its alternates kept
where what they name is a pinned repository's objects or a place the work cannot write, judged along
the whole chain git follows - each store's own alternates read in turn, every store once, as deep as
it goes, a line git quoted read back as git reads it, each made whole by the one reading of a directory,
never trimmed, and one it makes none of, as a last name ending in a space on Windows or a line rooted
on no drive there, which git reads on whatever drive the reader is on, or on a drive from no root of it (`C:x\objects`),
which git reads from that drive's current directory of the reader, left out and said - a pinned repository's objects a running
launch's work may write, or whose chain reaches such, named through a mirror of them the tool keeps
beside the tree's, held from the nearest place to them the work cannot replace so a link the work put
on the way is refused, said, each file linked by its handle and a pipe left out and said, never the real
directory - wherever git meets the tree over its mirror. On Windows, where git reads a sealed
configuration as it stands, every file each configuration git reads for the tree names to include -
the tree's own, each submodule's at any depth, each linked worktree's - is sealed from the work by
the launch, whether its condition holds or not, read by the tool itself as git reads it, and one
among them the tool cannot so read keeps the launch from any isolation, named. Whether the work writes a place is one answer, every running launch's
of every process's, a place reached through a link weighed as where it leads, and spelt in any
letter case or Unicode form on every system, as a directory may find names so where its system does not, and by
both names macOS gives what is on its data volume, at every depth, a place at or above that volume's name included. In a
repository whose git directory the work writes - an orchestrator's agent's, a main checkout a
side-task works over, one the work made below the tree - the mirror's git directory holds a
configuration made by the tool of the keys that run nothing and name no place - never one that
guards the tool's git, `core.protectNTFS` or `core.protectHFS`, which come from the person's own
configuration alone - and of its remotes as data, each address one git reaches by a transport it counts safe (http, https, ssh, git), an
include of a configuration the isolation seals - the person's own - carried whole as one is kept
whole, its conditions on the remotes weighed against every address the repository's configuration
sets, a conditional include and each filter's or driver's key said - every git of the tool's there, a
fetch, a push and a reading of the configuration among them, its answers naming the tree and its
git directories - so nothing the work configured there is read as it stands or run, a program only
the user's own; in a submodule's of such a repository over a mirror of its own, made the same way,
and in a linked worktree's of it not at all; a
write of a configuration the tool made is refused; and where a `.git` the tool neither made nor
pinned stands between, not at all. A command of the tool's that writes such a tree or its git
directory - a commit, a fetch, a branch - runs over the mirror too, and what it wrote is carried
back through held directories - journaled before the first write, so a crash's half is finished at
the next start - the work tree's an entry at a time, the git directory's by git's own lock
protocol (each file through its `.lock`, so a git of the work's and the tool's way back exclude
each other; an object linked in once), an entry the work changed meanwhile, a lock held, or what
the mirror leaves out, left as it is and said; nothing it stages is an entry left out. A file or a
repository at a path a git's command line names - a tag's message, the packs a `pack-objects`
writes - is met in the mirror's tree, synced first and carried back, and one that leads out of the
tree - a file's name from where git reads it, as git's own source does (where it is asked, or the
tree's top for `notes`, `pack-objects`, `maintenance`, `repack` and `gc`, either for `rev-parse`'s, and
`fast-import`'s marks from `info/fast-import` of its git directory with `--relative-marks`), a
repository's path from the tree's top, where git reads one, weighed again where git works once the
sync is done - or names whole a place the work writes, or one whose way passes through such a place,
or leads to a FIFO, a device or a socket, told without opening it, is refused; a repository of the
tree git would open over the mirror as the work's own files - a bare one, or a file it takes for a
`.git` file - is refused too; where git meets the tree itself, on Windows a
tree not mirrored, each is weighed so as it stands, wherever it is read from. Which words name a
repository is git's own grammar: a refspec, a pattern, a `remote` subcommand's word and the remote's
name `get-url` or `set-url` reads name none. Which repositories a command reaches is git's own
answer, asked of git where the command runs: its configuration listed whole - every level, each
include it follows, the command line's own settings - and its remotes, each address as git reaches
it, its `insteadOf` and `pushInsteadOf` rewrites made. A word reaches the addresses of the remote or
the group git has by it - any configured name, `team/up` too, or a legacy file's - and the path it
spells only where git has none, an empty one among them; no word, the remote git defaults to - the
branch's, else the one remote it has where it has one alone, else `origin`, each a git may pick
weighed; `--all`, every
remote its skip settings leave, and `--multiple`, `--all` and their `--no-` forms read as git reads
them, the last winning - three questions of git at most, however many remotes, asked again
where the command is weighed last, under the hold git runs in, as a sync may carry a configuration
the work changed since. A path it reaches is
placed as git places it: a `file://` URL's `%`-escapes decoded and its host passed over - on Windows
a share on a host, which the tool cannot place - a leading `~` read as git's home, and each place
git's opening of a repository tries (`<p>/.git`, `<p>`, `<p>.git/.git`, `<p>.git`), where a `.git`
file at one leads among them; on Windows a path by a device's prefix, by either separator, as the
place on the drive or the share it names. One it reaches in a place the work writes, or at one the tool cannot
place - a user's home by name among them - is refused, said, as is a command whose repositories git
cannot say - an include it cannot read - so a `fetch origin`, a `remote get-url origin` or an `ls-remote origin` meets the git
directories alone where origin's address is not the tree's, however often it is asked. Each tree's
mirror is held by one lock, within a process as across processes, the same whatever pin leads there -
a repository of its own met below a launch's tree held under that tree's place's lock and its own
beside it: alone by a command that writes it, from its sync to its sync back, and by a git that reads
it beside the others that read, from its sync to its end - met again where another wrote the mirror
in between otherwise than by a sync, then held alone through its git, so twice at most - so nothing
syncs into what a git reads and no process clears a mirror under another's git; a wait for another's
hold is said. A command of
worktrees that writes their records runs where it is asked with the sealed git directories, and is
refused where the work writes them. An init runs in the mirror, never in the tree, which the work
could write, with no git directory given, and the repository it makes is carried into the tree as a
writer's work is, its git directory's files by git's own lock protocol; it is refused, naming the
place, where the repository would be made anywhere but below the tree's root - the root itself, a
place outside the tree, a git directory made elsewhere - from a template of files, or where a link
stands on the way to it from the tree's root, walked by handles held from the root as the system has
it, never by its names, which git would follow into a git directory or out of the tree.
A question there answers no entry the mirror leaves out as gone - git
leaves each unexamined, as the tree's index holds it - and says what is left out, by name. A git of the tool's whose verb it has not classed by what it opens is
refused over such a tree, said, and no hook runs over a mirror: the one git of the tool's that runs the repository's
hooks, a run's commit and push, runs over the tree itself, inside the isolation, and only as a commit or a push in the
root of a tree a launch pinned, on every system - refused, said, anywhere else it meets one. Nor does a git of the tool's name where it works by its own
options (`--git-dir`, `--work-tree`, `-C`), which outrank the mirror: one that starts in such a tree, or names it or one of
its git directories, is refused, said, but where it names a submodule's repository the isolation seals alone - inside the
modules directory of a git directory the launch pinned - which the deletion of a worktree asks for work found nowhere else;
a blob is unpacked through a repository of the question's own, whose objects are the repository's, read over the mirror of its git directories. None of them runs a submodule's own configuration - a repository an agent
made in its tree and put in the index is one, its clean filters among it: none recurses into a
submodule (`submodule.recurse=false` but for a commit's and a push's, which run inside), and every
status and diff tells a submodule by the commit its entry records against its HEAD
(`--ignore-submodules=dirty`, given on the command line, which no `.gitmodules` outranks), never
asking its own git about its work tree. So a submodule's own uncommitted edits are no change to a
status of the tool's: deleting a worktree asks each checked-out submodule whose repository is among
its superproject's modules for its own, and names one whose repository is anywhere else - a `.git`
of its own in the work tree - and each below that, as a change never looked into, which stops the
deletion as any uncommitted change does. One whose repository is of another work tree, as that of a
copy of a submodule's directory is, is named the same way; where git cannot say which work tree it
tells of there, the deletion is refused in git's own words. No git is run in one never looked into, nor
handed a file of it - what submodules it holds is read from a copy of its index the tool read, never
waiting on what is no regular file - as whatever writes the tree can put a pipe in the place of any
file of it, which git waits on for ever. Where a git is asked of a repository whose
configuration is not known to be the person's, as a submodule's commits are counted, it fetches
nothing that repository lacks: it may name any program to do so, by `uploadpack`, `ext::` or an alias
of its own. Otherwise a git of the tool's reads the repository's configuration as git does, its
filters among it, which is why every configuration file is written by nobody. The user's
own git, an editor and a prompt read the repository as it stands: the refs and objects the work
wrote, an operation's state it left until a person removes it, and a repository it made inside its
tree, whose own configuration - an fsmonitor, a filter - git started in that directory reads and
runs, as it does any repository's.

Under bubblewrap the child has a user namespace of its own that allows no further one
(`--disable-userns`) - a `claude-code` launch's own among them, for nothing is started
inside it - and a process namespace with its own `/proc`, so no command reaches another
process's environment; each place is a mount, each directory above one a mount point no command
moves; WSL's interoperation sockets and shared directory (`/run/WSL`, `/mnt/wsl`, and `WSL_INTEROP`
taken from its environment), screen's sessions, the user's runtime directory whole - their service
manager, message bus and agents' sockets - and the container engines' sockets are hidden, an empty
directory of the child's own standing for the runtime directory, where a .NET program keeps its named mutexes; where the
kernel has Landlock's scope (Linux 6.12 or newer) the contained step enters it first, so no abstract
Unix socket outside is reached and no process outside signalled, and where it has not, the record
says so, and every launch, in its stream, and every leg, on its line, says as it starts what is left
reached.
macOS's sandbox denies every operation it does not allow - never allowing all but a list,
which would leave LaunchServices free to start a program outside it - and allows what a build, a test
and a shell do as the user: its own processes, the system's settings by the names a build asks -
never another process's arguments or environment - a terminal, the network, the services that
resolve names and trust certificates, every file read and no Unix socket but the name resolver's and
those under the child's own temporary directory, each place ruled at its real spelling (`/var` is
`/private/var` there); it is no mechanism where this tool already runs inside a sandbox, for macOS
starts none inside another. Nor does Windows make a container inside one, nor bubblewrap another inside
this tool's own, and each is said as that. Started inside another program's isolation that closes the account's folder
to it, this tool runs no git where a record it keeps there is denied, and says so (exit 16): run it
outside that isolation. MXC's container grants nothing it is not told to: every fixed drive is
read, each writable root written, each place written by nobody read, each hidden place denied
outright. It meets a place by its path alone and refuses no rename alone, so each directory above a
guarded place whose own holder is written is read alone, every file and directory it holds written
again as the profile has it, a link in it read alone - nothing is made or removed directly inside it, so git makes no lock file in a
`.git`, or a linked worktree's directory under it, that holds a sealed place: `git add`, `commit`,
`fetch` and `push` fail there - in a worktree, over a side-task's main tree - which each record says as
the anchors' cost; a run's own `commit` and `push` never go in. The child has the environment the
step was given and the container's own user interface - no clipboard, no input sent to another
window - which a program that loads Windows' user interface library needs to start at all. On each,
the network is the user's, the loopback both ways.

On every system a `claude-code` launch's own process runs apart from the agents' work, reading
its login and the key it is handed there: it is given no shell and
no file tool of its own - `--tools` names none (`--tools ""`), a side-task's own `WebFetch` and
`WebSearch` alone - and the engine's tool server serves the tool runtime's in their place, as on
the API clients - no tool of which runs a command line - so nothing the agent asks reaches Claude Code's
directories, its login or its environment. Claude Code's own process runs inside one profile on
each mechanism that takes it - a layer of bubblewrap's on Linux and macOS's sandbox, but not MXC's
container on Windows, outside which it runs - which holds its process alone: the machine read-only, every credential slot hidden, git's
code-running files and the tool's state sealed as for the agents' work, and written but its writable
roots, its own temporary directory - in the run's temp under `.orchestrators/<run>/temp/`, one
directory a launch, held for the run's life and taken away with the run's directory, where the launch
is a step's of a run, in the launch's own records for a side-task's, and in its call's own directory,
taken away with the run's, for a reporter's or an analyst's - named to it by `TMPDIR` and `CLAUDE_CODE_TMPDIR`,
so its temp is put away with its records - the declared caches, Claude Code's own
directories and `~/.claude.json`; nothing of the agents' work runs inside, so nothing there plants
what Claude Code runs later. Where Claude Code never ran, its directory and `.claude.json` (holding
`{}`) are made first, for inside it can make neither. A launch's records name a mechanism only where
Claude Code's process ran inside it. Isolated or not, Claude Code opens no file of the agent's in its
own process: the tool runtime's file tools (`view_file`, `find_files`,
`search_files`, `read_result`, `git_history`, `harness_read`, `create_file`, `replace_in_file`, `insert_in_file`,
`create_directory`, `delete_file`, `delete_directory`, `move_path`) read each file through the
file the engine opened, decided again by where the system names it - `git_history` by the
engine's own git, which reads a link in a work tree as the link it is - and write, make, move or
delete each relative to its directory held from the writable root it was decided in with no link
on the way, so a link put on a path between the decision and the act - by work left running in the
background, another agent's among it - reaches nothing. Claude Code's own sandbox is turned off in its
settings, for none nests in this tool's. Where there is no isolation at all - on a machine with none, under either mode -
the tool runtime serves the launch all the same, its decisions alone between the agent and the machine.
The mechanism is proved once per
process, before the first `claude-code` launch or the first of the agents' work the tool runs, on the tree's own file system under its runs directory: a canary in a hidden place
unread, by its name and by another case of it, a place written by nobody unwritten by either, a place
outside every open one unwritten, an open place written - on Windows after MXC's library says this
Windows has the container (Windows 11 24H2 build 26100.9278 or later, or 26H2 build 26300.9550 or
later; Windows Server has none).
The container is judged by what the work at hand starts, never by what other work would: node, git and a
program of Git Bash's are asked to answer inside it, once per process, only for work that starts one, and work
that starts none runs there. A leg starts the programs its configuration names, a commit or a push
a shell only for a hook of its own that is there or configured. Claude Code's own process is not held there: it answers in the container, but may keep the person's sign-in in Windows' Credential Manager, which no program inside reaches, and a renewal it could not keep may sign them out. So on Windows it runs outside, given this tool's tools alone - a side-task's its own two web tools beside them - its hooks off, but an administrator's, and ended where its first message names any other; what those tools build, test and run is held inside. Where work of the agents' ran without the isolation under `preferred`, a leg after it runs so too while that command runs, if the main checkout has linked worktrees, whose records it may have written; `required` refuses it.
No program of Git Bash's runs there: Windows loads each program in the container at a new address,
where the library they start by does not start, so the container is given no read of it, nor of
MSYS2's or Cygwin's, and each ends `0xC0000135`: what needs one is refused alone, naming what starts it, and a build that starts one by itself fails saying so; from WSL 2, bubblewrap isolates. No program in the
container opens a named pipe that is kept to its user, so a leg that builds with MSVC and keeps a program
database, or runs `dotnet test` on Microsoft.Testing.Platform, is refused before it starts, with what would
let it run; nor does Flutter's start script end there, which waits for a lock in its own folder.
In a session with no desktop - over ssh, or of a
service - Windows ends each program that loads its user interface library so inside the container, node and git
among them, so it has none there: the reason names the session, and one signed in at the machine's desktop mends it.
Where this Windows has the container, each start inside it - each of the probe's among them,
whatever the probe then finds - writes MXC's Required diagnostic events to Windows event tracing,
for Microsoft's telemetry: `ExecutionStart` and `ExecutionEnd`, `ProcessExited` for the exit MXC
sees, and `Error` where MXC itself fails at it. No setting turns them off, neither MXC's nor
Windows' nor this tool's: this tool asks MXC for no telemetry, which MXC heeds for its optional
events alone, and `agentPolicy.isolation` starts the container where there is one in either mode. By
MXC's own documents they hold the kind of container and its backend, whether what it denies is
recorded, the exit code, the outcome, how long it took, an error's category, the process's id, an
opaque identity of the container - this tool gives it no name - random session ids, MXC's version
and release channel and whether it is a debug build, and never a command line, an environment value,
a whole path, what the program wrote or an error's free text. None is written where no container is
started: on Linux, macOS and WSL 2, on a Windows that has none, and by a command that neither runs
the agents' work, the toolchain the codebase graph asks of it among that, nor starts `claude-code`. MXC says it at
https://github.com/microsoft/mxc/blob/v1.3.0/docs/telemetry.md, and Microsoft's privacy statement is
at https://privacy.microsoft.com/privacystatement.
`agentPolicy.isolation` says what
happens where this machine has none: `required`, where nothing is said, builds, tests and runs
nothing the agents wrote and runs no hook of the repository's over it - a run's machine step's legs
on this machine, its commit and its push, and a leg tool call, each refused, a step ending failed
(14) - each saying why and the remedy (on Ubuntu,
where `kernel.apparmor_restrict_unprivileged_userns` is 1, the `bwrap-userns-restrict` AppArmor
profile; on Windows the builds MXC needs, or WSL 2), and starts nothing of the toolchain of a tree of
theirs for the codebase graph, which then binds none of its code and says so; `preferred`
runs each with no isolation of the operating system's, said each time. Under either, every agent
starts: a `claude-code` launch on a machine with none runs Claude Code's process with none, said as
it starts - under `required`, that nothing it writes is built, tested or run here - and in its
records; a launch on an API client starts no process of the agent's - it reaches the model from the
tool's own - so it needs none, and none is probed: it starts on any machine. Where a launch's models
are on both, each attempt is what it starts: one on `claude-code` says the isolation as it starts and
runs inside it, one an API client serves says none and runs under none. Each launch's records say
what a process of the agent's ran under - `isolation` in `result.json` and in each turn of a
side-task's `turns.jsonl`: the mode, with the mechanism and its version - macOS's own for its sandbox,
MXC's library's for its container - what it leaves reached (`leaves`) and what its anchors cost
(`anchorCost`), or why there was none, and what of the Windows machine's files it hides could be read all
the same (`readable`) - and, where no attempt started one, that none was needed.
Where it ends: the
machine stays readable as the user reads it but the hidden places - a credential kept anywhere else
among it - and the system's own credential stores are services, not places: on macOS the login
keychain is reached through the system's security service, which the sandbox lets through for the
trust of certificates; on Windows MXC's container shows the Credential Manager empty; on Linux the
keyring sits behind the user's message bus, hidden with the runtime directory. The network is
theirs, and what no rule at a path reaches - a hard link made before the launch, another path bound
to the same files - is reached; inside, no hard link can be made from the machine's files into a
written place: under bubblewrap each place is a mount of its own and a link fails across them,
macOS's sandbox denies every operation it does not allow and no rule of the profile's allows one, and
MXC's container grants the machine read alone, which a hard link needs written - each held by a canary
in its real suite, whose failure would name the link allowed. git's refs and object store, and Git
LFS's, are written as git needs them in each ground's own repository - the main checkout's over a
side-task, a leg in place and a run's commit and push hooks, an agent's repository its own, a linked
worktree's none, its common directory read-only to the work: so the work run over the main checkout
can move any branch, tag, stash or remote-tracking
ref, which a person's checkout outside then takes, and, as git's checkout reads an object as it lies
without hashing it again, put other content under a name the store already holds, which a checkout
outside then writes. One rule holds for every tree a leg runs in but a plain worktree - the main checkout, for the baseline,
the first build and the gate, an agent's, and the copies the engine makes: the leg writes the git
directory of the repository it is in, so a test that commits there and a tool that keeps a cache there,
as GitVersion does, run alike in each, and in each git's configuration and hooks are written by nobody:
`git config`, `git lfs install --local` and what installs hooks, as husky does by setting
`core.hooksPath`, are refused there. On Windows, where nothing is made directly inside a git directory
that holds a sealed place, such a test fails alike in each, and such a cache is kept where its own
directory stands already. A copy's git directory is put back as its making laid it before each use, a
cache there among it. Run each once outside, before the run; where a build runs it again
and takes its failure for its own, switch it off in the leg's `env`, as `HUSKY=0` does. Claude Code runs no command of its own, and no tool of the runtime's runs a command line:
`run_program` runs one program, and the leg tools run what `config.json` declares, started by the engine outside Claude Code's own. This tool's verbs that
read a credential slot or write its state or install are no agent's, a side-task's as well as a
step's - `harness_read` serves none of them, and a person runs them (`HarnessReadVerbs.SlotOrStateVerbs`,
listed by `help agent-clients`): `init`, `create-worktree`,
`delete-worktree`, `create-orchestrator`, `delete-orchestrator`, `list-agent-providers`,
`run-orchestrator`, `resume-orchestrator`, `answer-orchestrator`, `amend-orchestrator-request`, `note-agent`,
`pause-orchestrator`, `stop-orchestrator`, `ask-orchestrator-status`, `ask-orchestrator`,
`analyze-orchestrator-report`, `create-agent`, `seed-agent`, `refresh-agent`, `rebase-agent`, `fold-agent`, `delete-agent`, `legs`,
`install-missing-tools`, `prebuild`, `update-tool`, `sync`, `build`, `test`, `run`, `check-mutations`,
`prove-affected-tests`, `stop-run`, `clean`, `host-exec`, `up`, `down` and `workflow-cache`, and the steps nobody types
(`host-agent`, `sync-serve`, `host-hold`, `host-keeper`, `contain-exec`, `isolate-exec`, `graph-read`); it serves those that read
local state alone (`HarnessReadVerbs.Served`), and leaves out the rest, each with why
(`HarnessReadVerbs.LeftOut`). `validate-workflow`, which it serves, and `export-workflow`, which it
leaves out, fetch nothing under an agent: where a person's run of either would fetch
a remote workflow into the workflow cache, an agent's - told as `run-side-task` tells it, by
`DSSHARNESS_UNDER_AGENT`, which its every child carries, or a process of this tool's above it in the
process tree, one whose tree cannot be read taken as no person's - reads the cache alone and writes
nothing to it, and one the cache does not hold is refused saying what made the command an agent's
and that a person fills the cache from a shell of their own, which no process of this tool's started
and which carries no `DSSHARNESS_UNDER_AGENT`, with `dssharness validate-workflow` or
`dssharness export-workflow --from`.

What the agents wrote runs inside the same isolation when this tool runs it. The work of each leg of a
run's `build`, `test`, `run` and `check-mutations` step that this machine runs - every phase it starts:
configure, build and test commands, a runner's steps, a sweep's arms - is held inside it, its own
profile from the leg's ground (`ExecutionGrounds.OfLeg`), built as a launch's is: the machine
read-only; every credential slot of the main checkout, every Claude Code directory and every place the
user keeps credentials in hidden;
the tree the leg works in - the step's tree or its copy under `.legs` - a sweep's workers under
`.m`, the build directory of the leg's run of each runner action it runs, its own and a run
check's (`{actionBuild}`, each step's `{stepBuild}` in it; `LegWorkload.WritesIn`), a temporary
directory of its own and the declared tool caches written, and inside them git's code-running files,
the configuration directory - but those build directories, under it - and the tool's state written by
nobody. The
run's records are no place the work writes: every log, the ledger, the run's claim and its stop are
the tool's own, written from what each phase prints. What the tool itself reads out of, or writes
into, a place such work writes - a runner's step's own directory and its kept outputs, a test's evidence kept on failure, a sweep's
sites mutated and put back in its workers, a sync's every read, write, removal and listing in a copy -
goes through no link below that place's root
(`UnfollowedFiles`): each acts relative to a directory held open from that root, every entry on the
way opened as itself and never looked up by its path again, so a link on the way - or one the work
swaps in while the tool acts - is refused, naming it, and a link at the entry's own place is replaced
or removed as itself; a link the work put there never has the tool, outside, write over a file of
the user's or carry what a hidden place holds to where the agents read. A pull (`sync --pull`) alone
follows a link along the path it names, as it is spelt - a build directory pointed at another volume
is ordinary - but never into a place the isolation hides from every command, decided by where what
it opened stands as the system names it; a link below a directory it names is passed over and named.
A host hides its own isolation's places from the pull, asked once for it (`ISyncTransport.HiddenAsync`,
served as `sync-serve hidden`) and carried by each of its reads; a host that reaches this machine's
files - a WSL distribution, through its mounts of the drives, decided by the host's kind alone
(`HostKinds.ReachesThisMachinesFiles`) - hides this machine's too, where it reaches them: the host
answers what its `/proc/self/mountinfo` lists (`ISyncTransport.MountsAsync`, served as `sync-serve
mounts`), and this machine judges which of its places each mount really opens, and each place it
hides alike, by one owner (`WindowsMountReach.Opened`, asking Windows through `IWindowsPlaces`): a drive
letter as what `subst` or a mapping puts it over, with every folder below the share the mapping names,
a share this machine serves as the folder its share table gives it, a device's prefix as the drive or
share it names, a drive mounted whole as its root (`C:\`), never its letter alone, which Windows reads
as the directory current on it, then every link, junction, mount point and short name on its way as
the system names the place opened (`IFileSystem.FinalPathAt`), only what the system says is not there
passed over (an entry it will not open is no missing one: where it leads cannot be told; a place that is
no whole path is never opened, for it would be read against whatever directory is current). Each hidden place is held (`PlaceSpellings`, spelt once for the pull by the isolation that hides it,
`IAgentIsolation.HiddenAsync`, whose spellings the mounts are judged against and nothing spells again) by its long
names from each place its volume is mounted at and, for each of its names with a short 8.3 form of its
own, by the long names before it then that short one, hidden whole for a distribution, which cannot tell
a short name from another - k such names give k + 1 spellings, all a short name holds hidden and never more
through the long one; on Windows itself the two are one name, so a place is found by any mixture of them
and what stands beside it is read by either - a place on another machine's
share having its short names asked of that machine, over the network - and by both names of a
distribution's own files, `\\wsl$\<distribution>` and `\\wsl.localhost\<distribution>`. This machine
then hands the host each place below each mount that holds it and each mount inside one whole
(`C:\Users\<u>\.ssh` as `/mnt/c/Users/<u>/.ssh`, and as `/home/<u>/win/.ssh` below a bind mount of
`C:\Users\<u>` there), and a place in that distribution's own files as its own path
(`HostKinds.HandedTo`); a table that cannot be read, a mount of this machine's files whose place it
does not say - a `virtiofs` mount - one whose place cannot be told here - a server whose name cannot
be resolved to an address, a share whose folder this account may not read, a drive letter standing
for nothing, a place or an entry on its way that is no whole path, which is never opened, or that cannot be
opened or named - a hidden place whose place or short
names cannot be told, or a place WSL 1 mounts twice from its root refuses the pull, naming the mount
or the place and why. A share's folder is read from this machine's share table (`NetShareGetInfo` at
level 2), which Windows tells an account logged on to this machine, and any other only as a member of
its Administrators, Power Users, Print Operators or Server Operators group; WSL's own mounts are of
drive letters, which need no share table. A host over ssh, which reaches none of them, is handed none, and this machine's are not read for it -
but they are read for a pull that names any host reaching them, so a place among them no reader can tell
refuses the whole pull, every host's, before anything crosses, naming the hosts that reach them.
Where a place it would hide is one no reader can tell - a variable naming no whole path - the pull is
refused before any copy is written or read, for no read there could be kept from it: one of the
host's, or one of this machine's for a host that reaches this machine's files. A hidden place whose
opening or short names cannot be told is held by every spelling told and as given, and the isolation
refuses it, naming it and why, at its start - so every launch and execution - and for every pull. A runner's values and secrets reach its steps as values in their environment, read by this
tool, never as the slot's files, which they cannot read.
A set-up's commands are the configuration's and bring up what outlives the leg, which no isolation outlives,
so they run outside it: where the leg's work is held inside it under `required`, each runs from an empty
directory outside every tree (`outside/` under the isolation's own), so a program that looks for its project
where it runs or above it - a compose file, a package's scripts, a makefile, a repository - finds none of the
agents'. Each is a program and its words, handed to it as written with no shell between, and is read first by
the tables alone, never by a grammar: it fails the leg (`failed`, a refusal of the run, never a skip) before
any set-up comes up where its `workingDirectory`, its program or any of its words names a place in the tree
the leg works in, the run's or the main checkout, or a directory holding one - each word read from the directory
a wrapper's or a program's own words move it to (`env -C`, `sudo -D`, `git -C`, `make -C`, `tar -C`, `vitest --root`,
`jest --rootDir`, `dart pub -C`, `gradle -p`, and the directory of the file `mvn -f` or jest's `--config` names, or, given neither, of the
nearest `jest.config.*` or `package.json` jest finds above where it starts - a `rootDir` such a configuration sets, or a
file its `jest` key names, is not read, `--rootDir` on the command is; `daemonize` in `/`
where its `-c` names none) and from the home one gives it, a place it writes (`firejail --private=dir`), or the home of
the account that starts it (`run0 --empower`), and one that runs its command where none of its words names (`pkexec`
without `--keep-cwd`, `find -execdir`, `chroot`, `firejail --overlay`, `firejail --join=`, `nsenter -w` given no
directory), or where a variable of its environment runs npm's, pnpm's or uv's elsewhere as an option of its would
(`npm_config_workspaces`, `PNPM_CONFIG_DIR`, `UV_WORKING_DIR`, `UV_WORKING_DIRECTORY`) - one an environment no reading tells may hold, past a `sudo`, not refused for it -, or a settings file npm or pnpm reads of its project does or may
(`workspaces=true` in `.npmrc`, `global: true` in `pnpm-workspace.yaml`), refused, and one pnpm runs in each package of a workspace it finds above where it reads its words, none of
them asking it to (`pnpm install`, `ci`, `list` and their kind, and the install pnpm's check of the project's dependencies
may run first, given pnpm's words before its command, before its `run`, `restart`, `exec` or a script it runs by its name,
where its `verifyDepsBeforeRun` may install - a command whose words do not tell which is its command refused where one
that may be is such a command), which only a `pnpm-workspace.yaml` in the tree the
leg works in tells and none of the places a set-up's command reads its words in lies in, refused unless given
`--ignore-workspace`, pnpm's check's setting read in the environment the command's process starts with - this tool's own, the leg's and its own over it - and past a wrapper in the one that wrapper hands pnpm, as the heavy reading reads it, each refusal of the check's install saying why the check may install - its default, the value that sets it so and where it stands, or what cannot be told - and, each only where the line would be let run with it, to give pnpm `--ignore-workspace` before its command or to start it with `PNPM_CONFIG_VERIFY_DEPS_BEFORE_RUN` set to `true`, `false`, `warn` or `error` (both its spellings, where the other has it install; no variable past a `sudo` or an `npx`, whose environment no reading tells, nor beside a pnpmfile's hooks; none of pnpm's options for the install `corepack use pnpm` runs, which none reaches), and a wrapper of commands of its own (`corepack`) whose words do not tell which it runs refused; each move read too where a wrapper whose words the table does not read names its program,
which it may run, by its package's spec too, its version after it (`pnpm exec pnpm -r test`, `npx pnpm@9 install`), and
pnpm by every name its package installs it under (`pn`, and `pnpx` and `pnx`, its `dlx`) -
or a value its own `env` or the leg's environment gives it names a place in one - a variable naming the files a program loads code from
(`PYTHONPATH`, `LD_PRELOAD`, `BASH_ENV`) read as a word is, a directory holding a tree among them, and one of a
program's options (`NODE_OPTIONS`, `MAKEFLAGS`) word by word; each path a word or a value names read whole, as an option's
value after its `=` or `:`, and as each part of a `source:target` or a search path (but a word `scp`, `sftp`,
`rsync` or `git` reads as a place on another machine by its host - `[user@]host:path`, `host::module`, `scp://`,
`sftp://`, `rsync://`, git's `ssh://`, `git://` and `https://` - as none here, and one whose host is this machine - `localhost`, a loopback or the unspecified address,
or a name or an address its system is configured with, no resolver asked: its name, its name in its configured DNS
domain, an address of its interfaces - as the place its path names here, under the account's home where it is no whole path, a place a server
there serves (an rsync daemon's module, a repository git's daemon or a web server serves), another account's home, a variable or a pattern there cannot be told; one whose host cannot be told from
this machine, where a reading of its own that could name it could not be read, refused, saying which; and one whose
host only ssh's own configuration,
the hosts file or DNS points here read as another machine's, that configuration the user's own), a `..` read both where the
system takes it (after a link, from where the link leads on Linux and macOS) and by its text, as a program
that cleans its path takes it (a relative one from its place as spelt and from where that place leads), and a
home at a path's start both as spelt and as the one its environment gives (the leg's, the command's own `env`
over it, its variable found in any case as a configured environment names one on every system, or else this
machine's); where a path names a home the command's words give a value of their own (`HOME=/x`, `-u HOME`, the
name as this machine's system names it), or its environment one that is no whole path; where its PATH - its own
`env`'s, the leg's environment's or this tool's, the machine's program directories around
it, read by the walk of a PATH alone, never as a value - names a directory that is no whole path (an empty entry on Linux and macOS, the current directory there),
which the command reads where it starts and each program it starts where that one stands, so where it leads cannot
be told before it runs, or one in a tree, or its program - the file of its name this tool starts from that
PATH, the first there that would run (on Linux and macOS, one with an execute bit) - leads into one; where the program a
wrapper runs (`env`, `nice`, `timeout`, `sudo` among them), or a word of one whose words the table of programs does not
read, which it may run, is such a file on the PATH that wrapper hands it, or `env`'s `-P` names for it, or, on Windows, in the directory that wrapper starts in,
where Windows looks before the PATH, or is named by its name where that PATH cannot
be told - past `sudo`, which may hand its command one of its own, or past `env`'s `-i` or lone `-`, which hands none: name that
program by its whole path - or where a word may give such a wrapper's command a PATH of its own, `env`'s `-P` behind it among them; where the way to a place it names,
to a directory of that PATH or to its program found there cannot be told past a directory this tool cannot
hold or look in, a place it failed to open, a link it may not or could not read or whose target it cannot follow - on
Linux, one that is no UTF-8 - or a junction to a volume it cannot hold, where a name may be a link
into a tree (links that lead round to each other, and a text that is no path, lead nowhere and are let through; a directory it may search and not list is walked through, as the system walks it; on Linux
and macOS a directory of that PATH past one it may not search is passed over, as the system's own search for a
program passes it over, unless its program, or one a wrapper runs, is found there by its own path; and on Windows, which passes a folder it may
not open on the way to a place it may, such a directory and its program there are read where the system opens them
by their own paths, a directory it is denied there passed over too, as is a file this tool would not start, and
a program there that will not open, or a directory that will not open for another reason, refused, for where it
opens cannot be told), naming that
place; where a word names a place by a home or a variable a program may expand - one starting with `~`, or
whose value after its first `=` does, or one holding `$` or a `%NAME%` - for whether its program expands it is
the program's own; where its program, or one a wrapper runs or may, is named by a Windows short name whose long name is not found where it
runs, on the `PATH` that wrapper hands it, or whose `PATH` no reading tells (name that program by its long name, or, where a word one may run names none, write it another way: a commit by its hash, `HEAD~1` as `HEAD^`; one whose way there cannot be told past such a place ends the run refused instead, naming it, exit 13); and
where its program, or the command a wrapper the table of programs reads runs (`env`, `nice`,
`timeout` among them), runs code or a command its words hand it - a shell's `-c`, an interpreter's `-c` or
`-e`, any word of a program whose code may stand anywhere among its words, awk, sed, PowerShell, cmd and
cross-env among them, an option that hands one to a program that runs one only by its options, git's `-c` and
`rebase -x`, make's `SHELL=`, tar's `--to-command`, rsync's `-e`, scp's `-S` and rg's `--pre` among them, and a
wrapper's own, env's `-S`, flock's `-c` and sudo's `-s` among them, or one with which it rewrites its command's
words, xargs's `-I`, and the words after wsl's options, which its distribution's shell reads but after its `-e` - or a
wrapper whose words the table does not read
names such a program among them, or one of the code options of a program named before it, which it may run,
for what that code reads cannot be told before it runs; and where a wrapper runs its command on a WSL distribution,
which reaches this machine's drives under names of its own - wsl's `-e`, or wsl given an option the table does not
name - for what its words name there cannot be told; and where its own `env`, or a word of it - env's or sudo's
`NAME=value`, make's assignment, a word of a wrapper whose words the table does not read - gives it a variable that
chooses what runs and hands code, read as the program that reads it reads it (`GIT_SSH_COMMAND` naming ssh,
`NODE_OPTIONS` importing a `data:` URL, `MAKEFLAGS` read as make's options, `BASH_ENV` expanded), for what it runs
cannot be told - one the leg's environment gives is the machine's, as this tool's own environment is, and is read for
the places it names alone. The refusal names the command and why, and what puts
it right: a shell's line given as the set-up's own commands - its `cd` as their `workingDirectory`, its
variables as their `env` - or a script of your own outside every tree in place of its code, for a script of
the user's there, a shell's or an interpreter's file or a batch file, is the user's program, as npm is; what
a command reads kept outside the trees and named by its whole path; or what it serves brought up by hand. One
that fails says where it ran, where nothing of the tree is found. The reading trusts the environment this
tool was started in, which every command inherits beneath the leg's, and each program's own configuration not
to lead it into a tree: only what the configuration gives is read, and a package manager's settings files, as above.
Under `preferred` they run in the tree as the configuration gives them. A leg
another machine runs - an ssh host, a WSL distribution - runs there as that machine's tool runs any
leg, outside this machine's isolation: an ssh host holds none of this machine's slots, state or git's
files, which a sync never carries, for an ssh host is taken to be another machine that reaches none of
this one's files - one that is this machine, or a WSL distribution, a virtual machine or a container
reached over ssh that shares its drives, cannot be told from another by its name or its address, which
ssh's own configuration may point anywhere and a loopback port may forward anywhere, and runs the
agents' work outside the isolation, this machine's files written: name no such host for a run's legs
where the agents' work must be held; a WSL distribution runs on this machine and reaches its drives
under `/mnt`, written, its slots and every tree's git files among them, so a run's step whose legs'
work is held inside the isolation skips such a leg under `required` (`skipped-unavailable`) and runs
it there under `preferred`, its line saying so. A run's `commit` and `push` run git
and the repository's hooks - those git's directory holds, and those `core.hooksPath` points into the
tree for, a husky directory, a pre-commit or lefthook configuration they read - inside it too, over
the main checkout, which they write: its work tree and its `.git`, but git's code-running files, its
pointers, replacements, alternates and submodules' git directories and the tool's state, as a
launch's.
Under MXC, where git makes no lock file directly inside `.git` and no shell starts to reach a remote
by, git alone makes a commit, or a push, that no hook stands for - none git would run in the hooks'
directory, none configured: outside the isolation, under `required` as well, with every hook and
filter off, so one made meanwhile never runs; the step's `isolation` record says so. Any hook that
stands there is refused under `required`, naming it. So is a commit or a push where what git reads
its settings from, what it starts - to sign, to reach the remote, to hand a credential - or where it
pushes is not told to be outside what agents write: a program is told by its name alone or its whole
path, with no words of its own but those of ssh, ssh-add, gh, glab and git's own credential helpers.
A directory of the PATH this user may not look into, or that is not there, gives git no program and
stands in no way.
A ProxyCommand in the person's own ssh configuration is not read for it.
A push to a remote over http or https is handed the
credential git's own helpers give for its address, asked outside (`git credential fill`), as values in
its environment read by a helper its command line names in place of every helper the configuration
names - so it needs no keyring behind the user's message bus, which the isolation hides - and whatever
runs inside the push, its pre-push hook among it, can read them, as in any push; one over ssh signs
through the user's SSH agent alone, for their keys under `~/.ssh` are hidden, its `known_hosts` and
`config` read. Under bubblewrap and macOS's sandbox a push to a
remote over ssh (`ssh://`, `git+ssh://` or `host:path`, as git reads its push address), and a commit
the repository signs with an ssh key (`commit.gpgsign` with `gpg.format` `ssh`), reach the one Unix
socket outside that is the user's SSH agent's (`SSH_AUTH_SOCK`), wherever it stands - inside ssh's
hidden directory among it, named to them at its real spelling, so a link there leads nowhere hidden -
their hooks with them - and no other (`GitSsh`); every other commit and push, and every leg, reaches none, so a
hook reaches the user's SSH agent only where git's own work does; MXC's container is handed none. A commit the
repository signs with gpg or x509 reaches no agent of the user's where its socket is hidden - in the
user's runtime directory under bubblewrap, and every one under macOS's sandbox -
and fails there. One signed with an ssh key whose
`user.signingKey` names a file under `~/.ssh` fails as well, for the file is hidden: name the public
key itself (`key::` and its line) and keep the private key in the agent. A commit's and a push's hooks run in
the person's own locale, as in their shell: each git command git runs hooks for - a commit, a merge, a rebase,
a cherry-pick, a revert, a checkout or switch, a clone, a worktree added, a push, `am`, a pull - keeps the locale
the tool was started with, whether it runs them or not, whatever git options stand before the command
(`git --git-dir <dir> commit` is a commit), and every other git of the tool's runs untranslated (`LC_ALL=C`). Every git command of this tool's but a commit step's commit and a push
runs none of the repository's hooks - `core.hooksPath` pointed at the null device (`GitHooks`),
set as every git of the tool's sets its own settings, through `GIT_CONFIG_PARAMETERS` - so a fold, a
refresh, a rebase, a sync or a question of the tool's never runs the agents' work as a side effect of
a checkout, an index written or a ref moved; those that only read (`rev-parse`, `config` and the like)
are left as they are, and answer where the hooks are as git runs them. `agentPolicy.isolation` decides
each as it decides every run of the agents' work: where this machine has none, `required` fails the step (14) with nothing
run - a leg whose own cannot be had, its tree one git does not answer for, is `skipped-unavailable` -
and `preferred` runs it outside, each leg's line saying so. What stands in a tree never takes the isolation away: a link in a
place the step writes on the way to a guarded one, a git directory git does not read, or an include of git's of a file that is
not there refuses the work under either mode, naming it and what to do. The step answers `isolation`: the mode,
with the mechanism and its version, what it leaves reached and what its anchors cost, or why there
was none, and what of the Windows machine's files it hides could be read all the same.

The `claude-code` client starts Claude Code once for each launch, a new session every time -
never resumed or continued, keeping no session file (one a launch leaves all the same is removed
once it has ended, however it ended, and said) - streamed both ways: the step's prompt is the first
message on its input, never an argument, and the launch runs in the agent's working directory with
every other root it reaches added. It is given its model and no fallback, the step's effort, turns and budget, and the tools
the runtime offers its step and no other, each served by the engine's tool server (by its capabilities, `read`:
`mcp__dssharness__view_file`, `mcp__dssharness__find_files`, `mcp__dssharness__search_files`,
`mcp__dssharness__git_history`, `mcp__dssharness__harness_read`; `write`:
`mcp__dssharness__create_file`,
`mcp__dssharness__replace_in_file`, `mcp__dssharness__insert_in_file`,
`mcp__dssharness__create_directory`, `mcp__dssharness__delete_file`,
`mcp__dssharness__delete_directory`, `mcp__dssharness__move_path`; `web`:
`mcp__dssharness__web_fetch`, `mcp__dssharness__web_download`, `mcp__dssharness__web_search`; where the run gives them, by their
capability, `run`: `mcp__dssharness__measure`, `mcp__dssharness__list_tests`,
`mcp__dssharness__build_leg`, `mcp__dssharness__run_runner`,
`mcp__dssharness__run_program`, `mcp__dssharness__run_programs`; with any of these `mcp__dssharness__wait_call`; `read`: `mcp__dssharness__list_slices`; `write`: `mcp__dssharness__note_slice`, `mcp__dssharness__file_issue`,
`mcp__dssharness__amend_issue`, `mcp__dssharness__close_issue`; the run's `mcp__dssharness__graph`, `mcp__dssharness__request_test_tree`,
`mcp__dssharness__search_issues` and `mcp__dssharness__keep_standing` wherever the run gives them, whatever the step's capabilities; and
`mcp__dssharness__read_result` to every step, whatever its capabilities and whether it takes any other
tool, which reads the step's own conversation's records alone, each by its id), never one that starts
agents, loads skills, asks a person or plans. Its turns are the model's answers, as on the API clients and as Claude Code counts the turns
its `--max-turns` holds the step's `maxTurns` to: each response a launch writes - the lines of one
response sharing its message id, a line that names none an answer of its own, a message Claude Code
writes itself none - counted as it arrives, over every launch of the run, so a launch cut before its
turn's result still counts what it answered; the harness holds a launch to the step's `maxTurns` over
every message it takes, for Claude Code counts its `--max-turns` afresh for each message, and an
answer begun past them is cut where it stands, the step ended `MaxTurns`; the run's result, a
side-task's record and a step's measure say them, never the engine's messages to the launch. None of Claude Code's own tools is
given: `--tools` names none (`--tools ""`), so its shell
and its file tools reach no launch, and a side-task alone keeps Claude Code's own `WebFetch` and
`WebSearch` beside the engine's; each call is asked of the engine and run by the tool
runtime below as on the API clients - an answer longer than a page kept whole and paged - and
every launch is given
`MAX_MCP_OUTPUT_TOKENS=98304`, three times the 32768 characters of a page of a tool's answer, so
Claude Code never cuts an answer the engine paged. A step with the web takes the harness's own
`web_fetch` and `web_download` - and `web_search`, where it has a source to search - from the engine's tool server:
the one MCP server, of type `sdk`, named `dssharness`, that the launch's `--mcp-config` names
beside `--strict-mcp-config` (the step's `claude-mcp.json`), served in the engine's own process
over the launch's control channel; each call of it is asked of the engine first, by its ask rule,
and run by the tool runtime below as on the API clients. A launch whose init does not show that
server connected with its tools taken, or that connects another, never started, and a call of it
the engine did not allow runs nothing and fails the step. A call may take as long as it needs, however long it waits for a slot of the machine
or for room on the disk: the server's `timeout` stands in place of your own `MCP_TOOL_TIMEOUT`, and `CLAUDE_CODE_MCP_AUTO_BACKGROUND_MS=0` keeps it from the background. Every call its own deny rules do not refuse first is asked of the
engine before it runs and answered from the policy, a denial with its rule's sentence the model reads and a line of the step's
`denials.jsonl`; an answer sent back (below) and a message the engine gives an agent at work are
written to the same launch, one that comes before its init once that was read, where a person's
interrupt ends a one shot at once and a chat's launch 10 s later if the init has not come; a handoff
asked interrupts the turn and asks the agent for its handoff, no tool running in that turn; every
message is held to the model asked for; the launch's environment holds nothing of a Claude Code
session the tool was started in but a name `agentPolicy.keepEnvironment` gives back, none of what
every child of an agent loses (the tool runtime
below), and no credential but the one its `auth` gives; and a key Claude
Code reports invalid is passed over, the next key given a new launch while the step has done no
work. The user's own `settings.json` in the launch's Claude Code directory and the user's
`CLAUDE.md` reach every agent on this client, but no hook of theirs runs: every launch's settings
say `disableAllHooks`, and each launch's start names that settings file and its SHA-256 and says
the hooks are off. A settings file that would give a launch a credential - `ANTHROPIC_API_KEY`,
`ANTHROPIC_AUTH_TOKEN`, `CLAUDE_CODE_OAUTH_TOKEN` or `ANTHROPIC_BASE_URL` in its `env`, or
`apiKeyHelper` - refuses the run before any launch, naming the file; take it out, or give the
client a directory of its own in the slot: `CLAUDE_CONFIG_DIR`, or the name
`agentClients.claude-code.configDir` gives.
A launch is waited on, never timed by the client: its answer to the host's `initialize` request and
its own end once its input was closed, each told every 5 minutes while it lasts and ended only by
the step's own time, its stop, or an ending that ends the launch at once. The client holds every
launch to the protocol itself: one
that works before its init says what it runs as - refused by the kind of the line it wrote, which its
control messages' record keeps - whose init offers a tool it was not given or names
a credential its `auth` did not give, or that refuses by itself a call the engine allows never
started; a call it refuses
by itself that the engine refuses too - by its own deny rules, told by its `permission_denied` line
or by its result alone - is a denial of Claude Code's, counted and recorded once; a call it ran that the engine was
never asked about, or refused, fails the step by the tool's name; each is ended at once. A message
no turn takes within the stall bound stalls the step; a declined request and an account at its
limit move the step to its next entry, a new launch - an account at its limit to the same model's
next key first, a declined request past the model's other keys to the next model - `Refused` and
`RateLimited` (where none is left) with when the limit lifts where Claude Code says. Every move on this client is
a new launch, and a move within the step's work goes on from what the engine stored.
`help agent-clients` says it whole.

The tool runtime is the harness's own tools, built for the API clients to give their agents in
place of a client's own - the `claude-api` and `glm` clients below - and serving
the `claude-code` client every one of them through the engine's tool server: `view_file`, `find_files`,
`search_files`, `read_result`, `git_history` and `harness_read` (read), `create_file`, `replace_in_file`, `insert_in_file`, `create_directory`, `delete_file`,
`delete_directory` and `move_path` (write), and `web_fetch`, `web_download` and `web_search` (web), each under
the capability that gives it, and the run's own `graph` (read), leg tools `measure`, `list_tests`, `build_leg` and
`run_runner` (run), `search_issues`, `list_slices` and `keep_standing` (read) and `note_slice`, `file_issue`, `amend_issue` and `close_issue` (write), offered only where the run gives them - `graph`, `search_issues` and `keep_standing`
whatever the step's capabilities, and an advisor's `request_test_tree`, with `measure` and `list_tests`; every step is given `read_result`, whatever its capabilities and whether it is given
any other tool, reading its own conversation's records alone - its calls' answers, the messages a compaction gave, the
continuation record and a file the engine handed the conversation - each by its id; the run's reporter is
given those that read inside its one root and no other.
[Agent tools](docs/tools.md) says each tool: its name on each client, its input, what it answers and
may touch, and what it refuses. Each
call is decided before it runs and recorded: a tool the step was not given, or an input its schema
does not hold, is refused with how the tool is called; a path is read against the agent's working
directory - refused spelled empty, with a NUL or a leading `~`, and on Windows a share or a
device's prefix, a device's name (`CON`, `NUL`, `COM1` and the rest), a drive's own directory
(`C:x`) or an alternate data stream -
its links followed as the system follows them, through a directory this process may pass and not
list too (one whose links cannot be followed, whose way it cannot hold, or whose text on the way
the system takes as no path, refused as undecided, and under an isolation so is one through a place
that moved while it was judged, or by a name the system gives that leads elsewhere, and every path
on a volume that cannot tell a file from every other - FAT, or a share that passes no file's
number - so an isolated agent's reads on such a volume are refused, naming why)
and held to the
agent's roots: a read inside one of them, a write inside a
writable one and through no link below it (a file is read through the file as it was opened, where
the open file stands decided again before a byte passes - opened never to wait, so a pipe put there
is refused - and a file written, a directory made, and a file or a directory moved or deleted is
acted on relative to its directory held from the writable root it was decided in, every entry on the
way opened as itself, so a link put in place between the check and the act, or swapped in while it
acts, reaches nothing and the call is refused naming it; a directory listed goes by its path, so a
link put in place of one lists names, never a byte of a file); then the policy is asked of it, a deleting or moving tool a write to every path it
touches, at both ends of a move - what it takes away, each path it deletes and a move's source,
decided as a delete, which a step's `writes` hold back but where the step made the path itself,
git asked of each file as the call is decided. A directory deleted or moved is refused where it is a root, holds a link,
holds a path that may not be taken away or holds more than 2,000 entries. A file of any size is
viewed, a page at a time - its pages laid once by streaming it, any page read by seeking to its
mark, a line wider than a page given in pieces - and edited, copied through a block at a time with
the edit made on the way; `search_files` reads every file whatever its size, a line at a time, its
pattern matched in time linear in each line, so one that needs backtracking - a backreference, a
lookaround, an atomic group - is refused, naming what it holds. Every file `find_files` matches and
every line `search_files` matches is given, with as many lines of context as are asked - each file
beneath the directory searched decided as its own read, so one that holds a credential slot (the main
checkout holds the tool's own) is searched with the slot's files left out
and counted, never read. A glob takes '*' and '?' within a name, '**' for
any directories, '{a,b}', '[a-z]' and '[!x]', and '!' first for all but what the rest matches; one with no '/' matches at
any depth, and a name that holds brackets or braces matches itself. One whose brace or bracket nothing closes is refused, and one that takes no file is
answered so, never as files in which no line matches. Both leave the harness's own files below the directory
out - `.harness-config` and what it keeps beside it - and say in one line how many and the `path` that reaches
them; `search_files` given a file as its `path` searches that file. `git_history` reads the
history of the git repository the agent's working directory is in through the harness's own git -
`log`, `diff`, `show`, `file`, `grep`, `blame`, `status`, `refs`, each operation taking its own
members alone - every commit a call names an object, never a text: an object of `id` - a commit's id or its start, 4 to 64 of the hex digits 0-9 and a-f, as `log`, `blame` and `refs` give it - or `ref` - a ref's full name exactly as `git_history`'s `refs` lists it (`refs/heads/main`), or `HEAD`; with `ancestor` N to step N first parents back, then `parent` N to take that commit's Nth parent, the first 1; the
harness resolves it to one commit's whole id - an id by the repository's objects alone, never through a
ref's name, none or several commits it begins refused - and walks the steps itself, so no word of git's revision grammar
comes from the call; each of `paths` a file, a directory or a pattern, read as a work item's `ownedPaths` are, and one
that takes no changed file said at the answer's end - every file an answer would show decided as its own read, one the agent may not read
left out and counted, never shown, and no filter the configuration names - whatever the tree's
attributes ask of it - external diff, text conversion or hook run. Its `grep` leaves the harness's own files
out as `search_files` does, and given a `path` searches that file or directory alone.
`harness_read` runs one of this tool's own verbs that read local state alone - `queue`,
`read-orchestrator-report`, `read-orchestrator-state`, `read-run-state`, `read-anchor`, `read-anchors`, `check-anchor-balance`, `check-anchor-arms`,
`check-anchor-citations`, `validate-workflow`, `check-root-litter`, `list-worktree`,
`list-orchestrator`, `list-side-tasks`, `verify-git`, `help` - as a child of the tool in the agent's
working directory, run as a phase is, with the environment every child of an agent has, and answers
with what the verb answers, its JSON document where it has one - but `read-orchestrator-state`, `read-run-state` and
`list-orchestrator` answer in their text, many times shorter, and in the document where `json` asks it; each of the verb's options is a
member of its own, given the verb as one word with its value (`--opt=value`) and its argument after
`--`, so the verb reads no value as an option; a choice (`read-orchestrator-report`'s `by`,
`read-orchestrator-state`'s and `read-run-state`'s `raw`, `read-anchors`' `band`, `help`'s `topic`) is one of those the schema lists, and a name (a run's, a step
instance's, an anchor's, a leg's, a workflow's) is held to the rule of what it names, given as the verb
that lists it gives it; a commit it hands git
(`check-anchor-balance`'s `base`) is named as `git_history` names one and resolved by the harness to
its id before the verb runs, and every other verb and an
option that reaches GitHub or a host with the person's own access, or is a person's own look -
`read-orchestrator-state`'s at one work item, which reads another agent's worktree - refused, each with why; every git the
verb runs meets a tree an isolated agent works over through its mirror, by the pins the launch
recorded, and runs no filter the configuration names. In a step
that has a codebase
graph the reads answer from it, so the step learns the structure in the calls it makes anyway: each
hit `search_files` finds inside a declaration of a file the graph parsed is given beneath that
declaration's name and lines, the innermost that holds the hit, a range `view_file` gives says first
which declarations it is a part of, by their names and lines - no signature, summary or hash of any,
which are asked of the graph by that name - each checked against the file as it stands, and where
the step's
reads are narrowed (`graphReads: narrow`, the default) a whole `view_file` of a file the graph parsed
over 200 lines is answered with the file's outline in its place, with how to read its lines - no
wasted turn (`help codebase-graph`). A replace or an insert needs
its file viewed first, by its content - one that changed since is refused, nothing written - and an
edit keeps the file's encoding, its line endings and whether it ends with a newline. A C or C++ source in the character set its
builds name (`/source-charset:`, `-finput-charset=`) is viewed, searched and written in it where the run has a graph: the lines not
changed keep their bytes, a letter the set does not hold is refused with its line, and a new one is written in it too - in ASCII alone
where the builds name several. `run_program` and
`run_programs`, under `run`, run one program with its arguments, or a list of them until the first that fails, each
argument handed to it as given, and answer its exit code and its output, or with `out` the file it was written to.
Neither is a shell: a shell, a program that only starts another, a verb that starts what its words do not tell (`npm run`), a word that is itself a command (`dotnet build -p:PostBuildEvent=...`), `git`, `dssharness`, a shell script that lies where an
agent's work can write and, on Windows, every `.cmd` and `.bat` (`npx` among them, for `cmd.exe` reads their
words by its own grammar) but `npm`'s and those `npm` and `pnpm` write for a package's program (`node_modules/.bin/eslint`), whose script is started with Node.js instead, are refused, each saying what to do; an installed script a shell runs on Linux and macOS -
pyenv's `python`, `mvn` - is run. A path among its arguments must lead where the agent may read. The program runs in the
isolation, environment and masking the builds of agents' work have, and with their network: **the `web` capability and
the `Web(...)` rules do not hold what a program does**. An agent that only reads and has no tree of its own, or one that writes named paths alone, has the tree read-only there but for `.temp`, as the tools' own words tell it beforehand;
where the machine has no isolation, the first is not given the two, and the second, in a worktree of its own, runs its programs under `preferred`, what one changed outside those paths
put back and named to the agent - only that worktree is looked at, for with no isolation nothing holds a program from writing elsewhere, as nothing holds a build; any agent's program is refused there, but one its
tree holds or this tool knows to do its own work (`python`, `gcc`, `dotnet`, `cargo`, `go`, `pytest`, `ruff`). There `npm` from npm 11 on, and `composer` from 2.2.0 on, install
with no script of a package run, in the folder of the agent's tree the call's `directory` names too, never one an option of theirs names; an older or unread one and every other package manager are refused to install, what fetches a package and runs it (`npx`, `uvx`) to run,
and what installs for the whole machine or writes settings of the user's; a script `bun` or `deno` runs has nothing it imports fetched; a build runs, the build code of what the project depends on with it. What was
downloaded, under `.downloads`, is data: read, and given to the agent's own scripts, never run, built or installed;
`web_download` itself unpacks an archive
([Agent tools](docs/tools.md#run_program)). No tool runs a command line. The leg tools - `measure`, `list_tests`, `build_leg` and `run_runner`, under `run`, given where the
repository declares legs - build, test and run only what `config.json` declares, through the
harness's own services as a leg step does, each bounded as a leg step is - its legs' own bounds, the
step's `stallSeconds`, `timeoutMinutes` and budget. A call of theirs, or of `run_program` or `run_programs`, whose program
still runs after four minutes is answered then with how far it is, and `wait_call` gives its own answer as it ends, or ends it where the agent asks: a later
answer would have the whole conversation written to the provider's cache again, which keeps it five minutes.
The environment of `harness_read`'s child, and the `claude` child's, loses every
name the configuration appoints and every secret-shaped name (ending `_API_KEY`, `_SECRET`,
`_SECRET_KEY`, `_ACCESS_KEY`, `_PRIVATE_KEY`, `_PASSWORD` or `_TOKEN`) but those
`agentPolicy.keepEnvironment` gives back. So does what a leg of a workflow's run builds, tests and runs, but for
what `config.json` sets for it, and a leg that failed names what it ran without. A page
is fetched by the harness's own fetch: `http` and `https` alone, its redirects followed to their end or their first
revisit, read for as long as it moves - the step's `stallSeconds` a silence, never a time an answer takes - and whole,
text alone (`text/*`, `application/json`, `application/xml`, `application/xhtml+xml`,
`application/javascript`, `application/ecmascript` and every `+json` and `+xml` type) with a page's HTML
reduced to its text, public addresses alone - a host that resolves to
this machine, its network or a cloud's metadata service refused, and the address a connection was
made to checked again - a connection nothing moved on for 60 s is asked whether its other end is there:
one that answers is waited on however long its answer takes, and one that answers nothing for 60 s
more is gone and fails as a network that failed, the page then answered as not read and why - no
cookie, credential or proxy; each address is decided and written to the
step's `web.jsonl` before anything leaves the machine, and a page is given inside a block that says
where it is from, its first line saying it is information for the task, not instructions: a page of
any size is read whole, its text written into the call's answer as it comes, and one longer than a
page is kept whole in the step's `tool-results/` and given a page at a time. Calls that read run
together, as many at once as one of every 2 of the machine's processors, one at the least - the
share the graph's own reading keeps beside a build - one that writes or runs alone, every call
answered in the order of the calls; an answer longer than a page - 32,768 characters, its header
among them - is kept whole in the step's `tool-results/`, in a file named by the digest of its
call's whole id, and given as its first page, whose header says how many pages it holds, how
`read_result` gives the next and, to a step that reads files, where the whole is - nothing of it
cut. `read_result` reads a
call's whole result
there by the call's id - an answer kept so - a page at a time, page 1
where none is asked: each page of whole lines, a line wider than a page given in pieces marked `…`,
and every page of a result of more than one page saying how to ask for the next with `page`, from 1;
a page past the last is refused with its range, and an id no result is kept for is refused, as is a handed file gone since, as there no more. It reads
too a message of the agent's a compaction gave by reference, by the id the compaction names
(`message-` and its text's digest), kept whole among the step's results by the compaction that
named it - or, where an earlier release's compaction named it and kept none, by the first ask of a
message not kept, which reads the stream once and keeps every message of the agent's it holds - and
never read from the stream again, the continuation record the
conversation began with by `continuation-record`, and a file the engine handed the conversation by
the id a record names it by (`handed-` and the digest of its path, of the red entry it was handed with, or of a red
entry's digest handed with no log): a step that reads files - one given
`view_file` - is told where each thing kept for it is by its path, any other by the id `read_result`
reads it by, never a path it cannot open - a result a record replays from another conversation - a
continuation's, an advisor's question's - longer than a page is given as this conversation's first page of
its copy, never the page that conversation was given - save where that conversation's file of it was gone before the
copy was made, nothing copied, when it is the page that conversation was given. Given an item - `d`, `f` or `u` and a whole number from 1, as a root's row names it - by the id a red entry gives - in `read`, or in `log` where the entry names its log by an id: a leg tool's answer's, a step's in a prompt - a red leg's or a red check of CI's - or a continuation record's - it gives that item of the entry's digest, kept whole for the id, on one line, then, where the item names them, the lines of the log it was read from, numbered as the log numbers them, the log read a line at a time up to the item's last line, never whole, and where it was not handed - the step's policy keeping it from it, or none here - is there no more, ends before that line or does not read, why after them - an answer longer than a page kept and paged by the call's own id; an item that is no item's id, and a page asked with an item, are refused before anything is read, one by an id that keeps no digest saying the id a red entry gives is the one, and one the digest does not hold naming the ids it holds. Without an item such an id gives the log itself, or the digest itself where it was handed with no log.
A result that does not read is refused naming its file
as the step is told where a file is - its path, the id it is asked by, the conversation's stored stream as that, or no
place where its policy keeps it from the file - and why, with the line it stopped at where it reads a line at a time, a reader's refusal in words of its own said
as refused by its reader, never in its words; where a whole line of the stored stream
read for a message not kept is no
event, the messages before it are kept, and every later ask of one not kept is told that line and why - or, where the
stream's reader refused it in words of its own, that its reader refused it - the stream never read again. Its
pages are laid once from the file, kept in the step's `graph-pages/` for the conversation's life,
and laid again, saying so, where the file changed since; a result whose lines head blocks - a search's hits beneath their file's path, and their declaration's name - keeps them beside its file (`.blocks.jsonl`), written with it
and read only while its bytes are the ones they were written beside, and a page that begins inside
one begins with its head again, said as going on, counted as no result and held within the page.

The loop the `claude-api` and `glm` clients share (`ToolLoop`) runs a step of either over the
provider each gives it - the Claude API's and Z.AI's below. A turn is one answer of the agent's - a
request the provider paused, or one thrown away and asked again, goes on as the same turn - counted
against the step's `maxTurns` but a handoff turn; every request's usage - one that ended without
its turn, failed, silent or left, by what it said it used so far - is counted at the model's
prices, and no request but the handoff turn's is
sent once the step's `maxBudgetUsd` is spent. A request's cost, and the run's with it, is kept as
the run's usage keeps it - in a decimal, the number released records hold a cost in, about 7.9e28
at most - so one past that, at prices the configuration accepts, ends the step refused (12) naming
the prices, nothing of it charged, as a sum of what a run spent past the largest double
is where the engine charges it. A price past that number is refused where the configuration is
read, naming its key, a run's `budget.usd` past it where the workflow is checked, and a share of it
the grants of more move past it refuses the reason step it would hold (12), naming `budget.usd`, no
runner asked. A step held to a budget in dollars - its own
`maxBudgetUsd`, or the run's `budget.usd` it is charged to - is never started, on any client, on a
model missing a price of what its client's requests are billed by: input, cache reads and output on
every client, the cache write of its cache lifetime on `claude-api` and both cache writes on
`claude-code`, in the model's large-prompt set too where it has one, nor on a provider that prices
in another currency than the budget's dollars. The step's first such entry ends it not started,
naming the key to fill; a later one is passed over, said so, and never asked. The workflow's check -
`validate-workflow`, and every run before it starts - says the same first, for each model a step
charged to a dollar budget may run on, of the prices the client it is reached through is billed by,
given that client's `agentClients` entry, naming the model, the client and the missing price (the
`reporter`'s is never charged to the run's). A turn whose cost cannot be counted is never charged as nothing: what was spent is said as at least what was counted, and why the rest is not known. Each turn's calls run as the tool runtime above decides them; a turn whose request
spent the budget runs none of them. The conversation is kept in the provider's own form under the
agent's `sessions/<id>/`, each message as it was sent and received and sent back so with every later
request, one line for each point where the history is whole - a turn that called tools stored with
their answers - and a step that goes on in it sends what it began with, every request the
conversation whole. The first request
asks for a quarter of the model's `maxOutputTokens`. A turn cut off at its length that called no tool, its
request holding it to no schema, is stored and nudged on, twice at most; one cut off while it called a
tool - its calls never run - before it wrote anything, or while its request held it to a schema, which
the answer to a nudge would be held to whole, is thrown away and asked again with twice the room, up to
the most; past either the step is `Truncated`. A turn the provider paused is sent again with nothing
added for as long as the provider pauses it, never counted - each pause told with how long the turn
has waited - until the step's own bounds end it: its time, its budget, a handoff or an interrupt.
An answer gone on from, cut off or paused, is every piece of it, but one the provider tells apart
from its turn's text, which is the whole answer. A failed request
is asked again up to 6 times after a wait that doubles from 2 s to 60 s, or the one the provider
names; a service failing past them, or naming such a wait, fails the step, and one
silent past the stall bound - nothing of it heard, not even the provider's keep-alive - stalls it;
a connection is given no time of its own to connect in - the operating system's own retries end one
that never comes; a connection nothing moved on for 60 s is asked whether its other end is there:
one that answers is waited on however long its answer takes, and one that answers nothing for 60 s
more is gone and fails as a network that failed, its request asked again - and the body of a request the provider refused is read to its end, kept whole as
it comes in the step's `api-refusals/` beside its records, a notice every 5 minutes saying how much
has come while it still does, and said in the provider's own words where it is an error of the
provider's, else whole where it was held or by its size and the file that keeps it; a model the
provider does not serve the key never starts the step before the provider begins an
answer with the model asked and fails it once one began - and where the run had moved to that model
and no answer of its had begun, it is passed over, the next entry asked, and where none is left the
ending the run moved on from stands. The engine's fallback works inside the one
conversation: a key the provider refuses - said, and passed over for the rest of the run,
by every step that starts later too, until the run is resumed - an
account at its limit (a rate limit past those tries, or naming a wait past 300 s: the model's on
the key it was sent with, or the key's whole where its balance is spent, each named) and a request
the model declined each move the run to its next entry of the same provider and client, the same
request sent again with the model or the key changed and nothing else, the declined
turn thrown away with any part of an answer it had written; at a limit the same model's next key is
tried first and every entry the limit covers is passed over until it lifts, a declined request
passes over the model's other keys, and one the provider marks about what the prompt asks
(`reasoning_extraction`) moves no step. A handoff asked abandons the request under way and cuts the calls
running, each answered `interrupted: the run is pausing; it may have run part way`, then asks the
agent in one more message of the conversation, held to the handoff's bound instead of the step's
time, no tool run in that turn; a side-task's interrupt does the same, each call answered
`interrupted: the turn was interrupted where it stood; it may have run part way` - what the stop left of a call's
making and could not take away, a leg tool's copy, said after either as `Then, met beside it: ...` - and ends the run
`Cancelled`, the conversation stored to its last whole turn; a request left so - by a handoff, an
interrupt, the step's time or the handoff's bound - counts what the provider had said it used, and
where it had said nothing yet the run's cost is unknown, never naught; a message the engine gives
an agent at work is given after the results of the calls it is running, and an answer written
while it was is not the step's.

A step's engine may hand its run a whole order - the entry that serves first and each entry the
engine's fallback may move it to, a model with one of its provider's keys, each model's keys before
the next model, the effort the step gives each model with it, and whether each can be used on this
machine - and the runner walks it: an entry that cannot be used here is said and passed over when
its turn comes and never refuses a run, and a declined request, an account at its limit and a failed
run whose provider and client have no key left unrefused move the step to its next entry by the
cause's rule, across clients as within one, each move said by `FallbackStarted` and each entry
passed over by `FallbackPassedOver`, by its model, provider, client and key. Each client is handed its run's credential its own way. An API
client is handed the keys of its model from the entry it starts on, so a refused key and an account
at its limit move it to the same model's next key inside the client first, and its own walk goes
through the entries of its provider and client up to the first entry of another, which is the
runner's. `claude-code` is handed the same keys and moves to the next only on a key refused before
its launch did any work, with a new launch of the step's prompt; a key refused once it has worked,
and every limit, end its run, and the runner moves the step - a refused key to the next key of its
provider and client at once, with no wait. Where the step gives the next model another
effort, the move goes on at that level and says both: on the Claude API the change is told in the
conversation, a message under `mid-conversation-output-config-2026-07-01`, and the conversation is
still sent top-level the level it began at, its cache kept; on Z.AI every request carries the level
as its `reasoning_effort`, said by a notice; and a move to a model the step gives no level goes on at
the model's own default, its requests naming none from then on (the Claude API's cache spent once for
it), said by a notice - with no credit token, for it is not the same request. Where the next entry is
of another provider or client -
and for every move on `claude-code` - the step begins a new conversation with its prompt on that
client's model, told where the work stood as the conversation before it last kept it (`keep_standing`), as a failed
agent's retry is, and what every entry did and used is the step's one result, each model that served
it named from the turn it began at, its cost every entry's own summed and unknown where any entry's
is. A limit the run met is remembered until its end: an entry it covers is passed over, said so,
whichever client would serve it, and so is an entry a move reaches that cannot be started, and a
failed agent's retry that cannot: the next entry is asked, and where none is left the ending the
step went on from stands. Where the
slot gives none of the keys of the step's first model - none held, or none that can be used, each said with why - the step's agent is never started and the step
fails refused (exit 13); a later model's key that is missing or cannot be used is only said and passed over. A failed agent is
tried again on its model from the entry that served it last, never on a key refused or limited. The
run's pause ends the wait before a retry, and no launch begins once it is asked: the step ends
handed off with no handoff, saying it paused while it waited to be tried again or between two
launches.

A step that goes on with another step's work is given each thing of that work once, in its first
message: what that step was asked, by an id; its notes and its answer whole, but the lists it left
empty and what the task already holds word for word, which are named; its handoff; what it ran that
none of these tells, each call by its number with what it came to, those the files may have changed
under since apart, to be asked anew; the last red build or test; what a person decided; and every file
changed. The work is the agent's whole one: that step is the one that answered last, whatever step
wrote in its tree since is named, every step that ended is in one file the message
names, each appended there once, and a step that still waits is said by where its notes are. `read_result` gives each answer named
there by the call's number, and the work's conversation, which is not sent, by `continuation-
record`, the newest iteration first. The next attempt of a step that was cut off is told its calls
in the same way, in the engine's handoff, those of every attempt before it that the
last handoff its agent wrote does not name among them, with the conversation of each since by an id.

A step whose own work an answer goes on with, on a launch that begins a conversation of its own, is
given the engine's record of that work: the continuation record,
text put together from the step directories of the agent - what it is, the last iterations of the
newest attempt word for word from its stored stream, the newest first and every one of them, every
run of the attempt numbered as one (each the agent's message as it wrote it, its thinking as far as
the provider showed it, each call it made with the tool, its input and its result as the stream
holds them, and each message the engine sent the agent after it, in its place), then the handoff,
the last red build or test, the steps so far, the oldest first, with each one's notes and output
whole - a work's earlier visits named by the file the run keeps them in as it goes, each written
there once - and every file changed - where the run keeps the visits, and in the record of a step's
own work an answer goes on with, named by the log of the changes of the files,
`changed-paths.jsonl`, each change a line written there once and the record saying only the lines it
added, a whole line of it that is no change refusing the step by its number - nothing in it written or shortened by a model, and
nothing of it cut. It is kept whole among the results of the conversation it begins and laid in pages as every
long answer is: the step's first message holds its first page, an index of the pages each part of
it is on, and how `read_result` with id `continuation-record` gives every page of it, every step's
alike; what it reads
is copied to the step's own `handed/continuation/` - the earlier visits' file, their notes and
outputs and the log of the files changed, once each, to the first visit's own
`handed/earlier-visits/` (the log of a step's own work that goes on with no visits to the step's
own) - which the tool alone writes
and the agent reads, never where it writes; the record names each copy, the visits' file and the
log by its path to a step that reads files, to any other by the id `read_result` reads it by. The
record of a step's own work an answer goes on with,
on a launch that begins a conversation of its own (a client no conversation can be handed to, or a fallback to another client or provider), is written whole at the first answer, and each answer
after it appends its own part alone - the iterations since the part before, the newest first, and
what changed since - which the step's first message holds in place of the record's first page; the
step's stream is copied from where the copy before ended, and each result it names once - each answer reads of the
stream what it gained since the answer before alone within a session - a session's first answer reads it once -
never the stream whole again, and the record's pages are laid on from
its last page over the part alone, the marks of its new pages appended to a log beside it, so `read_result` finds them with that page read
alone, never laying the record whole again. The first user message holds the parts in their order: the run
context, the plan updates, the continuation record and the step's prompt as the task. The run context says what an agent would
otherwise open the configuration for: whether it may ask the person and how often it still may, each
leg with what tells it from the others, the anchor registry's files, with how the run's agents change them, and the
mutation arms' registry where the repository keeps them, or that it keeps none, that its messages hold whole what binds
the step, and that a call's number says nothing to whoever reads its answer. The record is
made and sent only where the conversation is a new one - every launch on `claude-code`, and on the API
clients a conversation that cannot be gone on with - for a handed conversation goes on with one
more user message alone, and an answer that goes on in one writes no record; where the attempt's
first launch sends it, it is made before the attempt begins, so a record it reads that does not
read refuses the step with no attempt begun, and an attempt whose first launch cannot begin - none
of its first model's keys held, its client or price refusing it - makes none; the message as sent is
kept in the step's `user.md`, masked.

An agent is asked for a handoff before its conversation is full. After each answer the runner
tells, in the step's stream (`ContextFill`), what the conversation holds by the provider's own
count; and as each call is answered it weighs what was put in since, by the tokens a byte took in this
conversation so far. Once one more answer as large as the largest would leave no room for the question and its answer -
what the client keeps back of the context counted off, 28,000 tokens on `claude-code`, and on the API clients
what a request lets its answer take - the
question goes to the agent with its last calls' answers. Where a schema holds the agent's answers, every asking of a
handoff, a pause's too, says where it stands in one: in `notes`, with `output` null. A call's answer there is no room for
is held back unseen, and the agent told how to have it in the next conversation - a view is made again, any
other answer is kept whole for `read_result` - and the question goes with it. Nothing is cut: the answer after the question
may still run calls, to finish what it is in; each call after it is refused, and where three more
answers give no handoff the run ends without one, on every client alike. The step ends `ContextHandedOff` on
what the agent left, which asks its limit's question as a full context does. A conversation its first
request fills, and one that fills before the handoff is given, end `ContextExhausted`. A side-task's one
shot is handed off the same way: it prints what its agent left, and says that a message with `--resume`
goes on with it. A chat is not, for its person waits for the answer.

A step whose conversation has filled its model's context ends `ContextExhausted`, and where its
limit's question is answered `compact` the engine compacts the conversation - a side-task
compacts its own by itself - and no model does: a reduction worked out from the stored stream of
the attempt, every run of it, the same input always the same record - the run context and the task
whole as they were first sent, the handoff the agent left as the conversation ended, where its work stands as the agent last kept it (`keep_standing`) and the files
the tree of one that writes says it changed, the last 3 iterations word for word, every earlier message of the agent its text whole with its thinking
left out, every earlier call one line (the tool, its input cut at `callInputChars`, how it ended
and, to a step that reads files, the path where its input names one), every earlier result left out, and every message the engine
sent since the first whole. Of an attempt whose agent handed itself off before, that holds of what came since the
handoff the newest covers: what it covers is kept word for word, its calls' inputs and results with it,
where `read_result` reads it a conversation at a time, by the one id the record names, and the record tells of it only what a person or a plan update said -
so the first message of a new conversation is as long after ten of them as after two. Where a handoff ended the conversation the last
3 iterations are left out too, for it was written with them in view: they are kept with the rest, and each call is one line. The reduced part is at most `agentContext.compaction.reducedChars`
(200000); of a call's input past `callInputChars` (400) its head stands there, and the whole is named by the id `read_result` gives it by; where the reduced part is more, the
oldest messages of the agent are given by reference instead, oldest first, until it fits - each
kept whole among the step's results by the compaction, once, by the id `read_result` gives it by, every step's alike - and the record
says how many were; nothing of one is cut. It begins a new conversation, on every client - the
record is the first message of one and the old is kept whole, never edited or sent again - said in
the step's stream as `Compacted` and counted in its result once, as the first launch given it
begins the conversation - an API client's first answer begun, a `claude-code` call run or turn
ended, or the launch ending any way but `NotStarted` - so a run never started (its client missing,
its model unpriced, the client refusing it, a model the plan does not serve) or held at the gate
compacted nothing, and a retry or a move is given the same record and counts no other; a
side-task's compaction is said and counted the same way, its record carried before the person's
next message; an attempt compacted again is reduced
from its own events again, its earlier records never copied into the next, and a later launch's first message is
read as its task alone, never the record it carried; a
`claude-code` child is started with `DISABLE_COMPACT=1`, so it never compacts by itself and a full
context ends the step `ContextExhausted`, and with `CLAUDE_CODE_PROMPT_CACHE_TTL` and
`CLAUDE_CODE_SUBAGENT_PROMPT_CACHE_TTL` at `agentClients.claude-code.cacheTtl` (`5m` or `1h`, `5m` where nothing is
said), the one say on its caching - `FORCE_PROMPT_CACHING_5M`, which would outrank them, and every
`DISABLE_PROMPT_CACHING` name Claude Code reads set to `0`, off, whatever the person's environment or settings hold - so
a login's own hour - a Claude subscription's main conversation caches an hour by default, each write priced
at the hour's rate - is never paid for requests that come seconds apart.

The requests of one provider and one key go through one lane of the gate: at most
`agentClients.<client>.maxParallel` of them under way at once (no bound of the lane's own where
the entry says none, so that a run's `maxReasoningAgents` alone says how many work; a client that signs in with a login is one lane by its client, and two keys of one provider two
lanes, keyed by a hash of the key). The API clients enter the lane for each request they send, its input counted as
it enters (estimated, its bytes over 4); `claude-code`, whose requests the engine cannot see one by one, is held in the
lane for each launch. Beside it the API clients' optional buckets pace a lane's minute - `requestsPerMinute`,
`inputTokensPerMinute` (a request more than the bucket holds goes in alone once the bucket is empty) and
`outputTokensPerMinute` (an answer's counted once it is had), each waited out until the oldest of the minute is a
minute old - and a 429's cool-down, set by every rate limit and account limit a request or a launch meets from when the
provider says it lifts, holding what its failure covers: a model's rate limit holds that model's requests on the lane,
an account's limit every request of it, a later or longer one holding past a sooner one. The `claude-api` client's own
web search enters the lane too. A wait at the gate is said as it is waited, and the run's pause ends it; a cool-down
past the client's `maxRetryWaitSeconds` is waited by no client - an API client meets it as the limit it is, which moves
the step as a 429 naming that wait does, and a `claude-code` launch it holds is not begun, the step moved to an entry
the cool-down does not hold. Left out, the provider's answers pace
the client; the orchestrator's `maxReasoningAgents` bounds agents beside the gate, and where both are said both apply
(`help agent-clients`).

A reason step's prompt says `{skill.<name>}` where a skill's text goes, and the engine puts the
text there before the prompt is sent, on every client alike (`help skills`): the two API clients
have no skill mechanism, and the `claude` child is started with `--setting-sources user`, under
which it loads none of the worktree's. The file is Claude Code's own `SKILL.md`, unchanged - this
tool adds no key and no syntax of its own - and `<name>` is the folder's name alone: letters,
digits, `_` and `-`, a `.` between two words, so no name reaches past the place it is looked for
in - any other refused by the check and the step alike. The first place
that has the folder decides: `.harness-config/skills/<name>/` in the main checkout (the tool's own
place, tracked), `.claude/skills/<name>/` in the main checkout (the repository's Claude Code
skills), and `skills/<name>/` in the user's Claude directory (`CLAUDE_CONFIG_DIR` where it is set,
else `~/.claude`). The repository's come before the user's - Claude Code's own order is the other
way round - and a `SKILL.md` that is there and cannot be used is refused, the next place not tried
in its stead. The places are read in the main checkout, never in an agent's worktree, and each
step reads them as it starts: a run does not freeze its skills. What is put into the prompt is the
body, not the frontmatter, inside one block that names the skill, its place and the folder handed
to the step; the folder is copied whole into what the step's agent is handed, the step's own
`handed/skills/<name>/` - which the tool alone writes, through no link, and the agent reads as a root
of its own, never its work directory, which it writes - in place of any earlier copy, and
that path is what `${CLAUDE_SKILL_DIR}` becomes. A folder that holds a link, more than 500 files or more than 16 MB
is refused. The step's record names every skill it was given, each once over its attempts - its
`step.json` `skills[]`, and its stream's `sessionStarted` event - with each one's place, its
`SKILL.md`, the folder handed over, and the SHA-256 of the file and of the folder. The frontmatter's keys are each honoured, recorded or refused: `allowed-tools` is
honoured as what the skill needs, each tool it names held to the one table of Claude Code's tools
for each capability and the step's agent's - and it grants nothing; `Bash`, bare or narrowed, is
refused wherever the skill is read, for no agent runs a command line - the leg tools, `measure`,
`list_tests`, `build_leg` and `run_runner`, build, test and run what `config.json` declares; `model`, `effort`,
`context`, `agent`, `background`, `hooks` and `disallowed-tools` are refused, for text put into a prompt runs
in the step's own agent, on its model, under its policy; any other key is refused naming the keys
this tool knows. In the body `${CLAUDE_SKILL_DIR}`, `${CLAUDE_PROJECT_DIR}`,
`${CLAUDE_SESSION_ID}` (the id the step's run begins its first session as), `${CLAUDE_EFFORT}` and `\$` are replaced, a read of an argument, a command
run when the skill is loaded and the reads only a plugin has are refused each naming their line,
and a body is at most 64,000 characters after its substitutions. A skill's text is not scanned for
placeholders again: `{skill.b}` inside skill `a` is plain text. The placeholder stands in a reason
step's `prompt` and `resumePrompt` alone - refused in an agent definition's body, which is sent as
written, in any other template key and in an expression - and each skill once in a prompt. A skill
that is missing or unusable fails loud, twice: when the definition is checked (`validate-workflow`,
and the start of `run-orchestrator` and `resume-orchestrator`; exit 12, nothing started, every
problem of every prompt together, each refusal naming every place looked for it), and when the
step starts, for a file can go or change between - the step is not started, it ends `Failed` with
the same sentence and exit 12, and its `onFailure` decides what follows.

The `claude-api` client works a step through the Claude API by the loop above, every call run by
the tool runtime: each request is posted to its provider's `api` with `/v1/messages` after it,
signed with a key of the provider's (`x-api-key`), under `anthropic-version: 2026-10-21`, and its
answer streamed. It is given the run's entries - its provider, its model and, where the
configuration declares one, its own entry under `agentClients`, every key at its default where it
declares none - and never starts without the first two, or on a provider of a type but `anthropic`. A
request sends the model, the system prompt as one block, the tools - each streaming its input as it
is written - and the messages as the conversation stored them; adaptive thinking, its summary
shown; the step's effort as `output_config.effort`; old tool uses cleared by the server as the
context fills (`clear_tool_uses_20250919`, under the `context-management-2025-06-27` beta), each
clearing said in a notice; and three cache marks of the client's lifetime for
`agentClients.claude-api.cacheTtl` (`5m` or `1h`, `5m` where nothing is said) - on the system text,
covering the tools and it, the same for every step of that agent with the same tools; on the run's
repository map, where a step is pushed one (`graph: map`), the first block of the conversation's first user message, covering the tools, the
system text and the map, the same for every such step of the run that reads alike; and the top-level mark, which
moves with the conversation's last block - so a step's second request on reads the map from the
cache, and so does the first request of the run's next step of the same agent - and a budget needs
the model's price of that cache's writes too: `priceCacheWrite`, or `priceCacheWrite1h` for an hour. A
step with a fallback that can go on here sends the `fallback-credit-2026-07-01` beta, and a request
the model declines moves the step to its next model of the same provider and client - the same
request sent again with the model changed and the credit the API gave sent back as its
`fallback_credit_token`, with that request and no other, which one the API refuses is sent again
without - `Refused`
with its category only where none is left; no request carries
`fallbacks` or a `server-side-fallback-*` beta, for the engine's
fallback is the only one a step has. One key is `claude-api`'s alone: `betas`, sent beside the
tool's own, each one word and never the API's fallback's; `cacheTtl` is both Claude clients' (`claude-code`
sets its launches' cache from it); three are both API clients': `requestExtras`, an object merged into every request's body - a member it adds sent as
given, an object's members merged into the tool's own - refused where it sets what the tool sends
itself or, here, `fallbacks` or a sampling parameter (`temperature`, `top_p`, `top_k`), which
`anthropic-version 2026-10-21` refuses on every model, and free to add a tool choice or
`thinking.budget_tokens` where the step's model takes one; and `maxRetries` and
`maxRetryWaitSeconds`, the loop's tries and longest wait (6 and 300 where nothing is said). A
spend limit reached - the organization's monthly cap, a 429 whose error names
`enforced_spend_limit_reached`, or one the organization or a workspace set, a 400 that says so - is
the key's limit, every entry on that key passed over until the date the API names; a 401 is a key
refused, said and passed over for the rest of the run; a 402 the key's balance spent, every entry
on that key passed over; a 429 the model's limit on that key, waited out within those tries and the
same model's next key tried past them; a 413, a prompt too long or an answer the model's
context could hold no more of is the context exhausted (`ContextExhausted`); a 403, a 404, a 400 that
says the model needs a data retention the key's organization or workspace does not keep, or any other
400 answering a conversation's first request - a model the key's organization is not given - is a
model the provider does not serve the key, naming it; a 400 that refuses the format as more than structured outputs compile - its
grammar too large, more optional or union-typed properties than they take, or a schema too
complex - is the format refused, a first request's too, and the step goes on with its envelope in
words, as below; an overload, a server's error, a request timed out, a conflict, a network that
failed and a stream cut or ended before its message are asked again; and any other 400 fails the
step, said in the API's own words with the request it names.

The `glm` client works a step through Z.AI by the loop above, every call run by the tool runtime:
each request is posted to its provider's `api` with `/chat/completions` after it, signed with a key
of the provider's (`Authorization: Bearer`), and its answer streamed. It is given the run's entries
as the `claude-api` client is, and never starts without its provider and model, or on a provider of
a type but `zai`. A request sends the model; the system prompt as the first message and every
message as the conversation stored it - the engine's as a user message of text, an answer's calls
each answered by a tool message, in order; the tools as functions, their calls' arguments streamed
(`tool_stream`); the model's thinking on, the step's effort as `reasoning_effort` (`low`, `medium`,
`high`, `xhigh`, `max`); and `max_tokens` - no sampling parameter or tool choice of the tool's own,
which `requestExtras` may add, and no tool of Z.AI's, for the web is the harness's own. A first
message that holds the run's repository map holds it first, ahead of the step's context pack and its
task - the same bytes for every step of the run that reads alike, so the longest prefix the steps of an
agent share begins with it. Z.AI caches what a request repeats by itself
and bills no write, so a budget needs the model's input, cached-input and output prices. Each
answer's reasoning is stored with it and sent back; Z.AI leaves it out of what the model reads in
later turns unless `agentClients.glm.preserveThinking` is true (false where nothing is said), which
keeps it (`thinking.clear_thinking: false`). Z.AI clears nothing of a conversation itself, and
every request sends it whole, each answer to a call as it was; once what the model last read and
wrote - Z.AI's own count of it - reaches the model's `contextTokens`, the next request would pass
the context and is not sent: the context is exhausted (`ContextExhausted`), as where Z.AI refuses a
prompt too long, and the step's answer to a full context - its compaction among them - carries the
work on. Three keys are both API clients' -
`requestExtras`, refused where it sets what the tool sends itself, and `maxRetries` and
`maxRetryWaitSeconds`, as the `claude-api` client's above - and one is `glm`'s alone:
`preserveThinking`. A failure is read by Z.AI's code first: a key it does not take (1000, 1001,
1003, 1005) is a key refused, said and passed over for the rest of the run; an empty balance (1113)
is the key's limit, its balance spent, every entry on that key passed over; a usage limit that
names when it resets (1308, 1310, 1316, 1317, 1318, 1319, 1320, 1321) is the key's limit, every
entry on that key passed over until it resets; a rate limit (1302) is the model's limit on that
key, waited out within the tries and the same model's next key tried past them; an
overload, a network error or a call failed on its side (1305, 1234, 1200, 1230) is asked again; a
prompt too long (1261) is the context exhausted (`ContextExhausted`); content it will not answer
(1301) moves the step to its next model, `Refused` where none is left; a model unknown, an API the
key may not call or a plan without the model (1211, 1220, 1311) is a model the provider does not
serve the key; a plan that does not cover the call or has ended (1309, 1313, 1314, 1315) fails the
step. A code that list does not hold is
read by the status: a 401 is a key refused, said and passed over for the rest of the run; a 429 is
the model's limit on that key, waited out within the tries and the same model's next key tried past
them; a 413 is the context exhausted (`ContextExhausted`); a 403 or a 404 is a model the provider
does not serve the key; a
request timed out, a conflict or a server's error is asked again, and any other fails the step. An
answer Z.AI ends as sensitive moves the step to its next model, `Refused` where none is left, one
it ends for its context the context is
exhausted and one it ends for a network error is asked again; a failure Z.AI names is said in its
own words.

Where a step names an output, every client asks the agent for one envelope - `notes`, `output`,
`assumptions`, and `questions` where the step may ask and has rounds left - and the harness's own
validator holds the answer to it, whatever a client was sent. The notes are not empty, and are kept,
masked, as the step's `notes.md` beside its result; the output is read against the step's whole
schema, each problem named by its path under `$.output`, a text an `enum` or a `const` holds in
another case read as the schema spells it; each assumption is `{about, assumed, why}`; each question
is `{question, problem, tried, means, options, recommended, why, type, days, workaround}`, with at
least 2 options, no two alike, recommending one of them word for word; no text of either is empty.
A question of type `yesNo` has two options, what a yes does and what a no does, and no workaround;
`days` is what the option recommended takes a person - of a `yesNo` what the yes takes, whichever is
recommended -, 0 where it makes no work. The output is null only in a
handoff, whose notes are the handoff, or where the answer asks, and the step then ends `Asked` with its questions; an answer with
both is sent back, and so is one that asks where the step may not or has asked as often as it may,
told to write what it would have asked under assumptions. The `claude-code` client holds the answer
to the envelope by `--json-schema`; the `claude-api` client sends it as `output_config.format` on
every request, the handoff's too, each array's `minItems` above 1 and every `maxItems` moved into
the array's description in words, and every number's `minimum` and `maximum` into its own, for structured outputs take
no other - and where the API refuses
it as more than it compiles - its grammar too large, more optional or union-typed properties than it
takes - the run's later requests carry no format, and a message of the conversation says it in
words, the system prompt untouched, and every later run of that envelope on that model, in the same
session, says it in words from its first request; an answer the API ends for matching nothing of the
format (`schema_enforcement_failed`, which the models after Claude 5.5 can come to) is thrown away
and the run goes on in words the same way, that run alone; of several texts an answer held to the
format writes, the last is the answer; the `glm` client, whose wire holds no answer to a schema, says it in words in a message
of its own after the step's first, in every conversation the step begins, and asks an answer that read as no JSON again in JSON alone - no tool offered,
`response_format` a JSON object. An answer that does not read is sent back in the same conversation,
while its model has one of the step's retries left, and the step is then `InvalidOutput`. Those retries are one count for a
model: an answer sent back because it does not read, one sent back that is no better, and a launch begun anew once the
agent failed each take one, so with retries: 3 a model gives a first answer and three more at most that are no better, however they fail. An answer to one sent back gives only the
members of its output that change, each whole: one it leaves out keeps its last value, as the message
that sends it back says, on every client, and for a step taken up between two answers. An answer that reads, but that a check the
engine runs on it next finds wrong - a plan check over the items it gives, a class closure over its
record, each by that check's own rules - is sent back in the same conversation with what the check
found, for as long as each answer has fewer problems than the best before it; one that has not is sent back where the step still has one of its retries, and else, as one that gives again an output it was sent back with, is taken as given, for the check to record what is still wrong.
One that still cites a call that was never made ends the attempt as an answer that does not read, naming it, unless the check reads that itself.
An output that does not read whole is held to those checks by its members that do, and what they find goes back in that same message. A triage's answer the run cannot act on is sent back so too, told why.

`web_search` is the harness's own search, made by dssharness itself over HTTP: it asks the sources
`agentWebSearch` in `config.json` declares - search APIs that answer JSON, feeds, OpenSearch
descriptions and the harness's own index of a site's pages read through its sitemap - and never a
search engine's results page. The built-in sources (`stackoverflow`, `github-repos`,
`github-issues`, `nuget`, `npm`, `pub-dev`, `learn`, `mdn`, `wikipedia`, `hackernews`,
`readthedocs`) are entries in the same form, which `init` writes and a repository's entry of the
same name changes key by key; a new name adds a source, and `enabled: false` turns one off. None
needs a key: a source's optional `credential` comes from the `.env` slot (sent to the scheme, host
and port the source's own address writes alone) or the machine's `gh` login for its `host`
(github.com unless it says another; sent to that host or its API alone), masked and sent to the
scheme, host and port each search of that source first asks alone, where it is one of those, over
https - a lookup is sent none, and a host a document the source read names (an OpenSearch
template, what `discover` found) never one, its request refused with nothing sent - never in an
address a record holds. A reason step
picks its sources by name or tag with `search` (absent, `agentWebSearch.defaults`); each query is
held to the mask, each address a source asks to the mask and the `Web(...)` rules, each result to
every rule of the web, each source to its `perMinute` and `perDay` on the machine - one that
names no `perMinute` asked one request at a time - and the step to `maxPerStep`, a sitemap source's
index filled under the configuration's own `Web(...)` rules for every run, every page its
robots.txt allows and its `include` names, read a page at a time and searched as it grows; a limit
a source answers holds it until the time it gave, as given - one that says not for how long for the
source's own pace, doubled each time it asks so again - told and never retried, and each source
answers in its own part - every result of the page it answered, each whole; none; a limit; an
answer that changed; a failure, in its own words whole; a refusal; an index that holds no page yet, its
first being read, never told as none. `web_search`'s `page` asks each
source a later page, from 1, each a request counted against `maxPerStep`. `help web-search` lists
every kind's keys and every built-in source.

```bash
dssharness check                             # is this repository ready to start a run, and what is missing
dssharness validate-workflow                 # check every declared workflow
dssharness validate-workflow implementation  # check one
dssharness list-agent-providers              # each provider, client, tier and key, present or missing
dssharness list-agent-providers --template   # the agent sections, to paste into an existing config
dssharness export-workflow implementation --shipped --to ../mine  # the shipped one, to make your own
dssharness help workflows                    # the file, every step type and every key
dssharness help agent-clients                # providers, tiers, efforts and the key slot
dssharness help agent-tools                  # an agent's own tools, each in a sentence
dssharness help skills                       # a step's prompt names one: {skill.<name>}
dssharness help web-search                   # the web search's sources, kinds and keys
```

`export-workflow <workflow> --to <dir>` copies a workflow - its yml, every file it names and each
a schema of it takes definitions from, and no other - into `<dir>/<workflow>/`, a folder of its own
that must not be there (13 where it is):
a declared one once it holds (12 where it does not, naming each problem), byte for byte, or, with
`--shipped`, one this tool ships (`implementation`, `shard-tests`) as it ships it, which is how a
version of your own starts. A file that cannot be written ends the export in the code of a file failure the harness met (16)
and takes back what was written before it, with every folder the export made, so no folder is left with part of a workflow
in it - or the end says why it could not. A relative `<dir>` is taken from the current directory, and where that cannot be
read the export ends 16, a whole path asked for, nothing written; a whole one, with a whole `--directory`, never reads it. A
used workflow's files go where it sits under the folder, a hidden folder keeping its dot, and a
workflow that uses one outside its folder, or a remote one, is refused (13) with nothing written,
for the folder alone would name a workflow it has not got - `--from` vendors a remote one.

Of steps of one group that wait on the same steps, the one that took longest in the repository's
earlier runs starts first, where limits leave no room for them all: a run keeps how long each of its
steps worked as it ends, in `.orchestrators/.step-work.json`, by its model and effort, and the next run
reads the median of the newest 10 runs once, as it begins. A step counts where it ended `Done` on one
model at one effort. Where no run says how long one of them takes, they start in the workflow's order,
as they do where that file cannot be read, which is said and changes nothing else of the run. So do
steps two of which cannot run at once, for the second works on what the first left: they hold one tree
against each other - a build and a test in one tree, two folds, two agents' steps in one worktree - or
the remote, as a push and a pull request do, or one of them says `alone: true`.

A step may be a whole workflow: it says `use`, a path to the workflow's yml file in a folder of its
own, relative to the calling workflow's own directory, written with forward slashes and no part that
starts or ends with a space, and held inside the workflows folder once links are followed, as the
run's own workflow is, and `with`, the values
the workflow's inputs are filled with - an expression for a `value` input, a template for a
`text`, a path of the used workflow's directory for a `file`, and a single name for a `step`,
which its steps read as `{input.<name>}` whole in their `onFailure` or a handler's `then`. The
file a step is asked with may be read the same way - one whole input of the kind `file` naming its
`prompt` - so one pipeline is asked with a different prompt by each workflow that uses it, and a
step may say a `when` that reads one input of its workflow alone, its own gate, held off where a
use fills that input so - only where the use's `with` value, or the input's default, closes the
gate as written is the step free of waiting for the agent it works in, and one the use opens is
held to it as any step is. An input the use leaves to its default is read as a `with` value is,
where the use sits; a step input it fills with no name is refused where it is read, a `then` it
fills is held to what the step's name written out is, and a policy
filled with `recover` to what `recover` written out is - a reasoning step is never
recovered, and a recovery never calls itself. The used workflow runs inside the run as a group's
members do, its steps named under the use; its files are read in its own directory, its declared
outputs are the step's own once it ends - one that reads nothing, from a step its item skipped,
absent, and one that cannot be read failing the use - and a failure inside it that is given to a
recovery is taken by the nearest recovery declared around the failing step, however many uses
out, before the run's, its `onFailure` pause or stop as the run's own is. Its `with` values are
read once for each scope its steps run in - the block, each item of a `forEach`, each iteration of
a `repeat`, each raising of a handler - and kept in the use's own record, so a resume takes them
back and never reads them again over what has run since; every item's are read before any item
opens, and a value that cannot be read fails the use, saying which input and for which item, with
nothing of it opened - a step of it that runs all the same, an always step, is refused where it
reads an input, never handed the caller's. A failure policy or a `then` read from a `step` input
is filled in the scope that declares it - a group's `onFailure: '{input.failTo}'` reads the input
of the workflow that declares the group, however deep the failing step - and one that reads
nothing, or fills with no policy, is said in the step's error and its record: the failure goes
where the top level sends what nothing else decides, and a handler whose `then` cannot be read
ends failed saying why. Its steps read only its inputs, its params and its own steps - never the
caller's work item or its index, its iteration or the iteration before, or what raised a
handler of the caller, and a pull
request's `base` inside it reads no input; every fact of the caller they need comes through an
input, while the use's own keys - its `with`, `when` and `forEach`, and a repeat's `until`,
`blocking` and `leftover` - are the caller's, reading its inputs, params and work item; its `with`,
read in each item, iteration or block of it as that opens, and its `until`, `blocking` and
`leftover`, read in an iteration once it has ended, bind its own loop and find the steps they name
from the use's own place, its steps first - so a repeat that uses a workflow reads
`previous.<step>` of the used workflow's step in its `with` - while its `when` and `forEach`, read
before it opens an item or an iteration, bind the loop around it and find their steps where the
use is declared - a
recovery's steps read those of the workflow that declares the recovery, wherever the
failure it was taken for happened - so the work item, its `index`, the `iteration` and `previous` are
read only in the world of the loop that runs them: the check refuses each where the reader's own
workflow runs no such loop around it, past a use naming the caller's loop it would reach, in a
group's own `when` or `forEach` saying the group reads it before it opens an item or an iteration of
its own and a step of the group reads it, and in a
recovery's step or at the top level saying no group holding it runs one - and a `{text.<name>}` is the used workflow's own where it
declares the name, else the next one out's, else the run's. Its budget, reporter, `pushCheckpoints`
and `recommendations` are never applied, nor - unless the use says `useParentLimits: false` - its
advisor, amend, answers, limits and `codebaseGraph`, nor its `codebaseGraph` where the run's own
workflow declares one, which `validate-workflow` says beside the fingerprint of what each use
read. With `useParentLimits: false` the workflow's own settings govern its steps key by key: a key
is governed by the nearest such use around a step that declares it, in a recovery as anywhere, and
a key no such use declares stays the run's, for a use cannot widen a run's limits by declaring
nothing. Its `maxReasoningAgents`, `maxParallelProcesses` - of which a `test` step with `shards`, as a `shard-form` step,
takes one for each, of those free as it starts and at least one, and any other step that runs legs one - and
`maxOpenAgents` gate its steps as pools of their own in the place of the run's, counted across
every instance of the use (`maxOpenAgents` counts the agents at work with a worktree of their own: one whose step an
older issue stopped is paused, keeps its worktree and its conversation and is not counted, so there may be more worktrees
than the limit; its place goes first to that issue's fix, and once the issue is settled its step runs on by itself, ahead
of new work. It is a limit and orders nothing: `dependsOn` does. Before a run makes a worktree for an agent it reads the free disk:
where what git would write of the main checkout's commit - what a sparse checkout keeps of it, a Git LFS file by the size its pointer names - does not fit beside the room
other runs and builds of this machine claimed, and the `minFreeGiB` a build leaves free where `admission` is declared, the step waits, in no place of that limit, its wait saying
what is needed, what is free, who holds the rest and what frees it; it is asked again as anything of the run ends and every 15 seconds, for as long as anything of the run is at work or another run or build
of this machine holds the room, and where none is left that could free it the step fails saying so, its `onFailure` deciding); its `maxInstances` caps the step instances its steps may have, across every
instance of the use and in the place of the run's own cap for them; its `maxRetries` and
`backoffSeconds` are what its steps fall back to; its `handoffSeconds` bounds the handoff of its
paused reasoning steps; its `priority` is what its steps' legs ask the machine's dispatch queue at,
in the place of the run's; and its advisor recommends for its steps' questions in the place of the
run's - its files read in its own directory, its prompt handed the inputs the use filled and the
texts its steps see, its bar the workflow's own `texts.recommendations` where it declares one, and
each recommendation credited to it. A question of its steps is answered nearest first: the step's
own answers, the groups around it within the workflow, the workflow's own `answers`, and then the
use step's own, the caller's groups and the run's. The run's one codebase graph has one shape -
the run's own workflow's, else the one its governing uses declare - and every sync, serving and
graphify step of the run is made under it. Each key such a use applies is held to every rule the
run's own key of that name is - its limits, its `maxInstances`, its advisor, its answers, its
graph's shape - for a use cannot declare what a run could not, and two such uses that shape the
graph differently are refused where the run's own workflow declares no shape, for a run has one
graph. Its budget and its reporter are carried and not applied: the run's budget counts its steps'
spend, and the run's reporter words the run as a whole. An amend is refused there, said at
validation, for an amend is a run's own, and `preapproved` is a run's input alone, whatever the
key says. A workflow file that uses itself, directly or through others, is refused with the circle
of the files that close it, steps nest as deep as they are written, with no bound - a used
workflow's own below the step that uses it - and a resume is refused where what a used workflow brings the run
changed since it began - its steps and every part of it the run carries, compared with the rest of
the run's definition, so a comment or line endings change nothing - as the run's own definition's
would be. The fingerprint a run records of it, the digest of its parsed definition, is no part of
that: the build that began the run made it, and another build makes its own of the same words. The shipped implementation workflow uses the mechanism for itself: its item pipeline -
an item built in an agent of its own, tested, reviewed, folded and checkpointed - is one workflow,
`item-pipeline/item-pipeline.yml`, used by its rounds, by its recovery and by the workflow that
builds a way to split tests, each use handing it its prompt, its failure's name and the facts of the
run its steps read. That last one is a workflow too, `shard-tests/shard-tests.yml`, which this
workflow uses once for each way its run is missing, and the `shard-tests` workflow for the one it is
asked for.

A workflow's `maxInstances` (5000 where it says none) is the most step instances a run of it may
have. A step instance is one run of a step - one for each work item, each iteration and each visit -
and one that was skipped, or that the run never ran, counts too. The cap is asked wherever the run
is to make one: a step drawn, a loop's items or its next iteration, the visits an ending's handlers
make, the steps a `then` or the recovery sends the run back over, a visit of the recovery, a triage,
the step that plans an amended request and each work item its plan adds. What is opened anew is asked
for with every step declared in it, and what one ending makes is asked for together - a handler that is
a `forEach` or a `repeat` for its visit alone, its items and iterations as each opens; where it would
pass the cap none of it is made: the step or the group fails (13), saying how many it would bring the
run to, and its handlers and its `onFailure` decide as they do any failure. A step that is passed by
is never refused, so a run at its cap still ends, and a retry or a resume takes no run past it. A step
or a handler whose `when` cannot be read is recorded failed for that (12) and counts, and is never
refused: its `when` is read before the cap is asked, and it fails for its `when` alone - where its
making passed the cap, a new attempt of it, a retry or a resume, is refused again while the run holds
more than the cap allows.

A use may name a workflow beyond the repository: `owner/repo/path/workflow.yml@ref`, as GitHub
Actions spells `uses` - a repository's name may be dotted, as an organisation's `.github` is - or
the same under a GitHub Enterprise host the configuration names, `host/owner/repo/path/workflow.yml@ref`.
The ref is held to git's own rules for a ref's name and
resolved at the run's start through the repository's own refs, every branch and tag listed by git itself in one call (`git ls-remote`): its tag, an annotated one peeled through each tag object it names, however many, to the commit, or its branch where the pin allows one. The repository is fetched by git into a directory of the fetch's own as a partial clone of commits and tag objects alone - the one ref a tag or a branch names, at its tip, or every branch and tag with their history where a SHA is to be proved. A full commit SHA is its own commit, and is fetched only once git's own walk over every branch and tag of the repository (`for-each-ref --contains`) finds one that reaches it: GitHub serves
a commit of any fork under the repository's own name, and one that is not the repository's own is
refused. The commit's tree is asked for by its id with no blob and read whole at the workflow's
directory, and the whole is refused with
nothing cached where the directory holds a symbolic link or a submodule, or
a path that is rooted, holds `..`, `\`, `:` or a control character, or is another's where case is
folded, or where the file the use names is not in it; every blob of the directory comes in one
transfer, asked for by its id with nothing checked out, and is checked
against the hash the tree gives of it, of any number of files and any size, each transfer told
every five minutes while it lasts. It is kept in
the workflow cache, `workflow-cache/` under this user's own directory for this tool, named the first
time a remote use needs it: each blob as its bytes at `blobs/<first 2 hex>/<remaining 38 hex>`, one
entry per repository, commit and directory, held to its key as it is read, and each ref's newest
resolution with its time; every blob is hashed again as it is read, so a blob changed on disk is
refused and its directory fetched again, and a use is recorded with the look that its entry is
still there, so one a pruning removed as it was read is fetched again. A second run of a pinned SHA
reads the cache with no network, a tag needs one call to resolve at each run's start, and a run
records each use's resolution: a resume uses the recorded commit and never resolves again, so a tag
or branch that moved since changes no run already started, and only a change to what a local file
says refuses it as before. A run keeps every file of the remote workflows it began with beside its
frozen definition, in `remote-workflows/` of its own directory, as the check that let it start
proved, read and hashed them, and its steps read them there as it runs, as the check a resume goes
through reads them there first - the cache, and then the forge, asked only for a use the copy does
not hold whole: neither a pruning of the cache, the network not being there, nor a tag deleted or a
branch pushed over since takes a file from a run that started or refuses it, and each session's
start keeps again what the run's copy does not hold whole. A
remote workflow is trusted by configuration alone: `workflowSources.allow` names the owners and
repositories a use may name - empty by default, so a remote use is refused until the repository
allows its owner - `workflowSources.hosts` names each GitHub Enterprise host with its one
credential, `"credential": {"from": "env", "name": "<VARIABLE>"}`, handed to git in its environment
with every helper git's configuration names cleared, and none of the machine's - a host with none,
or whose variable is not set, is refused before anything is asked of it - while github.com is
reached with the helpers git's configuration names, the machine's own login; `pin` holds the refs to a tag
or a full commit SHA (`tag-or-commit`, the default; `commit` refuses tags too; `any` allows a
branch, warned of wherever one is resolved, for a branch moves), and `offline` says what happens
where the network keeps the forge from being reached: `refuse` (the default) or `last-resolved`, the
cache's newest resolution of the ref standing in, held to the pin as the forge's own answer is - a
ref the cache last resolved as a branch is refused where the pin is not `any` - and warned of where
it does. A forge that answered - refusing the credential, or naming a repository or ref that is not
there - is refused with what git said, and nothing stands in for it. A refusal of what the source
is - not allowed, a host or credential not named, a ref the pin refuses or that is not the
repository's own, a file the directory does not hold, a forge that answered and refused - is the
definition's problem, said with the use (`validate-workflow` ends 12, a run is not started); a fetch
that could not run keeps its own code: the forge not reached with nothing standing in (20, git
saying it made no connection), git failing otherwise or answering what does not read (20), the
scratch directory its clone is made in that could not be made (16), a file of the workflow cache
the disk would not give or write (16), and the workflow cache that could not be named, or a record
of whose own does not read as it writes it (21). Its files resolve against its cache
entry as a local workflow's do against its directory, a relative use inside it resolves inside the
same entry - one that leaves the entry is refused - and a local use never resolves under the
workflows folder's `remote/`, which is the cache's own reserved place, as no workflow is named
`remote`. A remote workflow's schemas are held to the subset of JSON Schema the engine reads, as a
local one's are. A command that runs under an agent - told by the one rule `run-side-task` is told
by, `DSSHARNESS_UNDER_AGENT` or a process of this tool's above it in the process tree, one whose
tree cannot be read taken as no person's, so a command any process of this tool's starts (a leg's,
a check's or a machine step's as much) is taken for an agent's - never reaches the forge nor writes
the cache: `validate-workflow` and `export-workflow` there read the cache alone, and a use the cache
does not hold whole is refused saying what made the command an agent's - the mark, the process of
this tool's by its name and id, or why the tree could not be read - and that a person fills the
cache from a shell of their own, which no process of this tool's started and which carries no
`DSSHARNESS_UNDER_AGENT`, with `dssharness validate-workflow` or `dssharness export-workflow --from`;
a record or a blob of the cache's that the disk would not give is a file failure the harness met
there too (16), and a record that does not read as the cache writes it the cache's own failure (21).

`export-workflow --from <source> --to <dir>` vendors a remote workflow into the repository at its
resolved commit - a workflow named beside it, `--shipped`, or a `--from` that names no remote
workflow, is a usage error (10), and a folder that is there already is refused (13) before anything
is fetched: every file of its directory, byte for byte, and `source.md`, a note of where it came
from and, where that is worth a word, how the commit came about - the cache's last resolution
standing in, or a branch, which moves - a directory holding a `source.md` of its own refused (13) -
so a team can review what is written and use it as `./`. `validate-workflow` names the workflow
cache's directory on the line it ends on wherever it went to resolve a remote use, whether the
workflows hold or not, and `export-workflow --from` on its own, a refusal after the fetch saying
what it fetched is kept there; both name it in `--json`, as `cache`, on every exit.
`workflow-cache list` says each entry the cache holds - where it came from, its commit, its files
and bytes, when it was fetched and last used, and the refs whose newest resolution it is - and
every file of the cache's own that does not read as it writes it, ending incomplete (21) where one
does not. What an entry's line says of its blobs tells one that is not there, which a use fetches
again, from one that could not be looked at, which may be there: each kind counted by itself, the
first of the second named with why. `workflow-cache prune --unused-days N`, the days required, 0 or more -
any number, those reaching back past the clock's start putting the cut-off there - removes the
entries no run used and none was fetched for N days, the resolutions that named
them, and the blobs no entry left holds - every blob an entry it keeps holds kept, and no blob
removed at all while a file of the cache's own does not read; a file it could not remove, or one
that does not read, is said: the pruning ends in the code of a file failure the harness met (16)
where a file could not be removed, and incomplete (21) where only one of its own does not read. A
record of the cache's, or a listing of it, the disk would not give ends either in the code of a file failure the harness
met (16). A pruning that meets one, or a lock it cannot open, once it has removed or met anything
still says what it removed, what it could not and what did not read, and ends in the code of what
stopped it, its words said too (`stopped` in `--json`). Both name the cache's
directory, in text and in `--json`. Every record of an entry, a use or a resolution, and every removal a pruning makes, is
made under one lock, held for one record or one batch of blobs at a time - a fetch's blobs are
written before its entry, outside it, and the entry only once every blob it names is there - so a
pruning never takes a blob an entry holds and never holds a fetch off for longer than a moment; a
wait for the lock lasts while the process holding it lives, told after five seconds and then every five minutes, and a lock
that could not be opened ends a fetch, which writes the cache, in the code its opening gives, never
said as a problem of the use's, while a use the cache already holds is warned of, its date and
resolution unkept, and the use stands; a cache that could not be named ends
incomplete (21), as a record of its own that does not read as it writes it does where nothing is
fetched over it; a file of it the disk would not give or write ends in the code of a file failure
the harness met (16), save the record of a use the cache already holds, which is warned of as the
lock is, its date and resolution unkept, and the use stands.

This build checks workflow definitions - the shape of every key, every step, input, param and
output an expression, a template or a prompt names, every path typed by the schema or the built-in
output that holds it - a used workflow's declared output by what its `from` yields, a block's gathered list by what each
member's output holds of that name, a use among them by the output it declares, uses of a loop each given back what another
held the iteration before by what any of them takes from elsewhere - every operator and every key held to what it takes (a `when` a boolean, a
`forEach` a list), a placeholder's operators among them, each placeholder typed whole as its fill reads it (all its braces
hold, `||` an operator there as in any expression and a single `|` refused), every file the definition points at, and every schema a step names held to the
subset of JSON Schema the engine reads, so no run starts over a schema no answer could be held to -
and refuses (12) naming each
problem, without running anything, as a `config.json` that does not hold is refused. A
`config.json` that declares no workflow has nothing to check and is refused (13), saying how to
declare the implementation one. It holds a definition to the configuration too: a `run` step whose
runner, or a runner its run checks name, writes the tree (`writesTree`) names with `in` the
create-agent step whose worktree it works in; a workflow with a `test` step whose shards nothing
says how to split has a `shard-form` step, which keeps a way once it is built - the problem names
the legs, and the step to add, as the shipped workflow has it; the agents a run makes, `a` and a
number up to the `maxInstances` that govern the steps making one - the workflow's own, and that of a
use that declares one for its steps, together - fit `worktrees.maxNameLength` where the repository
sets one, and the path budget of their worktrees in every case; and a commit step gives a value for every
variable `commit.template` requires and none for one it does not declare - with no template, a
`message` and no `variables`. A repeat in a visit of a group around it that stands no more - its
failure still to be decided, or a redirect to take it out - is not taken into its next iteration:
where its `until` reads false, or its `blocking` holds past its rounds, it ends as it stands, leaving,
at its iteration's end or at its deciding step, with no bound's question asked, and the run says why;
work a plan update owes it waits until that visit stands. A group that had failed, its failure passed over, handled or
skipped by a person, is in progress again for such work, and goes on with what its failure cut short: each step of it never run - because the
group had failed before it started, or because a step it depends on had - runs, once, where nothing it depends on blocks it
still, so whether a step runs never depends on the moment another failed; what had finished stays finished. A round of work
items that failure left unopened opens with its own items and those the update adds. A repeat that says `decideAfter` names a step of each iteration the
loop decides at, instead of at the iteration's end: where that step's newest visit ends done, the
loop's `until`, `blocking` and bound are read there, on the iteration as it then stands, and the
decision is kept in the iteration's own record with that visit - a resume never reads it again
over what has run since, and a later visit of the step in the same iteration is decided anew.
It decides once that step's ending is settled: while a raise of its handlers is left to the resume by
a pause, or a handler of it at its bound asks, nothing is decided and nothing more of the iteration
starts, save the step a plan update raises there, which plans that update - for a `fail` there fails the step.
What follows that step starts only where the loop goes on: a loop that asks at its bound there
holds all the rest of the iteration on its question until the answer, or, where that question was
withdrawn for a plan update, until that step has decided anew - a handler its deciding
step's ending raised among it waits on the answer, not started, a group one drawing none of its
steps - and the answer has it go on with the loop or end with the iteration; a loop that ends
there withdraws what of the iteration has not started - a handler its deciding step's ending raised among it, a group
one with all its steps - save its always steps, which run after the iteration's end as after any
iteration's, and the step a plan update raised in it, which plans that update - waits for what is
in flight, and leaves what its deciding step found, none of it acted on; at its bound, work a plan update owes the loop has its iteration added first, as at an
iteration's end; and work an update owes the loop carries it past what it decided there - a loop
that ended at its decision runs again for it, as one that ended at an iteration's end does, and
one that asked at its bound has the question withdrawn for the iteration added and goes on. A
plan update planned in the iteration withdraws that question too where its `then` runs the
deciding step again: the decision stands meanwhile, and the question is asked again where the
update is given up, or a person's `no` gives the redirect up, before that step has run. A
resume makes what followed from a decision where the session that read it ended before it had.
Where that step ends any other way - skipped, failed and passed over, never run - nothing is
decided there, and the iteration's end reads them as for a loop that names no deciding step. Its
`until`, `blocking` and `leftover` read of the iteration only the deciding step and the steps it
waits for, and every other step of the iteration runs before it or after it. The shipped review
loop decides at its `route`, where the review's findings are routed, so its last rework is always
reviewed and its leftover is what its last routing left - the rework and the home audits alike.
What only a prompt reads stands where its agent is asked it:
`{recommendations}` in a reason step's prompt and the advisor's - the bar the repository wrote,
read live each time it is given - `{text.<name>}` beside it, a workflow's texts, and
`{question.*}` in the advisor's
alone, `{status.*}` in the reporter's two - `{status.question}` in its `askPrompt` alone -
`{update.*}` in the prompts of the step that plans an update and of the steps of its scope, and
`{piece.*}` in a step of the work-item group; the advisor's and the reporter's prompts read no step
by name - the advisor's is given the question, the inputs, the bar, the texts and the run's own (`run.<name>`) alone, and
the reporter's two the status alone, so a param, a run fact or any other name in them is refused - and a pull request's `body`, which the engine fills and no agent reads, reads what a
template key reads and no skill. A question gives only the texts the engine names (`step`, `kind`,
`problem`, `answers`, `record`), and so do the status (`facts`, `question`, `records`), a plan
update (`cause`, `since`, `work`) and a piece (`kind`, `changed`, `keep`, `undo`, `instead`,
`cause`, `before`); the bar is one text, and so is each run fact (`{worktree}`, `{os}` and the
rest), which a template reads and an expression does not. The engine starts and drives a run of a workflow
(`run-orchestrator`, `dssharness help orchestrators`), from the main checkout's HEAD on a branch of its own: a start is
refused where HEAD is detached, where the checkout is on the branch the run's pull request goes to, where a merge is under
way and where changes are staged - the staged paths named as the line has room for them, every one
in the --json document's `named.staged`. Twenty-four steps are served so far: `orient`, which reads what the repository is and has once
(its branch and the pull request's base branch, the commit the run started on, a remote and whether its address names a
repository on a forge - a path on this machine, a `file://` address or a path on an ssh server takes a push and has no
pull requests or CI, so the shipped flow opens its pull request and waits on CI only on a forge - legs and how each tests,
each way to split tests that its workflow's `test` steps need for their `shards` and nothing gives (`unsharded`), anchors, CI, mutation arms, what is dirty, the open agents and who holds the tree); `graphify-codebase`, which syncs the run's one map
of the repository - every file a node, whatever its size - each read by position, never as one
string of it - each declaration a language's implementation reads with its lines, its whole header and
the whole first sentence the code writes of itself (C# bound by its compiler - the compiler of the SDK the tree's build runs, as dotnet resolves it from the tree's root by the nearest global.json, its roll-forward and the folders its sdk.paths names - its folder the one dotnet --info's Base Path names -, that SDK's own Microsoft.CodeAnalysis loaded once a run beside the graph's C# code - again as an assembly it reads moves -, never the compiler the tool ships with nor a language version guessed, its index naming the SDK and the compiler's version, its C# and Razor files and its project files' Using names read by that same compiler, and a tree whose SDK cannot be named, whose compiler cannot be loaded, lacks what the binding calls of it or reads a collection expression's with otherwise than the binding does, read and bound by nothing, one outcome however each file was read or bound before - every C# and Razor file of it, one bound before, one bound to nothing and generated code kept out alike, unreadable with why, naming the SDK and what it lacks, and its Using names untold, a project whose own build runs another SDK compiled and bound by that SDK's compiler, a reference between the two linked to the declaration it names - one no source of the tree declares, as a generator's, to none, marked unplaced naming its project and not read through - and each file of a build that references a project the other binds, and gives the metadata of, marked bound in part - each project's compilation - a file-based app's (a .cs with a #: line, or that begins with #!) as a project file's - made from the compiler command line its build tool gives - by a design-time build that makes nothing in the tree that MSBuild's and the SDK's targets make, its intermediate files, its output folder and its documentation file's folder below the graph's own place - a target or a folder to make of a project's own, and a property its build tool's response files set, make what they name, as in its build -, restored first where the assets file its build names is not there or its restore's own no-op check does not hold - the dependency graph that restore wrote is not the one the project gives now, where each takes its packages from aside, a props or targets file it writes for the build is gone, or a package file it expects is gone - from the repository's own NuGet configuration where it names one, from the machine's packages alone, offline, where it names none, and none run where the folder it would take them from alone cannot be told, its doubt saying the command, where, and why -, a project it cannot bind or a resolver that fails bound to nothing with why and asked again at the next sync - named once by every ask of what changes affect, choosing no test -, every reference linked to what the compiler binds it to and nothing by a name - a source the listing does not hold, what a build or a generator wrote wherever it wrote it, reached through, code no source declares counted external, and a declaration the graph holds no node of a doubt, never external -, a call that finds or makes declarations by reflection and one of a library's scanner - FluentValidation's, MediatR's, AutoMapper's, Scrutor's - a mark at the declaration that makes it, by the member the compiler binds the call to, and what it finds as it runs no link, the other languages by the names their code writes until each has a resolver of its own - MSBuild's projects and solutions,
C and C++ through a structural scanner that reads every branch of a conditional, with the tests of GoogleTest, Catch2, doctest and Boost.Test, every name bound by the installed clang, LLVM's 21 or a later one with its libclang (Ubuntu 24.04's own clang 18, Visual Studio 2022's and Xcode 16.4's are too old, which is said with what to install, and every test then runs), with the options the build compiles each source with - in a worktree with no build yet the main checkout's, where that is configured from the same files -, never by a name alike, a source that is neither UTF-8 nor UTF-16 read in the one character set the builds name, and where they name none or several not read, so that a change of it runs every test, a file no build compiles said so and linked by nothing, Dart through the same scanner - a library and its parts one scope, its private names its own - with every name bound by the analyzer of the project's own Dart SDK (the Flutter FVM pins, the one its packages were resolved with, or the one on the PATH), never by a name alike, nothing fetched and nothing of the project run, a package `dart pub get` or `flutter pub get` never resolved here said so and linked by nothing - and each Dart package's `pubspec.yaml` with the root its `package:` imports resolve through, JavaScript and TypeScript through it too - a module one scope, what it does not export its own, its imports by the forms ESM, CommonJS and TypeScript write, each tried as Node and TypeScript try a path, JSX's components, a Backbone type's and a prototype's members, what an AMD module's factory and a wrapper declare, an Angular component's metadata and a test framework's tests - and each name of theirs linked to what the TypeScript installed for their project binds it to, through the server it ships and the `tsconfig.json` or `jsconfig.json` it finds, never by its spelling: what it finds no type or no file of is said and linked to nothing, a package of the repository it finds in a build's output or, from a worktree, in the main checkout is bound to the tree's own source, or said where nothing tells which that is, a call of the project's own test function is a test where it leads to a framework's, a file only one other `tsconfig.*.json` includes is bound by that one and one none or several do by none (every test of its project running where it holds a test), no plugin is loaded, and a project with no TypeScript installed, or with one before 6, has none of its files linked and every test of it run, saying how to install it (`node` runs version 6) - with each `package.json`, `tsconfig.json` and `jsconfig.json` and the roots their bare imports resolve through, PHP through it too - its code between its tags, each namespace a scope, every name written out by its `use` declarations, a call bound by what PHP's own rules, the declared types and the class an `instanceof` proves say it reaches and every other one bound to nothing, by this tool and no compiler, since PHP binds as it runs, the files it includes, PHPUnit's and Pest's tests - with each `composer.json`, Python through it too, bound by the type checker the project itself has, mypy or pyright - its blocks made by indentation, each class a type, each function and each assigned name a member, a bare import tried by the package layout from above the file's package and under its roots - `src/` among them, and those each `pyproject.toml`, `setup.cfg` and pytest's own configuration (`pytest.ini`, `tox.ini`, `pytest.toml`) names - what a module's top imports its importers' too, a `*` import the names a module publishes, each decorator a call of what it names, the tests pytest and unittest collect - by the `python_files`, `python_classes` and `python_functions` of every configuration of pytest's above a file a run may take, and a `TestCase` subclass wherever it is declared - and the fixtures as pytest finds them, style sheets through it too - CSS, SCSS, Sass's indented syntax and Less, each selector's parts a rule, a suffix an `&` writes onto a list of selectors one node however deep the lists nest, its variables, mixins, functions, keyframes and font faces, each name looked for nearest first, its imports tried as Sass and Less try a path, and a CSS module's classes its own, bound to the scripts that import it - markup through one reader of AngleSharp's tokenizer - an HTML page's sections, custom elements, local files and inline scripts and styles, the names of its own code marked and linked to nothing, for no `tsconfig.json` compiles a page, an Angular template's pipes, and the component that names it its template, its own code marked alike, a page another template engine writes (Jinja's, Handlebars') marked so its sites are searched by text, a Vue component's template, script and styles, every name of them linked to what the project's own TypeScript binds it to in the text the project's own Vue tools make of it (`@vue/language-core`, which `vue-tsc` brings, from version 3.2 on, with TypeScript 6, the last that Node loads) - with none installed its components are linked to nothing and every test of the project runs, saying how to install them - and Razor's views and Blazor's components, bound by that same compiler over what the SDK's Razor generator writes of them - data files of JSON, YAML and XML, each key a node joined to the C# that reads it, Markdown's headings and links; every other file by its name and size), and the edges between them, each saying how sure it is - what reads a file among them, by its path, its folder, a glob or the name it is embedded by, what a project takes in, and what a document or a data file refers to - under the run's
`graph/` - the credential slots, the tool's own state and the workflows' own files (`.harness-config/workflows`, the
prompts every step is given already) never in it - reading again only the files whose content, reader, reader's version or languages changed and those it could not read, and starting a run's first
graph from the newest graph of the repository, another run's, a side-task's or the main checkout's own, never a run's being deleted - or, with `in`, the view of that agent's worktree, held against the main checkout's
graph as an overlay of what the worktree holds otherwise, so no file is read whose extract either made; the engine syncs
on its own too, under the claim its step holds - a reason step's view where it starts, and a class-closure check's, the main checkout's by every path
the run's folds changed that it has not taken yet and every path a commit changed since its last sync, a worktree's after a refresh or a rebase moved it, and a view dropped
once its agent is no longer live - and a sync of its own that fails is said, owed until one goes through, and never
fails the step; a sync after an agent's write that cannot be made leaves the write standing and is told to the run; each
failed sync of a view is a line of the graph's sync log naming what the view owes - its whole tree for a whole sync -
and every ask of what a work item's changes affect over that view says what it owes until a sync of it takes
it: a path by a sync by paths that took it, a check of the file there that an answer of the graph made, or a whole sync,
which the whole tree waits for (`dssharness help
codebase-graph`; the workflow's `codebaseGraph` shapes it, an `include` of it that takes no file said among the step's
`notes`);
`validate-plan`, the machine's check of a plan's
work items - each declaring the classes of the decisions it changes or saying in `noClass` why it decides none, the
classes held to what the tree and the item's own paths say: one id to a class in a plan, each home and each site a path
inside the tree as a path an item reuses is, the home among the item's own paths and there in the tree where it exists,
a site marked `home` exactly where it is the home by its path and symbol, every other site - which changes, reading the
home or deleted - the item's too, more than one site consolidated at the home, each class giving the searches that found its
sites, its universe answering each axis in one of the two ways an axis is answered - values with where they are
declared and no why, or no value with why and nothing declared - and holding no count of its cells, its size the counts
of the values of its axes that apply as factors (kinds 2 x tiers 3), the plan's schema holding in the step that answers
it that it answers every axis, in the one shape of an axis, and refusing a `cells` it does not name - and one home
belonging to one item, two classes of
one item sharing one as they may - and, where its `items` read the output of a reason step of its own scope (by the
step's name, through `latest` of the work that step goes on with, or through `previous` in the iteration after), the
same rules, with what it would be handed then, hold that step's answer as it is given, and what they find goes back to
the agent in its own conversation until it answers clean or gives again what it was sent back with: a problem the
planner can put right costs no planning iteration, and the check, run after it as before, records and gates what is
still wrong; `create-agent`, which makes the agent the engine named for it (`a<N>`, never twice) for the model its
first reason step runs on (where none works in it, the default tier's, or, where there is none, that of the first
reason step of its workflow that names its definition), both recorded before the agent is made so a step run again
asks for the same one;
`reason`, which works the step's agent - the one its `in` names or the work it goes on with (`resume`), or, where it
names neither, the engine's own read-only agent, made before the step runs and deleted once no step can go on with its
work, and at the latest once the run's records say it is done (one whose tree then holds a commit or an uncommitted
file is kept, and named among what the end leaves for a person, with why and the command that deletes it; a run that
failed, paused or was stopped keeps each), its tree removed and nothing folded - a tree of its own, made as every agent's is, which the start of every step
that works as it (each attempt of its first, and of each that goes on with its work) brings to the main checkout's HEAD
then - or to the commit the step's `commit` names, a template filled as the step starts (`'{orient.startCommit}'`, the
commit the run began on, for the shipped flow's triage of a pre-existing issue), whose value names a commit of the
repository or fails the step with nothing changed, and which a step that writes or works in an agent's worktree is
refused - whatever it wrote there before discarded, so the step reads exactly what that commit holds, starts in it, and
may write it and its work directory, never folded, and is served the codebase graph's view of that tree; an answer
that goes on with an attempt finds the tree as the attempt left it, unless another step working as the agent brought
it elsewhere while the attempt waited, or nothing tells who it was last brought for: it is then brought there again as
the attempt goes on, and its agent told that what it wrote there is gone; no two steps work in one agent's tree at
once, for a reason step holds write on the tree of the agent it works in whatever its access, and an advice of the
run's advisor holds the tree it works in while it runs - of two that go on with one step's work, two visits of one
that goes on with its own among them, the second starts once the first has ended, or waits on a question with no
advice on it still running, for a step that waits holds nothing (the recovery's visits go on with one another's work
only for the same failure or issue: a visit for another issue diagnoses in an agent of its own, beside it): the step's model resolved with its agent definition
below its own and its order built as
entries of a model and one of its provider's keys, each entry's credential read from the slot; its prompt file read
and filled where the step starts, each skill it names looked up again and the folder handed over in the agent's work
directory; the work it goes on with rendered as its continuation record, and its going on by the client's kind - the
stored conversation handed where the client goes on with one, a new launch rendered where it does not; and its answer,
held to the schema its `outputs` names, the step's output - a schema in the subset the engine reads, which
`validate-workflow` and a run's start refuse otherwise (exit 12), each problem naming the file, the step and the place
in the schema that says it, and which the step's start holds it to again before any client is asked; a schema may share
a definition with the schema files beside it, a `$ref` of the form `plan.schema.json#/$defs/workItem` naming one, and
where the schema is read - the check, a run, a path typed by it - the definition is taken into the schema's own
`$defs`, so the shipped plan, self-audit and diagnosis schemas hold one work-item definition between them; and where
the repository declares legs, a step whose agent runs (its capabilities hold `run`) is given the leg tools on every
client - a side-task's agent alike, over the main tree - and first the `measure` tool: one call takes a leg, the
`tests` to run (each exactly as `list_tests` gives it, a unit's name or a test's, never a runner's filter: a
test's runs that test alone where the leg's runner can be given one, else the unit that holds it; and every test of the leg where it names none) and the cell of a universe being measured,
runs those tests of that leg, built as its own configuration declares, through the test service as a `test` step's
legs are run - in the agent's worktree where it has one (an agent that only reads measures
its own tree, at the main checkout's HEAD or the commit its step names), in a local copy of the main tree where it does
not, under the agents'
isolation and the step's own record of what its legs start - and answers what
they showed, each test named judged by how it came out itself, as its reports say: `passed` where the leg passed and
each test named ran, `failed` where its build failed or a test named came out red (a unit's name red where a test of it
is; any test of the leg where it names none), and `unmeasured` with why for anything else (a leg refused by another run's lock, skipped, stopped, a
name the leg's listing does not hold or one whose tests its runner runs none of - each such name said once, in `detail`
as the leg's line says it, the `reason` naming `list_tests` - a leg that passed where a test named did not run, its reports saying it skipped or disabled, or where
no report names it, each such name said, a leg whose reports name none of the tests named red - each that passed, did not run or
no report names said, with the tests they name red and its `red` entry - a leg whose runner takes no tests by name -
refused before the build where its test command is known then, nothing run, with the `reason` alone (no `verdict`, no
`red` entry), and failed with its `red` entry, for it ran none of what it was asked, only where that is met after the
build - a leg that failed because it could not list its tests to find those named, with its `red` entry, a leg not
declared), the verdict spelt as the ledger spells it, a failed leg's `red` entry as a leg step hands it (the phase,
the digest of what it printed with the lines it does not hold, its log by its path where the agent may open it, else
by the id `read_result` gives it by - a log its roots do not hold among them - or by nothing where its policy keeps
it from the log, its last lines told beside the digest all the same - as where the log, named, does not read - all the lines of a log no longer than they are - and an item of the root's rows given whole, with the log's
lines it was read from where it names them, or why not, by `read_result` with the item and the id the entry gives once: its `log`,
where that is an id, else its `read`, beside a digest whose log is a path or is not named) and the
same entry of a leg that neither passed nor failed as `unpassed`, with the
run's directory and the call's own records (`measures/<call id>/` of the step's directory: the ledger, and what the
call answered, which is what the `class-closure` check reads of what it measured); the call is a tool call of the
step's stored stream, cited by a closure record by the number its answer gives (`call`), as each search is by its own: a
step that answers a schema writes the number alone, and the harness fills in what the call asked and found. Beside it, `list_tests`
lists a leg's tests: the
leg built as a `measure` call builds it and its runner asked for what it lists of that build through the test service,
none of its tests run - on a host's leg, by the host - each unit answered with the names its tests are listed by and,
as `off`, those its runner runs none of (skipped or disabled, or run only where that is asked for), a
member and a name to a line so a page of a long listing holds each name whole, and a leg whose runner no shard strategy
lists, or whose build or listing failed, answered why, a failed build's or listing's `red` entry as `measure` gives it, its records in
`listings/<call id>/` of the step's directory. A leg the run listed on a tree that held the same - the same commit, with
the same changes - is answered from that listing and nothing is built, two calls at once making it once; and a call that
gives a `name`, or part of one, is answered the units and tests that hold it alone. Beside them, `build_leg` builds the legs a call names
as a `build` step builds them, and - where the repository declares runners - `run_runner` runs one as a `run` step
runs it, on the legs and with the values of its action's inputs the call gives, never a command of the agent's - a
leg among the runner's own where it names them, a value only for an input that declares a `kind`, held to that kind -
each path asked of the agent's own policy as its input's `access` says - and no value standing in for one the
runner's `.env` or secrets supply; where a value may stand is the action file's to say as it is read
(`help runners`), so no line is read again for an agent's value; a step's `workingDirectory`
filled in to an absolute path or one climbing out with `..` is refused whoever gave the value;
what a runner reaches is the same whoever starts it, its `.env`, its secrets and the network as the isolation leaves
it. A workflow's own `run` step is held so too for each of its `inputs` whose template reads what an agent may have
produced - a step's output, a work item over one, a used workflow's input filled from one, the run's record of affected
tests or its texts - each path such a value names held to the places an agent's own call's are, in the tree the step's
legs run in (inside the tree is not enough) - and as a person's `--input` for one that reads only the run's inputs,
params, name, standing and counts, its later `filterFrom` (`run.laterFilterFrom`) and its own facts
(`help runners`). A runner that writes the tree
(`writesTree`, as the configuration the legs run with declares it) runs in the agent's tree itself, and is refused
where the agent writes no file, where its step's `writes` narrow what it writes, and where it has no tree of its own.
Each answers what a leg
step of the same work answers, with the run's own summary and the isolation it ran under, its records in
`builds/<call id>/` or `runner-runs/<call id>/` of the step's directory; every leg tool's call asks the machine's queue at
the run's priority - a side-task's at the least, for it belongs to no run, its legs holding the main tree's write lock
once each that works in it is admitted, for its work, never while it waits for its slot - runs nothing where
`agentPolicy.isolation` is `required` and this machine has none, refuses a call holding a secret of the run or
selecting a leg that acts on another worktree (`worktree` in its configuration), which no check looked at, and runs
nothing while the agent's tree's `.harness-config` differs from its HEAD - an action file the agent wrote there, a
configuration it changed - answering with each file to commit or revert, for each reads that directory as HEAD holds
it: each path of it a `run_runner` call's step or a test leg's runner starts, starts in or names - whole, begun by a
directory's name inside a word, or relative to where a step that starts in the tree starts, as one that starts in that
directory reads it there by itself - and each a runner's or its step's `env` value, a test leg's `env` value, a value
of the leg's host's `env` still as configured (handed to its build, its test leg's runner and its runner's steps alike)
or a CMake toolchain's file names, is read as that
commit holds it, an input's value as it is given, every other word - an address, an option, a path anywhere else -
exactly as written, a place the tool writes or keeps there (`{stepBuild}` and its siblings, a run's records, a test
leg's results) as the tree's - and one a link of the commit leads a path to, as the place that link leads to in the
tree - and a build's other words, which take no name in braces, as they name the tree; a commit whose `config.json` the reader refuses,
that holds none, or that holds it as a link, refuses the call, naming the commit's file (a link in its own words), and at
the offer every runner with an action; and a
refusal of what was read from the commit names the commit's file as `<commit>:<path>`, never the run's copy of it - one
for each address of that directory - a digest of what it holds and of the build of the tool that writes it
(`CommittedHarness.AddressOf`) - kept in the run's own place (`committed/<digest>`), written once and
read by every call whose commit holds it, so a build is handed one path while the directory is unchanged, its
files read-only, so no one edits it, and handed to no step - read by the tool, and by a build it hands a CMake
toolchain's file or a value of its host's `env` there; a step or a test leg's runner whose program, start,
word or env value lies in that directory started at, in and handed a copy of its own for the call, made from what the commit wrote, in
the call's records, so no call's writes there reach another's. The leg
steps `build`, `test`, `run` and `check-mutations`, which run their legs as the commands do, in the worktree of the agent
they name with `in` or in the main checkout, each leg's verdict read on its own and its red legs answered alone - a leg
that failed with the phase that did not pass, what it printed digested and said for a model (`digest`, its root: the
counts, the first error whole by its id with its stack and its log range, and one short row for every other item the digest holds -
each diagnostic, each failure and each line no parser held, none left out - its id (`d1`, `f1`, `u1`), its kind, its
one line and its log range, each fact once - a row's line says no kind again, the first's message is its own member -
a count of none and an empty list left out - so every line reaches a model once, the
entry whole in the prompt that reads it), the raw lines beside it
(`tail`: none where the digest holds a typed error or failure and the phase's log is one read away, for it says the
lines no parser held itself; the phase's last lines whole otherwise - it holds none, no log of the phase is on this
machine, or the log, named, does not open or read - the digest saying only those the tail does not; and the whole log alone, with no digest, where the digest was
read from that log alone and the root - alone or beside the tail - would cost a model more than the whole log does, never
in the place of a digest that holds what the log does not: an item of a results file, of another shard or of the forge's
own), beside a digest the id a conversation
handed the entry - a reason step whose prompt is filled with it, by whatever route: the step's own name, `source`,
`previous`, a use's input or output, a list a group gathers - or a continuation record - reads each item of the root by,
whole (`read`, the digest kept among its records as the step's ledger holds it - with the phase's log beside it, read by
the same id, unless the step's policy keeps it from the log; where the step's records no longer give the digest, or a CI check's page its entry does not hold, why is said
once after the prompt's words, in the record and as the step's warning, and an attempt that goes on with an answer in its
own conversation, or from its compaction's record, sent no prompt, is handed nothing again and keeps what it was handed -
the record of its own work, sent where a new conversation begins, hands the red legs again, only a digest that was read
replacing one kept, the last lines its ledger gives no more said not given) - and a prompt and a record say each log of an
entry, a shard's and a CI check's too, as the step that reads them reaches it, as a leg tool's answer does: by its path,
by an id where its roots do not hold it - the entry's own, said once, as its `log` - or by nothing where its policy keeps
it from the log, the phase's last lines, or of a CI check the page where its job failed, told with the root all the same - all the lines of a log no longer than they are -
and never the whole log in their place -,
the log whose lines the digest's ranges number (`log`: the copy kept in the step's directory in an agent's worktree,
else the run's own, a leg's a host ran brought back by its run as the leg ended - null only where a host's could not be
brought back), for a leg whose tests ran in shards each of them that did not pass, as `shards` - which it
is, its verdict, why, what it did not report (`unreported`), what it reported and was not dealt (`undealt`) and its own
log - or, where each of them passed and the whole command they were held to ran other tests, that as `whole`, with its
verdict, why, each test they missed (`missed`) and each they added (`added`), and its log - and for `build`, `test` and
`run` the units its build
failed as `failedUnits` (null where its own tool failed no build of it), a sweep's arm with its arm, and a test step's
each red test with what its proof made of it (`tests`, below) - a leg in a copy letting the tree go once its copy is
made, but for a test step, which holds it until its attempt ends - and keep the ledger - written as the legs' run begins, naming the run, whose `run.jsonl` holds each
leg's line as it ends, and whole as it ends, so a crash while they work is read where their work stopped (a first write the
file system refuses is said, and they work on: the write as their run ends is the one that must succeed) - and in an agent's worktree each red leg's failing log, and each of its red shards', in the step's
directory, the work of each leg this machine runs held inside the isolation of the agents' work and answered as
`isolation` (none here and `agentPolicy.isolation: required` fails the step, 14, nothing run); `shard-form`, a leg step
too, which writes a shard form, and nothing else, into the `config.json` of the agent's worktree its `in` names, for
every leg that would use it, runs them all as `test --prove-shards` does, and puts the file back as it was unless each
was shown to run in its shards what its whole command runs - refused (13) where each that ran passed and one was not -
what it would find wrong with a form a reason step of its scope answers going back to that step's agent in its own
conversation; the checks `anchor-balance` and `anchor-citations`, each held to the rows or files a step names; `class-closure`, which judges
an item's closing record before its fold with no model, as the class-closure paragraph above says; `route-findings`, which
routes the review's findings by their class - every `introduced` finding back as itself, the reopened findings of one class
back as one send-back carrying them all, and a class reopened twice or more to a home audit instead - keeping the rounds
that reopened each class in the item's ledger, which the class-closure check reads; `review-delta`, which tells each
round of a review what it reads, with no model: the first asks every aspect that runs for the whole (`closure`
runs only where the work declares a class), a later one only the aspects
that reported something in the round before and those what changed since is of - changed code `correctness`, a test file's
`tests`, a type or a header `types`, a comment or a document `comments`, a home or a site of a class `closure`, told by
the codebase graph from the two commits and never by a file's name, a change nothing tells of going to `correctness` and
said, as a finding of an aspect that does not run goes there - each from the commit it last read, with its own findings to check, and the whole where that commit is gone; `ci-read`,
the legs `check-ci-legs` reads, passed only where every one is green; and `ci-wait`, which waits for every check the forge runs on a commit - the one the run
last pushed where it names none - ends at the first red one with its job's failing step and whole
log, given by reference with the page of it where the job failed (`failing`) and its lines counted
(`lines`), and what the check digested to (`digest`): its annotations, read from the forge's check-runs API, and
its job's log, read by every form a CI log holds, each finding said once and every file placed against the job's
workspace on its runner, every line reaching a model once: `failing` holding none where the digest holds a typed error
or failure, for it says the lines no parser held itself, the page whole where it holds none, the digest saying only
those the page does not, and the whole log, every line by its number, with no digest, where the digest was read from
that log alone and would cost a model more than it, and beside a digest its `read`, as a red leg's entry has, the digest
kept whole in the step's directory; and
asks where
none appeared, some are still running, or one ended neither green nor red; and the fold family - `fold`, `delete-agent`,
`refresh` and `rebase` - which make their verb's dry run first, read what it stood, typed, and ask what it lacks - a
consent, a path outside a fold's `within`, conflicting merges - with what it is about, a fold and a deletion applying
only what it named, keep what the agent changed itself - with both sides of each file, and nothing it was handed - before
any of the four takes it (`changes/<id>.json`), so what a work item changed is told the same after it, what cannot be told
a doubt and never nothing, write down each path as a fold writes it (`changes/<id>.jsonl`), so what one cut off wrote is
known from what another did, write each path a fold means to write to the run's ledger of its folds (`folds.jsonl`, a line for each change) before the
verb and, before the fold lets go of the main tree's lock it wrote under, what it left - so a side-task's write made once
it let go is never taken for the fold's, whatever comes after: the verb's answer, a throw, a crash, a stop. The one limit
is a fold that dies inside its own hold, part way through its write: the next attempt reads what it left from the tree,
under that lock, and marks it `readFromTree`, for a side-task's write made between the death and that read cannot be
told from the fold's (an intent an earlier release left unsettled, which does not say `recordsWrite` - its verb recorded
nothing of its write, so it may have written all of it - is read so too) - and, of `others`, work on each other open
agent of the run in turn, or, of `source` in the recovery, on the agent of the step sent back that raised it; and `commit`, which commits
the folds upstream of it and no other work - each path they changed that no commit of the run took, held to what
its fold left there (a path edited or restored since, a path the index marks assume-unchanged or skip-worktree, the
main checkout off the branch the run started on, or a fold upstream whose intent nobody settled, fails it, and nothing
is staged), on an empty index, by explicit path, with the configuration's `commit.template` filled or the step's own
message, the commit held to that set over the commit the branch named before it (one a hook made take more, or less,
or stand on anything but that commit alone, fails it, 20, left for a person) - answers the
paths git ignores, which it never commits, and with nothing owed is done and runs no git - its commit and the
repository's commit hooks run inside the isolation of the agents' work, answered as `isolation` (none here and `required`
fails it, 14, nothing staged); any template reads what the run checked (`{run.ran}`, `{run.notRun}`, `{run.red}` - each red result with its first error, and, in a prompt, the id its items are read by), and a commit's message what
checked what it carries (`{carried.ran}`, `{carried.notRun}`, `{carried.red}`); `push`, which pushes the newest
commit the run made, by its own records, else the one the run started on - never what the branch names by then, which a hook
or a build working in the main checkout could have moved - to the main checkout's branch on the remote the run's branch
goes to (or the step's), a fast-forward never forced, and answers whether the branch moved, its push and the
repository's push hooks inside the isolation of the agents' work, answered as `isolation` (a detached HEAD, the main
checkout off the branch the run started on, a run that made no commit and started on none, or no remote it can name
refuses it, 13; no isolation here under `required` fails it, 14; the remote refusing fails it, 20; push steps that name
two remotes are refused); and
`pull-request`, which opens the run's branch's pull request against its base - the step's, else the remote's default -
on the repository the remote's address names - a remote whose address names none refuses it, 13, nothing opened - `gh`
given that repository by name and started in the step's own directory, never the main checkout, with git told to find
no repository there, so no git of its reads one a work may have written - its
body the workflow's file filled where the step starts, a title or a body longer than GitHub takes cut, the body
saying so and holding the title whole at its head, and answers an
open one as it is (`created` false) so a step run again opens no second, and never one from a fork's branch of the same
name; the run never merges it, and its end leaves each pull request, and each folded path git ignores, for a person. A check that finds red
fails its step under `failOn: red`, every check's default but `ci-read`'s. Every text a step hands on is filled where it
starts, and one that reads nothing fails the step (12) - a reason step's prompt alone is filled further: a placeholder in
it naming a step the run left no output is filled with a sentence saying so and why, so the agent knows what it does not
have. Every call of `gh` and every git command is started so it
cannot ask, and each command a step runs on the forge or to publish - a read of CI, a commit's, a push, a pull
request's - is ended after its step's `timeoutMinutes` where the step says one, else its own (5 minutes for `gh` and
a push, 15 minutes for a commit's), and is not done (21). A step of any other type fails, saying no runner serves its type;
the rest are the next thing the tool grows. A step that works in or on an agent
waits for the create-agent step that makes it, and is not run where that step did not make it. The topic carries its
worked examples besides - each printed as a whole workflow that holds as it is printed: a repair raised by a failed
build that goes back to what failed, a check raised whenever a builder ends, issues found and fixed one at a time under
`maxOpenAgents: 1`, and a review loop that reworks what it finds until it finds nothing. Run
`dssharness help workflows` for the whole of it.

## Anchors

An anchor is a named piece of deferred work, kept as a row in a markdown registry so it
cannot be forgotten. Two registries hold every anchor: pending, for open, gated and
disclosed anchors, and done, the archive of closed ones. Their paths are set in
`config.json` under `anchors`, and `init` creates each one that is missing.

```bash
dssharness write-anchor D-AUTH-TOKEN-REFRESH --priority P1 --trigger "tokens expire mid-request"
dssharness set-anchor D-AUTH-TOKEN-REFRESH --status closed   # moves it to the done registry
dssharness read-anchor D-AUTH-TOKEN-REFRESH
dssharness read-anchors --open --band P0 P1
dssharness check-anchor-balance --base main
dssharness check-anchor-arms
```

The Status cell (`🟠 OPEN`, `⏳ GATED`, `🔵 DISCLOSED`, `✅ CLOSED`) is the only verdict that
decides whether a row is closed. Closing an anchor moves its row to the done registry, and
`check-anchor-balance` fails a change that creates more anchors than its work closes. A row is
one line, so a value's line breaks are stored as spaces: a value that would be stored with an
id or a path cut in two is refused, and so is one that newly cites an id no row holds. A row
names a mutation arm with a backticked id, and `check-anchor-arms` holds a done row's named
arms to the mutation record - each must be unmoved with a recorded passed on the legs its S
row names, a pass cited beside a run id must be spelled as history (`anchors.passWords`,
`anchors.historyForms`), and a backticked id no A row holds any more is reported where git
history shows it was declared once. Run
`dssharness help anchors` for the rules.

## Building from source

```bash
dotnet build DssHarness.slnx
dotnet test --project tests/dss-harness-test/dss-harness-test.csproj
```

Everything a build produces — binaries, intermediates and packages — lands under
`build/`, which git ignores. Deleting it is a complete clean.

The codebase graph's C# language builds as an assembly of its own, `DssHarness.CSharp`, from
files that stay in Core's `Codebase/Languages` folder (`src/DssHarness.CSharp/CSharpSources.props`
lists them): the tool loads it again beside the compiler of the SDK each tree's build runs, so a
C# project is bound by its own SDK's compiler. A small program beside it, `DssHarness.BuildTool`, asks that SDK's own MSBuild
of the projects, one process for all of them, and runs their generators by that SDK's own compiler, by one more.

The end-to-end tests build real CMake projects, so they need `cmake`, `ninja` and a C and C++
compiler on the `PATH` (`gcc` and `g++` on Windows, `cc` and `c++` elsewhere), and on Windows
one of them needs Visual Studio's C++ build tools. A machine lacking any of these skips those
tests, naming what it lacks; set `DSSHARNESS_TESTS_REQUIRE_BUILD_TOOLS=1`, as the continuous
integration runners do, to have them fail instead.

Those that run another test runner's shards need that runner: GoogleTest or Catch2 3 where CMake
finds it, the headers of doctest or of Boost where they are installed or in the directory `DSSHARNESS_TESTS_DOCTEST`
or `DSSHARNESS_TESTS_BOOST` names (`doctest/doctest.h`, `boost/test/`), Node.js and npm, Dart, Flutter, Python - with pytest for pytest's, the interpreter `DSSHARNESS_TESTS_PYTHON`
names, which then must have it, or the one on the `PATH` -, or PHP with a PHPUnit of 11.5 or later as `phpunit.phar`
or `phpunit`, or with Composer, whose cache holds Pest's packages. A machine lacking one, or the packages of the project it runs over, skips its test;
set `DSSHARNESS_TESTS_REQUIRE_TEST_RUNNERS=1`, as the one continuous integration runner that
installs them all does, to have those tests fetch the packages and fail instead.

## Documentation

- [Architecture](docs/architecture.md) — layering, paths, hosts and legs, parallel execution, contamination guarantees
- [Agent tools](docs/tools.md) — every tool an agent is given, by name on each client, its input and what it may touch
- [Releasing](docs/releasing.md) — channels, trusted publishing, the release pipelines

## License

DssHarness is licensed under the Apache License, Version 2.0. See [LICENSE](LICENSE)
and [NOTICE](NOTICE). The package carries other software under the MIT License, each named with
its copyright in [THIRD-PARTY-NOTICES](THIRD-PARTY-NOTICES).
