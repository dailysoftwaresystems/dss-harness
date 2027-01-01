# Change recipes

Each recipe lists what to touch, in order, and the tests that already hold the piece. Line numbers are left out on
purpose: find a member by name. Sentences of `README.md` and `docs/architecture.md` that tests read through
`Prose.Document` may be re-wrapped freely but not reworded without the test.

## Contents
- 1. A command
- 2. A `config.json` key
- 3. An exit code
- 4. A verdict
- 5. A help topic
- 6. What `init` writes into a repository
- 7. Records a command writes
- 8. A workflow
- 9. A language of the codebase graph
- 10. A web search source or kind
- 11. An agent tool, or a parameter of one
- 12. Before calling any change done

## 1. A command

1. **The service, in Core** — `src/DssHarness.Core/<Area>/XService.cs` with `public const string CommandName`. It
   returns a `CommandOutcome` (`Ok`, `Usage`, `Refused`, `Failed`; `Data` carries the standard-output document) or
   throws `HarnessException(HarnessExit.*, message)`. Register it in `ServiceRegistration.AddDssHarness`
   (`src/DssHarness.Core/Composition/ServiceRegistration.cs`).
2. **The command, in Cli** — `src/DssHarness.Cli/Commands/XCommand.cs`: `internal const string Name =
   XService.CommandName`, `internal static Command Create()`, its options, `GlobalOptions.AddTo(command)` (and the
   `DispatchOptions` a leg-running command takes), then `CommandRunner.Wire(command, body, jsonAnswer)`. A command that
   keeps a run uses the `Wire` overload with a `RunId`, which prints `run <id>` before anything can refuse. Read flags
   that may have been refused through `CommandFlags`; read `--json` only through `CommandContext.Json`.
3. **Register it** in the list of `RootCommands.cs`, with its `Name`; the order there is the order of the root `--help`. A command meant for the tool
   itself (on a host) is `Hidden`.
4. **A command that must finish what it began** once it writes joins `PointOfNoReturn.Commands` and
   `PointOfNoReturnTests`.
5. **`--json`** — declare its `JsonAnswer` at `Wire` time (`JsonAnswer.Ledger(...)`, or one built on
   `ReportJson.Stopped`), so every exit, a parser refusal included, answers in the command's own document. Add it to
   `StoppedDocumentTests.OwnDocuments`, and to the architecture sentence listing the commands that answer `--json`,
   which that class pins.
