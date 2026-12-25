using System.Globalization;
using System.Text.Json.Serialization;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Output;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>A safe pause another process asked of the running engine: whether it stops the machine steps too.</summary>
/// <param name="All">Whether the machine steps in progress are stopped too.</param>
/// <param name="RequestedAt">When the request was made.</param>
public sealed record FlowStopPause(bool All, [property: JsonConverter(typeof(FlowTimeConverter))] DateTimeOffset RequestedAt);

/// <summary>A stop another process asked of the running engine: the hard stop.</summary>
/// <param name="RequestedAt">When the request was made.</param>
public sealed record FlowStopStop([property: JsonConverter(typeof(FlowTimeConverter))] DateTimeOffset RequestedAt);

/// <summary>
/// One asker's request in <c>stop.json</c> (<see cref="FlowStopFile.Parts"/>): its identity, and what that asker asked - a
/// safe pause, and whether it stops the machine steps too, or a stop - as it was asked, kept through every join, so what is
/// left once one asker's part is taken out is exactly what the others asked (<see cref="FlowStopFile.Without"/>).
/// </summary>
/// <param name="Id">The request's identity (<see cref="FlowStopFile.NewId"/>).</param>
/// <param name="Pause">The safe pause asked, where one was.</param>
/// <param name="Stop">The stop asked, where one was.</param>
public sealed record FlowStopPart(string Id, FlowStopPause? Pause = null, FlowStopStop? Stop = null);

/// <summary>
/// <c>stop.json</c>: what another process asked of the running engine - a safe pause (and whether it stops the
/// machine steps too), or a stop. Written by <c>pause-orchestrator</c> and <c>stop-orchestrator</c> under the run's own
/// section, a request over one asked before joining it by the one rule of two requests (<see cref="With"/>), read by the
/// engine at its poll, and taken - read and removed - as the poll hands it to the engine, which applies it. One request at
/// a time: exactly one of a pause and a stop. Each request a command asks has an identity of its own, given as it is asked
/// and kept through every join (<see cref="Parts"/>): whether two records hold the same request - one a command asked, its
/// copy, one the run's state holds handed on, acted on, closed or taken back by <c>stop-orchestrator --now</c> - is told by
/// identity alone (<see cref="Within"/>), never
/// by its kind, its time or who holds it. A request an engine left before taking it is taken back by the command that
/// asked it, where the file holds it alone - or, over a run that holds no state, its own part of what the file holds - and
/// it can be (<c>FlowService.EngineLeft</c>); one left asked is taken by the run's next
/// claim (<see cref="FlowRunOwner.Claim"/>) - or is refused while it cannot be taken (<see cref="FlowStopAsked.NotTaken"/>).
/// </summary>
/// <param name="Schema">The file's schema, 1.</param>
/// <param name="Pause">The safe pause asked for, where one is: the join of what its parts ask (<see cref="Parts"/>).</param>
/// <param name="Stop">The stop asked for, where one is: the join of what its parts ask (<see cref="Parts"/>).</param>
/// <param name="Parts">
/// Each asker's request it holds, each once: its identity and what that asker asked, kept through every join, so what is
/// left once one asker's part is taken out is exactly what the others asked (<see cref="Without"/>) - one where one command
/// asked it, more where it joins more than one asker's (<see cref="Joined"/>) - in the order its joins put them, the record
/// joined to first (<see cref="With"/>), which tells nothing of when each was asked: one asked again over a state that is
/// gone (<see cref="FlowRunOwner.Release"/>) joins what was asked since after it, so no record keeps an order of the asks,
/// and none is read from it - identity alone is
/// (<see cref="Within"/>). Left out by a file an earlier release wrote, whose request reads as one part of its own kind, its
/// identity made from what it holds (<see cref="Identities"/>).
/// </param>
public sealed record FlowStopFile(int Schema, FlowStopPause? Pause = null, FlowStopStop? Stop = null, IReadOnlyList<FlowStopPart>? Parts = null)
{
    /// <summary>The request as a line names it: <c>the stop</c> or <c>the pause</c>.</summary>
    [JsonIgnore]
    public string What => Stop is not null ? "the stop" : "the pause";

    /// <summary>
    /// The identity of each request it holds (<see cref="Parts"/>) - for a file an earlier release wrote, which names none,
    /// the one request it holds, its identity made from what it holds: its kind, whether a pause stops the machine steps too, and when it was asked, written so no identity a command
    /// gives (<see cref="NewId"/>) is ever the same.
    /// </summary>
    [JsonIgnore]
    public IReadOnlyList<string> Identities
        => Parts is { } parts ? [.. parts.Select(part => part.Id)]
            : [Stop is { } stop ? $"stop {FlowTimeConverter.Written(stop.RequestedAt)}" : $"pause{(Pause!.All ? " all" : string.Empty)} {FlowTimeConverter.Written(Pause.RequestedAt)}"];

    /// <summary>
    /// Each asker's request it holds, as that asker asked it (<see cref="Parts"/>) - for a file an earlier release wrote, the
    /// one request it holds (<see cref="Identities"/>), of the file's own kind: the one reading of the parts, which every
    /// reader and writer of a join reads.
    /// </summary>
    [JsonIgnore]
    public IReadOnlyList<FlowStopPart> Asks => Parts ?? [new FlowStopPart(Identities[0], Pause, Stop)];

    /// <summary>
    /// Whether it holds more than one asker's request - two of a kind, or a stop asked over a pause, which ends with it
    /// (<see cref="With"/>): no asker takes the whole of it back as its own, for it is not one asker's alone
    /// (<see cref="HeldBy"/>); it is taken out whole only where it asks nothing of any engine any more - and over a run that
    /// holds no state, which no session takes up, each asker takes its own part out, the others' left as they asked them
    /// (<see cref="Without"/>, <see cref="OrchestrationStore.TakeBackStopFile"/>).
    /// </summary>
    [JsonIgnore]
    public bool Joined => Identities.Count > 1;

    /// <summary>A new request's identity: random, so two commands asking at once can never give one identity twice.</summary>
    public static string NewId() => Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture);

    /// <summary>A request one command asks, with an identity of its own (<see cref="NewId"/>): one part, its own.</summary>
    /// <param name="pause">The pause asked; null for a stop.</param>
    /// <param name="stop">The stop asked; null for a pause.</param>
    public static FlowStopFile Asked(FlowStopPause? pause, FlowStopStop? stop) => Join([new FlowStopPart(NewId(), pause, stop)]);

    /// <summary>What is wrong with this file; null when nothing is.</summary>
    public string? Problem()
        => new SchemaAlone(Schema).Problem(1)
            ?? (Pause is not null && Stop is not null ? "it asks for a pause and a stop at once"
            : Pause is null && Stop is null ? "it asks for nothing"
            : Parts is not { } parts ? null
            : parts.Count == 0 ? "it names no request it holds"
            : parts.Any(part => string.IsNullOrWhiteSpace(part.Id)) ? "it names a request it holds by no identity"
            : Identities.Distinct(StringComparer.Ordinal).Count() != parts.Count ? "it names one request it holds twice"
            : parts.FirstOrDefault(part => (part.Pause is null) == (part.Stop is null)) is { } odd ? $"its request '{odd.Id}' asks for {(odd.Pause is null ? "nothing" : "a pause and a stop at once")}"
            : Join(parts) is var joined && (joined.Pause != Pause || joined.Stop != Stop) ? "what it asks is not the join of the requests it holds"
            : null);

    /// <summary>
    /// The one request <paramref name="parts"/>, each one asker's, leave asked together, in their order - the one rule of
    /// requests asked at once, as the engine itself takes two asks (<see cref="FlowCoordinator.RequestPause"/>,
    /// <see cref="FlowCoordinator.RequestStop"/>): the stronger kept, a stop over a pause, which ends with it - the first stop
    /// asked where more than one was - and pauses one, the first's, stopping the machine steps where any said so; holding
    /// every part. Read once over the parts, so a join of many is made in one pass.
    /// </summary>
    /// <param name="parts">The parts, at least one, each asking one pause or one stop.</param>
    private static FlowStopFile Join(IReadOnlyList<FlowStopPart> parts)
        => parts.FirstOrDefault(part => part.Stop is not null) is { } stop
            ? new FlowStopFile(1, Stop: stop.Stop, Parts: parts)
            : new FlowStopFile(1, parts[0].Pause! with { All = parts.Any(part => part.Pause!.All) }, Parts: parts);

    /// <summary>
    /// The one request this one, asked first, and <paramref name="later"/> leave asked together (<see cref="Join"/>): the
    /// stronger kept, a stop over a pause, which ends with it - a pause asked under a stop leaving the stop as it stands -
    /// and two of a kind one, the first's, stopping the machine steps where either said so; holding every part either held,
    /// each once, as its asker asked it, this one's first (<see cref="Parts"/>). Never the later written over the first, so
    /// no request a person asked is dropped by another's.
    /// </summary>
    /// <param name="later">The request asked after this one.</param>
    public FlowStopFile With(FlowStopFile later)
    {
        ArgumentNullException.ThrowIfNull(later);

        var held = Identities.ToHashSet(StringComparer.Ordinal);
        return Join([.. Asks, .. later.Asks.Where(part => held.Add(part.Id))]);
    }

    /// <summary>
    /// What this request leaves asked once the parts <paramref name="mine"/> holds are taken out of it, by identity
    /// (<see cref="Within"/>): the others' parts, each as its asker asked it (<see cref="Asks"/>), joined in their order by the
    /// one rule of requests asked at once (<see cref="Join"/>) - a stop where any of them is one, else a pause that stops the
    /// machine steps where any of them said so - so no asker's leaving changes what another asked; null where nothing is left.
    /// </summary>
    /// <param name="mine">The request taken out.</param>
    public FlowStopFile? Without(FlowStopFile mine)
    {
        ArgumentNullException.ThrowIfNull(mine);

        var taken = mine.Identities.ToHashSet(StringComparer.Ordinal);
        IReadOnlyList<FlowStopPart> left = [.. Asks.Where(part => !taken.Contains(part.Id))];
        return left.Count == 0 ? null : Join(left);
    }

    /// <summary>
    /// <paramref name="held"/> with <paramref name="more"/> joined to it (<see cref="With"/>) - nothing joined where every
    /// request <paramref name="more"/> holds is held already, by identity (<see cref="Within"/>), so no record holds one twice:
    /// the one rule of a record that gathers requests - the ones a done end closed, the ones <c>stop-orchestrator --now</c>
    /// took back, the copy of ones acted on.
    /// </summary>
    /// <param name="held">What the record holds; null where nothing.</param>
    /// <param name="more">What joins it; null where nothing does.</param>
    public static FlowStopFile? Joining(FlowStopFile? held, FlowStopFile? more)
        => more is null || more.Within(held) ? held : held?.With(more) ?? more;

    /// <summary>
    /// Whether every request this one holds is one <paramref name="other"/> holds, by identity (<see cref="Identities"/>):
    /// the one test of whether a record holds a request - a command's own in what <c>stop.json</c> holds, what the file holds
    /// in what the run's state holds handed on, acted on, closed or taken back by <c>stop-orchestrator --now</c> - never told
    /// by a kind, a time or an owner.
    /// </summary>
    /// <param name="other">The record looked in; null where there is none, which holds nothing.</param>
    public bool Within(FlowStopFile? other)
    {
        if (other is null)
        {
            return false;
        }

        var held = other.Identities.ToHashSet(StringComparer.Ordinal);
        return Identities.All(held.Contains);
    }

    /// <summary>
    /// Whether this record and <paramref name="other"/> hold one request between them, by identity (<see cref="Identities"/>):
    /// the one test of two records of the run's state that may never share one - a request handed on is never acted on,
    /// taken back or closed as well (<see cref="FlowRequestsHeld.Problem"/>).
    /// </summary>
    /// <param name="other">The other record; null where there is none, which holds nothing.</param>
    public bool Shares(FlowStopFile? other)
    {
        if (other is null)
        {
            return false;
        }

        var held = other.Identities.ToHashSet(StringComparer.Ordinal);
        return Identities.Any(held.Contains);
    }

    /// <summary>
    /// Whether <paramref name="found"/> - what <c>stop.json</c> holds - is this request, asked by a command, and nothing else:
    /// the same requests by identity, joined by no other's (<see cref="Joined"/>) - the one request the command takes back
    /// as its own, for no other asker's is in it.
    /// </summary>
    /// <param name="found">What <c>stop.json</c> holds.</param>
    public bool HeldBy(FlowStopFile found)
    {
        ArgumentNullException.ThrowIfNull(found);
        return Within(found) && found.Within(this);
    }

    /// <summary>
    /// Whether this request, found in <c>stop.json</c> as the join of more than one asker's (<see cref="Joined"/>), holds
    /// <paramref name="asked"/> within it, by identity (<see cref="Within"/>): kept there, joined with another asker's, whose
    /// part is never the command's to take back - so the file stays as it stands for the run's next session, and only over a
    /// run that holds no state, which no session takes up, does the command's wait take its own part out of it
    /// (<see cref="Without"/>, <see cref="OrchestrationStore.TakeBackStopFile"/>). Where it does not, the request asked is in
    /// the file no more, and this one was asked since.
    /// </summary>
    /// <param name="asked">The request a command asked.</param>
    public bool Keeps(FlowStopFile asked)
    {
        ArgumentNullException.ThrowIfNull(asked);
        return Joined && asked.Within(this);
    }

    /// <summary>
    /// Whether <paramref name="other"/> is this record exactly: the same request, as written - its kind, its time, whether a
    /// pause stops the machine steps, and each request it holds, in order, by its identity and what its asker asked
    /// (<see cref="Asks"/>).
    /// </summary>
    /// <param name="other">The record compared.</param>
    public bool Equals(FlowStopFile? other)
        => other is not null && Schema == other.Schema && Pause == other.Pause && Stop == other.Stop && Asks.SequenceEqual(other.Asks);

    /// <inheritdoc/>
    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Schema);
        hash.Add(Pause);
        hash.Add(Stop);

        foreach (var part in Asks)
        {
            hash.Add(part);
        }

        return hash.ToHashCode();
    }

    /// <summary>
    /// Whether an engine that stands on a stop (<paramref name="stop"/>), or on a pause (<paramref name="pauseAll"/>, whether
    /// it stops the machine steps too), acts on this request: a stop serves a stop and a pause alike, which ends with it; a
    /// pause serves a pause that stops no machine step it does not stop itself. The one rule of it, for the start's standing
    /// (<see cref="FlowStartsStanding.Serves"/>), the loop's writes and the session's end (<see cref="FlowHanded.ServedBy"/>).
    /// </summary>
    /// <param name="stop">Whether the engine stands on a stop.</param>
    /// <param name="pauseAll">Whether the pause it stands on stops the machine steps too; null where it stands on no pause.</param>
    public bool ServedBy(bool stop, bool? pauseAll)
        => stop || Pause is { } wanted && pauseAll is { } all && (!wanted.All || all);
}

