using DssHarness.Core.Codebase;

namespace DssHarness.Tests;

/// <summary>
/// Vue's components bound by the project's own Vue tools and its own TypeScript, those a <c>node_modules</c> folder the machine names
/// holds (<see cref="TypeScriptTrees.InstallVue"/>): each name where the component's file writes it, and none by its spelling.
/// </summary>
public sealed class VueResolverTests : IDisposable
{
    internal const string Configuration = """{ "compilerOptions": { "target": "es2022", "module": "esnext", "moduleResolution": "bundler", "strict": true, "types": [], "jsx": "preserve", "allowJs": true }, "include": ["src"] }""";

    private const string Lines = """
        export interface Line { name: string; cents: number; }
        export function price(line: Line): string { return line.name + line.cents; }
        export class Store { count = 1; add(line: Line) { this.count += line.cents; } }
        """;

    private const string Item = """
        <script setup lang="ts">
        import { price, type Line } from './lines';
        const props = defineProps<{ line: Line; big?: boolean }>();
        const emit = defineEmits<{ picked: [line: Line] }>();
        function pick() { emit('picked', props.line); }
        defineExpose({ pick });
        </script>

        <template>
          <li :class="{ big }" @click="pick">{{ price(line) }}<slot name="extra" :line="line" /></li>
        </template>
        """;

    private const string Cart = """
        <script lang="ts">
        export const LIMIT = 3;
        </script>
        <script setup lang="ts">
        import { ref, computed } from 'vue';
        import LineItem from './LineItem.vue';
        import { Store, type Line } from './lines';
        const store = new Store();
        const lines = ref<Line[]>([]);
        const total = computed(() => lines.value.length);
        function add(line: Line) { store.add(line); lines.value.push(line); }
        const item = ref<InstanceType<typeof LineItem>>();
        function again() { item.value?.pick(); }
        </script>

        <template>
          <section>
            <LineItem v-for="one in lines" :key="one.name" ref="item" :line="one" @picked="add($event)">
              <template #extra="{ line }">{{ line.cents }}</template>
            </LineItem>
            <line-item :line="lines[0]!" data-row="1" @picked="add" />
            <UnknownThing />
            <p v-pre>{{ skipped }}</p>
            <button title="go" @click="again">{{ total }} {{ LIMIT }} {{ missing }}</button>
          </section>
        </template>
        """;

    private readonly TypeScriptTrees _trees = new();

    public void Dispose() => _trees.Dispose();

    /// <summary>A template is bound to the options of a component in plain JavaScript in a project that compiles none, as the tools' own check reads it: by the types its comments say.</summary>
    [Theory]
    [InlineData("6")]
    [InlineData("7")]
    public async Task ATemplate_IsBoundToAPlainScriptsOptions_WhereTheProjectCompilesNoJavaScript(string major)
    {
        if (major == "7")
        {
            _trees.Install("7").Install("6", "node_modules/@vue/language-core");
        }

        Project().Write("tsconfig.json", Configuration.Replace(", \"allowJs\": true", string.Empty, StringComparison.Ordinal))
            .Write("src/Named.vue", "<script>\nexport default {\n  props: { line: Object },\n  computed: {\n    named() { return 1; },\n  },\n};\n</script>\n<template><b>{{ named }}</b></template>\n");
        await _trees.BindAsync();

        Assert.Contains("src/Named.vue uses src/Named.vue.named", _trees.LinksOf("src/Named.vue"));
    }

