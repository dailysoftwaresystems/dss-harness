using DssHarness.Core.Codebase;
using DssHarness.Core.Codebase.Languages;

namespace DssHarness.Tests;

/// <summary>The files a page names by its addresses: each attribute that names one, what each does with it, and an import map's.</summary>
public sealed class HtmlAddressesTests
{
    /// <summary>
    /// Each attribute HTML and SVG define to name a file, on the elements they give it to, is an import of the file it
    /// names on its line: a script's and a link's alone makes the file's names the page's, and what the page goes to or
    /// frames may be a folder, every file in it. A list of addresses with sizes gives each, a comma in one a part of it;
    /// a style gives what its declarations' addresses do. What names a server's answer, a framework's own attribute, a
    /// frame's own page and one on any other element name none.
    /// </summary>
    [Fact]
    public void EachAttributeThatNamesAFile_IsAnImportOfIt_AndOnlyAScriptsAndALinksGiveThePageItsNames()
    {
        var extract = Read("site/page.html", """
            <html><head>
            <link rel="preload" href="css/a.css" imagesrcset="img/a.png 1x, img/b.png 2x">
            <script src="js/a.js"></script>
            <svg><script href="js/b.js"></script><use href="icons.svg#cart"/><image xlink:href="img/c.png"/><feImage href="img/d.png"/><a xlink:href="svg.html">x</a></svg>
            </head>
            <body background="img/e.png">
            <table background="img/f.png"><tr><td background="img/g.png"><th background="img/h.png"></table>
            <img src="img/i.png" srcset="img/j,k.png 1x, img/l.png 2x,img/m.png, img/z.png" alt="never.png">
            <picture><source src="img/n.png" srcset="img/o.png 100w, , img/p.png calc(1px, 2px) 2x"></picture>
            <video src="v.mp4" poster="v.png"><track src="v.vtt"></video><audio src="a.mp3"></audio>
            <input type="image" src="i.png" formaction="never.php">
            <embed src="e.pdf"><object data="o.svg"></object><iframe src="frame.html" srcdoc="<img src='never.png'>"></iframe><frame src="old.html">
            <a href="guide/" ping="never.php">g</a><map><area href="area.html"></map>
            <form action="never.html"></form><blockquote cite="never.html">q</blockquote><meta http-equiv="refresh" content="0; url=never.html">
            <div style="background: URL(s.png), image-set('t.png' 1x); content: 'never.png'" data-src="never.png">x</div>
            <p href="never.html" src="never.png" srcset="never.png 2x">x</p>
            </body></html>
            """);

        Assert.Equal(
            [
                ("css/a.css", 2, false), ("img/a.png", 2, true), ("img/b.png", 2, true), ("js/a.js", 3, false), ("js/b.js", 4, false), ("icons.svg", 4, true),
                ("img/c.png", 4, true), ("img/d.png", 4, true), ("svg.html", 4, true), ("img/e.png", 6, true), ("img/f.png", 7, true), ("img/g.png", 7, true),
                ("img/h.png", 7, true), ("img/i.png", 8, true), ("img/j,k.png", 8, true), ("img/l.png", 8, true), ("img/m.png", 8, true), ("img/z.png", 8, true), ("img/n.png", 9, true),
                ("img/o.png", 9, true), ("img/p.png", 9, true), ("v.mp4", 10, true), ("v.png", 10, true), ("v.vtt", 10, true), ("a.mp3", 10, true), ("i.png", 11, true),
                ("e.pdf", 12, true), ("o.svg", 12, true), ("frame.html", 12, true), ("old.html", 12, true), ("area.html", 13, true), ("s.png", 15, true), ("t.png", 15, true),
            ],
            extract.Imports.Select(import => (import.Target, import.Line, import.Export)));
        Assert.All(extract.Imports, import => Assert.True(import is { Form: CodeImportForms.Relative, Fallback: false } && (import.Export ? import.Show is { Count: 0 } : import.Show is null)));
        Assert.Equal(
            [("svg.html", 4), ("e.pdf", 12), ("o.svg", 12), ("frame.html", 12), ("old.html", 12), ("guide", 13), ("area.html", 13)],
            extract.Paths!.Select(path => (path.Names, path.Line)));
        Assert.All(extract.Paths!, path => Assert.True(path is { Beside: true, Within: "**", Node: null }));
    }

