using System.Collections;

namespace DssHarness.Core.Agents.Policy;

/// <summary>
/// A command's words from one of them on: a view over the command's own, nothing copied, each word looked at a step of the
/// reading (<see cref="Work.Step"/>). What walks a command's programs - each wrapper's and runner's own words where it
/// stands (<see cref="CommandAnalysis.ProgramsAt"/>), then what each program it runs in the end is given
/// (<see cref="Execution.HeavyCommands"/>) - reads through it, so the walk is one pass over the words, linear in them,
/// as the steps it takes say.
/// </summary>
internal sealed class CommandWords : IReadOnlyList<string>
{
    private readonly IReadOnlyList<string> _words;
    private readonly int _start;

    private CommandWords(IReadOnlyList<string> words, int start)
    {
        _words = words;
        _start = start;
    }

    /// <summary>
    /// <paramref name="words"/> from <paramref name="start"/> on, over the words themselves where they are a view already -
    /// so a view of a view looks at each word once.
    /// </summary>
    /// <param name="words">The words.</param>
    /// <param name="start">The first of them the view holds: at most their count.</param>
    public static CommandWords From(IReadOnlyList<string> words, int start)
    {
        ArgumentNullException.ThrowIfNull(words);
        ArgumentOutOfRangeException.ThrowIfNegative(start);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(start, words.Count);

        return words is CommandWords view ? new(view._words, view._start + start) : new(words, start);
    }

    /// <inheritdoc/>
    public int Count => _words.Count - _start;

    /// <inheritdoc/>
    public string this[int index]
    {
        get
        {
            Work.Step();
            return index >= 0 && index < Count ? _words[_start + index] : throw new ArgumentOutOfRangeException(nameof(index));
        }
    }

    /// <inheritdoc/>
    public IEnumerator<string> GetEnumerator()
    {
        for (var at = _start; at < _words.Count; at++)
        {
            Work.Step();
            yield return _words[at];
        }
    }

    /// <inheritdoc/>
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
