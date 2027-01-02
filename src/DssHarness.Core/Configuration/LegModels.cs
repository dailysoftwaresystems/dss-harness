using DssHarness.Core.Platform;

namespace DssHarness.Core.Configuration;

/// <summary>One unit of work that receives exactly one verdict.</summary>
/// <remarks>
/// A leg says what it needs, never where it happens to run: an operating system, a processor,
/// and the emulator allowed to stand in for that processor. Which host provides those is
/// measured before anything starts, so one configuration serves every machine it is run from.
/// </remarks>
public sealed class LegConfig
{
    /// <summary>Operating system the leg runs on: <c>windows</c>, <c>linux</c> or <c>macos</c>.</summary>
    public required string Os { get; init; }

    /// <summary>Processor the leg's programs are built for and run as, such as <c>x86_64</c> or <c>arm64</c>.</summary>
    public required string Processor { get; init; }

    /// <summary>
    /// The emulator, by its name under <c>emulators</c>, that runs this leg's programs on a host
    /// with a different processor. Without one the leg runs only natively: an emulated run is a
    /// different leg, because neither its timings nor its failures compare with a native one.
    /// </summary>
    public string? Emulator { get; init; }

    /// <summary>A WSL distribution, by its name under <c>hosts.wsl</c>, that this leg runs on and nowhere else.</summary>
    public string? Wsl { get; init; }

    /// <summary>An ssh host, by its name under <c>hosts.ssh</c>, that this leg runs on and nowhere else.</summary>
    public string? Ssh { get; init; }

    /// <summary>Project this leg builds. Falls back to the default project.</summary>
    public string? Project { get; init; }

    /// <summary>Toolchain to build with. Falls back to the project's platform default.</summary>
    public string? Toolchain { get; init; }

    /// <summary>Build configuration to use.</summary>
    public required string Config { get; init; }

    /// <summary>
    /// The instrumentation overlay to apply, by its name under <c>sanitizers</c>, if any.
    /// Singular on purpose: a leg applies one overlay, and instruments are combined by
    /// declaring one overlay that sets them together.
    /// </summary>
    public string? Sanitizer { get; init; }

    /// <summary>
    /// Worktree to act on instead of the host's main tree, named by the same rules
    /// <c>create-worktree</c> applies.
    /// </summary>
    public string? Worktree { get; init; }

    /// <summary>
    /// Where this machine runs the leg itself, it works in a copy of its tree kept in the tree's own .legs, made from the
    /// run's one reading of the tree: a write the tree receives while the leg runs ends nothing of the leg's. Left out,
    /// <see cref="HarnessDefaults.LocalCopy"/> decides; <see langword="false"/> on the leg turns a <see langword="true"/>
    /// default off for it. A leg a host runs always works in that host's copy of its tree, so the key is refused on a leg
    /// naming one, whichever value it gives.
    /// </summary>
    public bool? LocalCopy { get; init; }

    /// <summary>Test settings for this leg, overriding the project's.</summary>
    public TestConfig? Test { get; init; }

    /// <summary>What this leg covers, shown in the ledger.</summary>
    public string? Description { get; init; }

    /// <summary>
    /// How much room, in GiB, this leg's build directory comes to once built. Left out, what a build of its
    /// variant last measured stands for it, where one did.
    /// </summary>
    /// <remarks>
    /// A leg is placed only where its host has the room its build still needs: this, or what a build of its
    /// variant measured - in this tree's copy there, or else the most any other tree's copy there came to,
    /// the main checkout's or a worktree's - less what its build directory already holds. Declared for a leg nothing has measured yet, above all the first build of a
    /// variant anywhere on a host. A leg whose need nothing says is placed as though it needed none.
    /// </remarks>
    public double? BuildSpaceGiB { get; init; }
}

