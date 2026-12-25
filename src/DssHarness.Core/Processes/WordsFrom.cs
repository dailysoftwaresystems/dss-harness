namespace DssHarness.Core.Processes;

/// <summary>
/// The words of a command from one of them on, the first read as it is given where it is - the long name of a program
/// named by a short one: a view of them, nothing copied, so reading past each wrapper a command's words hold costs nothing
/// of the rest. The one view a reading of a command's words through its wrappers walks them by - a
/// set-up's confinement's, an action file's of a line whose program a choice names, and Python's start past the version
/// its launcher takes first - but the heavy check's, which hands words on from one command to the next and so holds them
/// in lists those commands share (<see cref="SharedWords"/>).
/// </summary>
/// <param name="all">The command's words.</param>
/// <param name="from">The first word of the view.</param>
/// <param name="first">The first word, as it is read; the word itself where null.</param>
internal sealed class WordsFrom(IReadOnlyList<string> all, int from, string? first = null) : IReadOnlyList<string>
{
    /// <inheritdoc/>
    public int Count => Math.Max(all.Count - from, 0);

    /// <inheritdoc/>
    public string this[int index]
        => index < 0 || index >= Count ? throw new ArgumentOutOfRangeException(nameof(index)) : index == 0 && first is not null ? first : all[from + index];

    /// <inheritdoc/>
    public IEnumerator<string> GetEnumerator()
    {
        for (var index = 0; index < Count; index++)
        {
            yield return this[index];
        }
    }

    /// <inheritdoc/>
    System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
}
