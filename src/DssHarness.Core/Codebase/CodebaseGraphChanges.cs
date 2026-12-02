using DssHarness.Core.Walks;

namespace DssHarness.Core.Codebase;

/// <summary>
/// What a change is: every path it changed, each declaration added, changed or taken out, and each file whose
/// declarations could not be told - what change-first packs a step from (value 371). The change is a tree's against its
/// base commit, or - of a step of a work item - what that item itself changed, against no one commit
/// (<see cref="Orchestration.Flow.ItemChanges"/>).
/// </summary>
/// <param name="Base">The commit the tree was compared with; null for a work item's own changes, which are told from no one commit.</param>
/// <param name="Files">
/// Every path the tree holds otherwise than the base - changed, added, taken out, or untracked - that a graph may list,
/// by path; or every path the item changed.
/// </param>
/// <param name="Nodes">
/// Each declaration changed, by path and line: added or changed as the tree holds it now, taken out as the base held it.
/// A work item's holds no line but where the step works in the worktree that holds the change unfolded.
/// </param>
public sealed record CodebaseGraphChanges(string? Base, IReadOnlyList<string> Files, IReadOnlyList<CodeChangedNode> Nodes)
{
    /// <summary>
    /// What could not be told of no one file, each with why: any file may have changed, so no line says nothing did while
    /// one is here. None against a base commit, which tells every file.
    /// </summary>
    public IReadOnlyList<string> Doubts { get; init; } = [];

    /// <summary>
    /// Each file of <see cref="Files"/> that could not be compared, by path, with why: kept out as generated code, or not
    /// read on a side - too large, not text, claimed by no one implementation, gone or locked now. What it changed is not
    /// known, so no line says no declaration changed while one is here. None where every file was compared.
    /// </summary>
    public IReadOnlyList<CodeUncomparedFile> Uncompared { get; init; } = [];

    /// <summary>
    /// The declarations of one file that differ between <paramref name="before"/> and <paramref name="after"/>, each of
    /// <see cref="CodeNodeKinds.Declarations"/>' kinds: one the base did not declare, added; one whose digest moved and whose
    /// own lines - its span, less the spans of what is declared inside it, which for what stands for the file's top
    /// (<see cref="ExtractNode.Top"/>) is all that is declared beside it - a hunk meets, changed: its new lines among the
    /// node's own lines now, or the base's lines it took among the node's own lines at the base, so lines taken out at a
    /// node's first or last line are its; one the base declared and the file no longer does, taken out, each with what it
    /// was declared inside, so a reader tells what went with its container. Its lines are where it differs among its own
    /// lines - a place lines were only taken out where nothing new stands - and an added node's are its span.
    /// </summary>
    /// <param name="path">The file's path, relative to the tree with forward separators.</param>
    /// <param name="before">The file's extract at the base; null where the base held no file there.</param>
    /// <param name="beforeLines">Its lines at the base; none where it held no file there.</param>
    /// <param name="after">Its extract now; null where the tree holds no file there.</param>
    /// <param name="afterLines">Its lines now; none where the tree holds no file there.</param>
    public static IReadOnlyList<CodeChangedNode> Compared(string path, FileExtract? before, IReadOnlyList<string> beforeLines, FileExtract? after, IReadOnlyList<string> afterLines)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(beforeLines);
        ArgumentNullException.ThrowIfNull(afterLines);

