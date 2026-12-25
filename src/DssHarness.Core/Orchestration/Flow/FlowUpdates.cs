using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Json;
using DssHarness.Core.Output;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>What raised a plan update of a run.</summary>
public static class FlowUpdateCauses
{
    /// <summary>A person amended the request the run was started with.</summary>
    public const string Amendment = "amendment";

    /// <summary>A person changed the last answer they gave the run.</summary>
    public const string ChangedAnswer = "changedAnswer";

    /// <summary>
    /// The check that opens a round found what does not pass: the round's items, with those updates owe it, go back to
    /// the planner before any of them begins. No person raises it.
    /// </summary>
    public const string PlanCheck = "planCheck";

    /// <summary>Every cause a plan update is raised by, in the order the report lists them.</summary>
    public static readonly IReadOnlyList<string> All = [Amendment, ChangedAnswer, PlanCheck];
}

/// <summary>How an update's id is spelled: <c>u&lt;n&gt;</c> from 1, in the order taken.</summary>
public static class FlowUpdateIds
{
    /// <summary>What an update's id begins with, before its place.</summary>
    internal const string IdPrefix = "u";

    /// <summary>Whether <paramref name="id"/> is an update's id as this build spells it.</summary>
    public static bool IsId(string? id) => OrchestrationRules.IsNumbered(id, IdPrefix);

    /// <summary>The id the <paramref name="n"/>-th update of a run takes.</summary>
    public static string Of(int n) => OrchestrationRules.Numbered(IdPrefix, n);
}

/// <summary>The kinds a piece of a plan update is: what the update does to one work item.</summary>
public static class FlowUpdatePieceKinds
{
    /// <summary>Work the plan did not have.</summary>
    public const string Added = "added";

    /// <summary>Work the plan had, that is now to be done differently.</summary>
    public const string Changed = "changed";

    /// <summary>Work the plan had, that is withdrawn.</summary>
    public const string Removed = "removed";

    /// <summary>Work under way whose scope the update leaves as it is, and that has to know of the change.</summary>
    public const string Told = "told";

    /// <summary>Every kind a piece is, in the order the report lists them.</summary>
    public static readonly IReadOnlyList<string> All = [Added, Changed, Removed, Told];

    /// <summary>The kinds that carry a work item out: everything but <see cref="Told"/>.</summary>
    public static readonly IReadOnlyList<string> Carried = [Added, Changed, Removed];
}

/// <summary>What a work item is known by: its name, read by the one rule every reader of a plan's items uses.</summary>
public static class FlowWorkItems
{
    /// <summary>
    /// The name of the work item <paramref name="item"/>, where it is an object whose <c>name</c> is a text that is not
    /// blank; null for anything else - a name of another type reads as none, never as a failure of whoever reads it.
    /// </summary>
    /// <param name="item">The work item, as a plan, a piece or a scope holds it.</param>
    public static string? NameOf(JsonNode? item)
        => item is JsonObject held && held["name"] is JsonValue value && value.TryGetValue<string>(out var name) && !string.IsNullOrWhiteSpace(name)
            ? name
            : null;

    /// <summary>
    /// What a work item is named by: its group, over all of the group's rounds, and its name; null for an item with no
    /// name. It is no identity, for work a plan update adds may be named as an item that ended was, and a list made again
    /// may name two items alike: whose work item an instance carries is what its record says
    /// (<see cref="FlowStepRecord.CarriesOn"/>).
    /// Only where an earlier release kept none of that is one named alike all there is to go by.
    /// </summary>
    /// <typeparam name="T">What tells one declared group from another for who asks: its place, or - of ids alone - its path.</typeparam>
    /// <param name="group">The group, as declared.</param>
    /// <param name="name">The item's name (<see cref="NameOf"/>).</param>
    public static (T Group, string Name)? KeyOf<T>(T group, string? name)
        where T : notnull
        => name is null ? null : (group, name);

    /// <summary>
    /// The ids of the issues whose fix the work item <paramref name="item"/> needs, as its <c>needs</c> names them - each
    /// as <c>{run.preExisting}</c> words an issue, each once, in its order; none where it names none. The one reading of
    /// the member, which the plan's check holds to the issues the recovery takes - being fixed or fixed, or joined to one
    /// still being triaged - and the engine holds the item by until each fix has ended (<see cref="FlowIssueHold.NeededBy"/>);
    /// an entry that is not a text that is not blank
    /// reads as none.
    /// </summary>
    /// <param name="item">The work item, as a plan, a piece or an instance of the work-item group holds it.</param>
    public static IReadOnlyList<string> NeedsOf(JsonNode? item)
        => item is JsonObject held && held["needs"] is JsonArray needs
            ? [.. needs.Select(need => need is JsonValue value && value.TryGetValue<string>(out var id) && !string.IsNullOrWhiteSpace(id) ? id : null).OfType<string>().Distinct(StringComparer.Ordinal)]
            : [];

    /// <summary>The paths the work item <paramref name="item"/> may write, as its <c>ownedPaths</c> says them, in its order; none where it says none. An entry that is no text is left out.</summary>
    /// <param name="item">The work item, as a plan, a piece or an instance of the work-item group holds it.</param>
    public static IReadOnlyList<string> OwnedOf(JsonNode? item)
        => (item as JsonObject)?["ownedPaths"] is JsonArray owned
            ? [.. owned.Select(path => path is JsonValue value && value.TryGetValue<string>(out var text) ? text : null).OfType<string>()]
            : [];

    /// <summary>The line that says what the work item <paramref name="item"/> delivers, as its <c>title</c> says it; null where it says none.</summary>
    /// <param name="item">The work item, as a plan, a piece or an instance of the work-item group holds it.</param>
    public static string? TitleOf(JsonNode? item)
        => (item as JsonObject)?["title"] is JsonValue value && value.TryGetValue<string>(out var title) && !string.IsNullOrWhiteSpace(title) ? title : null;
}

/// <summary>
/// One piece of a plan update, as the planning step concluded it and <c>updates.jsonl</c> holds it: what the update
/// does to one work item - adds it, changes it, withdraws it, or tells the work under way - with the planning agent's
/// texts for whoever carries it out, and, once the piece is placed, where it went and what carries it.
/// </summary>
/// <param name="Kind">What the piece is: one of <see cref="FlowUpdatePieceKinds"/>'s names.</param>
/// <param name="Item">
/// The work item, as it now is for <c>added</c> and <c>changed</c>, where it is an item of the updated plan; for
/// <c>removed</c>, the item under the name it had, written for the step that takes it back; null for <c>told</c>.
/// </param>
/// <param name="For">
/// For <c>told</c> alone: the work under way that is to be told, by its spelling, as the planning step's prompt listed it
/// and as the run reads it back (<see cref="FlowInstanceTree.Find"/>); null for every other kind.
/// </param>
/// <param name="Changed">What the update changes for this work; never empty.</param>
/// <param name="Keep">What of the work done stays, where the piece is one that runs.</param>
/// <param name="Undo">What is taken back, where the piece is one that runs.</param>
/// <param name="Instead">What is done in its place, where the piece is one that runs.</param>
/// <param name="Placed">
/// Where the piece was placed: the instance of the work-item group that carries it out - a new one made for it, the one
/// it was given to in the place of its own, the one it joined at the check that opens a round, or the one it ends to be
/// visited again - null until it is placed, and while it is owed to a round that has not opened.
/// </param>
/// <param name="OwedTo">
/// Where a piece was owed that no instance carried when it was placed: the round it joins when that round opens, or the
/// next iteration of the loop around a round that had ended; null where an instance carried it at once. It stays as it
/// was written once the piece joins a round, which <paramref name="Placed"/> then names.
/// </param>
/// <param name="CarriedBy">The visit that carries the piece out - the step that runs in the work-item group's place; null until it is drawn.</param>
/// <param name="Ended">How the piece's work ended, where it has; null until then.</param>
/// <param name="Again">
/// The instance of the work-item group visited again in the place of the one <paramref name="Placed"/> names, where the
/// piece brought that one to rest: it carries the piece's work out, with the agent of the one it replaces; null until it
/// is made, and for every piece that brought nothing to rest.
/// </param>
/// <param name="Withdrawal">
/// Whether the piece, a <c>removed</c> one owed to a round that has not opened (<paramref name="OwedTo"/>), takes its
/// work item out of the list that round opens with - an item of the list the check that opens it was opening it with,
/// or one it opens from had made, or any name while that check is at work, its list not made - which no instance
/// carries: that check drops it from its items where they hold it, the round never expands it and nothing undoes it,
/// for nothing was built. True for such a piece alone; null for every other, and in every record written before it was
/// kept, which reads as before.
/// </param>
public sealed record FlowUpdatePiece(
    string Kind,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] JsonNode? Item = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? For = null,
    string? Changed = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? Keep = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? Undo = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? Instead = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? Placed = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? OwedTo = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? CarriedBy = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? Ended = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? Again = null,
    bool? Withdrawal = null)
{
    /// <summary>The name of the work item the piece is, where it is one; null where it is not.</summary>
    public string? ItemName()
        => Kind == FlowUpdatePieceKinds.Told ? null : FlowWorkItems.NameOf(Item);

    /// <summary>Every instance of the run the piece names: where it was placed, what carries it and what visits it again.</summary>
    public IEnumerable<string> Instances() => ((string?[])[Placed, CarriedBy, Again]).OfType<string>();

    /// <summary>
    /// Whether the piece is work owed still: it was owed to a round when it was placed, has joined none since, has not
    /// ended, and is work - no withdrawal from a round's list (<see cref="IsWithdrawing"/>) - what the check that opens
    /// the next round is handed to join its own items, and what makes the loop around the round run again.
    /// </summary>
    public bool IsOwed => OwedTo is not null && Placed is null && Ended is null && Withdrawal != true;

    /// <summary>
    /// Whether the piece is a withdrawal owed still (<see cref="Withdrawal"/>): the round it is owed to has not opened,
    /// so the check that opens it is handed its name to drop from its items, and the round ends it as it opens without
    /// it. It makes no loop run again: it takes work away, and adds none.
    /// </summary>
    public bool IsWithdrawing => Withdrawal == true && OwedTo is not null && Placed is null && Ended is null;

    /// <summary>
    /// What is wrong with this piece, said of it as its subject: <c>says not what the update changes for its work, and a
    /// piece always does</c>; null when nothing is. The one owner of a piece's shape: the engine reads a planning step's
    /// conclusion by it, <c>validate-plan</c> checks the plan's scope by it, and <c>updates.jsonl</c> is held to it.
    /// </summary>
    public string? Problem()
        => !FlowUpdatePieceKinds.All.Contains(Kind, StringComparer.Ordinal) ? $"is of the kind '{Kind}', and a piece is one of {KindsSaid}"
            : string.IsNullOrWhiteSpace(Changed) ? "says not what the update changes for its work, and a piece always does"
            : Kind == FlowUpdatePieceKinds.Told && string.IsNullOrWhiteSpace(For) ? "is told, and names no work under way: a told piece tells work that is going on"
            : Kind == FlowUpdatePieceKinds.Told && Item is not null ? "is told and holds a work item: it names work under way instead"
            : Kind != FlowUpdatePieceKinds.Told && Item is not JsonObject ? $"is '{Kind}', and holds no work item: a piece that carries a work item out holds one"
            : Kind != FlowUpdatePieceKinds.Told && ItemName() is null ? "holds a work item with no name, and a work item is known by its name"
            : Placed is not null && !FlowInstanceId.IsId(Placed) ? $"is placed in '{Placed}', which is not an instance's id"
            : OwedTo is not null && string.IsNullOrWhiteSpace(OwedTo) ? "is owed to a round, and says not which"
            : CarriedBy is not null && !FlowInstanceId.IsId(CarriedBy) ? $"is carried by '{CarriedBy}', which is not an instance's id"
            : Again is not null && !FlowInstanceId.IsId(Again) ? $"is visited again in '{Again}', which is not an instance's id"
            : Withdrawal is not null && (Withdrawal != true || Kind != FlowUpdatePieceKinds.Removed || OwedTo is null) ? "is a withdrawal, and only a removed piece owed to a round that has not opened takes its item out of that round's list"
            : null;

    /// <summary>
    /// The piece a planning step's conclusion holds in <paramref name="node"/>, read by the one rule of a piece's shape;
    /// null with why where it is none (<see cref="Problem"/>'s words, said of the piece as their subject).
    /// </summary>
    /// <param name="node">One element of the list the <c>amend</c> block's <c>scope</c> yields.</param>
    /// <param name="problem">What is wrong with it, where it is no piece the engine takes; null where it is one.</param>
    public static FlowUpdatePiece? Read(JsonNode? node, out string? problem)
    {
        if (node is not JsonObject held || held["kind"] is not JsonValue kind || !kind.TryGetValue<string>(out var what))
        {
            problem = $"is of the wrong shape: it is no object with a kind, and a piece is one of {KindsSaid}";
            return null;
        }

        string? Text(string member) => held[member] is JsonValue text && text.TryGetValue<string>(out var written) ? written : null;

        var piece = new FlowUpdatePiece(what, held["item"]?.Copy(), Text("for"), Text("changed"), Text("keep"), Text("undo"), Text("instead"));
        problem = piece.Problem();
        return problem is null ? piece : null;
    }

    /// <summary>
    /// What is wrong with <paramref name="pieces"/> as one update's, said with the pieces as its subject - <c>name the
    /// work item 'one' twice, and a work item is named by one piece of an update</c> - where two of them name one work
    /// item; null where none is named twice. The one owner of the rule and its words: the check of a plan's scope, the
    /// engine's reading of it and <c>updates.jsonl</c> are each held to it, each naming the pieces its own way.
    /// </summary>
    /// <param name="pieces">The pieces of one update.</param>
    public static string? NamedTwice(IEnumerable<FlowUpdatePiece> pieces)
        => pieces.Select(piece => piece.ItemName()).OfType<string>().GroupBy(name => name, StringComparer.Ordinal).FirstOrDefault(named => named.Count() > 1)?.Key is { } twice
            ? $"name the work item '{twice}' twice, and a work item is named by one piece of an update"
            : null;

    /// <summary>The kinds a piece is, as every sentence about a piece's kind says them.</summary>
    private static string KindsSaid => ReportText.Listed(FlowUpdatePieceKinds.All.Select(kind => $"'{kind}'"), "or");
}