/// <summary>What a poll's take made of a request it read in <c>stop.json</c> (<see cref="IFlowRecords.Hand"/>).</summary>
public enum FlowTaken
{
    /// <summary>Handed to the engine in the run's state, which carries it until the engine acts on it.</summary>
    Handed,

    /// <summary>Read once the session had ended in what serves it - stopped, or paused at least as far as it asks: the engine acted on it already.</summary>
    Served,

    /// <summary>
    /// Read where the run's state reads done as the poll takes it - at the session's end, or in a session that drives the
    /// done run on alike: a done run is never paused or stopped by a request, so it is closed, written as closed
    /// (<see cref="FlowState.Closed"/>) with the copy <c>stop.json</c> holds kept as one acted on (<see cref="FlowState.Acted"/>).
    /// </summary>
    Closed,
}

/// <summary>What a poll took of <c>stop.json</c>, and what it made of it.</summary>
/// <param name="Asked">The request read there.</param>
/// <param name="How">What the take made of it.</param>
/// <param name="Paused">Whether the session's end that served it was a pause, rather than a stop (<see cref="FlowTaken.Served"/>).</param>
public sealed record FlowTake(FlowStopFile Asked, FlowTaken How, bool Paused = false);

/// <summary>What a command that asked a request found in <c>stop.json</c> as it took back what it takes (<see cref="OrchestrationStore.TakeBackStopFile"/>).</summary>
/// <param name="Found">What <c>stop.json</c> held.</param>
/// <param name="TakenBack">
/// Whether the take-back took out what <c>stop.json</c> held for this command: its own request as asked, which no state holds
/// (<see cref="FlowStopFile.HeldBy"/>); its own part of it over a run that holds no state, which no session takes up, the
/// others' parts left in the file (<see cref="FlowStopFile.Without"/>); or what asks nothing of any engine any more, whoever
/// asked it (<see cref="FlowState.AsksNothing"/>) - so true says nothing of where the command's own request went, which is
/// read by its identity (<see cref="FlowStopAsked.Fate"/>). False where the file was left as it is.
/// </param>
/// <param name="State">
/// The run's state as the take-back left it in the same section - read there, what decided what it took, and written where
/// it closed what it took out over a run that ended done - which tells what became of the command's own request by the
/// records alone (<see cref="FlowStopAsked.Fate"/>); null where the run holds none.
/// </param>
/// <param name="Closed">
/// Whether this take-back closed what it took out, asked anew of a run that ended done - its fate's words then say nothing
/// was left to pause or stop, and nothing else of it; false where the state closed it before, a done end's poll whose
/// removal of <c>stop.json</c> failed, whose copy this take-back removed (<see cref="FlowStopAsked.OwnCopyRemoved"/>).
/// </param>
/// <param name="Unremoved">
/// Why <c>stop.json</c>, read, could not lose what the take-back takes out of it, or be written holding the others' parts
/// alone: it holds all it held, nothing was taken out, and every claim of a run that holds a state, which takes it, is refused
/// while it stays so - over one that holds none no claim takes the file - which a read of it that failed, raised, says nothing of; null where it lost it, or nothing was to be taken out.
/// </param>
public sealed record FlowStopFound(FlowStopFile Found, bool TakenBack, FlowState? State, bool Closed = false, string? Unremoved = null);

/// <summary>
/// A pause or a stop asked through <c>stop.json</c> that a claim of the run took for the session it begins, or the engine's
/// poll took while the session ran, as the run's own state holds it (<see cref="FlowState.Handed"/>) - standing: no engine
/// has acted on it yet. Moved there by the claim, in one write with the mark of the engine's start
/// (<see cref="FlowRunOwner.Claim"/>), or by the poll (<see cref="IFlowRecords.Hand"/>), before <c>stop.json</c> is removed,
/// so it is never held in a process alone - the request <c>stop.json</c> held then named beside it (<see cref="Unremoved"/>)
/// until the file is known to have lost it; written by every write the session makes until its engine acts on it. The state
/// never says so before the engine did: one a start's standing serves stays handed on, marked as stood on by that start
/// (<see cref="StoodOn"/>), and the write that ends the start - which then went on - takes it out, as a write of the loop's
/// takes out one the engine took since that it serves (<see cref="ServedBy"/>, <see cref="FlowRequestsHeld.WentOn"/>),
/// leaving in its place, where <c>stop.json</c> could not lose it yet, the record of its copy (<see cref="Over"/>,
/// <see cref="FlowActed"/>), a type of its own, so no reader takes a request acted on for one that stands. A start that never
/// goes on - refused, ended, or dead with its engine - acted on none of it, so it stands where it is, with nothing to give
/// back; and it is closed where the run ends done, for nothing is left to pause or stop (<see cref="FlowStopAsked.Closed"/>).
/// One a session left - it ended, was refused or died before its engine acted on it - is taken up by the run's next claim,
/// and said.
/// </summary>
/// <param name="Asked">The request, as <c>stop.json</c> held it - joined with one handed before (<see cref="FlowStopFile.With"/>).</param>
/// <param name="To">The owner of the session it was handed to, as its claim wrote it.</param>
/// <param name="Polled">True where the engine's poll took it while the session ran, or joined one it took to it; left out where the session's claim handed it on.</param>
/// <param name="Unremoved">
/// The request <c>stop.json</c> held as this was written, which the file may hold still - its removal comes after this write,
/// and may fail - left out where the file is known to have lost it. Whatever the file holds that is within the request, by
/// identity (<see cref="Copied"/>), is its copy, never one asked anew: the engine's poll removes it without handing it on a
/// second time, the next claim takes it as this one, and a command looking at it says it as this one.
/// </param>
/// <param name="StoodOn">
/// What of the request the session's start under way stands on (<see cref="FlowRequestsHeld.StoodOnBy"/>): all of it as the
/// standing that serves it was written, and one the engine's poll joined to it since that a standing serves - never one
/// that none does. No engine has acted on it: the write that ends the start takes it out as acted on
/// (<see cref="FlowRequestsHeld.WentOn"/>), and a start that never goes on leaves it handed on, the mark taken off
/// (<see cref="FlowRequestsHeld.LetStand"/>). Read beside the live owner the request was handed to, as
/// <see cref="FlowState.Starting"/> is: one an engine that died left says nothing more than that the request stands. Left
/// out where the start stands on none of it, as by a build that wrote no mark, whose state reads as written.
/// </param>
public sealed record FlowHanded(FlowStopFile Asked, RunOwner To, bool? Polled = null, FlowStopFile? Unremoved = null, FlowStopFile? StoodOn = null)
{
    /// <summary>
    /// Whether a write that says <paramref name="snapshot"/> says the engine acted on the request - the stop applied, which
    /// ends every pause with it, or a pause under way that stops the machine steps wherever the request asked it to - by the
    /// one rule of it (<see cref="FlowStopFile.ServedBy"/>).
    /// </summary>
    /// <param name="snapshot">The run as the write says it.</param>
    public bool ServedBy(FlowSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        return Asked.ServedBy(snapshot.StoppingSince is not null, snapshot.Pause?.All);
    }

    /// <summary>
    /// Whether <paramref name="found"/>, what <c>stop.json</c> holds, holds nothing this request does not, by identity
    /// (<see cref="FlowStopFile.Within"/>): a copy of it - the one its poll's take or a claim that ended between its two writes
    /// left in the file - never one asked anew.
    /// </summary>
    /// <param name="found">What <c>stop.json</c> holds; null where nothing.</param>
    public bool Copied(FlowStopFile? found) => found is not null && found.Within(Asked);

    /// <summary>
    /// What the engine acting on the request - or the run's done end closing it - leaves of this record: nothing, where
    /// <c>stop.json</c> is known to have lost the request; the record of the copy the file may hold still, where it may
    /// (<see cref="Unremoved"/>, <see cref="FlowActed"/>).
    /// </summary>
    public FlowActed? Over() => Unremoved is { } copy ? new FlowActed(copy) : null;

    /// <summary>This record once <c>stop.json</c> is known to have lost its copy of the request (<see cref="Unremoved"/>): the copy left out.</summary>
    public FlowHanded Removed() => this with { Unremoved = null };

    /// <summary>What is wrong with this record; null when nothing is.</summary>
    public string? Problem()
        => Asked.Problem() is { } asked ? $"what it asks: {asked}"
            : To.Problem() is { } to ? $"its owner: {to}"
            : Unremoved?.Problem() is { } unremoved ? $"what stop.json may hold of it: {unremoved}"
            : Unremoved is { } copy && !copy.Within(Asked) ? "what stop.json may hold of it is no request it holds"
            : StoodOn?.Problem() is { } stoodOn ? $"what its session's start stands on: {stoodOn}"
            : StoodOn is { } stood && !stood.Within(Asked) ? "what its session's start stands on is no request it holds"
            : null;
}

/// <summary>
/// The copy <c>stop.json</c> may still hold of requests no engine is asked any more - the run's engine acted on them, or the
/// run's done end closed them - as the run's state holds it (<see cref="FlowState.Acted"/>): a type of its own beside a request
/// that stands (<see cref="FlowHanded"/>), so no reader takes one for the other. Written where the engine acts on a request
/// handed to it whose file could not lose it yet (<see cref="FlowHanded.Over"/>), and where a poll takes one once the session
/// has ended in what serves it; whatever the file holds within it, by identity (<see cref="Copied"/>), asks nothing
/// (<see cref="FlowState.AsksNothing"/>): removed by whoever finds it, never taken a second time. Kept while the file may hold
/// the copy - harmless once it holds it no more, for whatever the file holds anew has an identity of its own - and dropped
/// by a writer of the state that finds the file without it (<see cref="FlowState.Seen"/>): the engine's poll, which removes
/// it, and the run's next claim. A request asked over
/// the copy is a request of its own, with its own identity, never joined with it (<see cref="OrchestrationStore.AskStopFile"/>).
/// </summary>
/// <param name="Copy">What <c>stop.json</c> held of the requests, which it may hold still.</param>
public sealed record FlowActed(FlowStopFile Copy)
{
    /// <summary>Whether <paramref name="found"/>, what <c>stop.json</c> holds, holds nothing this copy does not, by identity (<see cref="FlowStopFile.Within"/>).</summary>
    /// <param name="found">What <c>stop.json</c> holds; null where nothing.</param>
    public bool Copied(FlowStopFile? found) => found is not null && found.Within(Copy);

    /// <summary>
    /// <paramref name="held"/> and <paramref name="more"/> as one record (<see cref="FlowStopFile.Joining"/>): whatever
    /// <c>stop.json</c> holds within either asks nothing.
    /// </summary>
    /// <param name="held">The record held; null where none is.</param>
    /// <param name="more">The record joined to it; null where none is.</param>
    public static FlowActed? Join(FlowActed? held, FlowActed? more)
        => more is null ? held : held is null ? more : new FlowActed(FlowStopFile.Joining(held.Copy, more.Copy)!);

