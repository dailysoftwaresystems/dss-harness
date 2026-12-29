namespace DssHarness.Core.Processes;

/// <summary>
/// What a <c>dotnet</c> started inside Windows' process container (<see cref="MxcProcessContainer"/>) is started with, so it
/// restores, builds and tests there. No program in the container opens a named pipe whose access list names its user alone,
/// not even one another program of the same container made - and each of the build tool's nodes, its server and the
/// compiler's server is reached through one. So a build there is one process: its projects one after another. Only there:
/// everywhere else a build starts its nodes and its servers as ever.
/// </summary>
/// <remarks>Measured with the .NET SDK 11.0.101 and MXC 1.3.0 on 2026-12-28.</remarks>
public static class DotnetInContainer
{
    /// <summary>
    /// The argument that keeps the build tool to its own process. Given no node to reach, it builds every project itself; a
    /// node it starts and cannot reach is no error it says - the build ends 1 with no error and no warning.
    /// </summary>
    public const string OneNode = "-m:1";

    /// <summary>
    /// The variables: without the first no command of dotnet's starts, for its telemetry opens a key of the user's registry
    /// to write, which the container refuses, and the refusal ends the command; without the others each build starts a server
    /// it cannot reach, waits for it, and does the work itself.
    /// </summary>
    public static IReadOnlyDictionary<string, string> Settings { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1",
        ["DOTNET_CLI_USE_MSBUILD_SERVER"] = "0",
        ["UseSharedCompilation"] = "false",
    };

    /// <summary>The commands of dotnet's that hand their arguments to the build tool.</summary>
    private static readonly string[] Building = ["build", "clean", "msbuild", "pack", "publish", "restore", "test"];

    /// <summary>
    /// <paramref name="arguments"/> of <paramref name="program"/> with <see cref="OneNode"/> last among dotnet's own - before a
    /// <c>--</c>, whose rest is a program's - so it goes over a count given before it; as they are for any other program, for a
    /// command that runs no build tool, for a test of files already built, which it would be handed to, and for a file-based
    /// app (<c>restore app.cs</c>): dotnet builds that itself, in its own process and with one node, and takes the file for an app
    /// only where it knows every other word - given this one, it hands the C# to the build tool as a project (MSB4025).
    /// </summary>
    /// <param name="program">The program, by its path.</param>
    /// <param name="arguments">Its arguments.</param>
    public static IReadOnlyList<string> Arguments(string program, IReadOnlyList<string> arguments)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(program);
        ArgumentNullException.ThrowIfNull(arguments);

        if (!ProgramTable.IsNamed(Path.GetFileName(program), "dotnet"))
        {
            return arguments;
        }

        var own = arguments.TakeWhile(argument => argument != "--").ToList();
        var at = own.FindIndex(argument => !argument.StartsWith('-'));

        if (at < 0 || !Building.Contains(own[at], StringComparer.Ordinal) || (own[at] == "test" ? own.Where((argument, word) => word > at && own[word - 1] != "--filter").Any(BuiltFile) : own.Where((argument, word) => word > at && !IsProperty(argument, own[word - 1])).Any(argument => argument.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))))
        {
            return arguments;
        }

        return [.. own, OneNode, .. arguments.Skip(own.Count)];

        // What a property is set to may end as an app's file does (-p Page=a.cs).
        static bool IsProperty(string argument, string before)
            => argument.StartsWith('-') || (before.StartsWith('-') && argument.Contains('='));

        // A filter's word may end so too, and names no file.
        static bool BuiltFile(string argument)
            => !argument.StartsWith('-') && Path.GetExtension(argument).ToLowerInvariant() is ".dll" or ".exe";
    }
}
