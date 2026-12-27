using System.Text;

namespace DssHarness.Core.FileSystem;

/// <summary>
/// The one owner of how a text that writes paths - a command line, a reason a tool gave - names those below a folder by where
/// they stand in it: the folder itself or a path below it, begun where a path may begin - at the text's start, after what ends a
/// name, a space among it, or after an opening bracket, as a build tool's error line puts its project - and never a longer name
/// that begins as it does, nor the end of a longer path. The folder's own name ends only at a separator, at what ends a name
/// but a space, or at the text's end: a longer name may go on with a space and more (<c>App Old</c>, <c>repo - Copy</c>). A path
/// below it ends at what ends a name - a space, a quote, a comma and the like -, one a quote opens only at the quote that closes
/// it, so a folder whose name holds a space below it is taken whole. A step each place a folder is found, and each character of a
/// path named from it.
/// </summary>
internal static class PathsInText
{
    /// <summary><paramref name="text"/> with <paramref name="folder"/>, wherever it or a path below it is written, written as <paramref name="named"/>.</summary>
    /// <param name="text">What writes the paths.</param>
    /// <param name="folder">The folder.</param>
    /// <param name="paths">How the folder's file system compares paths.</param>
    /// <param name="named">What stands for the folder.</param>
    public static string Named(string text, string folder, StringComparer paths, string named)
        => Each(text, folder, folder, paths, (made, _, end, _) =>
        {
            made.Append(named);
            return end;
        });

    /// <summary>
    /// <paramref name="text"/> as every tree says it: each path below <paramref name="place"/>, where the tool keeps what it made
    /// of the tree, by its name alone - looked for first, for the main checkout's stands below its root -, then each path below
    /// <paramref name="root"/> written from it as the graph names the tree's files (<see cref="PathContainment.Forward"/>), and
    /// the root itself, or with no name after its separator, as <c>.</c>: what is said so names no place of one tree's own. Each
    /// path ends where its name does, or where the root is written again.
    /// </summary>
    /// <param name="text">What writes the paths.</param>
    /// <param name="root">The tree's root.</param>
    /// <param name="place">Where the tool keeps what it made of the tree.</param>
    /// <param name="paths">How the tree's file system compares paths.</param>
    public static string FromRoot(string text, string root, string place, StringComparer paths)
    {
        var own = Path.GetFileName(Path.TrimEndingDirectorySeparator(Path.GetFullPath(place)));
        var placed = Each(text, place, root, paths, (made, at, end, limit) =>
        {
            var (below, after) = Below(text, at, end, limit);
            var name = text[below..after].TrimEnd(PathContainment.Separators);
            made.Append(name.Length == 0 ? own : name[(name.LastIndexOfAny(PathContainment.Separators) + 1)..]);
            return after;
        });

        return Each(placed, root, root, paths, (made, at, end, limit) =>
        {
            var (below, after) = Below(placed, at, end, limit);
            made.Append(below == after ? "." : PathContainment.Forward(placed[below..after]));
            return after;
        });
    }

    /// <summary>
    /// <paramref name="text"/> with each path at or below one of <paramref name="others"/>, other paths that lead to <paramref name="folder"/>, written by <paramref name="folder"/>: read once, so what is
    /// written by it already is passed over, the longest that stands at a place the one it is written by - one may stand in another -, and one separator after it, a disk's own root too. A step each place one of them is found.
    /// </summary>
    /// <param name="text">What writes the paths.</param>
    /// <param name="folder">The folder, absolute, as its paths are to be written.</param>
    /// <param name="others">The other paths that lead to it, absolute; one with no name, the root of a file system of no disks, is none a text can be told by.</param>
    /// <param name="paths">How the folder's file system compares paths.</param>
    public static string AsGiven(string text, string folder, IEnumerable<string> others, StringComparer paths)
    {
        var given = Path.GetFullPath(folder);
        var whole = given.TrimEnd(PathContainment.Separators);
        List<string> each = [.. others.Select(other => other.TrimEnd(PathContainment.Separators)).Where(other => other.Length > 0 && !string.Equals(other, whole, StringComparison.Ordinal))
            .Distinct(StringComparer.Ordinal).Prepend(whole).Where(one => one.Length > 0).OrderByDescending(one => one.Length)];

        if (each.All(one => ReferenceEquals(one, whole)))
        {
            return text;
        }

        var comparison = PathCase.ComparisonOf(paths);
        var next = each.Select(one => Next(text, one, 0, comparison)).ToArray();
        StringBuilder? made = null;
        var from = 0;

        while (true)
        {
            var first = -1;

            for (var at = 0; at < next.Length; at++)
            {
                Work.Step();
                next[at] = next[at] >= 0 && next[at] < from ? Next(text, each[at], from, comparison) : next[at];

                if (next[at] >= 0 && (first < 0 || next[at] < next[first]))
                {
                    first = at;
                }
            }

            if (first < 0)
            {
                return made is null ? text : made.Append(text, from, text.Length - from).ToString();
            }

            var end = next[first] + each[first].Length;
            var parted = end < text.Length && PathContainment.IsSeparator(text[end]);

            // A disk and its colon alone is the folder it stands in there, not its root.
            made = (made ??= new StringBuilder(text.Length)).Append(text, from, next[first] - from)
                .Append(ReferenceEquals(each[first], whole) || (each[first][^1] == ':' && !parted) ? text[next[first]..end] : parted ? whole : given);
            from = end;
        }
    }

