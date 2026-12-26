using DssHarness.Core.Codebase.Languages.Scanning;
using DssHarness.Core.Codebase.Lexing;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// The paths one C or C++ file's code makes, through <see cref="ScanPaths"/>. In both languages texts side by side are
/// one, a macro's name among them; <c>__FILE__</c> is the file itself; and POSIX's and Windows' calls list a folder or
/// look for a pattern. In C++ <c>+</c> puts texts end to end, <c>/</c> and <c>/=</c> join paths, and so do the types,
/// calls and members of its <c>filesystem</c> library and of Boost's - told by the namespace before them, by a name the
/// file gives that namespace or one of its types, or by what the file takes from it with a <c>using</c>, so an unrelated
/// <c>path(...)</c> makes none.
/// </summary>
internal sealed class CFamilyPaths
{
    /// <summary>What a call of a function of the system's means, by its name alone.</summary>
    private static readonly Dictionary<string, ScanPathMeaning> Functions = new(StringComparer.Ordinal)
    {
        ["realpath"] = ScanPathMeaning.Keeps,
        ["canonicalize_file_name"] = ScanPathMeaning.Keeps,
        ["dirname"] = ScanPathMeaning.Directory,

        // Each gives a folder's names, which the code may go on into.
        ["opendir"] = ScanPathMeaning.Lists,
        ["scandir"] = ScanPathMeaning.Lists,
        ["ftw"] = ScanPathMeaning.Lists,
        ["nftw"] = ScanPathMeaning.Lists,

        ["glob"] = ScanPathMeaning.Matches,
        ["FindFirstFile"] = ScanPathMeaning.Matches,
        ["FindFirstFileA"] = ScanPathMeaning.Matches,
        ["FindFirstFileW"] = ScanPathMeaning.Matches,
        ["FindFirstFileEx"] = ScanPathMeaning.Matches,
        ["FindFirstFileExA"] = ScanPathMeaning.Matches,
        ["FindFirstFileExW"] = ScanPathMeaning.Matches,
        ["_findfirst"] = ScanPathMeaning.Matches,
        ["_findfirst32"] = ScanPathMeaning.Matches,
        ["_findfirst64"] = ScanPathMeaning.Matches,
        ["_wfindfirst"] = ScanPathMeaning.Matches,
        ["_wfindfirst32"] = ScanPathMeaning.Matches,
        ["_wfindfirst64"] = ScanPathMeaning.Matches,
    };

    /// <summary>What making a value of a type of the filesystem library means, and what a call of a function of it does.</summary>
    private static readonly Dictionary<string, ScanPathMeaning> Library = new(StringComparer.Ordinal)
    {
        ["path"] = ScanPathMeaning.Keeps,
        ["u8path"] = ScanPathMeaning.Keeps,
        ["absolute"] = ScanPathMeaning.Keeps,
        ["canonical"] = ScanPathMeaning.Keeps,
        ["weakly_canonical"] = ScanPathMeaning.Keeps,
        ["system_complete"] = ScanPathMeaning.Keeps,
        ["directory_iterator"] = ScanPathMeaning.Lists,
        ["recursive_directory_iterator"] = ScanPathMeaning.Lists,
    };

    /// <summary>The standard library's types of a text.</summary>
    private static readonly HashSet<string> Texts = new(StringComparer.Ordinal)
    {
        "string", "wstring", "u8string", "u16string", "u32string", "string_view", "wstring_view", "u8string_view", "u16string_view", "u32string_view",
    };

    /// <summary>The members of a path, and of a text, that give it as it is, whole or cleaned.</summary>
    private static readonly HashSet<string> Kept = new(StringComparer.Ordinal)
    {
        "c_str", "data", "str", "native", "string", "wstring", "u8string", "u16string", "u32string",
        "generic_string", "generic_wstring", "generic_u8string", "generic_u16string", "generic_u32string",
        "lexically_normal", "make_preferred",
    };

    /// <summary>Windows' macros that make a text wide where a build does, and change nothing else of it.</summary>
    private static readonly string[] Widening = ["TEXT", "_TEXT", "_T"];

    /// <summary>
    /// The words that are no operand and end none, of both languages, so that no text after <c>extern</c> and no
    /// parenthesis after <c>return</c> is part of a value. A name that a program may declare in one of them is an operand
    /// of no path in the other.
    /// </summary>
    internal static readonly HashSet<string> Keywords = Words();

    /// <summary>How C makes a path, but for what <c>__FILE__</c> is and what a call means.</summary>
    private static readonly ScanPathRules OfC = new(_ => null, _ => null, (_, _) => null)
    {
        Starts = ["__FILE__"],
        Adjacent = true,
        AdjacentNames = true,
        Keywords = Keywords,
        Prefixes = new HashSet<string>(Widening, StringComparer.Ordinal),
    };

