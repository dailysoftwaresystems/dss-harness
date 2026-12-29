using System.Diagnostics;
using DssHarness.Core.Codebase;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// What a work item of a run changed itself: the one answer to it, whatever asks - a step's change-first pack, what chooses
/// the tests its changes affect, and what takes its changes out of a copy to learn whether they broke one. It is what the
/// item's agents changed and folded, as each fold recorded it before it wrote, and what they changed and have not folded,
/// as a fold of them would weigh it now. What counts as an agent's work is the fold's to say (<see cref="FoldPlan.Own"/>),
/// and nothing here says it again: work an agent was handed - by its seed, a refresh, a rebase, or the main tree's side of
/// a merge - is on both sides of what it is told from, and so is no change of its item.
/// </summary>
/// <remarks>
/// <para>
/// An item is the instance that first carried it, whichever instance of the group carries it on (<see cref="FlowItems"/>),
/// and its changes are the same before and after a fold, a refresh, a rebase, a pause, a resume or a crash. A fold's count
/// once its write began, so one that never began leaves them to what the agent holds, and one cut off part way counts
/// whole, said to be so (<see cref="ItemDeclaration.Partly"/>) - with what it did not write told again from the agent, and
/// what it did write but never recorded as shared told again as that very change (<see cref="ToldAgain"/>). What
/// a refresh or a rebase takes in is told before it and recorded as it begins to write (<see cref="TakingInAsync"/>). One
/// that leaves its agent while they are asked for may be told by both what recorded it and what weighed the agent, and
/// never by neither. What an item took back still counts: the fold that made it and the one that undid it are both its
/// changes.
/// </para>
/// <para>
/// Both sides of every file it changed are kept as its trees held them (<see cref="OwnContents"/>), with each record, before
/// it: so a change can be taken out of a tree again, everyone else's left in it (<see cref="ItemOwnChanges.Sides"/>). What
/// is not folded has its sides kept the same way when they are asked for, from the fold's own weighing, so they hold still
/// whatever its agent does next.
/// </para>
/// <para>
/// What cannot be told is a doubt and never nothing: a kept copy that is gone or changed, a file that could not be read or
/// a side that could not be kept, an agent that could not be weighed and what a refresh or a rebase took of one, a record
/// that does not read, what an earlier release or a command run by hand took. Where the main tree moved too, a change that
/// is not proved to stand apart from what it made there may be another's, and so may what a refresh or a rebase takes in,
/// the work of an agent the steps of more than one item, or of none, worked in, and that of an item that cannot be told
/// from another (<see cref="FlowItems"/>): each counts as the item's change, and nobody is said to have made it
/// (<see cref="ItemDeclaration.OwnerKnown"/>).
/// </para>
/// </remarks>
/// <param name="store">Reads the run's ledger, the items' own changes and each agent's record.</param>
/// <param name="agents">Weighs what an agent has not folded.</param>
/// <param name="graph">Compares each file's sides, and tells what the changes changed was before them.</param>
/// <param name="git">Checks out what both trees held where a commit holds it.</param>
/// <param name="fileSystem">Reads each side, and keeps it.</param>
/// <param name="permissions">How a side is kept.</param>
/// <param name="output">Says what of a telling could not be removed once it was done.</param>
public sealed partial class ItemChanges(
    OrchestrationStore store,
    IAgentService agents,
    ICodebaseGraphService graph,
    IGitClient git,
    IFileSystem fileSystem,
    IFilePermissions permissions,
    IHarnessOutput output)
{
    /// <summary>
    /// Whether <paramref name="instance"/> has changes of its own to be told: a work item's step, or an item itself. A step
    /// of no item has none - what it works over is every item's. The one rule of it, read by <see cref="OfAsync"/>, which
    /// answers null for such a step, and by whatever says beforehand whether a step asks for them
    /// (<see cref="FlowStepRun.AsksItsChanges"/>), so none asks for what is never told, nor says it does.
    /// </summary>
    /// <param name="ids">The run's instances, whose to say which item one is of it is.</param>
    /// <param name="instance">The step's instance, or an item's own.</param>
    public static bool HasOwn(FlowInstanceTree ids, string instance)
    {
        ArgumentNullException.ThrowIfNull(ids);
        return ids.ItemOrNone(instance) is not null;
    }

    /// <summary>
    /// What the work item <paramref name="instance"/> is a step of changed itself, folded or not - or null where it is a
    /// step of no item, which has no changes of its own (<see cref="HasOwn"/>).
    /// </summary>
    /// <param name="place">The run's place.</param>
    /// <param name="context">The repository's context.</param>
    /// <param name="instance">The step's instance, or an item's own.</param>
    /// <param name="items">The run's work items, as the step that asks is handed them (<see cref="FlowStepRun.Items"/>): which agents the item's steps worked in, and which entries of the ledger are theirs.</param>
    /// <param name="reach">
    /// Whether what its unfolded changes changed was before them is told too (<see cref="ItemOwnChanges.Before"/>), which
    /// syncs the view of each of its agents that changed a file a graph lists; what each of its folds changed was before it
    /// is recorded with the fold, and is told either way.
    /// </param>
    /// <param name="sides">
    /// Whether both sides of each file it changed are given too (<see cref="ItemOwnChanges.Sides"/>): each content its
    /// records name is read again and hashed, and those of what is not folded are kept beside them. Otherwise no content is
    /// read, but for one that stands in for a copy beside an agent's seed that is gone.
    /// </param>
    /// <param name="cancellationToken">Stops the weighing and the reads.</param>
    public async Task<ItemOwnChanges?> OfAsync(FlowRunPlace place, HarnessContext context, string instance, FlowItems items, bool reach, bool sides, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(place);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentException.ThrowIfNullOrWhiteSpace(instance);
        ArgumentNullException.ThrowIfNull(items);

        if (!HasOwn(items.Ids, instance))
        {
            return null;
        }

        var layout = OrchestratorLayout.Of(context.Layout, place.Run);
        using var contents = ContentsOf(layout, context);

        return await ToldOfAsync(layout, place, context, instance, items, reach, sides, compare: true, contents, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Hands <paramref name="use"/> what the work item <paramref name="item"/> changed itself, folded or not, with both sides
    /// of each file (<see cref="ItemOwnChanges.Sides"/>), for a reader that writes nothing: neither the run's records nor its
    /// codebase graph gain anything, what of a side the run does not keep is in a scratch gone once <paramref name="use"/> has
    /// answered, and no declaration is told, for telling one asks the graph.
    /// </summary>
    /// <typeparam name="T">What <paramref name="use"/> answers.</typeparam>
    /// <param name="place">The run's place.</param>
    /// <param name="context">The repository's context.</param>
    /// <param name="item">The item, as the run's records name it.</param>
    /// <param name="items">The run's work items.</param>
    /// <param name="use">Reads the changes, and each side while it is there.</param>
    /// <param name="cancellationToken">Stops the weighing and the reads.</param>
    public async Task<T> ShownAsync<T>(FlowRunPlace place, HarnessContext context, string item, FlowItems items, Func<ItemOwnChanges, Task<T>> use, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(place);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentException.ThrowIfNullOrWhiteSpace(item);
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(use);

        var layout = OrchestratorLayout.Of(context.Layout, place.Run);
        using var contents = ContentsOf(layout, context, alone: true);

        return await use(await ToldOfAsync(layout, place, context, item, items, reach: false, sides: true, compare: false, contents, cancellationToken).ConfigureAwait(false)).ConfigureAwait(false);
    }

    /// <summary>What says the character set of each file of the main checkout, by its path, where its bytes do not (<see cref="ICodebaseGraphService.CharsetsOf"/>).</summary>
    /// <param name="place">The run's place.</param>
    /// <param name="context">The repository's context.</param>
    public Func<string, Func<CharacterSet?>?> CharsetsOf(FlowRunPlace place, HarnessContext context)
    {
        var request = FlowGraphSyncs.RequestOf(context, place, "the diff of a work item");
        return graph.CharsetsOf(request);
    }

    /// <summary>What the item <paramref name="instance"/> is a step of changed, its unfolded changes compared by the graph where <paramref name="compare"/> asks it, each side kept in <paramref name="contents"/>.</summary>
    private async Task<ItemOwnChanges> ToldOfAsync(
        OrchestratorLayout layout,
        FlowRunPlace place,
        HarnessContext context,
        string instance,
        FlowItems items,
        bool reach,
        bool sides,
        bool compare,
        OwnContents contents,
        CancellationToken cancellationToken)
    {
        var doubts = new List<ItemDoubt>();
        var item = items.ItemOf(instance)!;
        var unfolded = new List<ItemPart>();
        var unweighed = new List<ItemDoubt>();

        // The agents are weighed before the ledger is read: whatever takes a change of one meanwhile records it first, so
        // the ledger holds what the weighing no longer found.
        foreach (var agent in items.AgentsOf(item))
        {
            if (await UnfoldedAsync(layout, place, context, instance, items, agent, reach, sides, compare, contents, unweighed, cancellationToken).ConfigureAwait(false) is { } held)
            {
                unfolded.Add(held);
            }
        }

        var ledger = LedgerOf(layout, doubts);

        List<ItemPart> parts =
        [
            .. Recorded(layout, ledger, items, [item], _ => doubts)[item],
            .. unfolded.Select(part => part with { Again = AgainOf(ToldAgain.Of(store, layout, ledger, part.Agent, () => part.Told)) }),
        ];
        doubts.AddRange(unweighed);

        return ItemOwnChanges.Of(item, parts, sides ? await SidesAsync(parts, contents, doubts, cancellationToken).ConfigureAwait(false) : [], doubts) with { Spelling = items.Ids.Said(item) };
    }

    /// <summary>
    /// What work items of the run have folded of their own changes - their folds alone, with both sides of each file, and
    /// none of what their agents hold unfolded, which is in no tree but theirs, nor any agent weighed: of the items
    /// <paramref name="of"/> names, in its order, or of every item an entry of the run's ledger may be of but
    /// <paramref name="except"/>, in the order the ledger first names them - which alone reads the whole of it: asked for some,
    /// only the entries that may be theirs are looked at. An item none of whose folds the ledger records,
    /// and of which nothing is in doubt, is left out. The ledger is read once, and each entry's record once, for all of them.
    /// </summary>
    /// <param name="place">The run's place.</param>
    /// <param name="context">The repository's context.</param>
    /// <param name="items">The run's work items, as the step that asks is handed them (<see cref="FlowStepRun.Items"/>).</param>
    /// <param name="of">The items, as the run's records name them; null for every item the ledger's entries may be of.</param>
    /// <param name="except">The items left out, where every item the ledger's entries may be of is asked for.</param>
    /// <param name="cancellationToken">Stops the reads.</param>
    public async Task<ItemsFolded> FoldedAsync(FlowRunPlace place, HarnessContext context, FlowItems items, IReadOnlyCollection<string>? of, IReadOnlyCollection<string> except, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(place);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(except);

        var layout = OrchestratorLayout.Of(context.Layout, place.Run);
        using var contents = ContentsOf(layout, context);
        var doubts = new List<ItemDoubt>();
        var ledger = LedgerOf(layout, doubts);
        var left = except.Select(items.ItemOf).OfType<string>().ToHashSet(StringComparer.Ordinal);
        List<string> asked = of is null
            ? [
                .. (ledger?.Folds ?? []).Select(fold => (Instance: (string?)fold.Instance, fold.Agent))
                    .Concat((ledger?.Moves ?? []).Select(move => (move.Instance, move.Agent)))
                    .SelectMany(entry => MayBeOf(items, entry.Instance, entry.Agent))
                    .Distinct(StringComparer.Ordinal)
                    .Where(item => !left.Contains(item)),
            ]
            : [.. of.Select(items.ItemOf).OfType<string>().Distinct(StringComparer.Ordinal)];
        var theirs = asked.ToDictionary(item => item, _ => new List<ItemDoubt>(doubts), StringComparer.Ordinal);
        var parts = Recorded(layout, ledger, items, asked, item => theirs[item]);
        var told = new List<ItemOwnChanges>();

        foreach (var item in asked)
        {
            var own = theirs[item];

            if (parts[item].Count > 0 || own.Count > 0)
            {
                told.Add(ItemOwnChanges.Of(item, parts[item], await SidesAsync(parts[item], contents, own, cancellationToken).ConfigureAwait(false), own) with { Spelling = items.Ids.Said(item) });
            }
        }

        // Where every item is asked for, and the run's ledger does not read, none is found.
        var untold = of is null && doubts.Count > 0 ? ReportText.Apart(doubts.Select(doubt => doubt.Why).Distinct(StringComparer.Ordinal)) : null;

        return new ItemsFolded(told, untold);
    }

    /// <summary>
    /// What <paramref name="planned"/> takes of <paramref name="agent"/>'s own change, told from the sides it weighed, each
    /// of them kept by now: what a fold's intent records before anything is written. What cannot be told, and a side that
    /// cannot be kept, is a doubt, so a fold is never stopped by it.
    /// </summary>
    /// <param name="place">The run's place.</param>
    /// <param name="context">The repository's context.</param>
    /// <param name="instance">The step that folds it, which the graph's sync log names.</param>
    /// <param name="items">The run's work items, as the step that folds it is handed them (<see cref="FlowStepRun.Items"/>): asked whose the agent's work is as they stand now, the agent weighed already.</param>
    /// <param name="agent">The agent.</param>
    /// <param name="planned">What the fold weighed, its sides among it.</param>
    /// <param name="cancellationToken">Stops the reads, and the keeping.</param>
    public async Task<FlowOwnChanges> TellAsync(FlowRunPlace place, HarnessContext context, string instance, FlowItems items, string agent, AgentPlanned planned, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(place);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(items);
        ArgumentException.ThrowIfNullOrWhiteSpace(agent);
        ArgumentNullException.ThrowIfNull(planned);

        var layout = OrchestratorLayout.Of(context.Layout, place.Run);
        using var contents = ContentsOf(layout, context);

        var told = await TellAsync(layout, place, context, instance, items, agent, planned, reach: true, keep: true, compare: true, contents, cancellationToken).ConfigureAwait(false);

        return told with { Lines = await LinesAsync(told, contents, cancellationToken).ConfigureAwait(false) };
    }

    /// <summary>
    /// What <paramref name="agent"/> changed itself among <paramref name="takenIn"/>, the paths whose change a refresh of it
    /// or a move of its base is about to take in: once it has, nothing tells it. Told here, each side of it kept, so no side
    /// is compared or kept and no graph linked under the main tree's lock, and recorded by the verb itself right before it
    /// writes, held there to the worktree as it was told (<see cref="AgentOwnTold"/>). Nobody is said to have made any of
    /// it: of that change, what is not told once it is taken in is what the tree it comes from holds alike, and the rest is
    /// told from the agent still, as its item's own. Nothing is weighed where nothing is taken in, and where what the agent
    /// changed cannot be weighed the verb takes it all the same, every path of it a doubt.
    /// </summary>
    /// <param name="place">The run's place.</param>
    /// <param name="context">The repository's context.</param>
    /// <param name="instance">The step that takes it in.</param>
    /// <param name="agent">The agent.</param>
    /// <param name="takenIn">What the verb's dry run takes in (<see cref="AgentPlanned.TakenIn"/>).</param>
    /// <param name="items">The run's work items, as the step that takes it in is handed them (<see cref="FlowStepRun.Items"/>), among whose instances (<see cref="FlowItems.Ids"/>) the verb keeps what is told.</param>
    /// <param name="cancellationToken">Stops the weighing, the reads and the keeping.</param>
    internal async Task<AgentOwnTold> TakingInAsync(
        FlowRunPlace place,
        HarnessContext context,
        string instance,
        string agent,
        IReadOnlyList<string> takenIn,
        FlowItems items,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(place);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentException.ThrowIfNullOrWhiteSpace(instance);
        ArgumentException.ThrowIfNullOrWhiteSpace(agent);
        ArgumentNullException.ThrowIfNull(takenIn);
        ArgumentNullException.ThrowIfNull(items);

        var told = new AgentOwnTold(instance, takenIn, items.Ids);

        if (takenIn.Count == 0)
        {
            return told;
        }

        var (planned, _) = await FlowWeighing.OwnAsync(agents, place, agent, cancellationToken).ConfigureAwait(false);

        if (planned?.Own is not { } weighed)
        {
            return told with { Own = null };
        }

        var paths = takenIn.ToHashSet(StringComparer.Ordinal);
        var own = weighed.Where(path => paths.Contains(path.Path)).ToList();

        if (own.Count == 0)
        {
            return told;
        }

        // Rows are no path of the worktree's: neither takes one.
        var taking = planned with { Own = own, Registries = [], OwnRegistries = [], RowsUntold = null };

        var changes = await TellAsync(place, context, instance, items, agent, taking, cancellationToken).ConfigureAwait(false);

        return told with { Own = own, Changes = changes.MadeByNobodyKnown() };
    }

    /// <summary>The contents the run at <paramref name="layout"/> keeps.</summary>
    /// <param name="layout">The run's layout.</param>
    /// <param name="context">The repository's context.</param>
    /// <param name="alone">Whether nothing more is kept there (<see cref="ShownAsync"/>).</param>
    private OwnContents ContentsOf(OrchestratorLayout layout, HarnessContext context, bool alone = false)
        => new(git, fileSystem, permissions, why => output.Warn("changes", why), context.Layout.MainCheckoutRoot, layout, alone);

    /// <summary>
    /// The sides each of <paramref name="parts"/> names, in their order and as they name them, each content read again: one
    /// that is gone, changed or unread is a doubt of its file, and that change of it has none.
    /// </summary>
    private static async Task<IReadOnlyList<ItemPartSides>> SidesAsync(IReadOnlyList<ItemPart> parts, OwnContents contents, List<ItemDoubt> doubts, CancellationToken cancellationToken)
    {
        var found = new List<ItemPartSides>();

        foreach (var part in parts)
        {
            foreach (var sides in part.Told.Sides)
            {
                async Task<(ItemSide? Side, bool Gone)> FoundAsync(FlowOwnSide? side, Func<string, string> said)
                {
                    if (side is null)
                    {
                        return (null, Gone: false);
                    }

                    var (there, why) = await contents.FindAsync(side, cancellationToken).ConfigureAwait(false);

                    if (there is null)
                    {
                        doubts.Add(new ItemDoubt(sides.Path, said(why!), part.Fold, part.Agent));
                    }

                    return (there, Gone: there is null);
                }

                var before = await FoundAsync(sides.Before, CodeFileSides.BeforeUnread).ConfigureAwait(false);
                var after = await FoundAsync(sides.After, CodeFileSides.AfterUnread).ConfigureAwait(false);

                if (!before.Gone && !after.Gone)
                {
                    found.Add(new ItemPartSides(part, sides, before.Side, after.Side));
                }
            }
        }

        return found;
    }

    /// <summary>
    /// The run's ledger of its folds; null where it has none, or one that does not read or could not be read at all - told
    /// apart by its refusal (<see cref="OrchestrationStore.HowUnread(Exception)"/>) - which is added to <paramref name="doubts"/>.
    /// </summary>
    private FlowFoldLedgerFile? LedgerOf(OrchestratorLayout layout, List<ItemDoubt> doubts)
    {
        try
        {
            return store.ReadFolds(layout);
        }
        catch (HarnessException ex) when (KnownCauses.Answerable(ex))
        {
            doubts.Add(new ItemDoubt(null, $"the run's ledger of its folds {OrchestrationStore.HowUnread(ex)}, so what the item folded is not known: {HarnessException.CauseOf(ex).TrimEnd('.')}", Fold: null, Agent: null));
            return null;
        }
    }

    /// <summary>The fold each path of <paramref name="again"/> was told by before, by its path.</summary>
    private static IReadOnlyDictionary<string, string> AgainOf(IReadOnlyList<FlowToldAgain> again)
        => again.ToDictionary(told => told.Path, told => told.Fold, StringComparer.Ordinal);

    /// <summary>
    /// What each entry of <paramref name="folds"/> that counts took of each of <paramref name="wanted"/>'s own change, each
    /// item's oldest first - each fold whose write began, and each refresh or rebase that recorded what it was about to take
    /// - and a doubt of the item for each that told none of it, or whose record is gone: each entry's record read once, for
    /// all of them. Each part keeps its place among every entry the ledger holds (<see cref="ItemPart.Place"/>), so the parts
    /// of several items are put in one order.
    /// </summary>
    private Dictionary<string, List<ItemPart>> Recorded(OrchestratorLayout layout, FlowFoldLedgerFile? folds, FlowItems items, IReadOnlyList<string> wanted, Func<string, List<ItemDoubt>> doubtsOf)
    {
        var taken = wanted.ToDictionary(item => item, _ => new List<ItemPart>(), StringComparer.Ordinal);

        // An entry's owner is an item whose steps worked in its agent, so one that no step of these items made, of an agent
        // none of them worked in, is another's: neither it nor its record is ever looked at, and what is read grows with
        // these items' work alone, however much the others folded.
        List<string> carriers = [.. wanted.SelectMany(item => items.CarriersOf(item))];
        List<string> workedIn = [.. wanted.SelectMany(items.AgentsOf).Distinct(StringComparer.Ordinal)];

        // Which of the items an entry may be of, by the steps the run holds: the one a step of which made it, and each whose
        // steps worked in its agent.
        List<string> Touched(string? instance, string agent) => [.. MayBeOf(items, instance, agent).Where(taken.ContainsKey).Distinct(StringComparer.Ordinal)];

        // Whose an entry is: as it says where it was told - the item, by the instance that first carried it as the run now
        // says it - else every item it may be of.
        IEnumerable<string> Whose(string? owner, List<string> touched) => owner is not null ? taken.ContainsKey(owner) ? [owner] : [] : touched;

        void Take(string id, string? instance, string agent, (int Fold, int Move) place, bool partly, IReadOnlyList<FlowToldAgain> again)
        {
            var touched = Touched(instance, agent);
            FlowOwnChanges? told = null;
            var why = "its record is gone";

            try
            {
                if (store.ReadOwnChanges(layout, id, items.Ids) is { } read)
                {
                    told = read with { Owner = read.Owner is { } owner ? items.OwnerNamed(owner) : null };
                }
            }
            catch (HarnessException ex) when (KnownCauses.Answerable(ex))
            {
                why = $"its record {OrchestrationStore.HowUnread(ex)}: {HarnessException.CauseOf(ex).TrimEnd('.')}";
            }

            foreach (var item in Whose(told is null ? items.OwnerOf(agent) : told.Owner, touched))
            {
                if (told is null)
                {
                    doubtsOf(item).Add(new ItemDoubt(null, $"what '{id}' took of agent '{agent}' is not known: {why}", id, agent));
                }
                else
                {
                    taken[item].Add(new ItemPart(told, agent, id, partly) { Again = AgainOf(again), Place = place });
                }
            }
        }

        void Doubted(string id, string? instance, string agent, IEnumerable<string> paths, string why)
        {
            var doubted = paths.ToList();

            foreach (var item in Whose(items.OwnerOf(agent), Touched(instance, agent)))
            {
                doubtsOf(item).AddRange(doubted.Select(path => new ItemDoubt(path, why, id, agent)));
            }
        }

        foreach (var fold in folds?.FoldsOfWork(items.Ids, carriers, workedIn) ?? [])
        {
            switch (fold)
            {
                case { Told: true, Began: true }:
                    Take(fold.Id, fold.Instance, fold.Agent, (PlaceOf(fold.Id, FlowFoldEntry.IdPrefix), 0), partly: fold.State != FlowFoldEntry.Applied, fold.Again ?? []);
                    break;

                // Its write never began: all of it is in the agent still, told from there, or was taken back unfolded.
                case { Told: true }:
                    break;

                // An earlier release's, which told nothing: every path it changed - none of a refused one - and while what
                // it wrote is not known every one it meant to.
                default:
                    Doubted(
                        fold.Id,
                        fold.Instance,
                        fold.Agent,
                        fold.Paths.Where(path => fold.Unsettled || path.Changed == true).Select(path => path.Path),
                        $"'{fold.Id}' was folded by an earlier release, which kept nothing of what it changed");
                    break;
            }
        }

        foreach (var move in folds?.MovesOfWork(items.Ids, carriers, workedIn) ?? [])
        {
            if (move.Told == true)
            {
                Take(move.Id, move.Instance, move.Agent, (PlaceOf(move.After, FlowFoldEntry.IdPrefix), PlaceOf(move.Id, FlowOwnMove.IdPrefix)), partly: false, again: []);
            }
            else
            {
                var took = $"took what agent '{move.Agent}' changed there ('{move.Id}')";

                Doubted(
                    move.Id,
                    move.Instance,
                    move.Agent,
                    move.Paths,
                    move.Instance is { } step ? $"'{items.Ids.Said(step)}' {took}, which could not be weighed" : $"a command run by hand {took}, and kept nothing of it");
            }
        }

        return taken.ToDictionary(item => item.Key, item => item.Value.OrderBy(part => part.Place).ToList(), StringComparer.Ordinal);

        // In the order the entries were made, whatever the clock said: each fold by its own number, and each move after the
        // fold it follows and before the next, those after the same fold by theirs.
        static int PlaceOf(string? id, string prefix) => OrchestrationRules.PlaceOf(id, prefix) ?? 0;
    }

    /// <summary>
    /// Each work item an entry of the run's ledger may be of, by the steps the run holds: the one a step of which made
    /// it - <paramref name="instance"/>, where it names one - and each whose steps worked in its <paramref name="agent"/>.
    /// </summary>
    private static IEnumerable<string> MayBeOf(FlowItems items, string? instance, string agent)
        => new[] { instance is null ? null : items.ItemOf(instance) }.Concat(items.Working(agent)).OfType<string>();

    /// <summary>
    /// What <paramref name="agent"/> changed and has not folded, as a fold of it weighs it now; null where it holds nothing
    /// to tell: it only reads, it is not made yet, or its deletion began, which folded or dropped what it held. A doubt
    /// where its record is gone though a step made it, and where an earlier release made it, for that release
    /// recorded nothing of what a refresh, a rebase, a seed or a fold run by hand took of its changes.
    /// </summary>
    private async Task<ItemPart?> UnfoldedAsync(
        OrchestratorLayout layout,
        FlowRunPlace place,
        HarnessContext context,
        string instance,
        FlowItems items,
        string agent,
        bool reach,
        bool sides,
        bool compare,
        OwnContents contents,
        List<ItemDoubt> doubts,
        CancellationToken cancellationToken)
    {
        AgentRecord? record;

        try
        {
            record = store.ReadAgent(layout, agent);
        }
        catch (HarnessException ex) when (KnownCauses.Answerable(ex))
        {
            // Without its record, nor whether a refresh, a rebase or a seed took its changes into other trees is known: a
            // doubt of every tree.
            doubts.Add(new ItemDoubt(null, $"what agent '{agent}' changed is not known: its record {OrchestrationStore.HowUnread(ex)}: {HarnessException.CauseOf(ex).TrimEnd('.')}", Fold: null, Agent: null));
            return null;
        }

        if (record is null)
        {
            if (items.Made(agent))
            {
                doubts.Add(new ItemDoubt(null, $"what agent '{agent}' changed is not known: its record is gone", Fold: null, Agent: null));
            }

            return null;
        }

        if (record is { Reads: false, ChangesKept: null })
        {
            doubts.Add(new ItemDoubt(null, $"agent '{agent}' was made by an earlier release, which kept nothing of what a refresh, a rebase, a seed or a fold run by hand took of its changes", Fold: null, Agent: null));
        }

        if (record is not { Reads: false, State: AgentStates.Live })
        {
            return null;
        }

        var (planned, unweighed) = await FlowWeighing.OwnWithNewRowsAsync(agents, place, agent, cancellationToken).ConfigureAwait(false);

        if (planned is null)
        {
            // What it has not folded alone is not known, and that is in no tree but its own.
            doubts.Add(new ItemDoubt(null, $"what agent '{agent}' changed could not be weighed: {unweighed!.Message.TrimEnd('.')}", Fold: null, agent));
            return null;
        }

        var told = await TellAsync(layout, place, context, instance, items, agent, planned, reach, keep: sides, compare, contents, cancellationToken).ConfigureAwait(false);

        return new ItemPart(told, agent, Fold: null, Partly: false);
    }

    /// <summary>
    /// What <paramref name="planned"/> weighed as <paramref name="agent"/>'s own change, told from its sides, with whose it
    /// is - and both sides of each file of it kept, where <paramref name="keep"/> asks for them. Where <paramref name="compare"/>
    /// does not ask it the graph compares nothing, and so why a path cannot be compared is no doubt of it: only one neither
    /// side of which is given is.
    /// </summary>
    private async Task<FlowOwnChanges> TellAsync(
        OrchestratorLayout layout,
        FlowRunPlace place,
        HarnessContext context,
        string instance,
        FlowItems items,
        string agent,
        AgentPlanned planned,
        bool reach,
        bool keep,
        bool compare,
        OwnContents contents,
        CancellationToken cancellationToken)
    {
        var doubts = new List<FlowOwnDoubt>();

        // Asked as they stand once the agent was weighed: a step that began in it before that may have made some of what was.
        var owner = items.Now().OwnerOf(agent);
        var declarations = new List<FlowOwnDeclaration>();
        var files = planned.Registries.Select(registry => new FlowOwnFile(registry, CodeChanges.Changed, FlowOwnFile.Rows)).ToList();
        var sides = new List<FlowOwnSides>();

        FlowOwnChanges Told(GraphBefore? was = null, string? notWas = null)
        {
            // A copy that is gone is one doubt, whether it was compared, kept or both.
            var told = new FlowOwnChanges(FlowOwnChanges.CurrentSchema, owner, declarations, files, sides, [.. doubts.Distinct()])
            {
                Paths = [.. (planned.Own ?? []).Where(path => !path.Unread).Select(FlowOwnPath.Of).Where(path => path.Before != path.After)],
                Before = was,
                Unheld = notWas,
            };

            // What no record could keep is a doubt of all of it, and stops no fold.
            return told.Problem() is { } problem ? FlowOwnChanges.None with { Owner = owner, Doubts = [new FlowOwnDoubt(null, $"what it changed cannot be kept: {problem}")] } : told;
        }

        if (planned.RowsUntold is { } rows)
        {
            doubts.AddRange(TwoChangePolicy.Of(context, []).AnchorRegistries.Order(StringComparer.Ordinal)
                .Select(registry => new FlowOwnDoubt(registry, $"what the rows agent '{agent}' filed change there is not all known: {rows.TrimEnd('.')}")));
        }

        if (keep)
        {
            sides.AddRange(await contents.KeepRegistriesAsync(planned.OwnRegistries, doubts, cancellationToken).ConfigureAwait(false));
        }

        if (planned.Own is not { } own)
        {
            doubts.Add(new FlowOwnDoubt(null, "its fold did not say what it weighed as the agent's own"));
            return Told();
        }

        // A registry its rows change is a change it brings into the tree as any file is: compared with them.
        var registries = planned.OwnRegistries;

        if (own.Count == 0 && registries.Count == 0)
        {
            return Told();
        }

        var weighed = own.Where(path => path.Untold is null).ToDictionary(path => path.Path, StringComparer.Ordinal);

        // Each path of which nothing was told where the main tree moved too: all of its change may be either's.
        var ownerUnknown = new HashSet<string>(StringComparer.Ordinal);

        void Doubt(AgentOwnPath path, string why)
        {
            doubts.Add(new FlowOwnDoubt(path.Path, why));

            if (path.MainMoved)
            {
                ownerUnknown.Add(path.Path);
            }
        }

        foreach (var path in own.Where(path => path.Untold is not null && (compare || path.Unread)))
        {
            Doubt(path, path.Untold!);
        }

        var (worktree, unplaced) = WorktreeOf(layout, context, agent);

        if (worktree is null)
        {
            foreach (var path in weighed.Values)
            {
                Doubt(path, unplaced!);
            }

            doubts.AddRange(registries.Select(registry => new FlowOwnDoubt(registry.Path, unplaced!)));
            return Told();
        }

        var shared = new SharedCopies(fileSystem, permissions, layout.AgentPlaceAt(fileSystem, agent));
        var (before, unheld) = ((GraphBefore?)null, (string?)null);

        if (compare && (weighed.Count > 0 || registries.Count > 0))
        {
            try
            {
                var compared = await ComparedAsync(place, context, items.Ids.Spelt(instance), agent, worktree, shared, contents, weighed.Values, registries, reach, keep, cancellationToken).ConfigureAwait(false);

                foreach (var file in compared.Files)
                {
                    var path = weighed.GetValueOrDefault(file.Path);

                    if (file.Uncompared is not { } why)
                    {
                        Tell(file, path, declarations, files);
                    }
                    else if (path is null)
                    {
                        doubts.Add(new FlowOwnDoubt(file.Path, why));
                    }
                    else
                    {
                        Doubt(path, why);
                    }
                }

                // What reached a change before it is the graph's to say: told of the whole change, or why it could not be.
                (before, unheld) = (compared.Before, compared.Unheld);
            }
            catch (Exception ex) when (!KnownCauses.Stop(ex) && !KnownCauses.OutOfMemory(ex) && ex is not UntoldPathException)
            {
                foreach (var path in weighed.Values)
                {
                    Doubt(path, $"its sides could not be compared: {HarnessException.CauseOf(ex).TrimEnd('.')}");
                }

                doubts.AddRange(registries.Select(registry => new FlowOwnDoubt(registry.Path, $"its sides could not be compared: {HarnessException.CauseOf(ex).TrimEnd('.')}")));
            }
        }

        if (keep)
        {
            try
            {
                sides.AddRange(await contents.KeepAsync(own, worktree, shared, ownerUnknown, doubts, cancellationToken).ConfigureAwait(false));
            }
            catch (Exception ex) when (!KnownCauses.Stop(ex) && !KnownCauses.OutOfMemory(ex) && ex is not UntoldPathException)
            {
                doubts.AddRange(own.Where(path => !path.Unread).Select(path => new FlowOwnDoubt(path.Path, $"its sides could not be kept: {HarnessException.CauseOf(ex).TrimEnd('.')}")));
            }
        }

        return Told(before, unheld);
    }

    /// <summary>The lines <paramref name="told"/> adds and takes out (<see cref="FlowOwnChanges.Lines"/>), each side read as it was kept.</summary>
    /// <param name="told">The change, its sides kept.</param>
    /// <param name="contents">Where they are kept.</param>
    /// <param name="cancellationToken">Stops the reading.</param>
    private async Task<FlowChangedLines?> LinesAsync(FlowOwnChanges told, OwnContents contents, CancellationToken cancellationToken)
    {
        var sides = told.Sides.Where(side => side.Rows is null).ToList();

        if (told.Paths.Select(path => path.Path).Except(sides.Select(side => side.Path), StringComparer.Ordinal).Any())
        {
            return null;
        }

        var (added, removed) = (0L, 0L);

        foreach (var side in sides)
        {
            var (before, beforeRead) = await LinesOf(side.Before).ConfigureAwait(false);
            var (after, afterRead) = await LinesOf(side.After).ConfigureAwait(false);

            if (!beforeRead || !afterRead)
            {
                return null;
            }

            if (before is null || after is null)
            {
                continue;
            }

            var (more, less) = FlowChangedLines.Between(before, after);
            added += more;
            removed += less;
        }

        return new FlowChangedLines(added, removed);

        // A side's lines, and whether it was read: none where there was no file, null where it is no text in lines, or a link.
        async Task<(IReadOnlyList<UInt128>? Lines, bool Read)> LinesOf(FlowOwnSide? side)
        {
            if (side is null)
            {
                return ([], true);
            }

            if (side.Link == true)
            {
                return (null, true);
            }

            if ((await contents.FindAsync(side, cancellationToken).ConfigureAwait(false)).Side is not { } kept)
            {
                return (null, false);
            }

            try
            {
                using var read = fileSystem.OpenRead(kept.File);
                return (ContentLines.Of(read, cancellationToken).Lines, true);
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
            {
                return (null, false);
            }
        }
    }

    /// <summary>
    /// Where the record of <paramref name="agent"/> places its worktree, as a step finds it (<see cref="AgentWorktrees.WorkedIn"/>);
    /// or why that is not known, to follow a path: its record unread, or the tree reached through a link, which is never read.
    /// </summary>
    internal (string? Path, string? Why) WorktreeOf(OrchestratorLayout layout, HarnessContext context, string agent)
    {
        AgentRecord? record;

        try
        {
            record = store.ReadAgent(layout, agent);
        }
        catch (HarnessException ex) when (KnownCauses.Answerable(ex))
        {
            return (null, $"where agent '{agent}' holds it is not known, for its record {OrchestrationStore.HowUnread(ex)}: {HarnessException.CauseOf(ex).TrimEnd('.')}");
        }

        try
        {
            return record is not null && AgentWorktrees.WorkedIn(fileSystem, record, context.Layout) is { } path
                ? (path, null)
                : (null, $"agent '{agent}' has no worktree its record places");
        }
        catch (HarnessException ex) when (KnownCauses.Answerable(ex))
        {
            return (null, $"the worktree of agent '{agent}' is not read: {HarnessException.CauseOf(ex).TrimEnd('.')}");
        }
    }

    /// <summary>
    /// Both sides of each of <paramref name="weighed"/> and of each of <paramref name="registries"/> compared - a registry
    /// as the main tree held it when its rows were weighed, and as they leave it - with what all their changes changed was
    /// before them where <paramref name="reach"/> asks it (<see cref="CodebaseGraphCompared.Before"/>): what a fold brings
    /// into the tree is compared alike, whatever way it came. What the agent holds, and what the rows leave, is kept as it
    /// is read where <paramref name="keep"/> is to keep it. The sync says why it was made by <paramref name="instance"/>, the
    /// step's whole spelling.
    /// </summary>
    private async Task<CodebaseGraphCompared> ComparedAsync(
        FlowRunPlace place,
        HarnessContext context,
        string instance,
        string agent,
        string worktree,
        SharedCopies shared,
        OwnContents contents,
        IReadOnlyCollection<AgentOwnPath> weighed,
        IReadOnlyList<AgentOwnRegistry> registries,
        bool reach,
        bool keep,
        CancellationToken cancellationToken)
    {
        var sides = new List<CodeFileSides>(weighed.Count + registries.Count);
        var inSubmodules = await contents.CommittedInSubmodulesAsync(weighed, cancellationToken).ConfigureAwait(false);

        foreach (var path in weighed)
        {
            sides.Add(new CodeFileSides(
                path.Path,
                inSubmodules.GetValueOrDefault(path.Path) ?? await BeforeAsync(shared, contents, path.Before, cancellationToken).ConfigureAwait(false),
                HeldAt(contents, worktree, path.Path, path.After, keep))
            {
                Other = path.MainMoved ? HeldAt(contents, context.Layout.MainCheckoutRoot, path.Path, path.Main, keep: false) : null,
                Runs = IsMode(path),
            });
        }

        foreach (var registry in registries)
        {
            var after = WholeFiles.BytesOf(registry.After);
            var digest = FileContentHash.Of(after);

            sides.Add(new CodeFileSides(
                registry.Path,
                HeldAt(contents, context.Layout.MainCheckoutRoot, registry.Path, registry.Before, keep),
                new CodeFileSide.Copied(digest, token => contents.WrittenAsync(digest, after, keep, token))));
        }

        var request = FlowGraphSyncs.RequestOf(context, place, $"{instance}:changes", new CodebaseGraphWorktree(agent, worktree));

        return await graph.CompareAsync(request, sides, reach, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Adds what <paramref name="file"/> tells of <paramref name="path"/>: each declaration that changed, with where its lines
    /// differ as the agent's worktree holds them, and what of the file changed that is none's - of a registry its rows change
    /// (<paramref name="path"/> null) as of any file, but that its declarations' lines are of the main tree's file with the
    /// rows in it, which no worktree holds, so none are told.
    /// </summary>
    internal static void Tell(CodeComparedFile file, AgentOwnPath? path, List<FlowOwnDeclaration> declarations, List<FlowOwnFile> files)
    {
        // A name declared more than once in one file is one declaration of the graph's, and one here.
        declarations.AddRange(file.Nodes.DistinctBy(node => node.Id, StringComparer.Ordinal)
            .Select(node => new FlowOwnDeclaration(node.Id, node.Kind, node.Qualified, node.Change, node.Path, node.Parent, file.MayBeOthers.Contains(node.Id) ? true : null) { Lines = path is null ? [] : node.Lines }));

        if (file.Own is { } itself)
        {
            files.Add(new FlowOwnFile(file.Path, itself.Change, itself.Kind, file.OwnMayBeOthers ? true : null));
        }

        if (path is { After: { } after } && IsMode(path))
        {
            files.Add(new FlowOwnFile(file.Path, CodeChanges.Changed, FlowOwnFile.Mode, path.Main?.Executable == after.Executable ? true : null));
        }
    }

    /// <summary>Whether <paramref name="path"/> can be run where it could not, or no more.</summary>
    private static bool IsMode(AgentOwnPath path) => path is { Before: { } before, After: { } after } && before.Executable != after.Executable;

    /// <summary>What both trees held, where its bytes are: a commit's blob, or a file that holds what they share.</summary>
    private static async Task<CodeFileSide> BeforeAsync(SharedCopies shared, OwnContents contents, TwoChangeAncestor? before, CancellationToken cancellationToken)
    {
        switch (before)
        {
            case null:
                return CodeFileSide.Nothing;

            case TwoChangeAncestor.Committed committed:
                return new CodeFileSide.Blob(committed.Blob);

            case TwoChangeAncestor.Shared held:
                var (file, why) = await contents.SharedAsync(shared, held.Digest, cancellationToken).ConfigureAwait(false);

                return file is null ? new CodeFileSide.Unread(why!) : new CodeFileSide.Bytes(file, held.Digest);

            default:
                throw new UnreachableException($"What both trees held is one of two kinds, and {before.GetType().Name} is neither.");
        }
    }

    /// <summary>What the tree at <paramref name="root"/> was weighed to hold at <paramref name="path"/>, kept where it is read and <paramref name="keep"/> asks for it.</summary>
    private static CodeFileSide HeldAt(OwnContents contents, string root, string path, FileIdentity? held, bool keep)
        => held is { } file
            ? new CodeFileSide.Copied(file.Digest, cancellationToken => contents.CopyAsync(root, path, file, keep, cancellationToken))
            : CodeFileSide.Nothing;
}

/// <summary>One part of what an item changed: what one entry of the run's ledger took, or what one agent has not folded.</summary>
/// <param name="Told">The change.</param>
/// <param name="Agent">The agent whose it was.</param>
/// <param name="Fold">The entry's id; null for what is not folded.</param>
/// <param name="Partly">Whether the entry's fold is not known to have written all of it.</param>
internal sealed record ItemPart(FlowOwnChanges Told, string Agent, string? Fold, bool Partly)
{
    /// <summary>The earlier fold that told and wrote the very change told again here, by its path (<see cref="ToldAgain"/>).</summary>
    public IReadOnlyDictionary<string, string> Again { get; init; } = new Dictionary<string, string>();

    /// <summary>
    /// Its entry's place among every entry of the run's ledger, in the order they were made: the fold's number, with 0, or
    /// that of the fold the move follows, with the move's own; for what is not folded, after them all
    /// (<see cref="int.MaxValue"/>).
    /// </summary>
    public (int Fold, int Move) Place { get; init; } = (int.MaxValue, 0);
}

/// <summary>Both sides of one file as a part of what an item changed names them, their contents found.</summary>
/// <param name="Part">The part.</param>
/// <param name="Named">The sides, as the part names them.</param>
/// <param name="Before">What the first names; null where nothing was there.</param>
/// <param name="After">What the second names; null where nothing was there.</param>
internal sealed record ItemPartSides(ItemPart Part, FlowOwnSides Named, ItemSide? Before, ItemSide? After);

/// <summary>What the run's work items have folded of their own changes (<see cref="ItemChanges.FoldedAsync"/>).</summary>
/// <param name="Items">Each item's folded changes, in the order the run made the items.</param>
/// <param name="Untold">Why not every item of the run could be found, where every one was asked for; null where each was.</param>
public sealed record ItemsFolded(IReadOnlyList<ItemOwnChanges> Items, string? Untold);

/// <summary>
/// What a work item changed itself (<see cref="ItemChanges"/>): each change as each fold of it took it, and as its agents
/// hold what they have not folded. A declaration changed by two folds is here twice, each with its fold.
/// </summary>
/// <param name="Item">The item: the instance that first carried it.</param>
/// <param name="Declarations">Each declaration it added, changed or took out, with its path and its fold.</param>
/// <param name="Files">Each file whose change is no declaration's, or not only theirs, with why.</param>
/// <param name="Sides">
/// Both sides of each file it changed, once for each fold that took a change of it and for each agent that holds one not
/// folded: oldest first, what is not folded last. Every file changed has them, or a doubt at its path that says why not,
/// but for one whose sides came to the same. Empty where they were not asked for.
/// </param>
/// <param name="Before">
/// What each part of it changed was before that part, or why that could not be told: of each fold that recorded it, and of
/// what each agent has not folded where that was asked - oldest first, what is not folded last. One for each part that
/// changed a file a graph lists; what <see cref="CodebaseAffected.Of(CodebaseGraphQueries, IReadOnlyList{GraphAffecting}, IReadOnlyList{GraphBefore}, IReadOnlyList{GraphAffectedDoubt})"/> is given with the changes.
/// </param>
/// <param name="Doubts">What could not be told, each with why: it never means that nothing changed.</param>
public sealed record ItemOwnChanges(
    string Item,
    IReadOnlyList<ItemDeclaration> Declarations,
    IReadOnlyList<ItemFile> Files,
    IReadOnlyList<ItemFileSides> Sides,
    IReadOnlyList<ItemBefore> Before,
    IReadOnlyList<ItemDoubt> Doubts)
{
    /// <summary>How the item is said: its instance's spelling, where it is one of a run's (<see cref="FlowInstanceTree.Spelt"/>); else as it is named.</summary>
    public string Spelling
    {
        get => _spelling ?? Item;
        init => _spelling = value;
    }

    private readonly string? _spelling;

    /// <summary>
    /// The changes <paramref name="parts"/> tell, in their order, with the <paramref name="sides"/> found of them. The item
    /// is known to have made a change where the part that tells it says so, or where that part tells again what a fold cut
    /// off before it told and wrote (<see cref="ItemPart.Again"/>) and the item is known to have made that very change
    /// there: once the main tree holds a change it looks like either's, and nothing else tells it from another's - not its
    /// name, nor its sides, which a later change may have alike. It is known to have made all that lies between two sides
    /// where it is known of those sides and of each change that part tells of their file.
    /// </summary>
    internal static ItemOwnChanges Of(string item, IReadOnlyList<ItemPart> parts, IReadOnlyList<ItemPartSides> sides, IReadOnlyList<ItemDoubt> doubts)
    {
        var known = new Dictionary<ItemPart, KnownOfPart>(ReferenceEqualityComparer.Instance);
        var folded = new Dictionary<string, KnownOfPart>(StringComparer.Ordinal);

        foreach (var part in parts)
        {
            known[part] = KnownOfPart.Of(item, part, folded);

            if (part.Fold is { } fold)
            {
                folded[fold] = known[part];
            }
        }

        return new ItemOwnChanges(
            item,
            [
                .. parts.SelectMany(part => part.Told.Declarations.Select(node =>
                    new ItemDeclaration(node.Id, node.Kind, node.Name, node.Change, node.Path, node.Parent, part.Agent, part.Fold, part.Partly, known[part].Has(node))
                    {
                        Lines = node.Lines,
                        Compared = part.Told.Before is not null,
                    })),
            ],
            [.. parts.SelectMany(part => part.Told.Files.Select(file => new ItemFile(file.Path, file.Change, file.Kind, file.Why, part.Fold, part.Partly, known[part].Has(file)) { Compared = part.Told.Before is not null }))],
            [
                .. sides.Select(one => new ItemFileSides(
                    one.Named.Path,
                    one.Before,
                    one.After,
                    one.Part.Agent,
                    one.Part.Fold,
                    one.Part.Partly,
                    known[one.Part].Has(one.Named),
                    one.Named.Rows == true)
                {
                    Place = one.Part.Place,
                }),
            ],
            [.. parts.Where(part => part.Told.Before is not null || part.Told.Unheld is not null).Select(part => new ItemBefore(part.Told.Before, part.Told.Unheld, part.Fold))],
            [.. doubts, .. parts.SelectMany(DoubtsOf)]);

        // One of a link that stood there says so by what the part weighed: what it led to went with it.
        static IEnumerable<ItemDoubt> DoubtsOf(ItemPart part)
        {
            var links = part.Told.Paths.Where(path => path.Before is { Link: true }).Select(path => path.Path).ToHashSet(StringComparer.Ordinal);
            return part.Told.Doubts.Select(doubt => new ItemDoubt(doubt.Path, doubt.Why, part.Fold, part.Agent) { Below = doubt.Below || (doubt.Path is { } path && links.Contains(path)) });
        }
    }

    /// <summary>
    /// What of it can be in <paramref name="agent"/>'s tree - or in the main tree, for none: what its folds and moves took,
    /// and what that agent holds unfolded; what another agent of the item has not folded is in no tree but its own. Its sides
    /// and its doubts by that one rule - a doubt of no agent's own unfolded work, as what the run's records could not tell,
    /// is of every tree - so a doubt of what another agent holds never makes this tree's view untold.
    /// </summary>
    /// <param name="agent">The agent whose tree it is; null for the main tree.</param>
    public ItemOwnChanges InTreeOf(string? agent)
    {
        bool InTree(string? fold, string? of) => fold is not null || of is null || string.Equals(of, agent, StringComparison.Ordinal);

        return this with
        {
            Sides = [.. Sides.Where(side => InTree(side.Fold, side.Agent))],
            Doubts = [.. Doubts.Where(doubt => InTree(doubt.Fold, doubt.Agent))],
        };
    }

    /// <summary>What of one part an item is known to have made.</summary>
    private sealed class KnownOfPart
    {
        private readonly HashSet<(string Id, string Path, string Change)> _declarations = [];
        private readonly HashSet<(string Path, string Kind, string Change)> _files = [];
        private readonly HashSet<FlowOwnSides> _sides = [];

        /// <summary>What <paramref name="item"/> is known to have made of <paramref name="part"/>, given the same of each fold before it: nothing of one that is not its own.</summary>
        public static KnownOfPart Of(string item, ItemPart part, IReadOnlyDictionary<string, KnownOfPart> folded)
        {
            var known = new KnownOfPart();

            if (part.Told.Owner != item)
            {
                return known;
            }

            KnownOfPart? Before(string path) => part.Again.TryGetValue(path, out var fold) ? folded.GetValueOrDefault(fold) : null;

            var unknown = new HashSet<string>(StringComparer.Ordinal);

            foreach (var node in part.Told.Declarations)
            {
                if (node.OwnerUnknown is null || Before(node.Path)?.Has(node) == true)
                {
                    known._declarations.Add((node.Id, node.Path, node.Change));
                }
                else
                {
                    unknown.Add(node.Path);
                }
            }

            foreach (var file in part.Told.Files)
            {
                if (file.OwnerUnknown is null || Before(file.Path)?.Has(file) == true)
                {
                    known._files.Add((file.Path, file.Kind, file.Change));
                }
                else
                {
                    unknown.Add(file.Path);
                }
            }

            known._sides.UnionWith(part.Told.Sides
                .Where(sides => !unknown.Contains(sides.Path) && (sides.OwnerUnknown is null || Before(sides.Path)?.Has(sides) == true))
                .Select(Alone));

            return known;
        }

        /// <summary>Whether it made that change of that declaration.</summary>
        public bool Has(FlowOwnDeclaration node) => _declarations.Contains((node.Id, node.Path, node.Change));

        /// <summary>Whether it made that change of that file.</summary>
        public bool Has(FlowOwnFile file) => _files.Contains((file.Path, file.Kind, file.Change));

        /// <summary>Whether it made all that lies between those sides.</summary>
        public bool Has(FlowOwnSides sides) => _sides.Contains(Alone(sides));

        private static FlowOwnSides Alone(FlowOwnSides sides) => sides with { OwnerUnknown = null };
    }
}

/// <summary>
/// Both sides of one file's change by a work item, which take it out of a tree again and leave everyone else's there
/// (<see cref="OwnTakeOut"/>, the one owner of that rule; <see cref="RerunTree"/> writes what it gives into a copy). They
/// are taken out newest first, and of one entry what was added goes before what was removed comes back, for either may
/// stand in the other's way. Where the tree holds <paramref name="After"/>, it is to hold <paramref name="Before"/>; where
/// it holds <paramref name="Before"/> it was taken out already; and where it holds anything else, others changed the file
/// too: merged from <paramref name="After"/>, as what both held, with the tree's file as one side and
/// <paramref name="Before"/> as the other (<see cref="IGitClient.MergeAsync"/>), it keeps all they did. Where it conflicts,
/// or one side of it is missing or a link, the change cannot be taken out without theirs.
/// </summary>
/// <param name="Path">The file.</param>
/// <param name="Before">
/// What both trees held before the change - a committed file as the main checkout would check it out - and of a registry
/// rows changed the main tree's file; null where there was none.
/// </param>
/// <param name="After">What its agent made of it - never what its fold merged it to - and of a registry its rows as they were applied; null where it left none.</param>
/// <param name="Agent">The agent whose change it is.</param>
/// <param name="Fold">The entry that took it; null for what is not folded yet.</param>
/// <param name="Partly">Whether that fold is not known to have written all it took.</param>
/// <param name="OwnerKnown">
/// Whether the item is known to have made all of it - every piece of it is proved to stand apart from what the main tree
/// made of the file - so taking it out takes nothing another made.
/// </param>
/// <param name="Rows">Whether it is an anchor registry the rows its agent filed change, rather than a file the agent changed.</param>
public sealed record ItemFileSides(string Path, ItemSide? Before, ItemSide? After, string Agent, string? Fold, bool Partly, bool OwnerKnown, bool Rows)
{
    /// <summary>
    /// Its entry's place among every entry of the run's ledger, in the order they were made: the fold's number, with 0, or
    /// that of the fold the move follows, with the move's own; for what is not folded, after them all
    /// (<see cref="int.MaxValue"/>): what puts the sides of several items' changes of one file in the order
    /// they were made, so they are taken out newest first together (<see cref="RerunTree.ViewAsync(OrchestratorLayout, string, string, string?, string, IReadOnlyList{ItemOwnChanges}, Anchors.AnchorIdRules, CancellationToken, StepCopyRoom?)"/>).
    /// </summary>
    public (int Fold, int Move) Place { get; init; } = (int.MaxValue, 0);
}

/// <summary>One side of a file's change by a work item: all that puts the file back as it was.</summary>
/// <param name="File">A file of the run's records that holds its content, byte for byte: a link's is the target it names, as git stores it.</param>
/// <param name="Digest">The SHA-256 of that content.</param>
/// <param name="Executable">Whether it could be run, on a platform that keeps such a bit.</param>
/// <param name="Link">Whether it was a symbolic link rather than a file.</param>
public sealed record ItemSide(string File, string Digest, bool Executable, bool Link);

/// <summary>One declaration a work item added, changed or took out.</summary>
/// <param name="Id">Its id in the run's codebase graph.</param>
/// <param name="Kind">Its kind (<see cref="CodeNodeKinds.Declarations"/>).</param>
/// <param name="Name">Its qualified name.</param>
/// <param name="Change">What became of it (<see cref="CodeChanges"/>).</param>
/// <param name="Path">The file it is declared in, or was.</param>
/// <param name="Parent">The declaration it is declared inside, by id; null for one at a file's top.</param>
/// <param name="Agent">The agent whose change it is.</param>
/// <param name="Fold">The entry of the run's ledger of its folds that took it, a fold's or a refresh's or rebase's; null for what is not folded yet.</param>
/// <param name="Partly">Whether that fold is not known to have written all it took: it counts for what is tested, whole.</param>
/// <param name="OwnerKnown">
/// Whether the item is known to have made it, or some of it: where it may be another's, it counts for what is tested and
/// never for who broke it. Whether all of its file's change is the item's, the sides of that change say
/// (<see cref="ItemFileSides.OwnerKnown"/>).
/// </param>
public sealed record ItemDeclaration(string Id, string Kind, string Name, string Change, string Path, string? Parent, string Agent, string? Fold, bool Partly, bool OwnerKnown)
{
    /// <summary>Where it differs among its own lines as its agent's worktree holds them now; none for what is folded, nor of a registry its rows change.</summary>
    public IReadOnlyList<CodeLineHunk> Lines { get; init; } = [];

    /// <summary>Whether the graph compared the code of the part it is of, so what of it changed for what is tested is what that says (<see cref="GraphBefore.Changes"/>), and not its lines.</summary>
    public bool Compared { get; init; }
}

/// <summary>One file of a work item's changes that no declaration tells, or not all of.</summary>
/// <param name="Path">The file.</param>
/// <param name="Change">What became of the file (<see cref="CodeChanges"/>).</param>
/// <param name="Kind">What of it changed (<see cref="FlowOwnFile.Kinds"/>).</param>
/// <param name="Why">Why it is told by its path, as a sentence's end.</param>
/// <param name="Fold">The entry that took it; null for what is not folded yet.</param>
/// <param name="Partly">Whether that fold is not known to have written all it took.</param>
/// <param name="OwnerKnown">Whether the item is known to have made it, or some of it, as a declaration's says (<see cref="ItemDeclaration.OwnerKnown"/>).</param>
public sealed record ItemFile(string Path, string Change, string Kind, string Why, string? Fold, bool Partly, bool OwnerKnown)
{
    /// <summary>Whether the graph compared the code of the part it is of, as a declaration's says (<see cref="ItemDeclaration.Compared"/>).</summary>
    public bool Compared { get; init; }
}

/// <summary>
/// What one part of a work item's changes changed was before it, as it was told when that part was
/// (<see cref="FlowOwnChanges.Before"/>), or why that could not be told.
/// </summary>
/// <param name="Before">What its changes changed was before them; null where it could not be told, and they are each held by none (<see cref="GraphAffectedDoubts.Unheld"/>).</param>
/// <param name="Unheld">Why it could not be told; null where it was.</param>
/// <param name="Fold">The entry of the run's ledger of its folds that took the part; null for what is not folded yet.</param>
public sealed record ItemBefore(GraphBefore? Before, string? Unheld, string? Fold);

/// <summary>Something of a work item's changes that could not be told.</summary>
/// <param name="Path">The file it is of; null where it is of no one file, and any may have changed.</param>
/// <param name="Why">Why it could not be told.</param>
/// <param name="Fold">The entry it is of; null where it is of none.</param>
/// <param name="Agent">
/// The agent whose change it is of; null where it is of no one agent's - what the run's records could not tell, or an
/// agent's record that could not tell what it took into other trees - and so of every tree's view
/// (<see cref="ItemOwnChanges.InTreeOf"/>).
/// </param>
public sealed record ItemDoubt(string? Path, string Why, string? Fold, string? Agent)
{
    /// <summary>Whether what the item moved or took away there stood for what is below it: a link, or a submodule (<see cref="GraphAffectedDoubt.Below"/>).</summary>
    public bool Below { get; init; }
}
