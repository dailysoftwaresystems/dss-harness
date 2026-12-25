using System.Text;
using DssHarness.Core.Repository;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// The one way a reader works out a path its code makes, whatever the language: as text, in which a value the reader does
/// not see is one mark (<see cref="Unseen"/>) and the directory of the file itself another (<see cref="Here"/>). A reader
/// puts the pieces together as its language does - end to end, or as names of a path (<see cref="Join"/>) - takes a
/// path's directory (<see cref="Up"/>), and <see cref="Of"/> says what the result names.
/// </summary>
internal static class PathText
{
    /// <summary>The mark of a value the reader does not see: any text, separators among it.</summary>
    public const string Unseen = "\u0001";

    /// <summary>The mark of the directory the file itself stands in, which a path that names it begins with.</summary>
    public const string Here = "\u0002";

    /// <summary><paramref name="left"/> and <paramref name="right"/> as names of one path, as a language's path call joins them: the latter alone where it begins at the file's own directory.</summary>
    /// <param name="left">A path's text.</param>
    /// <param name="right">The text of what is joined to it.</param>
    public static string Join(string left, string right)
        => left.Length == 0 || right.StartsWith(Here, StringComparison.Ordinal) ? right : $"{left}/{right}";

    /// <summary>
    /// The directory <paramref name="levels"/> above <paramref name="path"/>, as a language's call gives it: without that
    /// many of its last names - a climb more for each past the first it has, and after one - and no further than a name
    /// that is a value the reader does not see, which may be any number of names.
    /// </summary>
    /// <param name="path">A path's text.</param>
    /// <param name="levels">How many directories up: never more than the path has characters and its file has directories, past which nothing is in the tree.</param>
    public static string Up(string path, int levels = 1)
    {
        var trimmed = CodeGraphIds.Slashed(path).TrimEnd('/');
        List<string> names = trimmed.Length == 0 ? [] : [.. trimmed.Split('/')];

        for (; levels > 0 && !(names.Count > 0 && names[^1].Contains(Unseen, StringComparison.Ordinal)); levels--)
        {
            Work.Step();

            if (names.Count == 0 || names[^1] is "" or "." or ".." or Here)
            {
                names.Add("..");
            }
            else
            {
                names.RemoveAt(names.Count - 1);
            }
        }

        return names.Count == 0 ? "." : string.Join('/', names);
    }

    /// <summary>
    /// The path the text <paramref name="text"/> says, made by the code of the node <paramref name="node"/> names on
    /// <paramref name="line"/>; <see langword="null"/> where it says none: no name of it is seen whole, which is a path
    /// the code computes - or it is an address, or no path's text.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <param name="line">The line it begins on.</param>
    /// <param name="node">The node whose code makes it, as the reader names it; none for the file's own.</param>
    /// <param name="below">
    /// What the code lists of the directory the text names: a glob as its language writes one; <see langword="null"/>
    /// where it lists none.
    /// </param>
    /// <param name="pattern">Whether the text is itself a glob its language looks for: one a <c>!</c> begins leaves files out of those beside it, and names none.</param>
    public static ExtractPath? Of(string text, int line, QualifiedName? node, string? below = null, bool pattern = false)
    {
        ArgumentNullException.ThrowIfNull(text);

        if (pattern && text is ['!', not '(', ..])
        {
            return null;
        }

        text = ExtractText.Whole(pattern ? Glob(CodeGraphIds.Slashed(text)) : CodeGraphIds.Slashed(text));
        below = below is null ? null : ExtractText.Whole(Glob(CodeGraphIds.Slashed(below)));

        var beside = text.StartsWith(Here, StringComparison.Ordinal);
        var names = beside ? text[Here.Length..] : text;

        if (names.Contains("://", StringComparison.Ordinal) || names.Contains(Here, StringComparison.Ordinal) || names.AsSpan().ContainsAnyInRange('\u0003', '\u001f') || names.Contains('\0', StringComparison.Ordinal))
        {
            return null;
        }

        // A first value not seen may be any directory: the names begin past the one it is part of. One after a directory
        // the code names is below it, and so is what follows, unless that climbs out again - to any directory once more.
        var open = false;
        string? rest = null;
        var from = 0;

        while (!beside && names.IndexOf(Unseen, from, StringComparison.Ordinal) is var first and >= 0 && names.AsSpan(from, first - from).Trim('/').IsEmpty)
        {
            open = true;
            from = names.IndexOf('/', first) is var slash and >= 0 ? slash + 1 : names.Length;
        }

        names = names[from..];

        if (names.IndexOf(Unseen, StringComparison.Ordinal) is var unseen and >= 0)
        {
            var directory = names.LastIndexOf('/', unseen);
            var last = names.LastIndexOf(Unseen, StringComparison.Ordinal);
            var after = CodeGraphIds.Clean(Past(names[last..]));
            var climbs = after.StartsWith("..", StringComparison.Ordinal) && (after.Length == 2 || after[2] == '/');

            // With no name before it, a text's own says nothing but what follows, below whatever directory it is part of.
            if (climbs || (!beside && !pattern && below is null && NamesNothing(CodeGraphIds.Clean(directory < 0 ? string.Empty : names[..directory]))))
            {
                (open, beside) = (true, false);
                names = string.Join('/', after.Split('/').SkipWhile(name => name == ".."));
            }
            else
            {
                var ending = names[(last + Unseen.Length)..];
                rest = after != "." ? $"**/{after}" : ending.Length == 0 || ending.Contains('/', StringComparison.Ordinal) ? "**" : $"**/*{ending}";
                names = directory < 0 ? string.Empty : names[..directory];
            }
        }

        var said = CodeGraphIds.Clean(names);

        if (pattern && said.Split('/') is var all && Array.FindIndex(all, GlobPattern.IsPattern) is var wild and >= 0)
        {
            var looked = string.Join('/', all[wild..]);
            rest = rest is null ? looked : $"{looked}/{rest}";
            said = wild == 0 ? "." : string.Join('/', all[..wild]);
        }

        var within = Once(below is null ? rest : rest is null ? below : $"**/{below}");
        var named = !NamesNothing(said);

        // With no name seen, only what it begins at may be one: a directory the code lists where it runs, never one it does
        // not see; and at its file's own, what it ends with too, where that tells one name from another.
        if (!named && (within is null || open || (below is null && !pattern && (said != "." || !within.AsSpan().ContainsAnyExcept("*?/.")))))
        {
            return null;
        }

        return new ExtractPath(said, line) { Node = node, Beside = beside, Open = open, Within = within is null || GlobPattern.ProblemOfFiles(within) is null ? within : "**" };
    }

