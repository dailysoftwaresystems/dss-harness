using System.IO.Enumeration;

namespace DssHarness.Core.Build;

/// <summary>
/// Which variables of the environment a build starts in choose what it makes, beside those the configuration sets, which
/// all do: those its build system, its compilers and its linkers are documented to read, and those the tree's own files
/// name. What a build system found or made by one it does not find or make again when that is another. Every other
/// variable is none of it, for many differ from one terminal to the next; and neither is <c>PATH</c>, nor where a program
/// keeps its temporary files.
/// </summary>
/// <param name="read">The ones documented, each a name that may hold <c>*</c> for any characters.</param>
/// <param name="passedOver">Those of them, and of what the tree's files name, that choose nothing.</param>
internal sealed class BuildVariables(string[] read, string[] passedOver)
{
    /// <summary>The variables that differ between two builds alike, and choose nothing of either, those this tool says where a command runs in among them.</summary>
    private static readonly string[] Never = ["PATH", "TMP", "TEMP", "TMPDIR", .. Execution.WhereItRuns.Variables];

    /// <summary>
    /// The variables that list directories for a compiler or a linker to look in, in order. Microsoft's set each again
    /// ahead of what it held, so it holds a directory twice where its environment is set up in one already set up, and
    /// that says no more than once.
    /// </summary>
    private static readonly string[] Directories = ["INCLUDE", "EXTERNAL_INCLUDE", "LIB", "LIBPATH"];

    /// <summary>The variables <paramref name="sees"/> holds that choose what a build makes, each with what it says.</summary>
    /// <param name="sees">The environment the build starts in.</param>
    /// <param name="named">Whether the tree's files read a variable, by its name in any case.</param>
    public IEnumerable<KeyValuePair<string, string>> Of(IEnumerable<KeyValuePair<string, string?>> sees, Func<string, bool> named)
    {
        ArgumentNullException.ThrowIfNull(sees);
        ArgumentNullException.ThrowIfNull(named);

        return sees
            .Where(pair => !Among(Never, pair.Key) && !Among(passedOver, pair.Key) && (Among(read, pair.Key) || named(pair.Key)))
            .Select(pair => KeyValuePair.Create(pair.Key, Said(pair.Key, pair.Value ?? string.Empty)));
    }

    private static string Said(string name, string value)
        => Among(Directories, name)
            ? string.Join(Path.PathSeparator, value.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries).Distinct(StringComparer.Ordinal))
            : value;

    private static bool Among(string[] names, string name)
        => names.Any(pattern => FileSystemName.MatchesSimpleExpression(pattern, name, ignoreCase: true));
}
