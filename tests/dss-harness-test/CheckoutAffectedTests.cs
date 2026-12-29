using DssHarness.Core.Codebase;
using DssHarness.Core.Results;
using DssHarness.Core.Testing.Affected;

namespace DssHarness.Tests;

/// <summary>
/// What a checkout's own changes affect, with no run: what is compared with what, and that the answer is the checkout's own
/// graph's, by the references its compiler binds.
/// </summary>
public sealed class CheckoutAffectedTests
{
    private const string Price = "public static class Price\n{\n    public static int Of(int cents) => cents;\n}\n";
    private const string Rate = "public static class Rate\n{\n    public static int Of(int cents) => cents;\n}\n";
    private const string Tests = """
        using Xunit;

        public class ShopTests
        {
            [Fact] public void APrice() => Assert.Equal(5, Price.Of(5));

            [Fact] public void ARate() => Assert.Equal(5, Rate.Of(5));
        }
        """;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>
    /// A change is measured from where the branch left the one named: what the branch committed, what is not committed and a
    /// file git does not follow yet are its changes, and what the other branch committed since is none of them - so each test
    /// one of those reaches is chosen, and the test only the other branch's change would reach is not.
    /// </summary>
    [Fact]
    public async Task WhatTheBranchCommitted_AndWhatIsNotCommitted_AreTheChanges_NeverWhatTheOtherBranchDidSince()
    {
        using var tree = await ShopAsync();
        await tree.RunGitAsync("branch", "base");

        // The other branch moves on: compared with its tip, its change of the rate would be this checkout's, reversed.
        await tree.RunGitAsync("switch", "--quiet", "base");
        tree.Write("src/Rate.cs", Changed(Rate));
        await tree.CommitAsync();
        await tree.RunGitAsync("switch", "--quiet", "-");

        Assert.Equal((0, 0), Counts(await AskAsync(tree, tree.Tree, "base")));

        tree.Write("src/Price.cs", Changed(Price));
        var uncommitted = await AskAsync(tree, tree.Tree, "base");
        await tree.CommitAsync();
        var committed = await AskAsync(tree, tree.Tree, "base");
        tree.Write("tests/NewTests.cs", "using Xunit;\n\npublic class NewTests\n{\n    [Fact] public void ANew() => Assert.True(true);\n}\n");
        var untracked = await AskAsync(tree, tree.Tree, "base");

        Assert.Equal((1, "ShopTests.APrice"), (uncommitted.Files, Reached(uncommitted)));
        Assert.Equal((1, "ShopTests.APrice"), (committed.Files, Reached(committed)));
        Assert.Equal((2, "NewTests.ANew, ShopTests.APrice"), (untracked.Files, Reached(untracked)));
        Assert.Equal(("base", CheckoutAffected.Item, "what changed since 'base'"), (untracked.Reference, untracked.Ask.Item, untracked.Ask.Name));
        Assert.Null(untracked.Ask.Problem());
    }

    /// <summary>With nothing changed the ask selects nothing, and no graph is made to say so.</summary>
    [Fact]
    public async Task WithNothingChanged_TheAskSelectsNothing_AndMakesNoGraph()
    {
        using var tree = await ShopAsync();

        var asked = await AskAsync(tree, tree.Tree, "HEAD");

        Assert.True(asked.Ask.SelectsNothing);
        Assert.Equal((0, await tree.HeadAsync()), (asked.Files, asked.Commit));
        Assert.False(Directory.Exists(CheckoutGraph.LayoutOf(tree.Tree).GraphDirectory));
    }

    /// <summary>
    /// A linked worktree's changes are asked of its own graph, by its own files: a change in it reaches the test it holds, and
    /// the main checkout, asked beside it, changed nothing.
    /// </summary>
    [Fact]
    public async Task ALinkedWorktree_IsAskedOfItsOwnFiles()
    {
        using var tree = await ShopAsync();
        var worktree = await tree.WorktreeAsync("ann");
        CodebaseGraphTree.WriteIn(worktree, "src/Rate.cs", Changed(Rate));

        var there = await AskAsync(tree, worktree, "HEAD");
        var here = await AskAsync(tree, tree.Tree, "HEAD");

        Assert.Equal("ShopTests.ARate", Reached(there));
        Assert.Equal((0, 0), Counts(here));
        Assert.Equal("'test --affected'", Assert.Single(tree.Store.ReadGraphSyncs(CheckoutGraph.LayoutOf(worktree)).Select(sync => sync.Why).Distinct()));
    }

