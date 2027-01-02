using System.Globalization;
using DssHarness.Core.Build;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Output;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Space;
using DssHarness.Core.Worktrees;

namespace DssHarness.Core.Runs;

/// <summary>One build directory of another tree that making room for a leg removed.</summary>
/// <param name="Tree">The tree it was in, as a line calls it: <c>worktree o1/xa</c>.</param>
/// <param name="Directory">The build directory.</param>
/// <param name="Bytes">What was removed of it.</param>
/// <param name="LastBuiltUtc">When a build last wrote its record there: what made it the least recently built.</param>
public sealed record ReclaimedBuild(string Tree, string Directory, long Bytes, DateTime LastBuiltUtc);

/// <summary>What making room for a leg from other trees' idle builds came to.</summary>
/// <param name="Removed">Each build directory removed, the least recently built first.</param>
/// <param name="Before">The room on the filesystem as it was read before anything was removed.</param>
/// <param name="After">The room as it was read once the removing ended; <see langword="null"/> where it could not be read again.</param>
/// <param name="Left">
/// Each idle-looking build there that was not removed, and why: a run or a sweep holding it, a lock that could not be read,
/// work in a repository in it that is found nowhere else, or a removal that failed.
/// </param>
public sealed record ReclaimedRoom(IReadOnlyList<ReclaimedBuild> Removed, DiskSpace Before, DiskSpace? After, IReadOnlyList<string> Left)
{
    /// <summary>
    /// The leg making room on the filesystem already, where one was: nothing was looked at or removed, and the room is to be
    /// read again once it has made it.
    /// </summary>
    public RoomMaking? Behind { get; init; }

    /// <summary>
    /// The place the walk could not see past that ended the making of room part way - removing a build, leaving its note, or
    /// reading the room after - or <see langword="null"/> where none did. Whoever made the room says what went
    /// (<see cref="Describe"/>) and then raises it, so neither hides the other.
    /// </summary>
    public UntoldPathException? Untold { get; init; }

    /// <summary>Why nothing at all was removed, where something says more than the builds <see cref="Left"/> names.</summary>
    public string? Unmade { get; init; }

    /// <summary>What was removed, in all.</summary>
    public long Bytes => Removed.Sum(build => build.Bytes);

    /// <summary>
    /// What was done as a leg's line says it: <c>removed ~15.8 GiB of other trees' idle builds on '/' to make room:
    /// worktree o1/xa's at '...', last built 2026-11-15 10:02 UTC; 1.9 GiB free before, 17.7 GiB after</c>, with what was
    /// left and why after it; or the leg making room there already, behind which this one waits.
    /// </summary>
    public string Describe()
    {
        if (Behind is { } behind)
        {
            return $"{behind.Describe()} is making room on '{Before.Filesystem}' from other trees' idle builds, so this leg removes none "
                + "beside it, and reads the room again once it has";
        }

        var said = Removed.Count == 0
            ? $"no other tree's idle build on '{Before.Filesystem}' could be removed to make room" + (Unmade is { } unmade ? $": {unmade}" : string.Empty)
            : $"removed ~{DiskSpace.Size(Bytes)} of other trees' idle builds on '{Before.Filesystem}' to make room: "
                + string.Join(", ", Removed.Select(build => $"{build.Tree}'s at '{build.Directory}', last built {IdleBuilds.Said(build.LastBuiltUtc)}"))
                + $"; {DiskSpace.Size(Before.FreeBytes)} free before, "
                + (After is { } after ? $"{DiskSpace.Size(after.FreeBytes)} after" : "and the room after could not be read");

        return Left.Count == 0 ? said : $"{said}; {ReportText.Apart(Left)}";
    }
}

