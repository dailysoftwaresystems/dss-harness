using System.Text;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;

namespace DssHarness.Core.Build;

/// <summary>
/// The response files MSBuild reads with nothing on its command line naming them: the nearest <see cref="AboveName"/>, in
/// the directory of what it builds or above it, and the <see cref="BesideName"/> in that directory. What they hold is
/// arguments to the build, so they choose it as the command line does, and nothing MSBuild keeps says what they held. The
/// one beside MSBuild itself is the SDK's, which comes with none, and another SDK compiles again.
/// </summary>
/// <remarks>
/// Read as MSBuild's own source reads them, checked against the .NET SDK 10.0.115: a line starting with <c>#</c> says
/// nothing, <c>%MSBuildThisFileDirectory%</c> is the file's own directory, another <c>%NAME%</c> is that variable's value
/// where it is set and stands as written where it is not - as an escape such as <c>%3B</c> does - and an argument that
/// starts with <c>@</c> names another response file, from the directory MSBuild was started in.
/// </remarks>
internal static class MSBuildResponseFiles
{
    /// <summary>The name of the one read from the nearest directory up.</summary>
    public const string AboveName = "Directory.Build.rsp";

    /// <summary>The name of the one read from beside what is built.</summary>
    public const string BesideName = "MSBuild.rsp";

    private const string OwnDirectory = "%MSBuildThisFileDirectory%";

    /// <summary>
    /// What each response file gives a build of <paramref name="built"/>, by a sentence's name for it, which never says
    /// where it is: one the same wherever it stands gives the same. <see langword="null"/> where that cannot be told, as it
    /// or a file it names cannot be read; and no entry where there is no such file.
    /// </summary>
    /// <param name="fileSystem">Reads them.</param>
    /// <param name="built">What is built, whole: a project or a solution, or a directory that holds one.</param>
    /// <param name="startedIn">The directory the build starts in, whole.</param>
    /// <param name="variable">The value a variable has for the build, or null where it has none.</param>
    public static IReadOnlyDictionary<string, string?> Given(
        IFileSystem fileSystem,
        string built,
        string startedIn,
        Func<string, string?> variable)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentException.ThrowIfNullOrWhiteSpace(built);
        ArgumentException.ThrowIfNullOrWhiteSpace(startedIn);
        ArgumentNullException.ThrowIfNull(variable);

        var directory = fileSystem.DirectoryExists(built) ? built : Path.GetDirectoryName(built);
        var given = new Dictionary<string, string?>(StringComparer.Ordinal);
        var read = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        for (var above = directory; !string.IsNullOrEmpty(above); above = Path.GetDirectoryName(above))
        {
            if (fileSystem.FileExists(Path.Combine(above, AboveName)))
            {
                Read(Path.Combine(above, AboveName), AboveName);

                break;
            }
        }

        if (!string.IsNullOrEmpty(directory) && fileSystem.FileExists(Path.Combine(directory, BesideName)))
        {
            Read(Path.Combine(directory, BesideName), BesideName);
        }

        return given;

        void Read(string file, string name)
        {
            var says = new StringBuilder();

            given[$"its {name}"] = Gather(file, says) ? says.ToString() : null;
        }

        // What each says is where the one that names it does, after the line that does: one at a time, the last one named
        // first, however many lead on to another.
        bool Gather(string file, StringBuilder says)
        {
            var waiting = new Stack<IEnumerator<string>>([Named([file])]);

            while (waiting.TryPeek(out var names))
            {
                if (!names.MoveNext())
                {
                    waiting.Pop();
                }
                else if (Lines(names.Current) is { } lines)
                {
                    waiting.Push(Named(lines.SelectMany(line =>
                    {
                        says.Append(line).Append('\n');

                        return FilesIn(line);
                    })));
                }
                else
                {
                    return false;
                }
            }

            return true;

            static IEnumerator<string> Named(IEnumerable<string> names) => names.GetEnumerator();
        }

        // What a file says, each line as MSBuild reads it; null where it cannot be told.
        IEnumerable<string>? Lines(string file)
        {
            // MSBuild reads none of them twice: it ends the build, which cannot be told from one it reads once.
            if (SpeltPath.Whole(file, startedIn) is not { } whole || !read.Add(whole))
            {
                return null;
            }

            try
            {
                return fileSystem.ReadAllText(whole).ReplaceLineEndings("\n").Split('\n')
                    .Select(line => line.TrimStart())
                    .Where(line => !line.StartsWith('#'))
                    .Select(line => Expanded(
                        line.Replace(OwnDirectory, Path.GetDirectoryName(whole) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase),
                        variable));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return null;
            }
        }
    }

    /// <summary>
    /// <paramref name="line"/> with each <c>%NAME%</c> that has a value replaced by it, as
    /// <see cref="Environment.ExpandEnvironmentVariables"/> replaces them: where one has none, its second <c>%</c> can
    /// start the next.
    /// </summary>
    private static string Expanded(string line, Func<string, string?> variable)
    {
        var expanded = new StringBuilder();
        var from = 0;

        while (from < line.Length && line.IndexOf('%', from + 1) is var next and >= 0)
        {
            if (line[from] == '%' && variable(line[(from + 1)..next]) is { } value)
            {
                expanded.Append(value);
                from = next + 1;
            }
            else
            {
                expanded.Append(line, from, next - from);
                from = next;
            }
        }

        return expanded.Append(line, from, line.Length - from).ToString();
    }

    /// <summary>The response files <paramref name="line"/> names: each argument that starts with <c>@</c>, white space in quotes being part of one.</summary>
    private static IEnumerable<string> FilesIn(string line)
    {
        var argument = new StringBuilder();
        var quoted = false;

        foreach (var character in line.Append(' '))
        {
            if (character == '"')
            {
                quoted = !quoted;
            }
            else if (char.IsWhiteSpace(character) && !quoted)
            {
                if (argument.Length > 1 && argument[0] == '@')
                {
                    yield return argument.ToString(1, argument.Length - 1).Replace('\\', Path.DirectorySeparatorChar);
                }

                argument.Clear();
            }
            else
            {
                argument.Append(character);
            }
        }

        // A quote that nothing closes holds the rest of the line.
        if (quoted && argument.Length > 1 && argument[0] == '@')
        {
            yield return argument.ToString(1, argument.Length - 1).TrimEnd().Replace('\\', Path.DirectorySeparatorChar);
        }
    }
}
