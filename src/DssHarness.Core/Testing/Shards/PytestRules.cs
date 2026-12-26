using System.Text.RegularExpressions;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Results;
using DssHarness.Core.Text;

namespace DssHarness.Core.Testing.Shards;

/// <summary>
/// Which versions of pytest are read here - its final releases from <see cref="Oldest"/> through 9.2 (<see cref="Newest"/>),
/// whose rules were read; any other, a pre-release, a development build, an older or a newer one, is not
/// (<see cref="Unknown"/>) - and what they do that a split and a run told by them rest on.
/// </summary>
internal static class PytestRules
{
    /// <summary>The oldest version whose rules are read.</summary>
    internal static readonly System.Version Oldest = new(9, 0, 0);

    /// <summary>The newest version whose rules are read, by its major and minor version: each of its patches is known.</summary>
    internal static readonly System.Version Newest = new(9, 2);

    /// <summary>
    /// The files a directory is known by as a virtual environment, which pytest passes by as it collects (its <c>_in_venv</c>),
    /// each from that directory with <c>/</c> between: its <c>pyvenv.cfg</c>, or a conda environment's history.
    /// </summary>
    internal static readonly IReadOnlyList<string> Environments = ["pyvenv.cfg", "conda-meta/history"];

    /// <summary>A final release, as pytest names its version: three numbers, nothing after them.</summary>
    private static readonly Regex Final = LinearRegex.Compile(@"^[0-9]+\.[0-9]+\.[0-9]+$");

    /// <summary>
    /// Why the rules of the pytest whose version is <paramref name="version"/> - as a run's header names it, or as pytest says
    /// it asked with <c>--version</c> - are not known: it is no final release of those read (<see cref="Oldest"/>,
    /// <see cref="Newest"/>), named, for what says where it was named so. <see langword="null"/> where they are.
    /// </summary>
    /// <param name="version">The version, as pytest names it.</param>
    public static string? Unknown(string version)
    {
        ArgumentNullException.ThrowIfNull(version);

        return Final.IsMatch(version) && System.Version.TryParse(version, out var read) && read >= Oldest && read < new System.Version(Newest.Major, Newest.Minor + 1, 0) ? null
            : $"pytest {version}, a version whose rules are not read here: those of its final releases from {Oldest.ToString(3)} through {Newest.ToString(2)} are";
    }

    /// <summary>
    /// <paramref name="arguments"/> as pytest reads them, started in <paramref name="start"/>: each word that begins with
    /// <c>@</c> in place of the words of the file it names,
    /// one a line, as Python's <c>argparse</c> reads a file of arguments (<c>fromfile_prefix_chars</c>, its lines parted as
    /// <c>str.splitlines</c> parts them), the file's own such words read so in turn, every word whatever stands before it.
    /// Where the version is not one whose rules are read, such a word is not read at
    /// all: it is said unread, with <paramref name="unknown"/>. The one reading of them, for what a run is told by and for the
    /// commands its shards are given alike. Why the words cannot be read is said in their place, a clause that names the
    /// word.
    /// </summary>
    /// <param name="files">The file system the runner's files are on.</param>
    /// <param name="start">Where pytest starts, whole: each file is named from there.</param>
    /// <param name="arguments">The words.</param>
    /// <param name="unknown">Why the version is not known, a clause that follows <c>and</c>; <see langword="null"/> where it is.</param>
    public static (IReadOnlyList<string>? Words, string? Unread) Expanded(IFileSystem files, string start, IReadOnlyList<string> arguments, string? unknown)
    {
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(start);
        ArgumentNullException.ThrowIfNull(arguments);

        if (arguments.FirstOrDefault(word => word.StartsWith('@')) is not { } first)
        {
            return (arguments, null);
        }

        if (unknown is not null)
        {
            return (null, $"'{first}', which names the file of arguments '{first[1..]}', and {unknown}");
        }

        var words = new List<string>();
        var unread = Expand(arguments, []);

        return unread is null ? (words, null) : (null, unread);

        // Each word into words, a file's in its place; why one cannot be read, the files it is read inside along.
        string? Expand(IReadOnlyList<string> given, HashSet<string> inside)
        {
            foreach (var word in given)
            {
                if (!word.StartsWith('@'))
                {
                    words.Add(word);
                    continue;
                }

                var path = Path.GetFullPath(Path.Combine(start, word[1..]));

                if (inside.Contains(path))
                {
                    return $"'{word}', a file of arguments read inside itself, which pytest never ends reading";
                }

                string text;

                try
                {
                    text = files.ReadAllText(path);
                }
                catch (Exception ex) when (KnownCauses.FileFailure(ex))
                {
                    return $"'{word}', a file of arguments that could not be read: {ex.Message.TrimEnd('.')}";
                }

                inside.Add(path);

                if (Expand(Lines(text), inside) is { } unread)
                {
                    return unread;
                }

                inside.Remove(path);
            }

            return null;
        }
    }

    /// <summary>The lines of <paramref name="text"/>, as Python's <c>str.splitlines</c> parts them: at each of its line boundaries, a last one ending none.</summary>
    /// <param name="text">The text.</param>
    private static List<string> Lines(string text)
    {
        var lines = new List<string>();
        var from = 0;

        for (var at = 0; at < text.Length; at++)
        {
            if (text[at] is '\n' or '\r' or '\u000b' or '\u000c' or '\u001c' or '\u001d' or '\u001e' or '\u0085' or '\u2028' or '\u2029')
            {
                lines.Add(text[from..at]);
                at += text[at] == '\r' && at + 1 < text.Length && text[at + 1] == '\n' ? 1 : 0;
                from = at + 1;
            }
        }

        if (from < text.Length)
        {
            lines.Add(text[from..]);
        }

        return lines;
    }
}
