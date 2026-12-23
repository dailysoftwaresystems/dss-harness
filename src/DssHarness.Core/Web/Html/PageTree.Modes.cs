using AngleSharp.Html.Parser;

namespace DssHarness.Core.Web.Html;

/// <summary>Where in a page a token is read, as HTML's insertion modes name it: what it does depends on it.</summary>
internal enum PageMode
{
    /// <summary>Before the page's <c>html</c>, <c>head</c> or anything else.</summary>
    Start,

    /// <summary>In its head.</summary>
    Head,

    /// <summary>After its head, before its body.</summary>
    AfterHead,

    /// <summary>In its body.</summary>
    Body,

    /// <summary>In an element whose text is raw.</summary>
    Text,

    /// <summary>In a table, outside its parts.</summary>
    Table,

    /// <summary>In a table's caption.</summary>
    Caption,

    /// <summary>In a table's group of columns.</summary>
    ColumnGroup,

    /// <summary>In a table's body, head or foot, outside its rows.</summary>
    TableBody,

    /// <summary>In a table's row, outside its cells.</summary>
    Row,

    /// <summary>In a table's cell.</summary>
    Cell,

    /// <summary>In a select.</summary>
    Select,

    /// <summary>In a select inside a table.</summary>
    SelectInTable,

    /// <summary>In a template.</summary>
    Template,

    /// <summary>After its body.</summary>
    AfterBody,

    /// <summary>In a set of frames.</summary>
    Frameset,

    /// <summary>After a set of frames.</summary>
    AfterFrameset,
}

internal sealed partial class PageTree
{
    private const string Blank = "\t\n\f\r ";

    private readonly PageElement _html = Root();

    /// <summary>The mode each open template is read in, the innermost last.</summary>
    private readonly Stack<PageMode> _templates = new();

    private PageMode _mode = PageMode.Start;

    /// <summary>The mode an element of raw text was opened in.</summary>
    private PageMode _after;

    /// <summary>Whether the page declares no standard it is written to: a table then leaves a paragraph open.</summary>
    private bool _quirks = true;

    /// <summary>Whether a <c>frameset</c> may still stand in the body's place.</summary>
    private bool _framesAllowed = true;

    /// <summary>Whether a line feed that comes next is no part of the text.</summary>
    private bool _feedSkipped;

    /// <summary>Whether what is put in a table that holds no such thing is put before it.</summary>
    private bool _beforeTable;

    /// <summary>The head, once it is closed.</summary>
    private PageElement? _head;

    /// <summary>What everything is put into while it is given: the head, for what a page writes right after it.</summary>
    private PageElement? _putIn;

    /// <summary>The form left open; null where none is.</summary>
    private PageHolder? _form;

    private static PageElement Root()
    {
        var root = new PageElement("html", hidden: false, foreign: false);
        root.Open = new PageMark(root, null);
        root.Close = new PageMark(root, null);
        return root;
    }

    private bool InTemplate => _open.Nearest("template") >= 0;

    /// <summary>Takes a token: as HTML's, or as an <c>svg</c>'s or a <c>math</c>'s where it is written in one.</summary>
    private void Take(PageToken token)
    {
        if (Current.Foreign is null || IsHtmlInside(token))
        {
            TakeHtml(token);
        }
        else
        {
            TakeForeign(token);
        }
    }

    /// <summary>Whether the element of an <c>svg</c> or a <c>math</c> open innermost takes <paramref name="token"/> as HTML's.</summary>
    private bool IsHtmlInside(PageToken token) => token.Kind != PageTokenKind.End && Current is PageHolder holder && holder.HtmlInside switch
    {
        PageHtmlInside.All => true,
        PageHtmlInside.Text => token.Name is not ("mglyph" or "malignmark"),
        PageHtmlInside.Svg => token is { Kind: PageTokenKind.Start, Name: "svg" },
        _ => false,
    };

