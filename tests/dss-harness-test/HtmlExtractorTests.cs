using DssHarness.Core.Codebase;
using DssHarness.Core.Codebase.Languages;

namespace DssHarness.Tests;

/// <summary>An HTML document, held to the contract's kit, and the rules of its own the kit does not name.</summary>
public sealed class HtmlExtractorTests : CodeGraphExtractorContractTests<HtmlExtractor>
{
    private const string Page = """
        <!DOCTYPE html>
        <html lang="en">
        <head>
          <title>Billing</title>
          <link rel="stylesheet" href="./site.css">
          <script src="https://cdn.example.com/lib.js"></script>
        </head>
        <body>
          <main id="content">
            <h1 id="title" class="dark">Billing</h1>
            <p class="lead muted">Welcome.</p>
            <checkout-widget data-kind="cart" onclick="open()" onmouseover="go"></checkout-widget>
          </main>
          <a href="/abs.html">Elsewhere</a>
          <a href="rel.html?x=1">Here</a>
          <script>
            function open() {
              return "done";
            }
          </script>
        </body>
        </html>
        """;

    private const string Nested = """
        <!DOCTYPE html>
        <html class="dark">
        <head>
          <link rel="stylesheet" href="../css/site.css">
          <style>
            .card { color: red; }
          </style>
        </head>
        <body id="page-top">
          <section>
            Text alone,
            over lines.
          </section>
          <template id="row"><my-row class="x"></my-row></template>
          <!-- <old-widget class="gone"></old-widget> -->
          <div class="a	b
        c"></div>
          <ul>
            <li id="first">one
            <li id="second">two
          </ul>
          <script
            type="module">
          export function shown() {
            return handlers[name]();
          }
          </script>
          <script>var left = foo</script><script>bar()</script>
          <script type="text/x-template"><div>{{ hidden() }}</div></script>
          <script src="../js/app.js"></script>
        </body>
        </html>
        """;

    private const string TwoScripts = """
        <html>
        <body>
        <script>
        window.config = { apiUrl: "https://a.example" };
        </script>
        <main id="app">
        <p>x</p>
        </main>
        <script>
        document.title = "Shop home";
        function init() { return "first one"; }
        </script>
        <script>
        function init() { return "second one"; }
        </script>
        </body>
        </html>
        """;

    /// <inheritdoc/>
    public override IReadOnlyList<CodeGraphFixture> Fixtures { get; } =
    [
        new("site/two.html", TwoScripts)
        {
            Nodes =
            [
                new("html:site/two.html#body", CodeNodeKinds.Section, (2, 16)),
                new("html:site/two.html.(module)", CodeNodeKinds.Member, (4, 4)),
                new("html:site/two.html.(module)~2", CodeNodeKinds.Member, (10, 10)),
                new("html:init", CodeNodeKinds.Member, (11, 11)),
                new("html:init~2", CodeNodeKinds.Member, (14, 14)),
            ],
        },
        new("index.html", Page)
        {
            Nodes =
            [
                new("html:index.html#body", CodeNodeKinds.Section, (8, 21)),
                new("html:index.html#content", CodeNodeKinds.Section, (9, 13)),
                new("html:index.html#title", CodeNodeKinds.Section, (10, 10)),
                new("html:open", CodeNodeKinds.Member, (17, 19)),
            ],
        },
        new("pages/nested.html", Nested)
        {
            Nodes =
            [
                new("html:pages/nested.html#page-top", CodeNodeKinds.Section, (9, 31)),
                new("html:pages/nested.html#section", CodeNodeKinds.Section, (10, 13)),
                new("html:pages/nested.html#row", CodeNodeKinds.Section, (14, 14)),
                new("html:pages/nested.html#first", CodeNodeKinds.Section, (19, 19)),
                new("html:pages/nested.html#second", CodeNodeKinds.Section, (20, 20)),
                new("html:pages/nested.html.shown", CodeNodeKinds.Member, (24, 26)),
                new("html:pages/nested.html#.card", CodeNodeKinds.Member, (6, 6)),
            ],
        },
        new("rel.html", "<html><body><p>Plain.</p></body></html>"),
        new("plain.htm", "<p>Nothing of its own.</p>"),
    ];

    /// <summary>
    /// HTML's version holds JavaScript's and CSS's, whose readings read its scripts, handlers and style elements and whose
    /// lists its extracts carry: a raise of either raises it, so a page an older reading of its scripts or styles made is
    /// read again as one of an older version.
    /// </summary>
    [Fact]
    public void HtmlsVersion_HoldsJavaScriptsAndCsss_SoARaiseOfEitherRaisesIt()
        => Assert.Equal(HtmlExtractor.OwnVersion + new JavaScriptExtractor().Version + new CssExtractor().Version, new HtmlExtractor().Version);