    /// <summary>What is wrong with this record; null when nothing is.</summary>
    public string? Problem() => Copy.Problem() is { } copy ? $"its copy: {copy}" : null;
}

/// <summary>
/// What the run's state holds of the requests asked of its engine - the request handed on, standing
/// (<see cref="FlowState.Handed"/>); the copy <c>stop.json</c> may hold of ones acted on (<see cref="FlowState.Acted"/>); the
/// ones a done end closed (<see cref="FlowState.Closed"/>); and the ones <c>stop-orchestrator --now</c> took back
/// (<see cref="FlowState.TakenBack"/>) - and the one owner of the rule over them, told by identity
/// alone (<see cref="FlowStopFile.Within"/>): what a request read in <c>stop.json</c> is beside them (<see cref="Weigh"/>,
/// <see cref="Holds"/>), what they keep once the file is known to hold it or not (<see cref="Seen"/>), and each step a
/// request takes through them - taken by a poll (<see cref="Polled"/>), handed on by a claim (<see cref="HandingOn"/>),
/// stood on by a start (<see cref="StoodOnBy"/>), let stand where that start never went on (<see cref="LetStand"/>), acted on
/// (<see cref="WentOn"/>, <see cref="ActedOn"/>), closed (<see cref="Closing"/>, <see cref="EndedDone"/>), taken back by
/// <c>stop-orchestrator --now</c> (<see cref="TakingBack"/>). The run's state reads
/// its own fields through it (<see cref="FlowState.Requests"/>), and a
/// session's records carry it whole from the claim that began the session (<see cref="FlowRunClaimed.Held"/>) through every
/// write they make, so the disk and the records decide each request the same way, in one place.
/// </summary>
/// <param name="Handed">The request handed on, standing; null where none is.</param>
/// <param name="Acted">The copy of requests acted on that <c>stop.json</c> may hold; null where none is.</param>
/// <param name="Closed">The requests a done end closed; null where none was.</param>
/// <param name="TakenBack">The requests <c>stop-orchestrator --now</c> took back with the engine it ended (<see cref="FlowState.TakenBack"/>); null where none was.</param>
public sealed record FlowRequestsHeld(FlowHanded? Handed = null, FlowActed? Acted = null, FlowStopFile? Closed = null, FlowStopFile? TakenBack = null)
{
    /// <summary>
    /// Whether the run these records are of ended done (<see cref="FlowState.Requests"/>, the one read of it from the run's
    /// status): a done run is never paused or stopped by a request, so every one asked of it is closed - the one decision of
    /// it, which <see cref="Weigh"/>, <see cref="Claimed"/>, <see cref="TakenNow"/>, <see cref="DoneCloses"/>,
    /// <see cref="Ended"/> and <see cref="Problem"/> read and no caller makes again.
    /// </summary>
    public bool Done { get; init; }

    /// <summary>
    /// These records as the state a session writes says the run (<see cref="FlowState.Requests"/>): over a run that ended done
    /// (<see cref="Done"/>), what still stands closed (<see cref="EndedDone"/>), for a done run is never paused or stopped by
    /// a request, so no write of it hands one on; these as they are otherwise - the one decision of it at a session's write,
    /// read from the state that write makes, never from a status its caller tests nor a copy of it kept since the claim.
    /// </summary>
    public FlowRequestsHeld Ended() => Done ? EndedDone() : this;

    /// <summary>
    /// What <paramref name="found"/>, read in <c>stop.json</c>, is to the run, by identity: the copy of requests closed
    /// (<see cref="FlowAskedFate.Closed"/>), of ones <c>stop-orchestrator --now</c> took back
    /// (<see cref="FlowAskedFate.EndedNow"/>), of ones acted on (<see cref="FlowAskedFate.Acted"/>), or of the request handed
    /// on (<see cref="FlowAskedFate.Handed"/>) - one closed read first, for a done end that closed one acted on keeps both
    /// records of it - or asked anew (<see cref="FlowAskedFate.Stays"/>), which over a run that ended done is closed by
    /// whoever takes it (<see cref="Done"/>, <see cref="FlowAskedFate.Closed"/>). Null where the file holds nothing.
    /// </summary>
    /// <param name="found">What <c>stop.json</c> holds; null where nothing.</param>
    public FlowAskedFate? Weigh(FlowStopFile? found) => Found(found) is FlowAskedFate.Stays && Done ? FlowAskedFate.Closed : Found(found);

    /// <summary>
    /// Where these records hold <paramref name="found"/>, by identity alone, the run's end left out (<see cref="Weigh"/>):
    /// closed, taken back by <c>stop-orchestrator --now</c>, acted on or handed on, in that order - or
    /// <see cref="FlowAskedFate.Stays"/> where none holds it. The one lookup of a request in the records, which the weighing
    /// of what <c>stop.json</c> holds and what a command is told of its own request alike read
    /// (<see cref="FlowStopAsked.Fate"/>). Null where nothing is looked up.
    /// </summary>
    /// <param name="found">The request looked up - what <c>stop.json</c> holds, or a command's own; null where nothing.</param>
    public FlowAskedFate? Found(FlowStopFile? found)
        => found is null ? null
            : found.Within(Closed) ? FlowAskedFate.Closed
            : found.Within(TakenBack) ? FlowAskedFate.EndedNow
            : Acted?.Copied(found) == true ? FlowAskedFate.Acted
            : Handed?.Copied(found) == true ? FlowAskedFate.Handed
            : FlowAskedFate.Stays;

    /// <summary>
    /// Whether <paramref name="found"/>, read in <c>stop.json</c>, holds no request these records do not hold already - by
    /// the records alone, their one lookup (<see cref="Found"/>), the run's end left out, never what a done end would close
    /// (<see cref="Weigh"/>): a copy, never joined with a request asked anew, nor taken a second time.
    /// </summary>
    /// <param name="found">What <c>stop.json</c> holds; null where nothing.</param>
    public bool Holds(FlowStopFile? found) => Found(found) is FlowAskedFate.Closed or FlowAskedFate.EndedNow or FlowAskedFate.Acted or FlowAskedFate.Handed;

    /// <summary>
    /// Whether <paramref name="kind"/>, what a request read in <c>stop.json</c> is beside the records (<see cref="Weigh"/>),
    /// asks nothing of any engine any more: closed, taken back by <c>stop-orchestrator --now</c>, or acted on - the copy
    /// whoever finds it removes, never taking it a second time.
    /// </summary>
    /// <param name="kind">What the request is beside the records; null where the file holds nothing.</param>
    public static bool AsksNothing(FlowAskedFate? kind) => kind is FlowAskedFate.Closed or FlowAskedFate.EndedNow or FlowAskedFate.Acted;

    /// <summary>What <paramref name="found"/>, read in <c>stop.json</c>, asks anew (<see cref="Weigh"/>); null where it holds nothing, or a copy.</summary>
    /// <param name="found">What <c>stop.json</c> holds; null where nothing.</param>
    public FlowStopFile? Anew(FlowStopFile? found) => Found(found) == FlowAskedFate.Stays ? found : null;

    /// <summary>
    /// These records once <c>stop.json</c> is known to hold <paramref name="found"/> - read there, or left by its removal
    /// (null): the copy of acted requests kept only while the file holds it, and a request handed on naming no copy the file
    /// no longer holds (<see cref="FlowHanded.Unremoved"/>) - so neither names what is gone. These as they are where nothing
    /// changes.
    /// </summary>
    /// <param name="found">What <c>stop.json</c> holds now; null where nothing.</param>
    public FlowRequestsHeld Seen(FlowStopFile? found)
    {
        var acted = Acted?.Copied(found) == true ? Acted : null;
        var handed = Handed is { Unremoved: not null } standing && !standing.Copied(found) ? standing.Removed() : Handed;

        return acted == Acted && handed == Handed ? this : this with { Acted = acted, Handed = handed };
    }

    /// <summary>
    /// These records with <paramref name="closed"/> closed (<see cref="Closed"/>): joined with what was closed before, by
    /// identity, nothing written twice (<see cref="FlowStopFile.Joining"/>). These as they are where nothing changes.
    /// </summary>
    /// <param name="closed">The request closed; null where none is.</param>
    public FlowRequestsHeld Closing(FlowStopFile? closed)
        => FlowStopFile.Joining(Closed, closed) is var joined && joined == Closed ? this : this with { Closed = joined };

    /// <summary>
    /// These records written over <paramref name="stood"/>, what the run's state held of the requests as it stood: the run's
    /// history of them - the ones a done end closed (<see cref="Closed"/>) and the ones <c>stop-orchestrator --now</c> took
    /// back (<see cref="TakenBack"/>) - only grows, so what <paramref name="stood"/> held of it is kept, first, and these
    /// records' own joined to it by identity (<see cref="FlowStopFile.Joining"/>), nothing written twice: no writer of the state
    /// writes out of it what another command recorded there since that writer read it. The request handed on and the copy of
    /// ones acted on are these records' own, as they are.
    /// </summary>
    /// <param name="stood">What the run's state held of the requests as it stood.</param>
    public FlowRequestsHeld Over(FlowRequestsHeld stood)
    {
        ArgumentNullException.ThrowIfNull(stood);

        var closed = FlowStopFile.Joining(stood.Closed, Closed);
        var takenBack = FlowStopFile.Joining(stood.TakenBack, TakenBack);

        return closed == Closed && takenBack == TakenBack ? this : this with { Closed = closed, TakenBack = takenBack };
    }

    /// <summary>
    /// These records once <paramref name="standing"/> is what the session's start stands on: the request handed on marked as
    /// stood on where the standing serves the whole of it (<see cref="FlowStartsStanding.Serves"/>,
    /// <see cref="FlowHanded.StoodOn"/>) - handed on still, for the engine acts on it only once the start goes on
    /// (<see cref="WentOn"/>). These as they are where the start stands on nothing, none is handed on, the standing does not
    /// serve it - what an earlier standing served of it stood on still - or nothing changes.
    /// </summary>
    /// <param name="standing">What the start stands on; null where it stands on nothing.</param>
    public FlowRequestsHeld StoodOnBy(FlowStartsStanding? standing)
        => Handed is { } handed && standing?.Serves(handed.Asked) == true && handed.StoodOn != handed.Asked ? this with { Handed = handed with { StoodOn = handed.Asked } } : this;

    /// <summary>
    /// These records once the session's start is known never to go on: its engine acted on nothing of the request handed on,
    /// which stands as it stood, the mark of the standing taken off (<see cref="FlowHanded.StoodOn"/>). These as they are
    /// where the start stood on none.
    /// </summary>
    public FlowRequestsHeld LetStand() => Handed is { StoodOn: not null } handed ? this with { Handed = handed with { StoodOn = null } } : this;

    /// <summary>
    /// These records as a write made once the session's start went on says them - the one that ends the start, and every one
    /// after it - never one made before it, for a start that never goes on acts on nothing: what the start stood on acted on
    /// (<see cref="FlowHanded.StoodOn"/>), one the engine's poll joined to it since that no standing serves handed on still;
    /// then what is handed on, where the write says the engine acted on it (<see cref="FlowHanded.ServedBy"/>).
    /// </summary>
    /// <param name="snapshot">The run as the write says it.</param>
    public FlowRequestsHeld WentOn(FlowSnapshot snapshot)
    {
        // What stop.json may hold still is the copy of the request the last poll took (FlowHanded.Unremoved): where one was
        // joined since that no standing serves, that one's, which stays with it.
        var went = Handed is not { StoodOn: { } stood } handed ? this
            : handed.Asked.Without(stood) is { } since ? this with { Handed = new FlowHanded(since, handed.To, Polled: true, handed.Unremoved) }
            : ActedOn();

        return went.Handed?.ServedBy(snapshot) == true ? went.ActedOn() : went;
    }

    /// <summary>
    /// These records once the engine acted on the request handed on: taken out, the copy <c>stop.json</c> may still hold of
    /// it kept apart (<see cref="FlowHanded.Over"/>) - the one step of it, for the writes of a start that went on
    /// (<see cref="WentOn"/>) and a run that ended done (<see cref="EndedDone"/>) alike. These as they are where none is
    /// handed on.
    /// </summary>
    public FlowRequestsHeld ActedOn()
        => Handed is { } handed ? this with { Handed = null, Acted = FlowActed.Join(Acted, handed.Over()) } : this;

    /// <summary>
    /// What a run that ended done closes of these records, for it is never paused or stopped by a request: the request handed
    /// on, joined with one read anew (<paramref name="anew"/>) - the one decision of it, which <see cref="EndedDone"/> closes
    /// and whoever says it reads; null where neither is.
    /// </summary>
    /// <param name="anew">A request read anew in <c>stop.json</c> (<see cref="Anew"/>); null where none was.</param>
    public FlowStopFile? Closes(FlowStopFile? anew = null) => FlowStopFile.Joining(Handed?.Asked, anew);

