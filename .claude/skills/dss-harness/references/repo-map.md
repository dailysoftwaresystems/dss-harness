# Repository map, layering, build and toolchain

## Contents
- 1. Projects
- 2. Where things live
- 3. Layering
- 4. Build and toolchain
- 5. Running the suite
- 6. Canonical examples
- 7. Which document says what

## 1. Projects

[`DssHarness.slnx`](../../../../DssHarness.slnx) holds four projects, plus the workflows, the package-check action, the version program and the Unicode
names generator as solution items.

| Project | What it is |
|---|---|
| [`src/DssHarness.Cli`](../../../../src/DssHarness.Cli/DssHarness.Cli.csproj) | The tool: assembly `dssharness`, packed as the .NET tool `DssHarness` with command `dssharness`. Argument parsing, the console and the exit code only; the registrations are Core's. Holds the one `<Version>` |
| [`src/DssHarness.Core`](../../../../src/DssHarness.Core/DssHarness.Core.csproj) | Every service, model and abstraction. Grants `InternalsVisibleTo` to the test project, the C# part and the build tool program alone. Embeds the anchor-registry template and the mutation fixture |
| [`src/DssHarness.CSharp`](../../../../src/DssHarness.CSharp/DssHarness.CSharp.csproj) | The codebase graph's C# language, compiled apart so it loads again beside the compiler of the SDK a tree's build runs (`CSharpCompilers`). Its files stay in Core's `Codebase/Languages` folder; [`CSharpSources.props`](../../../../src/DssHarness.CSharp/CSharpSources.props) is the one list of them, which Core leaves out and the part takes in. Core finds it by name (`CoreParts`) |
| [`src/DssHarness.BuildTool`](../../../../src/DssHarness.BuildTool/DssHarness.BuildTool.csproj) | The program the graph asks MSBuild of C#'s projects through (`CSharpBuildTool` starts it), one process an SDK. Every MSBuild call in `MSBuildCalls.cs`; built against the building SDK's own assemblies, no package |
| [`tests/dss-harness-test`](../../../../tests/dss-harness-test/dss-harness-test.csproj) | The xunit v3 suite, an executable on the Microsoft Testing Platform runner. Namespace `DssHarness.Tests`, one flat directory. Embeds three workflows so tests can pin them |

[`tests/mutation-fixture`](../../../../tests/mutation-fixture) is not a .NET project: it is a small CMake project with
one arm per verdict a mutation design can reach, embedded into Core and swept by `check-mutations --self-test`.
`MutationFixture.Designed` names each arm's designed verdict. Its texts are matched byte for byte, so never reformat
them.

## 2. Where things live

**Cli** (`src/DssHarness.Cli`):

| File | Holds |
|---|---|
| `Program.cs`, `RootCommands.cs` | Runs the parser over the root command; `RootCommands` lists every command by name and makes the one that is asked for |
| `CommandRunner.cs` | `Wire(...)`, `CommandContext` (`Get<T>()`, `Directory`, `Json`): an adapter from the parse to a session (`SessionOptions`) of the core's host |
| `ConsoleHost.cs` | The host every command runs through, over the core's registrations with the console's prompt |
| `GlobalOptions.cs` | `-v`, `-C/--directory`, `--no-prompt`, added to a command by `AddTo` |
| `CommandFlags.cs` | Reads flags from a parse that may have been refused, never throwing |
| `JsonAnswer.cs` | Each command's `--json` document for an exit its body never reached (refused, usage error, throw) |
| `Commands/` | One static `XCommand.Create()` per command (several per file for the anchor, agent, orchestrator and worktree families). `HelpCommand.cs` declares `help` and asks the core's `HelpTopics` for its text |

**Core** (`src/DssHarness.Core`), one folder per concern:

