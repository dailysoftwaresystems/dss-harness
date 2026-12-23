using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Legs;
using DssHarness.Core.Mutations;
using DssHarness.Core.Results;
using DssHarness.Core.Sync;

namespace DssHarness.Core.Worktrees;

/// <summary>
/// One line of what removing the copies kept in a worktree - the mutation workers its sweeps made, the copies of it its
/// legs work in and the copies hosts keep that lie in it - says, in the family's own words, with what that line is to the deletion that would remove them. It is
/// exactly one of three: a copy a run or a sweep holds - or the worktree itself, where one is at work in it - which leaves the
/// removal unfinished until that has ended; what
/// keeps the removal from finishing that no waiting ends - a copy that could not be told or removed, or copies that could
/// not be looked for - until it is put right; or what is only said, as a directory no sync made, which goes with the
/// worktree.
/// </summary>
public sealed record KeptCopyLine
{
    private KeptCopyLine(string line, string? heldPath, LockAsked? asked, LogOwner? claim, CopyLeft? keeps, string? why = null)
    {
        Line = line;
        Why = why ?? line;
        HeldPath = heldPath;
        Asked = asked;
        Claim = claim;
        Keeps = keeps;
    }

    /// <summary>The line, as the deletion says it.</summary>
    public string Line { get; }

    /// <summary>
    /// Why, in the words it was met in and no more, as an end over the same thing says it, so it is never said twice beside one;
    /// the line itself where nothing shorter says it.
    /// </summary>
    public string Why { get; }

    /// <summary>
    /// Whether the line speaks of one copy kept in the worktree that the removal cannot take as it stands, by its whole line,
    /// which no other words hold (<see cref="Left"/>); false for a family that could not be looked for, a place the look could
    /// not see past, the worktree's own lock, a held copy and what is only said, whose why is said in other answers too.
    /// </summary>
    public bool OfOneCopy { get; private init; }

    /// <summary>Where the copy a run or a sweep holds is, where the line names one; <see langword="null"/> otherwise.</summary>
    public string? HeldPath { get; }

    /// <summary>
    /// What a lock is asked for the run that holds the copy, as its removal asks it, and which lock, where a lock is what holds
    /// it: the repository's, for a leg copy and the worktree itself; for a host copy, the copy's own - or the record
    /// of the holds on the places of hosts' copies, where a sync's write holds its place - as its family asked it
    /// (<see cref="Sync.WorkerLeft.Asked"/>); <see langword="null"/> where a claim of the family's own names the holder, as a
    /// sweep's claim names a mutation worker's, and where the line names no holder.
    /// </summary>
    public LockAsked? Asked { get; }

    /// <summary>
    /// What the claim of the family's own that holds the copy records of its holder - its machine, its process, its run
    /// and when it claimed the copy - where such a claim names the holder; <see langword="null"/> where the lock holds the
    /// copy (<see cref="Asked"/>), and where the line names no holder. A claim that does not read keeps no copy held: whether
    /// a sweep holds it cannot be told, and it is left so (<see cref="Sync.WorkerLeft.Untold"/>), never on a held line.
    /// </summary>
    public LogOwner? Claim { get; }

    /// <summary>
    /// What it adds to the end of the removal it keeps from finishing, as every copy a removal left does
    /// (<see cref="Verdicts.OfARemoval"/>): held (<see cref="CopyLeft.Held"/>), or the verdict and the code of what cannot be
    /// taken as it stands; <see langword="null"/> for a line that keeps nothing.
    /// </summary>
    public CopyLeft? Keeps { get; }

    /// <summary>
    /// Whether it keeps the removal from finishing until it is put right, as no waiting does. Whether a run or a sweep holds what
    /// it speaks of is not known then either: who holds the copies kept in the worktree is told but in part.
    /// </summary>
    public bool Stops => Keeps is { Verdict: not LegVerdict.RefusedLocked };

    /// <summary>A line that names nothing in the removal's way: what goes with the worktree, or what was removed.</summary>
    /// <param name="line">The line.</param>
    public static KeptCopyLine Said(string line)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(line);

