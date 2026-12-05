using DssHarness.Core.Codebase;

namespace DssHarness.Tests;

/// <summary>
/// Where what a change affects cannot be told, and what a change reaches by a name or a base it is found by as code runs:
/// each doubt with why, the projects whose tests it adds and what led to it, and what is none.
/// </summary>
public sealed class CodebaseAffectedDoubtTests
{
    internal const string Cart = "src/Shop/Cart.cs";
    internal const string Shop = "msbuild:src/Shop/Shop.csproj";
    private const string Sdk = "<Project Sdk=\"Microsoft.NET.Sdk\"></Project>\n";

    /// <summary>A test project built on the shop's, and one that is not: what a doubt of the shop adds is the first's alone.</summary>
    internal static readonly (string Path, string Text)[] Projects =
    [
        ("src/Shop/Shop.csproj", Sdk),
        ("tests/Shop/Shop.Tests.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup><ProjectReference Include=\"../../src/Shop/Shop.csproj\" /></ItemGroup></Project>\n"),
        ("tests/Shop/ShopTests.cs", "public class ShopTests { [Fact] public void Shops() { } }\n"),
        ("tests/Other/Other.Tests.csproj", Sdk),
        ("tests/Other/OtherTests.cs", "public class OtherTests { [Fact] public void Other() { } }\n"),
    ];

    // ---- What a change is itself ----

    /// <summary>
    /// A file or a declaration neither the view nor the one before it holds is a doubt of its projects, for nothing says
    /// what reached it; one either holds, and one the changes added, is none.
    /// </summary>
    [Fact]
    public void WhatTheViewDoesNotHold_IsADoubt_WhereNothingSaysWhatItWas()
    {
        var before = AffectedTree.Of([.. Projects, (Cart, "public class Cart { public void Add() { } public void Sum() { } }\n")]);
        var after = before.With((Cart, "public class Cart { public void Sum() { } }\n"));

        Assert.Equal(
            [$"unheld {Cart}: the graph holds no such file, and what reached it before is not known; {Shop}"],
            Doubts(before.Without(Cart).Affected(Cart)));
        Assert.Equal(
            [$"unheld csharp:Cart.Add(): the graph holds no such declaration, and what reached it before is not known; {Shop}"],
            Doubts(after.Affected(Cart, "csharp:Cart.Add()")));

        Assert.Empty(before.Affected(Cart, "csharp:Cart.Add()").Doubts);
        Assert.Empty(before.AffectedWithout(after, Cart, "csharp:Cart.Add()").Doubts);
        Assert.Empty(before.AffectedWithout(before.Without(Cart), Cart).Doubts);
        Assert.Empty(before.AffectedSince(after, new GraphAffecting(Cart) { Id = "csharp:Cart.Add()" }).Doubts);
        Assert.Empty(before.AffectedSince(before.Without(Cart), new GraphAffecting(Cart)).Doubts);
    }

    /// <summary>
    /// A change nothing says the before of is a doubt of its projects, though the view holds what it names: what it took
    /// away of what led there is not known. One of a record of several changes is known by that.
    /// </summary>
    [Fact]
    public void AChangeWithNoBefore_IsADoubt()
    {
        var tree = AffectedTree.Of([.. Projects, (Cart, "public class Cart { public void Add() { } }\n")]);
        var add = new GraphAffecting(Cart) { Id = "csharp:Cart.Add()" };
        var file = new GraphAffecting(Cart);

        Assert.Equal(
            [$"unheld csharp:Cart.Add(): what reached it before is not known; {Shop}", $"unheld {Cart}: what reached it before is not known; {Shop}"],
            Doubts(CodebaseAffected.Of(tree.Queries, [add, file], [])));
        Assert.Equal([$"unheld {Cart}: what reached it before is not known; {Shop}"], Doubts(CodebaseAffected.Of(tree.Queries, [add, file], [tree.Before(tree, add)])));
        Assert.Empty(Doubts(CodebaseAffected.Of(tree.Queries, [add, file], [tree.Before(tree, file), tree.Before(tree, file, add)])));
    }

