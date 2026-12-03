using DssHarness.Core.Codebase;
using DssHarness.Core.Codebase.Languages;

namespace DssHarness.Tests;

/// <summary>What a Markdown document links: which files and folders of the tree, on which lines, by CommonMark's rules - and in time that grows with the document, whatever it holds.</summary>
public sealed class MarkdownLinksTests
{
    private static readonly MarkdownExtractor Extractor = new();

    /// <summary>
    /// A link's and an image's destination - bare or in angle brackets, over lines or on one, with a title of each kind or
    /// none - and each definition's, used or not, is an import of its file on the line the link or the definition begins
    /// on: the first definition of a label, and no footnote's. What a link or a definition names may be a folder, which an
    /// image's may not.
    /// </summary>
    [Fact]
    public void ALink_AnImage_AndADefinition_AreEachAnImportOfItsFile_OnItsOwnLine()
    {
        var extract = Read("""
            See [one](one.md) and [two](<two files.md> "a \" title"), ![three](img/three.png 'title')
            and [four](four.md
              (a title)) [five][] [six][reference] [seven].

            [five]: five.md
            [reference]: <six.md> "Title"
            [seven]:
              ../seven.md
              'over
              lines'
            [unused]: unused.md
            [FIVE]: other.md
            [^note]: note.md
            """);

        Assert.Equal(
            [("one.md", 1), ("two files.md", 1), ("img/three.png", 1), ("four.md", 2), ("five.md", 5), ("six.md", 6), ("../seven.md", 7), ("unused.md", 11)],
            Files(extract));
        Assert.Equal(
            [("one.md", 1), ("two files.md", 1), ("four.md", 2), ("five.md", 5), ("six.md", 6), ("../seven.md", 7), ("unused.md", 11)],
            Folders(extract));

        // An import of one file beside the document, and a folder beside it, whole: neither says anything where the tree holds no such.
        Assert.All(extract.Imports, import => Assert.Equal((CodeImportForms.Relative, false, false), (import.Form, import.Export, import.Fallback)));
        Assert.All(extract.Paths!, path => Assert.True(path is { Beside: true, Within: "**", Node: null }));

        // In the order of their lines, though only the document's end says what the first of them is.
        Assert.Equal([("a.md", 1), ("c.md", 3)], Files(Read("[a [b]](a.md)\n\n[c](c.md)\n")));
    }

    /// <summary>
    /// A destination's query and fragment are no part of the file's name, and what it escapes - by a backslash, a character
    /// reference or percent-escapes, read after the fragment is taken off - is, as is a colon after a separator; its
    /// parentheses balance, or are escaped, or stand in angle brackets.
    /// </summary>
    [Fact]
    public void ADestinationsQueryAndFragment_AreTakenOff_AndItsEscapesRead()
        => Assert.Equal(
            ["a.md", "b.md", "c d.md", "e_f).md", "g&h.md", "i(1(2)).md", "j(.md", "k#l.md", "m.md", "n:1.md"],
            Named(@"[a](a.md#part) [b](b.md?raw=1#x) [c](c%20d.md) [e](e\_f\).md) [g](g&amp;h.md) [i](i(1(2)).md) [j](<j(.md>) [k](k%23l.md) [m](./x/../m.md) [n](./n:1.md)"));

    /// <summary>
    /// An address with a scheme or of another host, a drive's, a fragment or a query alone, an empty one, one all blank,
    /// one that holds a control character and a folder a document only climbs to name no file; nor does an autolink,
    /// whatever it holds, or the document's own name.
    /// </summary>
    [Fact]
    public void AnAddressOfAnotherPlace_OrOfNoName_NamesNothing()
    {
        var extract = Read("""
            [a](https://example.com/a.md) [b](//example.com/b.md) [c](mailto:c@example.com) [d](#d) [e](?e=1) [f]() [g](<>) [h](%20)
            [i](C:/i.md) [j](.) [k](..) [l](../..) [m](../x/..) [n](/) [o](\\\\host\o.md) <https://example.com/p.md>
            [p](self.md#part) [q](/docs/self.md) [s](../docs/self.md) [t](%01/never.md) ![u](never%02.png) [v](/%00.md)

            [r]: <>
            """);

        Assert.Empty(extract.Imports);
        Assert.Null(extract.Paths);
    }

