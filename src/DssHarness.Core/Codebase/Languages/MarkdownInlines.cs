using System.Buffers;
using System.Text;
using DssHarness.Core.Codebase.Languages.Scanning;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// One text of a Markdown document - a paragraph's, a heading's - read for what it links, by CommonMark's rules of what
/// binds first: an escape, then a code span, an autolink, a comment and the rest of what HTML writes in angle brackets,
/// none of which holds a link, and then the brackets - a link or an image with its destination in parentheses, or with
/// the label of a definition. A link holds no other: one found makes every bracket open around it text, but for an
/// image's.
/// </summary>
/// <remarks>
/// Read once from its first character to its last, with a stack of its own for the brackets and no recursion. What could
/// be looked for again and again is looked for once: where each run of backticks stands, by its length
/// (<see cref="PastCode"/>); where a destination that begins at each place ends, however deep its parentheses nest
/// (<see cref="Ends"/>); whether what closes a comment is written past a place at all (<see cref="Past"/>); and how many
/// of the open brackets a link was found inside, a count rather than a mark on each of them.
/// </remarks>
internal sealed class MarkdownInlines
{
    /// <summary>The most characters a label has between its brackets.</summary>
    private const int MostLabel = 999;

    /// <summary>The characters that mean anything to a link.</summary>
    private static readonly SearchValues<char> Special = SearchValues.Create("\\`<![]");

    private readonly string _text;
    private readonly IReadOnlySet<string> _defined;
    private readonly bool _whole;

    /// <summary>The brackets open, the innermost last.</summary>
    private readonly List<Bracket> _brackets = [];

    private readonly List<(int At, string Destination, bool Image)> _links = [];
    private readonly List<(int Start, int End)> _tags = [];

    /// <summary>What was looked for and is written nowhere further on.</summary>
    private readonly HashSet<string> _missing = new(StringComparer.Ordinal);

    /// <summary>How many of the open brackets, from the outermost, a link was found inside: they open no link, unless an image.</summary>
    private int _linked;

    /// <summary>Where each run of backticks not yet passed stands, by its length.</summary>
    private Dictionary<int, Queue<int>>? _ticks;

    /// <summary>Where the destination that begins at each place ends (<see cref="Ends"/>).</summary>
    private int[]? _ends;

    private MarkdownInlines(string text, IReadOnlySet<string> defined, bool whole)
    {
        _text = text;
        _defined = defined;
        _whole = whole;
    }

    /// <summary>The links and images with a destination, each with where it begins, its destination - its escapes and character references read - and whether it is an image.</summary>
    public IReadOnlyList<(int At, string Destination, bool Image)> Links => _links;

    /// <summary>The HTML start tags, each from its <c>&lt;</c> to past its <c>&gt;</c>.</summary>
    public IReadOnlyList<(int Start, int End)> Tags => _tags;

    /// <summary>
    /// Reads <paramref name="text"/>; <see langword="null"/> where a label it writes, not defined so far, decides whether
    /// something else of it is a link, and the document is not <paramref name="whole"/>: only its end says.
    /// </summary>
    /// <param name="text">The text, its lines apart by line feeds.</param>
    /// <param name="defined">The labels the document defines, so far, as <see cref="Label"/> makes each.</param>
    /// <param name="whole">Whether every label the document defines is among them.</param>
    public static MarkdownInlines? Read(string text, IReadOnlySet<string> defined, bool whole)
    {
        var inlines = new MarkdownInlines(text, defined, whole);

        for (var at = 0; at >= 0;)
        {
            Work.Step();
            var next = text.AsSpan(at).IndexOfAny(Special);

            if (next < 0)
            {
                return inlines;
            }

            at = inlines.Next(at + next);
        }

        return null;
    }

