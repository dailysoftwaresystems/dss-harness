namespace DssHarness.Core.Codebase;

/// <summary>
/// A word a search of the graph looks for in a line or a value by its characters alone: no pattern is compiled of it, so no word
/// is refused for its length, and every place it stands at is found in one pass over the text however its characters repeat, a
/// text read in time linear in it and the word. It is held where the characters beside it are boundaries (<see cref="Whole"/>), by
/// the one search for what a text holds whole every search of the graph reads (<see cref="EdgedRuns"/>, <see cref="HeldAmong"/>):
/// the text fallback's, a <c>sites</c> answer's read of the literals and of the files' text (<see cref="GraphSitesSearch"/>), and
/// that of a closing record's claim, asked for many words at once (<see cref="HeldBy"/>).
/// </summary>
public sealed class GraphWord
{
    private readonly EdgedRuns _runs;

    private GraphWord(string word)
    {
        Word = word;
        _runs = new EdgedRuns(HeldAmong.Word, [word]);
    }

    /// <summary>The word, as it is looked for.</summary>
    public string Word { get; }

    /// <summary>
    /// <paramref name="word"/> as a whole word: a boundary beside each of its two edges that is a word character - a letter, a
    /// number or an underscore (<see cref="CodebaseGraphQueries.WordCharacter"/>) - the text's start or end, or a character
    /// that is none of them; an edge that is no word character is its own boundary, so <c>.btn-primary</c> is held by
    /// <c>button.btn-primary</c>.
    /// </summary>
    /// <param name="word">The word, as it is asked.</param>
    public static GraphWord Whole(string word)
    {
        ArgumentException.ThrowIfNullOrEmpty(word);

        return new GraphWord(word);
    }

    /// <summary>
    /// Of each of <paramref name="words"/>, whether <paramref name="text"/> holds it as a whole word (<see cref="Whole"/>), in their
    /// order: every word sought at once in one pass over the text, however many they are.
    /// </summary>
    /// <param name="words">The words, each one character at least.</param>
    /// <param name="text">A text.</param>
    internal static IReadOnlyList<bool> HeldBy(IReadOnlyList<string> words, string text)
    {
        ArgumentNullException.ThrowIfNull(words);
        ArgumentNullException.ThrowIfNull(text);

        var held = new GraphWords(words).In(text);
        return [.. words.Select(held.Contains)];
    }

    /// <summary>
    /// Whether <paramref name="text"/> holds the word at a place its boundaries hold: each place it stands at found in one pass,
    /// a run of the text that cannot begin it passed over at once, and a place whose boundaries fail never read again - the
    /// search carried on past it to the places that overlap it.
    /// </summary>
    /// <param name="text">A line, or a value.</param>
    public bool In(ReadOnlySpan<char> text) => _runs.In(new SpanText(text)).Count > 0;
}

/// <summary>Several words a search looks for at once, each held whole as <see cref="GraphWord.Whole"/> says: every one of them found in one pass over a text, however many they are, the search made once for all the texts asked.</summary>
internal sealed class GraphWords
{
    private readonly IReadOnlyList<string> _words;
    private readonly EdgedRuns? _runs;

    /// <summary>A search for <paramref name="words"/>, each one character at least; one written twice is one.</summary>
    public GraphWords(IEnumerable<string> words)
    {
        _words = [.. words.Distinct(StringComparer.Ordinal)];
        _runs = _words.Count == 0 ? null : new EdgedRuns(HeldAmong.Word, _words);
    }

    /// <summary>Those of the words <paramref name="text"/> holds.</summary>
    public IReadOnlySet<string> In(string text)
        => _runs is null ? new HashSet<string>() : _runs.In(new SpanText(text)).Select(one => _words[one.Run]).ToHashSet(StringComparer.Ordinal);
}
