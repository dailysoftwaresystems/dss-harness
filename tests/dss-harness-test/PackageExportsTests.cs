using DssHarness.Core;
using DssHarness.Core.Codebase;
using DssHarness.Core.Codebase.Languages;
using DssHarness.Core.Codebase.NodeLookup;

namespace DssHarness.Tests;

/// <summary>Which key of a package's <c>exports</c> a name under the package picks, and what that key gives it, as TypeScript 5.9.3 reads them (<c>src/compiler/moduleNameResolver.ts</c>).</summary>
public sealed class PackageExportsTests
{
    /// <summary>
    /// A name picks the key that writes it, whatever that gives, where it holds no <c>*</c> and no <c>/</c> at its end; else
    /// the first that takes it of the keys that hold one <c>*</c> or end with <c>/</c> (<c>loadModuleFromExportsOrImports</c>):
    /// the <c>*</c> wherever it stands - before more of the key, after no <c>/</c> - and what follows a directory's key. Every
    /// <c>*</c> of a target, wherever it stands, is what the key's stands for, and a target with none is as it is; what follows
    /// a directory's key goes after a target that ends with <c>/</c> alone.
    /// </summary>
    [Fact]
    public void AName_PicksOneKey_AndGetsWhatItsTargetsMakeOfIt()
    {
        (string Name, (string Key, string[] Targets)[] Exports, string Files)[] expected =
        [
            ("./x", [("./*", ["./all/*"]), ("./x", ["./src/x.js", "./lib/x.js"])], "./src/x.js | ./lib/x.js"),
            ("./y", [("./*", ["./all/*"]), ("./x", ["./src/x.js"])], "./all/y"),
            ("./x", [("./*", ["./all/*"]), ("./x", [])], string.Empty),
            ("./x/y", [("./x", ["./src/x.js"])], string.Empty),
            ("./y", [("./x", ["./src/x.js"])], string.Empty),
            ("./a/b.json", [("./*.json", ["./configs/*.json"])], "./configs/a/b.json"),
            ("./a.js", [("./*.json", ["./configs/*.json"])], string.Empty),
            ("./preset", [("./pre*", ["./p/*"])], "./p/set"),
            ("./pre", [("./pre*", ["./p/*"])], "./p/"),
            ("./x", [(".*", ["./src*"])], "./src/x"),
            ("./a", [("./*", ["./*/src/*.js", "./fixed.js", "./b/*"])], "./a/src/a.js | ./fixed.js | ./b/a"),
            ("./x/y", [("./x/", ["./d", "./d/", "./e.js"])], "./d/y"),
            ("./x/", [("./x/", ["./d", "./d/"])], "./d | ./d/"),
            ("./x/", [("./x/", ["./d/"]), ("./x/*", ["./e/*"])], "./e/"),
            ("./*/z", [("./*/z", ["./t/*"])], "./t/*"),
            ("./a/b", [("./*/*", ["./t/*"])], string.Empty),
            ("./*/*", [("./*/*", ["./t/*"])], string.Empty),
            ("./a/*/", [("./*/*/", ["./t/*/"])], "./t/a/"),
            ("./*/*/b", [("./*/*/", ["./t/"])], "./t/b"),
            ("./ab", [("./ab*b", ["./o/*"])], "./o/b"),
        ];

        Assert.Equal(expected.Select(row => (row.Name, row.Files)), expected.Select(row => (row.Name, Files(row.Name, row.Exports))));
    }

    /// <summary>
    /// Of the keys that take a name, the one <c>comparePatternKeys</c> puts first is picked, however the package orders them:
    /// the one with the most before its <c>*</c>, that counted, a directory's key wholly before it; of two with as much the
    /// one with a <c>*</c>; and then the longer. It decides: where it gives the name nothing, no other key is asked.
    /// </summary>
    [Fact]
    public void OfTheKeysThatTakeAName_TheFirstInTypeScriptsOrderDecides()
    {
        (string Key, string[] Targets)[] exports =
        [
            ("./*", ["./all/*"]), ("./x/", ["./directory/"]), ("./x/*", ["./deep/*"]), ("./x/*.json", ["./json/*"]), ("./x/y*", ["./y/*"]),
            ("./library/", ["./tree/"]), ("./lib*", ["./s*"]), ("./none/*", []), ("./none/", ["./other/"]),
        ];
        (string Name, string Files)[] expected =
        [
            ("./z", "./all/z"), ("./x/z", "./deep/z"), ("./x/z.json", "./json/z"), ("./x/y.json", "./y/.json"), ("./library/b", "./tree/b"), ("./libb", "./sb"),
            ("./none/z", string.Empty), ("./x/../z", string.Empty),
        ];

        Assert.Equal(expected, expected.Select(row => (row.Name, Files(row.Name, exports))));
        Assert.Equal(expected, expected.Select(row => (row.Name, Files(row.Name, [.. exports.Reverse()]))));

        // As much before its * as the directory's key is long: the one with the * is first.
        Assert.Equal("./star/b", Files("./a/b", ("./a/", ["./directory/"]), ("./a*", ["./star*"])));
        Assert.Equal("./star/b", Files("./a/b", ("./a*", ["./star*"]), ("./a/", ["./directory/"])));
    }

