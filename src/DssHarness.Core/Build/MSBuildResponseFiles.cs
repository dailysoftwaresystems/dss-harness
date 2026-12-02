using System.Text;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;

namespace DssHarness.Core.Build;

/// <summary>
/// The response files MSBuild reads: the nearest <see cref="AboveName"/>, in the directory of what it builds or above it,
/// the <see cref="BesideName"/> in that directory, and each one its command line names; and, of each, the files its lines
/// name. What they hold is arguments to MSBuild, so they choose the build or the tests as the command line does, and
/// nothing MSBuild keeps says what they held. The one beside MSBuild itself is the SDK's, which comes with none, and
/// another SDK compiles again. One walk reads them (<see cref="Files"/>), for a build's <see cref="Given"/> and for the
/// witness of a leg's tests.
/// </summary>
/// <remarks>
/// <para>
/// Read as MSBuild's own source reads them, checked against the .NET SDK 10.0.115, and measured with the .NET SDKs 10.0.115
/// and 11.0.100, with <c>dotnet msbuild</c> and with <c>dotnet test</c> on VSTest and on Microsoft.Testing.Platform:
/// <see cref="AboveName"/> is read from the directory of what is built up, the nearest alone, never the one in the
/// directory MSBuild was started in; <see cref="BesideName"/> from the directory of what is built; a file that a line or the
/// command line names is looked for in the directory MSBuild was started in, whichever names it, and <c>dotnet</c> itself
/// reads the files its command line names. A property one gives is a global property, as one typed is, and nothing tells
/// them apart: a typed one wins. A line starting with <c>#</c> says nothing, <c>%MSBuildThisFileDirectory%</c> is the
/// file's own directory, another <c>%NAME%</c> is that variable's value where it is set and stands as written where it
/// is not - as an escape such as <c>%3B</c> does. An argument that only starts as one that names a file names none.
/// </para>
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
    /// <param name="arguments">The command line MSBuild is given: each of its arguments that starts with <c>@</c>, before any <c>--</c>, names a response file.</param>
    /// <param name="variable">The value a variable has for the build, or null where it has none.</param>
    public static IReadOnlyDictionary<string, string?> Given(
        IFileSystem fileSystem,
        string built,
        string startedIn,
        IReadOnlyList<string> arguments,
        Func<string, string?> variable)
    {
        var given = new Dictionary<string, string?>(StringComparer.Ordinal);

        foreach (var root in Files(fileSystem, built, startedIn, arguments, variable))
        {
            given[$"its {root.Spelt}"] = root.Said;
        }

        return given;
    }

    /// <summary>
    /// Every response file MSBuild reads for <paramref name="arguments"/> started in <paramref name="startedIn"/>, in the
    /// order it reads them: the nearest <see cref="AboveName"/> from the directory of <paramref name="built"/> up, the
    /// <see cref="BesideName"/> beside it, and then each argument that starts with <c>@</c>, before any <c>--</c>; each with
    /// the files its lines name (<see cref="Response.Names"/>), and what it and they say (<see cref="Response.Said"/>). A
    /// file is read once: where one names it again, that one cannot be told, as MSBuild ends the build - and a name in
    /// another case is that file again where the file system of what is built finds it so (<see cref="PathCase.In"/>), and
    /// another file where it does not. A file that cannot be read is there with <see langword="null"/> lines.
    /// </summary>
    /// <param name="fileSystem">Reads them.</param>
    /// <param name="built">What is built or tested, whole: a project or a solution, or a directory that holds one.</param>
    /// <param name="startedIn">The directory MSBuild is started in, whole: where each file a line or the command line names is looked for.</param>
    /// <param name="arguments">The command line MSBuild is given: each of its arguments that starts with <c>@</c>, before any <c>--</c>, names a response file.</param>
    /// <param name="variable">The value a variable has for MSBuild, or null where it has none.</param>
    internal static IReadOnlyList<Response> Files(
        IFileSystem fileSystem,
        string built,
        string startedIn,
        IReadOnlyList<string> arguments,
        Func<string, string?> variable)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentException.ThrowIfNullOrWhiteSpace(built);
        ArgumentException.ThrowIfNullOrWhiteSpace(startedIn);
        ArgumentNullException.ThrowIfNull(arguments);
        ArgumentNullException.ThrowIfNull(variable);

        var directory = DirectoryOf(fileSystem, built);
        var roots = new List<(string File, string Spelt)>();

        for (var above = directory; !string.IsNullOrEmpty(above); above = Path.GetDirectoryName(above))
        {
            if (fileSystem.FileExists(Path.Combine(above, AboveName)))
            {
                roots.Add((Path.Combine(above, AboveName), AboveName));

                break;
            }
        }

        if (!string.IsNullOrEmpty(directory) && fileSystem.FileExists(Path.Combine(directory, BesideName)))
        {
            roots.Add((Path.Combine(directory, BesideName), BesideName));
        }

        // What the command line names, read after the two above and named as it names it; looked for where MSBuild was started.
        roots.AddRange(arguments.TakeWhile(argument => argument != "--")
            .Where(argument => argument.Length > 1 && argument[0] == '@')
            .Select(argument => (argument[1..], argument[1..])));

        var read = new HashSet<string>(Names(fileSystem, built));
        var files = new List<Response>(roots.Count);

        foreach (var (file, spelt) in roots)
        {
            var root = Open(file, spelt);

            root.Said = Walk(root);
            files.Add(root);
        }

        return files;

        // What a file and the files its lines name say, in the order MSBuild reads them: each file after the line that names
        // it, before the next line of the one naming it, and the files a line names in their order; null where one cannot be
        // told. The files each line names are opened as the line is reached, on a stack, however many lead on to another.
        string? Walk(Response root)
        {
            if (root.Lines is null)
            {
                return null;
            }

            var says = new StringBuilder();
            var told = true;
            var pending = new Stack<(Response Holder, int Line)>();

            pending.Push((root, 0));

            while (pending.TryPop(out var position))
            {
                var (holder, line) = position;

                says.Append(holder.Lines![line]).Append('\n');

                var named = new List<Response>();

                foreach (var file in FilesIn(holder.Lines[line]))
                {
                    var next = Open(file, file);

                    told &= next.Lines is not null;
                    named.Add(next);
                }

                holder.Names[line].AddRange(named);

                // Pushed is read from the top: the files this line names, the first named first, and after them its file's
                // next line, which is pushed below them.
                foreach (var follows in Next(holder, line).Concat(named.Where(next => next.Lines is { }).Reverse().Select(next => (next, 0))))
                {
                    pending.Push(follows);
                }
            }

            return told ? says.ToString() : null;

            static IEnumerable<(Response Holder, int Line)> Next(Response holder, int line)
            {
                if (line + 1 < holder.Lines!.Count)
                {
                    yield return (holder, line + 1);
                }
            }
        }

        Response Open(string file, string spelt)
        {
            var whole = SpeltPath.Whole(file, startedIn);

            // MSBuild reads none of them twice: it ends the build, which cannot be told from one it reads once.
            if (whole is null || !read.Add(whole))
            {
                return new Response(whole ?? file, spelt) { Lines = null };
            }

            try
            {
                var lines = fileSystem.ReadAllText(whole).ReplaceLineEndings("\n").Split('\n')
                    .Select(line => line.TrimStart())
                    .Where(line => !line.StartsWith('#'))
                    .Select(line => Expanded(
                        line.Replace(OwnDirectory, Path.GetDirectoryName(whole) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase),
                        variable))
                    .ToList();

                return new Response(whole, spelt) { Lines = lines, Names = [.. lines.Select(_ => new List<Response>())] };
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return new Response(whole, spelt) { Lines = null };
            }
        }
    }

    /// <summary>The directory of what is built or tested: itself where it is a directory, as most are, and the one holding it otherwise.</summary>
    private static string? DirectoryOf(IFileSystem fileSystem, string built)
        => fileSystem.DirectoryExists(built) ? built : Path.GetDirectoryName(built);

    /// <summary>
    /// How the file system of what is built tells names apart (<see cref="PathCase.In"/>): by this a file named again is
    /// known in the walk, and a name in another case is the same file where that file system finds it so, as MSBuild
    /// reads it there, and another where it does not. The witness of a leg's tests asks the same question here when it
    /// looks the files up again, so both compare names by one rule.
    /// </summary>
    internal static StringComparer Names(IFileSystem fileSystem, string built)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentException.ThrowIfNullOrWhiteSpace(built);

        var directory = DirectoryOf(fileSystem, built);

        return PathCase.In(fileSystem, string.IsNullOrEmpty(directory) ? built : directory);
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

    /// <summary>
    /// A response file MSBuild reads. <see cref="File"/> is where it is, whole; <see cref="Spelt"/> is how the command
    /// line names it, which for the two read unasked is their name alone, so that one the same wherever it stands reads
    /// as the same; <see cref="Lines"/> is what it says, each line as MSBuild reads it, or <see langword="null"/> where
    /// that cannot be told; <see cref="Names"/> holds, for each of its lines, the files that line names, in their order.
    /// <see cref="Said"/> is set on a file read unasked or named by the command line alone: what it and the files it names
    /// say, in the order MSBuild reads them, or <see langword="null"/> where one of them cannot be told.
    /// </summary>
    internal sealed record Response(string File, string Spelt)
    {
        internal IReadOnlyList<string>? Lines { get; set; }

        internal List<List<Response>> Names { get; set; } = [];

        internal string? Said { get; set; }
    }
}
