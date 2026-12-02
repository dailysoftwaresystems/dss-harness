using System.Globalization;
using System.Text;
using System.Text.Json;
using DssHarness.Core.Build;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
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
    /// What every option of xUnit v3's own reports begins with: <c>--report-xunit-trx</c>, each other format's, and those
    /// that name their files.
    /// </summary>
    public const string XunitReports = "--report-xunit-";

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
    /// <paramref name="arguments"/> give (<see cref="Given"/>); then each option a variable they start with turns on, by its
    /// name in any case, as the platform reads its variables as its configuration (<see cref="TestingPlatformConfiguration.OptionOf"/>);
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

        var asked = new List<AskedArgument>(Given(arguments, fileSystem, start));

        // Each option a variable turns on, and what it says of it, as a configuration file's entry is read: in one order.
        foreach (var (name, value) in variables.OrderBy(variable => variable.Key, StringComparer.Ordinal))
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

        // Each option, and what it says of it after it, as a command line would give its value - named by where it is: the
        // file, or the variable.
        static IEnumerable<AskedArgument> Configured(TestingPlatformConfiguration.Entry entry, string where)
        {
            yield return new AskedArgument($"--{entry.Name}", where, Own: false, AnyCase: true);

            if (entry.Scalar is { } value)
            {
                yield return new AskedArgument(value, where, Own: false);
            }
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

        IReadOnlyList<string> own = [.. asked.Where(word => word.Own).Select(word => word.Text)];
        var given = own.Count(argument => DotnetOptions.Is(argument, ParallelApplicationsOption));

        if (given == 0)
        {
            return DotnetOptions.Added(arguments, ParallelApplicationsOption, "1");
        }

        var values = DotnetOptions.Values(own, ParallelApplicationsOption);

        if (values.Count == given && values.All(value => int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var count) && count == 1))
        {
            return arguments;
        }

        throw new HarnessException(
            refusedWith,
            $"The leg's dotnet test gives {ParallelApplicationsOption} {(values.Count == given ? $"'{string.Join("', '", values)}'" : "no value")} "
            + $"while its test applications write xUnit v3's own report ({report.Said}), which xUnit v3 names by the microsecond "
            + "each application started in, in the one results directory they share: two started together write one file, and "
            + "the report of one of them is lost. No test was run; give it 1, or leave it out, and they run one at a time.");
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

            if (word.Begins("--report-") && option.EndsWith("-filename", word.AnyCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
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
        var directory = DotnetOptions.Values([.. asked.Where(word => word.Own).Select(word => word.Text)], DotnetOptions.ResultsDirectory).LastOrDefault();

        foreach (var (_, name, said) in OneFileReports(asked))
        {
            var file = Path.IsPathFullyQualified(name) ? name : directory is null ? null : Path.GetFullPath(name, Path.GetFullPath(directory, start));

            if (file is null)
            {
                continue;
            }

            var written = $"{applications.Count} test applications each write their report to '{name}', as {said} names it, over the one before it";

            if (read(file))
            {
                throw new HarnessException(
                    refusedWith,
                    $"The leg's {written}, and its results are read from that file, which would say one application's tests alone. "
                    + "No test was run. Leave the file's name out, and each writes one of its own.");
            }

            return $"its {written}: one of them is left there. Leave the file's name out, and each writes one of its own.";
        }

        return null;
    }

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
