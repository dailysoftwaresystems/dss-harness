using DssHarness.Core.Codebase;
using DssHarness.Core.Codebase.Languages;

namespace DssHarness.Tests;

/// <summary>A Vue single-file component, held to the contract's kit, and the rules of its own the kit does not name.</summary>
public sealed class VueExtractorTests : CodeGraphExtractorContractTests<VueExtractor>
{
    private const string Cart = """
        <template>
          <div id="cart" class="panel wide">
            <checkout-widget :total="total" @click="pay" />
            <span>{{ item.name }}</span>
          </div>
        </template>

        <script setup lang="ts">
        import Billing from "./Billing.vue";

        const total = computed(() => 4);

        function pay() {
          Billing.charge("done");
        }
        </script>

        <style scoped>
        .panel { padding: var(--gap); }
        </style>
        """;

    private const string Billing = """
        <script>
        function charge(amount) {
            return amount;
        }

        export default { charge };
        </script>
        """;

    private const string Panel = """
        <script
          setup
          lang='ts'>
        interface Props { title: string }
        const count = ref<number>(0);
        const same = <T,>(value: T) => value;
        function save() {}
        function submit() {}
        eval(code);
        </script>
        <template>
          <div :class="{ active: isActive }" data-id="5">
            <template v-if="ok"><child-item /></template>
            <Other v-on:click="save" />
            <Comp :model-value="count" @click.prevent="submit" />
            <!-- <OldThing /> -->
          </div>
        </template>
        <style>
        @import "./theme.css";
        </style>
        """;

    private const string Options = """
        <template>
          <div>{{ msg }}</div>
        </template>
        <script>
        export default {
          name: "CartView",
          props: ["total"],
          data() { return { msg: "hello" } }
        }
        </script>
        """;

    private const string Pay = """
        <template>
          <button @click="pay">{{ total }} {{ msg }} {{ label }}</button>
        </template>
        <script>
        import { defineComponent } from "vue";
        export default defineComponent({
          name: "PayButton",
          props: { label: { type: String, default: "Pay" } },
          inject: ["cart"],
          data() {
            return { msg: "hello", count: 0 };
          },
          computed: {
            total() { return this.cart.sum(); },
          },
          watch: {
            count(next) { this.save(next); },
          },
          methods: {
            pay() { this.save(1); },
            save: function (amount) { return amount; },
          },
          mounted() { this.pay(); },
        });
        </script>
        """;

    private const string Module = """
        <template>
          <div>
            <p>{{ total }}</p>
          </div>
        </template>

        <script setup>
        import { track } from "./track.js";
        track("cart-view");
        const total = 4;
        </script>
        """;

    /// <inheritdoc/>
    public override IReadOnlyList<CodeGraphFixture> Fixtures { get; } =
    [
        new("src/Options.vue", Options)
        {
            Nodes = [new("vue:src/Options.vue", CodeNodeKinds.Type, (1, 10)), new("vue:src/Options.vue.msg", CodeNodeKinds.Member, (8, 8))],
        },
        new("src/Pay.vue", Pay)
        {
            Nodes =
            [
                new("vue:src/Pay.vue", CodeNodeKinds.Type, (1, 25)),
                new("vue:src/Pay.vue.data", CodeNodeKinds.Member, (10, 12)),
                new("vue:src/Pay.vue.pay", CodeNodeKinds.Member, (20, 20)),
            ],
        },
        new("src/Module.vue", Module)
        {
            Nodes = [new("vue:src/Module.vue", CodeNodeKinds.Type, (1, 11)), new("vue:src/Module.vue.(module)", CodeNodeKinds.Member, (9, 9))],
        },
        new("src/Cart.vue", Cart)
        {
            Nodes =
            [
                new("vue:src/Cart.vue", CodeNodeKinds.Type, (1, 20)),
                new("vue:src/Cart.vue.pay", CodeNodeKinds.Member, (13, 15)),
                new("vue:src/Cart.vue#.panel", CodeNodeKinds.Member, (19, 19)),
            ],
        },
        new("src/Billing.vue", Billing)
        {
            Nodes = [new("vue:src/Billing.vue", CodeNodeKinds.Type, (1, 7)), new("vue:src/Billing.vue.charge", CodeNodeKinds.Member, (2, 4))],
        },
        new("src/Panel.vue", Panel)
        {
            Nodes = [new("vue:src/Panel.vue", CodeNodeKinds.Type, (1, 21)), new("vue:src/Panel.vue.Props", CodeNodeKinds.Type, (4, 4)), new("vue:src/Panel.vue.save", CodeNodeKinds.Member, (7, 7))],
        },
        new("src/child-item.vue", """
            <template><span class="child">{{ label }}</span></template>
            <script setup>
            const label = "child";
            </script>
            """)
        {
            Nodes = [new("vue:src/child-item.vue", CodeNodeKinds.Type, (1, 4))],
        },
    ];

