namespace DssHarness.Core.Processes;

/// <summary>
/// The words of a command as a reading that hands them from one command to the next holds them
/// (<see cref="Execution.HeavyCommands.Read"/>): its first word and the words after it, a list of their own that every
/// command ending in them shares. So a project's script handed what the command that runs it holds after its name is handed
/// those words themselves, nothing copied, and its own stand before them for what they alone cost: a line of scripts that
/// each hand on what they were handed, and a word more, is read in work linear in what the scripts say. What a reader seeks
/// among all of a command's words - the next that begins with a dash, the next <c>--</c>, one that is not plain - is told as a word is put
/// before the others, each looked at once however many commands end in it (<see cref="WordsAfter"/>).
/// </summary>
/// <remarks>
/// Made by one <see cref="Store"/>, which makes each list once: two lists of it that hold the same words are the same one, so
/// a script handed the same words by two commands is known by the list itself, compared by reference.
/// </remarks>
internal sealed class SharedWords : IReadOnlyList<string>
{
    private readonly Store _store;
    private readonly string _word;
    private readonly SharedWords? _rest;

    /// <summary>The nearest list at or after this one whose first word begins with a dash; none where none does.</summary>
    private readonly SharedWords? _dashed;

    /// <summary>The nearest list at or after this one whose first word begins with a dash or a slash; none where none does.</summary>
    private readonly SharedWords? _marked;

    /// <summary>The nearest list at or after this one whose first word is <c>--</c>, which ends a program's options; none where none is.</summary>
    private readonly SharedWords? _ended;

    /// <summary>This list and those after it in turn, as far as a reader has asked for one of their words by its index.</summary>
    private List<SharedWords>? _laid;

    /// <summary>The list of no word.</summary>
    /// <param name="store">What makes it.</param>
    private SharedWords(Store store) => (_store, _word, Plain) = (store, string.Empty, true);

    /// <summary>The list of <paramref name="word"/> and the words of <paramref name="rest"/> after it.</summary>
    /// <param name="store">What makes it.</param>
    /// <param name="word">Its first word.</param>
    /// <param name="rest">The words after it.</param>
    private SharedWords(Store store, string word, SharedWords rest)
    {
        _store = store;
        _word = word;
        _rest = rest;
        Count = rest.Count + 1;
        Plain = rest.Plain && PlainWords.Is(word);
        _dashed = word.StartsWith('-') ? this : rest._dashed;
        _marked = word.StartsWith('-') || word.StartsWith('/') ? this : rest._marked;
        _ended = word == "--" ? this : rest._ended;
    }

    /// <inheritdoc/>
    public int Count { get; }

    /// <summary>Whether every word of it is one every shell reads as it is written (<see cref="PlainWords.Is"/>).</summary>
    public bool Plain { get; }

    /// <inheritdoc/>
    public string this[int index]
        => index < 0 || index >= Count ? throw new ArgumentOutOfRangeException(nameof(index)) : From(index)._word;

    /// <summary>The words from the one at <paramref name="index"/> on, themselves; none past the last.</summary>
    /// <param name="index">The index of the first.</param>
    public SharedWords From(int index)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);

        if (index >= Count)
        {
            return _store.None;
        }

        _laid ??= [this];

        while (_laid.Count <= index)
        {
            Work.Step();
            _laid.Add(_laid[^1]._rest!);
        }

        return _laid[index];
    }

    /// <summary>The words from the one at <paramref name="index"/> on, the first read as <paramref name="first"/>: the long name of a program named by a short one.</summary>
    /// <param name="index">The index of the first, one it holds.</param>
    /// <param name="first">The first word, as it is read.</param>
    public SharedWords From(int index, string first)
    {
        var from = From(index);

        return from._rest is not { } rest || string.Equals(from._word, first, StringComparison.Ordinal) ? from : _store.Of(first, rest);
    }

    /// <summary>The words of it, <paramref name="first"/> put before them.</summary>
    /// <param name="first">The word put before them.</param>
    public SharedWords Led(string first) => _store.Of(first, this);

    /// <summary>The words of it but those at <paramref name="indexes"/>: those after the last of them themselves, the others put before them again.</summary>
    /// <param name="indexes">The indexes of the words left out.</param>
    public SharedWords Without(IReadOnlyCollection<int> indexes)
    {
        ArgumentNullException.ThrowIfNull(indexes);

        if (indexes.Count == 0)
        {
            return this;
        }

        var left = indexes.ToHashSet();
        var last = Math.Min(left.Max(), Count - 1);
        var kept = From(last + 1);

        for (var at = last; at >= 0; at--)
        {
            kept = left.Contains(at) ? kept : _store.Of(this[at], kept);
        }

        return kept;
    }

    /// <summary>The index of the first word from <paramref name="index"/> on that begins with a dash - or a slash, where <paramref name="slash"/> asks for it too; the count of the words where none does.</summary>
    /// <param name="index">The index of the first word asked of.</param>
    /// <param name="slash">Whether a word that begins with a slash is one too.</param>
    public int Marked(int index, bool slash)
    {
        var from = From(index);

        return Count - ((slash ? from._marked : from._dashed)?.Count ?? 0);
    }

    /// <summary>The index of the first word from <paramref name="index"/> on that is <c>--</c>; the count of the words where none is.</summary>
    /// <param name="index">The index of the first word asked of.</param>
    public int Ended(int index) => Count - (From(index)._ended?.Count ?? 0);

    /// <inheritdoc/>
    public IEnumerator<string> GetEnumerator()
    {
        for (var at = this; at._rest is { } rest; at = rest)
        {
            Work.Step();
            yield return at._word;
        }
    }

    /// <inheritdoc/>
    System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();

    /// <summary>What makes the lists of one reading, each once: the same words, the same list.</summary>
    internal sealed class Store
    {
        private readonly Dictionary<(string Word, SharedWords After), SharedWords> _made = [];

        /// <summary>A store that has made no list but that of no word.</summary>
        public Store() => None = new SharedWords(this);

        /// <summary>The list of no word.</summary>
        public SharedWords None { get; }

        /// <summary>The list of <paramref name="word"/> and the words of <paramref name="rest"/> after it.</summary>
        /// <param name="word">Its first word.</param>
        /// <param name="rest">The words after it, a list of this store.</param>
        public SharedWords Of(string word, SharedWords rest)
        {
            Work.Step();

            if (!_made.TryGetValue((word, rest), out var made))
            {
                _made[(word, rest)] = made = new SharedWords(this, word, rest);
            }

            return made;
        }

        /// <summary>The list of <paramref name="words"/>, then the words of <paramref name="rest"/>: themselves where they are a list of this store with none after them.</summary>
        /// <param name="words">The words.</param>
        /// <param name="rest">The words after them, a list of this store; none where null.</param>
        public SharedWords Of(IReadOnlyList<string> words, SharedWords? rest = null)
        {
            if (words is SharedWords shared && ReferenceEquals(shared._store, this) && rest is not { Count: > 0 })
            {
                return shared;
            }

            var list = rest ?? None;

            for (var at = words.Count - 1; at >= 0; at--)
            {
                list = Of(words[at], list);
            }

            return list;
        }
    }
}