    /// <summary>
    /// A file that can be run and could not is changed, though its content is not: as git holds whether it can, which a system
    /// that keeps no such bit answers alike.
    /// </summary>
    [Fact]
    public async Task AFileMadeOneThatCanBeRun_IsAChangeOfIt()
    {
        using var tree = await ShopAsync();
        var before = await tree.HeadAsync();
        await tree.RunGitAsync("update-index", "--chmod=+x", "src/Price.cs");
        await tree.RunGitAsync("commit", "--quiet", "-m", "it runs");

        if (tree.Harness.FilePermissions.KeepsExecutable)
        {
            tree.Harness.FilePermissions.SetExecutable(Path.Combine(tree.Tree, "src", "Price.cs"), true);
        }

        var asked = await AskAsync(tree, tree.Tree, before);

        Assert.Equal((1, "src/Price.cs"), (asked.Files, string.Join(", ", asked.Ask.Answer.Changes.Select(change => change.Path).Distinct())));
    }

    /// <summary>
    /// A file that is gone is a change of what it held: each test that reached it as it was is chosen by it, and it is no file
    /// that could not be read.
    /// </summary>
    [Fact]
    public async Task AFileTakenOut_ChoosesTheTestThatReachedIt()
    {
        using var tree = await ShopAsync();
        File.Delete(Path.Combine(tree.Tree, "src", "Rate.cs"));

        var asked = await AskAsync(tree, tree.Tree, "HEAD");

        Assert.Equal((1, "ShopTests.ARate"), (asked.Files, Reached(asked)));
        Assert.DoesNotContain(asked.Ask.Answer.Doubts, doubt => doubt.Path == "src/Rate.cs");
    }

    /// <summary>A changed file marked as one git need not look at, by either mark, is a change as any other is, so the test that reaches it is chosen.</summary>
    /// <param name="mark">The mark.</param>
    [Theory]
    [InlineData("--assume-unchanged")]
    [InlineData("--skip-worktree")]
    public async Task AFileMarkedAsNotToBeLookedAt_ChoosesTheTestThatReachesIt(string mark)
    {
        using var tree = await ShopAsync();
        await tree.RunGitAsync("update-index", mark, "src/Rate.cs", "src/Price.cs");
        tree.Write("src/Rate.cs", Changed(Rate));

        var asked = await AskAsync(tree, tree.Tree, "HEAD");

        Assert.Equal((1, "ShopTests.ARate"), (asked.Files, Reached(asked)));
    }

    /// <summary>
    /// A file renamed is one gone and one that came, and the same code: what names its declarations binds to them as it did, so
    /// nothing of the code changed and no test is chosen. Its code changed as well, the test that reaches it is, and no other.
    /// </summary>
    [Fact]
    public async Task AFileRenamed_IsOneGoneAndOneThatCame_AndTheSameCode()
    {
        using var tree = await ShopAsync();
        await tree.RunGitAsync("mv", "src/Rate.cs", "src/Tariff.cs");

        var renamed = await AskAsync(tree, tree.Tree, "HEAD");
        tree.Write("src/Tariff.cs", Changed(Rate));
        var changed = await AskAsync(tree, tree.Tree, "HEAD");

        Assert.Equal((2, string.Empty), (renamed.Files, Reached(renamed)));
        Assert.Empty(renamed.Ask.Answer.Changes);
        Assert.Equal((2, "ShopTests.ARate"), (changed.Files, Reached(changed)));
        Assert.Equal(["src/Tariff.cs"], changed.Ask.Answer.Changes.Select(change => change.Path).Distinct());
    }

    /// <summary>
    /// A link is read by the target it names, as git holds one, and never through it: one led elsewhere is a change of the
    /// link alone, one left as it was is none, though what it leads to changed. Skipped where this machine may make no link.
    /// </summary>
    [Fact]
    public async Task ALink_IsReadByTheTargetItNames()
    {
        using var tree = await ShopAsync();
        await tree.RunGitAsync("config", "core.symlinks", "true");
        var link = Path.Combine(tree.Tree, "docs.md");

        TestLinks.OrSkip(() => File.CreateSymbolicLink(link, "one.md"));
        tree.Write("one.md", "# One\n");
        tree.Write("two.md", "# Two\n");
        await tree.CommitAsync();

        tree.Write("one.md", "# Another\n");
        var through = await AskAsync(tree, tree.Tree, "HEAD");
        File.Delete(link);
        TestLinks.OrSkip(() => File.CreateSymbolicLink(link, "two.md"));
        var led = await AskAsync(tree, tree.Tree, "HEAD");

        Assert.Equal((1, "one.md"), (through.Files, string.Join(", ", through.Ask.Answer.Changes.Select(change => change.Path).Distinct())));
        Assert.Equal((2, "docs.md, one.md"), (led.Files, string.Join(", ", led.Ask.Answer.Changes.Select(change => change.Path).Distinct().Order(StringComparer.Ordinal))));
    }