    /// <summary>
    /// A template's components, their props, its slots' values, its handlers, its interpolations and what a type says a ref is; a name nothing declares is said. With
    /// TypeScript 7 the same, where the tools have one up to 6 beside them to read a script with; and with the tools of version 2.2.
    /// </summary>
    [Theory]
    [InlineData("6")]
    [InlineData("7")]
    [InlineData("6", true)]
    public async Task ATemplate_IsBoundToItsScript_AndToTheComponentsItNames(string major, bool second = false)
    {
        if (major == "7")
        {
            _trees.Install("7").Install("6", "node_modules/@vue/language-core");
        }

        if (second)
        {
            TypeScriptTrees.InstallVue2ToolsIn(_trees.Tree.Path);
        }

        Project().Write("src/LineItem.vue", Item).Write("src/Cart.vue", Cart);

        await _trees.BindAsync();
        Assert.Contains(second ? "\"version\": \"2.2." : "\"version\": \"3.", File.ReadAllText(_trees.Tree.Combine("node_modules", "@vue", "language-core", "package.json")), StringComparison.Ordinal);

        Assert.Equal([
            "src/Cart.vue calls src/Cart.vue.add",
            "src/Cart.vue instantiates src/LineItem.vue by src/LineItem.vue",
            "src/Cart.vue references src/LineItem.vue",
            "src/Cart.vue uses src/Cart.vue.LIMIT",
            "src/Cart.vue uses src/Cart.vue.add",
            "src/Cart.vue uses src/Cart.vue.again",
            "src/Cart.vue uses src/Cart.vue.lines",
            "src/Cart.vue uses src/Cart.vue.total",
            "src/Cart.vue uses src/LineItem.vue",
            "src/Cart.vue uses src/LineItem.vue.line",
            "src/Cart.vue uses src/lines.ts.Line.cents",
            "src/Cart.vue uses src/lines.ts.Line.name",
            "src/Cart.vue.add calls src/lines.ts.Store.add",
            "src/Cart.vue.add references (type) src/lines.ts.Line",
            "src/Cart.vue.add uses src/Cart.vue.lines",
            "src/Cart.vue.add uses src/Cart.vue.store",
            "src/Cart.vue.again calls src/LineItem.vue.pick",
            "src/Cart.vue.again uses src/Cart.vue.item",
            "src/Cart.vue.item references (type) src/LineItem.vue",
            "src/Cart.vue.lines references (type) src/lines.ts.Line",
            "src/Cart.vue.store instantiates src/lines.ts.Store by src/lines.ts.Store",
            "src/Cart.vue.total uses src/Cart.vue.lines",
        ], Within("src/Cart.vue"));
        Assert.Equal(["22 undeclared-name", "24 undeclared-name"], _trees.MarksOf("src/Cart.vue"));
        Assert.Equal([
            "src/LineItem.vue calls src/lines.ts.price",
            "src/LineItem.vue uses outside | src/LineItem.vue.big",
            "src/LineItem.vue uses src/LineItem.vue.line",
            "src/LineItem.vue uses src/LineItem.vue.pick",
            "src/LineItem.vue.(module) uses src/LineItem.vue.pick",
            "src/LineItem.vue.emit references src/lines.ts.Line",
            "src/LineItem.vue.emit uses src/lines.ts.Line",
            "src/LineItem.vue.pick calls src/LineItem.vue.emit",
            "src/LineItem.vue.pick uses src/LineItem.vue.line",
            "src/LineItem.vue.pick uses src/LineItem.vue.props",
            "src/LineItem.vue.props references src/lines.ts.Line",
            "src/LineItem.vue.props uses src/lines.ts.Line",
        ], Within("src/LineItem.vue"));
        Assert.Equal(["5 function-value"], _trees.MarksOf("src/LineItem.vue"));

        // What is linked within the project: the platform's own is named by where each compiler keeps it.
        IEnumerable<string> Within(string path) => _trees.LinksOf(path).Where(link => !link.Contains("outside:", StringComparison.Ordinal) || link.Contains(" | src/", StringComparison.Ordinal))
            .Select(link => System.Text.RegularExpressions.Regex.Replace(link, @"outside:\S+", "outside"));
    }

    /// <summary>What a file of TypeScript takes of a component: it, what its other script exports, and what it exposes.</summary>
    [Fact]
    public async Task WhatImportsAComponent_IsBoundToIt_AndToWhatItExposes()
    {
        Project().Write("src/LineItem.vue", Item).Write("src/Cart.vue", Cart).Write("src/use.ts", """
            import Cart, { LIMIT } from './Cart.vue';
            import LineItem from './LineItem.vue';
            export const all = [Cart, LIMIT];
            export function run(one: InstanceType<typeof LineItem>) { one.pick(); return one.line; }
            """);

        await _trees.BindAsync();

        Assert.Equal([
            "src/use.ts.all references src/Cart.vue",
            "src/use.ts.all uses src/Cart.vue",
            "src/use.ts.all uses src/Cart.vue.LIMIT",
            "src/use.ts.run calls src/LineItem.vue.pick",
            "src/use.ts.run references (type) src/LineItem.vue",
            "src/use.ts.run uses outside:InstanceType",
            "src/use.ts.run uses src/LineItem.vue.line",
        ], _trees.LinksOf("src/use.ts"));
        Assert.Empty(_trees.MarksOf("src/use.ts"));
        Assert.Equal(["Cart.vue", "LineItem.vue"], _trees.Held["src/use.ts"].Imports.Select(import => import.Target));
    }

