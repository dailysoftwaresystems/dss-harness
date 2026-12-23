using System.Buffers;
using System.Collections.Concurrent;
using DssHarness.Core.Text;

namespace DssHarness.Core.Codebase;

/// <summary>
/// What a run of characters is held whole among, the one statement of it: it stands where no character of
/// <paramref name="Inside"/> is beside an edge of it that is one of them, the text's start and end beside none. Where it is
/// <paramref name="Spaced"/>, it is a name a source writes with white space or none between its signs and words - an operator's,
/// an indexer's <c>this[</c>, a member's after its type - so the white space of the name and of the text is passed over, each of
/// its words whole among <paramref name="Inside"/>; and where it is an <paramref name="Operator"/>'s, it is held only where the
/// character after it carries on no sign it ends with (<see cref="CodeOperator.GoesOn"/>).
/// </summary>
/// <param name="Inside">The characters an edge of the run is held apart from: a word's, or those of a selector's name or a class list's.</param>
/// <param name="Spaced">Whether white space in the run and in the text is passed over.</param>
/// <param name="Operator">Whether the run is an operator's name.</param>
internal readonly record struct HeldAmong(Func<char, bool> Inside, bool Spaced = false, bool Operator = false)
{
    /// <summary>
    /// A whole word: a boundary beside each of its two edges that is a word character - a letter, a number or an underscore
    /// (<see cref="CodebaseGraphQueries.WordCharacter"/>).
    /// </summary>
    public static HeldAmong Word { get; } = new(CodebaseGraphQueries.WordCharacter);

    /// <summary>A name as a source writes it, with white space or none between its signs and words.</summary>
    /// <param name="operation">Whether it is an operator's, as its caller read it (<see cref="CodeOperator.In"/>) - never told by how it begins: a type may be named <c>operatorKind</c>.</param>
    public static HeldAmong Written(bool operation) => new(CodebaseGraphQueries.WordCharacter, Spaced: true, Operator: operation);
}

/// <summary>
/// The one search of a text for where any of many runs of characters is held whole (<see cref="HeldAmong"/>), all of them in one
/// pass: a text is read, and each run, with a mark where what they are held whole among begins and ends, then the character, so
/// a run held whole is a run of what the text is read as (<see cref="RunsSearch{T}"/>) - work linear in the text and the runs
/// together, however many there are, however they overlap and however often one begins and fails. No pattern is compiled of any,
/// so none is refused for its length. Made once and asked of any number of texts, of several at once too: what a text's match
/// told of is let go place by place, never by the size of the search. The whole-word rule every search of the graph reads
/// (<see cref="GraphWord"/>, <see cref="GraphSitesSearch"/>).
/// </summary>
internal sealed class EdgedRuns
{
    /// <summary>Where what the runs are held whole among begins or ends, in what a run and a text are read as: no character's.</summary>
    private const int Edge = -1;

    private readonly HeldAmong _among;

    /// <summary>The search of the runs, each as it is read (<see cref="Edged"/>).</summary>
    private readonly RunsSearch<int> _search;

    /// <summary>Of each run, how many characters a text holds of it, white space passed over left out.</summary>
    private readonly int[] _lengths;

    /// <summary>Of each operator's name, the sign it ends with, empty where it ends with none; null where the runs are no operators'.</summary>
    private readonly string[]? _signs;

    /// <summary>
    /// The characters a run may begin with, sought where no character of one is matched: a character alone, for what follows it is
    /// the one match's to compare - a run sought whole at each place would be compared again at each it repeats itself from.
    /// </summary>
    private readonly SearchValues<char> _starts;

    /// <summary>How many characters a text holds of the longest run, told once for every text asked.</summary>
    private readonly int _longest;

    /// <summary>What texts read before told the runs they hold by, let go, for the next text to be read.</summary>
    private readonly ConcurrentBag<RunsSearch<int>.Marks> _told = [];

    /// <summary>The runs <paramref name="runs"/>, held whole as <paramref name="among"/> says.</summary>
    /// <param name="among">What they are held whole among.</param>
    /// <param name="runs">The runs, one at least, each one character at least, one that is no white space where that is passed over.</param>
    public EdgedRuns(HeldAmong among, IReadOnlyList<string> runs)
    {
        ArgumentNullException.ThrowIfNull(runs);

        _among = among;
        var edged = runs.Select(Edged).ToList();
        _search = new RunsSearch<int>([.. edged.Select(run => (ReadOnlyMemory<int>)run)]);
        _lengths = [.. edged.Select(run => run.Count(item => item != Edge))];
        _signs = among.Operator ? [.. runs.Select(CodeOperator.EndSign)] : null;
        _starts = SearchValues.Create([.. runs.Select(run => run.First(character => !among.Spaced || !char.IsWhiteSpace(character))).Distinct()]);
        _longest = Work.Each(_lengths).Max();
    }

