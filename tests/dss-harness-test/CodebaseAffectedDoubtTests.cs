using DssHarness.Core.Codebase;

namespace DssHarness.Tests;

/// <summary>
/// What could not be told of what a change affects: each doubt with why, once, and none of them choosing a test but one of a changed file that could not be read - a file
/// no compiler could bind is named, and what its code names chooses nothing.
/// </summary>
public sealed class CodebaseAffectedDoubtTests
{
    internal const string Cart = "src/Shop/Cart.cs";
    internal const string Shop = "msbuild:src/Shop/Shop.csproj";
    private const string Sdk = "<Project Sdk=\"Microsoft.NET.Sdk\"></Project>\n";

    /// <summary>A test project built on the shop's, and one that is not.</summary>
    internal static readonly (string Path, string Text)[] Projects =
    [
        ("src/Shop/Shop.csproj", Sdk),
        ("tests/Shop/Shop.Tests.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup><ProjectReference Include=\"../../src/Shop/Shop.csproj\" /></ItemGroup></Project>\n"),
        ("tests/Shop/ShopTests.cs", "public class ShopTests { [Fact] public void Shops() { } }\n"),
        ("tests/Other/Other.Tests.csproj", Sdk),
        ("tests/Other/OtherTests.cs", "public class OtherTests { [Fact] public void Other() { } }\n"),
    ];

    /// <summary>
    /// A file or a declaration neither the view nor the one before it holds is a doubt, for nothing says
    /// what reached it; one either holds, and one the changes added, is none.
    /// </summary>
    [Fact]
    public void WhatTheViewDoesNotHold_IsADoubt_WhereNothingSaysWhatItWas()
    {
        var before = AffectedTree.Of([.. Projects, (Cart, "public class Cart { public void Add() { } public void Sum() { } }\n")]);
        var after = before.With((Cart, "public class Cart { public void Sum() { } }\n"));

        Assert.Equal(
            [$"unheld {Cart}: the graph holds no such file, and what reached it before is not known"],
            Doubts(before.Without(Cart).Affected(Cart)));
        Assert.Equal(
            [$"unheld csharp:Cart.Add(): the graph holds no such declaration, and what reached it before is not known"],
            Doubts(after.Affected(Cart, "csharp:Cart.Add()")));

        Assert.Empty(before.Affected(Cart, "csharp:Cart.Add()").Doubts);
        Assert.Empty(before.AffectedWithout(after, Cart, "csharp:Cart.Add()").Doubts);
        Assert.Empty(before.AffectedWithout(before.Without(Cart), Cart).Doubts);
        Assert.Empty(before.AffectedSince(after, new GraphAffecting(Cart) { Id = "csharp:Cart.Add()" }).Doubts);
        Assert.Empty(before.AffectedSince(before.Without(Cart), new GraphAffecting(Cart)).Doubts);
    }

    /// <summary>
    /// A change nothing says the before of is a doubt, though the view holds what it names: what it took
    /// away of what led there is not known. One of a record of several changes is known by that.
    /// </summary>
    [Fact]
    public void AChangeWithNoBefore_IsADoubt()
    {
        var tree = AffectedTree.Of([.. Projects, (Cart, "public class Cart { public void Add() { } }\n")]);
        var add = new GraphAffecting(Cart) { Id = "csharp:Cart.Add()" };
        var file = new GraphAffecting(Cart);

        Assert.Equal(
            [$"unheld csharp:Cart.Add(): what reached it before is not known", $"unheld {Cart}: what reached it before is not known"],
            Doubts(CodebaseAffected.Of(tree.Queries, [add, file], [])));
        Assert.Equal([$"unheld {Cart}: what reached it before is not known"], Doubts(CodebaseAffected.Of(tree.Queries, [add, file], [tree.Before(tree, add)])));
        Assert.Empty(Doubts(CodebaseAffected.Of(tree.Queries, [add, file], [tree.Before(tree, file), tree.Before(tree, file, add)])));
    }

    /// <summary>
    /// A changed file of code whose text the graph does not hold - a compiler or a reader failed, a program holds it, a link stands there - is a doubt in what words its state says, and every test of the project that builds
    /// it and of each built on it runs, and no other: nothing says what of it changed. A binary one, which only what reads it says anything of, is none.
    /// </summary>
    [Theory]
    [InlineData(CodeFileStates.Unreadable, "it is in no encoding", "the graph could not read it: it is in no encoding")]
    [InlineData(CodeFileStates.Ambiguous, null, "the graph holds it ambiguous")]
    [InlineData(CodeFileStates.Link, null, "it is a link, which the graph does not follow")]
    [InlineData(CodeFileStates.Generated, null, "it is generated code, which the graph does not link")]
    [InlineData(CodeFileStates.Binary, null, null)]
    public void AChangedFileTheGraphDoesNotRead_RunsEveryTestOfItsProjects_SayingWhy(string state, string? why, string? doubt)
    {
        var affected = AffectedTree.Of(Projects).Held(Cart, state, why).Affected(Cart);

        Assert.Equal(
            doubt is null ? [] : new[]
            {
                "lacking src/Shop/Shop.csproj: changed csharp that could not be read is bound to nothing here, so nothing says which tests the changes reach through it, and every test of 'src/Shop/Shop.csproj' and 'tests/Shop/Shop.Tests.csproj' runs: what stopped it is said of each file",
                $"notRead {Cart}: {doubt}",
            },
            Doubts(affected));
        Assert.Equal(doubt is null ? [] : new[] { "csharp:ShopTests.Shops()" }, AffectedTree.Named(affected.Tests));
        Assert.Empty(affected.Unbounded);
        Assert.Equal(doubt is null ? [] : new[] { "src/Shop/Shop.csproj" }, affected.Lacking.SelectMany(lack => lack.Unread));
    }

    /// <summary>
    /// The rule is of any language: a TypeScript file no reader read runs every test of its package alone; a project's file that was not read, and code no project the graph reads builds, leave a leg whole that may build
    /// their languages; a changed document chooses nothing, nor does a file that was not read and did not change.
    /// </summary>
    [Fact]
    public void AChangedFileOfAnyLanguageThatWasNotRead_RunsWhatItsProjectsMayHold()
    {
        var tree = AffectedTree.Of(
            [
                .. Projects,
                ("web/package.json", "{ \"name\": \"web\", \"devDependencies\": { \"vitest\": \"3.0.0\" } }\n"),
                ("web/cart.test.ts", "import { test } from 'vitest';\ntest('carts', () => { });\n"),
                ("web/other.test.ts", "import { test } from 'vitest';\ntest('others', () => { });\n"),
            ])
            .Held("web/cart.ts", CodeFileStates.Unreadable, "its reader failed");

        Assert.Equal(["typescript:web/cart.test.ts.'carts'", "typescript:web/other.test.ts.'others'"], AffectedTree.Named(tree.Affected("web/cart.ts").Tests).Order(StringComparer.Ordinal));
        Assert.Empty(tree.Affected("src/Shop/Shop.csproj").Lacking);

        Assert.Equal(["csharp", "razor"], Assert.Single(tree.Held("src/Shop/Shop.csproj", CodeFileStates.Unreadable, "held").Affected("src/Shop/Shop.csproj").Unstated).Languages.Order(StringComparer.Ordinal));
        Assert.Equal(["cpp"], Assert.Single(tree.Held("native/a.cpp", CodeFileStates.Unreadable, "held").Affected("native/a.cpp").Unstated).Languages);

        var document = tree.Held("web/notes.md", CodeFileStates.Unreadable, "held").Affected("web/notes.md");
        Assert.Equal(["notRead web/notes.md: the graph could not read it: held"], Doubts(document).Where(doubt => doubt.Contains("notes", StringComparison.Ordinal)));
        Assert.Empty(document.Tests);
    }

