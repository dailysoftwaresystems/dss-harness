using System.Buffers;

namespace DssHarness.Core.Codebase;

/// <summary>
/// The characters a search of the graph reads by position (<see cref="EdgedRuns"/>) - a word's (<see cref="GraphWord"/>), a
/// <c>sites</c> answer's and a deletion's (<see cref="GraphSitesSearch"/>): a line's
/// or a value's, held as a span (<see cref="SpanText"/>), or a file's whole text read by position from its file
/// (<see cref="FileText"/>, over <see cref="CodeText"/>), never made one string. Each search's rule is written once, over
/// this, so a line and a file of any length are searched alike, a name that runs across a line's end or a block's among them;
/// and over either seen by a language's fold (<see cref="FoldedText{T}"/>), as a language that compares its names so reads them.
/// Its places are those of the text as it is written, of a text seen by a fold too; a fold that leaves characters out
/// (<see cref="LeavesOut"/>, Nim's underscore within a name) holds none at their places, and every reader that reads it by place
/// steps from one place it holds a character at to the next through its one step (<see cref="KeptFrom"/>, and
/// <see cref="KeptBefore"/> back), so a place left out is passed over as the fold passes over it, whoever reads.
/// </summary>
internal interface ISearchedText
{
    /// <summary>How many places it has: the length of the text as it is written.</summary>
    long Length { get; }

    /// <summary>
    /// Whether a place it holds no character at may stand among those it does - one a fold leaves out
    /// (<see cref="NameCase.LeavesOut"/>): where none may, a run of the characters it holds that ends at a place begins that place
    /// less its length (<see cref="SteppedPlaces"/>).
    /// </summary>
    bool LeavesOut { get; }

    /// <summary>The character at <paramref name="at"/>, a place it holds one at.</summary>
    /// <param name="at">A position in it, from 0.</param>
    char this[long at] { get; }

    /// <summary>Where the first of <paramref name="values"/> it holds from <paramref name="start"/> on stands, each character looked at a step (<see cref="Work.Steps"/>); -1 where it holds none.</summary>
    /// <param name="values">The characters sought.</param>
    /// <param name="start">Where the search begins.</param>
    long FindAny(SearchValues<char> values, long start);

    /// <summary>The text from <paramref name="start"/> to the place before <paramref name="end"/>, as it is written, as a string.</summary>
    /// <param name="start">Where they begin.</param>
    /// <param name="end">Where they end: past the last.</param>
    string Slice(long start, long end);

    /// <summary>
    /// The one step of every reader that reads it by place: the place of the first character it holds from
    /// <paramref name="at"/> on - <paramref name="at"/> itself, but past each place a fold leaves out - or <see cref="Length"/>
    /// where it holds none from there.
    /// </summary>
    /// <param name="at">A place of it, or its length.</param>
    long KeptFrom(long at);

    /// <summary>The place of the last character it holds before <paramref name="at"/>, past each place a fold leaves out (<see cref="KeptFrom"/>); -1 where it holds none before it.</summary>
    /// <param name="at">A place of it, or its length.</param>
    long KeptBefore(long at);
}

/// <summary>
/// A text searched as it is written - a line's or a value's (<see cref="SpanText"/>), a file's (<see cref="FileText"/>) - which
/// holds a character at every place it has: the characters a window copies of it (<see cref="TextWindow"/>), and the text a fold
/// sees (<see cref="FoldedText{T}"/>) reads.
/// </summary>
internal interface IWrittenText : ISearchedText
{
    /// <summary>Copies the characters from <paramref name="start"/> on into <paramref name="into"/>, as many as it holds; the text holds them.</summary>
    /// <param name="start">Where they begin.</param>
    /// <param name="into">Where they are copied to.</param>
    void CopyTo(long start, Span<char> into);
}