    /// <summary>
    /// An address that begins at a root is a path looked for anywhere, its query and fragment taken off, where its
    /// extension says it is a file: a route and a folder there are none, one whose name has a dot or only begins with it
    /// among them, nor are another host's address, the page's own name, an anchor and one with nothing in it.
    /// </summary>
    [Fact]
    public void AnAddressAtARoot_IsAPathLookedForAnywhere_WhereItsExtensionSaysItIsAFile()
    {
        var extract = Read("site/page.html", """
            <script src="/js/a.js"></script><img src="/img/a%20b.png?x=1#y">
            <a href="/cart">c</a><a href="/docs/">d</a><a href="/v1.2/">l</a><a href="/.well-known">m</a><a href="//example.com/never.html">e</a><a href="HTTPS://example.com/never.html">f</a>
            <a href="page.html#top">g</a><a href="../site/page.html">h</a><a href="#top">i</a><a href="">j</a><a href>k</a><img srcset=" , ">
            """);

        Assert.Equal([new ExtractPath("js/a.js", 1), new ExtractPath("img/a b.png", 1)], extract.Paths);
        Assert.Empty(extract.Imports);
    }

    /// <summary>
    /// What an import map maps is an import of each file it names, a scope's too, that gives the page no name; and each
    /// bare name it maps - never a scope's, nor one of a path - is an address the scripts of the page's folder and below
    /// it import the file by, or those the folder holds where a separator ends it. A map that is no JSON object is none.
    /// </summary>
    [Fact]
    public void AnImportMap_NamesItsFiles_AndWhatTheScriptsBelowThePageImportThemBy()
    {
        var page = Read("site/page.html", """
            <script type="ImportMap">
            {
              "imports": {
                "shop": "./js/shop.js?v=2",
                "lib/": "./js/lib/",
                "./local.js": "./js/local.js",
                "rooted": "/js/rooted.js",
                "far": "https://example.com/far.js",
                "none": null
              },
              "scopes": { "/admin/": { "shop": "./js/admin.js", "only": "./js/only.js" } }
            }
            </script>
            <script type="module">import "lib/a.js";</script>
            """);

        Assert.Equal(
            [("js/shop.js", 4), ("js/local.js", 6), ("js/admin.js", 11), ("js/only.js", 11)],
            page.Imports.Where(import => import is { Export: true, Show.Count: 0 }).Select(import => (import.Target, import.Line)));
        Assert.Equal(
            [new ExtractAddressRoot("shop", "js/shop.js") { Whole = true, Local = true }, new ExtractAddressRoot("lib/", "js/lib") { Local = true }],
            page.AddressRoots);
        Assert.Equal([new ExtractPath("js/rooted.js", 7)], page.Paths);

        var linked = CodeGraphLinker.Link(
        [
            new CodeGraphFile("site/page.html", "html", page),
            .. new[] { ("site/js/shop.js", "export {};\n"), ("site/js/lib/a.js", "export {};\n"), ("site/sub/b.js", "import \"shop\";\n"), ("other/c.js", "import \"shop\";\nimport \"lib/a.js\";\n") }
                .Select(file => new CodeGraphFile(file.Item1, "javascript", new JavaScriptExtractor().Extract(new CodeFileInput(file.Item1, file.Item2)))),
        ], TreeRoots.Any);

        Assert.Equal(
            [("file:site/page.html", "file:site/js/lib/a.js"), ("file:site/page.html", "file:site/js/shop.js"), ("file:site/sub/b.js", "file:site/js/shop.js")],
            linked.Edges.Where(edge => edge.Kind == CodeEdgeKinds.Imports).Select(edge => (edge.From, edge.To)).Distinct()
                .OrderBy(edge => edge.From, StringComparer.Ordinal).ThenBy(edge => edge.To, StringComparer.Ordinal));

        foreach (var map in new[] { """{ "imports": { "a": "./a.js", } }""", """["./a.js"]""", "", """{ "imports": "./a.js", "scopes": [] }""" })
        {
            var none = Read("site/page.html", $"<script type=\"importmap\">{map}</script>\n");

            Assert.Empty(none.Imports);
            Assert.Empty(none.AddressRoots);
        }
    }