    /// <summary>An address that begins with a separator begins at the tree's root, wherever the document stands, and nothing is above it.</summary>
    [Fact]
    public void AnAddressThatBeginsWithASeparator_BeginsAtTheTreesRoot()
    {
        const string Text = "[a](/README.md) ![b](/img/b.png) [c](/../src/)\n";

        Assert.Equal([("../../README.md", 1), ("../../img/b.png", 1)], Files(Read(Text, "docs/guide/a.md")));
        Assert.Equal([("../../README.md", 1), ("../../src", 1)], Folders(Read(Text, "docs/guide/a.md")));
        Assert.Equal([("README.md", 1), ("img/b.png", 1)], Files(Read(Text, "a.md")));
        Assert.Equal([("README.md", 1), ("src", 1)], Folders(Read(Text, "a.md")));
    }

    /// <summary>An address a separator ends is a folder's and no file's; one that none ends may be either, and an image's is never a folder's.</summary>
    [Fact]
    public void AnAddressASeparatorEnds_IsAFoldersAlone()
    {
        var extract = Read("[a](../src/) [b](../lib) ![c](img/) ![d](img/d)\n");

        Assert.Equal([("../lib", 1), ("img/d", 1)], Files(extract));
        Assert.Equal([("../src", 1), ("../lib", 1)], Folders(extract));
    }

    /// <summary>
    /// Nothing in a code span, in fenced or indented code, in a comment, an instruction, a declaration or a CDATA section,
    /// in a tag's attribute or in front matter is a link; an escaped backtick opens no code span, and text past a comment
    /// is text.
    /// </summary>
    [Fact]
    public void NothingInCode_InWhatHtmlPassesOver_OrInFrontMatter_IsALink()
    {
        var extract = Read("""
            ---
            image: front.png
            see: "[a](front.md)"
            ---

            `[a](code.md)` ``[b](`code.md)`` \`[c](real.md)\`

                [d](indented.md)

            ```text
            [e](fenced.md)
            ```

            ~~~ `info`
            [f](tildes.md)
            ```
            [g](still.md)
            ~~~~

            <!-- [h](comment.md) -->

            Text <!-- [i](inline.md) --> [j](after.md) <a title="[k](attribute.md)">x</a> <?[l](instruction.md)?> <!X [m](declaration.md)> <![CDATA[[n](cdata.md)]]> <!--> [o](short.md) <!---> [p](shorter.md)
            """);

        Assert.Equal([("real.md", 6), ("after.md", 22), ("short.md", 22), ("shorter.md", 22)], Files(extract));
    }

    /// <summary>
    /// What binds first: a link holds no other, so one found makes the brackets around it text, where an image may hold
    /// links and a link images; a code span, an autolink and a tag hold what looks like a link's end; and what is not
    /// written as a link's destination or title - a blank before it, text after it, a parenthesis left open - makes none.
    /// </summary>
    [Fact]
    public void ALinkHoldsNoOther_AndWhatBindsFirstHoldsWhatLooksLikeOne()
    {
        Assert.Equal(["inner.md", "next.md"], Named("[outer [inner](inner.md)](outer.md) [next](next.md)"));
        Assert.Equal(["inner.md", "image.png"], Named("![image [inner](inner.md)](image.png)"));
        Assert.Equal(["badge.png", "page.md"], Named("[![badge](badge.png)](page.md)"));
        Assert.Equal(["deep.md", "image.png"], Named("[out ![image [deep](deep.md)](image.png) more](out.md)"));
        Assert.Equal(["second.md"], Named("[[first](second.md)"));
        Assert.Empty(Named("[a `](code.md)` b"));
        Assert.Empty(Named("[a <https://example.com/](auto.md)> b"));
        Assert.Empty(Named("[a <b title=\"](tag.md)\"> b"));
        Assert.Empty(Named("[a <!-- ](comment.md) --> b"));
        Assert.Empty(Named(@"\[a](escaped.md) [b\](unclosed.md) [c] (blank.md) [d](e f.md) [g](h.md ""title"" more) [i](j(.md ) [k](l.md 'open)"));
        Assert.Empty(Named("[a](<b\nc.md>) [d](<e<f.md>)"));
        Assert.Empty(Named("[a](b.md\n\n)"));
    }

