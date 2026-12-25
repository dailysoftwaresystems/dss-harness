using DssHarness.Core.Execution;
using DssHarness.Core.Output;
using DssHarness.Core.Results;
using DssHarness.Core.Worktrees;

namespace DssHarness.Core.Orchestration;

/// <summary>What a request needs of its caller before its --apply goes through.</summary>
public enum RequestStanding
{
    /// <summary>Nothing: the request is as it should be.</summary>
    Sound,

    /// <summary>
    /// A consent nobody gave, and nothing else: a new row --new must name, a cell of its rows --accept-lost or --accept-over
    /// must name, or a path both trees changed whose merge is clean that --merge must name.
    /// </summary>
    NeedsConsent,

    /// <summary>Something of it must be put right: a path, a row or an option is refused.</summary>
    Refused,
}

/// <summary>
/// Where the --apply of a request meets what its dry run answers: under its hold, once it has read the lock and taken its trees,
/// or before it takes anything - so a dry run answers it in the order its --apply meets it (<see cref="DryRuns.Answer"/>).
/// </summary>
public enum ApplyMeets
{
    /// <summary>
    /// Under its hold: what the hold meets comes before it - a lock file that cannot be read, in the lock's own code, and a run
    /// holding a tree it takes, refused - whatever it is, what the command weighs that could not be read among it.
    /// </summary>
    UnderItsHold,

    /// <summary>
    /// Before it takes anything: it keeps its own code over a lock file that cannot be read and a run holding a tree, which its
    /// lines name all the same - what each verb refuses before its hold, as a usage error is.
    /// </summary>
    BeforeItsHold,
}

/// <summary>What a dry run answers: the outcome the one rule gives it, and how its request stands as that outcome says it.</summary>
/// <param name="Outcome">Its code, its summary and its lines.</param>
/// <param name="Standing">
/// What is wanted of the caller: the request as its verb weighed it, save where what stops a deletion's removal decides the
/// code - what is kept in its worktree that the removal cannot take as it stands, or anything else known to stop it
/// (<see cref="RemovalStop.Standing"/>) - as what stops it ends, by the one rule (<see cref="DryRuns.StandingOf"/>): refused,
/// where a copy that cannot be told must be put right; null where what the command weighs, or what stops that removal, could
/// not be read.
/// </param>
public sealed record DryAnswer(CommandOutcome Outcome, RequestStanding? Standing);

/// <summary>
/// What would stop the removal a deletion asks for, known before it is asked for: a check of it that refuses or fails, or what
/// of the worktree cannot be told - a copy a host keeps, git's record of it.
/// </summary>
/// <param name="End">What its --apply ends with there, by the one owner of how a removal ends a deletion (<see cref="AgentService.StoppedBy"/>).</param>
/// <param name="Standing">How the request stands over it (<see cref="DryRuns.StandingOf"/>).</param>
public sealed record RemovalStop(KnownCauses.PartWayOf End, RequestStanding? Standing)
{
    /// <summary>Whether it ends by itself, the request sound as it is (<see cref="OutcomeCauses.IsWaited"/>): another program holds files of the worktree open, or a run or a sweep holds a copy kept in it.</summary>
    public bool Waited => Standing == RequestStanding.Sound;

    /// <summary>
    /// What a run or a sweep holding a copy kept in the worktree stops a removal in: a wait, as the --apply's removal answers it
    /// (<see cref="CopyLeft.Held"/>), for a dry run to weigh beside a failure (<see cref="Beside"/>) as that --apply does.
    /// </summary>
    /// <param name="begins">Whether the deletion writes anything of its own before its removal (<see cref="AgentService.RemovalEnd"/>).</param>
    internal static RemovalStop Held(bool begins)
        => new(
            new KnownCauses.PartWayOf(AgentService.RemovalEnd(CopyLeft.Held.ExitCode, begins), begins ? TreeHolders.RemovalHeld : TreeHolders.RemovalFirstHeld)
            {
                Cause = begins ? OutcomeCause.None : OutcomeCause.LockHeld,
            },
            RequestStanding.Sound);

