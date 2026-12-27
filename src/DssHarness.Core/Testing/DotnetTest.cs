using System.Globalization;
using System.Text;
using System.Text.Json;
using DssHarness.Core.Build;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Projects;
using DssHarness.Core.Results;
using DssHarness.Core.Testing.Shards;
using DssHarness.Core.Text;

namespace DssHarness.Core.Testing;

/// <summary>
/// How <c>dotnet test</c> runs on the build its leg made. Given nothing that names that build, it builds again - in its
/// default configuration, beside the leg's - and tests that, so a release leg's tests ran a debug build. Its args name it:
/// the file the leg builds (<see cref="LegPathNames.BuildProject"/>), everything that chooses the leg's build
/// (<see cref="LegPathNames.BuildArgs"/>), and that nothing more is built. Whether it then ran that build, and all of it,
/// is never worked out from its args: MSBuild says it (<see cref="MSBuildWitness"/>). What a <c>dotnet test</c> that names
/// none of them tests is not worked out either: which project or solution it takes, and what it builds of it, differ by
/// SDK, by test platform and by option. And how it is started on Microsoft.Testing.Platform where xUnit v3 writes its
/// own report: its test applications each with a folder of its own, or one at a time (<see cref="KeepingEachReport"/>).
/// </summary>
internal static class DotnetTest
{
    /// <summary>The option that has <c>dotnet test</c> build nothing.</summary>
    public const string NoBuild = "--no-build";

    /// <summary>The option that says how many test applications <c>dotnet test</c> on Microsoft.Testing.Platform runs at once.</summary>
    public const string ParallelApplicationsOption = "--max-parallel-test-modules";

    /// <summary>The option that says how <c>dotnet test</c> on Microsoft.Testing.Platform lays out its results directory, from the .NET SDK <see cref="LaysOutFrom"/> on.</summary>
    public const string LayoutOption = "--results-directory-layout";

    /// <summary>
    /// The value of <see cref="LayoutOption"/> that gives each test application a folder of its own there:
    /// <c>&lt;project&gt;/&lt;framework&gt;_&lt;architecture&gt;</c>, a digest after the project's name where two have one name
    /// (measured with 11.0.101).
    /// </summary>
    public const string OwnFolders = "per-module";

    /// <summary>The first major version of the .NET SDK whose <c>dotnet test</c> takes <see cref="LayoutOption"/>: 10.0.116's hands it to the applications, which end 5 (measured).</summary>
    public const int LaysOutFrom = 11;

    /// <summary>
    /// What the name of every option of a report of Microsoft.Testing.Platform begins with, without its dashes: xUnit v3's own
    /// and the TRX extension's, each format's, and those that name their files (<see cref="OneFileReports"/>).
    /// </summary>
    public const string ReportOptionsName = "report-";

    /// <summary>
    /// What the name of an option of a report that names the one file it is written to ends with, after a dash - the
    /// format's name before it, where the option has one (<see cref="OneFileReports"/>).
    /// </summary>
    public const string ReportFileEnd = "filename";

    /// <summary>
    /// What every option of xUnit v3's own reports begins with: <c>--report-xunit-trx</c>, each other format's, and those
    /// that name their files.
    /// </summary>
    public const string XunitReports = "--" + XunitReportsName;

    /// <summary>
    /// What the name of every option of xUnit v3's own reports begins with, without its dashes: as the platform reads an
    /// option, by one dash or two and in any case (<see cref="OptionBegins"/>), and as a configuration file and a variable
    /// name one.
    /// </summary>
    public const string XunitReportsName = ReportOptionsName + "xunit-";

    /// <summary>
    /// What has test applications that each write a report to the one file a name gives it write one of their own: said
    /// after every refusal and note of it, as a clause (<see cref="Sentence"/>).
    /// </summary>
    public const string OwnReportFiles = "leave the file's name out, and each writes one of its own";

    /// <summary>
    /// Why xUnit v3's own report is lost where test applications that write it run side by side: said by every refusal and
    /// note of it, in the targets file's words as in the harness's own (<see cref="KeepingEachReport"/>).
    /// </summary>
    public const string ReportsLost =
        "which xUnit v3 names by the microsecond each application started in, in the one results directory they share: two "
        + "started together write one file, and the report of one of them is lost";

    /// <summary>What has each of the test applications that write xUnit v3's own report keep it: said after every refusal and note of it.</summary>
    public const string EachKept =
        $"ask for it in the leg's args, or give dotnet test {ParallelApplicationsOption} 1, and each report is kept";

    /// <summary>The option that has <c>dotnet test</c> list the tests in place of running them.</summary>
    public const string ListTests = "--list-tests";

    /// <summary>
    /// The options of <c>dotnet test</c> that give MSBuild properties: each value one or more, <c>Name=Value</c>, a <c>;</c>
    /// between two - every spelling the .NET SDK gives its property option (its <c>CommonOptions.PropertyOption</c>).
    /// </summary>
    private static readonly string[] PropertyOptions = ["--property", "-property", "/property", "/p", "-p", "--p"];

    /// <summary>The options of <c>dotnet test</c> that give each test application a variable: <c>NAME=VALUE</c>.</summary>
    private static readonly string[] VariableOptions = ["-e", "--environment"];

    /// <summary>What ends a word of a property's value a command line gives: white space, and a quote around it.</summary>
    private static readonly char[] ValueBreaks = [' ', '\t', '\r', '\n', '"'];

    /// <summary>
    /// The option that names the solution tested on Microsoft.Testing.Platform, which the .NET SDK 10.0.115 takes none
    /// without; 11.0.100 takes one either way.
    /// </summary>
    public const string SolutionOption = "--solution";

    /// <summary>The option that names the project tested on Microsoft.Testing.Platform.</summary>
    public const string ProjectOption = "--project";

    /// <summary>The option that names assemblies to test on Microsoft.Testing.Platform, whatever project made them.</summary>
    private const string ModulesOption = "--test-modules";

    /// <summary>The kinds of file a build makes that <c>dotnet test</c> tests as it is.</summary>
    private static readonly string[] Assemblies = [".dll", ".exe"];

    /// <summary>What says that nothing holds an invocation to the leg's build, and how its args do.</summary>
    public static string NotHeld { get; } =
        "nothing holds its dotnet test to the build this leg made: its args do not name "
        + $"'{{{LegPathNames.BuildArgs}}}', so what it tests may be built again, or be what another build left; to test the "
        + "leg's own build - every test of the file it builds, fewer by a filter - its args after 'test' name "
        + $"'{string.Join("', '", OnTheLegsBuild("", testingPlatform: false, PlatformNames.Linux))}' - on Microsoft.Testing.Platform, "
        + $"'{SolutionOption}' or '{ProjectOption}' ahead of them and '{MSBuildWitness.NoLaunchProfile}' after ('dssharness help config')";

    /// <summary>
    /// The args after <c>test</c> that have <c>dotnet test</c> run on the build the leg made, whole, and build nothing: on
    /// Microsoft.Testing.Platform the file named by the option of what MSBuild on the legs' system takes it for
    /// (<see cref="SolutionFile.IsSolutionOn"/>).
    /// </summary>
    /// <param name="project">The file the leg builds.</param>
    /// <param name="testingPlatform">Whether it runs on Microsoft.Testing.Platform rather than on VSTest.</param>
    /// <param name="os">The operating system the legs run on, as a leg names it.</param>
    public static IReadOnlyList<string> OnTheLegsBuild(string project, bool testingPlatform, string os)
    {
        ArgumentNullException.ThrowIfNull(project);

        IReadOnlyList<string> named = !testingPlatform ? []
            : SolutionFile.IsSolutionOn(project, os) ? [SolutionOption]
            : [ProjectOption];

        return [.. named, $"{{{LegPathNames.BuildProject}}}", NoBuild, $"{{{LegPathNames.BuildArgs}}}", .. testingPlatform ? [MSBuildWitness.NoLaunchProfile] : Array.Empty<string>()];
    }

    /// <summary>
    /// Whether <paramref name="invocation"/> runs <c>dotnet test</c> on Microsoft.Testing.Platform, started in
    /// <paramref name="start"/>: as the nearest <c>global.json</c> at or above it says (<see cref="DotnetTestPlatform"/>).
    /// </summary>
    /// <param name="invocation">The invocation, merged for one operating system.</param>
    /// <param name="fileSystem">What <c>global.json</c> is read through.</param>
    /// <param name="start">Where its command starts.</param>
    public static bool IsOnTheTestingPlatform(ResolvedTestInvocation invocation, IFileSystem fileSystem, string start)
    {
        ArgumentNullException.ThrowIfNull(invocation);

        return invocation.RunsTestsOf(DotnetAdapter.ProgramName) && DotnetTestPlatform.IsTestingPlatformFrom(fileSystem, start);
    }

    /// <summary>
    /// <paramref name="command"/>, a command of <paramref name="invocation"/>, as it is started: where it runs <c>dotnet
    /// test</c> on Microsoft.Testing.Platform, with each of its test applications' reports kept wherever xUnit v3 writes its
    /// own, asked wherever it is (<see cref="Asked"/>, <see cref="KeepingEachReport"/>); as it is otherwise.
    /// </summary>
    /// <param name="command">The command.</param>
    /// <param name="invocation">The invocation it is of, merged for one operating system.</param>
    /// <param name="fileSystem">What <c>global.json</c>, a response file and a configuration file are read through.</param>
    /// <param name="start">Where the command starts.</param>
    /// <param name="applicationsStart">
    /// Where <c>dotnet test</c> starts its test applications, whole (<see cref="MSBuildWitness.ApplicationsStart"/>): what
    /// they are handed is read from there; <see langword="null"/> where that is not known, and nothing they would read of a
    /// file is read.
    /// </param>
    /// <param name="tree">The tree of the leg whose tests these are, whole.</param>
    /// <param name="applications">The test applications the command runs, whole, where they are known: none before the build.</param>
    /// <param name="variables">
    /// The variables a command's applications start with, all of them: the leg's host's and the command's own, over what the
    /// process that starts them inherits (<see cref="Processes.IProcessRunner.Sees"/>).
    /// </param>
    /// <param name="refusedWith">What another number of applications at once is refused with.</param>
    /// <param name="beside">
    /// How many of them may run beside each other, each with a folder of its own (<see cref="LaysOutAsync"/>);
    /// <see langword="null"/> where they run one at a time.
    /// </param>
    /// <exception cref="HarnessException">
    /// The command gives <see cref="ParallelApplicationsOption"/> another value, or none; or a configuration file could not be read.
    /// </exception>
    public static TestCommand Started(
        TestCommand command,
        ResolvedTestInvocation invocation,
        IFileSystem fileSystem,
        string start,
        string? applicationsStart,
        string tree,
        IReadOnlyList<string> applications,
        Func<TestCommand, IReadOnlyDictionary<string, string?>> variables,
        int refusedWith,
        int? beside = null)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(variables);

