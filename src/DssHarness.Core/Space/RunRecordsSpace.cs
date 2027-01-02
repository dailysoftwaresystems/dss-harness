using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Output;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Runs;

namespace DssHarness.Core.Space;

/// <summary>
/// The records and logs the runs of a tree left in its <c>.harness-config/runs</c>: what each holds, and the removal of one
/// whose run is over. The one owner of removing them.
/// </summary>
/// <remarks>
/// A run owns its directory by a claim beside it (<see cref="LogOwnership"/>), which it gives up as it ends, so the removal
/// takes that claim first: a run still going keeps it, on this machine or on another that shares the disk, and none can take
/// the directory while it is moved away. It is renamed aside and then removed, so what an interruption leaves is under no run's name.
/// </remarks>
/// <param name="fileSystem">Lists, measures and removes.</param>
/// <param name="ownership">Says who owns a run's directory.</param>
/// <param name="states">Says how a run stands.</param>
public sealed class RunRecordsSpace(IFileSystem fileSystem, LogOwnership ownership, RunStates states)
{
    /// <summary>The runs <paramref name="tree"/> keeps records of: those long over as one item, those of late as another, and each one something holds.</summary>
    /// <param name="repository">The repository the tree is of.</param>
    /// <param name="tree">The tree.</param>
    /// <param name="rules">What each is weighed by.</param>
    /// <param name="cancellationToken">Stops the listing.</param>
    /// <exception cref="IOException">The directory of the runs could not be listed.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not list it.</exception>
    public IEnumerable<SpaceItem> Find(string repository, string tree, SpaceRules rules, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(rules);

        var runs = Path.Combine(tree, HarnessLayout.DirectoryName, HarnessLayout.RunsDirectoryName);

        if (!fileSystem.IsDirectoryOrUnlooked(runs) || UnfollowedFiles.LinkOnTheWay(fileSystem, tree, runs, itself: true) is not null)
        {
            yield break;
        }

        List<(string Directory, FolderMeasure Measure)> old = [], late = [];

        foreach (var directory in Runs(runs))
        {
            cancellationToken.ThrowIfCancellationRequested();

            var measure = rules.Measures.Of(fileSystem, directory, cancellationToken);

            if (Holding(directory) is { } held)
            {
                yield return Item(repository, tree, directory, $"records of run {Path.GetFileName(directory)}", [(directory, measure)]) with { Standing = SpaceStanding.InUse, Why = held };
                continue;
            }

            (measure.LastWrittenUtc is { } written && rules.Now - written >= rules.Unused ? old : late).Add((directory, measure));
        }

        // A tree's runs are thousands and small: those long over are one item, and those of late another.
        foreach (var (name, what, together) in new[] { (Old, "over", old), (Late, "over of late", late) })
        {
            if (together.Count > 0)
            {
                yield return rules.Weighed(Item(repository, tree, runs, $"records of {ReportText.Counted(together.Count, "run")} {what}", together) with { Name = name });
            }
        }
    }

    /// <summary>What the item of a tree's runs long over is named.</summary>
    internal const string Old = "old-runs";

    /// <summary>What the item of a tree's runs of late is named.</summary>
    internal const string Late = "late-runs";

    /// <summary>Each run's own folder below <paramref name="runs"/>: a folder of any other name there is somebody's, and a link's files are not there.</summary>
    private IEnumerable<string> Runs(string runs)
        => fileSystem.EnumerateDirectories(runs).Where(directory => RunId.TryParse(Path.GetFileName(directory), out _) && !fileSystem.IsLink(directory)).Order(StringComparer.Ordinal);

    private static SpaceItem Item(string repository, string tree, string path, string what, IReadOnlyList<(string Directory, FolderMeasure Measure)> runs)
        => new(
            repository,
            SpaceKind.Run,
            path,
            what,
            runs.Any(run => run.Measure.Bytes is null) ? null : runs.Sum(run => run.Measure.Bytes),
            runs.Max(run => run.Measure.LastWrittenUtc),
            SpaceStanding.InUse,
            runs.Count == 1 ? "its run is over" : "their runs are over")
        {
            Unread = runs.Select(run => run.Measure.Unread).FirstOrDefault(unread => unread is not null),
            Tree = tree,
        };