    /// <summary>A link of a document in a project taken whole says nothing of code that was not read, so no unit of another project is taken for one of its own.</summary>
    [Fact]
    public void ALinkOfADocument_IsNoCodeThatWasNotRead()
    {
        var lacking = AffectedTree.Of([.. Projects, (Cart, "public class Cart { }\n")])
            .Lacking(Cart, new ExtractLack("csharp", "its tool is not installed here") { Project = "src/Shop/Shop.csproj" })
            .Held("src/Shop/NOTES.md", CodeFileStates.Link)
            .Affected(Cart);

        Assert.Empty(Assert.Single(lacking.Lacking).Unread);
    }

    /// <summary>
    /// Code no implementation reads - in no language of theirs, or in one <c>codebaseGraph.languages</c> leaves out - is a
    /// doubt that names the language, and chooses no test. A file that is only read is none.
    /// </summary>
    [Fact]
    public void CodeNothingReads_IsADoubt_AndChoosesNoTest()
    {
        var go = AffectedTree.Of([.. Projects, ("src/Shop/main.go", "package main\n")]).Affected("src/Shop/main.go");

        Assert.Equal(["unreadLanguage src/Shop/main.go: it is Go, which no implementation of the graph reads, nor its tests"], Doubts(go));
        Assert.Empty(go.Unbounded);
        Assert.Empty(go.Tests);
        Assert.Equal(["src/Shop/main.go"], go.Untested.Select(change => change.Path));

        Assert.Equal(
            ["unreadLanguage src/Shop/run.py: codebaseGraph.languages leaves out what would read it: python"],
            Doubts(AffectedTree.Of(Projects).LeftOut("src/Shop/run.py").Affected("src/Shop/run.py")));

        var text = AffectedTree.Of([.. Projects, ("src/Shop/notes.txt", "text\n")]).Affected("src/Shop/notes.txt");

        Assert.Empty(text.Doubts);
        Assert.Equal(["src/Shop/notes.txt"], text.Untested.Select(change => change.Path));
    }

    /// <summary>
    /// What of a file was not read is a doubt of a change that may be of it: of the file's own, and of a declaration it
    /// stands in, but not of another - one doubt of a file, whatever changes meet it, with how many there are and the first.
    /// </summary>
    [Fact]
    public void WhatOfAFileIsNotRead_IsADoubtOfAChangeThatMayBeOfIt()
    {
        var tree = AffectedTree.Of(
        [
            .. Projects,
            (Cart, """
                public class Cart
                {
                    public void Add()
                    {
                #if SLOW
                        Wait();
                #endif
                    }

                    public void Sum() { }
                }

                #if OLD
                public class Old { }
                #endif
                """),
        ]);

        const string Reason = "code under a preprocessor branch the parse does not take";

        Assert.Equal([$"unreadCode {Cart}: 2 place(s) of it are not read in full, the first on line 6: {Reason}"], Doubts(tree.Affected(Cart)));
        Assert.Equal([$"unreadCode {Cart}: line 6 is not read in full: {Reason}"], Doubts(tree.Affected(Cart, "csharp:Cart.Add()")));
        Assert.Empty(tree.Affected(Cart, "csharp:Cart.Sum()").Doubts);

        var file = new GraphAffecting(Cart);
        var add = new GraphAffecting(Cart) { Id = "csharp:Cart.Add()" };
        var sum = new GraphAffecting(Cart) { Id = "csharp:Cart.Sum()" };
        var both = tree.Affected(sum, add, file);

        Assert.Single(both.Doubts);
        Assert.Equal([sum, add, file], both.Untested);
    }

    /// <summary>
    /// What a member of generated code the graph keeps out names is said from that member, as the project's compiler binds it,
    /// never by a name: a change of it reaches the test that calls the member, by a path that names it - through
    /// a call whose file never says the type what changed is in, and not where a file says that type's name alone, in a text or
    /// of a type of its own - and no other test of the project, nor of one built on it. A file of it that changed itself is still a doubt that names it, whoever bound it.
    /// </summary>
    [Fact]
    public void WhatBoundGeneratedCodeReaches_ReachesWhatCallsIt_AndTheFileItselfChangedIsADoubt()
    {
        var tree = AffectedTree.BoundByProjects(
        [
            ("src/Shop/Shop.csproj", new MsbuildProject().Text),
            (Cart, "public class Cart { public void Add() { } public void Sum() { } }\n"),
            ("src/Shop/Box.cs", "public class Box { public void Fill() { new Cart().Add(); } public void Empty() { } }\npublic static class Boxes { public static Box One() => new Box(); }\n"),
            ("src/Shop/Made.g.cs", "// <auto-generated/>\npublic class Made { public void Make() { Boxes.One().Fill(); } }\n"),
            ("src/Shop/Named.g.cs", "// <auto-generated/>\nnamespace Elsewhere { public class Box { public string Name() => \"Box\"; } }\n"),
            ("tests/Shop/Shop.Tests.csproj", new MsbuildProject { Packages = ["xunit.v3"], References = ["../../src/Shop/Shop.csproj"] }.Text),
            ("tests/Shop/ShopTests.cs", "using Xunit;\npublic class ShopTests { [Fact] public void Shops() => new Made().Make(); [Fact] public void None() { } }\n"),
            ("tests/Other/Other.Tests.csproj", new MsbuildProject { Packages = ["xunit.v3"] }.Text),
            ("tests/Other/OtherTests.cs", "using Xunit;\npublic class OtherTests { [Fact] public void Other() { } }\n"),
        ]);
        string[] shops = ["csharp:/Shop.Tests/ShopTests.Shops()"];

        var filled = tree.Affected("src/Shop/Box.cs", "csharp:/Shop/Box.Fill()");
        var added = tree.Affected(Cart, "csharp:/Shop/Cart.Add()");

        Assert.Equal(shops, AffectedTree.Named(filled.Tests));
        Assert.Equal(shops, AffectedTree.Named(added.Tests));
        Assert.Empty(filled.Doubts);
        Assert.Empty(added.Doubts);
        var made = CodeGraphGeneratedMember.Of("Shop", "M:Made.Make");
        var steps = AffectedTree.Said(added.PathOf(added.Tests.Single()));
        Assert.Equal(["Cart.Add changed", "Box.Fill calls Cart.Add", $"{made} calls Box.Fill", $"ShopTests.Shops tests {made}"], steps);

        // What it does not reach is nothing to it, though a file of it says the name of the type that holds it.
        foreach (var (path, id) in new[] { ("src/Shop/Box.cs", "csharp:/Shop/Box.Empty()"), (Cart, "csharp:/Shop/Cart.Sum()") })
        {
            var none = tree.Affected(path, id);

            Assert.Empty(none.Tests);
            Assert.Empty(none.Doubts);
        }

        var itself = tree.Affected("src/Shop/Made.g.cs");
        Assert.Equal("notRead src/Shop/Made.g.cs: it is generated code, which the graph does not link", Doubts(itself)[^1]);
        Assert.Equal(["csharp:/Shop.Tests/ShopTests.None()", .. shops], AffectedTree.Named(itself.Tests));
    }

    /// <summary>
    /// A project that reads a property a file of the build declares is reached by a change of it as what uses it, never as what
    /// compiles generated code that reaches it: it compiles none. Red where each use a project makes is said as its code's.
    /// </summary>
    [Fact]
    public void APropertyAProjectReads_ReachesItsTests_AsWhatTheProjectUses()
    {
        var tree = AffectedTree.Of(
            ("build/versions.props", "<Project><PropertyGroup><AppVersion>1</AppVersion></PropertyGroup></Project>\n"),
            ("tests/Shop/Shop.Tests.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"><Import Project=\"../../build/versions.props\" /><PropertyGroup><Version>$(AppVersion)</Version></PropertyGroup></Project>\n"),
            ("tests/Shop/ShopTests.cs", "public class ShopTests { [Fact] public void Shops() { } }\n"));

        var affected = tree.Affected("build/versions.props", "xml:build/versions.props#AppVersion");

        Assert.Equal(["csharp:ShopTests.Shops()"], AffectedTree.Named(affected.Tests));
        var said = string.Join('\n', AffectedTree.Said(affected.PathOf(affected.Tests.Single())));
        Assert.Contains(" uses AppVersion", said, StringComparison.Ordinal);
        Assert.DoesNotContain("generated code", said, StringComparison.Ordinal);
    }

