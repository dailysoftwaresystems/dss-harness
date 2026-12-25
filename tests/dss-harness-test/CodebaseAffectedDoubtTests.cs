using DssHarness.Core.Codebase;

namespace DssHarness.Tests;

/// <summary>
/// What could not be told of what a change affects: each doubt with why, once, and none of them choosing a test - a file
/// no compiler could bind, or the graph could not read, is named, and what its code names chooses nothing.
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
    /// A changed file whose text the graph does not hold is a doubt, in what words its state says, and a binary one, which only what reads it says
    /// anything of, is none.
    /// </summary>
    [Theory]
    [InlineData(CodeFileStates.Unreadable, "it is in no encoding", "the graph could not read it: it is in no encoding")]
    [InlineData(CodeFileStates.Ambiguous, null, "the graph holds it ambiguous")]
    [InlineData(CodeFileStates.Link, null, "it is a link, which the graph does not follow")]
    [InlineData(CodeFileStates.Submodule, null, "it is a submodule, which the graph does not follow")]
    [InlineData(CodeFileStates.Binary, null, null)]
    public void AFileTheGraphDoesNotRead_IsADoubt(string state, string? why, string? doubt)
    {
        var tree = AffectedTree.Of(Projects).Held(Cart, state, why);

        Assert.Equal(doubt is null ? [] : new[] { $"notRead {Cart}: {doubt}" }, Doubts(tree.Affected(Cart)));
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

        Assert.Equal([$"notRead src/Shop/Made.g.cs: it is generated code, which the graph does not link"], Doubts(tree.Affected("src/Shop/Made.g.cs")));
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
    /// A file its resolver binds to nothing - its project's restore failed - is named once, in its resolver's words, whatever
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
    /// A doubt given of what could not be told is said beside the changes, once for each file: it adds no test and takes none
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

        Assert.Equal($"untold {Cart}: a side of it could not be read", Assert.Single(Doubts(affected)));
        Assert.Equal(["csharp:BoxTests.Fills()"], AffectedTree.Named(affected.Tests));
        Assert.Empty(affected.Unbounded);
        Assert.Equal([add], affected.Untested);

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
        => Assert.Equal(["unheld", "notRead", "unreadLanguage", "unreadCode", "untold", "unbound"], GraphAffectedDoubts.All);

    /// <summary>Each doubt a line: its kind, what it is of, and why.</summary>
    internal static IReadOnlyList<string> Doubts(CodebaseAffected affected)
        => [.. affected.Doubts.Select(doubt => $"{doubt.Kind} {doubt.Id ?? doubt.Path}: {doubt.Why}")];
}