    /// <summary>
    /// A changed file whose text the graph does not hold is a doubt of its projects, in what words its state says - one
    /// that stands for what is elsewhere of none, so of every test - and a binary one, which only what reads it says
    /// anything of, is none.
    /// </summary>
    [Theory]
    [InlineData(CodeFileStates.Unreadable, "it is in no encoding", "the graph could not read it: it is in no encoding; " + Shop)]
    [InlineData(CodeFileStates.Ambiguous, null, "the graph holds it ambiguous; " + Shop)]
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
    /// doubt of every test, whatever project stands above it, since nothing says what builds it or which tests it holds. A
    /// file that is only read is none.
    /// </summary>
    [Fact]
    public void CodeNothingReads_IsADoubtOfEveryTest()
    {
        var go = AffectedTree.Of([.. Projects, ("src/Shop/main.go", "package main\n")]).Affected("src/Shop/main.go");

        Assert.Equal(["unreadLanguage src/Shop/main.go: it is Go, which no implementation of the graph reads, nor its tests"], Doubts(go));
        Assert.Equal(go.Doubts, go.Unbounded);
        Assert.Empty(go.DoubtTests);
        Assert.Empty(go.Untested);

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

        Assert.Equal([$"unreadCode {Cart}: 2 place(s) of it are not read in full, the first on line 6: {Reason}; {Shop}"], Doubts(tree.Affected(Cart)));
        Assert.Equal([$"unreadCode {Cart}: line 6 is not read in full: {Reason}; {Shop}"], Doubts(tree.Affected(Cart, "csharp:Cart.Add()")));
        Assert.Empty(tree.Affected(Cart, "csharp:Cart.Sum()").Doubts);

        var file = new GraphAffecting(Cart);
        var add = new GraphAffecting(Cart) { Id = "csharp:Cart.Add()" };
        var sum = new GraphAffecting(Cart) { Id = "csharp:Cart.Sum()" };
        var both = tree.Affected(sum, add, file);

        Assert.Equal([add, file], both.ChangesOf(Assert.Single(both.Doubts)));
        Assert.Equal([sum], both.Untested);
    }

    // ---- What a change reaches ----

    /// <summary>
    /// Generated code the graph does not link that names what a change reaches is a doubt of its projects, with the path to
    /// it: a declaration by its own name where it is in no type, and by its type's else. Generated code that changed itself
    /// is one too, and one that names nothing reached is none.
    /// </summary>
    [Fact]
    public void GeneratedCode_IsADoubt_WhereItNamesWhatAChangeReaches()
    {
        var tree = AffectedTree.Of(
        [
            .. Projects,
            (Cart, "public class Cart { public void Add() { } }\n"),
            ("src/Shop/Box.cs", "public class Box { public void Fill() { var cart = new Cart(); cart.Add(); } public void Empty() { } }\n"),
            ("src/Shop/Made.g.cs", "// <auto-generated/>\npublic class Made { public void Make() { Fill(new Box()); } }\n"),
        ]);

        const string Generated = "generated src/Shop/Made.g.cs: it is generated code, which the graph does not link, and it names Box; " + Shop;

        Assert.Equal([Generated], Doubts(tree.Affected("src/Shop/Box.cs", "csharp:Box.Empty()")));

        var reached = tree.Affected(Cart, "csharp:Cart.Add()");
        var doubt = Assert.Single(reached.Doubts);

        Assert.Equal([Generated], Doubts(reached));
        Assert.Equal(["Cart.Add changed", "Box.Fill calls Cart.Add", "src/Shop/Made.g.cs is generated code that names Box.Fill"], AffectedTree.Said(reached.PathOf(doubt)));
        Assert.Equal([$"notRead src/Shop/Made.g.cs: it is generated code, which the graph does not link; {Shop}"], Doubts(tree.Affected("src/Shop/Made.g.cs")));
        Assert.Empty(tree.With(("src/Shop/Made.g.cs", "// <auto-generated/>\npublic class Made { }\n")).Affected(Cart, "csharp:Cart.Add()").Doubts);
    }

    /// <summary>
    /// Generated code the graph does not link is a doubt where it reads what changed too - a file by its path, by its
    /// folder, or by the name a project embeds it by - and where it names what something that changed answers for.
    /// </summary>
    [Theory]
    [InlineData("data/read.txt", null, "reads data/read.txt")]
    [InlineData("data/listed/one.txt", null, "reads data/listed/*")]
    [InlineData("data/embedded.txt", null, "reads data/embedded.txt")]
    [InlineData("data/other.txt", null, null)]
    [InlineData("src/Shop/Disk.cs", "csharp:Disk.Save()", "names IStore")]
    [InlineData("src/Shop/Disk.cs", "csharp:Disk.Load()", null)]
    public void GeneratedCode_IsADoubt_WhereItReadsWhatChanged_OrNamesWhatThatAnswersFor(string path, string? changed, string? does)
    {
        var affected = Generated().Affected(path, changed);

        Assert.Equal(GeneratedDoubts(does), Doubts(affected));
        Assert.Equal(does is null ? 1 : 0, affected.Untested.Count);
    }