    private void TakeForeign(PageToken token)
    {
        switch (token.Kind)
        {
            case PageTokenKind.Text:
                PutText(token.Data.Replace('\0', '\uFFFD'));
                _framesAllowed &= !token.Data.AsSpan().ContainsAnyExcept(Blank + '\0');
                break;

            case PageTokenKind.Start when LeavesForeign(token):
            case PageTokenKind.End when token.Name is "p" or "br":
                while (Current is { Foreign: not null } and not PageHolder { HtmlInside: PageHtmlInside.Text or PageHtmlInside.All })
                {
                    if (Current is PageHolder)
                    {
                        CloseHolder();
                    }
                    else
                    {
                        CloseInline();
                    }
                }

                TakeHtml(token);
                break;

            case PageTokenKind.Start:
                OpenForeign(Current.Foreign!.Kind, token);
                break;

            default:
                if (Innermost(_foreign, token.Name) is { } named && ReferenceEquals(named.Foreign, Current.Foreign))
                {
                    CloseForeign(named);
                }
                else
                {
                    TakeHtml(token);
                }

                break;
        }
    }

    /// <summary>Whether a start tag is one no <c>svg</c> or <c>math</c> holds: it ends them.</summary>
    private static bool LeavesForeign(PageToken token) => token.Name switch
    {
        "b" or "big" or "blockquote" or "body" or "br" or "center" or "code" or "dd" or "div" or "dl" or "dt" or "em" or "embed" or "h1" or "h2"
            or "h3" or "h4" or "h5" or "h6" or "head" or "hr" or "i" or "img" or "li" or "listing" or "menu" or "meta" or "nobr" or "ol" or "p"
            or "pre" or "ruby" or "s" or "small" or "span" or "strong" or "strike" or "sub" or "sup" or "table" or "tt" or "u" or "ul"
            or "var" => true,
        "font" => token.Attribute("color") is not null || token.Attribute("face") is not null || token.Attribute("size") is not null,
        _ => false,
    };

    /// <summary>Opens an element of an <c>svg</c> or a <c>math</c>; one its tag closes holds nothing.</summary>
    private void OpenForeign(string kind, PageToken token)
    {
        var name = token.Name;
        var place = Place;
        var run = Current.Foreign ?? new PageForeign(kind);
        var inside = (kind, name) switch
        {
            ("math", "mi" or "mo" or "mn" or "ms" or "mtext") => PageHtmlInside.Text,
            ("math", "annotation-xml") => token.Attribute("encoding") is { } encoding
                && (encoding.Equals("text/html", StringComparison.OrdinalIgnoreCase) || encoding.Equals("application/xhtml+xml", StringComparison.OrdinalIgnoreCase))
                    ? PageHtmlInside.All
                    : PageHtmlInside.Svg,
            ("svg", "foreignobject" or "desc" or "title") => PageHtmlInside.All,
            _ => PageHtmlInside.None,
        };

        if (token.Tag!.IsSelfClosing)
        {
            if (WebPageText.Tells(name))
            {
                Put(name, token.Hides, foreign: true, place);
            }

            return;
        }

        PageNode opened;

        if (inside == PageHtmlInside.None)
        {
            var inline = new PageInline(name, _open.Top, place)
            {
                Foreign = run,
                Element = token.Hides || WebPageText.Tells(name) ? Put(name, token.Hides, foreign: true, place) : null,
            };
            _open.Top.Add(inline);
            opened = inline;
        }
        else
        {
            const HtmlKinds Ends = HtmlKinds.Special | HtmlKinds.Scope | HtmlKinds.ButtonScope | HtmlKinds.ListScope | HtmlKinds.ItemBarrier;
            opened = Hold(new PageHolder(name, Put(name, token.Hides, foreign: true, place)) { Foreign = run, HtmlInside = inside }, Ends);
        }

        Named(_foreign, name).Push(opened);
    }

    /// <summary>Closes an element of an <c>svg</c> or a <c>math</c>, and all that stands inside it.</summary>
    private void CloseForeign(PageNode node)
    {
        if (node is PageHolder holder)
        {
            CloseTo(holder.Index);
            return;
        }

        CloseThrough((PageInline)node);
    }