    /// <summary>
    /// The link reference definition that begins at <paramref name="at"/> of <paramref name="text"/> - a label in
    /// brackets, a colon, a destination, and a title or none, with nothing after them on their line - as its label, its
    /// destination and where the line after it begins; <see langword="null"/> where none does. A footnote's
    /// (<c>[^1]:</c>) is none: what follows it is its text.
    /// </summary>
    /// <param name="text">A paragraph's text, its lines apart by line feeds.</param>
    /// <param name="at">Where a line of it begins.</param>
    public static (string Label, string Destination, int Past)? Definition(string text, int at)
    {
        var close = LabelEnd(text, at);

        if (close < 0 || close + 1 >= text.Length || text[close + 1] != ':' || text[at + 1] == '^' || Label(text[(at + 1)..close]) is not { Length: > 0 } label)
        {
            return null;
        }

        var start = PastSpace(text, close + 2);
        var run = start;

        while (run < text.Length && !IsBreak(text[run]))
        {
            Work.Step();
            run++;
        }

        // A definition's destination is the first of its own run, whatever stands before it on the line.
        if (Destination(text, start, start + Ends(text[start..run])[0]) is not { } destination)
        {
            return null;
        }

        var gap = PastSpace(text, destination.Past);

        // What looks like a title but has something after it is none, and then the destination ends its line.
        return gap > destination.Past && PastTitle(text, gap) is var title and >= 0 && PastLine(text, title) is var titled and >= 0 ? (label, destination.Written, titled)
            : PastLine(text, destination.Past) is var past and >= 0 ? (label, destination.Written, past)
            : null;
    }

    /// <summary>
    /// Where the HTML tag that begins at <paramref name="at"/> of <paramref name="text"/> ends, past its <c>&gt;</c>: a
    /// start tag with its attributes, or an end tag, as CommonMark's grammar writes one; -1 where none begins there.
    /// </summary>
    /// <remarks>
    /// However many tags a text begins and never ends, each place of it is passed by three of these readings at most. One
    /// ends at the first <c>&lt;</c> outside a value's quotes, so another begins inside it only within such a value, and
    /// what closes a value of the one closes or opens a value of the other: no two of them are ever outside their values,
    /// or in values of the same quotes, at one place.
    /// </remarks>
    /// <param name="text">The text.</param>
    /// <param name="at">Where its <c>&lt;</c> stands.</param>
    public static int PastTag(string text, int at)
    {
        var end = at + 1 < text.Length && text[at + 1] == '/';
        var next = at + (end ? 2 : 1);

        if (next >= text.Length || !char.IsAsciiLetter(text[next]))
        {
            return -1;
        }

        while (next < text.Length && (char.IsAsciiLetterOrDigit(text[next]) || text[next] == '-'))
        {
            Work.Step();
            next++;
        }

        while (true)
        {
            Work.Step();
            var spaced = next;
            next = PastBlank(text, next);

            if (next < text.Length && text[next] == '>')
            {
                return next + 1;
            }

            if (end || next >= text.Length)
            {
                return -1;
            }

            if (text[next] == '/')
            {
                return next + 1 < text.Length && text[next + 1] == '>' ? next + 2 : -1;
            }

            // An attribute is apart from what is before it.
            if (next == spaced || !(char.IsAsciiLetter(text[next]) || text[next] is '_' or ':'))
            {
                return -1;
            }

            while (next < text.Length && (char.IsAsciiLetterOrDigit(text[next]) || text[next] is '_' or ':' or '.' or '-'))
            {
                next++;
            }

            var equals = PastBlank(text, next);

            if (equals >= text.Length || text[equals] != '=')
            {
                continue;
            }

            next = PastValue(text, PastBlank(text, equals + 1));

            if (next < 0)
            {
                return -1;
            }
        }
    }

    /// <summary>Where the attribute's value that begins at <paramref name="at"/> ends, past its quote where it has one; -1 where none begins there, or its quote is never closed.</summary>
    private static int PastValue(string text, int at)
    {
        if (at < text.Length && text[at] is '"' or '\'')
        {
            return text.IndexOf(text[at], at + 1) + 1 is var past and > 0 ? past : -1;
        }

        var end = at;

        while (end < text.Length && text[end] > ' ' && text[end] is not ('"' or '\'' or '=' or '<' or '>' or '`'))
        {
            Work.Step();
            end++;
        }

        return end > at ? end : -1;
    }

    /// <summary>Reads what stands at <paramref name="at"/>, a special character; where the text goes on, or -1 where only the document's end says.</summary>
    private int Next(int at)
    {
        switch (_text[at])
        {
            case '\\':
                return at + (IsEscape(_text, at) ? 2 : 1);

            case '`':
                return PastCode(at);

            case '<':
                return PastAngle(at);

            case ']':
                return Close(at);

            case '!' when at + 1 == _text.Length || _text[at + 1] != '[':
                return at + 1;

            default:
                var image = _text[at] == '!';

                if (_brackets.Count > 0)
                {
                    _brackets[^1] = _brackets[^1] with { Holds = true };
                }

                _brackets.Add(new Bracket(at, at + (image ? 2 : 1), image));
                return at + (image ? 2 : 1);
        }
    }

