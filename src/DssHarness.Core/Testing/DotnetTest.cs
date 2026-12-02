using System.Globalization;
using System.Text;
using System.Text.Json;
using DssHarness.Core.Build;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Output;
using DssHarness.Core.Projects;
using DssHarness.Core.Results;
using DssHarness.Core.Testing.Shards;

namespace DssHarness.Core.Testing;

/// <summary>
/// How <c>dotnet test</c> runs on the build its leg made. Given nothing that names that build, it builds again - in its
/// default configuration, beside the leg's - and tests that, so a release leg's tests ran a debug build. Its args name it:
/// the file the leg builds (<see cref="LegPathNames.BuildProject"/>), everything that chooses the leg's build
/// (<see cref="LegPathNames.BuildArgs"/>), and that nothing more is built. Whether it then ran that build, and all of it,
/// is never worked out from its args: MSBuild says it (<see cref="MSBuildWitness"/>). What a <c>dotnet test</c> that names
/// none of them tests is not worked out either: which project or solution it takes, and what it builds of it, differ by
/// SDK, by test platform and by option. And how it is started on Microsoft.Testing.Platform where xUnit v3 writes its
/// own report: its test applications one at a time (<see cref="OneApplicationAtATime"/>).
/// </summary>
internal static class DotnetTest
{
    /// <summary>The option that has <c>dotnet test</c> build nothing.</summary>
    public const string NoBuild = "--no-build";

    /// <summary>The option that says how many test applications <c>dotnet test</c> on Microsoft.Testing.Platform runs at once.</summary>
    public const string ParallelApplicationsOption = "--max-parallel-test-modules";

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
    public const string XunitReports = "--" + ReportOptionsName + "xunit-";

    /// <summary>
    /// What has test applications that each write a report to the one file a name gives it write one of their own: said
    /// after every refusal and note of it, as a clause (<see cref="Sentence"/>).
    /// </summary>
    public const string OwnReportFiles = "leave the file's name out, and each writes one of its own";

    /// <summary>
    /// Why xUnit v3's own report is lost where test applications that write it run side by side: said by every refusal and
    /// note of it, in the targets file's words as in the harness's own (<see cref="OneApplicationAtATime"/>).
    /// </summary>
    public const string ReportsLost =
        "which xUnit v3 names by the microsecond each application started in, in the one results directory they share: two "
        + "started together write one file, and the report of one of them is lost";

    /// <summary>What has test applications that write xUnit v3's own report run one at a time: said after every refusal and note of it.</summary>
    public const string OneAtATime =
        $"ask for it in the leg's args, or give dotnet test {ParallelApplicationsOption} 1, and they run one at a time";

    /// <summary>The option that has <c>dotnet test</c> list the tests in place of running them.</summary>
    public const string ListTests = "--list-tests";

    /// <summary>The options of <c>dotnet test</c> that give MSBuild properties: each value one or more, <c>Name=Value</c>, a <c>;</c> between two.</summary>
    private static readonly string[] PropertyOptions = ["-p", "--property", "-property", "/p", "/property"];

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

    /// <summary>The files that hold projects rather than being one.</summary>
    private static readonly string[] Solutions = [".sln", ".slnx", ".slnf"];

    /// <summary>The kinds of file a build makes that <c>dotnet test</c> tests as it is.</summary>
    private static readonly string[] Assemblies = [".dll", ".exe"];

    /// <summary>What says that nothing holds an invocation to the leg's build, and how its args do.</summary>
    public static string NotHeld { get; } =
        "nothing holds its dotnet test to the build this leg made: its args do not name "
        + $"'{{{LegPathNames.BuildArgs}}}', so what it tests may be built again, or be what another build left; to test the "
        + "leg's own build - every test of the file it builds, fewer by a filter - its args after 'test' name "
        + $"'{string.Join("', '", OnTheLegsBuild("", testingPlatform: false))}' - on Microsoft.Testing.Platform, "
        + $"'{SolutionOption}' or '{ProjectOption}' ahead of them and '{MSBuildWitness.NoLaunchProfile}' after ('dssharness help config')";