/// <summary>
/// Who a plan update told something, and how: one reason step, what it was told - the pieces that named its work -
/// and the way it reached it, <c>by a message into its conversation</c>, <c>with the answer</c> or <c>in its
/// prompt</c>.
/// </summary>
/// <param name="Who">The step instance that was told.</param>
/// <param name="What">What it was told, as the entry names it.</param>
/// <param name="How">The way it reached it.</param>
public sealed record FlowUpdateTold(string Who, string What, string How)
{
    /// <summary>How a message posted into the conversation the step's attempt was in, and taken by it, is said.</summary>
    public const string ByMessage = "by a message into its conversation";

    /// <summary>
    /// How a telling a later prompt holds is said: the attempt's conversation had ended, or its run never took the message
    /// (<see cref="FlowTelling.Untold"/>).
    /// </summary>
    public const string InItsPrompt = "in its prompt";
}

/// <summary>
/// A told piece a plan update could not deliver: the work it named, and why nothing was told - the work had ended
/// meanwhile, or ended for a plan update, no reason step was at work in it though it had not ended, or it is no id of the
/// run. A step that goes on there, or starts in it later, has it in its prompt, where one does: never in work that is over
/// for an update, where nothing goes on.
/// </summary>
/// <param name="For">The work the piece named.</param>
/// <param name="Why">Why nothing was told.</param>
public sealed record FlowNotDelivered(string For, string Why);

/// <summary>
/// One plan update a run has taken, as <c>updates.jsonl</c> holds it: its id, what raised it, and where it stands. Of
/// what raised it, an amendment holds its text, when it was made and through what; a changed answer holds the id of
/// the question whose answer was changed with the answer before and the answer now; a plan check holds the check that
/// raised it - the check that opens a round - and the problems it found, and needs neither a person nor a window. Of
/// where it stands, an update taken where no plan holds it yet is <see cref="FlowUpdateStates.DoneAtOnce"/>; one taken
/// where a plan has is <see cref="FlowUpdateStates.UnderWay"/> - the run held from the raise of the step the <c>amend</c>
/// block names, which plans it, its instance named here while one does - until the updated plan stands (<see cref="FlowUpdateStates.Done"/>) or its
/// planning was given up (<see cref="FlowUpdateStates.Failed"/>, saying why no plan holds the change); one the run
/// cannot take is <see cref="FlowUpdateStates.Refused"/>.
/// </summary>
/// <param name="Id">The update's id: <c>u&lt;n&gt;</c>, in the order taken.</param>
/// <param name="Cause">What raised it: an <c>amendment</c> or a <c>changedAnswer</c>.</param>
/// <param name="State">Where the update stands: <c>queued</c>, <c>underWay</c>, <c>done</c>, <c>failed</c> or <c>refused</c> - a person's disagreement their way was turned down in among the refused.</param>
/// <param name="TakenAt">When the update was taken into this file.</param>
/// <param name="Amendment">The amendment's text, in the person's words; null for every other cause.</param>
/// <param name="Through">How the person gave it: <c>amend-orchestrator-request</c>, <c>answer-orchestrator</c> or <c>front-end</c>.</param>
/// <param name="Question">The id of the question whose answer was changed, where one was; null for every other cause.</param>
/// <param name="FromAnswer">The answer as it stood, in the word the person saw (<see cref="FlowAnswerEntry.Shown"/>), where one was changed; null for every other cause.</param>
/// <param name="ToAnswer">The answer as it was changed to, in the word the person gave - what the run carries out for it is its question's record's -, where one was; null for every other cause.</param>
/// <param name="Inbox">
/// The id of the <c>inbox.json</c> entry the change was handed over under, to an engine running the run; null where
/// none was, so an entry the run's records hold is never weighed again.
/// </param>
/// <param name="Check">
/// The instance of the check that raised it, where one did - the check that opens a round, paused until the updated
/// plan stands; null for every other cause.
/// </param>
/// <param name="Problems">What the check found, each problem as its output holds it; null for every other cause.</param>
/// <param name="Why">What the run says of the update where its state alone cannot: why one was refused, or given up.</param>
/// <param name="Step">
/// The instance of the step the <c>amend</c> block names that plans this update; null while no visit plans it - until the
/// run has raised one, and again once that visit plans it no more and the next is still to be raised. How that visit ended is its own step's record, which this entry names and does not copy.
/// </param>
/// <param name="Then">
/// The step the <c>amend</c> block's <c>then</c> names, written once the update's redirect to it is decided - after the
/// redirect's own write, which is the decision: a resume that finds the redirect owed, or the question it asked of open
/// agents open or answered - a <c>no</c> that gave it up before this was written among them - and this null reads the
/// then decided and writes it, and one written here is the then decided whatever the records hold beside it, for every
/// release from 0.7.0 on writes the redirect before this names it, and an entry waits for a redirect whose write failed
/// (<c>FlowRunRecords.WaitForTheState</c>); null until one was, and where the block names none.
/// </param>
/// <param name="Text">The text given with a changed answer, where its question takes one; null where none was.</param>
/// <param name="Idea">The person's own words, where the answer now is what their idea became; null otherwise.</param>
/// <param name="Because">Why their idea became it; null where it is none.</param>
/// <param name="Pieces">
/// Each piece of the update as it was placed: what it is, its work item, where it went and what carries it - written
/// as the updated plan stood, before the update was done; empty where the planning concluded no piece.
/// </param>
/// <param name="Told">Who was told what, and how: each reason step a piece of the update told, with the way it reached it.</param>
/// <param name="NotConcerned">Each reason step that was in flight when the pieces were placed and that no piece named: sent nothing.</param>
/// <param name="NotDelivered">Each told piece that could not be delivered, with why (<see cref="FlowNotDelivered"/>): the work it named had ended, or ended for a plan update, no reason step was at work in it, or it is no id of the run.</param>
/// <param name="AddedIteration">
/// What the update added for its work, where it added one, by its id: the iteration it added at a loop's bound (spelt
/// <c>rounds#3</c>), or the round it added to a work-item group with no loop around it - the group's visit that runs it
/// (spelt <c>build.items+2</c>); null where it added none.
/// </param>
/// <param name="AskedAtBound">
/// The loop whose bound question carries the work the update owes it, where the run had been given every iteration
/// <c>amend.maxAddedIterations</c> allows when the work was owed: no iteration is added for it, the loop reaches its
/// bound and asks whatever its until says, and the person's answer decides whether the loop runs on to carry it.
/// Written once that question is asked, never before, so no later session runs again a loop its answer ended; null
/// where no loop was asked for it.
/// </param>
/// <param name="AddedWithdrawnBy">
/// The update that took back the iteration or round <paramref name="AddedIteration"/> names before it opened: its
/// withdrawal left this update owing nothing, so nothing is owed that iteration or round - it is never made, never
/// counted against <c>amend.maxAddedIterations</c>, and a loop's bound reads as it did before it was added. Null where
/// none was taken back, and in every record written before it was kept, which reads as before.
/// </param>
/// <param name="CheckedAgain">
/// The visit of the check that opens a round whose list this update changed: it was handed what updates owed that
/// round, which this update withdrew from, changed or added to before the round opened from it, so the check is drawn again with
/// every step its scope runs after it - as a redirect to it draws them - and the round opens with what the updates owe it
/// now. Written before the redirect is decided, as the update ends or as the round is about to open, whichever comes first;
/// null where the update changed nothing a check was handed, and in every record written before it was
/// kept, which reads as before. What the report says: whether a check is drawn again is read of what it was handed
/// (<see cref="FlowStepRecord.Joined"/>).
/// </param>
/// <param name="Disagreement">
/// Where the amendment is a person's disagreement with how one work item is being done: the item, what the planning step
/// judged of their way before it planned anything, and the question it came to or was given to; null for every other.
/// </param>
public sealed record FlowUpdateEntry(
    string Id,
    string Cause,
    string State,
    [property: JsonConverter(typeof(FlowTimeConverter))] DateTimeOffset TakenAt,
    string? Amendment = null,
    string? Through = null,
    string? Question = null,
    string? FromAnswer = null,
    string? ToAnswer = null,
    string? Inbox = null,
    string? Check = null,
    IReadOnlyList<string>? Problems = null,
    string? Why = null,
    string? Step = null,
    string? Then = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? Text = null,
    IReadOnlyList<FlowUpdatePiece>? Pieces = null,
    IReadOnlyList<FlowUpdateTold>? Told = null,
    IReadOnlyList<string>? NotConcerned = null,
    IReadOnlyList<FlowNotDelivered>? NotDelivered = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? AddedIteration = null,
    string? AskedAtBound = null,
    string? AddedWithdrawnBy = null,
    string? CheckedAgain = null,
    string? Idea = null,
    string? Because = null,
    FlowDisagreement? Disagreement = null) : IRecordEntry
{
    /// <summary>A changed answer as every telling of it says it: the answer before, and the one now, in the person's own words where they gave those.</summary>
    internal string ChangeSaid()
        => $"question '{Question}' was answered '{FromAnswer}' and is answered "
            + (Idea is { } words ? $"now in the person's own words, \"{words}\", which became '{ToAnswer}'" : $"'{ToAnswer}' now")
            + (string.IsNullOrWhiteSpace(Text) ? null : $", with: {Text}");

    /// <summary>
    /// Whether the person decided it at the question their disagreement was put to them in - their way all the same, or an
    /// idea of theirs: it is carried out whatever <c>amend.maxAddedIterations</c> says, in a round of its own where the run
    /// has none left, and that round counts against nothing.
    /// </summary>
    [JsonIgnore]
    public bool IsThePersonsWord => Disagreement is { IsFirst: false };

    /// <summary>
    /// The pieces, as the run holds them from the moment the entry is made (<see cref="FlowUpdatePieces"/>), whatever list
    /// they came in - the document an earlier release kept the updates in among them - so a question of the update whole is
    /// one look from the first one asked; null where none are decided.
    /// </summary>
    public IReadOnlyList<FlowUpdatePiece>? Pieces
    {
        get;
        init => field = AsHeld(value);
    } = AsHeld(Pieces);

    private static FlowUpdatePieces? AsHeld(IReadOnlyList<FlowUpdatePiece>? pieces) => pieces is null ? null : FlowUpdatePieces.Over(pieces);

    /// <summary>Each piece of the update, as it was placed; empty where the planning concluded no piece.</summary>
    public IReadOnlyList<FlowUpdatePiece> ThePieces => Pieces ?? [];

    /// <summary>Whether a piece of the update is owed still (<see cref="FlowUpdatePiece.IsOwed"/>): one look at what its pieces carry on, however many it holds.</summary>
    internal bool OwesAPiece => FlowUpdatePieces.AnyOwed(ThePieces);

    /// <summary>
    /// Every told piece of the update that names one of <paramref name="work"/> (<see cref="ToldIdOf"/>), in the order
    /// placed: one look for each id, whatever pieces the update has (<see cref="FlowUpdatePieces.ToldTo"/>) - so a step is
    /// told what names its work, its own instance or one around it (<see cref="FlowInstanceTree.WorkIdsOf"/>), never by
    /// asking every told piece whether it does.
    /// </summary>
    /// <param name="work">The ids of the work asked of.</param>
    /// <param name="ids">The run's instances.</param>
    internal IReadOnlyList<FlowUpdatePiece> ToldTo(IReadOnlyList<string> work, FlowInstanceTree ids)
    {
        ArgumentNullException.ThrowIfNull(work);
        ArgumentNullException.ThrowIfNull(ids);
        return FlowUpdatePieces.ToldTo(ThePieces, work, ids);
    }

    /// <summary>
    /// The id of the work a told piece names: its <c>for</c>, read by <paramref name="ids"/>'s
    /// <see cref="FlowInstanceTree.IdFor"/>, which reads a spelling the same however the run grows; null for a piece of
    /// another kind, or whose <c>for</c> is no spelling. The one reading of it, which every ask of what work is told finds by.
    /// </summary>
    /// <param name="piece">A piece of an update.</param>
    /// <param name="ids">The run's instances.</param>
    internal static string? ToldIdOf(FlowUpdatePiece piece, FlowInstanceTree ids)
        => piece.Kind == FlowUpdatePieceKinds.Told && piece.For is { } given ? ids.IdFor(given) : null;

    /// <summary>
    /// The iteration or round this update added that stands: <see cref="AddedIteration"/>, where no later update took it
    /// back before it opened (<see cref="AddedWithdrawnBy"/>); null otherwise. The one reading every count of the
    /// iterations updates added, and every reading of a round an update added that is still to open, makes.
    /// </summary>
    public string? StandingIteration => AddedWithdrawnBy is null ? AddedIteration : null;

    /// <summary>What is wrong with this entry; null when nothing is.</summary>
    public string? Problem()
        => !FlowUpdateIds.IsId(Id) ? $"'{Id}' is not an update's id"
            : !FlowUpdateCauses.All.Contains(Cause, StringComparer.Ordinal) ? $"'{Cause}' is not what raises a plan update"
            : !FlowUpdateStates.All.Contains(State, StringComparer.Ordinal) ? $"'{State}' is not a state an update stands in"
            : Cause == FlowUpdateCauses.Amendment && string.IsNullOrWhiteSpace(Amendment) ? "an amendment is recorded with its text, and its text is empty"
            : Cause == FlowUpdateCauses.ChangedAnswer && !FlowQuestionIds.IsWellFormed(Question) ? $"'{Question}' is not a question's id"
            : Cause == FlowUpdateCauses.ChangedAnswer && (string.IsNullOrWhiteSpace(FromAnswer) || string.IsNullOrWhiteSpace(ToAnswer)) ? "a changed answer is recorded with the answer before and the answer now"
            : Cause == FlowUpdateCauses.PlanCheck && (Check is not { } check || !FlowInstanceId.IsId(check)) ? $"'{Check}' is not an instance's id"
            : Cause == FlowUpdateCauses.PlanCheck && (Problems is not { Count: > 0 } || Problems.Any(problem => string.IsNullOrWhiteSpace(problem))) ? "a plan check is recorded with the problems it found, and it holds none"
            : Cause != FlowUpdateCauses.PlanCheck && Check is not null ? "it names the check that raised it, and it was no plan check that did"
            : Cause != FlowUpdateCauses.Amendment && Disagreement is not null ? "it holds a disagreement, and it is no amendment"
            : Disagreement?.Problem() is { } disagreeing ? disagreeing
            : State == FlowUpdateStates.Refused && string.IsNullOrWhiteSpace(Why) ? "it says not why it was refused"
            : Inbox is not null && string.IsNullOrWhiteSpace(Inbox) ? "it names no inbox entry"
            : Step is not null && !FlowInstanceId.IsId(Step) ? $"'{Step}' is not an instance's id"
            : FlowUpdatePieces.Since(this, before: null)?.Problem(before: null) is { } wrong ? wrong
            : Told?.Any(told => !FlowInstanceId.IsId(told.Who) || string.IsNullOrWhiteSpace(told.What) || string.IsNullOrWhiteSpace(told.How)) == true ? "one it told holds no step, nothing told or no way it reached it"
            : Told?.GroupBy(told => told.Who, StringComparer.Ordinal).Any(group => group.Count() > 1) == true ? "one step was told twice by one update"
            : NotConcerned?.Any(concerned => !FlowInstanceId.IsId(concerned)) == true ? "one it names as not concerned is not an instance's id"
            : NotDelivered?.Any(not => string.IsNullOrWhiteSpace(not.For) || string.IsNullOrWhiteSpace(not.Why)) == true ? "one not delivered names neither the work nor why"
            : AddedIteration is not null && !FlowInstanceId.IsId(AddedIteration) ? $"'{AddedIteration}' is not an instance's id"
            : AskedAtBound is not null && !FlowInstanceId.IsId(AskedAtBound) ? $"'{AskedAtBound}' is not an instance's id"
            : AddedWithdrawnBy is not null && (!FlowUpdateIds.IsId(AddedWithdrawnBy) || AddedIteration is null) ? $"it names '{AddedWithdrawnBy}' as taking back what it added, and it is no update's id or the update added nothing"
            : CheckedAgain is not null && !FlowInstanceId.IsId(CheckedAgain) ? $"'{CheckedAgain}' is not an instance's id"
            : null;

    /// <summary>The piece of this update that names the work item <paramref name="name"/>, where one does; null where none does.</summary>
    public FlowUpdatePiece? PieceOf(string name) => Pieces is { } pieces ? FlowUpdatePieces.Over(pieces).Of(name) : null;

    /// <summary>
    /// This update with the piece that names the work item <paramref name="name"/> as <paramref name="rewrite"/> makes it:
    /// itself where none names it, or the piece stays as it was. The one way a piece of an update is changed, at the cost of
    /// that piece, however many the update holds.
    /// </summary>
    /// <param name="name">The work item's name.</param>
    /// <param name="rewrite">How the piece is rewritten.</param>
    public FlowUpdateEntry WithPiece(string name, Func<FlowUpdatePiece, FlowUpdatePiece> rewrite)
        => Pieces is { } pieces && FlowUpdatePieces.Over(pieces) is var held && held.With(name, rewrite) is var now && !ReferenceEquals(now, held) ? this with { Pieces = now } : this;

    /// <summary>
    /// Every instance of the run the entry names, as its members hold them: the check that raised it, the step that plans
    /// it, the iteration or round it added, the loop asked at its bound, the check drawn again, where each piece was
    /// placed, what carries it and what visits it again, each step told and each not concerned - the one list of them
    /// their record links (<see cref="FlowUpdatesFile.Put"/>). What a told piece's <c>for</c> names is not among them: a
    /// planning step gave it, as it was shown the work - by its spelling - and the run reads it by that spelling.
    /// </summary>
    public IEnumerable<string> Instances()
    {
        foreach (var named in (string?[])[Check, Step, AddedIteration, AskedAtBound, CheckedAgain])
        {
            if (named is not null)
            {
                yield return named;
            }
        }

        foreach (var named in ThePieces.SelectMany(piece => piece.Instances()))
        {
            yield return named;
        }

        foreach (var told in Told ?? [])
        {
            yield return told.Who;
        }

        foreach (var concerned in NotConcerned ?? [])
        {
            yield return concerned;
        }
    }

    /// <summary>
    /// What this update, under way, does to the run, as every line a person reads says it: the run is held while the step
    /// that plans it does, named by its spelling - or that step is still to be raised, where the group it is in is to run
    /// again, and the run is held by nothing until it is. The one owner of those words.
    /// </summary>
    /// <param name="ids">The run's instances (<see cref="FlowInstanceTree"/>), which spell the step that plans it.</param>
    public string HoldSaid(FlowInstanceTree ids)
        => Step is { } planning ? $"the run is held while '{ids.Spelt(planning)}' plans it" : "its planning step is still to be raised";

    /// <summary>
    /// How the run took this update, as the person who handed it over reads it: queued behind the update under way,
    /// under way (<see cref="HoldSaid"/>), or done at once where no plan held it yet.
    /// </summary>
    /// <param name="ids">The run's instances (<see cref="FlowInstanceTree"/>), which spell the step that plans it.</param>
    public string HowTaken(FlowInstanceTree ids)
        => State switch
        {
            FlowUpdateStates.Queued => $"it is recorded as update {Id}, queued behind the update under way, and planned when that one is done",
            FlowUpdateStates.UnderWay => $"it is update {Id}, {(Step is null ? "under way" : "being planned")}: {HoldSaid(ids)}",
            FlowUpdateStates.Done => $"it is update {Id}, done at once, for no plan held it yet: every step that starts reads the request with its amendments",
            _ => $"it is update {Id}, {State}",
        };
}

