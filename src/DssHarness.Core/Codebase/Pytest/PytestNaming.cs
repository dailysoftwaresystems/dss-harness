namespace DssHarness.Core.Codebase.Pytest;

/// <summary>
/// What pytest collects tests by, as the settings of its kind (<see cref="Kind"/>) name it - of every configuration of pytest's a
/// run may take for a file (<see cref="CodeGraphSettings"/>, <see cref="FileSettings"/>), each read where pytest reads its options
/// (<see cref="PytestConfiguration.PytestTables"/>) and each whole, for pytest takes the first it finds from where a run starts and reads all
/// of it: <c>python_files</c>, the patterns a module is matched to - its name, or its whole path where a pattern holds a <c>/</c>;
/// <c>python_classes</c> and <c>python_functions</c>, each a prefix of a class's or a function's name, or a pattern of it where it
/// holds a <c>*</c>, a <c>?</c> or a <c>[</c>. An empty list is no pattern, which collects nothing by it; a setting a configuration
/// does not set is pytest's default - test_*.py and *_test.py, Test, test - and so is each of a run that finds none. A module is
/// a test module where one of the runs collects it, and its classes and functions tests where one of those runs names them; a
/// class's methods are named by every run of any file of the tree besides (<see cref="Members"/>), for a class built on it may
/// stand in any file, and its runs run what it inherits by their own naming. Each
/// pattern is matched as pytest matches it (pytest 9.2.0's <c>path_matches_patterns</c>, <c>fnmatch_ex</c> and
/// <c>_matches_prefix_or_glob_option</c>): by Python's <c>fnmatch.fnmatch</c>, which keeps letters' case as written on Linux and
/// macOS and ignores it on Windows - one tree is tested on either, so a pattern matches either way (<see cref="Fnmatch"/>) - and a
/// prefix by <c>startswith</c>, case as written everywhere.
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

    // pytest's defaults of each, set before Default, which is made of them.

    /// <summary>pytest's own <c>python_files</c>, where its configuration sets none.</summary>
    public static IReadOnlyList<string> DefaultFiles { get; } = ["test_*.py", "*_test.py"];

    private static readonly string[] DefaultClasses = ["Test"];
    private static readonly string[] DefaultFunctions = ["test"];

    /// <summary>The settings pytest's configuration says its naming by, each a word list.</summary>
    public static IReadOnlyList<string> Settings { get; } = [Files, Classes, Functions];

    /// <summary>pytest's own words of each of <see cref="Settings"/>.</summary>
    public static IReadOnlyList<IReadOnlyList<string>> Defaults { get; } = [DefaultFiles, DefaultClasses, DefaultFunctions];

    /// <summary>pytest's own naming, where its configuration sets none.</summary>
    public static PytestNaming Default { get; } = new([new Run(DefaultFiles, DefaultClasses, DefaultFunctions)], null);

    /// <summary>The naming of each run that may collect the file, each whole.</summary>
    private readonly IReadOnlyList<Run> _runs;

    /// <summary>The naming of each run of any file of the tree, each whole: the file's own where none is given.</summary>
    private readonly IReadOnlyList<Run> _anywhere;

    private PytestNaming(IReadOnlyList<Run> runs, IReadOnlyList<Run>? anywhere) => (_runs, _anywhere) = (runs, anywhere ?? runs);

    /// <summary>
    /// The naming <paramref name="settings"/> say - of pytest's kind, of each configuration a run may take, each setting it does
    /// not set its default; pytest's defaults alone where they hold none of pytest's kind - with that of every run of any file of
    /// the tree (<see cref="FileSettings.Anywhere"/>), which names a class's methods (<see cref="Members"/>).
    /// </summary>
    /// <param name="settings">The settings a file is read with (<see cref="CodeFileInput.Settings"/>).</param>
    public static PytestNaming Of(IReadOnlyList<FileSettings> settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        if (settings.FirstOrDefault(one => one.Kind == Kind) is not { } given)
        {
            return Default;
        }

        IReadOnlyList<Run> runs = given.Runs.Count > 0 ? [.. given.Runs.Select(RunOf)] : Default._runs;
        return new PytestNaming(runs, given.Anywhere is { Count: > 0 } anywhere ? [.. anywhere.Select(RunOf)] : null);

        static Run RunOf(IReadOnlyDictionary<string, IReadOnlyList<string>> values)
            => new(values.GetValueOrDefault(Files) ?? DefaultFiles, values.GetValueOrDefault(Classes) ?? DefaultClasses, values.GetValueOrDefault(Functions) ?? DefaultFunctions);
    }

    /// <summary>
    /// The naming of every run of any file of the tree: what names a class's methods and the names it binds, for a class built on
    /// it may stand in any file, whose runs name what it inherits by their own naming - so a method one of them names is listed
    /// for a class built on it, wherever that stands, never left out.
    /// </summary>
    public PytestNaming Members => ReferenceEquals(_anywhere, _runs) ? this : new PytestNaming(_anywhere, null);

    /// <summary>
    /// Whether a run collects tests from the module at <paramref name="path"/>, by its <c>python_files</c>: a pattern with no
    /// <c>/</c> matched to the file's name, one with a <c>/</c> to the end of its path that begins a directory, as pytest matches it
    /// to the whole path below any directory, either way as fnmatch matches it on any system (<see cref="Fnmatch"/>); one the reader
    /// cannot match (<see cref="Unmatchable"/>) matches none, its configuration's line marked a doubt. A file pytest is handed by its
    /// path it collects whatever its name, which no file says.
    /// </summary>
    /// <param name="path">The module's path, relative to the tree with forward separators.</param>
    public bool CollectsFile(string path)
    {
        ArgumentNullException.ThrowIfNull(path);

        return _runs.Any(run => run.CollectsFile(path));
    }

    /// <summary>
    /// The naming of the file at <paramref name="path"/>: of the runs that collect it (<see cref="CollectsFile(string)"/>), whose classes
    /// and functions name its tests and which run its classes' members on them - of none where none does, for no run runs a
    /// member of a class of it on that class; what a class built on one runs it inherits by is every run's (<see cref="Members"/>).
    /// </summary>
    /// <param name="path">The module's path, relative to the tree with forward separators.</param>
    public PytestNaming Within(string path)
    {
        ArgumentNullException.ThrowIfNull(path);

        List<Run> collecting = [.. _runs.Where(run => run.CollectsFile(path))];
        return collecting.Count == _runs.Count ? this : new PytestNaming(collecting, _anywhere);
    }

    /// <summary>Whether a run collects a class named <paramref name="name"/> as a test class, by its <c>python_classes</c>, where it is none of unittest's.</summary>
    /// <param name="name">The class's name.</param>
    public bool CollectsClass(string name) => _runs.Any(run => Named(run.Classes, name));

    /// <summary>Whether a run collects a function, or a method of a class it collects, named <paramref name="name"/> as a test, by its <c>python_functions</c>.</summary>
    /// <param name="name">The function's name.</param>
    public bool CollectsFunction(string name) => _runs.Any(run => Named(run.Functions, name));

    /// <summary>
    /// Whether <paramref name="pattern"/>, a <c>python_files</c> pattern, is one the reader cannot match to a path of the tree:
    /// one written from a root of the machine (<see cref="CodeGraphTreeRoot.IsRooted"/>), which no path of the tree is below; and one that holds a
    /// <c>\</c>, a separator of the path where pytest runs on Windows and a character of a name elsewhere.
    /// </summary>
    /// <param name="pattern">The pattern.</param>
    public static bool Unmatchable(string pattern)
    {
        ArgumentNullException.ThrowIfNull(pattern);

        return pattern.Contains('\\', StringComparison.Ordinal) || CodeGraphTreeRoot.IsRooted(pattern);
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

    /// <summary>
    /// Whether <paramref name="text"/> matches <paramref name="pattern"/> as Python's <c>fnmatch.fnmatch</c> matches it on some system:
    /// letters' case as written (<see cref="Matches"/>), as on Linux and macOS, or each side in lower case first, as
    /// <c>os.path.normcase</c> makes it on Windows - which also makes each <c>/</c> a <c>\</c> on both sides alike.
    /// </summary>
    /// <param name="text">The name or the path.</param>
    /// <param name="pattern">The pattern.</param>
    public static bool Fnmatch(string text, string pattern)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(pattern);

        return Matches(text, pattern) || Matches(text.ToLowerInvariant(), pattern.ToLowerInvariant());
    }

    /// <summary>
    /// Whether <paramref name="text"/> matches <paramref name="pattern"/> as Python's <c>fnmatch.fnmatch</c> matches it on every
    /// system, where neither holds a separator: letters' case as written (<see cref="Matches"/>), as on Linux and macOS, and each
    /// side in lower case first, as on Windows.
    /// </summary>
    /// <param name="text">The name.</param>
    /// <param name="pattern">The pattern.</param>
    public static bool FnmatchEverywhere(string text, string pattern)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(pattern);

        return Matches(text, pattern) && Matches(text.ToLowerInvariant(), pattern.ToLowerInvariant());
    }

    /// <summary>What one run collects tests by: each setting as its configuration sets it, else pytest's default.</summary>
    /// <param name="Files">The patterns of its modules.</param>
    /// <param name="Classes">The prefixes and patterns of its classes.</param>
    /// <param name="Functions">The prefixes and patterns of its functions and methods.</param>
    private sealed record Run(IReadOnlyList<string> Files, IReadOnlyList<string> Classes, IReadOnlyList<string> Functions)
    {
        /// <summary>
        /// Whether the run collects the module at <paramref name="path"/>, by <see cref="Files"/> (<see cref="PytestNaming.CollectsFile(string, IReadOnlyList{string})"/>) -
        /// a package's <c>__init__.py</c> as any other module: pytest 7 matched one only to make its package's collector, whose
        /// module it collected where <c>python_files</c> names it, and 8 and 9 collect it so alone.
        /// </summary>
        public bool CollectsFile(string path) => PytestNaming.CollectsFile(path, Files);
    }

    /// <summary>
    /// Whether the <c>python_files</c> <paramref name="patterns"/> name the module at <paramref name="path"/>: a pattern with no
    /// <c>/</c> matched to the file's name, one with a <c>/</c> to the end of its path that begins a directory, either way as
    /// fnmatch matches it on any system (<see cref="Fnmatch"/>); one the reader cannot match (<see cref="Unmatchable"/>) none.
    /// The one reading of a module's name by them.
    /// </summary>
    /// <param name="path">The module's path, relative to the tree with forward separators.</param>
    /// <param name="patterns">The patterns.</param>
    public static bool CollectsFile(string path, IReadOnlyList<string> patterns)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(patterns);

        return path.EndsWith(".py", StringComparison.Ordinal)
            && patterns.Any(pattern => !Unmatchable(pattern) && (pattern.Contains('/', StringComparison.Ordinal) ? Fnmatch("/" + path, "*/" + pattern) : Fnmatch(CodeGraphIds.FileName(path), pattern)));
    }

    /// <summary>
    /// Whether <paramref name="name"/> begins with one of <paramref name="options"/>, letters' case as written, or matches one that
    /// holds a pattern's character as fnmatch matches it on some system (<see cref="Fnmatch"/>), as pytest reads each; none where
    /// <paramref name="options"/> is empty.
    /// </summary>
    private static bool Named(IReadOnlyList<string> options, string name)
    {
        ArgumentNullException.ThrowIfNull(name);

        return options.Any(option => name.StartsWith(option, StringComparison.Ordinal) || (option.AsSpan().IndexOfAny('*', '?', '[') >= 0 && Fnmatch(name, option)));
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
