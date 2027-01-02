using System.Text;
using System.Xml;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Mutations;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Results;
using DssHarness.Core.Testing.Affected;

namespace DssHarness.Core.Testing.Shards;

/// <summary>
/// A Catch2 program's tests in shards, each test case a unit: listed by its <c>--list-tests</c>, given by their names in a
/// file, and read back from its XML report. Catch2 3 only, and known by the options only it takes, or by one of its
/// options given its value after a blank in one argument, as only its parser reads one and <c>catch_discover_tests</c>
/// gives each entry its <c>--order decl</c> (<see cref="OwnProgram"/>).
/// </summary>
/// <remarks>
/// <para>
/// Read from the source and the documentation of Catch2 3.16.1; measured end to end with 3.16.1, of its two-file form,
/// on Windows - the listing of a project of tests, the file of names each shard is given and the report each wrote,
/// held to the run that was not split - and the rest was not. A listing is of what the command's own specs choose, its
/// hidden tests only where one chooses them, whatever shard it is told it is, and Catch2's XML reporter writes it as
/// XML: to a file, which is read, and printed beside it, where one program prints one. Where the command starts several
/// programs, each writes over the file the one before it wrote, and as many are printed. Only on Windows does it read a
/// spec that begins with <c>/</c> as an option. A name is matched whatever the case of its ASCII letters and the blanks
/// around it, so names that differ in those alone run together. Two specs given apart are read as one that both must
/// match, a file of them as ones any of which may; so each shard is given its names in such a file, in place of the
/// command's own specs and file. A ctest entry's own specs are read here as Catch2 reads them (<see cref="IReadsItsFilter"/>). There each is in quotes, with <c>\</c> before the characters Catch2 reads as its own in them; a <c>*</c> at
/// either end of a name, <c>exclude:</c> at its start, and an empty name are read as its own there too, so a test named
/// so can be given no way.
/// </para>
/// <para>
/// Its JUnit report holds a case for each section that asserts something, and none of a test that asserts nothing, so it
/// shows no test ran; its own XML report holds each test once, as it starts. Catch2 fails a run none of whose tests ran,
/// or each of which was skipped, unless it is asked not to, as each shard is. Its XML report says what a test took only
/// where <c>--durations yes</c> asks it to, though its JUnit report always does; of an option that is given twice it seems
/// to refuse the second, so none its command gives is added. Its own split, by <c>--shard-count</c> and
/// <c>--shard-index</c>, is never used: nothing would say which tests each shard is to run.
/// </para>
/// </remarks>
public sealed class Catch2Shards : ITestShardStrategy, IOwnOptions, IReadsItsFilter
{
    /// <summary>What a run's report is called.</summary>
    public const string ReportName = "catch2-shard.xml";

    private const string ListName = "catch2-list.xml";
    private const string Reporter = "--reporter";
    private const string Out = "--out";
    private const string InputFile = "--input-file";
    private const string Durations = "--durations";
    private const string NoTestsPass = "--allow-running-no-tests";
    private const string NoThrow = "--nothrow";

    /// <summary>What is between a test case's name and its tags in the listing's <see cref="TestListing.About"/>: a line's end, which no name it lists holds.</summary>
    private const string Tagged = "\n";

    /// <summary>How a reporter is given the file it writes, after its name.</summary>
    private const string ReporterOut = "::out=";

    /// <summary>How a listing its XML reporter writes begins: its root.</summary>
    private const string ListingRoot = "<MatchingTests";

    /// <summary>What Catch2 reads as its own in quotes.</summary>
    private const string Special = "\\\",";

    /// <summary>What Catch2 takes for a blank at either end of a name.</summary>
    private static readonly char[] Blanks = [' ', '\t', '\r', '\n'];

    /// <summary>
    /// What Catch2 reads an option's value after, in the option's own argument: the first blank, <c>:</c> or <c>=</c> in it
    /// (<c>find_first_separator</c>), so <c>--reporter junit</c> given as one argument - as <c>catch_discover_tests</c>
    /// gives an entry its reporter and its <c>--out</c> - is that reporter.
    /// </summary>
    private const string Separators = " :=";

    /// <summary>Each option of one letter, by its whole name: before what reads it as the type is made.</summary>
    private static Dictionary<string, string> Whole { get; } = new(StringComparer.Ordinal)
    {
        ["-o"] = Out,
        ["-r"] = Reporter,
        ["-n"] = "--name",
        ["-x"] = "--abortx",
        ["-w"] = "--warn",
        ["-d"] = Durations,
        ["-D"] = "--min-duration",
        ["-f"] = InputFile,
        ["-c"] = "--section",
        ["-g"] = "--generator-index",
        ["-p"] = "--path-filter",
        ["-v"] = "--verbosity",
        ["-s"] = "--success",
        ["-b"] = "--break",
        ["-e"] = "--nothrow",
        ["-i"] = "--invisibles",
        ["-#"] = "--filenames-as-tags",
        ["-a"] = "--abort",
        ["-h"] = "--help",
        ["-?"] = "--help",
    };

