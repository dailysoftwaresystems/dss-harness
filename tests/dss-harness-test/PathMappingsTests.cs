using DssHarness.Core;
using DssHarness.Core.Codebase;
using DssHarness.Core.Codebase.Languages;

namespace DssHarness.Tests;

/// <summary>Which pattern of a TypeScript project's <c>paths</c> a name picks, and the files its places make of it, as TypeScript 5.9.3 reads them (<c>src/compiler/moduleNameResolver.ts</c>, <c>tryLoadModuleUsingPaths</c>).</summary>
public sealed class PathMappingsTests
{
    /// <summary>The endings of a lookup that takes every path as it is named.</summary>
    private static readonly ExtractEnding[] AsItIs = [new([string.Empty], [])];

    /// <summary>
    /// A name picks the pattern with no <c>*</c> that it is, whatever that gives; else one of those with one <c>*</c>, wherever
    /// that stands, which takes a name that begins and ends as the pattern does and is as long as both together
    /// (<c>isPatternMatch</c>) - the catch-all every name. A pattern of more than one <c>*</c> takes none. Each place in turn
    /// has its first <c>*</c> made what the pattern's stands for - and stays as it is written where that is nothing, or the
    /// pattern has none.
    /// </summary>
    [Fact]
    public void AName_PicksOnePattern_AndGetsWhatItsPlacesMakeOfIt()
    {
        (string Name, (string Pattern, string[] Places)[] Mappings, string Files)[] expected =
        [
            ("@config", [("@*", ["all/*"]), ("@config", ["config/index.ts", "./other.ts"])], "app/config/index.ts | app/other.ts"),
            ("@config", [("@*", ["all/*"]), ("@config", [])], string.Empty),
            ("@config/x", [("@config", ["config.ts"])], string.Empty),
            ("@app/x/y", [("@app/*", ["src/*", "generated/*"])], "app/src/x/y | app/generated/x/y"),
            ("@apps/x", [("@app/*", ["src/*"])], string.Empty),
            ("@libx", [("@lib*", ["lib/*"])], "app/lib/x"),
            ("@icons/a", [("@icons/*", ["icons/*.svg"])], "app/icons/a.svg"),
            ("@mid/a", [("@mid/*", ["src/*/index"])], "app/src/a/index"),
            ("@a/one/x", [("@a/*/x", ["src/*"])], "app/src/one"),
            ("@a/one/y", [("@a/*/x", ["src/*"])], string.Empty),
            ("@a//x", [("@a/*/x", ["src/*/k"])], "app/src/*/k"),
            ("@a/x", [("@a/*/x", ["src/*"])], string.Empty),
            ("@many/a", [("@many/*", ["one.ts"])], "app/one.ts"),
            ("@one", [("@one", ["src/*"])], "app/src/*"),
            ("@lib/", [("@lib/*", ["lib/*"])], "app/lib/*"),
            ("react", [("*", ["types/*"])], "app/types/react"),
            ("@x/a/b", [("@x/*/*", ["two/*"]), ("@x/*", ["one/*"])], "app/one/a/b"),
            ("@x/*/*", [("@x/*/*", ["two/*"])], string.Empty),
            ("@x/a", [("@x/*", ["*/src/*"])], "app/a/src/*"),
        ];

        Assert.Equal(expected.Select(row => (row.Name, row.Files)), expected.Select(row => (row.Name, Files(row.Name, row.Mappings))));
    }

    /// <summary>
    /// Of the patterns with a <c>*</c> that take a name, the one with the most before it is picked, whatever stands after it,
    /// and of two with as much the first the project writes (<c>findBestPatternMatch</c>). It decides: where it gives the name
    /// nothing, no other pattern is asked.
    /// </summary>
    [Fact]
    public void OfThePatternsThatTakeAName_TheMostBeforeItsStarDecides_ThenTheFirstWritten()
    {
        (string Pattern, string[] Places)[] mappings =
        [
            ("*", ["all/*"]), ("@a/*", ["a/*"]), ("@a/b*", ["b/*"]), ("@a/*.json", ["json/*"]), ("@c/*.ts", ["ts/*"]), ("@c/*s", ["s/*"]), ("@none/*", []),
        ];

        Assert.Equal(
            ["app/all/z", "app/a/x", "app/b/c", "app/a/x.json", "app/ts/x", "app/s/x.j", string.Empty],
            ((string[])["z", "@a/x", "@a/bc", "@a/x.json", "@c/x.ts", "@c/x.js", "@none/z"]).Select(name => Files(name, mappings)));
        Assert.Equal(
            ["app/all/z", "app/a/x", "app/b/c", "app/json/x", "app/s/x.t", "app/s/x.j", string.Empty],
            ((string[])["z", "@a/x", "@a/bc", "@a/x.json", "@c/x.ts", "@c/x.js", "@none/z"]).Select(name => Files(name, [.. mappings.Reverse()])));
    }

