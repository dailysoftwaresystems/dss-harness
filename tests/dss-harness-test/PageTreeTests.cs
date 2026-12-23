using System.Text;
using AngleSharp.Dom;
using AngleSharp.Html.Parser;
using DssHarness.Core.Web;
using DssHarness.Core.Web.Html;

namespace DssHarness.Tests;

/// <summary>
/// A page's elements stood as a browser stands them, in work linear in the page: what is told of a page is what AngleSharp's
/// own document of it tells, whatever tags are crossed, left open or written where none stands, and no markup makes the
/// reading cost more than a page as long.
/// </summary>
public sealed class PageTreeTests
{
    /// <summary>What a page is made of at random: each tag that closes, opens again or moves another, and the text between them.</summary>
    private static readonly string[] Words =
    [
        "<p>", "</p>", "<div>", "</div>", "<b>", "</b>", "<i>", "</i>", "<a>", "</a>", "<nobr>", "</nobr>", "<span>", "</span>",
        "<b hidden>", "<span hidden>", "<i aria-hidden=true>", "<p hidden>", "<div hidden>", "<ul>", "</ul>", "<li>", "</li>", "<dl>", "</dl>",
        "<dd>", "<dt>", "</dd>", "<h1>", "</h1>", "<h2>", "</h2>", "<pre>", "</pre>", "<pre>\n5", "<table>", "</table>", "<tr>", "</tr>", "<td>", "</td>",
        "<th>", "<tbody>", "</tbody>", "<thead>", "<caption>", "</caption>", "<colgroup>", "<col>", "<form>", "</form>", "<button>", "</button>",
        "<select>", "</select>", "<option>", "</option>", "<optgroup>", "</optgroup>", "<br>", "</br>", "<hr>", "<ruby>", "</ruby>", "<rt>", "<rp hidden>", "<rtc>",
        "<svg>", "</svg>", "<math>", "</math>", "<mi>", "</mi>", "<g>", "</g>", "<foreignObject>", "</foreignObject>", "<desc>", "<title>t</title>", "<template>",
        "</template>", "<script>s</script>", "<style>c</style>", "<textarea>\nq</textarea>", "<object>", "</object>", "<marquee>", "</marquee>",
        "<noscript>", "</noscript>", "<center>", "</center>", "<address>", "</address>", "<input>", "<input type=hidden>", "<iframe>f</iframe>",
        "<body>", "</body>", "</html>", "<head>", "</head>", "<html>", "<frameset>", "</frameset>", "<noframes>n</noframes>", "<xmp>m</xmp>", "<custom-one>", "</custom-one>",
        "<dialog>", "<dialog hidden>", "</dialog>", "<plaintext>", "<tfoot>", "</tfoot>", "<annotation-xml>", "<annotation-xml encoding=text/html>",
        "</annotation-xml>", "<font>", "<font color=red>", "<font face=f>", "<font size=1>", "</font>",
        " ", "\n6", "1", "2 ", " 3", "4&amp;", "<!-- c -->",
    ];

    /// <summary>The words of one element together, its start tags and its end tag; each run of text by itself.</summary>
    private static readonly string[][] Elements =
        [.. Words.GroupBy(word => word[0] == '<' ? word.Trim('<', '/').Split('>', ' ', '\n')[0] : word, StringComparer.Ordinal).Select(words => words.ToArray())];

