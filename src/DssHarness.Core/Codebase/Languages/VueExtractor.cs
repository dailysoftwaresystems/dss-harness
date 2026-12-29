using System.Text.RegularExpressions;
using DssHarness.Core.Codebase.Languages.Scanning;
using DssHarness.Core.Codebase.NodeLookup;
using DssHarness.Core.Text;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// A Vue single-file component (<c>.vue</c>), read through the markup reader every markup file shares
/// (<see cref="MarkupText"/>, <see cref="MarkupDialect.Vue"/>): the component a <c>type</c> SubKind <c>component</c>
/// named by its file - in PascalCase, as Vue names it - and qualified by the file's path, the scope its script declares
/// in, so the script's declarations are the component's members; exported <c>default</c>, so
/// <c>import Foo from './Foo.vue'</c> binds to it and <c>Foo.x</c> to its member <c>x</c>. Its script blocks -
/// <c>&lt;script&gt;</c> and <c>&lt;script setup&gt;</c>, TypeScript where <c>lang="ts"</c> or <c>"tsx"</c> - are read
/// by the JavaScript reader as the one module Vue compiles them to, the script's default export the component itself, the
/// members its options declare - its props, injections, methods, computed properties, functions and what <c>data()</c>
/// returns - and the props a <c>&lt;script setup&gt;</c>'s <c>defineProps</c> declares the component's members.
/// A block that names its file by <c>src</c> is an import of it, and so is each file the template's elements show or load
/// by an address, as Vue's compiler imports it (<see cref="Addressed"/>). Each class and id its template's elements write is a use of
/// the rule that styles it; every other name - of its scripts, and of its template: a component's tag, a prop, an event, a slot, and its
/// code (<see cref="VueTemplates"/>) - is asked of the project's own Vue tools and TypeScript (<see cref="TypeScriptResolver"/>), and
/// nothing is linked by its spelling. Each style block is read by the style sheet's reader in the syntax its <c>lang</c> names: CSS,
/// SCSS, Sass's indented syntax or Less - a <c>&lt;style scoped&gt;</c> as the component's own, a <c>&lt;style module&gt;</c> as a CSS
/// module whose classes the name it gives binds, <c>$style</c> where it gives none, any other as the page's. The
/// script and styles are embedded as every markup embeds code (<see cref="EmbeddedCode"/>). The component spans the file,
/// so a line of its template, of a block that is not read or between its blocks is its own: a change of it changes the
/// component.
/// </summary>
public sealed class VueExtractor : ICodeGraphExtractor
{
    /// <summary>The name the script's default export is declared by where its expression names none.</summary>
    private const string Default = "default";

    /// <summary>The name a <c>&lt;style module&gt;</c> that gives none binds its classes by, as Vue binds them.</summary>
    private const string ModuleBinding = "$style";

    /// <summary>The kinds of the marks on what no reader reads: a template, and a style block, of another language.</summary>
    private const string
        OtherTemplate = "other-template",
        OtherStyle = "other-style";

    /// <inheritdoc/>
    public string Language => Name;

    /// <summary>The language, as every other names it.</summary>
    internal const string Name = "vue";

    /// <inheritdoc/>
    /// <remarks>
    /// Its own reading's (<see cref="OwnVersion"/>), JavaScript's and TypeScript's, whose reading reads its scripts and its
    /// template's code in the language each is written in (<see cref="JavaScriptExtractor.Current"/>,
    /// <see cref="TypeScriptExtractor.Current"/>), and CSS's, whose reading reads its style blocks
    /// (<see cref="CssExtractor.Current"/>) - each carried in its extracts - held as <see cref="ReadingVersions"/> holds them:
    /// a raise of any raises it.
    /// </remarks>
    public int Version => ReadingVersions.Holding(OwnVersion, JavaScriptExtractor.Current, TypeScriptExtractor.Current, CssExtractor.Current);

    /// <summary>The version of its own reading of a component (<see cref="Version"/>).</summary>
    internal const int OwnVersion = 8;