    private static readonly RunnerOptions Options = new()
    {
        // Handed no name in place of its command's own targets but '*', which begins as no option does: a shard's tests are
        // chosen by a file of them.
        Place = TargetPlace.Unsaid,
        Valued = RunnerOptions.Set(
            "--out --reporter --name --abortx --warn --durations --min-duration --input-file --section --generator-index "
            + "--path-filter --verbosity --order --rng-seed --colour-mode --wait-for-keypress --benchmark-samples "
            + "--benchmark-resamples --benchmark-confidence-interval --benchmark-warmup-time --shard-count --shard-index "
            + "--premature-exit-guard-file"),
        Flags = RunnerOptions.Set(
            "--success --break --nothrow --invisibles --filenames-as-tags --abort --list-tests --list-tags --list-reporters "
            + "--list-listeners --skip-benchmarks --benchmark-no-analysis --libidentify --allow-running-no-tests --help"),
        Joins = Separators,
        TakesOptions = true,
        Named = option => Whole.GetValueOrDefault(option, option),
    };

    /// <summary>What only Catch2's programs take, beside a reporter given its own file.</summary>
    private static readonly IReadOnlySet<string> OwnOptions = RunnerOptions.Set(
        "--allow-running-no-tests --rng-seed --skip-benchmarks --benchmark-samples --benchmark-resamples "
        + "--benchmark-confidence-interval --benchmark-warmup-time --benchmark-no-analysis --generator-index "
        + "--wait-for-keypress --premature-exit-guard-file --filenames-as-tags --libidentify");

    private static readonly Dictionary<string, string> Refused = new(StringComparer.Ordinal)
    {
        ["--shard-count"] = Splits,
        ["--shard-index"] = Splits,
    };

    private const string Splits = "which splits its tests again in each shard";

    /// <summary>What a Catch2 built with its Bazel support runs in place of the specs it is given, where it is set.</summary>
    private const string BazelSpec = "TESTBRIDGE_TEST_ONLY";

    /// <summary>What a Catch2 built with its Bazel support writes a JUnit report to, beside its other reports, where it is set.</summary>
    private const string BazelReport = "XML_OUTPUT_FILE";

    /// <summary>What a Catch2 built with its Bazel support splits its tests by, where all are set.</summary>
    private static readonly string[] BazelShards = ["TEST_SHARD_INDEX", "TEST_TOTAL_SHARDS", "TEST_SHARD_STATUS_FILE"];

    /// <summary>
    /// How a file of specs is read: its bytes as UTF-8, as Catch2 reads them - a byte order mark kept, as the first line's
    /// own - and none that is no UTF-8, which no name it lists can be.
    /// </summary>
    private static readonly UTF8Encoding SpecsText = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <inheritdoc/>
    public string Runner => "Catch2";

    /// <inheritdoc/>
    public string? TakesWhole => null;

    /// <summary>The releases of Catch2 whose own code was read for what a run of it ends with.</summary>
    private static readonly RunnerReleases Releases = RunnerReleases.Lines("Catch2", new Version(3, 16));

    /// <summary>What Catch2 ends with where a test failed (<c>TestFailureExitCode</c>).</summary>
    private const int Failed = 42;

    /// <inheritdoc/>
    /// <remarks>
    /// Read of 3.16.1's own code (<c>Session::runInternal</c>): it ends 42 only where an assertion failed in a test, or a test
    /// was failed for asserting nothing or for passing against its tag, each of which its XML report says of that test - and
    /// its JUnit report does not - and with codes of their own otherwise: 1 at an error, 2 where it ran no test, 3 where a spec
    /// matched none, 4 where each was skipped, 5 and 6 for a spec or a reporter it cannot read. No other end of a program is
    /// 42: what fails it once its tests ended, a sanitizer's report of a leak among them, ends it otherwise.
    /// </remarks>
    public string? Tells
        => $"its exit code {Failed}, which it ends with where a test failed - and with none of its other codes: 1 at an error, 2 where it ran no test, 3 where a spec matched none, 4 where each "
            + $"test was skipped, 5 and 6 for a spec or a reporter it cannot read - where its own XML report was written by a final release {Releases.Said} and holds an outcome of each test it was dealt";

    /// <inheritdoc/>
    public bool FailsWith(int? code) => code == Failed;

    /// <inheritdoc/>
    public Task<string?> BeyondAsync(RedRunEnded ended, CancellationToken cancellationToken) => Task.FromResult(Beyond(ended));

    /// <summary>Why a run that failed, as <paramref name="ended"/> says, may have failed beyond its red tests; <see langword="null"/> where it did not (<see cref="Tells"/>).</summary>
    private static string? Beyond(RedRunEnded ended)
    {
        ArgumentNullException.ThrowIfNull(ended);

        if (ended.ExitCode != Failed)
        {
            return $"Catch2 ended {ended.Code}, and it ends {Failed} where a test failed";
        }

        string? version = null;
        var why = ended.Unreported
            ?? ShardReports.SaysOfItsRun(ended.Tests.Files, ended.Tests.Root, ended.Report, stream =>
            {
                using var reader = JUnitReport.ReaderOf(new StreamReader(stream, Encoding.UTF8));

                version = reader.MoveToContent() == XmlNodeType.Element ? reader.GetAttribute("catch2-version") : null;
            })
            ?? (version is null ? "its report names no version of Catch2" : Releases.Unknown(version) is { } unknown ? $"its report was written by {unknown}" : null);

        return why is null ? null : $"Catch2 ends {Failed} where a test failed, and {why}";
    }