    /// <summary>
    /// Vue's version holds JavaScript's, TypeScript's and CSS's, whose readings read its scripts, its template's code and its
    /// style blocks and whose lists its extracts carry: a raise of any raises it, so a component an older reading of its
    /// code or styles made is read again as one of an older version.
    /// </summary>
    [Fact]
    public void VuesVersion_HoldsJavaScriptsTypeScriptsAndCsss_SoARaiseOfAnyRaisesIt()
        => Assert.Equal(VueExtractor.OwnVersion + new JavaScriptExtractor().Version + new TypeScriptExtractor().Version + new CssExtractor().Version, new VueExtractor().Version);

    /// <summary>
    /// The component is a type named by its file, qualified by its path and exported default; its script - TypeScript
    /// where <c>lang="ts"</c> - is read by the JavaScript reader, its declarations and literals on the lines they stand on;
    /// its template's classes and ids are uses of the rules that style them, and every other name of it - a component's tag, a prop,
    /// an event, its code's - is asked of the project's own compiler where it stands, and linked by none here; its style block is
    /// read by the style sheet's reader.
    /// </summary>
    [Fact]
    public void AComponentIsAType_ItsScriptReadItsTemplateScannedItsStyleRead()
    {
        var extract = Read("src/Cart.vue", Cart);
        var component = extract.Nodes[0];

        Assert.Equal(("vue:src/Cart.vue", "Cart", "src/Cart.vue", "component"), (component.Id, component.Name, component.Qualified, component.SubKind));
        Assert.Equal(["default"], component.Exports);

        var pay = Assert.Single(extract.Nodes, node => node.Name == "pay");

        Assert.Equal((13, 15, "src/Cart.vue"), (pay.Start, pay.End, pay.Scope));
        Assert.Contains(new LiteralRow("done", 14, "vue:src/Cart.vue.pay"), LiteralRow.Of(extract));

        Assert.Equal(
            [
                new ExtractReference("vue:src/Cart.vue", CodeEdgeKinds.Uses, "#cart", 2) { Qualifier = MarkupDialect.Selector },
                new ExtractReference("vue:src/Cart.vue", CodeEdgeKinds.Uses, ".panel", 2) { Qualifier = MarkupDialect.Selector },
                new ExtractReference("vue:src/Cart.vue", CodeEdgeKinds.Uses, ".wide", 2) { Qualifier = MarkupDialect.Selector },
            ],
            extract.References.Where(reference => reference.Line is >= 2 and <= 5));
        Assert.Equal(["2 div", "2 id", "2 class", "3 checkout-widget", "3 total", "3 total", "3 click", "3 pay", "4 span", "4 item", "4 name"], Asked("src/Cart.vue", Cart, 2, 5));

        var rule = Assert.Single(extract.Nodes, node => node.Id == "vue:src/Cart.vue#.panel");

        Assert.Equal((19, 19), (rule.Start, rule.End));
        Assert.Equal([("--gap", 19)], extract.References.Where(reference => reference.Line == 19).Select(reference => (reference.Name, reference.Line)));
    }