    /// <summary>
    /// Where the code span that begins with the run of backticks at <paramref name="at"/> ends, past the next run as long;
    /// past the run itself where none is, which is then text. The runs of each length are passed once, in order.
    /// </summary>
    private int PastCode(int at)
    {
        if (_ticks is null)
        {
            _ticks = [];

            for (var start = _text.IndexOf('`', at); start >= 0;)
            {
                Work.Step();
                var past = PastTicks(_text, start);

                (_ticks.TryGetValue(past - start, out var runs) ? runs : (_ticks[past - start] = new Queue<int>())).Enqueue(start);
                start = past < _text.Length ? _text.IndexOf('`', past) : -1;
            }
        }

        // After an escaped backtick, a run is what is left of it.
        var opened = PastTicks(_text, at);

        if (!_ticks.TryGetValue(opened - at, out var alike))
        {
            return opened;
        }

        while (alike.TryPeek(out var passed) && passed < opened)
        {
            alike.Dequeue();
        }

        return alike.TryPeek(out var close) ? close + (opened - at) : opened;
    }

    private static int PastTicks(string text, int at)
    {
        while (at < text.Length && text[at] == '`')
        {
            at++;
        }

        return at;
    }

    /// <summary>
    /// Where what begins with the <c>&lt;</c> at <paramref name="at"/> ends - a comment, a declaration, an instruction, a
    /// CDATA section, a tag, kept where it is a start tag, or an autolink, which names no file - or past the <c>&lt;</c>,
    /// where nothing does.
    /// </summary>
    private int PastAngle(int at)
    {
        var next = at + 1;

        if (IsAt(next, "!--"))
        {
            // Two comments have no text of their own, and close with part of what opens them.
            return IsAt(next + 3, ">") ? next + 4 : IsAt(next + 3, "->") ? next + 5 : Past("-->", next + 3, at);
        }

        if (IsAt(next, "![CDATA["))
        {
            return Past("]]>", next + 8, at);
        }

        if (IsAt(next, "?"))
        {
            return Past("?>", next + 1, at);
        }

        if (IsAt(next, "!") && next + 1 < _text.Length && char.IsAsciiLetter(_text[next + 1]))
        {
            return Past(">", next + 1, at);
        }

        if (PastTag(_text, at) is var tag and >= 0)
        {
            if (_text[next] != '/')
            {
                _tags.Add((at, tag));
            }

            return tag;
        }

        return PastAutolink(_text, at) is var link and >= 0 ? link : next;
    }

    /// <summary>Where <paramref name="closing"/>, looked for from <paramref name="from"/> on, ends; past the <c>&lt;</c> at <paramref name="at"/> where it is nowhere, which is found once, since nothing is looked for before where it was.</summary>
    private int Past(string closing, int from, int at)
    {
        if (!_missing.Contains(closing))
        {
            if (from <= _text.Length && _text.IndexOf(closing, from, StringComparison.Ordinal) is var found and >= 0)
            {
                return found + closing.Length;
            }

            _missing.Add(closing);
        }

        return at + 1;
    }

    /// <summary>Where the autolink that begins at <paramref name="at"/> - a scheme of two to 32 characters, a colon, and an address with no blank and no angle bracket - ends, past its <c>&gt;</c>; -1 where none begins there.</summary>
    private static int PastAutolink(string text, int at)
    {
        var colon = at + 1;

        while (colon < text.Length && colon - at <= 32 && (char.IsAsciiLetterOrDigit(text[colon]) || text[colon] is '+' or '.' or '-'))
        {
            Work.Step();
            colon++;
        }

        if (colon - at < 3 || colon >= text.Length || text[colon] != ':' || !char.IsAsciiLetter(text[at + 1]))
        {
            return -1;
        }

        var end = colon + 1;

        while (end < text.Length && !IsBreak(text[end]) && text[end] is not ('<' or '>'))
        {
            Work.Step();
            end++;
        }

        return end < text.Length && text[end] == '>' ? end + 1 : -1;
    }

