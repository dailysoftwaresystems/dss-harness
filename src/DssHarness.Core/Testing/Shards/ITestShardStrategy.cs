using DssHarness.Core.FileSystem;
using DssHarness.Core.Results;
using DssHarness.Core.Testing.Affected;

namespace DssHarness.Core.Testing.Shards;

/// <summary>
/// How one runner's tests are run in shards: the one owner of how that runner lists its tests, how it is given the ones
/// chosen, and how its report names them. One class for each family of runners, found by scan, as the result parsers are
/// (<see cref="TestShardStrategies"/>), and never told apart by anything outside it.
/// </summary>
/// <remarks>
/// Listing is a question of its own, asked without dealing or running anything, and what is given to the runner is any
/// choice of what was listed, every unit of it, however many there are: a file of them where the runner reads one, more
/// than one run where a command line could not hold them.
/// </remarks>
public interface ITestShardStrategy
{
    /// <summary>The runner, as a line names it.</summary>
    string Runner { get; }

    /// <summary>
    /// Whether it serves <paramref name="tests"/>: told by the runner, what it is given and the tree it starts in, so it
    /// is known before anything is built. Tests that two strategies would serve are refused
    /// (<see cref="TestShardStrategies.Serving"/>).
    /// </summary>
    /// <param name="tests">The leg's tests.</param>
    bool Matches(SplitTests tests);

    /// <summary>
    /// Why the leg's tests cannot be run in shards as its command gives them, to end a sentence that names them - an option
    /// that would choose tests again in each shard, or one that has every shard write its report where another writes
    /// its own - or <see langword="null"/> where they can. Known before anything is built.
    /// </summary>
    /// <param name="tests">The leg's tests.</param>
    string? Problem(SplitTests tests);

    /// <summary>
    /// Why the tests as <paramref name="tests"/>' command gives them cannot be listed to say which it holds, to end a
    /// sentence that names them: what refuses their shards (<see cref="Problem"/>) but how and where a run writes its
    /// report, which a listing writes none of; <see langword="null"/> where they can. <see cref="Problem"/> itself where the
    /// runner's strategy does not tell the two apart.
    /// </summary>
    /// <param name="tests">The tests, as a command that starts them gives them.</param>
    string? ListingProblem(SplitTests tests) => Problem(tests);

    /// <summary>
    /// <paramref name="tests"/>' command without the options that only say how and where a run writes its report, which a
    /// listing writes none of: so a program that several commands start alike, each writing a report of its own - as a
    /// ctest entry of <c>gtest_discover_tests</c>' <c>XML_OUTPUT_DIR</c> does - is listed once. The command itself where the
    /// runner's strategy names none.
    /// </summary>
    /// <param name="tests">The tests, as a command that starts them gives them.</param>
    TestCommand Unreported(SplitTests tests) => tests.Command;

    /// <summary>
    /// Lists the units of the leg's own build that its command chooses, each once, no test run; none where it chooses none.
    /// A runner that cannot list them cannot be split: nothing would show that its shards ran every test between them.
    /// </summary>
    /// <param name="tests">The leg's tests.</param>
    /// <param name="cancellationToken">Stops the listing.</param>
    /// <exception cref="HarnessException">They could not be listed, or not by what each runs as, which fails their leg alone.</exception>
    Task<TestListing> ListAsync(SplitTests tests, CancellationToken cancellationToken);

    /// <summary>
    /// The runs that together run every test of <paramref name="units"/>, and no other test the leg's command chooses: one,
    /// or as many as hold them all. Units that must run in one process are in one run. A run whose tests are each skipped
    /// or disabled exits as one that passed, its report naming them: the leg's whole run passes over them.
    /// </summary>
    /// <param name="tests">The leg's tests.</param>
    /// <param name="listing">The listing they are of.</param>
    /// <param name="units">Any of its units, at least one.</param>
    /// <param name="next">Makes the next run, whole: the leg's command, with a directory of its own for its results.</param>
    /// <exception cref="HarnessException">The runner cannot be given them, which fails its leg alone.</exception>
    IReadOnlyList<ShardRun> Give(SplitTests tests, TestListing listing, IReadOnlyList<TestUnit> units, Func<ShardRun> next);

    /// <summary>
    /// The name <paramref name="test"/> was listed by, of those it could have been: a listed test's
    /// (<see cref="ListedTest.Name"/>), or its unit's (<see cref="TestUnit.Name"/>) where the runner lists none of a unit's
    /// tests, any of which then shows that the unit ran.
    /// </summary>
    /// <param name="test">A test a run's report names.</param>
    IEnumerable<string> ListedAs(ReportedTest test);

    /// <summary>
    /// The files of a run's results directory its report is in, by pattern - every one of them, where it says none: each
    /// holds tests it reported, save what <see cref="MergedReports"/> names. Not asked of a run that says which one file
    /// its report is (<see cref="ShardRun.Report"/>).
    /// </summary>
    string Reports => "*";

