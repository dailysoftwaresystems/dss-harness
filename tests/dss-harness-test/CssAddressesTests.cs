using DssHarness.Core.Codebase;
using DssHarness.Core.Codebase.Languages;
using DssHarness.Core.FileSystem;

namespace DssHarness.Tests;

/// <summary>The files a style sheet names by an address - an image, a font, a script of Less's - and what each syntax makes of where one begins.</summary>
public sealed class CssAddressesTests
{
    /// <summary>
    /// What a plain sheet's address names beside it - an unquoted <c>url(...)</c>'s, or a string that stands itself in a
    /// function that takes one, whatever its case - is an import of that file on its line, its query and fragment taken off
    /// and its percent-escapes read, which makes no name of the file's the sheet's. One at a root, or that a bundler's
    /// alias begins, is a path looked for anywhere, where its extension says it is a file. Another host's, data, a
    /// fragment alone, a folder and a route are none, and so is any other string. Each address's text is part of what it
    /// names, and names nothing of its own.
    /// </summary>
    [Fact]
    public void APlainSheetsAddress_IsAnImportOfTheFileBesideIt_AndAnyOtherStringIsText()
    {
        var extract = Read("css/shop.css", """
            .a { background: url(img/a.png) no-repeat, url("img/b.png?v=1#x"); }
            .b { background: url( "/img/c.png" ); mask: url(#mask); }
            .c { background: url(https://example.com/d.png), url(//example.com/e.png), url(data:image/png;base64,aaaa); }
            .d { background: url(~shop/f.png), url("@/g.png"), url('~@shop/h.png'); }
            .e { background: image-set("i.png" 1x, "j.avif" type("image/avif")), -webkit-image-set(url("k.png") 2x); }
            @font-face { font-family: "Shop"; src: local("Never.ttf"), url("l.woff2") format("woff2"), src("m.woff2"); }
            .f { content: "never.png"; background: image(ltr "n.png"); grid-area: "never.css"; }
            .g { background: URL('../o p.png'), var(--url, "never.png"); cursor: url( q%20r.cur ), auto; }
            .h { background: url(img/), url(/route), url(); }
            """);

        Assert.Equal(
            [
                ("img/a.png", 1), ("img/b.png", 1), ("i.png", 5), ("j.avif", 5), ("k.png", 5), ("l.woff2", 6), ("m.woff2", 6), ("n.png", 7), ("../o p.png", 8), ("q r.cur", 8),
            ],
            extract.Imports.Select(import => (import.Target, import.Line)));
        Assert.All(extract.Imports, import => Assert.True(import is { Form: CodeImportForms.Relative, Export: true, Show.Count: 0, Fallback: false }));
        Assert.Equal(
            [("img/c.png", 2, "css:css/shop.css#.b"), ("shop/f.png", 4, "css:css/shop.css#.d"), ("g.png", 4, "css:css/shop.css#.d"), ("shop/h.png", 4, "css:css/shop.css#.d")],
            extract.Paths!.Select(path => (path.Names, path.Line, path.Node?.Whole())));
        Assert.All(extract.Paths!, path => Assert.True(path is { Beside: false, Within: null }));

        Assert.Equal(
            [
                "img/a.png", "img/b.png?v=1#x", "/img/c.png", "#mask", "https://example.com/d.png", "//example.com/e.png", "data:image/png;base64,aaaa", "~shop/f.png", "@/g.png",
                "~@shop/h.png", "i.png", "j.avif", "k.png", "l.woff2", "m.woff2", "n.png", "../o p.png", "q%20r.cur", "img/", "/route",
            ],
            Literals(extract, joined: true));
        Assert.Equal(["image/avif", "Never.ttf", "woff2", "never.png", "never.css"], Literals(extract, joined: false).Where(value => value != "Shop"));
    }

