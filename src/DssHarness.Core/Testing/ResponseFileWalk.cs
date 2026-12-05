namespace DssHarness.Core.Testing;

/// <summary>
/// What response files give, read as a tool reads one that names another in turn, but each file once: what a file gives -
/// its own items, and each file it names where it names it - is made once, by its key (<see cref="Read"/>), however many
/// name it; one named while it is being read is a cycle, which every such tool refuses. In order, what a file gives stands
/// where it is named last (<see cref="Ordered"/>): every place a file is named gives what the last gives, so the last of
/// each value given there, as every reader of an option given twice keeps it, stands where the tool reads it, and nothing a
/// tool reads is missing but a repeat of what stands after it. So an argument whose files reach one named again later holds
/// less than it gives as it is named, which <see cref="Ordered"/> says of each. The one owner of that walk - for what
/// <c>dotnet test</c> and its test applications read of the files their arguments name (<see cref="DotnetTest"/>), and of
/// those MSBuild hashed (<see cref="Build.MSBuildWitness"/>) - so its work is linear in the files and the names of them,
/// where reading a file again for each name that reaches it is exponential in the depth of files that each name two that
/// name the same.
/// </summary>
/// <remarks>
/// The tools read each name again: Microsoft.Testing.Platform 2.5.1's <c>ResponseFileHelper</c> keeps only the files it is
/// reading, to refuse a cycle (read), so such files are what they read twice; a value option given in each is refused by
/// the platform, which counts an option's values over every place it is given, as it would be given twice anyway.
/// </remarks>
/// <typeparam name="TKey">What tells a file apart: its path, whole, as the reader compares paths.</typeparam>
/// <typeparam name="T">What a file gives of its own.</typeparam>
/// <param name="keys">How keys compare.</param>
internal sealed class ResponseFileWalk<TKey, T>(IEqualityComparer<TKey> keys)
    where TKey : notnull
{
    /// <summary>What each file read gives; <see langword="null"/> for one that could not be read.</summary>
    private readonly Dictionary<TKey, IReadOnlyList<Item>?> _read = new(keys);

    /// <summary>The files being read, each in the place of a name in the one before it.</summary>
    private readonly HashSet<TKey> _reading = new(keys);

    /// <summary>What a name of a file comes to (<see cref="Read"/>).</summary>
    public enum Outcome
    {
        /// <summary>The file was read, now or before: it stands where it is named (<see cref="Item.Named"/>).</summary>
        Read,

        /// <summary>The file could not be read, now or before.</summary>
        Unreadable,

        /// <summary>The file is being read: it names itself, or one that names it does.</summary>
        Cycle,
    }

    /// <summary>
    /// Reads the file <paramref name="key"/> once: <paramref name="items"/> makes what it gives, in order - its own items and
    /// each file it names in turn, read by this in turn - or <see langword="null"/> where it cannot be read. Asked again,
    /// what it came to the first time; asked while it is being read, a cycle, and nothing is made.
    /// </summary>
    /// <param name="key">The file.</param>
    /// <param name="items">What makes what it gives.</param>
    public Outcome Read(TKey key, Func<IReadOnlyList<Item>?> items)
    {
        ArgumentNullException.ThrowIfNull(items);

        if (_reading.Contains(key))
        {
            return Outcome.Cycle;
        }

        if (_read.TryGetValue(key, out var known))
        {
            return known is null ? Outcome.Unreadable : Outcome.Read;
        }

        IReadOnlyList<Item>? made;
        _reading.Add(key);

        try
        {
            made = items();
        }
        finally
        {
            _reading.Remove(key);
        }

        _read[key] = made;

        return made is null ? Outcome.Unreadable : Outcome.Read;
    }

    /// <summary>
    /// Each item <paramref name="top"/> gives, in order, a file read (<see cref="Read"/>) by what it gives where it is named
    /// last: each with the name of the file it is in as the one naming it spells it - none for one of <paramref name="top"/>
    /// - and the index of the item of <paramref name="top"/> it stands under. And of each item of <paramref name="top"/>,
    /// whether it stands whole: whether all it gives as it is named - each file it names, and each they name in turn - stands
    /// under it. One that reaches a file named again later does not: what that file gives stands where it is named last, so
    /// the item, read as it is named, gives that again where it does not stand. Each item a step
    /// (<see cref="Work.Step"/>), so the work is linear in the files and the names of them.
    /// </summary>
    /// <param name="top">What is read first: the arguments, each an item.</param>
    public (IReadOnlyList<(T Value, string? In, int From)> Items, IReadOnlyList<bool> Whole) Ordered(IReadOnlyList<Item> top)
    {
        ArgumentNullException.ThrowIfNull(top);

        var ordered = new List<(T Value, string? In, int From)>();
        var whole = new bool[top.Count];

        Array.Fill(whole, true);

        // From the last item back, so each file is placed where it is named last; then turned round. A frame is a list, the
        // item of it next to look at, the name of its file, and the item of the top it stands under (-1: the top's own).
        var placed = new HashSet<TKey>(keys);
        var pending = new Stack<(IReadOnlyList<Item> Items, int At, string? In, int From)>();

        pending.Push((top, top.Count - 1, null, -1));

        while (pending.TryPop(out var frame))
        {
            if (frame.At < 0)
            {
                continue;
            }

            Work.Step();

            var item = frame.Items[frame.At];
            var from = frame.From < 0 ? frame.At : frame.From;

            pending.Push(frame with { At = frame.At - 1 });

            if (!item.IsFile)
            {
                ordered.Add((item.Value, frame.In, from));
            }
            else if (!placed.Add(item.File))
            {
                // Placed where it is named later: the item of the top this name of it stands under does not hold all it
                // gives as it is named.
                whole[from] = false;
            }
            else if (_read[item.File] is { } named)
            {
                pending.Push((named, named.Count - 1, item.Spelt, from));
            }
        }

        ordered.Reverse();

        return (ordered, whole);
    }

    /// <summary>One item a file or the top gives: a value of its own, or a file it names that was read (<see cref="Read"/>).</summary>
    /// <param name="IsFile">Whether it is a file.</param>
    /// <param name="Value">The value; none where it is a file.</param>
    /// <param name="File">The file; none where it is a value.</param>
    /// <param name="Spelt">The file's name as it is named; none where it is a value.</param>
    public readonly record struct Item(bool IsFile, T Value, TKey File, string? Spelt)
    {
        /// <summary>A value of its own.</summary>
        /// <param name="value">The value.</param>
        public static Item Of(T value) => new(false, value, default!, null);

        /// <summary>A file it names, read (<see cref="Outcome.Read"/>), as it is named.</summary>
        /// <param name="file">The file.</param>
        /// <param name="spelt">Its name as it is named.</param>
        public static Item Named(TKey file, string spelt) => new(true, default!, file, spelt);
    }
}