    private void TakeHtml(PageToken token)
    {
        switch (_mode)
        {
            case PageMode.Start: InStart(token); break;
            case PageMode.Head: InHead(token); break;
            case PageMode.AfterHead: InAfterHead(token); break;
            case PageMode.Body: InBody(token); break;
            case PageMode.Text: InText(token); break;
            case PageMode.Table: InTable(token); break;
            case PageMode.Caption: InCaption(token); break;
            case PageMode.ColumnGroup: InColumnGroup(token); break;
            case PageMode.TableBody: InTableBody(token); break;
            case PageMode.Row: InRow(token); break;
            case PageMode.Cell: InCell(token); break;
            case PageMode.Select: InSelect(token); break;
            case PageMode.SelectInTable: InSelectInTable(token); break;
            case PageMode.Template: InTemplateContent(token); break;
            case PageMode.AfterBody: InAfterBody(token); break;
            case PageMode.Frameset: InFrameset(token); break;
            default: InAfterFrameset(token); break;
        }
    }

    /// <summary>Takes a token again, where <paramref name="mode"/> reads it.</summary>
    private void Again(PageMode mode, PageToken token)
    {
        _mode = mode;
        TakeHtml(token);
    }

    /// <summary>A text's blanks at its start put where they stand where <paramref name="kept"/>, and the token of the rest; null where there is none.</summary>
    private PageToken? PastBlanks(PageToken token, bool kept)
    {
        if (token.Kind != PageTokenKind.Text)
        {
            return token;
        }

        var said = token.Data.AsSpan().IndexOfAnyExcept(Blank);
        var blank = said < 0 ? token.Data : token.Data[..said];

        if (kept && blank.Length > 0)
        {
            PutText(blank);
        }

        return said < 0 ? null : token with { Data = token.Data[said..] };
    }

    private void InStart(PageToken token)
    {
        if (PastBlanks(token, kept: false) is not { } said)
        {
            return;
        }

        if (said is { Kind: PageTokenKind.End, Name: not ("head" or "body" or "html" or "br") })
        {
            return;
        }

        if (_open.Count == 0)
        {
            Hold(new PageHolder("html", _html), HtmlElements.KindsOf("html"));
        }

        switch (said)
        {
            case { Kind: PageTokenKind.Start, Name: "html" }:
                break;

            case { Kind: PageTokenKind.Start, Name: "head" }:
                _head = Open("head", said).Element;
                _mode = PageMode.Head;
                break;

            default:
                _head = Open("head", default).Element;
                Again(PageMode.Head, said);
                break;
        }
    }

    private void InHead(PageToken token)
    {
        if (PastBlanks(token, kept: true) is not { } said)
        {
            return;
        }

        switch (said)
        {
            case { Kind: PageTokenKind.Start, Name: "html" or "head" }:
                break;

            case { Kind: PageTokenKind.Start, Name: "base" or "basefont" or "bgsound" or "link" or "meta" }:
                break;

            case { Kind: PageTokenKind.Start, Name: "title" or "noframes" or "style" or "script" }:
                OpenRaw(said, HtmlElements.RawText(said.Name)!.Value);
                break;

            case { Kind: PageTokenKind.Start, Name: "noscript" }:
                OpenRaw(said, HtmlParseMode.Rawtext);
                break;

            case { Kind: PageTokenKind.Start, Name: "template" }:
                OpenApart("template", said);
                _framesAllowed = false;
                _mode = PageMode.Template;
                _templates.Push(PageMode.Template);
                break;

            case { Kind: PageTokenKind.End, Name: "template" }:
                if (_open.Nearest("template") is >= 0 and var template)
                {
                    CloseTo(template);
                    EndFormattingApart();
                    _templates.Pop();
                    ReadAsItStands();
                }

                break;

            case { Kind: PageTokenKind.End, Name: "head" }:
                CloseHolder();
                _mode = PageMode.AfterHead;
                break;

            case { Kind: PageTokenKind.End, Name: not ("body" or "html" or "br") }:
                break;

            default:
                CloseHolder();
                Again(PageMode.AfterHead, said);
                break;
        }
    }

    private void InAfterHead(PageToken token)
    {
        if (PastBlanks(token, kept: true) is not { } said)
        {
            return;
        }

        switch (said)
        {
            case { Kind: PageTokenKind.Start, Name: "html" or "head" }:
                break;

            case { Kind: PageTokenKind.Start, Name: "body" }:
                Body = Open("body", said).Element;
                _framesAllowed = false;
                _mode = PageMode.Body;
                break;

            case { Kind: PageTokenKind.Start, Name: "frameset" }:
                Body = Open("frameset", said).Element;
                _mode = PageMode.Frameset;
                break;

            case { Kind: PageTokenKind.Start, Name: "base" or "basefont" or "bgsound" or "link" or "meta" or "noframes" or "script" or "style" or "template" or "title" }:
                _putIn = _head;
                InHead(said);
                _putIn = null;
                break;

            case { Kind: PageTokenKind.End, Name: "template" }:
                InHead(said);
                break;

            case { Kind: PageTokenKind.End, Name: not ("body" or "html" or "br") }:
                break;

            default:
                Body = Open("body", default).Element;
                Again(PageMode.Body, said);
                break;
        }
    }