    /// <summary>
    /// What <paramref name="failure"/> - what kept who holds a copy from being told, met at the removal alone - stops a removal in,
    /// before anything else in its way is weighed (<see cref="Beside"/>).
    /// </summary>
    /// <param name="failure">What the reading of who holds met.</param>
    /// <param name="said">How it is said.</param>
    /// <param name="begins">Whether the deletion writes anything of its own before its removal (<see cref="AgentService.RemovalEnd"/>).</param>
    internal static RemovalStop Over(Exception failure, string said, bool begins)
        => new(
            KnownCauses.PartWay(failure, AgentService.RemovalEnd(KnownCauses.CodeOfWhatStopped(failure), begins)),
            DryRuns.StandingOf(KnownCauses.PartWay(failure).Outcome(said, [])));

    /// <summary>
    /// What stops a removal in whose way both <paramref name="stop"/> and <paramref name="failure"/> stand: the one rule of which
    /// of two decides a deletion's request, for its dry run (<see cref="DryRuns.Answer"/>) and its --apply
    /// (<c>AgentService.HeldNowAsync</c>) alike. <paramref name="failure"/> alone where nothing else is there. A stop no waiting
    /// changes stands as it is, met before the failure. And one that ends by itself is no wait beside a failure no waiting
    /// changes: it ends the removal still, in the code it ends it in, but with no cause a caller waits on, the request standing
    /// as that code has it (<see cref="DryRuns.StandingOf"/>) - and, of a deletion that had written of its own by then, whose code
    /// says only that it is unfinished, as the failure has it.
    /// </summary>
    /// <param name="stop">What stops the removal otherwise; null where nothing known does.</param>
    /// <param name="failure">What no waiting changes, as it alone would stop it: what kept who holds from being told (<see cref="Over"/>), or what of the tree cannot be told.</param>
    internal static RemovalStop Beside(RemovalStop? stop, RemovalStop failure)
    {
        ArgumentNullException.ThrowIfNull(failure);

        if (stop is not { Waited: true })
        {
            return stop ?? failure;
        }

        var ends = stop.End with { Cause = OutcomeCause.None };

        return new(ends, ends.ExitCode == HarnessExit.Incomplete ? failure.Standing : DryRuns.StandingOf(ends.Outcome(ends.Why, [])));
    }
}