        return new(line, null, null, null, keeps: null);
    }

    /// <summary>A line naming a copy a run or a sweep holds, with what holds it.</summary>
    /// <param name="path">Where the copy is.</param>
    /// <param name="line">The line.</param>
    /// <param name="asked">What a lock is asked for its holder, and which lock, where a lock holds it (<see cref="Asked"/>); <see langword="null"/> where a claim does.</param>
    /// <param name="claim">What the claim that holds it records of its holder, where a claim holds it.</param>
    /// <exception cref="ArgumentException">Both a lock and a claim are said to hold it: a copy is held by one of them.</exception>
    public static KeptCopyLine Held(string path, string line, LockAsked? asked = null, LogOwner? claim = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentException.ThrowIfNullOrWhiteSpace(line);

        if (asked is not null && claim is not null)
        {
            throw new ArgumentException("A copy is held by a lock or by a claim of its family's own, never both.", nameof(claim));
        }

        return new(line, path, asked, claim, CopyLeft.Held);
    }

    /// <summary>
    /// A line naming what the removal cannot take as it stands - a copy that could not be told or removed, whose line is all
    /// that says it (<see cref="Why"/>), or whether a run is at work in the worktree that cannot be told, for a lock that did
    /// not read, whose why is that lock's own failure, so an answer that says the lock already never says it again.
    /// </summary>
    /// <param name="line">The line.</param>
    /// <param name="code">The code of what left it so, weighed by the one map of such a code (<see cref="CopyLeft.Refused"/>).</param>
    /// <param name="why">Why, in the words it was met in, where something shorter than the line says it; <see langword="null"/> for the line itself.</param>
    public static KeptCopyLine Stopping(string line, int code, string? why = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(line);

        return new(line, null, null, null, CopyLeft.Refused(code), why);
    }

    /// <summary>A line saying that a family of the copies could not be looked for, over <paramref name="met"/>.</summary>
    /// <param name="line">The line.</param>
    /// <param name="met">What kept it from being looked for, whose code it keeps the removal in (<see cref="KnownCauses.CodeOfWhatStopped(Exception)"/>).</param>
    public static KeptCopyLine Unlooked(string line, Exception met)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(line);
        ArgumentNullException.ThrowIfNull(met);

        return new(line, null, null, null, CopyLeft.Refused(KnownCauses.CodeOfWhatStopped(met)), met.Message.TrimEnd('.'));
    }

    /// <summary>
    /// A line saying that the look at a family of the copies met <paramref name="place"/>, which it could not see past: what ends
    /// the measure of their removal, naming that place, as the removal itself ends raising it (<see cref="KeptCopiesEnd.Place"/>).
    /// </summary>
    /// <param name="place">The place.</param>
    public static KeptCopyLine PastSeeing(UntoldPathException place)
    {
        ArgumentNullException.ThrowIfNull(place);

        var why = KnownCauses.Refusal(place).Message.TrimEnd('.');

        return new($"which copies kept in it a run or a sweep holds cannot be told: {why}", null, null, null, CopyLeft.Untold, why);
    }

    /// <summary>
    /// What a deletion says of <paramref name="left"/>, a copy of a family kept in the worktree that its removal left, in
    /// the family's own words - the line it says now, and the line it says once the worktree went with it - as the removal's
    /// verdict on it makes both (<see cref="WorkerLeft.Verdict"/>, the one place that weighs what a copy was left as):
    /// refused-locked, a copy a run or a sweep holds, with what its claim records of the holder where a claim holds it;
    /// passed, somebody's, only said; any other - not removed, in whatever verdict the code of what left it so comes to by
    /// the one map of such a code (<see cref="Verdicts.OfACopyLeft"/>): failed, file-failed, stopped, skipped-unavailable,
    /// poisoned among them - what the removal cannot take as it stands. The one place either line is worded, for every
    /// family.
    /// </summary>
    /// <param name="left">The copy left, called by its family (<see cref="Called"/>).</param>
    /// <param name="again">The command that removes it once nothing keeps it, as a line quotes it.</param>
    /// <param name="asked">
    /// What a lock is asked for its holder, and which lock, where a lock holds a copy of its family and the family does not say
    /// it on the copy left - a leg copy's, the repository's lock; <see langword="null"/> where a claim does, or where the copy
    /// left says it (<see cref="WorkerLeft.Asked"/>), which is taken then.
    /// </param>
    /// <exception cref="ArgumentOutOfRangeException">It was left as something this build cannot weigh (<see cref="WorkerLeft.Verdict"/>).</exception>
    public static (KeptCopyLine Told, string WentWithIt) Left(WorkerLeft left, string again, LockAsked? asked = null)
    {
        ArgumentNullException.ThrowIfNull(left);
        ArgumentException.ThrowIfNullOrWhiteSpace(again);

        var member = Called(left.Copy);
        var why = left.Why.TrimEnd('.');
        var forced = $"the {member} '{left.Path}' kept in it went with it, forced: {why}";

        return left.Verdict switch
        {
            LegVerdict.RefusedLocked => (Held(left.Path, $"left the {member} '{left.Path}' kept in it: {why}; {again} removes it once nothing holds it", asked ?? left.Asked, left.Claim), forced),
            LegVerdict.Passed => (Said($"left '{left.Path}', named as a {member} kept in it: {why}"), WorktreeReports.WentWithItsTree(left.Path, member)),
            _ => (Stopping($"left the {member} '{left.Path}' kept in it: {why}; {again} removes it once nothing stops it", left.ExitCode!.Value) with { OfOneCopy = true }, forced),
        };
    }

    /// <summary>
    /// What keeps the tree <paramref name="left"/> was left in from being removed, in its family's own words, as the
    /// removal's verdict on it says it (<see cref="WorkerLeft.Verdict"/>): refused-locked, in use, named with what holds
    /// it; any other but passed - not removed, in the verdict its code comes to (<see cref="Verdicts.OfACopyLeft"/>) - what
    /// could not be removed. The tree's own copy, which a run works in, is none kept in it: why it was left alone is said. The
    /// one wording of it, for every family, whether the tree is a worktree a
    /// deletion refuses or a host's copy of one that stays.
    /// </summary>
    /// <param name="left">The copy that keeps its tree, called by its family (<see cref="Called"/>).</param>
    /// <exception cref="ArgumentOutOfRangeException">The verdict on it is none that keeps a tree: a copy only said keeps nothing.</exception>
    public static string Keeping(WorkerLeft left)
    {
        ArgumentNullException.ThrowIfNull(left);

        return left.Verdict switch
        {
            LegVerdict.Passed => throw new ArgumentOutOfRangeException(nameof(left), LegVerdict.Passed, "Only a copy left held or not removed keeps its tree; this one keeps nothing."),
            _ when left.Copy == KeptCopy.Tree => left.Why.TrimEnd('.'),
            LegVerdict.RefusedLocked => $"a {Called(left.Copy)} kept in it is in use - '{left.Path}': {left.Why.TrimEnd('.')}",
            _ => $"a {Called(left.Copy)} kept in it could not be removed - {left.Told().TrimEnd('.')}",
        };
    }

    /// <summary>
    /// What a line calls one copy kept in a tree, in the singular, by which family's it is (<see cref="WorkerLeft.Copy"/>):
    /// <c>mutation worker</c>, <c>leg copy</c>, <c>host copy</c>. The one place that says it, for every line of a removal of such copies.
    /// </summary>
    /// <param name="copy">Which copy it is.</param>
    /// <exception cref="ArgumentOutOfRangeException">It is the tree itself, which is no copy kept in one, or none this build knows.</exception>
    public static string Called(KeptCopy copy) => copy switch
    {
        KeptCopy.Worker => MutationWorkers.Member,
        KeptCopy.Leg => LegCopies.Member,
        KeptCopy.Host => HostCopies.Member,
        _ => throw new ArgumentOutOfRangeException(nameof(copy), copy, "Only a copy kept in a tree is called by its family."),
    };
}