    /// <summary>
    /// Reads the <c>]</c> at <paramref name="at"/>, which closes the innermost bracket open: where the text goes on after
    /// the link or the image it makes with it, or after itself where it makes none; -1 where only the document's end says.
    /// </summary>
    private int Close(int at)
    {
        var past = at + 1;

        if (_brackets.Count == 0)
        {
            return past;
        }

        var opened = _brackets[^1];
        _brackets.RemoveAt(_brackets.Count - 1);

        var opens = opened.Image || _brackets.Count >= _linked;
        _linked = Math.Min(_linked, _brackets.Count);

        if (!opens)
        {
            return past;
        }

        if (past < _text.Length && _text[past] == '(' && Resource(past + 1) is { } resource)
        {
            _links.Add((opened.At, resource.Destination, opened.Image));
            Found(opened);
            return resource.Past;
        }

        // The label that follows it, else its own text, which is none where it holds a bracket.
        var close = LabelEnd(_text, past);
        var label = close > past + 1 ? Label(_text[(past + 1)..close])
            : opened.Holds || at - opened.Text > MostLabel ? string.Empty
            : Label(_text[opened.Text..at]);

        if (label.Length == 0)
        {
            return past;
        }

        // Its definition names the file, wherever the label is used.
        if (_defined.Contains(label))
        {
            Found(opened);
            return close < 0 ? past : close + 1;
        }

        // Defined further on, it would be a link inside those open around it, or take the label that is else a link's text.
        return !_whole && ((!opened.Image && _brackets.Count > _linked) || (close >= 0 && close + 1 < _text.Length && _text[close + 1] is '(' or '[')) ? -1 : past;
    }

    /// <summary>Makes every bracket open around the link <paramref name="opened"/> began text, where it is no image.</summary>
    private void Found(Bracket opened)
    {
        if (!opened.Image)
        {
            _linked = _brackets.Count;
        }
    }

    /// <summary>The destination written from <paramref name="at"/>, past a link's <c>(</c>, and where the link ends, past its <c>)</c>; <see langword="null"/> where nothing there is a link's.</summary>
    private (string Destination, int Past)? Resource(int at)
    {
        at = PastSpace(_text, at);

        if (Destination(_text, at, (_ends ??= Ends(_text))[at]) is not { } destination)
        {
            return null;
        }

        var close = PastSpace(_text, destination.Past);

        if (close > destination.Past && PastTitle(_text, close) is var title and >= 0)
        {
            close = PastSpace(_text, title);
        }

        return close < _text.Length && _text[close] == ')' ? (destination.Written, close + 1) : null;
    }

    /// <summary>
    /// The destination that begins at <paramref name="at"/> of <paramref name="text"/> - in angle brackets, any text of a
    /// line but them; else what ends at <paramref name="end"/> - with its escapes and its character references read, and
    /// where it ends; <see langword="null"/> where none begins there.
    /// </summary>
    private static (string Written, int Past)? Destination(string text, int at, int end)
    {
        if (at >= text.Length)
        {
            return null;
        }

        if (text[at] != '<')
        {
            // None at all is one only where the link ends there.
            return end > at || (end == at && text[at] == ')') ? (Written(text[at..end]), end) : null;
        }

        for (var next = at + 1; next < text.Length && text[next] is not ('\n' or '<'); next++)
        {
            if (text[next] == '>')
            {
                return (Written(text[(at + 1)..next]), next + 1);
            }

            next += IsEscape(text, next) ? 1 : 0;
        }

        return null;
    }

    /// <summary>
    /// Where a destination with no angle brackets ends, for each place one may begin in <paramref name="text"/> - the
    /// start of a run of characters that are no blank, and past each <c>(</c> that is not escaped - and -1 where it would
    /// end with a parenthesis open, and at every other place. One ends at the first <c>)</c> that closes none it opened,
    /// else with its run: past a <c>(</c>, at the <c>)</c> that closes that one, else with the run where it is the last of
    /// it that nothing closes. So one pass that matches each run's parentheses tells them all.
    /// </summary>
    private static int[] Ends(string text)
    {
        var ends = new int[text.Length + 1];
        Array.Fill(ends, -1);

        var open = new Stack<int>();

        for (var at = 0; at < text.Length; at++)
        {
            if (IsBreak(text[at]))
            {
                continue;
            }

            var start = at;

            for (; at < text.Length && !IsBreak(text[at]); at++)
            {
                Work.Step();

                if (IsEscape(text, at))
                {
                    at++;
                }
                else if (text[at] == '(')
                {
                    open.Push(at + 1);
                }
                else if (text[at] == ')')
                {
                    if (open.TryPop(out var begun))
                    {
                        ends[begun] = at;
                    }
                    else if (ends[start] < 0)
                    {
                        ends[start] = at;
                    }
                }
            }

            if (open.TryPop(out var last))
            {
                ends[last] = at;
                open.Clear();
            }
            else if (ends[start] < 0)
            {
                ends[start] = at;
            }
        }

        return ends;
    }

