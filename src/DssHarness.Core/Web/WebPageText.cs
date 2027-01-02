using System.Text;
using DssHarness.Core.Web.Html;

namespace DssHarness.Core.Web;

/// <summary>
/// A page's HTML reduced to the text a reader of it sees: its title, then its body's text, a block a line of its own, a
/// preformatted block as it stands, what no reader sees - scripts, styles, templates, what is hidden - left out, nothing
/// of it run. Its markup is read by AngleSharp's tokenizer and stood as a browser stands it, malformed markup included, by
/// <see cref="PageTree"/>, in work linear in the page however deep it nests or whatever it leaves open; nothing it names is
/// fetched.
/// </summary>
public static class WebPageText
{
    /// <summary>The elements whose content no reader of a page sees as its text.</summary>
    private static readonly HashSet<string> Unseen = new(
        ["script", "style", "noscript", "template", "svg", "canvas", "iframe", "object", "embed", "head"],
        StringComparer.OrdinalIgnoreCase);

    /// <summary>How many of a page's marks are walked between two looks at the reading's token.</summary>
    private const int MarksBetweenLooks = 1024;

    /// <summary>The headings of a page.</summary>
    private static readonly HashSet<string> Headings = new(["h1", "h2", "h3", "h4", "h5", "h6"], StringComparer.OrdinalIgnoreCase);