/// <summary>
/// The one search of a text a window at a time (<see cref="Find{T}"/>), over the window its searcher holds across its calls
/// (<see cref="TextWindow"/>): what a call seeks is sought first in the characters held from where it begins, and only what it
/// reads past them is copied, a block's worth - so each character is copied, and folded where the text is seen so, once a pass
/// over the text, however often the search finds what it seeks and is asked again from past it.
/// </summary>
internal static class TextWindows
{
    /// <summary>
    /// Where the first of <paramref name="values"/> stands in <paramref name="text"/> from <paramref name="start"/> on, in
    /// the characters <paramref name="held"/> holds of it - each folded (<see cref="NameCase.Fold(char, bool)"/>) or as it is, as the
    /// window is, those its fold leaves out left out - copying on into it what the search reads past them: the place of the text
    /// it stands at; -1 where none does. Each character looked at is a step (<see cref="Work.Steps"/>).
    /// </summary>
    /// <typeparam name="T">How the text is read.</typeparam>
    /// <param name="text">The text, as it is written: the window folds what it copies where it is folded.</param>
    /// <param name="held">The window its searcher holds of it.</param>
    /// <param name="start">Where the search begins.</param>
    /// <param name="values">The characters sought.</param>
    public static long Find<T>(T text, TextWindow held, long start, SearchValues<char> values)
        where T : IWrittenText, allows ref struct
    {
        for (var from = start; from < text.Length;)
        {
            var window = held.From(from);

            if (window.IsEmpty && !held.HoldsToTheEnd(from, text.Length))
            {
                held.Hold(text, from, CodeText.BlockCharacters);
                window = held.From(from);
            }

            var found = window.IndexOfAny(values);
            Work.Steps(found < 0 ? window.Length : found + 1);

            if (found >= 0)
            {
                return held.Place(from, found);
            }

            if (held.HoldsToTheEnd(from, text.Length))
            {
                return -1;
            }

            from = held.Place(from, window.Length);
        }

        return -1;
    }
}

/// <summary>
/// The characters of a text one search holds across its calls (<see cref="TextWindows"/>): the text's characters from a place,
/// each folded by a language's fold (<see cref="NameCase.Fold(Span{char}, ref bool, Span{long}, long)"/>, read with the character
/// written before it) where the window is, those the fold leaves out left out as they are copied - each held one's place of the
/// text kept beside it, for the window alone, so a place a search finds is the text's as it is written, and no list of what the
/// fold leaves out is made of the whole text - copied from the text as a search reads past what it holds, those it holds from
/// where it reads on kept, never copied again, each copied character a step (<see cref="Work.Steps"/>), so a search's work is
/// counted by what it copies and folds. A place is looked for among those held from where the last was found, as a search reads
/// on from where it found. One search's alone, as the text it is of is: never two at once.
/// </summary>
/// <param name="folding">The fold each character copied is folded by; null where none is.</param>
internal sealed class TextWindow(NameCase? folding)
{
    private char[] _chars = [];

    /// <summary>Of each character held, the place of the text it stands at: null where the fold leaves no place out, each held at its own place from the first.</summary>
    private long[]? _places;

    /// <summary>The first place of the text the window spans.</summary>
    private long _start;

    /// <summary>How many characters it holds.</summary>
    private int _length;

    /// <summary>The place past the last it spans.</summary>
    private long _end;

    /// <summary>Whether the last place it spans holds a word character: what the fold reads of the character before the next copied.</summary>
    private bool _endsInWord;

    /// <summary>Which character held a place was last looked for at (<see cref="Index"/>), where the next is looked for from.</summary>
    private int _found;

    /// <summary>The characters held from <paramref name="at"/> on: none where it spans no such place.</summary>
    /// <param name="at">A place of the text.</param>
    public ReadOnlySpan<char> From(long at)
    {
        if (!Spans(at))
        {
            return [];
        }

        var index = Index(at);
        return _chars.AsSpan(index, _length - index);
    }

    /// <summary>Whether it spans the text from <paramref name="at"/> to its end, <paramref name="length"/>.</summary>
    /// <param name="at">A place of the text.</param>
    /// <param name="length">The text's length.</param>
    public bool HoldsToTheEnd(long at, long length) => Spans(at) && _end == length;

    /// <summary>
    /// The place of the text the character <paramref name="offset"/> past the first held from <paramref name="at"/> on stands at
    /// (<see cref="From"/>): the place past the last it spans where that is past the last it holds.
    /// </summary>
    /// <param name="at">A place it spans.</param>
    /// <param name="offset">How many characters held past the first from there.</param>
    public long Place(long at, int offset)
    {
        var index = Index(at) + offset;
        return index >= _length ? _end : _places is { } places ? places[index] : _start + index;
    }