    /// <inheritdoc/>
    public IReadOnlyList<string> Frameworks => [Codebase.CodeTestFrameworks.Catch2];

    /// <inheritdoc/>
    /// <remarks>
    /// The test case of its name - a scenario's with what Catch2 puts before it, as the graph says it - and of a template test
    /// case every one Catch2 lists for it, <c>name - type</c>. Its tags are no part of its name. None where code makes its
    /// name, or it may be doctest's as well, which prints it otherwise.
    /// </remarks>
    public IEnumerable<TestUnit> Holding(TestListing listing, AffectedTest test)
    {
        ArgumentNullException.ThrowIfNull(listing);
        ArgumentNullException.ThrowIfNull(test);

        if (test.Name is not { } name)
        {
            return [];
        }

        return test.Cases ? ListingIndex.Sliced(listing, nameof(Catch2Shards), TemplateOf, TextSlice.Of(name)) : ListingIndex.Named(listing, name);
    }

    /// <summary>
    /// What a listed test case may be a template test case's case of: what its name holds before each <c> - </c> in it, each a
    /// slice of the name (<see cref="ListingIndex.Sliced"/>).
    /// </summary>
    private static IEnumerable<TextSlice> TemplateOf(string name, TextSlices slices)
    {
        for (var at = name.IndexOf(" - ", StringComparison.Ordinal); at >= 0; at = name.IndexOf(" - ", at + 1, StringComparison.Ordinal))
        {
            yield return slices.Slice(0, at);
        }
    }

    /// <inheritdoc/>
    public bool Matches(SplitTests tests)
    {
        ArgumentNullException.ThrowIfNull(tests);

        return OwnProgram.Takes(tests, this);
    }

    /// <inheritdoc/>
    /// <remarks>
    /// A reporter given a file of its own; an option only Catch2 takes; or one of its options by its whole name given its
    /// value after a blank in its own argument, which only Catch2's parser reads as an option and its value - another's
    /// reads the whole for a name - as <c>catch_discover_tests</c> gives each entry its <c>--order decl</c>, and its reporter
    /// and its <c>--out</c> where it names them (<c>CatchAddTests.cmake</c> of 3.16.1).
    /// </remarks>
    bool IOwnOptions.IsOwn(string argument)
        => argument.Contains(ReporterOut, StringComparison.Ordinal)
            || OwnOptions.Contains(argument.Split(Separators.ToCharArray())[0])
            || (argument.StartsWith("--", StringComparison.Ordinal)
                && argument.AsSpan().IndexOfAny(Separators) is > 2 and var at
                && argument[at] == ' '
                && Options.Valued.Contains(argument[..at]));

    /// <inheritdoc/>
    public string? Problem(SplitTests tests)
    {
        ArgumentNullException.ThrowIfNull(tests);

        var words = Options.Read(tests.Command.Arguments);

        return ListingProblem(tests)
            ?? (tests.Variable(BazelReport) is null
                ? null
                : $"its environment sets {BazelReport}, a JUnit report a Catch2 built with its Bazel support writes beside its own, which each shard would write over the others'")
            ?? words.Values(Reporter)
                .Select(reporter => reporter.Split("::").FirstOrDefault(part => part.StartsWith("out=", StringComparison.Ordinal)) is { } named ? named["out=".Length..] : null)
                .Concat(words.Values(Out))
                .Where(path => path is { Length: > 0 } and not "-" && path[0] != '%')
                .Select(path => ShardReports.Apart(tests, path!))
                .FirstOrDefault(problem => problem is not null);
    }

