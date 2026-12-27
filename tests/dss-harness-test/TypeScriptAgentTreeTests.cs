using DssHarness.Core.Codebase;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Repository;
using DssHarness.Core.Testing.Affected;

namespace DssHarness.Tests;

/// <summary>What an agent changes in a TypeScript package of its own tree chooses, where the packages are installed in the main checkout alone, a workspace's linked to its own copy there.</summary>
public sealed class TypeScriptAgentTreeTests
{
    private const string Core = "packages/core/src/core.ts";
    private const string Configuration = """{ "compilerOptions": { "module": "nodenext", "types": [], "strict": true } }""";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>
    /// A main checkout whose workspace a package manager linked in its <c>node_modules</c>, and the tree create-agent makes of it, which has none: the agent changes its own copy
    /// of a package, and the test that uses what it changed is chosen, and no other - as <c>test --affected</c> asks in that tree, and as a run asks of the agent's
    /// view, made from the main checkout's. Red where such a tree is no checkout of the main one's repository.
    /// </summary>
    [Theory]
    [InlineData("6")]
    [InlineData("7")]
    public async Task AnAgentsOwnCopyOfAPackageLinkedInTheMainCheckout_ChoosesTheTestThatUsesIt_AndNoOther(string major)
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        TypeScriptTrees.InstallIn(kit.Main, major);
        OrchestrationKit.Write(kit.Main, "package.json", """{ "name": "shop", "type": "module", "dependencies": { "@acme/core": "*" } }""");
        OrchestrationKit.Write(kit.Main, "tsconfig.json", Configuration.Replace("} }", "}, \"include\": [\"test\"] }", StringComparison.Ordinal));
        OrchestrationKit.Write(kit.Main, "packages/core/package.json", """{ "name": "@acme/core", "type": "module", "exports": "./src/core.ts" }""");
        OrchestrationKit.Write(kit.Main, "packages/core/tsconfig.json", Configuration);
        OrchestrationKit.Write(kit.Main, Core, "export function price() { return 1; }\nexport function weight() { return 2; }\n");
        OrchestrationKit.Write(kit.Main, "test/runner.d.ts", "declare function it(name: string, run: () => void): void;\n");
        OrchestrationKit.Write(kit.Main, "test/price.test.ts", Testing("prices", "price"));
        OrchestrationKit.Write(kit.Main, "test/weight.test.ts", Testing("weighs", "weight"));
        Directory.CreateDirectory(Path.Combine(kit.Main, "node_modules", "@acme"));
        TestLinks.DirectoryLink(Path.Combine(kit.Main, "node_modules", "@acme", "core"), Path.Combine(kit.Main, "packages", "core"));
        await File.AppendAllTextAsync(Path.Combine(kit.Main, ".gitignore"), "\nnode_modules\n", Token);
        await kit.Harness.CommitAllAsync(kit.Main, "shop", Token);

        var request = new CodebaseGraphSync(new HarnessLayout(kit.Main, kit.Main), kit.Layout, CodebaseGraphShape.Default, OrchestrationKit.Settings.Root!, false, "test");
        await kit.Harness.CodebaseGraph.SyncAsync(request, Token);

        var tree = await kit.CreateAgentAsync("a1");
        OrchestrationKit.Write(tree, Core, "export function price() { return 3; }\nexport function weight() { return 2; }\n");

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
            Assert.Equal(["test/price.test.ts.'prices'"], ask.Answer.Tests.Select(reached => reached.Test.Qualified));
        }

        static string Testing(string name, string calls) => $"import {{ {calls} }} from '@acme/core';\nit('{name}', () => {{ {calls}(); }});\n";
    }

    /// <summary>
    /// The components of an agent's tree are made and bound by the main checkout's Vue tools, and from what was made there: the template it changes in its own copy chooses the test
    /// that mounts it, and no other.
    /// </summary>
    [Fact]
    public async Task AnAgentsOwnCopyOfAComponent_IsBoundByTheMainCheckoutsVueTools()
    {
        const string Cart = "src/Cart.vue";
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        TypeScriptTrees.InstallVueIn(kit.Main);
        OrchestrationKit.Write(kit.Main, "package.json", """{ "name": "shop", "type": "module" }""");
        OrchestrationKit.Write(kit.Main, "tsconfig.json", VueResolverTests.Configuration);
        OrchestrationKit.Write(kit.Main, Cart, "<script setup lang=\"ts\">\nconst total = 1;\n</script>\n<template><b>{{ total }}</b></template>\n");
        OrchestrationKit.Write(kit.Main, "src/Other.vue", "<template><b /></template>\n");
        OrchestrationKit.Write(kit.Main, "src/runner.d.ts", "declare function it(name: string, run: () => void): void;\ndeclare function mount(component: object): void;\n");
        OrchestrationKit.Write(kit.Main, "src/cart.test.ts", "import Cart from './Cart.vue';\nit('mounts', () => { mount(Cart); });\n");
        OrchestrationKit.Write(kit.Main, "src/other.test.ts", "import Other from './Other.vue';\nit('is apart', () => { mount(Other); });\n");
        await File.AppendAllTextAsync(Path.Combine(kit.Main, ".gitignore"), "\nnode_modules\n", Token);
        await kit.Harness.CommitAllAsync(kit.Main, "shop", Token);
        await kit.Harness.CodebaseGraph.SyncAsync(new CodebaseGraphSync(new HarnessLayout(kit.Main, kit.Main), kit.Layout, CodebaseGraphShape.Default, OrchestrationKit.Settings.Root!, false, "test"), Token);

        var tree = await kit.CreateAgentAsync("a1");
        OrchestrationKit.Write(tree, Cart, "<script setup lang=\"ts\">\nconst total = 1;\n</script>\n<template><i>{{ total }}</i></template>\n");

        var ask = (await new CheckoutAffected(kit.Harness.ContextLoader, kit.Harness.CodebaseGraph, kit.Harness.GitClient, kit.Harness.FileSystem, kit.Harness.FilePermissions, kit.Harness.Platform, kit.Harness.Output)
            .AskAsync(tree, new AffectedSince("HEAD"), programs: false, Token)).Ask;

        Assert.Empty(ask.Answer.Lacking);
        Assert.Empty(ask.Answer.Doubts);
        Assert.Equal(["src/cart.test.ts.'mounts'"], ask.Answer.Tests.Select(reached => reached.Test.Qualified));
    }
}