6. **Help** — the root `--help` lists it from its description (over ten characters). Explain it in the topic it belongs
   to (`HelpTopics.Render*`, in its topic's partial `src/DssHarness.Core/Help/HelpTopics.<Topic>.cs`); the overview's "Getting started" list is
   curated, not complete.
7. **Docs** — the `README.md` "Commands" table lists every command a user types (not the hidden ones);
   `docs/architecture.md` "Status" names every implemented command. No test checks either list: update both.
8. **Tests** — the service on real collaborators, the command through `CliRunner`. `HelpTests` and
   `StoppedDocumentTests` already walk every listed command for working help and a refused command line.

## 2. A `config.json` key

`JsonConfigStore.Load` refuses unknown, duplicate and forbidden-`null` keys (`JsonConfigOptions`), then
`HarnessConfigValidator` reports every problem at once.

1. Add the property to its model (`HarnessConfig`, `RunnerModels`, `MutationSettings`, `AdmissionSettings`,
   `HostModels`...), `required` where it must be given. A value a string or a per-platform map may give derives from
   `PerPlatformText` with a `PerPlatformTextConverter` (`BuildOutput`). A command is a JSON list of words - its program,
   then its arguments - never a string to split and never a shell (`RunnerPhase.Command`, `SetUpCommand`, a set-up's
   list of commands per platform in `SetUpLine`), its program held to `ActionToolPolicy`; a string where a list
   belongs is refused naming the list it was read as (`CommandLineText.Retired`, through `SetUpLine.OneString` for a
   set-up, found first by `MisplacedKeys`).
2. Give it a `[Description("...")]`: `ConfigKeys.Of<T>()` turns descriptions into help.
3. Add its rules to the matching `HarnessConfigValidator.Validate*`.
4. Seed it in `DefaultConfigFactory.Create` only if `init` should write it.
5. A key taken out is refused as any unknown key is, by the file's strict reader; nothing is kept to say what it was.
6. Action-file keys live in `ActionFileKeys`; `ActionFileParser` accepts exactly the names listed there.
7. Help is generated for runners, action files, mutations and admission; `RenderConfig` is written by hand. The tests
   that list keys exactly (`ConfigKeysTests`, `HelpTests` for runners, mutations and admission,
   `ActionFileParserTests.EveryListedKey_IsRead`) change with the key.
8. Docs: `docs/architecture.md` "Reading config.json", "Predefined runners", "Action files"; README "Legs and hosts"
   when users meet the key.

## 3. An exit code

- **Shared codes** (10 and up): a `public const int` on `HarnessExit` plus its explanation in `BuildDescriptions`;
  `help exit-codes` picks it up by reflection. `ExitCodeContractTests` holds range, uniqueness and explanations. The one
  shared code in 1-9 is 3, unmeasured: owned by `LegExit.InputsMoved`, appended to `HarnessExit.All` in
  `BuildDescriptions`, and the one exception `SharedCodes_NeverIntrudeOnThePerCommandRange` makes.
- **Per-command codes** (1-9) live beside their command (`LegExit`, `LegsExit`, `AnchorExit`, `ToolsExit`, `CiExit`,
  `VerifyGitStatus`); add a new one to `PerCommandCodes_StayInsideTheirRange` and the names
  `ExitCodeTopic_DocumentsEveryPerCommandCode` lists. A command may also name a shared code for its own case —
  `MutationService.NothingRuns` is `HarnessExit.Incomplete` (21) — and such a name joins neither list.
- **By hand:** `HelpTopics.RenderExitCodes`, the `docs/architecture.md` "Exit codes" tables, the README "Commands"
  paragraph on exit codes. No test reads the architecture tables.

## 4. A verdict

The vocabulary is closed: a new verdict is a design decision.

1. A member of `LegVerdict` and a row of `Verdicts.Table` (display name, failure or not, rank — the table stays
   ordered by precedence — exit code, how a sweep reads it); decide `Verdicts.IsSkip`; map a refusal in
   `Verdicts.ForRefusal` if it has its own code.
2. A remedy in `HelpTopics.Remedies`; `RenderVerdicts` lists the table itself.
3. `docs/architecture.md` "Verdict vocabulary (closed)" table and its precedence sentence; `RenderExitCodes`.
4. `LegVerdictTests`, `ExitCodeContractTests` and the verdict-topic tests in `HelpTests`.

## 5. A help topic

Add `new("name", ["alias"], "summary", RenderX)` to `HelpTopics.Topics` (`src/DssHarness.Core/Help/HelpTopics.cs`) and
write `RenderX` in a partial of its own, `HelpTopics.<Topic>.cs`, its tests in `HelpTests.<Topic>.cs`. That one list drives
the overview, the argument's description and the unknown-topic message. Names are `[a-z-]+`. `HelpTests` renders
every advertised topic and checks every command a topic tells the user to type is spelt as installed (`dssharness`,
lowercase); add sentence assertions of your own with `Prose.Words`. Update the README `help [topic]` row.

## 6. What `init` writes into a repository

- Layout constants: `HarnessLayout` (`PlaceholderDirectories`, `RootSlots`). A new slot at a repository's root joins
  `NamedRootSlots`, from which `RootSlots` (`init`'s ignore rules and placeholders, `SlotIgnored`), the state no agent
  writes and `SyncConfig.NeverTransferFloor` (what `sync` withholds and never deletes on a host) are made;
  `TreeFloorTests` holds them together. The sentences that list the slots by name are in help, README and
  `docs/architecture.md`.
- Creation: `InitService` (`BuildIgnoreRules`, `KeptInGit`, `EnsurePlaceholderDirectory`, `EnsureConfiguration`);
  the seeded configuration is `DefaultConfigFactory`.
- The managed `.gitignore` block: `GitIgnoreManager`. Retired markers are read forever and never written; a block
  under them is rewritten in place under the current ones. Never drop the retired handling.
- Tests: `InitServiceTests`, `GitIgnoreManagerTests`, `GitIgnoreRecoveryTests`, `ManagedIgnoreCheckTests`,
  `DefaultConfigFactoryTests`, the `Init_*` tests of `CliEndToEndTests`, and the layout topic in `HelpTests`.
- Docs: `HelpTopics.RenderLayout`, README "Layout", `docs/architecture.md` "Worktrees".
- A change here reaches every consumer on their next `init`: say what moves in the pull request's description.

## 7. Records a command writes

A run's records live in `.harness-config/runs/<run id>/` of the tree that ran it (`HarnessLayout`); other records
have their own fixed place (`mutation-record`, `host-copies`, `.orchestrators`, `.legs`, `.m`). A command that
writes records or logs **names where they landed on every exit**, early and refused ones included: `run <id>` first
(`RunLine`; to a program that reads the output, in the path its last line names, `RunNaming`), `logs: <dir>` and each leg's records in text - of one leg, in the line the run ends on - `runId`, `runDirectory`, `records` and `logs` in `--json`,
paths shown through `IHarnessOutput.Shown` so a host writes its own home as `~`. Add a test like
`LegRunServiceTests.ARun_NamesWhereItsRecordsAre_InTheTreeThatRanIt`. Docs: `docs/architecture.md` "Where a run's
records live" and "Reporting".

**What a run's digest holds** (`ResultDigest`, its parsers, its `Document`): `ResultFixturesTests` pins the whole document
of every tool's output, so a member added or changed there is a change of each `fixtures/results/<tool>/digest.json`. Write by
hand in `expect.json` what a person reads off the output, then write the digests anew
(`DSSHARNESS_REGENERATE_RESULTS=1`) and read each against its output. Run with it every test class that names
`ResultDigest` or `digest.json` (`git grep -l`), not only those of the code that was changed.

## 8. A workflow

See [release-and-ci.md](release-and-ci.md) §7. Only `test.yml`, the action its jobs take a build by, `pipeline-pkg.yml` and
`deploy.yml` are embedded and tested; embedding another takes one `EmbeddedResource` line in the test project.

## 9. A language of the codebase graph

1. **One class** in `src/DssHarness.Core/Codebase/Languages/` implementing `ICodeGraphExtractor`, made with no
   argument: its `Language` (lower-case letters and digits), `Version` 1, its `Claims` (exact names, extensions with
   their dot, a content test on each claim another implementation shares), `Outlines`, `Help`, `BuiltBy` where it
   reads code (the implementations whose projects build it) and a pure `Extract` that answers any text, a cut of one
   included, and never throws. It says the paths its code makes by `PathText` - a scanned language's through
   `ScanPaths` - what its project files take in by `ProjectFiles`, and of each test what a runner lists it by
   (`ExtractNode.Listed`); what runs or finds a declaration with no edge it marks (`WithHolder`, `Found`...), and what it
   does not see is a limit of its `Help`. Nothing registers it: the registry's one scan finds
   it, and nothing outside `Languages/` may name it (`CodeGraphExtractorsTests`). Lines are the core's: one that reads
   a parser's positions turns them into lines by `CodeFileText.LineIndex`; signatures and summaries are cut by
   `ExtractText`, beside the implementations.
2. **Its tests** — `tests/dss-harness-test/<Name>ExtractorTests.cs` deriving from
   `CodeGraphExtractorContractTests<T>`, with fixtures covering each claim, the nodes each must hold (with lines) and
   the edges linking them must give; and an `AffectedFixture` for each way its files lead to a test
   (`AffectedCodeFixtures`, `AffectedFileFixtures`), without which `CodebaseAffectedFixtureTests` fails. Run them once with `DSSHARNESS_STORE_EXTRACTS=1` to write the stored extracts
   under `tests/dss-harness-test/fixtures/codebase-graph/<language>/v1/`, read them, and commit them.
3. **A change of what it answers** for any file raises its `Version` and stores the extracts again under the new
   version; the stored ones of the old version stay as they are. One that reads code by another's reading and carries
   what it makes holds that reading's version in its own through `ReadingVersions.Holding`, so a raise of the other's
   reaches it. A change of what the linker answers raises
   `CodeGraphLinker.Revision` instead.
4. Help, `codebaseGraph.languages`, V52 and the step read the registry: nothing else changes. Docs: what the
   language reads and does not see is its `Help`, which `help codebase-graph-languages` prints; `docs/architecture.md` "The
   codebase graph" says how each language's reader works, a paragraph each.

## 10. A web search source or kind

1. **A built-in source** is an entry of `src/DssHarness.Core/Agents/Templates/web-search-sources.json`, in the form a
   repository writes under `agentWebSearch.sources` - its kind, tags, description, terms, pace and its kind's keys -
   reached only through an API its owner documents for programs, or one whose robots.txt does not refuse it; never a
   search engine's results page. Store its owner's documented answer under `tests/dss-harness-test/fixtures/web-search/`
   and add it to `WebSearchSourcesTests` (the names, `EachBuiltInSource_ReadsItsOwnersAnswer`); `defaults` names it, or a
   tag of it, only where every step may ask it. `init` and help read the template; the README's sentence that names
   the built-in sources is written out, and `HelpTests` holds it to the template, so add the name there.
2. **A kind** is one class in `src/DssHarness.Core/Web/Search/Kinds/` implementing `IWebSearchKind`, made with no
   argument: its `Kind` (a name of the search), `Version`, `Help` and `Keys`, and pure `Problems`, `Lookups`, `Found`,
   `Request` and `Read`. Nothing registers it: the registry's one scan finds it (`WebSearchKindsTests`). Every rule that
   is no kind's - the mask, the policy, the pace, the bound, the key, the run's record - is `HarnessWebSearch`'s alone.
3. **A change of what a kind reads** raises its `Version`: a run's record (`web/searches.jsonl`) then asks again.

## 11. An agent tool, or a parameter of one

Agents run no shell and choose no syntax ([SKILL.md](../SKILL.md), rule 4). Everything an agent gives is structured.

1. **The row** is in `AgentTools.Registry` (`src/DssHarness.Core/Agents/Runtime/AgentTools.cs`). Its input schema
   has `additionalProperties: false`, and every property is typed: a choice from what the run's configuration or a
   listing gives (legs, runners, test names), an integer, a boolean, a plain name or a path inside the
   agent's own tree. A name or a path holds only letters, digits and `.`, `_`, `-`, `/`, never a leading `-`, so it
   is an inert word wherever it lands.
2. **The door.** Each value is checked before anything starts, by its kind's one owner: a choice against its list,
   a path by the agent policy's place tables (`ConfinedPaths`, `AgentPolicy`). A value outside its kind is refused,
   naming the parameter and what it takes. `run_runner`'s inputs are typed by the action file itself, its schema
   one closed object (`AgentRunnerInputs.Member`: each name typed by its kind - a name's, a path's and a commit's
   form a `pattern` from `ActionInput.FormPattern` - an `anyOf` nested at a name runners
   declare differently, never at the top), each value reaching the run as `--input`'s text: an input an
   agent gives declares a `kind` (`choice`, `integer`, `boolean`, `name`, `path`, `commit`, `list`), every giver's
   value is held to it by `ActionInput.Refusal`, and an input with no kind takes no agent value. A commit is its id or
   its start, resolved by the object's id alone, never a ref's name, once for the run in the tree it is started in
   (`InputCommits.GivenAsync`), every leg handed the full id where every declaration of its name takes a commit
   (one another declaration takes as something else is handed as given, each leg resolving it). A value of any kind
   but `choice` stands only as a word of its own, whole, after the name of a program `ProgramTable` does not hold (a batch file is a row of its own, whatever its name) or of one that runs code only by its options where the line leaves it plain (`ActionFileParser.PlainLine`),
   never in a `workingDirectory` or in an environment a shell's line reads, nor on a line whose step's env - or its
   runner's - assigns a variable that chooses what runs and hands code (`ProgramVariables`), each line judged on its
   words as they will run - a program word the runner's `.env` fills judged as the program it names - refused when the
   action file is read (`ActionLineValues`: with the runner's env and this machine's `.env`, filling the steps its system runs alone, as it stands when the leg
   tools are offered, `FlowLegTools`, and before a run places a leg here, `RunnerLegs`) and again as each leg's run
   starts (`ActionFileParser.RefuseHandedKinds`), so
   no line is read again for an agent's value (`ActionInputs` holds only the giver, the kind and the policy's places).
   A workflow's `run` step that hands an action an agent's value is a giver too: each of its `inputs` whose
   template reads what an agent may have produced is held as a call's value is (`WorkflowValidator.AgentMadeInputs`,
   the one reading of what a template reads, once per loaded definition; `InputsGiven.Step`), each path it names
   held to the place tables a call's is (`AgentValuePlaces`), so a new read a template can make is classed there, an
   agent's unless it is the person's own configuration.
