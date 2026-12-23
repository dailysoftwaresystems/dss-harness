using AngleSharp.Html;
using AngleSharp.Html.Parser;
using AngleSharp.Html.Parser.Tokens;
using AngleSharp.Text;
using DssHarness.Core.Walks;

namespace DssHarness.Core.Web.Html;

/// <summary>
/// A page as a browser stands its elements, kept as far as its text is told by it: AngleSharp's tokens read once, with a
/// stack of the elements open and no recursion, by HTML's own rules of what a tag closes, opens again and is put before -
/// ends left out, tags crossed, formatting opened again in each block, text written between a table's cells put before the
/// table - each of them in work that does not grow with how deep the page nests or how much it leaves open. A page is read in
/// work linear in it, whatever its markup, with no bound of its nesting, but for lookups in an order, each the cost of a
/// logarithm: the element a format stands in (<see cref="HolderOf"/>), and of a page's formatting the first hidden one of a
/// stretch, the innermost open of a name and those forgotten and still open (<see cref="PageFormatting"/>), for formatting is cut, moved and forgotten at
/// any place.
/// </summary>
/// <remarks>
/// AngleSharp's own document costs the square of a page that leaves formatting open over its blocks - it makes each open
/// element again in each - and of one that nests deep, which it walks for every tag; its bound on both, 512, gives a page's
/// text out of its order. No script is run, and what a page says to a browser that runs none is not told, for no reader sees it.
/// </remarks>
internal sealed partial class PageTree
{
    /// <summary>How many of a page's tokens are read between two looks at the reading's token.</summary>
    private const int TokensBetweenLooks = 1024;

    private readonly HtmlTokenizer _tokenizer;
    private readonly OpenElements<PageHolder> _open = new();

    /// <summary>The open elements that are no holders (<see cref="PageInline"/>), by name, the innermost last.</summary>
    private readonly Dictionary<string, Stack<PageInline>> _inline = new(StringComparer.Ordinal);

    /// <summary>The open elements of an <c>svg</c> or a <c>math</c>, by name, the innermost last.</summary>
    private readonly Dictionary<string, Stack<PageNode>> _foreign = new(StringComparer.Ordinal);

    private PageFormatting _formatting = new(1, null);
    private long _formats;

    private PageTree(TextSource source) => _tokenizer = new HtmlTokenizer(source, HtmlEntityProvider.Resolver);

    /// <summary>The first of its marks: where its <c>html</c> element begins.</summary>
    public PageMark First => _html.Open;

    /// <summary>What holds the text a reader sees: its <c>body</c>, or its <c>frameset</c>; null where it has neither.</summary>
    public PageElement? Body { get; private set; }

    /// <summary>
    /// The work its reading cost past the tokens themselves: each element opened, closed, put or looked at one at a time. A
    /// reading linear in the page keeps it to a fixed number for each token.
    /// </summary>
    public long Work { get; private set; }

    /// <summary>Reads the page <paramref name="html"/> holds.</summary>
    /// <param name="html">The page's markup, decoded.</param>
    /// <param name="cancellationToken">Stops the reading.</param>
    public static PageTree Read(string html, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(html);

        using var source = new TextSource(html);
        return Read(source, cancellationToken);
    }

    /// <summary>Reads the page <paramref name="source"/> gives.</summary>
    /// <param name="source">The page's markup, as the tokenizer reads it.</param>
    /// <param name="cancellationToken">Stops the reading.</param>
    internal static PageTree Read(TextSource source, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var tree = new PageTree(source);
        tree.Walk(cancellationToken);
        return tree;
    }