/// <summary>The states a plan update stands in.</summary>
public static class FlowUpdateStates
{
    /// <summary>Recorded, and waiting for the run to be gone on with; nothing of it has been taken yet.</summary>
    public const string Queued = "queued";

    /// <summary>Taken, and planned or still to be: the run is held from the raise of the step that plans it until the plan stands or is given up.</summary>
    public const string UnderWay = "underWay";

    /// <summary>Done: its pieces are placed and what it changed stands.</summary>
    public const string Done = "done";

    /// <summary>Failed: its planning was given up, and no plan holds the change.</summary>
    public const string Failed = "failed";

    /// <summary>Refused: the run did not take it, and what it says is in its <c>why</c>.</summary>
    public const string Refused = "refused";

    /// <summary>
    /// Done the moment it was taken, for no plan held it: every step that starts reads the change. Where a plan has
    /// begun, an update is planned by the step the <c>amend</c> block names and ends <see cref="Done"/> when the
    /// updated plan stands.
    /// </summary>
    public const string DoneAtOnce = Done;

    /// <summary>Every state an update stands in, in the order the report lists them.</summary>
    public static readonly IReadOnlyList<string> All = [Queued, UnderWay, Done, Failed, Refused];
}

/// <summary>
/// The one owner of what a plan update is: every update the run has taken, in the order taken, with what raised it, word
/// for word, and where it stands. Created empty with the run, under the run's own section, outside every directory an agent
/// may write, and kept as a log of its changes, <c>updates.jsonl</c> (<see cref="FlowUpdatesChange"/>); an earlier release
/// kept this record whole, in <c>updates.json</c>. The request the run was started with is never rewritten: it stays in
/// <c>steps.jsonl</c>, and every prompt and expression that reads the input reads the value as given with each
/// amendment of this record under it (<see cref="FlowAmendedInput"/>).
/// </summary>
/// <param name="Schema">The record's schema whole, 1, which a document of an earlier release says; a log of its changes says its own.</param>
/// <param name="Run">The run's name.</param>
/// <param name="UpdatedAt">When its last change was written; the least time there is where none was.</param>
/// <param name="Updates">Every update in the order taken, whatever its state.</param>
public sealed record FlowUpdatesFile(
    int Schema,
    string Run,
    [property: JsonConverter(typeof(FlowTimeConverter))] DateTimeOffset UpdatedAt,
    IReadOnlyList<FlowUpdateEntry> Updates) : IOwnedRecord<FlowUpdatesFile, FlowUpdatesChange>
{
    /// <summary>Every update in the order taken, as the record holds them: what each question of it is asked of and each change carries on, read here alone.</summary>
    private readonly IReadOnlyList<FlowUpdateEntry> _held = Updates;

    /// <summary>
    /// Every update in the order taken, whatever its state: each read of it a step of work (<see cref="Work.Looked"/>), so
    /// whatever looks through every update - where a question of the record's own, found by what answers it, would do -
    /// counts as the work it is wherever a test counts the engine's.
    /// </summary>
    public IReadOnlyList<FlowUpdateEntry> Updates
    {
        get => Work.Looked(_held);
        init => _held = value;
    }

    /// <summary>
    /// The updates put since <paramref name="before"/>, an earlier record of the same run - each changed or added, in the order
    /// taken: told by the changes made since, a step each, where this record was made of that one, and read entry by entry
    /// where it was not (<see cref="RecordEntries{T}.PutSince"/>).
    /// </summary>
    /// <param name="before">The record as it stood before.</param>
    internal IReadOnlyList<FlowUpdateEntry> PutSince(FlowUpdatesFile before)
    {
        ArgumentNullException.ThrowIfNull(before);
        return RecordEntries<FlowUpdateEntry>.Over(_held).PutSince(RecordEntries<FlowUpdateEntry>.Over(before._held));
    }

    /// <summary>
    /// This record, read of the document a release up to 0.7.2 kept, as this release says it: each changed answer in the words
    /// its question's kind takes now (<see cref="FlowQuestions.NowSaid"/>).
    /// </summary>
    /// <param name="kindOf">The kind of a question, by its id: asked only where an answer may be said otherwise now.</param>
    internal FlowUpdatesFile OfAnEarlierRelease(Func<string?, string?> kindOf)
        => _held.Any(Renamed)
            ? this with
            {
                Updates = [.. _held.Select(update => Renamed(update) && kindOf(update.Question) is { } kind
                    ? update with { FromAnswer = FlowQuestions.NowSaid(kind, update.FromAnswer), ToAnswer = FlowQuestions.NowSaid(kind, update.ToAnswer) }
                    : update)],
            }
            : this;

    private static bool Renamed(FlowUpdateEntry update) => FlowQuestions.MayBeRenamed(update.FromAnswer) || FlowQuestions.MayBeRenamed(update.ToAnswer);

    /// <summary>The updates, each in the place its id says: the next is given the id after the last (<see cref="NextId"/>), so none is ever taken over another.</summary>
    internal static readonly NumberedEntries<FlowUpdateEntry> ById = new(FlowUpdateIds.IdPrefix);

    /// <summary>The updates by the inbox entry each was handed over under.</summary>
    private KeptIndex<FlowUpdateEntry, string> _took;

    /// <summary>The updates by the state each stands in.</summary>
    private KeptIndex<FlowUpdateEntry, string> _in;

    /// <summary>The updates by the iteration or round each added that stands.</summary>
    private KeptIndex<FlowUpdateEntry, string> _added;

    /// <summary>The updates by every question of the record's own the engine asks as it goes on, each key saying its kind (<see cref="AskedBy"/>).</summary>
    private KeptIndex<FlowUpdateEntry, string> _asked;

    /// <summary>The plan checks' updates by the opening of the round each check raised its update at (<see cref="RaisedAtOpening"/>).</summary>
    private KeptIndex<FlowUpdateEntry, string> _openings;

    /// <summary>The updates by the loop each added an iteration to that stands (<see cref="AddedTo"/>).</summary>
    private KeptIndex<FlowUpdateEntry, string> _addedTo;

    /// <summary>The updates done by the id of the work each told piece of theirs names (<see cref="ToldTo"/>).</summary>
    private KeptIndex<FlowUpdateEntry, string> _toldTo;

    /// <summary>The updates done by each work item a piece of theirs names (<see cref="Naming"/>).</summary>
    private KeptIndex<FlowUpdateEntry, string> _naming;

    /// <summary>The updates whose added iteration or round was taken back, by why a step drawn for it ended (<see cref="TakenBackFor"/>).</summary>
    private KeptIndex<FlowUpdateEntry, string> _takenBackFor;

    /// <summary>
    /// In a run this build began, whose instances are keys, the link of each instance an update ever named
    /// (<see cref="FlowUpdateEntry.Instances"/>) and of each those stand in, up to the run's top, each once: so a reader
    /// holds and spells what the record names from the record alone (<see cref="FlowInstanceTree.Of"/>) - an iteration or a
    /// round an update added before it opened, which no step record holds yet, and a piece placed in an item that opened
    /// after the state the reader read before it. Null where none named one, and in a run an earlier release
    /// began, whose ids are their spellings.
    /// </summary>
    public IReadOnlyList<FlowInstanceLink>? Links { get; init; }

    /// <summary>What is wrong with this record read whole; null when nothing is.</summary>
    public string? Problem()
        => new SchemaAlone(Schema).Problem(1)
            ?? (string.IsNullOrWhiteSpace(Run) ? "it names no run"
            : Whole()?.Problem(Begun(Run)));

    /// <summary>The schema the log of its changes says.</summary>
    static int ILoggedRecord<FlowUpdatesFile, FlowUpdatesChange>.LogSchema => 2;

    /// <summary>The record of a run before any update.</summary>
    /// <param name="run">The run's name.</param>
    public static FlowUpdatesFile Begun(string run) => new(1, run, default, []);

    /// <summary>
    /// The record with <paramref name="line"/> taken in: each update it names over the one of its id, or after the last, with
    /// the pieces it held, each piece the line puts in its place among its update's, and each link after the last.
    /// </summary>
    /// <param name="line">The change, which may follow what the record holds (<see cref="FlowUpdatesChange.Problem"/>).</param>
    public FlowUpdatesFile With(FlowUpdatesChange line)
    {
        ArgumentNullException.ThrowIfNull(line);

        var changed = new OrderedDictionary<string, FlowUpdateEntry>(StringComparer.Ordinal);

        foreach (var own in line.Put ?? [])
        {
            changed[own.Id] = own with { Pieces = Of(own.Id)?.Pieces };
        }

        foreach (var pieces in line.Pieces ?? [])
        {
            var update = changed.GetValueOrDefault(pieces.Update) ?? Of(pieces.Update)!;
            changed[update.Id] = update with { Pieces = FlowUpdatePieces.With(update.Pieces, pieces) };
        }

        return With(line.At, [.. changed.Values], line.Links ?? []);
    }

    /// <summary>The record with each of <paramref name="put"/>, whole, over the update of its id or after the last, and each of <paramref name="links"/> after the last.</summary>
    private FlowUpdatesFile With(DateTimeOffset at, IReadOnlyList<FlowUpdateEntry> put, IReadOnlyList<FlowInstanceLink> links)
    {
        var updates = RecordEntries<FlowUpdateEntry>.Over(_held).With([], put);

        return this with
        {
            UpdatedAt = at,
            Updates = updates,
            Links = links.Count > 0 ? RecordEntries<FlowInstanceLink>.Over(Links ?? []).With([], links) : Links,
            _took = _took.With(_held, updates, updates.PlacesOf(put)),
            _in = _in.With(_held, updates, updates.PlacesOf(put)),
            _added = _added.With(_held, updates, updates.PlacesOf(put)),
            _asked = _asked.With(_held, updates, updates.PlacesOf(put)),
            _openings = _openings.With(_held, updates, updates.PlacesOf(put)),
            _addedTo = _addedTo.With(_held, updates, updates.PlacesOf(put)),
            _toldTo = _toldTo.With(_held, updates, updates.PlacesOf(put)),
            _naming = _naming.With(_held, updates, updates.PlacesOf(put)),
            _takenBackFor = _takenBackFor.With(_held, updates, updates.PlacesOf(put)),
        };
    }

    /// <summary>Every update and every link of the record as one change; null where it holds none.</summary>
    public FlowUpdatesChange? Whole() => Change(_held, _ => null, Links ?? []);

    /// <summary>
    /// The updates taken or changed since <paramref name="before"/> - what each says of itself where that changed, and each
    /// piece of it that did - and the instances first named, as one change; null where there were none.
    /// </summary>
    /// <param name="before">The record before.</param>
    public FlowUpdatesChange? Since(FlowUpdatesFile before)
    {
        ArgumentNullException.ThrowIfNull(before);

        return Change(
            RecordEntries<FlowUpdateEntry>.Over(_held).PutSince(RecordEntries<FlowUpdateEntry>.Over(before._held)),
            before.Of,
            RecordEntries<FlowInstanceLink>.Over(Links ?? []).PutSince(RecordEntries<FlowInstanceLink>.Over(before.Links ?? [])));
    }

    /// <summary>
    /// What <paramref name="updates"/> say that <paramref name="before"/> did not, with <paramref name="links"/>, as one
    /// change; null where that is nothing. An update's pieces are entries of their own beside what it says of itself, so one
    /// that changes is said alone, and what the update says is said again only where it is another: two that hold the very
    /// same members, as one whose pieces alone changed does, are told the same by those, and what they say is written out to
    /// be compared only where they hold others - so a piece put costs nothing of the update's own text.
    /// </summary>
    private FlowUpdatesChange? Change(IReadOnlyList<FlowUpdateEntry> updates, Func<string, FlowUpdateEntry?> before, IReadOnlyList<FlowInstanceLink> links)
    {
        List<FlowUpdateEntry> put = [];
        List<FlowPiecesChange> pieces = [];

        foreach (var update in updates)
        {
            var was = before(update.Id);
            var said = was is null ? null : was with { Pieces = null };
            var own = update with { Pieces = null };

            if (said is null || said != own && !RecordEntries<FlowUpdateEntry>.IsWrittenAs(said, own))
            {
                put.Add(own);
            }

            if (FlowUpdatePieces.Since(update, was?.Pieces) is { } changed)
            {
                pieces.Add(changed);
            }
        }

        return put.Count + pieces.Count + links.Count == 0
            ? null
            : new(UpdatedAt, put.Count == 0 ? null : put, links.Count == 0 ? null : links, pieces.Count == 0 ? null : pieces);
    }

    /// <summary>
    /// This record with each of <paramref name="put"/> as it is to stand - an update the run takes after the last, one it
    /// took before in its place - and, in a run this build began, the link of each instance they name and of each those
    /// stand in: an instance in the order named, then up from it to the first one linked already
    /// (<see cref="Links"/>, <see cref="FlowInstanceTree.LinkOf"/>), around which each is linked too; none where the run's
    /// instances are spelt, as an earlier release's run goes on. The one way an update is put: one step of work for each
    /// link it adds and one for each id what changed of it names, whatever the record holds, and itself where nothing of
    /// any update changed.
    /// </summary>
    /// <param name="put">The updates.</param>
    /// <param name="ids">The run's instances, as the engine holds them.</param>
    public FlowUpdatesFile Put(IReadOnlyList<FlowUpdateEntry> put, FlowInstanceTree ids)
    {
        ArgumentNullException.ThrowIfNull(put);
        ArgumentNullException.ThrowIfNull(ids);

        if (Change(put, Of, []) is not { } changed)
        {
            return this;
        }

        var linked = RecordEntries<FlowInstanceLink>.Over(Links ?? []);
        var added = new HashSet<string>(StringComparer.Ordinal);
        var links = new List<FlowInstanceLink>();

        foreach (var (_, named) in ids.Keyed ? changed.Named() : [])
        {
            Work.Step();

            for (var id = named; id is not null && linked.Of(id) is null && added.Add(id); id = links[^1].Parent)
            {
                Work.Step();
                var (parent, mark) = ids.LinkOf(id);
                links.Add(new FlowInstanceLink(id, parent, mark));
            }
        }

        return With(UpdatedAt, put, links);
    }

    /// <summary>The update of <paramref name="id"/>; null where the run took none of it.</summary>
    /// <param name="id">The update's id.</param>
    public FlowUpdateEntry? Of(string id)
        => _held is RecordEntries<FlowUpdateEntry> entries ? entries.Of(id) : Asked().Of([Asking.Id + id]).FirstOrDefault();

    /// <summary>The updates of each of <paramref name="ids"/> the run took, in the order taken, each once: one look for each id, whatever the record holds.</summary>
    /// <param name="ids">The updates' ids; none where null.</param>
    public IReadOnlyList<FlowUpdateEntry> Named(IEnumerable<string>? ids)
        => ids is null ? [] : Asked().Of(ids.Select(id => Asking.Id + id));

    /// <summary>The newest update that stands in <paramref name="state"/>; null where none does. One look, whatever the record holds.</summary>
    /// <param name="state">One of <see cref="FlowUpdateStates.All"/>.</param>
    public FlowUpdateEntry? NewestIn(string state)
        => _in.Of(_held, static update => [update.State]).NewestFirst(state).FirstOrDefault();

    /// <summary>Every update raised by <paramref name="cause"/>, one of <see cref="FlowUpdateCauses"/>'s names, in the order taken.</summary>
    /// <param name="cause">The cause.</param>
    public IReadOnlyList<FlowUpdateEntry> OfCause(string cause) => Asked().Of([Asking.Cause + cause]);

    /// <summary>Every update that changes the answer of the set <paramref name="question"/>, whatever became of it, in the order taken: what a set changed one time is read against (<see cref="FlowAnswerRules.ChangedAlready"/>).</summary>
    /// <param name="question">The set's question id.</param>
    public IReadOnlyList<FlowUpdateEntry> Changing(string question) => Asked().Of([Asking.Changing + question]);

    /// <summary>Every update done that holds a piece owed still (<see cref="FlowUpdatePiece.IsOwed"/>), in the order taken.</summary>
    public IReadOnlyList<FlowUpdateEntry> Owing() => Asked().Of([Asking.Owing]);

    /// <summary>Every update done that holds a withdrawal owed still (<see cref="FlowUpdatePiece.IsWithdrawing"/>), in the order taken.</summary>
    public IReadOnlyList<FlowUpdateEntry> Withdrawing() => Asked().Of([Asking.Withdrawing]);

    /// <summary>
    /// Every update done that holds a piece owed still or a withdrawal owed still (<see cref="Owing"/>, <see cref="Withdrawing"/>),
    /// each once, in the order taken: what the run's owed work is read of as a session begins (<see cref="FlowOwedWork"/>).
    /// </summary>
    public IReadOnlyList<FlowUpdateEntry> OwingOrWithdrawing() => Asked().Of([Asking.Owing, Asking.Withdrawing]);

    /// <summary>
    /// Every update done with a piece that names the work item <paramref name="item"/>, in the order taken: one look, whatever
    /// the record holds, and nothing read of an update again as its pieces end (<see cref="FlowUpdatePieces.NamedItems"/>).
    /// </summary>
    /// <param name="item">The work item's name.</param>
    public IReadOnlyList<FlowUpdateEntry> Naming(string item)
        => _naming.Of(_held, static update => update.State != FlowUpdateStates.Done ? [] : FlowUpdatePieces.NamedItems(update.ThePieces)).Of([item]);

    /// <summary>Every update whose added iteration or round a later one took back before it opened (<see cref="FlowUpdateEntry.AddedWithdrawnBy"/>), in the order taken.</summary>
    public IReadOnlyList<FlowUpdateEntry> TakenBack() => Asked().Of([Asking.TakenBack]);

    /// <summary>Every update whose added iteration or round stands (<see cref="FlowUpdateEntry.StandingIteration"/>), in the order taken.</summary>
    public IReadOnlyList<FlowUpdateEntry> Standing() => Asked().Of([Asking.Standing]);

    /// <summary>
    /// How many updates added an iteration or a round that stands (<see cref="Standing"/>) and counts against
    /// <c>amend.maxAddedIterations</c>: every one but those a person's own word opened
    /// (<see cref="FlowUpdateEntry.IsThePersonsWord"/>). One look, whatever the record holds.
    /// </summary>
    public int StandingCount() => Asked().Count(Asking.Standing) - ThePersonsCount();

    /// <summary>How many of the iterations and rounds that stand a person's own word opened (<see cref="FlowUpdateEntry.IsThePersonsWord"/>): one look.</summary>
    public int ThePersonsCount() => Asked().Count(Asking.ThePersons);

    /// <summary>
    /// Every update a plan check raised as a round opened at <paramref name="opening"/>, in the order taken: found by the
    /// opening each check's id reads to by <paramref name="openingOf"/> over <paramref name="ids"/>, which reads every id the
    /// same at every ask of this record and of each it is carried into - the run's own reading of where a check's visits
    /// open their round. The index is kept for <paramref name="ids"/>: asked over another tree, it is made again.
    /// </summary>
    /// <param name="opening">The opening, as <paramref name="openingOf"/> reads one.</param>
    /// <param name="openingOf">The opening a check's visit belongs to, by its id, read over <paramref name="ids"/> alone.</param>
    /// <param name="ids">The run's instances.</param>
    internal IReadOnlyList<FlowUpdateEntry> RaisedAtOpening(string opening, Func<string, string> openingOf, FlowInstanceTree ids)
    {
        ArgumentNullException.ThrowIfNull(openingOf);
        ArgumentNullException.ThrowIfNull(ids);
        return _openings.Of(_held, update => update is { Cause: FlowUpdateCauses.PlanCheck, Check: { } check } ? [openingOf(check)] : [], ids).Of([opening]);
    }

    /// <summary>
    /// Every update that added an iteration to the repeat instance <paramref name="loop"/> that stands
    /// (<see cref="FlowGrants.AddedTo"/>), in the order taken: found by the loop each one added to
    /// (<see cref="FlowGrants.LoopAddedTo"/>), read by <paramref name="ids"/> - the run's instances, which hold every
    /// iteration an update names from the moment it is put (<see cref="Put"/>), so every ask of this record and of each it
    /// is carried into reads an update the same. The index is kept for <paramref name="ids"/>: asked over another tree, it is
    /// made again.
    /// </summary>
    /// <param name="loop">The repeat's own instance id.</param>
    /// <param name="ids">The run's instances.</param>
    internal IReadOnlyList<FlowUpdateEntry> AddedTo(string loop, FlowInstanceTree ids)
    {
        ArgumentNullException.ThrowIfNull(ids);
        return _addedTo.Of(_held, update => FlowGrants.LoopAddedTo(update, ids) is { } added ? [added] : [], ids).Of([loop]);
    }

    /// <summary>
    /// Every update done that told the work of <paramref name="work"/> something - a told piece that names one of those ids
    /// (<see cref="FlowUpdateEntry.ToldIdOf"/>), read the same however the run grows, so every ask of this record and of
    /// each it is carried into reads an update the same - in the order taken: one look for each id, whatever
    /// the record holds. What a step that starts is told is found by the ids of its own instance and of each instance around it
    /// (<see cref="FlowInstanceTree.WorkIdsOf"/>), never by every update that told work. The index is kept for
    /// <paramref name="ids"/>: asked over another tree, it is made again.
    /// </summary>
    /// <param name="work">The ids of the work asked of.</param>
    /// <param name="ids">The run's instances.</param>
    internal IReadOnlyList<FlowUpdateEntry> ToldTo(IReadOnlyList<string> work, FlowInstanceTree ids)
    {
        ArgumentNullException.ThrowIfNull(work);
        ArgumentNullException.ThrowIfNull(ids);
        return _toldTo.Of(_held, update => update.State != FlowUpdateStates.Done ? [] : FlowUpdatePieces.ToldWork(update.ThePieces, ids), ids).Of(work);
    }

    /// <summary>
    /// Every update whose added iteration or round a later one took back (<see cref="FlowUpdateEntry.AddedWithdrawnBy"/>)
    /// that <paramref name="because"/> says a step drawn for it ended skipped for, in the order taken: found by what
    /// <paramref name="becauseOf"/> says of each - the run's one text of why such a step ends, pure of the entry and the
    /// run's instances <paramref name="ids"/>, so every ask of this record and of each it is carried into reads an update the
    /// same - in one look, whatever the record holds. The index is kept for <paramref name="ids"/>: asked over another tree,
    /// it is made again.
    /// </summary>
    /// <param name="because">Why a step ended skipped, as its instance keeps it.</param>
    /// <param name="becauseOf">Why a step drawn for an update's added iteration or round ends, once that was taken back, read over <paramref name="ids"/> alone.</param>
    /// <param name="ids">The run's instances.</param>
    internal IReadOnlyList<FlowUpdateEntry> TakenBackFor(string because, Func<FlowUpdateEntry, string> becauseOf, FlowInstanceTree ids)
    {
        ArgumentNullException.ThrowIfNull(because);
        ArgumentNullException.ThrowIfNull(becauseOf);
        ArgumentNullException.ThrowIfNull(ids);
        return _takenBackFor.Of(_held, update => update.AddedWithdrawnBy is null ? [] : [becauseOf(update)], ids).Of([because]);
    }

    /// <summary>The index of every question of <see cref="Asking"/>, kept beside the record.</summary>
    private EntryIndex<FlowUpdateEntry, string> Asked() => _asked.Of(_held, AskedBy);

    /// <summary>
    /// Each key <paramref name="update"/> is found by among the questions of <see cref="Asking"/>: the one reading of which
    /// update answers each, so a question costs what it finds and a change what it changes, however many the run took and
    /// however many pieces the update holds (<see cref="FlowUpdatePieces.AnyOwed"/>).
    /// </summary>
    /// <param name="update">The update.</param>
    private static IEnumerable<string> AskedBy(FlowUpdateEntry update)
    {
        yield return Asking.Id + update.Id;
        yield return Asking.Cause + update.Cause;

        if (update is { Cause: FlowUpdateCauses.ChangedAnswer, Question: { } question })
        {
            yield return Asking.Changing + question;
        }

        if (update.AddedWithdrawnBy is not null)
        {
            yield return Asking.TakenBack;
        }

        if (update.StandingIteration is not null)
        {
            yield return Asking.Standing;

            if (update.IsThePersonsWord)
            {
                yield return Asking.ThePersons;
            }
        }

        if (update.State != FlowUpdateStates.Done)
        {
            yield break;
        }

        if (update.OwesAPiece)
        {
            yield return Asking.Owing;
        }

        if (FlowUpdatePieces.AnyWithdrawing(update.ThePieces))
        {
            yield return Asking.Withdrawing;
        }
    }

    /// <summary>The kinds of key of <see cref="AskedBy"/>: each a word no id, cause or question id holds, then what it finds by.</summary>
    private static class Asking
    {
        /// <summary>An update by its id.</summary>
        public const string Id = "id\0";
        /// <summary>An update by its cause.</summary>
        public const string Cause = "cause\0";
        /// <summary>A changed answer by the set it changes.</summary>
        public const string Changing = "changing\0";
        /// <summary>An update done with a piece owed still.</summary>
        public const string Owing = "owing\0";
        /// <summary>An update done with a withdrawal owed still.</summary>
        public const string Withdrawing = "withdrawing\0";
        /// <summary>An update whose added iteration or round was taken back.</summary>
        public const string TakenBack = "taken-back\0";
        /// <summary>An update whose added iteration or round stands.</summary>
        public const string Standing = "standing\0";
        /// <summary>One of those a person's own word opened.</summary>
        public const string ThePersons = "the-persons\0";
    }

    /// <summary>Every update that stands in <paramref name="state"/>, in the order taken.</summary>
    /// <param name="state">One of <see cref="FlowUpdateStates.All"/>.</param>
    public IReadOnlyList<FlowUpdateEntry> In(string state)
        => _in.Of(_held, static update => [update.State]).Of([state]);

    /// <summary>The first update that added the iteration or round <paramref name="instance"/>, where what it added stands (<see cref="FlowUpdateEntry.StandingIteration"/>); null where none did.</summary>
    /// <param name="instance">The iteration's or the round's id.</param>
    public FlowUpdateEntry? Added(string instance) => Adding(instance).FirstOrDefault();

    /// <summary>Every update that added the iteration or round <paramref name="instance"/>, where what it added stands (<see cref="FlowUpdateEntry.StandingIteration"/>), in the order taken: one look, whatever the record holds.</summary>
    /// <param name="instance">The iteration's or the round's id.</param>
    public IReadOnlyList<FlowUpdateEntry> Adding(string instance)
        => _added.Of(_held, static update => update.StandingIteration is { } added ? [added] : []).Of([instance]);

    /// <summary>The update the run took from the inbox entry <paramref name="inbox"/>; null where it took none.</summary>
    /// <param name="inbox">The inbox entry's id.</param>
    public FlowUpdateEntry? Took(string inbox)
        => _took.Of(_held, update => update.Inbox is { } from ? [from] : []).Of([inbox]).FirstOrDefault();

    /// <summary>Every amendment the run has taken, in the order taken, whatever became of it: what the input reads under the value as given.</summary>
    public IReadOnlyList<FlowUpdateEntry> Amendments() => OfCause(FlowUpdateCauses.Amendment);

    /// <summary>The id the next update taken is given.</summary>
    public string NextId()
        => FlowUpdateIds.Of(_held.Count + 1);

}

