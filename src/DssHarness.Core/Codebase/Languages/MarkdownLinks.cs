using System.Globalization;
using System.Text;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// What a Markdown document links, read as its lines are passed, each once: its blocks told by CommonMark's rules - the
/// quotes and the list items a line goes on in, and in them its paragraphs, its headings, its code and its HTML - and the
/// text of each paragraph and heading read for its links once it ends (<see cref="MarkdownInlines"/>), each definition at
/// a paragraph's start among them. Code links nothing. HTML names files by its attributes, as a page's does
/// (<see cref="MarkupAddresses"/>). What begins with a separator begins at the tree's root, as it does where a
/// repository's documents are read.
/// </summary>
/// <remarks>
/// The quotes and items a line may go on in are a list, never a call in a call, and each takes a character of the line -
/// but a blank line, which every item goes on in, up to the next quote, known at once (<see cref="_quotes"/>). Where the
/// text of a line begins is found once, however many of them it goes on in or opens, and so is where a run of one mark
/// that is no rule ends (<see cref="_ruled"/>). So a line costs its own length, however deep it stands. No text is kept
/// past its block but one that a label further on may change, which is read again at the document's end.
/// </remarks>
internal sealed class MarkdownLinks
{
    /// <summary>How many columns of blanks before a text make it code.</summary>
    private const int CodeIndent = 4;

    /// <summary>What stands for a quote among the containers, whose others are items, each by the columns its content is indented by.</summary>
    private const int Quote = -1;

    /// <summary>What ends an HTML block of each of the first five kinds: where a line of it holds one of them.</summary>
    private static readonly string[][] HtmlEnds = [[], ["</pre>", "</script>", "</style>", "</textarea>"], ["-->"], ["?>"], [">"], ["]]>"]];

    /// <summary>The elements whose start tag begins an HTML block that holds blank lines.</summary>
    private static readonly HashSet<string> HtmlWhole = new(StringComparer.OrdinalIgnoreCase) { "pre", "script", "style", "textarea" };

    /// <summary>The elements a tag of which begins an HTML block wherever it stands, up to a blank line.</summary>
    private static readonly HashSet<string> HtmlBlocks = new(StringComparer.OrdinalIgnoreCase)
    {
        "address", "article", "aside", "base", "basefont", "blockquote", "body", "caption", "center", "col", "colgroup", "dd", "details",
        "dialog", "dir", "div", "dl", "dt", "fieldset", "figcaption", "figure", "footer", "form", "frame", "frameset", "h1", "h2", "h3", "h4",
        "h5", "h6", "head", "header", "hr", "html", "iframe", "legend", "li", "link", "main", "menu", "menuitem", "nav", "noframes", "ol",
        "optgroup", "option", "p", "param", "search", "section", "summary", "table", "tbody", "td", "tfoot", "th", "thead", "title", "tr",
        "track", "ul",
    };

    private readonly FileLinks _links;

    /// <summary>The quotes and the list items open, the outermost first.</summary>
    private readonly List<int> _containers = [];

    /// <summary>Where each quote stands among the containers.</summary>
    private readonly List<int> _quotes = [];

    /// <summary>The labels defined so far.</summary>
    private readonly HashSet<string> _defined = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>What each text names, with the line it is written on and whether it may be a folder.</summary>
    private readonly List<(int Line, FileAddress Address, bool Folder)> _named = [];

    /// <summary>The texts only the document's end says the links of.</summary>
    private readonly List<Passage> _waiting = [];

    /// <summary>The text of the block open, where that is a paragraph's or HTML, each line followed by a line feed.</summary>
    private readonly StringBuilder _text = new();

    /// <summary>The block open in the innermost container.</summary>
    private Block _block;

    /// <summary>Whether the innermost container is an item nothing is written in yet, which a blank line ends.</summary>
    private bool _bare;

    /// <summary>The line the text of the block open begins on.</summary>
    private int _textLine;

    /// <summary>The kind of the HTML block open, from 1, as CommonMark counts them.</summary>
    private int _html;

    /// <summary>What the fenced block open was opened with.</summary>
    private (char Mark, int Length) _fence;

    private string _line = string.Empty;
    private int _number;

    /// <summary>How far the line is read, and at what column: past every container it goes on in or opens.</summary>
    private int _offset;
    private int _column;

