using DssHarness.Core.Codebase;
using DssHarness.Core.Codebase.Languages;

namespace DssHarness.Tests;

/// <summary>
/// What Vue's implementation says for a change to be followed to the tests it affects: the files a component's template
/// and blocks name, the paths its code makes, the members the framework runs, what of it is not read, and that its
/// template is its own, so a test that mounts it reaches whatever of it changes.
/// </summary>
public sealed class VueAffectedTests
{
    /// <summary>
    /// Each file an element of the template shows or loads is an import that brings no name - from the component's folder,
    /// by an alias or a package after <c>@</c> or <c>~</c>, without the <c>~</c> where it is no part of that - and one
    /// from a root, which only its server knows, a path looked for anywhere. A block's is an import whose names are the
    /// component's; and a page a link goes to, an address given to a component and one of another place are none.
    /// </summary>
    [Fact]
    public void AFileTheTemplateShows_IsAnImportThatBringsNoName_OrAPathFromARoot()
    {
        var extract = Read("src/Shop.vue", """
            <template>
              <img src="./logo.png" srcset="a.png 1x, @/img/b.png 2x">
              <video src="~media/film.mp4" poster="/img/poster.png"></video><img src="@acme/ui/d.png">
              <svg><use href="./icons.svg#cart"/></svg>
              <a href="./other.html">x</a>
              <Image href="./part.png" />
              <img src="https://cdn.example.com/x.png" srcset="/@/img/c.png 2x">
              <div style="background: url('./bg.png')"></div>
            </template>
            <script src="./shop.js"></script>
            """);

        Assert.Equal(
            [
                (CodeImportForms.Relative, "shop.js", 10, false, false),
                (CodeImportForms.Relative, "logo.png", 2, true, false), (CodeImportForms.Relative, "a.png", 2, true, false),
                (CodeImportForms.Mapped, "@/img/b.png", 2, true, false), (CodeImportForms.Address, "@/img/b.png", 2, true, true),
                (CodeImportForms.Mapped, "~media/film.mp4", 3, true, false), (CodeImportForms.Address, "~media/film.mp4", 3, true, true),
                (CodeImportForms.Mapped, "media/film.mp4", 3, true, true), (CodeImportForms.Address, "media/film.mp4", 3, true, true),
                (CodeImportForms.Address, "exports:media/film.mp4", 3, true, true), (CodeImportForms.Mapped, "@acme/ui/d.png", 3, true, false), (CodeImportForms.Address, "@acme/ui/d.png", 3, true, true), (CodeImportForms.Address, "exports:@acme/ui/d.png", 3, true, true),
                (CodeImportForms.Relative, "icons.svg", 4, true, false), (CodeImportForms.Relative, "bg.png", 8, true, false),
            ],
            extract.Imports.Select(import => (import.Form, import.Target, import.Line, import is { Export: true, Show.Count: 0 }, import.Fallback)));
        Assert.Equal([new ExtractPath("img/poster.png", 3), new ExtractPath("@/img/c.png", 7)], extract.Paths);
    }

    /// <summary>What follows a <c>~</c> names a file only where it is not blank.</summary>
    [Fact]
    public void ABlankNameAfterATilde_NamesNoFile()
    {
        const string Text = "<template>\n  <img src=\"~/%20\">\n</template>\n";

        var extract = Read("src/Shop.vue", Text);

        Assert.Equal([(CodeImportForms.Mapped, "~/ ", false), (CodeImportForms.Address, "~/ ", true)], extract.Imports.Select(import => (import.Form, import.Target, import.Fallback)));
        Assert.Null(extract.Problem("vue", CodeFileText.Lines(Text).Count));
    }

    /// <summary>A path a component's code makes is made by the component where its template writes it, and by the declaration it is written in where its script does.</summary>
    [Fact]
    public void APathAComponentsCodeMakes_IsReadInItsTemplateAndItsScript()
        => Assert.Equal(
            [
                new ExtractPath("img", 2) { Node = "vue:src/Logo.vue", Within = "**/*.png" },
                new ExtractPath("logo.png", 5) { Node = "vue:src/Logo.vue.logo", Beside = true },
            ],
            Read("src/Logo.vue", """
                <template>
                  <img :src="'./img/' + name + '.png'">
                </template>
                <script setup>
                const logo = new URL('./logo.png', import.meta.url).href;
                </script>
                """).Paths);

