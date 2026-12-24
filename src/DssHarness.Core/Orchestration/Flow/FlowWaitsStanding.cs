using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// The class of a step that has not started, which what holds a whole class of the run's steps holds as one: the resume,
/// the always phase, an issue's work beside it, the stop (<see cref="FlowClassHolds.WordOf"/>). A step's class follows from
/// what it is alone - whether it runs in the always phase (<see cref="FlowScope.Always"/>) and whether it reasons - so the
/// engine and a reader of the run's records each tell it the same way (<see cref="FlowWaitClasses.Of"/>).
/// </summary>
internal enum FlowWaitClass
{
    /// <summary>A step that runs before the always phase.</summary>
    Ordinary,

    /// <summary>An always step that does not reason: one that goes on in a pause's always phase.</summary>
    Always,

    /// <summary>An always step that reasons: one a pause holds as it holds an ordinary one.</summary>
    AlwaysReason,
}

/// <summary>The one reading of a step's class (<see cref="FlowWaitClass"/>), and the names a run's records give the classes.</summary>
internal static class FlowWaitClasses
{
    /// <summary>Every class, in the order a record says them.</summary>
    public static IReadOnlyList<FlowWaitClass> All { get; } = [FlowWaitClass.Ordinary, FlowWaitClass.Always, FlowWaitClass.AlwaysReason];

    /// <summary>The class of a step that runs in the always phase where <paramref name="always"/> says so, of type <paramref name="type"/>.</summary>
    /// <param name="always">Whether the step runs in the always phase: it says <c>always</c>, or a group around it does.</param>
    /// <param name="type">The step's type.</param>
    public static FlowWaitClass Of(bool always, string? type)
        => !always ? FlowWaitClass.Ordinary : string.Equals(type, "reason", StringComparison.Ordinal) ? FlowWaitClass.AlwaysReason : FlowWaitClass.Always;

    /// <summary>The name a record gives <paramref name="kind"/>.</summary>
    /// <param name="kind">A class.</param>
    public static string NameOf(FlowWaitClass kind) => kind switch
    {
        FlowWaitClass.Ordinary => "ordinary",
        FlowWaitClass.Always => "always",
        _ => "alwaysReason",
    };

    /// <summary>The class a record names <paramref name="name"/>; null where it names none.</summary>
    /// <param name="name">What the record says.</param>
    public static FlowWaitClass? Named(string? name) => name switch
    {
        "ordinary" => FlowWaitClass.Ordinary,
        "always" => FlowWaitClass.Always,
        "alwaysReason" => FlowWaitClass.AlwaysReason,
        _ => null,
    };
}

/// <summary>
/// What holds whole classes of the run's steps as one look reads it, and the one owner of the word each class is held on
/// (<see cref="WordOf"/>): the engine asks it of a step's class as it asks what holds the step, and says what it answers for
/// each class once in the run's records, never once for each step it holds.
/// </summary>
/// <param name="HardStop">Whether a hard stop was asked.</param>
/// <param name="Pausing">Whether a pause is under way.</param>
/// <param name="AlwaysPhase">Whether the always phase has begun.</param>
/// <param name="Stopping">Whether a failure is ending the run.</param>
/// <param name="IssueWork">Whether work on the run's issues goes on that the always steps wait for.</param>
internal readonly record struct FlowClassHolds(bool HardStop, bool Pausing, bool AlwaysPhase, bool Stopping, bool IssueWork)
{
    /// <summary>
    /// What holds every step of <paramref name="kind"/> that has not started, before any cause of its own is asked: a hard stop
    /// or a pause under way, which in a pause's always phase lets the always steps that do not reason start (the resume); an
    /// always step before the always phase (the always phase) or while an issue's triage or fix works beside it (an issue's
    /// work); an ordinary step while a failure ends the run (the stop). Null where nothing holds the class.
    /// </summary>
    /// <param name="kind">The class.</param>
    public string? WordOf(FlowWaitClass kind)
        => HardStop || Pausing && (!AlwaysPhase || kind != FlowWaitClass.Always) ? FlowWaits.Resume
            : kind != FlowWaitClass.Ordinary && !AlwaysPhase ? FlowWaits.Always
            : kind != FlowWaitClass.Ordinary && IssueWork ? FlowWaits.IssueWork
            : Stopping && kind == FlowWaitClass.Ordinary ? FlowWaits.Stop
            : null;
}

/// <summary>
/// The hold of a plan update being planned, as it holds the run's steps: every step outside what it covers waits on it
/// (<see cref="Covers"/>), in the words <paramref name="Word"/> says. The one owner of what a hold covers, which the engine
/// asks of a scope it may start a step in and a reader of the run's records asks of each step's scope.
/// </summary>
/// <param name="Scope">The id of the scope the update is planned in: the empty string for the run's top.</param>
/// <param name="Loop">Where that scope is an iteration or an item of a loop, the loop's own visit, every iteration and item of which the hold covers too; null where it is none.</param>
/// <param name="Word">What a step the hold holds waits on (<see cref="FlowWaits.Hold"/>).</param>
internal sealed record FlowWaitHold(string Scope, string? Loop, string Word)
{
    /// <summary>
    /// Whether the hold covers the scope <paramref name="scope"/> itself, as <paramref name="ids"/> holds it: the scope the
    /// update is planned in, or another iteration or item of that scope's loop, which plans the update as a whole.
    /// </summary>
    /// <param name="scope">A scope's id: the empty string for the run's top.</param>
    /// <param name="ids">The run's instances.</param>
    public bool Holds(string scope, FlowInstanceTree ids)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(ids);

        return string.Equals(scope, Scope, StringComparison.Ordinal)
            || Loop is { } loop && scope.Length > 0 && string.Equals(ids.LoopOf(scope), loop, StringComparison.Ordinal);
    }

    /// <summary>
    /// Whether the hold covers the step <paramref name="instance"/>: the scope it stands in (<see cref="Covers"/>), or, for a
    /// take-in the recovery raised for a step it sends back, the scope that step stands in, for the step runs again in it once
    /// the take-in has ended, and the plan the hold is for waits for that.
    /// </summary>
    /// <param name="instance">The step's instance.</param>
    /// <param name="type">Its type.</param>
    /// <param name="raisedBy">What raised it; null for one the schedule draws. A take-in is the one refresh another scope's step raises.</param>
    /// <param name="ids">The run's instances.</param>
    public bool CoversStep(string instance, string? type, string? raisedBy, FlowInstanceTree ids)
    {
        ArgumentNullException.ThrowIfNull(ids);
        return Covers(ids.MemberOf(type == "refresh" && raisedBy is not null ? raisedBy : instance).Scope, ids);
    }

    /// <summary>
    /// Whether the hold covers the scope <paramref name="scope"/> - the run's top (the empty string), a block's visit, a loop's
    /// iteration or item, as <paramref name="ids"/> holds them: one it holds itself (<see cref="Holds"/>), or one that stands
    /// in such a scope at any depth. A step a scope it covers declares is never held by it. Costs the scopes around
    /// <paramref name="scope"/>, never the run's.
    /// </summary>
    /// <param name="scope">A scope's id.</param>
    /// <param name="ids">The run's instances.</param>
    public bool Covers(string scope, FlowInstanceTree ids)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(ids);

        for (var at = scope; ; at = ids.ScopeAround(at))
        {
            Work.Step();

            if (Holds(at, ids))
            {
                return true;
            }

            if (at.Length == 0)
            {
                return false;
            }
        }
    }
}

/// <summary>
/// The tree of its own a step of a queue told per step claims (<see cref="FlowQueueKey.ToldPerStep"/>), and what it claims of
/// it: what tells a reader which place of a tree says the step's word in the place of its queue's - a step that stands past
/// the place where a claim of that kind meets the tree at its turn waits on a claim (<see cref="FlowWaitTurn.OfTree"/>). Its
/// record names it beside the queue it waits in (<see cref="FlowStepRecord.OwnTree"/>), so the run's records say the place of
/// each tree once, never the word of each step that waits on it.
/// </summary>
/// <param name="Tree">
/// The tree's name, as the run's claims name it: its agent's - or, for an agent every visit of a step shares, made yet or
/// not, <c>the agent of</c> and the step's number in the definition, with <c>for</c> and the name of the thread its visit
/// takes within the recovery (<see cref="FlowRecoveryThread.Name"/>).
/// </param>
/// <param name="Claim">What the step claims of it, as <see cref="NameOf"/> spells it: <c>write</c>, <c>run</c> or <c>read</c>.</param>
public sealed record FlowStepOwnTree(string Tree, string Claim)
{
    /// <summary>How the run's records spell <paramref name="kind"/>: its name in camelCase.</summary>
    /// <param name="kind">A kind of claim.</param>
    public static string NameOf(FlowClaimKind kind) => System.Text.Json.JsonNamingPolicy.CamelCase.ConvertName(kind.ToString());

    /// <summary>The tree <paramref name="tree"/> claimed as <paramref name="kind"/> says.</summary>
    /// <param name="tree">The tree's name.</param>
    /// <param name="kind">What is claimed of it.</param>
    public static FlowStepOwnTree Of(string tree, FlowClaimKind kind) => new(tree, NameOf(kind));

    /// <summary>Whether <paramref name="claim"/> spells a kind of claim (<see cref="NameOf"/>).</summary>
    /// <param name="claim">What a record says.</param>
    public static bool Names(string? claim) => Enum.GetValues<FlowClaimKind>().Any(kind => string.Equals(NameOf(kind), claim, StringComparison.Ordinal));