    /// <summary>Where what is left of the line begins past its blanks, and at what column.</summary>
    private int _next;
    private int _nextColumn;

    /// <summary>Up to where no rule begins in the line.</summary>
    private int _ruled;

    /// <summary>Reads the links of one document.</summary>
    /// <param name="links">What keeps them: that of a file whose rooted addresses are the tree's.</param>
    public MarkdownLinks(FileLinks links) => _links = links;

    /// <summary>What a container holds besides other containers.</summary>
    private enum Block
    {
        /// <summary>Nothing that goes on: a heading, a rule and each line of indented code are over with their line.</summary>
        None,

        /// <summary>A paragraph, whose text is kept.</summary>
        Paragraph,

        /// <summary>A fenced block.</summary>
        Fenced,

        /// <summary>HTML, whose text is kept.</summary>
        Html,
    }

    /// <summary>Whether nothing but blanks is left of the line.</summary>
    private bool Blank => _next == _line.Length;

    /// <summary>How many columns of blanks stand before what is left of the line.</summary>
    private int Indent => _nextColumn - _column;

    /// <summary>Passes the document's next line: the one <paramref name="number"/> counts.</summary>
    /// <param name="line">The line, without its ending.</param>
    /// <param name="number">Its number, from 1, one more than the line passed before it.</param>
    public void Line(string line, int number)
    {
        Work.Step();
        (_line, _number, _offset, _column, _next, _nextColumn, _ruled) = (line, number, 0, 0, -1, 0, 0);
        Seek();

        var within = Continued();
        var whole = within == _containers.Count;

        if (whole && Goes())
        {
            return;
        }

        // What an unmatched container holds ends with it, but a paragraph a line of text goes on in without its marks.
        if (Blank || _block != Block.Paragraph)
        {
            Close(within);
        }

        if (!Opened(within, interrupts: whole && _block == Block.Paragraph))
        {
            Text();
        }
    }

    /// <summary>Ends the document: what is open closes, and what waited for it is read. Each file named is then among its links, in the order of their lines.</summary>
    public void End()
    {
        Close(0);

        foreach (var passage in _waiting)
        {
            Read(passage, whole: true);
        }

        foreach (var (line, address, folder) in _named.OrderBy(named => named.Line))
        {
            _links.Add(address, line, folder);
        }
    }

    /// <summary>How many of the containers the line goes on in, from the outermost, its marks and indents of each passed.</summary>
    private int Continued()
    {
        var quotes = 0;

        for (var at = 0; at < _containers.Count; at++)
        {
            Work.Step();

            if (Blank)
            {
                // A blank line is of every item, but one nothing is written in, and of no quote.
                return quotes < _quotes.Count ? _quotes[quotes] : _containers.Count - (_bare ? 1 : 0);
            }

            if (_containers[at] == Quote)
            {
                if (Indent >= CodeIndent || _line[_next] != '>')
                {
                    return at;
                }

                PassQuote();
                quotes++;
            }
            else if (Indent >= _containers[at])
            {
                Advance(_containers[at]);
            }
            else
            {
                return at;
            }
        }

        return _containers.Count;
    }

    /// <summary>
    /// Whether the line, which goes on in every container, is the open block's alone: a fenced one's or HTML's, which no
    /// mark in it opens or closes another block of. A block it ends is closed.
    /// </summary>
    private bool Goes()
    {
        switch (_block)
        {
            case Block.Fenced:
                if (Indent < CodeIndent && !Blank && _line[_next] == _fence.Mark && PastRun(_next) is var past && past - _next >= _fence.Length && IsBlank(past))
                {
                    _block = Block.None;
                }

                return true;

            case Block.Html when _html < HtmlEnds.Length || !Blank:
                Html();
                return true;

            default:
                return false;
        }
    }