    /// <summary>
    /// Two pages of one folder that map one name to two files: each page's own script imports what its own map names, and a script
    /// either may load what both do, each a candidate. Red where the first page's map answers for the other's code.
    /// </summary>
    [Fact]
    public void ANameTwoPagesOfAFolderMapApart_IsEachPagesOwnToItsScript_AndEitherToTheFoldersScripts()
    {
        static CodeGraphFile Page(string name, string file) => new($"site/{name}.html", "html", Read($"site/{name}.html", $$"""
            <script type="importmap">{ "imports": { "lit": "./{{file}}" } }</script>
            <script type="module">import { a } from "lit";</script>
            """));
        static CodeGraphFile Script(string path, string text) => new(path, "javascript", new JavaScriptExtractor().Extract(new CodeFileInput(path, text)));

        var linked = CodeGraphLinker.Link(
            [Page("one", "lit-2.js"), Page("two", "lit-3.js"), Script("site/app.js", "import { a } from \"lit\";\n"), Script("site/lit-2.js", "export const a = 2;\n"), Script("site/lit-3.js", "export const a = 3;\n")],
            TreeRoots.Any);

        Assert.Equal(
            [
                ("file:site/app.js", "file:site/lit-2.js", CodeConfidences.Candidates), ("file:site/app.js", "file:site/lit-3.js", CodeConfidences.Candidates),
                ("file:site/one.html", "file:site/lit-2.js", CodeConfidences.Exact), ("file:site/two.html", "file:site/lit-3.js", CodeConfidences.Exact),
            ],
            linked.Edges.Where(edge => edge.Kind == CodeEdgeKinds.Imports).Select(edge => (edge.From, edge.To, edge.Confidence)).Distinct().Order());
    }

    /// <summary>
    /// A name that begins with a <c>#</c> in a page's own code is asked of the page's import map, as it is written, then of the
    /// page's package, and of no project's paths. Red where the page's map is not asked.
    /// </summary>
    [Fact]
    public void ANameThatBeginsWithAHash_InAPagesOwnCode_IsItsImportMapsThenItsPackages()
    {
        var page = Read("site/page.html", """
            <script type="importmap">{ "imports": { "#kit": "./vendor/kit.js" } }</script>
            <script type="module">import "#kit";</script>
            """);

        Assert.Equal([(CodeImportForms.Address, "#kit", false), (CodeImportForms.Own, "#kit", true)], page.Imports.Where(import => import.Target == "#kit").Select(import => (import.Form, import.Target, import.Fallback)));
        Assert.Contains(page.AddressRoots, root => root is { Prefix: "#kit", Directory: "vendor/kit.js", Whole: true, Local: true });
    }

