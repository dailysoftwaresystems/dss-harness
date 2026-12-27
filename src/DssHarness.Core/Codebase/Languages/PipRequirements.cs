using System.Text;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// The directories a pip requirements file installs a project from, as pip 25 reads the file (<c>req/req_file.py</c>, <c>req/constructors.py</c>):
/// a requirement that is a path (<c>./lib</c>, <c>libs/shop[dev]</c>), one that names a project at one (<c>shop @ file:../lib</c>), and an
/// editable of either (<c>-e ../lib</c>, <c>--editable=../lib</c>); and the requirements files it takes in (<c>-r base.txt</c>). A requirement by its name alone is a package an index has, never one of the tree.
/// </summary>
internal static class PipRequirements
{
    /// <summary>
    /// Each directory <paramref name="lines"/> install a project from and each requirements file they take in, as written, in their order, no address of another
    /// machine among them; and whether they name one that is not told: from the root of the disk, or with a variable of the environment in it (<c>${LIBS}/shop</c>).
    /// </summary>
    /// <param name="lines">The file's lines.</param>
    public static (IReadOnlyList<string> Directories, IReadOnlyList<(string Path, int Line)> Files, bool Untold) Read(IEnumerable<string> lines)
    {
        var directories = new List<string>();
        var files = new List<(string, int)>();
        var untold = false;

        foreach (var (line, at) in Whole(lines))
        {
            var taken = Valued(line, "--requirement", "-r");

            if ((taken is null ? Installed(line) is { Length: > 0 } installed ? Directory(installed) : null : FileOf(Word(taken))) is not { Length: > 0 } path)
            {
                continue;
            }

            if (path.Contains("${", StringComparison.Ordinal) || CodeGraphTreeRoot.IsRooted(path))
            {
                untold = true;
            }
            else if (taken is null)
            {
                directories.Add(path);
            }
            else
            {
                files.Add((path, at));
            }
        }

        return (directories, files, untold);
    }

    /// <summary>The path a requirements file is named by; none where it is another machine's.</summary>
    private static string? FileOf(string written) => written.Contains("://", StringComparison.Ordinal) ? null : written;

    /// <summary>Each line, with the number it begins on: one a backslash ends goes on in the next, and a comment is one where it begins the line or a blank stands before it.</summary>
    private static IEnumerable<(string Line, int At)> Whole(IEnumerable<string> lines)
    {
        var whole = new StringBuilder();
        var (at, begun) = (0, 1);

        foreach (var line in lines.Append(string.Empty))
        {
            at++;
            var text = Uncommented(line);
            var goesOn = text.Length == line.Length && text.EndsWith('\\');
            whole.Append(goesOn ? text.AsSpan(0, text.Length - 1) : text);

            if (goesOn)
            {
                continue;
            }

            if (whole.ToString().Trim() is { Length: > 0 } written)
            {
                yield return (written, begun);
            }

            whole.Clear();
            begun = at + 1;
        }
    }

    private static string Uncommented(string line)
    {
        for (var at = line.IndexOf('#', StringComparison.Ordinal); at >= 0; at = line.IndexOf('#', at + 1))
        {
            if (at == 0 || char.IsWhiteSpace(line[at - 1]))
            {
                return line[..at];
            }
        }

        return line;
    }

    /// <summary>What <paramref name="line"/> installs: an editable's value, or the requirement before its own options; none for any other option.</summary>
    private static string? Installed(string line)
    {
        if (!line.StartsWith('-'))
        {
            return Unoptioned(line);
        }

        return Valued(line, "--editable", "-e") is { } value ? Word(value) : null;
    }

    /// <summary>The value <paramref name="line"/> gives an option, by its name or its letter; null where it gives it none.</summary>
    private static string? Valued(string line, string name, string letter)
        => (line.StartsWith(name, StringComparison.Ordinal) && line.Length > name.Length && (line[name.Length] == '=' || char.IsWhiteSpace(line[name.Length])) ? line[(name.Length + 1)..]
            : line.StartsWith(letter, StringComparison.Ordinal) ? line[letter.Length..]
            : null)?.Trim() is { Length: > 0 } value ? value : null;

    /// <summary>An option's value, a word of a shell's, its quotes none of it.</summary>
    private static string Word(string written)
        => written[0] is '"' or '\'' && written.IndexOf(written[0], 1) is > 0 and var closes ? written[1..closes] : Unoptioned(written);

    /// <summary><paramref name="requirement"/> without what is said of its install after it: <c>--hash=...</c>.</summary>
    private static string Unoptioned(string requirement)
    {
        for (var at = requirement.IndexOf('-', StringComparison.Ordinal); at >= 0; at = requirement.IndexOf('-', at + 1))
        {
            if (at > 0 && char.IsWhiteSpace(requirement[at - 1]))
            {
                return requirement[..at].TrimEnd();
            }
        }

        return requirement;
    }

    /// <summary>The directory <paramref name="requirement"/> names, as written; none where it is a name, or an address.</summary>
    private static string? Directory(string requirement)
    {
        // What says when it is installed is after a semicolon.
        var text = (requirement.IndexOf(';', StringComparison.Ordinal) is >= 0 and var marker ? requirement[..marker] : requirement).Trim();
        var named = text.IndexOf('@', StringComparison.Ordinal);
        var address = named > 0 && text[(named + 1)..].TrimStart() is var after && IsFile(after) ? after : text;

        if (IsFile(address))
        {
            var path = address["file:".Length..];

            // What follows a # is said of it (#egg=shop); two slashes begin a machine's name, and a third the root of this one's disk.
            return path.StartsWith("//", StringComparison.Ordinal) && !path.StartsWith("///", StringComparison.Ordinal) ? null
                : Uri.UnescapeDataString(Unextra(path.IndexOf('#', StringComparison.Ordinal) is >= 0 and var said ? path[..said] : path));
        }

        // As pip tells a path from a name: it begins with a dot, or holds a separator.
        return text.Length > 0 && !text.Contains("://", StringComparison.Ordinal) && (text[0] == '.' || text.AsSpan().ContainsAny('/', '\\')) && named <= 0 ? Unextra(text) : null;

        static bool IsFile(string written) => written.StartsWith("file:", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary><paramref name="path"/> without the extras it is installed with: <c>./lib[dev]</c> is <c>./lib</c>.</summary>
    private static string Unextra(string path)
        => path.TrimEnd() is var text && text.EndsWith(']') && text.LastIndexOf('[') is > 0 and var extras ? text[..extras].TrimEnd() : text;
}