    /// <summary>A component written with its options in JavaScript: its data, computed and methods, by <c>this</c> and by its template; a prop with no type and a name nothing declares are said.</summary>
    [Fact]
    public async Task AComponentsOptions_AreItsMembers()
    {
        Project().Write("src/Old.vue", """
            <template><p @click="grow(2)">{{ size }} {{ doubled }} {{ nowhere }}</p></template>
            <script>
            import { price } from './lines';
            export default {
              props: ['size'],
              data() { return { held: 1 }; },
              computed: { doubled() { return this.held * 2; } },
              methods: { grow(by) { this.held += by; price({ name: 'a', cents: by }); this.loose(); } },
            };
            </script>
            """).Write("src/use.ts", "import Old from './Old.vue';\nexport const all = [Old];\n");

        await _trees.BindAsync();

        Assert.Equal([
            "src/Old.vue calls src/Old.vue.grow",
            "src/Old.vue uses src/Old.vue.doubled",
            "src/Old.vue.doubled uses src/Old.vue.held",
            "src/Old.vue.grow calls src/lines.ts.price",
            "src/Old.vue.grow uses src/Old.vue.held",
        ], _trees.LinksOf("src/Old.vue"));
        Assert.Equal(["1 undeclared-name", "1 undeclared-name", "8 any-value"], _trees.MarksOf("src/Old.vue"));
        Assert.Equal(["src/use.ts.all references src/Old.vue", "src/use.ts.all uses src/Old.vue"], _trees.LinksOf("src/use.ts"));
    }

    /// <summary>A model both ways and one of a name, a directive of the script's own, a module's class, and a value a style is written by.</summary>
    [Fact]
    public async Task AModel_ADirective_AndAStyle_AreBound()
    {
        Project().Write("src/Field.vue", """
            <script setup lang="ts">
            const text = defineModel<string>();
            const size = defineModel<number>('size');
            const vFocus = { mounted(el: HTMLElement) { el.focus(); } };
            </script>
            <template><input v-model="text" v-focus><b>{{ size }}</b></template>
            """).Write("src/Form.vue", """
            <script setup lang="ts">
            import { ref } from 'vue';
            import Field from './Field.vue';
            const name = ref('');
            const size = ref(1);
            const colour = ref('red');
            const unused = ref(1);
            </script>
            <template><Field v-model="name" v-model:size="size" :class="$style.wide" /></template>
            <style module>
            .wide { color: v-bind(colour); }
            </style>
            """);

        await _trees.BindAsync();

        Assert.Equal([
            "src/Field.vue uses src/Field.vue.size",
            "src/Field.vue uses src/Field.vue.text",
            "src/Field.vue uses src/Field.vue.vFocus",
            "src/Field.vue.size calls outside:@vue/runtime-core:defineModel",
            "src/Field.vue.text calls outside:@vue/runtime-core:defineModel",
            "src/Field.vue.vFocus calls outside:focus",
            "src/Field.vue.vFocus uses outside:HTMLElement",
        ], _trees.LinksOf("src/Field.vue"));
        Assert.Equal([
            "src/Form.vue instantiates src/Field.vue by src/Field.vue",
            "src/Form.vue uses src/Field.vue.size",
            "src/Form.vue uses src/Field.vue.text",
            "src/Form.vue uses src/Form.vue#.wide",
            "src/Form.vue uses src/Form.vue.colour",
            "src/Form.vue uses src/Form.vue.name",
            "src/Form.vue uses src/Form.vue.size",
            "src/Form.vue.colour calls outside:@vue/reactivity:ref",
            "src/Form.vue.name calls outside:@vue/reactivity:ref",
            "src/Form.vue.size calls outside:@vue/reactivity:ref",
            "src/Form.vue.unused calls outside:@vue/reactivity:ref",
        ], _trees.LinksOf("src/Form.vue"));
        Assert.Empty(_trees.MarksOf("src/Form.vue"));
    }