    /// <summary>
    /// The folder under a run's results directory that holds a merge of its reports, which its runner made of what its
    /// applications each wrote and which repeats every test among them: no report of a process's own, of which none is
    /// read, so each test is told once. Read against the results directory; <see langword="null"/> where its runner makes
    /// none.
    /// </summary>
    string? MergedReports => null;

    /// <summary>
    /// The code its runner ends with where it found no test to run and nothing else went wrong, whatever it is given;
    /// <see langword="null"/> where it can be asked to end as one that passed, or does. A shard's process that ends so is
    /// taken for one that passed where its whole report names what it was dealt and no test that ran, and another of the
    /// leg's processes is shown to have run some: the leg's whole run, of which these are parts, ends as one that passed.
    /// </summary>
    int? NoTests => null;

    /// <summary>
    /// How its runner says that a run of it that failed failed by the red tests its reports name alone, by what it defines
    /// itself - an exit code it ends with only so - as help says it; <see langword="null"/> where nothing it defines says so,
    /// and a failed run of it that names red tests may have failed beyond them (<see cref="BeyondAsync"/>). Null, unless a strategy
    /// says otherwise: a red is never taken for its named tests' alone on a guess.
    /// </summary>
    string? Tells => null;

    /// <summary>
    /// Why nothing its runner defines tells a failure of a run by its red tests alone from one beside them too, as a clause -
    /// an exit code it ends with either way, a report's field that says the same of both - read of the runner's own code or of
    /// what it was measured to write; <see langword="null"/> where its strategy names no such reason, and its runner is only
    /// known to define nothing that tells them apart.
    /// </summary>
    string? Untold => null;

    /// <summary>
    /// Why a run of its runner that failed, as <paramref name="ended"/> says it ended, and whose reports name red tests, may
    /// have failed beyond them, as a clause; <see langword="null"/> where what its runner defines says its failure is theirs
    /// alone (<see cref="Tells"/>). Its <see cref="Untold"/> reason, or that it defines nothing that tells it, unless a
    /// strategy says otherwise. Read by the one owner of it (<see cref="LegRed.BeyondOfAsync"/>).
    /// </summary>
    /// <param name="ended">How the run ended, and what it was started as.</param>
    /// <param name="cancellationToken">Cancels what it reads of the run.</param>
    Task<string?> BeyondAsync(RedRunEnded ended, CancellationToken cancellationToken) => Task.FromResult<string?>(Untold ?? $"{Runner} defines nothing that tells a run that failed by its red tests alone from one that failed beside them too");

    /// <summary>
    /// Whether how a run of its runner that failed ended, as <paramref name="ended"/> says, shows that more failed than the red
    /// tests its reports name: an exit code it never ends with where a test failed, or a failure its report names outside its
    /// tests. False where nothing shows it, which is no word that nothing more failed (<see cref="BeyondAsync"/>).
    /// </summary>
    /// <param name="ended">How the run ended, and what it was started as.</param>
    bool ShowsMore(RedRunEnded ended)
    {
        ArgumentNullException.ThrowIfNull(ended);

        return !FailsWith(ended.ExitCode);
    }

    /// <summary>
    /// Whether <paramref name="code"/> is one its runner ends with where a test failed, whatever else it may end with it for: a
    /// run that ended with any other was ended by something else - a crash, a fatal error, a usage error. 1, unless a strategy
    /// says otherwise.
    /// </summary>
    /// <param name="code">The code; <see langword="null"/> where it ended with none of its own.</param>
    bool FailsWith(int? code) => code == 1;

    /// <summary>
    /// How many tests a run of its runner that printed <paramref name="output"/> was to run, as its runner said as it
    /// collected them: how many its reports are to hold an outcome of, where which tests the run was dealt is not listed - a
    /// leg's whole command run as one process (<see cref="RedRunEnded.Reported"/>); <see langword="null"/> where it said none
    /// that can be read, or its output cannot be read. Null, unless a strategy says otherwise.
    /// </summary>
    /// <param name="output">What the run printed, as its phase keeps it.</param>
    int? Collected(Execution.PhaseOutput output) => null;

    /// <summary>
    /// Whether a run's console still holds what its runner prints at its end - its count of what passed, its word that all
    /// did - which the leg's success pattern is matched on. False where the report the run is given takes the place of what
    /// the runner prints, and its runner prints the summary to nothing else: a run of it that ended 0, and whose report was
    /// read whole, is then asked for no match of the pattern, held instead to its report naming every test it was dealt.
    /// </summary>
    bool PrintsItsSummary => true;

    /// <summary>
    /// What a run that has ended did otherwise than the leg's whole run would, because another shard runs what one of its
    /// tests needs, and which its reports do not tell from what the whole run does: to follow what the shard came to.
    /// <see langword="null"/> where nothing says so.
    /// </summary>
    /// <param name="tests">The leg's tests.</param>
    /// <param name="listing">Their listing.</param>
    /// <param name="run">The run, ended.</param>
    string? Otherwise(SplitTests tests, TestListing listing, ShardRun run) => null;