    /// <inheritdoc/>
    public IReadOnlyList<string> SharesNamesWith { get; } = ["javascript", "typescript", "html"];

    /// <inheritdoc/>
    public IReadOnlyList<string> RootTypes { get; } = ["Object"];

    /// <inheritdoc/>
    public CodeGraphClaims Claims { get; } = CodeGraphClaims.OfExtensions(".vue");

    /// <inheritdoc/>
    public bool Outlines => false;

    /// <inheritdoc/>
    public IReadOnlyList<string>? BuiltBy { get; } = ["npm", "tsconfig"];

    /// <inheritdoc/>
    public CodeGraphExtractorHelp Help { get; } = new(
        "Vue single-file components (.vue): the component a type named by its file and qualified by its path, exported default, so an import of it binds to it and a member through it to its script's declaration; its script blocks - TypeScript where lang=\"ts\" - read by the JavaScript reader as the one module Vue compiles them to, its default export the component itself, its options object - or the one defineComponent is given - declaring its members: each prop and injection, method and computed property, each function it holds (data, setup, a lifecycle hook) and each property data() and setup() return a member of the component, as is each prop a <script setup>'s defineProps declares; a template, script or style block that names its file by src an import of it, and each file an element of the template shows or loads by an address - an img's, a source's, an audio's, a video's and a track's src, a srcset, a video's poster, SVG's href and xlink:href, a style attribute's url() - an import of it as Vue's compiler makes one, relative to the file or, after @ or ~, by an alias or a package, and one that begins with / and has an extension a path, looked for anywhere, since only its server knows its root; the paths the script's code makes, as the JavaScript reader reads them; its template's classes and ids as uses of the rules that style them; every other name of its scripts and its template - a component's tag, <FooBar> and <foo-bar> alike, a prop, an event, a slot, and each name of a directive's value, a dynamic argument, a v-for, a slot's pattern and {{ }} - linked to what the project's own Vue tools and TypeScript bind it to, each where the file writes it; and each style block read by the style sheet's reader in the syntax its lang names - CSS where it names none, scss, sass, less - a <style scoped>'s rules the component's own, reached from its template alone, and a <style module>'s classes, ids and keyframes bound by the name it gives ($style where it gives none), so $style.red, this.$style.red and what useCssModule() returns read the module's own red, and a class=\"red\" none of it",
        [
            new CodeGraphLimit("other-templates", "a template written in another language (lang=\"pug\"): marked dynamic and not read, its lines the component's; and one that names its file by src: not read as the component's - the file is read as its own") { Signs = [OtherTemplate], StandsAlone = true },
            new CodeGraphLimit("other-styles", "a style block of another language (lang=\"stylus\"): marked dynamic and not read, its lines the component's") { Signs = [OtherStyle], StandsAlone = true },
            ("other-blocks", "a block of another name (<i18n>, <docs>, <route>): not read, its lines the component's"),
            ("component-addresses", "an address given to a component (<BaseImage src=\"./logo.png\">), and the file an a's or a frame's names: no import of it; one a directive computes (:src=\"'/img/' + name\") is the JavaScript reader's"),
            ("events", "the name of an event a handler is of (@picked) and a ref's by its name (ref=\"item\"): linked to nothing by itself, the component and the handler being linked"),
            ("scriptless", "a component with no script block: the type alone, and nothing of its own members"),
            ("mixins", "what a mixin or an extends option adds, a prop defineModel declares and one defineProps is given by a type another file declares: no member of the component"),
            ("module-strings", "a module block's class read by a string ($style['red-x']), and one a suffix makes (&__title), which Vue's tools do not name: no use of it"),
            new CodeGraphLimit("named-components", "a component named by a string (<component is=\"BaseButton\">), which Vue looks for as the template runs: linked to nothing, and marked") { Signs = [VueTemplates.Named] },
            new CodeGraphLimit("handed-props", "the props a component is handed whole (v-bind=\"held\"): linked to none of them, and marked, the value and the component being linked") { Signs = [VueTemplates.Handed] },
            new CodeGraphLimit("generated-places", "what Vue's tools write of a component and no place of its file says - its $slots, its $event: linked to nothing, and marked where another file names it") { Signs = [CodeGraphResolverMarks.Unplaced] },
            ("component-types", "a component's name where another file writes it as a type (cart: Cart), of a class with parameters of its own, and of one whose script gives out another's name, which Vue's tools write as a value alone: a member called through it is linked to nothing"),
            new CodeGraphLimit("huge-files", "a file of more than 2,147,483,647 characters, past the Int32 the HTML tokenizer (AngleSharp) counts a position in: nothing in it read, the line its count ends on marked dynamic, with why") { Signs = [MarkupText.HugeFile] },
            .. JsHelp.Unbound,
            .. TypeScriptExtractor.Transformed,
            .. CssExtractor.SheetUnseen,
        ])
    {
        Holds = "AngleSharp's text source, which keeps every character the tokenizer decodes - its HTML tokenizer reads a source of its buffered kind alone (a TextSource over a stream), and the source that lets go of what it read is offered to its parser alone, which builds a document rather than the tokens this reader matches - so reading a file holds its markup's text once, in pieces, never as one string",
    };

