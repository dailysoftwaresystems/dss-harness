namespace DssHarness.Core.Text;

/// <summary>
/// The one search for where a run of items stands in a longer sequence (Knuth, Morris and Pratt): a table of what the run
/// repeats of its own start, made once, and a match carried along the sequence an item at a time (<see cref="Next"/>), so
/// every place the run stands at is found in one pass however its items repeat - linear in the run and the sequence, a
/// step (<see cref="Work.Step"/>) for each item looked at and each time a failed match is taken up again, nothing made.
/// What a sequence is is its caller's - a graph search's word, a line's characters passed over to where it may begin; a
/// cell's words - and its items are told alike by their own equality (<see cref="EqualityComparer{T}.Default"/>), a
/// character or a word by its every character exactly.
/// </summary>
/// <typeparam name="T">What the run and the sequence hold.</typeparam>
internal sealed class RunSearch<T>
{
    private readonly ReadOnlyMemory<T> _run;

    /// <summary>Of each length the run begins with, how long the longest of its proper prefixes is that it also ends with.</summary>
    private readonly int[] _borders;

    /// <summary>The search for <paramref name="run"/>.</summary>
    /// <param name="run">What is sought: one item at least.</param>
    public RunSearch(ReadOnlyMemory<T> run)
    {
        if (run.IsEmpty)
        {
            throw new ArgumentException("A run holds one item at least.", nameof(run));
        }

        _run = run;
        _borders = new int[run.Length];

        var items = run.Span;

        for (int at = 1, matched = 0; at < items.Length; at++)
        {
            matched = Extended(items, matched, items[at]);
            _borders[at] = matched;
        }
    }

    /// <summary>How many items the run holds: what <see cref="Next"/> answers where a whole place of it ends.</summary>
    public int Length => _run.Length;

    /// <summary>
    /// How many of the run's first items the sequence ends with once <paramref name="item"/> follows a sequence that ended
    /// with <paramref name="matched"/> of them: <see cref="Length"/> where a whole place of the run ends at it. A match
    /// carried on past a whole place is taken up at the longest start of the run that place ends with, so a place that
    /// overlaps one its caller passed over is found too.
    /// </summary>
    /// <param name="matched">What this answered for the item before; 0 at the sequence's start.</param>
    /// <param name="item">The sequence's next item.</param>
    public int Next(int matched, T item)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(matched);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(matched, _run.Length);

        if (matched == _run.Length)
        {
            Work.Step();
            matched = _borders[matched - 1];
        }

        return Extended(_run.Span, matched, item);
    }

    /// <summary>
    /// How many of the run's first items stand matched once <paramref name="item"/> follows <paramref name="matched"/> of
    /// them: a step for the item, and one each time the match falls back to a shorter start of the run.
    /// </summary>
    /// <param name="items">The run's items.</param>
    /// <param name="matched">How many stood matched before it, fewer than the run holds.</param>
    /// <param name="item">The item that follows.</param>
    private int Extended(ReadOnlySpan<T> items, int matched, T item)
    {
        Work.Step();

        while (matched > 0 && !EqualityComparer<T>.Default.Equals(item, items[matched]))
        {
            Work.Step();
            matched = _borders[matched - 1];
        }

        return EqualityComparer<T>.Default.Equals(item, items[matched]) ? matched + 1 : matched;
    }
}
