namespace DssHarness.Core.Orchestration.Flow;

/// <summary>What one kind of step wants of the room there is, as far as the agent's tree it claims is concerned.</summary>
/// <param name="Claim">What it claims of that tree.</param>
/// <param name="Counted">
/// Whether it counts against a limit of the run or of a use: where that is full it waits and keeps nothing, so the tree is
/// left to the steps after it.
/// </param>
/// <param name="Main">
/// What it claims of the main tree beside the agent's; null where nothing. A step of it that waits on a claim of the agent's
/// tree keeps this too, so a step after it that meets it waits. A read of a type that counts: where the main tree is being
/// written it waits on a claim instead, whatever its limit holds, and keeps all it claims, the agent's tree among it. A type
/// that both counts and claims an agent's tree claims no more of the main tree than a read, and only where it writes the
/// agent's.
/// </param>
internal readonly record struct FlowTreeRoom(FlowClaimKind Claim, bool Counted, FlowClaimKind? Main)
{
    /// <summary>Whether what decides if a waiting step of it keeps the tree is the main tree: it does where that is being written, and not where its limit alone is full.</summary>
    public bool KeepsByTheMainTree => this is { Claim: FlowClaimKind.Write, Counted: true, Main: FlowClaimKind.Read };
}

/// <summary>The steps ready to start that claim one agent's tree and want the same room of all there is, in the order admission takes them.</summary>
/// <typeparam name="T">A step.</typeparam>
/// <param name="room">What they want of the tree.</param>
/// <param name="order">The order admission takes steps in.</param>
internal sealed class FlowTreeQueue<T>(FlowTreeRoom room, IComparer<T> order)
    where T : class
{
    /// <summary>What its steps want of the tree.</summary>
    public FlowTreeRoom Room { get; } = room;

    /// <summary>Its steps.</summary>
    public Ranked<T> Ready { get; } = new(order);
}

/// <summary>The one step of a queue of a tree that may start next, as far as the tree is concerned.</summary>
/// <typeparam name="T">A step.</typeparam>
/// <param name="Queue">Its queue.</param>
/// <param name="Step">The step: the first of its queue.</param>
/// <param name="Behind">
/// The last step ready before it that keeps the tree from it where the main tree is written: it may start only where the
/// main tree was free to be read at that one's turn, which then waited on its limit alone. Null where none is.
/// </param>
internal readonly record struct FlowTreeHead<T>(FlowTreeQueue<T> Queue, T Step, T? Behind)
    where T : class;

/// <summary>
/// What may start next on one tree (<see cref="FlowTree.HeadsOf"/>), and where the steps it bars keep the main tree: a step
/// that waits on a claim keeps all it claims, so the first barred step that claims the main tree holds it from there, at
/// what that step claims of it, for the steps after it of every tree.
/// </summary>
/// <typeparam name="T">A step.</typeparam>
/// <param name="Heads">The steps that may start next on the tree, at most one of each queue, in order.</param>
/// <param name="Keeps">For each claim of the main tree that steps barred on this tree make, the first of them, in order: the main tree is held at that claim from there.</param>
/// <param name="Whole">The first step that holds the tree for writing from its turn on, whether it starts or waits: none after it starts on it; null where none does.</param>
/// <param name="Shared">The first step that holds the tree for reading from its turn on, whether it starts or waits: none that writes it after it starts; null where none does.</param>
internal sealed record FlowTreeHeads<T>(IReadOnlyList<FlowTreeHead<T>> Heads, IReadOnlyList<(T Step, FlowClaimKind Main)> Keeps, T? Whole = null, T? Shared = null)
    where T : class;