    /// <summary>
    /// Each landmark and each element with an id is a section from its start tag to its end tag, the body one over all;
    /// each class a use of the rule <c>.name</c> and each id a use of <c>#id</c>; a custom element is an instantiates of a
    /// component of its name; an <c>on*=</c> handler the body of the function HTML makes of it - <c>open()</c> a call,
    /// <c>go</c> alone a use, as HTML runs it; and an inline script is read by the JavaScript reader, its declarations
    /// carrying the lines they stand on.
    /// </summary>
    [Fact]
    public void LandmarksAndIdElementsAreSections_ClassesAndIdsAreUsesOfRules_ScriptsCarryTheirLines()
    {
        var extract = Read("index.html", Page);

        Assert.Equal([("body", 8, 21), ("content", 9, 13), ("title", 10, 10)], extract.Nodes.Where(node => node.Kind == CodeNodeKinds.Section).OrderBy(node => node.Start).Select(node => (node.Name, node.Start, node.End)));
        Assert.Equal("landmark", extract.Nodes.Single(node => node.Name == "content").SubKind);

        var uses = extract.References.Where(reference => reference.Kind == CodeEdgeKinds.Uses).Select(reference => reference.Name).Order(StringComparer.Ordinal).ToList();

        Assert.Equal(["#content", "#title", ".dark", ".lead", ".muted", "go"], uses);
        Assert.All(extract.References.Where(reference => reference.Name[0] is '.' or '#'), reference => Assert.Equal(CodeQualifierKinds.Selector, reference.Qualifier?.Kind));

        Assert.Equal("checkout-widget", Assert.Single(extract.References, reference => reference.Kind == CodeEdgeKinds.Instantiates).Name);
        Assert.Equal(["open"], extract.References.Where(reference => reference.Kind == CodeEdgeKinds.Calls).Select(reference => reference.Name));

        var script = Assert.Single(extract.Nodes, node => node.Id == "html:open");

        Assert.Equal(17, script.Start);
        Assert.Contains(new LiteralRow("done", 18, "html:open"), LiteralRow.Of(extract));
        Assert.Equal([("site.css", 5), ("rel.html", 15)], extract.Imports.Select(import => (import.Target, import.Line)));
    }

    /// <summary>A section is named by its id, whole and on one line whatever the page writes, or by its tag where its id is blank.</summary>
    [Fact]
    public void ASectionsName_IsItsId_WholeAndOnOneLine()
    {
        var text = $"<body><div id=\"a\n  b\">x</div><p id=\"  \">y</p><div id=\"c{(char)0xD800}\">z</div></body>\n";
        var input = new CodeFileInput("page.html", text);
        var extract = new HtmlExtractor().Extract(input);

        Assert.Equal(["body", "a b", "p", $"c{(char)0xFFFD}"], extract.Nodes.Select(node => node.Name));
        Assert.Null(extract.WithDigests(input.Text).Problem("html", input.Lines.Count));
    }

    /// <summary>An href that names no file of the tree - another site's, an absolute path - is no import of it.</summary>
    [Fact]
    public void AnHrefNamingNoFileOfTheTreeIsNoImport()
    {
        var extract = Read("index.html", Page);

        Assert.DoesNotContain(extract.Imports, import => import.Target.Contains("cdn.example.com", StringComparison.Ordinal) || import.Target.Contains("/abs.html", StringComparison.Ordinal));
    }

    /// <summary>
    /// A section ends at its end tag, not at the line its last child begins on: its text and its close are its own, and
    /// one that holds only text spans its lines; an item HTML closes at the next item ends where its own text does.
    /// </summary>
    [Fact]
    public void ASectionEndsAtItsEndTag_AndAnItemLeftOpenWhereHtmlClosesIt()
    {
        var extract = Read("pages/nested.html", Nested);

        Assert.Equal(
            [("page-top", 9, 31), ("section", 10, 13), ("row", 14, 14), ("first", 19, 19), ("second", 20, 20)],
            extract.Nodes.Where(node => node.Kind == CodeNodeKinds.Section).Select(node => (node.Name, node.Start, node.End)));
        Assert.Equal(
            ["html:pages/nested.html#page-top", "html:pages/nested.html#page-top", "html:pages/nested.html#page-top", "html:pages/nested.html#page-top"],
            extract.Nodes.Where(node => node.Kind == CodeNodeKinds.Section && node.SubKind != "body").Select(node => node.Parent?.Whole()));
    }

    /// <summary>
    /// Every element HTML closes where its end tag is left out ends where HTML closes it, at the last line its own content
    /// is written on: a paragraph at the next block, a row at the next row, a cell at the next cell, a table's head at
    /// its body, a term at its definition, an option at the next option, a group of options at the next group, a heading
    /// at the next heading; so each holds no section after it.
    /// </summary>
    [Fact]
    public void AnElementLeftOpen_EndsWhereHtmlClosesIt()
    {
        var extract = Read("left.html", """
            <body>
            <p id="one">first
            <div id="block">x</div>
            <table>
            <tr id="r1"><td id="c1">a<td id="c2">b
            <tr id="r2"><td>c
            </table>
            <dl><dt id="t">term<dd id="d">def</dl>
            <select><option id="o1">a<option id="o2">b</select>
            <select><optgroup id="g1"><option>a<optgroup id="g2"><option>b</select>
            <table><thead id="th1"><tr><td>a<tbody id="tb1"><tr><td>b</table>
            <h1 id="h">Title
            <h2 id="h2">Sub</h2>
            </body>
            """);
        var names = extract.Nodes.ToDictionary(node => node.Id, node => node.Name);

        Assert.Equal(
            [
                ("body", 1, 14, null), ("one", 2, 2, "body"), ("block", 3, 3, "body"), ("r1", 5, 5, "body"), ("c1", 5, 5, "r1"), ("c2", 5, 5, "r1"),
                ("r2", 6, 6, "body"), ("t", 8, 8, "body"), ("d", 8, 8, "body"), ("o1", 9, 9, "body"), ("o2", 9, 9, "body"), ("g1", 10, 10, "body"),
                ("g2", 10, 10, "body"), ("th1", 11, 11, "body"), ("tb1", 11, 11, "body"), ("h", 12, 12, "body"), ("h2", 13, 13, "body"),
            ],
            extract.Nodes.Select(node => (node.Name, node.Start, node.End, node.Parent is { } parent ? names[parent] : null)));
    }