/// <summary>
/// The one rule of what a dry run of fold-agent, delete-agent, refresh-agent or rebase-agent exits with: what its --apply,
/// given the same arguments, would exit with at that moment - 0 only where that --apply would go through. A dry run still
/// weighs the whole request and prints every line it prints; only its exit code, and with it where its summary is
/// printed, follows the rule.
/// </summary>
/// <remarks>
/// What an --apply learns only by doing its work - a file changed after it was weighed, a write that fails - is not in a
/// dry run, so 0 says that nothing known now stops the --apply, never that it will finish.
/// <para>
/// A holder is a fact about one moment: a run can end before the next command starts, and one can arrive after a dry run
/// that saw none, so 0 never promises that the --apply will find the tree free either.
/// </para>
/// </remarks>
public static class DryRuns
{
    /// <summary>
    /// What a dry run answers: <paramref name="planned"/> as its --apply would meet the request now, read downwards, the
    /// first row that applies deciding. A lock file that cannot be read ends it in the code the lock's own failure carries
    /// (<see cref="TreeHeld.Unread"/>) - a lock that does not read refused, a disk that would not give it a file failure -
    /// since the --apply could not take its trees either, a sound request, and one whose weighing could not be read, standing
    /// as that failure has it (<see cref="StandingOver(RequestStanding?, HarnessException)"/>), and a run holding a tree the --apply
    /// takes refuses it, whatever else the request needs - what its --apply meets under its hold (<paramref name="meets"/>), what
    /// the command weighs that could not be read among it, comes after that run - its request sound, a wait, only where that run is
    /// the one thing in the way (<see cref="OnlyTheRun"/>), and otherwise standing as what else is in the way has it, by the one
    /// rule of a request over what it met (<see cref="StandingOver(RequestStanding?, CommandOutcome)"/>): refused where what it
    /// weighs could not be read, or its removal would also stop for what no waiting changes, its own where it needs a consent or is
    /// refused - while its --apply, which weighs nothing at a hold it cannot take, answers sound, the wait, save one refused for
    /// itself before that hold - save, for both, where
    /// its --apply answers the request before it takes anything: a usage error always, and every refusal it meets before
    /// its hold (<see cref="ApplyMeets.BeforeItsHold"/>), which keep their own code; either way the holder, or the lock file
    /// that cannot be read, is named on the dry run's lines as ever. Anything else the reading of who holds met though the lock
    /// file reads (<see cref="TreeHeld.Failed"/>) - a tree an entry of it names whose way cannot be walked, above all - is
    /// answered by the same rule where its --apply meets it at its hold: a line where that --apply answers the request before it
    /// takes anything, and otherwise the failure's own code and words, as that --apply's take raises it, its request as that has
    /// it; one met in a lock that --apply takes only at its removal (<see cref="HeldFailure.AtHold"/> false) is a line that says so
    /// and stops that removal as anything else known now would (<paramref name="stop"/>), in what that removal ends in, a stop
    /// that ends by itself being no wait beside it (<see cref="RemovalStop.Beside"/>). Where
    /// several locks met one, the one met at the hold decides, said in the summary, each other on a line of its own - each on a
    /// line where the --apply answers the request before it takes anything - else the first met at the removal, each on a line
    /// of its own (<see cref="TreeHeld.FirstFailed"/>), in the order read. Below them, where what the command
    /// weighs could not be read, or the request is refused, that is the answer as it is; where it needs a consent nobody
    /// gave, the same words and the same lines refused, since the --apply refuses it, writing nothing, until each is
    /// named. Only a sound request goes
    /// further: what is kept in a deletion's worktree that its removal cannot take as it stands - where that removal ends as its
    /// measure gives it (<see cref="TreeHeld.CopiesStop"/>) - leaves it unfinished until that is put right,
    /// which no waiting does, its request standing as what the removal ends in over them has it (<see cref="StandingOf"/>): refused over a copy that cannot be told, nothing the request could correct where the disk
    /// would not give them; what else would stop that removal (<paramref name="stop"/>) leaves it
    /// unfinished alike, the request standing as that stop has it - sound where the stop ends by itself, as another program's
    /// hold on the worktree's files does, which is then what is said; and a run or a sweep holding only a copy a deletion removes - a
    /// holder, never a line that only says what is kept in the worktree - leaves it unfinished, saying that. Each ends in the
    /// code the --apply's removal ends that deletion in, by its one owner (<see cref="AgentService.RemovalEnd"/>): incomplete
    /// where the deletion writes before its removal (<paramref name="begins"/>), the removal's own where it does not - save a
    /// place the look at the copies could not see past, which ends it refused (13), naming the place, whatever the deletion had
    /// written, as it ends the --apply (<see cref="KnownCauses.PartWay(Exception, int)"/>). Otherwise
    /// <paramref name="planned"/> itself, as the verb weighed it. A refusal over a run holding a tree carries
    /// <see cref="OutcomeCause.LockHeld"/> only where that run is the one thing in the way - the request otherwise sound, and
    /// nothing that waiting does not change known now to stop its removal - since only there does waiting for it answer the
    /// request; and so does the refusal, over a copy held, of a deletion that writes nothing before its removal, as the refusal
    /// of one over files another program holds carries <see cref="OutcomeCause.FilesHeld"/>.
    /// </summary>
    /// <param name="planned">What the verb composed: its summary and its lines, or the failure or refusal it met.</param>
    /// <param name="standing">How the request stands; null where what it weighs could not be read.</param>
    /// <param name="holders">Who holds what the --apply takes, where the verb asked; null where it asked nobody.</param>
    /// <param name="begins">
    /// Whether the --apply of a deletion writes anything of its own before its removal - a fold, a closing, a transcript kept -
    /// as every deletion does but that of an agent that only reads, or of a live one whose worktree is gone with no transcript
    /// to keep, whose removal is its first write. Given by every caller, never assumed: what a deletion meets at its removal
    /// ends in what that removal ends it in, which this alone decides.
    /// </param>
    /// <param name="stop">What would stop a deletion's removal beside what is kept in its worktree, said on the lines of <paramref name="planned"/>; null where nothing known now would.</param>
    /// <param name="meets">Where its --apply meets <paramref name="planned"/>: under its hold, or before it takes anything.</param>
    public static DryAnswer Answer(
        CommandOutcome planned,
        RequestStanding? standing,
        TreeHeld? holders,
        bool begins,
        RemovalStop? stop = null,
        ApplyMeets meets = ApplyMeets.UnderItsHold)
    {
        ArgumentNullException.ThrowIfNull(planned);

        // What its --apply answers before it takes anything - a usage error, and every refusal it meets before its hold, which
        // never reads the lock - stands above a lock file that cannot be read and a holder, and keeps its own code, its lines
        // naming the holder, or why none could be named, as any dry run's do. Whatever its --apply meets under its hold, what
        // the command weighs that could not be read among it, comes after what that hold meets, and is answered as it is.
        var keepsItsCode = planned.ExitCode == HarnessExit.UsageError || meets == ApplyMeets.BeforeItsHold;

        // What the reading of who holds met is decided by the one met at the hold, said in the summary and each other on a line
        // of its own, else by the first met at the removal, each on a line of its own (TreeHeld.FirstFailed): each line names
        // where (HeldFailure.Said), in the order read.
        IReadOnlyList<string> failedLines = [.. (holders?.Failed ?? []).Select(each => each.Said).Distinct(StringComparer.Ordinal)];

        // What it met in a lock its --apply takes only at its removal - a copy's own, or the record of the places of hosts'
        // copies - where nothing was met at the hold, stops that removal as anything else known now would: in the code the
        // removal ends the deletion in, by its one owner (AgentService.RemovalEnd), and beside another stop by the one rule
        // of which decides (RemovalStop.Beside), so what ends by itself is no wait beside it.
        if (holders?.FirstFailed is { AtHold: false } atRemoval)
        {
            planned = planned with { Details = [.. planned.Details ?? [], .. failedLines] };
            stop = RemovalStop.Beside(stop ?? (holders.HoldsOnlyKeptCopies ? RemovalStop.Held(begins) : null), RemovalStop.Over(atRemoval.Failure, atRemoval.Said, begins));
        }

        if (holders?.Unread is { } unread)
        {
            var said = $"whether a run holds what --apply needs cannot be told: {unread.Message.TrimEnd('.')}; --apply is refused until the lock file can be read";

            if (keepsItsCode)
            {
                return new(planned with { Details = [.. planned.Details ?? [], said] }, standing);
            }

            // In the code the lock's own failure carries (TreeHeld.Unread), as orient and the --apply end in it; a sound request,
            // and one whose weighing could not be read, standing as that failure has it (StandingOver), as the --apply's does.
            return new(CommandOutcome.Failed(unread.ExitCode, ReportText.Apart(planned.Message, said), planned.Details), StandingOver(standing, unread));
        }

        if (holders?.FirstFailed is { AtHold: true } failed)
        {
            var told = failed.Said;

            if (keepsItsCode)
            {
                return new(planned with { Details = [.. planned.Details ?? [], .. failedLines] }, standing);
            }

            // In the code and words the failure carries, a place it could not see past carried on, as the --apply's take raises
            // it (KnownCauses.PartWay); the request standing as that has it, as over a lock file that does not read. Each other
            // failure met is a line of its own.
            var ends = KnownCauses.PartWay(failed.Failure).Outcome(
                ReportText.Apart(planned.Message, told),
                [.. planned.Details ?? [], .. failedLines.Where(line => !string.Equals(line, told, StringComparison.Ordinal))]);

            return new(ends, StandingOver(standing, ends));
        }

        if (holders?.HoldsATree == true)
        {
            if (keepsItsCode)
            {
                return new(planned, standing);
            }

            // A run in the way is waited out, not put right: the caller that can try again knows to - but only where it is
            // the one thing in the way (OnlyTheRun).
            var onlyTheRun = OnlyTheRun(standing, stop, holders);
            var held = CommandOutcome.Refused(
                    standing != RequestStanding.Sound ? TreeHolders.AndHeld(planned.Message)
                        : onlyTheRun ? $"{planned.Message}, {TreeHolders.Blocked}"
                        : $"{planned.Message}{HeldAndStops}",
                    planned.Details)
                with
                {
                    Cause = onlyTheRun ? OutcomeCause.LockHeld : OutcomeCause.None,
                };

            // The request as that refusal has it, by the one rule of a request over what it met: sound, a wait, only where the
            // run is the one thing in the way; refused where something no waiting changes is in the way beside it - a weighing that
            // could not be read, a removal that would stop - and its own where it needs a consent or is refused.
            return new(held, StandingOver(standing, held));
        }

        return standing switch
        {
            RequestStanding.NeedsConsent => new(CommandOutcome.Refused(planned.Message, planned.Details), standing),
            RequestStanding.Refused or null => new(planned, standing),
            RequestStanding.Sound when holders?.CopiesStop is { } copies => Untakeable(copies),
            RequestStanding.Sound when stop is not null => new(
                stop.End.Outcome(
                    planned.Message + (stop.Waited ? (begins ? RemovalWaits : RemovalWaitsFirst) : (begins ? RemovalStops : RemovalStopsFirst)),
                    planned.Details),
                stop.Standing),
            RequestStanding.Sound when holders?.HoldsOnlyCopies == true => new(
                CommandOutcome.Failed(
                    AgentService.RemovalEnd(CopyLeft.Held.ExitCode, begins),
                    $"{planned.Message}, {(begins ? TreeHolders.RemovalHeld : TreeHolders.RemovalFirstHeld)}",
                    planned.Details)
                with
                {
                    // Nothing written before it, the removal's refusal is the deletion's, and waiting for the run answers it.
                    Cause = begins ? OutcomeCause.None : OutcomeCause.LockHeld,
                },
                standing),
            _ => new(planned, standing),
        };

        // How the request stands is told of what the removal ends in over the copies, before how far the deletion had gone by
        // then makes that its own code: as what else stops a removal is told, dry run and --apply alike. A place the look at them
        // could not see past ends it in that place's own code whatever was written, the place carried on, as the --apply's does.
        DryAnswer Untakeable(KeptCopiesEnd copies)
        {
            var met = CommandOutcome.Failed(copies.ExitCode, $"{planned.Message}{(begins ? Unremovable : UnremovableFirst)}", planned.Details);

            return new(
                copies.Place is not { } place
                    ? met with { ExitCode = AgentService.RemovalEnd(copies.ExitCode, begins) }
                    : KnownCauses.PartWay(place, HarnessExit.Incomplete).Outcome(met.Message, planned.Details ?? []),
                StandingOf(met));
        }
    }