    /// <summary>
    /// Each run <paramref name="text"/> holds whole, once, where it first stands, by its place among the runs: where it begins and
    /// ends, as the text writes it - white space, and each place a fold leaves out, within it among it. Read a place the text
    /// holds a character at after the next (<see cref="ISearchedText.KeptFrom"/>), so a place a fold leaves out stands within a run,
    /// before it or after it as the fold passes over it; and, where no character of any run is matched, on to where one may begin
    /// next - until every run is found or the text ends.
    /// </summary>
    /// <typeparam name="T">How the text is read.</typeparam>
    /// <param name="text">The text.</param>
    public IReadOnlyList<(int Run, long Begins, long End)> In<T>(T text)
        where T : ISearchedText, allows ref struct
    {
        // A text that holds no character a run begins with makes nothing.
        var at = text.KeptFrom(0);

        if (at == text.Length || text.FindAny(_starts, at) is not (>= 0 and var first))
        {
            return [];
        }

        // Made where a run is first found to end: most lines that hold a character one begins with hold none.
        RunsSearch<int>.Marks? told = null;
        List<(int Run, long Begins, long End)> found = [];
        var matched = 0;
        var before = first > at && _among.Inside(text[text.KeptBefore(first)]);
        long last = -1;
        var stepped = SteppedPlaces.Of(text, _longest, passed: _among.Spaced);

        for (at = first; found.Count < _lengths.Length; at = text.KeptFrom(at + 1))
        {
            if (matched == 0 && at < text.Length)
            {
                var next = text.FindAny(_starts, at);

                if (next < 0)
                {
                    break;
                }

                if (next > at)
                {
                    at = next;
                    before = _among.Inside(text[text.KeptBefore(at)]);
                }
            }

            var character = at < text.Length ? text[at] : default(char?);
            var inside = character is { } one && _among.Inside(one);

            if (inside != before)
            {
                matched = _search.Next(matched, Edge);
                Met(text, matched, last, stepped, ref told, found);
            }

            if (character is not { } read)
            {
                break;
            }

            before = inside;

            if (_among.Spaced && char.IsWhiteSpace(read))
            {
                Work.Step();
                continue;
            }

            matched = _search.Next(matched, read);
            stepped.Step(at);
            last = at;
            Met(text, matched, last, stepped, ref told, found);
        }

        if (told is not null)
        {
            told.Reset();
            _told.Add(told);
        }

        return found;
    }

    /// <summary>
    /// Adds to <paramref name="found"/> each run that first ends at <paramref name="last"/>, the last place read, where the match
    /// there is <paramref name="matched"/>. Of operators' names, those that end at one place end with one sign - each holds the word
    /// <c>operator</c> before its own - so a character after it that carries that sign on parts it from them all, and none is told
    /// of there.
    /// </summary>
    private void Met<T>(T text, int matched, long last, in SteppedPlaces stepped, ref RunsSearch<int>.Marks? told, List<(int Run, long Begins, long End)> found)
        where T : ISearchedText, allows ref struct
    {
        var longest = _search.Longest(matched);

        if (longest < 0)
        {
            return;
        }

        if (_signs?[longest] is { Length: > 0 } sign && text.KeptFrom(last + 1) is var past && past < text.Length && CodeOperator.GoesOn(sign, text[past]))
        {
            return;
        }

        told ??= _told.TryTake(out var kept) ? kept : _search.NewMarks();
        var ended = new List<int>();
        _search.Ended(matched, told, ended);

        foreach (var run in ended)
        {
            found.Add((run, stepped.Begins(last, _lengths[run]), last + 1));
        }
    }

    /// <summary>
    /// <paramref name="run"/> as a text is read for it: its characters, <see cref="Edge"/> before each that is inside what it is held
    /// whole among where the one before it is not - the first among them - and after each where the one after it is not - the last
    /// among them - its white space no character of it where that is passed over.
    /// </summary>
    private int[] Edged(string run)
    {
        var edged = new List<int>(run.Length + 2);
        var before = false;

        foreach (var character in run)
        {
            var inside = _among.Inside(character);

            if (inside != before)
            {
                edged.Add(Edge);
            }

            before = inside;

            if (!_among.Spaced || !char.IsWhiteSpace(character))
            {
                edged.Add(character);
            }
        }

        if (before)
        {
            edged.Add(Edge);
        }

        return [.. edged];
    }
}