    /// <summary>
    /// These records over a run that ended done: what it closes (<see cref="Closes"/>) closed, the request handed on taken
    /// out as one acted on is (<see cref="ActedOn"/>). These as they are where nothing is handed on or asked anew.
    /// </summary>
    /// <param name="anew">A request read anew in <c>stop.json</c> (<see cref="Anew"/>); null where none was.</param>
    public FlowRequestsHeld EndedDone(FlowStopFile? anew = null)
        => Closes(anew) is { } closed ? ActedOn().Closing(closed) : this;

    /// <summary>
    /// What the run's end closes of these records and of a request read anew (<paramref name="anew"/>) where the run ended
    /// done (<see cref="Done"/>, <see cref="Closes"/>); null where it did not, or neither is - the one decision every reader
    /// that takes a request out of <c>stop.json</c> says, never made again from the run's status.
    /// </summary>
    /// <param name="anew">A request read anew in <c>stop.json</c> (<see cref="Anew"/>); null where none was.</param>
    public FlowStopFile? DoneCloses(FlowStopFile? anew = null) => Done ? Closes(anew) : null;

    /// <summary>
    /// These records once a claim takes what is asked of the run (<see cref="FlowRunOwner.Claim"/>): over a run that ended
    /// done, what is asked closed (<see cref="EndedDone"/>); otherwise handed on to the claim's session (<see cref="HandingOn"/>).
    /// </summary>
    /// <param name="anew">A request read anew in <c>stop.json</c> (<see cref="Anew"/>); null where none was.</param>
    /// <param name="to">The owner the claim wrote, which a request handed on names.</param>
    public FlowRequestsHeld Claimed(FlowStopFile? anew, RunOwner to) => Done ? EndedDone(anew) : HandingOn(anew, to);

    /// <summary>
    /// These records once <c>stop-orchestrator --now</c> takes what was asked of the engine it ended
    /// (<see cref="OrchestrationStore.TakeBackNow"/>): over a run that ended done, what is asked closed
    /// (<see cref="EndedDone"/>); otherwise taken back (<see cref="TakingBack"/>).
    /// </summary>
    /// <param name="anew">A request read anew in <c>stop.json</c> (<see cref="Anew"/>); null where none was.</param>
    public FlowRequestsHeld TakenNow(FlowStopFile? anew) => Done ? EndedDone(anew) : TakingBack(anew);

    /// <summary>
    /// These records once a claim takes up the request a session before left handed on, joined with one read anew in
    /// <c>stop.json</c> (<paramref name="anew"/>) by the one rule of two requests (<see cref="FlowStopFile.With"/>), and
    /// hands them on to its own session (<paramref name="to"/>) - none handed where neither is.
    /// </summary>
    /// <param name="anew">A request read anew in <c>stop.json</c> (<see cref="Anew"/>); null where none was.</param>
    /// <param name="to">The owner the claim wrote, which the request is handed to.</param>
    public FlowRequestsHeld HandingOn(FlowStopFile? anew, RunOwner to)
        => (Handed is { } left ? anew is null ? left.Asked : left.Asked.With(anew) : anew) is { } joined
            ? this with { Handed = new FlowHanded(joined, to) }
            : this;

    /// <summary>
    /// These records once <c>stop-orchestrator --now</c>, which ended the engine, took back what was asked of it and never acted
    /// on: the request handed on, and one read anew in <c>stop.json</c> (<paramref name="anew"/>), out of the records and
    /// recorded taken back (<see cref="TakenBack"/>), joined by identity - so the person who asked it is told so, never that an
    /// engine took it. These as they are where neither is.
    /// </summary>
    /// <param name="anew">A request read anew in <c>stop.json</c> (<see cref="Anew"/>); null where none was.</param>
    public FlowRequestsHeld TakingBack(FlowStopFile? anew)
        => FlowStopFile.Joining(Handed?.Asked, anew) is { } back ? this with { Handed = null, TakenBack = FlowStopFile.Joining(TakenBack, back) } : this;

    /// <summary>
    /// These records once the engine's poll took <paramref name="asked"/> out of <c>stop.json</c> - a request asked anew - as
    /// <paramref name="how"/> says it: handed on to the engine, joined with one handed before, the copy the file holds named
    /// (<see cref="FlowHanded.Unremoved"/>); or acted on already by a session's end that serves it
    /// (<see cref="FlowTaken.Served"/>), or closed where the run's state reads done as the poll takes it, in any session
    /// (<see cref="FlowTaken.Closed"/>) - written closed (<see cref="Closed"/>) - either way recorded as the copy of one acted
    /// on, which asks nothing, before the file loses it.
    /// </summary>
    /// <param name="asked">The request the poll read.</param>
    /// <param name="how">What the poll made of it.</param>
    /// <param name="engine">The session's owner, which a request handed on names.</param>
    public FlowRequestsHeld Polled(FlowStopFile asked, FlowTaken how, RunOwner engine)
    {
        ArgumentNullException.ThrowIfNull(asked);

        return how == FlowTaken.Handed
            ? this with { Handed = Handed is { } before ? before with { Asked = before.Asked.With(asked), Polled = true, Unremoved = asked } : new FlowHanded(asked, engine, Polled: true, Unremoved: asked) }
            : (this with { Acted = FlowActed.Join(Acted, new FlowActed(asked)) }).Closing(how == FlowTaken.Closed ? asked : null);
    }

    /// <summary>
    /// What is wrong with these records; null when nothing is: a record that does not read, one request both standing and
    /// acted on, taken back or closed - two fates of one request (<see cref="FlowStopFile.Shares"/>) - or a request handed on
    /// over a run that ended done (<see cref="Done"/>), whose end closes every request asked of it.
    /// </summary>
    public string? Problem()
        => Handed?.Problem() is { } handed ? $"its handed request: {handed}"
            : Closed?.Problem() is { } closed ? $"its closed request: {closed}"
            : Acted?.Problem() is { } acted ? $"its acted-on request: {acted}"
            : TakenBack?.Problem() is { } back ? $"its request taken back: {back}"
            : Handed is { } standing && standing.Asked.Shares(Acted?.Copy) ? "it holds one request both handed on and acted on"
            : Handed is { } handing && handing.Asked.Shares(TakenBack) ? "it holds one request both handed on and taken back"
            : Handed is { } shut && shut.Asked.Shares(Closed) ? "it holds one request both handed on and closed"
            : Handed is not null && Done ? "it hands a request on, and the run is done, which closes every request asked of it"
            : null;
}

/// <summary>
/// What <c>stop-orchestrator --now</c> took back of what was asked of the engine it ended, in the run's own section
/// (<see cref="OrchestrationStore.TakeBackNow"/>): what <c>stop.json</c> held, the run's state as read and as written, what
/// the one owner of the rule decided of what the file asked anew (<see cref="FlowRequestsHeld"/>) - for the answer to read,
/// never to decide again - and the failure that stopped it, by the file that failed.
/// </summary>
/// <param name="Found">What <c>stop.json</c> held; null where nothing.</param>
/// <param name="Before">The run's state as read, which decided what was taken back; null where the run holds none - nothing then taken back, nothing being able to record it, and the file left as it is for each asker's wait to take its own part back (<see cref="FlowStopAsked.Unrecorded"/>) - or it could not be read (<paramref name="StateFailed"/>).</param>
/// <param name="After">The run's state as written, recording what was taken back; null where nothing was written - the run holds none, nothing changed, or its write failed.</param>
/// <param name="StateFailed">Why the state could not be read, or written to record what was taken back: nothing was taken back, and <c>stop.json</c> was left as it is.</param>
/// <param name="Unremoved">Why <c>stop.json</c> could not lose what the state records taken back: the file holds its copy, which asks nothing.</param>
public sealed record FlowEndedNow(FlowStopFile? Found, FlowState? Before, FlowState? After, string? StateFailed = null, string? Unremoved = null)
{
    /// <summary>
    /// What <c>stop.json</c> asked anew, as the state read weighs it (<see cref="FlowRequestsHeld.Anew"/>) - taken back, or
    /// closed where the run ended done (<see cref="Closes"/>); read where the state's write failed too, for what stays to be
    /// said as it stays. Null where the file asked nothing anew, or no state was read. Derived from what was read, never kept
    /// beside it.
    /// </summary>
    public FlowStopFile? Anew => Before?.Requests.Anew(Found);

    /// <summary>
    /// What the run's done end closes of what was asked (<see cref="FlowRequestsHeld.DoneCloses"/>) - closed in the state
    /// written, or, where its write failed, closed by whoever takes it next; null where the run did not end done, nothing was
    /// asked, or no state was read.
    /// </summary>
    public FlowStopFile? Closes => Before?.Requests.DoneCloses(Anew);

    /// <summary>Whether the state was read and could not be written to record what was taken back: every claim of the run writes it, and is refused while it cannot.</summary>
    public bool StateUnwritten => StateFailed is not null && Before is not null;

    /// <summary>
    /// What <c>stop.json</c> held where it asked nothing anew, as the state read weighs it: the copy of requests closed,
    /// taken back by <c>stop-orchestrator --now</c> or acted on (<see cref="FlowRequestsHeld.AsksNothing"/>); null where it
    /// held nothing, asked anew, held the copy of the request handed on, or no state was read.
    /// </summary>
    public FlowAskedFate? Copy => Anew is null && Before?.Weigh(Found) is { } kind && FlowRequestsHeld.AsksNothing(kind) ? kind : null;

    /// <summary>What what <c>stop.json</c> holds is to the run's state as the take-back left it - written, or as read where nothing changed; null where it holds nothing, or no state was read.</summary>
    public FlowAskedFate? Left => (After ?? Before)?.Weigh(Found);
}

/// <summary>
/// What became of the request a command asked, as one look at <c>stop.json</c> and the run's state shows it, told by its
/// identity alone (<see cref="FlowStopAsked.Fate"/>): the one decision every answer that says it reads - a wait that could
/// not read, was cancelled, or whose engine left (<c>FlowService.StopAskedHolds</c>, <c>FlowService.EngineLeft</c>).
/// </summary>
public enum FlowAskedFate
{
    /// <summary>In <c>stop.json</c> as asked, alone, no engine having taken it.</summary>
    Stays,

    /// <summary>In <c>stop.json</c>, joined with another asker's, which keeps it (<see cref="FlowStopFile.Keeps"/>).</summary>
    Kept,

    /// <summary>Taken back out of <c>stop.json</c> by the command that asked it, no engine having taken it.</summary>
    TakenBack,

    /// <summary>Handed on in the run's state to a session (<see cref="FlowState.Handed"/>) - <c>stop.json</c> holding its copy, or not.</summary>
    Handed,

    /// <summary>Acted on by the run's engine (<see cref="FlowState.Acted"/>) - <c>stop.json</c> holding its copy, or not.</summary>
    Acted,

    /// <summary>Closed by the run's done end (<see cref="FlowState.Closed"/>), or asked of a run that ended done.</summary>
    Closed,

    /// <summary>In none of them: taken by an engine, which applied it.</summary>
    Taken,

    /// <summary>Taken back by <c>stop-orchestrator --now</c> with the engine it ended, which never acted on it (<see cref="FlowState.TakenBack"/>).</summary>
    EndedNow,
}

/// <summary>
/// How the first words of an answer whose engine left say what became of a request (<see cref="FlowStopAsked.Gone"/>): the
/// one fact of the fate, and of whether anything was there to take back, that those words, what a look adds beside them, and
/// every caller that composes the two read (<see cref="FlowStopAsked.WordsOf"/>) - never a list of fates kept beside them.
/// </summary>
public enum FlowFateWords
{
    /// <summary>By the fate alone - closed, taken back by the command or by <c>stop-orchestrator --now</c>, acted on or taken by its engine: a look adds only what they do not say.</summary>
    Alone,

    /// <summary>
    /// By the look's own line, which says it kept joined with another asker's or handed on (<see cref="FlowStopAsked.Kept"/>,
    /// <see cref="FlowStopAsked.Held"/>), and which names the request handed on - or, where nothing was there to take back,
    /// that where it went could not be told.
    /// </summary>
    ByItsLine,

    /// <summary>Only that it could not be taken back - left asked, or a fate that could not be told of one there: the look's line says where it stands.</summary>
    Untaken,
}