    /// <summary>
    /// A page's head is left at the first element it does not hold - the body's start tag among them - and a second start
    /// tag of the body opens nothing: the body is the root's, and one.
    /// </summary>
    [Fact]
    public void AHeadLeftOpen_EndsAtTheBody_AndASecondBodyOpensNothing()
    {
        var markup = MarkupText.Read("<html><head><title>t</title>\n<body><p>x</p>\n<body class=\"late\"></body></html>", closesAsHtml: true);

        Assert.Equal([("html", -1), ("head", 0), ("title", 1), ("body", 0), ("p", 3)], markup.Elements.Select(element => (element.Name, element.Parent)));
    }

    /// <summary>
    /// The body's node is named as every section is - by its id, where it has one - and what stands outside every section,
    /// a class on the root element among it, is used from that node: one id, decided once, so no reference hangs from a
    /// node the extract does not hold.
    /// </summary>
    [Fact]
    public void ABodyWithAnId_IsTheNodeWhatNoSectionHoldsIsUsedFrom()
    {
        var extract = Read("pages/nested.html", Nested);

        var input = new CodeFileInput("pages/nested.html", Nested);
        var lines = input.Lines;
        var body = Assert.Single(extract.Nodes, node => node.SubKind == "body");
        var dark = Assert.Single(extract.References, reference => reference.Name == ".dark");

        Assert.Null(extract.WithDigests(input.Text).Problem("html", lines.Count));
        Assert.Equal(("html:pages/nested.html#page-top", "page-top"), (body.Id, body.Name));
        Assert.Equal(("html:pages/nested.html#page-top", 2), (dark.From, dark.Line));
    }

