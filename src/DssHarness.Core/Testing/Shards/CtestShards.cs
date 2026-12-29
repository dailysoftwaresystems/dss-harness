using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml;
using DssHarness.Core.Build;
using DssHarness.Core.Codebase;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Platform;
using DssHarness.Core.Results;
using DssHarness.Core.Testing.Affected;
using DssHarness.Core.Text;

namespace DssHarness.Core.Testing.Shards;

/// <summary>
/// ctest's tests in shards, each test a unit of its own: listed by ctest's description of them, given by their names in a
/// file, and read back from its JUnit report.
/// </summary>
/// <remarks>
/// <para>
/// Measured with ctest 4.3.2 and 3.29.2. <c>--tests-from-file</c> takes each name as it is, a line each - one that begins
/// with a blank or a <c>#</c> among them - keeps only those the command's own <c>-R</c>, <c>-E</c>, <c>-L</c> and
/// <c>-I</c> choose too, in its arguments and in a preset, the union of them where it asks for that, and passes over a name
/// it does not know. A file it cannot read it exits 8 over, and a relative one it reads against its build directory.
/// CMake's manual says 3.29 is the first that takes it, and 3.29.2 passes over an option it does not know, so a ctest is
/// asked which it is before it is given a file. One older, and a name no line of a file holds, is given by <c>-R</c> with
/// every name escaped, after any other <c>-R</c>: of several, ctest keeps the last, and what is given was chosen by the one
/// before it. <c>-I</c> is read after it, of the tests it leaves, and so is refused beside it.
/// <c>--rerun-failed</c> passes over the file altogether. Of several <c>--no-tests</c> it keeps the last too; where that
/// is <c>ignore</c> and every test it is given is disabled, it exits 0, says nothing of them, and reports each.
/// </para>
/// <para>
/// What ctest holds to only within one process keeps its tests in one shard: a fixture's, which it would set up again in
/// each; a test and what it depends on; the tests of one resource lock; and those that take a share of the machine's
/// resources. A fixture's are told by its own properties, though both list them among the dependencies too: an older
/// ctest was not measured. <c>RUN_SERIAL</c> is honoured across the shards. Shards run at once in one build directory each report
/// rightly, and write over each other's <c>CTestCostData.txt</c>, so what a test takes is read from the reports alone.
/// </para>
/// <para>
/// A listing to deal the tests starts ctest alone - its version, and <c>--show-only=json-v1</c> - and nothing of an entry's.
/// Only one for the affected-tests selection (<see cref="SplitTests.ForSelection"/>) lists what each entry's program holds:
/// once for each program, where the entry's strategy reads the entry's own filter here (<see cref="IReadsItsFilter"/>) -
/// so the listings are as many as the programs <c>gtest_discover_tests</c>, <c>doctest_discover_tests</c> and
/// <c>catch_discover_tests</c> start, not as their entries, the report each entry is given to write taken off as its filter
/// is - and by the entry's own command where it does not, or the filter is one it does not read. Where an entry's report is
/// written refuses none: no listing writes it.
/// </para>
/// <para>
/// An entry may run a program that is the test itself, of no framework: a <c>main</c> that fails or does not. Which entry
/// runs one is told by references alone, never by a name alike. CMake says of each program what files it is compiled from
/// (<see cref="Build.CMakeToolchainReader.Programs"/>), and ctest names in each entry's command the program by the same
/// path, whatever made the entry - <c>add_test</c> written out, in a loop, or in a function that starts it through a
/// launcher (<see cref="StartedOfAsync"/>). A program runs what changed by a way through the files it is made of alone - its
/// own, those its sources include, and those of the libraries it links - to where it begins, which is in a library where
/// it has no <c>main</c> of its own: never by a way through another program's function of one name. Measured with CMake 4.3.2: ctest leaves out the command of an entry whose program is
/// not built, so none of this is asked before the leg's build.
/// </para>
/// </remarks>
public sealed partial class CtestShards : ITestShardStrategy
{
    /// <summary>What a run's report is called where the leg's command names none of its own.</summary>
    public const string ReportName = "ctest-junit.xml";

    private const string FileOption = "--tests-from-file";
    private const string ReportOption = "--output-junit";
    private const string RerunFailed = "--rerun-failed";
    private const string OfNoTests = "--no-tests=ignore";

    /// <summary>The first ctest that reads the names of the tests it runs from a file.</summary>
    private static readonly Version ReadsAFile = new(3, 29);

    private static readonly Regex VersionLine = LinearRegex.Compile(@"^ctest3? version (?<version>\d+\.\d+(\.\d+)?)");

    /// <summary>What a pattern of ctest's reads as anything but itself.</summary>
    private const string Special = @"^$.[]-*+?|()\";

    /// <summary>How the listing's <c>About</c> keeps an entry whose program no strategy can say the tests of.</summary>
    internal const string Unknown = "unknown=";

    /// <summary>The options that name the configuration ctest runs the tests of.</summary>
    private static readonly string[] ConfigurationOptions = ["-C", "--build-config"];

    /// <summary>Why no program is chosen by an ask that never asked for them.</summary>
    internal const string NotAsked = "which files the changes come to that a program may be made of was not asked, as no leg the ask was made for starts programs, so no entry is chosen by its program";

    /// <summary>Why it is not told what an entry runs that names no command.</summary>
    internal const string NoCommand = "ctest gives no command for it, as for a program that is not built: a build that makes it tells";

    /// <summary>Why it is not told what an entry runs whose command names nothing known.</summary>
    internal const string NamesNothing = "its command names by its path no program CMake makes and no file of the tree";

    /// <inheritdoc/>
    public bool FailsWith(int? code) => code == 8;

    /// <inheritdoc/>
    public string Runner => Ctest.Program;

    /// <inheritdoc/>
    /// <remarks>Measured of ctest 4.3.2: it ends 8 where a test failed, where none was found and it is to fail for that, and where every test passed and a command it runs before or after them, or a file of its tests, failed.</remarks>
    public string? Untold => "ctest ends 8 where a test failed, as it does where every test passed and a command its CTestCustom.cmake has it run before or after them failed, or a file of its tests raised an error, so its code does not tell a run that failed by its red tests alone from one that failed beside them too";

    /// <inheritdoc/>
    public bool StartsPrograms => true;

    /// <inheritdoc/>
    public bool Matches(SplitTests tests)
    {
        ArgumentNullException.ThrowIfNull(tests);

        return Ctest.Is(tests.Invocation.Runner);
    }

    /// <inheritdoc/>
    public string? Problem(SplitTests tests)
    {
        ArgumentNullException.ThrowIfNull(tests);

        var args = tests.Command.Arguments;

        if (Ctest.RerunsFailed(tests.Command.Program, args))
        {
            return $"its args give '{RerunFailed}', with which ctest passes over the tests it is given and runs those that failed last";
        }

        if (Ctest.Values(args, [FileOption]).Values.Count > 0)
        {
            return $"its args give '{FileOption}', which is how each shard is given its tests, and ctest takes it once";
        }

        return Ctest.Values(args, [ReportOption]).Values.Select(report => ShardReports.Apart(tests, report)).FirstOrDefault(problem => problem is not null);
    }