/// <summary>
/// The iterations and rounds a run's plan updates added that stand (<see cref="FlowUpdateEntry.StandingIteration"/>), as the
/// gates read them: the updates whose addition may wait to be made, and how many stand - so a gate an engine asks at each
/// update costs what waits, never every iteration the run's updates added.
/// </summary>
/// <param name="NotMade">The updates whose added iteration or round stands and may be none of the run's steps yet, in the order taken: every one that is none of them, and any other, which a gate passes by.</param>
/// <param name="Standing">How many updates added an iteration or a round that stands and counts against <c>amend.maxAddedIterations</c>.</param>
/// <param name="ThePersons">How many more stand that a person's own word opened, which count against nothing (<see cref="FlowUpdateEntry.IsThePersonsWord"/>).</param>
public sealed record FlowAddedRounds(IReadOnlyList<FlowUpdateEntry> NotMade, int Standing, int ThePersons = 0)
{
    /// <summary>Those of <paramref name="updates"/>: of a run's records, which keep no reading of what is made.</summary>
    /// <param name="updates">The run's plan updates, in the order taken: every one, or only those whose addition stands (<see cref="FlowUpdatesFile.Standing"/>).</param>
    public static FlowAddedRounds Of(IReadOnlyList<FlowUpdateEntry> updates)
    {
        ArgumentNullException.ThrowIfNull(updates);

        List<FlowUpdateEntry> standing = [.. updates.Where(update => update.StandingIteration is not null)];
        var persons = standing.Count(update => update.IsThePersonsWord);
        return new(standing, standing.Count - persons, persons);
    }
}