        return IsOnTheTestingPlatform(invocation, fileSystem, start)
            ? command with
            {
                Arguments = KeepingEachReport(
                    command.Arguments,
                    Asked(command.Arguments, fileSystem, start, applicationsStart, tree, applications, variables(command), refusedWith),
                    fileSystem,
                    start,
                    refusedWith,
                    beside is not null && OwnDirectory(command.Arguments, fileSystem, start, applicationsStart) ? beside : null),
            }
            : command;
    }

    /// <summary>
    /// Whether <paramref name="command"/> is one whose test applications' reports are kept by a folder of their own where its
    /// SDK gives one (<see cref="KeepingEachReport"/>): a <c>dotnet test</c> on Microsoft.Testing.Platform, of no one
    /// application alone, that is given no number of them at once, and that writes xUnit v3's own report, or is run
    /// <paramref name="inShards"/>, whose every process writes one.
    /// </summary>
    public static bool KeepsReports(
        TestCommand command,
        ResolvedTestInvocation invocation,
        IFileSystem fileSystem,
        string start,
        string? applicationsStart,
        string tree,
        IReadOnlyList<string> applications,
        Func<TestCommand, IReadOnlyDictionary<string, string?>> variables,
        bool inShards)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(applications);
        ArgumentNullException.ThrowIfNull(variables);

        if (applications.Count == 1 || !IsOnTheTestingPlatform(invocation, fileSystem, start))
        {
            return false;
        }

        var asked = Asked(command.Arguments, fileSystem, start, applicationsStart, tree, applications, variables(command), HarnessExit.CommandFailed);

        return !asked.Any(word => word.Own && (DotnetOptions.Is(word.Text, ParallelApplicationsOption) || DotnetOptions.Is(word.Text, LayoutOption)))
            && OwnDirectory(command.Arguments, fileSystem, start, applicationsStart)
            && (inShards || asked.Any(word => OptionBegins(word.Text, XunitReportsName)));
    }

    /// <summary>
    /// Whether the <c>dotnet test</c> <paramref name="command"/> starts lays out its results directory by its test
    /// applications (<see cref="LayoutOption"/>): as the version its <c>dotnet</c> names, asked where the command starts,
    /// says - never by trying the option. <see langword="false"/> where it names none, and they run one at a time.
    /// </summary>
    /// <param name="command">The command.</param>
    /// <param name="ask">Runs a command as the leg's tests run, and answers what it said.</param>
    /// <param name="cancellationToken">Cancels the question.</param>
    public static async Task<bool> LaysOutAsync(TestCommand command, Func<TestCommand, CancellationToken, Task<ShardAnswer>> ask, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(ask);

        var answer = await ask(command with { Arguments = ["--version"] }, cancellationToken).ConfigureAwait(false);

        return answer.ExitCode == 0
            && LineEnds.Lines(answer.Output).Select(line => line.Trim()).LastOrDefault(line => line.Length > 0) is { } version
            && int.TryParse(version.Split('.')[0], NumberStyles.None, CultureInfo.InvariantCulture, out var major)
            && major >= LaysOutFrom;
    }

    /// <summary>
    /// Whether the reports of <paramref name="arguments"/>' test applications go to a results directory <c>dotnet test</c>
    /// was itself given, which it can lay out by them: never one the applications are handed, which each writes to as it is.
    /// </summary>
    private static bool OwnDirectory(IReadOnlyList<string> arguments, IFileSystem fileSystem, string start, string? applicationsStart)
        => DotnetOptions.Values([.. Given(arguments, fileSystem, start, applicationsStart: null).Where(word => word.Own).Select(word => word.Text)], DotnetOptions.ResultsDirectory) is [.., { Length: > 0 }]
            && OptionValues(
                [.. Handed(Given(arguments, fileSystem, start, applicationsStart: null), fileSystem, applicationsStart).Select(word => word.Text), .. ApplicationsRead(arguments, fileSystem, start, applicationsStart)],
                DotnetOptions.ResultsDirectoryName).Count == 0;

    /// <summary>Whether <paramref name="arguments"/> have <c>dotnet test</c> give each test application a folder of its own (<see cref="OwnFolders"/>).</summary>
    private static bool GivesOwnFolders(IReadOnlyList<string> arguments, IFileSystem fileSystem, string start, string? applicationsStart)
        => DotnetOptions.Values([.. Given(arguments, fileSystem, start, applicationsStart: null).Where(word => word.Own).Select(word => word.Text)], LayoutOption) is [.., var layout]
            && string.Equals(layout, OwnFolders, StringComparison.OrdinalIgnoreCase)
            && OwnDirectory(arguments, fileSystem, start, applicationsStart);

    /// <summary>
    /// <paramref name="relative"/>, a file below a results directory laid out by its test applications
    /// (<see cref="OwnFolders"/>), with forward slashes, from the folder of the application that wrote it;
    /// <see langword="null"/> where it is in no such folder.
    /// </summary>
    public static string? FromItsFolder(string relative)
    {
        ArgumentNullException.ThrowIfNull(relative);

        return relative.Split('/', 3) is [_, var built, { Length: > 0 } file] && built.StartsWith("net", StringComparison.OrdinalIgnoreCase) && built.Contains('_', StringComparison.Ordinal) ? file : null;
    }

    /// <summary>
    /// What a <c>dotnet test</c> on Microsoft.Testing.Platform and its test applications are asked, wherever it is asked: what
    /// <paramref name="arguments"/> give (<see cref="Given"/>), and what a property they give MSBuild hands the applications
    /// (<see cref="Handed"/>); then each option a variable they start with turns on - the leg's environment's, and over it
    /// each one <c>dotnet test</c>'s own <c>-e</c> gives them - by its name in any case, as the platform reads its variables
    /// as its configuration (<see cref="TestingPlatformConfiguration.OptionOf"/>);
    /// then each option the configuration file of each of <paramref name="applications"/> turns on - the one
    /// <see cref="TestingPlatformConfiguration.Option"/> names, from where they start, or else the one beside it - as the
    /// platform reads that file (<see cref="TestingPlatformConfiguration.Entries"/>), through no link.
    /// </summary>
    /// <param name="arguments">The command's arguments.</param>
    /// <param name="fileSystem">What the files are read through.</param>
    /// <param name="start">Where the command starts.</param>
    /// <param name="applicationsStart">
    /// Where <c>dotnet test</c> starts its test applications, whole (<see cref="MSBuildWitness.ApplicationsStart"/>): what
    /// they are handed is read from there; <see langword="null"/> where that is not known, and nothing they would read of a
    /// file is read.
    /// </param>
    /// <param name="tree">The tree of the leg whose tests these are, whole.</param>
    /// <param name="applications">The test applications the command runs, whole, where they are known.</param>
    /// <param name="variables">The variables they start with, all of them (<see cref="Processes.IProcessRunner.Sees"/>); one that is removed holds <see langword="null"/>.</param>
    /// <param name="refusedWith">
    /// What a configuration file that is none the platform reads is refused with; one the disk would not give ends in a file
    /// failure's code, and one reached through a link fails as the leg's own work, whatever this is
    /// (<see cref="KnownCauses.InALegsPlace"/>).
    /// </param>
    /// <exception cref="HarnessException">A configuration file could not be read.</exception>
    public static IReadOnlyList<AskedArgument> Asked(
        IReadOnlyList<string> arguments,
        IFileSystem fileSystem,
        string start,
        string? applicationsStart,
        string tree,
        IReadOnlyList<string> applications,
        IReadOnlyDictionary<string, string?> variables,
        int refusedWith)
        => Reading(arguments, fileSystem, start, applicationsStart, tree, applications, variables, refusedWith).Asked;

    /// <summary>
    /// What a <c>dotnet test</c> on Microsoft.Testing.Platform and its test applications are asked (<see cref="Asked"/>), and
    /// each variable they start with, as the same reading finds it: those of the environment they start in, with each that
    /// <c>dotnet test</c>'s own <c>-e</c> gives over it, and each that the configuration file each of them reads sets on the
    /// process that runs its tests (<see cref="TestingPlatformConfiguration.VariablesSection"/>) - each by its name, with what
    /// it holds, where it is said.
    /// </summary>
    /// <param name="arguments">The command's arguments.</param>
    /// <param name="fileSystem">What the files are read through.</param>
    /// <param name="start">Where the command starts.</param>
    /// <param name="applicationsStart">As <see cref="Asked"/>'s.</param>
    /// <param name="tree">The tree of the leg whose tests these are, whole.</param>
    /// <param name="applications">The test applications the command runs, whole, where they are known.</param>
    /// <param name="variables">The variables they start with, all of them (<see cref="Processes.IProcessRunner.Sees"/>); one that is removed holds <see langword="null"/>.</param>
    /// <param name="refusedWith">
    /// What a configuration file that is none the platform reads is refused with; one the disk would not give ends in a file
    /// failure's code, and one reached through a link fails as the leg's own work, whatever this is
    /// (<see cref="KnownCauses.InALegsPlace"/>).
    /// </param>
    /// <exception cref="HarnessException">A configuration file could not be read.</exception>
    public static (IReadOnlyList<AskedArgument> Asked, IReadOnlyList<(string Name, string? Value, string Said)> Variables) Reading(
        IReadOnlyList<string> arguments,
        IFileSystem fileSystem,
        string start,
        string? applicationsStart,
        string tree,
        IReadOnlyList<string> applications,
        IReadOnlyDictionary<string, string?> variables,
        int refusedWith)
    {
        ArgumentNullException.ThrowIfNull(applications);
        ArgumentNullException.ThrowIfNull(variables);

        var given = Given(arguments, fileSystem, start, applicationsStart);
        var asked = new List<AskedArgument>([.. given, .. Handed(given, fileSystem, applicationsStart)]);

        // The variables they start with: the leg's environment's, and over them each one dotnet test's own arguments give
        // them, as it gives each application its -e over the environment it is started in - each name found as the system
        // they start on finds one, the one this process runs on, as what they are given is what it sees.
        var started = new Dictionary<string, string?>(StringComparer.FromComparison(EnvironmentVariables.NamesOn(new HostPlatform().Current)));

        foreach (var (name, value) in variables)
        {
            started[name] = value;
        }

        foreach (var variable in DotnetOptions.Values([.. given.Where(word => word.Own).Select(word => word.Text)], VariableOptions))
        {
            if (variable.IndexOf('=', StringComparison.Ordinal) is > 0 and var at)
            {
                started[variable[..at]] = variable[(at + 1)..];
            }
        }

        // Each option a variable turns on, and what it says of it, as a configuration file's entry is read: in one order.
        foreach (var (name, value) in started.OrderBy(variable => variable.Key, StringComparer.Ordinal))
        {
            if (value is not null && TestingPlatformConfiguration.OptionOf(name, value) is { On: true } entry)
            {
                asked.AddRange(Configured(entry, name));
            }
        }

        // The configuration file the applications read, by the option that names it in any spelling they read one by, from
        // where they start: none where that is not known and the name is not whole.
        var named = OptionValues([.. asked.Select(word => word.Text)], DotnetOptions.ConfigFileName).LastOrDefault();
        var comparison = PathCase.ComparisonOf(PathCase.In(fileSystem, tree));
        IEnumerable<string> files = named is null
            ? applications.Select(TestingPlatformConfiguration.Beside)
            : WholeFrom(named, applicationsStart) is { } whole ? [whole] : [];

        var set = started.Select(variable => (variable.Key, variable.Value, Said: $"{variable.Key}, which they start with")).ToList();

        foreach (var file in files.Select(Path.GetFullPath).Distinct(StringComparer.FromComparison(comparison)).Where(fileSystem.IsFileOrUnlooked))
        {
            try
            {
                var entries = TestingPlatformConfiguration.Entries(TestingPlatformConfiguration.Read(fileSystem, tree, file, comparison));

                // Each option it turns on, and what it says of it after it, as a command line would give its value.
                asked.AddRange(entries
                    .Where(entry => entry.On && string.Equals(entry.Section, TestingPlatformConfiguration.OptionsSection, StringComparison.OrdinalIgnoreCase))
                    .SelectMany(entry => Configured(entry, file)));

                // Each variable it sets on the process that runs the tests.
                set.AddRange(entries
                    .Where(entry => string.Equals(entry.Section, TestingPlatformConfiguration.VariablesSection, StringComparison.OrdinalIgnoreCase))
                    .Select(entry => (entry.Name, entry.Scalar, $"{entry.Name} in '{file}'")));
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
            {
                // A link on the way, which the leg's work put there, is the leg's own work; a file the disk would not give a file
                // failure the harness met: each in the code the one owner of a failure in a leg's place gives it.
                throw KnownCauses.InALegsPlace(ex, why => ConfigurationUnread(file, why));
            }
            catch (JsonException ex)
            {
                throw new HarnessException(refusedWith, ConfigurationUnread(file, ReportText.Sentence(ex.Message)));
            }
        }

        return (asked, set);
    }

    /// <summary>The words of a configuration file of the leg's test applications that could not be read, ended by why.</summary>
    /// <param name="file">The file, whole.</param>
    /// <param name="why">Why, as a sentence.</param>
    private static string ConfigurationUnread(string file, string why)
        => $"'{file}', the configuration of the leg's test applications, could not be read: {why} No test was run: nothing could say what it has them write.";

    /// <summary>
    /// What <paramref name="entry"/> of a configuration file of Microsoft.Testing.Platform, or a variable that gives one,
    /// asks: the option it turns on, by its name in any case as the platform reads it, and what it says of it after it, as a
    /// command line would give its value - each named by where it is.
    /// </summary>
    /// <param name="entry">The entry, of the options section (<see cref="TestingPlatformConfiguration.OptionsSection"/>).</param>
    /// <param name="where">Where it is: the file, whole, or the variable.</param>
    public static IEnumerable<AskedArgument> Configured(TestingPlatformConfiguration.Entry entry, string where)
    {
        yield return new AskedArgument($"--{entry.Name}", where, Own: false);

        if (entry.Scalar is { } value)
        {
            yield return new AskedArgument(value, where, Own: false);
        }
    }

    /// <summary>
    /// What <paramref name="arguments"/> of a <c>dotnet test</c> give it and its test applications, each as it is read. Until
    /// <c>dotnet</c>'s own arguments end at a <c>--</c>, one that names a response file after <c>@</c> stands for the lines
    /// that file holds, as <c>dotnet</c> reads one (<see cref="TestingPlatformConfiguration.ResponseFileLines"/>), and a line
    /// of them that names another for that one's lines in turn - a <c>--</c> among them ending its own there too, as
    /// System.CommandLine reads what a file gives it in its place; after it, one stands for the words each application reads
    /// of it (<see cref="ApplicationGiven"/>). Each file of <c>dotnet</c>'s is read from where the command starts, and each of
    /// the applications' from where they start; one that is not there, cannot be read, or names one it is read of stands as
    /// it is, as each of them refuses it before any test runs - and one of the applications' where where they start is not
    /// known.
    /// </summary>
    /// <param name="arguments">The command's arguments.</param>
    /// <param name="fileSystem">What a response file is read through.</param>
    /// <param name="start">Where the command starts.</param>
    /// <param name="applicationsStart">
    /// Where <c>dotnet test</c> starts its test applications, whole (<see cref="MSBuildWitness.ApplicationsStart"/>): what
    /// they are handed is read from there; <see langword="null"/> where that is not known, and nothing they would read of a
    /// file is read.
    /// </param>
    public static IReadOnlyList<AskedArgument> Given(IReadOnlyList<string> arguments, IFileSystem fileSystem, string start, string? applicationsStart)
        => [.. Read(arguments, fileSystem, start, applicationsStart, own: true).Words.Select(word => word.Asked)];

    /// <summary>
    /// What <paramref name="arguments"/> give a test application of Microsoft.Testing.Platform that is handed them, each as
    /// it reads them: one that names a response file after <c>@</c> stands for the words of that file's lines - each line
    /// trimmed, none of one that is blank or starts with a <c>#</c>, white space parting two words but where a double quote
    /// holds it (<see cref="TestingPlatformConfiguration.ResponseFileWords"/>) - and a word of them that names another for
    /// that one's words in turn (2.5.1's <c>ResponseFileHelper</c>, read), each read from where the application starts. One
    /// that is not there, cannot be read, holds a quote it does not close or names one it is read of stands as it is, as the
    /// application refuses it before any test runs; each stands as it is where where it starts is not known.
    /// </summary>
    /// <param name="arguments">What the application is handed.</param>
    /// <param name="fileSystem">What a response file is read through.</param>
    /// <param name="start">Where the application starts, whole; <see langword="null"/> where that is not known.</param>
    public static IReadOnlyList<AskedArgument> ApplicationGiven(IReadOnlyList<string> arguments, IFileSystem fileSystem, string? start)
        => [.. Read(arguments, fileSystem, null, start, own: false).Words.Select(word => word.Asked)];

    /// <summary>
    /// What a <c>dotnet test</c> on Microsoft.Testing.Platform hands its test applications of <paramref name="arguments"/>
    /// - <c>test</c> first, with any option of <c>dotnet</c>'s before it - as it hands them on: everything after <c>--</c>,
    /// and before it each option it does not keep for itself (<see cref="OwnValues"/>, <see cref="OwnSwitches"/>), with what
    /// follows up to the next - a response file there read as <c>dotnet</c> reads one (<see cref="Given"/>), its lines in its
    /// place. An option neither owns is one an application then refuses by name, so none is passed over in silence. Each as
    /// it is handed: a response file after <c>--</c> is each application's own to read (<see cref="ApplicationsRead"/>).
    /// </summary>
    /// <param name="arguments">The command's arguments.</param>
    /// <param name="fileSystem">What a response file is read through.</param>
    /// <param name="start">Where the command starts.</param>
    public static IReadOnlyList<string> HandedOn(IReadOnlyList<string> arguments, IFileSystem fileSystem, string start)
    {
        ArgumentNullException.ThrowIfNull(arguments);

        var ends = arguments.TakeWhile(argument => argument != DotnetOptions.Ends).Count();

        // dotnet reads a response file before its '--' as its own command line: what the file holds stands in its place, a
        // '--' among its lines ending dotnet's own there, and all after that handed on - the command's own '--' among it;
        // one after the command's '--' is each application's own to read.
        var read = Given([.. arguments.Take(ends)], fileSystem, start, applicationsStart: null);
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
            // Each of dotnet's own in every spelling it takes, its value after it or joined to it: what it keeps.
            if (OwnValues.Contains(own[at], StringComparer.Ordinal))
            {
                (theirs, at) = (false, at + 1);
            }
            else if (DotnetOptions.Is(own[at], [.. OwnValues, .. OwnSwitches]))
            {
                theirs = false;
            }
            else if (own[at].StartsWith('-'))
            {
                theirs = own[at].StartsWith("--", StringComparison.Ordinal);
            }

            if (theirs)
            {
                given.Add(own[at]);
            }
        }

        return [.. given, .. after];
    }

    /// <summary>
    /// What each test application of a <c>dotnet test</c> on Microsoft.Testing.Platform reads of <paramref name="arguments"/>:
    /// what it is handed (<see cref="HandedOn"/>), each word as it reads it - a response file it names by its words
    /// (<see cref="ApplicationGiven"/>). Asked of each option it reads by the one reader of one (<see cref="IsOption"/>,
    /// <see cref="OptionValues"/>): by one dash or two, in any case.
    /// </summary>
    /// <param name="arguments">The command's arguments.</param>
    /// <param name="fileSystem">What a response file is read through.</param>
    /// <param name="start">Where the command starts.</param>
    /// <param name="applicationsStart">
    /// Where <c>dotnet test</c> starts its test applications, whole (<see cref="MSBuildWitness.ApplicationsStart"/>): what
    /// they are handed is read from there; <see langword="null"/> where that is not known, and nothing they would read of a
    /// file is read.
    /// </param>
    public static IReadOnlyList<string> ApplicationsRead(IReadOnlyList<string> arguments, IFileSystem fileSystem, string start, string? applicationsStart)
        => [.. ApplicationGiven(HandedOn(arguments, fileSystem, start), fileSystem, applicationsStart).Select(word => word.Text)];

    /// <summary>
    /// What <c>dotnet test</c> keeps for itself of its command line and takes a value after, in the SDKs measured: every
    /// other option that begins with <c>--</c> and is not one of its own switches is the applications'.
    /// </summary>
    private static readonly string[] OwnValues =
    [
        ProjectOption, SolutionOption, ModulesOption, "--root-directory", DotnetOptions.ResultsDirectory, "--results-directory-layout",
        "--diagnostic-output-directory", ParallelApplicationsOption, DotnetOptions.MinimumExpected, "--maximum-failed-tests", "--timeout",
        "--configuration", "-c", "--framework", "-f", "--runtime", "-r", "--arch", "-a", "--os", "--verbosity", "-verbosity", "-v",
        "--artifacts-path", "--output", "--device", .. PropertyOptions, .. VariableOptions,
    ];

    /// <summary>The switches it keeps for itself, which take nothing after them.</summary>
    private static readonly string[] OwnSwitches =
    [
        "--no-restore", NoBuild, "--no-banner", "--no-logo", "--no-dependencies", "--ucr", "--use-current-runtime", "--no-ansi",
        "--no-progress", "--no-artifact-post-processing", "--no-launch-profile", "--no-launch-profile-arguments", "--list-devices",
    ];

    /// <summary>
    /// <paramref name="arguments"/> of a <c>dotnet test</c> with <paramref name="added"/> last of <c>dotnet</c>'s own, as
    /// <see cref="Given"/> reads them: before the argument at which its own end - a <c>--</c>, or a response file that holds
    /// one, the lines after which <c>dotnet</c> hands the applications.
    /// </summary>
    /// <param name="arguments">The command's arguments.</param>
    /// <param name="fileSystem">What a response file is read through.</param>
    /// <param name="start">Where the command starts.</param>
    /// <param name="added">What is added.</param>
    public static IReadOnlyList<string> Added(IReadOnlyList<string> arguments, IFileSystem fileSystem, string start, params IReadOnlyList<string> added)
    {
        ArgumentNullException.ThrowIfNull(added);

        var read = Read(arguments, fileSystem, start, null, own: true).Words;
        var end = read.FindIndex(word => !word.Asked.Own);
        var at = end < 0 ? arguments.Count : read[end].From;

        return [.. arguments.Take(at), .. added, .. arguments.Skip(at)];
    }

    /// <summary>
    /// Each word <paramref name="arguments"/> give, as <see cref="Given"/> reads those of a <c>dotnet test</c> where
    /// <paramref name="own"/>, and as <see cref="ApplicationGiven"/> reads an application's where not, with the index of the
    /// one of <paramref name="arguments"/> it is read of: a response file's words each of the file's. And of each of
    /// <paramref name="arguments"/>, whether all it gives as it is named stands under it: not where a file it reaches is
    /// named again later, whose words stand there (<see cref="ResponseFileWalk{TKey, T}.Ordered"/>).
    /// </summary>
    /// <param name="arguments">The arguments.</param>
    /// <param name="fileSystem">What a response file is read through.</param>
    /// <param name="start">Where a <c>dotnet test</c> starts; <see langword="null"/> where they are an application's.</param>
    /// <param name="applicationsStart">Where the applications start, whole; <see langword="null"/> where that is not known.</param>
    /// <param name="own">Whether they are a <c>dotnet test</c>'s.</param>
    public static (IReadOnlyList<(string Text, int From)> Each, IReadOnlyList<bool> Whole) Words(IReadOnlyList<string> arguments, IFileSystem fileSystem, string? start, string? applicationsStart, bool own)
    {
        var read = Read(arguments, fileSystem, start, applicationsStart, own);

        return ([.. read.Words.Select(word => (word.Asked.Text, word.From))], read.Whole);
    }

    /// <summary>
    /// Each argument <paramref name="arguments"/> give, as <see cref="Given"/> reads those of a <c>dotnet test</c> - or, where
    /// <paramref name="own"/> is false, as <see cref="ApplicationGiven"/> reads an application's - with the one of
    /// <paramref name="arguments"/> it is read of: a file of <c>dotnet</c>'s from <paramref name="start"/>, one of the
    /// applications' from <paramref name="applicationsStart"/>, and none of theirs where that is null. Each file is read
    /// once, as <c>dotnet</c> reads one or as an application does, and what it gives stands where it is named last
    /// (<see cref="ResponseFileWalk{TKey, T}"/>): the work is linear in the files and the names of them. And of each of
    /// <paramref name="arguments"/>, whether all it gives as it is named stands under it
    /// (<see cref="ResponseFileWalk{TKey, T}.Ordered"/>).
    /// </summary>
    private static (List<(AskedArgument Asked, int From)> Words, IReadOnlyList<bool> Whole) Read(IReadOnlyList<string> arguments, IFileSystem fileSystem, string? start, string? applicationsStart, bool own)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        ArgumentNullException.ThrowIfNull(fileSystem);

        if (own)
        {
            ArgumentNullException.ThrowIfNull(start);
        }

        // Each file by whose it is to read - dotnet's or the applications' - and its path, whole, as names compare where each
        // reads its files. What a file gives is said of it where it stands (the name it stands under).
        var walk = new ResponseFileWalk<(bool Own, string Path), AskedArgument>(new ReadKeys(fileSystem, start, applicationsStart));
        var top = new List<ResponseFileWalk<(bool Own, string Path), AskedArgument>.Item>(arguments.Count);

        foreach (var argument in arguments)
        {
            top.Add(Take(argument));
        }

        var ordered = walk.Ordered(top);

        return ([.. ordered.Items.Select(word => (word.Value with { In = word.In }, word.From))], ordered.Whole);

        // One argument: the command's own, or a line of a file dotnet read in its place, or a word of one an application did.
        ResponseFileWalk<(bool Own, string Path), AskedArgument>.Item Take(string argument)
        {
            var mode = own;

            if (mode && argument == DotnetOptions.Ends)
            {
                own = false;
                return ResponseFileWalk<(bool Own, string Path), AskedArgument>.Item.Of(new AskedArgument(argument, null, Own: false));
            }

            // dotnet reads a file its arguments name until its own end, by its lines, the files they name in turn in their
            // place, and a -- among them ending its own there too, as System.CommandLine reads what a file gives it; an
            // application reads one by its words, the files they name in turn too, and refuses it whole where it refuses one.
            if (argument.Length > 1 && argument[0] == '@' && Whole(argument[1..], mode ? start : applicationsStart) is { } whole
                && walk.Read((mode, whole), () => mode ? OwnLines(whole) : TheirWords(whole)) == ResponseFileWalk<(bool Own, string Path), AskedArgument>.Outcome.Read)
            {
                return ResponseFileWalk<(bool Own, string Path), AskedArgument>.Item.Named((mode, whole), argument[1..]);
            }

            return ResponseFileWalk<(bool Own, string Path), AskedArgument>.Item.Of(new AskedArgument(argument, null, mode));
        }

        // What a file dotnet reads gives: each of its lines; null where it cannot be read.
        List<ResponseFileWalk<(bool Own, string Path), AskedArgument>.Item>? OwnLines(string whole)
            => Text(whole) is { } text ? [.. TestingPlatformConfiguration.ResponseFileLines(text).Select(Take)] : null;

        // What a file an application reads gives: each of its words, and each file they name in turn; null where the
        // application refuses it, or one it names in turn.
        List<ResponseFileWalk<(bool Own, string Path), AskedArgument>.Item>? TheirWords(string whole)
        {
            IReadOnlyList<string> words;

            try
            {
                if (Text(whole) is not { } text)
                {
                    return null;
                }

                words = TestingPlatformConfiguration.ResponseFileWords(text);
            }
            catch (FormatException)
            {
                return null;
            }

            var items = new List<ResponseFileWalk<(bool Own, string Path), AskedArgument>.Item>(words.Count);

            foreach (var word in words)
            {
                if (!word.StartsWith('@'))
                {
                    items.Add(ResponseFileWalk<(bool Own, string Path), AskedArgument>.Item.Of(new AskedArgument(word, null, Own: false)));
                }
                else if (Whole(word[1..], applicationsStart) is { } inner
                    && walk.Read((false, inner), () => TheirWords(inner)) == ResponseFileWalk<(bool Own, string Path), AskedArgument>.Outcome.Read)
                {
                    items.Add(ResponseFileWalk<(bool Own, string Path), AskedArgument>.Item.Named((false, inner), word[1..]));
                }
                else
                {
                    return null;
                }
            }

            return items;
        }

        // A file as it is named, whole from where what reads it starts; null where that is not known or it names none.
        static string? Whole(string spelt, string? from)
        {
            if (from is null)
            {
                return null;
            }

            try
            {
                return Path.GetFullPath(spelt, from);
            }
            catch (ArgumentException)
            {
                return null;
            }
        }

        // What a file holds, each read a step; null where it is not there or cannot be read, a directory among it.
        string? Text(string whole)
        {
            Work.Step();

            try
            {
                using var text = new StreamReader(fileSystem.OpenRead(whole), Encoding.UTF8, detectEncodingFromByteOrderMarks: true);

                return text.ReadToEnd();
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
            {
                return null;
            }
        }
    }

    /// <summary>
    /// How the files <see cref="Read"/> reads are told apart: whose they are to read - <c>dotnet</c>'s or the applications'
    /// - and their paths, whole, as names compare where each reads its files (<see cref="PathCase.In"/>), asked once where
    /// it is needed.
    /// </summary>
    /// <param name="fileSystem">What the files are read through.</param>
    /// <param name="start">Where <c>dotnet</c> reads its files from; none where it reads none.</param>
    /// <param name="applicationsStart">Where the applications read theirs from; none where that is not known, and they read none.</param>
    private sealed class ReadKeys(IFileSystem fileSystem, string? start, string? applicationsStart) : IEqualityComparer<(bool Own, string Path)>
    {
        private StringComparer? _own;
        private StringComparer? _theirs;

        /// <inheritdoc/>
        public bool Equals((bool Own, string Path) x, (bool Own, string Path) y) => x.Own == y.Own && Paths(x.Own).Equals(x.Path, y.Path);

        /// <inheritdoc/>
        public int GetHashCode((bool Own, string Path) obj) => HashCode.Combine(obj.Own, Paths(obj.Own).GetHashCode(obj.Path));

        private StringComparer Paths(bool own) => own ? _own ??= PathCase.In(fileSystem, start!) : _theirs ??= PathCase.In(fileSystem, applicationsStart!);
    }

    /// <summary>
    /// The name of the option <paramref name="word"/> is, as the platform reads one: a word of one dash or two before any
    /// other character - three are a value - named up to the first <c>:</c> or <c>=</c> without its dashes (2.5.1's
    /// <c>CommandLineParser</c>, read); null where it is none.
    /// </summary>
    /// <param name="word">One argument.</param>
    public static string? OptionName(string word)
    {
        ArgumentNullException.ThrowIfNull(word);

        var dashes = word.StartsWith("--", StringComparison.Ordinal) ? 2 : word.StartsWith('-') ? 1 : 0;

        if (dashes == 0 || word.Length == dashes || word[dashes] == '-')
        {
            return null;
        }

        var at = word.IndexOfAny([':', '='], dashes);

        return at < 0 ? word[dashes..] : word[dashes..at];
    }

    /// <summary>
    /// Whether <paramref name="word"/> is an option whose name begins with <paramref name="name"/>, as the platform reads it
    /// (<see cref="OptionName"/>): in any case, as 2.5.1 takes its options and the configuration they make
    /// (<c>CommandLineParser</c>, <c>CommandLineConfigurationProvider</c>, read), and xUnit v3 reads its own through.
    /// </summary>
    /// <param name="word">One argument.</param>
    /// <param name="name">What the option's name begins with, without its dashes.</param>
    public static bool OptionBegins(string word, string name)
        => OptionName(word) is { } named && named.StartsWith(name, StringComparison.OrdinalIgnoreCase);

    /// <summary>Whether <paramref name="word"/> is the option <paramref name="name"/>, as the platform reads one (<see cref="OptionBegins"/>).</summary>
    /// <param name="word">One argument.</param>
    /// <param name="name">The option's name, without its dashes.</param>
    public static bool IsOption(string word, string name)
        => OptionName(word) is { } named && named.Equals(name, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Every value <paramref name="arguments"/> give the option <paramref name="name"/>, as the platform reads it
    /// (<see cref="IsOption"/>): after a <c>:</c> or <c>=</c> in the word itself, or the word after it.
    /// </summary>
    /// <param name="arguments">The arguments.</param>
    /// <param name="name">The option's name, without its dashes.</param>
    public static IReadOnlyList<string> OptionValues(IReadOnlyList<string> arguments, string name)
    {
        ArgumentNullException.ThrowIfNull(arguments);

        var values = new List<string>();

        for (var at = 0; at < arguments.Count; at++)
        {
            if (!IsOption(arguments[at], name))
            {
                continue;
            }

            var joined = arguments[at].IndexOfAny([':', '=']);

            if (joined >= 0)
            {
                values.Add(arguments[at][(joined + 1)..]);
            }
            else if (at + 1 < arguments.Count)
            {
                values.Add(arguments[++at]);
            }
        }

        return values;
    }

    /// <summary>
    /// What a test application is handed of what <paramref name="given"/>, a <c>dotnet test</c>'s arguments as
    /// <see cref="Given"/> reads them, give MSBuild before any test starts: the value of each of
    /// <see cref="MSBuildWitness.ArgumentProperties"/> that a property option of its own names
    /// (<c>-p:TestingPlatformCommandLineArguments=...</c>, in any of its spellings, a <c>;</c> between two properties), as
    /// the arguments the application is started with are made of it - word by word, a quote around one left out, each named
    /// by the property, and a response file among them read as the application reads one (<see cref="ApplicationGiven"/>),
    /// each of its words named by the file. Read before the build, so the rule its arguments are held to applies to them first
    /// (<see cref="KeepingEachReport"/>); what a project or a response file MSBuild reads gives those properties, the
    /// targets file reads of MSBuild's final values as each project's tests start (<see cref="ReportsAtOnceOf"/>).
    /// </summary>
    /// <param name="given">The command's arguments, as <see cref="Given"/> reads them.</param>
    /// <param name="fileSystem">What a response file is read through.</param>
    /// <param name="start">Where the applications start, whole; <see langword="null"/> where that is not known.</param>
    public static IReadOnlyList<AskedArgument> Handed(IReadOnlyList<AskedArgument> given, IFileSystem fileSystem, string? start)
    {
        ArgumentNullException.ThrowIfNull(given);

        var handed = new List<AskedArgument>();

        foreach (var properties in DotnetOptions.Values([.. given.Where(word => word.Own).Select(word => word.Text)], PropertyOptions))
        {
            foreach (var property in properties.Split(';', StringSplitOptions.RemoveEmptyEntries))
            {
                var at = property.IndexOf('=', StringComparison.Ordinal);
                var name = at > 0
                    ? MSBuildWitness.ArgumentProperties.FirstOrDefault(one => string.Equals(one, property[..at].Trim(), StringComparison.OrdinalIgnoreCase))
                    : null;

                if (name is not null)
                {
                    handed.AddRange(ApplicationGiven([.. property[(at + 1)..].Split(ValueBreaks, StringSplitOptions.RemoveEmptyEntries)], fileSystem, start)
                        .Select(word => word with { In = word.In ?? $"-p:{name}" }));
                }
            }
        }

        return handed;
    }

    /// <summary>
    /// <paramref name="arguments"/> of a <c>dotnet test</c> on Microsoft.Testing.Platform, with each report of its test
    /// applications kept - each application given a folder of its own (<see cref="LayoutOption"/>) and as many run at once as
    /// <paramref name="beside"/> says, or, where that is <see langword="null"/>, one run at a time,
    /// <see cref="ParallelApplicationsOption"/> 1; last of its own arguments - wherever any of them has xUnit v3 write a report of its own (<see cref="XunitReports"/>), asked wherever it is (<paramref name="asked"/>): before
    /// <c>--</c> or after it, by the leg's args, a response file they name, or an application's configuration file, or by
    /// the harness to a shard; as they are otherwise. xUnit v3 names that report by the user, the machine and the moment its
    /// process first read the clock, to the microsecond - never by the application - in the one results directory each
    /// application of the run is given, and <c>dotnet test</c> starts them side by side: two that read the clock in the same
    /// microsecond write one file, and one of the two reports is lost, so a shard's tests read as unreported and a run's
    /// digest misses what that report said. In a folder of its own none is written over, whatever its name; and one at a time no
    /// two read the clock together. Arguments that already give the option 1
    /// stand; any other value, or none, is refused, and never put aside unsaid.
    /// </summary>
    /// <remarks>
    /// Measured with xUnit v3 4.0.2 and two test applications: run side by side, the .NET SDK 10.0.115 left one TRX in 1 of 6
    /// runs on a quiet machine - both applications named it alike, and <c>dotnet test</c> listed that one file twice - and
    /// the two names of each other run were 1 microsecond to 22 milliseconds apart, and with 11.0.100 11 microseconds to 1.4
    /// milliseconds. Given the option 1, as <c>=1</c> too, with both SDKs the second application read the clock after the
    /// first's run had finished, in each of 7 runs. VSTest's <c>dotnet test</c> hands the option to MSBuild, which refuses it
    /// (MSB1001), so it is given on Microsoft.Testing.Platform alone.
    /// </remarks>
    /// <param name="arguments">The arguments.</param>
    /// <param name="asked">What they and the applications are asked, wherever it is asked (<see cref="Asked"/>).</param>
    /// <param name="fileSystem">What a response file is read through, for where dotnet's own arguments end (<see cref="Added"/>).</param>
    /// <param name="start">Where the command starts.</param>
    /// <param name="refusedWith">What another number of applications at once is refused with: before the build, or after it.</param>
    /// <param name="beside">How many may run at once, each with a folder of its own; <see langword="null"/> where <c>dotnet test</c> gives none.</param>
    /// <exception cref="HarnessException">They give <see cref="ParallelApplicationsOption"/> another value, or none.</exception>
    public static IReadOnlyList<string> KeepingEachReport(
        IReadOnlyList<string> arguments,
        IReadOnlyList<AskedArgument> asked,
        IFileSystem fileSystem,
        string start,
        int refusedWith,
        int? beside = null)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        ArgumentNullException.ThrowIfNull(asked);

        if (asked.FirstOrDefault(word => OptionBegins(word.Text, XunitReportsName)) is not { } report)
        {
            return arguments;
        }

        IReadOnlyList<string> own = [.. asked.Where(word => word.Own).Select(word => word.Text)];
        var (given, values, one) = AtATime(own);

        if (given == 0 && beside is { } atOnce && !own.Any(argument => DotnetOptions.Is(argument, LayoutOption)))
        {
            return Added(arguments, fileSystem, start, LayoutOption, OwnFolders, ParallelApplicationsOption, atOnce.ToString(CultureInfo.InvariantCulture));
        }

        if (given == 0)
        {
            return Added(arguments, fileSystem, start, ParallelApplicationsOption, "1");
        }

        if (one)
        {
            return arguments;
        }

        throw new HarnessException(
            refusedWith,
            $"The leg's dotnet test gives {ParallelApplicationsOption} {(values.Count == given ? $"'{string.Join("', '", values)}'" : "no value")} "
            + $"while its test applications write xUnit v3's own report ({report.Said}), {ReportsLost}. No test was run; give it 1, "
            + "or leave it out, and each report is kept.");
    }

    /// <summary>
    /// How often <paramref name="own"/>, a <c>dotnet test</c>'s own arguments, give <see cref="ParallelApplicationsOption"/>,
    /// the values they give it, and whether that runs its test applications one at a time: given, and 1 each time.
    /// </summary>
    private static (int Given, IReadOnlyList<string> Values, bool One) AtATime(IReadOnlyList<string> own)
    {
        var given = own.Count(argument => DotnetOptions.Is(argument, ParallelApplicationsOption));
        var values = DotnetOptions.Values(own, ParallelApplicationsOption);

        return (
            given,
            values,
            given > 0 && values.Count == given && values.All(value => int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var count) && count == 1));
    }

    /// <summary>
    /// How a process of <paramref name="command"/>, a command of <paramref name="invocation"/>, meets a project that asks its
    /// test application for xUnit v3's own report where nothing reads it before the tests start - in what MSBuild hands the
    /// application (TestingPlatformCommandLineArguments, StartArguments, RunArguments), a file one of them names, or a
    /// variable the project gives it - by the rule the run's own arguments are held to (<see cref="KeepingEachReport"/>):
    /// side by side, two that start in one microsecond write one file, and one report is lost. Nothing where its applications
    /// run one at a time - one alone, or given <see cref="ParallelApplicationsOption"/> 1, as that rule gives it wherever
    /// what it reads before the run asks for the report - or where each has a folder of its own, or where the command lists tests in place of running them, or does
    /// not run <c>dotnet test</c> on Microsoft.Testing.Platform. Otherwise refused where the leg's results are read
    /// (<paramref name="read"/>): the harness tells the targets file so (<see cref="MSBuildWitness.Saying"/>), which alone sees
    /// MSBuild's final values, and it refuses the project as its tests are about to start, naming it and the property, so no
    /// test runs; and said on the leg's line where nothing of the harness reads them. The targets file is told the verdict,
    /// never what it is made of: the rule stays here, and the targets file reads only what nothing else can.
    /// </summary>
    /// <param name="command">The command, as it is started: what the rule its arguments are held to gave it among them.</param>
    /// <param name="invocation">The invocation it is of, merged for one operating system.</param>
    /// <param name="fileSystem">What <c>global.json</c> and a response file are read through.</param>
    /// <param name="start">Where the command starts.</param>
    /// <param name="applications">How many test applications the leg's build made; none where that is not known.</param>
    /// <param name="read">Whether the leg's results are read: from the files its results name, or from each shard's reports.</param>
    public static ReportsAtOnce? ReportsAtOnceOf(TestCommand command, ResolvedTestInvocation invocation, IFileSystem fileSystem, string start, int applications, bool read)
    {
        ArgumentNullException.ThrowIfNull(command);

        if (applications == 1 || !IsOnTheTestingPlatform(invocation, fileSystem, start))
        {
            return null;
        }

        IReadOnlyList<string> own = [.. Given(command.Arguments, fileSystem, start, applicationsStart: null).Where(word => word.Own).Select(word => word.Text)];

        return own.Any(argument => DotnetOptions.Is(argument, ListTests)) || AtATime(own).One || GivesOwnFolders(command.Arguments, fileSystem, start, applicationsStart: null) ? null
            : read ? ReportsAtOnce.Refused
            : ReportsAtOnce.Said;
    }

    /// <summary>
    /// What is said of what asked test applications run side by side for xUnit v3's own report where nothing read it before
    /// they started (<see cref="ReportsAtOnceOf"/>), of each record of a process that ran them, as <paramref name="meets"/>
    /// says. Where they were to be refused: what the targets file read, MSBuild refused before any test started - said here
    /// as well, for the .NET SDK 10.0.115's <c>dotnet test</c> says only that a project's ComputeRunArguments failed, and
    /// never MSBuild's error (measured; 11.0.100 says it) - and of a record nothing of which it refused, what it could not
    /// read ran, and the results the leg reads may lack a report; what it could not read of a record it refused is said of
    /// none, as that process ran no test: each a sentence that follows another, of why the tests failed or prove nothing.
    /// Where nothing of the harness reads them: a note to follow the leg's name. <see langword="null"/> where nothing asked.
    /// </summary>
    /// <param name="records">
    /// What asked, of each record, each as a message names it, and whether the targets file read it (<see cref="MSBuildWitness.AskedAtOnce"/>).
    /// </param>
    /// <param name="meets">How the run was to meet it.</param>
    public static string? Lost(IReadOnlyList<IReadOnlyList<(string Asked, bool TargetsRead)>> records, ReportsAtOnce meets)
    {
        ArgumentNullException.ThrowIfNull(records);

        var refuses = meets == ReportsAtOnce.Refused;
        var refusedOf = new List<string>();
        var ranOf = new List<string>();

        foreach (var record in records)
        {
            var read = refuses ? record.Where(one => one.TargetsRead).Select(one => one.Asked).ToList() : [];

            if (read.Count > 0)
            {
                refusedOf.AddRange(read);
            }
            else
            {
                ranOf.AddRange(record.Select(one => one.Asked));
            }
        }

        IReadOnlyList<string> refused = [.. refusedOf.Distinct(StringComparer.Ordinal)];
        IReadOnlyList<string> ran = [.. ranOf.Distinct(StringComparer.Ordinal)];
        var said = new List<string>();

        if (refused.Count > 0)
        {
            said.Add($"{Asks(refused)}; MSBuild refused it before any test started, as dotnet test runs them side by side: {EachKept}");
        }

        if (ran.Count > 0)
        {
            said.Add(refuses
                ? $"{Asks(ran)}; dotnet test ran them side by side, so the results the leg reads may lack one; {EachKept}"
                : $"{Asks(ran)}; dotnet test ran them side by side, so one of them may be lost. {Sentence(EachKept)}");
        }

        return said.Count == 0 ? null : ReportText.Clauses(said);

        static string Asks(IReadOnlyList<string> items)
            => $"{Names.All(items)} {(items.Count == 1 ? "asks" : "ask")} the test applications for xUnit v3's own report, {ReportsLost}";
    }

    /// <summary>
    /// What a VSTest logger is given, after its name and a <c>;</c> each, that names the one file its report is written
    /// to: whatever is there then is written over, a warning said that nothing reads (read of the TRX logger of the .NET SDK
    /// 10.0.115 and 11.0.100, <c>AcquireTrxFileNamePath</c>). Where it is not given, the TRX logger names its
    /// file by the user, the machine and the second, and has it made new, taking the next name - <c>[1]</c> after it, and
    /// so on - where another process made that one first; and <c>LogFilePrefix</c> adds the second to its name, and the
    /// next second where that one is there: no two processes write one file (<c>ReserveTrxFilePath</c>).
    /// </summary>
    public const string LoggerFileName = "LogFileName";

    /// <summary>The options of <c>dotnet test</c> on VSTest that give it a logger.</summary>
    public static IReadOnlyList<string> Loggers { get; } = ["--logger", "-l"];

    /// <summary>What <paramref name="logger"/>, as <see cref="Loggers"/> give one, is given as <paramref name="parameter"/>, in any case; null where it is not.</summary>
    /// <param name="logger">The logger: its name, then each parameter after a <c>;</c>.</param>
    /// <param name="parameter">The parameter's name.</param>
    public static string? LoggerParameter(string logger, string parameter)
    {
        ArgumentNullException.ThrowIfNull(logger);

        return logger.Split(';')
            .Skip(1)
            .Select(part => part.Split('=', 2))
            .FirstOrDefault(part => part is [var key, _] && string.Equals(key.Trim(), parameter, StringComparison.OrdinalIgnoreCase))?[1];
    }

    /// <summary>
    /// The reports <paramref name="asked"/> name one file for, which each test application of a run then writes alike: on
    /// Microsoft.Testing.Platform an option whose name begins <c>report-</c> and ends <c>-filename</c>, by one dash or two
    /// and in any case, as the platform reads one (<see cref="OptionName"/>), by its value - xUnit v3's and Microsoft's TRX
    /// extension's, each format's - and on VSTest a logger's <see cref="LoggerFileName"/>.
    /// Each with the option it is named by, as a message says it.
    /// </summary>
    /// <param name="asked">What a <c>dotnet test</c> and its applications are asked, wherever it is (<see cref="Asked"/>).</param>
    public static IReadOnlyList<(AskedArgument Option, string Name, string Said)> OneFileReports(IReadOnlyList<AskedArgument> asked)
    {
        ArgumentNullException.ThrowIfNull(asked);

        var named = new List<(AskedArgument, string, string)>();

        for (var at = 0; at < asked.Count; at++)
        {
            var word = asked[at];
            var split = word.Text.IndexOfAny(['=', ':']);
            var option = split < 0 ? word.Text : word.Text[..split];
            var value = split >= 0 ? word.Text[(split + 1)..] : at + 1 < asked.Count ? asked[at + 1].Text : null;

            if (value is null)
            {
                continue;
            }

            if (OptionName(word.Text) is { } name
                && name.StartsWith(ReportOptionsName, StringComparison.OrdinalIgnoreCase)
                && name.EndsWith("-" + ReportFileEnd, StringComparison.OrdinalIgnoreCase))
            {
                named.Add((word with { Text = option }, value, (word with { Text = option }).Said));
            }
            else if (Loggers.Contains(option, StringComparer.Ordinal) && LoggerParameter(value, LoggerFileName) is { } file)
            {
                named.Add((word with { Text = option }, file, $"the {LoggerFileName} of {(word with { Text = option }).Said}"));
            }
        }

        return named;
    }

    /// <summary>
    /// Each report that <paramref name="command"/>'s every test application would write to one file, wherever that file is
    /// named (<see cref="OneFileReports"/>), where the leg's build made several of them (<paramref name="applications"/>):
    /// each writes its own over the one before it, and one is left there. Every one is judged: refused where the run's
    /// results are read from any such file (<paramref name="read"/>), which would then say one application's tests alone,
    /// naming the option; and each other said, for a note on the leg's line, where nothing of the harness reads it. Each is
    /// placed under the directory the applications write their reports under (<see cref="WrittenUnder"/>). Nothing where
    /// one application runs, or nothing is known of them, or where the file is named under no directory they share - with
    /// no results directory, each writes beside its own.
    /// </summary>
    /// <param name="command">The run's command.</param>
    /// <param name="invocation">The invocation it is of, merged for one operating system.</param>
    /// <param name="fileSystem">What a response file and a configuration file are read through.</param>
    /// <param name="start">Where the command starts.</param>
    /// <param name="applicationsStart">
    /// Where <c>dotnet test</c> starts its test applications, whole (<see cref="MSBuildWitness.ApplicationsStart"/>): what
    /// they are handed is read from there; <see langword="null"/> where that is not known, and nothing they would read of a
    /// file is read.
    /// </param>
    /// <param name="tree">The tree of the leg whose tests these are, whole.</param>
    /// <param name="applications">The test applications the leg's build made, whole.</param>
    /// <param name="variables">The variables a command's applications start with, all of them (<see cref="Processes.IProcessRunner.Sees"/>).</param>
    /// <param name="read">Whether the run's results are read from a file, whole.</param>
    /// <param name="refusedWith">What it is refused with.</param>
    /// <returns>
    /// What a note on the leg's line says, to follow its name, and each file it names, whole, which what is said after the
    /// run does not say again (<see cref="OneReportFileHanded"/>); null and none where there is nothing to say.
    /// </returns>
    /// <exception cref="HarnessException">The run's results are read from such a file.</exception>
    public static (string? Note, IReadOnlyList<string> Files) OneReportFile(
        TestCommand command,
        ResolvedTestInvocation invocation,
        IFileSystem fileSystem,
        string start,
        string? applicationsStart,
        string tree,
        IReadOnlyList<string> applications,
        Func<TestCommand, IReadOnlyDictionary<string, string?>> variables,
        Func<string, bool> read,
        int refusedWith)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(invocation);
        ArgumentNullException.ThrowIfNull(applications);
        ArgumentNullException.ThrowIfNull(variables);
        ArgumentNullException.ThrowIfNull(read);

        if (applications.Count < 2 || !invocation.RunsTestsOf(DotnetAdapter.ProgramName))
        {
            return (null, []);
        }

        var asked = Asked(command.Arguments, fileSystem, start, applicationsStart, tree, applications, variables(command), refusedWith);

        // Each in a folder of its own shares none, and only a name that is whole is one file of them all.
        var directory = GivesOwnFolders(command.Arguments, fileSystem, start, applicationsStart) ? null : WrittenUnder(command.Arguments, fileSystem, start, applicationsStart);
        var notes = new List<string>();
        var files = new List<string>();

        foreach (var (_, name, said) in OneFileReports(asked))
        {
            if (Placed(name, directory) is not { } file)
            {
                continue;
            }

            var written = $"{applications.Count} test applications each write their report to '{name}', as {said} names it, over the one before it";

            if (read(file))
            {
                throw new HarnessException(
                    refusedWith,
                    $"The leg's {written}, and its results are read from that file, which would say one application's tests alone. "
                    + $"No test was run. {Sentence(OwnReportFiles)}");
            }

            notes.Add($"its {written}: one of them is left there");
            files.Add(file);
        }

        return notes.Count == 0 ? (null, []) : ($"{ReportText.Clauses(notes.Distinct(StringComparer.Ordinal))}. {Sentence(OwnReportFiles)}", files);
    }

    /// <summary>
    /// Where the test applications that <paramref name="command"/>, a process of <c>dotnet test</c>, starts write their
    /// reports, as its arguments say it (<see cref="WrittenUnder"/>). Read before it starts, for what is said of what their
    /// projects name after it ran (<see cref="OneReportFileHanded"/>). <see langword="null"/> where it lists tests
    /// (<see cref="ListTests"/>), which runs none and writes no report of a run.
    /// </summary>
    /// <param name="command">The process's command.</param>
    /// <param name="fileSystem">What a response file is read through.</param>
    /// <param name="start">Where it starts.</param>
    /// <param name="applicationsStart">
    /// Where <c>dotnet test</c> starts its test applications, whole (<see cref="MSBuildWitness.ApplicationsStart"/>): what
    /// they are handed is read from there; <see langword="null"/> where that is not known, and nothing they would read of a
    /// file is read.
    /// </param>
    public static TestReports? ReportsOf(TestCommand command, IFileSystem fileSystem, string start, string? applicationsStart)
    {
        ArgumentNullException.ThrowIfNull(command);

        return Given(command.Arguments, fileSystem, start, applicationsStart: null).Any(word => word.Own && DotnetOptions.Is(word.Text, ListTests))
            ? null
            : new TestReports(WrittenUnder(command.Arguments, fileSystem, start, applicationsStart), GivesOwnFolders(command.Arguments, fileSystem, start, applicationsStart));
    }

    /// <summary>
    /// The one owner of where the test applications of a <c>dotnet test</c> on Microsoft.Testing.Platform write their reports,
    /// as <paramref name="arguments"/> say it: the last results directory each application reads of what it is started with
    /// - what a property they give MSBuild hands it first (<see cref="Handed"/>), then what <c>dotnet test</c> hands it on
    /// (<see cref="ApplicationsRead"/>: after <c>--</c>, in a response file, in any spelling) - or else the last
    /// <see cref="DotnetOptions.ResultsDirectory"/> of <c>dotnet test</c>'s own, which it gives them; whole - theirs from where
    /// they start, its own from where it starts. <see langword="null"/> where they say none, and each application writes
    /// under its own, or where theirs is not whole and where they start is not known.
    /// </summary>
    /// <param name="arguments">The command's arguments.</param>
    /// <param name="fileSystem">What a response file is read through.</param>
    /// <param name="start">Where the command starts.</param>
    /// <param name="applicationsStart">
    /// Where <c>dotnet test</c> starts its test applications, whole (<see cref="MSBuildWitness.ApplicationsStart"/>): what
    /// they are handed is read from there; <see langword="null"/> where that is not known, and nothing they would read of a
    /// file is read.
    /// </param>
    public static string? WrittenUnder(IReadOnlyList<string> arguments, IFileSystem fileSystem, string start, string? applicationsStart)
        => ResultsDirectoryGiven(arguments, fileSystem, start, applicationsStart) is { } given ? WholeFrom(given.Spelt, given.From) : null;

    /// <summary>
    /// The results directory <see cref="WrittenUnder"/> reads, as it is spelt, with where it is read from: where the
    /// applications start for theirs, where the command starts for its own; <see langword="null"/> where none is given, or
    /// the one given is empty. What a strategy of shards holds to its shards' own place (<see cref="Shards.TestApplications.Problem"/>)
    /// and gives one where none is, so where the applications write is read by one rule however it is asked.
    /// </summary>
    /// <param name="arguments">The command's arguments.</param>
    /// <param name="fileSystem">What a response file is read through.</param>
    /// <param name="start">Where the command starts.</param>
    /// <param name="applicationsStart">Where <c>dotnet test</c> starts its test applications, whole; <see langword="null"/> where that is not known.</param>
    public static (string Spelt, string? From)? ResultsDirectoryGiven(IReadOnlyList<string> arguments, IFileSystem fileSystem, string start, string? applicationsStart)
    {
        ArgumentNullException.ThrowIfNull(arguments);

        var given = Given(arguments, fileSystem, start, applicationsStart: null);
        IReadOnlyList<string> own = [.. given.Where(word => word.Own).Select(word => word.Text)];
        IReadOnlyList<string> read = [.. Handed(given, fileSystem, applicationsStart).Select(word => word.Text), .. ApplicationsRead(arguments, fileSystem, start, applicationsStart)];

        if (OptionValues(read, DotnetOptions.ResultsDirectoryName) is { Count: > 0 } theirs)
        {
            return theirs[^1].Length > 0 ? (theirs[^1], applicationsStart) : null;
        }

        var ours = DotnetOptions.Values(own, DotnetOptions.ResultsDirectory);

        return ours.Count > 0 && ours[^1].Length > 0 ? (ours[^1], start) : null;
    }

    /// <summary>
    /// Why the tests of a <c>dotnet test</c> on Microsoft.Testing.Platform prove nothing, as a clause to follow another, where
    /// where its test applications start is not known (<paramref name="applicationsStart"/>, <see langword="null"/>) and
    /// what <paramref name="arguments"/> hand them - after <c>--</c>, in a response file of <c>dotnet</c>'s, or by a property
    /// they give MSBuild (<see cref="HandedOn"/>, <see cref="Handed"/>) - names a file each reads from there: a response file,
    /// or a path one of <see cref="DotnetOptions.ReadFromTheStart"/> names that is not whole. Each reads it from where <c>dotnet test</c>
    /// starts it, its project's RunWorkingDirectory, so what they read is not known, and nothing the harness holds them to
    /// before the run - xUnit v3's own report, a report of one file - is. So too where it is known, and the run's own records
    /// say some started elsewhere (<paramref name="startedElsewhere"/>, <see cref="MSBuildWitness.StartedElsewhere"/>): what
    /// they were held to before the run was read where they did not start. <see langword="null"/> where it is known and
    /// each started there, or nothing they are handed is read from there.
    /// </summary>
    /// <param name="arguments">The command's arguments.</param>
    /// <param name="invocation">The invocation it is of, merged for one operating system.</param>
    /// <param name="fileSystem">What <c>global.json</c> and a response file of <c>dotnet</c>'s are read through.</param>
    /// <param name="start">Where the command starts.</param>
    /// <param name="applicationsStart">Where its test applications start, whole; <see langword="null"/> where that is not known.</param>
    /// <param name="startedElsewhere">
    /// Each test application the run started where the leg's build did not say it starts, with where its record says it
    /// did, or <see langword="null"/> where that record does not say; none where each started where the build said, or
    /// before the run.
    /// </param>
    public static string? Unplaced(
        IReadOnlyList<string> arguments,
        ResolvedTestInvocation invocation,
        IFileSystem fileSystem,
        string start,
        string? applicationsStart,
        IReadOnlyList<(string Application, string? Ran)> startedElsewhere)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        ArgumentNullException.ThrowIfNull(startedElsewhere);

        if ((applicationsStart is not null && startedElsewhere.Count == 0) || !IsOnTheTestingPlatform(invocation, fileSystem, start))
        {
            return null;
        }

        var given = Given(arguments, fileSystem, start, applicationsStart: null);
        IReadOnlyList<string> handed = [.. Handed(given, fileSystem, null).Select(word => word.Text), .. HandedOn(arguments, fileSystem, start)];
        var named = handed.Where(word => word.Length > 1 && word[0] == '@')
            .Concat(DotnetOptions.ReadFromTheStart.SelectMany(option => OptionValues(handed, option)).Where(value => !Path.IsPathFullyQualified(value)))
            .Distinct(StringComparer.Ordinal)
            .ToList();

        if (named.Count == 0)
        {
            return null;
        }

        var why = applicationsStart is null ? "the leg's build said no one such directory for them all" : $"the run started them {Where()}, not where the leg's build said";

        return $"what its test applications are handed names {ReportText.Listed(named.Select(file => $"'{file}'"), "and")}, which each reads from where "
            + $"dotnet test starts it - its project's RunWorkingDirectory - and {why}, so what they read is not known";

        // Each directory the run's records say one started in, once, and that a record does not say where one did.
        string Where()
        {
            var places = startedElsewhere.Where(one => one.Ran is not null).Select(one => $"'{one.Ran}'").Distinct(StringComparer.Ordinal).Select((place, at) => at == 0 ? $"in {place}" : place).ToList();

            if (startedElsewhere.Any(one => one.Ran is null))
            {
                places.Add("where a record does not say");
            }

            return ReportText.Listed(places, "and");
        }
    }

    /// <summary>
    /// A report the projects of a run's test applications name one file for, by what MSBuild hands each application as the
    /// targets file said it as the tests started (<see cref="MSBuildWitness.ReportsHanded"/>), which several of them then
    /// write, each over the one before it, so one is left there: held after the run to the rule a file the leg's args name
    /// is held to before it (<see cref="OneReportFile"/>). Each option is read where it is asked (<see cref="OneFileReports"/>),
    /// and its file placed as one the leg's args name: under the directory the process gave the application, or else the
    /// one its project's own arguments give it, from where it starts; a whole name where it is; and nowhere where no
    /// directory is given, each application then writing under its own. A value the property itself held is the digest the
    /// targets file said of it (<see cref="ReportDigest"/>), never the value: it is placed by asking whether each file the
    /// leg's results read (<paramref name="found"/>) is the one it names, and two digests that name one place are one file
    /// wherever it is. Of one application, nothing, whatever names the file - each framework a project is built for is an
    /// application of its own. Where the leg's results are read from it (<paramref name="read"/>), they say one
    /// application's tests alone: why the tests prove nothing, naming each project, the property and the file. Where nothing
    /// of the harness reads it, a note on the leg's line, naming the file where it is known. A value MSBuild did not say
    /// (<c>_</c>, where it made no digest of it that is believed: one
    /// whose digest of the calibration text is not the harness's - <see cref="HandedApplication.Undigested"/>, which
    /// is said) given by several applications' projects tells nothing of where they wrote: the tests prove nothing where the
    /// leg's results are read, as nothing says those hold every report.
    /// </summary>
    /// <param name="runs">The test applications each process of the leg's tests started, with what their projects handed them.</param>
    /// <param name="read">Whether the leg's results are read from a file, whole.</param>
    /// <param name="found">Each file the leg's results read after the run, whole.</param>
    /// <param name="said">Each file a note before the run named (<see cref="OneReportFile"/>), which is not said again.</param>
    /// <param name="paths">How paths compare where the leg's build is.</param>
    /// <returns>
    /// Why the tests prove nothing, a clause to follow another; and what a note says, to follow the leg's name - each
    /// <see langword="null"/> where there is nothing to say.
    /// </returns>
    public static (string? Unproved, string? Note) OneReportFileHanded(
        IReadOnlyList<IReadOnlyList<HandedApplication>> runs,
        Func<string, bool> read,
        IReadOnlyList<string> found,
        IReadOnlyList<string> said,
        StringComparer paths)
    {
        ArgumentNullException.ThrowIfNull(runs);
        ArgumentNullException.ThrowIfNull(read);
        ArgumentNullException.ThrowIfNull(found);
        ArgumentNullException.ThrowIfNull(said);
        ArgumentNullException.ThrowIfNull(paths);

        var anyCase = paths.Equals("a", "A");
        var unproved = new List<string>();
        var left = new List<string>();

        // What a note before the run named, each asked by one lookup: no file written is held to every one of them.
        var noted = new HashSet<string>(said, paths);

        // Each file a place may be: what the results read, and what a note before the run named - one that lands there is
        // left out below, as it was said - each hashed once under each key the applications' digests are asked by.
        var candidates = new Dictionary<ReportDigests, ReportFiles>();

        foreach (var run in runs)
        {
            var written = new Dictionary<string, (HashSet<string> Applications, SortedSet<string> Said)>(paths);
            var unplaced = new List<(ReportPlace Place, string Application, string Said, string? Why)>();

            foreach (var application in run)
            {
                if (!candidates.TryGetValue(application.Digests, out var files))
                {
                    candidates[application.Digests] = files = new ReportFiles([.. found, .. said], application.Digests, paths, anyCase);
                }

                foreach (var (place, saying) in ReportPlaces(application))
                {
                    var file = place.File ?? files.Find(place);

                    if (file is null)
                    {
                        unplaced.Add((place, application.Application, saying, place.Unknown ? application.Undigested : null));
                        continue;
                    }

                    if (!written.TryGetValue(file, out var writing))
                    {
                        written[file] = writing = (new HashSet<string>(paths), new SortedSet<string>(StringComparer.Ordinal));
                    }

                    writing.Applications.Add(application.Application);
                    writing.Said.Add(saying);
                }
            }

            foreach (var (file, (applications, by)) in written.Where(one => one.Value.Applications.Count > 1 && !noted.Contains(one.Key)).OrderBy(one => one.Key, StringComparer.Ordinal))
            {
                var each = $"{applications.Count} test applications each wrote their report to '{file}', as {Names.All([.. by])} "
                    + $"{(by.Count == 1 ? "names" : "name")} it, over the one before it";

                if (read(file))
                {
                    unproved.Add($"{each}, and the leg's results are read from that file, which says one application's tests alone; {OwnReportFiles}");
                }
                else
                {
                    left.Add($"its {each}: one of them is left there");
                }
            }

            // What no file the results read is: one place each that two digests, or a digest and a name, say alike - the file
            // not known, nor read - and each value MSBuild did not say.
            foreach (var group in Together(unplaced, paths, anyCase).Where(one => one.Applications.Count > 1))
            {
                var by = Names.All([.. group.Said]);
                var name = group.Said.Count == 1 ? "names" : "name";

                if (group.Unknown)
                {
                    var why = group.Why.Count == 0 ? string.Empty : $" ({string.Join("; ", group.Why)})";
                    var each = $"{group.Applications.Count} test applications were each given one file for a report by {by}, whose value "
                        + $"the targets file did not say{why}, so nothing says whether they wrote one file";

                    if (found.Count > 0)
                    {
                        unproved.Add($"{each}, and the leg's results may hold one application's report of it alone; {OwnReportFiles}");
                    }
                    else
                    {
                        left.Add($"its {each}");
                    }
                }
                else
                {
                    left.Add($"its {group.Applications.Count} test applications each wrote their report to one file, as {by} {name} it, over the one before it: one of them is left there");
                }
            }
        }

        return (
            unproved.Count == 0 ? null : ReportText.Clauses(unproved.Distinct(StringComparer.Ordinal)),
            left.Count == 0 ? null : $"{ReportText.Clauses(left.Distinct(StringComparer.Ordinal))}. {Sentence(OwnReportFiles)}");
    }

    /// <summary>
    /// Where each report <paramref name="application"/> was handed one file for is written (<see cref="OneFileReports"/>),
    /// with what names it as a message says it: under the directory its process gave it, or else the last one its project's
    /// own arguments give it, as the targets file said each (<see cref="ReportPlace"/>). None where it is written nowhere
    /// that is shared: a name that is not whole, under no directory.
    /// </summary>
    private static IEnumerable<(ReportPlace Place, string Said)> ReportPlaces(HandedApplication application)
    {
        var own = OptionValues([.. application.Handed.SelectMany(handed => handed.Asked).Select(word => word.Text)], DotnetOptions.ResultsDirectoryName).LastOrDefault();
        var under = application.Directory;
        ReportDigest? underDigest = null;

        if (under is null && own is not null && own != MSBuildWitness.Unsaid)
        {
            if (ReportDigest.Of(own) is { } digest)
            {
                underDigest = digest;
            }
            else
            {
                under = SpeltPath.Whole(own, application.Start);
            }
        }

        foreach (var (of, asked) in application.Handed)
        {
            foreach (var (option, name, said) in OneFileReports(asked))
            {
                var saying = option.In is null ? $"{said} in {of}" : $"{said}, which {of} names";

                if (name == MSBuildWitness.Unsaid)
                {
                    yield return (new ReportPlace(null, under, underDigest, null, null, Unknown: true), saying);
                }
                else if (ReportDigest.Of(name) is { } nameDigest)
                {
                    if (nameDigest.Whole || under is not null || underDigest is not null)
                    {
                        yield return (new ReportPlace(null, under, underDigest, null, nameDigest, Unknown: false), saying);
                    }
                }
                else if (underDigest is not null && !Path.IsPathFullyQualified(name))
                {
                    yield return (new ReportPlace(null, null, underDigest, name, null, Unknown: false), saying);
                }
                else if (Placed(name, under) is { } file)
                {
                    yield return (new ReportPlace(file, null, null, null, null, Unknown: false), saying);
                }
            }
        }
    }

    /// <summary>
    /// The places <paramref name="unplaced"/> name that no file the results read is, each with the applications that name
    /// it and why a value of it not said is not known: two digests made of one form, or a name and the directory it is
    /// under alike, are one place; a value not said is one place with every other of its option under the same directory,
    /// as nothing tells them apart.
    /// </summary>
    private static IEnumerable<(HashSet<string> Applications, SortedSet<string> Said, bool Unknown, SortedSet<string> Why)> Together(
        IReadOnlyList<(ReportPlace Place, string Application, string Said, string? Why)> unplaced,
        StringComparer paths,
        bool anyCase)
    {
        var groups = new List<(HashSet<string> Applications, SortedSet<string> Said, bool Unknown, SortedSet<string> Why)>();

        // By the key of the one place each is (ReportPlace.Key): one lookup each, never a place asked of every other.
        var of = new Dictionary<string, int>(StringComparer.Ordinal);

        foreach (var (place, application, said, why) in unplaced)
        {
            var key = place.Key(anyCase);

            if (!of.TryGetValue(key, out var at))
            {
                at = of[key] = groups.Count;
                groups.Add((new HashSet<string>(paths), new SortedSet<string>(StringComparer.Ordinal), place.Unknown, new SortedSet<string>(StringComparer.Ordinal)));
            }

            groups[at].Applications.Add(application);
            groups[at].Said.Add(said);

            if (why is not null)
            {
                groups[at].Why.Add(why);
            }
        }

        return groups;
    }

    /// <summary>
    /// The files a run's report places are asked against - each the leg's results read, and each a note before the run named
    /// - each hashed once under the applications' key, keyed: a whole name's digest; each directory above it by its digest;
    /// and its path from each of those by its name's digest, and as it is. Each place is then one lookup
    /// (<see cref="Find"/>), so what placing every report costs grows with the places and with the files and how deep they
    /// are, never with their product.
    /// </summary>
    private sealed class ReportFiles
    {
        private readonly bool _anyCase;
        private readonly HashSet<string> _files;
        private readonly Dictionary<string, string> _whole = new(StringComparer.Ordinal);
        private readonly Dictionary<string, string> _directories = new(StringComparer.Ordinal);
        private readonly Dictionary<(string Directory, string Name), string> _named = new();

        /// <param name="files">The files, whole.</param>
        /// <param name="digests">What the places' digests are asked by.</param>
        /// <param name="paths">How paths compare there.</param>
        /// <param name="anyCase">Whether names are compared in any case there.</param>
        public ReportFiles(IReadOnlyList<string> files, ReportDigests digests, StringComparer paths, bool anyCase)
        {
            _anyCase = anyCase;
            _files = new HashSet<string>(paths);

            var directories = new HashSet<string>(paths);

            foreach (var file in files.Where(_files.Add))
            {
                _whole.TryAdd(digests.OfFile(file, null, anyCase), file);

                for (var at = Path.GetDirectoryName(file); at is not null; at = Path.GetDirectoryName(at))
                {
                    if (directories.Add(at))
                    {
                        _directories.TryAdd(digests.OfDirectory(at, anyCase), at);
                    }

                    _named.TryAdd((Folded(at), digests.OfFile(file, at, anyCase)), file);
                }
            }
        }

        /// <summary>
        /// The file <paramref name="place"/> is, of these: a whole name's digest made of it; under a directory known whole,
        /// its path from there; under a directory's digest, its path from the directory that digest was made of, by its
        /// name's digest or by the name as it is. <see langword="null"/> where it is none of them, or is a value not said.
        /// </summary>
        /// <param name="place">A place a report is written.</param>
        public string? Find(ReportPlace place)
        {
            if (place.Unknown)
            {
                return null;
            }

            if (place.NameDigest is { Whole: true } whole)
            {
                return _whole.GetValueOrDefault(whole.In(_anyCase));
            }

            if (place.Under is { } under)
            {
                return place.NameDigest is { } name ? _named.GetValueOrDefault((Folded(Path.TrimEndingDirectorySeparator(Path.GetFullPath(under))), name.In(_anyCase))) : null;
            }

            if (place.UnderDigest is not { } directory || !_directories.TryGetValue(directory.In(_anyCase), out var at))
            {
                return null;
            }

            return place.NameDigest is { } named ? _named.GetValueOrDefault((Folded(at), named.In(_anyCase)))
                : place.Name is not null && SpeltPath.Whole(place.Name, at) is { } file && _files.TryGetValue(file, out var known) ? known
                : null;
        }

        /// <summary>A directory as the keys hold it: in upper case where names are compared in any case.</summary>
        private string Folded(string directory) => _anyCase ? directory.ToUpperInvariant() : directory;
    }

    /// <summary><paramref name="clause"/> as a sentence of its own: its first letter a capital, and a full stop after it.</summary>
    /// <param name="clause">A clause, which follows another where it is not a sentence.</param>
    public static string Sentence(string clause)
    {
        ArgumentException.ThrowIfNullOrEmpty(clause);

        return $"{char.ToUpperInvariant(clause[0])}{clause[1..]}.";
    }

    /// <summary>
    /// <paramref name="spelt"/>, a path an option names, whole from <paramref name="start"/>, where what reads it starts; a
    /// whole one wherever that is, and one that is not whole nowhere where <paramref name="start"/> is null.
    /// </summary>
    private static string? WholeFrom(string spelt, string? start)
        => SpeltPath.Whole(spelt, start ?? (Path.IsPathFullyQualified(spelt) ? spelt : null));

    /// <summary>
    /// Where an application given <paramref name="directory"/> for its results writes a report named <paramref name="name"/>,
    /// whole: there, or at a whole name itself, wherever it is given one; null where a name that is not whole is given no
    /// directory - each application writes under its own - or the name names nothing.
    /// </summary>
    private static string? Placed(string name, string? directory)
        => directory is null && !Path.IsPathFullyQualified(name) ? null : SpeltPath.Whole(name, directory ?? name);

    /// <summary>
    /// Whether <paramref name="invocation"/> runs <c>dotnet test</c> and nothing holds it to the leg's build: its args name
    /// neither what chooses that build nor a file it makes as what is tested. A directory of the build says nothing of it:
    /// where results go, where it starts, or the build's own directory with no configuration, in which it builds another.
    /// </summary>
    /// <param name="invocation">A merged test invocation, as its settings write it.</param>
    public static bool IsNotHeld(ResolvedTestInvocation invocation)
    {
        ArgumentNullException.ThrowIfNull(invocation);

        return invocation.RunsTestsOf(DotnetAdapter.ProgramName)
            && !invocation.Args.Any(LegPathNames.IsBuildArgs)
            && !TestsAFileItsLegBuilt(invocation);
    }

    /// <summary>
    /// What is wrong with how <paramref name="invocation"/> names what the leg's build is given. Only <c>dotnet test</c>
    /// is given it: another program, or another of dotnet's commands, could build what it runs, or run anything, and
    /// nothing here would know. With what chooses the build, it must build nothing, and test the file the leg builds, of
    /// which a filter chooses fewer tests: said of the settings as they are read, before the leg is built for tests that
    /// its build could never pass. What else its args, a variable or a file have it do is told as it runs. What stands
    /// after <c>--</c> is the test application's, and names nothing to <c>dotnet test</c>.
    /// </summary>
    /// <param name="invocation">The invocation, merged for one operating system.</param>
    public static IEnumerable<string> Misread(ResolvedTestInvocation invocation)
    {
        ArgumentNullException.ThrowIfNull(invocation);

        var named = invocation.Args
            .SelectMany(LegPathNames.NamesIn)
            .Where(name => LegPathNames.Given.Contains(name, StringComparer.Ordinal))
            .Distinct(StringComparer.Ordinal)
            .ToList();

        if (named.Count == 0)
        {
            yield break;
        }

        if (!invocation.RunsTestsOf(DotnetAdapter.ProgramName))
        {
            yield return $"its args name '{{{string.Join("}' and '{", named)}}}', which are for '{DotnetAdapter.ProgramName} "
                + $"{ResolvedTestInvocation.TestCommandName}' alone: nothing says what another command would build, and test";

            yield break;
        }

        if (!invocation.Args.Any(LegPathNames.IsBuildArgs))
        {
            yield break;
        }

        // Where the core count's arguments go, after the rest and so after any --, and only where a run is given them.
        var own = invocation.Args
            .Concat(CoreCounts.Arguments(invocation.CoresArgs, cores: 1, invocation.Args))
            .TakeWhile(argument => argument != "--")
            .ToList();

        if (!own.Any(LegPathNames.IsBuildArgs))
        {
            yield return $"its args name '{{{LegPathNames.BuildArgs}}}' after --, where dotnet test hands it to the test "
                + "application and reads none of it; name it before --";
        }

        if (!own.Contains(NoBuild, StringComparer.Ordinal))
        {
            yield return $"its args name '{{{LegPathNames.BuildArgs}}}' with no {NoBuild} before any --, so dotnet test would "
                + $"build in the leg's own directory, where no record knows of what it makes; add {NoBuild}";
        }

        if (!own.Contains($"{{{LegPathNames.BuildProject}}}", StringComparer.Ordinal))
        {
            yield return $"its args name '{{{LegPathNames.BuildArgs}}}' and do not name '{{{LegPathNames.BuildProject}}}' as an "
                + "argument of its own before any --, so dotnet test could be of another project than the leg builds; name "
                + "it as what is tested - on Microsoft.Testing.Platform, "
                + $"after {SolutionOption} or {ProjectOption} - and choose fewer tests with a filter";
        }
    }

    /// <summary>
    /// Whether <paramref name="invocation"/> names what is tested as a file the leg's build makes: an assembly of it or its
    /// one product, straight after <c>test</c> or another such, or what <see cref="ModulesOption"/> is given. One that
    /// stands anywhere else, as what an option is given - after a space, or glued to its option by <c>=</c> or <c>:</c>,
    /// whatever that option is called - says nothing of what is tested.
    /// </summary>
    private static bool TestsAFileItsLegBuilt(ResolvedTestInvocation invocation)
    {
        var own = invocation.Args.TakeWhile(argument => argument != "--").ToList();
        var tested = own
            .SkipWhile(argument => argument != ResolvedTestInvocation.TestCommandName)
            .Skip(1)
            .TakeWhile(argument => argument == $"{{{LegPathNames.Product}}}"
                || (!argument.StartsWith('-') && Assemblies.Contains(Path.GetExtension(argument), StringComparer.OrdinalIgnoreCase)));
        var modules = own.Where((argument, index) =>
            (index > 0 && own[index - 1] == ModulesOption) || MSBuildWitness.HoldsValueOf(ModulesOption, argument));

        return tested.Concat(modules).Any(argument => LegPathNames.BuiltNamesIn([argument, invocation.WorkingDirectory]).Count > 0);
    }
}