    /// <summary>
    /// What a pattern's <c>*</c> stands for goes in a place as JavaScript's <c>replace</c> puts a text in another's place
    /// (<c>replaceFirstStar</c>): <c>$$</c> is a <c>$</c>, <c>$&amp;</c> the <c>*</c> itself, and <c>$`</c> and <c>$'</c> what
    /// stands before it and after it; every other <c>$</c> is one.
    /// </summary>
    [Fact]
    public void WhatAStarStandsFor_GoesInAPlaceAsJavaScriptReplacesAText()
        => Assert.Equal(
            ["app/v/a/k", "app/v/$a/k", "app/v/*/k", "app/v/v/k", "app/v/k/k", "app/v/$1/k", "app/v/a$/k", "app/v/$*/k"],
            ((string[])["a", "$$a", "$&", "$`", "$'", "$1", "a$", "$$$&"]).Select(name => Files($"@p/{name}", ("@p/*", ["v/*/k"]))));

    /// <summary>
    /// Each place is from the project's <c>baseUrl</c>, itself from its file's directory, both with either separator; from
    /// the file's own directory where it begins <c>${configDir}</c>, in that case alone; and none where it climbs out of the
    /// tree. Where the tree stands is asked by none of them.
    /// </summary>
    [Fact]
    public void APlace_IsFromTheBaseUrl_OrFromItsFilesOwnDirectory()
    {
        (string Directory, string From, string Place, string File)[] expected =
        [
            ("app", "./", "./src/*", "app/src/y"), ("app", ".", "src/*", "app/src/y"), ("app", "lib/", "./src/*", "app/lib/src/y"), ("app", "lib\\", "src\\*", "app/lib/src/y"),
            ("app", "..", "shared/*", "shared/y"), ("app", "./", "*", "app/y"), ("app", ".", "../src/*", "src/y"), (string.Empty, ".", "src/*", "src/y"),
            ("app", "../..", "src/*", string.Empty), ("app", ".", "../../src/*", string.Empty),
            ("app", "lib", "${configDir}/src/*", "app/src/y"), ("app", "lib", "${configDir}src/*", "app/src/y"), ("app", "${configDir}/lib", "src/*", "app/lib/src/y"),
            ("app", "lib", "${CONFIGDIR}/src/*", "app/lib/${CONFIGDIR}/src/y"), ("app", "lib", "./${configDir}/src/*", "app/lib/${configDir}/src/y"),
        ];

        Assert.Equal(expected, expected.Select(row => (row.Directory, row.From, row.Place, string.Join(" | ", Of(row.Directory, row.From, AsItIs, ("@x/*", [row.Place])).FilesOf("@x/y", Unasked, typescript: true)))));
    }

    /// <summary>
    /// An absolute place is the machine's path, whatever the <c>baseUrl</c>, and so is each place from an absolute
    /// <c>baseUrl</c> but one from its file's own directory: the tree's file there, read where the tree stands, and none of
    /// another place of the machine or of a network path.
    /// </summary>
    [Fact]
    public void AnAbsolutePlace_OrOneFromAnAbsoluteBaseUrl_IsTheMachines()
    {
        var root = new CodeGraphTreeRoot("D:/tree", () => StringComparer.Ordinal);
        (string From, string Place, string File)[] expected =
        [
            (".", "D:/tree/src/*", "src/y"), ("lib", "D:\\tree\\src\\*", "src/y"), (".", "/tree/src/*", "src/y"), ("D:/tree/lib", "D:/tree/src/*", "src/y"),
            ("D:/tree/lib", "src/*", "lib/src/y"), ("D:\\tree\\lib\\", "../src/*", "src/y"), ("/tree", "src/*", "src/y"), ("D:/tree/lib", "${configDir}/src/*", "app/src/y"),
            (".", "D:/other/src/*", string.Empty), ("D:/other", "src/*", string.Empty), (".", "//machine.invalid/share/*", string.Empty), ("//machine.invalid/tree", "src/*", string.Empty),
        ];

        Assert.Equal(expected, expected.Select(row => (row.From, row.Place, string.Join(" | ", Of("app", row.From, AsItIs, ("@x/*", [row.Place])).FilesOf("@x/y", root.FolderOf, typescript: true)))));

        // Elsewhere, the same mappings name that tree's files.
        Assert.Equal(["src/y"], Of("app", ".", AsItIs, ("@x/*", ["D:/tree/src/*"])).FilesOf("@x/y", new CodeGraphTreeRoot("D:/", () => StringComparer.Ordinal).FolderOf, typescript: true).Select(file => file["tree/".Length..]));
    }

