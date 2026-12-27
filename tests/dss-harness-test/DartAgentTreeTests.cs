using DssHarness.Core.Codebase;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Repository;
using DssHarness.Core.Testing.Affected;

namespace DssHarness.Tests;

/// <summary>What an agent changes in a Dart package of its own tree chooses, where pub resolved that package to the main checkout's copy.</summary>
public sealed class DartAgentTreeTests
{
    private const string Core = "packages/core/lib/core.dart";
    private const string Prices = "test/price_test.dart.main.'prices'";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>
    /// A main checkout whose package another of it uses by its whole path, as pub writes one given so, and the tree create-agent makes of it, resolved by the same
    /// path: the agent changes its own copy, and the test that uses what it changed is chosen, and no other - as <c>test --affected</c> asks in that tree, and as a run
    /// asks of the agent's view, made from the main checkout's. Red where such a tree is no checkout of the main one's repository: the package is one outside, and
    /// no test is chosen, in silence.
    /// </summary>
    [Fact]
    public async Task AnAgentsOwnCopyOfAPackageResolvedToTheMainCheckout_ChoosesTheTestThatUsesIt_AndNoOther()
    {
        using var temp = new TempDirectory();
        using var beside = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        DartTree.Need(kit.Harness.ProcessRunner);
        var test = DartTree.WriteTestPackage(beside.Path);
        var core = Path.Combine(kit.Main, "packages", "core");

        OrchestrationKit.Write(kit.Main, "pubspec.yaml", $"name: shop\nenvironment: {{sdk: ^3.5.0}}\ndependencies:\n  core: {{path: '{core.Replace('\\', '/')}'}}\n");
        OrchestrationKit.Write(kit.Main, "packages/core/pubspec.yaml", "name: core\nenvironment: {sdk: ^3.5.0}\n");
        OrchestrationKit.Write(kit.Main, Core, "int price() => 1;\nint weight() => 2;\n");
        OrchestrationKit.Write(kit.Main, "test/price_test.dart", Testing("prices", "price"));
        OrchestrationKit.Write(kit.Main, "test/weight_test.dart", Testing("weighs", "weight"));
        await File.AppendAllTextAsync(Path.Combine(kit.Main, ".gitignore"), "\n.dart_tool/\n", Token);
        DartTree.WriteConfig(kit.Main, ("shop", kit.Main), ("core", core), ("test", test));
        await kit.Harness.CommitAllAsync(kit.Main, "shop", Token);

        var request = new CodebaseGraphSync(new HarnessLayout(kit.Main, kit.Main), kit.Layout, CodebaseGraphShape.Default, OrchestrationKit.Settings.Root!, false, "test");
        await kit.Harness.CodebaseGraph.SyncAsync(request, Token);

        var tree = await kit.CreateAgentAsync("a1");
        DartTree.WriteConfig(tree, ("shop", tree), ("core", core), ("test", test));
        OrchestrationKit.Write(tree, Core, "int price() => 3;\nint weight() => 2;\n");

        var typed = await new CheckoutAffected(kit.Harness.ContextLoader, kit.Harness.CodebaseGraph, kit.Harness.GitClient, kit.Harness.FileSystem, kit.Harness.FilePermissions, kit.Harness.Platform, kit.Harness.Output)
            .AskAsync(tree, new AffectedSince("HEAD"), programs: false, Token);
        Assert.Equal(1, typed.Files);
        Chosen(typed.Ask);

        var file = Path.Combine([tree, .. Core.Split('/')]);
        var sides = new CodeFileSides(
            Core,
            new CodeFileSide.Blob((await kit.Harness.RunGitAsync(tree, ["rev-parse", $"HEAD:{Core}"], Token)).StandardOutput.Trim()),
            new CodeFileSide.Bytes(file, FileContentHash.Of(await File.ReadAllBytesAsync(file, Token))));
        Chosen(await SidesAffected.AskAsync(kit.Harness.CodebaseGraph, request with { Worktree = new CodebaseGraphWorktree("a1", tree) }, "one", "work item one", [sides], [], programs: false, _ => throw new Xunit.Sdk.XunitException("No changed file says how a build is made."), Token));

        static void Chosen(AffectedAsk ask)
        {
            Assert.Empty(ask.Answer.Lacking);
            Assert.Empty(ask.Answer.Doubts);
            Assert.Equal([Prices], ask.Answer.Tests.Select(reached => reached.Test.Qualified).Order(StringComparer.Ordinal));
        }

        static string Testing(string name, string calls) => $"import 'package:core/core.dart';\nimport 'package:test/test.dart';\n\nvoid main() {{\n  test('{name}', () {{ {calls}(); }});\n}}\n";
    }
}