    /// <summary>
    /// What generated code read is a doubt where a change takes it out too, whether or not anything says any more what that
    /// code reads: a file, the last of a folder it lists - which code that is linked may list too - and one a project embedded.
    /// </summary>
    [Theory]
    [InlineData("data/read.txt", "reads data/read.txt")]
    [InlineData("data/listed/one.txt", "reads data/listed/*")]
    [InlineData("data/embedded.txt", "reads data/embedded.txt")]
    [InlineData("data/other.txt", null)]
    public void WhatGeneratedCodeRead_IsADoubt_WhereItIsTakenOut(string path, string? does)
    {
        var tree = Generated();
        var linked = tree.With(("src/Shop/Lists.cs", "using System.IO;\n\npublic class Lists { public string[] All() => Directory.GetFiles(\"data/listed\"); }\n"));

        Assert.All([tree, linked], before =>
        {
            var affected = before.AffectedWithout(before.Without(path), path);

            Assert.Equal(GeneratedDoubts(does), Doubts(affected));
            Assert.Equal(does is null ? 1 : 0, affected.Untested.Count);
        });
    }

    /// <summary>The doubt of the generated code of <see cref="Generated"/> that does <paramref name="does"/>; none where that is <see langword="null"/>.</summary>
    private static string[] GeneratedDoubts(string? does)
        => does is null ? [] : [$"generated src/Shop/Made.g.cs: it is generated code, which the graph does not link, and it {does}; {Shop}"];

    /// <summary>A project with generated code that reads a file by its path, by its folder and by the name it is embedded by, and calls what a class answers for.</summary>
    private static AffectedTree Generated()
        => AffectedTree.Of(
            ("src/Shop/Shop.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup><EmbeddedResource Include=\"../../data/embedded.txt\" LogicalName=\"Shop.embedded\" /></ItemGroup></Project>\n"),
            ("src/Shop/Disk.cs", "public interface IStore { void Save(); }\npublic class Disk : IStore { public void Save() { } public void Load() { } }\n"),
            ("src/Shop/Made.g.cs", """
                // <auto-generated/>
                using System.IO;

                public class Made
                {
                    public string Read() => File.ReadAllText("data/read.txt");
                    public string[] List() => Directory.GetFiles("data/listed");
                    public Stream Open() => typeof(Made).Assembly.GetManifestResourceStream("Shop.embedded");
                    public void Make(IStore store) { store.Save(); }
                }
                """),
            ("data/read.txt", "text\n"),
            ("data/listed/one.txt", "text\n"),
            ("data/embedded.txt", "text\n"),
            ("data/other.txt", "text\n"));

    /// <summary>
    /// What was a doubt before a change is one still where the change took away what said so: a mark by which what finds a
    /// type found it.
    /// </summary>
    [Fact]
    public void AMarkTakenAway_IsTheDoubtItWas()
    {
        var before = AffectedTree.Of([.. Projects, (Cart, "[ApiController] public class Cart { }\n")]);
        var after = before.With((Cart, "public class Cart { }\n"));
        var cart = new GraphAffecting(Cart) { Id = "csharp:Cart" };

        Assert.Equal(
            [$"unlinked csharp:Cart: nothing linked makes or names it, and code that does not name it may find it; {Shop}"],
            Doubts(after.AffectedSince(before, cart)));
        Assert.Empty(Doubts(after.Affected(cart)));
    }

    /// <summary>
    /// What says how a type is found may be said of what it is built on, any number of types up: a mark on that or on a
    /// member of it, or what that is built on. So where a change takes it away there, or adds to the tree what was outside
    /// it, the type is still the doubt it was.
    /// </summary>
    /// <param name="before">What the type is built on, before the change; none where the change adds it.</param>
    /// <param name="after">The same after it.</param>
    /// <param name="changed">What it changed.</param>
    [Theory]
    [InlineData("[ApiController] public abstract class Based { }", "public abstract class Based { }", "csharp:Based")]
    [InlineData("public abstract class Based { [Route(\"x\")] public void Get() { } }", "public abstract class Based { public void Get() { } }", "csharp:Based.Get()")]
    [InlineData("public abstract class Based : BackgroundService { }", "public abstract class Based { }", "csharp:Based")]
    [InlineData("", "public abstract class Based { }", "csharp:Based")]
    public void WhatATypeIsBuiltOnNoLongerSays_IsTheDoubtItWas(string before, string after, string changed)
    {
        const string Based = "src/Shop/Based.cs";
        var was = AffectedTree.Of([.. Projects, (Cart, "public class Cart : Middle { } public abstract class Middle : Based { }\n"), (Based, $"{before}\n")]);
        var tree = was.With((Based, $"{after}\n"));
        var change = new GraphAffecting(Based) { Id = changed };

        Assert.Equal(
            [$"unlinked csharp:Cart: nothing linked makes or names it, and code that does not name it may find it; {Shop}"],
            Doubts(tree.AffectedSince(was, change)));
        Assert.Empty(Doubts(tree.Affected(change)));
    }

