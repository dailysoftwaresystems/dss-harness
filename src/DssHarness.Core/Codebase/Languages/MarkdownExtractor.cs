using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using DssHarness.Core.Text;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// Markdown's outline: each heading - written with <c>#</c> marks, or underlined with <c>=</c> or <c>-</c> - is a
/// <c>section</c> holding its lines up to the next heading of its level or above, inside the section of the nearest
/// heading above it of a higher level, so one section can be served alone. A heading inside a fenced block is code, and
/// no heading. And its links: each file of the tree it refers to an import of it, and each folder every file in it
/// (<see cref="MarkdownLinks"/>).
/// </summary>
public sealed class MarkdownExtractor : ICodeGraphExtractor
{
    /// <inheritdoc/>
    public string Language => "markdown";

    /// <inheritdoc/>
    public bool Documents => true;

    /// <inheritdoc/>
    public int Version => 4;

    /// <inheritdoc/>
    public CodeGraphClaims Claims { get; } = CodeGraphClaims.OfExtensions(".md");

    /// <inheritdoc/>
    public bool Outlines => true;

    /// <inheritdoc/>
    public bool LinksAlone => true;

    /// <inheritdoc/>
    public CodeGraphExtractorHelp Help { get; } = new(
        "Markdown (.md): each heading, marked with # or underlined, as a section holding its lines up to the next heading of its level or above; and what it links by CommonMark's rules - an inline link's and an image's destination, in angle brackets or with parentheses that balance to any depth, each link reference definition's, used or not, and the files the HTML in it names by an attribute, as an HTML page does - each an import of the file it names on the line the link begins on - a link alone, which no reader of the document's text follows, so a change of the file it names reaches none of them - or, where that is a folder, a read of every file in it: a destination beside the document's own folder, or from the tree's root where a / begins it, its query and fragment taken off, its escapes, character references and percent-escapes read, and one with a scheme or that begins with // none; nothing in a code span, a fenced block, indented code or an HTML comment is a link",
        [
            ("fenced-headings", "a heading inside a fenced block, which is code"),
            ("html-headings", "a heading written in HTML (<h1>)"),
            ("front-matter", "what a document's front matter holds - an image, a list of related pages - which is data its site generator reads by rules of its own: no link"),
            ("generated-links", "what a site generator or a wiki makes of text CommonMark gives no meaning: a wiki link ([[Page]]), an include or a snippet (--8<--, {{#include}}, {% include %}, <!--@include-->, <<<), a shortcode's or a tag's argument, a destination with a size after it, and text its extensions indent under an admonition, a tab or a footnote, which CommonMark reads as code"),
            ("generated-addresses", "an address only a site generator's output has: a page's without its file's extension, and one that begins with / and means the site's own folder, whose files stand elsewhere in the tree (/img/x.png, kept in static/) - looked for as written, from the tree's root"),
            ("table-cells", "where a table's cell ends: a row is read as one text, so a backtick or a bracket one cell leaves open may pair with another cell's"),
        ]);

    /// <inheritdoc/>
    public FileExtract Extract(CodeFileInput input)
    {
        ArgumentNullException.ThrowIfNull(input);

        var lines = input.Lines;
        var links = new FileLinks(input.Path, lines.Count, treeRoot: true);
        var headings = Headings(lines, new MarkdownLinks(links));
        var nodes = new List<ExtractNode>();
        var open = new List<(int Level, QualifiedName Id, QualifiedName Path)>();
        var ids = new ExtractIds();

        // What each name of the file's begins with, held once for them all.
        var qualified = $"{input.Path}#";
        var identified = $"{Language}:{qualified}";

        for (var at = 0; at < headings.Count; at++)
        {
            var (start, level, title, signature) = headings[at];

            // A section runs to the line before the next heading of its level or above, or to the file's end.
            var next = headings.Skip(at + 1).FirstOrDefault(later => later.Level <= level);
            var end = next.Start > 0 ? next.Start - 1 : lines.Count;

            while (open.Count > 0 && open[^1].Level >= level)
            {
                open.RemoveAt(open.Count - 1);
            }

            // Each title under those of the sections it is in, which hold it: a title is written once, whatever is inside its
            // section.
            var path = open.Count > 0 ? open[^1].Path.Under(title, "/") : QualifiedName.Of(title);
            // Two headings of one path in one file - two "Usage" under one parent - are told apart by their order.
            var id = ids.Next(path.Prepend(identified));

            nodes.Add(new ExtractNode(id, CodeNodeKinds.Section, title, path.Prepend(qualified), start, end, ExtractText.Signature(signature))
            {
                SubKind = $"h{level.ToString(CultureInfo.InvariantCulture)}",
                Parent = open.Count > 0 ? open[^1].Id : null,
                BodyStart = Math.Min(end, start + (start < end && IsUnderline(lines[start]) ? 2 : 1)),
                Summary = SummaryOf(lines, start, end),
            });
            open.Add((level, id, path));
        }

        return new FileExtract(nodes) { Imports = links.Imports, Paths = links.Paths };
    }

