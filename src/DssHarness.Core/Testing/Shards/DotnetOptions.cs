using DssHarness.Core.Platform;
using DssHarness.Core.Results;

namespace DssHarness.Core.Testing.Shards;

/// <summary>
/// How the .NET runners' command lines are read and added to: an option's value is the next argument, or stands in the
/// option's own after <c>=</c> or <c>:</c>, and what <c>dotnet test</c> keeps for itself ends at a lone <c>--</c>.
/// </summary>
internal static class DotnetOptions
{
    /// <summary>What ends <c>dotnet test</c>'s own arguments.</summary>
    public const string Ends = "--";

    /// <summary>The name of the option that says where results are written, without its dashes.</summary>
    public const string ResultsDirectoryName = "results-directory";

    /// <summary>The option that says where results are written.</summary>
    public const string ResultsDirectory = "--" + ResultsDirectoryName;

    /// <summary>The name of the option by which a test application of Microsoft.Testing.Platform reads its configuration file (<see cref="TestingPlatformConfiguration.Option"/>), without its dashes.</summary>
    public const string ConfigFileName = "config-file";

    /// <summary>The name of the option by which such an application reads its run settings file, without its dashes.</summary>
    public const string SettingsName = "settings";

    /// <summary>
    /// The names of the options by which such an application reads a file: the one list of them, so one added here is
    /// digested, hashed and held to by all that reads what an application is given (<see cref="Build.MSBuildWitness"/>, <see cref="DotnetTest"/>).
    /// </summary>
    public static IReadOnlyList<string> FileNames { get; } = [ConfigFileName, SettingsName];

    /// <summary><see cref="FileNames"/> as a pattern matches one of them: no character of theirs is one a pattern reads as its own.</summary>
    public static string FileNamesPattern { get; } = string.Join('|', FileNames);

    /// <summary>The names of the options whose value is a path such an application reads from where it starts: where it writes its results, and each file it reads.</summary>
    public static IReadOnlyList<string> ReadFromTheStart { get; } = [ResultsDirectoryName, .. FileNames];

    /// <summary>The option that counts every test a run is expected to run.</summary>
    public const string MinimumExpected = "--minimum-expected-tests";

    /// <summary>Why a <c>dotnet test</c> that builds cannot run in shards, to end a sentence that names the leg's tests.</summary>
    public const string Builds = "its dotnet test builds before it tests, and each shard would build beside the others: give it "
        + DotnetTest.NoBuild + ", as every invocation that tests the leg's build is";

    /// <summary>The arguments <c>dotnet test</c> keeps for itself, and those after <c>--</c>.</summary>
    /// <param name="arguments">Its arguments.</param>
    public static (IReadOnlyList<string> Own, IReadOnlyList<string> After) Parts(IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);

        IReadOnlyList<string> own = [.. arguments.TakeWhile(argument => argument != Ends)];

        return (own, [.. arguments.Skip(own.Count + 1)]);
    }

    /// <summary>
    /// <paramref name="command"/> saying what it says in English, whatever the machine's language: for what is read of a
    /// command, which the .NET SDK, VSTest and the testing platform each translate. Never for a run of tests, whose
    /// language is the leg's.
    /// </summary>
    /// <param name="command">A command that runs no test.</param>
    public static TestCommand InEnglish(TestCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);

        return command with { Environment = new EnvironmentVariables(command.Environment) { ["DOTNET_CLI_UI_LANGUAGE"] = "en" } };
    }

    /// <summary>Whether <paramref name="argument"/> is one of <paramref name="spellings"/>, alone or with its value in it.</summary>
    /// <param name="argument">The argument.</param>
    /// <param name="spellings">Every spelling of an option.</param>
    public static bool Is(string argument, params IReadOnlyList<string> spellings) => spellings.Any(spelling => ValueIn(argument, spelling) is not null);

    /// <summary>Every value <paramref name="arguments"/> give an option.</summary>
    /// <param name="arguments">The arguments.</param>
    /// <param name="spellings">Every spelling of it.</param>
    public static IReadOnlyList<string> Values(IReadOnlyList<string> arguments, params IReadOnlyList<string> spellings) => Read(arguments, spellings).Values;

    /// <summary><paramref name="arguments"/> without an option and its values.</summary>
    /// <param name="arguments">The arguments.</param>
    /// <param name="spellings">Every spelling of it.</param>
    public static IReadOnlyList<string> Without(IReadOnlyList<string> arguments, params IReadOnlyList<string> spellings) => Read(arguments, spellings).Others;

    /// <summary>
    /// Refuses a TRX of one name where several assemblies would each write theirs over the one before it, naming the option
    /// that names it.
    /// </summary>
    /// <param name="named">The file the command names, where it does, with the option that names it as a message says it (<see cref="DotnetTest.OneFileReports"/>).</param>
    /// <param name="assemblies">How many assemblies there are.</param>
    /// <exception cref="HarnessException">Several would write to the one file.</exception>
    public static void RefuseOneReportOf((string Name, string Said)? named, int assemblies)
    {
        if (named is { } one && assemblies > 1)
        {
            throw new HarnessException(
                HarnessExit.CommandFailed,
                $"The leg's tests are in {assemblies} assemblies, and its args have each write its TRX to '{one.Name}', as {one.Said} names it, "
                + $"over the one before it, so nothing would say which tests a shard ran. No test was run. {DotnetTest.Sentence(DotnetTest.OwnReportFiles)}");
        }
    }

    /// <summary>The names a .NET result's test may be listed by: its class and method, and its name alone, which may hold both.</summary>
    /// <param name="test">The result's test.</param>
    public static IEnumerable<string> ListedAs(ReportedTest test)
    {
        ArgumentNullException.ThrowIfNull(test);

        return test.Class is null ? [test.Name] : [test.Full, test.Name];
    }

    private static (IReadOnlyList<string> Values, IReadOnlyList<string> Others) Read(IReadOnlyList<string> arguments, IReadOnlyList<string> spellings)
    {
        var values = new List<string>();
        var others = new List<string>();

        for (var at = 0; at < arguments.Count; at++)
        {
            if (spellings.Contains(arguments[at], StringComparer.Ordinal))
            {
                if (++at < arguments.Count)
                {
                    values.Add(arguments[at]);
                }
            }
            else if (spellings.Select(spelling => ValueIn(arguments[at], spelling)).FirstOrDefault(value => value is not null) is { } value)
            {
                values.Add(value);
            }
            else
            {
                others.Add(arguments[at]);
            }
        }

        return (values, others);
    }

    /// <summary>The value <paramref name="argument"/> holds where it is the option <paramref name="spelling"/> - empty where it holds none - or null where it is not.</summary>
    private static string? ValueIn(string argument, string spelling)
        => string.Equals(argument, spelling, StringComparison.Ordinal) ? string.Empty
            : argument.Length > spelling.Length && argument.StartsWith(spelling, StringComparison.Ordinal) && argument[spelling.Length] is '=' or ':'
                ? argument[(spelling.Length + 1)..]
                : null;
}