    /// <inheritdoc/>
    public async Task<TestListing> ListAsync(SplitTests tests, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(tests);

        var version = await VersionAsync(tests, cancellationToken).ConfigureAwait(false);
        var answer = await tests.Ask(tests.Command with { Arguments = [.. tests.Command.Arguments, CtestEntries.ShowOnly] }, cancellationToken).ConfigureAwait(false);

        if (answer.ExitCode != 0)
        {
            throw Unlisted(answer.Said);
        }

        var read = string.IsNullOrWhiteSpace(answer.Output) ? CtestRead.Refused("it wrote nothing") : CtestEntries.Read(answer.Output);

        if (read.Tests is not { } listed)
        {
            throw Unlisted(read.Why!);
        }

        // What each entry's program holds only the selection reads, so only a listing for it asks: dealing the tests starts nothing of theirs.
        var (programs, unknown) = tests.ForSelection
            ? await ProgramsAsync(tests, listed, cancellationToken).ConfigureAwait(false)
            : (new Dictionary<string, IReadOnlyList<ProgramListing>>(StringComparer.Ordinal), Array.Empty<string>());

        return new TestListing(UnitsOf(listed), [version.ToString(), .. unknown.Select(name => $"{Unknown}{name}")])
        {
            Programs = programs,
            Started = tests.ForSelection ? await StartedOtherwiseAsync(tests, listed, await StartedOfAsync(tests, listed, cancellationToken).ConfigureAwait(false), isListed: true, cancellationToken).ConfigureAwait(false) : StartedPrograms.None,
        };

        static HarnessException Unlisted(string why)
            => new(HarnessExit.CommandFailed, $"ctest could not list the tests to split into shards: {why}. No test was run.");
    }

    /// <inheritdoc/>
    /// <remarks>
    /// A ctest entry runs a program, and which tests that holds is the program's own strategy's to say, by its own printed
    /// name (<see cref="TestListing.Programs"/>): an entry holds a test where that strategy's <c>Holding</c> answers any unit
    /// of what it listed of the entry's command. An entry whose program is known to no strategy - a command that names no
    /// framework's own option, a script, an entry of an environment of its own - holds a test where a file that runs the
    /// test is one its program is made of, as the leg's build says it (<see cref="TestListing.Started"/>), for such an entry
    /// runs its program whole; where that is not told it holds none, which is said of it (<see cref="Reached"/>), and hides
    /// nothing of the others. Every entry of a listing not made for the selection holds none, for that
    /// lists no program (<see cref="SplitTests.ForSelection"/>). The entries are
    /// indexed once for the listing (<see cref="Entries"/>): the programs' listings of one strategy and one place are asked
    /// as one, so a test asks each strategy once, and the entries that hold what it answers are found by one lookup a unit:
    /// an entry whose own filter was read holds the test where a unit it chooses does (<see cref="ProgramListing.Chosen"/>).
    /// The work for a test is the strategies and what holds it, never the entries nor the programs.
    /// </remarks>
    public IEnumerable<TestUnit> Holding(TestListing listing, AffectedTest test)
    {
        ArgumentNullException.ThrowIfNull(listing);
        ArgumentNullException.ThrowIfNull(test);

        var entries = ListingIndex.Own(listing, nameof(CtestShards), Entries.Of);
        var holding = new HashSet<TestUnit>(ReferenceEqualityComparer.Instance);

        foreach (var group in entries.Groups)
        {
            Work.Step();

            var reached = new HashSet<Program>(ReferenceEqualityComparer.Instance);

            foreach (var unit in group.Strategy.Holding(group.Listing, test))
            {
                Work.Step();

                var program = entries.Owner[unit];

                if (reached.Add(program))
                {
                    holding.UnionWith(program.Whole);
                }

                if (program.Choosing.TryGetValue(unit.Name, out var choosing))
                {
                    holding.UnionWith(choosing);
                }
            }
        }

        foreach (var file in test.Files.Count > 0 ? test.Files : [test.Path])
        {
            foreach (var started in entries.Reading(file))
            {
                foreach (var unit in started.Unlisted)
                {
                    Work.Step();
                    holding.Add(unit);
                }
            }
        }

        return [.. holding.OrderBy(unit => entries.Place[unit])];
    }

    /// <inheritdoc/>
    /// <remarks>
    /// Of the programs known, each entry that runs a unit the program's own strategy cannot tell the tests of, asked of the
    /// tests that may be that strategy's: one of other frameworks alone is in no program of its.
    /// </remarks>
    public IEnumerable<UntoldUnit> MayHold(TestListing listing, UntoldAsk ask)
    {
        ArgumentNullException.ThrowIfNull(listing);
        ArgumentNullException.ThrowIfNull(ask);

        var entries = ListingIndex.Own(listing, nameof(CtestShards), Entries.Of);
        var untold = new Dictionary<TestUnit, string>(ReferenceEqualityComparer.Instance);

        foreach (var group in entries.Groups)
        {
            IReadOnlyList<AffectedTest> reached = [.. ask.Reached.Where(Its)];

            if (reached.Count == 0)
            {
                continue;
            }

            var whole = new HashSet<Program>(ReferenceEqualityComparer.Instance);

            foreach (var (unit, why) in group.Strategy.MayHold(group.Listing, ask with { Reached = reached, Unheld = [.. ask.Unheld.Where(Its)] }))
            {
                Work.Step();

                var program = entries.Owner[unit];

                foreach (var entry in (whole.Add(program) ? program.Whole : []).Concat(program.Choosing.GetValueOrDefault(unit.Name) ?? []))
                {
                    Work.Step();
                    untold.TryAdd(entry, why);
                }
            }

            bool Its(AffectedTest test)
            {
                Work.Step();

                return !AffectedTests.IsElsewhere(group.Strategy, test);
            }
        }

        return [.. untold.OrderBy(one => entries.Place[one.Key]).Select(one => new UntoldUnit(one.Key, one.Value))];
    }

