using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Mutations;
using DssHarness.Core.Output;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;
using DssHarness.Core.Testing.Affected;
using DssHarness.Core.Text;

namespace DssHarness.Core.Testing.Shards;

/// <summary>
/// PHPUnit's tests in shards, each test class a unit: listed by its <c>--list-tests-xml</c>, given by a <c>--filter</c> that
/// is their whole names, and read back from its JUnit report.
/// </summary>
/// <remarks>
/// <para>
/// Read from the source of PHPUnit 11.5, 12.5 and 13.4; what 13.4.8 lists and reports of a project's
/// whole run was measured, on PHP 8.4.28; the rest was not. A listing is of what its filters and its groups choose; that of PHPUnit 10, which passes over them, is
/// told by its form and refused. Each of a data provider's sets is listed, and its report says which set each
/// test had after its name. Of several <c>--filter</c> it takes the last. One that begins with a letter or a digit is
/// an expression without delimiters, whatever its case, found anywhere in a class, its test and its set; so it is held
/// in each shard's own. One that names a set by <c>#</c> or <c>@</c> is not an expression alone, and is refused. A test
/// of another kind, a PHPT, is chosen by no filter, and is refused too.
/// </para>
/// <para>
/// A test that depends on one of another class is skipped where that did not pass before it, and so where another shard
/// runs it; its run passes, and its listing says nothing of what depends on what. Its JUnit report says only that the test
/// was skipped, so each run keeps the log of PHPUnit's that says why, and one that skipped a test for want of one that
/// other runs were given is red (<see cref="ITestShardStrategy.Otherwise"/>).
/// </para>
/// </remarks>
public sealed class PhpUnitShards : ITestShardStrategy
{
    /// <summary>What a run's report is called where the leg's command names none of its own.</summary>
    public const string ReportName = "phpunit-junit.xml";

    /// <summary>What a run's log of what it did is called where the leg's command names none of its own.</summary>
    public const string LogName = "phpunit-teamcity.txt";

    private const string ListName = "phpunit-list.xml";
    private const string List = "--list-tests-xml";
    private const string Report = "--log-junit";
    private const string Log = "--log-teamcity";
    private const string Filter = "--filter";

    private static readonly RunnerOptions Options = new()
    {
        // Handed no name in place of its command's own targets: a shard's tests are chosen inside an option's value or a file.
        Place = TargetPlace.Unsaid,
        Valued = Takes,
        Flags = TakesNone,
        TakesOptions = true,
        Named = RunnerOptions.Begun(Takes, TakesNone),
    };

    private static readonly Dictionary<string, string> Refused = new(StringComparer.Ordinal)
    {
        ["--no-logging"] = "with which it writes no report, by which each shard is read",
    };

    /// <summary>
    /// A <c>--filter</c> PHPUnit reads as an expression whole, without delimiters and naming no data set: one that begins
    /// with a letter or a digit and holds no <c>/</c>, <c>@</c> or <c>#</c>.
    /// </summary>
    internal static readonly Regex Plain = LinearRegex.Compile(@"^[A-Za-z0-9][^/@#\r\n]*\z");

    /// <summary>A class by its whole name.</summary>
    private static readonly Regex ClassName = LinearRegex.Compile(@"^[A-Za-z0-9_\\\u0080-\uFFFF]+\z");

    /// <summary>The line PHPUnit begins everything it says with.</summary>
    private static readonly Regex Banner = LinearRegex.Compile("^PHPUnit .* by Sebastian Bergmann");

    /// <summary>Every option that takes a value, of each PHPUnit read.</summary>
    private static IReadOnlySet<string> Takes => RunnerOptions.Set(
        "--atleast-version --bootstrap --cache-directory --cache-result-file --columns --configuration -c -d --coverage-cache "
        + "--coverage-filter --coverage-clover --coverage-cobertura --coverage-crap4j --coverage-html --coverage-jsonl "
        + "--coverage-openclover --coverage-php --coverage-xml --default-time-limit --diff-context --exclude-group --filter "
        + "--exclude-filter --generate-baseline --use-baseline --group --covers --uses --requires-php-extension --include-path "
        + "--list-tests-xml --log-junit --log-otr --log-teamcity --order-by --random-order-seed --repeat --retry --timeout "
        + "--testdox-html --testdox-text --test-suffix --testsuite --exclude-testsuite --test-files-file --test-id-filter-file "
        + "--run-test-id --log-events-text --log-events-verbose-text --extension");

