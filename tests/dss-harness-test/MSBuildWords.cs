using DssHarness.Core.Build;

namespace DssHarness.Tests;

/// <summary>What MSBuild says of a leg's build and its tests, written where and as its targets file has it written.</summary>
internal static class MSBuildWords
{
    private static int _said;

    /// <summary>Where <paramref name="argument"/>, which has MSBuild say something, has it say it.</summary>
    /// <param name="buildDirectory">The leg's build directory.</param>
    /// <param name="argument">The argument a build or <c>dotnet test</c> is given.</param>
    public static string In(string buildDirectory, string argument)
        => Path.GetFullPath(argument[(argument.IndexOf('=', StringComparison.Ordinal) + 1)..], Path.Combine(buildDirectory, MSBuildWitness.DirectoryName));

    /// <summary>Says one project, as it was built or is about to be tested.</summary>
    /// <param name="directory">Where it is said (<see cref="In"/>).</param>
    /// <param name="project">The project's file, whole.</param>
    /// <param name="output">What a build of it makes, whole; empty where it makes nothing.</param>
    /// <param name="tests">Whether it is a test project.</param>
    /// <param name="framework">The framework it was built for.</param>
    /// <param name="objects">The directory its compiler's own files are in, as its project says it; empty where none is.</param>
    /// <param name="command">What <c>dotnet test</c> starts to run it; empty where it loads what was built.</param>
    /// <param name="names">Whether that is started with arguments that name what was built, as MSBuild says it.</param>
    /// <param name="designer">The directory it keeps its settings in, as its project says it.</param>
    /// <param name="sets">The properties that can leave its tests out and that no command line gives, a space between two.</param>
    /// <param name="gives">The properties that can, and that one gives, a space between two.</param>
    /// <param name="platform">Whether its tests run on Microsoft.Testing.Platform: <c>true</c>, or empty.</param>
    /// <param name="settings">The run settings file VSTest is given, as it is given it; empty where none is.</param>
    /// <param name="hash">What that file held as the tests were about to run, hashed; empty where it was not there.</param>
    /// <param name="config">What its test application's configuration file held then, hashed; empty where it was not there.</param>
    /// <param name="variables">The names of the variables a project gives its test application, a space between two.</param>
    /// <param name="options">What TestingPlatformCommandLineArguments gives it, option by option, as MSBuild says it.</param>
    /// <param name="starts">What StartArguments gives it, so.</param>
    /// <param name="runs">What else of RunArguments it is started with, so.</param>
    /// <param name="base">Where a file those name by a path that is not whole is read from; empty where that is not known.</param>
    /// <param name="named">Each file those name that was there, as a hash and then its path, a <c>|</c> between two.</param>
    /// <param name="cli">The run settings VSTest is given on its command line, setting by setting, as MSBuild says them.</param>
    /// <param name="reports">The properties whose final value asks the application for xUnit v3's own report, a space between two.</param>
    /// <param name="start">
    /// Where dotnet test starts its application, whole, as its RunWorkingDirectory says it: empty where it names none;
    /// <see langword="null"/> for a record an older harness wrote, which has no such line.
    /// </param>
    /// <param name="calibration">
    /// MSBuild's version and its digest of the calibration text, a space between the two, as the line after
    /// <paramref name="start"/> says them; <see langword="null"/> for a record that has no such line, as one an older harness
    /// wrote, whose digests are then not believed.
    /// </param>
    /// <param name="shown">
    /// Each file a value names that the record shows by its path, as a digest, then '=' and the path, each after a '|', as
    /// the line after <paramref name="calibration"/> says them; <see langword="null"/> for a record that has no such line.
    /// </param>
    /// <param name="hooks">
    /// What its build registers with Microsoft.Testing.Platform, as the line after <paramref name="shown"/> says it: which
    /// entry point registers them, <c>generated</c> or <c>own</c>, and after <c>generated</c> each type it registers, a space
    /// between two; empty where it is not on the platform; <see langword="null"/> for a record that has no such line.
    /// </param>
    /// <param name="built">
    /// What its build said as it ended, in the three lines after <paramref name="hooks"/>: what it registers, as
    /// <paramref name="hooks"/> says it; the names of the variables its project gives it; and the arguments its project gives
    /// it, as MSBuild says them - a <c>|</c> between two; <see langword="null"/> for a record that has
    /// no such lines.
    /// </param>
    /// <param name="main">The assembly its build put in place; <see langword="null"/> for a record that has no such line. Read only where every line before it is there.</param>
    public static void Say(
        string directory,
        string project,
        string output,
        bool tests = true,
        string framework = "net10.0",
        string objects = "",
        string command = "",
        string names = "",
        string designer = "",
        string sets = "",
        string gives = "",
        string platform = "",
        string settings = "",
        string hash = "",
        string config = "",
        string variables = "",
        string options = "",
        string starts = "",
        string runs = "",
        string @base = "",
        string named = "",
        string cli = "",
        string reports = "",
        string? start = "",
        string? calibration = null,
        string? shown = null,
        string? hooks = null,
        string? built = null,
        string? main = null)
    {
        Directory.CreateDirectory(directory);
        File.WriteAllText(
            Path.Combine(directory, $"{Interlocked.Increment(ref _said)}.txt"),
            $"tests {(tests ? "true" : "false")}\r\nframework {framework}\r\nproject {project}\r\npath {output}\r\n"
            + $"objects {objects}\r\ncommand {command}\r\nnames {names}\r\ndesigner {designer}\r\nsets {sets}\r\ngives {gives}\r\n"
            + $"platform {platform}\r\nsettings {settings}\r\nhash {hash}\r\nconfig {config}\r\nvariables {variables}\r\n"
            + $"options {options}\r\nstarts {starts}\r\nruns {runs}\r\nbase {@base}\r\nnamed {named}\r\ncli {cli}\r\nreports {reports}\r\n"
            + (start is null ? string.Empty : $"start {start}\r\n")
            + (calibration is null ? string.Empty : $"calibration {calibration}\r\n")
            + (shown is null ? string.Empty : $"shown {shown}\r\n")
            + (hooks is null ? string.Empty : $"hooks {hooks}\r\n")
            + (built?.Split('|') is not [var builtHooks, var builtVariables, var builtOptions] ? string.Empty
                : $"built-hooks {builtHooks}\r\nbuilt-variables {builtVariables}\r\nbuilt-options {builtOptions}\r\n")
            + (main is null ? string.Empty : $"built-main {main}\r\n"));
    }

    /// <summary>Says <c>dotnet test</c> entered the target that runs a project's tests, as the targets file has it say so.</summary>
    /// <param name="directory">Where it is said (<see cref="In"/>).</param>
    /// <param name="project">The project's file, whole.</param>
    /// <param name="framework">The framework it is tested for.</param>
    public static void Enter(string directory, string project, string framework)
    {
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, $"{Interlocked.Increment(ref _said)}.entered"), $"project {project}\r\nframework {framework}\r\n");
    }
}