    /// <summary>
    /// A script is TypeScript where its own start tag says so - however the tag is written, over lines or with single
    /// quotes, and whatever block follows it - so its types are nodes and a type argument is no markup.
    /// </summary>
    [Fact]
    public void AScriptIsTypeScript_WhereItsOwnTagSays_WhereverItStands()
    {
        var extract = Read("src/Panel.vue", Panel);
        var props = Assert.Single(extract.Nodes, node => node.Name == "Props");

        Assert.Equal(("vue:src/Panel.vue.Props", CodeNodeKinds.Type, "interface", 4), (props.Id, props.Kind, props.SubKind, props.Start));

        // A generic arrow function's type parameters are no markup: what follows it is read.
        Assert.Equal([("same", 6), ("save", 7), ("submit", 8)], extract.Nodes.Where(node => node.Name is "same" or "save" or "submit").Select(node => (node.Name, node.Start)));
    }

    /// <summary>
    /// A template nested in the template ends nothing, and each attribute is read by its own name: a long-form handler is
    /// one call, a modifier and a dashed binding are read, a bound class's object is what its values use and no selector, a
    /// data attribute none, and what a comment holds is no element.
    /// </summary>
    [Fact]
    public void ANestedTemplateEndsNothing_AndEachAttributeIsReadByItsName()
    {
        Assert.Equal(
            [
                "12 div", "12 class", "12 isActive", "12 data-id", "13 ok", "13 child-item", "14 Other", "14 click", "14 save", "15 Comp", "15 model-value", "15 count", "15 click", "15 submit",
            ],
            Asked("src/Panel.vue", Panel, 11, 18));
    }

    /// <summary>
    /// A literal the options object a component's script exports by default holds is held by the component, the node the
    /// object is folded into: the extract names no node it lacks, so the file is no unreadable one.
    /// </summary>
    [Fact]
    public void AnOptionsObjectsLiteral_IsHeldByTheComponent()
    {
        var input = new CodeFileInput("src/Options.vue", Options);
        var extract = new VueExtractor().Extract(input);

        var name = Assert.Single(LiteralRow.Of(extract), literal => literal.Value == "CartView");

        Assert.Null(extract.WithDigests(input.Text).Problem("vue", input.Lines.Count));
        Assert.Equal(("vue:src/Options.vue", 6), (name.Node, name.Line));
    }

    /// <summary>
    /// A component written with the options API declares its members in its options: each prop and injection, each
    /// method and computed property, each function it holds - <c>data</c> and a lifecycle hook among them - and each
    /// property <c>data()</c> returns is a member of the component on its own lines, for what the project's compiler binds its template and its
    /// methods to.
    /// </summary>
    [Fact]
    public void AnOptionsObjectsGroups_AreTheComponentsMembers()
    {
        var extract = Read("src/Pay.vue", Pay);

        Assert.Equal(
            [
                ("label", "property", 8, 8), ("cart", "property", 9, 9), ("data", "method", 10, 12), ("msg", "field", 11, 11), ("count", "field", 11, 11),
                ("total", "computed", 14, 14), ("pay", "method", 20, 20), ("save", "method", 21, 21), ("mounted", "method", 23, 23),
            ],
            extract.Nodes.Where(node => node.Kind == CodeNodeKinds.Member).Select(node => (node.Name, node.SubKind!, node.Start, node.End)));
        Assert.All(extract.Nodes.Where(node => node.Kind == CodeNodeKinds.Member), node => Assert.Equal(("vue:src/Pay.vue", "src/Pay.vue"), (node.Parent, node.Scope)));

        Assert.Equal(
            [("PayButton", "vue:src/Pay.vue"), ("Pay", "vue:src/Pay.vue.label"), ("cart", "vue:src/Pay.vue"), ("hello", "vue:src/Pay.vue.data")],
            LiteralRow.Of(extract).Select(literal => (literal.Value, literal.Node)));
    }

    /// <summary>
    /// The props a setup script's <c>defineProps</c> declares are members of the component:
    /// those of an interface the script declares and of a type written in the call alike, an array's strings and an
    /// object's keys too.
    /// </summary>
    [Fact]
    public void ThePropsDefinePropsDeclares_AreTheComponentsMembers()
    {
        var extract = Read("src/Props.vue", """
            <script setup lang="ts">
            interface Props {
              title: string;
              readonly count?: number
            }
            const props = defineProps<Props>();
            const other = withDefaults(defineProps<{ label: string; size?: number }>(), { size: 1 });
            </script>
            <script>
            const listed = defineProps(["first", "second"]);
            const keyed = defineProps({ third: String });
            </script>
            <template>
              <h1>{{ title }} {{ count }} {{ label }} {{ size }}</h1>
            </template>
            """);

        Assert.Equal(
            [("title", 3), ("count", 4), ("label", 7), ("size", 7), ("first", 10), ("second", 10), ("third", 11)],
            extract.Nodes.Where(node => node.SubKind == "property" && node.Parent is null).Select(node => (node.Name, node.Start)));
    }