    /// <summary>
    /// A file its resolver binds to nothing where its project binds others is named once, in its resolver's words, whatever
    /// changes, and chooses no test: neither one of its own, nor one that a name it writes would reach.
    /// </summary>
    [Fact]
    public void AFileBoundToNothing_IsNamedOnce_AndChoosesNoTest()
    {
        const string Why = "its project 'tests/Shop/Shop.Tests.csproj' is not restored: NU1101: Unable to find package xunit.";
        const string Tests = "tests/Shop/ShopTests.cs";
        const string Helper = "tests/Shop/Helper.cs";
        var tree = AffectedTree.Bound(
            ("src/Shop/Shop.csproj", Sdk),
            (Cart, "public class Cart\n{\n    public int Add(int item) => item;\n}\n"),
            ("tests/Shop/Shop.Tests.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup><ProjectReference Include=\"../../src/Shop/Shop.csproj\" /></ItemGroup></Project>\n"),
            (Tests, "public class ShopTests\n{\n    [Fact] public void Buys() => new Cart().Add(Helper.One());\n}\n\npublic class KeepTests\n{\n    [Fact] public void Keeps() { }\n}\n"),
            (Helper, "public static class Helper\n{\n    public static int One() => 1;\n}\n"),
            ("tests/Other/Other.Tests.csproj", Sdk),
            ("tests/Other/OtherTests.cs", "public class OtherTests\n{\n    [Fact] public void Other() { }\n}\n"))
            .Unbound(Tests, Why)
            .Unbound(Helper, Why);
        string[] doubts =
        [
            $"unbound {Helper}: it is bound by no build - {Why} - so what it names that is not bound chooses no test",
            $"unbound {Tests}: it is bound by no build - {Why} - so what it names that is not bound chooses no test",
        ];

        var add = new GraphAffecting(Cart) { Id = "csharp:/Tree/Cart.Add(int)" };
        var one = new GraphAffecting(Helper) { Id = "csharp:/Tree/Helper.One()" };

        foreach (var changes in new GraphAffecting[][] { [add], [one], [add, one] })
        {
            var changed = tree.Affected(changes);

            Assert.Empty(changed.Tests);
            Assert.Equal(doubts, Doubts(changed).Order(StringComparer.Ordinal));
            Assert.Empty(changed.Unbounded);
            Assert.Equal(changes, changed.Untested);
        }
    }

    private const string Sdkless = "the SDK is not installed here: install it";

    /// <summary>The tests <paramref name="affected"/> reaches, by the type and the name of each.</summary>
    private static IEnumerable<string> Tests(CodebaseAffected affected) => affected.Tests.Select(test => test.Qualified).Order(StringComparer.Ordinal);

    /// <summary>
    /// A library bound to nothing whole, whose tests are in another project, bound: a change of it runs every test of what is built
    /// on it, at any remove, and is said once with the projects taken whole; a project that is not built on it runs nothing for it,
    /// and says its own doubt as ever. A change that does not come to it runs none of them and says nothing of it. Red where a lacking project's
    /// change runs its own tests alone.
    /// </summary>
    [Fact]
    public void AChangeOfALibraryBoundToNothing_RunsEveryTestOfWhatIsBuiltOnIt_AndNoOthers()
    {
        const string Other = "tests/Other/OtherTests.cs";
        const string Mid = "src/Mid/Mid.cs";
        var lack = new ExtractLack("csharp", Sdkless) { Project = "src/Shop/Shop.csproj" };
        var tree = AffectedTree.Of(
            [
                .. Projects.Where(file => file.Path != "tests/Shop/Shop.Tests.csproj"),
                ("src/Mid/Mid.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup><ProjectReference Include=\"../Shop/Shop.csproj\" /></ItemGroup></Project>\n"),
                (Mid, "public class Mid { }\n"),
                ("tests/Shop/Shop.Tests.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup><ProjectReference Include=\"../../src/Mid/Mid.csproj\" /></ItemGroup></Project>\n"),
                (Cart, "public class Cart { public void Add() { } }\n"),
            ])
            .Lacking(Cart, lack)
            .Unbound(Other, "no project's build compiles it");
        var unbound = $"unbound {Other}: it is bound by no build - no project's build compiles it - so what it names that is not bound chooses no test";

        var affected = tree.Affected(Cart, "csharp:Cart.Add()");

        Assert.Equal(["ShopTests.Shops"], Tests(affected));
        Assert.Equal(
            [
                $"lacking src/Mid/Mid.csproj: csharp in 'src/Shop/Shop.csproj' is bound to nothing here, so nothing says which tests the changes reach through it, and every test of 'src/Mid/Mid.csproj', 'src/Shop/Shop.csproj' and 'tests/Shop/Shop.Tests.csproj' runs: {Sdkless}",
                unbound,
            ],
            Doubts(affected));
        Assert.Empty(affected.Untested);
        var reached = Assert.Single(affected.Lacking);
        Assert.Equal((lack, Mid + "," + Cart + ",tests/Shop/ShopTests.cs", "Cart,Mid,ShopTests"), (reached.Lack, string.Join(',', reached.Files.Where(file => file.EndsWith(".cs", StringComparison.Ordinal))), string.Join(',', reached.Types.Select(type => string.Join('+', type.Types)).Order(StringComparer.Ordinal))));
        Assert.Contains("is bound to nothing here", string.Join("; ", affected.PathOf(affected.Tests[0]).Select(step => step.Said)), StringComparison.Ordinal);

        // What is built on it is bound, and nothing of the library changed.
        var beside = tree.Affected(Mid);
        Assert.Empty(beside.Lacking);
        Assert.Equal([unbound], Doubts(beside));
        Assert.Empty(CodebaseAffected.Of(tree.Queries, [], []).Lacking);
    }

    /// <summary>
    /// A project of a language nothing reads - F#'s, Visual Basic's - between a library and what is tested: a change of the library comes to it, and nothing says what its code does
    /// with that, so every test of what is built on it runs, at any remove, said once with the project named; so of a change of its own project file. No test of a project beside
    /// it runs, nor of C# that stands below it, which it compiles none of, though a file above it adds code; and a change that comes to no such project says nothing of it.
    /// </summary>
    [Theory]
    [InlineData("src/Mid/Mid.fsproj", "F#")]
    [InlineData("src/Mid/Mid.vbproj", "Visual Basic")]
    public void AChangeThatComesToAProjectOfALanguageNothingReads_RunsEveryTestBuiltOnIt_AndNoOthers(string mid, string language)
    {
        const string Test = "tests/Shop/Shop.Tests.csproj";
        var tree = AffectedTree.Of(
            [
                .. Projects.Where(file => file.Path != Test),
                (mid, "<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup><ProjectReference Include=\"../Shop/Shop.csproj\" /></ItemGroup></Project>\n"),
                ("src/Directory.Build.targets", "<Project><ItemGroup><Compile Include=\"more/*.cs\" /></ItemGroup></Project>\n"),
                ("src/Mid/samples/StrayTests.cs", "public class StrayTests { [Fact] public void Stray() { } }\n"),
                (Test, $"<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup><ProjectReference Include=\"../../{mid}\" /></ItemGroup></Project>\n"),
                (Cart, "public class Cart { public void Add() { } }\n"),
            ]);
        var said = $"lacking {mid}: {language} is bound to nothing here, so nothing says which tests the changes reach through it, and every test of '{mid}' and '{Test}' runs: the graph reads no {language}, so what that code does with what it is given is not told";

        foreach (var affected in new[] { tree.Affected(Cart, "csharp:Cart.Add()"), tree.Affected(mid) })
        {
            Assert.Equal(["ShopTests.Shops"], Tests(affected));
            Assert.Equal([said], Doubts(affected));
            var reached = Assert.Single(affected.Lacking);
            Assert.Equal([mid], reached.Unread);
            Assert.Equal([CodeTestFrameworks.XUnit, CodeTestFrameworks.NUnit, CodeTestFrameworks.MSTest], reached.Frameworks);
        }

        var beside = tree.Affected("tests/Other/OtherTests.cs");
        Assert.Equal(["OtherTests.Other"], Tests(beside));
        Assert.Empty(beside.Doubts);
    }

