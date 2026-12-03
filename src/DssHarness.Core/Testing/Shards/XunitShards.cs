using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using DssHarness.Core.Build;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Json;
using DssHarness.Core.Results;
using DssHarness.Core.Testing.Affected;
using DssHarness.Core.Text;

namespace DssHarness.Core.Testing.Shards;

/// <summary>
/// The tests of xUnit v3's own executable in shards, each class a unit: listed by it, given in a file, and read back from
/// its TRX. It is known by the options only it takes - as its invocation's filterArg, or among its args - and reads one of
/// two command lines, which those options say: Microsoft.Testing.Platform's, where its project asks for that
/// (<see cref="TestApplications"/>), or its own runner's, which is given its tests by their ids.
/// </summary>
/// <remarks>
/// Measured of its own runner with xUnit v3 4.0.2 and 3.2.2. <c>-list full/json</c> lists what its arguments choose and
/// runs none, a theory once for all its rows; <c>-id</c> keeps only tests that <c>-class</c>, or a query, chooses too. Its
/// file of arguments, named after <c>@@</c>, holds one a line and no comment, and is its whole command line
/// or refused, so everything it is given is in the file. 4.0.2 says <c>-trx</c> goes with the next major version and takes
/// <c>-result-trx</c>, which 3.2.2 does not know. It exits 0 where it ran no test, which is caught by what it reported.
/// A ctest entry's own filter is read here as the other frameworks' are (<see cref="IReadsItsFilter"/>), as its own runner
/// reads and matches it (<see cref="XunitFilter"/>, ported from 4.0.2): <c>-class</c>, <c>-method</c>, <c>-namespace</c>,
/// <c>-trait</c>, <c>-displayName</c>, their exclusions and a query. Not read, so such an entry lists itself by its own
/// command: a VSTest filter, the testing platform's filter options, each of which takes several values, a pattern beyond
/// ASCII, and a filter of a program one of whose names holds a dotless i or a long s, which runtimes fold differently.
/// </remarks>
public sealed class XunitShards : ITestShardStrategy, IOwnOptions, IReadsItsFilter
{
    /// <summary>What a run's report is called where the leg's command names none of its own.</summary>
    public const string ReportName = "xunit.trx";

    private const string ById = "-id";
    private const string Serialized = "-run";
    private const string File = "@@";

    /// <summary>The first version that takes the second of <see cref="OwnReports"/> in place of the first.</summary>
    private const int ReportsByResult = 4;

    /// <summary>The options that write a TRX, as each version names it.</summary>
    private static readonly string[] OwnReports = ["-trx", "-result-trx"];

    /// <summary>What its own runner alone takes, and nothing of another runner's.</summary>
    private static readonly string[] OwnOptions =
    [
        "-class", "-class-", "-method", "-method-", "-namespace", "-namespace-", "-trait", "-trait-", "-displayName", "-displayName-", "-filterVSTest",
    ];

    /// <summary>What it alone adds to the platform's command line.</summary>
    private static readonly string[] PlatformOptions =
    [
        "--filter-class", "--filter-not-class", "--filter-method", "--filter-not-method", "--filter-namespace", "--filter-not-namespace",
        "--filter-trait", "--filter-not-trait", "--filter-display-name", "--filter-not-display-name", "--filter-query", "--report-xunit-trx",
    ];

    private static readonly Regex MajorVersion = LinearRegex.Compile(@"^(?<major>\d+)\.");

    /// <inheritdoc/>
    public string Runner => "xUnit v3's own executable";

    /// <inheritdoc/>
    public IReadOnlyList<string> Frameworks => [Codebase.CodeTestFrameworks.XUnit];

    /// <inheritdoc/>
    public bool RunsPrograms => false;

    /// <inheritdoc/>
    public NamedChoice Named(SplitTests tests, TestListing listing, string name) => NamedChoice.Unread("a .NET runner reads a name as a filter expression - a test's name that holds it, its case folded - which is not read here");

    /// <inheritdoc/>
    /// <remarks>The class that runs it, by the name its listing gives a class (<see cref="DotnetClasses.Holding"/>).</remarks>
    public IEnumerable<TestUnit> Holding(TestListing listing, AffectedTest test) => DotnetClasses.Holding(listing, test);