    /// <summary>And so it is where what it was built on is taken out, and its bases are now found to be others of that name.</summary>
    [Fact]
    public void WhatWasBuiltOnWhatIsTakenOut_IsTheDoubtItWas()
    {
        const string Near = "src/Shop/Based.cs";
        var before = AffectedTree.Of(
        [
            .. Projects,
            (Cart, "namespace Shop;\n\npublic class Cart : Middle { }\npublic abstract class Middle : Based { }\n"),
            (Near, "namespace Shop;\n\n[ApiController] public abstract class Based { }\n"),
            ("src/Far.cs", "public abstract class Based { }\n"),
        ]);

        Assert.Equal(
            [$"unlinked csharp:Shop.Cart: nothing linked makes or names it, and code that does not name it may find it; {Shop}"],
            Doubts(before.AffectedWithout(before.Without(Near), Near, "csharp:Shop.Based")));
    }

    /// <summary>
    /// A doubt there was before a change and is still is of the projects it was of too, for what reached it by them reaches
    /// it no more; and where it names none either time, it is of every test. What it was is kept only where what it is
    /// leaves out a test of it.
    /// </summary>
    [Fact]
    public void ADoubtOfOtherProjectsThanBefore_IsOfBoth()
    {
        const string Deep = "src/Shop/Deep/Cart.cs";
        const string Made = "src/Shop/Deep/Made.g.cs";
        const string Project = "src/Shop/Deep/Deep.csproj";

        GraphAffecting[] changes = [new(Deep) { Id = "csharp:Cart.Run()" }, new(Made), new(Project)];
        var alone = AffectedTree.Of((Deep, "public class Cart : BackgroundService { public void Run() { } }\n"), (Made, "// <auto-generated/>\npublic class Made { }\n"));
        var before = alone.With(Projects);

        Assert.Equal(Told($"; msbuild:{Project}; {Shop}"), Doubts(before.With((Project, Sdk)).AffectedSince(before, changes)));
        Assert.Equal(Told($"; msbuild:{Project}"), Doubts(before.With((Project, Sdk)).Affected(changes)));
        Assert.Equal(Told(string.Empty), Doubts(alone.With((Project, Sdk)).AffectedSince(alone, changes)));

        var kept = before.Before(alone, changes);

        Assert.Empty(kept.Doubts);
        Assert.All(kept.Changes, change => Assert.Empty(change.Doubts));

        static string[] Told(string projects) =>
        [
            $"notRead {Made}: it is generated code, which the graph does not link{projects}",
            $"unlinked csharp:Cart: nothing linked makes or names it, and code that does not name it may find it{projects}",
        ];
    }

    /// <summary>A type with type parameters of its own is made with others in their place, so it is a doubt as any other is.</summary>
    [Fact]
    public void AGenericTypeNothingLinks_IsADoubt()
        => Assert.Equal(
            [$"unlinked csharp:Cart`1: nothing linked makes or names it, and code that does not name it may find it; {Shop}"],
            Doubts(AffectedTree.Of([.. Projects, (Cart, "public class Cart<T> : BackgroundService { }\n")]).Affected(Cart, "csharp:Cart`1")));

    /// <summary>
    /// A type nothing linked makes or names is a doubt where it is handed to code that is not linked: a mark on it or a
    /// member says so, it is built on something outside the tree, or code of its language finds declarations as it runs. It
    /// is none where code makes or names it, where a runner makes it, or where nothing can.
    /// </summary>
    [Theory]
    [InlineData("[ApiController] public class Cart { }", "", true)]
    [InlineData("public class Cart { [Route(\"x\")] public void Get() { } }", "", true)]
    [InlineData("public class Cart : BackgroundService { }", "", true)]
    [InlineData("public class Cart : IHostedService, ICart { } public interface ICart { }", "", true)]
    [InlineData("public class Cart : Based { } public abstract class Based : BackgroundService { }", "", true)]
    [InlineData("public class Cart { }", "class Finds { void All(Assembly assembly) => assembly.GetTypes(); }", true)]
    [InlineData("public class Cart { public Cart Copy() => new(); }", "class Finds { void All(Assembly assembly) => assembly.GetTypes(); }", true)]
    [InlineData("public class Cart { }", "", false)]
    [InlineData("public class Cart : Based { } public abstract class Based { }", "", false)]
    [InlineData("public abstract class Cart : BackgroundService { }", "", false)]
    [InlineData("public static class Cart { public static int Sum() => 1; }", "class Finds { void All(Assembly assembly) => assembly.GetTypes(); }", false)]
    [InlineData("public class Cart : BackgroundService { }", "class Starts { void Start() => Add<Cart>(); }", false)]
    [InlineData("public class Cart : BackgroundService { public static void Begin() { } }", "class Starts { void Start() => Cart.Begin(); }", false)]
    [InlineData("public class Cart : BackgroundService { } public class Small : Cart { } class Makes { object Make() => new Small(); }", "", false)]
    [InlineData("public class Cart : PageTest { [Fact] public void Pays() { } }", "", false)]
    [InlineData("[Obsolete] public class Cart { }", "", false)]
    public void ATypeNothingLinks_IsADoubt_WhereSomethingElseMayMakeIt(string text, string other, bool doubt)
    {
        var tree = AffectedTree.Of([.. Projects, (Cart, $"{text}\n"), ("src/Shop/Other.cs", $"{other}\n")]);
        var expected = $"unlinked csharp:Cart: nothing linked makes or names it, and code that does not name it may find it; {Shop}";

        Assert.Equal(doubt ? [expected] : new string[] { }, Doubts(tree.Affected(Cart, "csharp:Cart")).Where(one => one.StartsWith("unlinked csharp:Cart:", StringComparison.Ordinal)));
    }

