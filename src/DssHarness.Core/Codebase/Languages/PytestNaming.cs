namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// What pytest collects tests by, as the settings of its kind (<see cref="Kind"/>) name it - those the nearest configuration of
/// pytest's above a file gives (<see cref="CodeGraphSettings"/>), read where pytest reads its options (PyprojectExtractor's
/// PytestTables): <c>python_files</c>, the patterns a module is matched to - its name, or its whole path where a pattern holds a
/// <c>/</c>; <c>python_classes</c> and <c>python_functions</c>, each a prefix of a class's or a function's name, or a pattern of it
/// where it holds a <c>*</c>, a <c>?</c> or a <c>[</c>. Each pattern is matched as Python's fnmatch matches one, as pytest matches it
/// (<see cref="Matches"/>), letters' case as written; a setting the configuration does not set is pytest's default - test_*.py and
/// *_test.py, Test, test - and so is each where no configuration above the file is pytest's.
/// </summary>
internal sealed class PytestNaming
{
    /// <summary>The kind of the settings it is read of (<see cref="ExtractSettings.Kind"/>).</summary>
    public const string Kind = "pytest";

    /// <summary>The setting of the patterns of the modules pytest collects tests from.</summary>
    public const string Files = "python_files";

    /// <summary>The setting of the prefixes and patterns of the classes pytest collects as test classes.</summary>
    public const string Classes = "python_classes";

    /// <summary>The setting of the prefixes and patterns of the functions and methods pytest collects as tests.</summary>
    public const string Functions = "python_functions";

    /// <summary>The settings pytest's configuration says its naming by, each a word list.</summary>
    public static IReadOnlyList<string> Settings { get; } = [Files, Classes, Functions];

    /// <summary>pytest's own naming, where its configuration sets none.</summary>
    public static PytestNaming Default { get; } = new(["test_*.py", "*_test.py"], ["Test"], ["test"]);

    private readonly IReadOnlyList<string> _files;
    private readonly IReadOnlyList<string> _classes;
    private readonly IReadOnlyList<string> _functions;

    private PytestNaming(IReadOnlyList<string> files, IReadOnlyList<string> classes, IReadOnlyList<string> functions)
    {
        _files = files;
        _classes = classes;
        _functions = functions;
    }

    /// <summary>The naming <paramref name="settings"/> say - those of pytest's kind, each setting they set in place of the default.</summary>
    /// <param name="settings">The settings a file is read with (<see cref="CodeFileInput.Settings"/>).</param>
    public static PytestNaming Of(IReadOnlyList<ExtractSettings> settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        return settings.FirstOrDefault(one => one.Kind == Kind)?.Values is { } values
            ? new PytestNaming(values.GetValueOrDefault(Files) ?? Default._files, values.GetValueOrDefault(Classes) ?? Default._classes, values.GetValueOrDefault(Functions) ?? Default._functions)
            : Default;
    }

    /// <summary>
    /// Whether pytest collects tests from the module at <paramref name="path"/>, by its <c>python_files</c>: a pattern with no
    /// <c>/</c> matched to the file's name, one with a <c>/</c> to the end of its path that begins a directory, as pytest matches it
    /// to the whole path below any directory; one the reader cannot match (<see cref="Unmatchable"/>) matches none, its
    /// configuration's line marked a doubt. A file pytest is handed by its path it collects whatever its name, which no file says.
    /// </summary>
    /// <param name="path">The module's path, relative to the tree with forward separators.</param>
    public bool CollectsFile(string path)
    {
        ArgumentNullException.ThrowIfNull(path);

        return path.EndsWith(".py", StringComparison.Ordinal)
            && _files.Any(pattern => !Unmatchable(pattern) && (pattern.Contains('/', StringComparison.Ordinal) ? Matches("/" + path, "*/" + pattern) : Matches(CodeGraphIds.FileName(path), pattern)));
    }

    /// <summary>Whether pytest collects a class named <paramref name="name"/> as a test class, by its <c>python_classes</c>, where it is none of unittest's.</summary>
    /// <param name="name">The class's name.</param>
    public bool CollectsClass(string name) => Named(_classes, name);

    /// <summary>Whether pytest collects a function, or a method of a class it collects, named <paramref name="name"/> as a test, by its <c>python_functions</c>.</summary>
    /// <param name="name">The function's name.</param>
    public bool CollectsFunction(string name) => Named(_functions, name);