    /// <summary>Every other option, those that take a value only in their own argument among them.</summary>
    private static IReadOnlySet<string> TakesNone => RunnerOptions.Set(
        "--all --cache-result --do-not-cache-result --record-test-run-history --do-not-record-test-run-history "
        + "--cache-test-index --do-not-cache-test-index --check-version --check-php-configuration "
        + "--warn-when-php-is-not-configured-for-development --do-not-warn-when-php-is-not-configured-for-development --colors "
        + "--warm-coverage-cache --without-class-view --without-file-view --coverage-text --only-summary-for-coverage-text "
        + "--show-uncovered-for-coverage-text --exclude-source-from-xml-coverage --path-coverage --branch-coverage "
        + "--disallow-test-output --display-all-issues --display-incomplete --display-skipped --display-deprecations "
        + "--display-phpunit-deprecations --display-phpunit-notices --display-errors --display-notices --display-warnings "
        + "--enforce-time-limit --ignore-baseline --generate-configuration --globals-backup --help -h --resolve-dependencies "
        + "--ignore-dependencies --list-groups --list-suites --list-test-files --list-test-ids --list-tests "
        + "--include-git-information --migrate-configuration --validate-configuration --no-configuration --no-coverage "
        + "--no-logging --no-extensions --no-output --no-progress --no-results --process-isolation "
        + "--do-not-report-useless-tests --dont-report-useless-tests --random-order --reverse-order --reverse-list "
        + "--static-backup --stderr --fail-on-all-issues --fail-on-deprecation --fail-on-self-deprecation "
        + "--fail-on-direct-deprecation --fail-on-indirect-deprecation --fail-on-phpunit-deprecation --fail-on-phpunit-notice "
        + "--fail-on-phpunit-warning --fail-on-empty-test-suite --fail-on-incomplete --fail-on-notice --fail-on-risky "
        + "--fail-on-skipped --fail-on-warning --do-not-fail-on-deprecation --do-not-fail-on-self-deprecation "
        + "--do-not-fail-on-direct-deprecation --do-not-fail-on-indirect-deprecation --do-not-fail-on-phpunit-deprecation "
        + "--do-not-fail-on-phpunit-notice --do-not-fail-on-phpunit-warning --do-not-fail-on-empty-test-suite "
        + "--do-not-fail-on-incomplete --do-not-fail-on-notice --do-not-fail-on-risky --do-not-fail-on-skipped "
        + "--do-not-fail-on-warning --stop-on-defect --stop-on-deprecation --stop-on-error --stop-on-failure "
        + "--stop-on-incomplete --stop-on-notice --stop-on-risky --stop-on-skipped --stop-on-warning --strict-coverage "
        + "--require-coverage-contribution --disable-coverage-ignore --disable-coverage-targeting --strict-global-state "
        + "--compact --teamcity --testdox --testdox-summary --version --debug --with-telemetry");

    /// <inheritdoc/>
    public string Runner => "PHPUnit";

    /// <inheritdoc/>
    public string? TakesWhole => "PHPUnit is given classes here, never one test of them";

    /// <summary>The releases of PHPUnit whose own code was read for what a run of it ends with.</summary>
    private static readonly RunnerReleases Releases = RunnerReleases.Lines("PHPUnit", new Version(11, 5), new Version(12, 5), new Version(13, 4));

    /// <summary>What PHPUnit ends with where a test failed and none errored, and where one errored.</summary>
    private const int Failed = 1, Errored = 2;

    /// <summary>What PHPUnit counts at its end of a run that failed: its tests, its assertions, and whatever else there was.</summary>
    private static readonly Regex Counts = LinearRegex.Compile(@"^Tests: [0-9]+, Assertions: [0-9]+(?:, [A-Za-z ]+: [0-9]+)*\.$");

    /// <summary>The version its banner names.</summary>
    private static readonly Regex VersionLine = LinearRegex.Compile("^PHPUnit (?<version>[^ ]+) by Sebastian Bergmann");

    private const string Errors = "Errors";
    private const string Failures = "Failures";