    /// <summary>
    /// A type a mark hands on is a doubt too where nothing but tests makes or names it, for what finds it is no test; one no
    /// mark is on is not. Where code that is no test names it, and where it is test code itself, it is none.
    /// </summary>
    [Fact]
    public void AMarkedType_IsADoubt_WhereNothingButTestsNamesIt()
    {
        const string Doubt = "unlinked csharp:Cart: nothing but tests makes or names it, and a mark on it says code that does not name it may find it; " + Shop;
        const string Makes = "public class CartTests { [Fact] public void Makes() { _ = new Cart(); } }\n";
        var marked = AffectedTree.Of([.. Projects, (Cart, "[ApiController] public class Cart { }\n"), ("tests/Shop/CartTests.cs", Makes)]);

        Assert.Equal([Doubt], Doubts(marked.Affected(Cart, "csharp:Cart")));
        Assert.Empty(marked.With(("src/Shop/Uses.cs", "class Uses { object Make() => new Cart(); }\n")).Affected(Cart, "csharp:Cart").Doubts);
        Assert.Empty(marked.With((Cart, "public class Cart : BackgroundService { }\n")).Affected(Cart, "csharp:Cart").Doubts);

        var helper = AffectedTree.Of([.. Projects, ("tests/Shop/CartTests.cs", $"[ApiController] public class Cart {{ }}\n{Makes}")]);
        Assert.Empty(helper.Affected("tests/Shop/CartTests.cs", "csharp:Cart").Doubts);
    }

    /// <summary>A function in no type that a mark hands on is a doubt where nothing but tests names it; a member of a type is its type's to say.</summary>
    [Fact]
    public void AMarkedFunction_IsADoubt_WhereNothingButTestsNamesIt()
    {
        var tree = AffectedTree.Of(
            ("pyproject.toml", "[project]\nname = \"app\"\n"),
            ("routes.py", "from web import app\n\n\n@app.get(\"/cart\")\ndef cart():\n    return 1\n\n\n@app.get(\"/used\")\ndef used():\n    return 1\n\n\ndef uses():\n    return used()\n"),
            ("test_routes.py", "from routes import cart, used\n\n\ndef test_cart():\n    assert cart() == used()\n"));

        Assert.Equal(
            ["unlinked python:routes.cart: nothing but tests makes or names it, and a mark on it says code that does not name it may find it; pyproject:pyproject.toml"],
            Doubts(tree.Affected("routes.py", "python:routes.cart")));
        Assert.Empty(tree.Affected("routes.py", "python:routes.used").Doubts);
    }

    /// <summary>
    /// A member a mark hands on, whether or not it is its type's own, and a value's own of a type built on something outside
    /// the tree may be called by code that is not linked, so it is followed to what makes or names the type. A private one
    /// of the latter, its type's own, and any other is followed to what calls it alone.
    /// </summary>
    [Theory]
    [InlineData("[Route(\"x\")] public void Marked() { }", true)]
    [InlineData("[Route(\"x\")] public static void Marked() { }", true)]
    [InlineData("public void Marked() { }", true)]
    [InlineData("private void Marked() { }", false)]
    [InlineData("public static void Marked() { }", false)]
    public void AMemberCodeOutsideMayCall_IsFollowedToWhatMakesItsType(string member, bool followed)
    {
        var tree = AffectedTree.Of(
            (Cart, $"public class Cart : BackgroundService {{ {member} }}\npublic class Plain {{ public void Unmarked() {{ }} }}\n"),
            ("tests/CartTests.cs", "public class CartTests { [Fact] public void Makes() { _ = new Cart(); _ = new Plain(); } }\n"));

        Assert.Equal(followed ? ["csharp:CartTests.Makes()"] : new string[] { }, AffectedTree.Named(tree.Affected(Cart, "csharp:Cart.Marked()").Tests));
        Assert.Empty(tree.Affected(Cart, "csharp:Plain.Unmarked()").Tests);
    }

