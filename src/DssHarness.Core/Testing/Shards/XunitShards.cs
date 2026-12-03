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
/// </remarks>
public sealed class XunitShards : ITestShardStrategy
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

        return Says(tests, [.. OwnOptions, .. PlatformOptions]);
    }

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
            : DotnetOptions.Values(own, OwnReports).Select(report => ShardReports.Apart(tests, report)).FirstOrDefault(problem => problem is not null);
    }

    /// <inheritdoc/>
    public async Task<TestListing> ListAsync(SplitTests tests, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(tests);

        var (before, own) = Parts(tests.Command);
        var application = DotnetOptions.InEnglish(tests.Command with { Arguments = before });
        var named = before.LastOrDefault() ?? tests.Command.Program;

        if (OnPlatform(tests))
        {
            return await TestApplications.ListAsync(tests, [new TestApplication(named, application)], own, cancellationToken).ConfigureAwait(false);
        }

        var answer = await AskAsync([.. own, "-list", "full/json"]).ConfigureAwait(false);
        var (found, unread) = TestApplications.ReadXunit(answer.Output, named, DotnetOptions.Values(own, "-explicit").LastOrDefault());

        if (answer.ExitCode != 0 || found is null)
        {
            throw Unlisted($"'{named}' could not list its tests as JSON: {answer.Said}{(unread is null ? string.Empty : $", which {unread}")}");
        }

        var units = TestApplications.UnitsOf(found, ById);

        if (DotnetOptions.Values(own, OwnReports).Count > 0)
        {
            return new TestListing(units);
        }

        var about = await AskAsync("-assemblyInfo").ConfigureAwait(false);

        return MajorOf(about.Output) is { } major
            ? new TestListing(units, OwnReports[major < ReportsByResult ? 0 : 1])
            : throw Unlisted($"'{named}' did not say which xUnit it runs on, so nothing says how it is asked for its report: {about.Said}");

        Task<ShardAnswer> AskAsync(params IReadOnlyList<string> asked)
            => tests.Ask(application with { Arguments = [.. before, .. asked] }, cancellationToken);

        static HarnessException Unlisted(string why) => new(HarnessExit.CommandFailed, $"{why}. No test was run.");
    }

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
    private static bool OnPlatform(SplitTests tests) => Says(tests, PlatformOptions);

    private static bool Says(SplitTests tests, IReadOnlyList<string> options) => OwnProgram.Takes(tests, argument => DotnetOptions.Is(argument, options));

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
            using var document = JsonDocument.Parse(about, JsonDepth.Document);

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
