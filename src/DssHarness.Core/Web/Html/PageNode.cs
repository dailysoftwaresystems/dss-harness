using AngleSharp.Html.Parser.Tokens;

namespace DssHarness.Core.Web.Html;

/// <summary>Something open as a page is read: an element, or a stretch of formatting.</summary>
/// <param name="name">Its name; empty for a stretch.</param>
internal abstract class PageNode(string name)
{
    /// <summary>Its name, as HTML names it; empty for a stretch of formatting.</summary>
    public string Name { get; } = name;

    /// <summary>Its marks; null where it says nothing of the page's text, which stands as if it were not there.</summary>
    public PageElement? Element { get; set; }

    /// <summary>The run of an <c>svg</c>'s or a <c>math</c>'s elements it is one of; null for an element of HTML's.</summary>
    public PageForeign? Foreign { get; init; }

    /// <summary>Whether it is open no more.</summary>
    public bool Closed { get; set; }

    /// <summary>The mark before which what is put into it is put.</summary>
    public abstract PageMark End { get; }
}

/// <summary>Elements of an <c>svg</c> or a <c>math</c>, each open right inside the one before it.</summary>
/// <param name="kind">Which: <c>svg</c> or <c>math</c>.</param>
internal sealed class PageForeign(string kind)
{
    /// <summary>Which: <c>svg</c> or <c>math</c>.</summary>
    public string Kind { get; } = kind;
}

/// <summary>
/// One of HTML's special elements, open: what an end tag of another name never closes on its way. What else is open stands
/// inside the innermost of them (<see cref="Innermost"/>), and is asked for there alone.
/// </summary>
internal sealed class PageHolder : PageNode
{
    /// <summary>An element of <paramref name="name"/> whose marks are <paramref name="element"/>.</summary>
    public PageHolder(string name, PageElement element) : base(name) => Element = element;

    private readonly LinkedList<PageNode> _inside = new();
    private int _choices;

    /// <summary>What is open inside it and no holder, the innermost of it: an element (<see cref="PageInline"/>) or a stretch of formatting (<see cref="PageStretch"/>); null where nothing is.</summary>
    public PageNode? Innermost => _inside.Last?.Value;

    /// <summary>What <see cref="Innermost"/> stands right inside; null where it stands right inside the holder.</summary>
    public PageNode? AroundInnermost => _inside.Last?.Previous?.Value;

    /// <summary>Whether all that is open inside it are a select's options and their groups: what a select's end tag closes over.</summary>
    public bool HoldsChoicesAlone => _choices == _inside.Count;

    /// <summary>Opens <paramref name="node"/> inside all that is open inside it.</summary>
    public void Add(PageNode node)
    {
        _inside.AddLast(node);
        _choices += Chooses(node) ? 1 : 0;
    }

    /// <summary>Opens <paramref name="node"/> around all that is open inside it.</summary>
    public void AddAround(PageNode node)
    {
        _inside.AddFirst(node);
        _choices += Chooses(node) ? 1 : 0;
    }

    /// <summary>Closes the innermost of what is open inside it: what it was.</summary>
    public PageNode CloseInnermost()
    {
        var last = _inside.Last!.Value;
        _inside.RemoveLast();
        _choices -= Chooses(last) ? 1 : 0;
        last.Closed = true;
        return last;
    }

    /// <summary>Stands all that is open inside it inside <paramref name="outer"/>, in the same order: how many there were.</summary>
    public int StandInside(PageHolder outer)
    {
        ArgumentNullException.ThrowIfNull(outer);

        var moved = _inside.Count;

        foreach (var node in _inside)
        {
            outer.Add(node);

            if (node is PageInline inline)
            {
                inline.Holder = outer;
            }
        }

        _inside.Clear();
        _choices = 0;
        return moved;
    }

    private static bool Chooses(PageNode node) => node is PageInline { Foreign: null, Name: "option" or "optgroup" };

    /// <summary>Its place among the open ones.</summary>
    public int Index { get; set; }

    /// <summary>The first place formatting open inside it, or inside what it holds, has.</summary>
    public long FirstFormat { get; set; }