/// <summary>
/// What one look at a request shows (<c>FlowService.StopAskedHolds</c>), in the one wording of it (<see cref="FlowStopAsked"/>).
/// </summary>
/// <param name="Line">What holds, in the one wording of it.</param>
/// <param name="Fate">What became of the command's own request, as the one owner decided it (<see cref="FlowStopAsked.Fate"/>) - or, for a look at whatever was asked, what the file's request is; null where it could not be told.</param>
/// <param name="Still">Where the request asks nothing - closed, taken back by <c>--now</c> or acted on - and <c>stop.json</c> still holds its copy, the line that says only that (<see cref="FlowStopAsked.StillHeld"/>), for an answer whose own words say what became of it; null otherwise.</param>
/// <param name="Besides">What else <c>stop.json</c> holds beside the command's own request - one asked since, or another asker's copy that asks nothing - as <paramref name="Line"/> ends with it, for an answer whose own words say where the command's request went; null where it holds nothing else, or the command asked none.</param>
/// <param name="Says">
/// The failure of <c>stop.json</c> its words say, as it was raised: the file's own read, which kept the look from telling
/// what it holds, or why a command could not take it out, where what stays asked there or the copy it still holds says it; null
/// where its words say none. A fact of the look, for an answer that met a failure of its own to say it once
/// (<see cref="FlowStopAsked.SaidOnce"/>, <see cref="FlowStopAsked.UntakenAsTheSessionEnded"/>) - never found in its words.
/// </param>
/// <param name="AsksNoSession">Whether its words say that what the file holds asks nothing of any session, for the run holds no state - which they leave the answer to say, once: in its own words, or by <see cref="Explained"/>.</param>
/// <param name="Unread">Whether the look could not read <c>stop.json</c> - it does not read as a request, or could not be told or read - so every claim of the run, which reads it first, is refused while it stays so.</param>
public sealed record FlowStopLook(string Line, FlowAskedFate? Fate = null, string? Still = null, string? Besides = null, string? Says = null, bool AsksNoSession = false, bool Unread = false)
{
    /// <summary>
    /// The look a command that asked nothing made at whatever was asked, over a file and a state read whole, neither of which
    /// holds a request that asks anything: there is nothing to say of one - never that an engine took it.
    /// </summary>
    public static FlowStopLook OfNothing { get; } = new(string.Empty) { Nothing = true };

    /// <summary>Whether nothing is asked, as the look read the file and the state whole (<see cref="OfNothing"/>): an answer then says nothing of a request, only a failure of its own.</summary>
    public bool Nothing { get; private init; }

    /// <summary><see cref="Line"/> for an answer that says nothing of the run's state itself: with why no session is asked anything, where the line says none is (<see cref="AsksNoSession"/>).</summary>
    public string Explained => AsksNoSession ? $"{Line.TrimEnd('.')}; {FlowStopAsked.NoSessionGoesOn}" : Line;
}

/// <summary>
/// What holds of a pause or a stop asked through <c>stop.json</c> once a command has looked at it - there and read, there
/// and unread, handed on in the run's state to a session that holds it or one that left it, gone, or not to be told - and
/// what that means for the run and what to do: the one wording of it, for every answer that says what became of a request
/// it asked, waited on or could not take back (<c>FlowService.StopAskedHolds</c>, <c>FlowService.EngineLeft</c>), for the
/// claim refused over one it cannot take (<see cref="FlowRunOwner.Claim"/>), and for a session that took one up or let one
/// go its engine never acted on. Each says a request stays asked at most once, so no answer says it twice.
/// </summary>
public static class FlowStopAsked
{
    /// <summary>
    /// What became of <paramref name="mine"/>, the request a command asked, as one look found <c>stop.json</c>
    /// (<paramref name="found"/>) and the run's state (<paramref name="state"/>) - told by its identity alone
    /// (<see cref="FlowStopFile.Within"/>), never by its kind, its time or an owner: the one owner of the decision, which
    /// every answer that says it reads. Closed, taken back by <c>stop-orchestrator --now</c>, acted on or handed on where the
    /// state's records hold it so - the file holding its copy, or not - read by the records' one lookup
    /// (<see cref="FlowRequestsHeld.Found"/>), and one in the file asked anew over a run that ended done closed, for whoever
    /// takes it closes it (<see cref="FlowState.Weigh"/>); in the file otherwise - taken back where the command took it
    /// (<paramref name="takenBack"/>), kept where it is joined with another asker's, else staying asked; and taken by an
    /// engine where it is in neither.
    /// </summary>
    /// <param name="mine">The request the command asked.</param>
    /// <param name="found">What <c>stop.json</c> held as the look read it; null where nothing.</param>
    /// <param name="state">The run's state as the look read it - as a take-back left it, where one was made; null where it holds none, or could not be read.</param>
    /// <param name="takenBack">Whether the command took back what the file held.</param>
    public static FlowAskedFate Fate(FlowStopFile mine, FlowStopFile? found, FlowState? state, bool takenBack = false)
    {
        ArgumentNullException.ThrowIfNull(mine);

        // Where the records hold the request, by their one lookup; what the file holds of it weighed as the file holds it only
        // for what no record says yet - one asked anew over a run that ended done, which whoever takes it closes.
        var inFile = found is not null && mine.Within(found);
        var recorded = state?.Requests.Found(mine);

        return recorded == FlowAskedFate.Closed || inFile && state?.Weigh(found) == FlowAskedFate.Closed ? FlowAskedFate.Closed
            : recorded is FlowAskedFate.EndedNow or FlowAskedFate.Acted or FlowAskedFate.Handed ? recorded.Value
            : inFile ? takenBack ? FlowAskedFate.TakenBack : found!.Joined ? FlowAskedFate.Kept : FlowAskedFate.Stays
            : FlowAskedFate.Taken;
    }

    /// <summary>
    /// What <c>stop.json</c> holds (<paramref name="found"/>) that was asked since the request a command asked
    /// (<paramref name="mine"/>): neither it, nor joined with it, nor anything the run's state holds or closes
    /// (<see cref="FlowState.Weigh"/>) - a request of another asker's, asked anew, which stays asked; null where there is
    /// none, or the command took back what the file held (<paramref name="takenBack"/>). The one decision of it, beside
    /// <see cref="Fate"/>, which every answer that says it reads.
    /// </summary>
    /// <param name="mine">The request the command asked.</param>
    /// <param name="found">What <c>stop.json</c> held as the look read it; null where nothing.</param>
    /// <param name="state">The run's state as the look read it; null where it holds none, or could not be read.</param>
    /// <param name="takenBack">Whether the command took back what the file held.</param>
    public static FlowStopFile? Since(FlowStopFile mine, FlowStopFile? found, FlowState? state, bool takenBack = false)
    {
        ArgumentNullException.ThrowIfNull(mine);
        return found is null || takenBack || mine.Within(found) || state?.Weigh(found) is not (null or FlowAskedFate.Stays) ? null : found;
    }

    /// <summary>
    /// What <c>stop.json</c> holds (<paramref name="found"/>) that asks nothing of any engine any more - the copy of
    /// requests closed, taken back by <c>stop-orchestrator --now</c> or acted on, by the run's state
    /// (<see cref="FlowRequestsHeld.AsksNothing"/>) - where the request a command asked
    /// (<paramref name="mine"/>) is not in it: another asker's copy, said for what it is after what became of the command's
    /// own; null where there is none.
    /// </summary>
    /// <param name="mine">The request the command asked.</param>
    /// <param name="found">What <c>stop.json</c> held as the look read it; null where nothing.</param>
    /// <param name="state">The run's state as the look read it; null where it holds none, or could not be read.</param>
    public static FlowAskedFate? OthersCopy(FlowStopFile mine, FlowStopFile? found, FlowState? state)
    {
        ArgumentNullException.ThrowIfNull(mine);

        var kind = found is null || mine.Within(found) ? null : state?.Weigh(found);
        return FlowRequestsHeld.AsksNothing(kind) ? kind : null;
    }

    /// <summary>
    /// A request held - in <c>stop.json</c>, or handed on in the run's state (<paramref name="held"/>) - as a line says it to
    /// the command that asked <paramref name="mine"/> within it: alone, by its kind; joined, without an order of the asks,
    /// which no record keeps - one of its kind beside the command's, or a stop that ends the command's pause. The one wording
    /// of a join, which <see cref="Kept"/> and a request handed on alike say.
    /// </summary>
    /// <param name="held">What the file or the state holds.</param>
    /// <param name="mine">The request the command asked; null where it looks at whatever was asked.</param>
    public static string JoinedAs(FlowStopFile held, FlowStopFile? mine)
    {
        ArgumentNullException.ThrowIfNull(held);

        return mine is null || !held.Joined ? held.What
            : held.What == mine.What ? $"{mine.What}, joined by another asked beside it,"
            : $"{held.What} joined with {mine.What}, which ends with it,";
    }

    /// <summary>
    /// A request in neither place - not in <c>stop.json</c>, not handed on in the run's state: an engine took it and acts on
    /// it - the live engine, which carries it out; or the engine that has left, which took it before it left, where no
    /// engine owns the run now; or the run's, where which engine took it cannot be told.
    /// </summary>
    /// <param name="what">The request, as the line names it: <c>the pause</c>, say.</param>
    /// <param name="live">
    /// Whether the run's engine lives; null where it could not be told, or where the engine a command saw leave may have
    /// taken it before a session claimed the run since.
    /// </param>
    public static string Taken(string what, bool? live)
        => live switch
        {
            true => $"{what} was taken by the engine, which carries it out",
            false => $"its engine took {what} and left",
            null => $"{what} was taken by the run's engine",
        };

    /// <summary>
    /// What a pause or a stop says first where the engine it asked left before it saw it through, by what became of the
    /// request (<paramref name="fate"/>, <see cref="Fate"/>): closed by the run's done end; taken back by the command, or by
    /// <c>stop-orchestrator --now</c> with the engine it ended; kept
    /// joined with another asker's, or handed on, as <paramref name="said"/> says it; taken by the engine, which acted on it -
    /// the engine that left, where it is known gone (<paramref name="live"/>), else the run's; left asked where the
    /// command could not take it back; and, where nothing was there to take back and what became of it could not be told, as
    /// <paramref name="said"/> says that. Which of them is the one fact's alone to say (<see cref="WordsOf"/>).
    /// </summary>
    /// <param name="fate">What became of the request; null where it could not be told.</param>
    /// <param name="mine">The request the command asked.</param>
    /// <param name="said">The line that says it kept or handed on (<see cref="Kept"/>, <see cref="Held"/>, <see cref="Left"/>), or, held by <c>stop.json</c> no more, that it could not be told (<see cref="Untold"/>); null where the words are not its line's (<see cref="FlowFateWords.ByItsLine"/>).</param>
    /// <param name="live">Whether the run's engine lives: false where it is known gone, null where it could not be told.</param>
    /// <param name="unheld">Whether <c>stop.json</c> held nothing to take back.</param>
    /// <exception cref="ArgumentNullException">The words are the look's line's, and none is given.</exception>
    public static string Gone(FlowAskedFate? fate, FlowStopFile mine, string? said, bool? live, bool unheld)
    {
        ArgumentNullException.ThrowIfNull(mine);

        var words = WordsOf(fate, unheld);

        if (words == FlowFateWords.ByItsLine)
        {
            ArgumentNullException.ThrowIfNull(said);
        }

        return words switch
        {
            FlowFateWords.Alone => fate switch
            {
                FlowAskedFate.Closed => Closed(mine),
                FlowAskedFate.TakenBack => $"its engine ended before it took {mine.What}, which was taken back",
                FlowAskedFate.EndedNow => $"stop-orchestrator --now ended its engine and took {mine.What} back with it",
                _ => Taken(mine.What, live),
            },
            FlowFateWords.ByItsLine => fate == FlowAskedFate.Kept ? $"its engine ended before it took {mine.What}; {said}" : $"its engine left; {said}",
            _ => $"its engine left with {mine.What} asked, which could not be taken back",
        };
    }

    /// <summary>
    /// How <see cref="Gone"/> says what became of a request by <paramref name="fate"/> - the one fact of it: by the fate
    /// alone - closed, taken back by the command or by <c>stop-orchestrator --now</c>, acted on or taken by its engine - so a
    /// look's line, which words that fate too, adds only what they do not say; by the look's own line, which says it kept or
    /// handed on and names the request handed on, or, where nothing was there to take back (<paramref name="unheld"/>), that
    /// what became of it could not be told; or only that it could not be taken back - left asked, or untold of one there -
    /// for that line to say where it stands.
    /// </summary>
    /// <param name="fate">What became of the request; null where it could not be told.</param>
    /// <param name="unheld">Whether <c>stop.json</c> held nothing to take back.</param>
    public static FlowFateWords WordsOf(FlowAskedFate? fate, bool unheld = false) => fate switch
    {
        FlowAskedFate.Closed or FlowAskedFate.TakenBack or FlowAskedFate.EndedNow or FlowAskedFate.Acted or FlowAskedFate.Taken => FlowFateWords.Alone,
        FlowAskedFate.Kept or FlowAskedFate.Handed => FlowFateWords.ByItsLine,
        null when unheld => FlowFateWords.ByItsLine,
        _ => FlowFateWords.Untaken,
    };

    /// <summary>
    /// Whether <paramref name="fate"/> says no engine took the request - taken back, by the command or by
    /// <c>stop-orchestrator --now</c>, or standing still, as asked, kept joined with another asker's or handed on to a later
    /// session - so a stop's answer over a run that is stopped or paused says that, never the run's status as its own
    /// outcome. Never one that could not be told, of which nothing is known.
    /// </summary>
    /// <param name="fate">What became of the request; null where it could not be told.</param>
    public static bool TakenByNoEngine(FlowAskedFate? fate)
        => fate is FlowAskedFate.Stays or FlowAskedFate.TakenBack or FlowAskedFate.EndedNow or FlowAskedFate.Kept or FlowAskedFate.Handed;