    /// <summary>
    /// Holds <paramref name="count"/> characters of <paramref name="text"/> from <paramref name="from"/> on, or as many as it has:
    /// those already held from there kept, the rest copied from it, folded where the window is, as many places read past those
    /// the fold leaves out as hold them.
    /// </summary>
    /// <typeparam name="T">How the text is read.</typeparam>
    /// <param name="text">The text, as it is written.</param>
    /// <param name="from">Where the places spanned begin.</param>
    /// <param name="count">How many characters are held, at most; 1 at least.</param>
    public void Hold<T>(T text, long from, int count)
        where T : IWrittenText, allows ref struct
    {
        var spanned = Spans(from);
        var first = spanned ? Index(from) : _length;
        var kept = _length - first;
        var next = spanned ? _end : from;
        var size = (int)Math.Min(Math.Max(count, kept), kept + (text.Length - next));
        var into = _chars.Length < size ? new char[size] : _chars;

        _chars.AsSpan(first, kept).CopyTo(into);
        _chars = into;

        var places = folding is { LeavesOut: true } ? (_places is { } held && held.Length >= size ? held : new long[size]) : null;

        if (places is not null && _places is { } heldPlaces)
        {
            heldPlaces.AsSpan(first, kept).CopyTo(places);
        }

        _places = places;

        // A character's fold reads whether a word character is written before it: the last the window spans, where the copy
        // goes on from there, or the text's own before the window.
        var inWord = folding is not null && (spanned ? _endsInWord : from > 0 && InWord(text, from));
        var length = kept;

        while (length < count && next < text.Length)
        {
            var copied = _chars.AsSpan(length, (int)Math.Min(count - length, text.Length - next));
            text.CopyTo(next, copied);
            Work.Steps(copied.Length);
            length += folding is { } names ? names.Fold(copied, ref inWord, places is null ? default : places.AsSpan(length), next) : copied.Length;
            next += copied.Length;
        }

        (_start, _length, _end, _endsInWord, _found) = (from, length, next, inWord, 0);
    }

    /// <summary>Whether the character of <paramref name="text"/> before <paramref name="at"/> is a word character, read alone: a step (<see cref="Work.Step"/>).</summary>
    /// <typeparam name="T">How the text is read.</typeparam>
    /// <param name="text">The text.</param>
    /// <param name="at">A place of it past its first.</param>
    internal static bool InWord<T>(T text, long at)
        where T : ISearchedText, allows ref struct
    {
        Work.Step();
        return CodebaseGraphQueries.WordCharacter(text[at - 1]);
    }

    /// <summary>Whether it spans <paramref name="at"/>.</summary>
    private bool Spans(long at) => at >= _start && at < _end;

    /// <summary>
    /// Which character held is the first at <paramref name="at"/>, a place it spans, or past it: looked for from the one a place
    /// was last looked for at, on or back, a step each character looked past (<see cref="Work.Step"/>), so a search that reads on
    /// from where it found looks past each held character once.
    /// </summary>
    private int Index(long at)
    {
        if (_places is not { } places)
        {
            return (int)(at - _start);
        }

        while (_found < _length && places[_found] < at)
        {
            Work.Step();
            _found++;
        }

        while (_found > 0 && places[_found - 1] >= at)
        {
            Work.Step();
            _found--;
        }

        return _found;
    }
}

/// <summary>
/// The places a reader of a text by place has stepped to, one after the next through the text's one step
/// (<see cref="ISearchedText.KeptFrom"/>): where a run of the characters the text holds that ends at the last of them begins
/// (<see cref="Begins"/>) - that place less the run's length, but in a text that leaves places out
/// (<see cref="ISearchedText.LeavesOut"/>) or a reader that passes some over itself, whose last places stepped to, as many as the longest run asked of holds - or the text
/// has places, where it has fewer, as no run it holds is longer - are kept as each is stepped to: a place a step, never a read
/// back over the text, and what keeps them made at the size of the text it reads at most, so a reader of many short texts -
/// a file's lines, each asked on its own - makes no more than the lines hold, however long the longest run asked of is. One
/// reader's alone.
/// </summary>
internal struct SteppedPlaces
{
    /// <summary>The last places stepped to, the next written over the oldest; null where no place is left out or passed over.</summary>
    private readonly long[]? _places;