    /// <summary>
    /// Opens what the line begins past its blanks, container in container: true where that is a block of its own which
    /// takes the rest of it, or nothing is left; false where what is left is text.
    /// </summary>
    /// <param name="within">How many of the open containers the line goes on in.</param>
    /// <param name="interrupts">Whether what it opens would interrupt a paragraph it goes on in.</param>
    private bool Opened(int within, bool interrupts)
    {
        for (; !Blank; (within, interrupts) = (_containers.Count, false))
        {
            Work.Step();

            if (Indent >= CodeIndent)
            {
                // Indented text goes on in a paragraph, with or without its marks, and is code anywhere else.
                return _block != Block.Paragraph && Begin(within, Block.None);
            }

            if (_line[_next] == '>')
            {
                Begin(within, Block.None);
                PassQuote();
                _quotes.Add(_containers.Count);
                _containers.Add(Quote);
                continue;
            }

            if (IsHeading())
            {
                Begin(within, Block.None);
                Read(new Passage(_line[_next..], _number), whole: false);
                return true;
            }

            if (_line[_next] is '`' or '~' && PastRun(_next) is var fence && fence - _next >= 3 && (_line[_next] == '~' || _line.IndexOf('`', fence) < 0))
            {
                _fence = (_line[_next], fence - _next);
                return Begin(within, Block.Fenced);
            }

            if (_line[_next] == '<' && HtmlKind(_line, _next) is var kind and > 0 && (kind < 7 || _block != Block.Paragraph))
            {
                Begin(within, Block.Html);
                (_html, _textLine) = (kind, _number);
                Html();
                return true;
            }

            // An underline makes a heading of the paragraph, but of one that held definitions alone.
            if (interrupts && _line[_next] is '=' or '-' && IsBlank(PastRun(_next)) && Define())
            {
                return Begin(within, Block.None);
            }

            if (IsRule())
            {
                return Begin(within, Block.None);
            }

            if (PastMarker(interrupts) is var marker and > 0)
            {
                Begin(within, Block.None);
                OpenItem(marker);
                continue;
            }

            return false;
        }

        return true;
    }

    /// <summary>Closes all but the first <paramref name="within"/> containers and opens <paramref name="block"/> in the last of them. Always true.</summary>
    private bool Begin(int within, Block block)
    {
        Close(within);
        (_block, _bare) = (block, false);
        return true;
    }

    /// <summary>
    /// Adds what is left of the line to the paragraph open, or to one it begins in the innermost container open: one the line
    /// opened among them (<see cref="Opened"/>), which what is left of it stands in - never one it closed before opening, for
    /// every container the line does not go on in is closed by then (<see cref="Close"/>).
    /// </summary>
    private void Text()
    {
        if (_block != Block.Paragraph)
        {
            Begin(_containers.Count, Block.Paragraph);
            _textLine = _number;
        }

        _text.Append(_line, _next, _line.Length - _next).Append('\n');
    }

    /// <summary>Adds what is left of the line, blanks with it, to the HTML open, which it may end.</summary>
    private void Html()
    {
        _text.Append(_line, _offset, _line.Length - _offset).Append('\n');

        if (_html < HtmlEnds.Length && HtmlEnds[_html].Any(end => _line.IndexOf(end, _offset, StringComparison.OrdinalIgnoreCase) >= 0))
        {
            CloseBlock();
        }
    }

    /// <summary>Closes the block open, and every container but the first <paramref name="within"/>.</summary>
    private void Close(int within)
    {
        CloseBlock();

        if (within == _containers.Count)
        {
            return;
        }

        _containers.RemoveRange(within, _containers.Count - within);
        _bare = false;

        while (_quotes.Count > 0 && _quotes[^1] >= within)
        {
            _quotes.RemoveAt(_quotes.Count - 1);
        }
    }

    /// <summary>Closes the block open, reading its text where it keeps one.</summary>
    private void CloseBlock()
    {
        var block = _block;

        if (block == Block.Paragraph && Define())
        {
            Read(new Passage(_text.ToString(), _textLine), whole: false);
        }
        else if (block == Block.Html)
        {
            Markup(_text.ToString(), _textLine);
        }

        _text.Clear();
        _block = Block.None;
    }

    /// <summary>
    /// Takes the definitions the open paragraph's text begins with off it, each naming its file whether or not the document
    /// uses its label: the first of a label is the one its uses mean, and one after it means nothing. Whether any text is
    /// left.
    /// </summary>
    private bool Define()
    {
        if (_text.Length == 0 || _text[0] != '[')
        {
            return _text.Length > 0;
        }

        var passage = new Passage(_text.ToString(), _textLine);
        var past = 0;

        while (MarkdownInlines.Definition(passage.Text, past) is { } definition)
        {
            Work.Step();

            if (_defined.Add(definition.Label))
            {
                Name(definition.Destination, passage.LineAt(past), folder: true);
            }

            past = definition.Past;
        }

        _textLine = passage.LineAt(past);
        _text.Remove(0, past);
        return _text.Length > 0;
    }

