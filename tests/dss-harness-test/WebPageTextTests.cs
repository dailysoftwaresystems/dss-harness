using DssHarness.Core.Output;
using DssHarness.Core.Web;
using DssHarness.Core.Web.Html;

namespace DssHarness.Tests;

/// <summary>A page's HTML reduced to the text a reader of it sees: its title, then its blocks a line each, what no reader sees left out.</summary>
public sealed class WebPageTextTests
{
    /// <summary>
    /// The title comes first, then a blank line; a block is a line of its own, an inline run joins its line, white space
    /// is collapsed, a preformatted block stands as it is, and entities are read; scripts, styles and hidden elements are
    /// left out; markup a browser reads past is read past.
    /// </summary>
    [Fact]
    public async Task APage_IsReducedToTheTextAReaderSees()
    {
        const string Html = """
            <html><head><title> The   Title </title><style>p { color: red }</style></head>
            <body><script>alert('run')</script><h1>Head</h1><p>One <b>bold</b>
              word.</p><div hidden>secret</div><span aria-hidden="true">icon</span><noscript>enable scripts</noscript>
            <pre>  a
                b</pre><ul><li>x</li><li>y &amp; z</li></ul><table><tr><td>cell</td><td>next</td></tr></table>
            <p>unclosed<p>next<template><p>never</p></template></body></html>
            """;

        Assert.Equal(
            "The Title\n\nHead\nOne bold word.\n  a\n    b\nx\ny & z\ncell next\nunclosed\nnext",
            await WebPageText.OfAsync(Html, TestContext.Current.CancellationToken));
    }

    /// <summary>A page nested deeper than any thread's stack holds is read all the same.</summary>
    [Fact]
    public async Task APageNestedDeep_IsRead()
    {
        const int Depth = 50_000;

        Assert.Equal("deep", await WebPageText.OfAsync(string.Concat(Enumerable.Repeat("<span>", Depth)) + "deep" + string.Concat(Enumerable.Repeat("</span>", Depth)), TestContext.Current.CancellationToken));
    }

    /// <summary>A page's text stands in the order the page writes it, however deep it nests. Red where the parser's own bound of its nesting is left on.</summary>
    [Fact]
    public async Task APageNestedDeep_KeepsItsTextsOrder()
    {
        const int Depth = 2_000;

        Assert.Equal(
            string.Join(' ', Enumerable.Range(0, Depth + 1)),
            await WebPageText.OfAsync(string.Concat(Enumerable.Repeat("<span>", Depth)) + "0" + string.Concat(Enumerable.Range(1, Depth).Select(at => $"</span> {at}")), TestContext.Current.CancellationToken));
    }

    /// <summary>
    /// A preformatted block is its text as it stands, the markup inside it adding nothing but its own text - what is
    /// hidden there left out too - and one nested deeper than any thread's stack holds is read all the same.
    /// </summary>
    [Fact]
    public async Task APreformattedBlock_IsItsTextAsItStands_HoweverDeepItsMarkup()
    {
        const int Depth = 50_000;

        Assert.Equal(
            "before\na\n  bcd\ntail\nafter",
            await WebPageText.OfAsync("<p>before</p><pre>a\n  <div>b</div><table><tr><td>c</td><td>d</td></tr></table><span hidden>gone</span><script>x</script></pre>tail<p>after</p>", TestContext.Current.CancellationToken));
        Assert.Equal(
            "deep",
            await WebPageText.OfAsync("<pre>" + string.Concat(Enumerable.Repeat("<span>", Depth)) + "deep" + string.Concat(Enumerable.Repeat("</span>", Depth)) + "</pre>", TestContext.Current.CancellationToken));
    }