    /// <summary>
    /// Removes the records of the runs <paramref name="item"/> is: each looked at again and taken by its own claim, and one that a
    /// run holds by now, or that was written since the listing, left and counted.
    /// </summary>
    /// <param name="tree">The tree that keeps them.</param>
    /// <param name="item">The item, as a listing gave it.</param>
    /// <param name="apart">The runs something held as the listing was made: none of the item's, whether or not it holds them still.</param>
    /// <param name="listedUtc">When the listing was made: a run written since is none of the item's.</param>
    /// <param name="unused">The time the listing parted the runs long over from those of late by.</param>
    /// <param name="cancellationToken">Stops the removal between two runs.</param>
    public async Task<SpaceRemoval> RemoveAsync(string tree, SpaceItem item, IReadOnlySet<string> apart, DateTimeOffset listedUtc, TimeSpan unused, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(apart);

        if (UnfollowedFiles.LinkOnTheWay(fileSystem, tree, item.Path, itself: true) is { } link)
        {
            return new SpaceRemoval(item, Gone: false, $"a link stands on the way to it now, '{link}'");
        }

        var left = new List<string>();
        var gone = 0;

        foreach (var directory in Runs(item.Path).Where(directory => !apart.Contains(directory)).ToList())
        {
            if (cancellationToken.IsCancellationRequested)
            {
                left.Add("the command was stopped before the rest");
                break;
            }

            var measure = FolderMeasure.Of(fileSystem, directory, CancellationToken.None);

            if (measure.LastWrittenUtc is not { } written)
            {
                left.Add($"when {Path.GetFileName(directory)} was last written is not known");
            }
            else if (written <= listedUtc && (listedUtc - written >= unused) == (item.Name == Old))
            {
                if (await RemovedAsync(tree, directory, cancellationToken).ConfigureAwait(false) is { } why)
                {
                    left.Add($"{Path.GetFileName(directory)}: {why}");
                }
                else
                {
                    gone++;
                }
            }
        }

        return left.Count == 0
            ? gone == 0 ? new SpaceRemoval(item, Gone: false, "they were not there any more") : new SpaceRemoval(item, Gone: true, Why: null)
            : new SpaceRemoval(item, Gone: false, $"{ReportText.Counted(gone, "run")} went and {ReportText.Counted(left.Count, "run")} stayed: {left[0]}");
    }

    /// <summary>Removes the records of one run, where it is over still; why it stayed where it did.</summary>
    private async Task<string?> RemovedAsync(string tree, string directory, CancellationToken cancellationToken)
    {
        if (Holding(directory) is { } held)
        {
            return held;
        }

        var claimant = RunId.New();
        var claim = await ownership.ClaimAsync(directory, claimant, force: null, cancellationToken).ConfigureAwait(false);

        if (!claim.Taken)
        {
            return $"a run holds it: {claim.HeldBy}";
        }

        try
        {
            var aside = RemovalAside.Of(directory);

            UnfollowedFiles.Move(fileSystem, tree, directory, aside, replace: false);
            _ = BuildDirectoryRemoval.DeleteCounting(fileSystem, tree, aside);
            return null;
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return ex.Message.TrimEnd('.');
        }
        finally
        {
            await ownership.ReleaseAsync(directory, claimant, CancellationToken.None).ConfigureAwait(false);
        }
    }

    /// <summary>What keeps the records of the run in <paramref name="directory"/>; <see langword="null"/> where its run is over.</summary>
    private string? Holding(string directory)
    {
        try
        {
            return states.Read(directory).State == RunStanding.Running ? "its run is still going" : null;
        }
        catch (HarnessException ex) when (KnownCauses.Answerable(ex))
        {
            // A record this build cannot read may be a newer one's, still going: only its owner says that it is not.
            try
            {
                return ownership.Owner(directory) is null ? null : $"whether its run is over is not told: {ex.Message.TrimEnd('.')}";
            }
            catch (HarnessException unread) when (KnownCauses.Answerable(unread))
            {
                return $"whether its run is over is not told: {unread.Message.TrimEnd('.')}";
            }
        }
    }
}