    /// <summary>
    /// A page of any markup is told as AngleSharp's own document of it tells it: its title, its headings and its text, in the
    /// same order, hidden where it hides.
    /// </summary>
    [Theory]
    [InlineData("")]
    [InlineData("<!DOCTYPE html>")]
    public async Task APageOfAnyMarkup_IsToldAsItsDocumentTellsIt(string doctype)
    {
        var random = new Random(19);
        var wrong = new List<string>();

        for (var page = 0; page < 30_000 && wrong.Count < 40; page++)
        {
            // Pages of a few elements cross them more often than pages of every kind, and one whose start tag is drawn is closed as often.
            var kinds = Enumerable.Range(0, random.Next(2, 7)).SelectMany(_ => Elements[random.Next(Elements.Length)]).Append("5").ToArray();
            var words = Enumerable.Range(0, random.Next(2, random.Next(4, 60))).Select(_ => kinds[random.Next(kinds.Length)]).ToList();

            if (await DifferenceAsync(doctype + string.Concat(words)) is null)
            {
                continue;
            }

            // Said by the least of it that is still told otherwise.
            for (var at = words.Count - 1; at >= 0; at--)
            {
                var word = words[at];
                words.RemoveAt(at);

                if (await DifferenceAsync(doctype + string.Concat(words)) is null)
                {
                    words.Insert(at, word);
                }
            }

            wrong.Add((await DifferenceAsync(doctype + string.Concat(words)))!);
        }

        Assert.True(wrong.Count == 0, string.Join('\n', wrong));

        static async Task<string?> DifferenceAsync(string html)
        {
            if (StandsOtherwise(html))
            {
                return null;
            }

            // AngleSharp reads what comes right after a pre with the pre's own place still in force, so in a table it stands a
            // cell before the table it is in, as no browser does: a comment, which stands nowhere, is given it to read there.
            // And no line feed here stands alone after a pre: AngleSharp opens formatting again for one, though it is no text.
            // Past a plaintext, which ends with the page, a comment is text.
            var plain = html.IndexOf("<plaintext>", StringComparison.Ordinal) is >= 0 and var at ? at : html.Length;
            var asGiven = html[..plain].Replace("<pre><", "<pre><!----><", StringComparison.Ordinal) + html[plain..];
            var document = await new HtmlParser(new HtmlParserOptions { MaximumDepth = int.MaxValue, IsScripting = true }).ParseDocumentAsync(asGiven, TestContext.Current.CancellationToken);
            var told = await WebPageText.PartsAsync(html, TestContext.Current.CancellationToken);
            var asDocument = OfDocument(document);

            return told.Title == asDocument.Title && told.Text == asDocument.Text && told.Headings.SequenceEqual(asDocument.Headings)
                ? null
                : $"{html.ReplaceLineEndings("\\n")}\n   told {told.Title}|{told.Text}|{string.Join(',', told.Headings)}\n   doc  {asDocument.Title}|{asDocument.Text}|{string.Join(',', asDocument.Headings)}".ReplaceLineEndings("\n");
        }
    }

    /// <summary>
    /// Whether <paramref name="html"/> may be one AngleSharp stands as no browser does: what such a page tells is held by rows
    /// of its own.
    /// </summary>
    private static bool StandsOtherwise(string html)
    {
        bool Holds(string word) => html.Contains(word, StringComparison.Ordinal);

        // A form a template holds is the page's own to AngleSharp, so the next is none; a template lets a frameset take the body's
        // place; and an end tag of a template's that ends none begins the body, a title after it the body's.
        return (Holds("<template>") && (Holds("<form>") || Holds("<frameset>")))
            || (Holds("</template>") && (Holds("<title>") || Holds("<frameset>")))
            // An element a math names html ends the look for what a tag closes.
            || (Holds("<html>") && (Holds("<math>") || Holds("<svg>")))
            // No end tag but its own closes a mi there, nor what it stands in.
            || (Holds("<mi>") && html.Replace("</mi>", string.Empty, StringComparison.Ordinal).Contains("</", StringComparison.Ordinal));
    }

    /// <summary>What a page tells where few pages made at random tell it: each page here says a rule of its own.</summary>
    [Theory]
    // A dialog's end tag closes it over what is left open inside it.
    [InlineData("<dialog><p>Hi</dialog>rest", "Hi\nrest")]
    [InlineData("<dialog aria-hidden=\"true\"><p>Cookies</dialog><p>The article", "The article")]
    [InlineData("<dialog hidden><b>a</dialog>b", "b")]
    [InlineData("<dialog hidden>a<table><tr><td></dialog>b", "")]
    // A form a template holds is not the page's.
    [InlineData("<template><form>x</form></template>a<form hidden>secret</form>b", "ab")]
    [InlineData("<template><form></form></template>Find<form>Name</form>", "Find\nName")]
    [InlineData("<template><form></template>Find<form>Name</form>", "Find\nName")]
    [InlineData("<form>a<template><form></form></template></form>b<form>c", "a\nb\nc")]
    [InlineData("<table><template><form></template><form></form></table>a<form>b", "a\nb")]
    // Formatting closed over in a cell by the end of what an object left open is opened again after it.
    [InlineData("<table><tr><td><b hidden><object>x</td></tr></table>after", "")]
    // Formatting outside an object that something else's end closed is closed by its own end tag, and by it alone.
    [InlineData("<i hidden>a<table><tr><td><object>x</td></tr></table></i>b", "b")]
    [InlineData("<i hidden>a<template><object></template>b</i>c", "c")]
    [InlineData("<i hidden>a<template><marquee></template></b>b", "")]
    [InlineData("<b hidden><b><template><object></template></b>a</b>b", "b")]
    [InlineData("<i hidden><template><object></template><div></i>a</div></i>b", "b")]
    // One forgotten, the oldest of four alike, is closed by an end tag of its own while it is the innermost.
    [InlineData("<b hidden><b><b><b><b></b></b></b></b>a", "")]
    [InlineData("<b hidden><b><b><b><b></b></b></b></b></b>a", "a")]
    [InlineData("</head></template><title>t</title>a", "t\n\na")]
    [InlineData("<h1>a<math><html></h1>b", "a\nb")]
    // The copy eight blocks leave of a link is no link the next one ends.
    [InlineData("<a hidden><div><div><div><div><div><div><div><div><a>x", "")]
    [InlineData("<a hidden><div><div><div><div><div><div><div><a>x", "x")]
    // A math is closed by its own end tag over what is left open inside it, and a frameset takes no place a template stands before.
    [InlineData("a<math><td><mi>b</math><p hidden>c</p>d", "ab d")]
    [InlineData("<math><mi>a<p>b</mi></math>c", "a\nbc")]
    [InlineData("<i><template></template><frameset>a", "a")]
    // A noscript is closed by its own end tag, whatever is open inside it.
    [InlineData("<noscript><p>Enable JavaScript</noscript><p>Rest", "Rest")]
    [InlineData("a<noscript><table><tr><td><b hidden></noscript>b", "ab")]
    [InlineData("<p>a<noscript></p>x</noscript>b", "ab")]
    [InlineData("<head><noscript><p>Enable JavaScript</noscript><title>t</title></head>a", "t\n\na")]
    public async Task APage_IsToldAsABrowserStandsIt(string html, string text)
        => Assert.Equal(text, await WebPageText.OfAsync(html, TestContext.Current.CancellationToken));