    /// <summary>
    /// <paramref name="run"/>, the leg's whole command, as it runs every test it chooses and reports each as a shard's
    /// process does, for its shards to be held to (<see cref="ShardSplit.Proves"/>); <see langword="null"/> where they are
    /// held to it by no run: what lists them is this build's own, and its tests hold it to what the runner runs.
    /// </summary>
    /// <param name="tests">The leg's tests.</param>
    /// <param name="run">A run of the whole command, made as any is.</param>
    ShardRun? Whole(SplitTests tests, ShardRun run) => null;

    /// <summary>
    /// Which of <paramref name="listing"/>'s units hold <paramref name="test"/>: every unit whose tests would run it, or none
    /// where none is told to - which the selection (<c>AffectedTests</c>) says as a doubt, naming the
    /// units that may hold it (<see cref="MayHold"/>). Only a unit of the
    /// listing is ever answered, and the rule is the strategy's own: how its runner prints a test, which its listing names.
    /// A strategy that cannot say leaves this default, and the registry test fails it for that.
    /// </summary>
    /// <param name="listing">What the strategy listed of the leg's tests.</param>
    /// <param name="test">A test the codebase graph says a change reaches, with what a runner lists it by.</param>
    IEnumerable<TestUnit> Holding(TestListing listing, AffectedTest test) => [];

    /// <summary>
    /// Why its runner is given no less than a unit where the changes reach some of the tests one holds, as a clause that
    /// begins with it - what a leg's line says each such unit ran whole for; <see langword="null"/> where a unit is one
    /// test, or where the runner is given a part of one (<see cref="ListedTest.Alone"/>). Said by every strategy: a unit run
    /// whole for some of its tests is never run so unsaid.
    /// </summary>
    string? TakesWhole { get; }

    /// <summary>
    /// The name <paramref name="unit"/>, one that holds <paramref name="test"/> (<see cref="Holding"/>), lists it by;
    /// the unit's own name where the test is the unit; <see langword="null"/> where that cannot be told. Asked where its
    /// runner can be given a part of a unit.
    /// </summary>
    /// <param name="unit">The unit.</param>
    /// <param name="test">A test the codebase graph says a change reaches.</param>
    string? NameIn(TestUnit unit, AffectedTest test) => null;

    /// <summary>
    /// The units of <paramref name="listing"/> whose tests the strategy cannot tell, any of which may hold a test the changes
    /// reach (<paramref name="ask"/>), each with why and what would tell it: each is named on the leg's line, and none
    /// is chosen for it, as a doubt adds no test. Those told to hold no test the graph knows, where a test reached is held by
    /// none or the command collects by what the graph does not read (<see cref="CollectsBy"/>) - unless a strategy knows
    /// more: units it can tell nothing of whatever the test, or that a test no unit holds is in none of its listing.
    /// </summary>
    /// <param name="listing">What the strategy listed of the leg's tests.</param>
    /// <param name="ask">What the changes reach there, and what else the graph knows.</param>
    IEnumerable<UntoldUnit> MayHold(TestListing listing, UntoldAsk ask)
    {
        ArgumentNullException.ThrowIfNull(ask);

        return ask.Unheld.Count > 0 || ask.Collects ? ask.UnknownTo(this, listing) : [];
    }

    /// <summary>
    /// Whether its units start programs whatever is in them, so one may run code of the tree that is no test the codebase
    /// graph knows - a C program whose <c>main</c> is the test: the files such a program is made of are carried in the ask then
    /// (<see cref="AffectedAnswer.Files"/>), a leg of anything changed is built and listed before it is said to
    /// run nothing (<see cref="AffectedAsk.SelectsNothingOf"/>), and its units are asked of them (<see cref="Reached"/>).
    /// </summary>
    bool StartsPrograms => false;

    /// <summary>
    /// The units of <paramref name="listing"/> that run a program made of a file what the changes reach comes to its end in
    /// (<see cref="AffectedAnswer.Files"/>), as the leg's build says what each program is made of and links and each unit's own
    /// command what it starts, and those whose command names a changed file by its path (<see cref="AffectedAnswer.Edited"/>) -
    /// never by a name alike; with what the two do not say. None, unless a strategy's units start programs
    /// (<see cref="StartsPrograms"/>).
    /// </summary>
    /// <param name="listing">What the strategy listed of the leg's tests.</param>
    /// <param name="answer">What the changes reach.</param>
    /// <remarks>A program of the leg's own build that runs its tests itself is one of those too, where that build was asked (<see cref="CtestShards.OfItsBuildAsync"/>): each of its units runs it.</remarks>
    ProgramsReached Reached(TestListing listing, AffectedAnswer answer) => CtestShards.ReachedByItsBuild(listing, answer);

    /// <summary>
    /// The units of <paramref name="listing"/> of the projects <paramref name="lack"/> has taken whole, whether or not the graph
    /// knows a test they run: those whose files hold one of the projects' (<see cref="TestUnit.Sources"/>), or, where its runner
    /// lists by types, those of a type they declare. Never one of another project: a unit that says neither is none.
    /// </summary>
    /// <param name="listing">What the strategy listed of the leg's tests.</param>
    /// <param name="lack">What was lacking, with the projects' files and types.</param>
    IEnumerable<TestUnit> OfProjects(TestListing listing, AffectedLack lack)
    {
        ArgumentNullException.ThrowIfNull(lack);

        return SourceFiles.OfAny(listing, lack.Files);
    }