    /// <summary>The one walk over the tokens.</summary>
    private void Walk(CancellationToken cancellationToken)
    {
        PageMark.Join(_html.Open, _html.Close);

        for (var read = 1L; ; read++)
        {
            if (read % TokensBetweenLooks == 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
            }

            _tokenizer.IsAcceptingCharacterData = Current.Foreign is not null;
            var token = _tokenizer.Get();
            Work++;

            switch (token.Type)
            {
                case HtmlTokenType.EndOfFile:
                    return;

                case HtmlTokenType.Doctype:
                    _quirks = _mode == PageMode.Start && token is HtmlDoctypeToken { IsFullQuirks: false } ? false : _quirks;
                    break;

                case HtmlTokenType.StartTag:
                    _feedSkipped = false;
                    Take(new PageToken(PageTokenKind.Start, token.Name, string.Empty, token.AsTag()));
                    break;

                case HtmlTokenType.EndTag:
                    _feedSkipped = false;
                    Take(new PageToken(PageTokenKind.End, token.Name, string.Empty, null));
                    break;

                case HtmlTokenType.Character:
                {
                    // The line feed right after a preformatted block's tag, or a text area's, is no part of its text.
                    var data = token.Data;
                    data = _feedSkipped && data.StartsWith('\n') ? data[1..] : data;
                    _feedSkipped = false;

                    if (data.Length > 0)
                    {
                        Take(new PageToken(PageTokenKind.Text, string.Empty, data, null));
                    }

                    break;
                }

                default:
                    _feedSkipped = false;
                    break;
            }
        }
    }

    /// <summary>What is open innermost: the element text would stand in.</summary>
    private PageNode Current => _open.Count == 0 ? _none : _open.Top.Innermost ?? _open.Top;

    /// <summary>What stands in for the element open innermost before any is.</summary>
    private readonly PageHolder _none = new(string.Empty, new PageElement(string.Empty, false, false));

    /// <summary>Whether what is open innermost is itself one of a table's parts that hold no text: what is put there is put before the table instead.</summary>
    private bool InTableItself => _open.Count > 0 && _open.Top is { Foreign: null, Innermost: null } top && Tables(top.Name);

    /// <summary>Whether <paramref name="name"/> is a table or one of its parts that hold no text.</summary>
    private static bool Tables(string name) => name is "table" or "tbody" or "tfoot" or "thead" or "tr";

    /// <summary>The mark before which what is put now is put.</summary>
    private PageMark Place => _putIn is { } put ? put.Close : _beforeTable && InTableItself ? BeforeTable : Current.End;

    /// <summary>The mark before which what a table does not hold is put: the table's beginning, or the end of a template opened inside it.</summary>
    private PageMark BeforeTable
    {
        get
        {
            var table = _open.Nearest("table");
            var template = _open.Nearest("template");
            return template > table ? _open[template].End : table >= 0 ? _open[table].Element!.Open : _html.Close;
        }
    }

    /// <summary>An element's marks, put where they are to stand.</summary>
    private PageElement Put(string name, bool hidden, bool foreign, PageMark place)
    {
        Work++;
        var element = new PageElement(name, hidden, foreign);
        element.Open = new PageMark(element, null);
        element.Close = new PageMark(element, null);
        element.Open.PutBefore(place);
        element.Close.PutBefore(place);
        return element;
    }

    /// <summary>Puts <paramref name="text"/> where text would stand now.</summary>
    private void PutText(string text)
    {
        Work++;
        new PageMark(null, text).PutBefore(Place);
    }

    /// <summary>Opens one of HTML's special elements: a holder, inside which what is no holder stands.</summary>
    private PageHolder Open(string name, PageToken token)
        => Hold(new PageHolder(name, Put(name, token.Hides, foreign: false, Place)), HtmlElements.KindsOf(name));

    /// <summary>Opens an element that begins formatting of its own: what is open outside is opened again inside it no more.</summary>
    private void OpenApart(string name, PageToken token)
    {
        Open(name, token);
        _formatting = new PageFormatting(_formats + 1, _formatting);
    }

    /// <summary>
    /// Ends the formatting begun last apart, once the element it was begun in is closed by its own end. One closed over by
    /// another's end leaves its formatting to be opened again after it, as a browser does.
    /// </summary>
    private void EndFormattingApart() => _formatting = _formatting.Outer ?? new PageFormatting(_formats + 1, null);