    /// <summary>
    /// Of two keys TypeScript's order does not part - each as long up to its <c>*</c>, and as long - the one the package writes
    /// first is picked, as a sort that keeps their order leaves them: a name that holds a <c>*</c> is taken by one that begins it
    /// whole and by one whose <c>*</c> takes the rest. Of one key that takes a name both ways, its <c>*</c>'s is the way.
    /// </summary>
    [Fact]
    public void OfTwoKeysTypeScriptsOrderDoesNotPart_TheFirstWrittenIsPicked()
    {
        Assert.Equal("./begins/c", Files("./a*bc", ("./a*b", ["./begins/"]), ("./a*c", ["./star/*"])));
        Assert.Equal("./star/*b", Files("./a*bc", ("./a*c", ["./star/*"]), ("./a*b", ["./begins/"])));
        Assert.Equal("./star/*bx/", Files("./a*bxb", ("./a*b", ["./star/*/"])));
    }

    /// <summary>
    /// What a key's <c>*</c> stands for goes in each <c>*</c> of a target as it stands, its <c>$</c> among it, as Node and what
    /// follows it put it for code; where the lookup is TypeScript's own, as its <c>replace</c> puts a text: <c>$$</c> a
    /// <c>$</c>, <c>$&amp;</c> the <c>*</c>, and <c>$`</c> and <c>$'</c> what the target holds before that <c>*</c> and after it.
    /// What follows a directory's key is put after a target as it stands by both.
    /// </summary>
    [Fact]
    public void WhatAStarStandsFor_GoesInATargetAsItStands_AndAsJavaScriptReplacesATextForTypeScript()
    {
        (string Name, string Target, string Code, string TypeScript)[] expected =
        [
            ("./a$$b$&", "./src/*.js", "./src/a$$b$&.js", "./src/a$b*.js"),
            ("./x$`", "./a/*/*.j", "./a/x$`/x$`.j", "./a/x./a//x./a/*/.j"),
            ("./x$'", "./a/*/*.j", "./a/x$'/x$'.j", "./a/x/*.j/x.j.j"),
            ("./$1$", "./src/*", "./src/$1$", "./src/$1$"),
        ];

        static string Given(string name, string key, string target, bool sequences) => Assert.Single(new PackageExports([new ExtractExport(key, [target])], sequences: sequences).TargetsOf(name)).Named;

        Assert.Equal(expected, expected.Select(row => (row.Name, row.Target, Given(row.Name, "./*", row.Target, sequences: false), Given(row.Name, "./*", row.Target, sequences: true))));
        Assert.Equal("./d/a$$b", Given("./x/a$$b", "./x/", "./d/", sequences: true));
    }

    /// <summary>
    /// What a <c>*</c> stands for, and what follows a directory's key, holds no <c>.</c>, <c>..</c> or <c>node_modules</c>
    /// segment, with either separator, nor does a target after its <c>./</c>; a target begins <c>./</c>
    /// (<c>getLoadModuleFromTargetExportOrImport</c>).
    /// </summary>
    [Fact]
    public void ASegmentTypeScriptRefuses_GivesNoFile()
    {
        foreach (var refused in (string[])["./..", "./a/../b", "./a/./b", "./node_modules/b", "./a/node_modules", "./a\\..\\b"])
        {
            Assert.Equal((refused, string.Empty), (refused, Files(refused, ("./*", ["./all/*"]))));
        }

        Assert.Equal(string.Empty, Files("./x/../b", ("./x/", ["./d/"])));
        Assert.Equal("./all/.a/...", Files("./.a/...", ("./*", ["./all/*"])));
        Assert.Equal("./all/a/b", Files("./a\\b", ("./*", ["./all/*"])));

        (string Target, bool Taken)[] targets =
        [
            ("./a.json", true), ("./", true), ("./*/a*.json", true), ("./.a/b..c/node_modules2", true),
            ("a.json", false), ("../a.json", false), ("/a.json", false), (".\\a.json", false), (string.Empty, false),
            ("./../a.json", false), ("./a/../b.json", false), ("./a/./b.json", false), ("./node_modules/a.json", false), ("./a\\..\\b.json", false), ("./a/..", false),
        ];

        Assert.Equal(targets, targets.Select(row => (row.Target, PackageExports.IsTarget(row.Target))));
    }