    /// <summary>
    /// What a component's script does at its top outside its declarations is over the lines that code is written on, not
    /// from the file's first line: its body is the script's, never the template before it.
    /// </summary>
    [Fact]
    public void AScriptsTop_IsOverTheLinesItsCodeIsWrittenOn()
    {
        var top = Assert.Single(Read("src/Module.vue", Module).Nodes, node => node.Name == "(module)");

        Assert.Equal(("vue:src/Module.vue.(module)", 9, 9), (top.Id, top.Start, top.End));
    }

    /// <summary>
    /// A component's tag named as an element no end tag closes - a <c>Link</c>, a <c>Col</c> - is matched as written, so
    /// it holds what it is written around; an <c>input</c> as written is that element, and holds nothing: each name of either is asked where it stands.
    /// </summary>
    [Fact]
    public void AComponentNamedAsAVoidElement_HoldsItsContent()
    {
        const string Nav = """
            <template>
              <nav>
                <Link v-for="link in links" :href="link.url">{{ link.label }}</Link>
                <Col v-slot="{ row }">{{ row.name }}</Col>
                <input v-model="query">
                <p>{{ link }}</p>
              </nav>
            </template>
            """;

        Assert.Equal(
            ["3 Link", "3 link", "3 links", "3 href", "3 link", "3 url", "3 link", "3 label", "4 Col", "4 row", "4 row", "4 name", "5 input", "5 modelValue", "5 query", "6 p", "6 link"],
            Asked("src/Nav.vue", Nav, 3, 6));
    }

    /// <summary>A script's default export is the component itself: no second node is exported by default beside it.</summary>
    [Fact]
    public void AScriptsDefaultExport_IsTheComponent()
    {
        var extract = Read("src/Billing.vue", Billing);

        Assert.Equal(["vue:src/Billing.vue"], extract.Nodes.Where(node => node.Name == "default" || node.Exports?.Contains("default") == true).Select(node => node.Id.Whole()));
        Assert.Empty(extract.References);
    }

    /// <summary>
    /// A component named as an element whose text HTML reads raw - a <c>Title</c> - holds markup as any component does,
    /// for its tag is matched as written; a <c>textarea</c> as written is that element, its text read for what it binds.
    /// </summary>
    [Fact]
    public void AComponentNamedAsARawTextElement_HoldsMarkup()
    {
        Assert.Equal(
            ["2 Title", "2 child-item", "3 textarea", "3 note"],
            Asked("src/Page.vue", "<template>\n  <Title><child-item /></Title>\n  <textarea>{{ note }}<b-tag /></textarea>\n</template>\n", 1, 4));
    }

    /// <summary>
    /// Every name of the template is asked where it stands and none is told apart here: a directive's of the project's own by the directive
    /// itself, a prop's, a slot's and a model's past the directive's sign, a <c>v-for</c>'s aliases and list, a slot's pattern; what
    /// <c>v-pre</c> stands on is no code.
    /// </summary>
    [Fact]
    public void EveryDirectivesNames_AreAskedWhereTheyStand()
    {
        const string List = """
            <template>
              <ul>
                <li v-for="(item, index) in items" :key="index" @click="pick(item)">{{ item.name }} {{ total }}</li>
              </ul>
              <input v-model.trim="name" v-if="shown" v-focus="target">
              <Table v-slot="{ row: line, size = fallback }">{{ line }} {{ row }} {{ size }} {{ fallback }}</Table>
              <Panel #header="slot">{{ slot.title }}</Panel>
              <p>{{ item }}</p>
              <div><Panel #footer="note">x</Panel>{{ note }}</div>
              <p v-pre :a="b">{{ c }}<Panel /></p>
            </template>
            """;

        Assert.Equal(
            [
                "2 ul", "3 li", "3 item", "3 index", "3 items", "3 key", "3 index", "3 click", "3 pick", "3 item", "3 item", "3 name", "3 total", "5 input", "5 modelValue", "5 name", "5 shown", "5 v-focus", "5 target",
                "6 Table", "6 line", "6 size", "6 fallback", "6 line", "6 row", "6 size", "6 fallback", "7 Panel", "7 header", "7 slot", "7 slot", "7 title", "8 p", "8 item",
                "9 div", "9 Panel", "9 footer", "9 note", "9 note",
            ],
            Asked("src/List.vue", List, 1, 12));
    }

