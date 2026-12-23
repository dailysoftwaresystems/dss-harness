using System.Text.RegularExpressions;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Platform;
using DssHarness.Core.Results;
using DssHarness.Core.Text;

namespace DssHarness.Core.Testing.Shards;

/// <summary>
/// What pytest does that differs from one of its versions to another, as the version a run's header names does it: one
/// table keyed by version (<see cref="Changes"/>), each rule cited from pytest's changelog. Known are its final releases
/// from <see cref="Oldest"/> through 9.2 (<see cref="Newest"/>), whose rules were read; any other - a pre-release, a
/// development build, an older or a newer one - is not, and a run of it is not told (<see cref="Of"/>).
/// </summary>
/// <param name="Release">The version, as its header names it.</param>
/// <param name="CutAtRoot">
/// Whether, where it reads no configuration file and is given no <c>--confcutdir</c>, it loads no <c>conftest.py</c> above
/// its root directory (8.0, #11043); before, it loads each up to its file system's root.
/// </param>
/// <param name="ArgsFiles">Whether it reads a word that begins with <c>@</c> as the file of arguments it names, one a line (8.2, #11871).</param>
/// <param name="Environments">
/// The files a directory is known by as a virtual environment, which it passes by as it collects (its <c>_in_venv</c>), each
/// from that directory with <c>/</c> between: before 8.3 an activate script in its <c>bin</c> - <c>Scripts</c> on Windows -
/// and from 8.3 its <c>pyvenv.cfg</c> (#12544), with a conda environment's history from 8.3.2 (#12652).
/// </param>
internal sealed record PytestRules(string Release, bool CutAtRoot, bool ArgsFiles, IReadOnlyList<string> Environments)
{
    /// <summary>The oldest version whose rules are read.</summary>
    internal static readonly System.Version Oldest = new(7, 0, 0);

    /// <summary>The newest version whose rules are read, by its major and minor version: each of its patches is known.</summary>
    internal static readonly System.Version Newest = new(9, 2);

    /// <summary>A final release, as pytest names its version: three numbers, nothing after them.</summary>
    private static readonly Regex Final = LinearRegex.Compile(@"^[0-9]+\.[0-9]+\.[0-9]+$");

    /// <summary>The names of the activate scripts a virtual environment is known by before 8.3 (7.4.4's <c>_in_venv</c>).</summary>
    private static readonly string[] Activates = ["activate", "activate.csh", "activate.fish", "Activate", "Activate.bat", "Activate.ps1"];

    /// <summary>
    /// Each rule that changed, by the first version that holds it, in order: what it holds from then on, and where pytest's
    /// changelog says it.
    /// </summary>
    private static readonly (System.Version Since, string Changelog, Func<PytestRules, PytestRules> Holds)[] Changes =
    [
        (new System.Version(8, 0, 0), "#11043", rules => rules with { CutAtRoot = true }),
        (new System.Version(8, 2, 0), "#11871", rules => rules with { ArgsFiles = true }),
        (new System.Version(8, 3, 0), "#12544", rules => rules with { Environments = ["pyvenv.cfg"] }),
        (new System.Version(8, 3, 2), "#12652", rules => rules with { Environments = ["pyvenv.cfg", "conda-meta/history"] }),
    ];

    /// <summary>
    /// The rules of the pytest whose version is <paramref name="version"/> - as a run's header names it, or as pytest says
    /// it asked with <c>--version</c> - running on <paramref name="platform"/>; or why they are not known: one that is no final
    /// release of those read (<see cref="Oldest"/>, <see cref="Newest"/>), named, for what says where it was named so.
    /// </summary>
    /// <param name="version">The version, as pytest names it.</param>
    /// <param name="platform">The operating system it runs on, as a configuration names it.</param>
    public static (PytestRules? Rules, string? Unknown) Of(string version, string platform)
    {
        ArgumentNullException.ThrowIfNull(version);
        ArgumentNullException.ThrowIfNull(platform);

        if (!Final.IsMatch(version) || !System.Version.TryParse(version, out var read) || read < Oldest || read >= new System.Version(Newest.Major, Newest.Minor + 1, 0))
        {
            return (null, $"pytest {version}, a version whose rules are not read here: those of its final releases from {Oldest.ToString(3)} through {Newest.ToString(2)} are");
        }

        var bin = PlatformNames.Same(platform, PlatformNames.Windows) ? "Scripts" : "bin";
        var rules = new PytestRules(version, CutAtRoot: false, ArgsFiles: false, [.. Activates.Select(script => $"{bin}/{script}")]);

        return (Changes.Where(change => read >= change.Since).Aggregate(rules, (held, change) => change.Holds(held)), null);
    }

    /// <summary>
    /// <paramref name="arguments"/> as pytest reads them, started in <paramref name="start"/>: each word that begins with
    /// <c>@</c> in place of the words of the file it names - where <paramref name="argsFiles"/> says the version reads one -
    /// one a line, as Python's <c>argparse</c> reads a file of arguments (<c>fromfile_prefix_chars</c>, its lines parted as
    /// <c>str.splitlines</c> parts them), the file's own such words read so in turn, every word whatever stands before it.
    /// Where the version is not one whose rules are read (<paramref name="argsFiles"/> null), such a word is not read at
    /// all: a pytest from 8.2 reads the file it names, an earlier one a path of its whole name, and nothing says which runs -
    /// it is said unread, with <paramref name="unknown"/>. The one reading of them, for what a run is told by and for the
    /// commands its shards are given alike. Why the words cannot be read is said in their place, a clause that names the
    /// word.
    /// </summary>
    /// <param name="files">The file system the runner's files are on.</param>
    /// <param name="start">Where pytest starts, whole: each file is named from there.</param>
    /// <param name="arguments">The words.</param>
    /// <param name="argsFiles">Whether the version reads files of arguments; <see langword="null"/> where it is not known.</param>
    /// <param name="unknown">Why the version is not known, a clause that follows <c>and</c>: read where it is not.</param>
    public static (IReadOnlyList<string>? Words, string? Unread) Expanded(IFileSystem files, string start, IReadOnlyList<string> arguments, bool? argsFiles, string unknown)
    {
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(start);
        ArgumentNullException.ThrowIfNull(arguments);
        ArgumentNullException.ThrowIfNull(unknown);

        if (argsFiles == false || arguments.FirstOrDefault(word => word.StartsWith('@')) is not { } first)
        {
            return (arguments, null);
        }

        if (argsFiles is null)
        {
            return (null, $"'{first}', which a pytest from 8.2 reads as the file of arguments '{first[1..]}' and an earlier one as a path, and {unknown}");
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