    /// <summary>The args after <c>test</c> that have <c>dotnet test</c> run on the build the leg made, whole, and build nothing.</summary>
    /// <param name="project">The file the leg builds.</param>
    /// <param name="testingPlatform">Whether it runs on Microsoft.Testing.Platform rather than on VSTest.</param>
    public static IReadOnlyList<string> OnTheLegsBuild(string project, bool testingPlatform)
    {
        ArgumentNullException.ThrowIfNull(project);

        IReadOnlyList<string> named = !testingPlatform ? []
            : Solutions.Contains(Path.GetExtension(project), StringComparer.OrdinalIgnoreCase) ? [SolutionOption]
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
    /// test</c> on Microsoft.Testing.Platform, with its test applications one at a time wherever xUnit v3 writes its own
    /// report, asked wherever it is (<see cref="Asked"/>, <see cref="OneApplicationAtATime"/>); as it is otherwise.
    /// </summary>
    /// <param name="command">The command.</param>
    /// <param name="invocation">The invocation it is of, merged for one operating system.</param>
    /// <param name="fileSystem">What <c>global.json</c>, a response file and a configuration file are read through.</param>
    /// <param name="start">Where the command starts.</param>
    /// <param name="tree">The tree of the leg whose tests these are, whole.</param>
    /// <param name="applications">The test applications the command runs, whole, where they are known: none before the build.</param>
    /// <param name="host">What the leg's host gives it, beneath the command's own environment: the variables the applications start with are both.</param>
    /// <param name="refusedWith">What another number of applications at once is refused with.</param>
    /// <exception cref="HarnessException">
    /// The command gives <see cref="ParallelApplicationsOption"/> another value, or none; or a configuration file could not be read.
    /// </exception>
    public static TestCommand Started(
        TestCommand command,
        ResolvedTestInvocation invocation,
        IFileSystem fileSystem,
        string start,
        string tree,
        IReadOnlyList<string> applications,
        IReadOnlyDictionary<string, string> host,
        int refusedWith)
    {
        ArgumentNullException.ThrowIfNull(command);

        return IsOnTheTestingPlatform(invocation, fileSystem, start)
            ? command with
            {
                Arguments = OneApplicationAtATime(
                    command.Arguments,
                    Asked(command.Arguments, fileSystem, start, tree, applications, TestInvocationResolver.EnvironmentFor(host, command.Environment), refusedWith),
                    refusedWith),
            }
            : command;
    }

    /// <summary>
    /// What a <c>dotnet test</c> on Microsoft.Testing.Platform and its test applications are asked, wherever it is asked: what
    /// <paramref name="arguments"/> give (<see cref="Given"/>), and what a property they give MSBuild hands the applications
    /// (<see cref="Handed"/>); then each option a variable they start with turns on - the leg's environment's, and over it
    /// each one <c>dotnet test</c>'s own <c>-e</c> gives them - by its name in any case, as the platform reads its variables
    /// as its configuration (<see cref="TestingPlatformConfiguration.OptionOf"/>);
    /// then each option the configuration file of each of <paramref name="applications"/> turns on - the one
    /// <see cref="TestingPlatformConfiguration.Option"/> names, or else the one beside it - as the platform reads that file
    /// (<see cref="TestingPlatformConfiguration.Entries"/>), through no link.
    /// </summary>
    /// <param name="arguments">The command's arguments.</param>
    /// <param name="fileSystem">What the files are read through.</param>
    /// <param name="start">Where the command starts.</param>
    /// <param name="tree">The tree of the leg whose tests these are, whole.</param>
    /// <param name="applications">The test applications the command runs, whole, where they are known.</param>
    /// <param name="variables">The variables they start with, as the leg's environment gives them; one that is removed holds <see langword="null"/>.</param>
    /// <param name="refusedWith">What a configuration file that could not be read is refused with.</param>
    /// <exception cref="HarnessException">A configuration file could not be read.</exception>
    public static IReadOnlyList<AskedArgument> Asked(
        IReadOnlyList<string> arguments,
        IFileSystem fileSystem,
        string start,
        string tree,
        IReadOnlyList<string> applications,
        IReadOnlyDictionary<string, string?> variables,
        int refusedWith)
    {
        ArgumentNullException.ThrowIfNull(applications);
        ArgumentNullException.ThrowIfNull(variables);

        var given = Given(arguments, fileSystem, start);
        var asked = new List<AskedArgument>([.. given, .. Handed(given)]);

        // The variables they start with: the leg's environment's, and over them each one dotnet test's own arguments give
        // them, as it gives each application its -e over the environment it is started in.
        var started = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);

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

        var named = DotnetOptions.Values([.. asked.Select(word => word.Text)], TestingPlatformConfiguration.Option).LastOrDefault();
        var comparison = PathCase.ComparisonOf(PathCase.In(fileSystem, tree));
        IEnumerable<string> files = named is null ? applications.Select(TestingPlatformConfiguration.Beside) : [named];

        foreach (var file in files.Select(file => Path.GetFullPath(file, start)).Distinct(StringComparer.FromComparison(comparison)).Where(fileSystem.FileExists))
        {
            try
            {
                // Each option it turns on, and what it says of it after it, as a command line would give its value.
                asked.AddRange(TestingPlatformConfiguration.Entries(TestingPlatformConfiguration.Read(fileSystem, tree, file, comparison))
                    .Where(entry => entry.On && string.Equals(entry.Section, TestingPlatformConfiguration.OptionsSection, StringComparison.OrdinalIgnoreCase))
                    .SelectMany(entry => Configured(entry, file)));
            }
            catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
            {
                throw new HarnessException(
                    refusedWith,
                    $"'{file}', the configuration of the leg's test applications, could not be read: {ex.Message.TrimEnd('.')}. No test was "
                    + "run: nothing could say what it has them write.");
            }
        }

        return asked;
    }

