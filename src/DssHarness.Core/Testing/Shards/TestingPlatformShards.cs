using System.Globalization;
using System.Text.RegularExpressions;
using DssHarness.Core.Build;
using DssHarness.Core.Projects;
using DssHarness.Core.Results;
using DssHarness.Core.Text;

namespace DssHarness.Core.Testing.Shards;

/// <summary>
/// The tests of <c>dotnet test</c> on Microsoft.Testing.Platform in shards, each class a unit: listed by each test
/// application itself, given by their ids in a file, and read back from a TRX of each application.
/// </summary>
/// <remarks>
/// Measured with the .NET SDKs 10.0.115 and 11.0.100. <c>dotnet test --list-tests</c> says which applications it would run
/// and shows their tests by name alone, so each application is asked itself (<see cref="TestApplications"/>). The option
/// stands last of <c>dotnet test</c>'s own arguments: SDK 11 takes a value after it. SDK 10 exits 8 over an application that
/// is given none of its tests, in a listing and in a run, and SDK 11 does not; the codes it is told to pass over are read
/// from <c>TESTINGPLATFORM_EXITCODE_IGNORE</c>, unless that is empty, in place of the option, not beside it. A shard that ran nothing then passes,
/// and is caught by what it reported. <c>dotnet test</c> writes what a file holds on each application's command line, which
/// Windows refuses past 32,767 characters, but hands on as it is a file named after <c>--</c>.
/// </remarks>
public sealed class TestingPlatformShards : ITestShardStrategy
{
    private const string Ignored = "TESTINGPLATFORM_EXITCODE_IGNORE";

    /// <summary>The line <c>dotnet test</c> says an application and how many tests it listed on.</summary>
    private static readonly Regex ApplicationLine = LinearRegex.Compile(@"^Discovered \d+ tests? in assembly - (?<application>.+) \([^()|]*\|[^()|]*\)$");

    /// <summary>
    /// What <c>dotnet test</c> keeps for itself of its command line and takes a value after, in the SDKs measured: every
    /// other option that begins with <c>--</c> and is not one of its own switches is the applications'.
    /// </summary>
    private static readonly string[] OwnValues =
    [
        "--project", "--solution", "--test-modules", "--root-directory", DotnetOptions.ResultsDirectory, "--results-directory-layout",
        "--diagnostic-output-directory", "--max-parallel-test-modules", DotnetOptions.MinimumExpected, "--maximum-failed-tests", "--timeout",
        "--environment", "-e", "--configuration", "-c", "--framework", "-f", "--runtime", "-r", "--arch", "-a", "--os", "--verbosity",
        "-verbosity", "-v", "--artifacts-path", "--output", "--device", "--property",
    ];

    /// <summary>The switches it keeps for itself, which take nothing after them.</summary>
    private static readonly string[] OwnSwitches =
    [
        "--no-restore", DotnetTest.NoBuild, "--no-banner", "--no-logo", "--no-dependencies", "--ucr", "--use-current-runtime", "--no-ansi",
        "--no-progress", "--no-artifact-post-processing", "--no-launch-profile", "--no-launch-profile-arguments", "--list-devices",
    ];

    /// <inheritdoc/>
    public string Runner => "dotnet test on Microsoft.Testing.Platform";

    /// <inheritdoc/>
    public string Reports => "*.trx";

    /// <inheritdoc/>
    public bool Matches(SplitTests tests)
    {
        ArgumentNullException.ThrowIfNull(tests);

        return tests.Invocation.RunsTestsOf(DotnetAdapter.ProgramName) && DotnetTestPlatform.IsTestingPlatformFrom(tests.Files, tests.Start);
    }

    /// <inheritdoc/>
    public string? Problem(SplitTests tests)
    {
        ArgumentNullException.ThrowIfNull(tests);

        return DotnetOptions.Parts(tests.Command.Arguments).Own.Contains(DotnetTest.NoBuild, StringComparer.Ordinal)
            ? TestApplications.Problem(tests, tests.Command.Arguments)
            : DotnetOptions.Builds;
    }