    /// <summary>How C++ does.</summary>
    private static readonly ScanPathRules OfCpp = OfC with
    {
        Member = (name, called) => !called ? null
            : name is "parent_path" or "remove_filename" ? ScanPathMeaning.Directory
            : Kept.Contains(name) ? ScanPathMeaning.Keeps
            : null,
        Concatenates = new HashSet<string>(StringComparer.Ordinal) { "+" },
        Divides = new HashSet<string>(StringComparer.Ordinal) { "/" },
        Parts = new HashSet<string>(StringComparer.Ordinal) { "::", ".", "->" },
        Prefixes = new HashSet<string>([.. Widening, "new"], StringComparer.Ordinal),
    };

    private readonly ScanExtract _extract;
    private readonly ScanPaths _paths;
    private readonly string _file;
    private readonly bool _cpp;

    /// <summary>
    /// The last names of the namespaces that are the filesystem library: its own, each alias the file gives it, and
    /// <c>fs</c>, the name everyone gives it, where the file does not say that is another's.
    /// </summary>
    private readonly HashSet<string> _libraries = new(StringComparer.Ordinal) { "filesystem", "fs" };

    /// <summary>What each name the file takes from the library, or gives to a type of it, means: each is written alone.</summary>
    private readonly Dictionary<string, ScanPathMeaning> _taken = new(StringComparer.Ordinal);

    /// <summary>Whether the file takes every name of the library.</summary>
    private bool _all;

    /// <summary>The paths of the file <paramref name="path"/>.</summary>
    /// <param name="extract">The file's extract, which each path is added to.</param>
    /// <param name="path">The file's path, relative to the tree's root with forward separators.</param>
    /// <param name="cpp">Whether it is C++.</param>
    public CFamilyPaths(ScanExtract extract, string path, bool cpp)
    {
        _extract = extract;
        _cpp = cpp;
        _file = PathText.Join(PathText.Here, CodeGraphIds.FileName(path));
        _paths = new ScanPaths(extract, path, (cpp ? OfCpp : OfC) with { Value = Value, Call = Call });
    }

    /// <summary>Says the file names a namespace <paramref name="name"/>: the one <paramref name="target"/> names, joined by dots, or one of its own where that is <see langword="null"/>.</summary>
    /// <param name="name">The name.</param>
    /// <param name="target">The namespace it is an alias of, by its names joined by dots; <see langword="null"/> where it is declared.</param>
    public void Namespace(string name, string? target)
    {
        if (target is not null && IsLibrary(target))
        {
            _libraries.Add(name);
        }
        else if (name != "filesystem")
        {
            // std's own filesystem is declared so by whoever writes one in its place.
            _libraries.Remove(name);
        }
    }

    /// <summary>Says the file writes every name of the namespace <paramref name="target"/> alone.</summary>
    /// <param name="target">The namespace, by its names joined by dots.</param>
    public void UsingAll(string target) => _all |= IsLibrary(target);

    /// <summary>Says the file writes <paramref name="name"/> for what <paramref name="target"/> names.</summary>
    /// <param name="name">The name.</param>
    /// <param name="target">What it is taken from a namespace as, or an alias of, by its names joined by dots.</param>
    public void Using(string name, string target)
    {
        if (OfLibrary(target.Split('.')) is { } meaning)
        {
            _taken[name] = meaning;
        }
    }

    /// <summary>
    /// Whether the string at <paramref name="at"/> is part of a path the code of <paramref name="from"/> makes, which the
    /// first string of it adds to the extract: asked once for each string the reader reads.
    /// </summary>
    /// <param name="scan">The text.</param>
    /// <param name="at">The index of a string.</param>
    /// <param name="from">The key of the node whose code holds it.</param>
    public bool Joins(ScannedText scan, int at, QualifiedName from)
    {
        if (IsTextAlone(scan, at))
        {
            return false;
        }

        if (_paths.Joins(scan, at, from))
        {
            return true;
        }

        if (!_cpp || scan.Value(at) is not { } text || Alone(scan, at, text) is not var (names, below) || PathText.Of(names, scan[at].Line, from, below) is not { } path)
        {
            return false;
        }

        _extract.Path(path);
        return true;
    }

    /// <summary>
    /// Adds to the extract the path the code of <paramref name="from"/> makes of the file itself, where the name at
    /// <paramref name="at"/> begins it (<see cref="ScanPaths.Begins"/>): asked once for each name the reader reads.
    /// </summary>
    /// <param name="scan">The text.</param>
    /// <param name="at">The index of a name.</param>
    /// <param name="from">The key of the node whose code holds it.</param>
    public void Begins(ScannedText scan, int at, QualifiedName from) => _paths.Begins(scan, at, from);

    private static HashSet<string> Words()
    {
        var words = new HashSet<string>(
            [
                .. CFamilyReading.CppKeywords, .. CFamilyReading.StatementWords, .. CFamilyReading.Builtins, .. CFamilyReading.Specifiers, .. CFamilyReading.Trailers,
                .. Widening, "and_eq", "bitand", "bitor", "compl", "not_eq", "or_eq", "xor", "xor_eq", "export", "__volatile__", "__const",
            ],
            StringComparer.Ordinal);

        words.ExceptWith(["this", "nullptr", "true", "false"]);
        return words;
    }

    /// <summary>What a chain of names stands for by itself: the file itself, and the separator of the library's paths.</summary>
    private string? Value(IReadOnlyList<string> names) => names is ["__FILE__"] ? _file : names[^1] == "preferred_separator" ? "/" : null;

