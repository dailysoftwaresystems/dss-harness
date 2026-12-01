using DssHarness.Core.Results;
using DssHarness.Core.Testing.Shards;

namespace DssHarness.Core.Testing;

/// <summary>
/// What a runner the harness knows makes of several filter units - a run's <c>test --filter</c> given more than once, a
/// workflow's test step given a list - each given after the invocation's filterArg: ctest, <c>dotnet test</c>, Dart's and
/// Flutter's <c>test</c>, GoogleTest, jest, vitest, Playwright and PHPUnit. None of them, given its filter option more than
/// once, runs the tests any value names: ctest keeps only the last <c>-R</c> and reads each <c>-L</c> as one more a test
/// must match; <c>dotnet test</c> takes one <c>--filter</c> - measured with the .NET SDK 11.0.100, a second is refused as a
/// command line it cannot read, and the test frameworks of Microsoft.Testing.Platform declare the option taking one value
/// in all; package:test - <c>dart test</c>, <c>dart run test</c>, and <c>flutter test</c>, which hands it each of its own
/// - runs only a test whose name matches every <c>--name</c>, as its help and the source of test_core 0.6.18 and Flutter
/// 3.47.2 say; GoogleTest keeps only the last <c>--gtest_filter=</c>, as the source of 1.17.0 and 1.18.0 says; jest makes
/// a list of a <c>--testNamePattern</c> given twice, as yargs does, and reads the list as one regular expression, its
/// values joined by commas, as its source says; vitest 4.1.12's source refuses a second <c>-t</c>, ending the run with no
/// test run; and Playwright's <c>--grep</c>, read by commander, and PHPUnit's <c>--filter</c>, as its source says, each
/// keep only the last. Each reads one value joined by <c>|</c> as the tests any unit names - a regular expression's
/// alternatives, and a filter expression's - save package:test's <c>--plain-name</c>, which reads its value as plain text,
/// and so takes several units neither way. GoogleTest reads one joined by <c>:</c> so, unless it holds a <c>-</c>, after
/// the first of which it reads every pattern as one to leave out; Playwright reads one that begins and ends with a
/// <c>/</c> as the expression between them; and PHPUnit reads one as an expression only where it begins with a letter or a
/// digit and names no data set: a unit that would change what the joined value is read as is given alone
/// (<see cref="Reading.Apart"/>). The one owner of that rule: such an invocation that declares no filterJoin is given its
/// units joined by the one its runner reads (<see cref="JoinOf"/>), so a file an earlier init wrote, which seeded none,
/// runs the tests any unit names; the file's reader refuses one that declares another join, an empty one among them, and
/// package:test's <c>--plain-name</c> (<see cref="Misread"/>); and the command line refuses several units it would give
/// apart or joined otherwise (<see cref="RefuseApart"/>) and a filter beside the same option its args, or the script of
/// its project that starts it, give (<see cref="RefuseGivenInArgs"/>). How a command starts each runner is
/// <see cref="RunnerStart"/>'s to say: one started by a script of its project is told only where the tree that holds the
/// script is known, as a run's own command is, and its join is held there. A runner it does not know reads its option given twice as its own, and is given each unit
/// after a filterArg of its own where it declares no join.
/// </summary>
internal static class FilterUnits
{
    /// <summary>
    /// What joins several filter units into one value the runners this knows read as the tests any of them names, but
    /// GoogleTest: the alternatives of a filter expression, and of a regular expression.
    /// </summary>
    public const string Alternatives = "|";

    /// <summary>What joins several patterns into one value of GoogleTest's filter option.</summary>
    private const string GoogleTestPatterns = ":";

    /// <summary>GoogleTest's filter option as it must be declared, to be given its value where it reads one.</summary>
    private const string GoogleTestFilter = GoogleTestShards.Filter + "=";

    /// <summary>dart's program name.</summary>
    private const string Dart = "dart";

    /// <summary>Flutter's program name.</summary>
    private const string Flutter = "flutter";

    /// <summary><c>dotnet test</c>'s filter option, and PHPUnit's.</summary>
    private const string FilterOption = "--filter";

    /// <summary>What a runner that reads a regular expression reads one joined value as, to end a sentence.</summary>
    private const string Expression = "one regular expression";

    /// <summary>What package:test makes of several of its options that choose tests by name.</summary>
    private const string MatchesEvery = "runs only a test whose name matches every one";

    /// <summary>What a runner that keeps only the last of an option given twice makes of it.</summary>
    private const string KeepsLast = "keeps only the last";

    /// <summary>The spellings of package:test's option that chooses tests by a regular expression their names match.</summary>
    private static readonly string[] DartNames = ["--name", "-n"];

    /// <summary>The spellings of package:test's option that chooses tests by plain text their names hold.</summary>
    private static readonly string[] DartPlainNames = ["--plain-name", "-N"];