    /// <summary>What is wrong with it; null when nothing is.</summary>
    public string? Problem()
        => string.IsNullOrWhiteSpace(Tree) ? "it names no tree of its own"
            : !Names(Claim) ? $"it claims '{Claim}' of its own tree, and a claim is write, run or read"
            : null;
}

/// <summary>
/// A step that has not started that the admission walk did not decide, as what holds it is told of the run's records: what
/// it waits on is its queue's word, or the quiet, which the records say once for all the steps they hold
/// (<see cref="FlowWaitsStanding.LooseWordOf"/>), and its own record names the queue alone (<see cref="FlowStepRecord.Queue"/>) -
/// and, of a queue told per step, the tree of its own it claims (<see cref="FlowStepRecord.OwnTree"/>), whose place says a
/// claim in the place of its queue's word.
/// </summary>
/// <param name="Queue">The number of the queue it waits in, as the run gave it (<see cref="FlowQueues{T}.NumberOf"/>): 0 for a step asked one by one.</param>
/// <param name="Against">
/// Where it stands in admission's order against another step the run holds, by that one's id: below 0 before it, 0 itself,
/// above 0 after it; null where the run holds no such step, which reads as one it stands after.
/// </param>
/// <param name="Order">Where it stands in admission's order (<see cref="FlowAdmissionOrder"/>): what it is told against a step the run took back by.</param>
/// <param name="Made">
/// The place its record took in the run's records (<see cref="RecordEntries{T}.PlaceOf"/>), which orders it among the steps
/// the run made beside a step taken back that stands alike in admission's order; null for one the records did not hold yet
/// as the session took the run up, made after every step taken back.
/// </param>
/// <param name="Id">Its id.</param>
/// <param name="Own">Of a step of a queue told per step, the tree of its own it claims: the place of that tree says its word (<see cref="FlowWaitTurn.OfTree"/>); null for every other.</param>
internal readonly record struct FlowLooseStep(int Queue, Func<string, int?> Against, FlowAdmissionOrder Order, long? Made, string Id, FlowStepOwnTree? Own = null);

/// <summary>
/// A step the run took back, as it stood as it was (<see cref="FlowWaitsStanding.TookBack"/>): what a turn that named it before
/// then is told by (<see cref="FlowWaitTurn.From"/>), however the run draws a step under its id after.
/// </summary>
/// <param name="Order">Where it stood in admission's order.</param>
/// <param name="Made">The place its record took in the run's records (<see cref="FlowLooseStep.Made"/>).</param>
internal readonly record struct FlowTakenBack(FlowAdmissionOrder Order, long Made);

/// <summary>What one turn of what holds the run's steps as one tells of (<see cref="FlowWaitTurn.Kind"/>).</summary>
internal enum FlowWaitKind
{
    /// <summary>The word of one class (<see cref="FlowWaitTurn.OfClass"/>).</summary>
    Class,

    /// <summary>The hold of a plan update (<see cref="FlowWaitTurn.OfHold"/>).</summary>
    Hold,

    /// <summary>The word of one queue of the steps the admission walk did not decide (<see cref="FlowWaitTurn.OfQueue"/>).</summary>
    Queue,

    /// <summary>The place of one tree past which the steps of a queue told per step that claim it alike wait on a claim (<see cref="FlowWaitTurn.OfTree"/>).</summary>
    Tree,

    /// <summary>The quiet such steps wait for (<see cref="FlowWaitTurn.OfQuiet"/>).</summary>
    Quiet,

    /// <summary>A step the run took back (<see cref="FlowWaitTurn.OfTakenBack"/>).</summary>
    TookBack,

    /// <summary>An admission walk weighed the steps a class's word or the hold let out before it (<see cref="FlowWaitTurn.OfWeighed"/>).</summary>
    Weighed,
}

/// <summary>
/// One turn of what holds the run's steps as one: the word of one class, the hold of a plan update, the word of one queue
/// of the steps the admission walk did not decide, the place of one tree past which such steps that claim it alike wait on a
/// claim in the place of their queue's word (<see cref="Tree"/>), or the quiet they wait for - from <see cref="At"/> on; a walk that weighed
/// what a class's word or the hold had let out before it; or a step the run took back
/// (<see cref="TakenBack"/>), which a turn before it that names it is told by. Made by one factory per kind, which sets its
/// kind once (<see cref="Kind"/>) and what that kind says, never anything another kind says; every reader tells it by
/// its kind.
/// </summary>
internal sealed record FlowWaitTurn
{
    private FlowWaitTurn(FlowWaitKind kind, DateTimeOffset at) => (Kind, At) = (kind, at);

    /// <summary>What it tells of, as its factory set it.</summary>
    public FlowWaitKind Kind { get; }

    /// <summary>When it turned: the moment of the change that said it.</summary>
    public DateTimeOffset At { get; }

    /// <summary>The class whose word turned; null for every other turn.</summary>
    public FlowWaitClass? Class { get; private init; }

    /// <summary>The class's word from then on, or the queue's, or a claim of a tree's where it holds; null where nothing holds a class, or a tree's place holds no step any more.</summary>
    public string? Word { get; private init; }

    /// <summary>The hold from then on, of a hold's turn; null where none holds, and for every other turn.</summary>
    public FlowWaitHold? Hold { get; private init; }

    /// <summary>The queue whose word turned (<see cref="FlowLooseStep.Queue"/>); null for every other turn.</summary>
    public int? Queue { get; private init; }

    /// <summary>Where the quiet turned: whether the steps the walk did not decide wait for it from then on; null for every other turn.</summary>
    public bool? Quiet { get; private init; }

    /// <summary>
    /// Of a queue's turn, the step up to which, itself among them, its steps wait on <see cref="Word"/> - those after it on
    /// a claim, for the claim that opened the queue again holds them; of the quiet's, the step from which, itself among them,
    /// the steps wait for it; of a tree's, the step past which, itself not among them, its steps wait on a claim; of a step
    /// taken back, that step. Null where the turn holds every step it tells of.
    /// </summary>
    public string? From { get; private init; }

    /// <summary>
    /// Of a tree's turn, the tree whose place turned: the steps the admission walk did not decide that wait in a queue told
    /// per step and claim it as their own as <see cref="Claim"/> says (<see cref="FlowLooseStep.Own"/>) wait, past
    /// <see cref="From"/>, on <see cref="Word"/> - a claim the tree or the main tree meets at their turn - in the place of
    /// their queue's word, or on their queue's word where <see cref="Word"/> is null; null for every other turn.
    /// </summary>
    public string? Tree { get; private init; }

    /// <summary>Of a tree's turn, what its steps claim of it (<see cref="FlowStepOwnTree.Claim"/>); null for every other turn.</summary>
    public string? Claim { get; private init; }

    /// <summary>Where it stands among every turn, from 0, as it was taken: what tells the step <see cref="From"/> names from one drawn under its id after the run took it back.</summary>
    public int Index { get; init; }

    /// <summary>Of a step the run took back, the step <see cref="From"/> names: where it stood; null for every other turn.</summary>
    public FlowTakenBack? TakenBack { get; private init; }

    /// <summary>The word of <paramref name="kind"/> turned to <paramref name="word"/> at <paramref name="at"/>; null where nothing holds it.</summary>
    public static FlowWaitTurn OfClass(DateTimeOffset at, FlowWaitClass kind, string? word) => new(FlowWaitKind.Class, at) { Class = kind, Word = word };

    /// <summary>The hold turned to <paramref name="hold"/> at <paramref name="at"/>; null where it was lifted.</summary>
    public static FlowWaitTurn OfHold(DateTimeOffset at, FlowWaitHold? hold) => new(FlowWaitKind.Hold, at) { Hold = hold };

    /// <summary>The word of queue <paramref name="queue"/> turned to <paramref name="word"/> at <paramref name="at"/>, up to the step <paramref name="from"/>, or over all where that is null.</summary>
    public static FlowWaitTurn OfQueue(DateTimeOffset at, int queue, string word, string? from) => new(FlowWaitKind.Queue, at) { Queue = queue, Word = word, From = from };

    /// <summary>
    /// The place of <paramref name="own"/>'s tree turned at <paramref name="at"/>: its steps that claim it so wait on a claim
    /// past the step <paramref name="from"/>, or past none where that is null, where <paramref name="holds"/>; on their queue's
    /// word where it does not.
    /// </summary>
    public static FlowWaitTurn OfTree(DateTimeOffset at, FlowStepOwnTree own, bool holds, string? from)
    {
        ArgumentNullException.ThrowIfNull(own);
        return new(FlowWaitKind.Tree, at) { Tree = own.Tree, Claim = own.Claim, Word = holds ? FlowWaits.Claim : null, From = holds ? from : null };
    }

    /// <summary>Of a tree's turn, the tree and what its steps claim of it; null for every other turn.</summary>
    public FlowStepOwnTree? Own => Tree is { } tree ? new(tree, Claim!) : null;

    /// <summary>The quiet turned at <paramref name="at"/>: held, from the step <paramref name="from"/> or over all where that is null, where <paramref name="quiet"/>.</summary>
    public static FlowWaitTurn OfQuiet(DateTimeOffset at, bool quiet, string? from) => new(FlowWaitKind.Quiet, at) { Quiet = quiet, From = from };