/// <summary>
/// How to run tests, optionally specialised per platform. At least one invocation
/// section must be present, and on every platform an invocation applies to, the platform
/// section merged over <see cref="All"/> must name a runner and a success pattern: a
/// configuration that does not is rejected when it is read.
/// </summary>
public sealed class TestConfig
{
    /// <summary>
    /// Paths or globs, relative to the tree, that the tests read while they run. Their content
    /// is fingerprinted before the tests start and after they end; a difference makes the
    /// verdict <c>inputs-moved</c>, because some tests saw the old files and some the new, and
    /// the result describes a tree that never existed. Left out, every file git tracks. Given empty in
    /// the file, it is refused when the file is read, rather than read as every file; a list a caller
    /// builds empty reads as left out.
    /// </summary>
    public List<string>? Inputs { get; init; }

    /// <summary>Settings applying on every platform.</summary>
    public TestInvocation? All { get; init; }

    /// <summary>Windows overrides, merged field by field over <see cref="All"/>.</summary>
    public TestInvocation? Windows { get; init; }

    /// <summary>Linux overrides, merged field by field over <see cref="All"/>.</summary>
    public TestInvocation? Linux { get; init; }

    /// <summary>macOS overrides, merged field by field over <see cref="All"/>.</summary>
    public TestInvocation? Macos { get; init; }
}

/// <summary>One concrete test invocation.</summary>
public sealed class TestInvocation
{
    /// <summary>
    /// Test runner to invoke, such as <c>ctest</c>: one word, its program's name or path, which no shell splits - its
    /// arguments are <see cref="Args"/>.
    /// </summary>
    public string? Runner { get; init; }

    /// <summary>Arguments passed to the runner.</summary>
    /// <remarks>
    /// May name the directories a leg runs against — <c>{buildDir}</c>, <c>{treeDir}</c>,
    /// <c>{harnessDir}</c> — which is how a project that builds out of source points its runner at
    /// the tests: the build directory is derived per leg from the processor, the toolchain and the
    /// configuration, so no tracked file can spell it. May name the leg's own compilers too —
    /// <c>{compiler_C}</c>, <c>{compiler_CXX}</c> — which only its build can say: filled in once the
    /// leg is built, and refused there where its build identified none. And <c>{buildType}</c>, the leg's
    /// configuration as its build system names it.
    /// </remarks>
    public List<string>? Args { get; init; }

    /// <summary>
    /// Where the runner starts, under the leg's tree root, or absent the tree root itself. May name
    /// the same directories <see cref="Args"/> may.
    /// </summary>
    /// <remarks>
    /// Beside <see cref="Args"/> rather than instead of it, because runners disagree about which
    /// they want. ctest takes <c>--test-dir</c> and can be started anywhere; a runner that only ever
    /// looks at the directory it was started in has no such argument, and one started in the build
    /// directory would resolve a relative path in its own arguments against the wrong root.
    /// </remarks>
    public string? WorkingDirectory { get; init; }

    /// <summary>
    /// Argument introducing a test filter, such as <c>-R</c> for ctest or
    /// <c>--filter</c> for dotnet, so one <c>--filter</c> option works everywhere. For ctest, one of
    /// its options that choose tests: one that leaves them out is refused when the configuration is
    /// read, since <c>--filter</c> would run every test but those it names. Its value is given in the
    /// argument after it, or in its own where it ends with <c>=</c>, such as GoogleTest's
    /// <c>--gtest_filter=</c>, as <see cref="ExcludeArg"/>'s and <see cref="LabelArg"/>'s are
    /// (<see cref="Testing.OptionValues"/>).
    /// </summary>
    public string? FilterArg { get; init; }