    /// <summary>
    /// A label is a link's only where the document defines it, before it or after: where it does, the link it makes is
    /// inside no other, and takes the label after it, which is else a link's own text. It is compared without regard to
    /// case or to how its blanks are written, and holds no bracket.
    /// </summary>
    [Theory]
    [InlineData("[outer [Inner  Label]](outer.md)", "[inner label]: inner.md", new[] { "inner.md" }, "outer.md")]
    [InlineData("[outer [text][inner]](outer.md)", "[inner]: inner.md", new[] { "inner.md" }, "outer.md")]
    [InlineData("[outer [inner][]](outer.md)", "[inner]: inner.md", new[] { "inner.md" }, "outer.md")]
    [InlineData("[outer ![inner]](outer.md)", "[inner]: inner.png", new[] { "inner.png", "outer.md" }, "outer.md")]
    [InlineData("[text][label](after.md)", "[label]: label.md", new[] { "label.md" }, "after.md")]
    [InlineData("![text][label](after.md)", "[label]: label.png", new[] { "label.png" }, "after.md")]
    [InlineData("[outer [a [b] c]](outer.md)", "[a [b] c]: never.md", new[] { "outer.md" }, "outer.md")]
    public void ALabelTheDocumentDefines_BeforeOrAfter_SaysWhatElseIsALink(string text, string definition, string[] defined, string undefined)
    {
        Assert.Equal(defined, Named($"{text}\n\n{definition}\n").Order(StringComparer.Ordinal));
        Assert.Equal(defined, Named($"{definition}\n\n{text}\n").Order(StringComparer.Ordinal));
        Assert.Equal([undefined], Named(text));
    }

    /// <summary>
    /// A definition begins a paragraph or follows another, its label at most 999 characters, not all blank and with no
    /// bracket but an escaped one, with nothing after its title - or, where what follows its destination on the next line is
    /// no title, nothing after its destination. One in a quote or an item is the document's.
    /// </summary>
    [Fact]
    public void ADefinition_BeginsAParagraph_WithNothingAfterItOnItsLine()
    {
        Assert.Equal([("a.md", 1), ("b.md", 2)], Files(Read("[a]: a.md\n[b]: b.md\ntext\n[c]: c.md\n")));
        Assert.Equal([("a.md", 2)], Files(Read("# Title\n[a]: a.md\n")));
        Assert.Empty(Files(Read("[a]: a.md \"title\" more\n")));
        Assert.Equal([("a.md", 1)], Files(Read("[a]: a.md\n\"title\" more\n")));
        Assert.Equal([("b.md", 3)], Files(Read("[a]: a.md 'never closed\n\n[b]: b.md (title)\n")));
        Assert.Equal([("c.md", 5)], Files(Read("[ ]: a.md\n\n[]: b.md\n\n[c]: c.md\n")));
        Assert.Equal([("b.md", 3)], Files(Read("[a]:\n\n[b]: b.md\n")));
        Assert.Equal([("a.md", 1)], Files(Read($"[{new string('a', 999)}]: a.md\n\n[{new string('b', 1000)}]: b.md\n")));
        Assert.Empty(Files(Read("[a[b]: a.md\n")));
        Assert.Equal([("a.md", 1)], Files(Read("[a\\]b]: a.md\n")));
        Assert.Equal([("a.md", 1)], Files(Read("> [a]: a.md\n\n[x [a]](x.md)\n")));
        Assert.Equal([("a.md", 2)], Files(Read("- item\n- [a]: a.md\n\n[x [a]](x.md)\n")));
    }