    /// <inheritdoc/>
    /// <remarks>
    /// Read of PHPUnit's own code, 11.5.58, 12.5.45 and 13.4.8 (<c>ShellExitCodeCalculator</c>, <c>SummaryPrinter</c>,
    /// <c>JunitXmlLogger</c>): it ends 2 where something errored, 1 where a test failed, and 1 too where there was a warning, a
    /// notice, a deprecation, a risky, a skipped or an incomplete test and it is asked to fail for one - by an option, by its
    /// configuration, or by its own default. It counts each at its end, and what a class set up or took down that errored among
    /// the errors, which its JUnit report does not count: so the two counts are held to one another.
    /// </remarks>
    public string? Tells
        => $"its exit code {Failed} where a test failed, {Errored} where one errored, where its output begins by naming a final release {Releases.Said} and counts at its end nothing but tests, assertions, "
            + "errors and failures - no warning, notice or deprecation, no risky, skipped or incomplete test, each of which it may be asked to fail for - and as many errors and failures as its JUnit "
            + "report, which holds an outcome of each test it was dealt and counts none of what a class set up or took down";

    /// <inheritdoc/>
    public bool FailsWith(int? code) => code is Failed or Errored;

    /// <inheritdoc/>
    public Task<string?> BeyondAsync(RedRunEnded ended, CancellationToken cancellationToken) => Task.FromResult(Beyond(ended));

    /// <summary>Why a run that failed, as <paramref name="ended"/> says, may have failed beyond its red tests; <see langword="null"/> where it did not (<see cref="Tells"/>).</summary>
    private static string? Beyond(RedRunEnded ended)
    {
        ArgumentNullException.ThrowIfNull(ended);

        if (ended.ExitCode is not (Failed or Errored))
        {
            return $"PHPUnit ended {ended.Code}, and it ends {Failed} where a test failed and {Errored} where one errored";
        }

        var why = new List<string>();

        if (ended.Unreported is { } unreported)
        {
            why.Add(unreported);
        }

        string? version = null;
        string? counted = null;

        try
        {
            foreach (var line in ended.Output.Lines())
            {
                version ??= VersionLine.Match(line) is { Success: true } banner ? banner.Groups["version"].Value : null;
                counted = Counts.IsMatch(line.TrimEnd()) ? line.Trim() : counted;
            }
        }
        catch (Execution.PhaseOutputUnreadException ex)
        {
            why.Add($"its output could not be read: {ex.Message.TrimEnd('.')}");
        }

        if (version is null)
        {
            why.Add("its output names no version of PHPUnit");
        }
        else if (Releases.Unknown(version) is { } unknown)
        {
            why.Add($"it is {unknown}");
        }

        if (counted is null)
        {
            why.Add("its output shows no count of how its tests came out");
        }
        else
        {
            var counts = counted.TrimEnd('.').Split(", ").Skip(2).Select(one => one.Split(": ")).Select(one => (Name: one[0], Count: one[1])).ToList();
            var others = counts.Where(one => one.Name is not (Errors or Failures)).Select(one => $"{one.Name}: {one.Count}").ToList();

            if (others.Count > 0)
            {
                why.Add($"it counts at its end what it may be asked to fail for too, {string.Join(", ", others)}");
            }

            var said = Of(Errors) + Of(Failures);
            long reported = 0;

            if (ShardReports.SaysOfItsRun(ended.Tests.Files, ended.Tests.Root, ended.Report, stream => reported = Red(stream)) is { } unread)
            {
                why.Add(unread);
            }
            else if (said != reported)
            {
                why.Add($"it counts {said.ToString(CultureInfo.InvariantCulture)} errors and failures at its end and {reported.ToString(CultureInfo.InvariantCulture)} in its report, which counts none of what a class set up or took down");
            }

            if (ended.ExitCode != (Of(Errors) > 0 ? Errored : Failed))
            {
                why.Add($"it ended {ended.Code} where it counts {Of(Errors).ToString(CultureInfo.InvariantCulture)} errors");
            }

            long Of(string name) => counts.Where(one => one.Name == name).Sum(one => long.TryParse(one.Count, NumberStyles.None, CultureInfo.InvariantCulture, out var count) ? count : 0);
        }

        return why.Count == 0 ? null : $"PHPUnit ends {Failed} where a test failed and {Errored} where one errored, and {ReportText.Apart(why)}";

        // The errors and the failures the outermost suites of its report count, each of what stands in it too.
        static long Red(Stream report)
        {
            using var reader = JUnitReport.ReaderOf(new StreamReader(report, Encoding.UTF8));
            long red = 0;

            while (reader.Read())
            {
                if (reader is { NodeType: XmlNodeType.Element, Depth: 1, LocalName: "testsuite" })
                {
                    red += Count("errors") + Count("failures");
                }
            }

            return red;

            long Count(string name) => long.TryParse(reader.GetAttribute(name), NumberStyles.None, CultureInfo.InvariantCulture, out var count) ? count : 0;
        }
    }