    /// <summary>
    /// A link to a folder, whose name says no language, stands in the project whose build reads what is below it: one the change makes, leads elsewhere or takes away runs that project's tests, and no other's. One to a
    /// document runs none.
    /// </summary>
    [Theory]
    [InlineData("made")]
    [InlineData("moved")]
    [InlineData("taken away")]
    [InlineData("document")]
    public async Task ALinkToAFolder_RunsTheTestsOfTheProjectItStandsIn(string how)
    {
        using var tree = await ShopAsync();
        await tree.RunGitAsync("config", "core.symlinks", "true");
        tree.Project("App/App.csproj", new MsbuildProject { BuildWrites = false, Packages = ["xunit.v3"] });
        tree.Write("App/AppTests.cs", "public class AppTests { [Xunit.Fact] public void Tells() { } }\n");
        tree.Write("shared/v1/Clock.cs", "public static class Clock { public static int Now() => 1; }\n");
        tree.Write("shared/v2/Clock.cs", "public static class Clock { public static int Now() => 2; }\n");
        tree.Write("shared/NOTES", "Notes.\n");
        var link = Path.Combine(tree.Tree, "App", "Linked");

        if (how is "moved" or "taken away")
        {
            TestLinks.OrSkip(() => Directory.CreateSymbolicLink(link, Path.Combine("..", "shared", "v1")));
        }

        await tree.CommitAsync();

        if (how is "moved" or "taken away")
        {
            Directory.Delete(link);
        }

        if (how != "taken away")
        {
            TestLinks.OrSkip(() => Directory.CreateSymbolicLink(link, Path.Combine("..", "shared", how == "document" ? "NOTES" : "v2")));
        }

        var asked = await AskAsync(tree, tree.Tree, "HEAD");

        Assert.Equal(1, asked.Files);
        Assert.Equal(how == "document" ? [] : ["AppTests.Tells"], asked.Ask.Answer.Tests.Select(reach => reach.Test.Qualified).Distinct());
        Assert.Contains(asked.Ask.Answer.Doubts, doubt => doubt.Path == "App/Linked" && doubt.Why.Contains("a link, which the graph does not follow", StringComparison.Ordinal));
    }

    /// <summary>
    /// A submodule that moves or goes inside a project runs every test of that project, which compiles its code as it does what is below a link; one that stands in no project
    /// runs those of each project that references one in it or takes in files of it, and is said alone where none does. Red where what moved is only said, or is looked at only by where it stands.
    /// </summary>
    [Theory]
    [InlineData("App/Vendor", true, true)]
    [InlineData("App/Vendor", false, true)]
    [InlineData("vendor", true, false)]
    [InlineData("vendor", true, true, "a reference")]
    [InlineData("vendor", true, true, "an item")]
    public async Task ASubmoduleThatMoves_RunsTheTestsOfTheProjectItStandsIn(string at, bool moved, bool runs, string? by = null)
    {
        using var away = new TempDirectory();
        using var tree = await CodebaseGraphTree.CreateAsync();
        tree.Over([.. CodeGraphExtractors.OfThisBuild.All]);
        var initialised = await tree.Harness.InitService.InitializeAsync(tree.Tree, Token);
        Assert.True(initialised.Succeeded, initialised.Message);
        tree.Project("App/App.csproj", new MsbuildProject { BuildWrites = false, Packages = ["xunit.v3"], References = by == "a reference" ? ["../vendor/Lib/Lib.csproj"] : [], Included = by == "an item" ? ["../vendor/**/*.cs"] : [] });
        tree.Project("Other/Other.csproj", new MsbuildProject { BuildWrites = false, Packages = ["xunit.v3"] });
        tree.Write("Other/OtherTests.cs", "public class OtherTests { [Xunit.Fact] public void Others() { } }\n");

        tree.Write("App/AppTests.cs", "public class AppTests { [Xunit.Fact] public void Tells() { } }\n");
        var inside = Path.Combine([tree.Tree, .. at.Split('/')]);
        Directory.CreateDirectory(inside);
        await tree.Harness.InitializeGitRepositoryAsync(inside, Token);

        if (by is not null)
        {
            tree.Project($"{at}/Lib/Lib.csproj", new MsbuildProject { BuildWrites = false });
            tree.Write($"{at}/Lib/Rate.cs", "public static class Rate { public static int Of() => 1; }\n");
            await tree.RunGitAsync("-C", inside, "add", ".");
        }

        await tree.RunGitAsync("-C", inside, "commit", "--quiet", "--allow-empty", "-m", "one");
        await tree.CommitAsync();
        Assert.StartsWith("160000 ", await tree.RunGitAsync("ls-tree", "HEAD", at), StringComparison.Ordinal);

        if (moved)
        {
            await tree.RunGitAsync("-C", inside, "commit", "--quiet", "--allow-empty", "-m", "two");
        }
        else
        {
            await tree.RunGitAsync("rm", "--quiet", "--cached", at);
            Directory.Move(inside, away.Combine("gone"));
        }

        var asked = await AskAsync(tree, tree.Tree, "HEAD");

        Assert.Equal(runs ? ["AppTests.Tells"] : [], asked.Ask.Answer.Tests.Select(reach => reach.Test.Qualified).Distinct());
        Assert.Contains(asked.Ask.Answer.Doubts, doubt => doubt.Path == at && doubt.Why.Contains("it is a repository of its own, whose files are none of this one's", StringComparison.Ordinal));
    }

