using System.Text.RegularExpressions;
using DssHarness.Core.Text;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// An HTML document - <c>.html</c> and <c>.htm</c> - read as the page it marks up, through the markup reader every markup
/// file shares (<see cref="MarkupText"/>, <see cref="MarkupDialect.Html"/>): each landmark (<c>main</c>, <c>nav</c>,
/// <c>header</c>, <c>footer</c>, <c>aside</c>, <c>article</c>, <c>section</c>) and each element with an <c>id</c> a
/// <c>section</c> from its start tag to its end tag - or to what closed it - and the <c>body</c> one that holds what
/// no other does, a <c>&lt;template&gt;</c>'s content among them; each class the document writes a <c>uses</c> of the
/// rule <c>.name</c> and each id a <c>uses</c> of <c>#id</c>, looked for among rules alone; a custom element
/// (<c>&lt;my-widget&gt;</c>) an <c>instantiates</c> of a component of that name; each file an attribute names by a
/// relative address (<see cref="MarkupAddresses"/>) - one that climbs among them - an import of it, what a script or a
/// style sheet declares the page's to name and what any other declares none of it; each file of the tree an import map
/// names an import, and each bare name it maps the address of one for the scripts of the page's folder and below it, asked
/// before any project's path mappings, which name nothing for the page's own code; an
/// <c>on*=</c> handler the body of the function HTML makes of it, given <c>event</c>, read by the JavaScript
/// reader (<see cref="EmbeddedCode.Script"/>) - what it calls and uses its section's; each inline <c>&lt;script&gt;</c>
/// of JavaScript read by the JavaScript reader as its own program - a module where its type says - and each
/// <c>&lt;style&gt;</c> by the style sheet's, in the syntax its <c>lang</c> or <c>type</c> names (<c>text/less</c>,
/// <c>text/x-scss</c>), each embedded as every markup embeds code (<see cref="EmbeddedCode"/>), so its declarations carry
/// the lines they stand on and nothing its reader saw is lost.
/// A file whose content is an Angular template - an element's <c>(click)</c>, <c>[x]</c>, <c>*ngFor</c> or <c>#x</c>, a <c>{{ }}</c>
/// or a control-flow block in its text - is read as one, its elements closing as Angular closes them (<see cref="MarkupDialect.Angular"/>,
/// <see cref="MarkupTemplates"/>): its component tags - the selectors of the components declared elsewhere - instantiates, each
/// pipe its expressions name an instantiates of the pipe by its name, each attribute's and text's code read by the JavaScript reader
/// as Angular's compiler writes it, each name it reads by itself a member of the component that names this file its template by
/// <c>templateUrl</c> (<see cref="ExtractNode.Templates"/>), which the linker joins. A file whose texts or attribute values write a
/// tag of a template engine the graph does not read - Jinja's <c>{% %}</c>, Handlebars' <c>{{# }}</c> - is read as a page, each
/// of the engine's tags marked dynamic (<see cref="OtherEngine"/>).
/// </summary>
public sealed class HtmlExtractor : ICodeGraphExtractor
{
    /// <summary>The landmark elements: the regions a page is told by.</summary>
    private static readonly HashSet<string> Landmarks = new(StringComparer.Ordinal) { "main", "nav", "header", "footer", "aside", "article", "section" };

    /// <summary>The type a script is written with that says what the bare names its page's modules import are.</summary>
    private const string ImportMap = "importmap";