    private PageHolder Hold(PageHolder holder, HtmlKinds kinds)
    {
        holder.FirstFormat = _formatting.OpenEnd;
        holder.Index = _open.Push(holder.Name, kinds, holder);
        return holder;
    }

    /// <summary>Opens an element that is no holder.</summary>
    private void OpenInline(string name, PageToken token)
    {
        var place = Place;
        var inline = new PageInline(name, _open.Top, place)
        {
            Element = token.Hides || WebPageText.Tells(name) ? Put(name, token.Hides, foreign: false, place) : null,
        };
        _open.Top.Add(inline);
        Named(_inline, name).Push(inline);
        Work++;
    }

    /// <summary>Puts an element that holds nothing.</summary>
    private void PutEmpty(string name, PageToken token)
    {
        if (WebPageText.Tells(name))
        {
            Put(name, token.Hides, foreign: false, Place);
        }
    }

    private static Stack<T> Named<T>(Dictionary<string, Stack<T>> named, string name)
    {
        if (!named.TryGetValue(name, out var alike))
        {
            named[name] = alike = new Stack<T>();
        }

        return alike;
    }

    /// <summary>The innermost open element of <paramref name="name"/> among <paramref name="named"/>; null where none is open.</summary>
    private static T? Innermost<T>(Dictionary<string, Stack<T>> named, string name) where T : PageNode
    {
        if (named.TryGetValue(name, out var alike))
        {
            while (alike.TryPeek(out var last))
            {
                if (!last.Closed)
                {
                    return last;
                }

                alike.Pop();
            }
        }

        return null;
    }

    /// <summary>Closes the innermost of what stands inside the innermost holder and is no holder.</summary>
    private void CloseInline()
    {
        Work++;

        if (_open.Top.CloseInnermost() is PageStretch stretch)
        {
            // Its own list, which is not the one read now where what the list was begun in is closed over.
            stretch.Formatting.CloseFrom(stretch.From);
        }
    }

    /// <summary>Closes the innermost holder, and all that stands inside it.</summary>
    private void CloseHolder()
    {
        while (_open.Top.Innermost is not null)
        {
            CloseInline();
        }

        Work++;
        _open.Pop().Closed = true;
    }

    /// <summary>Closes every holder from the innermost to the one at <paramref name="index"/>, itself among them.</summary>
    private void CloseTo(int index)
    {
        while (_open.Count > index)
        {
            CloseHolder();
        }
    }

    /// <summary>Closes <paramref name="inline"/> and all that stands inside it, the holders among it.</summary>
    private void CloseThrough(PageInline inline)
    {
        CloseTo(inline.Holder.Index + 1);

        while (!inline.Closed)
        {
            CloseInline();
        }
    }

    /// <summary>Closes everything inside the holder at <paramref name="index"/>, which stays open.</summary>
    private void CloseInside(int index)
    {
        CloseTo(index + 1);

        while (_open.Top.Innermost is not null)
        {
            CloseInline();
        }
    }

    /// <summary>Closes a paragraph left open, unless an element whose text is its own stands between.</summary>
    private void CloseParagraph()
    {
        if (_open.Within("p", HtmlKinds.ButtonScope) is >= 0 and var paragraph)
        {
            CloseTo(paragraph);
        }
    }

    /// <summary>Closes the elements whose end tags are left out, from the innermost on, but one of <paramref name="except"/> and what it is in.</summary>
    private void CloseImplied(string except = "")
    {
        while (_open.Count > 1)
        {
            if (Current is PageInline { Foreign: null, Name: "optgroup" or "option" or "rb" or "rp" or "rt" or "rtc" } inline && inline.Name != except)
            {
                CloseInline();
            }
            else if (Current is PageHolder { Foreign: null, Name: "dd" or "dt" or "li" or "p" } holder && holder.Name != except)
            {
                CloseHolder();
            }
            else
            {
                return;
            }
        }
    }

