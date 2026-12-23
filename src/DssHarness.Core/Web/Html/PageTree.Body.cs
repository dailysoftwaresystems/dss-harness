using AngleSharp.Html.Parser;

namespace DssHarness.Core.Web.Html;

internal sealed partial class PageTree
{
    private void InBody(PageToken token)
    {
        switch (token.Kind)
        {
            case PageTokenKind.Text:
                if (token.Data.Replace("\0", string.Empty, StringComparison.Ordinal) is { Length: > 0 } said)
                {
                    OpenFormattingAgain();
                    PutText(said);
                    _framesAllowed &= !said.AsSpan().ContainsAnyExcept(Blank);
                }

                break;

            case PageTokenKind.Start:
                StartInBody(token);
                break;

            default:
                EndInBody(token);
                break;
        }
    }

    private void StartInBody(PageToken token)
    {
        var name = token.Name;

        // A form where one is open is none; a table in a page that declares no standard leaves the paragraph open.
        if (HtmlElements.ClosesParagraph(name) && !(name == "form" && FormOpen) && !(name == "table" && _quirks))
        {
            CloseParagraph();
        }

        switch (name)
        {
            case "html" or "body" or "caption" or "col" or "colgroup" or "frame" or "head" or "tbody" or "td" or "tfoot" or "th" or "thead" or "tr":
                _framesAllowed &= name != "body";
                break;

            case "base" or "basefont" or "bgsound" or "link" or "meta" or "noframes" or "script" or "style" or "template" or "title":
                InHead(token);
                break;

            case "frameset":
                if (_framesAllowed && _open.Count > 1 && _open[1].Name == "body")
                {
                    var body = _open[1].Element!;
                    CloseTo(1);
                    PageMark.Join(body.Open.Before, body.Close.After);
                    Body = Open("frameset", token).Element;
                    _mode = PageMode.Frameset;
                }

                break;

            case "address" or "article" or "aside" or "blockquote" or "center" or "details" or "dir" or "div" or "dl" or "fieldset" or "figcaption"
                or "figure" or "footer" or "header" or "hgroup" or "main" or "menu" or "nav" or "ol" or "p" or "search" or "section" or "summary" or "ul":
                Open(name, token);
                break;

            case "dialog":
                OpenInline(name, token);
                break;

            case "h1" or "h2" or "h3" or "h4" or "h5" or "h6":
                if (Current is PageHolder { Foreign: null, Name: "h1" or "h2" or "h3" or "h4" or "h5" or "h6" })
                {
                    CloseHolder();
                }

                Open(name, token);
                break;

            case "pre" or "listing":
                Open(name, token);
                _feedSkipped = true;
                _framesAllowed = false;
                break;

            case "form":
                if (!FormOpen)
                {
                    OpenForm(token);
                }

                break;

            case "li":
                _framesAllowed = false;
                CloseItem(_open.Nearest("li"), Math.Max(_open.Nearest("dd"), _open.Nearest("dt")));
                Open(name, token);
                break;

            case "dd" or "dt":
                _framesAllowed = false;
                CloseItem(Math.Max(_open.Nearest("dd"), _open.Nearest("dt")), _open.Nearest("li"));
                Open(name, token);
                break;

            case "plaintext":
                Open(name, token);
                _tokenizer.State = HtmlElements.RawText(name)!.Value;
                break;

            case "button":
                if (_open.Within("button", HtmlKinds.Scope) is >= 0 and var button)
                {
                    CloseTo(button);
                }

                OpenFormattingAgain();
                Open(name, token);
                _framesAllowed = false;
                break;

            case "a":
                if (_formatting.LastOf("a") is { } link)
                {
                    var copies = link.Copies;
                    CloseFormatting("a");

                    // A copy that stands in a block for it is another link: it stays open.
                    if (!link.Ended && link.Copies == copies)
                    {
                        TakeOut(link);
                    }
                }

                OpenFormatting(name, token);
                break;

            case "b" or "big" or "code" or "em" or "font" or "i" or "s" or "small" or "strike" or "strong" or "tt" or "u":
                OpenFormatting(name, token);
                break;

            case "nobr":
                OpenFormattingAgain();

                if (_formatting.LastOf(name) is { } unbroken && HolderOf(unbroken).Index >= _open.Nearest(HtmlKinds.Scope))
                {
                    CloseFormatting(name);
                }

                OpenFormatting(name, token);
                break;

            case "applet" or "marquee" or "object":
                OpenFormattingAgain();
                OpenApart(name, token);
                _framesAllowed = false;
                break;

            case "table":
                Open(name, token);
                _framesAllowed = false;
                _mode = PageMode.Table;
                break;

            case "area" or "br" or "embed" or "img" or "image" or "keygen" or "wbr":
                OpenFormattingAgain();
                PutEmpty(name, token);
                _framesAllowed = false;
                break;

            case "input":
                OpenFormattingAgain();
                _framesAllowed &= string.Equals(token.Attribute("type"), "hidden", StringComparison.OrdinalIgnoreCase);
                break;

            case "param" or "source" or "track":
                break;

            case "hr":
                PutEmpty(name, token);
                _framesAllowed = false;
                break;

            case "textarea":
                OpenRaw(token, HtmlElements.RawText(name)!.Value);
                _feedSkipped = true;
                _framesAllowed = false;
                break;

            case "xmp":
                OpenFormattingAgain();
                _framesAllowed = false;
                OpenRaw(token, HtmlElements.RawText(name)!.Value);
                break;

            case "iframe" or "noembed":
                _framesAllowed &= name != "iframe";
                OpenRaw(token, HtmlElements.RawText(name)!.Value);
                break;

            case "noscript":
                OpenRaw(token, HtmlParseMode.Rawtext);
                break;

            case "select":
                OpenFormattingAgain();
                Open(name, token);
                _framesAllowed = false;
                _mode = _mode is PageMode.Table or PageMode.Caption or PageMode.TableBody or PageMode.Row or PageMode.Cell ? PageMode.SelectInTable : PageMode.Select;
                break;

            case "option" or "optgroup":
                CloseCurrent("option");
                OpenFormattingAgain();
                OpenInline(name, token);
                break;

            case "rb" or "rtc" or "rp" or "rt":
                if (Innermost(_inline, "ruby") is { } ruby && ruby.Holder.Index >= _open.Nearest(HtmlKinds.Scope))
                {
                    CloseImplied(name is "rp" or "rt" ? "rtc" : string.Empty);
                }

                OpenInline(name, token);
                break;

            case "math" or "svg":
                OpenFormattingAgain();
                OpenForeign(name, token);
                break;

            default:
                OpenFormattingAgain();
                OpenInline(name, token);
                break;
        }
    }

