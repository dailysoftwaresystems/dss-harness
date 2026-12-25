using System.Collections;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// Some of a run's instances, in the order the run made them (<see cref="FlowInstance.MadeAt"/>): what the run keeps for one
/// question of them, so it goes over those alone and never over every instance it made. Each one gone over is a step
/// (<see cref="Work.Step"/>), and so is each single look; finding a place among them is a way down a sorted tree, however
/// many stand there. What a reader is handed is read only: only one its keeper stores (<see cref="Stored"/>) is put into or
/// taken out of, so what is answered where nothing is kept (<see cref="None"/>) is never one that can be.
/// </summary>
internal class FlowMadeOrder : IReadOnlyCollection<FlowInstance>
{
    /// <summary>The order: by where the run made each, which no instance it holds ever changes.</summary>
    private static readonly Comparer<FlowInstance> ByMade = Comparer<FlowInstance>.Create(static (one, other) => one.MadeAt.CompareTo(other.MadeAt));

    private readonly SortedSet<FlowInstance> _held = new(ByMade);

    /// <summary>Made by this type alone: empty for ever (<see cref="None"/>), or one its keeper stores (<see cref="Stored"/>).</summary>
    private FlowMadeOrder()
    {
    }

    /// <summary>None: what is answered where nothing is kept for what is asked - no store, so nothing can be put into it.</summary>
    public static FlowMadeOrder None { get; } = new();

    /// <inheritdoc/>
    public int Count => _held.Count;

    /// <summary>The one the run made first; null where there is none.</summary>
    public FlowInstance? Oldest
    {
        get
        {
            Work.Step();
            return _held.Min;
        }
    }

    /// <summary>Each, from the one the run made last back to the first.</summary>
    public IEnumerable<FlowInstance> Newest => Work.Each(_held.Reverse());

    /// <summary>Each the run made before <paramref name="than"/>, in the order it made them.</summary>
    /// <param name="than">An instance of the run, held here or not.</param>
    public IEnumerable<FlowInstance> MadeBefore(FlowInstance than)
    {
        ArgumentNullException.ThrowIfNull(than);

        // The order's own end is the bound: none past it is looked at.
        return Work.Each(_held.TakeWhile(held => held.MadeAt < than.MadeAt));
    }

    /// <summary>
    /// Whether <paramref name="instance"/> stands here and was made before <paramref name="than"/>: what
    /// <see cref="MadeBefore"/> holds, asked of one instance in one look, never by going over the rest.
    /// </summary>
    /// <param name="instance">An instance of the run, held here or not.</param>
    /// <param name="than">An instance of the run, held here or not.</param>
    public bool HoldsBefore(FlowInstance instance, FlowInstance than)
    {
        ArgumentNullException.ThrowIfNull(instance);
        ArgumentNullException.ThrowIfNull(than);

        Work.Step();
        return instance.MadeAt < than.MadeAt && Stands(instance);
    }

    /// <summary>Whether <paramref name="instance"/> stands here: one look, never by going over the rest.</summary>
    /// <param name="instance">An instance of the run, held here or not.</param>
    public bool Holds(FlowInstance instance)
    {
        ArgumentNullException.ThrowIfNull(instance);

        Work.Step();
        return Stands(instance);
    }

    /// <summary>The one the run made last before <paramref name="than"/>; null where none stands here: one look, never by going over the rest.</summary>
    /// <param name="than">An instance of the run, held here or not.</param>
    public FlowInstance? JustBefore(FlowInstance than)
    {
        ArgumentNullException.ThrowIfNull(than);

        Work.Step();
        return BackFrom(than).FirstOrDefault();
    }

    /// <summary>Each the run made before <paramref name="than"/>, from the one it made last back to the first: none made after it is looked at.</summary>
    /// <param name="than">An instance of the run, held here or not.</param>
    public IEnumerable<FlowInstance> NewestBefore(FlowInstance than)
    {
        ArgumentNullException.ThrowIfNull(than);
        return Work.Each(BackFrom(than));
    }

    /// <summary>Each the run made before <paramref name="than"/>, from the last back, found down the sorted tree: no step of its own.</summary>
    private IEnumerable<FlowInstance> BackFrom(FlowInstance than)
        => _held.Min is { } first && first.MadeAt < than.MadeAt
            ? _held.GetViewBetween(first, than).Reverse().Where(held => held.MadeAt < than.MadeAt)
            : [];

    /// <summary>Each the run made after <paramref name="than"/>, in the order it made them: none before it is looked at.</summary>
    /// <param name="than">An instance of the run, held here or not.</param>
    public IEnumerable<FlowInstance> MadeAfter(FlowInstance than)
    {
        ArgumentNullException.ThrowIfNull(than);

        return _held.Max is { } last && last.MadeAt > than.MadeAt
            ? Work.Each(_held.GetViewBetween(than, last).Where(held => held.MadeAt > than.MadeAt))
            : [];
    }

    /// <summary>Whether <paramref name="instance"/> itself stands here, found down the sorted tree: no step of its own.</summary>
    private bool Stands(FlowInstance instance) => _held.TryGetValue(instance, out var held) && ReferenceEquals(held, instance);

    /// <inheritdoc/>
    public IEnumerator<FlowInstance> GetEnumerator() => Work.Each(_held).GetEnumerator();

    /// <inheritdoc/>
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    /// <summary>One its keeper stores, and alone puts into and takes out of: readers are handed it as the read-only order.</summary>
    internal sealed class Stored : FlowMadeOrder
    {
        /// <summary>Puts <paramref name="instance"/> in its place, where it does not stand there.</summary>
        /// <param name="instance">An instance the run holds.</param>
        public void Put(FlowInstance instance) => _ = _held.Add(instance);

        /// <summary>Takes <paramref name="instance"/> out, where it stands there.</summary>
        /// <param name="instance">An instance the run holds.</param>
        public void TakeOut(FlowInstance instance) => _ = _held.Remove(instance);

        /// <summary>
        /// Puts <paramref name="instance"/> in its place where it is to be held, else takes it out: one look, a way down the
        /// sorted tree wherever in the order it stands, so instances held and let go out of the order the run made them cost
        /// what they are, never what stands after them. Whether that changed what stands here.
        /// </summary>
        /// <param name="instance">An instance the run holds.</param>
        /// <param name="held">Whether it is to be held.</param>
        public bool Hold(FlowInstance instance, bool held)
        {
            Work.Step();
            return held ? _held.Add(instance) : _held.Remove(instance);
        }
    }
}