        return ComparedIn(path, before, after, CodeLineDiff.Hunks(beforeLines, afterLines));
    }

    /// <summary>The same of a file whose lines differ as <paramref name="hunks"/> says, for a caller that found them already.</summary>
    /// <param name="path">The file's path, relative to the tree with forward separators.</param>
    /// <param name="before">The file's extract at the base; null where the base held no file there.</param>
    /// <param name="after">Its extract now; null where the tree holds no file there.</param>
    /// <param name="hunks">Where its lines differ (<see cref="CodeLineDiff.Hunks"/>).</param>
    internal static IReadOnlyList<CodeChangedNode> ComparedIn(string path, FileExtract? before, FileExtract? after, IReadOnlyList<CodeLineHunk> hunks)
    {
        var then = Declared(before);
        var now = Declared(after);
        var was = then.ToLookup(node => node.Id);
        var ownThen = OwnLines(then);
        var ownNow = OwnLines(now);
        var nowIds = now.Select(node => node.Id).ToHashSet();
        var changed = new List<CodeChangedNode>();

        foreach (var node in now)
        {
            Work.Step();

            if (was[node.Id].FirstOrDefault() is not { } old)
            {
                changed.Add(Changed(path, node, CodeChanges.Added, [new CodeLineHunk(node.Start, node.End - node.Start + 1, 0, 0)]));
                continue;
            }

            if (old.Digest is not null && string.Equals(old.Digest, node.Digest, StringComparison.Ordinal))
            {
                continue;
            }

            var own = Own(node, ownNow(node), old, ownThen(old), hunks);

            if (own.Count > 0)
            {
                changed.Add(Changed(path, node, CodeChanges.Changed, own));
            }
        }

        changed.AddRange(then.Where(node => !nowIds.Contains(node.Id)).Select(node => Changed(path, node, CodeChanges.Removed, [])));

        return [.. changed.OrderBy(node => node.Start).ThenBy(node => node.Id, StringComparer.Ordinal)];
    }

    /// <summary>The declarations of <paramref name="extract"/> a change is told by; none where there is none.</summary>
    internal static List<ExtractNode> Declared(FileExtract? extract)
        => [.. (extract?.Nodes ?? []).Where(node => CodeNodeKinds.Declarations.Contains(node.Kind, StringComparer.Ordinal))];

    /// <summary>
    /// The own lines of each of <paramref name="nodes"/>. A declaration is inside the one its file nests it in, else the
    /// type whose scope it is declared in, as what a Vue component's script declares is; a namespace, which is none of
    /// them, holds none. All that is declared beside what stands for the file's top is inside that. The one rule of what
    /// is inside what - <see cref="Compared"/> tells a change by it, and the working set a step's read or write
    /// (<c>CodebaseWorkingSet.Met</c>) - made once for the nodes given.
    /// </summary>
    internal static Func<ExtractNode, CodeOwnLines> OwnLines(List<ExtractNode> nodes)
    {
        var declared = nodes.Select(node => node.Id).ToHashSet();
        var types = nodes.Where(node => node.Kind == CodeNodeKinds.Type).ToLookup(node => node.Qualified, node => node.Id);
        var held = nodes.ToLookup(Holder);
        var made = new Dictionary<(QualifiedName? In, bool Top), CodeOwnLines>();

        return node =>
        {
            (QualifiedName? In, bool Top) inside = node.Top ? (Holder(node), true) : (node.Id, false);

            return made.TryGetValue(inside, out var own) ? own
                : made[inside] = new CodeOwnLines(held[inside.In].Where(one => !(inside.Top && one.Top)).Select(one => (one.Start, one.End)));
        };

        QualifiedName? Holder(ExtractNode node)
            => node.Parent is { } parent ? declared.Contains(parent) ? parent : null
                : node.Scope is { } scope ? types[scope].FirstOrDefault(type => type != node.Id)
                : null;
    }

    private static CodeChangedNode Changed(string path, ExtractNode node, string change, IReadOnlyList<CodeLineHunk> lines)
        => new(node.Id.Whole(), node.Kind, node.Qualified.Whole(), path, node.Start, node.End, change, lines, node.Parent?.Whole());

    /// <summary>
    /// The hunks that meet <paramref name="node"/>'s own lines: each run of its new lines among the node's own lines now,
    /// and, where none stands there, the place lines were taken out from among the node's own lines at the base. Asked of
    /// the hunks that meet its span now and of those that meet the one it had, so a node costs those, and not the file's.
    /// </summary>
    private static List<CodeLineHunk> Own(ExtractNode node, CodeOwnLines lines, ExtractNode old, CodeOwnLines oldLines, IReadOnlyList<CodeLineHunk> hunks)
    {
        var own = new List<CodeLineHunk>();

        // The hunks are in the order of both texts' lines, so each span meets a run of them.
        var now = Meeting(node, hunk => (hunk.Start, hunk.End));
        var then = Meeting(old, hunk => (hunk.From, hunk.TakenEnd));

        foreach (var hunk in now.Union(then).Order().Select(at => hunks[at]))
        {
            Work.Step();
            var runs = lines.Runs(Math.Max(hunk.Start, node.Start), Math.Min(hunk.End, node.End));

            if (runs.Count > 0)
            {
                own.AddRange(runs.Select((run, at) => new CodeLineHunk(run.Start, run.End - run.Start + 1, at == 0 ? hunk.Taken : 0, hunk.From)));
            }
            else if (oldLines.Meet(hunk.From, hunk.TakenEnd, old.Start, old.End))
            {
                own.Add(new CodeLineHunk(hunk.Start, 0, hunk.Taken, hunk.From));
            }
        }

        return own;

        IEnumerable<int> Meeting(ExtractNode span, Func<CodeLineHunk, (int Start, int End)> linesOf)
        {
            var first = Bisect.First(hunks.Count, at => linesOf(hunks[at]).End >= span.Start);
            return Enumerable.Range(first, Bisect.First(hunks.Count, at => linesOf(hunks[at]).Start > span.End) - first);
        }
    }
}

/// <summary>One differing file whose declarations could not be told, and why.</summary>
/// <param name="Path">The file's path, relative to the tree with forward separators.</param>
/// <param name="Why">Why it could not be compared, as a line names it: what kept it out, and on which side.</param>
public sealed record CodeUncomparedFile(string Path, string Why);

/// <summary>One declaration a change added, changed or took out.</summary>
/// <param name="Id">Its id.</param>
/// <param name="Kind">Its kind (<see cref="CodeNodeKinds"/>).</param>
/// <param name="Qualified">Its qualified name.</param>
/// <param name="Path">The file it is declared in.</param>
/// <param name="Start">Its first line - now, or at the base where it was taken out.</param>
/// <param name="End">Its last line, inclusive, likewise.</param>
/// <param name="Change">What became of it: one of <see cref="CodeChanges"/>.</param>
/// <param name="Lines">Where it differs among its own lines, a place lines were only taken out with none new; its span where it was added; none where it was taken out.</param>
/// <param name="Parent">The declaration it is declared inside, by id - now, or at the base where it was taken out; null for one at a file's top.</param>
public sealed record CodeChangedNode(string Id, string Kind, string Qualified, string Path, int Start, int End, string Change, IReadOnlyList<CodeLineHunk> Lines, string? Parent);

/// <summary>What a change did to a declaration.</summary>
public static class CodeChanges
{
    /// <summary>The base did not declare it.</summary>
    public const string Added = "added";

    /// <summary>Its own lines differ from the base's.</summary>
    public const string Changed = "changed";

    /// <summary>The base declared it, and the tree no longer does.</summary>
    public const string Removed = "removed";

    /// <summary>Every change.</summary>
    public static IReadOnlyList<string> All { get; } = [Added, Changed, Removed];
}