    /// <summary>
    /// A repository of its own inside the checkout is no file of the checkout's: it is said, never read as one, and the changes
    /// beside it choose as they would without it.
    /// </summary>
    [Fact]
    public async Task ARepositoryInsideTheCheckout_IsSaid_AndTheRestChooses()
    {
        using var tree = await ShopAsync();
        var inside = Path.Combine(tree.Tree, "vendor");
        Directory.CreateDirectory(inside);
        await tree.Harness.InitializeGitRepositoryAsync(inside, Token);
        tree.Write("src/Price.cs", Changed(Price));

        var asked = await AskAsync(tree, tree.Tree, "HEAD");

        Assert.Equal((2, "ShopTests.APrice"), (asked.Files, Reached(asked)));
        Assert.Contains(asked.Ask.Answer.Doubts, doubt => doubt.Path == "vendor" && doubt.Why.Contains("it is a repository of its own, whose files are none of this one's", StringComparison.Ordinal));
    }

    /// <summary>
    /// With no commit named the default branch is the base; where none is here the ask is refused, naming the option that says
    /// one, and a name of no commit is refused as every command that measures a change refuses it.
    /// </summary>
    [Fact]
    public async Task WithNoCommitNamed_TheDefaultBranchIsTheBase_AndOneThatIsNotHereIsRefused()
    {
        using var tree = await ShopAsync();
        await tree.RunGitAsync("branch", "-M", "main");
        await tree.RunGitAsync("switch", "--quiet", "-c", "work");

        var found = await AskAsync(tree, tree.Tree, null);
        await tree.RunGitAsync("branch", "-D", "main");
        var none = await Assert.ThrowsAsync<HarnessException>(() => AskAsync(tree, tree.Tree, null));
        var unknown = await Assert.ThrowsAsync<HarnessException>(() => AskAsync(tree, tree.Tree, "nowhere"));

        Assert.Equal("main", found.Reference);
        Assert.Equal(
            (HarnessExit.Refused, "No default branch was found to compare with (tried the remote's own HEAD, then origin/main, origin/master, main, master). Fetch the remote, or name the commit to compare with: --affected <ref>."),
            (none.ExitCode, none.Message));
        Assert.Equal((HarnessExit.CommandFailed, "'nowhere' does not name a commit, so there is nothing to compare against."), (unknown.ExitCode, unknown.Message));
    }