    /// <summary>
    /// The test frameworks its runner runs, as the codebase graph names them (<see cref="Codebase.CodeTestFrameworks"/>): a
    /// test the graph says is of others alone, which no unit of its listing holds, is another leg's, and no doubt of this
    /// one's (<see cref="AffectedTests.Units"/>). None where its runner may run a test of any framework - a form of the
    /// repository's own, a runner of programs - so every test none of its units holds is a doubt.
    /// </summary>
    IReadOnlyList<string> Frameworks => [];

    /// <summary>
    /// The options of <paramref name="tests"/>' command its runner reads that change what it collects as a test in a way the
    /// codebase graph does not read - another configuration or root than the graph reads above each file, a plugin, a naming
    /// rule given on the command line - each as the command gives it; none where it gives none. It only reports what it read:
    /// the selection says it, naming them, and names each unit told to hold no test the graph
    /// knows (<see cref="MayHold"/>), choosing none for it: the listing is made under them, and holds what they collect.
    /// None, unless a strategy says otherwise.
    /// </summary>
    /// <param name="tests">The leg's tests.</param>
    IReadOnlyList<string> CollectsBy(SplitTests tests) => [];
}

/// <summary>What a runner listed of a leg's tests.</summary>
/// <param name="Units">Every unit its command chooses, each once.</param>
/// <param name="About">
/// What the runner was found to be as it listed them, that decides how it is given any of them - the version it is, how it
/// is told which to run, the report it can write: what only the strategy that listed them reads.
/// </param>
public sealed record TestListing(IReadOnlyList<TestUnit> Units, params IReadOnlyList<string> About)
{
    /// <summary>
    /// Whether <see cref="About"/> says one thing of each unit, in the units' order, which a strategy reads of a unit by its
    /// place: the listings of several programs of one strategy, made one, keep it so only where each says it does
    /// (<see cref="CtestShards.Holding"/>). False where it says something of the whole listing, however many units it has.
    /// </summary>
    public bool AboutEachUnit { get; init; }

    /// <summary>
    /// What else than its runner may have had a shard not report a test listed here, as a sentence that follows the ones it
    /// did not; <see langword="null"/> where nothing is known of it.
    /// </summary>
    public string? MayBeGone { get; init; }

    /// <summary>
    /// Why no two runs of its units may run at once, to follow that they run one at a time: what every run of the runner
    /// shares and nothing keeps apart, or that its author has its tests run one at a time. <see langword="null"/> where they
    /// may; what holds of some units alone is theirs to say (<see cref="TestUnit.Together"/>, <see cref="TestUnit.Alone"/>).
    /// </summary>
    public string? OneAtATime { get; init; }

    /// <summary>
    /// The names of what the runner runs of its own accord in every run whose units need it, dealt to none: the tests of
    /// the projects Playwright's others depend on. One a shard reports is neither a test it was dealt nor one it was not.
    /// </summary>
    public IReadOnlySet<string> Needed { get; init; } = new HashSet<string>(StringComparer.Ordinal);

    /// <summary>
    /// The folder of the leg's tree its tests start in, from the tree's root with <c>/</c> between - empty where they start
    /// at its root - that each unit's file is named from (<see cref="TestUnit.Sources"/>): what holds a unit's file to a test's
    /// file the graph names from the tree's root (<see cref="SourceFiles.Holders"/>). <see langword="null"/> where they start
    /// outside the tree, or it is not known: a unit's file then holds every file whose path ends with its name.
    /// </summary>
    public string? StartsIn { get; init; }

    /// <summary>
    /// For each unit that runs a test program another strategy knows, by the unit's name: that strategy, and what it listed
    /// of the program as the unit starts it - how a runner whose units start other runners' programs (ctest's entries) says
    /// which of its units holds a test, by the rule of the program's own strategy. A unit it does not name is one whose
    /// program no strategy knows; empty for every runner whose units are its own tests, and for a listing not asked for the
    /// selection (<see cref="SplitTests.ForSelection"/>).
    /// </summary>
    public IReadOnlyDictionary<string, IReadOnlyList<ProgramListing>> Programs { get; init; }
        = new Dictionary<string, IReadOnlyList<ProgramListing>>(StringComparer.Ordinal);

    /// <summary>
    /// What each unit starts that files of the tree make, where its runner's units start programs
    /// (<see cref="ITestShardStrategy.StartsPrograms"/>) and the listing is asked for the selection
    /// (<see cref="SplitTests.ForSelection"/>); nothing for every other.
    /// </summary>
    public StartedPrograms Started { get; init; } = StartedPrograms.None;