    /// <summary>
    /// Opens an element whose text is raw: read to its own end tag, whatever is written in it. A <c>noscript</c> is one, as in
    /// a browser that runs scripts, which shows nothing of it: a paragraph left open in it holds nothing of the page.
    /// </summary>
    private void OpenRaw(PageToken token, HtmlParseMode read)
    {
        Open(token.Name, token);
        _tokenizer.State = read;
        _after = _mode;
        _mode = PageMode.Text;
    }

    private void InText(PageToken token)
    {
        if (token.Kind == PageTokenKind.Text)
        {
            PutText(token.Data);
            return;
        }

        CloseHolder();
        _mode = _after;
    }

    /// <summary>The mode what is open now is read in: the nearest element open that says so.</summary>
    private void ReadAsItStands()
    {
        var index = _open.Nearest(HtmlKinds.Mode);

        _mode = index < 0 ? PageMode.Start : _open[index].Name switch
        {
            "select" => _open.Nearest("table") > _open.Nearest("template") ? PageMode.SelectInTable : PageMode.Select,
            "td" or "th" => PageMode.Cell,
            "tr" => PageMode.Row,
            "tbody" or "thead" or "tfoot" => PageMode.TableBody,
            "caption" => PageMode.Caption,
            "colgroup" => PageMode.ColumnGroup,
            "table" => PageMode.Table,
            "template" => _templates.Peek(),
            "head" => PageMode.Head,
            "body" => PageMode.Body,
            "frameset" => PageMode.Frameset,
            _ => PageMode.AfterHead,
        };
    }

    /// <summary>In a table and none of its parts: what no table holds is put before it.</summary>
    private void InTable(PageToken token)
    {
        switch (token)
        {
            case { Kind: PageTokenKind.Text } when InTableItself && !token.Data.AsSpan().ContainsAnyExcept(Blank):
                PutText(token.Data);
                break;

            case { Kind: PageTokenKind.Start, Name: "caption" }:
                CloseInside(_open.Nearest(HtmlKinds.TableScope));
                OpenApart("caption", token);
                _mode = PageMode.Caption;
                break;

            case { Kind: PageTokenKind.Start, Name: "colgroup" or "tbody" or "thead" or "tfoot" }:
                CloseInside(_open.Nearest(HtmlKinds.TableScope));
                Open(token.Name, token);
                _mode = token.Name == "colgroup" ? PageMode.ColumnGroup : PageMode.TableBody;
                break;

            case { Kind: PageTokenKind.Start, Name: "col" }:
                CloseInside(_open.Nearest(HtmlKinds.TableScope));
                Open("colgroup", default);
                Again(PageMode.ColumnGroup, token);
                break;

            case { Kind: PageTokenKind.Start, Name: "td" or "th" or "tr" }:
                CloseInside(_open.Nearest(HtmlKinds.TableScope));
                Open("tbody", default);
                Again(PageMode.TableBody, token);
                break;

            case { Kind: PageTokenKind.Start, Name: "table" }:
                if (CloseTable())
                {
                    TakeHtml(token);
                }

                break;

            case { Kind: PageTokenKind.End, Name: "table" }:
                CloseTable();
                break;

            case { Kind: PageTokenKind.End, Name: "body" or "caption" or "col" or "colgroup" or "html" or "tbody" or "td" or "tfoot" or "th" or "thead" or "tr" }:
                break;

            case { Kind: PageTokenKind.Start, Name: "style" or "script" or "template" } or { Kind: PageTokenKind.End, Name: "template" }:
                InHead(token);
                break;

            case { Kind: PageTokenKind.Start, Name: "input" } when string.Equals(token.Attribute("type"), "hidden", StringComparison.OrdinalIgnoreCase):
                break;

            case { Kind: PageTokenKind.Start, Name: "form" }:
                if (_form is null && !InTemplate)
                {
                    OpenForm(token);
                    CloseHolder();
                }

                break;

            default:
                _beforeTable = true;
                InBody(token);
                _beforeTable = false;
                break;
        }
    }