/// <summary>
/// Where removing the copies kept in a worktree ends, as the measure of that removal gives it (<see cref="IWorktreeService.CopiesHeldAsync"/>),
/// where something no waiting ends keeps it from finishing: what a deletion's dry run foretells its --apply's end by. Either a
/// place the look at a family of the copies could not see past, in the code its end means (<see cref="At"/>), or a plain code
/// (<see cref="Coded"/>) - never a place in a code of its own.
/// </summary>
public sealed record KeptCopiesEnd
{
    private KeptCopiesEnd(int exitCode, UntoldPathException? place)
    {
        ExitCode = exitCode;
        Place = place;
    }

    /// <summary>
    /// The code the removal ends in, by the one ranking of what keeps it (the removal's own, which asks the families in turn, the
    /// first that cannot be looked for ending the asking); the code <see cref="Place"/>'s end means where one ends it.
    /// </summary>
    public int ExitCode { get; }

    /// <summary>The place the look at a family of the copies could not see past, which ends it naming that place; <see langword="null"/> otherwise.</summary>
    public UntoldPathException? Place { get; }

    /// <summary>The end at <paramref name="place"/>, in the code its end means (<see cref="KnownCauses.MeaningAmong"/>), as the --apply's removal ends raising it.</summary>
    /// <param name="place">The place the look could not see past.</param>
    public static KeptCopiesEnd At(UntoldPathException place)
    {
        ArgumentNullException.ThrowIfNull(place);

        return new(KnownCauses.MeaningAmong(place).ExitCode, place);
    }

    /// <summary>An end in <paramref name="exitCode"/>, naming no place.</summary>
    /// <param name="exitCode">The code.</param>
    public static KeptCopiesEnd Coded(int exitCode) => new(exitCode, null);