    /// <summary>
    /// Opens again the formatting that what it stood in closed over: the whole stretch of it, at once.
    /// </summary>
    private void OpenFormattingAgain()
    {
        if (_formatting.Last is { } last && last >= _formatting.OpenEnd)
        {
            _open.Top.Add(Stretch(_formatting.OpenEnd, last, Place));
            _formatting.OpenEnd = last + 1;
        }
    }

    /// <summary>The formatting from <paramref name="from"/> to <paramref name="to"/>, standing where <paramref name="place"/> is.</summary>
    private PageStretch Stretch(long from, long to, PageMark place)
    {
        Work++;
        var hidden = _formatting.FirstHidden(from, to);

        return new PageStretch(_formatting, place, from, to)
        {
            Hidden = hidden,
            Element = hidden is null ? null : Put(string.Empty, hidden: true, foreign: false, place),
        };
    }

    /// <summary>Opens an element of formatting.</summary>
    private void OpenFormatting(string name, PageToken token)
    {
        OpenFormattingAgain();
        _formatting.Add(new PageFormat(name, token.AsWritten, token.Hides, ++_formats));
        _open.Top.Add(Stretch(_formats, _formats, Place));
        _formatting.OpenEnd = _formats + 1;
    }

    /// <summary>
    /// The holder that <paramref name="format"/>, open, stands inside: found by its place, for each holder keeps the first
    /// place formatting inside it has, and they stand in order - a lookup in an order, whose cost is the logarithm of the
    /// depth, for formatting opened again as one stretch is told no holder one by one.
    /// </summary>
    private PageHolder HolderOf(PageFormat format)
    {
        if (format.Order >= _open.Top.FirstFormat)
        {
            return _open.Top;
        }

        // The last whose first place is no greater: the one before the first whose is.
        var past = Bisect.First(_open.Count, index =>
        {
            Work++;
            return _open[index].FirstFormat > format.Order;
        });

        return _open[_open.AtOrOutside(Math.Max(past - 1, 0))];
    }

    /// <summary>
    /// An end tag of formatting, or what stands for one: closes its element, and where blocks opened inside it are still
    /// open, stands them outside it with what they held inside a copy of it - HTML's adoption agency, which does so for
    /// eight blocks of one tag at the most.
    /// </summary>
    private void CloseFormatting(string name)
    {
        const int BlocksOfOneTag = 8;

        // The element open innermost, forgotten, is closed alone: the last of the list is one further out.
        if (Current is PageStretch stretch && stretch.Formatting.ForgottenInnermost(stretch.From, stretch.To) is { } forgotten && forgotten.Name == name)
        {
            CloseThrough(forgotten);
            return;
        }

        for (var time = 0; time < BlocksOfOneTag; time++)
        {
            if (_formatting.LastOf(name) is not { } format)
            {
                CloseOther(name);
                return;
            }

            // What it stood in closed over it, and nothing has opened it again since.
            if (format.Order >= _formatting.OpenEnd)
            {
                _formatting.End(format);
                return;
            }

            var holder = HolderOf(format);

            if (_open.Nearest(HtmlKinds.Scope) > holder.Index)
            {
                return;
            }

            if (_open.Inside(holder.Index) is >= 0 and var block)
            {
                StandOutside(format, holder, _open[block]);
                continue;
            }

            CloseThrough(format);
            _formatting.End(format);
            return;
        }
    }

    /// <summary>Closes <paramref name="format"/>, open in the innermost holder, and all that is open inside it.</summary>
    private void CloseThrough(PageFormat format)
    {
        while (!Cut(_open.Top, format))
        {
            CloseInline();
        }

        format.List.CloseFrom(format.Order);
    }

    /// <summary>Whether the innermost of what stands inside <paramref name="holder"/> is the stretch that holds <paramref name="format"/>, which is then cut before it.</summary>
    private static bool Cut(PageHolder holder, PageFormat format)
    {
        if (holder.Innermost is not PageStretch stretch || format.Order < stretch.From)
        {
            return holder.Innermost is null;
        }

        stretch.To = format.Order - 1;

        if (stretch.To < stretch.From)
        {
            holder.CloseInnermost();
        }

        return true;
    }