    /// <summary>Closes the table what is read stands in; false where it stands in none.</summary>
    private bool CloseTable()
    {
        if (_open.Within("table", HtmlKinds.TableScope) is not (>= 0 and var table))
        {
            return false;
        }

        CloseTo(table);
        ReadAsItStands();
        return true;
    }

    private void InCaption(PageToken token)
    {
        var ends = token is { Kind: PageTokenKind.End, Name: "caption" };

        if (ends
            || token is { Kind: PageTokenKind.Start, Name: "caption" or "col" or "colgroup" or "tbody" or "td" or "tfoot" or "th" or "thead" or "tr" }
                or { Kind: PageTokenKind.End, Name: "table" })
        {
            if (_open.Within("caption", HtmlKinds.TableScope) is >= 0 and var caption)
            {
                CloseTo(caption);
                EndFormattingApart();
                _mode = PageMode.Table;

                if (!ends)
                {
                    TakeHtml(token);
                }
            }
        }
        else if (token is not { Kind: PageTokenKind.End, Name: "body" or "col" or "colgroup" or "html" or "tbody" or "td" or "tfoot" or "th" or "thead" or "tr" })
        {
            InBody(token);
        }
    }

    private void InColumnGroup(PageToken token)
    {
        if (PastBlanks(token, kept: true) is not { } said)
        {
            return;
        }

        switch (said)
        {
            case { Kind: PageTokenKind.Start, Name: "html" or "col" } or { Kind: PageTokenKind.End, Name: "col" }:
                break;

            case { Name: "template" }:
                InHead(said);
                break;

            default:
                if (_open.TopName == "colgroup")
                {
                    CloseHolder();
                    _mode = PageMode.Table;

                    if (said is not { Kind: PageTokenKind.End, Name: "colgroup" })
                    {
                        TakeHtml(said);
                    }
                }

                break;
        }
    }

    private void InTableBody(PageToken token)
    {
        switch (token)
        {
            case { Kind: PageTokenKind.Start, Name: "tr" }:
                CloseInside(TableBody());
                Open("tr", token);
                _mode = PageMode.Row;
                break;

            case { Kind: PageTokenKind.Start, Name: "td" or "th" }:
                CloseInside(TableBody());
                Open("tr", default);
                Again(PageMode.Row, token);
                break;

            case { Kind: PageTokenKind.Start, Name: "caption" or "col" or "colgroup" or "tbody" or "tfoot" or "thead" } or { Kind: PageTokenKind.End, Name: "table" }:
                if (InParts() is >= 0 and var part)
                {
                    CloseTo(part);
                    Again(PageMode.Table, token);
                }

                break;

            case { Kind: PageTokenKind.End, Name: "tbody" or "tfoot" or "thead" }:
                if (_open.Within(token.Name, HtmlKinds.TableScope) is >= 0)
                {
                    CloseTo(TableBody());
                    _mode = PageMode.Table;
                }

                break;

            case { Kind: PageTokenKind.End, Name: "body" or "caption" or "col" or "colgroup" or "html" or "td" or "th" or "tr" }:
                break;

            default:
                InTable(token);
                break;
        }
    }

    /// <summary>The nearest body, head or foot of a table in the table read; -1 where it stands in none.</summary>
    private int InParts() => Math.Max(_open.Within("tbody", HtmlKinds.TableScope), Math.Max(_open.Within("thead", HtmlKinds.TableScope), _open.Within("tfoot", HtmlKinds.TableScope)));

    /// <summary>What a row is opened inside: the nearest body, head or foot of a table, or the template it stands in without one.</summary>
    private int TableBody() => Math.Max(InParts(), _open.Nearest(HtmlKinds.TableScope));