    /// <summary>
    /// The end <paramref name="met"/> gives: at the place it names, where it names one (<see cref="At"/>, as
    /// <see cref="KnownCauses.MeaningAmong"/> finds it), else in its own code - so a place is never dropped where it was met.
    /// </summary>
    /// <param name="met">What ended it.</param>
    public static KeptCopiesEnd Of(HarnessException met)
    {
        ArgumentNullException.ThrowIfNull(met);

        return KnownCauses.MeaningAmong(met) is { Defect: false, Untold: { } place } ? At(place) : Coded(met.ExitCode);
    }
}

/// <summary>
/// What asking who holds the copies kept in a worktree found, by the measure its removal asks (<see cref="IWorktreeService.CopiesHeldAsync"/>):
/// each line the removal meets, in its families' order; the lines of a family asked past where that removal ends, for who
/// holds its copies alone; and where the removal ends, where something no waiting ends keeps it from finishing. Made by
/// <see cref="Of"/> alone, which refuses a line that stops the removal given no end, so its end and its lines never disagree.
/// </summary>
public sealed record KeptCopiesAsked
{
    private KeptCopiesAsked(IReadOnlyList<KeptCopyLine> lines, IReadOnlyList<KeptCopyLine> past, KeptCopiesEnd? stop)
    {
        Lines = lines;
        Past = past;
        Stop = stop;
    }

    /// <summary>Asked of nothing: no line, nothing past it, nothing that stops the removal.</summary>
    public static KeptCopiesAsked None { get; } = Of([], [], ends: null);

    /// <summary>What the families the removal reaches say, each line in its family's own words.</summary>
    public IReadOnlyList<KeptCopyLine> Lines { get; }

    /// <summary>What a family asked past where the removal ends says: who holds its copies is named all the same, though the removal would never reach them.</summary>
    public IReadOnlyList<KeptCopyLine> Past { get; }

    /// <summary>
    /// Where the removal ends, where a line it meets keeps it from finishing until that is put right (<see cref="StopOf"/>);
    /// <see langword="null"/> where nothing does, or only a copy a run or a sweep holds, which waiting ends.
    /// </summary>
    public KeptCopiesEnd? Stop { get; }

    /// <summary>
    /// What asking found: <paramref name="lines"/> and <paramref name="past"/>, and where the removal ends as the one rule of it
    /// gives it (<see cref="StopOf"/>). The one maker of it.
    /// </summary>
    /// <param name="lines">What the families the removal reaches say.</param>
    /// <param name="past">What a family asked past where the removal ends says.</param>
    /// <param name="ends">
    /// Where the removal ends, by the one ranking of what keeps it; <see langword="null"/> where nothing is left that asking again
    /// would remove - never where a line the removal meets keeps it from finishing (<see cref="KeptCopyLine.Stops"/>), which ends it.
    /// </param>
    /// <exception cref="ArgumentException">A line of <paramref name="lines"/> stops the removal, and <paramref name="ends"/> says it ends nowhere.</exception>
    public static KeptCopiesAsked Of(IReadOnlyList<KeptCopyLine> lines, IReadOnlyList<KeptCopyLine> past, KeptCopiesEnd? ends)
    {
        ArgumentNullException.ThrowIfNull(lines);
        ArgumentNullException.ThrowIfNull(past);

        if (ends is null && lines.FirstOrDefault(line => line.Stops) is { } stopping)
        {
            throw new ArgumentException($"A line the removal meets stops it, so the removal ends somewhere: {stopping.Line}", nameof(ends));
        }

        return new(lines, past, StopOf(lines, ends));
    }

    /// <summary>
    /// The one rule of whether the copies kept in a worktree wait or stop: where their removal ends (<paramref name="ends"/>) wherever
    /// a line it meets keeps it from finishing until that is put right (<see cref="KeptCopyLine.Stops"/>) - a copy that cannot be
    /// removed or told, a family not looked for, a place the look could not see past - whatever ranks first among them;
    /// <see langword="null"/> where only copies a run or a sweep holds keep it, which waiting ends, or nothing does.
    /// </summary>
    /// <param name="lines">What the families the removal reaches say.</param>
    /// <param name="ends">Where the removal ends, by the one ranking of what keeps it.</param>
    public static KeptCopiesEnd? StopOf(IReadOnlyList<KeptCopyLine> lines, KeptCopiesEnd? ends)
    {
        ArgumentNullException.ThrowIfNull(lines);

        return lines.Any(line => line.Stops) ? ends : null;
    }

    /// <summary>Every line, those the removal meets first and then those past where it ends.</summary>
    public IReadOnlyList<KeptCopyLine> All => [.. Lines, .. Past];
}
