using DssHarness.Core.Codebase;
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
            changes.Add(side.Language, nameof(OlderSide.Newer.Removed));
            changes.Add(side.Language, nameof(OlderSide.Newer.Renamed));
            changes.Add(side.Language, nameof(OlderSide.Newer.Retyped));
        }

        return changes;
    }

    /// <summary>
    /// A declaration taken out, renamed or retyped still chooses the test that named it, whose file no change touched, and that test alone. Red where the
    /// language's resolver binds no older side, or leaves out of its answer the files that side moves.
    /// </summary>
    [Theory]
    [MemberData(nameof(Changes))]
    public async Task ADeclarationAChangeTookAway_ChoosesTheUnchangedTestThatReachedIt_AndNoOther(string language, string change)
    {
        var side = OlderSide.All.Single(side => side.Language == language);

        if (side.Missing is { } missing)
        {
            BuildTools.LacksRunner(missing);
        }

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

    private static CodeGraphResolvers Registered() => CodeGraphResolvers.OfThisBuild(Substitute.For<IProcessRunner>(), CSharpTrees.Files, new HarnessFactory().OrchestrationStore, TestHost.System);

    /// <summary>What the change of <paramref name="path"/> since the last commit asks for, by the tree's own graph.</summary>
    internal static async Task<AffectedAsk> AskAsync(CodebaseGraphTree tree, string path)
    {
        var file = Path.Combine(tree.Tree, path.Replace('/', Path.DirectorySeparatorChar));
        var sides = new CodeFileSides(path, new CodeFileSide.Blob((await tree.RunGitAsync("rev-parse", $"HEAD:{path}")).Trim()), new CodeFileSide.Bytes(file, Core.FileSystem.FileContentHash.Of(await File.ReadAllBytesAsync(file, Token))));
        return await Core.Orchestration.Flow.SidesAffected.AskAsync(tree.Service, tree.Request(), "change", "the change", [sides], [], programs: false, Token);
    }

    /// <summary><paramref name="inner"/>, but its older side bound by none, which the contract's own answer says.</summary>
    private class OneSided(ICodeGraphResolver inner) : ICodeGraphResolver
    {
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

    /// <summary>One whose bind of an older side fails, saying <paramref name="why"/>.</summary>
    private sealed class FailingSide(ICodeGraphResolver inner, string why) : OneSided(inner), ICodeGraphResolver
    {
        public Task<IReadOnlyDictionary<string, FileExtract>> BindVersionAsync(CodeGraphVersion version, CancellationToken cancellationToken = default)
            => throw new CodeGraphLackingException(why);
    }
}