    /// <inheritdoc/>
    public IReadOnlyList<string> Frameworks => [Codebase.CodeTestFrameworks.PhpUnit];

    /// <inheritdoc/>
    /// <remarks>
    /// The class that runs it: a unit of its name, after the namespace it is in, whose file - where the listing names one,
    /// as PHPUnit does - is one that declares that class. Where the listing names no file, every class of the
    /// name runs it: more, never fewer.
    /// </remarks>
    public IEnumerable<TestUnit> Holding(TestListing listing, AffectedTest test)
    {
        ArgumentNullException.ThrowIfNull(listing);
        ArgumentNullException.ThrowIfNull(test);

        if (test.Types is not [.., { Length: > 0 } type])
        {
            return [];
        }

        IReadOnlyList<string> files = test.Files.Count > 0 ? test.Files : [test.Path];

        var held = files.SelectMany(file => ListingIndex.OfFile(listing, file)).ToHashSet<TestUnit>(ReferenceEqualityComparer.Instance);

        return OfType(listing, type).Where(unit => unit.Sources.Count == 0 || held.Contains(unit));
    }

    /// <inheritdoc/>
    /// <remarks>By a class's whole name, its namespace among it, where the listing names no file of one.</remarks>
    public IEnumerable<TestUnit> OfProjects(TestListing listing, AffectedLack lack)
    {
        ArgumentNullException.ThrowIfNull(listing);
        ArgumentNullException.ThrowIfNull(lack);

        return SourceFiles.OfAny(listing, lack.Files)
            .Concat(Work.Each(lack.Types).SelectMany(type => OfType(listing, type.Types[^1]).Where(unit => unit.Sources.Count == 0 && unit.Name == (type.Scope is { Length: > 0 } scope ? $"{scope}\\{type.Types[^1]}" : type.Types[^1]))))
            .Distinct<TestUnit>(ReferenceEqualityComparer.Instance);
    }

    /// <summary>The units of a class named <paramref name="type"/>, in any namespace.</summary>
    private static IEnumerable<TestUnit> OfType(TestListing listing, string type)
        => ListingIndex.Keyed(listing, nameof(PhpUnitShards), unit => [unit.Name[(unit.Name.LastIndexOf('\\') + 1)..]], type);

    /// <inheritdoc/>
    /// <remarks>None but for a test no type is named for: a class is listed by its own name, so one no unit is of that name is not listed.</remarks>
    public IEnumerable<UntoldUnit> MayHold(TestListing listing, UntoldAsk ask)
    {
        ArgumentNullException.ThrowIfNull(ask);

        return ask.Unheld.Any(test => test.Types is not [.., { Length: > 0 }]) ? ask.UnknownTo(this, listing) : [];
    }

    /// <inheritdoc/>
    public bool Matches(SplitTests tests)
    {
        ArgumentNullException.ThrowIfNull(tests);

        return RunnerStart.OfPhpUnit(tests, tests.Command) is not null;
    }

    /// <summary>
    /// How <paramref name="command"/> starts PHPUnit, read in <paramref name="tree"/>; null where it does not, or not so
    /// that it is known: what a filter's units are given as, and what it is given already, is told by it
    /// (<see cref="FilterUnits"/>).
    /// </summary>
    /// <param name="tree">Where the command starts, and its files; <see langword="null"/> where that is not known.</param>
    /// <param name="command">The command.</param>
    internal static RunnerStart? StartIn(RunnerTree? tree, TestCommand command) => RunnerStart.OfPhpUnit(tree, command);