    /// <summary>
    /// Stands <paramref name="block"/>, open inside <paramref name="format"/>, outside it: what is open between them ends
    /// there, but the three innermost of formatting, which stand around the block again; what the block held stands inside a
    /// copy of the format, and the format is open inside the block from here on.
    /// </summary>
    private void StandOutside(PageFormat format, PageHolder holder, PageHolder block)
    {
        const int KeptAround = 3;

        // The formatting between the two, the outermost first.
        var between = _formatting.Between(format, block.FirstFormat);
        Work += between.Count;

        var kept = new List<PageFormat>();
        var (inner, seen) = (between.Count - 1, 0);

        while (holder.Innermost is { } last)
        {
            Work++;

            if (last is not PageStretch stretch)
            {
                seen++;
                holder.CloseInnermost();
                continue;
            }

            for (; inner >= 0 && between[inner].Order >= stretch.From; inner--)
            {
                seen++;

                if (between[inner].Ended)
                {
                    // Forgotten already, and closed here.
                    _formatting.Close(between[inner]);
                }
                else if (seen <= KeptAround)
                {
                    kept.Insert(0, between[inner]);
                }
                else
                {
                    _formatting.End(between[inner]);
                }
            }

            if (Cut(holder, format))
            {
                break;
            }

            holder.CloseInnermost();
        }

        _formatting.MoveIn(format, kept);
        format.Copies++;

        var outside = holder.Innermost is null && Tables(holder.Name) ? BeforeTable : (holder.Innermost ?? holder).End;
        PageMark.Move(block.Element!.Open, block.Element.Close, outside);

        if (kept.Count > 0)
        {
            var around = new PageStretch(_formatting, outside, kept[0].Order, kept[^1].Order) { Hidden = _formatting.FirstHidden(kept[0].Order, kept[^1].Order) };

            if (around.Hidden is not null)
            {
                around.Element = Put(string.Empty, hidden: true, foreign: false, outside);
                PageMark.Move(block.Element.Open, block.Element.Close, around.Element.Close);
            }

            holder.Add(around);
        }

        block.FirstFormat = format.Order;
        var copy = new PageStretch(_formatting, block.Element.Close, format.Order, format.Order);

        if (format.Hidden)
        {
            // What was put, and is to be put, before the block's end is put before the copy's: the mark is the copy's from
            // here on, and the block ends at one of its own after it.
            copy.Hidden = format.Order;
            copy.Element = block.Element.HideInside();
        }

        block.AddAround(copy);
        Work++;
    }

    /// <summary>Takes <paramref name="format"/> off what is open, wherever it stands: what stands inside it stays there.</summary>
    private void TakeOut(PageFormat format)
    {
        if (format.Order < _formatting.OpenEnd
            && HolderOf(format) is var holder
            && holder.Innermost is PageStretch stretch
            && format.Order >= stretch.From
            && (format.Node!.Next is not { } next || next.Value.Order > stretch.To))
        {
            Cut(holder, format);
        }

        _formatting.End(format);
    }

    /// <summary>
    /// The innermost formatting of <paramref name="name"/> that stands open though the list read now does not hold it: one
    /// forgotten, or one opened outside an object, or the like, that something else's end closed.
    /// </summary>
    private PageFormat? OpenFormat(string name)
    {
        if (_formatting.ForgottenOf(name) is { } forgotten)
        {
            return forgotten;
        }

        var open = _formatting.OpenOutside(name, out var looked);
        Work += looked;
        return open;
    }

    /// <summary>An end tag of any other element: closes the nearest of its name, unless a special element stands between.</summary>
    private void CloseOther(string name)
    {
        if (Innermost(_inline, name) is { } inline && ReferenceEquals(inline.Holder, _open.Top))
        {
            CloseThrough(inline);
        }
        else if (OpenFormat(name) is { } format && format.Order >= _open.Top.FirstFormat)
        {
            CloseThrough(format);
        }
        else if (_open.Count > 1 && _open.TopName == name && _open.Top.Foreign is null)
        {
            CloseHolder();
        }
    }
}