    /// <summary>
    /// Code that finds declarations as it runs is followed from what it may find: what one of its strings names, whole or
    /// as a word of it, and what is built on a type it names, any number of types up, though it says none of them. Code
    /// that finds nothing as it runs, and a string that names no part of it, are followed from neither.
    /// </summary>
    [Fact]
    public void CodeThatFindsDeclarations_IsFollowedFromWhatItMayFind()
    {
        var tree = AffectedTree.Of(
            ("src/Commands.cs", """
                public interface ICommand { }
                public abstract class Command : ICommand { }
                public class Save : Command { public Save() { } }
                public class Cart { public void Pay() { } public void Payment() { } }

                public static class Finds
                {
                    public static object All(Assembly assembly) => assembly.GetTypes().Where(typeof(ICommand).IsAssignableFrom);
                    public static object Pays(object cart) => cart.GetType().GetMethod("Cart.Pay");
                    public static string Says() => "Pay and Payment";
                    public static object Names() => typeof(ICommand);
                }
                """),
            ("tests/FindsTests.cs", """
                public class FindsTests
                {
                    [Fact] public void All() { Finds.All(null!); }
                    [Fact] public void Pays() { Finds.Pays(null!); }
                    [Fact] public void Says() { Finds.Says(); }
                    [Fact] public void Names() { Finds.Names(); }
                }
                """));

        var save = tree.Affected("src/Commands.cs", "csharp:Save.Save()");

        Assert.Equal(["csharp:FindsTests.All()"], AffectedTree.Named(save.Tests));
        Assert.Equal(
            ["Save.Save changed", "Save runs Save.Save with it", "Command base of Save", "ICommand implemented by Command", "Finds.All may find ICommand as it runs", "FindsTests.All tests Finds.All"],
            AffectedTree.Said(save.PathOf(save.Tests[0])));

        Assert.Equal(["csharp:FindsTests.Pays()"], AffectedTree.Named(tree.Affected("src/Commands.cs", "csharp:Cart.Pay()").Tests));
        Assert.Empty(tree.Affected("src/Commands.cs", "csharp:Cart.Payment()").Tests);
    }

    // ---- What a doubt adds ----

    /// <summary>
    /// A doubt adds every test of the projects it names and of those built on them, and takes none away: each test is told
    /// with the doubts it is of, its changes, and its path - from a change where one reaches it, else from the doubt. A
    /// change that is a doubt, or that reaches one, is told with it and never as one with no test.
    /// </summary>
    [Fact]
    public void ADoubt_AddsTheTestsOfItsProjects_AndTakesNoneAway()
    {
        var tree = AffectedTree.Of(
        [
            .. Projects,
            (Cart, "public class Cart { public void Add() { var box = new Box(); box.Fill(); } }\n"),
            ("src/Shop/Box.cs", "public class Box { public void Fill() { } }\n"),
            ("src/Shop/Hosted.cs", "public class Hosted : BackgroundService { public Hosted() { Cart.Begin(); } public void Run() { var box = new Box(); box.Fill(); } }\n"),
            ("tests/Shop/BoxTests.cs", "public class BoxTests { [Fact] public void Fills() { var box = new Box(); box.Fill(); } }\n"),
        ]);

        var fill = new GraphAffecting("src/Shop/Box.cs") { Id = "csharp:Box.Fill()" };
        var run = new GraphAffecting("src/Shop/Hosted.cs") { Id = "csharp:Hosted.Run()" };
        var affected = tree.Affected(fill, run);
        var doubt = Assert.Single(affected.Doubts);

        Assert.Equal(["csharp:BoxTests.Fills()"], AffectedTree.Named(affected.Tests));
        Assert.Equal(["csharp:ShopTests.Shops()"], AffectedTree.Named(affected.DoubtTests));
        Assert.Equal(("unlinked", "src/Shop/Hosted.cs", "csharp:Hosted"), (doubt.Kind, doubt.Path, doubt.Id));
        Assert.Empty(affected.Unbounded);
        Assert.Empty(affected.Untested);

        Assert.Equal([fill, run], affected.ChangesOf(doubt));
        Assert.Equal([fill], affected.ChangesOf(affected.Tests[0]));
        Assert.Empty(affected.ChangesOf(affected.DoubtTests[0]));
        Assert.Equal([doubt], affected.DoubtsOf(affected.Tests[0]));
        Assert.Equal([doubt], affected.DoubtsOf(affected.DoubtTests[0]));

        Assert.Equal(["Hosted.Run changed", "Hosted holds Hosted.Run"], AffectedTree.Said(affected.PathOf(doubt)));
        Assert.Equal(["Box.Fill changed", "BoxTests.Fills tests Box.Fill"], AffectedTree.Said(affected.PathOf(affected.Tests[0])));
        Assert.Equal(
            [
                $"Hosted {doubt.Why}",
                "src/Shop/Shop.csproj holds Hosted",
                "tests/Shop/Shop.Tests.csproj references src/Shop/Shop.csproj",
                "tests/Shop/ShopTests.cs is in tests/Shop/Shop.Tests.csproj",
                "ShopTests is in tests/Shop/ShopTests.cs",
                "ShopTests.Shops is run by ShopTests",
            ],
            AffectedTree.Said(affected.PathOf(affected.DoubtTests[0])));

        // A change that is itself the doubt is all the path to it.
        var unheld = tree.Affected(new GraphAffecting("src/Shop/Gone.cs"));
        Assert.Equal(["src/Shop/Gone.cs taken out"], AffectedTree.Said(unheld.PathOf(unheld.Doubts[0])));
        Assert.Equal(["csharp:BoxTests.Fills()", "csharp:ShopTests.Shops()"], AffectedTree.Named(unheld.DoubtTests));
    }