    /// <inheritdoc/>
    /// <remarks>
    /// <para>
    /// An entry whose command names a changed file by its path runs it, or gives it to what it runs, whatever reads the file.
    /// </para>
    /// <para>
    /// A program runs what changed where a way from the change comes to where the program begins and stands, all of it, in files
    /// the program is made of (<see cref="AffectedAnswer.Places"/>): where one of its own files begins it - its <c>main</c>,
    /// what it does as it loads - else, where none does, the first library it links that holds a beginning, as a linker takes
    /// one; and where neither does, what begins it is code the build makes, as <c>create_test_sourcelist</c> writes one, or a
    /// library's of elsewhere, and may call any function of its own files nothing read calls. It runs what each shared library
    /// it links does as it loads, whatever begins it. A place in a file no target of the build is compiled from, a header's,
    /// stands in what is made by a compile that read it, and in nothing where none did. Of several definitions of one function
    /// it runs the one its linker takes (<see cref="ProgramWays"/>).
    /// </para>
    /// <para>
    /// An entry whose own framework lists its tests (<see cref="TestListing.Programs"/>) runs those it chooses, held
    /// by <see cref="Holding"/>, so what only declares a function is none of its. Each program a change may come to is weighed
    /// once and each of its entries answered once, of one walk for them all (<see cref="ProgramWays"/>, which says its work).
    /// </para>
    /// </remarks>
    public ProgramsReached Reached(TestListing listing, AffectedAnswer answer)
    {
        ArgumentNullException.ThrowIfNull(listing);
        ArgumentNullException.ThrowIfNull(answer);

        if (answer.Changes.Count == 0 && answer.Tests.Count == 0)
        {
            return ProgramsReached.None;
        }

        if (!answer.ProgramsAsked)
        {
            return new ProgramsReached([], [new AffectedDoubt(AffectedDoubtKinds.Match, string.Empty, NotAsked)]);
        }

        var entries = ListingIndex.Own(listing, nameof(CtestShards), Entries.Of);
        var units = new List<UnitReached>();
        var said = new List<AffectedDoubt>();
        var edited = answer.Edited.ToHashSet(listing.Started.Files);

        if (listing.Started.Otherwise is { } otherwise)
        {
            if (otherwise.Whole is { } whole)
            {
                return ProgramsReached.None with { Whole = whole };
            }

            BuiltOtherwise(listing, answer, otherwise, units, said);
        }

        // Each entry whose command names a changed file.
        var changesOf = new Lazy<ILookup<string, AffectedChange>>(() => Work.Each(answer.Changes).ToLookup(change => change.Path, listing.Started.Files));

        foreach (var file in answer.Edited)
        {
            foreach (var started in entries.MadeOf(file).Where(started => started.Program.Target is null))
            {
                IReadOnlyList<AffectedChange> changes = [.. Work.Each(changesOf.Value[file])];

                foreach (var unit in started.Listed.Concat(started.Unlisted))
                {
                    Work.Step();
                    units.Add(new UnitReached(unit, changes, [new AffectedStep(CodeGraphIds.FileId(file), file, "changed"), new AffectedStep($"ctest:{unit.Name}", $"ctest's '{unit.Name}'", $"names {file} in its command")]));
                }
            }
        }

        if (answer.Files.Count == 0 && answer.Tests.Count == 0)
        {
            return new ProgramsReached(units, said);
        }

        // Each entry that may run what changed and does not say so: by its name, with what would tell.
        foreach (var why in entries.Untold.GroupBy(one => one.Why, StringComparer.Ordinal))
        {
            var names = why.Select(one => one.Unit).ToList();

            said.Add(new AffectedDoubt(
                AffectedDoubtKinds.Match,
                string.Empty,
                $"whether ctest's {AffectedLeg.Quoted(names)} {(names.Count == 1 ? "runs" : "run")} what changed is not told, so none is chosen for it: {(names.Count == 1 ? string.Empty : "of each, ")}{why.Key}"));
        }

        var ways = new ProgramWays(listing.Started, answer);
        var weighed = new HashSet<Started>(ReferenceEqualityComparer.Instance);
        var runs = new HashSet<StartedProgram>(ReferenceEqualityComparer.Instance);

        foreach (var file in answer.Files)
        {
            foreach (var started in entries.MadeOf(file.Path))
            {
                Work.Step();

                // A file an entry's command names, which runs as it loads.
                if (started.Program.Target is null)
                {
                    if (file.Begins && !edited.Contains(file.Path))
                    {
                        units.AddRange(started.Listed.Concat(started.Unlisted).Select(unit => new UnitReached(unit, file.Changes, [.. file.Way, new AffectedStep($"ctest:{unit.Name}", $"ctest's '{unit.Name}'", $"runs {file.Path}")])));
                    }

                    continue;
                }

                Weigh(started);
            }
        }

        // Then each that a change comes to by a library it links alone: one that begins it, or that runs what changed as it loads.
        foreach (var started in entries.Starts)
        {
            Weigh(started);
        }

        void Weigh(Started started)
        {
            Work.Step();

            if (!weighed.Add(started) || ways.To(started.Program) is not { } way)
            {
                return;
            }

            runs.Add(started.Program);

            if (started.Unlisted.Count + started.Listed.Count == 0)
            {
                // One a step of the build runs is no test's, and what it makes was followed.
                if (listing.Started.Otherwise?.Programs.Contains(started.Program.File) is true)
                {
                    return;
                }

                said.Add(new AffectedDoubt(
                    AffectedDoubtKinds.Match,
                    way.File ?? string.Empty,
                    $"the program '{started.Program.Name}' runs what changed, and no test of ctest's is said to start it, so none is chosen for it"));
                return;
            }

            foreach (var unit in way.Begins ? started.Listed.Concat(started.Unlisted) : started.Unlisted)
            {
                Work.Step();
                units.Add(new UnitReached(unit, way.Changes, [.. way.Steps, new AffectedStep($"ctest:{unit.Name}", $"ctest's '{unit.Name}'", $"runs {started.Program.Name}")]));
            }
        }

        // Each file where a program begins that runs what changed, and no program of the build begins there.
        if (listing.Started.Made.Count > 0)
        {
            var none = answer.Files
                .Where(file => file.Begins && ways.BeginsIn(file.Path) && !ways.Began.Contains(file.Path) && !entries.MadeOf(file.Path).Any(started => started.Program.Target is null))
                .Select(file => file.Path)
                .ToList();

            if (none.Count > 0)
            {
                said.Add(new AffectedDoubt(
                    AffectedDoubtKinds.Match,
                    none.Count == 1 ? none[0] : string.Empty,
                    $"a program that runs what changed begins in {(none.Count == 1 ? string.Empty : "each of ")}{AffectedLeg.Quoted(none)}, and CMake makes none that does, so none is chosen for it"
                        + (listing.Started.Unread is { } unread ? $"; {unread}" : string.Empty)));
            }
        }

        // Each program that begins by what changed and whose files no way goes through, where what its sources include is not told.
        if (listing.Started.Unread is { } untold && ways.Cut.Count > 0)
        {
            said.Add(new AffectedDoubt(
                AffectedDoubtKinds.Match,
                string.Empty,
                $"whether {(ways.Cut.Count == 1 ? "the program" : "the programs")} {AffectedLeg.Quoted(ways.Cut)} {(ways.Cut.Count == 1 ? "runs" : "run")} what changed is not told, so none is chosen for it: {untold}"));
        }

        said.AddRange(OfLibraries(listing.Started, ways, runs).Select(why => new AffectedDoubt(AffectedDoubtKinds.Match, string.Empty, why)));

        return new ProgramsReached(units, said);
    }

