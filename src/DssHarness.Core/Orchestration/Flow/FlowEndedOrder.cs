using System.Collections;
using System.Collections.Immutable;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// Some of a run's instances in the order they ended - by when each did (<see cref="FlowInstance.FinishedAt"/>; one that has
/// not, after every one that has), then by where the run made it - each with its whole spelling
/// (<see cref="FlowInstance.Spelling"/>), spelt once as it is put: what a session's end says of the failures that stand and of
/// those something took. The order is kept as each changes, a way down a sorted tree for each change, and is never sorted
/// again; what a reader is handed (<see cref="Now"/>) is the order as it stands, taken in one look however many it holds, which
/// no later change touches: a session's end keeps it as its own, never a copy made by going over it, so each end costs what
/// changed since the one before, never every failure the run passed over. Only what keeps it (<c>FlowRunKept</c>) puts into it
/// and takes out of it.
/// </summary>
internal sealed class FlowEndedOrder
{
    /// <summary>The order: by when each ended, then by where the run made it, which no instance it holds ever changes.</summary>
    private static readonly Comparer<Ended> ByEnded = Comparer<Ended>.Create(static (one, other) =>
        one.At.CompareTo(other.At) is var at and not 0 ? at : one.Instance.MadeAt.CompareTo(other.Instance.MadeAt));

    private ImmutableSortedSet<Ended> _held = ImmutableSortedSet<Ended>.Empty.WithComparer(ByEnded);

    /// <summary>The order as it stands: one look, however many it holds, and none of the run's later changes reaches it.</summary>
    public Taken Now
    {
        get
        {
            Work.Step();
            return new Taken(_held);
        }
    }

    /// <summary>Puts <paramref name="instance"/> in its place under when it ended, with its spelling.</summary>
    /// <param name="at">When it ended, as it is kept: the latest of all where it has not.</param>
    /// <param name="instance">An instance the run holds.</param>
    /// <param name="spelling">Its whole spelling, made once for it.</param>
    public void Put(DateTimeOffset at, FlowInstance instance, string spelling)
    {
        Work.Step();
        _held = _held.Add(new Ended(at, instance, spelling));
    }

    /// <summary>Takes out <paramref name="instance"/>, put under <paramref name="at"/>.</summary>
    /// <param name="at">When it ended as it was put.</param>
    /// <param name="instance">An instance the run holds.</param>
    public void TakeOut(DateTimeOffset at, FlowInstance instance)
    {
        Work.Step();
        _held = _held.Remove(new Ended(at, instance, string.Empty));
    }

    /// <summary>One instance kept, under when it ended, with its spelling.</summary>
    /// <param name="At">When it ended, as it is kept.</param>
    /// <param name="Instance">The instance.</param>
    /// <param name="Spelling">Its whole spelling.</param>
    internal readonly record struct Ended(DateTimeOffset At, FlowInstance Instance, string Spelling);

    /// <summary>
    /// The order as it stood when it was taken (<see cref="Now"/>): the instances, the one that ended first first, each read a
    /// step (<see cref="Work.Step"/>), and their spellings as they were made (<see cref="Spellings"/>). Nothing is copied to
    /// take it, and nothing changes it after.
    /// </summary>
    internal sealed class Taken : IReadOnlyList<FlowInstance>
    {
        private readonly ImmutableSortedSet<Ended> _held;

        /// <summary>The order as it stood.</summary>
        /// <param name="held">The order.</param>
        internal Taken(ImmutableSortedSet<Ended> held)
        {
            _held = held;
            Spellings = new Spelt(held);
        }

        /// <summary>None: where nothing is kept.</summary>
        public static Taken None { get; } = new(ImmutableSortedSet<Ended>.Empty.WithComparer(ByEnded));

        /// <summary>The whole spelling of each, in the same order.</summary>
        public IReadOnlyList<string> Spellings { get; }

        /// <inheritdoc/>
        public int Count => _held.Count;

        /// <inheritdoc/>
        public FlowInstance this[int index]
        {
            get
            {
                Work.Step();
                return _held[index].Instance;
            }
        }

        /// <inheritdoc/>
        public IEnumerator<FlowInstance> GetEnumerator() => Work.Each(_held).Select(static held => held.Instance).GetEnumerator();

        /// <inheritdoc/>
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    /// <summary>The spellings of an order as it stood, each read a step.</summary>
    /// <param name="held">The order.</param>
    private sealed class Spelt(ImmutableSortedSet<Ended> held) : IReadOnlyList<string>
    {
        /// <inheritdoc/>
        public int Count => held.Count;

        /// <inheritdoc/>
        public string this[int index]
        {
            get
            {
                Work.Step();
                return held[index].Spelling;
            }
        }

        /// <inheritdoc/>
        public IEnumerator<string> GetEnumerator() => Work.Each(held).Select(static ended => ended.Spelling).GetEnumerator();

        /// <inheritdoc/>
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