    /// <summary>What a call of a chain of names means: a system's function's, a text's own type's, or one of the library's.</summary>
    private ScanPathMeaning? Call(IReadOnlyList<string> names)
        => names.Count == 1 && Functions.TryGetValue(names[0], out var meaning) ? meaning
            : !_cpp ? null
            : IsText(names) ? ScanPathMeaning.Keeps
            : OfLibrary(names);

    private static bool IsText(IReadOnlyList<string> names) => Texts.Contains(names[^1]) && (names.Count == 1 || names[^2] == "std");

    private bool IsLibrary(string target) => _libraries.Contains(target[(target.LastIndexOf('.') + 1)..]);

    /// <summary>What a chain of names means as a type or a function of the library; <see langword="null"/> where it names none of it.</summary>
    private ScanPathMeaning? OfLibrary(IReadOnlyList<string> names)
        => names.Count == 1 && _taken.TryGetValue(names[0], out var meaning) ? meaning
            : (names.Count == 1 ? _all : _libraries.Contains(names[^2])) && Library.TryGetValue(names[^1], out meaning) ? meaning
            : null;

    /// <summary>
    /// Whether the string at <paramref name="at"/> is all that a text's own type is given - <c>std::string("data")</c> -
    /// with no operator beside it, and no call around it that makes a path: one text, which names no folder for having
    /// been made so.
    /// </summary>
    private bool IsTextAlone(ScannedText scan, int at)
    {
        var open = scan.Previous(at);

        if (!_cpp || !scan.Is(open, "(") || scan.Match(open) != scan.Next(at) || Chain(scan, scan.Previous(open)) is not ({ Count: > 0 } type, var first) || !IsText(type))
        {
            return false;
        }

        // Past what gives the text as it is: std::string("data").c_str().
        var last = scan.Match(open);

        while (scan.Is(scan.Next(last), ".") && scan.Next(scan.Next(last)) is var member && scan.IsName(member) && Kept.Contains(scan.Text(member)) && scan.Match(scan.Next(member)) is var close && close > member)
        {
            last = close;
        }

        var (before, after) = (scan.Previous(first), scan.Next(last));

        return !(IsOperator(scan, before) || IsOperator(scan, after))
            && !(scan.Is(before, "(") && Chain(scan, scan.Previous(before)) is ({ Count: > 0 } around, _) && !IsText(around) && Call(around) is not null);
    }

    private static bool IsOperator(ScannedText scan, int at) => scan.Is(at, "+") || scan.Is(at, "/");

    /// <summary>
    /// The path the one string at <paramref name="at"/>, whose value is <paramref name="text"/>, is made by what no call
    /// says - <c>p /= "data"</c>, a value not seen before it; <c>fs::path p = "data"</c>, <c>p("data")</c> or
    /// <c>p{"data"}</c>; <c>fs::path{"data"}</c> - and what is listed of it: everything, where that type lists a folder.
    /// <see langword="null"/> where it is made none.
    /// </summary>
    private (string Names, string? Below)? Alone(ScannedText scan, int at, string text)
    {
        var (before, after) = (scan.Previous(at), scan.Next(at));
        var given = scan.Is(before, "=") && (scan.Is(after, ";") || scan.Is(after, ",") || scan.Is(after, ")"));

        if (given && scan.Is(scan.Previous(before), "/"))
        {
            return (PathText.Join(PathText.Unseen, text), null);
        }

        var braced = scan.Is(before, "{") && scan.Match(before) == after;

        if (!given && !braced && !(scan.Is(before, "(") && scan.Match(before) == after))
        {
            return null;
        }

        // The type itself before its braces, or before the name of the variable that is declared of it.
        var name = scan.Previous(before);
        var made = braced ? TypeAt(scan, name) : null;

        if (made is null && scan.IsName(name))
        {
            var type = scan.Previous(name);

            while (scan.Is(type, "&") || scan.Is(type, "const"))
            {
                type = scan.Previous(type);
            }

            made = TypeAt(scan, type);
        }

        return made is { } meaning ? (text, meaning == ScanPathMeaning.Lists ? "**" : null) : null;
    }

    /// <summary>What making a value of the library's type whose name ends at <paramref name="last"/> means; <see langword="null"/> where none of its types' does.</summary>
    private ScanPathMeaning? TypeAt(ScannedText scan, int last)
        => Chain(scan, last) is ({ Count: > 0 } names, _) ? OfLibrary(names) : null;

    /// <summary>The names joined by <c>::</c> that end at <paramref name="last"/>, and where the first of them is; none where no name is there.</summary>
    private static (List<string> Names, int First) Chain(ScannedText scan, int last)
    {
        var names = new List<string>();
        var first = last;

        for (var at = last; scan.IsName(at); at = scan.Previous(scan.Previous(at)))
        {
            names.Add(scan.Text(at));
            first = at;

            if (!scan.Is(scan.Previous(at), "::"))
            {
                break;
            }
        }

        // Read from its end, last first.
        names.Reverse();
        return (names, first);
    }
}
