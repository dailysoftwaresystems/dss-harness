using DssHarness.Core.FileSystem;
using DssHarness.Core.Repository;
using DssHarness.Core.Runners;

namespace DssHarness.Core.Sync;

/// <summary>
/// What of the harness's own directory an ordinary sync carries: its runner actions, the way the
/// rest of the tree is carried, and nothing else.
/// </summary>
/// <remarks>
/// <para>
/// The actions are part of the tree. A leg placed on a host runs there, and a runner's action is
/// read from that host's copy, so an action that never crosses is a runner no leg on another host
/// can run - which is how it was: the whole of this directory was withheld, and a host's copy held
/// no action file at all. They cross by the rule every other file follows, not by what git has
/// indexed: not ignored crosses, ignored never does. A new action a worktree has not committed yet is
/// exactly the one it needs to try on a remote leg, and a worktree's own configuration naming it
/// must not arrive on a host that lacks it.
/// </para>
/// <para>
/// Everything else here stays on its machine, and this decides it in code rather than by
/// configuration or by git's ignore rules: connection data, credentials, runner values, locks and
/// run state are each local to a machine by design, and a .gitignore that has drifted must not be
/// able to send them anywhere. The same holds for each action's own <c>build</c> and
/// <c>artifacts</c>, at any depth: those are the run state of whichever machine made them, carried
/// between hosts only by name, with <c>sync --artifact</c>. <c>config.json</c> crosses too, by a step
/// of its own that writes it last.
/// </para>
/// <para>
/// One rule for both sides of a sync. The side that sends and the side that is written read their
/// trees through it, so a file one side would carry is a file the other side can see and, when the
/// tree no longer has it, remove: a stale action left on a host would otherwise sit above a new
/// grouped one and be refused there as an action inside an action.
/// </para>
/// </remarks>
public static class HarnessDirectorySync
{
    private const string Harness = HarnessLayout.DirectoryName;

    private const string Runner = HarnessLayout.RunnerDirectoryRelative;

    private const string Actions = HarnessLayout.RunnerActionsDirectoryRelative;

    // The way down to the actions, keyed as a check that refuses compares: a directory spelt in another letter case is the
    // harness's own on Windows and macOS, and what it holds is withheld by any spelling, on every system alike.
    private static readonly RefusingKey HarnessKey = PathCase.Refusing(Harness);

    private static readonly RefusingKey RunnerKey = PathCase.Refusing(Runner);

    private static readonly RefusingKey ActionsKey = PathCase.Refusing(Actions);

    private const string Runs = HarnessLayout.RunsDirectoryRelative;

    private const string HostCopies = HarnessLayout.HostCopiesDirectoryRelative;

    private const string AgentsWork = HarnessLayout.AgentsWorkDirectoryRelative;

    private const string MutationRecord = HarnessLayout.MutationRecordDirectoryRelative;

    private const string DependencySources = HarnessLayout.DependencySourcesDirectoryRelative;

    private const string SyncPieces = HarnessLayout.SyncPiecesDirectoryRelative;

    private const string BuildsSaid = HarnessLayout.BuildsSaidDirectoryRelative;

    private const string CodebaseGraph = HarnessLayout.CodebaseGraphDirectoryRelative;

    /// <summary>
    /// Whether <paramref name="relativePath"/> is inside the harness's own directory and is never
    /// carried by an ordinary sync, nor deleted by one.
    /// </summary>
    /// <param name="relativePath">A path relative to the tree root, with forward separators.</param>
    /// <remarks>
    /// False for a path outside that directory, which the ordinary rules decide, and false for the
    /// directories a walk has to open on its way to the actions and for everything under the
    /// actions that is not an action's own <c>build</c> or <c>artifacts</c>: those are decided by
    /// the ordinary rules too, exactly as the rest of the tree is. Compared in any spelling a file system takes for the
    /// directory (<see cref="PathCase.Refusing"/>), on both sides of a sync alike.
    /// </remarks>
    public static bool Withholds(string relativePath)
    {
        ArgumentNullException.ThrowIfNull(relativePath);

        var path = PathCase.Refusing(relativePath);

        if (!PathCase.RefusingAtOrBelow(HarnessKey, path))
        {
            return false;
        }

        // The way down to the actions has to be opened, or nothing under it is ever seen.
        if (path == HarnessKey || path == RunnerKey || path == ActionsKey)
        {
            return false;
        }

        return PathCase.RefusingBeneath(Actions, relativePath) is not { } ofActions || ofActions.Split('/').Any(ActionPath.Reserved);
    }

    /// <summary>
    /// Whether <paramref name="relativePath"/> is, or is inside, what the harness writes into its own directory as it
    /// works: each run's records, the record of the copies hosts keep, the record of each leg's mutation verdicts, the
    /// dependency sources a mutation worker is given, the pieces of a file a sync is bringing in, what each build of a leg said
    /// as it ended, the checkout's own codebase graph, and each action's own <c>build</c> and <c>artifacts</c>, at whatever
    /// depth the action is grouped. The run state of whichever machine made it, which no sync carries, and which no one
    /// edits by hand.
    /// </summary>
    /// <param name="relativePath">A path relative to the tree root, with forward separators.</param>
    /// <param name="comparison">
    /// How the path is compared with the directories: exactly, as a sync's two sides list their files, or as a machine
    /// compares its paths, where a path that names a place by another spelling of it must name the same place.
    /// </param>
    public static bool IsRunState(string relativePath, StringComparison comparison = StringComparison.Ordinal)
    {
        ArgumentNullException.ThrowIfNull(relativePath);

        return IsAt(relativePath, Runs, comparison)
            || IsAt(relativePath, HostCopies, comparison)
            || IsAt(relativePath, AgentsWork, comparison)
            || IsAt(relativePath, MutationRecord, comparison)
            || IsAt(relativePath, DependencySources, comparison)
            || IsAt(relativePath, SyncPieces, comparison)
            || IsAt(relativePath, BuildsSaid, comparison)
            || IsAt(relativePath, CodebaseGraph, comparison)
            || InAnActionsRunState(relativePath, comparison);
    }

    private static bool InAnActionsRunState(string relativePath, StringComparison comparison = StringComparison.Ordinal)
        => relativePath.StartsWith(Actions + "/", comparison)
            && relativePath[(Actions.Length + 1)..].Split('/').Any(ActionPath.Reserved);

    /// <summary>Whether <paramref name="relativePath"/> is <paramref name="directory"/> or inside it, both relative with forward separators.</summary>
    /// <param name="relativePath">The path.</param>
    /// <param name="directory">The directory.</param>
    /// <param name="comparison">How the two are compared.</param>
    internal static bool IsAt(string relativePath, string directory, StringComparison comparison = StringComparison.Ordinal)
        => string.Equals(relativePath, directory, comparison) || relativePath.StartsWith(directory + "/", comparison);
}