3. **To a program** a value goes only as one argument word through `IProcessRunner`, with no shell between, after
   the program's end of options where it has one. It never sets an environment variable that chooses what runs (one
   table, `ProgramVariables`, each read as its program reads its value: a step's or a set-up's own assignment of one
   that hands code makes its command heavy, refused in a set-up, its places read as words), and
   never becomes text a program reads as code or as its own syntax: the harness writes a test runner's filter, a
   git revision range or a pattern itself, from the fields.
4. **A shell line the harness must build** (a remote host's command line, cmd for a batch file) is built by that
   line's one owner, and holds nothing an agent chose beyond inert words: `RemoteCommandLine` quotes nothing and
   refuses any word, the program's path among them, that a shell there would read as its own; `BatchFiles` quotes each
   word for cmd exactly - the batch file's path and each argument holding a space or what cmd reads as its own - and
   refuses what no line carries exactly (a `%`, a quote, a control character).
5. **What a tool runs is what HEAD declares.** A tool that runs what `.harness-config` declares - the leg tools'
   legs, runners and action files, like a run's set-ups - asks `HarnessConfigAtHead` first: while the tree's working
   copy there differs from HEAD (an action file an agent wrote, a configuration it changed) it runs nothing, naming
   each file to commit or revert. Structural: which files differ, never what they say.
6. **Never a free-text parameter** a program reads as syntax. When an agent needs to say more, add a typed field.
7. **Tests**: a row per kind that refuses a value outside its set, and a row showing the value reaches the program
   as one argument word, each going red when its rule is reverted.

## 12. Before calling any change done

1. The tests the change reaches pass on Windows and on Linux, and a real run has used it ([testing-and-conventions.md](testing-and-conventions.md) §1).
2. Each new test goes red with the change reverted.
3. Help, README, `docs/architecture.md`, `docs/releasing.md` and every sibling sentence say the new behaviour, in the
   same commit; search for the old wording.
4. The rule lives in one place; nothing was copied.
5. Every finding of a review is fixed at its cause, not narrowed or deferred silently.
6. Nothing committed names a secret, a private repository or an internal tool.
7. `git status -sb` shows the branch you meant before each commit and push; never `main`.
