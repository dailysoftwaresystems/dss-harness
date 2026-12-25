namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// A set kept in an order: its first entry, the first after a place in the order, the last before one, and the first after
/// one that is held back by nothing standing later than another place - each found in one way down the set, however many it
/// holds, as adding and removing one are.
/// </summary>
/// <remarks>
/// <para>
/// A treap: a tree in the order given, where each entry stands above those of a lower priority. A priority is the number the
/// entry was added by, mixed by a fixed function (<see cref="Mixed"/>), so whatever the order entries come in, the tree is as
/// one made by chance - a way down it is some twice as long in a set of a million as in one of a thousand - and the same
/// each time the same changes are made in the same order.
/// </para>
/// <para>
/// An entry may keep another place of the same order: the latest thing that holds it back. Each branch knows the earliest
/// its entries keep, so <see cref="FirstAfter"/> passes by a whole branch that holds none it may answer.
/// </para>
/// <para>
/// Its work is counted (<see cref="Work"/>) as each step down it (<see cref="Work.Down"/>) - or, in a count that takes each
/// operation of an ordered set as one step, as one for each operation (<see cref="Work.Operation"/>): what a row that claims
/// a count of operations counts.
/// </para>
/// </remarks>
/// <typeparam name="T">What the set holds.</typeparam>
/// <param name="order">The order: whole, so it finds two entries alike only where they are one, and the same for as long as an entry is held.</param>
internal sealed class Ranked<T>(IComparer<T> order)
    where T : class
{
    private Node? _root;

    /// <summary>How many entries the set was ever given, which each new one's priority is made of.</summary>
    private ulong _given;

    /// <summary>How many entries the set holds.</summary>
    public int Count { get; private set; }

    /// <summary>The first entry; null where the set holds none.</summary>
    public T? First
    {
        get
        {
            Work.Operation();
            T? first = null;

            for (var at = _root; at is not null; at = at.Left)
            {
                Work.Down();
                first = at.Entry;
            }

            return first;
        }
    }

    /// <summary>The first entry that stands after <paramref name="key"/>, whether or not the set holds that; null where none does.</summary>
    /// <param name="key">A place in the order.</param>
    public T? After(T key)
    {
        ArgumentNullException.ThrowIfNull(key);
        Work.Operation();

        T? first = null;

        for (var at = _root; at is not null;)
        {
            Work.Down();

            if (order.Compare(at.Entry, key) > 0)
            {
                first = at.Entry;
                at = at.Left;
            }
            else
            {
                at = at.Right;
            }
        }

        return first;
    }

    /// <summary>The last entry that stands before <paramref name="key"/>, whether or not the set holds that; null where none does.</summary>
    /// <param name="key">A place in the order.</param>
    public T? Before(T key)
    {
        ArgumentNullException.ThrowIfNull(key);
        Work.Operation();

        T? last = null;

        for (var at = _root; at is not null;)
        {
            Work.Down();

            if (order.Compare(at.Entry, key) < 0)
            {
                last = at.Entry;
                at = at.Right;
            }
            else
            {
                at = at.Left;
            }
        }

        return last;
    }

    /// <summary>
    /// The first entry that stands after <paramref name="key"/> and keeps no place, or none later than
    /// <paramref name="atMost"/>; null where none does.
    /// </summary>
    /// <param name="key">A place in the order; null for the first entry of all.</param>
    /// <param name="atMost">The last place an entry may keep; null where it may keep none.</param>
    public T? FirstAfter(T? key, T? atMost)
    {
        Work.Operation();

        // Down to the key: each entry after it stands, with all to its right, before those passed on the way. So the last
        // one passed where either holds an answer is where the first answer is.
        Node? holds = null;

        for (var at = _root; at is not null;)
        {
            Work.Down();

            if (key is null || order.Compare(at.Entry, key) > 0)
            {
                if (Within(at.Kept, atMost) || (at.Right is { } right && Within(right.Least, atMost)))
                {
                    holds = at;
                }

                at = at.Left;
            }
            else
            {
                at = at.Right;
            }
        }

        if (holds is null || Within(holds.Kept, atMost))
        {
            return holds?.Entry;
        }

        // And down the branch that holds it, all of it after the key, to the first of it that may be answered.
        for (var at = holds.Right!;;)
        {
            Work.Down();

            if (at.Left is { } left && Within(left.Least, atMost))
            {
                at = left;
            }
            else if (Within(at.Kept, atMost))
            {
                return at.Entry;
            }
            else
            {
                at = at.Right!;
            }
        }
    }

    /// <summary>
    /// Adds <paramref name="entry"/>, keeping <paramref name="kept"/>; one the set holds already keeps that from now on, in
    /// place of what it kept. Answers whether it was added.
    /// </summary>
    /// <param name="entry">The entry.</param>
    /// <param name="kept">The place it keeps (<see cref="FirstAfter"/>); null where it keeps none.</param>
    public bool Add(T entry, T? kept = null)
    {
        ArgumentNullException.ThrowIfNull(entry);
        Work.Operation();

        if (Keeps(_root, entry, kept))
        {
            return false;
        }

        _root = Added(_root, new Node(entry, kept, Mixed(++_given)));
        Count++;
        return true;
    }

    /// <summary>Removes <paramref name="entry"/>; answers whether the set held it.</summary>
    /// <param name="entry">The entry.</param>
    public bool Remove(T entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        Work.Operation();

        var held = Count;
        _root = Without(_root, entry);
        return Count < held;
    }

    /// <summary>
    /// A number mixed so that numbers one after another give ones as if drawn by chance, no two alike: SplitMix64's own
    /// mixing, whose every step can be undone.
    /// </summary>
    private static ulong Mixed(ulong number)
    {
        unchecked
        {
            var mixed = number * 0x9E3779B97F4A7C15;
            mixed = (mixed ^ (mixed >> 30)) * 0xBF58476D1CE4E5B9;
            mixed = (mixed ^ (mixed >> 27)) * 0x94D049BB133111EB;
            return mixed ^ (mixed >> 31);
        }
    }

    /// <summary>Whether an entry that keeps <paramref name="kept"/> may be answered where the last place one may keep is <paramref name="atMost"/>, null for none.</summary>
    private bool Within(T? kept, T? atMost) => kept is null || (atMost is not null && order.Compare(kept, atMost) <= 0);

    /// <summary>The earlier of two places kept: none, where either is none.</summary>
    private T? Earlier(T? one, T? other) => one is null || other is null ? null : order.Compare(one, other) <= 0 ? one : other;

    /// <summary>Has <paramref name="entry"/> keep <paramref name="kept"/> where the branch <paramref name="at"/> holds it; answers whether it does.</summary>
    private bool Keeps(Node? at, T entry, T? kept)
    {
        if (at is null)
        {
            return false;
        }

        Work.Down();

        var side = order.Compare(entry, at.Entry);

        if (side == 0)
        {
            at.Kept = kept;
        }
        else if (!Keeps(side < 0 ? at.Left : at.Right, entry, kept))
        {
            return false;
        }

        Settle(at);
        return true;
    }

    /// <summary>The branch <paramref name="at"/> with <paramref name="added"/>, which it does not hold, in it.</summary>
    private Node Added(Node? at, Node added)
    {
        if (at is null)
        {
            Settle(added);
            return added;
        }

        Work.Down();

        if (added.Priority > at.Priority)
        {
            (added.Left, added.Right) = Parted(at, added.Entry);
            Settle(added);
            return added;
        }

        if (order.Compare(added.Entry, at.Entry) < 0)
        {
            at.Left = Added(at.Left, added);
        }
        else
        {
            at.Right = Added(at.Right, added);
        }

        Settle(at);
        return at;
    }

    /// <summary>The branch <paramref name="at"/> in two: what stands before <paramref name="key"/>, which it does not hold, and what stands after.</summary>
    private (Node? Before, Node? After) Parted(Node? at, T key)
    {
        if (at is null)
        {
            return (null, null);
        }

        Work.Down();

        if (order.Compare(at.Entry, key) < 0)
        {
            (at.Right, var after) = Parted(at.Right, key);
            Settle(at);
            return (at, after);
        }

        (var before, at.Left) = Parted(at.Left, key);
        Settle(at);
        return (before, at);
    }

    /// <summary>The branch <paramref name="at"/> without <paramref name="entry"/>, where it holds it.</summary>
    private Node? Without(Node? at, T entry)
    {
        if (at is null)
        {
            return null;
        }

        Work.Down();

        var side = order.Compare(entry, at.Entry);

        if (side == 0)
        {
            Count--;
            return Joined(at.Left, at.Right);
        }

        if (side < 0)
        {
            at.Left = Without(at.Left, entry);
        }
        else
        {
            at.Right = Without(at.Right, entry);
        }

        Settle(at);
        return at;
    }

    /// <summary>One branch of two, everything of <paramref name="before"/> standing before everything of <paramref name="after"/>.</summary>
    private Node? Joined(Node? before, Node? after)
    {
        if (before is null || after is null)
        {
            return before ?? after;
        }

        Work.Down();

        if (before.Priority > after.Priority)
        {
            before.Right = Joined(before.Right, after);
            Settle(before);
            return before;
        }

        after.Left = Joined(before, after.Left);
        Settle(after);
        return after;
    }

    /// <summary>Works out again the earliest place the entries of <paramref name="at"/>'s branch keep, from those of its two.</summary>
    private void Settle(Node at)
    {
        var least = at.Kept;

        if (at.Left is { } left)
        {
            least = Earlier(least, left.Least);
        }

        if (at.Right is { } right)
        {
            least = Earlier(least, right.Least);
        }

        at.Least = least;
    }

    /// <summary>One entry of the set, with what stands before it and after it below.</summary>
    /// <param name="entry">The entry.</param>
    /// <param name="kept">The place it keeps, or null.</param>
    /// <param name="priority">What it stands above others by.</param>
    private sealed class Node(T entry, T? kept, ulong priority)
    {
        /// <summary>The entry.</summary>
        public T Entry { get; } = entry;

        /// <summary>What it stands above others by.</summary>
        public ulong Priority { get; } = priority;

        /// <summary>The place it keeps; null where it keeps none.</summary>
        public T? Kept { get; set; } = kept;

        /// <summary>The earliest place kept in the branch it is the top of; null where one of them keeps none.</summary>
        public T? Least { get; set; }

        /// <summary>The branch that stands before it.</summary>
        public Node? Left { get; set; }

        /// <summary>The branch that stands after it.</summary>
        public Node? Right { get; set; }
    }
}