    /// <summary>
    /// A heading's text ends with its line, and is a paragraph's where its marks are no heading's: more than six, or none
    /// apart from its text. An underline ends the paragraph it makes a heading of - never one of definitions alone, after
    /// which it is text, or a rule.
    /// </summary>
    [Fact]
    public void AHeading_EndsWithItsLine_AndAnUnderlineEndsTheParagraphAboveIt()
    {
        Assert.Equal([("a.md", 1)], Files(Read("# [a](a.md) #\n")));
        Assert.Empty(Files(Read("# [a\n](a.md)\n")));
        Assert.Equal([("a.md", 1)], Files(Read("####### [a\n](a.md)\n")));
        Assert.Equal([("a.md", 1)], Files(Read("#[a\n](a.md)\n")));
        Assert.Equal([("a.md", 1), ("b.md", 4)], Files(Read("[a]: a.md\ntext\n===\n[b]: b.md\n")));
        Assert.Equal([("a.md", 1)], Files(Read("[a]: a.md\n===\n[b]: b.md\n")));
        Assert.Equal([("a.md", 1), ("b.md", 3)], Files(Read("[a]: a.md\n---\n[b]: b.md\n")));
        Assert.Equal([("b.md", 3)], Files(Read("text\n--\n[b]: b.md\n")));
        Assert.Equal([("a.md", 1)], Files(Read("[a\n=== x](a.md)\n")));
        Assert.Empty(Files(Read("[a\n***\n](a.md)\n")));
    }

    /// <summary>
    /// A line goes on in a quote by its mark and in a list's item by its indent, and a paragraph's text goes on without
    /// either; what else is open in one ends with it. A blank line ends a quote and a paragraph, and an item nothing is
    /// written in - and no other, however many follow it.
    /// </summary>
    [Fact]
    public void AQuoteAndAnItem_HoldWhatGoesOnInThem_AndAParagraphsTextGoesOnWithoutTheirMarks()
    {
        Assert.Equal([("a.md", 1)], Files(Read("> [a](a.md\n> 'title')\n")));
        Assert.Equal([("a.md", 1)], Files(Read("> - [a](a.md\n'title')\n")));
        Assert.Empty(Files(Read("> [a](a.md\n\n'title')\n")));
        Assert.Equal([("b.md", 3)], Files(Read("> ```\n> [a](a.md)\n[b](b.md)\n")));
        Assert.Equal([("b.md", 3)], Files(Read("- ```\n  [a](a.md)\n[b](b.md)\n")));
        Assert.Equal([("c.md", 5), ("d.md", 7)], Files(Read("- a\n\n      [b](b.md)\n\n  [c](c.md)\n\n[d](d.md)\n")));
        Assert.Equal([("b.md", 3)], Files(Read("10) a\n\n    [b](b.md)\n")));
        Assert.Empty(Files(Read("a\n\n    [b](b.md)\n")));
        Assert.Equal([("b.md", 3)], Files(Read("- a\n\n    [b](b.md)\n")));
        Assert.Empty(Files(Read("-\n\n    [b](b.md)\n")));
        Assert.Equal([("b.md", 2)], Files(Read("-\n     [b](b.md)\n")));
        Assert.Equal([("a.md", 3)], Files(Read("> ```\n\n> [a](a.md)\n")));
        Assert.Equal([("b.md", 5)], Files(Read("> q\n\n- a\n\n    [b](b.md)\n")));
        Assert.Equal([("b.md", 6)], Files(Read("- x\n\n  -\n\n\n    [b](b.md)\n")));
        Assert.Equal([("b.md", 2)], Files(Read("a\n    [b](b.md)\n")));
    }

