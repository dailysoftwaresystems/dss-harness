using System.Collections;

namespace DssHarness.Core.Agents.Policy;

/// <summary>
/// A command's words from one of them on - after the first few of them kept, where a command's environment is kept before
/// the words of a program further on: a view over the command's own, nothing copied, each word looked at a step of the
/// reading (<see cref="Work.Step"/>). The one type of such a view: what strips a command's wrappers
/// (<see cref="CommandAnalysis.Commands(IReadOnlyList{string}, bool, bool)"/>) - xargs' among them, the words it fills from
/// its input read as such through the view (<see cref="Filled"/>) - what walks its programs - each wrapper's and runner's
/// own words where it stands (<see cref="CommandAnalysis.ProgramsAt"/>) - what reads the masks and the rules of a program
/// further on, and what each program a command runs in the end is given (<see cref="Execution.HeavyCommands"/>) all read
/// through it, so a reading is one pass over the words, linear in them, as the steps it takes say. A view may be watched
/// (<see cref="Watched"/>): how far into the words anything looked at them is then known, so a reading tells the words it
/// decided by from those it never looked at.
/// </summary>
internal sealed class CommandWords : IReadOnlyList<string>
{
    private readonly IReadOnlyList<string> _words;
    private readonly int _kept;
    private readonly int _start;
    private readonly int _end;
    private readonly Reach? _reach;
    private readonly int _origin;
    private readonly string? _replace;
    private readonly bool _blank;

    private CommandWords(IReadOnlyList<string> words, int kept, int start, int end, Reach? reach, int origin, string? replace, bool blank)
    {
        _words = words;
        _kept = kept;
        _start = start;
        _end = end;
        _reach = reach;
        _origin = origin;
        _replace = replace;
        _blank = blank;
    }

    /// <summary>
    /// <paramref name="words"/> from <paramref name="start"/> on - none where it is past them - over the words themselves where
    /// they are a view that keeps none before them - so a view of a view looks at each word once - and watched and filled as
    /// that view is.
    /// </summary>
    /// <param name="words">The words.</param>
    /// <param name="start">The first of them the view holds.</param>
    public static CommandWords From(IReadOnlyList<string> words, int start)
    {
        ArgumentNullException.ThrowIfNull(words);
        ArgumentOutOfRangeException.ThrowIfNegative(start);

        start = Math.Min(start, words.Count);

        return words is CommandWords { _kept: 0 } view
            ? new(view._words, 0, view._start + start, view._end, view._reach, view._origin, view._replace, view._blank)
            : new(words, 0, start, words.Count, null, 0, null, false);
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

        return kept == 0 ? From(words, start) : new(words, kept, Math.Min(start, words.Count), words.Count, null, 0, null, false);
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

        return new(view._words, 0, view._start, view._end, reach, view._start, view._replace, view._blank);
    }

    /// <summary>
    /// The words xargs runs: <paramref name="words"/> from <paramref name="start"/> on, each that holds
    /// <paramref name="replace"/> read whole as what xargs fills from its input (<see cref="CommandAnalysis.InputWord"/>), or,
    /// where it names no replace string, one such word after them. A view as <see cref="From"/>'s, nothing copied: the words an
    /// xargs within xargs runs are a view over the outer one's - its words filled at the same replace string, its own input
    /// after those the outer one adds - so xargs however deep is read in one pass over the words.
    /// </summary>
    /// <param name="words">The words.</param>
    /// <param name="start">The first of them xargs runs.</param>
    /// <param name="replace">The replace string its <c>-I</c>, <c>-i</c> or <c>--replace</c> names; null or empty where none does.</param>
    /// <exception cref="NotSupportedException">
    /// The words are filled already at another replace string - an xargs within one that names a replace string of its own,
    /// which this does not read.
    /// </exception>
    public static CommandWords Filled(IReadOnlyList<string> words, int start, string? replace)
    {
        var view = From(words, start);

        if (replace is not { Length: > 0 })
        {
            return new(view._words, 0, view._start, view._end + 1, view._reach, view._origin, view._replace, view._blank);
        }

        return view._replace is { } other && other != replace
            ? throw new NotSupportedException($"xargs fills its command at '{replace}' within an xargs that fills it at '{other}', which this does not read")
            : new(view._words, 0, view._start, view._end, view._reach, view._origin, replace, view._blank);
    }

    /// <summary>
    /// A view of <paramref name="words"/>' count whose every word is empty: how the words a program makes - xargs' - stand to
    /// the shell, their spelling not kept, in step with them.
    /// </summary>
    /// <param name="words">The words.</param>
    public static CommandWords Blank(CommandWords words)
    {
        ArgumentNullException.ThrowIfNull(words);

        return new(words, 0, 0, words.Count, null, 0, null, true);
    }

    /// <inheritdoc/>
    public int Count => _kept + _end - _start;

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

    /// <summary>
    /// The word at <paramref name="index"/> of the view, told to its reach as a word of the view it watches: empty in a blank
    /// view, and what xargs fills in where it fills it.
    /// </summary>
    private string Look(int index)
    {
        _reach?.Saw(_start + index - _origin);

        if (_blank)
        {
            return string.Empty;
        }

        if (index < _kept)
        {
            return _words[index];
        }

        var at = _start + index - _kept;

        if (at >= _words.Count)
        {
            return CommandAnalysis.InputWord;
        }

        var word = _words[at];

        return _replace is not null && word.Contains(_replace, StringComparison.Ordinal) ? CommandAnalysis.InputWord : word;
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