| Folder | Concern (key types) |
|---|---|
| `Application` | The lifecycle every command shares and the use cases a front end calls (`DssHarnessHost`, `CommandSession`, `SessionOptions`, `UseCaseResult<T>`, `Legs/BuildLegs`, `TestLegs`, `RunnerLegs`, `MutationLegs`) |
| `Composition` | The dependency-injection registrations, every front end's alike (`ServiceRegistration.AddDssHarness`) |
| `Help` | Every `help` topic's text, held to the code (`HelpTopics`: the dispatch and the shared helpers in `HelpTopics.cs`, each topic's text a `HelpTopics.<Topic>.cs` partial) |
| `Agents` | The agents' clients and what they share: the policy (`Policy/AgentPolicy`, `AgentPolicyGround`), the claude-code client (`ClaudeCode/ClaudeCodeClient`, `ClaudeLaunch`), the harness's own tools, which the API clients give their agents and the claude-code client takes the web's from (`Runtime/AgentToolRuntime`, its table `AgentTools`, its paths `ConfinedPaths`), the MCP server of tools (`Runtime/AgentToolServer`, over any `IServedTools`; `Runtime/AgentToolStdio` carries it over standard input and output), the loop the API clients share (`Loop/ToolLoop` over `IChatProvider`), the claude-api client (`ClaudeApi/ClaudeApiClient`) and the glm client (`ZaiApi/ZaiApiClient`), what their wires share (`Http/ApiConnection`, `ApiBody`, `ApiAnswers`), the envelope every client asks for where a step names an output and the gate that reads it (`AgentEnvelope`, `StructuredOutputGate`), the records every client's calls leave (`AgentCallRecords`), the environment every child of an agent has (`AgentChildEnvironment`), and the stored stream (`AgentRunner`) |
| `Anchors` | Anchor registry rows, balance and citations (`IAnchorRegistryService`, `AnchorBalanceService`, `AnchorCitationService`) |
| `Build` | Build adapters and CMake/Ninja inspection (`BuildService`, `BuildDirectoryGuard`, `CMakeToolchainReader`) |
| `Ci` | `check-ci-legs`, `read-ci-failures` and a `ci-wait` step's wait for a commit's checks (`CiLegsService`, `CiFailuresService`, `CiChecksService`), a red job's log and digest (`CiRedKept`, `CiDigest`), each read of the forge through `GhCiJobSource` |
| `Codebase` | A run's codebase graph: the one contract and its registry (`ICodeGraphExtractor`, `CodeGraphExtractors`), the extract model (`FileExtract`), the one linker (`CodeGraphLinker`, which links again only what a change could have changed, and makes the keys' and the files' joins whole: `CodeFileJoin`, its sets of files `CodeFileSet`), the tests that changes affect (`CodebaseAffected`, over the places and the index beside it), the sync of the main checkout and of each agent's view, by a listing or by paths, the check an answer makes of its files, and their records (`CodebaseGraphService`; the records' shapes in `CodebaseGraphRecords.cs`, `CodeGraphManifest` and `CodeGraphView` among them), a checkout's own graph with no run (`CheckoutGraph`, asked by `CodebaseGraphQueryService` and served by `CodebaseGraphServer`); each implementation in `Languages/`, which nothing else names, with what several share - the structural scanner in `Languages/Scanning/`; the lexers and the lexical layer they stand on in `Lexing/` (`JsLexer`, `ScannedText`, `ScanLiteral`, `UnicodeNames`), one owner of each language's lexical rules, which a reader outside the graph may name; a path's text (`PathText`), an address's (`FileAddress`, `FileLinks`, `MarkupAddresses`), what a project says of files (`ProjectFiles`) |
| `Commands` | Services for commands with no domain folder (`InitService`, `VerifyGitService`) |
| `Configuration` | `config.json`: model, load, validation, key lists (`HarnessConfig`, `HarnessConfigValidator`, `ConfigKeys`, `DefaultConfigFactory`), and one value of the file changed, with every other byte as it was (`ConfigText`) |
| `Execution` | A leg's run: phases, locks, ledgers, verdicts, admission, input watch (`LegExecutor`, `PhaseRunner`, `RunLock`, `LegLedger`, `LegVerdict`, `LegAdmission`); what is heavy and the slot a command holds (`HeavyCommands`, read by `Processes/ProgramTable`) |
| `FileSystem` | `IFileSystem`/`PhysicalFileSystem`, whole-file reads and writes (`WholeFiles`, `FileLines`), a log's lines by the place they end at (`LogLines`), records (`JsonStateFile`, and `JsonLineWriter`/`JsonLineReader` in `JsonLines.cs`), what makes content binary (`BinaryContent`), a text file read and written back in its encoding (`EncodedText`, `EditedText`), `PathCase`, Windows' own file calls (`Win32Files`), what a path is off Windows where .NET does not say (`UnixFiles`: a pipe, a socket, a device), junctions, holds, verified copies |
| `Git` | `IGitClient`/`GitClient` (partial files for history and merges), what a work tree's files are as git lists them (`GitTreeFiles`) |
| `Json` | JSON read, written and walked at any depth (`JsonDepth`, `JsonWalk`), JSONPath, I-Regexp |
| `Hosts` | Reaching and probing ssh and WSL hosts, the tool on each host (`HostCommandRunner`, `HostAgentService`, `ToolUpdateService`) |
| `Legs` | Leg placement and selection (`LegsService`, `LegPlacement`, `LegSelection`) |
| `LineEndings` | `.gitattributes` policy (`LineEndingService`) |
| `Mutations` | `check-mutations` (`MutationService`, `MutationRegistry*`, `ArmJudge`, `MutationFixture`) |
| `Orchestration` | Orchestrators and agents: seeding, folding, rebasing (`OrchestratorService`, `AgentService`, `AgentFold`); the engine in `Flow`, its step runners in `Flow/Runners`, its own syncs of a run's graph (`FlowGraphSyncs`), what a workflow's steps ask to run in shards (`FlowShards`), the workflows this tool ships (`WorkflowTemplates`, in `Flow/Templates/<workflow>/`, a file two of them name written once), what a work item changed itself with both sides of its files (`ItemChanges`, `OwnContents`), what a fold cut off before, told of it already (`ToldAgain`), and a record of a run kept a line for each change of it (`EntryLog`, over `AppendLog` and `LogLines`; its entries by the number their ids say, `NumberedEntries`) |
| `Output` | `IHarnessOutput`/`ConsoleHarnessOutput`, text and JSON reports, a cut by characters that never parts a surrogate pair (`TextCut`), a one-line list that names every item that fits and says where the whole is (`Names`) |
| `Pages` | An answer's pages, none of them cut (`Paging`, `IPageEntry`, `PageRoom`), a conversation's kept answers (`KeptAnswers`, `IKeptFreshness`, `PageKey`), a text file's pages laid by streaming it (`TextPages`), with the blocks its writer kept beside it (`TextBlocks`) |
| `Platform` | The operating-system seam (`IHostPlatform`, `IFilePermissions`, `IProcessTable`, `PathBudget`) |
| `Processes` | `IProcessRunner`/`ProcessRunner`, `ProcessRequest`/`ProcessResult`/`ProcessStoppedException`, containment (`ContainExec`, `Containment`, `ProcessScope`), `CommandLineText` (the one no-shell line splitter, and the refusal of a command written as text), `CommandList` (how a command's words are said), `ProgramTable` (the one table of the programs that run an argument as code or as a command, or one an option hands them), `ToolRunners` (the .NET tool runners and this tool's names), `PlainWords` (the words every shell reads as written) |
| `Projects` | What `init` detects and seeds (`IProjectDetector`) |
| `Repository` | The harness context and layout, `GitIgnoreManager` |
| `Results` | `CommandOutcome`, `HarnessException`, `HarnessExit` (the shared exit codes), `KnownCauses.MeaningAmong` (the one reader of an end, alone or beside another, which a command's end is read by through `CommandSession.FailAsync`; `KnownCauses.Meaning` is the table of what one part means, a file failure in its own code and never a defect), `OutcomeCause` |
| `Schemas` | The JSON Schema subset a workflow's schemas and answers are held to (`JsonSchemaSubset`) |
| `Runners` | Predefined runners and action files (`RunnerRunService`, `ActionFileParser`) |
| `Runs` | Leg runs, remote runs, `stop-run`, `clean` (`LegRunService`, `RemoteLegRunner`, `RunStopService`/`RunStops`, `CleanService`) |
| `SetUps` | `up`/`down` and a run's `--set-up`: command lists, shared holds, bringing up around a leg (`SetUpService`, `SetUpHolds`, `LegSetUps`) |
| `Secrets` | Host connection data and its permission checks, and the dotenv readers (`HostSecretsStore`, `ItemEnvironment`, `DotEnvFile`, `DotEnvDirectories`) |
| `Sync` | Syncing a tree to hosts (`SyncService`, `SyncManifest`, `HostCopies`) |
| `Text` | Every regular expression, linear in its text with no timeout (`LinearRegex`), the one diff of two sequences (`SequenceDiff`), and which changes of one stand apart from another's (`SequenceApart`) |
| `Testing` | `test` and ctest (`TestService`, `TestInvocationResolver`), how an option is given its value (`OptionValues`) and several filters are given as one (`FilterUnits`); `Shards` a leg's tests in shards - one `ITestShardStrategy` a runner, found by scan, with how a command starts its runner (`RunnerStart`, `OwnProgram`; Python's own options `PythonStart`, npm's commands by name `NpmCommandNames`) and is read (`RunnerOptions`) and how source files are named (`SourceFiles`), which legs nothing says how to split and how a way is built (`UnshardedLegs`), a form that says it for one (`ConfiguredShardStrategy`, written by `ShardForms`), the deal (`ShardDealer`), the runs, and the whole command they may be held to (`ShardedTests`), the turns a run's shards take (`ShardTurns`), when each may start (`ShardStarts`, its memory weighed by `Execution/UnitMemory`; `ShardGrant` where the machine that dispatched the leg says how many may, held there by `Runs/DispatchedShards`) and what each unit took (`TestCosts`); `Affected` the tests a work item's own changes choose, or a checkout's (`test --affected`: `CheckoutAffected`), leg by leg (`AffectedTests`: the graph's answer as an item's `AffectedAsk`, a leg's units as its `AffectedLeg`, kept as it is chosen in the leg's `affected.json` and for its line by `Execution/LegLedger.Chose`), each strategy saying which of its units hold a test (`ITestShardStrategy.Holding`, through one index of a listing made once, `Shards/ListingIndex`, a strategy's own shape by `ListingIndex.Own`) |
| `Tools` | `install-missing-tools` (`IToolProvisionService`), which judges each tool by the host's own survey (`IHostInspector`) |
| `Packages` | `prebuild`: how each project's packages stand on this machine (`IPackageLook`), the one look whoever is to know it asks; the managers and their own commands (`PackageManagers`) |
| `Waiting` | A wait for the thing itself, told every five minutes and ended only at the user's bound (`Waits`), and the one retry owner (`Retrying`) |
| `Walks` | Walks with a visited set on explicit stacks (`Walk`, `Memo`, `MadeOnce`, `AskedOnce`, `Chain`, `Fixpoint`, `Components`), what a value may be, any of several, and the ring of those that ask for one another (`Joined`, `JoinedRing`), a recursion written as one and run on a stack of its own (`Frame`), a place found among things in order (`Bisect`), a library's recursion given a sized stack (`DeepCalls.RunSized`) |
| `Web` | The harness's own fetch (`HarnessFetch`), the addresses it reaches (`WebAddresses`), a page's text (`WebPageText`, over AngleSharp's tokens) and how web text reaches a model (`WebBlocks`); `Web/Search` the web search - the sources (`WebSearchSources`, over the embedded `Agents/Templates/web-search-sources.json`), their kinds (`IWebSearchKind` in `Kinds/`), the search (`HarnessWebSearch`), the machine's pace (`WebSearchPace`), the run's record (`WebSearchRun`) and the keys (`WebSearchKeys`); `Web/Html` what HTML says of each element (`HtmlElements`), the elements open where a reader of markup stands (`OpenElements`, the graph's `MarkupText` reads by both) and a page stood as a browser stands it (`PageTree`); `Web/Index` a sitemap source's index (`WebIndexes`, `SitemapFill`) |
| `Worktrees` | Worktrees, root litter, host copies (`WorktreeService`, `RootLitterService`) |
| `Yaml` | The one YAML reader, any depth (`YamlReading`, `YamlRules`), and a file's frontmatter (`Frontmatter`) |

## 3. Layering

From [`docs/architecture.md`](../../../../docs/architecture.md) "Layering", which is the authority:

- **Cli wires, Core works.** `Program.cs` parses arguments and begins each command as a session of Core's host, over
  Core's own registrations (`ServiceRegistration.AddDssHarness`); every rule lives in Core, which
  never references Cli. The assembly boundary enforces it.
- **The operating system is learned in one layer.** `HostPlatform`, `FilePermissionsFactory` and
  `ProcessTableFactory` decide what differs by OS. Everything above depends on `IHostPlatform`, `IFilePermissions`,
  `IProcessTable`, `IProcessRunner` and `IFileSystem`. The few primitives below that seam that ask the runtime directly
  are listed in the architecture document; do not add another without adding it there. No new code above the
  seam branches on `OperatingSystem.Is*`; the few older places that still do are named there too.
- **Programs run through `IProcessRunner`**, the single seam to external tools, with arguments as a list, never a
  command-line string, so shell quoting is never part of the system. A bare program name is looked up on `PATH` alone:
  the child's, with the survey's `ProgramDirectories` around it - appended, save the directory a tool's `minVersion`
  raised ahead (`ProgramFloors`). A command sent over ssh goes through `HostCommandRunner`, which has the host's shell
  write a mark first and keeps only what follows it (`MarkedText`), so a host's startup output is never read as an answer.
- **Paths come from git.** Every repository path is resolved through git with links followed; a typed directory only
  tells git where to start.
- **`config.json` is strict.** An unknown key, a key written twice, a `null` the model forbids, or a reference to
  something undeclared is refused when the file is read, every problem at once.

## 4. Build and toolchain

- [`global.json`](../../../../global.json) pins the .NET 11 SDK (rolling forward) and selects the Microsoft Testing
  Platform test runner.
- [`Directory.Build.props`](../../../../Directory.Build.props) applies to every project: `net11.0`, nullable on,
  implicit usings, `TreatWarningsAsErrors`, `GenerateDocumentationFile` (so a stale `<param>` fails the build; only
  CS1591 is suppressed), the NuGet audit on every advisory, and **`InvariantGlobalization`** — culture-aware APIs
  answer invariantly, and `string.Normalize` changes nothing, so never rely on Unicode normalization; and
  `SatelliteResourceLanguages` `en`, so no package's resources of another language are shipped.
- **Everything a build writes lands under `build/`** (`UseArtifactsOutput`): `build/bin/<Project>/<debug|release>/`,
  `build/obj/...`, packages in `build/package`. Deleting `build/` is a complete clean.
- **Dependencies:** YamlDotNet, System.CommandLine, Microsoft.Extensions.DependencyInjection (Core; the Cli builds no container) and
  Microsoft.CodeAnalysis.CSharp (the C# part: the codebase graph reads a C# file by its syntax alone with it, then binds a project's files over
  the project's own restore and design-time build, `CSharpResolver`, through the compiler of the SDK the tree's build runs, loaded from that
  SDK with the part beside it - the package is the contract the part is built against, `CSharpCompilers`),
  AngleSharp (Core: the harness's fetch reads a page's HTML to its text, running nothing), xunit v3
  and NSubstitute (tests). No new package without the maintainer's approval.
- Every file is stored and checked out with LF line endings ([`.gitattributes`](../../../../.gitattributes)); there
  is no CRLF exception.

## 5. Running the suite

```bash
dotnet build DssHarness.slnx
./build/bin/dss-harness-test/debug/dss-harness-test --filter-class "DssHarness.Tests.PackagePipelineTests"
./build/bin/dss-harness-test/debug/dss-harness-test --filter-method "DssHarness.Tests.HelpTests.*"
./build/bin/dss-harness-test/debug/dss-harness-test
```

- Run the **built binary** (`.exe` on Windows), as CI does. CI adds `--xunit-diagnostics on --long-running 120
  --show-slowest-tests 20`, which report each test still running after two minutes and the slowest; add them to a
  whole-suite run. Both filter flags repeat and OR among
  themselves, but `--filter-class` together with `--filter-method` runs nothing: filter one class's methods with
  `--filter-method "<Class>.*"`. xunit's own `-class`/`-method` switches are refused.
- **A run that reports zero tests is a runner problem, never a pass.**
- **Some classes are slow** — they create real repositories, worktrees, host copies, orchestrators, runner runs, or
  start the CLI (`Worktree*`, `HostCopiesTests`, `OrchestratorServiceTests`, `RunnerRunServiceTests`,
  `CliEndToEndTests`, `CheckMutationsEndToEndTests`, `GitClientTests`). While iterating, pin them to the methods you
  touched.
- Tests that build real CMake projects need `cmake`, `ninja` and a C and C++ compiler on `PATH` (and Visual Studio's C++
  build tools on Windows). Missing, they skip naming what is missing; with `DSSHARNESS_TESTS_REQUIRE_BUILD_TOOLS=1`, as
  CI sets it, they fail instead ([`BuildTools.cs`](../../../../tests/dss-harness-test/BuildTools.cs)). Those that run
  another test runner's shards need that runner, and skip the same way; with `DSSHARNESS_TESTS_REQUIRE_TEST_RUNNERS=1`,
  as CI's `ubuntu-latest` sets it, they fetch their projects' packages and fail instead.
- **Linux from a Windows machine:** copy the tracked and untracked-unignored files
  (`git ls-files -co --exclude-standard`) into a WSL distribution, build Release there and run
  `DSSHARNESS_TESTS_REQUIRE_BUILD_TOOLS=1 ./build/bin/dss-harness-test/release/dss-harness-test`. If your NuGet
  configuration names other feeds, restore with a `nuget.config` that clears them and names nuget.org alone. Run it
  after the Windows suite, not beside it: timing tests fail when the two share the CPU.

## 6. Canonical examples

| Want | Look at |
|---|---|
| A whole command, end to end | [`CheckRootLitterCommand.cs`](../../../../src/DssHarness.Cli/Commands/CheckRootLitterCommand.cs) — `Name`, `Create()`, `GlobalOptions.AddTo`, `CommandRunner.Wire`, one service call, a `CommandOutcome` |
| An enum status mapped to exit codes | [`VerifyGitCommand.cs`](../../../../src/DssHarness.Cli/Commands/VerifyGitCommand.cs) |
| A Core service with its interface | [`RootLitterService.cs`](../../../../src/DssHarness.Core/Worktrees/RootLitterService.cs) — documented exceptions, a result record, collaborators through `IHarnessContextLoader`, `IGitClient`, `IFileSystem` |
| A test class on real collaborators | [`RootLitterServiceTests.cs`](../../../../tests/dss-harness-test/RootLitterServiceTests.cs) |
| Help held to the code it describes | [`HelpTests.cs`](../../../../tests/dss-harness-test/HelpTests.cs) and its `HelpTests.<Topic>.cs` partials |
| The exit-code contract | [`HarnessExit.cs`](../../../../src/DssHarness.Core/Results/HarnessExit.cs) and [`ExitCodeContractTests.cs`](../../../../tests/dss-harness-test/ExitCodeContractTests.cs) |
| `--json` on every exit | [`JsonAnswer.cs`](../../../../src/DssHarness.Cli/JsonAnswer.cs) and [`StoppedDocumentTests.cs`](../../../../tests/dss-harness-test/StoppedDocumentTests.cs) |

## 7. Which document says what

| Document | Says |
|---|---|
| [`README.md`](../../../../README.md) | What a user meets: commands, the layout `init` gives a consuming repository, legs and hosts, anchors, building from source |
| [`docs/architecture.md`](../../../../docs/architecture.md) | Why and how, section by section: layering, config, worktrees, orchestrators and agents, anchors, hosts and legs, parallel runs, leg integrity, contamination, disk space, sync, runners, mutation testing, reporting, exit codes, timeouts |
| [`docs/releasing.md`](../../../../docs/releasing.md) | Channels, Deploy, Package Pipeline, the required check, security posture |
| `dssharness help [topic]` | The user's reference, generated where the code owns the facts (exit codes, config keys, defaults); `dssharness help` lists the topics |