    /// <summary>
    /// Such a project at the repository's root has every file below it, and is built of few: a change of one of its language, there or gone, of a resource, of a file an item of it names and of
    /// one it imports runs every test built on it, and a change of a workflow, a setting or a script that only stands there runs none.
    /// </summary>
    [Theory]
    [InlineData("Mid.fsproj", "Domain.fs", true)]
    [InlineData("Mid.fsproj", "src/Gone.FS", true)]
    [InlineData("Mid.fsproj", "Words.resx", true)]
    [InlineData("Mid.fsproj", "data/prices.yml", true)]
    [InlineData("Mid.fsproj", "Directory.Build.props", true)]
    [InlineData("Mid.fsproj", "Module.vb", false)]
    [InlineData("Mid.fsproj", ".github/workflows/ci.yml", false)]
    [InlineData("Mid.fsproj", ".editorconfig", false)]
    [InlineData("Mid.fsproj", "package.json", false)]
    [InlineData("Mid.fsproj", "tools/pack.ps1", false)]
    [InlineData("Mid.vbproj", "Module.vb", true)]
    [InlineData("Mid.vbproj", "Window.xaml", true)]
    [InlineData("Mid.vbproj", "Domain.fs", false)]
    [InlineData("Mid.vbproj", ".github/workflows/ci.yml", false)]
    public void AProjectOfALanguageNothingReadsAtTheRoot_IsChangedByWhatItIsBuiltOf_NotByWhatOnlyStandsBelowIt(string mid, string changed, bool runs)
    {
        const string Test = "tests/Shop/Shop.Tests.csproj";
        var tree = AffectedTree.Of(
            [
                .. Projects.Where(file => file.Path != Test),
                (mid, "<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup><Content Include=\"data/prices.yml\" /></ItemGroup></Project>\n"),
                (Test, $"<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup><ProjectReference Include=\"../../{mid}\" /></ItemGroup></Project>\n"),
                (Cart, "public class Cart { public void Add() { } }\n"),
                ("Directory.Build.props", "<Project><PropertyGroup><Nullable>enable</Nullable></PropertyGroup></Project>\n"),
                ("Domain.fs", "module Domain\n"), ("Module.vb", "Module Costs\nEnd Module\n"), ("Words.resx", "<root />\n"), ("Window.xaml", "<Window />\n"),
                ("data/prices.yml", "a: 1\n"), (".github/workflows/ci.yml", "on: push\n"), (".editorconfig", "root = true\n"), ("package.json", "{ \"name\": \"shop\" }\n"), ("tools/pack.ps1", "exit 0\n"),
            ]);

        // The properties come to the C# test projects below them by their own imports.
        Assert.Equal(!runs ? [] : changed == "Directory.Build.props" ? ["OtherTests.Other", "ShopTests.Shops"] : ["ShopTests.Shops"], Tests(tree.Affected(changed)));
    }

    /// <summary>
    /// A project bound to nothing as it was before a change, and bound with it, is taken whole for the change with what is built on it: what the
    /// change came to as the project was, nothing says. So too where it was bound to nothing with the change alike, and is bound by a later view, and
    /// where no project the graph reads holds its files. It is said as of a side of the change, and nothing else is taken; a change of a project beside it is none of it.
    /// </summary>
    [Fact]
    public void AProjectBoundToNothingBeforeTheChange_IsTakenWhole_SaidAsItWas()
    {
        var lack = new ExtractLack("csharp", Sdkless) { Project = "src/Shop/Shop.csproj" };
        var tree = AffectedTree.Of([.. Projects, (Cart, "public class Cart { public void Add() { } }\n")]);
        var before = tree.Lacking(Cart, lack);

        var affected = tree.AffectedSince(before, new GraphAffecting(Cart) { Id = "csharp:Cart.Add()" });

        Assert.Equal(["ShopTests.Shops"], Tests(affected));
        var reached = Assert.Single(affected.Lacking);
        Assert.Equal((lack with { OfASide = true }, "src/Shop/Shop.csproj,tests/Shop/Shop.Tests.csproj"), (reached.Lack, string.Join(',', reached.Projects)));
        Assert.Equal([$"lacking src/Shop/Shop.csproj: csharp in 'src/Shop/Shop.csproj' on a side of the change is bound to nothing here, so nothing says which tests the changes reach through it, and every test of 'src/Shop/Shop.csproj' and 'tests/Shop/Shop.Tests.csproj' runs: {Sdkless}"], Doubts(affected));

        // Bound to nothing on both sides: its lack is said once while it stands, and the record keeps it for the view that binds it.
        Assert.Equal(lack, Assert.Single(before.AffectedSince(before, new GraphAffecting(Cart)).Lacking).Lack);
        var kept = before.Before(before, new GraphAffecting(Cart));
        Assert.Equal(["ShopTests.Shops"], Tests(CodebaseAffected.Of(tree.Queries, [new GraphAffecting(Cart)], [kept])));

        // However many files a project holds, one of them tells it.
        const string Line = "src/Shop/Line.cs";
        var many = AffectedTree.Of([.. Projects, (Cart, "public class Cart { public void Add() { } }\n"), (Line, "public class Line { }\n")]).Lacking(Cart, lack).Lacking(Line, lack);
        Assert.Equal([Cart], Assert.Single(many.Before(many, new GraphAffecting(Line)).Lacking!).Files);

        // In no project the graph reads: said as nothing says what is built on it, once a later view binds it too.
        var alone = AffectedTree.Of((Cart, "public class Cart { public void Add() { } }\n"));
        var unread = alone.Lacking(Cart, new ExtractLack("csharp", Sdkless));
        var unstated = Assert.Single(CodebaseAffected.Of(alone.Queries, [new GraphAffecting(Cart)], [unread.Before(unread, new GraphAffecting(Cart))]).Unstated);
        Assert.Equal((Cart, true), (Assert.Single(unstated.Files), unstated.Lack.OfASide));

        Assert.Empty(tree.AffectedSince(before, new GraphAffecting("tests/Other/OtherTests.cs")).Lacking);
        Assert.Null(tree.Before(tree, new GraphAffecting(Cart)).Lacking);
    }