    /// <summary>
    /// SCSS, Sass and Less leave an address as it is in a sheet they write elsewhere, so each is a path looked for
    /// anywhere, made by the rule that holds it, what an interpolation writes of it not seen - and nothing where it is the
    /// whole of it, or where nothing says it is a file.
    /// </summary>
    [Fact]
    public void AnAddressASheetIsCompiledWith_IsAPathLookedForAnywhere()
    {
        var scss = Read("css/shop.scss", """
            $dir: "img";
            .a { background: url("img/a.png"), url(../b.png), url("#{$dir}/c.png"), url("never"); }
            .b { background: url("icons/#{$name}"), url("#{$never}"), url("icons/#{$name}.svg"), url(#{$dir}/d.png); }
            @import "/shared/base.css";
            @use "/never/colors";
            """);

        Assert.Equal(
            [
                new ExtractPath("img/a.png", 2) { Node = scss.Nodes.Single(node => node.Name == ".a").Id },
                new ExtractPath("../b.png", 2) { Node = scss.Nodes.Single(node => node.Name == ".a").Id },
                new ExtractPath("c.png", 2) { Node = scss.Nodes.Single(node => node.Name == ".a").Id, Open = true },
                new ExtractPath("icons", 3) { Node = scss.Nodes.Single(node => node.Name == ".b").Id, Within = "**" },
                new ExtractPath("icons", 3) { Node = scss.Nodes.Single(node => node.Name == ".b").Id, Within = "**/*.svg" },
                new ExtractPath("d.png", 3) { Node = scss.Nodes.Single(node => node.Name == ".b").Id, Open = true },
            ],
            scss.Paths!.Take(6));
        Assert.Equal([("shared/base.css", 4)], scss.Paths!.Skip(6).Select(path => (path.Names, path.Line)));
        Assert.Empty(scss.Imports);
        Assert.Equal([("a.png", 2)], Read("css/a.sass", ".a\n  background: url(\"a.png\")\n").Paths!.Select(path => (path.Names, path.Line)));

        var less = Read("css/shop.less", """
            .a { background: data-uri("image/png;base64", "a.png"); width: image-width("b.png"); height: e("never.png"); }
            .b { background: url("@{dir}/c.png"); filter: ~"never.png"; content: data-uri("d.png", "never"); }
            """);

        Assert.Equal([("a.png", 1), ("b.png", 1), ("c.png", 2)], less.Paths!.Select(path => (path.Names, path.Line)));
        Assert.Empty(less.Imports);
    }

    /// <summary>
    /// Less's <c>@plugin</c> is an import of its script, <c>.js</c> where it names no extension, which declares no name of
    /// the sheet's; and Sass's <c>meta.load-css</c>, whatever its module is named here, one of the sheet it loads, found as
    /// <c>@use</c> finds one and giving this sheet no name, its path no literal. One at a root, or of another syntax, is
    /// neither.
    /// </summary>
    [Fact]
    public void APluginAndALoadedSheet_AreImportsThatGiveTheSheetNoName()
    {
        var less = Read("css/shop.less", "@plugin \"plugins/units\";\n@plugin \"../tools.js\";\n@plugin \"/never\";\n");

        Assert.Equal([("plugins/units.js", 1), ("../tools.js", 2)], less.Imports.Select(import => (import.Target, import.Line)));
        Assert.All(less.Imports, import => Assert.True(import is { Form: CodeImportForms.Relative, Export: true, Show.Count: 0 }));
        Assert.Empty(Read("css/shop.css", "@plugin \"never\";\n").Imports);

        var scss = Read("css/shop.scss", "@use \"sass:meta\" as m;\n.dark { @include m.load-css(\"theme/dark\", $with: (gap: \"2px\")); }\n");

        Assert.Equal(
            ["theme/dark.scss", "theme/_dark.scss", "theme/dark.sass", "theme/_dark.sass", "theme/dark.css", "theme/_dark.css"],
            scss.Imports.Take(6).Select(import => import.Target));
        Assert.Equal([false, true], scss.Imports.Select(import => import.Fallback).Distinct());
        Assert.False(scss.Imports[0].Fallback);
        Assert.All(scss.Imports, import => Assert.True(import is { Line: 2, Export: false, Prefix: null, Show.Count: 0 }));
        Assert.Equal(["2px"], (scss.Literals ?? []).Select(literal => literal.Value));
    }