    /// <summary>
    /// A tab is blanks up to the next column of every four, a part of one left where a mark takes the rest; an item's
    /// content begins one column after its marker where what follows that is code, and a quote's after its mark and one
    /// blank. Only an item that is numbered 1, or not numbered, and is not empty interrupts a paragraph - which one in a
    /// quote that does is not in - and a rule, which holds nothing but its marks, is no item, nor is a mark with no blank
    /// after it.
    /// </summary>
    [Fact]
    public void ATab_AMarker_AndARule_AreReadByTheirColumns()
    {
        Assert.Equal([("b.md", 2), ("c.md", 4), ("e.md", 7)], Files(Read("-\t\t[a](a.md)\n-\t[b](b.md)\n\n\t[c](c.md)\n\n>\t\t[d](d.md)\n>\t[e](e.md)\n")));
        Assert.Equal([("a.md", 2)], Files(Read("text\n2.     [a](a.md)\n")));
        Assert.Empty(Files(Read("text\n1.     [a](a.md)\n")));
        Assert.Empty(Files(Read("text\n*     [a](a.md)\n")));
        Assert.Empty(Files(Read("1. text\n2.     [a](a.md)\n")));
        Assert.Equal([("a.md", 3)], Files(Read("text\n+\n      [a](a.md)\n")));
        Assert.Equal([("a.md", 1)], Files(Read("1234567890.     [a](a.md)\n")));
        Assert.Empty(Files(Read("123456789.     [a](a.md)\n")));
        Assert.Equal([("a.md", 1)], Files(Read("-[a](a.md)\n")));
        Assert.Empty(Files(Read("- - -\n    [a](a.md)\n")));
        Assert.Equal([("a.md", 2)], Files(Read("- - +\n      [a](a.md)\n")));
        Assert.Equal([("a.md", 1)], Files(Read("***[a](a.md)***\n")));
        Assert.Empty(Files(Read("-x\n\n    [a](a.md)\n")));
        Assert.Equal([("a.md", 1)], Files(Read(">    [a](a.md)\n")));
        Assert.Equal([("b.md", 3)], Files(Read("> - a\n>\n>\t[b](b.md)\n")));
        Assert.Empty(Files(Read("text\n> 2.     [a](a.md)\n")));
    }

    /// <summary>
    /// A fence is closed by one of its own mark, at least as long, with nothing after it and no deeper than three blanks -
    /// or by the document's end; a backtick fence holds no backtick after it, and is text where it does.
    /// </summary>
    [Fact]
    public void AFence_IsClosedByOneAsLongOfItsMark_WithNothingAfterIt()
    {
        Assert.Equal([("b.md", 5)], Files(Read("````\n```\n[a](a.md)\n````\n[b](b.md)\n")));
        Assert.Equal([("b.md", 5)], Files(Read("```\n    ```\n[a](a.md)\n```\n[b](b.md)\n")));
        Assert.Equal([("a.md", 3)], Files(Read("```\n   ```` \n[a](a.md)\n")));
        Assert.Empty(Files(Read("```\n``` x\n[a](a.md)\n")));
        Assert.Empty(Files(Read("~~~\n```\n[a](a.md)\n")));
        Assert.Equal([("a.md", 2)], Files(Read("``` a`b\n[a](a.md)\n")));
        Assert.Equal([("a.md", 2)], Files(Read("``\n[a](a.md)\n")));
    }