    private void InRow(PageToken token)
    {
        switch (token)
        {
            case { Kind: PageTokenKind.Start, Name: "td" or "th" }:
                CloseInside(Math.Max(_open.Nearest("tr"), _open.Nearest(HtmlKinds.TableScope)));
                OpenApart(token.Name, token);
                _mode = PageMode.Cell;
                break;

            case { Kind: PageTokenKind.End, Name: "tr" }:
                CloseRow();
                break;

            case { Kind: PageTokenKind.Start, Name: "caption" or "col" or "colgroup" or "tbody" or "tfoot" or "thead" or "tr" } or { Kind: PageTokenKind.End, Name: "table" }:
                if (CloseRow())
                {
                    TakeHtml(token);
                }

                break;

            case { Kind: PageTokenKind.End, Name: "tbody" or "tfoot" or "thead" }:
                if (_open.Within(token.Name, HtmlKinds.TableScope) >= 0 && CloseRow())
                {
                    TakeHtml(token);
                }

                break;

            case { Kind: PageTokenKind.End, Name: "body" or "caption" or "col" or "colgroup" or "html" or "td" or "th" }:
                break;

            default:
                InTable(token);
                break;
        }
    }

    /// <summary>Closes the row what is read stands in; false where it stands in none.</summary>
    private bool CloseRow()
    {
        if (_open.Within("tr", HtmlKinds.TableScope) is not (>= 0 and var row))
        {
            return false;
        }

        CloseTo(row);
        _mode = PageMode.TableBody;
        return true;
    }

    private void InCell(PageToken token)
    {
        switch (token)
        {
            case { Kind: PageTokenKind.End, Name: "td" or "th" }:
                CloseCell();
                break;

            case { Kind: PageTokenKind.Start, Name: "caption" or "col" or "colgroup" or "tbody" or "td" or "tfoot" or "th" or "thead" or "tr" }:
                if (CloseCell())
                {
                    TakeHtml(token);
                }

                break;

            case { Kind: PageTokenKind.End, Name: "table" or "tbody" or "tfoot" or "thead" or "tr" }:
                if (_open.Within(token.Name, HtmlKinds.TableScope) >= 0 && CloseCell())
                {
                    TakeHtml(token);
                }

                break;

            case { Kind: PageTokenKind.End, Name: "body" or "caption" or "col" or "colgroup" or "html" }:
                break;

            default:
                InBody(token);
                break;
        }
    }

    /// <summary>Closes the cell what is read stands in; false where it stands in none.</summary>
    private bool CloseCell()
    {
        if (Math.Max(_open.Within("td", HtmlKinds.TableScope), _open.Within("th", HtmlKinds.TableScope)) is not (>= 0 and var cell))
        {
            return false;
        }

        CloseTo(cell);
        EndFormattingApart();
        _mode = PageMode.Row;
        return true;
    }

    private void InSelect(PageToken token)
    {
        switch (token)
        {
            case { Kind: PageTokenKind.Text }:
                if (token.Data.Replace("\0", string.Empty, StringComparison.Ordinal) is { Length: > 0 } said)
                {
                    PutText(said);
                }

                break;

            case { Kind: PageTokenKind.Start, Name: "option" or "optgroup" }:
                CloseCurrent("option");

                if (token.Name == "optgroup")
                {
                    CloseCurrent("optgroup");
                }

                OpenInline(token.Name, token);
                break;

            case { Kind: PageTokenKind.End, Name: "option" }:
                CloseCurrent("option");
                break;

            case { Kind: PageTokenKind.End, Name: "optgroup" }:
                if (Current.Name == "option" && _open.Top.AroundInnermost?.Name == "optgroup")
                {
                    CloseInline();
                }

                CloseCurrent("optgroup");
                break;

            case { Kind: PageTokenKind.Start, Name: "html" }:
                break;

            case { Kind: PageTokenKind.Start, Name: "select" }:
                CloseSelect();
                break;

            case { Kind: PageTokenKind.End, Name: "select" }:
                if (InChoicesAlone)
                {
                    CloseSelect();
                }

                break;

            case { Kind: PageTokenKind.Start, Name: "input" or "keygen" or "textarea" }:
                if (InChoicesAlone && CloseSelect())
                {
                    TakeHtml(token);
                }

                break;

            case { Kind: PageTokenKind.Start, Name: "script" or "template" } or { Kind: PageTokenKind.End, Name: "template" }:
                InHead(token);
                break;

            case { Kind: PageTokenKind.Start, Name: "xmp" }:
                InBody(token);
                break;

            case { Kind: PageTokenKind.Start, Name: "button" }:
                Open("button", token);
                break;

            // What an option holds besides its text - a select's own is text and options alone - stands as it is written,
            // each closed by its own end tag.
            case { Kind: PageTokenKind.Start } when Current is not PageHolder { Name: "select" }:
                Hold(new PageHolder(token.Name, Put(token.Name, token.Hides, foreign: true, Place)), HtmlKinds.None);
                break;

            case { Kind: PageTokenKind.End } when Current is not PageHolder { Name: "select" } && Current.Name == token.Name:
                if (Current is PageHolder)
                {
                    CloseHolder();
                }
                else
                {
                    CloseInline();
                }

                break;

            default:
                break;
        }
    }