    /// <summary>
    /// A doubt given of what could not be told is met by the changes in its file - by every one, where it names none - and
    /// walked as each doubt is: it adds the tests of its projects and of those built on them, or leaves every test in doubt
    /// where it names none, or none whose tests the graph sees - of one file or of none alike -, takes none away, and makes
    /// no change it meets one with no test. One alike with another is one, of the projects of each; one that no change
    /// meets is there all the same, with no path - with no change, the doubts given are all there is. The architecture says
    /// so, in the words the code is held to here.
    /// </summary>
    [Fact]
    public void ADoubtGivenOfWhatCouldNotBeTold_IsMetByTheChangesInItsFile_AndAddsItsProjectsTests()
    {
        var tree = AffectedTree.Of(
        [
            .. Projects,
            ("src/Alone/Alone.csproj", Sdk),
            (Cart, "public class Cart { public void Add() { } }\n"),
            ("src/Shop/Box.cs", "public class Box { public void Fill() { } }\n"),
            ("tests/Shop/BoxTests.cs", "public class BoxTests { [Fact] public void Fills() { var box = new Box(); box.Fill(); } }\n"),
        ]);

        var add = new GraphAffecting(Cart) { Id = "csharp:Cart.Add()" };
        var fill = new GraphAffecting("src/Shop/Box.cs") { Id = "csharp:Box.Fill()" };
        var cart = new GraphAffectedDoubt(GraphAffectedDoubts.Untold, Cart, "a side of it could not be read") { Projects = [Shop] };
        var again = cart with { Why = "it could not be kept", Projects = ["msbuild:tests/Other/Other.Tests.csproj"] };
        var affected = CodebaseAffected.Of(tree.Queries, [add, fill], [tree.Before(tree, add, fill)], [cart, again]);
        var doubt = Assert.Single(affected.Doubts);

        Assert.Equal($"untold {Cart}: a side of it could not be read; {Shop}; msbuild:tests/Other/Other.Tests.csproj", Assert.Single(Doubts(affected)));
        Assert.Equal(["csharp:BoxTests.Fills()"], AffectedTree.Named(affected.Tests));
        Assert.Equal(["csharp:OtherTests.Other()", "csharp:ShopTests.Shops()"], AffectedTree.Named(affected.DoubtTests));
        Assert.Equal([add], affected.ChangesOf(doubt));
        Assert.Equal(["Cart.Add changed"], AffectedTree.Said(affected.PathOf(doubt)));
        Assert.Empty(affected.Unbounded);
        Assert.Empty(affected.Untested);

        // Of no one file: every change meets it, and every test is in doubt.
        var anywhere = new GraphAffectedDoubt(GraphAffectedDoubts.Untold, string.Empty, "the agent could not be weighed");
        var whole = CodebaseAffected.Of(tree.Queries, [add, fill], [tree.Before(tree, add, fill)], [anywhere]);

        Assert.Equal([add, fill], whole.ChangesOf(Assert.Single(whole.Doubts)));
        Assert.Equal(whole.Doubts, whole.Unbounded);
        Assert.Empty(whole.Untested);

        // Of no one file but of a project the caller names: every change meets it, and it adds that project's tests alone.
        var shop = CodebaseAffected.Of(tree.Queries, [add, fill], [tree.Before(tree, add, fill)], [anywhere with { Projects = [Shop] }]);

        Assert.Equal([add, fill], shop.ChangesOf(Assert.Single(shop.Doubts)));
        Assert.Equal(["csharp:ShopTests.Shops()"], AffectedTree.Named(shop.DoubtTests));
        Assert.Empty(shop.Unbounded);

        // Of no one file and of a project whose tests the graph sees none of: every test is in doubt.
        var alone = CodebaseAffected.Of(tree.Queries, [add, fill], [tree.Before(tree, add, fill)], [anywhere with { Projects = ["msbuild:src/Alone/Alone.csproj"] }]);

        Assert.Equal(["msbuild:src/Alone/Alone.csproj"], Assert.Single(alone.Doubts).Projects);
        Assert.Equal(alone.Doubts, alone.Unbounded);
        Assert.Empty(alone.DoubtTests);
        Assert.Contains(
            "it adds the tests of the projects the caller says it is of, and leaves every test in doubt where it says none, or none whose tests the graph sees, whether or not it names a file",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);

        // With no change, the doubts given are all there is: each with its tests, and none with a path.
        var given = CodebaseAffected.Of(tree.Queries, [], [], [cart, anywhere]);

        Assert.Equal([$"untold {Cart}: a side of it could not be read; {Shop}", "untold : the agent could not be weighed"], Doubts(given));
        Assert.Equal(["csharp:BoxTests.Fills()", "csharp:ShopTests.Shops()"], AffectedTree.Named(given.DoubtTests));
        Assert.Equal([given.Doubts[1]], given.Unbounded);
        Assert.Empty(given.Tests);
        Assert.All(given.Doubts, one =>
        {
            Assert.Empty(given.ChangesOf(one));
            Assert.Empty(given.PathOf(one));
        });
    }