    /// <summary>
    /// Every heading of <paramref name="lines"/>, outside fenced blocks: the line it begins on, from 1, its level, its
    /// title, whole (<see cref="ExtractText.Whole"/>), and its header as written - each line passed to
    /// <paramref name="links"/> as it is read, so the document is read once for both.
    /// </summary>
    private static List<(int Start, int Level, string Title, string Signature)> Headings(IReadOnlyList<string> lines, MarkdownLinks links)
    {
        var headings = new List<(int, int, string, string)>();
        string? fence = null;
        var start = FrontMatterEnd(lines);
        var underlined = -1;

        for (var at = start; at < lines.Count; at++)
        {
            var line = lines[at];

            links.Line(line, at + 1);

            if (FenceOf(line) is { } opened)
            {
                var marks = opened.Groups["marks"].Value;

                if (fence is null)
                {
                    fence = marks;
                    continue;
                }

                if (marks[0] == fence[0] && marks.Length >= fence.Length && opened.Groups["info"].Value.Trim().Length == 0)
                {
                    fence = null;
                }

                continue;
            }

            if (fence is not null)
            {
                continue;
            }

            if (Atx.Match(line) is { Success: true } atx)
            {
                var title = Closing.Replace(atx.Groups["title"].Value, string.Empty).Trim();
                headings.Add((at + 1, atx.Groups["marks"].Value.Length, title.Length > 0 ? ExtractText.Whole(title) : "(untitled)", line.Trim()));
                continue;
            }

            // An underline made a heading of the line above it; a rule right under it is a rule, never a heading of it.
            if (at > start && IsUnderline(line) && IsSetextTitle(lines[at - 1]) && underlined != at - 1)
            {
                headings.Add((at, line.TrimStart()[0] == '=' ? 1 : 2, ExtractText.Whole(lines[at - 1].Trim()), lines[at - 1].Trim()));
                underlined = at;
            }
        }

        links.End();
        return headings;
    }

    /// <summary>
    /// Where the document begins after its front matter - a first line <c>---</c> and the lines up to the next <c>---</c>
    /// or <c>...</c>, which are data and no text - as an index of <paramref name="lines"/>: 0 where it has none.
    /// </summary>
    private static int FrontMatterEnd(IReadOnlyList<string> lines)
    {
        if (lines[0].TrimEnd() != "---")
        {
            return 0;
        }

        for (var at = 1; at < lines.Count; at++)
        {
            if (lines[at].TrimEnd() is "---" or "...")
            {
                return at + 1;
            }
        }

        return 0;
    }

    /// <summary>
    /// The first sentence of a section's first paragraph of text: its lines up to a blank line, a heading, a fence or a
    /// rule, on one line - whole, however many lines the sentence runs over; none where the section opens with no text.
    /// </summary>
    private static string? SummaryOf(IReadOnlyList<string> lines, int start, int end)
    {
        var paragraph = new StringBuilder();

        for (var line = start + 1; line <= end; line++)
        {
            var text = lines[line - 1].Trim();

            // Blank lines and rules before the text are no text of it.
            if (paragraph.Length == 0 && (text.Length == 0 || IsUnderline(text) || Rule.IsMatch(text)))
            {
                continue;
            }

            // What follows is a heading of its own, or code, or a rule, or the paragraph's end: the section's text, if any,
            // is before it.
            if (text.Length == 0 || Rule.IsMatch(text) || Atx.IsMatch(text) || FenceOf(text) is not null || (line < end && IsUnderline(lines[line]) && IsSetextTitle(lines[line - 1])))
            {
                break;
            }

            paragraph.Append(text).Append(' ');
        }

        return paragraph.Length > 0 ? ExtractText.Summary(ExtractText.Flat(paragraph.ToString())) : null;
    }

    private static bool IsUnderline(string line) => Underline.IsMatch(line);

    /// <summary>
    /// Whether an underline below <paramref name="line"/> makes a heading of it: it is a paragraph's text and no heading
    /// itself - a list item, a quote, a table's row, a rule, a fence or indented code under a rule is no heading.
    /// </summary>
    private static bool IsSetextTitle(string line)
        => line.Trim().Length > 0 && !Atx.IsMatch(line) && FenceOf(line) is null && !line.StartsWith("    ", StringComparison.Ordinal) && !NoParagraph.IsMatch(line) && !Rule.IsMatch(line);

    /// <summary>
    /// <paramref name="line"/> read as a fence's line - its marks and its info string - or <see langword="null"/> where it
    /// is none: a backtick fence's info string holds no backtick, and such a line is text with code spans in it.
    /// </summary>
    private static Match? FenceOf(string line)
        => Fence.Match(line) is { Success: true } fence && !(fence.Groups["marks"].Value[0] == '`' && fence.Groups["info"].Value.Contains('`', StringComparison.Ordinal))
            ? fence
            : null;

    private static readonly Regex Atx = LinearRegex.Compile(@"^ {0,3}(?<marks>#{1,6})(?:[ \t]+(?<title>.*))?$");

    private static readonly Regex Closing = LinearRegex.Compile(@"[ \t]+#+[ \t]*$|^#+[ \t]*$");

    private static readonly Regex Underline = LinearRegex.Compile(@"^ {0,3}(?:=+|-+)[ \t]*$");

    private static readonly Regex Fence = LinearRegex.Compile(@"^ {0,3}(?<marks>`{3,}|~{3,})(?<info>.*)$");

    /// <summary>A rule: three or more of one of <c>-</c>, <c>*</c> or <c>_</c>, spaces between them allowed.</summary>
    private static readonly Regex Rule = LinearRegex.Compile(@"^ {0,3}(?:-(?:[ \t]*-){2,}|\*(?:[ \t]*\*){2,}|_(?:[ \t]*_){2,})[ \t]*$");

    /// <summary>A line that opens no paragraph: a list item, a quote, a table's row.</summary>
    private static readonly Regex NoParagraph = LinearRegex.Compile(@"^ {0,3}(?:[-*+](?:[ \t]|$)|\d{1,9}[.)](?:[ \t]|$)|>|\|)");
}
