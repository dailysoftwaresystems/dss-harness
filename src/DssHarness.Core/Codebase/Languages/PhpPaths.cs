using DssHarness.Core.Codebase.Languages.Scanning;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// How PHP makes a path, in the names <see cref="ScanPaths"/> reads one by: texts joined by <c>.</c> and by their own
/// holes; what its magic constants stand for; and what a call of its own functions and classes means, of Symfony's
/// <c>Path</c>, and of Laravel's path helpers and <c>File</c> - each told by the whole name the file's <c>use</c>
/// declarations give it, whatever its case, so an unrelated <c>join</c> or <c>files</c> makes no path. A member of a value
/// makes none: which class it is of is not told by its name.
/// </summary>
internal static class PhpPaths
{
    /// <summary>
    /// What a call of a function means, by its whole name - that of the Safe library's, which wraps it, without its
    /// namespace. A helper of Laravel's is its arguments alone: which folder of the application they are in is not seen.
    /// </summary>
    private static readonly Dictionary<string, ScanPathMeaning> Functions = new(StringComparer.OrdinalIgnoreCase)
    {
        ["dirname"] = ScanPathMeaning.Directory,
        ["realpath"] = ScanPathMeaning.Keeps,
        ["glob"] = ScanPathMeaning.Matches,

        // Each gives a folder's names, which the code may go on into.
        ["scandir"] = ScanPathMeaning.Lists,
        ["opendir"] = ScanPathMeaning.Lists,
        ["dir"] = ScanPathMeaning.Lists,

        ["app_path"] = ScanPathMeaning.Joins,
        ["base_path"] = ScanPathMeaning.Joins,
        ["config_path"] = ScanPathMeaning.Joins,
        ["database_path"] = ScanPathMeaning.Joins,
        ["lang_path"] = ScanPathMeaning.Joins,
        ["public_path"] = ScanPathMeaning.Joins,
        ["resource_path"] = ScanPathMeaning.Joins,
        ["storage_path"] = ScanPathMeaning.Joins,
    };

    /// <summary>What making a value of a class means, by its whole name.</summary>
    private static readonly Dictionary<string, ScanPathMeaning> Types = new(StringComparer.OrdinalIgnoreCase)
    {
        ["SplFileInfo"] = ScanPathMeaning.Keeps,
        ["SplFileObject"] = ScanPathMeaning.Keeps,
        ["DirectoryIterator"] = ScanPathMeaning.Lists,
        ["FilesystemIterator"] = ScanPathMeaning.Lists,
        ["RecursiveDirectoryIterator"] = ScanPathMeaning.Lists,
        ["GlobIterator"] = ScanPathMeaning.Matches,
    };

