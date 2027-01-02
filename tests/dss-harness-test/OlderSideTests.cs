using System.Text.Json;
using DssHarness.Core.Codebase;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Processes;
using DssHarness.Core.Testing.Affected;
using NSubstitute;

namespace DssHarness.Tests;

/// <summary>
/// What a language gives the shared row of a change's older side (<see cref="OlderSideTests"/>): a small project whose test, in a file of its own that no
/// change touches, reaches a declaration of another file, and that file with the declaration taken out, renamed and retyped. One a language a
/// registered resolver binds, and one a language whose own rules bind it with no tool, found by this type.
/// </summary>
internal abstract class OlderSide
{
    /// <summary>The language of the file that changes, by its implementation's name.</summary>
    public abstract string Language { get; }

    /// <summary>What its rows are named by: its language, and what else tells it where a language has several.</summary>
    public virtual string Name => Language;

    /// <summary>Every file as the older side holds it, the test's and the one that changes among them.</summary>
    public abstract IReadOnlyList<(string Path, string Text)> Files { get; }

    /// <summary>The file that changes.</summary>
    public abstract string Changed { get; }

    /// <summary>It with the declaration taken out, renamed, and with another type.</summary>
    public abstract (string Removed, string Renamed, string Retyped) Newer { get; }

    /// <summary>The qualified name of the one test that reaches the declaration.</summary>
    public abstract string Test { get; }

    /// <summary>What its toolchain needs that is not on this machine, as a skip says it; null where nothing is.</summary>
    public virtual string? Missing => null;

    /// <summary>Skips the row where its toolchain lacks what it needs, or fails it where the machine is meant to hold every test runner, whose step brings the toolchains.</summary>
    public virtual Task NeedAsync()
    {
        if (Missing is { } missing)
        {
            BuildTools.LacksRunner(missing);
        }

        return Task.CompletedTask;
    }

    /// <summary>The tree of <paramref name="files"/>, committed and synced, its files bound.</summary>
    public virtual Task<CodebaseGraphTree> TreeAsync((string Path, string Text)[] files) => CodebaseGraphTree.RepositoryAsync(files);

    /// <summary>Every language's.</summary>
    public static IReadOnlyList<OlderSide> All { get; } =
        [.. typeof(OlderSide).Assembly.GetTypes().Where(type => type.IsSubclassOf(typeof(OlderSide)) && !type.IsAbstract).Select(type => (OlderSide)Activator.CreateInstance(type)!).OrderBy(side => side.Language, StringComparer.Ordinal)];
}

/// <summary>A static method of C# a test calls.</summary>
internal sealed class CSharpOlderSide : OlderSide
{
    /// <inheritdoc/>
    public override string Language => "csharp";

    /// <inheritdoc/>
    public override IReadOnlyList<(string Path, string Text)> Files =>
    [
        ("src/Shop.cs", Shop("    public static int Price(int cents) => cents;\n")),
        ("tests/ShopTests.cs", "using Xunit;\n\npublic class ShopTests\n{\n    [Fact] public void Prices() { _ = Shop.Price(1); }\n\n    [Fact] public void Keeps() { _ = Shop.Kept(); }\n}\n"),
    ];

    /// <inheritdoc/>
    public override string Changed => "src/Shop.cs";

    /// <inheritdoc/>
    public override (string Removed, string Renamed, string Retyped) Newer => (Shop(string.Empty), Shop("    public static int Cost(int cents) => cents;\n"), Shop("    public static string Price(string cents) => cents;\n"));

    /// <inheritdoc/>
    public override string Test => "ShopTests.Prices";

    private static string Shop(string price) => $"public static class Shop\n{{\n{price}    public static int Kept() => 1;\n}}\n";
}

/// <summary>A method of a component's <c>@code</c> a C# test calls.</summary>
internal sealed class RazorOlderSide : OlderSide
{
    /// <inheritdoc/>
    public override string Language => "razor";

    /// <inheritdoc/>
    public override IReadOnlyList<(string Path, string Text)> Files =>
    [
        ("src/_Imports.razor", "@namespace Shop\n"),
        ("src/Cart.razor", Cart("    public int Price(int cents) => cents;\n")),
        ("tests/CartTests.cs", "using Xunit;\n\npublic class CartTests\n{\n    [Fact] public void Prices() { Shop.Cart cart = null!; _ = cart.Price(1); }\n\n    [Fact] public void Keeps() { Shop.Cart cart = null!; _ = cart.Kept(); }\n}\n"),
    ];

    /// <inheritdoc/>
    public override string Changed => "src/Cart.razor";

    /// <inheritdoc/>
    public override (string Removed, string Renamed, string Retyped) Newer => (Cart(string.Empty), Cart("    public int Cost(int cents) => cents;\n"), Cart("    public string Price(string cents) => cents;\n"));

    /// <inheritdoc/>
    public override string Test => "CartTests.Prices";

    private static string Cart(string price) => $"<p>cart</p>\n@code {{\n{price}    public int Kept() => 1;\n}}\n";
}