    /// <summary>The elements that stand as blocks: each begins a line of its own.</summary>
    private static readonly HashSet<string> Blocks = new(
        ["address", "article", "aside", "blockquote", "br", "dd", "details", "div", "dl", "dt", "fieldset", "figcaption", "figure",
         "footer", "form", "h1", "h2", "h3", "h4", "h5", "h6", "header", "hr", "li", "main", "nav", "ol", "p", "section",
         "summary", "table", "tbody", "tfoot", "thead", "tr", "ul"],
        StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Whether an element of <paramref name="name"/> says anything of a page's text by itself: one whose content no reader
    /// sees, a block, a cell, a heading, a preformatted block or a title.
    /// </summary>
    internal static bool Tells(string name) => Unseen.Contains(name) || Blocks.Contains(name) || name is "td" or "th" or "pre" or "title";

    /// <summary>
    /// The text of the page <paramref name="html"/> holds: its title on the first line where it has one, then its text.
    /// Its reading is stopped by <paramref name="cancellationToken"/>.
    /// </summary>
    /// <param name="html">The page's markup, decoded.</param>
    /// <param name="cancellationToken">Stops the reading.</param>
    public static Task<string> OfAsync(string html, CancellationToken cancellationToken)
        => ReadAsync(html, page => Of(page, cancellationToken), cancellationToken);

    /// <summary>The text of <paramref name="page"/>, as <see cref="OfAsync"/> gives it; its walk stopped by <paramref name="cancellationToken"/>.</summary>
    internal static string Of(PageTree page, CancellationToken cancellationToken)
    {
        using var text = new StringWriter();
        Write(page, text, cancellationToken);
        return text.ToString();
    }

    /// <summary>
    /// What <paramref name="told"/> tells of the page <paramref name="html"/> holds; a stop, or a failure, the task's. Read on
    /// a thread of the pool's, for reading waits on nothing: whoever waits for a long page is told so meanwhile.
    /// </summary>
    private static Task<T> ReadAsync<T>(string html, Func<PageTree, T> told, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(html);

        return Task.Run(() => told(PageTree.Read(html, cancellationToken)), cancellationToken);
    }

    /// <summary>
    /// Writes the text of <paramref name="html"/> - as <see cref="OfAsync"/> gives it - into <paramref name="into"/>, a line
    /// at a time, never as one text: what a page an agent fetches is kept in as it is read. Its reading is stopped by
    /// <paramref name="cancellationToken"/>.
    /// </summary>
    /// <param name="html">The page's markup, decoded.</param>
    /// <param name="into">Where its text is written.</param>
    /// <param name="cancellationToken">Stops the reading.</param>
    /// <returns>How many characters were written.</returns>
    public static Task<long> WriteAsync(string html, TextWriter into, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(into);

        return ReadAsync(html, page => Write(page, into, cancellationToken), cancellationToken);
    }

    /// <summary>
    /// Writes the text of <paramref name="page"/>: its title on the first line where it has one, a blank line, then its
    /// body's text, a block a line, each line written as it is made. How many characters were written.
    /// </summary>
    private static long Write(PageTree page, TextWriter into, CancellationToken cancellationToken)
    {
        var title = Collapsed(TitleOf(page, cancellationToken));
        var written = 0L;

        if (title.Length > 0)
        {
            into.Write(title);
            into.Write("\n\n");
            written += title.Length + 2;
        }

        var first = true;

        foreach (var line in BodyLines(page, null, cancellationToken))
        {
            if (!first)
            {
                into.Write('\n');
                written++;
            }

            into.Write(line);
            written += line.Length;
            first = false;
        }

        return written;
    }

    /// <summary>
    /// The parts of the page <paramref name="html"/> holds that the harness's index of a site keeps: its title, the text a
    /// reader sees of each heading - one inside another a part of the outer's - and its body's text as
    /// <see cref="OfAsync"/> gives it, the headings and the text told by one walk of it.
    /// </summary>
    /// <param name="html">The page's markup, decoded.</param>
    /// <param name="cancellationToken">Stops the reading.</param>
    public static Task<WebPageParts> PartsAsync(string html, CancellationToken cancellationToken)
        => ReadAsync(html, page =>
        {
            var headings = new List<string>();
            var text = BodyText(page, headings, cancellationToken);

            return new WebPageParts(Collapsed(TitleOf(page, cancellationToken)), headings, text);
        }, cancellationToken);

    /// <summary>
    /// A field that is markup - an excerpt's highlights, an entity, an element of its author's own - reduced to the text a
    /// reader of it sees, on one line, read whole however long it is. Whether a field is markup is its source's word, never
    /// guessed: plain text that names an element, as <c>the &lt;canvas&gt; tag</c> does, is text (<see cref="OfText"/>).
    /// </summary>
    /// <param name="field">The field as the source answered it.</param>
    public static string OfMarkup(string field)
    {
        ArgumentNullException.ThrowIfNull(field);

        if (field.IndexOfAny(['<', '&']) < 0)
        {
            return Collapsed(field);
        }

        var page = PageTree.Read($"<body>{field}</body>", CancellationToken.None);

        // On one line: a preformatted block's own breaks among them.
        return string.Join(" ", BodyText(page, null, CancellationToken.None).Split('\n'));
    }

    /// <summary>
    /// A field that is text, never markup - an index's own text, a feed's text construct, a JSON source's field where it
    /// does not say it is markup - read whole, its blanks made single, a '&lt;' or an '&amp;' in it as it stands.
    /// </summary>
    /// <param name="field">The field.</param>
    public static string OfText(string field)
    {
        ArgumentNullException.ThrowIfNull(field);
        return Collapsed(field);
    }

    /// <summary>
    /// The text of <paramref name="page"/>'s body, a block a line - each line that says anything, in the page's order -
    /// as <see cref="Of"/> gives it after the title; each heading's text added to <paramref name="headings"/>, where it is
    /// given.
    /// </summary>
    private static IEnumerable<string> BodyLines(PageTree page, List<string>? headings, CancellationToken cancellationToken)
    {
        var pieces = new List<Piece> { new(new StringBuilder(), Preformatted: false) };

        if (page.Body is { } body)
        {
            Write(body, pieces, headings, cancellationToken);
        }

        return pieces.Select(piece => piece.Preformatted ? piece.Text.ToString().Trim('\n', '\r') : Collapsed(piece.Text.ToString()))
            .Where(line => line.Length > 0);
    }

    /// <summary>The text of <paramref name="page"/>'s body, a block a line, as <see cref="BodyLines"/> gives it, joined.</summary>
    private static string BodyText(PageTree page, List<string>? headings, CancellationToken cancellationToken)
        => string.Join("\n", BodyLines(page, headings, cancellationToken));

    /// <summary>
    /// The text of the page's title, its first <c>title</c> of HTML's in the page's order - none a template holds, which is no
    /// part of the page; empty where it has none.
    /// </summary>
    private static string TitleOf(PageTree page, CancellationToken cancellationToken)
    {
        var templates = 0;
        StringBuilder? title = null;

        foreach (var mark in Marks(page.First, null, cancellationToken))
        {
            if (mark.Text is { } text)
            {
                title?.Append(text);
            }
            else if (mark.Element is { Foreign: false, Name: "template" })
            {
                templates += mark.Closes ? -1 : 1;
            }
            else if (templates == 0 && mark.Element is { Foreign: false, Name: "title" })
            {
                if (mark.Closes)
                {
                    break;
                }

                title = new StringBuilder();
            }
        }

        return title?.ToString() ?? string.Empty;
    }

    /// <summary>The marks from <paramref name="first"/> on, to the one before <paramref name="end"/>, or to the last; the token looked at as they go.</summary>
    private static IEnumerable<PageMark> Marks(PageMark first, PageMark? end, CancellationToken cancellationToken)
    {
        var walked = 0;

        for (var mark = first; mark is not null && !ReferenceEquals(mark, end); mark = mark.After)
        {
            Work.Step();

            if (++walked % MarksBetweenLooks == 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
            }

            yield return mark;
        }
    }

    /// <summary>
    /// Writes the text <paramref name="body"/> holds into <paramref name="pieces"/>: a block a piece of its own, a
    /// preformatted block one as it stands, its own markup's text joined as it comes; what no reader sees passed by whole.
    /// Its marks are walked once, in the page's order. Each outermost heading's text a reader sees is added to
    /// <paramref name="headings"/>, where it is given.
    /// </summary>
    private static void Write(PageElement body, List<Piece> pieces, List<string>? headings, CancellationToken cancellationToken)
    {
        // How many elements no reader sees the walk is inside: there, nothing is said.
        var unread = 0;

        // How many preformatted blocks the walk is inside: there, every text is the block's as it stands.
        var preformatted = 0;

        // The text of the outermost heading the walk is inside, and how many headings it is inside.
        StringBuilder? heading = null;
        var inHeadings = 0;

        foreach (var mark in Marks(body.Open.After!, body.Close, cancellationToken))
        {
            if (mark.Text is { } text)
            {
                if (unread == 0)
                {
                    pieces[^1].Text.Append(text);
                    heading?.Append(text);
                }

                continue;
            }

            var element = mark.Element!;
            var closes = mark.Closes;

            if (element.Hidden || Unseen.Contains(element.Name))
            {
                unread += closes ? -1 : 1;
                continue;
            }

            if (unread > 0)
            {
                continue;
            }

            var pre = element.Name == "pre";
            var block = Blocks.Contains(element.Name);
            var cell = element.Name is "td" or "th";

            // A reader sees a break between blocks and between cells: a heading's words are kept apart there too.
            if (heading is not null && (block || cell))
            {
                heading.Append(' ');
            }

            if (closes && heading is not null && Headings.Contains(element.Name) && --inHeadings == 0)
            {
                if (Collapsed(heading.ToString()) is { Length: > 0 } said)
                {
                    headings!.Add(said);
                }

                heading = null;
            }

            if (pre)
            {
                // The outermost alone begins a piece and ends one; what is inside it adds nothing but its text.
                if (closes ? --preformatted == 0 : preformatted++ == 0)
                {
                    pieces.Add(new Piece(new StringBuilder(), Preformatted: !closes));
                }
            }
            else if (preformatted == 0 && block)
            {
                pieces.Add(new Piece(new StringBuilder(), Preformatted: false));
            }
            else if (preformatted == 0 && cell && closes)
            {
                pieces[^1].Text.Append('\t');
            }

            if (!closes && headings is not null && Headings.Contains(element.Name) && inHeadings++ == 0)
            {
                heading = new StringBuilder();
            }
        }
    }

    /// <summary>A line with its runs of white space made one space, trimmed.</summary>
    private static string Collapsed(string line)
    {
        var builder = new StringBuilder(line.Length);
        var space = false;

        foreach (var character in line)
        {
            if (char.IsWhiteSpace(character))
            {
                space = builder.Length > 0;
                continue;
            }

            if (space)
            {
                builder.Append(' ');
                space = false;
            }

            builder.Append(character);
        }

        return builder.ToString();
    }

    /// <summary>A piece of a page's text: a line of flowing text, or a preformatted block kept as it stands.</summary>
    private sealed record Piece(StringBuilder Text, bool Preformatted);
}

/// <summary>What the harness's index of a site keeps of one page.</summary>
/// <param name="Title">Its title; empty where it has none.</param>
/// <param name="Headings">The text of each heading a reader sees, in the page's order.</param>
/// <param name="Text">Its body's text, a block a line.</param>
public sealed record WebPageParts(string Title, IReadOnlyList<string> Headings, string Text);