    /// <summary>A name of a value, which a constant of an enumeration may be given and the next be counted from.</summary>
    /// <param name="named">A declaration.</param>
    public bool LaysOut(ExtractNode named) => JsReading.IsOfAValue(named);

    /// <inheritdoc/>
    public bool NamesByPath => true;

    /// <inheritdoc/>
    public bool ErasesTypes => true;

    /// <inheritdoc/>
    public bool CompilesTypes => true;

    /// <inheritdoc/>
    public IEnumerable<CodeToken>? TokensOf(CodeFileInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        return CodeTokens.Markup(input.Text, JsTokens.Embedded);
    }

    /// <inheritdoc/>
    public FileExtract Extract(CodeFileInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        return Read(input.Path, input.Text.LineFed()).Extract;
    }

    /// <summary>The sub-kind of the node a component is.</summary>
    internal const string Component = "component";

    /// <summary>Whether <paramref name="path"/> is a component's file.</summary>
    /// <param name="path">A file's path.</param>
    internal static bool IsComponent(string path) => path.EndsWith(".vue", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The component at <paramref name="path"/>, with every name of its scripts and its template for the project's own compiler to be
    /// asked of, each where the file writes it.
    /// </summary>
    /// <param name="path">The file's path from the root.</param>
    /// <param name="fed">Its text, its line endings each one line feed.</param>
    internal static JsAsked Read(string path, CodeText fed)
    {
        if (MarkupText.Unread(fed) is { } unread)
        {
            return new JsAsked(unread, [], [], new JsShapes());
        }

        var markup = MarkupText.Read(fed, MarkupDialect.Vue.ClosesAsHtml);
        var lineCount = fed.Lines.Count;
        var name = Named(CodeGraphIds.FileName(path));
        // The component is the module its script is: qualified by the scope the script declares in, so the script's
        // declarations are its members, and declared in it, so it sees what the script keeps to itself, as its template does.
        var component = new ExtractNode($"{Name}:{path}", CodeNodeKinds.Type, name, path, 1, Math.Max(lineCount, 1), name)
        {
            SubKind = Component,
            Scope = path,
            Exports = [Default],
        };

        // The blocks the file holds: a template, the scripts and the styles, each an element at its top - one that names
        // its file by src that file's, an import of it whose names are the component's to use.
        var blocks = markup.Elements.Where(element => element.Parent < 0).ToList();
        var references = new List<ExtractReference>();
        var links = new FileLinks(path, lineCount);
        var unreadable = new List<ExtractDynamic>();
        var embedded = new List<FileExtract>();
        var sites = new List<(JsSite Site, QualifiedName? From)>();
        var places = new List<ScanPlace> { new(component.Id, 0, 0, fed.Length) };
        var (script, styles) = (-1, new List<(int Embedded, MarkupElement Block)>());

        foreach (var block in blocks.Where(block => block.Name is "template" or "script" or "style"))
        {
            if (block.Attributes.FirstOrDefault(attribute => attribute.Name == "src") is { Value.Length: > 0 } source)
            {
                // A script's is a module's name, which the compiler finds as any other; the tree's own file as it is written is linked with none.
                if (block.Name == "script")
                {
                    sites.Add((new JsSite(source.Value, JsSiteRole.Module, source.ValueAt, markup.LineAt(source.ValueAt)), null));
                }

                if (block.Name != "script" || FileAddress.Of(source.Value) is { } address && (address.Rooted || address.Names[0] is not ('~' or '@')))
                {
                    Addressed(links, source.Value, source.Line, apart: false);
                }
            }
        }

        var scripts = blocks.Where(block => block.Name == "script" && block.Attribute("src") is null && block.Close > block.OpenEnd).ToList();
        var languages = scripts.Select(script => script.Attribute("lang")?.Trim().ToLowerInvariant()).ToList();
        var typescript = languages.Any(written => written is "ts" or "tsx");

        MarkupElement? asking = null;

        if (blocks.FirstOrDefault(block => block.Name == "template") is { } template && template.Attribute("src") is null)
        {
            if (template.Attribute("lang") is { } lang and not "html")
            {
                unreadable.Add(Unreadable(template, OtherTemplate, $"a template written in {lang}, which is not read", lineCount));
            }
            else
            {
                asking = template;

                // What the elements show and load, but a component's own attributes, which are what it makes of them.
                foreach (var written in markup.Elements
                    .Where(element => element.Start >= template.OpenEnd && element.Start < template.Close && element.Tag is not [>= 'A' and <= 'Z', ..])
                    .SelectMany(element => MarkupAddresses.Of(element))
                    .Where(address => address.Use != MarkupAddressUse.Opens))
                {
                    Addressed(links, written.Written, written.Line, apart: true);
                }

                // What its elements are styled by, and what its code holds beside its names.
                if (MarkupTemplates.Read(markup, MarkupDialect.Vue, component.Id, references, template) is { Count: > 0 } regions)
                {
                    embedded.Add(EmbeddedCode.Script(Name, path, markup.Text, markup.Lines, regions, typescript, page: false));
                }
            }
        }

        var (shapes, words, candidates) = (new JsShapes(), (IReadOnlyDictionary<long, JsMade>?)null, (IReadOnlyList<JsCandidate>?)null);

        if (scripts.Count > 0)
        {
            // All that is no script's read blank, so each name stands where the file writes it.
            var text = EmbeddedCode.Blanked(markup.Text, scripts.Select(script => script.OpenEnd).Append(fed.Length).Zip(scripts.Select(script => script.Close).Prepend(0), (next, last) => (last, next)));
            (int First, int Last)? setup = scripts.FirstOrDefault(script => script.Attribute("setup") is not null) is { } block ? (markup.LineAt(block.OpenEnd), markup.LineAt(block.Close)) : null;

            var asked = new JsReading(Name, path, text, typescript, markup: !typescript || languages.Contains("tsx"), module: true, component: true, setup: setup).ReadAsked();
            var folded = asked.Extract.Nodes.Where(node => node.Name == Default && node.Parent is null && node.Scope is { } scope && scope.Is(path)).Select(node => node.Id).ToHashSet();

            script = embedded.Count;
            embedded.Add(EmbeddedCode.Unlinked(Folded(asked.Extract, path, component.Id, folded)));
            sites.AddRange(asked.Sites.Select(site => (site.Site, site.From is { } from ? Id(from) : null)));
            places.AddRange(asked.Places.Select(place => place with { Node = Id(place.Node) }));
            (shapes, words, candidates) = (asked.Shapes, asked.Words, asked.Candidates);

            QualifiedName Id(QualifiedName node) => folded.Contains(node) ? component.Id : node;
        }

        if (asking is not null)
        {
            sites.AddRange(VueTemplates.Read(markup, asking, typescript, shapes, unreadable).Select(site => (site, (QualifiedName?)component.Id)));
        }

        // Each style block: a module's names its own, kept to a scope of its binding's - $style where it gives none -
        // which the binding names; a scoped one's this component's alone; any other the page's.
        foreach (var style in blocks.Where(block => block.Name == "style" && block.Attribute("src") is null && block.Close > block.OpenEnd))
        {
            sites.AddRange(VueTemplates.OfStyle(markup, style, typescript, shapes).Select(site => (site, (QualifiedName?)component.Id)));
            var module = style.Attribute("module");
            var binding = module?.Trim() is { Length: > 0 } named ? named : ModuleBinding;
            var scope = module is not null ? StyleScope.Module : style.Attribute("scoped") is not null ? StyleScope.Scoped : StyleScope.Global;
            var kept = module is not null ? QualifiedName.Of($"{path}#{binding}") : null;
            var text = EmbeddedCode.Kept(markup.Text, markup.Lines, [(style.OpenEnd, style.Close)]);

            if (CssExtractor.Read(Name, new CodeFileInput(path, text), style.Attribute("lang"), style.Attribute("type"), scope, kept) is { } read)
            {
                styles.Add((embedded.Count, style));
                embedded.Add(read);
            }
            else
            {
                unreadable.Add(Unreadable(style, OtherStyle, $"a style block written in {style.Attribute("lang") ?? style.Attribute("type")}, which is not read", lineCount));
            }
        }

        var host = new FileExtract([component]) { References = references, Imports = links.Imports, Paths = links.Paths, Dynamic = unreadable };

        // Each node's id as the component's file gives it, whichever reader made it.
        var given = new List<IReadOnlyDictionary<QualifiedName, QualifiedName>>();
        var merged = EmbeddedCode.Merged(host, embedded, given);
        var ids = script >= 0 ? given[script] : new Dictionary<QualifiedName, QualifiedName>();

        // A class stands where a style block's selector writes it, which Vue's tools say of a module's and of a scoped one's.
        var stands = new List<ScanPlace>();

        foreach (var (at, block) in styles)
        {
            var rules = embedded[at].Nodes.Where(node => node.SubKind == CodeSubKinds.Rule).GroupBy(node => node.Name, StringComparer.Ordinal).ToDictionary(rule => rule.Key, rule => given[at][rule.First().Id], StringComparer.Ordinal);

            foreach (Match written in Class.Matches(markup.Text.Slice(block.OpenEnd, block.Close)))
            {
                if (rules.TryGetValue(written.Value, out var rule))
                {
                    // Where Vue's tools say the class stands: past its dot.
                    var place = block.OpenEnd + written.Index + 1;
                    stands.Add(new ScanPlace(rule, place, place, place));
                }
            }
        }

        return new JsAsked(
            merged,
            [.. sites.Select(site => (site.Site, site.From is { } from ? ids.GetValueOrDefault(from, from) : null)).OrderBy(site => site.Site.At)],
            [.. places.Select(place => place with { Node = ids.GetValueOrDefault(place.Node, place.Node) }), .. stands],
            shapes)
        {
            Words = words ?? new Dictionary<long, JsMade>(),
            Candidates = candidates ?? [],
        };
    }

    /// <summary>The mark, of the kind <paramref name="kind"/>, on <paramref name="block"/>, which no reader reads.</summary>
    private static ExtractDynamic Unreadable(MarkupElement block, string kind, string why, int lineCount)
        => new(FileExtract.LineWithin(block.Line, lineCount), ExtractText.Whole(ExtractText.Flat(why)), kind) { Unread = true };

    /// <summary>
    /// Adds the file the address <paramref name="written"/> on <paramref name="line"/> names, as Vue's compiler imports it:
    /// what follows a <c>~</c>, and what an <c>@</c> begins, as a script's specifier is - by an alias, whose <c>~</c> may
    /// be a part of it, which the project's path mappings give (<see cref="CodeImportForms.Mapped"/>), or a package - and any other as a page's is, from the file's folder or from a root only its server
    /// knows. Nothing where it names no file of the tree.
    /// </summary>
    /// <param name="links">Where it is added.</param>
    /// <param name="written">The address.</param>
    /// <param name="line">The line it is written on.</param>
    /// <param name="apart">Whether what the file declares is nothing to the component.</param>
    private static void Addressed(FileLinks links, string written, int line, bool apart)
    {
        if (FileAddress.Of(written) is not { } address)
        {
            return;
        }

        if (address.Rooted || address.Names[0] is not ('~' or '@'))
        {
            links.Add(address, line, apart: apart);
            return;
        }

        // As it is written, then past its ~: by the project's mappings, by a package's directory, and last by what the package exports.
        var past = address.Names.TrimStart('~', '/');
        var first = true;

        foreach (var name in past == address.Names ? [address.Names] : (string[])[address.Names, past])
        {
            if (JsReading.MayBeMapped(name))
            {
                Import(CodeImportForms.Mapped, name);
            }

            if (!string.IsNullOrWhiteSpace(name))
            {
                Import(CodeImportForms.Address, name);
            }
        }

        if (NodePaths.Exported(NodePaths.ExportsLookup, past) is { } exported)
        {
            Import(CodeImportForms.Address, exported);
        }

        void Import(string form, string target)
        {
            var import = new ExtractImport(form, target, line) { Fallback = !first };
            links.Import(apart ? FileLinks.Apart(import) : import);
            first = false;
        }
    }

    /// <summary>A class as a selector writes it.</summary>
    private static readonly Regex Class = LinearRegex.Compile(@"\.-?[A-Za-z_\u0080-\uFFFF][\w\u0080-\uFFFF-]*");

    /// <summary>
    /// <paramref name="script"/> with its default export made the component it is: the declaration its
    /// <c>export default</c> of an expression makes - the options object of a component written so - is folded into the
    /// component (<see cref="EmbeddedCode.Folded"/>), the members its options declare, the references it makes and the
    /// literals it holds now the component's, and each of the script's own declarations that object names
    /// (<c>export default { charge }</c>) is a member the component shows whoever imports it, kept to the script no more; a
    /// declaration the script exports by name besides is no longer exported by <c>default</c>, which the component answers
    /// alone.
    /// </summary>
    private static FileExtract Folded(FileExtract script, string path, QualifiedName component, HashSet<QualifiedName> folded)
    {
        var shown = script.References.Where(reference => folded.Contains(reference.From) && reference.Kind == CodeEdgeKinds.Uses && reference.Qualifier is null)
            .Select(reference => reference.Name).ToHashSet(StringComparer.Ordinal);

        var answered = script with
        {
            Nodes = [.. script.Nodes.Select(node => node with
            {
                SeenIn = node.Parent is null && node.Scope is { } within && within.Is(path) && shown.Contains(node.Name) ? null : node.SeenIn,
                Exports = node.Exports?.Contains(Default, StringComparer.Ordinal) == true && !folded.Contains(node.Id)
                    ? node.Exports.Where(exported => exported != Default).ToList() is { Count: > 0 } rest ? rest : null
                    : node.Exports,
            })],
        };

        return EmbeddedCode.Folded(answered, node => folded.Contains(node.Id) ? component : null);
    }

    /// <summary>The component's name: its file's, in PascalCase as Vue names a component - <c>child-item.vue</c> is <c>ChildItem</c>.</summary>
    private static string Named(string file)
    {
        var simple = file.EndsWith(".vue", StringComparison.OrdinalIgnoreCase) ? file[..^4] : file;
        var pascal = MarkupDialect.Pascal(simple);

        return pascal.Length > 0 ? pascal : simple.Length > 0 ? simple : file;
    }
}
