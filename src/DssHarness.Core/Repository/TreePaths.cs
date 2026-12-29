namespace DssHarness.Core.Repository;

/// <summary>
/// A list of a tree's own paths asked which of the files a question meets it takes, and which of its entries took none: each entry read from the root as
/// every list of a tree's paths is (<see cref="GlobPattern.FromRoot"/>), a path that names a directory taking all beneath it. One that is no pattern, or
/// that a brace or a bracket nothing closes keeps from being one, is the path it spells, each of its characters a name's - a backslash of Linux's or macOS's
/// among them - for a file may be named so.
/// </summary>
internal sealed class TreePaths
{
    private readonly List<Entry> _entries;
    private readonly StringComparison _comparison;

    /// <summary>Reads <paramref name="entries"/>.</summary>
    /// <param name="entries">Each entry from the root the files are named from, with how it is said; an empty one is the root itself, which takes every file.</param>
    /// <param name="comparison">How names compare in the tree.</param>
    /// <exception cref="Results.HarnessException">An entry holds a wildcard and spells no pattern (<see cref="GlobPattern.ProblemOfFiles"/>).</exception>
    public TreePaths(IEnumerable<(string Said, string Path)> entries, StringComparison comparison)
    {
        _comparison = comparison;
        _entries = [.. entries.Select(entry => new Entry(entry.Said, entry.Path))];
        var under = _entries.Select(Begins).Distinct(StringComparer.Ordinal).ToList();
        Under = under.Contains(string.Empty) ? [] : under;
    }

    /// <summary>
    /// The paths everything this takes lies at or beneath, the names each entry begins with before its first wildcard: what a question may be narrowed to,
    /// each a path and no pattern, compared as <see cref="AnyCase"/> says. None where an entry may take a file anywhere.
    /// </summary>
    public IReadOnlyList<string> Under { get; }

    /// <summary>Whether the names compare without their case.</summary>
    public bool AnyCase => _comparison == StringComparison.OrdinalIgnoreCase;

    /// <summary>
    /// Each entry that took no file so far, as it is said, with why where that can be told: it is no pattern, though it holds what one does, or it names the
    /// root's own where a file of that name lies deeper (<see cref="GlobPattern.WrittenFor(string, string, StringComparison)"/>).
    /// </summary>
    public IEnumerable<(string Said, string? Why)> Unmet => _entries.Where(entry => !entry.Met).Select(entry => (entry.Said, entry.Why));

    /// <summary>Whether an entry takes the file at <paramref name="path"/>, one a pattern reads (<see cref="GlobPattern.Reads"/>).</summary>
    /// <param name="path">The file, from the root.</param>
    public bool Takes(string path)
    {
        var taken = false;

        foreach (var entry in _entries)
        {
            if (taken && entry.Met)
            {
                continue;
            }

            if (string.Equals(entry.Spelled, path, _comparison) || (entry.Pattern?.Matches(path, _comparison) ?? true))
            {
                taken = entry.Met = true;
            }
            else if (!entry.Met && entry.Why is null && entry.OfOneName is { } name)
            {
                entry.Why = name.WrittenFor(entry.Said, path, _comparison);
            }
        }

        return taken;
    }

    /// <summary>
    /// The path <paramref name="entry"/> takes files at or beneath alone; empty for the root. Where case is folded, it ends before a name that is not ASCII:
    /// git folds the case of no other letter.
    /// </summary>
    private string Begins(Entry entry)
        => string.Join('/', (entry.Spelled?.Split('/') ?? entry.Pattern?.Literal ?? []).TakeWhile(name => !AnyCase || name.All(char.IsAscii)));

    private sealed class Entry
    {
        public Entry(string said, string path)
        {
            Said = said;

            if (path.Length == 0)
            {
                return;
            }

            var problem = GlobPattern.IsGlob(path) ? GlobPattern.Problem(path) : null;

            if (GlobPattern.IsGlob(path) && problem is null)
            {
                Pattern = GlobPattern.FromRoot(path, _ => true);
            }
            else if (GlobPattern.IsPattern(path))
            {
                Pattern = GlobPattern.PathFromRoot(path, _ => true);
            }
            else
            {
                Spelled = path.TrimEnd('/');
                Pattern = GlobPattern.Below(Spelled);
            }

            Why = problem is null ? null : $"it {problem}";
            OfOneName = said == path && !path.Contains('/', StringComparison.Ordinal) && GlobPattern.Problem(path) is null ? GlobPattern.FromRoot(path, _ => true) : null;
        }

        /// <summary>The entry as an answer says it.</summary>
        public string Said { get; }

        /// <summary>The path it is, where it is no pattern: that file, or what <see cref="Pattern"/> takes, which is what lies beneath it.</summary>
        public string? Spelled { get; }

        /// <summary>What it takes; null for the root, which takes every file.</summary>
        public GlobPattern? Pattern { get; }

        /// <summary>The entry read from the root where it is one name from the tree's own; null where it is not.</summary>
        public GlobPattern? OfOneName { get; }

        /// <summary>Whether it took a file.</summary>
        public bool Met { get; set; }

        /// <summary>Why it took none, where that can be told.</summary>
        public string? Why { get; set; }
    }
}