    /// <summary>
    /// What the build says of no library that a change comes to, a sentence each, by the library's name: whether one its programs only
    /// depend on is linked; which of several definitions a call in one comes to; which objects a program holds of one that runs
    /// what changed as an object of it is loaded; and what opens one no program links.
    /// </summary>
    /// <param name="started">What the leg's build makes.</param>
    /// <param name="ways">What each program runs of the changes.</param>
    /// <param name="runs">The programs that run one, chosen already.</param>
    private static IEnumerable<string> OfLibraries(StartedPrograms started, ProgramWays ways, HashSet<StartedProgram> runs)
    {
        var unnamed = new Dictionary<StartedLibrary, List<string>>(ReferenceEqualityComparer.Instance);

        foreach (var (target, needed) in started.Made.Where(program => !runs.Contains(program)).Select(program => (Target: program.Target!, program.Unnamed)).Concat(started.Libraries.Select(library => (library.Target, library.Unnamed))))
        {
            foreach (var library in Work.Each(needed).Where(ways.Meets))
            {
                if (!unnamed.TryGetValue(library, out var by))
                {
                    unnamed[library] = by = [];
                }

                by.Add(target);
            }
        }

        foreach (var (library, by) in unnamed)
        {
            yield return $"whether {AffectedLeg.Quoted(by)} {(by.Count == 1 ? "links" : "link")} the library '{library.Target}', which holds what changed, is not told, so none is chosen for it: CMake says {(by.Count == 1 ? "it depends" : "they depend")} on it, and names no file of it in {(by.Count == 1 ? "its link" : "their links")}";
        }

        var doubted = ways.Doubted.Select(one => (one.File, Programs: one.Programs.Where(program => !runs.Contains(program)).ToList())).Where(one => one.Programs.Count > 0).ToList();

        if (doubted.Count > 0)
        {
            var names = Work.Each(doubted.SelectMany(one => one.Programs)).Distinct<StartedProgram>(ReferenceEqualityComparer.Instance).Select(program => program.Name).ToList();
            var files = doubted.Select(one => one.File).ToList();

            yield return $"whether {AffectedLeg.Quoted(names)} {(names.Count == 1 ? "runs" : "run")} what changed is not told, so none is chosen for it: {AffectedLeg.Quoted(files)}, of {(files.Count == 1 ? "a library" : "libraries")}, {(files.Count == 1 ? "calls" : "call")} a function that more than one file of what {(names.Count == 1 ? "it is" : "they are")} made of defines, and which of those runs is the linker's or the system's loader's to say";
        }

        if (ways.Pulled.Select(library => library.Target).ToList() is { Count: > 0 } pulled)
        {
            yield return $"the static {(pulled.Count == 1 ? "library" : "libraries")} {AffectedLeg.Quoted(pulled)} {(pulled.Count == 1 ? "runs" : "each run")} what changed as an object of it is loaded, and a program holds only those it refers to, which no build says, so none is chosen for it";
        }

        if (ways.Opened.Select(library => library.Target).ToList() is { Count: > 0 } opened)
        {
            yield return $"which program opens {(opened.Count == 1 ? "the library" : "the libraries")} {AffectedLeg.Quoted(opened)}, which no program of the build links and in which what changed ends, no build says, so none is chosen for it";
        }
    }

    /// <summary>
    /// What each of <paramref name="listed"/>'s commands starts that files of the tree make: each program of the leg's build
    /// a word of it names, whatever launcher and options stand before it, and each file of the tree a word names, as a script
    /// given its interpreter is - by its path and never by a name alone, which may be any argument. Why it is not told of each
    /// entry neither says that of. A step for each word and each source (<see cref="Work.Step"/>).
    /// </summary>
    /// <param name="tests">The leg's tests, built.</param>
    /// <param name="listed">The entries ctest listed.</param>
    /// <param name="cancellationToken">Stops the build tool's answer.</param>
    private static async Task<StartedPrograms> StartedOfAsync(SplitTests tests, IReadOnlyList<CtestTest> listed, CancellationToken cancellationToken)
    {
        var programs = tests.Programs(Ctest.Values(tests.Command.Arguments, ConfigurationOptions).Values.LastOrDefault());
        var paths = PathCase.In(tests.Files, tests.Tree);
        var comparison = PathCase.ComparisonOf(paths);
        var real = new RealPaths(tests.Files);
        var tree = new Lazy<string>(() => real.Of(tests.Tree));
        var byFile = new Dictionary<string, StartedProgram?>(paths);
        var made = new List<StartedProgram>();

        // The files each target is compiled from, those of the tree, and each as what a compile read is told by: a file of the build's own, as
        // one that joins others, by its place.
        var sourcesOf = new Dictionary<object, IReadOnlyList<string>>(ReferenceEqualityComparer.Instance);
        var compiledOf = new Dictionary<object, IReadOnlyList<string>>(ReferenceEqualityComparer.Instance);

        foreach (var (target, sources) in programs.Made.Select(one => ((object)one, one.Sources)).Concat(programs.Libraries.Select(one => ((object)one, one.Sources))))
        {
            IReadOnlyList<(string Whole, string? File)> named = [.. Work.Each(sources).Select(source => (source, Named(source)))];

            sourcesOf[target] = [.. named.Select(source => source.File).OfType<string>().Distinct(paths)];
            compiledOf[target] = [.. named.Select(source => source.File ?? source.Whole).Distinct(paths)];
        }

        var (read, unread) = await ReadAsync().ConfigureAwait(false);
        var throughBy = new Dictionary<string, StartedReads>(paths);

        // Each library once, and then what each links.
        var linkedBy = programs.Libraries.ToDictionary<CMakeLibrary, CMakeLibrary, (List<StartedLibrary> Links, List<StartedLibrary> Unnamed)>(one => one, _ => ([], []), ReferenceEqualityComparer.Instance);
        var libraries = programs.Libraries.ToDictionary<CMakeLibrary, CMakeLibrary, StartedLibrary>(
            one => one,
            one =>
            {
                var reads = ReadBy([one], sourcesOf[one]);

                return new StartedLibrary(one.Target, sourcesOf[one])
                {
                    Kind = one.Kind,
                    Included = reads.Own.Included,
                    Read = reads.Own.Read,
                    Through = reads.Through,
                    Untold = reads.Untold,
                    Links = linkedBy[one].Links,
                    Unnamed = linkedBy[one].Unnamed,
                };
            },
            ReferenceEqualityComparer.Instance);

        foreach (var (library, (links, unnamed)) in linkedBy)
        {
            links.AddRange(Work.Each(library.Links).Select(one => libraries[one]));
            unnamed.AddRange(Work.Each(library.Unnamed).Select(one => libraries[one]));
        }

        // Several configurations may make one file, each of its own sources: what is there is one of theirs.
        foreach (var program in programs.Made.GroupBy(program => program.File, paths))
        {
            IReadOnlyList<string> sources = [.. program.SelectMany(one => sourcesOf[one]).Distinct(paths)];
            var reads = ReadBy(program, sources);
            var started = new StartedProgram(program.Key, Path.GetFileName(program.Key), program.First().Target, sources)
            {
                Included = reads.Own.Included,
                Read = reads.Own.Read,
                Through = reads.Through,
                Untold = reads.Untold,
                Links = [.. Work.Each(program.SelectMany(one => one.Links)).Distinct<CMakeLibrary>(ReferenceEqualityComparer.Instance).Select(one => libraries[one])],
                Unnamed = [.. Work.Each(program.SelectMany(one => one.Unnamed)).Distinct<CMakeLibrary>(ReferenceEqualityComparer.Instance).Select(one => libraries[one])],
            };

            byFile[program.Key] = started;
            made.Add(started);
        }

        var of = new Dictionary<string, HashSet<StartedProgram>>(StringComparer.Ordinal);
        var untold = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var entry in listed)
        {
            if (entry.Command is not { Count: > 0 } command)
            {
                untold.TryAdd(entry.Name, NoCommand);
                continue;
            }

            var start = entry.Property("WORKING_DIRECTORY")?.Value.Shown is [var said] ? said : tests.Start;
            var any = false;

            foreach (var word in command)
            {
                Work.Step();

                if (word.IndexOfAny(PathContainment.Separators) < 0 || SpeltPath.Whole(word, start) is not { } whole)
                {
                    continue;
                }

                if (!byFile.TryGetValue(whole, out var started))
                {
                    byFile[whole] = started = Named(whole) is { } file && tests.Files.IsFileOrUnlooked(whole) ? new StartedProgram(whole, file, null, [file]) : null;
                }

                if (started is null)
                {
                    continue;
                }

                any = true;

                if (!of.TryGetValue(entry.Name, out var own))
                {
                    of[entry.Name] = own = new HashSet<StartedProgram>(ReferenceEqualityComparer.Instance);
                }

                own.Add(started);
            }

            if (!any)
            {
                untold.TryAdd(entry.Name, programs.Why is { } why ? $"no shard way of this build lists what its command runs, and {why}" : NamesNothing);
            }
        }