    /// <summary>
    /// <paramref name="pattern"/>, a glob as any language writes one, as a set of files' (<see cref="CodeFileSet"/>): what
    /// only some of them read - a class of characters, alternatives, a group - stands for any text there, and for any
    /// names where it holds a separator, so the glob made matches whatever the one written does. A leading <c>./</c> and
    /// doubled separators are read past.
    /// </summary>
    /// <param name="pattern">The glob, with forward separators.</param>
    public static string Glob(string pattern)
    {
        var made = new StringBuilder();
        var (braces, groups, square) = (Closings(pattern, '{', '}'), Closings(pattern, '(', ')'), pattern.LastIndexOf(']'));

        for (var at = 0; at < pattern.Length; at++)
        {
            Work.Step();

            // !(a|b), @(a|b) and the rest: a group after its mark, which is part of it.
            var group = at + 1 < pattern.Length && pattern[at + 1] == '(' && pattern[at] is '!' or '@' or '+' or '*' or '?' ? at + 1 : at;

            var close = pattern[group] switch
            {
                '[' when square > group => pattern.IndexOf(']', group),
                '{' => braces.GetValueOrDefault(group, -1),
                '(' when group > at => groups.GetValueOrDefault(group, -1),
                _ => -1,
            };

            if (close < 0)
            {
                made.Append(pattern[at]);
                continue;
            }

            made.Append(pattern.AsSpan(group, close - group).Contains('/') ? "**" : "*");
            at = close;
        }

        // A run of ** is a whole name of its own, or it is any text of one.
        return string.Join('/', made.ToString().Split('/', StringSplitOptions.RemoveEmptyEntries)
            .Where(name => name != ".")
            .Select(name => name.Contains("**", StringComparison.Ordinal) ? Widened(name) : name));
    }

    /// <summary>Whether <paramref name="path"/>, cleaned, has no name: it is where it begins, or a climb from there.</summary>
    private static bool NamesNothing(string path) => path.Split('/').All(name => name is "." or "..");

    /// <summary><paramref name="glob"/> with each run of <c>**</c> made one, which matches the same.</summary>
    private static string? Once(string? glob)
        => glob?.Split('/') is { } names ? string.Join('/', names.Where((name, at) => name != "**" || at == 0 || names[at - 1] != "**")) : null;

    /// <summary>A name that holds <c>**</c>: any names, and the text it ends with, since what stood there may have held a separator.</summary>
    private static string Widened(string name)
        => name.LastIndexOf('*') is var last && last < name.Length - 1 ? $"**/*{name[(last + 1)..]}" : "**";

    /// <summary>Where each bracket <paramref name="open"/> of <paramref name="text"/> that something closes is closed, those inside it counted, found in one pass.</summary>
    private static Dictionary<int, int> Closings(string text, char open, char close)
    {
        var closings = new Dictionary<int, int>();
        var opened = new Stack<int>();

        for (var at = 0; at < text.Length; at++)
        {
            Work.Step();

            if (text[at] == open)
            {
                opened.Push(at);
            }
            else if (text[at] == close && opened.TryPop(out var first))
            {
                closings[first] = at;
            }
        }

        return closings;
    }

    /// <summary><paramref name="text"/> past its first separator: the names that follow the one it begins with part of; empty where none do.</summary>
    private static string Past(string text) => text.IndexOf('/') is var slash and >= 0 ? text[(slash + 1)..] : string.Empty;
}