    /// <summary>What a call of a class's own function means, by the class's whole name, a dot and the function's.</summary>
    private static readonly Dictionary<string, ScanPathMeaning> Members = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Symfony.Component.Filesystem.Path.join"] = ScanPathMeaning.Joins,
        ["Symfony.Component.Filesystem.Path.canonicalize"] = ScanPathMeaning.Keeps,
        ["Symfony.Component.Filesystem.Path.normalize"] = ScanPathMeaning.Keeps,
        ["Symfony.Component.Filesystem.Path.getDirectory"] = ScanPathMeaning.Directory,
        ["Webmozart.PathUtil.Path.join"] = ScanPathMeaning.Joins,
        ["Webmozart.PathUtil.Path.canonicalize"] = ScanPathMeaning.Keeps,
        ["Webmozart.PathUtil.Path.normalize"] = ScanPathMeaning.Keeps,
        ["Webmozart.PathUtil.Path.getDirectory"] = ScanPathMeaning.Directory,
        ["Illuminate.Support.Facades.File.files"] = ScanPathMeaning.ListsFiles,
        ["Illuminate.Support.Facades.File.allFiles"] = ScanPathMeaning.Lists,
        ["Illuminate.Support.Facades.File.directories"] = ScanPathMeaning.Lists,
        ["Illuminate.Support.Facades.File.glob"] = ScanPathMeaning.Matches,
    };

    /// <summary>
    /// The words that are no operand and end none, whatever their case. What is written as a call is - <c>array(...)</c>,
    /// <c>isset(...)</c>, <c>exit(...)</c>, <c>match (...)</c> - is no such word: its parentheses hold values of their own.
    /// </summary>
    private static readonly HashSet<string> Keywords = new(StringComparer.OrdinalIgnoreCase)
    {
        "abstract", "and", "as", "break", "case", "catch", "class", "clone", "const", "continue", "default", "do", "echo", "else", "elseif",
        "extends", "final", "finally", "fn", "for", "foreach", "function", "global", "goto", "if", "implements", "include", "include_once",
        "instanceof", "insteadof", "interface", "or", "print", "private", "protected", "public", "require", "require_once", "return", "switch",
        "throw", "trait", "try", "use", "var", "while", "xor", "yield",
    };

    /// <summary>PHP's own folder and file, in the two cases they are written in.</summary>
    private static readonly string[] Starts = ["__DIR__", "__FILE__", "__dir__", "__file__"];

    private static readonly HashSet<string> Concatenates = new(StringComparer.Ordinal) { "." };
    private static readonly HashSet<string> Parts = new(StringComparer.Ordinal) { "->", "?->", "::" };
    private static readonly HashSet<string> Prefixes = new(StringComparer.OrdinalIgnoreCase) { "new" };

    /// <summary>How the file at <paramref name="file"/> makes a path.</summary>
    /// <param name="file">The file's path.</param>
    /// <param name="function">The whole name, as the model names one, of the function a name called calls; <see langword="null"/> where it names a class.</param>
    /// <param name="type">The whole name, as the model names one, of the class a name names; <see langword="null"/> where it names none.</param>
    public static ScanPathRules Of(string file, Func<string, string?> function, Func<string, QualifiedName?> type)
    {
        var itself = PathText.Join(PathText.Here, CodeGraphIds.FileName(file));

        return new ScanPathRules(
            names => names is [var name] ? Value(name, itself) : null,
            names => names switch
            {
                [var name] => Meant(Functions, Unwrapped(function(name))) ?? Meant(Types, type(name)?.Whole()),
                [var holder, var member] => Meant(Members, type(holder) is { } whole ? $"{whole.Whole()}.{member}" : null),
                _ => null,
            },
            (_, _) => null)
        {
            Starts = Starts,
            Concatenates = Concatenates,
            Parts = Parts,
            Prefixes = Prefixes,
            Keywords = Keywords,
        };
    }

    /// <summary>What the name <paramref name="name"/> stands for, in the file whose own path is <paramref name="itself"/>: a magic constant, whatever its case, or PHP's separator.</summary>
    private static string? Value(string name, string itself)
        => name.Equals("__DIR__", StringComparison.OrdinalIgnoreCase) ? PathText.Here
            : name.Equals("__FILE__", StringComparison.OrdinalIgnoreCase) ? itself
            : name is "DIRECTORY_SEPARATOR" or "\\DIRECTORY_SEPARATOR" ? "/"
            : null;

    /// <summary>The whole name of a function without the Safe library's namespace: <c>Safe\glob</c> is PHP's <c>glob</c>, throwing where that fails.</summary>
    private static string? Unwrapped(string? function)
        => function?.StartsWith("Safe.", StringComparison.OrdinalIgnoreCase) == true ? function["Safe.".Length..] : function;

    /// <summary>What <paramref name="name"/> means in <paramref name="meanings"/>; <see langword="null"/> where it is none of them.</summary>
    private static ScanPathMeaning? Meant(Dictionary<string, ScanPathMeaning> meanings, string? name)
        => name is not null && meanings.TryGetValue(name, out var meaning) ? meaning : null;
}