    /// <inheritdoc/>
    public async Task<TestListing?> ListAsync(SplitTests tests, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(tests);

        var answer = await tests
            .Ask(DotnetOptions.InEnglish(tests.Command with { Arguments = DotnetOptions.Added(tests.Command.Arguments, "--list-tests") }), cancellationToken)
            .ConfigureAwait(false);
        var applications = LineEnds.Lines(answer.Output)
            .Select(line => ApplicationLine.Match(line))
            .Where(line => line.Success)
            .Select(line => line.Groups["application"].Value)
            .Distinct(StringComparer.Ordinal)
            .ToList();

        if (answer.ExitCode is not (0 or TestApplications.NoTests))
        {
            throw Unlisted($"dotnet test --list-tests failed: {answer.Said}");
        }

        if (applications.Count == 0)
        {
            throw Unlisted("dotnet test --list-tests named no test application, so nothing says the leg's build is there");
        }

        DotnetOptions.RefuseOneReportOf(TestApplications.ReportName(tests.Command.Arguments), applications.Count);

        var given = Applications(tests.Command.Arguments);
        var listed = new List<ApplicationTest>();
        var said = new List<string>();

        foreach (var path in applications)
        {
            var application = Starting(tests.Command, path);

            listed.AddRange(await TestApplications.ListAsync(tests, application, path, given, cancellationToken).ConfigureAwait(false));

            if (!TestApplications.Reporting(tests.Command.Arguments))
            {
                said.Add((await tests.Ask(application with { Arguments = [.. application.Arguments, "--help"] }, cancellationToken).ConfigureAwait(false)).Output);
            }
        }

        return new TestListing(TestApplications.UnitsOf(listed), TestApplications.ReportOf(tests.Command.Arguments, said));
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
        var arguments = run.Command.Arguments;

        if (DotnetOptions.Values(arguments, DotnetOptions.ResultsDirectory).Count == 0)
        {
            arguments = DotnetOptions.Added(arguments, DotnetOptions.ResultsDirectory, run.Results);
        }

        IReadOnlyList<string> ends = arguments.Contains(DotnetOptions.Ends, StringComparer.Ordinal) ? [] : [DotnetOptions.Ends];
        IReadOnlyList<string> report = listing.About is { } about ? [about] : [];

        return
        [
            run with
            {
                Command = run.Command with
                {
                    Arguments = [.. arguments, .. ends, TestApplications.Given(tests.Files, run, units), .. report],
                    Environment = new Dictionary<string, string>(run.Command.Environment) { [Ignored] = Ignoring(tests) },
                },
            },
        ];
    }

    /// <inheritdoc/>
    public ShardRun Split(SplitTests tests, int shard, int shards, ShardRun run)
        => throw new NotSupportedException("The platform's applications list their tests, and are given the ones each shard was dealt.");

    /// <inheritdoc/>
    public IEnumerable<string> ListedAs(ReportedTest test) => DotnetOptions.ListedAs(test);

    /// <summary>How an application is started by itself: an assembly by the program that runs <c>dotnet test</c>, anything else as it is.</summary>
    private static TestCommand Starting(TestCommand command, string application)
        => DotnetOptions.InEnglish(application.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)
            ? command with { Arguments = [application] }
            : command with { Program = application, Arguments = [] });

    /// <summary>
    /// The codes the applications pass over: those of the variable where it is set and not empty, else of the command's
    /// options, and the one an application given none of its tests exits with.
    /// </summary>
    private static string Ignoring(SplitTests tests)
    {
        IEnumerable<string> given = tests.Variable(Ignored) is { Length: > 0 } variable ? [variable] : DotnetOptions.Values(tests.Command.Arguments, "--ignore-exit-code");

        return string.Join(
            ';',
            given
                .SelectMany(codes => codes.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                .Append(TestApplications.NoTests.ToString(CultureInfo.InvariantCulture))
                .Distinct(StringComparer.Ordinal));
    }

    /// <summary>
    /// What of <c>dotnet test</c>'s arguments the applications are given: everything after <c>--</c>, and before it each
    /// option it does not keep for itself, with what follows up to the next. An option neither owns is one an application
    /// then refuses by name, so none is passed over in silence.
    /// </summary>
    private static IReadOnlyList<string> Applications(IReadOnlyList<string> arguments)
    {
        var (own, after) = DotnetOptions.Parts(arguments);
        var given = new List<string>();
        var theirs = false;

        // The first is 'test' itself, with any option of dotnet's before it.
        for (var at = own.TakeWhile(argument => argument.StartsWith('-')).Count() + 1; at < own.Count; at++)
        {
            if (OwnValues.Contains(own[at], StringComparer.Ordinal))
            {
                (theirs, at) = (false, at + 1);
            }
            else if (own[at].StartsWith('-') || own[at].StartsWith("/p:", StringComparison.OrdinalIgnoreCase))
            {
                theirs = own[at].StartsWith("--", StringComparison.Ordinal) && !DotnetOptions.Is(own[at], [.. OwnValues, .. OwnSwitches]);
            }

            if (theirs)
            {
                given.Add(own[at]);
            }
        }

        return [.. given, .. after];
    }

    private static HarnessException Unlisted(string why) => new(HarnessExit.CommandFailed, $"{why}. No test was run.");
}