    /// <inheritdoc/>
    /// <remarks>
    /// Its reports, in args or its environment, are none of a listing's, which names its own in their place. What a Catch2
    /// built with its Bazel support (<c>CATCH_CONFIG_BAZEL_SUPPORT</c>) reads of its environment, as <c>readBazelEnvVars</c>
    /// does, refuses it, for nothing says how it was built: <c>TESTBRIDGE_TEST_ONLY</c>, which it runs in place of the specs it
    /// is given, and <c>TEST_SHARD_INDEX</c>, <c>TEST_TOTAL_SHARDS</c> and <c>TEST_SHARD_STATUS_FILE</c> all set, with which
    /// it splits its tests again; <c>BAZEL_TEST</c> has any Catch2 read them.
    /// </remarks>
    public string? ListingProblem(SplitTests tests)
    {
        ArgumentNullException.ThrowIfNull(tests);

        var words = Options.Read(tests.Command.Arguments);

        return words.UnclearProblem
            ?? words.Refused(Refused)
            ?? (tests.Variable("BAZEL_TEST") is null ? null : "its environment sets BAZEL_TEST, with which Catch2 takes its tests and its shards from Bazel")
            ?? (tests.Variable(BazelSpec) is null
                ? null
                : $"its environment sets {BazelSpec}, which a Catch2 built with its Bazel support runs in place of the specs it is given, and nothing here says how it was built")
            ?? (BazelShards.All(variable => tests.Variable(variable) is not null)
                ? $"its environment sets {string.Join(", ", BazelShards)}, with which a Catch2 built with its Bazel support splits its tests again in each shard"
                : null)
            ?? (PlatformNames.Same(tests.Platform, PlatformNames.Windows) && words.Targets.FirstOrDefault(target => target.StartsWith('/')) is { } slashed
                ? $"its args give '{slashed}', which Catch2 reads as an option on Windows: put it in quotes of its own, as in '\"{slashed}\"'"
                : null);
    }

    /// <inheritdoc/>
    /// <remarks>Its reporters and its <c>--out</c>, in any of their spellings, taken off.</remarks>
    public TestCommand Unreported(SplitTests tests)
    {
        ArgumentNullException.ThrowIfNull(tests);

        var words = Options.Read(tests.Command.Arguments);

        return words.UnclearProblem is null ? tests.Command with { Arguments = words.With([], null, Reporter, Out) } : tests.Command;
    }

    /// <inheritdoc/>
    public async Task<TestListing> ListAsync(SplitTests tests, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(tests);

        var words = Options.Read(tests.Command.Arguments);

        if (words.Targets.FirstOrDefault(target => tests.Files.FileExists(Path.GetFullPath(target, tests.Start))) is { } file)
        {
            throw Unlisted($"cannot be told from what starts it: its args name the file '{file}', which is no test of its. Start its program itself");
        }

        var list = Path.Combine(tests.Results, ListName);

        tests.Delete(list);

        // Written to a file, which is read, and printed beside it, which is counted.
        var answer = await tests.Ask(
            tests.Command with { Arguments = words.With(["--list-tests", $"{Reporter}=xml{ReporterOut}{list}", $"{Reporter}=xml{ReporterOut}-"], null, Reporter, Out) },
            cancellationToken).ConfigureAwait(false);

        if (answer.ExitCode != 0 || !tests.Wrote(list))
        {
            throw Unlisted($"did not list its tests as XML, as Catch2 3 does: {answer.Said}");
        }

        var names = new List<string>();
        var cases = new List<string>();

        if (Read(() => new StreamReader(tests.OpenRead(list), Encoding.UTF8), (name, tags) =>
            {
                names.Add(name);
                cases.Add($"{name}{Tagged}{tags}");
            }) is { } problem)
        {
            throw Unlisted($"could not list its tests: {problem}");
        }

        if (Listings(answer.Output) is not 1 and var printed)
        {
            throw Unlisted(
                $"printed {ReportText.Counted(printed, "list")} of its tests beside the one it wrote, where one program prints one - as where its command starts "
                + "more than one program, each writing over the list of the one before it, and runs tests no shard would be dealt. Start one test program itself");
        }

        if (names.FirstOrDefault(name => !Nameable(name)) is { } unnameable)
        {
            throw Unlisted($"lists '{unnameable}', and it chooses no test by a name that is empty, begins or ends with '*', begins with 'exclude:' or is of several lines. Give it another name");
        }

        var alike = names.Distinct(StringComparer.Ordinal).ToLookup(Folded, StringComparer.Ordinal);

        return new TestListing(
            [
                .. names.GroupBy(name => name, StringComparer.Ordinal).Select(same => new TestUnit(same.Key, [.. same.Select(name => new ListedTest(name, Quoted(name)))])
                {
                    Together = alike[Folded(same.Key)].Skip(1).Any() ? alike[Folded(same.Key)].First() : null,
                }),
            ],
            cases);

        static HarnessException Unlisted(string why) => new(HarnessExit.CommandFailed, $"Catch2 {why}. No test was run.");
    }

    /// <inheritdoc/>
    public IReadOnlyList<ShardRun> Give(SplitTests tests, TestListing listing, IReadOnlyList<TestUnit> units, Func<ShardRun> next)
    {
        ArgumentNullException.ThrowIfNull(tests);
        ArgumentNullException.ThrowIfNull(units);
        ArgumentNullException.ThrowIfNull(next);
        ArgumentOutOfRangeException.ThrowIfZero(units.Count);

        var run = next();
        var words = Options.Read(run.Command.Arguments);
        var report = Path.Combine(run.Results, ReportName);

        tests.Write(run.Given, string.Concat(units.Select(unit => unit.Tests[0].Given + "\n")), CancellationToken.None);

        // Given any reporter, it adds none of its own; and only where it says each test's time does its report. Of what it
        // takes once, nothing its command gives is given again.
        IReadOnlyList<string> added =
        [
            .. words.Gives(Reporter) ? Array.Empty<string>() : [$"{Reporter}=console"],
            $"{Reporter}=xml{ReporterOut}{report}",
            .. words.Gives(Durations) ? Array.Empty<string>() : [$"{Durations}=yes"],
            .. words.Gives(NoTestsPass) ? Array.Empty<string>() : [NoTestsPass],
            $"{InputFile}={run.Given}",
        ];

        return
        [
            run with
            {
                Command = run.Command with { Arguments = words.With(added, [], InputFile) },
                Report = report,
            },
        ];
    }