    /// <summary>How an element of an <c>svg</c> or a <c>math</c> that holds HTML again takes it.</summary>
    public PageHtmlInside HtmlInside { get; init; }

    /// <inheritdoc/>
    public override PageMark End => Element!.Close;
}

/// <summary>What an element of an <c>svg</c> or a <c>math</c> takes as HTML inside itself.</summary>
internal enum PageHtmlInside
{
    /// <summary>Nothing.</summary>
    None,

    /// <summary>Its text, and every tag but <c>mglyph</c> and <c>malignmark</c>: a <c>math</c>'s <c>mi</c>, <c>mtext</c> and the like.</summary>
    Text,

    /// <summary>An <c>svg</c> alone: an <c>annotation-xml</c>.</summary>
    Svg,

    /// <summary>Everything: a <c>foreignObject</c>, an <c>annotation-xml</c> that says it holds HTML.</summary>
    All,
}

/// <summary>An element open that is no holder: an ordinary one, or one of an <c>svg</c>'s or a <c>math</c>'s.</summary>
/// <param name="name">Its name.</param>
/// <param name="holder">The holder it stands inside.</param>
/// <param name="place">The mark before which what is put into it is put where it has no marks of its own.</param>
internal sealed class PageInline(string name, PageHolder holder, PageMark place) : PageNode(name)
{
    /// <summary>The holder it stands inside.</summary>
    public PageHolder Holder { get; set; } = holder;

    /// <inheritdoc/>
    public override PageMark End => Element?.Close ?? place;
}

/// <summary>Formatting open together, one inside the next: a stretch of the list (<see cref="PageFormatting"/>), told by its two ends alone.</summary>
/// <param name="formatting">The list it is a stretch of.</param>
/// <param name="place">The mark before which what is put into it is put where none of it hides.</param>
/// <param name="from">The first's place.</param>
/// <param name="to">The last's.</param>
internal sealed class PageStretch(PageFormatting formatting, PageMark place, long from, long to) : PageNode(string.Empty)
{
    /// <summary>The list it is a stretch of.</summary>
    public PageFormatting Formatting { get; } = formatting;

    /// <summary>The first's place.</summary>
    public long From { get; } = from;

    /// <summary>The last's place.</summary>
    public long To { get; set; } = to;

    /// <summary>The place of the first that hides what it holds, from which on its marks stand around it; null where none does.</summary>
    public long? Hidden { get; set; }

    /// <inheritdoc/>
    public override PageMark End => Hidden <= To ? Element!.Close : place;
}

/// <summary>What a token is.</summary>
internal enum PageTokenKind
{
    /// <summary>A run of text.</summary>
    Text,

    /// <summary>A start tag.</summary>
    Start,

    /// <summary>An end tag.</summary>
    End,
}

/// <summary>A token as the tree takes it.</summary>
/// <param name="Kind">What it is.</param>
/// <param name="Name">The tag's name; empty for text.</param>
/// <param name="Data">The text; empty for a tag.</param>
/// <param name="Tag">The start tag itself; null for any other.</param>
internal readonly record struct PageToken(PageTokenKind Kind, string Name, string Data, HtmlTagToken? Tag)
{
    /// <summary>Whether it is a start tag that hides its element from every reader.</summary>
    public bool Hides => Tag is { } tag
        && tag.Attributes.Any(attribute => attribute.Name == "hidden" || (attribute.Name == "aria-hidden" && attribute.Value == "true"));

    /// <summary>The start tag with its attributes in the order of their names: two that say the same are the same.</summary>
    public string AsWritten => Tag is { Attributes.Count: > 0 } tag
        ? string.Join('\0', tag.Attributes.Select(attribute => $"{attribute.Name}\0{attribute.Value}").Order(StringComparer.Ordinal).Prepend(Name))
        : Name;

    /// <summary>The value of the start tag's attribute <paramref name="name"/>; null where it writes none.</summary>
    public string? Attribute(string name) => Tag?.Attributes.Where(attribute => attribute.Name == name).Select(attribute => attribute.Value).FirstOrDefault();
}