/// <summary>One argument a <c>dotnet test</c> on Microsoft.Testing.Platform or its test applications read, and where it is asked.</summary>
/// <param name="Text">
/// The argument, as it is read: an option a configuration file turns on by its name, two dashes before it. An option is read
/// by its name in any case, wherever it is (<see cref="DotnetTest.OptionName"/>).
/// </param>
/// <param name="In">The file it is in - a response file as the command names it, an application's configuration file whole - or <see langword="null"/> where it is one of the command's own.</param>
/// <param name="Own">Whether it is <c>dotnet test</c>'s own: before any <c>--</c>, and of no application's configuration file.</param>
internal sealed record AskedArgument(string Text, string? In, bool Own)
{
    /// <summary>The argument as a message names it, with the file it is in.</summary>
    public string Said => In is null ? $"'{Text}'" : $"'{Text}' in '{In}'";
}

/// <summary>Where the test applications one process of <c>dotnet test</c> starts write their reports (<see cref="DotnetTest.ReportsOf"/>).</summary>
/// <param name="Directory">The results directory its own arguments give them, whole; <see langword="null"/> where they give none, and each writes under its own.</param>
/// <param name="Apart">Whether each writes in a folder of its own below it (<see cref="DotnetTest.OwnFolders"/>).</param>
internal sealed record TestReports(string? Directory, bool Apart = false);