        // Of several entries of one name, one that is not told leaves the name so: any of them may run what changed.
        return new StartedPrograms(of.ToDictionary(unit => unit.Key, unit => (IReadOnlyList<StartedProgram>)[.. unit.Value], StringComparer.Ordinal), made, untold, paths)
        {
            Libraries = [.. libraries.Values],
            Unread = unread,
        };

        // What the compiles of the targets read of the files asked of, but their own sources; by which precompiled headers, each of which is one
        // object for all that use it; and whether nothing says what one of them read.
        (StartedReads Own, IReadOnlyList<StartedReads> Through, bool Untold) ReadBy(IEnumerable<object> targets, IReadOnlyList<string> sources)
        {
            var own = sources.ToHashSet(paths);
            var files = targets.SelectMany(target => compiledOf[target]).Distinct(paths).ToList();
            var through = files.SelectMany(file => Work.Each(read.Through.GetValueOrDefault(file, []))).Distinct(paths).Where(read.By.ContainsKey).ToList();

            return (
                Reads(files.SelectMany(file => Work.Each(read.Of.GetValueOrDefault(file, []))).Distinct(paths).Where(file => !own.Contains(file))),
                [.. through.Select(made => throughBy.TryGetValue(made, out var known) ? known : throughBy[made] = Reads(Work.Each(read.By[made]).Distinct(paths)))],
                read.Untold is not { } untold || files.Any(untold.Contains));
        }

        // Those that are compiled by themselves or that a program begins in, and the rest.
        StartedReads Reads(IEnumerable<string> met)
        {
            var files = met.ToList();

            return new StartedReads([.. files.Where(read.Compiled.Contains)], [.. files.Where(file => !read.Compiled.Contains(file))]);
        }

        // By each source, what its compile read of the files on the changes' ways and of those that define what they name; by each precompiled
        // header, the same of the compile that made it; and which of the files asked of are compiled by themselves or begin a program.
        async Task<(ReadFiles Read, string? Unread)> ReadAsync()
        {
            var compiled = sourcesOf.Values.SelectMany(sources => sources).ToHashSet(paths);

            if (tests.Reached is not { Places.Count: > 0 } answer || programs.Made.Count == 0)
            {
                return (new ReadFiles(new(paths), new(paths), new(paths), compiled, null), null);
            }

            compiled.UnionWith(answer.Programs);

            var asked = new Dictionary<string, string>(paths);

            foreach (var file in Work.Each(answer.Places.SelectMany(place => place.Files.Concat(place.Defined))).Distinct(paths))
            {
                asked[SpeltPath.ByName(file, tests.Tree)] = file;
                asked[SpeltPath.ByName(file, tree.Value)] = file;
            }

            if (await tests.Compiled(cancellationToken).ConfigureAwait(false) is not { } compiles)
            {
                return (
                    new ReadFiles(new(paths), new(paths), new(paths), compiled, null),
                    asked.Values.Any(compiled.Contains) ? "what the build's sources include is told by ninja and by make alone, and neither says it of this build" : null);
            }

            var told = new ReadFiles(new(paths), new(paths), new(paths), compiled, new(paths));
            var used = compiles.SelectMany(compile => compile.Through).ToHashSet(paths);

            foreach (var compile in compiles)
            {
                var source = Named(compile.Source) ?? compile.Source;

                if (!compile.Told)
                {
                    told.Untold!.Add(source);
                }

                foreach (var made in Work.Each(compile.Through))
                {
                    Into(told.Through, source).Add(made);
                }

                foreach (var file in Work.Each(compile.Read))
                {
                    if (asked.TryGetValue(file, out var met) && !paths.Equals(met, source))
                    {
                        Into(told.Of, source).Add(met);

                        if (compile.Made is { } by && used.Contains(by))
                        {
                            Into(told.By, by).Add(met);
                        }
                    }
                }
            }

            return (told, null);

            static List<string> Into(Dictionary<string, List<string>> of, string key)
            {
                if (!of.TryGetValue(key, out var held))
                {
                    of[key] = held = [];
                }

                return held;
            }
        }

