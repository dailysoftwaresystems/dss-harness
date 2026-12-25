namespace DssHarness.Core.Walks;

/// <summary>
/// How keys that all ask for one another are answered (<see cref="AskedOnce{TKey, TAnswer}"/>): each begins as what the readings
/// of the others are given for it, each is read once so, and all are then closed at once, from all that was read.
/// </summary>
/// <typeparam name="TAnswer">The answer.</typeparam>
public interface IAskedRing<TAnswer>
{
    /// <summary>What the next key is answered while the keys are read.</summary>
    TAnswer Begin();

    /// <summary>The answer of each key, in the order they began.</summary>
    /// <param name="read">What each key's reading answered, in that order, every key of the ring it asked for answered as it began.</param>
    IReadOnlyList<TAnswer> Close(IReadOnlyList<TAnswer> read);
}

/// <summary>
/// A ring of keys each of which holds where any it asks for does: as each reaches every other, all hold where any reading found
/// something of its own or from outside the ring, and none does otherwise.
/// </summary>
internal sealed class AnyHolds : IAskedRing<bool>
{
    /// <inheritdoc/>
    public bool Begin() => false;

    /// <inheritdoc/>
    public IReadOnlyList<bool> Close(IReadOnlyList<bool> read)
    {
        var holds = Work.Each(read).Contains(true);

        return [.. read.Select(_ => holds)];
    }
}