/// <summary>
/// A test application one process of <c>dotnet test</c> started, with what its project handed it, as the targets file said
/// it as the tests started (<see cref="MSBuildWitness.ReportsHanded"/>): what can name where a report is written.
/// </summary>
/// <param name="Application">The application, whole.</param>
/// <param name="Directory">Where the process had it write its results (<see cref="TestReports.Directory"/>); <see langword="null"/> where it said nowhere.</param>
/// <param name="Start">Where it starts, whole, which a directory its project names is read from.</param>
/// <param name="Handed">
/// What each property that hands it its arguments gave it: the property as a message names it, and each argument it gave,
/// with the file it is in - a response file it names, or a configuration file - as the application reads it: a value of
/// where a report goes that the property itself held as the digest the targets file said of it (<see cref="ReportDigest"/>).
/// </param>
/// <param name="Digests">What those digests are asked by.</param>
/// <param name="Undigested">
/// Why a value of where a report goes that it was handed, said as <c>_</c>, is not known: MSBuild made no digest of it, or
/// made its digests otherwise than the harness does; <see langword="null"/> where none is so.
/// </param>
internal sealed record HandedApplication(
    string Application,
    string? Directory,
    string Start,
    IReadOnlyList<(string Of, IReadOnlyList<AskedArgument> Asked)> Handed,
    ReportDigests Digests,
    string? Undigested = null);