    /// <summary>Reads the links of <paramref name="passage"/>; keeps it for the document's end, the <paramref name="whole"/> of which says them, where only that does.</summary>
    private void Read(Passage passage, bool whole)
    {
        if (MarkdownInlines.Read(passage.Text, _defined, whole) is not { } inlines)
        {
            _waiting.Add(passage);
            return;
        }

        foreach (var (at, destination, image) in inlines.Links)
        {
            Name(destination, passage.LineAt(at), folder: !image);
        }

        foreach (var (start, end) in inlines.Tags)
        {
            Markup(passage.Text[start..end], passage.LineAt(start));
        }
    }

    /// <summary>Keeps what the address <paramref name="written"/> on <paramref name="line"/> names, where it names any: a file, or - where <paramref name="folder"/> - what may be a folder.</summary>
    private void Name(string written, int line, bool folder)
    {
        if (FileAddress.Of(written) is { } address)
        {
            _named.Add((line, address, folder));
        }
    }

    /// <summary>Keeps what the attributes of <paramref name="html"/>, which begins on <paramref name="line"/>, name.</summary>
    private void Markup(string html, int line)
    {
        // A tag that gives no attribute a value names nothing.
        if (!html.Contains('=', StringComparison.Ordinal))
        {
            return;
        }

        foreach (var address in MarkupText.Read(html, closesAsHtml: true).Elements.SelectMany(element => MarkupAddresses.Of(element)))
        {
            Name(address.Written, line + address.Line - 1, folder: address.Use == MarkupAddressUse.Opens);
        }
    }

    /// <summary>Whether a heading of <c>#</c> marks begins past the blanks.</summary>
    private bool IsHeading()
        => _line[_next] == '#' && PastRun(_next) is var past && past - _next <= 6 && (past == _line.Length || _line[past] is ' ' or '\t');

    /// <summary>
    /// Whether the rest of the line is a rule: three or more of one mark, with blanks alone between them. Where it is not,
    /// the run of its marks and blanks ends at another character, and no rule begins before that.
    /// </summary>
    private bool IsRule()
    {
        var mark = _line[_next];

        if (mark is not ('-' or '*' or '_') || _next < _ruled)
        {
            return false;
        }

        var marks = 0;
        var at = _next;

        for (; at < _line.Length && (_line[at] == mark || _line[at] is ' ' or '\t'); at++)
        {
            Work.Step();
            marks += _line[at] == mark ? 1 : 0;
        }

        _ruled = at;
        return at == _line.Length && marks >= 3;
    }

    /// <summary>
    /// Where the marker of a list item that begins past the blanks ends - a bullet, or up to nine digits and a <c>.</c> or
    /// a <c>)</c>, with a blank or nothing after it - or 0 where none begins there. One that <paramref name="interrupts"/> a
    /// paragraph is numbered 1, if it is numbered, and has something after it.
    /// </summary>
    private int PastMarker(bool interrupts)
    {
        var past = _next;

        if (_line[past] is '-' or '+' or '*')
        {
            past++;
        }
        else
        {
            while (past < _line.Length && past - _next < 9 && char.IsAsciiDigit(_line[past]))
            {
                past++;
            }

            if (past == _next || past == _line.Length || _line[past] is not ('.' or ')') || (interrupts && int.Parse(_line.AsSpan(_next, past - _next), NumberStyles.None, CultureInfo.InvariantCulture) != 1))
            {
                return 0;
            }

            past++;
        }

        return (past < _line.Length && _line[past] is not (' ' or '\t')) || (interrupts && IsBlank(past)) ? 0 : past;
    }

    /// <summary>
    /// Opens the item whose marker ends at <paramref name="past"/>: its content begins at the text after it, or one column
    /// after it where nothing is there, or where what is there is code.
    /// </summary>
    private void OpenItem(int past)
    {
        var indent = Indent + past - _next;

        (_column, _offset) = (_nextColumn + past - _next, past);
        Seek();

        var gap = Blank || Indent > CodeIndent ? 1 : Indent;

        Advance(gap);
        _containers.Add(indent + gap);
        _bare = true;
    }

