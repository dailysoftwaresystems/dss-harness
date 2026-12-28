using System.Globalization;
using System.Text;
using DssHarness.Core.Codebase;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// The code of a work item so far, as <see cref="ItemChanges"/> tells it, for a person's look: which files it changed, and
/// their diff. Writes nothing of the run, its worktrees or their indexes.
/// </summary>
/// <param name="changes">Tells what the item changed itself.</param>
/// <param name="git">Compares both sides of each file.</param>
internal sealed class ItemCodeReader(ItemChanges changes, IGitClient git)
{
    /// <summary>A stretch of one file's change: what stood before it, and what it came to.</summary>
    private sealed record Stretch(ItemFileSides First, ItemFileSides Last)
    {
        public ItemCodeFile File => new(
            Last.Path,
            First.Before is null ? CodeChanges.Added : Last.After is null ? CodeChanges.Removed : CodeChanges.Changed,
            Last.Agent,
            Last.Fold);

        public GitContentPair Pair => new(Last.Path, SideOf(First.Before), SideOf(Last.After));

        private static GitContentSide? SideOf(ItemSide? side) => side is null ? null : new(side.File, side.Executable, side.Link);
    }

    /// <summary>The files the item changed.</summary>
    /// <param name="place">The run's place.</param>
    /// <param name="context">The repository's context.</param>
    /// <param name="item">The item, as the run's records name it.</param>
    /// <param name="items">The run's work items.</param>
    /// <param name="cancellationToken">Stops the reads.</param>
    public Task<ItemCode> FilesAsync(FlowRunPlace place, HarnessContext context, string item, FlowItems items, CancellationToken cancellationToken)
        => changes.ShownAsync(place, context, item, items, own => Task.FromResult(CodeOf(own, Stretches(own.Sides))), cancellationToken);

    /// <summary>
    /// The files the item changed, with a part of their diff. The diff is made anew at each reading and its lines are counted,
    /// for nothing of it is kept; only those asked for are held.
    /// </summary>
    /// <param name="place">The run's place.</param>
    /// <param name="context">The repository's context.</param>
    /// <param name="item">The item, as the run's records name it.</param>
    /// <param name="items">The run's work items.</param>
    /// <param name="run">The run, as a cursor names it (<see cref="ItemTranscript.MadeOf"/>).</param>
    /// <param name="file">The one file asked for, as the files name it; null for every one.</param>
    /// <param name="from">Where an earlier reading ended; null for its start.</param>
    /// <param name="lines">The most lines given; null for every one.</param>
    /// <param name="mask">What masks a secret; null where there is none.</param>
    /// <param name="cancellationToken">Stops the reads and git.</param>
    /// <exception cref="HarnessException">The item changed no such file or <paramref name="from"/> is no place in this diff - of this run, item and file - (<see cref="HarnessExit.UsageError"/>); or the code changed since that place was given (<see cref="HarnessExit.Refused"/>).</exception>
    public Task<(ItemCode Code, ItemDiffPart Diff)> DiffAsync(
        FlowRunPlace place,
        HarnessContext context,
        string item,
        FlowItems items,
        string run,
        string? file,
        string? from,
        int? lines,
        ILineMask? mask,
        CancellationToken cancellationToken)
    {
        // Whose diff it is, so a place in another's is told from one in code that changed since.
        var asked = FileContentHash.HalfOf(FileContentHash.OfText(string.Join('\n', run, item, file is null ? "every file" : $"file {file}")));
        var (after, digest) = from is null ? (0L, null) : PlaceOf(from, asked) ?? throw new HarnessException(HarnessExit.UsageError, $"'{from}' is no place in this diff: give the 'next' an earlier reading of it answered, of the same work item and the same file.");

        return changes.ShownAsync(
            place,
            context,
            item,
            items,
            async own =>
            {
                var stretches = Stretches(own.Sides);
                var code = CodeOf(own, stretches);

                if (file is not null)
                {
                    stretches = [.. stretches.Where(stretch => stretch.Last.Path == file)];

                    if (stretches.Count == 0)
                    {
                        throw new HarnessException(HarnessExit.UsageError, $"--diff names '{file}', which this work item did not change: give one of the files --item lists, as it names it");
                    }
                }

                var held = new List<string>();
                var count = 0L;
                using var hash = FileContentHash.Running();

                // A tree holds a path once, so the second stretch of a file is of a diff after the first ones': each file is in
                // as many of them as it has stretches.
                foreach (var layer in Layers(stretches))
                {
                    await git.DiffContentsAsync(
                        context.Layout.MainCheckoutRoot,
                        [.. layer.Select(stretch => stretch.Pair)],
                        (line, _) =>
                        {
                            Work.Step();
                            hash.Append(Encoding.UTF8.GetBytes(line));
                            hash.Append("\n"u8);

                            if (count++ >= after && (lines is null || held.Count < lines))
                            {
                                held.Add(mask?.Redact(line) ?? line);
                            }

                            return ValueTask.CompletedTask;
                        },
                        cancellationToken,
                        changes.CharsetsOf(place, context)).ConfigureAwait(false);
                }

                var whole = hash.Content();

                if (digest is not null && digest != whole)
                {
                    throw new HarnessException(HarnessExit.Refused, "The item's code changed since that place in its diff was given: read the diff from its start.");
                }

                var next = after + held.Count;

                return (code, new ItemDiffPart(file, held, string.Create(CultureInfo.InvariantCulture, $"{next}.{whole}.{asked}"), next < count));
            },
            cancellationToken);
    }