/// <summary>
/// How a process of <c>dotnet test</c> whose test applications run side by side meets a project that asks for xUnit v3's own
/// report where nothing reads it before the tests start (<see cref="DotnetTest.ReportsAtOnceOf"/>). The stricter first.
/// </summary>
internal enum ReportsAtOnce
{
    /// <summary>Refused before any test runs, naming the project and what asks: the leg's results are read where the reports are written.</summary>
    Refused,

    /// <summary>Said on the leg's line: nothing of the harness reads them.</summary>
    Said,
}

/// <summary>
/// Where one test application writes one report a file is named for (<see cref="DotnetTest.OneReportFileHanded"/>): a file
/// known whole; or what the targets file said of it - a digest of the name, or the name, under a directory known whole or
/// said as a digest (<see cref="ReportDigest"/>); or a value it did not say, which is <see cref="Unknown"/>.
/// </summary>
/// <param name="File">The file, whole, where every part of it is known.</param>
/// <param name="Under">The directory it is written under, whole, where that is known.</param>
/// <param name="UnderDigest">The directory's digest, where that is what is known of it.</param>
/// <param name="Name">The file's name, where it is known but its directory is a digest.</param>
/// <param name="NameDigest">The name's digest, where that is what is known of it.</param>
/// <param name="Unknown">Whether the name is a value the targets file did not say.</param>
internal sealed record ReportPlace(string? File, string? Under, ReportDigest? UnderDigest, string? Name, ReportDigest? NameDigest, bool Unknown)
{
    /// <summary>
    /// The one place this is, where no file the results read is it, as a key: two places of one key are one - one name, two
    /// digests made of one form or one name as it is, under one directory, or two whole names alike; and a value not said,
    /// with any other not said under the same directory, as nothing tells them apart. A whole file is a place of its own.
    /// </summary>
    /// <param name="anyCase">Whether names are compared in any case there.</param>
    public string Key(bool anyCase)
    {
        var directory = $"{(Under is null ? string.Empty : Folded(Path.TrimEndingDirectorySeparator(Under)))}\0{UnderDigest?.In(anyCase)}";

        return File is { } file ? $"f\0{Folded(file)}"
            : Unknown ? $"u\0{directory}"
            : NameDigest is { Whole: true } whole ? $"w\0{whole.In(anyCase)}"
            : NameDigest is { } name ? $"n\0{directory}\0{name.In(anyCase)}"
            : $"c\0{directory}\0{Folded(Name ?? string.Empty)}";

        string Folded(string path) => anyCase ? path.ToUpperInvariant() : path;
    }
}
