using System.Text;

namespace DssHarness.Core.Anchors;

/// <summary>
/// A cell's text that is only added to, each addition after it unless it holds that already, word for word: the one place
/// text is added to an issue's cell. A cell grown by any number of additions costs what it and they say, for the words it
/// holds are kept as they are found by (<see cref="WordRuns"/>) and its text is made once, as it is asked for. Each growth
/// is a cell of its own and the one it grew from stays as it was: the words are the newest's, and one grown a second way
/// finds its own anew.
/// </summary>
internal sealed class GrownCell
{
    private readonly GrownCell? _before;
    private readonly string _separator = string.Empty;
    private readonly string _said;
    private WordRuns? _runs;

    /// <summary>How many of the words <see cref="_runs"/> keeps are this cell's: all of them, or they are not its own any more.</summary>
    private int _words;

    /// <summary>The cell as it is before anything is added.</summary>
    /// <param name="text">Its text.</param>
    public GrownCell(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        _said = text;
    }

    private GrownCell(GrownCell before, string separator, string said, WordRuns runs)
        => (_before, _separator, _said, _runs, _words) = (before, separator, said, runs, runs.Count);

    /// <summary>Whether it says nothing.</summary>
    public bool IsBlank => _before is null && string.IsNullOrWhiteSpace(_said);

    /// <summary>The cell with <paramref name="added"/> after it, or as it is where that says nothing or it holds that already.</summary>
    /// <param name="added">What is added.</param>
    /// <param name="separator">What stands between the two.</param>
    public GrownCell Adding(string? added, string separator = " ")
    {
        ArgumentNullException.ThrowIfNull(separator);

        if (string.IsNullOrWhiteSpace(added))
        {
            return this;
        }

        var words = AnchorCells.Words(added);
        var runs = Runs();

        if (runs.Holds(words))
        {
            return this;
        }

        if (!IsBlank)
        {
            runs.Add(AnchorCells.Words(separator));
        }

        runs.Add(words);
        return new GrownCell(this, separator, added, runs);
    }

    /// <summary>The cell's text, <paramref name="first"/> in place of what it held before anything was added where it is given.</summary>
    /// <param name="first">The text it is said to begin with; null for its own.</param>
    public string Text(string? first = null)
    {
        var parts = Parts();
        first ??= parts[0]._said;

        if (parts.Count == 1)
        {
            return first;
        }

        var text = new StringBuilder(first);

        foreach (var part in parts.Skip(1))
        {
            while (text.Length > 0 && char.IsWhiteSpace(text[^1]))
            {
                text.Length--;
            }

            text.Append(text.Length == 0 ? string.Empty : part._separator).Append(part._said);
        }

        return text.ToString();
    }

    /// <summary>The words of the cell: those kept as it grew, or found anew where another cell grew from the same since.</summary>
    private WordRuns Runs()
    {
        if (_runs is { } kept && kept.Count == _words)
        {
            return kept;
        }

        var runs = new WordRuns();

        foreach (var part in Parts())
        {
            if (runs.Count > 0)
            {
                runs.Add(AnchorCells.Words(part._separator));
            }

            runs.Add(AnchorCells.Words(part._said));
        }

        (_runs, _words) = (runs, runs.Count);
        return runs;
    }

    /// <summary>What the cell was made of, the first text first.</summary>
    private List<GrownCell> Parts()
    {
        List<GrownCell> parts = [];

        for (var part = this; part is not null; part = part._before)
        {
            parts.Add(part);
        }

        parts.Reverse();
        return parts;
    }
}

/// <summary>
/// Words added one after another, and whether a run of words stands among them together and in order, told in work linear in
/// the run however many words there are: the automaton of every run of them (Blumer and others' of a text's suffixes), which
/// each word added is taken into in constant work, spread over all - it holds fewer than two states and three steps a word,
/// and none is ever taken away - counted a step for each looked at (<see cref="Work.Step"/>).
/// </summary>
internal sealed class WordRuns
{
    private readonly List<State> _states = [new State(0, -1, new(StringComparer.Ordinal))];
    private int _last;

    /// <summary>How many words were added.</summary>
    public int Count { get; private set; }

    /// <summary>Adds each of <paramref name="words"/>, in order.</summary>
    /// <param name="words">The words.</param>
    public void Add(IReadOnlyList<string> words)
    {
        ArgumentNullException.ThrowIfNull(words);

        foreach (var word in Work.Each(words))
        {
            Add(word);
        }
    }

    /// <summary>Whether <paramref name="run"/> stands among the words, together and in order.</summary>
    /// <param name="run">The run.</param>
    public bool Holds(IReadOnlyList<string> run)
    {
        ArgumentNullException.ThrowIfNull(run);

        var at = 0;

        foreach (var word in Work.Each(run))
        {
            if (!_states[at].Next.TryGetValue(word, out at))
            {
                return false;
            }
        }

        return true;
    }

    private void Add(string word)
    {
        Count++;
        var whole = New(Count, -1, new(StringComparer.Ordinal));
        var from = _last;
        _last = whole;

        for (; from >= 0 && _states[from].Next.TryAdd(word, whole); from = _states[from].Shorter)
        {
            Work.Step();
        }

        if (from < 0)
        {
            _states[whole].Shorter = 0;
            return;
        }

        var reached = _states[from].Next[word];

        if (_states[reached].Length == _states[from].Length + 1)
        {
            _states[whole].Shorter = reached;
            return;
        }

        // The runs that end here as well as there are a state of their own, which goes on as the one they were part of does.
        var apart = New(_states[from].Length + 1, _states[reached].Shorter, new(Work.Each(_states[reached].Next), StringComparer.Ordinal));

        for (; from >= 0 && _states[from].Next.TryGetValue(word, out var next) && next == reached; from = _states[from].Shorter)
        {
            Work.Step();
            _states[from].Next[word] = apart;
        }

        _states[reached].Shorter = apart;
        _states[whole].Shorter = apart;
    }

    private int New(int length, int shorter, Dictionary<string, int> next)
    {
        _states.Add(new State(length, shorter, next));
        return _states.Count - 1;
    }

    /// <summary>The runs of the words that end at the same places.</summary>
    private sealed class State(int length, int shorter, Dictionary<string, int> next)
    {
        /// <summary>How many words the longest of them holds.</summary>
        public int Length { get; } = length;

        /// <summary>The state of the longest of their ends that stands at more places; -1 for the first's.</summary>
        public int Shorter { get; set; } = shorter;

        /// <summary>The state a word more makes.</summary>
        public Dictionary<string, int> Next { get; } = next;
    }
}