    /// <summary>
    /// It with each unit of <paramref name="other"/> - what the same runner listed of the same leg under a filter as a person
    /// wrote it - that it does not list by name appended, in <paramref name="other"/>'s order, with what <paramref name="other"/>
    /// says of each (its <see cref="About"/> where that is said unit by unit, the programs it starts) and what the runner
    /// runs of its own accord for either: a unit its runner lists only where a filter names it is so given as any unit is.
    /// Linear in the two listings.
    /// </summary>
    /// <param name="other">The runner's listing under the filter.</param>
    /// <exception cref="HarnessException">The two say of their units in different ways, so no one listing holds both.</exception>
    public TestListing Joined(TestListing other)
    {
        ArgumentNullException.ThrowIfNull(other);

        var held = Units.Select(unit => unit.Name).ToHashSet(StringComparer.Ordinal);
        var added = Enumerable.Range(0, other.Units.Count).Where(at => !held.Contains(other.Units[at].Name)).ToList();

        if (added.Count == 0)
        {
            return this;
        }

        if (AboutEachUnit != other.AboutEachUnit)
        {
            throw new HarnessException(
                HarnessExit.UsageError,
                "what its runner listed under the filter as written says of its units otherwise than what it listed without it, so no one listing holds both");
        }

        var programs = new Dictionary<string, IReadOnlyList<ProgramListing>>(Programs, StringComparer.Ordinal);

        foreach (var at in added)
        {
            if (other.Programs.TryGetValue(other.Units[at].Name, out var started))
            {
                programs.TryAdd(other.Units[at].Name, started);
            }
        }

        var names = added.Select(at => other.Units[at].Name).ToHashSet(StringComparer.Ordinal);

        // Each listing tells the programs again: one of the other's is the one of this that is the same file.
        var own = Started.Made.Concat(Started.Of.Values.SelectMany(of => of)).DistinctBy(program => program.File, Started.Files).ToDictionary(program => program.File, Started.Files);

        return this with
        {
            Units = [.. Units, .. added.Select(at => other.Units[at])],
            About = AboutEachUnit ? [.. About, .. added.Select(at => other.About[at])] : About,
            Needed = Needed.Union(other.Needed, StringComparer.Ordinal).ToHashSet(StringComparer.Ordinal),
            Programs = programs,
            Started = Started with
            {
                Of = Started.Of
                    .Concat(other.Started.Of.Where(unit => names.Contains(unit.Key)).Select(unit => KeyValuePair.Create(unit.Key, (IReadOnlyList<StartedProgram>)[.. unit.Value.Select(program => own.GetValueOrDefault(program.File, program))])))
                    .ToDictionary(StringComparer.Ordinal),
                Untold = Started.Untold.Concat(other.Started.Untold.Where(unit => names.Contains(unit.Key))).ToDictionary(StringComparer.Ordinal),
            },
        };
    }
}

/// <summary>
/// A test program a unit starts, as the one strategy that knows it listed it: with the unit's own command, or without the
/// filter of its own that strategy reads here (<see cref="IReadsItsFilter"/>), which then says what of it the unit chooses.
/// </summary>
/// <param name="Strategy">The strategy whose runner the program is.</param>
/// <param name="Listing">What it listed of the program, one listing for every unit that starts the program alike.</param>
public sealed record ProgramListing(ITestShardStrategy Strategy, TestListing Listing)
{
    /// <summary>
    /// The names of the units of <see cref="Listing"/> the unit's own filter chooses; <see langword="null"/> where it runs
    /// every unit listed - its own command is what was listed.
    /// </summary>
    public IReadOnlySet<string>? Chosen { get; init; }
}

/// <summary>A leg's tests, as its whole command would run them in one process: what a strategy splits.</summary>
public sealed record SplitTests
{
    /// <summary>The leg's test invocation.</summary>
    public required ResolvedTestInvocation Invocation { get; init; }

    /// <summary>
    /// Its whole command, with everything the run was asked to choose, as it would be given one process whose results go
    /// where <see cref="Results"/> says. A listing asks it, and runs none of it.
    /// </summary>
    public required TestCommand Command { get; init; }

    /// <summary>The results directory <see cref="Command"/> names: a listing's own, where it may also keep what it writes.</summary>
    public required string Results { get; init; }

    /// <summary>
    /// The directory above <see cref="Results"/> that no work of the leg's writes: the leg's records. What its runner writes below it may be a link, so the
    /// tool reads, writes and removes there from this directory down, through none.
    /// </summary>
    public string Root
    {
        get => field ?? Path.GetDirectoryName(Results)!;
        init;
    }

    /// <summary>Writes <paramref name="text"/> to <paramref name="path"/>, below <see cref="Root"/>: refused where a link stands on the way, one at its own place replaced.</summary>
    /// <param name="path">The file.</param>
    /// <param name="text">What it is to hold.</param>
    /// <param name="cancellationToken">Stops the write before it begins.</param>
    public void Write(string path, string text, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(text);
        cancellationToken.ThrowIfCancellationRequested();
        UnfollowedFiles.Write(Files, Root, path, stream => stream.Write(System.Text.Encoding.UTF8.GetBytes(text)));
    }

    /// <summary>Removes the file at <paramref name="path"/>, below <see cref="Root"/>, through no link.</summary>
    /// <param name="path">The file.</param>
    public void Delete(string path) => UnfollowedFiles.Delete(Files, Root, path);