    private void InSelectInTable(PageToken token)
    {
        var part = token.Name is "caption" or "table" or "tbody" or "tfoot" or "thead" or "tr" or "td" or "th";

        if (!part)
        {
            InSelect(token);
        }
        else if ((token.Kind == PageTokenKind.Start || _open.Within(token.Name, HtmlKinds.TableScope) >= 0) && CloseSelect())
        {
            TakeHtml(token);
        }
    }

    /// <summary>Whether nothing but options and their groups is open inside the select what is read stands in.</summary>
    private bool InChoicesAlone => _open.TopName == "select" && _open.Top.HoldsChoicesAlone;

    /// <summary>Closes the select what is read stands in; false where it stands in none.</summary>
    private bool CloseSelect()
    {
        if (_open.Nearest("select") is not (>= 0 and var select))
        {
            return false;
        }

        CloseTo(select);
        ReadAsItStands();
        return true;
    }

    /// <summary>Closes the element open innermost where it is <paramref name="name"/>, no holder.</summary>
    private void CloseCurrent(string name)
    {
        if (Current is PageInline { Foreign: null } inline && inline.Name == name)
        {
            CloseInline();
        }
    }

    private void InTemplateContent(PageToken token)
    {
        PageMode? mode = token switch
        {
            { Kind: PageTokenKind.Start, Name: "caption" or "colgroup" or "tbody" or "tfoot" or "thead" } => PageMode.Table,
            { Kind: PageTokenKind.Start, Name: "col" } => PageMode.ColumnGroup,
            { Kind: PageTokenKind.Start, Name: "tr" } => PageMode.TableBody,
            { Kind: PageTokenKind.Start, Name: "td" or "th" } => PageMode.Row,
            { Kind: PageTokenKind.Start, Name: not ("base" or "basefont" or "bgsound" or "link" or "meta" or "noframes" or "script" or "style" or "template" or "title") } => PageMode.Body,
            _ => null,
        };

        if (mode is { } read)
        {
            _templates.Pop();
            _templates.Push(read);
            Again(read, token);
        }
        else if (token.Kind == PageTokenKind.Text)
        {
            InBody(token);
        }
        else if (token.Kind == PageTokenKind.Start || token.Name == "template")
        {
            InHead(token);
        }
    }

    private void InAfterBody(PageToken token)
    {
        if (token.Kind == PageTokenKind.Text && !token.Data.AsSpan().ContainsAnyExcept(Blank))
        {
            InBody(token);
        }
        else if (token is not ({ Kind: PageTokenKind.End, Name: "html" } or { Kind: PageTokenKind.Start, Name: "html" }))
        {
            Again(PageMode.Body, token);
        }
    }

    private void InFrameset(PageToken token)
    {
        switch (token)
        {
            case { Kind: PageTokenKind.Text }:
                PastBlanks(token, kept: true);
                break;

            case { Kind: PageTokenKind.Start, Name: "frameset" }:
                Open("frameset", token);
                break;

            case { Kind: PageTokenKind.End, Name: "frameset" }:
                if (_open.Count > 1)
                {
                    CloseHolder();
                    _mode = _open.TopName == "frameset" ? PageMode.Frameset : PageMode.AfterFrameset;
                }

                break;

            case { Kind: PageTokenKind.Start, Name: "noframes" }:
                InHead(token);
                break;

            default:
                break;
        }
    }

    private void InAfterFrameset(PageToken token)
    {
        if (token.Kind == PageTokenKind.Text)
        {
            PastBlanks(token, kept: true);
        }
        else if (token is { Kind: PageTokenKind.Start, Name: "noframes" })
        {
            InHead(token);
        }
    }
}