    /// <inheritdoc/>
    public string Reports => "*.trx";

    /// <inheritdoc/>
    public bool Matches(SplitTests tests)
    {
        ArgumentNullException.ThrowIfNull(tests);

        return OwnProgram.Takes(tests, this);
    }

    /// <inheritdoc/>
    bool IOwnOptions.IsOwn(string argument) => DotnetOptions.Is(argument, OwnOptions) || DotnetOptions.Is(argument, PlatformOptions);

    /// <inheritdoc/>
    /// <remarks>None: xUnit's tests are a program of their own, known by an option only its programs take, whatever it is called.</remarks>
    public bool Reads(string program) => false;

    /// <inheritdoc/>
    public string? Problem(SplitTests tests)
    {
        ArgumentNullException.ThrowIfNull(tests);

        var (_, own) = Parts(tests.Command);

        if (OnPlatform(tests))
        {
            // Started by itself: its results directory is its own arguments' alone, read from where it starts.
            var handed = Handed(tests, own);

            return TestApplications.Problem(
                tests,
                [],
                handed,
                DotnetTest.OptionValues(handed, DotnetOptions.ResultsDirectoryName) is { Count: > 0 } directories ? (directories[^1], tests.Start) : null);
        }

        return ListingProblem(tests) ?? DotnetOptions.Values(own, OwnReports).Select(report => ShardReports.Apart(tests, report)).FirstOrDefault(problem => problem is not null);
    }

    /// <inheritdoc/>
    /// <remarks>Where its report is written is none of a listing's (<see cref="TestApplications.ListingProblem"/> on the testing platform).</remarks>
    public string? ListingProblem(SplitTests tests)
    {
        ArgumentNullException.ThrowIfNull(tests);

        var (_, own) = Parts(tests.Command);

        if (OnPlatform(tests))
        {
            return TestApplications.ListingProblem([], Handed(tests, own));
        }

        if (own.FirstOrDefault(argument => argument is ById or Serialized) is { } chosen)
        {
            return $"its args give '{chosen}', which is how each shard is given its tests";
        }

        if (own.Contains(File, StringComparer.Ordinal))
        {
            return $"its args give '{File}', which xUnit's runner takes alone, as each shard is given its tests";
        }

        return own.Any(argument => argument.Length == 0 || argument.AsSpan().IndexOfAny('\r', '\n') >= 0)
            ? "its args give an empty argument, or one of several lines, which the file each shard is given cannot hold"
            : null;
    }

    /// <inheritdoc/>
    /// <remarks>Its own runner's report, by the name each version gives it, taken off with its file; on the testing platform, the command itself.</remarks>
    public TestCommand Unreported(SplitTests tests)
    {
        ArgumentNullException.ThrowIfNull(tests);

        var (before, own) = Parts(tests.Command);

        return OnPlatform(tests) ? tests.Command : tests.Command with { Arguments = [.. before, .. DotnetOptions.Without(own, OwnReports)] };
    }

    /// <inheritdoc/>
    public async Task<TestListing> ListAsync(SplitTests tests, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(tests);

        var (_, own) = Parts(tests.Command);

        if (OnPlatform(tests))
        {
            return await TestApplications.ListAsync(tests, [new TestApplication(Named(tests), Application(tests))], own, cancellationToken).ConfigureAwait(false);
        }

        var units = TestApplications.UnitsOf((await OwnListingAsync(tests, cancellationToken).ConfigureAwait(false)).Tests, ById);

        return DotnetOptions.Values(own, OwnReports).Count > 0
            ? new TestListing(units)
            : new TestListing(units, OwnReports[await MajorAsync(tests, "how it is asked for its report", cancellationToken).ConfigureAwait(false) < ReportsByResult ? 0 : 1]);
    }

    /// <inheritdoc/>
    /// <remarks>
    /// Its own runner's filters taken off with their values (<see cref="XunitFilter.Unfiltered"/>), and its report
    /// (<see cref="Unreported"/>); none on the testing platform's command line, whose filter options each take several
    /// values, nor where its tests are given by their ids, in its file of arguments or by a VSTest filter, which are not read
    /// here.
    /// </remarks>
    TestCommand? IReadsItsFilter.Unfiltered(SplitTests tests)
    {
        ArgumentNullException.ThrowIfNull(tests);

        var (before, own) = Parts(tests.Command);

        return !OnPlatform(tests) && XunitFilter.Unfiltered(own) is { } kept
            ? tests.Command with { Arguments = [.. before, .. DotnetOptions.Without(kept, OwnReports)] }
            : null;
    }