    /// <inheritdoc/>
    public IEnumerable<string> ListedAs(ReportedTest test)
    {
        ArgumentNullException.ThrowIfNull(test);

        return test.Names;
    }

    /// <summary>Whether a line of the file it reads can choose <paramref name="name"/> and no other.</summary>
    private static bool Nameable(string name)
        => name.Length > 0
            && name[0] != '*'
            && name[^1] != '*'
            && !name.StartsWith("exclude:", StringComparison.Ordinal)
            && name.AsSpan().IndexOfAny('\r', '\n') < 0;

    /// <summary>What every name Catch2 takes for <paramref name="name"/> is alike in: its ASCII letters in lower case, as <c>Catch::toLower</c> folds a byte.</summary>
    internal static string Folded(string name)
        => string.Create(name.Length, name, static (folded, given) =>
        {
            for (var at = 0; at < given.Length; at++)
            {
                folded[at] = given[at] is >= 'A' and <= 'Z' ? (char)(given[at] + ('a' - 'A')) : given[at];
            }
        });

    /// <inheritdoc/>
    /// <remarks>
    /// Its specs and its file of them taken off, and <c>*</c> in their place, which chooses every test, its hidden ones
    /// among them; its <c>--nothrow</c>, which would leave out a test tagged <c>[!throws]</c>, so the listing holds every
    /// test any entry's specs may choose; and its reports (<see cref="Unreported"/>).
    /// </remarks>
    TestCommand? IReadsItsFilter.Unfiltered(SplitTests tests)
    {
        ArgumentNullException.ThrowIfNull(tests);

        var words = Options.Read(tests.Command.Arguments);

        return words.UnclearProblem is null ? tests.Command with { Arguments = words.With([], [Options.Placed("*")], InputFile, NoThrow, Reporter, Out) } : null;
    }

    /// <inheritdoc/>
    /// <remarks>
    /// The entry's specs, read as Catch2 reads them (<see cref="Specs"/>) - those of its file, a line each, where it gives a
    /// file and no spec beside it - and matched against each test case of the listing by its name and the tags the listing
    /// says it has (<c>filterTests</c>): with no filter, every test that is not hidden; else each a filter chooses, but one
    /// tagged <c>[!throws]</c> where <c>--nothrow</c> is given. Not read: a spec that holds <c>[@</c>, which a tag alias the
    /// program registers in its code may change; a file of specs beside specs on the command line, whose order among them
    /// Catch2 keeps; on a Windows leg, a spec beyond ASCII, for the program may read its command line in the system's code
    /// page, and one that begins with <c>/</c>, which Catch2 reads there as an option. A file that cannot be read, and specs
    /// Catch2 finds invalid, are not read either: the entry's own listing says what Catch2 does with them.
    /// </remarks>
    Func<SplitTests, IReadOnlySet<string>?> IReadsItsFilter.Chooser(SplitTests program, TestListing listing)
    {
        ArgumentNullException.ThrowIfNull(listing);

        var cases = listing.About.Select(TestCaseOf).ToList();
        var byName = cases.ToLookup(test => Folded(test.Name.Trim(Blanks)), StringComparer.Ordinal);

        return tests =>
        {
            var words = Options.Read(tests.Command.Arguments);

            if (words.UnclearProblem is not null || SpecsOf(tests, words) is not { } given)
            {
                return null;
            }

            var specs = given.Select(spec => spec.Trim(Blanks)).ToList();

            if (specs.Exists(spec => spec.Contains("[@", StringComparison.Ordinal))
                || (PlatformNames.Same(tests.Platform, PlatformNames.Windows) && specs.Exists(spec => spec.StartsWith('/') || spec.AsSpan().ContainsAnyExceptInRange((char)0, (char)0x7F)))
                || Specs.Read(specs) is not { Invalid: false } read)
            {
                return null;
            }

            var noThrow = words.Gives(NoThrow);

            // A filter one of whose names it must match whole asks only the test cases of that name.
            var asked = read.Filters.Count == 0
                ? cases
                : read.Filters.SelectMany(filter => filter.Required.Find(pattern => pattern is { Tag: false, AtStart: false, AtEnd: false }) is { } whole ? byName[whole.Text] : cases)
                    .Distinct<TestCase>(ReferenceEqualityComparer.Instance);

            return asked
                .Where(test =>
                {
                    Work.Step();
                    return read.Filters.Count == 0 ? !test.Hidden : read.Matches(test) && !(test.Throws && noThrow);
                })
                .Select(test => test.Name)
                .ToHashSet(StringComparer.Ordinal);
        };
    }

