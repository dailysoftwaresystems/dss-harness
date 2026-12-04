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

    /// <inheritdoc/>
    public string Runner => "dotnet test on Microsoft.Testing.Platform";

    /// <inheritdoc/>
    public IReadOnlyList<string> Frameworks => DotnetClasses.Frameworks;

    /// <inheritdoc/>
    public bool RunsPrograms => false;

    /// <inheritdoc/>
    public NamedChoice Named(SplitTests tests, TestListing listing, string name) => NamedChoice.Unread("a .NET runner reads a name as a filter expression - a test's name that holds it, its case folded - which is not read here");

    /// <inheritdoc/>
    /// <remarks>The class that runs it, by the name its listing gives a class (<see cref="DotnetClasses.Holding"/>).</remarks>
    public IEnumerable<TestUnit> Holding(TestListing listing, AffectedTest test) => DotnetClasses.Holding(listing, test);

    /// <inheritdoc/>
    /// <remarks>
    /// Read of Microsoft.Testing.Platform 2.5.1's own code (<c>TestApplicationResult.GetProcessExitCodeWithoutIgnore</c>):
    /// it asks in order whether its run stopped at the most failed tests it was given (13), whether its adapter failed the
    /// session (10), whether a test failed (2), whether the session was aborted (3), whether it stopped at a deadline (15),
    /// whether fewer tests ran than its minimum (9), whether none ran (8) and whether a coverage threshold was missed (14), and
    /// asks nothing once it has one. Its report's run information says that code alone.
    /// </remarks>
    public string? Untold => "Microsoft.Testing.Platform ends 2 where a test failed, and asks whether its session was aborted, stopped at a deadline, ran fewer tests than its minimum or missed a coverage threshold only of a run no test failed in, so a run that failed by its red tests alone ends as one that failed beside them too";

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
    /// <remarks>dotnet, whose test command runs the testing platform.</remarks>
    public bool Reads(string program) => Build.BuildAdapters.Is(program, Build.DotnetAdapter.ProgramName);

    /// <inheritdoc/>
    public string? Problem(SplitTests tests)
    {
        ArgumentNullException.ThrowIfNull(tests);

        return DotnetOptions.Parts(tests.Command.Arguments).Own.Contains(DotnetTest.NoBuild, StringComparer.Ordinal)
            ? TestApplications.Problem(tests, Own(tests), Handed(tests), DotnetTest.ResultsDirectoryGiven(tests.Command.Arguments, tests.Files, tests.Start, tests.ApplicationsStart))
            : DotnetOptions.Builds;
    }

    /// <inheritdoc/>
    /// <remarks>Where its applications write their reports is none of a listing's (<see cref="TestApplications.ListingProblem"/>).</remarks>
    public string? ListingProblem(SplitTests tests)
    {
        ArgumentNullException.ThrowIfNull(tests);

        return DotnetOptions.Parts(tests.Command.Arguments).Own.Contains(DotnetTest.NoBuild, StringComparer.Ordinal)
            ? TestApplications.ListingProblem(Own(tests), Handed(tests))
            : DotnetOptions.Builds;
    }

    /// <inheritdoc/>
    public async Task<TestListing> ListAsync(SplitTests tests, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(tests);

        var listing = DotnetTest.Added(TestApplications.Listing(tests.Command.Arguments, tests.Files, tests.Start, tests.ApplicationsStart, own: true), tests.Files, tests.Start, DotnetTest.ListTests);
        var answer = await tests.Ask(DotnetOptions.InEnglish(tests.Command with { Arguments = listing }), cancellationToken).ConfigureAwait(false);
        var applications = LineEnds.Lines(answer.Output)
            .Select(line => ApplicationLine.Match(line))
            .Where(line => line.Success)
            .Select(line => new TestApplication(
                line.Groups["application"].Value,
                Starting(tests, line.Groups["application"].Value),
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
        var handed = DotnetTest.ApplicationsRead(arguments, tests.Files, tests.Start, tests.ApplicationsStart);

        // Where neither dotnet test's own arguments nor what the applications read give one - a property's, what follows
        // --, a response file's, in any spelling they read it by - as the one owner of where they write reads it.
        if (DotnetTest.ResultsDirectoryGiven(arguments, tests.Files, tests.Start, tests.ApplicationsStart) is null)
        {
            arguments = DotnetTest.Added(arguments, tests.Files, tests.Start, DotnetOptions.ResultsDirectory, run.Results);
        }

        // What the applications are given follows where dotnet's own arguments end: at a '--' of the command's, or of a
        // response file it names, as dotnet reads them (DotnetTest.Given).
        IReadOnlyList<string> ends = DotnetTest.Given(arguments, tests.Files, tests.Start, applicationsStart: null).All(word => word.Own) ? [DotnetOptions.Ends] : [];

        return [TestApplications.Given(tests, listing, units, run, [.. arguments, .. ends], handed)];
    }

    /// <inheritdoc/>
    public IEnumerable<string> ListedAs(ReportedTest test) => DotnetOptions.ListedAs(test);

    /// <summary>
    /// How an application is started by itself: an assembly by the program that runs <c>dotnet test</c>, anything else as it
    /// is; where <c>dotnet test</c> starts it - where its own project says (<see cref="SplitTests.StartOf"/>) - or else where
    /// the leg's tests start.
    /// </summary>
    private static TestCommand Starting(SplitTests tests, string application)
    {
        var command = tests.Command with { WorkingDirectory = tests.StartOf(application) ?? tests.Start };

        return application.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)
            ? command with { Arguments = [application] }
            : command with { Program = application, Arguments = [] };
    }

    /// <summary>What of <c>dotnet test</c>'s arguments the applications are given, as it hands them on (<see cref="DotnetTest.HandedOn"/>).</summary>
    private static IReadOnlyList<string> Applications(SplitTests tests) => DotnetTest.HandedOn(tests.Command.Arguments, tests.Files, tests.Start);

    /// <summary>
    /// What <c>dotnet test</c> keeps of its arguments, as it reads them (<see cref="DotnetTest.Given"/>): its own options by
    /// their own spelling - those it hands each application itself among them.
    /// </summary>
    private static IReadOnlyList<string> Own(SplitTests tests)
        => [.. DotnetTest.Given(tests.Command.Arguments, tests.Files, tests.Start, applicationsStart: null).Where(word => word.Own).Select(word => word.Text)];

    /// <summary>What the applications read of the leg's command, each option as the platform reads one (<see cref="DotnetTest.ApplicationsRead"/>).</summary>
    private static IReadOnlyList<string> Handed(SplitTests tests) => DotnetTest.ApplicationsRead(tests.Command.Arguments, tests.Files, tests.Start, tests.ApplicationsStart);

    private static HarnessException Unlisted(string why) => new(HarnessExit.CommandFailed, $"{why}. No test was run.");
}