/// <summary>
/// What a reader asks of the words of a command from one of them on, whatever list holds them: told by a list whose words
/// are shared (<see cref="SharedWords"/>), so asking it costs nothing of the words after, and looked for in any other.
/// </summary>
internal static class WordsAfter
{
    /// <summary>The words from the one at <paramref name="index"/> on, nothing copied (<see cref="SharedWords.From(int)"/>, <see cref="WordsFrom"/>); none past the last.</summary>
    /// <param name="words">The words.</param>
    /// <param name="index">The index of the first.</param>
    internal static IReadOnlyList<string> After(this IReadOnlyList<string> words, int index)
        => words is SharedWords shared ? shared.From(index) : new WordsFrom(words, index);

    /// <summary>The words, <paramref name="first"/> before them (<see cref="SharedWords.Led"/>).</summary>
    /// <param name="words">The words.</param>
    /// <param name="first">The word put before them.</param>
    internal static IReadOnlyList<string> Led(this IReadOnlyList<string> words, string first)
        => words is SharedWords shared ? shared.Led(first) : [first, .. words];

    /// <summary>The words but those at <paramref name="indexes"/> (<see cref="SharedWords.Without"/>).</summary>
    /// <param name="words">The words.</param>
    /// <param name="indexes">The indexes of the words left out.</param>
    internal static IReadOnlyList<string> Without(this IReadOnlyList<string> words, IReadOnlyCollection<int> indexes)
    {
        ArgumentNullException.ThrowIfNull(indexes);

        if (words is SharedWords shared)
        {
            return shared.Without(indexes);
        }

        var left = indexes.ToHashSet();

        return [.. words.Where((_, at) => !left.Contains(at))];
    }

    /// <summary>The index of the first word from <paramref name="index"/> on that begins with a dash, as a program's options do; the count of the words where none does.</summary>
    /// <param name="words">The words.</param>
    /// <param name="index">The index of the first word asked of.</param>
    internal static int Dashed(this IReadOnlyList<string> words, int index) => words.Marked(index, slash: false);

    /// <summary>The index of the first word from <paramref name="index"/> on that begins with a dash or a slash, as a program's options and its questions do; the count of the words where none does.</summary>
    /// <param name="words">The words.</param>
    /// <param name="index">The index of the first word asked of.</param>
    internal static int Marked(this IReadOnlyList<string> words, int index) => words.Marked(index, slash: true);

    /// <summary>The index of the first word from <paramref name="index"/> on that is <c>--</c>, which ends a program's options; the count of the words where none is.</summary>
    /// <param name="words">The words.</param>
    /// <param name="index">The index of the first word asked of.</param>
    internal static int Ended(this IReadOnlyList<string> words, int index)
    {
        ArgumentNullException.ThrowIfNull(words);

        if (words is SharedWords shared)
        {
            return shared.Ended(index);
        }

        for (; index < words.Count && words[index] != "--"; index++)
        {
            Work.Step();
        }

        return Math.Min(index, words.Count);
    }

    /// <summary>Whether every word is one every shell reads as it is written (<see cref="PlainWords.Is"/>).</summary>
    /// <param name="words">The words.</param>
    internal static bool Plain(this IReadOnlyList<string> words) => words is SharedWords shared ? shared.Plain : words.All(PlainWords.Is);

    private static int Marked(this IReadOnlyList<string> words, int index, bool slash)
    {
        ArgumentNullException.ThrowIfNull(words);

        if (words is SharedWords shared)
        {
            return shared.Marked(index, slash);
        }

        for (; index < words.Count && !words[index].StartsWith('-') && !(slash && words[index].StartsWith('/')); index++)
        {
            Work.Step();
        }

        return Math.Min(index, words.Count);
    }
}