    /// <summary>A doubt no test of a project answers - it names none, or the graph sees no test of those it names - leaves every test in doubt, and a doubt that one answers does not.</summary>
    [Fact]
    public void ADoubtNoProjectsTestsAnswer_LeavesEveryTestInDoubt()
    {
        var tree = AffectedTree.Of([.. Projects, ("src/Alone/Alone.csproj", Sdk)]);

        Assert.Equal(["unheld lib/Gone.cs: the graph holds no such file, and what reached it before is not known"], Doubts(tree.Affected("lib/Gone.cs")));
        Assert.Single(tree.Affected("lib/Gone.cs").Unbounded);

        var alone = tree.Affected("src/Alone/Gone.cs");
        Assert.Equal(["msbuild:src/Alone/Alone.csproj"], Assert.Single(alone.Doubts).Projects);
        Assert.Equal(alone.Doubts, alone.Unbounded);

        var both = tree.Affected(new GraphAffecting("src/Shop/Gone.cs"), new GraphAffecting("src/Alone/Gone.cs"));
        Assert.Equal(["src/Alone/Gone.cs"], both.Unbounded.Select(doubt => doubt.Path));
        Assert.Equal(["csharp:ShopTests.Shops()"], AffectedTree.Named(both.DoubtTests));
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

    /// <summary>
    /// What is taken out is a doubt by what it was before, where its old side says one, with those of its projects that are
    /// still there.
    /// </summary>
    [Fact]
    public void WhatIsTakenOut_IsADoubtByWhatItWas()
    {
        var before = AffectedTree.Of([.. Projects, (Cart, "public class Cart : BackgroundService { }\n")]);
        const string Why = "nothing linked makes or names it, and code that does not name it may find it";

        Assert.Equal([$"unlinked csharp:Cart: {Why}; {Shop}"], Doubts(before.AffectedWithout(before.Without(Cart), Cart)));
        Assert.Equal([$"unlinked csharp:Cart: {Why}"], Doubts(before.AffectedWithout(before.Without(Cart, "src/Shop/Shop.csproj"), Cart)));
    }

    /// <summary>Every kind of doubt is listed once.</summary>
    [Fact]
    public void EveryKindOfDoubt_IsListedOnce()
        => Assert.Equal(["unheld", "notRead", "unreadLanguage", "unreadCode", "generated", "unlinked", "untold", "program"], GraphAffectedDoubts.All);

    /// <summary>Each doubt of <paramref name="affected"/> as a line: its kind, what it is of, why, and its projects.</summary>
    private static IReadOnlyList<string> Doubts(CodebaseAffected affected)
        => [.. affected.Doubts.Select(doubt => $"{doubt.Kind} {doubt.Id ?? doubt.Path}: {doubt.Why}{string.Concat(doubt.Projects.Select(project => $"; {project}"))}")];
}