    /// <summary>A component a declaration registers for every template is bound to that component; one with no such declaration is said.</summary>
    [Fact]
    public async Task AComponentRegisteredForEveryTemplate_IsBoundByItsDeclaration()
    {
        Project().Write("src/components.d.ts", """
            export {};
            declare module 'vue' {
              interface GlobalComponents { BaseButton: typeof import('./BaseButton.vue')['default'] }
            }
            """).Write("src/BaseButton.vue", "<template><button><slot /></button></template>\n").Write("src/Loose.vue", "<template><b /></template>\n").Write("src/Page.vue", """
            <script setup lang="ts">
            const at = 1;
            </script>
            <template><BaseButton>{{ at }}</BaseButton><base-button /><Loose /></template>
            """);

        await _trees.BindAsync();

        Assert.Equal([
            "src/Page.vue instantiates src/components.d.ts.'vue'.GlobalComponents.BaseButton | src/BaseButton.vue by src/components.d.ts.'vue'.GlobalComponents.BaseButton | src/BaseButton.vue",
            "src/Page.vue uses src/Page.vue.at",
        ], _trees.LinksOf("src/Page.vue"));
        Assert.Equal(["4 undeclared-name"], _trees.MarksOf("src/Page.vue"));
    }

    /// <summary>
    /// However the declaration that registers a component names it - by an import, by a module's member, by what another module gives on, over a line's end, inside a type of its own -, and
    /// whether the graph holds its file or a plugin generated it in one git ignores, the tag is bound to the component; a type that names none is said.
    /// </summary>
    [Theory]
    [InlineData("typeof BaseButton", true)]
    [InlineData("typeof ui.BaseButton", true)]
    [InlineData("typeof import('./BaseButton.vue')['default']", true)]
    [InlineData("typeof import('./BaseButton.vue').default", true)]
    [InlineData("typeof import('./ui')['BaseButton']", true)]
    [InlineData("\n    Kept<\n      typeof BaseButton>", true)]
    [InlineData("typeof BaseButton", true, "7")]
    [InlineData("typeof import('./BaseButton.vue')['default']", true, "7")]
    [InlineData("typeof import('./ui')['BaseButton']", true, "7")]
    [InlineData("new () => { again(): void }", false)]
    public async Task ARegisteredComponent_IsBoundByEachWayItsDeclarationNamesIt(string type, bool bound, string major = "6")
    {
        if (major == "7")
        {
            _trees.Install("7").Install("6", "node_modules/@vue/language-core");
        }

        var declared = $"import BaseButton from './BaseButton.vue';\nimport * as ui from './ui';\nexport type Kept<T> = T;\ndeclare module 'vue' {{\n  export interface GlobalComponents {{\n    Before: typeof import('./Other.vue')['default']\n    BaseButton: {type}\n    After: typeof import('./Other.vue')['default'];\n  }}\n}}\n";
        Project().Write("src/ui.ts", "export { default as BaseButton } from './BaseButton.vue';\n").Write("src/Other.vue", "<template><i /></template>\n")
            .Write("src/BaseButton.vue", "<template><button /></template>\n").Write("src/Page.vue", "<template><BaseButton /></template>\n");

        foreach (var generated in (bool[])[false, true])
        {
            _trees.Write("src/components.d.ts", generated ? null : declared);

            if (generated)
            {
                _trees.Tree.WriteFile("src/components.d.ts", declared);
            }

            await _trees.BindAsync();

            string[] links = [.. _trees.LinksOf("src/Page.vue").Where(link => link.StartsWith("src/Page.vue instantiates", StringComparison.Ordinal))];
            Assert.Equal(bound, links.Any(link => link.Contains("src/BaseButton.vue", StringComparison.Ordinal)));
            Assert.DoesNotContain(links, link => link.Contains("Other.vue", StringComparison.Ordinal));
            Assert.Equal(bound ? [] : ["1 unplaced"], _trees.MarksOf("src/Page.vue"));
        }
    }

    /// <summary>
    /// A file of the tree that bears the name a component is shown to the compiler by is that file, bound to what it names itself; the component beside it is shown nowhere, and
    /// lacking, with what mends it, and is bound again once the file is gone.
    /// </summary>
    [Fact]
    public async Task AFileNamedAsAComponentIsShown_IsItself_AndTheComponentIsLacking()
    {
        const string Beside = "import { price } from './lines';\nexport function total() { return price({ name: 'a', cents: 1 }); }\nexport default { methods: { total } };\n";
        Project().Write("src/Cart.vue", "<script lang=\"ts\" src=\"./Cart.vue.ts\"></script>\n<template><b /></template>\n").Write("src/Cart.vue.ts", Beside)
            .Write("src/use.ts", "import { total } from './Cart.vue.ts';\nexport const all = total();\n");

        await _trees.BindAsync();

        Assert.Equal("'src/Cart.vue.ts' stands where the compiler is shown what Vue's tools make of 'src/Cart.vue', and it finds that file for every import of the component - give it another name", _trees.Held["src/Cart.vue"].Lack!.Why);
        Assert.Null(_trees.Held["src/Cart.vue.ts"].Lack);
        Assert.Contains("src/Cart.vue.ts.total calls src/lines.ts.price", _trees.LinksOf("src/Cart.vue.ts"));

        _trees.Write("src/Cart.vue", "<script lang=\"ts\" src=\"./cart.ts\"></script>\n<template><b /></template>\n").Write("src/Cart.vue.ts", null).Write("src/cart.ts", Beside).Write("src/use.ts", null);
        await _trees.BindAsync("src/Cart.vue", "src/Cart.vue.ts", "src/cart.ts", "src/use.ts");
        Assert.Null(_trees.Held["src/Cart.vue"].Lack?.Why);
    }