    /// <summary>How many places have been stepped to.</summary>
    private long _steps;

    /// <summary>The places stepped to, kept in <paramref name="kept"/> places; none kept where it is 0.</summary>
    /// <param name="kept">How many of the last places stepped to are kept.</param>
    private SteppedPlaces(int kept)
    {
        _places = kept > 0 ? new long[kept] : null;
        _steps = 0;
    }

    /// <summary>
    /// The places a reader steps to in <paramref name="text"/>: where it leaves places out (<see cref="ISearchedText.LeavesOut"/>),
    /// or the reader itself passes some over (<paramref name="passed"/>), as many of the last kept as the longest run asked of holds, or the text has places where it has fewer, 1 at least - each a
    /// step as it is made (<see cref="Work.Steps"/>), so what a reader makes is counted with what it reads.
    /// </summary>
    /// <typeparam name="T">How the text is read.</typeparam>
    /// <param name="text">The text read.</param>
    /// <param name="longest">How many characters the longest run asked of holds.</param>
    /// <param name="passed">Whether the reader passes over places the text holds a character at, white space between a name's words.</param>
    public static SteppedPlaces Of<T>(T text, int longest, bool passed = false)
        where T : ISearchedText, allows ref struct
    {
        var kept = text.LeavesOut || passed ? (int)Math.Max(1, Math.Min(longest, text.Length)) : 0;
        Work.Steps(kept);
        return new SteppedPlaces(kept);
    }

    /// <summary>Steps to <paramref name="at"/>: the place the text holds a character at after the last stepped to, or one a search found.</summary>
    /// <param name="at">The place.</param>
    public void Step(long at)
    {
        if (_places is { } places)
        {
            places[(int)(_steps++ % places.Length)] = at;
        }
    }

    /// <summary>
    /// Where the run of <paramref name="count"/> characters the text holds that ends at <paramref name="at"/>, the last place
    /// stepped to, begins: each of its characters stepped to in turn, as many as the longest run at most.
    /// </summary>
    /// <param name="at">The last place stepped to.</param>
    /// <param name="count">How many characters the run holds; 1 at least.</param>
    public readonly long Begins(long at, int count) => _places is { } places ? places[(int)((_steps - count) % places.Length)] : at + 1 - count;
}

/// <summary>A line's or a value's characters, searched where they are held (<see cref="ISearchedText"/>).</summary>
internal readonly ref struct SpanText : IWrittenText
{
    private readonly ReadOnlySpan<char> _text;

    /// <summary>The characters <paramref name="text"/>.</summary>
    /// <param name="text">The characters.</param>
    public SpanText(ReadOnlySpan<char> text) => _text = text;

    /// <inheritdoc/>
    public long Length => _text.Length;

    /// <inheritdoc/>
    public bool LeavesOut => false;

    /// <inheritdoc/>
    public char this[long at] => _text[checked((int)at)];

    /// <inheritdoc/>
    public long FindAny(SearchValues<char> values, long start)
    {
        var found = _text[(int)start..].IndexOfAny(values);
        Work.Steps(found < 0 ? _text.Length - (int)start : found + 1);
        return found < 0 ? -1 : start + found;
    }

    /// <inheritdoc/>
    public string Slice(long start, long end) => _text[(int)start..(int)end].ToString();

    /// <inheritdoc/>
    public long KeptFrom(long at) => at;

    /// <inheritdoc/>
    public long KeptBefore(long at) => at - 1;

    /// <inheritdoc/>
    public void CopyTo(long start, Span<char> into) => _text.Slice((int)start, into.Length).CopyTo(into);
}