    /// <summary>Passes a quote's mark and the blank after it.</summary>
    private void PassQuote()
    {
        (_column, _offset) = (_nextColumn + 1, _next + 1);
        Seek();
        Advance(Math.Min(Indent, 1));
    }

    /// <summary>Goes on <paramref name="columns"/> columns, a tab up to the next of every four, of which a part may be left.</summary>
    private void Advance(int columns)
    {
        while (columns > 0 && _offset < _line.Length)
        {
            Work.Step();
            var width = _line[_offset] == '\t' ? 4 - (_column % 4) : 1;
            var taken = Math.Min(width, columns);

            _column += taken;
            _offset += taken == width ? 1 : 0;
            columns -= taken;
        }

        Seek();
    }

    /// <summary>Finds where what is left of the line begins past its blanks, where that is not found yet.</summary>
    private void Seek()
    {
        if (_next >= _offset)
        {
            return;
        }

        for ((_next, _nextColumn) = (_offset, _column); _next < _line.Length && _line[_next] is ' ' or '\t'; _next++)
        {
            Work.Step();
            _nextColumn += _line[_next] == '\t' ? 4 - (_nextColumn % 4) : 1;
        }
    }

    /// <summary>Where the run of the character at <paramref name="at"/> ends in the line.</summary>
    private int PastRun(int at)
    {
        var past = at + 1;

        while (past < _line.Length && _line[past] == _line[at])
        {
            Work.Step();
            past++;
        }

        return past;
    }

    /// <summary>Whether nothing but blanks stands in the line from <paramref name="at"/> on.</summary>
    private bool IsBlank(int at) => !_line.AsSpan(at).ContainsAnyExcept(' ', '\t');

    /// <summary>
    /// The kind of HTML block the <c>&lt;</c> at <paramref name="at"/> of <paramref name="line"/> begins, as CommonMark
    /// counts them - up to what closes an element that holds blank lines (1), a comment (2), an instruction (3), a
    /// declaration (4) or a CDATA section (5), or up to a blank line, where it begins a block's tag (6) or is a whole tag
    /// alone on its line (7) - or 0 where it begins none.
    /// </summary>
    private static int HtmlKind(string line, int at)
    {
        var rest = line.AsSpan(at + 1);

        if (rest.StartsWith("!--", StringComparison.Ordinal))
        {
            return 2;
        }

        if (rest.StartsWith("?", StringComparison.Ordinal))
        {
            return 3;
        }

        if (rest.StartsWith("!", StringComparison.Ordinal))
        {
            return rest.StartsWith("![CDATA[", StringComparison.Ordinal) ? 5 : rest.Length > 1 && char.IsAsciiLetter(rest[1]) ? 4 : 0;
        }

        var start = rest.StartsWith("/", StringComparison.Ordinal) ? 1 : 0;
        var end = start;

        while (end < rest.Length && char.IsAsciiLetterOrDigit(rest[end]))
        {
            end++;
        }

        var name = rest[start..end].ToString();
        var after = rest[end..];
        var ended = after.IsEmpty || after[0] is ' ' or '\t' or '>';

        return start == 0 && ended && HtmlWhole.Contains(name) ? 1
            : (ended || after.StartsWith("/>", StringComparison.Ordinal)) && HtmlBlocks.Contains(name) ? 6
            : MarkdownInlines.PastTag(line, at) is var tag and >= 0 && !line.AsSpan(tag).ContainsAnyExcept(' ', '\t') ? 7
            : 0;
    }

    /// <summary>A text of the document, of whole lines that follow one another.</summary>
    /// <param name="Text">The text, its lines apart by line feeds.</param>
    /// <param name="Line">The line it begins on.</param>
    private sealed record Passage(string Text, int Line)
    {
        /// <summary>Where each line of it but the first begins.</summary>
        private List<int>? _starts;

        /// <summary>The line <paramref name="at"/> stands on.</summary>
        public int LineAt(int at)
        {
            if (_starts is null)
            {
                _starts = [];

                for (var end = Text.IndexOf('\n', StringComparison.Ordinal); end >= 0; end = end + 1 < Text.Length ? Text.IndexOf('\n', end + 1) : -1)
                {
                    _starts.Add(end + 1);
                }
            }

            var before = _starts.BinarySearch(at);
            return Line + (before < 0 ? ~before : before + 1);
        }
    }
}