    /// <summary>A tag of several names is what the last is of the one before it; a component named by a string is said, and an element so named is not; nor is one handed its attributes whole, as a component's props are.</summary>
    [Fact]
    public async Task ATagOfSeveralNames_IsBoundToTheLast_AndOneNamedByAString_IsSaid()
    {
        Project().Write("src/form.ts", "export { default as Input } from './Input.vue';\nexport { default as Label } from './Label.vue';\n").Write("src/Input.vue", "<template><input></template>\n").Write("src/Label.vue", "<template><b /></template>\n")
            .Write("src/Page.vue", "<script setup lang=\"ts\">\nimport * as Form from './form';\n</script>\n<template>\n  <Form.Input />\n  <component is=\"BaseButton\" />\n  <component is=\"div\" />\n  <Form.Label v-bind=\"{ a: 1 }\" /><p v-bind=\"{ a: 1 }\" />\n</template>\n");

        await _trees.BindAsync();

        Assert.Contains("src/Page.vue instantiates src/Input.vue by src/Input.vue", _trees.LinksOf("src/Page.vue"));
        Assert.Contains("src/Page.vue instantiates src/Label.vue by src/Label.vue", _trees.LinksOf("src/Page.vue"));
        Assert.Equal(["6 named-component", "8 handed-props"], _trees.MarksOf("src/Page.vue"));
    }

    /// <summary>A declaration that says every component is one alike, as Vite's own does, hides none.</summary>
    [Fact]
    public async Task ADeclarationOfEveryComponent_HidesNone()
    {
        Project().Write("src/shims.d.ts", "declare module '*.vue' { const component: object; export default component; }\n").Write("src/LineItem.vue", Item)
            .Write("src/use.ts", "import LineItem from './LineItem.vue';\nexport const all = [LineItem];\n");

        await _trees.BindAsync();

        Assert.Equal(["src/use.ts.all references src/LineItem.vue", "src/use.ts.all uses src/LineItem.vue"], _trees.LinksOf("src/use.ts"));
    }

    /// <summary>Under Node's own rules of naming modules, which add no extension to a name, no component is found: what imports one is lacking, with what mends it, though a declaration says what every one is.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task UnderNodesRulesOfModules_WhatImportsAComponentIsLacking_AndSaysWhatMendsIt(bool declared)
    {
        Project().Write("package.json", """{ "type": "module" }""").Write("tsconfig.json", Configuration.Replace("\"module\": \"esnext\", \"moduleResolution\": \"bundler\"", "\"module\": \"nodenext\"", StringComparison.Ordinal))
            .Write("src/LineItem.vue", Item.Replace("./lines", "./lines.js", StringComparison.Ordinal)).Write("src/use.ts", "import LineItem from './LineItem.vue';\nexport const all = [LineItem];\n");

        if (declared)
        {
            _trees.Write("src/shims.d.ts", "declare module '*.vue' { const component: object; export default component; }\n");
        }

        await _trees.BindAsync();

        Assert.Equal(
            "'src/use.ts' imports './LineItem.vue', which the compiler finds no module of by the rules its configuration names modules by - set \"moduleResolution\" to \"bundler\", as Vue's own configurations do",
            _trees.Held["src/use.ts"].Lack?.Why);
        Assert.Contains("src/LineItem.vue calls src/lines.ts.price", _trees.LinksOf("src/LineItem.vue"));
    }