    /// <summary>A name that is a URL is taken by a pattern as any other; a place that holds a scheme's <c>://</c> is a URL's, no file of the tree.</summary>
    [Fact]
    public void AUrl_IsMappedByAPattern_AndAPlaceThatHoldsOne_IsNoFile()
    {
        Assert.Equal("app/kept/mod.ts", Files("https://deno.invalid/mod.ts", ("https://deno.invalid/*", ["kept/*"]), ("*", ["types/*"])));
        Assert.Equal("app/kept.ts", Files("https://deno.invalid/mod.ts", ("https://deno.invalid/mod.ts", ["kept.ts"])));
        Assert.Equal("app/types.ts", Files("https://deno.invalid/mod.ts", ("*", ["types/*", "https://deno.invalid/*", "types.ts"])));
    }

    /// <summary>
    /// What a pattern gives is tried as an import of code is: a path with no extension with each, then as a directory's
    /// <c>index</c> - that alone where it ends with a separator or is the tree's root. A place written with an extension is
    /// first the very file it names, and only then what such a path is tried as (<c>tryGetExtensionFromPath</c>); a name with
    /// one, where the place has none, is not.
    /// </summary>
    [Fact]
    public void APlace_IsTriedAsAPathOfCode_TheVeryFileFirstWhereItIsWrittenWithAnExtension()
    {
        static string First(string directory, string name, string place, int files, bool typescript = true)
            => string.Join(" | ", Of(directory, ".", endings: null, ("@d", [place]), ("@d/*", [place])).FilesOf(name, Unasked, typescript).Take(files));

        Assert.Equal("app/src/d | app/src/d.ts", First("app", "@d", "src/d", 2));
        Assert.Equal("app/src/d/index.ts | app/src/d/index.tsx", First("app", "@d", "src/d/", 2));
        Assert.Equal("app/index.ts", First("app", "@d", "./", 1));
        Assert.Equal("index.ts | index.tsx", First(string.Empty, "@d", ".", 2));
        Assert.Equal("app/src/d.js | app/src/d.ts", First("app", "@d", "src/d.js", 2));
        Assert.Equal("app/src/x.js | app/src/x.ts", First("app", "@d/x", "src/*.js", 2));

        // To code that is not TypeScript's, what Node loads first: the same place, the other language's order.
        Assert.Equal("app/src/d | app/src/d.js", First("app", "@d", "src/d", 2, typescript: false));
        Assert.Equal("app/src/x.js | app/src/x.ts", First("app", "@d/x.js", "src/*", 2, typescript: false));
        Assert.Equal("index.js | index.jsx", First(string.Empty, "@d", ".", 2, typescript: false));
        Assert.Equal("app/src/x.ts | app/src/x.tsx", First("app", "@d/x.js", "src/*", 2));
        Assert.Equal("app/src/d.css", First("app", "@d", "src/d.css", 2));
    }