/// <summary>
/// Which of the steps ready to start that claim one agent's tree may start next, whatever else holds them: the rule of
/// admission's walk - a step that meets a claim waits and keeps all it claims from those after it, one that meets a full
/// limit waits and keeps nothing, and one that starts holds what it claims - read for that one tree, of its queues' first
/// steps alone, so hundreds that wait for one agent are never looked through; and, of the steps it bars, the first that
/// keeps the main tree at each claim of it, for a barred step waits on a claim and keeps the main tree from those after it.
/// </summary>
internal static class FlowTree
{
    /// <summary>
    /// The steps that may start next on a tree, at most one of each of <paramref name="queues"/>, in their order: every one
    /// that the walk could start where none of the steps before it on this tree starts. Every other waits on a claim of the
    /// tree, whatever the main tree and the limits leave it - the next of a queue behind its first until that one has its
    /// turn, and one the tree bars for good: of these, the first that claims the main tree, for each claim of it, keeps it
    /// from there (<see cref="FlowTreeHeads{T}.Keeps"/>).
    /// </summary>
    /// <remarks>
    /// On a tree that is held, whatever meets the holder keeps the tree: nothing after the first step that writes it starts.
    /// On one that is free, nothing after the first step that writes it and counts against no limit does - that one starts,
    /// or keeps it - and nothing that writes it after the first that reads it and counts against none: that one starts, or
    /// keeps its read, so the first that writes the tree after it waits on a claim, whatever its limit holds, and keeps the
    /// tree from every one behind it. One that counts bars nothing else by itself, for where its limit is full it keeps
    /// nothing - but where the main tree is written, one that reads that waits on a claim instead, and keeps the tree: those
    /// after it are told it (<see cref="FlowTreeHead{T}.Behind"/>). A step barred so waits on a claim of the tree, and keeps
    /// what it claims of the main tree from the steps after it: of each queue that claims the main tree, the first it bars
    /// is found, and the first of those for each claim keeps it. The work is three ways down at most for each queue, and one
    /// for each head and each set of those that keep the tree by the main tree, however many steps wait.
    /// </remarks>
    /// <typeparam name="T">A step.</typeparam>
    /// <param name="held">How much of the tree is held.</param>
    /// <param name="queues">The queues of its ready steps that nothing but room holds now.</param>
    /// <param name="keeping">Those of their steps that keep the tree by the main tree (<see cref="FlowTreeRoom.KeepsByTheMainTree"/>), whichever queue each is of: in one set, or in one for each class of step that starts or waits as one.</param>
    /// <param name="order">The order admission takes steps in: that of each set.</param>
    /// <param name="from">
    /// The step the walk stands at: those after it alone are asked of, for the ones before it had their turn while the tree
    /// was held as it was then. Null as a walk begins.
    /// </param>
    public static FlowTreeHeads<T> HeadsOf<T>(FlowTreeLevel held, IReadOnlyList<FlowTreeQueue<T>> queues, IReadOnlyList<Ranked<T>> keeping, IComparer<T> order, T? from = null)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(queues);
        ArgumentNullException.ThrowIfNull(keeping);
        ArgumentNullException.ThrowIfNull(order);

        // The first step that keeps the tree from every one after it, and the first that keeps it from those that write it.
        T? whole = null;
        T? shared = null;
        var firsts = new List<(FlowTreeQueue<T> Queue, T Step)>();

        foreach (var queue in queues)
        {
            if ((from is null ? queue.Ready.First : queue.Ready.After(from)) is not { } first)
            {
                continue;
            }

            firsts.Add((queue, first));

            if (queue.Room.Claim == FlowClaimKind.Write && (!queue.Room.Counted || held != FlowTreeLevel.Free))
            {
                whole = Earlier(whole, first);
            }
            else if (queue.Room is { Claim: FlowClaimKind.Read, Counted: false })
            {
                shared = Earlier(shared, first);
            }
        }

        // Of each queue that writes the tree, the first step behind that reader: found once, and read again for what it bars.
        var writers = new Dictionary<FlowTreeQueue<T>, T>(ReferenceEqualityComparer.Instance);

        if (shared is not null)
        {
            foreach (var queue in queues.Where(queue => queue.Room.Claim == FlowClaimKind.Write))
            {
                if (queue.Ready.After(shared) is { } writer)
                {
                    writers[queue] = writer;
                    whole = Earlier(whole, writer);
                }
            }
        }

        var heads = new List<FlowTreeHead<T>>();

        foreach (var (queue, step) in firsts)
        {
            if (FlowClaims.Meets(queue.Room.Claim, held)
                || IsAfter(step, whole)
                || (queue.Room.Claim == FlowClaimKind.Write && IsAfter(step, shared)))
            {
                continue;
            }

            T? behind = null;

            foreach (var steps in keeping)
            {
                if (steps.Before(step) is { } before && (from is null || IsAfter(before, from)) && (behind is null || IsAfter(before, behind)))
                {
                    behind = before;
                }
            }

            heads.Add(new(queue, step, behind));
        }

        heads.Sort((one, other) => order.Compare(one.Step, other.Step));

        // What the tree bars of each queue begins at its first where the queue meets what is held, else after the step that
        // keeps the tree from every one behind it, and, for one that writes it, after the first that reads it: every step of
        // it from there waits on a claim of the tree, and keeps the main tree where it claims some.
        var keeps = new Dictionary<FlowClaimKind, T>();

        foreach (var (queue, first) in firsts)
        {
            if (queue.Room.Main is not { } main)
            {
                continue;
            }

            var barred = FlowClaims.Meets(queue.Room.Claim, held) ? first : whole is null ? null : queue.Ready.After(whole);

            if (writers.TryGetValue(queue, out var writer))
            {
                barred = Earlier(barred, writer);
            }

            if (barred is not null)
            {
                keeps[main] = keeps.TryGetValue(main, out var kept) ? Earlier(kept, barred) : barred;
            }
        }

        return new(heads, [.. keeps.Select(kept => (kept.Value, kept.Key)).OrderBy(kept => kept.Value, order)], whole, shared);

        T Earlier(T? one, T other) => one is null || order.Compare(other, one) < 0 ? other : one;

        bool IsAfter(T step, T? place) => place is not null && order.Compare(step, place) > 0;
    }
}