    /// <summary>A component nothing imports is bound by the configuration that includes it, and one no configuration includes by none, said.</summary>
    [Fact]
    public async Task AComponentNothingImports_IsBoundByTheConfigurationThatIncludesIt()
    {
        Project().Write("src/pages/LineItem.vue", Item.Replace("./lines", "../lines", StringComparison.Ordinal)).Write("other/Lone.vue", "<script setup lang=\"ts\">\nconst at = 1;\n</script>\n<template>{{ at }}</template>\n");

        await _trees.BindAsync();

        Assert.Contains("src/pages/LineItem.vue calls src/lines.ts.price", _trees.LinksOf("src/pages/LineItem.vue"));
        Assert.Empty(_trees.LinksOf("other/Lone.vue"));
        Assert.Equal([
            "no tsconfig.json or jsconfig.json leads to it, and no other tsconfig of its project includes it - include it in one, or name the one it is compiled by in the \"references\" of the project's tsconfig.json: { \"path\": \"./tsconfig.test.json\" }",
        ], _trees.Held["other/Lone.vue"].Dynamic.Select(mark => mark.Why));
    }

    /// <summary>
    /// A project whose <c>tsconfig.json</c> includes no file and references the one that does, as Vue's own template of one is: a component a script
    /// imports, and one nothing does, are bound by that.
    /// </summary>
    [Fact]
    public async Task AProjectOfReferences_HasItsComponentsBound_ByTheConfigurationThatIncludesThem()
    {
        _trees.InstallVue().Write("package.json", "{}").Write("tsconfig.json", """{ "files": [], "references": [{ "path": "./tsconfig.node.json" }, { "path": "./tsconfig.app.json" }] }""")
            .Write("tsconfig.node.json", """{ "compilerOptions": { "composite": true, "noEmit": true, "types": [], "module": "esnext", "moduleResolution": "bundler" }, "include": ["vite.config.*"] }""")
            .Write("tsconfig.app.json", """{ "compilerOptions": { "composite": true, "noEmit": true, "types": [], "strict": true, "target": "es2022", "module": "esnext", "moduleResolution": "bundler" }, "include": ["src/**/*", "src/**/*.vue"] }""")
            .Write("vite.config.ts", "export default {};\n").Write("src/lines.ts", Lines).Write("src/LineItem.vue", Item).Write("src/main.ts", "import LineItem from './LineItem.vue';\nexport const all = [LineItem];\n")
            .Write("src/pages/Alone.vue", "<script setup lang=\"ts\">\nimport LineItem from '../LineItem.vue';\n</script>\n<template><LineItem :line=\"null!\" /></template>\n");

        await _trees.BindAsync();

        Assert.All(_trees.Held.Values, file => Assert.Null(file.Lack));
        Assert.Equal(["src/main.ts.all references src/LineItem.vue", "src/main.ts.all uses src/LineItem.vue"], _trees.LinksOf("src/main.ts"));
        Assert.Contains("src/LineItem.vue calls src/lines.ts.price", _trees.LinksOf("src/LineItem.vue"));
        Assert.Equal(["src/pages/Alone.vue instantiates src/LineItem.vue by src/LineItem.vue", "src/pages/Alone.vue uses src/LineItem.vue.line"], _trees.LinksOf("src/pages/Alone.vue"));
        Assert.Empty(_trees.MarksOf("src/pages/Alone.vue"));
    }

    /// <summary>A project with no Vue tools is lacking for its components alone, and says how to install them.</summary>
    [Fact]
    public async Task WithNoVueToolsInstalled_AComponentIsLacking_AndTheRestOfItsProjectIsBound()
    {
        _trees.Install("6").Write("tsconfig.json", Configuration).Write("package.json", "{}").Write("src/lines.ts", Lines).Write("src/LineItem.vue", Item).Write("src/use.ts", "import LineItem from './LineItem.vue';\nexport const all = [LineItem];\n");

        await _trees.BindAsync();

        Assert.Equal(
            new ExtractLack("vue", "no Vue tools are installed for it: no node_modules from '.' up holds '@vue/language-core', nor a package that brings it - install them as the project does, as with 'npm install --save-dev vue-tsc'") { Project = "tsconfig.json" },
            _trees.Held["src/LineItem.vue"].Lack);
        Assert.Null(_trees.Held["src/lines.ts"].Lack);
        Assert.Contains("src/lines.ts.Store.add uses src/lines.ts.Store.count", _trees.LinksOf("src/lines.ts"));
        Assert.Equal(["./LineItem.vue"], _trees.Held["src/use.ts"].Imports.Select(import => import.Target));
    }