    /// <summary>
    /// Whether a run holding a tree an --apply takes is the one thing in the way of the request, so waiting for that run answers
    /// it: the request sound as it was weighed, and nothing that waiting does not change known now to stop its removal - neither
    /// what else would stop it (<paramref name="stop"/>) nor copies kept in its worktree that it cannot take as they stand. A
    /// request that also needs a consent, is refused for itself, could not be weighed, or whose removal would stop for what no
    /// waiting changes meets that again once the run has ended. A dry run's rule (<see cref="Answer"/>), which weighs all of
    /// that: an --apply refused at its hold has weighed nothing but whether its request was refused for itself before the hold,
    /// which alone tells it whether the run is the one thing in the way (<c>AgentService.HoldersMet.RefusedForItself</c>).
    /// </summary>
    /// <param name="standing">How the request stands; null where what it weighs could not be read.</param>
    /// <param name="stop">What else would stop a deletion's removal; null where nothing known now would, or nothing was asked.</param>
    /// <param name="holders">Who holds what the --apply takes.</param>
    public static bool OnlyTheRun(RequestStanding? standing, RemovalStop? stop, TreeHeld holders)
    {
        ArgumentNullException.ThrowIfNull(holders);

        return standing == RequestStanding.Sound && stop is not { Waited: false } && holders.CopiesStop is null;
    }