/// <summary>
/// The trees whose idle builds a leg may remove to make room on the machine its process runs on, and where the lock that
/// holds each one's builds is kept.
/// </summary>
/// <param name="Trees">
/// The repository's other trees on that machine, the leg's own and its copies left out: the main checkout, each worktree and
/// agent's repository, and each copy one of them keeps in its <c>.legs</c> - or, on a host, its copy of the main checkout
/// and each worktree's copy beside it.
/// </param>
/// <param name="Layout">
/// The repository whose lock file holds the builds of every one of them, or <see langword="null"/> where each is a copy a
/// host keeps, a repository of its own whose lock is its own.
/// </param>
/// <param name="For">Whom the room is made for, as the note left where a build was says it: <c>leg 'linux' of the main checkout</c>.</param>
/// <param name="RunId">The run the leg is part of, which its making of room is recorded under.</param>
public sealed record IdleBuildsScope(IReadOnlyList<RepositoryTree> Trees, HarnessLayout? Layout, string For, string RunId)
{
    /// <summary>
    /// The trees of <paramref name="trees"/> whose idle builds leg <paramref name="leg"/> may remove: every one but its own
    /// tree <paramref name="tree"/>, the tree it works in - <paramref name="workTree"/>, the same or a copy of it - and each
    /// copy its own tree keeps in <c>.legs</c>, which are its own work's.
    /// </summary>
    /// <param name="trees">The repository's trees on the machine the leg's process runs on, as they were listed.</param>
    /// <param name="tree">The leg's own tree.</param>
    /// <param name="workTree">The tree its work runs in: <paramref name="tree"/>, or a copy of it.</param>
    /// <param name="leg">The leg, as the note left where a build was names it.</param>
    /// <param name="layout">The repository whose lock holds every tree's builds, or <see langword="null"/> where each is its own.</param>
    /// <param name="runId">The run the leg is part of.</param>
    /// <param name="comparison">How the machine compares paths.</param>
    public static IdleBuildsScope Beside(RepositoryTreesFound trees, string tree, string workTree, string leg, HarnessLayout? layout, string runId, StringComparison comparison)
    {
        ArgumentNullException.ThrowIfNull(trees);
        ArgumentException.ThrowIfNullOrWhiteSpace(tree);
        ArgumentException.ThrowIfNullOrWhiteSpace(workTree);
        ArgumentException.ThrowIfNullOrWhiteSpace(runId);

        bool Own(RepositoryTree candidate)
            => PathContainment.AreSame(candidate.Root, workTree, comparison)
                || PathContainment.AreSame(candidate.Root, tree, comparison)
                || (candidate.LegCopy && PathContainment.IsStrictlyInside(tree, candidate.Root, comparison));

        var named = trees.Trees.FirstOrDefault(candidate => PathContainment.AreSame(candidate.Root, workTree, comparison))?.Name ?? $"'{workTree}'";

        return new IdleBuildsScope([.. trees.Trees.Where(candidate => !Own(candidate))], layout, $"leg '{leg}' of {named}", runId);
    }
}

/// <summary>
/// Makes room for a heavy leg from the build directories the repository's other trees keep on the same filesystem of its
/// machine that nothing holds (<see cref="Configuration.AdmissionSettings.ReclaimIdleBuilds"/>): the least recently built
/// first, one at a time, until what was removed covers what the leg is to have made - and never one a run's lock names,
/// one a sweep of its variant in that tree holds, one a repository in which holds work found nowhere else, or one of the leg's own tree; and none at all where every one that could
/// be removed comes to less than the least the leg must have. Each is removed as <c>clean --legs</c> removes a build
/// directory (<see cref="BuildDirectoryRemoval"/>), and leaves a note where it was that its tree's next build says.
/// </summary>
/// <remarks>
/// <para>
/// A build directory is one below a tree's <c>build</c> holding the record a build of this tool writes as it begins
/// (<see cref="BuildRecord.FileName"/>): what a build of any variant left, whatever the tree's configuration says now, and
/// never a directory the tool did not make. A link there is left: what it holds is wherever it points. The least recently
/// built is the one whose record was written longest ago. Only directories on the filesystem that is short count: removing
/// one elsewhere gives that filesystem nothing - nor does removing anything inside a WSL distribution give the drive its
/// disk grows on any room back. What each holds is what its last finished build recorded, or, where none did, what it holds.
/// </para>
/// <para>
/// One leg makes room on a filesystem at a time, across every command this user runs on the machine
/// (<see cref="MachineDispatchQueue.MakeRoomOn"/>): a leg that finds another making room there removes nothing beside it, and is
/// told so, to read the room again once that one has; the room is read again once the making is held, and what another
/// leg made since the caller read it is room the leg no longer lacks.
/// </para>
/// <para>
/// A consumer's arm64 host of 47 GiB held five trees' copies, a full build taking about 16 GiB: with other trees' idle
/// builds there, two legs were stopped at the floor mid-build, and removing an idle tree's build by hand made the room.
/// </para>
/// </remarks>
/// <param name="runLock">Reads which run or sweep holds a build.</param>
/// <param name="fileSystem">Lists, measures and removes the builds.</param>
/// <param name="slots">The machine's heavy-leg records, which hold which leg makes room on each filesystem.</param>
/// <param name="clock">When a build was removed, as its note says it.</param>
/// <param name="loss">Tells what work would go with a build.</param>
public sealed class IdleBuilds(RunLock runLock, IFileSystem fileSystem, MachineDispatchQueue slots, TimeProvider clock, RepositoryLoss loss)
{
    /// <summary>The command a removal asks the lock under: the leg's admission's.</summary>
    public const string CommandName = MachineDispatchQueue.CommandName;

