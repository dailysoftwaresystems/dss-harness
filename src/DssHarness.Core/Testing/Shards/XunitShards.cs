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
/// Measured of its own runner with xUnit v3 4.0.2. <c>-list full/json</c> lists what its arguments choose and
/// runs none, a theory once for all its rows; <c>-id</c> keeps only tests that <c>-class</c>, or a query, chooses too. Its
/// file of arguments, named after <c>@@</c>, holds one a line and no comment, and is its whole command line
/// or refused, so everything it is given is in the file. 4.0.2 says <c>-trx</c> goes with the next major version and takes
/// <c>-result-trx</c>, which one before 4 does not know: such a program is refused, naming the least. It exits 0 where it ran no test, which is caught by what it reported.
/// A ctest entry's own filter is read here as the other frameworks' are (<see cref="IReadsItsFilter"/>), as its own runner
/// reads and matches it (<see cref="XunitFilter"/>, ported from 4.0.2): <c>-class</c>, <c>-method</c>, <c>-namespace</c>,
/// <c>-trait</c>, <c>-displayName</c>, their exclusions and a query, and the tests given by their ids (<c>-id</c>), all of it in its file of arguments too. Not read, so such an entry lists itself by its own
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

    /// <summary>The least version of xUnit v3 whose own runner is asked: the first that knows <see cref="Report"/>.</summary>
    private const int Oldest = 4;

    /// <summary>The option that writes a TRX.</summary>
    private const string Report = "-result-trx";

    /// <summary>It, and the name it had, which its runner still takes.</summary>
    private static readonly string[] OwnReports = ["-trx", Report];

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

    /// <inheritdoc/>
    public bool FailsWith(int? code) => code is 1 or 2;

    /// <inheritdoc/>
    public string Runner => "xUnit v3's own executable";

    /// <inheritdoc/>
    public string? TakesWhole => null;

    /// <inheritdoc/>
    public string? NameIn(TestUnit unit, AffectedTest test) => DotnetClasses.NameIn(unit, test);

    /// <inheritdoc/>
    /// <remarks>Read of the runner's own code, 4.0.2 (<c>ConsoleRunner.EntryPoint</c>, <c>ProjectAssemblyRunner.Run</c>): what it ends 1 for is its failed tests and its errors, added.</remarks>
    public string? Untold => "xUnit v3's own runner ends 1 where a test failed, as it does where an error came outside its tests - what a class, a collection or the assembly took down - and Microsoft.Testing.Platform's, which ends 2 where a test failed, is started here with no build that says which extensions its program registers, so neither code tells a run that failed by its red tests alone from one that failed beside them too";

    /// <inheritdoc/>
    public IReadOnlyList<string> Frameworks => [Codebase.CodeTestFrameworks.XUnit];

    /// <inheritdoc/>
    /// <remarks>The class that runs it, by the name its listing gives a class (<see cref="DotnetClasses.Holding"/>).</remarks>
    public IEnumerable<TestUnit> Holding(TestListing listing, AffectedTest test) => DotnetClasses.Holding(listing, test);

    /// <inheritdoc/>
    public IEnumerable<TestUnit> OfProjects(TestListing listing, AffectedLack lack) => DotnetClasses.OfProjects(listing, lack);

    /// <inheritdoc/>
    /// <remarks>A class listed by a name its source gives it (<see cref="DotnetClasses.MayHold"/>).</remarks>
    public IEnumerable<UntoldUnit> MayHold(TestListing listing, UntoldAsk ask) => DotnetClasses.MayHold(listing, ask);

    /// <inheritdoc/>
    public string Reports => "*.trx";

    /// <inheritdoc/>
    public bool Matches(SplitTests tests)
    {
        ArgumentNullException.ThrowIfNull(tests);

        return OwnProgram.Takes(tests, this, () => Words(tests));
    }

    /// <inheritdoc/>
    bool IOwnOptions.AreOwn(IReadOnlyList<string> arguments)
        => arguments.Any(((IOwnOptions)this).IsOwn) || arguments.Zip(arguments.Skip(1)).Any(pair => pair.First.Equals(ById, StringComparison.OrdinalIgnoreCase) && IsId(pair.Second));

    /// <summary>Whether <paramref name="value"/> is written as xUnit writes a test's id: a SHA-256 in lower case, which no other program's <c>-id</c> is taken for.</summary>
    private static bool IsId(string value) => value.Length == 64 && value.All(char.IsAsciiHexDigitLower);

    /// <summary>
    /// The runner's own arguments as it reads them (<c>GetArguments</c>): each line of its file of arguments, its blanks cut, that is not empty, where <c>@@</c> and that file are all it is given, read from where it
    /// starts; else what it is given. Null where the file cannot be read: the runner then prints its help, and runs no test.
    /// </summary>
    private static IReadOnlyList<string>? Words(SplitTests tests)
    {
        var own = Parts(tests.Command).Own;

        if (own is not [File, var file])
        {
            return own;
        }

        try
        {
            return [.. tests.Files.ReadAllText(Path.GetFullPath(file, tests.Start)).ReplaceLineEndings("\n").Split('\n').Select(line => line.Trim()).Where(line => line.Length > 0)];
        }
        catch (Exception unread) when (KnownCauses.FileFailure(unread) || unread is ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    /// <inheritdoc/>
    bool IOwnOptions.IsOwn(string argument) => DotnetOptions.Is(argument, OwnOptions) || DotnetOptions.Is(argument, PlatformOptions);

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
    /// <remarks>Its own runner's report, by either name of it, taken off with its file, its file of arguments read in its place; on the testing platform, the command itself.</remarks>
    public TestCommand Unreported(SplitTests tests)
    {
        ArgumentNullException.ThrowIfNull(tests);

        return OnPlatform(tests) ? tests.Command : tests.Command with { Arguments = [.. Parts(tests.Command).Before, .. DotnetOptions.Without(Words(tests) ?? Parts(tests.Command).Own, OwnReports)] };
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

        var (listed, _) = await OwnListingAsync(tests, cancellationToken).ConfigureAwait(false);
        var (marks, unread) = DotnetMarks.Read(tests, Named(tests), tests.Start);
        var units = TestApplications.UnitsOf(listed, ById, ById, marks is null ? null : [(marks, listed.Select(test => test.Class!))]);

        return new TestListing(units, DotnetOptions.Values(own, OwnReports).Count > 0 ? [] : [Report]) { OneAtATime = unread ?? OneWorker.OfApplication(tests, Words(tests) ?? own, tests.Start) };
    }

    /// <inheritdoc/>
    /// <remarks>
    /// Its own runner's filters taken off with their values (<see cref="XunitFilter.Unfiltered"/>), the ids of tests among them, and its report
    /// (<see cref="Unreported"/>), its file of arguments read in its place (<see cref="Words"/>); none on the testing platform's command line, whose filter options each take several
    /// values, nor where its tests are given by a VSTest filter or as xUnit serialized them (<c>-run</c>), which are not read here.
    /// </remarks>
    TestCommand? IReadsItsFilter.Unfiltered(SplitTests tests)
    {
        ArgumentNullException.ThrowIfNull(tests);

        return !OnPlatform(tests) && Words(tests) is { } own && XunitFilter.Unfiltered(own) is { } kept
            ? tests.Command with { Arguments = [.. Parts(tests.Command).Before, .. DotnetOptions.Without(kept, OwnReports)] }
            : null;
    }

    /// <inheritdoc/>
    /// <remarks>
    /// Its listing as JSON, which says each test's assembly, class, method, display name and traits: its
    /// <see cref="TestListing.About"/>.
    /// </remarks>
    async Task<TestListing> IReadsItsFilter.ProgramAsync(SplitTests program, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(program);

        var (tests, json) = await OwnListingAsync(program, cancellationToken).ConfigureAwait(false);

        return new TestListing(TestApplications.UnitsOf(tests, ById, ById), json);
    }

    /// <inheritdoc/>
    /// <remarks>
    /// The entry's own filters, read and matched as its runner reads and matches them (<see cref="XunitFilter"/>), against
    /// each test of the program's listing (<see cref="XunitCases"/>); the classes of the tests they choose. A filter of whole
    /// names - of classes, methods, display names or namespaces - is looked up, as ids are; any other is asked of every test.
    /// </remarks>
    Func<SplitTests, IReadOnlySet<string>?> IReadsItsFilter.Chooser(SplitTests program, TestListing listing)
    {
        ArgumentNullException.ThrowIfNull(program);
        ArgumentNullException.ThrowIfNull(listing);

        var cases = listing.About is [var json] && TestApplications.ReadXunit(json, Named(program), null).Listed is { } listed
            ? XunitCases.Of(listed, program.Platform)
            : null;

        return tests => cases is not null && !OnPlatform(tests) && Words(tests) is { } own && XunitFilter.Read(own) is { } filter
            ? cases.Chosen(filter)
            : null;
    }

    /// <summary>
    /// What its own runner lists of <paramref name="tests"/>' command as JSON, read (<see cref="TestApplications.ReadXunit"/>),
    /// and the JSON itself. Which xUnit it runs on is asked first.
    /// </summary>
    /// <exception cref="HarnessException">It could not list them so, or runs on an xUnit older than the least (<see cref="Oldest"/>).</exception>
    private static async Task<(IReadOnlyList<ApplicationTest> Tests, string Json)> OwnListingAsync(SplitTests tests, CancellationToken cancellationToken)
    {
        var (before, own) = Parts(tests.Command);
        var named = Named(tests);
        var about = await tests.Ask(Application(tests) with { Arguments = [.. before, "-assemblyInfo"] }, cancellationToken).ConfigureAwait(false);
        var version = VersionOf(about.Output) ?? throw Unlisted($"'{named}' did not say which xUnit it runs on: {about.Said}");

        if (version.Major < Oldest)
        {
            throw Unlisted($"'{named}' runs on xUnit v3 {version}, and {Oldest}.0 is the least whose own runner is asked: give its project xunit.v3 {Oldest}.0 or a later one");
        }

        var answer = await tests.Ask(Application(tests) with { Arguments = [.. before, .. own, "-list", "full/json"] }, cancellationToken).ConfigureAwait(false);
        var (found, unread) = TestApplications.ReadXunit(answer.Output, named, DotnetOptions.Values(own, "-explicit").LastOrDefault());

        return answer.ExitCode == 0 && found is not null
            ? (found, answer.Output)
            : throw Unlisted($"'{named}' could not list its tests as JSON: {answer.Said}{(unread is null ? string.Empty : $", which {unread}")}");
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

        if (OnPlatform(tests))
        {
            var handed = Handed(tests, Parts(tests.Command).Own);
            var placed = DotnetTest.OptionValues(handed, DotnetOptions.ResultsDirectoryName).Count > 0;

            return TestApplications.Given(tests, listing, units, next, run => placed ? run.Command.Arguments : [.. run.Command.Arguments, DotnetOptions.ResultsDirectory, run.Results], handed);
        }

        var run = next();
        var (before, own) = Parts(run.Command);
        IEnumerable<string> ids = units.SelectMany(unit => unit.Tests).Select(test => test.Given).Distinct(StringComparer.Ordinal).SelectMany(id => new[] { ById, id });
        IReadOnlyList<string> report = listing.About is [var option] ? [option, Path.Combine(run.Results, ReportName)] : [];

        tests.Write(run.Given, string.Concat(own.Concat(ids).Concat(report).Select(line => line + "\n")), CancellationToken.None);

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

    /// <summary>
    /// What starts the executable before its own arguments - the assembly, where it is started through <c>dotnet</c>, by the
    /// one reading of a program's name (<see cref="Processes.ProgramTable.IsNamed"/>) - and those.
    /// </summary>
    private static (IReadOnlyList<string> Before, IReadOnlyList<string> Own) Parts(TestCommand command)
    {
        var assembly = Processes.ProgramTable.IsNamed(command.Program, DotnetAdapter.ProgramName)
            ? command.Arguments.TakeWhile(argument => !argument.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)).Count() + 1
            : 0;

        return assembly > command.Arguments.Count ? ([], command.Arguments) : ([.. command.Arguments.Take(assembly)], [.. command.Arguments.Skip(assembly)]);
    }

    /// <summary>The version of the xUnit <paramref name="about"/> says, as its runner writes it of its assembly, without what follows its numbers; null where it does not.</summary>
    private static Version? VersionOf(string about)
    {
        try
        {
            var document = JsonDepth.ParseDocument(about);

            return document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty("core-framework", out var framework)
                && framework.ValueKind == JsonValueKind.String
                && Version.TryParse(framework.GetString()!.Split('-', '+')[0], out var version)
                    ? version
                    : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