/// <summary>
/// The input a run's <c>amend</c> block names, as every prompt and expression reads it once amendments have been taken: the
/// value as given, then each amendment under a line that says when it was made - and of one whose update failed, that no
/// plan holds it. An amendment the run refused is never read: nothing of it was changed. The text is kept between the
/// readings: each amendment is added to it at the first reading after it is taken (<see cref="Take"/>), and again at the
/// first after it, or one before it, came to read otherwise - so a reading costs the text it answers, never a look at
/// every amendment the run took.
/// </summary>
internal sealed class FlowAmendedInput
{
    private readonly System.Text.StringBuilder _text;

    /// <summary>Every amendment, in the order taken, as it stands.</summary>
    private readonly List<FlowUpdateEntry> _taken = [];

    /// <summary>Where each amendment is in <see cref="_taken"/>, by its update's id.</summary>
    private readonly Dictionary<string, int> _at = new(StringComparer.Ordinal);

    /// <summary>Where the text ends before each amendment it holds, and after the last: one more than it holds.</summary>
    private readonly List<int> _ends;

    private FlowAmendedInput(string value)
    {
        _text = new System.Text.StringBuilder(value);
        _ends = [value.Length];
    }

    /// <summary>Whether any amendment was taken, whatever became of it.</summary>
    public bool Any => _taken.Count > 0;

    /// <summary>The input of <paramref name="value"/> with <paramref name="amendments"/>.</summary>
    /// <param name="value">The value the run was started with, as <c>steps.jsonl</c> holds it.</param>
    /// <param name="amendments">Every amendment the run has taken, in the order taken (<see cref="FlowUpdatesFile.Amendments"/>).</param>
    public static FlowAmendedInput Of(string value, IReadOnlyList<FlowUpdateEntry> amendments)
    {
        ArgumentNullException.ThrowIfNull(value);
        ArgumentNullException.ThrowIfNull(amendments);

        var input = new FlowAmendedInput(value);

        foreach (var amendment in amendments)
        {
            input.Take(amendment);
        }

        return input;
    }

    /// <summary>Takes <paramref name="update"/> as it stands now, where it is an amendment: one the run takes after the last, or one it took before in its place.</summary>
    /// <param name="update">The update.</param>
    public void Take(FlowUpdateEntry update)
    {
        ArgumentNullException.ThrowIfNull(update);

        if (update.Cause != FlowUpdateCauses.Amendment)
        {
            return;
        }

        if (!_at.TryGetValue(update.Id, out var at))
        {
            _at[update.Id] = _taken.Count;
            _taken.Add(update);
            return;
        }

        var was = _taken[at];
        _taken[at] = update;

        if (at < _ends.Count - 1 && !ReadsAs(was, update))
        {
            // What follows an amendment that reads otherwise now is added again at the next reading.
            _text.Length = _ends[at];
            _ends.RemoveRange(at + 1, _ends.Count - at - 1);
        }
    }

    /// <summary>The input with every amendment taken.</summary>
    public string Whole() => Through(_taken.Count);

    /// <summary>The input as it stood before the amendment <paramref name="update"/> was taken: with each taken before it.</summary>
    /// <param name="update">The amendment's update id.</param>
    public string Before(string update) => Through(_at.TryGetValue(update, out var at) ? at : _taken.Count);

    /// <summary>The input with the first <paramref name="count"/> amendments, each the text does not hold yet added to it.</summary>
    private string Through(int count)
    {
        for (var next = _ends.Count - 1; next < count; next++)
        {
            Work.Step();
            _ends.Add(_text.Append(Part(_taken[next])).Length);
        }

        return _text.ToString(0, _ends[count]);
    }

    /// <summary>What <paramref name="amendment"/> adds to the input: nothing where the run refused it. Read of what <see cref="ReadsAs"/> compares alone.</summary>
    private static string Part(FlowUpdateEntry amendment)
        => Refused(amendment)
            ? string.Empty
            : Work.Text($"\n\namended at {FlowTimeConverter.Written(amendment.TakenAt)}{(amendment.Disagreement is { } of ? $" for work item '{of.Item}'" : string.Empty)}{(Unheld(amendment) ? ", and no plan holds it:" : ":")}\n{amendment.Amendment}");

    /// <summary>
    /// Whether <paramref name="now"/> adds to the input what <paramref name="was"/> did: told by what decides its part
    /// (<see cref="Part"/>), never by making the two, so an update put again for a piece of it costs nothing of its text.
    /// </summary>
    private static bool ReadsAs(FlowUpdateEntry was, FlowUpdateEntry now)
        => Refused(was) == Refused(now)
            && Unheld(was) == Unheld(now)
            && was.TakenAt == now.TakenAt
            && string.Equals(was.Disagreement?.Item, now.Disagreement?.Item, StringComparison.Ordinal)
            && string.Equals(was.Amendment, now.Amendment, StringComparison.Ordinal);

    /// <summary>Whether the run refused <paramref name="amendment"/>, so nothing reads it.</summary>
    private static bool Refused(FlowUpdateEntry amendment) => amendment.State == FlowUpdateStates.Refused;

    /// <summary>Whether no plan holds <paramref name="amendment"/>, its update failed.</summary>
    private static bool Unheld(FlowUpdateEntry amendment) => amendment.State == FlowUpdateStates.Failed;
}

