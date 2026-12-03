using System.Text;
using DssHarness.Core.Codebase.Languages.Scanning;
using DssHarness.Core.Codebase.Lexing;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// The paths a Python file's code makes, read beside its strings (<see cref="ScanPaths"/>), and how Python makes one: texts
/// joined by <c>+</c> or written side by side, paths joined by <c>/</c>, the calls of <c>os</c>, <c>os.path</c> and
/// <c>glob</c>, a class of <c>pathlib</c>'s and the members of a path, and what begins at the file itself - <c>__file__</c>,
/// and the path of the <c>request</c> pytest gives a test. A function is known by what the file's imports bind, whatever
/// name they give it, and never by its last name, so a string's <c>join</c> and another package's make no path. A class of
/// <c>pathlib</c>'s is known by its own name, wherever the file takes it from, since a package that stands in for it and a
/// module that passes it on keep that name - but for one the file itself declares. A string that <c>%</c> or
/// <c>str.format</c> fills is read by itself, each value put in it one the reader does not see.
/// </summary>
internal sealed class PythonPaths
{
    /// <summary>The classes whose call makes a path of its arguments, as <c>pathlib</c> names them and the packages that stand in for it do.</summary>
    private static readonly HashSet<string> Classes = new(StringComparer.Ordinal) { "Path", "PurePath", "PosixPath", "PurePosixPath", "WindowsPath", "PureWindowsPath" };

    /// <summary>The file of the test pytest's request is of, as a <c>pathlib</c> path and as an older one.</summary>
    private const string
        RequestPath = PythonReading.Request + ".path",
        RequestFile = PythonReading.Request + ".fspath";

    /// <summary>
    /// What a value is by its dotted name (<see cref="Value"/>): a separator, the name of a directory itself or of the one
    /// above it; none for the file of the test pytest's request is of, which is the file itself where pytest collects it.
    /// </summary>
    private static readonly Dictionary<string, string?> Values = new(StringComparer.Ordinal)
    {
        ["os.sep"] = "/",
        ["os.path.sep"] = "/",
        ["os.pardir"] = "..",
        ["os.path.pardir"] = "..",
        ["os.curdir"] = ".",
        ["os.path.curdir"] = ".",
        [RequestPath] = null,
        [RequestFile] = null,
    };

    /// <summary>What the dotted name of a value ends with.</summary>
    private static readonly HashSet<string> Ends = new(Values.Keys.Select(name => name[(name.LastIndexOf('.') + 1)..]), StringComparer.Ordinal);

    /// <summary>
    /// How many names the longest dotted name of a value has: a chain of more is none, for each of its names stands for one
    /// of its dotted name at least - so of a chain of any length, its first names alone are asked whose they are.
    /// </summary>
    private static readonly int LongestValue = Values.Keys.Max(name => name.Count(at => at == '.') + 1);

    private readonly ScanExtract _extract;
    private readonly ScanPaths _paths;
    private readonly Func<IReadOnlyList<string>, string?> _named;
    private readonly Func<string, bool> _declares;

    /// <summary>The file itself, below its own directory.</summary>
    private readonly string _file;

    /// <summary>Whether what pytest gives the file's tests as their own file is the file itself.</summary>
    private readonly bool _tests;