    /// <summary>The step <paramref name="id"/> taken back at <paramref name="at"/>, where <paramref name="gone"/> says it stood.</summary>
    public static FlowWaitTurn OfTakenBack(DateTimeOffset at, string id, FlowTakenBack gone) => new(FlowWaitKind.TookBack, at) { From = id, TakenBack = gone };

    /// <summary>An admission walk, at <paramref name="at"/>, weighed the steps a class's word or the hold let out before it.</summary>
    public static FlowWaitTurn OfWeighed(DateTimeOffset at) => new(FlowWaitKind.Weighed, at);
}

/// <summary>
/// One entry of the <c>waits</c> of a line of a run's step log (<see cref="FlowStepsLine.Waits"/>): the word that holds every
/// step of a class that has not started, the hold of a plan update over every step outside what it covers, the word every
/// step of a queue the admission walk did not decide waits on, or the place of a tree past which such steps that claim it
/// alike wait on a claim in the place of their queue's, or the quiet they wait for - from the line's moment on, or
/// from its own, where it turned at another (a change between two written was never written); a walk that weighed the steps a
/// class's word or the hold had let out, which say till then that none has (<see cref="FlowWaits.NotWeighed"/>); or a step the run took back,
/// as it stood, which a turn before it that names it is read by (<see cref="FlowTakenBack"/>).
/// </summary>
/// <param name="Class">The class whose word it is (<see cref="FlowWaitClasses.NameOf"/>); null for every other entry.</param>
/// <param name="Hold">The hold's entry: the id of the scope the update is planned in (<see cref="FlowWaitHold.Scope"/>) - an instance id, or the empty string for the run's top; null for every other entry.</param>
/// <param name="Loop">The hold's entry, where that scope is one of a loop's: the loop's own visit (<see cref="FlowWaitHold.Loop"/>), an instance id - never beside the run's top, which is no loop's; null otherwise.</param>
/// <param name="Queue">A queue's entry: the queue's number, from 1 (<see cref="FlowStepRecord.Queue"/>); null for every other entry.</param>
/// <param name="Quiet">The quiet's entry: whether the steps the walk did not decide wait for the run to be quiet; null for every other entry.</param>
/// <param name="Tree">A tree's entry: the tree whose place turned (<see cref="FlowWaitTurn.Tree"/>); null for every other entry.</param>
/// <param name="Claim">A tree's entry: what the steps it tells of claim of it (<see cref="FlowStepOwnTree.NameOf"/>); null for every other entry.</param>
/// <param name="On">What every step it holds waits on from then on: one word, or none where nothing holds them any more - and none for the quiet's, whose word is the quiet; a tree's says a claim, or none where its place holds no step any more.</param>
/// <param name="From">A queue's entry, or the quiet's or a tree's where it holds: the id of the step it holds from (<see cref="FlowWaitTurn.From"/>); null where it holds them all.</param>
/// <param name="TookBack">A take-back's entry: the id of the step the run took back; null for every other entry.</param>
/// <param name="Raised">A take-back's entry, where a plan update raised the step's visit: true (<see cref="FlowAdmissionOrder.RaisedByUpdate"/>); null otherwise.</param>
/// <param name="DrawnIn">A take-back's entry, where a pass drew the step: that pass (<see cref="FlowAdmissionOrder.DrawnIn"/>); null otherwise.</param>
/// <param name="Place">A take-back's entry: the number of the step's declared step in the run's definition (<see cref="FlowAdmissionOrder.Place"/>); null for every other entry.</param>
/// <param name="Made">A take-back's entry: the place the step's record took in the run's records (<see cref="FlowTakenBack.Made"/>); null for every other entry.</param>
/// <param name="Weighed">A weighing's entry: true, where an admission walk weighed the steps a class's word or the hold had let out; null for every other entry.</param>
/// <param name="At">When it turned, where that is not the line's own moment; null where it is.</param>
internal sealed record FlowWaitEntry(
    string? Class = null,
    string? Hold = null,
    string? Loop = null,
    int? Queue = null,
    bool? Quiet = null,
    string? Tree = null,
    string? Claim = null,
    IReadOnlyList<string>? On = null,
    string? From = null,
    string? TookBack = null,
    bool? Raised = null,
    long? DrawnIn = null,
    int? Place = null,
    long? Made = null,
    bool? Weighed = null,
    [property: JsonConverter(typeof(FlowMomentConverter))] DateTimeOffset? At = null)
{
    /// <summary>What is wrong with this entry; null when nothing is.</summary>
    public string? Problem()
        => (Class is null ? 0 : 1) + (Hold is null ? 0 : 1) + (Queue is null ? 0 : 1) + (Quiet is null ? 0 : 1) + (Tree is null ? 0 : 1) + (TookBack is null ? 0 : 1) + (Weighed is null ? 0 : 1) != 1 ? "a wait entry names a class, a hold, a queue, the quiet, a tree's place, a step taken back or a weighing, and one of them alone"
            : Weighed == false ? "a wait entry says a walk weighed what was let out, or says nothing of it"
            : Weighed is not null && On is not null ? "a weighing's wait entry says no word"
            : Claim is not null && Tree is null ? "a wait entry names a claim, which only a tree's does"
            : Tree is not null && string.IsNullOrWhiteSpace(Tree) ? "a tree's wait entry names no tree"
            : Tree is not null && !FlowStepOwnTree.Names(Claim) ? "a tree's wait entry names the claim its steps make of it: write, run or read"
            : Tree is not null && On is not (null or [FlowWaits.Claim]) ? "a tree's wait entry says a claim, or no word where its place holds no step any more"
            : TookBack is null && (Raised is not null || DrawnIn is not null || Place is not null || Made is not null) ? "a wait entry says where a step stood, which only a take-back's does"
            : TookBack is not null && !FlowInstanceId.IsId(TookBack) ? $"a wait entry takes back '{TookBack}', which is not an instance id"
            : TookBack is not null && (Place is not >= 0 || Made is not >= 0 || DrawnIn < 1) ? "a take-back's wait entry says where the step stood: the place of its declared step and of its record, from 0, and the pass that drew it, from 1, where one did"
            : TookBack is not null && On is not null ? "a take-back's wait entry says no word"
            : Class is not null && FlowWaitClasses.Named(Class) is null ? $"a wait entry names class '{Class}', which is none"
            : Loop is not null && Hold is null ? "a wait entry names a loop, which only a hold's does"
            : Hold is { Length: > 0 } && !FlowInstanceId.IsId(Hold) ? $"a wait entry holds the steps outside '{Hold}', which is neither the run's top nor an instance id"
            : Loop is not null && !FlowInstanceId.IsId(Loop) ? $"a wait entry names loop '{Loop}', which is not an instance id"
            : Loop is not null && Hold is "" ? "a wait entry names a loop beside the run's top, which is no loop's"
            : Queue < 1 ? $"a wait entry names queue {Queue.Value.ToString(System.Globalization.CultureInfo.InvariantCulture)}, and the queues it names count from 1"
            : Queue is not null && On is null ? "a queue's wait entry says the one word its steps wait on"
            : Quiet is not null && On is not null ? "the quiet's wait entry says no word: its word is the quiet"
            : From is not null && Queue is null && Quiet != true && (Tree is null || On is null) ? "a wait entry names the step it holds from, and only a queue's, a tree's or the quiet's while it holds does"
            : From is not null && !FlowInstanceId.IsId(From) ? $"a wait entry holds from '{From}', which is not an instance id"
            : On is not null && (On.Count != 1 || string.IsNullOrWhiteSpace(On[0])) ? "a wait entry says one word it waits on, or none"
            : null;
}

/// <summary>
/// What holds the run's steps as one, standing and as it turned: the word of each class and the hold of a plan update, the
/// word of each queue of the steps the admission walk did not decide - and the place of each tree past which such steps of a
/// queue told per step that claim it alike wait on a claim in the place of their queue's - and the quiet they wait for, now,
/// and every turn of
/// them in order (<see cref="FlowWaitTurn"/>). An immutable value: the engine makes the next of it at each change and hands
/// it with the change (<see cref="FlowSnapshot.Waits"/>), its records say its turns once each (<see cref="Since"/>), and a
/// reader folds them back (<see cref="After"/>) - the same type on both sides, so the two never differ. A step's own record
/// says its own words alone, or - where the walk did not decide it - the queue it waits in, and the tree of its own it
/// claims there; what a class's word, the hold, the quiet, its tree's place or its queue's word says of it is told from this (<see cref="WordsOf"/>, <see cref="LooseWordOf"/>,
/// <see cref="Whole"/>), and the seconds it waited on them are split out of its own wait by the turns (<see cref="Settled"/>):
/// no step is told when a class, a queue, a tree's place or the quiet turns, however many steps it holds.
/// </summary>
internal sealed record FlowWaitsStanding
{
    /// <summary>Nothing holds any class, and nothing ever turned.</summary>
    public static FlowWaitsStanding None { get; } = new();

    /// <summary>Every turn, in order.</summary>
    private ImmutableList<FlowWaitTurn> Turns { get; init; } = [];

    /// <summary>The turns of each class's word, in order, by class.</summary>
    private ImmutableArray<ImmutableList<FlowWaitTurn>> ByClass { get; init; } = [.. FlowWaitClasses.All.Select(_ => ImmutableList<FlowWaitTurn>.Empty)];

    /// <summary>The turns of the hold, in order.</summary>
    private ImmutableList<FlowWaitTurn> Holds { get; init; } = [];