    /// <summary>
    /// An alias bundlers read an address by, told by how the address begins as it is written, is left out of what it names:
    /// a path looked for anywhere, from the root the alias stands for, above which there is nothing. So is a <c>~</c> before
    /// a package's name or a scoped one's, in a plain sheet and in one that is compiled alike.
    /// </summary>
    [Theory]
    [InlineData("~/img/a.png")]
    [InlineData("~~/img/a.png")]
    [InlineData("@/img/a.png")]
    [InlineData("@@/img/a.png")]
    [InlineData("~@/img/a.png")]
    [InlineData("~@@/img/a.png")]
    [InlineData("$lib/img/a.png")]
    [InlineData("~$lib/img/a.png")]
    [InlineData("~img/a.png")]
    [InlineData("~@img/a.png")]
    [InlineData("~/../img/a.png")]
    [InlineData(" @//img/%61.png?v=1#x ")]
    public void AnAliasABundlerReads_IsLeftOutOfWhatTheAddressNames(string written)
    {
        foreach (var path in new[] { "css/shop.css", "css/shop.scss" })
        {
            var extract = Read(path, $".a {{ background: url(\"{written}\"); }}\n");

            Assert.Equal([new ExtractPath("img/a.png", 1) { Node = $"css:{path}#.a" }], extract.Paths);
            Assert.Empty(extract.Imports);
        }
    }

    /// <summary>What only looks like an alias is the file's own name, beside a plain sheet: an <c>@</c> no separator follows, and a <c>~</c> no package's name does.</summary>
    [Theory]
    [InlineData("@2x.png")]
    [InlineData("@2x/a.png")]
    [InlineData("@shop/a.png")]
    [InlineData("~")]
    [InlineData("~.png")]
    [InlineData("~~a.png")]
    [InlineData("$libs/a.png")]
    [InlineData("img/~/a.png")]
    [InlineData("img/@/a.png")]
    public void WhatOnlyLooksLikeAnAlias_IsTheFilesOwnName(string written)
    {
        var extract = Read("css/shop.css", $".a {{ background: url({written}); }}\n");

        Assert.Equal([(written, true)], extract.Imports.Select(import => (import.Target, import.Export)));
        Assert.Null(extract.Paths);
    }

    /// <summary>
    /// An address with a control character names nothing, whether a percent-escape writes it or the sheet's own, and
    /// whatever an interpolation writes beside it: none is ever the mark of a value not seen.
    /// </summary>
    [Theory]
    [InlineData("css/shop.css")]
    [InlineData("css/shop.scss")]
    public void AnAddressWithAControlCharacter_NamesNothing(string path)
    {
        var extract = Read(path, """
            .a { background: url("%01/never.png"), url("never%02.png"), url("\1 /never.png"), url("\2 /never.png"), url("a.png"); }
            .b { background: url("#{$dir}/\1/never.png"); }
            """);

        Assert.Equal(["a.png"], extract.Imports.Select(import => import.Target).Concat((extract.Paths ?? []).Select(named => named.Names)));
    }

    /// <summary>
    /// Whatever a sheet writes, what it names is never blank and is on one line. A blank string names no keyframes, no font
    /// face, no file and no module. A line break an escape stands for, or that ends one, is a space in a name and in each use
    /// of it alike, and a name that is all white space is as it is written.
    /// </summary>
    [Fact]
    public void WhateverASheetWrites_ItsNamesAreOnOneLine_AndNotBlank()
    {
        var blank = Read("css/a.module.css", "@keyframes \" \" { from { x: y; } }\n@font-face { font-family: \" \"; src: url(f.woff); }\n.a { animation-name: \" \"; font-family: \" \"; composes: b from \" \"; }\n");

        Assert.Equal([".a"], blank.Nodes.Where(node => node.SubKind != CodeSubKinds.Sheet).Select(node => node.Name));
        Assert.Equal([".b"], blank.References.Select(reference => reference.Name));
        Assert.Equal(["f.woff"], blank.Imports.Select(import => import.Target));
        Assert.Empty(blank.Dynamic);
        Assert.Equal([(".c.scss", (string?)null)], Read("css/a.scss", "@use \" .c\";\n").Imports.Take(1).Select(import => (import.Target, import.Prefix)));

        var lines = Read("css/a.css", "@keyframes \"in\\a out\" { from { x: y; } }\n.a\\a b { animation-name: \"in\\a out\"; }\n.r { --c\\62\n: 1px; width: var(--c\\62\n); }\n\\20 { x: y; }\n");

        Assert.Equal(["in out", ".a b", ".r", "--c\\62 ", "\\20 "], lines.Nodes.Select(node => node.Name));
        Assert.Equal(["in out", "--c\\62 "], lines.References.Select(reference => reference.Name));
    }

