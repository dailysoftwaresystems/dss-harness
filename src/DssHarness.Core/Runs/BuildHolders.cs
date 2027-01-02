using DssHarness.Core.Build;
using DssHarness.Core.Execution;
using DssHarness.Core.Hosts;
using DssHarness.Core.Mutations;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;

namespace DssHarness.Core.Runs;

/// <summary>
/// Who holds a build directory of a tree on this machine, as whatever would remove it asks first: a sweep of its variant in that
/// tree holds it as well as a build does, by a lock of its own which no build takes, so both are asked. The one owner of
/// the question, for a leg making room (<see cref="IdleBuilds"/>) and a person freeing the disk (<see cref="Space.BuildsSpace"/>).
/// </summary>
public static class BuildHolders
{
    /// <summary>What holds the build, as a line goes on after "as"; <see langword="null"/> where nothing does.</summary>
    /// <param name="runLock">Reads the lock.</param>
    /// <param name="layout">The repository whose lock file holds the tree's builds.</param>
    /// <param name="tree">The tree the build is of.</param>
    /// <param name="directory">The build directory, named by its variant.</param>
    /// <param name="command">The command the lock is asked under.</param>
    /// <exception cref="HarnessException">The lock file could not be read, which tells neither.</exception>
    public static string? Of(RunLock runLock, HarnessLayout layout, string tree, string directory, string command)
    {
        ArgumentNullException.ThrowIfNull(runLock);
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);

        var variant = Path.GetFileName(Path.TrimEndingDirectorySeparator(directory));

        return runLock.HeldBy(layout, MutationWorkers.SweepLock(HostId.Local, WorkerFamily.Of(tree, VariantKey.CopyKeyOf(variant)), RunId.New(), command)) is { } sweeping
                ? $"a sweep holds it: {sweeping}"
            : runLock.HeldBy(layout, PlacedLeg.BuildLock(HostId.Local, tree, variant, RunId.New(), command)) is { } building
                ? $"a run holds it: {building}"
            : null;
    }
}