    /// <summary>
    /// Whether <paramref name="pattern"/>, a <c>python_files</c> pattern, is one the reader cannot match to a path of the tree:
    /// one written from the root of a disk - a <c>/</c> or a drive first - which no path of the tree is below; and one that holds a
    /// <c>\</c>, a separator of the path where pytest runs on Windows and a character of a name elsewhere.
    /// </summary>
    /// <param name="pattern">The pattern.</param>
    public static bool Unmatchable(string pattern)
    {
        ArgumentNullException.ThrowIfNull(pattern);

        return pattern.Contains('\\', StringComparison.Ordinal)
            || (pattern.Length > 0 && pattern[0] == '/')
            || (pattern.Length > 1 && pattern[1] == ':' && char.IsAsciiLetter(pattern[0]));
    }

    /// <summary>
    /// Whether <paramref name="text"/> matches <paramref name="pattern"/> as Python's <c>fnmatch.fnmatchcase</c> matches it: a
    /// <c>*</c> any run of characters, a <c>/</c> among them; a <c>?</c> any one; a <c>[...]</c> one of those it holds, or of none
    /// after a <c>!</c> - a <c>]</c> right after its <c>[</c> or <c>[!</c> one of them, and two characters a <c>-</c> stands between
    /// each from the first to the second - and a <c>[</c> that no <c>]</c> closes itself; any other character itself. A failed match
    /// goes back to the last <c>*</c> met, one character further each time: a step for each character tried.
    /// </summary>
    /// <param name="text">The name or the path.</param>
    /// <param name="pattern">The pattern.</param>
    public static bool Matches(string text, string pattern)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(pattern);

        var at = 0;
        var from = 0;
        var star = -1;
        var starAt = 0;

        while (at < text.Length)
        {
            Work.Step();

            if (from < pattern.Length && pattern[from] == '*')
            {
                star = ++from;
                starAt = at;
            }
            else if (from < pattern.Length && One(pattern, from, text[at], out var next))
            {
                from = next;
                at++;
            }
            else if (star >= 0)
            {
                from = star;
                at = ++starAt;
            }
            else
            {
                return false;
            }
        }

        while (from < pattern.Length && pattern[from] == '*')
        {
            from++;
        }

        return from == pattern.Length;
    }

    /// <summary>Whether <paramref name="name"/> begins with one of <paramref name="options"/>, or matches one that holds a pattern's character, as pytest reads each.</summary>
    private static bool Named(IReadOnlyList<string> options, string name)
    {
        ArgumentNullException.ThrowIfNull(name);

        return options.Any(option => name.StartsWith(option, StringComparison.Ordinal) || (option.AsSpan().IndexOfAny('*', '?', '[') >= 0 && Matches(name, option)));
    }

    /// <summary>
    /// Whether the part of <paramref name="pattern"/> at <paramref name="from"/> - no <c>*</c> - matches the one character
    /// <paramref name="character"/>, and where the part after it begins (<paramref name="next"/>).
    /// </summary>
    private static bool One(string pattern, int from, char character, out int next)
    {
        if (pattern[from] == '?')
        {
            next = from + 1;
            return true;
        }

        if (pattern[from] == '[' && Close(pattern, from) is { } close)
        {
            next = close + 1;
            var first = from + 1;
            var negated = first < close && pattern[first] == '!';
            var inside = false;

            for (var member = negated ? first + 1 : first; member < close; member++)
            {
                if (member + 2 < close && pattern[member + 1] == '-')
                {
                    inside |= pattern[member] <= character && character <= pattern[member + 2];
                    member += 2;
                }
                else
                {
                    inside |= pattern[member] == character;
                }
            }

            return inside != negated;
        }

        next = from + 1;
        return pattern[from] == character;
    }

    /// <summary>The place of the <c>]</c> that closes the <c>[</c> at <paramref name="open"/>, as fnmatch finds it; <see langword="null"/> where none does.</summary>
    private static int? Close(string pattern, int open)
    {
        var at = open + 1;

        if (at < pattern.Length && pattern[at] == '!')
        {
            at++;
        }

        if (at < pattern.Length && pattern[at] == ']')
        {
            at++;
        }

        var close = pattern.IndexOf(']', at);
        return close >= 0 ? close : null;
    }
}