    /// <inheritdoc/>
    public string? Problem(SplitTests tests)
    {
        ArgumentNullException.ThrowIfNull(tests);

        var start = RunnerStart.OfPhpUnit(tests, tests.Command)!;
        var scripted = Options.Read(start.Scripted);
        var words = Options.Read([.. start.Scripted, .. start.Own]);

        if (start.Scripted is [.., var last] && Options.Valued.Contains(Options.Named(last)))
        {
            return $"its composer.json script ends with '{last}', which takes what follows it: give it its value there";
        }

        if (new[] { Filter, Report, Log }.FirstOrDefault(option => scripted.Gives(option)) is { } given)
        {
            return $"its composer.json script gives '{given}', which each shard is given its own of, and PHPUnit takes it once: give it in args, after '--'";
        }

        return words.UnclearProblem
            ?? words.Refused(Refused)
            ?? words.Values(Filter) switch
            {
                [] => null,
                [var only] => Plain.IsMatch(only)
                    ? null
                    : $"its args give '{Filter}' as '{only}', and each shard's own holds one that begins with a letter or a digit, and has no '/', '@' or '#' in it: give it so",
                _ => $"its args give '{Filter}' more than once, and PHPUnit takes the last alone: give one that chooses what they all do",
            }
            ?? words.Values(Report, Log).Select(report => ShardReports.Apart(tests, report)).FirstOrDefault(problem => problem is not null);
    }

    /// <inheritdoc/>
    public async Task<TestListing> ListAsync(SplitTests tests, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(tests);

        var start = RunnerStart.OfPhpUnit(tests, tests.Command)!;
        var list = Path.Combine(tests.Results, ListName);

        tests.Delete(list);

        var answer = await tests.Ask(
            start.Giving(tests.Command, Options.Read(start.Own).With([$"{List}={list}"], null, Report, Log)),
            cancellationToken).ConfigureAwait(false);

        if (answer.ExitCode != 0 || !tests.Wrote(list))
        {
            // The line it begins with says nothing of what went wrong.
            var said = answer with { Output = string.Join('\n', LineSplitter.LinesOf(answer.Output).Where(line => !Banner.IsMatch(line))) };

            throw Unlisted($"could not list its tests as XML: {said.Said}");
        }

        var classes = new List<(string Name, string? File)>();
        var listed = new Dictionary<string, List<ListedTest>>(StringComparer.Ordinal);
        string? unselectable = null;
        var problem = Read(() => new StreamReader(tests.OpenRead(list), Encoding.UTF8), element =>
        {
            if (element.Name.LocalName != "testClass")
            {
                unselectable ??= $"the PHPT test '{(string?)element.Attribute("file")}'";
                return;
            }

            var name = (string?)element.Attribute("name") ?? string.Empty;

            if (!ClassName.IsMatch(name))
            {
                unselectable ??= $"the class '{name}'";
            }

            if (!listed.TryGetValue(name, out var tested))
            {
                listed[name] = tested = [];
                classes.Add((name, (string?)element.Attribute("file")));
            }

            tested.AddRange(element.Elements()
                .Where(test => test.Name.LocalName == "testMethod")
                .Select(test => new ListedTest(Reported(name, (string?)test.Attribute("name") ?? string.Empty), (string?)test.Attribute("id") ?? string.Empty)));
        });

        if (problem is not null || unselectable is not null)
        {
            throw Unlisted(problem == Older ? Older : problem is null ? $"lists {unselectable}, which no '{Filter}' chooses alone" : $"wrote a listing that could not be read: {problem}");
        }

        var sources = new SourceFiles(tests.Files, tests.Start);

        return new TestListing(
            [.. classes.Select(one => new TestUnit(one.Name, listed[one.Name]) { Source = one.File is null ? null : sources.Name(one.File), Given = Quoted(one.Name) })])
        {
            MayBeGone = "a data provider may have had other sets when it ran",
        };

        static HarnessException Unlisted(string why) => new(HarnessExit.CommandFailed, $"PHPUnit {why}. No test was run.");
    }