    /// <summary>
    /// What a sound dry run of a deletion ends with where what is kept in the worktree cannot be removed as it stands - a
    /// copy that could not be told or removed, or copies that could not be looked for, said on the lines above: its
    /// --apply would do what it does before the removal and could not finish it, as every --apply would until that is
    /// put right.
    /// </summary>
    public const string Unremovable = "; --apply would go as far as its removal now and could not finish it, because the copies kept in its worktree cannot "
        + "be removed as they stand, said above: put that right, then run it - or run it now and run delete-agent again once that is done";

    /// <summary>
    /// What a sound dry run of a deletion whose first write is the removal ends with where what is kept in the tree cannot be
    /// removed as it stands, as <see cref="Unremovable"/> says it of every other deletion: its --apply would end as the
    /// removal does, nothing of it written, the agent left as it is.
    /// </summary>
    public const string UnremovableFirst = "; --apply could not finish its removal now and would leave the agent live, because the copies kept in its tree cannot "
        + "be removed as they stand, said above: put that right, then run it";

    /// <summary>
    /// What a sound dry run of a deletion ends with where its removal would stop now for anything else (<see cref="RemovalStop"/>),
    /// said on the lines above: how far its --apply would go.
    /// </summary>
    public const string RemovalStops = "; --apply would go as far as its removal now and could not finish it, for what is said above: put that right, then run it";