    /// <summary>
    /// A handler's names are asked where they stand, whatever it is written as - a member path, a function, statements -, with a directive's
    /// dynamic argument, in its own case, beside the literals the JavaScript reader takes of them.
    /// </summary>
    [Fact]
    public void AHandlersNames_AreAskedWhereTheyStand()
    {
        const string Act = """
            <template>
              <button @click="pay" @focus="cart.add" @blur="(e) => track(e, 1)" @keyup="if (ok) send($event); else stop()">x</button>
              <Comp :[slotKey]="Math.max(a, 1)" @[event]="handle" />
              <p>{{ isNaN(count) }}</p>
            </template>
            """;

        Assert.Equal(
            [
                "2 button", "2 click", "2 pay", "2 focus", "2 cart", "2 add", "2 blur", "2 e", "2 track", "2 e", "2 keyup", "2 ok", "2 send", "2 $event", "2 stop",
                "3 Comp", "3 slotKey", "3 Math", "3 max", "3 a", "3 event", "3 handle", "4 p", "4 isNaN", "4 count",
            ],
            Asked("src/Act.vue", Act, 1, 5));
        Assert.Equal(["vue:src/Act.vue"], Read("src/Act.vue", Act).Nodes.Select(node => node.Id.Whole()));
    }

    /// <summary>
    /// A block that names its file by <c>src</c> - a template's, a script's, a style's - is an import of that file, as a
    /// page's <c>src</c> is, by the one reading of what a <c>src</c> names: another site's names none.
    /// </summary>
    [Fact]
    public void ABlockThatNamesItsFileBySrc_IsAnImportOfIt()
    {
        var extract = Read("src/Act.vue", "<template src=\"./act.html\"></template>\n<script src=\"./act.js?v=2\"></script>\n<style src=\"../css/act.css\"></style>\n<script src=\"https://cdn.example/x.js\"></script>\n");

        Assert.Equal(
            [(CodeImportForms.Relative, "act.html", 1), (CodeImportForms.Relative, "act.js", 2), (CodeImportForms.Relative, "../css/act.css", 3)],
            extract.Imports.Select(import => (import.Form, import.Target, import.Line)));
    }

    /// <summary>What a style block imports is the component's import, and what its script's reader marks dynamic is the component's to say: nothing an embedded reader saw is lost.</summary>
    [Fact]
    public void AStyleBlocksImports_AndAScriptsDynamicCode_AreTheComponents()
    {
        var extract = Read("src/Panel.vue", Panel);
        var alone = new TypeScriptExtractor().Extract(new CodeFileInput("src/a.ts", "\n\n\n\n\n\n\n\neval(code);\n"));

        Assert.Equal([("./theme.css", 20)], extract.Imports.Select(import => (import.Target, import.Line)));
        Assert.Equal(alone.Dynamic, extract.Dynamic);
        Assert.Equal((9, JsReading.ComputedCode), (Assert.Single(extract.Dynamic).Line, Assert.Single(extract.Dynamic).Kind));
        CodeGraphContract.Signed(new VueExtractor(), extract, "src/Panel.vue");
    }