    /// <summary>
    /// Whatever a sheet holds, what it names is whole, a surrogate apart from its pair the replacement character: a file an
    /// import, a <c>composes</c> or Sass's <c>meta.load-css</c> names, quoted or not, and the keyframes, the font and the
    /// class a declaration does.
    /// </summary>
    [Fact]
    public void WhateverASheetHolds_WhatItNamesIsWhole()
    {
        const char Cut = (char)0xD800;
        const char Whole = (char)0xFFFD;

        var css = Read("css/a.module.css", $"@import \"{Cut}x.css\";\n@keyframes \"{Cut}\" {{ from {{ x: y; }} }}\n.a {{ animation-name: \"{Cut}\"; font-family: \"{Cut}\"; @apply b{Cut}c; composes: d from \"./{Cut}.css\"; }}\n");

        Assert.Equal([$"{Whole}x.css", $"./{Whole}.css"], css.Imports.Select(import => import.Target));
        Assert.Equal([$"{Whole}", ".a"], css.Nodes.Where(node => node.SubKind != CodeSubKinds.Sheet).Select(node => node.Name));
        Assert.Equal([$"{Whole}", $"{Whole}", $".b{Whole}c", "d"], css.References.Select(reference => reference.Name));
        Assert.Equal($"x{Whole}y.import.sass", Read("css/a.sass", $"@import x{Cut}y\n").Imports[0].Target);
        Assert.Equal($"{Whole}x.scss", Read("css/a.scss", $".a {{ @include meta.load-css(\"{Cut}x\"); }}\n").Imports[0].Target);
    }

    /// <summary>
    /// Each file a <c>composes</c> names is one import on each line, reached by a prefix of that line and a digest of the
    /// file, never by its path again for each class - in a page's blocks, each read by itself, as in a sheet, so none
    /// reaches another's file; and a <c>@use</c> and a <c>@forward</c> name one file, so a list after it names none and
    /// repeats none of their filters.
    /// </summary>
    [Fact]
    public void AComposesFile_HasAPrefixOfItsOwn_AndAModuleIsOneFile()
    {
        var digest = FileContentHash.OfText("./c.module.css");
        var composed = Read(
            "css/a.module.css",
            ".a { composes: x y from \"./c.module.css\"; } .b { composes: z from \"./c.module.css\"; }\n.c { composes: w from \"./c.module.css\"; }\n");

        Assert.Equal([("./c.module.css", $"from 1 {digest}"), ("./c.module.css", $"from 2 {digest}")], composed.Imports.Select(import => (import.Target, import.Prefix)));
        Assert.Equal(
            [("x", $"from 1 {digest}"), ("y", $"from 1 {digest}"), ("z", $"from 1 {digest}"), ("w", $"from 2 {digest}")],
            composed.References.Select(reference => (reference.Name, reference.Qualifier?.Name?.Whole())));

        var page = new HtmlExtractor().Extract(new CodeFileInput("a.html", "<style>.a { composes: x from \"./c.css\"; }</style><style>.b { composes: y from \"./d.css\"; }</style>\n"));

        Assert.Equal(
            [("x", "./c.css"), ("y", "./d.css")],
            page.References.Where(reference => reference.Qualifier?.Kind == CodeQualifierKinds.Prefix)
                .Select(reference => (reference.Name, string.Join(' ', page.Imports.Where(import => import.Prefix == reference.Qualifier?.Name?.Whole()).Select(import => import.Target)))));
        Assert.Equal(
            [("a.scss", 1, (string?)null), ("d.scss", 2, "d")],
            Read("css/a.scss", "@forward \"a\", \"b\" show x;\n@use \"d\", \"e\";\n").Imports.Where(import => !import.Fallback).Select(import => (import.Target, import.Line, import.Prefix)));
    }

    /// <summary>What <paramref name="text"/> is read as, a sheet at <paramref name="path"/>: a sound extract.</summary>
    private static FileExtract Read(string path, string text)
    {
        var input = new CodeFileInput(path, text);
        var extract = new CssExtractor().Extract(input);

        Assert.Null(extract.WithDigests(input.Text).Problem("css", input.Lines.Count));
        return extract;
    }

    /// <summary>The literals of <paramref name="extract"/> each place of which is part of a path, where <paramref name="joined"/>, or none of which is.</summary>
    private static IEnumerable<string> Literals(FileExtract extract, bool joined)
        => extract.Literals!.Where(literal => literal.Places.All(place => place.Joined == joined)).Select(literal => literal.Value);
}
