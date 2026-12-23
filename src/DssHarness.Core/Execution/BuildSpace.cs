using System.Text.Json.Serialization;
using DssHarness.Core.FileSystem;

namespace DssHarness.Core.Execution;

/// <summary>
/// What a leg's build directory held, whether it was removed, and the room on its filesystem - with what the mutation
/// workers kept in its tree held, where a clean dealt with any.
/// </summary>
/// <param name="Directory">The build directory, on the machine that holds it.</param>
/// <param name="BuildBytes">
/// What it held, with what earlier removals of it had left aside: what was removed of the two - of what was left aside
/// alone, where the directory itself did not go (<paramref name="Removed"/>) - or, in a dry run, what is there. 0 where
/// neither was measured, and this says the leg's mutation workers and copies alone.
/// </param>
/// <param name="Removed">
/// Whether the directory itself was removed, whole: never for what earlier removals of it had left aside, which goes from
/// beside a directory a run is building in, or one that could not be removed, too.
/// </param>
/// <param name="Disk">
/// The room on its filesystem - after the removal, of the leg's mutation workers too, where there was one - or
/// <see langword="null"/> where it could not be measured.
/// </param>
/// <remarks>Wherever it is read back - a ledger's line among them (<see cref="LedgerDocument"/>) - each member must be there but <paramref name="Disk"/>, <see cref="WorkerBytes"/>, <see cref="CopyBytes"/>, <see cref="WorkersUncounted"/> and <see cref="CopiesUncounted"/>, as every release that wrote one wrote each of the rest; each of those five is left out where it is null - the second and the third by every release before 0.6.11 and 0.6.14 too, the last two by every one up to 0.7.2 - and read as null.</remarks>
public sealed record BuildSpace([property: JsonRequired] string Directory, [property: JsonRequired] long BuildBytes, [property: JsonRequired] bool Removed, DiskSpace? Disk)
{
    /// <summary>
    /// What the mutation workers kept in the leg's tree held, with what an earlier removal of them left aside: what
    /// was removed of them - 0 where every one there was kept - or, in a dry run, what is there.
    /// <see langword="null"/> where the leg keeps none, or a dry run could not count them all
    /// (<see cref="WorkersUncounted"/>), for a number without those would say less than is there. Carried wherever anything named as a worker of the leg's was
    /// found: a leg whose build directory was not removed or measured - a link, locked or not removable - has a space that
    /// says this, the copies and what went of what earlier removals of the directory had left aside, nothing of the
    /// directory and no room. A host holding no copy of the tree holds none of its workers.
    /// </summary>
    public long? WorkerBytes { get; init; }

    /// <summary>
    /// How many of them a dry run could not count, which then gives no <see cref="WorkerBytes"/>: each is named on the leg's
    /// line with why. <see langword="null"/> where every one was counted, where they could not be listed, which the line
    /// says, and for a clean that removes, whose bytes are what went.
    /// </summary>
    public int? WorkersUncounted { get; init; }

    /// <summary>
    /// What the copies of its tree the leg's legs work in held: what was removed of them - 0 where every one there was
    /// kept - or, in a dry run, what is there. <see langword="null"/> where the tree keeps none, whatever the
    /// configuration says now - a copy made under a setting since changed is still the leg's - or a dry run could not count
    /// them all (<see cref="CopiesUncounted"/>).
    /// </summary>
    public long? CopyBytes { get; init; }

    /// <summary>How many of the copies a dry run could not count, as <see cref="WorkersUncounted"/> says it of the workers.</summary>
    public int? CopiesUncounted { get; init; }

    /// <summary>
    /// This space, saying what the mutation workers and the copies kept in the leg's tree held, each where there was any:
    /// the one way a clean says it, of a leg here, of the workers an earlier version kept and of a host's answer alike, so a
    /// number is never said beside how many it leaves out (<see cref="KeptSpace"/>).
    /// </summary>
    /// <param name="workers">What the workers held.</param>
    /// <param name="copies">What the copies held.</param>
    internal BuildSpace With(KeptSpace? workers, KeptSpace? copies) => this with
    {
        WorkerBytes = workers?.Bytes,
        WorkersUncounted = workers?.Uncounted,
        CopyBytes = copies?.Bytes,
        CopiesUncounted = copies?.Uncounted,
    };

    /// <summary>
    /// Why this, read back from a line, is a space no build of this tool writes: one kind of the copies said both as how much
    /// they hold and as how many could not be counted, which <see cref="With"/> never says. <see langword="null"/> where it is one.
    /// </summary>
    internal string? Problem()
        => (WorkerBytes, WorkersUncounted) is (not null, not null) ? Both("workerBytes", "workersUncounted")
            : (CopyBytes, CopiesUncounted) is (not null, not null) ? Both("copyBytes", "copiesUncounted")
            : null;

    private static string Both(string bytes, string uncounted) => $"'{bytes}' beside '{uncounted}', which no line carries: a number is given only where every one was counted";
}

/// <summary>
/// What one kind of the copies kept in a tree - its mutation workers, or the copies its legs work in, with what earlier
/// removals of them left aside - holds together, as a clean says it: a number, or how many of them could not be counted, and
/// never both, for a number without those would say less than is there. Neither where not every one could be listed.
/// </summary>
internal sealed record KeptSpace
{
    private KeptSpace(long? bytes, int? uncounted) => (Bytes, Uncounted) = (bytes, uncounted);

    /// <summary>How many bytes they hold, where every one was counted; or how many went.</summary>
    public long? Bytes { get; }

    /// <summary>How many of them could not be counted, where any could not.</summary>
    public int? Uncounted { get; }

    /// <summary>What is there where they could not all be listed: not known, nor how many of them there are.</summary>
    public static KeptSpace Unlisted { get; } = new(null, null);

    /// <summary>What a removal removed of them, which is counted as it goes.</summary>
    /// <param name="bytes">How many bytes went.</param>
    public static KeptSpace Gone(long bytes) => new(bytes, null);

    /// <summary>What a measuring found there.</summary>
    /// <param name="each">What each of them holds, left aside ones among them; <see langword="null"/> for one that could not be counted.</param>
    /// <param name="listed">Whether every one there is among them; where not, what they hold is no word of what is there.</param>
    /// <exception cref="Results.HarnessException">They pass what a count of bytes holds together.</exception>
    public static KeptSpace There(IReadOnlyList<long?> each, bool listed = true)
    {
        // Where not every one was listed, neither how much they hold nor how many could not be counted is known: a count of
        // those it met would read as all that could not be.
        if (!listed)
        {
            return Unlisted;
        }

        var uncounted = each.Count(bytes => bytes is null);

        return uncounted > 0 ? new(null, uncounted) : new(Sync.SyncServe.Together(each.OfType<long>(), "the copies kept in a tree"), null);
    }
}