    /// <summary>
    /// The specs a command gives, as Catch2 reads them: its targets; or, where it gives a file of them and no target, each line
    /// of the file - its bytes as UTF-8, a byte order mark kept as the first line's own (<see cref="SpecsText"/>) - its blanks
    /// cut, that is not empty nor begins with <c>#</c>, in quotes unless it begins with one, with a <c>,</c> between each two
    /// (<c>loadTestNamesFromFile</c>). Null where both are given; where a second file is, which Catch2 refuses as a token it
    /// does not know, the option binding one value (<c>Clara::Opt</c> of <c>--input-file</c>), and runs no test; and where
    /// the file cannot be read, or is no UTF-8.
    /// </summary>
    private static IReadOnlyList<string>? SpecsOf(SplitTests tests, RunnerWords words)
    {
        if (words.Values(InputFile) is not { Count: > 0 } files)
        {
            return words.Targets;
        }

        if (words.Targets.Count > 0 || files is not [var file])
        {
            return null;
        }

        string text;

        try
        {
            text = SpecsText.GetString(tests.Files.ReadAllBytes(Path.GetFullPath(file, tests.Start)));
        }
        catch (Exception unread) when (KnownCauses.FileFailure(unread) || unread is ArgumentException or NotSupportedException)
        {
            // An ArgumentException among them: a byte that is no UTF-8 (DecoderFallbackException).
            return null;
        }

        var specs = new List<string>();

        foreach (var line in text.Split('\n').Select(line => line.Trim(Blanks)).Where(line => line.Length > 0 && line[0] != '#'))
        {
            specs.AddRange([line[0] == '"' ? line : $"\"{line}\"", ","]);
        }

        return specs.Count > 0 ? specs.GetRange(0, specs.Count - 1) : specs;
    }

    /// <summary>A test case as the listing keeps it in its <see cref="TestListing.About"/>: its name, a line's end, and its tags as Catch2 writes them, <c>[a][b]</c>.</summary>
    private static TestCase TestCaseOf(string kept)
    {
        var end = kept.IndexOf(Tagged, StringComparison.Ordinal);
        var tags = new List<string>();
        var written = kept[(end + 1)..];

        for (var open = written.IndexOf('[', StringComparison.Ordinal); open >= 0; open = written.IndexOf('[', open + 1))
        {
            var close = written.IndexOf(']', open + 1);

            if (close < 0)
            {
                break;
            }

            tags.Add(written[(open + 1)..close]);
            open = close;
        }

        return new TestCase(kept[..end], tags);
    }

    /// <summary>A test case of a listing, by what Catch2's specs read of it.</summary>
    /// <param name="Name">Its name, its blanks cut.</param>
    /// <param name="Tags">Its tags, as Catch2 keeps them: <c>[.foo]</c> as <c>.</c> and <c>foo</c>.</param>
    internal sealed record TestCase(string Name, IReadOnlyList<string> Tags)
    {
        /// <summary>Whether it is hidden: Catch2 gives every hidden test the tag <c>.</c>.</summary>
        public bool Hidden => Tags.Contains(".", StringComparer.Ordinal);

        /// <summary>Whether it is tagged <c>[!throws]</c>, which <c>--nothrow</c> leaves out.</summary>
        public bool Throws => Tags.Contains("!throws", StringComparer.Ordinal);
    }

    /// <summary>
    /// Catch2's test specs as its <c>TestSpecParser</c> reads them, one after another into one spec, and as its
    /// <c>TestSpec</c> matches a test case - read from Catch2 3.16.1's source, its state carried from one spec to the next as
    /// the parser carries it: each <c>,</c> ends a filter, of which a test must match one; within one, each pattern must
    /// match - a name, with a <c>*</c> at either end, its blanks cut and its ASCII letters' case folded; or a tag, <c>[.foo]</c>
    /// read as the tags <c>.</c> and <c>foo</c> - and an excluded one (<c>~</c>, <c>exclude:</c>) must not; a hidden test is
    /// matched only by a filter with a pattern it must match. A <c>\</c> takes the next character as it is.
    /// </summary>
    internal sealed class Specs
    {
        private readonly List<int> _escapes = [];
        private readonly StringBuilder _substring = new();
        private readonly StringBuilder _patternName = new();
        private Filter _current = new();
        private Mode _mode = Mode.None;
        private Mode _lastMode = Mode.None;
        private bool _exclusion;
        private string _arg = string.Empty;
        private int _position;
        private int _realPatternPosition;

        private Specs()
        {
        }

        private enum Mode
        {
            None,
            Name,
            QuotedName,
            Tag,
            EscapedName,
        }

        /// <summary>Its filters, any of which a test must match.</summary>
        public List<Filter> Filters { get; } = [];

        /// <summary>Whether a spec was invalid: a <c>,</c> in quotes or in a tag. Catch2 then runs nothing.</summary>
        public bool Invalid { get; private set; }