    /// <summary>Flutter's own spellings of those two, which it hands on to package:test: it has no short one.</summary>
    private static readonly string[] FlutterNames = ["--name"];

    /// <summary>The same.</summary>
    private static readonly string[] FlutterPlainNames = ["--plain-name"];

    /// <summary>The spellings of jest's and vitest's option that chooses tests by a regular expression their names match.</summary>
    private static readonly string[] TestNamePatterns = ["-t", "--testNamePattern"];

    /// <summary>The spellings of Playwright's option that chooses tests by a regular expression their titles match.</summary>
    private static readonly string[] Greps = ["-g", "--grep"];

    /// <summary>
    /// How <paramref name="invocation"/>'s runner reads the filter units given after its filterArg, where it is a runner
    /// this knows - ctest by its program's name, <c>dotnet test</c> by its program and the first of the args that is no
    /// option, a GoogleTest program by the filterArg alone, and every other by how its command starts it
    /// (<see cref="RunnerStart"/>) - and the filterArg its filter option; null for any other.
    /// </summary>
    /// <param name="invocation">A merged test invocation.</param>
    /// <param name="tree">
    /// Where its command starts, and the files there, by which a runner started by a script of its project is told;
    /// <see langword="null"/> where that is not known, as when the configuration is read, and only a command that starts
    /// the runner itself is.
    /// </param>
    public static Reading? Of(ResolvedTestInvocation invocation, RunnerTree? tree = null)
    {
        ArgumentNullException.ThrowIfNull(invocation);

        var filter = invocation.FilterArg;

        if (Ctest.SelectionOf(invocation.Runner, filter) is { } selection)
        {
            return new Reading("ctest", selection.Spellings, selection.GivenTwice, Ctest.FilterJoin, Expression);
        }

        if (string.Equals(filter, GoogleTestFilter, StringComparison.Ordinal))
        {
            return new Reading("GoogleTest", [GoogleTestShards.Filter], KeepsLast, GoogleTestPatterns, "one filter")
            {
                Apart = unit => unit.Contains('-', StringComparison.Ordinal)
                    ? $"in which every pattern after the first '-' is one to leave out, whichever unit it is of, and '{unit}' holds one"
                    : null,
            };
        }

        if (invocation.RunsTestsOf(Build.DotnetAdapter.ProgramName) && string.Equals(filter, FilterOption, StringComparison.Ordinal))
        {
            return new Reading("dotnet test", [FilterOption], "takes one alone, refusing a command line that gives it twice", Alternatives, "one filter expression");
        }

        if (filter is null)
        {
            return null;
        }

        var command = new TestCommand(invocation.Runner, invocation.Args, invocation.Env);

        if (RunnerStart.OfDart(tree, command, Dart) is not null)
        {
            return PackageTest("dart test", DartNames, DartPlainNames, filter);
        }

        if (RunnerStart.OfDart(tree, command, Flutter) is not null)
        {
            return PackageTest("flutter test", FlutterNames, FlutterPlainNames, filter);
        }

        if (TestNamePatterns.Contains(filter, StringComparer.Ordinal) && JestShards.StartIn(tree, command) is { } jest)
        {
            return new Reading("jest", TestNamePatterns, "reads every value as one regular expression, the values joined by ','", Alternatives, Expression)
            {
                Given = GivenBy(jest),
            };
        }

        if (TestNamePatterns.Contains(filter, StringComparer.Ordinal) && VitestShards.StartIn(tree, command) is { } vitest)
        {
            return new Reading("vitest", TestNamePatterns, "refuses more than one, running no test", Alternatives, Expression) { Given = GivenBy(vitest) };
        }

        if (Greps.Contains(filter, StringComparer.Ordinal) && PlaywrightShards.StartIn(tree, command) is { } playwright)
        {
            return new Reading("Playwright", Greps, KeepsLast, Alternatives, Expression)
            {
                Apart = unit => unit.StartsWith('/')
                    ? $"in which a value that begins and ends with a '/' is the expression between the two, and '{unit}' begins with one"
                    : null,
                Given = GivenBy(playwright),
            };
        }

        return string.Equals(filter, FilterOption, StringComparison.Ordinal) && PhpUnitShards.StartIn(tree, command) is { } phpUnit
            ? new Reading("PHPUnit", [FilterOption], KeepsLast, Alternatives, "one expression")
            {
                Apart = unit => PhpUnitShards.Plain.IsMatch(unit)
                    ? null
                    : $"which it reads as an expression only where it begins with a letter or a digit and holds no '/', '@' or '#', and '{unit}' does not",
                Given = GivenBy(phpUnit),
            }
            : null;

        // Every argument the runner reads as its own: what a script of its project gives it, and what the command does.
        static IReadOnlyList<string> GivenBy(RunnerStart start) => [.. start.Scripted, .. start.Own];
    }