    /// <summary>
    /// A name an import map maps is the file it gives for every script of the page's folder and below, whatever the paths of a
    /// project over them give it, for the browser loads that one; a name it does not map is what the project's paths make of
    /// it. To a TypeScript file it is what the project's paths make of it, for TypeScript knows no import map, and the map's
    /// where they give it no file. The page's own code - an inline script, a handler - is no project's: the import map maps its names, and no paths do,
    /// so a name only they map, a URL among them, gives it nothing. Each file the map names is the page's own import, whether
    /// its own code imports the name or not.
    /// </summary>
    [Fact]
    public void AnImportMap_IsAskedBeforeAProjectsPaths_ButByTypeScript_AndTheyMapNothingOfThePagesOwnCode()
    {
        var page = Read("site/page.html", """
            <script type="importmap">{ "imports": { "lit": "./vendor/lit.js", "kit/": "./vendor/kit/", "only": "./vendor/only.js" } }</script>
            <script type="module">
            import "lit";
            import "kit/a.js";
            import "mapped";
            const { run } = await import("https://kept.invalid/mod.js");
            </script>
            <button onclick="import('mapped')">x</button>
            """);

        Assert.DoesNotContain(page.Imports, import => import.Form == CodeImportForms.Mapped);
        Assert.DoesNotContain(page.References, reference => reference.Name == "run");

        static CodeGraphFile Script(string path, string text) => new(path, "javascript", new JavaScriptExtractor().Extract(new CodeFileInput(path, text)));
        static CodeGraphFile Typed(string path, string text) => new(path, "typescript", new TypeScriptExtractor().Extract(new CodeFileInput(path, text)));
        const string Uses = "import \"lit\";\nimport \"kit/a.js\";\nimport \"mapped\";\n";

        var linked = CodeGraphLinker.Link(
        [
            new CodeGraphFile("site/page.html", "html", page),
            new CodeGraphFile("tsconfig.json", "tsconfig", new TsconfigExtractor().Extract(new CodeFileInput("tsconfig.json", """{ "compilerOptions": { "paths": { "*": ["types/*"], "https://kept.invalid/*": ["types/*"] } } }"""))),
            Script("other/app.js", Uses), Script("site/app.js", Uses), Typed("site/in/app.ts", Uses + "import \"only\";\n"),
            Typed("types/lit.d.ts", "export {};\n"), Script("types/kit/a.js", "export {};\n"), Script("types/mapped.js", "export {};\n"), Script("types/mod.js", "export const run = 1;\n"),
            Script("site/vendor/lit.js", "export {};\n"), Script("site/vendor/kit/a.js", "export {};\n"), Script("site/vendor/only.js", "export {};\n"),
        ], TreeRoots.Any);

        Assert.Equal(
            [
                ("other/app.js", "types/kit/a.js"), ("other/app.js", "types/lit.d.ts"), ("other/app.js", "types/mapped.js"),
                ("site/app.js", "site/vendor/kit/a.js"), ("site/app.js", "site/vendor/lit.js"), ("site/app.js", "types/mapped.js"),
                ("site/in/app.ts", "site/vendor/only.js"), ("site/in/app.ts", "types/kit/a.js"), ("site/in/app.ts", "types/lit.d.ts"), ("site/in/app.ts", "types/mapped.js"),
                ("site/page.html", "site/vendor/kit/a.js"), ("site/page.html", "site/vendor/lit.js"), ("site/page.html", "site/vendor/only.js"),
            ],
            linked.Edges.Where(edge => edge.Kind == CodeEdgeKinds.Imports).Select(edge => (edge.From["file:".Length..], edge.To["file:".Length..])).Distinct()
                .OrderBy(edge => edge.Item1, StringComparer.Ordinal).ThenBy(edge => edge.Item2, StringComparer.Ordinal));
    }

    /// <summary>
    /// An address that holds a control character names nothing, whatever writes it: a percent-escape, or the escape of a
    /// style's string - those a reader marks what it does not see by among them.
    /// </summary>
    [Theory]
    [InlineData("%00")]
    [InlineData("%01")]
    [InlineData("%02")]
    [InlineData("%0A")]
    [InlineData("%1f")]
    public void AnAddressWithAControlCharacter_NamesNothing(string escaped)
    {
        var extract = Read("site/page.html", $"""
            <img src="{escaped}/never.png"><img src="/never{escaped}.png"><a href="docs/{escaped}/">d</a><img srcset="never{escaped}.png 2x">
            <div style="background: url(never{escaped}.png), url('\1 /never.png'), url('\2 /never.png')">x</div>
            <img src="a%20b.png">
            """);

        Assert.Equal([("a b.png", 3)], extract.Imports.Select(import => (import.Target, import.Line)));
        Assert.Null(extract.Paths);
    }

    /// <summary>
    /// A file a reader names is kept whole, on a line the file has, whatever the reader gives; a blank name is no file, and
    /// the first that is one stands in for none.
    /// </summary>
    [Fact]
    public void AFileNamed_IsWhole_AndNeverBlank_WhateverItsReaderGives()
    {
        var links = new FileLinks("site/page.html", 3);

        links.File(9, " ", $"a{(char)0xD800}.js", string.Empty, "b.js");

        Assert.Equal([($"a{(char)0xFFFD}.js", 3, false), ("b.js", 3, true)], links.Imports.Select(import => (import.Target, import.Line, import.Fallback)));
        Assert.False(links.Import(new ExtractImport(CodeImportForms.Address, " ", 1)));
        Assert.True(links.Import(new ExtractImport(CodeImportForms.Address, "shop", 1)));
        Assert.Equal(["shop"], links.Imports.Skip(2).Select(import => import.Target));
    }

    /// <summary>What <paramref name="text"/> is read as, a page at <paramref name="path"/>: a sound extract.</summary>
    private static FileExtract Read(string path, string text)
    {
        var input = new CodeFileInput(path, text);
        var extract = new HtmlExtractor().Extract(input);

        Assert.Null(extract.WithDigests(input.Text).Problem("html", input.Lines.Count));
        return extract;
    }
}