    /// <summary>
    /// Each file's change as the stretches it is: one part's change that goes on from what the part before it left is one with
    /// it, one told again is told once, and one that came back to where it began is none. In the order of the paths, those of
    /// one path oldest first. The paths are sorted, n log n, for they come in the order of the parts that hold them.
    /// </summary>
    private static List<Stretch> Stretches(IReadOnlyList<ItemFileSides> sides)
    {
        var all = new List<Stretch>();

        foreach (var file in sides.GroupBy(side => side.Path, StringComparer.Ordinal).OrderBy(file => file.Key, StringComparer.Ordinal))
        {
            Stretch? open = null;

            foreach (var side in file)
            {
                Work.Step();

                if (open is not null && Same(open.Last.Before, side.Before) && Same(open.Last.After, side.After))
                {
                    open = open with { Last = side };
                }
                else if (open is not null && Same(open.Last.After, side.Before))
                {
                    open = open with { Last = side };
                }
                else
                {
                    Close(open);
                    open = new Stretch(side, side);
                }
            }

            Close(open);
        }

        return all;

        void Close(Stretch? stretch)
        {
            if (stretch is not null && !Same(stretch.First.Before, stretch.Last.After))
            {
                all.Add(stretch);
            }
        }
    }

    private static bool Same(ItemSide? one, ItemSide? other)
        => one is null ? other is null : other is not null && (one.Digest, one.Executable, one.Link) == (other.Digest, other.Executable, other.Link);

    /// <summary>The stretches, each path once in each layer: the first of every path, then the second of those that have one, and so on.</summary>
    private static List<List<Stretch>> Layers(IReadOnlyList<Stretch> stretches)
    {
        var layers = new List<List<Stretch>>();
        var seen = new Dictionary<string, int>(StringComparer.Ordinal);

        foreach (var stretch in stretches)
        {
            var layer = seen[stretch.Last.Path] = seen.GetValueOrDefault(stretch.Last.Path) + 1;

            if (layer > layers.Count)
            {
                layers.Add([]);
            }

            layers[layer - 1].Add(stretch);
        }

        return layers;
    }

    /// <summary>The files, and what could not be told of them: a doubt of a change whose sides are both here is of who made it or what it is of, which a diff says nothing of.</summary>
    private static ItemCode CodeOf(ItemOwnChanges own, IReadOnlyList<Stretch> stretches)
    {
        var shown = own.Sides.Select(side => (side.Path, side.Fold, side.Agent)).ToHashSet();

        return new ItemCode(
            [.. stretches.Select(stretch => stretch.File)],
            [.. own.Doubts.Where(doubt => doubt is not { Path: { } path, Agent: { } agent } || !shown.Contains((path, doubt.Fold, agent)))]);
    }

    /// <summary>What a cursor spells: how many lines were read, and the digest of the diff whole; null for one of another question than <paramref name="asked"/>.</summary>
    private static (long After, string Digest)? PlaceOf(string from, string asked)
        => from.Split('.') is [var line, var digest, var of] && of == asked && long.TryParse(line, NumberStyles.None, CultureInfo.InvariantCulture, out var after) && FileContentHash.Spells(digest)
            ? (after, digest)
            : null;
}