    /// <summary>
    /// Where the path written below a folder found in <paramref name="text"/> at <paramref name="at"/>, ending at
    /// <paramref name="end"/>, begins, past the separators after the folder, and where it ends: at what ends a name - where a quote
    /// stands right before the folder, only at the quote that closes it or a line's end, a space and the like among the path -,
    /// or at <paramref name="limit"/>. A step each character.
    /// </summary>
    private static (int Below, int After) Below(string text, int at, int end, int limit)
    {
        var quote = at > 0 && text[at - 1] is '\'' or '"' ? text[at - 1] : (char?)null;
        var below = end;

        for (; below < limit && PathContainment.IsSeparator(text[below]); below++)
        {
            Work.Step();
        }

        var after = below;

        for (; after < limit && (PathContainment.IsSeparator(text[after]) || IsName(text[after]) || (quote is { } closing && text[after] != closing && !char.IsControl(text[after]))); after++)
        {
            Work.Step();
        }

        return (below, after);
    }

    /// <summary>
    /// <paramref name="text"/> with each place <paramref name="folder"/> stands as a whole written by <paramref name="name"/>,
    /// which is handed where the folder begins, where it ends and where the next place <paramref name="stop"/> stands as a whole -
    /// else the text's end -, and answers where the text goes on: never past that place, so a path never takes in the next one.
    /// </summary>
    private static string Each(string text, string folder, string stop, StringComparer paths, Func<StringBuilder, int, int, int, int> name)
    {
        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        var ends = Path.TrimEndingDirectorySeparator(Path.GetFullPath(stop));
        var comparison = PathCase.ComparisonOf(paths);
        StringBuilder? made = null;
        var from = 0;
        var next = 0;
        var none = false;

        for (var at = Next(text, full, 0, comparison); at >= 0; at = Next(text, full, from, comparison))
        {
            var end = at + full.Length;

            if (!none && next < end)
            {
                next = Next(text, ends, end, comparison);
                none = next < 0;
            }

            (made ??= new StringBuilder(text.Length)).Append(text, from, at - from);
            from = name(made, at, end, none ? text.Length : next);
        }

        return made is null ? text : made.Append(text, from, text.Length - from).ToString();
    }

    /// <summary>
    /// The first place at or after <paramref name="start"/> where <paramref name="full"/> stands in <paramref name="text"/> as a
    /// whole - where a path may begin, and followed by what ends its own name (<see cref="EndsTheFolder"/>) -; -1 where there is
    /// none. A step each place it is found.
    /// </summary>
    private static int Next(string text, string full, int start, StringComparison comparison)
    {
        for (var at = text.IndexOf(full, start, comparison); at >= 0; at = text.IndexOf(full, at + full.Length, comparison))
        {
            Work.Step();

            if ((at == 0 || Begins(text[at - 1])) && (at + full.Length == text.Length || EndsTheFolder(text[at + full.Length])))
            {
                return at;
            }
        }

        return -1;
    }

    /// <summary>Whether a path may begin after <paramref name="character"/>: one that ends a name, or an opening bracket.</summary>
    private static bool Begins(char character) => !IsName(character) || character is '[' or '(';

    /// <summary>
    /// Whether the folder's own name ends before <paramref name="character"/>: a separator, or one that ends a name but a space
    /// (<see cref="char.IsWhiteSpace(char)"/> that is no control character), which a longer name may go on with - a folder beside
    /// it whose name is the folder's, a space and more, is no path of it. A line's end ends it.
    /// </summary>
    private static bool EndsTheFolder(char character) => !IsName(character) && !(char.IsWhiteSpace(character) && !char.IsControl(character));

    /// <summary>Whether a file's name goes on with <paramref name="character"/>: none that ends a path in a command line, in a key or in a reason - a space among them.</summary>
    private static bool IsName(char character) => !(PathContainment.IsSeparator(character) || char.IsControl(character) || char.IsWhiteSpace(character) || character is '"' or '\'' or ',' or ';' or ':' or '=' or '@');
}