    /// <summary>Reads the paths of the file <paramref name="path"/>.</summary>
    /// <param name="extract">The file's extract, which each path is added to.</param>
    /// <param name="path">The file's path, relative to the tree's root with forward separators.</param>
    /// <param name="tests">Whether pytest collects the file: the tests its fixtures serve are its own, and never another file's as a <c>conftest.py</c>'s are.</param>
    /// <param name="words">The words of the language, none of which is a value.</param>
    /// <param name="named">
    /// The dotted name of what a chain of names is where the code under way reads it: a package's, a builtin's after
    /// <c>builtins.</c>, and that of what pytest gives a test; <see langword="null"/> where nothing says it.
    /// </param>
    /// <param name="declares">Whether the file declares a function or a class of a name.</param>
    public PythonPaths(ScanExtract extract, string path, bool tests, IReadOnlySet<string> words, Func<IReadOnlyList<string>, string?> named, Func<string, bool> declares)
    {
        _extract = extract;
        _tests = tests;
        _named = named;
        _declares = declares;
        _file = PathText.Join(PathText.Here, CodeGraphIds.FileName(path));
        _paths = new ScanPaths(extract, path, new ScanPathRules(Value, Call, Member)
        {
            Starts = tests ? ["__file__", "request"] : ["__file__"],
            Concatenates = new HashSet<string>(StringComparer.Ordinal) { "+" },
            Divides = new HashSet<string>(StringComparer.Ordinal) { "/", "/=" },
            Parts = new HashSet<string>(StringComparer.Ordinal) { "." },
            Prefixes = new HashSet<string>(StringComparer.Ordinal) { "await" },
            Keywords = words,
            Adjacent = true,
            LineEnds = true,
        });
    }

    /// <summary>
    /// Whether the string at <paramref name="at"/> is part of a path the code of <paramref name="from"/> makes, which is added
    /// to the extract once: one its expression makes (<see cref="ScanPaths.Joins"/>), else the one the string says once it is
    /// formatted (<see cref="Formatted"/>). Asked once for each string the reader reads, while its code is the one under way.
    /// </summary>
    /// <param name="scan">The text.</param>
    /// <param name="at">The index of a text token.</param>
    /// <param name="from">The key of the node whose code holds it; none for the file's top.</param>
    /// <param name="holes">Where the code each formatted string literal of the text holds is written, by where the literal begins.</param>
    public bool Joins(ScannedText scan, int at, QualifiedName? from, IReadOnlyDictionary<long, List<(long Start, long End)>> holes)
    {
        if (_paths.Joins(scan, at, from, holes))
        {
            return true;
        }

        if (Formatted(scan, at) is not { } text || PathText.Of(text, scan[at].Line, from) is not { } path)
        {
            return false;
        }

        _extract.Path(path);
        return true;
    }

    /// <summary>
    /// Adds to the extract the path the code of <paramref name="from"/> makes of the file itself, where the name at
    /// <paramref name="at"/> begins it (<see cref="ScanPaths.Begins"/>): asked once for each name the reader reads, while its
    /// code is the one under way.
    /// </summary>
    /// <param name="scan">The text.</param>
    /// <param name="at">The index of a name.</param>
    /// <param name="from">The key of the node whose code holds it; none for the file's top.</param>
    /// <param name="holes">Where the code each formatted string literal of the text holds is written, by where the literal begins.</param>
    public void Begins(ScannedText scan, int at, QualifiedName? from, IReadOnlyDictionary<long, List<(long Start, long End)>> holes)
        => _paths.Begins(scan, at, from, holes);

    /// <summary>
    /// What the string at <paramref name="at"/> says once <c>%</c> or <c>str.format</c>, written right after it, has put its
    /// values in, each one not seen; <see langword="null"/> where neither is, and where it is no one whole string.
    /// </summary>
    private static string? Formatted(ScannedText scan, int at)
    {
        var next = scan.Next(at);

        if (scan.Is(next, "%"))
        {
            return scan.Value(at) is { } converted ? Converted(converted) : null;
        }

        var method = scan.Next(next);

        return scan.Is(next, ".") && scan.IsName(method) && scan.Text(method) is "format" or "format_map" && scan.Is(scan.Next(method), "(") && scan.Value(at) is { } value
            ? Filled(value)
            : null;
    }

