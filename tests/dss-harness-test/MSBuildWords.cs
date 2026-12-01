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
        string gives = "")
    {
        Directory.CreateDirectory(directory);
        File.WriteAllText(
            Path.Combine(directory, $"{Interlocked.Increment(ref _said)}.txt"),
            $"tests {(tests ? "true" : "false")}\r\nframework {framework}\r\nproject {project}\r\npath {output}\r\n"
            + $"objects {objects}\r\ncommand {command}\r\nnames {names}\r\ndesigner {designer}\r\nsets {sets}\r\ngives {gives}\r\n");
    }
}