    /// <summary>
    /// What a sound dry run of a deletion whose first write is the removal ends with there, as <see cref="RemovalStops"/> says it
    /// of every other deletion.
    /// </summary>
    public const string RemovalStopsFirst = "; --apply would stop at its removal now and leave the agent live, for what is said above: put that right, then run it";

    /// <summary>
    /// What a sound dry run of a deletion ends with where a run holds a tree its --apply takes and something no waiting changes,
    /// said on the lines above, would stop its removal once that run has ended: both, so nobody waits the run out for nothing.
    /// </summary>
    public const string HeldAndStops = "; --apply is refused now because a run holds what it needs, named on the line(s) 'held now:' above, and once that run has "
        + "ended its removal could not finish, for what else is said above: put that right, then run it once that run has ended or is stopped";

    /// <summary>
    /// What a sound dry run of a deletion ends with where the one thing that would stop its removal now ends by itself
    /// (<see cref="RemovalStop.Waited"/>), said on the lines above: that the request is not what stops it, and how far its
    /// --apply would go.
    /// </summary>
    public const string RemovalWaits = ", and nothing in this request needs correcting; --apply would go as far as its removal now and could not finish it, "
        + "because another program holds files of its worktree open, said above: run it once they are closed, or run it now and run delete-agent again afterwards";

    /// <summary>
    /// What a sound dry run of a deletion whose first write is the removal ends with there, as <see cref="RemovalWaits"/> says it
    /// of every other deletion.
    /// </summary>
    public const string RemovalWaitsFirst = ", and nothing in this request needs correcting; --apply could not finish its removal now and would leave the agent "
        + "live, because another program holds files of its tree open, said above: run it once they are closed";