    /// <summary>
    /// What the HTML in a document names by its attributes is what it links, on the attribute's line, as a page's is: what
    /// it shows is a file, kept once however often its line names it, and what it goes to may be a folder. A block of HTML holds no Markdown - up to the blank line
    /// after it, or, of an element that holds blank lines, a comment, an instruction, a declaration or a CDATA section, to
    /// the line it is closed on - and a tag alone on its line begins one, but never in a paragraph.
    /// </summary>
    [Fact]
    public void TheHtmlInADocument_NamesFilesByItsAttributes_AndABlockOfItHoldsNoMarkdown()
    {
        var extract = Read("""
            <p align="center">
              <img src="logo.png" srcset="logo.png 1x, logo@2x.png 2x">
              [a](none.md)

            [b](b.md) <img src="inline.png"/> <a href='../guide/'>c</a> <a
              href=d.md>
            """);

        Assert.Equal([("logo.png", 2), ("logo@2x.png", 2), ("b.md", 5), ("inline.png", 5), ("d.md", 6)], Files(extract));
        Assert.Equal([("b.md", 5), ("../guide", 5), ("d.md", 6)], Folders(extract));

        Assert.Equal([("a.js", 1), ("z.md", 5)], Files(Read("<script src=\"a.js\">\n\n[x](x.md)\n</script> [y](y.md)\n[z](z.md)\n")));
        Assert.Equal([("after.png", 5), ("z.md", 6)], Files(Read("<!--\n\n[x](x.md)\n\n--> [y](y.md) <img src=\"after.png\">\n[z](z.md)\n")));
        Assert.Equal([("z.md", 4)], Files(Read("<?php\n\n[x](x.md) ?>\n[z](z.md)\n")));
        Assert.Equal([("z.md", 4)], Files(Read("<!X\n\n[x](x.md) >\n[z](z.md)\n")));
        Assert.Equal([("z.md", 5)], Files(Read("<![CDATA[\n\n[x](x.md)\n]]>\n[z](z.md)\n")));
        Assert.Empty(Files(Read("<!-- never closed\n\n[x](x.md)\n")));

        // A block's tag begins one anywhere, and its end tag too; another tag only alone on a line of no paragraph.
        Assert.Equal([("z.md", 4)], Files(Read("</div>\n[x](x.md)\n\n[z](z.md)\n")));
        Assert.Empty(Files(Read("text\n<hr/> more\n[x](x.md)\n")));
        Assert.Equal([("b.md", 1), ("z.md", 4)], Files(Read("<a href=\"b.md\">\n[x](x.md)\n\n[z](z.md)\n")));
        Assert.Empty(Files(Read("<custom-element>\n[x](x.md)\n")));
        Assert.Equal([("b.md", 2), ("c.md", 3)], Files(Read("text\n<a href=\"b.md\">\n[c](c.md)\n")));
        Assert.Equal([("c.md", 2)], Files(Read("<i> text\n[c](c.md)\n")));
        Assert.Equal([("a.md", 2)], Files(Read("- <div>\n[a](a.md)\n")));
    }

