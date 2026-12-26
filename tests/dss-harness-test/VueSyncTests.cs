using DssHarness.Core.Codebase;
using DssHarness.Core.Codebase.Languages;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Orchestration;

namespace DssHarness.Tests;

/// <summary>
/// Syncs of a repository of Vue components that follow one another, through the graph's service and the real tools
/// (<see cref="TypeScriptTrees.InstallVueIn"/>), and what a change of a component chooses of the tests that mount it.
/// </summary>
public sealed class VueSyncTests
{
    private const string Use = "vue:src/Use.vue";
    private const string Mounted = "import { mount } from '@vue/test-utils';\nimport { test } from 'vitest';\nimport Cart from '../src/Cart.vue';\ntest('shows the cart', () => { mount(Cart).vm.again(); });\n";
    private const string Apart = "import { mount } from '@vue/test-utils';\nimport { test } from 'vitest';\nimport Other from '../src/Other.vue';\ntest('shows another', () => { mount(Other); });\n";
    private const string Item = "<script setup lang=\"ts\">\ndefineProps<{ at: number }>();\n</script>\n<template><i>{{ at }}</i></template>\n";
    private const string Cart = """
        <script setup lang="ts">
        import { ref } from 'vue';
        import Item from './Item.vue';
        const total = ref(1);
        const colour = ref('red');
        function again() { total.value++; }
        defineExpose({ again });
        </script>

        <template>
          <p class="big" @click="again">{{ total }}<Item :at="total" /></p>
        </template>

        <style scoped>
        .big { color: v-bind(colour); }
        </style>
        """;