    /// <summary>Whether the runner wrote a file at <paramref name="path"/>: a link there is none.</summary>
    /// <param name="path">The file.</param>
    public bool Wrote(string path) => Files.KindOf(path) == PathKind.File;

    /// <summary>The file the runner wrote at <paramref name="path"/>, below <see cref="Root"/>, opened through no link.</summary>
    /// <param name="path">The file.</param>
    public Stream OpenRead(string path) => UnfollowedFiles.OpenRead(Files, Root, path);

    /// <summary>The text of the file the runner wrote at <paramref name="path"/>, read through no link.</summary>
    /// <param name="path">The file.</param>
    public string ReadText(string path)
    {
        using var reader = new StreamReader(OpenRead(path), System.Text.Encoding.UTF8);

        return reader.ReadToEnd();
    }

    /// <summary>Where the runner starts, whole.</summary>
    public required string Start { get; init; }

    /// <summary>
    /// Where the runner's test applications start, whole: <see cref="Start"/>, but where <c>dotnet test</c> starts each in
    /// its project's RunWorkingDirectory (<see cref="Build.MSBuildWitness.ApplicationsStart"/>). A response file and a path
    /// they are handed are read from there, as they read them; <see langword="null"/> where that is not known, and none is.
    /// </summary>
    public required string? ApplicationsStart { get; init; }

    /// <summary>
    /// Where each of the runner's test applications starts, by its path, whole, as the leg's build said each project's
    /// (<see cref="Build.MSBuildWitness.ApplicationStarts"/>): where the projects name different directories, each is started
    /// in its own; <see langword="null"/> where that is not known, and <see cref="ApplicationsStart"/> is asked for all.
    /// </summary>
    public IReadOnlyDictionary<string, string>? ApplicationStarts { get; init; }

    /// <summary>
    /// Where <paramref name="application"/> starts, whole: where its own project says (<see cref="ApplicationStarts"/>), else
    /// where they all start (<see cref="ApplicationsStart"/>); <see langword="null"/> where neither is known.
    /// </summary>
    /// <param name="application">The application, as the runner names it.</param>
    public string? StartOf(string application)
        => ApplicationStarts is { } starts && starts.TryGetValue(application, out var start) ? start : ApplicationsStart;

    /// <summary>
    /// The tree of the leg whose tests these are, whole: what a strategy reads of the files its runner reads is read through
    /// no link, from it where they are below it.
    /// </summary>
    public required string Tree { get; init; }

    /// <summary>The leg's build directory, whole: what is in it the build made, and no file of the tree; <see langword="null"/> where the leg has none that is known.</summary>
    public string? BuildDirectory { get; init; }

    /// <summary>
    /// The programs the leg's build made in the configuration given - each its directory holds where it is
    /// <see langword="null"/> - with the files each is made of, or why that is not told. Not asked before the leg is built.
    /// </summary>
    public Func<string?, Build.CMakePrograms> Programs { get; init; } = _ => Build.CMakePrograms.Untold("nothing says which programs the leg's build makes");

    /// <summary>
    /// What each compile of the leg's build read, as the build tool that ran it says; <see langword="null"/> where neither ninja
    /// nor make builds it, and nothing says. Not asked before the leg is built.
    /// </summary>
    public Func<CancellationToken, Task<IReadOnlyList<Build.CompiledSource>?>> Compiled { get; init; } = _ => Task.FromResult<IReadOnlyList<Build.CompiledSource>?>(null);

    /// <summary>
    /// What the change being tested changes of how the leg's build is made (<see cref="Build.IBuildService.ChangedAsync"/>); <see langword="null"/> where no change is carried. It is given what answers which of the build's programs run what changed. Not asked before the leg is built.
    /// </summary>
    public Func<Func<IReadOnlyList<string>, IReadOnlyList<string>>, CancellationToken, Task<Build.BuildChanges>>? Changed { get; init; }

    /// <summary>What the changes reach, where the listing is for the selection (<see cref="ForSelection"/>) and an ask is given.</summary>
    public AffectedAnswer? Reached { get; init; }

    /// <summary>The operating system it starts on, as a configuration names it.</summary>
    public required string Platform { get; init; }

    /// <summary>The file system the runner's files are on.</summary>
    public required IFileSystem Files { get; init; }

    /// <summary>
    /// What the one check these tests are read for has read of the project files beside where they start - each file read
    /// once for every strategy asked of it (<see cref="Shards.ProjectScripts"/>); <see langword="null"/> where each ask reads
    /// them anew.
    /// </summary>
    public ProjectScripts? ProjectScripts { get; init; }

    /// <summary>What a variable of the environment its processes start in holds; <see langword="null"/> where none sets it.</summary>
    public required Func<string, string?> Variable { get; init; }

    /// <summary>
    /// Every variable of the environment its processes start in - the one <see cref="Variable"/> answers of - by its name as
    /// it is spelled there and what it holds: what a runner that reads a variable by a name it makes of the one it is set
    /// under is read by, which no question of one name can tell.
    /// </summary>
    public required Func<IEnumerable<KeyValuePair<string, string?>>> Variables { get; init; }

