using System.Globalization;
using System.Text.RegularExpressions;
using DssHarness.Core.Results;
using DssHarness.Core.Testing.Affected;
using DssHarness.Core.Text;

namespace DssHarness.Core.Testing.Shards;

/// <summary>
/// The tests of <c>dotnet test</c> on Microsoft.Testing.Platform in shards, each class a unit: listed by each test
/// application itself, given in a file, and read back from a TRX of each application.
/// </summary>
/// <remarks>
/// Measured with the .NET SDKs 10.0.115 and 11.0.100. <c>dotnet test --list-tests</c> says which applications it would run
/// and shows their tests by name alone, so each application is asked itself (<see cref="TestApplications"/>), and must list
/// as many as <c>dotnet test</c> shows of it: that also gives it what its project says to, where nothing else reads it. The
/// option stands last of <c>dotnet test</c>'s own arguments: SDK 11 takes a value after it. SDK 10 exits 8 over an application
/// that is given none of its tests, in a listing and in a run, and SDK 11 does not; the codes it is told to pass over are read
/// from <c>TESTINGPLATFORM_EXITCODE_IGNORE</c>, unless that is empty, in place of the option, not beside it. A shard that ran
/// nothing then passes, and is caught by what it reported. <c>dotnet test</c> writes what a file holds on each application's
/// command line, which Windows refuses past 32,767 characters, but hands on as it is a file named after <c>--</c>.
/// </remarks>
public sealed class TestingPlatformShards : ITestShardStrategy
{
    /// <summary>The line <c>dotnet test</c> says an application and how many tests it listed on.</summary>
    private static readonly Regex ApplicationLine = LinearRegex.Compile(@"^Discovered (?<count>\d+) tests? in assembly - (?<application>.+) \([^()|]*\|[^()|]*\)$");

    /// <summary>
    /// What <c>dotnet test</c> keeps for itself of its command line and takes a value after, in the SDKs measured: every
    /// other option that begins with <c>--</c> and is not one of its own switches is the applications'.
    /// </summary>
    private static readonly string[] OwnValues =
    [
        "--project", "--solution", "--test-modules", "--root-directory", DotnetOptions.ResultsDirectory, "--results-directory-layout",
        "--diagnostic-output-directory", DotnetTest.ParallelApplicationsOption, DotnetOptions.MinimumExpected, "--maximum-failed-tests", "--timeout",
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
    public IReadOnlyList<string> Frameworks => DotnetClasses.Frameworks;

    /// <inheritdoc/>
    /// <remarks>The class that runs it, by the name its listing gives a class (<see cref="DotnetClasses.Holding"/>).</remarks>
    public IEnumerable<TestUnit> Holding(TestListing listing, AffectedTest test) => DotnetClasses.Holding(listing, test);

    /// <inheritdoc/>
    public string Reports => "*.trx";

    /// <inheritdoc/>
    /// <remarks>
    /// Read of the .NET SDK 11.0.100's own code (<c>ArtifactPostProcessingManager</c>) and of Microsoft.Testing.Extensions.TrxReport
    /// 2.5.1's (<c>TrxArtifactPostProcessor</c>): where two or more applications left a report under the results directory,
    /// <c>dotnet test</c> ends by merging them into <c>merged/merged-&lt;id&gt;.trx</c> there, unless it is given
    /// <c>--no-artifact-post-processing</c>, and the applications' own stay. The 10.0.115 SDK has no such step.
    /// </remarks>
    public string? MergedReports => "merged";

    /// <inheritdoc/>
    public bool Matches(SplitTests tests)
    {
        ArgumentNullException.ThrowIfNull(tests);

        return DotnetTest.IsOnTheTestingPlatform(tests.Invocation, tests.Files, tests.Start);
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
    public async Task<TestListing> ListAsync(SplitTests tests, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(tests);

        var listing = DotnetOptions.Added(TestApplications.Listing(tests.Command.Arguments), "--list-tests");
        var answer = await tests.Ask(DotnetOptions.InEnglish(tests.Command with { Arguments = listing }), cancellationToken).ConfigureAwait(false);
        var applications = LineEnds.Lines(answer.Output)
            .Select(line => ApplicationLine.Match(line))
            .Where(line => line.Success)
            .Select(line => new TestApplication(
                line.Groups["application"].Value,
                Starting(tests.Command, line.Groups["application"].Value),
                int.Parse(line.Groups["count"].ValueSpan, CultureInfo.InvariantCulture)))
            .DistinctBy(application => application.Path, StringComparer.Ordinal)
            .OrderBy(application => application.Path, StringComparer.Ordinal)
            .ToList();

        if (answer.ExitCode is not (0 or TestApplications.NoTests))
        {
            throw Unlisted($"dotnet test --list-tests failed: {answer.Said}");
        }

        if (applications.Count == 0)
        {
            throw Unlisted("dotnet test --list-tests named no test application, so nothing says the leg's build is there");
        }

        return await TestApplications.ListAsync(tests, applications, Applications(tests), cancellationToken).ConfigureAwait(false);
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

        return [TestApplications.Given(tests, listing, units, run, [.. arguments, .. ends])];
    }

    /// <inheritdoc/>
    public IEnumerable<string> ListedAs(ReportedTest test) => DotnetOptions.ListedAs(test);

    /// <summary>How an application is started by itself: an assembly by the program that runs <c>dotnet test</c>, anything else as it is.</summary>
    private static TestCommand Starting(TestCommand command, string application)
        => application.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)
            ? command with { Arguments = [application] }
            : command with { Program = application, Arguments = [] };

    /// <summary>
    /// What of <c>dotnet test</c>'s arguments the applications are given: everything after <c>--</c>, and before it each
    /// option it does not keep for itself, with what follows up to the next - a response file there read as <c>dotnet</c>
    /// reads one, its lines in its place. An option neither owns is one an application then refuses by name, so none is
    /// passed over in silence.
    /// </summary>
    private static IReadOnlyList<string> Applications(SplitTests tests)
    {
        var arguments = tests.Command.Arguments;
        var ends = arguments.TakeWhile(argument => argument != DotnetOptions.Ends).Count();

        // dotnet reads a response file before its '--' as its own command line, by the one reader of one (DotnetTest.Given):
        // what the file holds stands in its place, a '--' among its lines ending dotnet's own there, and all after that
        // handed on - the command's own '--' among it; one after the command's '--' is each application's own to read.
        var read = DotnetTest.Given([.. arguments.Take(ends)], tests.Files, tests.Start);
        var kept = read.TakeWhile(word => word.Own).Count();
        IReadOnlyList<string> own = [.. read.Take(kept).Select(word => word.Text)];
        IReadOnlyList<string> after = kept == read.Count
            ? [.. arguments.Skip(ends + 1)]
            : [.. read.Skip(kept + 1).Select(word => word.Text), .. arguments.Skip(ends)];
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