    /// <summary>
    /// A request there that reads: it stays asked, for the live engine's poll, for the run's next session, which takes it
    /// as it begins - or for either, where whether the engine lives could not be told. Over a run that holds no state
    /// (<paramref name="stateless"/>) no session ever takes it up - a claim leaves what is asked of it, and a resume refuses
    /// the run - so once its engine is gone it asks nothing of any session: said to stay in the file, and no more - never
    /// that a session takes it, nor that a wait on it will take it back, which no look at it can tell. Where a command could
    /// not take it back (<paramref name="untaken"/>), what that means for every claim of the run is said too - or, over a run
    /// that holds no state, which no claim takes up, the file's failure alone.
    /// </summary>
    /// <param name="what">The request, as the line names it.</param>
    /// <param name="stopFile">Where it is asked.</param>
    /// <param name="live">Whether the run's engine lives; null where it could not be told.</param>
    /// <param name="untaken">Why a command could not take it back; null where it did not try, or took it.</param>
    /// <param name="stateless">Whether the run holds no state, as one read of it showed it whole.</param>
    public static string Stays(string what, string stopFile, bool? live, string? untaken, bool stateless = false)
        => AsksNoSession(live, stateless)
            ? (live is null ? $"{what} stays asked, and the engine takes it at its poll; where it has left, it asks nothing of any session" : $"{what} stays in '{stopFile}', and asks nothing of any session")
                + (untaken is null ? string.Empty : $": {ReportText.Sentence(untaken)}")
            : (live switch
                {
                    true => $"{what} stays asked, and the engine takes it at its poll",
                    false => $"{what} stays asked, and the run's next session takes it as it begins",
                    null => $"{what} stays asked, and the engine takes it at its poll, or the run's next session as it begins",
                })
                + (untaken is null ? string.Empty : $"; {Refused(stopFile, untaken)}");

    /// <summary>
    /// Whether what stays in <c>stop.json</c> asks nothing of any session: the run holds no state
    /// (<paramref name="stateless"/>), which no session takes up, and its engine is not known to live - one that lives takes
    /// it at its poll, whatever the run holds yet.
    /// </summary>
    /// <param name="live">Whether the run's engine lives; null where it could not be told.</param>
    /// <param name="stateless">Whether the run holds no state, as one read of it showed it whole.</param>
    public static bool AsksNoSession(bool? live, bool stateless) => stateless && live != true;

    /// <summary>
    /// What a command that asked <paramref name="asked"/> finds in <c>stop.json</c> where the file keeps it joined with another
    /// asker's (<see cref="FlowStopFile.Keeps"/>), which the command leaves there - save its own part, over a run that holds no
    /// state: joined with one of its kind, or with a stop
    /// that ends its pause - said without an order of the asks, which the file does not keep - staying asked as
    /// <see cref="Stays"/> says. Where the file does not keep it, the request is in the file no more: where it went is the
    /// run's state's to say, and what the file holds was asked since (<see cref="AskedSince"/>).
    /// </summary>
    /// <param name="asked">The request the command asked.</param>
    /// <param name="found">What <c>stop.json</c> holds, which keeps it.</param>
    /// <param name="stopFile">Where it is asked.</param>
    /// <param name="live">Whether the run's engine lives; null where it could not be told.</param>
    /// <param name="stateless">Whether the run holds no state, as one read of it showed it whole (<see cref="Stays"/>).</param>
    /// <exception cref="ArgumentException"><paramref name="found"/> does not keep <paramref name="asked"/>.</exception>
    public static string Kept(FlowStopFile asked, FlowStopFile found, string stopFile, bool? live, bool stateless = false)
    {
        ArgumentNullException.ThrowIfNull(asked);
        ArgumentNullException.ThrowIfNull(found);

        return !found.Keeps(asked)
            ? throw new ArgumentException("A request stop.json does not keep is said where it went, by the run's state.", nameof(found))
            : Stays(JoinedAs(found, asked), stopFile, live, untaken: null, stateless);
    }

    /// <summary>
    /// What <c>stop.json</c> holds where the request a command asked is in it no more (<see cref="FlowStopFile.Keeps"/>): one
    /// asked since, staying asked as <see cref="Stays"/> says - said after where the command's own went.
    /// </summary>
    /// <param name="found">What <c>stop.json</c> holds.</param>
    /// <param name="stopFile">Where it is asked.</param>
    /// <param name="live">Whether the run's engine lives; null where it could not be told.</param>
    /// <param name="stateless">Whether the run holds no state, as one read of it showed it whole (<see cref="Stays"/>).</param>
    public static string AskedSince(FlowStopFile found, string stopFile, bool? live, bool stateless = false)
    {
        ArgumentNullException.ThrowIfNull(found);
        return Stays($"{found.What} asked since", stopFile, live, untaken: null, stateless);
    }

    /// <summary>
    /// What a request written into <c>stop.json</c> made of the one asked there before (<see cref="FlowStopFile.With"/>),
    /// said by its asker: joined to one of its kind, asked over a pause it ends with, or kept under a stop that stands.
    /// </summary>
    /// <param name="asked">The request written.</param>
    /// <param name="before">The request asked there before.</param>
    public static string Joined(FlowStopFile asked, FlowStopFile before)
    {
        ArgumentNullException.ThrowIfNull(asked);
        ArgumentNullException.ThrowIfNull(before);

        return asked.Stop is not null
            ? before.Stop is not null ? "a stop asked before stays asked, and this one joins it" : "it is asked over the pause asked before, which ends with it"
            : before.Stop is not null ? "a stop asked before stays asked, and the engine stops where it stands: no pause is kept beside it"
            : "the pause asked before stays asked, and this one joins it" + (asked.Pause!.All && !before.Pause!.All ? ", stopping the machine steps too" : string.Empty);
    }

    /// <summary>
    /// A request handed on in the run's state to the session that holds the run now: its engine takes it up as its start
    /// begins, and stands on it from then until that start ends - or, taken by its poll, carries it out - for as long as the
    /// state says it handed.
    /// </summary>
    /// <param name="what">The request, as the line names it.</param>
    /// <param name="holder">The process of the session it was handed to, as a line names it.</param>
    /// <param name="polled">Whether the engine's poll took it while its session ran, rather than its claim (<see cref="FlowHanded.Polled"/>).</param>
    /// <param name="stoodOn">Whether the session's start stands on it already (<see cref="FlowHanded.StoodOn"/>).</param>
    public static string Held(string what, string holder, bool polled, bool stoodOn = false)
        => polled ? $"{what} was taken by the engine of {holder} at its poll, which carries it out"
            : $"{what} was handed to the session of {holder} as it claimed the run, and its engine {(stoodOn ? "stands on it, acting on it once its start ends" : "takes it up as its start begins")}";

    /// <summary>
    /// A request handed on in the run's state to a session that ended - let go, refused at its start, or gone - before its
    /// engine acted on it, handed by its claim or taken by its poll: it stays asked, and the run's next session takes it up as
    /// it begins - or, where the state that held it is gone and the session's letting go asked it in <c>stop.json</c> again
    /// (<see cref="FlowRunOwner.Release"/>), a wait on it takes it back, for no session takes up a run that holds no state.
    /// </summary>
    /// <param name="what">The request, as the line names it.</param>
    /// <param name="holder">The process of the session it was handed to, as a line names it.</param>
    /// <param name="polled">Whether the engine's poll took it while its session ran, rather than its claim (<see cref="FlowHanded.Polled"/>).</param>
    /// <param name="stateless">Whether the run holds no state, so no session takes it up.</param>
    public static string Left(string what, string holder, bool polled, bool stateless = false)
        => (polled ? $"{what} was taken by the engine of {holder} at its poll, which ended before it acted on it" : $"{what} was handed to the session of {holder}, which ended before its engine acted on it")
            + (stateless ? $": it stays asked, and {NoSessionTakesItUp}" : ": it stays asked, and the run's next session takes it up as it begins");

    /// <summary>
    /// A request the engine's poll took into the run's state, whose file <c>stop.json</c> could not lose it: the state names
    /// the copy the file holds (<see cref="FlowHanded.Unremoved"/>, or the copy of one acted on or closed,
    /// <see cref="FlowState.Acted"/>), so the next poll - or, where no session follows, the run's next claim, or
    /// <c>stop-orchestrator --now</c> - removes it as the same request, never taking it a second time; a command that only
    /// looks at it says it as that request, and removes nothing.
    /// </summary>
    /// <param name="what">Who asked it: the run's engine, named by its run, or the engine as its session ended.</param>
    /// <param name="stopFile">The run's <c>stop.json</c>.</param>
    /// <param name="why">The removal's failure.</param>
    public static string Unremoved(string what, string stopFile, string why)
        => $"what was asked of {what} through '{stopFile}' was taken into the run's state, but the file could not lose it: {ReportText.Sentence(why).TrimEnd('.')}; the state names the copy the file holds, so the next poll - or, where no session follows, the run's next claim, or stop-orchestrator --now - removes it, never taking it a second time";

    /// <summary>
    /// The run's state, which could not be written as the session's last poll removed from <c>stop.json</c> the copy of a
    /// request it names: it names that copy still, which asks nothing - whatever the file holds anew is a request of its own,
    /// by its identity (<see cref="FlowStopFile.Within"/>) - until the run's next claim, which finds the file without it,
    /// drops it (<see cref="FlowState.Seen"/>).
    /// </summary>
    /// <param name="what">The request, as the line names it.</param>
    /// <param name="flowFile">The run's state.</param>
    /// <param name="stopFile">The run's <c>stop.json</c>.</param>
    /// <param name="why">The write's failure.</param>
    public static string CopyNamed(string what, string flowFile, string stopFile, string why)
        => $"'{flowFile}' could not lose the copy of {what} it names, which '{stopFile}' has lost: {ReportText.Sentence(why).TrimEnd('.')}; it names it still, which asks nothing - whatever the file holds anew is asked anew - and the run's next claim drops it";

    /// <summary>
    /// The run's state, which a session's records wrote over the state as it stood (<see cref="OrchestrationStore.WriteFlowChange"/>)
    /// where that did not read: written as the session holds it, so what another command recorded there since the session
    /// last wrote it - a request closed or taken back - is not kept in it.
    /// </summary>
    /// <param name="flowFile">The run's state.</param>
    /// <param name="unread">Why the state as it stood did not read, in words that follow "for".</param>
    public static string HistoryUnread(string flowFile, string unread)
        => $"'{flowFile}' was written as the session holds the run's state, for {unread.TrimEnd('.')}; a request another command closed or took back there since the session last wrote it is not kept";

    /// <summary>
    /// What the session's last poll could not take of what <c>stop.json</c> asks: for a failure no place made - the file's
    /// read, or the run's state that could not be read or written to take it - said in that failure's own words, then what
    /// holds of the request as one look shows it (<paramref name="look"/>), never as a refusal of <c>stop.json</c> the take
    /// did not meet, and the failure's words said once: where the look met the same failure, its line says them
    /// (<see cref="Unsaid"/>), and where the look found nothing asked, the failure alone (<see cref="FlowStopLook.Nothing"/>);
    /// for a place the walk could not see past, which stops the poll, that it and what was handed to
    /// the engine stay for the run's next session.
    /// </summary>
    /// <param name="why">The failure's own words, as it was raised; null where a place stopped the take, which the session says after its end.</param>
    /// <param name="look">What holds of the request as the look shows it; null where a place stopped the take.</param>
    public static string UntakenAsTheSessionEnded(string? why, FlowStopLook? look)
        => why is null || look is null
            ? "what was asked of the engine as its session ended could not be taken - a place the walk could not see past stopped it; it, and what was handed to the engine, stay for the next session of the run"
            : look.Nothing ? $"what was asked of the engine as its session ended could not be taken: {ReportText.Sentence(why)}"
            : Unsaid(why, look)
                ? $"what was asked of the engine as its session ended could not be taken: {ReportText.Sentence(why).TrimEnd('.')}; {look.Explained}"
                : $"what was asked of the engine as its session ended could not be taken: {look.Explained}";

    /// <summary>
    /// A request the session's last poll took once the session had ended, weighed against that end
    /// (<see cref="FlowTake.How"/>): closed by the run's done end (<see cref="Closed"/>), or acted on by an end that serves it.
    /// </summary>
    /// <param name="take">What the poll took, and what it made of it - never one handed on.</param>
    public static string AtTheEnd(FlowTake take)
    {
        ArgumentNullException.ThrowIfNull(take);

        return take.How switch
        {
            FlowTaken.Closed => Closed(take.Asked),
            FlowTaken.Served => $"{take.Asked.What} asked as the session ended was taken, and the session's end had acted on it already: the run ended {(take.Asked.Stop is null && take.Paused ? "paused" : "stopped")}",
            _ => throw new ArgumentException("A request handed on is said by what the engine stands on.", nameof(take)),
        };
    }

