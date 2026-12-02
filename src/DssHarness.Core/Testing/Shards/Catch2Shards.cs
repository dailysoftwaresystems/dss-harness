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
/// file, and read back from its XML report. Catch2 3 only, and known by the options only it takes
/// (<see cref="OwnProgram"/>).
/// </summary>
/// <remarks>
/// <para>
/// Read from the source and the documentation of Catch2 3.16.1; measured end to end with 3.16.1, of its two-file form,
/// on Windows - the listing of a project of tests, the file of names each shard is given and the report each wrote,
/// held to the run that was not split - and the rest was not. A listing is of what the command's own specs choose, its
/// hidden tests only where one chooses them, whatever shard it is told it is, and Catch2's XML reporter writes it as
/// XML: to a file, which is read, and printed beside it, where one program prints one. Where the command starts several
/// programs, each writes over the file the one before it wrote, and as many are printed. Only on Windows does it read a
/// spec that begins with <c>/</c> as an option. A name is matched whatever its case and the blanks around it, so names
/// that differ in those alone run together. Two specs given apart are read as one that both must match, a file of them
/// as ones any of which may; so each shard is given its names in such a file, in place of the command's own specs and
/// file. There each is in quotes, with <c>\</c> before the characters Catch2 reads as its own in them; a <c>*</c> at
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

    /// <summary>How a reporter is given the file it writes, after its name.</summary>
    private const string ReporterOut = "::out=";

    /// <summary>How a listing its XML reporter writes begins: its root.</summary>
    private const string ListingRoot = "<MatchingTests";

    /// <summary>What Catch2 reads as its own in quotes.</summary>
    private const string Special = "\\\",";

    /// <summary>What Catch2 takes for a blank at either end of a name.</summary>
    private static readonly char[] Blanks = [' ', '\t', '\r', '\n'];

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
        Valued = RunnerOptions.Set(
            "--out --reporter --name --abortx --warn --durations --min-duration --input-file --section --generator-index "
            + "--path-filter --verbosity --order --rng-seed --colour-mode --wait-for-keypress --benchmark-samples "
            + "--benchmark-resamples --benchmark-confidence-interval --benchmark-warmup-time --shard-count --shard-index "
            + "--premature-exit-guard-file"),
        Flags = RunnerOptions.Set(
            "--success --break --nothrow --invisibles --filenames-as-tags --abort --list-tests --list-tags --list-reporters "
            + "--list-listeners --skip-benchmarks --benchmark-no-analysis --libidentify --allow-running-no-tests --help"),
        Joins = "=:",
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

    /// <inheritdoc/>
    public string Runner => "Catch2";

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

        return test.Cases ? ListingIndex.Keyed(listing, nameof(Catch2Shards), TemplateOf, name) : ListingIndex.Named(listing, name);
    }

    /// <summary>What a listed test case may be a template test case's case of: what its name holds before each <c> - </c> in it.</summary>
    private static IEnumerable<string> TemplateOf(TestUnit unit)
    {
        for (var at = unit.Name.IndexOf(" - ", StringComparison.Ordinal); at >= 0; at = unit.Name.IndexOf(" - ", at + 1, StringComparison.Ordinal))
        {
            yield return unit.Name[..at];
        }
    }

    /// <inheritdoc/>
    public bool Matches(SplitTests tests)
    {
        ArgumentNullException.ThrowIfNull(tests);

        return OwnProgram.Takes(tests, this);
    }

    /// <inheritdoc/>
    bool IOwnOptions.IsOwn(string argument)
        => argument.Contains(ReporterOut, StringComparison.Ordinal) || OwnOptions.Contains(argument.Split('=', ':')[0]);

    /// <inheritdoc/>
    /// <remarks>None: Catch2's tests are a program of their own, known by an option only its programs take, whatever it is called.</remarks>
    public bool Reads(string program) => false;

    /// <inheritdoc/>
    public string? Problem(SplitTests tests)
    {
        ArgumentNullException.ThrowIfNull(tests);

        var words = Options.Read(tests.Command.Arguments);

        return words.UnclearProblem
            ?? words.Refused(Refused)
            ?? (tests.Variable("BAZEL_TEST") is null ? null : "its environment sets BAZEL_TEST, with which Catch2 takes its tests and its shards from Bazel")
            ?? (tests.Platform == PlatformNames.Windows && words.Targets.FirstOrDefault(target => target.StartsWith('/')) is { } slashed
                ? $"its args give '{slashed}', which Catch2 reads as an option on Windows: put it in quotes of its own, as in '\"{slashed}\"'"
                : null)
            ?? words.Values(Reporter)
                .Select(reporter => reporter.Split("::").FirstOrDefault(part => part.StartsWith("out=", StringComparison.Ordinal)) is { } named ? named["out=".Length..] : null)
                .Concat(words.Values(Out))
                .Where(path => path is { Length: > 0 } and not "-" && path[0] != '%')
                .Select(path => ShardReports.Apart(tests, path!))
                .FirstOrDefault(problem => problem is not null);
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

        tests.Files.DeleteFile(list);

        // Written to a file, which is read, and printed beside it, which is counted.
        var answer = await tests.Ask(
            tests.Command with { Arguments = words.With(["--list-tests", $"{Reporter}=xml{ReporterOut}{list}", $"{Reporter}=xml{ReporterOut}-"], null, Reporter, Out) },
            cancellationToken).ConfigureAwait(false);

        if (answer.ExitCode != 0 || !tests.Files.FileExists(list))
        {
            throw Unlisted($"did not list its tests as XML, as Catch2 3 does: {answer.Said}");
        }

        var names = new List<string>();

        if (Read(() => new StreamReader(tests.Files.OpenRead(list), Encoding.UTF8), names.Add) is { } problem)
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
        ]);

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

        tests.Files.WriteAllTextAtomic(run.Given, string.Concat(units.Select(unit => unit.Tests[0].Given + "\n")));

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

        return [test.Name];
    }

    /// <summary>Whether a line of the file it reads can choose <paramref name="name"/> and no other.</summary>
    private static bool Nameable(string name)
        => name.Length > 0
            && name[0] != '*'
            && name[^1] != '*'
            && !name.StartsWith("exclude:", StringComparison.Ordinal)
            && name.AsSpan().IndexOfAny('\r', '\n') < 0;

    /// <summary>What every name Catch2 takes for <paramref name="name"/> is alike in.</summary>
    private static string Folded(string name) => name.ToLowerInvariant();

    /// <inheritdoc/>
    /// <remarks>Its specs, where no file of them stands beside them: Catch2 reads those as ones any of which may match.</remarks>
    TestCommand? IReadsItsFilter.Unfiltered(SplitTests tests)
    {
        ArgumentNullException.ThrowIfNull(tests);

        var words = Options.Read(tests.Command.Arguments);

        return words.UnclearProblem is null && words.Targets.Count > 0 && !words.Gives(InputFile)
            ? tests.Command with { Arguments = words.With([], []) }
            : null;
    }

    /// <inheritdoc/>
    /// <remarks>
    /// One spec that is a name alone (<see cref="Plain"/>), matched as Catch2 matches a name, whatever its case and the
    /// blanks around it, by one table of the listing's names; several specs, which must all match, or any other spec, are
    /// not read.
    /// </remarks>
    Func<SplitTests, IReadOnlySet<string>?> IReadsItsFilter.Chooser(SplitTests program, TestListing listing)
    {
        ArgumentNullException.ThrowIfNull(listing);

        var alike = listing.Units.ToLookup(unit => Folded(unit.Name), unit => unit.Name, StringComparer.Ordinal);

        return tests => Options.Read(tests.Command.Arguments).Targets is [var spec] && Plain(spec) is { } name
            ? alike[Folded(name.Trim(Blanks))].ToHashSet(StringComparer.Ordinal)
            : null;
    }

    /// <summary>
    /// The name <paramref name="spec"/> gives where it is a name alone - no quote, comma or tag of Catch2's, no exclusion
    /// and no wildcard at either end - each backslash's character taken as it is; null where it is more.
    /// </summary>
    /// <param name="spec">A spec as the command gives it.</param>
    private static string? Plain(string spec)
    {
        var name = new StringBuilder(spec.Length);

        for (var at = 0; at < spec.Length; at++)
        {
            Work.Step();

            switch (spec[at])
            {
                case '\\' when at + 1 < spec.Length:
                    name.Append(spec[++at]);
                    break;

                case '"' or ',' or '[' or ']':
                case '*' when at == 0 || at == spec.Length - 1:
                case '~' when at == 0:
                    return null;

                default:
                    name.Append(spec[at]);
                    break;
            }
        }

        return name.Length == 0 || spec.StartsWith("exclude:", StringComparison.Ordinal) ? null : name.ToString();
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
    /// it; and answers why it is none, null where it was read whole.
    /// </summary>
    private static string? Read(Func<TextReader> open, Action<string> each)
    {
        try
        {
            using var text = open();
            using var reader = JUnitReport.ReaderOf(text);

            if (JUnitReport.RootOf(reader) is not "MatchingTests" and var root)
            {
                return $"the root of what it wrote is '{root}', and a listing's is 'MatchingTests'";
            }

            JUnitReport.ElementsOf(reader, () => reader.LocalName == "TestCase", test => each(((string?)test.Element("Name") ?? string.Empty).Trim(Blanks)));
            return null;
        }
        catch (XmlException ex)
        {
            return JUnitReport.Unread(ex, open);
        }
    }
}