    /// <summary>
    /// An ask of a graph another process left reads the extracts of the files that can answer it, whatever else the tree holds: of a
    /// change of a document, the document's and the projects' alone, however many files of every kind stand beside it; of a change of a
    /// type's constructor, the type's own and the projects' alone: that its maker's file is bound is told by the tag it was bound with, and
    /// what its code says of the constructor by the graph's tables. Red where a question of the whole
    /// tree - which types generated code declares, which files no build binds, which tell of generators, which code says no
    /// constructor - reads every file to find those that say it.
    /// </summary>
    [Fact]
    public async Task AnAskOfAKeptGraph_ReadsTheExtractsOfWhatCanAnswer_AndOfNoOtherFile()
    {
        const string Basket = "public sealed class Basket\n{\n    public Basket(int cents) => Cents = cents;\n\n    public int Cents { get; }\n}\n";
        using var tree = await ShopAsync();
        tree.Write("src/Basket.cs", Basket);
        tree.Write("tests/BasketTests.cs", "using Xunit;\n\npublic class BasketTests\n{\n    [Fact] public void ABasket() => Assert.Equal(5, new Basket(5).Cents);\n}\n");
        tree.Write("one.md", "# One\n\nWords.\n");

        foreach (var at in Enumerable.Range(0, 12))
        {
            tree.Write($"more/note{at}.md", $"# Note {at}\n");
            tree.Write($"more/data{at}.json", $"{{ \"at\": {at} }}\n");
            tree.Write($"src/More{at}.cs", $"public static class More{at}\n{{\n    public static int At => {at};\n}}\n");
        }

        await tree.CommitAsync();

        tree.Write("one.md", "# One\n\nOther words.\n");
        var (document, read) = await ReadAsync();

        Assert.Equal((1, 0), Counts(document));
        Assert.All(read, path => Assert.True(path == "one.md" || path.EndsWith(".csproj", StringComparison.Ordinal), path));

        tree.Write("one.md", "# One\n\nWords.\n");
        tree.Write("src/Basket.cs", Basket.Replace("=> Cents = cents;", "=> Cents = cents + 1;", StringComparison.Ordinal));
        (var constructor, read) = await ReadAsync();

        Assert.Equal((1, "BasketTests.ABasket"), (constructor.Files, Reached(constructor)));
        Assert.Contains("src/Basket.cs", read);
        Assert.All(read, path => Assert.True(path == "src/Basket.cs" || path.EndsWith(".csproj", StringComparison.Ordinal), path));

        // What an ask answers, and the files whose extracts it read for that: asked again by a process that holds nothing of the
        // graph, whose sync finds nothing changed since the one before and so reads none.
        async Task<(CheckoutAsk Asked, IReadOnlyList<string> Read)> ReadAsync()
        {
            var layout = CheckoutGraph.LayoutOf(tree.Tree);
            await AskAsync(tree.Restarted(), tree.Tree, "HEAD");
            var opened = new Opened(tree.Harness.FileSystem);
            tree.WithFiles(opened);
            var asked = await AskAsync(tree, tree.Tree, "HEAD");
            var named = tree.Store.ReadGraphManifest(layout)!.Files.Where(file => file.Value.Extract is not null).ToDictionary(file => Path.GetFullPath(layout.GraphExtractFile(file.Value.Extract!)), file => file.Key, StringComparer.OrdinalIgnoreCase);

            return (asked, [.. opened.Paths.Select(Path.GetFullPath).Where(named.ContainsKey).Select(path => named[path]).Distinct().Order(StringComparer.Ordinal)]);
        }
    }

    /// <summary>The file system, keeping the path of each file opened to be read.</summary>
    private sealed class Opened(DssHarness.Core.FileSystem.IFileSystem inner) : PassThroughFileSystem(inner)
    {
        public System.Collections.Concurrent.ConcurrentQueue<string> Paths { get; } = new();

        public override Stream OpenRead(string path)
        {
            Paths.Enqueue(path);
            return base.OpenRead(path);
        }
    }

    /// <summary>A shop <c>init</c> set up: a price, a rate, and a test of each, committed.</summary>
    private static async Task<CodebaseGraphTree> ShopAsync()
    {
        var tree = await CodebaseGraphTree.RepositoryAsync(("src/Price.cs", Price), ("src/Rate.cs", Rate), ("tests/ShopTests.cs", Tests));
        var initialised = await tree.Harness.InitService.InitializeAsync(tree.Tree, Token);
        Assert.True(initialised.Succeeded, initialised.Message);
        await tree.CommitAsync();
        return tree;
    }

    private static string Changed(string source) => source.Replace("=> cents;", "=> cents + 1;", StringComparison.Ordinal);

    private static Task<CheckoutAsk> AskAsync(CodebaseGraphTree tree, string at, string? reference)
        => new CheckoutAffected(tree.Harness.ContextLoader, tree.Service, tree.Harness.GitClient, tree.Harness.FileSystem, tree.Harness.FilePermissions, tree.Harness.Platform, tree.Harness.Output)
            .AskAsync(at, new AffectedSince(reference), programs: false, Token);

    /// <summary>The tests reached, in order, as one text: a tuple compares a list by reference.</summary>
    private static string Reached(CheckoutAsk asked) => string.Join(", ", asked.Ask.Answer.Tests.Select(reach => reach.Test.Qualified).Order(StringComparer.Ordinal));

    private static (int Files, int Tests) Counts(CheckoutAsk asked) => (asked.Files, asked.Ask.Answer.Tests.Count);
}