    /// <summary>The turns of each queue's word, in order, by the queue's number.</summary>
    private ImmutableDictionary<int, ImmutableList<FlowWaitTurn>> ByQueue { get; init; } = ImmutableDictionary<int, ImmutableList<FlowWaitTurn>>.Empty;

    /// <summary>The turns of the quiet, in order.</summary>
    private ImmutableList<FlowWaitTurn> Quiets { get; init; } = [];

    /// <summary>The turns of each tree's place, in order, by the tree and what its steps claim of it (<see cref="FlowWaitTurn.Tree"/>).</summary>
    private ImmutableDictionary<FlowStepOwnTree, ImmutableList<FlowWaitTurn>> ByTree { get; init; } = ImmutableDictionary<FlowStepOwnTree, ImmutableList<FlowWaitTurn>>.Empty;

    /// <summary>The highest number of a queue any turn named; 0 where none did.</summary>
    private int HighestQueue { get; init; }

    /// <summary>The turns that took a step back, by the step's id: each time the run took one back under it, in order (<see cref="TookBack"/>).</summary>
    private ImmutableDictionary<string, ImmutableList<FlowWaitTurn>> TakenBack { get; init; } = ImmutableDictionary.Create<string, ImmutableList<FlowWaitTurn>>(StringComparer.Ordinal);

    /// <summary>
    /// The admission walks that weighed what a class's word or the hold had let out, in order: the steps it held stood parked,
    /// and no walk looked at them, so from the lift to the next of these each says that none has weighed it
    /// (<see cref="FlowWaits.NotWeighed"/>) - told of the lift and the walk, said once each, never of any step.
    /// </summary>
    private ImmutableList<FlowWaitTurn> Weighings { get; init; } = [];

    /// <summary>Whether a class's word or the hold let steps out since the last admission walk weighed any (<see cref="Weighings"/>).</summary>
    private bool LetOut { get; init; }

    /// <summary>The word that holds each class now, by class; null where nothing does.</summary>
    private ImmutableArray<string?> Words { get; init; } = [.. FlowWaitClasses.All.Select(_ => (string?)null)];

    /// <summary>When a class's word or the hold last turned; null where neither ever did.</summary>
    private DateTimeOffset? HeldTurnedAt { get; init; }

    /// <summary>The hold of a plan update now; null where none holds.</summary>
    public FlowWaitHold? Hold { get; private init; }

    /// <summary>Whether anything ever turned: where nothing did, no step's words or wait are anything but its own, or a claim's where the walk did not decide it.</summary>
    public bool Turned => Turns.Count > 0;

    /// <summary>The highest number of a queue whose word ever turned; 0 where none did: a number given a queue from here on is past it.</summary>
    public int LastQueue => HighestQueue;

    /// <summary>
    /// Whether the place of <paramref name="own"/>'s tree stands held, past the step <paramref name="from"/> - past none where
    /// that is null - as the run's records say it (<see cref="FlowWaitTurn.OfTree"/>): what the engine's walk tells a tree's
    /// place against, so it says it again only where it turned, however the session began. One look.
    /// </summary>
    /// <param name="own">The tree, and what its steps claim of it.</param>
    /// <param name="holds">Whether the place holds.</param>
    /// <param name="from">The id of the step past which it holds; null for past none.</param>
    public bool TreeStands(FlowStepOwnTree own, bool holds, string? from)
    {
        ArgumentNullException.ThrowIfNull(own);
        var was = Last(ByTree.GetValueOrDefault(own));
        return (was?.Word is not null) == holds && (!holds || SameFrom(was, from));
    }

    /// <summary>The word that holds every step of <paramref name="kind"/> now; null where nothing does.</summary>
    /// <param name="kind">A class.</param>
    public string? WordOf(FlowWaitClass kind) => Words[(int)kind];

    /// <summary>
    /// What <paramref name="step"/>, a step the admission walk did not decide, waits on now: that no walk has weighed it, where
    /// its class's word or the hold let it out since the last one (<see cref="LetOutAt"/>); else the quiet, where the steps it
    /// holds from - all, or those from the step it names on - hold it; else a claim, where it waits in a queue told per step
    /// and stands past the place of the tree of its own it claims (<see cref="FlowWaitTurn.OfTree"/>); else its queue's word,
    /// where the queue's turn holds it - every step of it, or those up to the step it names - and a claim past that step, for
    /// the claim that opened the queue again holds them; a claim where nothing was said of its queue. The one reading of it,
    /// the engine's and every reader's.
    /// </summary>
    /// <param name="step">The step.</param>
    /// <param name="kind">Its class; null where it cannot be told, its class's word and the hold then told of it as nothing.</param>
    /// <param name="covers">Whether a hold covers its scope; asked only where its class is told.</param>
    public string LooseWordOf(FlowLooseStep step, FlowWaitClass? kind = null, Func<FlowWaitHold, bool>? covers = null)
        => kind is { } told && LetOutAt(Last(ByClass[(int)told]), Holds.Count, Last(Weighings), covers ?? (static _ => false))
            ? FlowWaits.NotWeighed
            : LooseWord(Last(ByQueue.GetValueOrDefault(step.Queue)), Last(Quiets), Last(TreeTurns(step)), step);