    /// <summary>
    /// Starts a command that runs no test, as the leg's tests start - in their environment and their directory - and
    /// answers once it has ended. Not asked before the leg is built.
    /// </summary>
    public Func<TestCommand, CancellationToken, Task<ShardAnswer>> Ask { get; init; }
        = (_, _) => throw new InvalidOperationException("Nothing is asked of a runner before its leg is built.");

    /// <summary>
    /// Lists the files of the leg's tree, by their paths from its root, as the tree's own listing names them - those git
    /// tracks and every other there, those its ignore rules leave out among them, a repository of its own as one entry
    /// (<see cref="Git.GitTreeFiles.ListTreeFilesAsync"/>): what a strategy reads of the files its runner may find below a
    /// directory it is given, which no command names, and which a runner finds whether git ignores them or not. Not asked of
    /// tests that are only recognized.
    /// </summary>
    /// <exception cref="HarnessException">The tree's files could not be listed.</exception>
    public Func<CancellationToken, Task<IReadOnlyList<Git.GitName>>> Listed { get; init; }
        = _ => throw new InvalidOperationException("Nothing lists the tree of tests that are only recognized.");

    /// <summary>
    /// Whether they are listed for the affected-tests selection, which asks which units hold a test
    /// (<see cref="ITestShardStrategy.Holding"/>), and not only to be dealt to shards: a strategy whose units start other
    /// runners' programs lists those then (<see cref="TestListing.Programs"/>), and never for a run that only deals them, which
    /// starts nothing to know them.
    /// </summary>
    public bool ForSelection { get; init; }
}

/// <summary>
/// What a test application's build said of it that bears on how a session of it can end, beside its tests, as it was read
/// before they started (<see cref="Build.MSBuildWitness.Applications"/>).
/// </summary>
/// <param name="Extensions">
/// What its build registers with Microsoft.Testing.Platform as its session starts - the type of each of its project's
/// <c>TestingPlatformBuilderHook</c> items - where the entry point its build generates registers them and nothing else;
/// <see langword="null"/> where its project's own entry point registers what its code says, which is not read.
/// </param>
/// <param name="Variables">The names of the variables its project gives it; never what one holds.</param>
/// <param name="Options">
/// The options its project gives it on its command line, each as the record says it - its name, and <c>_</c> for any value
/// but a file's; <see langword="null"/> where they cannot be told option by option, or they name a file whose arguments or
/// configuration it reads, which is not read.
/// </param>
public sealed record BuiltApplication(IReadOnlyList<string>? Extensions, IReadOnlyList<string> Variables, IReadOnlyList<string>? Options)
{
    /// <summary>
    /// Why what the record of the process that started it says of it cannot be stood on, as a clause that follows what it
    /// is said of: it is not what its build said before its tests started - which the tests, the work's own code, may have
    /// written - or what its build said was not read then; <see langword="null"/> where it is the same, and the rest of this
    /// says what its build said.
    /// </summary>
    public string? Differs { get; init; }
}

/// <summary>
/// How a part of a leg's run that failed, its reports naming red tests, ended, and what it was started as: what the strategy
/// that serves its runner reads to say whether that failure is those tests' alone (<see cref="ITestShardStrategy.BeyondAsync"/>).
/// </summary>
/// <param name="ExitCode">The code its program ended with; <see langword="null"/> where it ended otherwise.</param>
/// <param name="Output">What it printed, as its phase keeps it.</param>
/// <param name="Command">What was started.</param>
/// <param name="Tests">The leg's tests, as a strategy reads them.</param>
public sealed record RedRunEnded(int? ExitCode, Execution.PhaseOutput Output, TestCommand Command, SplitTests Tests)
{
    /// <summary>
    /// Whether its reports hold an outcome of each test it was to run: of each it was dealt, where which tests it was dealt is
    /// listed - a shard's, the whole command its shards are held to; of as many as its runner said it collected, of the leg's
    /// whole command run as one process (<see cref="ITestShardStrategy.Collected"/>), told by how many tests they name.
    /// <see langword="null"/> where neither is known.
    /// </summary>
    public bool? Reported { get; init; }

    /// <summary>
    /// The one file its report is in, whole (<see cref="ShardRun.Report"/>), for what a report says of its run beside its tests;
    /// <see langword="null"/> of a leg's whole command run as one process, and of a run that says no one file.
    /// </summary>
    public string? Report { get; init; }

    /// <summary>Its reports, each whole, in the order of their paths, looked for as they are asked for: what each says of its run beside its tests, where a runner writes more than one.</summary>
    /// <exception cref="HarnessException">Its results directory could not be looked at.</exception>
    public Func<IReadOnlyList<string>> Reports { get; init; } = () => [];

    /// <summary>
    /// Why its reports may not hold an outcome of each test it was dealt (<see cref="Reported"/>), as a clause;
    /// <see langword="null"/> where they do.
    /// </summary>
    public string? Unreported => Reported switch
    {
        true => null,
        false => "its reports do not hold an outcome of each test it was dealt, as those of a run that stopped before its last do not",
        null => "which tests it was dealt is not listed, so whether each reported an outcome is not read",
    };

