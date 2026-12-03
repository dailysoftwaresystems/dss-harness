using System.Collections;

namespace DssHarness.Core.Agents.Policy;

/// <summary>
/// A command's words from one of them on - after the first few of them kept, where a command's environment is kept before
/// the words of a program further on: a view over the command's own, nothing copied, each word looked at a step of the
/// reading (<see cref="Work.Step"/>). The one type of such a view: what strips a command's wrappers
/// (<see cref="CommandAnalysis.Commands(IReadOnlyList{string}, bool, bool)"/>), what walks its programs - each wrapper's
/// and runner's own words where it stands (<see cref="CommandAnalysis.ProgramsAt"/>) - what reads the masks and the rules of
/// a program further on, and what each program a command runs in the end is given (<see cref="Execution.HeavyCommands"/>)
/// all read through it, so a reading is one pass over the words, linear in them, as the steps it takes say. A view may be
/// watched (<see cref="Watched"/>): how far into the words anything looked at them is then known, so a reading tells the
/// words it decided by from those it never looked at.
/// </summary>
internal sealed class CommandWords : IReadOnlyList<string>
{
    private readonly IReadOnlyList<string> _words;
    private readonly int _kept;
    private readonly int _start;
    private readonly Reach? _reach;
    private readonly int _origin;

    private CommandWords(IReadOnlyList<string> words, int kept, int start, Reach? reach, int origin)
    {
        _words = words;
        _kept = kept;
        _start = start;
        _reach = reach;
        _origin = origin;
    }

    /// <summary>
    /// <paramref name="words"/> from <paramref name="start"/> on - none where it is past them - over the words themselves where
    /// they are a view that keeps none before them - so a view of a view looks at each word once - and watched as that view is.
    /// </summary>
    /// <param name="words">The words.</param>
    /// <param name="start">The first of them the view holds.</param>
    public static CommandWords From(IReadOnlyList<string> words, int start)
    {
        ArgumentNullException.ThrowIfNull(words);
        ArgumentOutOfRangeException.ThrowIfNegative(start);

        start = Math.Min(start, words.Count);

        return words is CommandWords { _kept: 0 } view ? new(view._words, 0, view._start + start, view._reach, view._origin) : new(words, 0, start, null, 0);
    }

    /// <summary>
    /// The first <paramref name="kept"/> of <paramref name="words"/>, then those from <paramref name="start"/> on: a command's
    /// environment before the words of a program further on in it, as one list.
    /// </summary>
    /// <param name="words">The words.</param>
    /// <param name="kept">How many of the first are kept: at most their count.</param>
    /// <param name="start">The first of the rest the view holds; none of them where it is past them.</param>
    public static CommandWords Joined(IReadOnlyList<string> words, int kept, int start)
    {
        ArgumentNullException.ThrowIfNull(words);
        ArgumentOutOfRangeException.ThrowIfNegative(kept);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(kept, words.Count);
        ArgumentOutOfRangeException.ThrowIfNegative(start);

        return kept == 0 ? From(words, start) : new(words, kept, Math.Min(start, words.Count), null, 0);
    }

    /// <summary>
    /// <paramref name="words"/> from <paramref name="start"/> on, watched by <paramref name="reach"/>: every look at a word
    /// through it, or through a view of it, tells the reach how far it went.
    /// </summary>
    /// <param name="words">The words.</param>
    /// <param name="start">The first of them the view holds: at most their count.</param>
    /// <param name="reach">What is told how far a look went.</param>
    public static CommandWords Watched(IReadOnlyList<string> words, int start, Reach reach)
    {
        ArgumentNullException.ThrowIfNull(reach);

        var view = From(words, start);

        return new(view._words, 0, view._start, reach, view._start);
    }

    /// <inheritdoc/>
    public int Count => _kept + _words.Count - _start;

    /// <inheritdoc/>
    public string this[int index]
    {
        get
        {
            Work.Step();
            return index >= 0 && index < Count ? Look(index) : throw new ArgumentOutOfRangeException(nameof(index));
        }
    }

    /// <inheritdoc/>
    public IEnumerator<string> GetEnumerator()
    {
        for (var index = 0; index < Count; index++)
        {
            Work.Step();
            yield return Look(index);
        }
    }

    /// <inheritdoc/>
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    /// <summary>The word at <paramref name="index"/> of the view, told to its reach as a word of the view it watches.</summary>
    private string Look(int index)
    {
        _reach?.Saw(_start + index - _origin);
        return index < _kept ? _words[index] : _words[_start + index - _kept];
    }

    /// <summary>
    /// How far into a watched view (<see cref="Watched"/>) anything looked: the count of its words up to the furthest looked at.
    /// </summary>
    internal sealed class Reach
    {
        /// <summary>How many of the view's words, from its first, reach the furthest looked at; none where nothing looked.</summary>
        public int Words { get; private set; }

        /// <summary>Tells the reach that the word at <paramref name="index"/> of the watched view was looked at.</summary>
        /// <param name="index">Which word, of the watched view.</param>
        public void Saw(int index) => Words = Math.Max(Words, index + 1);
    }
}