    /// <inheritdoc/>
    /// <remarks>
    /// Its listing as JSON, which says each test's assembly, class, method, display name and traits, and the major version
    /// of the xUnit it runs on, which says which filters it takes: its <see cref="TestListing.About"/> the two.
    /// </remarks>
    async Task<TestListing> IReadsItsFilter.ProgramAsync(SplitTests program, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(program);

        var (tests, json) = await OwnListingAsync(program, cancellationToken).ConfigureAwait(false);
        var major = await MajorAsync(program, "which filters it takes", cancellationToken).ConfigureAwait(false);

        return new TestListing(TestApplications.UnitsOf(tests, ById), major.ToString(CultureInfo.InvariantCulture), json);
    }

    /// <inheritdoc/>
    /// <remarks>
    /// The entry's own filters, read and matched as its runner reads and matches them (<see cref="XunitFilter"/>), against
    /// each test of the program's listing (<see cref="XunitCases"/>); the classes of the tests they choose. A filter of whole
    /// names - of classes, methods, display names or namespaces - is looked up; any other is asked of every test.
    /// </remarks>
    Func<SplitTests, IReadOnlySet<string>?> IReadsItsFilter.Chooser(SplitTests program, TestListing listing)
    {
        ArgumentNullException.ThrowIfNull(program);
        ArgumentNullException.ThrowIfNull(listing);

        (int Major, XunitCases? Cases) read = listing.About is [var version, var json]
            && int.TryParse(version, NumberStyles.None, CultureInfo.InvariantCulture, out var major)
            && TestApplications.ReadXunit(json, Named(program), null).Listed is { } listed
                ? (major, XunitCases.Of(listed, program.Platform))
                : (0, null);

        return tests => read.Cases is { } cases && !OnPlatform(tests) && XunitFilter.Read(Parts(tests.Command).Own, read.Major) is { } filter
            ? cases.Chosen(filter)
            : null;
    }

    /// <summary>
    /// What its own runner lists of <paramref name="tests"/>' command as JSON, read (<see cref="TestApplications.ReadXunit"/>),
    /// and the JSON itself.
    /// </summary>
    /// <exception cref="HarnessException">It could not list them so.</exception>
    private static async Task<(IReadOnlyList<ApplicationTest> Tests, string Json)> OwnListingAsync(SplitTests tests, CancellationToken cancellationToken)
    {
        var (before, own) = Parts(tests.Command);
        var named = Named(tests);
        var answer = await tests.Ask(Application(tests) with { Arguments = [.. before, .. own, "-list", "full/json"] }, cancellationToken).ConfigureAwait(false);
        var (found, unread) = TestApplications.ReadXunit(answer.Output, named, DotnetOptions.Values(own, "-explicit").LastOrDefault());

        return answer.ExitCode == 0 && found is not null
            ? (found, answer.Output)
            : throw Unlisted($"'{named}' could not list its tests as JSON: {answer.Said}{(unread is null ? string.Empty : $", which {unread}")}");
    }

    /// <summary>The major version of the xUnit <paramref name="tests"/>' program runs on, as it says of its assembly.</summary>
    /// <param name="tests">The tests.</param>
    /// <param name="what">What the version says, to end a refusal's sentence.</param>
    /// <param name="cancellationToken">Stops the asking.</param>
    /// <exception cref="HarnessException">It did not say.</exception>
    private static async Task<int> MajorAsync(SplitTests tests, string what, CancellationToken cancellationToken)
    {
        var about = await tests.Ask(Application(tests) with { Arguments = [.. Parts(tests.Command).Before, "-assemblyInfo"] }, cancellationToken).ConfigureAwait(false);

        return MajorOf(about.Output) ?? throw Unlisted($"'{Named(tests)}' did not say which xUnit it runs on, so nothing says {what}: {about.Said}");
    }