/// <summary>
/// One change of the run's plan updates, as a line of <c>updates.jsonl</c> holds it. An update's pieces are entries of
/// their own: what an update says of itself is written as it is taken and where that changes, and a piece as it is
/// concluded and where that one changes - so what the pieces of one update write as each is placed, carried and ended
/// grows with how many there are, and never with their square.
/// </summary>
/// <param name="At">When it was written.</param>
/// <param name="Put">Each update taken, or whose own facts changed, in the order taken, without its pieces (<paramref name="Pieces"/>); null where none was.</param>
/// <param name="Links">The link of each instance the run's updates name first here, and of each it stands in that is not linked yet (<see cref="FlowUpdatesFile.Links"/>); null where there is none.</param>
/// <param name="Pieces">What becomes of the pieces of each update any piece of which is new or changed; null where none is. An update it does not name keeps the pieces it held.</param>
public sealed record FlowUpdatesChange(
    [property: JsonConverter(typeof(FlowTimeConverter))] DateTimeOffset At,
    IReadOnlyList<FlowUpdateEntry>? Put = null,
    IReadOnlyList<FlowInstanceLink>? Links = null,
    IReadOnlyList<FlowPiecesChange>? Pieces = null) : ILoggedLine<FlowUpdatesFile>
{
    /// <summary>Every instance of the run this change names, with the update that names it.</summary>
    internal IEnumerable<(string Update, string Instance)> Named()
        => (Put ?? []).SelectMany(update => update.Instances().Select(named => (update.Id, named)))
            .Concat((Pieces ?? []).SelectMany(pieces => (pieces.Put ?? []).SelectMany(placed => placed.Piece.Instances()).Select(named => (pieces.Update, named))));

    /// <summary>
    /// Why this change may not follow what <paramref name="file"/> holds, said of the record as its subject; null where it
    /// may: each update right by itself, held already or the next by its id, and the only one of its inbox entry, its pieces said beside it and right among those
    /// it holds (<see cref="FlowPiecesChange.Problem"/>); no instance linked twice, each link holding its
    /// instance beside those the record links, by the one rule of which links hold (<see cref="FlowInstanceTree.Unheld"/>);
    /// and every key an update names linked - for a key no link holds names nothing a reader can read. Linear in what the
    /// change names, whatever the record holds.
    /// </summary>
    /// <param name="file">The record as the changes before this one left it.</param>
    public string? Problem(FlowUpdatesFile file)
    {
        ArgumentNullException.ThrowIfNull(file);

        IReadOnlyList<FlowUpdateEntry> put = Put ?? [];
        IReadOnlyList<FlowInstanceLink> links = Links ?? [];
        IReadOnlyList<FlowPiecesChange> pieces = Pieces ?? [];
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var inboxes = new HashSet<string>(StringComparer.Ordinal);
        var changed = new HashSet<string>(StringComparer.Ordinal);

        return put.Count + links.Count + pieces.Count == 0 ? "it makes and changes nothing"
            : put.FirstOrDefault(update => update.Pieces is not null) is { } holding ? $"its update '{holding.Id}' holds its pieces, and a change says them beside it"
            : put.FirstOrDefault(update => update.Problem() is not null) is { } wrong ? $"its update '{wrong.Id}': {wrong.Problem()}"
            : !put.All(update => ids.Add(update.Id)) ? "one id holds two updates"
            : FlowUpdatesFile.ById.OutOfOrder(file.Updates, put) is { } misnumbered ? $"its update '{misnumbered.Id}' is out of order: ids are u<n>, in the order taken"
            : put.Any(update => update.Inbox is { } inbox && (!inboxes.Add(inbox) || (file.Took(inbox) is { } took && !ids.Contains(took.Id)))) ? "one inbox entry holds two updates"
            : pieces.FirstOrDefault(one => !ids.Contains(one.Update) && file.Of(one.Update) is null) is { } unknown ? $"it changes the pieces of '{unknown.Update}', an update the run took none of"
            : pieces.FirstOrDefault(one => !changed.Add(one.Update)) is { } again ? $"it changes the pieces of '{again.Update}' twice"
            : pieces.Select(one => (one.Update, Problem: one.Problem(file.Of(one.Update)?.Pieces))).FirstOrDefault(one => one.Problem is not null) is { Problem: { } misplaced } placed ? $"its update '{placed.Update}': {misplaced}"
            : LinksProblem();

        string? LinksProblem()
        {
            var held = RecordEntries<FlowInstanceLink>.Over(file.Links ?? []);
            var linked = new HashSet<string>(StringComparer.Ordinal);

            if (links.FirstOrDefault(link => held.Of(link.Instance) is not null || !linked.Add(link.Instance)) is { } again)
            {
                return $"it links '{again.Instance}' twice";
            }

            if (FlowInstanceTree.Unheld(links, id => held.Of(id)?.Mark) is { } damaged)
            {
                return $"its link of '{damaged.Id}': {damaged.Problem}";
            }

            return Named().FirstOrDefault(named => FlowInstanceId.IsKey(named.Instance) && !linked.Contains(named.Instance) && held.Of(named.Instance) is null) is { Update: { } names, Instance: var unlinked }
                ? $"its update '{names}' names '{unlinked}', which none of its links holds"
                : null;
        }
    }
}

/// <summary>
/// What a run refuses a change it is given - an amendment of its request, or a changed answer - before anything of it
/// is carried out: the one owner of the gates every path into a plan update passes, the command's where a person gives
/// one and the engine's where it takes one. Nothing the change asks for is made by a refusal. Where a person gives the
/// change to a command, the command says why and records nothing; where the engine refuses one the run's records hold
/// already - an amendment handed over in the inbox, or a change queued behind an update under way - its entry is
/// recorded refused, with why, so the run says what became of it and never weighs it again.
/// </summary>
public static class FlowUpdateGates
{
    /// <summary>
    /// Why the run refuses a change of the kind its definition names, as it stands in
    /// <paramref name="placed"/>; null where it takes it. The run's own state is the gates' - it is done, it has
    /// started the step past which nothing is planned again, or nothing it could run would carry the change out.
    /// </summary>
    /// <param name="placed">The run's state whole, as it stands, beside the definition the run began with, whose <c>amend</c> block says what a change passes.</param>
    /// <param name="updates">The run's plan updates, as they stand; null where it holds none.</param>
    /// <param name="cause">What raises the update: one of <see cref="FlowUpdateCauses"/>'s names, for the words that name it.</param>
    public static string? Refused(FlowPlaced placed, FlowUpdatesFile? updates, string cause)
    {
        ArgumentNullException.ThrowIfNull(placed);

        var flow = placed.Flow;
        var ids = FlowInstanceTree.Of(flow, updates);

        return Refused(ids, placed.Definition, flow.Run, flow.Status, FlowGateSteps.Of(StepsOf(placed, ids)), FlowAddedRounds.Of(updates?.Standing() ?? []), cause);
    }

    /// <summary>
    /// Every step instance the records of <paramref name="placed"/> hold, as the gates read one, in the order the records
    /// hold them: what the gates read of a run whose engine is not at hand, and what the status reads them by.
    /// </summary>
    /// <param name="placed">The run's state whole, beside the definition the run began with.</param>
    /// <param name="ids">The run's instances (<see cref="FlowInstanceTree"/>), which say which instance is a loop's iteration or item.</param>
    internal static IReadOnlyList<FlowStepAt> StepsOf(FlowPlaced placed, FlowInstanceTree ids)
        => [.. placed.Flow.Steps.Select(step => new FlowStepAt(
            ids.LoopOf(step.Instance) is null ? placed.PlaceOf(step) : null,
            step.State,
            step.Group,
            step.Iteration,
            step.Index,
            step.Visit,
            step.Instance,
            step.Counted,
            FlowInstance.EndsTheRunForGood(step.FailureOf(), step.EndedByQuestion),
            FlowInstance.SettledWithItsVisitKept(FlowRecordNames.Of<FlowInstanceState>(step.State), step.FailureOf(), step.HandledBy, step.SkippedOverItsFailure == true),
            Item: ids.ItemOrNone(step.Instance),
            Began: step.StartedAt is not null))];

    /// <summary>
    /// Why the run refuses a change, as its steps stand - the same gates over the engine's own view of them; null
    /// where it takes it.
    /// </summary>
    /// <param name="ids">The run's instances (<see cref="FlowInstanceTree"/>), which say which group the round an update added is of.</param>
    /// <param name="definition">The definition as the run began with it, whose <c>amend</c> block says what a change passes.</param>
    /// <param name="run">The run's name.</param>
    /// <param name="status">How the run stands: one of <see cref="FlowRunStatus"/>'s names.</param>
    /// <param name="steps">Every step instance the run holds, as its records read them.</param>
    /// <param name="added">The iterations and rounds the run's plan updates added that stand.</param>
    /// <param name="cause">What raises the update: one of <see cref="FlowUpdateCauses"/>'s names, for the words that name it.</param>
    /// <param name="personsWord">Whether a person decided it at the question of their disagreement (<see cref="FlowUpdateEntry.IsThePersonsWord"/>): no count of the rounds updates may add refuses it.</param>
    public static string? Refused(FlowInstanceTree ids, WorkflowDefinition definition, string run, string status, FlowGateSteps steps, FlowAddedRounds added, string cause, bool personsWord = false)
    {
        ArgumentNullException.ThrowIfNull(ids);
        ArgumentNullException.ThrowIfNull(definition);

        if (cause == FlowUpdateCauses.PlanCheck)
        {
            // No person raises it, and it needs neither an input nor a window: the table of what is refused is not
            // its door, for it is how the work of a round is made to fit together before any of it begins.
            return null;
        }

        var what = cause == FlowUpdateCauses.ChangedAnswer ? "answer" : "request";

        if (status == nameof(FlowRunStatus.Done))
        {
            return $"run '{run}' is done; there is nothing left to go back to";
        }

        if (steps.EndedForGood() is { Instance: { } ended })
        {
            return $"run '{run}' is over: '{ids.Spelt(ended)}' failed and an answer ended the run over it, which stands, so no session goes on past it and nothing would carry the change out. Start a run for the {what}";
        }

        if (definition.Amend is { Before: { } before }
            && FlowScope.Of(definition).At(before) is { } past
            && steps.Newest(past).Any(step => step.Began || step.State is not (nameof(FlowInstanceState.NotRun) or nameof(FlowInstanceState.NotStarted))))
        {
            // One drawn that never began - it waits for a person's decision, for an issue's - has written nothing down yet: it
            // waits for the work the change brings as it waited before it was drawn. One that waits for its next attempt has run.
            return $"run '{run}' has started '{before}': what it built is being written down, and its plan is no longer changed. Start a run for the {what} once this one has ended";
        }

        return PastItsWorkItems(ids, definition, run, steps, added, what, personsWord);
    }

    /// <summary>
    /// Why nothing the run could run would carry a change out - the work items of its last round past - where that
    /// is settled by the definition's own bounds; null where it is not. A loop the definition leaves open - an
    /// <c>until</c> with no <c>maxIterations</c> - is never past its work items by this reckoning: what it carries is
    /// decided where an update is taken. A work-item group with no loop around it is past its work items once its newest
    /// round has ended and it runs no round more (<see cref="NoRoundMore"/>), as a loop at its bound is. A round never run
    /// has not ended here, whose steps are read of a run that may have ended before it: a session that goes on draws it again
    /// where the run's end or what blocked it left it (<c>FlowCoordinator.RedrawWhatTheStopLeft</c>), and a change joins it
    /// then - where nothing draws it again, the engine adds a round for the work, or gives the update up once its plan
    /// stands, saying why (<c>FlowCoordinator.NoRoundForTheWork</c>).
    /// </summary>
    private static string? PastItsWorkItems(FlowInstanceTree ids, WorkflowDefinition definition, string run, FlowGateSteps steps, FlowAddedRounds added, string what, bool personsWord)
    {
        if (definition.Amend is not { } amend || WorkGroupOf(definition) is not { } group)
        {
            return null;
        }

        if (LoopAround(group) is not { } around)
        {
            // The group's newest visit - never an instance of its work items - is the round a change would join: where
            // it is still open, or never run, the change joins it.
            if (NewestOf(steps, group) is not { State: nameof(FlowInstanceState.Done) or nameof(FlowInstanceState.Failed) or nameof(FlowInstanceState.Skipped) }
                || NoRoundMore(ids, definition, group, steps, added, personsWord) is not { } why)
            {
                return null;
            }

            if (RoundNotOpened(ids, definition, group, steps, added.NotMade) is { } checkedRound && added.NotMade.First(update => update.StandingIteration == checkedRound) is var adding)
            {
                // A round added whose check has run opens with the work that check was handed: the change joins it once
                // it has opened.
                return $"run '{run}' has checked the work of {FlowReports.IterationSaidOf(ids, checkedRound)}, which update {adding.Id} added, and that round opens with that work alone: nothing would carry the change out before it has opened. Give the {what} again once it has opened, and it joins it";
            }

            return $"run '{run}' is past the work items of '{group.Path}', with no loop around it: its last round has ended, and {why} - nothing would carry the change out. Start a run for the {what} once this one has ended";
        }

        if (personsWord || around.Step is not { Repeat: { MaxIterations: { } bound } } loop)
        {
            // An iteration is added for what a person decided, however many the updates before it were given.
            return null;
        }

        // The loop's rounds counted as the engine counts its bound: from the iteration a plan update was planned in, where
        // one was (FlowLoopCount). The rounds are those of the loop's newest visit in the item the group's newest round stands
        // in - the group's visits there made after it, read from the newest back - never a visit an earlier visit of the
        // loop ran, which an outer loop around it makes, nor one of another item; and only those of the newest round's
        // iteration, the last the loop reached: none of an earlier one is made once the next is, so nothing before them is
        // read, however many rounds the loop ran.
        var round = NewestOf(steps, group);
        var now = NewestIn(ids, steps, around, round);
        var since = now?.Made ?? -1;
        var rounds = (round is { } newest ? steps.Newest(group, newest.Item) : []).TakeWhile(step => step.Made > since && step.Iteration == round!.Value.Iteration).ToList();
        var last = rounds is [{ Iteration: { } reached }, ..] ? reached : 0;
        var counted = now is { Iteration: null } visit ? visit.Counted : null;
        var allowed = bound + amend.AddedIterationsAllowed + added.ThePersons;

        if (FlowLoopCount.Made(last, counted) < allowed || rounds.Any(step => step.State is not (nameof(FlowInstanceState.Done) or nameof(FlowInstanceState.Failed) or nameof(FlowInstanceState.Skipped))))
        {
            return null;
        }

        return $"run '{run}' is past the work items of round {last.ToString(CultureInfo.InvariantCulture)} of '{loop.Name}', the last it can run ({bound.ToString(CultureInfo.InvariantCulture)} by its own bound, and the {amend.AddedIterationsAllowed.ToString(CultureInfo.InvariantCulture)} that amend.maxAddedIterations lets updates add{(added.ThePersons == 0 ? string.Empty : $", and {added.ThePersons.ToString(CultureInfo.InvariantCulture)} that you decided for")}): nothing would carry the change out. Start a run for the {what} once this one has ended";
    }