    /// <summary>
    /// Each text a Markdown reader is known to walk again and again is read once, however long - and a link after it, or
    /// the last of it, is found: brackets nested, and each of them a link's, or never closed; backticks of every length,
    /// none of which closes another; links' beginnings with no end, parentheses that nest, titles, comments, instructions,
    /// declarations, CDATA sections and tags never closed; a label only the document's end defines, in paragraph after
    /// paragraph; a list's markers on one line that could be a rule, and the lines after them, blank or indented by all of
    /// them; and quotes as deep.
    /// </summary>
    [Fact]
    public void ATextThatCouldBeWalkedAgainAndAgain_IsReadOnce()
    {
        const int Many = 200_000;

        // What is looked for by a search of many characters at once takes more of them to tell.
        const int More = 600_000;
        const string After = "\n\n[z](z.md)\n";

        Assert.Equal(["a.md", "z.md"], Named(Times("[", Many) + "a" + Times("](a.md)", Many) + After));
        Assert.Equal(["a.png"], Named(Times("![", Many) + Times("](a.png)", Many)));
        Assert.Equal(["z.md"], Named(Times("[", Many) + After));
        Assert.Equal(["z.md"], Named(Times("[a", Many) + Times("]", Many) + After));
        Assert.Equal(["z.md"], Named(Times("[a](", Many) + After));
        Assert.Equal(["z.md"], Named(Times("[a](<", Many) + After));
        Assert.Equal(["z.md"], Named(Times("[a](b \"", Many) + After));
        Assert.Equal(["z.md"], Named(Times("[a](b (", Many) + After));
        Assert.Equal(["x" + Times("(", Many) + Times(")", Many), "z.md"], Named($"[a](x{Times("(", Many)}{Times(")", Many)}){After}"));
        Assert.Equal(["z.md"], Named(string.Concat(Enumerable.Range(1, 2_000).Select(length => new string('`', length) + " ")) + After));
        Assert.Equal(["z.md"], Named("x " + Times("<!-- ", More) + After));
        Assert.Equal(["z.md"], Named("x " + Times("<? ", More) + After));
        Assert.Equal(["z.md"], Named("x " + Times("<!X ", More) + After));
        Assert.Equal(["z.md"], Named("x " + Times("<![CDATA[ ", More) + After));
        Assert.Equal(["z.md"], Named("x " + Times("<a b=\"", Many) + After));
        Assert.Equal(["z.md"], Named("x " + Times("<a b='<a b=\"", Many) + After));
        Assert.Equal(["z.md"], Named("x " + Times("<a ", Many) + After));
        Assert.Equal(["label.md"], Named(Times("[a [label]](a.md)\n\n", Many) + "[label]: label.md\n"));
        Assert.Equal(Enumerable.Repeat("a.md", Many), Named(string.Concat(Enumerable.Range(0, Many).Select(at => $"[a{at}]: a.md\n"))));
        Assert.Equal(["a.md", "z.md"], Named($"{Times("- ", Many)}[a](a.md){Times("\n", Many)}z\n{After}"));
        Assert.Equal(["a.md", "b.md", "z.md"], Named($"{Times("- ", Many)}[a](a.md)\n\n{Times("  ", Many)}[b](b.md){After}"));
        Assert.Equal(["a.md", "b.md", "z.md"], Named($"{Times(">", Many)}[a](a.md)\n\n{Times("> ", Many)}[b](b.md){After}"));
    }

    /// <summary>
    /// Each of those texts is read in work linear in what is written: a line, a container, a mark, a blank, a column, a
    /// special character, a parenthesis pass, a run of backticks and a definition each a counted step
    /// (<see cref="DssHarness.Core.Work"/>), so as many steps are taken from a size to its double as from its double to its
    /// triple (<see cref="LinearWork.Holds"/>), never by a clock.
    /// </summary>
    [Fact]
    public void ATextThatCouldBeWalkedAgainAndAgain_CostsWhatIsWrittenInIt()
    {
        const string After = "\n\n[z](z.md)\n";

        static string Times(string text, int count) => string.Concat(Enumerable.Repeat(text, count));

        (string Name, Func<int, string> Text)[] texts =
        [
            ("brackets nested", many => Times("[", many) + "a" + Times("](a.md)", many) + After),
            ("images", many => Times("![", many) + Times("](a.png)", many)),
            ("brackets never closed", many => Times("[", many) + After),
            ("brackets closed with no destination", many => Times("[a", many) + Times("]", many) + After),
            ("parentheses never closed", many => Times("[a](", many) + After),
            ("an angle destination never closed", many => Times("[a](<", many) + After),
            ("a title never closed", many => Times("[a](b \"", many) + After),
            ("a parenthesis in a destination never closed", many => Times("[a](b (", many) + After),
            ("parentheses nested in a destination", many => $"[a](x{Times("(", many)}{Times(")", many)}){After}"),
            // Runs of forty-nine lengths, over and over: each pairs with the next of its length, forty-nine runs on, so a
            // span takes fifty runs at every size alike and the sizes are whole multiples of fifty.
            ("backticks of every length", many => string.Concat(Enumerable.Range(0, many).Select(at => new string('`', at % 49 + 1) + " ")) + After),
            ("comments never closed", many => "x " + Times("<!-- ", many) + After),
            ("instructions never closed", many => "x " + Times("<? ", many) + After),
            ("declarations never closed", many => "x " + Times("<!X ", many) + After),
            ("CDATA never closed", many => "x " + Times("<![CDATA[ ", many) + After),
            ("values never closed", many => "x " + Times("<a b=\"", many) + After),
            ("values in values never closed", many => "x " + Times("<a b='<a b=\"", many) + After),
            ("tags never closed", many => "x " + Times("<a ", many) + After),
            ("paragraphs of links", many => Times("[a [label]](a.md)\n\n", many) + "[label]: label.md\n"),
            ("definitions", many => string.Concat(Enumerable.Range(0, many).Select(at => $"[a{at}]: a.md\n"))),
            ("marks on one line", many => $"{Times("- ", many)}[a](a.md){Times("\n", many)}z\n{After}"),
            ("blanks on one line", many => $"{Times("- ", many)}[a](a.md)\n\n{Times("  ", many)}[b](b.md){After}"),
            ("quotes on one line", many => $"{Times(">", many)}[a](a.md)\n\n{Times("> ", many)}[b](b.md){After}"),
        ];

        foreach (var (name, text) in texts)
        {
            LinearWork.Holds(many => () => Named(text(many)).ToList(), 1_000, name);
        }
    }