        /// <summary>Reads <paramref name="specs"/>, one after another, as Catch2 does those of one command.</summary>
        /// <param name="specs">The specs, each with its blanks cut.</param>
        public static Specs Read(IEnumerable<string> specs)
        {
            var read = new Specs();

            foreach (var spec in specs)
            {
                read.Parse(spec);
            }

            read.AddFilter();
            return read;
        }

        /// <summary>Whether any filter chooses <paramref name="test"/>.</summary>
        /// <param name="test">A test case.</param>
        public bool Matches(TestCase test) => Filters.Exists(filter => filter.Matches(test));

        private void Parse(string arg)
        {
            _mode = Mode.None;
            _exclusion = false;
            _arg = arg;
            _escapes.Clear();
            _realPatternPosition = 0;

            for (_position = 0; _position < _arg.Length; _position++)
            {
                Work.Step();

                if (!Visit(_arg[_position]))
                {
                    Invalid = true;
                    break;
                }
            }

            EndMode();
        }

        private bool Visit(char c)
        {
            if (_mode != Mode.EscapedName && c == '\\')
            {
                Escape();
                AddToPattern(c);
                return true;
            }

            if (_mode != Mode.EscapedName && c == ',')
            {
                return Separate();
            }

            switch (_mode)
            {
                case Mode.None:
                    if (ProcessNone(c))
                    {
                        return true;
                    }

                    break;

                case Mode.Name:
                    ProcessName(c);
                    break;

                case Mode.EscapedName:
                    EndMode();
                    AddToPattern(c);
                    return true;

                default:
                    if (ProcessOther(c))
                    {
                        return true;
                    }

                    break;
            }

            _substring.Append(c);

            if (!IsControl(c))
            {
                _patternName.Append(c);
                _realPatternPosition++;
            }

            return true;
        }

        private bool ProcessNone(char c)
        {
            switch (c)
            {
                case ' ':
                    return true;
                case '~':
                    _exclusion = true;
                    return false;
                case '[':
                    _mode = Mode.Tag;
                    return false;
                case '"':
                    _mode = Mode.QuotedName;
                    return false;
                default:
                    _mode = Mode.Name;
                    return false;
            }
        }

        private void ProcessName(char c)
        {
            if (c != '[')
            {
                return;
            }

            if (_substring.ToString() == "exclude:")
            {
                _exclusion = true;
            }
            else
            {
                EndMode();
            }

            _mode = Mode.Tag;
        }

        private bool ProcessOther(char c)
        {
            if (!IsControl(c))
            {
                return false;
            }

            _substring.Append(c);
            EndMode();
            return true;
        }

        private void EndMode()
        {
            switch (_mode)
            {
                case Mode.Name or Mode.QuotedName:
                    AddPattern(tag: false);
                    break;
                case Mode.Tag:
                    AddPattern(tag: true);
                    break;
                case Mode.EscapedName:
                    _mode = _lastMode;
                    break;
                default:
                    _mode = Mode.None;
                    break;
            }
        }

        private void Escape()
        {
            _lastMode = _mode;
            _mode = Mode.EscapedName;
            _escapes.Add(_realPatternPosition);
        }

        private bool IsControl(char c) => _mode switch
        {
            Mode.None => c == '~',
            Mode.Name => c == '[',
            Mode.EscapedName => true,
            Mode.QuotedName => c == '"',
            Mode.Tag => c is '[' or ']',
            _ => false,
        };

        private void AddToPattern(char c)
        {
            _substring.Append(c);
            _patternName.Append(c);
            _realPatternPosition++;
        }

        private void AddFilter()
        {
            if (_current.Required.Count > 0 || _current.Forbidden.Count > 0)
            {
                Filters.Add(_current);
                _current = new Filter();
            }
        }

        private bool Separate()
        {
            if (_mode is Mode.QuotedName or Mode.Tag)
            {
                _mode = Mode.None;
                _position = _arg.Length;
                _substring.Clear();
                _patternName.Clear();
                _realPatternPosition = 0;
                return false;
            }

            EndMode();
            AddFilter();
            return true;
        }

        /// <summary>The pattern read so far, each escaping backslash taken out, <c>exclude:</c> at its start read as an exclusion.</summary>
        private string Preprocessed()
        {
            var token = _patternName.ToString();

            for (var at = 0; at < _escapes.Count; at++)
            {
                var escaped = _escapes[at] - at;

                // Where the place is past the token, Catch2's substr throws, and nothing runs.
                if (escaped > token.Length)
                {
                    Invalid = true;
                    break;
                }

                token = token[..escaped] + (escaped < token.Length ? token[(escaped + 1)..] : string.Empty);
            }

            _escapes.Clear();

            if (token.StartsWith("exclude:", StringComparison.Ordinal))
            {
                _exclusion = true;
                token = token["exclude:".Length..];
            }

            _patternName.Clear();
            _realPatternPosition = 0;
            return token;
        }

