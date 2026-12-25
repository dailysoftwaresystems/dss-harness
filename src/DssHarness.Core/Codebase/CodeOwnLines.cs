using DssHarness.Core.Walks;

namespace DssHarness.Core.Codebase;

/// <summary>
/// A declaration's own lines: its span less the spans of what is declared inside it - what a change of it and a step's
/// touch of it are told by, so a line of a member is the member's and never also its type's. The spans inside are put in
/// order once, so a run of lines costs those it meets, however many there are.
/// </summary>
public sealed class CodeOwnLines
{
    /// <summary>The spans inside, in order, those that meet or follow one another one span.</summary>
    private readonly List<(int Start, int End)> _inside = [];

    /// <summary>The own lines of what <paramref name="inside"/> is declared in.</summary>
    /// <param name="inside">The spans of what is declared inside, each inclusive, in any order.</param>
    public CodeOwnLines(IEnumerable<(int Start, int End)> inside)
    {
        ArgumentNullException.ThrowIfNull(inside);

        foreach (var span in inside.Order())
        {
            if (_inside.Count > 0 && span.Start <= _inside[^1].End + 1)
            {
                _inside[^1] = (_inside[^1].Start, Math.Max(_inside[^1].End, span.End));
            }
            else
            {
                _inside.Add(span);
            }
        }
    }

    /// <summary>The runs of own lines from <paramref name="start"/> to <paramref name="end"/>, in order.</summary>
    /// <param name="start">The first line, from 1.</param>
    /// <param name="end">The last line, inclusive; none where it is before <paramref name="start"/>.</param>
    public IReadOnlyList<(int Start, int End)> Runs(int start, int end)
    {
        var runs = new List<(int Start, int End)>();
        var line = start;

        for (var at = Bisect.First(_inside.Count, place => _inside[place].End >= start); at < _inside.Count && _inside[at].Start <= end; at++)
        {
            if (line < _inside[at].Start)
            {
                runs.Add((line, _inside[at].Start - 1));
            }

            line = _inside[at].End + 1;
        }

        if (line <= end)
        {
            runs.Add((line, end));
        }

        return runs;
    }

    /// <summary>Whether the lines <paramref name="first"/> to <paramref name="last"/> meet the own lines of a declaration spanning <paramref name="start"/> to <paramref name="end"/>.</summary>
    /// <param name="first">The first line touched, from 1.</param>
    /// <param name="last">The last line touched, inclusive.</param>
    /// <param name="start">The declaration's first line.</param>
    /// <param name="end">Its last line, inclusive.</param>
    public bool Meet(int first, int last, int start, int end) => Runs(Math.Max(first, start), Math.Min(last, end)).Count > 0;
}