    /// <summary>A path is tried as its lookup takes one of its ending, each in turn, and as none where it takes no such path; and no name gets one longer than any path, whatever makes it so.</summary>
    [Fact]
    public void AFile_IsTakenAsItsLookupTakesItsEnding_AndNoneLongerThanAnyPath()
    {
        ExtractEnding[] endings = [new([".json", ".d.ts", ".ts"], [".json"]), new([".css"], []), new([".js"], [".ts", ".js"])];

        Assert.Equal(
            ["./c/a.json", "./c/a.json", "./c/a.json", "./c/a.css", "./c/a.ts ./c/a.js", string.Empty],
            ((string[])["./c/a.json", "./c/a.d.ts", "./c/a.ts", "./c/a.css", "./c/a.js", "./c/a"]).Select(path => string.Join(' ', ExtractEnding.Files(endings, path))));

        // ./ and what the * stands for, as long as a path may be, and a character longer; and one that only each * of two makes so.
        var most = new string('a', CodeGraphIds.LongestPath - 2);
        Assert.Equal(CodeGraphIds.LongestPath, Files($"./{most}", ("./*", ["./*"])).Length);
        Assert.Equal(string.Empty, Files($"./{most}a", ("./*", ["./*"])));
        Assert.Equal(string.Empty, Files($"./{most[..^2]}", ("./*", ["./*/*"])));
        Assert.Equal(CodeGraphIds.LongestPath, Files($"./{most[..^2]}", ("./*", ["./*.j"])).Length);
        Assert.Equal(string.Empty, Files($"./{most[..^1]}", ("./*", ["./*.j"])));
        Assert.Equal(CodeGraphIds.LongestPath, Files($"./x/{most}", ("./x/", ["./"])).Length);
        Assert.Equal(string.Empty, Files($"./x/{most}a", ("./x/", ["./"])));
    }

    /// <summary>
    /// A path of code another file gives - a package's entry, what it exports, a project's mapping - is tried as a path the
    /// importing file itself writes is: the endings of its language (<see cref="NodePaths.Endings"/>) make of a path what
    /// <see cref="NodePaths.TriedGiven"/> tries it as, whatever it ends with - an ending told by its case, so one written <c>.JS</c> is
    /// the file itself first, not its source. To TypeScript's code a <c>.js</c> is its source, its declarations and then itself; to
    /// any other the file itself, as Node loads it, and what TypeScript tries after. Red where one order is asked for both.
    /// </summary>
    [Fact]
    public void APathOfCodeAnotherFileGives_IsTriedAsTheImportingFilesLanguageTriesOne()
    {
        string[] names = [".js", ".jsx", ".mjs", ".cjs", ".ts", ".d.ts", ".tsx", ".mts", ".cts", ".json", ".node", ".css", ".vue", ".svg", ".md", "/", string.Empty, ".base", "/index", "/index.js"];

        foreach (var path in names.Select(name => $"./src/x{name}"))
        {
            foreach (var typescript in (bool[])[true, false])
            {
                string[] tried = [.. ExtractEnding.Files(NodePaths.Endings(typescript), path)];

                Assert.Equal(NodePaths.TriedGiven(path, typescript), tried);
                Assert.Equal(NodePaths.Tried(path, typescript, node: true), tried.Take(NodePaths.Tried(path, typescript, node: true).Count()));
                Assert.Equal(NodePaths.Tried(path, typescript: true, node: true).Order(StringComparer.Ordinal), tried.Order(StringComparer.Ordinal));
            }
        }

        Assert.Equal(["./src/x.ts", "./src/x.tsx", "./src/x.d.ts", "./src/x.js"], ExtractEnding.Files(NodePaths.Endings(typescript: true), "./src/x.js"));
        Assert.Equal(["./src/x.js", "./src/x.ts", "./src/x.tsx", "./src/x.d.ts"], ExtractEnding.Files(NodePaths.Endings(typescript: false), "./src/x.js"));
        Assert.Equal("./src/x.JS", ExtractEnding.Files(NodePaths.Endings(typescript: true), "./src/x.JS").First());

        // A directory alone, the tree's root among them.
        Assert.Equal(["src/index.js", "index.js"], ((string[])["src/", "/"]).Select(path => NodePaths.FilesOf(path, typescript: false).First()));
        Assert.Equal(["src/index.ts", "index.ts"], ((string[])["src/", "/"]).Select(path => NodePaths.FilesOf(path, typescript: true).First()));
    }

