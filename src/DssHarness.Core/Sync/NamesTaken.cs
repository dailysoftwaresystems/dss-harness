using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;
using DssHarness.Core.FileSystem;

namespace DssHarness.Core.Sync;

/// <summary>
/// The names a file system takes for one though they differ in more than case - the two Unicode forms of one name on macOS,
/// <c>é</c> as U+00E9 and as U+0065 U+0301, and whatever else a folded directory finds as one: the one owner of which names
/// are asked after (<see cref="ToAsk"/>), of the answer read (<see cref="Of"/>) and of names compared by it
/// (<see cref="Comparer"/>). No rule of Unicode's here decides that two names are one: the file system the names are on is
/// asked, by those very names (<see cref="ISyncTransport.TakenForOneAsync"/>), so two names it keeps apart are never taken for
/// one, whatever its system is. Asked only where two names could be one to some file system, so a tree whose names are all
/// apart to every one - nearly every tree - asks nothing.
/// </summary>
internal static class NamesTaken
{
    /// <summary>No name taken for another.</summary>
    public static readonly IReadOnlyDictionary<string, string> None = new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>
    /// The names of <paramref name="paths"/> some file system may take for one though they differ in more than case: each name
    /// whose key (<see cref="UnicodeFolding.Key"/>, coarser than any file system's matching) another name of them shares, where
    /// two that share it differ in more than case - those that differ in case alone are told by how the file system finds case
    /// (<see cref="PathCase"/>) and asked after by nobody. In the order first met. Linear in the paths; none of it where every
    /// path is ASCII, whose names share a key in case alone.
    /// </summary>
    /// <param name="paths">Every path the names are compared among, its names joined by '/'.</param>
    public static IReadOnlyList<string> ToAsk(IReadOnlyCollection<string> paths)
    {
        ArgumentNullException.ThrowIfNull(paths);

        if (paths.All(path => Ascii.IsValid(path)))
        {
            return [];
        }

        var met = new HashSet<string>(StringComparer.Ordinal);
        var alike = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var order = new List<List<string>>();

        foreach (var path in paths)
        {
            foreach (var name in path.Split('/'))
            {
                Work.Step();

                if (!met.Add(name))
                {
                    continue;
                }

                var key = UnicodeFolding.Key(name);

                if (!alike.TryGetValue(key, out var names))
                {
                    names = [];
                    alike.Add(key, names);
                    order.Add(names);
                }

                names.Add(name);
            }
        }

        return [.. order.Where(InMoreThanCase).SelectMany(names => names)];

        // Whether two names of one key differ in more than case: each compared with the first alone.
        static bool InMoreThanCase(List<string> names)
        {
            foreach (var name in names)
            {
                Work.Step();

                if (!CaseAlone(names[0], name))
                {
                    return true;
                }
            }

            return false;
        }
    }

    /// <summary>
    /// The answer of a file system asked after <paramref name="asked"/>, as names are compared by it: each name it took for one
    /// asked before it, with that one.
    /// </summary>
    /// <param name="asked">The names asked after.</param>
    /// <param name="takenAs">For each, the first of them the file system takes it for, by its place in them: its own where it is none but itself.</param>
    public static IReadOnlyDictionary<string, string> Of(IReadOnlyList<string> asked, IReadOnlyList<int> takenAs)
    {
        ArgumentNullException.ThrowIfNull(asked);
        ArgumentNullException.ThrowIfNull(takenAs);

        var taken = new Dictionary<string, string>(StringComparer.Ordinal);

        for (var at = 0; at < asked.Count; at++)
        {
            if (takenAs[at] != at)
            {
                taken.Add(asked[at], asked[takenAs[at]]);
            }
        }

        return taken;
    }

    /// <summary><paramref name="names"/>, but that each name of <paramref name="taken"/> compares as the one it is taken for.</summary>
    /// <param name="names">How the file system finds a name in another case.</param>
    /// <param name="taken">The names it takes for another (<see cref="Of"/>).</param>
    public static StringComparer Comparer(StringComparer names, IReadOnlyDictionary<string, string> taken)
    {
        ArgumentNullException.ThrowIfNull(names);
        ArgumentNullException.ThrowIfNull(taken);

        return taken.Count == 0 ? names : new Taking(names, taken);
    }

    /// <summary>Whether two spellings of one place differ in case alone, so a refusal says which of the two it is.</summary>
    public static bool CaseAlone(string first, string second) => string.Equals(first, second, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// What tells two spellings apart that a screen may show alike: the characters of each where they differ, by their code
    /// points - <c>U+00E9 in the first, U+0065 U+0301 in the second</c>.
    /// </summary>
    /// <param name="first">One spelling.</param>
    /// <param name="second">The other, which is not the same text.</param>
    public static string Apart(string first, string second)
    {
        ArgumentNullException.ThrowIfNull(first);
        ArgumentNullException.ThrowIfNull(second);

        var (one, other) = (first.EnumerateRunes().ToArray(), second.EnumerateRunes().ToArray());
        var shorter = Math.Min(one.Length, other.Length);
        var start = 0;

        while (start < shorter && one[start] == other[start])
        {
            start++;
        }

        var end = 0;

        while (end < shorter - start && one[^(end + 1)] == other[^(end + 1)])
        {
            end++;
        }

        return $"{Points(one[start..^end])} in the first, {Points(other[start..^end])} in the second";

        static string Points(Rune[] runes)
            => runes.Length == 0 ? "nothing" : string.Join(' ', runes.Select(rune => "U+" + rune.Value.ToString("X4", CultureInfo.InvariantCulture)));
    }

    /// <summary>Names compared as <paramref name="names"/> compares them, each of <paramref name="taken"/> as the one it is taken for.</summary>
    private sealed class Taking(StringComparer names, IReadOnlyDictionary<string, string> taken) : StringComparer
    {
        public override int Compare(string? x, string? y) => names.Compare(As(x), As(y));

        public override bool Equals(string? x, string? y) => names.Equals(As(x), As(y));

        public override int GetHashCode(string obj) => names.GetHashCode(As(obj));

        [return: NotNullIfNotNull(nameof(name))]
        private string? As(string? name) => name is not null && taken.TryGetValue(name, out var one) ? one : name;
    }
}