    /// <summary>
    /// A pause or a stop asked after the run's last step - handed on, taken by the last poll, or found in <c>stop.json</c> once
    /// the run ended done - closed by that end (<see cref="FlowState.Closed"/>): taken out, never handed to a session.
    /// </summary>
    /// <param name="asked">What was asked, joined where more than one was.</param>
    public static string Closed(FlowStopFile asked)
    {
        ArgumentNullException.ThrowIfNull(asked);
        return $"{asked.What} was asked after the run's last step; the run ended done, so there was nothing left to {(asked.Stop is null ? "pause" : "stop")}";
    }

    /// <summary>
    /// A request a session that ended left handed on in the run's state - by its claim, or taken by its poll - taken up by this
    /// session's claim, whose engine stands on it as its start begins; where the claim joined it with one asked since in
    /// <c>stop.json</c> (<see cref="FlowStopFile.With"/>), the request it hands on named first, then what became of each, in
    /// the words its asker is told (<see cref="Joined"/>).
    /// </summary>
    /// <param name="left">The request the session that ended left, as the state held it.</param>
    /// <param name="holder">The process of the session that left it, as a line names it.</param>
    /// <param name="since">The request asked since in <c>stop.json</c> that the claim joined with it; null where none was.</param>
    public static string TakenUp(FlowHanded left, string holder, FlowStopFile? since)
    {
        ArgumentNullException.ThrowIfNull(left);

        var how = left.Polled == true
            ? $"taken by the engine of {holder} at its poll, which ended before it acted on it"
            : $"handed to the session of {holder}, which ended before its engine acted on it";

        return since is null
            ? $"{left.Asked.What} asked of the run before, {how}, is taken up by this session"
            : $"{left.Asked.With(since).What} is taken up by this session: {left.Asked.What} asked of the run before, {how}, joined by {since.What} asked since - {Joined(since, left.Asked)}";
    }

    /// <summary>
    /// A request asked of an engine <c>--now</c> ended, taken back with it: one <c>stop.json</c> held, or one handed to its
    /// session in the run's state - by its claim, or taken by its poll - which it never acted on.
    /// </summary>
    /// <param name="what">The request, as the line names it.</param>
    /// <param name="polled">Whether the engine's poll took it (<see cref="FlowHanded.Polled"/>), rather than its session's claim; null for one <c>stop.json</c> held.</param>
    public static string TakenBackWith(string what, bool? polled)
        => polled switch
        {
            null => $"{what} asked of it before was taken back with it",
            true => $"{what} its poll took, which it never acted on, was taken back with it",
            false => $"{what} handed to its session as it claimed the run, which it never acted on, was taken back with it",
        };

    /// <summary>
    /// A request <c>stop-orchestrator --now</c> took back with the engine it ended, as the run's state records it
    /// (<see cref="FlowState.TakenBack"/>), said to a command that looks at it.
    /// </summary>
    /// <param name="what">The request, as the line names it.</param>
    public static string TakenBackNow(string what) => $"{what} was taken back by stop-orchestrator --now, with the engine it ended";

    /// <summary>
    /// What <c>stop-orchestrator --now</c> says first where it could take back nothing of what was asked of the engine it
    /// ended: why, as one line - what a look then found <c>stop.json</c> holds, where the file failed it, or the run's state's
    /// own failure, in its own words - the one wording of either.
    /// </summary>
    /// <param name="why">What the look found, or the state's failure, in its own words.</param>
    public static string NotTakenBackNow(string why) => $"what was asked of it before could not be taken back: {why}";

    /// <summary>
    /// What an answer says of what holds where its take-back could not take <c>stop.json</c> (<paramref name="lines"/>), with
    /// the file's own failure that kept it (<paramref name="untaken"/>) said once: after them, where the words of the look the
    /// answer says - among them, or in its first words - do not say it already (<see cref="Unsaid"/>): what stays asked there,
    /// or the copy still held, says it (<see cref="Stays"/>, <see cref="Copied"/>, <see cref="StillHeld"/>); the request kept,
    /// handed on, closed or taken does not. A wait whose engine left and <c>stop-orchestrator --now</c> alike read it.
    /// </summary>
    /// <param name="lines">What the answer says of what holds beneath its first words.</param>
    /// <param name="untaken">Why the take-back could not take <c>stop.json</c> - the file's own failure, as it was raised; null where none kept it.</param>
    /// <param name="look">The look whose words the answer says.</param>
    public static IReadOnlyList<string> SaidOnce(IReadOnlyList<string> lines, string? untaken, FlowStopLook look)
    {
        ArgumentNullException.ThrowIfNull(lines);
        ArgumentNullException.ThrowIfNull(look);
        return untaken is not null && Unsaid(untaken, look) ? [.. lines, ReportText.Sentence(untaken)] : lines;
    }

    /// <summary>
    /// Whether an answer that says <paramref name="look"/>'s words has <paramref name="failure"/> still to say: the one rule
    /// of a failure said once, read from the failure those words say (<see cref="FlowStopLook.Says"/>), compared with it whole
    /// as each was raised - never searched for in a sentence.
    /// </summary>
    private static bool Unsaid(string failure, FlowStopLook look) => look.Says != failure;

    /// <summary>
    /// Why <c>stop-orchestrator --now</c> took back nothing of what <c>stop.json</c> asked of the engine it ended where the run
    /// holds no state yet (<see cref="FlowEndedNow.Before"/> null, read whole): nothing could record it taken back, so it stays in the file
    /// as asked, and each asker's wait on it takes its own part back once it sees the engine gone
    /// (<see cref="OrchestrationStore.TakeBackStopFile"/>) - the run holding no state said once, by the line that says no
    /// session goes on with it (<see cref="NoSessionGoesOn"/>).
    /// </summary>
    /// <param name="asked">What <c>stop.json</c> holds.</param>
    /// <param name="stopFile">Where it is asked.</param>
    public static string Unrecorded(FlowStopFile asked, string stopFile)
    {
        ArgumentNullException.ThrowIfNull(asked);
        return $"nothing could record it taken back; {asked.What} stays in '{stopFile}', each asker's wait on it taking its own part back once it sees the engine gone";
    }

    /// <summary>
    /// What <c>stop-orchestrator --now</c> says of who goes on with a run that holds no state yet - its engine ended before it
    /// wrote one: none, for no session takes up such a run - a claim leaves what is asked of it, and a resume refuses it. The
    /// one sentence of the run holding no state in the answer, which no other line of it says again; a cancelled wait's, and
    /// one's that could not read how the run stands, say it after what the request asks of no session
    /// (<see cref="FlowStopLook.Explained"/>).
    /// </summary>
    public const string NoSessionGoesOn = "the run holds no state yet, so no session goes on with it";

    /// <summary>
    /// What becomes of a request that stays asked of a run that holds no state, its engine gone: no session takes such a run
    /// up - a claim leaves what is asked of it, and a resume refuses the run - so a wait on it takes it back
    /// (<see cref="Left"/>).
    /// </summary>
    private const string NoSessionTakesItUp = "no session takes up a run that holds no state: a wait on it whose engine left takes it back";

    /// <summary>
    /// A request <c>stop.json</c> still held that asks nothing of any engine any more, as the run's state records it
    /// (<paramref name="kind"/>, <see cref="FlowState.Weigh"/>) - one closed by the run's done end, one taken back by
    /// <c>stop-orchestrator --now</c>, or the copy of one the run's engine acted on - removed there by whoever found it, never
    /// taken a second time.
    /// </summary>
    /// <param name="asked">What the file held.</param>
    /// <param name="kind">What the run's state records of it: <see cref="FlowAskedFate.Closed"/>, <see cref="FlowAskedFate.EndedNow"/> or <see cref="FlowAskedFate.Acted"/>.</param>
    /// <param name="stopFile">The run's <c>stop.json</c>.</param>
    /// <exception cref="ArgumentException"><paramref name="kind"/> is none of them: a request that stands is never removed as a copy.</exception>
    public static string Over(FlowStopFile asked, FlowAskedFate kind, string stopFile)
    {
        ArgumentNullException.ThrowIfNull(asked);

        return kind switch
        {
            FlowAskedFate.Closed => $"{Closed(asked)}: it is removed from '{stopFile}'",
            FlowAskedFate.EndedNow => $"{TakenBackNow(asked.What)}, and was still in '{stopFile}': it is removed there, never taken a second time",
            FlowAskedFate.Acted => $"{asked.What}, which the run's engine acted on already, was still in '{stopFile}': it is removed there, never taken a second time",
            _ => throw new ArgumentException("Only a request closed, taken back by --now or acted on asks nothing, and is removed as a copy.", nameof(kind)),
        };
    }

    /// <summary>
    /// What an answer whose first words say what became of the command's own request (<see cref="Gone"/>) adds where its
    /// take-back removed that request's own copy from <c>stop.json</c> (<paramref name="kind"/>): the copy of one the run's
    /// engine acted on, which those words say only taken, said acted on and removed (<see cref="Over"/>); the copy of one
    /// <c>stop-orchestrator --now</c> took back, or one the state closed before - a done end's poll whose removal of the file
    /// failed - said removed, never its fate a second time. Null only where this take-back closed it itself
    /// (<paramref name="closedHere"/>): its fate says nothing was left to pause or stop, and the take-back that closes it takes
    /// it out of the file - decided by which take-back closed it, never by the kind alone.
    /// </summary>
    /// <param name="mine">The command's own request, the whole of what the file held.</param>
    /// <param name="kind">What the run's state records of it: <see cref="FlowAskedFate.Closed"/>, <see cref="FlowAskedFate.EndedNow"/> or <see cref="FlowAskedFate.Acted"/>.</param>
    /// <param name="stopFile">The run's <c>stop.json</c>.</param>
    /// <param name="closedHere">Whether this take-back closed it, asked anew of a run that ended done (<see cref="FlowStopFound.Closed"/>).</param>
    /// <exception cref="ArgumentException"><paramref name="kind"/> is none of them: a request that stands is never removed as a copy.</exception>
    public static string? OwnCopyRemoved(FlowStopFile mine, FlowAskedFate kind, string stopFile, bool closedHere)
    {
        ArgumentNullException.ThrowIfNull(mine);

        return kind switch
        {
            FlowAskedFate.Closed when closedHere => null,
            FlowAskedFate.Closed or FlowAskedFate.EndedNow => $"its copy was still in '{stopFile}': it is removed there, never taken a second time",
            FlowAskedFate.Acted => Over(mine, kind, stopFile),
            _ => throw new ArgumentException("Only a request closed, taken back by --now or acted on asks nothing, and is removed as a copy.", nameof(kind)),
        };
    }

    /// <summary>
    /// A request a look finds still in <c>stop.json</c> that asks nothing of any engine any more, as the run's state records
    /// it (<paramref name="kind"/>, <see cref="FlowState.Weigh"/>) - one closed by the run's done end, or asked anew of a run
    /// that ended done, which whoever takes it closes; one taken back by <c>stop-orchestrator --now</c>; or the copy of one the
    /// run's engine acted on - which the file could not lose before anyone removed it: never said to stay asked
    /// (<see cref="StillHeld"/>).
    /// </summary>
    /// <param name="asked">What the file holds.</param>
    /// <param name="kind">What the run's state records of it: <see cref="FlowAskedFate.Closed"/>, <see cref="FlowAskedFate.EndedNow"/> or <see cref="FlowAskedFate.Acted"/>.</param>
    /// <param name="stopFile">The run's <c>stop.json</c>.</param>
    /// <param name="untaken">Why a command could not take it out of the file; null where it did not try.</param>
    /// <exception cref="ArgumentException"><paramref name="kind"/> is none of them.</exception>
    public static string Copied(FlowStopFile asked, FlowAskedFate kind, string stopFile, string? untaken)
    {
        ArgumentNullException.ThrowIfNull(asked);

        return kind switch
        {
            FlowAskedFate.Closed => $"{Closed(asked)}; {StillHeld(kind, stopFile, untaken)}",
            FlowAskedFate.EndedNow => $"{TakenBackNow(asked.What)}; {StillHeld(kind, stopFile, untaken)}",
            FlowAskedFate.Acted => $"{asked.What} was taken by the run's engine, which acted on it already; {StillHeld(kind, stopFile, untaken)}",
            _ => throw new ArgumentException("Only a request closed, taken back by --now or acted on asks nothing, and stays in the file as a copy.", nameof(kind)),
        };
    }

    /// <summary>
    /// That <c>stop.json</c> still holds a request that asks nothing (<paramref name="kind"/>), which the next poll, claim or
    /// take-back removes, never taking it a second time - where a command could not take it out (<paramref name="untaken"/>),
    /// what that means for every claim of the run said too, as <see cref="Stays"/> says it: the line beside an answer whose
    /// own words say what became of the request already.
    /// </summary>
    /// <param name="kind">What the run's state records of it: <see cref="FlowAskedFate.Closed"/>, <see cref="FlowAskedFate.EndedNow"/> or <see cref="FlowAskedFate.Acted"/>.</param>
    /// <param name="stopFile">The run's <c>stop.json</c>.</param>
    /// <param name="untaken">Why a command could not take it out of the file; null where it did not try.</param>
    public static string StillHeld(FlowAskedFate kind, string stopFile, string? untaken)
        => $"'{stopFile}' still holds {(kind == FlowAskedFate.Closed ? "it" : "its copy")}, which the next poll, claim or take-back removes, never taking it a second time"
            + (untaken is null ? string.Empty : $"; {Refused(stopFile, untaken)}");