        private void AddPattern(bool tag)
        {
            var token = Preprocessed();

            if (token.Length > 0)
            {
                var into = _exclusion ? _current.Forbidden : _current.Required;

                if (!tag)
                {
                    into.Add(Pattern.OfName(token));
                }
                else
                {
                    // The "hide and tag" shorthand, [.foo]: a tag '.' and the tag itself.
                    if (token.Length > 1 && token[0] == '.')
                    {
                        token = token[1..];
                        into.Add(Pattern.OfTag("."));
                    }

                    into.Add(Pattern.OfTag(token));
                }
            }

            _substring.Clear();
            _exclusion = false;
            _mode = Mode.None;
        }
    }

    /// <summary>One filter of Catch2's spec: patterns a test must match each of, and patterns it must match none of.</summary>
    internal sealed class Filter
    {
        /// <summary>What a test must match, each.</summary>
        public List<Pattern> Required { get; } = [];

        /// <summary>What a test must match none of.</summary>
        public List<Pattern> Forbidden { get; } = [];

        /// <summary>Whether it chooses <paramref name="test"/> (<c>TestSpec::Filter::matches</c>).</summary>
        /// <param name="test">A test case.</param>
        public bool Matches(TestCase test)
            => (Required.Count > 0 || !test.Hidden) && Required.TrueForAll(pattern => pattern.Matches(test)) && !Forbidden.Exists(pattern => pattern.Matches(test));
    }

    /// <summary>
    /// A pattern of Catch2's spec: a tag a test must have, its case folded; or a name (<c>WildcardPattern</c>), its blanks cut,
    /// matched whole, by its end after a <c>*</c> at its start, by its start before a <c>*</c> at its end, or anywhere between
    /// both, its ASCII letters' case folded.
    /// </summary>
    internal sealed record Pattern(string Text, bool Tag, bool AtStart, bool AtEnd)
    {
        /// <summary>A name pattern.</summary>
        /// <param name="token">The pattern as the spec gives it.</param>
        public static Pattern OfName(string token)
        {
            var text = token.Trim(Blanks);
            var atStart = text.StartsWith('*');

            if (atStart)
            {
                text = text[1..];
            }

            var atEnd = text.EndsWith('*');

            return new Pattern(Folded(atEnd ? text[..^1] : text), Tag: false, atStart, atEnd);
        }

        /// <summary>A tag pattern.</summary>
        /// <param name="tag">The tag.</param>
        public static Pattern OfTag(string tag) => new(Folded(tag), Tag: true, AtStart: false, AtEnd: false);

        /// <summary>Whether <paramref name="test"/> matches it.</summary>
        /// <param name="test">A test case.</param>
        public bool Matches(TestCase test)
        {
            if (Tag)
            {
                return test.Tags.Any(tag => Folded(tag) == Text);
            }

            var name = Folded(test.Name.Trim(Blanks));

            return (AtStart, AtEnd) switch
            {
                (false, false) => name == Text,
                (true, false) => name.EndsWith(Text, StringComparison.Ordinal),
                (false, true) => name.StartsWith(Text, StringComparison.Ordinal),
                _ => name.Contains(Text, StringComparison.Ordinal),
            };
        }
    }

    /// <summary><paramref name="name"/> in quotes, what Catch2 reads as its own there escaped.</summary>
    private static string Quoted(string name)
    {
        var quoted = new StringBuilder("\"");

        foreach (var character in name)
        {
            if (Special.Contains(character, StringComparison.Ordinal))
            {
                quoted.Append('\\');
            }

            quoted.Append(character);
        }

        return quoted.Append('"').ToString();
    }

    /// <summary>
    /// How many listings its XML reporter printed in <paramref name="output"/>: each begins with its own root, whatever the
    /// program prints around it, and is counted without being read, so no name of it is read as the output's encoding has it.
    /// </summary>
    private static int Listings(string output)
    {
        var count = 0;

        for (var at = output.IndexOf(ListingRoot, StringComparison.Ordinal); at >= 0; at = output.IndexOf(ListingRoot, at + ListingRoot.Length, StringComparison.Ordinal))
        {
            var after = at + ListingRoot.Length;

            if (after == output.Length || output[after] is '>' or '/' || char.IsWhiteSpace(output[after]))
            {
                count++;
            }
        }

        return count;
    }

    /// <summary>
    /// Tells <paramref name="each"/> the name of every test of a listing, without the blanks around it, as its reports name
    /// it, and its tags as the listing writes them; and answers why it is none, null where it was read whole.
    /// </summary>
    private static string? Read(Func<TextReader> open, Action<string, string> each)
    {
        try
        {
            using var text = open();
            using var reader = JUnitReport.ReaderOf(text);

            if (JUnitReport.RootOf(reader) is not "MatchingTests" and var root)
            {
                return $"the root of what it wrote is '{root}', and a listing's is 'MatchingTests'";
            }

            JUnitReport.ElementsOf(reader, () => reader.LocalName == "TestCase", test => each(((string?)test.Element("Name") ?? string.Empty).Trim(Blanks), (string?)test.Element("Tags") ?? string.Empty));
            return null;
        }
        catch (XmlException ex)
        {
            return JUnitReport.Unread(ex, open);
        }
    }
}