/// <summary>
/// The older side of a change is bound by the language's own tool, as the newer is, in every language a resolver is registered for, and by the
/// language's rules where those bind it: what an unchanged test named of a declaration that is gone, or is another now, is a link of the compiler's or the rules', never a name; and where no tool binds that side, the
/// projects of the files it is of are taken whole, said.
/// </summary>
public sealed class OlderSideTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>Each language's side, with each change of its declaration.</summary>
    public static TheoryData<string, string> Changes()
    {
        var changes = new TheoryData<string, string>();

        foreach (var side in OlderSide.All)
        {
            changes.Add(side.Name, nameof(OlderSide.Newer.Removed));
            changes.Add(side.Name, nameof(OlderSide.Newer.Renamed));
            changes.Add(side.Name, nameof(OlderSide.Newer.Retyped));
        }

        return changes;
    }

    /// <summary>
    /// A declaration taken out, renamed or retyped still chooses the test that named it, whose file no change touched, and that test alone. Red where the
    /// language's resolver binds no older side, or leaves out of its answer the files that side moves.
    /// </summary>
    [Theory]
    [MemberData(nameof(Changes))]
    public async Task ADeclarationAChangeTookAway_ChoosesTheUnchangedTestThatReachedIt_AndNoOther(string name, string change)
    {
        var side = OlderSide.All.Single(side => side.Name == name);

        await side.NeedAsync();

        using var tree = await side.TreeAsync([.. side.Files]);
        tree.Write(side.Changed, change switch
        {
            nameof(OlderSide.Newer.Removed) => side.Newer.Removed,
            nameof(OlderSide.Newer.Renamed) => side.Newer.Renamed,
            _ => side.Newer.Retyped,
        });

        var answer = (await AskAsync(tree, side.Changed)).Answer;

        Assert.Empty(answer.Lacking);
        Assert.Equal([side.Test], answer.Tests.Select(reached => reached.Test.Qualified).Order(StringComparer.Ordinal));
    }

    /// <summary>Every language a registered resolver binds has its side here, so none is registered with its older side unproved.</summary>
    [Fact]
    public void EveryLanguageAResolverBinds_HasItsOlderSide()
        => Assert.Empty(Registered().All.SelectMany(resolver => resolver.Languages).Except(OlderSide.All.Select(side => side.Language), StringComparer.Ordinal));

    /// <summary>
    /// Where no tool binds the older side - the resolver binds none, or fails as it does - what named what is gone is not known: every test of the project of the file changed
    /// is taken for it, said with why, and none of a project that is not built on it. Red where such a side is told as one nothing named, or the tests taken are every project's.
    /// </summary>
    [Theory]
    [InlineData(false, "nothing here binds csharp files as they stood before a change")]
    [InlineData(true, "the checker went away")]
    public async Task AnOlderSideNoToolBinds_TakesTheProjectsOfItsFilesWhole_AndSaysWhy(bool fails, string why)
    {
        using var tree = await CodebaseGraphTree.CreateAsync();
        tree.Over([.. CodeGraphExtractors.OfThisBuild.All]);
        tree.Project("shop/Shop.csproj", CodebaseGraphTree.RepositoryBuild);
        tree.Project("other/Other.csproj", CodebaseGraphTree.RepositoryBuild);
        tree.Write("shop/Shop.cs", "public static class Shop\n{\n    public static int Price() => 1;\n}\n");
        tree.Write("shop/ShopTests.cs", "using Xunit;\n\npublic class ShopTests\n{\n    [Fact] public void Prices() { _ = Shop.Price(); }\n}\n");
        tree.Write("other/OtherTests.cs", "using Xunit;\n\npublic class OtherTests\n{\n    [Fact] public void Others() { }\n}\n");
        var machine = CodeGraphResolvers.OfThisBuild(tree.Msbuild, tree.Harness.FileSystem, tree.Store, TestHost.System).All.Single(resolver => resolver.Language == "csharp");
        tree.Resolving(fails ? new FailingSide(machine, why) : new OneSided(machine));
        await tree.CommitAsync();
        await tree.SyncAsync();
        tree.Write("shop/Shop.cs", "public static class Shop\n{\n}\n");

        var answer = (await AskAsync(tree, "shop/Shop.cs")).Answer;

        var lack = Assert.Single(answer.Lacking);
        Assert.Equal("csharp on a side of the change", lack.Of);
        Assert.Contains(why, lack.Why, StringComparison.Ordinal);
        Assert.Equal(["shop/Shop.csproj"], lack.Projects);
        Assert.Contains("shop/ShopTests.cs", lack.Files);
        Assert.DoesNotContain(answer.Tests, reached => reached.Test.Qualified == "OtherTests.Others");
        Assert.Contains(answer.Doubts, doubt => doubt.Why.StartsWith("csharp on a side of the change is bound to nothing here, so nothing says which tests the changes reach through it, and every test of 'shop/Shop.csproj' runs: ", StringComparison.Ordinal));
    }

    /// <summary>
    /// A using alone changed, in a project bound to nothing, takes every test of the project, as nothing says what it moved; a comment alone, none. So it is where only the older side is
    /// bound to nothing, whether its project lacked something or the file itself failed. Red where a change only a binding tells is none for want of one, and nothing is said.
    /// </summary>
    [Theory]
    [InlineData(true, false, "using System.IO;\n\n", true)]
    [InlineData(true, false, "// Words.\nusing System.Text;\n\n", false)]
    [InlineData(false, false, "using System.IO;\n\n", true)]
    [InlineData(false, true, "using System.IO;\n\n", true)]
    public async Task AUsingAloneChanged_WhereASideIsBoundToNothing_TakesItsProjectWhole(bool both, bool file, string head, bool taken)
    {
        const string Shop = "public static class Shop\n{\n    public static int Price() => 1;\n}\n", Why = "no package of it is restored";
        using var tree = await CodebaseGraphTree.CreateAsync();
        tree.Over([.. CodeGraphExtractors.OfThisBuild.All]);
        tree.Project("shop/Shop.csproj", CodebaseGraphTree.RepositoryBuild);
        tree.Project("other/Other.csproj", CodebaseGraphTree.RepositoryBuild);
        tree.Write("shop/Shop.cs", "using System.Text;\n\n" + Shop);
        tree.Write("shop/ShopTests.cs", "using Xunit;\n\npublic class ShopTests\n{\n    [Fact] public void Prices() { _ = Shop.Price(); }\n}\n");
        tree.Write("other/OtherTests.cs", "using Xunit;\n\npublic class OtherTests\n{\n    [Fact] public void Others() { }\n}\n");
        var machine = CodeGraphResolvers.OfThisBuild(tree.Msbuild, tree.Harness.FileSystem, tree.Store, TestHost.System).All.Single(resolver => resolver.Language == "csharp");
        tree.Resolving(new BoundToNothing(machine, both, extract => extract.Nodes.Any(node => node.Name is "Other" or "OtherTests") ? extract
            : file ? extract.UnboundBy(Why) : extract.UnboundBy(new ExtractLack("csharp", Why) { Project = "shop/Shop.csproj" })));
        await tree.CommitAsync();
        await tree.SyncAsync();
        tree.Write("shop/Shop.cs", head + Shop);

        var answer = (await AskAsync(tree, "shop/Shop.cs")).Answer;

        Assert.DoesNotContain(answer.Tests, reached => reached.Test.Qualified == "OtherTests.Others");

        if (!taken)
        {
            Assert.Empty(answer.Tests);
            return;
        }

        var lack = Assert.Single(answer.Lacking);
        Assert.Equal(Why, lack.Why);
        Assert.Equal(["shop/Shop.csproj"], lack.Projects);
        Assert.Contains(answer.Doubts, doubt => doubt.Why.Contains(Why, StringComparison.Ordinal));
        Assert.Contains("shop/ShopTests.cs", lack.Files);
    }

    /// <summary>
    /// What only a binding or a build tells of a bound project's other files is found all the same: a global using another file gives them, and a version the packages' file gives the project.
    /// Red where a change that no declaration holds chooses nothing.
    /// </summary>
    [Theory]
    [InlineData("shop/Usings.cs", "global using Money = First;\n", "global using Money = Second;\n")]
    [InlineData("Directory.Build.props", "<Project>\n  <PropertyGroup>\n    <Money>1.0.0</Money>\n  </PropertyGroup>\n</Project>\n", "<Project>\n  <PropertyGroup>\n    <Money>2.0.0</Money>\n  </PropertyGroup>\n</Project>\n")]
    public async Task WhatNoDeclarationHolds_OfABoundProject_ChoosesItsTest(string path, string before, string after)
    {
        using var tree = await CodebaseGraphTree.CreateAsync();
        tree.Over([.. CodeGraphExtractors.OfThisBuild.All]);
        tree.Project("shop/Shop.csproj", CodebaseGraphTree.RepositoryBuild);
        tree.Write("shop/Coins.cs", "public static class First\n{\n    public static int Coin() => 1;\n}\n\npublic static class Second\n{\n    public static int Coin() => 2;\n}\n");

        if (path != "shop/Usings.cs")
        {
            tree.Write("shop/Usings.cs", "global using Money = First;\n");
        }

        tree.Write(path, before);
        tree.Write("shop/ShopTests.cs", "using Xunit;\n\npublic class ShopTests\n{\n    [Fact] public void Coins() { _ = Money.Coin(); }\n}\n");
        await tree.CommitAsync();
        await tree.SyncAsync();
        tree.Write(path, after);

        Assert.Equal(["ShopTests.Coins"], (await AskAsync(tree, path)).Answer.Tests.Select(reached => reached.Test.Qualified));
    }

    /// <summary>
    /// Every registered resolver is asked nothing of a tree that may start its toolchain, or load a part of it, while nothing decided how that is held: a sync, a comparison and
    /// a read ask it through one that refuses. Red where a member is handed on without that, or answered by the contract's own default in place of the resolver's.
    /// </summary>
    [Fact]
    public async Task EveryRegisteredResolver_IsAskedNothingOfATree_BeforeWhatHoldsItsToolchainIsDecided()
    {
        var map = typeof(HeldResolver).GetInterfaceMap(typeof(ICodeGraphResolver));
        Assert.All(map.TargetMethods, method => Assert.Equal(typeof(HeldResolver), method.DeclaringType));
        var tree = new CodeGraphTree("root", "place", new Dictionary<string, CodeGraphFileEntry>(StringComparer.Ordinal));

        foreach (var resolver in Registered().Held().All)
        {
            Func<Task>[] asks =
            [
                () => resolver.JudgeAsync(tree, Token),
                () => resolver.BindAsync(null!, Token),
                () => resolver.LentAsync(tree, Token),
                () => resolver.BindVersionAsync(new CodeGraphVersion(tree, tree, new Dictionary<string, CodeGraphSideText>(StringComparer.Ordinal), _ => null), Token),
                () => resolver.UnitsOfAsync(tree, _ => null, new HashSet<string>(), Token),
                () => resolver.GeneratingAsync(null!, Token),
                () => resolver.ReadingAsync("root", Token),
                () => resolver.LackingAsync("root", [], Token),
            ];

            // Each member that answers in its own time is one of these.
            Assert.Equal(typeof(ICodeGraphResolver).GetMethods().Count(method => typeof(Task).IsAssignableFrom(method.ReturnType)), asks.Length);

            foreach (var ask in asks)
            {
                Assert.Contains("nothing deciding how its toolchain is held", (await Assert.ThrowsAsync<InvalidOperationException>(ask)).Message, StringComparison.Ordinal);
            }
        }
    }

    /// <summary>
    /// A file bound again that came out as it was is linked no more than one that was not bound: with every file of the language given back at each sync, each a new object kept by a new name,
    /// a change links the files, and finds the references, it does where the resolver gives back those it moved alone, the graph is what a build of it whole makes, and what is told of the side before
    /// the change is the same - whatever language its files are of. Red where a file is told to have changed by the object that holds it.
    /// </summary>
    /// <param name="language">The language of the files.</param>
    /// <param name="synced">Whether each sync has every file given back, or each side of a comparison.</param>
    [Theory]
    [InlineData("toy", true)]
    [InlineData("toy", false)]
    [InlineData("csharp", true)]
    [InlineData("csharp", false)]
    public async Task AFileBoundAgainAsItWas_IsNotLinkedAgain(string language, bool synced)
    {
        var plain = await LinkedAsync(again: false);
        var again = await LinkedAsync(again: true);

        Assert.Equal((plain.Whole, plain.Resolved), (again.Whole, again.Resolved));
        Assert.Equal(plain.Tests, again.Tests);
        Assert.NotEmpty(plain.Again);
        Assert.Equal(plain.Again, again.Again);
        Assert.True(again.Whole > again.Resolved, $"{again.Resolved} references linked again of {again.Whole}");

        async Task<(int? Whole, int? Resolved, string Tests, IReadOnlyList<string> Again)> LinkedAsync(bool again)
        {
            using var tree = await CodebaseGraphTree.CreateAsync();
            ICodeGraphResolver inner = new ToyResolver([]);
            var changed = "src/c.toy";

            if (language == "csharp")
            {
                tree.Over([.. CodeGraphExtractors.OfThisBuild.All]);
                tree.Project("shop/Shop.csproj", CodebaseGraphTree.RepositoryBuild);
                tree.Write("shop/Shop.cs", "public static class Shop\n{\n    public static int Price() => Tax.Of(1);\n}\n");
                tree.Write("shop/Tax.cs", "public static class Tax\n{\n    public static int Of(int cents) => cents;\n}\n");
                tree.Write("shop/ShopTests.cs", "using Xunit;\n\npublic class ShopTests\n{\n    [Fact] public void Prices() { _ = Shop.Price(); }\n}\n");
                inner = CodeGraphResolvers.OfThisBuild(tree.Msbuild, tree.Harness.FileSystem, tree.Store, TestHost.System).All.Single(resolver => resolver.Language == "csharp");
                changed = "shop/Tax.cs";
            }
            else
            {
                tree.Write("src/a.toy", "class A\ncall B\n");
                tree.Write("src/b.toy", "class B\ncall A\ncall C\n");
                tree.Write(changed, "class C\n");
            }

            tree.Resolving(again ? new GivingBackAll(inner, synced) : inner);
            await tree.CommitAsync();
            var whole = await tree.SyncAsync();
            var links = new List<string>();
            ((CodebaseGraphService)tree.Service).LinkedByMoved = (files, found) => links.Add($"{string.Join(' ', files.Order(StringComparer.Ordinal))}: {found}");
            tree.Write(changed, language == "csharp" ? "public static class Tax\n{\n    public static int Of(int cents) => cents + 1;\n}\n" : "class C\ncall A\n");
            var moved = await tree.SyncAsync();
            var linked = Linked();
            var ask = synced ? null : (await AskAsync(tree, changed)).Answer;
            var before = links.ToList();
            await tree.SyncAsync(rebuild: true);
            Assert.Equal(Linked(), linked);
            return (whole.Resolved, moved.Resolved, JsonSerializer.Serialize(ask, JsonStateFile.LineOptions), before);

            // The graph names the tags its files were bound under, which are others at each bind here.
            string Linked() => JsonSerializer.Serialize(tree.Symbols() with { Graph = string.Empty }, JsonStateFile.LineOptions);
        }
    }

    /// <summary>
    /// A test whose data is named by a constant of another file, on a type an alias of the whole project stands for, is chosen where the member nearest by goes and one of a type below answers in its place: no text of its file says
    /// the member or its type, and it is bound now to what did not change, so its last binding's name alone leads the older side's bind to it, by the graph's lookups (<see cref="LinkKeeping.HoldsOf"/>). Red where those hold
    /// no file under the names it is bound by: the test is missed.
    /// </summary>
    [Fact]
    public async Task WhatAFileIsBoundToByNoWordOfIt_IsFoundByTheLookups()
    {
        using var tree = await CodebaseGraphTree.CreateAsync();
        static string Cases(string way, int one) => $"    public static {way}System.Collections.Generic.IEnumerable<object[]> Cases => [[{one}]];\n";
        static string Near(string own) => $"public class Near : Far\n{{\n    public static int Other => 1;\n{own}}}\n";

        tree.Over([.. CodeGraphExtractors.OfThisBuild.All]);
        tree.Project("shop/Shop.csproj", CodebaseGraphTree.RepositoryBuild);
        tree.Write("shop/Far.cs", $"public class Far\n{{\n{Cases(string.Empty, 1)}}}\n");
        tree.Write("shop/Near.cs", Near(Cases("new ", 2)));
        tree.Write("shop/Names.cs", "public static class Names\n{\n    public const string Rows = \"Cases\";\n}\n");
        tree.Write("shop/Aliases.cs", "global using Source = Near;\n");
        tree.Write("shop/DataTests.cs", "using Xunit;\n\npublic class DataTests\n{\n    [Theory, MemberData(Names.Rows, MemberType = typeof(Source))] public void Reads(int one) { }\n}\n");
        tree.Write("shop/ApartTests.cs", "using Xunit;\n\npublic class ApartTests\n{\n    [Fact] public void Stands() { }\n}\n");
        tree.Resolving(CodeGraphResolvers.OfThisBuild(tree.Msbuild, tree.Harness.FileSystem, tree.Store, TestHost.System).All.Single(resolver => resolver.Language == "csharp"));
        await tree.CommitAsync();
        await tree.SyncAsync();
        tree.Write("shop/Near.cs", Near(string.Empty));
        await tree.SyncAsync();

        Assert.Equal(["DataTests.Reads"], (await AskAsync(tree, "shop/Near.cs")).Answer.Tests.Select(reached => reached.Test.Qualified));
    }

    /// <summary>
    /// A C# file taken out that no project of the tree holds now chooses by the change, and leaves no leg whole: a loose file no project ever compiled comes to nothing; one of a project whose folder moved to what is built on
    /// the project; one two projects took in from beside them to those two - by its path, or by a pattern none of whose files is left -, whose unchanged
    /// code calls another method without it, and to no other project's tests. So too where the graph is made only after the file is
    /// gone, as a fresh checkout's is, and nothing kept says who compiled it: the projects' own files do, or, naming code by a value
    /// no text tells, or in other letter case where the file system tells the two apart, or importing a file git ignores, are none, which is said of the file; of a loose one, where each project file tells all it takes in, nothing is said. Nor is one that stood in a project's own folder told to that project alone.
    /// </summary>
    [Theory]
    [InlineData("loose")]
    [InlineData("moved")]
    [InlineData("shared by path")]
    [InlineData("shared by pattern")]
    [InlineData("shared by pattern, fresh")]
    [InlineData("shared by pattern from a project, fresh")]
    [InlineData("shared by an import, fresh")]
    [InlineData("shared by an ignored import, fresh")]
    [InlineData("shared by a value, fresh")]
    [InlineData("shared by another case, fresh")]
    public async Task AFileTakenOutThatNoProjectHolds_ChoosesByTheChange_AndLeavesNoLegWhole(string how)
    {
        using var tree = await CodebaseGraphTree.CreateAsync();
        tree.Over([.. CodeGraphExtractors.OfThisBuild.All]);
        MsbuildProject Of(params string[] references) => new() { BuildWrites = false, Packages = ["xunit.v3"], References = references };
        var shared = how == "shared by path" ? "../shared/Clock.cs" : "../shared/*.cs";
        shared = how == "shared by another case, fresh" ? "../Shared/*.cs" : shared;
        var takes = how.StartsWith("shared", StringComparison.Ordinal);
        string[] apps = ["AppOne", "AppTwo"];

        foreach (var app in apps)
        {
            tree.Project($"{app}/{app}.csproj", how is "shared by an import, fresh" or "shared by an ignored import, fresh" ? Of() with { Imports = ["../common/shared.props"] } : Of() with { Included = takes ? [shared] : [] });
            tree.Write($"{app}/Tests.cs", $"namespace {app};\npublic class Tests {{ [Xunit.Fact] public void Tells() {{ {(takes ? "_ = 1.Tell();" : string.Empty)} }} }}\n");
            tree.Write($"{app}/Own.cs", "internal static class Own { public static int Tell(this object at) => 2; }\n");
        }

        tree.Project("Other/Other.csproj", Of());
        tree.Write("Other/OtherTests.cs", "namespace Other;\npublic class OtherTests { [Xunit.Fact] public void Others() { } }\n");
        tree.Project("Shop/Shop.csproj", Of());
        tree.Write("Shop/Till.cs", "namespace Shop;\npublic static class Till { public static int Of() => 1; }\n");
        tree.Project("ShopTests/ShopTests.csproj", Of("../Shop/Shop.csproj"));
        tree.Write("ShopTests/TillTests.cs", "namespace ShopTests;\npublic class TillTests { [Xunit.Fact] public void Tills() { _ = Shop.Till.Of(); } }\n");
        tree.Write("tools/pack.cs", "System.Console.WriteLine(1);\n");
        tree.Write("shared/Clock.cs", "internal static class Clock { public static int Tell(this int at) => 1; }\n");

        if (how == "shared by pattern from a project, fresh")
        {
            tree.Project("shared/Core.csproj", Of());
        }

        if (how is "shared by an import, fresh" or "shared by an ignored import, fresh")
        {
            tree.Write("common/shared.props", "<Project>\n  <ItemGroup>\n    <Compile Include=\"$(MSBuildThisFileDirectory)../shared/*.cs\" />\n  </ItemGroup>\n</Project>\n");
        }

        if (how == "shared by an ignored import, fresh")
        {
            tree.Write(".gitignore", "common/\n");
        }

        if (how == "shared by pattern")
        {
            tree.Write("shared/README.md", "# Shared\n");
        }

        if (how == "shared by a value, fresh")
        {
            foreach (var app in apps)
            {
                tree.Write($"{app}/{app}.csproj", (Of() with { Included = [shared] }).Text.Replace("../shared/*.cs", "$([System.IO.Path]::Combine('..', 'shared', '*.cs'))", StringComparison.Ordinal));
            }
        }

        await tree.CommitAsync();

        if (!how.EndsWith("fresh", StringComparison.Ordinal))
        {
            await tree.SyncAsync();
        }

        List<string> changed = [];

        switch (how)
        {
            case "loose":
                TakeOut("tools/pack.cs");
                break;

            case "moved":
                Directory.Move(Path.Combine(tree.Tree, "Shop"), Path.Combine(tree.Tree, "Store"));
                changed.AddRange(["Shop/Shop.csproj", "Shop/Till.cs", "Store/Shop.csproj", "Store/Till.cs", "ShopTests/ShopTests.csproj"]);
                tree.Project("ShopTests/ShopTests.csproj", Of("../Store/Shop.csproj"));
                break;

            default:
                TakeOut("shared/Clock.cs");

                foreach (var app in how == "shared by path" ? apps : [])
                {
                    tree.Project($"{app}/{app}.csproj", Of());
                    changed.Add($"{app}/{app}.csproj");
                }

                break;
        }

        var answer = (await AskAsync(tree, [.. changed])).Answer;

        Assert.Empty(answer.Unstated);
        Assert.DoesNotContain(answer.Doubts, doubt => doubt.Kind is GraphAffectedDoubts.Lacking or GraphAffectedDoubts.Untold);
        var said = answer.Doubts.Where(doubt => doubt.Why.Contains("no project file says it took it in", StringComparison.Ordinal)).ToList();
        var apart = how == "shared by another case, fresh" && !Core.FileSystem.PathCase.Nearest(CSharpTrees.Files, tree.Tree).Equals("a", "A");
        Assert.Equal(apart || how is "shared by a value, fresh" or "shared by an ignored import, fresh", said.Count > 0);
        Assert.All(said, doubt => Assert.EndsWith(" - `dssharness test` without --affected runs every one", doubt.Why, StringComparison.Ordinal));
        Assert.Equal(how switch { _ when apart => [], "loose" or "shared by a value, fresh" or "shared by an ignored import, fresh" => [], "moved" => ["TillTests"], _ => new[] { "Tests", "Tests" } }, answer.Tests.Select(reach => reach.Test.Types[^1]).Order(StringComparer.Ordinal));

        void TakeOut(string path)
        {
            File.Delete(Path.Combine(tree.Tree, path));
            changed.Add(path);
        }
    }

    /// <summary>
    /// A C# file a change adds where no project holds it, its text kept elsewhere than in the tree, is one added all the same: its units are untold, and the legs that may compile it run whole. Red where the disk is asked
    /// whether it was taken out.
    /// </summary>
    [Fact]
    public async Task AFileAddedWhoseTextIsKeptOutsideTheTree_IsUntold_NeverTakenForOneTakenOut()
    {
        using var kept = new TempDirectory();
        using var tree = await CodebaseGraphTree.CreateAsync();
        tree.Over([.. CodeGraphExtractors.OfThisBuild.All]);
        tree.Project("App/App.csproj", new MsbuildProject { BuildWrites = false, Packages = ["xunit.v3"] });
        tree.Write("App/Tests.cs", "public class Tests { [Xunit.Fact] public void Tells() { } }\n");
        await tree.CommitAsync();
        var file = kept.Combine("Fresh.cs");
        await File.WriteAllTextAsync(file, "public static class Fresh { }\n", Token);
        var added = new CodeFileSides("tools/Fresh.cs", CodeFileSide.Nothing, new CodeFileSide.Bytes(file, Core.FileSystem.FileContentHash.Of(await File.ReadAllBytesAsync(file, Token))));

        var answer = (await Core.Orchestration.Flow.SidesAffected.AskAsync(tree.Service, tree.Request(), "change", "the change", [added], [], programs: false, _ => throw new Xunit.Sdk.XunitException("No changed file says how a build is made."), Token)).Answer;

        Assert.Contains(answer.Doubts, doubt => doubt.Path == "tools/Fresh.cs" && doubt.Kind == GraphAffectedDoubts.Untold && doubt.Why.Contains("no project holds it in its folder", StringComparison.Ordinal));
        Assert.Equal(["tools/Fresh.cs"], Assert.Single(answer.Unstated).Files);
    }

    /// <summary>
    /// A C# file taken out that a project no sync could read says it takes in is untold, naming the project, and its legs run whole: what that project compiles is not known, and none of its tests is passed over in silence. So too where a file it may import says so.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AFileTakenOutThatAnUnreadProjectTookIn_IsUntold_AndItsLegsRunWhole(bool import)
    {
        using var tree = await CodebaseGraphTree.CreateAsync();
        tree.Over([.. CodeGraphExtractors.OfThisBuild.All]);
        tree.Project("App/App.csproj", new MsbuildProject { BuildWrites = false, Packages = ["xunit.v3"], Included = import ? [] : ["../shared/*.cs"], Imports = import ? ["../common/shared.props"] : [] });
        tree.Write("common/shared.props", "<Project>\n  <ItemGroup>\n    <Compile Include=\"$(MSBuildThisFileDirectory)../shared/*.cs\" />\n  </ItemGroup>\n</Project>\n");
        tree.Write("App/Tests.cs", "public class Tests { [Xunit.Fact] public void Tells() { } }\n");
        tree.Write("shared/Clock.cs", "internal static class Clock { }\n");
        await tree.CommitAsync();
        tree.Msbuild.Fail(Path.Combine(tree.Tree, "App", "App.csproj"), MsbuildStep.Properties, "error MSB4236: The SDK could not be found.");
        File.Delete(Path.Combine(tree.Tree, "shared/Clock.cs"));

        var answer = (await AskAsync(tree, "shared/Clock.cs")).Answer;

        Assert.Contains(answer.Doubts, doubt => doubt.Path == "shared/Clock.cs" && doubt.Kind == GraphAffectedDoubts.Untold && doubt.Why.Contains("the project 'App/App.csproj' says it takes it in", StringComparison.Ordinal));
        Assert.Equal(["shared/Clock.cs"], Assert.Single(answer.Unstated).Files);
    }

    /// <summary>
    /// A change of a file is one of every path of the tree that leads to it: a link that did not change, at a folder of a project, brings each test of the project that builds the file through it, whatever the language, the
    /// doubt naming the link and the file; another project's tests are not chosen, nor any where the file has no such path.
    /// </summary>
    [Theory]
    [InlineData("csharp")]
    [InlineData("python")]
    public async Task AChangeOfAFileALinkLeadsTo_RunsTheTestsOfWhatBuildsItThroughTheLink(string language)
    {
        var csharp = language == "csharp";
        using var tree = csharp ? await CodebaseGraphTree.CreateAsync() : (await CodebaseGraphTree.CreateAsync()).ByNames(language);
        tree.Over([.. CodeGraphExtractors.OfThisBuild.All]);
        var (code, was, now) = csharp ? ("Clock.cs", "public static class Clock { public static int Now() => 1; }\n", "public static class Clock { public static int Now() => 2; }\n") : ("clock.py", "def now():\n    return 1\n", "def now():\n    return 2\n");

        foreach (var app in new[] { "App", "Other" })
        {
            if (csharp)
            {
                tree.Project($"{app}/{app}.csproj", new MsbuildProject { BuildWrites = false, Packages = ["xunit.v3"] });
                tree.Write($"{app}/{app}Tests.cs", $"public class {app}Tests {{ [Xunit.Fact] public void Tells() {{ }} }}\n");
            }
            else
            {
                tree.Write($"{app}/pyproject.toml", $"[project]\nname = \"{app}\"\n");
                tree.Write($"{app}/test_{app}.py", "def test_tells():\n    assert True\n");
            }
        }

        tree.Write($"shared/{code}", was);
        tree.Write($"shared/plain/{code}", was);
        await tree.CommitAsync();
        TestLinks.DirectoryLink(Path.Combine(tree.Tree, "App", "Linked"), Path.Combine(tree.Tree, "shared"));
        await tree.SyncAsync();
        tree.Write($"shared/{code}", now);

        var answer = (await AskAsync(tree, $"shared/{code}")).Answer;

        Assert.Equal([csharp ? "App/AppTests.cs" : "App/test_App.py"], answer.Tests.Select(reach => reach.Test.Path));
        Assert.Equal([$"shared/{code}"], answer.Changes.Select(change => change.Path).Distinct());
        Assert.Contains(answer.Doubts, doubt => doubt.Path == $"App/Linked/{code}" && doubt.Why == $"it leads to 'shared/{code}', which changed, by a link the graph does not follow");
        TestLinks.RemoveDirectoryLink(Path.Combine(tree.Tree, "App", "Linked"));

        Assert.Empty((await AskAsync(tree, $"shared/{code}")).Answer.Tests);
    }

    /// <summary>
    /// A C# file a link outside every project leads to is built by the projects of its own path alone, where no project file says it takes it in there, nor may: no leg runs whole for it. Where one names it by the link its tests run, or the leg whole, and where one takes in code by a
    /// value no text tells, or references a project through the link, a file-based app as a project file, a leg may build it so, and runs whole: also where that project takes the file in from beside its own folder. Red where any path a link leads by is one a project may
    /// build, or only one below the folder of a project referenced so.
    /// </summary>
    [Theory]
    [InlineData("nothing", false)]
    [InlineData("an item", false)]
    [InlineData("a value", true)]
    [InlineData("a reference", true)]
    [InlineData("a reference", true, "src/Shared/Clock.cs")]
    [InlineData("a file-based app", true)]
    public async Task ALinkThatStandsInNoProject_RunsALegWholeOnlyWhereAProjectMayBuildByIt(string by, bool whole, string clock = "src/App/Clock.cs")
    {
        using var tree = await CodebaseGraphTree.CreateAsync();
        tree.Over([.. CodeGraphExtractors.OfThisBuild.All]);
        MsbuildProject Of() => new() { BuildWrites = false, Packages = ["xunit.v3"] };
        var led = clock.Replace("src/", "current/", StringComparison.Ordinal);
        tree.Project("src/App/App.csproj", Of() with { Included = clock.StartsWith("src/App/", StringComparison.Ordinal) ? [] : ["../Shared/Clock.cs"] });
        tree.Write(clock, "public static class Clock { public static int Now() => 1; }\n");
        tree.Write("src/App/AppTests.cs", "public class AppTests { [Xunit.Fact] public void Tells() { _ = Clock.Now(); } }\n");
        var other = Of() with { Included = by is "an item" or "a value" ? ["../current/App/Clock.cs"] : [], References = by == "a reference" ? ["../current/App/App.csproj"] : [] };
        tree.Project("Other/Other.csproj", other);
        tree.Write("Other/OtherTests.cs", "public class OtherTests { [Xunit.Fact] public void Others() { } }\n");

        if (by == "a file-based app")
        {
            tree.Write("tool/app.cs", "#:project ../current/App/App.csproj\n\nSystem.Console.WriteLine(Clock.Now());\n");
        }

        if (by == "a value")
        {
            tree.Write("Other/Other.csproj", other.Text.Replace("../current/App/Clock.cs", "$([System.IO.Path]::Combine('..', 'current', 'App', 'Clock.cs'))", StringComparison.Ordinal));
        }

        await tree.CommitAsync();
        TestLinks.DirectoryLink(Path.Combine(tree.Tree, "current"), Path.Combine(tree.Tree, "src"));

        try
        {
            await tree.SyncAsync();
            tree.Write(clock, "public static class Clock { public static int Now() => 2; }\n");

            var answer = (await AskAsync(tree, clock)).Answer;

            // git lists the files a junction leads to, so the graph holds the one Other names; of a link of its own it lists the link alone, and then the file Other names is one a leg may build, which runs whole.
            var held = OperatingSystem.IsWindows();
            Assert.Equal(by == "an item" && held ? ["AppTests.Tells", "OtherTests.Others"] : ["AppTests.Tells"], answer.Tests.Select(reach => reach.Test.Qualified).Order(StringComparer.Ordinal));
            Assert.Contains(answer.Doubts, doubt => doubt.Path == led && doubt.Why == $"it leads to '{clock}', which changed, by a link the graph does not follow");
            Assert.Equal(whole || (by == "an item" && !held) ? [led] : [], answer.Unstated.SelectMany(unstated => unstated.Files));
        }
        finally
        {
            TestLinks.RemoveDirectoryLink(Path.Combine(tree.Tree, "current"));
        }
    }

    /// <summary>Generated code the graph is told to keep out is compiled by its project's build all the same: a change of it runs every test of the project, and says why.</summary>
    [Fact]
    public async Task AChangeOfGeneratedCodeKeptOut_RunsEveryTestOfItsProject_SayingWhy()
    {
        using var tree = await CodebaseGraphTree.CreateAsync(CodebaseGraphShape.Default with { ExcludeGenerated = true });
        tree.Over([.. CodeGraphExtractors.OfThisBuild.All]);
        tree.Project("App/App.csproj", new MsbuildProject { BuildWrites = false, Packages = ["xunit.v3"] });
        tree.Write("App/Tests.cs", "public class Tests { [Xunit.Fact] public void Tells() { } }\n");
        tree.Write("App/Shop.Designer.cs", "// <auto-generated/>\npublic static class Shop { public static int Of() => 1; }\n");
        await tree.CommitAsync();
        await tree.SyncAsync();
        Assert.Equal(CodeFileStates.Generated, tree.Manifest().Files["App/Shop.Designer.cs"].State);
        tree.Write("App/Shop.Designer.cs", "// <auto-generated/>\npublic static class Shop { public static int Of() => 2; }\n");

        var answer = (await AskAsync(tree, "App/Shop.Designer.cs")).Answer;

        Assert.Equal(["App/Tests.cs"], answer.Tests.Select(reach => reach.Test.Path));
        Assert.Contains(answer.Doubts, doubt => doubt.Path == "App/Shop.Designer.cs" && doubt.Why.Contains("generated code", StringComparison.Ordinal));
    }

    private static CodeGraphResolvers Registered() => CodeGraphResolvers.OfThisBuild(Substitute.For<IProcessRunner>(), CSharpTrees.Files, new HarnessFactory().OrchestrationStore, TestHost.System);

    /// <summary>What the change of <paramref name="paths"/> since the last commit asks for, by the tree's own graph.</summary>
    internal static async Task<AffectedAsk> AskAsync(CodebaseGraphTree tree, params string[] paths)
    {
        var changed = new List<CodeFileSides>();

        foreach (var path in paths)
        {
            var file = Path.Combine(tree.Tree, path.Replace('/', Path.DirectorySeparatorChar));
            var before = (await tree.RunGitAsync("ls-tree", "--format=%(objectname)", "HEAD", path)).Trim();
            changed.Add(new CodeFileSides(path, before.Length > 0 ? new CodeFileSide.Blob(before) : CodeFileSide.Nothing, File.Exists(file) ? new CodeFileSide.Bytes(file, Core.FileSystem.FileContentHash.Of(await File.ReadAllBytesAsync(file, Token))) : CodeFileSide.Nothing));
        }

        return await Core.Orchestration.Flow.SidesAffected.AskAsync(tree.Service, tree.Request(), "change", "the change", changed, [], programs: false, _ => throw new Xunit.Sdk.XunitException("No changed file says how a build is made."), Token);
    }

    /// <summary><paramref name="inner"/>, but its older side bound by none, which the contract's own answer says.</summary>
    internal class OneSided(ICodeGraphResolver inner) : ICodeGraphResolver
    {
        protected ICodeGraphResolver Inner => inner;

        public string Language => inner.Language;

        public IReadOnlyList<string> Languages => inner.Languages;

        public IResolverPreparationEntry? Preparation => inner.Preparation;

        public IReadOnlyList<string> Reads => inner.Reads;

        public string? ProjectEnding => inner.ProjectEnding;

        public bool ReadsEach => inner.ReadsEach;

        public bool IsProjectFile(CodeGraphFile file) => inner.IsProjectFile(file);

        public Task<CodeGraphReading?> ReadingAsync(string root, CancellationToken cancellationToken = default) => inner.ReadingAsync(root, cancellationToken);

        public bool TellsOfGenerators(CodeGraphFile file) => true;

        public Task<CodeGraphGenerated> GeneratingAsync(CodeGraphGenerating request, CancellationToken cancellationToken = default) => inner.GeneratingAsync(request, cancellationToken);

        public Task<Func<string, CodeGraphUnits>> UnitsOfAsync(CodeGraphTree tree, Func<string, FileExtract?> held, IReadOnlySet<string> changed, CancellationToken cancellationToken = default) => inner.UnitsOfAsync(tree, held, changed, cancellationToken);

        public Task<CodeGraphJudgement> JudgeAsync(CodeGraphTree tree, CancellationToken cancellationToken = default) => inner.JudgeAsync(tree, cancellationToken);

        public Task<IReadOnlyDictionary<string, CodeGraphBoundFile>> BindAsync(CodeGraphResolveRequest request, CancellationToken cancellationToken = default) => inner.BindAsync(request, cancellationToken);
    }

    /// <summary>
    /// A resolver that binds as <paramref name="inner"/> does, and gives back every other file of its languages too, as it was: each time another object, under another tag, as a build that moved
    /// has a file of it bound again.
    /// </summary>
    /// <param name="inner">The resolver.</param>
    /// <param name="synced">Whether a sync's bind gives every file back, or a comparison's: one keeps what stands for the tree as it tagged it, so a comparison is asked of no other tags.</param>
    private sealed class GivingBackAll(ICodeGraphResolver inner, bool synced) : OneSided(inner), ICodeGraphResolver
    {
        private int _binds;

        public new async Task<IReadOnlyDictionary<string, CodeGraphBoundFile>> BindAsync(CodeGraphResolveRequest request, CancellationToken cancellationToken = default)
        {
            var bound = (await Inner.BindAsync(request, cancellationToken)).ToDictionary(StringComparer.Ordinal);
            var at = ++_binds;

            foreach (var (path, entry) in request.Entries.Where(entry => synced && Languages.Contains(entry.Value.Language)))
            {
                if ((bound.TryGetValue(path, out var its) ? its.Extract : request.Held(path)) is { Bound: true } extract)
                {
                    bound[path] = new CodeGraphBoundFile(Copy(extract), $"{its?.Tag ?? $"bound:{Language}:"}{at}");
                }
            }

            return bound;
        }

        public async Task<IReadOnlyDictionary<string, FileExtract>> BindVersionAsync(CodeGraphVersion version, CancellationToken cancellationToken = default)
        {
            var bound = (await Inner.BindVersionAsync(version, cancellationToken)).ToDictionary(StringComparer.Ordinal);

            foreach (var (path, _) in version.Side.Entries.Where(entry => !synced && Languages.Contains(entry.Value.Language)))
            {
                if (!bound.ContainsKey(path) && version.Held(path) is { } extract)
                {
                    bound[path] = Copy(extract);
                }
            }

            return bound;
        }

        /// <summary>What <paramref name="extract"/> says, no list of it the very one.</summary>
        private static FileExtract Copy(FileExtract extract)
            => extract with { Nodes = [.. extract.Nodes], References = [.. extract.References.Select(reference => reference with { Targets = reference.Targets is { } targets ? [.. targets] : null })] };
    }

    /// <summary><paramref name="inner"/>, but what it gives of an older side, and where <paramref name="both"/> of the tree too, bound to nothing as <paramref name="unbound"/> says.</summary>
    private sealed class BoundToNothing(ICodeGraphResolver inner, bool both, Func<FileExtract, FileExtract> unbound) : OneSided(inner), ICodeGraphResolver
    {
        async Task<IReadOnlyDictionary<string, CodeGraphBoundFile>> ICodeGraphResolver.BindAsync(CodeGraphResolveRequest request, CancellationToken cancellationToken)
        {
            var bound = await Inner.BindAsync(request, cancellationToken);
            return both ? bound.ToDictionary(file => file.Key, file => file.Value with { Extract = unbound(file.Value.Extract) }, StringComparer.Ordinal) : bound;
        }

        async Task<IReadOnlyDictionary<string, FileExtract>> ICodeGraphResolver.BindVersionAsync(CodeGraphVersion version, CancellationToken cancellationToken)
            => (await Inner.BindVersionAsync(version, cancellationToken)).ToDictionary(file => file.Key, file => unbound(file.Value), StringComparer.Ordinal);
    }

    /// <summary>One whose bind of an older side fails, saying <paramref name="why"/>.</summary>
    private sealed class FailingSide(ICodeGraphResolver inner, string why) : OneSided(inner), ICodeGraphResolver
    {
        public Task<IReadOnlyDictionary<string, FileExtract>> BindVersionAsync(CodeGraphVersion version, CancellationToken cancellationToken = default)
            => throw new CodeGraphLackingException(why);
    }
}
