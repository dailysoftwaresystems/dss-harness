namespace DssHarness.Core.Testing.Shards;

/// <summary>
/// How many of a leg's shards may run at once, as the machine that dispatched the leg let them until this is disposed, or
/// why it let none.
/// </summary>
public sealed class ShardGrant : IDisposable
{
    private Action? _ended;

    private ShardGrant(int count, string? refusal, Action? ended)
    {
        Count = count;
        Refusal = refusal;
        _ended = ended;
    }

    /// <summary>How many may run at once, at least one; none where they were refused.</summary>
    public int Count { get; }

    /// <summary>Why none may run; <see langword="null"/> where some may.</summary>
    public string? Refusal { get; }

    /// <summary><paramref name="count"/> of them may run at once.</summary>
    /// <param name="count">How many, at least one.</param>
    /// <param name="ended">Says that none of them runs any more.</param>
    public static ShardGrant Of(int count, Action ended)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
        ArgumentNullException.ThrowIfNull(ended);

        return new ShardGrant(count, refusal: null, ended);
    }

    /// <summary>None may run.</summary>
    /// <param name="refusal">Why.</param>
    public static ShardGrant Refused(string refusal)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(refusal);

        return new ShardGrant(0, refusal, ended: null);
    }

    /// <summary>
    /// Says that none of them runs any more, once every process of theirs has ended. Calling it twice is not an error; the
    /// second call does nothing.
    /// </summary>
    public void Dispose() => Interlocked.Exchange(ref _ended, null)?.Invoke();
}
