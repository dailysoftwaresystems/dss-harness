using DssHarness.Core.Codebase.Languages.Scanning;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// How Dart makes a path, in the names <see cref="ScanPaths"/> reads one by: texts joined by <c>+</c>, written side by
/// side and by their own holes; what a call of <c>package:path</c>'s means, and a <c>Glob</c> of <c>package:glob</c>'s,
/// each told by what the file imports (<see cref="DartImportedLibrary"/>), so a list's <c>join</c> and another package's make
/// none; and <c>dart:io</c>'s classes and <c>Uri</c>, whatever prefix they stand after, with the members of a path that
/// keep it, climb from it or list it. Nothing Dart writes stands for the file's own folder: <c>Platform.script</c> is
/// the program's, and <c>Directory.current</c> where it runs, so each is a value not seen.
/// </summary>
internal static class DartPaths
{
    /// <summary>What a call of a function of <c>package:path</c>'s means.</summary>
    private static readonly Dictionary<string, ScanPathMeaning> Functions = new(StringComparer.Ordinal)
    {
        ["join"] = ScanPathMeaning.Joins,
        ["absolute"] = ScanPathMeaning.Joins,
        ["dirname"] = ScanPathMeaning.Directory,
        ["normalize"] = ScanPathMeaning.Keeps,
        ["canonicalize"] = ScanPathMeaning.Keeps,
        ["relative"] = ScanPathMeaning.Keeps,
        ["fromUri"] = ScanPathMeaning.Keeps,
        ["toUri"] = ScanPathMeaning.Keeps,
    };

    /// <summary>What <c>package:path</c> gives its functions again by, each by the paths of one kind of system: <c>p.posix.join</c>.</summary>
    private static readonly HashSet<string> Contexts = new(StringComparer.Ordinal) { "context", "posix", "url", "windows" };

    /// <summary>What a call means that makes a value of a type, or asks one of a value the type gives, by the type's name on.</summary>
    private static readonly Dictionary<string, ScanPathMeaning> Types = new(StringComparer.Ordinal)
    {
        ["File"] = ScanPathMeaning.Keeps,
        ["File.fromUri"] = ScanPathMeaning.Keeps,
        ["Directory"] = ScanPathMeaning.Keeps,
        ["Directory.fromUri"] = ScanPathMeaning.Keeps,
        ["Link"] = ScanPathMeaning.Keeps,
        ["Link.fromUri"] = ScanPathMeaning.Keeps,
        ["Uri.file"] = ScanPathMeaning.Keeps,
        ["Uri.directory"] = ScanPathMeaning.Keeps,

        // Where each begins is not seen: its argument is all the code says of the path.
        ["Platform.script.resolve"] = ScanPathMeaning.Joins,
        ["Uri.base.resolve"] = ScanPathMeaning.Joins,
    };

    /// <summary>Dart's words that are no operand and end none.</summary>
    private static readonly HashSet<string> Keywords = new(StringComparer.Ordinal)
    {
        "as", "assert", "break", "case", "catch", "class", "continue", "default", "do", "else", "enum", "extends", "final", "finally", "for",
        "if", "in", "is", "rethrow", "return", "switch", "throw", "try", "var", "void", "while", "with", "yield",
    };

    private static readonly HashSet<string> Concatenates = new(StringComparer.Ordinal) { "+" };
    private static readonly HashSet<string> Parts = new(StringComparer.Ordinal) { ".", "?." };
    private static readonly HashSet<string> Prefixes = new(StringComparer.Ordinal) { "new", "const", "await" };

    /// <summary>How a file makes a path.</summary>
    /// <param name="paths">How it names what <c>package:path</c> gives it.</param>
    /// <param name="globs">How it names what <c>package:glob</c> gives it.</param>
    public static ScanPathRules Of(DartImportedLibrary paths, DartImportedLibrary globs) => new(
        names => names[^1] switch
        {
            // A type's name leaves out one name before it at most, so no longer chain is Platform's.
            "pathSeparator" when names.Count <= 3 && Typed(names) == "Platform.pathSeparator" => "/",
            "separator" when Own(paths, names) is not null => "/",
            _ => null,
        },
        names => Own(paths, names) is { } function && Functions.TryGetValue(function, out var made) ? made
            : globs.Named(names) is ["Glob"] ? ScanPathMeaning.Matches
            : Types.TryGetValue(Typed(names), out var meant) ? meant
            : names is [.., "uri", "resolve"] ? ScanPathMeaning.Joins
            : null,
        Member)
    {
        Concatenates = Concatenates,
        Parts = Parts,
        Prefixes = Prefixes,
        Keywords = Keywords,
        Adjacent = true,
    };

    /// <summary>What a member of a path means. A directory lists what it holds directly, and all below it where it is told to: the code may go on into either.</summary>
    private static ScanPathMeaning? Member(string name, bool called) => (name, called) switch
    {
        ("parent", false) => ScanPathMeaning.Directory,
        ("absolute" or "path" or "uri", false) => ScanPathMeaning.Keeps,
        ("toFilePath" or "resolveSymbolicLinks" or "resolveSymbolicLinksSync", true) => ScanPathMeaning.Keeps,
        ("list" or "listSync", true) => ScanPathMeaning.Lists,
        _ => null,
    };

    /// <summary>
    /// The name of <c>package:path</c>'s the chain <paramref name="names"/> names, past its prefix and its contexts;
    /// <see langword="null"/> where it names none. Its names are gone through from the last back, no further than the
    /// first that is no context: so where each of a chain's first names is asked in turn, a run of contexts is gone
    /// through by the one ask that ends just past it, and a chain costs what it writes: each name looked at a step the
    /// chain counts.
    /// </summary>
    private static string? Own(DartImportedLibrary paths, IReadOnlyList<string> names)
    {
        var at = names.Count - 2;

        while (at >= 0 && Contexts.Contains(names[at]))
        {
            at--;
        }

        return paths.Begins(names) is { } begins && at < begins ? names[^1] : null;
    }

    /// <summary>The chain <paramref name="names"/> joined by dots, from its type's name on where that stands after one name more, an import's prefix: <c>File</c> for <c>io.File</c>.</summary>
    private static string Typed(IReadOnlyList<string> names)
        => string.Join('.', names.Count > 1 && !DartReading.IsTypeName(names[0]) && DartReading.IsTypeName(names[1]) ? names.Skip(1) : names);
}