    /// <summary>
    /// Whether a step neither its class's word nor the hold holds was let out by one of them after the walk
    /// <paramref name="weighed"/>: its class's last turn lifted the word since, or a turn of the hold since let go of a hold
    /// that held it. Costs the hold's turns since that walk.
    /// </summary>
    /// <param name="held">The last turn of its class's word; null for none.</param>
    /// <param name="holds">How many of the hold's turns were taken (<see cref="Holds"/>).</param>
    /// <param name="weighed">The last walk that weighed what was let out; null for none.</param>
    /// <param name="covers">Whether a hold covers the step's scope.</param>
    private bool LetOutAt(FlowWaitTurn? held, int holds, FlowWaitTurn? weighed, Func<FlowWaitHold, bool> covers)
    {
        var walked = weighed?.Index ?? -1;

        if (held is { Word: null } && held.Index > walked)
        {
            return true;
        }

        for (var at = holds - 1; at > 0 && Holds[at].Index > walked; at--)
        {
            Work.Step();

            if (Holds[at - 1].Hold is { } let && !covers(let))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>The turns of the place of <paramref name="step"/>'s tree of its own, in order; none where it claims none, or none turned.</summary>
    private ImmutableList<FlowWaitTurn> TreeTurns(FlowLooseStep step)
        => step.Own is { } own && ByTree.TryGetValue(own, out var turns) ? turns : [];

    /// <summary>
    /// This with the step <paramref name="id"/> taken back by the run at <paramref name="at"/>, as it stood
    /// (<see cref="FlowTakenBack"/>): a turn, said once in the run's records as any other (<see cref="Since"/>), so every turn
    /// before it that names the step is told by where it stood, on the engine's side and a reader's alike - never by a step
    /// the run draws under its id after, nor as one the run holds none of. Grows with the steps taken back alone.
    /// </summary>
    /// <param name="at">The moment it was taken back.</param>
    /// <param name="id">The step's id.</param>
    /// <param name="order">Where it stood in admission's order.</param>
    /// <param name="made">The place its record took in the run's records (<see cref="FlowLooseStep.Made"/>).</param>
    public FlowWaitsStanding TookBack(DateTimeOffset at, string id, FlowAdmissionOrder order, long made)
    {
        ArgumentNullException.ThrowIfNull(id);
        Work.Step();

        return With(FlowWaitTurn.OfTakenBack(at, id, new FlowTakenBack(order, made)));
    }

    /// <summary>Whether the run took back the very step <paramref name="id"/> that <paramref name="drawnIn"/> drew (<see cref="TookBack"/>), never one it drew under that id since.</summary>
    /// <param name="id">The step's id.</param>
    /// <param name="drawnIn">The pass that drew it, as its record says.</param>
    public bool HasTakenBack(string id, long drawnIn)
        => TakenBack.GetValueOrDefault(id) is { } times && Work.Each(times).Any(turn => turn.TakenBack!.Value.Order.DrawnIn == drawnIn);

    /// <summary>This as it stands from <paramref name="at"/> on, where each class is held as <paramref name="classes"/> says and the run by <paramref name="hold"/>: itself where nothing turned.</summary>
    /// <param name="at">The moment of the change that says it.</param>
    /// <param name="classes">What holds whole classes now.</param>
    /// <param name="hold">The hold of a plan update now; null for none.</param>
    public FlowWaitsStanding At(DateTimeOffset at, FlowClassHolds classes, FlowWaitHold? hold)
    {
        var now = this;

        foreach (var kind in FlowWaitClasses.All)
        {
            if (classes.WordOf(kind) is var word && !string.Equals(word, WordOf(kind), StringComparison.Ordinal))
            {
                now = now.With(FlowWaitTurn.OfClass(at, kind, word));
            }
        }

        return hold == Hold ? now : now.With(FlowWaitTurn.OfHold(at, hold));
    }

    /// <summary>
    /// This as it stands from <paramref name="at"/> on, where an admission walk left what it did not decide waiting as it says:
    /// each queue of <paramref name="queues"/> on its word, up to the step it names - or all of it - and the quiet held from
    /// <paramref name="quietFrom"/> on, or over all where <paramref name="allQuiet"/>. A turn only where a queue's or the
    /// quiet's differs from what stands, and one that says the walk weighed what a class's word or the hold had let out
    /// (<see cref="LetOut"/>); itself where none does. Costs the queues.
    /// </summary>
    /// <param name="at">The moment of the walk.</param>
    /// <param name="queues">Each queue that holds a step the walk did not decide, by its number: its word, and the step up to which it holds, null for all.</param>
    /// <param name="allQuiet">Whether every step the walk did not decide waits for the quiet.</param>
    /// <param name="quietFrom">Else, the id of the step from which they do; null for none.</param>
    /// <param name="trees">
    /// The trees whose place the walk asked again: each tree with what its steps claim of it, whether the place holds, and
    /// the id of the step past which it holds - null for past none (<see cref="FlowWaitTurn.OfTree"/>); a turn only where it
    /// differs from what stands (<see cref="TreeStands"/>). Null for none.
    /// </param>
    public FlowWaitsStanding Walked(DateTimeOffset at, IEnumerable<(int Queue, string Word, string? From)> queues, bool allQuiet, string? quietFrom, IEnumerable<(FlowStepOwnTree Own, bool Holds, string? From)>? trees = null)
    {
        ArgumentNullException.ThrowIfNull(queues);
        var now = this;

        foreach (var (own, holds, from) in trees ?? [])
        {
            Work.Step();

            if (!now.TreeStands(own, holds, from))
            {
                now = now.With(FlowWaitTurn.OfTree(at, own, holds, from));
            }
        }

        foreach (var (queue, word, from) in queues)
        {
            Work.Step();
            var was = Last(ByQueue.GetValueOrDefault(queue));

            if (!string.Equals(was?.Word ?? FlowWaits.Claim, word, StringComparison.Ordinal) || !SameFrom(was, from))
            {
                now = now.With(FlowWaitTurn.OfQueue(at, queue, word, from));
            }
        }

        var (quiet, holdsFrom) = allQuiet ? (true, null) : quietFrom is { } first ? (true, first) : (false, (string?)null);
        var stood = Last(Quiets);

        if ((stood?.Quiet ?? false) != quiet || !SameFrom(stood, holdsFrom))
        {
            now = now.With(FlowWaitTurn.OfQuiet(at, quiet, holdsFrom));
        }

        return now.LetOut ? now.With(FlowWaitTurn.OfWeighed(at)) : now;
    }

    /// <summary>This with the entries of one line of a run's step log taken, each from its own moment or the line's: <paramref name="at"/>.</summary>
    /// <param name="entries">The line's waits, each of which reads (<see cref="FlowWaitEntry.Problem"/>).</param>
    /// <param name="at">The line's moment.</param>
    public FlowWaitsStanding After(IReadOnlyList<FlowWaitEntry> entries, DateTimeOffset at)
    {
        ArgumentNullException.ThrowIfNull(entries);
        var now = this;

        foreach (var entry in entries)
        {
            var when = entry.At ?? at;

            now = FlowWaitClasses.Named(entry.Class) is { } kind ? now.With(FlowWaitTurn.OfClass(when, kind, entry.On?[0]))
                : entry.Tree is { } tree ? now.With(FlowWaitTurn.OfTree(when, new FlowStepOwnTree(tree, entry.Claim!), entry.On is not null, entry.From))
                : entry.Queue is { } queue ? now.With(FlowWaitTurn.OfQueue(when, queue, entry.On![0], entry.From))
                : entry.Quiet is { } quiet ? now.With(FlowWaitTurn.OfQuiet(when, quiet, entry.From))
                : entry.Weighed is not null ? now.With(FlowWaitTurn.OfWeighed(when))
                : entry.TookBack is { } gone ? now.TookBack(when, gone, new FlowAdmissionOrder(entry.Raised == true, entry.DrawnIn ?? 0, entry.Place!.Value), entry.Made!.Value)
                : now.With(FlowWaitTurn.OfHold(when, entry.On is [var word] ? new FlowWaitHold(entry.Hold!, entry.Loop, word) : null));
        }

        return now;
    }

    /// <summary>
    /// The entries a line of the run's step log says so that a reader who folded <paramref name="said"/> holds this: each turn
    /// since, in order, where <paramref name="said"/> is what this one grew from, and else what differs between the two as
    /// they stand - a queue's, a tree's or the quiet's turn that names another drawing of its step than the one before it among them
    /// (<see cref="SameStep"/>) - each timed by the moment of the turn it says where that is not <paramref name="at"/>, the
    /// line's. Empty where nothing differs.
    /// </summary>
    /// <param name="said">What the log's lines come to; null where it holds none.</param>
    /// <param name="at">The line's moment.</param>
    public IReadOnlyList<FlowWaitEntry> Since(FlowWaitsStanding? said, DateTimeOffset at)
    {
        var before = said ?? None;
        at = FlowMomentConverter.Cut(at);

        if (before.Turns.Count <= Turns.Count && (before.Turns.Count == 0 || ReferenceEquals(before.Turns[^1], Turns[before.Turns.Count - 1])))
        {
            var entries = new List<FlowWaitEntry>(Turns.Count - before.Turns.Count);

            for (var index = before.Turns.Count; index < Turns.Count; index++)
            {
                var turn = Turns[index];
                var when = turn.At == at ? null : (DateTimeOffset?)turn.At;
                entries.Add(turn.Kind switch
                {
                    FlowWaitKind.Class => ClassEntry(turn.Class!.Value, turn.Word, when),
                    FlowWaitKind.Tree => TreeEntry(turn.Own!, turn.Word is not null, turn.From, when),
                    FlowWaitKind.Queue => QueueEntry(turn.Queue!.Value, turn.Word!, turn.From, when),
                    FlowWaitKind.Quiet => QuietEntry(turn.Quiet!.Value, turn.From, when),
                    FlowWaitKind.TookBack => TookBackEntry(turn.From!, turn.TakenBack!.Value, when),
                    FlowWaitKind.Weighed => new FlowWaitEntry(Weighed: true, At: when),
                    _ => HoldEntry(turn.Hold ?? LiftedBefore(turn), lifted: turn.Hold is null, when),
                });
            }

            return entries;
        }

        var differ = new List<FlowWaitEntry>();

        // What holds the classes and the run, as it stood at the last walk that weighed what was let out where steps were let out
        // since, else as it stands; then that walk, where the reader holds steps let out; then each turn of them since it, which
        // says what no walk has weighed yet.
        var last = Last(Weighings);
        var walkedAt = LetOut ? last?.Index ?? -1 : int.MaxValue;
        var letOut = before.LetOut;

        foreach (var kind in FlowWaitClasses.All)
        {
            if (LastUpTo(ByClass[(int)kind], walkedAt) is var now && !string.Equals(now?.Word, before.WordOf(kind), StringComparison.Ordinal))
            {
                differ.Add(ClassEntry(kind, now?.Word, Moment(now)));
                letOut |= now?.Word is null;
            }
        }

        if (LastUpTo(Holds, walkedAt) is var holding && holding?.Hold != before.Hold)
        {
            differ.Add(HoldEntry(holding?.Hold ?? before.Hold, lifted: holding?.Hold is null, Moment(holding)));
            letOut |= before.Hold is not null;
        }

        if (letOut && (last is not null || !LetOut))
        {
            differ.Add(new FlowWaitEntry(Weighed: true, At: Moment(last)));
        }

        for (var index = walkedAt; LetOut && ++index < Turns.Count;)
        {
            if (Turns[index] is { Kind: FlowWaitKind.Class or FlowWaitKind.Hold } turn)
            {
                differ.Add(turn.Class is { } kind ? ClassEntry(kind, turn.Word, Moment(turn)) : HoldEntry(turn.Hold ?? LiftedBefore(turn), lifted: turn.Hold is null, Moment(turn)));
            }
        }

        // A queue's word, the quiet and the steps taken back in the order they turned here, so a turn that names a step reads
        // it as one taken back after it, or drawn under its id since, as it does here.
        var turned = new List<(int Index, FlowWaitEntry Entry)>();

        foreach (var queue in Work.Each(ByQueue.Keys.Union(before.ByQueue.Keys).Order()))
        {
            var (now, was) = (Last(ByQueue.GetValueOrDefault(queue)), Last(before.ByQueue.GetValueOrDefault(queue)));

            if (!string.Equals(now?.Word ?? FlowWaits.Claim, was?.Word ?? FlowWaits.Claim, StringComparison.Ordinal) || !SameStep(now, before, was))
            {
                turned.Add((now?.Index ?? -1, QueueEntry(queue, now?.Word ?? FlowWaits.Claim, now?.From, Moment(now))));
            }
        }

        foreach (var tree in Work.Each(ByTree.Keys.Union(before.ByTree.Keys).OrderBy(own => own.Tree, StringComparer.Ordinal).ThenBy(own => own.Claim, StringComparer.Ordinal)))
        {
            var (now, was) = (Last(ByTree.GetValueOrDefault(tree)), Last(before.ByTree.GetValueOrDefault(tree)));

            if ((now?.Word is not null) != (was?.Word is not null) || now?.Word is not null && !SameStep(now, before, was))
            {
                turned.Add((now?.Index ?? -1, TreeEntry(tree, now?.Word is not null, now?.From, Moment(now))));
            }
        }

        var (quietNow, quietWas) = (Last(Quiets), Last(before.Quiets));

        if ((quietNow?.Quiet ?? false) != (quietWas?.Quiet ?? false) || !SameStep(quietNow, before, quietWas))
        {
            turned.Add((quietNow?.Index ?? -1, QuietEntry(quietNow?.Quiet ?? false, quietNow?.From, Moment(quietNow))));
        }

        foreach (var (id, taken) in Work.Each(TakenBack))
        {
            for (var time = before.TakenBack.GetValueOrDefault(id)?.Count ?? 0; time < taken.Count; time++)
            {
                turned.Add((taken[time].Index, TookBackEntry(id, taken[time].TakenBack!.Value, Moment(taken[time]))));
            }
        }

        differ.AddRange(turned.OrderBy(turn => turn.Index).Select(turn => turn.Entry));
        return differ;

        // A turn's own moment where it is not the line's, as each turn since is timed: what a reader splits a step's wait at.
        DateTimeOffset? Moment(FlowWaitTurn? turn) => turn is null || turn.At == at ? null : turn.At;

        // A hold lifted is named by the one it lifts: the hold's turn before it - a search of the hold's turns, never a walk
        // back over every turn between.
        FlowWaitHold? LiftedBefore(FlowWaitTurn lift)
            => TakenBefore(Holds, lift.Index - 1) is > 0 and var held ? Holds[held - 1].Hold : before.Hold;
    }

    /// <summary>
    /// What a step of <paramref name="kind"/> whose own words are <paramref name="own"/> waits on now, as a reader is told it:
    /// the class's word where one holds it; else its own where it waits for an advice to end, which comes before the hold;
    /// else the hold's word where a hold holds it - one that does not cover its scope (<paramref name="covers"/>); else its own.
    /// </summary>
    /// <param name="kind">The step's class.</param>
    /// <param name="covers">Whether a hold covers the step's scope (<see cref="FlowWaitHold.Covers"/>).</param>
    /// <param name="own">What the step's own record says it waits on.</param>
    public IReadOnlyList<string> WordsOf(FlowWaitClass kind, Func<FlowWaitHold, bool> covers, IReadOnlyList<string> own)
        => Said(WordOf(kind), Hold, covers, own);

    /// <summary>
    /// <paramref name="measure"/>, a step's of <paramref name="kind"/> that has not started, settled at <paramref name="at"/>
    /// where what its record says turned: from its own words, or - where the walk did not decide it, <paramref name="was"/> -
    /// its queue, to <paramref name="own"/>, or to the queue of <paramref name="now"/> where the walk does not decide it now.
    /// Its open wait, as it stood since it opened, is closed in parts - each part by what the step waited on in it as the
    /// turns of its class's word and of the hold told it (<see cref="WordsOf"/>), and of its queue's word, the quiet and the
    /// place of its tree of its own where it waited in a queue (<see cref="LooseWordOf"/>) - and a wait of what it waits on now
    /// opened from <paramref name="at"/>. Itself where what its record says did not turn - its own words alike, or its queue
    /// and the tree of its own it claims there: what a turn holds of it is told of
    /// the turns, never of the step. Costs the turns that applied to it since its wait opened.
    /// </summary>
    /// <param name="measure">The step's measure, its open wait its own words', or its queue's word as it was put.</param>
    /// <param name="kind">The step's class.</param>
    /// <param name="covers">Whether a hold covers the step's scope.</param>
    /// <param name="own">What the step's own words are now; empty where the walk does not decide it now.</param>
    /// <param name="at">Now.</param>
    /// <param name="was">Where its measure was settled waiting in a queue the walk did not decide it in: that queue; null otherwise.</param>
    /// <param name="now">Where the walk does not decide it now: the queue it waits in; null otherwise.</param>
    public FlowStepMeasure Settled(FlowStepMeasure measure, FlowWaitClass kind, Func<FlowWaitHold, bool> covers, IReadOnlyList<string> own, DateTimeOffset at, FlowLooseStep? was = null, FlowLooseStep? now = null)
    {
        ArgumentNullException.ThrowIfNull(measure);
        ArgumentNullException.ThrowIfNull(own);

        return now is { } stays
            ? was?.Queue == stays.Queue && was?.Own == stays.Own && measure.WaitingOn is { Count: > 0 } ? measure : Split(measure, kind, covers, at, cut: false, was).Waiting([LooseWordOf(stays, kind, covers)], at)
            : was is null && measure.WaitingOn is { } open && open.SequenceEqual(own, StringComparer.Ordinal) ? measure
            : Split(measure, kind, covers, at, cut: false, was).Waiting(own, at);
    }

    /// <summary>
    /// A step's words and measure as a reader is told them at <paramref name="at"/>: what it waits on now - by its own words
    /// (<see cref="WordsOf"/>), or where the walk did not decide it (<paramref name="loose"/>) by the quiet, a claim past
    /// its tree's place, or its queue's word in their place (<see cref="LooseWordOf"/>) - and its measure, its open wait split by the turns since as
    /// <see cref="Settled"/> splits it, the last part left open - the wait it waits now, since it began. The open wait is
    /// taken from the whole second it opened at, as its record says it, so the engine and a reader of the records tell it
    /// alike. <paramref name="own"/> and <paramref name="measure"/> as they are where nothing ever turned and the walk
    /// decided it.
    /// </summary>
    /// <param name="kind">The step's class; null where it cannot be told, its class's word and the hold then told of it as nothing.</param>
    /// <param name="covers">Whether a hold covers the step's scope.</param>
    /// <param name="own">What the step's own record says it waits on.</param>
    /// <param name="measure">What its own record says it measured; null where the run has not drawn it.</param>
    /// <param name="at">The moment the step is told at.</param>
    /// <param name="loose">Where the walk did not decide it: the queue its record names, and where it stands; null otherwise.</param>
    public (IReadOnlyList<string> WaitsOn, FlowStepMeasure? Measure) Whole(FlowWaitClass? kind, Func<FlowWaitHold, bool> covers, IReadOnlyList<string> own, FlowStepMeasure? measure, DateTimeOffset at, FlowLooseStep? loose = null)
    {
        ArgumentNullException.ThrowIfNull(own);

        if (!Turned && loose is null)
        {
            return (own, measure);
        }

        var words = Said(kind is { } told ? WordOf(told) : null, kind is null ? null : Hold, covers, loose is { } step ? [LooseWordOf(step, kind, covers)] : own);
        return (words.SequenceEqual(own, StringComparer.Ordinal) ? own : words, measure is null ? null : Split(measure, kind, covers, at, cut: true, loose));
    }

    /// <summary>
    /// <paramref name="record"/>, a step's own record, as a reader is told it at <paramref name="at"/> (<see cref="Whole"/>): a
    /// step that has not started, and no group, with what its class's word and the hold say of it - and, where its record
    /// names the queue it waits in (<see cref="FlowStepRecord.Queue"/>), its queue's word, the quiet or the claim the place of
    /// its tree of its own says (<see cref="FlowStepRecord.OwnTree"/>) in its words, its record then naming no queue and no
    /// tree; every other as it is - and so is one of its own words nothing holds now whose wait opened after
    /// the last turn of a class's word or the hold, which no turn tells anything of. Its class is asked only where a class's
    /// word or the hold tells of it.
    /// </summary>
    /// <param name="record">A step's own record.</param>
    /// <param name="kind">Its class, asked only of a step whose words or wait a class's word or the hold tells of: null where it cannot be told - a step of its own words then as its record says, one in a queue with the quiet, a claim past its tree's place, or its queue's word alone.</param>
    /// <param name="covers">Whether a hold covers its scope.</param>
    /// <param name="against">Where it stands against another step, by that one's id (<see cref="FlowLooseStep.Against"/>), asked only of a step in a queue.</param>
    /// <param name="made">The place its record took in the run's records (<see cref="FlowLooseStep.Made"/>), asked only of a step in a queue.</param>
    /// <param name="at">The moment it is told at.</param>
    public FlowStepRecord Over(FlowStepRecord record, Func<FlowWaitClass?> kind, Func<FlowWaitHold, bool> covers, Func<string, int?> against, Func<long?> made, DateTimeOffset at)
    {
        ArgumentNullException.ThrowIfNull(record);
        ArgumentNullException.ThrowIfNull(kind);
        ArgumentNullException.ThrowIfNull(made);

        if (record.Group || !string.Equals(record.State, nameof(FlowInstanceState.NotStarted), StringComparison.Ordinal))
        {
            return record;
        }

        var held = Hold is not null
            || LetOut
            || Words.Any(word => word is not null)
            || record.Measure?.WaitingSince is { } since && HeldTurnedAt > FlowTimeConverter.Cut(since);

        if (record.Queue is { } queue)
        {
            var (loose, measure) = Whole(held ? kind() : null, covers, record.WaitsOn, record.Measure, at, new FlowLooseStep(queue, against, FlowAdmissionOrder.Of(record), made(), record.Instance, record.OwnTree));
            return record with { WaitsOn = loose, Measure = measure, Queue = null, OwnTree = null };
        }

        if (!held || kind() is not { } told)
        {
            return record;
        }

        var (words, settled) = Whole(told, covers, record.WaitsOn, record.Measure, at);
        return ReferenceEquals(words, record.WaitsOn) && ReferenceEquals(settled, record.Measure) ? record : record with { WaitsOn = words, Measure = settled };
    }

    /// <summary>
    /// Every record of <paramref name="steps"/>, each a step's own, as a reader is told it at <paramref name="at"/> (<see cref="Over(FlowStepRecord, Func{FlowWaitClass?}, Func{FlowWaitHold, bool}, Func{string, int?}, Func{long?}, DateTimeOffset)"/>):
    /// each class told of the run's definition (<paramref name="placeOf"/>) - whether the step or a group around it runs in
    /// the always phase (<see cref="FlowScope.Always"/>), worked out once for each scope, out from the step's - each scope a
    /// hold covers of <paramref name="ids"/>, and where each step stands against another by the order of the records
    /// (<see cref="FlowAdmissionOrder.Among"/>) and the place each record took in them (<see cref="RecordEntries{T}.PlaceOf"/>),
    /// worked out once where a step in a queue asks. <paramref name="steps"/> itself where nothing ever turned and no record
    /// names a queue. Costs the steps, and the scopes around those that have not started once each.
    /// </summary>
    /// <param name="steps">The run's steps, each record its own, a parent before its children, in the order the run made them: the entries the run's step log folds to, whose places - a place a step taken out left empty - the steps it took back are told against, as the engine took them up (<see cref="FlowResumeState.Steps"/>).</param>
    /// <param name="ids">The run's instances.</param>
    /// <param name="placeOf">The declared step each record is an instance of, asked only of a step a turn tells of and of the groups around it; null for one that names no step of the definition, which is told as its record says (a reader that holds records to the definition refuses it, <see cref="FlowPlaced"/>).</param>
    /// <param name="at">The moment they are told at.</param>
    public IReadOnlyList<FlowStepRecord> Over(RecordEntries<FlowStepRecord> steps, FlowInstanceTree ids, Func<FlowStepRecord, FlowScope.Placed?> placeOf, DateTimeOffset at)
    {
        ArgumentNullException.ThrowIfNull(steps);
        ArgumentNullException.ThrowIfNull(ids);
        ArgumentNullException.ThrowIfNull(placeOf);

        if (!Turned && !Work.Each(steps).Any(step => step.Queue is not null))
        {
            return steps;
        }

        var byId = new Dictionary<string, FlowStepRecord>(StringComparer.Ordinal);

        foreach (var step in Work.Each(steps))
        {
            byId[step.Instance] = step;
        }

        var always = new Dictionary<string, bool>(StringComparer.Ordinal) { [string.Empty] = false };
        Func<string, string, int?>? order = null;
        return [.. Work.Each(steps).Select(step => Over(
            step,
            () => ClassOf(step),
            hold => hold.CoversStep(step.Instance, step.Type, step.RaisedBy, ids),
            other => (order ??= FlowAdmissionOrder.Among([.. steps.Select(record => (record.Instance, FlowAdmissionOrder.Of(record)))]))(step.Instance, other),
            () => steps.PlaceOf(step.Instance),
            at))];

        FlowWaitClass? ClassOf(FlowStepRecord step)
            => placeOf(step) is { } place ? FlowWaitClasses.Of(FlowScope.Always(place.Step, AlwaysIn(ids.MemberOf(step.Instance).Scope)), place.Step.Type) : null;

        // Whether the scope runs in the always phase: its group, or a group around it, says always - each scope's answer
        // kept, so every scope is worked out once however many steps stand in it.
        bool AlwaysIn(string scope)
        {
            var open = new Stack<string>();

            for (var around = scope; !always.ContainsKey(around); around = ids.ScopeAround(around))
            {
                open.Push(around);
            }

            while (open.TryPop(out var inner))
            {
                var group = ids.LoopOf(inner) ?? inner;
                always[inner] = byId.TryGetValue(group, out var record) && placeOf(record) is { } place && FlowScope.Always(place.Step, always[ids.ScopeAround(inner)]);
            }

            return always[scope];
        }
    }

    /// <summary>
    /// <paramref name="steps"/>, a change's steps each as its record says it, with each that waits in a queue the walk did not
    /// decide it in told as a reader of the records is told it (<see cref="Whole"/>) - its class's word or the hold where one
    /// holds it, as one holds a step parked in its queue, else the quiet, a claim past its tree's place, or its queue's word
    /// (<see cref="LooseWordOf"/>) - and its measure's open wait split by their turns since it opened, up to <paramref name="at"/> - exact, as the engine keeps
    /// it - naming no queue: for what looks at the run's steps as they wait (<see cref="FlowSnapshot.Steps"/>). A step that
    /// says words of its own says them alone. <paramref name="steps"/> itself where none names a queue.
    /// </summary>
    /// <param name="steps">The change's steps, in the order the run made them.</param>
    /// <param name="ids">The run's instances: what a hold covers of each step's scope.</param>
    /// <param name="at">The change's moment.</param>
    internal IReadOnlyList<FlowSnapshotStep> Shown(IReadOnlyList<FlowSnapshotStep> steps, FlowInstanceTree ids, DateTimeOffset at)
    {
        ArgumentNullException.ThrowIfNull(steps);
        ArgumentNullException.ThrowIfNull(ids);

        if (!steps.Any(step => step.Queue is not null))
        {
            return steps;
        }

        Func<string, string, int?>? order = null;
        return [.. steps.Select(step => step.Queue is { } queue
            && new FlowLooseStep(queue, other => (order ??= FlowAdmissionOrder.Among([.. steps.Select(said => (said.Instance, FlowAdmissionOrder.Of(said)))]))(step.Instance, other), FlowAdmissionOrder.Of(step), step.Recorded, step.Instance, step.OwnTree) is var loose
            ? Told(step, loose, hold => hold.CoversStep(step.Instance, step.Type, step.RaisedBy, ids))
            : step)];

        FlowSnapshotStep Told(FlowSnapshotStep step, FlowLooseStep loose, Func<FlowWaitHold, bool> covers)
            => step with
            {
                WaitsOn = Said(WordOf(step.WaitClass), Hold, covers, [LooseWordOf(loose, step.WaitClass, covers)]),
                Measure = step.Measure is { } measure ? Split(measure, step.WaitClass, covers, at, cut: false, loose) : null,
                Queue = null,
                OwnTree = null,
            };
    }

    /// <summary>What a step waits on, where <paramref name="classWord"/> holds its class and <paramref name="hold"/> the run: the one order of them (<see cref="WordsOf"/>).</summary>
    internal static IReadOnlyList<string> Said(string? classWord, FlowWaitHold? hold, Func<FlowWaitHold, bool> covers, IReadOnlyList<string> own)
        => classWord is { } word ? [word]
            : own is [FlowWaits.Advice] ? own
            : hold is not null && !covers(hold) ? [hold.Word]
            : own;

    /// <summary>
    /// What a step the walk did not decide waits on, where <paramref name="queue"/> is its queue's last turn,
    /// <paramref name="quiet"/> the quiet's and <paramref name="own"/> the last of the place of its tree of its own
    /// (<see cref="LooseWordOf"/>): the quiet first, as the walk ends there; then a claim, where it stands past that place;
    /// then its queue's.
    /// </summary>
    private string LooseWord(FlowWaitTurn? queue, FlowWaitTurn? quiet, FlowWaitTurn? own, FlowLooseStep step)
        => quiet is { Quiet: true } waits && (waits.From is null || Against(step, waits) is not < 0) ? FlowWaits.Quiet
            : own is { Word: { } alone } place && (place.From is null || Against(step, place) is not <= 0) ? alone
            : queue is { Word: { } word } said && (said.From is null || Against(step, said) is <= 0) ? word
            : FlowWaits.Claim;

    /// <summary>
    /// Where <paramref name="step"/> stands in admission's order against the step <paramref name="turn"/> names
    /// (<see cref="FlowWaitTurn.From"/>), as that one stood as the turn was made: one the run took back since by where it stood
    /// (<see cref="TookBack"/>) - the two alike in the order by the place each record took in the run's records - and every
    /// other as the run holds it (<see cref="FlowLooseStep.Against"/>).
    /// </summary>
    private int? Against(FlowLooseStep step, FlowWaitTurn turn)
    {
        if (TakenBackAfter(turn) is not { } gone)
        {
            return step.Against(turn.From!);
        }

        var order = step.Order.CompareTo(gone.Order);
        return order != 0 ? order : (step.Made ?? long.MaxValue).CompareTo(gone.Made);
    }

    /// <summary>The first time the run took back the step <paramref name="turn"/> names after the turn was made; null where it did not, or the turn names none. A search, never a walk.</summary>
    private FlowTakenBack? TakenBackAfter(FlowWaitTurn? turn)
        => turn?.From is { } from && TakenBack.GetValueOrDefault(from) is { } times && TakenBefore(times, turn.Index) is var before && before < times.Count
            ? times[before].TakenBack
            : null;

    /// <summary>
    /// Which drawing of the step <paramref name="turn"/> names it names: how many times the run took a step back under that id
    /// before the turn was made - 0 for the first drawing, and for a turn that names none. A search, never a walk.
    /// </summary>
    private int DrawingOf(FlowWaitTurn? turn)
        => turn?.From is { } from && TakenBack.GetValueOrDefault(from) is { } times ? TakenBefore(times, turn.Index) : 0;

    /// <summary>How many of <paramref name="times"/>, turns of one kind in order - the take-backs of one id, the hold's, a class's -, were taken before the turn at <paramref name="index"/>.</summary>
    private static int TakenBefore(ImmutableList<FlowWaitTurn> times, int index)
    {
        var (low, high) = (0, times.Count);

        while (low < high)
        {
            var middle = low + ((high - low) / 2);

            if (times[middle].Index <= index)
            {
                low = middle + 1;
            }
            else
            {
                high = middle;
            }
        }

        return low;
    }

    /// <summary>Whether <paramref name="turn"/>, a queue's, a tree's or the quiet's as it stands, holds from the step a walk names <paramref name="from"/>: the same id, of a step the run did not take back since the turn.</summary>
    private bool SameFrom(FlowWaitTurn? turn, string? from)
        => string.Equals(turn?.From, from, StringComparison.Ordinal) && TakenBackAfter(turn) is null;

    /// <summary>
    /// Whether <paramref name="turn"/> of this and <paramref name="was"/> of <paramref name="before"/> hold from one drawing of
    /// one step (<see cref="DrawingOf"/>): the same id, taken back as many times before each. A turn that names a step the run
    /// drew again under its id after a take-back <paramref name="before"/> does not hold names another step than the turn
    /// before it, so it is said - whatever its word, and however alike the two read; a take-back after the turn is said by
    /// its own entry, which a reader folds after the turn.
    /// </summary>
    private bool SameStep(FlowWaitTurn? turn, FlowWaitsStanding before, FlowWaitTurn? was)
        => string.Equals(turn?.From, was?.From, StringComparison.Ordinal) && DrawingOf(turn) == before.DrawingOf(was);

    /// <summary>The last of <paramref name="turns"/>; null where there is none.</summary>
    private static FlowWaitTurn? Last(ImmutableList<FlowWaitTurn>? turns) => turns is [.., var last] ? last : null;

    /// <summary>
    /// <paramref name="measure"/> with its open wait split at each turn after it opened, up to <paramref name="at"/>, that
    /// applied to the step - of its class's word and of the hold where its class is told (<paramref name="kind"/>), of its
    /// queue's word, the quiet, the place of its tree of its own and the walks that weighed what was let out where the walk did
    /// not decide it (<paramref name="loose"/>) - each part closed by what the
    /// step waited on in it; the last part left open. Where <paramref name="cut"/>, the wait is taken from the whole second it
    /// opened at, as a record says it. Costs those turns.
    /// </summary>
    private FlowStepMeasure Split(FlowStepMeasure measure, FlowWaitClass? kind, Func<FlowWaitHold, bool> covers, DateTimeOffset at, bool cut, FlowLooseStep? loose)
    {
        if (!Turned || measure.WaitingOn is not { Count: > 0 } own || measure.WaitingSince is not { } opened)
        {
            return measure;
        }

        var since = cut ? FlowTimeConverter.Cut(opened) : opened;
        ImmutableList<FlowWaitTurn>[] lists =
        [
            kind is { } told ? ByClass[(int)told] : [],
            kind is null ? [] : Holds,
            loose is { } inQueue ? ByQueue.GetValueOrDefault(inQueue.Queue) ?? [] : [],
            loose is null ? [] : Quiets,
            loose is { } alone ? TreeTurns(alone) : [],
            loose is null || kind is null ? [] : Weighings,
        ];
        var next = new int[lists.Length];
        var last = new FlowWaitTurn?[lists.Length];

        for (var list = 0; list < lists.Length; list++)
        {
            next[list] = FirstAfter(lists[list], since);
            last[list] = next[list] > 0 ? lists[list][next[list] - 1] : null;
        }

        var first = Waits();
        var split = first.SequenceEqual(own, StringComparer.Ordinal) && since == opened ? measure : measure with { WaitingOn = first, WaitingSince = since };

        while (true)
        {
            // The earliest turn of them all, a class's before the hold's before the queue's before the quiet's before the
            // tree's before a walk's weighing at one moment.
            var taken = -1;

            for (var list = 0; list < lists.Length; list++)
            {
                if (next[list] < lists[list].Count && lists[list][next[list]].At <= at && (taken < 0 || lists[list][next[list]].At < lists[taken][next[taken]].At))
                {
                    taken = list;
                }
            }

            if (taken < 0)
            {
                return split;
            }

            Work.Step();
            last[taken] = lists[taken][next[taken]++];
            split = split.Waiting(Waits(), last[taken]!.At);
        }

        // What the step waited on as the turns taken so far left it.
        IReadOnlyList<string> Waits() => Said(last[0]?.Word, last[1]?.Hold, covers, loose is not { } waiting ? own
            : kind is not null && LetOutAt(last[0], next[1], last[5], covers) ? [FlowWaits.NotWeighed]
            : [LooseWord(last[2], last[3], last[4], waiting)]);
    }

    /// <summary>The last of <paramref name="turns"/> whose place among every turn is at most <paramref name="index"/>; null where none is. A search, never a walk.</summary>
    private static FlowWaitTurn? LastUpTo(ImmutableList<FlowWaitTurn> turns, int index) => TakenBefore(turns, index) is > 0 and var taken ? turns[taken - 1] : null;

    /// <summary>The index in <paramref name="turns"/> of the first turn after <paramref name="since"/>: its length where none is. A search, never a walk.</summary>
    private static int FirstAfter(ImmutableList<FlowWaitTurn> turns, DateTimeOffset since)
    {
        var (low, high) = (0, turns.Count);

        while (low < high)
        {
            var middle = low + ((high - low) / 2);

            if (turns[middle].At <= since)
            {
                low = middle + 1;
            }
            else
            {
                high = middle;
            }
        }

        return low;
    }

    /// <summary>This with <paramref name="taken"/> taken last, at its index (<see cref="FlowWaitTurn.Index"/>).</summary>
    private FlowWaitsStanding With(FlowWaitTurn taken)
    {
        var turn = taken with { Index = Turns.Count };
        return turn.Kind switch
        {
            FlowWaitKind.Class => this with { Turns = Turns.Add(turn), ByClass = ByClass.SetItem((int)turn.Class!.Value, ByClass[(int)turn.Class.Value].Add(turn)), Words = Words.SetItem((int)turn.Class.Value, turn.Word), HeldTurnedAt = turn.At, LetOut = LetOut || turn.Word is null },
            FlowWaitKind.Weighed => this with { Turns = Turns.Add(turn), Weighings = Weighings.Add(turn), LetOut = false },
            FlowWaitKind.Tree => this with { Turns = Turns.Add(turn), ByTree = ByTree.SetItem(turn.Own!, (ByTree.GetValueOrDefault(turn.Own!) ?? []).Add(turn)) },
            FlowWaitKind.Queue => this with { Turns = Turns.Add(turn), ByQueue = ByQueue.SetItem(turn.Queue!.Value, (ByQueue.GetValueOrDefault(turn.Queue.Value) ?? []).Add(turn)), HighestQueue = Math.Max(HighestQueue, turn.Queue.Value) },
            FlowWaitKind.Quiet => this with { Turns = Turns.Add(turn), Quiets = Quiets.Add(turn) },
            FlowWaitKind.TookBack => this with { Turns = Turns.Add(turn), TakenBack = TakenBack.SetItem(turn.From!, (TakenBack.GetValueOrDefault(turn.From!) ?? []).Add(turn)) },
            _ => this with { Turns = Turns.Add(turn), Holds = Holds.Add(turn), Hold = turn.Hold, HeldTurnedAt = turn.At, LetOut = LetOut || Hold is not null },
        };
    }

    /// <summary>The entry that says the step <paramref name="id"/> was taken back where <paramref name="gone"/> says it stood, at <paramref name="at"/> where that is not its line's moment.</summary>
    private static FlowWaitEntry TookBackEntry(string id, FlowTakenBack gone, DateTimeOffset? at)
        => new(TookBack: id, Raised: gone.Order.RaisedByUpdate ? true : null, DrawnIn: gone.Order.DrawnIn == 0 ? null : gone.Order.DrawnIn, Place: gone.Order.Place, Made: gone.Made, At: at);

    /// <summary>The entry that says the word of <paramref name="kind"/> turned to <paramref name="word"/>, at <paramref name="at"/> where that is not its line's moment.</summary>
    private static FlowWaitEntry ClassEntry(FlowWaitClass kind, string? word, DateTimeOffset? at)
        => new(Class: FlowWaitClasses.NameOf(kind), On: word is null ? null : [word], At: at);

    /// <summary>The entry that says <paramref name="hold"/> began to hold, or where <paramref name="lifted"/> no longer does, at <paramref name="at"/> where that is not its line's moment.</summary>
    private static FlowWaitEntry HoldEntry(FlowWaitHold? hold, bool lifted, DateTimeOffset? at)
        => new(Hold: hold?.Scope ?? string.Empty, Loop: hold?.Loop, On: lifted || hold is null ? null : [hold.Word], At: at);

    /// <summary>The entry that says the word of <paramref name="queue"/> turned to <paramref name="word"/>, up to <paramref name="from"/> where it names one, at <paramref name="at"/> where that is not its line's moment.</summary>
    private static FlowWaitEntry QueueEntry(int queue, string word, string? from, DateTimeOffset? at)
        => new(Queue: queue, On: [word], From: from, At: at);

    /// <summary>The entry that says the place of <paramref name="own"/>'s tree turned to hold past <paramref name="from"/> - past none where that is null - or, where it does not <paramref name="holds"/>, no longer to, at <paramref name="at"/> where that is not its line's moment.</summary>
    private static FlowWaitEntry TreeEntry(FlowStepOwnTree own, bool holds, string? from, DateTimeOffset? at)
        => new(Tree: own.Tree, Claim: own.Claim, On: holds ? [FlowWaits.Claim] : null, From: holds ? from : null, At: at);

    /// <summary>The entry that says the quiet turned to hold, from <paramref name="from"/> where it names one, or no longer to, at <paramref name="at"/> where that is not its line's moment.</summary>
    private static FlowWaitEntry QuietEntry(bool quiet, string? from, DateTimeOffset? at)
        => new(Quiet: quiet, From: from, At: at);
}