    /// <summary>
    /// How a request stands where who holds what its --apply takes cannot be told because the run lock, or the record of the
    /// copies hosts keep, could not be read (<paramref name="unread"/>): a sound one as that failure's own code has it
    /// (<see cref="StandingOf"/>) - refused for a lock or a record that does not read (13), none where the disk would not give it
    /// (16) - since that, and not the request, is what must be put right; and so does one whose weighing could not be read
    /// (null), which its --apply weighs under the hold that failure comes before; one that needs a consent or is refused keeps
    /// its own. The one rule of it, for a dry run (<see cref="Answer"/>, a deletion's over the record too) and for an --apply
    /// alike: one whose hold met a lock file that does not read, weighed as its request stood before that hold - sound where
    /// nothing was weighed before it, since nothing under that hold was weighed, refused where the verb refused it for itself
    /// before it, as a closed agent's directory that is no git worktree any more is - and a deletion's whose removal stopped,
    /// whatever stopped it, while either could not be read (<see cref="StandingOver(RequestStanding?, CommandOutcome)"/>).
    /// </summary>
    /// <param name="standing">How the request stands otherwise; null where what it weighs could not be read.</param>
    /// <param name="unread">Why the lock or the record could not be read.</param>
    public static RequestStanding? StandingOver(RequestStanding? standing, HarnessException unread)
    {
        ArgumentNullException.ThrowIfNull(unread);

        return StandingOver(standing, CommandOutcome.Failed(unread.ExitCode, unread.Message));
    }

    /// <summary>
    /// How a request stands over what its --apply met (<paramref name="met"/>), as it stood before that: one that needs a consent
    /// or is refused keeps its own, dry run and --apply alike - a closed agent's directory that is no git worktree any more is
    /// refused for itself before its hold, whatever the hold or what follows it then meets; any other, sound or unweighed,
    /// as <paramref name="met"/> has it (<see cref="StandingOf"/>). The one rule of an --apply's request.
    /// </summary>
    /// <param name="standing">How the request stood before its --apply met <paramref name="met"/>; null where what it weighs could not be read.</param>
    /// <param name="met">What the --apply met, or the lock's or the record's failure as an outcome.</param>
    public static RequestStanding? StandingOver(RequestStanding? standing, CommandOutcome met)
    {
        ArgumentNullException.ThrowIfNull(met);

        return standing is RequestStanding.Sound or null ? StandingOf(met) : standing;
    }

    /// <summary>
    /// How a request stands over what stopped the removal of its deletion's --apply (<paramref name="stop"/>), as it stood before
    /// that, by the same rule (<see cref="StandingOver(RequestStanding?, CommandOutcome)"/>): as that stop has it.
    /// </summary>
    /// <param name="standing">How the request stood before its --apply's removal.</param>
    /// <param name="stop">What stopped the removal, weighed beside what kept who holds from being told (<see cref="RemovalStop.Beside"/>).</param>
    public static RequestStanding? StandingOver(RequestStanding? standing, RemovalStop stop)
    {
        ArgumentNullException.ThrowIfNull(stop);

        return standing is RequestStanding.Sound or null ? stop.Standing : standing;
    }

    /// <summary>
    /// How a request stands that met <paramref name="met"/> rather than a plan - a dry run's measure, or an --apply answered:
    /// sound where it went through, or where all that refused it ends by itself (<see cref="OutcomeCauses.IsWaited"/>) and is
    /// waited for; refused where something of it must be put right - any other
    /// refusal, or an argument no command takes; null where what it weighs could not be read or it stopped part way. The one
    /// rule of it, for a dry run and an --apply alike.
    /// </summary>
    /// <param name="met">What the measure, or the --apply, met.</param>
    public static RequestStanding? StandingOf(CommandOutcome met)
    {
        ArgumentNullException.ThrowIfNull(met);

        return met.Succeeded || met.Cause.IsWaited() ? RequestStanding.Sound
            : met.ExitCode is HarnessExit.Refused or HarnessExit.UsageError ? RequestStanding.Refused
            : null;
    }
}