    /// <summary>A project whose one TypeScript is 7 has none Vue's tools read a script with: said, with what mends it.</summary>
    [Fact]
    public async Task WithTypeScript7Alone_AComponentIsLacking_AndSaysWhatMendsIt()
    {
        _trees.Install("7").InstallVue().Write("tsconfig.json", Configuration).Write("package.json", "{}").Write("src/LineItem.vue", Item);

        await _trees.BindAsync();

        Assert.Equal("the Vue tools 3.4.4 read a component's script with a TypeScript that Node loads, which 7.0.2 is not - install version 6 as the project's 'typescript', as with 'npm install --save-dev typescript@6'", _trees.Held["src/LineItem.vue"].Lack!.Why);
    }

    /// <summary>
    /// What the tools made of a component is kept by what it holds: a change of another file, and a side of a change that leaves it as it is, has none made again
    /// and starts none of the tools; a change of one has that one made alone, and a configuration that moved every one.
    /// </summary>
    [Fact]
    public async Task AComponentIsMadeAgain_OnlyWhereItChanged_OrWhatItIsMadeBy()
    {
        var heard = new HeardRunner(new HarnessFactory().ProcessRunner);
        using var trees = new TypeScriptTrees(runner: heard);
        trees.InstallVue().Write("tsconfig.json", Configuration).Write("package.json", "{}").Write("src/lines.ts", Lines).Write("src/LineItem.vue", Item).Write("src/Cart.vue", Cart);

        await trees.BindAsync();
        Assert.Equal(["src/Cart.vue", "src/LineItem.vue"], Made());
        var bound = trees.LinksOf("src/Cart.vue");

        trees.Write("src/lines.ts", Lines.Replace("count = 1", "count = 2", StringComparison.Ordinal));
        await trees.BindAsync("src/lines.ts");
        Assert.Empty(Made());
        Assert.Equal(bound, trees.LinksOf("src/Cart.vue"));

        trees.Write("src/LineItem.vue", Item.Replace("<li", "<li title=\"a\"", StringComparison.Ordinal));
        await trees.BindAsync("src/LineItem.vue");
        Assert.Equal(["src/LineItem.vue"], Made());

        var side = await trees.BindVersionAsync(new() { ["src/LineItem.vue"] = Item.Replace("price(line)", "price(props.line)", StringComparison.Ordinal) });
        Assert.Equal(["src/LineItem.vue"], Made());
        Assert.Contains("src/LineItem.vue uses src/LineItem.vue.props", TypeScriptTrees.LinksOf(side["src/LineItem.vue"]));

        // What was made of one gone is kept for the older side of its change, until all is made again.
        trees.Write("src/Cart.vue", null);
        await trees.BindAsync("src/Cart.vue");
        Assert.Equal(2, Directory.EnumerateFiles(trees.Tree.Combine(".resolved", "vue")).Count());
        trees.Write("src/Cart.vue", Cart);
        await trees.BindAsync("src/Cart.vue");
        Assert.Empty(Made());

        // A view's own graph is made from this one's: the components it did not change are read from there, by a bind and by a side of a change.
        trees.View = ".view";
        trees.Write("src/Cart.vue", Cart.Replace("title=\"go\"", "title=\"on\"", StringComparison.Ordinal));
        await trees.BindAsync("src/Cart.vue");
        Assert.Equal(["src/Cart.vue"], Made());
        await trees.BindVersionAsync(new() { ["src/Cart.vue"] = Cart });
        Assert.Equal(["src/Cart.vue"], Made());
        Assert.Single(Directory.EnumerateFiles(trees.Tree.Combine(".view", "vue")));
        trees.View = null;

        trees.Write("src/Cart.vue", null).Write("tsconfig.json", Configuration.Replace("\"strict\": true", "\"strict\": false", StringComparison.Ordinal));
        await trees.BindAsync("tsconfig.json", "src/Cart.vue");
        Assert.Equal(["src/LineItem.vue"], Made());
        Assert.Single(Directory.EnumerateFiles(trees.Tree.Combine(".resolved", "vue")));

        // The components the tools were asked for since this was last looked at.
        string[] Made()
        {
            string[] made = [.. heard.Said.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries).Where(line => line.Contains("\"command\":\"component\"", StringComparison.Ordinal))
                .Select(line => System.Text.Json.JsonDocument.Parse(line).RootElement.GetProperty("arguments").GetProperty("file").GetString()!).Select(file => file[file.IndexOf("src/", StringComparison.Ordinal)..]).Order(StringComparer.Ordinal)];
            heard.Said.Clear();
            return made;
        }
    }

    /// <summary>A plugin of the project's own that an agent's tree changes makes the components of that tree again, though its graph is made from the main checkout's, and those of no other.</summary>
    [Fact]
    public async Task APluginAViewChanged_MakesTheViewsComponentsAgain()
    {
        static string Plugin(string says) => $"module.exports = () => ({{ version: 2.1, resolveEmbeddedCode(name, sfc, code) {{ if (code.id.startsWith('script_')) {{ code.content.push('void {says};\\n'); }} }} }});\n";
        Project().Write("tsconfig.json", Configuration.Replace("{ \"compilerOptions\"", "{ \"vueCompilerOptions\": { \"plugins\": [\"./vue-plugin.cjs\"] }, \"compilerOptions\"", StringComparison.Ordinal))
            .Write("vue-plugin.cjs", Plugin("1")).Write("src/LineItem.vue", Item);
        await _trees.BindAsync();
        Assert.Contains("void 1;", Made(".resolved"), StringComparison.Ordinal);

        _trees.View = ".view";
        _trees.Write("vue-plugin.cjs", Plugin("2"));
        await _trees.BindAsync("vue-plugin.cjs");

        Assert.Contains("void 2;", Made(".view"), StringComparison.Ordinal);
        Assert.Contains("void 1;", Made(".resolved"), StringComparison.Ordinal);

        string Made(string place) => File.ReadAllText(Assert.Single(Directory.EnumerateFiles(_trees.Tree.Combine(place, "vue"))));
    }

    /// <summary>
    /// A component the tools can make nothing of any more, though it did not change, is lacking, and what imports it is bound to no name of it; once they can, both are as they were.
    /// </summary>
    [Fact]
    public async Task AComponentThatCannotBeMadeAnyMore_IsLacking_UntilItCan()
    {
        const string Use = "import LineItem from './LineItem.vue';\nexport const all = [LineItem];\n";
        Project().Write("src/LineItem.vue", Item).Write("src/use.ts", Use).Write("src/apart.ts", "export const apart = 1;\n");
        await _trees.BindAsync();
        var (item, use) = (_trees.LinksOf("src/LineItem.vue"), _trees.LinksOf("src/use.ts"));

        _trees.Tree.WriteFile("src/LineItem.vue.ts", "export default {};\n");
        _trees.Write("src/apart.ts", "export const apart = 2;\n");
        await _trees.BindAsync("src/apart.ts");
        Assert.NotNull(_trees.Held["src/LineItem.vue"].Lack);
        Assert.Empty(_trees.LinksOf("src/use.ts"));

        File.Delete(_trees.Tree.Combine("src", "LineItem.vue.ts"));
        await _trees.BindAsync("src/LineItem.vue");
        Assert.Equal(item, _trees.LinksOf("src/LineItem.vue"));
        Assert.Equal(use, _trees.LinksOf("src/use.ts"));
    }

    /// <summary>Twice the components take twice the steps, each making the one before it.</summary>
    [Fact]
    public async Task TwiceTheComponents_TakeTwiceTheSteps()
    {
        async Task<long> Bound(int components)
        {
            using var trees = new TypeScriptTrees();
            trees.InstallVue().Write("tsconfig.json", Configuration).Write("package.json", "{}").Write("src/C0.vue", "<template><b /></template>\n");

            for (var at = 1; at <= components; at++)
            {
                trees.Write($"src/C{at}.vue", $"<script setup lang=\"ts\">\nimport Next from './C{at - 1}.vue';\nconst at = 1;\n</script>\n<template><Next>{{{{ at }}}}</Next></template>\n");
            }

            var steps = await Task.Run(() => DssHarness.Core.Work.Counted(() => trees.BindAsync().GetAwaiter().GetResult()));
            Assert.Null(trees.Held[$"src/C{components}.vue"].Lack?.Why);
            Assert.Empty(trees.Held[$"src/C{components}.vue"].Dynamic.Select(mark => mark.Why));
            Assert.Contains($"src/C{components}.vue instantiates src/C{components - 1}.vue by src/C{components - 1}.vue", trees.LinksOf($"src/C{components}.vue"));
            return steps;
        }

        var (few, many) = (await Bound(50), await Bound(100));
        Assert.InRange(many, few, few * 2.1);
    }

    private TypeScriptTrees Project() => _trees.InstallVue().Write("tsconfig.json", Configuration).Write("package.json", "{}").Write("src/lines.ts", Lines);
}
