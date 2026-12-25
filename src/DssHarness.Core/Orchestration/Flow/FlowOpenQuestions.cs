using System.Collections;
using System.Collections.Immutable;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// The questions a run holds open, each by its id, in the order they were raised: held by value, so a change of the run says
/// them by handing these over, at no cost of how many stand open, and one opened or closed after leaves what was said as it
/// was. One opened or closed is a way down a sorted tree; each one gone over is a step (<see cref="Work.Step"/>).
/// </summary>
internal sealed class FlowOpenQuestions : IReadOnlyList<string>
{
    private readonly ImmutableSortedSet<Raised> _open;

    private FlowOpenQuestions(ImmutableSortedSet<Raised> open) => _open = open;

    /// <summary>None open.</summary>
    public static FlowOpenQuestions None { get; } = new(ImmutableSortedSet.Create<Raised>(Comparer<Raised>.Create(static (one, other) => one.At.CompareTo(other.At))));

    /// <inheritdoc/>
    public int Count => _open.Count;

    /// <inheritdoc/>
    public string this[int index] => _open[index].Asked.Id;

    /// <summary>The questions themselves, in the order they were raised.</summary>
    public IEnumerable<FlowQuestion> Questions => Work.Each(_open).Select(static raised => raised.Asked);

    /// <summary>These with <paramref name="asked"/>, the question raised <paramref name="at"/>, open.</summary>
    /// <param name="at">Its place among all the run raised.</param>
    /// <param name="asked">The question.</param>
    public FlowOpenQuestions With(int at, FlowQuestion asked) => Of(_open.Add(new(at, asked)));

    /// <summary>These with <paramref name="asked"/>, the question raised <paramref name="at"/>, closed.</summary>
    /// <param name="at">Its place among all the run raised.</param>
    /// <param name="asked">The question.</param>
    public FlowOpenQuestions Without(int at, FlowQuestion asked) => Of(_open.Remove(new(at, asked)));

    /// <inheritdoc/>
    public IEnumerator<string> GetEnumerator() => Questions.Select(static asked => asked.Id).GetEnumerator();

    /// <inheritdoc/>
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    private FlowOpenQuestions Of(ImmutableSortedSet<Raised> open) => ReferenceEquals(open, _open) ? this : new(open);

    private readonly record struct Raised(int At, FlowQuestion Asked);
}