    /// <summary>What it ended with, to follow <c>ended</c>: its code, or that it ended with none of its own.</summary>
    public string Code => ExitCode is { } code ? code.ToString(System.Globalization.CultureInfo.InvariantCulture) : "otherwise than with a code of its own";

    /// <summary>
    /// The variables its test applications start with, all of them, as they are told what they are asked
    /// (<see cref="DotnetTest.Asked"/>); one that is removed holds <see langword="null"/>.
    /// </summary>
    public IReadOnlyDictionary<string, string?> Variables { get; init; } = new Dictionary<string, string?>();

    /// <summary>
    /// Each test application it started, by its path, whole, with what MSBuild said, as it was about to start it, that bears
    /// on how a session of it can end (<see cref="Build.MSBuildWitness.Applications"/>): <see langword="null"/> for one it
    /// said nothing of so; none at all where nothing MSBuild said of the part is read.
    /// </summary>
    public IReadOnlyDictionary<string, BuiltApplication?>? Started { get; init; }
}

/// <summary>What a command that runs no test answered.</summary>
/// <param name="ExitCode">The code it ended with.</param>
/// <param name="Output">Its standard output, whole.</param>
/// <param name="Error">What it wrote to its standard error.</param>
public sealed record ShardAnswer(int ExitCode, string Output, string Error)
{
    /// <summary>What it ended with and the first line it said, for a refusal.</summary>
    public string Said
        => new[] { Error, Output }.SelectMany(Processes.LineSplitter.LinesOf).Select(line => line.Trim()).FirstOrDefault(line => line.Length > 0) is { } line
            ? $"it exited {ExitCode}: {line}"
            : $"it exited {ExitCode} and said nothing";
}

/// <summary>One process of a shard.</summary>
/// <param name="Command">What is started.</param>
/// <param name="Results">The run's own results directory, empty when it starts.</param>
public sealed record ShardRun(TestCommand Command, string Results)
{
    /// <summary>The file beside its results directory that what it is given is written to, where its runner reads a file.</summary>
    public string Given => Results + ".given";

    /// <summary>The directory above <see cref="Results"/> that no work of the leg's writes (<see cref="SplitTests.Root"/>): each report is read from there down, through no link.</summary>
    public string Root
    {
        get => field ?? Results;
        init;
    }

    /// <summary>Which shard it is of, from one.</summary>
    public int Shard { get; init; } = 1;

    /// <summary>How many shards the leg's tests are dealt to.</summary>
    public int Shards { get; init; } = 1;

    /// <summary>
    /// The one file of its results directory its report is, whole, so that what else its tests or its command write there -
    /// what they covered, another program's report - is not taken for it; <see langword="null"/> where that is told by
    /// <see cref="ITestShardStrategy.Reports"/>.
    /// </summary>
    public string? Report { get; init; }

    /// <summary>What the strategy that made it reads of it once it has ended, and nothing else does.</summary>
    public IReadOnlyList<string> About { get; init; } = [];

    /// <summary>
    /// The one file every test it runs is of, where it is given that file alone and its report names no test's file: what a
    /// test its report names with no file of its own is read as of (<see cref="ShardReports.Read"/>), as its runner was
    /// given it; <see langword="null"/> where a report names each test's file, or none is known.
    /// </summary>
    public string? Source { get; init; }

    /// <summary>The run with <paramref name="arguments"/> after its command's own.</summary>
    /// <param name="arguments">What is added.</param>
    public ShardRun With(params IReadOnlyList<string> arguments) => this with { Command = Command with { Arguments = [.. Command.Arguments, .. arguments] } };
}

/// <summary>The strategies of this build.</summary>
public static class TestShardStrategies
{
    /// <summary>Every strategy there is, by its runner's name.</summary>
    public static IReadOnlyList<ITestShardStrategy> All { get; }
        = [.. CoreImplementations<ITestShardStrategy>.OfThisBuild.OrderBy(strategy => strategy.Runner, StringComparer.Ordinal)];

    /// <summary>
    /// The strategies that would split <paramref name="tests"/>, which can be split only where there is exactly one: where
    /// their invocation says itself how they are (<see cref="Configuration.TestInvocation.Shard"/>) the one that reads its
    /// form, whatever its runner may be taken for, and otherwise each of <paramref name="strategies"/> that matches them.
    /// </summary>
    /// <param name="strategies">The strategies there are.</param>
    /// <param name="tests">The leg's tests.</param>
    public static IReadOnlyList<ITestShardStrategy> Serving(IReadOnlyList<ITestShardStrategy> strategies, SplitTests tests)
    {
        ArgumentNullException.ThrowIfNull(strategies);
        ArgumentNullException.ThrowIfNull(tests);

        return tests.Invocation.Shard is null ? [.. strategies.Where(candidate => candidate.Matches(tests))] : [new ConfiguredShardStrategy()];
    }
}