    private readonly RunLock _runLock = runLock;
    private readonly IFileSystem _fileSystem = fileSystem;
    private readonly MachineDispatchQueue _slots = slots;
    private readonly TimeProvider _clock = clock;
    private readonly BuildDirectoryRemoval _removal = new(runLock, fileSystem);

    /// <summary>
    /// Removes idle builds of <paramref name="scope"/>'s trees on the filesystem <paramref name="read"/> was read on, the
    /// least recently built first, until what was removed comes to <paramref name="most"/> - and none where all that could
    /// be removed comes to less than <paramref name="least"/>, which would make the leg no room it can go on with. Both are
    /// what the leg lacks beside <paramref name="read"/>: room another leg made there since is counted as made.
    /// <see langword="null"/> where nothing is to be removed - the room is there now, or no tree keeps a build there - or
    /// where the room there cannot be read.
    /// </summary>
    /// <param name="scope">The trees, the lock that holds their builds, and whom the room is made for.</param>
    /// <param name="read">The room on the filesystem that is short of it, as the leg read it; its filesystem is a path there.</param>
    /// <param name="least">The least the leg must have made, without which nothing is removed.</param>
    /// <param name="most">The most it is to have made, at least <paramref name="least"/>.</param>
    /// <param name="cancellationToken">Stops the making before anything is removed; from the first removal on it goes to its end, so what went is said.</param>
    /// <exception cref="UntoldPathException">
    /// A place could not be told before anything was removed. One met from then on is answered beside what went
    /// (<see cref="ReclaimedRoom.Untold"/>).
    /// </exception>
    public async Task<ReclaimedRoom?> MakeRoomAsync(IdleBuildsScope scope, DiskSpace read, long least, long most, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(read);
        ArgumentOutOfRangeException.ThrowIfLessThan(most, least);

        if (least <= 0)
        {
            return null;
        }

        RoomMakingHold making;

        try
        {
            making = _slots.MakeRoomOn(scope.RunId, scope.For, read.Filesystem);
        }
        catch (HarnessException ex) when (KnownCauses.Answerable(ex))
        {
            return new ReclaimedRoom([], read, null, []) { Unmade = ex.Message.TrimEnd('.') };
        }

        using (making)
        {
            if (making.By is { } by)
            {
                return new ReclaimedRoom([], read, null, []) { Behind = by };
            }

            // Read again now that no other leg makes room here: what one made since the leg read the room, it lacks no more.
            if (DiskSpace.Measure(_fileSystem, read.Filesystem).Space is not { } before)
            {
                return null;
            }

            var made = before.FreeBytes - read.FreeBytes;

            if (least - made <= 0)
            {
                return null;
            }

            return await RemoveAsync(scope, before, least - made, most - made, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>A time as a line about a build says it: <c>2026-11-15 10:02 UTC</c>.</summary>
    /// <param name="utc">The time, in UTC.</param>
    internal static string Said(DateTime utc) => utc.ToString("yyyy-MM-dd HH:mm 'UTC'", CultureInfo.InvariantCulture);

    /// <summary>
    /// Removes what <see cref="MakeRoomAsync"/> decided to, holding the making of room on <paramref name="before"/>'s filesystem:
    /// the builds no run or sweep holds, weighed first, and removed only where they come to <paramref name="least"/>. A
    /// place that could not be told, met from the first removal on, ends the making there, answered beside what had gone.
    /// </summary>
    private async Task<ReclaimedRoom?> RemoveAsync(IdleBuildsScope scope, DiskSpace before, long least, long most, CancellationToken cancellationToken)
    {
        var left = new List<string>();
        var candidates = Candidates(scope, before.Filesystem, left);

        if (candidates.Count == 0 && left.Count == 0)
        {
            return null;
        }

        // Weighed before any is removed: where all that could be removed comes to less than the least the leg must have, it
        // would destroy every one of them and still not let the leg go on.
        var free = new List<Candidate>();

        foreach (var candidate in candidates)
        {
            if (HeldOrUnread(scope, candidate, left) || await HoldsWorkAsync(candidate, left, cancellationToken).ConfigureAwait(false))
            {
                continue;
            }

            free.Add(candidate);
        }

        var removable = free.Sum(candidate => candidate.Bytes);

        if (removable < least)
        {
            return new ReclaimedRoom([], before, before, left)
            {
                Unmade = free.Count == 0
                    ? null
                    : $"what no run or sweep holds there - {ReportText.Counted(free.Count, "build")} - comes to ~{DiskSpace.Size(removable)}, "
                        + $"less than the ~{DiskSpace.Size(least)} the leg lacks, so none of it was removed",
            };
        }

        var removed = new List<ReclaimedBuild>();
        var freed = 0L;
        UntoldPathException? untold = null;

        foreach (var candidate in free)
        {
            if (untold is not null || freed >= most)
            {
                break;
            }

            var (tree, directory, lastBuilt, _) = candidate;
            BuildDirectoryRemoved? removal = null;

            try
            {
                // Asked again as it is removed: a run or a sweep may have taken it since it was weighed, or a person worked in it.
                if (HeldOrUnread(scope, candidate, left) || await HoldsWorkAsync(candidate, left, CancellationToken.None).ConfigureAwait(false))
                {
                    continue;
                }

                removal = _removal.Remove(LayoutOf(scope, tree), tree.Root, directory, PlacedLeg.BuildLock(HostId.Local, tree.Root, Path.GetFileName(directory), RunId.New(), CommandName));

                // What earlier removals of it had left aside is room made, whether or not a run took the build meanwhile, and
                // whatever ended this one.
                freed += removal.Bytes;
                removal.Met?.Throw();

                if (removal.HeldBy is { } holder)
                {
                    // Taken since it was asked about: what an earlier removal of it had left aside went before that, which
                    // is room made that no other line says.
                    left.Add($"{tree.Name}'s build at '{directory}' was left, as a run holds it: {holder.TrimEnd('.')}{PartWay(removal, directory)}");
                    continue;
                }

                if (removal.Removed)
                {
                    removed.Add(new ReclaimedBuild(tree.Name, directory, removal.Bytes, lastBuilt));
                }
            }
            catch (UntoldPathException met)
            {
                untold = met;
                left.Add($"{tree.Name}'s build at '{directory}' could not be removed whole, as a place there could not be told{PartWay(removal, directory)}");
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
            {
                left.Add($"{tree.Name}'s build at '{directory}' could not be removed: {ex.Message.TrimEnd('.')}{PartWay(removal, directory)}");
            }
            catch (HarnessException ex) when (KnownCauses.Answerable(ex))
            {
                // The lock's alone: nothing is moved until it has answered, and what a move is followed by raises no such end.
                left.Add($"{tree.Name}'s build at '{directory}' was left, as its tree's lock could not be read: {ex.Message.TrimEnd('.')}{PartWay(removal, directory)}");
            }

            if (removal is not { Moved: true })
            {
                continue;
            }

            // Said by its tree's next build, which starts from nothing - wherever the directory was moved aside, whatever then
            // ended its removal. The build is gone whether or not the note is left.
            try
            {
                ReclaimedBuildNote.Write(_fileSystem, directory, $"its build directory was removed {Said(_clock.GetUtcNow().UtcDateTime)}, to make room for {scope.For}");
            }
            catch (UntoldPathException met)
            {
                untold ??= met;
                left.Add($"no note was left where {tree.Name}'s build at '{directory}' was, so its next build will not say why it starts from nothing, as a place there could not be told");
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
            {
                left.Add($"no note was left where {tree.Name}'s build at '{directory}' was, so its next build will not say why it starts from nothing: {ex.Message.TrimEnd('.')}");
            }
        }

        DiskSpace? after = null;

        try
        {
            after = DiskSpace.Measure(_fileSystem, before.Filesystem).Space;
        }
        catch (UntoldPathException met)
        {
            untold ??= met;
        }

        return new ReclaimedRoom(removed, before, after, left) { Untold = untold };
    }

    /// <summary>What <paramref name="removal"/>, which did not end whole, did of the build at <paramref name="directory"/>, after the words of why.</summary>
    private static string PartWay(BuildDirectoryRemoved? removal, string directory)
        => string.Concat((removal?.PartWay(directory, "the next removal of that build") ?? []).Select(part => $"; {part}"));

    /// <summary>
    /// Whether <paramref name="candidate"/> is not to be removed now - a sweep of its variant in its tree holds it, or a run
    /// building it, or its tree's lock cannot be read, which tells neither - each said in <paramref name="left"/>.
    /// </summary>
    private bool HeldOrUnread(IdleBuildsScope scope, Candidate candidate, List<string> left)
    {
        var (tree, directory, _, _) = candidate;

        try
        {
            if (BuildHolders.Of(_runLock, LayoutOf(scope, tree), tree.Root, directory, CommandName) is { } holding)
            {
                left.Add($"{tree.Name}'s build at '{directory}' was left, as {holding}");
                return true;
            }

            return false;
        }
        catch (HarnessException ex) when (KnownCauses.Answerable(ex))
        {
            left.Add($"{tree.Name}'s build at '{directory}' was left, as its tree's lock could not be read: {ex.Message.TrimEnd('.')}");
            return true;
        }
    }

    /// <summary>
    /// Whether <paramref name="candidate"/> is not to be removed for a repository in it with work found nowhere else, or one that cannot be asked,
    /// said in <paramref name="left"/>: nobody looks at what a leg removes to make itself room.
    /// </summary>
    private async Task<bool> HoldsWorkAsync(Candidate candidate, List<string> left, CancellationToken cancellationToken)
    {
        var (tree, directory, _, _) = candidate;

        if (await loss.HeldInAsync(directory, tree.Root, new FolderMeasures(), cancellationToken).ConfigureAwait(false) is not { } held)
        {
            return false;
        }

        left.Add($"{tree.Name}'s build at '{directory}' was left, as {held}");
        return true;
    }

    /// <summary>The lock that holds <paramref name="tree"/>'s builds: the repository's, or a host's copy's own.</summary>
    private static HarnessLayout LayoutOf(IdleBuildsScope scope, RepositoryTree tree) => scope.Layout ?? new HarnessLayout(tree.Root, tree.Root);

    /// <summary>
    /// Every build directory <paramref name="scope"/>'s trees keep on <paramref name="filesystem"/>, the least recently
    /// built first, with what each holds. A tree whose build root cannot be looked in has nothing of it removed, and is said
    /// in <paramref name="left"/>; a build directory that cannot be looked at is left alone, and named there
    /// (<see cref="CandidateAt"/>).
    /// </summary>
    private List<Candidate> Candidates(IdleBuildsScope scope, string filesystem, List<string> left)
    {
        var found = new List<Candidate>();

        foreach (var tree in scope.Trees)
        {
            var root = Path.Combine(tree.Root, VariantKey.BuildRootName);

            try
            {
                if (!_fileSystem.IsDirectoryOrUnlooked(root) || _fileSystem.IsLink(root))
                {
                    continue;
                }

                foreach (var directory in _fileSystem.EnumerateDirectories(root))
                {
                    if (CandidateAt(tree, directory, filesystem, left) is { } candidate)
                    {
                        found.Add(candidate);
                    }
                }
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
            {
                // The tree's builds could not be listed: that is said among what was left. An untold place never
                // comes here: FileFailure lets it through, raised naming the place.
                left.Add($"{tree.Name}'s builds at '{root}' could not be looked at: {ex.Message.TrimEnd('.')}");
            }
        }

        return [.. found.OrderBy(candidate => candidate.LastBuilt)];
    }

    /// <summary>
    /// The build directory <paramref name="directory"/> of <paramref name="tree"/>, where it is one a build of this tool
    /// recorded on <paramref name="filesystem"/>, with what it holds; null for any other. One that cannot be looked at or
    /// measured is named in <paramref name="left"/> with why, for itself alone: the tree's others are still weighed, and
    /// make the room.
    /// </summary>
    private Candidate? CandidateAt(RepositoryTree tree, string directory, string filesystem, List<string> left)
    {
        try
        {
            var record = Path.Combine(directory, BuildRecord.FileName);

            // An aside a removal left, a link, and a directory no build of this tool recorded are none of its.
            if (RemovalAside.Was(Path.GetFileName(directory)) is not null
                || _fileSystem.IsLink(directory)
                || !_fileSystem.IsFileOrUnlooked(record))
            {
                return null;
            }

            if (!DiskSpace.Measure(_fileSystem, directory).IsMeasured(out var room, out var unread))
            {
                left.Add($"{tree.Name}'s build at '{directory}' was left, as the room at it could not be measured: {unread}");
                return null;
            }

            return !string.Equals(room.Filesystem, filesystem, StringComparison.Ordinal)
                ? null
                : new Candidate(tree, directory, _fileSystem.LastWriteTimeUtc(record), BuildRecord.BytesIn(_fileSystem, directory) ?? _fileSystem.DirectorySize(directory));
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            left.Add($"{tree.Name}'s build at '{directory}' could not be looked at: {ex.Message.TrimEnd('.')}");
            return null;
        }
    }

    /// <summary>A build directory of another tree that may be removed, when a build last recorded it, and what it holds.</summary>
    private sealed record Candidate(RepositoryTree Tree, string Directory, DateTime LastBuilt, long Bytes);
}