    /// <summary>
    /// What <paramref name="entry"/> of a configuration file of Microsoft.Testing.Platform, or a variable that gives one,
    /// asks: the option it turns on, by its name in any case as the platform reads it, and what it says of it after it, as a
    /// command line would give its value - each named by where it is.
    /// </summary>
    /// <param name="entry">The entry, of the options section (<see cref="TestingPlatformConfiguration.OptionsSection"/>).</param>
    /// <param name="where">Where it is: the file, whole, or the variable.</param>
    public static IEnumerable<AskedArgument> Configured(TestingPlatformConfiguration.Entry entry, string where)
    {
        yield return new AskedArgument($"--{entry.Name}", where, Own: false, AnyCase: true);

        if (entry.Scalar is { } value)
        {
            yield return new AskedArgument(value, where, Own: false);
        }
    }

    /// <summary>
    /// What <paramref name="arguments"/> of a <c>dotnet test</c> give it and its test applications: each of them, and in the
    /// place of one that names a response file after <c>@</c> the arguments that file holds, read as both read one
    /// (<see cref="TestingPlatformConfiguration.ResponseFileLines"/>) from where the command starts - one that is not there
    /// gives nothing, as <c>dotnet</c> refuses it before any test runs, and one the file names in turn is not read.
    /// </summary>
    /// <param name="arguments">The command's arguments, or those its applications are given.</param>
    /// <param name="fileSystem">What a response file is read through.</param>
    /// <param name="start">Where the command starts.</param>
    public static IReadOnlyList<AskedArgument> Given(IReadOnlyList<string> arguments, IFileSystem fileSystem, string start)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        ArgumentNullException.ThrowIfNull(fileSystem);

        var given = new List<AskedArgument>();
        var own = true;

        foreach (var argument in arguments)
        {
            foreach (var (text, file) in argument.Length > 1 && argument[0] == '@' && ResponseFile(argument[1..]) is { } held
                ? held.Select(line => (line, (string?)argument[1..]))
                : [(argument, null)])
            {
                own &= text != DotnetOptions.Ends;
                given.Add(new AskedArgument(text, file, own && text != DotnetOptions.Ends));
            }
        }

        return given;