    /// <summary>A place longer than any path, from its directory and with what the <c>*</c> stands for, is no file's, told by its length before it is put together; one as long as a path may be is one's.</summary>
    [Fact]
    public void APlaceLongerThanAnyPath_IsNoFile()
    {
        var most = new string('a', CodeGraphIds.LongestPath);

        Assert.Equal(most, Assert.Single(Of(string.Empty, ".", AsItIs, ("*", ["*"])).FilesOf(most, Unasked, typescript: true)));
        Assert.Empty(Of(string.Empty, ".", AsItIs, ("*", ["*"])).FilesOf(most + "a", Unasked, typescript: true));
        Assert.Equal($"b/{most[2..]}", Assert.Single(Of("b", ".", AsItIs, ("*", ["*"])).FilesOf(most[2..], Unasked, typescript: true)));
        Assert.Empty(Of("b", ".", AsItIs, ("*", ["*"])).FilesOf(most[1..], Unasked, typescript: true));
        Assert.Empty(Of(string.Empty, ".", AsItIs, ("@x/*", [$"*{most[..^4]}"])).FilesOf("@x/$'$'", Unasked, typescript: true));

        // Nothing of one is put together past that: where each $' puts the rest of the place again, ten take the steps two do.
        long Steps(int many)
        {
            var mappings = Of(string.Empty, ".", AsItIs, ("@x/*", [$"*{most[..^4]}"]));
            return Work.Counted(() => Assert.Empty(mappings.FilesOf($"@x/{string.Concat(Enumerable.Repeat("$'", many))}", Unasked, typescript: true)));
        }

        Assert.Equal(Steps(2), Steps(10));
    }

    /// <summary>
    /// A mapping may take every name but a path from the importing file (<c>src/compiler/path.ts</c>, <c>pathIsRelative</c>) -
    /// <c>.</c> or <c>..</c>, alone or before either separator - and a blank, which names nothing.
    /// </summary>
    [Fact]
    public void AMapping_MayTakeEveryNameButAPathFromTheFile()
    {
        (string Name, bool Taken)[] expected =
        [
            ("react", true), ("@/x", true), ("#x", true), ("/x", true), ("D:/x", true), ("//machine.invalid/x", true), ("https://deno.invalid/x", true), (".x", true), ("..x", true), ("...", true),
            (".", false), ("..", false), ("./x", false), ("../x", false), (".\\x", false), ("..\\x", false), (string.Empty, false), (" ", false),
        ];

        Assert.Equal(expected, expected.Select(row => (row.Name, JsReading.MayBeMapped(row.Name))));
    }

    /// <summary>
    /// A name is looked up in steps of its own characters, however many patterns the project writes: as many for ten patterns
    /// with a <c>*</c>, and text after it, besides the ones the name begins as for thirty; and work linear in the patterns, and
    /// in the name, where every pattern takes the name's beginning (each step counted, by <see cref="Work"/>).
    /// </summary>
    [Fact]
    public void AName_IsLookedUpInStepsOfItsCharacters_HoweverManyPatternsThereAre()
    {
        static PathMappings Patterns(int size)
            => Of(string.Empty, ".", AsItIs, [.. Enumerable.Range(0, size).Select(at => ($"@{at:D3}/*/x", (string[])[$"c{at:D3}/*"])), ("@k/*/x", ["c/*"]), ("*", ["all/*"])]);

        static long Steps(PathMappings mappings, string name, string file)
        {
            string[] files = [];
            var steps = Work.Counted(() => files = [.. mappings.FilesOf(name, Unasked, typescript: true)]);

            Assert.Equal([file], files);
            return steps;
        }

        var steps = ((int[])[10, 20, 30]).Select(size => Steps(Patterns(size), "@k/a/x", "c/a")).ToArray();

        Assert.Equal([steps[0], steps[0], steps[0]], steps);

        // Every pattern takes the beginning: @a*z, @aa*z, ... of one more character each, the name of as many and a z.
        LinearWork.Holds(
            size =>
            {
                var mappings = Of(string.Empty, ".", AsItIs, [.. Enumerable.Range(1, size).Select(at => ($"@{new string('a', at)}*z", (string[])["d/*"]))]);
                var name = $"@{new string('a', size)}bz";
                return () => Assert.Equal(["d/b"], mappings.FilesOf(name, Unasked, typescript: true));
            },
            10,
            "a name every pattern begins");

        // The patterns are read once, a step a character.
        LinearWork.Holds(size => () => Patterns(size), 10, "the patterns read");
    }

    /// <summary>What <paramref name="mappings"/>, of a project whose file stands in <c>app</c> and writes no <c>baseUrl</c>, give <paramref name="name"/>, each file in turn, as it is named.</summary>
    private static string Files(string name, params (string Pattern, string[] Places)[] mappings) => string.Join(" | ", Of("app", ".", AsItIs, mappings).FilesOf(name, Unasked, typescript: true));

    private static PathMappings Of(string directory, string from, IReadOnlyList<ExtractEnding>? endings, params (string Pattern, string[] Places)[] mappings)
        => new(new ExtractPathMappings(from, [.. mappings.Select(mapping => new ExtractPathMapping(mapping.Pattern, mapping.Places))], endings), directory);

    /// <summary>Where the tree stands, where no place asks it.</summary>
    private static string? Unasked(string path) => throw new InvalidOperationException($"'{path}' is no path of the machine, and was asked of it");
}