    /// <summary><paramref name="value"/> with each conversion <c>%</c> fills - <c>%s</c>, <c>%(name)s</c>, <c>%-08.3f</c> - a value not seen, and each <c>%%</c> a percent sign.</summary>
    private static string Converted(string value)
    {
        var text = new StringBuilder();

        for (var at = 0; at < value.Length; at++)
        {
            if (value[at] != '%')
            {
                text.Append(value[at]);
                continue;
            }

            at++;

            if (at < value.Length && value[at] == '%')
            {
                text.Append('%');
                continue;
            }

            if (at < value.Length && value[at] == '(')
            {
                at = value.IndexOf(')', at) is var close and >= 0 ? close + 1 : value.Length;
            }

            // Its flags, width, precision and length, then the letter that ends it.
            while (at < value.Length && "#0- +*.123456789hlL".Contains(value[at], StringComparison.Ordinal))
            {
                at++;
            }

            text.Append(PathText.Unseen);
        }

        return text.ToString();
    }

    /// <summary><paramref name="value"/> with each field <c>str.format</c> fills - <c>{}</c>, <c>{name!r:&gt;{width}}</c> - a value not seen, and each doubled brace one.</summary>
    private static string Filled(string value)
    {
        var text = new StringBuilder();

        for (var at = 0; at < value.Length; at++)
        {
            var brace = value[at] is '{' or '}';

            if (brace && at + 1 < value.Length && value[at + 1] == value[at])
            {
                text.Append(value[at]);
                at++;
                continue;
            }

            if (value[at] != '{')
            {
                text.Append(value[at]);
                continue;
            }

            // To the brace that closes it, past those of the fields its format holds.
            for (var depth = 1; depth > 0 && at + 1 < value.Length;)
            {
                at++;
                depth += value[at] == '{' ? 1 : value[at] == '}' ? -1 : 0;
            }

            text.Append(PathText.Unseen);
        }

        return text.ToString();
    }

    /// <summary>
    /// What a chain of names is by itself: the file, a separator, the name of a directory itself or of the one above it
    /// (<see cref="Values"/>). Whose its names are is asked only of a chain no longer than a value's dotted name, ending as
    /// one does.
    /// </summary>
    private string? Value(IReadOnlyList<string> names)
        => names is ["__file__"] ? _file
            : names.Count > LongestValue || (names.Count > 1 && !Ends.Contains(names[^1])) ? null
            : _named(names) is { } dotted && Values.TryGetValue(dotted, out var value) ? value ?? (_tests ? _file : null)
            : null;

    /// <summary>What a call of a chain of names means.</summary>
    private ScanPathMeaning? Call(IReadOnlyList<string> names)
    {
        var dotted = _named(names);

        // Where nothing says whose the name is, the class is told by the name it is written with.
        var makes = dotted is null
            ? Classes.Contains(names[^1]) && !_declares(names[^1])
            : Classes.Contains(dotted[(dotted.LastIndexOf('.') + 1)..]);

        return dotted switch
        {
            _ when makes => ScanPathMeaning.Joins,
            "os.path.join" => ScanPathMeaning.Joins,
            "os.path.dirname" => ScanPathMeaning.Directory,
            "os.path.abspath" or "os.path.realpath" or "os.path.normpath" or "os.path.normcase" or "os.path.relpath"
                or "os.path.expanduser" or "os.path.expandvars" or "os.fspath" or "builtins.str" => ScanPathMeaning.Keeps,
            "os.listdir" or "os.scandir" or "os.walk" => ScanPathMeaning.Lists,
            "glob.glob" or "glob.iglob" => ScanPathMeaning.Matches,
            _ => null,
        };
    }

    /// <summary>What a member of a path means: <c>pathlib</c>'s, and the <c>dirname</c> of pytest's <c>request.fspath</c>.</summary>
    private static ScanPathMeaning? Member(string name, bool called)
        => (name, called) switch
        {
            ("joinpath", true) => ScanPathMeaning.Joins,
            ("resolve" or "absolute" or "expanduser" or "as_posix", true) => ScanPathMeaning.Keeps,
            ("parent" or "dirname", false) => ScanPathMeaning.Directory,
            ("parents", false) => ScanPathMeaning.Ancestors,
            ("iterdir" or "walk", true) => ScanPathMeaning.Lists,
            ("glob", true) => ScanPathMeaning.Matches,
            ("rglob", true) => ScanPathMeaning.MatchesBelow,
            _ => null,
        };
}