    /// <summary>The types a script of JavaScript is written with, as HTML runs one: none, and the JavaScript MIME types.</summary>
    private static readonly HashSet<string> JavaScriptTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "", "module", "application/ecmascript", "application/javascript", "application/x-ecmascript", "application/x-javascript", "text/ecmascript",
        "text/javascript", "text/javascript1.0", "text/javascript1.1", "text/javascript1.2", "text/javascript1.3", "text/javascript1.4",
        "text/javascript1.5", "text/jscript", "text/livescript", "text/x-ecmascript", "text/x-javascript",
    };

    /// <inheritdoc/>
    public string Language => "html";

    /// <inheritdoc/>
    /// <remarks>
    /// Its own reading's (<see cref="OwnVersion"/>), JavaScript's, whose reading reads its scripts, its handlers and its
    /// templates' code (<see cref="JavaScriptExtractor.Current"/>), and CSS's, whose reading reads its style elements
    /// (<see cref="CssExtractor.Current"/>) - each carried in its extracts - held as <see cref="ReadingVersions"/> holds them:
    /// a raise of any raises it.
    /// </remarks>
    public int Version => ReadingVersions.Holding(OwnVersion, JavaScriptExtractor.Current, CssExtractor.Current);

    /// <summary>The version of its own reading of a page (<see cref="Version"/>).</summary>
    internal const int OwnVersion = 7;

    /// <inheritdoc/>
    public IReadOnlyList<string> SharesNamesWith { get; } = ["javascript", "typescript", "vue"];

    /// <inheritdoc/>
    public IReadOnlyList<string> RootTypes { get; } = ["Object"];

    /// <inheritdoc/>
    public CodeGraphClaims Claims { get; } = CodeGraphClaims.OfExtensions(".html", ".htm");

    /// <inheritdoc/>
    public bool Outlines => true;

    /// <inheritdoc/>
    public CodeGraphExtractorHelp Help { get; } = new(
        "HTML documents (.html, .htm): each landmark and each element with an id as a section from its start tag to its end tag, a template's content among them, each class and id as a use of the rule that styles it - a class a template's tag is written into, a {{ }}, a {% %} or a {# #}, none - a custom element as an instantiates of a component of that name, each file an attribute names by a relative address as an import of it - a script's src, a link's href and its imagesrcset, an img's and a source's src and srcset, the src of an audio, a video, a track, an input, an embed, an iframe and a frame, a video's poster, an object's data, a background, an a's and an area's href, SVG's href and xlink:href, and each url() and image-set() of a style attribute - an address's query and fragment taken off and its percent-escapes read, and where an a, an area, an embed, an object or a frame names a folder, every file in it, but what a script's and a link's file alone declares the page's to name; one that begins with / and has an extension as a path, looked for anywhere, since only its server knows its root; an import map's files, each an import, and the bare names it maps (not a scope's) the addresses the page's own scripts import them by, and the scripts of its folder and below it, before a tsconfig's paths are asked - each file a candidate where pages of one folder map a name apart; an on*= handler as the body of the function HTML makes of it, given event, read by the JavaScript reader - return validate(this) a call of validate, go alone a use - each inline script of JavaScript read by the JavaScript reader as a program of its own - a module where its type says, what it imports mapped by no tsconfig's paths, for no project holds a page - and each style element by the style sheet's reader, in the syntax its lang or type names (CSS where it names none, text/less, text/scss, text/x-scss, text/sass), on the lines they stand on; a file whose content is an Angular template - an element's (click), [x], *ngFor or #x, a {{ }} or a control-flow block in its text, no script's or style's text among them - read as one, a component's self-closing tag closed as Angular closes it: its component tags, the selectors of components declared elsewhere, as instantiates, but ng-container, ng-template and ng-content, and each attribute's, mustache's and block's code read by the JavaScript reader as Angular compiles it - (click)=\"save()\" statements its event runs, [x], bind-x and {{ }} what their expressions read, a {{ }} in an attribute's value among them, [class.x] a use of the rule .x besides, each pipe - {{ total | money: 'USD' }} - an instantiates of the pipe whose @Pipe name it is, its operand and its arguments code, the pipes Angular's common package declares (date, async, currency and the rest) none; a structural directive's microsyntax - *ngFor's let item of items, index as i and trackBy: trackItem, *ngIf's user$ | async as user and else, any *x - its expressions code and its let and as names its own; @if with its as, @for with its track, its let names and $index and the rest of its context, @switch, @case, @defer's when conditions, @placeholder, @loading, @error, and @let, whose name is the view's; #x and ref-x a name declared over the whole view its element stands in - the template, an ng-template's content, an element a structural directive is written on, a block's body - and let-x one over what its ng-template holds - each name read by itself a member of the component whose templateUrl names the file, joined where a TypeScript file declares it; a file whose texts or attribute values write a tag of a template engine the graph does not read - {% %} and {# #} (Jinja, Django, Liquid, Twig), {{# }}, {{/ }}, {{^ }}, {{> }} and {{!-- --}} (Handlebars, Mustache) - read as a page, every tag of the engine, its {{ }} among them, marked dynamic",
        [
            ("style-attributes", "a style attribute's declarations: no rule of their own, though the files their addresses name are read"),
            ("other-scripts", "a script of another type - a JSON block, speculation rules, a template a framework reads: its text read as no code"),
            ("other-styles", "a style element of another syntax (lang=\"stylus\", a template's type): its text read as no style sheet"),
            ("plain-elements", "an element with no id and no landmark tag: no node of its own, its lines its enclosing section's"),
            ("external-links", "an address that names no file of the tree - another site's, an anchor, data: - and a route, which begins with / and whose last name has no extension: no import of it"),
            ("served-addresses", "an address the browser loads nothing from by itself - a form's action and a button's formaction, a cite, a ping, a longdesc, a meta element's refresh or image - which names what a server answers: no import of it; the folder a base element moves the page's addresses to, which are read from the page's own; and the page a server picks of a folder: every file in it is read"),
            ("written-addresses", "an address that code or a template's tag writes, one a framework reads from an attribute of its own (data-src, [src]), one in a srcdoc's page, and a url() in an SVG presentation attribute (fill, filter, mask): no import of it"),
            ("unbound-templates", "an Angular template no component names by templateUrl, and one written in a file of another extension: its names are bound to no component, so a call or a read its code makes by itself reaches nothing; a template of another engine that writes no tag but {{ }}: read as Angular's, bound to no component alike"),
            ("defer-triggers", "an Angular @defer's on triggers, which name an event and a template's element, and a structural directive's context keys (index in index as i): no code read"),
            new CodeGraphLimit("template-engine", "a template of another engine in an .html file - Jinja, Django, Liquid, Twig, Handlebars, Mustache - as a tag only such an engine writes tells it: read as a page, its sections, classes and ids a page's - a class one of its tags is written into none - its engine's tags read as no code - each marked dynamic, the names it writes bound to nothing") { Signs = [OtherEngine] },
            new CodeGraphLimit("huge-files", "a file of more than 2,147,483,647 characters, past the Int32 the HTML tokenizer (AngleSharp) counts a position in: nothing in it read, the line its count ends on marked dynamic, with why") { Signs = [MarkupText.HugeFile] },
            .. JsHelp.Unseen,
            .. CssExtractor.SheetUnseen,
        ])
    {
        Holds = "AngleSharp's text source, which keeps every character the tokenizer decodes - its HTML tokenizer reads a source of its buffered kind alone (a TextSource over a stream), and the source that lets go of what it read is offered to its parser alone, which builds a document rather than the tokens this reader matches - so reading a file holds its markup's text once, in pieces, never as one string",
    };

    /// <inheritdoc/>
    public IEnumerable<CodeToken>? TokensOf(CodeFileInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        return CodeTokens.Markup(input.Text, JsTokens.Embedded);
    }

    /// <inheritdoc/>
    public FileExtract Extract(CodeFileInput input) => Extract(input, read: null);

    /// <summary>
    /// The extract of <paramref name="input"/>, as <see cref="Extract(CodeFileInput)"/> answers it, each markup the reading reads -
    /// the page, and the template it is read again as - added to <paramref name="read"/> where it is given: what the work of a
    /// reading is counted by (<see cref="MarkupText.Visited"/>).
    /// </summary>
    internal FileExtract Extract(CodeFileInput input, ICollection<MarkupText>? read)
    {
        ArgumentNullException.ThrowIfNull(input);

        var text = input.Text.LineFed();

        if (MarkupText.Unread(text) is { } unread)
        {
            return unread;
        }

        var markup = MarkupText.Read(text, MarkupDialect.Html.ClosesAsHtml);
        read?.Add(markup);

        // A template of an engine the graph does not read is a page whose engine's tags are marked; an Angular template is read
        // again as Angular closes its elements, a component's /> closing it.
        var engine = Engine(markup);
        var angular = engine.Count == 0 && Angular(markup);

        if (angular)
        {
            markup = MarkupText.Read(text, MarkupDialect.Angular.ClosesAsHtml, MarkupDialect.Angular.ClosesSelf);
            read?.Add(markup);
        }

        var elements = markup.Elements;
        var lineCount = input.Lines.Count;
        var ids = new ExtractIds();
        var nodes = new List<ExtractNode>();
        var references = new List<ExtractReference>();
        var links = new FileLinks(input.Path, lineCount);
        var roots = new List<ExtractAddressRoot>();
        var embedded = new List<FileExtract>();
        var handlers = new List<CodeRegion>();

        // The last line of each element, held to hold every element written inside it: what a section ends on.
        var ends = new int[elements.Count];

        for (var at = elements.Count - 1; at >= 0; at--)
        {
            ends[at] = Math.Max(ends[at], FileExtract.LineWithin(markup.EndLine(elements[at]), lineCount));

            if (elements[at].Parent >= 0)
            {
                ends[elements[at].Parent] = Math.Max(ends[elements[at].Parent], ends[at]);
            }
        }

        // The body first, for it holds what no other section does - what stands before it among it - and the id it is
        // given is the one every reference made outside a section is made from. A body no document writes is the file.
        var bodyAt = Enumerable.Range(0, elements.Count).FirstOrDefault(at => elements[at].Name == "body", -1);
        var bodyName = bodyAt >= 0 ? SectionName(elements[bodyAt]) : "body";
        var body = new ExtractNode(ids.Next($"{Language}:{input.Path}#{bodyName}"), CodeNodeKinds.Section, bodyName, $"{input.Path}#{bodyName}",
            bodyAt >= 0 ? FileExtract.LineWithin(elements[bodyAt].Line, lineCount) : 1, bodyAt >= 0 ? ends[bodyAt] : Math.Max(lineCount, 1), bodyName)
        {
            SubKind = "body",
        };

        // The section each element is inside - itself, where it is one - by its index: its parent's, held once.
        var sectionOf = new ExtractNode?[elements.Count];

        // The node each element's references and code are the code of: its section, as a page's handlers are.
        var holders = new Dictionary<MarkupElement, QualifiedName>();

        if (bodyAt < 0)
        {
            nodes.Add(body);
        }

        for (var at = 0; at < elements.Count; at++)
        {
            var element = elements[at];
            var inside = element.Parent >= 0 ? sectionOf[element.Parent] : bodyAt < 0 ? body : null;

            if (at == bodyAt)
            {
                body = body with { Parent = inside?.Id };
                nodes.Add(body);
                inside = body;
            }
            else if (Landmarks.Contains(element.Name) || element.Attribute("id") is { Length: > 0 })
            {
                var name = SectionName(element);
                var start = FileExtract.LineWithin(element.Line, lineCount);
                var node = new ExtractNode(ids.Next($"{Language}:{input.Path}#{name}"), CodeNodeKinds.Section, name, $"{input.Path}#{name}", start, Math.Max(start, ends[at]), name)
                {
                    SubKind = Landmarks.Contains(element.Name) ? "landmark" : "id",
                    Parent = inside?.Id,
                };
                nodes.Add(node);
                inside = node;
            }

            sectionOf[at] = inside;
            var from = (inside ?? body).Id;
            holders[element] = from;

            // A template's own reader reads every element, its classes and id among them (<see cref="Angular"/> below); a page's
            // elements are read here.
            if (!angular)
            {
                MarkupDialect.Html.Read(element, from, references);
            }

            // Each on*= handler is the body of a function HTML makes of it, given the event: its code the section's - a page's, and
            // a template's where a page mixed one in.
            foreach (var handler in element.Attributes.Where(attribute => MarkupDialect.Html.Role(attribute) == MarkupRole.Handler && !string.IsNullOrWhiteSpace(attribute.Value)))
            {
                handlers.Add(new CodeRegion(from, "event", handler.ValueAt, handler.Value));
            }

            foreach (var written in MarkupAddresses.Of(element))
            {
                if (FileAddress.Of(written.Written) is { } address)
                {
                    links.Add(address, written.Line, folder: written.Use == MarkupAddressUse.Opens, apart: written.Use != MarkupAddressUse.Loads);
                }
            }

            if (element.Name == "script" && string.Equals(ScriptType(element), ImportMap, StringComparison.OrdinalIgnoreCase))
            {
                Mapped(markup, element, links, roots);
            }

            if (Embedded(markup, element, input.Path) is { } code)
            {
                embedded.Add(code);
            }
        }

        if (handlers.Count > 0)
        {
            embedded.Add(EmbeddedCode.Script(Language, input.Path, markup.Text, markup.Lines, handlers, typescript: false, page: true));
        }

        // An Angular template, told by its content: its elements and its code read by the template's one reader, as a Vue
        // component's template is, each name its code reads by itself a member of the component that names this file its template,
        // each element's references its own section's.
        if (angular && MarkupTemplates.Read(markup, MarkupDialect.Angular, body.Id, references, null, element => holders[element]) is { Count: > 0 } regions)
        {
            embedded.Add(MarkupTemplates.Members(EmbeddedCode.Script(Language, input.Path, markup.Text, markup.Lines, regions, typescript: false, page: true), MarkupDialect.Angular));
        }

        return EmbeddedCode.Merged(new FileExtract([.. nodes]) { References = references, Imports = links.Imports, AddressRoots = roots, Paths = links.Paths, Dynamic = engine }, embedded);
    }

    /// <summary>
    /// Whether the markup is an Angular template, as its content says: an element writes one of Angular's attributes - an event's
    /// <c>(click)</c>, a binding's <c>[x]</c>, a structural directive's <c>*ngFor</c>, a name's <c>#x</c> - its text a control-flow
    /// block or a <c>{{ }}</c>, which every framework's template writes and this reader reads as Angular's expression where no tag of
    /// another engine says otherwise (<see cref="Engine"/>); a script's or a style's text none of them (<see cref="MarkupText.Texts"/>).
    /// A component's <c>templateUrl</c> names it its template at link time wherever it stands (<see cref="ExtractNode.Templates"/>); its
    /// content is what tells its reader, which sees the one file.
    /// </summary>
    private static bool Angular(MarkupText markup)
        => markup.Elements.Any(element => element.Attributes.Any(attribute => MarkupDialect.Angular.Role(attribute) != MarkupRole.None))
            || markup.Texts.Any(text => markup.Text.Find("{{", text.Start, text.End) >= 0)
            || MarkupDialect.Angular.Blocks(markup).Any();

    /// <summary>The kind of the marks a template of another engine's tags make: the sign of the limit that says such a file is not read as a template.</summary>
    internal const string OtherEngine = "template-engine";

    /// <summary>
    /// A tag only a template engine the graph does not read writes: a statement's or a comment's - Jinja's, Django's, Liquid's,
    /// Twig's <c>{% %}</c> and <c>{# #}</c> - or a section's, a partial's or a comment's - Handlebars' and Mustache's <c>{{# }}</c>,
    /// <c>{{/ }}</c>, <c>{{^ }}</c>, <c>{{&gt; }}</c>, <c>{{!-- --}}</c>.
    /// </summary>
    private static readonly Regex EngineTag = LinearRegex.Compile(@"\{%[\s\S]*?%\}|\{#[\s\S]*?#\}|\{\{[#/^>][\s\S]*?\}\}|\{\{!--[\s\S]*?--\}\}");

    /// <summary>Every tag such an engine writes: its statements, its comments, and its expressions, <c>{{ }}</c> - each marked on a page of such an engine, and each one piece with the name a class attribute writes it into (<see cref="MarkupDialect.Html"/>).</summary>
    internal static readonly Regex EngineAny = LinearRegex.Compile(@"\{%[\s\S]*?%\}|\{#[\s\S]*?#\}|\{\{[\s\S]*?\}\}");

    /// <summary>
    /// Where the markup is a template of an engine the graph does not read - its texts or its attributes' values write a tag only
    /// such an engine writes (<see cref="EngineTag"/>) - a mark of each tag of the engine it writes, its expressions among them, in
    /// the order written: what the graph cannot bind, so the file is searched by text and its limit said
    /// (<see cref="OtherEngine"/>); none for any other markup, which is read as a page or as an Angular template.
    /// </summary>
    private static List<ExtractDynamic> Engine(MarkupText markup)
    {
        var elements = markup.Elements;
        var texts = markup.Texts;

        if (!texts.Any(text => EngineTag.IsMatch(markup.Text.Slice(text.Start, text.End)))
            && !elements.Any(element => element.Attributes.Any(attribute => EngineTag.IsMatch(attribute.Value))))
        {
            return [];
        }

        var marks = new List<ExtractDynamic>();
        var next = 0;

        void Mark(int line) => marks.Add(new ExtractDynamic(line, "a tag of a template engine the graph does not read: the names it writes are bound to nothing", OtherEngine));

        for (var at = 0; at <= elements.Count; at++)
        {
            var start = at < elements.Count ? elements[at].Start : long.MaxValue;

            for (; next < texts.Count && texts[next].Start < start; next++)
            {
                foreach (Match tag in EngineAny.Matches(markup.Text.Slice(texts[next].Start, texts[next].End)))
                {
                    Mark(markup.LineAt(texts[next].Start + tag.Index));
                }
            }

            if (at < elements.Count)
            {
                foreach (var attribute in elements[at].Attributes)
                {
                    for (var tags = EngineAny.Count(attribute.Value); tags > 0; tags--)
                    {
                        Mark(attribute.Line);
                    }
                }
            }
        }

        return marks;
    }

    /// <summary>The name a section is given, on one line and whole, as a node's is: its id, where it has one that is not blank; its tag otherwise.</summary>
    private static string SectionName(MarkupElement element)
        => (element.Attribute("id") is { } id ? ExtractText.Value(id) : null) ?? element.Name;

    /// <summary>
    /// The code <paramref name="element"/> holds, read by its language's reader on the lines it stands on: an inline script
    /// of JavaScript - a module where its type is <c>module</c> - and a style element in the syntax it names;
    /// <see langword="null"/> for anything else, a script or a style of another type among them.
    /// </summary>
    private FileExtract? Embedded(MarkupText markup, MarkupElement element, string path)
    {
        if (element.Close <= element.OpenEnd || markup.Text.IsWhiteSpace(element.OpenEnd, element.Close))
        {
            return null;
        }

        var kept = EmbeddedCode.Kept(markup.Text, markup.Lines, [(element.OpenEnd, element.Close)]);

        if (element.Name == "script" && element.Attribute("src") is null && JavaScriptTypes.Contains(ScriptType(element)))
        {
            return new JsReading(Language, path, kept, typescript: false, module: string.Equals(ScriptType(element), "module", StringComparison.OrdinalIgnoreCase), page: true).Read();
        }

        return element.Name == "style" ? CssExtractor.Read(Language, new CodeFileInput(path, kept), element.Attribute("lang"), element.Attribute("type")) : null;
    }

    /// <summary>
    /// Reads the import map the script <paramref name="element"/> holds: each file of the tree it maps a name to is one the
    /// page's modules load by that name, and each bare name it maps to one - but a scope's, which is one only for the
    /// modules below its own address - an address of the scripts of the page's folder and below it, whole, or the beginning
    /// of one where a separator ends it. A browser reads nothing of one that is no JSON object, and neither does this.
    /// </summary>
    private static void Mapped(MarkupText markup, MarkupElement element, FileLinks links, List<ExtractAddressRoot> roots)
    {
        if (element.Close <= element.OpenEnd
            || JsonOutline.Load(EmbeddedCode.Kept(markup.Text, markup.Lines, [(element.OpenEnd, element.Close)]), lenient: false, out _) is not { } map)
        {
            return;
        }

        var everywhere = map["imports"];

        foreach (var names in (map["scopes"]?.Properties ?? []).Select(scope => (JsonOutlineValue?)scope.Value).Prepend(everywhere))
        {
            foreach (var mapped in names?.Properties ?? [])
            {
                if (mapped.Value.NonEmpty is not { } written || FileAddress.Of(written) is not { } address)
                {
                    continue;
                }

                links.Add(address, mapped.Value.Line, apart: true);

                if (ReferenceEquals(names, everywhere) && !address.Rooted && !string.IsNullOrWhiteSpace(mapped.Name) && JsReading.SpecifierForm(mapped.Name) == CodeImportForms.Address)
                {
                    roots.Add(new ExtractAddressRoot(ExtractText.Whole(mapped.Name), address.Names) { Whole = !mapped.Name.EndsWith('/'), Local = true });
                }
            }
        }
    }

    /// <summary>The type a script is written with: its <c>type</c>, else what a <c>language</c> names, as HTML reads them; empty where it says none.</summary>
    private static string ScriptType(MarkupElement element)
        => element.Attribute("type") is { } type ? type.Trim()
            : element.Attribute("language") is { Length: > 0 } language ? $"text/{language.Trim()}"
            : string.Empty;
}