    /// <summary>
    /// A template's content is read as the page's own markup - the components it makes and the classes it writes - and
    /// what a comment holds is not; a class list splits at any ASCII white space.
    /// </summary>
    [Fact]
    public void ATemplatesContentIsRead_ACommentsIsNot_AndClassesSplitAtWhiteSpace()
    {
        var extract = Read("pages/nested.html", Nested);

        Assert.Equal([("my-row", "html:pages/nested.html#row", 14)], extract.References.Where(reference => reference.Kind == CodeEdgeKinds.Instantiates).Select(reference => (reference.Name, reference.From, reference.Line)));
        Assert.Equal(
            [".a", ".b", ".c", ".dark", ".x"],
            extract.References.Where(reference => reference.Name.StartsWith('.')).Select(reference => reference.Name).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// An href or src naming a file by a path that climbs out of the page's directory is an import of it, which the
    /// linker finds beside the page; one naming another site - a scheme, or <c>//</c> - or a rooted path is none.
    /// </summary>
    [Fact]
    public void APathThatClimbs_IsAnImport_AndAnotherSitesIsNone()
    {
        var extract = Read("pages/a.html", """
            <link href="../css/site.css"><script src="../js/app.js"></script>
            <a href="//cdn.example.com/x.html">x</a><a href="/rooted.html">r</a><a href="mailto:me@example.com">m</a>
            <a href="#top">t</a><img src="data:image/png;base64,AA=="><a href="my%20page.html">p</a><a href="..">up</a>
            """);

        Assert.Equal([("../css/site.css", 1), ("../js/app.js", 1), ("my page.html", 3)], extract.Imports.Select(import => (import.Target, import.Line)));

        var linked = CodeGraphLinker.Link(
        [
            new CodeGraphFile("pages/a.html", "html", extract),
            new CodeGraphFile("css/site.css", "css", FileExtract.Empty),
            new CodeGraphFile("js/app.js", "javascript", FileExtract.Empty),
        ], TreeRoots.Any);

        Assert.Equal(
            [new CodeEdge("file:pages/a.html", "file:css/site.css", CodeEdgeKinds.Imports, 1, CodeConfidences.Exact), new CodeEdge("file:pages/a.html", "file:js/app.js", CodeEdgeKinds.Imports, 1, CodeConfidences.Exact)],
            linked.Edges.Where(edge => edge.Kind == CodeEdgeKinds.Imports));
    }

    /// <summary>
    /// Each inline script is a program of its own, read from where its start tag ends - a module where its type says - so
    /// two on one line are never one statement; a script of no JavaScript type, a template a framework reads, is read as
    /// no code.
    /// </summary>
    [Fact]
    public void EachScriptIsAProgramOfItsOwn_FromWhereItsStartTagEnds_AndOneOfAnotherTypeIsNoCode()
    {
        var extract = Read("pages/nested.html", Nested);

        var shown = Assert.Single(extract.Nodes, node => node.Name == "shown");

        Assert.Equal(("html:pages/nested.html.shown", 24, 26, "pages/nested.html"), (shown.Id, shown.Start, shown.End, shown.Scope));
        Assert.Equal(
            [("bar", CodeEdgeKinds.Calls, 28)],
            extract.References.Where(reference => reference.Name is "bar" or "foobar" or "hidden").Select(reference => (reference.Name, reference.Kind, reference.Line)));
        Assert.Contains(extract.References, reference => reference is { Name: "foo", Kind: CodeEdgeKinds.Uses, Line: 28 });
    }

    /// <summary>
    /// Each script's literals are held by that script's own nodes, under the ids the page's merge gives them - the second
    /// script's function and top alike - and what each script's top does is over the lines its code is written on, never
    /// the page's head, markup or other scripts before it.
    /// </summary>
    [Fact]
    public void EachScriptsLiterals_AreHeldByItsOwnNodes_AndItsTopIsOverItsOwnLines()
    {
        var extract = Read("site/two.html", TwoScripts);

        Assert.Equal(
            [("html:site/two.html.(module)", 4, 4), ("html:site/two.html.(module)~2", 10, 10), ("html:init", 11, 11), ("html:init~2", 14, 14)],
            extract.Nodes.Where(node => node.Kind == CodeNodeKinds.Member).OrderBy(node => node.Start).Select(node => (node.Id.Whole(), node.Start, node.End)));
        Assert.Equal(
            [
                ("https://a.example", 4, "html:site/two.html.(module)"), ("Shop home", 10, "html:site/two.html.(module)~2"), ("first one", 11, "html:init"),
                ("second one", 14, "html:init~2"),
            ],
            LiteralRow.Of(extract).OrderBy(literal => literal.Line).Select(literal => (literal.Value, literal.Line, literal.Node)));
    }

    /// <summary>What an inline script's reader marks dynamic is the page's to say as it is the script's own file's: nothing the embedded reader saw is lost.</summary>
    [Fact]
    public void AScriptsDynamicCode_IsMarkedAsItsOwnFilesIs()
    {
        var alone = new JavaScriptExtractor().Extract(new CodeFileInput("a.js", "handlers[name](); eval(code);"));
        var page = Read("a.html", "<script>handlers[name](); eval(code);</script>");

        Assert.Equal([JsReading.FunctionValue, JsReading.ComputedCode], alone.Dynamic.Select(dynamic => dynamic.Kind));
        Assert.Equal(alone.Dynamic, page.Dynamic);
        CodeGraphContract.Signed(new HtmlExtractor(), page, "a.html");
    }

    /// <summary>
    /// A handler is the body of the function HTML makes of it, given the event, read by the JavaScript reader: a
    /// <c>return</c> and an <c>if</c> are statements and no names, a <c>javascript:</c> a label, <c>event</c> the
    /// function's own and <c>this</c> no name; what each calls and uses is its section's, on the line it is written on.
    /// </summary>
    [Fact]
    public void AHandler_IsTheBodyOfTheFunctionHtmlMakesOfIt_ReadByTheJavaScriptReader()
    {
        var extract = Read("h.html", "<form onsubmit=\"return validate(this)\">\n<a onclick=\"javascript:openMenu()\">m</a>\n<button onclick=\"event.preventDefault(); save()\">s</button>\n<button onclick=\"if (ok) send(1, 2)\">t</button>\n</form>\n");

        Assert.Equal(
            [
                (CodeEdgeKinds.Calls, "validate", 1, (int?)1, (string?)null), (CodeEdgeKinds.Calls, "openMenu", 2, 0, null), (CodeEdgeKinds.Calls, "preventDefault", 3, 0, CodeQualifierKinds.Value),
                (CodeEdgeKinds.Calls, "save", 3, 0, null), (CodeEdgeKinds.Uses, "ok", 4, null, null), (CodeEdgeKinds.Calls, "send", 4, 2, null),
            ],
            extract.References.Select(reference => (reference.Kind, reference.Name, reference.Line, reference.Arity, reference.Qualifier?.Kind)));
        Assert.All(extract.References, reference => Assert.Equal("html:h.html#body", reference.From.Whole()));
        Assert.Equal(["html:h.html#body"], extract.Nodes.Select(node => node.Id.Whole()));
    }

    /// <summary>A style element's text is read by the style sheet's reader, its rules carrying the lines they stand on.</summary>
    [Fact]
    public void AStyleElement_IsReadByTheStyleSheetsReader()
    {
        var extract = Read("pages/nested.html", Nested);
        var rule = Assert.Single(extract.Nodes, node => node.SubKind == CodeSubKinds.Rule);

        Assert.Equal(("html:pages/nested.html#.card", ".card", 6, 6), (rule.Id, rule.Name, rule.Start, rule.End));
    }

    /// <summary>
    /// What a page's tag closes by implication is found without walking what is open around it: a paragraph, an item, a row or
    /// a cell left open outside a thousand elements is looked for once a tag, in the same work.
    /// </summary>
    [Theory]
    [InlineData("<p><button>", "<div></div>")]
    [InlineData("<li><ul>", "<dd></dd><li></li>")]
    [InlineData("<dl><dt><ul>", "<dd></dd>")]
    [InlineData("<table><tr><td><table>", "<td></td><tr></tr>")]
    public void WhatATagCloses_IsFoundWithoutWalkingWhatIsOpen(string outside, string tags)
    {
        const int Times = 2_000;
        var markup = MarkupText.Read(outside + string.Concat(Enumerable.Repeat("<span>", Times)) + string.Concat(Enumerable.Repeat(tags, Times)), closesAsHtml: true);

        Assert.InRange(markup.Visited, Times, 4L * markup.Elements.Count);
    }

    /// <summary>
    /// Markup nested deeper than any stack holds is read whole and no stack is spent on its depth: twenty thousand
    /// elements one inside the next, read on a thread with a small stack, give the innermost section its lines.
    /// </summary>
    [Fact]
    public void MarkupNestedDeeperThanAStack_IsReadWhole()
    {
        const int Depth = 20_000;
        var text = $"<main>\n{string.Concat(Enumerable.Repeat("<div>", Depth))}\n<p id=\"deep\">x</p>\n</main>\n";
        FileExtract? extract = null;
        var reading = TestThread.Start(() => extract = Read("deep.html", text), 256 * 1024);

        Assert.True(reading.Join(TimeSpan.FromMinutes(2)), "the deep page was not read in two minutes");

        Assert.Equal([("body", 1, 4), ("main", 1, 4), ("deep", 3, 3)], extract!.Nodes.Select(node => (node.Name, node.Start, node.End)));
    }

    /// <summary>
    /// A style element is read in the syntax its <c>type</c> names, as a browser's Less reads <c>text/less</c>: its
    /// <c>//</c> comment is no rule and its <c>@pad</c> a variable; one of CSS keeps <c>//</c> as CSS does, and one of a
    /// syntax no style sheet's reader reads is not read.
    /// </summary>
    [Fact]
    public void AStyleElement_IsReadInTheSyntaxItsTypeNames()
    {
        var extract = Read("index.html", "<style type=\"text/less\">\n// .ghost { a: b; }\n@pad: 2px;\n.box { margin: @pad; }\n</style>\n<style type=\"text/x-template\">\n.never { a: b; }\n</style>\n");

        Assert.Equal(
            [("@pad", CodeSubKinds.StyleVariable, 3), (".box", CodeSubKinds.Rule, 4)],
            extract.Nodes.Where(node => CodeSubKinds.IsData(node.SubKind)).Select(node => (node.Name, node.SubKind!, node.Start)));
        Assert.Equal(
            [("html:index.html#.box", "@pad", 4, CodeQualifierKinds.StyleVariable)],
            extract.References.Where(reference => reference.Qualifier?.Kind == CodeQualifierKinds.StyleVariable).Select(reference => (reference.From.Whole(), reference.Name, reference.Line, reference.Qualifier?.Kind)));
        Assert.Equal(
            [".ghost"],
            Read("plain.html", "<style>\n// .ghost { a: b; }\n</style>\n").Nodes.Where(node => CodeSubKinds.IsData(node.SubKind)).Select(node => node.Name));
    }

    /// <summary>
    /// A file whose content is an Angular template is read as one: each component tag - a component's selector - an instantiates of
    /// that component; each event attribute's handler, each binding, each loop's list, each <c>{{ }}</c> and each control-flow block
    /// read by the JavaScript reader as Angular compiles it, each name read by itself a member of the component that names the file
    /// its template - the linker joining the template's names to that component (<see cref="ExtractNode.Templates"/>) and the tag to
    /// the class by its selector (<see cref="ExtractNode.Selectors"/>); a loop's alias a parameter of its own - its <c>trackBy</c>
    /// read around the element and a <c>@for</c>'s <c>track</c> where its alias is declared - and a name the component does not
    /// declare reached by nothing.
    /// </summary>
    [Fact]
    public void AnAngularTemplate_IsReadAsOne_AndLinkedToItsComponentByItsSelectorAndItsTemplate()
    {
        const string Template = """
            <h2>{{ title }}</h2>
            <button (click)="save()" [disabled]="busy" #box>Save</button>
            <app-cart [items]="items" (added)="onAdded($event)"></app-cart>
            <li *ngFor="let item of items; trackBy: trackItem">{{ item.name }}</li>
            @if (shown) { <p>{{ message }}</p> }
            @for (line of lines; track line.id) { <span>{{ line }}</span> }
            """;
        const string Component = """
            import { Component } from '@angular/core';

            @Component({ selector: 'app-cart', templateUrl: './cart.component.html' })
            export class CartComponent {
              title = 'Cart';
              items = [];
              save() {}
              onAdded(event) {}
              trackItem(index, item) {}
            }
            """;
        var extract = Read("src/cart.component.html", Template);
        var body = "html:src/cart.component.html#body";

        Assert.Equal("body", Assert.Single(extract.Nodes, node => node.Id == body).SubKind);

        // Each reference is the template's own, made from its node: the component by its selector, each name by itself the component's.
        Assert.Equal(
            [
                ("app-cart", CodeEdgeKinds.Instantiates, 3, (string?)null), ("title", CodeEdgeKinds.Uses, 1, CodeQualifierKinds.This),
                ("save", CodeEdgeKinds.Calls, 2, CodeQualifierKinds.This), ("busy", CodeEdgeKinds.Uses, 2, CodeQualifierKinds.This),
                ("items", CodeEdgeKinds.Uses, 3, CodeQualifierKinds.This), ("onAdded", CodeEdgeKinds.Calls, 3, CodeQualifierKinds.This),
                ("items", CodeEdgeKinds.Uses, 4, CodeQualifierKinds.This), ("trackItem", CodeEdgeKinds.Uses, 4, CodeQualifierKinds.This),
                ("name", CodeEdgeKinds.Uses, 4, CodeQualifierKinds.Value), ("shown", CodeEdgeKinds.Uses, 5, CodeQualifierKinds.This),
                ("message", CodeEdgeKinds.Uses, 5, CodeQualifierKinds.This), ("lines", CodeEdgeKinds.Uses, 6, CodeQualifierKinds.This),
                ("id", CodeEdgeKinds.Uses, 6, CodeQualifierKinds.Value),
            ],
            extract.References.Select(reference => (reference.Name, reference.Kind, reference.Line, reference.Qualifier?.Kind)));

        // Linked with the component that names this file its template: the tag may be the class its selector names - a doubt, as
        // no module the template is compiled in is read - each name the template reads by itself is the component's member, exact,
        // and a name it does not declare reaches nothing.
        var linked = CodeGraphLinker.Link(
        [
            new CodeGraphFile("src/cart.component.ts", "typescript", new TypeScriptExtractor().Extract(new CodeFileInput("src/cart.component.ts", Component))),
            new CodeGraphFile("src/cart.component.html", "html", extract),
        ], TreeRoots.Any);
        var component = "typescript:src/cart.component.ts.CartComponent";

        EdgeAssert.Held(new CodeEdge(body, component, CodeEdgeKinds.Instantiates, 3, CodeConfidences.Doubted), linked);
        EdgeAssert.Held(new CodeEdge("file:src/cart.component.ts", "file:src/cart.component.html", CodeEdgeKinds.Imports, 3, CodeConfidences.Exact), linked);
        Assert.Equal(
            [($"{component}.items", CodeEdgeKinds.Uses, 3, CodeConfidences.Exact), ($"{component}.items", CodeEdgeKinds.Uses, 4, CodeConfidences.Exact),
             ($"{component}.onAdded", CodeEdgeKinds.Calls, 3, CodeConfidences.Exact), ($"{component}.save", CodeEdgeKinds.Calls, 2, CodeConfidences.Exact),
             ($"{component}.title", CodeEdgeKinds.Uses, 1, CodeConfidences.Exact), ($"{component}.trackItem", CodeEdgeKinds.Uses, 4, CodeConfidences.Exact)],
            [.. linked.Edges.Where(edge => edge.From == body && edge.To.StartsWith(component, StringComparison.Ordinal) && edge.To != component).Select(edge => (edge.To, edge.Kind, edge.Line, edge.Confidence))]);
        Assert.DoesNotContain(linked.Edges, edge => edge.From == body && new[] { $"{component}.busy", $"{component}.shown", $"{component}.message", $"{component}.lines" }.Contains(edge.To));
    }

    /// <summary>
    /// The text runs a page holds leave out a script's and a style's raw text, so neither is read as a template's: a control-flow
    /// block a script's string or a style's content writes makes no Angular template of the page.
    /// </summary>
    [Fact]
    public void AScriptsAndAStylesText_AreNoTemplatesText()
    {
        var extract = Read("page.html", "<p>Plain</p>\n<script>\nvar t = '@if (shown) { x }';\n</script>\n<style>\n.a::after { content: '@for (b of cs) {'; }\n</style>\n");

        Assert.DoesNotContain(extract.References, reference => reference.Name is "shown" or "cs" || reference.Qualifier?.Kind == CodeQualifierKinds.This);
    }

    /// <summary>
    /// A page is read in work to its length - each of its elements and its runs of text read a fixed number of times, by the walk
    /// that makes them and by every reader, never again for each run - a plain page's and an Angular template's, whose test, views,
    /// blocks and references read them in turn: a page of three times as many elements costs as much more than one of twice as many
    /// as that one costs more than one of as many, where a reading that walks the elements for each run grows by the square.
    /// </summary>
    [Fact]
    public void APage_IsReadInWorkToItsLength_APlainPageAndAnAngularTemplate()
    {
        // The page, and an Angular template's markup read again as Angular closes its elements.
        foreach (var (unit, reads) in new[] { ("<p>x</p>\n", 1), ("<p #r (click)=\"go(r)\">{{ x }} {{ r.v }}</p>\n@if (a) { <b>{{ y }}</b> }\n", 2) })
        {
            var work = new[] { 1, 2, 3 }.Select(times =>
            {
                var read = new List<MarkupText>();
                var extract = new HtmlExtractor().Extract(new CodeFileInput("src/big.component.html", string.Concat(Enumerable.Repeat(unit, times * 500))), read);

                Assert.Equal(reads, read.Count);
                Assert.Equal(["body"], extract.Nodes.Select(node => node.Name));
                return read.Sum(markup => markup.Visited);
            }).ToList();

            Assert.True(work[0] > 0, unit);
            Assert.Equal(work[1] - work[0], work[2] - work[1]);
        }
    }

    /// <summary>
    /// An Angular template reference (<c>#x</c>) is seen from its whole view, before it and from its siblings - the template's
    /// own, a structural element's, an <c>ng-template</c>'s content - and from no other view; a <c>let-x</c> over its element alone.
    /// </summary>
    [Fact]
    public void AnAngularReference_IsSeenOverItsWholeView()
    {
        var extract = Read("src/search.component.html", """
            <input #query (keyup)="search(query.value)">
            <button (click)="clear(query)">Clear</button>
            <p>{{ box.value }}</p>
            <div *ngIf="shown"><span #inner>{{ inner.title }}</span></div>
            <em>{{ inner.title }}</em>
            <ng-template let-row><b>{{ row.id }}</b></ng-template>
            <i #box></i>
            <ng-template><s #held>{{ held.v }}</s></ng-template>
            <u>{{ held.w }} {{ row.x }}</u>
            """);

        // An ng-template's content a view of its own, whose #x no other view sees; a let-x seen over its own element alone.
        Assert.Equal(
            [
                ("search", CodeEdgeKinds.Calls, 1), ("clear", CodeEdgeKinds.Calls, 2), ("shown", CodeEdgeKinds.Uses, 4), ("inner", CodeEdgeKinds.Uses, 5),
                ("held", CodeEdgeKinds.Uses, 9), ("row", CodeEdgeKinds.Uses, 9),
            ],
            extract.References.Where(reference => reference.Qualifier?.Kind == CodeQualifierKinds.This).Select(reference => (reference.Name, reference.Kind, reference.Line)));
    }

    /// <summary>
    /// An Angular expression's pipes are no code: each an instantiates of the pipe by its name after a bar - none of the pipes
    /// Angular's common package declares - its operand and its arguments the code; linked, the template's pipe reaches the class
    /// whose <c>@Pipe</c> names it.
    /// </summary>
    [Fact]
    public void AnAngularPipe_IsAnInstantiatesOfThePipe_ItsOperandAndArgumentsCode()
    {
        var extract = Read("src/total.component.html", """
            <p>{{ total | money: 'USD' | date }}</p>
            <span [title]="name | shout">x</span>
            """);
        var body = "html:src/total.component.html#body";

        Assert.Equal(
            [("|money", CodeEdgeKinds.Instantiates, 1, (string?)null), ("|shout", CodeEdgeKinds.Instantiates, 2, null), ("total", CodeEdgeKinds.Uses, 1, CodeQualifierKinds.This), ("name", CodeEdgeKinds.Uses, 2, CodeQualifierKinds.This)],
            extract.References.Select(reference => (reference.Name, reference.Kind, reference.Line, reference.Qualifier?.Kind)));

        var pipe = new TypeScriptExtractor().Extract(new CodeFileInput("src/money.pipe.ts", """
            import { Pipe } from '@angular/core';

            @Pipe({ name: 'money' })
            export class MoneyPipe {}
            """));
        var linked = CodeGraphLinker.Link([new CodeGraphFile("src/money.pipe.ts", "typescript", pipe), new CodeGraphFile("src/total.component.html", "html", extract)], TreeRoots.Any);

        Assert.Equal(["|money"], Assert.Single(pipe.Nodes, node => node.Name == "MoneyPipe").Selectors);
        EdgeAssert.Held(new CodeEdge(body, "typescript:src/money.pipe.ts.MoneyPipe", CodeEdgeKinds.Instantiates, 1, CodeConfidences.Doubted), linked);
    }

    /// <summary>
    /// What an Angular template writes, each form of it: a structural directive's microsyntax - its <c>let</c>s, its <c>as</c>, its
    /// keys' expressions read around the element - <c>on-</c>, <c>bind-</c> and <c>ref-</c>; <c>@if</c> with <c>@else if</c> and
    /// <c>@else</c>, <c>@switch</c> with its <c>@case</c> and <c>@default</c>, <c>@for</c> with its <c>track</c>, its <c>let</c> and
    /// its <c>@empty</c>, an escaped brace no block's, <c>@let</c> a name of its view, <c>@defer</c>'s <c>when</c> code and its
    /// <c>on</c> trigger none; an attribute's <c>{{ }}</c> code, a class written beside one none, <c>[class.x]</c> a use of the
    /// rule; and the framework's own elements no component.
    /// </summary>
    [Fact]
    public void EachFormAnAngularTemplateWrites_IsReadAsAngularReadsIt()
    {
        var extract = Read("src/forms.component.html", """
            <li *ngFor="let item of items; let i = index; trackBy: track">{{ i }} {{ item.name }}</li>
            <p *ngIf="user$ | async as user; else loading">{{ user.name }}</p>
            <ng-template #loading>Wait</ng-template>
            <button on-click="go()" bind-disabled="busy" ref-btn>{{ btn.type }}</button>
            <ng-container *ngTemplateOutlet="loading"></ng-container>
            @if (a) { {{ x }} } @else if (b) { {{ y }} } @else { {{ z }} }
            @switch (mode) { @case (one) { <b>{{ p }}</b> } @default { <i>{{ q }}</i> } }
            @for (row of rows; track row.id; let n = $index) { {{ n }} {{ row.k }} {{ $first }} {{ $count }} } @empty { {{ none }} }
            @for (r of rs; track r) { <p>@}</p>{{ r }} }
            @let total = price * qty;
            <span title="{{ label }}" [class.on]="active" class="c-{{ tone }} plain">{{ total }}</span>
            @defer (on viewport; when ready) { {{ d }} } @placeholder { <i>Wait</i> }
            """);

        Assert.Equal(
            [
                ("items", 1), ("track", 1), ("user$", 2), ("go", 4), ("busy", 4), ("a", 6), ("x", 6), ("b", 6), ("y", 6), ("z", 6),
                ("mode", 7), ("one", 7), ("p", 7), ("q", 7), ("rows", 8), ("none", 8), ("rs", 9), ("price", 10), ("qty", 10),
                ("label", 11), ("active", 11), ("tone", 11), ("ready", 12), ("d", 12),
            ],
            extract.References.Where(reference => reference.Qualifier?.Kind == CodeQualifierKinds.This).Select(reference => (reference.Name, reference.Line)));
        Assert.Equal(
            [(".on", 11), (".plain", 11)],
            extract.References.Where(reference => reference.Qualifier?.Kind == CodeQualifierKinds.Selector).Select(reference => (reference.Name, reference.Line)));
        Assert.DoesNotContain(extract.References, reference => reference.Kind == CodeEdgeKinds.Instantiates);
    }

    /// <summary>
    /// A component's tag closed by its <c>/&gt;</c> holds nothing after it, as Angular closes it; a text is held by the innermost
    /// section around it, as a page's is; Angular's compiler leaves no global to itself; and an event's value that names a member
    /// alone is a use of it, statements the event runs.
    /// </summary>
    [Fact]
    public void AnAngularComponentsTag_ClosesItself_ATextIsItsSections_AndNoNameIsAGlobal()
    {
        var extract = Read("src/list.component.html", """
            <app-row *ngIf="items as q" />
            <p>{{ q }}</p>
            <section id="cart">{{ total }}</section>
            <b>{{ parseInt }}</b>
            <button (click)="save">Save</button>
            """);
        var body = "html:src/list.component.html#body";

        Assert.Equal(
            [("items", CodeEdgeKinds.Uses, body), ("q", CodeEdgeKinds.Uses, body), ("total", CodeEdgeKinds.Uses, "html:src/list.component.html#cart"), ("parseInt", CodeEdgeKinds.Uses, body), ("save", CodeEdgeKinds.Uses, body)],
            extract.References.Where(reference => reference.Qualifier?.Kind == CodeQualifierKinds.This).Select(reference => (reference.Name, reference.Kind, reference.From.Whole())));
    }

    /// <summary>
    /// A page another template engine writes - Jinja's, Django's or Twig's <c>{% %}</c> and <c>{# #}</c>, Handlebars' <c>{{#</c> -
    /// is read as a page and never as an Angular template: each of the engine's tags marked dynamic of its own kind, the sign of
    /// the limit that says so, which makes the page one the graph's sites search by text.
    /// </summary>
    [Fact]
    public void APageOfAnotherTemplateEngine_IsReadAsAPage_ItsTagsMarkedOfTheirKind()
    {
        var extract = Read("templates/list.html", """
            <ul>{% for item in items %}<li class="row">{{ item.name }}</li>{% endfor %}</ul>
            <p title="{{ user }}">{# note #}</p>
            """);

        Assert.Equal([1, 1, 1, 2, 2], extract.Dynamic.Where(dynamic => dynamic.Kind == HtmlExtractor.OtherEngine).Select(dynamic => dynamic.Line));
        Assert.DoesNotContain(extract.References, reference => reference.Qualifier?.Kind == CodeQualifierKinds.This);
        Assert.Equal([".row"], extract.References.Where(reference => reference.Qualifier?.Kind == CodeQualifierKinds.Selector).Select(reference => reference.Name));
        Assert.Single(new HtmlExtractor().Help.DoesNotSee, limit => limit.Signs.Contains(HtmlExtractor.OtherEngine));
        Assert.Empty(Read("templates/plain.html", "<p>{{ shown }}</p>").Dynamic);
    }

    /// <summary>
    /// Each tag only another engine writes tells its page, by itself and wherever it stands - Handlebars' and Mustache's
    /// <c>{{# }}</c>, <c>{{/ }}</c>, <c>{{^ }}</c>, <c>{{&gt; }}</c> and <c>{{!-- --}}</c> in a text, a <c>{% %}</c> in an
    /// attribute's value alone - and a class one of its tags is written into, its <c>{{ }}</c> among them, is one piece with the
    /// tag, no class: neither the tag's words nor what it wraps.
    /// </summary>
    [Fact]
    public void AnotherEnginesTag_TellsItsPageWhereverItStands_AndAClassItIsWrittenIntoIsNone()
    {
        Assert.All(
            [("<p>{{# list }}x</p>", 1), ("<p>x{{/ list }}</p>", 1), ("<p>{{^ list }}x</p>", 1), ("<p>{{> row }}</p>", 1), ("<p>{{!-- note --}}</p>", 1), ("<p title=\"{% if a %}b{% endif %}\">x</p>", 2)],
            page =>
            {
                var extract = Read("templates/one.html", page.Item1);

                Assert.Equal(page.Item2, extract.Dynamic.Count(dynamic => dynamic.Kind == HtmlExtractor.OtherEngine));
                Assert.DoesNotContain(extract.References, reference => reference.Qualifier?.Kind == CodeQualifierKinds.This);
            });

        var classes = Read("templates/nav.html", """
            <li class="nav-item {% if request.path == '/' %}active{% endif %}">Home</li>
            <a class="btn {{#if primary}}btn-primary{{/if}} wide">Go</a>
            """);

        Assert.Equal(
            [(".nav-item", 1), (".btn", 2), (".wide", 2)],
            classes.References.Where(reference => reference.Qualifier?.Kind == CodeQualifierKinds.Selector).Select(reference => (reference.Name, reference.Line)));
    }

    private static FileExtract Read(string path, string text) => new HtmlExtractor().Extract(new CodeFileInput(path, text));
}