        IReadOnlyList<string>? ResponseFile(string spelt)
        {
            var file = Path.GetFullPath(spelt, start);

            if (!fileSystem.FileExists(file))
            {
                return null;
            }

            using var text = new StreamReader(fileSystem.OpenRead(file), Encoding.UTF8, detectEncodingFromByteOrderMarks: true);

            return [.. TestingPlatformConfiguration.ResponseFileLines(text.ReadToEnd())];
        }
    }

    /// <summary>
    /// What a test application is handed of what <paramref name="given"/>, a <c>dotnet test</c>'s arguments as
    /// <see cref="Given"/> reads them, give MSBuild before any test starts: the value of each of
    /// <see cref="MSBuildWitness.ArgumentProperties"/> that a property option of its own names
    /// (<c>-p:TestingPlatformCommandLineArguments=...</c>, in any of its spellings, a <c>;</c> between two properties), as
    /// the arguments the application is started with are made of it - word by word, a quote around one left out, each named
    /// by the property. Read before the build, so the rule its arguments are held to applies to them first
    /// (<see cref="OneApplicationAtATime"/>); what a project or a response file MSBuild reads gives those properties, the
    /// targets file reads of MSBuild's final values as each project's tests start (<see cref="ReportsAtOnceOf"/>).
    /// </summary>
    /// <param name="given">The command's arguments, as <see cref="Given"/> reads them.</param>
    public static IReadOnlyList<AskedArgument> Handed(IReadOnlyList<AskedArgument> given)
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
                    handed.AddRange(property[(at + 1)..]
                        .Split(ValueBreaks, StringSplitOptions.RemoveEmptyEntries)
                        .Select(word => new AskedArgument(word, $"-p:{name}", Own: false)));
                }
            }
        }

        return handed;
    }

    /// <summary>
    /// <paramref name="arguments"/> of a <c>dotnet test</c> on Microsoft.Testing.Platform, with its test applications run one
    /// at a time - <see cref="ParallelApplicationsOption"/> 1, last of its own arguments - wherever any of them has xUnit v3
    /// write a report of its own (<see cref="XunitReports"/>), asked wherever it is (<paramref name="asked"/>): before
    /// <c>--</c> or after it, by the leg's args, a response file they name, or an application's configuration file, or by
    /// the harness to a shard; as they are otherwise. xUnit v3 names that report by the user, the machine and the moment its
    /// process first read the clock, to the microsecond - never by the application - in the one results directory each
    /// application of the run is given, and <c>dotnet test</c> starts them side by side: two that read the clock in the same
    /// microsecond write one file, and one of the two reports is lost, so a shard's tests read as unreported and a run's
    /// digest misses what that report said. One at a time, no two read it together. Arguments that already give the option 1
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
    /// <param name="refusedWith">What another number of applications at once is refused with: before the build, or after it.</param>
    /// <exception cref="HarnessException">They give <see cref="ParallelApplicationsOption"/> another value, or none.</exception>
    public static IReadOnlyList<string> OneApplicationAtATime(IReadOnlyList<string> arguments, IReadOnlyList<AskedArgument> asked, int refusedWith)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        ArgumentNullException.ThrowIfNull(asked);

        if (asked.FirstOrDefault(word => word.Begins(XunitReports)) is not { } report)
        {
            return arguments;
        }

        var (given, values, one) = AtATime([.. asked.Where(word => word.Own).Select(word => word.Text)]);

        if (given == 0)
        {
            return DotnetOptions.Added(arguments, ParallelApplicationsOption, "1");
        }

        if (one)
        {
            return arguments;
        }

        throw new HarnessException(
            refusedWith,
            $"The leg's dotnet test gives {ParallelApplicationsOption} {(values.Count == given ? $"'{string.Join("', '", values)}'" : "no value")} "
            + $"while its test applications write xUnit v3's own report ({report.Said}), {ReportsLost}. No test was run; give it 1, "
            + "or leave it out, and they run one at a time.");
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
    /// variable the project gives it - by the rule the run's own arguments are held to (<see cref="OneApplicationAtATime"/>):
    /// side by side, two that start in one microsecond write one file, and one report is lost. Nothing where its applications
    /// run one at a time - one alone, or given <see cref="ParallelApplicationsOption"/> 1, as that rule gives it wherever
    /// what it reads before the run asks for the report - or where the command lists tests in place of running them, or does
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

        IReadOnlyList<string> own = [.. Given(command.Arguments, fileSystem, start).Where(word => word.Own).Select(word => word.Text)];

        return own.Any(argument => DotnetOptions.Is(argument, ListTests)) || AtATime(own).One ? null
            : read ? ReportsAtOnce.Refused
            : ReportsAtOnce.Said;
    }

    /// <summary>
    /// What is said of <paramref name="asked"/>, each of which asked test applications run side by side for xUnit v3's own
    /// report where nothing read it before they started (<see cref="ReportsAtOnceOf"/>), as <paramref name="meets"/> says.
    /// Where they were to be refused: what the targets file read, MSBuild refused before any test started - said here as
    /// well, for the .NET SDK 10.0.115's <c>dotnet test</c> says only that a project's ComputeRunArguments failed, and
    /// never MSBuild's error (measured; 11.0.100 says it) - and what it could not read ran, and the results the leg reads may
    /// lack a report: each a sentence that follows another, of why the tests failed or prove nothing. Where nothing of the
    /// harness reads them: a note to follow the leg's name. <see langword="null"/> where nothing asked.
    /// </summary>
    /// <param name="asked">What asked, each as a message names it, and whether the targets file read it (<see cref="MSBuildWitness.AskedAtOnce"/>).</param>
    /// <param name="meets">How the run was to meet it.</param>
    public static string? Lost(IReadOnlyList<(string Asked, bool TargetsRead)> asked, ReportsAtOnce meets)
    {
        ArgumentNullException.ThrowIfNull(asked);

        var refuses = meets == ReportsAtOnce.Refused;
        IReadOnlyList<string> refused = [.. asked.Where(one => refuses && one.TargetsRead).Select(one => one.Asked)];
        IReadOnlyList<string> ran = [.. asked.Where(one => !refuses || !one.TargetsRead).Select(one => one.Asked)];
        var said = new List<string>();

        if (refused.Count > 0)
        {
            said.Add($"{Asks(refused)}; MSBuild refused it before any test started, as dotnet test runs them side by side: {OneAtATime}");
        }

        if (ran.Count > 0)
        {
            said.Add(refuses
                ? $"{Asks(ran)}; dotnet test ran them side by side, so the results the leg reads may lack one; {OneAtATime}"
                : $"{Asks(ran)}; dotnet test ran them side by side, so one of them may be lost. {Sentence(OneAtATime)}");
        }

        return said.Count == 0 ? null : string.Join("; and ", said);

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
    /// Microsoft.Testing.Platform an option whose name begins <c>--report-</c> and ends <c>-filename</c>, by its value -
    /// xUnit v3's and Microsoft's TRX extension's, each format's - and on VSTest a logger's <see cref="LoggerFileName"/>.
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

            if (word.Begins("--" + ReportOptionsName) && option.EndsWith("-" + ReportFileEnd, word.AnyCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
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
    /// A report that <paramref name="command"/>'s every test application would write to one file, wherever that file is named
    /// (<see cref="OneFileReports"/>), where the leg's build made several of them (<paramref name="applications"/>): each
    /// writes its own over the one before it, and one is left there. Refused where the run's results are read from that file
    /// (<paramref name="read"/>), which would then say one application's tests alone, naming the option; and said, for a note
    /// on the leg's line, where nothing of the harness reads it. Nothing where one application runs, or nothing is known of
    /// them, or where the file is named under no directory they share - with no <c>--results-directory</c>, each writes
    /// beside its own.
    /// </summary>
    /// <param name="command">The run's command.</param>
    /// <param name="invocation">The invocation it is of, merged for one operating system.</param>
    /// <param name="fileSystem">What a response file and a configuration file are read through.</param>
    /// <param name="start">Where the command starts.</param>
    /// <param name="tree">The tree of the leg whose tests these are, whole.</param>
    /// <param name="applications">The test applications the leg's build made, whole.</param>
    /// <param name="host">What the leg's host gives it, beneath the command's own environment.</param>
    /// <param name="read">Whether the run's results are read from a file, whole.</param>
    /// <param name="refusedWith">What it is refused with.</param>
    /// <returns>What a note on the leg's line says, to follow its name; null where there is nothing to say.</returns>
    /// <exception cref="HarnessException">The run's results are read from that file.</exception>
    public static string? OneReportFile(
        TestCommand command,
        ResolvedTestInvocation invocation,
        IFileSystem fileSystem,
        string start,
        string tree,
        IReadOnlyList<string> applications,
        IReadOnlyDictionary<string, string> host,
        Func<string, bool> read,
        int refusedWith)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(invocation);
        ArgumentNullException.ThrowIfNull(applications);
        ArgumentNullException.ThrowIfNull(read);

        if (applications.Count < 2 || !invocation.RunsTestsOf(DotnetAdapter.ProgramName))
        {
            return null;
        }

        var asked = Asked(command.Arguments, fileSystem, start, tree, applications, TestInvocationResolver.EnvironmentFor(host, command.Environment), refusedWith);
        var directory = ResultsDirectoryOf([.. asked.Where(word => word.Own).Select(word => word.Text)], start);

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

            return $"its {written}: one of them is left there. {Sentence(OwnReportFiles)}";
        }

        return null;
    }

    /// <summary>
    /// Where the test applications that <paramref name="command"/>, a process of <c>dotnet test</c>, starts write their
    /// reports, as its own arguments say it (<see cref="Given"/>, before any <c>--</c>): under the last
    /// <see cref="DotnetOptions.ResultsDirectory"/> they give, whole from where it starts. Read before it starts, for what is
    /// said of what their projects name after it ran (<see cref="OneReportFileHanded"/>). <see langword="null"/> where it
    /// lists tests (<see cref="ListTests"/>), which runs none and writes no report of a run.
    /// </summary>
    /// <param name="command">The process's command.</param>
    /// <param name="fileSystem">What a response file is read through.</param>
    /// <param name="start">Where it starts.</param>
    public static TestReports? ReportsOf(TestCommand command, IFileSystem fileSystem, string start)
    {
        ArgumentNullException.ThrowIfNull(command);

        IReadOnlyList<string> own = [.. Given(command.Arguments, fileSystem, start).Where(word => word.Own).Select(word => word.Text)];

        return own.Any(argument => DotnetOptions.Is(argument, ListTests)) ? null : new TestReports(ResultsDirectoryOf(own, start));
    }

    /// <summary>
    /// A report the projects of a run's test applications name one file for, by what MSBuild hands each application as the
    /// targets file said it as the tests started (<see cref="MSBuildWitness.ReportsHanded"/>), which several of them then
    /// write, each over the one before it, so one is left there: held after the run to the rule a file the leg's args name
    /// is held to before it (<see cref="OneReportFile"/>). Each option is read where it is asked (<see cref="OneFileReports"/>),
    /// and its file placed as one the leg's args name: under the directory the process gave the application, or else the
    /// one its project's own arguments give it, from where it starts; a whole name where it is; and nowhere where no
    /// directory is given, each application then writing under its own. Of one application, nothing, whatever names the
    /// file - each framework a project is built for is an application of its own. Where the leg's results are read from it
    /// (<paramref name="read"/>), they say one application's tests alone: why the tests prove nothing, naming each project,
    /// the property and the file. Where nothing of the harness reads it, a note on the leg's line.
    /// </summary>
    /// <param name="runs">The test applications each process of the leg's tests started, with what their projects handed them.</param>
    /// <param name="read">Whether the leg's results are read from a file, whole.</param>
    /// <param name="paths">How paths compare where the leg's build is.</param>
    /// <returns>
    /// Why the tests prove nothing, a clause to follow another; and what a note says, to follow the leg's name - each
    /// <see langword="null"/> where there is nothing to say.
    /// </returns>
    public static (string? Unproved, string? Note) OneReportFileHanded(
        IReadOnlyList<IReadOnlyList<HandedApplication>> runs,
        Func<string, bool> read,
        StringComparer paths)
    {
        ArgumentNullException.ThrowIfNull(runs);
        ArgumentNullException.ThrowIfNull(read);

        var unproved = new List<string>();
        var left = new List<string>();

        foreach (var run in runs)
        {
            var written = new Dictionary<string, (HashSet<string> Applications, SortedSet<string> Said)>(paths);

            foreach (var application in run)
            {
                var directory = application.Directory
                    ?? ResultsDirectoryOf([.. application.Handed.SelectMany(handed => handed.Asked).Select(word => word.Text)], application.Start);

                foreach (var (of, asked) in application.Handed)
                {
                    foreach (var (option, name, said) in OneFileReports(asked))
                    {
                        if (Placed(name, directory) is not { } file)
                        {
                            continue;
                        }

                        if (!written.TryGetValue(file, out var writing))
                        {
                            written[file] = writing = (new HashSet<string>(paths), new SortedSet<string>(StringComparer.Ordinal));
                        }

                        writing.Applications.Add(application.Application);
                        writing.Said.Add(option.In is null ? $"{said} in {of}" : $"{said}, which {of} names");
                    }
                }
            }

            foreach (var (file, (applications, said)) in written.Where(one => one.Value.Applications.Count > 1).OrderBy(one => one.Key, StringComparer.Ordinal))
            {
                var each = $"{applications.Count} test applications each wrote their report to '{file}', as {Names.All([.. said])} "
                    + $"{(said.Count == 1 ? "names" : "name")} it, over the one before it";

                if (read(file))
                {
                    unproved.Add($"{each}, and the leg's results are read from that file, which says one application's tests alone; {OwnReportFiles}");
                }
                else
                {
                    left.Add($"its {each}: one of them is left there");
                }
            }
        }

        return (
            unproved.Count == 0 ? null : string.Join("; and ", unproved.Distinct(StringComparer.Ordinal)),
            left.Count == 0 ? null : $"{string.Join("; and ", left.Distinct(StringComparer.Ordinal))}. {Sentence(OwnReportFiles)}");
    }

    /// <summary><paramref name="clause"/> as a sentence of its own: its first letter a capital, and a full stop after it.</summary>
    /// <param name="clause">A clause, which follows another where it is not a sentence.</param>
    public static string Sentence(string clause)
    {
        ArgumentException.ThrowIfNullOrEmpty(clause);

        return $"{char.ToUpperInvariant(clause[0])}{clause[1..]}.";
    }

    /// <summary>The last <see cref="DotnetOptions.ResultsDirectory"/> <paramref name="arguments"/> give, whole from <paramref name="start"/>; null where they give none.</summary>
    private static string? ResultsDirectoryOf(IReadOnlyList<string> arguments, string start)
        => DotnetOptions.Values(arguments, DotnetOptions.ResultsDirectory).LastOrDefault() is { Length: > 0 } directory ? SpeltPath.Whole(directory, start) : null;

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
/// <param name="Text">The argument, as it is read: an option a configuration file turns on by its name, two dashes before it.</param>
/// <param name="In">The file it is in - a response file as the command names it, an application's configuration file whole - or <see langword="null"/> where it is one of the command's own.</param>
/// <param name="Own">Whether it is <c>dotnet test</c>'s own: before any <c>--</c>, and of no application's configuration file.</param>
/// <param name="AnyCase">Whether its name is read in any case, as the platform reads a configuration file's.</param>
internal sealed record AskedArgument(string Text, string? In, bool Own, bool AnyCase = false)
{
    /// <summary>The argument as a message names it, with the file it is in.</summary>
    public string Said => In is null ? $"'{Text}'" : $"'{Text}' in '{In}'";

    /// <summary>Whether it begins with <paramref name="start"/>, as what reads it reads its name.</summary>
    /// <param name="start">What an option's name begins with, its dashes among it.</param>
    public bool Begins(string start) => Text.StartsWith(start, AnyCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
}

/// <summary>Where the test applications one process of <c>dotnet test</c> starts write their reports (<see cref="DotnetTest.ReportsOf"/>).</summary>
/// <param name="Directory">The results directory its own arguments give them, whole; <see langword="null"/> where they give none, and each writes under its own.</param>
internal sealed record TestReports(string? Directory);

/// <summary>
/// A test application one process of <c>dotnet test</c> started, with what its project handed it, as the targets file said
/// it as the tests started (<see cref="MSBuildWitness.ReportsHanded"/>): what can name where a report is written.
/// </summary>
/// <param name="Application">The application, whole.</param>
/// <param name="Directory">Where the process had it write its results (<see cref="TestReports.Directory"/>); <see langword="null"/> where it said nowhere.</param>
/// <param name="Start">Where it starts, whole, which a directory its project names is read from.</param>
/// <param name="Handed">
/// What each property that hands it its arguments gave it: the property as a message names it, and each argument it gave,
/// with the file it is in - a response file it names, or a configuration file - as the application reads it.
/// </param>
internal sealed record HandedApplication(string Application, string? Directory, string Start, IReadOnlyList<(string Of, IReadOnlyList<AskedArgument> Asked)> Handed);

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