    /// <inheritdoc/>
    public IReadOnlyList<ShardRun> Give(SplitTests tests, TestListing listing, IReadOnlyList<TestUnit> units, Func<ShardRun> next)
    {
        ArgumentNullException.ThrowIfNull(tests);
        ArgumentNullException.ThrowIfNull(units);
        ArgumentNullException.ThrowIfNull(next);
        ArgumentOutOfRangeException.ThrowIfZero(units.Count);

        var started = RunnerStart.OfPhpUnit(tests, tests.Command)!;

        // What its command chooses by name, found anywhere as PHPUnit finds it, before the classes are.
        var narrowed = Options.Read(started.Own).Values(Filter).LastOrDefault() is { } own ? $"(?=(?s:.*)(?i:{own}))" : string.Empty;

        return GivenText.Runs(
            Runner,
            units,
            unit => unit.Given!,
            GivenText.RoomOf(tests.Command, started.ByShell) - GivenText.LengthOf(narrowed),
            classes =>
            {
                var run = next();
                var start = RunnerStart.OfPhpUnit(tests, run.Command)!;
                var words = Options.Read(start.Own);
                var report = words.Values(Report).LastOrDefault() ?? Path.Combine(run.Results, ReportName);
                var log = words.Values(Log).LastOrDefault() ?? Path.Combine(run.Results, LogName);
                var filter = $"/^{narrowed}(?:{string.Join('|', classes)})::/";

                return run with
                {
                    Command = start.Giving(run.Command, words.With([$"{Report}={report}", $"{Log}={log}", $"{Filter}={filter}"], null, Filter, Report, Log)),
                    Report = ShardReports.At(tests, report),
                    About = [ShardReports.At(tests, log), .. classes],
                };
            });
    }

    /// <inheritdoc/>
    public IEnumerable<string> ListedAs(ReportedTest test)
    {
        ArgumentNullException.ThrowIfNull(test);

        // Which set of its provider's it had, and which time it ran, follow its name: neither it nor its class holds a blank.
        return test.Fulls.Select(name => name.Split(' ', 2)[0]);
    }

    /// <inheritdoc/>
    public string? Otherwise(SplitTests tests, TestListing listing, ShardRun run)
    {
        ArgumentNullException.ThrowIfNull(tests);
        ArgumentNullException.ThrowIfNull(listing);
        ArgumentNullException.ThrowIfNull(run);

        var log = PathContainment.Forward(Path.GetRelativePath(run.Results, run.About[0]));
        // The classes it was given are kept as its filter quotes them; the log names them as PHPUnit does.
        var (wanted, unread) = DependenceSkips.Read(tests.Files, run, log, run.About.Skip(1).Select(Unquoted).ToHashSet(StringComparer.Ordinal));

        if (unread is not null)
        {
            return unread;
        }

        // Each test in the form the log names it: its class's name, and its method's after the class its report names it by.
        var classes = listing.Units.Select(unit => unit.Name).ToHashSet(StringComparer.Ordinal);
        var methods = listing.Units
            .SelectMany(unit => unit.Tests.Select(test => $"{unit.Name}::{test.Name[Reported(unit.Name, string.Empty).Length..]}"))
            .ToHashSet(StringComparer.Ordinal);

        return DependenceSkips.Problem("PHPUnit", wanted, classes, methods, log);
    }

    /// <summary>How its report names a test, whatever its set: its class, with a point for each <c>\</c>, and its name.</summary>
    private static string Reported(string owner, string test) => $"{owner.Replace('\\', '.')}.{test}";

    /// <summary>The expression that is <paramref name="name"/> alone, which holds nothing else one reads as its own.</summary>
    private static string Quoted(string name) => name.Replace(@"\", @"\\", StringComparison.Ordinal);

    /// <summary>A class as PHPUnit names it, from its name as <see cref="Quoted"/> gave it.</summary>
    private static string Unquoted(string given) => given.Replace(@"\\", @"\", StringComparison.Ordinal);

    /// <summary>What is said of a listing whose root is version 10's.</summary>
    private const string Older = "lists its tests as one of version 10 does, whatever its command chooses among them, and 11.5 is the least whose tests are split: install it or a later one";

    /// <summary>
    /// Tells <paramref name="each"/> every class of a listing, and every test of another kind, and answers why it is none;
    /// null where it was read whole.
    /// </summary>
    private static string? Read(Func<TextReader> open, Action<XElement> each)
    {
        try
        {
            using var text = open();
            using var reader = JUnitReport.ReaderOf(text);

            if (JUnitReport.RootOf(reader) is not "testSuite" and var root)
            {
                return root == "tests" ? Older : $"its root is '{root}', and a listing's is 'testSuite'";
            }

            JUnitReport.ElementsOf(reader, () => reader.LocalName is "testClass" or "phpt", each);
            return null;
        }
        catch (XmlException ex)
        {
            return JUnitReport.Unread(ex, open);
        }
    }
}