    /// <summary>A reading stopped once it has begun ends there, never at the page's end.</summary>
    [Fact]
    public void AReadingStoppedOnceBegun_Ends()
    {
        using var stopped = new CancellationTokenSource();
        using var markup = new StoppingStream(Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat("<p>x</p>", 100_000))), stopped);
        using var source = new AngleSharp.Text.TextSource(markup, Encoding.UTF8);

        Assert.False(stopped.IsCancellationRequested);
        Assert.Throws<OperationCanceledException>(() => PageTree.Read(source, stopped.Token));
        Assert.InRange(markup.Position, 1, markup.Length - 1);
    }

    /// <summary>
    /// A page costs its reader the same few steps a tag, whatever is left open or crossed in it: formatting left open over
    /// blocks, which a browser opens again in each; elements nested deep under tags that ask how they nest; tags crossed over
    /// either. Each page here is one whose document costs the square of its length.
    /// </summary>
    /// <param name="before">What the page writes first, again and again.</param>
    /// <param name="then">What it writes after, again and again; <c>#</c> the time it is written.</param>
    [Theory]
    [InlineData("", "<p><b id=#>")]
    [InlineData("", "<p><b id=# hidden>x")]
    [InlineData("", "<p><a id=#><i id=#>x</a>")]
    [InlineData("", "<div><font size=#>x</div>")]
    [InlineData("<b id=#>", "<p>x")]
    [InlineData("<b id=#>", "<p>x</b>")]
    [InlineData("<b id=#><i id=#>", "<p>x</i>")]
    [InlineData("<b hidden id=#><i id=#>", "<p>x</b>")]
    [InlineData("<span>", "<p>")]
    [InlineData("<span>", "<div></div>")]
    [InlineData("<span>", "</p>")]
    [InlineData("<span>", "</em>")]
    [InlineData("<div>", "<p>")]
    [InlineData("<div>", "</li>")]
    [InlineData("<div>", "<li></li>")]
    [InlineData("<div>", "<b></b>")]
    [InlineData("<div>", "<table></table>")]
    [InlineData("<div>", "<select></select>")]
    [InlineData("<div>", "<ruby><rt></ruby>")]
    [InlineData("<b id=#>", "<div></b>")]
    [InlineData("<b><div>", "</b>")]
    [InlineData("<b>", "</b>")]
    [InlineData("<b><div><span>", "</b></div>")]
    [InlineData("<b id=#><div>", "<span></b>")]
    [InlineData("<table><tr><td>", "x</b>")]
    [InlineData("<table>", "x<b>y")]
    [InlineData("<table><tr>", "x")]
    [InlineData("<form><div>", "</form>")]
    [InlineData("<svg><g>", "</p>")]
    [InlineData("<math><mrow>", "</q>")]
    [InlineData("<math><mi>", "<b id=#>x")]
    [InlineData("<object>", "<b>x</object>")]
    [InlineData("<i id=#><template><object></template>", "</i>")]
    [InlineData("<i id=#><template><object></template>", "</b>")]
    [InlineData("<template><object></template>", "<div></i></div>")]
    [InlineData("<template>", "<p>x")]
    [InlineData("<h1>", "<h2><b>x")]
    [InlineData("<button><b id=#>", "<button>")]
    [InlineData("<nobr>", "<p><nobr>")]
    public void AnyMarkup_CostsTheSameStepsATag(string before, string then)
    {
        const int Times = 4_000;

        // An end tag of formatting stands eight blocks outside it at the most, a few steps each.
        const int StepsATag = 64;
        var html = string.Concat(Enumerable.Range(0, Times).Select(at => before.Replace("#", $"{at}", StringComparison.Ordinal)))
            + string.Concat(Enumerable.Range(0, Times).Select(at => then.Replace("#", $"{at}", StringComparison.Ordinal)));

        var page = PageTree.Read(html, TestContext.Current.CancellationToken);

        Assert.InRange(page.Work, Times, (long)StepsATag * html.Count(character => character == '<'));
    }

    /// <summary>
    /// A page that leaves formatting open over seven thousand paragraphs - a hundred kilobytes, whose document is twenty-five
    /// million elements - is read whole, as a page and as a field.
    /// </summary>
    [Fact]
    public async Task FormattingLeftOpenOverEachParagraph_IsReadWhole()
    {
        const int Times = 7_000;
        var html = string.Concat(Enumerable.Range(0, Times).Select(at => $"<p><b id={at}>{at}"));

        Assert.Equal(string.Join('\n', Enumerable.Range(0, Times)), await WebPageText.OfAsync(html, TestContext.Current.CancellationToken));
        Assert.Equal(string.Join(' ', Enumerable.Range(0, Times)), WebPageText.OfMarkup(html));
    }

    private static (string Title, List<string> Headings, string Text) OfDocument(IDocument document)
    {
        var lines = new List<(StringBuilder Text, bool Preformatted)> { (new StringBuilder(), false) };
        var headings = new List<string>();
        StringBuilder? heading = null;

        if (document.Body is { } body)
        {
            foreach (var child in body.ChildNodes)
            {
                Tell(child, preformatted: false);
            }
        }

        return (
            Single(document.Title ?? string.Empty),
            headings,
            string.Join('\n', lines.Select(line => line.Preformatted ? line.Text.ToString().Trim('\n', '\r') : Single(line.Text.ToString())).Where(line => line.Length > 0)));

        void Tell(INode node, bool preformatted)
        {
            if (node is IText text)
            {
                lines[^1].Text.Append(text.Data);
                heading?.Append(text.Data);
                return;
            }

            if (node is not IElement element
                || element.LocalName.ToLowerInvariant() is "script" or "style" or "noscript" or "template" or "svg" or "canvas" or "iframe" or "object" or "embed" or "head"
                || element.HasAttribute("hidden")
                || element.GetAttribute("aria-hidden") == "true")
            {
                return;
            }

            var name = element.LocalName;
            var pre = name == "pre";
            var cell = name is "td" or "th";
            var block = name is "address" or "article" or "aside" or "blockquote" or "br" or "dd" or "details" or "div" or "dl" or "dt" or "fieldset"
                or "figcaption" or "figure" or "footer" or "form" or "h1" or "h2" or "h3" or "h4" or "h5" or "h6" or "header" or "hr" or "li" or "main"
                or "nav" or "ol" or "p" or "section" or "summary" or "table" or "tbody" or "tfoot" or "thead" or "tr" or "ul";
            var outermost = heading is null && (name is "h1" or "h2" or "h3" or "h4" or "h5" or "h6");

            Break(pre);
            heading = outermost ? new StringBuilder() : heading;

            foreach (var child in element.ChildNodes)
            {
                Tell(child, preformatted || pre);
            }

            if (outermost)
            {
                if (Single(heading!.ToString()) is { Length: > 0 } said)
                {
                    headings.Add(said);
                }

                heading = null;
            }

            if (!preformatted && !pre && cell)
            {
                lines[^1].Text.Append('\t');
            }

            Break(false);

            void Break(bool begun)
            {
                if (block || cell)
                {
                    heading?.Append(' ');
                }

                if (!preformatted && (pre || block))
                {
                    lines.Add((new StringBuilder(), begun));
                }
            }
        }

        static string Single(string text) => string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    }

    /// <summary>A page's bytes, whose reader is told to stop once it is a quarter through.</summary>
    private sealed class StoppingStream(byte[] page, CancellationTokenSource stopped) : MemoryStream(page)
    {
        public override int Read(byte[] buffer, int offset, int count) => Stopping(base.Read(buffer, offset, count));

        public override int Read(Span<byte> buffer) => Stopping(base.Read(buffer));

        private int Stopping(int read)
        {
            if (Position > Length / 4)
            {
                stopped.Cancel();
            }

            return read;
        }
    }
}