    /// <summary>Closes the item at <paramref name="item"/>, left open, by the next: unless a list of its own, or an item of the other kind, stands between.</summary>
    private void CloseItem(int item, int other)
    {
        if (item >= 0 && item > other && item > _open.Nearest(HtmlKinds.ItemBarrier))
        {
            CloseTo(item);
        }
    }

    private void EndInBody(PageToken token)
    {
        var name = token.Name;

        switch (name)
        {
            case "template":
                InHead(token);
                break;

            case "body" or "html":
                if (_open.Within("body", HtmlKinds.Scope) >= 0)
                {
                    _mode = PageMode.AfterBody;
                }

                break;

            case "address" or "article" or "aside" or "blockquote" or "button" or "center" or "details" or "dir" or "div" or "dl" or "fieldset"
                or "figcaption" or "figure" or "footer" or "header" or "hgroup" or "listing" or "main" or "menu" or "nav" or "ol" or "pre" or "search"
                or "section" or "summary" or "ul":
                CloseNamed(name, HtmlKinds.Scope);
                break;

            case "applet" or "marquee" or "object":
                if (CloseNamed(name, HtmlKinds.Scope))
                {
                    EndFormattingApart();
                }

                break;

            case "form" when !InTemplate:
                var form = _form;
                _form = null;

                if (form is { Closed: false } && form.Index >= _open.Nearest(HtmlKinds.Scope))
                {
                    CloseImplied();
                    TakeOut(form);
                }

                break;

            case "form":
                CloseNamed(name, HtmlKinds.Scope);
                break;

            case "dialog":
                if (Innermost(_inline, name) is { } dialog && dialog.Holder.Index >= _open.Nearest(HtmlKinds.Scope))
                {
                    CloseThrough(dialog);
                }

                break;

            case "p":
                if (_open.Within("p", HtmlKinds.ButtonScope) < 0)
                {
                    Open("p", default);
                }

                CloseParagraph();
                break;

            case "li":
                CloseNamed(name, HtmlKinds.ListScope);
                break;

            case "dd" or "dt":
                CloseNamed(name, HtmlKinds.Scope);
                break;

            case "h1" or "h2" or "h3" or "h4" or "h5" or "h6":
            {
                var heading = -1;

                foreach (var each in (ReadOnlySpan<string>)["h1", "h2", "h3", "h4", "h5", "h6"])
                {
                    heading = Math.Max(heading, _open.Within(each, HtmlKinds.Scope));
                }

                if (heading >= 0)
                {
                    CloseTo(heading);
                }

                break;
            }

            case "a" or "b" or "big" or "code" or "em" or "font" or "i" or "nobr" or "s" or "small" or "strike" or "strong" or "tt" or "u":
                CloseFormatting(name);
                break;

            case "br":
                StartInBody(token);
                break;

            default:
                CloseOther(name);
                break;
        }
    }

    /// <summary>Closes the nearest element of <paramref name="name"/>, and all that stands inside it, unless one of <paramref name="barrier"/> stands between: whether it was closed.</summary>
    private bool CloseNamed(string name, HtmlKinds barrier)
    {
        if (_open.Within(name, barrier) is not (>= 0 and var index))
        {
            return false;
        }

        CloseTo(index);
        return true;
    }

    /// <summary>Whether a form is open, so another's start tag is none: in a template each form is its own.</summary>
    private bool FormOpen => _form is not null && !InTemplate;

    /// <summary>Opens a form: the page's own, but in a template.</summary>
    private PageHolder OpenForm(PageToken token)
    {
        var form = Open("form", token);
        _form = InTemplate ? _form : form;
        return form;
    }

    /// <summary>Takes a form off what is open: what is open inside it stays open, inside what the form stood in.</summary>
    private void TakeOut(PageHolder form)
    {
        if (form.Index == _open.Count - 1 && form.Innermost is null)
        {
            CloseHolder();
            return;
        }

        // What stands inside it and is no holder stands inside the holder it stood in from here on, in the same place.
        var outer = _open[_open.AtOrOutside(form.Index - 1)];

        Work += form.StandInside(outer);
        form.Closed = true;
        _open.TakeOut(form.Index);
    }
}