    /// <summary>
    /// What joins several filter units into the one value <paramref name="invocation"/>'s runner is given after its
    /// filterArg: the filterJoin it declares; where it declares none, the one its runner reads as the tests any of them
    /// names, where this knows that runner (<see cref="Reading.Joins"/>) - a key left out reads as the one value that
    /// works, so no file that leaves it out, as every one an earlier init wrote does, is refused for it. Null where
    /// nothing joins them - an empty filterJoin, a runner this does not know that declares none, and package:test's
    /// <c>--plain-name</c> - and each unit is given after a filterArg of its own.
    /// </summary>
    /// <param name="invocation">A merged test invocation.</param>
    /// <param name="tree">Where its command starts, and the files there; <see langword="null"/> where that is not known.</param>
    public static string? JoinOf(ResolvedTestInvocation invocation, RunnerTree? tree = null)
    {
        ArgumentNullException.ThrowIfNull(invocation);

        return (invocation.FilterJoin ?? Of(invocation, tree)?.Joins) is { Length: > 0 } join ? join : null;
    }

    /// <summary>
    /// What is wrong with how <paramref name="invocation"/> would give a runner this knows several filter units, as the
    /// file's reader says it: an empty filterJoin, which would give each apart; a filterJoin other than the one its runner
    /// reads as alternatives; and package:test's <c>--plain-name</c>, which takes several neither way. A filterJoin left
    /// out is none of them: the runner's own is used (<see cref="JoinOf"/>).
    /// </summary>
    /// <param name="invocation">The invocation, merged for one operating system.</param>
    public static IEnumerable<string> Misread(ResolvedTestInvocation invocation)
    {
        if (Of(invocation) is not { } reading)
        {
            yield break;
        }

        var join = JoinOf(invocation);

        if (reading.Joins is null)
        {
            yield return $"filterArg '{invocation.FilterArg}' gives {reading.Runner} plain text, so several filter units would reach it "
                + $"neither apart, where it {reading.Twice}, nor joined, where it would look for the join as text; declare "
                + $"'{DartNames[0]}', which reads a regular expression, and they reach it joined by '{Alternatives}'";
        }
        else if (join is null)
        {
            yield return $"filterArg '{invocation.FilterArg}' would reach {reading.Runner} once for each filter unit, an empty "
                + $"filterJoin joining none of them, and of {invocation.FilterArg} it {reading.Twice} - never the tests any unit "
                + $"names; leave filterJoin out, and they reach it as {reading.Reads}, joined by '{reading.Joins}'";
        }
        else if (!string.Equals(join, reading.Joins, StringComparison.Ordinal))
        {
            yield return OtherJoin(reading, join);
        }
    }

    /// <summary>
    /// Refuses <paramref name="units"/> where <paramref name="invocation"/>'s runner is one this knows and they would not
    /// reach it as the tests any of them names: given apart, where nothing joins them (<see cref="JoinOf"/>) - an empty
    /// filterJoin - or to package:test's <c>--plain-name</c> at all; joined by another than its own, which the file's
    /// reader refuses where it can tell the runner, and which a script of the project in <paramref name="tree"/> may show
    /// only here; and joined where one of them would change what its runner reads the joined value as
    /// (<see cref="Reading.Apart"/>). One unit, or a runner this does not know, passes.
    /// </summary>
    /// <param name="invocation">The resolved invocation.</param>
    /// <param name="units">The filter units given.</param>
    /// <param name="tree">Where its command starts, and the files there; <see langword="null"/> where that is not known.</param>
    /// <exception cref="HarnessException">The units would not choose what they name (<see cref="HarnessExit.UsageError"/>).</exception>
    public static void RefuseApart(ResolvedTestInvocation invocation, IReadOnlyList<string> units, RunnerTree? tree = null)
    {
        ArgumentNullException.ThrowIfNull(units);

        if (units.Count < 2 || Of(invocation, tree) is not { } reading)
        {
            return;
        }

        var count = units.Count.ToString(System.Globalization.CultureInfo.InvariantCulture);

        if (reading.Joins is null)
        {
            throw new HarnessException(
                HarnessExit.UsageError,
                $"{count} filter units would reach {reading.Runner} after {invocation.FilterArg}, which reads its value as plain text: "
                + $"given apart it {reading.Twice}, and joined it would look for the join as text - never the tests any of them "
                + $"names. Declare filterArg '{DartNames[0]}' in the test settings, so they reach it as one regular expression, "
                + $"joined by '{Alternatives}'.");
        }

        var join = JoinOf(invocation, tree);

        if (join is null)
        {
            throw new HarnessException(
                HarnessExit.UsageError,
                $"{count} filter units would reach {reading.Runner} apart, the test settings' filterJoin being empty: each after "
                + $"{invocation.FilterArg}, of which it {reading.Twice} - never the tests any of them names. Leave filterJoin out "
                + $"of the test settings, so they reach it as {reading.Reads}, joined by '{reading.Joins}'.");
        }

        if (!string.Equals(join, reading.Joins, StringComparison.Ordinal))
        {
            throw new HarnessException(HarnessExit.UsageError, $"{count} filter units would reach {reading.Runner} so: {OtherJoin(reading, join)}.");
        }

        if (reading.Apart is { } apart && units.Select(apart).FirstOrDefault(why => why is not null) is { } apartWhy)
        {
            throw new HarnessException(
                HarnessExit.UsageError,
                $"{count} filter units would reach {reading.Runner} as {reading.Reads}, {apartWhy}: never the tests any of them names. "
                + "Give that unit in a run of its own.");
        }
    }