/// <summary>
/// A file's text, searched by position as it is read from its file (<see cref="CodeText"/>): a block at a time, so no file is
/// too long to search, and a name that runs across a block's end or a line's is read as any other (<see cref="ISearchedText"/>).
/// A block read again that no longer decodes as the text's reading through found it throws
/// <see cref="CodeTextChangedException"/>, for its reader to answer.
/// </summary>
internal readonly struct FileText : IWrittenText
{
    private readonly CodeText _text;

    /// <summary>The window its searches by windows hold across their calls, one search's alone (<see cref="TextWindows"/>).</summary>
    private readonly TextWindow _held;

    /// <summary>The text <paramref name="text"/>, for one search.</summary>
    /// <param name="text">A file's text.</param>
    public FileText(CodeText text)
    {
        ArgumentNullException.ThrowIfNull(text);
        _text = text;
        _held = new TextWindow(folding: null);
    }

    /// <inheritdoc/>
    public long Length => _text.Length;

    /// <inheritdoc/>
    public bool LeavesOut => false;

    /// <inheritdoc/>
    public char this[long at] => _text[at];

    /// <inheritdoc/>
    /// <remarks>Searched a window at a time, the window held across the search's calls (<see cref="TextWindows"/>).</remarks>
    public long FindAny(SearchValues<char> values, long start) => TextWindows.Find(this, _held, start, values);

    /// <inheritdoc/>
    public string Slice(long start, long end) => _text.Slice(start, end);

    /// <inheritdoc/>
    public long KeptFrom(long at) => at;

    /// <inheritdoc/>
    public long KeptBefore(long at) => at - 1;

    /// <inheritdoc/>
    public void CopyTo(long start, Span<char> into) => _text.CopyTo(start, into);
}

/// <summary>
/// A text seen by a language's fold, as a language that compares its names so reads them (<see cref="NameCase"/>): each
/// character folded (<see cref="NameCase.Fold(char, bool)"/>, by the character written before it), those the fold leaves out
/// (<see cref="NameCase.Drops"/>, Nim's underscore within a name) held at no place - its places those of the text as it is
/// written, so what it holds of a name is said as the text writes it, the characters left out within it among it
/// (<see cref="Slice"/>), and nothing of the text is made again, copied or listed whole for it. What is sought in it is folded
/// by its searcher; its searches read it a window at a time, folded and left out as it is copied, the window held across the
/// search's calls (<see cref="TextWindows"/>), so each character is copied and folded once a pass; a character read by place is
/// folded alone, and whether a place is left out read where it is stepped past (<see cref="KeptFrom"/>), a step each
/// (<see cref="Work.Step"/>).
/// </summary>
/// <typeparam name="T">How the text is read.</typeparam>
internal readonly ref struct FoldedText<T> : ISearchedText
    where T : IWrittenText, allows ref struct
{
    /// <summary>The text as it is written.</summary>
    private readonly T _text;

    private readonly NameCase _names;

    /// <summary>The window its searches hold across their calls, one search's alone (<see cref="TextWindows"/>).</summary>
    private readonly TextWindow _held;

    /// <summary>The text <paramref name="text"/> seen by <paramref name="names"/>' fold, for one search.</summary>
    /// <param name="text">The text, as it is written.</param>
    /// <param name="names">The fold.</param>
    public FoldedText(T text, NameCase names)
    {
        _text = text;
        _names = names;
        _held = new TextWindow(names);
    }

    /// <inheritdoc/>
    public long Length => _text.Length;

    /// <inheritdoc/>
    public bool LeavesOut => _names.LeavesOut;

    /// <inheritdoc/>
    /// <remarks>Folded alone, by the character written before it: a step (<see cref="Work.Step"/>).</remarks>
    public char this[long at]
    {
        get
        {
            Work.Step();
            return _names.Fold(_text[at], at > 0 && TextWindow.InWord(_text, at));
        }
    }

    /// <inheritdoc/>
    public long FindAny(SearchValues<char> values, long start) => TextWindows.Find(_text, _held, start, values);

    /// <inheritdoc/>
    /// <remarks>As the text writes it, never folded: what a text holds of a name is said as it stands there, an underscore the fold left out within it among it.</remarks>
    public string Slice(long start, long end) => _text.Slice(start, end);

    /// <inheritdoc/>
    public long KeptFrom(long at)
    {
        while (_names.LeavesOut && at < Length && LeftOut(at))
        {
            at++;
        }

        return at;
    }

    /// <inheritdoc/>
    public long KeptBefore(long at)
    {
        for (at--; _names.LeavesOut && at >= 0 && LeftOut(at); at--)
        {
        }

        return at;
    }

    /// <summary>Whether the fold leaves out the character at <paramref name="at"/>, read with the one written before it: a step (<see cref="Work.Step"/>).</summary>
    private bool LeftOut(long at)
    {
        Work.Step();
        return _names.Drops(_text[at], at > 0 && TextWindow.InWord(_text, at));
    }
}
