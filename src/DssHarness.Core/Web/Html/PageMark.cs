namespace DssHarness.Core.Web.Html;

/// <summary>An element of a page as its text is told by: what a reader sees of it, and where it stands among the page's marks.</summary>
/// <param name="name">Its name, as HTML names it.</param>
/// <param name="hidden">Whether its own start tag hides it.</param>
/// <param name="foreign">Whether it is no element of HTML's of that name: an <c>svg</c>'s or a <c>math</c>'s, or one a select holds as it is written.</param>
internal sealed class PageElement(string name, bool hidden, bool foreign)
{
    /// <summary>Its name, as HTML names it.</summary>
    public string Name { get; } = name;

    /// <summary>Whether its own start tag hides it.</summary>
    public bool Hidden { get; } = hidden;

    /// <summary>Whether it is no element of HTML's of that name: an <c>svg</c>'s or a <c>math</c>'s, or one a select holds as it is written.</summary>
    public bool Foreign { get; } = foreign;

    /// <summary>Where it begins.</summary>
    public PageMark Open { get; internal set; } = null!;

    /// <summary>Where it ends: what is put into it is put before this.</summary>
    public PageMark Close { get; internal set; } = null!;

    /// <summary>
    /// Stands all it holds inside an element that hides it: that element, whose end is the mark this one ended at - so what is
    /// put before that mark is put inside it still - this one ending at a mark of its own after it.
    /// </summary>
    public PageElement HideInside()
    {
        var inside = new PageElement(string.Empty, hidden: true, foreign: false);
        inside.Open = new PageMark(inside, null);
        PageMark.Join(inside.Open, Open.After);
        PageMark.Join(Open, inside.Open);

        // The mark stays where it stands, and the same mark: whoever puts before it puts there.
        Close.Element = inside;
        inside.Close = Close;
        Close = new PageMark(this, null);
        PageMark.Join(Close, inside.Close.After);
        PageMark.Join(inside.Close, Close);
        return inside;
    }
}

/// <summary>
/// One of a page's marks, in the page's order: where an element begins, where one ends, or a run of text. A page is the
/// chain of them, so putting a mark in, and moving an element with all it holds, are the same work whatever it holds.
/// </summary>
/// <param name="element">The element that begins or ends here; null for a run of text.</param>
/// <param name="text">The run of text; null for an element's.</param>
internal sealed class PageMark(PageElement? element, string? text)
{
    /// <summary>The element that begins or ends here; null for a run of text.</summary>
    public PageElement? Element { get; internal set; } = element;

    /// <summary>The run of text; null for an element's.</summary>
    public string? Text { get; } = text;

    /// <summary>Whether its element ends here.</summary>
    public bool Closes => Element is { } held && ReferenceEquals(held.Close, this);

    /// <summary>The mark before it.</summary>
    public PageMark? Before { get; private set; }

    /// <summary>The mark after it.</summary>
    public PageMark? After { get; private set; }

    /// <summary>Puts <paramref name="after"/> right after <paramref name="before"/>.</summary>
    public static void Join(PageMark? before, PageMark? after)
    {
        before?.After = after;
        after?.Before = before;
    }

    /// <summary>Puts this mark right before <paramref name="place"/>.</summary>
    public void PutBefore(PageMark place) => Move(this, this, place);

    /// <summary>Takes the marks from <paramref name="first"/> to <paramref name="last"/> from where they stand, and puts them right before <paramref name="place"/>, none of them.</summary>
    public static void Move(PageMark first, PageMark last, PageMark place)
    {
        if (ReferenceEquals(last.After, place))
        {
            return;
        }

        Join(first.Before, last.After);
        Join(place.Before, first);
        Join(last, place);
    }
}