    /// <summary>
    /// Why the work-item group <paramref name="group"/>, which has no loop around it, runs no round more for the work
    /// of a plan update once its newest round has ended; null where it runs one more. The one owner of that rule: the
    /// gates read it where a change is given, and the engine where an update's plan stands and where it adds the round.
    /// Such a group runs one round of its own and at most the rounds <c>amend.maxAddedIterations</c> lets updates add -
    /// counted by the rounds the updates' entries name and that stand, never by the group's visits, which a redirect adds
    /// to as well, nor by one a later update took back before it opened (<see cref="FlowUpdateEntry.StandingIteration"/>)
    /// - and only where every group around it draws again: one still open, or one that ended done, which is in progress
    /// again for the round, and one that ended failed with its failure settled and its visit kept - a handler took it, or
    /// its policy passed it over or handed it on - or skipped by a person's answer to its failure, which is put in progress
    /// again around the round too. One that ended never run, or skipped otherwise, draws nothing more, nor does one that
    /// ended failed otherwise (<see cref="AroundEnded"/>).
    /// A round an update added that has not opened yet runs for every change given before the check that opens it has
    /// started, which joins it (<see cref="PendingRound"/>): the work owed to the group is handed whole to that check.
    /// Once the check has started, the round opens with the work it was handed alone, and no round more is run for a
    /// change before it has opened.
    /// </summary>
    /// <param name="ids">The run's instances (<see cref="FlowInstanceTree"/>), which say which group the round an update added is of.</param>
    /// <param name="definition">The definition as the run began with it, whose <c>amend</c> block bounds the rounds.</param>
    /// <param name="group">The work-item group.</param>
    /// <param name="steps">Every step instance the run holds.</param>
    /// <param name="added">The iterations and rounds the run's plan updates added that stand.</param>
    /// <param name="personsWord">Whether the work is what a person decided at the question of their disagreement (<see cref="FlowUpdateEntry.IsThePersonsWord"/>), which a round is run for however many were added.</param>
    public static string? NoRoundMore(FlowInstanceTree ids, WorkflowDefinition definition, FlowScope.Placed group, FlowGateSteps steps, FlowAddedRounds added, bool personsWord = false)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(added);

        if (AroundEnded(ids, group, steps) is { } ended)
        {
            return ended;
        }

        if (RoundNotOpened(ids, definition, group, steps, added.NotMade) is { } waits)
        {
            return PendingRound(ids, definition, group, steps, added.NotMade) is not null
                ? null
                : $"{FlowReports.IterationSaidOf(ids, waits)}, which an update added, has been checked with the work it carries, and opens with that alone";
        }

        var allowed = definition.Amend?.AddedIterationsAllowed ?? 0;