    /// <summary>
    /// A test project bound to nothing whole is taken whole where a project it is built on changed, a document of it not among
    /// what may be; and a library bound to nothing that no project is built on, and that has no test, is said, its change to reach no test.
    /// </summary>
    [Fact]
    public void AProjectBoundToNothing_IsTakenWhole_WhereWhatItIsBuiltOnChanged_AndOneWithNoTestIsSaid()
    {
        const string Suite = "tests/Shop/ShopTests.cs";
        (string, string)[] files = [.. Projects, (Cart, "public class Cart { public void Add() { } }\n"), ("src/Shop/README.md", "# Shop\n"), ("src/Lone/Lone.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"></Project>\n"), ("src/Lone/Lone.cs", "public class Lone { }\n")];
        var tree = AffectedTree.Of(files)
            .Lacking(Suite, new ExtractLack("csharp", Sdkless) { Project = "tests/Shop/Shop.Tests.csproj" })
            .Lacking("src/Lone/Lone.cs", new ExtractLack("csharp", Sdkless) { Project = "src/Lone/Lone.csproj" });

        var built = tree.Affected(Cart);
        Assert.Equal(["ShopTests.Shops"], Tests(built));
        Assert.Equal(["tests/Shop/Shop.Tests.csproj"], Assert.Single(built.Lacking).Projects);
        Assert.Empty(built.Untested);

        Assert.Empty(tree.Affected("src/Shop/README.md").Lacking);
        Assert.Empty(Tests(tree.Affected("tests/Other/OtherTests.cs")).Except(["OtherTests.Other"]));

        var lone = tree.Affected("src/Lone/Lone.cs");
        Assert.Empty(lone.Tests);
        Assert.Equal(["src/Lone/Lone.csproj"], Assert.Single(lone.Lacking).Projects);
        Assert.Equal(["src/Lone/Lone.cs"], lone.Untested.Select(change => change.Path));
    }

    /// <summary>
    /// A project whose reference a file it imports holds, or is by a value the build computes, may be built on a library bound to
    /// nothing: a change of the library takes it whole, saying so of it - each project that imports such a file, and none beside. One whose build tool told what it
    /// references is built on that alone, whatever its files do not tell. Red where the references the project files write are all that is followed.
    /// </summary>
    [Fact]
    public void AProjectWhoseFilesDoNotTellWhatItIsBuiltOn_IsTakenWholeWithALibraryBoundToNothing_UnlessItsBuildToolTold()
    {
        const string Props = "<Project><ItemGroup><ProjectReference Include=\"$(MSBuildThisFileDirectory)../src/Shop/Shop.csproj\" /></ItemGroup></Project>\n";
        const string Computed = "<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup><ProjectReference Include=\"$(ShopProject)\" /></ItemGroup></Project>\n";
        const string Alone = "alone/Alone.Tests.csproj", Test = "tests/Shop/Shop.Tests.csproj", Other = "tests/Other/Other.Tests.csproj", By = "by/By.Tests.csproj";
        var tree = AffectedTree.Of(
            [
                .. Projects.Where(file => file.Path != Test),
                (Test, Sdk), ("tests/Directory.Build.props", Props),
                (By, Computed), ("by/ByTests.cs", "public class ByTests { [Fact] public void By() { } }\n"),
                (Alone, Sdk), ("alone/AloneTests.cs", "public class AloneTests { [Fact] public void Alone() { } }\n"),
                (Cart, "public class Cart { public void Add() { } }\n"),
            ])
            .Lacking(Cart, new ExtractLack("csharp", Sdkless) { Project = "src/Shop/Shop.csproj" });

        var affected = tree.Affected(Cart, "csharp:Cart.Add()");

        Assert.Equal(["ByTests.By", "OtherTests.Other", "ShopTests.Shops"], Tests(affected));
        var reached = Assert.Single(affected.Lacking);
        Assert.Equal([By, "src/Shop/Shop.csproj", Other, Test], reached.Projects);
        Assert.Equal([By, Other, Test], reached.Unseen);
        Assert.Contains($"runs - '{By}', '{Other}' and '{Test}' as what they are built on is not all told by their project files: {Sdkless}", Assert.Single(affected.Doubts, doubt => doubt.Kind == GraphAffectedDoubts.Lacking).Why, StringComparison.Ordinal);

        var told = tree
            .Building(Test, new ExtractBuilt("csharp", [], []) { References = ["src/Shop/Shop.csproj"] })
            .Building(Other, new ExtractBuilt("csharp", [], []) { References = [] })
            .Building(By, new ExtractBuilt("csharp", [], []) { References = [] })
            .Affected(Cart, "csharp:Cart.Add()");

        Assert.Equal(["ShopTests.Shops"], Tests(told));
        Assert.Empty(Assert.Single(told.Lacking).Unseen);

        // Nothing of the library changed: what may be built on it is as any project.
        Assert.Empty(tree.Affected("alone/AloneTests.cs").Lacking);
    }

    /// <summary>
    /// A submodule that moves, which no project stands above, runs the tests of each project whose build compiled a file of it, whatever its files say, and of each that imports a file that takes one in - and none of a project that builds
    /// by a folder whose name only begins alike. Red where only the project files' own items are looked at.
    /// </summary>
    [Theory]
    [InlineData("vendor/Lib/Rate.cs", "<Project />\n", true)]
    [InlineData("vendors/Rate.cs", "<Project />\n", false)]
    [InlineData(null, "<Project><ItemGroup><Compile Include=\"$(MSBuildThisFileDirectory)../../vendor/Lib/*.cs\" /></ItemGroup></Project>\n", true)]
    [InlineData(null, "<Project><ItemGroup><Compile Include=\"$(MSBuildThisFileDirectory)../../vendors/*.cs\" /></ItemGroup></Project>\n", false)]
    public void ASubmoduleThatMoves_RunsTheTestsOfWhatIsBuiltOfItsFiles(string? compiled, string imported, bool runs)
    {
        const string Test = "tests/Shop/Shop.Tests.csproj", Submodule = "vendor";
        var tree = AffectedTree.Of([.. Projects.Where(file => file.Path != Test), (Test, Sdk), ("tests/Shop/Directory.Build.props", imported)])
            .Building(Test, new ExtractBuilt("csharp", [], compiled is null ? [] : [compiled]) { References = [] });

        var affected = CodebaseAffected.Of(tree.Queries, [new GraphAffecting(Submodule)], [], [new GraphAffectedDoubt(GraphAffectedDoubts.Untold, Submodule, "it is a repository of its own") { Below = true }]);

        Assert.Equal(runs ? ["ShopTests.Shops"] : [], Tests(affected));
    }

    /// <summary>
    /// What builds by a file below each submodule that moved is found by where the submodule's paths begin, so ten more
    /// that nothing builds by do not have every project looked at ten times more. Red where each submodule is held against each project.
    /// </summary>
    [Fact]
    public void TenSubmodulesMoreThatMove_DoNotHaveEachProjectLookedAtAgain()
    {
        const int Projects = 80;
        var tree = AffectedTree.Of([.. Enumerable.Range(0, Projects).Select(at => ($"apps/a{at}/a{at}.csproj", Sdk))]);

        for (var at = 0; at < Projects; at++)
        {
            tree = tree.Building($"apps/a{at}/a{at}.csproj", new ExtractBuilt("csharp", [], [$"vendor{at}/Rate.cs"]) { References = [] });
        }

        long Steps(int moved)
        {
            string[] submodules = [.. Enumerable.Range(0, moved).Select(at => $"elsewhere{at}")];
            var queries = tree.Queries;

            return DssHarness.Core.Work.Counted(() => _ = CodebaseAffected.Of(
                queries,
                [.. submodules.Select(path => new GraphAffecting(path))],
                [],
                [.. submodules.Select(path => new GraphAffectedDoubt(GraphAffectedDoubts.Untold, path, "it is a repository of its own") { Below = true })]));
        }

        Steps(1);
        var (ten, twenty) = (Steps(10), Steps(20));

        Assert.InRange(twenty - ten, 1L, 10L * Projects / 2);
    }

    /// <summary>
    /// A Python project is built on another whose name it writes among its dependencies, in any spelling Python takes for it, and on one a
    /// module of which its code imports, though it writes no dependency; one that does neither is not. So a change of the
    /// other, bound to nothing, takes those whole. Red where a Python project's dependents are none.
    /// </summary>
    [Fact]
    public void APythonProjectBoundToNothing_TakesWholeEachThatDependsOnItByName_AndEachThatImportsIt_AndNoOther()
    {
        const string Library = "lib/shoplib/cart.py";
        var tree = AffectedTree.Of(
            ("lib/pyproject.toml", "[project]\nname = \"Shop_Lib\"\n"),
            ("lib/shoplib/__init__.py", ""),
            (Library, "def total():\n    return 1\n"),
            ("app/pyproject.toml", "[project]\nname = \"app\"\ndependencies = [\"shop.lib>=1.0; python_version > '3.8'\"]\n"),
            ("app/tests/test_app.py", "def test_app():\n    assert True\n"),
            ("cli/pyproject.toml", "[project]\nname = \"cli\"\n"),
            ("cli/tests/test_cli.py", "from shoplib import cart\n\ndef test_cli():\n    assert cart\n"),
            ("cli/tests/test_help.py", "def test_help():\n    assert True\n"),
            ("other/pyproject.toml", "[project]\nname = \"other\"\ndependencies = [\"shop-lib-extra\"]\n"),
            ("other/tests/test_other.py", "def test_other():\n    assert True\n"))
            .Lacking(Library, new ExtractLack("python", "Python is not installed here: install it") { Project = "lib/pyproject.toml" });

        var affected = tree.Affected(Library);

        Assert.Equal(["app/tests/test_app.py", "cli/tests/test_cli.py", "cli/tests/test_help.py"], affected.Tests.Select(test => test.Path).Order(StringComparer.Ordinal));
        Assert.Equal(["app/pyproject.toml", "cli/pyproject.toml", "lib/pyproject.toml"], Assert.Single(affected.Lacking).Projects);
        Assert.Empty(tree.Affected("other/tests/test_other.py").Lacking);
    }

    /// <summary>
    /// A Python project is built on each its requirements.txt installs from a directory of the tree, whatever that one is called, and a change of
    /// the other, bound to nothing, takes it whole, and what is built on it; one whose requirements name the other by its name alone, or a directory of no project, is not. Never a link:
    /// bound, the other takes nothing. Red where a requirements.txt says nothing of what a project is built on.
    /// </summary>
    [Fact]
    public void APythonProjectBoundToNothing_TakesWholeEachWhoseRequirementsInstallItFromItsDirectory_AndNoOther()
    {
        const string Library = "libs/shop/shoplib/cart.py";
        (string, string)[] files =
        [
            ("libs/shop/pyproject.toml", "[project]\nname = \"shop-lib\"\n"),
            ("libs/shop/shoplib/__init__.py", ""),
            (Library, "def total():\n    return 1\n"),
            ("app/pyproject.toml", "[project]\nname = \"app\"\n"),
            ("app/requirements.txt", "requests\n-e ../libs/shop[dev]\n"),
            ("app/tests/test_app.py", "def test_app():\n    assert True\n"),
            ("cli/setup.cfg", "[metadata]\nname = cli\n"),
            ("cli/requirements.txt", "app @ file:../app\n"),
            ("cli/tests/test_cli.py", "def test_cli():\n    assert True\n"),
            ("other/pyproject.toml", "[project]\nname = \"other\"\n"),
            ("other/requirements.txt", "shop-lib\n../libs\n"),
            ("other/tests/test_other.py", "def test_other():\n    assert True\n"),
        ];
        var tree = AffectedTree.Of(files).Lacking(Library, new ExtractLack("python", "Python is not installed here: install it") { Project = "libs/shop/pyproject.toml" });

        var affected = tree.Affected(Library);

        Assert.Equal(["app/tests/test_app.py", "cli/tests/test_cli.py"], affected.Tests.Select(test => test.Path).Order(StringComparer.Ordinal));
        Assert.Equal(["app/pyproject.toml", "cli/setup.cfg", "libs/shop/pyproject.toml"], Assert.Single(affected.Lacking).Projects);
        Assert.Empty(AffectedTree.Of(files).Affected(Library).Tests);
    }

    /// <summary>
    /// A requirements.txt says of its project what one it takes in with -r installs; and where that is a file of another name, or a path is told by a variable or from the root of the
    /// disk, that the project may be built on any other of its kind. Another machine's address says neither. Red where such a line is passed over in silence.
    /// </summary>
    [Theory]
    [InlineData("-r ../common/requirements.txt\n", true)]
    [InlineData("--requirement=../common/requirements.txt\n", true)]
    [InlineData("-r base.txt\n", true)]
    [InlineData("${LIBS}/shop\n", true)]
    [InlineData("-e /srv/shop\n", true)]
    [InlineData("-r https://example.org/requirements.txt\nrequests\n", false)]
    public void ARequirementsFileThatTakesInAnother_SaysWhatThatInstalls_OrThatItIsNotTold(string requirements, bool taken)
    {
        const string Library = "libs/shop/shoplib/cart.py";
        var tree = AffectedTree.Of(
            ("libs/shop/pyproject.toml", "[project]\nname = \"shop-lib\"\n"),
            ("libs/shop/shoplib/__init__.py", ""),
            (Library, "def total():\n    return 1\n"),
            ("common/requirements.txt", "-e ../libs/shop\n"),
            ("app/pyproject.toml", "[project]\nname = \"app\"\n"),
            ("app/requirements.txt", requirements),
            ("app/tests/test_app.py", "def test_app():\n    assert True\n"))
            .Lacking(Library, new ExtractLack("python", "Python is not installed here: install it") { Project = "libs/shop/pyproject.toml" });

        Assert.Equal(taken ? ["app/tests/test_app.py"] : [], tree.Affected(Library).Tests.Select(test => test.Path));
    }

    /// <summary>
    /// Of two TypeScript projects under one npm package, one bound to nothing: a change of the other, bound, takes nothing whole, as
    /// the package both are of is not bound to nothing for it; and a change of the first takes the first whole, and what is built on the package, but
    /// not the other. Red where each project that holds a file bound to nothing is taken for one.
    /// </summary>
    [Fact]
    public void AProjectOfAnotherKind_ThatHoldsAProjectBoundToNothing_IsPassedThrough_AndNotTakenWhole()
    {
        const string First = "shop/apps/a/a.ts", Second = "shop/apps/b/b.ts";
        var tree = AffectedTree.Of(
            ("shop/package.json", "{ \"name\": \"shop\" }\n"),
            ("shop/apps/a/tsconfig.json", "{}\n"),
            (First, "export function a() { return 1; }\n"),
            ("shop/apps/b/tsconfig.json", "{}\n"),
            (Second, "export function b() { return 1; }\n"),
            ("web/package.json", "{ \"name\": \"web\", \"dependencies\": { \"shop\": \"file:../shop\" } }\n"),
            ("web/web.ts", "export function web() { return 1; }\n"))
            .Lacking(First, new ExtractLack("typescript", "node is not installed here: install it") { Project = "shop/apps/a/tsconfig.json" });

        Assert.Empty(tree.Affected(Second).Lacking);
        Assert.Equal(["shop/apps/a/tsconfig.json", "web/package.json"], Assert.Single(tree.Affected(First).Lacking).Projects);
    }

    /// <summary>
    /// Where no project the graph reads holds a file bound to nothing, nothing says what is built on it: a change of it is said
    /// once, with its language, for the legs that may run what is (<see cref="CodebaseAffected.Unstated"/>), and leaves no test of itself; a change of a project beside it says nothing.
    /// </summary>
    [Fact]
    public void AChangeOfAFileInNoProject_BoundToNothing_IsSaidForTheLegsThatMayRunWhatIsBuiltOnIt()
    {
        var lack = new ExtractLack("python", "Python is not installed here: install it");
        var tree = AffectedTree.Of([.. Projects, (Cart, "public class Cart { public void Add() { } }\n"), ("tools/a.py", "def a():\n    pass\n"), ("tools/b.py", "def b():\n    pass\n")])
            .Lacking("tools/a.py", lack)
            .Lacking("tools/b.py", lack);

        var affected = tree.Affected("tools/a.py");

        Assert.Equal(
            "lacking tools/a.py: python is bound to nothing here, it changed, and no project file the graph reads says what is built on it, and nothing here tells what uses it: every test runs of a leg that builds python, or whose project's folder holds it, and of no other: Python is not installed here: install it",
            Assert.Single(Doubts(affected)));
        Assert.Empty(affected.Unbounded);
        Assert.Empty(affected.Untested);
        var unstated = Assert.Single(affected.Unstated);
        Assert.Equal((lack, "tools/a.py", "python"), (unstated.Lack, Assert.Single(unstated.Files), Assert.Single(unstated.Languages)));
        Assert.Equal(["tools/a.py"], Assert.Single(tree.Affected("tools/a.py").Unstated).Files);
        Assert.Empty(tree.Affected(Cart).Unstated);
        Assert.Empty(tree.Affected(Cart).Lacking);
    }

    /// <summary>
    /// A file of a language whose tool is lacking, that a C# project takes in as data and no project of its own builds, leaves that project's own changes as they are: a change of the
    /// project's code runs the tests that reach it, and none for the lack. A change of the file itself is said, for the legs that may run what is of its language. Red where one script
    /// embedded in a project runs every test of it, and of each built on it, at each change.
    /// </summary>
    [Theory]
    [InlineData("python", "run.py", "def a():\n    pass\n")]
    [InlineData("php", "run.php", "<?php\nfunction a() { }\n")]
    [InlineData("dart", "run.dart", "void a() {}\n")]
    [InlineData("typescript", "run.ts", "export function a() { }\n")]
    [InlineData("javascript", "run.js", "export function a() { }\n")]
    [InlineData("vue", "run.vue", "<script setup>\nconst a = 1\n</script>\n<template><p>{{ a }}</p></template>\n")]
    [InlineData("cpp", "run.cpp", "void a() {}\n")]
    [InlineData("c", "run.c", "void a(void) {}\n")]
    public void AFileOfALanguageThatIsLacking_WhichACSharpProjectEmbeds_LeavesTheProjectsOwnChangesAsTheyAre(string language, string name, string text)
    {
        var script = $"src/Shop/Scripts/{name}";
        var lack = new ExtractLack(language, "its tool is not installed here: install it");
        var tree = AffectedTree.Of(
            [
                .. Projects.Where(file => file.Path is not ("src/Shop/Shop.csproj" or "tests/Shop/ShopTests.cs")),
                ("src/Shop/Shop.csproj", $"<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup><EmbeddedResource Include=\"Scripts\\{name}\" /></ItemGroup></Project>\n"),
                ("tests/Shop/ShopTests.cs", "public class ShopTests { [Fact] public void Shops() { new Cart().Add(); } [Fact] public void Beside() { } }\n"),
                (Cart, "public class Cart { public void Add() { } }\n"),
                (script, text),
            ])
            .Lacking(script, lack);

        var affected = tree.Affected(Cart, "csharp:Cart.Add()");
        Assert.Equal(["ShopTests.Shops"], Tests(affected));
        Assert.Empty(affected.Doubts);

        var changed = tree.Affected(script);
        Assert.Empty(changed.Lacking);
        var unstated = Assert.Single(changed.Unstated);
        Assert.Equal((lack, script), (unstated.Lack, Assert.Single(unstated.Files)));

        // A program is linked of C and of C++ alike, so a lack of either leaves a change of the other untold too.
        Assert.Equal(language is "c" or "cpp" ? ["c", "cpp"] : [language], unstated.Languages.Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// Files their resolver bound to nothing are each named once however many changes are asked of, in work linear in the files
    /// and the changes, never one times the other. Red where each change names every such file anew.
    /// </summary>
    [Fact]
    public void ManyFilesBoundToNothing_AreNamedInWorkLinearInThemAndTheChanges()
        => LinearWork.Holds(
            many =>
            {
                static string Path(int at) => $"src/Shop/File{at}.cs";
                var tree = AffectedTree.Bound([("src/Shop/Shop.csproj", Sdk), .. Enumerable.Range(0, many).Select(at => (Path(at), $"public class Type{at} {{ }}\n"))]);

                foreach (var at in Enumerable.Range(0, many))
                {
                    tree = tree.Unbound(Path(at), "its project is not restored");
                }

                GraphAffecting[] changes = [.. Enumerable.Range(0, many).Select(at => new GraphAffecting(Path(at)) { Id = $"csharp:/Tree/Type{at}" })];
                _ = tree.Affected(changes);

                return () => Assert.Equal(many, tree.Affected(changes).Doubts.Count);
            },
            20,
            "as many files bound to nothing as changes");

    /// <summary>
    /// A file some builds of its project bind while another does not compile is bound as they bind it: a test its links reach is
    /// affected, none by what only the other build's code may name, and the file is named, with why, where it is what changed.
    /// </summary>
    [Fact]
    public void AFileBoundInPart_ChoosesByItsLinksAlone_AndIsNamedWhereItChanged()
    {
        const string Why = "its build for net48 is not compiled: its source 'Old.cs' is not there";
        const string Tests = "tests/Shop/ShopTests.cs";
        var tree = AffectedTree.Bound(
            ("src/Shop/Shop.csproj", Sdk),
            (Cart, "public class Cart\n{\n    public int Add(int item) => item;\n}\n"),
            ("tests/Shop/Shop.Tests.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup><ProjectReference Include=\"../../src/Shop/Shop.csproj\" /></ItemGroup></Project>\n"),
            (Tests, "public class ShopTests\n{\n    [Fact] public void Buys() => new Cart().Add(1);\n}\n\npublic class KeepTests\n{\n    [Fact] public void Keeps() { }\n}\n"),
            ("tests/Other/Other.Tests.csproj", Sdk),
            ("tests/Other/OtherTests.cs", "public class OtherTests\n{\n    [Fact] public void Other() { }\n}\n"))
            .Rebound(Tests, extract => extract with { Dynamic = [new ExtractDynamic(1, Why, CodeGraphResolverMarks.PartlyBound), .. extract.Dynamic] });

        var changed = tree.Affected(Cart, "csharp:/Tree/Cart.Add(int)");

        Assert.Equal(["csharp:/Tree/ShopTests.Buys()"], AffectedTree.Named(changed.Tests));
        Assert.Empty(changed.Doubts);
        Assert.Equal(
            [$"unbound {Tests}: it is bound in part - {Why} - so what it names that is not bound chooses no test"],
            Doubts(tree.Affected(Tests)));
        Assert.Equal(
            [new ExtractDynamic(1, "its project 'tests/Shop/Shop.Tests.csproj' is not compiled: gone", CodeGraphResolverMarks.Unbound)],
            tree.Unbound(Tests, "its project 'tests/Shop/Shop.Tests.csproj' is not compiled: gone").Queries.ExtractOf(Tests)!.Dynamic);
    }

    /// <summary>
    /// A bound fixture is what it is of alone: one whose code the compiler cannot bind is refused, its words said, so no doubt
    /// of an error it holds by chance stands in what a row asks - but where its error is what the row is of.
    /// </summary>
    [Fact]
    public void ABoundFixtureInError_IsRefused_ButWhereItsErrorIsWhatTheRowIsOf()
    {
        const string Bad = "public static class Bad\n{\n    public static void Go() => Missing();\n}\n";

        var refused = Assert.Throws<InvalidOperationException>(() => AffectedTree.Bound(("src/Bad.cs", Bad)));

        Assert.Contains("src/Bad.cs:3: ", refused.Message, StringComparison.Ordinal);
        Assert.Contains("CS0103", refused.Message, StringComparison.Ordinal);
        Assert.Contains(AffectedTree.BoundInError(("src/Bad.cs", Bad)).Queries.ExtractOf("src/Bad.cs")!.Dynamic, mark => mark.Kind == CodeGraphResolverMarks.InError);
    }

    /// <summary>
    /// A reference its compiler finds in error is linked to nothing, so it chooses no test: the card of its declaration says it, in
    /// the compiler's words.
    /// </summary>
    [Fact]
    public void AReferenceInError_ChoosesNoTest_AndItsDeclarationsCardSaysIt()
    {
        const string Tests = "tests/Shop/ShopTests.cs";
        var tree = AffectedTree.BoundInError(
            ("src/Shop/Shop.csproj", Sdk),
            (Cart, "public class Cart\n{\n    public int Add(int item) => item;\n}\n"),
            ("tests/Shop/Shop.Tests.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup><ProjectReference Include=\"../../src/Shop/Shop.csproj\" /></ItemGroup></Project>\n"),
            (Tests, "public class ShopTests\n{\n    [Fact] public void Buys() => new Cart().Ad(1);\n\n    [Fact] public void Keeps() { }\n}\n"),
            ("tests/Other/Other.Tests.csproj", Sdk),
            ("tests/Other/OtherTests.cs", "public class OtherTests\n{\n    [Fact] public void Other() { }\n}\n"));
        var why = Assert.Single(tree.Queries.ExtractOf(Tests)!.Dynamic, mark => mark.Kind == CodeGraphResolverMarks.InError).Why;

        var changed = tree.Affected(Cart, "csharp:/Tree/Cart.Add(int)");

        Assert.StartsWith("the compiler cannot bind 'Ad': CS1061: ", why, StringComparison.Ordinal);
        Assert.Empty(changed.Tests);
        Assert.Empty(changed.Doubts);
        Assert.Equal([$"line 3: {why}"], tree.Queries.UnreadOf(tree.Queries.Card("csharp:/Tree/ShopTests.Buys()")));
    }

    /// <summary>
    /// A reference bound to a declaration of the repository no file of the graph holds - its resolver's target the link finds no
    /// node of, or a mark its binder made naming the file - chooses no test, and is no external call: the card says it.
    /// </summary>
    [Fact]
    public void AReferenceBoundToWhatTheGraphHoldsNoNodeOf_ChoosesNoTest_AndTheCardSaysIt()
    {
        const string Tests = "tests/Shop/ShopTests.cs";
        const string Why = "the compiler binds 'Add' to a declaration of src/Shop/Cart.cs the graph holds no node of";
        var tree = AffectedTree.Bound(
            ("src/Shop/Shop.csproj", Sdk),
            (Cart, "public class Cart\n{\n    public int Add(int item) => item;\n}\n"),
            ("tests/Shop/Shop.Tests.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup><ProjectReference Include=\"../../src/Shop/Shop.csproj\" /></ItemGroup></Project>\n"),
            (Tests, "public class ShopTests\n{\n    [Fact] public void Buys() => new Cart().Add(1);\n\n    [Fact] public void Keeps() { }\n}\n"),
            ("src/Other/Other.csproj", Sdk),
            ("src/Other/Far.cs", "public class Far\n{\n}\n"));
        var signed = tree.Rebound(Tests, extract => extract with { References = [.. extract.References.Select(reference => reference.Name == "Add" ? reference with { Targets = ["csharp:/Tree/Gone.Add(int)"] } : reference)] });
        var marked = tree.Rebound(Tests, extract => extract with
        {
            References = [.. extract.References.Select(reference => reference.Name == "Add" ? reference with { Targets = [] } : reference)],
            Dynamic = [.. extract.Dynamic, new ExtractDynamic(3, Why, CodeGraphResolverMarks.Unplaced)],
        });

        Assert.Empty(signed.Affected(Cart, "csharp:/Tree/Cart.Add(int)").Tests);
        Assert.Equal(
            ["line 3: a name its resolver bound to a declaration of the repository no file of the graph holds"],
            signed.Queries.UnreadOf(signed.Queries.Card("csharp:/Tree/ShopTests.Buys()")));

        Assert.Empty(marked.Affected(Cart, "csharp:/Tree/Cart.Add(int)").Tests);
        Assert.Equal([$"line 3: {Why}"], marked.Queries.UnreadOf(marked.Queries.Card("csharp:/Tree/ShopTests.Buys()")));
    }

    /// <summary>
    /// A doubt given of what could not be told is said beside the changes, once for each file: one of a file of code runs every test of what builds it and of what is built on that, and takes none
    /// away. Only one of no file leaves every test to run, and then no change is one with no test.
    /// </summary>
    [Fact]
    public void ADoubtGivenOfWhatCouldNotBeTold_AddsNoTest_AndOnlyOneOfNoFile_LeavesEveryTestToRun()
    {
        var tree = AffectedTree.Of(
        [
            .. Projects,
            (Cart, "public class Cart { public void Add() { } }\n"),
            ("src/Shop/Box.cs", "public class Box { public void Fill() { } }\n"),
            ("tests/Shop/BoxTests.cs", "public class BoxTests { [Fact] public void Fills() { var box = new Box(); box.Fill(); } }\n"),
        ]);

        var add = new GraphAffecting(Cart) { Id = "csharp:Cart.Add()" };
        var fill = new GraphAffecting("src/Shop/Box.cs") { Id = "csharp:Box.Fill()" };
        var cart = new GraphAffectedDoubt(GraphAffectedDoubts.Untold, Cart, "a side of it could not be read");
        var affected = CodebaseAffected.Of(tree.Queries, [add, fill], [tree.Before(tree, add, fill)], [cart, cart with { Why = "it could not be kept" }]);

        Assert.Equal([GraphAffectedDoubts.Lacking, GraphAffectedDoubts.Untold], affected.Doubts.Select(doubt => doubt.Kind));
        Assert.Equal($"untold {Cart}: a side of it could not be read", Doubts(affected)[1]);
        Assert.Equal(["csharp:BoxTests.Fills()", "csharp:ShopTests.Shops()"], AffectedTree.Named(affected.Tests));
        Assert.Empty(affected.Unbounded);
        Assert.Empty(affected.Untested);

        var anywhere = new GraphAffectedDoubt(GraphAffectedDoubts.Untold, string.Empty, "the agent could not be weighed");
        var whole = CodebaseAffected.Of(tree.Queries, [add, fill], [tree.Before(tree, add, fill)], [anywhere]);

        Assert.Equal(whole.Doubts, whole.Unbounded);
        Assert.Equal(["csharp:BoxTests.Fills()"], AffectedTree.Named(whole.Tests));
        Assert.Empty(whole.Untested);

        // With no change, the doubts given are all there is.
        var given = CodebaseAffected.Of(tree.Queries, [], [], [cart, anywhere]);

        Assert.Equal([$"untold {Cart}: a side of it could not be read", "untold : the agent could not be weighed"], Doubts(given));
        Assert.Equal([given.Doubts[1]], given.Unbounded);
        Assert.Empty(given.Tests);
    }

    /// <summary>
    /// A file's projects are the nearest above it of the kinds that build its language, whatever others stand nearer, with
    /// each that takes it in: none for code that only a build the graph does not read builds, and of any kind for data.
    /// </summary>
    [Theory]
    [InlineData("web/app/Gone.cs", "msbuild:web/Web.csproj")]
    [InlineData("web/app/gone.ts", "npm:web/app/package.json")]
    [InlineData("web/app/gone.cpp", "")]
    [InlineData("web/app/gone.json", "msbuild:web/Web.csproj,npm:web/app/package.json")]
    [InlineData("shared/Taken.cs", "msbuild:web/Web.csproj")]
    public void AFilesProjects_AreOfTheKindsThatBuildItsLanguage(string path, string projects)
    {
        var tree = AffectedTree.Of(
            ("web/Web.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup><Compile Include=\"../shared/Taken.cs\" /></ItemGroup></Project>\n"),
            ("web/app/package.json", "{ \"name\": \"app\" }\n"),
            ("shared/Taken.cs", "public class Taken { }\n"));

        Assert.Equal(projects.Split(',', StringSplitOptions.RemoveEmptyEntries), tree.Queries.Affecting.ProjectsOf(path));
    }

    /// <summary>Every kind of doubt is listed once.</summary>
    [Fact]
    public void EveryKindOfDoubt_IsListedOnce()
        => Assert.Equal(["unheld", "notRead", "unreadLanguage", "unreadCode", "untold", "unbound", "unboundName", "lacking"], GraphAffectedDoubts.All);

    /// <summary>Each doubt a line: its kind, what it is of, and why.</summary>
    internal static IReadOnlyList<string> Doubts(CodebaseAffected affected)
        => [.. affected.Doubts.Select(doubt => $"{doubt.Kind} {doubt.Id ?? doubt.Path}: {doubt.Why}")];
}