    /// <summary>
    /// Refuses a filter given where <paramref name="invocation"/>'s runner is one this knows and its own args, or a script
    /// of its project that starts it (<see cref="Reading.Given"/>), give the filter option already, in any spelling, after
    /// it or after it and '=' (<see cref="Ctest.Values"/>): the runner reads the two as it reads its option given twice, so
    /// the filter would not choose the tests it names among theirs.
    /// </summary>
    /// <param name="invocation">The resolved invocation.</param>
    /// <param name="tree">Where its command starts, and the files there; <see langword="null"/> where that is not known.</param>
    /// <exception cref="HarnessException">The runner is given the filter option already (<see cref="HarnessExit.UsageError"/>).</exception>
    public static void RefuseGivenInArgs(ResolvedTestInvocation invocation, RunnerTree? tree = null)
    {
        if (Of(invocation, tree) is not { } reading)
        {
            return;
        }

        var inArgs = Ctest.Values(invocation.Args, reading.Spellings).Values.Count > 0;

        if (inArgs || Ctest.Values(reading.Given, reading.Spellings).Values.Count > 0)
        {
            throw new HarnessException(
                HarnessExit.UsageError,
                $"A filter was given, and {(inArgs ? "the test settings' args give" : $"the script of its project that starts {reading.Runner} gives")} "
                + $"{invocation.FilterArg} already, of which {reading.Runner} {reading.Twice}: the filter would not choose the tests it "
                + "names among theirs. " + (inArgs ? "Give it in the args, or take theirs out." : "Give it in the script, or take the script's out."));
        }
    }

    /// <summary>How package:test, by the program <paramref name="runner"/> names, reads <paramref name="filter"/>; null where it is neither of its options that choose tests by name.</summary>
    private static Reading? PackageTest(string runner, string[] names, string[] plainNames, string filter)
        => names.Contains(filter, StringComparer.Ordinal) ? new Reading(runner, names, MatchesEvery, Alternatives, Expression)
            : plainNames.Contains(filter, StringComparer.Ordinal) ? new Reading(runner, plainNames, "runs only a test whose name holds every one", Joins: null, "plain text")
            : null;

    /// <summary>What is wrong with joining units by <paramref name="join"/> for a runner that reads them as <paramref name="reading"/> says, to end a sentence.</summary>
    private static string OtherJoin(Reading reading, string join)
        => $"filterJoin '{join}' joins nothing to {reading.Runner}, which reads what it joins as {reading.Reads} "
            + $"holding '{join}', so joined filter units would not choose the tests any of them names; leave filterJoin "
            + $"out, and they reach it joined by '{reading.Joins}'";

    /// <summary>How a runner this knows reads the filter units given after its filter option.</summary>
    /// <param name="Runner">The runner, as a sentence names it.</param>
    /// <param name="Spellings">Every spelling of its filter option.</param>
    /// <param name="Twice">What it makes of its filter option given more than once, to end a sentence.</param>
    /// <param name="Joins">What joins several units into one value it reads as the tests any of them names; null where nothing does.</param>
    /// <param name="Reads">What it reads one joined value as, to end a sentence.</param>
    internal sealed record Reading(string Runner, IReadOnlyList<string> Spellings, string Twice, string? Joins, string Reads)
    {
        /// <summary>
        /// Why a unit, joined with others, would change what the runner reads the joined value as - so that it is given in a
        /// run of its own - as a clause that names it, to follow what the value is read as; null where it would not, or of
        /// every unit where the runner reads any joined so.
        /// </summary>
        public Func<string, string?>? Apart { get; init; }

        /// <summary>
        /// Every argument the runner reads as its own where its command is known to start it (<see cref="RunnerStart"/>) -
        /// what a script of its project gives it among them, which the invocation's args do not show; empty where those
        /// args are all that is read for it.
        /// </summary>
        public IReadOnlyList<string> Given { get; init; } = [];
    }
}