    /// <summary>
    /// What joins several filter units - each a value <see cref="FilterArg"/> takes, a test class, a test name, a
    /// name pattern - into the one value <see cref="FilterArg"/> is given. Unset, a runner the harness knows is given them
    /// joined by its own, <c>|</c>: ctest, whose <c>-R</c> keeps only the last it is given; <c>dotnet test</c>, which
    /// refuses a second <c>--filter</c> and whose filter expression joins alternatives so; package:test - <c>dart test</c>,
    /// <c>flutter test</c>, either started by <c>dart run</c> or <c>fvm</c> - which runs only a test every <c>--name</c>
    /// matches; jest, which reads every <c>-t</c> as one expression joined by <c>,</c>; vitest, which refuses a second
    /// <c>-t</c>; and Playwright and PHPUnit, which keep only the last <c>--grep</c> or <c>--filter</c>. GoogleTest, which
    /// keeps only the last <c>--gtest_filter=</c>, is given them joined by <c>:</c>. Unset for any other runner, or empty,
    /// each unit is given a <see cref="FilterArg"/> of its own; empty says so in an operating system's section over a join
    /// the shared one declares.
    /// </summary>
    /// <remarks>
    /// A run that names several units - <c>test --filter</c> given more than once, a workflow's test step given a list -
    /// runs the tests any of them names. So each runner the harness knows a filter of, none of which runs those given its
    /// filter option apart, is given them joined where no join is declared - the harness owns the join of each, so a file
    /// that leaves it out, as every one an earlier init wrote does, reads the one value that works - and is refused an
    /// empty join and any join but its own, which it reads as part of one pattern or expression that chooses other tests:
    /// when the file is read where its command shows the runner, and as a run starts where a script of its project starts
    /// it. package:test's <c>--plain-name</c>, which reads plain text and so takes several units neither way, is refused for
    /// <c>--name</c>, and a unit the runner would read otherwise beside others - GoogleTest's holding a <c>-</c>,
    /// Playwright's beginning with a <c>/</c>, PHPUnit's that is no expression whole - goes in a run of its own
    /// (<see cref="Testing.FilterUnits"/>).
    /// </remarks>
    public string? FilterJoin { get; init; }

    /// <summary>
    /// Argument introducing a test exclusion, such as <c>-LE</c> for ctest, so one <c>--exclude</c>
    /// option works everywhere; what <see cref="RemoteExcludes"/> leave out on a host's legs reaches
    /// the runner through it too. For ctest, one of its options that leave tests out: one that
    /// chooses them is refused when the configuration is read, since <c>--exclude</c> would run only
    /// the tests it names.
    /// </summary>
    public string? ExcludeArg { get; init; }

    /// <summary>
    /// What joins several exclusions into the one value <see cref="ExcludeArg"/> is given - <c>|</c>
    /// for ctest, the only join it reads - for a runner that does not leave out each of them when given
    /// the argument more than once. Unset or empty, each exclusion is given an <see cref="ExcludeArg"/>
    /// of its own; empty says so in an operating system's section over a join the shared one declares.
    /// </summary>
    /// <remarks>
    /// Measured with ctest 4.3.2: given <c>-LE slow -LE gpu</c> it leaves out only a test whose labels
    /// match both, and given <c>-E a -E b</c> only what the last matches, so a test run told to leave
    /// out slow tests and gpu tests ran the gpu-only ones on a machine with no GPU. One regular expression
    /// joined by <c>|</c> leaves out what any of them matches; joined by anything else it is one pattern
    /// holding that join, which leaves out nothing - <c>-LE "slow;gpu"</c> ran every test - so ctest is
    /// refused any other join when the configuration is read.
    /// <para>
    /// Exclusions the <see cref="Args"/> already give are kept as ctest reads them: those given are added
    /// to each <c>-LE</c> value there, and to the last <c>-E</c>, in whatever spelling and form it was
    /// written. Another runner's values there are joined with those given. Where none is given, the args
    /// run as written. ctest is refused an exclusion beside another given apart with no join; beside a
    /// test preset that leaves tests out the same way itself, takes a union, or cannot be read; beside
    /// <c>--rerun-failed</c>; beside <c>--union</c> in the args by <c>-LE</c>, which ctest passes over
    /// there, and by <c>-E</c> where <c>-R</c> or the preset chooses tests by name too, when it narrows
    /// only their choice; and where it leaves out every test that a value chosen by the same part of a
    /// test chooses, a selection ctest could only find empty.
    /// </para>
    /// </remarks>
    public string? ExcludeJoin { get; init; }