    /// <summary>
    /// A component no change touched is bound to what the files it names hold now - a function moved in its file, of another name, a component whose prop is
    /// gone, a file gone and come back -, and each sync leaves the graph a whole build of the same tree makes.
    /// </summary>
    /// <param name="registered">Whether it takes a component by the tag a declaration registers it by for every template, and imports none.</param>
    /// <param name="ignored">Whether that declaration is a generated one git ignores.</param>
    /// <param name="again">Whether each sync is of a process begun again, as each command's is.</param>
    /// <param name="second">Whether Vue's tools are of version 2.2, which write their own types into each component they make.</param>
    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, false)]
    [InlineData(true, true, false)]
    [InlineData(true, false, true)]
    [InlineData(true, true, true)]
    [InlineData(false, false, false, true)]
    [InlineData(true, true, true, true)]
    public async Task EachSync_LinksAnUnchangedComponentToWhatItUsesNow(bool registered, bool ignored, bool again, bool second = false)
    {
        using var graph = await RepositoryAsync([.. second ? [TypeScriptTrees.InstallVue2ToolsIn] : Array.Empty<Action<string>>(), TypeScriptTrees.InstallVueIn]);

        if (ignored)
        {
            graph.Exclude("node_modules/", "components.d.ts");
        }

        if (registered)
        {
            graph.Write("src/components.d.ts", "export {};\ndeclare module 'vue' {\n  export interface GlobalComponents {\n    Item: typeof import('./Item.vue')['default']\n  }\n}\n");
        }

        graph.Write("src/size.ts", "export function size() { return 1; }\nexport function other() { return 2; }\n");
        graph.Write("src/Item.vue", Item);
        graph.Write("src/Use.vue", "<script setup lang=\"ts\">\n" + (registered ? string.Empty : "import Item from './Item.vue';\n") + "import { size } from './size';\n</script>\n<template><Item :at=\"size()\" /></template>\n");
        await graph.CommitAsync();

        await graph.SyncAsync();
        Assert.Equal(["vue:src/Item.vue", "vue:src/Item.vue.at", "typescript:src/size.ts.size"], Of(Use));

        // Nothing changed.
        var still = graph.Manifest().Digest;
        await graph.SyncAsync();
        Assert.Equal(still, graph.Manifest().Digest);

        graph.Write("src/size.ts", "export function other() { return 2; }\n\nexport function size(): number { return 1; }\n");
        await SyncedAsync();
        Assert.Equal(["vue:src/Item.vue", "vue:src/Item.vue.at", "typescript:src/size.ts.size"], Of(Use));

        graph.Write("src/Item.vue", "<script setup lang=\"ts\">\ndefineProps<{ on: number }>();\n</script>\n<template><i>{{ on }}</i></template>\n");
        await SyncedAsync();
        Assert.Equal(["vue:src/Item.vue", "typescript:src/size.ts.size"], Of(Use));

        graph.Write("src/size.ts", "export function length() { return 1; }\n");
        await SyncedAsync();
        Assert.Equal(["vue:src/Item.vue"], Of(Use));

        var item = await File.ReadAllTextAsync(Path.Combine(graph.Tree, "src", "Item.vue"), TestContext.Current.CancellationToken);
        File.Delete(Path.Combine(graph.Tree, "src", "Item.vue"));
        await SyncedAsync();
        Assert.Empty(Of(Use));

        graph.Write("src/Item.vue", item);
        await SyncedAsync();
        Assert.Equal(["vue:src/Item.vue"], Of(Use));

        string[] Of(string from) => [.. graph.Symbols().Edges.Where(edge => edge.From == from && edge.Kind is not (CodeEdgeKinds.Contains or CodeEdgeKinds.Imports) && !edge.To.Contains("components.d.ts", StringComparison.Ordinal)).Select(edge => edge.To).Distinct().Order(StringComparer.Ordinal).OrderBy(to => !to.StartsWith("vue:", StringComparison.Ordinal))];

        async Task SyncedAsync()
        {
            if (again)
            {
                graph.Restarted();
            }

            await graph.SyncAsync();
            var (edges, marks, digest) = (graph.Symbols().Edges, Marks(), graph.Manifest().Digest);
            await graph.SyncAsync(rebuild: true);
            Assert.Equal(graph.Symbols().Edges, edges);
            Assert.Equal(Marks(), marks);
            Assert.Equal(graph.Manifest().Digest, digest);

            // What the tools declare to every file is in no component: the compiler would weigh one more overload of it for each at each element.
            Assert.All(
                Directory.EnumerateFiles(Path.Combine(graph.Run.GraphDirectory, OrchestratorLayout.GraphResolvedDirectoryName), "*.json", SearchOption.AllDirectories).Where(file => Path.GetFileName(Path.GetDirectoryName(file)) == "vue"),
                file => Assert.DoesNotContain("function __VLS_", JsonStateFile.Read<VueKept>(graph.Harness.FileSystem, file)!.Text, StringComparison.Ordinal));
        }

        // What each file's names are marked by, as the graph keeps it.
        string[] Marks() => [.. graph.Manifest().Files.Where(file => file.Value.Extract is not null).OrderBy(file => file.Key, StringComparer.Ordinal)
            .Select(file => (Path: file.Key, Text: CodebaseGraphTree.ExtractText(graph.Run.GraphExtractFile(file.Value.Extract!)))).Select(file => $"{file.Path} {(file.Text.IndexOf("\"dynamic\"", StringComparison.Ordinal) is var at and >= 0 ? file.Text[at..] : string.Empty)}")];
    }

    /// <summary>A test that mounts a component is chosen by a change of its script, of its template and of its style, and of a component its template makes; one that mounts another by none of them.</summary>
    [Theory]
    [InlineData("Cart", "total.value++", "total.value += 2")]
    [InlineData("Cart", "{{ total }}", "{{ total }}!")]
    [InlineData("Cart", "color: v-bind(colour)", "background: v-bind(colour)")]
    [InlineData("Cart", "ref('red')", "ref('blue')")]
    [InlineData("Item", "<i>{{ at }}</i>", "<b>{{ at }}</b>")]
    public async Task AChangeOfAComponent_ChoosesTheTestThatMountsIt_AndNoOther(string component, string was, string now)
    {
        using var graph = await RepositoryAsync(TypeScriptTrees.InstallVueIn, TypeScriptTrees.InstallVueTestUtilsIn);
        graph.Write("src/Cart.vue", Cart);
        graph.Write("src/Item.vue", Item);
        graph.Write("src/Other.vue", "<template><b>other</b></template>\n");
        graph.Write("test/runner.d.ts", "declare module 'vitest' { export function test(name: string, run: () => void): void; }\n");
        graph.Write("test/cart.test.ts", Mounted);
        graph.Write("test/other.test.ts", Apart);
        await graph.CommitAsync();
        await graph.SyncAsync();

        var text = component == "Cart" ? Cart : Item;
        Assert.Contains(was, text, StringComparison.Ordinal);
        graph.Write($"src/{component}.vue", text.Replace(was, now, StringComparison.Ordinal));
        var answer = (await OlderSideTests.AskAsync(graph, $"src/{component}.vue")).Answer;

        Assert.Empty(answer.Lacking);
        Assert.Equal(["test/cart.test.ts.'shows the cart'"], answer.Tests.Select(reached => reached.Test.Qualified));
    }

    /// <summary>
    /// What a component's compiler makes props of is no type erased: a change of a member of the interface, or of one it is built on, reaches the test that mounts the component;
    /// one a value of it is only told to be of reaches none.
    /// </summary>
    [Theory]
    [InlineData("defineProps<Props>()", true)]
    [InlineData("withDefaults(defineProps<Partial<Props>>(), {})", true)]
    [InlineData("defineModel<Props>()", true)]
    [InlineData("ref<Props>()", false)]
    public async Task WhatAComponentsCompilerReads_IsKept(string code, bool runs)
    {
        const string Props = "export interface Base { size: number }\nexport interface Props extends Base { title: string }\n";
        using var graph = await RepositoryAsync(TypeScriptTrees.InstallVueIn, TypeScriptTrees.InstallVueTestUtilsIn);
        graph.Write("src/props.ts", Props);
        graph.Write("src/Cart.vue", $"<script setup lang=\"ts\">\nimport {{ ref }} from 'vue';\nimport type {{ Props }} from './props';\nconst held = {code};\ndefineExpose({{ again() {{}}, ref }});\n</script>\n<template><p>card</p></template>\n");
        graph.Write("test/runner.d.ts", "declare module 'vitest' { export function test(name: string, run: () => void): void; }\n");
        graph.Write("test/cart.test.ts", Mounted);
        await graph.CommitAsync();
        await graph.SyncAsync();

        foreach (var (was, now) in ((string, string)[])[("title: string", "title: number"), ("size: number", "size: string")])
        {
            graph.Write("src/props.ts", Props.Replace(was, now, StringComparison.Ordinal));
            var answer = (await OlderSideTests.AskAsync(graph, "src/props.ts")).Answer;

            Assert.Empty(answer.Lacking);
            Assert.Equal(runs ? ["test/cart.test.ts.'shows the cart'"] : Array.Empty<string>(), answer.Tests.Select(reached => reached.Test.Qualified));
        }
    }

    /// <summary>A plugin of the project's own that its configuration names for Vue's tools makes every component again when it changes, whether the graph holds it or git ignores it, and by whichever path the repository is given: Node names it by the system's.</summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task APluginOfTheProjectsOwn_MakesEveryComponentAgain_WhenItChanges(bool ignored, bool linked)
    {
        using var graph = await RepositoryAsync(TypeScriptTrees.InstallVueIn);
        using var beside = new TempDirectory();

        if (linked)
        {
            TestLinks.DirectoryLink(beside.Combine("linked"), graph.Tree);
            graph.GivenAs(beside.Combine("linked"));
        }

        if (ignored)
        {
            graph.Exclude("node_modules/", "vue-plugin.cjs");
        }

        const string Plugin = "module.exports = () => ({ version: 2.1, resolveEmbeddedCode(name, sfc, code) { if (code.id.startsWith('script_')) { code.content.push('import { one } from \"./size\";\\nvoid one;\\n'); } } });\n";
        graph.Write("vue-plugin.cjs", Plugin);
        graph.Write("tsconfig.json", VueResolverTests.Configuration.Replace("{ \"compilerOptions\"", "{ \"vueCompilerOptions\": { \"plugins\": [\"./vue-plugin.cjs\"] }, \"compilerOptions\"", StringComparison.Ordinal));
        graph.Write("src/size.ts", "export const one = 1;\n");
        graph.Write("src/Item.vue", Item);
        await graph.CommitAsync();
        await graph.SyncAsync();
        Assert.Contains("void one;", Made(), StringComparison.Ordinal);

        graph.Write("vue-plugin.cjs", Plugin.Replace("void one;", "void [one];", StringComparison.Ordinal));
        await graph.SyncAsync();
        Assert.Contains("void [one];", Made(), StringComparison.Ordinal);

        string Made() => JsonStateFile.Read<VueKept>(graph.Harness.FileSystem, Assert.Single(Directory.EnumerateFiles(Path.Combine(graph.Run.GraphDirectory, OrchestratorLayout.GraphResolvedDirectoryName), "*.json", SearchOption.AllDirectories), file => Path.GetFileName(Path.GetDirectoryName(file)) == "vue"))!.Text;
    }

    /// <summary>What an element's v-model hands a component is the prop the component's options declare: a change of that one reaches the test that mounts what writes it.</summary>
    [Fact]
    public async Task AChangeOfTheModelsProp_ReachesWhatWritesTheModel()
    {
        const string Held = "<script lang=\"ts\">\nimport { defineComponent } from 'vue';\nexport default defineComponent({\n  props: {\n    modelValue: { type: Number, required: true },\n  },\n});\n</script>\n<template><i /></template>\n";
        using var graph = await RepositoryAsync(TypeScriptTrees.InstallVueIn, TypeScriptTrees.InstallVueTestUtilsIn);
        graph.Write("src/Item.vue", Held);
        graph.Write("src/Cart.vue", "<script setup lang=\"ts\">\nimport { ref } from 'vue';\nimport Item from './Item.vue';\nconst held = ref(1);\ndefineExpose({ again() {} });\n</script>\n<template><Item v-model=\"held\" /></template>\n");
        graph.Write("src/Other.vue", "<template><b>other</b></template>\n");
        graph.Write("test/runner.d.ts", "declare module 'vitest' { export function test(name: string, run: () => void): void; }\n");
        graph.Write("test/cart.test.ts", Mounted);
        graph.Write("test/other.test.ts", Apart);
        await graph.CommitAsync();
        await graph.SyncAsync();

        graph.Write("src/Item.vue", Held.Replace("required: true", "required: false", StringComparison.Ordinal));
        var answer = (await OlderSideTests.AskAsync(graph, "src/Item.vue")).Answer;

        Assert.Empty(answer.Lacking);
        Assert.Equal(["test/cart.test.ts.'shows the cart'"], answer.Tests.Select(reached => reached.Test.Qualified));
    }

    /// <summary>
    /// A component nothing imports, which a test reaches by the tag a page writes of it and a generated declaration registers it by: gone, it chooses that test, as it is told by the configuration
    /// that compiled it while it was there, and leaves nothing lacking.
    /// </summary>
    [Fact]
    public async Task ARegisteredComponentThatIsGone_ChoosesTheTestThatMountsItsPage()
    {
        using var graph = await RepositoryAsync(TypeScriptTrees.InstallVueIn, TypeScriptTrees.InstallVueTestUtilsIn);
        graph.Write("src/components.d.ts", "export {};\ndeclare module 'vue' {\n  export interface GlobalComponents {\n    Item: typeof import('./Item.vue')['default']\n  }\n}\n");
        graph.Write("src/Item.vue", "<template><i /></template>\n");
        graph.Write("src/Cart.vue", "<script setup lang=\"ts\">\ndefineExpose({ again() {} });\n</script>\n<template><Item /></template>\n");
        graph.Write("src/Other.vue", "<template><b>other</b></template>\n");
        graph.Write("test/runner.d.ts", "declare module 'vitest' { export function test(name: string, run: () => void): void; }\n");
        graph.Write("test/cart.test.ts", Mounted);
        graph.Write("test/other.test.ts", Apart);
        await graph.CommitAsync();
        await graph.SyncAsync();

        File.Delete(Path.Combine(graph.Tree, "src", "Item.vue"));
        await graph.SyncAsync();
        var answer = (await OlderSideTests.AskAsync(graph, "src/Item.vue")).Answer;

        Assert.Empty(answer.Lacking);
        Assert.Equal(["test/cart.test.ts.'shows the cart'"], answer.Tests.Select(reached => reached.Test.Qualified));
    }

    /// <summary>
    /// A component whose script is another file's is asked again as that file changes, and so is the page that makes it: a prop it gains, which the page already writes, is linked, as in the
    /// graph a whole build makes, and goes with it.
    /// </summary>
    /// <param name="source">The file of the script, as the component names it: from its folder, or by a path the project's configuration maps.</param>
    [Theory]
    [InlineData("./item.ts")]
    [InlineData("@/item.ts")]
    public async Task APropAComponentGainsInTheFileOfItsScript_IsLinkedFromThePageThatWritesIt(string source)
    {
        const string Without = "import { defineComponent } from 'vue';\nexport default defineComponent({ props: {} });\n";
        const string With = "import { defineComponent } from 'vue';\nexport default defineComponent({ props: { size: Number } });\n";
        const string Item = "vue:src/Item.vue";
        using var graph = await RepositoryAsync(TypeScriptTrees.InstallVueIn);
        graph.Write("src/item.ts", Without);
        graph.Write("tsconfig.json", VueResolverTests.Configuration.Replace("{ \"compilerOptions\": {", "{ \"compilerOptions\": { \"paths\": { \"@/*\": [\"./src/*\"] },", StringComparison.Ordinal));
        graph.Write("src/Item.vue", $"<script lang=\"ts\" src=\"{source}\"></script>\n<template><i /></template>\n");
        graph.Write("src/Use.vue", "<script setup lang=\"ts\">\nimport Item from './Item.vue';\n</script>\n<template><Item :size=\"1\" /></template>\n");
        await graph.CommitAsync();
        await graph.SyncAsync();
        Assert.Equal([Item], Of());
        Assert.Contains(graph.Symbols().Edges, edge => edge is { From: "file:src/Item.vue", To: "file:src/item.ts", Kind: CodeEdgeKinds.Imports });

        foreach (var (text, linked) in ((string, bool)[])[(With, true), (Without, false)])
        {
            graph.Write("src/item.ts", text);
            await graph.SyncAsync();
            var (edges, digest) = (graph.Symbols().Edges, graph.Manifest().Digest);
            Assert.Equal(linked ? ["typescript:src/item.ts.default", Item] : [Item], Of());
            await graph.SyncAsync(rebuild: true);
            Assert.Equal(graph.Symbols().Edges, edges);
            Assert.Equal(graph.Manifest().Digest, digest);
        }

        string[] Of() => [.. graph.Symbols().Edges.Where(edge => edge.From == Use && edge.Kind is not (CodeEdgeKinds.Contains or CodeEdgeKinds.Imports)).Select(edge => edge.To).Distinct().Order(StringComparer.Ordinal)];
    }

    /// <summary>
    /// A component whose script is a file of its own, or gives a name another declares, is that one to the compiler wherever it is taken: a change of its template chooses the test that mounts
    /// it all the same, as one of its script does, and no other.
    /// </summary>
    [Theory]
    [InlineData("<script lang=\"ts\" src=\"./cart.ts\"></script>", false)]
    [InlineData("<script lang=\"ts\">\nimport cart from './cart';\nexport default cart;\n</script>", false)]
    [InlineData("<script lang=\"ts\" src=\"./cart.ts\"></script>", true)]
    [InlineData("<script lang=\"ts\">\nimport cart from './cart';\nexport default cart;\n</script>", true)]
    [InlineData("<script lang=\"ts\">\nimport cart from './cart';\nexport default class Cart extends cart { }\n</script>", false)]
    [InlineData("<script lang=\"ts\">\nimport cart from './cart';\nexport default class Cart extends cart { }\n</script>", true)]
    public async Task AComponentWhoseScriptGivesAnothersName_IsStillWhatTheTestMounts(string script, bool second)
    {
        const string Script = "import { defineComponent } from 'vue';\nexport default defineComponent({ data() { return { total: 1 }; }, methods: { again() { return 1; } } });\n";
        using var graph = await RepositoryAsync([.. second ? [TypeScriptTrees.InstallVue2ToolsIn] : Array.Empty<Action<string>>(), TypeScriptTrees.InstallVueIn, TypeScriptTrees.InstallVueTestUtilsIn]);
        graph.Write("src/cart.ts", Script);
        graph.Write("src/Cart.vue", $"{script}\n<template><b>cart</b></template>\n");
        graph.Write("src/Other.vue", "<template><b>other</b></template>\n");
        graph.Write("test/runner.d.ts", "declare module 'vitest' { export function test(name: string, run: () => void): void; }\n");
        graph.Write("test/cart.test.ts", Mounted);
        graph.Write("test/other.test.ts", Apart);
        await graph.CommitAsync();
        await graph.SyncAsync();

        foreach (var (path, was, now) in ((string, string, string)[])[("src/Cart.vue", "<b>cart</b>", "<i>cart</i>"), ("src/cart.ts", "total: 1", "total: 2")])
        {
            var file = Path.Combine(graph.Tree, path.Replace('/', Path.DirectorySeparatorChar));
            var text = await File.ReadAllTextAsync(file, TestContext.Current.CancellationToken);
            graph.Write(path, text.Replace(was, now, StringComparison.Ordinal));
            var answer = (await OlderSideTests.AskAsync(graph, path)).Answer;

            Assert.Empty(answer.Lacking);
            Assert.Equal(["test/cart.test.ts.'shows the cart'"], answer.Tests.Select(reached => reached.Test.Qualified));
            graph.Write(path, text);
        }
    }

    /// <summary>A file of data a component takes in, and its template alone names, chooses the test that mounts the component as it changes, and no other.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AFileOfDataTheTemplateAloneNames_ChoosesTheTestThatMountsTheComponent(bool second)
    {
        using var graph = await RepositoryAsync([.. second ? [TypeScriptTrees.InstallVue2ToolsIn] : Array.Empty<Action<string>>(), TypeScriptTrees.InstallVueIn, TypeScriptTrees.InstallVueTestUtilsIn]);
        graph.Write("data/words.json", "{ \"title\": \"cart\" }\n");
        graph.Write("src/Cart.vue", "<script setup lang=\"ts\">\nimport words from '../data/words.json';\ndefineExpose({ again() {} });\n</script>\n<template><b>{{ words.title }}</b></template>\n");
        graph.Write("src/Other.vue", "<template><b>other</b></template>\n");
        graph.Write("test/runner.d.ts", "declare module 'vitest' { export function test(name: string, run: () => void): void; }\n");
        graph.Write("test/cart.test.ts", Mounted);
        graph.Write("test/other.test.ts", Apart);
        await graph.CommitAsync();
        await graph.SyncAsync();

        graph.Write("data/words.json", "{ \"title\": \"basket\" }\n");
        var answer = (await OlderSideTests.AskAsync(graph, "data/words.json")).Answer;

        Assert.Empty(answer.Lacking);
        Assert.Equal(["test/cart.test.ts.'shows the cart'"], answer.Tests.Select(reached => reached.Test.Qualified));
    }

    /// <summary>
    /// A class component's name is a type where another file writes it so, and a member called through it is linked: of a class the component declares, decorated or not, and of one it gives out by name, as
    /// version 2.2 of the tools leaves it.
    /// </summary>
    [Theory]
    [InlineData("export default class Cart extends Base { total() { return 1; } }", "vue:src/Cart.vue.Cart.total", false)]
    [InlineData("export default class Cart extends Base { total() { return 1; } }", "vue:src/Cart.vue.Cart.total", true)]
    [InlineData("const Named = (made: unknown, _: unknown) => {};\nexport default @Named class Cart extends Base { total() { return 1; } }", "vue:src/Cart.vue.Cart.total", true)]
    [InlineData("export default Base;", "typescript:src/base.ts.Base.total", true)]
    public async Task AMemberCalledOnAClassComponentsType_IsLinked(string code, string called, bool second)
    {
        using var graph = await RepositoryAsync([.. second ? [TypeScriptTrees.InstallVue2ToolsIn] : Array.Empty<Action<string>>(), TypeScriptTrees.InstallVueIn]);
        graph.Write("src/base.ts", "export class Base { total() { return 0; } }\n");
        graph.Write("src/Cart.vue", $"<script lang=\"ts\">\nimport {{ Base }} from './base';\n{code}\n</script>\n<template><b>cart</b></template>\n");
        graph.Write("src/sum.ts", "import Cart from './Cart.vue';\nexport function sum(cart: Cart) { return cart.total(); }\n");
        await graph.CommitAsync();
        await graph.SyncAsync();

        Assert.Equal([called, "vue:src/Cart.vue"], graph.Symbols().Edges.Where(edge => edge.From == "typescript:src/sum.ts.sum" && edge.Kind != CodeEdgeKinds.Contains).Select(edge => edge.To).Distinct().OrderBy(to => to == "vue:src/Cart.vue"));
    }

    /// <summary>
    /// An application of a repository with Vue in its own folder alone has its templates bound: an imported component, a registered one and their props, whichever version of the tools it holds. What
    /// those declare to every file names Vue, which is found from the application and not from the repository's root.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ATemplate_IsBound_WhereVueStandsInTheApplicationsFolderAlone(bool second)
    {
        using var graph = await RepositoryAsync([.. second ? [root => TypeScriptTrees.InstallVue2ToolsIn(Path.Combine(root, "packages", "web"))] : Array.Empty<Action<string>>(), root => TypeScriptTrees.InstallVueIn(Path.Combine(root, "packages", "web")), root => TypeScriptTrees.InstallIn(root, "6")]);
        File.Delete(Path.Combine(graph.Tree, "tsconfig.json"));
        graph.Write("packages/web/package.json", "{ \"name\": \"web\", \"type\": \"module\" }");
        graph.Write("packages/web/tsconfig.json", VueResolverTests.Configuration);
        graph.Write("packages/web/src/components.d.ts", "export {};\ndeclare module 'vue' {\n  export interface GlobalComponents {\n    Known: typeof import('./Known.vue')['default']\n  }\n}\n");
        graph.Write("packages/web/src/Item.vue", "<script setup lang=\"ts\">\ndefineProps<Props>();\ninterface Props { size: number }\n</script>\n<template><i /></template>\n");
        graph.Write("packages/web/src/Known.vue", "<script setup lang=\"ts\">\ndefineProps<Props>();\ninterface Props { wide: number }\n</script>\n<template><i /></template>\n");
        graph.Write("packages/web/src/Page.vue", "<script setup lang=\"ts\">\nimport Item from './Item.vue';\n</script>\n<template><Item :size=\"1\" /><Known :wide=\"2\" /></template>\n");
        await graph.CommitAsync();
        await graph.SyncAsync();

        Assert.Empty((await OlderSideTests.AskAsync(graph, "packages/web/src/Page.vue")).Answer.Lacking);
        Assert.Equal(
            ["vue:packages/web/src/Item.vue", "vue:packages/web/src/Item.vue.Props.size", "vue:packages/web/src/Item.vue.size", "vue:packages/web/src/Known.vue", "vue:packages/web/src/Known.vue.Props.wide", "vue:packages/web/src/Known.vue.wide"],
            graph.Symbols().Edges.Where(edge => edge.From == "vue:packages/web/src/Page.vue" && edge.To.StartsWith("vue:", StringComparison.Ordinal)).Select(edge => edge.To).Distinct().Order(StringComparer.Ordinal));
    }

    /// <summary>A file that bears the name a component is shown by, gone and come back between syncs, leaves the graph a whole build makes each time.</summary>
    [Fact]
    public async Task AFileNamedAsAComponentIsShown_GoneAndComeBack_LeavesWhatAWholeBuildMakes()
    {
        const string Beside = "export function total() { return 1; }\nexport default { methods: { total } };\n";
        using var graph = await RepositoryAsync(TypeScriptTrees.InstallVueIn);
        graph.Write("src/Item.vue", Item);
        graph.Write("src/Item.vue.ts", Beside);
        graph.Write("src/use.ts", "import Item from './Item.vue';\nexport const all = [Item];\n");
        await graph.CommitAsync();
        await graph.SyncAsync();

        foreach (var there in (bool[])[false, true, false])
        {
            if (there)
            {
                graph.Write("src/Item.vue.ts", Beside);
            }
            else
            {
                File.Delete(Path.Combine(graph.Tree, "src", "Item.vue.ts"));
            }

            await graph.SyncAsync();
            var (edges, digest) = (graph.Symbols().Edges, graph.Manifest().Digest);
            Assert.Equal(!there, edges.Any(edge => edge.From == "typescript:src/use.ts.all" && edge.To == "vue:src/Item.vue"));
            await graph.SyncAsync(rebuild: true);
            Assert.Equal(graph.Symbols().Edges, edges);
            Assert.Equal(graph.Manifest().Digest, digest);
        }
    }

    /// <summary>
    /// The record of what modules' names found outside the graph names no file only the compiler is shown, which stands nowhere; and a component git ignores, which nothing is made of, is no file
    /// of code beside the graph's: what imports it is bound to nothing there, and one that comes, or is another, leaves the graph a whole build makes.
    /// </summary>
    [Fact]
    public async Task WhatStandsOutsideTheGraph_IsNoFileOnlyTheCompilerIsShown_AndNoComponentReadAsCode()
    {
        using var graph = await RepositoryAsync(TypeScriptTrees.InstallVueIn);
        graph.Exclude("node_modules/", "Made.vue", "made.ts");
        graph.Write("src/made.ts", "export { default } from './Item.vue';\nexport { default as Made } from './Made.vue';\n");
        graph.Write("src/Item.vue", Item);
        graph.Write("src/Use.vue", "<script setup lang=\"ts\">\nimport Item from './Item.vue';\nimport Same from './made';\nimport Made from './Made.vue';\nimport { lost } from './lost';\n</script>\n<template><Item :at=\"lost\" /><Same :at=\"1\" /><Made /></template>\n");
        await graph.CommitAsync();
        await graph.SyncAsync();
        Assert.Equal(["src/Made.vue", "src/lost", "src/made.ts", "beside src/made.ts"], Told());

        foreach (var text in (string[])["<script>\nimport './Item.vue';\nexport default {};\n</script>\n", "<script>\ndeclare global { }\n</script>\n"])
        {
            graph.Write("src/Made.vue", text);
            await graph.SyncAsync();
            Assert.Equal(["src/Made.vue", "src/lost", "src/made.ts", "beside src/made.ts"], Told());
            var (edges, digest) = (graph.Symbols().Edges, graph.Manifest().Digest);
            await graph.SyncAsync(rebuild: true);
            Assert.Equal(graph.Symbols().Edges, edges);
            Assert.Equal(graph.Manifest().Digest, digest);
        }

        string[] Told()
        {
            var file = Assert.Single(Directory.EnumerateFiles(Path.Combine(graph.Run.GraphDirectory, OrchestratorLayout.GraphResolvedDirectoryName), "index.json", SearchOption.AllDirectories));
            var index = JsonStateFile.Read<TypeScriptIndex>(graph.Harness.FileSystem, file)!;
            return [.. index.Outside.Keys.Where(name => !name.Contains("node_modules", StringComparison.Ordinal)).Select(name => Path.GetRelativePath(graph.Tree, name).Replace('\\', '/')).Order(StringComparer.Ordinal), .. index.Beside.Keys.Select(path => $"beside {path}")];
        }
    }

    /// <summary>A component a declaration git ignores registers by what another module gives is the one that module gives now.</summary>
    [Fact]
    public async Task AComponentRegisteredThroughAnotherModule_IsTheOneThatGivesNow()
    {
        using var graph = await RepositoryAsync(TypeScriptTrees.InstallVueIn);
        graph.Exclude("node_modules/", "components.d.ts");
        graph.Write("src/One.vue", Item);
        graph.Write("src/Two.vue", Item);
        graph.Write("src/ui.ts", "export { default as Shown } from './One.vue';\n");
        graph.Write("src/components.d.ts", "export {};\ndeclare module 'vue' {\n  export interface GlobalComponents {\n    Shown: typeof import('./ui')['Shown']\n  }\n}\n");
        graph.Write("src/Page.vue", "<script setup lang=\"ts\">\nconst at = 1;\n</script>\n<template><Shown :at=\"at\" /></template>\n");
        await graph.CommitAsync();
        await graph.SyncAsync();
        Assert.Contains("vue:src/One.vue", Shown());

        graph.Write("src/ui.ts", "export { default as Shown } from './Two.vue';\n");
        graph.Restarted();
        await graph.SyncAsync();
        Assert.Contains("vue:src/Two.vue", Shown());
        Assert.DoesNotContain("vue:src/One.vue", Shown());
        var digest = graph.Manifest().Digest;
        await graph.SyncAsync(rebuild: true);
        Assert.Equal(graph.Manifest().Digest, digest);

        IReadOnlyList<string> Shown() => [.. graph.Symbols().Edges.Where(edge => edge.From == "vue:src/Page.vue").Select(edge => edge.To)];
    }

    /// <summary>A component whose script is another file shows what that file gives it: a member and a prop that come there are linked, from its template and from what writes the prop.</summary>
    [Fact]
    public async Task AComponentWhoseScriptIsAnotherFile_ShowsWhatThatOneGivesNow()
    {
        using var graph = await RepositoryAsync(TypeScriptTrees.InstallVueIn);
        const string Code = "import { defineComponent } from 'vue';\nexport default defineComponent({ props: { at: Number }, data() { return { held: 1 }; } });\n";
        graph.Write("src/cart.ts", Code);
        graph.Write("src/Cart.vue", "<script lang=\"ts\" src=\"./cart.ts\"></script>\n<template><i>{{ size }}{{ held }}</i></template>\n");
        graph.Write("src/Page.vue", "<script setup lang=\"ts\">\nimport Cart from './Cart.vue';\n</script>\n<template><Cart :size=\"2\" /></template>\n");
        await graph.CommitAsync();
        await graph.SyncAsync();

        graph.Write("src/cart.ts", Code.Replace("at: Number", "at: Number, size: Number", StringComparison.Ordinal));
        await graph.SyncAsync();
        var (edges, digest) = (graph.Symbols().Edges, graph.Manifest().Digest);
        await graph.SyncAsync(rebuild: true);
        Assert.Equal(graph.Symbols().Edges, edges);
        Assert.Equal(graph.Manifest().Digest, digest);
    }

    /// <summary>
    /// What a change moves goes through a component, imported or registered for every template, to what is made of it, and an edit inside a body asks its file alone, with what the compiler is always shown:
    /// each sync leaves the graph a whole build makes.
    /// </summary>
    [Fact]
    public async Task WhatMoves_GoesOnThroughAComponent_AndABodyAsksItsFileAlone()
    {
        using var graph = await RepositoryAsync(TypeScriptTrees.InstallVueIn);
        var heard = new HeardRunner(graph.Harness.ProcessRunner);
        graph.Own = heard;
        graph.Over([.. CodeGraphExtractors.OfThisBuild.All]);
        var texts = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["src/cart.ts"] = "export class Cart { total() { return 1; } }\nexport class Order { total() { return 2; } }\n",
            ["src/make.ts"] = "import { Cart, Order } from './cart';\nexport function make() { return { cart: new Cart() }; }\nexport const kept = Order;\n",
            ["src/Item.vue"] = "<script setup lang=\"ts\">\nimport { make } from './make';\ndefineProps<{ at: number }>();\nconst made = make();\ndefineExpose({ made });\n</script>\n<template><i>{{ at + made.cart.total() }}</i></template>\n",
            ["src/components.d.ts"] = "export {};\ndeclare module 'vue' {\n  export interface GlobalComponents {\n    Item: typeof import('./Item.vue')['default']\n  }\n}\n",
            ["src/Page.vue"] = "<script setup lang=\"ts\">\nconst at = 1;\n</script>\n<template><Item :at=\"at\" /></template>\n",
            ["src/shown.ts"] = "import Item from './Item.vue';\nexport type Shown = InstanceType<typeof Item>;\nexport function sum(shown: Shown) { return shown.made.cart.total(); }\nexport function held(shown: Shown) { return shown.made; }\n",
            ["src/after.ts"] = "import { held, type Shown } from './shown';\nexport function after(shown: Shown) { return held(shown).cart.total(); }\n",
        };

        foreach (var (path, text) in texts)
        {
            graph.Write(path, text);
        }

        await graph.CommitAsync();
        await graph.SyncAsync();
        Assert.Contains("typescript:src/cart.ts.Cart.total", Of("typescript:src/after.ts.after"));
        Assert.Contains("typescript:src/cart.ts.Cart.total", Of("vue:src/Item.vue"));

        var asked = await ChangedAsync("src/cart.ts", "return 1;", "return 3;");
        Assert.Contains("cart.ts", asked);
        Assert.Empty(asked.Intersect(["make.ts", "shown.ts", "after.ts"]));

        await ChangedAsync("src/make.ts", "cart: new Cart()", "cart: new Order()");
        Assert.Contains("typescript:src/cart.ts.Order.total", Of("typescript:src/after.ts.after"));
        Assert.Contains("typescript:src/cart.ts.Order.total", Of("vue:src/Item.vue"));

        await ChangedAsync("src/Item.vue", "at", "side");
        await ChangedAsync("src/cart.ts", "total() { return 2; }", "sum() { return 2; }");

        async Task<IReadOnlyList<string>> ChangedAsync(string file, string was, string now)
        {
            Assert.Contains(was, texts[file], StringComparison.Ordinal);
            graph.Write(file, texts[file] = texts[file].Replace(was, now, StringComparison.Ordinal));
            heard.Opened();
            await graph.SyncAsync();
            var opened = heard.Opened();
            var (edges, digest) = (graph.Symbols().Edges, graph.Manifest().Digest);
            await graph.SyncAsync(rebuild: true);
            Assert.Equal(graph.Symbols().Edges, edges);
            Assert.Equal(graph.Manifest().Digest, digest);
            return opened;
        }

        IReadOnlyList<string> Of(string from) => [.. graph.Symbols().Edges.Where(edge => edge.From == from || edge.From.StartsWith(from + ".", StringComparison.Ordinal)).Select(edge => edge.To)];
    }

    private static async Task<CodebaseGraphTree> RepositoryAsync(params Action<string>[] installing)
    {
        var graph = await CodebaseGraphTree.CreateAsync();
        graph.Over([.. CodeGraphExtractors.OfThisBuild.All]);

        foreach (var install in installing)
        {
            install(graph.Tree);
        }

        graph.Exclude("node_modules/");
        graph.Write("package.json", """{ "name": "app", "type": "module" }""");
        graph.Write("tsconfig.json", VueResolverTests.Configuration.Replace("[\"src\"]", "[\"src\", \"test\"]", StringComparison.Ordinal));
        return graph;
    }
}