    /// <summary>
    /// A request there that does not read: it stays asked, no engine takes it, and every claim of the run is refused while it
    /// stays so - or, where no session is asked anything by it (<see cref="AsksNoSession(bool?, bool)"/>), it stays in the file, and
    /// no claim is promised for mending it.
    /// </summary>
    /// <param name="what">The request, as the line names it.</param>
    /// <param name="stopFile">Where it is asked.</param>
    /// <param name="why">Why it does not read.</param>
    /// <param name="asksNoSession">Whether it asks nothing of any session.</param>
    public static string Unread(string what, string stopFile, string why, bool asksNoSession = false)
        => asksNoSession ? $"{what} stays in '{stopFile}', which does not read, and asks nothing of any session: {ReportText.Sentence(why)}"
            : $"{what} stays asked, but no engine takes it while '{stopFile}' does not read; {Refused(stopFile, why)}";

    /// <summary>A request whose file a look could not tell of: whether it stays asked is not known, and why, where a failure no place made kept it from being told.</summary>
    /// <param name="what">The request, as the line names it.</param>
    /// <param name="why">
    /// The failure's words; null where a place kept it, or where the command's look at whether the run went met something -
    /// a place, or a failure no place made - so nothing of the run there is read: what kept it is said by the answer after
    /// its own words.
    /// </param>
    public static string Untold(string what, string? why)
        => why is null ? $"whether {what} stays asked could not be told" : $"whether {what} stays asked could not be told: {ReportText.Sentence(why)}";

    /// <summary>A claim refused over a request it could not take: what is asked of the run's engine is never passed over by a session that could not apply it.</summary>
    /// <param name="run">The run's name.</param>
    /// <param name="stopFile">Where the request is asked.</param>
    /// <param name="why">Why it could not be taken.</param>
    public static string NotTaken(string run, string stopFile, string why)
        => $"run '{run}' was not taken: what was asked of its engine before could not be taken from '{stopFile}', and {Refused(stopFile, why)}";

    /// <summary>
    /// A request a claim handed on in the run's state, whose owner it could then not write: no session began, and the request
    /// stays in the state for the run's next claim, which takes it up.
    /// </summary>
    /// <param name="what">The request, as the line names it.</param>
    /// <param name="flowFile">The run's state, which holds it.</param>
    public static string LeftByTheClaim(string what, string flowFile)
        => $"{what} asked of the run is in '{flowFile}', handed on to the claim, which began no session: it stays asked, and the run's next claim takes it up";

    /// <summary>
    /// A claim refused at the removal of <c>stop.json</c> whose mark and hand-on could not be taken back out of the run's
    /// state: the state says the run starting and holds the request as handed to a session that never began, which the next
    /// claim takes up once - the same request <c>stop.json</c> still asks.
    /// </summary>
    /// <param name="what">The request handed, as the line names it.</param>
    /// <param name="stopFile">Where it is asked still.</param>
    /// <param name="why">Why the state could not be given back what it said before the claim.</param>
    public static string NotGivenBack(string what, string stopFile, string why)
        => $"the run's state says it starting and holds {what} as handed to the claim, which never began - the one '{stopFile}' still asks, which the next claim takes up once - for it could not be given back what it said before: {ReportText.Sentence(why)}";

    /// <summary>
    /// A request handed to the session that its engine never acted on, held nowhere that outlives the session as it lets the
    /// run go (<see cref="FlowRunOwner.Release"/>): the run's state, which held it handed on, is not there, and
    /// <c>stop.json</c>, the one place left to ask it in, could not take it.
    /// </summary>
    /// <param name="what">The request, as the line names it.</param>
    /// <param name="stopFile">The run's <c>stop.json</c>.</param>
    /// <param name="flowFile">The run's <c>flow.json</c>.</param>
    /// <param name="why">The failure's own words; null where what kept it is raised, as a place the walk could not see past is, and said as the session ends.</param>
    public static string Lost(string what, string stopFile, string flowFile, string? why)
        => $"{what} handed to the session, which its engine never acted on, is lost and must be asked again: '{flowFile}', which held it, is not there, and '{stopFile}' could not take it{(why is null ? string.Empty : $": {ReportText.Sentence(why).TrimEnd('.')}")}";

    /// <summary>
    /// A request whose run was deleted as the command that asked it, or looks at what was asked, went on
    /// (<see cref="OrchestrationStore.Gone"/>): it went with the run's directory, so it stays asked of nothing.
    /// </summary>
    /// <param name="run">The run's name.</param>
    /// <param name="what">The request, as the line names it; null where the command asked none.</param>
    public static string WentWith(string run, string? what)
        => $"run '{run}' was deleted, and {what ?? "what was"} asked of it went with it";

    /// <summary>What a request that cannot be taken means for the run, and what to do.</summary>
    private static string Refused(string stopFile, string why)
        => $"every claim of the run is refused while '{stopFile}' cannot be taken - mending or removing it lets the run be claimed again: {ReportText.Sentence(why)}";
}

/// <summary>
/// Which of the two asks that end a session out of turn is meant: what <c>stop.json</c> asks of the engine, and what a
/// session's start stands on of what is asked of it (<see cref="FlowCoordinator.AskedOfTheNextStart"/>). Its name, lower
/// case, is the word a session's line says it by.
/// </summary>
internal enum FlowAsked
{
    /// <summary>The safe pause (<see cref="FlowCoordinator.RequestPause"/>).</summary>
    Pause,

    /// <summary>The hard stop (<see cref="FlowCoordinator.RequestStop"/>), the answer <c>abort</c>'s among them: no pause is kept beside it.</summary>
    Stop,
}

/// <summary>
/// One answer on its way to an engine that is running the run, in <c>inbox.json</c>: weighed by the engine, what became
/// of it written into <c>questions.jsonl</c> under its id - the answer taken, or its refusal - and removed from the inbox
/// by its id once it has been - so two answers handed in the same second are two entries, each removed alone, and an
/// entry the run's records hold is only removed by a session that finds it still there, never weighed again.
/// </summary>
/// <param name="Id">What tells this entry from every other the inbox ever held: given by the command that handed it over.</param>
/// <param name="Question">The question's id.</param>
/// <param name="Answer">The answer, spelled as the question's options spell it.</param>
/// <param name="At">The moment the command took it.</param>
/// <param name="Text">The text given with the answer, where it takes one.</param>
/// <param name="Again">Whether it changes the last answer a person gave.</param>
public sealed record FlowInboxAnswer(
    string Id,
    string Question,
    string Answer,
    [property: JsonConverter(typeof(FlowTimeConverter))] DateTimeOffset At,
    string? Text = null,
    bool Again = false)
{
    /// <summary>A new entry's id: random, so two commands handing answers at once can never give one id twice.</summary>
    public static string NewId() => Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture);

    /// <summary>What is wrong with this entry; null when nothing is.</summary>
    public string? Problem()
        => string.IsNullOrWhiteSpace(Id) ? "it names no id"
            : !FlowQuestionIds.IsWellFormed(Question) ? $"'{Question}' is not a question's id"
            : string.IsNullOrWhiteSpace(Answer) ? "its answer is empty"
            : null;
}

/// <summary>
/// One amendment of the request on its way to an engine that is running the run, in <c>inbox.json</c>: taken by the
/// engine as <c>amend-orchestrator-request</c> takes one given while no engine runs - weighed against the same gates,
/// and what became of it written into <c>updates.jsonl</c> - and removed from the inbox by its id once it has been.
/// </summary>
/// <param name="Id">What tells this entry from every other the inbox ever held: given by the command that handed it over.</param>
/// <param name="Text">The amendment, in the person's words: it adds to the request, corrects it or narrows it.</param>
/// <param name="At">The moment the command took it: the moment its run's answers are held to, if one changes while it waits.</param>
/// <param name="Through">How the person gave it: <c>amend-orchestrator-request</c> or <c>front-end</c>.</param>
/// <param name="Disagreement">The work item it disagrees with, where it is said of one; null where it is said of the whole request.</param>
public sealed record FlowInboxAmendment(
    string Id,
    string Text,
    [property: JsonConverter(typeof(FlowTimeConverter))] DateTimeOffset At,
    string? Through = null,
    FlowDisagreement? Disagreement = null)
{
    /// <summary>A new entry's id: random, so two commands handing changes at once can never give one id twice.</summary>
    public static string NewId() => Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture);

    /// <summary>What is wrong with this entry; null when nothing is.</summary>
    public string? Problem()
        => string.IsNullOrWhiteSpace(Id) ? "it names no id"
            : string.IsNullOrWhiteSpace(Text) ? "its amendment is empty"
            : Disagreement?.Problem();
}

/// <summary>
/// <c>inbox.json</c>: what a person gave from another terminal while the engine runs - here an answer, a changed
/// answer and an amendment being theirs to carry - written under the store's lock, read as <c>stop.json</c> is, and
/// emptied of each thing once the engine has written it where it belongs. What a session ends without taking stays for
/// the next session of the run, which takes it before anything else runs.
/// </summary>
/// <param name="Schema">The file's schema, 1.</param>
/// <param name="Answers">The answers on their way to the engine, in the order given.</param>
/// <param name="Amendments">The amendments of the request on their way to the engine, in the order given.</param>
public sealed record FlowInboxFile(int Schema, IReadOnlyList<FlowInboxAnswer> Answers, IReadOnlyList<FlowInboxAmendment>? Amendments = null)
{
    /// <summary>What is wrong with this file; null when nothing is.</summary>
    public string? Problem()
        => new SchemaAlone(Schema).Problem(1)
            ?? (Answers.Any(answer => answer.Problem() is { } problem) ? $"its answer '{Answers.First(answer => answer.Problem() is not null).Question}': {Answers.First(answer => answer.Problem() is not null).Problem()}"
            : (Amendments ?? []).Any(amendment => amendment.Problem() is { } problem) ? $"its amendment: {(Amendments ?? []).First(amendment => amendment.Problem() is not null).Problem()}"
            : Answers.GroupBy(answer => answer.Id, StringComparer.Ordinal).Any(group => group.Count() > 1) ? "one id holds two answers"
            : (Amendments ?? []).GroupBy(amendment => amendment.Id, StringComparer.Ordinal).Any(group => group.Count() > 1) ? "one id holds two amendments"
            : null);

    /// <summary>
    /// This inbox with each answer a release up to 0.7.2 handed over and no session took said as this release says it: a word
    /// its question's kind takes otherwise now (<see cref="FlowQuestions.NowSaid"/>), and the text for an agent, which is the
    /// person's own idea. This release hands over no such word: the command refuses it first.
    /// </summary>
    /// <param name="kindOf">The kind of a question, by its id: asked only where an answer may be said otherwise now.</param>
    internal FlowInboxFile InTheWordsOfNow(Func<string?, string?> kindOf)
        => Answers.Any(Renamed)
            ? this with { Answers = [.. Answers.Select(answer => Renamed(answer) && kindOf(answer.Question) is { } kind ? answer with { Answer = Now(kind, answer.Answer) } : answer)] }
            : this;

    private static bool Renamed(FlowInboxAnswer answer) => answer.Answer == FlowQuestions.Answer || FlowQuestions.MayBeRenamed(answer.Answer);

    private static string Now(string kind, string answer)
        => (kind, answer) is ("ask", FlowQuestions.Answer) ? FlowQuestions.Idea : FlowQuestions.NowSaid(kind, answer);
}

/// <summary>What became of an answer handed over to the run (<see cref="FlowCoordinator.AnswerHandedOver"/>).</summary>
public enum FlowHandedOver
{
    /// <summary>The run took it: written into <c>questions.jsonl</c>, under its inbox entry's id where one handed it over, and carried out.</summary>
    Taken,

    /// <summary>The run did not take it: the refusal written into <c>questions.jsonl</c> under its inbox entry's id where one handed it over, and told as an <c>answer</c> event naming why.</summary>
    Refused,

    /// <summary>The run's records already hold what it did with the inbox entry it came under - taken or refused before - so it was not weighed again, and nothing was written.</summary>
    RecordedAlready,
}

/// <summary>
/// What became of an answer or an amendment handed over, as the session that weighed it settles it - with why it was not
/// taken where it was refused, kept with the settling, so whoever handed it over says the run's why however long after it
/// was weighed: an answer that waited for the advice a session's start seeks among them (<see cref="FlowCoordinator.WeighHandedOver"/>).
/// </summary>
/// <param name="How">What became of it.</param>
/// <param name="Problem">Why it was not taken, where it was refused; null otherwise.</param>
public sealed record FlowWeighed(FlowHandedOver How, string? Problem = null);