    /// <summary><paramref name="text"/>, a destination's, as it reads: each character a backslash escapes itself, and each character reference outside those the characters it is.</summary>
    private static string Written(string text)
    {
        if (!text.AsSpan().ContainsAny('\\', '&'))
        {
            return text;
        }

        // One text of it, which every piece is read from: making one reads it whole.
        var code = CodeText.Of(text);
        var written = new StringBuilder();
        var from = 0;

        for (var at = 0; at < text.Length; at++)
        {
            if (IsEscape(text, at))
            {
                written.Append(ScanLiteral.Decode(code, from, at, ScanEscapes.Html, indent: 0, lineStart: false)).Append(text[++at]);
                from = at + 1;
            }
        }

        return written.Append(ScanLiteral.Decode(code, from, text.Length, ScanEscapes.Html, indent: 0, lineStart: false)).ToString();
    }

    /// <summary>Where the title that begins at <paramref name="at"/> - in quotes of either kind, or in parentheses, which hold no <c>(</c> - ends, past what closes it; -1 where none begins there, or it is never closed.</summary>
    private static int PastTitle(string text, int at)
    {
        if (at >= text.Length || text[at] is not ('"' or '\'' or '('))
        {
            return -1;
        }

        var close = text[at] == '(' ? ')' : text[at];

        for (var next = at + 1; next < text.Length; next++)
        {
            if (text[next] == close)
            {
                return next + 1;
            }

            if (text[next] == '(' && close == ')')
            {
                return -1;
            }

            next += IsEscape(text, next) ? 1 : 0;
        }

        return -1;
    }

    /// <summary>Where the <c>]</c> of the label that begins at <paramref name="at"/> stands: brackets with no other between them but an escaped one, and <see cref="MostLabel"/> characters at most; -1 where none begins there.</summary>
    private static int LabelEnd(string text, int at)
    {
        if (at >= text.Length || text[at] != '[')
        {
            return -1;
        }

        for (var next = at + 1; next < text.Length && next - at - 1 <= MostLabel && text[next] != '['; next++)
        {
            if (text[next] == ']')
            {
                return next;
            }

            next += IsEscape(text, next) ? 1 : 0;
        }

        return -1;
    }

    /// <summary>The label <paramref name="written"/> writes between its brackets, each run of blanks in it one space, as one is compared without regard to case; empty where it is all blank.</summary>
    private static string Label(string written) => ExtractText.Flat(written);

    /// <summary>Where the text goes on after the blanks at <paramref name="at"/>, with one line break among them at most.</summary>
    private static int PastSpace(string text, int at)
    {
        at = PastSpaces(text, at);
        return at < text.Length && text[at] == '\n' ? PastSpaces(text, at + 1) : at;
    }

    /// <summary>Where the line after the one <paramref name="at"/> stands on begins - or the text ends - where only blanks are left of that; -1 where more is.</summary>
    private static int PastLine(string text, int at)
    {
        at = PastSpaces(text, at);
        return at >= text.Length ? text.Length : text[at] == '\n' ? at + 1 : -1;
    }

    private static int PastSpaces(string text, int at)
    {
        while (at < text.Length && text[at] is ' ' or '\t')
        {
            at++;
        }

        return at;
    }

    private static int PastBlank(string text, int at)
    {
        while (at < text.Length && text[at] is ' ' or '\t' or '\n')
        {
            at++;
        }

        return at;
    }

    /// <summary>Whether <paramref name="character"/> ends a destination that no angle brackets hold: a blank, or a control character.</summary>
    private static bool IsBreak(char character) => character is <= ' ' or '\u007f';

    /// <summary>Whether the character at <paramref name="at"/> is a backslash that escapes the one after it: any of ASCII's punctuation.</summary>
    private static bool IsEscape(string text, int at)
        => text[at] == '\\' && at + 1 < text.Length && text[at + 1] is > ' ' and < '\u007f' && !char.IsAsciiLetterOrDigit(text[at + 1]);

    private bool IsAt(int at, string text) => string.CompareOrdinal(_text, at, text, 0, text.Length) == 0;

    /// <summary>One bracket open.</summary>
    /// <param name="At">Where it begins: at its <c>!</c>, an image's.</param>
    /// <param name="Text">Where what it holds begins.</param>
    /// <param name="Image">Whether it opens an image.</param>
    private readonly record struct Bracket(int At, int Text, bool Image)
    {
        /// <summary>Whether another is opened inside it, so that what it holds is no label.</summary>
        public bool Holds { get; init; }
    }
}