    /// <summary>
    /// Each function a component's options hold themselves - its data, a hook - runs wherever the framework makes the
    /// component, and is marked so, as what a <c>&lt;script setup&gt;</c> does at its top and each value it makes there is,
    /// and nothing as its file is loaded; a method, a computed property, a function and what it makes are named by what
    /// reads them, and are not, and what a plain script does is done as its file is loaded.
    /// </summary>
    [Fact]
    public void WhatTheFrameworkRuns_RunsWithItsComponent()
    {
        const string Plain = "<script>\ntrack('cart');\nconst shared = make();\n</script>\n";
        const string Setup = "<script setup>\ntrack('cart');\nconst store = useStore(), add = () => { const line = make(); };\nlet total;\nfunction clear() {}\n</script>\n";

        Assert.Equal([("(module)", false)], Runs(Plain));
        Assert.Equal([("(module)", true), ("store", true)], Runs(Setup));
        Assert.Equal([("(module)", false), ("store", true)], Runs(Setup + Plain));

        var extract = Read("src/Pay.vue", """
            <script>
            export default {
              data() { return { msg: "x" }; },
              methods: { pay() {} },
              computed: { total() { return 1; } },
              mounted: function () { this.pay(); },
            };
            </script>
            """);

        Assert.Equal(["data", "mounted"], extract.Nodes.Where(node => node.WithHolder).Select(node => node.Name));

        static IEnumerable<(string Name, bool WithHolder)> Runs(string text)
            => Read("src/Cart.vue", text).Nodes.Where(node => node.Top || node.WithHolder).Select(node => (node.Name, node.WithHolder)).Order();
    }

    /// <summary>
    /// A template and a style block of a language that is not read are each marked as code that is no part of the extract,
    /// by the sign of the limit that says so.
    /// </summary>
    [Fact]
    public void ABlockOfALanguageThatIsNotRead_IsMarkedUnread()
    {
        var extract = Read("src/Plain.vue", """
            <template lang="pug">
            div
            </template>
            <script>
            export default {};
            </script>
            <style lang="stylus">
            .a
              color red
            </style>
            """);

        Assert.Equal(
            [
                new ExtractDynamic(1, "a template written in pug, which is not read", "other-template") { Unread = true },
                new ExtractDynamic(7, "a style block written in stylus, which is not read", "other-style") { Unread = true },
            ],
            extract.Dynamic);
        CodeGraphContract.Signed(new VueExtractor(), extract, "src/Plain.vue");
    }

    /// <summary>
    /// A line of the template, of a block that is not read and between two blocks is the component's own and nothing
    /// else's, so a change of it is one of the component; and a test that mounts the component, in JavaScript and in
    /// TypeScript, imports its file and uses it, so it reaches any.
    /// </summary>
    [Fact]
    public void AChangeOfATemplate_IsOneOfItsComponent_WhichATestThatMountsItUses()
    {
        const string Cart = """
            <template>
              <p>{{ total }}</p>
            </template>

            <script setup>
            import { track } from './track.js';
            track('cart');
            const total = 1;
            </script>

            <i18n>
            { "title": "Cart" }
            </i18n>
            """;
        var extract = Read("src/Cart.vue", Cart);

        foreach (var line in (int[])[1, 2, 4, 5, 10, 12])
        {
            Assert.Equal(["vue:src/Cart.vue"], extract.Nodes.Where(node => node.Start <= line && line <= node.End).Select(node => node.Id.Whole()));
        }

        const string Mounts = "import Cart from '../src/Cart.vue';\n\ntest('renders', () => { mount(Cart); });\n";
        var linked = CodeGraphLinker.Link(
        [
            new CodeGraphFile("src/Cart.vue", "vue", extract),
            new CodeGraphFile("test/cart.test.js", "javascript", new JavaScriptExtractor().Extract(new CodeFileInput("test/cart.test.js", Mounts))),
            new CodeGraphFile("test/cart.spec.ts", "typescript", new TypeScriptExtractor().Extract(new CodeFileInput("test/cart.spec.ts", Mounts))),
        ], TreeRoots.Any);

        Assert.Equal(
            [
                ("file:test/cart.spec.ts", "file:src/Cart.vue", CodeEdgeKinds.Imports, 1), ("file:test/cart.test.js", "file:src/Cart.vue", CodeEdgeKinds.Imports, 1),
                ("javascript:test/cart.test.js.'renders'", "vue:src/Cart.vue", CodeEdgeKinds.Uses, 3), ("typescript:test/cart.spec.ts.'renders'", "vue:src/Cart.vue", CodeEdgeKinds.Uses, 3),
            ],
            linked.Edges.Where(edge => edge.From.Contains("test/cart.", StringComparison.Ordinal) && edge.To.EndsWith(":src/Cart.vue", StringComparison.Ordinal))
                .OrderBy(edge => edge.From, StringComparer.Ordinal).Select(edge => (edge.From, edge.To, edge.Kind, edge.Line)));
    }

    private static FileExtract Read(string path, string text) => new VueExtractor().Extract(new CodeFileInput(path, text));
}