    /// <summary>
    /// Exclusions every leg on a host reached through a transport - a WSL distribution or an ssh host -
    /// is given, through <see cref="ExcludeArg"/>, beside those <c>--exclude</c> gives. A leg this
    /// machine runs is given none of them.
    /// </summary>
    /// <remarks>
    /// Such a host runs its legs in a copy of the repository of its own: the files the sync writes there
    /// from this tree, in a git repository of the host's own - one the sync made, or one it took over -
    /// whose index and history are not this checkout's. A test that checks this checkout's state - a
    /// guard reading git's index, say - has nothing to say about that copy, and fails there on the files
    /// the sync wrote. Declared with the invocation, in its runner's words and merged per operating
    /// system like the rest, so no leg repeats the whole test section to leave them out - a leg's own
    /// section replaces the project's - and no run has to leave them out in an invocation of its own.
    /// Held when the configuration is read to every rule <c>--exclude</c>'s values are, where the
    /// invocation alone decides it - a host that refused them would end the run, after its sync - and
    /// ctest to an <see cref="ExcludeJoin"/>, since what <c>--exclude</c> adds and its args give reach it
    /// beside them.
    /// </remarks>
    public List<string>? RemoteExcludes { get; init; }

    /// <summary>
    /// Exclusions, in the words <see cref="ExcludeArg"/> takes, for the tests that start an isolation of the operating
    /// system's own - a tool that contains what it runs, tested by containing something. A leg that itself runs inside one -
    /// an agent's work does (<c>agentPolicy.isolation</c>) - is given them beside those <c>--exclude</c> gives, for the
    /// system makes no isolation inside another: each is said on the leg's line and kept in its entry as not run
    /// (<see cref="Execution.LegEntry.NotRunIsolated"/>), never as passed. A leg that runs in none is given none of them and runs those
    /// tests as every other.
    /// </summary>
    /// <remarks>
    /// Held when the configuration is read to every rule <see cref="RemoteExcludes"/> are. One that names no test leaves out
    /// none: where it was to name one, that test runs, and fails as the isolation it asks for is refused.
    /// </remarks>
    public List<string>? OwnIsolation { get; init; }

    /// <summary>
    /// The set-ups a leg running this invocation brings up before its work and down after it, where the run is asked
    /// to set up (<c>test --set-up</c>); never otherwise. Each is a name declared under <c>setUp</c>, or that name with
    /// values for its inputs; a platform's section replaces <c>all</c>'s list, as it does every other field.
    /// </summary>
    public List<SetUpUse>? SetUp { get; init; }

    /// <summary>
    /// Argument introducing a label the tests to run must carry, such as <c>-L</c> for ctest, so one
    /// <c>--label</c> option works everywhere. Beside <see cref="FilterArg"/>, which selects by name,
    /// and <see cref="ExcludeArg"/>, which a label can already be left out by: a group a runner labels
    /// could otherwise be left out but never chosen, only matched by a name pattern that happens to
    /// cover the same tests. For ctest, its option that chooses tests by label: one that leaves them
    /// out, or chooses them by name, is refused when the configuration is read.
    /// </summary>
    public string? LabelArg { get; init; }

    /// <summary>
    /// Cores this invocation uses, replacing both the host's <c>testCores</c> and
    /// <c>defaults.testCores</c>.
    /// </summary>
    public int? Cores { get; init; }

    /// <summary>
    /// Arguments that hand the runner its core count, with <c>{cores}</c> replaced, such as
    /// <c>["-j", "{cores}"]</c>. A runner left to its own default runs serially on one host and
    /// on every core on another, and legs stop being comparable.
    /// </summary>
    public List<string>? CoresArgs { get; init; }

    /// <summary>
    /// Environment variables set to the core count, such as <c>CTEST_PARALLEL_LEVEL</c>.
    /// Preferred wherever the runner reads one: an explicit option in <see cref="Args"/> still
    /// wins, decided by the runner itself, where spliced-in arguments would contradict it.
    /// </summary>
    public List<string>? CoresEnv { get; init; }

    /// <summary>Environment variables for this invocation.</summary>
    public EnvironmentVariables? Env { get; init; }

    /// <summary>
    /// Pattern proving the runner actually ran, matched against each line of the runner's own
    /// output, one line at a time, and never against anything the harness wrote. Required: a zero
    /// exit code with no match is
    /// reported as <c>unwitnessed</c>, because a result with no evidence behind it is
    /// indistinguishable from never having run.
    /// </summary>
    public string? SuccessPattern { get; init; }