    /// <summary>
    /// A name under a package is asked of what the package exports as it is written, its backslashes slashes
    /// (<see cref="NodePaths.Exported"/>) - and not at all where it is a package's name alone, where a path of its own
    /// follows the name, and where no package has it: the alias <c>@/</c>, a <c>#</c>, nothing before the <c>/</c>.
    /// </summary>
    [Fact]
    public void ANameUnderAPackage_IsAskedOfItsExports_AsItIsWritten()
    {
        (string Written, string? Asked)[] expected =
        [
            ("p/x.js", "exports:p/x.js"), ("@s/p/x/", "exports:@s/p/x/"), ("p/x\\y", "exports:p/x/y"), ("p/../x", "exports:p/../x"),
            ("p", null), ("p/", null), ("@s/p", null), ("@s/p/", null), ("p//x", null), ("p/C:/x", null), ("@/x/y", null), ("#x/y", null), ("/x/y", null), (string.Empty, null),
        ];

        Assert.Equal(expected, expected.Select(row => (row.Written, NodePaths.Exported(NodePaths.ExportsLookup, row.Written))));
        Assert.Equal("tsconfig:p/x", NodePaths.Exported(ConfigExtends.TypeScriptLookup, "p/x"));
    }

    /// <summary>
    /// A name is looked up in steps of its own characters and of the keys', never a key at a time: as many however many keys
    /// with a <c>*</c>, and text after it, the package writes besides the ones the name begins; and work linear in the keys,
    /// and in the name, where every key takes the name's beginning (each step counted, by <see cref="Work"/>).
    /// </summary>
    [Fact]
    public void AName_IsLookedUpInStepsOfItsCharacters_HoweverManyKeysThereAre()
    {
        static PackageExports Keys(int size) => new([.. Enumerable.Range(0, size).Select(at => new ExtractExport($"./{at:D3}/*.json", [$"./c{at:D3}/*.json"])), new ExtractExport("./k/*.json", ["./c/*.json"])]);
        static long Steps(PackageExports exports, string name, string file)
        {
            string[] files = [];
            var steps = Work.Counted(() => files = [.. exports.TargetsOf(name).Select(target => target.Named)]);

            Assert.Equal([file], files);
            return steps;
        }

        var steps = ((int[])[10, 20, 30]).Select(size => Steps(Keys(size), "./k/a.json", "./c/a.json")).ToArray();

        Assert.Equal([steps[0], steps[0], steps[0]], steps);

        // Every key takes the beginning: ./a*z, ./aa*z, ... of one more character each, the name of as many and a z.
        LinearWork.Holds(
            size =>
            {
                var exports = new PackageExports([.. Enumerable.Range(1, size).Select(at => new ExtractExport($"./{new string('a', at)}*z", [$"./{at}/*"]))]);
                var name = $"./{new string('a', size)}bz";
                return () => Assert.Equal([new PackageTarget($"./{size}/b", OfPackage: true)], exports.TargetsOf(name));
            },
            10,
            "a name every key begins");

        // The keys are read once, a step a character.
        LinearWork.Holds(size => () => Keys(size), 10, "the keys read");
    }

    /// <summary>
    /// What a package gives a name of its own is picked as what it exports is, each told by whether it is a file of the package or
    /// another package's name, its <c>*</c> what the name holds in its key's. Red where a package's name is told as a file.
    /// </summary>
    [Fact]
    public void ANameOfThePackagesOwn_GetsAFileOfIt_OrAPackagesName_EachToldAsWhatItIs()
    {
        var own = new PackageExports([new ExtractExport("#db", ["@acme/db", "./db"]), new ExtractExport("#on/*", ["@acme/*/on", "./on/*"])]);

        Assert.Equal([new PackageTarget("@acme/db", OfPackage: false), new PackageTarget("./db", OfPackage: true)], own.TargetsOf("#db"));
        Assert.Equal([new PackageTarget("@acme/a/b/on", OfPackage: false), new PackageTarget("./on/a/b", OfPackage: true)], own.TargetsOf("#on/a/b"));
        Assert.Empty(own.TargetsOf("#other"));
        Assert.Empty(own.TargetsOf("#on/../x"));
    }

    /// <summary>What <paramref name="exports"/> give <paramref name="name"/>, each in turn.</summary>
    private static string Files(string name, params (string Key, string[] Targets)[] exports)
        => string.Join(" | ", new PackageExports([.. exports.Select(export => new ExtractExport(export.Key, export.Targets))]).TargetsOf(name).Select(target => target.Named));
}