    /// <summary>
    /// A style block is read in the syntax its <c>lang</c> names: a SCSS block's <c>//</c> comment is no rule, its
    /// <c>$radius</c> a variable, and the rule that writes it a use of it, so the template's class reaches the rule and the
    /// rule the variable; a block of a syntax no style sheet's reader reads is not read.
    /// </summary>
    [Fact]
    public void AStyleBlock_IsReadInTheSyntaxItsLangNames()
    {
        var extract = Read("src/Card.vue", "<template>\n  <div class=\"card\"></div>\n</template>\n<style lang=\"scss\" scoped>\n// .ghost { a: b; }\n$radius: 4px;\n.card { border-radius: $radius; }\n</style>\n<style lang=\"stylus\">\n.plain\n  a b\n</style>\n");

        Assert.Equal(
            [("$radius", CodeSubKinds.StyleVariable, 6), (".card", CodeSubKinds.Rule, 7)],
            extract.Nodes.Where(node => CodeSubKinds.IsData(node.SubKind)).Select(node => (node.Name, node.SubKind!, node.Start)));

        var linked = CodeGraphLinker.Link([new CodeGraphFile("src/Card.vue", "vue", extract)], TreeRoots.Any);

        Assert.Equal(
            [
                new CodeEdge("vue:src/Card.vue", "vue:src/Card.vue#.card", CodeEdgeKinds.Uses, 2, CodeConfidences.Exact),
                new CodeEdge("vue:src/Card.vue#.card", "vue:src/Card.vue#$radius", CodeEdgeKinds.Uses, 7, CodeConfidences.Exact),
            ],
            linked.Edges.Where(edge => edge.Kind == CodeEdgeKinds.Uses).OrderBy(edge => edge.Line));
    }

    /// <summary>
    /// A component's <c>&lt;style scoped&gt;</c> is reached by a class of its own template alone, and no class the template writes reaches a
    /// <c>&lt;style module&gt;</c>'s, which the module renames; what a style's value is written by is asked where it stands, but in a comment.
    /// </summary>
    [Fact]
    public void AScopedBlock_IsReachedFromItsComponentAlone_AndAStylesValueIsAsked()
    {
        const string Tag = """
            <template>
              <p :class="$style.red" class="red tint"></p>
            </template>
            <style module>
            .red { color: v-bind(colour); }
            </style>
            <style scoped>
            .red { color: v-bind( 'theme.ink' ); /* v-bind(gone) */ }
            .tint { opacity: v-bind("half(open)"); }
            </style>
            """;
        var linked = CodeGraphLinker.Link(
        [
            new CodeGraphFile("src/Tag.vue", "vue", Read("src/Tag.vue", Tag)),
            new CodeGraphFile("src/other.html", "html", new HtmlExtractor().Extract(new CodeFileInput("src/other.html", "<p class=\"tint red\"></p>\n"))),
        ], TreeRoots.Any);

        Assert.Equal(
            [
                new CodeEdge("vue:src/Tag.vue", "vue:src/Tag.vue#.red~2", CodeEdgeKinds.Uses, 2, CodeConfidences.Exact),
                new CodeEdge("vue:src/Tag.vue", "vue:src/Tag.vue#.tint", CodeEdgeKinds.Uses, 2, CodeConfidences.Exact),
            ],
            linked.Edges.Where(edge => edge.Kind == CodeEdgeKinds.Uses && edge.To.Contains('#', StringComparison.Ordinal)).OrderBy(edge => edge.To, StringComparer.Ordinal));
        Assert.Equal(["5 colour", "8 theme", "8 ink", "9 half", "9 open"], Asked("src/Tag.vue", Tag, 4, 11));
    }

    /// <summary>Each name the component's compiler is asked of on the lines from <paramref name="first"/> to <paramref name="last"/>, with its line, in the order they stand.</summary>
    private static IEnumerable<string> Asked(string path, string text, int first, int last)
    {
        var asked = VueExtractor.Read(path, CodeText.Of(text));

        // Each stands where the file writes it, and the prop of a v-model where that begins.
        Assert.All(asked.Sites, site => Assert.Equal(site.Site.Name == "modelValue" ? "v-model" : site.Site.Name, text.Substring((int)site.Site.At, site.Site.Name == "modelValue" ? 7 : site.Site.Name.Length)));
        return asked.Sites.Select(site => site.Site).Where(site => site.Line >= first && site.Line <= last).Select(site => $"{site.Line} {site.Name}");
    }

    private static FileExtract Read(string path, string text) => new VueExtractor().Extract(new CodeFileInput(path, text));
}
