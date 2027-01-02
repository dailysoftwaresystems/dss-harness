using System.Globalization;
using System.Text.RegularExpressions;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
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
    public string? TakesWhole => null;

    /// <inheritdoc/>
    public string? NameIn(TestUnit unit, AffectedTest test) => DotnetClasses.NameIn(unit, test);

    /// <inheritdoc/>
    public IReadOnlyList<string> Frameworks => DotnetClasses.Frameworks;

    /// <inheritdoc/>
    /// <remarks>The class that runs it, by the name its listing gives a class (<see cref="DotnetClasses.Holding"/>).</remarks>
    public IEnumerable<TestUnit> Holding(TestListing listing, AffectedTest test) => DotnetClasses.Holding(listing, test);

    /// <inheritdoc/>
    public IEnumerable<TestUnit> OfProjects(TestListing listing, AffectedLack lack) => DotnetClasses.OfProjects(listing, lack);

    /// <inheritdoc/>
    /// <remarks>A class listed by a name its source gives it (<see cref="DotnetClasses.MayHold"/>).</remarks>
    public IEnumerable<UntoldUnit> MayHold(TestListing listing, UntoldAsk ask) => DotnetClasses.MayHold(listing, ask);

    /// <inheritdoc/>
    /// <remarks>
    /// <para>
    /// Read of Microsoft.Testing.Platform's own code, 2.5.1 (<c>TestApplicationResult.GetProcessExitCode</c>):
    /// it asks in order whether its run stopped at the most failed tests it was given (13), whether its adapter failed the
    /// session (10), whether a test failed (2), whether the session was aborted (3), whether it stopped at a deadline (15),
    /// whether fewer tests ran than its minimum (9), whether none ran (8) and whether a coverage threshold was missed (14), and
    /// asks nothing once it has one. So a session that ended 2 failed by a test, and may also have been aborted, stopped at a
    /// deadline, run fewer tests than its minimum or missed a coverage threshold; each of those is read where the platform
    /// reads what asks for it (<see cref="Beyond"/>). Read of the .NET SDKs 10.0.115 and 11.0.100's own code
    /// (<c>TestApplicationActionQueue</c>): <c>dotnet test</c> ends with what its applications ended with where they agree,
    /// with another's where one ended 0, and 1 where two ended otherwise, so it ends 2 only where each that did not end 0
    /// ended 2.
    /// </para>
    /// <para>
    /// What the extensions a build registers can do, read of their code: of every version here of
    /// <c>Microsoft.Testing.Platform.MSBuild</c> (2.3.3, 2.4.0, 2.5.1), <c>Microsoft.Testing.Extensions.Telemetry</c>
    /// (the same) and <c>Microsoft.Testing.Extensions.TrxReport</c> (2.5.1), none refers to the platform's means of aborting
    /// a session - its application's cancellation source's <c>Cancel</c>, its stop policies - or to a coverage threshold's
    /// message, and the process ends they call end it 1, or crash it: otherwise than 2 (<see cref="Harmless"/>). Each other
    /// extension, a coverage, a hang dump's, a crash dump's or a retry's among them, is not shown harmless.
    /// </para>
    /// </remarks>
    public string? Tells
        => $"its exit code {TestFailed}, which dotnet test ends with only where each test application that failed ended {TestFailed}, as one "
            + "does where a test failed, where each test it was dealt reported an outcome - a leg run as one process lists none it was "
            + "dealt - and nothing its applications read - their command line, their configuration file, their variables, their "
            + "project's own - asks for a least count of tests, coverage or a deadline, and their builds register no extension but "
            + $"{string.Join(", ", Harmless.Select(HookName))} - what one registers read only of the entry point its build generates, "
            + "where the platform's MSBuild package is there to generate it, never of its project's own - each as its build said it before "
            + "the tests started, which the record MSBuild wrote as they started must say the same of";

    /// <inheritdoc/>
    public bool FailsWith(int? code) => code == TestFailed;

    /// <inheritdoc/>
    /// <remarks>All it reads is read of the run as it ended (<see cref="Beyond"/>).</remarks>
    public Task<string?> BeyondAsync(RedRunEnded ended, CancellationToken cancellationToken) => Task.FromResult(Beyond(ended));

    /// <summary>
    /// Why a run that failed, as <paramref name="ended"/> says it ended, and whose reports name red tests, may have failed
    /// beyond them; <see langword="null"/> where dotnet test ended 2 and nothing its applications read or register may end a
    /// session 2 otherwise than a test failed (<see cref="Tells"/>).
    /// </summary>
    /// <param name="ended">How the run ended, and what it was started as.</param>
    private string? Beyond(RedRunEnded ended)
    {
        ArgumentNullException.ThrowIfNull(ended);

        if (ended.ExitCode != TestFailed)
        {
            return $"dotnet test ended {ended.Code}, "
                + $"and it ends {TestFailed} only where each test application that failed ended {TestFailed}, as one does where a test failed";
        }

        var why = new List<string>();
        var tests = ended.Tests;

        // The applications it started, as MSBuild said each as it was about to start it.
        IReadOnlyList<string> applications = ended.Started is { } started ? [.. started.Keys.Order(StringComparer.Ordinal)] : [];

        if (applications.Count == 0)
        {
            why.Add("MSBuild said nothing of the test applications it was about to start, so what they read and register is not read");
        }

        if (tests.ApplicationsStart is null)
        {
            why.Add("where its test applications start is not known, so what they read of a file is not read");
        }

        // What its command line, a response file, a configuration file and a variable ask, and the variables its applications
        // start with, as the platform reads each (DotnetTest.Reading); and what each application's project gives it, as
        // MSBuild said as it was about to start it (MSBuildWitness.Applications).
        IReadOnlyList<(string Option, string Said)> asked = [];
        List<(string Name, string Said)> variables = [];

        try
        {
            var (arguments, set) = DotnetTest.Reading(ended.Command.Arguments, tests.Files, tests.Start, tests.ApplicationsStart, tests.Tree, applications, ended.Variables, HarnessExit.CommandFailed);

            asked = [.. arguments.Where(argument => DotnetTest.OptionName(argument.Text) is not null).Select(argument => (DotnetTest.OptionName(argument.Text)!, argument.Said))];
            variables = [.. set.Where(variable => variable.Value is { Length: > 0 }).Select(variable => (variable.Name, variable.Said))];
        }
        catch (HarnessException caught) when (KnownCauses.Answerable(caught))
        {
            why.Add("a configuration file of its test applications could not be read, so what it asks is not read");
        }

        foreach (var application in applications)
        {
            if (ended.Started![application] is not { } built)
            {
                why.Add($"MSBuild did not say, as it was about to start '{application}', what it registers and is given by its project");
                continue;
            }

            if (built.Differs is { } differs)
            {
                why.Add($"what MSBuild said, as it was about to start '{application}', of what it registers and is given by its project {differs}");
                continue;
            }

            if (built.Extensions is not { } extensions)
            {
                why.Add($"the entry point of '{application}' is its project's own, which registers what its code says");
            }
            else if (extensions.Where(extension => !Harmless.Contains(extension, StringComparer.Ordinal)).ToList() is { Count: > 0 } others)
            {
                why.Add($"'{application}' registers {string.Join(", ", others)}, which nothing here shows cannot end its session beside its tests");
            }

            if (built.Options is not { } options)
            {
                why.Add($"what the project of '{application}' gives it on its command line cannot be told option by option, or names a file that is not read");
            }
            else
            {
                asked = [.. asked, .. options.Select(option => (DotnetTest.OptionName(option)!, $"'{option}', which the project of '{application}' gives it"))];
            }

            foreach (var variable in built.Variables)
            {
                variables.Add((variable, $"{variable}, which the project of '{application}' gives it"));

                if (TestingPlatformConfiguration.OptionOf(variable, null) is { On: true } entry)
                {
                    asked = [.. asked, (entry.Name, $"{variable}, which the project of '{application}' gives it")];
                }
            }
        }

        // Each that asks for what the platform asks of a session only where no test failed in it.
        why.AddRange(asked.Where(one => one.Option.Equals(MinimumExpected, StringComparison.OrdinalIgnoreCase)).Select(one => $"a least count of tests is asked by {one.Said}").Take(1));
        why.AddRange(asked.Where(one => IsCoverage(one.Option)).Select(one => $"coverage is asked by {one.Said}").Take(1));
        why.AddRange(
            asked.Where(one => one.Option.Equals(Deadline, StringComparison.OrdinalIgnoreCase)).Select(one => $"a deadline is given by {one.Said}")
                .Concat(variables.Where(variable => EnvironmentVariables.ConfiguredNames.Equals(variable.Name, DeadlineVariable)).Select(variable => $"a deadline is given by {variable.Said}"))
                .Take(1));

        if (ended.Reported is not true)
        {
            why.Add(ended.Reported is null
                ? "which tests it was dealt is not listed, so whether each reported an outcome is not read"
                : "it did not report each test it was dealt, as a session aborted does not");
        }

        return why.Count == 0
            ? null
            : $"Microsoft.Testing.Platform ends {TestFailed} where a test failed, whatever else its session came to, and {ReportText.Apart(why)}";
    }

    /// <summary>What Microsoft.Testing.Platform ends with where a test failed, and <c>dotnet test</c> where each of its applications that failed ended so.</summary>
    private const int TestFailed = 2;

    /// <summary>The option that asks a session of the platform for a least count of tests, without its dashes.</summary>
    private static readonly string MinimumExpected = DotnetOptions.MinimumExpected.TrimStart('-');

    /// <summary>The option that gives a session of the platform a deadline, without its dashes (2.5.1's own).</summary>
    private const string Deadline = "timeout";

    /// <summary>The variable that gives a session of the platform a deadline (2.5.1's <c>AbortAtDeadlineExtension</c>, read).</summary>
    private const string DeadlineVariable = "TESTINGPLATFORM_DEADLINE";

    /// <summary>
    /// The option of the platform's coverage extension that asks for coverage, without its dashes, and the beginning of each
    /// of its other options: the names 2.5.1's own code knows them by (<c>coverage</c>, <c>coverage-output</c>,
    /// <c>coverage-output-format</c>, <c>coverage-settings</c>).
    /// </summary>
    private const string Coverage = "coverage";

    /// <summary>
    /// The extensions a build may register that are shown to end no session beside its tests, each by the type its build
    /// registers: what no other can be taken for (<see cref="Tells"/>, read of their code).
    /// </summary>
    private static readonly string[] Harmless =
    [
        MSBuildHook,
        "Microsoft.Testing.Extensions.Telemetry.TestingPlatformBuilderHook",
        "Microsoft.Testing.Extensions.TrxReport.TestingPlatformBuilderHook",
    ];

    /// <summary>
    /// The extension the platform's own MSBuild package registers in every build that holds it - the package whose targets
    /// generate the entry point and what it registers - by its type: a build none of whose hooks is it generates neither,
    /// and its application's entry point is its project's own (<see cref="Build.MSBuildWitness.Applications"/>).
    /// </summary>
    internal const string MSBuildHook = "Microsoft.Testing.Platform.MSBuild.TestingPlatformBuilderHook";

    /// <summary>Whether <paramref name="option"/>, a name without its dashes, is one of the coverage extension's (<see cref="Coverage"/>).</summary>
    private static bool IsCoverage(string option)
        => option.Equals(Coverage, StringComparison.OrdinalIgnoreCase) || option.StartsWith(Coverage + "-", StringComparison.OrdinalIgnoreCase);

    /// <summary>The package an extension's type is of, as help names it.</summary>
    private static string HookName(string type) => type[..type.LastIndexOf('.')];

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

        return TestApplications.Given(tests, listing, units, next, Before, DotnetTest.ApplicationsRead(tests.Command.Arguments, tests.Files, tests.Start, tests.ApplicationsStart));

        IReadOnlyList<string> Before(ShardRun run)
        {
            var arguments = run.Command.Arguments;

            // Where neither dotnet test's own arguments nor what the applications read give one - a property's, what follows
            // --, a response file's, in any spelling they read it by - as the one owner of where they write reads it.
            if (DotnetTest.ResultsDirectoryGiven(arguments, tests.Files, tests.Start, tests.ApplicationsStart) is null)
            {
                arguments = DotnetTest.Added(arguments, tests.Files, tests.Start, DotnetOptions.ResultsDirectory, run.Results);
            }

            // What the applications are given follows where dotnet's own arguments end: at a '--' of the command's, or of a
            // response file it names, as dotnet reads them (DotnetTest.Given).
            IReadOnlyList<string> ends = DotnetTest.Given(arguments, tests.Files, tests.Start, applicationsStart: null).All(word => word.Own) ? [DotnetOptions.Ends] : [];

            return [.. arguments, .. ends];
        }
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