    /// <summary>
    /// Pattern that captures how many tests ran, matched against each line of the runner's output: in
    /// its named group <c>total</c>, from the first line it matches; or in its named group
    /// <c>part</c>, each time it matches, added up, where the runner counts its tests in parts,
    /// as <c>dotnet test</c> on VSTest does each project's. Legs running the same
    /// tests - the same project, and the same <see cref="TestSet"/> - are compared, and one that ran
    /// a different number is marked on its line: a platform that quietly skips a group of tests
    /// passes on less evidence than its siblings.
    /// </summary>
    public string? CountPattern { get; init; }

    /// <summary>
    /// Which of the project's test sets this invocation runs, where its tests differ from the rest
    /// on purpose - a platform's own tests, a sanitizer leg's subset. A leg's test count is compared
    /// only with the other legs of its project naming the same set; left out, the leg runs the
    /// project's shared set.
    /// </summary>
    public string? TestSet { get; init; }

    /// <summary>
    /// Paths - files, directories, patterns - relative to the leg's build directory, named as
    /// <see cref="Args"/> names its directories, that a run keeping evidence copies into
    /// <c>kept-on-failure/</c> beside the leg's log when this invocation does not pass, whatever the
    /// verdict. A pass keeps nothing; a later step reads nothing from it, for it is evidence beside
    /// the verdict, never an output. A path naming nothing is said on the leg's line, not refused:
    /// the failure may have been before it was written. Given empty in the file, it is refused when
    /// the file is read; a list a caller builds empty reads as left out.
    /// </summary>
    /// <remarks>
    /// The build directory is where a failing suite leaves what says why - a report, a capture, a
    /// core dump - and the next run overwrites it there. The copy keeps the tree the files hold under
    /// the build directory, so evidence and log read as one witness.
    /// </remarks>
    public List<string>? KeepOnFailure { get; init; }

    /// <summary>
    /// Paths - files, directories, patterns - relative to the leg's build directory, named as
    /// <see cref="KeepOnFailure"/> names its paths, that hold the structured results the runner writes: a TRX, a JUnit
    /// XML, Dart's JSON stream, a SARIF log. Where the invocation does not pass, each is read where it is - nothing is
    /// copied - and digested into the typed diagnostics and failures the leg's entry carries, so a red result starts
    /// from what a file already holds instead of a log searched for it. A path naming nothing is said in the digest,
    /// not refused: the failure may have been before the file was written. Given empty in the file, it is refused when
    /// the file is read; a list a caller builds empty reads as left out.
    /// </summary>
    /// <remarks>
    /// The file is read as data, before any log line is parsed, and its messages are masked as the log's are. What the
    /// file does not hold no parser invents; where it holds nothing the log's own parsers answer as they would anyway.
    /// </remarks>
    public List<string>? Results { get; init; }

    /// <summary>
    /// The most to keep in all, in bytes, when <see cref="KeepOnFailure"/> names paths; 64 MiB where
    /// it is left out. Files past the cap are not copied and are named on the leg's line. Given where
    /// no <see cref="KeepOnFailure"/> it applies to names a path - this section's, or for
    /// <c>all</c>'s cap each system's that gives no cap of its own - it caps nothing, and is refused.
    /// </summary>
    public long? KeepOnFailureCapBytes { get; init; }

    /// <summary>
    /// The problem matchers of <c>results.matchers</c> that read this invocation's tests, by name, beside every matcher
    /// no runner or invocation names. A matcher an invocation or a runner names reads only their output. Given empty in
    /// the file, it is refused when the file is read; a name <c>results.matchers</c> does not declare is refused too.
    /// </summary>
    public List<string>? Matchers { get; init; }

    /// <summary>
    /// How this invocation's tests are run in shards, for a runner the harness knows no way to split: the shard builder's
    /// to find and the engine's to write, never needed by hand. A system's own replaces the shared one whole. One that
    /// could not list its tests, give a shard its own or say where a shard's report goes is refused when the file is read.
    /// </summary>
    public ShardForm? Shard { get; init; }
}