        return !personsWord && added.Standing >= allowed
            ? $"updates have added the {allowed.ToString(CultureInfo.InvariantCulture)} round(s) amend.maxAddedIterations allows"
            : null;
    }

    /// <summary>
    /// The round a plan update added to the work-item group <paramref name="group"/>, which has no loop around it,
    /// that has not opened yet, by the id of the group's visit it will be - the visit an update's entry names and that
    /// stands (<see cref="FlowUpdateEntry.StandingIteration"/>), which the run's steps do not hold yet; null where none
    /// waits. None waits where a group around it draws nothing more, for that round never opens (<see cref="AroundEnded"/>),
    /// nor where a later update took it back before it opened. The
    /// engine reads it where it adds a round, adding none while one waits, and where a resume draws the group again for
    /// the round an update's entry names.
    /// </summary>
    /// <param name="ids">The run's instances (<see cref="FlowInstanceTree"/>), which say which group the round an update added is of.</param>
    /// <param name="definition">The definition as the run began with it, whose placed steps <paramref name="group"/> is one of.</param>
    /// <param name="group">The work-item group.</param>
    /// <param name="steps">Every step instance the run holds, each by its instance's id.</param>
    /// <param name="updates">The updates whose added iteration or round stands and may not be made yet, in the order taken (<see cref="FlowAddedRounds.NotMade"/>).</param>
    public static string? RoundNotOpened(FlowInstanceTree ids, WorkflowDefinition definition, FlowScope.Placed group, FlowGateSteps steps, IReadOnlyList<FlowUpdateEntry> updates)
    {
        ArgumentNullException.ThrowIfNull(ids);
        ArgumentNullException.ThrowIfNull(group);
        ArgumentNullException.ThrowIfNull(steps);
        ArgumentNullException.ThrowIfNull(updates);

        return AroundEnded(ids, group, steps) is not null
            ? null
            : updates.Select(update => update.StandingIteration).FirstOrDefault(added => added is not null
                && ids.Reads(added)
                && ReferenceEquals(GroupOfRound(ids, definition, added), group)
                && !steps.Holds(added));
    }

    /// <summary>
    /// The group the round <paramref name="added"/>, which a plan update's entry names, is a visit or an iteration of: the
    /// declared step its id names, for no record of it may be there yet to hold its place. Null where the definition declares
    /// none.
    /// </summary>
    /// <param name="ids">The run's instances (<see cref="FlowInstanceTree"/>).</param>
    /// <param name="definition">The definition as the run began with it.</param>
    /// <param name="added">The round's id, which <paramref name="ids"/> reads.</param>
    internal static FlowScope.Placed? GroupOfRound(FlowInstanceTree ids, WorkflowDefinition definition, string added)
        => FlowScope.Of(definition).At(ids.PathOf(added));

    /// <summary>
    /// The work-item group plan updates owe their work to: the group the step <c>amend.whenAddScope</c> names is declared
    /// directly in; null where the definition has no <c>amend</c> block, and where that step is one of the flow's top level.
    /// </summary>
    /// <param name="definition">The definition as the run began with it.</param>
    internal static FlowScope.Placed? WorkGroupOf(WorkflowDefinition definition)
        => definition.Amend is { } amend && FlowScope.ScopeOf(amend.WhenAddScope) is { } group ? FlowScope.Of(definition).At(group) : null;

    /// <summary>
    /// Whether <paramref name="group"/> holds, at any depth, one of the steps the <c>amend</c> block sends the work of an
    /// update to - what <c>whenAddScope</c>, <c>whenChangeScope</c> and <c>whenRemoveScope</c> name: what tells a loop that
    /// plans alone, whose <c>until</c> judges the plan, from one the work is done in, whose <c>until</c> is the work's. False
    /// where the definition has no such block.
    /// </summary>
    /// <param name="definition">The definition as the run began with it.</param>
    /// <param name="group">A group of it.</param>
    internal static bool SendsWorkInto(WorkflowDefinition definition, FlowScope.Placed group)
        => definition.Amend is { } amend
            && new[] { amend.WhenAddScope, amend.WhenChangeScope, amend.WhenRemoveScope }.Any(step => FlowScope.Of(definition).At(step) is { } sent && group.Owns(sent));

    /// <summary>
    /// The round a plan update added to the work-item group <paramref name="group"/> that a change given now joins:
    /// one that has not opened yet (<see cref="RoundNotOpened"/>) and whose opening check - the visit of the check that
    /// opens the group's rounds drawn after the group's newest visit, which the steps hold in the order the run made
    /// them - has not started, so it is still to be handed the work owed to the group, this change's among it; null
    /// where none is. The one owner of that rule: the gates, <see cref="NoRoundMore"/> and so the engine read it.
    /// </summary>
    /// <param name="ids">The run's instances (<see cref="FlowInstanceTree"/>), which say which group the round an update added is of.</param>
    /// <param name="definition">The definition, whose declarations say which check opens the group's rounds.</param>
    /// <param name="group">The work-item group.</param>
    /// <param name="steps">Every step instance the run holds, in the order the run made them.</param>
    /// <param name="updates">The updates whose added iteration or round stands and may not be made yet, in the order taken (<see cref="FlowAddedRounds.NotMade"/>).</param>
    public static string? PendingRound(FlowInstanceTree ids, WorkflowDefinition definition, FlowScope.Placed group, FlowGateSteps steps, IReadOnlyList<FlowUpdateEntry> updates)
    {
        ArgumentNullException.ThrowIfNull(definition);

        if (RoundNotOpened(ids, definition, group, steps, updates) is not { } added)
        {
            return null;
        }

        if (OpeningCheckOf(FlowScope.Of(definition).MembersOf(group.Parent), group.Step) is not { } check)
        {
            return added;
        }

        // The group's newest visit, and the visits of the check made after it in the item that visit stands in - the check is
        // declared beside the group - read from the newest back.
        var round = NewestOf(steps, group);
        var newest = round?.Made ?? -1;

        return (round is { } visit ? steps.Newest(check, visit.Item) : steps.Newest(check)).TakeWhile(step => step.Made > newest).Any(step => step.State != nameof(FlowInstanceState.NotStarted))
            ? null
            : added;
    }

    /// <summary>
    /// The <c>validate-plan</c> step among <paramref name="siblings"/> whose output the <c>forEach</c> of the work-item group
    /// <paramref name="group"/> reads - the check that opens its rounds, which is handed the work plan updates owe them;
    /// null where the group expands from anything else. The one owner of that rule, for the engine and the gates.
    /// </summary>
    /// <param name="siblings">The steps declared beside the group.</param>
    /// <param name="group">The work-item group's declaration.</param>
    public static FlowScope.Placed? OpeningCheckOf(IReadOnlyList<FlowScope.Placed> siblings, WorkflowStep group)
    {
        ArgumentNullException.ThrowIfNull(siblings);
        ArgumentNullException.ThrowIfNull(group);

        return group.ForEach is { } items
            ? siblings.FirstOrDefault(step => step.Step.Type == "validate-plan"
                && WorkflowExpressions.ReadsOf(items).Any(read => string.Equals(read.Root, step.Name, StringComparison.Ordinal)))
            : null;
    }

    /// <summary>
    /// The work-item group whose round <paramref name="check"/> opens; null where it opens none. A check
    /// opens a round where it is the check a <c>forEach</c> group declared beside it opens its rounds with
    /// (<see cref="OpeningCheckOf"/>) and that group runs in rounds: declared in an iteration of a <c>repeat</c>, which
    /// runs it again each round, or the group plan updates owe their work to (the group of <c>amend.whenAddScope</c>), to
    /// which an update adds a round where no loop is around it - whichever opens the round. Never the plan's check, a plan
    /// update's or a recovery's, which open no round of their own. Where the check opens rounds of two groups, the one plan
    /// updates owe their work to is named. The one owner of which check opens a round: the engine hands that check the
    /// issues the run owes its next round to hold its items to - each settled, the settling items first - always, as it
    /// hands them to the plan's check while the round its items open is the next, and, where its group is the one updates
    /// owe, the work they owe it, whether it carries that alone, and the plan update its problems raise.
    /// </summary>
    /// <param name="definition">The definition: its steps, where the check is declared at the flow's top, and its <c>amend</c> block, which names the group plan updates owe their work to.</param>
    /// <param name="scope">The group the check is declared in, whose steps are beside it; null at the flow's top.</param>
    /// <param name="check">The check's declaration.</param>
    public static FlowScope.Placed? RoundOpenedBy(WorkflowDefinition definition, FlowScope.Placed? scope, WorkflowStep check)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(check);

        if (check.Type != "validate-plan")
        {
            return null;
        }

        var siblings = FlowScope.Of(definition).MembersOf(scope);
        var updated = WorkGroupOf(definition);
        FlowScope.Placed? looped = null;

        foreach (var group in siblings.Where(group => OpeningCheckOf(siblings, group.Step) is { } opening && string.Equals(opening.Name, check.Name, StringComparison.Ordinal)))
        {
            if (ReferenceEquals(group, updated))
            {
                return group;
            }

            looped ??= scope?.Step.Repeat is not null ? group : null;
        }

        return looped;
    }

    /// <summary>
    /// Whether <paramref name="check"/> checks the items a round of a work-item group opens with: some group's rounds
    /// open with them (<see cref="RoundsOpenedWith"/>). The one owner of which checks take an item that settles an issue
    /// the run owes now: the engine hands each of them the ids of those issues and every other check none, so an item that
    /// names an issue the run does not owe is refused wherever it is checked, and one that names an owed issue is refused
    /// by no check whose items a round opens with. Which of them hold their items to those issues - each settled, the
    /// settling items first - is the engine's to say as the run stands (<c>FlowCoordinator.HoldsTheOwedIssues</c>), for
    /// whether the round they open is the next one is the run's, never the declarations'.
    /// </summary>
    /// <param name="definition">The definition, whose declarations say which checks open a round and what each reads.</param>
    /// <param name="scope">The group the check is declared in, whose steps are beside it; null at the flow's top.</param>
    /// <param name="check">The check's declaration.</param>
    public static bool ChecksTheItemsARoundOpensWith(WorkflowDefinition definition, FlowScope.Placed? scope, WorkflowStep check)
        => RoundsOpenedWith(definition, scope, check).Count > 0;

    /// <summary>
    /// The work-item groups whose rounds open with the items <paramref name="check"/> checks: the one whose
    /// round it opens (<see cref="RoundOpenedBy"/>), or each group whose opening check's <c>items</c> read a step the
    /// check's own <c>items</c> read - the plan's check, whose plan a round opens with, and so the check a plan update
    /// sends the run back to. None for a recovery's check, whose items the recovery builds and no round does, and none
    /// for a check whose items no round opens with. Each named once, in the order the definition declares the checks
    /// that open their rounds.
    /// </summary>
    /// <param name="definition">The definition, whose declarations say which checks open a round and what each reads.</param>
    /// <param name="scope">The group the check is declared in, whose steps are beside it; null at the flow's top.</param>
    /// <param name="check">The check's declaration.</param>
    public static IReadOnlyList<FlowScope.Placed> RoundsOpenedWith(WorkflowDefinition definition, FlowScope.Placed? scope, WorkflowStep check)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(check);

        if (RoundOpenedBy(definition, scope, check) is { } own)
        {
            return [own];
        }

        if (check.Type != "validate-plan" || check.Items is not { } items || InARecovery(scope))
        {
            return [];
        }

        var tree = FlowScope.Of(definition);
        var mine = StepsRead(tree, scope, items).ToHashSet();
        var groups = new List<FlowScope.Placed>();

        foreach (var declared in tree.Declared)
        {
            if (declared.Step.Items is { } read
                && RoundOpenedBy(definition, declared.Parent, declared.Step) is { } group
                && StepsRead(tree, declared.Parent, read).Any(mine.Contains))
            {
                groups.Add(group);
            }
        }

        return [.. groups.Distinct()];
    }

    /// <summary>Whether <paramref name="scope"/> is a recovery's own place, the flow's or a used workflow's, or a group inside one.</summary>
    private static bool InARecovery(FlowScope.Placed? scope)
    {
        for (var at = scope; at is not null; at = at.Parent)
        {
            if (at.IsRecovery)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// The steps whose output <paramref name="expression"/>, read in <paramref name="scope"/>, reads, each found as
    /// <see cref="FlowScope.Tree.Read"/> finds a read's step: a read of <c>previous</c> by the names after it, as the
    /// iteration before is read; none for a read of the run's other own names.
    /// </summary>
    private static IEnumerable<FlowScope.Placed> StepsRead(FlowScope.Tree tree, FlowScope.Placed? scope, string expression)
    {
        foreach (var read in WorkflowExpressions.ReadsOf(expression))
        {
            IReadOnlyList<string> names = read.Root == "previous" ? [.. read.Names.Skip(1)] : WorkflowExpressions.IsRoot(read.Root) ? [] : read.Names;

            if (tree.Read(names, scope, out _) is { } found)
            {
                yield return found.Step;
            }
        }
    }

    /// <summary>
    /// Why a group around the group <paramref name="group"/> draws nothing more - its newest visit ended never run, or ended
    /// skipped or failed with its failure not settled with its visit kept (<see cref="FlowStepAt.FailureKept"/>) - so no
    /// visit of the group is drawn again in it; null where every one still draws: open, ended done, ended failed with its
    /// failure taken by a handler, passed over or handed on by its policy, or ended skipped by a person's answer to its
    /// failure, for the round a plan update adds puts it in progress again (<c>FlowCoordinator.AddARoundOwed</c>), as work
    /// a plan update owes a loop runs the loop again with the group around it. The gates read it of the run's records, which say where each failure left the run and what took
    /// it, and the engine of its own state, by the one rule (<see cref="FlowInstance.SettledWithItsVisitKept"/>): a failure
    /// still to be decided, or one that ended the run, draws nothing more here, and where it is decided after an update was
    /// done owing the round, the engine holds that round until it is (<c>FlowCoordinator.CarriedIn</c>) and reads this then.
    /// </summary>
    /// <param name="ids">The run's instances (<see cref="FlowInstanceTree"/>), which say the item of a <c>forEach</c> each visit stands in.</param>
    /// <param name="group">The group.</param>
    /// <param name="steps">Every step instance the run holds.</param>
    public static string? AroundEnded(FlowInstanceTree ids, FlowScope.Placed group, FlowGateSteps steps)
    {
        ArgumentNullException.ThrowIfNull(ids);
        ArgumentNullException.ThrowIfNull(group);
        ArgumentNullException.ThrowIfNull(steps);

        // Each group around is read in the item of a forEach the group's newest round stands in, where one holds it.
        var round = NewestOf(steps, group);

        for (var around = group.Parent; around is not null; around = around.Parent)
        {
            var said = NewestIn(ids, steps, around, round) switch
            {
                { State: nameof(FlowInstanceState.Failed), FailureKept: false } => "failed, its failure neither taken by a handler nor passed over or handed on by its policy,",
                { State: nameof(FlowInstanceState.Skipped), FailureKept: false } => "skipped",
                { State: nameof(FlowInstanceState.NotRun) } => "never run",
                _ => null,
            };

            if (said is not null)
            {
                return $"'{around.Path}', the group around it, ended {said} and draws nothing more";
            }
        }

        return null;
    }

    /// <summary>
    /// The newest visit of the group <paramref name="group"/> - its own record, never an instance of its work items, which
    /// are visits of none (<see cref="FlowStepAt.Place"/>) - the one the run made last, in whichever scope and whichever item
    /// of a <c>forEach</c>; null where the run has drawn none: one look. The one reading of which visit is a group's newest -
    /// of the work-item group, the round a change joins: the gates', and the status's where it counts what a round a plan
    /// update adds draws again.
    /// </summary>
    /// <param name="steps">Every step instance the run holds.</param>
    /// <param name="group">The group.</param>
    internal static FlowStepAt? NewestOf(FlowGateSteps steps, FlowScope.Placed group)
        => steps.Newest(group).Select(step => (FlowStepAt?)step).FirstOrDefault();

    /// <summary>
    /// The newest visit of <paramref name="place"/>, a step declared around or beside the work-item group's round
    /// <paramref name="round"/> (<see cref="NewestOf"/>), in the item of a <c>forEach</c> that round stands in: a step declared
    /// inside a <c>forEach</c>'s item has its visits per item, and the one read is the visit of the round's own item - found
    /// by the item its visits stand in (<see cref="FlowGateSteps.Newest(FlowScope.Placed, string?)"/>), one look, never a
    /// walk of every item's visits. Of a step inside no <c>forEach</c>, its newest visit whatever the round. Null where it
    /// has none there, and where it stands inside a <c>forEach</c> and there is no round to say which item.
    /// </summary>
    /// <param name="ids">The run's instances, which say the item each visit stands in and the loop each item is of.</param>
    /// <param name="steps">Every step instance the run holds.</param>
    /// <param name="place">The declared step.</param>
    /// <param name="round">The work-item group's newest visit; null where it has none.</param>
    internal static FlowStepAt? NewestIn(FlowInstanceTree ids, FlowGateSteps steps, FlowScope.Placed place, FlowStepAt? round)
    {
        var inPlace = ItemsAround(place);

        if (inPlace == 0)
        {
            return steps.Newest(place, null).Select(step => (FlowStepAt?)step).FirstOrDefault();
        }

        if (round is not { Place: { } roundPlace } newest || ItemsAround(roundPlace) is var inRound && inRound < inPlace)
        {
            return null;
        }

        // From the item the round stands in out to the item of the forEach nearest around the step: one loop's visit out
        // for each forEach between them.
        var item = newest.Item;

        for (var at = inRound; at > inPlace && item is not null; at--)
        {
            Work.Step();
            item = ids.ItemOrNone(ids.LoopOf(item)!);
        }

        return steps.Newest(place, item).Select(step => (FlowStepAt?)step).FirstOrDefault();
    }

    /// <summary>How many <c>forEach</c> groups are declared around <paramref name="place"/>, itself left out: one look at each group around it.</summary>
    private static int ItemsAround(FlowScope.Placed place)
    {
        var count = 0;

        for (var around = place.Parent; around is not null; around = around.Parent)
        {
            Work.Step();
            count += around.Step.ForEach is null ? 0 : 1;
        }

        return count;
    }

    /// <summary>
    /// The nearest <c>repeat</c> around the group <paramref name="group"/>: the loop whose next iteration work is owed to
    /// where the group's round has ended; null where no repeat is around it.
    /// </summary>
    /// <param name="group">The group, the work-item group.</param>
    internal static FlowScope.Placed? LoopAround(FlowScope.Placed group)
    {
        for (var around = group.Parent; around is not null; around = around.Parent)
        {
            if (around.Step.Repeat is not null)
            {
                return around;
            }
        }

        return null;
    }
}

/// <summary>One step instance as the gates read it: its id, the declared step it is a visit of, its state, and - a group's - its round.</summary>
/// <param name="Place">
/// The declared step the instance is a visit of; null for the instance one item or one iteration of a loop is, which is a
/// visit of none - so whoever asks for the visits of a loop is given those and no item or iteration of it.
/// </param>
/// <param name="State">How the instance stands, as the engine's identifiers spell it.</param>
/// <param name="Group">Whether this is a group's own record.</param>
/// <param name="Iteration">The iteration of the repeat this instance is one of; null outside every one.</param>
/// <param name="Index">The index of the work item an instance of a <c>forEach</c> group carries; null for the group's own visit and for every other step.</param>
/// <param name="Visit">Which visit of its step in its scope the instance is, from 1: a group run again for a plan update is its next visit.</param>
/// <param name="Instance">The instance's id: what tells a visit an update's entry names from one the run holds.</param>
/// <param name="Counted">A repeat's own: where its bound counts from, once a plan update was planned in it (<see cref="FlowLoopCount"/>); null for every other.</param>
/// <param name="EndedForGood">Whether its failure ended the run for good (<see cref="FlowInstance.EndsTheRunForGood"/>).</param>
/// <param name="FailureKept">
/// Whether its failure was settled with its visit kept (<see cref="FlowInstance.SettledWithItsVisitKept"/>): where it ended
/// failed, a handler took it, or its policy passed it over or handed it to its group; where it ended skipped, a person's
/// answer to its failure skipped it. False where it is still to be decided, where it ended the run, where it was skipped
/// otherwise, and where a record an earlier release wrote says none of it.
/// </param>
/// <param name="Made">Where the instance stands in the order the run made its instances (<see cref="FlowGateSteps"/> says it): what tells a visit made after another.</param>
/// <param name="Item">The id of the nearest item of a <c>forEach</c> the instance stands in (<see cref="FlowInstanceTree.ItemOrNone"/>); null where it stands in none: what keeps the visits of a step declared inside an item apart by item.</param>
/// <param name="Began">Whether the visit ever began: one that waits for its next attempt stands as one never started does, and has run.</param>
public readonly record struct FlowStepAt(FlowScope.Placed? Place, string State, bool Group, int? Iteration, int? Index = null, int Visit = 1, string? Instance = null, FlowLoopCount? Counted = null, bool EndedForGood = false, bool FailureKept = false, int Made = 0, string? Item = null, bool Began = false);

/// <summary>
/// The run's step instances as the gates read them (<see cref="FlowStepAt"/>), asked by what each rule reads - the visits of
/// one declared step from the one made last back, which a rule reads as far as it needs, whether an instance of an id is
/// held, the first whose failure ended the run for good - never walked whole: the run's records read once into it (<see cref="Of"/>), and the engine's own state, which answers
/// each of what it keeps (<c>FlowCoordinator.StepsAt</c>), so a gate an engine asks at each plan update costs what its rule
/// reads, never every instance the run made.
/// </summary>
public abstract class FlowGateSteps
{
    /// <summary>Only this assembly answers the gates: the records' reading and the engine's.</summary>
    private protected FlowGateSteps()
    {
    }

    /// <summary>
    /// The steps <paramref name="steps"/> holds, in the order the run made them - the records' order - each said where it
    /// stands in it (<see cref="FlowStepAt.Made"/>), read once into what the gates ask.
    /// </summary>
    /// <param name="steps">Every step instance the run holds, in the order made.</param>
    public static FlowGateSteps Of(IReadOnlyList<FlowStepAt> steps)
    {
        ArgumentNullException.ThrowIfNull(steps);

        return new Listed([.. steps.Select((step, at) => step with { Made = at })]);
    }

    /// <summary>The first instance, in the order made, whose failure ended the run for good (<see cref="FlowStepAt.EndedForGood"/>); null where none did.</summary>
    public abstract FlowStepAt? EndedForGood();

    /// <summary>
    /// The visits of the declared step <paramref name="place"/> (<see cref="FlowStepAt.Place"/>), from the one the run made last
    /// back to the first, each read as it is reached: a rule that reads the newest, or those made after another, reads those.
    /// </summary>
    /// <param name="place">The declared step.</param>
    public abstract IEnumerable<FlowStepAt> Newest(FlowScope.Placed place);

    /// <summary>
    /// The visits of the declared step <paramref name="place"/> that stand in the item <paramref name="item"/> of a
    /// <c>forEach</c> (<see cref="FlowStepAt.Item"/>) - in none, where it is null - from the one the run made last back to the
    /// first, each read as it is reached: found by the item, never by going over another item's visits.
    /// </summary>
    /// <param name="place">The declared step.</param>
    /// <param name="item">The id of the item; null for none.</param>
    public abstract IEnumerable<FlowStepAt> Newest(FlowScope.Placed place, string? item);

    /// <summary>Whether the run holds an instance of the id <paramref name="instance"/>.</summary>
    /// <param name="instance">The instance's id.</param>
    public abstract bool Holds(string instance);

    /// <summary>The steps of a run's records, read once: by their place, their ids, and the first that ended the run for good.</summary>
    private sealed class Listed : FlowGateSteps
    {
        private readonly Dictionary<FlowScope.Placed, List<FlowStepAt>> _at = new(ReferenceEqualityComparer.Instance);
        private readonly Dictionary<(FlowScope.Placed Place, string? Item), List<FlowStepAt>> _inItem = [];
        private readonly HashSet<string> _held = new(StringComparer.Ordinal);
        private readonly FlowStepAt? _endedForGood;

        /// <summary>Reads <paramref name="steps"/>, in the order made.</summary>
        public Listed(IReadOnlyList<FlowStepAt> steps)
        {
            foreach (var step in Work.Each(steps))
            {
                if (step.Place is { } place)
                {
                    (_at.TryGetValue(place, out var visits) ? visits : _at[place] = []).Add(step);
                    (_inItem.TryGetValue((place, step.Item), out var there) ? there : _inItem[(place, step.Item)] = []).Add(step);
                }

                if (step.Instance is { } id)
                {
                    _ = _held.Add(id);
                }

                if (step.EndedForGood && _endedForGood is null)
                {
                    _endedForGood = step;
                }
            }
        }

        /// <inheritdoc/>
        public override FlowStepAt? EndedForGood() => _endedForGood;

        /// <inheritdoc/>
        public override IEnumerable<FlowStepAt> Newest(FlowScope.Placed place) => _at.TryGetValue(place, out var visits) ? Work.Each(Back(visits)) : [];

        /// <inheritdoc/>
        public override IEnumerable<FlowStepAt> Newest(FlowScope.Placed place, string? item) => _inItem.TryGetValue((place, item), out var visits) ? Work.Each(Back(visits)) : [];

        /// <summary>The visits <paramref name="visits"/> holds, from the last back to the first.</summary>
        private static IEnumerable<FlowStepAt> Back(List<FlowStepAt> visits)
        {
            for (var at = visits.Count - 1; at >= 0; at--)
            {
                yield return visits[at];
            }
        }

        /// <inheritdoc/>
        public override bool Holds(string instance) => _held.Contains(instance);
    }
}