    /// <summary>A reading is stopped by its token in the reading of its markup, a page too small for the walk to look, and in the walk of what was read.</summary>
    [Fact]
    public async Task AReading_IsStoppedByItsToken_InTheParseAndInTheWalk()
    {
        var page = PageTree.Read(string.Concat(Enumerable.Repeat("<p>x</p>", 5_000)), TestContext.Current.CancellationToken);
        using var stopped = new CancellationTokenSource();
        await stopped.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => WebPageText.OfAsync("<p>x</p>", stopped.Token));
        Assert.Throws<OperationCanceledException>(() => PageTree.Read("<p>x</p>", stopped.Token));
        Assert.Throws<OperationCanceledException>(() => WebPageText.Of(page, stopped.Token));
        Assert.Equal(string.Join("\n", Enumerable.Repeat("x", 5_000)), WebPageText.Of(page, TestContext.Current.CancellationToken));
    }

    /// <summary>A page with no title is its text alone; a fragment is read as a body.</summary>
    [Fact]
    public async Task APageWithNoTitle_IsItsTextAlone()
    {
        Assert.Equal("only this", await WebPageText.OfAsync("<p>only   this</p>", TestContext.Current.CancellationToken));
        Assert.Equal("plain words", await WebPageText.OfAsync("plain words", TestContext.Current.CancellationToken));
        Assert.Equal(string.Empty, await WebPageText.OfAsync(string.Empty, TestContext.Current.CancellationToken));
    }

    /// <summary>A field that is text is never read as markup: only its blanks are made single.</summary>
    [Theory]
    [InlineData("  a  <b>c</b>\n &amp; d ", "a <b>c</b> &amp; d")]
    [InlineData("Simple charts using the <canvas> tag", "Simple charts using the <canvas> tag")]
    [InlineData("A reader for IAsyncEnumerable<T> streams", "A reader for IAsyncEnumerable<T> streams")]
    public void AFieldThatIsText_IsNeverReadAsMarkup(string field, string text) => Assert.Equal(text, WebPageText.OfText(field));

    /// <summary>A field that is markup is reduced to the text a reader of it sees - highlights, entities, an element of its author's own - on one line.</summary>
    [Theory]
    [InlineData("How do I group a <span class=\"highlight\">List&lt;T&gt;</span>?", "How do I group a List<T>?")]
    [InlineData("Tom &amp; Jerry", "Tom & Jerry")]
    [InlineData("  plain   text\n here ", "plain text here")]
    [InlineData("<p>One</p><p>Two</p>", "One Two")]
    [InlineData("AT&T", "AT&T")]
    [InlineData("<p>Fixed <code>x</code> <g-emoji alias=\"tada\">!</g-emoji><o:p></o:p></p>", "Fixed x !")]
    public void AMarkupField_IsReducedToItsText(string field, string text) => Assert.Equal(text, WebPageText.OfMarkup(field));

    /// <summary>A page's parts: its title, each heading a reader sees in order, and its body's text.</summary>
    [Fact]
    public async Task APagesParts_AreItsTitleHeadingsAndText()
    {
        var parts = await WebPageText.PartsAsync(
            "<html><head><title> The   page </title></head><body><h1>First</h1><p>Body</p><div hidden><h2>Hidden</h2></div><h3>Third <em>one</em><span hidden>unseen</span></h3><h4> </h4><h2>Outer<div><h3>inner</h3></div></h2><h1>Getting<br>Started</h1><h2><table><tr><td>A</td><td>B</td></tr></table></h2></body></html>",
            TestContext.Current.CancellationToken);

        Assert.Equal("The page", parts.Title);
        Assert.Equal(["First", "Third one", "Outer inner", "Getting Started", "A B"], parts.Headings);
        Assert.Equal("First\nBody\nThird one\nOuter\ninner\nGetting\nStarted\nA B", parts.Text);
    }

    /// <summary>
    /// A field is read whole, however long - two hundred kilobytes of text, as text or as markup - each reference read as
    /// the character it names, and a table's stray text before the table, in the order a page's reader reads it.
    /// </summary>
    [Fact]
    public void ATwoHundredKilobyteField_IsReadWhole()
    {
        var long_ = new string('x', 200 * 1024);

        Assert.Equal(long_, WebPageText.OfMarkup(long_));
        Assert.Equal(long_, WebPageText.OfText(long_));
        Assert.Equal(long_ + " key abc+def", WebPageText.OfMarkup("<p>" + long_ + "</p><p>key abc&#x2B;def</p>"));
        Assert.Equal("Tom & Jerry", WebPageText.OfMarkup("<p>" + new string(' ', 200 * 1024) + "Tom & Jerry</p>"));
        Assert.Equal("a b", WebPageText.OfMarkup("<p>a</p><p>b</p>" + new string(' ', 200 * 1024)));
        Assert.Equal("words", WebPageText.OfMarkup("<p>words</p><script>" + long_ + "</script>"));

        const string Table = "<table><tr><td>zz</td></tr><span hidden>";
        Assert.Equal("ab+cd zz", WebPageText.OfMarkup(Table + long_ + "</span>ab<b>+cd</b></table>"));
    }

    /// <summary>A page's headings are read in the one walk of it, each node once, however deep its markup nests them.</summary>
    [Fact]
    public async Task APagesHeadings_AreReadOnce_HoweverDeepTheyNest()
    {
        const int Deep = 60_000;
        static string Nested(int depth) => string.Concat(Enumerable.Repeat("<table><tr><td><h2>x</h2>", depth));

        // Each mark of the page walked is a step, however deep it nests: linear in the page, never by a clock.
        LinearWork.Holds(depth => () => WebPageText.PartsAsync(Nested(depth), TestContext.Current.CancellationToken).GetAwaiter().GetResult(), 200, "a page's nested headings");

        var parts = await WebPageText.PartsAsync(Nested(Deep), TestContext.Current.CancellationToken);

        Assert.Equal(Deep, parts.Headings.Count);
    }
}