        // A file of the tree by its path from the root, by what its path says, else by where its links lead; null for one of
        // the build's own, and one outside the tree.
        string? Named(string whole)
        {
            if (tests.BuildDirectory is { } build && SpeltPath.Holds(build, whole, comparison))
            {
                return null;
            }

            var (root, path) = SpeltPath.Holds(tests.Tree, whole, comparison) ? (tests.Tree, whole) : (tree.Value, real.Of(whole));

            return PathContainment.IsBelow(root, path, comparison) ? PathContainment.Forward(SpeltPath.Relative(root, path, comparison)) : null;
        }
    }

    /// <summary>What the compiles of a build read, of the files asked of.</summary>
    /// <param name="Of">By each source, what its compile read.</param>
    /// <param name="Through">By each source, what another compile made that its compile read by, a precompiled header.</param>
    /// <param name="By">By each of those, what the compile that made it read.</param>
    /// <param name="Compiled">The files that are compiled by themselves, or that a program begins in.</param>
    /// <param name="Untold">The sources whose compile does not say what it read; null where none was asked, or none says.</param>
    private sealed record ReadFiles(
        Dictionary<string, List<string>> Of,
        Dictionary<string, List<string>> Through,
        Dictionary<string, List<string>> By,
        HashSet<string> Compiled,
        HashSet<string>? Untold);

    /// <summary>
    /// A listing's entries by the programs they start (<see cref="TestListing.Programs"/>), made once for it in steps linear
    /// in the entries, the names they choose and the files of what they start: each listing of a program once, and
    /// of each the entries that choose each of its names and those that hold whatever it holds; and what the entries start
    /// (<see cref="TestListing.Started"/>) by each file it is made of.
    /// </summary>
    private sealed class Entries
    {
        private readonly Dictionary<string, List<Started>> _madeOf;
        private readonly Dictionary<string, List<List<Started>>> _readBy;

        private Entries(TestListing listing)
        {
            _madeOf = new(listing.Started.Files);
            _readBy = new(listing.Started.Files);

            var programs = new Dictionary<TestListing, Program>(ReferenceEqualityComparer.Instance);
            var place = new Dictionary<TestUnit, int>(ReferenceEqualityComparer.Instance);

            var startedBy = listing.Started.Made.ToDictionary<StartedProgram, StartedProgram, Started>(program => program, program => new Started(program), ReferenceEqualityComparer.Instance);
            var untold = new List<(string Unit, string Why)>();

            for (var at = 0; at < listing.Units.Count; at++)
            {
                Work.Step();

                var entry = listing.Units[at];

                place.TryAdd(entry, at);

                var known = listing.Programs.TryGetValue(entry.Name, out var started);

                foreach (var program in listing.Started.Of.GetValueOrDefault(entry.Name) ?? [])
                {
                    Work.Step();

                    if (!startedBy.TryGetValue(program, out var by))
                    {
                        startedBy[program] = by = new Started(program);
                    }

                    (known ? by.Listed : by.Unlisted).Add(entry);
                }

                if (!known && listing.Started.Untold.TryGetValue(entry.Name, out var why))
                {
                    untold.Add((entry.Name, why));
                }

                foreach (var program in started ?? [])
                {
                    if (!programs.TryGetValue(program.Listing, out var own))
                    {
                        programs[program.Listing] = own = new Program(program.Strategy, program.Listing);
                    }

                    if (program.Chosen is not { } chosen)
                    {
                        own.Whole.Add(entry);
                        continue;
                    }

                    foreach (var name in chosen)
                    {
                        Work.Step();

                        if (!own.Choosing.TryGetValue(name, out var choosing))
                        {
                            own.Choosing[name] = choosing = [];
                        }

                        choosing.Add(entry);
                    }
                }
            }

            var owner = new Dictionary<TestUnit, Program>(ReferenceEqualityComparer.Instance);

            foreach (var program in programs.Values)
            {
                foreach (var unit in program.Listing.Units)
                {
                    Work.Step();
                    owner[unit] = program;
                }
            }

            // The listings of one strategy that start in one place are asked as one, their units together - and their words
            // of each unit, where each listing says it has one a unit (TestListing.AboutEachUnit) - so a test asks each
            // strategy once, however many programs.
            Groups =
            [
                .. programs.Values
                    .GroupBy(program => (program.Strategy, program.Listing.StartsIn, program.Listing.AboutEachUnit))
                    .Select(same => new Group(
                        same.Key.Strategy,
                        new TestListing([.. same.SelectMany(program => program.Listing.Units)], same.Key.AboutEachUnit ? [.. same.SelectMany(program => program.Listing.About)] : [])
                        {
                            StartsIn = same.Key.StartsIn,
                            AboutEachUnit = same.Key.AboutEachUnit,
                        })),
            ];
            Owner = owner;
            Place = place;
            Untold = untold;

            Starts = [.. startedBy.Values.Where(started => started.Program.Target is not null)];

            var reading = new Dictionary<StartedReads, List<Started>>(ReferenceEqualityComparer.Instance);

            foreach (var by in startedBy.Values)
            {
                foreach (var file in by.Program.Sources.Concat(by.Program.Included).Concat(by.Program.Read))
                {
                    Work.Step();
                    Into(_madeOf, file).Add(by);
                }

                foreach (var part in by.Program.Through)
                {
                    Work.Step();

                    if (!reading.TryGetValue(part, out var readers))
                    {
                        reading[part] = readers = [];

                        foreach (var file in Work.Each(part.Included.Concat(part.Read)))
                        {
                            Into(_readBy, file).Add(readers);
                        }
                    }

                    readers.Add(by);
                }
            }

            static List<TItem> Into<TKey, TItem>(Dictionary<TKey, List<TItem>> of, TKey key)
                where TKey : notnull
            {
                if (!of.TryGetValue(key, out var held))
                {
                    of[key] = held = [];
                }

                return held;
            }
        }

        /// <summary>The listings of the programs the entries start, those of one strategy and one place as one.</summary>
        public IReadOnlyList<Group> Groups { get; }

        /// <summary>The program each unit of those listings is of.</summary>
        public IReadOnlyDictionary<TestUnit, Program> Owner { get; }

        /// <summary>Each entry no strategy lists the program of and nothing says what it starts, by its name, with why, in the listing's order.</summary>
        public IReadOnlyList<(string Unit, string Why)> Untold { get; }

        /// <summary>What is made of the file at <paramref name="path"/>, from the tree's root, with what starts it.</summary>
        /// <param name="path">The file.</param>
        public IReadOnlyList<Started> MadeOf(string path) => _madeOf.TryGetValue(path, out var made) ? made : [];

        /// <summary>What is made of the file at <paramref name="path"/>, by a precompiled header among it.</summary>
        /// <param name="path">The file.</param>
        public IEnumerable<Started> Reading(string path) => MadeOf(path).Concat((_readBy.GetValueOrDefault(path) ?? []).SelectMany(readers => readers));

        /// <summary>Each program of the build, with what starts it.</summary>
        public IReadOnlyList<Started> Starts { get; }

        /// <summary>Each entry's place in the listing, the first where it is listed twice.</summary>
        public IReadOnlyDictionary<TestUnit, int> Place { get; }

        /// <summary>Indexes <paramref name="listing"/>.</summary>
        /// <param name="listing">A listing of ctest's.</param>
        public static Entries Of(TestListing listing) => new(listing);
    }

    /// <summary>A program the entries may start, or a file of the tree one does, with the entries that do.</summary>
    /// <param name="Program">What is started.</param>
    private sealed record Started(StartedProgram Program)
    {
        /// <summary>The entries that start it whose tests a strategy lists: each runs those it chooses.</summary>
        public List<TestUnit> Listed { get; } = [];

        /// <summary>The entries that start it and no strategy lists the tests of: each runs it whole.</summary>
        public List<TestUnit> Unlisted { get; } = [];
    }

    /// <summary>The listings of one strategy's programs that start in one place, as one listing.</summary>
    /// <param name="Strategy">The strategy that listed them.</param>
    /// <param name="Listing">Their units together.</param>
    private sealed record Group(ITestShardStrategy Strategy, TestListing Listing);

    /// <summary>One program's listing, as several entries may start it, with the entries that start it.</summary>
    /// <param name="Strategy">The strategy that listed it.</param>
    /// <param name="Listing">What it listed.</param>
    private sealed record Program(ITestShardStrategy Strategy, TestListing Listing)
    {
        /// <summary>The entries that hold whatever it holds: their own filter is not read here.</summary>
        public List<TestUnit> Whole { get; } = [];

        /// <summary>The entries that choose each of its names by their own filter.</summary>
        public Dictionary<string, List<TestUnit>> Choosing { get; } = new(StringComparer.Ordinal);
    }

    /// <summary>
    /// What the program of each entry is, as the one strategy whose <see cref="ITestShardStrategy.Matches"/> holds for the
    /// entry's own command listed it - asked once for each program, its filter and its reports taken off, where the strategy
    /// reads that filter here, else once for each command, its reports taken off (<see cref="ITestShardStrategy.Unreported"/>),
    /// by that strategy's own listing, which runs no test - and the names of the entries no strategy can say that of: one
    /// whose command no strategy, or more than one, knows; one whose listing it would refuse
    /// (<see cref="ITestShardStrategy.ListingProblem"/>) - its program where its filter is read here, else as it stands - but
    /// never for where a report is written, which no listing writes; one that sets its own environment or names no directory
    /// it starts in, which the listing could not start as ctest does; and one whose listing failed, however it did.
    /// </summary>
    /// <param name="tests">The leg's tests.</param>
    /// <param name="listed">The entries ctest listed.</param>
    /// <param name="cancellationToken">Stops the listings.</param>
    private static async Task<(IReadOnlyDictionary<string, IReadOnlyList<ProgramListing>> Programs, IReadOnlyList<string> Unknown)> ProgramsAsync(
        SplitTests tests,
        IReadOnlyList<CtestTest> listed,
        CancellationToken cancellationToken)
    {
        var asked = new Dictionary<string, Listed?>(StringComparer.Ordinal);
        var programs = new Dictionary<string, List<ProgramListing>>(StringComparer.Ordinal);
        var unknown = new List<string>();
        var unknownNames = new HashSet<string>(StringComparer.Ordinal);

        foreach (var entry in listed)
        {
            var program = await ProgramOfAsync(tests, entry, asked, cancellationToken).ConfigureAwait(false);

            if (program is null)
            {
                if (unknownNames.Add(entry.Name))
                {
                    unknown.Add(entry.Name);
                }

                continue;
            }

            if (!programs.TryGetValue(entry.Name, out var held))
            {
                programs[entry.Name] = held = [];
            }

            held.Add(program);
        }

        // A name one of whose entries is unknown is unknown whole: any of them may be the one that holds a test.
        return (
            programs.Where(name => !unknownNames.Contains(name.Key)).ToDictionary(name => name.Key, name => (IReadOnlyList<ProgramListing>)name.Value, StringComparer.Ordinal),
            unknown);
    }

    /// <summary>What one command listed, and how the entries that start its program choose of it; none where they are not read here.</summary>
    /// <param name="Listing">What it listed.</param>
    /// <param name="Chooser">What each entry chooses of it (<see cref="IReadsItsFilter.Chooser"/>).</param>
    private sealed record Listed(TestListing Listing, Func<SplitTests, IReadOnlySet<string>?>? Chooser);

    /// <summary>The entry's program as its one strategy listed it; null where no strategy can say (<see cref="ProgramsAsync"/>).</summary>
    private static async Task<ProgramListing?> ProgramOfAsync(SplitTests tests, CtestTest entry, Dictionary<string, Listed?> asked, CancellationToken cancellationToken)
    {
        if (entry.Command is not { Count: > 0 } whole
            || entry.Property("ENVIRONMENT") is not null
            || entry.Property("ENVIRONMENT_MODIFICATION") is not null
            || entry.Property("WORKING_DIRECTORY")?.Value.Shown is not [var start])
        {
            return null;
        }

        var own = Starting(tests, new TestCommand(whole[0], [.. whole.Skip(1)], tests.Command.Environment, start));
        var serving = TestShardStrategies.Serving([.. TestShardStrategies.All.Where(strategy => strategy is not CtestShards)], own);

        if (serving is not [var strategy])
        {
            return null;
        }

        // The program the entry starts, choosing every test and writing no report of its own, listed once for every entry
        // that starts it, and the entry's own filter read of that listing - what would refuse the program's listing refuses
        // the entry; else, where the filter is one not read here, the entry's own command, its reports taken off. Where an
        // entry has its reports written is no listing's: a shard's refusal of that refuses no entry.
        if (strategy is IReadsItsFilter reads && reads.Unfiltered(own) is { } unfiltered)
        {
            var program = Starting(own, unfiltered);

            if (strategy.ListingProblem(program) is not null
                || await ListedAsync(program, strategy, reads, asked, cancellationToken).ConfigureAwait(false) is not { Chooser: { } chooser } listed)
            {
                return null;
            }

            if (chooser(own) is { } chosen)
            {
                return new ProgramListing(strategy, listed.Listing) { Chosen = chosen };
            }
        }

        var itself = Starting(own, strategy.Unreported(own));

        return strategy.ListingProblem(itself) is null && await ListedAsync(itself, strategy, null, asked, cancellationToken).ConfigureAwait(false) is { } listedItself
            ? new ProgramListing(strategy, listedItself.Listing)
            : null;
    }

    /// <summary>
    /// The leg's tests as <paramref name="command"/> runs them, from where it starts - its test applications too, as where no
    /// build says otherwise a leg's are (<see cref="SplitTests.ApplicationsStart"/>): ctest starts the entry's program there.
    /// </summary>
    /// <param name="tests">The leg's tests, or an entry's.</param>
    /// <param name="command">The command, with the directory it starts in.</param>
    private static SplitTests Starting(SplitTests tests, TestCommand command)
        => tests with
        {
            Invocation = tests.Invocation with
            {
                Runner = command.Program,
                Args = command.Arguments,
                FilterArg = null,
                ExcludeArg = null,
                LabelArg = null,
                WorkingDirectory = command.WorkingDirectory,
                Shard = null,
            },
            Command = command,
            Start = command.WorkingDirectory!,
            ApplicationsStart = command.WorkingDirectory,
        };

    /// <summary>
    /// What <paramref name="strategy"/> lists of <paramref name="own"/>'s command, asked once for each command and the
    /// directory it starts in, with how the entries that start it choose of it where <paramref name="reads"/> says;
    /// null where the listing failed, however it did.
    /// </summary>
    private static async Task<Listed?> ListedAsync(SplitTests own, ITestShardStrategy strategy, IReadsItsFilter? reads, Dictionary<string, Listed?> asked, CancellationToken cancellationToken)
    {
        var key = string.Join('\n', [strategy.Runner, own.Start, own.Command.Program, .. own.Command.Arguments]);

        if (asked.TryGetValue(key, out var known))
        {
            return known;
        }

        Listed? found = null;

        try
        {
            var listing = reads is null
                ? await strategy.ListAsync(own, cancellationToken).ConfigureAwait(false)
                : await reads.ProgramAsync(own, cancellationToken).ConfigureAwait(false);

            found = new Listed(listing, reads?.Chooser(own, listing));
        }
        catch (Exception failed) when (KnownCauses.FileFailure(failed) || KnownCauses.Answerable(failed) || failed is JsonException or XmlException or NotSupportedException)
        {
            // A program whose listing failed - refused, or unable to read or write what it reads - says nothing of what it
            // holds: its entry is unknown, and is told by what its program is made of alone.
        }

        asked[key] = found;
        return found;
    }

    /// <inheritdoc/>
    public IReadOnlyList<ShardRun> Give(SplitTests tests, TestListing listing, IReadOnlyList<TestUnit> units, Func<ShardRun> next)
    {
        ArgumentNullException.ThrowIfNull(tests);
        ArgumentNullException.ThrowIfNull(listing);
        ArgumentNullException.ThrowIfNull(units);
        ArgumentNullException.ThrowIfNull(next);
        ArgumentOutOfRangeException.ThrowIfZero(units.Count);

        var version = Version.Parse(listing.About[0]);

        // A line holds no end of a line: a name with one is given as every name is to a ctest that reads no file.
        if (version >= ReadsAFile && !units.Any(unit => unit.Name.AsSpan().IndexOfAny('\r', '\n') >= 0))
        {
            var run = next();

            tests.Write(run.Given, string.Concat(units.Select(unit => unit.Name + "\n")), CancellationToken.None);

            return [Reported(tests, run.With(FileOption, run.Given))];
        }

        // Why they are given by a pattern, and what would have them given in a file.
        var (why, instead) = version < ReadsAFile
            ? ($"ctest {version} reads no file of the tests it is given", $"Use ctest {ReadsAFile} or later, which does.")
            : ("ctest reads no name of several lines from a file of the tests it is given", "Give it a name of one line.");

        if (Widens(tests) is { } widens)
        {
            throw new HarnessException(
                HarnessExit.CommandFailed,
                $"{why}, and {widens}, beside which a pattern of them may choose others. Nothing of them was run. {instead}");
        }

        const string begins = "^(", ends = ")$";

        var runs = GivenText.Divide(
            GivenText.Whole(units).Select(part => part.Select(unit => Escaped(unit.Name)).ToList()),
            group => group.Sum(name => name.Length + 1),
            begins.Length + ends.Length,
            out var tooLong);

        if (runs is null)
        {
            throw new HarnessException(
                HarnessExit.CommandFailed,
                $"{why}, and "
                + (tooLong!.Count == 1 ? "the name of one of them is" : $"the names of {tooLong.Count} of them, which must run in one ctest, are")
                + $" longer than one command line holds. Nothing of them was run. {instead}");
        }

        return [.. runs.Select(run => Reported(tests, next().With(Ctest.FilterArg, begins + string.Join('|', run.SelectMany(group => group)) + ends)))];
    }

    /// <inheritdoc/>
    public IEnumerable<string> ListedAs(ReportedTest test)
    {
        ArgumentNullException.ThrowIfNull(test);

        return [test.Joined];
    }

    /// <summary>
    /// <paramref name="run"/>, reporting each test into its own results directory where its command does not already, and
    /// failing over no tests never: ctest counts a disabled one as none, so a shard that holds nothing else would fail
    /// where the whole run passes. Its report still names each, and what it was given and did not report is red.
    /// </summary>
    private static ShardRun Reported(SplitTests tests, ShardRun run)
    {
        var named = Ctest.Values(run.Command.Arguments, [ReportOption]).Values.LastOrDefault();
        var report = named ?? Path.Combine(run.Results, ReportName);

        return (named is null ? run.With(ReportOption, report) : run).With(OfNoTests) with { Report = ShardReports.At(tests, report) };
    }

    /// <summary>
    /// What in the leg's command may have ctest choose other tests than a pattern after it does, as no file does; null
    /// where nothing would.
    /// </summary>
    private static string? Widens(SplitTests tests)
    {
        var (program, args) = (tests.Command.Program, tests.Command.Arguments);

        if (Ctest.Unites(program, args))
        {
            return $"its args give '{args.First(argument => Ctest.Unites(program, [argument]))}'";
        }

        if (Ctest.ChoosesByIndex(program, args))
        {
            return $"its args give '{args.First(argument => Ctest.ChoosesByIndex(program, [argument, string.Empty]))}'";
        }

        if (Ctest.PresetIn(program, args) is not { } preset)
        {
            return null;
        }

        return CtestPresets.FiltersOf(tests.Files, tests.Start, preset) switch
        {
            (_, { } unread) => $"its test preset '{preset}' cannot be read to say what it chooses, for {unread}",
            ({ } filters, _) when filters.Contains(CtestPresets.Union) => $"its test preset '{preset}' takes the union of what its filters choose",
            ({ } filters, _) when filters.Contains(Ctest.ByNamePresetFilter) => $"its test preset '{preset}' chooses tests by name itself",
            ({ } filters, _) when filters.Contains(Ctest.ByIndexPresetFilter) => $"its test preset '{preset}' chooses tests by their numbers",
            _ => null,
        };
    }

    /// <summary>Which ctest the leg's tests run on.</summary>
    private static async Task<Version> VersionAsync(SplitTests tests, CancellationToken cancellationToken)
    {
        var answer = await tests.Ask(tests.Command with { Arguments = ["--version"] }, cancellationToken).ConfigureAwait(false);

        return VersionLine.Match(answer.Output) is { Success: true } found && Version.TryParse(found.Groups["version"].Value, out var version)
            ? version
            : throw new HarnessException(
                HarnessExit.CommandFailed,
                $"ctest did not say which version it is - {answer.Said} - so nothing says how it is given the tests of a shard. No test was run.");
    }

    /// <summary><paramref name="name"/> as a pattern that matches it alone.</summary>
    private static string Escaped(string name)
    {
        var escaped = new StringBuilder(name.Length);

        foreach (var character in name)
        {
            if (Special.Contains(character, StringComparison.Ordinal))
            {
                escaped.Append('\\');
            }

            escaped.Append(character);
        }

        return escaped.ToString();
    }

    /// <summary>
    /// A unit for each name ctest lists, those it must run in one process told so: tests tied one to the next, by anything
    /// that ties two, are one group to its end, and a group one of whose tests must run serially does so whole.
    /// </summary>
    private static IReadOnlyList<TestUnit> UnitsOf(IReadOnlyList<CtestTest> tests)
    {
        var named = new Dictionary<string, List<CtestTest>>(StringComparer.Ordinal);
        var names = new List<string>();

        foreach (var test in tests)
        {
            if (!named.TryGetValue(test.Name, out var alike))
            {
                named[test.Name] = alike = [];
                names.Add(test.Name);
            }

            alike.Add(test);
        }

        // A fixture nothing chosen sets up or cleans up ties no two tests: there is nothing for each shard to do again.
        var fixtures = tests
            .SelectMany(test => Shown(test, "FIXTURES_SETUP").Concat(Shown(test, "FIXTURES_CLEANUP")))
            .ToHashSet(StringComparer.Ordinal);

        var ties = new Ties();
        var tiedBy = new Dictionary<(string What, string Named), string>();

        foreach (var test in tests)
        {
            foreach (var dependency in Shown(test, "DEPENDS").Where(named.ContainsKey))
            {
                ties.Tie(test.Name, dependency);
            }

            var by = Shown(test, "RESOURCE_LOCK").Select(resource => (What: "lock", Named: resource))
                .Concat(new[] { "FIXTURES_SETUP", "FIXTURES_REQUIRED", "FIXTURES_CLEANUP" }
                    .SelectMany(property => Shown(test, property))
                    .Where(fixtures.Contains)
                    .Select(fixture => (What: "fixture", Named: fixture)))
                .Concat(test.Property("RESOURCE_GROUPS") is null ? [] : [(What: "groups", Named: string.Empty)]);

            foreach (var tie in by)
            {
                if (!tiedBy.TryAdd(tie, test.Name))
                {
                    ties.Tie(test.Name, tiedBy[tie]);
                }
            }
        }

        var groups = names.GroupBy(ties.Of, StringComparer.Ordinal).ToDictionary(group => group.Key, group => group.ToList(), StringComparer.Ordinal);
        var alone = groups
            .Where(group => group.Value.Any(name => named[name].Any(test => Shown(test, "RUN_SERIAL") is ["true"])))
            .Select(group => group.Key)
            .ToHashSet(StringComparer.Ordinal);

        return
        [
            .. names.Select(name => new TestUnit(name, [.. named[name].Select(test => new ListedTest(test.Name, test.Name) { Off = Shown(test, "DISABLED") is ["true"] })])
            {
                Together = groups[ties.Of(name)] is { Count: > 1 } group ? group[0] : null,
                Fixtures = FixturesOf(name),
                Alone = alone.Contains(ties.Of(name)),
            }),
        ];

        UnitFixtures? FixturesOf(string name)
        {
            var fixtures = new UnitFixtures($"ctest:{name}", $"ctest's '{name}'", All("FIXTURES_SETUP"), All("FIXTURES_REQUIRED"), All("FIXTURES_CLEANUP"));

            return fixtures.SetsUp.Count + fixtures.Needs.Count + fixtures.CleansUp.Count > 0 ? fixtures : null;

            IReadOnlyList<string> All(string property) => [.. named[name].SelectMany(test => Shown(test, property)).Distinct(StringComparer.Ordinal)];
        }

        static IReadOnlyList<string> Shown(CtestTest test, string property) => test.Property(property)?.Value.Shown ?? [];
    }
}