    /// <summary>
    /// Brackets, parentheses, quotes and items that nest a hundred thousand deep are read on a stack of a megabyte, never by
    /// a call for each.
    /// </summary>
    [Fact]
    public async Task WhatNestsAHundredThousandDeep_IsReadWithNoCallForEach()
        => Assert.Equal(
            new ChildRunAnswer(0, "a.md b.png quoted.md item.md", ""),
            await ChildRun.MethodAsync(typeof(MarkdownLinksTests), nameof(NestedAHundredThousandDeep), TestContext.Current.CancellationToken));

    /// <summary>The child of <see cref="WhatNestsAHundredThousandDeep_IsReadWithNoCallForEach"/>: the files named, each once.</summary>
    internal static string NestedAHundredThousandDeep() => SmallStack.Run(() =>
    {
        const int Deep = 100_000;

        return string.Join(' ', Named(
            $"{Times("[", Deep)}x{Times("](a.md)", Deep)}\n\n{Times("![", Deep)}x{Times("](b.png)", Deep)}\n\n[x]({Times("(", Deep)}\n\n{Times("> ", Deep)}[x](quoted.md)\n\n{Times("- ", Deep)}[x](item.md)\n").Distinct());
    });

    /// <summary>What <paramref name="text"/> is read as, a document at <paramref name="path"/>: a sound extract.</summary>
    private static FileExtract Read(string text, string path = "docs/self.md")
    {
        var input = new CodeFileInput(path, text);
        var extract = Extractor.Extract(input);

        Assert.Null(extract.WithDigests(input.Text).Problem(Extractor.Language, input.Lines.Count));
        return extract;
    }

    /// <summary>The files <paramref name="text"/> links, as its extract names them.</summary>
    private static IEnumerable<string> Named(string text) => Read(text).Imports.Select(import => import.Target);

    /// <summary>The files an extract names, each with its line.</summary>
    private static IEnumerable<(string, int)> Files(FileExtract extract) => extract.Imports.Select(import => (import.Target, import.Line));

    /// <summary>The folders an extract names, each with its line.</summary>
    private static IEnumerable<(string, int)> Folders(FileExtract extract) => (extract.Paths ?? []).Select(path => (path.Names, path.Line));

    private static string Times(string text, int count) => string.Concat(Enumerable.Repeat(text, count));
}