    /// <summary>What starts the executable, saying what it says in English, before its own arguments.</summary>
    private static TestCommand Application(SplitTests tests) => DotnetOptions.InEnglish(tests.Command with { Arguments = Parts(tests.Command).Before });

    /// <summary>The executable, or the assembly <c>dotnet</c> starts, as a refusal names it.</summary>
    private static string Named(SplitTests tests) => Parts(tests.Command).Before.LastOrDefault() ?? tests.Command.Program;

    private static HarnessException Unlisted(string why) => new(HarnessExit.CommandFailed, $"{why}. No test was run.");

    /// <inheritdoc/>
    public IReadOnlyList<ShardRun> Give(SplitTests tests, TestListing listing, IReadOnlyList<TestUnit> units, Func<ShardRun> next)
    {
        ArgumentNullException.ThrowIfNull(tests);
        ArgumentNullException.ThrowIfNull(listing);
        ArgumentNullException.ThrowIfNull(units);
        ArgumentNullException.ThrowIfNull(next);
        ArgumentOutOfRangeException.ThrowIfZero(units.Count);

        var run = next();
        var (before, own) = Parts(run.Command);

        if (OnPlatform(tests))
        {
            var handed = Handed(tests, own);
            IReadOnlyList<string> results = DotnetTest.OptionValues(handed, DotnetOptions.ResultsDirectoryName).Count == 0 ? [DotnetOptions.ResultsDirectory, run.Results] : [];

            return [TestApplications.Given(tests, listing, units, run, [.. run.Command.Arguments, .. results], handed)];
        }

        IEnumerable<string> ids = units.SelectMany(unit => unit.Tests).Select(test => test.Given).Distinct(StringComparer.Ordinal).SelectMany(id => new[] { ById, id });
        IReadOnlyList<string> report = listing.About is [var option] ? [option, Path.Combine(run.Results, ReportName)] : [];

        tests.Files.WriteAllTextAtomic(run.Given, string.Concat(own.Concat(ids).Concat(report).Select(line => line + "\n")));

        return [run with { Command = run.Command with { Arguments = [.. before, File, run.Given] } }];
    }

    /// <inheritdoc/>
    public IEnumerable<string> ListedAs(ReportedTest test) => DotnetOptions.ListedAs(test);

    /// <summary>
    /// What it reads of <paramref name="own"/>, its own arguments, on the platform's command line: each word as it reads it,
    /// a response file it names by its words (<see cref="DotnetTest.ApplicationGiven"/>), from where it starts - where the
    /// leg's tests start, as the harness starts it there itself.
    /// </summary>
    private static IReadOnlyList<string> Handed(SplitTests tests, IReadOnlyList<string> own)
        => [.. DotnetTest.ApplicationGiven(own, tests.Files, tests.Start).Select(word => word.Text)];

    /// <summary>Whether it reads the platform's command line, as an option only it adds there says.</summary>
    private static bool OnPlatform(SplitTests tests) => OwnProgram.Given(tests, argument => DotnetOptions.Is(argument, PlatformOptions));

    /// <summary>What starts the executable before its own arguments - the assembly, where it is started through <c>dotnet</c> - and those.</summary>
    private static (IReadOnlyList<string> Before, IReadOnlyList<string> Own) Parts(TestCommand command)
    {
        var assembly = string.Equals(Path.GetFileNameWithoutExtension(command.Program), DotnetAdapter.ProgramName, StringComparison.OrdinalIgnoreCase)
            ? command.Arguments.TakeWhile(argument => !argument.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)).Count() + 1
            : 0;

        return assembly > command.Arguments.Count ? ([], command.Arguments) : ([.. command.Arguments.Take(assembly)], [.. command.Arguments.Skip(assembly)]);
    }

    /// <summary>The major version of the xUnit <paramref name="about"/> says, as its runner writes it of its assembly; null where it does not.</summary>
    private static int? MajorOf(string about)
    {
        try
        {
            using var document = JsonDepth.ParseDocument(about);

            return document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty("core-framework", out var framework)
                && framework.ValueKind == JsonValueKind.String
                && MajorVersion.Match(framework.GetString()!) is { Success: true } version
                && int.TryParse(version.Groups["major"].ValueSpan, out var major)
                    ? major
                    : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
